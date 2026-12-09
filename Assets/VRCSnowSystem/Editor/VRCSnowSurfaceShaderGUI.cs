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
            if (VRCSnowEditorUI.DrawSectionHeader("SnowAccum", "积雪分布", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawProp(materialEditor, props, "_UseRoofOcclusion", "屋顶自动防雪");
                if (!isTerrain)
                {
                    DrawProp(materialEditor, props, "_UseLocalUV", "移动物体锁 UV");
                    DrawProp(materialEditor, props, "_UseTriplanar", "三平面映射 (Triplanar)");
                }
                DrawProp(materialEditor, props, "_SnowScale", "平铺缩放");
                DrawProp(materialEditor, props, "_SnowCoverage", "积雪覆盖");
                DrawProp(materialEditor, props, "_SnowThickness", "积雪厚度");
                DrawProp(materialEditor, props, "_SlopeCutoff", "坡度阈值");
                DrawProp(materialEditor, props, "_SlopeFalloff", "坡度过渡");
                DrawProp(materialEditor, props, "_WindBuildupMul", "迎风挂雪");
                DrawProp(materialEditor, props, "_TransitionSharpness", "边缘锐度");
                DrawProp(materialEditor, props, "_BreakupIntensity", "噪点破型");
                DrawProp(materialEditor, props, "_CreviceFill", "缝隙填充");
                DrawProp(materialEditor, props, "_HeightOffset", "高度偏置");
                if (isTerrain) DrawProp(materialEditor, props, "_SnowDisplaceHeight", "地形雪堆隆起 (m)");
                EditorGUILayout.EndVertical();
            }

            // 3. Snow Optics & Sparkle
            if (VRCSnowEditorUI.DrawSectionHeader("SnowOptics", "雪面质感与星闪", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawProp(materialEditor, props, "_SnowColor", "雪面颜色");
                DrawProp(materialEditor, props, "_SnowShadowTint", "暗部冷色调");
                DrawProp(materialEditor, props, "_SnowSmoothness", "光滑度");
                DrawProp(materialEditor, props, "_SnowNormalScale", "大法线起伏");
                DrawProp(materialEditor, props, "_PowderNormalScale", "细颗粒法线");
                DrawProp(materialEditor, props, "_SnowFlatten", "底面压平");
                DrawProp(materialEditor, props, "_SubsurfaceStrength", "背光散射");
                DrawProp(materialEditor, props, "_SnowVelvet", "绒感柔亮");
                DrawProp(materialEditor, props, "_WetEdgeDarken", "湿边压暗");
                DrawProp(materialEditor, props, "_IceGlazeStrength", "缝隙微冰反光");
                VRCSnowEditorUI.DrawDivider();
                DrawProp(materialEditor, props, "_GlimmerIntensity", "星闪强度");
                DrawProp(materialEditor, props, "_GlimmerDensity", "星闪密度");
                DrawProp(materialEditor, props, "_GlimmerThreshold", "星闪阈值");
                EditorGUILayout.EndVertical();
            }

            // 3b. Persistent Avatar-Snow Footprint Trail & 3D Sink
            if (VRCSnowEditorUI.DrawSectionHeader("SnowFootprints", "踩雪脚印与凹陷", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawProp(materialEditor, props, "_FootprintStrength", "脚印显影强度");
                if (!isTerrain) DrawProp(materialEditor, props, "_EnableVertexSink", "顶点凹陷");
                DrawProp(materialEditor, props, "_FootprintSinkDepth", "下陷深度 (m)");
                DrawProp(materialEditor, props, "_FootprintRimHeight", "边缘挤雪 (m)");
                DrawProp(materialEditor, props, "_DeepSnowLiftMul", "深雪抬升倍率");
                DrawProp(materialEditor, props, "_HideBelowGround", "室内自动沉入隐藏");
                DrawProp(materialEditor, props, "_TessFactor", "曲面细分倍率");
                DrawProp(materialEditor, props, "_TessMaxDist", "细分距离 (m)");
                EditorGUILayout.EndVertical();
            }

            // 4. Snow Core Textures & Fallback
            if (VRCSnowEditorUI.DrawSectionHeader("SnowMaps", "雪效贴图与设置", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawTexLine(materialEditor, props, "_SnowMaskTex", "积雪遮罩图 (RGBA)");
                DrawTexLine(materialEditor, props, "_SnowNormalTex", "雪坡法线");
                DrawTexLine(materialEditor, props, "_SnowPowderNormalTex", "细粉法线");
                DrawTexLine(materialEditor, props, "_SnowGlintDictTex", "星闪字典贴图");
                VRCSnowEditorUI.DrawDivider();
                DrawProp(materialEditor, props, "_FallbackSnow", "无主控预览积雪量");
                materialEditor.EnableInstancingField();
                materialEditor.RenderQueueField();
                EditorGUILayout.EndVertical();
            }

            if (EditorGUI.EndChangeCheck())
            {
                for (int i = 0; i < materialEditor.targets.Length; i++)
                {
                    if (materialEditor.targets[i] != null) EditorUtility.SetDirty(materialEditor.targets[i]);
                }
            }
        }

        internal static bool HasAnyMissingSnowMaps(Object[] targets)
        {
            if (targets == null) return false;
            for (int i = 0; i < targets.Length; i++)
            {
                Material m = targets[i] as Material;
                if (m == null) continue;
                if ((m.HasProperty("_SnowMaskTex") && m.GetTexture("_SnowMaskTex") == null)
                    || (m.HasProperty("_SnowNormalTex") && m.GetTexture("_SnowNormalTex") == null)
                    || (m.HasProperty("_SnowPowderNormalTex") && m.GetTexture("_SnowPowderNormalTex") == null)
                    || (m.HasProperty("_SnowGlintDictTex") && m.GetTexture("_SnowGlintDictTex") == null))
                {
                    return true;
                }
            }
            return false;
        }

        private static void DrawTopToolbar(MaterialEditor editor, Material mat, bool isTerrain)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(isTerrain ? "VRCSnow 地形积雪" : "VRCSnow 积雪表面", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("补全雪效贴图", EditorStyles.miniButtonLeft, GUILayout.Width(86f)))
            {
                AutoFillSnowTextures(editor.targets);
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("控制面板", EditorStyles.miniButtonRight, GUILayout.Width(64f)))
            {
                VRCSnowControlPanelWindow.OpenWindow();
            }
            EditorGUILayout.EndHorizontal();

            if (HasAnyMissingSnowMaps(editor.targets))
            {
                EditorGUILayout.HelpBox("缺少雪效公用贴图，点击右上角「补全雪效贴图」填入。", MessageType.Warning);
            }
        }

        public static void AutoFillSnowTextures(Object[] targets)
        {
            if (targets == null) return;
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] is Material m) AutoFillSnowTextures(m);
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

            EditorGUI.BeginChangeCheck();

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("VRCSnow 积雪植物", EditorStyles.boldLabel);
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
                if (main != null) materialEditor.TextureScaleOffsetProperty(main);
                DrawP(materialEditor, props, "_Cutoff", "镂空阈值");
                DrawP(materialEditor, props, "_Glossiness", "叶片光滑度");
                DrawP(materialEditor, props, "_Metallic", "基础金属度");
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("FolWind", "积雪压弯与风摆", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawP(materialEditor, props, "_UseRoofOcclusion", "屋顶下自动防雪并静止");
                DrawP(materialEditor, props, "_SnowWeightDroop", "积雪下垂 (m)");
                DrawP(materialEditor, props, "_WindSwayStrength", "风摆幅度 (m)");
                DrawP(materialEditor, props, "_WindFlutterFreq", "摇摆频率");
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("FolSnow", "叶片挂雪与透射", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawP(materialEditor, props, "_SnowColor", "顶面挂雪色");
                DrawP(materialEditor, props, "_SnowShadowTint", "冰霜冷色调");
                DrawP(materialEditor, props, "_SnowCoverage", "挂雪覆盖率");
                DrawP(materialEditor, props, "_SnowFrostRim", "叶缘冰霜比例");
                DrawP(materialEditor, props, "_SnowSmoothness", "挂雪光滑度");
                DrawP(materialEditor, props, "_TranslucencyColor", "背光透射色");
                DrawP(materialEditor, props, "_TranslucencyStrength", "背光透射强度");
                DrawP(materialEditor, props, "_FallbackSnow", "无主控预览积雪量");
                VRCSnowEditorUI.DrawDivider();
                materialEditor.EnableInstancingField();
                materialEditor.RenderQueueField();
                EditorGUILayout.EndVertical();
            }

            if (EditorGUI.EndChangeCheck())
            {
                for (int i = 0; i < materialEditor.targets.Length; i++)
                {
                    if (materialEditor.targets[i] != null) EditorUtility.SetDirty(materialEditor.targets[i]);
                }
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
            GUILayout.Label("VRCSnow 积雪叠加层", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("补全雪效贴图", EditorStyles.miniButtonLeft, GUILayout.Width(86f)))
            {
                VRCSnowSurfaceShaderGUI.AutoFillSnowTextures(materialEditor.targets);
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("控制面板", EditorStyles.miniButtonRight, GUILayout.Width(64f)))
            {
                VRCSnowControlPanelWindow.OpenTab(1);
            }
            EditorGUILayout.EndHorizontal();

            if (VRCSnowSurfaceShaderGUI.HasAnyMissingSnowMaps(materialEditor.targets))
            {
                EditorGUILayout.HelpBox("缺少雪效公用贴图，点击右上角「补全雪效贴图」填入。", MessageType.Warning);
            }

            if (VRCSnowEditorUI.DrawSectionHeader("OvAccum", "积雪分布", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawO(materialEditor, props, "_OverlayOpacity", "叠加不透明度");
                DrawO(materialEditor, props, "_UseRoofOcclusion", "屋顶自动防雪");
                DrawO(materialEditor, props, "_UseLocalUV", "移动物体锁 UV");
                DrawO(materialEditor, props, "_UseTriplanar", "三平面映射 (Triplanar)");
                DrawO(materialEditor, props, "_Cull", "背面剔除");
                VRCSnowEditorUI.DrawDivider();
                DrawO(materialEditor, props, "_SnowScale", "平铺缩放");
                DrawO(materialEditor, props, "_SnowCoverage", "积雪覆盖");
                DrawO(materialEditor, props, "_SnowThickness", "积雪厚度");
                DrawO(materialEditor, props, "_SlopeCutoff", "坡度阈值");
                DrawO(materialEditor, props, "_SlopeFalloff", "坡度过渡");
                DrawO(materialEditor, props, "_WindBuildupMul", "迎风挂雪");
                DrawO(materialEditor, props, "_TransitionSharpness", "边缘锐度");
                DrawO(materialEditor, props, "_BreakupIntensity", "噪点破型");
                DrawO(materialEditor, props, "_CreviceFill", "缝隙填充");
                DrawO(materialEditor, props, "_HeightOffset", "高度偏置");
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("OvOptics", "雪面质感与脚印", true))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawO(materialEditor, props, "_SnowColor", "雪面颜色");
                DrawO(materialEditor, props, "_SnowShadowTint", "暗部冷色调");
                DrawO(materialEditor, props, "_SnowSmoothness", "光滑度");
                DrawO(materialEditor, props, "_SnowNormalScale", "大法线起伏");
                DrawO(materialEditor, props, "_PowderNormalScale", "细颗粒法线");
                DrawO(materialEditor, props, "_SubsurfaceStrength", "背光散射");
                DrawO(materialEditor, props, "_SnowVelvet", "绒感柔亮");
                DrawO(materialEditor, props, "_ContactEdgeDarken", "边缘压暗");
                VRCSnowEditorUI.DrawDivider();
                DrawO(materialEditor, props, "_GlimmerIntensity", "星闪强度");
                DrawO(materialEditor, props, "_GlimmerDensity", "星闪密度");
                DrawO(materialEditor, props, "_GlimmerThreshold", "星闪阈值");
                DrawO(materialEditor, props, "_FootprintStrength", "脚印强度");
                EditorGUILayout.EndVertical();
            }

            if (VRCSnowEditorUI.DrawSectionHeader("OvMaps", "雪效贴图与设置", false))
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawTexO(materialEditor, props, "_SnowMaskTex", "积雪遮罩图 (RGBA)");
                DrawTexO(materialEditor, props, "_SnowNormalTex", "雪坡法线");
                DrawTexO(materialEditor, props, "_SnowPowderNormalTex", "细粉法线");
                DrawTexO(materialEditor, props, "_SnowGlintDictTex", "星闪字典贴图");
                VRCSnowEditorUI.DrawDivider();
                DrawO(materialEditor, props, "_FallbackSnow", "无主控预览积雪量");
                materialEditor.EnableInstancingField();
                materialEditor.RenderQueueField();
                EditorGUILayout.EndVertical();
            }

            if (EditorGUI.EndChangeCheck())
            {
                for (int i = 0; i < materialEditor.targets.Length; i++)
                {
                    if (materialEditor.targets[i] != null) EditorUtility.SetDirty(materialEditor.targets[i]);
                }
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
