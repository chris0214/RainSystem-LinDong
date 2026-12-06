Shader "VRCSnow/Overlay/SnowAccumOverlay"
{
    Properties
    {
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 2
        [Toggle] _UseLocalUV ("Moving Object Mode (Lock Snow to Mesh UV)", Float) = 0.0
        [Toggle] _UseRoofOcclusion ("Auto Clear Under Roofs, Air-Walls & Mask Zones", Float) = 1.0
        [Toggle] _UseTriplanar ("Triplanar Projection (Zero Stretching on Slopes & Walls)", Float) = 1.0

        [NoScaleOffset] _SnowMaskTex ("Packed Snow Masks (R:Drift G:Erosion B:Crevice A:Sparkle)", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _SnowNormalTex ("Powder Snow Normal Map", 2D) = "bump" {}
        [NoScaleOffset] [Normal] _SnowPowderNormalTex ("Fine Sugar-Powder Micro-Normal", 2D) = "bump" {}
        [NoScaleOffset] _SnowGlintDictTex ("Chermain 2020 Glint BRDF Dictionary", 2D) = "gray" {}

        _OverlayOpacity ("Overlay Master Opacity", Range(0.0, 1.5)) = 1.0
        _SnowScale ("World Snow Pattern Scale", Range(0.02, 0.6)) = 0.14
        _SnowCoverage ("Snow Coverage Multiplier", Range(0.0, 2.0)) = 1.05
        _SnowThickness ("Snow Blanket Thickness", Range(0.0, 2.0)) = 1.0
        _SlopeCutoff ("Slope Cutoff (Normal Alignment)", Range(-0.2, 0.95)) = 0.28
        _SlopeFalloff ("Slope Blend Softness", Range(0.04, 0.8)) = 0.32
        _WindBuildupMul ("Windward Side Snow Buildup", Range(0.0, 1.5)) = 0.85
        _TransitionSharpness ("Snow Edge Transition Sharpness", Range(1.0, 14.0)) = 5.4
        _BreakupIntensity ("Noise Breakup Intensity", Range(0.0, 1.2)) = 0.56
        _CreviceFill ("Crevice / Edge Bias", Range(0.0, 1.0)) = 0.55
        _HeightOffset ("Snow Height Bias (Z Offset)", Range(-0.5, 0.5)) = 0.0

        _SnowColor ("Fresh Snow Albedo", Color) = (0.85, 0.88, 0.92, 1.0)
        _SnowShadowTint ("Snow Shadow & Subsurface Ice Tint", Color) = (0.56, 0.64, 0.75, 1.0)
        _SnowSmoothness ("Snow Surface Smoothness", Range(0.04, 0.75)) = 0.14
        _SnowNormalScale ("Snow Powder Normal Relief", Range(0.0, 2.0)) = 0.92
        _PowderNormalScale ("Close-Up Sugar-Powder Micro-Grain", Range(0.0, 1.5)) = 0.68
        _SubsurfaceStrength ("Snow Subsurface Depth", Range(0.0, 2.0)) = 0.30
        _SnowVelvet ("Porous Snow Velvet Retroreflection", Range(0.0, 1.2)) = 0.52
        _ContactEdgeDarken ("Snow Edge Contact Shadow", Range(0.0, 1.0)) = 0.38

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
            "Queue" = "Transparent-50"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
        }

        CGINCLUDE
        #include "UnityCG.cginc"
        #include "Lighting.cginc"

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
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct v2f_ov
        {
            float4 pos      : SV_POSITION;
            float2 uv       : TEXCOORD0;
            float3 worldPos : TEXCOORD1;
            float3 worldN   : TEXCOORD2;
            float3 worldT   : TEXCOORD3;
            float3 worldB   : TEXCOORD4;
            UNITY_FOG_COORDS(5)
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        v2f_ov vertCommon(appdata_ov v)
        {
            v2f_ov o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_TRANSFER_INSTANCE_ID(v, o);
            UNITY_INITIALIZE_OUTPUT(v2f_ov, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

            float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
            float3 wN = UnityObjectToWorldNormal(v.normal);
            // Guard meshes without vertex tangents (SketchUp / Blender / VRChat props -> prevents NaN!)
            float3 rawT = UnityObjectToWorldDir(v.tangent.xyz);
            float tLen2 = dot(rawT, rawT);
            float3 wT = (tLen2 > 1e-6)
                ? (rawT * rsqrt(tLen2))
                : normalize(cross((abs(wN.y) < 0.99) ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), wN));
            float tSign = (v.tangent.w < 0.0) ? -1.0 : 1.0;
            float3 wB = cross(wN, wT) * (tSign * unity_WorldTransformParams.w);

            o.pos = UnityWorldToClipPos(wp);
            o.uv = v.uv;
            o.worldPos = wp;
            o.worldN = wN;
            o.worldT = wT;
            o.worldB = wB;
            UNITY_TRANSFER_FOG(o, o.pos);
            return o;
        }
        ENDCG

        // Pass 1: Non-destructive ForwardBase Powder Snow Overlay (preserves lilToon / Poiyomi / custom shaders!)
        Pass
        {
            Name "SnowOverlayForwardBase"
            Tags { "LightMode" = "ForwardBase" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull [_Cull]

            CGPROGRAM
            #pragma vertex vertCommon
            #pragma fragment fragBase
            #pragma target 3.5
            #pragma multi_compile _ VERTEXLIGHT_ON
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #ifndef UNITY_PASS_FORWARDBASE
                #define UNITY_PASS_FORWARDBASE
            #endif
            #include "Includes/VRCSnow_SurfaceAccumulation.cginc"

            inline float3 VRCSnow_OverlayBoxProject(float3 reflDir, float3 worldPos)
            {
                #if UNITY_SPECCUBE_BOX_PROJECTION
                if (unity_SpecCube0_ProbePosition.w > 0.0)
                {
                    float3 nrdir = normalize(reflDir);
                    float3 safeDir = nrdir + ((nrdir >= 0.0) ? 1e-5 : -1e-5);
                    float3 rbmax = (unity_SpecCube0_BoxMax.xyz - worldPos) / safeDir;
                    float3 rbmin = (unity_SpecCube0_BoxMin.xyz - worldPos) / safeDir;
                    float3 rbminmax = (nrdir > 0.0) ? rbmax : rbmin;
                    float fa = min(min(rbminmax.x, rbminmax.y), rbminmax.z);
                    return (worldPos + nrdir * fa) - unity_SpecCube0_ProbePosition.xyz;
                }
                #endif
                return reflDir;
            }

            half4 fragBase(v2f_ov i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float accum = VRCSnow_GetAccumulation(_FallbackSnow);
                float globalCov = VRCSnow_GetGlobalCoverage(1.0);
                float globalThick = VRCSnow_GetGlobalThickness(0.75);
                float effCoverage = _SnowCoverage * globalCov;
                if (accum <= 0.002 || effCoverage <= 0.002 || _OverlayOpacity <= 0.002)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float3 geomN = normalize(i.worldN);
                float tLen2 = dot(i.worldT, i.worldT);
                float bLen2 = dot(i.worldB, i.worldB);
                float3 T = (tLen2 > 1e-6) ? (i.worldT * rsqrt(tLen2)) : float3(1.0, 0.0, 0.0);
                float3 B = (bLen2 > 1e-6) ? (i.worldB * rsqrt(bLen2)) : float3(0.0, 0.0, 1.0);

                bool isLocalMode = (_UseLocalUV > 0.5);
                bool useTri = (_UseTriplanar > 0.5) && !isLocalMode;
                float3 triW = pow(abs(geomN), 4.0);
                triW /= max(dot(triW, float3(1.0, 1.0, 1.0)), 1e-4);

                half4 macroDriftSample = VRCSnow_SampleMaskTriplanar(i.worldPos + float3(11.3, 4.7, 7.1), triW, _SnowScale * 0.46, useTri, isLocalMode, i.uv);
                half4 maskSample       = VRCSnow_SampleMaskTriplanar(i.worldPos, triW, _SnowScale, useTri, isLocalMode, i.uv);
                half4 fineBreakSample  = VRCSnow_SampleMaskTriplanar(i.worldPos + float3(3.7, 1.9, 5.3), triW, _SnowScale * 3.1, useTri, isLocalMode, i.uv);

                // Roof + NoSnowBlocker + 3D MaskZone automatic snow clearance!
                float roofExp = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleBuildingRoofNormal(i.worldPos, geomN) : 1.0;
                float boxExp  = VRCSnow_SampleCustomMaskBoxes(i.worldPos, (float)maskSample.r);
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
                float gravityKeep = isArchProp ? smoothstep(0.08, 0.34, geomN.y) : 1.0;
                float slopeMask = saturate((dirAlign - _SlopeCutoff) / max(0.04, _SlopeFalloff)) * gravityKeep;

                float thickNorm = saturate(_SnowThickness * globalThick * 0.85);
                float fullCoverBlanket = smoothstep(1.06, 1.60, globalCov);
                float globalBreakup = VRCSnow_GetBreakupBias(0.45);
                float effBreakup = saturate(_BreakupIntensity * (0.60 + 0.95 * globalBreakup)) * (1.0 - fullCoverBlanket);

                float macroDrift = (float)macroDriftSample.r * 0.65 + (float)macroDriftSample.g * 0.35;
                float medDrift   = (float)maskSample.r * 0.58 + (float)maskSample.g * 0.42;
                float fineDrift  = (float)fineBreakSample.g * 0.60 + (float)fineBreakSample.r * 0.40;
                float rawNoise   = macroDrift * 0.46 + medDrift * 0.34 + fineDrift * 0.20;
                float noiseField = smoothstep(0.28, 0.72, rawNoise);

                float scourFactor = isArchProp ? (1.05 + 0.38 * (1.0 - geomN.y)) : 0.46;
                float edgeStability = smoothstep(0.0, 0.52, slopeMask);
                float edgeErosion = (1.0 - edgeStability) * (1.0 - fineDrift) * 0.38 * (1.0 - fullCoverBlanket);

                float snowDriver = accum * effCoverage * exposure * slopeMask;
                float heightSignal = snowDriver
                                   + (_CreviceFill * 0.16 * (0.65 + 0.45 * thickNorm) + fullCoverBlanket * 0.92 + _HeightOffset) * slopeMask
                                   - (1.0 - noiseField) * (effBreakup * scourFactor)
                                   - edgeErosion;

                float cutThresh = isArchProp ? lerp(0.30, 0.04, fullCoverBlanket) : 0.14;
                float sharpness = max(1.0, _TransitionSharpness * (isArchProp ? lerp(0.84, 1.25, thickNorm) : 1.0));
                float rawThick = saturate((heightSignal - cutThresh) * sharpness);
                float snowMask = rawThick * smoothstep(0.0, 0.04, snowDriver + fullCoverBlanket * slopeMask * accum * exposure);

                // Subtle cool contact-AO shadow band right along snow edge so overlaid snow sits firmly on underlying surface
                float edgeAO = smoothstep(0.02, 0.24, heightSignal) * (1.0 - smoothstep(0.06, 0.42, snowMask)) * exposure * accum * _ContactEdgeDarken;
                if (snowMask <= 0.002 && edgeAO <= 0.004)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float snowThickness = saturate(smoothstep(0.06, 0.90, snowMask) * lerp(0.32, 1.0, thickNorm) * (0.48 + 0.52 * macroDrift) + fullCoverBlanket * slopeMask * thickNorm * 0.42);

                float3 toCam = _WorldSpaceCameraPos.xyz - i.worldPos;
                float viewDist = max(length(toCam), 1e-4);
                float3 V = toCam / viewDist;
                float microFade = 1.0 - smoothstep(5.5, 18.0, viewDist);
                float snowEdgeLip = smoothstep(0.04, 0.46, snowMask) * (1.0 - smoothstep(0.46, 0.94, snowMask));
                float effMacroNormal = _SnowNormalScale * lerp(0.62, 1.38, thickNorm) * (1.0 + snowEdgeLip * lerp(0.65, 1.55, thickNorm));

                half3 snowNormTS = VRCSnow_SampleSnowNormalsTriplanar(
                    i.worldPos, triW, _SnowScale * 2.1, _SnowScale * 14.5,
                    effMacroNormal, _PowderNormalScale * microFade, useTri, isLocalMode, i.uv);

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
                        fpSelfShadow = VRCSnow_EvalFootprintSelfShadow(i.worldPos, Ldir, fpPit, fpRim);
                        float thinScuff = saturate(1.0 - accum * 1.25) * 0.35;
                        snowMask *= (1.0 - fpPit * thinScuff);
                    }
                }

                float3 finalWorldN = normalize(T * snowNormTS.x + B * snowNormTS.y + geomN * snowNormTS.z);

                // Luminous multi-scattered snow albedo
                float shadowWrap = saturate(dot(finalWorldN, Ldir) * 0.42 + 0.58);
                float pillowAO = lerp(0.74, 1.0, (float)maskSample.b * 0.62 + (float)macroDriftSample.b * 0.38);
                half3 snowTint = lerp(_SnowShadowTint.rgb, _SnowColor.rgb, (half)(0.54 + 0.46 * shadowWrap * pillowAO));
                half thicknessLift = (half)lerp(0.92, 1.05, snowThickness);
                float nv = saturate(dot(finalWorldN, V));
                float velvetFactor = pow(1.0 - nv, 2.1) * saturate(_SnowVelvet) * (0.55 + 0.45 * shadowWrap);
                half3 velvetLift = lerp(half3(1.0, 1.0, 1.0), half3(1.14, 1.16, 1.19), (half)velvetFactor);
                half3 erosionVar = lerp((half3)0.95, (half3)1.04, (half)((float)maskSample.g * 0.55 + (float)fineBreakSample.r * 0.45));
                half3 snowAlbedo = snowTint * erosionVar * velvetLift * thicknessLift;

                half3 compressedPitCol = _SnowShadowTint.rgb * (half)(0.56 + 0.16 * fpSelfShadow);
                snowAlbedo = lerp(snowAlbedo, compressedPitCol, (half)saturate(fpPit * 0.72 + (1.0 - fpSelfShadow) * 0.55));
                snowAlbedo *= (1.0h + (half)(fpRim * 0.065));

                // Direct sun + SH ambient + Reflection Probe sheen + 4-point lights (VERTEXLIGHT_ON guarded!)
                float ndl = saturate(dot(finalWorldN, Ldir));
                float wrapNdl = saturate((dot(finalWorldN, Ldir) + 0.32) / 1.32);
                half3 directDiff = (dirLen > 1e-4) ? (_LightColor0.rgb * (half)wrapNdl) : half3(0.0, 0.0, 0.0);
                half3 shAmbient = max(half3(0.08, 0.10, 0.13), ShadeSH9(half4(finalWorldN, 1.0)));

                float targetSmooth = lerp(_SnowSmoothness, 0.28, fpPit * 0.60);
                float rough = clamp(1.0 - targetSmooth, 0.18, 0.95);
                float3 R = reflect(-V, finalWorldN);
                float3 boxR = VRCSnow_OverlayBoxProject(R, i.worldPos);
                half4 envSamp = UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, boxR, rough * (1.7 - 0.7 * rough) * 6.0);
                half3 envCol = DecodeHDR(envSamp, unity_SpecCube0_HDR);
                float fresnel = 0.025 + 0.22 * pow(1.0 - nv, 4.0) * targetSmooth;

                half3 directSpec = half3(0.0, 0.0, 0.0);
                if (dirLen > 1e-4 && ndl > 0.005)
                {
                    float3 H = normalize(Ldir + V);
                    float specPow = lerp(12.0, 96.0, targetSmooth);
                    directSpec = _LightColor0.rgb * (half)(pow(saturate(dot(finalWorldN, H)), specPow) * ndl * (0.08 + 0.32 * targetSmooth));
                }

                half3 pointLightCol = half3(0.0, 0.0, 0.0);
                #if defined(VERTEXLIGHT_ON)
                {
                    float4 toLX = unity_4LightPosX0 - i.worldPos.x;
                    float4 toLY = unity_4LightPosY0 - i.worldPos.y;
                    float4 toLZ = unity_4LightPosZ0 - i.worldPos.z;
                    float4 distSq = max(0.05, toLX * toLX + toLY * toLY + toLZ * toLZ);
                    float4 atten = 1.0 / (1.0 + distSq * unity_4LightAtten0);
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        float3 Lk = normalize(float3(toLX[k], toLY[k], toLZ[k]));
                        float pNdl = saturate((dot(finalWorldN, Lk) + 0.25) / 1.25);
                        pointLightCol += unity_LightColor[k].rgb * (half)(atten[k] * pNdl);
                    }
                }
                #endif

                // Subsurface ice-blue glow + Chermain (2020) needle-pinpoint crystal sparkle
                float sssBoost = VRCSnow_GetSubsurfaceBoost(1.0);
                float backScatter = pow(saturate(dot(-V, Ldir) * 0.5 + 0.5), 2.6);
                float grazing = pow(1.0 - nv, 2.8);
                half3 sceneLightRef = saturate(_LightColor0.rgb * 0.58 + shAmbient * 0.48);
                half3 sssGlow = lerp(_SnowShadowTint.rgb, _SnowColor.rgb, 0.35h) * sceneLightRef
                              * (half)((0.28 + backScatter * 0.42 + grazing * 0.38) * _SubsurfaceStrength * sssBoost * lerp(0.65, 1.28, thickNorm) * 0.14 * snowMask * (1.0 - fpPit * 0.65));
                sssGlow = min(sssGlow, half3(0.095, 0.102, 0.115));

                half3 sparkle = VRCSnow_EvalChermainGlintBRDF(
                    i.worldPos, T, B, finalWorldN, V,
                    (float)maskSample.a, _GlimmerDensity, _GlimmerThreshold, _GlimmerIntensity);

                half3 snowLit = snowAlbedo * (directDiff + shAmbient + pointLightCol)
                              + directSpec
                              + envCol * (half)fresnel
                              + sssGlow
                              + sparkle * (half)(snowMask * (1.0 - fpPit * 0.45));

                // Blend subtle dark contact edge into solid powder snow
                float snowAlpha = saturate(snowMask * _OverlayOpacity);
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

        // Pass 2: Lightweight ForwardAdd for real-time Pixel Point/Spot Lights (campfires, streetlamps)
        Pass
        {
            Name "SnowOverlayForwardAdd"
            Tags { "LightMode" = "ForwardAdd" }
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull [_Cull]

            CGPROGRAM
            #pragma vertex vertAdd
            #pragma fragment fragAdd
            #pragma target 3.5
            #pragma multi_compile_fwdadd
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
                UNITY_LIGHTING_COORDS(3, 4)
                UNITY_FOG_COORDS(5)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f_add vertAdd(appdata_ov v)
            {
                v2f_add o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_OUTPUT(v2f_add, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = UnityWorldToClipPos(wp);
                o.uv = v.uv;
                o.worldPos = wp;
                o.worldN = UnityObjectToWorldNormal(v.normal);
                UNITY_TRANSFER_LIGHTING(o, v.uv);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 fragAdd(v2f_add i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float accum = VRCSnow_GetAccumulation(_FallbackSnow);
                float globalCov = VRCSnow_GetGlobalCoverage(1.0);
                float globalThick = VRCSnow_GetGlobalThickness(0.75);
                float effCoverage = _SnowCoverage * globalCov;
                if (accum <= 0.002 || effCoverage <= 0.002 || _OverlayOpacity <= 0.002)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float3 geomN = normalize(i.worldN);
                bool isLocalMode = (_UseLocalUV > 0.5);
                bool useTri = (_UseTriplanar > 0.5) && !isLocalMode;
                float3 triW = pow(abs(geomN), 4.0);
                triW /= max(dot(triW, float3(1.0, 1.0, 1.0)), 1e-4);

                half4 macroDriftSample = VRCSnow_SampleMaskTriplanar(i.worldPos + float3(11.3, 4.7, 7.1), triW, _SnowScale * 0.46, useTri, isLocalMode, i.uv);
                half4 maskSample       = VRCSnow_SampleMaskTriplanar(i.worldPos, triW, _SnowScale, useTri, isLocalMode, i.uv);
                half4 fineBreakSample  = VRCSnow_SampleMaskTriplanar(i.worldPos + float3(3.7, 1.9, 5.3), triW, _SnowScale * 3.1, useTri, isLocalMode, i.uv);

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
                float gravityKeep = isArchProp ? smoothstep(0.08, 0.34, geomN.y) : 1.0;
                float slopeMask = saturate((dot(geomN, accumAxis) - _SlopeCutoff) / max(0.04, _SlopeFalloff)) * gravityKeep;
                float thickNorm = saturate(_SnowThickness * globalThick * 0.85);
                float fullCoverBlanket = smoothstep(1.06, 1.60, globalCov);
                float effBreakup = saturate(_BreakupIntensity * (0.60 + 0.95 * VRCSnow_GetBreakupBias(0.45))) * (1.0 - fullCoverBlanket);

                float macroDrift = (float)macroDriftSample.r * 0.65 + (float)macroDriftSample.g * 0.35;
                float medDrift   = (float)maskSample.r * 0.58 + (float)maskSample.g * 0.42;
                float fineDrift  = (float)fineBreakSample.g * 0.60 + (float)fineBreakSample.r * 0.40;
                float noiseField = smoothstep(0.28, 0.72, macroDrift * 0.46 + medDrift * 0.34 + fineDrift * 0.20);
                float scourFactor = isArchProp ? (1.05 + 0.38 * (1.0 - geomN.y)) : 0.46;
                float edgeErosion = (1.0 - smoothstep(0.0, 0.52, slopeMask)) * (1.0 - fineDrift) * 0.38 * (1.0 - fullCoverBlanket);

                float snowDriver = accum * effCoverage * exposure * slopeMask;
                float heightSignal = snowDriver
                                   + (_CreviceFill * 0.16 * (0.65 + 0.45 * thickNorm) + fullCoverBlanket * 0.92 + _HeightOffset) * slopeMask
                                   - (1.0 - noiseField) * (effBreakup * scourFactor)
                                   - edgeErosion;

                float cutThresh = isArchProp ? lerp(0.30, 0.04, fullCoverBlanket) : 0.14;
                float sharpness = max(1.0, _TransitionSharpness * (isArchProp ? lerp(0.84, 1.25, thickNorm) : 1.0));
                float snowMask = saturate((heightSignal - cutThresh) * sharpness) * smoothstep(0.0, 0.04, snowDriver + fullCoverBlanket * slopeMask * accum * exposure);
                float snowAlpha = saturate(snowMask * _OverlayOpacity);
                if (snowAlpha <= 0.004) return half4(0.0, 0.0, 0.0, 0.0);

                float3 L = (_WorldSpaceLightPos0.w > 0.5)
                    ? normalize(_WorldSpaceLightPos0.xyz - i.worldPos)
                    : normalize(_WorldSpaceLightPos0.xyz);
                UNITY_LIGHT_ATTENUATION(atten, i, i.worldPos);
                float ndl = saturate((dot(geomN, L) + 0.25) / 1.25);
                half3 addCol = _SnowColor.rgb * _LightColor0.rgb * (half)(atten * ndl);

                half4 res = half4(addCol, (half)snowAlpha);
                UNITY_APPLY_FOG_COLOR(i.fogCoord, res, fixed4(0.0, 0.0, 0.0, 0.0));
                return res;
            }
            ENDCG
        }
    }

    CustomEditor "VRCSnow.Editor.VRCSnowOverlayShaderGUI"
}
