Shader "VRCSnow/Particle/HeroSnowflake"
{
    Properties
    {
        [NoScaleOffset] _FlakeAtlas ("8-Variant Snowflake Atlas 4x2 (RG:Normal B:Core A:Alpha)", 2D) = "white" {}
        [NoScaleOffset] _BokehAtlas ("8-Variant Near Bokeh Atlas 4x2", 2D) = "white" {}
        [NoScaleOffset] _VolumeNoise3D ("3D Aerial Glimmer Volume", 3D) = "gray" {}

        _TintColor ("Hero Snowflake Tint & Opacity", Color) = (0.95, 0.97, 1.0, 0.88)
        _SubsurfaceColor ("Backlit Ice Subsurface Tint", Color) = (0.82, 0.89, 0.97, 1.0)
        _NearClipFade ("VR Eye Comfort Fade Distance (m)", Range(0.10, 1.2)) = 0.32
        _FakeDoFDistance ("Near Lens Bokeh DoF Distance (m)", Range(0.15, 32.0)) = 0.55
        _FarFadeDistance ("Max Hero Fade Distance (m)", Range(2.0, 48.0)) = 6.0
        _SoftParticleFade ("Soft Particle Depth InvFade", Range(0.2, 8.0)) = 2.8
        _LightResponse ("Sun & 4-Point-Light Response", Range(0.0, 3.0)) = 0.95
        _SubsurfaceStrength ("Backlight Ice Transmission", Range(0.0, 2.5)) = 0.55
        _GlimmerIntensity ("Crystal Facet Glimmer", Range(0.0, 3.0)) = 0.30
        [ToggleUI] _CrystalRowOnly ("Prefer Fine Powder Row (Top 4 Variants)", Float) = 0.0
        [ToggleUI] _UseRoofOcclusion ("Clip Under Roofs & Mask Zones", Float) = 1.0
        [ToggleUI] _GateBySnowfall ("Hide Automatically When Snowfall Stops", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+14"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "ForceNoShadowCasting" = "True"
        }

        Pass
        {
            Name "HeroSnowflakeForwardLit"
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
            float _NearClipFade;
            float _FakeDoFDistance;
            float _FarFadeDistance;
            float _SoftParticleFade;
            float _LightResponse;
            float _SubsurfaceStrength;
            float _GlimmerIntensity;
            float _CrystalRowOnly;
            float _UseRoofOcclusion;
            float _GateBySnowfall;

            struct appdata
            {
                float4 vertex   : POSITION;
                fixed4 color    : COLOR;
                float4 texcoord : TEXCOORD0; // xy: uv, z: StableRandom.x
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos      : SV_POSITION;
                fixed4 color    : COLOR;
                float2 uv       : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float4 projPos  : TEXCOORD2;
                float2 distRnd  : TEXCOORD3;
                UNITY_FOG_COORDS(4)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = UnityWorldToClipPos(wp);
                o.worldPos = wp;

                float rnd = v.texcoord.z;
                float colIdx = floor(frac(rnd * 19.73) * 4.0);
                float rowIdx = (_CrystalRowOnly > 0.5) ? 0.0 : floor(frac(rnd * 7.13) * 2.0);
                float2 localUV = clamp(v.texcoord.xy, 0.008, 0.992);
                o.uv = float2((colIdx + localUV.x) * 0.25, (rowIdx + localUV.y) * 0.5);

                o.color = v.color;
                o.projPos = ComputeScreenPos(o.pos);
                o.projPos.z = max(0.01, -mul(UNITY_MATRIX_V, float4(wp, 1.0)).z);
                o.distRnd = float2(o.projPos.z, rnd);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float weatherGate = (_GateBySnowfall > 0.5) ? saturate(VRCSnow_GetIntensity(0.8) * 6.0) : 1.0;
                if (weatherGate <= 0.01) discard;

                float eyeDist = i.distRnd.x;
                float rnd = i.distRnd.y;

                float bokehW = 1.0 - saturate((eyeDist - 0.30) / max(0.12, _FakeDoFDistance));
                bokehW *= bokehW;

                half4 sampFocus = tex2D(_FlakeAtlas, i.uv);
                half4 sampBokeh = tex2D(_BokehAtlas, i.uv);
                half4 flake = lerp(sampFocus, half4(sampBokeh.rgb, sampBokeh.a * 0.60), bokehW * 0.78);

                float nearFade = smoothstep(0.18, 0.18 + max(0.12, _NearClipFade), eyeDist);
                float farFade  = 1.0 - smoothstep(_FarFadeDistance * 0.55, _FarFadeDistance, eyeDist);
                float alpha = flake.a * i.color.a * _TintColor.a * nearFade * farFade * weatherGate;

                if (_UseRoofOcclusion > 0.5)
                {
                    alpha *= VRCSnow_SampleAirExposure(i.worldPos);
                }

                float sceneZ = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.projPos)));
                alpha *= saturate(_SoftParticleFade * (sceneZ - i.projPos.z));

                if (alpha <= 0.004) discard;

                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.worldPos);
                float3 camRight = UNITY_MATRIX_V[0].xyz;
                float3 camUp    = UNITY_MATRIX_V[1].xyz;
                float2 nxy = flake.rg * 2.0 - 1.0;
                float nz = sqrt(saturate(1.0 - dot(nxy, nxy)));
                float3 N = normalize(camRight * nxy.x + camUp * nxy.y + V * nz);

                float3 Ldir = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));
                float3 Hdir = normalize(Ldir + V);
                float spec = pow(saturate(dot(N, Hdir)), 28.0);
                float backMie = pow(saturate(dot(-V, Ldir)), 3.0);
                half3 lit = _LightColor0.rgb * (0.45 + 0.55 * saturate(dot(N, Ldir)) + spec * 0.95 * flake.b);
                lit += _SubsurfaceColor.rgb * (backMie * _SubsurfaceStrength * (0.45 + 0.55 * flake.b));

                #if defined(VERTEXLIGHT_ON)
                    float4 dx = unity_4LightPosX0 - i.worldPos.x;
                    float4 dy = unity_4LightPosY0 - i.worldPos.y;
                    float4 dz = unity_4LightPosZ0 - i.worldPos.z;
                    float4 distSq = max(0.06, dx * dx + dy * dy + dz * dz);
                    float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.1 + 0.05));
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        lit += unity_LightColor[k].rgb * (atten[k] * (0.65 + 0.75 * flake.b));
                    }
                #endif

                // Zero-dependency VRC Light Volumes v2/v3 + Unity Light Probes local radiance
                float3 localIrr = VRCSnow_SampleLocalSceneRadiance(i.worldPos);
                float3 vrclvDyn = VRCSnow_EvalVRCLV_DynamicLights(i.worldPos, V, 0.42, 6u);
                lit += localIrr * (0.40 + 0.42 * flake.b) + vrclvDyn * (0.65 + 0.78 * flake.b);

                float3 skyTint = VRCSnow_GetSkyTint(float3(0.84, 0.90, 0.98));
                float glimmer = VRCSnow_SampleAerialGlimmer(_VolumeNoise3D, i.worldPos, rnd, 0.72, 1.55);
                float gScale = VRCSnow_GetGlimmerScale(1.0);
                half3 sh = max(half3(0.08, 0.10, 0.14), ShadeSH9(half4(N, 1.0)));

                // EasySnow-inspired 3D puffy clump top-lit / cool-shadow underside depth!
                float clumpTop = saturate(N.y * 0.65 + 0.52);
                half3 clumpShade = lerp(half3(0.56, 0.64, 0.77), half3(1.05, 1.06, 1.08), (half)clumpTop);

                half3 col = ((lit * _LightResponse * 0.72 + sh * 0.55 + skyTint * 0.24) * clumpShade + skyTint * (glimmer * flake.b * _GlimmerIntensity * gScale * 0.32))
                          * _TintColor.rgb * i.color.rgb;
                col = min(col, half3(1.12, 1.15, 1.18));
                half4 finalCol = half4(col, saturate(alpha));
                UNITY_APPLY_FOG(i.fogCoord, finalCol);
                return finalCol;
            }
            ENDCG
        }
    }
}
