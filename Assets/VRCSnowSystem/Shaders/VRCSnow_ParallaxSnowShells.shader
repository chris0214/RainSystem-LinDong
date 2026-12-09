Shader "VRCSnow/Atmosphere/ParallaxSnowShells"
{
    Properties
    {
        [NoScaleOffset] _FlakeAtlas ("8-Variant Snowflake Atlas 4x2", 2D) = "white" {}
        [NoScaleOffset] _VolumeNoise3D ("3D Wind Gust & Squall Volume", 3D) = "gray" {}

        _TintColor ("Snow Curtain Tint & Master Alpha", Color) = (0.93, 0.96, 1.0, 0.68)
        _ShellDensity ("Distant Snow Shell Density", Range(0.0, 4.0)) = 1.65
        _HorizontalTiling ("Horizontal Snow Cell Repeat", Range(32.0, 192.0)) = 96.0
        _VerticalTiling ("Vertical Snow Cell Repeat", Range(16.0, 120.0)) = 52.0
        _FallSpeed ("Distant Snow Fall Speed", Range(0.15, 4.0)) = 1.45
        _SwayAmplitude ("Horizontal Snow Flutter Sway", Range(0.0, 0.65)) = 0.24
        _WindShearScale ("Wind Diagonal Shear Multiplier", Range(0.0, 1.8)) = 0.72
        _GustBreakup ("3D Snow Squall Wave Breakup", Range(0.0, 1.0)) = 0.45
        _SoftDepthFade ("Soft Geometry Depth Fade", Range(0.2, 6.0)) = 1.40

        _LightResponse ("Sky & Local Light Response", Range(0.0, 3.0)) = 0.95
        _SubsurfaceStrength ("Atmospheric Backlight Glow", Range(0.0, 3.0)) = 0.65
        _ShadowVisibility ("Dark Shadow Snow Subtlety", Range(0.08, 1.0)) = 0.62
        [ToggleUI] _UseRoofOcclusion ("Clip Under Roofs & Mask Zones", Float) = 1.0
        _FallbackSnow ("Editor Preview Snow Intensity", Range(0.0, 1.0)) = 0.78
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+8"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "ForceNoShadowCasting" = "True"
        }

        Pass
        {
            Name "ParallaxSnowShellsForwardLit"
            Tags { "LightMode" = "ForwardBase" }
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            Cull Off
            ZWrite Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile _ LIGHTPROBE_SH
            #pragma multi_compile _ VERTEXLIGHT_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #define VRCSNOW_ENABLE_VRCLV
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "Includes/VRCSnow_Common.cginc"

            sampler2D _FlakeAtlas;
            sampler3D _VolumeNoise3D;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            float4 _TintColor;
            float _ShellDensity;
            float _HorizontalTiling;
            float _VerticalTiling;
            float _FallSpeed;
            float _SwayAmplitude;
            float _WindShearScale;
            float _GustBreakup;
            float _SoftDepthFade;
            float _LightResponse;
            float _SubsurfaceStrength;
            float _ShadowVisibility;
            float _UseRoofOcclusion;
            float _FallbackSnow;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color  : COLOR;    // r: shellIndex01, g: circumferenceRatio, b: 1=cylinder / 0=zenith cap
                float2 uv     : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos         : SV_POSITION;
                fixed4 color       : COLOR;
                float3 uvAndShell  : TEXCOORD0;
                float3 worldPos    : TEXCOORD1;
                float4 projPos     : TEXCOORD2;
                float  eyeDist     : TEXCOORD3;
                float3 localOffset : TEXCOORD5;
                UNITY_FOG_COORDS(4)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            inline float4 VRCSnow_Hash42(float2 p)
            {
                float4 p4 = frac(float4(p.xyxy) * float4(0.1031, 0.1030, 0.0973, 0.1099));
                p4 += dot(p4, p4.wzxy + 33.33);
                return frac((p4.xxyz + p4.yzzw) * p4.zywx);
            }

            // Procedural multi-flake grid sampling the 4x2 FlakeAtlas with per-flake sway & size variance
            inline float VRCSnow_EvalTiledSnowLayer(float2 st, float t, float swayAmp, float keepProb, float seed, out float coreOut)
            {
                float2 id = floor(st);
                float2 gv = frac(st);
                float4 h  = VRCSnow_Hash42(id + seed);

                coreOut = 0.0;
                if (h.w > keepProb)
                {
                    return 0.0;
                }

                float swayX = sin(t * lerp(1.1, 2.3, h.x) + h.y * 6.28318) * swayAmp * 0.22;
                float2 center = float2(0.5 + (h.x - 0.5) * 0.54 + swayX, 0.5 + (h.y - 0.5) * 0.54);
                // Delicate realistic pinpoint snow flecks (never oversized distant stickers!)
                float sizeScale = lerp(0.09, 0.19, h.z * h.z);
                float2 local = (gv - center) / sizeScale + 0.5;
                if (local.x < 0.02 || local.x > 0.98 || local.y < 0.02 || local.y > 0.98)
                {
                    return 0.0;
                }

                // Sample organic soft powder flecks across all 8 variants (ZERO cartoon stars!)
                float colIdx = floor(frac(h.z * 11.3) * 4.0);
                float rowIdx = (h.x > 0.50) ? 1.0 : 0.0;
                float2 atlasUV = float2((colIdx + local.x) * 0.25, (rowIdx + local.y) * 0.5);
                half4 s = tex2Dlod(_FlakeAtlas, float4(atlasUV, 0.0, 0.0));
                float brightVar = lerp(0.58, 1.0, frac(h.w * 19.7));
                coreOut = s.b * brightVar;
                return s.a * brightVar;
            }

            // Airy overhead zenith drifting snowflakes (eliminates sky hole when looking straight up!)
            inline float VRCSnow_EvalZenithSnowLayer(float2 planeXZ, float t, float freq, float seed, out float coreOut)
            {
                float2 st = planeXZ * freq;
                float2 id = floor(st);
                float2 gv = frac(st) - 0.5;
                float4 h  = VRCSnow_Hash42(id + seed);

                float spd = lerp(0.45, 0.88, h.x);
                float cyc = t * spd + h.y * 11.3;
                float cycId = floor(cyc);
                float phase = frac(cyc);
                float4 hc = VRCSnow_Hash42(id + float2(cycId * 17.3, cycId * 29.1) + seed);

                float2 sway = float2(sin(phase * 6.283 + hc.x * 6.283), cos(phase * 6.283 + hc.y * 6.283)) * 0.14;
                float2 center = (hc.xy - 0.5) * 0.58 + sway;
                float rad = lerp(0.026, 0.062, hc.z);
                float d = length(gv - center) / max(rad, 1e-4);
                float mask = (1.0 - smoothstep(0.15, 1.0, d));
                mask *= mask;

                float lifeEnv = smoothstep(0.0, 0.22, phase) * (1.0 - smoothstep(0.68, 1.0, phase));
                float bright = lerp(0.40, 0.96, hc.w);
                coreOut = mask * bright;
                return mask * lifeEnv * bright;
            }

            inline half3 VRCSnow_EvalShellLighting(float3 worldPos, float3 V, float coreWeight)
            {
                float3 Ldir = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));
                float backMie = pow(saturate(dot(-V, Ldir)), 2.5) * 0.35;
                half3 lit = _LightColor0.rgb * (0.28 + backMie);

                #if defined(VERTEXLIGHT_ON)
                    float4 dx = unity_4LightPosX0 - worldPos.x;
                    float4 dy = unity_4LightPosY0 - worldPos.y;
                    float4 dz = unity_4LightPosZ0 - worldPos.z;
                    float4 distSq = max(0.85, dx * dx + dy * dy + dz * dz);
                    float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.15 + 0.07));
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        lit += unity_LightColor[k].rgb * (atten[k] * (0.45 + 0.55 * coreWeight));
                    }
                #endif

                // Zero-dependency VRC Light Volumes v2/v3 + Unity Light Probes local radiance
                float3 localIrr = VRCSnow_SampleLocalSceneRadiance(worldPos);
                float3 vrclvDyn = VRCSnow_EvalVRCLV_DynamicLights(worldPos, V, 0.42, 6u);
                lit += localIrr * (0.38 + 0.42 * coreWeight) + vrclvDyn * (0.62 + 0.72 * coreWeight);

                half3 sh = max(half3(0.05, 0.07, 0.10), ShadeSH9(half4(0.0, 1.0, 0.0, 1.0)));
                return lit * _LightResponse + sh * 0.48;
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 localP = v.vertex.xyz;
                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                // Anchor parallax snow shells to stereo eye midpoint in VR so both eyes perceive true natural depth!
                #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_SINGLE_PASS_STEREO)
                    float3 anchorCenter = (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
                #else
                    float3 anchorCenter = _WorldSpaceCameraPos.xyz;
                #endif
                float3 wp = anchorCenter + localP;
                wp.xz -= windVel.xz * (localP.y * 0.075 * _WindShearScale);

                o.pos = UnityWorldToClipPos(wp);
                o.worldPos = wp;
                o.localOffset = localP;
                o.uvAndShell = float3(v.uv.x, v.uv.y, v.color.r);
                o.color = v.color;
                o.projPos = ComputeScreenPos(o.pos);
                o.eyeDist = max(0.1, -mul(UNITY_MATRIX_V, float4(wp, 1.0)).z);
                o.projPos.z = o.eyeDist;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float snowRate = VRCSnow_GetIntensity(_FallbackSnow);
                float densMul  = VRCSnow_GetDensityMul(1.5);
                float effDensity = snowRate * _ShellDensity * densMul;
                if (effDensity <= 0.02) discard;

                float roofExp = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleAirExposure(i.worldPos) : 1.0;
                if (roofExp <= 0.01) discard;

                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.worldPos);
                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                float turb = VRCSnow_GetTurbulence(0.65);

                float rawMask = 0.0;
                float coreVal = 0.0;
                float shellWeight = 0.5;
                float angleFade = 1.0;
                float nearFade = 1.0;

                if (i.color.b < 0.5)
                {
                    if (i.uvAndShell.z > 0.55) discard;
                    float lookUpAlign = saturate(-V.y);
                    float zenithIn = smoothstep(0.32, 0.70, lookUpAlign);
                    float2 normCap = (i.uvAndShell.xy - 0.5) * 2.0;
                    float radFade = 1.0 - smoothstep(0.42, 0.95, length(normCap));
                    angleFade = zenithIn * radFade;
                    if (angleFade <= 0.005) discard;

                    float capH = max(1.2, i.localOffset.y);
                    float2 planeCoord = i.localOffset.xz + _WorldSpaceCameraPos.xz * 0.40 - windVel.xz * (_Time.y * 0.18);
                    float2 rotCoord = float2(planeCoord.x * 0.80 - planeCoord.y * 0.60, planeCoord.x * 0.60 + planeCoord.y * 0.80);
                    float tCap = _Time.y * (_FallSpeed * 0.65) * lerp(0.8, 1.25, snowRate);

                    float baseFreq = 4.6 / max(2.2, capH * 0.45);
                    float cA = 0.0, cB = 0.0;
                    float mA = VRCSnow_EvalZenithSnowLayer(planeCoord, tCap, baseFreq, 19.3 + i.uvAndShell.z * 31.0, cA);
                    float bW = saturate((effDensity - 0.45) * 0.55) * 0.60;
                    float mB = VRCSnow_EvalZenithSnowLayer(rotCoord + float2(4.7, 9.1), tCap * 1.18, baseFreq * 1.38, 67.1 + i.uvAndShell.z * 43.0, cB) * bW;

                    rawMask = saturate(mA + mB);
                    coreVal = max(cA, cB * bW);
                    shellWeight = lerp(0.42, 0.24, saturate(i.uvAndShell.z * 1.8));
                    nearFade = smoothstep(1.2, 2.8, i.eyeDist);
                }
                else
                {
                    float pitchFade = 1.0 - smoothstep(0.42, 0.76, abs(V.y));
                    float vFade = smoothstep(0.0, 0.12, i.uvAndShell.y) * (1.0 - smoothstep(0.76, 1.0, i.uvAndShell.y));
                    angleFade = pitchFade * vFade;
                    if (angleFade <= 0.005) discard;

                    float shellIdx = i.uvAndShell.z;
                    float circumScale = max(0.22, i.color.g) * 2.40;
                    float uRepeats = max(16.0, floor(_HorizontalTiling * circumScale + 0.5));
                    float uBase = i.uvAndShell.x * uRepeats;
                    float vBase = i.uvAndShell.y * _VerticalTiling;

                    float t = _Time.y * _FallSpeed * lerp(0.75, 1.48, snowRate);
                    float keepProb = saturate(0.46 + effDensity * 0.28);
                    float sway = _SwayAmplitude * (0.65 + 0.55 * turb);

                    float cA = 0.0, cB = 0.0, cC = 0.0;
                    float2 stA = float2(uBase + shellIdx * 5.3 + sin(t * 0.45 + vBase * 0.20) * sway * 0.45, vBase + t * (1.0 + shellIdx * 0.16));
                    float mA = VRCSnow_EvalTiledSnowLayer(stA, _Time.y, sway, keepProb, 11.7 + shellIdx * 23.0, cA);

                    float qTier = VRCSnow_GetQualityTier();
                    float layerBW = (qTier < 1.5) ? (saturate((effDensity - 0.25) * 0.62) * 0.92) : 0.0;
                    float mB = 0.0;
                    if (layerBW > 0.02)
                    {
                        float2 stB = float2(uBase * 1.42 - shellIdx * 3.7 + cos(t * 0.52 + vBase * 0.24) * sway * 0.5, vBase * 1.32 + t * (1.32 + shellIdx * 0.18) + 2.3);
                        mB = VRCSnow_EvalTiledSnowLayer(stB, _Time.y * 1.15, sway, saturate(keepProb * 0.95), 53.9 + shellIdx * 37.0, cB) * layerBW;
                    }

                    // 3rd Ultra-Dense Blizzard Squall Octave (kicks in smoothly for Heavy Snow -> Whiteout Blizzard!)
                    float layerCW = (qTier < 1.5) ? (saturate((effDensity - 1.35) * 0.45) * 0.95) : 0.0;
                    float mC = 0.0;
                    if (layerCW > 0.02)
                    {
                        float2 stC = float2(uBase * 1.88 + shellIdx * 9.1 - sin(t * 0.68 + vBase * 0.30) * sway * 0.6, vBase * 1.68 + t * (1.72 + shellIdx * 0.22) + 5.7);
                        mC = VRCSnow_EvalTiledSnowLayer(stC, _Time.y * 1.35, sway * 1.2, saturate(0.55 + effDensity * 0.20), 91.3 + shellIdx * 47.0, cC) * layerCW;
                    }

                    float mAB = saturate(mA + mB - 0.22 * mA * mB);
                    rawMask = saturate(mAB + mC - 0.20 * mAB * mC);
                    coreVal = max(max(cA, cB * layerBW), cC * layerCW);
                    shellWeight = lerp(0.68, 0.34, shellIdx);
                    nearFade = smoothstep(2.4, 4.8, i.eyeDist);
                }

                float3 gustUVW = i.worldPos * 0.055 - float3(windVel.x, -1.8, windVel.z) * (_Time.y * 0.035);
                float gust = tex3D(_VolumeNoise3D, gustUVW).g;
                float gustMod = lerp(1.0, smoothstep(0.08, 0.78, gust), _GustBreakup * lerp(1.0, 0.55, saturate((effDensity - 2.0) * 0.3)));

                float sceneZ = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.projPos)));
                float depthSoft = saturate(_SoftDepthFade * (sceneZ - i.eyeDist));

                float densityAlpha = saturate(effDensity * 0.36) * lerp(0.90, 1.52, saturate((effDensity - 1.2) * 0.32));
                float alpha = rawMask * densityAlpha * gustMod * angleFade * nearFade * depthSoft * roofExp * shellWeight * _TintColor.a;
                if (alpha <= 0.004) discard;

                float3 skyTint = VRCSnow_GetSkyTint(float3(0.84, 0.90, 0.98));
                float sssBoost = VRCSnow_GetSubsurfaceBoost(1.25) * _SubsurfaceStrength;
                half3 realLit = VRCSnow_EvalShellLighting(i.worldPos, V, coreVal);

                // Dark-scene restraint: stay subtle against dark night walls while glowing brightly under lamps & daylight!
                float litLuma = dot((float3)realLit, float3(0.299, 0.587, 0.114));
                float visLift = lerp(saturate(_ShadowVisibility), 1.0, smoothstep(0.12, 0.72, litLuma));
                alpha *= lerp(0.55, 1.0, visLift);

                half3 col = (skyTint * (0.34 + 0.22 * coreVal) * (0.48 + 0.26 * sssBoost) * (half)visLift + realLit * 0.66) * _TintColor.rgb;
                col = min(col, half3(1.10, 1.13, 1.16));
                half4 finalCol = half4(col, saturate(alpha));
                UNITY_APPLY_FOG(i.fogCoord, finalCol);
                return finalCol;
            }
            ENDCG
        }

        // =========================================================================
        // PASS 2 (v1.2.0): REAL-TIME POINT & SPOT LIGHT ILLUMINATION ON SNOW CURTAINS!
        // =========================================================================
        Pass
        {
            Name "ParallaxSnowShellsPointSpotAdd"
            Tags { "LightMode" = "ForwardAdd" }
            Blend SrcAlpha One
            ColorMask RGB
            Cull Off
            ZWrite Off

            CGPROGRAM
            #pragma vertex vertAdd
            #pragma fragment fragAdd
            #pragma target 3.5
            #pragma multi_compile_fwdadd
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"
            #include "Includes/VRCSnow_Common.cginc"

            sampler2D _FlakeAtlas;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            float4 _TintColor;
            float _ShellDensity;
            float _HorizontalTiling;
            float _VerticalTiling;
            float _FallSpeed;
            float _SwayAmplitude;
            float _WindShearScale;
            float _SoftDepthFade;
            float _LightResponse;
            float _UseRoofOcclusion;
            float _FallbackSnow;

            struct appdataAdd
            {
                float4 vertex : POSITION;
                fixed4 color  : COLOR;
                float2 uv     : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2fAdd
            {
                float4 pos        : SV_POSITION;
                fixed4 color      : COLOR;
                float3 uvAndShell : TEXCOORD0;
                float3 worldPos   : TEXCOORD1;
                float4 projPos    : TEXCOORD2;
                float  eyeDist    : TEXCOORD3;
                UNITY_FOG_COORDS(4)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            inline float4 VRCSnow_Hash42Add(float2 p)
            {
                float4 p4 = frac(float4(p.xyxy) * float4(0.1031, 0.1030, 0.0973, 0.1099));
                p4 += dot(p4, p4.wzxy + 33.33);
                return frac((p4.xxyz + p4.yzzw) * p4.zywx);
            }

            inline float VRCSnow_EvalTiledSnowAdd(float2 st, float t, float swayAmp, float keepProb, float seed, out float coreOut)
            {
                float2 id = floor(st);
                float2 gv = frac(st);
                float4 h  = VRCSnow_Hash42Add(id + seed);
                coreOut = 0.0;
                if (h.w > keepProb) return 0.0;
                float swayX = sin(t * lerp(1.1, 2.3, h.x) + h.y * 6.28318) * swayAmp * 0.22;
                float2 center = float2(0.5 + (h.x - 0.5) * 0.54 + swayX, 0.5 + (h.y - 0.5) * 0.54);
                float sizeScale = lerp(0.09, 0.19, h.z * h.z);
                float2 local = (gv - center) / sizeScale + 0.5;
                if (local.x < 0.02 || local.x > 0.98 || local.y < 0.02 || local.y > 0.98) return 0.0;
                float colIdx = floor(frac(h.z * 11.3) * 4.0);
                float rowIdx = (h.x > 0.50) ? 1.0 : 0.0;
                float2 atlasUV = float2((colIdx + local.x) * 0.25, (rowIdx + local.y) * 0.5);
                half4 s = tex2Dlod(_FlakeAtlas, float4(atlasUV, 0.0, 0.0));
                float brightVar = lerp(0.58, 1.0, frac(h.w * 19.7));
                coreOut = s.b * brightVar;
                return s.a * brightVar;
            }

            v2fAdd vertAdd(appdataAdd v)
            {
                v2fAdd o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2fAdd, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 localP = v.vertex.xyz;
                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_SINGLE_PASS_STEREO)
                    float3 anchorCenter = (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
                #else
                    float3 anchorCenter = _WorldSpaceCameraPos.xyz;
                #endif
                float3 wp = anchorCenter + localP;
                wp.xz -= windVel.xz * (localP.y * 0.075 * _WindShearScale);

                o.pos = UnityWorldToClipPos(wp);
                o.worldPos = wp;
                o.uvAndShell = float3(v.uv.x, v.uv.y, v.color.r);
                o.color = v.color;
                o.projPos = ComputeScreenPos(o.pos);
                o.eyeDist = max(0.1, -mul(UNITY_MATRIX_V, float4(wp, 1.0)).z);
                o.projPos.z = o.eyeDist;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 fragAdd(v2fAdd i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float snowRate = VRCSnow_GetIntensity(_FallbackSnow);
                float densMul  = VRCSnow_GetDensityMul(1.5);
                float effDensity = snowRate * _ShellDensity * densMul;
                if (_WorldSpaceLightPos0.w < 0.5 || i.color.b < 0.5 || effDensity <= 0.02 || VRCSnow_GetQualityTier() >= 1.5)
                {
                    discard;
                }

                // Early Point / Spot attenuation check -> discard pixels outside light radius!
                float att = 0.0;
                #if defined(SPOT)
                    float4 lc = mul(unity_WorldToLight, float4(i.worldPos, 1.0));
                    if (lc.z > 0.0)
                    {
                        float2 cuv = lc.xy / max(lc.w, 1e-4) + 0.5;
                        if (all(cuv >= 0.0) && all(cuv <= 1.0))
                        {
                            att = tex2Dlod(_LightTexture0, float4(cuv, 0.0, 0.0)).w
                                * tex2Dlod(_LightTextureB0, float4(dot(lc.xyz, lc.xyz).xx, 0.0, 0.0)).r;
                        }
                    }
                #elif defined(POINT)
                    float3 lc = mul(unity_WorldToLight, float4(i.worldPos, 1.0)).xyz;
                    float r2 = dot(lc, lc);
                    if (r2 < 1.0) att = tex2Dlod(_LightTexture0, float4(r2.xx, 0.0, 0.0)).r;
                #elif defined(POINT_COOKIE)
                    float3 lc = mul(unity_WorldToLight, float4(i.worldPos, 1.0)).xyz;
                    float r2 = dot(lc, lc);
                    if (r2 < 1.0) att = tex2Dlod(_LightTextureB0, float4(r2.xx, 0.0, 0.0)).r * texCUBElod(_LightTexture0, float4(lc, 0.0)).w;
                #endif

                if (att <= 0.01) discard;

                float roofExp = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleAirExposure(i.worldPos) : 1.0;
                if (roofExp <= 0.01) discard;

                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.worldPos);
                float pitchFade = 1.0 - smoothstep(0.42, 0.76, abs(V.y));
                float vFade = smoothstep(0.0, 0.12, i.uvAndShell.y) * (1.0 - smoothstep(0.76, 1.0, i.uvAndShell.y));
                float angleFade = pitchFade * vFade;
                if (angleFade <= 0.005) discard;

                float shellIdx = i.uvAndShell.z;
                float circumScale = max(0.22, i.color.g) * 2.40;
                float uRepeats = max(16.0, floor(_HorizontalTiling * circumScale + 0.5));
                float uBase = i.uvAndShell.x * uRepeats;
                float vBase = i.uvAndShell.y * _VerticalTiling;
                float t = _Time.y * _FallSpeed * lerp(0.75, 1.48, snowRate);
                float keepProb = saturate(0.46 + effDensity * 0.28);
                float sway = _SwayAmplitude * (0.65 + 0.55 * VRCSnow_GetTurbulence(0.65));

                float coreVal = 0.0;
                float2 stA = float2(uBase + shellIdx * 5.3 + sin(t * 0.45 + vBase * 0.20) * sway * 0.45, vBase + t * (1.0 + shellIdx * 0.16));
                float mA = VRCSnow_EvalTiledSnowAdd(stA, _Time.y, sway, keepProb, 11.7 + shellIdx * 23.0, coreVal);
                if (mA <= 0.004) discard;

                float sceneZ = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.projPos)));
                float depthSoft = saturate(_SoftDepthFade * (sceneZ - i.eyeDist));
                float nearFade = smoothstep(2.4, 4.8, i.eyeDist);
                float shellWeight = lerp(0.68, 0.34, shellIdx);
                float densityAlpha = saturate(effDensity * 0.36) * lerp(0.90, 1.52, saturate((effDensity - 1.2) * 0.32));
                float alpha = mA * densityAlpha * angleFade * nearFade * depthSoft * roofExp * shellWeight * _TintColor.a;
                if (alpha <= 0.004) discard;

                float3 L = normalize(_WorldSpaceLightPos0.xyz - i.worldPos + float3(0.0, 1e-5, 0.0));
                float fwdScatter = lerp(0.68, 1.42, pow(saturate(dot(-V, L) * 0.5 + 0.5), 2.0));
                half3 litCol = _LightColor0.rgb * (att * fwdScatter * (0.52 + 0.78 * coreVal) * _LightResponse * 0.60);
                litCol = litCol / (1.0 + litCol * 0.55);
                half4 addCol = half4(litCol, saturate(alpha));
                UNITY_APPLY_FOG_COLOR(i.fogCoord, addCol, fixed4(0.0, 0.0, 0.0, 0.0));
                return addCol;
            }
            ENDCG
        }
    }
}
