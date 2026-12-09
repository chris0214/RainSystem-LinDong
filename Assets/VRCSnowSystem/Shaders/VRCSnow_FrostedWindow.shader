Shader "VRCSnow/Props/FrostedWindow"
{
    Properties
    {
        [NoScaleOffset] _IceMasksTex ("Ice Masks (R:Thickness G:FineCrust B:MicroBeads A:Sparkle)", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _IceNormalTex ("Ice Surface Normal", 2D) = "bump" {}

        _IceTiling ("Texture Scale", Range(0.25, 3.0)) = 0.85
        _IceDetailScale ("Detail Scale", Range(1.0, 6.0)) = 2.60
        _IceParallaxDepth ("Ice Slab Depth", Range(0.0, 0.08)) = 0.016

        _GlassTint ("Clear Glass Tint", Color) = (1.0, 1.0, 1.0, 1.0)
        _IceDeepTint ("Clear Ice Tint", Color) = (0.96, 0.98, 1.0, 1.0)
        _FrostColor ("Frost Crust Color", Color) = (0.97, 0.98, 0.99, 1.0)

        _FrostAmount ("Ice Coverage", Range(0.0, 1.25)) = 0.62
        _MinFrostBase ("Minimum Weather Floor", Range(0.0, 0.95)) = 0.25
        _IceVariation ("Uneven Patchiness (0=Full, 1=Patchy Clear)", Range(0.0, 1.0)) = 0.88
        _EdgeFrostBias ("Frame Edge Ice Bias", Range(0.0, 1.0)) = 0.58
        [ToggleUI] _UsePaneUVEdge ("Use 0..1 Pane Frame UV", Float) = 1.0
        _CrustDetail ("Ice Grain Relief", Range(0.0, 2.0)) = 1.05
        _BeadStrength ("Frozen Micro-Beads", Range(0.0, 2.0)) = 0.72
        _NormalStrength ("Refraction Normal Strength", Range(0.0, 1.8)) = 0.92

        _RefractionStrength ("Ice Refraction", Range(0.0, 0.045)) = 0.020
        _BlurStrength ("Frost Blur Radius", Range(0.0, 0.022)) = 0.0052
        _IceDispersion ("Subtle Prism Dispersion", Range(0.0, 0.003)) = 0.0003
        _FrostOpacity ("Frost Opacity (Low=Transparent Ice)", Range(0.0, 1.0)) = 0.24
        _BacklitTranslucency ("Backlit Ice Glow", Range(0.0, 1.5)) = 0.24
        _GlassReflection ("Glass & Ice Reflection", Range(0.0, 1.5)) = 0.36
        _FresnelStrength ("Grazing Rim", Range(0.0, 1.5)) = 0.22
        _SparkleStrength ("Ice Highlights", Range(0.0, 2.0)) = 0.72
        _MaxGrabHDR ("GrabPass HDR Clamp", Range(1.0, 24.0)) = 6.0

        _RandomSeed ("Pattern Seed", Range(0.0, 100.0)) = 13.7
        [ToggleUI] _LinkVRCSnowWeather ("Sync With VRCSnow Weather", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+50"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
            "DisableBatching" = "True"
        }

        GrabPass
        {
            "_VRCSnowWindowGrab"
        }

        // =====================================================================
        // v1.2.2 Natural Crystal-Clear & Uneven Crystalline Frozen Window Glass:
        //   - Wide razor-sharp clear neutral glass pockets + uneven jagged creeping
        //     crystalline ice from cold window edges & organic patches.
        //   - Fine crystalline micro-refraction & soft frosty scatter (no wavy plastic
        //     shower-door sheen, no artificial blue wash, no night-scene self-glow).
        //   - Large-world float32 safe (±50km integer hash + anchor wrapping),
        //     Mono / SPI / Double-Wide SPS stereo safe, NaN-proof, LIGHTPROBE_SH safe.
        // =====================================================================
        Pass
        {
            Name "HDFrozenIceWindow"
            Tags { "LightMode" = "ForwardBase" }
            Cull Off
            ZWrite Off
            ZTest LEqual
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

            UNITY_DECLARE_SCREENSPACE_TEXTURE(_VRCSnowWindowGrab);
            float4 _VRCSnowWindowGrab_TexelSize;
            sampler2D _IceMasksTex;
            sampler2D _IceNormalTex;

            float _IceTiling;
            float _IceDetailScale;
            float _IceParallaxDepth;

            fixed4 _GlassTint;
            fixed4 _IceDeepTint;
            fixed4 _FrostColor;

            float _FrostAmount;
            float _MinFrostBase;
            float _IceVariation;
            float _EdgeFrostBias;
            float _UsePaneUVEdge;
            float _CrustDetail;
            float _BeadStrength;
            float _NormalStrength;

            float _RefractionStrength;
            float _BlurStrength;
            float _IceDispersion;
            float _FrostOpacity;
            float _BacklitTranslucency;
            float _GlassReflection;
            float _FresnelStrength;
            float _SparkleStrength;
            float _MaxGrabHDR;
            float _RandomSeed;
            float _LinkVRCSnowWeather;

            struct appdata
            {
                float4 vertex  : POSITION;
                float3 normal  : NORMAL;
                float4 tangent : TANGENT;
                float2 uv      : TEXCOORD0;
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
                float3 relWorld     : TEXCOORD6;
                UNITY_FOG_COORDS(7)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            inline float3 SafeNormalize3(float3 v, float3 fallback)
            {
                float lenSq = dot(v, v);
                return (lenSq > 1e-10) ? (v * rsqrt(lenSq)) : fallback;
            }

            inline float2 ClampStereoGrabUV(float2 uv)
            {
            #if defined(UNITY_SINGLE_PASS_STEREO)
                float4 so = unity_StereoScaleOffset[unity_StereoEyeIndex];
                float2 minB = so.zw + 0.0025 * so.xy;
                float2 maxB = so.zw + 0.9975 * so.xy;
                return clamp(uv, minB, maxB);
            #else
                return clamp(uv, 0.0025, 0.9975);
            #endif
            }

            inline half3 FetchSafeGrab(float2 uv)
            {
                half3 c = UNITY_SAMPLE_SCREENSPACE_TEXTURE(_VRCSnowWindowGrab, ClampStereoGrabUV(uv)).rgb;
                uint3 bits = asuint(float3(c)) & 0x7FFFFFFFu;
                float3 safe = float3(
                    (bits.x < 0x7F800000u) ? (float)c.x : 0.0,
                    (bits.y < 0x7F800000u) ? (float)c.y : 0.0,
                    (bits.z < 0x7F800000u) ? (float)c.z : 0.0);
                return (half3)clamp(safe, float3(0.0, 0.0, 0.0), _MaxGrabHDR.xxx);
            }

            // Integer bit-mix hash: exact precision at arbitrary world coordinates (±100 km)
            inline float IceHash21(float2 p)
            {
                int2 ip = int2(floor(p));
                uint2 u = asuint(ip);
                uint h = u.x * 1664525u + u.y * 1013904223u + 374761393u;
                h = (h ^ (h >> 13u)) * 1274126177u;
                return (float)((h ^ (h >> 16u)) & 0x00FFFFFFu) * (1.0 / 16777216.0);
            }

            inline float IceValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = IceHash21(i);
                float b = IceHash21(i + float2(1.0, 0.0));
                float c = IceHash21(i + float2(0.0, 1.0));
                float d = IceHash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // Domain-warped organic 3-octave FBM with 256-unit periodic wrap (zero large-world drift)
            inline float EvalOrganicIceField(float2 p)
            {
                p = p - 256.0 * floor(p * (1.0 / 256.0));
                float2 warp = float2(
                    IceValueNoise(p * 1.40 + float2(4.1, 1.7)),
                    IceValueNoise(p * 1.40 + float2(9.2, 6.3))) - 0.5;
                float2 q = p + warp * 0.78;
                float n = IceValueNoise(q * 1.55) * 0.50
                        + IceValueNoise(q * 3.60 + float2(5.2, 1.3)) * 0.30
                        + IceValueNoise(q * 8.20 + float2(1.9, 8.4)) * 0.20;
                return n;
            }

            inline float3 IceBoxProject(float3 reflDir, float3 worldPos)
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

                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = UnityWorldToClipPos(wp);
                o.grabPos = ComputeGrabScreenPos(o.pos);

                o.uv = v.uv;
                o.worldPosDist = float4(wp, distance(_WorldSpaceCameraPos.xyz, wp));

                float3 nObj = SafeNormalize3(v.normal, float3(0.0, 0.0, -1.0));
                float3 tObj = v.tangent.xyz;
                if (dot(tObj, tObj) < 1e-6)
                {
                    tObj = (abs(nObj.y) < 0.99) ? cross(float3(0.0, 1.0, 0.0), nObj) : float3(1.0, 0.0, 0.0);
                }
                tObj = SafeNormalize3(tObj, float3(1.0, 0.0, 0.0));
                float tanSign = (abs(v.tangent.w) > 0.1) ? v.tangent.w : 1.0;

                float3 wn = SafeNormalize3(UnityObjectToWorldNormal(nObj), float3(0.0, 0.0, -1.0));
                float3 wtRaw = UnityObjectToWorldDir(tObj);
                // Gram-Schmidt orthogonalization prevents skewed/non-uniform scale NaN tangents
                float3 wt = SafeNormalize3(wtRaw - wn * dot(wn, wtRaw), (abs(wn.y) < 0.99) ? normalize(cross(float3(0.0, 1.0, 0.0), wn)) : float3(1.0, 0.0, 0.0));
                float3 wb = SafeNormalize3(cross(wn, wt) * (tanSign * unity_WorldTransformParams.w), float3(0.0, 1.0, 0.0));
                o.worldN = wn;
                o.worldT = wt;
                o.worldB = wb;

                // Wrap object origin in 64m chunks BEFORE adding local rotated offset:
                // preserves full 23-bit mantissa precision at ±50km AND eliminates 64m seams on curved glass!
                float3 objOrigin = float3(unity_ObjectToWorld._m03, unity_ObjectToWorld._m13, unity_ObjectToWorld._m23);
                float3 originMod = objOrigin - floor(objOrigin * (1.0 / 64.0)) * 64.0;
                o.relWorld = originMod + mul((float3x3)unity_ObjectToWorld, v.vertex.xyz);

                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i, float facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float weatherFreeze = (_LinkVRCSnowWeather > 0.5)
                    ? lerp(_MinFrostBase, 1.0, max(VRCSnow_GetAccumulation(0.84), VRCSnow_GetIntensity(0.75) * 0.72))
                    : 1.0;
                float freezeLevel = saturate(_FrostAmount * weatherFreeze);

                float3 Nbase = SafeNormalize3(i.worldN, float3(0.0, 0.0, -1.0)) * ((facing < 0.0) ? -1.0 : 1.0);
                float3 T = SafeNormalize3(i.worldT, float3(1.0, 0.0, 0.0));
                float3 B = SafeNormalize3(i.worldB, float3(0.0, 1.0, 0.0));
                float camDist = max(i.worldPosDist.w, 0.05);
                float3 V = SafeNormalize3(_WorldSpaceCameraPos.xyz - i.worldPosDist.xyz, Nbase);
                float absNdotV = saturate(abs(dot(Nbase, V)));

                // 1. Large-World-Safe Multi-Scale World-Space Ice Coordinates + Optional Cold Frame Bias
                float2 worldPlane = float2(dot(i.relWorld, T), dot(i.relWorld, B));
                float2 seedOff    = float2(_RandomSeed * 0.137, _RandomSeed * 0.219);
                float2 iceUV      = worldPlane * _IceTiling + seedOff;
                float2 macroUV    = iceUV * 0.36 + float2(0.19, 0.61);

                // Rotated 37-deg secondary ultra-HD crystalline detail UV
                float2 detBase  = iceUV * _IceDetailScale + float2(0.41, 0.73);
                float2 detailUV = float2(detBase.x * 0.7986 - detBase.y * 0.6018, detBase.x * 0.6018 + detBase.y * 0.7986);

                // Subtle 2-layer ice slab Snell parallax (IOR 1.31 -> 0.763)
                float3 viewTS = float3(dot(V, T), dot(V, B), max(0.28, absNdotV));
                float2 snellShift = -(viewTS.xy / viewTS.z) * (_IceParallaxDepth * _IceTiling * 0.763);
                float parallaxOn = saturate(_IceParallaxDepth * 28.0);

                half4 macroMasks = tex2D(_IceMasksTex, macroUV);
                half4 topMasks   = tex2D(_IceMasksTex, iceUV);
                half4 detMasks   = tex2D(_IceMasksTex, detailUV);
                half4 innerMasks = tex2D(_IceMasksTex, iceUV + snellShift);

                // Pane frame proximity: gracefully wraps out-of-range tiled/UDIM UVs & can be disabled via _UsePaneUVEdge
                float edgeX = 0.5;
                float edgeY = 0.5;
                float edgeProx = 0.0;
                float cornerProx = 0.0;
                if (_UsePaneUVEdge > 0.5)
                {
                    float2 paneUV = (any(i.uv < -0.001) || any(i.uv > 1.001)) ? frac(i.uv) : saturate(i.uv);
                    edgeX = min(paneUV.x, 1.0 - paneUV.x);
                    edgeY = min(paneUV.y, 1.0 - paneUV.y);
                    // Compact cold-frame border (0.24 UV) leaves generous crystal-clear center view!
                    edgeProx   = 1.0 - smoothstep(0.0, 0.24, min(edgeX, edgeY));
                    cornerProx = (1.0 - smoothstep(0.0, 0.32, edgeX)) * (1.0 - smoothstep(0.0, 0.32, edgeY));
                }

                // High-contrast organic ice field + subtle analytical shoreline bevel slope
                float2 patchCoord = worldPlane * (1.05 * _IceTiling) + seedOff * 2.3;
                float fbmCenter = EvalOrganicIceField(patchCoord);
                float fbmRight  = EvalOrganicIceField(patchCoord + float2(0.04, 0.0));
                float fbmUp     = EvalOrganicIceField(patchCoord + float2(0.0, 0.04));
                float2 macroBevelGrad = float2(fbmCenter - fbmRight, fbmCenter - fbmUp) * 5.2;

                float organicFine  = saturate((float)topMasks.g * 0.52 + (float)detMasks.g * 0.48);
                float organicBeads = saturate((float)topMasks.b * 0.55 + (float)detMasks.b * 0.45);
                float microSpark   = saturate((float)topMasks.a * 0.55 + (float)detMasks.a * 0.45);

                // Jagged creeping ice field: crisp clear center + organic frozen crust from cold edges & mid-pane patches
                float macroBlotch = saturate(fbmCenter * 0.66 + (float)macroMasks.r * 0.14 + organicFine * 0.28 - 0.06);
                float frameCold = saturate(edgeProx * (0.36 + 0.85 * fbmCenter) + cornerProx * 0.44);
                float unevenField = lerp(macroBlotch, saturate(macroBlotch * 0.64 + frameCold * 0.64), saturate(_EdgeFrostBias));

                float varAmt = saturate(_IceVariation);
                float cutCenter = lerp(0.0, saturate(0.95 - freezeLevel * 0.54), varAmt);
                float jaggedField = unevenField + (organicFine - 0.5) * 0.18 + (organicBeads - 0.5) * 0.08;
                float glazeCover = lerp(
                    freezeLevel,
                    smoothstep(cutCenter - 0.045, cutCenter + 0.060, jaggedField) * saturate(freezeLevel * 1.18),
                    varAmt);
                float rimeCover = lerp(
                    freezeLevel * saturate(0.45 + 0.55 * organicFine),
                    smoothstep(cutCenter + 0.06, cutCenter + 0.30, jaggedField + (float)topMasks.r * 0.14) * freezeLevel,
                    varAmt);

                // Crisp frozen-crust shoreline rim where bare clear glass meets uneven creeping ice
                float shoreMask = saturate(glazeCover * (1.0 - glazeCover) * 4.4) * varAmt;

                float innerThick = (float)innerMasks.r;
                float iceThickness = saturate(glazeCover * lerp(0.42, 1.0, saturate(fbmCenter * 0.48 + (float)topMasks.r * 0.30 + innerThick * 0.22)));
                float fineCrust = saturate(organicFine * _CrustDetail * glazeCover);
                float microBeads = saturate(organicBeads * _BeadStrength * glazeCover);

                // Crystalline micro-faceted normals (de-emphasized low-freq waves -> zero plastic shower-door look!)
                float normMask = saturate(glazeCover * 1.05 + shoreMask * 0.45);
                half3 macroN_raw = UnpackScaleNormal(tex2D(_IceNormalTex, macroUV), _NormalStrength * 0.30 * normMask);
                half3 topN_raw   = UnpackScaleNormal(tex2D(_IceNormalTex, iceUV),   _NormalStrength * 0.95 * normMask);
                float detailFade = 1.0 - smoothstep(3.0, 11.0, camDist);
                half3 detN_raw   = UnpackScaleNormal(tex2D(_IceNormalTex, detailUV), _NormalStrength * 0.92 * _CrustDetail * normMask * detailFade);
                float2 detN_rot  = float2(detN_raw.x * 0.7986 + detN_raw.y * 0.6018, -detN_raw.x * 0.6018 + detN_raw.y * 0.7986);
                half3 innerN_raw = UnpackScaleNormal(tex2D(_IceNormalTex, iceUV + snellShift), _NormalStrength * 0.36 * normMask * parallaxOn);

                float2 shoreBevelXY = clamp(macroBevelGrad, float2(-0.85, -0.85), float2(0.85, 0.85)) * (_NormalStrength * (0.42 * shoreMask + 0.07 * iceThickness));
                float2 smoothSlopeXY = macroN_raw.xy * 0.22 + topN_raw.xy * 0.72 + innerN_raw.xy * 0.22 + detN_rot * (0.45 + 0.28 * _BeadStrength) + shoreBevelXY;
                float2 crispSlopeXY  = macroN_raw.xy * 0.16 + topN_raw.xy * 0.80 + innerN_raw.xy * 0.18 + detN_rot * (0.85 + 0.42 * iceThickness) + shoreBevelXY * 1.10;

                // Clamp slope magnitude so grazing angles never flip normals into the back hemisphere
                float smoothLen = length(smoothSlopeXY);
                if (smoothLen > 1.10) smoothSlopeXY *= (1.10 / smoothLen);
                float crispLen = length(crispSlopeXY);
                if (crispLen > 1.25) crispSlopeXY *= (1.25 / crispLen);

                float3 N_topIce  = SafeNormalize3(Nbase + T * smoothSlopeXY.x + B * smoothSlopeXY.y, Nbase);
                float3 N_crystal = SafeNormalize3(Nbase + T * crispSlopeXY.x  + B * crispSlopeXY.y,  Nbase);

                // Keep shading normal in front hemisphere at extreme grazing angles
                float topNdotVRaw = dot(N_topIce, V);
                if (topNdotVRaw < 0.05)
                {
                    N_topIce = SafeNormalize3(lerp(N_topIce, Nbase, saturate((0.05 - topNdotVRaw) * 3.0)), Nbase);
                }
                float topNdotV = saturate(dot(N_topIce, V));

                // 2. Crisp Crystalline Ice Refraction + Soft Frost Scatter (bare glass = 0.0 distortion & 0.0 blur!)
                float2 refrEdgeGuard = (_UsePaneUVEdge > 0.5)
                    ? float2(lerp(0.28, 1.0, smoothstep(0.0, 0.018, edgeX)), lerp(0.28, 1.0, smoothstep(0.0, 0.018, edgeY)))
                    : float2(1.0, 1.0);
                float seamGuard = min(refrEdgeGuard.x, refrEdgeGuard.y);

                float2 baseGrabUV = i.grabPos.xy / max(1e-5, i.grabPos.w);
                // Exact isotropic aspect across Mono, Single-Pass Instanced (Texture2DArray), and Double-Wide SPS
                float grabAspect = (_VRCSnowWindowGrab_TexelSize.y > 1e-6)
                    ? (_VRCSnowWindowGrab_TexelSize.x / _VRCSnowWindowGrab_TexelSize.y)
                    : (_ScreenParams.y / max(_ScreenParams.x, 1.0));
                float2 stereoAspect = float2(grabAspect, 1.0);

                #if UNITY_UV_STARTS_AT_TOP
                    float grabYSign = -_ProjectionParams.x;
                #else
                    float grabYSign = _ProjectionParams.x;
                #endif

                float distScale = saturate(2.5 / (0.50 + camDist * 0.24));
                float3 refrDeltaW = (T * (smoothSlopeXY.x * refrEdgeGuard.x) + B * (smoothSlopeXY.y * refrEdgeGuard.y))
                                  * saturate(glazeCover * (0.78 + 0.48 * iceThickness) + shoreMask * 0.52);
                float2 refrView = mul((float3x3)UNITY_MATRIX_V, refrDeltaW).xy;
                float2 refrDir = -refrView * (_RefractionStrength * distScale);
                refrDir.y *= grabYSign;
                float2 refrOffset = clamp(refrDir * stereoAspect, float2(-0.048, -0.048), float2(0.048, 0.048)) * refrEdgeGuard;
                float2 centerUV = baseGrabUV + refrOffset;

                // Bare glass stays 100% razor-sharp; icy crust gets subtle frosty micro-scatter, thickest rime gets soft bokeh
                float blurWeight = saturate(glazeCover * 0.34 + rimeCover * (0.52 + 0.34 * fineCrust));
                float2 effBlurR = (_BlurStrength * blurWeight * lerp(0.55, 1.0, distScale)).xx;

                half3 bgCol;
                UNITY_BRANCH
                if (effBlurR.x <= 0.0002)
                {
                    bgCol = FetchSafeGrab(centerUV);
                }
                else
                {
                    float2 r    = effBlurR * stereoAspect;
                    float2 rIn  = r * 0.42;
                    float2 rMid = r * 0.72;

                    half3 sum = FetchSafeGrab(centerUV) * 0.16h;
                    sum += FetchSafeGrab(centerUV + float2( rIn.x,  0.0))     * 0.095h;
                    sum += FetchSafeGrab(centerUV + float2(-rIn.x,  0.0))     * 0.095h;
                    sum += FetchSafeGrab(centerUV + float2( 0.0,    rIn.y))   * 0.095h;
                    sum += FetchSafeGrab(centerUV + float2( 0.0,   -rIn.y))   * 0.095h;
                    sum += FetchSafeGrab(centerUV + float2( rMid.x,  rMid.y)) * 0.070h;
                    sum += FetchSafeGrab(centerUV + float2(-rMid.x,  rMid.y)) * 0.070h;
                    sum += FetchSafeGrab(centerUV + float2( rMid.x, -rMid.y)) * 0.070h;
                    sum += FetchSafeGrab(centerUV + float2(-rMid.x, -rMid.y)) * 0.070h;
                    sum += FetchSafeGrab(centerUV + float2( r.x,    0.0))     * 0.045h;
                    sum += FetchSafeGrab(centerUV + float2(-r.x,    0.0))     * 0.045h;
                    sum += FetchSafeGrab(centerUV + float2( 0.0,    r.y))     * 0.045h;
                    sum += FetchSafeGrab(centerUV + float2( 0.0,   -r.y))     * 0.045h;
                    bgCol = sum;
                }

                // Zero-slope-safe isotropic chromatic dispersion (preserves exact stereoAspect in all directions)
                float2 refrUnit = refrOffset / max(stereoAspect, float2(1e-4, 1e-4));
                float refrUnitLen = length(refrUnit);
                if (_IceDispersion > 0.0001 && seamGuard > 0.25 && glazeCover > 0.05 && refrUnitLen > 1e-5)
                {
                    float2 dispVec = (refrUnit / refrUnitLen) * stereoAspect * saturate(refrUnitLen * 35.0) * (_IceDispersion * glazeCover * distScale * seamGuard);
                    half rDisp = FetchSafeGrab(centerUV + dispVec).r;
                    half bDisp = FetchSafeGrab(centerUV - dispVec).b;
                    bgCol.r = lerp(bgCol.r, rDisp, 0.35h);
                    bgCol.b = lerp(bgCol.b, bDisp, 0.35h);
                }

                // 3. Neutral Crystal-Clear Optical Transmission + Subtle Crystalline Frost Crust
                float3 Ldir = SafeNormalize3(_WorldSpaceLightPos0.xyz, float3(0.0, 1.0, 0.0));
                float3 Htop = SafeNormalize3(Ldir + V, Nbase);

                float opticalDepth = saturate(iceThickness * 0.65 + shoreMask * 0.24);
                half3 crystalTint = lerp(_GlassTint.rgb, _IceDeepTint.rgb, (half)(opticalDepth * 0.45));
                float slopeMag = saturate(length(smoothSlopeXY) * 0.42);
                // Gentle micro-bevel contrast (0.11 max -> crisp relief with ZERO dirty grey smudges!)
                float bevelContrast = saturate(slopeMag * glazeCover * 0.72 + shoreMask * 0.40);
                half3 transCol = bgCol * crystalTint * (half)(1.0 - bevelContrast * 0.11);

                // Strictly LIGHTPROBE_SH-guarded neutral ambient (0.01 dark-scene floor -> zero night glow!)
                #if defined(LIGHTPROBE_SH)
                    half3 sh = max(half3(0.01, 0.01, 0.01), ShadeSH9(half4(N_crystal, 1.0)));
                #else
                    half3 sh = max(half3(0.01, 0.01, 0.01), UNITY_LIGHTMODEL_AMBIENT.rgb);
                #endif
                float wrapSun = saturate(dot(N_crystal, Ldir) * 0.50 + 0.50);
                half3 iceLight = _LightColor0.rgb * (wrapSun * 0.65) + sh * 0.85;
                half3 warmPointSpec = half3(0.0, 0.0, 0.0);

                #if defined(VERTEXLIGHT_ON)
                    float4 dx = unity_4LightPosX0 - i.worldPosDist.x;
                    float4 dy = unity_4LightPosY0 - i.worldPosDist.y;
                    float4 dz = unity_4LightPosZ0 - i.worldPosDist.z;
                    float4 distSq = max(0.28, dx * dx + dy * dy + dz * dz);
                    float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.10 + 0.08));
                    half3 ptWarm = half3(0.0, 0.0, 0.0);
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        half3 lCol = unity_LightColor[k].rgb;
                        if (dot(lCol, lCol) > 1e-6h)
                        {
                            float3 ptDir = SafeNormalize3(float3(dx[k], dy[k], dz[k]), Nbase);
                            float3 ptH = SafeNormalize3(ptDir + V, Nbase);
                            float ptGrainSpec = pow(saturate(dot(N_crystal, ptH)), 64.0) * (0.14 + fineCrust * 0.48 + microBeads * 0.42 + shoreMask * 0.30);
                            warmPointSpec += lCol * (half)(atten[k] * ptGrainSpec);
                            ptWarm += lCol * (half)(atten[k] * 0.28);
                        }
                    }
                    iceLight += min(ptWarm, half3(0.65, 0.58, 0.50));
                    warmPointSpec = min(warmPointSpec, half3(0.90, 0.76, 0.60));
                #endif

                half3 clampedLight = min(iceLight, half3(1.25, 1.25, 1.28));

                // Localized neutral-white crystalline frost veil on creeping crust & frame corners
                float frostDensity = saturate(rimeCover * (0.48 + 0.52 * fineCrust) + glazeCover * fineCrust * 0.22 + shoreMask * 0.16);
                float frostVeil = saturate(1.0 - exp(-frostDensity * (_FrostOpacity * 2.55))) * 0.72;
                float microReliefShade = lerp(0.88, 1.16, saturate(organicFine * 0.60 + organicBeads * 0.40));
                half3 frostBody = _FrostColor.rgb * clampedLight * (half)microReliefShade;

                half3 innerParallaxGlow = _FrostColor.rgb * clampedLight
                                        * (half)((innerThick * rimeCover * 0.12) * parallaxOn * saturate(_IceParallaxDepth * 14.0));
                float mieForward = pow(saturate(dot(-V, Ldir) * 0.5 + 0.5), 2.2) * 0.50 + 0.50;
                half3 backlitIce = (bgCol * 0.80h + _FrostColor.rgb * clampedLight * 0.20h)
                                 * (half)(mieForward * _BacklitTranslucency * (rimeCover * 0.20 + shoreMask * 0.14 + microBeads * 0.12));

                half3 col = lerp(transCol, frostBody, (half)frostVeil) + innerParallaxGlow + backlitIce;

                // 4. Clean Dielectric Reflection (crisp on bare glass, rougher crystalline matte on frosted ice!)
                float3 reflDir = IceBoxProject(reflect(-V, N_topIce), i.worldPosDist.xyz);
                float reflMip = lerp(0.15, 3.00, saturate(glazeCover * 0.58 + rimeCover * 0.42));
                half3 envCol = min(DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflDir, reflMip), unity_SpecCube0_HDR), half3(1.5, 1.5, 1.5));
                float iceFresnel = 0.032 + 0.46 * pow(1.0 - topNdotV, 4.6);
                col = lerp(col, envCol, (half)saturate(iceFresnel * _GlassReflection));

                // Crystalline micro-facet highlights (replaces glossy plastic waves with sparkling fine ice grains!)
                float nVarCry = saturate(length(fwidth(N_crystal)) * 1.60);

                float bareGlassSpec = pow(saturate(dot(Nbase, Htop)), 260.0) * (1.0 - glazeCover) * 0.28;
                float fineGrainSpec = pow(saturate(dot(N_crystal, Htop)), lerp(88.0,  26.0, nVarCry)) * (fineCrust * 0.52 + microBeads * 0.54 + shoreMask * 0.42) * lerp(1.0, 0.34, nVarCry);
                float microPinpoint = pow(saturate(dot(N_crystal, Htop)), lerp(280.0, 44.0, nVarCry)) * (0.20 + microSpark * 1.35) * glazeCover * lerp(1.0, 0.24, nVarCry);

                float rimFresnel = pow(1.0 - absNdotV, 4.2);
                half3 litRimBase = _FrostColor.rgb * (clampedLight * 0.65h + envCol * 0.35h);
                col += litRimBase * (half)(rimFresnel * _FresnelStrength * (0.10 + 0.26 * glazeCover));
                col += _LightColor0.rgb * (half)((bareGlassSpec + fineGrainSpec * 0.55 + microPinpoint * 0.85) * _SparkleStrength);
                col += warmPointSpec * (half)(_SparkleStrength * 0.85);

                half4 finalCol = half4(col, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, finalCol);
                return finalCol;
            }
            ENDCG
        }
    }
}
