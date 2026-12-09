Shader "VRCSnow/Surface/LitSnowTessellated"
{
    Properties
    {
        _Color ("Base Color", Color) = (0.81, 0.84, 0.89, 1.0)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        [Normal] _BumpMap ("Surface Normal Map", 2D) = "bump" {}
        _BumpScale ("Surface Normal Scale", Range(0.0, 2.0)) = 0.8
        _Glossiness ("Base Smoothness", Range(0.0, 1.0)) = 0.14
        _Metallic ("Base Metallic", Range(0.0, 1.0)) = 0.0

        [NoScaleOffset] _SnowMaskTex ("Packed Snow Masks (R:Drift G:Erosion B:Crevice A:Sparkle)", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _SnowNormalTex ("Powder Snow Normal Map", 2D) = "bump" {}
        [NoScaleOffset] [Normal] _SnowPowderNormalTex ("Fine Sugar-Powder Micro-Normal", 2D) = "bump" {}
        [NoScaleOffset] _SnowGlintDictTex ("Chermain 2020 Glint BRDF Dictionary", 2D) = "gray" {}

        [ToggleUI] _UseLocalUV ("Moving Object Mode (Lock Snow to Mesh UV)", Float) = 0.0
        [ToggleUI] _UseRoofOcclusion ("Auto Clear Under Roofs & Mask Zones", Float) = 1.0

        _SnowScale ("World Snow Pattern Scale", Range(0.02, 0.6)) = 0.16
        _SnowCoverage ("Snow Coverage Multiplier", Range(0.0, 2.0)) = 2.0
        _SnowThickness ("Snow Blanket Thickness", Range(0.0, 2.0)) = 1.0
        _SlopeCutoff ("Slope Cutoff (Normal Alignment)", Range(-0.5, 0.95)) = -0.25
        _SlopeFalloff ("Slope Blend Softness", Range(0.04, 0.8)) = 0.25
        _WindBuildupMul ("Windward Side Snow Buildup", Range(0.0, 1.5)) = 0.85
        _TransitionSharpness ("Snow Edge Transition Sharpness", Range(1.0, 14.0)) = 3.0
        _BreakupIntensity ("Noise Breakup Intensity", Range(0.0, 1.2)) = 0.18
        _CreviceFill ("Crevice-First Groove Fill", Range(0.0, 1.0)) = 0.20
        _HeightOffset ("Snow Height Bias (Z Offset)", Range(-0.5, 0.5)) = 0.0

        _SnowColor ("Fresh Snow Albedo", Color) = (0.91, 0.93, 0.96, 1.0)
        _SnowShadowTint ("Snow Shadow & Subsurface Ice Tint", Color) = (0.58, 0.65, 0.76, 1.0)
        _SnowSmoothness ("Snow Surface Smoothness", Range(0.04, 0.75)) = 0.14
        _SnowNormalScale ("Snow Powder Normal Relief", Range(0.0, 2.0)) = 1.15
        _PowderNormalScale ("Close-Up Sugar-Powder Micro-Grain", Range(0.0, 1.5)) = 0.72
        _SnowFlatten ("Underlying Bump Flattening", Range(0.0, 1.0)) = 0.82
        _SubsurfaceStrength ("Snow Subsurface Depth", Range(0.0, 2.0)) = 0.34
        _SnowVelvet ("Porous Snow Velvet Retroreflection", Range(0.0, 1.2)) = 0.50

        _GlimmerIntensity ("VR Pinpoint Ice Crystal Glimmer", Range(0.0, 2.5)) = 0.36
        _GlimmerDensity ("Ice Crystal Grain Density", Range(50.0, 240.0)) = 135.0
        _GlimmerThreshold ("Sparkle Pinpoint Threshold", Range(0.45, 0.98)) = 0.78

        _FootprintStrength ("Avatar Footprint Trail Visibility", Range(0.0, 1.5)) = 1.15
        _FootprintSinkDepth ("3D Boot Sink Depth (m)", Range(0.0, 1.0)) = 0.105
        _FootprintRimHeight ("3D Displaced Snow Rim Lift (m)", Range(0.0, 0.25)) = 0.028

        _DeepSnowLiftMul ("Deep Snow 1m Lift Multiplier", Range(0.0, 1.25)) = 0.72
        [ToggleUI] _HideBelowGround ("Sink Indoors Beneath Floor (1m Blanket Mode)", Float) = 0.0

        _TessFactor ("DX11 Adaptive Footprint Tessellation (1..8x)", Range(1.0, 8.0)) = 5.5
        _TessMaxDist ("Tessellation Active Distance (m)", Range(4.0, 18.0)) = 9.5

        _FallbackSnow ("Preview Snow Accumulation", Range(0.0, 1.0)) = 0.82
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 350

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow vertex:vert tessellate:tessFootprint
        #pragma target 4.6
        #pragma multi_compile_fragment _ VERTEXLIGHT_ON

        #include "Tessellation.cginc"
        #include "Includes/VRCSnow_SurfaceAccumulation.cginc"

        sampler2D _MainTex;
        sampler2D _BumpMap;
        fixed4 _Color;
        half _BumpScale;
        half _Glossiness;
        half _Metallic;

        float _UseLocalUV;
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

        fixed4 _SnowColor;
        fixed4 _SnowShadowTint;
        float _SnowSmoothness;
        float _SnowNormalScale;
        float _PowderNormalScale;
        float _SnowFlatten;
        float _SubsurfaceStrength;
        float _SnowVelvet;

        float _GlimmerIntensity;
        float _GlimmerDensity;
        float _GlimmerThreshold;

        float _FootprintStrength;
        float _FootprintSinkDepth;
        float _FootprintRimHeight;
        float _DeepSnowLiftMul;
        float _HideBelowGround;
        float _TessFactor;
        float _TessMaxDist;
        float _FallbackSnow;

        struct Input
        {
            float2 uv_MainTex;
            float2 uv_BumpMap;
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        };

        // GDC 2014 Adaptive Footprint Tessellation:
        // Strictly symmetric per-vertex factor -> UnityCalcTriEdgeTessFactors guarantees ZERO T-junction cracks!
        // Untouched snow & distant triangles stay at 1.0x (zero extra GPU vertices); footprints within 9.5m refine to ~1.4cm!
        inline float CalcVertexFootprintTess(float4 localVert)
        {
            if (_TessFactor <= 1.05 || _FootprintStrength <= 0.01 || VRCSnow_GetQualityTier() >= 1.5)
            {
                return 1.0;
            }
            float invSpan = _UdonVRCSnow_TrailOrigin.w;
            if (invSpan <= 1e-5 || _UdonVRCSnow_TrailDeltaUV.w <= 0.01)
            {
                return 1.0;
            }

            // Measure distance from _UdonVRCSnow_TrailOrigin (player center) so ShadowCaster, Left Eye & Right Eye share 100% identical tessellation!
            float3 wp = mul(unity_ObjectToWorld, localVert).xyz;
            float dist = distance(wp.xz, _UdonVRCSnow_TrailOrigin.xz);
            if (dist >= _TessMaxDist)
            {
                return 1.0;
            }

            float2 uv = (wp.xz - _UdonVRCSnow_TrailOrigin.xz) * invSpan + 0.5;
            if (uv.x < 0.01 || uv.x > 0.99 || uv.y < 0.01 || uv.y > 0.99)
            {
                return 1.0;
            }

            // Sample center + neighborhood so bordering snow triangles refine smoothly before boot/wade trench rim!
            float deepD = VRCSnow_GetDeepSnowDepth(0.0);
            float pad = lerp(0.16, 0.34, saturate(deepD)) * invSpan;
            float2 c0 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv, 0.0, 0.0)).rg;
            float2 c1 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(saturate(uv + float2( pad, 0.0)), 0.0, 0.0)).rg;
            float2 c2 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(saturate(uv + float2(-pad, 0.0)), 0.0, 0.0)).rg;
            float2 c3 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(saturate(uv + float2(0.0,  pad)), 0.0, 0.0)).rg;
            float2 c4 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(saturate(uv + float2(0.0, -pad)), 0.0, 0.0)).rg;

            float trailSignal = max(max(c0.r + c0.g, max(c1.r + c1.g, c2.r + c2.g)), max(c3.r + c3.g, c4.r + c4.g));
            float active = smoothstep(0.006, 0.12, trailSignal);
            float distW = saturate(1.0 - (dist - 2.0) / max(1.0, _TessMaxDist - 2.0));
            return lerp(1.0, max(1.0, _TessFactor), active * distW);
        }

        float4 tessFootprint(appdata_full v0, appdata_full v1, appdata_full v2)
        {
            float3 f;
            f.x = CalcVertexFootprintTess(v0.vertex);
            f.y = CalcVertexFootprintTess(v1.vertex);
            f.z = CalcVertexFootprintTess(v2.vertex);
            return UnityCalcTriEdgeTessFactors(f);
        }

        void vert(inout appdata_full v)
        {
            // Synthesize safe fallback tangent on meshes lacking vertex tangents (prevents NaN world normals!)
            if (dot(v.tangent.xyz, v.tangent.xyz) < 1e-6)
            {
                float3 fallbackT = (abs(v.normal.y) < 0.99) ? normalize(cross(float3(0.0, 1.0, 0.0), v.normal)) : float3(1.0, 0.0, 0.0);
                v.tangent = float4(fallbackT, 1.0);
            }

            float accum = VRCSnow_GetAccumulation(_FallbackSnow);
            float gThick = VRCSnow_GetGlobalThickness(0.75) * _SnowThickness;
            float deepDepth = VRCSnow_GetDeepSnowDepth(0.0) * _DeepSnowLiftMul;
            float walkMode = VRCSnow_GetDeepSnowWalkMode();

            float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
            float3 wn = UnityObjectToWorldNormal(v.normal);
            float upW = smoothstep(0.45, 0.82, wn.y);

            if (_HideBelowGround > 0.5)
            {
                // 1.0m Seamless Courtyard Deep-Snow Blanket Mode:
                // Automatically drops cleanly beneath indoor floors/pavilions/campfires and slopes organically into 1m outdoor snowdrifts!
                float baseWorldY = mul(unity_ObjectToWorld, float4(v.vertex.x, 0.0, v.vertex.z, 1.0)).y;
                float slopeMask = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleDeepSnowSlopeMask(wp) : 1.0;
                float edgeMask = saturate(v.color.a);
                float driftWave = 0.86 + 0.08 * sin(wp.x * 0.26 + wp.z * 0.14) + 0.06 * cos(wp.z * 0.32 - wp.x * 0.18);
                float effAccum = max(accum, saturate(deepDepth * 1.4));
                float targetH = deepDepth * effAccum * slopeMask * driftWave * edgeMask;

                // Continuous C1 sink ramp into indoor floor (eliminates binary 6-11cm cliff at doorways & blanket borders!)
                float hideT = 1.0 - smoothstep(0.002, 0.028, targetH);
                float baseH = lerp(targetH, -0.055, hideT);

                // Recompute world-space finite-difference 3D snowbank slope normal & blend smoothly to +Y as skirt tucks away
                float eps = 0.55;
                float3 wpX = wp + float3(eps, 0.0, 0.0);
                float3 wpZ = wp + float3(0.0, 0.0, eps);
                float sX = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleDeepSnowSlopeMask(wpX) : 1.0;
                float sZ = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleDeepSnowSlopeMask(wpZ) : 1.0;
                float wX = 0.86 + 0.08 * sin(wpX.x * 0.26 + wpX.z * 0.14) + 0.06 * cos(wpX.z * 0.32 - wpX.x * 0.18);
                float wZ = 0.86 + 0.08 * sin(wpZ.x * 0.26 + wpZ.z * 0.14) + 0.06 * cos(wpZ.z * 0.32 - wpZ.x * 0.18);
                float yX = deepDepth * effAccum * sX * wX * edgeMask;
                float yZ = deepDepth * effAccum * sZ * wZ * edgeMask;
                float dYdX = clamp((yX - targetH) / eps, -1.2, 1.2) * (1.0 - hideT);
                float dYdZ = clamp((yZ - targetH) / eps, -1.2, 1.2) * (1.0 - hideT);
                float3 worldSlopeN = normalize(float3(-dYdX, 1.0, -dYdZ));
                v.normal = normalize(mul(worldSlopeN, (float3x3)unity_ObjectToWorld));

                float finalH = baseH;
                float skirtFpGate = smoothstep(0.008, 0.045, targetH);
                if (_FootprintStrength > 0.01 && effAccum > 0.04 && skirtFpGate > 0.001)
                {
                    float pit, rim;
                    VRCSnow_SampleFootprintVertexDisp(wp, pit, rim);
                    float wadeSink = max(_FootprintSinkDepth, min(targetH * 0.88, 0.92));
                    float wadeRim  = max(_FootprintRimHeight, min(targetH * 0.22, 0.19));
                    float topSink  = lerp(_FootprintSinkDepth, 0.25, saturate(deepDepth));
                    float topRim   = lerp(_FootprintRimHeight, 0.065, saturate(deepDepth));
                    float effSink  = lerp(wadeSink, topSink, walkMode);
                    float effRim   = lerp(wadeRim, topRim, walkMode);

                    float dispY = (rim * effRim - pit * effSink) * effAccum * upW * saturate(_FootprintStrength) * skirtFpGate;
                    if (abs(dispY) > 1e-4)
                    {
                        float floorLimit = min(baseH, 0.022);
                        finalH = max(floorLimit, baseH + dispY);
                    }
                }
                float3 dispWp = float3(wp.x, baseWorldY + finalH, wp.z);
                v.vertex.xyz = mul(unity_WorldToObject, float4(dispWp, 1.0)).xyz;
                return;
            }

            if (accum > 0.02 || deepDepth > 0.01)
            {
                float effAccum = max(accum, saturate(deepDepth * 1.2));
                // Scale sculpted snow-bed cushion loft smoothly in consistent world-height units!
                float bedLoft = lerp(0.55, 1.55, saturate(gThick * 0.65));
                float baseWorldY = mul(unity_ObjectToWorld, float4(v.vertex.x, 0.0, v.vertex.z, 1.0)).y;
                float curWorldH = wp.y - baseWorldY;
                float slopeMask = (_UseRoofOcclusion > 0.5 && deepDepth > 0.01) ? VRCSnow_SampleDeepSnowSlopeMask(wp) : 1.0;
                float newWorldH = curWorldH;
                if (curWorldH > 0.028)
                {
                    newWorldH = 0.028 + (curWorldH - 0.028) * lerp(1.0, bedLoft, effAccum) + deepDepth * effAccum * slopeMask * smoothstep(0.028, 0.12, curWorldH);
                }

                if (_FootprintStrength > 0.01 && effAccum > 0.04)
                {
                    float pit, rim;
                    VRCSnow_SampleFootprintVertexDisp(wp, pit, rim);
                    float thickSinkMul = lerp(0.55, 1.35, saturate(gThick * 0.65));
                    float baseSink = _FootprintSinkDepth * thickSinkMul;
                    float wadeSink = max(baseSink, min(newWorldH * 0.86, 0.90));
                    float topSink  = max(baseSink, lerp(baseSink, 0.25, saturate(deepDepth)));
                    float effSink  = (deepDepth > 0.05) ? lerp(wadeSink, topSink, walkMode) : baseSink;
                    float effRim   = (deepDepth > 0.05) ? lerp(max(_FootprintRimHeight, min(newWorldH * 0.20, 0.18)), lerp(_FootprintRimHeight, 0.065, saturate(deepDepth)), walkMode) : _FootprintRimHeight;

                    // Smooth skirt taper & continuous floor clamp (ZERO 5cm tear AND ZERO floor punch-through on CourtyardSnowBed!)
                    float bedSkirtGate = smoothstep(0.002, 0.035, newWorldH);
                    float dispY = (rim * effRim - pit * effSink) * effAccum * upW * saturate(_FootprintStrength) * bedSkirtGate;
                    if (abs(dispY) > 1e-4)
                    {
                        float minBed = min(newWorldH, 0.024);
                        newWorldH = max(minBed, newWorldH + clamp(dispY, -effSink, effRim));
                    }
                }
                if (abs(newWorldH - curWorldH) > 1e-5)
                {
                    float3 dispWp = float3(wp.x, baseWorldY + newWorldH, wp.z);
                    v.vertex.xyz = mul(unity_WorldToObject, float4(dispWp, 1.0)).xyz;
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
            sIn.useTriplanar = 0.0;
            // Bug 1 Fix: Hardware-tessellated snow bed physically displaces vertices -> disable POM double-shift!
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
            sIn.wetEdgeDarken = 0.0;
            sIn.iceGlazeStrength = 0.0;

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

    FallBack "VRCSnow/Surface/LitSnowSurface"
    CustomEditor "VRCSnow.Editor.VRCSnowSurfaceShaderGUI"
}
