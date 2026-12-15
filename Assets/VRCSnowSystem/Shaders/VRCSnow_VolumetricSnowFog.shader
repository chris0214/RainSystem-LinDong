Shader "VRCSnow/Atmosphere/VolumetricSnowFog"
{
    Properties
    {
        [NoScaleOffset] _FogVolume3D ("3D Winter Mist & Blizzard Volume", 3D) = "gray" {}
        [NoScaleOffset] _BlueNoiseTex ("64x64 Spectral Blue Noise (Zero-Banding Dither)", 2D) = "gray" {}

        _FogColor ("Winter Mist Base Color", Color) = (0.58, 0.67, 0.78, 1.0)
        _HorizonScatterColor ("Frosty Horizon & Mie Scatter Color", Color) = (0.86, 0.91, 0.98, 1.0)
        _MieStrength ("Forward Mie Scatter Strength", Range(0.0, 2.5)) = 0.85
        _MieAnisotropy ("Mie Forward Phase (g)", Range(0.0, 0.85)) = 0.52
        _PointLightHaloStrength ("3D Streetlamp Snow-Fog Halo Strength", Range(0.0, 4.0)) = 1.75
        _LocalLightTintStrength ("Local Scene / VRCLV Light Coloring", Range(0.0, 2.5)) = 1.05

        _FogDensity ("Master Volumetric Snow-Fog Density", Range(0.0, 0.18)) = 0.045
        _BaseHeight ("Ground Snow-Mist Base Height (m)", Range(-10.0, 10.0)) = 0.0
        _HeightFalloff ("Height Exponential Falloff", Range(0.005, 0.35)) = 0.036
        _StartDistance ("Near Clear Start Distance (m)", Range(0.0, 25.0)) = 2.4
        _NearMarchRange ("High-Density Raymarch Range (m)", Range(16.0, 65.0)) = 40.0
        _MaxDistance ("Max Analytical Horizon Fog Distance (m)", Range(30.0, 250.0)) = 135.0
        _MaxOpacity ("Max Whiteout Fog Opacity", Range(0.0, 1.0)) = 0.92

        _NoiseScale ("3D Snow-Mist World Scale", Range(0.002, 0.08)) = 0.020
        _SquallScale ("3D Blizzard Squall Scale", Range(0.004, 0.12)) = 0.038
        _NoiseContrast ("Volumetric Billow Contrast", Range(0.2, 2.5)) = 1.38
        _DriftSpeed ("Wind Snow-Fog Drift Speed", Range(0.0, 2.0)) = 0.34
        _SnowFallDrift ("Vertical Veil Fall Drift", Range(0.0, 3.0)) = 0.42

        _GroundDriftDensity ("3D Raymarch Ground Spindrift Density", Range(0.0, 0.35)) = 0.11
        _GroundDriftHeight ("Ground Spindrift Layer Height (m)", Range(0.4, 3.5)) = 1.65
        _GroundDriftScale ("Ground Spindrift 3D Scale", Range(0.02, 0.25)) = 0.055
        _GroundDriftSpeed ("Ground Spindrift Wind Speed", Range(0.1, 3.0)) = 0.85
        _GroundDriftNearFade ("Ground Spindrift Near Start (m)", Range(0.5, 6.0)) = 2.00

        [ToggleUI] _UseRoofOcclusion ("Suppress Near Fog Under Roofs & Mask Zones", Float) = 1.0
        _IndoorSuppress ("Indoor Fog Suppression", Range(0.0, 1.0)) = 0.90
        _FallbackSnow ("Editor Preview Snow Intensity", Range(0.0, 1.0)) = 0.78
    }

    CGINCLUDE
    // Optional VRCWater ocean height. Opaque objects still occlude the fog first.
    float4 _UdonVRCWater_WeatherPlane;
    float VRCSnow_LimitFogToOcean(float distanceWS, float cameraY, float rayY)
    {
        float height = cameraY - _UdonVRCWater_WeatherPlane.x;
        if (_UdonVRCWater_WeatherPlane.w > 0.5 && height > 0.0 && rayY < -0.0001)
            return min(distanceWS, height / max(-rayY, 0.0001));
        return distanceWS;
    }
    ENDCG

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+2"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "ForceNoShadowCasting" = "True"
        }

        Pass
        {
            Name "VolumetricSnowFogRaymarch"
            Tags { "LightMode" = "ForwardBase" }
            // Premultiplied transmittance blend: Final = ScatteredLight * 1 + Scene * Transmittance
            Blend One SrcAlpha
            ColorMask RGB
            Cull Front
            ZTest Always
            ZWrite Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile _ VERTEXLIGHT_ON
            #pragma multi_compile_instancing

            #define VRCSNOW_ENABLE_VRCLV
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "Includes/VRCSnow_Common.cginc"

            sampler3D _FogVolume3D;
            sampler2D _BlueNoiseTex;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            float4 _FogColor;
            float4 _HorizonScatterColor;
            float _MieStrength;
            float _MieAnisotropy;
            float _PointLightHaloStrength;
            float _LocalLightTintStrength;

            float _FogDensity;
            float _BaseHeight;
            float _HeightFalloff;
            float _StartDistance;
            float _NearMarchRange;
            float _MaxDistance;
            float _MaxOpacity;

            float _NoiseScale;
            float _SquallScale;
            float _NoiseContrast;
            float _DriftSpeed;
            float _SnowFallDrift;

            float _GroundDriftDensity;
            float _GroundDriftHeight;
            float _GroundDriftScale;
            float _GroundDriftSpeed;
            float _GroundDriftNearFade;

            float _UseRoofOcclusion;
            float _IndoorSuppress;
            float _FallbackSnow;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos       : SV_POSITION;
                float3 worldPos  : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Camera-centered Cull-Front proxy box (r = 12m, strictly inside any camera's farClipPlane!)
                // Preserves giant MeshRenderer world bounds for ForwardAdd light overlap while eliminating far-clip & Edit-Mode escape!
                float3 wp = _WorldSpaceCameraPos.xyz + v.vertex.xyz * 24.0;
                o.pos = UnityWorldToClipPos(wp);
                #if defined(UNITY_REVERSED_Z)
                    o.pos.z = max(o.pos.z, 1e-5);
                #else
                    o.pos.z = min(o.pos.z, o.pos.w * 0.9999);
                #endif
                o.worldPos = wp;
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            // Static screen-space Interleaved Gradient Noise (zero VR temporal flicker)
            inline float VRCSnow_IGN(float2 pixelPos)
            {
                float3 magic = float3(0.06711056, 0.00583715, 52.9829189);
                return frac(magic.z * frac(dot(pixelPos, magic.xy)));
            }

            inline float VRCSnow_HGPhase(float cosTheta, float g)
            {
                float g2 = g * g;
                float denom = max(0.05, 1.0 + g2 - 2.0 * g * cosTheta);
                return (1.0 - g2) / (4.0 * 3.14159265 * pow(denom, 1.5));
            }

            inline float3 VRCSnow_EvalFogPointHalos(float3 sp)
            {
                #if defined(VERTEXLIGHT_ON)
                    float4 dx = unity_4LightPosX0 - sp.x;
                    float4 dy = unity_4LightPosY0 - sp.y;
                    float4 dz = unity_4LightPosZ0 - sp.z;
                    float4 distSq = max(1.2, dx * dx + dy * dy + dz * dz);
                    float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.75 + 0.14));
                    float3 raw = unity_LightColor[0].rgb * atten.x
                               + unity_LightColor[1].rgb * atten.y
                               + unity_LightColor[2].rgb * atten.z
                               + unity_LightColor[3].rgb * atten.w;
                    return raw / (1.0 + raw * 1.45);
                #else
                    return float3(0.0, 0.0, 0.0);
                #endif
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float snowRate  = VRCSnow_GetIntensity(_FallbackSnow);
                float driftRate = VRCSnow_GetDriftIntensity(_FallbackSnow * 0.5);
                float weatherFactor = saturate(snowRate * 0.78 + driftRate * 0.45);
                float qTier = VRCSnow_GetQualityTier();
                if (weatherFactor <= 0.005 || (_FogDensity + _GroundDriftDensity) <= 1e-5 || qTier >= 1.5)
                {
                    return half4(0.0, 0.0, 0.0, 1.0);
                }

                float blizzardSurge = smoothstep(0.65, 1.0, max(snowRate, driftRate));
                float3 rayOrigin = _WorldSpaceCameraPos.xyz;
                float3 rayVec = i.worldPos - rayOrigin;
                float boxDist = length(rayVec);
                float3 rayDir = rayVec / max(boxDist, 1e-4);

                float rawDepth = SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.screenPos));
                float eyeDepth = LinearEyeDepth(rawDepth);
                float3 camForward = -UNITY_MATRIX_V[2].xyz;
                float cosFwd = max(0.08, dot(rayDir, camForward));

                bool isSky = (eyeDepth >= _ProjectionParams.z * 0.985);
                float sceneWorldDist = isSky ? _MaxDistance : (eyeDepth / cosFwd);
                float endDist = VRCSnow_LimitFogToOcean(min(sceneWorldDist, _MaxDistance), rayOrigin.y, rayDir.y);
                float effStartDist = lerp(_StartDistance, _StartDistance * 0.58, blizzardSurge);
                if (driftRate > 0.02 && _GroundDriftDensity > 0.001)
                {
                    effStartDist = min(effStartDist, _GroundDriftNearFade);
                }
                float startDist = min(effStartDist, endDist);
                float marchSpan = endDist - startDist;
                if (marchSpan <= 0.15)
                {
                    return half4(0.0, 0.0, 0.0, 1.0);
                }

                // Perf Optimization: Fast Indoor Early-Out!
                // When standing indoors looking at close indoor walls/furniture (< 6.5m), skip the 28-step Raymarch completely.
                if (_UseRoofOcclusion > 0.5 && marchSpan < 6.5)
                {
                    float startExp = VRCSnow_SampleAirExposure(rayOrigin + rayDir * startDist);
                    float endExp   = VRCSnow_SampleAirExposure(rayOrigin + rayDir * endDist);
                    if (startExp <= 0.02 && endExp <= 0.02)
                    {
                        return half4(0.0, 0.0, 0.0, 1.0);
                    }
                }

                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                float windMag = length(windVel.xz);
                float windBoost = saturate(windMag / 6.0);
                float2 windDir = (windMag > 0.05) ? (windVel.xz / windMag) : float2(0.85, 0.52);
                float2 windPerp = float2(-windDir.y, windDir.x);

                float effDensity = _FogDensity * (1.0 + blizzardSurge * 0.72);
                float effContrast = _NoiseContrast * (1.0 + blizzardSurge * 0.25 + windBoost * 0.18);
                float3 skyTint = VRCSnow_GetSkyTint(float3(0.84, 0.90, 0.98));
                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));

                float cosLight = dot(rayDir, lightDir);
                float miePhase = saturate(VRCSnow_HGPhase(cosLight, _MieAnisotropy) * 4.2);
                float horizonFactor = exp(-abs(rayDir.y) * 4.4);

                // Modulate winter fog smoothly with scene directional & ambient brightness (prevents glowing white night fog!)
                half3 ambLight = max(half3(0.14, 0.17, 0.23), ShadeSH9(half4(0.0, 1.0, 0.0, 1.0)) + _LightColor0.rgb * 0.35);
                half3 lightScale = saturate(ambLight * 1.15);

                float3 baseScatCol = _FogColor.rgb * skyTint * lightScale;
                float3 horzScatCol = _HorizonScatterColor.rgb * skyTint * lightScale;
                float3 viewScatterCol = lerp(baseScatCol, horzScatCol, saturate(horizonFactor * 0.65 + miePhase * _MieStrength * 0.45));
                float3 spindriftCol = lerp(horzScatCol * 0.95, float3(0.92, 0.95, 0.99) * lightScale, 0.55);

                float3 windShiftBase = float3(-windVel.x, _SnowFallDrift * 1.2, -windVel.z) * (_Time.y * _DriftSpeed * _NoiseScale);
                float3 windShiftSq   = float3(-windVel.x * 1.4, _SnowFallDrift * 3.4, -windVel.z * 1.4) * (_Time.y * _DriftSpeed * _SquallScale);
                float2 windSlantXZ   = windVel.xz * lerp(0.055, 0.095, windBoost);
                float  driftScroll   = _Time.y * max(0.8, windMag * 0.55) * _GroundDriftSpeed * _GroundDriftScale;

                // Concentrate ALL 28 Raymarch steps into near/mid range (1.5..40m -> 4x denser sampling!),
                // then integrate distant horizon fog (40..135m) analytically with ZERO noise & ZERO aliasing!
                float nearEnd = min(endDist, max(startDist + 0.5, _NearMarchRange));
                float nearSpan = max(0.0, nearEnd - startDist);

                const int MAX_STEPS = 28;
                #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_SINGLE_PASS_STEREO)
                    int activeSteps = (qTier >= 0.5) ? 14 : 20;
                #else
                    int activeSteps = (qTier >= 0.5) ? 16 : MAX_STEPS;
                #endif
                float invSteps = 1.0 / (float)activeSteps;

                // True 64x64 Void-and-Cluster Spectral Blue Noise dither (breaks banding cleanly without stipple dots!)
                float bn = tex2Dlod(_BlueNoiseTex, float4(i.pos.xy * (1.0 / 64.0), 0.0, 0.0)).r;
                float jitter = lerp(0.28, 0.72, bn);
                float refGroundY = (_UdonVRCSnow_TrailOrigin.w > 1e-5) ? _UdonVRCSnow_TrailOrigin.y : _BaseHeight;
                float transmittance = 1.0;
                float3 accumLight = float3(0.0, 0.0, 0.0);

                float prevT = startDist;
                if (nearSpan > 0.05)
                {
                    [loop]
                    for (int s = 0; s < MAX_STEPS; s++)
                    {
                        if (s >= activeSteps || prevT >= nearEnd) break;
                        float u1 = (float)(s + 1) * invSteps;
                        float nextT = min(nearEnd, startDist + nearSpan * (u1 * u1 * 0.52 + u1 * 0.48));
                        float dt = nextT - prevT;
                        if (dt <= 0.005) break;
                        // Exact depth-clamped sample strictly inside [prevT, nextT] <= sceneWorldDist!
                        float sampleT = prevT + dt * jitter;
                        prevT = nextT;

                        float3 sp = rayOrigin + rayDir * sampleT;
                        float relH = max(0.0, sp.y - refGroundY);
                        float heightDens = exp(-relH * _HeightFalloff) * 0.74 + exp(-relH * (_HeightFalloff * 0.22)) * 0.26;

                        float3 uvw1 = sp * _NoiseScale + windShiftBase;
                        float4 v1 = tex3Dlod(_FogVolume3D, float4(uvw1, 0.0));

                        float3 slantP = float3(sp.x - windSlantXZ.x * relH, sp.y * 0.42, sp.z - windSlantXZ.y * relH);
                        float3 uvw2 = slantP * _SquallScale + windShiftSq;
                        float4 v2 = tex3Dlod(_FogVolume3D, float4(uvw2, 0.0));

                        float billow = saturate(v1.r * 0.54 + v2.g * 0.46 - (1.0 - v1.a) * 0.14);
                        float volMod = lerp(max(0.22, 1.0 - 0.54 * effContrast), 1.0 + 0.76 * effContrast, billow);

                        float roofMod = 1.0;
                        float expSky = 1.0;
                        float localGroundY = refGroundY;
                        float hasSurf = 0.0;
                        if (_UseRoofOcclusion > 0.5 && sampleT < 34.0)
                        {
                            expSky = VRCSnow_SampleOverheadHeightAndExposure(sp, localGroundY, hasSurf);
                            float nearWeight = 1.0 - smoothstep(18.0, 26.0, sampleT);
                            roofMod = lerp(1.0, lerp(1.0 - _IndoorSuppress, 1.0, expSky), nearWeight);
                        }

                        float distEntry = saturate((sampleT - _StartDistance) / lerp(5.5, 3.8, blizzardSurge));
                        float ambientSigma = effDensity * weatherFactor * heightDens * volMod * roofMod * distEntry;

                        // True 3D Raymarch Ground-Hugging Wind Spindrift (tracks sloped roads/hills via single-tap height, ZERO high rooftop hats!)
                        float driftSigma = 0.0;
                        float driftWisp = 0.0;
                        if (driftRate > 0.02 && _GroundDriftDensity > 0.001 && sampleT < 34.0 && expSky > 0.15)
                        {
                            float elevMask = 1.0;
                            float groundY = refGroundY;
                            if (_UseRoofOcclusion > 0.5)
                            {
                                // Allow downhill & gentle uphill terrain slopes cleanly while filtering high rooftops & streetlamp caps (> +2.2m above player ground)
                                elevMask = (hasSurf > 0.5) ? (1.0 - smoothstep(2.2, 4.5, localGroundY - refGroundY)) : 0.0;
                                groundY = lerp(refGroundY, localGroundY, elevMask);
                            }

                            float hGround = sp.y - groundY;
                            if (elevMask > 0.01 && hGround > -0.25 && hGround < _GroundDriftHeight)
                            {
                                float hNorm = saturate(hGround / max(0.35, _GroundDriftHeight));
                                float vEnv = smoothstep(-0.22, 0.28, hGround) * exp(-hNorm * 2.2) * (1.0 - smoothstep(0.68, 1.0, hNorm));

                                float alongW = dot(sp.xz, windDir);
                                float acrossW = dot(sp.xz, windPerp);
                                float3 driftUVW = float3(
                                    alongW * (_GroundDriftScale * 0.45) - driftScroll * 1.45,
                                    hGround * (_GroundDriftScale * 1.65) + _Time.y * 0.03,
                                    acrossW * (_GroundDriftScale * 1.05) + sin(alongW * 0.18 - _Time.y * 0.40) * 0.12);
                                float4 dv = tex3Dlod(_FogVolume3D, float4(driftUVW, 0.0));
                                float wispRaw = saturate(dv.r * 0.60 + dv.g * 0.40);
                                driftWisp = smoothstep(0.24, 0.86, wispRaw);

                                float nearFade = smoothstep(_GroundDriftNearFade * 0.6, _GroundDriftNearFade + 2.4, sampleT);
                                float farFade  = 1.0 - smoothstep(20.0, 34.0, sampleT);
                                driftSigma = _GroundDriftDensity * driftRate * (0.45 + 0.80 * windBoost) * vEnv * driftWisp * elevMask * nearFade * farFade * expSky;
                            }
                        }

                        float sigma = ambientSigma + driftSigma;
                        float driftRatio = (sigma > 1e-5) ? saturate(driftSigma / sigma) : 0.0;

                        float hTint = saturate(1.0 - relH / 28.0);
                        // Spatial Local Scene Illumination: VRC Light Volumes v2/v3 3D voxel field + VRCLV dynamic lights + Vertex Halos
                        // Uses spatial-only VRCLV sampler so non-VRCLV worlds NEVER bleed a single room probe or stale DX12 SH across the 260m sky!
                        float3 localIrr = VRCSnow_SampleSpatialVolumeRadianceOnly(sp);
                        float3 localTint = (localIrr / (1.0 + localIrr * 0.50)) * (_LocalLightTintStrength * (0.42 + 0.50 * driftRatio));
                        float3 vrclvDyn = VRCSnow_EvalVRCLV_DynamicLights(sp, -rayDir, 0.48, 6u);
                        float3 vtxLamp = VRCSnow_EvalFogPointHalos(sp);
                        float3 lampHaloRaw = (vtxLamp + vrclvDyn) * (_PointLightHaloStrength * (0.65 + 0.45 * billow + driftRatio * 0.95));
                        float3 lampHalo = lampHaloRaw / (1.0 + lampHaloRaw * 0.58);

                        float3 baseStepCol = lerp(baseScatCol * 0.88, viewScatterCol * (0.92 + 0.28 * billow), hTint);
                        float3 stepCol = lerp(baseStepCol, spindriftCol * (0.94 + 0.22 * driftWisp), driftRatio)
                                       + localTint * (0.42 + 0.36 * billow)
                                       + lampHalo;

                        float stepTrans = exp(-sigma * dt);
                        float stepScatter = 1.0 - stepTrans;
                        accumLight += transmittance * stepScatter * stepCol;
                        transmittance *= stepTrans;
                    }
                }

                // Closed-Form Analytical Exponential Height Fog beyond _NearMarchRange (ZERO noise, ZERO banding!)
                float farSpan = endDist - nearEnd;
                if (farSpan > 0.1)
                {
                    float y0 = max(0.0, (rayOrigin.y + rayDir.y * nearEnd) - refGroundY);
                    float b = max(1e-4, _HeightFalloff * 0.72);
                    float c = b * rayDir.y;
                    float optDepth;
                    if (abs(c * farSpan) > 1e-3)
                    {
                        optDepth = effDensity * weatherFactor * exp(-b * y0) * (1.0 - exp(-c * farSpan)) / c;
                    }
                    else
                    {
                        optDepth = effDensity * weatherFactor * exp(-b * y0) * farSpan;
                    }
                    optDepth = max(0.0, optDepth * 0.92);
                    float farTrans = exp(-optDepth);
                    accumLight += transmittance * (1.0 - farTrans) * viewScatterCol;
                    transmittance *= farTrans;
                }

                float finalOpacity = min(_MaxOpacity, 1.0 - transmittance);
                float outTrans = 1.0 - finalOpacity;
                float scaleLight = (1.0 - transmittance > 1e-4) ? (finalOpacity / (1.0 - transmittance)) : 0.0;

                return half4(accumLight * scaleLight, outTrans);
            }
            ENDCG
        }

        // =========================================================================
        // PASS 2 (v1.2.0): REAL-TIME UNITY POINT & SPOT LIGHT VOLUMETRIC SNOW HALOS!
        // Closed-form analytical line integral for Point lights (0 loop, 0 banding!)
        // + 10-step volumetric god-ray cone march for Spot lights (adopted from RainSystem-XinYu v1.5.0).
        // =========================================================================
        Pass
        {
            Name "VolumetricSnowFogPointSpotAdd"
            Tags { "LightMode" = "ForwardAdd" }
            Blend One One
            ColorMask RGB
            Cull Front
            ZTest Always
            ZWrite Off

            CGPROGRAM
            #pragma vertex vertAdd
            #pragma fragment fragAdd
            #pragma target 3.5
            #pragma multi_compile_fwdadd
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"
            #include "Includes/VRCSnow_Common.cginc"

            sampler3D _FogVolume3D;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            float _PointLightHaloStrength;
            float _FogDensity;
            float _GroundDriftDensity;
            float _GroundDriftHeight;
            float _BaseHeight;
            float _MaxDistance;
            float _NoiseScale;
            float _DriftSpeed;
            float _SnowFallDrift;
            float _UseRoofOcclusion;
            float _IndoorSuppress;
            float _FallbackSnow;

            struct appdataAdd
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2fAdd
            {
                float4 pos       : SV_POSITION;
                float3 worldPos  : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2fAdd vertAdd(appdataAdd v)
            {
                v2fAdd o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2fAdd, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 wp = _WorldSpaceCameraPos.xyz + v.vertex.xyz * 24.0;
                o.pos = UnityWorldToClipPos(wp);
                #if defined(UNITY_REVERSED_Z)
                    o.pos.z = max(o.pos.z, 1e-5);
                #else
                    o.pos.z = min(o.pos.z, o.pos.w * 0.9999);
                #endif
                o.worldPos = wp;
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            inline float VRCSnow_IGNAdd(float2 pixelPos)
            {
                float3 magic = float3(0.06711056, 0.00583715, 52.9829189);
                return frac(magic.z * frac(dot(pixelPos, magic.xy)));
            }

            half4 fragAdd(v2fAdd i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                // Skip Directional lights (handled in ForwardBase Mie), VR Lite tier, or dry/zero-halo settings!
                float snowRate  = VRCSnow_GetIntensity(_FallbackSnow);
                float driftRate = VRCSnow_GetDriftIntensity(_FallbackSnow * 0.5);
                float weatherFactor = saturate(snowRate * 0.78 + driftRate * 0.45);
                float qTier = VRCSnow_GetQualityTier();
                if (_WorldSpaceLightPos0.w < 0.5 || weatherFactor <= 0.005 || _PointLightHaloStrength <= 1e-4 || qTier >= 1.5)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float3 rayOrigin = _WorldSpaceCameraPos.xyz;
                float3 rayVec = i.worldPos - rayOrigin;
                float boxDist = length(rayVec);
                float3 rayDir = rayVec / max(boxDist, 1e-4);

                float rawDepth = SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.screenPos));
                float eyeDepth = LinearEyeDepth(rawDepth);
                float3 camForward = -UNITY_MATRIX_V[2].xyz;
                float cosFwd = max(0.08, dot(rayDir, camForward));
                bool isSky = (eyeDepth >= _ProjectionParams.z * 0.985);
                float sceneWorldDist = isSky ? _MaxDistance : (eyeDepth / cosFwd);
                float endDist = VRCSnow_LimitFogToOcean(min(sceneWorldDist, _MaxDistance), rayOrigin.y, rayDir.y);
                if (endDist <= 0.25)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                float3 windShiftBase = float3(-windVel.x, _SnowFallDrift * 1.2, -windVel.z) * (_Time.y * _DriftSpeed * _NoiseScale);
                float densityScale = (_FogDensity * 1.55 + _GroundDriftDensity * 0.72 * driftRate) * weatherFactor;
                if (densityScale <= 1e-5)
                {
                    return half4(0.0, 0.0, 0.0, 0.0);
                }

                #if defined(SPOT)
                    // Volumetric Spot Light winter god-ray cone: sphere intersection + tight 10-step march!
                    float3 spotPos = _WorldSpaceLightPos0.xyz;
                    float spotInvRange = length(unity_WorldToLight[2].xyz);
                    float spotRange = 1.0 / max(1e-4, spotInvRange);
                    float3 toSpot = spotPos - rayOrigin;
                    float sT0 = dot(toSpot, rayDir);
                    float sH2 = max(0.0, dot(toSpot, toSpot) - sT0 * sT0);
                    float sR2 = spotRange * spotRange;
                    if (sH2 >= sR2) return half4(0.0, 0.0, 0.0, 0.0);

                    float sSpan = sqrt(sR2 - sH2);
                    float sTA = max(0.25, sT0 - sSpan);
                    float sTB = min(min(endDist, 64.0), sT0 + sSpan);
                    if (sTB <= sTA + 0.05) return half4(0.0, 0.0, 0.0, 0.0);

                    float stepLen = (sTB - sTA) * 0.10;
                    float jitter = VRCSnow_IGNAdd(i.pos.xy);
                    float accum = 0.0;
                    [loop]
                    for (int k = 0; k < 10; k++)
                    {
                        float t = sTA + ((float)k + jitter) * stepLen;
                        float3 sp = rayOrigin + rayDir * t;
                        float4 lc = mul(unity_WorldToLight, float4(sp, 1.0));
                        if (lc.z > 0.0)
                        {
                            float2 cookieUV = lc.xy / max(lc.w, 1e-4) + 0.5;
                            if (all(cookieUV >= 0.0) && all(cookieUV <= 1.0))
                            {
                                float spotC = tex2Dlod(_LightTexture0, float4(cookieUV, 0.0, 0.0)).w;
                                float att = tex2Dlod(_LightTextureB0, float4(dot(lc.xyz, lc.xyz).xx, 0.0, 0.0)).r * spotC;
                                if (att > 0.002)
                                {
                                    float b = tex3Dlod(_FogVolume3D, float4(sp * _NoiseScale + windShiftBase, 0.0)).r;
                                    float localGY = _BaseHeight, hasS = 0.0;
                                    float rExp = (_UseRoofOcclusion > 0.5 && t < 26.0) ? VRCSnow_SampleOverheadHeightAndExposure(sp, localGY, hasS) : 1.0;
                                    float rMod = lerp(1.0 - _IndoorSuppress * 0.65, 1.0, rExp);
                                    float trans = exp(-_FogDensity * 0.45 * weatherFactor * t);
                                    accum += att * stepLen * trans * rMod * (0.65 + 0.55 * b);
                                }
                            }
                        }
                    }

                    float3 haloCol = _LightColor0.rgb * (accum * densityScale * _PointLightHaloStrength * 0.46);
                    haloCol = haloCol / (1.0 + haloCol * 0.72);
                    return half4(haloCol, 0.0);
                #elif defined(POINT) || defined(POINT_COOKIE)
                    // Exact closed-form analytical line integral of inverse-square scattering along the ray (0 loop, 0 banding!)
                    float3 lightPos = _WorldSpaceLightPos0.xyz;
                    float invRange = length(mul((float3x3)unity_WorldToLight, float3(1.0, 0.0, 0.0)));
                    float lightRange = 1.0 / max(1e-4, invRange);

                    float3 toLight = lightPos - rayOrigin;
                    float t0 = dot(toLight, rayDir);
                    float h2 = max(0.0, dot(toLight, toLight) - t0 * t0);
                    float r2 = lightRange * lightRange;
                    if (h2 >= r2) return half4(0.0, 0.0, 0.0, 0.0);

                    float span = sqrt(r2 - h2);
                    float tA = max(0.25, t0 - span);
                    float tB = min(endDist, t0 + span);
                    if (tB <= tA) return half4(0.0, 0.0, 0.0, 0.0);

                    float hSoft = sqrt(h2 + 0.28);
                    float integral = (atan((tB - t0) / hSoft) - atan((tA - t0) / hSoft)) / hSoft;
                    float hDist = sqrt(h2);
                    float normDist = saturate(hDist / max(0.5, lightRange));
                    float edgeFade = pow(1.0 - normDist, 2.1) * (0.62 * exp(-hDist * 0.24) + 0.38 * exp(-hDist * 0.085));

                    float tMid = clamp(t0, tA, tB);
                    float3 spMid = rayOrigin + rayDir * tMid;
                    float billow = tex3Dlod(_FogVolume3D, float4(spMid * _NoiseScale + windShiftBase, 0.35)).g;

                    float localGY = _BaseHeight, hasS = 0.0;
                    float roofExp = (_UseRoofOcclusion > 0.5 && tMid < 26.0)
                        ? VRCSnow_SampleOverheadHeightAndExposure(spMid, localGY, hasS)
                        : 1.0;
                    float hAbove = lerp(max(0.0, spMid.y - _BaseHeight), max(0.0, spMid.y - localGY), hasS);
                    float driftBoost = 0.52 + 0.65 * exp(-hAbove / max(0.45, _GroundDriftHeight * 1.35)) * roofExp;
                    float roofMod = lerp(1.0 - _IndoorSuppress * 0.65, 1.0, roofExp);
                    float camTrans = exp(-_FogDensity * 0.45 * weatherFactor * tMid);

                    float3 toLightDir = normalize(toLight + float3(0.0, 1e-5, 0.0));
                    float fwdPhase = lerp(0.72, 1.40, pow(saturate(dot(rayDir, toLightDir) * 0.5 + 0.5), 3.0));

                    float scatter = integral * edgeFade * driftBoost * roofMod * camTrans * fwdPhase * densityScale * _PointLightHaloStrength * (0.82 + 0.34 * billow) * 0.34;
                    float3 haloCol = _LightColor0.rgb * scatter;
                    haloCol = haloCol / (1.0 + haloCol * 0.68);
                    return half4(haloCol, 0.0);
                #else
                    return half4(0.0, 0.0, 0.0, 0.0);
                #endif
            }
            ENDCG
        }
    }
}
