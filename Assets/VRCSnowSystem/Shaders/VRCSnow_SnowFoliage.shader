Shader "VRCSnow/Foliage/LitSnowFoliage"
{
    Properties
    {
        _Color ("Foliage Tint", Color) = (0.72, 0.80, 0.72, 1.0)
        _MainTex ("Leaf Albedo (RGB) Cutout Alpha (A)", 2D) = "white" {}
        [Normal] _BumpMap ("Leaf Vein Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Intensity", Range(0.0, 2.0)) = 0.85
        _Cutoff ("Alpha Cutout Threshold", Range(0.1, 0.9)) = 0.42
        _Glossiness ("Base Leaf Smoothness", Range(0.0, 1.0)) = 0.22
        _Metallic ("Metallic", Range(0.0, 0.5)) = 0.0

        _WindSwayStrength ("Winter Wind Branch Sway (m)", Range(0.0, 0.35)) = 0.09
        _WindFlutterFreq ("Winter Wind Sway Speed", Range(0.4, 5.0)) = 1.65
        _SnowWeightDroop ("Snow Load Branch Sag (m)", Range(0.0, 0.25)) = 0.075

        [ToggleUI] _UseRoofOcclusion ("Auto Clear & Still Under Roofs & Mask Zones", Float) = 1.0
        _SnowColor ("Foliage Snow Cap Color", Color) = (0.84, 0.87, 0.91, 1.0)
        _SnowShadowTint ("Foliage Frost Ice Tint", Color) = (0.56, 0.64, 0.75, 1.0)
        _SnowCoverage ("Top Leaf Snow Cap Coverage", Range(0.0, 1.6)) = 0.95
        _SnowFrostRim ("Cold Frost Edge Tint", Range(0.0, 1.0)) = 0.24
        _SnowSmoothness ("Frosted Snow Smoothness", Range(0.06, 0.75)) = 0.16
        _TranslucencyColor ("Backlit Leaf / Ice Subsurface Tint", Color) = (0.42, 0.56, 0.50, 1.0)
        _TranslucencyStrength ("Backlit Glow Strength", Range(0.0, 1.5)) = 0.14

        _FallbackSnow ("Preview Snow Accumulation", Range(0.0, 1.0)) = 0.82
    }

    SubShader
    {
        Tags
        {
            "Queue" = "AlphaTest"
            "RenderType" = "TransparentCutout"
            "IgnoreProjector" = "True"
        }
        LOD 250
        Cull Off

        CGPROGRAM
        #pragma surface surf Standard alphatest:_Cutoff vertex:vert fullforwardshadows addshadow
        #pragma target 3.5
        #pragma multi_compile_instancing

        #include "UnityCG.cginc"
        #include "Includes/VRCSnow_Common.cginc"

        sampler2D _MainTex;
        sampler2D _BumpMap;
        fixed4 _Color;
        half _BumpScale;
        half _Glossiness;
        half _Metallic;

        float _WindSwayStrength;
        float _WindFlutterFreq;
        float _SnowWeightDroop;

        float _UseRoofOcclusion;
        fixed4 _SnowColor;
        fixed4 _SnowShadowTint;
        float _SnowCoverage;
        float _SnowFrostRim;
        float _SnowSmoothness;
        fixed4 _TranslucencyColor;
        float _TranslucencyStrength;
        float _FallbackSnow;

        struct Input
        {
            float2 uv_MainTex;
            float2 uv_BumpMap;
            float3 worldPos;
            float3 worldNormal;
            float facing : VFACE;
            INTERNAL_DATA
        };

        void vert(inout appdata_full v)
        {
            if (dot(v.tangent.xyz, v.tangent.xyz) < 1e-6)
            {
                float3 fallbackT = (abs(v.normal.y) < 0.99) ? normalize(cross(float3(0.0, 1.0, 0.0), v.normal)) : float3(1.0, 0.0, 0.0);
                v.tangent = float4(fallbackT, 1.0);
            }

            float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;

            // Sway weight from Vertex Color R (if authored), else fallback to local height above root
            float swayMask = saturate(max(v.color.r, saturate(v.vertex.y * 1.45)));
            float leafPhase = v.color.g * 19.37 + dot(wp.xz, float2(3.71, 5.13));

            float accum = VRCSnow_GetAccumulation(_FallbackSnow);
            float exposure = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleSurfaceExposureFast(wp + float3(0.0, 0.10, 0.0)) : 1.0;

            // 1. Wintry Wind Sway (heavier snow load gently damps high-frequency leaf flutter!)
            float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
            float windMag = min(length(windVel.xz), 8.0);
            float snowDamp = lerp(1.0, 0.58, accum * exposure);
            float windFactor = saturate(windMag * 0.20) * lerp(0.10, 1.0, exposure);

            float tWind = _Time.y * _WindFlutterFreq * snowDamp;
            float gustWave = 0.62 + 0.38 * sin(tWind * 0.68 + wp.x * 0.42 + wp.z * 0.36);
            float leafFlutter = sin(tWind * 1.85 + leafPhase) * 0.32 + cos(tWind * 2.90 - leafPhase * 1.2) * 0.18;

            float3 windDir = (windMag > 0.01) ? float3(windVel.x / windMag, 0.0, windVel.z / windMag) : float3(0.8, 0.0, 0.6);
            float3 worldDisp = windDir * (_WindSwayStrength * windFactor * snowDamp * (gustWave + leafFlutter * 0.45) * swayMask);

            // 2. Physical Snow Weight Branch Droop (snow-laden branches sag downward gracefully; indoor plants stay upright!)
            worldDisp.y -= accum * exposure * swayMask * _SnowWeightDroop;

            float3 objDisp = mul((float3x3)unity_WorldToObject, worldDisp);
            v.vertex.xyz += objDisp;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            half3 n = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_BumpMap), _BumpScale);
            if (IN.facing < 0.0)
            {
                n.z = -n.z;
            }

            float3 geomN = normalize(WorldNormalVector(IN, float3(0.0, 0.0, 1.0)));
            if (IN.facing < 0.0)
            {
                geomN = -geomN;
            }

            float exposure = (_UseRoofOcclusion > 0.5)
                ? min(VRCSnow_SampleBuildingRoofNormal(IN.worldPos, geomN), VRCSnow_SampleCustomMaskBoxes(IN.worldPos, 0.5))
                : 1.0;
            float accum = VRCSnow_GetAccumulation(_FallbackSnow) * exposure;

            // Top-facing & windward leaf snow blanket (undersides stay leafy green!)
            float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
            float windMag = length(windVel.xz);
            float2 windDir = (windMag > 0.05) ? (windVel.xz / windMag) : float2(0.0, 0.0);
            float windPush = saturate(windMag / 6.5) * VRCSnow_GetWindBuildup(0.55) * 0.45;
            float3 accumAxis = normalize(float3(-windDir.x * windPush, 1.0, -windDir.y * windPush));

            // Bug 7 Fix: Smooth continuous trigonometric noise (zero voxel-grid floor() shimmer when branches sway in wind!)
            float leafNoise = 0.5 + 0.28 * sin(IN.worldPos.x * 5.7 + IN.worldPos.z * 4.3) * cos(IN.worldPos.y * 6.1 - IN.worldPos.x * 3.1)
                            + 0.22 * sin(IN.worldPos.z * 9.3 - IN.worldPos.y * 7.4);
            float gCov = VRCSnow_GetGlobalCoverage(1.0);
            float upCap = smoothstep(lerp(0.14, -0.08, smoothstep(1.0, 1.7, gCov)), 0.68, dot(geomN, accumAxis) + (leafNoise - 0.5) * 0.22);
            float snowCap = saturate(upCap * accum * _SnowCoverage * gCov);

            // Subtle frost edge tint even on vertical outer leaves during heavy snow
            float frostEdge = saturate((1.0 - abs(geomN.y)) * accum * _SnowFrostRim);

            half3 snowCol = lerp(_SnowShadowTint.rgb, _SnowColor.rgb, (half)saturate(geomN.y * 0.5 + 0.5));
            half3 albedo;
            #if !defined(UNITY_PASS_META)
            albedo = lerp(c.rgb, lerp(c.rgb, _SnowShadowTint.rgb, 0.45h), (half)frostEdge);
            albedo = lerp(albedo, snowCol, (half)snowCap);
            #else
            albedo = c.rgb;
            #endif

            half smoothness = lerp(_Glossiness, (half)_SnowSmoothness, (half)max(snowCap, frostEdge * 0.5));

            half3 sss = half3(0.0, 0.0, 0.0);
            #if defined(UNITY_PASS_FORWARDBASE)
                float3 toCam = _WorldSpaceCameraPos.xyz - IN.worldPos;
                float3 V = toCam * rsqrt(max(dot(toCam, toCam), 1e-6));
                float3 L = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));
                float backWrap = pow(saturate(dot(-V, L) * 0.5 + 0.5), 2.5);
                half3 sssTint = lerp(_TranslucencyColor.rgb, _SnowShadowTint.rgb, (half)snowCap);
                half3 folAmb;
                #if defined(LIGHTPROBE_SH)
                    folAmb = max(half3(0.0, 0.0, 0.0), ShadeSH9(half4(geomN, 1.0)));
                #else
                    folAmb = max(half3(0.0, 0.0, 0.0), (half3)UNITY_LIGHTMODEL_AMBIENT.rgb);
                #endif
                half3 lightRef = saturate(_LightColor0.rgb * 0.70 + folAmb * 0.45);
                sss = sssTint * albedo * lightRef * (half)(_TranslucencyStrength * (0.28 + 0.72 * backWrap));
            #endif

            o.Albedo = albedo;
            o.Normal = n;
            o.Metallic = lerp(_Metallic, 0.0h, (half)snowCap);
            o.Smoothness = smoothness;
            o.Emission = sss;
            o.Alpha = c.a;
        }
        ENDCG
    }

    FallBack "Transparent/Cutout/Diffuse"
    CustomEditor "VRCSnow.Editor.VRCSnowFoliageShaderGUI"
}
