Shader "VRCSnow/Particle/GpuSnowVolume"
{
    Properties
    {
        [NoScaleOffset] _FlakeAtlas ("8-Variant Snowflake Atlas 4x2 (RG:Normal B:Core A:Alpha)", 2D) = "white" {}
        [NoScaleOffset] _BokehAtlas ("8-Variant Near Bokeh Atlas 4x2", 2D) = "white" {}
        [NoScaleOffset] _VolumeNoise3D ("3D Wind Gust & Turbulence Volume", 3D) = "gray" {}

        _TintColor ("Snow Tint & Master Opacity", Color) = (0.95, 0.97, 1.0, 0.88)
        _SubsurfaceColor ("Backlit Subsurface Ice Tint", Color) = (0.82, 0.89, 0.97, 1.0)
        _VolumeSize ("Repeating Snow Box Size (m)", Vector) = (16.0, 11.0, 16.0, 0.0)
        _FallSpeed ("Base Snow Fall Speed (m/s)", Range(0.2, 4.5)) = 1.25
        _WindInfluence ("Horizontal Wind Drift Multiplier", Range(0.0, 2.5)) = 0.82
        _FlutterAmplitude ("Aerodynamic Flutter Sway (m)", Range(0.0, 1.2)) = 0.30
        _FlutterSpeed ("Aerodynamic Flutter Speed", Range(0.2, 4.0)) = 1.40
        _TurbulenceStrength ("3D Curl-Like Turbulence Displacement", Range(0.0, 2.5)) = 0.65
        _TurbulenceScale ("3D Turbulence World Scale", Range(0.02, 0.35)) = 0.09

        _FlakeSizeMin ("Min Snowflake Size (m)", Range(0.003, 0.05)) = 0.0065
        _FlakeSizeMax ("Max Snowflake Size (m)", Range(0.006, 0.08)) = 0.018
        _DistantSizeBoost ("Far Distance Visibility Scale", Range(0.0, 1.5)) = 0.30
        _MotionStretch ("Blizzard Velocity Motion Stretch", Range(0.0, 0.35)) = 0.07

        _NearClipFade ("VR Eye Comfort Fade Distance (m)", Range(0.10, 1.5)) = 0.36
        _FakeDoFDistance ("Near Lens Bokeh DoF Distance (m)", Range(0.15, 2.0)) = 0.62
        _SoftParticleFade ("Soft Depth Particle InvFade", Range(0.2, 8.0)) = 2.6
        _GustBreakup ("3D Wind Squall Density Breakup", Range(0.0, 1.0)) = 0.38
        _LightResponse ("Sun & Local Light Response", Range(0.0, 3.0)) = 0.92
        _SubsurfaceStrength ("Backlight Subsurface Glow", Range(0.0, 2.5)) = 0.55
        _ShadowVisibility ("Dark Shadow Snow Subtlety", Range(0.08, 1.0)) = 0.62
        _GlimmerIntensity ("3D Aerial Ice Glimmer", Range(0.0, 2.5)) = 0.25
        [ToggleUI] _UseRoofOcclusion ("Clip Under Roofs & Mask Zones", Float) = 1.0
        _FallbackSnow ("Editor Preview Snow Intensity", Range(0.0, 1.0)) = 0.78
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+12"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "ForceNoShadowCasting" = "True"
        }

        Pass
        {
            Name "GpuSnowVolumeForwardLit"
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
            sampler2D _BokehAtlas;
            sampler3D _VolumeNoise3D;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            float4 _TintColor;
            float4 _SubsurfaceColor;
            float4 _VolumeSize;
            float _FallSpeed;
            float _WindInfluence;
            float _FlutterAmplitude;
            float _FlutterSpeed;
            float _TurbulenceStrength;
            float _TurbulenceScale;

            float _FlakeSizeMin;
            float _FlakeSizeMax;
            float _DistantSizeBoost;
            float _MotionStretch;

            float _NearClipFade;
            float _FakeDoFDistance;
            float _SoftParticleFade;
            float _GustBreakup;
            float _LightResponse;
            float _SubsurfaceStrength;
            float _ShadowVisibility;
            float _GlimmerIntensity;
            float _UseRoofOcclusion;
            float _FallbackSnow;

            // Baked into Mesh_VRCSnow_VolumeFlakes.asset:
            // vertex.xyz: normalized particle seed in [0,1)^3
            // uv0.xy:     quad corner UV (0..1)
            // uv1.xy:     x = normalized particle index [0,1), y = random size/tile seed [0,1)
            // uv2.xyz:    x = speed factor [0.65..1.35], y = phase [0..2pi], z = spin rate [-1..1]
            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv0    : TEXCOORD0;
                float2 uv1    : TEXCOORD1;
                float3 uv2    : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos      : SV_POSITION;
                float2 uv       : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float4 projPos  : TEXCOORD2;
                float4 meta     : TEXCOORD3; // x: eyeDist, y: fadeMask, z: rndSeed, w: tileAspect
                UNITY_FOG_COORDS(4)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            inline half3 VRCSnow_EvalFlakeLighting(float3 worldPos, float3 N, float3 V, float coreWeight)
            {
                float3 Ldir = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));
                float wrapDir = saturate(dot(N, Ldir) * 0.55 + 0.45);
                float backMie = pow(saturate(dot(-V, Ldir)), 3.0);
                float3 Hdir = normalize(Ldir + V);
                float iceSpec = pow(saturate(dot(N, Hdir)), 22.0);

                half3 lit = _LightColor0.rgb * (wrapDir * 0.72 + iceSpec * 0.65 * coreWeight);
                lit += (_LightColor0.rgb * 0.55 + _SubsurfaceColor.rgb * 0.45) * (backMie * _SubsurfaceStrength * (0.45 + 0.55 * coreWeight));

                // Real 4-Point-Light warm/cool lamp illumination (guarded by VERTEXLIGHT_ON!)
                #if defined(VERTEXLIGHT_ON)
                    float4 dx = unity_4LightPosX0 - worldPos.x;
                    float4 dy = unity_4LightPosY0 - worldPos.y;
                    float4 dz = unity_4LightPosZ0 - worldPos.z;
                    float4 distSq = max(0.08, dx * dx + dy * dy + dz * dz);
                    float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.15 + 0.06));
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        lit += unity_LightColor[k].rgb * (atten[k] * (0.58 + 0.62 * coreWeight));
                    }
                #endif

                // Zero-dependency VRC Light Volumes v2/v3 + Unity Light Probes local radiance
                float3 localIrr = VRCSnow_SampleLocalSceneRadiance(worldPos);
                float3 vrclvDyn = VRCSnow_EvalVRCLV_DynamicLights(worldPos, V, 0.42, 6u);
                lit += localIrr * (0.40 + 0.42 * coreWeight) + vrclvDyn * (0.64 + 0.75 * coreWeight);

                // Soft sky/ambient hemisphere fill so night snow is never pitch black nor chalk-white
                half3 sh = max(half3(0.05, 0.07, 0.10), ShadeSH9(half4(N, 1.0)));
                return lit * _LightResponse + sh * 0.54;
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float snowRate = VRCSnow_GetIntensity(_FallbackSnow);
                float densMul  = VRCSnow_GetDensityMul(2.2);
                float qTier    = VRCSnow_GetQualityTier();
                float qScale   = (qTier < 0.5) ? 1.0 : ((qTier < 1.5) ? 0.62 : 0.34);

                // v1.7 Ultra-Dense Blizzard Scaling (72,000-flake Dual-Box Volume):
                // Light (~7.5k) -> Heavy (~50k) -> Extreme Blizzard (all 72,000 flakes active!)
                float blizzardSurge = smoothstep(0.70, 1.0, snowRate) * smoothstep(1.8, 4.2, densMul);
                float activeRatio = saturate(pow(max(0.0, snowRate), 0.82) * densMul * 0.36 * qScale);
                if (snowRate <= 0.005 || v.uv1.x > activeRatio)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 0.0);
                    return o;
                }

                // Dual-Shell Nested Volume Wrapping:
                // 56% of flakes pack tightly inside a dense near-field box (10.5 x 8.0 x 10.5m -> 3x face density!),
                // 44% fill an expansive mid/far blizzard envelope (24 x 14 x 24m) for endless snowy depth!
                bool isNearDenseBox = (frac(v.uv1.y * 19.37) < 0.56);
                float3 baseBox = max(_VolumeSize.xyz, float3(4.0, 4.0, 4.0));
                float3 boxSize = isNearDenseBox ? (baseBox * float3(0.72, 0.76, 0.72)) : (baseBox * float3(1.65, 1.32, 1.65));
                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                float turb     = VRCSnow_GetTurbulence(0.65);

                float speedMul = v.uv2.x;
                float phase0   = v.uv2.y;
                float spinRate = v.uv2.z;
                float rndSeed  = v.uv1.y;

                // Continuous camera-wrapped 3D snow field (zero CPU cost, infinite world coverage)
                float fallSpd = _FallSpeed * speedMul * lerp(0.78, 1.52, snowRate) * (1.0 + blizzardSurge * 0.25);
                float3 driftVel = float3(windVel.x * _WindInfluence, -fallSpd, windVel.z * _WindInfluence);
                float3 basePos = v.vertex.xyz * boxSize + driftVel * _Time.y;

                // Center the repeating box around the camera so snow wraps seamlessly in all directions
                float3 camPos = _WorldSpaceCameraPos.xyz;
                float3 relNorm = frac((basePos - camPos) / boxSize + 0.5) - 0.5;
                float3 centerWS = camPos + relNorm * boxSize;

                // Smooth fade near the outer 14% boundary of the repeating box so wrapping is completely invisible
                float3 edgeDist = 0.5 - abs(relNorm);
                float boxEdgeFade = saturate(min(edgeDist.x, min(edgeDist.y, edgeDist.z)) * 7.0);

                // Dual-frequency aerodynamic leaf-like flutter + 3D turbulent eddies
                float ph = _Time.y * _FlutterSpeed * (0.72 + 0.55 * speedMul) + phase0;
                float swayScale = _FlutterAmplitude * (0.55 + 0.65 * turb);
                centerWS.x += (sin(ph) * 0.68 + cos(ph * 1.63 + rndSeed * 6.283) * 0.32) * swayScale;
                centerWS.z += (cos(ph * 0.87 + rndSeed * 4.17) * 0.68 + sin(ph * 1.41 - phase0) * 0.32) * swayScale;
                centerWS.y += sin(ph * 0.53 + rndSeed * 9.13) * (swayScale * 0.25);

                float3 turbUVW = centerWS * _TurbulenceScale - float3(windVel.x, -1.2, windVel.z) * (_Time.y * 0.045);
                float3 tNoise = tex3Dlod(_VolumeNoise3D, float4(turbUVW, 0.0)).rgb * 2.0 - 1.0;
                centerWS += tNoise * (_TurbulenceStrength * (0.35 + 0.65 * turb) * boxEdgeFade);

                // Vertex-stage roof & custom 3D mask-box culling (zero pixel cost indoors!)
                float expMask = 1.0;
                if (_UseRoofOcclusion > 0.5)
                {
                    expMask = VRCSnow_SampleAirExposure(centerWS);
                    if (expMask <= 0.02)
                    {
                        o.pos = float4(0.0, 0.0, 0.0, 0.0);
                        return o;
                    }
                    // Soft fade as snowflake reaches the ground/rooftop surface so it never pops
                    float surfY = 0.0;
                    float hasSurf = VRCSnow_SampleOverheadSurfaceY(centerWS.xz, surfY);
                    if (hasSurf > 0.5)
                    {
                        float groundFade = smoothstep(surfY - 0.04, surfY + 0.22, centerWS.y);
                        expMask *= groundFade;
                        if (expMask <= 0.02)
                        {
                            o.pos = float4(0.0, 0.0, 0.0, 0.0);
                            return o;
                        }
                    }
                }

                // Dual-spectrum realistic winter flake distribution:
                // 64% dense fine powdery flecks (fills air volume naturally!) + 36% lush tumbling 3D cotton clumps!
                float eyeDist = length(centerWS - camPos);
                float distGrow = 1.0 + saturate(eyeDist * 0.075) * (_DistantSizeBoost + blizzardSurge * 0.25);
                float sizeSpec = (rndSeed < 0.64)
                    ? lerp(_FlakeSizeMin * 0.85, lerp(_FlakeSizeMin, _FlakeSizeMax, 0.48), rndSeed / 0.64)
                    : lerp(lerp(_FlakeSizeMin, _FlakeSizeMax, 0.54), _FlakeSizeMax * (1.18 + blizzardSurge * 0.18), (rndSeed - 0.64) / 0.36);
                float flakeSize = sizeSpec * distGrow * (isNearDenseBox ? 0.96 : 1.15);

                // Camera-aligned billboard basis + howling blizzard velocity motion stretch + gentle spin
                float3 camRight = UNITY_MATRIX_V[0].xyz;
                float3 camUp    = UNITY_MATRIX_V[1].xyz;

                float2 velProj = float2(dot(driftVel, camRight), dot(driftVel, camUp));
                float velProjLen = length(velProj);
                float stretchFactor = 1.0 + min(3.2, velProjLen * _MotionStretch * (1.0 + blizzardSurge * 0.75));

                float2 corner = v.uv0 - 0.5;
                float spinAng = _Time.y * spinRate * 1.45 + phase0;
                float sA, cA;
                sincos(spinAng, sA, cA);
                float2 rotCorner = float2(corner.x * cA - corner.y * sA, corner.x * sA + corner.y * cA);

                float3 localOffset;
                if (stretchFactor > 1.06 && velProjLen > 0.05)
                {
                    float2 vDir = velProj / velProjLen;
                    float2 vPerp = float2(-vDir.y, vDir.x);
                    float along = corner.y * flakeSize * stretchFactor;
                    float across = corner.x * flakeSize * lerp(1.0, 0.78, saturate((stretchFactor - 1.0) * 0.5));
                    float2 blended = vDir * along + vPerp * across;
                    localOffset = camRight * blended.x + camUp * blended.y;
                }
                else
                {
                    localOffset = (camRight * rotCorner.x + camUp * rotCorner.y) * flakeSize;
                }

                float3 wp = centerWS + localOffset;
                o.pos = UnityWorldToClipPos(wp);
                o.worldPos = wp;

                // Pick one of 8 variants from the 4x2 T_VRCSnow_FlakeAtlas (heavier storms bias slightly toward fluffy aggregates)
                float tileRaw = frac(rndSeed * 31.73 + v.uv1.x * 13.19);
                float tileIdx = floor(tileRaw * 8.0);
                float colIdx = fmod(tileIdx, 4.0);
                float rowIdx = floor(tileIdx * 0.25);
                float2 localUV = clamp(v.uv0, 0.008, 0.992);
                o.uv = float2((colIdx + localUV.x) * 0.25, (rowIdx + localUV.y) * 0.5);

                o.projPos = ComputeScreenPos(o.pos);
                o.projPos.z = max(0.01, -mul(UNITY_MATRIX_V, float4(wp, 1.0)).z);
                float nearFade = smoothstep(0.22, 0.22 + max(0.15, _NearClipFade), eyeDist);
                float densityFade = smoothstep(0.0, 0.14, activeRatio - v.uv1.x);
                o.meta = float4(eyeDist, boxEdgeFade * expMask * nearFade * densityFade, rndSeed, stretchFactor);

                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float fadeMask = i.meta.y;
                if (fadeMask <= 0.004)
                {
                    discard;
                }

                float eyeDist = i.meta.x;
                float rndSeed = i.meta.z;

                // Smooth near-camera DoF transition from sharp crystal to soft airy bokeh
                float bokehW = 1.0 - saturate((eyeDist - 0.35) / max(0.15, _FakeDoFDistance));
                bokehW = bokehW * bokehW;

                half4 sampFocus = tex2D(_FlakeAtlas, i.uv);
                half4 sampBokeh = tex2D(_BokehAtlas, i.uv);
                half4 flake = lerp(sampFocus, half4(sampBokeh.rgb, sampBokeh.a * 0.65), bokehW * 0.80);

                // 3D moving wind-gust squall modulation
                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                float3 gustUVW = i.worldPos * 0.055 - float3(windVel.x, -1.6, windVel.z) * (_Time.y * 0.035);
                float gustVal = tex3D(_VolumeNoise3D, gustUVW).g;
                float gustMod = lerp(1.0, smoothstep(0.10, 0.82, gustVal), _GustBreakup);

                // Soft scene depth intersection
                float sceneZ = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.projPos)));
                float depthSoft = saturate(_SoftParticleFade * (sceneZ - i.projPos.z));

                float perFlakeVar = lerp(0.68, 1.0, frac(rndSeed * 43.17));
                float alpha = flake.a * _TintColor.a * fadeMask * gustMod * depthSoft * perFlakeVar;
                if (alpha <= 0.004)
                {
                    discard;
                }

                // Reconstruct camera-space 3D crystalline normal for specular glint & wrap lighting
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.worldPos);
                float3 camRight = UNITY_MATRIX_V[0].xyz;
                float3 camUp    = UNITY_MATRIX_V[1].xyz;
                float2 nxy = flake.rg * 2.0 - 1.0;
                float nz = sqrt(saturate(1.0 - dot(nxy, nxy)));
                float3 N = normalize(camRight * nxy.x + camUp * nxy.y + V * nz);

                float3 skyTint = VRCSnow_GetSkyTint(float3(0.84, 0.90, 0.98));
                float sssBoost = VRCSnow_GetSubsurfaceBoost(1.25);
                half3 realLit = VRCSnow_EvalFlakeLighting(i.worldPos, N, V, flake.b);
                float litLuma = dot((float3)realLit, float3(0.299, 0.587, 0.114));
                float visLift = lerp(saturate(_ShadowVisibility), 1.0, smoothstep(0.12, 0.72, litLuma));
                alpha *= lerp(0.58, 1.0, visLift);

                // EasySnow-inspired 3D snow-clump top-lit / cool blue-grey underside depth shading!
                float clumpTop = saturate(N.y * 0.62 + 0.54);
                half3 clumpShade = lerp(half3(0.58, 0.66, 0.78), half3(1.05, 1.06, 1.08), (half)clumpTop);

                float glimmer = VRCSnow_SampleAerialGlimmer(_VolumeNoise3D, i.worldPos, rndSeed, 0.55, 1.35);
                float globalGlimmer = VRCSnow_GetGlimmerScale(1.0);
                half3 sparkle = (realLit * 0.55 + skyTint * 0.45) * (flake.b * glimmer * _GlimmerIntensity * globalGlimmer * 0.55);

                half3 bodyCol = ((realLit * 0.76 + skyTint * (0.26 + 0.12 * flake.b) * (0.50 + 0.28 * sssBoost) * (half)visLift) * clumpShade + sparkle) * _TintColor.rgb;
                bodyCol = min(bodyCol, half3(1.12, 1.15, 1.18));
                half4 finalCol = half4(bodyCol, saturate(alpha));
                UNITY_APPLY_FOG(i.fogCoord, finalCol);
                return finalCol;
            }
            ENDCG
        }
    }
}
