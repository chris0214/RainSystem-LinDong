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
        }

        private readonly List<CheckItem> _checks = new List<CheckItem>();
        private static readonly Dictionary<Shader, bool> ShaderGrabPassCache = new Dictionary<Shader, bool>();
        private bool _includeDemoSceneInExport = false;
        private bool _hasScanned;

        private static bool ShaderUsesGrabPass(Shader sh)
        {
            if (sh == null) return false;
            if (ShaderGrabPassCache.TryGetValue(sh, out bool cached)) return cached;

            bool hasGrab = false;
            try
            {
                string path = AssetDatabase.GetAssetPath(sh);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                {
                    string src = File.ReadAllText(path);
                    hasGrab = Regex.IsMatch(src, @"\bGrabPass\b");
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
            _hasScanned = true;

            // 1. Core Built Assets check (v1.5 complete physics + Houdini asset suite)
            GameObject rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.RigPrefabPath);
            Texture3D volTex = AssetDatabase.LoadAssetAtPath<Texture3D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_VolumeNoise3D.asset");
            RenderTexture fpA = AssetDatabase.LoadAssetAtPath<RenderTexture>(VRCSnowAssetBuilder.TexDir + "/RT_VRCSnow_FootprintA.renderTexture");
            RenderTexture fpB = AssetDatabase.LoadAssetAtPath<RenderTexture>(VRCSnowAssetBuilder.TexDir + "/RT_VRCSnow_FootprintB.renderTexture");
            Texture2D bnTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_BlueNoise64.png");
            Texture2D glintTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_GlintDict.png");
            Texture2D iceMaskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_GroundIce_Masks.png");
            Texture2D iceNormTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_GroundIce_N.png");
            Texture2D winIceMaskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_WindowIce_Masks.png");
            Texture2D winIceNormTex = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_WindowIce_N.png");
            Material snowOverlayMat = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_SnowOverlay.mat");
            if (rigPrefab == null || volTex == null || fpA == null || fpB == null || bnTex == null || glintTex == null || iceMaskTex == null || iceNormTex == null || winIceMaskTex == null || winIceNormTex == null || snowOverlayMat == null)
            {
                _checks.Add(new CheckItem
                {
                    Title = "核心资产与预制体 (" + VRCSnowAssetBuilder.ReleaseVersion + ")",
                    Status = VRCSnowEditorUI.StatusKind.Error,
                    Detail = "检测到缺少核心程序化雪景网格、脚印缓冲、蓝噪声、星闪字典或 2048px 冰晶贴图，请一键补齐（不会覆盖已有调参）。",
                    FixButtonLabel = "一键补齐缺失资产",
                    FixAction = () =>
                    {
                        VRCSnowAssetBuilder.BuildAllCoreAssets(false, false);
                        RunScan();
                    }
                });
            }
            else
            {
                _checks.Add(new CheckItem
                {
                    Title = "核心资产与预制体 (" + VRCSnowAssetBuilder.ReleaseVersion + ")",
                    Status = VRCSnowEditorUI.StatusKind.Ok,
                    Detail = "已就绪（72k 双壳暴风雪盒、6 层视差雪幕、1 米物理深雪毯、屋顶落雪粉、2048² 深度图、1024² 脚印缓冲、星闪字典、地面结冰与 2048px 高清窗冰贴图完整）。"
                });
            }

            // 2. Scene VRCSnowWeatherController check
            VRCSnowWeatherController ctrl = UnityEngine.Object.FindObjectOfType<VRCSnowWeatherController>();
            if (ctrl == null)
            {
                _checks.Add(new CheckItem
                {
                    Title = "雪天主控预制体",
                    Status = VRCSnowEditorUI.StatusKind.Error,
                    Detail = "当前场景中未放置 VRCSnowWeatherRig，降雪与全局积雪未激活。",
                    FixButtonLabel = "拖入主控",
                    FixAction = () =>
                    {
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
                        }
                        RunScan();
                    }
                });
            }
            else
            {
                bool occOk = VRCSnowQuickSetupDrawer.IsWeatherRigOcclusionHealthy(ctrl, out string occDiag);
                VRCSnowWeatherController capturedCtrl = ctrl;
                _checks.Add(new CheckItem
                {
                    Title = "雪天主控与屋顶防漏雪绑定",
                    Status = occOk ? VRCSnowEditorUI.StatusKind.Ok : VRCSnowEditorUI.StatusKind.Error,
                    Detail = occOk
                        ? "已就绪（" + ctrl.gameObject.name + "），顶视 2048² 深度相机绑定完整，多人同步：" + (ctrl.syncWeatherOverNetwork ? "开" : "关") + "。"
                        : occDiag,
                    FixButtonLabel = occOk ? null : "一键修复",
                    FixAction = occOk ? (Action)null : (() =>
                    {
                        VRCSnowQuickSetupDrawer.AutoRepairWeatherRigOcclusion(capturedCtrl);
                        RunScan();
                    })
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
                    // Baked-only directional lights do NOT activate _CameraDepthTexture in VRChat Built-in RP (P2-4)
                    if (lights[i].lightmapBakeType != LightmapBakeType.Baked && lights[i].shadows != LightShadows.None)
                    {
                        hasDepthLight = true;
                    }
                }
            }

            if (!hasDepthLight)
            {
                _checks.Add(new CheckItem
                {
                    Title = "VRChat 深度图光源 (_CameraDepthTexture)",
                    Status = VRCSnowEditorUI.StatusKind.Error,
                    Detail = "场景没有开启实时阴影的方向光！在 VRChat 内体积雪雾与软边雪花将因缺少深度图而显示异常。",
                    FixButtonLabel = "创建极低开销 DepthLight",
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
                        RunScan();
                    }
                });
            }
            else
            {
                _checks.Add(new CheckItem
                {
                    Title = "VRChat 深度图光源 (_CameraDepthTexture)",
                    Status = VRCSnowEditorUI.StatusKind.Ok,
                    Detail = "已检测到开启阴影的方向光，VRChat 内深度图将正常激活。"
                });
            }

            // 4. Snow Rig Layer 1 (TransparentFX) Protection Check
            if (ctrl != null)
            {
                bool badLayer = (ctrl.gpuSnowVolumeRenderer != null && ctrl.gpuSnowVolumeRenderer.gameObject.layer != 1)
                             || (ctrl.parallaxSnowShellsRenderer != null && ctrl.parallaxSnowShellsRenderer.gameObject.layer != 1)
                             || (ctrl.driftingSnowRenderer != null && ctrl.driftingSnowRenderer.gameObject.layer != 1)
                             || (ctrl.volumetricSnowFogRenderer != null && ctrl.volumetricSnowFogRenderer.gameObject.layer != 1)
                             || (ctrl.footSnowPuffParticles != null && ctrl.footSnowPuffParticles.gameObject.layer != 1);
                if (badLayer)
                {
                    _checks.Add(new CheckItem
                    {
                        Title = "雪效渲染器分层保护 (Layer 1)",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = "部分雪效网格或脚步扬雪粒子不在 Layer 1 (TransparentFX)，可能被顶视深度相机误扫导致自遮挡。",
                        FixButtonLabel = "一键修正分层",
                        FixAction = () =>
                        {
                            GameObject[] targets =
                            {
                                ctrl.gpuSnowVolumeRenderer != null ? ctrl.gpuSnowVolumeRenderer.gameObject : null,
                                ctrl.parallaxSnowShellsRenderer != null ? ctrl.parallaxSnowShellsRenderer.gameObject : null,
                                ctrl.driftingSnowRenderer != null ? ctrl.driftingSnowRenderer.gameObject : null,
                                ctrl.volumetricSnowFogRenderer != null ? ctrl.volumetricSnowFogRenderer.gameObject : null,
                                ctrl.footSnowPuffParticles != null ? ctrl.footSnowPuffParticles.gameObject : null
                            };
                            for (int k = 0; k < targets.Length; k++)
                            {
                                GameObject go = targets[k];
                                if (go == null) continue;
                                Undo.RecordObject(go, "VRCSnow Fix Layer");
                                go.layer = 1;
                                PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                                EditorSceneManager.MarkSceneDirty(go.scene);
                            }
                            RunScan();
                        }
                    });
                }
                else
                {
                    _checks.Add(new CheckItem
                    {
                        Title = "雪效渲染器分层保护 (Layer 1)",
                        Status = VRCSnowEditorUI.StatusKind.Ok,
                        Detail = "全部空中雪效与雾效均已处于 Layer 1 (TransparentFX)，不会误遮挡屋顶深度图。"
                    });
                }

                // 5. Mask Zones Limit & Primary Directional Light Binding
                int zoneCount = (ctrl.maskZones != null) ? ctrl.maskZones.Length : 0;
                if (zoneCount > 4)
                {
                    _checks.Add(new CheckItem
                    {
                        Title = "3D 排除盒槽位上限",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = "当前绑定了 " + zoneCount + " 个排除盒，Shader 最多支持前 4 个生效，请精简。"
                    });
                }
                else
                {
                    _checks.Add(new CheckItem
                    {
                        Title = "3D 排除盒槽位上限",
                        Status = VRCSnowEditorUI.StatusKind.Ok,
                        Detail = "已绑定 " + zoneCount + " / 4 个自定义排除/融雪盒。"
                    });
                }

                if (ctrl.directionalSkyLight == null && primaryDir != null)
                {
                    _checks.Add(new CheckItem
                    {
                        Title = "主方向光引用",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = "主控未绑定场景主方向光，建议一键绑定 " + primaryDir.name + "。",
                        FixButtonLabel = "绑定主光",
                        FixAction = () =>
                        {
                            Undo.RecordObject(ctrl, "Bind Directional Sky Light");
                            ctrl.directionalSkyLight = primaryDir;
                            EditorUtility.SetDirty(ctrl);
                            UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
                            RunScan();
                        }
                    });
                }

                // 6. Unity Terrain compatibility check (P2-13 / P2-15: Draw Instanced & >4 splat layers)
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
                            Title = "地形 Draw Instanced 兼容性",
                            Status = VRCSnowEditorUI.StatusKind.Warning,
                            Detail = "地形 " + ter.name + " 开启了 Draw Instanced，LitSnowTerrain 需要关闭该选项以正确渲染积雪与脚印。",
                            FixButtonLabel = "一键关闭 Instanced",
                            FixAction = () =>
                            {
                                Undo.RecordObject(captured, "Disable Terrain Draw Instanced");
                                captured.drawInstanced = false;
                                EditorSceneManager.MarkSceneDirty(captured.gameObject.scene);
                                RunScan();
                            }
                        });
                    }
                    if (ter.terrainData != null && ter.terrainData.terrainLayers != null && ter.terrainData.terrainLayers.Length > 4)
                    {
                        _checks.Add(new CheckItem
                        {
                            Title = "地形图层数超限 (>4 层)",
                            Status = VRCSnowEditorUI.StatusKind.Warning,
                            Detail = "地形 " + ter.name + " 使用了 " + ter.terrainData.terrainLayers.Length + " 个图层；LitSnowTerrain 针对前 4 层优化，第 5 层起会由 AddPass 绘制且不含动态雪层。"
                        });
                    }
                }

                // 7. Unsealed transparent glass roofs / skylights check (v1.1.0, matching RainSystem-XinYu v1.4.1)
                List<MeshRenderer> unsealedRoofs = VRCSnowQuickSetupDrawer.FindUnsealedTransparentRoofs();
                if (unsealedRoofs.Count > 0)
                {
                    List<MeshRenderer> capturedRoofs = unsealedRoofs;
                    _checks.Add(new CheckItem
                    {
                        Title = "透明玻璃屋顶 / 天窗防漏雪检查",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = $"检测到 {unsealedRoofs.Count} 个未封顶的透明屋顶/天窗（如 {unsealedRoofs[0].gameObject.name}），透明材质默认不写入屋顶深度图会导致室内漏雪。",
                        FixButtonLabel = "一键 1:1 封顶",
                        FixAction = () =>
                        {
                            VRCSnowQuickSetupDrawer.ApplyGlassRoofBlockerToTargets(capturedRoofs);
                            RunScan();
                        }
                    });
                }

                // 8. SnowAccumOverlay layer protection check (must stay on Layer 1 so overlays never self-occlude!)
                List<GameObject> badOverlays = new List<GameObject>();
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
                {
                    if (r == null || !r.gameObject.scene.IsValid()) continue;
                    Material m = r.sharedMaterial;
                    if (m != null && m.shader != null && m.shader.name == VRCSnowQuickSetupDrawer.OverlayShaderName && r.gameObject.layer != 1)
                    {
                        badOverlays.Add(r.gameObject);
                    }
                }
                if (badOverlays.Count > 0)
                {
                    List<GameObject> capturedOvs = badOverlays;
                    _checks.Add(new CheckItem
                    {
                        Title = "积雪叠加层分层保护 (Layer 1)",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = $"检测到 {badOverlays.Count} 个 SnowAccumOverlay 叠加层不在 Layer 1 (TransparentFX)，可能被防漏雪深度相机自遮挡。",
                        FixButtonLabel = "一键修正叠加层",
                        FixAction = () =>
                        {
                            for (int k = 0; k < capturedOvs.Count; k++)
                            {
                                GameObject go = capturedOvs[k];
                                if (go == null) continue;
                                Undo.RecordObject(go, "VRCSnow Fix Overlay Layer");
                                go.layer = 1;
                                PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                                EditorSceneManager.MarkSceneDirty(go.scene);
                            }
                            RunScan();
                        }
                    });
                }

                // 9. GrabPass Water / FrostedWindow / Icicle DX12 Crash & Fog LightProbe Flicker Protection (v1.2.1)
                Camera occCam = ctrl.occlusionDepthCamera;
                int occMask = occCam != null
                    ? occCam.cullingMask
                    : ~((1 << 1) | (1 << 2) | (1 << 4) | (1 << 5) | (1 << 9) | (1 << 10) | (1 << 12) | (1 << 13) | (1 << 14) | (1 << 15) | (1 << 16) | (1 << 18) | (1 << 19));
                bool occIncludesWaterOrFX = occCam != null && ((occCam.cullingMask & ((1 << 1) | (1 << 4))) != 0);
                bool fogUsesProbes = ctrl.volumetricSnowFogRenderer != null && ctrl.volumetricSnowFogRenderer.lightProbeUsage != LightProbeUsage.Off;

                List<GameObject> grabConflictObjs = new List<GameObject>();
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !r.gameObject.scene.IsValid()) continue;
                    int ly = r.gameObject.layer;
                    if ((occMask & (1 << ly)) == 0) continue;
                    Material[] mats = r.sharedMaterials;
                    if (mats == null) continue;
                    for (int mi = 0; mi < mats.Length; mi++)
                    {
                        Material m = mats[mi];
                        if (m == null || m.shader == null) continue;
                        if (ShaderUsesGrabPass(m.shader))
                        {
                            grabConflictObjs.Add(r.gameObject);
                            break;
                        }
                    }
                }

                bool isDX12 = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12;
                if (occIncludesWaterOrFX || grabConflictObjs.Count > 0 || fogUsesProbes)
                {
                    List<string> reasons = new List<string>();
                    if (grabConflictObjs.Count > 0)
                    {
                        reasons.Add($"检测到 {grabConflictObjs.Count} 个含 GrabPass 抓屏材质的物体（如 {grabConflictObjs[0].name}，含第三方水体/折射玻璃或位于 Default 层的结冰窗/冰凌）处于防漏雪相机可见层，Play Mode / DX12 下可能触发 RenderTexture.Create failed 或设备移除闪退");
                    }
                    if (occIncludesWaterOrFX)
                    {
                        reasons.Add("旧版防漏雪相机尚未排除 Layer 4 (Water) / Layer 1 (TransparentFX)");
                    }
                    if (fogUsesProbes)
                    {
                        reasons.Add("旧版 VolumetricSnowFogVolume 仍开启了 Light Probes，在 Bakery 多探针世界可能引发单点探针串色");
                    }

                    List<GameObject> capturedGrab = grabConflictObjs;
                    Camera capturedOccCam = occCam;
                    Renderer capturedFogR = ctrl.volumetricSnowFogRenderer;
                    _checks.Add(new CheckItem
                    {
                        Title = "抓屏水体 / 折射窗冰 / DX12 与光探针防护",
                        Status = VRCSnowEditorUI.StatusKind.Warning,
                        Detail = string.Join("；", reasons) + "。编辑态已自动走 Hidden/VRCSnow/OccDepthOnly 纯深度替换，点右侧一键完成运行态安全隔离。",
                        FixButtonLabel = "一键隔离与修复",
                        FixAction = () =>
                        {
                            Undo.IncrementCurrentGroup();
                            int grp = Undo.GetCurrentGroup();
                            Undo.SetCurrentGroupName("VRCSnow Isolate GrabPass & Fix DX12/Probe Safety");
                            if (capturedOccCam != null)
                            {
                                Undo.RecordObject(capturedOccCam, "Exclude Water/FX from OverheadOcclusionCamera");
                                capturedOccCam.cullingMask &= ~((1 << 1) | (1 << 4) | (1 << 14));
                                capturedOccCam.clearFlags = CameraClearFlags.Depth;
                                EditorUtility.SetDirty(capturedOccCam);
                                PrefabUtility.RecordPrefabInstancePropertyModifications(capturedOccCam);
                                EditorSceneManager.MarkSceneDirty(capturedOccCam.gameObject.scene);
                            }
                            if (capturedFogR != null && capturedFogR.lightProbeUsage != LightProbeUsage.Off)
                            {
                                Undo.RecordObject(capturedFogR, "Disable VolumetricSnowFog LightProbeUsage");
                                capturedFogR.lightProbeUsage = LightProbeUsage.Off;
                                EditorUtility.SetDirty(capturedFogR);
                                PrefabUtility.RecordPrefabInstancePropertyModifications(capturedFogR);
                                EditorSceneManager.MarkSceneDirty(capturedFogR.gameObject.scene);
                            }
                            for (int gi = 0; gi < capturedGrab.Count; gi++)
                            {
                                GameObject go = capturedGrab[gi];
                                if (go == null || go.layer == 4 || go.layer == 1) continue;
                                string lowerName = go.name.ToLowerInvariant();
                                bool looksLikeWater = lowerName.Contains("water") || lowerName.Contains("lake") || lowerName.Contains("pool") || lowerName.Contains("river") || lowerName.Contains("sea") || lowerName.Contains("水") || lowerName.Contains("湖");
                                Undo.RecordObject(go, "Move GrabPass Object to Safe Layer");
                                go.layer = looksLikeWater ? 4 : 1;
                                EditorUtility.SetDirty(go);
                                PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                                EditorSceneManager.MarkSceneDirty(go.scene);
                            }
                            Undo.CollapseUndoOperations(grp);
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
                        Title = "抓屏水体 / 折射窗冰 / DX12 与光探针防护",
                        Status = VRCSnowEditorUI.StatusKind.Ok,
                        Detail = isDX12
                            ? "当前为 DX12 编辑器：OccDepthOnly 纯深度替换、Water 层排除与体积雪雾 LightProbes=Off 均已就绪，未发现 GrabPass 冲突（提示：VRChat PCVR 实机运行在 DX11）。"
                            : "防漏雪相机已排除 Water / TransparentFX 层，体积雪雾 LightProbes=Off，未发现 GrabPass 抓屏冲突。"
                    });
                }
            }
        }

        public void DrawGUI()
        {
            if (!_hasScanned) RunScan();

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("VRChat 世界雪景上线体检", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("重新扫描", EditorStyles.miniButton, GUILayout.Width(72f)))
            {
                RunScan();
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
                    if (GUILayout.Button(item.FixButtonLabel, EditorStyles.miniButton, GUILayout.Width(138f)))
                    {
                        item.FixAction();
                        GUIUtility.ExitGUI();
                    }
                }
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.LabelField(item.Detail, VRCSnowEditorUI.WordWrapMiniStyle);
                EditorGUILayout.EndVertical();
            }

            VRCSnowEditorUI.DrawDivider();
            EditorGUILayout.LabelField("灰盒调试场景与发行包工具", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("一键打开灰盒测试场景", GUILayout.Height(26f)))
            {
                VRCSnowTestSceneBuilder.OpenOrCreateTestScene(false);
            }
            if (GUILayout.Button("重建灰盒测试场景", GUILayout.Height(26f)))
            {
                VRCSnowTestSceneBuilder.RebuildTestSceneMenu();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(3f);
            _includeDemoSceneInExport = EditorGUILayout.ToggleLeft("导出 .unitypackage 时包含灰盒测试场景 (Demo/)", _includeDemoSceneInExport);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("一键重建核心网格与预制体", GUILayout.Height(26f)))
            {
                VRCSnowAssetBuilder.BuildAllCoreAssets(true);
                RunScan();
            }
            if (GUILayout.Button("导出纯净 .unitypackage", GUILayout.Height(26f)))
            {
                ExportCleanPackage(_includeDemoSceneInExport);
            }
            EditorGUILayout.EndHorizontal();
        }

        private static bool IsExcludedFromReleasePackage(string assetPath, bool includeDemo)
        {
            if (string.IsNullOrEmpty(assetPath)) return true;
            if (!includeDemo && assetPath.StartsWith(VRCSnowTestSceneBuilder.DemoDir, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!includeDemo && assetPath.StartsWith(VRCSnowAssetBuilder.PrefabDir + "/GeneratedEaves", StringComparison.OrdinalIgnoreCase))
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
            VRCSnowWorldValidatorWindow w = GetWindow<VRCSnowWorldValidatorWindow>("VRCSnow 世界体检");
            w.minSize = new Vector2(460f, 380f);
            w._drawer.RunScan();
            w.Show();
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
