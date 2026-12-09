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
        private static readonly string[] TabTitles = { "天气与画面", "快速接入", "屋檐冰凌", "体检与导出" };
        private static readonly string[] QualityLabels = { "高", "中", "轻" };
        private static readonly string[] CloudSkyLabels = { "独立", "驱动 CloudSky", "跟随 CloudSky" };

        private int _activeTab;
        private Vector2 _scroll;
        private readonly VRCSnowQuickSetupDrawer _quickSetup = new VRCSnowQuickSetupDrawer();
        private readonly VRCSnowValidatorDrawer _validator = new VRCSnowValidatorDrawer();
        [SerializeField] private VRCSnowEaveIcicleDrawer _eaveIcicleDrawer = new VRCSnowEaveIcicleDrawer();

        // Throttled caches for Tab 1 bottom sections (updated only in EventType.Layout)
        private double _nextTab1ScanTime;
        private VRCSnowRoofSnowShed[] _cachedSceneSheds = new VRCSnowRoofSnowShed[0];
        private List<Material> _cachedSnowMats = new List<Material>();

        [MenuItem("Tools/VRCSnow/控制面板", false, 10)]
        public static void OpenWindow()
        {
            OpenTab(0);
        }

        public static void OpenTab(int tabIndex, bool forceValidatorScan = false)
        {
            VRCSnowControlPanelWindow w = GetWindow<VRCSnowControlPanelWindow>("VRCSnow 控制面板");
            w.minSize = new Vector2(460f, 560f);
            w._activeTab = Mathf.Clamp(tabIndex, 0, TabTitles.Length - 1);
            if (forceValidatorScan && w._activeTab == 3)
            {
                w._validator.RunScan();
            }
            w.Show();
        }

        private void OnEnable()
        {
            if (_eaveIcicleDrawer == null) _eaveIcicleDrawer = new VRCSnowEaveIcicleDrawer();
            SceneView.duringSceneGui += HandleSceneGUI;
            Undo.undoRedoPerformed += HandleUndoOrHierarchy;
            EditorApplication.hierarchyChanged += HandleUndoOrHierarchy;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= HandleSceneGUI;
            Undo.undoRedoPerformed -= HandleUndoOrHierarchy;
            EditorApplication.hierarchyChanged -= HandleUndoOrHierarchy;
            _eaveIcicleDrawer.CancelPickMode();
        }

        private void HandleUndoOrHierarchy()
        {
            _nextTab1ScanTime = 0d;
            _quickSetup.InvalidateCaches();
            Repaint();
        }

        private void OnSelectionChange()
        {
            _quickSetup.InvalidateCaches();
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
                if (_activeTab == 3) _validator.RunScan();
                SceneView.RepaintAll();
                GUIUtility.ExitGUI();
            }

            VRCSnowWeatherController headerCtrl = VRCSnowSceneViewPreview.GetCachedController();
            if (headerCtrl == null && (_activeTab == 1 || _activeTab == 2))
            {
                EditorGUILayout.Space(3f);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("场景缺少雪天主控，天气与屋顶防雪未启用。", VRCSnowEditorUI.GetWrappedStatusStyle(VRCSnowEditorUI.StatusKind.Warning));
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    if (GUILayout.Button("放入主控", EditorStyles.miniButton, GUILayout.Width(68f), GUILayout.Height(20f)))
                    {
                        InstantiateWeatherRigIntoScene();
                        Repaint();
                        GUIUtility.ExitGUI();
                    }
                }
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
            }
            else if (headerCtrl != null && !VRCSnowQuickSetupDrawer.IsWeatherRigOcclusionHealthy(headerCtrl, out string occErr, out bool occIsHardError))
            {
                // Avoid duplicating the "roof occlusion off" warning banner on Tab 1 where Section 3 already displays it
                bool showBanner = occIsHardError || _activeTab != 1;
                if (showBanner)
                {
                    EditorGUILayout.Space(3f);
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    EditorGUILayout.BeginHorizontal();
                    VRCSnowEditorUI.StatusKind sk = occIsHardError ? VRCSnowEditorUI.StatusKind.Error : VRCSnowEditorUI.StatusKind.Warning;
                    EditorGUILayout.LabelField(occErr, VRCSnowEditorUI.GetWrappedStatusStyle(sk));
                    using (new EditorGUI.DisabledScope(occIsHardError && Application.isPlaying))
                    {
                        if (GUILayout.Button(occIsHardError ? "修复" : "开启", EditorStyles.miniButton, GUILayout.Width(54f), GUILayout.Height(20f)))
                        {
                            if (occIsHardError)
                            {
                                VRCSnowQuickSetupDrawer.AutoRepairWeatherRigOcclusion(headerCtrl);
                            }
                            else
                            {
                                VRCSnowEditorPresets.ApplyControllerMutation(headerCtrl, "Enable VRCSnow Overhead Occlusion", c => c.useOverheadOcclusion = true);
                            }
                            if (_activeTab == 3) _validator.RunScan();
                            Repaint();
                            GUIUtility.ExitGUI();
                        }
                    }
                    EditorGUILayout.EndHorizontal();
                    EditorGUILayout.EndVertical();
                }
            }
            EditorGUILayout.Space(4f);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (_activeTab == 0) DrawWeatherTab();
            else if (_activeTab == 1) DrawMaterialsAndMasksTab();
            else if (_activeTab == 2) _eaveIcicleDrawer.DrawGUI();
            else _validator.DrawGUI();
            EditorGUILayout.EndScrollView();
        }

        private static void InstantiateWeatherRigIntoScene()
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
                VRCSnowSceneViewPreview.MarkDirty();
                SceneView.RepaintAll();
            }
        }

        private void DrawWeatherTab()
        {
            VRCSnowWeatherController ctrl = VRCSnowSceneViewPreview.GetCachedController();
            if (ctrl == null)
            {
                EditorGUILayout.HelpBox("当前场景缺少雪天主控，请先放入。", MessageType.Warning);
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    if (GUILayout.Button("放入主控", GUILayout.Height(26f)))
                    {
                        InstantiateWeatherRigIntoScene();
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button("打开测试场景", GUILayout.Height(26f)))
                    {
                        VRCSnowTestSceneBuilder.OpenOrCreateTestScene(false);
                        GUIUtility.ExitGUI();
                    }
                }
                return;
            }

            if (Application.isPlaying)
            {
                UdonSharpEditorUtility.CopyUdonToProxy(ctrl);
            }

            // 1. Quick Preset Strip
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("天气预设", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("晴朗")) { VRCSnowEditorPresets.ApplyClearPresetMenu(); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("雪后放晴")) { VRCSnowEditorPresets.ApplyClearSnowyPresetMenu(); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("微雪")) { VRCSnowEditorPresets.ApplyLightPresetMenu(); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("阵雪")) { VRCSnowEditorPresets.ApplyFlurriesPresetMenu(); GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("大雪")) { VRCSnowEditorPresets.ApplyHeavyPresetMenu(); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("暴风雪")) { VRCSnowEditorPresets.ApplyBlizzardPresetMenu(); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("雪雾")) { VRCSnowEditorPresets.ApplyFoggyPresetMenu(); GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("画质:", GUILayout.Width(40f));
            int newQ = GUILayout.Toolbar(ctrl.qualityTier, QualityLabels);
            if (newQ != ctrl.qualityTier)
            {
                VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "VRCSnow Quality Tier", c => c.qualityTier = newQ);
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            bool nextLive = EditorGUILayout.ToggleLeft("Scene 实时预览", VRCSnowSceneViewPreview.LivePreviewEnabled, GUILayout.Width(116f));
            if (nextLive != VRCSnowSceneViewPreview.LivePreviewEnabled) VRCSnowSceneViewPreview.LivePreviewEnabled = nextLive;
            bool nextHud = EditorGUILayout.ToggleLeft("视口快捷条", VRCSnowSceneViewPreview.QuickHudVisible, GUILayout.Width(90f));
            if (nextHud != VRCSnowSceneViewPreview.QuickHudVisible) VRCSnowSceneViewPreview.QuickHudVisible = nextHud;
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button("测试场景", EditorStyles.miniButton, GUILayout.Width(68f)))
                {
                    VRCSnowTestSceneBuilder.OpenOrCreateTestScene(false);
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();

            // 2. Core Snowfall & Wind Controls (record Undo ONLY when a field actually changes!)
            float snowInt = ctrl.targetSnowIntensity;
            float densMul = ctrl.snowDensityMultiplier;
            float driftInt = ctrl.targetDriftIntensity;
            Vector3 windVel = ctrl.targetWindVelocity;
            float turb = ctrl.targetTurbulence;
            bool autoAcc = ctrl.autoAccumulateFromSnowfall;
            float manualAcc = ctrl.manualSnowAccumulation;
            float windBuild = ctrl.windBuildupWeight;
            float cov = ctrl.globalSnowCoverage;
            float thick = ctrl.globalSnowThickness;
            float deepM = ctrl.deepSnowDepthMeters;
            int walkMode = ctrl.deepSnowWalkMode;
            float glim = ctrl.globalGlimmerIntensity;
            float breakup = ctrl.globalBreakupContrast;
            bool enFp = ctrl.enableFootprints;
            float fpSpan = ctrl.footprintSpanMeters;
            float fpRad = ctrl.footprintRadiusMeters;
            float fpRefill = ctrl.footprintRefillRate;
            Color skyTint = ctrl.targetSkyAmbientTint;
            float sssBoost = ctrl.targetSubsurfaceBoost;
            bool useOcc = ctrl.useOverheadOcclusion;
            float occOrtho = ctrl.occlusionOrthoSize;
            bool lockWorld = ctrl.lockOcclusionToWorldCenter;
            Vector3 lockCenter = ctrl.worldOcclusionCenter;
            int csMode = ctrl.cloudSkySyncMode;
            bool csSnowCh = ctrl.driveCloudSkySnowChannel;
            bool netSync = ctrl.syncWeatherOverNetwork;

            bool layoutMutated = false;
            EditorGUI.BeginChangeCheck();

            if (VRCSnowEditorUI.DrawSectionHeader("PanelWeather", "降雪与积雪", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                snowInt = EditorGUILayout.Slider("降雪强度", snowInt, 0f, 1f);
                densMul = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("雪量倍率", "日常滑块 0.2~6.0，右侧可手输至 12.0。"),
                    densMul, 0.2f, 6.0f, 0.1f, 12.0f);
                driftInt = EditorGUILayout.Slider("贴地吹雪", driftInt, 0f, 1f);
                windVel = EditorGUILayout.Vector3Field("风向风速 (m/s)", windVel);
                turb = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("风场扰动", "右侧可手输至 6.0。"),
                    turb, 0f, 2f, 0f, 6.0f);
                VRCSnowEditorUI.DrawDivider();
                bool showManual = !autoAcc;
                bool nextAutoAcc = EditorGUILayout.Toggle("随降雪自动积雪", autoAcc);
                if (nextAutoAcc != autoAcc) { autoAcc = nextAutoAcc; layoutMutated = true; }
                if (showManual)
                {
                    manualAcc = EditorGUILayout.Slider("手动积雪量", manualAcc, 0f, 1f);
                }
                windBuild = EditorGUILayout.Slider("迎风挂雪", windBuild, 0f, 1f);
                cov = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("积雪覆盖", "右侧可手输至 4.0。"),
                    cov, 0f, 2f, 0f, 4.0f);
                thick = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("积雪厚度", "右侧可手输至 4.0。"),
                    thick, 0f, 2f, 0f, 4.0f);
                deepM = EditorGUILayout.Slider("深雪厚度 (m)", deepM, 0f, 1.0f);
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label("行走方式", GUILayout.Width(64f));
                walkMode = GUILayout.Toolbar(walkMode, new[] { "趟雪", "踩雪顶" });
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("薄霜", EditorStyles.miniButtonLeft))
                {
                    if (autoAcc && snowInt < 0.05f) { autoAcc = false; manualAcc = 0.72f; layoutMutated = true; }
                    cov = 0.70f; thick = 0.40f; deepM = 0.0f; GUI.changed = true;
                }
                if (GUILayout.Button("斑驳", EditorStyles.miniButtonMid))
                {
                    if (autoAcc && snowInt < 0.05f) { autoAcc = false; manualAcc = 0.85f; layoutMutated = true; }
                    cov = 1.00f; thick = 0.80f; deepM = 0.0f; GUI.changed = true;
                }
                if (GUILayout.Button("铺满", EditorStyles.miniButtonMid))
                {
                    if (autoAcc && snowInt < 0.05f) { autoAcc = false; manualAcc = 0.92f; layoutMutated = true; }
                    cov = 1.80f; thick = 1.55f; deepM = 0.0f; GUI.changed = true;
                }
                if (GUILayout.Button("深雪", EditorStyles.miniButtonRight))
                {
                    if (autoAcc && snowInt < 0.05f) { autoAcc = false; manualAcc = 0.96f; layoutMutated = true; }
                    cov = 1.88f; thick = 1.85f; deepM = 1.0f; GUI.changed = true;
                }
                EditorGUILayout.EndHorizontal();
                glim = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("雪面星闪", "右侧可手输至 6.0。"),
                    glim, 0f, 2f, 0f, 6.0f);
                breakup = EditorGUILayout.Slider("边缘破型", breakup, 0f, 1f);
                VRCSnowEditorUI.DrawDivider();
                bool showFp = enFp;
                bool nextEnFp = EditorGUILayout.Toggle("踩雪脚印", enFp);
                if (nextEnFp != enFp) { enFp = nextEnFp; layoutMutated = true; }
                if (showFp)
                {
                    fpSpan = EditorGUILayout.Slider("脚印范围 (m)", fpSpan, 8f, 32f);
                    fpRad = EditorGUILayout.Slider("脚印半径 (m)", fpRad, 0.06f, 0.22f);
                    fpRefill = EditorGUILayout.Slider("回填速度", fpRefill, 0.001f, 0.08f);
                }
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("PanelSky", "色调、屋顶防雪与联动", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                skyTint = EditorGUILayout.ColorField("环境色调", skyTint);
                sssBoost = VRCSnowEditorUI.DrawSoftSlider(
                    new GUIContent("背光增益", "右侧可手输至 6.0。"),
                    sssBoost, 0f, 3f, 0f, 6.0f);
                useOcc = EditorGUILayout.Toggle("屋顶防漏雪", useOcc);
                occOrtho = EditorGUILayout.Slider("防雪半径 (m)", occOrtho, 8f, 96f);
                bool showLock = lockWorld;
                bool nextLockWorld = EditorGUILayout.Toggle("锁定世界中心", lockWorld);
                if (nextLockWorld != lockWorld) { lockWorld = nextLockWorld; layoutMutated = true; }
                if (showLock)
                {
                    lockCenter = EditorGUILayout.Vector3Field("中心坐标", lockCenter);
                }
                csMode = EditorGUILayout.Popup("CloudSky 联动", csMode, CloudSkyLabels);
                csSnowCh = EditorGUILayout.Toggle("写入 _WeatherPrecip.y", csSnowCh);
                netSync = EditorGUILayout.Toggle("多人同步", netSync);
                EditorGUILayout.EndVertical();
            }

            if (EditorGUI.EndChangeCheck())
            {
                if (!Application.isPlaying)
                {
                    Undo.RecordObject(ctrl, "Edit VRCSnow Weather");
                }
                ctrl.targetSnowIntensity = snowInt;
                ctrl.snowDensityMultiplier = densMul;
                ctrl.targetDriftIntensity = driftInt;
                ctrl.targetWindVelocity = windVel;
                ctrl.targetTurbulence = turb;
                ctrl.autoAccumulateFromSnowfall = autoAcc;
                ctrl.manualSnowAccumulation = manualAcc;
                ctrl.windBuildupWeight = windBuild;
                ctrl.globalSnowCoverage = cov;
                ctrl.globalSnowThickness = thick;
                ctrl.deepSnowDepthMeters = deepM;
                ctrl.deepSnowWalkMode = walkMode;
                ctrl.globalGlimmerIntensity = glim;
                ctrl.globalBreakupContrast = breakup;
                ctrl.enableFootprints = enFp;
                ctrl.footprintSpanMeters = fpSpan;
                ctrl.footprintRadiusMeters = fpRad;
                ctrl.footprintRefillRate = fpRefill;
                ctrl.targetSkyAmbientTint = skyTint;
                ctrl.targetSubsurfaceBoost = sssBoost;
                ctrl.useOverheadOcclusion = useOcc;
                ctrl.occlusionOrthoSize = occOrtho;
                ctrl.lockOcclusionToWorldCenter = lockWorld;
                ctrl.worldOcclusionCenter = lockCenter;
                ctrl.cloudSkySyncMode = csMode;
                ctrl.driveCloudSkySnowChannel = csSnowCh;
                ctrl.syncWeatherOverNetwork = netSync;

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
                if (layoutMutated) GUIUtility.ExitGUI();
            }

            // 2b. First-Screen Direct Atmosphere & Dark-Scene Restraint Strip
            DrawFirstScreenAtmosQuickStrip();

            // 3. Direct Atmosphere Material Tuning
            DrawMaterialQuickSection("PanelGpuSnow", "近景雪花", VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_GpuSnowVolume.mat",
                new[] { "_FallSpeed", "_FlutterAmplitude", "_TurbulenceStrength", "_FlakeSizeMax", "_MotionStretch", "_GlimmerIntensity", "_ShadowVisibility" },
                new[] { "下落速度 (m/s)", "飘摇幅度 (m)", "风场扰动", "最大尺寸 (m)", "速度拉伸", "空中微闪", "暗部亮度" });

            DrawMaterialQuickSection("PanelParallax", "远景雪幕", VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_ParallaxSnowShells.mat",
                new[] { "_ShellDensity", "_FallSpeed", "_WindShearScale", "_GustBreakup", "_LightResponse", "_ShadowVisibility" },
                new[] { "雪幕密度", "下落速度", "风切拉伸", "阵风破型", "光照响应", "暗部亮度" });

            DrawMaterialQuickSection("PanelFog", "雪雾与贴地吹雪", VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_VolumetricSnowFog.mat",
                new[] { "_FogDensity", "_GroundDriftDensity", "_GroundDriftHeight", "_GroundDriftSpeed", "_PointLightHaloStrength", "_LocalLightTintStrength", "_IndoorSuppress" },
                new[] { "雪雾密度", "贴地吹雪密度", "吹雪高度 (m)", "吹雪速度", "灯光光晕", "局部光染色", "室内抑雾" },
                ctrl.qualityTier >= 2 ? "当前为轻量画质，雪雾已关闭；切回「中」或「高」即可预览。" : null);

            DrawFrostedWindowQuickSection();
        }

        private static void DrawFrostedWindowQuickSection()
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_FrostedWindow.mat");
            if (mat == null) return;

            if (VRCSnowEditorUI.DrawSectionHeader("PanelFrostGlass", "窗户结冰", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("薄冰", EditorStyles.miniButtonLeft))
                {
                    ApplyIceWindowPreset(mat, 0.44f, 0.90f, 0.64f, 0.85f, 0.58f, 0.78f, 0.014f, 0.0036f, 0.16f, 0.012f);
                }
                if (GUILayout.Button("自然结冰", EditorStyles.miniButtonMid))
                {
                    ApplyIceWindowPreset(mat, 0.62f, 0.88f, 0.58f, 1.05f, 0.72f, 0.92f, 0.020f, 0.0052f, 0.24f, 0.016f);
                }
                if (GUILayout.Button("厚冰", EditorStyles.miniButtonRight))
                {
                    ApplyIceWindowPreset(mat, 0.96f, 0.66f, 0.44f, 1.25f, 0.95f, 1.20f, 0.028f, 0.0085f, 0.36f, 0.026f);
                }
                EditorGUILayout.EndHorizontal();
                VRCSnowEditorUI.DrawDivider();

                if (mat.HasProperty("_UsePaneUVEdge"))
                {
                    bool curEdge = mat.GetFloat("_UsePaneUVEdge") > 0.5f;
                    bool nextEdge = EditorGUILayout.Toggle(new GUIContent("按单窗边框集中", "单格标准 0..1 UV 窗建议开启；大面积平铺幕墙/拼接玻璃可关闭。"), curEdge);
                    if (nextEdge != curEdge)
                    {
                        Undo.RecordObject(mat, "Toggle _UsePaneUVEdge");
                        mat.SetFloat("_UsePaneUVEdge", nextEdge ? 1f : 0f);
                        EditorUtility.SetDirty(mat);
                        SceneView.RepaintAll();
                    }
                }

                string[] props =
                {
                    "_FrostAmount", "_IceVariation", "_EdgeFrostBias",
                    "_RefractionStrength", "_NormalStrength", "_FrostOpacity",
                    "_BlurStrength", "_IceTiling", "_IceDetailScale",
                    "_IceParallaxDepth", "_CrustDetail", "_BeadStrength",
                    "_GlassReflection", "_SparkleStrength"
                };
                string[] labels =
                {
                    "结冰程度", "分布不均", "边缘集中",
                    "折射强度", "法线凹凸", "白霜浓度",
                    "模糊半径", "冰纹缩放", "细节缩放",
                    "厚度视差", "冰晶颗粒", "冻珠纹理",
                    "表面反光", "细微高光"
                };
                EditorGUI.BeginChangeCheck();
                for (int i = 0; i < props.Length; i++)
                {
                    if (!mat.HasProperty(props[i])) continue;
                    int idx = mat.shader.FindPropertyIndex(props[i]);
                    if (idx < 0 || mat.shader.GetPropertyType(idx) != UnityEngine.Rendering.ShaderPropertyType.Range) continue;
                    Vector2 range = mat.shader.GetPropertyRangeLimits(idx);
                    float v = mat.GetFloat(props[i]);
                    ComputeSoftBounds(props[i], range, out float hardMin, out float hardMax);
                    string tip = hardMax > range.y + 1e-4f ? $"右侧可手输至 {hardMax:0.##}。" : "";
                    float nv = VRCSnowEditorUI.DrawSoftSlider(new GUIContent(labels[i], tip), v, range.x, range.y, hardMin, hardMax);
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
            Material mat, float amount, float variation, float edgeBias,
            float crust, float beads, float normalStr,
            float refr, float blur, float opacity, float parallax)
        {
            if (mat == null) return;
            Undo.RecordObject(mat, "Apply VRCSnow Ice Window Preset");
            if (mat.HasProperty("_FrostAmount")) mat.SetFloat("_FrostAmount", amount);
            if (mat.HasProperty("_IceVariation")) mat.SetFloat("_IceVariation", variation);
            if (mat.HasProperty("_EdgeFrostBias")) mat.SetFloat("_EdgeFrostBias", edgeBias);
            if (mat.HasProperty("_CrustDetail")) mat.SetFloat("_CrustDetail", crust);
            if (mat.HasProperty("_BeadStrength")) mat.SetFloat("_BeadStrength", beads);
            if (mat.HasProperty("_NormalStrength")) mat.SetFloat("_NormalStrength", normalStr);
            if (mat.HasProperty("_RefractionStrength")) mat.SetFloat("_RefractionStrength", refr);
            if (mat.HasProperty("_BlurStrength")) mat.SetFloat("_BlurStrength", blur);
            if (mat.HasProperty("_FrostOpacity")) mat.SetFloat("_FrostOpacity", opacity);
            if (mat.HasProperty("_IceParallaxDepth")) mat.SetFloat("_IceParallaxDepth", parallax);
            EditorUtility.SetDirty(mat);
            SceneView.RepaintAll();
        }

        private void DrawMaterialsAndMasksTab()
        {
            _quickSetup.DrawGUI();

            VRCSnowEditorUI.DrawDivider();

            if (Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup >= _nextTab1ScanTime)
            {
                _nextTab1ScanTime = EditorApplication.timeSinceStartup + 0.6d;
                _cachedSceneSheds = UnityEngine.Object.FindObjectsOfType<VRCSnowRoofSnowShed>();
                _cachedSnowMats = CollectSceneSnowMaterials();
            }

            VRCSnowRoofSnowShed[] sceneSheds = _cachedSceneSheds;
            if (VRCSnowEditorUI.DrawSectionHeader("PanelRoofShed", "屋顶落雪粉 (" + sceneSheds.Length + " 处)", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField("摆在屋檐边缘后，会随机飘落雪块和雪粉，风越大越频繁。", VRCSnowEditorUI.WordWrapMiniStyle);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("新建屋顶落雪粉", GUILayout.Height(24f)))
                {
                    CreateRoofSnowShedMenu();
                    _nextTab1ScanTime = 0d;
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(!Application.isPlaying || sceneSheds.Length == 0))
                {
                    if (GUILayout.Button("测试触发", EditorStyles.miniButton, GUILayout.Width(76f), GUILayout.Height(24f)))
                    {
                        for (int i = 0; i < sceneSheds.Length; i++)
                        {
                            if (sceneSheds[i] == null) continue;
                            VRC.Udon.UdonBehaviour ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(sceneSheds[i]);
                            if (ub != null) ub.SendCustomEvent("TriggerShedNow");
                            else sceneSheds[i].TriggerShedNow();
                        }
                    }
                }
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
            }

            List<Material> snowMats = _cachedSnowMats;
            if (VRCSnowEditorUI.DrawSectionHeader("PanelBatchSnowMats", "批量调积雪材质 (" + snowMats.Count + " 个)", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                if (snowMats.Count == 0)
                {
                    EditorGUILayout.LabelField("场景里还没有积雪材质，可以先用上面工具添加。", VRCSnowEditorUI.WordWrapMiniStyle);
                }
                else
                {
                    if (GUILayout.Button("补全公用雪效贴图", GUILayout.Height(24f)))
                    {
                        for (int i = 0; i < snowMats.Count; i++)
                        {
                            VRCSnowSurfaceShaderGUI.AutoFillSnowTextures(snowMats[i]);
                        }
                    }

                    Material refMat = snowMats[0];
                    DrawBatchFloatSlider(snowMats, refMat, "_SnowCoverage", "积雪覆盖", 0f, 2f);
                    DrawBatchFloatSlider(snowMats, refMat, "_SnowThickness", "积雪厚度", 0f, 2f);
                    DrawBatchFloatSlider(snowMats, refMat, "_WindBuildupMul", "迎风挂雪", 0f, 1.5f);
                    DrawBatchFloatSlider(snowMats, refMat, "_BreakupIntensity", "边缘破型", 0f, 1.2f);
                    DrawBatchFloatSlider(snowMats, refMat, "_CreviceFill", "缝隙填充", 0f, 1f);
                    DrawBatchFloatSlider(snowMats, refMat, "_GlimmerIntensity", "雪面星闪", 0f, 2.5f);
                    DrawBatchFloatSlider(snowMats, refMat, "_SubsurfaceStrength", "背光散射", 0f, 2f);

                    EditorGUILayout.Space(4f);
                    if (GUILayout.Button("保存材质修改", GUILayout.Height(24f)))
                    {
                        AssetDatabase.SaveAssets();
                    }
                }
                EditorGUILayout.EndVertical();
            }
        }

        [MenuItem("Tools/VRCSnow/创建防雪空气墙", false, 13)]
        public static void CreateNoSnowBlockerMenu()
        {
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 防雪空气墙", "请先退出运行模式（Play Mode）后再创建防雪空气墙。", "知道了"); return; }
            VRCSnowQuickSetupDrawer.CreateNoSnowZone(false);
        }

        [MenuItem("Tools/VRCSnow/创建屋顶落雪粉", false, 14)]
        public static void CreateRoofSnowShedMenu()
        {
            if (Application.isPlaying) { EditorUtility.DisplayDialog("VRCSnow 屋顶落雪粉", "请先退出运行模式（Play Mode）后再创建屋顶落雪粉。", "知道了"); return; }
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
                    ComputeSoftBounds(props[i], range, out float hardMin, out float hardMax);
                    string tip = hardMax > range.y + 1e-4f ? $"右侧可手输至 {hardMax:0.##}。" : "";
                    float nv = VRCSnowEditorUI.DrawSoftSlider(new GUIContent(labels[i], tip), v, range.x, range.y, hardMin, hardMax);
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

        private static void ComputeSoftBounds(string propName, Vector2 range, out float hardMin, out float hardMax)
        {
            if (propName == "_ShadowVisibility")
            {
                hardMin = range.x;
                hardMax = range.y;
                return;
            }
            if (propName == "_LocalLightTintStrength")
            {
                hardMin = 0f;
                hardMax = 6.0f;
                return;
            }
            if (propName == "_GroundDriftDensity")
            {
                hardMin = 0f;
                hardMax = 1.2f;
                return;
            }
            if (propName == "_PointLightHaloStrength" || propName == "_ShellDensity")
            {
                hardMin = 0f;
                hardMax = 12.0f;
                return;
            }
            hardMin = range.x > 0f ? Mathf.Min(range.x, range.x * 0.25f) : range.x;
            hardMax = IsUnitBoundedProp(propName, range) ? range.y : range.y * 3.0f;
        }

        private static bool IsUnitBoundedProp(string propName, Vector2 range)
        {
            if (range.y > 1.0001f) return false;
            return propName.IndexOf("Opacity", System.StringComparison.OrdinalIgnoreCase) >= 0
                || propName.IndexOf("Suppress", System.StringComparison.OrdinalIgnoreCase) >= 0
                || propName.IndexOf("Visibility", System.StringComparison.OrdinalIgnoreCase) >= 0
                || propName.IndexOf("Breakup", System.StringComparison.OrdinalIgnoreCase) >= 0
                || propName.IndexOf("Variation", System.StringComparison.OrdinalIgnoreCase) >= 0
                || propName.IndexOf("Bias", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void DrawFirstScreenAtmosQuickStrip()
        {
            Material matGpu = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_GpuSnowVolume.mat");
            Material matParallax = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_ParallaxSnowShells.mat");
            Material matFog = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_VolumetricSnowFog.mat");
            if (matGpu == null && matParallax == null && matFog == null) return;

            if (VRCSnowEditorUI.DrawSectionHeader("PanelQuickAtmos", "常用画面微调", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                bool hasGpuVis = matGpu != null && matGpu.HasProperty("_ShadowVisibility");
                bool hasParVis = matParallax != null && matParallax.HasProperty("_ShadowVisibility");
                if (hasGpuVis || hasParVis)
                {
                    float curVis = hasGpuVis ? matGpu.GetFloat("_ShadowVisibility") : matParallax.GetFloat("_ShadowVisibility");
                    bool mixedVis = hasGpuVis && hasParVis && !Mathf.Approximately(curVis, matParallax.GetFloat("_ShadowVisibility"));
                    bool prevMixed = EditorGUI.showMixedValue;
                    EditorGUI.showMixedValue = mixedVis;
                    EditorGUI.BeginChangeCheck();
                    float nextVis = VRCSnowEditorUI.DrawSoftSlider(
                        new GUIContent("暗部雪花亮度", "同时调近景雪花和远景雪幕在暗处的亮度，越低夜景越自然。"),
                        curVis, 0.08f, 1.0f, 0.08f, 1.0f);
                    EditorGUI.showMixedValue = prevMixed;
                    if (EditorGUI.EndChangeCheck())
                    {
                        if (hasGpuVis)
                        {
                            Undo.RecordObject(matGpu, "Edit _ShadowVisibility");
                            matGpu.SetFloat("_ShadowVisibility", nextVis);
                            EditorUtility.SetDirty(matGpu);
                        }
                        if (hasParVis)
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
                    VRCSnowEditorUI.DrawMatSoftSlider(matFog, "_PointLightHaloStrength", "灯光雪雾光晕", 0f, 4.0f,
                        "响应点光、聚光灯与 VRCLV 光源，右侧可手输至 12.0。", 0f, 12.0f);
                    VRCSnowEditorUI.DrawMatSoftSlider(matFog, "_LocalLightTintStrength", "局部光染色", 0f, 2.5f,
                        "跟随 VRCLV / 光探针染色，右侧可手输至 6.0。", 0f, 6.0f);
                    VRCSnowEditorUI.DrawMatSoftSlider(matFog, "_GroundDriftDensity", "贴地吹雪密度", 0f, 0.35f,
                        "右侧可手输至 1.2。", 0f, 1.2f);
                }

                if (matParallax != null)
                {
                    VRCSnowEditorUI.DrawMatSoftSlider(matParallax, "_ShellDensity", "远景雪幕密度", 0f, 4.0f,
                        "右侧可手输至 12.0。", 0f, 12.0f);
                }

                EditorGUILayout.EndVertical();
            }
        }
    }
}
#endif
