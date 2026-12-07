#if UNITY_EDITOR
using System.Collections.Generic;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Unified native-Unity control studio for VRCSnowSystem v1.0:
    /// Weather & Look presets, Batch Snow Surface tuning & Mask Zones, and World Validator / Exporter.
    /// </summary>
    public class VRCSnowControlPanelWindow : EditorWindow
    {
        private static readonly string[] TabTitles = { "天气与画面", "快速接入", "屋檐冰凌拉线", "体检与导出" };
        private static readonly string[] QualityLabels = { "极致 (Ultra)", "均衡 (Balanced)", "VR 轻量 (Lite)" };
        private static readonly string[] CloudSkyLabels = { "独立运行", "驱动 CloudSky", "跟随 CloudSky" };

        private int _activeTab;
        private Vector2 _scroll;
        private readonly VRCSnowQuickSetupDrawer _quickSetup = new VRCSnowQuickSetupDrawer();
        private readonly VRCSnowValidatorDrawer _validator = new VRCSnowValidatorDrawer();
        private readonly VRCSnowEaveIcicleDrawer _eaveIcicleDrawer = new VRCSnowEaveIcicleDrawer();

        [MenuItem("Tools/VRCSnow/控制面板", false, 10)]
        public static void OpenWindow()
        {
            OpenTab(0);
        }

        public static void OpenTab(int tabIndex)
        {
            VRCSnowControlPanelWindow w = GetWindow<VRCSnowControlPanelWindow>("VRCSnow 控制面板");
            w.minSize = new Vector2(460f, 560f);
            w._activeTab = Mathf.Clamp(tabIndex, 0, TabTitles.Length - 1);
            w.Show();
        }

        private void OnEnable()
        {
            SceneView.duringSceneGui += HandleSceneGUI;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= HandleSceneGUI;
            _eaveIcicleDrawer.CancelPickMode();
        }

        private void OnSelectionChange()
        {
            Repaint();
        }

        private void HandleSceneGUI(SceneView sv)
        {
            if (_activeTab == 2)
            {
                _eaveIcicleDrawer.OnSceneGUI(sv, this);
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(4f);
            int nextTab = GUILayout.Toolbar(_activeTab, TabTitles, GUILayout.Height(24f));
            if (nextTab != _activeTab)
            {
                if (_activeTab == 2) _eaveIcicleDrawer.CancelPickMode();
                _activeTab = nextTab;
                SceneView.RepaintAll();
            }

            VRCSnowWeatherController headerCtrl = VRCSnowSceneViewPreview.GetCachedController();
            if (headerCtrl != null && !VRCSnowQuickSetupDrawer.IsWeatherRigOcclusionHealthy(headerCtrl, out string occErr))
            {
                EditorGUILayout.Space(3f);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(occErr, VRCSnowEditorUI.GetStatusStyle(VRCSnowEditorUI.StatusKind.Error));
                if (GUILayout.Button("一键修复", EditorStyles.miniButton, GUILayout.Width(68f), GUILayout.Height(20f)))
                {
                    VRCSnowQuickSetupDrawer.AutoRepairWeatherRigOcclusion(headerCtrl);
                    if (_activeTab == 3) _validator.RunScan();
                    Repaint();
                }
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.Space(4f);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (_activeTab == 0) DrawWeatherTab();
            else if (_activeTab == 1) DrawMaterialsAndMasksTab();
            else if (_activeTab == 2) _eaveIcicleDrawer.DrawGUI();
            else _validator.DrawGUI();
            EditorGUILayout.EndScrollView();
        }

        private void DrawWeatherTab()
        {
            VRCSnowWeatherController ctrl = VRCSnowSceneViewPreview.GetCachedController();
            if (ctrl == null)
            {
                EditorGUILayout.HelpBox("当前场景中尚未找到 VRCSnowWeatherRig。请先切到「体检与导出」一键生成并拖入主控。", MessageType.Warning);
                if (GUILayout.Button("一键生成资产并拖入场景主控", GUILayout.Height(26f)))
                {
                    VRCSnowAssetBuilder.BuildAllCoreAssets(false);
                    GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.RigPrefabPath);
                    if (pf != null)
                    {
                        GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(pf);
                        inst.transform.position = Vector3.zero;
                        Undo.RegisterCreatedObjectUndo(inst, "Add VRCSnowWeatherRig");
                        Selection.activeGameObject = inst;
                    }
                }
                if (GUILayout.Button("一键打开灰盒测试场景（首次自动搭建）", GUILayout.Height(26f)))
                {
                    VRCSnowTestSceneBuilder.OpenOrCreateTestScene(false);
                }
                return;
            }

            // 1. Quick Preset Strip (EasySnow 5 Presets + Clear + Post-Storm Sunny)
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("快捷天气预设（编辑态与运行态实时生效）", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("晴朗融雪")) VRCSnowEditorPresets.ApplyClearPresetMenu();
            if (GUILayout.Button("雪后放晴")) VRCSnowEditorPresets.ApplyClearSnowyPresetMenu();
            if (GUILayout.Button("微雪")) VRCSnowEditorPresets.ApplyLightPresetMenu();
            if (GUILayout.Button("阵雪")) VRCSnowEditorPresets.ApplyFlurriesPresetMenu();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("大雪")) VRCSnowEditorPresets.ApplyHeavyPresetMenu();
            if (GUILayout.Button("暴风雪")) VRCSnowEditorPresets.ApplyBlizzardPresetMenu();
            if (GUILayout.Button("雪雾")) VRCSnowEditorPresets.ApplyFoggyPresetMenu();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("本地画质:", GUILayout.Width(58f));
            int newQ = GUILayout.Toolbar(ctrl.qualityTier, QualityLabels);
            if (newQ != ctrl.qualityTier)
            {
                VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "VRCSnow Quality Tier", c => c.qualityTier = newQ);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            bool nextLive = EditorGUILayout.ToggleLeft("Scene 视图实时预览", VRCSnowSceneViewPreview.LivePreviewEnabled, GUILayout.Width(140f));
            if (nextLive != VRCSnowSceneViewPreview.LivePreviewEnabled) VRCSnowSceneViewPreview.LivePreviewEnabled = nextLive;
            bool nextHud = EditorGUILayout.ToggleLeft("左下角快捷条", VRCSnowSceneViewPreview.QuickHudVisible, GUILayout.Width(100f));
            if (nextHud != VRCSnowSceneViewPreview.QuickHudVisible) VRCSnowSceneViewPreview.QuickHudVisible = nextHud;
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("打开测试场景", EditorStyles.miniButton, GUILayout.Width(88f)))
            {
                VRCSnowTestSceneBuilder.OpenOrCreateTestScene(false);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();

            // 2. Core Snowfall & Wind Controls
            EditorGUI.BeginChangeCheck();
            if (!Application.isPlaying)
            {
                Undo.RecordObject(ctrl, "Edit VRCSnow Weather");
            }

            if (VRCSnowEditorUI.DrawSectionHeader("PanelWeather", "基础降雪、积雪与风场（支持右侧手输超大值）", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                ctrl.targetSnowIntensity = EditorGUILayout.Slider("空中降雪强度", ctrl.targetSnowIntensity, 0f, 1f);
                ctrl.snowDensityMultiplier = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("降雪密度倍率 (0.2~6.0 暴风雪)", "拖滑块处于日常 0.2~6.0x；右侧数字框可手输至 12.0x 极端暴风雪。"),
                    ctrl.snowDensityMultiplier, 0.2f, 6.0f, 0.1f, 12.0f);
                ctrl.targetDriftIntensity = EditorGUILayout.Slider("贴地吹雪强度", ctrl.targetDriftIntensity, 0f, 1f);
                ctrl.targetWindVelocity = EditorGUILayout.Vector3Field("风向与风速 (m/s)", ctrl.targetWindVelocity);
                ctrl.targetTurbulence = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("湍流紊乱度", "滑块 0~2；右侧可手输至 6.0。"),
                    ctrl.targetTurbulence, 0f, 2f, 0f, 6.0f);
                VRCSnowEditorUI.DrawDivider();
                ctrl.autoAccumulateFromSnowfall = EditorGUILayout.Toggle("随降雪自动积雪/融雪", ctrl.autoAccumulateFromSnowfall);
                if (!ctrl.autoAccumulateFromSnowfall)
                {
                    ctrl.manualSnowAccumulation = EditorGUILayout.Slider("手动锁定积雪量", ctrl.manualSnowAccumulation, 0f, 1f);
                }
                ctrl.windBuildupWeight = EditorGUILayout.Slider("迎风面积雪权重", ctrl.windBuildupWeight, 0f, 1f);
                ctrl.globalSnowCoverage = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("全局积雪覆盖率 (斑驳 ↔ 铺满)", "滑块 0~2；右侧可手输至 4.0。"),
                    ctrl.globalSnowCoverage, 0f, 2f, 0f, 4.0f);
                ctrl.globalSnowThickness = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("全局积雪厚度 (薄霜 ↔ 厚雪)", "滑块 0~2；右侧可手输至 4.0。"),
                    ctrl.globalSnowThickness, 0f, 2f, 0f, 4.0f);
                ctrl.deepSnowDepthMeters = EditorGUILayout.Slider("特厚物理深雪 (0 ~ 1.0 米)", ctrl.deepSnowDepthMeters, 0f, 1.0f);
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label("深雪行走模式", GUILayout.Width(82f));
                ctrl.deepSnowWalkMode = GUILayout.Toolbar(ctrl.deepSnowWalkMode, new[] { "趟雪埋腿开深沟", "踩在厚雪顶上" });
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("薄霜轻覆", EditorStyles.miniButtonLeft))
                {
                    if (ctrl.autoAccumulateFromSnowfall && ctrl.targetSnowIntensity < 0.05f) { ctrl.autoAccumulateFromSnowfall = false; ctrl.manualSnowAccumulation = 0.72f; }
                    ctrl.globalSnowCoverage = 0.70f;
                    ctrl.globalSnowThickness = 0.40f;
                    ctrl.deepSnowDepthMeters = 0.0f;
                }
                if (GUILayout.Button("斑驳石板", EditorStyles.miniButtonMid))
                {
                    if (ctrl.autoAccumulateFromSnowfall && ctrl.targetSnowIntensity < 0.05f) { ctrl.autoAccumulateFromSnowfall = false; ctrl.manualSnowAccumulation = 0.85f; }
                    ctrl.globalSnowCoverage = 1.00f;
                    ctrl.globalSnowThickness = 0.80f;
                    ctrl.deepSnowDepthMeters = 0.0f;
                }
                if (GUILayout.Button("100% 铺满", EditorStyles.miniButtonMid))
                {
                    if (ctrl.autoAccumulateFromSnowfall && ctrl.targetSnowIntensity < 0.05f) { ctrl.autoAccumulateFromSnowfall = false; ctrl.manualSnowAccumulation = 0.92f; }
                    ctrl.globalSnowCoverage = 1.80f;
                    ctrl.globalSnowThickness = 1.55f;
                    ctrl.deepSnowDepthMeters = 0.0f;
                }
                if (GUILayout.Button("1 米特厚深雪", EditorStyles.miniButtonRight))
                {
                    if (ctrl.autoAccumulateFromSnowfall && ctrl.targetSnowIntensity < 0.05f) { ctrl.autoAccumulateFromSnowfall = false; ctrl.manualSnowAccumulation = 0.96f; }
                    ctrl.globalSnowCoverage = 1.88f;
                    ctrl.globalSnowThickness = 1.85f;
                    ctrl.deepSnowDepthMeters = 1.0f;
                }
                EditorGUILayout.EndHorizontal();
                ctrl.globalGlimmerIntensity = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("全局微晶星闪", "滑块 0~2；右侧可手输至 6.0。"),
                    ctrl.globalGlimmerIntensity, 0f, 2f, 0f, 6.0f);
                ctrl.globalBreakupContrast = EditorGUILayout.Slider("全局雪边破型", ctrl.globalBreakupContrast, 0f, 1f);
                VRCSnowEditorUI.DrawDivider();
                ctrl.enableFootprints = EditorGUILayout.Toggle("启用角色实时踩雪脚印", ctrl.enableFootprints);
                if (ctrl.enableFootprints)
                {
                    ctrl.footprintSpanMeters = EditorGUILayout.Slider("脚印高精度覆盖范围 (m)", ctrl.footprintSpanMeters, 8f, 32f);
                    ctrl.footprintRadiusMeters = EditorGUILayout.Slider("单只鞋印半宽 (m)", ctrl.footprintRadiusMeters, 0.06f, 0.22f);
                    ctrl.footprintRefillRate = EditorGUILayout.Slider("落雪缓慢回填速率", ctrl.footprintRefillRate, 0.001f, 0.08f);
                }
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("PanelSky", "色调、防漏雪与 CloudSky 联动", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                ctrl.targetSkyAmbientTint = EditorGUILayout.ColorField("环境冷暖色调", ctrl.targetSkyAmbientTint);
                ctrl.targetSubsurfaceBoost = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("冰蓝背光增益", "滑块 0~3；右侧可手输至 6.0。"),
                    ctrl.targetSubsurfaceBoost, 0f, 3f, 0f, 6.0f);
                ctrl.useOverheadOcclusion = EditorGUILayout.Toggle("启用屋顶实时防漏雪", ctrl.useOverheadOcclusion);
                ctrl.occlusionOrthoSize = EditorGUILayout.Slider("防漏雪覆盖半径 (m)", ctrl.occlusionOrthoSize, 8f, 96f);
                ctrl.lockOcclusionToWorldCenter = EditorGUILayout.Toggle("锁定世界中心（远距不漏雪）", ctrl.lockOcclusionToWorldCenter);
                if (ctrl.lockOcclusionToWorldCenter)
                {
                    ctrl.worldOcclusionCenter = EditorGUILayout.Vector3Field("防雪锁定世界中心", ctrl.worldOcclusionCenter);
                }
                ctrl.cloudSkySyncMode = EditorGUILayout.Popup("CloudSky 联动模式", ctrl.cloudSkySyncMode, CloudSkyLabels);
                ctrl.driveCloudSkySnowChannel = EditorGUILayout.Toggle("写入 _WeatherPrecip.y", ctrl.driveCloudSkySnowChannel);
                ctrl.syncWeatherOverNetwork = EditorGUILayout.Toggle("全房间多人按需同步", ctrl.syncWeatherOverNetwork);
                EditorGUILayout.EndVertical();
            }

            if (EditorGUI.EndChangeCheck())
            {
                if (Application.isPlaying)
                {
                    VRCSnowEditorPresets.SyncProxyToRunningUdon(ctrl);
                }
                else
                {
                    EditorUtility.SetDirty(ctrl);
                    UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
                    VRCSnowSceneViewPreview.MarkDirty();
                    SceneView.RepaintAll();
                }
            }

            // 2b. First-Screen Direct Atmosphere & Dark-Scene Restraint Strip
            DrawFirstScreenAtmosQuickStrip();

            // 3. Direct Atmosphere Material Tuning
            DrawMaterialQuickSection("PanelGpuSnow", "主力 GPU 循环雪盒材质 (GpuSnowVolume)", VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_GpuSnowVolume.mat",
                new[] { "_FallSpeed", "_FlutterAmplitude", "_TurbulenceStrength", "_FlakeSizeMax", "_MotionStretch", "_GlimmerIntensity", "_ShadowVisibility" },
                new[] { "基础下落速 (m/s)", "空气飘摇幅度 (m)", "3D 湍流扰动", "最大雪花尺寸 (m)", "暴雪速度拉伸", "空中雪晶微闪", "暗部飘雪克制 (夜景防自发光)" });

            DrawMaterialQuickSection("PanelParallax", "6 层远景视差雪幕材质 (ParallaxSnowShells)", VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_ParallaxSnowShells.mat",
                new[] { "_ShellDensity", "_FallSpeed", "_WindShearScale", "_GustBreakup", "_LightResponse", "_ShadowVisibility" },
                new[] { "远景雪幕密度", "远景下落速度", "风切斜向拉伸", "3D 阵风雪波破型", "天空与局部光响应", "暗部飘雪克制 (夜景防自发光)" });

            DrawMaterialQuickSection("PanelFog", "3D Raymarch 体积雪雾与贴地吹雪 (VolumetricSnowFog)", VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_VolumetricSnowFog.mat",
                new[] { "_FogDensity", "_GroundDriftDensity", "_GroundDriftHeight", "_GroundDriftSpeed", "_PointLightHaloStrength", "_LocalLightTintStrength", "_IndoorSuppress" },
                new[] { "高空体积雪雾密度", "3D 贴地吹雪密度", "贴地吹雪层高度 (m)", "贴地吹雪风速", "路灯/聚光灯 3D 体积光晕", "VRCLV / 局部场景光染色", "室内抑雾比例" },
                ctrl.qualityTier >= 2 ? "当前为 VR 轻量档，3D 体积雪雾已自动关闭以保帧率；切回「均衡」或「极致」即可预览以下滑块。" : null);

            DrawFrostedWindowQuickSection();
        }

        private static void DrawFrostedWindowQuickSection()
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_FrostedWindow.mat");
            if (mat == null) return;

            if (VRCSnowEditorUI.DrawSectionHeader("PanelFrostGlass", "高清自然结冰玻璃窗材质 (2048px 无裂纹零闪烁)", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                EditorGUILayout.LabelField("一键结冰玻璃预设：", EditorStyles.miniBoldLabel);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("清透薄冰", EditorStyles.miniButtonLeft))
                {
                    ApplyIceWindowPreset(mat, 0.68f, 0.55f, 0.40f, 0.009f, 0.0028f, 0.09f, 0.014f);
                }
                if (GUILayout.Button("高清自然结冰 (推荐)", EditorStyles.miniButtonMid))
                {
                    ApplyIceWindowPreset(mat, 0.90f, 0.88f, 0.65f, 0.0135f, 0.0062f, 0.16f, 0.024f);
                }
                if (GUILayout.Button("极寒厚冰雾", EditorStyles.miniButtonRight))
                {
                    ApplyIceWindowPreset(mat, 1.08f, 1.15f, 0.92f, 0.017f, 0.0125f, 0.30f, 0.042f);
                }
                EditorGUILayout.EndHorizontal();
                VRCSnowEditorUI.DrawDivider();

                string[] props =
                {
                    "_IceTiling", "_IceDetailScale", "_IceParallaxDepth",
                    "_CrustDetail", "_BeadStrength", "_NormalStrength",
                    "_FrostAmount", "_IceVariation", "_RefractionStrength",
                    "_BlurStrength", "_FrostOpacity", "_GlassReflection", "_SparkleStrength"
                };
                string[] labels =
                {
                    "冰纹整体缩放", "超清细冰晶颗粒缩放", "冰膜立体厚度视差",
                    "细密冰晶颗粒感", "冷凝冻珠纹理强度", "冰面凹凸立体锐度",
                    "整体结冰浓度", "清透↔厚冰自然过渡", "冰面折射幅度",
                    "冰雾柔焦模糊半径", "冰霜白透度 (越低越透)", "冰面光滑反光", "细微冰晶星闪与暖光"
                };
                EditorGUI.BeginChangeCheck();
                for (int i = 0; i < props.Length; i++)
                {
                    if (!mat.HasProperty(props[i])) continue;
                    int idx = mat.shader.FindPropertyIndex(props[i]);
                    if (idx < 0 || mat.shader.GetPropertyType(idx) != UnityEngine.Rendering.ShaderPropertyType.Range) continue;
                    Vector2 range = mat.shader.GetPropertyRangeLimits(idx);
                    float v = mat.GetFloat(props[i]);
                    float hardMin = range.x > 0f ? Mathf.Min(range.x, range.x * 0.25f) : range.x;
                    float hardMax = IsUnitBoundedProp(props[i], range) ? range.y : range.y * 3.0f;
                    float nv = VRCSnowEditorUI.DrawSoftSlider(labels[i], v, range.x, range.y, hardMin, hardMax);
                    if (!Mathf.Approximately(nv, v))
                    {
                        Undo.RecordObject(mat, "Edit " + props[i]);
                        mat.SetFloat(props[i], nv);
                    }
                }
                if (EditorGUI.EndChangeCheck())
                {
                    EditorUtility.SetDirty(mat);
                    SceneView.RepaintAll();
                }
                EditorGUILayout.EndVertical();
            }
        }

        private static void ApplyIceWindowPreset(
            Material mat, float amount, float crust, float beads,
            float refr, float blur, float opacity, float parallax)
        {
            if (mat == null) return;
            Undo.RecordObject(mat, "Apply VRCSnow Ice Window Preset");
            mat.SetFloat("_FrostAmount", amount);
            mat.SetFloat("_CrustDetail", crust);
            mat.SetFloat("_BeadStrength", beads);
            mat.SetFloat("_RefractionStrength", refr);
            mat.SetFloat("_BlurStrength", blur);
            mat.SetFloat("_FrostOpacity", opacity);
            mat.SetFloat("_IceParallaxDepth", parallax);
            EditorUtility.SetDirty(mat);
            SceneView.RepaintAll();
        }

        private void DrawMaterialsAndMasksTab()
        {
            // 1. Unified Artist Quick Setup: 1-Click Material Snow, Dual-Mode Object/Terrain Snow,
            //    Unlimited NoSnowBlockers, Glass Roof 1:1 Sealing, Per-Object Snow Rules & 3D Melt Boxes!
            _quickSetup.DrawGUI();

            VRCSnowEditorUI.DrawDivider();

            // 2. Random Sloped-Roof & Eave Snow-Powder Shedding (collapsible to keep Quick Setup clean)
            VRCSnowRoofSnowShed[] sceneSheds = UnityEngine.Object.FindObjectsOfType<VRCSnowRoofSnowShed>();
            if (VRCSnowEditorUI.DrawSectionHeader("PanelRoofShed", "斜坡屋顶随机落雪粉 (RoofSnowShed — 场景已有 " + sceneSheds.Length + " 处)", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField("摆放在屋檐或斜坡边缘后，每隔数秒随机释放双层雪块+雪粉雾，风速越大触发越频密并自动顺风飘散。", VRCSnowEditorUI.WordWrapMiniStyle);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("新建屋顶随机落雪粉 (RoofSnowShed)", GUILayout.Height(24f)))
                {
                    CreateRoofSnowShedMenu();
                }
                using (new EditorGUI.DisabledScope(!Application.isPlaying || sceneSheds.Length == 0))
                {
                    if (GUILayout.Button("立即触发落雪粉", EditorStyles.miniButton, GUILayout.Width(104f), GUILayout.Height(24f)))
                    {
                        for (int i = 0; i < sceneSheds.Length; i++)
                        {
                            if (sceneSheds[i] != null) sceneSheds[i].TriggerShedNow();
                        }
                    }
                }
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
            }

            // 3. Auto-Discover & Batch-Tune All Scene LitSnowSurface / LitSnowTerrain / SnowAccumOverlay Materials
            List<Material> snowMats = CollectSceneSnowMaterials();
            if (VRCSnowEditorUI.DrawSectionHeader("PanelBatchSnowMats", "场景积雪材质批量同步（已发现 " + snowMats.Count + " 个材质）", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                if (snowMats.Count == 0)
                {
                    EditorGUILayout.LabelField("当前场景中尚未发现使用 LitSnowSurface / LitSnowTerrain / SnowAccumOverlay 的材质。可使用上方「一键赋予雪地效果」快速接入。", VRCSnowEditorUI.WordWrapMiniStyle);
                }
                else
                {
                    if (GUILayout.Button("一键为全部积雪材质补全公用贴图", GUILayout.Height(24f)))
                    {
                        for (int i = 0; i < snowMats.Count; i++)
                        {
                            VRCSnowSurfaceShaderGUI.AutoFillSnowTextures(snowMats[i]);
                        }
                    }

                    Material refMat = snowMats[0];
                    DrawBatchFloatSlider(snowMats, refMat, "_SnowCoverage", "批量积雪覆盖倍率", 0f, 2f);
                    DrawBatchFloatSlider(snowMats, refMat, "_SnowThickness", "批量积雪厚度倍率", 0f, 2f);
                    DrawBatchFloatSlider(snowMats, refMat, "_WindBuildupMul", "批量迎风面积雪", 0f, 1.5f);
                    DrawBatchFloatSlider(snowMats, refMat, "_BreakupIntensity", "批量雪边破型强度", 0f, 1.2f);
                    DrawBatchFloatSlider(snowMats, refMat, "_CreviceFill", "批量缝隙优先填充", 0f, 1f);
                    DrawBatchFloatSlider(snowMats, refMat, "_GlimmerIntensity", "批量 VR 雪晶星闪", 0f, 2.5f);
                    DrawBatchFloatSlider(snowMats, refMat, "_SubsurfaceStrength", "批量冰蓝次表面散射", 0f, 2f);

                    EditorGUILayout.Space(4f);
                    if (GUILayout.Button("保存所有材质修改", GUILayout.Height(24f)))
                    {
                        AssetDatabase.SaveAssets();
                    }
                }
                EditorGUILayout.EndVertical();
            }
        }

        [MenuItem("Tools/VRCSnow/创建防雪空气墙 (NoSnowBlocker)", false, 12)]
        public static void CreateNoSnowBlockerMenu()
        {
            VRCSnowQuickSetupDrawer.CreateNoSnowZone(false);
        }

        [MenuItem("Tools/VRCSnow/创建屋顶随机落雪粉 (RoofSnowShed)", false, 13)]
        public static void CreateRoofSnowShedMenu()
        {
            GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.RoofSnowShedPrefabPath);
            GameObject go = (pf != null)
                ? (GameObject)PrefabUtility.InstantiatePrefab(pf)
                : new GameObject("VRCSnowRoofSnowShed");

            go.name = "VRCSnowRoofSnowShed";
            go.layer = 1;
            SceneView sv = SceneView.lastActiveSceneView;
            go.transform.position = (sv != null) ? (sv.pivot + Vector3.up * 2.4f) : new Vector3(0f, 3.2f, 0f);

            VRCSnowRoofSnowShed shed = VRCSnowAssetBuilder.AttachUdonComponent<VRCSnowRoofSnowShed>(go);
            VRCSnowWeatherController ctrl = UnityEngine.Object.FindObjectOfType<VRCSnowWeatherController>();
            if (ctrl != null)
            {
                shed.weatherController = ctrl;
            }
            UdonSharpEditorUtility.CopyProxyToUdon(shed);

            Undo.RegisterCreatedObjectUndo(go, "Create VRCSnow RoofSnowShed");
            Selection.activeGameObject = go;
            SceneView.RepaintAll();
        }

        private static List<Material> CollectSceneSnowMaterials()
        {
            HashSet<Material> unique = new HashSet<Material>();
            List<Material> list = new List<Material>();

            Renderer[] renderers = UnityEngine.Object.FindObjectsOfType<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] mats = renderers[i].sharedMaterials;
                if (mats == null) continue;
                for (int j = 0; j < mats.Length; j++)
                {
                    TryAddSnowMaterial(mats[j], unique, list);
                }
            }

            Terrain[] terrains = UnityEngine.Object.FindObjectsOfType<Terrain>();
            for (int i = 0; i < terrains.Length; i++)
            {
                TryAddSnowMaterial(terrains[i].materialTemplate, unique, list);
            }

            return list;
        }

        private static void TryAddSnowMaterial(Material mat, HashSet<Material> unique, List<Material> list)
        {
            if (mat == null || mat.shader == null || unique.Contains(mat)) return;
            string sName = mat.shader.name;
            if (sName == "VRCSnow/Surface/LitSnowSurface"
                || sName == "VRCSnow/Surface/LitSnowTessellated"
                || sName == "VRCSnow/Terrain/LitSnowTerrain"
                || sName == "VRCSnow/Overlay/SnowAccumOverlay")
            {
                unique.Add(mat);
                list.Add(mat);
            }
        }

        private static void DrawBatchFloatSlider(List<Material> mats, Material refMat, string prop, string label, float min, float max)
        {
            Material sourceMat = (refMat != null && refMat.HasProperty(prop)) ? refMat : null;
            if (sourceMat == null)
            {
                for (int i = 0; i < mats.Count; i++)
                {
                    if (mats[i] != null && mats[i].HasProperty(prop))
                    {
                        sourceMat = mats[i];
                        break;
                    }
                }
            }
            if (sourceMat == null) return;
            float cur = sourceMat.GetFloat(prop);
            bool hasMixed = false;
            for (int i = 0; i < mats.Count; i++)
            {
                if (mats[i] != null && mats[i].HasProperty(prop) && !Mathf.Approximately(mats[i].GetFloat(prop), cur))
                {
                    hasMixed = true;
                    break;
                }
            }
            bool prevMixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = hasMixed;
            EditorGUI.BeginChangeCheck();
            float hardMax = (max <= 1.0001f) ? max : max * 2.5f;
            float next = VRCSnowEditorUI.DrawSoftSlider(label, cur, min, max, min, hardMax);
            EditorGUI.showMixedValue = prevMixed;
            if (EditorGUI.EndChangeCheck())
            {
                for (int i = 0; i < mats.Count; i++)
                {
                    if (mats[i] != null && mats[i].HasProperty(prop))
                    {
                        Undo.RecordObject(mats[i], "Batch Edit " + prop);
                        mats[i].SetFloat(prop, next);
                        EditorUtility.SetDirty(mats[i]);
                    }
                }
                SceneView.RepaintAll();
            }
        }

        private static void DrawMaterialQuickSection(string key, string title, string matPath, string[] props, string[] labels, string warningHint = null)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) return;

            if (VRCSnowEditorUI.DrawSectionHeader(key, title, false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                if (!string.IsNullOrEmpty(warningHint))
                {
                    EditorGUILayout.HelpBox(warningHint, MessageType.Info);
                }
                EditorGUI.BeginChangeCheck();
                for (int i = 0; i < props.Length; i++)
                {
                    if (!mat.HasProperty(props[i])) continue;
                    int idx = mat.shader.FindPropertyIndex(props[i]);
                    if (idx < 0 || mat.shader.GetPropertyType(idx) != UnityEngine.Rendering.ShaderPropertyType.Range) continue;
                    Vector2 range = mat.shader.GetPropertyRangeLimits(idx);
                    float v = mat.GetFloat(props[i]);
                    float hardMin = range.x > 0f ? Mathf.Min(range.x, range.x * 0.25f) : range.x;
                    float hardMax = IsUnitBoundedProp(props[i], range) ? range.y : range.y * 3.0f;
                    float nv = VRCSnowEditorUI.DrawSoftSlider(labels[i], v, range.x, range.y, hardMin, hardMax);
                    if (!Mathf.Approximately(nv, v))
                    {
                        Undo.RecordObject(mat, "Edit " + props[i]);
                        mat.SetFloat(props[i], nv);
                    }
                }
                if (EditorGUI.EndChangeCheck())
                {
                    EditorUtility.SetDirty(mat);
                    SceneView.RepaintAll();
                }
                EditorGUILayout.EndVertical();
            }
        }

        private static bool IsUnitBoundedProp(string propName, Vector2 range)
        {
            if (range.y > 1.0001f) return false;
            return propName.IndexOf("Opacity", System.StringComparison.OrdinalIgnoreCase) >= 0
                || propName.IndexOf("Suppress", System.StringComparison.OrdinalIgnoreCase) >= 0
                || propName.IndexOf("Visibility", System.StringComparison.OrdinalIgnoreCase) >= 0
                || propName.IndexOf("Breakup", System.StringComparison.OrdinalIgnoreCase) >= 0
                || propName.IndexOf("Variation", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void DrawFirstScreenAtmosQuickStrip()
        {
            Material matGpu = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_GpuSnowVolume.mat");
            Material matParallax = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_ParallaxSnowShells.mat");
            Material matFog = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_VolumetricSnowFog.mat");
            if (matGpu == null && matParallax == null && matFog == null) return;

            if (VRCSnowEditorUI.DrawSectionHeader("PanelQuickAtmos", "暗部飘雪克制、路灯光晕与空间雪感（直调）", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                // Synchronized dark-scene snow restraint across both near GPU flakes & distant parallax shells
                Material shadowSrc = (matGpu != null && matGpu.HasProperty("_ShadowVisibility"))
                    ? matGpu
                    : ((matParallax != null && matParallax.HasProperty("_ShadowVisibility")) ? matParallax : null);
                if (shadowSrc != null)
                {
                    float curVis = shadowSrc.GetFloat("_ShadowVisibility");
                    EditorGUI.BeginChangeCheck();
                    float nextVis = VRCSnowEditorUI.DrawSoftSlider(
                        new GUIContent("暗部飘雪克制 (夜景防惨白)", "同时调节近景 GPU 雪花与远景雪幕在纯暗影/无灯角落的残留亮度（0.08=纯暗极度隐蔽，灯光一照立刻亮起；0.62=默认平衡；1.0=始终明亮）。"),
                        curVis, 0.08f, 1.0f, 0.08f, 1.0f);
                    if (EditorGUI.EndChangeCheck())
                    {
                        if (matGpu != null && matGpu.HasProperty("_ShadowVisibility"))
                        {
                            Undo.RecordObject(matGpu, "Edit _ShadowVisibility");
                            matGpu.SetFloat("_ShadowVisibility", nextVis);
                            EditorUtility.SetDirty(matGpu);
                        }
                        if (matParallax != null && matParallax.HasProperty("_ShadowVisibility"))
                        {
                            Undo.RecordObject(matParallax, "Edit _ShadowVisibility");
                            matParallax.SetFloat("_ShadowVisibility", nextVis);
                            EditorUtility.SetDirty(matParallax);
                        }
                        SceneView.RepaintAll();
                    }
                }

                if (matFog != null)
                {
                    VRCSnowEditorUI.DrawMatSoftSlider(matFog, "_PointLightHaloStrength", "路灯/聚光灯 3D 雪雾光晕", 0f, 4.0f,
                        "实时响应场景 Unity Point / Spot 灯光（含聚光灯丁达尔锥光）与 VRCLV 动态点光；右侧可手输至 12.0。", 0f, 12.0f);
                    VRCSnowEditorUI.DrawMatSoftSlider(matFog, "_LocalLightTintStrength", "VRCLV / 局部场景光染色", 0f, 2.5f,
                        "自动零依赖读取 VRC Light Volumes v2/v3 局部灯光色温（无 VRCLV 时回退 Unity Light Probes）；右侧可手输至 6.0。", 0f, 6.0f);
                    VRCSnowEditorUI.DrawMatSoftSlider(matFog, "_GroundDriftDensity", "3D 贴地吹雪密度", 0f, 0.35f,
                        "随斜坡自动贴合地形的 3D 体积贴地风雪烟；右侧可手输至 1.2。", 0f, 1.2f);
                }

                if (matParallax != null)
                {
                    VRCSnowEditorUI.DrawMatSoftSlider(matParallax, "_ShellDensity", "远景 6 层雪幕密度", 0f, 4.0f,
                        "6 层视差远景雪幕密度（支持实时点光/聚光灯光柱照亮）；右侧可手输至 12.0。", 0f, 12.0f);
                }

                EditorGUILayout.EndVertical();
            }
        }
    }
}
#endif
