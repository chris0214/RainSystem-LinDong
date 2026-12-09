Shader "VRCSnow/Surface/LitSnowSurface"
{
    Properties
    {
        _Color ("Base Color", Color) = (0.62, 0.63, 0.65, 1.0)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        [Normal] _BumpMap ("Surface Normal Map", 2D) = "bump" {}
        _BumpScale ("Surface Normal Scale", Range(0.0, 2.0)) = 1.0
        _Glossiness ("Base Smoothness", Range(0.0, 1.0)) = 0.28
        _Metallic ("Base Metallic", Range(0.0, 1.0)) = 0.0

        [NoScaleOffset] _SnowMaskTex ("Packed Snow Masks (R:Drift G:Erosion B:Crevice A:Sparkle)", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _SnowNormalTex ("Powder Snow Normal Map", 2D) = "bump" {}
        [NoScaleOffset] [Normal] _SnowPowderNormalTex ("Fine Sugar-Powder Micro-Normal", 2D) = "bump" {}
        [NoScaleOffset] _SnowGlintDictTex ("Chermain 2020 Glint BRDF Dictionary", 2D) = "gray" {}

        [ToggleUI] _UseLocalUV ("Moving Object Mode (Lock Snow to Mesh UV)", Float) = 0.0
        [ToggleUI] _UseRoofOcclusion ("Auto Clear Under Roofs & Mask Zones", Float) = 1.0
        [ToggleUI] _UseTriplanar ("Triplanar Projection (Zero Stretching on Slopes & Walls)", Float) = 1.0

        _SnowScale ("World Snow Pattern Scale", Range(0.02, 0.6)) = 0.14
        _SnowCoverage ("Snow Coverage Multiplier", Range(0.0, 2.0)) = 1.05
        _SnowThickness ("Snow Blanket Thickness", Range(0.0, 2.0)) = 1.0
        _SlopeCutoff ("Slope Cutoff (Normal Alignment)", Range(-0.5, 0.95)) = 0.28
        _SlopeFalloff ("Slope Blend Softness", Range(0.04, 0.8)) = 0.32
        _WindBuildupMul ("Windward Side Snow Buildup", Range(0.0, 1.5)) = 0.85
        _TransitionSharpness ("Snow Edge Transition Sharpness", Range(1.0, 14.0)) = 3.0
        _BreakupIntensity ("Noise Breakup Intensity", Range(0.0, 1.2)) = 0.56
        _CreviceFill ("Crevice-First Groove Fill", Range(0.0, 1.0)) = 0.65
        _HeightOffset ("Snow Height Bias (Z Offset)", Range(-0.5, 0.5)) = 0.0

        _SnowColor ("Fresh Snow Albedo", Color) = (0.91, 0.93, 0.96, 1.0)
        _SnowShadowTint ("Snow Shadow & Subsurface Ice Tint", Color) = (0.58, 0.65, 0.76, 1.0)
        _SnowSmoothness ("Snow Surface Smoothness", Range(0.04, 0.75)) = 0.14
        _SnowNormalScale ("Snow Powder Normal Relief", Range(0.0, 2.0)) = 1.15
        _PowderNormalScale ("Close-Up Sugar-Powder Micro-Grain", Range(0.0, 1.5)) = 0.72
        _SnowFlatten ("Underlying Bump Flattening", Range(0.0, 1.0)) = 0.82
        _SubsurfaceStrength ("Snow Subsurface Depth", Range(0.0, 2.0)) = 0.34
        _SnowVelvet ("Porous Snow Velvet Retroreflection", Range(0.0, 1.2)) = 0.50
        _WetEdgeDarken ("Damp Snow-Edge Brick/Stone Margin", Range(0.0, 1.0)) = 0.42
        _IceGlazeStrength ("Cold Crevice Black-Ice Glaze", Range(0.0, 1.0)) = 0.20

        _GlimmerIntensity ("VR Pinpoint Ice Crystal Glimmer", Range(0.0, 2.5)) = 0.36
        _GlimmerDensity ("Ice Crystal Grain Density", Range(50.0, 240.0)) = 135.0
        _GlimmerThreshold ("Sparkle Pinpoint Threshold", Range(0.45, 0.98)) = 0.78

        _FootprintStrength ("Avatar Footprint Trail Visibility", Range(0.0, 1.5)) = 1.0
        [ToggleUI] _EnableVertexSink ("Enable 3D Footprint Vertex Sink (Dense Snow Meshes)", Float) = 0.0
        _FootprintSinkDepth ("3D Boot Sink Depth (m)", Range(0.0, 0.22)) = 0.095
        _FootprintRimHeight ("3D Displaced Snow Rim Lift (m)", Range(0.0, 0.08)) = 0.026

        _FallbackSnow ("Preview Snow Accumulation", Range(0.0, 1.0)) = 0.82
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 300

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow vertex:vert
        #pragma target 3.5
        #pragma multi_compile_instancing
        #pragma multi_compile_fragment _ VERTEXLIGHT_ON

        #include "Includes/VRCSnow_SurfaceAccumulation.cginc"

        sampler2D _MainTex;
        sampler2D _BumpMap;
        fixed4 _Color;
        half _BumpScale;
        half _Glossiness;
        half _Metallic;

        float _UseLocalUV;
        float _UseRoofOcclusion;
        float _UseTriplanar;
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

        fixed4 _SnowColor;
        fixed4 _SnowShadowTint;
        float _SnowSmoothness;
        float _SnowNormalScale;
        float _PowderNormalScale;
        float _SnowFlatten;
        float _SubsurfaceStrength;
        float _SnowVelvet;
        float _WetEdgeDarken;
        float _IceGlazeStrength;

        float _GlimmerIntensity;
        float _GlimmerDensity;
        float _GlimmerThreshold;
        float _FootprintStrength;
        float _EnableVertexSink;
        float _FootprintSinkDepth;
        float _FootprintRimHeight;
        float _FallbackSnow;

        struct Input
        {
            float2 uv_MainTex;
            float2 uv_BumpMap;
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        };

        void vert(inout appdata_full v)
        {
            // Synthesize safe fallback tangent on meshes imported with Tangents=None (prevents NaN world normals & VRChat Bloom blowup!)
            if (dot(v.tangent.xyz, v.tangent.xyz) < 1e-6)
            {
                float3 fallbackT = (abs(v.normal.y) < 0.99) ? normalize(cross(float3(0.0, 1.0, 0.0), v.normal)) : float3(1.0, 0.0, 0.0);
                v.tangent = float4(fallbackT, 1.0);
            }

            if (_EnableVertexSink > 0.5 && _UseLocalUV < 0.5 && _FootprintStrength > 0.01)
            {
                float accum = VRCSnow_GetAccumulation(_FallbackSnow);
                if (accum > 0.04)
                {
                    float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                    float3 wn = UnityObjectToWorldNormal(v.normal);
                    float upW = smoothstep(0.45, 0.82, wn.y);
                    float pit, rim;
                    VRCSnow_SampleFootprintVertexDisp(wp, pit, rim);
                    float dispY = (rim * _FootprintRimHeight - pit * _FootprintSinkDepth) * accum * upW * saturate(_FootprintStrength);
                    if (abs(dispY) > 1e-4)
                    {
                        // Continuous world-space floor clamp (flat planes h==0 sink cleanly; sculpted snow skirts stay above ground with zero 5cm cliff!)
                        float baseWorldY = mul(unity_ObjectToWorld, float4(v.vertex.x, 0.0, v.vertex.z, 1.0)).y;
                        float worldHeightAboveBase = max(0.0, wp.y - baseWorldY);
                        float safeFloor = lerp(-_FootprintSinkDepth, min(worldHeightAboveBase, 0.024), smoothstep(0.001, 0.06, worldHeightAboveBase));
                        float clampedWorldDisp = clamp(max(safeFloor - worldHeightAboveBase, dispY), -_FootprintSinkDepth, _FootprintRimHeight);
                        float3 objDisp = mul((float3x3)unity_WorldToObject, float3(0.0, clampedWorldDisp, 0.0));
                        v.vertex.xyz += objDisp;
                    }
                }
            }
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            half3 baseNormal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_BumpMap), _BumpScale);
            half metallic = _Metallic;
            half smoothness = _Glossiness;
            half3 albedo = c.rgb;
            half3 snowEmissive = half3(0.0, 0.0, 0.0);

            float3 worldT = WorldNormalVector(IN, float3(1.0, 0.0, 0.0));
            float3 worldB = WorldNormalVector(IN, float3(0.0, 1.0, 0.0));
            float3 worldN = WorldNormalVector(IN, float3(0.0, 0.0, 1.0));

            VRCSnowSurfaceInputs sIn;
            sIn.worldPos = IN.worldPos;
            sIn.localUV = IN.uv_MainTex;
            sIn.worldTangent = worldT;
            sIn.worldBitangent = worldB;
            sIn.worldGeomNormal = worldN;
            sIn.worldViewDir = _WorldSpaceCameraPos.xyz - IN.worldPos;

            sIn.localSnowFallback = _FallbackSnow;
            sIn.useRoofOcclusion = _UseRoofOcclusion;
            sIn.useLocalUV = _UseLocalUV;
            sIn.useTriplanar = _UseTriplanar;
            // Only use fake POM parallax when real 3D vertex sink is OFF (Bug 1 fix!)
            sIn.useFootprintPOM = (_EnableVertexSink > 0.5) ? 0.0 : 1.0;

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
            sIn.iceGlazeStrength = _IceGlazeStrength;

            sIn.glimmerIntensity = _GlimmerIntensity;
            sIn.glimmerDensity = _GlimmerDensity;
            sIn.glimmerThreshold = _GlimmerThreshold;
            sIn.footprintStrength = _FootprintStrength;

            #if !defined(UNITY_PASS_META)
            VRCSnow_ApplyWorldSnow(sIn, albedo, baseNormal, metallic, smoothness, snowEmissive);
            #endif

            o.Albedo = albedo;
            o.Normal = baseNormal;
            o.Metallic = metallic;
            o.Smoothness = smoothness;
            o.Emission = snowEmissive;
            o.Alpha = c.a;
        }
        ENDCG
    }

    FallBack "Standard"
    CustomEditor "VRCSnow.Editor.VRCSnowSurfaceShaderGUI"
}
