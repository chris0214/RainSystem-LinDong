Shader "VRCSnow/Terrain/LitSnowTerrain"
{
    Properties
    {
        [HideInInspector] _Control ("Control (RGBA)", 2D) = "red" {}
        [HideInInspector] _Splat3 ("Layer 3 (A)", 2D) = "white" {}
        [HideInInspector] _Splat2 ("Layer 2 (B)", 2D) = "white" {}
        [HideInInspector] _Splat1 ("Layer 1 (G)", 2D) = "white" {}
        [HideInInspector] _Splat0 ("Layer 0 (R)", 2D) = "white" {}
        [HideInInspector] [Normal] _Normal3 ("Normal 3 (A)", 2D) = "bump" {}
        [HideInInspector] [Normal] _Normal2 ("Normal 2 (B)", 2D) = "bump" {}
        [HideInInspector] [Normal] _Normal1 ("Normal 1 (G)", 2D) = "bump" {}
        [HideInInspector] [Normal] _Normal0 ("Normal 0 (R)", 2D) = "bump" {}
        [HideInInspector] [Gamma] _Metallic0 ("Metallic 0", Range(0.0, 1.0)) = 0.0
        [HideInInspector] [Gamma] _Metallic1 ("Metallic 1", Range(0.0, 1.0)) = 0.0
        [HideInInspector] [Gamma] _Metallic2 ("Metallic 2", Range(0.0, 1.0)) = 0.0
        [HideInInspector] [Gamma] _Metallic3 ("Metallic 3", Range(0.0, 1.0)) = 0.0
        [HideInInspector] _Smoothness0 ("Smoothness 0", Range(0.0, 1.0)) = 0.16
        [HideInInspector] _Smoothness1 ("Smoothness 1", Range(0.0, 1.0)) = 0.14
        [HideInInspector] _Smoothness2 ("Smoothness 2", Range(0.0, 1.0)) = 0.12
        [HideInInspector] _Smoothness3 ("Smoothness 3", Range(0.0, 1.0)) = 0.18
        _NormalScale0 ("Layer 0 Normal Scale", Range(0.0, 2.0)) = 1.0
        _NormalScale1 ("Layer 1 Normal Scale", Range(0.0, 2.0)) = 1.0
        _NormalScale2 ("Layer 2 Normal Scale", Range(0.0, 2.0)) = 1.0
        _NormalScale3 ("Layer 3 Normal Scale", Range(0.0, 2.0)) = 1.0

        [NoScaleOffset] _SnowMaskTex ("Packed Snow Masks (R:Drift G:Erosion B:Crevice A:Sparkle)", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _SnowNormalTex ("Powder Snow Normal Map", 2D) = "bump" {}
        [NoScaleOffset] [Normal] _SnowPowderNormalTex ("Fine Sugar-Powder Micro-Normal", 2D) = "bump" {}
        [NoScaleOffset] _SnowGlintDictTex ("Chermain 2020 Glint BRDF Dictionary", 2D) = "gray" {}

        [ToggleUI] _UseRoofOcclusion ("Auto Clear Under Roofs & Mask Zones", Float) = 1.0
        _SnowScale ("World Snow Pattern Scale", Range(0.02, 0.5)) = 0.10
        _SnowCoverage ("Terrain Snow Coverage", Range(0.0, 2.0)) = 1.10
        _SnowThickness ("Terrain Snow Thickness", Range(0.0, 2.0)) = 1.0
        _SlopeCutoff ("Slope Cutoff (Normal Alignment)", Range(-0.5, 0.95)) = 0.32
        _SlopeFalloff ("Slope Blend Softness", Range(0.04, 0.8)) = 0.34
        _WindBuildupMul ("Windward Hillside Snow Buildup", Range(0.0, 1.5)) = 0.90
        _TransitionSharpness ("Snow Edge Sharpness", Range(1.0, 14.0)) = 3.0
        _BreakupIntensity ("Noise Breakup Intensity", Range(0.0, 1.2)) = 0.55
        _CreviceFill ("Soil & Rock Crevice Fill", Range(0.0, 1.0)) = 0.50
        _HeightOffset ("Snow Height Bias (Z Offset)", Range(-0.5, 0.5)) = 0.0
        _SnowDisplaceHeight ("Optional Gentle Snow Lofting (m, 0=Off)", Range(0.0, 0.16)) = 0.0

        _SnowColor ("Fresh Snow Albedo", Color) = (0.91, 0.93, 0.96, 1.0)
        _SnowShadowTint ("Snow Shadow & Subsurface Ice Tint", Color) = (0.58, 0.65, 0.76, 1.0)
        _SnowSmoothness ("Snow Surface Smoothness", Range(0.04, 0.75)) = 0.14
        _SnowNormalScale ("Snow Powder Normal Relief", Range(0.0, 2.0)) = 1.15
        _PowderNormalScale ("Close-Up Sugar-Powder Micro-Grain", Range(0.0, 1.5)) = 0.72
        _SnowFlatten ("Underlying Terrain Bump Flattening", Range(0.0, 1.0)) = 0.82
        _SubsurfaceStrength ("Snow Subsurface Depth", Range(0.0, 2.0)) = 0.34
        _SnowVelvet ("Porous Snow Velvet Retroreflection", Range(0.0, 1.2)) = 0.50
        _WetEdgeDarken ("Damp Snow-Edge Soil/Rock Margin", Range(0.0, 1.0)) = 0.42

        _GlimmerIntensity ("VR Pinpoint Ice Crystal Glimmer", Range(0.0, 2.5)) = 0.36
        _GlimmerDensity ("Ice Crystal Grain Density", Range(50.0, 240.0)) = 135.0
        _GlimmerThreshold ("Sparkle Pinpoint Threshold", Range(0.45, 0.98)) = 0.78

        _FootprintStrength ("Avatar Footprint Trail Visibility", Range(0.0, 1.5)) = 1.0
        _FootprintSinkDepth ("3D Terrain Boot Sink Depth (m)", Range(0.0, 0.22)) = 0.085
        _FootprintRimHeight ("3D Displaced Snow Rim Lift (m)", Range(0.0, 0.08)) = 0.024

        _FallbackSnow ("Preview Snow Accumulation", Range(0.0, 1.0)) = 0.82
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Geometry-100"
            "RenderType" = "Opaque"
            "SplatCount" = "4"
        }
        LOD 250

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert addshadow
        #pragma target 3.5
        #pragma multi_compile_instancing
        #pragma multi_compile_fragment _ VERTEXLIGHT_ON

        #include "UnityCG.cginc"
        #include "Includes/VRCSnow_SurfaceAccumulation.cginc"

        // Share _Splat0 sampler across _Splat1..3 & _Normal0..3 -> keeps explicit D3D11 samplers at 6 / 16
        // so even Lightmap + Shadowmask + Realtime GI variants NEVER hit the 16-sampler hard cap!
        sampler2D _Control;
        UNITY_DECLARE_TEX2D(_Splat0);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Splat1);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Splat2);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Splat3);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Normal0);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Normal1);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Normal2);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Normal3);
        half _Metallic0, _Metallic1, _Metallic2, _Metallic3;
        half _Smoothness0, _Smoothness1, _Smoothness2, _Smoothness3;
        half _NormalScale0, _NormalScale1, _NormalScale2, _NormalScale3;

        float _UseRoofOcclusion;
        float _SnowScale;
        float _SnowCoverage;
        float _SnowThickness;
        float _SlopeCutoff;
        float _SlopeFalloff;
        float _WindBuildupMul;
        float _TransitionSharpness;
        float _BreakupIntensity;
        float _CreviceFill;
        float _HeightOffset;
        float _SnowDisplaceHeight;

        fixed4 _SnowColor;
        fixed4 _SnowShadowTint;
        float _SnowSmoothness;
        float _SnowNormalScale;
        float _PowderNormalScale;
        float _SnowFlatten;
        float _SubsurfaceStrength;
        float _SnowVelvet;
        float _WetEdgeDarken;

        float _GlimmerIntensity;
        float _GlimmerDensity;
        float _GlimmerThreshold;
        float _FootprintStrength;
        float _FootprintSinkDepth;
        float _FootprintRimHeight;
        float _FallbackSnow;

        struct Input
        {
            float2 uv_Control;
            float2 uv_Splat0;
            float2 uv_Splat1;
            float2 uv_Splat2;
            float2 uv_Splat3;
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        };

        void vert(inout appdata_full v)
        {
            // Unity Terrain patches omit vertex tangents -> construct exact standard Terrain tangent basis (collinear-safe!)
            float3 rawT = cross(v.normal, float3(0.0, 0.0, 1.0));
            v.tangent.xyz = (dot(rawT, rawT) > 1e-6) ? normalize(rawT) : float3(1.0, 0.0, 0.0);
            v.tangent.w = -1.0;

            // Optional snow-blanket vertex lofting (supports up to 1.0m extreme deep snow!) + 3D footprint/wade trench on Terrain grid
            float accum = VRCSnow_GetAccumulation(_FallbackSnow);
            float gThick = VRCSnow_GetGlobalThickness(0.75) * _SnowThickness;
            float deepDepth = VRCSnow_GetDeepSnowDepth(0.0);
            float walkMode = VRCSnow_GetDeepSnowWalkMode();
            float effAccum = max(accum, saturate(deepDepth * 1.2));
            if (effAccum > 0.01 && (_SnowDisplaceHeight > 0.001 || deepDepth > 0.01 || (_FootprintStrength > 0.01 && _FootprintSinkDepth > 0.001)))
            {
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 wn = UnityObjectToWorldNormal(v.normal);
                float expMask = (_UseRoofOcclusion > 0.5)
                    ? ((deepDepth > 0.05) ? VRCSnow_SampleDeepSnowSlopeMask(wp) : VRCSnow_SampleSurfaceExposureFast(wp + float3(0.0, 0.10, 0.0)))
                    : 1.0;
                float upW = saturate((wn.y - _SlopeCutoff) / max(0.05, _SlopeFalloff));
                float effLoft = (_SnowDisplaceHeight > 0.001 ? (_SnowDisplaceHeight + max(0.0, gThick - 0.85) * 0.08) : 0.0) + deepDepth * 0.92;
                float liftY = 0.0;
                if (effLoft > 0.001)
                {
                    float driftWave = 0.80 + 0.20 * sin(wp.x * 0.30) * cos(wp.z * 0.30);
                    liftY = effAccum * expMask * upW * driftWave * effLoft;
                    v.vertex.y += liftY;
                }
                if (_FootprintStrength > 0.01 && _FootprintSinkDepth > 0.001)
                {
                    float pit, rim;
                    VRCSnow_SampleFootprintVertexDisp(wp, pit, rim);
                    float sinkMul = lerp(0.55, 1.35, saturate(gThick * 0.65));
                    float baseSink = _FootprintSinkDepth * sinkMul;
                    float wadeSink = max(baseSink, min(liftY * 0.84, 0.86));
                    float topSink  = max(baseSink, lerp(baseSink, 0.24, saturate(deepDepth)));
                    float effSink  = (deepDepth > 0.05) ? lerp(wadeSink, topSink, walkMode) : baseSink;
                    float effRim   = (deepDepth > 0.05) ? lerp(max(_FootprintRimHeight, min(liftY * 0.20, 0.16)), lerp(_FootprintRimHeight, 0.06, saturate(deepDepth)), walkMode) : _FootprintRimHeight;
                    v.vertex.y += (rim * effRim - pit * effSink) * effAccum * expMask * upW * saturate(_FootprintStrength);
                }
            }
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            half4 splatCtrl = tex2D(_Control, IN.uv_Control);
            half weight = dot(splatCtrl, half4(1.0, 1.0, 1.0, 1.0));
            splatCtrl /= max(weight, 1e-4);

            half4 c0 = UNITY_SAMPLE_TEX2D(_Splat0, IN.uv_Splat0);
            half4 c1 = UNITY_SAMPLE_TEX2D_SAMPLER(_Splat1, _Splat0, IN.uv_Splat1);
            half4 c2 = UNITY_SAMPLE_TEX2D_SAMPLER(_Splat2, _Splat0, IN.uv_Splat2);
            half4 c3 = UNITY_SAMPLE_TEX2D_SAMPLER(_Splat3, _Splat0, IN.uv_Splat3);

            half3 albedo = splatCtrl.r * c0.rgb + splatCtrl.g * c1.rgb + splatCtrl.b * c2.rgb + splatCtrl.a * c3.rgb;
            half metallic = dot(splatCtrl, half4(_Metallic0, _Metallic1, _Metallic2, _Metallic3));
            half smoothness = dot(splatCtrl, half4(_Smoothness0, _Smoothness1, _Smoothness2, _Smoothness3));

            half3 n0 = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_Normal0, _Splat0, IN.uv_Splat0), _NormalScale0);
            half3 n1 = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_Normal1, _Splat0, IN.uv_Splat1), _NormalScale1);
            half3 n2 = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_Normal2, _Splat0, IN.uv_Splat2), _NormalScale2);
            half3 n3 = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_Normal3, _Splat0, IN.uv_Splat3), _NormalScale3);
            half3 mixedNormal = splatCtrl.r * n0 + splatCtrl.g * n1 + splatCtrl.b * n2 + splatCtrl.a * n3;
            mixedNormal.z += 1e-5h;
            half3 tangentNormal = normalize(mixedNormal);

            float3 geomWorldNormal  = normalize(WorldNormalVector(IN, float3(0.0, 0.0, 1.0)));
            float3 geomWorldTangent = normalize(WorldNormalVector(IN, float3(1.0, 0.0, 0.0)));
            float3 geomWorldBitang  = normalize(WorldNormalVector(IN, float3(0.0, 1.0, 0.0)));

            VRCSnowSurfaceInputs sIn;
            sIn.worldPos = IN.worldPos;
            sIn.localUV = IN.uv_Control;
            sIn.worldTangent = geomWorldTangent;
            sIn.worldBitangent = geomWorldBitang;
            sIn.worldGeomNormal = geomWorldNormal;
            sIn.worldViewDir = _WorldSpaceCameraPos.xyz - IN.worldPos;

            sIn.localSnowFallback = _FallbackSnow;
            sIn.useRoofOcclusion = _UseRoofOcclusion;
            sIn.useLocalUV = 0.0;
            sIn.useTriplanar = 0.0;
            // Bug 1 Fix: Terrain physically displaces vertices along footprints -> disable POM double-shift!
            sIn.useFootprintPOM = 0.0;

            sIn.snowScale = _SnowScale;
            sIn.snowCoverage = _SnowCoverage;
            sIn.snowThickness = _SnowThickness;
            sIn.slopeCutoff = _SlopeCutoff;
            sIn.slopeFalloff = _SlopeFalloff;
            sIn.windBuildupMul = _WindBuildupMul;
            sIn.transitionSharpness = _TransitionSharpness;
            sIn.breakupIntensity = _BreakupIntensity;
            sIn.creviceFill = _CreviceFill;
            sIn.heightOffset = _HeightOffset;

            sIn.snowColor = _SnowColor.rgb;
            sIn.snowShadowTint = _SnowShadowTint.rgb;
            sIn.snowSmoothness = _SnowSmoothness;
            sIn.snowNormalScale = _SnowNormalScale;
            sIn.powderNormalScale = _PowderNormalScale;
            sIn.snowFlatten = _SnowFlatten;
            sIn.sssStrength = _SubsurfaceStrength;
            sIn.snowVelvet = _SnowVelvet;
            sIn.wetEdgeDarken = _WetEdgeDarken;
            sIn.iceGlazeStrength = 0.0;

            sIn.glimmerIntensity = _GlimmerIntensity;
            sIn.glimmerDensity = _GlimmerDensity;
            sIn.glimmerThreshold = _GlimmerThreshold;
            sIn.footprintStrength = _FootprintStrength;

            half3 snowEmissive = half3(0.0, 0.0, 0.0);
            #if !defined(UNITY_PASS_META)
            VRCSnow_ApplyWorldSnow(sIn, albedo, tangentNormal, metallic, smoothness, snowEmissive);
            #endif

            o.Albedo = albedo;
            o.Normal = tangentNormal;
            o.Metallic = metallic;
            o.Smoothness = smoothness;
            o.Emission = snowEmissive;
            o.Alpha = 1.0;
        }
        ENDCG
    }

    Dependency "AddPassShader" = "Hidden/TerrainEngine/Splatmap/Standard-AddPass"
    Dependency "BaseMapShader" = "Hidden/TerrainEngine/Splatmap/Standard-Base"
    FallBack "Nature/Terrain/Standard"
    CustomEditor "VRCSnow.Editor.VRCSnowSurfaceShaderGUI"
}
