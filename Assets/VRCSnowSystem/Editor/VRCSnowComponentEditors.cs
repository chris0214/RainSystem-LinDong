#if UNITY_EDITOR
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.Udon;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Clean, progressive-disclosure Inspector for VRCSnowWeatherController.
    /// </summary>
    [CustomEditor(typeof(VRCSnowWeatherController))]
    public class VRCSnowWeatherControllerEditor : UnityEditor.Editor
    {
        private static readonly string[] CloudSkyModes = { "独立运行", "驱动 CloudSky / Lite", "跟随 CloudSky / Lite" };
        private static readonly string[] QualityLabels = { "高 (Ultra)", "中 (Balanced)", "低 (Lite)" };

        public override void OnInspectorGUI()
        {
            if (UdonSharpGUI.DrawDefaultUdonSharpBehaviourHeader(target)) return;

            VRCSnowWeatherController ctrl = (VRCSnowWeatherController)target;
            serializedObject.Update();

            EditorGUILayout.Space(2f);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("VRCSnow 雪天主控", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("打开控制面板", EditorStyles.miniButton, GUILayout.Width(84f)))
            {
                VRCSnowControlPanelWindow.OpenWindow();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUI.BeginChangeCheck();

            // 1. Core Weather
            if (VRCSnowEditorUI.DrawSectionHeader("InspWeather", "降雪与风场", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawField("targetSnowIntensity", "降雪强度", "目标空中降雪强度（0 ~ 1）。");
                VRCSnowEditorUI.DrawSoftProperty(serializedObject.FindProperty("snowDensityMultiplier"), "雪量倍率", "右侧可手输至 12.0。", 0.2f, 6.0f, 0.1f, 12.0f);
                DrawField("targetDriftIntensity", "贴地吹雪", "贴地吹雪强度（0 ~ 1）。");
                DrawField("targetWindVelocity", "风向风速 (m/s)", "世界空间风向与风速。");
                VRCSnowEditorUI.DrawSoftProperty(serializedObject.FindProperty("targetTurbulence"), "风场扰动", "右侧可手输至 6.0。", 0f, 2f, 0f, 6.0f);
                DrawField("targetSkyAmbientTint", "环境色调", "雪雾与雪花的环境色调。");
                VRCSnowEditorUI.DrawSoftProperty(serializedObject.FindProperty("targetSubsurfaceBoost"), "背光增益", "右侧可手输至 6.0。", 0f, 3f, 0f, 6.0f);
                EditorGUILayout.EndVertical();
            }

            // 2. Surface Accumulation & Style
            if (VRCSnowEditorUI.DrawSectionHeader("InspAccum", "地面积雪", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                SerializedProperty autoAccumProp = serializedObject.FindProperty("autoAccumulateFromSnowfall");
                bool showManualAccum = autoAccumProp != null && !autoAccumProp.boolValue;
                DrawField("autoAccumulateFromSnowfall", "随降雪自动积雪", "关闭后可手动固定积雪量。");
                if (showManualAccum)
                {
                    DrawField("manualSnowAccumulation", "手动积雪量", "手动锁定的地表积雪量（0 ~ 1）。");
                }
                DrawField("startPreAccumulated", "进场即已积雪", "进入世界时直接处于积雪状态。");
                DrawField("windBuildupWeight", "迎风挂雪", "迎风坡面与建筑侧面挂雪权重。");
                VRCSnowEditorUI.DrawSoftProperty(serializedObject.FindProperty("globalSnowCoverage"), "积雪覆盖", "右侧可手输至 4.0。", 0f, 2f, 0f, 4.0f);
                VRCSnowEditorUI.DrawSoftProperty(serializedObject.FindProperty("globalSnowThickness"), "积雪厚度", "右侧可手输至 4.0。", 0f, 2f, 0f, 4.0f);
                DrawField("deepSnowDepthMeters", "深雪厚度 (m)", "0 ~ 1.0 米深雪厚度。");
                SerializedProperty walkProp = serializedObject.FindProperty("deepSnowWalkMode");
                if (walkProp != null)
                {
                    walkProp.intValue = EditorGUILayout.Popup(
                        new GUIContent("行走方式", "趟雪开沟或踩在雪顶上。"),
                        Mathf.Clamp(walkProp.intValue, 0, 1),
                        new[] { "趟雪", "踩雪顶" });
                }
                DrawField("roofSnowCapMaxScaleY", "屋顶雪帽增厚倍率", "深雪模式下屋顶雪帽的高度倍率。");
                VRCSnowEditorUI.DrawSoftProperty(serializedObject.FindProperty("globalGlimmerIntensity"), "雪面星闪", "右侧可手输至 6.0。", 0f, 2f, 0f, 6.0f);
                DrawField("globalBreakupContrast", "边缘破型", "积雪边缘破型对比度。");
                EditorGUILayout.EndVertical();
            }

            // 3. Roof Occlusion & Mask Zones
            float prevOccHeight = ctrl.occlusionCameraHeight;
            if (VRCSnowEditorUI.DrawSectionHeader("InspOcc", "屋顶防雪与排除盒", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawField("useOverheadOcclusion", "屋顶防漏雪", "自动遮挡室内地板和屋檐下的降雪与积雪。");
                SerializedProperty lockCenterProp = serializedObject.FindProperty("lockOcclusionToWorldCenter");
                bool showLockCenter = lockCenterProp != null && lockCenterProp.boolValue;
                DrawField("lockOcclusionToWorldCenter", "锁定世界中心", "中小型地图推荐开启，固定覆盖全场景。");
                if (showLockCenter)
                {
                    DrawField("worldOcclusionCenter", "锁定中心坐标", "防漏雪深度相机固定的中心点。");
                }
                DrawField("staticWorldOcclusion", "静态按需刷新", "普通静态世界推荐开启，移动超出阈值才补拍深度图。");
                DrawField("staticOcclusionMoveThreshold", "位移刷新阈值 (m)", "角色移动超过该距离后自动刷新深度图。");
                DrawField("occlusionOrthoSize", "防雪半径 (m)", "顶视深度相机半宽（默认 48m）。");
                DrawField("occlusionCameraHeight", "相机高度 (m)", "顶视深度相机高出地面的距离（默认 64m）。");
                DrawField("occlusionResolution", "深度图分辨率", "推荐 2048。");
                DrawField("occlusionSurfaceBias", "高度容差 (m)", "屋檐高度判定容差。");
                DrawField("occlusionVerticalSoftness", "边缘柔过渡 (m)", "屋檐下方雪缘的垂直过渡距离。");
                VRCSnowEditorUI.DrawDivider();
                DrawField("maskZones", "局部融雪盒 (最多 4 个)", "拖入 VRCSnowMaskZone 控制篝火、暖廊等局部无雪区。");
                EditorGUILayout.EndVertical();
            }

            // 3b. Persistent Avatar-Snow Footprints & Puff
            if (VRCSnowEditorUI.DrawSectionHeader("InspFootprints", "踩雪脚印与扬雪", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawField("enableFootprints", "启用踩雪脚印", "多人同步踩雪凹痕。");
                DrawField("footprintSpanMeters", "脚印范围 (m)", "脚印贴图跟随覆盖的正方形边长。");
                DrawField("footprintRadiusMeters", "脚印半径 (m)", "单只鞋印基础半径。");
                DrawField("footprintRefillRate", "回填速度", "下雪时旧脚印慢慢填平的速度。");
                DrawField("footSnowPuffBurstCount", "扬雪粒子数", "室外雪地迈步踢起的雪粉数量。");
                EditorGUILayout.EndVertical();
            }

            // 4. CloudSky & Network & Quality
            if (VRCSnowEditorUI.DrawSectionHeader("InspSync", "联动、同步与画质", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                SerializedProperty modeProp = serializedObject.FindProperty("cloudSkySyncMode");
                if (modeProp != null)
                {
                    modeProp.intValue = EditorGUILayout.Popup("CloudSky 联动模式", Mathf.Clamp(modeProp.intValue, 0, CloudSkyModes.Length - 1), CloudSkyModes);
                }
                DrawField("linkedSkyMaterial", "指定天空盒材质", "留空自动使用 RenderSettings.skybox。");
                DrawField("directionalSkyLight", "场景主方向光", "用于世界体检参考及太阳光联动。");
                DrawField("driveCloudSkySnowChannel", "写入 _WeatherPrecip.y", "仅在你的 CloudSky 支持 _WeatherPrecip.y 降雪通道时开启。");
                VRCSnowEditorUI.DrawDivider();
                DrawField("syncWeatherOverNetwork", "开启全房间天气同步", "仅切换天气时同步，平时不占带宽。");
                SerializedProperty qProp = serializedObject.FindProperty("qualityTier");
                if (qProp != null)
                {
                    qProp.intValue = EditorGUILayout.Popup("本地画质档位", Mathf.Clamp(qProp.intValue, 0, QualityLabels.Length - 1), QualityLabels);
                }
                EditorGUILayout.EndVertical();
            }

            // 5. Internal Rig References (collapsed by default)
            if (VRCSnowEditorUI.DrawSectionHeader("InspRig", "内部组件与速率 (高级)", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawField("snowTransitionSpeed", "天气过渡速率", "降雪强度切换平滑速度。");
                DrawField("snowAccumulateSpeed", "积雪堆积速率", "自然下雪时地表积雪变厚的速度。");
                DrawField("snowMeltSpeed", "停雪融化速率", "晴朗后地表积雪消融速度。");
                VRCSnowEditorUI.DrawDivider();
                DrawField("snowRigAnchor", "SnowRigAnchor", "跟随玩家的雪景网格根节点。");
                DrawField("heroEmitterAnchor", "HeroEmitterAnchor", "近景特写雪花粒子发射锚点。");
                DrawField("gpuSnowVolumeRenderer", "GPU 体积雪花渲染器", "主降雪体积网格渲染器。");
                DrawField("parallaxSnowShellsRenderer", "远景视差雪幕渲染器", "多层同心雪幕与天顶层。");
                DrawField("driftingSnowRenderer", "旧版贴地吹雪渲染器", "仅开启旧版贴地吹雪时使用。");
                DrawField("useLegacyBillboardDrift", "旧版贴地吹雪", "默认使用体积风雪烟，一般保持关闭。");
                DrawField("volumetricSnowFogRenderer", "体积雪雾渲染器", "体积雪雾与远景高度雾。");
                DrawField("heroSnowflakeParticles", "近景特写雪花粒子", "仅高画质档启用的近景雪花粒子。");
                DrawField("maxHeroEmission", "近景雪花发射上限", "高画质档近景雪花最大发射率。");
                DrawField("footSnowPuffParticles", "脚步扬雪粒子", "室外雪地迈步扬雪粒子系统。");
                DrawField("footprintTrailA", "脚印缓冲 RT A", "RT_VRCSnow_FootprintA。");
                DrawField("footprintTrailB", "脚印缓冲 RT B", "RT_VRCSnow_FootprintB。");
                DrawField("footprintAccumulateMaterial", "脚印累加材质", "M_VRCSnow_FootprintAccumulate。");
                DrawField("occlusionDepthCamera", "防雪深度相机", "正交顶视防漏雪深度相机。");
                DrawField("occlusionDepthTexture", "防雪深度贴图", "RT_VRCSnow_HeightDepth。");
                DrawField("deepSnowBlanketRenderers", "深雪毯渲染器列表", "深雪 > 0.015m 时自动显示的深雪毯。");
                DrawField("deepSnowWalkColliderRoots", "踩雪顶碰撞体列表", "切到「踩雪顶」时随深雪高度升降的碰撞体。");
                DrawField("deepSnowRoofCaps", "联动屋顶雪帽列表", "随深雪同步增厚的屋顶与墙头雪帽。");
                DrawField("editorFallbackTarget", "编辑态跟随目标", "无本地玩家时的回退跟踪点。");
                EditorGUILayout.EndVertical();
            }

            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                if (!Mathf.Approximately(prevOccHeight, ctrl.occlusionCameraHeight) && ctrl.occlusionDepthCamera != null)
                {
                    float reqFar = Mathf.Max(200f, ctrl.occlusionCameraHeight + 120f);
                    if (ctrl.occlusionDepthCamera.farClipPlane < reqFar)
                    {
                        Undo.RecordObject(ctrl.occlusionDepthCamera, "Sync VRCSnow Occlusion FarClip");
                        ctrl.occlusionDepthCamera.farClipPlane = reqFar;
                        EditorUtility.SetDirty(ctrl.occlusionDepthCamera);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(ctrl.occlusionDepthCamera);
                        if (ctrl.occlusionDepthCamera.gameObject.scene.IsValid())
                        {
                            EditorSceneManager.MarkSceneDirty(ctrl.occlusionDepthCamera.gameObject.scene);
                        }
                    }
                }
                if (Application.isPlaying)
                {
                    VRCSnowEditorPresets.SyncProxyToRunningUdon(ctrl);
                }
                else
                {
                    UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
                    VRCSnowSceneViewPreview.MarkDirty();
                    SceneView.RepaintAll();
                }
            }
        }

        private void DrawField(string propName, string label, string tooltip)
        {
            SerializedProperty p = serializedObject.FindProperty(propName);
            if (p != null)
            {
                EditorGUILayout.PropertyField(p, new GUIContent(label, tooltip), true);
            }
        }
    }

    [CustomEditor(typeof(VRCSnowMaskZone))]
    public class VRCSnowMaskZoneEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (UdonSharpGUI.DrawDefaultUdonSharpBehaviourHeader(target)) return;

            VRCSnowMaskZone zone = (VRCSnowMaskZone)target;
            serializedObject.Update();

            EditorGUILayout.LabelField("VRCSnow 3D 排除 / 融雪盒", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("直接用位移、Y 轴旋转和缩放手柄摆放，并拖入主控的 maskZones 数组即可（最多 4 个）。", VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("maskEnabled"), new GUIContent("启用排除盒"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("boxSize"), new GUIContent("基础尺寸 (m)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("edgeFalloff"), new GUIContent("边缘融雪羽化 (m)"));

            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                UdonSharpEditorUtility.CopyProxyToUdon(zone);
                VRCSnowSceneViewPreview.MarkDirty();
                SceneView.RepaintAll();
            }
        }
    }

    [CustomEditor(typeof(VRCSnowPresetPedestal))]
    public class VRCSnowPresetPedestalEditor : UnityEditor.Editor
    {
        private static readonly string[] ActionNames =
        {
            "0 - 晴朗融雪 (Clear)",
            "1 - 微雪 (Light)",
            "2 - 阵雪 (Flurries)",
            "3 - 大雪 (Heavy)",
            "4 - 暴风雪 (Blizzard)",
            "5 - 雪雾 (Foggy)",
            "6 - 雪后放晴 (Clear Snowy Ground)",
            "7 - 切换屋顶防漏雪遮挡",
            "8 - 切换本地画质档位"
        };

        public override void OnInspectorGUI()
        {
            if (UdonSharpGUI.DrawDefaultUdonSharpBehaviourHeader(target)) return;

            VRCSnowPresetPedestal ped = (VRCSnowPresetPedestal)target;
            serializedObject.Update();

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("weatherController"), new GUIContent("雪天主控"));
            SerializedProperty idx = serializedObject.FindProperty("presetActionIndex");
            if (idx != null)
            {
                idx.intValue = EditorGUILayout.Popup("交互触发动作", Mathf.Clamp(idx.intValue, 0, ActionNames.Length - 1), ActionNames);
            }

            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                UdonSharpEditorUtility.CopyProxyToUdon(ped);
            }
        }
    }

    [CustomEditor(typeof(VRCSnowRoofSnowShed))]
    public class VRCSnowRoofSnowShedEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (UdonSharpGUI.DrawDefaultUdonSharpBehaviourHeader(target)) return;

            VRCSnowRoofSnowShed shed = (VRCSnowRoofSnowShed)target;
            serializedObject.Update();

            EditorGUILayout.LabelField("VRCSnow 屋顶落雪粉", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("沿局部 X 轴屋檐线随机触发雪块滑落与雪粉雾，风越大越频繁。", VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("weatherController"), new GUIContent("雪天主控"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("enableShedding"), new GUIContent("启用屋顶落雪粉"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("eaveWidth"), new GUIContent("屋檐线长度 (m)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("minSnowToShed"), new GUIContent("最低起落积雪量"));
            EditorGUILayout.Space(2f);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("minIntervalSeconds"), new GUIContent("最短间隔 (秒)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("maxIntervalSeconds"), new GUIContent("最长间隔 (秒)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("windFrequencyBoost"), new GUIContent("大风触发加速倍率"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("windVelocityFollow"), new GUIContent("雪粉顺风飘移系数"));
            EditorGUILayout.Space(2f);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("powderCascadeParticles"), new GUIContent("落雪碎块粒子系统"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("mistPlumeParticles"), new GUIContent("飘散雪粉雾粒子系统"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("minPowderBurst"), new GUIContent("单次雪块最少粒子"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("maxPowderBurst"), new GUIContent("单次雪块最多粒子"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("minMistBurst"), new GUIContent("单次雪雾最少粒子"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("maxMistBurst"), new GUIContent("单次雪雾最多粒子"));

            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                UdonSharpEditorUtility.CopyProxyToUdon(shed);
                SceneView.RepaintAll();
            }

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                if (GUILayout.Button("测试触发", GUILayout.Height(24f)))
                {
                    UdonBehaviour ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(shed);
                    if (ub != null) ub.SendCustomEvent("TriggerShedNow");
                    else shed.TriggerShedNow();
                }
            }
        }
    }
}
#endif
