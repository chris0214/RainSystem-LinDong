#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Turnkey artist quick-setup studio for VRCSnowSystem v1.1.0 (aligned with sister project RainSystem-XinYu v1.4.1):
    /// 1) 1-Click Material Snow Applicator (Project .mat / folder / drag-drop / right-click menus)
    /// 2) 1-Click Dual-Mode Object Snow Applicator (Non-destructive SnowAccumOverlay preserving lilToon/Poiyomi/custom shaders
    ///    OR 1-Click PBR Conversion to LitSnowSurface / LitSnowFoliage + 1-Click Unity Terrain conversion)
    /// 3) Complete "Where Snow Accumulates vs. Where Snow Is Blocked" controls:
    ///    - Unlimited-count Box & Cylinder NoSnowBlocker air-walls (auto-fit selected bounds!)
    ///    - Auto-detected 1:1 exact-mesh transparent glass roof / skylight snow sealing
    ///    - Per-object Snow Override (No Snow / Follow Roof / Force Snow Ignore Roof)
    ///    - 3D soft-edge local melt/exclusion boxes (VRCSnowMaskZone, up to 4)
    /// </summary>
    internal sealed class VRCSnowQuickSetupDrawer
    {
        public const string NoSnowShaderName = "VRCSnow/Utility/NoSnowBlocker";
        public const string OverlayShaderName = "VRCSnow/Overlay/SnowAccumOverlay";
        public const string SnowSurfaceShaderName = "VRCSnow/Surface/LitSnowSurface";
        public const string SnowTessShaderName = "VRCSnow/Surface/LitSnowTessellated";
        public const string SnowFoliageShaderName = "VRCSnow/Foliage/LitSnowFoliage";
        public const string SnowTerrainShaderName = "VRCSnow/Terrain/LitSnowTerrain";

        public enum SnowMaterialPreset
        {
            GeneralSurface  = 0, // Ground + Roof + Props (balanced coverage + footprints)
            FootprintGround = 1, // Courtyard / Road (rich snow blanket + strong footprints)
            WallMinimalSnow = 2, // Walls / Pillars / Stairs (high slope cutoff, no footprints)
            FoliageCutout   = 3  // Trees / Shrubs / Leaves (LitSnowFoliage)
        }

        private const string BlockerMatPath = VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_NoSnowBlocker.mat";
        private const string DefaultOverlayMatPath = VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_SnowOverlay.mat";
        private const string DefaultTerrainMatPath = VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_SnowTerrain.mat";
        private const string HeightDepthRTPath = VRCSnowAssetBuilder.TexDir + "/RT_VRCSnow_HeightDepth.renderTexture";
        private const string CustomOverlayDir = VRCSnowAssetBuilder.MatDir + "/CustomOverlays";
        private const string ConvertedMatDir = VRCSnowAssetBuilder.MatDir + "/Converted";

        private const string SnowMaskPath = VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_SurfaceMasks.png";
        private const string SnowNormalPath = VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_SurfaceNormal.png";
        private const string SnowPowderPath = VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_PowderMicroN.png";
        private const string SnowGlintPath = VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_GlintDict.png";

        private const string OverlaySuffix = "_VRCSnowOverlay";
        private const string RoofBlockerSuffix = "_VRCSnowRoofBlocker";

        public const int ExcludedOcclusionLayers =
            (1 << 1) | (1 << 4) | (1 << 5) | (1 << 9) | (1 << 10)
          | (1 << 12) | (1 << 13) | (1 << 14) | (1 << 15) | (1 << 16) | (1 << 18) | (1 << 19);

        private static readonly GUIContent[] ApplyModeItems =
        {
            new GUIContent("叠加积雪层", "在物体表面生成共享网格的透明积雪层，保留 lilToon / Poiyomi / 自定义 Shader，随时可移除。"),
            new GUIContent("转为积雪 PBR", "将 Standard / 普通 PBR 材质转为 VRCSnow/Surface/LitSnowSurface，不增加额外 DrawCall，支持湿边压暗与底面压平。")
        };

        private static readonly GUIContent[] MaterialPresetItems =
        {
            new GUIContent("通用", "适合地面、石台、木板与屋顶（均衡覆盖与脚印）。"),
            new GUIContent("路面", "更饱满的积雪覆盖与清晰脚印，适合庭院、广场与主路。"),
            new GUIContent("墙面", "抬高坡度阈值并关闭脚印，仅边缘轻挂雪，适合外墙与立柱。"),
            new GUIContent("植物", "转为 LitSnowFoliage，保留镂空贴图并启用负重下垂与风摆。")
        };

        private static readonly GUIContent[] ObjectPbrPresetItems =
        {
            new GUIContent("通用", "均衡覆盖 + 适中脚印"),
            new GUIContent("路面", "饱满覆盖 + 强脚印"),
            new GUIContent("墙面", "关闭脚印，仅边缘轻挂雪")
        };

        private int _applyMode = 0; // 0 = Overlay, 1 = Convert PBR
        private bool _includeChildren = true;
        private bool _cloneOnConvert = true;
        private bool _skipVerticalWalls = true;
        private SnowMaterialPreset _objPbrPreset = SnowMaterialPreset.GeneralSurface;
        private Material _overlayMaterial;

        // Material-first workflow
        private Material _manualDropMaterial;
        private SnowMaterialPreset _matPreset = SnowMaterialPreset.GeneralSurface;
        private bool _cloneSelectedMaterials = false;

        private string _lastFeedback;
        private VRCSnowEditorUI.StatusKind _lastFeedbackKind = VRCSnowEditorUI.StatusKind.Ok;

        // Layout-only cached scene/selection scans (prevents 60Hz FindObjectsOfType & IMGUI Layout/Repaint mismatch)
        private double _cacheNextScanTime;
        private int _cachedSelHash;
        private int _cachedManualMatId;
        private bool _cachedIncludeChildren = true;
        private List<Material> _cachedTargetMats = new List<Material>();
        private int _cachedMissingTexCount;
        private bool _cachedHasCustomToon;
        private int _cachedReadOnlyCount;
        private int _cachedRevertableMatCount;
        private List<MeshRenderer> _cachedSceneUsers = new List<MeshRenderer>();
        private List<MeshRenderer> _cachedSelectedTargets = new List<MeshRenderer>();
        private List<Renderer> _cachedSelectedRevertTargets = new List<Renderer>();
        private List<GameObject> _cachedSelectedOverlays = new List<GameObject>();
        private List<GameObject> _cachedSelectedRoofBlockers = new List<GameObject>();
        private int _cachedExistingOverlays;
        private int _cachedSkinnedCount;
        private bool _cachedHasSelectedCustomToon;
        private int _cachedRevertableObjCount;
        private List<Terrain> _cachedNonSnowTerrains = new List<Terrain>();
        private List<GameObject> _cachedBlockers = new List<GameObject>();
        private List<MeshRenderer> _cachedUnsealedGlass = new List<MeshRenderer>();

        private struct CachedMeshNormalsEntry
        {
            public int vertexCount;
            public int subMeshCount;
            public Vector3 boundsSize;
            public Vector3[] normals;
        }

        // Static per-Mesh horizontal-normal sample cache (validated by mesh fingerprint + cleared on InvalidateCaches)
        private static readonly Dictionary<int, CachedMeshNormalsEntry> MeshSampledNormalsCache = new Dictionary<int, CachedMeshNormalsEntry>();

        // Cached overhead roof lookup for DrawSelectedRoofDiagnostic (updated strictly during EventType.Layout)
        private int _roofDiagCachedSelId;
        private Vector3 _roofDiagCachedProbe;
        private double _roofDiagNextScanTime;
        private MeshRenderer _roofDiagValidCover;
        private float _roofDiagValidCoverDeltaY;
        private MeshRenderer _roofDiagFaultyRoof;
        private float _roofDiagFaultyDeltaY;
        private float _roofDiagFaultyMaxY;
        private bool _roofDiagFaultyLayerExcluded;
        private bool _roofDiagFaultyBadTag;
        private string _roofDiagFaultyBadTagName;

        public void InvalidateCaches()
        {
            _cacheNextScanTime = 0d;
            _roofDiagNextScanTime = 0d;
            MeshSampledNormalsCache.Clear();
        }

        private static int ComputeSelectionHash()
        {
            UnityEngine.Object[] objs = Selection.objects;
            int hash = objs != null ? objs.Length * 397 : 0;
            if (objs != null)
            {
                int lim = Mathf.Min(objs.Length, 16);
                for (int i = 0; i < lim; i++)
                {
                    if (objs[i] != null) hash = (hash * 31) ^ objs[i].GetInstanceID();
                }
            }
            return hash;
        }

        private bool HasDestroyedCachedTargets()
        {
            for (int i = 0; i < _cachedSelectedTargets.Count; i++)
            {
                if (_cachedSelectedTargets[i] == null) return true;
            }
            for (int i = 0; i < _cachedSelectedRevertTargets.Count; i++)
            {
                if (_cachedSelectedRevertTargets[i] == null) return true;
            }
            for (int i = 0; i < _cachedSelectedOverlays.Count; i++)
            {
                if (_cachedSelectedOverlays[i] == null) return true;
            }
            for (int i = 0; i < _cachedSelectedRoofBlockers.Count; i++)
            {
                if (_cachedSelectedRoofBlockers[i] == null) return true;
            }
            for (int i = 0; i < _cachedUnsealedGlass.Count; i++)
            {
                if (_cachedUnsealedGlass[i] == null) return true;
            }
            return false;
        }

        private void RefreshSceneCachesIfNeeded()
        {
            if (Event.current != null && Event.current.type != EventType.Layout) return;

            double now = EditorApplication.timeSinceStartup;
            int selHash = ComputeSelectionHash();
            int manualId = _manualDropMaterial != null ? _manualDropMaterial.GetInstanceID() : 0;
            bool needRefresh = now >= _cacheNextScanTime
                || selHash != _cachedSelHash
                || manualId != _cachedManualMatId
                || _includeChildren != _cachedIncludeChildren
                || HasDestroyedCachedTargets();
            if (!needRefresh) return;

            _cacheNextScanTime = now + 0.6d;
            _cachedSelHash = selHash;
            _cachedManualMatId = manualId;
            _cachedIncludeChildren = _includeChildren;

            _cachedTargetMats = CollectTargetMaterialsForSnow(_manualDropMaterial, out _cachedMissingTexCount, out _cachedHasCustomToon, out _cachedReadOnlyCount);
            int revMatCount = 0;
            for (int i = 0; i < _cachedTargetMats.Count; i++)
            {
                if (VRCSnowMaterialBackupStore.CanRevertMaterialShader(_cachedTargetMats[i])) revMatCount++;
            }
            _cachedRevertableMatCount = revMatCount;

            _cachedSceneUsers = FindSceneRenderersUsingMaterials(_cachedTargetMats);
            _cachedSelectedTargets = CollectSelectedTargetMeshRenderers(_includeChildren, out _cachedExistingOverlays, out _cachedSkinnedCount, out _cachedHasSelectedCustomToon);
            _cachedSelectedRevertTargets = CollectSelectedRevertableRenderers(_includeChildren);
            int revObjCount = 0;
            for (int i = 0; i < _cachedSelectedRevertTargets.Count; i++)
            {
                if (VRCSnowMaterialBackupStore.CanRevertRenderer(_cachedSelectedRevertTargets[i])) revObjCount++;
            }
            _cachedRevertableObjCount = revObjCount;
            _cachedSelectedOverlays = CollectSelectedOverlays(_includeChildren);
            _cachedSelectedRoofBlockers = CollectSelectedRoofBlockers(_includeChildren);

            _cachedNonSnowTerrains = FindNonSnowSceneTerrains();
            _cachedBlockers = FindSceneNoSnowBlockers();
            _cachedUnsealedGlass = FindUnsealedTransparentRoofs();
        }

        public void DrawGUI()
        {
            if (_overlayMaterial == null)
            {
                _overlayMaterial = AssetDatabase.LoadAssetAtPath<Material>(DefaultOverlayMatPath);
            }

            RefreshSceneCachesIfNeeded();

            VRCSnowWeatherController ctrl = VRCSnowSceneViewPreview.GetCachedController();

            DrawQuickMaterialSnowSection();
            EditorGUILayout.Space(2f);
            DrawQuickApplySection();
            EditorGUILayout.Space(2f);
            DrawSnowRegionControlSection(ctrl);

            if (!string.IsNullOrEmpty(_lastFeedback))
            {
                EditorGUILayout.Space(4f);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField(_lastFeedback, VRCSnowEditorUI.GetWrappedStatusStyle(_lastFeedbackKind));
                EditorGUILayout.EndVertical();
            }
        }

        // =========================================================================
        // Section 1: 1-Click Add Snow to Selected Material(s) (Beginner-Friendly!)
        // =========================================================================
        private void DrawQuickMaterialSnowSection()
        {
            if (!VRCSnowEditorUI.DrawSectionHeader("QuickMatSnow", "1. 给材质加积雪", true))
            {
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(
                "在 Project 选材质球/文件夹，或直接拖进下方，一键切换为积雪 Shader 并保留原贴图。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            bool hadManualDrop = _manualDropMaterial != null;
            Material nextDrop = (Material)EditorGUILayout.ObjectField(
                new GUIContent("指定材质", "拖入任意 .mat 材质球；留空时读取 Project 中选中的材质或文件夹。"),
                _manualDropMaterial, typeof(Material), false);
            if (nextDrop != _manualDropMaterial)
            {
                _manualDropMaterial = nextDrop;
                InvalidateCaches();
            }
            if (hadManualDrop && GUILayout.Button("清空", EditorStyles.miniButton, GUILayout.Width(42f)))
            {
                _manualDropMaterial = null;
                InvalidateCaches();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();

            List<Material> targetMats = _cachedTargetMats;
            int missingTexCount = _cachedMissingTexCount;
            bool hasCustomToon = _cachedHasCustomToon;
            int readOnlyCount = _cachedReadOnlyCount;
            List<MeshRenderer> sceneUsers = _cachedSceneUsers;

            EditorGUILayout.Space(2f);
            string matSummary;
            if (targetMats.Count > 0)
            {
                string srcTag = _manualDropMaterial != null ? "指定材质" : "已选材质";
                matSummary = $"{srcTag}：{targetMats.Count} 个";
                if (sceneUsers.Count > 0) matSummary += $"（场景 {sceneUsers.Count} 个物体在使用）";
                if (missingTexCount > 0) matSummary += $"，{missingTexCount} 个缺少雪效贴图";
            }
            else
            {
                matSummary = "在 Project 中选中材质球/文件夹，或拖入上方槽位（也支持右键材质 → VRCSnow）。";
            }
            EditorGUILayout.LabelField(matSummary, VRCSnowEditorUI.WordWrapMiniStyle);

            if (readOnlyCount > 0)
            {
                EditorGUILayout.LabelField(
                    $"其中 {readOnlyCount} 个为模型内嵌或只读材质，执行时会自动克隆并替换场景引用。",
                    VRCSnowEditorUI.WordWrapMiniStyle);
            }

            if (hasCustomToon)
            {
                EditorGUILayout.Space(2f);
                EditorGUILayout.LabelField(
                    "检测到卡通/自定义 Shader（如 lilToon / Poiyomi）：直接转换会改为 PBR；想保留原画风请点下方「给场景物体叠雪」。",
                    VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
            }

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("雪地类型", "按材质用途配置覆盖率、坡度阈值、脚印或树叶风摆。"));
            int clickedPreset = VRCSnowEditorUI.DrawSegmentedButtons((int)_matPreset, MaterialPresetItems, 20f);
            if (clickedPreset >= 0)
            {
                _matPreset = (SnowMaterialPreset)clickedPreset;
            }
            EditorGUILayout.EndHorizontal();

            _cloneSelectedMaterials = EditorGUILayout.Toggle(
                new GUIContent("克隆新材质", "开启后在 Materials/Converted/ 生成新材质并替换场景引用；关闭则直接修改原材质（支持 Ctrl+Z）。"),
                _cloneSelectedMaterials);

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(Application.isPlaying || targetMats.Count == 0))
            {
                string presetTag = GetPresetLabel(_matPreset);
                if (GUILayout.Button($"转为{presetTag} ({targetMats.Count})", GUILayout.Height(26f)))
                {
                    int changed = ConvertMaterialAssetsToSnow(
                        targetMats, _matPreset, _cloneSelectedMaterials,
                        out int repairedCount, out int clonedCount, out int replacedSceneRenderers,
                        out int missingAlbedoWarnCount);

                    if (changed > 0 || repairedCount > 0 || clonedCount > 0)
                    {
                        List<string> parts = new List<string>();
                        if (changed > 0) parts.Add($"已转换 {changed} 个材质为{presetTag}");
                        if (repairedCount > 0) parts.Add($"补全 {repairedCount} 个材质雪效贴图");
                        if (clonedCount > 0) parts.Add($"克隆 {clonedCount} 份至 Converted");
                        if (replacedSceneRenderers > 0) parts.Add($"已替换场景 {replacedSceneRenderers} 个物体引用");
                        if (missingAlbedoWarnCount > 0) parts.Add($"{missingAlbedoWarnCount} 个自定义材质未识别到主贴图，如外观异常可点「还原原 Shader」");
                        SetFeedback(string.Join("，", parts) + "。",
                            missingAlbedoWarnCount > 0 ? VRCSnowEditorUI.StatusKind.Warning : VRCSnowEditorUI.StatusKind.Ok);
                    }
                    else
                    {
                        SetFeedback("未找到可转换的材质（可能已是目标积雪材质且贴图完整）。", VRCSnowEditorUI.StatusKind.Warning);
                    }
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }

            if (sceneUsers.Count > 0 || missingTexCount > 0 || _cachedRevertableMatCount > 0)
            {
                EditorGUILayout.Space(2f);
                EditorGUILayout.BeginHorizontal();
                if (sceneUsers.Count > 0)
                {
                    using (new EditorGUI.DisabledScope(Application.isPlaying))
                    {
                        if (GUILayout.Button(
                            new GUIContent($"给场景物体叠雪 ({sceneUsers.Count})", "不改原材质，为场景中使用这些材质的物体添加透明积雪叠加层。"),
                            EditorStyles.miniButton, GUILayout.Height(20f)))
                        {
                            int applied = ApplyOverlayToTargets(sceneUsers, _overlayMaterial);
                            if (applied > 0)
                            {
                                SetFeedback($"已为 {applied} 个物体叠加积雪层（保留原 Shader）。", VRCSnowEditorUI.StatusKind.Ok);
                            }
                            InvalidateCaches();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                if (missingTexCount > 0)
                {
                    using (new EditorGUI.DisabledScope(Application.isPlaying))
                    {
                        if (GUILayout.Button(
                            new GUIContent($"补全雪效贴图 ({missingTexCount})", "自动填齐 4 张公用雪效贴图。"),
                            EditorStyles.miniButton, GUILayout.Height(20f)))
                        {
                            int fixedCount = RepairMissingSnowTextures(targetMats);
                            SetFeedback($"已为 {fixedCount} 个材质补全缺失的雪效贴图。", VRCSnowEditorUI.StatusKind.Ok);
                            InvalidateCaches();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                if (_cachedRevertableMatCount > 0)
                {
                    using (new EditorGUI.DisabledScope(Application.isPlaying))
                    {
                        if (GUILayout.Button(
                            new GUIContent($"还原原 Shader ({_cachedRevertableMatCount})", "将原地改过的材质恢复为转换前的原 Shader（重启 Unity 后仍有效）。"),
                            EditorStyles.miniButton, GUILayout.Height(20f)))
                        {
                            int reverted = VRCSnowMaterialBackupStore.RevertMaterialAssetsShader(targetMats, out int missingSh);
                            if (reverted > 0)
                            {
                                string extra = missingSh > 0 ? $"，{missingSh} 个原 Shader 已不在工程中" : "";
                                SetFeedback($"已还原 {reverted} 个材质的原 Shader{extra}。", missingSh > 0 ? VRCSnowEditorUI.StatusKind.Warning : VRCSnowEditorUI.StatusKind.Ok);
                            }
                            else if (missingSh > 0)
                            {
                                SetFeedback($"无法还原：{missingSh} 个材质的原 Shader 已不在当前工程中。", VRCSnowEditorUI.StatusKind.Warning);
                            }
                            else
                            {
                                SetFeedback("所选材质没有可还原的原地修改记录。", VRCSnowEditorUI.StatusKind.Warning);
                            }
                            InvalidateCaches();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndVertical();
        }

        // =========================================================================
        // Section 2: Dual-Mode 1-Click Scene Object & Terrain Snow Applicator
        // =========================================================================
        private void DrawQuickApplySection()
        {
            if (!VRCSnowEditorUI.DrawSectionHeader("QuickApplySnow", "2. 给场景物体 / 地形加积雪", true))
            {
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            bool nextIncludeChildren = EditorGUILayout.Toggle(
                new GUIContent("包含选中物体的子物体", "勾选后只需选中整栋建筑、街道或地形父节点，即可批量为旗下所有网格处理。"),
                _includeChildren);
            if (nextIncludeChildren != _includeChildren)
            {
                _includeChildren = nextIncludeChildren;
                InvalidateCaches();
                GUIUtility.ExitGUI();
            }

            List<Terrain> selectedTerrains = CollectSelectedTerrains(_includeChildren);
            List<Terrain> unconfiguredSceneTerrains = _cachedNonSnowTerrains;
            if (selectedTerrains.Count > 0 || unconfiguredSceneTerrains.Count > 0)
            {
                DrawTerrainQuickSnowStrip(selectedTerrains, unconfiguredSceneTerrains);
                EditorGUILayout.Space(4f);
            }

            List<MeshRenderer> targets = _cachedSelectedTargets;
            int existingOverlays = _cachedExistingOverlays;
            int skinnedCount = _cachedSkinnedCount;
            bool hasCustomToon = _cachedHasSelectedCustomToon;

            string selSummary;
            if (targets.Count > 0)
            {
                selSummary = $"已选可用网格：{targets.Count} 个" + (existingOverlays > 0 ? $"（其中 {existingOverlays} 个已有叠加层）" : "");
            }
            else if (selectedTerrains.Count > 0)
            {
                selSummary = $"已选 {selectedTerrains.Count} 个地形，点上方按钮开启积雪。";
            }
            else
            {
                selSummary = "在 Hierarchy 或 Scene 中选中地面、建筑、屋顶或地形。";
            }
            EditorGUILayout.LabelField(selSummary, VRCSnowEditorUI.WordWrapMiniStyle);

            if (skinnedCount > 0)
            {
                EditorGUILayout.LabelField($"已跳过 {skinnedCount} 个蒙皮网格，请手动配置材质。", VRCSnowEditorUI.WordWrapMiniStyle);
            }

            EditorGUILayout.Space(4f);
            int clickedMode = VRCSnowEditorUI.DrawSegmentedButtons(_applyMode, ApplyModeItems, 22f);
            if (clickedMode >= 0 && clickedMode != _applyMode)
            {
                _applyMode = clickedMode;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.Space(4f);

            if (_applyMode == 0)
            {
                DrawOverlayModePanel(targets);
            }
            else
            {
                DrawConvertPbrModePanel(targets, hasCustomToon);
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawTerrainQuickSnowStrip(List<Terrain> selectedTerrains, List<Terrain> unconfiguredSceneTerrains)
        {
            List<Terrain> actionTargets = selectedTerrains.Count > 0 ? selectedTerrains : unconfiguredSceneTerrains;
            int snowCount = 0;
            int maxLayers = 0;
            for (int i = 0; i < actionTargets.Count; i++)
            {
                Terrain t = actionTargets[i];
                if (t == null) continue;
                if (t.materialTemplate != null && t.materialTemplate.shader != null
                    && t.materialTemplate.shader.name == SnowTerrainShaderName)
                {
                    snowCount++;
                }
                if (t.terrainData != null && t.terrainData.terrainLayers != null)
                {
                    maxLayers = Mathf.Max(maxLayers, t.terrainData.terrainLayers.Length);
                }
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            VRCSnowEditorUI.DrawSubHeader("Unity 地形积雪");
            EditorGUILayout.LabelField(
                "保留已刷好的草地/泥土/石子图层，自动设置地形积雪材质并关闭 Draw Instanced。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            if (maxLayers > 4)
            {
                EditorGUILayout.LabelField(
                    $"该地形有 {maxLayers} 层贴图：前 4 层支持积雪与脚印，第 5 层起保持原样。",
                    VRCSnowEditorUI.WordWrapMiniStyle);
            }

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            string scopeTag = selectedTerrains.Count > 0 ? $"选中地形 ({actionTargets.Count})" : $"未配置地形 ({actionTargets.Count})";
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button(
                    new GUIContent($"开启地形积雪 · {scopeTag}", "绑定 M_VRCSnow_SnowTerrain、补全 4 张雪效贴图并关闭 Draw Instanced，不破坏已刷图层。"),
                    GUILayout.Height(24f)))
                {
                    int applied = ApplySnowToTerrains(actionTargets);
                    if (applied > 0)
                    {
                        SetFeedback($"已为 {applied} 个地形开启积雪与脚印。", VRCSnowEditorUI.StatusKind.Ok);
                    }
                    else
                    {
                        SetFeedback("未找到 VRCSnow/Terrain/LitSnowTerrain Shader，请检查插件完整导入。", VRCSnowEditorUI.StatusKind.Error);
                    }
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }

            if (snowCount > 0)
            {
                if (GUILayout.Button(
                    new GUIContent("选中材质", "在 Project 中定位 M_VRCSnow_SnowTerrain。"),
                    EditorStyles.miniButtonLeft, GUILayout.Width(68f), GUILayout.Height(24f)))
                {
                    Material tm = null;
                    for (int k = 0; k < actionTargets.Count; k++)
                    {
                        if (actionTargets[k] != null && actionTargets[k].materialTemplate != null)
                        {
                            tm = actionTargets[k].materialTemplate;
                            break;
                        }
                    }
                    if (tm != null)
                    {
                        Selection.activeObject = tm;
                        EditorGUIUtility.PingObject(tm);
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    if (GUILayout.Button(
                        new GUIContent("恢复默认", "清除地形自定义材质，恢复默认地形。"),
                        EditorStyles.miniButtonRight, GUILayout.Width(60f), GUILayout.Height(24f)))
                    {
                        int restored = RestoreDefaultTerrainMaterial(actionTargets);
                        SetFeedback($"已将 {restored} 个地形恢复为默认地形材质。", VRCSnowEditorUI.StatusKind.Ok);
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void DrawOverlayModePanel(List<MeshRenderer> targets)
        {
            EditorGUILayout.LabelField(
                "在表面叠一层透明积雪（保留原 Shader），晴天或屋顶下自动隐藏。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            _overlayMaterial = (Material)EditorGUILayout.ObjectField(
                new GUIContent("叠加层材质", "默认使用 M_VRCSnow_SnowOverlay；如需单独调厚可点右侧复制。"),
                _overlayMaterial, typeof(Material), false);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button(new GUIContent("复制独立材质", "在 Materials/CustomOverlays/ 下新建一份独立叠加材质。"), EditorStyles.miniButton, GUILayout.Width(86f)))
                {
                    Material dup = DuplicateOverlayMaterial(_overlayMaterial);
                    if (dup != null)
                    {
                        _overlayMaterial = dup;
                        EditorGUIUtility.PingObject(dup);
                        SetFeedback($"已新建叠加材质：{dup.name}", VRCSnowEditorUI.StatusKind.Ok);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(Application.isPlaying || targets.Count == 0))
            {
                if (GUILayout.Button($"叠加积雪层 ({targets.Count})", GUILayout.Height(26f)))
                {
                    int applied = ApplyOverlayToTargets(targets, _overlayMaterial);
                    if (applied > 0)
                    {
                        SetFeedback($"已为 {applied} 个物体叠加/更新积雪层（保留原 Shader）。", VRCSnowEditorUI.StatusKind.Ok);
                    }
                    else
                    {
                        SetFeedback("未找到有效叠加材质，请确认 VRCSnow/Overlay/SnowAccumOverlay Shader 存在。", VRCSnowEditorUI.StatusKind.Error);
                    }
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }

            List<GameObject> removableOverlays = _cachedSelectedOverlays;
            EditorGUILayout.Space(2f);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(removableOverlays.Count == 0))
            {
                if (GUILayout.Button($"选中叠加层 ({removableOverlays.Count})", EditorStyles.miniButtonLeft, GUILayout.Height(20f)))
                {
                    Selection.objects = removableOverlays.ToArray();
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(Application.isPlaying || removableOverlays.Count == 0))
            {
                if (GUILayout.Button($"移除叠加层 ({removableOverlays.Count})", EditorStyles.miniButtonRight, GUILayout.Height(20f)))
                {
                    int removed = RemoveGeneratedChildren(removableOverlays, "Remove VRCSnow Overlay");
                    SetFeedback($"已移除 {removed} 个积雪叠加层。", VRCSnowEditorUI.StatusKind.Ok);
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndHorizontal();

            if (_cachedRevertableObjCount > 0)
            {
                EditorGUILayout.Space(2f);
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    if (GUILayout.Button(
                        new GUIContent($"还原原材质 ({_cachedRevertableObjCount})", "将之前转为积雪 PBR 的物体一键恢复原材质（重启 Unity 后仍有效，支持旧版预制体）。"),
                        EditorStyles.miniButton, GUILayout.Height(20f)))
                    {
                        RunRevertSelectedObjectsFeedback(_cachedSelectedRevertTargets);
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        private void RunRevertSelectedObjectsFeedback(IReadOnlyList<Renderer> targets)
        {
            int restored = VRCSnowMaterialBackupStore.RevertRenderersToOriginalMaterials(
                targets, out int prefabCount, out int inPlaceCount, out int missingCount);
            if (restored > 0)
            {
                List<string> notes = new List<string> { $"已还原 {restored} 个物体的原材质" };
                if (prefabCount > 0) notes.Add($"其中 {prefabCount} 个通过预制体默认材质恢复");
                if (inPlaceCount > 0) notes.Add($"还原 {inPlaceCount} 个原地材质 Shader");
                if (missingCount > 0) notes.Add($"{missingCount} 个部分原材质已丢失");
                SetFeedback(string.Join("，", notes) + "。", missingCount > 0 ? VRCSnowEditorUI.StatusKind.Warning : VRCSnowEditorUI.StatusKind.Ok);
            }
            else if (missingCount > 0)
            {
                SetFeedback($"未能还原：{missingCount} 个物体的原材质或原 Shader 已不在工程中。", VRCSnowEditorUI.StatusKind.Warning);
            }
            else
            {
                SetFeedback("所选物体没有可还原的积雪材质记录。", VRCSnowEditorUI.StatusKind.Warning);
            }
        }

        private void DrawConvertPbrModePanel(List<MeshRenderer> targets, bool hasCustomToon)
        {
            EditorGUILayout.LabelField(
                "将 Standard / PBR 材质转为积雪 Shader 并保留原贴图（自动跳过玻璃与水体）；整栋第三方建筑建议改用「叠加积雪层」。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            if (hasCustomToon)
            {
                EditorGUILayout.Space(2f);
                EditorGUILayout.LabelField(
                    "选中物体包含卡通或第三方 Shader（如 lilToon / Poiyomi），建议改用「叠加积雪层」保留原画风。",
                    VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
            }

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("转换预设", "按部位设置积雪覆盖与脚印强度。"));
            int pIdx = Mathf.Clamp((int)_objPbrPreset, 0, ObjectPbrPresetItems.Length - 1);
            int nextP = VRCSnowEditorUI.DrawSegmentedButtons(pIdx, ObjectPbrPresetItems, 20f);
            if (nextP >= 0 && nextP != pIdx)
            {
                _objPbrPreset = (SnowMaterialPreset)nextP;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();

            bool isWallPreset = _objPbrPreset == SnowMaterialPreset.WallMinimalSnow;
            using (new EditorGUI.DisabledScope(isWallPreset))
            {
                bool displayedSkip = !isWallPreset && _skipVerticalWalls;
                bool nextSkip = EditorGUILayout.Toggle(
                    new GUIContent("跳过纯竖直墙面", "自动跳过外墙、窗框与立柱，防止整栋建筑换材质时墙壁变白；若专门给墙面轻挂雪请选「墙面」预设或取消勾选。"),
                    displayedSkip);
                if (!isWallPreset) _skipVerticalWalls = nextSkip;
            }
            if (isWallPreset)
            {
                EditorGUILayout.LabelField("已选「墙面」预设，本次会包含墙面网格。", VRCSnowEditorUI.WordWrapMiniStyle);
            }

            _cloneOnConvert = EditorGUILayout.Toggle(
                new GUIContent("克隆新材质", "在 Materials/Converted/ 生成新材质球，不修改原资产。"),
                _cloneOnConvert);

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(Application.isPlaying || targets.Count == 0))
            {
                if (GUILayout.Button($"转为积雪 PBR ({targets.Count})", GUILayout.Height(26f)))
                {
                    bool effectiveSkipWalls = _skipVerticalWalls && !isWallPreset;
                    int matCount = ConvertTargetsToLitSnowSurface(
                        targets, _objPbrPreset, _cloneOnConvert, effectiveSkipWalls,
                        out int skippedAlreadySnow, out int skippedTransparent, out int foliageConverted,
                        out int skippedVerticalWalls, out int missingAlbedoWarnCount);
                    if (matCount > 0)
                    {
                        List<string> notes = new List<string> { $"已转换 {matCount} 个材质" };
                        if (foliageConverted > 0) notes.Add($"含 {foliageConverted} 个树叶材质");
                        if (skippedVerticalWalls > 0) notes.Add($"自动跳过 {skippedVerticalWalls} 个纯竖直墙面");
                        if (skippedTransparent > 0) notes.Add($"跳过 {skippedTransparent} 个透明/水体材质");
                        if (skippedAlreadySnow > 0) notes.Add($"跳过 {skippedAlreadySnow} 个已有雪材质");
                        if (missingAlbedoWarnCount > 0) notes.Add($"{missingAlbedoWarnCount} 个自定义材质未识别到主贴图，如外观异常可点下方「还原原材质」");
                        SetFeedback(string.Join("，", notes) + "。",
                            missingAlbedoWarnCount > 0 ? VRCSnowEditorUI.StatusKind.Warning : VRCSnowEditorUI.StatusKind.Ok);
                    }
                    else if (skippedVerticalWalls > 0 || skippedAlreadySnow > 0 || skippedTransparent > 0)
                    {
                        List<string> skipNotes = new List<string>();
                        if (skippedVerticalWalls > 0) skipNotes.Add($"跳过竖直墙面 {skippedVerticalWalls} 个");
                        if (skippedAlreadySnow > 0) skipNotes.Add($"已有雪材质 {skippedAlreadySnow} 个");
                        if (skippedTransparent > 0) skipNotes.Add($"透明/水体 {skippedTransparent} 个");
                        SetFeedback($"无可转换材质（{string.Join("，", skipNotes)}）。", VRCSnowEditorUI.StatusKind.Warning);
                    }
                    else
                    {
                        SetFeedback("未找到可转换的材质，或缺少 VRCSnow/Surface/LitSnowSurface Shader。", VRCSnowEditorUI.StatusKind.Error);
                    }
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }

            EditorGUILayout.Space(2f);
            using (new EditorGUI.DisabledScope(Application.isPlaying || _cachedRevertableObjCount == 0))
            {
                if (GUILayout.Button(
                    new GUIContent($"还原原材质 ({_cachedRevertableObjCount})", "将选中物体恢复为转换前的原材质（重启 Unity 后仍有效，也支持旧版预制体一键恢复）。"),
                    EditorStyles.miniButton, GUILayout.Height(22f)))
                {
                    RunRevertSelectedObjectsFeedback(_cachedSelectedRevertTargets);
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }
        }

        // =========================================================================
        // Section 3: Where Snow Accumulates vs. Where Snow Is Blocked!
        // =========================================================================
        private void DrawSnowRegionControlSection(VRCSnowWeatherController ctrl)
        {
            if (!VRCSnowEditorUI.DrawSectionHeader("QuickNoSnow", "3. 屋顶防雪与禁雪区", true))
            {
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.LabelField(
                "判定规则：头顶有实心屋顶就不积雪。若屋顶是透明玻璃、单面顶或在排除层，用下方排查或防雪空气墙处理。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            DrawSelectedRoofDiagnostic(ctrl);
            VRCSnowEditorUI.DrawDivider();

            // 3A. Unlimited-Count Indoor No-Snow Air-Walls
            VRCSnowEditorUI.DrawSubHeader("防雪空气墙");
            EditorGUILayout.LabelField(
                "选中房间、走廊或屋檐后添加，自动按包围盒包裹；不限数量，游戏内隐形且无碰撞。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            List<GameObject> blockers = _cachedBlockers;
            EditorGUILayout.Space(2f);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"场景已有：{blockers.Count} 个", VRCSnowEditorUI.MiniMutedStyle);
            GUILayout.FlexibleSpace();

            bool showBl = VRCSnowSceneViewPreview.ShowBlockersInEditor;
            bool nextShowBl = GUILayout.Toggle(
                showBl,
                new GUIContent("视口显示", "仅控制 Scene 视口里的青蓝预览框，游戏内始终隐形。"),
                EditorStyles.miniButtonLeft, GUILayout.Width(62f));
            if (nextShowBl != showBl)
            {
                VRCSnowSceneViewPreview.ShowBlockersInEditor = nextShowBl;
            }

            using (new EditorGUI.DisabledScope(blockers.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("选中全部", "选中场景中所有防雪空气墙。"), EditorStyles.miniButtonRight, GUILayout.Width(62f)))
                {
                    Selection.objects = blockers.ToArray();
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(3f);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent("添加方形防雪墙", "已选物体时自动按尺寸包裹。"), GUILayout.Height(25f)))
                {
                    GameObject created = CreateNoSnowZone(false);
                    if (created != null)
                    {
                        SetFeedback($"已创建方形防雪空气墙「{created.name}」。", VRCSnowEditorUI.StatusKind.Ok);
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
                if (GUILayout.Button(new GUIContent("添加圆柱防雪区", "适合圆形凉亭或穹顶。"), GUILayout.Width(108f), GUILayout.Height(25f)))
                {
                    GameObject created = CreateNoSnowZone(true);
                    if (created != null)
                    {
                        SetFeedback($"已创建圆柱防雪区「{created.name}」。", VRCSnowEditorUI.StatusKind.Ok);
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
                EditorGUILayout.EndHorizontal();
            }

            // 3B. Transparent Glass Roof / Skylight 1:1 Exact-Mesh Blocker
            VRCSnowEditorUI.DrawDivider(5f);
            VRCSnowEditorUI.DrawSubHeader("玻璃屋顶 / 天窗 / 单面顶封顶");
            EditorGUILayout.LabelField(
                "透明玻璃或单面天花板不写入深度图，贴合原网格生成隐形封顶即可防漏雪。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            List<MeshRenderer> unsealedGlass = _cachedUnsealedGlass;
            if (unsealedGlass.Count > 0)
            {
                string firstGlassName = unsealedGlass[0] != null ? unsealedGlass[0].gameObject.name : "(已删除)";
                EditorGUILayout.Space(2f);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(
                    $"发现 {unsealedGlass.Count} 个未封顶透明屋顶（如 {firstGlassName}）",
                    VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
                if (GUILayout.Button("选中", EditorStyles.miniButtonLeft, GUILayout.Width(42f)))
                {
                    List<UnityEngine.Object> gos = new List<UnityEngine.Object>(unsealedGlass.Count);
                    for (int k = 0; k < unsealedGlass.Count; k++)
                    {
                        if (unsealedGlass[k] != null) gos.Add(unsealedGlass[k].gameObject);
                    }
                    if (gos.Count > 0) Selection.objects = gos.ToArray();
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    if (GUILayout.Button("全部封顶", EditorStyles.miniButtonRight, GUILayout.Width(64f)))
                    {
                        int sealedCount = ApplyGlassRoofBlockerToTargets(unsealedGlass);
                        SetFeedback($"已为 {sealedCount} 个透明屋顶生成防雪封顶。", VRCSnowEditorUI.StatusKind.Ok);
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
                EditorGUILayout.EndHorizontal();
            }

            List<MeshRenderer> selTargets = _cachedSelectedTargets;
            List<GameObject> selRoofBlockers = _cachedSelectedRoofBlockers;
            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(Application.isPlaying || selTargets.Count == 0))
            {
                if (GUILayout.Button(
                    new GUIContent($"贴合选中屋顶封顶 ({selTargets.Count})", "按原网格生成 1:1 隐形防雪层。"),
                    GUILayout.Height(22f)))
                {
                    int sealedCount = ApplyGlassRoofBlockerToTargets(selTargets);
                    SetFeedback($"已为选中的 {sealedCount} 个屋顶生成防雪封顶。", VRCSnowEditorUI.StatusKind.Ok);
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(Application.isPlaying || selRoofBlockers.Count == 0))
            {
                if (GUILayout.Button(
                    new GUIContent($"移除 ({selRoofBlockers.Count})", "移除选中物体下的防雪封顶。"),
                    GUILayout.Width(72f), GUILayout.Height(22f)))
                {
                    int removed = RemoveGeneratedChildren(selRoofBlockers, "Remove VRCSnow Glass Roof Blocker");
                    VRCSnowSceneViewPreview.MarkDirty();
                    SetFeedback($"已移除 {removed} 个屋顶封顶。", VRCSnowEditorUI.StatusKind.Ok);
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndHorizontal();

            // 3C. Per-Object Snow Rule Override
            VRCSnowEditorUI.DrawDivider(5f);
            VRCSnowEditorUI.DrawSubHeader("单物体积雪开关");
            EditorGUILayout.LabelField(
                "选中单个物体，指定它不积雪、随屋顶遮挡或无视屋顶强制积雪。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUILayout.Space(3f);
            using (new EditorGUI.DisabledScope(Application.isPlaying || selTargets.Count == 0))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent($"禁止积雪 ({selTargets.Count})", "清除所选物体积雪（共用材质时自动克隆隔离）。"), EditorStyles.miniButtonLeft, GUILayout.Height(22f)))
                {
                    int n = SetObjectsSnowRule(selTargets, SnowObjectRule.BlockSnow, _overlayMaterial);
                    SetFeedback($"已将 {n} 个物体设为禁止积雪。", VRCSnowEditorUI.StatusKind.Ok);
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(new GUIContent("随屋顶积雪", "恢复积雪并启用屋顶遮挡。"), EditorStyles.miniButtonMid, GUILayout.Height(22f)))
                {
                    int n = SetObjectsSnowRule(selTargets, SnowObjectRule.AllowFollowRoof, _overlayMaterial);
                    SetFeedback($"已将 {n} 个物体设为随屋顶积雪。", VRCSnowEditorUI.StatusKind.Ok);
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(new GUIContent("强制积雪", "无视头顶屋顶强制积雪。"), EditorStyles.miniButtonRight, GUILayout.Height(22f)))
                {
                    int n = SetObjectsSnowRule(selTargets, SnowObjectRule.ForceIgnoreRoof, _overlayMaterial);
                    SetFeedback($"已将 {n} 个物体设为强制积雪。", VRCSnowEditorUI.StatusKind.Ok);
                    InvalidateCaches();
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();
            }

            // 3D. Soft-Edge Local 3D Melt / Exclusion Mask Zones
            VRCSnowEditorUI.DrawDivider(5f);
            VRCSnowEditorUI.DrawSubHeader("局部融雪盒 (最多 4 个)");
            EditorGUILayout.LabelField(
                "在露天雪地里融出带柔和边缘的无雪圈（同时挡落雪），适合篝火、壁炉或温泉。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUILayout.Space(3f);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button("新建融雪盒并绑定", GUILayout.Height(23f)))
                {
                    GameObject zoneGO = CreateAndBindMaskZone(ctrl);
                    if (zoneGO != null)
                    {
                        SetFeedback($"已新建融雪盒「{zoneGO.name}」，可在 Inspector 调整尺寸与边缘羽化。", VRCSnowEditorUI.StatusKind.Ok);
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
            }

            if (ctrl != null && ctrl.maskZones != null && ctrl.maskZones.Length > 0)
            {
                EditorGUILayout.Space(2f);
                for (int i = 0; i < ctrl.maskZones.Length; i++)
                {
                    VRCSnowMaskZone z = ctrl.maskZones[i];
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.Label($"槽位 {i}:", GUILayout.Width(44f));
                    using (new EditorGUI.DisabledScope(true))
                    {
                        EditorGUILayout.ObjectField(z, typeof(VRCSnowMaskZone), true);
                    }
                    if (z != null && GUILayout.Button("选中", EditorStyles.miniButtonLeft, GUILayout.Width(42f)))
                    {
                        Selection.activeGameObject = z.gameObject;
                        SceneView.FrameLastActiveSceneView();
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                    using (new EditorGUI.DisabledScope(Application.isPlaying))
                    {
                        if (GUILayout.Button("解绑", EditorStyles.miniButtonRight, GUILayout.Width(42f)))
                        {
                            UnbindMaskZoneSlot(ctrl, i);
                            SetFeedback($"已解绑融雪盒槽位 {i}。", VRCSnowEditorUI.StatusKind.Ok);
                            InvalidateCaches();
                            GUIUtility.ExitGUI();
                        }
                    }
                    EditorGUILayout.EndHorizontal();
                }
            }

            EditorGUILayout.Space(2f);
            if (VRCSnowEditorUI.DrawSubFoldout("NoSnowTips", "说明：空气墙 / 融雪盒 / 单物体开关怎么选？", false))
            {
                EditorGUILayout.LabelField(
                    "• 室内、走廊、凉亭、透明顶防雪 → 用「防雪空气墙」或「封顶」，不限数量，同时挡落雪和积雪。\n" +
                    "• 篝火、壁炉、温泉周边融出无雪圈 → 用「局部融雪盒」，带柔和边缘（最多 4 个）。\n" +
                    "• 单个物体禁雪或室内强制积雪 → 用「单物体积雪开关」。\n" +
                    "• 普通双面实心屋顶自动挡雪；透明玻璃顶或单面天花板才需要封顶。",
                    VRCSnowEditorUI.WordWrapMiniStyle);
            }

            EditorGUILayout.EndVertical();
        }

        private void SetFeedback(string msg, VRCSnowEditorUI.StatusKind kind)
        {
            _lastFeedback = msg;
            _lastFeedbackKind = kind;
        }

        private static string GetPresetLabel(SnowMaterialPreset preset)
        {
            switch (preset)
            {
                case SnowMaterialPreset.FootprintGround: return "踩雪路面";
                case SnowMaterialPreset.WallMinimalSnow: return "墙面轻雪";
                case SnowMaterialPreset.FoliageCutout: return "积雪树叶";
                default: return "积雪材质";
            }
        }

        // =========================================================================
        // Static MenuItems: Tools / GameObject / Assets / CONTEXT Material
        // =========================================================================
        [MenuItem("Tools/VRCSnow/快速接入与防雪区", false, 11)]
        public static void OpenQuickSetupTab()
        {
            VRCSnowControlPanelWindow.OpenTab(1);
        }

        [MenuItem("GameObject/VRCSnow/方形防雪空气墙", false, 10)]
        public static void MenuCreateNoSnowBox(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 防雪空气墙", "请先退出运行模式（Play Mode）后再创建防雪墙。", "知道了"); return; }
            CreateNoSnowZone(false);
        }

        [MenuItem("GameObject/VRCSnow/圆柱防雪区", false, 11)]
        public static void MenuCreateNoSnowCylinder(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 防雪区", "请先退出运行模式（Play Mode）后再创建防雪区。", "知道了"); return; }
            CreateNoSnowZone(true);
        }

        [MenuItem("GameObject/VRCSnow/叠加积雪层", false, 12)]
        public static void MenuApplyOverlayToSelection(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 叠加积雪层", "请先退出运行模式（Play Mode）后再操作。", "知道了"); return; }
            List<MeshRenderer> targets = CollectSelectedTargetMeshRenderers(true, out _, out _, out _);
            if (targets.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 叠加积雪层", "请先在 Hierarchy 或 Scene 中选中包含 MeshRenderer 的物体。", "知道了");
                return;
            }
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(DefaultOverlayMatPath);
            int applied = ApplyOverlayToTargets(targets, mat);
            Debug.Log($"[VRCSnow] Applied/updated SnowAccumOverlay on {applied} mesh(es).");
        }

        [MenuItem("GameObject/VRCSnow/转为积雪 PBR", false, 13)]
        public static void MenuConvertObjectsToSnowPbr(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("VRCSnow 转为积雪 PBR", "请先退出运行模式（Play Mode）后再转换材质。", "知道了");
                return;
            }
            List<MeshRenderer> targets = CollectSelectedTargetMeshRenderers(true, out _, out _, out _);
            List<Terrain> terrains = CollectSelectedTerrains(true);
            if (targets.Count == 0 && terrains.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 转为积雪 PBR", "请先在 Hierarchy 或 Scene 中选中包含 MeshRenderer 或 Terrain 的物体。", "知道了");
                return;
            }
            int matCount = ConvertTargetsToLitSnowSurface(
                targets, SnowMaterialPreset.GeneralSurface, true, true,
                out int skipped, out int skippedTrans, out int foliageCount,
                out int skippedWalls, out int missingAlbedo);
            int terCount = ApplySnowToTerrains(terrains);
            Debug.Log($"[VRCSnow] Converted {matCount} material(s) (foliage={foliageCount}, skippedWalls={skippedWalls}, skippedSnow={skipped}, skippedTransparent={skippedTrans}, missingAlbedoWarn={missingAlbedo}) and {terCount} terrain(s) to VRCSnow.");
        }

        [MenuItem("GameObject/VRCSnow/透明屋顶封顶", false, 14)]
        public static void MenuSealGlassRoofSelection(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 透明屋顶封顶", "请先退出运行模式（Play Mode）后再封顶。", "知道了"); return; }
            List<MeshRenderer> targets = CollectSelectedTargetMeshRenderers(true, out _, out _, out _);
            if (targets.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 透明屋顶封顶", "请先在 Hierarchy 或 Scene 中选中玻璃屋顶、天窗或单面天花板网格。", "知道了");
                return;
            }
            int sealedCount = ApplyGlassRoofBlockerToTargets(targets);
            Debug.Log($"[VRCSnow] Sealed {sealedCount} roof mesh(es) with exact-fit NoSnowBlocker.");
        }

        [MenuItem("GameObject/VRCSnow/禁止积雪", false, 15)]
        public static void MenuBlockSnowOnSelection(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 禁止积雪", "请先退出运行模式（Play Mode）后再设置积雪开关。", "知道了"); return; }
            List<MeshRenderer> targets = CollectSelectedTargetMeshRenderers(true, out _, out _, out _);
            if (targets.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 禁止积雪", "请先选中需要禁止积雪的物体。", "知道了");
                return;
            }
            int n = SetObjectsSnowRule(targets, SnowObjectRule.BlockSnow, AssetDatabase.LoadAssetAtPath<Material>(DefaultOverlayMatPath));
            Debug.Log($"[VRCSnow] Set {n} object(s) to BlockSnow.");
        }

        [MenuItem("GameObject/VRCSnow/开启地形积雪", false, 16)]
        public static void MenuApplySnowTerrainSelection(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 地形积雪", "请先退出运行模式（Play Mode）后再配置地形积雪。", "知道了"); return; }
            List<Terrain> terrains = CollectSelectedTerrains(true);
            if (terrains.Count == 0) terrains = FindNonSnowSceneTerrains();
            if (terrains.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 地形积雪", "未在当前选中项或场景中找到需要配置的 Unity Terrain 地形。", "知道了");
                return;
            }
            int applied = ApplySnowToTerrains(terrains);
            Debug.Log($"[VRCSnow] Enabled LitSnowTerrain on {applied} Terrain(s) while preserving all painted TerrainLayers.");
        }

        [MenuItem("GameObject/VRCSnow/还原原材质", false, 17)]
        public static void MenuRevertObjectsToOriginalMaterials(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("VRCSnow 还原原材质", "请先退出运行模式（Play Mode）后再还原材质。", "知道了");
                return;
            }
            List<Renderer> targets = CollectSelectedRevertableRenderers(true);
            if (targets.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 还原原材质", "请先在 Hierarchy 或 Scene 中选中需要还原的物体或建筑父节点。", "知道了");
                return;
            }
            int restored = VRCSnowMaterialBackupStore.RevertRenderersToOriginalMaterials(
                targets, out int prefabCount, out int inPlaceCount, out int missingCount);
            if (restored == 0)
            {
                string msg = missingCount > 0
                    ? $"未能还原：{missingCount} 个物体的原材质或原 Shader 已不在当前工程中。"
                    : "所选物体没有可还原的积雪材质记录（如为非预制体的旧版场景，请在原材质目录中手动拖回原材质）。";
                EditorUtility.DisplayDialog("VRCSnow 还原原材质", msg, "知道了");
                return;
            }
            Debug.Log($"[VRCSnow] Reverted {restored} renderer(s) to original materials (prefabFallback={prefabCount}, inPlaceShader={inPlaceCount}, missingOrigin={missingCount}).");
        }

        [MenuItem("CONTEXT/Terrain/VRCSnow: 开启地形积雪", false, 300)]
        public static void MenuContextTerrainSnow(MenuCommand cmd)
        {
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 地形积雪", "请先退出运行模式（Play Mode）后再配置地形积雪。", "知道了"); return; }
            Terrain t = cmd.context as Terrain;
            if (t == null) return;
            int applied = ApplySnowToTerrains(new List<Terrain> { t });
            Debug.Log($"[VRCSnow] Enabled LitSnowTerrain on Terrain '{t.name}' (applied={applied}).");
        }

        // --- Project Window Right-Click Material Context Menus (Assets/VRCSnow/...) ---
        [MenuItem("Assets/VRCSnow/转为积雪材质 (原地)", false, 2000)]
        public static void MenuAssetsConvertMaterialsInPlace()
        {
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            if (mats.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 材质积雪化", "请先在 Project 窗口选中至少一个材质球（.mat）或包含材质的文件夹。", "知道了");
                return;
            }
            int changed = ConvertMaterialAssetsToSnow(mats, SnowMaterialPreset.GeneralSurface, false, out int repaired, out int cloned, out int replaced);
            Debug.Log($"[VRCSnow] Material snow conversion done: upgraded={changed}, repaired={repaired}, autoCloned={cloned}, sceneSwapped={replaced}.");
        }

        [MenuItem("Assets/VRCSnow/转为积雪材质 (原地)", true, 2000)]
        private static bool ValidateAssetsHasMaterials()
        {
            return !Application.isPlaying && CollectTargetMaterialsForSnow(null, out _, out _, out _).Count > 0;
        }

        [MenuItem("Assets/VRCSnow/克隆为积雪材质", false, 2001)]
        public static void MenuAssetsConvertMaterialsCloned()
        {
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            if (mats.Count == 0) return;
            int changed = ConvertMaterialAssetsToSnow(mats, SnowMaterialPreset.GeneralSurface, true, out int repaired, out int cloned, out int replaced);
            Debug.Log($"[VRCSnow] Material cloned snow done: upgraded={changed}, repaired={repaired}, cloned={cloned}, sceneSwapped={replaced}.");
        }

        [MenuItem("Assets/VRCSnow/克隆为积雪材质", true, 2001)]
        private static bool ValidateAssetsHasMaterialsClone() => ValidateAssetsHasMaterials();

        [MenuItem("Assets/VRCSnow/给场景物体叠雪", false, 2002)]
        public static void MenuAssetsOverlaySceneUsers()
        {
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            List<MeshRenderer> users = FindSceneRenderersUsingMaterials(mats);
            if (users.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 叠加积雪层", "当前打开的场景中没有找到使用所选材质的 MeshRenderer 物体。", "知道了");
                return;
            }
            Material ovMat = AssetDatabase.LoadAssetAtPath<Material>(DefaultOverlayMatPath);
            int applied = ApplyOverlayToTargets(users, ovMat);
            Debug.Log($"[VRCSnow] Applied SnowAccumOverlay to {applied} scene object(s) using selected material(s).");
        }

        [MenuItem("Assets/VRCSnow/给场景物体叠雪", true, 2002)]
        private static bool ValidateAssetsOverlaySceneUsers() => ValidateAssetsHasMaterials();

        [MenuItem("Assets/VRCSnow/转为积雪树叶", false, 2003)]
        public static void MenuAssetsConvertFoliage()
        {
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            if (mats.Count == 0) return;
            int changed = ConvertMaterialAssetsToSnow(mats, SnowMaterialPreset.FoliageCutout, false, out int repaired, out int cloned, out int replaced);
            Debug.Log($"[VRCSnow] Converted {changed} material(s) to LitSnowFoliage (repaired={repaired}, cloned={cloned}, sceneSwapped={replaced}).");
        }

        [MenuItem("Assets/VRCSnow/转为积雪树叶", true, 2003)]
        private static bool ValidateAssetsConvertFoliage() => ValidateAssetsHasMaterials();

        [MenuItem("Assets/VRCSnow/补全雪效贴图", false, 2004)]
        public static void MenuAssetsRepairSnowTextures()
        {
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            int fixedCount = RepairMissingSnowTextures(mats);
            Debug.Log($"[VRCSnow] Repaired missing snow textures on {fixedCount} material(s).");
        }

        [MenuItem("Assets/VRCSnow/补全雪效贴图", true, 2004)]
        private static bool ValidateAssetsRepairSnowTextures()
        {
            if (Application.isPlaying) return false;
            CollectTargetMaterialsForSnow(null, out int missingTex, out _, out _);
            return missingTex > 0;
        }

        [MenuItem("Assets/VRCSnow/还原原 Shader", false, 2005)]
        public static void MenuAssetsRevertMaterialShader()
        {
            if (Application.isPlaying) return;
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            int reverted = VRCSnowMaterialBackupStore.RevertMaterialAssetsShader(mats, out int missingSh);
            Debug.Log($"[VRCSnow] Reverted {reverted} material shader(s) to original (missingShader={missingSh}).");
        }

        [MenuItem("Assets/VRCSnow/还原原 Shader", true, 2005)]
        private static bool ValidateAssetsRevertMaterialShader()
        {
            if (Application.isPlaying) return false;
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            for (int i = 0; i < mats.Count; i++)
            {
                if (VRCSnowMaterialBackupStore.CanRevertMaterialShader(mats[i])) return true;
            }
            return false;
        }

        // --- Inspector Material Header Context Menus ---
        [MenuItem("CONTEXT/Material/VRCSnow: 转为积雪材质", false, 300)]
        public static void MenuContextMaterialConvertSnow(MenuCommand cmd)
        {
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 材质转换", "请先退出运行模式（Play Mode）后再转换材质。", "知道了"); return; }
            Material mat = cmd.context as Material;
            if (mat == null || IsSystemNonSurfaceVRCSnowMaterial(mat)) return;
            int changed = ConvertMaterialAssetsToSnow(new List<Material> { mat }, SnowMaterialPreset.GeneralSurface, false, out int repaired, out int cloned, out int replaced, out _);
            Debug.Log($"[VRCSnow] Inspector Material snow done on '{mat.name}': upgraded={changed}, repaired={repaired}, autoCloned={cloned}, sceneSwapped={replaced}.");
        }

        [MenuItem("CONTEXT/Material/VRCSnow: 转为积雪树叶", false, 301)]
        public static void MenuContextMaterialConvertFoliage(MenuCommand cmd)
        {
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 材质转换", "请先退出运行模式（Play Mode）后再转换材质。", "知道了"); return; }
            Material mat = cmd.context as Material;
            if (mat == null || IsSystemNonSurfaceVRCSnowMaterial(mat)) return;
            int changed = ConvertMaterialAssetsToSnow(new List<Material> { mat }, SnowMaterialPreset.FoliageCutout, false, out int repaired, out int cloned, out int replaced, out _);
            Debug.Log($"[VRCSnow] Inspector Material foliage done on '{mat.name}': upgraded={changed}, repaired={repaired}, autoCloned={cloned}, sceneSwapped={replaced}.");
        }

        [MenuItem("CONTEXT/Material/VRCSnow: 补全雪效贴图", false, 302)]
        public static void MenuContextMaterialRepairTextures(MenuCommand cmd)
        {
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 补全贴图", "请先退出运行模式（Play Mode）后再补全贴图。", "知道了"); return; }
            Material mat = cmd.context as Material;
            if (mat == null) return;
            int fixedCount = RepairMissingSnowTextures(new List<Material> { mat });
            Debug.Log($"[VRCSnow] Inspector Material repair on '{mat.name}': fixed={fixedCount}.");
        }

        private static bool IsDuplicateMultiSelectInvocation(MenuCommand menuCommand)
        {
            if (menuCommand == null || menuCommand.context == null) return false;
            if (Selection.activeObject != null) return Selection.activeObject != menuCommand.context;
            GameObject[] gos = Selection.gameObjects;
            if (gos != null && gos.Length > 0) return gos[0] != menuCommand.context;
            return false;
        }

        public static bool IsWeatherRigOcclusionHealthy(VRCSnowWeatherController ctrl, out string diagnostic)
        {
            return IsWeatherRigOcclusionHealthy(ctrl, out diagnostic, out _);
        }

        /// <summary>
        /// Checks whether a VRCSnowWeatherController has valid, active OverheadOcclusionCamera, RT_VRCSnow_HeightDepth,
        /// cullingMask (includes Layer 2, excludes 12 non-roof layers), and farClipPlane coverage.
        /// Separates hard configuration errors (isHardError=true) from user-toggled occlusion off (isHardError=false).
        /// </summary>
        public static bool IsWeatherRigOcclusionHealthy(VRCSnowWeatherController ctrl, out string diagnostic, out bool isHardError)
        {
            diagnostic = null;
            isHardError = true;
            if (ctrl == null) { diagnostic = "场景缺少雪天主控。"; return false; }

            Camera occCam = ctrl.occlusionDepthCamera;
            if (occCam == null)
            {
                diagnostic = "缺少防雪深度相机引用，屋顶与防雪空气墙不会生效。";
                return false;
            }
            if (!occCam.gameObject.activeInHierarchy)
            {
                diagnostic = "防雪深度相机或其父节点被禁用，屋顶防雪无法工作。";
                return false;
            }

            RenderTexture occRT = ctrl.occlusionDepthTexture;
            if (occRT == null)
            {
                diagnostic = "缺少深度贴图 (RT_VRCSnow_HeightDepth) 引用，屋顶与防雪空气墙不会生效。";
                return false;
            }
            if (occRT.format != RenderTextureFormat.Depth)
            {
                diagnostic = "深度贴图格式不是 Depth，防雪深度图无法正确读取。";
                return false;
            }
            if (occCam.targetTexture != occRT)
            {
                diagnostic = "防雪深度相机的 Target Texture 与主控引用不一致。";
                return false;
            }
            if (!occCam.orthographic || occCam.clearFlags != CameraClearFlags.Depth)
            {
                diagnostic = "防雪深度相机必须为正交 (Orthographic) 且 Clear Flags = Depth。";
                return false;
            }
            if ((occCam.cullingMask & (1 << 2)) == 0)
            {
                diagnostic = "旧版防雪深度相机排除了 Layer 2 (Ignore Raycast)，该层上的屋顶或空气墙会漏雪。";
                return false;
            }
            if ((occCam.cullingMask & ExcludedOcclusionLayers) != 0)
            {
                diagnostic = "防雪深度相机包含水体/特效/玩家排除层，可能触发自遮挡或 DX12 报错。";
                return false;
            }
            float minRequiredFar = Mathf.Max(200f, ctrl.occlusionCameraHeight + 120f) - 0.5f;
            if (occCam.farClipPlane < minRequiredFar)
            {
                diagnostic = $"防雪深度相机远裁面 ({occCam.farClipPlane:F0}m) 小于所需距离 ({minRequiredFar:F0}m)，低处地面会漏雪。";
                return false;
            }
            if (!ctrl.useOverheadOcclusion)
            {
                isHardError = false;
                diagnostic = "主控的「屋顶防漏雪」已关闭，室内将会积雪。";
                return false;
            }

            isHardError = false;
            return true;
        }

        /// <summary>
        /// One-click self-repair for VRCSnowWeatherController occlusion camera & RenderTexture bindings
        /// (activates parent chain, repairs camera flags/cullingMask/farClipPlane & Depth RT, syncs Udon proxy, marks Prefab/Scene dirty).
        /// </summary>
        public static bool AutoRepairWeatherRigOcclusion(VRCSnowWeatherController ctrl)
        {
            if (Application.isPlaying)
            {
                Debug.LogWarning("[VRCSnow] 请先退出运行模式后再一键修复防雪深度相机与深度贴图。");
                return false;
            }
            if (ctrl == null) return false;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Auto-Repair VRCSnow Overhead Occlusion");

            float safeCamHeight = Mathf.Max(8f, ctrl.occlusionCameraHeight > 1f ? ctrl.occlusionCameraHeight : 64f);
            float safeOrtho = Mathf.Max(8f, ctrl.occlusionOrthoSize > 1f ? ctrl.occlusionOrthoSize : 48f);
            float safeFar = Mathf.Max(200f, safeCamHeight + 120f);

            // 1. Recover or recreate OverheadOcclusionCamera
            Camera occCam = ctrl.occlusionDepthCamera;
            if (occCam == null)
            {
                Transform camT = ctrl.transform.Find("OverheadOcclusionCamera");
                if (camT != null) occCam = camT.GetComponent<Camera>();
                if (occCam == null) occCam = ctrl.GetComponentInChildren<Camera>(true);
            }
            if (occCam == null)
            {
                GameObject camGO = new GameObject("OverheadOcclusionCamera");
                camGO.transform.SetParent(ctrl.transform, false);
                camGO.transform.localPosition = new Vector3(0f, safeCamHeight, 0f);
                camGO.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                occCam = camGO.AddComponent<Camera>();
                Undo.RegisterCreatedObjectUndo(camGO, "Recreate OverheadOcclusionCamera");
            }
            else if (!occCam.gameObject.activeInHierarchy)
            {
                Transform cur = occCam.transform;
                while (cur != null)
                {
                    if (!cur.gameObject.activeSelf)
                    {
                        Undo.RecordObject(cur.gameObject, "Activate OverheadOcclusionCamera Hierarchy");
                        cur.gameObject.SetActive(true);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(cur.gameObject);
                    }
                    if (cur == ctrl.transform) break;
                    cur = cur.parent;
                }
            }

            // 2. Recover or recreate 2048x2048 Depth RT_VRCSnow_HeightDepth.renderTexture
            RenderTexture occRT = ctrl.occlusionDepthTexture;
            if (occRT == null && occCam.targetTexture != null && occCam.targetTexture.format == RenderTextureFormat.Depth)
            {
                occRT = occCam.targetTexture;
            }
            if (occRT == null || occRT.format != RenderTextureFormat.Depth)
            {
                RenderTexture assetRT = AssetDatabase.LoadAssetAtPath<RenderTexture>(HeightDepthRTPath);
                if (assetRT != null && assetRT.format == RenderTextureFormat.Depth)
                {
                    occRT = assetRT;
                }
                else
                {
                    EnsureAssetFolder(VRCSnowAssetBuilder.TexDir);
                    if (assetRT != null) AssetDatabase.DeleteAsset(HeightDepthRTPath);
                    occRT = new RenderTexture(2048, 2048, 24, RenderTextureFormat.Depth)
                    {
                        name = "RT_VRCSnow_HeightDepth",
                        useMipMap = false,
                        autoGenerateMips = false,
                        antiAliasing = 1,
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp
                    };
                    AssetDatabase.CreateAsset(occRT, HeightDepthRTPath);
                    AssetDatabase.SaveAssets();
                }
            }

            Undo.RecordObject(occCam, "Configure OverheadOcclusionCamera");
            occCam.targetTexture = occRT;
            occCam.orthographic = true;
            occCam.orthographicSize = safeOrtho;
            occCam.nearClipPlane = 0.5f;
            occCam.farClipPlane = safeFar;
            occCam.aspect = 1.0f;
            occCam.depth = -100f;
            occCam.clearFlags = CameraClearFlags.Depth;
            occCam.cullingMask = (occCam.cullingMask | (1 << 2)) & ~ExcludedOcclusionLayers;
            occCam.stereoTargetEye = StereoTargetEyeMask.None;
            occCam.allowHDR = false;
            occCam.allowMSAA = false;
            occCam.useOcclusionCulling = false;
            occCam.enabled = false;
            EditorUtility.SetDirty(occCam);
            PrefabUtility.RecordPrefabInstancePropertyModifications(occCam);
            if (occCam.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(occCam.gameObject.scene);

            if (ctrl.volumetricSnowFogRenderer != null && ctrl.volumetricSnowFogRenderer.lightProbeUsage != LightProbeUsage.Off)
            {
                Undo.RecordObject(ctrl.volumetricSnowFogRenderer, "Disable VolumetricSnowFog LightProbeUsage");
                ctrl.volumetricSnowFogRenderer.lightProbeUsage = LightProbeUsage.Off;
                EditorUtility.SetDirty(ctrl.volumetricSnowFogRenderer);
                PrefabUtility.RecordPrefabInstancePropertyModifications(ctrl.volumetricSnowFogRenderer);
            }

            VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "Repair VRCSnowWeatherController Occlusion Refs", c =>
            {
                c.occlusionDepthCamera = occCam;
                c.occlusionDepthTexture = occRT;
                c.useOverheadOcclusion = true;
                if (c.occlusionOrthoSize < 4f) c.occlusionOrthoSize = 48f;
                if (c.occlusionCameraHeight < 8f) c.occlusionCameraHeight = 64f;
                if (c.occlusionResolution < 64) c.occlusionResolution = 2048;
            });

            if (ctrl.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(ctrl.gameObject.scene);
            Undo.CollapseUndoOperations(undoGroup);
            VRCSnowSceneViewPreview.MarkDirty();
            SceneView.RepaintAll();
            Debug.Log($"[VRCSnow] Auto-repaired overhead roof occlusion on '{ctrl.gameObject.name}' (Camera='{occCam.name}', RT='{occRT.name}').");
            return true;
        }

        // =========================================================================
        // Core Engine: NoSnowBlocker Zones, Exact-Mesh Glass Roof Seal & Mask Zones
        // =========================================================================
        public static List<GameObject> FindSceneNoSnowBlockers()
        {
            List<GameObject> result = new List<GameObject>();
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
            {
                if (r == null || r.hideFlags != HideFlags.None) continue;
                Material m = r.sharedMaterial;
                if (m != null && m.shader != null && m.shader.name == NoSnowShaderName)
                {
                    result.Add(r.gameObject);
                }
            }
            return result;
        }

        public static GameObject CreateNoSnowZone(bool cylinder)
        {
            if (Application.isPlaying) return null;
            Material blockerMat = EnsureNoSnowBlockerMaterial();

            bool hasBounds = TryComputeSelectionBounds(out Bounds fitBounds);

            GameObject go = null;
            if (!cylinder)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.NoSnowBlockerPrefabPath);
                if (prefab != null)
                {
                    go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                }
            }

            if (go == null)
            {
                go = GameObject.CreatePrimitive(cylinder ? PrimitiveType.Cylinder : PrimitiveType.Cube);
                go.name = cylinder ? "VRCSnow_NoSnowCylinder" : "VRCSnow_NoSnowBlocker";
                Collider col = go.GetComponent<Collider>();
                if (col != null) UnityEngine.Object.DestroyImmediate(col);
                MeshRenderer mr = go.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    if (blockerMat != null) mr.sharedMaterial = blockerMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                }
                go.layer = 0; // Default layer: visible to OverheadOcclusionCamera
            }

            if (hasBounds)
            {
                // Place air-wall ceiling cleanly across the top of the selected room/floor/structure
                float topY = fitBounds.max.y + 0.18f;
                Vector3 sz = fitBounds.size + new Vector3(0.45f, 0f, 0.45f);
                if (cylinder)
                {
                    float diam = Mathf.Max(1.2f, Mathf.Max(sz.x, sz.z));
                    go.transform.position = new Vector3(fitBounds.center.x, topY, fitBounds.center.z);
                    go.transform.localScale = new Vector3(diam, 0.10f, diam);
                }
                else
                {
                    float h = Mathf.Max(0.18f, fitBounds.size.y > 1.2f ? 0.18f : 0.25f);
                    go.transform.position = new Vector3(fitBounds.center.x, topY, fitBounds.center.z);
                    go.transform.localScale = new Vector3(Mathf.Max(1.2f, sz.x), h, Mathf.Max(1.2f, sz.z));
                }
            }
            else
            {
                Vector3 pos = new Vector3(0f, 3.2f, 0f);
                SceneView sv = SceneView.lastActiveSceneView;
                if (sv != null && sv.camera != null)
                {
                    pos = sv.pivot + Vector3.up * 2.8f;
                }
                go.transform.position = pos;
                go.transform.localScale = cylinder ? new Vector3(6f, 0.12f, 6f) : new Vector3(6f, 0.18f, 6f);
            }

            go.layer = 0;
            Undo.RegisterCreatedObjectUndo(go, "Create VRCSnow No-Snow Zone");
            Selection.activeGameObject = go;
            VRCSnowSceneViewPreview.ShowBlockersInEditor = true;
            VRCSnowSceneViewPreview.MarkDirty();
            SceneView.RepaintAll();
            return go;
        }

        public static GameObject CreateAndBindMaskZone(VRCSnowWeatherController ctrl)
        {
            if (Application.isPlaying) return null;
            bool hasBounds = TryComputeSelectionBounds(out Bounds fitBounds);

            GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.MaskZonePrefabPath);
            GameObject go = (pf != null)
                ? (GameObject)PrefabUtility.InstantiatePrefab(pf)
                : new GameObject("VRCSnowMaskZone");

            VRCSnowMaskZone zone = VRCSnowAssetBuilder.AttachUdonComponent<VRCSnowMaskZone>(go);
            if (hasBounds)
            {
                go.transform.position = fitBounds.center;
                zone.boxSize = new Vector3(
                    Mathf.Clamp(fitBounds.size.x + 2.0f, 1.5f, 30f),
                    Mathf.Clamp(fitBounds.size.y + 1.5f, 1.5f, 15f),
                    Mathf.Clamp(fitBounds.size.z + 2.0f, 1.5f, 30f));
                UdonSharpEditorUtility.CopyProxyToUdon(zone);
            }
            else
            {
                SceneView sv = SceneView.lastActiveSceneView;
                go.transform.position = (sv != null) ? sv.pivot : Vector3.zero;
            }

            Undo.RegisterCreatedObjectUndo(go, "Create VRCSnowMaskZone");

            if (ctrl != null)
            {
                List<VRCSnowMaskZone> list = new List<VRCSnowMaskZone>();
                if (ctrl.maskZones != null)
                {
                    for (int i = 0; i < ctrl.maskZones.Length; i++)
                    {
                        if (ctrl.maskZones[i] != null) list.Add(ctrl.maskZones[i]);
                    }
                }
                if (list.Count < 4)
                {
                    list.Add(zone);
                    VRCSnowMaskZone[] arr = list.ToArray();
                    VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "Bind VRCSnowMaskZone", c => c.maskZones = arr);
                }
                else
                {
                    EditorUtility.DisplayDialog("槽位已满", "最多同时绑定 4 个 3D 融雪排除盒，新物体已创建但未自动加入槽位。", "知道了");
                }
            }

            Selection.activeGameObject = go;
            return go;
        }

        private static void UnbindMaskZoneSlot(VRCSnowWeatherController ctrl, int index)
        {
            if (Application.isPlaying) return;
            if (ctrl == null || ctrl.maskZones == null || index < 0 || index >= ctrl.maskZones.Length) return;
            List<VRCSnowMaskZone> next = new List<VRCSnowMaskZone>();
            for (int i = 0; i < ctrl.maskZones.Length; i++)
            {
                if (i != index && ctrl.maskZones[i] != null) next.Add(ctrl.maskZones[i]);
            }
            VRCSnowMaskZone[] arr = next.ToArray();
            VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "Unbind VRCSnowMaskZone", c => c.maskZones = arr);
        }

        private static bool TryComputeSelectionBounds(out Bounds fitBounds)
        {
            bool hasBounds = false;
            fitBounds = new Bounds();
            foreach (GameObject sel in Selection.gameObjects)
            {
                if (sel == null || !sel.scene.IsValid()) continue;
                if (sel.GetComponentInParent<VRCSnowWeatherController>() != null) continue;
                Renderer[] rs = sel.GetComponentsInChildren<Renderer>(false);
                for (int i = 0; i < rs.Length; i++)
                {
                    Renderer r = rs[i];
                    if (r == null || IsBlockerOrOverlay(r)) continue;
                    if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                    if (!hasBounds)
                    {
                        fitBounds = r.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        fitBounds.Encapsulate(r.bounds);
                    }
                }
            }
            return hasBounds;
        }

        private static bool IsBlockerOrOverlay(Renderer r)
        {
            if (r == null) return true;
            if (r.gameObject.name.EndsWith(OverlaySuffix, StringComparison.Ordinal)) return true;
            if (r.gameObject.name.EndsWith(RoofBlockerSuffix, StringComparison.Ordinal)) return true;
            Material[] mats = r.sharedMaterials;
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null || m.shader == null) continue;
                string sn = m.shader.name;
                if (sn == NoSnowShaderName || sn == OverlayShaderName ||
                    sn.Contains("RefractiveIcicle") || sn.Contains("FrostedWindow") ||
                    sn.Contains("GpuSnowVolume") || sn.Contains("ParallaxSnowShells") ||
                    sn.Contains("VolumetricSnowFog") || sn.Contains("DriftingSnow") ||
                    sn.Contains("HeroSnowflake") || sn.Contains("FootprintAccumulate"))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsLikelyWaterSurfaceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("water", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("pool", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("pond", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("river", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("ocean", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("puddle", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("lake", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("sea", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("水", StringComparison.Ordinal) >= 0
                || name.IndexOf("湖", StringComparison.Ordinal) >= 0
                || name.IndexOf("池", StringComparison.Ordinal) >= 0
                || name.IndexOf("海", StringComparison.Ordinal) >= 0
                || name.IndexOf("河", StringComparison.Ordinal) >= 0;
        }

        private static bool IsTrueTransparentMaterial(Material m, out bool isCutout)
        {
            isCutout = false;
            if (m == null || m.shader == null) return false;
            string rt = m.GetTag("RenderType", false, "");
            if (rt.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0
                || (m.renderQueue >= 2400 && m.renderQueue <= 2500))
            {
                isCutout = true;
                return false;
            }
            return m.renderQueue >= 2501 || rt.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static Vector3[] GetCachedSampledMeshNormals(Mesh mesh)
        {
            if (mesh == null || !mesh.isReadable) return null;
            int id = mesh.GetInstanceID();
            int vCount = mesh.vertexCount;
            int sCount = mesh.subMeshCount;
            Vector3 bSize = mesh.bounds.size;
            if (MeshSampledNormalsCache.TryGetValue(id, out CachedMeshNormalsEntry cached)
                && cached.vertexCount == vCount
                && cached.subMeshCount == sCount
                && (cached.boundsSize - bSize).sqrMagnitude < 1e-6f)
            {
                return cached.normals;
            }

            Vector3[] all = mesh.normals;
            Vector3[] sampled;
            if (all == null || all.Length == 0)
            {
                sampled = Array.Empty<Vector3>();
            }
            else
            {
                int step = Mathf.Max(1, all.Length / 64);
                int cap = (all.Length + step - 1) / step;
                sampled = new Vector3[cap];
                int idx = 0;
                for (int i = 0; i < all.Length && idx < cap; i += step)
                {
                    sampled[idx++] = all[i];
                }
            }
            if (MeshSampledNormalsCache.Count > 512) MeshSampledNormalsCache.Clear();
            MeshSampledNormalsCache[id] = new CachedMeshNormalsEntry
            {
                vertexCount = vCount,
                subMeshCount = sCount,
                boundsSize = bSize,
                normals = sampled
            };
            return sampled;
        }

        // Unambiguous horizontal/landscape/vegetation structures: NEVER skipped by geometry OBB or name checks!
        private static readonly HashSet<string> StrongNonWallTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "roof", "roofs", "rooftop", "floor", "floors", "ground", "road", "roads",
            "street", "path", "sidewalk", "pavement", "stair", "stairs", "step", "steps",
            "patio", "deck", "terrace", "ceiling", "ledge", "eave", "eaves", "gutter",
            "terrain", "yard", "plaza", "bridge", "bench", "table", "crate", "sill",
            "cap", "doormat", "chimney",
            "tree", "trees", "bush", "bushes", "foliage", "leaf", "leaves", "grass",
            "plant", "shrub", "pine", "spruce", "oak", "birch", "hedge"
        };

        private static readonly HashSet<string> VerticalWallIncludeTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "wall", "walls", "door", "doors", "doorway", "doorframe",
            "window", "windows", "windowframe", "shutter", "shutters",
            "pillar", "pillars", "column", "columns",
            "curtain", "curtains", "blind", "blinds",
            "facade", "siding", "cladding", "wainscot", "mullion"
        };

        private static void AnalyzeNameWallTokens(string name, out bool hasStrongNonWall, out bool hasWallToken)
        {
            hasStrongNonWall = false;
            hasWallToken = false;
            if (string.IsNullOrEmpty(name)) return;

            // Explicit multi-character Chinese non-wall terms (avoid single chars "地"/"顶"/"路" which miss 落地窗/顶楼外墙/路边围墙!)
            if (name.IndexOf("屋顶", StringComparison.Ordinal) >= 0
                || name.IndexOf("房顶", StringComparison.Ordinal) >= 0
                || name.IndexOf("顶面", StringComparison.Ordinal) >= 0
                || name.IndexOf("地面", StringComparison.Ordinal) >= 0
                || name.IndexOf("地板", StringComparison.Ordinal) >= 0
                || name.IndexOf("地砖", StringComparison.Ordinal) >= 0
                || name.IndexOf("路面", StringComparison.Ordinal) >= 0
                || name.IndexOf("道路", StringComparison.Ordinal) >= 0
                || name.IndexOf("台阶", StringComparison.Ordinal) >= 0
                || name.IndexOf("楼梯", StringComparison.Ordinal) >= 0
                || name.IndexOf("阳台", StringComparison.Ordinal) >= 0
                || name.IndexOf("露台", StringComparison.Ordinal) >= 0
                || name.IndexOf("屋檐", StringComparison.Ordinal) >= 0
                || name.IndexOf("广场", StringComparison.Ordinal) >= 0
                || name.IndexOf("窗台", StringComparison.Ordinal) >= 0
                || name.IndexOf("地垫", StringComparison.Ordinal) >= 0
                || name.IndexOf("树木", StringComparison.Ordinal) >= 0
                || name.IndexOf("灌木", StringComparison.Ordinal) >= 0
                || name.IndexOf("树叶", StringComparison.Ordinal) >= 0
                || name.IndexOf("草地", StringComparison.Ordinal) >= 0)
            {
                hasStrongNonWall = true;
                return;
            }

            // Tokenize ASCII words on non-letter separators AND CamelCase boundaries
            // so "Outdoor_Floor" never matches "door", "WallAndRoof" gets excluded by "roof",
            // and "StoneWall" / "Courtyard_Wall" / "Porch_Column" still match as walls!
            int len = name.Length;
            int tokStart = -1;
            for (int i = 0; i <= len; i++)
            {
                bool isAsciiLetter = i < len && ((name[i] >= 'a' && name[i] <= 'z') || (name[i] >= 'A' && name[i] <= 'Z'));
                bool camelSplit = false;
                if (isAsciiLetter && tokStart >= 0 && i > tokStart)
                {
                    char prev = name[i - 1];
                    char cur = name[i];
                    if (prev >= 'a' && prev <= 'z' && cur >= 'A' && cur <= 'Z')
                    {
                        camelSplit = true;
                    }
                }

                if (tokStart >= 0 && (!isAsciiLetter || camelSplit))
                {
                    string tok = name.Substring(tokStart, i - tokStart);
                    if (StrongNonWallTokens.Contains(tok))
                    {
                        hasStrongNonWall = true;
                        return;
                    }
                    if (VerticalWallIncludeTokens.Contains(tok)) hasWallToken = true;
                    tokStart = isAsciiLetter ? i : -1;
                }
                else if (tokStart < 0 && isAsciiLetter)
                {
                    tokStart = i;
                }
            }

            if (!hasWallToken)
            {
                hasWallToken = name.IndexOf("墙", StringComparison.Ordinal) >= 0
                    || name.IndexOf("立柱", StringComparison.Ordinal) >= 0
                    || name.IndexOf("柱子", StringComparison.Ordinal) >= 0
                    || name.IndexOf("石柱", StringComparison.Ordinal) >= 0
                    || name.IndexOf("窗户", StringComparison.Ordinal) >= 0
                    || name.IndexOf("窗框", StringComparison.Ordinal) >= 0
                    || name.IndexOf("窗帘", StringComparison.Ordinal) >= 0
                    || name.IndexOf("落地窗", StringComparison.Ordinal) >= 0
                    || name.IndexOf("门框", StringComparison.Ordinal) >= 0
                    || name.IndexOf("门板", StringComparison.Ordinal) >= 0
                    || name.IndexOf("木门", StringComparison.Ordinal) >= 0
                    || name.IndexOf("大门", StringComparison.Ordinal) >= 0
                    || name.IndexOf("百叶窗", StringComparison.Ordinal) >= 0;
            }
        }

        private static Vector3[] ExtractSubMeshTrianglesForConversion(
            Mesh mesh,
            int subMeshIndex,
            Dictionary<long, Vector3[]> localCache)
        {
            if (mesh == null || !mesh.isReadable || subMeshIndex < 0 || subMeshIndex >= mesh.subMeshCount) return null;
            long key = ((long)mesh.GetInstanceID() << 16) ^ (uint)subMeshIndex;
            if (localCache != null && localCache.TryGetValue(key, out Vector3[] cached)) return cached;

            if (mesh.GetTopology(subMeshIndex) != MeshTopology.Triangles)
            {
                if (localCache != null) localCache[key] = Array.Empty<Vector3>();
                return Array.Empty<Vector3>();
            }

            Vector3[] verts = mesh.vertices;
            int[] tris = mesh.GetTriangles(subMeshIndex);
            if (verts == null || verts.Length < 3 || tris == null || tris.Length < 3)
            {
                if (localCache != null) localCache[key] = Array.Empty<Vector3>();
                return Array.Empty<Vector3>();
            }

            // Full scan up to 4096 triangles (never misses 2 large roof tris after 510 bevel tris!);
            // stride up to 2048 triangles for ultra-dense meshes.
            int triCount = tris.Length / 3;
            int step = triCount <= 4096 ? 1 : Mathf.Max(1, triCount / 2048);
            int sampleCount = (triCount + step - 1) / step;
            Vector3[] sampled = new Vector3[sampleCount * 3];
            int outIdx = 0;
            for (int t = 0; t < triCount && outIdx + 2 < sampled.Length; t += step)
            {
                int i0 = tris[t * 3];
                int i1 = tris[t * 3 + 1];
                int i2 = tris[t * 3 + 2];
                if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= verts.Length || i1 >= verts.Length || i2 >= verts.Length) continue;
                sampled[outIdx++] = verts[i0];
                sampled[outIdx++] = verts[i1];
                sampled[outIdx++] = verts[i2];
            }
            if (outIdx < sampled.Length) Array.Resize(ref sampled, outIdx);

            if (localCache != null) localCache[key] = sampled;
            return sampled;
        }

        private static bool IsLikelyVerticalWallMeshFallback(MeshRenderer mr, Mesh mesh, bool hasWallName)
        {
            Transform tr = mr.transform;
            Vector3 localSize = mesh.bounds.size;
            Vector3 ex = tr.TransformVector(new Vector3(localSize.x, 0f, 0f));
            Vector3 ey = tr.TransformVector(new Vector3(0f, localSize.y, 0f));
            Vector3 ez = tr.TransformVector(new Vector3(0f, 0f, localSize.z));
            Vector3 aXY = Vector3.Cross(ex, ey);
            Vector3 aYZ = Vector3.Cross(ey, ez);
            Vector3 aZX = Vector3.Cross(ez, ex);
            float obbTopArea = Mathf.Abs(aXY.y) + Mathf.Abs(aYZ.y) + Mathf.Abs(aZX.y);
            float obbTotalArea = 2f * (aXY.magnitude + aYZ.magnitude + aZX.magnitude);
            if (obbTotalArea > 1e-5f)
            {
                float obbRatio = obbTopArea / obbTotalArea;
                if (obbRatio < 0.12f) return true;
                // Flat horizontal slabs (e.g. Window_Sill, Door_Mat, Wall_Cap) must NOT fall through to name skip!
                if (obbRatio > 0.36f || mr.bounds.size.y < 0.40f) return false;
            }
            return hasWallName;
        }

        /// <summary>
        /// Per-submesh vertical wall fool-proofing detector during whole-building Convert PBR:
        /// 1) Honors explicit non-wall names (roof/floor/stairs/trees) before any geometry heuristic.
        /// 2) Readable meshes: per-submesh world-space triangle-area upward ratio (full scan <= 4096 tris, mirrored scale safe).
        /// 3) Non-readable FBX meshes: rotation-invariant OBB upward ratio + flat-slab guard + token-safe name fallback.
        /// </summary>
        private static bool IsLikelyVerticalWallSubMesh(
            MeshRenderer mr,
            Mesh mesh,
            int subMeshIndex,
            bool hasStrongNonWallName,
            bool hasWallName,
            Dictionary<long, Vector3[]> localTriCache)
        {
            if (mr == null || mesh == null || hasStrongNonWallName) return false;
            Transform tr = mr.transform;

            if (mesh.isReadable && subMeshIndex >= 0 && subMeshIndex < mesh.subMeshCount)
            {
                Vector3[] triVerts = ExtractSubMeshTrianglesForConversion(mesh, subMeshIndex, localTriCache);
                if (triVerts != null && triVerts.Length >= 3)
                {
                    bool isMirrored = tr.localToWorldMatrix.determinant < 0f;
                    float upwardArea = 0f;
                    float totalArea = 0f;
                    for (int i = 0; i + 2 < triVerts.Length; i += 3)
                    {
                        Vector3 p0 = tr.TransformPoint(triVerts[i]);
                        Vector3 p1 = tr.TransformPoint(triVerts[i + 1]);
                        Vector3 p2 = tr.TransformPoint(triVerts[i + 2]);
                        Vector3 cross = Vector3.Cross(p1 - p0, p2 - p0);
                        if (isMirrored) cross = -cross;
                        float dblArea = cross.magnitude;
                        if (dblArea <= 1e-6f) continue;
                        totalArea += dblArea;
                        if ((cross.y / dblArea) >= 0.35f)
                        {
                            upwardArea += dblArea;
                        }
                    }
                    if (totalArea > 1e-5f)
                    {
                        float upRatio = upwardArea / totalArea;
                        if (upRatio < 0.12f) return true;
                        // Keep readable deep window frames / slatted shutters consistent with non-readable FBX name fallback
                        if (hasWallName && upRatio < 0.36f && mr.bounds.size.y >= 0.40f) return true;
                        return false;
                    }
                }
            }

            return IsLikelyVerticalWallMeshFallback(mr, mesh, hasWallName);
        }

        private static bool HasHorizontalOrSlopedRoofGeometry(MeshRenderer mr, Mesh mesh)
        {
            Bounds b = mr.bounds;
            if (b.size.x < 0.45f || b.size.z < 0.45f || (b.size.x * b.size.z) < 0.55f)
            {
                return false;
            }
            // Reject tall thin vertical glass walls / display cases whose top/bottom faces skew vertex-normal ratio
            if (b.size.y > Mathf.Max(b.size.x, b.size.z) * 1.45f)
            {
                return false;
            }
            float minFootprint = Mathf.Min(b.size.x, b.size.z);
            if (minFootprint < 0.55f && b.size.y > minFootprint * 2.2f)
            {
                return false;
            }

            Vector3[] norms = GetCachedSampledMeshNormals(mesh);
            if (norms != null && norms.Length > 0)
            {
                Matrix4x4 nMat = mr.transform.localToWorldMatrix.inverse.transpose;
                int slopedHits = 0;
                int checkedCount = 0;
                for (int i = 0; i < norms.Length; i++)
                {
                    Vector3 wn = nMat.MultiplyVector(norms[i]);
                    float len = wn.magnitude;
                    if (len > 1e-4f && Mathf.Abs(wn.y / len) >= 0.30f)
                    {
                        slopedHits++;
                    }
                    checkedCount++;
                }
                if (checkedCount > 0)
                {
                    return (slopedHits * 100 / checkedCount) >= 15;
                }
            }
            return b.size.y <= Mathf.Max(b.size.x, b.size.z) * 1.15f;
        }

        private static bool IsPointCoveredByAnyBlocker(float x, float z, float minY, List<Bounds> blockers)
        {
            for (int i = 0; i < blockers.Count; i++)
            {
                Bounds bb = blockers[i];
                if (x >= bb.min.x - 0.15f && x <= bb.max.x + 0.15f &&
                    z >= bb.min.z - 0.15f && z <= bb.max.z + 0.15f &&
                    bb.max.y >= minY)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Scans the open scene for horizontal or sloped transparent glass roofs/skylights (true Transparent, excluding AlphaTest/Cutout)
        /// that are NOT yet covered by an active VRCSnow NoSnowBlocker on a visible occlusion layer.
        /// </summary>
        public static List<MeshRenderer> FindUnsealedTransparentRoofs()
        {
            List<MeshRenderer> result = new List<MeshRenderer>();

            VRCSnowWeatherController ctrl = VRCSnowSceneViewPreview.GetCachedController();
            int occMask = (ctrl != null && ctrl.occlusionDepthCamera != null)
                ? ctrl.occlusionDepthCamera.cullingMask
                : ~ExcludedOcclusionLayers;

            List<Bounds> existingBlockerBounds = new List<Bounds>();
            List<Bounds> existingSolidRoofBounds = new List<Bounds>();
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(false))
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r.hideFlags != HideFlags.None) continue;
                if ((occMask & (1 << r.gameObject.layer)) == 0) continue;
                Material m = r.sharedMaterial;
                if (m != null && m.shader != null && m.shader.name == NoSnowShaderName)
                {
                    existingBlockerBounds.Add(r.bounds);
                    continue;
                }
                if (r is MeshRenderer solidMr && !IsBlockerOrOverlay(solidMr) && solidMr.GetComponentInParent<VRCSnowWeatherController>() == null)
                {
                    Material[] smats = solidMr.sharedMaterials;
                    if (smats != null)
                    {
                        for (int si = 0; si < smats.Length; si++)
                        {
                            Material sm = smats[si];
                            if (sm != null && sm.shader != null && IsSolidOcclusionRenderType(sm.GetTag("RenderType", false, "")))
                            {
                                existingSolidRoofBounds.Add(solidMr.bounds);
                                break;
                            }
                        }
                    }
                }
            }

            foreach (MeshRenderer mr in UnityEngine.Object.FindObjectsOfType<MeshRenderer>(false))
            {
                if (mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy || !mr.gameObject.scene.IsValid() || mr.hideFlags != HideFlags.None) continue;
                if (IsBlockerOrOverlay(mr)) continue;
                if (mr.GetComponentInParent<VRCSnowWeatherController>() != null) continue;
                if (mr.GetComponentInParent<VRCSnowRoofSnowShed>() != null) continue;
                if (IsLikelyWaterSurfaceName(mr.gameObject.name)) continue;

                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;

                Material[] mats = mr.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool hasTransparentMat = false;
                bool skipMat = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || m.shader == null) continue;
                    string sn = m.shader.name;
                    if (sn.StartsWith("VRCSnow/", StringComparison.Ordinal) && sn != "VRCSnow/Props/FrostedWindow")
                    {
                        skipMat = true;
                        break;
                    }
                    if (IsLikelyWaterSurfaceName(m.name) || IsLikelyWaterSurfaceName(sn)) { skipMat = true; break; }
                    if (IsTrueTransparentMaterial(m, out _))
                    {
                        hasTransparentMat = true;
                    }
                }
                if (!hasTransparentMat || skipMat) continue;

                if (!HasHorizontalOrSlopedRoofGeometry(mr, mf.sharedMesh)) continue;
                if (FindDirectRoofBlockerChild(mr.transform, requireActive: true) != null) continue;

                // Require all 5 footprint samples (center + 4 inner corners) to be covered either by a NoSnowBlocker
                // OR by a solid opaque roof strictly above this transparent mesh (prevents false alarms on indoor glass tables/ceilings)
                Bounds gb = mr.bounds;
                float minY = gb.min.y - 0.35f;
                float aboveSolidMinY = gb.max.y + 0.10f;
                float ex = gb.extents.x * 0.7f;
                float ez = gb.extents.z * 0.7f;
                bool coveredByZone = existingBlockerBounds.Count > 0
                    && IsPointCoveredByAnyBlocker(gb.center.x, gb.center.z, minY, existingBlockerBounds)
                    && IsPointCoveredByAnyBlocker(gb.center.x - ex, gb.center.z - ez, minY, existingBlockerBounds)
                    && IsPointCoveredByAnyBlocker(gb.center.x + ex, gb.center.z - ez, minY, existingBlockerBounds)
                    && IsPointCoveredByAnyBlocker(gb.center.x - ex, gb.center.z + ez, minY, existingBlockerBounds)
                    && IsPointCoveredByAnyBlocker(gb.center.x + ex, gb.center.z + ez, minY, existingBlockerBounds);
                if (coveredByZone) continue;

                bool coveredBySolidRoof = existingSolidRoofBounds.Count > 0
                    && IsPointCoveredByAnyBlocker(gb.center.x, gb.center.z, aboveSolidMinY, existingSolidRoofBounds)
                    && IsPointCoveredByAnyBlocker(gb.center.x - ex, gb.center.z - ez, aboveSolidMinY, existingSolidRoofBounds)
                    && IsPointCoveredByAnyBlocker(gb.center.x + ex, gb.center.z - ez, aboveSolidMinY, existingSolidRoofBounds)
                    && IsPointCoveredByAnyBlocker(gb.center.x - ex, gb.center.z + ez, aboveSolidMinY, existingSolidRoofBounds)
                    && IsPointCoveredByAnyBlocker(gb.center.x + ex, gb.center.z + ez, aboveSolidMinY, existingSolidRoofBounds);
                if (coveredBySolidRoof) continue;

                result.Add(mr);
            }

            return result;
        }

        public static int ApplyGlassRoofBlockerToTargets(List<MeshRenderer> targets)
        {
            if (Application.isPlaying) return 0;
            Material blockerMat = EnsureNoSnowBlockerMaterial();
            if (blockerMat == null || targets == null || targets.Count == 0) return 0;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Seal Glass Roof with VRCSnow NoSnowBlocker");

            int count = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                MeshRenderer srcMr = targets[i];
                if (srcMr == null) continue;
                MeshFilter srcMf = srcMr.GetComponent<MeshFilter>();
                if (srcMf == null || srcMf.sharedMesh == null) continue;

                string childName = srcMr.gameObject.name + RoofBlockerSuffix;
                Transform existingTr = FindDirectRoofBlockerChild(srcMr.transform, requireActive: false);
                GameObject blGO;
                if (existingTr != null)
                {
                    blGO = existingTr.gameObject;
                    Undo.RecordObject(blGO, "Update VRCSnow Glass Roof Blocker");
                    Undo.RecordObject(blGO.transform, "Reset VRCSnow Glass Roof Blocker Transform");
                    if (!blGO.activeSelf) blGO.SetActive(true);
                    blGO.transform.localPosition = Vector3.zero;
                    blGO.transform.localRotation = Quaternion.identity;
                    blGO.transform.localScale = Vector3.one;
                }
                else
                {
                    blGO = new GameObject(childName);
                    blGO.transform.SetParent(srcMr.transform, false);
                    blGO.transform.localPosition = Vector3.zero;
                    blGO.transform.localRotation = Quaternion.identity;
                    blGO.transform.localScale = Vector3.one;
                    Undo.RegisterCreatedObjectUndo(blGO, "Create VRCSnow Glass Roof Blocker");
                }

                // Layer 0 (Default): captured by OverheadOcclusionCamera even if parent glass is on Layer 1!
                blGO.layer = 0;
                GameObjectUtility.SetStaticEditorFlags(blGO, 0);

                MeshFilter blMf = blGO.GetComponent<MeshFilter>();
                if (blMf == null) blMf = Undo.AddComponent<MeshFilter>(blGO);
                Undo.RecordObject(blMf, "Bind Glass Roof Blocker Mesh");
                blMf.sharedMesh = srcMf.sharedMesh;

                MeshRenderer blMr = blGO.GetComponent<MeshRenderer>();
                if (blMr == null) blMr = Undo.AddComponent<MeshRenderer>(blGO);
                Undo.RecordObject(blMr, "Configure Glass Roof Blocker Renderer");

                int subCount = Mathf.Max(1, srcMf.sharedMesh.subMeshCount);
                Material[] slots = new Material[subCount];
                for (int s = 0; s < subCount; s++) slots[s] = blockerMat;
                blMr.sharedMaterials = slots;
                blMr.enabled = true;
                blMr.shadowCastingMode = ShadowCastingMode.Off;
                blMr.receiveShadows = false;
                blMr.lightProbeUsage = LightProbeUsage.Off;
                blMr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                blMr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

                EditorUtility.SetDirty(blGO);
                PrefabUtility.RecordPrefabInstancePropertyModifications(blGO);
                PrefabUtility.RecordPrefabInstancePropertyModifications(blMr);
                if (blGO.scene.IsValid()) EditorSceneManager.MarkSceneDirty(blGO.scene);
                count++;
            }

            Undo.CollapseUndoOperations(undoGroup);
            VRCSnowSceneViewPreview.MarkDirty();
            SceneView.RepaintAll();
            return count;
        }

        // =========================================================================
        // Per-Object Snow Rule Engine (Block Snow / Allow Follow Roof / Force Ignore Roof)
        // =========================================================================
        public enum SnowObjectRule
        {
            BlockSnow = 0,
            AllowFollowRoof = 1,
            ForceIgnoreRoof = 2
        }

        public static int SetObjectsSnowRule(List<MeshRenderer> targets, SnowObjectRule rule, Material fallbackOverlayMat)
        {
            if (Application.isPlaying || targets == null || targets.Count == 0) return 0;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Set VRCSnow Object Snow Rule");

            HashSet<MeshRenderer> selectedSet = new HashSet<MeshRenderer>(targets);
            // Detect materials shared with non-selected scene renderers so per-object rule edits never surprise other objects!
            HashSet<Material> sharedOutsideSelection = new HashSet<Material>();
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
            {
                if (r == null || !r.gameObject.scene.IsValid()) continue;
                if (r is MeshRenderer mr && selectedSet.Contains(mr)) continue;
                Material[] sm = r.sharedMaterials;
                if (sm == null) continue;
                for (int i = 0; i < sm.Length; i++)
                {
                    if (sm[i] != null) sharedOutsideSelection.Add(sm[i]);
                }
            }

            Dictionary<Material, Material> isolatedCloneMap = new Dictionary<Material, Material>();
            int affected = 0;
            bool anyBackupWritten = false;

            for (int i = 0; i < targets.Count; i++)
            {
                MeshRenderer mr = targets[i];
                if (mr == null) continue;

                Transform ovChild = FindDirectOverlayChild(mr.transform);
                bool handledThis = false;

                if (rule == SnowObjectRule.BlockSnow)
                {
                    // 1. Remove/disable any overlay child
                    if (ovChild != null)
                    {
                        RemoveSingleGeneratedChild(ovChild.gameObject);
                        handledThis = true;
                    }
                    // 2. If mesh itself uses a VRCSnow surface/foliage shader, zero its coverage (isolated clone if shared!)
                    Material[] mats = mr.sharedMaterials;
                    bool dirtyMatArr = false;
                    for (int s = 0; s < mats.Length; s++)
                    {
                        Material m = mats[s];
                        if (!IsAdjustableSnowSurfaceMaterial(m)) continue;
                        Material dst = EnsureIsolatedEditableMaterial(m, "_NoSnow", sharedOutsideSelection, isolatedCloneMap);
                        Undo.RecordObject(dst, "Disable Snow On Object Material");
                        if (dst.HasProperty("_SnowCoverage")) dst.SetFloat("_SnowCoverage", 0.0f);
                        if (dst.HasProperty("_FallbackSnow")) dst.SetFloat("_FallbackSnow", 0.0f);
                        EditorUtility.SetDirty(dst);
                        if (mats[s] != dst) { mats[s] = dst; dirtyMatArr = true; }
                        handledThis = true;
                    }
                    if (dirtyMatArr)
                    {
                        VRCSnowMaterialBackupStore.RecordRendererBeforeSnow(mr, isFromSnowRuleEdit: true);
                        anyBackupWritten = true;
                        Undo.RecordObject(mr, "Assign No-Snow Material");
                        mr.sharedMaterials = mats;
                        EditorUtility.SetDirty(mr);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(mr);
                        if (mr.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(mr.gameObject.scene);
                    }
                }
                else
                {
                    bool ignoreRoof = (rule == SnowObjectRule.ForceIgnoreRoof);
                    bool hasNativeSnowMat = false;
                    Material[] mats = mr.sharedMaterials;
                    bool dirtyMatArr = false;
                    for (int s = 0; s < mats.Length; s++)
                    {
                        Material m = mats[s];
                        if (!IsAdjustableSnowSurfaceMaterial(m)) continue;
                        hasNativeSnowMat = true;
                        string tag = ignoreRoof ? "_ForceSnow" : "_SnowOn";
                        Material dst = EnsureIsolatedEditableMaterial(m, tag, sharedOutsideSelection, isolatedCloneMap);
                        Undo.RecordObject(dst, "Configure Snow On Object Material");
                        if (dst.HasProperty("_SnowCoverage") && dst.GetFloat("_SnowCoverage") < 0.05f)
                        {
                            dst.SetFloat("_SnowCoverage", 1.05f);
                        }
                        if (dst.HasProperty("_UseRoofOcclusion"))
                        {
                            dst.SetFloat("_UseRoofOcclusion", ignoreRoof ? 0.0f : 1.0f);
                        }
                        if (dst.HasProperty("_FallbackSnow") && dst.GetFloat("_FallbackSnow") < 0.05f)
                        {
                            dst.SetFloat("_FallbackSnow", 0.82f);
                        }
                        EditorUtility.SetDirty(dst);
                        if (mats[s] != dst) { mats[s] = dst; dirtyMatArr = true; }
                        handledThis = true;
                    }
                    if (dirtyMatArr)
                    {
                        VRCSnowMaterialBackupStore.RecordRendererBeforeSnow(mr, isFromSnowRuleEdit: true);
                        anyBackupWritten = true;
                        Undo.RecordObject(mr, "Assign Snow Rule Material");
                        mr.sharedMaterials = mats;
                        EditorUtility.SetDirty(mr);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(mr);
                        if (mr.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(mr.gameObject.scene);
                    }

                    // If object uses third-party shader (e.g. lilToon/Standard), use/update non-destructive SnowAccumOverlay!
                    if (!hasNativeSnowMat)
                    {
                        Material baseOv = (ovChild != null && ovChild.GetComponent<Renderer>() != null && ovChild.GetComponent<Renderer>().sharedMaterial != null)
                            ? ovChild.GetComponent<Renderer>().sharedMaterial
                            : EnsureDefaultOverlayMaterial(fallbackOverlayMat);
                        if (baseOv != null)
                        {
                            Material targetOvMat = baseOv;
                            if (ignoreRoof)
                            {
                                targetOvMat = EnsureIsolatedEditableMaterial(baseOv, "_ForceSnow", sharedOutsideSelection, isolatedCloneMap);
                                Undo.RecordObject(targetOvMat, "Force Snow Ignore Roof On Overlay");
                                if (targetOvMat.HasProperty("_UseRoofOcclusion")) targetOvMat.SetFloat("_UseRoofOcclusion", 0.0f);
                                if (targetOvMat.HasProperty("_SnowCoverage") && targetOvMat.GetFloat("_SnowCoverage") < 0.05f) targetOvMat.SetFloat("_SnowCoverage", 1.05f);
                                EditorUtility.SetDirty(targetOvMat);
                            }
                            else if (baseOv.HasProperty("_UseRoofOcclusion") && baseOv.GetFloat("_UseRoofOcclusion") < 0.5f)
                            {
                                targetOvMat = EnsureIsolatedEditableMaterial(baseOv, "_FollowRoof", sharedOutsideSelection, isolatedCloneMap);
                                Undo.RecordObject(targetOvMat, "Enable Roof Occlusion On Overlay");
                                targetOvMat.SetFloat("_UseRoofOcclusion", 1.0f);
                                EditorUtility.SetDirty(targetOvMat);
                            }
                            if (ApplyOverlayToSingleTarget(mr, targetOvMat))
                            {
                                handledThis = true;
                            }
                        }
                    }
                }

                if (handledThis) affected++;
            }

            if (anyBackupWritten) VRCSnowMaterialBackupStore.SaveToDisk();
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(undoGroup);
            VRCSnowSceneViewPreview.MarkDirty();
            SceneView.RepaintAll();
            return affected;
        }

        private static bool IsAdjustableSnowSurfaceMaterial(Material m)
        {
            if (m == null || m.shader == null) return false;
            string sn = m.shader.name;
            return sn == SnowSurfaceShaderName
                || sn == SnowTessShaderName
                || sn == SnowFoliageShaderName
                || sn == OverlayShaderName;
        }

        private static Material EnsureIsolatedEditableMaterial(
            Material src,
            string suffixTag,
            HashSet<Material> sharedOutsideSelection,
            Dictionary<Material, Material> cache)
        {
            bool needsClone = IsReadOnlyMaterialAsset(src) || sharedOutsideSelection.Contains(src);
            if (!needsClone) return src;
            if (cache.TryGetValue(src, out Material existing)) return existing;

            EnsureAssetFolder(ConvertedMatDir);
            Material copy = new Material(src);
            string safe = SanitizeFileName(src.name);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{ConvertedMatDir}/{safe}{suffixTag}.mat");
            AssetDatabase.CreateAsset(copy, path);
            cache[src] = copy;
            return copy;
        }

        // =========================================================================
        // Collection & Overlay / Conversion Engine
        // =========================================================================
        private static List<MeshRenderer> CollectSelectedTargetMeshRenderers(
            bool includeChildren, out int existingOverlays, out int skinnedCount, out bool hasCustomToon)
        {
            List<MeshRenderer> list = new List<MeshRenderer>();
            HashSet<MeshRenderer> seen = new HashSet<MeshRenderer>();
            HashSet<SkinnedMeshRenderer> seenSkinned = new HashSet<SkinnedMeshRenderer>();
            existingOverlays = 0;
            skinnedCount = 0;
            hasCustomToon = false;

            foreach (GameObject sel in Selection.gameObjects)
            {
                if (sel == null || !sel.scene.IsValid()) continue;
                if (sel.GetComponentInParent<VRCSnowWeatherController>() != null) continue;
                if (sel.GetComponentInParent<VRCSnowMaskZone>() != null) continue;
                if (sel.GetComponentInParent<VRCSnowRoofSnowShed>() != null) continue;

                MeshRenderer[] mrs = includeChildren
                    ? sel.GetComponentsInChildren<MeshRenderer>(true)
                    : sel.GetComponents<MeshRenderer>();

                for (int i = 0; i < mrs.Length; i++)
                {
                    MeshRenderer mr = mrs[i];
                    if (mr == null || seen.Contains(mr)) continue;
                    if (IsBlockerOrOverlay(mr)) continue;
                    MeshFilter mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;

                    seen.Add(mr);
                    list.Add(mr);

                    if (FindDirectOverlayChild(mr.transform) != null)
                    {
                        existingOverlays++;
                    }

                    Material[] mats = mr.sharedMaterials;
                    if (mats != null)
                    {
                        for (int k = 0; k < mats.Length; k++)
                        {
                            if (mats[k] != null && mats[k].shader != null && IsCustomToonShaderName(mats[k].shader.name))
                            {
                                hasCustomToon = true;
                            }
                        }
                    }
                }

                SkinnedMeshRenderer[] smrs = includeChildren
                    ? sel.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    : sel.GetComponents<SkinnedMeshRenderer>();
                for (int i = 0; i < smrs.Length; i++)
                {
                    if (smrs[i] != null && seenSkinned.Add(smrs[i]) && !IsBlockerOrOverlay(smrs[i]))
                    {
                        skinnedCount++;
                    }
                }
            }
            return list;
        }

        private static List<Renderer> CollectSelectedRevertableRenderers(bool includeChildren)
        {
            List<Renderer> list = new List<Renderer>();
            HashSet<Renderer> seen = new HashSet<Renderer>();
            foreach (GameObject sel in Selection.gameObjects)
            {
                if (sel == null || !sel.scene.IsValid()) continue;
                if (sel.GetComponentInParent<VRCSnowWeatherController>() != null) continue;
                if (sel.GetComponentInParent<VRCSnowMaskZone>() != null) continue;
                if (sel.GetComponentInParent<VRCSnowRoofSnowShed>() != null) continue;

                Renderer[] rs = includeChildren
                    ? sel.GetComponentsInChildren<Renderer>(true)
                    : sel.GetComponents<Renderer>();
                for (int i = 0; i < rs.Length; i++)
                {
                    Renderer r = rs[i];
                    if (r == null || seen.Contains(r)) continue;
                    if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                    if (IsBlockerOrOverlay(r)) continue;
                    seen.Add(r);
                    list.Add(r);
                }
            }
            return list;
        }

        private static List<Terrain> CollectSelectedTerrains(bool includeChildren)
        {
            List<Terrain> list = new List<Terrain>();
            HashSet<Terrain> seen = new HashSet<Terrain>();
            foreach (GameObject sel in Selection.gameObjects)
            {
                if (sel == null || !sel.scene.IsValid()) continue;
                Terrain[] ts = includeChildren ? sel.GetComponentsInChildren<Terrain>(true) : sel.GetComponents<Terrain>();
                for (int i = 0; i < ts.Length; i++)
                {
                    if (ts[i] != null && seen.Add(ts[i])) list.Add(ts[i]);
                }
            }
            return list;
        }

        private static List<Terrain> FindNonSnowSceneTerrains()
        {
            List<Terrain> list = new List<Terrain>();
            foreach (Terrain t in UnityEngine.Object.FindObjectsOfType<Terrain>(true))
            {
                if (t == null || !t.gameObject.scene.IsValid()) continue;
                bool isSnow = t.materialTemplate != null && t.materialTemplate.shader != null
                    && t.materialTemplate.shader.name == SnowTerrainShaderName;
                if (!isSnow) list.Add(t);
            }
            return list;
        }

        private static int RestoreDefaultTerrainMaterial(List<Terrain> terrains)
        {
            if (Application.isPlaying || terrains == null || terrains.Count == 0) return 0;
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Restore Default Terrain Material");

            int count = 0;
            for (int i = 0; i < terrains.Count; i++)
            {
                Terrain t = terrains[i];
                if (t == null || t.materialTemplate == null) continue;
                Undo.RecordObject(t, "Restore Default Terrain Material");
                t.materialTemplate = null;
                EditorUtility.SetDirty(t);
                EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
                count++;
            }
            Undo.CollapseUndoOperations(undoGroup);
            VRCSnowSceneViewPreview.MarkDirty();
            SceneView.RepaintAll();
            return count;
        }

        public static int ApplySnowToTerrains(List<Terrain> terrains)
        {
            if (Application.isPlaying || terrains == null || terrains.Count == 0) return 0;
            Material terrMat = AssetDatabase.LoadAssetAtPath<Material>(DefaultTerrainMatPath);
            if (terrMat == null)
            {
                Shader sh = Shader.Find(SnowTerrainShaderName);
                if (sh == null) return 0;
                EnsureAssetFolder(VRCSnowAssetBuilder.MatDir);
                terrMat = new Material(sh);
                BindDefaultSnowTextures(terrMat, true);
                AssetDatabase.CreateAsset(terrMat, DefaultTerrainMatPath);
                AssetDatabase.SaveAssets();
            }
            else if (HasMissingSnowTextures(terrMat))
            {
                BindDefaultSnowTextures(terrMat, false);
                EditorUtility.SetDirty(terrMat);
            }

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply VRCSnow Terrain Material");

            int count = 0;
            for (int i = 0; i < terrains.Count; i++)
            {
                Terrain t = terrains[i];
                if (t == null) continue;
                Undo.RecordObject(t, "Assign VRCSnow Terrain Material");
                t.materialTemplate = terrMat;
                t.drawInstanced = false;
                EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
                count++;
            }

            Undo.CollapseUndoOperations(undoGroup);
            VRCSnowSceneViewPreview.MarkDirty();
            SceneView.RepaintAll();
            return count;
        }

        private static List<GameObject> CollectSelectedOverlays(bool includeChildren)
        {
            List<GameObject> result = new List<GameObject>();
            HashSet<GameObject> seen = new HashSet<GameObject>();
            foreach (GameObject sel in Selection.gameObjects)
            {
                if (sel == null || !sel.scene.IsValid()) continue;
                Transform[] trs = includeChildren
                    ? sel.GetComponentsInChildren<Transform>(true)
                    : new[] { sel.transform };
                for (int i = 0; i < trs.Length; i++)
                {
                    GameObject go = trs[i].gameObject;
                    if (go == null || seen.Contains(go)) continue;
                    bool isOv = go.name.EndsWith(OverlaySuffix, StringComparison.Ordinal);
                    if (!isOv)
                    {
                        Renderer r = go.GetComponent<Renderer>();
                        if (r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null
                            && r.sharedMaterial.shader.name == OverlayShaderName)
                        {
                            isOv = true;
                        }
                    }
                    if (isOv)
                    {
                        seen.Add(go);
                        result.Add(go);
                    }
                }
            }
            return result;
        }

        private static List<GameObject> CollectSelectedRoofBlockers(bool includeChildren)
        {
            List<GameObject> result = new List<GameObject>();
            HashSet<GameObject> seen = new HashSet<GameObject>();
            foreach (GameObject sel in Selection.gameObjects)
            {
                if (sel == null || !sel.scene.IsValid()) continue;
                Transform[] trs = includeChildren
                    ? sel.GetComponentsInChildren<Transform>(true)
                    : new[] { sel.transform };
                for (int i = 0; i < trs.Length; i++)
                {
                    GameObject go = trs[i].gameObject;
                    if (go == null || seen.Contains(go)) continue;
                    if (go.name.EndsWith(RoofBlockerSuffix, StringComparison.Ordinal))
                    {
                        seen.Add(go);
                        result.Add(go);
                    }
                }
            }
            return result;
        }

        private static Transform FindDirectOverlayChild(Transform parent)
        {
            if (parent == null) return null;
            for (int c = 0; c < parent.childCount; c++)
            {
                Transform ch = parent.GetChild(c);
                if (ch == null) continue;
                if (ch.name.EndsWith(OverlaySuffix, StringComparison.Ordinal)) return ch;
                Renderer r = ch.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null
                    && r.sharedMaterial.shader.name == OverlayShaderName)
                {
                    return ch;
                }
            }
            return null;
        }

        private static Transform FindDirectRoofBlockerChild(Transform parent, bool requireActive = false)
        {
            if (parent == null) return null;
            for (int c = 0; c < parent.childCount; c++)
            {
                Transform ch = parent.GetChild(c);
                if (ch == null) continue;
                bool matches = ch.name.EndsWith(RoofBlockerSuffix, StringComparison.Ordinal);
                Renderer r = ch.GetComponent<Renderer>();
                if (!matches && r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null
                    && r.sharedMaterial.shader.name == NoSnowShaderName)
                {
                    matches = true;
                }
                if (!matches) continue;
                if (requireActive && (!ch.gameObject.activeInHierarchy || r == null || !r.enabled)) continue;
                return ch;
            }
            return null;
        }

        private static Material EnsureDefaultOverlayMaterial(Material preferred)
        {
            if (preferred != null && preferred.shader != null && preferred.shader.name == OverlayShaderName)
            {
                if (HasMissingSnowTextures(preferred))
                {
                    BindDefaultSnowTextures(preferred, false);
                    EditorUtility.SetDirty(preferred);
                }
                return preferred;
            }
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(DefaultOverlayMatPath);
            if (mat != null)
            {
                if (HasMissingSnowTextures(mat))
                {
                    BindDefaultSnowTextures(mat, false);
                    EditorUtility.SetDirty(mat);
                }
                return mat;
            }

            Shader sh = Shader.Find(OverlayShaderName);
            if (sh == null) return null;

            mat = new Material(sh);
            mat.enableInstancing = true;
            BindDefaultSnowTextures(mat, true);
            EnsureAssetFolder(VRCSnowAssetBuilder.MatDir);
            AssetDatabase.CreateAsset(mat, DefaultOverlayMatPath);
            AssetDatabase.SaveAssets();
            return mat;
        }

        private static Material DuplicateOverlayMaterial(Material src)
        {
            if (Application.isPlaying) return null;
            Material baseMat = EnsureDefaultOverlayMaterial(src);
            if (baseMat == null) return null;

            EnsureAssetFolder(CustomOverlayDir);
            string baseName = Selection.activeGameObject != null
                ? SanitizeFileName(Selection.activeGameObject.name)
                : "Custom";
            string dstPath = AssetDatabase.GenerateUniqueAssetPath($"{CustomOverlayDir}/M_VRCSnow_Overlay_{baseName}.mat");
            Material copy = new Material(baseMat);
            copy.enableInstancing = true;
            AssetDatabase.CreateAsset(copy, dstPath);
            AssetDatabase.SaveAssets();
            return copy;
        }

        private static Material EnsureNoSnowBlockerMaterial()
        {
            Material blockerMat = AssetDatabase.LoadAssetAtPath<Material>(BlockerMatPath);
            if (blockerMat != null) return blockerMat;
            Shader sh = Shader.Find(NoSnowShaderName);
            if (sh == null) return null;
            blockerMat = new Material(sh);
            blockerMat.enableInstancing = true;
            EnsureAssetFolder(VRCSnowAssetBuilder.MatDir);
            AssetDatabase.CreateAsset(blockerMat, BlockerMatPath);
            AssetDatabase.SaveAssets();
            return blockerMat;
        }

        private static bool ApplyOverlayToSingleTarget(MeshRenderer srcMr, Material mat)
        {
            if (srcMr == null || mat == null) return false;
            MeshFilter srcMf = srcMr.GetComponent<MeshFilter>();
            if (srcMf == null || srcMf.sharedMesh == null) return false;

            string childName = srcMr.gameObject.name + OverlaySuffix;
            Transform existingTr = FindDirectOverlayChild(srcMr.transform);
            GameObject ovGO;
            if (existingTr != null)
            {
                ovGO = existingTr.gameObject;
                Undo.RecordObject(ovGO, "Update VRCSnow Overlay");
                Undo.RecordObject(ovGO.transform, "Reset VRCSnow Overlay Transform");
                if (!ovGO.activeSelf) ovGO.SetActive(true);
                ovGO.transform.localPosition = Vector3.zero;
                ovGO.transform.localRotation = Quaternion.identity;
                ovGO.transform.localScale = Vector3.one;
            }
            else
            {
                ovGO = new GameObject(childName);
                ovGO.transform.SetParent(srcMr.transform, false);
                ovGO.transform.localPosition = Vector3.zero;
                ovGO.transform.localRotation = Quaternion.identity;
                ovGO.transform.localScale = Vector3.one;
                Undo.RegisterCreatedObjectUndo(ovGO, "Create VRCSnow Overlay");
            }

            // Layer 1 (TransparentFX): invisible to OverheadOcclusionCamera so overlay NEVER self-occludes!
            ovGO.layer = 1;
            GameObjectUtility.SetStaticEditorFlags(ovGO, 0);

            MeshFilter ovMf = ovGO.GetComponent<MeshFilter>();
            if (ovMf == null) ovMf = Undo.AddComponent<MeshFilter>(ovGO);
            Undo.RecordObject(ovMf, "Bind Snow Overlay Mesh");
            ovMf.sharedMesh = srcMf.sharedMesh;

            MeshRenderer ovMr = ovGO.GetComponent<MeshRenderer>();
            if (ovMr == null) ovMr = Undo.AddComponent<MeshRenderer>(ovGO);
            Undo.RecordObject(ovMr, "Configure Snow Overlay Renderer");

            int subCount = Mathf.Max(1, srcMf.sharedMesh.subMeshCount);
            Material[] slots = new Material[subCount];
            for (int s = 0; s < subCount; s++) slots[s] = mat;
            ovMr.sharedMaterials = slots;
            ovMr.enabled = true;
            ovMr.shadowCastingMode = ShadowCastingMode.Off;
            ovMr.receiveShadows = false;
            ovMr.lightProbeUsage = srcMr.lightProbeUsage;
            ovMr.reflectionProbeUsage = srcMr.reflectionProbeUsage;
            ovMr.probeAnchor = srcMr.probeAnchor;

            EditorUtility.SetDirty(ovGO);
            PrefabUtility.RecordPrefabInstancePropertyModifications(ovGO);
            PrefabUtility.RecordPrefabInstancePropertyModifications(ovMr);
            if (ovGO.scene.IsValid()) EditorSceneManager.MarkSceneDirty(ovGO.scene);
            return true;
        }

        public static int ApplyOverlayToTargets(List<MeshRenderer> targets, Material overlayMat)
        {
            if (Application.isPlaying) return 0;
            Material mat = EnsureDefaultOverlayMaterial(overlayMat);
            if (mat == null || targets == null || targets.Count == 0) return 0;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply VRCSnow Overlay");

            int count = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                if (ApplyOverlayToSingleTarget(targets[i], mat))
                {
                    count++;
                }
            }

            Undo.CollapseUndoOperations(undoGroup);
            VRCSnowSceneViewPreview.MarkDirty();
            SceneView.RepaintAll();
            return count;
        }

        private static bool IsSolidOcclusionRenderType(string rt)
        {
            return rt == "Opaque"
                || rt == "VRCSnowBlocker"
                || rt == "TransparentCutout"
                || rt == "TreeOpaque"
                || rt == "TreeTransparentCutout"
                || rt == "OpaqueDoubleSided";
        }

        private static bool IsRoofCandidateMesh(MeshRenderer mr)
        {
            Material[] mats = mr.sharedMaterials;
            if (mats == null || mats.Length == 0) return false;
            bool hasAnyNonAirborne = false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null || m.shader == null) continue;
                string sn = m.shader.name;
                if (sn == OverlayShaderName ||
                    sn.Contains("RefractiveIcicle") ||
                    sn.Contains("GpuSnowVolume") || sn.Contains("ParallaxSnowShells") ||
                    sn.Contains("VolumetricSnowFog") || sn.Contains("DriftingSnow") ||
                    sn.Contains("HeroSnowflake") || sn.Contains("FootprintAccumulate"))
                {
                    continue;
                }
                hasAnyNonAirborne = true;
                break;
            }
            return hasAnyNonAirborne;
        }

        private static bool BoundsOverlapsAnyProbe(Bounds b, Vector3[] probes, int probeCount)
        {
            for (int p = 0; p < probeCount; p++)
            {
                Vector3 pt = probes[p];
                if (b.max.y > pt.y + 0.15f &&
                    pt.x >= b.min.x && pt.x <= b.max.x &&
                    pt.z >= b.min.z && pt.z <= b.max.z)
                {
                    return true;
                }
            }
            return false;
        }

        private void DrawSelectedRoofDiagnostic(VRCSnowWeatherController ctrl)
        {
            GameObject sel = Selection.activeGameObject;
            if (sel == null || !sel.scene.IsValid()) return;

            if (ctrl == null)
            {
                EditorGUILayout.LabelField("屋顶排查：场景缺少雪天主控，防漏雪未运行。", VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
                return;
            }

            Renderer directR = sel.GetComponent<Renderer>();
            if (directR != null && IsBlockerOrOverlay(directR))
            {
                EditorGUILayout.LabelField("屋顶排查：当前选中为防雪墙或积雪叠加层，选中地板或室内物体即可排查头顶遮挡。", VRCSnowEditorUI.WordWrapMiniStyle);
                return;
            }

            Terrain selTerrain = sel.GetComponent<Terrain>();
            Renderer floorR = null;
            Bounds fb;
            if (selTerrain != null && selTerrain.terrainData != null)
            {
                Vector3 tSize = selTerrain.terrainData.size;
                Vector3 tPos = selTerrain.transform.position;
                Vector3 focus = tPos + new Vector3(tSize.x * 0.5f, 0f, tSize.z * 0.5f);
                SceneView sv = SceneView.lastActiveSceneView;
                if (sv != null)
                {
                    focus.x = Mathf.Clamp(sv.pivot.x, tPos.x, tPos.x + tSize.x);
                    focus.z = Mathf.Clamp(sv.pivot.z, tPos.z, tPos.z + tSize.z);
                }
                float h = selTerrain.SampleHeight(focus) + tPos.y;
                fb = new Bounds(new Vector3(focus.x, h, focus.z), new Vector3(4f, 0.2f, 4f));
            }
            else
            {
                floorR = directR;
                if (floorR == null)
                {
                    Renderer[] childRs = sel.GetComponentsInChildren<Renderer>(false);
                    float lowestY = float.MaxValue;
                    for (int i = 0; i < childRs.Length; i++)
                    {
                        Renderer cr = childRs[i];
                        if (cr == null || !cr.enabled || IsBlockerOrOverlay(cr)) continue;
                        if (cr.bounds.min.y < lowestY)
                        {
                            lowestY = cr.bounds.min.y;
                            floorR = cr;
                        }
                    }
                }
                if (floorR == null) return;
                fb = floorR.bounds;
            }

            Vector3 probeCenter = new Vector3(fb.center.x, fb.max.y + 0.15f, fb.center.z);

            if (ctrl.lockOcclusionToWorldCenter)
            {
                float dx = Mathf.Abs(probeCenter.x - ctrl.worldOcclusionCenter.x);
                float dz = Mathf.Abs(probeCenter.z - ctrl.worldOcclusionCenter.z);
                if (dx > ctrl.occlusionOrthoSize - 0.5f || dz > ctrl.occlusionOrthoSize - 0.5f)
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField($"屋顶排查：所选物体超出锁定防雪半径 ({ctrl.occlusionOrthoSize:F0}m)。", VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
                    using (new EditorGUI.DisabledScope(Application.isPlaying))
                    {
                        if (GUILayout.Button("扩大范围", EditorStyles.miniButton, GUILayout.Width(64f)))
                        {
                            float needed = Mathf.Clamp(Mathf.Max(dx, dz) + 8f, 16f, 96f);
                            VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "Expand VRCSnow Occlusion Range", c => c.occlusionOrthoSize = needed);
                            InvalidateCaches();
                            GUIUtility.ExitGUI();
                        }
                    }
                    EditorGUILayout.EndHorizontal();
                    return;
                }
            }

            Camera occCam = ctrl.occlusionDepthCamera;
            int occMask = occCam != null ? occCam.cullingMask : ~ExcludedOcclusionLayers;
            float camBaseY = ctrl.lockOcclusionToWorldCenter ? ctrl.worldOcclusionCenter.y : probeCenter.y;
            float camY = camBaseY + ctrl.occlusionCameraHeight;

            if (Event.current == null || Event.current.type == EventType.Layout)
            {
                int selId = sel.GetInstanceID();
                double now = EditorApplication.timeSinceStartup;
                bool cachedInvalid = (_roofDiagValidCover != null && (!_roofDiagValidCover.enabled || !_roofDiagValidCover.gameObject.activeInHierarchy))
                    || (_roofDiagFaultyRoof != null && (!_roofDiagFaultyRoof.enabled || !_roofDiagFaultyRoof.gameObject.activeInHierarchy));
                bool needRescan = selId != _roofDiagCachedSelId
                    || (_roofDiagCachedProbe - probeCenter).sqrMagnitude > 0.04f
                    || now >= _roofDiagNextScanTime
                    || cachedInvalid;

                if (needRescan)
                {
                    _roofDiagCachedSelId = selId;
                    _roofDiagCachedProbe = probeCenter;
                    _roofDiagNextScanTime = now + 0.6d;
                    _roofDiagValidCover = null;
                    _roofDiagValidCoverDeltaY = float.MaxValue;
                    _roofDiagFaultyRoof = null;
                    _roofDiagFaultyDeltaY = float.MaxValue;
                    _roofDiagFaultyMaxY = float.MinValue;
                    _roofDiagFaultyLayerExcluded = false;
                    _roofDiagFaultyBadTag = false;
                    _roofDiagFaultyBadTagName = "";

                    float ox = Mathf.Min(fb.extents.x * 0.45f, 3.0f);
                    float oz = Mathf.Min(fb.extents.z * 0.45f, 3.0f);
                    Vector3[] probes =
                    {
                        probeCenter,
                        new Vector3(probeCenter.x - ox, probeCenter.y, probeCenter.z - oz),
                        new Vector3(probeCenter.x + ox, probeCenter.y, probeCenter.z - oz),
                        new Vector3(probeCenter.x - ox, probeCenter.y, probeCenter.z + oz),
                        new Vector3(probeCenter.x + ox, probeCenter.y, probeCenter.z + oz)
                    };
                    int probeCount = (ox > 0.25f || oz > 0.25f) ? 5 : 1;

                    MeshRenderer[] allMrs = UnityEngine.Object.FindObjectsOfType<MeshRenderer>();
                    for (int i = 0; i < allMrs.Length; i++)
                    {
                        MeshRenderer mr = allMrs[i];
                        if (mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy || mr == floorR) continue;
                        if (floorR != null && mr.transform.IsChildOf(floorR.transform)) continue;
                        if (!IsRoofCandidateMesh(mr)) continue;

                        Bounds b = mr.bounds;
                        if (!BoundsOverlapsAnyProbe(b, probes, probeCount)) continue;

                        bool layerExcluded = (occMask & (1 << mr.gameObject.layer)) == 0;
                        bool anySolid = false;
                        string badTag = "";
                        Material[] rmats = mr.sharedMaterials;
                        if (rmats != null)
                        {
                            for (int m = 0; m < rmats.Length; m++)
                            {
                                Material mat = rmats[m];
                                if (mat == null || mat.shader == null) continue;
                                string rt = mat.GetTag("RenderType", false, "");
                                if (IsSolidOcclusionRenderType(rt))
                                {
                                    anySolid = true;
                                    break;
                                }
                                badTag = string.IsNullOrEmpty(rt) ? "未声明 RenderType" : rt;
                            }
                        }

                        bool tooHigh = b.max.y > camY - 1.0f;
                        float deltaY = Mathf.Max(0f, b.max.y - probeCenter.y);

                        if (!layerExcluded && anySolid && !tooHigh)
                        {
                            bool isBlocker = mr.sharedMaterial != null && mr.sharedMaterial.shader != null && mr.sharedMaterial.shader.name == NoSnowShaderName;
                            if (_roofDiagValidCover == null || deltaY < _roofDiagValidCoverDeltaY - 0.05f || (isBlocker && Mathf.Abs(deltaY - _roofDiagValidCoverDeltaY) <= 0.35f))
                            {
                                _roofDiagValidCover = mr;
                                _roofDiagValidCoverDeltaY = deltaY;
                            }
                        }
                        else if (_roofDiagFaultyRoof == null || deltaY < _roofDiagFaultyDeltaY)
                        {
                            _roofDiagFaultyRoof = mr;
                            _roofDiagFaultyDeltaY = deltaY;
                            _roofDiagFaultyMaxY = b.max.y;
                            _roofDiagFaultyLayerExcluded = layerExcluded;
                            _roofDiagFaultyBadTag = !anySolid;
                            _roofDiagFaultyBadTagName = badTag;
                        }
                    }
                }
            }

            if (_roofDiagValidCover != null)
            {
                EditorGUILayout.LabelField(
                    $"屋顶排查：头顶已有有效遮挡「{_roofDiagValidCover.name}」(+{_roofDiagValidCoverDeltaY:F1}m)；若进游戏仍漏雪（单面顶朝下），请给该屋顶封顶或加防雪墙。",
                    VRCSnowEditorUI.WordWrapMiniStyle);
                return;
            }

            MeshRenderer faultyRoof = _roofDiagFaultyRoof;
            if (faultyRoof == null) return;

            float cachedMaxY = _roofDiagFaultyMaxY;
            if (cachedMaxY > camY - 1.0f)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField($"屋顶排查：「{faultyRoof.name}」顶高超出深度相机 ({camY:F0}m)。", VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    if (GUILayout.Button("抬高相机", EditorStyles.miniButton, GUILayout.Width(64f)))
                    {
                        float nextH = Mathf.Ceil(faultyRoof.bounds.max.y - camBaseY + 12f);
                        VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "Raise VRCSnow Occlusion Camera", c => c.occlusionCameraHeight = nextH);
                        if (ctrl.occlusionDepthCamera != null)
                        {
                            Undo.RecordObject(ctrl.occlusionDepthCamera, "Sync VRCSnow Occlusion FarClip");
                            ctrl.occlusionDepthCamera.farClipPlane = Mathf.Max(200f, nextH + 120f);
                            EditorUtility.SetDirty(ctrl.occlusionDepthCamera);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(ctrl.occlusionDepthCamera);
                            if (ctrl.occlusionDepthCamera.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(ctrl.occlusionDepthCamera.gameObject.scene);
                        }
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
                EditorGUILayout.EndHorizontal();
            }
            else if (_roofDiagFaultyLayerExcluded)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField($"屋顶排查：头顶「{faultyRoof.name}」在排除层 Layer {faultyRoof.gameObject.layer} ({LayerMask.LayerToName(faultyRoof.gameObject.layer)})，不会挡雪。", VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    if (GUILayout.Button("1:1 封顶", EditorStyles.miniButton, GUILayout.Width(62f)))
                    {
                        ApplyGlassRoofBlockerToTargets(new List<MeshRenderer> { faultyRoof });
                        SetFeedback($"已为 {faultyRoof.name} 添加防雪封顶。", VRCSnowEditorUI.StatusKind.Ok);
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
                EditorGUILayout.EndHorizontal();
            }
            else if (_roofDiagFaultyBadTag)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField($"屋顶排查：头顶「{faultyRoof.name}」材质为 {_roofDiagFaultyBadTagName}，不会写入防雪深度图。", VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    if (GUILayout.Button("1:1 封顶", EditorStyles.miniButton, GUILayout.Width(62f)))
                    {
                        ApplyGlassRoofBlockerToTargets(new List<MeshRenderer> { faultyRoof });
                        SetFeedback($"已为 {faultyRoof.name} 添加防雪封顶。", VRCSnowEditorUI.StatusKind.Ok);
                        InvalidateCaches();
                        GUIUtility.ExitGUI();
                    }
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        private static void RemoveSingleGeneratedChild(GameObject ov)
        {
            if (ov == null) return;
            if (PrefabUtility.IsPartOfPrefabInstance(ov) && !PrefabUtility.IsAddedGameObjectOverride(ov))
            {
                Undo.RecordObject(ov, "Disable Prefab VRCSnow Child");
                ov.SetActive(false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(ov);
                if (ov.scene.IsValid()) EditorSceneManager.MarkSceneDirty(ov.scene);
                Debug.LogWarning($"[VRCSnow] '{ov.name}' belongs to a source Prefab and cannot be destroyed directly; disabled it instead.");
            }
            else
            {
                if (ov.scene.IsValid()) EditorSceneManager.MarkSceneDirty(ov.scene);
                Undo.DestroyObjectImmediate(ov);
            }
        }

        private static int RemoveGeneratedChildren(List<GameObject> objs, string undoLabel)
        {
            if (Application.isPlaying || objs == null || objs.Count == 0) return 0;
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(undoLabel);
            int removed = 0;
            for (int i = 0; i < objs.Count; i++)
            {
                if (objs[i] == null) continue;
                RemoveSingleGeneratedChild(objs[i]);
                removed++;
            }
            Undo.CollapseUndoOperations(undoGroup);
            SceneView.RepaintAll();
            return removed;
        }

        private static int ConvertTargetsToLitSnowSurface(
            List<MeshRenderer> targets,
            SnowMaterialPreset preset,
            bool cloneMaterials,
            bool skipVerticalWalls,
            out int skippedAlreadySnow,
            out int skippedTransparent,
            out int foliageConverted,
            out int skippedVerticalWalls,
            out int missingAlbedoWarnCount)
        {
            skippedAlreadySnow = 0;
            skippedTransparent = 0;
            foliageConverted = 0;
            skippedVerticalWalls = 0;
            missingAlbedoWarnCount = 0;
            if (Application.isPlaying) return 0;

            Shader snowShader = Shader.Find(SnowSurfaceShaderName);
            Shader foliageShader = Shader.Find(SnowFoliageShaderName);
            if (snowShader == null || targets == null || targets.Count == 0) return 0;

            if (cloneMaterials) EnsureAssetFolder(ConvertedMatDir);

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Convert Materials to VRCSnow LitSnowSurface");

            Dictionary<Material, Material> convertedMap = new Dictionary<Material, Material>();
            Dictionary<long, Vector3[]> localTriCache = new Dictionary<long, Vector3[]>();
            HashSet<Material> skippedSet = new HashSet<Material>();
            HashSet<Material> skippedTransSet = new HashSet<Material>();
            HashSet<Material> skippedWallMaterials = null;
            bool anyBackupWritten = false;

            // When in-place mode (cloneMaterials=false) skips vertical walls, pre-collect materials worn by skipped walls
            // so converting a floor that shares the same material clones an isolated copy instead of modifying the skipped wall!
            if (skipVerticalWalls && !cloneMaterials)
            {
                skippedWallMaterials = new HashSet<Material>();
                for (int i = 0; i < targets.Count; i++)
                {
                    MeshRenderer mr = targets[i];
                    if (mr == null || IsLikelyWaterSurfaceName(mr.gameObject.name)) continue;
                    Material[] mats = mr.sharedMaterials;
                    if (mats == null || mats.Length == 0) continue;
                    MeshFilter mf = mr.GetComponent<MeshFilter>();
                    Mesh sharedMesh = mf != null ? mf.sharedMesh : null;
                    AnalyzeNameWallTokens(mr.gameObject.name, out bool hasNonWall, out bool hasWall);
                    for (int s = 0; s < mats.Length; s++)
                    {
                        Material orig = mats[s];
                        if (orig == null) continue;
                        if (orig.shader != null && orig.shader.name.StartsWith("VRCSnow/", StringComparison.Ordinal)) continue;
                        bool isTrans = IsTrueTransparentMaterial(orig, out bool isCutout)
                            || IsLikelyWaterSurfaceName(orig.name)
                            || (orig.shader != null && IsLikelyWaterSurfaceName(orig.shader.name));
                        if (isTrans || isCutout) continue;
                        if (IsLikelyVerticalWallSubMesh(mr, sharedMesh, s, hasNonWall, hasWall, localTriCache))
                        {
                            skippedWallMaterials.Add(orig);
                        }
                    }
                }
            }

            for (int i = 0; i < targets.Count; i++)
            {
                MeshRenderer mr = targets[i];
                if (mr == null) continue;
                Material[] mats = mr.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                if (IsLikelyWaterSurfaceName(mr.gameObject.name))
                {
                    for (int ws = 0; ws < mats.Length; ws++)
                    {
                        if (mats[ws] != null && skippedTransSet.Add(mats[ws])) skippedTransparent++;
                    }
                    continue;
                }

                MeshFilter mf = mr.GetComponent<MeshFilter>();
                Mesh sharedMesh = mf != null ? mf.sharedMesh : null;
                bool hasStrongNonWallName = false;
                bool hasWallName = false;
                if (skipVerticalWalls)
                {
                    AnalyzeNameWallTokens(mr.gameObject.name, out hasStrongNonWallName, out hasWallName);
                }

                bool rendererDirty = false;
                bool anyWallSlotSkipped = false;
                for (int s = 0; s < mats.Length; s++)
                {
                    Material orig = mats[s];
                    if (orig == null) continue;

                    if (orig.shader != null && orig.shader.name.StartsWith("VRCSnow/", StringComparison.Ordinal))
                    {
                        if (skippedSet.Add(orig)) skippedAlreadySnow++;
                        continue;
                    }

                    // Protect glass/water/transparent materials from turning opaque white
                    bool isTrans = IsTrueTransparentMaterial(orig, out bool isCutout)
                        || IsLikelyWaterSurfaceName(orig.name)
                        || (orig.shader != null && IsLikelyWaterSurfaceName(orig.shader.name));
                    if (isTrans)
                    {
                        if (skippedTransSet.Add(orig)) skippedTransparent++;
                        continue;
                    }

                    // Per-submesh vertical wall fool-proofing: NEVER skips Cutout foliage/grass/trees!
                    if (skipVerticalWalls && !isCutout
                        && IsLikelyVerticalWallSubMesh(mr, sharedMesh, s, hasStrongNonWallName, hasWallName, localTriCache))
                    {
                        anyWallSlotSkipped = true;
                        continue;
                    }

                    if (!convertedMap.TryGetValue(orig, out Material dst))
                    {
                        Shader targetSh = (isCutout && foliageShader != null) ? foliageShader : snowShader;
                        SnowMaterialPreset effPreset = (isCutout && foliageShader != null) ? SnowMaterialPreset.FoliageCutout : preset;
                        bool isolateClone = cloneMaterials || (skippedWallMaterials != null && skippedWallMaterials.Contains(orig));
                        dst = MigrateSingleMaterialToSnow(orig, targetSh, effPreset, isolateClone, out bool didClone, out bool missingAlbedo);
                        if (dst != null)
                        {
                            convertedMap[orig] = dst;
                            if (!didClone) anyBackupWritten = true;
                            if (effPreset == SnowMaterialPreset.FoliageCutout) foliageConverted++;
                            if (missingAlbedo) missingAlbedoWarnCount++;
                        }
                    }

                    if (dst != null && mats[s] != dst)
                    {
                        mats[s] = dst;
                        rendererDirty = true;
                    }
                }

                if (anyWallSlotSkipped)
                {
                    skippedVerticalWalls++;
                }

                if (rendererDirty)
                {
                    VRCSnowMaterialBackupStore.RecordRendererBeforeSnow(mr);
                    anyBackupWritten = true;
                    Undo.RecordObject(mr, "Assign Converted VRCSnow Materials");
                    mr.sharedMaterials = mats;
                    EditorUtility.SetDirty(mr);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(mr);
                    if (mr.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(mr.gameObject.scene);
                }
            }

            if (anyBackupWritten) VRCSnowMaterialBackupStore.SaveToDisk();
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(undoGroup);
            VRCSnowSceneViewPreview.MarkDirty();
            SceneView.RepaintAll();
            return convertedMap.Count;
        }

        // =========================================================================
        // Material-First 1-Click Snow Engine
        // =========================================================================
        private static bool IsSystemNonSurfaceVRCSnowMaterial(Material mat)
        {
            if (mat == null || mat.shader == null) return false;
            string sn = mat.shader.name;
            if (!sn.StartsWith("VRCSnow/", StringComparison.Ordinal)) return false;
            return sn != SnowSurfaceShaderName
                && sn != SnowTessShaderName
                && sn != SnowFoliageShaderName
                && sn != SnowTerrainShaderName
                && sn != OverlayShaderName;
        }

        private static bool IsReadOnlyMaterialAsset(Material mat)
        {
            if (mat == null) return true;
            string p = AssetDatabase.GetAssetPath(mat);
            if (string.IsNullOrEmpty(p)) return true;
            if (!p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return true;
            if (AssetDatabase.IsSubAsset(mat)) return true;
            if (!p.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool IsCustomToonShaderName(string sn)
        {
            if (string.IsNullOrEmpty(sn)) return false;
            return sn.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0
                || sn.IndexOf("Poiyomi", StringComparison.OrdinalIgnoreCase) >= 0
                || sn.IndexOf("Toon", StringComparison.OrdinalIgnoreCase) >= 0
                || sn.IndexOf("UTS", StringComparison.OrdinalIgnoreCase) >= 0
                || sn.IndexOf("Unlit", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool HasMissingSnowTextures(Material mat)
        {
            if (mat == null || mat.shader == null) return false;
            string sn = mat.shader.name;
            if (sn != SnowSurfaceShaderName && sn != SnowTessShaderName && sn != SnowTerrainShaderName && sn != OverlayShaderName) return false;
            if (mat.HasProperty("_SnowMaskTex") && mat.GetTexture("_SnowMaskTex") == null) return true;
            if (mat.HasProperty("_SnowNormalTex") && mat.GetTexture("_SnowNormalTex") == null) return true;
            if (mat.HasProperty("_SnowPowderNormalTex") && mat.GetTexture("_SnowPowderNormalTex") == null) return true;
            if (mat.HasProperty("_SnowGlintDictTex") && mat.GetTexture("_SnowGlintDictTex") == null) return true;
            return false;
        }

        private static List<Material> CollectTargetMaterialsForSnow(
            Material manualDrop, out int missingTexCount, out bool hasCustomToon, out int readOnlyCount)
        {
            List<Material> result = new List<Material>();
            HashSet<Material> seen = new HashSet<Material>();
            int localMissing = 0;
            bool localToon = false;
            int localReadOnly = 0;

            void TryAdd(Material m)
            {
                if (m == null || seen.Contains(m)) return;
                if (IsSystemNonSurfaceVRCSnowMaterial(m)) return;
                seen.Add(m);
                result.Add(m);
                if (HasMissingSnowTextures(m)) localMissing++;
                if (m.shader != null && IsCustomToonShaderName(m.shader.name)) localToon = true;
                if (IsReadOnlyMaterialAsset(m)) localReadOnly++;
            }

            if (manualDrop != null)
            {
                TryAdd(manualDrop);
                missingTexCount = localMissing;
                hasCustomToon = localToon;
                readOnlyCount = localReadOnly;
                return result;
            }

            UnityEngine.Object[] objs = Selection.objects;
            if (objs != null)
            {
                for (int i = 0; i < objs.Length; i++)
                {
                    UnityEngine.Object o = objs[i];
                    if (o == null) continue;
                    if (o is Material m)
                    {
                        TryAdd(m);
                    }
                    else
                    {
                        string path = AssetDatabase.GetAssetPath(o);
                        if (!string.IsNullOrEmpty(path) && AssetDatabase.IsValidFolder(path))
                        {
                            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { path });
                            for (int g = 0; g < guids.Length; g++)
                            {
                                string mp = AssetDatabase.GUIDToAssetPath(guids[g]);
                                if (mp.StartsWith(VRCSnowAssetBuilder.MatDir + "/", StringComparison.OrdinalIgnoreCase)) continue;
                                TryAdd(AssetDatabase.LoadAssetAtPath<Material>(mp));
                            }
                        }
                    }
                }
            }

            missingTexCount = localMissing;
            hasCustomToon = localToon;
            readOnlyCount = localReadOnly;
            return result;
        }

        private static List<MeshRenderer> FindSceneRenderersUsingMaterials(List<Material> mats)
        {
            List<MeshRenderer> users = new List<MeshRenderer>();
            if (mats == null || mats.Count == 0) return users;
            HashSet<Material> matSet = new HashSet<Material>(mats);
            foreach (MeshRenderer mr in UnityEngine.Object.FindObjectsOfType<MeshRenderer>(true))
            {
                if (mr == null || !mr.gameObject.scene.IsValid()) continue;
                if (IsBlockerOrOverlay(mr)) continue;
                if (mr.GetComponentInParent<VRCSnowWeatherController>() != null) continue;
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Material[] shared = mr.sharedMaterials;
                if (shared == null) continue;
                for (int i = 0; i < shared.Length; i++)
                {
                    if (shared[i] != null && matSet.Contains(shared[i]))
                    {
                        users.Add(mr);
                        break;
                    }
                }
            }
            return users;
        }

        public static int RepairMissingSnowTextures(List<Material> materials)
        {
            if (Application.isPlaying || materials == null || materials.Count == 0) return 0;
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Repair Missing VRCSnow Textures");

            int fixedCount = 0;
            for (int i = 0; i < materials.Count; i++)
            {
                Material m = materials[i];
                if (!HasMissingSnowTextures(m)) continue;
                Undo.RecordObject(m, "Fill VRCSnow Default Textures");
                BindDefaultSnowTextures(m, overwriteExisting: false);
                m.enableInstancing = true;
                EditorUtility.SetDirty(m);
                fixedCount++;
            }

            if (fixedCount > 0)
            {
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undoGroup);
                VRCSnowSceneViewPreview.MarkDirty();
                SceneView.RepaintAll();
            }
            return fixedCount;
        }

        public static int ConvertMaterialAssetsToSnow(
            List<Material> materials,
            SnowMaterialPreset preset,
            bool cloneMaterials,
            out int repairedCount,
            out int clonedCount,
            out int replacedSceneRenderers)
        {
            return ConvertMaterialAssetsToSnow(
                materials, preset, cloneMaterials,
                out repairedCount, out clonedCount, out replacedSceneRenderers, out _);
        }

        public static int ConvertMaterialAssetsToSnow(
            List<Material> materials,
            SnowMaterialPreset preset,
            bool cloneMaterials,
            out int repairedCount,
            out int clonedCount,
            out int replacedSceneRenderers,
            out int missingAlbedoWarnCount)
        {
            repairedCount = 0;
            clonedCount = 0;
            replacedSceneRenderers = 0;
            missingAlbedoWarnCount = 0;
            if (Application.isPlaying) return 0;

            string targetShaderName = (preset == SnowMaterialPreset.FoliageCutout) ? SnowFoliageShaderName : SnowSurfaceShaderName;
            Shader targetShader = Shader.Find(targetShaderName);
            if (targetShader == null || materials == null || materials.Count == 0) return 0;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add VRCSnow to Selected Materials");

            Dictionary<Material, Material> clonedSwapMap = new Dictionary<Material, Material>();
            HashSet<Material> alreadySnowSwapped = new HashSet<Material>();
            Material lastCloned = null;
            int upgradedCount = 0;
            bool anyBackupWritten = false;

            for (int i = 0; i < materials.Count; i++)
            {
                Material orig = materials[i];
                if (orig == null || IsSystemNonSurfaceVRCSnowMaterial(orig)) continue;

                // Protect Terrain & Overlay shaders — only repair missing snow textures!
                if (orig.shader != null && (orig.shader.name == SnowTerrainShaderName || orig.shader.name == OverlayShaderName))
                {
                    if (HasMissingSnowTextures(orig))
                    {
                        Undo.RecordObject(orig, "Repair VRCSnow Textures");
                        BindDefaultSnowTextures(orig, overwriteExisting: false);
                        orig.enableInstancing = true;
                        EditorUtility.SetDirty(orig);
                        repairedCount++;
                    }
                    continue;
                }

                // Already on target shader: respect cloneMaterials / read-only protection before mutating!
                if (orig.shader != null && orig.shader.name == targetShaderName)
                {
                    if (preset == SnowMaterialPreset.FoliageCutout && !cloneMaterials)
                    {
                        continue;
                    }

                    Material targetMat = orig;
                    bool clonedExisting = false;
                    if (cloneMaterials || IsReadOnlyMaterialAsset(orig))
                    {
                        EnsureAssetFolder(ConvertedMatDir);
                        targetMat = new Material(orig);
                        string suffix = preset == SnowMaterialPreset.FoliageCutout ? "_VRCSnowFoliage.mat" : "_VRCSnow.mat";
                        string safeName = SanitizeFileName(orig.name);
                        string outPath = AssetDatabase.GenerateUniqueAssetPath($"{ConvertedMatDir}/{safeName}{suffix}");
                        AssetDatabase.CreateAsset(targetMat, outPath);
                        clonedExisting = true;
                        clonedCount++;
                        lastCloned = targetMat;
                        clonedSwapMap[orig] = targetMat;
                        alreadySnowSwapped.Add(orig);
                    }

                    bool modified = clonedExisting;
                    if (HasMissingSnowTextures(targetMat))
                    {
                        if (!clonedExisting) Undo.RecordObject(targetMat, "Repair VRCSnow Material Textures");
                        BindDefaultSnowTextures(targetMat, overwriteExisting: false);
                        targetMat.enableInstancing = true;
                        repairedCount++;
                        modified = true;
                    }
                    if (preset != SnowMaterialPreset.FoliageCutout)
                    {
                        if (!clonedExisting) Undo.RecordObject(targetMat, "Apply VRCSnow Surface Preset");
                        ApplySurfacePresetValues(targetMat, preset);
                        upgradedCount++;
                        modified = true;
                    }
                    if (modified) EditorUtility.SetDirty(targetMat);
                    continue;
                }

                bool origWasVRCSnow = orig.shader != null && orig.shader.name.StartsWith("VRCSnow/", StringComparison.Ordinal);
                Material dst = MigrateSingleMaterialToSnow(orig, targetShader, preset, cloneMaterials, out bool didClone, out bool missingAlbedo);
                if (dst != null)
                {
                    upgradedCount++;
                    if (missingAlbedo) missingAlbedoWarnCount++;
                    if (didClone)
                    {
                        clonedCount++;
                        lastCloned = dst;
                        clonedSwapMap[orig] = dst;
                        if (origWasVRCSnow) alreadySnowSwapped.Add(orig);
                    }
                    else
                    {
                        anyBackupWritten = true;
                    }
                }
            }

            // If cloned, swap scene references automatically for instant WYSIWYG feedback!
            if (clonedSwapMap.Count > 0)
            {
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
                {
                    if (r == null || !r.gameObject.scene.IsValid()) continue;
                    Material[] mats = r.sharedMaterials;
                    if (mats == null || mats.Length == 0) continue;
                    bool dirty = false;
                    bool allSwappedWereAlreadySnow = true;
                    for (int s = 0; s < mats.Length; s++)
                    {
                        Material curSlot = mats[s];
                        if (curSlot != null && clonedSwapMap.TryGetValue(curSlot, out Material swapped))
                        {
                            if (!alreadySnowSwapped.Contains(curSlot)) allSwappedWereAlreadySnow = false;
                            mats[s] = swapped;
                            dirty = true;
                        }
                    }
                    if (dirty)
                    {
                        VRCSnowMaterialBackupStore.RecordRendererBeforeSnow(r, isFromSnowRuleEdit: allSwappedWereAlreadySnow);
                        anyBackupWritten = true;
                        Undo.RecordObject(r, "Replace Scene Material with Cloned VRCSnow Material");
                        r.sharedMaterials = mats;
                        EditorUtility.SetDirty(r);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                        EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
                        replacedSceneRenderers++;
                    }
                }
            }

            if (anyBackupWritten) VRCSnowMaterialBackupStore.SaveToDisk();

            if (upgradedCount > 0 || repairedCount > 0 || clonedCount > 0 || replacedSceneRenderers > 0)
            {
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undoGroup);
                if (lastCloned != null) EditorGUIUtility.PingObject(lastCloned);
                VRCSnowSceneViewPreview.MarkDirty();
                SceneView.RepaintAll();
            }

            return upgradedCount;
        }

        private static bool IsBuiltinStandardLikeShader(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName)) return true;
            return shaderName == "Standard"
                || shaderName == "Standard (Specular setup)"
                || shaderName.StartsWith("Legacy Shaders/", StringComparison.Ordinal)
                || shaderName.StartsWith("Mobile/", StringComparison.Ordinal)
                || shaderName.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal)
                || shaderName.StartsWith("HDRP/", StringComparison.Ordinal);
        }

        private static readonly HashSet<string> FallbackTexExcludeTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "normal", "normalmap", "bump", "bumpmap",
            "metal", "metallic", "metallicmap", "metallicglossmap",
            "rough", "roughness", "roughnessmap", "gloss", "glossiness", "smooth", "smoothness",
            "occ", "occlusion", "occlusionmap", "ao", "aomap", "aotex",
            "emis", "emit", "emission", "emissive", "emissionmap",
            "mask", "masks", "detail", "detailmask", "detailalbedomap", "detailnormalmap",
            "matcap", "ramp", "shadow", "shadows", "shadowmap", "lightmap",
            "cube", "cubemap", "env", "spec", "specular", "specglossmap",
            "height", "heightmap", "disp", "displacement", "parallax",
            "noise", "alpha", "opacity", "cutout", "dissolve",
            "flow", "flowmap", "lut", "brdf", "outline", "rim", "rimlight",
            "sss", "refl", "reflection", "sky", "skybox", "splat", "control",
            "cloud", "clouds", "caustic", "caustics", "sparkle", "glint"
        };

        private static readonly HashSet<string> FallbackAlbedoHighTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "albedo", "albedomap", "base", "basemap", "basecolor", "basecolormap",
            "diff", "diffuse", "diffusemap", "main", "maintex", "color", "colormap", "col", "primary"
        };

        private static readonly HashSet<string> FallbackAlbedoLowTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tex", "texture", "map"
        };

        private static void ClassifyShaderTexPropertyName(string propName, out bool isExcluded, out bool isHighAlbedo, out bool isLowAlbedo)
        {
            isExcluded = false;
            isHighAlbedo = false;
            isLowAlbedo = false;
            if (string.IsNullOrEmpty(propName)) return;

            // Split ASCII shader property names on separators/digits AND CamelCase boundaries (including acronym start like _MainAO -> ["Main", "AO"])
            // Also check adjacent two-token bigrams (e.g. _MatCapTex -> "Mat"+"Cap"="MatCap", _LightMap -> "Light"+"Map"="LightMap", _OutLineTex -> "Out"+"Line"="OutLine")!
            int len = propName.Length;
            int tokStart = -1;
            string prevTok = null;
            for (int i = 0; i <= len; i++)
            {
                bool isAsciiLetter = i < len && ((propName[i] >= 'a' && propName[i] <= 'z') || (propName[i] >= 'A' && propName[i] <= 'Z'));
                bool camelSplit = false;
                if (isAsciiLetter && tokStart >= 0 && i > tokStart)
                {
                    char prev = propName[i - 1];
                    char cur = propName[i];
                    bool prevLower = prev >= 'a' && prev <= 'z';
                    bool curUpper = cur >= 'A' && cur <= 'Z';
                    bool acronymWordEnd = prev >= 'A' && prev <= 'Z' && curUpper && (i + 1 < len) && (propName[i + 1] >= 'a' && propName[i + 1] <= 'z');
                    if ((prevLower && curUpper) || acronymWordEnd)
                    {
                        camelSplit = true;
                    }
                }

                if (tokStart >= 0 && (!isAsciiLetter || camelSplit))
                {
                    string tok = propName.Substring(tokStart, i - tokStart);
                    if (FallbackTexExcludeTokens.Contains(tok)
                        || (prevTok != null && FallbackTexExcludeTokens.Contains(prevTok + tok)))
                    {
                        isExcluded = true;
                        isHighAlbedo = false;
                        isLowAlbedo = false;
                        return;
                    }
                    if (FallbackAlbedoHighTokens.Contains(tok)) isHighAlbedo = true;
                    else if (FallbackAlbedoLowTokens.Contains(tok)) isLowAlbedo = true;
                    prevTok = tok;
                    tokStart = isAsciiLetter ? i : -1;
                }
                else if (tokStart < 0 && isAsciiLetter)
                {
                    tokStart = i;
                }
            }
        }

        private static Texture2D FindFallbackAlbedoTexture(Material orig, out string matchedPropName, out bool hasOtherNonNullTex)
        {
            matchedPropName = null;
            hasOtherNonNullTex = false;
            if (orig == null || orig.shader == null) return null;

            Shader sh = orig.shader;
            int count = sh.GetPropertyCount();
            Texture2D lowConfidenceTex = null;
            string lowConfidenceProp = null;

            for (int i = 0; i < count; i++)
            {
                if (sh.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
                if (sh.GetPropertyTextureDimension(i) != TextureDimension.Tex2D) continue;
                string propName = sh.GetPropertyName(i);
                if (string.IsNullOrEmpty(propName)) continue;
                Texture raw = orig.GetTexture(propName);
                if (raw == null) continue;
                if (!(raw is Texture2D tex2D)) continue;
                hasOtherNonNullTex = true;

                ClassifyShaderTexPropertyName(propName, out bool isExcluded, out bool isHighAlbedo, out bool isLowAlbedo);
                if (isExcluded) continue;

                // Pass 1 (High-confidence albedo tokens: e.g. _TrimAlbedo, _PrimaryTex, _WallBaseColor)
                if (isHighAlbedo)
                {
                    matchedPropName = propName;
                    return tex2D;
                }

                // Pass 2 (Low-confidence fallback remembered until scan finishes: e.g. _FlowerTex, _Cao_Tex)
                if (lowConfidenceTex == null && isLowAlbedo)
                {
                    lowConfidenceTex = tex2D;
                    lowConfidenceProp = propName;
                }
            }

            if (lowConfidenceTex != null)
            {
                matchedPropName = lowConfidenceProp;
                return lowConfidenceTex;
            }
            return null;
        }

        private static Color ExtractSafeTintColor(Material orig, string albedoProp, Texture2D albedo, SnowMaterialPreset preset)
        {
            bool preferBaseColor = string.Equals(albedoProp, "_BaseMap", StringComparison.Ordinal)
                || string.Equals(albedoProp, "_BaseColorMap", StringComparison.Ordinal)
                || (albedo == null && orig.HasProperty("_BaseColor") && orig.HasProperty("_BaseMap"));
            string[] colorProps = preferBaseColor
                ? new[] { "_BaseColor", "_Color", "_TintColor", "_MainColor", "_AlbedoColor" }
                : new[] { "_Color", "_BaseColor", "_TintColor", "_MainColor", "_AlbedoColor" };

            Color tint = Color.white;
            bool foundNonZeroAlpha = false;
            bool foundAny = false;
            for (int i = 0; i < colorProps.Length; i++)
            {
                if (!orig.HasProperty(colorProps[i])) continue;
                Color c = orig.GetColor(colorProps[i]);
                if (!foundAny)
                {
                    tint = c;
                    foundAny = true;
                }
                if (c.a > 0.01f)
                {
                    tint = c;
                    foundNonZeroAlpha = true;
                    break;
                }
            }

            // Prevent invisible Cutout foliage (o.Alpha = tex.a * _Color.a) or pure-black placeholder (0,0,0,0) PBR
            if (!foundNonZeroAlpha && foundAny && albedo != null && tint.r <= 0.001f && tint.g <= 0.001f && tint.b <= 0.001f)
            {
                tint = Color.white;
            }
            if (preset == SnowMaterialPreset.FoliageCutout && tint.a < 0.05f)
            {
                tint.a = 1.0f;
            }
            return tint;
        }

        private static Material MigrateSingleMaterialToSnow(
            Material orig,
            Shader targetShader,
            SnowMaterialPreset preset,
            bool cloneMaterials,
            out bool didClone,
            out bool missingAlbedoOnCustomShader)
        {
            didClone = false;
            missingAlbedoOnCustomShader = false;
            if (orig == null || targetShader == null) return null;

            Texture2D albedo = GetFirstTexWithPropName(orig, out string albedoProp,
                "_MainTex", "_BaseMap", "_BaseColorMap", "_Albedo", "_AlbedoMap",
                "_Diffuse", "_DiffuseMap", "_ColorMap", "_Tex");
            bool hasOtherTex = false;
            if (albedo == null)
            {
                albedo = FindFallbackAlbedoTexture(orig, out albedoProp, out hasOtherTex);
            }
            if (albedo == null && hasOtherTex && orig.shader != null && !IsBuiltinStandardLikeShader(orig.shader.name))
            {
                missingAlbedoOnCustomShader = true;
            }

            Vector2 texScale = Vector2.one;
            Vector2 texOffset = Vector2.zero;
            if (!string.IsNullOrEmpty(albedoProp) && orig.HasProperty(albedoProp))
            {
                texScale = orig.GetTextureScale(albedoProp);
                texOffset = orig.GetTextureOffset(albedoProp);
            }
            else if (orig.HasProperty("_MainTex"))
            {
                texScale = orig.GetTextureScale("_MainTex");
                texOffset = orig.GetTextureOffset("_MainTex");
            }
            else if (orig.HasProperty("_BaseMap"))
            {
                texScale = orig.GetTextureScale("_BaseMap");
                texOffset = orig.GetTextureOffset("_BaseMap");
            }

            Color tint = ExtractSafeTintColor(orig, albedoProp, albedo, preset);

            Texture2D normalTex = GetFirstTexWithPropName(orig, out string normalProp,
                "_BumpMap", "_NormalMap", "_MainNormalMap", "_Normal");
            Vector2 normScale = texScale;
            Vector2 normOffset = texOffset;
            if (!string.IsNullOrEmpty(normalProp) && orig.HasProperty(normalProp))
            {
                Vector2 rawNS = orig.GetTextureScale(normalProp);
                Vector2 rawNO = orig.GetTextureOffset(normalProp);
                // Preserve explicit normal ST if customized; otherwise inherit albedo ST (Standard shaders only set _MainTex_ST!)
                if ((rawNS - Vector2.one).sqrMagnitude > 1e-6f || rawNO.sqrMagnitude > 1e-6f)
                {
                    normScale = rawNS;
                    normOffset = rawNO;
                }
            }
            float bumpScale = orig.HasProperty("_BumpScale") ? orig.GetFloat("_BumpScale")
                            : (orig.HasProperty("_NormalScale") ? orig.GetFloat("_NormalScale")
                            : (orig.HasProperty("_BumpMapScale") ? orig.GetFloat("_BumpMapScale") : 1.0f));

            float gloss = 0.24f;
            if (orig.HasProperty("_MetallicGlossMap") && orig.GetTexture("_MetallicGlossMap") != null && orig.HasProperty("_GlossMapScale"))
                gloss = orig.GetFloat("_GlossMapScale");
            else if (orig.HasProperty("_Glossiness"))
                gloss = orig.GetFloat("_Glossiness");
            else if (orig.HasProperty("_Smoothness"))
                gloss = orig.GetFloat("_Smoothness");

            float metallic = orig.HasProperty("_Metallic") ? orig.GetFloat("_Metallic") : 0.0f;
            float cutoff = orig.HasProperty("_Cutoff") ? orig.GetFloat("_Cutoff")
                         : (orig.HasProperty("_AlphaCutoff") ? orig.GetFloat("_AlphaCutoff") : 0.42f);

            bool forceClone = cloneMaterials || IsReadOnlyMaterialAsset(orig);

            Material dst;
            if (forceClone)
            {
                EnsureAssetFolder(ConvertedMatDir);
                dst = new Material(targetShader);
                string suffix = preset == SnowMaterialPreset.FoliageCutout ? "_VRCSnowFoliage.mat" : "_VRCSnow.mat";
                string safeName = SanitizeFileName(orig.name);
                string outPath = AssetDatabase.GenerateUniqueAssetPath($"{ConvertedMatDir}/{safeName}{suffix}");
                AssetDatabase.CreateAsset(dst, outPath);
                didClone = true;
            }
            else
            {
                VRCSnowMaterialBackupStore.RecordMaterialShaderBeforeInPlaceUpgrade(orig);
                Undo.RecordObject(orig, "Convert Material to VRCSnow");
                orig.shader = targetShader;
                dst = orig;
            }

            if (dst.HasProperty("_MainTex"))
            {
                if (albedo != null)
                {
                    dst.SetTexture("_MainTex", albedo);
                }
                else
                {
                    // Guard in-place shader swap against stale non-2D texture (Cube/3D/2DArray) bound to _MainTex
                    Texture existingMain = dst.GetTexture("_MainTex");
                    if (existingMain != null && !(existingMain is Texture2D)) dst.SetTexture("_MainTex", null);
                }
                dst.SetTextureScale("_MainTex", texScale);
                dst.SetTextureOffset("_MainTex", texOffset);
            }
            if (dst.HasProperty("_Color")) dst.SetColor("_Color", tint);
            if (dst.HasProperty("_BumpMap"))
            {
                if (normalTex != null)
                {
                    dst.SetTexture("_BumpMap", normalTex);
                }
                else
                {
                    Texture existingBump = dst.GetTexture("_BumpMap");
                    if (existingBump != null && !(existingBump is Texture2D)) dst.SetTexture("_BumpMap", null);
                }
                dst.SetTextureScale("_BumpMap", normScale);
                dst.SetTextureOffset("_BumpMap", normOffset);
            }
            if (dst.HasProperty("_BumpScale")) dst.SetFloat("_BumpScale", bumpScale);
            if (dst.HasProperty("_Glossiness")) dst.SetFloat("_Glossiness", Mathf.Clamp01(gloss));
            if (dst.HasProperty("_Metallic")) dst.SetFloat("_Metallic", Mathf.Clamp01(metallic));
            if (dst.HasProperty("_UseRoofOcclusion")) dst.SetFloat("_UseRoofOcclusion", 1.0f);

            if (preset == SnowMaterialPreset.FoliageCutout)
            {
                if (dst.HasProperty("_Cutoff")) dst.SetFloat("_Cutoff", Mathf.Clamp(cutoff, 0.05f, 0.95f));
            }
            else
            {
                if (dst.HasProperty("_UseTriplanar")) dst.SetFloat("_UseTriplanar", 1.0f);
                ApplySurfacePresetValues(dst, preset);
                BindDefaultSnowTextures(dst, overwriteExisting: true);
            }

            dst.enableInstancing = true;
            EditorUtility.SetDirty(dst);
            return dst;
        }

        private static void ApplySurfacePresetValues(Material dst, SnowMaterialPreset preset)
        {
            if (dst == null) return;
            if (preset == SnowMaterialPreset.FootprintGround)
            {
                if (dst.HasProperty("_SnowCoverage")) dst.SetFloat("_SnowCoverage", 1.30f);
                if (dst.HasProperty("_SnowThickness")) dst.SetFloat("_SnowThickness", 1.15f);
                if (dst.HasProperty("_SlopeCutoff")) dst.SetFloat("_SlopeCutoff", 0.24f);
                if (dst.HasProperty("_FootprintStrength")) dst.SetFloat("_FootprintStrength", 1.15f);
            }
            else if (preset == SnowMaterialPreset.WallMinimalSnow)
            {
                if (dst.HasProperty("_SnowCoverage")) dst.SetFloat("_SnowCoverage", 0.90f);
                if (dst.HasProperty("_SnowThickness")) dst.SetFloat("_SnowThickness", 0.80f);
                if (dst.HasProperty("_SlopeCutoff")) dst.SetFloat("_SlopeCutoff", 0.45f);
                if (dst.HasProperty("_FootprintStrength")) dst.SetFloat("_FootprintStrength", 0.0f);
            }
            else
            {
                if (dst.HasProperty("_SnowCoverage")) dst.SetFloat("_SnowCoverage", 1.05f);
                if (dst.HasProperty("_SnowThickness")) dst.SetFloat("_SnowThickness", 1.00f);
                if (dst.HasProperty("_SlopeCutoff")) dst.SetFloat("_SlopeCutoff", 0.28f);
                if (dst.HasProperty("_FootprintStrength")) dst.SetFloat("_FootprintStrength", 0.75f);
            }
        }

        private static Texture2D GetFirstTexWithPropName(Material m, out string matchedName, params string[] names)
        {
            matchedName = null;
            if (m == null || m.shader == null) return null;
            Shader sh = m.shader;
            for (int i = 0; i < names.Length; i++)
            {
                int propIdx = sh.FindPropertyIndex(names[i]);
                if (propIdx < 0) continue;
                if (sh.GetPropertyType(propIdx) != ShaderPropertyType.Texture) continue;
                if (sh.GetPropertyTextureDimension(propIdx) != TextureDimension.Tex2D) continue;
                Texture t = m.GetTexture(names[i]);
                if (t is Texture2D tex2D)
                {
                    matchedName = names[i];
                    return tex2D;
                }
            }
            return null;
        }

        private static void BindDefaultSnowTextures(Material mat, bool overwriteExisting = true)
        {
            if (mat == null) return;
            Texture2D maskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SnowMaskPath);
            Texture2D normTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SnowNormalPath);
            Texture2D powdTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SnowPowderPath);
            Texture2D glntTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SnowGlintPath);

            if (maskTex != null && mat.HasProperty("_SnowMaskTex") && (overwriteExisting || mat.GetTexture("_SnowMaskTex") == null))
                mat.SetTexture("_SnowMaskTex", maskTex);
            if (normTex != null && mat.HasProperty("_SnowNormalTex") && (overwriteExisting || mat.GetTexture("_SnowNormalTex") == null))
                mat.SetTexture("_SnowNormalTex", normTex);
            if (powdTex != null && mat.HasProperty("_SnowPowderNormalTex") && (overwriteExisting || mat.GetTexture("_SnowPowderNormalTex") == null))
                mat.SetTexture("_SnowPowderNormalTex", powdTex);
            if (glntTex != null && mat.HasProperty("_SnowGlintDictTex") && (overwriteExisting || mat.GetTexture("_SnowGlintDictTex") == null))
                mat.SetTexture("_SnowGlintDictTex", glntTex);
        }

        private static void EnsureAssetFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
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

        private static string SanitizeFileName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "Material";
            char[] invalid = Path.GetInvalidFileNameChars();
            char[] buf = raw.ToCharArray();
            for (int i = 0; i < buf.Length; i++)
            {
                if (Array.IndexOf(invalid, buf[i]) >= 0 || buf[i] == ' ')
                {
                    buf[i] = '_';
                }
            }
            return new string(buf);
        }
    }
}
#endif
