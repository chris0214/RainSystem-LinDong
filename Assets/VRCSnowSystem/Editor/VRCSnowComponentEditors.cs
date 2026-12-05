#if UNITY_EDITOR
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Clean, progressive-disclosure Inspector for VRCSnowWeatherController.
    /// </summary>
    [CustomEditor(typeof(VRCSnowWeatherController))]
    public class VRCSnowWeatherControllerEditor : UnityEditor.Editor
    {
        private static readonly string[] CloudSkyModes = { "独立运行", "驱动 CloudSky / Lite", "跟随 CloudSky / Lite" };
        private static readonly string[] QualityLabels = { "极致 (Ultra)", "均衡 (Balanced)", "VR 轻量 (Lite)" };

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
            if (VRCSnowEditorUI.DrawSectionHeader("InspWeather", "基础降雪与风场", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawField("targetSnowIntensity", "降雪强度", "目标空中降雪强度（0 ~ 1）。");
                DrawField("snowDensityMultiplier", "密度倍率", "GPU 双壳循环雪盒与 6 层远景雪幕密度倍率（0.2 ~ 6.0x，4.6x 以上呈现密集暴风雪）。");
                DrawField("targetDriftIntensity", "贴地吹雪强度", "贴地风吹雪烟强度（0 ~ 1）。");
                DrawField("targetWindVelocity", "目标风速 (m/s)", "世界空间风向与风速矢量。");
                DrawField("targetTurbulence", "湍流紊乱度", "空中雪花乱舞与阵风涡流幅度（0 ~ 2）。");
                DrawField("targetSkyAmbientTint", "冬日环境色调", "雪雾与雪花的环境冷暖色调。");
                DrawField("targetSubsurfaceBoost", "冰蓝背光增益", "雪花与积雪次表面背光散射增益。");
                EditorGUILayout.EndVertical();
            }

            // 2. Surface Accumulation & Style
            if (VRCSnowEditorUI.DrawSectionHeader("InspAccum", "地面积雪与风格控制", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawField("autoAccumulateFromSnowfall", "随降雪自动积雪/融雪", "关闭后可手动固定积雪量（如「雪后放晴」场景）。");
                if (!ctrl.autoAccumulateFromSnowfall)
                {
                    DrawField("manualSnowAccumulation", "手动积雪量", "手动锁定的地表积雪覆盖率（0 ~ 1）。");
                }
                DrawField("startPreAccumulated", "进场即已积雪", "勾选后世界加载瞬间直接处于积雪状态，无需等待慢慢堆积。");
                DrawField("windBuildupWeight", "迎风面积雪权重", "让迎风山坡与建筑迎风侧自然挂雪。");
                DrawField("globalSnowCoverage", "全局积雪覆盖率 (斑驳 ↔ 铺满)", "0.6=零星薄霜，1.0=自然斑驳石板，1.6~2.0=100% 铺满无缝雪毯。");
                DrawField("globalSnowThickness", "全局积雪厚度 (薄霜 ↔ 厚雪)", "同步控制底面压平度、雪边隆起厚度、地形/雪床厚度与脚印深浅。");
                DrawField("deepSnowDepthMeters", "特厚物理深雪 (0 ~ 1.0 米)", "0.0m=常规雪景，0.4m=齐小腿，0.7m=齐膝，1.0m=1米齐腰厚雪（屋顶雪帽与地形同步长厚）。");
                SerializedProperty walkProp = serializedObject.FindProperty("deepSnowWalkMode");
                if (walkProp != null)
                {
                    walkProp.intValue = EditorGUILayout.Popup(
                        new GUIContent("深雪行走模式", "趟雪开深沟：脚留在真地面犁出最高 0.88m 深沟；踩在雪顶：抬升可行走雪面碰撞体，适合小个子模型。"),
                        Mathf.Clamp(walkProp.intValue, 0, 1),
                        new[] { "0 - 趟雪埋腿开深沟 (Wade-Through)", "1 - 踩在厚雪顶上 (Walk-On-Top)" });
                }
                DrawField("roofSnowCapMaxScaleY", "1 米深雪屋顶雪帽倍增", "特厚深雪推到 1.0 米时，联动 3D 屋顶雪帽的纵向长厚倍率。");
                DrawField("globalGlimmerIntensity", "全局雪晶星闪", "调节全场景雪地微晶星闪总强度。");
                DrawField("globalBreakupContrast", "全局雪边破型", "调节积雪边缘自然噪点破型对比度。");
                EditorGUILayout.EndVertical();
            }

            // 3. Roof Occlusion & Mask Zones
            if (VRCSnowEditorUI.DrawSectionHeader("InspOcc", "屋顶防漏雪与 3D 排除盒", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawField("useOverheadOcclusion", "启用顶视防漏雪深度图", "自动让室内地板、家具与盆栽不落雪也不积雪。");
                DrawField("lockOcclusionToWorldCenter", "锁定世界中心（远距不漏雪）", "适合 ≤96×96m 的中小地图：固定覆盖全场景，无论走多远或拉多远视口，远方凉亭/屋檐下都永不漏雪。");
                if (ctrl.lockOcclusionToWorldCenter)
                {
                    DrawField("worldOcclusionCenter", "世界锁定中心坐标", "防漏雪深度相机固定的世界中心点。");
                }
                DrawField("staticWorldOcclusion", "静态建筑按需深度模式 (省性能)", "普通静态建筑世界推荐开启：仅在出生、传送或移动超过阈值时拍深度图，平时 0 次额外相机渲染。");
                DrawField("staticOcclusionMoveThreshold", "静态模式位移刷新阈值 (m)", "角色离开上次拍摄中心超过该距离时自动补拍顶视深度图。");
                DrawField("occlusionOrthoSize", "防漏雪覆盖半径 (m)", "顶视深度相机半宽（默认 48m = 96×96m 超大覆盖区域）。");
                DrawField("occlusionResolution", "深度图分辨率", "推荐 2048（在 96×96m 范围内保持 4.68cm 超清屋檐精度）。");
                DrawField("occlusionSurfaceBias", "表面高度容差 (m)", "微调屋檐边缘判断偏置。");
                DrawField("occlusionVerticalSoftness", "边缘垂直柔过渡 (m)", "软化屋檐阴影下的雪缘过渡。");
                VRCSnowEditorUI.DrawDivider();
                DrawField("maskZones", "3D 排除/融雪盒 (最多 4 个)", "拖入 VRCSnowMaskZone 物体，手动融化室内走廊、篝火或暖廊附近积雪与地面结冰。");
                EditorGUILayout.EndVertical();
            }

            // 3b. Persistent Avatar-Snow Footprints & Puff
            if (VRCSnowEditorUI.DrawSectionHeader("InspFootprints", "多人角色踩雪脚印与扬雪粒子", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawField("enableFootprints", "启用角色踩雪脚印", "支持全房间多人同步踩雪凹痕、鞋纹法线与 DX11 硬件曲面细分。");
                DrawField("footprintSpanMeters", "脚印跟随覆盖范围 (m)", "1024×1024 缓冲对应的正方形边长（默认 11m = 1.07cm/px 超精细精度）。");
                DrawField("footprintRadiusMeters", "靴印半径 (m)", "单只雪地靴印基础半径。");
                DrawField("footprintRefillRate", "新雪回填速率", "下雪时旧脚印被风雪慢慢填平的速度。");
                DrawField("footSnowPuffBurstCount", "迈步扬雪粒子数", "室外雪地迈步时每次踢起的雪粉粒子数（室内自动静默）。");
                EditorGUILayout.EndVertical();
            }

            // 4. CloudSky & Network & Quality
            if (VRCSnowEditorUI.DrawSectionHeader("InspSync", "天空联动、多人同步与本地画质", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                SerializedProperty modeProp = serializedObject.FindProperty("cloudSkySyncMode");
                modeProp.intValue = EditorGUILayout.Popup("CloudSky 联动模式", modeProp.intValue, CloudSkyModes);
                DrawField("linkedSkyMaterial", "指定天空盒材质 (可选)", "留空自动使用 RenderSettings.skybox。");
                DrawField("directionalSkyLight", "场景主方向光", "用于世界体检参考及太阳光联动。");
                DrawField("driveCloudSkySnowChannel", "写入 _WeatherPrecip.y", "仅在你的 CloudSky 支持 _WeatherPrecip.y 降雪通道时开启。");
                VRCSnowEditorUI.DrawDivider();
                DrawField("syncWeatherOverNetwork", "开启全房间天气同步", "仅在切换天气时按需同步，零持续网络带宽占用。");
                SerializedProperty qProp = serializedObject.FindProperty("qualityTier");
                qProp.intValue = EditorGUILayout.Popup("本地画质档位 (不同步)", qProp.intValue, QualityLabels);
                EditorGUILayout.EndVertical();
            }

            // 5. Internal Rig References (collapsed by default)
            if (VRCSnowEditorUI.DrawSectionHeader("InspRig", "内部组件与速率配置 (高级)", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawField("snowTransitionSpeed", "天气过渡速率", "降雪强度切换平滑速度。");
                DrawField("snowAccumulateSpeed", "积雪堆积速率", "自然下雪时地表积雪变厚的速度。");
                DrawField("snowMeltSpeed", "停雪融化速率", "晴朗后地表积雪消融速度。");
                VRCSnowEditorUI.DrawDivider();
                DrawField("snowRigAnchor", "SnowRigAnchor", "跟随玩家的雪景网格根节点。");
                DrawField("heroEmitterAnchor", "HeroEmitterAnchor", "近景英雄雪花粒子发射锚点。");
                DrawField("gpuSnowVolumeRenderer", "GPU 循环雪盒渲染器", "主力 72k 双壳雪片零 CPU 降雪网格。");
                DrawField("parallaxSnowShellsRenderer", "远景视差雪幕渲染器", "6 层同心雪幕 + 天顶层（含 4.8m 暴风雪近幕）。");
                DrawField("driftingSnowRenderer", "旧版贴地吹雪渲染器", "仅在开启旧版公告板吹雪时使用。");
                DrawField("useLegacyBillboardDrift", "启用旧版公告板吹雪 (默认关)", "v1.4+ 已改用 3D Raymarch 贴地体积风雪烟，一般保持关闭。");
                DrawField("volumetricSnowFogRenderer", "3D 体积雪雾渲染器", "蓝噪声 Raymarch + 远景解析高度雾。");
                DrawField("heroSnowflakeParticles", "近景英雄雪花粒子", "仅 Ultra 档启用的近景细节雪花。");
                DrawField("maxHeroEmission", "英雄雪花最大发射率", "Ultra 档近景雪花发射上限。");
                DrawField("footSnowPuffParticles", "脚步踢雪粉粒子", "室外雪地迈步扬雪粒子系统。");
                DrawField("footprintTrailA", "脚印双缓冲 RT A", "RT_VRCSnow_FootprintA (1024×1024)。");
                DrawField("footprintTrailB", "脚印双缓冲 RT B", "RT_VRCSnow_FootprintB (1024×1024)。");
                DrawField("footprintAccumulateMaterial", "脚印累加材质", "M_VRCSnow_FootprintAccumulate。");
                DrawField("occlusionDepthCamera", "顶视深度相机", "2048×2048 正交防漏雪深度相机。");
                DrawField("occlusionDepthTexture", "顶视深度贴图", "RT_VRCSnow_HeightDepth (2048×2048)。");
                DrawField("deepSnowBlanketRenderers", "1 米深雪毯渲染器列表", "特厚深雪 > 0.015m 时自动显示的曲面细分深雪毯。");
                DrawField("deepSnowWalkColliderRoots", "踩雪顶碰撞体列表", "切到「踩在厚雪顶上」时随深雪高度同步升降的可行走碰撞体。");
                DrawField("deepSnowRoofCaps", "联动屋顶雪帽列表", "随特厚深雪同步长厚的 3D 屋顶/墙头雪帽。");
                DrawField("editorFallbackTarget", "编辑态跟随目标 (可选)", "无本地玩家时的回退跟踪点。");
                EditorGUILayout.EndVertical();
            }

            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                if (Application.isPlaying)
                {
                    ctrl.SetWeatherState(
                        ctrl.targetSnowIntensity,
                        ctrl.snowDensityMultiplier,
                        ctrl.targetDriftIntensity,
                        ctrl.targetWindVelocity,
                        ctrl.targetTurbulence,
                        ctrl.targetSkyAmbientTint,
                        ctrl.targetSubsurfaceBoost,
                        ctrl.autoAccumulateFromSnowfall,
                        ctrl.manualSnowAccumulation);
                    ctrl.SetSnowCoverageAndThickness(ctrl.globalSnowCoverage, ctrl.globalSnowThickness);
                    ctrl.SetDeepSnowSettings(ctrl.deepSnowDepthMeters, ctrl.deepSnowWalkMode);
                    ctrl.SetQualityTier(ctrl.qualityTier);
                    ctrl.SetRoofOcclusionEnabled(ctrl.useOverheadOcclusion);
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
            idx.intValue = EditorGUILayout.Popup("交互触发动作", Mathf.Clamp(idx.intValue, 0, ActionNames.Length - 1), ActionNames);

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

            EditorGUILayout.LabelField("VRCSnow 斜坡屋顶随机落雪粉", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("沿局部 X 轴屋檐线随机触发雪块滑落与顺风雪粉雾；支持随风速加速触发。", VRCSnowEditorUI.WordWrapMiniStyle);

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("weatherController"), new GUIContent("雪天主控"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("enableShedding"), new GUIContent("启用自动随机落雪粉"));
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
                if (GUILayout.Button("立即测试触发一次落雪粉 (Play Mode)", GUILayout.Height(24f)))
                {
                    shed.TriggerShedNow();
                }
            }
        }
    }
}
#endif
