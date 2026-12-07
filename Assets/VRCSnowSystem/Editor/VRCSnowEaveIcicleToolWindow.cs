#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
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
            new GUIContent("两点弧线 (A → B)", "点选屋檐两端 A/B，支持直线屋檐、斜檐或拖动中点 M 贴合中式翘角弧檐。"),
            new GUIContent("多点曲线 / 环形", "在场景中沿任意 L 形、折线、八角亭或整圈屋檐连续点选生成随机冰凌帘。")
        };

        private CurveMode _curveMode = CurveMode.TwoPointArc;
        private bool _pickModeActive;
        private bool _showPreviewGizmo = true;
        private bool _hasPointA;

        private Vector3 _pointA = new Vector3(-3.6f, 3.74f, -3.72f);
        private Vector3 _pointB = new Vector3( 3.6f, 3.74f, -3.72f);
        private float _arcVerticalArch = 0.0f;
        private float _arcHorizontalBulge = 0.0f;

        private readonly List<Vector3> _splinePoints = new List<Vector3>
        {
            new Vector3(-3.6f, 3.74f, -3.72f),
            new Vector3( 0.0f, 3.74f, -3.72f),
            new Vector3( 3.6f, 3.74f, -3.72f)
        };
        private bool _smoothSpline = false;
        private bool _closedLoop = false;

        // Randomized organic icicle curtain scatter controls
        private float _density = 0.85f;            // 0.3=sparse natural clusters, 1.0=rich winter curtain, 1.4=heavy blizzard curtain
        private float _lengthScale = 1.0f;         // Master icicle curtain vertical length multiplier
        private float _lengthRandomness = 0.45f;   // Wild natural height variance across segments (0..0.7)
        private float _cornerWeight = 0.55f;       // Extra heavy waterfall icicles near roof corners / drip chutes
        private float _gapChance = 0.16f;          // Organic bare eave breathing gaps between clusters
        private float _eaveOutwardOffset = 0.02f;
        private bool _flipOutwardNormal = false;
        private bool _allowSlopedEave = true;
        private int _randomSeed = 2026153;
        private Transform _parentTransform;
        private Material _customIcicleMaterial;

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
            _arcVerticalArch = Mathf.Clamp(delta.y, -4.0f, 4.0f);
            _arcHorizontalBulge = Mathf.Clamp(Vector3.Dot(new Vector3(delta.x, 0f, delta.z), outDir), -8.0f, 8.0f);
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
            List<Vector3> outRoots = new List<Vector3>(8192);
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
                    // Per-vertex exact eave attachment root (TEXCOORD1) -> zero horizontal drift when icicles melt!
                    outRoots.Add((sp.WorldPos + sp.OutNormalXZ * outwardOffset) - rootPos);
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
                string dir = Path.GetDirectoryName(saveAssetPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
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

        public void DrawGUI()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("屋檐形状", "两点弧线适合直线、斜檐或中式飞檐翘角；多点曲线适合 L 形折线、八角亭或整圈屋檐。"));
            int nextMode = GUILayout.Toolbar((int)_curveMode, ModeItems, GUILayout.Height(21f));
            if (nextMode != (int)_curveMode)
            {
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
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(3f);

            EditorGUILayout.BeginHorizontal();
            string pickLabel = _curveMode == CurveMode.TwoPointArc
                ? (_pickModeActive ? "正在点选 A → B（点击退出）" : "在场景中点选 A → B")
                : (_pickModeActive ? "正在连续点选控制点（右键/Esc 结束）" : "在场景中连续点选屋檐");
            bool nextPick = GUILayout.Toggle(_pickModeActive, pickLabel, EditorStyles.miniButtonLeft, GUILayout.Height(24f));
            if (nextPick != _pickModeActive)
            {
                _pickModeActive = nextPick;
                if (_pickModeActive)
                {
                    _hasPointA = false;
                    _showPreviewGizmo = true;
                }
                SceneView.RepaintAll();
            }

            bool nextPreview = GUILayout.Toggle(_showPreviewGizmo, "预览线", EditorStyles.miniButtonRight, GUILayout.Width(58f), GUILayout.Height(24f));
            if (nextPreview != _showPreviewGizmo)
            {
                _showPreviewGizmo = nextPreview;
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();

            if (_pickModeActive)
            {
                string hint = _curveMode == CurveMode.TwoPointArc
                    ? (!_hasPointA ? "步骤 1/2：请在 Scene 视口左键点击屋檐起点 A（按 Esc 取消）。" : "步骤 2/2：请点击屋檐终点 B，随后可拖中点 M 贴合弧形屋檐。")
                    : $"连续点选模式：左键沿屋檐添加控制点（当前 {_splinePoints.Count} 个），右键或 Esc 完成。";
                EditorGUILayout.LabelField(hint, VRCSnowEditorUI.WordWrapMiniStyle);
            }

            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUI.BeginChangeCheck();
            if (_curveMode == CurveMode.TwoPointArc)
            {
                _pointA = EditorGUILayout.Vector3Field("起点 A", _pointA);
                _pointB = EditorGUILayout.Vector3Field("终点 B", _pointB);
                _arcVerticalArch = EditorGUILayout.Slider("竖向拱度 (m)", _arcVerticalArch, -3.5f, 3.5f);
                _arcHorizontalBulge = EditorGUILayout.Slider("水平弧度 (m)", _arcHorizontalBulge, -6.0f, 6.0f);
                _allowSlopedEave = EditorGUILayout.Toggle("允许斜屋檐高差", _allowSlopedEave);
            }
            else
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("删末点", EditorStyles.miniButtonLeft) && _splinePoints.Count > 0)
                {
                    _splinePoints.RemoveAt(_splinePoints.Count - 1);
                    SceneView.RepaintAll();
                }
                if (GUILayout.Button("清空重画", EditorStyles.miniButtonMid))
                {
                    _splinePoints.Clear();
                    _pickModeActive = true;
                    _showPreviewGizmo = true;
                    SceneView.RepaintAll();
                }
                if (GUILayout.Button("反转顺序", EditorStyles.miniButtonRight) && _splinePoints.Count >= 2)
                {
                    _splinePoints.Reverse();
                    SceneView.RepaintAll();
                }
                EditorGUILayout.EndHorizontal();
                _smoothSpline = EditorGUILayout.Toggle("Catmull-Rom 圆滑曲线", _smoothSpline);
                using (new EditorGUI.DisabledScope(_splinePoints.Count < 3))
                {
                    _closedLoop = EditorGUILayout.Toggle("闭合环形（整圈凉亭）", _closedLoop);
                }
            }

            List<EaveSample> samples = SampleCurvePoints();
            float totalArc = samples.Count > 1 ? samples[samples.Count - 1].ArcDist : 0f;
            EditorGUILayout.LabelField($"屋檐弧长：{totalArc:F2} m（生成后自动合并为 1 个低 DrawCall 网格）", VRCSnowEditorUI.MiniMutedStyle);

            VRCSnowEditorUI.DrawDivider();

            _density = EditorGUILayout.Slider(new GUIContent("冰凌散布密度", "越低越稀疏自然，越高越密集成片。"), _density, 0.35f, 1.50f);
            _lengthScale = EditorGUILayout.Slider(new GUIContent("整体垂挂长度倍率", "控制冰凌帘整体垂落长度。"), _lengthScale, 0.45f, 1.85f);
            _lengthRandomness = EditorGUILayout.Slider(new GUIContent("长短随机落差", "模拟现实融雪冰凌高低参差的极强随机感。"), _lengthRandomness, 0.0f, 0.68f);
            _cornerWeight = EditorGUILayout.Slider(new GUIContent("檐角/排水口厚冰权重", "屋檐转角与排水汇流处自然垂挂更长更厚的大冰帘。"), _cornerWeight, 0.0f, 1.0f);
            _gapChance = EditorGUILayout.Slider(new GUIContent("自然留白空隙概率", "随机留出未结冰的屋檐空隙，彻底消除机械重复感。"), _gapChance, 0.0f, 0.55f);
            _eaveOutwardOffset = EditorGUILayout.Slider(new GUIContent("外推偏移 (m)", "沿屋檐外法线微调，贴合雪檐边缘不穿模。"), _eaveOutwardOffset, -0.15f, 0.30f);
            _flipOutwardNormal = EditorGUILayout.Toggle("翻转朝向", _flipOutwardNormal);

            EditorGUILayout.BeginHorizontal();
            _randomSeed = EditorGUILayout.IntField("随机分布种子", _randomSeed);
            if (GUILayout.Button("换一批随机", EditorStyles.miniButton, GUILayout.Width(76f)))
            {
                _randomSeed = UnityEngine.Random.Range(10000, 999999);
            }
            EditorGUILayout.EndHorizontal();

            _parentTransform = (Transform)EditorGUILayout.ObjectField("挂靠父物体 (可选)", _parentTransform, typeof(Transform), true);

            if (EditorGUI.EndChangeCheck())
            {
                SceneView.RepaintAll();
            }

            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(totalArc < 0.25f || samples.Count < 2))
            {
                if (GUILayout.Button("沿屋檐生成随机融合冰凌帘（单 Mesh）", GUILayout.Height(28f)))
                {
                    GenerateEaveIcicles(samples);
                    GUIUtility.ExitGUI();
                }
            }

            DrawIcicleAppearanceSection();
        }

        private void DrawIcicleAppearanceSection()
        {
            Material defaultMat = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_RefractiveIcicle.mat");
            Material activeMat = _customIcicleMaterial != null ? _customIcicleMaterial : defaultMat;
            if (activeMat == null) return;

            if (!VRCSnowEditorUI.DrawSectionHeader("PanelIcicleColor", "冰凌配色与材质外观（支持自定义颜色与独立材质）", true))
            {
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.BeginHorizontal();
            _customIcicleMaterial = (Material)EditorGUILayout.ObjectField(
                new GUIContent("冰凌材质槽", "留空默认使用公用 M_VRCSnow_RefractiveIcicle；拖入或克隆独立材质可让不同屋檐拥有不同颜色。"),
                _customIcicleMaterial, typeof(Material), false);
            if (_customIcicleMaterial != null && GUILayout.Button("用默认", EditorStyles.miniButton, GUILayout.Width(52f)))
            {
                _customIcicleMaterial = null;
                activeMat = defaultMat;
            }
            EditorGUILayout.EndHorizontal();

            bool isDefaultShared = (_customIcicleMaterial == null || _customIcicleMaterial == defaultMat);
            EditorGUILayout.LabelField(
                isDefaultShared
                    ? "当前编辑公用冰凌材质（修改将同步影响所有使用默认材质的冰凌）。"
                    : $"当前编辑独立冰凌材质：{activeMat.name}（仅影响使用此材质的屋檐）。",
                VRCSnowEditorUI.MiniMutedStyle);

            // Check if current Hierarchy selection is an icicle object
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
            if (GUILayout.Button(new GUIContent("克隆独立冰凌材质", "复制一份独立材质到 Materials/Converted/，让单条屋檐自由改色不串色。"), EditorStyles.miniButtonLeft))
            {
                Material cloned = CloneCustomIcicleMaterial(activeMat);
                if (cloned != null)
                {
                    _customIcicleMaterial = cloned;
                    if (selIcicleRenderer != null)
                    {
                        Undo.RecordObject(selIcicleRenderer, "Assign Custom Icicle Material");
                        selIcicleRenderer.sharedMaterial = cloned;
                        EditorUtility.SetDirty(selIcicleRenderer);
                    }
                    SceneView.RepaintAll();
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(selIcicleRenderer == null))
            {
                if (GUILayout.Button(new GUIContent("吸取选中冰凌", "载入当前选中冰凌物体正在使用的材质。"), EditorStyles.miniButtonMid))
                {
                    _customIcicleMaterial = selIcicleRenderer.sharedMaterial;
                    activeMat = _customIcicleMaterial;
                }
                if (GUILayout.Button(new GUIContent("赋给选中冰凌", "将当前冰凌材质直接赋给场景中选中的冰凌物体。"), EditorStyles.miniButtonRight))
                {
                    Undo.RecordObject(selIcicleRenderer, "Apply Icicle Material");
                    selIcicleRenderer.sharedMaterial = activeMat;
                    EditorUtility.SetDirty(selIcicleRenderer);
                    SceneView.RepaintAll();
                }
            }
            EditorGUILayout.EndHorizontal();

            VRCSnowEditorUI.DrawDivider();

            EditorGUILayout.LabelField("一键冰凌色系预设：", EditorStyles.miniBoldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("清透冰蓝", EditorStyles.miniButtonLeft))
            {
                ApplyIcicleColorPreset(activeMat,
                    new Color(0.76f, 0.90f, 1.00f, 1f),
                    new Color(0.34f, 0.54f, 0.74f, 1f),
                    new Color(0.92f, 0.96f, 1.00f, 1f),
                    new Color(0.87f, 0.90f, 0.95f, 1f));
            }
            if (GUILayout.Button("纯白水晶", EditorStyles.miniButtonMid))
            {
                ApplyIcicleColorPreset(activeMat,
                    new Color(0.95f, 0.97f, 1.00f, 1f),
                    new Color(0.68f, 0.74f, 0.82f, 1f),
                    new Color(0.98f, 0.99f, 1.00f, 1f),
                    new Color(0.95f, 0.96f, 0.98f, 1f));
            }
            if (GUILayout.Button("暖灯琥珀", EditorStyles.miniButtonMid))
            {
                ApplyIcicleColorPreset(activeMat,
                    new Color(1.00f, 0.89f, 0.74f, 1f),
                    new Color(0.74f, 0.48f, 0.26f, 1f),
                    new Color(1.00f, 0.95f, 0.88f, 1f),
                    new Color(0.96f, 0.92f, 0.88f, 1f));
            }
            if (GUILayout.Button("极光翠青", EditorStyles.miniButtonMid))
            {
                ApplyIcicleColorPreset(activeMat,
                    new Color(0.62f, 0.96f, 0.90f, 1f),
                    new Color(0.18f, 0.58f, 0.62f, 1f),
                    new Color(0.86f, 0.99f, 0.96f, 1f),
                    new Color(0.85f, 0.93f, 0.94f, 1f));
            }
            if (GUILayout.Button("樱粉幻想", EditorStyles.miniButtonRight))
            {
                ApplyIcicleColorPreset(activeMat,
                    new Color(1.00f, 0.80f, 0.89f, 1f),
                    new Color(0.76f, 0.38f, 0.58f, 1f),
                    new Color(1.00f, 0.93f, 0.96f, 1f),
                    new Color(0.96f, 0.91f, 0.94f, 1f));
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(2f);
            DrawIcicleColorProp(activeMat, "_IceTint", "主体清透冰色", "冰凌折射主体的清透色调。");
            DrawIcicleColorProp(activeMat, "_DeepRimTint", "厚冰边缘吸收色", "冰柱厚实边缘的比尔-朗伯深层吸收色。");
            DrawIcicleColorProp(activeMat, "_CoreFrostTint", "内部霜芯气泡色", "冰柱内部冻结气泡与霜芯的颜色。");
            DrawIcicleColorProp(activeMat, "_SnowCollarTint", "顶部雪融领口色", "冰凌贴近屋檐顶部挂雪融冰过渡区颜色。");

            VRCSnowEditorUI.DrawDivider();
            VRCSnowEditorUI.DrawMatSoftSlider(activeMat, "_CoreCloudiness", "内部霜芯乳白度", 0f, 0.95f, "控制内部冻霜不透明度（越低越像透明玻璃冰）。", 0f, 0.95f);
            VRCSnowEditorUI.DrawMatSoftSlider(activeMat, "_FresnelStrength", "镜面冰缘反光", 0f, 2.5f, "控制冰柱边缘湿润镜面高光；右侧可手输至 6.0。", 0f, 6.0f);
            VRCSnowEditorUI.DrawMatSoftSlider(activeMat, "_SubsurfaceStrength", "逆光透亮辉光", 0f, 2.0f, "控制迎光/背光时的通透散射亮感；右侧可手输至 6.0。", 0f, 6.0f);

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
            if (source == null) return null;
            string outDir = VRCSnowAssetBuilder.MatDir + "/Converted";
            if (!Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }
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
                        fallbackPlane.Raycast(ray, out float enter);
                        hitPos = ray.GetPoint(Mathf.Clamp(enter, 1f, 80f));
                    }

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
            Material matIcicle = _customIcicleMaterial != null
                ? _customIcicleMaterial
                : AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_RefractiveIcicle.mat");
            if (matIcicle == null)
            {
                EditorUtility.DisplayDialog("VRCSnow", "未找到冰凌材质 M_VRCSnow_RefractiveIcicle.mat，请先执行一键生成核心资产。", "确定");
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

            if (!Directory.Exists(GenMeshDir))
            {
                Directory.CreateDirectory(GenMeshDir);
            }
            string meshPath = AssetDatabase.GenerateUniqueAssetPath($"{GenMeshDir}/Mesh_SnowEaveIcicles.asset");
            Mesh mesh = BuildRandomizedEaveIcicleMesh(
                samples, rootPos, _eaveOutwardOffset, isClosed,
                _density, _lengthScale, _lengthRandomness, _cornerWeight, _gapChance, _randomSeed, meshPath);

            if (mesh == null) return;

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
        [MenuItem("Tools/VRCSnow/屋檐冰凌拉线工具", false, 11)]
        public static void OpenWindow()
        {
            VRCSnowControlPanelWindow.OpenTab(2);
        }
    }
}
#endif
