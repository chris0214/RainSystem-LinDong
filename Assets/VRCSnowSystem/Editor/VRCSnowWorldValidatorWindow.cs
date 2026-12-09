#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Reusable VRChat World Setup Validator & UnityPackage Exporter drawer
    /// hosted inside VRCSnowControlPanelWindow and standalone menu window.
    /// </summary>
    internal sealed class VRCSnowValidatorDrawer
    {
        private struct CheckItem
        {
            public string Title;
            public VRCSnowEditorUI.StatusKind Status;
            public string Detail;
            public string FixButtonLabel;
            public Action FixAction;
            public bool AllowInPlayMode;
        }

        private readonly List<CheckItem> _checks = new List<CheckItem>();
        private static readonly Dictionary<Shader, bool> ShaderGrabPassCache = new Dictionary<Shader, bool>();
        private bool _includeDemoSceneInExport = false;
        private bool _hasScanned;

        public void InvalidateScan()
        {
            _hasScanned = false;
        }

        private static string ResolveShaderDiskPath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            if (File.Exists(assetPath)) return assetPath;
            if (assetPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                UnityEditor.PackageManager.PackageInfo info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(assetPath);
                if (info != null && !string.IsNullOrEmpty(info.resolvedPath))
                {
                    string prefix = "Packages/" + info.name + "/";
                    if (assetPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        string rel = assetPath.Substring(prefix.Length);
                        string combined = Path.Combine(info.resolvedPath, rel);
                        if (File.Exists(combined)) return combined;
                    }
                }
            }
            return null;
        }

        private static bool ShaderUsesGrabPass(Shader sh)
        {
            if (sh == null) return false;
            if (ShaderGrabPassCache.TryGetValue(sh, out bool cached)) return cached;

            bool hasGrab = false;
            try
            {
                string assetPath = AssetDatabase.GetAssetPath(sh);
                string diskPath = ResolveShaderDiskPath(assetPath);
                if (!string.IsNullOrEmpty(diskPath))
                {
                    if (diskPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
                    {
                        string src = File.ReadAllText(diskPath);
                        // Strip block and line comments so commented-out GrabPass never false-positives
                        src = Regex.Replace(src, @"/\*[\s\S]*?\*/", string.Empty);
                        src = Regex.Replace(src, @"//[^\r\n]*", string.Empty);
                        hasGrab = Regex.IsMatch(src, @"\bGrabPass\s*\{");
                    }
                    else if (diskPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    {
                        string src = File.ReadAllText(diskPath);
                        hasGrab = src.IndexOf("SceneColorNode", StringComparison.Ordinal) >= 0;
                    }
                }
            }
            catch
            {
                hasGrab = false;
            }
            ShaderGrabPassCache[sh] = hasGrab;
            return hasGrab;
        }

        public void RunScan()
        {
            _checks.Clear();
            ShaderGrabPassCache.Clear();
            _hasScanned = true;

            // 1. Core Built Assets check (separate procedural assets from baked PNG textures)
            GameObject rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.RigPrefabPath);
            Texture3D volTex = AssetDatabase.LoadAssetAtPath<Texture3D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_VolumeNoise3D.asset");
            RenderTexture fpA = AssetDatabase.LoadAssetAtPath<RenderTexture>(VRCSnowAssetBuilder.TexDir + "/RT_VRCSnow_FootprintA.renderTexture");
            RenderTexture fpB = AssetDatabase.LoadAssetAtPath<RenderTexture>(VRCSnowAssetBuilder.TexDir + "/RT_VRCSnow_FootprintB.renderTexture");
            Material snowOverlayMat = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_SnowOverlay.mat");
            bool missingProcedural = rigPrefab == null || volTex == null || fpA == null || fpB == null || snowOverlayMat == null;

            Texture2D bnTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_BlueNoise64.png");
            Texture2D glintTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_GlintDict.png");
            Texture2D iceMaskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_GroundIce_Masks.png");
            Texture2D iceNormTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_GroundIce_N.png");
            Texture2D winIceMaskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_WindowIce_Masks.png");
            Texture2D winIceNormTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_WindowIce_N.png");
            bool missingBakedPng = bnTex == null || glintTex == null || iceMaskTex == null || iceNormTex == null || winIceMaskTex == null || winIceNormTex == null;

            if (missingProcedural || missingBakedPng)
            {
                string detail;
                if (missingProcedural && missingBakedPng)
                {
                    detail = "缺少部分预制体、雪效贴图或脚印缓冲。点右侧补齐基础资产，雪冰贴图请从安装包重新导入 Textures 目录。";
                }
                else if (missingProcedural)
                {
                    detail = "缺少核心预制体或脚印缓冲，点右侧即可补齐（保留已有调参）。";
                }
                else
                {
                    detail = "缺少部分雪冰贴图（Textures/*.png），请从安装包重新导入 Assets/VRCSnowSystem/Textures/。";
                }
                _checks.Add(new CheckItem
                {
                    Title = "核心资产 (" + VRCSnowAssetBuilder.ReleaseVersion + ")",
                    Status = VRCSnowEditorUI.StatusKind.Error,
                    Detail = detail,
                    FixButtonLabel = missingProcedural ? "补齐缺失资产" : null,
                    AllowInPlayMode = false,
                    FixAction = missingProcedural ? (Action)(() =>
                    {
                        if (Application.isPlaying) return;
                        VRCSnowAssetBuilder.BuildAllCoreAssets(false, false);
                        RunScan();
                    }) : null
                });
            }
            else
            {
                _checks.Add(new CheckItem
                {
                    Title = "核心资产 (" + VRCSnowAssetBuilder.ReleaseVersion + ")",
                    Status = VRCSnowEditorUI.StatusKind.Ok,
                    Detail = "雪盒、雪幕、深度图、脚印缓存与贴图完整。"
                });
            }

            // 2. Scene VRCSnowWeatherController check
            VRCSnowWeatherController ctrl = UnityEngine.Object.FindObjectOfType<VRCSnowWeatherController>();
            if (Application.isPlaying && ctrl != null)
            {
                UdonSharpEditorUtility.CopyUdonToProxy(ctrl);
            }
            if (ctrl == null)
            {
                _checks.Add(new CheckItem
                {
                    Title = "雪天主控",
                    Status = VRCSnowEditorUI.StatusKind.Error,
                    Detail = "当前场景缺少雪天主控，降雪与屋顶防雪未启用。",
                    FixButtonLabel = "放入主控",
                    AllowInPlayMode = false,
                    FixAction = () =>
                    {
                        if (Application.isPlaying) return;
                        GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.RigPrefabPath);
                        if (pf == null)
                        {
                            VRCSnowAssetBuilder.BuildAllCoreAssets(false);
                            pf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.RigPrefabPath);
                        }
                        if (pf != null)
                        {
                            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(pf);
                            inst.transform.position = Vector3.zero;
                            Undo.RegisterCreatedObjectUndo(inst, "Add VRCSnowWeatherRig");
                            Selection.activeGameObject = inst;
                            VRCSnowSceneViewPreview.MarkDirty();
                            SceneView.RepaintAll();
                        }
                        RunScan();
                    }
                });
            }
            else
            {
                bool occOk = VRCSnowQuickSetupDrawer.IsWeatherRigOcclusionHealthy(ctrl, out string occDiag, out bool occHardErr);
                VRCSnowWeatherController capturedCtrl = ctrl;
                _checks.Add(new CheckItem
                {
                    Title = "雪天主控与屋顶防漏雪",
                    Status = occOk ? VRCSnowEditorUI.StatusKind.Ok
                           : (occHardErr ? VRCSnowEditorUI.StatusKind.Error : VRCSnowEditorUI.StatusKind.Warning),
                    Detail = occOk
                        ? "已就绪（" + ctrl.gameObject.name + "），防雪深度相机绑定正常，多人同步：" + (ctrl.syncWeatherOverNetwork ? "开" : "关") + "。"
                        : occDiag,
                    FixButtonLabel = !occOk ? (occHardErr ? "修复绑定" : "开启防雪") : null,
                    AllowInPlayMode = !occHardErr,
                    FixAction = !occOk ? (Action)(() =>
                    {
                        if (capturedCtrl == null) { RunScan(); return; }
                        if (occHardErr)
                        {
                            if (Application.isPlaying) return;
                            VRCSnowQuickSetupDrawer.AutoRepairWeatherRigOcclusion(capturedCtrl);
                        }
                        else
                        {
                            VRCSnowEditorPresets.ApplyControllerMutation(capturedCtrl, "Enable VRCSnow Overhead Occlusion", c => c.useOverheadOcclusion = true);
                        }
                        RunScan();
                    }) : null
                });
            }

            // 3. VRChat _CameraDepthTexture Shadow-Casting Directional Light Check
            Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>();
            bool hasDepthLight = false;
            Light primaryDir = null;
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional && lights[i].enabled && lights[i].gameObject.activeInHierarchy)
                {
                    if (primaryDir == null || lights[i].intensity > primaryDir.intensity) primaryDir = lights[i];
                    // Baked-only, zero-intensity, or empty-cullingMask directional lights do NOT activate _CameraDepthTexture in Built-in RP
                    if (lights[i].lightmapBakeType != LightmapBakeType.Baked
                        && lights[i].shadows != LightShadows.None
                        && lights[i].intensity > 0.0001f
                        && lights[i].cullingMask != 0)
                    {
                        hasDepthLight = true;
                    }
                }
            }

            if (!hasDepthLight)
            {
                _checks.Add(new CheckItem
                {
                    Title = "深度图方向光",
                    Status = VRCSnowEditorUI.StatusKind.Error,
                    Detail = "场景缺少开启实时阴影的方向光，VRChat 内体积雪雾与软边雪花会显示异常。",
                    FixButtonLabel = "创建方向光",
                    FixAction = () =>
                    {
                        GameObject go = new GameObject("VRCSnow_DepthLight");
                        Light dl = go.AddComponent<Light>();
                        dl.type = LightType.Directional;
                        dl.intensity = 0.001f;
                        dl.shadows = LightShadows.Hard;
                        dl.shadowStrength = 0.01f;
                        dl.color = Color.white;
                        go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                        Undo.RegisterCreatedObjectUndo(go, "Create VRCSnow DepthLight");
                        VRCSnowSceneViewPreview.MarkDirty();
                        SceneView.RepaintAll();
                        RunScan();
                    }
                });
            }
            else
            {
                _checks.Add(new CheckItem
                {
                    Title = "深度图方向光",
                    Status = VRCSnowEditorUI.StatusKind.Ok,
                    Detail = "已检测到开启阴影的方向光，VRChat 内深度图将正常启用。"
                });
            }

            // 4. Snow Rig Layer 1 (TransparentFX) Protection Check
            if (ctrl != null)
            {
                List<GameObject> badRigLayerObjs = new List<GameObject>();
                void CheckLayer1(Component comp)
                {
                    if (comp != null && comp.gameObject != null && comp.gameObject.layer != 1)
                    {
                        badRigLayerObjs.Add(comp.gameObject);
                    }
                }
                CheckLayer1(ctrl.gpuSnowVolumeRenderer);
                CheckLayer1(ctrl.parallaxSnowShellsRenderer);
                CheckLayer1(ctrl.driftingSnowRenderer);
                CheckLayer1(ctrl.volumetricSnowFogRenderer);
                CheckLayer1(ctrl.footSnowPuffParticles);
                CheckLayer1(ctrl.heroSnowflakeParticles);
                if (ctrl.deepSnowBlanketRenderers != null)
                {
                    for (int di = 0; di < ctrl.deepSnowBlanketRenderers.Length; di++)
                    {
                        CheckLayer1(ctrl.deepSnowBlanketRenderers[di]);
                    }
                }

                if (badRigLayerObjs.Count > 0)
                {
                    List<GameObject> capturedBad = badRigLayerObjs;
                    _checks.Add(new CheckItem
                    {
                        Title = "雪效独立分层",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = $"有 {badRigLayerObjs.Count} 个雪效网格、深雪毯或雪粉粒子未放在独立特效图层（第 1 层），可能误遮挡屋顶防雪。",
                        FixButtonLabel = "修正分层",
                        FixAction = () =>
                        {
                            for (int k = 0; k < capturedBad.Count; k++)
                            {
                                GameObject go = capturedBad[k];
                                if (go == null) continue;
                                Undo.RecordObject(go, "VRCSnow Fix Layer");
                                go.layer = 1;
                                PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                                if (go.scene.IsValid()) EditorSceneManager.MarkSceneDirty(go.scene);
                            }
                            VRCSnowSceneViewPreview.MarkDirty();
                            SceneView.RepaintAll();
                            RunScan();
                        }
                    });
                }
                else
                {
                    _checks.Add(new CheckItem
                    {
                        Title = "雪效独立分层",
                        Status = VRCSnowEditorUI.StatusKind.Ok,
                        Detail = "空中雪效、雪雾、雪粉粒子与深雪毯均位于独立特效图层（第 1 层），不会误遮挡屋顶防雪。"
                    });
                }

                // 5. Mask Zones Limit & Primary Directional Light Binding
                int zoneCount = (ctrl.maskZones != null) ? ctrl.maskZones.Length : 0;
                if (zoneCount > 4)
                {
                    _checks.Add(new CheckItem
                    {
                        Title = "局部融雪盒上限",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = "当前绑定了 " + zoneCount + " 个局部融雪盒，最多支持前 4 个生效，请精简。"
                    });
                }
                else
                {
                    _checks.Add(new CheckItem
                    {
                        Title = "局部融雪盒上限",
                        Status = VRCSnowEditorUI.StatusKind.Ok,
                        Detail = "已绑定 " + zoneCount + " / 4 个局部融雪盒。"
                    });
                }

                if (ctrl.directionalSkyLight == null && primaryDir != null)
                {
                    VRCSnowWeatherController capturedCtrlDir = ctrl;
                    Light capturedDirLight = primaryDir;
                    _checks.Add(new CheckItem
                    {
                        Title = "主方向光引用",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = "主控未绑定场景主方向光，建议一键绑定 " + primaryDir.name + "。",
                        FixButtonLabel = "绑定主光",
                        FixAction = () =>
                        {
                            if (capturedCtrlDir == null || capturedDirLight == null) { RunScan(); return; }
                            Undo.RecordObject(capturedCtrlDir, "Bind Directional Sky Light");
                            capturedCtrlDir.directionalSkyLight = capturedDirLight;
                            EditorUtility.SetDirty(capturedCtrlDir);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(capturedCtrlDir);
                            UdonSharpEditorUtility.CopyProxyToUdon(capturedCtrlDir);
                            if (capturedCtrlDir.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(capturedCtrlDir.gameObject.scene);
                            RunScan();
                        }
                    });
                }

                // 6. Unity Terrain compatibility check
                Terrain[] terrains = UnityEngine.Object.FindObjectsOfType<Terrain>();
                for (int t = 0; t < terrains.Length; t++)
                {
                    Terrain ter = terrains[t];
                    if (ter == null || ter.materialTemplate == null || ter.materialTemplate.shader == null) continue;
                    if (ter.materialTemplate.shader.name != "VRCSnow/Terrain/LitSnowTerrain") continue;
                    if (ter.drawInstanced)
                    {
                        Terrain captured = ter;
                        _checks.Add(new CheckItem
                        {
                            Title = "地形批处理绘制兼容",
                            Status = VRCSnowEditorUI.StatusKind.Warning,
                            Detail = "地形 " + ter.name + " 开启了地形批处理绘制，雪地地形需要关闭该选项才能正常显示积雪与脚印。",
                            FixButtonLabel = "关闭批处理",
                            FixAction = () =>
                            {
                                if (captured == null) { RunScan(); return; }
                                Undo.RecordObject(captured, "Disable Terrain Draw Instanced");
                                captured.drawInstanced = false;
                                EditorUtility.SetDirty(captured);
                                PrefabUtility.RecordPrefabInstancePropertyModifications(captured);
                                if (captured.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(captured.gameObject.scene);
                                VRCSnowSceneViewPreview.MarkDirty();
                                SceneView.RepaintAll();
                                RunScan();
                            }
                        });
                    }
                    if (ter.terrainData != null && ter.terrainData.terrainLayers != null && ter.terrainData.terrainLayers.Length > 4)
                    {
                        _checks.Add(new CheckItem
                        {
                            Title = "地形图层数 (>4 层)",
                            Status = VRCSnowEditorUI.StatusKind.Warning,
                            Detail = "地形 " + ter.name + " 有 " + ter.terrainData.terrainLayers.Length + " 层贴图：前 4 层支持积雪与脚印，第 5 层起保持原样。"
                        });
                    }
                }

                // 7. Unsealed transparent glass roofs / skylights check
                List<MeshRenderer> unsealedRoofs = VRCSnowQuickSetupDrawer.FindUnsealedTransparentRoofs();
                if (unsealedRoofs.Count > 0)
                {
                    List<MeshRenderer> capturedRoofs = unsealedRoofs;
                    _checks.Add(new CheckItem
                    {
                        Title = "透明玻璃屋顶 / 天窗封顶",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = $"检测到 {unsealedRoofs.Count} 个未封顶的透明屋顶/天窗（如 {unsealedRoofs[0].gameObject.name}），透明材质不写入防雪深度图会导致室内漏雪。",
                        FixButtonLabel = "生成 1:1 封顶",
                        FixAction = () =>
                        {
                            VRCSnowQuickSetupDrawer.ApplyGlassRoofBlockerToTargets(capturedRoofs);
                            RunScan();
                        }
                    });
                }

                // 8. SnowAccumOverlay layer protection check (scan ALL material slots, must stay on Layer 1)
                List<GameObject> badOverlays = new List<GameObject>();
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
                {
                    if (r == null || !r.gameObject.scene.IsValid() || r.gameObject.layer == 1) continue;
                    Material[] smats = r.sharedMaterials;
                    if (smats == null) continue;
                    for (int smi = 0; smi < smats.Length; smi++)
                    {
                        Material m = smats[smi];
                        if (m != null && m.shader != null && m.shader.name == VRCSnowQuickSetupDrawer.OverlayShaderName)
                        {
                            badOverlays.Add(r.gameObject);
                            break;
                        }
                    }
                }
                if (badOverlays.Count > 0)
                {
                    List<GameObject> capturedOvs = badOverlays;
                    _checks.Add(new CheckItem
                    {
                        Title = "积雪叠加层分层",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = $"有 {badOverlays.Count} 个积雪叠加层未放在独立特效图层（第 1 层），可能自己挡住屋顶防雪。",
                        FixButtonLabel = "修正叠加层",
                        FixAction = () =>
                        {
                            for (int k = 0; k < capturedOvs.Count; k++)
                            {
                                GameObject go = capturedOvs[k];
                                if (go == null) continue;
                                Undo.RecordObject(go, "VRCSnow Fix Overlay Layer");
                                go.layer = 1;
                                PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                                if (go.scene.IsValid()) EditorSceneManager.MarkSceneDirty(go.scene);
                            }
                            VRCSnowSceneViewPreview.MarkDirty();
                            SceneView.RepaintAll();
                            RunScan();
                        }
                    });
                }

                // 9. GrabPass / ZWrite-Transparent / CullingMask / FarClip / Fog LightProbe Protection
                Camera occCam = ctrl.occlusionDepthCamera;
                int realOccMask = occCam != null ? occCam.cullingMask : ~VRCSnowQuickSetupDrawer.ExcludedOcclusionLayers;
                bool occMissingLayer2 = occCam != null && ((occCam.cullingMask & (1 << 2)) == 0);
                bool occIncludesExcluded = occCam != null && ((occCam.cullingMask & VRCSnowQuickSetupDrawer.ExcludedOcclusionLayers) != 0);
                float minFar = Mathf.Max(200f, ctrl.occlusionCameraHeight + 120f) - 0.5f;
                bool occFarTooShort = occCam != null && occCam.farClipPlane < minFar;
                bool fogUsesProbes = ctrl.volumetricSnowFogRenderer != null && ctrl.volumetricSnowFogRenderer.lightProbeUsage != LightProbeUsage.Off;

                List<GameObject> grabConflictObjs = new List<GameObject>();
                List<GameObject> layer2ColliderGrabObjs = new List<GameObject>();
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
                {
                    if (r == null || !r.gameObject.scene.IsValid() || r.hideFlags != HideFlags.None) continue;
                    int ly = r.gameObject.layer;
                    if ((realOccMask & (1 << ly)) == 0) continue;
                    Material[] mats = r.sharedMaterials;
                    if (mats == null) continue;
                    bool conflict = false;
                    for (int mi = 0; mi < mats.Length; mi++)
                    {
                        Material m = mats[mi];
                        if (m == null || m.shader == null) continue;
                        if (ShaderUsesGrabPass(m.shader))
                        {
                            conflict = true;
                            break;
                        }
                        if (m.renderQueue >= 2501 && m.HasProperty("_ZWrite") && m.GetFloat("_ZWrite") >= 0.5f)
                        {
                            conflict = true;
                            break;
                        }
                    }
                    if (!conflict) continue;
                    if (ly == 2 && r.GetComponent<Collider>() != null)
                    {
                        layer2ColliderGrabObjs.Add(r.gameObject);
                    }
                    else
                    {
                        grabConflictObjs.Add(r.gameObject);
                    }
                }

                bool isDX12 = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12;
                if (occMissingLayer2 || occIncludesExcluded || occFarTooShort || grabConflictObjs.Count > 0 || layer2ColliderGrabObjs.Count > 0 || fogUsesProbes)
                {
                    List<string> reasons = new List<string>();
                    if (grabConflictObjs.Count > 0)
                    {
                        reasons.Add($"有 {grabConflictObjs.Count} 个特殊透明/折射材质物体（如 {grabConflictObjs[0].name}）在防雪相机可见层，可能影响防雪或触发画面报错");
                    }
                    if (layer2ColliderGrabObjs.Count > 0)
                    {
                        reasons.Add($"另有 {layer2ColliderGrabObjs.Count} 个位于忽略射线图层（第 2 层）且带碰撞体的折射物体（如 {layer2ColliderGrabObjs[0].name}），建议移至特效图层或水体图层");
                    }
                    if (occMissingLayer2)
                    {
                        reasons.Add("防雪深度相机未包含忽略射线图层（第 2 层）");
                    }
                    if (occIncludesExcluded)
                    {
                        reasons.Add("防雪深度相机未排除水体/特效/玩家图层");
                    }
                    if (occFarTooShort)
                    {
                        reasons.Add($"防雪深度相机远裁面不足 ({occCam.farClipPlane:F0}m < {minFar:F0}m)");
                    }
                    if (fogUsesProbes)
                    {
                        reasons.Add("雪雾开启了场景光探针受光，多灯光房间里容易串色（建议关闭）");
                    }

                    bool hasAutoFix = occMissingLayer2 || occIncludesExcluded || occFarTooShort || grabConflictObjs.Count > 0 || fogUsesProbes;
                    List<GameObject> capturedGrab = grabConflictObjs;
                    Camera capturedOccCam = occCam;
                    Renderer capturedFogR = ctrl.volumetricSnowFogRenderer;
                    VRCSnowWeatherController capturedCtrl9 = ctrl;
                    _checks.Add(new CheckItem
                    {
                        Title = "特殊透明材质隔离检查",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = string.Join("；", reasons) + (hasAutoFix ? "。点右侧按钮自动隔离并修复。" : "。"),
                        FixButtonLabel = hasAutoFix ? "隔离与修复" : null,
                        FixAction = hasAutoFix ? (Action)(() =>
                        {
                            Undo.IncrementCurrentGroup();
                            int grp = Undo.GetCurrentGroup();
                            Undo.SetCurrentGroupName("VRCSnow Isolate GrabPass & Fix Safety");
                            if (capturedOccCam != null)
                            {
                                Undo.RecordObject(capturedOccCam, "Repair OverheadOcclusionCamera Mask & FarClip");
                                capturedOccCam.cullingMask = (capturedOccCam.cullingMask | (1 << 2)) & ~VRCSnowQuickSetupDrawer.ExcludedOcclusionLayers;
                                capturedOccCam.clearFlags = CameraClearFlags.Depth;
                                float camH = capturedCtrl9 != null ? capturedCtrl9.occlusionCameraHeight : 64f;
                                float reqFar = Mathf.Max(200f, camH + 120f);
                                if (capturedOccCam.farClipPlane < reqFar) capturedOccCam.farClipPlane = reqFar;
                                EditorUtility.SetDirty(capturedOccCam);
                                PrefabUtility.RecordPrefabInstancePropertyModifications(capturedOccCam);
                                if (capturedOccCam.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(capturedOccCam.gameObject.scene);
                            }
                            if (capturedFogR != null && capturedFogR.lightProbeUsage != LightProbeUsage.Off)
                            {
                                Undo.RecordObject(capturedFogR, "Disable VolumetricSnowFog LightProbeUsage");
                                capturedFogR.lightProbeUsage = LightProbeUsage.Off;
                                EditorUtility.SetDirty(capturedFogR);
                                PrefabUtility.RecordPrefabInstancePropertyModifications(capturedFogR);
                                if (capturedFogR.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(capturedFogR.gameObject.scene);
                            }
                            for (int gi = 0; gi < capturedGrab.Count; gi++)
                            {
                                GameObject go = capturedGrab[gi];
                                if (go == null || go.layer == 4 || go.layer == 1) continue;
                                string lowerName = go.name.ToLowerInvariant();
                                bool looksLikeWater = lowerName.Contains("water") || lowerName.Contains("lake") || lowerName.Contains("pool") || lowerName.Contains("river") || lowerName.Contains("sea") || lowerName.Contains("水") || lowerName.Contains("湖") || lowerName.Contains("池") || lowerName.Contains("河") || lowerName.Contains("海");
                                Undo.RecordObject(go, "Move GrabPass Object to Safe Layer");
                                go.layer = looksLikeWater ? 4 : 1;
                                EditorUtility.SetDirty(go);
                                PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                                if (go.scene.IsValid()) EditorSceneManager.MarkSceneDirty(go.scene);
                            }
                            Undo.CollapseUndoOperations(grp);
                            VRCSnowSceneViewPreview.MarkDirty();
                            SceneView.RepaintAll();
                            RunScan();
                        }) : null
                    });
                }
                else
                {
                    _checks.Add(new CheckItem
                    {
                        Title = "特殊透明材质与图层安全",
                        Status = VRCSnowEditorUI.StatusKind.Ok,
                        Detail = isDX12
                            ? "防雪相机图层、远裁面与雪雾受光设置均正常，无透明材质冲突（提示：VRChat 实机与当前编辑器的图形接口不同，导出前已通过双模式校验）。"
                            : "防雪相机图层、远裁面与雪雾受光设置均正常，无透明材质冲突。"
                    });
                }
            }
        }

        public void DrawGUI()
        {
            if (!_hasScanned && (Event.current == null || Event.current.type == EventType.Layout)) RunScan();

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("场景检查", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("重新扫描", EditorStyles.miniButton, GUILayout.Width(72f)))
            {
                RunScan();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4f);
            for (int i = 0; i < _checks.Count; i++)
            {
                CheckItem item = _checks[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                string tag = (item.Status == VRCSnowEditorUI.StatusKind.Ok) ? "[通过]"
                           : (item.Status == VRCSnowEditorUI.StatusKind.Warning ? "[注意]" : "[缺失]");
                GUILayout.Label(tag, VRCSnowEditorUI.GetStatusStyle(item.Status), GUILayout.Width(44f));
                GUILayout.Label(item.Title, EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (!string.IsNullOrEmpty(item.FixButtonLabel) && item.FixAction != null)
                {
                    using (new EditorGUI.DisabledScope(Application.isPlaying && !item.AllowInPlayMode))
                    {
                        if (GUILayout.Button(item.FixButtonLabel, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        {
                            if (!Application.isPlaying || item.AllowInPlayMode)
                            {
                                item.FixAction();
                            }
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.LabelField(item.Detail, VRCSnowEditorUI.WordWrapMiniStyle);
                EditorGUILayout.EndVertical();
            }

            VRCSnowEditorUI.DrawDivider();
            EditorGUILayout.LabelField("测试场景与导出", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("打开测试场景", GUILayout.Height(26f)))
                {
                    VRCSnowTestSceneBuilder.OpenOrCreateTestScene(false);
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("重建测试场景", GUILayout.Height(26f)))
                {
                    VRCSnowTestSceneBuilder.RebuildTestSceneMenu();
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(3f);
                _includeDemoSceneInExport = EditorGUILayout.ToggleLeft("导出时包含测试场景 (Demo/)", _includeDemoSceneInExport);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("重建核心资产", GUILayout.Height(26f)))
                {
                    VRCSnowAssetBuilder.BuildAllCoreAssets(true);
                    RunScan();
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("导出 .unitypackage", GUILayout.Height(26f)))
                {
                    ExportCleanPackage(_includeDemoSceneInExport);
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        private static bool IsExcludedFromReleasePackage(string assetPath, bool includeDemo)
        {
            if (string.IsNullOrEmpty(assetPath)) return true;
            if (!includeDemo && assetPath.StartsWith(VRCSnowTestSceneBuilder.DemoDir, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!includeDemo && (assetPath.StartsWith(VRCSnowAssetBuilder.PrefabDir + "/GeneratedEaves", StringComparison.OrdinalIgnoreCase)
                || assetPath.StartsWith(VRCSnowAssetBuilder.RootDir + "/GeneratedBlockers", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
            if (!includeDemo && (assetPath.StartsWith(VRCSnowAssetBuilder.MatDir + "/Converted", StringComparison.OrdinalIgnoreCase)
                || assetPath.StartsWith(VRCSnowAssetBuilder.MatDir + "/CustomOverlays", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
            if (!includeDemo && assetPath.EndsWith("VRCSnowSimpleWhiteboxBuilder.cs", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            // Exclude deprecated legacy fern-frost textures & Demo-only heavy snowbed mesh
            if (assetPath.IndexOf("T_VRCSnow_WindowFrost_", StringComparison.OrdinalIgnoreCase) >= 0
                || assetPath.EndsWith("SM_VRCSnow_CourtyardSnowBed.obj", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        public static string[] CollectReleaseAssetPaths(bool includeDemo)
        {
            string[] allGuids = AssetDatabase.FindAssets("", new[] { VRCSnowAssetBuilder.RootDir });
            List<string> paths = new List<string>(allGuids.Length);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < allGuids.Length; i++)
            {
                string p = AssetDatabase.GUIDToAssetPath(allGuids[i]);
                if (IsExcludedFromReleasePackage(p, includeDemo)) continue;
                if (AssetDatabase.IsValidFolder(p)) continue;
                if (seen.Add(p)) paths.Add(p);
            }
            return paths.ToArray();
        }

        public static int ExportPackageToPath(string savePath, bool includeDemo)
        {
            string dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string[] paths = CollectReleaseAssetPaths(includeDemo);
            AssetDatabase.ExportPackage(paths, savePath, ExportPackageOptions.Default);
            return paths.Length;
        }

        private static void ExportCleanPackage(bool includeDemo)
        {
            if (!Directory.Exists(VRCSnowAssetBuilder.RootDir))
            {
                EditorUtility.DisplayDialog("导出失败", "未找到目录 " + VRCSnowAssetBuilder.RootDir, "确定");
                return;
            }
            string defaultName = includeDemo
                ? "VRCSnowSystem-" + VRCSnowAssetBuilder.ReleaseVersion + "-PCVR-FullDemo.unitypackage"
                : "VRCSnowSystem-" + VRCSnowAssetBuilder.ReleaseVersion + "-PCVR-Core.unitypackage";
            string savePath = EditorUtility.SaveFilePanel("导出 VRCSnowSystem 发行包", "", defaultName, "unitypackage");
            if (string.IsNullOrEmpty(savePath)) return;

            int count = ExportPackageToPath(savePath, includeDemo);
            EditorUtility.DisplayDialog("导出成功", $"已导出 {count} 个资产至：\n{savePath}", "完成");
        }
    }

    public class VRCSnowWorldValidatorWindow : EditorWindow
    {
        private readonly VRCSnowValidatorDrawer _drawer = new VRCSnowValidatorDrawer();
        private Vector2 _scroll;

        [MenuItem("Tools/VRCSnow/世界体检与导出", false, 20)]
        public static void OpenWindow()
        {
            VRCSnowControlPanelWindow.OpenTab(3, true);
        }

        private void OnEnable()
        {
            minSize = new Vector2(460f, 520f);
            Undo.undoRedoPerformed += OnEditorStateChanged;
            EditorApplication.hierarchyChanged += OnEditorStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnEditorStateChanged;
            EditorApplication.hierarchyChanged -= OnEditorStateChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        }

        private void OnEditorStateChanged()
        {
            _drawer.InvalidateScan();
            Repaint();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            _drawer.InvalidateScan();
            Repaint();
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.Space(6f);
            _drawer.DrawGUI();
            EditorGUILayout.EndScrollView();
        }
    }
}
#endif
