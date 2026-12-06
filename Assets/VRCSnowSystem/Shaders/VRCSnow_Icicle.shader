Shader "VRCSnow/Props/RefractiveIcicle"
{
    Properties
    {
        [NoScaleOffset] [Normal] _IceNormalTex ("Frozen Ice Flute & Ripple Normal", 2D) = "bump" {}
        [NoScaleOffset] _IceMasksTex ("Ice Masks (R:Cracks G:MilkyBubbles B:Ripples)", 2D) = "gray" {}

        _IceTint ("Clear Glacial Ice Tint", Color) = (0.76, 0.90, 1.0, 1.0)
        _DeepRimTint ("Beer-Lambert Glacial Rim Absorption", Color) = (0.34, 0.54, 0.74, 1.0)
        _CoreFrostTint ("Milky Trapped-Bubble Core Color", Color) = (0.92, 0.96, 1.0, 1.0)
        _SnowCollarTint ("Top Eave Snow-Slush Collar Color", Color) = (0.87, 0.90, 0.95, 1.0)
        _DetailTiling ("Vertical Melt-Flute Tiling", Range(0.5, 8.0)) = 2.6
        _DetailNormalScale ("Ice Flute Normal Strength", Range(0.0, 1.5)) = 0.58

        _RefractionStrength ("Stabilized IOR 1.31 Refraction", Range(0.0, 0.045)) = 0.018
        _IceDispersion ("Subtle Glacial Prism Dispersion", Range(0.0, 0.005)) = 0.0012
        _CoreCloudiness ("Milky Frozen-Bubble Spine Translucency", Range(0.0, 0.95)) = 0.46
        _SnowCollarStrength ("Top Eave Snow-Melt Collar Blend", Range(0.0, 1.0)) = 0.68
        _FresnelStrength ("Wet-Ice Mirror Rim Reflection", Range(0.0, 2.5)) = 1.48
        _SpecularStrength ("Sun & Lamp Melt-Ring Glint", Range(0.0, 3.5)) = 1.85
        _SubsurfaceStrength ("Sky Backlit Translucent Glow", Range(0.0, 2.0)) = 0.95
        _MaxGrabHDR ("GrabPass HDR / NaN Safety Clamp", Range(1.0, 24.0)) = 8.0

        [Toggle] _LinkVRCSnowWeather ("Melt & Shrink Automatically in Sunny Weather", Float) = 1.0
        _MinIcicleScale ("Minimum Clear-Weather Scale", Range(0.0, 1.0)) = 0.25
        _FallbackFreeze ("Preview Freeze Level", Range(0.0, 1.0)) = 0.88
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+20"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
            "DisableBatching" = "True"
        }

        GrabPass
        {
            "_VRCSnowIcicleGrab"
        }

        // Single-Pass ForwardBase ONLY (ZERO ForwardAdd + GrabPass MSAA state conflict!)
        Pass
        {
            Name "RefractiveIcicleForward"
            Tags { "LightMode" = "ForwardBase" }
            Cull Back
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha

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

            UNITY_DECLARE_SCREENSPACE_TEXTURE(_VRCSnowIcicleGrab);
            sampler2D _IceNormalTex;
            sampler2D _IceMasksTex;

            fixed4 _IceTint;
            fixed4 _DeepRimTint;
            fixed4 _CoreFrostTint;
            fixed4 _SnowCollarTint;
            float _DetailTiling;
            float _DetailNormalScale;

            float _RefractionStrength;
            float _IceDispersion;
            float _CoreCloudiness;
            float _SnowCollarStrength;
            float _FresnelStrength;
            float _SpecularStrength;
            float _SubsurfaceStrength;
            float _MaxGrabHDR;

            float _LinkVRCSnowWeather;
            float _MinIcicleScale;
            float _FallbackFreeze;

            struct appdata
            {
                float4 vertex  : POSITION;
                float3 normal  : NORMAL;
                float4 tangent : TANGENT;
                float2 uv      : TEXCOORD0;
                float3 root    : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos          : SV_POSITION;
                float2 uv           : TEXCOORD0;
                float4 grabPos      : TEXCOORD1;
                float4 worldPosDist : TEXCOORD2;
                float3 worldN       : TEXCOORD3;
                float3 worldT       : TEXCOORD4;
                float3 worldB       : TEXCOORD5;
                float2 meta         : TEXCOORD6; // x: freezeLvl, y: localDropY (meters below eave root)
                UNITY_FOG_COORDS(7)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            inline float2 ClampIcicleGrabUV(float2 uv)
            {
            #if defined(UNITY_SINGLE_PASS_STEREO)
                float4 so = unity_StereoScaleOffset[unity_StereoEyeIndex];
                return clamp(uv, so.zw + 0.002 * so.xy, so.zw + 0.998 * so.xy);
            #else
                return clamp(uv, 0.002, 0.998);
            #endif
            }

            inline half3 SanitizeIcicleGrab(half3 c, float maxHDR)
            {
                uint3 bits = asuint(float3(c)) & 0x7FFFFFFFu;
                float3 safe = float3(
                    (bits.x < 0x7F800000u) ? (float)c.x : 0.0,
                    (bits.y < 0x7F800000u) ? (float)c.y : 0.0,
                    (bits.z < 0x7F800000u) ? (float)c.z : 0.0);
                return (half3)clamp(safe, float3(0.0, 0.0, 0.0), maxHDR.xxx);
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float freezeLvl = (_LinkVRCSnowWeather > 0.5)
                    ? max(VRCSnow_GetAccumulation(_FallbackFreeze), VRCSnow_GetIntensity(_FallbackFreeze) * 0.85)
                    : _FallbackFreeze;
                float meltScale = lerp(_MinIcicleScale, 1.0, smoothstep(0.08, 0.72, freezeLvl));

                // Smoothly shrink length & taper tips strictly toward each vertex's own eave root (v.root in TEXCOORD1)
                // -> ZERO horizontal drift toward eave midpoint on wide/curved/sloped eave curtains!
                float4 localPos = v.vertex;
                float3 rel = localPos.xyz - v.root;
                float dropY = max(0.0, -rel.y);
                float tipWeight = saturate(1.0 - v.uv.y);
                rel.y  *= meltScale;
                rel.xz *= lerp(1.0, lerp(0.62, 1.0, meltScale), tipWeight);
                localPos.xyz = v.root + rel;

                float3 wp = mul(unity_ObjectToWorld, localPos).xyz;
                o.pos = UnityWorldToClipPos(wp);
                o.grabPos = ComputeGrabScreenPos(o.pos);

                o.uv = v.uv;
                o.worldPosDist = float4(wp, distance(_WorldSpaceCameraPos.xyz, wp));
                o.meta = float2(freezeLvl, dropY);

                float3 nObj = (dot(v.normal, v.normal) > 1e-6) ? normalize(v.normal) : float3(0.0, 0.0, 1.0);
                float3 tObj = v.tangent.xyz;
                if (dot(tObj, tObj) < 1e-6)
                {
                    tObj = (abs(nObj.y) < 0.99) ? cross(float3(0.0, 1.0, 0.0), nObj) : float3(1.0, 0.0, 0.0);
                }
                tObj = normalize(tObj);
                float tanSign = (abs(v.tangent.w) > 0.1) ? v.tangent.w : 1.0;

                float3 wn = UnityObjectToWorldNormal(nObj);
                float3 wt = normalize(UnityObjectToWorldDir(tObj));
                float3 wb = normalize(cross(wn, wt) * (tanSign * unity_WorldTransformParams.w));
                o.worldN = wn;
                o.worldT = wt;
                o.worldB = wb;

                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float3 Nbase = normalize(i.worldN);
                float3 T = normalize(i.worldT);
                float3 B = normalize(i.worldB);
                float camDist = max(i.worldPosDist.w, 0.05);
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.worldPosDist.xyz);

                // Vertically stretched melt-water channel striations + trapped internal air-bubble streaks!
                float2 fluteUV = float2(i.uv.x * _DetailTiling * 1.55, i.uv.y * _DetailTiling * 0.42);
                half3 microTS = UnpackScaleNormal(tex2D(_IceNormalTex, fluteUV), _DetailNormalScale);
                half4 iceMasks = tex2D(_IceMasksTex, fluteUV * float2(1.10, 0.78));

                float3 N = normalize(Nbase + T * microTS.x + B * microTS.y);

                // Distance-stabilized cylindrical IOR 1.31 glass-lens refraction
                float3 viewN = mul((float3x3)UNITY_MATRIX_V, N);
                #if UNITY_UV_STARTS_AT_TOP
                    float grabYSign = -_ProjectionParams.x;
                #else
                    float grabYSign = _ProjectionParams.x;
                #endif
                // Bug 3 Fix: Exact VR Single-Pass Instanced Stereo aspect scaling (prevents 2x horizontal refraction stretch in VR!)
                float screenAspect = _ScreenParams.y / max(_ScreenParams.x, 1.0);
                float2 stereoAspect = float2(screenAspect, 1.0);
                #if defined(UNITY_SINGLE_PASS_STEREO)
                    stereoAspect.x *= unity_StereoScaleOffset[unity_StereoEyeIndex].x;
                #endif

                float distScale = saturate(2.4 / (0.55 + camDist * 0.30));
                float2 baseGrabUV = i.grabPos.xy / max(1e-5, i.grabPos.w);
                float2 refrDir = float2(-viewN.x, -viewN.y * grabYSign) * distScale * stereoAspect;
                float2 refrOff = refrDir * _RefractionStrength;
                float2 dispOff = refrDir * _IceDispersion;

                half3 refrCol;
                refrCol.r = SanitizeIcicleGrab(UNITY_SAMPLE_SCREENSPACE_TEXTURE(_VRCSnowIcicleGrab, ClampIcicleGrabUV(baseGrabUV + refrOff + dispOff)).rgb, _MaxGrabHDR).r;
                refrCol.g = SanitizeIcicleGrab(UNITY_SAMPLE_SCREENSPACE_TEXTURE(_VRCSnowIcicleGrab, ClampIcicleGrabUV(baseGrabUV + refrOff)).rgb, _MaxGrabHDR).g;
                refrCol.b = SanitizeIcicleGrab(UNITY_SAMPLE_SCREENSPACE_TEXTURE(_VRCSnowIcicleGrab, ClampIcicleGrabUV(baseGrabUV + refrOff - dispOff)).rgb, _MaxGrabHDR).b;

                // Photographic Icicle Rim-vs-Core Optical Contrast:
                //   - Outer cylindrical rim refracts deep glacial cyan-blue (Beer-Lambert internal path length!),
                //     carving crisp 3D sculptural ice silhouettes even against white snow or grey winter fog!
                //   - Inner spine holds milky trapped air-bubble streaks (`milkyCore`), clearest near tips!
                //   - Top 14cm melts organically into the overhanging white roof-snow lip (`snowCollar`)!
                float dropY = i.meta.y;
                float rootMask = smoothstep(0.05, 0.88, i.uv.y);
                float snowCollar = smoothstep(0.14, 0.012, dropY) * _SnowCollarStrength;
                float ndv = saturate(dot(N, V));
                float edgeBand = pow(1.0 - ndv, 1.85) * (1.0 - snowCollar * 0.85);
                float spineMask = pow(ndv, 1.35);

                float bubbleStriation = saturate(0.32 + 0.68 * (float)iceMasks.g + 0.25 * (float)iceMasks.r);
                float milkyCore = saturate((bubbleStriation * lerp(0.35, 0.92, rootMask) * lerp(0.45, 1.15, spineMask)) * _CoreCloudiness + snowCollar * 0.72);

                // Beer-Lambert optical transmission tint (deep cool glacial edge vs sparkling clear center!)
                half3 transmTint = lerp(_IceTint.rgb, _DeepRimTint.rgb, (half)(edgeBand * 0.82));
                half3 clearBody = refrCol * transmTint * lerp(1.0h, 0.74h, (half)(edgeBand * 0.72));

                // Physical lighting: winter sky SH + directional sun + glossy Reflection Probe + backlit SSS!
                float3 Ldir = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));
                float3 Hdir = normalize(Ldir + V);
                float fresnel = 0.04 + 0.96 * pow(1.0 - ndv, 3.8);

                half3 sh = max(half3(0.24, 0.30, 0.38), ShadeSH9(half4(N, 1.0)));
                half3 skyRef = (half3)VRCSnow_GetSkyTint(float3(0.84, 0.91, 0.99));
                half3 envCol = min(DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflect(-V, N), 0.35), unity_SpecCube0_HDR), half3(1.8, 1.8, 1.8));
                half3 rimEnv = lerp(skyRef, envCol, 0.55h);

                // Smooth Toksvig AA wet-ice specular highlights along horizontal melt rings
                float nVar = saturate(length(fwidth(N)) * 1.35);
                float specSharp = pow(saturate(dot(N, Hdir)), lerp(140.0, 26.0, nVar)) * 1.65 * lerp(1.0, 0.40, nVar);
                float specBroad = pow(saturate(dot(N, Hdir)), 22.0) * 0.34;
                float wrapSun = saturate(dot(N, Ldir) * 0.48 + 0.52);
                float backLit = pow(saturate(dot(-V, Ldir) * 0.5 + 0.5), 2.0) * 0.65 + (1.0 - ndv) * 0.38;

                half3 specSum = _LightColor0.rgb * ((specSharp + specBroad) * _SpecularStrength * (1.0 - snowCollar * 0.70));
                half3 coreBaseTint = lerp(_CoreFrostTint.rgb, _SnowCollarTint.rgb, (half)snowCollar);
                half3 coreLit = coreBaseTint * (_LightColor0.rgb * (wrapSun * 0.60) + sh * 0.88);
                half3 sssGlow = lerp(_IceTint.rgb, _CoreFrostTint.rgb, 0.45h) * (_LightColor0.rgb * 0.52 + skyRef * 0.56)
                              * (half)(backLit * _SubsurfaceStrength * 0.34 * (1.0 - snowCollar * 0.55));

                #if defined(VERTEXLIGHT_ON)
                    float4 dx = unity_4LightPosX0 - i.worldPosDist.x;
                    float4 dy = unity_4LightPosY0 - i.worldPosDist.y;
                    float4 dz = unity_4LightPosZ0 - i.worldPosDist.z;
                    float4 distSq = max(0.15, dx * dx + dy * dy + dz * dz);
                    float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.15 + 0.08));
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        float3 Lk = normalize(float3(dx[k], dy[k], dz[k]));
                        float3 Hk = normalize(Lk + V);
                        float spk = pow(saturate(dot(N, Hk)), lerp(84.0, 22.0, nVar)) * 1.10 * lerp(1.0, 0.38, nVar);
                        specSum += unity_LightColor[k].rgb * (atten[k] * spk * _SpecularStrength);
                        coreLit += coreBaseTint * unity_LightColor[k].rgb * (atten[k] * 0.34);
                    }
                #endif

                half3 col = lerp(clearBody, coreLit, (half)milkyCore);
                col += rimEnv * (half)(fresnel * _FresnelStrength * 0.52 * (1.0 - snowCollar * 0.65))
                     + sssGlow
                     + min(specSum, half3(2.0, 2.1, 2.3));

                float alpha = smoothstep(0.02, 0.16, max(i.meta.x, _MinIcicleScale));
                clip(alpha - 0.004);
                half4 finalCol = half4(col, alpha);
                UNITY_APPLY_FOG(i.fogCoord, finalCol);
                return finalCol;
            }
            ENDCG
        }
    }
}
