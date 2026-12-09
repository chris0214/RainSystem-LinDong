Shader "VRCSnow/Atmosphere/DriftingSnow"
{
    Properties
    {
        [NoScaleOffset] _DriftCloudTex ("Seamless Wind-Whipped Spindrift Cloud (R:Plume G:Wisps B:Core A:Env)", 2D) = "white" {}
        [NoScaleOffset] _VolumeNoise3D ("3D Squall Turbulence Volume", 3D) = "gray" {}

        _TintColor ("Drifting Snow Tint & Opacity", Color) = (0.90, 0.94, 1.0, 0.42)
        _SubsurfaceColor ("Backlit Drift Ice Tint", Color) = (0.76, 0.88, 1.0, 1.0)
        _GridSize ("Ground Drift Coverage Span (m)", Float) = 28.0
        _DriftHeightMin ("Min Plume Height Above Ground (m)", Range(0.05, 1.2)) = 0.35
        _DriftHeightMax ("Max Plume Height Above Ground (m)", Range(0.3, 3.0)) = 1.25
        _DriftWidth ("Plume Horizontal Width (m)", Range(1.0, 8.0)) = 3.8
        _DriftScrollSpeed ("Wind Spindrift Scroll Speed", Range(0.1, 4.0)) = 0.85
        _CloudContrast ("Drift Cloud Contrast", Range(0.4, 2.5)) = 1.15
        _CameraFadeDist ("Near Camera Fade Distance (m)", Range(0.5, 6.0)) = 2.4
        _SoftDepthFade ("Geometry Depth Soft Blend", Range(0.1, 4.0)) = 0.85
        _LightResponse ("Sun & 4-Point-Light Response", Range(0.0, 3.0)) = 1.10
        _EmissiveLift ("Art-Direct Subtle Glow Lift", Range(0.0, 0.5)) = 0.04
        [ToggleUI] _UseRoofOcclusion ("Snap to Exposed Outdoor Surfaces Only", Float) = 1.0
        _FallbackDrift ("Editor Preview Drift Intensity", Range(0.0, 1.0)) = 0.48
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+6"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "ForceNoShadowCasting" = "True"
        }

        Pass
        {
            Name "DriftingSnowForwardLit"
            Tags { "LightMode" = "ForwardBase" }
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            Cull Off
            ZWrite Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile _ VERTEXLIGHT_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "Includes/VRCSnow_Common.cginc"

            sampler2D _DriftCloudTex;
            sampler3D _VolumeNoise3D;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            float4 _TintColor;
            float4 _SubsurfaceColor;
            float _GridSize;
            float _DriftHeightMin;
            float _DriftHeightMax;
            float _DriftWidth;
            float _DriftScrollSpeed;
            float _CloudContrast;
            float _CameraFadeDist;
            float _SoftDepthFade;
            float _LightResponse;
            float _EmissiveLift;
            float _UseRoofOcclusion;
            float _FallbackDrift;

            // Baked into Mesh_VRCSnow_DriftGrid.asset:
            // vertex.xyz: normalized XZ seed in [0,1)^2 (z = height seed [0,1))
            // uv0.xy:     quad corner UV (0..1)
            // uv1.xy:     x = normalized plume index [0,1), y = random phase/scale seed
            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv0    : TEXCOORD0;
                float2 uv1    : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos      : SV_POSITION;
                float2 uv       : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float4 projPos  : TEXCOORD2;
                float3 meta     : TEXCOORD3; // x: fadeMask, y: rndSeed, z: eyeDist
                UNITY_FOG_COORDS(4)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float driftAmt = VRCSnow_GetDriftIntensity(_FallbackDrift);
                float qTier    = VRCSnow_GetQualityTier();
                float qScale   = (qTier < 0.5) ? 1.0 : ((qTier < 1.5) ? 0.65 : 0.0);
                float activeRatio = saturate(driftAmt * qScale);

                if (activeRatio <= 0.01 || v.uv1.x > activeRatio)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 0.0);
                    return o;
                }

                float span = max(8.0, _GridSize);
                float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
                float windMag = length(windVel.xz);
                float2 windDir = (windMag > 0.05) ? (windVel.xz / windMag) : float2(0.85, 0.52);

                // Continuously glide snow drift plumes downwind and wrap seamlessly around observer XZ
                float2 baseXZ = v.vertex.xy * span + windVel.xz * (_Time.y * 0.42 * _DriftScrollSpeed);
                float2 camXZ  = _WorldSpaceCameraPos.xz;
                float2 relXZ  = frac((baseXZ - camXZ) / span + 0.5) - 0.5;
                float2 plumeXZ = camXZ + relXZ * span;

                float edgeFade = saturate((0.5 - max(abs(relXZ.x), abs(relXZ.y))) * 5.5);

                // Snap plume base onto the exposed outdoor terrain / plaza / rooftop via Overhead Depth Map!
                float baseY = _WorldSpaceCameraPos.y - 1.55;
                float occMask = 1.0;
                if (_UseRoofOcclusion > 0.5)
                {
                    if (_UdonVRCSnow_OccOrigin.w > 1e-5)
                    {
                        float surfY = 0.0;
                        float validHit = VRCSnow_SampleOverheadSurfaceY(plumeXZ, surfY);
                        if (validHit < 0.5)
                        {
                            o.pos = float4(0.0, 0.0, 0.0, 0.0);
                            return o;
                        }
                        baseY = surfY;
                    }
                    occMask = VRCSnow_SampleCustomMaskBoxes(float3(plumeXZ.x, baseY + 0.35, plumeXZ.y), 0.5);
                    if (occMask <= 0.02)
                    {
                        o.pos = float4(0.0, 0.0, 0.0, 0.0);
                        return o;
                    }
                }

                float rnd = v.uv1.y;
                float hPlume = lerp(_DriftHeightMin, _DriftHeightMax, v.vertex.z) * lerp(0.75, 1.25, driftAmt);
                float wPlume = _DriftWidth * lerp(0.72, 1.32, rnd);

                // Upright wind-aligned camera-soft ribbon billboard hugging the ground surface
                float3 camRight = UNITY_MATRIX_V[0].xyz;
                float3 horizRight = normalize(float3(camRight.x, 0.0, camRight.z) + float3(1e-4, 0.0, 0.0));
                float3 windRight = normalize(float3(windDir.x, 0.0, windDir.y));
                float3 axisX = normalize(lerp(horizRight, windRight, 0.45));

                float3 worldCenter = float3(plumeXZ.x, baseY + hPlume * 0.42, plumeXZ.y);
                float3 wp = worldCenter
                          + axisX * ((v.uv0.x - 0.5) * wPlume)
                          + float3(0.0, (v.uv0.y - 0.38) * hPlume, 0.0);

                float eyeDist = length(wp - _WorldSpaceCameraPos.xyz);
                float camFade = smoothstep(_CameraFadeDist * 0.45, max(_CameraFadeDist, 0.6), eyeDist);
                float densFade = smoothstep(0.0, 0.18, activeRatio - v.uv1.x);

                o.pos = UnityWorldToClipPos(wp);
                o.worldPos = wp;
                o.uv = v.uv0;
                o.projPos = ComputeScreenPos(o.pos);
                o.projPos.z = max(0.01, -mul(UNITY_MATRIX_V, float4(wp, 1.0)).z);
                o.meta = float3(edgeFade * occMask * camFade * densFade * driftAmt, rnd, eyeDist);

                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float fadeMask = i.meta.x;
                if (fadeMask <= 0.004) discard;

                float rnd = i.meta.y;

                // Soft elliptical plume envelope (completely eliminates quad corners)
                float2 centered = (i.uv - float2(0.5, 0.48)) * float2(2.0, 2.05);
                float r2 = dot(centered, centered);
                float quadEnv = saturate(1.0 - r2);
                quadEnv *= quadEnv;
                if (quadEnv <= 0.004) discard;

                // Dual-layer counter-scrolling spindrift wisps (UE Motion_4WayChaos equivalent!)
                float t = _Time.y * _DriftScrollSpeed * 0.22;
                float2 uvA = i.uv * float2(1.15, 0.85) + float2(-t * 1.15 + rnd * 3.7, t * 0.18 + rnd * 1.9);
                float2 uvB = i.uv * float2(1.75, 1.20) + float2(-t * 1.65 - rnd * 2.3, -t * 0.24 + rnd * 5.1);

                half4 cA = tex2D(_DriftCloudTex, uvA);
                half4 cB = tex2D(_DriftCloudTex, uvB);
                float rawCloud = saturate((cA.r * 0.58 + cB.g * 0.42) * cA.a * 1.35);
                rawCloud = saturate(pow(rawCloud, 1.0 / max(0.25, _CloudContrast)));

                // Soft scene depth intersection (EasySnow Geometry Fading Distance!)
                float sceneZ = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.projPos)));
                float depthSoft = saturate(_SoftDepthFade * (sceneZ - i.projPos.z));

                float alpha = rawCloud * quadEnv * fadeMask * depthSoft * _TintColor.a;
                if (alpha <= 0.004) discard;

                // Soft snow-smoke lighting (directional wrap + Mie + 4 point lights)
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.worldPos);
                float3 Ldir = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));
                float backMie = pow(saturate(dot(-V, Ldir)), 2.5);
                half3 lit = _LightColor0.rgb * (0.42 + backMie * 0.45) + _SubsurfaceColor.rgb * (backMie * 0.28);

                #if defined(VERTEXLIGHT_ON)
                    float4 dx = unity_4LightPosX0 - i.worldPos.x;
                    float4 dy = unity_4LightPosY0 - i.worldPos.y;
                    float4 dz = unity_4LightPosZ0 - i.worldPos.z;
                    float4 distSq = max(0.6, dx * dx + dy * dy + dz * dz);
                    float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.35 + 0.10));
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        lit += unity_LightColor[k].rgb * (atten[k] * 0.55);
                    }
                #endif

                float3 skyTint = VRCSnow_GetSkyTint(float3(0.84, 0.90, 0.98));
                half3 sh = max(half3(0.10, 0.12, 0.16), ShadeSH9(half4(0.0, 1.0, 0.0, 1.0)));
                half3 col = (lit * _LightResponse * 0.62 + sh * 0.52 + skyTint * (0.18 + _EmissiveLift)) * _TintColor.rgb;

                half4 finalCol = half4(col, saturate(alpha));
                UNITY_APPLY_FOG(i.fogCoord, finalCol);
                return finalCol;
            }
            ENDCG
        }
    }
}
