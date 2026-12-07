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

        private static readonly GUIContent[] ApplyModeItems =
        {
            new GUIContent("叠加积雪层（保留原 Shader）", "在物体表面生成共享网格的透明积雪叠加层，完整保留 lilToon / lilPBR / Poiyomi / 自定义 Shader，随时可一键移除。"),
            new GUIContent("转为积雪 PBR（替换 Shader）", "将 Standard / 普通 PBR 材质迁移为内置 VRCSnow/Surface/LitSnowSurface，零额外 DrawCall 且支持湿边压暗与凹凸压平。")
        };

        private static readonly GUIContent[] MaterialPresetItems =
        {
            new GUIContent("通用地面/屋顶", "适合路面、石台、木板与屋顶（VRCSnow/Surface/LitSnowSurface，含适中脚印与迎风挂雪）。"),
            new GUIContent("踩雪主干道", "更饱满的积雪覆盖与清晰脚印显影，适合庭院、广场与步行道路。"),
            new GUIContent("墙面/立柱", "抬高坡度阈值并关闭脚印，仅在砖棱/迎风面轻微挂霜，适合建筑外墙与柱子。"),
            new GUIContent("植物/树叶", "转为 VRCSnow/Foliage/LitSnowFoliage，保留镂空贴图并开启积雪负重下垂与寒风摇摆。")
        };

        private static readonly GUIContent[] ObjectPbrPresetItems =
        {
            new GUIContent("通用地面/屋顶", "均衡覆盖 + 适中脚印"),
            new GUIContent("踩雪主干道", "饱满覆盖 + 强脚印"),
            new GUIContent("墙面/立柱", "关闭脚印，仅砖棱轻挂雪")
        };

        private int _applyMode = 0; // 0 = Overlay, 1 = Convert PBR
        private bool _includeChildren = true;
        private bool _cloneOnConvert = true;
        private SnowMaterialPreset _objPbrPreset = SnowMaterialPreset.GeneralSurface;
        private Material _overlayMaterial;

        // Material-first workflow
        private Material _manualDropMaterial;
        private SnowMaterialPreset _matPreset = SnowMaterialPreset.GeneralSurface;
        private bool _cloneSelectedMaterials = false;

        private string _lastFeedback;
        private VRCSnowEditorUI.StatusKind _lastFeedbackKind = VRCSnowEditorUI.StatusKind.Ok;

        public void DrawGUI()
        {
            if (_overlayMaterial == null)
            {
                _overlayMaterial = AssetDatabase.LoadAssetAtPath<Material>(DefaultOverlayMatPath);
            }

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
                EditorGUILayout.LabelField(_lastFeedback, VRCSnowEditorUI.GetStatusStyle(_lastFeedbackKind));
                EditorGUILayout.EndVertical();
            }
        }

        // =========================================================================
        // Section 1: 1-Click Add Snow to Selected Material(s) (Beginner-Friendly!)
        // =========================================================================
        private void DrawQuickMaterialSnowSection()
        {
            if (!VRCSnowEditorUI.DrawSectionHeader("QuickMatSnow", "一、一键给选中材质赋予雪地效果", true))
            {
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(
                "在 Project 窗口选中材质球（.mat）或文件夹，或直接把材质拖入下方槽位，一键切换雪地 Shader、保留原贴图/法线/UV 并补全 4 张雪效贴图。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            _manualDropMaterial = (Material)EditorGUILayout.ObjectField(
                new GUIContent("拖入材质（可选）", "可直接把任意 .mat 材质球拖到这里；留空时自动读取你在 Project 窗口选中的所有材质球或文件夹。"),
                _manualDropMaterial, typeof(Material), false);
            if (_manualDropMaterial != null && GUILayout.Button("清空", EditorStyles.miniButton, GUILayout.Width(42f)))
            {
                _manualDropMaterial = null;
            }
            EditorGUILayout.EndHorizontal();

            List<Material> targetMats = CollectTargetMaterialsForSnow(_manualDropMaterial, out int missingTexCount, out bool hasCustomToon, out int readOnlyCount);
            List<MeshRenderer> sceneUsers = FindSceneRenderersUsingMaterials(targetMats);

            EditorGUILayout.Space(2f);
            string matSummary;
            if (targetMats.Count > 0)
            {
                string srcTag = _manualDropMaterial != null ? "指定材质" : "已选材质";
                matSummary = $"{srcTag}：{targetMats.Count} 个";
                if (sceneUsers.Count > 0) matSummary += $"（当前场景 {sceneUsers.Count} 个物体正在使用）";
                if (missingTexCount > 0) matSummary += $"，{missingTexCount} 个缺少雪效贴图";
            }
            else
            {
                matSummary = "请在 Project 窗口点击 .mat 材质球 / 文件夹，或直接拖入上方槽位（也可右键材质 → VRCSnow）";
            }
            EditorGUILayout.LabelField(matSummary, VRCSnowEditorUI.MiniMutedStyle);

            if (readOnlyCount > 0)
            {
                EditorGUILayout.LabelField(
                    $"提示：其中 {readOnlyCount} 个为模型内嵌/只读材质，执行时将自动克隆为独立雪地材质并替换当前场景引用。",
                    VRCSnowEditorUI.MiniMutedStyle);
            }

            if (hasCustomToon)
            {
                EditorGUILayout.Space(2f);
                EditorGUILayout.LabelField(
                    "检测到 lilToon / Poiyomi / 卡通 Shader：直接转换会改为 PBR 积雪；若想保留原画风，请点下方「叠加积雪层」。",
                    VRCSnowEditorUI.GetStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
            }

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("雪地类型", "根据材质用途自动配置积雪覆盖、坡度截止、脚印或树叶负重参数。"));
            int clickedPreset = VRCSnowEditorUI.DrawSegmentedButtons((int)_matPreset, MaterialPresetItems, 20f);
            if (clickedPreset >= 0)
            {
                _matPreset = (SnowMaterialPreset)clickedPreset;
            }
            EditorGUILayout.EndHorizontal();

            _cloneSelectedMaterials = EditorGUILayout.Toggle(
                new GUIContent("克隆备份（不改原材质）", "开启后会在 Materials/Converted/ 生成新材质并自动替换当前场景引用；关闭则直接原地升级原材质（Ctrl+Z 可撤回）。"),
                _cloneSelectedMaterials);

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(targetMats.Count == 0))
            {
                string presetTag = GetPresetLabel(_matPreset);
                if (GUILayout.Button($"一键赋予{presetTag}（{targetMats.Count} 个材质）", GUILayout.Height(26f)))
                {
                    int changed = ConvertMaterialAssetsToSnow(
                        targetMats, _matPreset, _cloneSelectedMaterials,
                        out int repairedCount, out int clonedCount, out int replacedSceneRenderers);

                    if (changed > 0 || repairedCount > 0)
                    {
                        List<string> parts = new List<string>();
                        if (changed > 0) parts.Add($"已升级 {changed} 个材质为{presetTag}");
                        if (repairedCount > 0) parts.Add($"补全 {repairedCount} 个材质雪效贴图");
                        if (clonedCount > 0) parts.Add($"克隆 {clonedCount} 份至 Converted");
                        if (replacedSceneRenderers > 0) parts.Add($"已替换场景 {replacedSceneRenderers} 个物体引用");
                        SetFeedback(string.Join("，", parts) + "（Ctrl+Z 可撤回）。", VRCSnowEditorUI.StatusKind.Ok);
                    }
                    else
                    {
                        SetFeedback("未找到可升级的材质（可能已是对应积雪材质且贴图完整）。", VRCSnowEditorUI.StatusKind.Warning);
                    }
                }
            }

            if (sceneUsers.Count > 0 || missingTexCount > 0)
            {
                EditorGUILayout.Space(2f);
                EditorGUILayout.BeginHorizontal();
                if (sceneUsers.Count > 0)
                {
                    if (GUILayout.Button(
                        new GUIContent($"为使用此材质的场景物体叠加积雪层 ({sceneUsers.Count})", "不修改原材质，为当前场景里所有用到这些材质的物体自动添加透明积雪叠加层（保留 lilToon / 自定义 Shader）。"),
                        EditorStyles.miniButton, GUILayout.Height(20f)))
                    {
                        int applied = ApplyOverlayToTargets(sceneUsers, _overlayMaterial);
                        if (applied > 0)
                        {
                            SetFeedback($"已为当前场景中使用所选材质的 {applied} 个物体叠加积雪层（保留原 Shader）。", VRCSnowEditorUI.StatusKind.Ok);
                        }
                    }
                }
                if (missingTexCount > 0)
                {
                    if (GUILayout.Button(
                        new GUIContent($"补全雪效贴图 ({missingTexCount})", "为已切换为 VRCSnow 的材质自动填齐 4 张公用雪效贴图。"),
                        EditorStyles.miniButton, GUILayout.Width(104f), GUILayout.Height(20f)))
                    {
                        int fixedCount = RepairMissingSnowTextures(targetMats);
                        SetFeedback($"已为 {fixedCount} 个材质补全缺失的雪效贴图。", VRCSnowEditorUI.StatusKind.Ok);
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
            if (!VRCSnowEditorUI.DrawSectionHeader("QuickApplySnow", "二、一键为选中场景物体 / 地形赋予积雪", true))
            {
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            _includeChildren = EditorGUILayout.Toggle(
                new GUIContent("包含选中物体的子物体", "勾选后只需选中整栋建筑、街道或地形父节点，即可批量为旗下所有网格处理。"),
                _includeChildren);

            List<Terrain> selectedTerrains = CollectSelectedTerrains(_includeChildren);
            List<Terrain> unconfiguredSceneTerrains = FindNonSnowSceneTerrains();
            if (selectedTerrains.Count > 0 || unconfiguredSceneTerrains.Count > 0)
            {
                DrawTerrainQuickSnowStrip(selectedTerrains, unconfiguredSceneTerrains);
                EditorGUILayout.Space(4f);
            }

            List<MeshRenderer> targets = CollectSelectedTargetMeshRenderers(_includeChildren, out int existingOverlays, out int skinnedCount, out bool hasCustomToon);

            string selSummary;
            if (targets.Count > 0)
            {
                selSummary = $"已选可用网格：{targets.Count} 个" + (existingOverlays > 0 ? $"（其中 {existingOverlays} 个已有叠加层）" : "");
            }
            else if (selectedTerrains.Count > 0)
            {
                selSummary = $"当前选中了 {selectedTerrains.Count} 个 Unity 地形（请点上方「一键开启地形积雪」，已刷地形贴图将完整保留）";
            }
            else
            {
                selSummary = "请先在 Hierarchy 或 Scene 中选中地面、建筑、屋顶或 Unity Terrain 物体";
            }
            EditorGUILayout.LabelField(selSummary, VRCSnowEditorUI.MiniMutedStyle);

            if (skinnedCount > 0)
            {
                EditorGUILayout.LabelField($"提示：已跳过 {skinnedCount} 个 SkinnedMeshRenderer（骨骼蒙皮网格建议手动配置材质）。", VRCSnowEditorUI.MiniMutedStyle);
            }

            EditorGUILayout.Space(4f);
            int clickedMode = VRCSnowEditorUI.DrawSegmentedButtons(_applyMode, ApplyModeItems, 22f);
            if (clickedMode >= 0)
            {
                _applyMode = clickedMode;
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
            VRCSnowEditorUI.DrawSubHeader("Unity 地形（Terrain）一键积雪");
            EditorGUILayout.LabelField(
                "地形刷的是贴图层（Terrain Layers）而非材质球；点击下方按钮会自动将地形整体材质设为 M_VRCSnow_SnowTerrain 并关闭 Draw Instanced，已刷好的草地/泥土/石子贴图 100% 原样保留，立即获得动态积雪、1 米深雪抬升与踩雪脚印。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            if (maxLayers > 4)
            {
                EditorGUILayout.LabelField(
                    $"提示：检测到地形包含 {maxLayers} 层贴图，前 4 层享受完整动态积雪与脚印（6/16 采样器安全），第 5 层起自动按默认 AddPass 兼容。",
                    VRCSnowEditorUI.MiniMutedStyle);
            }

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            string scopeTag = selectedTerrains.Count > 0 ? $"选中地形 ({actionTargets.Count})" : $"场景未配置地形 ({actionTargets.Count})";
            if (GUILayout.Button(
                new GUIContent($"一键开启地形积雪 · {scopeTag}", "将地形 Material Template 绑定为 M_VRCSnow_SnowTerrain、补全 4 张雪效贴图并关闭 Draw Instanced，不破坏任何已刷地形贴图。"),
                GUILayout.Height(24f)))
            {
                int applied = ApplySnowToTerrains(actionTargets);
                if (applied > 0)
                {
                    SetFeedback($"已为 {applied} 个 Unity 地形开启积雪与踩雪脚印（已刷好的地形贴图全部保留，Ctrl+Z 可撤回）。", VRCSnowEditorUI.StatusKind.Ok);
                }
                else
                {
                    SetFeedback("未找到 VRCSnow/Terrain/LitSnowTerrain Shader，请检查插件完整导入。", VRCSnowEditorUI.StatusKind.Error);
                }
            }

            if (snowCount > 0)
            {
                if (GUILayout.Button(
                    new GUIContent("选中材质调参", "在 Project 中定位并选中 M_VRCSnow_SnowTerrain，方便微调积雪覆盖、星闪与脚印深度。"),
                    EditorStyles.miniButtonLeft, GUILayout.Width(82f), GUILayout.Height(24f)))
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
                    }
                }
                if (GUILayout.Button(
                    new GUIContent("恢复默认", "清除地形自定义材质，恢复 Unity 默认地形材质（Ctrl+Z 可撤回）。"),
                    EditorStyles.miniButtonRight, GUILayout.Width(60f), GUILayout.Height(24f)))
                {
                    int restored = RestoreDefaultTerrainMaterial(actionTargets);
                    SetFeedback($"已将 {restored} 个地形恢复为默认地形材质。", VRCSnowEditorUI.StatusKind.Ok);
                }
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void DrawOverlayModePanel(List<MeshRenderer> targets)
        {
            EditorGUILayout.LabelField(
                "在选中物体下生成共享网格的透明积雪叠加层（Layer 1，不投射阴影、不自遮挡），原 lilToon / lilPBR / Poiyomi / 自定义 Shader 保持不动，晴天或屋顶下自动消失。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            _overlayMaterial = (Material)EditorGUILayout.ObjectField(
                new GUIContent("叠加层材质", "默认使用 M_VRCSnow_SnowOverlay；如需为某栋屋顶单独调雪厚，可点右侧复制独立材质。"),
                _overlayMaterial, typeof(Material), false);
            if (GUILayout.Button(new GUIContent("复制独立材质", "在 Materials/CustomOverlays/ 下新建一份独立叠加材质，互不干扰。"), EditorStyles.miniButton, GUILayout.Width(86f)))
            {
                Material dup = DuplicateOverlayMaterial(_overlayMaterial);
                if (dup != null)
                {
                    _overlayMaterial = dup;
                    EditorGUIUtility.PingObject(dup);
                    SetFeedback($"已新建独立积雪叠加材质：{dup.name}", VRCSnowEditorUI.StatusKind.Ok);
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(targets.Count == 0))
            {
                if (GUILayout.Button($"一键叠加积雪层（{targets.Count} 个物体）", GUILayout.Height(26f)))
                {
                    int applied = ApplyOverlayToTargets(targets, _overlayMaterial);
                    if (applied > 0)
                    {
                        SetFeedback($"已为 {applied} 个物体叠加/更新积雪层（保留原 Shader，Ctrl+Z 可撤回）。", VRCSnowEditorUI.StatusKind.Ok);
                    }
                    else
                    {
                        SetFeedback("未找到有效叠加材质，请确认 VRCSnow/Overlay/SnowAccumOverlay Shader 存在。", VRCSnowEditorUI.StatusKind.Error);
                    }
                }
            }

            List<GameObject> removableOverlays = CollectSelectedOverlays(_includeChildren);
            EditorGUILayout.Space(2f);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(removableOverlays.Count == 0))
            {
                if (GUILayout.Button($"选中叠加层 ({removableOverlays.Count})", EditorStyles.miniButtonLeft, GUILayout.Height(20f)))
                {
                    Selection.objects = removableOverlays.ToArray();
                }
                if (GUILayout.Button($"移除积雪叠加层 ({removableOverlays.Count})", EditorStyles.miniButtonRight, GUILayout.Height(20f)))
                {
                    int removed = RemoveGeneratedChildren(removableOverlays, "Remove VRCSnow Overlay");
                    SetFeedback($"已移除 {removed} 个积雪叠加层（原物体与材质未受影响）。", VRCSnowEditorUI.StatusKind.Ok);
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawConvertPbrModePanel(List<MeshRenderer> targets, bool hasCustomToon)
        {
            EditorGUILayout.LabelField(
                "自动迁移 Standard / PBR 材质的基础贴图、颜色、UV 缩放、法线、金属度与光滑度至 VRCSnow/Surface/LitSnowSurface，并补齐 4 张雪效贴图（零额外 DrawCall）。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            if (hasCustomToon)
            {
                EditorGUILayout.Space(2f);
                EditorGUILayout.LabelField(
                    "检测到选中物体包含卡通或第三方 Shader（如 lilToon / Poiyomi），建议切回「叠加积雪层」以保留原渲染风格。",
                    VRCSnowEditorUI.GetStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
            }

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("转换预设", "按建筑部位自动设置覆盖与脚印强度。"));
            int pIdx = Mathf.Clamp((int)_objPbrPreset, 0, ObjectPbrPresetItems.Length - 1);
            int nextP = VRCSnowEditorUI.DrawSegmentedButtons(pIdx, ObjectPbrPresetItems, 20f);
            if (nextP >= 0) _objPbrPreset = (SnowMaterialPreset)nextP;
            EditorGUILayout.EndHorizontal();

            _cloneOnConvert = EditorGUILayout.Toggle(
                new GUIContent("克隆新材质（保护原材质）", "在 Assets/VRCSnowSystem/Materials/Converted/ 生成新材质球，不破坏原始材质资产。"),
                _cloneOnConvert);

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(targets.Count == 0))
            {
                if (GUILayout.Button($"一键转为积雪 PBR（{targets.Count} 个物体）", GUILayout.Height(26f)))
                {
                    int matCount = ConvertTargetsToLitSnowSurface(targets, _objPbrPreset, _cloneOnConvert, out int skippedAlreadySnow);
                    if (matCount > 0)
                    {
                        string extra = skippedAlreadySnow > 0 ? $"，另有 {skippedAlreadySnow} 个已是 VRCSnow 材质已跳过" : "";
                        SetFeedback($"已转换 {matCount} 个材质为 LitSnowSurface{extra}。", VRCSnowEditorUI.StatusKind.Ok);
                    }
                    else if (skippedAlreadySnow > 0)
                    {
                        SetFeedback($"所选物体的 {skippedAlreadySnow} 个材质均已是 VRCSnow 材质，无需重复转换。", VRCSnowEditorUI.StatusKind.Warning);
                    }
                    else
                    {
                        SetFeedback("未找到可转换的材质，或缺少 VRCSnow/Surface/LitSnowSurface Shader。", VRCSnowEditorUI.StatusKind.Error);
                    }
                }
            }
        }

        // =========================================================================
        // Section 3: Where Snow Accumulates vs. Where Snow Is Blocked!
        // =========================================================================
        private void DrawSnowRegionControlSection(VRCSnowWeatherController ctrl)
        {
            if (!VRCSnowEditorUI.DrawSectionHeader("QuickNoSnow", "三、设置哪里积雪 / 哪里不积雪（防雪区与局部规则）", true))
            {
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            if (ctrl != null && !ctrl.useOverheadOcclusion)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("注意：主控的「屋顶实时防漏雪」当前已关闭，防雪空气墙暂不生效。", VRCSnowEditorUI.GetStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
                if (GUILayout.Button("立即开启", EditorStyles.miniButton, GUILayout.Width(64f)))
                {
                    VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "Enable VRCSnow Overhead Occlusion", c => c.useOverheadOcclusion = true);
                    SetFeedback("已开启屋顶与防雪空气墙遮挡。", VRCSnowEditorUI.StatusKind.Ok);
                }
                EditorGUILayout.EndHorizontal();
                VRCSnowEditorUI.DrawDivider();
            }

            // 3A. Unlimited-Count Indoor No-Snow Air-Walls
            VRCSnowEditorUI.DrawSubHeader("1. 室内 / 区域禁雪（防雪空气墙，不限数量）");
            EditorGUILayout.LabelField(
                "选中房间、走廊或挑檐后点下方按钮，自动按包围盒尺寸包裹生成；挡住下方落雪与积雪、零阴影无碰撞体，进入 VRChat 后 100% 隐形。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            List<GameObject> blockers = FindSceneNoSnowBlockers();
            EditorGUILayout.Space(2f);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"场景已有防雪空气墙：{blockers.Count} 个", VRCSnowEditorUI.MiniMutedStyle);
            GUILayout.FlexibleSpace();

            bool showBl = VRCSnowSceneViewPreview.ShowBlockersInEditor;
            bool nextShowBl = GUILayout.Toggle(
                showBl,
                new GUIContent("视口显示", "仅控制 Scene 视口中空气墙半透明青蓝线框的可见性（游戏与 VRChat 内始终隐形）。"),
                EditorStyles.miniButtonLeft, GUILayout.Width(62f));
            if (nextShowBl != showBl)
            {
                VRCSnowSceneViewPreview.ShowBlockersInEditor = nextShowBl;
            }

            using (new EditorGUI.DisabledScope(blockers.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("选中全部", "在 Hierarchy 中选中场景里所有的防雪空气墙。"), EditorStyles.miniButtonRight, GUILayout.Width(62f)))
                {
                    Selection.objects = blockers.ToArray();
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("添加方形防雪空气墙", "若已选中建筑/房间/地板则自动按包围盒尺寸包裹创建，否则创建在当前视角前方。"), GUILayout.Height(25f)))
            {
                GameObject created = CreateNoSnowZone(false);
                if (created != null)
                {
                    SetFeedback($"已创建方形防雪空气墙「{created.name}」，可自由拖动、旋转或缩放。", VRCSnowEditorUI.StatusKind.Ok);
                }
            }
            if (GUILayout.Button(new GUIContent("添加圆柱防雪区", "适合圆形凉亭、穹顶或弧形大厅室内防雪。"), GUILayout.Width(108f), GUILayout.Height(25f)))
            {
                GameObject created = CreateNoSnowZone(true);
                if (created != null)
                {
                    SetFeedback($"已创建圆柱防雪区「{created.name}」，可自由缩放与旋转。", VRCSnowEditorUI.StatusKind.Ok);
                }
            }
            EditorGUILayout.EndHorizontal();

            // 3B. Transparent Glass Roof / Skylight 1:1 Exact-Mesh Blocker
            VRCSnowEditorUI.DrawDivider(5f);
            VRCSnowEditorUI.DrawSubHeader("2. 透明玻璃屋顶 / 天窗 / 单面弧顶一键封顶");
            EditorGUILayout.LabelField(
                "透明玻璃（Queue ≥ 2501 / ZWrite Off）默认不写入深度图会导致室内漏雪；贴合原网格生成隐形防漏层可 1:1 密封任意曲面玻璃顶且完全透光、无阴影。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            List<MeshRenderer> unsealedGlass = FindUnsealedTransparentRoofs();
            if (unsealedGlass.Count > 0)
            {
                EditorGUILayout.Space(2f);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(
                    $"检测到 {unsealedGlass.Count} 个未封顶的透明屋顶（如 {unsealedGlass[0].gameObject.name}）",
                    VRCSnowEditorUI.GetStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
                if (GUILayout.Button("选中", EditorStyles.miniButtonLeft, GUILayout.Width(42f)))
                {
                    GameObject[] gos = new GameObject[unsealedGlass.Count];
                    for (int k = 0; k < unsealedGlass.Count; k++) gos[k] = unsealedGlass[k].gameObject;
                    Selection.objects = gos;
                }
                if (GUILayout.Button("一键封顶", EditorStyles.miniButtonRight, GUILayout.Width(64f)))
                {
                    int sealedCount = ApplyGlassRoofBlockerToTargets(unsealedGlass);
                    SetFeedback($"已为 {sealedCount} 个透明屋顶生成 1:1 贴合防雪封顶（完全隐形、无阴影、Ctrl+Z 可撤回）。", VRCSnowEditorUI.StatusKind.Ok);
                }
                EditorGUILayout.EndHorizontal();
            }

            List<MeshRenderer> selTargets = CollectSelectedTargetMeshRenderers(_includeChildren, out _, out _, out _);
            List<GameObject> selRoofBlockers = CollectSelectedRoofBlockers(_includeChildren);
            EditorGUILayout.Space(3f);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(selTargets.Count == 0))
            {
                if (GUILayout.Button(
                    new GUIContent($"贴合选中屋顶网格防漏雪 ({selTargets.Count})", "为当前选中的透明玻璃顶、天窗、弧顶或单面天花板生成 1:1 同形隐形防雪层，无需手动缩放方块。"),
                    GUILayout.Height(22f)))
                {
                    int sealedCount = ApplyGlassRoofBlockerToTargets(selTargets);
                    SetFeedback($"已为选中的 {sealedCount} 个屋顶网格生成 1:1 贴合防雪封顶（Ctrl+Z 可撤回）。", VRCSnowEditorUI.StatusKind.Ok);
                }
            }
            using (new EditorGUI.DisabledScope(selRoofBlockers.Count == 0))
            {
                if (GUILayout.Button(
                    new GUIContent($"移除 ({selRoofBlockers.Count})", "移除选中物体下的贴合防雪层子物体。"),
                    GUILayout.Width(72f), GUILayout.Height(22f)))
                {
                    int removed = RemoveGeneratedChildren(selRoofBlockers, "Remove VRCSnow Glass Roof Blocker");
                    VRCSnowSceneViewPreview.MarkDirty();
                    SetFeedback($"已移除 {removed} 个屋顶贴合防雪层。", VRCSnowEditorUI.StatusKind.Ok);
                }
            }
            EditorGUILayout.EndHorizontal();

            // 3C. Per-Object Snow Rule Override (No Snow / Follow Roof / Force Snow Ignore Roof)
            VRCSnowEditorUI.DrawDivider(5f);
            VRCSnowEditorUI.DrawSubHeader("3. 单物体积雪开关（指定某件道具/建筑积雪或不积雪）");
            EditorGUILayout.LabelField(
                "选中任意道具、雕塑或建筑部位，可一键关闭它的积雪（自动克隆隔离材质不误伤其他物体）、恢复随屋顶防雪，或强制无视屋顶积雪。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUILayout.Space(3f);
            using (new EditorGUI.DisabledScope(selTargets.Count == 0))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent($"设为禁止积雪 ({selTargets.Count})", "移除叠加层或将所选物体的雪地材质覆盖率置 0（若材质被其他未选物体共用会自动克隆隔离）。"), EditorStyles.miniButtonLeft, GUILayout.Height(22f)))
                {
                    int n = SetObjectsSnowRule(selTargets, SnowObjectRule.BlockSnow, _overlayMaterial);
                    SetFeedback($"已将 {n} 个选中物体设为「禁止积雪」（Ctrl+Z 可撤回）。", VRCSnowEditorUI.StatusKind.Ok);
                }
                if (GUILayout.Button(new GUIContent("允许积雪 (随屋顶)", "恢复积雪覆盖并开启屋顶与防雪空气墙自动遮挡；若原物体尚无雪效则自动叠加积雪层。"), EditorStyles.miniButtonMid, GUILayout.Height(22f)))
                {
                    int n = SetObjectsSnowRule(selTargets, SnowObjectRule.AllowFollowRoof, _overlayMaterial);
                    SetFeedback($"已为 {n} 个选中物体启用「允许积雪（随屋顶遮挡）」。", VRCSnowEditorUI.StatusKind.Ok);
                }
                if (GUILayout.Button(new GUIContent("强制积雪 (无视屋顶)", "忽略上方屋顶遮挡强制积雪，适合室内冰雪装饰或半遮挡门廊积雪。"), EditorStyles.miniButtonRight, GUILayout.Height(22f)))
                {
                    int n = SetObjectsSnowRule(selTargets, SnowObjectRule.ForceIgnoreRoof, _overlayMaterial);
                    SetFeedback($"已将 {n} 个选中物体设为「强制积雪（无视屋顶遮挡）」。", VRCSnowEditorUI.StatusKind.Ok);
                }
                EditorGUILayout.EndHorizontal();
            }

            // 3D. Soft-Edge Local 3D Melt / Exclusion Mask Zones (Fireplaces, Campfires, Hot Springs)
            VRCSnowEditorUI.DrawDivider(5f);
            VRCSnowEditorUI.DrawSubHeader("4. 局部软边融雪盒（壁炉 / 篝火 / 温泉，最多 4 个）");
            EditorGUILayout.LabelField(
                "可在露天雪地里自然融出带羽化边缘的无雪无冰圈（同时屏蔽落雪）；若先选中篝火/暖炉再点新建，会自动按包围盒居中生成。",
                VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUILayout.Space(3f);
            if (GUILayout.Button("新建 3D 融雪排除盒并自动绑定主控", GUILayout.Height(23f)))
            {
                GameObject zoneGO = CreateAndBindMaskZone(ctrl);
                if (zoneGO != null)
                {
                    SetFeedback($"已新建 3D 融雪排除盒「{zoneGO.name}」，调整 Box Size 与 Edge Falloff 即可控制融雪羽化圈。", VRCSnowEditorUI.StatusKind.Ok);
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
                    }
                    if (GUILayout.Button("解绑", EditorStyles.miniButtonRight, GUILayout.Width(42f)))
                    {
                        UnbindMaskZoneSlot(ctrl, i);
                        SetFeedback($"已解绑 3D 融雪盒槽位 {i}。", VRCSnowEditorUI.StatusKind.Ok);
                        GUIUtility.ExitGUI();
                    }
                    EditorGUILayout.EndHorizontal();
                }
            }

            EditorGUILayout.Space(2f);
            if (VRCSnowEditorUI.DrawSubFoldout("NoSnowTips", "使用说明：什么时候用空气墙 vs 3D 融雪盒 vs 单物体开关？", false))
            {
                EditorGUILayout.LabelField(
                    "• 整栋房屋室内 / 走廊 / 凉亭 / 透明玻璃顶不积雪 → 用「防雪空气墙」或「透明屋顶一键封顶」（不限数量，性能几乎为零，同时挡空中雪花与地表积雪）。\n" +
                    "• 露天篝火 / 壁炉 / 温泉周围融出一个自然柔和的无雪圈 → 用「3D 融雪排除盒」（带自然羽化边界，最多 4 个）。\n" +
                    "• 单个室外物体（如木椅、雕塑、标识牌）不想积雪，或室内冰雕想强制积雪 → 用「单物体积雪开关」。\n" +
                    "• 普通实心屋顶自带自动遮挡，无需手动放空气墙；只有透明玻璃顶/单面顶才需封顶。",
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

        [MenuItem("GameObject/VRCSnow/防雪空气墙 (方形 No-Snow Box)", false, 10)]
        public static void MenuCreateNoSnowBox(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            CreateNoSnowZone(false);
        }

        [MenuItem("GameObject/VRCSnow/圆柱防雪区 (圆形 No-Snow Cylinder)", false, 11)]
        public static void MenuCreateNoSnowCylinder(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            CreateNoSnowZone(true);
        }

        [MenuItem("GameObject/VRCSnow/一键叠加积雪层 (保留原 Shader)", false, 12)]
        public static void MenuApplyOverlayToSelection(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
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

        [MenuItem("GameObject/VRCSnow/一键转为积雪 PBR 材质", false, 13)]
        public static void MenuConvertObjectsToSnowPbr(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            List<MeshRenderer> targets = CollectSelectedTargetMeshRenderers(true, out _, out _, out _);
            List<Terrain> terrains = CollectSelectedTerrains(true);
            if (targets.Count == 0 && terrains.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 转为积雪 PBR", "请先在 Hierarchy 或 Scene 中选中包含 MeshRenderer 或 Terrain 的物体。", "知道了");
                return;
            }
            int matCount = ConvertTargetsToLitSnowSurface(targets, SnowMaterialPreset.GeneralSurface, true, out int skipped);
            int terCount = ApplySnowToTerrains(terrains);
            Debug.Log($"[VRCSnow] Converted {matCount} material(s) (skipped={skipped}) and {terCount} terrain(s) to VRCSnow.");
        }

        [MenuItem("GameObject/VRCSnow/透明屋顶防漏雪封顶 (贴合原网格)", false, 14)]
        public static void MenuSealGlassRoofSelection(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            List<MeshRenderer> targets = CollectSelectedTargetMeshRenderers(true, out _, out _, out _);
            if (targets.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 透明屋顶防漏雪封顶", "请先在 Hierarchy 或 Scene 中选中玻璃屋顶、天窗或单面天花板网格。", "知道了");
                return;
            }
            int sealedCount = ApplyGlassRoofBlockerToTargets(targets);
            Debug.Log($"[VRCSnow] Sealed {sealedCount} roof mesh(es) with exact-fit NoSnowBlocker.");
        }

        [MenuItem("GameObject/VRCSnow/设为禁止积雪 (清除所选物体积雪)", false, 15)]
        public static void MenuBlockSnowOnSelection(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
            List<MeshRenderer> targets = CollectSelectedTargetMeshRenderers(true, out _, out _, out _);
            if (targets.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 禁止积雪", "请先选中需要禁止积雪的物体。", "知道了");
                return;
            }
            int n = SetObjectsSnowRule(targets, SnowObjectRule.BlockSnow, AssetDatabase.LoadAssetAtPath<Material>(DefaultOverlayMatPath));
            Debug.Log($"[VRCSnow] Set {n} object(s) to BlockSnow.");
        }

        [MenuItem("GameObject/VRCSnow/一键开启地形积雪 (保留已刷贴图)", false, 16)]
        public static void MenuApplySnowTerrainSelection(MenuCommand menuCommand)
        {
            if (IsDuplicateMultiSelectInvocation(menuCommand)) return;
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

        [MenuItem("CONTEXT/Terrain/VRCSnow: 一键开启地形积雪 (保留已刷贴图)", false, 300)]
        public static void MenuContextTerrainSnow(MenuCommand cmd)
        {
            Terrain t = cmd.context as Terrain;
            if (t == null) return;
            int applied = ApplySnowToTerrains(new List<Terrain> { t });
            Debug.Log($"[VRCSnow] Enabled LitSnowTerrain on Terrain '{t.name}' (applied={applied}).");
        }

        // --- Project Window Right-Click Material Context Menus (Assets/VRCSnow/...) ---
        [MenuItem("Assets/VRCSnow/一键赋予积雪材质 (原地升级)", false, 2000)]
        public static void MenuAssetsConvertMaterialsInPlace()
        {
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            if (mats.Count == 0)
            {
                EditorUtility.DisplayDialog("VRCSnow 材质积雪化", "请先在 Project 窗口选中至少一个材质球（.mat）或包含材质的文件夹。", "知道了");
                return;
            }
            int changed = ConvertMaterialAssetsToSnow(mats, SnowMaterialPreset.GeneralSurface, false, out int repaired, out int cloned, out int replaced);
            Debug.Log($"[VRCSnow] Material 1-click snow done: upgraded={changed}, repaired={repaired}, autoCloned={cloned}, sceneSwapped={replaced}.");
        }

        [MenuItem("Assets/VRCSnow/一键赋予积雪材质 (原地升级)", true, 2000)]
        private static bool ValidateAssetsHasMaterials()
        {
            return CollectTargetMaterialsForSnow(null, out _, out _, out _).Count > 0;
        }

        [MenuItem("Assets/VRCSnow/克隆为积雪材质 (保护原材质并替换当前场景)", false, 2001)]
        public static void MenuAssetsConvertMaterialsCloned()
        {
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            if (mats.Count == 0) return;
            int changed = ConvertMaterialAssetsToSnow(mats, SnowMaterialPreset.GeneralSurface, true, out int repaired, out int cloned, out int replaced);
            Debug.Log($"[VRCSnow] Material cloned snow done: upgraded={changed}, repaired={repaired}, cloned={cloned}, sceneSwapped={replaced}.");
        }

        [MenuItem("Assets/VRCSnow/克隆为积雪材质 (保护原材质并替换当前场景)", true, 2001)]
        private static bool ValidateAssetsHasMaterialsClone() => ValidateAssetsHasMaterials();

        [MenuItem("Assets/VRCSnow/为场景中使用此材质的物体叠加积雪层 (保留原 Shader)", false, 2002)]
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

        [MenuItem("Assets/VRCSnow/为场景中使用此材质的物体叠加积雪层 (保留原 Shader)", true, 2002)]
        private static bool ValidateAssetsOverlaySceneUsers() => ValidateAssetsHasMaterials();

        [MenuItem("Assets/VRCSnow/转为积雪树叶 (LitSnowFoliage)", false, 2003)]
        public static void MenuAssetsConvertFoliage()
        {
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            if (mats.Count == 0) return;
            int changed = ConvertMaterialAssetsToSnow(mats, SnowMaterialPreset.FoliageCutout, false, out int repaired, out int cloned, out int replaced);
            Debug.Log($"[VRCSnow] Converted {changed} material(s) to LitSnowFoliage (repaired={repaired}, cloned={cloned}, sceneSwapped={replaced}).");
        }

        [MenuItem("Assets/VRCSnow/转为积雪树叶 (LitSnowFoliage)", true, 2003)]
        private static bool ValidateAssetsConvertFoliage() => ValidateAssetsHasMaterials();

        [MenuItem("Assets/VRCSnow/补全缺失的雪效贴图", false, 2004)]
        public static void MenuAssetsRepairSnowTextures()
        {
            List<Material> mats = CollectTargetMaterialsForSnow(null, out _, out _, out _);
            int fixedCount = RepairMissingSnowTextures(mats);
            Debug.Log($"[VRCSnow] Repaired missing snow textures on {fixedCount} material(s).");
        }

        [MenuItem("Assets/VRCSnow/补全缺失的雪效贴图", true, 2004)]
        private static bool ValidateAssetsRepairSnowTextures()
        {
            CollectTargetMaterialsForSnow(null, out int missingTex, out _, out _);
            return missingTex > 0;
        }

        // --- Inspector Material Header Context Menus ---
        [MenuItem("CONTEXT/Material/VRCSnow: 一键赋予积雪材质 (LitSnowSurface)", false, 300)]
        public static void MenuContextMaterialConvertSnow(MenuCommand cmd)
        {
            Material mat = cmd.context as Material;
            if (mat == null || IsSystemNonSurfaceVRCSnowMaterial(mat)) return;
            int changed = ConvertMaterialAssetsToSnow(new List<Material> { mat }, SnowMaterialPreset.GeneralSurface, false, out int repaired, out int cloned, out int replaced);
            Debug.Log($"[VRCSnow] Inspector Material snow done on '{mat.name}': upgraded={changed}, repaired={repaired}, autoCloned={cloned}, sceneSwapped={replaced}.");
        }

        [MenuItem("CONTEXT/Material/VRCSnow: 转为积雪树叶 (LitSnowFoliage)", false, 301)]
        public static void MenuContextMaterialConvertFoliage(MenuCommand cmd)
        {
            Material mat = cmd.context as Material;
            if (mat == null || IsSystemNonSurfaceVRCSnowMaterial(mat)) return;
            int changed = ConvertMaterialAssetsToSnow(new List<Material> { mat }, SnowMaterialPreset.FoliageCutout, false, out int repaired, out int cloned, out int replaced);
            Debug.Log($"[VRCSnow] Inspector Material foliage done on '{mat.name}': upgraded={changed}, repaired={repaired}, autoCloned={cloned}, sceneSwapped={replaced}.");
        }

        [MenuItem("CONTEXT/Material/VRCSnow: 补全缺失的雪效贴图", false, 302)]
        public static void MenuContextMaterialRepairTextures(MenuCommand cmd)
        {
            Material mat = cmd.context as Material;
            if (mat == null) return;
            int fixedCount = RepairMissingSnowTextures(new List<Material> { mat });
            Debug.Log($"[VRCSnow] Inspector Material repair on '{mat.name}': fixed={fixedCount}.");
        }

        private static bool IsDuplicateMultiSelectInvocation(MenuCommand menuCommand)
        {
            return menuCommand != null && menuCommand.context != null && Selection.activeObject != menuCommand.context;
        }

        /// <summary>
        /// Checks whether a VRCSnowWeatherController has valid, active OverheadOcclusionCamera & RT_VRCSnow_HeightDepth bindings.
        /// (Aligned with RainSystem-XinYu v1.4.2 self-healing diagnostics.)
        /// </summary>
        public static bool IsWeatherRigOcclusionHealthy(VRCSnowWeatherController ctrl, out string diagnostic)
        {
            diagnostic = null;
            if (ctrl == null) { diagnostic = "场景未找到雪天主控。"; return false; }
            if (ctrl.occlusionDepthCamera == null)
            {
                diagnostic = "缺少顶视深度相机（OcclusionDepthCamera）引用，所有屋顶与防雪空气墙都会漏雪。";
                return false;
            }
            if (!ctrl.occlusionDepthCamera.gameObject.activeInHierarchy)
            {
                diagnostic = "子物体 OverheadOcclusionCamera 被禁用，屋顶防漏雪无法工作。";
                return false;
            }
            if (ctrl.occlusionDepthTexture == null)
            {
                diagnostic = "缺少深度贴图（RT_VRCSnow_HeightDepth）引用，所有屋顶与防雪空气墙都会漏雪。";
                return false;
            }
            if (ctrl.occlusionDepthCamera.targetTexture != ctrl.occlusionDepthTexture)
            {
                diagnostic = "OverheadOcclusionCamera 的 Target Texture 与主控引用不一致，点击一键修复即可同步。";
                return false;
            }
            if (!ctrl.useOverheadOcclusion)
            {
                diagnostic = "主控的「屋顶实时防漏雪」开关当前处于关闭状态，室内将会漏雪。";
                return false;
            }
            return true;
        }

        /// <summary>
        /// One-click self-repair for VRCSnowWeatherController occlusion camera & RenderTexture bindings
        /// (recovers or recreates OverheadOcclusionCamera and 2048x2048 RT_VRCSnow_HeightDepth, syncs Udon proxy, and refreshes SceneView!).
        /// </summary>
        public static bool AutoRepairWeatherRigOcclusion(VRCSnowWeatherController ctrl)
        {
            if (ctrl == null) return false;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Auto-Repair VRCSnow Overhead Occlusion");

            // 1. Recover or recreate OverheadOcclusionCamera
            Camera occCam = ctrl.occlusionDepthCamera;
            if (occCam == null)
            {
                Transform camT = ctrl.transform.Find("OverheadOcclusionCamera");
                if (camT != null) occCam = camT.GetComponent<Camera>();
                if (occCam == null) occCam = ctrl.GetComponentInChildren<Camera>(true);
            }
            int excludedLayers = (1 << 1) | (1 << 2) | (1 << 4) | (1 << 5) | (1 << 9) | (1 << 10)
                               | (1 << 12) | (1 << 13) | (1 << 14) | (1 << 15) | (1 << 16) | (1 << 18) | (1 << 19);
            if (occCam == null)
            {
                GameObject camGO = new GameObject("OverheadOcclusionCamera");
                camGO.transform.SetParent(ctrl.transform, false);
                camGO.transform.localPosition = new Vector3(0f, 36f, 0f);
                camGO.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                occCam = camGO.AddComponent<Camera>();
                occCam.orthographic = true;
                occCam.orthographicSize = Mathf.Max(8f, ctrl.occlusionOrthoSize > 1f ? ctrl.occlusionOrthoSize : 48f);
                occCam.nearClipPlane = 0.5f;
                occCam.farClipPlane = 140f;
                occCam.clearFlags = CameraClearFlags.Depth;
                occCam.cullingMask = ~excludedLayers;
                occCam.stereoTargetEye = StereoTargetEyeMask.None;
                occCam.allowHDR = false;
                occCam.allowMSAA = false;
                occCam.useOcclusionCulling = false;
                occCam.depth = -100f;
                occCam.enabled = false;
                Undo.RegisterCreatedObjectUndo(camGO, "Recreate OverheadOcclusionCamera");
            }
            else if (!occCam.gameObject.activeSelf)
            {
                Undo.RecordObject(occCam.gameObject, "Activate OverheadOcclusionCamera");
                occCam.gameObject.SetActive(true);
            }

            // 2. Recover or recreate 2048x2048 RT_VRCSnow_HeightDepth.renderTexture
            RenderTexture occRT = ctrl.occlusionDepthTexture;
            if (occRT == null && occCam.targetTexture != null) occRT = occCam.targetTexture;
            if (occRT == null) occRT = AssetDatabase.LoadAssetAtPath<RenderTexture>(HeightDepthRTPath);
            if (occRT == null)
            {
                EnsureAssetFolder(VRCSnowAssetBuilder.TexDir);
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

            Undo.RecordObject(occCam, "Bind OverheadOcclusionCamera TargetTexture");
            occCam.targetTexture = occRT;
            occCam.orthographic = true;
            occCam.aspect = 1.0f;
            occCam.depth = -100f;
            occCam.clearFlags = CameraClearFlags.Depth;
            occCam.cullingMask &= ~excludedLayers;
            occCam.stereoTargetEye = StereoTargetEyeMask.None;
            occCam.enabled = false;
            EditorUtility.SetDirty(occCam);

            if (ctrl.volumetricSnowFogRenderer != null && ctrl.volumetricSnowFogRenderer.lightProbeUsage != LightProbeUsage.Off)
            {
                Undo.RecordObject(ctrl.volumetricSnowFogRenderer, "Disable VolumetricSnowFog LightProbeUsage");
                ctrl.volumetricSnowFogRenderer.lightProbeUsage = LightProbeUsage.Off;
                EditorUtility.SetDirty(ctrl.volumetricSnowFogRenderer);
            }

            VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "Repair VRCSnowWeatherController Occlusion Refs", c =>
            {
                c.occlusionDepthCamera = occCam;
                c.occlusionDepthTexture = occRT;
                c.useOverheadOcclusion = true;
                if (c.occlusionOrthoSize < 4f) c.occlusionOrthoSize = 48f;
                if (c.occlusionResolution < 64) c.occlusionResolution = 2048;
            });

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
                || name.IndexOf("lake", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool HasHorizontalOrSlopedRoofGeometry(MeshRenderer mr, Mesh mesh)
        {
            Bounds b = mr.bounds;
            if (b.size.x < 0.45f || b.size.z < 0.45f || (b.size.x * b.size.z) < 0.55f)
            {
                return false;
            }
            if (mesh != null && mesh.isReadable)
            {
                Vector3[] norms = mesh.normals;
                if (norms != null && norms.Length > 0)
                {
                    int step = Mathf.Max(1, norms.Length / 64);
                    int slopedHits = 0;
                    int checkedCount = 0;
                    for (int i = 0; i < norms.Length; i += step)
                    {
                        Vector3 wn = mr.transform.TransformDirection(norms[i]);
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
            }
            return b.size.y <= Mathf.Max(b.size.x, b.size.z) * 1.15f;
        }

        /// <summary>
        /// Scans the open scene for horizontal or sloped transparent glass roofs/skylights (Queue >= 2501 / RenderType=Transparent)
        /// that are NOT yet covered by a VRCSnow NoSnowBlocker.
        /// </summary>
        public static List<MeshRenderer> FindUnsealedTransparentRoofs()
        {
            List<MeshRenderer> result = new List<MeshRenderer>();

            List<Bounds> existingBlockerBounds = new List<Bounds>();
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>(false))
            {
                if (r == null || !r.enabled || r.hideFlags != HideFlags.None) continue;
                Material m = r.sharedMaterial;
                if (m != null && m.shader != null && m.shader.name == NoSnowShaderName)
                {
                    existingBlockerBounds.Add(r.bounds);
                }
            }

            foreach (MeshRenderer mr in UnityEngine.Object.FindObjectsOfType<MeshRenderer>(false))
            {
                if (mr == null || !mr.enabled || !mr.gameObject.scene.IsValid() || mr.hideFlags != HideFlags.None) continue;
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
                    string rt = m.GetTag("RenderType", false, "");
                    if (m.renderQueue >= 2501 || rt.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasTransparentMat = true;
                    }
                }
                if (!hasTransparentMat || skipMat) continue;

                if (!HasHorizontalOrSlopedRoofGeometry(mr, mf.sharedMesh)) continue;
                if (FindDirectRoofBlockerChild(mr.transform) != null) continue;

                Bounds gb = mr.bounds;
                bool coveredByZone = false;
                for (int bIdx = 0; bIdx < existingBlockerBounds.Count; bIdx++)
                {
                    Bounds bb = existingBlockerBounds[bIdx];
                    if (gb.center.x >= bb.min.x - 0.15f && gb.center.x <= bb.max.x + 0.15f &&
                        gb.center.z >= bb.min.z - 0.15f && gb.center.z <= bb.max.z + 0.15f &&
                        bb.max.y >= gb.min.y - 0.35f)
                    {
                        coveredByZone = true;
                        break;
                    }
                }
                if (coveredByZone) continue;

                result.Add(mr);
            }

            return result;
        }

        public static int ApplyGlassRoofBlockerToTargets(List<MeshRenderer> targets)
        {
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
                Transform existingTr = FindDirectRoofBlockerChild(srcMr.transform);
                GameObject blGO;
                if (existingTr != null)
                {
                    blGO = existingTr.gameObject;
                    Undo.RecordObject(blGO, "Update VRCSnow Glass Roof Blocker");
                    if (!blGO.activeSelf) blGO.SetActive(true);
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
                blMr.shadowCastingMode = ShadowCastingMode.Off;
                blMr.receiveShadows = false;
                blMr.lightProbeUsage = LightProbeUsage.Off;
                blMr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                blMr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

                EditorUtility.SetDirty(blGO);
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
            if (targets == null || targets.Count == 0) return 0;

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
                        Undo.RecordObject(mr, "Assign No-Snow Material");
                        mr.sharedMaterials = mats;
                        EditorUtility.SetDirty(mr);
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
                        Undo.RecordObject(mr, "Assign Snow Rule Material");
                        mr.sharedMaterials = mats;
                        EditorUtility.SetDirty(mr);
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
                            ApplyOverlayToTargets(new List<MeshRenderer> { mr }, targetOvMat);
                            handledThis = true;
                        }
                    }
                }

                if (handledThis) affected++;
            }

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
            if (terrains == null || terrains.Count == 0) return 0;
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
            SceneView.RepaintAll();
            return count;
        }

        public static int ApplySnowToTerrains(List<Terrain> terrains)
        {
            if (terrains == null || terrains.Count == 0) return 0;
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

        private static Transform FindDirectRoofBlockerChild(Transform parent)
        {
            if (parent == null) return null;
            for (int c = 0; c < parent.childCount; c++)
            {
                Transform ch = parent.GetChild(c);
                if (ch == null) continue;
                if (ch.name.EndsWith(RoofBlockerSuffix, StringComparison.Ordinal)) return ch;
                Renderer r = ch.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null
                    && r.sharedMaterial.shader.name == NoSnowShaderName)
                {
                    return ch;
                }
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

        public static int ApplyOverlayToTargets(List<MeshRenderer> targets, Material overlayMat)
        {
            Material mat = EnsureDefaultOverlayMaterial(overlayMat);
            if (mat == null || targets == null || targets.Count == 0) return 0;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply VRCSnow Overlay");

            int count = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                MeshRenderer srcMr = targets[i];
                if (srcMr == null) continue;
                MeshFilter srcMf = srcMr.GetComponent<MeshFilter>();
                if (srcMf == null || srcMf.sharedMesh == null) continue;

                string childName = srcMr.gameObject.name + OverlaySuffix;
                Transform existingTr = FindDirectOverlayChild(srcMr.transform);
                GameObject ovGO;
                if (existingTr != null)
                {
                    ovGO = existingTr.gameObject;
                    Undo.RecordObject(ovGO, "Update VRCSnow Overlay");
                    if (!ovGO.activeSelf) ovGO.SetActive(true);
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
                ovMr.shadowCastingMode = ShadowCastingMode.Off;
                ovMr.receiveShadows = false;
                ovMr.lightProbeUsage = srcMr.lightProbeUsage;
                ovMr.reflectionProbeUsage = srcMr.reflectionProbeUsage;
                ovMr.probeAnchor = srcMr.probeAnchor;

                EditorUtility.SetDirty(ovGO);
                count++;
            }

            Undo.CollapseUndoOperations(undoGroup);
            SceneView.RepaintAll();
            return count;
        }

        private static void RemoveSingleGeneratedChild(GameObject ov)
        {
            if (ov == null) return;
            if (PrefabUtility.IsPartOfPrefabInstance(ov) && !PrefabUtility.IsAddedGameObjectOverride(ov))
            {
                Undo.RecordObject(ov, "Disable Prefab VRCSnow Child");
                ov.SetActive(false);
                Debug.LogWarning($"[VRCSnow] '{ov.name}' belongs to a source Prefab and cannot be destroyed directly; disabled it instead.");
            }
            else
            {
                Undo.DestroyObjectImmediate(ov);
            }
        }

        private static int RemoveGeneratedChildren(List<GameObject> objs, string undoLabel)
        {
            if (objs == null || objs.Count == 0) return 0;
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
            out int skippedAlreadySnow)
        {
            skippedAlreadySnow = 0;
            Shader snowShader = Shader.Find(SnowSurfaceShaderName);
            if (snowShader == null || targets == null || targets.Count == 0) return 0;

            if (cloneMaterials) EnsureAssetFolder(ConvertedMatDir);

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Convert Materials to VRCSnow LitSnowSurface");

            Dictionary<Material, Material> convertedMap = new Dictionary<Material, Material>();
            HashSet<Material> skippedSet = new HashSet<Material>();

            for (int i = 0; i < targets.Count; i++)
            {
                MeshRenderer mr = targets[i];
                if (mr == null) continue;
                Material[] mats = mr.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool rendererDirty = false;
                for (int s = 0; s < mats.Length; s++)
                {
                    Material orig = mats[s];
                    if (orig == null) continue;

                    if (orig.shader != null && orig.shader.name.StartsWith("VRCSnow/", StringComparison.Ordinal))
                    {
                        if (skippedSet.Add(orig)) skippedAlreadySnow++;
                        continue;
                    }

                    if (!convertedMap.TryGetValue(orig, out Material dst))
                    {
                        dst = MigrateSingleMaterialToSnow(orig, snowShader, preset, cloneMaterials, out _);
                        convertedMap[orig] = dst;
                    }

                    if (dst != null && mats[s] != dst)
                    {
                        mats[s] = dst;
                        rendererDirty = true;
                    }
                }

                if (rendererDirty)
                {
                    Undo.RecordObject(mr, "Assign Converted VRCSnow Materials");
                    mr.sharedMaterials = mats;
                    EditorUtility.SetDirty(mr);
                }
            }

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
            if (materials == null || materials.Count == 0) return 0;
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
            repairedCount = 0;
            clonedCount = 0;
            replacedSceneRenderers = 0;

            string targetShaderName = (preset == SnowMaterialPreset.FoliageCutout) ? SnowFoliageShaderName : SnowSurfaceShaderName;
            Shader targetShader = Shader.Find(targetShaderName);
            if (targetShader == null || materials == null || materials.Count == 0) return 0;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add VRCSnow to Selected Materials");

            Dictionary<Material, Material> clonedSwapMap = new Dictionary<Material, Material>();
            Material lastCloned = null;
            int upgradedCount = 0;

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

                // Already on target shader: repair missing textures & apply selected surface preset cleanly!
                if (orig.shader != null && orig.shader.name == targetShaderName)
                {
                    bool modified = false;
                    if (HasMissingSnowTextures(orig))
                    {
                        Undo.RecordObject(orig, "Repair VRCSnow Material Textures");
                        BindDefaultSnowTextures(orig, overwriteExisting: false);
                        orig.enableInstancing = true;
                        repairedCount++;
                        modified = true;
                    }
                    if (preset != SnowMaterialPreset.FoliageCutout)
                    {
                        Undo.RecordObject(orig, "Apply VRCSnow Surface Preset");
                        ApplySurfacePresetValues(orig, preset);
                        upgradedCount++;
                        modified = true;
                    }
                    if (modified) EditorUtility.SetDirty(orig);
                    continue;
                }

                Material dst = MigrateSingleMaterialToSnow(orig, targetShader, preset, cloneMaterials, out bool didClone);
                if (dst != null)
                {
                    upgradedCount++;
                    if (didClone)
                    {
                        clonedCount++;
                        lastCloned = dst;
                        clonedSwapMap[orig] = dst;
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
                    for (int s = 0; s < mats.Length; s++)
                    {
                        if (mats[s] != null && clonedSwapMap.TryGetValue(mats[s], out Material swapped))
                        {
                            mats[s] = swapped;
                            dirty = true;
                        }
                    }
                    if (dirty)
                    {
                        Undo.RecordObject(r, "Replace Scene Material with Cloned VRCSnow Material");
                        r.sharedMaterials = mats;
                        EditorUtility.SetDirty(r);
                        replacedSceneRenderers++;
                    }
                }
            }

            if (upgradedCount > 0 || repairedCount > 0)
            {
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undoGroup);
                if (lastCloned != null) EditorGUIUtility.PingObject(lastCloned);
                VRCSnowSceneViewPreview.MarkDirty();
                SceneView.RepaintAll();
            }

            return upgradedCount;
        }

        private static Material MigrateSingleMaterialToSnow(
            Material orig,
            Shader targetShader,
            SnowMaterialPreset preset,
            bool cloneMaterials,
            out bool didClone)
        {
            didClone = false;
            if (orig == null || targetShader == null) return null;

            Texture albedo = GetFirstTex(orig, "_MainTex", "_BaseMap", "_Albedo", "_Diffuse");
            Vector2 texScale = Vector2.one;
            Vector2 texOffset = Vector2.zero;
            if (orig.HasProperty("_MainTex"))
            {
                texScale = orig.GetTextureScale("_MainTex");
                texOffset = orig.GetTextureOffset("_MainTex");
            }
            else if (orig.HasProperty("_BaseMap"))
            {
                texScale = orig.GetTextureScale("_BaseMap");
                texOffset = orig.GetTextureOffset("_BaseMap");
            }

            Color tint = Color.white;
            if (orig.HasProperty("_Color")) tint = orig.GetColor("_Color");
            else if (orig.HasProperty("_BaseColor")) tint = orig.GetColor("_BaseColor");
            else if (orig.HasProperty("_TintColor")) tint = orig.GetColor("_TintColor");

            Texture normalTex = GetFirstTex(orig, "_BumpMap", "_NormalMap", "_MainNormalMap");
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
                Undo.RecordObject(orig, "Convert Material to VRCSnow");
                orig.shader = targetShader;
                dst = orig;
            }

            if (albedo != null && dst.HasProperty("_MainTex")) dst.SetTexture("_MainTex", albedo);
            if (dst.HasProperty("_MainTex"))
            {
                dst.SetTextureScale("_MainTex", texScale);
                dst.SetTextureOffset("_MainTex", texOffset);
            }
            if (dst.HasProperty("_Color")) dst.SetColor("_Color", tint);
            if (normalTex != null && dst.HasProperty("_BumpMap")) dst.SetTexture("_BumpMap", normalTex);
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

        private static Texture GetFirstTex(Material m, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                if (m.HasProperty(names[i]))
                {
                    Texture t = m.GetTexture(names[i]);
                    if (t != null) return t;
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
