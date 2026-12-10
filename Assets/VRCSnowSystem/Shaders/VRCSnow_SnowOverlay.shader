Shader "VRCSnow/Overlay/SnowAccumOverlay"
{
    Properties
    {
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 2
        [ToggleUI] _UseLocalUV ("Moving Object Mode (Lock Snow to Mesh UV)", Float) = 0.0
        [ToggleUI] _UseRoofOcclusion ("Auto Clear Under Roofs, Air-Walls & Mask Zones", Float) = 1.0
        [ToggleUI] _UseTriplanar ("Triplanar Projection (Zero Stretching on Slopes & Walls)", Float) = 1.0

        [NoScaleOffset] _SnowMaskTex ("Packed Snow Masks (R:Drift G:Erosion B:Crevice A:Sparkle)", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _SnowNormalTex ("Powder Snow Normal Map", 2D) = "bump" {}
        [NoScaleOffset] [Normal] _SnowPowderNormalTex ("Fine Sugar-Powder Micro-Normal", 2D) = "bump" {}
        [NoScaleOffset] _SnowGlintDictTex ("Chermain 2020 Glint BRDF Dictionary", 2D) = "gray" {}

        _OverlayOpacity ("Overlay Master Opacity", Range(0.0, 1.5)) = 1.0
        _SnowScale ("World Snow Pattern Scale", Range(0.02, 0.6)) = 0.14
        _SnowCoverage ("Snow Coverage Multiplier", Range(0.0, 2.0)) = 1.05
        _SnowThickness ("Snow Blanket Thickness", Range(0.0, 2.0)) = 1.0
        _SlopeCutoff ("Slope Cutoff (Normal Alignment)", Range(-0.5, 0.95)) = 0.28
        _SlopeFalloff ("Slope Blend Softness", Range(0.04, 0.8)) = 0.32
        _WindBuildupMul ("Windward Side Snow Buildup", Range(0.0, 1.5)) = 0.85
        _TransitionSharpness ("Snow Edge Transition Sharpness", Range(1.0, 14.0)) = 3.0
        _BreakupIntensity ("Noise Breakup Intensity", Range(0.0, 1.2)) = 0.52
        _CreviceFill ("Crevice / Edge Bias", Range(0.0, 1.0)) = 0.55
        _HeightOffset ("Snow Height Bias (Z Offset)", Range(-0.5, 0.5)) = 0.0
        _SnowLoftHeight ("Optional Smooth-Mesh Pillow Loft (m, 0=Off)", Range(0.0, 0.05)) = 0.0

        _SnowColor ("Fresh Snow Albedo", Color) = (0.91, 0.93, 0.96, 1.0)
        _SnowShadowTint ("Snow Shadow & Subsurface Ice Tint", Color) = (0.58, 0.65, 0.76, 1.0)
        _SnowSmoothness ("Snow Surface Smoothness", Range(0.04, 0.75)) = 0.14
        _SnowNormalScale ("Snow Powder Normal Relief", Range(0.0, 2.0)) = 1.15
        _PowderNormalScale ("Close-Up Sugar-Powder Micro-Grain", Range(0.0, 1.5)) = 0.72
        _SubsurfaceStrength ("Snow Subsurface Depth", Range(0.0, 2.0)) = 0.34
        _SnowVelvet ("Porous Snow Velvet Retroreflection", Range(0.0, 1.2)) = 0.50
        _ContactEdgeDarken ("Snow Edge Contact Shadow", Range(0.0, 1.0)) = 0.32

        _GlimmerIntensity ("VR Pinpoint Ice Crystal Glimmer", Range(0.0, 2.5)) = 0.36
        _GlimmerDensity ("Ice Crystal Grain Density", Range(50.0, 240.0)) = 135.0
        _GlimmerThreshold ("Sparkle Pinpoint Threshold", Range(0.45, 0.98)) = 0.78
        _FootprintStrength ("Avatar Footprint Trail Visibility", Range(0.0, 1.5)) = 0.85

        _FallbackSnow ("Preview Snow Accumulation", Range(0.0, 1.0)) = 0.82
    }

    SubShader
    {
        Tags
        {
            // Queue <= 2500 (AlphaTest+40 = 2490) runs inside Unity Built-in RP's shadowed ForwardBase pass so
            // overlaid snow receives REAL-TIME directional sun shadows (SHADOWS_SCREEN), while RenderType="Transparent"
            // + ZWrite Off + ForceNoShadowCasting keeps it out of _CameraDepthTexture & OccDepthOnly!
            "Queue" = "AlphaTest+40"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
        }

        CGINCLUDE
        #define VRCSNOW_ENABLE_VRCLV
        #include "UnityCG.cginc"
        #include "Lighting.cginc"
        #include "Includes/VRCSnow_Common.cginc"

        float _UseLocalUV;
        float _UseRoofOcclusion;
        float _UseTriplanar;
        float _OverlayOpacity;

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
        float _SnowLoftHeight;

        fixed4 _SnowColor;
        fixed4 _SnowShadowTint;
        float _SnowSmoothness;
        float _SnowNormalScale;
        float _PowderNormalScale;
        float _SubsurfaceStrength;
        float _SnowVelvet;
        float _ContactEdgeDarken;

        float _GlimmerIntensity;
        float _GlimmerDensity;
        float _GlimmerThreshold;
        float _FootprintStrength;
        float _FallbackSnow;

        struct appdata_ov
        {
            float4 vertex  : POSITION;
            float3 normal  : NORMAL;
            float4 tangent : TANGENT;
            float2 uv      : TEXCOORD0;
            float2 uv1     : TEXCOORD1;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        // Shared Pass-1, Pass-2 & Pass-3 micro anti-Z-fight clearance + optional smooth-mesh pillow loft.
        // Default _SnowLoftHeight = 0.0 keeps hard-edged architectural cubes/railings/steps flush (ZERO floating wafers!),
        // relying on Offset (-2,-3 for Pass 1/3; -1,-1 for Pass 2 DepthSeal) + 0.4mm clearance to stop DX12 Z-fighting cleanly!
        inline float3 VRCSnow_ApplyOverlayPillowLoft(float3 wp, float2 uv, float3 wN, float accumVal, float covVal, float thickVal)
        {
            if (accumVal <= 0.002 || covVal <= 0.002 || _SnowCoverage <= 0.002 || _OverlayOpacity <= 0.002) return wp;
            float baseUp = smoothstep(0.08, 0.35, wN.y);
            if (baseUp <= 0.002) return wp;
            float3 lifted = wp;
            // Microscopic 0.4mm clearance + layered depth offsets kills DX12 Z-fighting with zero visible detachment on hard cube corners
            lifted.y += 0.0004 * saturate(accumVal * 3.0) * baseUp;
            float upW = smoothstep(0.22, 0.62, wN.y);
            if (_SnowLoftHeight > 1e-4 && upW > 0.005)
            {
                float2 wCoords = (_UseLocalUV > 0.5) ? (uv * 5.0) : wp.xz;
                float waveA = sin(wCoords.x * 1.15 + sin(wCoords.y * 0.78)) * cos(wCoords.y * 1.05 - cos(wCoords.x * 0.68));
                float waveB = sin(wCoords.x * 2.40 - wCoords.y * 1.95);
                float pillowWave = saturate(0.5 + 0.34 * waveA + 0.16 * waveB);
                float loft = _SnowLoftHeight * (0.18 + 0.82 * pillowWave) * upW * saturate(accumVal * 1.35) * saturate(thickVal * 0.85);
                lifted.y += loft;
            }
            return lifted;
        }

        // Gram-Schmidt orthonormal world TBN (safe under non-uniform scale & meshes lacking vertex tangents!)
        inline void VRCSnow_BuildOrthoTBN(float3 wN, float4 objTangent, out float3 wT, out float3 wB)
        {
            if (dot(objTangent.xyz, objTangent.xyz) > 1e-6)
            {
                float3 rawT = UnityObjectToWorldDir(objTangent.xyz);
                rawT = rawT - wN * dot(rawT, wN);
                float tLen2 = dot(rawT, rawT);
                wT = (tLen2 > 1e-6)
                    ? (rawT * rsqrt(tLen2))
                    : normalize(cross((abs(wN.y) < 0.99) ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), wN));
            }
            else
            {
                wT = normalize(cross((abs(wN.y) < 0.99) ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), wN));
            }
            float tSign = (objTangent.w < 0.0) ? -1.0 : 1.0;
            wB = cross(wN, wT) * (tSign * unity_WorldTransformParams.w);
        }
        ENDCG

        // Pass 1: Non-destructive ForwardBase Powder Snow Overlay (preserves lilToon / Poiyomi / custom shaders!)
        // Uses Offset -2, -3 (strictly closer than Pass 2's DepthSeal -1, -1) so Pass 1 can NEVER be Z-rejected by Pass 2
        // under any DX12 / Graphics Jobs / multi-pass execution order.
        Pass
        {
            Name "SnowOverlayForwardBase"
            Tags { "LightMode" = "ForwardBase" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -2, -3
            Cull [_Cull]

            CGPROGRAM
            #pragma vertex vertBase
            #pragma fragment fragBase
            #pragma target 3.5
            #pragma multi_compile_fwdbase
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "AutoLight.cginc"
            #include "Includes/VRCSnow_SurfaceAccumulation.cginc"

            struct v2f_ov
            {
                float4 pos      : SV_POSITION;
                float2 uv       : TEXCOORD0;
                float4 worldPos : TEXCOORD1; // xyz = worldPos, w = VERTEXLIGHT_ON flag (forwarded from standard multi_compile_fwdbase vertex stage)
                float3 worldN   : TEXCOORD2;
                float3 worldT   : TEXCOORD3;
                float3 worldB   : TEXCOORD4;
                UNITY_SHADOW_COORDS(5)
                UNITY_FOG_COORDS(6)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f_ov vertBase(appdata_ov v)
            {
                v2f_ov o;
                UNITY_INITIALIZE_OUTPUT(v2f_ov, o);
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 wN = UnityObjectToWorldNormal(v.normal);
                float3 wT, wB;
                VRCSnow_BuildOrthoTBN(wN, v.tangent, wT, wB);

                float accumV = (_UdonVRCSnow_Params.w > 0.5) ? saturate(_UdonVRCSnow_Params.y) : _FallbackSnow;
                float covV   = (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 0.5) ? clamp(_UdonVRCSnow_Cover.x, 0.0, 4.0) : 1.0;
                float thickV = (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 0.5) ? clamp(_UdonVRCSnow_Cover.y, 0.0, 4.0) : 0.75;
                float3 dispWp = VRCSnow_ApplyOverlayPillowLoft(wp, v.uv, wN, accumV, covV, thickV * _SnowThickness);

                o.pos = UnityWorldToClipPos(dispWp);
                o.uv = v.uv;
                #if defined(VERTEXLIGHT_ON)
                    o.worldPos = float4(wp, 1.0);
                #else
                    o.worldPos = float4(wp, 0.0);
                #endif
                o.worldN = wN;
                o.worldT = wT;
                o.worldB = wB;
                UNITY_TRANSFER_SHADOW(o, v.uv1);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            inline float3 VRCSnow_OverlayBoxProject(float3 reflDir, float3 worldPos)
            {
                #if UNITY_SPECCUBE_BOX_PROJECTION
                if (unity_SpecCube0_ProbePosition.w > 0.0)
                {
                    float3 nrdir = normalize(reflDir);
                    float3 safeDir = nrdir + ((nrdir >= 0.0) ? 1e-5 : -1e-5);
                    float3 rbmax = (unity_SpecCube0_BoxMax.xyz - worldPos) / safeDir;
                    float3 rbmin = (unity_SpecCube0_BoxMin.xyz - worldPos) / safeDir;
                    float3 rbminmax = (nrdir >= 0.0) ? rbmax : rbmin;
                    float fa = max(0.0, min(min(rbminmax.x, rbminmax.y), rbminmax.z));
                    return (worldPos + nrdir * fa) - unity_SpecCube0_ProbePosition.xyz;
                }
                #endif
                return reflDir;
            }

            half4 fragBase(v2f_ov i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 wp = i.worldPos.xyz;
                float hasVertexLights = i.worldPos.w;
                // Precompute screen-space derivatives & ForwardBase shadow attenuation BEFORE ANY divergent returns (clean DX11/DX12/VR quad gradients!)
                float3 dwpX = ddx(wp);
                float3 dwpY = ddy(wp);
                float2 duvX = ddx(i.uv);
                float2 duvY = ddy(i.uv);
                float worldFootprint = max(length(dwpX), length(dwpY));
                UNITY_LIGHT_ATTENUATION(dirShadowAtten, i, wp);

                float accum = VRCSnow_GetAccumulation(_FallbackSnow);
                float globalCov = VRCSnow_GetGlobalCoverage(1.0);
                float globalThick = VRCSnow_GetGlobalThickness(0.75);
                float effCoverage = _SnowCoverage * globalCov;
                if (accum <= 0.002 || effCoverage <= 0.002 || _OverlayOpacity <= 0.002)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float nLen2 = dot(i.worldN, i.worldN);
                float3 geomN = (nLen2 > 1e-6) ? (i.worldN * rsqrt(nLen2)) : float3(0.0, 1.0, 0.0);
                float3 rawT = i.worldT - geomN * dot(i.worldT, geomN);
                float tLen2 = dot(rawT, rawT);
                float3 T = (tLen2 > 1e-6)
                    ? (rawT * rsqrt(tLen2))
                    : normalize(cross((abs(geomN.y) < 0.99) ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), geomN));
                float3 rawB = i.worldB - geomN * dot(i.worldB, geomN) - T * dot(i.worldB, T);
                float bLen2 = dot(rawB, rawB);
                float3 B = (bLen2 > 1e-6) ? (rawB * rsqrt(bLen2)) : cross(geomN, T);

                bool isLocalMode = (_UseLocalUV > 0.5);
                bool useTri = (_UseTriplanar > 0.5) && !isLocalMode;
                float3 absN = abs(geomN);
                float3 triW = absN * absN;
                triW *= triW;
                triW /= max(dot(triW, float3(1.0, 1.0, 1.0)), 1e-4);

                half4 macroDriftSample = VRCSnow_SampleMaskTriplanar(wp + float3(11.3, 4.7, 7.1), triW, _SnowScale * 0.46, useTri, isLocalMode, i.uv, dwpX, dwpY, duvX, duvY);
                half4 maskSample       = VRCSnow_SampleMaskTriplanar(wp, triW, _SnowScale, useTri, isLocalMode, i.uv, dwpX, dwpY, duvX, duvY);
                half4 fineBreakSample  = VRCSnow_SampleMaskTriplanar(wp + float3(3.7, 1.9, 5.3), triW, _SnowScale * 3.1, useTri, isLocalMode, i.uv, dwpX, dwpY, duvX, duvY);

                // Roof + NoSnowBlocker + 3D MaskZone automatic snow clearance!
                float roofExp = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleBuildingRoofNormal(wp, geomN) : 1.0;
                float boxExp  = VRCSnow_SampleCustomMaskBoxes(wp, (float)maskSample.r);
                float exposure = min(roofExp, boxExp);
                if (exposure <= 0.002)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                float windMag = length(windVel.xz);
                float2 windDir = (windMag > 0.05) ? (windVel.xz / windMag) : float2(0.0, 0.0);
                float globalWindBuildup = VRCSnow_GetWindBuildup(0.55);
                float windPush = saturate(windMag / 7.5) * globalWindBuildup * _WindBuildupMul;
                float3 accumAxis = normalize(float3(-windDir.x * windPush * 0.30, 1.0, -windDir.y * windPush * 0.30));

                bool isArchProp = (_SnowCoverage < 1.65);
                float dirAlign = dot(geomN, accumAxis);
                float gravityKeep = isArchProp ? smoothstep(0.06, 0.28, geomN.y) : 1.0;
                float slopeMask = saturate((dirAlign - _SlopeCutoff) / max(0.04, _SlopeFalloff)) * gravityKeep;

                float thickNorm = saturate(_SnowThickness * globalThick * 0.85);
                float fullCoverBlanket = smoothstep(1.06, 1.60, globalCov);
                float globalBreakup = VRCSnow_GetBreakupBias(0.45);
                float effBreakup = saturate(_BreakupIntensity * (0.60 + 0.95 * globalBreakup)) * (1.0 - fullCoverBlanket);

                float macroDrift = (float)macroDriftSample.r * 0.65 + (float)macroDriftSample.g * 0.35;
                float medDrift   = (float)maskSample.r * 0.58 + (float)maskSample.g * 0.42;
                float fineDrift  = (float)fineBreakSample.g * 0.60 + (float)fineBreakSample.r * 0.40;
                float rawNoise   = macroDrift * 0.46 + medDrift * 0.34 + fineDrift * 0.20;
                float noiseField = smoothstep(0.24, 0.76, rawNoise);

                float scourFactor = isArchProp ? (0.95 + 0.30 * (1.0 - geomN.y)) : 0.44;
                float edgeStability = smoothstep(0.0, 0.44, slopeMask);
                float edgeErosion = (1.0 - edgeStability) * (1.0 - fineDrift) * 0.18 * (1.0 - fullCoverBlanket);

                float snowDriver = accum * effCoverage * exposure * slopeMask;
                float accumExpGate = saturate(accum * 2.2) * exposure;
                float heightSignal = snowDriver
                                   + (_CreviceFill * 0.16 * (0.65 + 0.45 * thickNorm) + fullCoverBlanket * 0.92 + _HeightOffset) * slopeMask * accumExpGate
                                   - (1.0 - noiseField) * (effBreakup * scourFactor)
                                   - edgeErosion;

                // Dual-stage soft-edge / solid-core accumulation curve (opaque piled snow on steep roofs, soft feathered rim!)
                float cutThresh = isArchProp ? lerp(0.26, 0.04, fullCoverBlanket) : 0.14;
                float sharpness = max(1.0, _TransitionSharpness * (isArchProp ? lerp(0.75, 1.05, thickNorm) : 0.90));
                float outerFrost = saturate((heightSignal - (cutThresh - 0.06)) * (sharpness * 0.85));
                float innerCore  = saturate((heightSignal - (cutThresh + 0.02)) * (sharpness * 1.55));
                float rawThick   = smoothstep(0.0, 1.0, lerp(outerFrost, innerCore, 0.65));
                float snowMask   = rawThick * smoothstep(0.0, 0.04, snowDriver + fullCoverBlanket * slopeMask * accum * exposure);

                // Subtle cool contact-AO shadow band right along snow edge so overlaid snow sits firmly on underlying surface
                float edgeAO = smoothstep(0.00, 0.24, heightSignal) * (1.0 - smoothstep(0.06, 0.45, snowMask)) * exposure * accum * _ContactEdgeDarken;
                if (snowMask <= 0.002 && edgeAO <= 0.004)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float3 toCam = _WorldSpaceCameraPos.xyz - wp;
                float viewDist = max(length(toCam), 1e-4);
                float3 V = toCam / viewDist;
                float microFade = 1.0 - smoothstep(5.5, 18.0, viewDist);
                float snowEdgeLip = smoothstep(0.04, 0.46, snowMask) * (1.0 - smoothstep(0.46, 0.94, snowMask));
                float effMacroNormal = _SnowNormalScale * lerp(0.62, 1.38, thickNorm) * (1.0 + snowEdgeLip * lerp(0.65, 1.55, thickNorm));

                float pillowH;
                half3 pillowTS;
                VRCSnow_EvalPillowBillow(wp, i.uv, T, B, isLocalMode, _SnowScale, viewDist, effMacroNormal, pillowH, pillowTS);

                float moundHeight = smoothstep(0.12, 0.88, pillowH * 0.56 + macroDrift * 0.24 + medDrift * 0.12 + (float)maskSample.b * 0.08);
                float snowThickness = saturate(smoothstep(0.06, 0.90, snowMask) * lerp(0.32, 1.0, thickNorm) * (0.34 + 0.66 * moundHeight) + fullCoverBlanket * slopeMask * thickNorm * accumExpGate * 0.42);

                half3 snowNormTS = VRCSnow_SampleSnowNormalsTriplanar(
                    wp, triW, _SnowScale * 2.1, _SnowScale * 14.5,
                    effMacroNormal, _PowderNormalScale * microFade, useTri, isLocalMode, i.uv,
                    dwpX, dwpY, duvX, duvY);

                // Combine baked Houdini snow ripples + smooth analytical pillow curvature
                snowNormTS = normalize(half3(snowNormTS.xy + pillowTS.xy, max(0.18h, snowNormTS.z * pillowTS.z)));

                // Footprints on flat snow overlays
                float dirLen = length(_WorldSpaceLightPos0.xyz);
                float3 Ldir = (dirLen > 1e-4) ? (_WorldSpaceLightPos0.xyz / dirLen) : float3(0.32, 0.88, 0.35);
                float fpPit = 0.0;
                float fpRim = 0.0;
                float fpSelfShadow = 1.0;
                float slopeFpFade = smoothstep(0.42, 0.78, geomN.y);
                if (!isLocalMode && slopeFpFade > 0.005 && _FootprintStrength > 0.01 && snowMask > 0.02)
                {
                    float2 fpSlopeXZ;
                    VRCSnow_SampleFootprintTrail(wp, fpSlopeXZ, fpPit, fpRim);
                    float deepDepth = VRCSnow_GetDeepSnowDepth(0.0);
                    float fpGain = saturate(_FootprintStrength * (0.48 + 0.68 * thickNorm + deepDepth * 0.35)) * slopeFpFade;
                    fpPit = saturate(fpPit * fpGain);
                    fpRim = saturate(fpRim * fpGain);
                    if (fpPit > 0.005 || fpRim > 0.005)
                    {
                        float slopeAmp = 1.05 + deepDepth * 0.85;
                        float3 worldSlope = float3(fpSlopeXZ.x * fpGain, 0.0, fpSlopeXZ.y * fpGain);
                        snowNormTS.x += (half)(dot(worldSlope, T) * snowMask * slopeAmp);
                        snowNormTS.y += (half)(dot(worldSlope, B) * snowMask * slopeAmp);
                        snowNormTS = normalize(snowNormTS);
                        fpSelfShadow = VRCSnow_EvalFootprintSelfShadow(wp, Ldir, fpPit, fpRim);
                        float thinScuff = saturate(1.0 - accum * 1.25) * 0.35;
                        snowMask *= (1.0 - fpPit * thinScuff);
                    }
                }

                float3 finalWorldN = normalize(T * snowNormTS.x + B * snowNormTS.y + geomN * snowNormTS.z);

                // Luminous multi-scattered snow albedo with ambient/night-visible pillow undulation relief!
                float shadowWrap = saturate(dot(finalWorldN, Ldir) * 0.48 + 0.52);
                float normalSkyUp = saturate(finalWorldN.y * 0.55 + 0.45);
                float3 skyKeyDir = normalize(float3(-windDir.x * 0.34 + 0.28, 0.84, -windDir.y * 0.34 + 0.22));
                float pillowTilt = saturate(dot(finalWorldN, skyKeyDir) * 0.65 + 0.35);
                float pillowShade = smoothstep(0.10, 0.92, saturate(moundHeight * 0.54 + pillowTilt * 0.36 + (float)maskSample.b * 0.10));
                float reliefStrength = saturate(_SnowNormalScale * 0.62) * lerp(0.55, 1.05, thickNorm);
                float pillowAO = lerp(1.0, lerp(0.84, 1.05, pillowShade), saturate(reliefStrength));
                float edgeCushionLift = smoothstep(0.18, 0.72, snowMask) * (1.0 - smoothstep(0.72, 0.98, snowMask)) * 0.055 * thickNorm;
                half3 snowTint = lerp(_SnowShadowTint.rgb, _SnowColor.rgb, (half)saturate(0.46 + 0.54 * shadowWrap * pillowAO));
                half thicknessLift = (half)(lerp(0.90, 1.06, saturate(snowThickness * 0.62 + pillowShade * 0.38)) + edgeCushionLift);
                float nv = saturate(dot(finalWorldN, V));
                float velvetFactor = pow(max(1e-4, 1.0 - nv), 2.2) * saturate(_SnowVelvet) * (0.50 + 0.50 * shadowWrap);
                half3 velvetLift = lerp(half3(1.0, 1.0, 1.0), half3(1.10, 1.11, 1.13), (half)velvetFactor);
                half3 erosionVar = lerp((half3)0.91, (half3)1.06, (half)((float)maskSample.g * 0.52 + (float)fineBreakSample.r * 0.48));
                half3 snowAlbedo = snowTint * erosionVar * velvetLift * thicknessLift;

                half3 compressedPitCol = _SnowShadowTint.rgb * (half)(0.56 + 0.16 * fpSelfShadow);
                snowAlbedo = lerp(snowAlbedo, compressedPitCol, (half)saturate(fpPit * 0.72 + (1.0 - fpSelfShadow) * 0.55));
                snowAlbedo *= (1.0h + (half)(fpRim * 0.065));

                // Direct sun (using hoisted ForwardBase directional shadow/shadowmask!) + VRCLV/LIGHTPROBE_SH ambient + Reflection Probe + 4-point lights
                float ndl = saturate(dot(finalWorldN, Ldir));
                float wrapNdl = saturate((dot(finalWorldN, Ldir) + 0.32) / 1.32);
                half3 directDiff = (dirLen > 1e-4) ? (_LightColor0.rgb * (half)(wrapNdl * dirShadowAtten)) : half3(0.0, 0.0, 0.0);

                // Safe directional SH (guarded by LIGHTPROBE_SH so baked/DX12 worlds never read stale bright cyan SH registers!)
                half3 rawSH;
                #if defined(LIGHTPROBE_SH)
                    rawSH = max(half3(0.0, 0.0, 0.0), ShadeSH9(half4(finalWorldN, 1.0)));
                #else
                    rawSH = max(half3(0.0, 0.0, 0.0), (half3)UNITY_LIGHTMODEL_AMBIENT.rgb);
                #endif
                half3 vrclvAmb = (half3)VRCSnow_SampleSpatialVolumeRadianceOnly(wp);
                half3 baseAmb = (dot(vrclvAmb, half3(1.0, 1.0, 1.0)) > 0.002h)
                    ? lerp(rawSH, vrclvAmb * (half)(0.75 + 0.35 * normalSkyUp), 0.72h)
                    : rawSH;
                // Gentle chroma taming on overly saturated cyan sky probes so night roofs look like real snow, not cyan plastic
                half ambLuma = dot(baseAmb, half3(0.299h, 0.587h, 0.114h));
                half3 balancedAmb = lerp(half3(ambLuma, ambLuma, ambLuma), baseAmb, 0.68h);
                // Hemispheric pillow crest-vs-valley ambient shading (true-black safe in pitch-dark worlds, zero self-glow!)
                half3 shAmbient = max(half3(0.0, 0.0, 0.0), balancedAmb) * (half)lerp(0.91, 1.11, pillowShade);

                float targetSmooth = lerp(_SnowSmoothness, 0.28, fpPit * 0.60);
                float rough = clamp(1.0 - targetSmooth, 0.22, 0.96);
                float3 R = reflect(-V, finalWorldN);
                float3 boxR = VRCSnow_OverlayBoxProject(R, wp);
                half4 envSamp = UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, boxR, rough * (1.7 - 0.7 * rough) * 6.0);
                half3 envCol = min(DecodeHDR(envSamp, unity_SpecCube0_HDR), half3(1.5, 1.5, 1.5));
                float fresnel = (0.014 + 0.14 * pow(1.0 - nv, 4.0) * targetSmooth) * saturate(moundHeight * 0.5 + 0.5);

                half3 directSpec = half3(0.0, 0.0, 0.0);
                if (dirLen > 1e-4 && ndl > 0.005)
                {
                    float3 rawH = Ldir + V;
                    float hLen2 = dot(rawH, rawH);
                    float3 H = (hLen2 > 1e-6) ? (rawH * rsqrt(hLen2)) : finalWorldN;
                    float specPow = lerp(12.0, 96.0, targetSmooth);
                    directSpec = _LightColor0.rgb * (half)(pow(saturate(dot(finalWorldN, H)), specPow) * ndl * dirShadowAtten * (0.08 + 0.32 * targetSmooth));
                }

                // Per-pixel 4-point-light evaluation gated cleanly by vertex-stage VERTEXLIGHT_ON (zero duplicate fragment pragma / PSO churn!)
                half3 pointLightCol = half3(0.0, 0.0, 0.0);
                [branch] if (hasVertexLights > 0.5)
                {
                    float4 toLX = unity_4LightPosX0 - wp.x;
                    float4 toLY = unity_4LightPosY0 - wp.y;
                    float4 toLZ = unity_4LightPosZ0 - wp.z;
                    float4 rawDistSq = toLX * toLX + toLY * toLY + toLZ * toLZ;
                    float4 distSq = max(0.05, rawDistSq);
                    float4 atten = 1.0 / (1.0 + distSq * unity_4LightAtten0);
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        if (rawDistSq[k] > 1e-5 && dot(unity_LightColor[k].rgb, half3(1.0, 1.0, 1.0)) > 1e-4)
                        {
                            float3 Lk = float3(toLX[k], toLY[k], toLZ[k]) * rsqrt(rawDistSq[k]);
                            float pNdl = saturate((dot(finalWorldN, Lk) + 0.25) / 1.25);
                            pointLightCol += unity_LightColor[k].rgb * (half)(atten[k] * pNdl);
                        }
                    }
                }

                // Subsurface ice-blue glow + Chermain (2020) needle-pinpoint crystal sparkle
                float sssBoost = VRCSnow_GetSubsurfaceBoost(1.0);
                float backScatter = pow(saturate(dot(-V, Ldir) * 0.5 + 0.5), 2.6);
                float grazing = pow(max(1e-4, 1.0 - nv), 2.8);
                half3 sceneLightRef = saturate(_LightColor0.rgb * (half)(0.58 * dirShadowAtten) + shAmbient * 0.48);
                half3 sssGlow = lerp(_SnowShadowTint.rgb, _SnowColor.rgb, 0.35h) * sceneLightRef
                              * (half)((0.28 + backScatter * 0.42 + grazing * 0.38) * _SubsurfaceStrength * sssBoost * lerp(0.65, 1.28, thickNorm) * 0.14 * snowMask * (1.0 - fpPit * 0.65));
                sssGlow = min(sssGlow, half3(0.095, 0.102, 0.115));

                float sparkleVis = saturate(dirShadowAtten + saturate(dot(pointLightCol, half3(1.0, 1.0, 1.0))));
                half3 sparkle = VRCSnow_EvalChermainGlintBRDFEx(
                    wp, T, B, finalWorldN, V,
                    (float)maskSample.a, _GlimmerDensity, _GlimmerThreshold, _GlimmerIntensity, worldFootprint, hasVertexLights) * (half)sparkleVis;

                half3 snowLit = snowAlbedo * (directDiff + shAmbient + pointLightCol)
                              + directSpec
                              + envCol * (half)fresnel
                              + sssGlow
                              + sparkle * (half)(snowMask * (1.0 - fpPit * 0.45));

                // Blend subtle dark contact edge into solid opaque piled powder snow (no smoky semi-transparent steep slopes!)
                float solidSnowAlpha = smoothstep(0.03, 0.52, snowMask);
                float snowAlpha = saturate(lerp(snowMask, solidSnowAlpha, 0.78) * _OverlayOpacity);
                float edgeAlpha = saturate(edgeAO * 0.34 * min(1.0, _OverlayOpacity));
                float finalAlpha = max(snowAlpha, edgeAlpha);
                half3 edgeCol = shAmbient * half3(0.18, 0.21, 0.26);
                float snowShare = snowAlpha / max(finalAlpha, 1e-4);
                half3 finalRGB = lerp(edgeCol, snowLit, (half)saturate(snowShare));

                half4 outCol = half4(finalRGB, (half)finalAlpha);
                UNITY_APPLY_FOG(i.fogCoord, outCol);
                return outCol;
            }
            ENDCG
        }

        // Pass 2: Ordered 4x4 Bayer Dithered Depth Seal (ColorMask 0, ZWrite On)
        // Uses Offset -1, -1: strictly closer than underlying base mesh (0, 0) so base ForwardAdd is Z-rejected
        // proportionally to snowAlpha (ZERO 2x blowout & ZERO buried texture bleed-through), while strictly behind
        // Pass 1 & Pass 3 (Offset -2, -3) so Pass 2 can NEVER Z-reject ForwardBase or ForwardAdd on any GPU/DX12 order!
        Pass
        {
            Name "SnowOverlayDepthSeal"
            Tags { "LightMode" = "Always" }
            ColorMask 0
            ZWrite On
            ZTest LEqual
            Offset -1, -1
            Cull [_Cull]

            CGPROGRAM
            #pragma vertex vertDepthSeal
            #pragma fragment fragDepthSeal
            #pragma target 3.5
            #pragma multi_compile_instancing

            #include "Includes/VRCSnow_SurfaceAccumulation.cginc"

            struct v2f_ds
            {
                float4 pos      : SV_POSITION;
                float2 uv       : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float3 worldN   : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f_ds vertDepthSeal(appdata_ov v)
            {
                v2f_ds o;
                UNITY_INITIALIZE_OUTPUT(v2f_ds, o);
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 wN = UnityObjectToWorldNormal(v.normal);

                float accumV = (_UdonVRCSnow_Params.w > 0.5) ? saturate(_UdonVRCSnow_Params.y) : _FallbackSnow;
                float covV   = (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 0.5) ? clamp(_UdonVRCSnow_Cover.x, 0.0, 4.0) : 1.0;
                float thickV = (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 0.5) ? clamp(_UdonVRCSnow_Cover.y, 0.0, 4.0) : 0.75;
                float3 dispWp = VRCSnow_ApplyOverlayPillowLoft(wp, v.uv, wN, accumV, covV, thickV * _SnowThickness);

                o.pos = UnityWorldToClipPos(dispWp);
                o.uv = v.uv;
                o.worldPos = wp;
                o.worldN = wN;
                return o;
            }

            half4 fragDepthSeal(v2f_ds i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 dwpX = ddx(i.worldPos);
                float3 dwpY = ddy(i.worldPos);
                float2 duvX = ddx(i.uv);
                float2 duvY = ddy(i.uv);

                float accum = VRCSnow_GetAccumulation(_FallbackSnow);
                float globalCov = VRCSnow_GetGlobalCoverage(1.0);
                float globalThick = VRCSnow_GetGlobalThickness(0.75);
                float effCoverage = _SnowCoverage * globalCov;
                if (accum <= 0.002 || effCoverage <= 0.002 || _OverlayOpacity <= 0.03)
                {
                    clip(-1.0);
                    return 0;
                }

                float nLen2 = dot(i.worldN, i.worldN);
                float3 geomN = (nLen2 > 1e-6) ? (i.worldN * rsqrt(nLen2)) : float3(0.0, 1.0, 0.0);
                bool isLocalMode = (_UseLocalUV > 0.5);
                bool useTri = (_UseTriplanar > 0.5) && !isLocalMode;
                float3 absN = abs(geomN);
                float3 triW = absN * absN;
                triW *= triW;
                triW /= max(dot(triW, float3(1.0, 1.0, 1.0)), 1e-4);

                half4 macroDriftSample = VRCSnow_SampleMaskTriplanar(i.worldPos + float3(11.3, 4.7, 7.1), triW, _SnowScale * 0.46, useTri, isLocalMode, i.uv, dwpX, dwpY, duvX, duvY);
                half4 maskSample       = VRCSnow_SampleMaskTriplanar(i.worldPos, triW, _SnowScale, useTri, isLocalMode, i.uv, dwpX, dwpY, duvX, duvY);
                half4 fineBreakSample  = VRCSnow_SampleMaskTriplanar(i.worldPos + float3(3.7, 1.9, 5.3), triW, _SnowScale * 3.1, useTri, isLocalMode, i.uv, dwpX, dwpY, duvX, duvY);

                float roofExp = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleBuildingRoofNormal(i.worldPos, geomN) : 1.0;
                float boxExp  = VRCSnow_SampleCustomMaskBoxes(i.worldPos, (float)maskSample.r);
                float exposure = min(roofExp, boxExp);
                if (exposure <= 0.002)
                {
                    clip(-1.0);
                    return 0;
                }

                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                float windMag = length(windVel.xz);
                float2 windDir = (windMag > 0.05) ? (windVel.xz / windMag) : float2(0.0, 0.0);
                float globalWindBuildup = VRCSnow_GetWindBuildup(0.55);
                float windPush = saturate(windMag / 7.5) * globalWindBuildup * _WindBuildupMul;
                float3 accumAxis = normalize(float3(-windDir.x * windPush * 0.30, 1.0, -windDir.y * windPush * 0.30));

                bool isArchProp = (_SnowCoverage < 1.65);
                float dirAlign = dot(geomN, accumAxis);
                float gravityKeep = isArchProp ? smoothstep(0.06, 0.28, geomN.y) : 1.0;
                float slopeMask = saturate((dirAlign - _SlopeCutoff) / max(0.04, _SlopeFalloff)) * gravityKeep;

                float thickNorm = saturate(_SnowThickness * globalThick * 0.85);
                float fullCoverBlanket = smoothstep(1.06, 1.60, globalCov);
                float globalBreakup = VRCSnow_GetBreakupBias(0.45);
                float effBreakup = saturate(_BreakupIntensity * (0.60 + 0.95 * globalBreakup)) * (1.0 - fullCoverBlanket);

                float macroDrift = (float)macroDriftSample.r * 0.65 + (float)macroDriftSample.g * 0.35;
                float medDrift   = (float)maskSample.r * 0.58 + (float)maskSample.g * 0.42;
                float fineDrift  = (float)fineBreakSample.g * 0.60 + (float)fineBreakSample.r * 0.40;
                float rawNoise   = macroDrift * 0.46 + medDrift * 0.34 + fineDrift * 0.20;
                float noiseField = smoothstep(0.24, 0.76, rawNoise);

                float scourFactor = isArchProp ? (0.95 + 0.30 * (1.0 - geomN.y)) : 0.44;
                float edgeStability = smoothstep(0.0, 0.44, slopeMask);
                float edgeErosion = (1.0 - edgeStability) * (1.0 - fineDrift) * 0.18 * (1.0 - fullCoverBlanket);

                float snowDriver = accum * effCoverage * exposure * slopeMask;
                float accumExpGate = saturate(accum * 2.2) * exposure;
                float heightSignal = snowDriver
                                   + (_CreviceFill * 0.16 * (0.65 + 0.45 * thickNorm) + fullCoverBlanket * 0.92 + _HeightOffset) * slopeMask * accumExpGate
                                   - (1.0 - noiseField) * (effBreakup * scourFactor)
                                   - edgeErosion;

                float cutThresh = isArchProp ? lerp(0.26, 0.04, fullCoverBlanket) : 0.14;
                float sharpness = max(1.0, _TransitionSharpness * (isArchProp ? lerp(0.75, 1.05, thickNorm) : 0.90));
                float outerFrost = saturate((heightSignal - (cutThresh - 0.06)) * (sharpness * 0.85));
                float innerCore  = saturate((heightSignal - (cutThresh + 0.02)) * (sharpness * 1.55));
                float rawThick   = smoothstep(0.0, 1.0, lerp(outerFrost, innerCore, 0.65));
                float snowMask   = rawThick * smoothstep(0.0, 0.04, snowDriver + fullCoverBlanket * slopeMask * accum * exposure);

                // Match Pass 1 & Pass 3 thin-snow footprint scuff so exposed footprints stay lit by base ForwardAdd
                float slopeFpFade = smoothstep(0.42, 0.78, geomN.y);
                if (!isLocalMode && slopeFpFade > 0.005 && _FootprintStrength > 0.01 && snowMask > 0.02 && accum < 0.80)
                {
                    float2 fpSlopeXZ;
                    float fpPit, fpRim;
                    VRCSnow_SampleFootprintTrail(i.worldPos, fpSlopeXZ, fpPit, fpRim);
                    float deepDepth = VRCSnow_GetDeepSnowDepth(0.0);
                    float fpGain = saturate(_FootprintStrength * (0.48 + 0.68 * thickNorm + deepDepth * 0.35)) * slopeFpFade;
                    fpPit = saturate(fpPit * fpGain);
                    float thinScuff = saturate(1.0 - accum * 1.25) * 0.35;
                    snowMask *= (1.0 - fpPit * thinScuff);
                }

                float solidSnowAlpha = smoothstep(0.03, 0.52, snowMask);
                float snowAlpha = saturate(lerp(snowMask, solidSnowAlpha, 0.78) * _OverlayOpacity);

                // 4x4 ordered Bayer matrix (16 uniform thresholds in (0, 1), zero shimmer):
                // Seals 0/16 at alpha<=0.03, 16/16 at alpha>=0.97, and exact alpha fraction across feathered transitions!
                uint2 px = (uint2)i.pos.xy & 3u;
                static const float bayer16[16] = {
                     0.5 / 16.0,  8.5 / 16.0,  2.5 / 16.0, 10.5 / 16.0,
                    12.5 / 16.0,  4.5 / 16.0, 14.5 / 16.0,  6.5 / 16.0,
                     3.5 / 16.0, 11.5 / 16.0,  1.5 / 16.0,  9.5 / 16.0,
                    15.5 / 16.0,  7.5 / 16.0, 13.5 / 16.0,  5.5 / 16.0
                };
                clip(snowAlpha - bayer16[px.y * 4u + px.x]);
                return 0;
            }
            ENDCG
        }

        // Pass 3: Full Normal-Mapped & Shadowed ForwardAdd for real-time Pixel Point/Spot Lights (campfires, streetlamps)
        // Uses Offset -2, -3 (strictly closer than Pass 2's DepthSeal -1, -1) so ForwardAdd always passes ZTest LEqual on solid snow!
        Pass
        {
            Name "SnowOverlayForwardAdd"
            Tags { "LightMode" = "ForwardAdd" }
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Offset -2, -3
            Cull [_Cull]

            CGPROGRAM
            #pragma vertex vertAdd
            #pragma fragment fragAdd
            #pragma target 3.5
            #pragma multi_compile_fwdadd_fullshadows
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "AutoLight.cginc"
            #include "Includes/VRCSnow_SurfaceAccumulation.cginc"

            struct v2f_add
            {
                float4 pos      : SV_POSITION;
                float2 uv       : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float3 worldN   : TEXCOORD2;
                float3 worldT   : TEXCOORD3;
                float3 worldB   : TEXCOORD4;
                UNITY_LIGHTING_COORDS(5, 6)
                UNITY_FOG_COORDS(7)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f_add vertAdd(appdata_ov v)
            {
                v2f_add o;
                UNITY_INITIALIZE_OUTPUT(v2f_add, o);
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 wN = UnityObjectToWorldNormal(v.normal);
                float3 wT, wB;
                VRCSnow_BuildOrthoTBN(wN, v.tangent, wT, wB);

                float accumV = (_UdonVRCSnow_Params.w > 0.5) ? saturate(_UdonVRCSnow_Params.y) : _FallbackSnow;
                float covV   = (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 0.5) ? clamp(_UdonVRCSnow_Cover.x, 0.0, 4.0) : 1.0;
                float thickV = (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 0.5) ? clamp(_UdonVRCSnow_Cover.y, 0.0, 4.0) : 0.75;
                float3 dispWp = VRCSnow_ApplyOverlayPillowLoft(wp, v.uv, wN, accumV, covV, thickV * _SnowThickness);

                o.pos = UnityWorldToClipPos(dispWp);
                o.uv = v.uv;
                o.worldPos = wp;
                o.worldN = wN;
                o.worldT = wT;
                o.worldB = wB;
                UNITY_TRANSFER_LIGHTING(o, v.uv1);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 fragAdd(v2f_add i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Precompute derivatives & light attenuation BEFORE ANY divergent early returns (clean DX11/DX12/VR quad gradients!)
                float3 dwpX = ddx(i.worldPos);
                float3 dwpY = ddy(i.worldPos);
                float2 duvX = ddx(i.uv);
                float2 duvY = ddy(i.uv);
                UNITY_LIGHT_ATTENUATION(atten, i, i.worldPos);

                float accum = VRCSnow_GetAccumulation(_FallbackSnow);
                float globalCov = VRCSnow_GetGlobalCoverage(1.0);
                float globalThick = VRCSnow_GetGlobalThickness(0.75);
                float effCoverage = _SnowCoverage * globalCov;
                if (accum <= 0.002 || effCoverage <= 0.002 || _OverlayOpacity <= 0.002)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float nLen2 = dot(i.worldN, i.worldN);
                float3 geomN = (nLen2 > 1e-6) ? (i.worldN * rsqrt(nLen2)) : float3(0.0, 1.0, 0.0);
                float3 rawT = i.worldT - geomN * dot(i.worldT, geomN);
                float tLen2 = dot(rawT, rawT);
                float3 T = (tLen2 > 1e-6)
                    ? (rawT * rsqrt(tLen2))
                    : normalize(cross((abs(geomN.y) < 0.99) ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), geomN));
                float3 rawB = i.worldB - geomN * dot(i.worldB, geomN) - T * dot(i.worldB, T);
                float bLen2 = dot(rawB, rawB);
                float3 B = (bLen2 > 1e-6) ? (rawB * rsqrt(bLen2)) : cross(geomN, T);

                bool isLocalMode = (_UseLocalUV > 0.5);
                bool useTri = (_UseTriplanar > 0.5) && !isLocalMode;
                float3 absN = abs(geomN);
                float3 triW = absN * absN;
                triW *= triW;
                triW /= max(dot(triW, float3(1.0, 1.0, 1.0)), 1e-4);

                half4 macroDriftSample = VRCSnow_SampleMaskTriplanar(i.worldPos + float3(11.3, 4.7, 7.1), triW, _SnowScale * 0.46, useTri, isLocalMode, i.uv, dwpX, dwpY, duvX, duvY);
                half4 maskSample       = VRCSnow_SampleMaskTriplanar(i.worldPos, triW, _SnowScale, useTri, isLocalMode, i.uv, dwpX, dwpY, duvX, duvY);
                half4 fineBreakSample  = VRCSnow_SampleMaskTriplanar(i.worldPos + float3(3.7, 1.9, 5.3), triW, _SnowScale * 3.1, useTri, isLocalMode, i.uv, dwpX, dwpY, duvX, duvY);

                float roofExp = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleBuildingRoofNormal(i.worldPos, geomN) : 1.0;
                float boxExp  = VRCSnow_SampleCustomMaskBoxes(i.worldPos, (float)maskSample.r);
                float exposure = min(roofExp, boxExp);
                if (exposure <= 0.002) return half4(0.0, 0.0, 0.0, 0.0);

                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                float windMag = length(windVel.xz);
                float2 windDir = (windMag > 0.05) ? (windVel.xz / windMag) : float2(0.0, 0.0);
                float windPush = saturate(windMag / 7.5) * VRCSnow_GetWindBuildup(0.55) * _WindBuildupMul;
                float3 accumAxis = normalize(float3(-windDir.x * windPush * 0.30, 1.0, -windDir.y * windPush * 0.30));

                bool isArchProp = (_SnowCoverage < 1.65);
                float gravityKeep = isArchProp ? smoothstep(0.06, 0.28, geomN.y) : 1.0;
                float slopeMask = saturate((dot(geomN, accumAxis) - _SlopeCutoff) / max(0.04, _SlopeFalloff)) * gravityKeep;
                float thickNorm = saturate(_SnowThickness * globalThick * 0.85);
                float fullCoverBlanket = smoothstep(1.06, 1.60, globalCov);
                float effBreakup = saturate(_BreakupIntensity * (0.60 + 0.95 * VRCSnow_GetBreakupBias(0.45))) * (1.0 - fullCoverBlanket);

                float macroDrift = (float)macroDriftSample.r * 0.65 + (float)macroDriftSample.g * 0.35;
                float medDrift   = (float)maskSample.r * 0.58 + (float)maskSample.g * 0.42;
                float fineDrift  = (float)fineBreakSample.g * 0.60 + (float)fineBreakSample.r * 0.40;
                float noiseField = smoothstep(0.24, 0.76, macroDrift * 0.46 + medDrift * 0.34 + fineDrift * 0.20);
                float scourFactor = isArchProp ? (0.95 + 0.30 * (1.0 - geomN.y)) : 0.44;
                float edgeErosion = (1.0 - smoothstep(0.0, 0.44, slopeMask)) * (1.0 - fineDrift) * 0.18 * (1.0 - fullCoverBlanket);

                float snowDriver = accum * effCoverage * exposure * slopeMask;
                float accumExpGate = saturate(accum * 2.2) * exposure;
                float heightSignal = snowDriver
                                   + (_CreviceFill * 0.16 * (0.65 + 0.45 * thickNorm) + fullCoverBlanket * 0.92 + _HeightOffset) * slopeMask * accumExpGate
                                   - (1.0 - noiseField) * (effBreakup * scourFactor)
                                   - edgeErosion;

                float cutThresh = isArchProp ? lerp(0.26, 0.04, fullCoverBlanket) : 0.14;
                float sharpness = max(1.0, _TransitionSharpness * (isArchProp ? lerp(0.75, 1.05, thickNorm) : 0.90));
                float outerFrost = saturate((heightSignal - (cutThresh - 0.06)) * (sharpness * 0.85));
                float innerCore  = saturate((heightSignal - (cutThresh + 0.02)) * (sharpness * 1.55));
                float rawThick   = smoothstep(0.0, 1.0, lerp(outerFrost, innerCore, 0.65));
                float snowMask   = rawThick * smoothstep(0.0, 0.04, snowDriver + fullCoverBlanket * slopeMask * accum * exposure);
                if (snowMask <= 0.002) return half4(0.0, 0.0, 0.0, 0.0);

                // Full snow-pillow normal relief + footprints + micro-grain + specular so night point/spot lights sculpt real bumpy snow!
                float3 toCam = _WorldSpaceCameraPos.xyz - i.worldPos;
                float viewDist = max(length(toCam), 1e-4);
                float3 V = toCam / viewDist;
                float microFade = 1.0 - smoothstep(5.5, 18.0, viewDist);
                float snowEdgeLip = smoothstep(0.04, 0.46, snowMask) * (1.0 - smoothstep(0.46, 0.94, snowMask));
                float effMacroNormal = _SnowNormalScale * lerp(0.62, 1.38, thickNorm) * (1.0 + snowEdgeLip * lerp(0.65, 1.55, thickNorm));

                float pillowH;
                half3 pillowTS;
                VRCSnow_EvalPillowBillow(i.worldPos, i.uv, T, B, isLocalMode, _SnowScale, viewDist, effMacroNormal, pillowH, pillowTS);
                half3 snowNormTS = VRCSnow_SampleSnowNormalsTriplanar(
                    i.worldPos, triW, _SnowScale * 2.1, _SnowScale * 14.5,
                    effMacroNormal, _PowderNormalScale * microFade, useTri, isLocalMode, i.uv,
                    dwpX, dwpY, duvX, duvY);
                snowNormTS = normalize(half3(snowNormTS.xy + pillowTS.xy, max(0.18h, snowNormTS.z * pillowTS.z)));

                float3 rawL = (_WorldSpaceLightPos0.w > 0.5) ? (_WorldSpaceLightPos0.xyz - i.worldPos) : _WorldSpaceLightPos0.xyz;
                float lLen2 = dot(rawL, rawL);
                float3 L = (lLen2 > 1e-6) ? (rawL * rsqrt(lLen2)) : float3(0.0, 1.0, 0.0);

                float fpPit = 0.0;
                float fpRim = 0.0;
                float fpSelfShadow = 1.0;
                float slopeFpFade = smoothstep(0.42, 0.78, geomN.y);
                if (!isLocalMode && slopeFpFade > 0.005 && _FootprintStrength > 0.01 && snowMask > 0.02)
                {
                    float2 fpSlopeXZ;
                    VRCSnow_SampleFootprintTrail(i.worldPos, fpSlopeXZ, fpPit, fpRim);
                    float deepDepth = VRCSnow_GetDeepSnowDepth(0.0);
                    float fpGain = saturate(_FootprintStrength * (0.48 + 0.68 * thickNorm + deepDepth * 0.35)) * slopeFpFade;
                    fpPit = saturate(fpPit * fpGain);
                    fpRim = saturate(fpRim * fpGain);
                    if (fpPit > 0.005 || fpRim > 0.005)
                    {
                        float slopeAmp = 1.05 + deepDepth * 0.85;
                        float3 worldSlope = float3(fpSlopeXZ.x * fpGain, 0.0, fpSlopeXZ.y * fpGain);
                        snowNormTS.x += (half)(dot(worldSlope, T) * snowMask * slopeAmp);
                        snowNormTS.y += (half)(dot(worldSlope, B) * snowMask * slopeAmp);
                        snowNormTS = normalize(snowNormTS);
                        fpSelfShadow = VRCSnow_EvalFootprintSelfShadow(i.worldPos, L, fpPit, fpRim);
                        float thinScuff = saturate(1.0 - accum * 1.25) * 0.35;
                        snowMask *= (1.0 - fpPit * thinScuff);
                    }
                }

                float solidSnowAlpha = smoothstep(0.03, 0.52, snowMask);
                float snowAlpha = saturate(lerp(snowMask, solidSnowAlpha, 0.78) * _OverlayOpacity);
                if (snowAlpha <= 0.004) return half4(0.0, 0.0, 0.0, 0.0);

                float3 finalWorldN = normalize(T * snowNormTS.x + B * snowNormTS.y + geomN * snowNormTS.z);
                float ndl = saturate(dot(finalWorldN, L));
                float wrapNdl = saturate((dot(finalWorldN, L) + 0.36) / 1.36);

                float moundHeight = smoothstep(0.12, 0.88, pillowH * 0.56 + macroDrift * 0.24 + medDrift * 0.12 + (float)maskSample.b * 0.08);
                half3 erosionVar = lerp((half3)0.94, (half3)1.04, (half)((float)maskSample.g * 0.52 + (float)fineBreakSample.r * 0.48));
                half3 addAlbedo = lerp(_SnowShadowTint.rgb, _SnowColor.rgb, (half)saturate(0.50 + 0.50 * moundHeight)) * erosionVar;
                half3 compressedPitCol = _SnowShadowTint.rgb * (half)(0.56 + 0.16 * fpSelfShadow);
                addAlbedo = lerp(addAlbedo, compressedPitCol, (half)saturate(fpPit * 0.72 + (1.0 - fpSelfShadow) * 0.55));
                addAlbedo *= (1.0h + (half)(fpRim * 0.065));

                float targetSmooth = lerp(_SnowSmoothness, 0.28, fpPit * 0.60);
                float3 rawH = L + V;
                float hLen2 = dot(rawH, rawH);
                float3 H = (hLen2 > 1e-6) ? (rawH * rsqrt(hLen2)) : finalWorldN;
                float specPow = lerp(12.0, 96.0, targetSmooth);
                half3 addSpec = _LightColor0.rgb * (half)(pow(saturate(dot(finalWorldN, H)), specPow) * ndl * (0.08 + 0.30 * targetSmooth));

                half3 addCol = (addAlbedo * _LightColor0.rgb * (half)wrapNdl + addSpec) * (half)atten;

                half4 res = half4(addCol, (half)snowAlpha);
                UNITY_APPLY_FOG_COLOR(i.fogCoord, res, fixed4(0.0, 0.0, 0.0, 0.0));
                return res;
            }
            ENDCG
        }
    }

    CustomEditor "VRCSnow.Editor.VRCSnowOverlayShaderGUI"
}
