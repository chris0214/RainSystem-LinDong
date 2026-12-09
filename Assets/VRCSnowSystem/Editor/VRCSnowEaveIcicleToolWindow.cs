#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Interactive Eave Icicle Curtain placement & randomized Houdini VDB scatter tool for VRCSnowSystem v1.5.3.
    /// Inspired by VRCRainSystem v1.4.0's curved eave line tool:
    ///   - Supports Two-Point Straight / Curved Eaves (A -> B with vertical upturned arch & horizontal bulge)
    ///     and Multi-Point Catmull-Rom / Polyline / Closed-Loop Pavilion Eaves.
    ///   - Scatters 3 Houdini 22 VDB-fused organic icicle curtain variants along the eave with
    ///     1/f meltwater density clustering, corner drip-chute weighting, random X-mirroring, wild
    ///     non-uniform length scaling, natural empty gaps, and smooth curve-following vertex projection.
    ///   - Merges the entire eave curtain into ONE single low-DrawCall Mesh asset (1 Draw Call per eave!).
    /// </summary>
    [Serializable]
    internal sealed class VRCSnowEaveIcicleDrawer
    {
        private enum CurveMode
        {
            TwoPointArc = 0,
            MultiPointSpline = 1
        }

        public struct EaveSample
        {
            public Vector3 WorldPos;
            public Vector3 TangentXZ;
            public Vector3 OutNormalXZ;
            public float ArcDist;
        }

        private const string GenMeshDir = "Assets/VRCSnowSystem/Prefabs/GeneratedEaves";

        private static readonly GUIContent[] ModeItems =
        {
            new GUIContent("两点弧线", "选屋檐两端 A/B，可拖中点 M 调弧度。"),
            new GUIContent("多点 / 环形", "沿折线或整圈屋檐连续点选。")
        };

        [SerializeField] private CurveMode _curveMode = CurveMode.TwoPointArc;
        private bool _pickModeActive;
        [SerializeField] private bool _showPreviewGizmo = true;
        private bool _hasPointA;

        [SerializeField] private Vector3 _pointA = new Vector3(-3.6f, 3.74f, -3.72f);
        [SerializeField] private Vector3 _pointB = new Vector3( 3.6f, 3.74f, -3.72f);
        [SerializeField] private float _arcVerticalArch = 0.0f;
        [SerializeField] private float _arcHorizontalBulge = 0.0f;

        [SerializeField] private List<Vector3> _splinePoints = new List<Vector3>
        {
            new Vector3(-3.6f, 3.74f, -3.72f),
            new Vector3( 0.0f, 3.74f, -3.72f),
            new Vector3( 3.6f, 3.74f, -3.72f)
        };
        [SerializeField] private bool _smoothSpline = false;
        [SerializeField] private bool _closedLoop = false;

        // Randomized organic icicle curtain scatter controls
        [SerializeField] private float _density = 0.85f;
        [SerializeField] private float _lengthScale = 1.0f;
        [SerializeField] private float _lengthRandomness = 0.45f;
        [SerializeField] private float _cornerWeight = 0.55f;
        [SerializeField] private float _gapChance = 0.16f;
        [SerializeField] private float _eaveOutwardOffset = 0.02f;
        [SerializeField] private bool _flipOutwardNormal = false;
        [SerializeField] private bool _allowSlopedEave = true;
        [SerializeField] private int _randomSeed = 2026153;
        [SerializeField] private Transform _parentTransform;
        [SerializeField] private Material _customIcicleMaterial;

        private static int SolidRaycastMask => ~((1 << 1) | (1 << 2) | (1 << 5) | (1 << 13) | (1 << 14));

        public void CancelPickMode()
        {
            _pickModeActive = false;
        }

        private Vector3 ComputeTwoPointOutDir()
        {
            Vector3 horiz = new Vector3(_pointB.x - _pointA.x, 0f, _pointB.z - _pointA.z);
            if (horiz.sqrMagnitude < 1e-5f) return Vector3.forward;
            Vector3 outDir = Vector3.Cross(Vector3.up, horiz.normalized).normalized;
            if (_flipOutwardNormal) outDir = -outDir;
            return outDir;
        }

        private Vector3 ComputeTwoPointVisualMidpoint()
        {
            Vector3 chordMid = (_pointA + _pointB) * 0.5f;
            Vector3 outDir = ComputeTwoPointOutDir();
            return chordMid + Vector3.up * _arcVerticalArch + outDir * _arcHorizontalBulge;
        }

        private void ApplyVisualMidpointHandle(Vector3 newMid)
        {
            Vector3 chordMid = (_pointA + _pointB) * 0.5f;
            Vector3 delta = newMid - chordMid;
            Vector3 outDir = ComputeTwoPointOutDir();
            _arcVerticalArch = Mathf.Clamp(delta.y, -8.0f, 8.0f);
            _arcHorizontalBulge = Mathf.Clamp(Vector3.Dot(new Vector3(delta.x, 0f, delta.z), outDir), -16.0f, 16.0f);
        }

        private Vector3 GetSplinePointClamped(int idx)
        {
            int n = _splinePoints.Count;
            if (_closedLoop)
            {
                int m = ((idx % n) + n) % n;
                return _splinePoints[m];
            }
            return _splinePoints[Mathf.Clamp(idx, 0, n - 1)];
        }

        private static Vector3 EvalCatmullRomCentripetal(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            const float alpha = 0.5f;
            float t0 = 0f;
            float t1 = t0 + Mathf.Pow(Mathf.Max(1e-4f, Vector3.Distance(p0, p1)), alpha);
            float t2 = t1 + Mathf.Pow(Mathf.Max(1e-4f, Vector3.Distance(p1, p2)), alpha);
            float t3 = t2 + Mathf.Pow(Mathf.Max(1e-4f, Vector3.Distance(p2, p3)), alpha);

            float tt = Mathf.Lerp(t1, t2, t);
            Vector3 A1 = ((t1 - tt) * p0 + (tt - t0) * p1) / Mathf.Max(1e-5f, t1 - t0);
            Vector3 A2 = ((t2 - tt) * p1 + (tt - t1) * p2) / Mathf.Max(1e-5f, t2 - t1);
            Vector3 A3 = ((t3 - tt) * p2 + (tt - t2) * p3) / Mathf.Max(1e-5f, t3 - t2);

            Vector3 B1 = ((t2 - tt) * A1 + (tt - t0) * A2) / Mathf.Max(1e-5f, t2 - t0);
            Vector3 B2 = ((t3 - tt) * A2 + (tt - t1) * A3) / Mathf.Max(1e-5f, t3 - t1);

            return ((t2 - tt) * B1 + (tt - t1) * B2) / Mathf.Max(1e-5f, t2 - t1);
        }

        private List<EaveSample> SampleCurvePoints()
        {
            List<Vector3> rawPts = new List<Vector3>();

            if (_curveMode == CurveMode.TwoPointArc)
            {
                Vector3 chordMid = (_pointA + _pointB) * 0.5f;
                Vector3 visualMid = ComputeTwoPointVisualMidpoint();
                Vector3 ctrlC = 2f * visualMid - chordMid;

                bool isCurved = Mathf.Abs(_arcVerticalArch) > 0.004f || Mathf.Abs(_arcHorizontalBulge) > 0.004f;
                int steps = isCurved ? 28 : 8;
                for (int i = 0; i <= steps; i++)
                {
                    float t = i / (float)steps;
                    float u = 1f - t;
                    rawPts.Add((u * u) * _pointA + (2f * u * t) * ctrlC + (t * t) * _pointB);
                }
            }
            else
            {
                int n = _splinePoints.Count;
                if (n < 2) return new List<EaveSample>();

                if (!_smoothSpline || n == 2)
                {
                    int segCount = _closedLoop && n >= 3 ? n : (n - 1);
                    for (int s = 0; s < segCount; s++)
                    {
                        Vector3 p0 = _splinePoints[s];
                        Vector3 p1 = _splinePoints[(s + 1) % n];
                        int sub = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(p0, p1) / 0.35f), 2, 16);
                        for (int k = 0; k < sub; k++)
                        {
                            rawPts.Add(Vector3.Lerp(p0, p1, k / (float)sub));
                        }
                    }
                    rawPts.Add(_closedLoop && n >= 3 ? _splinePoints[0] : _splinePoints[n - 1]);
                }
                else
                {
                    int segCount = _closedLoop ? n : (n - 1);
                    for (int s = 0; s < segCount; s++)
                    {
                        Vector3 p0 = GetSplinePointClamped(s - 1);
                        Vector3 p1 = GetSplinePointClamped(s);
                        Vector3 p2 = GetSplinePointClamped(s + 1);
                        Vector3 p3 = GetSplinePointClamped(s + 2);
                        int sub = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(p1, p2) / 0.25f), 4, 20);
                        for (int k = 0; k < sub; k++)
                        {
                            rawPts.Add(EvalCatmullRomCentripetal(p0, p1, p2, p3, k / (float)sub));
                        }
                    }
                    rawPts.Add(_closedLoop ? _splinePoints[0] : _splinePoints[n - 1]);
                }
            }

            return BuildSamplesFromPolyline(rawPts, _closedLoop && _curveMode == CurveMode.MultiPointSpline, _flipOutwardNormal);
        }

        public static List<EaveSample> BuildSamplesFromPolyline(List<Vector3> rawPts, bool closedLoop, bool flipOutNormal)
        {
            List<EaveSample> samples = new List<EaveSample>(rawPts.Count);
            float accumArc = 0f;
            int count = rawPts.Count;
            for (int i = 0; i < count; i++)
            {
                Vector3 cur = rawPts[i];
                if (i > 0)
                {
                    Vector3 d = cur - rawPts[i - 1];
                    accumArc += new Vector2(d.x, d.z).magnitude;
                }

                Vector3 prev = (i > 0) ? rawPts[i - 1] : (closedLoop && count > 2 ? rawPts[count - 2] : cur);
                Vector3 next = (i < count - 1) ? rawPts[i + 1] : (closedLoop && count > 2 ? rawPts[1] : cur);
                Vector3 tan = next - prev;
                Vector3 tanXZ = new Vector3(tan.x, 0f, tan.z);
                if (tanXZ.sqrMagnitude < 1e-6f)
                {
                    tanXZ = (i > 0) ? samples[i - 1].TangentXZ : Vector3.right;
                }
                else
                {
                    tanXZ.Normalize();
                }

                Vector3 outN = Vector3.Cross(Vector3.up, tanXZ).normalized;
                if (flipOutNormal) outN = -outN;

                samples.Add(new EaveSample
                {
                    WorldPos = cur,
                    TangentXZ = tanXZ,
                    OutNormalXZ = outN,
                    ArcDist = accumArc
                });
            }
            return samples;
        }

        public static EaveSample SampleByArcDist(List<EaveSample> samples, float targetArc, bool closedLoop)
        {
            int n = samples.Count;
            if (n == 0) return default;
            if (n == 1) return samples[0];

            float totalArc = Mathf.Max(1e-4f, samples[n - 1].ArcDist);
            float d = closedLoop ? Mathf.Repeat(targetArc, totalArc) : Mathf.Clamp(targetArc, 0f, totalArc);

            int lo = 0;
            int hi = n - 1;
            while (lo + 1 < hi)
            {
                int mid = (lo + hi) >> 1;
                if (samples[mid].ArcDist <= d) lo = mid;
                else hi = mid;
            }

            EaveSample a = samples[lo];
            EaveSample b = samples[hi];
            float span = Mathf.Max(1e-5f, b.ArcDist - a.ArcDist);
            float t = Mathf.Clamp01((d - a.ArcDist) / span);

            Vector3 tan = Vector3.Lerp(a.TangentXZ, b.TangentXZ, t);
            if (tan.sqrMagnitude > 1e-6f) tan.Normalize(); else tan = a.TangentXZ;
            Vector3 outN = Vector3.Lerp(a.OutNormalXZ, b.OutNormalXZ, t);
            if (outN.sqrMagnitude > 1e-6f) outN.Normalize(); else outN = a.OutNormalXZ;

            return new EaveSample
            {
                WorldPos = Vector3.Lerp(a.WorldPos, b.WorldPos, t),
                TangentXZ = tan,
                OutNormalXZ = outN,
                ArcDist = d
            };
        }

        private static Mesh LoadObjMesh(string assetPath)
        {
            Mesh m = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (m != null) return m;
            UnityEngine.Object[] subs = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            if (subs != null)
            {
                for (int i = 0; i < subs.Length; i++)
                {
                    if (subs[i] is Mesh found) return found;
                }
            }
            return null;
        }

        /// <summary>
        /// Builds a single batched, organically randomized eave icicle curtain Mesh along any 3D straight or curved eave!
        /// Randomly mixes our 3 Houdini 22 VDB-fused icicle curtain variants with wild length cascades,
        /// mirror flips, corner meltwater waterfall weighting, organic gaps, and smooth curve projection.
        /// </summary>
        public static Mesh BuildRandomizedEaveIcicleMesh(
            List<EaveSample> samples,
            Vector3 rootPos,
            float outwardOffset,
            bool closedLoop,
            float density,
            float lengthScale,
            float lengthRandomness,
            float cornerWeight,
            float gapChance,
            int seed,
            string saveAssetPath)
        {
            if (samples == null || samples.Count < 2) return null;

            Mesh srcRow = LoadObjMesh(VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_IcicleRow.obj");
            Mesh srcHeavy = LoadObjMesh(VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_IcicleCurtain_Heavy.obj");
            Mesh srcSmall = LoadObjMesh(VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_IcicleCluster_Small.obj");
            if (srcRow == null && srcHeavy == null && srcSmall == null)
            {
                Debug.LogWarning("[VRCSnow] 未找到 Houdini 冰凌模型资产 (SM_VRCSnow_Icicle*.obj)。");
                return null;
            }

            if (srcRow == null) srcRow = srcHeavy != null ? srcHeavy : srcSmall;
            if (srcHeavy == null) srcHeavy = srcRow;
            if (srcSmall == null) srcSmall = srcRow;

            float totalArc = Mathf.Max(0.25f, samples[samples.Count - 1].ArcDist);
            System.Random rng = new System.Random(seed);

            List<Vector3> outVerts = new List<Vector3>(8192);
            List<Vector3> outNorms = new List<Vector3>(8192);
            List<Vector2> outUVs   = new List<Vector2>(8192);
            List<Vector4> outRoots = new List<Vector4>(8192);
            List<int> outTris      = new List<int>(16384);

            // Pre-extract source arrays once
            Mesh[] pool = { srcRow, srcHeavy, srcSmall };
            Vector3[][] poolVerts = new Vector3[3][];
            Vector3[][] poolNorms = new Vector3[3][];
            Vector2[][] poolUVs   = new Vector2[3][];
            int[][] poolTris      = new int[3][];
            float[] poolSpanX     = new float[3];

            for (int p = 0; p < 3; p++)
            {
                poolVerts[p] = pool[p].vertices;
                poolNorms[p] = pool[p].normals;
                poolUVs[p]   = pool[p].uv;
                poolTris[p]  = pool[p].triangles;
                Bounds b = pool[p].bounds;
                poolSpanX[p] = Mathf.Max(0.45f, b.size.x);
            }

            // Walk along eave arc with non-uniform organic stepping & 1/f density modulation
            float phaseA = (float)(rng.NextDouble() * Math.PI * 2.0);
            float phaseB = (float)(rng.NextDouble() * Math.PI * 2.0);
            float effDensity = Mathf.Clamp(density, 0.25f, 1.8f);
            float cursor = 0.08f;
            int maxIter = Mathf.Max(120, Mathf.CeilToInt(totalArc / 0.25f) + 32);
            int safetyIter = 0;

            while (cursor < totalArc - 0.12f && safetyIter < maxIter)
            {
                safetyIter++;
                float uAlong = Mathf.Clamp01(cursor / totalArc);
                // Corner / drip-chute bias: ends of straight eaves or peaks of 1/f wave gather heavier ice drapes!
                float edgeProximity = closedLoop
                    ? (0.5f + 0.5f * Mathf.Sin(uAlong * Mathf.PI * 4f + phaseA))
                    : Mathf.Max(1f - Mathf.Clamp01(uAlong * 3.8f), 1f - Mathf.Clamp01((1f - uAlong) * 3.8f));
                float wave1f = 0.55f + 0.30f * Mathf.Sin(cursor * 1.15f + phaseA) + 0.18f * Mathf.Cos(cursor * 2.75f + phaseB);
                float localActivity = Mathf.Clamp01(wave1f * effDensity + edgeProximity * cornerWeight * 0.45f);

                // Occasional natural bare eave gap (unless at a heavy corner drip chute)
                if (cursor > 0.35f && cursor < totalArc - 0.55f && edgeProximity < 0.25f
                    && rng.NextDouble() < Mathf.Clamp01(gapChance * (1.25f - localActivity * 0.65f)))
                {
                    cursor += (float)(0.26 + rng.NextDouble() * 0.55);
                    continue;
                }

                // Choose organic variant: Heavy waterfall near drip chutes / high activity, Row for broad runs, Small for varied clusters
                int variant;
                double roll = rng.NextDouble();
                if (localActivity > 0.78f && roll < 0.48)
                {
                    variant = 1; // Heavy dramatic waterfall curtain
                }
                else if (roll < 0.76)
                {
                    variant = 0; // Medium asymmetric cascading curtain
                }
                else
                {
                    variant = 2; // Compact irregular cluster accent
                }

                float scaleX = Mathf.Lerp(0.76f, 1.18f, (float)rng.NextDouble());
                float pieceSpan = poolSpanX[variant] * scaleX;
                float remaining = totalArc - cursor;
                if (pieceSpan > remaining + 0.22f && remaining < 1.15f)
                {
                    variant = 2;
                    scaleX = Mathf.Clamp(remaining / Mathf.Max(0.45f, poolSpanX[2]), 0.48f, 1.05f);
                    pieceSpan = poolSpanX[variant] * scaleX;
                }

                float pieceCenterArc = cursor + pieceSpan * 0.5f;
                if (pieceCenterArc > totalArc - 0.08f && !closedLoop)
                {
                    break;
                }

                bool mirrorX = rng.NextDouble() > 0.5;
                float rndLenFactor = 1.0f + ((float)rng.NextDouble() * 2f - 1f) * Mathf.Clamp(lengthRandomness, 0f, 0.72f);
                float cornerBoost = 1.0f + edgeProximity * cornerWeight * 0.36f;
                float scaleY = Mathf.Clamp(lengthScale * rndLenFactor * cornerBoost * Mathf.Lerp(0.72f, 1.18f, localActivity), 0.35f, 1.95f);
                float scaleZ = Mathf.Lerp(0.85f, 1.22f, (float)rng.NextDouble());
                float zJitter = ((float)rng.NextDouble() - 0.5f) * 0.022f;
                float yJitter = ((float)rng.NextDouble() - 0.5f) * 0.012f;
                float leanOut = ((float)rng.NextDouble() - 0.5f) * 0.032f;

                Vector3[] sv = poolVerts[variant];
                Vector3[] sn = poolNorms[variant];
                Vector2[] suv = poolUVs[variant];
                int[] st = poolTris[variant];

                int vBase = outVerts.Count;
                for (int i = 0; i < sv.Length; i++)
                {
                    Vector3 lp = sv[i];
                    Vector3 ln = (i < sn.Length) ? sn[i] : Vector3.forward;

                    float xSigned = (mirrorX ? -lp.x : lp.x) * scaleX;
                    float yDrop = lp.y * scaleY; // negative downward
                    float zDepth = lp.z * scaleZ + zJitter + (-yDrop) * leanOut;

                    float sampleArc = pieceCenterArc + xSigned;
                    if (!closedLoop)
                    {
                        sampleArc = Mathf.Clamp(sampleArc, 0f, totalArc);
                    }
                    EaveSample sp = SampleByArcDist(samples, sampleArc, closedLoop);

                    Vector3 worldP = sp.WorldPos
                        + sp.OutNormalXZ * (outwardOffset + zDepth)
                        + Vector3.up * (yDrop + yJitter);

                    float nx = mirrorX ? -ln.x : ln.x;
                    Vector3 worldN = (sp.TangentXZ * nx + Vector3.up * ln.y + sp.OutNormalXZ * ln.z);
                    if (worldN.sqrMagnitude > 1e-6f) worldN.Normalize(); else worldN = sp.OutNormalXZ;

                    outVerts.Add(worldP - rootPos);
                    outNorms.Add(worldN);
                    outUVs.Add(i < suv.Length ? suv[i] : Vector2.zero);
                    // Per-vertex exact eave attachment root (TEXCOORD1.xyz, w=2 sentinel avoids D3D11/DX12 IA w=1 default on 2D UV2!)
                    Vector3 relRoot = (sp.WorldPos + sp.OutNormalXZ * outwardOffset) - rootPos;
                    outRoots.Add(new Vector4(relRoot.x, relRoot.y, relRoot.z, 2f));
                }

                // Preserve outward-facing triangle winding under both X-mirroring AND tangent/outNormal basis handedness!
                EaveSample refSp = SampleByArcDist(samples, pieceCenterArc, closedLoop);
                bool basisFlipped = Vector3.Dot(Vector3.Cross(refSp.TangentXZ, Vector3.up), refSp.OutNormalXZ) < 0f;
                bool flipWinding = mirrorX ^ basisFlipped;
                if (flipWinding)
                {
                    for (int t = 0; t < st.Length; t += 3)
                    {
                        outTris.Add(vBase + st[t + 0]);
                        outTris.Add(vBase + st[t + 2]);
                        outTris.Add(vBase + st[t + 1]);
                    }
                }
                else
                {
                    for (int t = 0; t < st.Length; t += 3)
                    {
                        outTris.Add(vBase + st[t + 0]);
                        outTris.Add(vBase + st[t + 1]);
                        outTris.Add(vBase + st[t + 2]);
                    }
                }

                // Slight organic overlap (0.82..1.05x span) breaks seams between adjacent curtains!
                float advanceMul = Mathf.Lerp(0.76f, 1.06f, (float)rng.NextDouble()) / Mathf.Lerp(0.82f, 1.18f, Mathf.Clamp01(effDensity * 0.65f));
                cursor += Mathf.Max(0.28f, pieceSpan * advanceMul);
            }

            if (safetyIter >= maxIter && cursor < totalArc - 0.12f)
            {
                Debug.LogWarning($"[VRCSnow] 屋檐过长（{totalArc:F1}m），冰凌帘已达到安全段数上限 ({maxIter}) 并提前截断，建议分段生成。");
            }

            if (outVerts.Count == 0) return null;

            Mesh combined = new Mesh();
            combined.name = Path.GetFileNameWithoutExtension(saveAssetPath);
            if (outVerts.Count > 65000)
            {
                combined.indexFormat = IndexFormat.UInt32;
            }
            combined.SetVertices(outVerts);
            combined.SetNormals(outNorms);
            combined.SetUVs(0, outUVs);
            combined.SetUVs(1, outRoots);
            combined.SetTriangles(outTris, 0);
            combined.RecalculateTangents();
            combined.RecalculateBounds();
            combined.UploadMeshData(false);

            if (!string.IsNullOrEmpty(saveAssetPath))
            {
                string dir = Path.GetDirectoryName(saveAssetPath)?.Replace('\\', '/');
                if (!string.IsNullOrEmpty(dir))
                {
                    EnsureAssetFolder(dir);
                }
                Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(saveAssetPath);
                if (existing != null)
                {
                    EditorUtility.CopySerialized(combined, existing);
                    EditorUtility.SetDirty(existing);
                    UnityEngine.Object.DestroyImmediate(combined);
                    return existing;
                }
                AssetDatabase.CreateAsset(combined, saveAssetPath);
            }
            return combined;
        }

        private static void EnsureAssetFolder(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath) || AssetDatabase.IsValidFolder(assetPath)) return;
            string[] parts = assetPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(cur, parts[i]);
                }
                cur = next;
            }
        }

        public void DrawGUI(UnityEngine.Object undoTarget = null)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("屋檐形状", "两点弧线适合直线、斜檐或中式飞檐翘角；多点曲线适合 L 形折线、八角亭或整圈屋檐。"));
            int nextMode = GUILayout.Toolbar((int)_curveMode, ModeItems, GUILayout.Height(21f));
            if (nextMode != (int)_curveMode)
            {
                if (undoTarget != null) Undo.RecordObject(undoTarget, "Switch Eave Icicle Mode");
                _pickModeActive = false;
                if (nextMode == (int)CurveMode.MultiPointSpline && _splinePoints.Count < 3)
                {
                    _splinePoints.Clear();
                    _splinePoints.Add(_pointA);
                    _splinePoints.Add(ComputeTwoPointVisualMidpoint());
                    _splinePoints.Add(_pointB);
                }
                _curveMode = (CurveMode)nextMode;
                SceneView.RepaintAll();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(3f);

            if (Application.isPlaying && _pickModeActive)
            {
                _pickModeActive = false;
            }

            EditorGUILayout.BeginHorizontal();
            string pickLabel = _curveMode == CurveMode.TwoPointArc
                ? (_pickModeActive ? "正在点选 A → B（点击退出）" : "在场景中点选 A → B")
                : (_pickModeActive ? "点选中（右键/Esc 结束）" : "在场景中连续点选屋檐");
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                bool nextPick = GUILayout.Toggle(_pickModeActive, pickLabel, EditorStyles.miniButtonLeft, GUILayout.Height(24f));
                if (nextPick != _pickModeActive)
                {
                    _pickModeActive = nextPick;
                    if (_pickModeActive)
                    {
                        _hasPointA = false;
                        if (!_showPreviewGizmo && undoTarget != null) Undo.RecordObject(undoTarget, "Toggle Eave Icicle Preview");
                        _showPreviewGizmo = true;
                    }
                    SceneView.RepaintAll();
                    GUIUtility.ExitGUI();
                }
            }

            bool nextPreview = GUILayout.Toggle(_showPreviewGizmo, "预览线", EditorStyles.miniButtonRight, GUILayout.Width(58f), GUILayout.Height(24f));
            if (nextPreview != _showPreviewGizmo)
            {
                if (undoTarget != null) Undo.RecordObject(undoTarget, "Toggle Eave Icicle Preview");
                _showPreviewGizmo = nextPreview;
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();

            if (_pickModeActive)
            {
                string hint = _curveMode == CurveMode.TwoPointArc
                    ? (!_hasPointA ? "步骤 1/2：在 Scene 视口左键点屋檐起点 A（Esc 取消）。" : "步骤 2/2：点屋檐终点 B，随后可拖中点 M 调弧度。")
                    : $"连续点选：左键添加控制点（已选 {_splinePoints.Count} 个），右键或 Esc 结束。";
                EditorGUILayout.LabelField(hint, VRCSnowEditorUI.WordWrapMiniStyle);
            }

            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUI.BeginChangeCheck();
            Vector3 nextA = _pointA;
            Vector3 nextB = _pointB;
            float nextArch = _arcVerticalArch;
            float nextBulge = _arcHorizontalBulge;
            bool nextSloped = _allowSlopedEave;
            bool nextSmooth = _smoothSpline;
            bool nextClosed = _closedLoop;
            if (_curveMode == CurveMode.TwoPointArc)
            {
                nextA = EditorGUILayout.Vector3Field("起点 A", _pointA);
                nextB = EditorGUILayout.Vector3Field("终点 B", _pointB);
                nextArch = VRCSnowEditorUI.DrawSoftSlider("竖向拱度 (m)", _arcVerticalArch, -4.0f, 4.0f, -8.0f, 8.0f);
                nextBulge = VRCSnowEditorUI.DrawSoftSlider("水平弧度 (m)", _arcHorizontalBulge, -8.0f, 8.0f, -16.0f, 16.0f);
                nextSloped = EditorGUILayout.Toggle(new GUIContent("允许斜屋檐高差", "在 Scene 视口点选终点 B 时保留真实高度差；关闭则自动与起点 A 齐平。"), _allowSlopedEave);
            }
            else
            {
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(_splinePoints.Count == 0))
                {
                    if (GUILayout.Button("删末点", EditorStyles.miniButtonLeft) && _splinePoints.Count > 0)
                    {
                        if (undoTarget != null) Undo.RecordObject(undoTarget, "Remove Icicle Eave Point");
                        _splinePoints.RemoveAt(_splinePoints.Count - 1);
                        SceneView.RepaintAll();
                    }
                }
                if (GUILayout.Button("清空重画", EditorStyles.miniButtonMid))
                {
                    if (undoTarget != null) Undo.RecordObject(undoTarget, "Clear Icicle Eave Points");
                    _splinePoints.Clear();
                    if (!Application.isPlaying) _pickModeActive = true;
                    _showPreviewGizmo = true;
                    SceneView.RepaintAll();
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(_splinePoints.Count < 2))
                {
                    if (GUILayout.Button("反转顺序", EditorStyles.miniButtonRight) && _splinePoints.Count >= 2)
                    {
                        if (undoTarget != null) Undo.RecordObject(undoTarget, "Reverse Icicle Eave Points");
                        _splinePoints.Reverse();
                        SceneView.RepaintAll();
                    }
                }
                EditorGUILayout.EndHorizontal();
                nextSmooth = EditorGUILayout.Toggle("平滑曲线", _smoothSpline);
                using (new EditorGUI.DisabledScope(_splinePoints.Count < 3))
                {
                    nextClosed = EditorGUILayout.Toggle("闭合环形", _closedLoop);
                }
            }

            List<EaveSample> samples = SampleCurvePoints();
            float totalArc = samples.Count > 1 ? samples[samples.Count - 1].ArcDist : 0f;
            EditorGUILayout.LabelField($"长度：{totalArc:F2} m（合并为单网格）", VRCSnowEditorUI.MiniMutedStyle);

            VRCSnowEditorUI.DrawDivider();

            float nextDensity = EditorGUILayout.Slider("冰凌密度", _density, 0.35f, 1.50f);
            float nextLenScale = EditorGUILayout.Slider("整体长度", _lengthScale, 0.45f, 1.85f);
            float nextLenRand = EditorGUILayout.Slider("长短随机", _lengthRandomness, 0.0f, 0.68f);
            float nextCorner = EditorGUILayout.Slider("檐角加重", _cornerWeight, 0.0f, 1.0f);
            float nextGap = EditorGUILayout.Slider("留白空隙", _gapChance, 0.0f, 0.55f);
            float nextOutOff = EditorGUILayout.Slider("外推偏移 (m)", _eaveOutwardOffset, -0.15f, 0.30f);
            bool nextFlip = EditorGUILayout.Toggle("翻转朝向", _flipOutwardNormal);

            EditorGUILayout.BeginHorizontal();
            int nextSeed = EditorGUILayout.IntField("随机种子", _randomSeed);
            if (GUILayout.Button("换一批", EditorStyles.miniButton, GUILayout.Width(60f)))
            {
                nextSeed = UnityEngine.Random.Range(10000, 999999);
                GUI.changed = true;
            }
            EditorGUILayout.EndHorizontal();

            Transform nextParent = (Transform)EditorGUILayout.ObjectField("父物体 (可选)", _parentTransform, typeof(Transform), true);

            if (EditorGUI.EndChangeCheck())
            {
                if (undoTarget != null) Undo.RecordObject(undoTarget, "Edit Eave Icicle Tool");
                _pointA = nextA;
                _pointB = nextB;
                _arcVerticalArch = nextArch;
                _arcHorizontalBulge = nextBulge;
                _allowSlopedEave = nextSloped;
                _smoothSpline = nextSmooth;
                _closedLoop = nextClosed;
                _density = nextDensity;
                _lengthScale = nextLenScale;
                _lengthRandomness = nextLenRand;
                _cornerWeight = nextCorner;
                _gapChance = nextGap;
                _eaveOutwardOffset = nextOutOff;
                _flipOutwardNormal = nextFlip;
                _randomSeed = nextSeed;
                _parentTransform = nextParent;
                SceneView.RepaintAll();
            }

            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(Application.isPlaying || totalArc < 0.25f || samples.Count < 2))
            {
                if (GUILayout.Button("生成屋檐冰凌", GUILayout.Height(28f)))
                {
                    GenerateEaveIcicles(samples);
                    GUIUtility.ExitGUI();
                }
            }

            DrawIcicleAppearanceSection(undoTarget);
        }

        private void DrawIcicleAppearanceSection(UnityEngine.Object undoTarget)
        {
            Material defaultMat = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_RefractiveIcicle.mat");
            Material activeMat = _customIcicleMaterial != null ? _customIcicleMaterial : defaultMat;
            if (activeMat == null) return;

            if (!VRCSnowEditorUI.DrawSectionHeader("PanelIcicleColor", "冰凌外观与配色", false))
            {
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.BeginHorizontal();
            bool hadCustomMat = _customIcicleMaterial != null;
            Material nextCustom = (Material)EditorGUILayout.ObjectField(
                new GUIContent("材质", "留空用公用材质；克隆独立材质可给单条屋檐单独改色。"),
                _customIcicleMaterial, typeof(Material), false);
            if (nextCustom != _customIcicleMaterial)
            {
                if (undoTarget != null) Undo.RecordObject(undoTarget, "Change Custom Icicle Material");
                _customIcicleMaterial = nextCustom;
                GUIUtility.ExitGUI();
            }
            if (hadCustomMat && GUILayout.Button("默认", EditorStyles.miniButton, GUILayout.Width(44f)))
            {
                if (undoTarget != null) Undo.RecordObject(undoTarget, "Reset Custom Icicle Material");
                _customIcicleMaterial = null;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();

            bool isIcicleShader = activeMat != null && activeMat.shader != null && activeMat.shader.name == "VRCSnow/Props/RefractiveIcicle";
            bool isDefaultShared = (_customIcicleMaterial == null || _customIcicleMaterial == defaultMat);
            if (!isIcicleShader)
            {
                EditorGUILayout.LabelField("所选材质不是专用冰凌材质，已禁用调参以防误改。", VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
            }
            else
            {
                EditorGUILayout.LabelField(
                    isDefaultShared ? "当前编辑公用材质" : $"当前编辑独立材质：{activeMat.name}",
                    VRCSnowEditorUI.MiniMutedStyle);
            }

            Renderer selIcicleRenderer = null;
            if (Selection.activeGameObject != null)
            {
                Renderer r = Selection.activeGameObject.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null
                    && r.sharedMaterial.shader.name == "VRCSnow/Props/RefractiveIcicle")
                {
                    selIcicleRenderer = r;
                }
            }

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(Application.isPlaying || !isIcicleShader))
            {
                if (GUILayout.Button("克隆独立材质", EditorStyles.miniButtonLeft))
                {
                    Material cloned = CloneCustomIcicleMaterial(activeMat);
                    if (cloned != null)
                    {
                        if (undoTarget != null) Undo.RecordObject(undoTarget, "Clone Custom Icicle Material");
                        _customIcicleMaterial = cloned;
                        if (selIcicleRenderer != null)
                        {
                            Undo.RecordObject(selIcicleRenderer, "Assign Custom Icicle Material");
                            selIcicleRenderer.sharedMaterial = cloned;
                            EditorUtility.SetDirty(selIcicleRenderer);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(selIcicleRenderer);
                            if (selIcicleRenderer.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(selIcicleRenderer.gameObject.scene);
                        }
                        SceneView.RepaintAll();
                        GUIUtility.ExitGUI();
                    }
                }
            }
            using (new EditorGUI.DisabledScope(selIcicleRenderer == null))
            {
                if (GUILayout.Button(new GUIContent("吸取选中", "在场景中选中冰凌物体后可吸取其材质进行编辑。"), EditorStyles.miniButtonMid))
                {
                    if (undoTarget != null) Undo.RecordObject(undoTarget, "Pick Selected Icicle Material");
                    Material picked = selIcicleRenderer.sharedMaterial;
                    _customIcicleMaterial = (picked == defaultMat) ? null : picked;
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(Application.isPlaying || selIcicleRenderer == null || !isIcicleShader))
            {
                if (GUILayout.Button(new GUIContent("赋给选中", "将当前冰凌材质赋给场景中选中的冰凌物体。"), EditorStyles.miniButtonRight))
                {
                    Undo.RecordObject(selIcicleRenderer, "Apply Icicle Material");
                    selIcicleRenderer.sharedMaterial = activeMat;
                    EditorUtility.SetDirty(selIcicleRenderer);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(selIcicleRenderer);
                    if (selIcicleRenderer.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(selIcicleRenderer.gameObject.scene);
                    SceneView.RepaintAll();
                }
            }
            EditorGUILayout.EndHorizontal();

            if (isIcicleShader)
            {
                VRCSnowEditorUI.DrawDivider();

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("清透", EditorStyles.miniButtonLeft))
                {
                    ApplyIcicleColorPreset(activeMat,
                        new Color(0.95f, 0.98f, 1.00f, 1f),
                        new Color(0.54f, 0.68f, 0.82f, 1f),
                        new Color(0.96f, 0.98f, 1.00f, 1f),
                        new Color(0.94f, 0.96f, 0.98f, 1f));
                }
                if (GUILayout.Button("冰蓝", EditorStyles.miniButtonMid))
                {
                    ApplyIcicleColorPreset(activeMat,
                        new Color(0.80f, 0.92f, 1.00f, 1f),
                        new Color(0.32f, 0.56f, 0.78f, 1f),
                        new Color(0.92f, 0.96f, 1.00f, 1f),
                        new Color(0.90f, 0.94f, 0.98f, 1f));
                }
                if (GUILayout.Button("暖琥珀", EditorStyles.miniButtonMid))
                {
                    ApplyIcicleColorPreset(activeMat,
                        new Color(1.00f, 0.90f, 0.76f, 1f),
                        new Color(0.74f, 0.48f, 0.26f, 1f),
                        new Color(1.00f, 0.95f, 0.88f, 1f),
                        new Color(0.96f, 0.92f, 0.88f, 1f));
                }
                if (GUILayout.Button("翠青", EditorStyles.miniButtonMid))
                {
                    ApplyIcicleColorPreset(activeMat,
                        new Color(0.68f, 0.96f, 0.91f, 1f),
                        new Color(0.18f, 0.58f, 0.62f, 1f),
                        new Color(0.88f, 0.99f, 0.96f, 1f),
                        new Color(0.88f, 0.94f, 0.95f, 1f));
                }
                if (GUILayout.Button("樱粉", EditorStyles.miniButtonRight))
                {
                    ApplyIcicleColorPreset(activeMat,
                        new Color(1.00f, 0.84f, 0.91f, 1f),
                        new Color(0.76f, 0.38f, 0.58f, 1f),
                        new Color(1.00f, 0.94f, 0.97f, 1f),
                        new Color(0.96f, 0.92f, 0.94f, 1f));
                }
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(2f);
                DrawIcicleColorProp(activeMat, "_IceTint", "冰体颜色", "冰凌主体的透明色调。");
                DrawIcicleColorProp(activeMat, "_DeepRimTint", "边缘深色", "厚冰边缘的吸收色调。");
                DrawIcicleColorProp(activeMat, "_CoreFrostTint", "内部霜芯色", "内部微弱气泡与白霜颜色。");
                DrawIcicleColorProp(activeMat, "_SnowCollarTint", "顶部雪边色", "冰凌贴近屋檐顶部的小段挂雪色。");

                VRCSnowEditorUI.DrawDivider();
                VRCSnowEditorUI.DrawMatSoftSlider(activeMat, "_RefractionStrength", "折射强度", 0f, 0.045f, "背景透过冰柱的弯曲折射强度；右侧可手输至 0.09。", 0f, 0.09f);
                VRCSnowEditorUI.DrawMatSoftSlider(activeMat, "_CoreCloudiness", "内部霜芯", 0f, 0.95f, "越低越透明，越高越偏白霜。", 0f, 0.95f);
                VRCSnowEditorUI.DrawMatSoftSlider(activeMat, "_FresnelStrength", "边缘反光", 0f, 2.5f, "右侧可手输至 6.0。", 0f, 6.0f);
                VRCSnowEditorUI.DrawMatSoftSlider(activeMat, "_SubsurfaceStrength", "透亮背光", 0f, 2.0f, "右侧可手输至 6.0。", 0f, 6.0f);
            }

            EditorGUILayout.EndVertical();
        }

        private static void DrawIcicleColorProp(Material mat, string prop, string label, string tooltip)
        {
            if (mat == null || !mat.HasProperty(prop)) return;
            Color cur = mat.GetColor(prop);
            EditorGUI.BeginChangeCheck();
            Color next = EditorGUILayout.ColorField(new GUIContent(label, tooltip), cur, true, false, false);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(mat, "Edit Icicle Color " + prop);
                mat.SetColor(prop, next);
                EditorUtility.SetDirty(mat);
                SceneView.RepaintAll();
            }
        }

        private static void ApplyIcicleColorPreset(Material mat, Color iceTint, Color deepRim, Color coreFrost, Color snowCollar)
        {
            if (mat == null) return;
            Undo.RecordObject(mat, "Apply VRCSnow Icicle Color Preset");
            if (mat.HasProperty("_IceTint")) mat.SetColor("_IceTint", iceTint);
            if (mat.HasProperty("_DeepRimTint")) mat.SetColor("_DeepRimTint", deepRim);
            if (mat.HasProperty("_CoreFrostTint")) mat.SetColor("_CoreFrostTint", coreFrost);
            if (mat.HasProperty("_SnowCollarTint")) mat.SetColor("_SnowCollarTint", snowCollar);
            EditorUtility.SetDirty(mat);
            SceneView.RepaintAll();
        }

        private static Material CloneCustomIcicleMaterial(Material source)
        {
            if (Application.isPlaying || source == null) return null;
            string outDir = VRCSnowAssetBuilder.MatDir + "/Converted";
            EnsureAssetFolder(outDir);
            string assetPath = AssetDatabase.GenerateUniqueAssetPath(outDir + "/M_VRCSnow_Icicle_Custom.mat");
            Material clone = new Material(source)
            {
                name = Path.GetFileNameWithoutExtension(assetPath)
            };
            AssetDatabase.CreateAsset(clone, assetPath);
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(clone);
            Debug.Log("[VRCSnow] Cloned custom icicle material -> " + assetPath);
            return clone;
        }

        public void OnSceneGUI(SceneView sv, EditorWindow hostWindow)
        {
            if (Application.isPlaying && _pickModeActive) _pickModeActive = false;
            if (!_pickModeActive && !_showPreviewGizmo) return;

            Event e = Event.current;
            if (_pickModeActive)
            {
                if ((e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
                    || (_curveMode == CurveMode.MultiPointSpline && e.type == EventType.MouseDown && e.button == 1 && !e.alt))
                {
                    _pickModeActive = false;
                    e.Use();
                    if (hostWindow != null) hostWindow.Repaint();
                    SceneView.RepaintAll();
                    return;
                }

                HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
                if (e.type == EventType.MouseDown && e.button == 0 && !e.alt)
                {
                    Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
                    Vector3 hitPos;
                    if (Physics.Raycast(ray, out RaycastHit hit, 250f, SolidRaycastMask))
                    {
                        hitPos = hit.point;
                    }
                    else
                    {
                        float fallbackY = _curveMode == CurveMode.TwoPointArc
                            ? (_hasPointA ? _pointA.y : 3.5f)
                            : (_splinePoints.Count > 0 ? _splinePoints[_splinePoints.Count - 1].y : 3.5f);
                        Plane fallbackPlane = new Plane(Vector3.up, new Vector3(0f, fallbackY, 0f));
                        if (fallbackPlane.Raycast(ray, out float enter) && enter > 0.1f)
                        {
                            hitPos = ray.GetPoint(Mathf.Min(enter, 80f));
                        }
                        else
                        {
                            float fallbackDist = (sv != null && sv.camera != null)
                                ? Mathf.Clamp(Vector3.Distance(sv.camera.transform.position, sv.pivot), 2f, 30f)
                                : 8f;
                            hitPos = ray.GetPoint(fallbackDist);
                        }
                    }

                    if (hostWindow != null) Undo.RecordObject(hostWindow, "Pick Eave Icicle Point");
                    if (_curveMode == CurveMode.TwoPointArc)
                    {
                        if (!_hasPointA)
                        {
                            _pointA = hitPos;
                            _hasPointA = true;
                        }
                        else
                        {
                            _pointB = _allowSlopedEave ? hitPos : new Vector3(hitPos.x, _pointA.y, hitPos.z);
                            _pickModeActive = false;
                        }
                    }
                    else
                    {
                        _splinePoints.Add(hitPos);
                    }

                    e.Use();
                    if (hostWindow != null) hostWindow.Repaint();
                }
            }

            if (!_showPreviewGizmo) return;

            if (_curveMode == CurveMode.TwoPointArc)
            {
                EditorGUI.BeginChangeCheck();
                Vector3 newA = Handles.PositionHandle(_pointA, Quaternion.identity);
                Vector3 newB = Handles.PositionHandle(_pointB, Quaternion.identity);
                if (EditorGUI.EndChangeCheck())
                {
                    if (hostWindow != null) Undo.RecordObject(hostWindow, "Move Eave Point");
                    _pointA = newA;
                    _pointB = newB;
                    if (hostWindow != null) hostWindow.Repaint();
                }

                Vector3 visMid = ComputeTwoPointVisualMidpoint();
                EditorGUI.BeginChangeCheck();
                float handleSz = HandleUtility.GetHandleSize(visMid) * 0.14f;
                Handles.color = new Color(0.65f, 0.90f, 1.0f, 0.95f);
                Vector3 newMid = Handles.FreeMoveHandle(visMid, handleSz, Vector3.zero, Handles.SphereHandleCap);
                if (EditorGUI.EndChangeCheck())
                {
                    if (hostWindow != null) Undo.RecordObject(hostWindow, "Bend Eave Midpoint");
                    ApplyVisualMidpointHandle(newMid);
                    if (hostWindow != null) hostWindow.Repaint();
                }
                Handles.Label(_pointA + Vector3.up * 0.22f, "A");
                Handles.Label(visMid + Vector3.up * 0.24f, $"M (拱 {_arcVerticalArch:+0.00;-0.00;0.00}m)");
                Handles.Label(_pointB + Vector3.up * 0.22f, "B");
            }
            else
            {
                for (int i = 0; i < _splinePoints.Count; i++)
                {
                    EditorGUI.BeginChangeCheck();
                    Vector3 np = Handles.PositionHandle(_splinePoints[i], Quaternion.identity);
                    if (EditorGUI.EndChangeCheck())
                    {
                        if (hostWindow != null) Undo.RecordObject(hostWindow, "Move Eave Spline Point");
                        _splinePoints[i] = np;
                        if (hostWindow != null) hostWindow.Repaint();
                    }
                    Handles.Label(_splinePoints[i] + Vector3.up * 0.22f, $"P{i}");
                }
            }

            List<EaveSample> samples = SampleCurvePoints();
            if (samples.Count < 2) return;

            Vector3[] topLine = new Vector3[samples.Count];
            Vector3[] botLine = new Vector3[samples.Count];
            float previewDrop = 0.65f * _lengthScale;
            for (int i = 0; i < samples.Count; i++)
            {
                Vector3 top = samples[i].WorldPos + samples[i].OutNormalXZ * _eaveOutwardOffset;
                topLine[i] = top;
                botLine[i] = top + Vector3.down * previewDrop;
            }

            Handles.color = new Color(0.66f, 0.90f, 1.0f, 0.95f);
            Handles.DrawAAPolyLine(3f, topLine);

            Color fillCol = new Color(0.70f, 0.92f, 1.0f, 0.14f);
            for (int i = 0; i < samples.Count - 1; i++)
            {
                Handles.DrawSolidRectangleWithOutline(
                    new[] { topLine[i], topLine[i + 1], botLine[i + 1], botLine[i] },
                    fillCol,
                    Color.clear);
            }
            Handles.color = new Color(0.68f, 0.90f, 1.0f, 0.45f);
            Handles.DrawAAPolyLine(1.5f, botLine);
        }

        private void GenerateEaveIcicles(List<EaveSample> samples)
        {
            if (Application.isPlaying) return;
            bool customValid = _customIcicleMaterial != null
                && _customIcicleMaterial.shader != null
                && _customIcicleMaterial.shader.name == "VRCSnow/Props/RefractiveIcicle";
            if (_customIcicleMaterial != null && !customValid)
            {
                Debug.LogWarning($"[VRCSnow] Selected custom material '{_customIcicleMaterial.name}' does not use VRCSnow/Props/RefractiveIcicle; falling back to default M_VRCSnow_RefractiveIcicle.mat.");
            }
            Material matIcicle = customValid
                ? _customIcicleMaterial
                : AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_RefractiveIcicle.mat");
            if (matIcicle == null)
            {
                EditorUtility.DisplayDialog("VRCSnow", "未找到冰凌材质 M_VRCSnow_RefractiveIcicle.mat，请先重建核心资产。", "确定");
                return;
            }

            bool isClosed = (_curveMode == CurveMode.MultiPointSpline && _closedLoop && _splinePoints.Count >= 3);
            float totalArc = samples[samples.Count - 1].ArcDist;
            Vector3 rootPos = Vector3.zero;
            for (int i = 0; i < samples.Count; i++)
            {
                rootPos += samples[i].WorldPos + samples[i].OutNormalXZ * _eaveOutwardOffset;
            }
            rootPos /= samples.Count;

            EnsureAssetFolder(GenMeshDir);
            string meshPath = AssetDatabase.GenerateUniqueAssetPath($"{GenMeshDir}/Mesh_SnowEaveIcicles.asset");
            Mesh mesh = BuildRandomizedEaveIcicleMesh(
                samples, rootPos, _eaveOutwardOffset, isClosed,
                _density, _lengthScale, _lengthRandomness, _cornerWeight, _gapChance, _randomSeed, meshPath);

            if (mesh == null)
            {
                EditorUtility.DisplayDialog("VRCSnow 冰凌生成失败", "缺少屋檐冰凌基础模型文件（Assets/VRCSnowSystem/Models/SM_VRCSnow_Icicle*.obj），请检查插件是否完整导入。", "确定");
                return;
            }

            string uniqueName = Path.GetFileNameWithoutExtension(meshPath);
            GameObject go = new GameObject($"VRCSnow_EaveIcicles_{totalArc:F1}m_{uniqueName}");
            go.transform.position = rootPos;
            go.transform.rotation = Quaternion.identity;
            if (_parentTransform != null)
            {
                // Preserve exact world scale & orientation even if parent roof has non-uniform scale or rotation!
                go.transform.SetParent(_parentTransform, true);
            }
            go.layer = 1; // TransparentFX: never confuses overhead roof occlusion camera!
            // Explicitly clear BatchingStatic so vertex-stage melt scaling never shifts to world origin (P2-5)
            GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(go) & ~StaticEditorFlags.BatchingStatic);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = matIcicle;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            Undo.RegisterCreatedObjectUndo(go, "Generate Eave Icicle Curtain");
            Selection.activeGameObject = go;
            AssetDatabase.SaveAssets();
            Debug.Log($"[VRCSnow] Generated randomized Houdini VDB eave icicle curtain ({totalArc:F2}m, {mesh.vertexCount} verts) -> {go.name}");
        }
    }

    /// <summary>
    /// Menu shortcut that opens the unified Control Panel directly on the Eave Icicle Curtain tab
    /// (prevents duplicate SceneView gizmo handles from restored standalone window layouts).
    /// </summary>
    public static class VRCSnowEaveIcicleToolMenu
    {
        [MenuItem("Tools/VRCSnow/屋檐冰凌拉线工具", false, 12)]
        public static void OpenWindow()
        {
            VRCSnowControlPanelWindow.OpenTab(2);
        }
    }
}
#endif
