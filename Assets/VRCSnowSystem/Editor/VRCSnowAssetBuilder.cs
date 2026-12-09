#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRCSnow.Editor
{
    /// <summary>
    /// One-click zero-dependency Unity asset & prefab builder for VRCSnowSystem v1.0.
    /// Generates all procedural snow meshes (GPU Volume Flakes, Parallax Snow Shells,
    /// Ground Drift Grid), 3D Volume Noise asset, Overhead Depth RenderTexture,
    /// all core & CC0 preset materials, and ready-to-drag Prefabs with clean native GUIDs.
    /// </summary>
    public static class VRCSnowAssetBuilder
    {
        public const string ReleaseVersion = "v1.2.4";
        public const string RootDir = "Assets/VRCSnowSystem";
        public const string TexDir = RootDir + "/Textures";
        public const string MatDir = RootDir + "/Materials";
        public const string ModelDir = RootDir + "/Models";
        public const string PrefabDir = RootDir + "/Prefabs";
        public const string PresetDir = RootDir + "/Presets/PolyHavenCC0";
        public const string PresetTexDir = PresetDir + "/Textures";

        public const string RigPrefabPath = PrefabDir + "/VRCSnowWeatherRig.prefab";
        public const string MaskZonePrefabPath = PrefabDir + "/VRCSnowMaskZone.prefab";
        public const string NoSnowBlockerPrefabPath = PrefabDir + "/VRCSnowNoSnowBlocker.prefab";
        public const string RoofSnowShedPrefabPath = PrefabDir + "/VRCSnowRoofSnowShed.prefab";
        public const string DeepSnowPackPrefabPath = PrefabDir + "/VRCSnowDeepSnowPack.prefab";

        private static bool _resetExistingToDefaults;
        private static readonly List<string> _missingShaders = new List<string>();

        [MenuItem("Tools/VRCSnow/一键生成核心资产与预制体", false, 5)]
        public static void BuildAllCoreAssetsMenu()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("VRCSnow 生成资产", "请先退出运行模式（Play Mode）后再生成或重建资产。", "知道了");
                return;
            }
            BuildAllCoreAssets(true, false);
        }

        [MenuItem("Tools/VRCSnow/重置默认材质与预制体（覆盖）", false, 6)]
        public static void ResetAllCoreAssetsMenu()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("VRCSnow 重置资产", "请先退出运行模式（Play Mode）后再重置默认材质与预制体。", "知道了");
                return;
            }
            bool ok = EditorUtility.DisplayDialog(
                "确认重置默认材质与预制体",
                "此操作会将以下文件覆盖恢复为出厂默认值（无法 Ctrl+Z 撤销）：\n\n" +
                "• Assets/VRCSnowSystem/Materials/*.mat\n" +
                "• Assets/VRCSnowSystem/Presets/PolyHavenCC0/*.mat\n" +
                "• Assets/VRCSnowSystem/Prefabs/VRCSnow*.prefab\n\n" +
                "如果只是补全缺失资产，请改点「一键生成核心资产与预制体」。确定要覆盖重置吗？",
                "确认覆盖重置", "取消");
            if (!ok) return;
            BuildAllCoreAssets(true, true);
        }

        public static void BuildAllCoreAssets(bool showDialog, bool resetToDefaults = false)
        {
            if (Application.isPlaying)
            {
                Debug.LogWarning("[VRCSnow] BuildAllCoreAssets aborted: exit Play Mode before rebuilding project assets.");
                return;
            }
            _resetExistingToDefaults = resetToDefaults;
            _missingShaders.Clear();
            try
            {

            EnsureDir(TexDir);
            EnsureDir(MatDir);
            EnsureDir(PrefabDir);
            EnsureDir(PresetDir);

            // 0. Ensure UdonSharpProgramAsset (.asset) files exist and compile cleanly before saving prefabs
            if (!EnsureUdonProgramAssetsCompiled())
            {
                string msg = "[VRCSnow] 检测到 UdonSharp 脚本存在编译错误，已中止资产与预制体生成，请先修复 Console 中的报错。";
                Debug.LogError(msg);
                if (showDialog)
                {
                    EditorUtility.DisplayDialog("VRCSnow 生成中止", msg, "确定");
                }
                return;
            }

            // 1. Ensure 3D volume texture asset exists (from baked bytes or procedural fallback)
            Texture3D volTex = EnsureVolumeNoise3D();

            // 2. Ensure 2048x2048 Depth RenderTexture & 1024x1024 Ping-Pong Avatar Footprint Trail RTs exist
            RenderTexture depthRT = EnsureDepthRenderTexture();
            RenderTexture fpTrailA = EnsureFootprintRenderTexture("RT_VRCSnow_FootprintA");
            RenderTexture fpTrailB = EnsureFootprintRenderTexture("RT_VRCSnow_FootprintB");

            // 3. Build procedural meshes (72k dual-box GPU snow volume, 6-shell parallax + zenith, ground drift grid, 1m deep snow blanket)
            Mesh volumeMesh = BuildGpuSnowVolumeMesh(72000);
            Mesh parallaxMesh = BuildParallaxSnowShellsMesh();
            Mesh driftMesh = BuildDriftingSnowGridMesh(280);
            Mesh deepBlanketMesh = BuildDeepSnowBlanketMesh(44f, 116);

            // 4. Load core baked textures (Houdini 22 photographic flecks, powder micro-grain, Chermain glint dict, ground ice & Blue Noise)
            Texture2D flakeAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_FlakeAtlas.png");
            Texture2D bokehAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_BokehAtlas.png");
            Texture2D surfaceMasks = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_SurfaceMasks.png");
            Texture2D surfaceNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_SurfaceNormal.png");
            Texture2D powderMicroN = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_PowderMicroN.png");
            Texture2D glintDict = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_GlintDict.png");
            Texture2D driftCloud = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_DriftCloud.png");
            Texture2D blueNoise64 = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_BlueNoise64.png");
            Texture2D groundIceMasks = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_GroundIce_Masks.png");
            Texture2D groundIceN = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_GroundIce_N.png");
            Texture2D windowIceMasks = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_WindowIce_Masks.png");
            Texture2D windowIceN = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_VRCSnow_WindowIce_N.png");

            // 5. Create / update all core materials with calibrated v1.5 photorealistic defaults
            Material matGpuSnow = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_GpuSnowVolume.mat", "VRCSnow/Particle/GpuSnowVolume", m =>
            {
                if (flakeAtlas != null) m.SetTexture("_FlakeAtlas", flakeAtlas);
                if (bokehAtlas != null) m.SetTexture("_BokehAtlas", bokehAtlas);
                if (volTex != null) m.SetTexture("_VolumeNoise3D", volTex);
                m.SetColor("_TintColor", new Color(0.95f, 0.97f, 1.0f, 0.90f));
                m.SetVector("_VolumeSize", new Vector4(14.5f, 10.5f, 14.5f, 0f));
                m.SetFloat("_FlakeSizeMin", 0.0058f);
                m.SetFloat("_FlakeSizeMax", 0.0175f);
                m.SetFloat("_DistantSizeBoost", 0.30f);
                m.SetFloat("_FakeDoFDistance", 0.62f);
                m.SetFloat("_GlimmerIntensity", 0.25f);
                m.SetFloat("_LightResponse", 0.92f);
                m.SetFloat("_SubsurfaceStrength", 0.55f);
                m.SetFloat("_ShadowVisibility", 0.62f);
            });

            Material matHero = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_HeroSnowflake.mat", "VRCSnow/Particle/HeroSnowflake", m =>
            {
                if (flakeAtlas != null) m.SetTexture("_FlakeAtlas", flakeAtlas);
                if (bokehAtlas != null) m.SetTexture("_BokehAtlas", bokehAtlas);
                if (volTex != null) m.SetTexture("_VolumeNoise3D", volTex);
                m.SetColor("_TintColor", new Color(0.95f, 0.97f, 1.0f, 0.88f));
                m.SetFloat("_FakeDoFDistance", 0.55f);
                m.SetFloat("_GlimmerIntensity", 0.30f);
                m.SetFloat("_CrystalRowOnly", 0.0f);
            });

            Material matFootPuff = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_FootSnowPuff.mat", "VRCSnow/Particle/HeroSnowflake", m =>
            {
                if (flakeAtlas != null) m.SetTexture("_FlakeAtlas", flakeAtlas);
                if (bokehAtlas != null) m.SetTexture("_BokehAtlas", bokehAtlas);
                if (volTex != null) m.SetTexture("_VolumeNoise3D", volTex);
                m.SetColor("_TintColor", new Color(0.90f, 0.93f, 0.97f, 0.72f));
                m.SetFloat("_NearClipFade", 0.12f);
                m.SetFloat("_FakeDoFDistance", 0.22f);
                m.SetFloat("_FarFadeDistance", 12.0f);
                m.SetFloat("_GlimmerIntensity", 0.15f);
                m.SetFloat("_CrystalRowOnly", 0.0f);
                m.SetFloat("_UseRoofOcclusion", 0.0f);
                m.SetFloat("_GateBySnowfall", 0.0f);
            });

            Material matRoofShedPowder = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_RoofShedPowder.mat", "VRCSnow/Particle/HeroSnowflake", m =>
            {
                if (flakeAtlas != null) m.SetTexture("_FlakeAtlas", flakeAtlas);
                if (bokehAtlas != null) m.SetTexture("_BokehAtlas", bokehAtlas);
                if (volTex != null) m.SetTexture("_VolumeNoise3D", volTex);
                m.SetColor("_TintColor", new Color(0.95f, 0.97f, 1.0f, 0.88f));
                m.SetFloat("_NearClipFade", 0.16f);
                m.SetFloat("_FakeDoFDistance", 0.35f);
                m.SetFloat("_FarFadeDistance", 36.0f);
                m.SetFloat("_SoftParticleFade", 2.4f);
                m.SetFloat("_SubsurfaceStrength", 0.65f);
                m.SetFloat("_GlimmerIntensity", 0.24f);
                m.SetFloat("_CrystalRowOnly", 0.0f);
                m.SetFloat("_UseRoofOcclusion", 0.0f);
                m.SetFloat("_GateBySnowfall", 0.0f);
            });

            Material matRoofShedMist = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_RoofShedMist.mat", "VRCSnow/Particle/HeroSnowflake", m =>
            {
                if (flakeAtlas != null) m.SetTexture("_FlakeAtlas", flakeAtlas);
                if (bokehAtlas != null) m.SetTexture("_BokehAtlas", bokehAtlas);
                if (volTex != null) m.SetTexture("_VolumeNoise3D", volTex);
                m.SetColor("_TintColor", new Color(0.92f, 0.96f, 1.0f, 0.56f));
                m.SetFloat("_NearClipFade", 0.22f);
                m.SetFloat("_FakeDoFDistance", 28.0f);
                m.SetFloat("_FarFadeDistance", 38.0f);
                m.SetFloat("_SoftParticleFade", 1.8f);
                m.SetFloat("_SubsurfaceStrength", 0.85f);
                m.SetFloat("_GlimmerIntensity", 0.12f);
                m.SetFloat("_CrystalRowOnly", 0.0f);
                m.SetFloat("_UseRoofOcclusion", 0.0f);
                m.SetFloat("_GateBySnowfall", 0.0f);
            });

            Material matParallax = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_ParallaxSnowShells.mat", "VRCSnow/Atmosphere/ParallaxSnowShells", m =>
            {
                if (flakeAtlas != null) m.SetTexture("_FlakeAtlas", flakeAtlas);
                if (volTex != null) m.SetTexture("_VolumeNoise3D", volTex);
                m.SetColor("_TintColor", new Color(0.93f, 0.96f, 1.0f, 0.78f));
                m.SetFloat("_ShellDensity", 2.0f);
                m.SetFloat("_HorizontalTiling", 116.0f);
                m.SetFloat("_VerticalTiling", 64.0f);
                m.SetFloat("_FallSpeed", 1.45f);
                m.SetFloat("_LightResponse", 0.95f);
                m.SetFloat("_SubsurfaceStrength", 0.65f);
                m.SetFloat("_ShadowVisibility", 0.62f);
            });

            Material matDrift = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_DriftingSnow.mat", "VRCSnow/Atmosphere/DriftingSnow", m =>
            {
                if (driftCloud != null) m.SetTexture("_DriftCloudTex", driftCloud);
                if (volTex != null) m.SetTexture("_VolumeNoise3D", volTex);
            });

            Material matFog = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_VolumetricSnowFog.mat", "VRCSnow/Atmosphere/VolumetricSnowFog", m =>
            {
                if (volTex != null) m.SetTexture("_FogVolume3D", volTex);
                if (blueNoise64 != null) m.SetTexture("_BlueNoiseTex", blueNoise64);
                m.SetFloat("_FogDensity", 0.045f);
                m.SetFloat("_NearMarchRange", 40.0f);
                m.SetFloat("_LocalLightTintStrength", 1.05f);
                m.SetFloat("_GroundDriftDensity", 0.11f);
                m.SetFloat("_GroundDriftHeight", 1.65f);
                m.SetFloat("_GroundDriftScale", 0.055f);
                m.SetFloat("_GroundDriftSpeed", 0.85f);
                m.SetFloat("_GroundDriftNearFade", 2.00f);
            });

            Material matFpAccum = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_FootprintAccumulate.mat", "VRCSnow/Internal/FootprintAccumulate", null);

            CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_FrostedWindow.mat", "VRCSnow/Props/FrostedWindow", m =>
            {
                Texture2D winMasks = windowIceMasks != null ? windowIceMasks : groundIceMasks;
                Texture2D winNorm  = windowIceN != null ? windowIceN : groundIceN;
                if (winMasks != null) m.SetTexture("_IceMasksTex", winMasks);
                if (winNorm != null) m.SetTexture("_IceNormalTex", winNorm);
                m.enableInstancing = false;
                m.SetFloat("_IceTiling", 0.85f);
                m.SetFloat("_IceDetailScale", 2.60f);
                m.SetFloat("_IceParallaxDepth", 0.016f);
                m.SetColor("_GlassTint", new Color(1.0f, 1.0f, 1.0f, 1f));
                m.SetColor("_IceDeepTint", new Color(0.96f, 0.98f, 1.0f, 1f));
                m.SetColor("_FrostColor", new Color(0.97f, 0.98f, 0.99f, 1f));
                m.SetFloat("_FrostAmount", 0.62f);
                m.SetFloat("_MinFrostBase", 0.25f);
                m.SetFloat("_IceVariation", 0.88f);
                m.SetFloat("_EdgeFrostBias", 0.58f);
                m.SetFloat("_UsePaneUVEdge", 1.0f);
                m.SetFloat("_CrustDetail", 1.05f);
                m.SetFloat("_BeadStrength", 0.72f);
                m.SetFloat("_NormalStrength", 0.92f);
                m.SetFloat("_RefractionStrength", 0.020f);
                m.SetFloat("_BlurStrength", 0.0052f);
                m.SetFloat("_IceDispersion", 0.0003f);
                m.SetFloat("_FrostOpacity", 0.24f);
                m.SetFloat("_BacklitTranslucency", 0.24f);
                m.SetFloat("_GlassReflection", 0.36f);
                m.SetFloat("_FresnelStrength", 0.22f);
                m.SetFloat("_SparkleStrength", 0.72f);
                m.SetFloat("_MaxGrabHDR", 6.0f);
                m.SetFloat("_RandomSeed", 13.7f);
                m.SetFloat("_LinkVRCSnowWeather", 1.0f);
            });

            CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_RefractiveIcicle.mat", "VRCSnow/Props/RefractiveIcicle", m =>
            {
                if (groundIceN != null) m.SetTexture("_IceNormalTex", groundIceN);
                if (groundIceMasks != null) m.SetTexture("_IceMasksTex", groundIceMasks);
                m.SetColor("_IceTint", new Color(0.95f, 0.98f, 1.0f, 1f));
                m.SetColor("_DeepRimTint", new Color(0.54f, 0.68f, 0.82f, 1f));
                m.SetColor("_CoreFrostTint", new Color(0.96f, 0.98f, 1.0f, 1f));
                m.SetColor("_SnowCollarTint", new Color(0.94f, 0.96f, 0.98f, 1f));
                m.SetFloat("_DetailTiling", 2.8f);
                m.SetFloat("_DetailNormalScale", 0.62f);
                m.SetFloat("_RefractionStrength", 0.026f);
                m.SetFloat("_IceDispersion", 0.0014f);
                m.SetFloat("_CoreCloudiness", 0.22f);
                m.SetFloat("_SnowCollarStrength", 0.58f);
                m.SetFloat("_FresnelStrength", 1.25f);
                m.SetFloat("_SpecularStrength", 1.60f);
                m.SetFloat("_SubsurfaceStrength", 0.82f);
                m.SetFloat("_MaxGrabHDR", 8.0f);
                m.SetFloat("_LinkVRCSnowWeather", 1.0f);
                m.SetFloat("_InvertUVY", 0.0f);
                m.SetFloat("_MinIcicleScale", 0.25f);
                m.SetFloat("_FallbackFreeze", 0.88f);
            });

            Material matNoSnowBlocker = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_NoSnowBlocker.mat", "VRCSnow/Utility/NoSnowBlocker", m =>
            {
                m.enableInstancing = true;
                m.SetColor("_EditorColor", new Color(0.38f, 0.82f, 1.0f, 0.16f));
                m.SetColor("_EditorEdgeColor", new Color(0.58f, 0.92f, 1.0f, 0.78f));
            });

            CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_SnowOverlay.mat", "VRCSnow/Overlay/SnowAccumOverlay", m =>
            {
                m.enableInstancing = true;
                if (surfaceMasks != null) m.SetTexture("_SnowMaskTex", surfaceMasks);
                if (surfaceNormal != null) m.SetTexture("_SnowNormalTex", surfaceNormal);
                if (powderMicroN != null) m.SetTexture("_SnowPowderNormalTex", powderMicroN);
                if (glintDict != null) m.SetTexture("_SnowGlintDictTex", glintDict);
                m.SetFloat("_OverlayOpacity", 1.0f);
                m.SetFloat("_UseRoofOcclusion", 1.0f);
                m.SetFloat("_UseTriplanar", 1.0f);
                m.SetFloat("_SnowScale", 0.14f);
                m.SetFloat("_SnowCoverage", 1.05f);
                m.SetFloat("_SnowThickness", 1.0f);
                m.SetFloat("_SlopeCutoff", 0.28f);
                m.SetFloat("_SlopeFalloff", 0.32f);
                m.SetFloat("_WindBuildupMul", 0.85f);
                m.SetFloat("_BreakupIntensity", 0.52f);
                m.SetFloat("_CreviceFill", 0.55f);
                ApplyCalibratedMatteSnowProps(m, false);
                m.SetFloat("_TransitionSharpness", 3.0f);
                m.SetFloat("_ContactEdgeDarken", 0.32f);
                m.SetFloat("_SnowLoftHeight", 0.0f);
                m.SetFloat("_FootprintStrength", 0.85f);
            });

            CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_GroundIce.mat", "VRCSnow/Surface/GroundIcePuddle", m =>
            {
                if (groundIceMasks != null) m.SetTexture("_IceMasksTex", groundIceMasks);
                if (groundIceN != null) m.SetTexture("_IceNormalTex", groundIceN);
                if (surfaceMasks != null) m.SetTexture("_SnowMaskTex", surfaceMasks);
                m.SetColor("_SurfaceTint", new Color(0.48f, 0.64f, 0.78f, 1f));
                m.SetColor("_DeepIceColor", new Color(0.045f, 0.085f, 0.135f, 1f));
                m.SetColor("_CrackColor", new Color(0.86f, 0.94f, 1.0f, 1f));
                m.SetColor("_BubbleColor", new Color(0.82f, 0.90f, 0.97f, 1f));
                m.SetColor("_SnowDustColor", new Color(0.86f, 0.90f, 0.94f, 1f));
                m.SetFloat("_IceTiling", 0.42f);
                m.SetFloat("_NormalScale", 0.58f);
                m.SetFloat("_ParallaxDepth", 0.085f);
                m.SetFloat("_CrackIntensity", 1.45f);
                m.SetFloat("_BubbleIntensity", 1.05f);
                m.SetFloat("_ScuffRoughness", 0.35f);
                m.SetFloat("_IceSmoothness", 0.96f);
                m.SetFloat("_ReflectionBoost", 0.72f);
                m.SetFloat("_SnowDustAmount", 0.88f);
                m.SetFloat("_UseRadialEdgeMask", 1.0f);
                m.SetFloat("_EdgeSoftness", 0.16f);
                m.SetFloat("_UseRoofOcclusion", 1.0f);
                m.SetFloat("_FallbackFreeze", 0.88f);
            });

            CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_SculptedSnowMesh.mat", "VRCSnow/Surface/LitSnowSurface", m =>
            {
                m.SetColor("_Color", new Color(0.81f, 0.84f, 0.89f, 1f));
                if (surfaceMasks != null) m.SetTexture("_SnowMaskTex", surfaceMasks);
                if (surfaceNormal != null) m.SetTexture("_SnowNormalTex", surfaceNormal);
                if (powderMicroN != null) m.SetTexture("_SnowPowderNormalTex", powderMicroN);
                if (glintDict != null) m.SetTexture("_SnowGlintDictTex", glintDict);
                m.SetFloat("_Glossiness", 0.14f);
                m.SetFloat("_Metallic", 0.0f);
                m.SetFloat("_UseRoofOcclusion", 0.0f);
                m.SetFloat("_UseTriplanar", 1.0f);
                m.SetFloat("_SnowScale", 0.18f);
                m.SetFloat("_SnowCoverage", 2.0f);
                m.SetFloat("_SlopeCutoff", -0.35f);
                m.SetFloat("_SlopeFalloff", 0.25f);
                m.SetFloat("_BreakupIntensity", 0.20f);
                m.SetFloat("_CreviceFill", 0.25f);
                ApplyCalibratedMatteSnowProps(m, false);
                m.SetFloat("_WetEdgeDarken", 0.0f);
                m.SetFloat("_IceGlazeStrength", 0.0f);
                m.SetFloat("_FootprintStrength", 0.85f);
                m.enableInstancing = true;
            });

            CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_InteractiveSnowBed.mat", "VRCSnow/Surface/LitSnowTessellated", m =>
            {
                m.SetColor("_Color", new Color(0.81f, 0.84f, 0.89f, 1f));
                if (surfaceMasks != null) m.SetTexture("_SnowMaskTex", surfaceMasks);
                if (surfaceNormal != null) m.SetTexture("_SnowNormalTex", surfaceNormal);
                if (powderMicroN != null) m.SetTexture("_SnowPowderNormalTex", powderMicroN);
                if (glintDict != null) m.SetTexture("_SnowGlintDictTex", glintDict);
                m.SetFloat("_Glossiness", 0.14f);
                m.SetFloat("_Metallic", 0.0f);
                m.SetFloat("_UseRoofOcclusion", 1.0f);
                m.SetFloat("_SnowScale", 0.16f);
                m.SetFloat("_SnowCoverage", 2.0f);
                m.SetFloat("_SlopeCutoff", -0.25f);
                m.SetFloat("_SlopeFalloff", 0.25f);
                m.SetFloat("_BreakupIntensity", 0.18f);
                m.SetFloat("_CreviceFill", 0.20f);
                ApplyCalibratedMatteSnowProps(m, true);
                m.SetFloat("_FootprintStrength", 1.15f);
                m.SetFloat("_FootprintSinkDepth", 0.105f);
                m.SetFloat("_FootprintRimHeight", 0.028f);
                m.SetFloat("_DeepSnowLiftMul", 0.72f);
                m.SetFloat("_HideBelowGround", 0.0f);
                m.SetFloat("_TessFactor", 5.5f);
                m.SetFloat("_TessMaxDist", 9.5f);
            });

            Material matDeepBlanket = CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_DeepSnowBlanket.mat", "VRCSnow/Surface/LitSnowTessellated", m =>
            {
                m.SetColor("_Color", new Color(0.81f, 0.84f, 0.89f, 1f));
                if (surfaceMasks != null) m.SetTexture("_SnowMaskTex", surfaceMasks);
                if (surfaceNormal != null) m.SetTexture("_SnowNormalTex", surfaceNormal);
                if (powderMicroN != null) m.SetTexture("_SnowPowderNormalTex", powderMicroN);
                if (glintDict != null) m.SetTexture("_SnowGlintDictTex", glintDict);
                m.SetFloat("_Glossiness", 0.14f);
                m.SetFloat("_Metallic", 0.0f);
                m.SetFloat("_UseRoofOcclusion", 1.0f);
                m.SetFloat("_SnowScale", 0.14f);
                m.SetFloat("_SnowCoverage", 2.0f);
                m.SetFloat("_SlopeCutoff", -0.35f);
                m.SetFloat("_SlopeFalloff", 0.25f);
                m.SetFloat("_BreakupIntensity", 0.14f);
                m.SetFloat("_CreviceFill", 0.18f);
                ApplyCalibratedMatteSnowProps(m, true);
                m.SetFloat("_FootprintStrength", 1.28f);
                m.SetFloat("_FootprintSinkDepth", 0.24f);
                m.SetFloat("_FootprintRimHeight", 0.055f);
                m.SetFloat("_DeepSnowLiftMul", 1.0f);
                m.SetFloat("_HideBelowGround", 1.0f);
                m.SetFloat("_TessFactor", 6.0f);
                m.SetFloat("_TessMaxDist", 11.5f);
            });

            CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_SnowTerrain.mat", "VRCSnow/Terrain/LitSnowTerrain", m =>
            {
                if (surfaceMasks != null) m.SetTexture("_SnowMaskTex", surfaceMasks);
                if (surfaceNormal != null) m.SetTexture("_SnowNormalTex", surfaceNormal);
                if (powderMicroN != null) m.SetTexture("_SnowPowderNormalTex", powderMicroN);
                if (glintDict != null) m.SetTexture("_SnowGlintDictTex", glintDict);
                ApplyCalibratedMatteSnowProps(m, false);
                m.SetFloat("_FootprintStrength", 1.0f);
                m.SetFloat("_FootprintSinkDepth", 0.085f);
                m.SetFloat("_FootprintRimHeight", 0.024f);
            });

            CreateOrUpdateMaterial(MatDir + "/M_VRCSnow_DemoSnowFoliage.mat", "VRCSnow/Foliage/LitSnowFoliage", m =>
            {
                m.SetColor("_Color", new Color(0.48f, 0.56f, 0.46f, 1f));
                m.SetColor("_SnowColor", new Color(0.84f, 0.87f, 0.91f, 1f));
                m.SetColor("_SnowShadowTint", new Color(0.56f, 0.64f, 0.75f, 1f));
                m.SetFloat("_SnowSmoothness", 0.16f);
                m.SetFloat("_TranslucencyStrength", 0.14f);
                m.enableInstancing = true;
            });

            // 6. Create / update 5 Poly Haven CC0 architectural snow presets (v1.5 Triplanar + Fearing brick-ledge + powder micro-grain!)
            BuildPolyHavenSnowPreset("M_VRCSnow_Preset_SnowAsphalt.mat", "T_PH_WetAsphalt", surfaceMasks, surfaceNormal, powderMicroN, glintDict, 0.24f, 0.0f, 0.62f, 0.26f);
            BuildPolyHavenSnowPreset("M_VRCSnow_Preset_SnowWoodDeck.mat", "T_PH_WetWoodDeck", surfaceMasks, surfaceNormal, powderMicroN, glintDict, 0.26f, 0.0f, 0.72f, 0.14f);
            BuildPolyHavenSnowPreset("M_VRCSnow_Preset_SnowRedBrick.mat", "T_PH_WetRedBrick", surfaceMasks, surfaceNormal, powderMicroN, glintDict, 0.20f, 0.0f, 0.82f, 0.18f);
            BuildPolyHavenSnowPreset("M_VRCSnow_Preset_SnowCobblestone.mat", "T_PH_WetCobblestone", surfaceMasks, surfaceNormal, powderMicroN, glintDict, 0.22f, 0.0f, 0.84f, 0.28f);
            BuildPolyHavenSnowPreset("M_VRCSnow_Preset_SnowMetalPlate.mat", "T_PH_WetMetalPlate", surfaceMasks, surfaceNormal, powderMicroN, glintDict, 0.52f, 0.85f, 0.38f, 0.22f);

            // 7. Build missing prefabs (or overwrite when resetToDefaults == true) ONLY when all required shaders resolved!
            if (_missingShaders.Count == 0)
            {
                if (resetToDefaults || !File.Exists(RigPrefabPath))
                {
                    BuildWeatherRigPrefab(
                        depthRT, fpTrailA, fpTrailB, matFpAccum,
                        volumeMesh, parallaxMesh, driftMesh,
                        matGpuSnow, matHero, matFootPuff, matParallax, matDrift, matFog);
                }
                if (resetToDefaults || !File.Exists(MaskZonePrefabPath)) BuildMaskZonePrefab();
                if (resetToDefaults || !File.Exists(NoSnowBlockerPrefabPath)) BuildNoSnowBlockerPrefab(matNoSnowBlocker);
                if (resetToDefaults || !File.Exists(RoofSnowShedPrefabPath)) BuildRoofSnowShedPrefab(matRoofShedPowder, matRoofShedMist);
                if (resetToDefaults || !File.Exists(DeepSnowPackPrefabPath)) BuildDeepSnowPackPrefab(deepBlanketMesh, matDeepBlanket);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[VRCSnow] Core assets (" + ReleaseVersion + ", resetToDefaults=" + resetToDefaults + ", missingShaders=" + _missingShaders.Count + ") built cleanly.");
            if (showDialog)
            {
                string warnSummary = _missingShaders.Count > 0
                    ? ("\n\n[注意] 以下 Shader 未找到，相关材质未新建，预制体也已保留原样未被覆盖：\n• " + string.Join("\n• ", _missingShaders))
                    : "";
                string modeNote = resetToDefaults
                    ? (_missingShaders.Count > 0
                        ? "已按出厂默认值重置可用材质（因缺少部分 Shader，已有预制体保持原样未覆盖）。"
                        : "已按出厂默认值重置全部材质与预制体。")
                    : (_missingShaders.Count > 0
                        ? "已补齐缺失的核心网格、贴图与可用材质（因缺少部分 Shader，预制体已跳过生成）。"
                        : "已补齐缺失的核心网格、贴图、材质与预制体（已有材质参数与预制体修改已完整保留）。");
                string dialogTitle = _missingShaders.Count > 0
                    ? ("VRCSnow " + ReleaseVersion + " 部分资产已就绪（缺少 Shader）")
                    : ("VRCSnow " + ReleaseVersion + " 核心资产已就绪");
                string footerNote = _missingShaders.Count > 0
                    ? "请先重新导入完整的 Assets/VRCSnowSystem/Shaders/ 目录，再点击重建核心资产。"
                    : "现在可直接拖入 VRCSnowWeatherRig.prefab，或打开 Tools -> VRCSnow -> 控制面板。";
                EditorUtility.DisplayDialog(
                    dialogTitle,
                    modeNote + "\n\n" +
                    "• " + RigPrefabPath + "\n" +
                    "• " + MaskZonePrefabPath + "\n" +
                    "• " + NoSnowBlockerPrefabPath + "\n" +
                    "• " + RoofSnowShedPrefabPath + "\n" +
                    "• " + DeepSnowPackPrefabPath + warnSummary + "\n\n" +
                    footerNote,
                    "好的");
            }
            }
            finally
            {
                _resetExistingToDefaults = false;
            }
        }

        private static void EnsureDir(string path)
        {
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }
        }

        private static Texture3D EnsureVolumeNoise3D()
        {
            string bytesPath = TexDir + "/T_VRCSnow_VolumetricFog3D.bytes";
            string assetPath = TexDir + "/T_VRCSnow_VolumeNoise3D.asset";

            if (File.Exists(bytesPath))
            {
                Texture3D rebuilt = VRCSnowTexturePostprocessor.RebuildVolumeTexture3DFromBytes(bytesPath, assetPath);
                if (rebuilt != null) return rebuilt;
            }

            Texture3D existing = AssetDatabase.LoadAssetAtPath<Texture3D>(assetPath);
            if (existing != null) return existing;

            // Pure C# procedural fallback if bytes file is absent
            const int d = 64;
            byte[] raw = new byte[d * d * d * 4];
            for (int z = 0; z < d; z++)
            {
                for (int y = 0; y < d; y++)
                {
                    for (int x = 0; x < d; x++)
                    {
                        float ux = x / (float)d, vy = y / (float)d, wz = z / (float)d;
                        float n1 = Mathf.PerlinNoise(ux * 6f + wz * 2f, vy * 6f + wz * 3f);
                        float n2 = Mathf.PerlinNoise(ux * 10f - vy * 3f, wz * 10f + ux * 2f);
                        float n3 = Mathf.PerlinNoise(vy * 14f + 3.1f, wz * 14f + ux * 7f);
                        int o = ((z * d + y) * d + x) * 4;
                        raw[o + 0] = (byte)(Mathf.Clamp01(n1) * 255f);
                        raw[o + 1] = (byte)(Mathf.Clamp01(n2) * 255f);
                        raw[o + 2] = (byte)(Mathf.Clamp01(n3) * 255f);
                        raw[o + 3] = (byte)(Mathf.Clamp01((n1 + n2) * 0.5f) * 255f);
                    }
                }
            }

            Texture3D tex = new Texture3D(d, d, d, TextureFormat.RGBA32, false);
            tex.name = "T_VRCSnow_VolumeNoise3D";
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.SetPixelData(raw, 0);
            tex.Apply(false, false);
            AssetDatabase.CreateAsset(tex, assetPath);
            return tex;
        }

        private static RenderTexture EnsureDepthRenderTexture()
        {
            string path = TexDir + "/RT_VRCSnow_HeightDepth.renderTexture";
            RenderTexture rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
            if (rt == null)
            {
                rt = new RenderTexture(2048, 2048, 24, RenderTextureFormat.Depth);
                rt.name = "RT_VRCSnow_HeightDepth";
                rt.useMipMap = false;
                rt.autoGenerateMips = false;
                rt.antiAliasing = 1;
                rt.filterMode = FilterMode.Point;
                rt.wrapMode = TextureWrapMode.Clamp;
                AssetDatabase.CreateAsset(rt, path);
            }
            else if (rt.width != 2048 || rt.height != 2048
                  || rt.format != RenderTextureFormat.Depth
                  || rt.depth < 24
                  || rt.useMipMap
                  || rt.antiAliasing != 1
                  || rt.filterMode != FilterMode.Point)
            {
                rt.Release();
                rt.width = 2048;
                rt.height = 2048;
                rt.depth = 24;
                rt.format = RenderTextureFormat.Depth;
                rt.useMipMap = false;
                rt.autoGenerateMips = false;
                rt.antiAliasing = 1;
                rt.filterMode = FilterMode.Point;
                rt.wrapMode = TextureWrapMode.Clamp;
                rt.Create();
                EditorUtility.SetDirty(rt);
            }
            return rt;
        }

        private static RenderTexture EnsureFootprintRenderTexture(string assetName)
        {
            string path = TexDir + "/" + assetName + ".renderTexture";
            RenderTexture rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
            if (rt == null)
            {
                rt = new RenderTexture(1024, 1024, 0, RenderTextureFormat.ARGBHalf);
                rt.name = assetName;
                rt.useMipMap = false;
                rt.autoGenerateMips = false;
                rt.antiAliasing = 1;
                rt.filterMode = FilterMode.Bilinear;
                rt.wrapMode = TextureWrapMode.Clamp;
                AssetDatabase.CreateAsset(rt, path);
            }
            else if (rt.width != 1024 || rt.height != 1024
                  || rt.format != RenderTextureFormat.ARGBHalf
                  || rt.depth != 0
                  || rt.antiAliasing != 1
                  || rt.useMipMap
                  || rt.filterMode != FilterMode.Bilinear)
            {
                rt.Release();
                rt.width = 1024;
                rt.height = 1024;
                rt.depth = 0;
                rt.format = RenderTextureFormat.ARGBHalf;
                rt.useMipMap = false;
                rt.autoGenerateMips = false;
                rt.antiAliasing = 1;
                rt.filterMode = FilterMode.Bilinear;
                rt.wrapMode = TextureWrapMode.Clamp;
                rt.Create();
                EditorUtility.SetDirty(rt);
            }
            return rt;
        }

        private static void ApplyCalibratedMatteSnowProps(Material m, bool enableVertexSink)
        {
            m.SetColor("_SnowColor", new Color(0.91f, 0.93f, 0.96f, 1f));
            m.SetColor("_SnowShadowTint", new Color(0.58f, 0.65f, 0.76f, 1f));
            m.SetFloat("_SnowSmoothness", 0.14f);
            m.SetFloat("_SnowNormalScale", 1.15f);
            if (m.HasProperty("_PowderNormalScale")) m.SetFloat("_PowderNormalScale", 0.72f);
            if (m.HasProperty("_SnowFlatten")) m.SetFloat("_SnowFlatten", 0.82f);
            if (m.HasProperty("_SubsurfaceStrength")) m.SetFloat("_SubsurfaceStrength", 0.34f);
            if (m.HasProperty("_SnowVelvet")) m.SetFloat("_SnowVelvet", 0.50f);
            if (m.HasProperty("_WetEdgeDarken")) m.SetFloat("_WetEdgeDarken", 0.42f);
            m.SetFloat("_GlimmerIntensity", 0.36f);
            m.SetFloat("_GlimmerDensity", 135.0f);
            m.SetFloat("_GlimmerThreshold", 0.78f);
            if (m.HasProperty("_TransitionSharpness"))
            {
                m.SetFloat("_TransitionSharpness", 3.0f);
            }
            if (m.HasProperty("_EnableVertexSink"))
            {
                m.SetFloat("_EnableVertexSink", enableVertexSink ? 1.0f : 0.0f);
            }
        }

        private static Mesh SaveOrUpdateMesh(Mesh mesh, string path)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(mesh);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static Mesh BuildGpuSnowVolumeMesh(int flakeCount)
        {
            Mesh m = new Mesh();
            m.name = "Mesh_VRCSnow_VolumeFlakes";
            m.indexFormat = IndexFormat.UInt32;

            int vCount = flakeCount * 4;
            int iCount = flakeCount * 6;
            Vector3[] verts = new Vector3[vCount];
            Vector2[] uv0 = new Vector2[vCount];
            Vector2[] uv1 = new Vector2[vCount];
            Vector3[] uv2 = new Vector3[vCount];
            int[] tris = new int[iCount];

            System.Random rng = new System.Random(20261204);
            for (int f = 0; f < flakeCount; f++)
            {
                Vector3 seedPos = new Vector3((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
                float idx01 = f / (float)flakeCount;
                float rndSize = (float)rng.NextDouble();
                float speedMul = 0.65f + (float)rng.NextDouble() * 0.70f;
                float phase = (float)rng.NextDouble() * 6.2831853f;
                float spin = (float)(rng.NextDouble() * 2.0 - 1.0);

                int vb = f * 4;
                verts[vb + 0] = seedPos;
                verts[vb + 1] = seedPos;
                verts[vb + 2] = seedPos;
                verts[vb + 3] = seedPos;

                uv0[vb + 0] = new Vector2(0f, 0f);
                uv0[vb + 1] = new Vector2(1f, 0f);
                uv0[vb + 2] = new Vector2(1f, 1f);
                uv0[vb + 3] = new Vector2(0f, 1f);

                Vector2 meta1 = new Vector2(idx01, rndSize);
                Vector3 meta2 = new Vector3(speedMul, phase, spin);
                for (int c = 0; c < 4; c++)
                {
                    uv1[vb + c] = meta1;
                    uv2[vb + c] = meta2;
                }

                int tb = f * 6;
                tris[tb + 0] = vb + 0;
                tris[tb + 1] = vb + 2;
                tris[tb + 2] = vb + 1;
                tris[tb + 3] = vb + 0;
                tris[tb + 4] = vb + 3;
                tris[tb + 5] = vb + 2;
            }

            m.vertices = verts;
            m.SetUVs(0, uv0);
            m.SetUVs(1, uv1);
            m.SetUVs(2, uv2);
            m.triangles = tris;
            m.bounds = new Bounds(Vector3.zero, new Vector3(500f, 500f, 500f));
            return SaveOrUpdateMesh(m, PrefabDir + "/Mesh_VRCSnow_VolumeFlakes.asset");
        }

        private static Mesh BuildParallaxSnowShellsMesh()
        {
            // 6 concentric open vertical cylinders (including close 4.8m blizzard squall shell) + 2 overhead zenith canopy planes!
            float[] radii = { 4.8f, 8.2f, 12.8f, 18.5f, 25.5f, 34.5f };
            const int segs = 36;
            const float halfH = 18.0f;
            float maxR = radii[radii.Length - 1];

            int cylVerts = radii.Length * (segs + 1) * 2;
            int capVerts = 2 * 4;
            int totalVerts = cylVerts + capVerts;
            int cylTris = radii.Length * segs * 6;
            int capTris = 2 * 6;

            Vector3[] verts = new Vector3[totalVerts];
            Vector2[] uvs = new Vector2[totalVerts];
            Color[] cols = new Color[totalVerts];
            int[] tris = new int[cylTris + capTris];

            int vPtr = 0;
            int tPtr = 0;

            for (int s = 0; s < radii.Length; s++)
            {
                float r = radii[s];
                float shell01 = s / (float)(radii.Length - 1);
                float circumRatio = r / maxR;
                Color c = new Color(shell01, circumRatio, 1.0f, 1.0f); // b = 1 -> cylinder shell

                int ringStart = vPtr;
                for (int i = 0; i <= segs; i++)
                {
                    float u = i / (float)segs;
                    float ang = u * Mathf.PI * 2f;
                    float x = Mathf.Cos(ang) * r;
                    float z = Mathf.Sin(ang) * r;

                    verts[vPtr] = new Vector3(x, -halfH, z);
                    uvs[vPtr] = new Vector2(u, 0f);
                    cols[vPtr] = c;
                    vPtr++;

                    verts[vPtr] = new Vector3(x, halfH, z);
                    uvs[vPtr] = new Vector2(u, 1f);
                    cols[vPtr] = c;
                    vPtr++;
                }

                for (int i = 0; i < segs; i++)
                {
                    int b0 = ringStart + i * 2;
                    int t0 = b0 + 1;
                    int b1 = b0 + 2;
                    int t1 = b0 + 3;
                    tris[tPtr++] = b0;
                    tris[tPtr++] = t0;
                    tris[tPtr++] = t1;
                    tris[tPtr++] = b0;
                    tris[tPtr++] = t1;
                    tris[tPtr++] = b1;
                }
            }

            // 2 overhead zenith snow planes
            float[] capHeights = { 7.5f, 14.0f };
            float[] capSpans = { 18.0f, 28.0f };
            for (int k = 0; k < 2; k++)
            {
                float h = capHeights[k];
                float sp = capSpans[k];
                Color c = new Color(k * 0.35f, 0.5f, 0.0f, 1.0f); // b = 0 -> zenith canopy
                int vb = vPtr;

                verts[vPtr] = new Vector3(-sp, h, -sp); uvs[vPtr] = new Vector2(0f, 0f); cols[vPtr] = c; vPtr++;
                verts[vPtr] = new Vector3( sp, h, -sp); uvs[vPtr] = new Vector2(1f, 0f); cols[vPtr] = c; vPtr++;
                verts[vPtr] = new Vector3( sp, h,  sp); uvs[vPtr] = new Vector2(1f, 1f); cols[vPtr] = c; vPtr++;
                verts[vPtr] = new Vector3(-sp, h,  sp); uvs[vPtr] = new Vector2(0f, 1f); cols[vPtr] = c; vPtr++;

                tris[tPtr++] = vb + 0; tris[tPtr++] = vb + 1; tris[tPtr++] = vb + 2;
                tris[tPtr++] = vb + 0; tris[tPtr++] = vb + 2; tris[tPtr++] = vb + 3;
            }

            Mesh m = new Mesh();
            m.name = "Mesh_VRCSnow_ParallaxShells";
            m.vertices = verts;
            m.uv = uvs;
            m.colors = cols;
            m.triangles = tris;
            m.bounds = new Bounds(Vector3.zero, new Vector3(500f, 500f, 500f));
            return SaveOrUpdateMesh(m, PrefabDir + "/Mesh_VRCSnow_ParallaxShells.asset");
        }

        private static Mesh BuildDriftingSnowGridMesh(int plumeCount)
        {
            Mesh m = new Mesh();
            m.name = "Mesh_VRCSnow_DriftGrid";

            int vCount = plumeCount * 4;
            int iCount = plumeCount * 6;
            Vector3[] verts = new Vector3[vCount];
            Vector2[] uv0 = new Vector2[vCount];
            Vector2[] uv1 = new Vector2[vCount];
            int[] tris = new int[iCount];

            System.Random rng = new System.Random(20261209);
            for (int p = 0; p < plumeCount; p++)
            {
                Vector3 seed = new Vector3((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
                Vector2 meta = new Vector2(p / (float)plumeCount, (float)rng.NextDouble());
                int vb = p * 4;

                for (int c = 0; c < 4; c++)
                {
                    verts[vb + c] = seed;
                    uv1[vb + c] = meta;
                }
                uv0[vb + 0] = new Vector2(0f, 0f);
                uv0[vb + 1] = new Vector2(1f, 0f);
                uv0[vb + 2] = new Vector2(1f, 1f);
                uv0[vb + 3] = new Vector2(0f, 1f);

                int tb = p * 6;
                tris[tb + 0] = vb + 0;
                tris[tb + 1] = vb + 2;
                tris[tb + 2] = vb + 1;
                tris[tb + 3] = vb + 0;
                tris[tb + 4] = vb + 3;
                tris[tb + 5] = vb + 2;
            }

            m.vertices = verts;
            m.SetUVs(0, uv0);
            m.SetUVs(1, uv1);
            m.triangles = tris;
            m.bounds = new Bounds(Vector3.zero, new Vector3(500f, 500f, 500f));
            return SaveOrUpdateMesh(m, PrefabDir + "/Mesh_VRCSnow_DriftGrid.asset");
        }

        private static Material CreateOrUpdateMaterial(string path, string shaderName, Action<Material> configure)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool isNew = (mat == null);
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning("[VRCSnow] Shader not found yet: " + shaderName);
                if (!_missingShaders.Contains(shaderName)) _missingShaders.Add(shaderName);
                return mat; // Preserve existing material instead of nulling prefab references!
            }

            if (isNew)
            {
                mat = new Material(shader);
                if (configure != null) configure(mat);
            }
            else if (_resetExistingToDefaults)
            {
                // True clean reset: rebuild from fresh shader defaults (clears stale keywords, renderQueue & unmentioned overrides)
                string origName = mat.name;
                Material fresh = new Material(shader);
                try
                {
                    if (configure != null) configure(fresh);
                    EditorUtility.CopySerialized(fresh, mat);
                    mat.name = origName;
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(fresh);
                }
            }
            else
            {
                // Recover broken/missing shader in non-reset mode so existing materials never stay pink
                if (mat.shader == null || mat.shader.name == "Hidden/InternalErrorShader")
                {
                    mat.shader = shader;
                    EditorUtility.SetDirty(mat);
                }
                if (configure != null)
                {
                    // Preserve all user-tuned floats/colors on existing materials; only fill any missing (null) texture slots!
                    Material temp = new Material(shader);
                    try
                    {
                        configure(temp);
                        int propCount = ShaderUtil.GetPropertyCount(shader);
                        bool patchedTex = false;
                        for (int p = 0; p < propCount; p++)
                        {
                            if (ShaderUtil.GetPropertyType(shader, p) != ShaderUtil.ShaderPropertyType.TexEnv) continue;
                            string pname = ShaderUtil.GetPropertyName(shader, p);
                            if (mat.HasProperty(pname) && mat.GetTexture(pname) == null)
                            {
                                Texture defTex = temp.GetTexture(pname);
                                if (defTex != null)
                                {
                                    mat.SetTexture(pname, defTex);
                                    patchedTex = true;
                                }
                            }
                        }
                        if (patchedTex) EditorUtility.SetDirty(mat);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(temp);
                    }
                }
            }

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (_resetExistingToDefaults)
            {
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static void BuildPolyHavenSnowPreset(
            string matFileName,
            string texBaseName,
            Texture2D snowMasks,
            Texture2D snowNormal,
            Texture2D powderMicroN,
            Texture2D glintDict,
            float baseSmoothness,
            float metallic,
            float creviceFill,
            float iceGlaze)
        {
            Texture2D diff = AssetDatabase.LoadAssetAtPath<Texture2D>(PresetTexDir + "/" + texBaseName + "_D.jpg");
            Texture2D norm = AssetDatabase.LoadAssetAtPath<Texture2D>(PresetTexDir + "/" + texBaseName + "_N.jpg");

            CreateOrUpdateMaterial(PresetDir + "/" + matFileName, "VRCSnow/Surface/LitSnowSurface", m =>
            {
                m.SetColor("_Color", Color.white);
                if (diff != null) m.SetTexture("_MainTex", diff);
                if (norm != null) m.SetTexture("_BumpMap", norm);
                if (snowMasks != null) m.SetTexture("_SnowMaskTex", snowMasks);
                if (snowNormal != null) m.SetTexture("_SnowNormalTex", snowNormal);
                if (powderMicroN != null) m.SetTexture("_SnowPowderNormalTex", powderMicroN);
                if (glintDict != null) m.SetTexture("_SnowGlintDictTex", glintDict);
                m.SetFloat("_UseTriplanar", 1.0f);
                m.SetFloat("_SnowCoverage", 0.94f);
                m.SetFloat("_BreakupIntensity", 0.82f);
                m.SetFloat("_Glossiness", baseSmoothness);
                m.SetFloat("_Metallic", metallic);
                m.SetFloat("_CreviceFill", creviceFill);
                m.SetFloat("_IceGlazeStrength", iceGlaze);
                ApplyCalibratedMatteSnowProps(m, false);
                m.SetFloat("_TransitionSharpness", 3.0f);
                // Solid architectural props (ramps, bricks, metal, wood) should NOT sink deep footprints!
                m.SetFloat("_FootprintStrength", 0.0f);
                m.enableInstancing = true;
            });
        }

        public static bool EnsureUdonProgramAssetsCompiled()
        {
            string runtimeDir = RootDir + "/Runtime";
            string[] scriptNames =
            {
                "VRCSnowWeatherController",
                "VRCSnowMaskZone",
                "VRCSnowPresetPedestal",
                "VRCSnowRoofSnowShed"
            };

            bool createdAny = false;
            for (int i = 0; i < scriptNames.Length; i++)
            {
                string csPath = runtimeDir + "/" + scriptNames[i] + ".cs";
                string assetPath = runtimeDir + "/" + scriptNames[i] + ".asset";
                MonoScript ms = AssetDatabase.LoadAssetAtPath<MonoScript>(csPath);
                if (ms == null) continue;

                UdonSharpProgramAsset prog = AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(assetPath);
                if (prog == null)
                {
                    prog = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
                    prog.sourceCsScript = ms;
                    prog.ScriptVersion = UdonSharpProgramVersion.CurrentVersion;
                    AssetDatabase.CreateAsset(prog, assetPath);
                    createdAny = true;
                }
                else
                {
                    bool changed = false;
                    if (prog.sourceCsScript != ms) { prog.sourceCsScript = ms; changed = true; }
                    if (prog.ScriptVersion < UdonSharpProgramVersion.CurrentVersion) { prog.ScriptVersion = UdonSharpProgramVersion.CurrentVersion; changed = true; }
                    if (changed)
                    {
                        EditorUtility.SetDirty(prog);
                        createdAny = true;
                    }
                }
            }

            if (createdAny)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            MethodInfo clearCache = typeof(UdonSharpProgramAsset).GetMethod(
                "ClearProgramAssetCache",
                BindingFlags.NonPublic | BindingFlags.Static);
            if (clearCache != null)
            {
                clearCache.Invoke(null, null);
            }

            UdonSharpCompilerV1.CompileSync(new UdonSharpCompileOptions { IsEditorBuild = true });
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return !UdonSharpProgramAsset.AnyUdonSharpScriptHasError();
        }

        internal static T AttachUdonComponent<T>(GameObject go) where T : UdonSharpBehaviour
        {
            T comp = go.GetComponent<T>();
            if (comp == null)
            {
                comp = go.AddUdonSharpComponent<T>();
            }
            return comp;
        }

        private static void BuildWeatherRigPrefab(
            RenderTexture depthRT,
            RenderTexture footprintTrailA,
            RenderTexture footprintTrailB,
            Material matFootprintAccum,
            Mesh volumeMesh,
            Mesh parallaxMesh,
            Mesh driftMesh,
            Material matGpuSnow,
            Material matHero,
            Material matFootPuff,
            Material matParallax,
            Material matDrift,
            Material matFog)
        {
            GameObject root = new GameObject("VRCSnowWeatherRig");
            try
            {
                VRCSnowWeatherController ctrl = AttachUdonComponent<VRCSnowWeatherController>(root);

                // 1. Overhead Orthographic Roof-Occlusion Camera (2048x2048 covering 96x96m @ 4.68cm/texel!)
                GameObject occGO = new GameObject("OverheadOcclusionCamera");
                occGO.transform.SetParent(root.transform, false);
                occGO.transform.localPosition = new Vector3(0f, 64f, 0f);
                occGO.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                Camera occCam = occGO.AddComponent<Camera>();
                occCam.orthographic = true;
                occCam.orthographicSize = 48f;
                occCam.nearClipPlane = 0.5f;
                occCam.farClipPlane = 200f;
                occCam.clearFlags = CameraClearFlags.Depth;
                occCam.depth = -100f;
                occCam.targetTexture = depthRT;
                occCam.allowHDR = false;
                occCam.allowMSAA = false;
                occCam.useOcclusionCulling = false;
                occCam.stereoTargetEye = StereoTargetEyeMask.None;
                // Exclude TransparentFX(1), Water(4), UI(5), Player(9), PlayerLocal(10), UiMenu(12), Pickup(13/14), Stereo(15/16), Mirror(18), InternalUI(19)
                // Note: Layer 2 (IgnoreRaycast) stays INCLUDED so non-collidable decorative roofs still block snow!
                occCam.cullingMask = ~((1 << 1) | (1 << 4) | (1 << 5) | (1 << 9) | (1 << 10) | (1 << 12) | (1 << 13) | (1 << 14) | (1 << 15) | (1 << 16) | (1 << 18) | (1 << 19));
                occCam.enabled = false;

                // 2. Camera-Following Snow Rig Anchor (Layer 1 TransparentFX so depth camera never self-occludes!)
                GameObject rigAnchor = new GameObject("SnowRigAnchor");
                rigAnchor.transform.SetParent(root.transform, false);
                rigAnchor.layer = 1;

                // 2a. Primary GPU Volume Snow Mesh (Zero-CPU workhorse!)
                GameObject gpuGO = new GameObject("GpuSnowVolume");
                gpuGO.transform.SetParent(rigAnchor.transform, false);
                gpuGO.layer = 1;
                gpuGO.AddComponent<MeshFilter>().sharedMesh = volumeMesh;
                MeshRenderer gpuMR = gpuGO.AddComponent<MeshRenderer>();
                gpuMR.sharedMaterial = matGpuSnow;
                gpuMR.shadowCastingMode = ShadowCastingMode.Off;
                gpuMR.receiveShadows = false;

                // 2b. Mid/Far Parallax Snow Shells + Zenith Canopy
                GameObject parGO = new GameObject("ParallaxSnowShells");
                parGO.transform.SetParent(rigAnchor.transform, false);
                parGO.layer = 1;
                parGO.AddComponent<MeshFilter>().sharedMesh = parallaxMesh;
                MeshRenderer parMR = parGO.AddComponent<MeshRenderer>();
                parMR.sharedMaterial = matParallax;
                parMR.shadowCastingMode = ShadowCastingMode.Off;
                parMR.receiveShadows = false;

                // 2c. Legacy Billboard Ground Drift (disabled by default in v1.2 — replaced by 3D Raymarch ground spindrift!)
                GameObject drfGO = new GameObject("DriftingSnowPlumes_LegacyOptional");
                drfGO.transform.SetParent(rigAnchor.transform, false);
                drfGO.layer = 1;
                drfGO.AddComponent<MeshFilter>().sharedMesh = driftMesh;
                MeshRenderer drfMR = drfGO.AddComponent<MeshRenderer>();
                drfMR.sharedMaterial = matDrift;
                drfMR.shadowCastingMode = ShadowCastingMode.Off;
                drfMR.receiveShadows = false;
                drfMR.enabled = false;

                // 2d. 3D Volumetric Snow Fog Volume (large inverted cube following observer)
                GameObject fogGO = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fogGO.name = "VolumetricSnowFogVolume";
                UnityEngine.Object.DestroyImmediate(fogGO.GetComponent<Collider>());
                fogGO.transform.SetParent(rigAnchor.transform, false);
                fogGO.transform.localScale = new Vector3(260f, 180f, 260f);
                fogGO.layer = 1;
                MeshRenderer fogMR = fogGO.GetComponent<MeshRenderer>();
                fogMR.sharedMaterial = matFog;
                fogMR.shadowCastingMode = ShadowCastingMode.Off;
                fogMR.receiveShadows = false;
                fogMR.lightProbeUsage = LightProbeUsage.Off;

                // 3. Optional Near-Field Hero Snowflake Particle System (Ultra Tier Only)
                GameObject heroAnchor = new GameObject("HeroEmitterAnchor");
                heroAnchor.transform.SetParent(root.transform, false);
                heroAnchor.transform.localPosition = new Vector3(0f, 2.6f, 0f);
                heroAnchor.layer = 1;

                GameObject heroGO = new GameObject("PS_HeroSnowflakes");
                heroGO.transform.SetParent(heroAnchor.transform, false);
                heroGO.layer = 1;
                ParticleSystem ps = heroGO.AddComponent<ParticleSystem>();
                ParticleSystem.MainModule main = ps.main;
                main.duration = 5f;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(2.4f, 4.4f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.12f, 0.38f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.007f, 0.017f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.283f);
                main.gravityModifier = 0.08f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 2800;

                ParticleSystem.EmissionModule em = ps.emission;
                em.rateOverTime = new ParticleSystem.MinMaxCurve(420f);

                ParticleSystem.ShapeModule sh = ps.shape;
                sh.shapeType = ParticleSystemShapeType.Box;
                sh.scale = new Vector3(8.5f, 1.8f, 8.5f);

                ParticleSystem.VelocityOverLifetimeModule vel = ps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = new ParticleSystem.MinMaxCurve(1.0f, 1.8f);
                vel.y = new ParticleSystem.MinMaxCurve(-1.1f, -0.6f);
                vel.z = new ParticleSystem.MinMaxCurve(0.4f, 0.9f);

                ParticleSystem.NoiseModule noise = ps.noise;
                noise.enabled = true;
                noise.strength = 0.45f;
                noise.frequency = 0.55f;
                noise.scrollSpeed = 0.35f;

                ParticleSystem.RotationOverLifetimeModule rot = ps.rotationOverLifetime;
                rot.enabled = true;
                rot.z = new ParticleSystem.MinMaxCurve(-1.4f, 1.4f);

                ParticleSystemRenderer psr = heroGO.GetComponent<ParticleSystemRenderer>();
                psr.renderMode = ParticleSystemRenderMode.Billboard;
                psr.sharedMaterial = matHero;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
                psr.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
                {
                    ParticleSystemVertexStream.Position,
                    ParticleSystemVertexStream.Color,
                    ParticleSystemVertexStream.UV,
                    ParticleSystemVertexStream.StableRandomX
                });

                // 4. Footstep Snow Kick-Up Puff Particle System (emitted by VRCSnowWeatherController on footsteps!)
                GameObject puffGO = new GameObject("PS_FootSnowPuff");
                puffGO.transform.SetParent(root.transform, false);
                puffGO.layer = 1;
                ParticleSystem puffPS = puffGO.AddComponent<ParticleSystem>();
                ParticleSystem.MainModule pMain = puffPS.main;
                pMain.playOnAwake = false;
                pMain.loop = false;
                pMain.duration = 1.0f;
                pMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.88f);
                pMain.startSpeed = new ParticleSystem.MinMaxCurve(0.32f, 0.92f);
                pMain.startSize = new ParticleSystem.MinMaxCurve(0.032f, 0.082f);
                pMain.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.283f);
                pMain.gravityModifier = 0.22f;
                pMain.simulationSpace = ParticleSystemSimulationSpace.World;
                pMain.maxParticles = 240;

                ParticleSystem.EmissionModule pEm = puffPS.emission;
                pEm.rateOverTime = new ParticleSystem.MinMaxCurve(0f);

                ParticleSystem.ShapeModule pShape = puffPS.shape;
                pShape.shapeType = ParticleSystemShapeType.Hemisphere;
                pShape.radius = 0.14f;

                ParticleSystem.ColorOverLifetimeModule pCol = puffPS.colorOverLifetime;
                pCol.enabled = true;
                Gradient pGrad = new Gradient();
                pGrad.SetKeys(
                    new[] { new GradientColorKey(new Color(0.92f, 0.95f, 0.99f), 0f), new GradientColorKey(new Color(0.82f, 0.87f, 0.94f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.14f), new GradientAlphaKey(0f, 1f) });
                pCol.color = new ParticleSystem.MinMaxGradient(pGrad);

                ParticleSystem.SizeOverLifetimeModule pSize = puffPS.sizeOverLifetime;
                pSize.enabled = true;
                pSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.35f, 1.0f), new Keyframe(1f, 1.45f)));

                ParticleSystemRenderer puffPSR = puffGO.GetComponent<ParticleSystemRenderer>();
                puffPSR.renderMode = ParticleSystemRenderMode.Billboard;
                puffPSR.sharedMaterial = matFootPuff;
                puffPSR.shadowCastingMode = ShadowCastingMode.Off;
                puffPSR.receiveShadows = false;
                puffPSR.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
                {
                    ParticleSystemVertexStream.Position,
                    ParticleSystemVertexStream.Color,
                    ParticleSystemVertexStream.UV,
                    ParticleSystemVertexStream.StableRandomX
                });

                // Wire all controller references
                ctrl.occlusionDepthCamera = occCam;
                ctrl.occlusionDepthTexture = depthRT;
                ctrl.occlusionCameraHeight = 64f;
                ctrl.occlusionOrthoSize = 48f;
                ctrl.occlusionResolution = 2048;
                ctrl.staticWorldOcclusion = true;
                ctrl.enableFootprints = true;
                ctrl.footprintTrailA = footprintTrailA;
                ctrl.footprintTrailB = footprintTrailB;
                ctrl.footprintAccumulateMaterial = matFootprintAccum;
                ctrl.footprintSpanMeters = 18f;
                ctrl.footprintRadiusMeters = 0.092f;
                ctrl.footprintRefillRate = 0.0045f;
                ctrl.footSnowPuffParticles = puffPS;
                ctrl.useLegacyBillboardDrift = false;
                ctrl.snowRigAnchor = rigAnchor.transform;
                ctrl.heroEmitterAnchor = heroAnchor.transform;
                ctrl.gpuSnowVolumeRenderer = gpuMR;
                ctrl.parallaxSnowShellsRenderer = parMR;
                ctrl.driftingSnowRenderer = drfMR;
                ctrl.volumetricSnowFogRenderer = fogMR;
                ctrl.heroSnowflakeParticles = ps;
                ctrl.maxHeroEmission = 420f;
                ctrl.targetSnowIntensity = 0.82f;
                ctrl.snowDensityMultiplier = 2.25f;
                ctrl.targetDriftIntensity = 0.52f;

                UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
                PrefabUtility.SaveAsPrefabAsset(root, RigPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void BuildMaskZonePrefab()
        {
            GameObject root = new GameObject("VRCSnowMaskZone");
            try
            {
                VRCSnowMaskZone zone = AttachUdonComponent<VRCSnowMaskZone>(root);
                zone.maskEnabled = true;
                zone.boxSize = new Vector3(4.0f, 3.0f, 4.0f);
                zone.edgeFalloff = 0.60f;
                UdonSharpEditorUtility.CopyProxyToUdon(zone);
                PrefabUtility.SaveAsPrefabAsset(root, MaskZonePrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void BuildNoSnowBlockerPrefab(Material blockerMat)
        {
            GameObject root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            root.name = "VRCSnowNoSnowBlocker";
            try
            {
                UnityEngine.Object.DestroyImmediate(root.GetComponent<Collider>());
                root.transform.localScale = new Vector3(4.5f, 0.12f, 4.5f);
                root.layer = 0; // Default layer so OverheadOcclusionCamera writes its depth!
                MeshRenderer mr = root.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    if (blockerMat != null) mr.sharedMaterial = blockerMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                }
                PrefabUtility.SaveAsPrefabAsset(root, NoSnowBlockerPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void BuildRoofSnowShedPrefab(Material matShedPowder, Material matShedMist)
        {
            GameObject root = new GameObject("VRCSnowRoofSnowShed");
            root.layer = 1; // TransparentFX so overhead depth camera never treats emitter as roof
            try
            {
                VRCSnowRoofSnowShed shed = AttachUdonComponent<VRCSnowRoofSnowShed>(root);

                // 1. Falling Powder Clumps & Granules Cascade
                GameObject powGO = new GameObject("PS_RoofPowderCascade");
                powGO.transform.SetParent(root.transform, false);
                powGO.layer = 1;
                ParticleSystem powPS = powGO.AddComponent<ParticleSystem>();
                ParticleSystem.MainModule pMain = powPS.main;
                pMain.playOnAwake = false;
                pMain.loop = false;
                pMain.duration = 2.0f;
                pMain.startLifetime = new ParticleSystem.MinMaxCurve(1.35f, 2.65f);
                pMain.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.72f);
                pMain.startSize = new ParticleSystem.MinMaxCurve(0.024f, 0.078f);
                pMain.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.283f);
                pMain.gravityModifier = 0.52f;
                pMain.simulationSpace = ParticleSystemSimulationSpace.World;
                pMain.maxParticles = 520;

                ParticleSystem.EmissionModule pEm = powPS.emission;
                pEm.rateOverTime = new ParticleSystem.MinMaxCurve(0f);

                ParticleSystem.ShapeModule pShape = powPS.shape;
                pShape.shapeType = ParticleSystemShapeType.Box;
                pShape.scale = new Vector3(0.55f, 0.06f, 0.14f);

                ParticleSystem.VelocityOverLifetimeModule pVel = powPS.velocityOverLifetime;
                pVel.enabled = true;
                pVel.space = ParticleSystemSimulationSpace.World;
                pVel.x = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
                pVel.y = new ParticleSystem.MinMaxCurve(-0.35f, 0.05f);
                pVel.z = new ParticleSystem.MinMaxCurve(0.3f, 0.8f);

                ParticleSystem.NoiseModule pNoise = powPS.noise;
                pNoise.enabled = true;
                pNoise.strength = 0.32f;
                pNoise.frequency = 0.75f;
                pNoise.scrollSpeed = 0.40f;

                ParticleSystem.ColorOverLifetimeModule pCol = powPS.colorOverLifetime;
                pCol.enabled = true;
                Gradient pGrad = new Gradient();
                pGrad.SetKeys(
                    new[] { new GradientColorKey(new Color(0.95f, 0.97f, 1.0f), 0f), new GradientColorKey(new Color(0.84f, 0.89f, 0.96f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.92f, 0.08f), new GradientAlphaKey(0.85f, 0.68f), new GradientAlphaKey(0f, 1f) });
                pCol.color = new ParticleSystem.MinMaxGradient(pGrad);

                ParticleSystem.SizeOverLifetimeModule pSize = powPS.sizeOverLifetime;
                pSize.enabled = true;
                pSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.75f), new Keyframe(0.35f, 1.15f), new Keyframe(1f, 0.55f)));

                ParticleSystemRenderer pPSR = powGO.GetComponent<ParticleSystemRenderer>();
                pPSR.renderMode = ParticleSystemRenderMode.Billboard;
                if (matShedPowder != null) pPSR.sharedMaterial = matShedPowder;
                pPSR.shadowCastingMode = ShadowCastingMode.Off;
                pPSR.receiveShadows = false;
                pPSR.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
                {
                    ParticleSystemVertexStream.Position,
                    ParticleSystemVertexStream.Color,
                    ParticleSystemVertexStream.UV,
                    ParticleSystemVertexStream.StableRandomX
                });

                // 2. Wind-Whipped Billowing Snow-Dust Mist Plume
                GameObject mistGO = new GameObject("PS_RoofMistPlume");
                mistGO.transform.SetParent(root.transform, false);
                mistGO.layer = 1;
                ParticleSystem mistPS = mistGO.AddComponent<ParticleSystem>();
                ParticleSystem.MainModule mMain = mistPS.main;
                mMain.playOnAwake = false;
                mMain.loop = false;
                mMain.duration = 2.5f;
                mMain.startLifetime = new ParticleSystem.MinMaxCurve(1.65f, 3.10f);
                mMain.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.42f);
                mMain.startSize = new ParticleSystem.MinMaxCurve(0.16f, 0.36f);
                mMain.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.283f);
                mMain.gravityModifier = 0.18f;
                mMain.simulationSpace = ParticleSystemSimulationSpace.World;
                mMain.maxParticles = 240;

                ParticleSystem.EmissionModule mEm = mistPS.emission;
                mEm.rateOverTime = new ParticleSystem.MinMaxCurve(0f);

                ParticleSystem.ShapeModule mShape = mistPS.shape;
                mShape.shapeType = ParticleSystemShapeType.Box;
                mShape.scale = new Vector3(0.65f, 0.08f, 0.18f);

                ParticleSystem.VelocityOverLifetimeModule mVel = mistPS.velocityOverLifetime;
                mVel.enabled = true;
                mVel.space = ParticleSystemSimulationSpace.World;
                mVel.x = new ParticleSystem.MinMaxCurve(1.0f, 2.0f);
                mVel.y = new ParticleSystem.MinMaxCurve(-0.25f, 0.12f);
                mVel.z = new ParticleSystem.MinMaxCurve(0.4f, 1.0f);

                ParticleSystem.NoiseModule mNoise = mistPS.noise;
                mNoise.enabled = true;
                mNoise.strength = 0.48f;
                mNoise.frequency = 0.55f;
                mNoise.scrollSpeed = 0.35f;

                ParticleSystem.ColorOverLifetimeModule mCol = mistPS.colorOverLifetime;
                mCol.enabled = true;
                Gradient mGrad = new Gradient();
                mGrad.SetKeys(
                    new[] { new GradientColorKey(new Color(0.94f, 0.97f, 1.0f), 0f), new GradientColorKey(new Color(0.82f, 0.88f, 0.96f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.72f, 0.14f), new GradientAlphaKey(0.42f, 0.65f), new GradientAlphaKey(0f, 1f) });
                mCol.color = new ParticleSystem.MinMaxGradient(mGrad);

                ParticleSystem.SizeOverLifetimeModule mSize = mistPS.sizeOverLifetime;
                mSize.enabled = true;
                mSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.55f), new Keyframe(0.45f, 1.25f), new Keyframe(1f, 1.85f)));

                ParticleSystemRenderer mPSR = mistGO.GetComponent<ParticleSystemRenderer>();
                mPSR.renderMode = ParticleSystemRenderMode.Billboard;
                if (matShedMist != null) mPSR.sharedMaterial = matShedMist;
                mPSR.shadowCastingMode = ShadowCastingMode.Off;
                mPSR.receiveShadows = false;
                mPSR.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
                {
                    ParticleSystemVertexStream.Position,
                    ParticleSystemVertexStream.Color,
                    ParticleSystemVertexStream.UV,
                    ParticleSystemVertexStream.StableRandomX
                });

                shed.enableShedding = true;
                shed.eaveWidth = 6.2f;
                shed.minSnowToShed = 0.22f;
                shed.minIntervalSeconds = 5.5f;
                shed.maxIntervalSeconds = 15.0f;
                shed.windFrequencyBoost = 1.15f;
                shed.windVelocityFollow = 0.62f;
                shed.powderCascadeParticles = powPS;
                shed.mistPlumeParticles = mistPS;
                shed.minPowderBurst = 30;
                shed.maxPowderBurst = 68;
                shed.minMistBurst = 12;
                shed.maxMistBurst = 26;

                UdonSharpEditorUtility.CopyProxyToUdon(shed);
                PrefabUtility.SaveAsPrefabAsset(root, RoofSnowShedPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static Mesh BuildDeepSnowBlanketMesh(float sizeMeters, int segs)
        {
            int grid = Mathf.Clamp(segs, 32, 160);
            int vertsPerSide = grid + 1;
            int totalVerts = vertsPerSide * vertsPerSide;
            int totalTris = grid * grid * 6;

            Vector3[] verts = new Vector3[totalVerts];
            Vector3[] norms = new Vector3[totalVerts];
            Vector4[] tangs = new Vector4[totalVerts];
            Vector2[] uvs = new Vector2[totalVerts];
            Color[] cols = new Color[totalVerts];
            int[] tris = new int[totalTris];

            float half = sizeMeters * 0.5f;
            int vIdx = 0;
            for (int z = 0; z < vertsPerSide; z++)
            {
                float vz = z / (float)grid;
                float wz = Mathf.Lerp(-half, half, vz);
                for (int x = 0; x < vertsPerSide; x++)
                {
                    float vx = x / (float)grid;
                    float wx = Mathf.Lerp(-half, half, vx);
                    float edgeDist = Mathf.Min(half - Mathf.Abs(wx), half - Mathf.Abs(wz));
                    float edgeFade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(edgeDist / 3.2f));

                    verts[vIdx] = new Vector3(wx, 0f, wz);
                    norms[vIdx] = Vector3.up;
                    tangs[vIdx] = new Vector4(1f, 0f, 0f, 1f);
                    uvs[vIdx] = new Vector2(vx * 8f, vz * 8f);
                    cols[vIdx] = new Color(1f, 1f, 1f, edgeFade);
                    vIdx++;
                }
            }

            int tIdx = 0;
            for (int z = 0; z < grid; z++)
            {
                for (int x = 0; x < grid; x++)
                {
                    int i00 = z * vertsPerSide + x;
                    int i10 = i00 + 1;
                    int i01 = i00 + vertsPerSide;
                    int i11 = i01 + 1;
                    tris[tIdx++] = i00;
                    tris[tIdx++] = i01;
                    tris[tIdx++] = i11;
                    tris[tIdx++] = i00;
                    tris[tIdx++] = i11;
                    tris[tIdx++] = i10;
                }
            }

            Mesh m = new Mesh();
            m.name = "Mesh_VRCSnow_DeepSnowBlanket";
            m.indexFormat = IndexFormat.UInt32;
            m.vertices = verts;
            m.normals = norms;
            m.tangents = tangs;
            m.uv = uvs;
            m.colors = cols;
            m.triangles = tris;
            m.bounds = new Bounds(new Vector3(0f, 0.8f, 0f), new Vector3(sizeMeters + 6f, 6.0f, sizeMeters + 6f));
            return SaveOrUpdateMesh(m, PrefabDir + "/Mesh_VRCSnow_DeepSnowBlanket.asset");
        }

        private static void BuildDeepSnowPackPrefab(Mesh blanketMesh, Material blanketMat)
        {
            GameObject root = new GameObject("VRCSnowDeepSnowPack");
            root.layer = 1; // Layer 1 TransparentFX so OverheadOcclusionCamera NEVER self-occludes the 1m snow blanket!
            try
            {
                root.AddComponent<MeshFilter>().sharedMesh = blanketMesh;
                MeshRenderer mr = root.AddComponent<MeshRenderer>();
                if (blanketMat != null) mr.sharedMaterial = blanketMat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
                mr.enabled = false; // Auto-enabled cleanly by controller/preview whenever deepSnowDepthMeters > 0.015m!
                PrefabUtility.SaveAsPrefabAsset(root, DeepSnowPackPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
#endif
