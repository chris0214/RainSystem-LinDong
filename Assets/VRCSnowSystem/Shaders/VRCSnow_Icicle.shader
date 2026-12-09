Shader "VRCSnow/Props/RefractiveIcicle"
{
    Properties
    {
        [NoScaleOffset] [Normal] _IceNormalTex ("Ice Surface Normal", 2D) = "bump" {}
        [NoScaleOffset] _IceMasksTex ("Ice Masks (R:Cracks G:Bubbles B:Ripples)", 2D) = "gray" {}

        _IceTint ("Clear Ice Tint", Color) = (0.95, 0.98, 1.0, 1.0)
        _DeepRimTint ("Rim Absorption Tint", Color) = (0.54, 0.68, 0.82, 1.0)
        _CoreFrostTint ("Bubble Core Tint", Color) = (0.96, 0.98, 1.0, 1.0)
        _SnowCollarTint ("Top Snow Collar Tint", Color) = (0.94, 0.96, 0.98, 1.0)
        _DetailTiling ("Flute & Ring Tiling", Range(0.5, 8.0)) = 2.8
        _DetailNormalScale ("Surface Normal Strength", Range(0.0, 1.5)) = 0.62

        _RefractionStrength ("Cylindrical Refraction", Range(0.0, 0.045)) = 0.026
        _IceDispersion ("Prism Dispersion", Range(0.0, 0.005)) = 0.0014
        _CoreCloudiness ("Internal Bubble Core", Range(0.0, 0.95)) = 0.22
        _SnowCollarStrength ("Top Snow Collar", Range(0.0, 1.0)) = 0.58
        _FresnelStrength ("Wet Rim Reflection", Range(0.0, 2.5)) = 1.25
        _SpecularStrength ("Wet Specular Glint", Range(0.0, 3.5)) = 1.60
        _SubsurfaceStrength ("Backlit Caustic Glow", Range(0.0, 2.0)) = 0.82
        _MaxGrabHDR ("GrabPass HDR Clamp", Range(1.0, 24.0)) = 8.0

        [ToggleUI] _LinkVRCSnowWeather ("Melt In Sunny Weather", Float) = 1.0
        [ToggleUI] _InvertUVY ("Invert UV.y (Third-Party Mesh)", Float) = 0.0
        _MinIcicleScale ("Minimum Scale", Range(0.0, 1.0)) = 0.25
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

        // =====================================================================
        // v1.2.2 Crystal-Clear Refractive Icicle Optics:
        //   - High-clarity cylindrical glass lensing (IOR 1.309) + horizontal freeze-ring ripples
        //   - High-contrast inner TIR dark-edge ring + razor-sharp outer mirror Fresnel rim
        //   - Soft top eave snow root blend (zero hard outline) + shaded-eave specular restraint
        //   - Blend Off + ZWrite On with clean melt clip (zero semi-transparent depth holes!)
        //   - Auto-detects UV1 per-icicle root (root.w > 0.5) with safe third-party mesh fallback
        //   - Mono / SPI / Double-Wide SPS safe, NaN-proof, night-scene safe, LIGHTPROBE_SH guarded.
        // =====================================================================
        Pass
        {
            Name "RefractiveIcicleForward"
            Tags { "LightMode" = "ForwardBase" }
            Cull Back
            ZWrite On
            Blend Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile _ LIGHTPROBE_SH
            #pragma multi_compile _ VERTEXLIGHT_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "Includes/VRCSnow_Common.cginc"

            UNITY_DECLARE_SCREENSPACE_TEXTURE(_VRCSnowIcicleGrab);
            float4 _VRCSnowIcicleGrab_TexelSize;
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
            float _InvertUVY;
            float _MinIcicleScale;
            float _FallbackFreeze;

            struct appdata
            {
                float4 vertex  : POSITION;
                float3 normal  : NORMAL;
                float4 tangent : TANGENT;
                float2 uv      : TEXCOORD0;
                float4 root    : TEXCOORD1; // xyz: per-icicle eave root, w: 1 if generated with valid UV1 root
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
                float4 meta         : TEXCOORD6; // x: freezeLvl, y: worldDropY (m), z: uvY (1=root,0=tip), w: hasRootUV1
                UNITY_FOG_COORDS(7)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            inline float3 SafeNormalize3(float3 v, float3 fallback)
            {
                float lenSq = dot(v, v);
                return (lenSq > 1e-10) ? (v * rsqrt(lenSq)) : fallback;
            }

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

            inline float3 IcicleBoxProject(float3 reflDir, float3 worldPos)
            {
                #if UNITY_SPECCUBE_BOX_PROJECTION
                if (unity_SpecCube0_ProbePosition.w > 0.0)
                {
                    float3 nrdir = SafeNormalize3(reflDir, float3(0.0, 1.0, 0.0));
                    float3 safeDir = nrdir + ((nrdir >= 0.0) ? 1e-5 : -1e-5);
                    float3 rbmax = (unity_SpecCube0_BoxMax.xyz - worldPos) / safeDir;
                    float3 rbmin = (unity_SpecCube0_BoxMin.xyz - worldPos) / safeDir;
                    float3 rbminmax = (nrdir >= 0.0) ? rbmax : rbmin;
                    float fa = max(min(min(rbminmax.x, rbminmax.y), rbminmax.z), 0.0);
                    return (worldPos + nrdir * fa) - unity_SpecCube0_ProbePosition.xyz;
                }
                #endif
                return reflDir;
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

                float uvY = (_InvertUVY > 0.5) ? (1.0 - v.uv.y) : v.uv.y;
                float worldScaleY = max(1e-4, length(float3(unity_ObjectToWorld._m01, unity_ObjectToWorld._m11, unity_ObjectToWorld._m21)));
                // Built-in generator writes w = 2.0 sentinel; D3D11/DX12 IA defaults missing w to 0.0 or 1.0 on 2D UV2!
                float hasRootUV1 = step(1.5, v.root.w);

                float4 localPos = v.vertex;
                float dropY = 0.0;
                if (hasRootUV1 > 0.5)
                {
                    // Built-in generated eave mesh: shrink cleanly toward per-icicle eave attachment root
                    float3 rel = localPos.xyz - v.root.xyz;
                    dropY = max(0.0, -rel.y) * worldScaleY;
                    float tipWeight = saturate(1.0 - uvY);
                    rel.y  *= meltScale;
                    rel.xz *= lerp(1.0, lerp(0.62, 1.0, meltScale), tipWeight);
                    localPos.xyz = v.root.xyz + rel;
                }
                else
                {
                    // Generic / third-party icicle mesh without UV1 root: continuous across y=0, never distorts X/Z!
                    if (localPos.y < 0.0)
                    {
                        localPos.y *= meltScale;
                    }
                    dropY = (1.0 - saturate(uvY)) * 0.45 * worldScaleY;
                }

                float3 wp = mul(unity_ObjectToWorld, localPos).xyz;
                o.pos = UnityWorldToClipPos(wp);
                o.grabPos = ComputeGrabScreenPos(o.pos);

                o.uv = v.uv;
                o.worldPosDist = float4(wp, distance(_WorldSpaceCameraPos.xyz, wp));
                o.meta = float4(freezeLvl, dropY, saturate(uvY), hasRootUV1);

                float3 nObj = SafeNormalize3(v.normal, float3(0.0, 0.0, 1.0));
                float3 tObj = v.tangent.xyz;
                if (dot(tObj, tObj) < 1e-6)
                {
                    tObj = (abs(nObj.y) < 0.99) ? cross(float3(0.0, 1.0, 0.0), nObj) : float3(1.0, 0.0, 0.0);
                }
                tObj = SafeNormalize3(tObj, float3(1.0, 0.0, 0.0));
                float tanSign = (abs(v.tangent.w) > 0.1) ? v.tangent.w : 1.0;

                float3 wn = SafeNormalize3(UnityObjectToWorldNormal(nObj), float3(0.0, 0.0, 1.0));
                float3 wtRaw = UnityObjectToWorldDir(tObj);
                float3 wt = SafeNormalize3(wtRaw - wn * dot(wn, wtRaw), (abs(wn.y) < 0.99) ? normalize(cross(float3(0.0, 1.0, 0.0), wn)) : float3(1.0, 0.0, 0.0));
                float3 wb = SafeNormalize3(cross(wn, wt) * (tanSign * unity_WorldTransformParams.w), float3(0.0, 1.0, 0.0));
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

                float meltVis = smoothstep(0.02, 0.16, max(i.meta.x, _MinIcicleScale));
                clip(meltVis - 0.01);

                float3 Nbase = SafeNormalize3(i.worldN, float3(0.0, 0.0, 1.0));
                float3 T = SafeNormalize3(i.worldT, float3(1.0, 0.0, 0.0));
                float3 B = SafeNormalize3(i.worldB, float3(0.0, 1.0, 0.0));
                float camDist = max(i.worldPosDist.w, 0.05);
                float3 V = SafeNormalize3(_WorldSpaceCameraPos.xyz - i.worldPosDist.xyz, Nbase);

                float dropY = i.meta.y;
                float uvY = i.meta.z;
                float hasRootUV1 = i.meta.w;

                // Soft 3.6cm top snow-root blend (with UV.y fallback for generic meshes) + zero hard sticker rim!
                float rootProximity = (hasRootUV1 > 0.5)
                    ? smoothstep(0.038, 0.004, dropY)
                    : smoothstep(0.84, 0.99, uvY);
                float snowCollar = rootProximity * _SnowCollarStrength;
                float rimMuteAtRoot = smoothstep(0.25, 0.85, rootProximity);

                // Vertical melt-flute normal + dual-axis large-world-safe horizontal drip-freeze rings
                float2 fluteUV = float2(i.uv.x * _DetailTiling * 1.45, i.uv.y * _DetailTiling * 0.48);
                half3 microTS = UnpackScaleNormal(tex2D(_IceNormalTex, fluteUV), _DetailNormalScale * (1.0 - snowCollar * 0.65));
                half4 iceMasks = tex2D(_IceMasksTex, fluteUV * float2(1.15, 0.85));

                float worldXZPhase = frac((i.worldPosDist.x * 1.19 + i.worldPosDist.z * 0.83) * 0.5) * 6.2831853;
                float ringPhase = frac(dropY * 14.6) * 6.2831853 + (float)iceMasks.r * 4.8 + worldXZPhase;
                float ringSlope = cos(ringPhase) * 0.14 * _DetailNormalScale * (1.0 - snowCollar);
                float3 N = SafeNormalize3(Nbase + T * microTS.x + B * (microTS.y + ringSlope), Nbase);

                // Anisotropic cylindrical glass-rod IOR 1.309 refraction (Mono / SPI / Double-Wide SPS exact aspect!)
                float3 viewN = mul((float3x3)UNITY_MATRIX_V, N);
                #if UNITY_UV_STARTS_AT_TOP
                    float grabYSign = -_ProjectionParams.x;
                #else
                    float grabYSign = _ProjectionParams.x;
                #endif
                float grabAspect = (_VRCSnowIcicleGrab_TexelSize.y > 1e-6)
                    ? (_VRCSnowIcicleGrab_TexelSize.x / _VRCSnowIcicleGrab_TexelSize.y)
                    : (_ScreenParams.y / max(_ScreenParams.x, 1.0));
                float2 stereoAspect = float2(grabAspect, 1.0);

                float distScale = saturate(2.5 / (0.50 + camDist * 0.28));
                float2 baseGrabUV = i.grabPos.xy / max(1e-5, i.grabPos.w);
                float2 refrDir = float2(-viewN.x * 1.45, -viewN.y * 0.62 * grabYSign) * distScale * stereoAspect;
                float2 refrOff = clamp(refrDir * _RefractionStrength, float2(-0.055, -0.055), float2(0.055, 0.055));
                float2 dispOff = refrDir * _IceDispersion;

                // Single sanitize pass over 3-channel refracted grab
                half rSample = UNITY_SAMPLE_SCREENSPACE_TEXTURE(_VRCSnowIcicleGrab, ClampIcicleGrabUV(baseGrabUV + refrOff + dispOff)).r;
                half gSample = UNITY_SAMPLE_SCREENSPACE_TEXTURE(_VRCSnowIcicleGrab, ClampIcicleGrabUV(baseGrabUV + refrOff)).g;
                half bSample = UNITY_SAMPLE_SCREENSPACE_TEXTURE(_VRCSnowIcicleGrab, ClampIcicleGrabUV(baseGrabUV + refrOff - dispOff)).b;
                half3 refrCol = SanitizeIcicleGrab(half3(rSample, gSample, bSample), _MaxGrabHDR);

                // Physical Cylindrical Glass Optics:
                //   - Crisp inner TIR contrast ring + subtle tip boost so slender tips stay readable against bright snow
                //   - Softly damped right at the top 2cm root so icicles melt seamlessly out of the roof snow eave!
                float ndv = saturate(dot(N, V));
                float rootMask = smoothstep(0.08, 0.85, uvY);
                float tipBoost = 1.0 - smoothstep(0.04, 0.28, uvY);

                float tirBand = smoothstep(0.06, 0.28, ndv) * (1.0 - smoothstep(0.28, 0.64, ndv)) * (1.0 - rimMuteAtRoot * 0.88);
                float outerFresnel = pow(1.0 - ndv, 4.4) * (1.0 - rimMuteAtRoot * 0.82);

                float bubbleFilament = smoothstep(0.32, 0.86, (float)iceMasks.g * 0.72 + (float)iceMasks.r * 0.28);
                float spineCore = pow(ndv, 2.6) * bubbleFilament * lerp(0.10, 0.78, rootMask);
                float milkyCore = saturate(spineCore * _CoreCloudiness * 0.56 + snowCollar * 0.82);

                half3 transmTint = lerp(_IceTint.rgb, _DeepRimTint.rgb, (half)(tirBand * (0.82 + tipBoost * 0.16) + outerFresnel * 0.28));
                float tirDarken = lerp(1.0, lerp(0.64, 0.50, tipBoost), tirBand);
                half3 clearBody = refrCol * transmTint * (half)tirDarken;

                // Clean box-projected reflection probe + guarded LIGHTPROBE_SH lighting (zero night-scene self-glow!)
                float3 Ldir = SafeNormalize3(_WorldSpaceLightPos0.xyz, float3(0.0, 1.0, 0.0));
                float3 Hdir = SafeNormalize3(Ldir + V, Nbase);
                float3 reflDir = IcicleBoxProject(reflect(-V, N), i.worldPosDist.xyz);

                #if defined(LIGHTPROBE_SH)
                    half3 sh = max(half3(0.01, 0.01, 0.01), ShadeSH9(half4(N, 1.0)));
                #else
                    half3 sh = max(half3(0.01, 0.01, 0.01), UNITY_LIGHTMODEL_AMBIENT.rgb);
                #endif

                half3 envCol = min(DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflDir, 0.18), unity_SpecCube0_HDR), half3(2.0, 2.0, 2.0));
                half3 skyRef = max(envCol, sh * 0.45h);

                // Softly attenuate direct sun highlights under shaded roof eaves
                float roofExp = VRCSnow_SampleBuildingRoofFast(i.worldPosDist.xyz + float3(0.0, 0.08, 0.0));
                float sunVis = lerp(0.35, 1.0, roofExp);

                float nVar = saturate(length(fwidth(N)) * 1.35);
                float specSharp  = pow(saturate(dot(N, Hdir)), lerp(220.0, 36.0, nVar)) * 1.85 * lerp(1.0, 0.38, nVar);
                float specRing   = pow(saturate(dot(N, Hdir)), 46.0) * (0.20 + 0.26 * saturate(abs(ringSlope) * 6.0));
                float causticBack = pow(saturate(dot(-V, Ldir) * 0.5 + 0.5), 3.4) * pow(ndv, 1.45);
                float edgeGlint   = pow(1.0 - ndv, 3.2) * (0.25 + 0.75 * saturate(dot(Nbase, Ldir) * 0.5 + 0.5)) * (1.0 - rimMuteAtRoot * 0.85);

                float wrapSun = saturate(dot(N, Ldir) * 0.45 + 0.55);
                half3 specSum = _LightColor0.rgb * (half)((specSharp + specRing) * _SpecularStrength * sunVis * (1.0 - snowCollar * 0.75));
                half3 coreBaseTint = lerp(_CoreFrostTint.rgb, _SnowCollarTint.rgb, (half)saturate(rootProximity * 1.25));
                half3 coreLit = coreBaseTint * (_LightColor0.rgb * (wrapSun * 0.62 * sunVis) + sh * 0.90);
                half3 causticGlow = lerp(_IceTint.rgb, half3(1.0, 1.0, 1.0), 0.55h) * (_LightColor0.rgb * (0.65 * sunVis) + skyRef * 0.35)
                                  * (half)((causticBack * 0.42 + edgeGlint * 0.20) * _SubsurfaceStrength * (1.0 - snowCollar * 0.65));

                #if defined(VERTEXLIGHT_ON)
                    float4 dx = unity_4LightPosX0 - i.worldPosDist.x;
                    float4 dy = unity_4LightPosY0 - i.worldPosDist.y;
                    float4 dz = unity_4LightPosZ0 - i.worldPosDist.z;
                    float4 distSq = max(0.15, dx * dx + dy * dy + dz * dz);
                    float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.15 + 0.08));
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        half3 lCol = unity_LightColor[k].rgb;
                        if (dot(lCol, lCol) > 1e-6h)
                        {
                            float3 Lk = SafeNormalize3(float3(dx[k], dy[k], dz[k]), Nbase);
                            float3 Hk = SafeNormalize3(Lk + V, Nbase);
                            float spk = pow(saturate(dot(N, Hk)), 120.0) * 1.40;
                            float bck = pow(saturate(dot(-V, Lk) * 0.5 + 0.5), 2.5) * 0.35;
                            specSum += lCol * (half)(atten[k] * (spk + bck));
                        }
                    }
                #endif

                // Compose crystal clear body -> subtle wispy core/top snow -> crisp outer wet mirror rim
                half3 col = lerp(clearBody, coreLit, (half)milkyCore);
                float reflMix = saturate(outerFresnel * 0.72 * _FresnelStrength);
                col = lerp(col, skyRef * lerp(_IceTint.rgb, half3(1.0, 1.0, 1.0), 0.55h), (half)reflMix);
                col += causticGlow + specSum + skyRef * (half)(outerFresnel * 0.16 * _FresnelStrength);

                // Apply scene fog to icicle body BEFORE blending with already-fogged rawBg (prevents double-fog ghosting on melt)
                half4 foggedIce = half4(col, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, foggedIce);
                col = foggedIce.rgb;

                // Clean melt transition against raw grab background (Blend Off -> zero semi-transparent ZWrite holes!)
                if (meltVis < 0.995)
                {
                    half3 rawBg = SanitizeIcicleGrab(UNITY_SAMPLE_SCREENSPACE_TEXTURE(_VRCSnowIcicleGrab, ClampIcicleGrabUV(baseGrabUV)).rgb, _MaxGrabHDR);
                    col = lerp(rawBg, col, (half)meltVis);
                }

                return half4(col, 1.0);
            }
            ENDCG
        }
    }
}
