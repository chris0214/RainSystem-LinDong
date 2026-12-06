#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Native-Unity-styled ShaderGUI for VRCSnow/Surface/LitSnowSurface and VRCSnow/Terrain/LitSnowTerrain.
    /// Includes one-click auto-fill of snow masks & powder normal textures.
    /// </summary>
    public class VRCSnowSurfaceShaderGUI : ShaderGUI
    {
        private const string TexDir = "Assets/VRCSnowSystem/Textures";
        private const string SnowMaskPath = TexDir + "/T_VRCSnow_SurfaceMasks.png";
        private const string SnowNormalPath = TexDir + "/T_VRCSnow_SurfaceNormal.png";
        private const string SnowPowderPath = TexDir + "/T_VRCSnow_PowderMicroN.png";
        private const string SnowGlintPath = TexDir + "/T_VRCSnow_GlintDict.png";

        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] props)
        {
            Material mat = materialEditor.target as Material;
            if (mat == null)
            {
                base.OnGUI(materialEditor, props);
                return;
            }

            bool isTerrain = mat.HasProperty("_Control");
            EditorGUI.BeginChangeCheck();

            DrawTopToolbar(materialEditor, mat, isTerrain);

            // 1. Base Surface / Terrain Layers
            if (VRCSnowEditorUI.DrawSectionHeader(isTerrain ? "TerrainBase" : "SurfBase", isTerrain ? "地形图层法线" : "基础表面", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                if (isTerrain)
                {
                    EditorGUILayout.LabelField("地形贴图由 Unity Terrain 组件自动绑定，此处可微调 4 层法线凹凸。", VRCSnowEditorUI.WordWrapMiniStyle);
                    DrawProp(materialEditor, props, "_NormalScale0", "图层 0 法线");
                    DrawProp(materialEditor, props, "_NormalScale1", "图层 1 法线");
                    DrawProp(materialEditor, props, "_NormalScale2", "图层 2 法线");
                    DrawProp(materialEditor, props, "_NormalScale3", "图层 3 法线");
                }
                else
                {
                    DrawSingleLineTexColor(materialEditor, props, "_MainTex", "_Color", "基础色 (Albedo)");
                    DrawSingleLineTexScale(materialEditor, props, "_BumpMap", "_BumpScale", "法线贴图");
                    MaterialProperty mainTex = FindProperty("_MainTex", props, false);
                    if (mainTex != null) materialEditor.TextureScaleOffsetProperty(mainTex);
                    EditorGUILayout.Space(2f);
                    DrawProp(materialEditor, props, "_Glossiness", "基础光滑度");
                    DrawProp(materialEditor, props, "_Metallic", "基础金属度");
                }
                EditorGUILayout.EndVertical();
            }

            // 2. Snow Accumulation & Windward Buildup
            if (VRCSnowEditorUI.DrawSectionHeader("SnowAccum", "积雪分布、迎风挂雪与破型", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawProp(materialEditor, props, "_UseRoofOcclusion", "屋顶与排除盒自动防积雪");
                if (!isTerrain)
                {
                    DrawProp(materialEditor, props, "_UseLocalUV", "移动物体锁 UV");
                    DrawProp(materialEditor, props, "_UseTriplanar", "三平面防斜面拉伸 (Triplanar)");
                }
                DrawProp(materialEditor, props, "_SnowScale", "世界积雪平铺尺度");
                DrawProp(materialEditor, props, "_SnowCoverage", "积雪覆盖倍率");
                DrawProp(materialEditor, props, "_SnowThickness", "积雪厚度倍率");
                DrawProp(materialEditor, props, "_SlopeCutoff", "坡度截止阈值");
                DrawProp(materialEditor, props, "_SlopeFalloff", "坡度过渡柔度");
                DrawProp(materialEditor, props, "_WindBuildupMul", "迎风面积雪权重");
                DrawProp(materialEditor, props, "_TransitionSharpness", "雪边锐利度");
                DrawProp(materialEditor, props, "_BreakupIntensity", "噪点破型强度");
                DrawProp(materialEditor, props, "_CreviceFill", "缝隙优先填充");
                DrawProp(materialEditor, props, "_HeightOffset", "积雪高度偏置 (Z Offset)");
                if (isTerrain) DrawProp(materialEditor, props, "_SnowDisplaceHeight", "可选地形柔和雪堆隆起 (m)");
                EditorGUILayout.EndVertical();
            }

            // 3. Snow Optics & VR World-Space Sparkle
            if (VRCSnowEditorUI.DrawSectionHeader("SnowOptics", "雪面质感与 VR 无眩晕微晶星闪", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawProp(materialEditor, props, "_SnowColor", "新雪表层色");
                DrawProp(materialEditor, props, "_SnowShadowTint", "暗部与次表面冰蓝色");
                DrawProp(materialEditor, props, "_SnowSmoothness", "雪面光滑度");
                DrawProp(materialEditor, props, "_SnowNormalScale", "宏观风吹雪法线起伏");
                DrawProp(materialEditor, props, "_PowderNormalScale", "近景细粉雪微颗粒法线");
                DrawProp(materialEditor, props, "_SnowFlatten", "底面凹凸压平度");
                DrawProp(materialEditor, props, "_SubsurfaceStrength", "冰蓝背光散射强度");
                DrawProp(materialEditor, props, "_SnowVelvet", "多孔雪绒逆向柔亮 (Velvet)");
                DrawProp(materialEditor, props, "_WetEdgeDarken", "雪边湿润暗砖/石润边");
                DrawProp(materialEditor, props, "_IceGlazeStrength", "缝隙寒冰微釉反光");
                VRCSnowEditorUI.DrawDivider();
                DrawProp(materialEditor, props, "_GlimmerIntensity", "Chermain 物理微晶星闪强度");
                DrawProp(materialEditor, props, "_GlimmerDensity", "晶粒密度");
                DrawProp(materialEditor, props, "_GlimmerThreshold", "星闪触发阈值");
                EditorGUILayout.EndVertical();
            }

            // 3b. Persistent Avatar-Snow Footprint Trail & 3D Sink
            if (VRCSnowEditorUI.DrawSectionHeader("SnowFootprints", "角色踩雪脚印与 3D 凹陷", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawProp(materialEditor, props, "_FootprintStrength", "脚印凹凸与暗部显影强度");
                if (!isTerrain) DrawProp(materialEditor, props, "_EnableVertexSink", "开启 3D 顶点凹陷（仅用于高密雪地网格）");
                DrawProp(materialEditor, props, "_FootprintSinkDepth", "3D 脚印下陷深度 (m)");
                DrawProp(materialEditor, props, "_FootprintRimHeight", "脚印外圈挤雪隆起 (m)");
                DrawProp(materialEditor, props, "_DeepSnowLiftMul", "1 米特厚物理深雪抬升倍率");
                DrawProp(materialEditor, props, "_HideBelowGround", "室内/屋檐下自动沉入地板隐藏");
                DrawProp(materialEditor, props, "_TessFactor", "DX11 自适应脚印曲面细分倍率 (1~8x)");
                DrawProp(materialEditor, props, "_TessMaxDist", "曲面细分生效距离 (m)");
                EditorGUILayout.EndVertical();
            }

            // 4. Snow Core Textures & Fallback
            if (VRCSnowEditorUI.DrawSectionHeader("SnowMaps", "雪效公用贴图、渲染队列与离线预览", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawTexLine(materialEditor, props, "_SnowMaskTex", "积雪遮罩打包图 (RGBA)");
                DrawTexLine(materialEditor, props, "_SnowNormalTex", "宏观雪坡法线");
                DrawTexLine(materialEditor, props, "_SnowPowderNormalTex", "近景糖粉微颗粒法线");
                DrawTexLine(materialEditor, props, "_SnowGlintDictTex", "Chermain 2020 星闪字典");
                VRCSnowEditorUI.DrawDivider();
                DrawProp(materialEditor, props, "_FallbackSnow", "无主控时预览积雪量");
                materialEditor.EnableInstancingField();
                materialEditor.RenderQueueField();
                EditorGUILayout.EndVertical();
            }

            if (EditorGUI.EndChangeCheck())
            {
                EditorUtility.SetDirty(mat);
            }
        }

        private static void DrawTopToolbar(MaterialEditor editor, Material mat, bool isTerrain)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(isTerrain ? "VRCSnow 4层地形积雪" : "VRCSnow 写实积雪表面", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("补全雪效贴图", EditorStyles.miniButtonLeft, GUILayout.Width(86f)))
            {
                AutoFillSnowTextures(mat);
            }
            if (GUILayout.Button("控制面板", EditorStyles.miniButtonRight, GUILayout.Width(64f)))
            {
                VRCSnowControlPanelWindow.OpenWindow();
            }
            EditorGUILayout.EndHorizontal();

            bool missingMaps = (mat.GetTexture("_SnowMaskTex") == null || mat.GetTexture("_SnowNormalTex") == null);
            if (missingMaps)
            {
                EditorGUILayout.HelpBox("缺少雪效公用贴图，点击右上角「补全雪效贴图」即可一键填入。", MessageType.Warning);
            }
        }

        public static void AutoFillSnowTextures(Material mat)
        {
            if (mat == null) return;
            Texture2D maskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SnowMaskPath);
            Texture2D normTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SnowNormalPath);
            Texture2D powdTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SnowPowderPath);
            Texture2D glntTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SnowGlintPath);
            Undo.RecordObject(mat, "Auto-Fill VRCSnow Textures");
            // Only fill missing (null) texture slots so user-customized snow textures are never overwritten!
            if (maskTex != null && mat.HasProperty("_SnowMaskTex") && mat.GetTexture("_SnowMaskTex") == null) mat.SetTexture("_SnowMaskTex", maskTex);
            if (normTex != null && mat.HasProperty("_SnowNormalTex") && mat.GetTexture("_SnowNormalTex") == null) mat.SetTexture("_SnowNormalTex", normTex);
            if (powdTex != null && mat.HasProperty("_SnowPowderNormalTex") && mat.GetTexture("_SnowPowderNormalTex") == null) mat.SetTexture("_SnowPowderNormalTex", powdTex);
            if (glntTex != null && mat.HasProperty("_SnowGlintDictTex") && mat.GetTexture("_SnowGlintDictTex") == null) mat.SetTexture("_SnowGlintDictTex", glntTex);
            EditorUtility.SetDirty(mat);
        }

        private static void DrawProp(MaterialEditor editor, MaterialProperty[] props, string name, string label)
        {
            MaterialProperty p = FindProperty(name, props, false);
            if (p != null) editor.ShaderProperty(p, label);
        }

        private static void DrawSingleLineTexColor(MaterialEditor editor, MaterialProperty[] props, string texName, string colName, string label)
        {
            MaterialProperty t = FindProperty(texName, props, false);
            MaterialProperty c = FindProperty(colName, props, false);
            if (t != null) editor.TexturePropertySingleLine(new GUIContent(label), t, c);
        }

        private static void DrawSingleLineTexScale(MaterialEditor editor, MaterialProperty[] props, string texName, string scaleName, string label)
        {
            MaterialProperty t = FindProperty(texName, props, false);
            MaterialProperty s = FindProperty(scaleName, props, false);
            if (t != null) editor.TexturePropertySingleLine(new GUIContent(label), t, s);
        }

        private static void DrawTexLine(MaterialEditor editor, MaterialProperty[] props, string texName, string label)
        {
            MaterialProperty t = FindProperty(texName, props, false);
            if (t != null) editor.TexturePropertySingleLine(new GUIContent(label), t);
        }
    }

    /// <summary>
    /// Native-Unity-styled ShaderGUI for VRCSnow/Foliage/LitSnowFoliage.
    /// </summary>
    public class VRCSnowFoliageShaderGUI : ShaderGUI
    {
        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] props)
        {
            Material mat = materialEditor.target as Material;
            if (mat == null)
            {
                base.OnGUI(materialEditor, props);
                return;
            }

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("VRCSnow 积雪植物与灌木", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("控制面板", EditorStyles.miniButton, GUILayout.Width(64f)))
            {
                VRCSnowControlPanelWindow.OpenWindow();
            }
            EditorGUILayout.EndHorizontal();

            if (VRCSnowEditorUI.DrawSectionHeader("FolBase", "叶片基础贴图", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                MaterialProperty main = FindProperty("_MainTex", props, false);
                MaterialProperty col = FindProperty("_Color", props, false);
                if (main != null) materialEditor.TexturePropertySingleLine(new GUIContent("叶片贴图 (RGBA)"), main, col);
                MaterialProperty bump = FindProperty("_BumpMap", props, false);
                MaterialProperty bScale = FindProperty("_BumpScale", props, false);
                if (bump != null) materialEditor.TexturePropertySingleLine(new GUIContent("叶脉法线"), bump, bScale);
                DrawP(materialEditor, props, "_Cutoff", "镂空阈值");
                DrawP(materialEditor, props, "_Glossiness", "叶片基础光滑度");
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("FolWind", "积雪压弯与寒风摇摆", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawP(materialEditor, props, "_UseRoofOcclusion", "屋顶与排除盒自动防雪静止");
                DrawP(materialEditor, props, "_SnowWeightDroop", "积雪负重枝叶下垂 (m)");
                DrawP(materialEditor, props, "_WindSwayStrength", "寒风摇摆幅度 (m)");
                DrawP(materialEditor, props, "_WindFlutterFreq", "摇摆频率");
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("FolSnow", "叶片挂雪与背光透射", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawP(materialEditor, props, "_SnowColor", "顶面挂雪色");
                DrawP(materialEditor, props, "_SnowShadowTint", "冰霜冷色调");
                DrawP(materialEditor, props, "_SnowCoverage", "叶片挂雪覆盖率");
                DrawP(materialEditor, props, "_SnowFrostRim", "叶缘冰霜比例");
                DrawP(materialEditor, props, "_SnowSmoothness", "挂雪光滑度");
                DrawP(materialEditor, props, "_TranslucencyColor", "背光透射色");
                DrawP(materialEditor, props, "_TranslucencyStrength", "背光透射强度");
                DrawP(materialEditor, props, "_FallbackSnow", "无主控时预览积雪量");
                EditorGUILayout.EndVertical();
            }
        }

        private static void DrawP(MaterialEditor ed, MaterialProperty[] props, string name, string label)
        {
            MaterialProperty p = FindProperty(name, props, false);
            if (p != null) ed.ShaderProperty(p, label);
        }
    }

    /// <summary>
    /// Native-Unity-styled ShaderGUI for VRCSnow/Overlay/SnowAccumOverlay (non-destructive overlay for lilToon / Poiyomi / custom shaders).
    /// </summary>
    public class VRCSnowOverlayShaderGUI : ShaderGUI
    {
        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] props)
        {
            Material mat = materialEditor.target as Material;
            if (mat == null)
            {
                base.OnGUI(materialEditor, props);
                return;
            }

            EditorGUI.BeginChangeCheck();

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("VRCSnow 非破坏式积雪叠加层", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("补全雪效贴图", EditorStyles.miniButtonLeft, GUILayout.Width(86f)))
            {
                VRCSnowSurfaceShaderGUI.AutoFillSnowTextures(mat);
            }
            if (GUILayout.Button("控制面板", EditorStyles.miniButtonRight, GUILayout.Width(64f)))
            {
                VRCSnowControlPanelWindow.OpenTab(1);
            }
            EditorGUILayout.EndHorizontal();

            bool missingMaps = (mat.GetTexture("_SnowMaskTex") == null || mat.GetTexture("_SnowNormalTex") == null);
            if (missingMaps)
            {
                EditorGUILayout.HelpBox("缺少雪效公用贴图，点击右上角「补全雪效贴图」即可一键填入。", MessageType.Warning);
            }

            if (VRCSnowEditorUI.DrawSectionHeader("OvAccum", "积雪覆盖、防雪遮挡与迎风挂雪", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawO(materialEditor, props, "_OverlayOpacity", "叠加层总显影强度");
                DrawO(materialEditor, props, "_UseRoofOcclusion", "屋顶、防雪空气墙与排除盒自动防积雪");
                DrawO(materialEditor, props, "_UseLocalUV", "移动物体锁 UV");
                DrawO(materialEditor, props, "_UseTriplanar", "三平面防斜面拉伸 (Triplanar)");
                DrawO(materialEditor, props, "_Cull", "剔除面 (双面模型可选 Off)");
                VRCSnowEditorUI.DrawDivider();
                DrawO(materialEditor, props, "_SnowScale", "世界积雪平铺尺度");
                DrawO(materialEditor, props, "_SnowCoverage", "积雪覆盖倍率");
                DrawO(materialEditor, props, "_SnowThickness", "积雪厚度倍率");
                DrawO(materialEditor, props, "_SlopeCutoff", "坡度截止阈值");
                DrawO(materialEditor, props, "_SlopeFalloff", "坡度过渡柔度");
                DrawO(materialEditor, props, "_WindBuildupMul", "迎风面积雪权重");
                DrawO(materialEditor, props, "_TransitionSharpness", "雪边锐利度");
                DrawO(materialEditor, props, "_BreakupIntensity", "噪点破型强度");
                DrawO(materialEditor, props, "_CreviceFill", "边缘偏置填充");
                DrawO(materialEditor, props, "_HeightOffset", "积雪高度偏置");
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("OvOptics", "雪面质感、星闪与脚印", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawO(materialEditor, props, "_SnowColor", "新雪表层色");
                DrawO(materialEditor, props, "_SnowShadowTint", "暗部与次表面冰蓝色");
                DrawO(materialEditor, props, "_SnowSmoothness", "雪面光滑度");
                DrawO(materialEditor, props, "_SnowNormalScale", "宏观风吹雪法线起伏");
                DrawO(materialEditor, props, "_PowderNormalScale", "近景细粉雪微颗粒法线");
                DrawO(materialEditor, props, "_SubsurfaceStrength", "冰蓝背光散射强度");
                DrawO(materialEditor, props, "_SnowVelvet", "多孔雪绒逆向柔亮");
                DrawO(materialEditor, props, "_ContactEdgeDarken", "雪边接触压暗");
                VRCSnowEditorUI.DrawDivider();
                DrawO(materialEditor, props, "_GlimmerIntensity", "Chermain 物理微晶星闪强度");
                DrawO(materialEditor, props, "_GlimmerDensity", "晶粒密度");
                DrawO(materialEditor, props, "_GlimmerThreshold", "星闪触发阈值");
                DrawO(materialEditor, props, "_FootprintStrength", "角色踩雪脚印显影强度");
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("OvMaps", "雪效贴图与离线预览", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawTexO(materialEditor, props, "_SnowMaskTex", "积雪遮罩打包图 (RGBA)");
                DrawTexO(materialEditor, props, "_SnowNormalTex", "宏观雪坡法线");
                DrawTexO(materialEditor, props, "_SnowPowderNormalTex", "近景糖粉微颗粒法线");
                DrawTexO(materialEditor, props, "_SnowGlintDictTex", "Chermain 2020 星闪字典");
                VRCSnowEditorUI.DrawDivider();
                DrawO(materialEditor, props, "_FallbackSnow", "无主控时预览积雪量");
                materialEditor.EnableInstancingField();
                materialEditor.RenderQueueField();
                EditorGUILayout.EndVertical();
            }

            if (EditorGUI.EndChangeCheck())
            {
                EditorUtility.SetDirty(mat);
            }
        }

        private static void DrawO(MaterialEditor ed, MaterialProperty[] props, string name, string label)
        {
            MaterialProperty p = FindProperty(name, props, false);
            if (p != null) ed.ShaderProperty(p, label);
        }

        private static void DrawTexO(MaterialEditor ed, MaterialProperty[] props, string name, string label)
        {
            MaterialProperty p = FindProperty(name, props, false);
            if (p != null) ed.TexturePropertySingleLine(new GUIContent(label), p);
        }
    }
}
#endif
