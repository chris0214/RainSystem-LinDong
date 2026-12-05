#if UNITY_EDITOR
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Standalone Editor Weather Preset utility for VRCSnowSystem v1.0.
    /// Applies calibrated Clear / SnowyClear / Light / Flurries / Heavy / Blizzard / Foggy presets
    /// seamlessly in both Edit Mode (live preview) and Play Mode (network-synced).
    /// </summary>
    public static class VRCSnowEditorPresets
    {
        [MenuItem("Tools/VRCSnow/天气预设/晴朗融雪 (Clear)", false, 40)]
        public static void ApplyClearPresetMenu()
        {
            ApplyEditorWeatherPreset(0.0f, 1.0f, 0.0f, new Vector3(0.5f, 0f, 0.2f), 0.15f,
                new Color(0.95f, 0.97f, 1.0f, 1f), 1.0f, true, 0.0f, 0.40f, 0.25f, "晴朗融雪");
        }

        [MenuItem("Tools/VRCSnow/天气预设/雪后放晴 (Clear Snowy)", false, 41)]
        public static void ApplyClearSnowyPresetMenu()
        {
            ApplyEditorWeatherPreset(0.0f, 1.0f, 0.0f, new Vector3(0.5f, 0f, 0.2f), 0.15f,
                new Color(0.96f, 0.98f, 1.0f, 1f), 1.35f, false, 0.85f, 1.38f, 1.15f, "雪后放晴");
        }

        [MenuItem("Tools/VRCSnow/天气预设/微雪 (Light)", false, 42)]
        public static void ApplyLightPresetMenu()
        {
            ApplyEditorWeatherPreset(0.28f, 0.85f, 0.05f, new Vector3(0.8f, 0f, 0.4f), 0.35f,
                new Color(0.88f, 0.93f, 0.99f, 1f), 1.15f, true, 0.30f, 0.72f, 0.45f, "微雪");
        }

        [MenuItem("Tools/VRCSnow/天气预设/阵雪 (Flurries)", false, 43)]
        public static void ApplyFlurriesPresetMenu()
        {
            ApplyEditorWeatherPreset(0.48f, 1.35f, 0.25f, new Vector3(2.6f, 0f, 1.2f), 0.95f,
                new Color(0.84f, 0.90f, 0.97f, 1f), 1.20f, true, 0.45f, 0.88f, 0.62f, "阵雪");
        }

        [MenuItem("Tools/VRCSnow/天气预设/大雪 (Heavy)", false, 44)]
        public static void ApplyHeavyPresetMenu()
        {
            ApplyEditorWeatherPreset(0.82f, 2.25f, 0.52f, new Vector3(2.4f, 0f, 1.2f), 0.72f,
                new Color(0.82f, 0.88f, 0.96f, 1f), 1.25f, true, 0.82f, 1.02f, 0.82f, "大雪");
        }

        [MenuItem("Tools/VRCSnow/天气预设/暴风雪 (Blizzard)", false, 45)]
        public static void ApplyBlizzardPresetMenu()
        {
            ApplyEditorWeatherPreset(1.0f, 4.60f, 1.0f, new Vector3(9.2f, 0f, 4.0f), 1.75f,
                new Color(0.72f, 0.80f, 0.90f, 1f), 1.40f, true, 1.0f, 1.82f, 1.65f, "暴风雪");
        }

        [MenuItem("Tools/VRCSnow/天气预设/雪雾 (Foggy)", false, 46)]
        public static void ApplyFoggyPresetMenu()
        {
            ApplyEditorWeatherPreset(0.42f, 1.10f, 0.35f, new Vector3(1.0f, 0f, 0.5f), 0.30f,
                new Color(0.86f, 0.91f, 0.97f, 1f), 1.30f, true, 0.65f, 1.15f, 0.95f, "雪雾");
        }

        public static void ApplyEditorWeatherPreset(
            float snowIntensity,
            float densityMul,
            float driftIntensity,
            Vector3 wind,
            float turbulence,
            Color skyTint,
            float subsurfaceBoost,
            bool autoAccumulate,
            float manualAccumulation,
            float snowCoverage,
            float snowThickness,
            string label)
        {
            VRCSnowWeatherController ctrl = UnityEngine.Object.FindObjectOfType<VRCSnowWeatherController>();
            if (ctrl == null)
            {
                Debug.LogWarning("[VRCSnow] 未找到场景中的 VRCSnowWeatherController，请先拖入 VRCSnowWeatherRig.prefab。");
                return;
            }

            if (Application.isPlaying)
            {
                if (snowIntensity <= 0.01f && autoAccumulate)
                {
                    ctrl.ApplyDeepSnowOff();
                }
                ctrl.SetSnowCoverageAndThickness(snowCoverage, snowThickness);
                ctrl.SetWeatherState(
                    snowIntensity, densityMul, driftIntensity, wind, turbulence,
                    skyTint, subsurfaceBoost, autoAccumulate, manualAccumulation);
            }
            else
            {
                Undo.RecordObject(ctrl, "VRCSnow Preset " + label);
                ctrl.targetSnowIntensity = snowIntensity;
                ctrl.snowDensityMultiplier = densityMul;
                ctrl.targetDriftIntensity = driftIntensity;
                ctrl.targetWindVelocity = wind;
                ctrl.targetTurbulence = turbulence;
                ctrl.targetSkyAmbientTint = skyTint;
                ctrl.targetSubsurfaceBoost = subsurfaceBoost;
                ctrl.autoAccumulateFromSnowfall = autoAccumulate;
                ctrl.manualSnowAccumulation = manualAccumulation;
                ctrl.globalSnowCoverage = snowCoverage;
                ctrl.globalSnowThickness = snowThickness;
                if (snowIntensity <= 0.01f && autoAccumulate) ctrl.deepSnowDepthMeters = 0.0f;
                EditorUtility.SetDirty(ctrl);
                UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
                VRCSnowSceneViewPreview.MarkDirty();
                SceneView.RepaintAll();
            }
        }
    }
}
#endif
