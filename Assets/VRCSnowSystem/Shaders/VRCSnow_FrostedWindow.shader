Shader "VRCSnow/Props/FrostedWindow"
{
    Properties
    {
        [NoScaleOffset] _IceMasksTex ("2048px HD Frozen Ice Masks (R:Thickness G:FineCrust B:MicroBeads A:Sparkle)", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _IceNormalTex ("2048px HD Frozen Ice Surface Normal", 2D) = "bump" {}

        _IceTiling ("Ice Texture Scale (World Tiling)", Range(0.25, 3.0)) = 0.85
        _IceDetailScale ("Ultra-Fine HD Ice Grain Scale", Range(1.0, 6.0)) = 2.35
        _IceParallaxDepth ("Frozen Ice Slab Depth Parallax", Range(0.0, 0.08)) = 0.024

        _GlassTint ("Clear Ice Transmission Tint", Color) = (0.95, 0.99, 1.0, 1.0)
        _IceDeepTint ("Cold Glacial Ice Depth Tint", Color) = (0.76, 0.90, 0.99, 1.0)
        _FrostColor ("Crisp Frozen Ice Crust Tint", Color) = (0.94, 0.98, 1.0, 1.0)

        _FrostAmount ("Overall Ice Intensity (0=Clear Glass, 1=Full Ice)", Range(0.0, 1.25)) = 0.90
        _MinFrostBase ("Minimum Winter Ice Floor", Range(0.0, 0.95)) = 0.58
        _IceVariation ("Clear-to-Frosted Natural Variation (0=Uniform)", Range(0.0, 1.0)) = 0.45
        _CrustDetail ("HD Fine Ice Crystal Grain Relief", Range(0.0, 2.0)) = 0.88
        _BeadStrength ("Frozen Micro-Condensation Beads", Range(0.0, 2.0)) = 0.65
        _NormalStrength ("Frozen Ice Surface Relief", Range(0.0, 1.8)) = 0.82

        _RefractionStrength ("Frozen Ice Optical Refraction", Range(0.0, 0.040)) = 0.0135
        _BlurStrength ("Deterministic 13-Tap Frosted Ice Bokeh", Range(0.0, 0.022)) = 0.0062
        _IceDispersion ("Optional Subtle Prism Dispersion (0=Clean)", Range(0.0, 0.003)) = 0.0
        _FrostOpacity ("Frosted Ice Milkiness (Low=Crystal Clear)", Range(0.0, 1.0)) = 0.16
        _BacklitTranslucency ("Backlit Winter Ice Glow", Range(0.0, 1.5)) = 0.42
        _GlassReflection ("Glossy Frozen Ice Reflection", Range(0.0, 1.5)) = 0.62
        _FresnelStrength ("Cold Ice Grazing Rim", Range(0.0, 1.5)) = 0.45
        _SparkleStrength ("HD Micro-Ice Crystal Specular & Glint", Range(0.0, 2.0)) = 0.86
        _MaxGrabHDR ("GrabPass HDR / NaN Safety Clamp", Range(1.0, 24.0)) = 6.0

        _RandomSeed ("World Ice Pattern Seed", Range(0.0, 100.0)) = 13.7
        [Toggle] _LinkVRCSnowWeather ("Sync Ice Intensity with VRCSnow Weather", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            // Render cleanly AFTER outdoor fog (+2), parallax snow (+8), GPU snow (+12), and icicles (+20).
            // Single-Pass ForwardBase ONLY (ZERO ForwardAdd + GrabPass MSAA state corruption -> 100% ZERO FLICKER!).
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
        // v1.9.2 HD Natural Crack-Free Frozen Window Ice (Zero Cracks, Zero Square Blocks, Zero Flicker):
        //   - Dedicated 2048x2048 seamless HD frozen glaze + fine ice-crystal grain + frozen micro-beads
        //   - Dual-scale rotated (37 deg) 2048px sampling -> razor-sharp up close, zero low-res blur!
        //   - Subtle 2-layer ice-film parallax + continuous world-space clarity variation (ZERO center holes!)
        //   - Toksvig-protected crisp micro-crystal glints directly from 2048px normals (ZERO square pixels!)
        //   - Deterministic 13-tap 2-ring frosted bokeh + axis-separated wood-frame bleed guard + VR Stereo safe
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
            #pragma multi_compile _ VERTEXLIGHT_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "Includes/VRCSnow_Common.cginc"

            UNITY_DECLARE_SCREENSPACE_TEXTURE(_VRCSnowWindowGrab);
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
                UNITY_FOG_COORDS(6)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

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

            inline float3 IceBoxProject(float3 reflDir, float3 worldPos)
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

                float3 nObj = (dot(v.normal, v.normal) > 1e-6) ? normalize(v.normal) : float3(0.0, 0.0, -1.0);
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

            half4 frag(v2f i, fixed facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float weatherFreeze = (_LinkVRCSnowWeather > 0.5)
                    ? lerp(_MinFrostBase, 1.0, max(VRCSnow_GetAccumulation(0.84), VRCSnow_GetIntensity(0.75) * 0.72))
                    : 1.0;
                float freezeLevel = saturate(_FrostAmount * weatherFreeze);

                float3 Nbase = normalize(i.worldN) * ((facing < 0.0) ? -1.0 : 1.0);
                float3 T = normalize(i.worldT);
                float3 B = normalize(i.worldB);
                float camDist = max(i.worldPosDist.w, 0.05);
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.worldPosDist.xyz);
                float absNdotV = saturate(abs(dot(Nbase, V)));

                // 1. Seamless Continuous World-Space Ice Coordinates (ZERO per-pane center holes, ZERO cracks!)
                float2 worldPlane = float2(dot(i.worldPosDist.xyz, T), dot(i.worldPosDist.xyz, B));
                float2 seedOff    = float2(_RandomSeed * 0.137, _RandomSeed * 0.219);
                float2 iceUV      = worldPlane * _IceTiling + seedOff;

                // Rotated 37-deg secondary ultra-HD fine grain UV (0.24mm/texel crispness up close, zero tiling repeat!)
                float2 detBase  = iceUV * _IceDetailScale + float2(0.41, 0.73);
                float2 detailUV = float2(detBase.x * 0.7986 - detBase.y * 0.6018, detBase.x * 0.6018 + detBase.y * 0.7986);

                // True 2-layer glass-slab Snell parallax (IOR 1.31 -> 0.763):
                //   Layer 0 (depth = 0): crisp outer frozen crystal skin
                //   Layer 1 (depth = _IceParallaxDepth): deep internal frozen frost-crust, suspended micro-beads & cool depth shadow!
                float3 viewTS = float3(dot(V, T), dot(V, B), max(0.28, absNdotV));
                float2 snellShift = -(viewTS.xy / viewTS.z) * (_IceParallaxDepth * _IceTiling * 0.763);
                float2 detShiftRaw = snellShift * _IceDetailScale;
                float2 detSnellShift = float2(detShiftRaw.x * 0.7986 - detShiftRaw.y * 0.6018, detShiftRaw.x * 0.6018 + detShiftRaw.y * 0.7986);
                float parallaxOn = saturate(_IceParallaxDepth * 28.0);

                // Full-resolution 2048px HD outer + internal depth samples (NEVER intentionally blurred!)
                half4 topMasks      = tex2D(_IceMasksTex, iceUV);
                half4 detMasks      = tex2D(_IceMasksTex, detailUV);
                half4 innerMasks    = tex2D(_IceMasksTex, iceUV + snellShift);
                half4 innerDetMasks = tex2D(_IceMasksTex, detailUV + detSnellShift);

                half3 topN_raw = UnpackScaleNormal(tex2D(_IceNormalTex, iceUV), _NormalStrength * freezeLevel);
                float detailFade = 1.0 - smoothstep(2.6, 9.0, camDist);
                half3 detN_raw = UnpackScaleNormal(tex2D(_IceNormalTex, detailUV), _NormalStrength * 0.62 * _CrustDetail * freezeLevel * detailFade);
                float2 detN_rot = float2(detN_raw.x * 0.7986 + detN_raw.y * 0.6018, -detN_raw.x * 0.6018 + detN_raw.y * 0.7986);

                // Subtle deep-layer refracted normal offset when parallax thickness > 0
                half3 innerN_raw = UnpackScaleNormal(tex2D(_IceNormalTex, iceUV + snellShift), _NormalStrength * 0.45 * freezeLevel * parallaxOn);

                // Continuous organic clear-to-frosted thickness + crisp HD fine frozen-ice grain & frozen micro-beads
                float outerThick   = (float)topMasks.r;
                float innerThick   = (float)innerMasks.r;
                float rawThick     = saturate(lerp(outerThick, outerThick * 0.56 + innerThick * 0.44, parallaxOn));
                float iceThickness = saturate(freezeLevel * lerp(1.0, 0.38 + 0.82 * rawThick, saturate(_IceVariation)));

                float outerCrust   = ((float)topMasks.g * 0.55 + (float)detMasks.g * 0.45);
                float innerCrust   = ((float)innerMasks.g * 0.50 + (float)innerDetMasks.g * 0.50);
                float fineCrust    = saturate(lerp(outerCrust, outerCrust * 0.62 + innerCrust * 0.38, parallaxOn) * _CrustDetail * freezeLevel);

                float outerBeads   = ((float)topMasks.b * 0.58 + (float)detMasks.b * 0.42);
                float innerBeads   = ((float)innerMasks.b * 0.52 + (float)innerDetMasks.b * 0.48);
                float microBeads   = saturate(lerp(outerBeads, outerBeads * 0.58 + innerBeads * 0.42, parallaxOn) * _BeadStrength * freezeLevel);
                float microSpark   = saturate((float)topMasks.a * 0.55 + (float)detMasks.a * 0.45);

                // Dual HD normals:
                //   N_topIce  -> smooth frozen water-glaze undulations (silky glass reflection & natural refraction!)
                //   N_crystal -> crisp 2048px fine frozen-ice micro-relief (sharp close-up crystalline tactile texture!)
                float2 smoothSlopeXY = topN_raw.xy * 0.72 + innerN_raw.xy * 0.28 + detN_rot * (0.20 + 0.14 * _BeadStrength);
                float2 crispSlopeXY  = topN_raw.xy * 0.84 + innerN_raw.xy * 0.24 + detN_rot * (0.58 + 0.46 * iceThickness);
                float3 N_topIce   = normalize(Nbase + T * smoothSlopeXY.x + B * smoothSlopeXY.y);
                float3 N_crystal  = normalize(Nbase + T * crispSlopeXY.x  + B * crispSlopeXY.y);

                // 2. Axis-Separated Wood-Frame Bleed Guard + Clean Ice Refraction + Deterministic 13-Tap Bokeh
                float2 paneUV = saturate(i.uv);
                float edgeX = min(paneUV.x, 1.0 - paneUV.x);
                float edgeY = min(paneUV.y, 1.0 - paneUV.y);
                float2 refrEdgeGuard = float2(smoothstep(0.0, 0.14, edgeX), smoothstep(0.0, 0.14, edgeY));
                float2 blurEdgeGuard = float2(smoothstep(0.0, 0.11, edgeX), smoothstep(0.0, 0.11, edgeY));
                float seamGuard = min(refrEdgeGuard.x, refrEdgeGuard.y);

                float2 baseGrabUV = i.grabPos.xy / max(1e-5, i.grabPos.w);
                float screenAspect = _ScreenParams.y / max(_ScreenParams.x, 1.0);
                float2 stereoAspect = float2(screenAspect, 1.0);
                #if defined(UNITY_SINGLE_PASS_STEREO)
                    stereoAspect.x *= unity_StereoScaleOffset[unity_StereoEyeIndex].x;
                #endif

                #if UNITY_UV_STARTS_AT_TOP
                    float grabYSign = -_ProjectionParams.x;
                #else
                    float grabYSign = _ProjectionParams.x;
                #endif

                float distScale = saturate(2.3 / (0.60 + camDist * 0.28));
                float3 refrDeltaW = (T * (smoothSlopeXY.x * refrEdgeGuard.x) + B * (smoothSlopeXY.y * refrEdgeGuard.y)) * saturate(iceThickness + microBeads * 0.30);
                float2 refrView = mul((float3x3)UNITY_MATRIX_V, refrDeltaW).xy;
                float2 refrDir = -refrView * (_RefractionStrength * distScale);
                refrDir.y *= grabYSign;
                float2 refrOffset = clamp(refrDir * stereoAspect, float2(-0.036, -0.036), float2(0.036, 0.036)) * refrEdgeGuard;

                float2 centerUV = baseGrabUV + refrOffset;

                // Clearer glazed spots stay crisp & readable; thicker frosted ice & micro-beads soften gently!
                float blurWeight = saturate(iceThickness * lerp(0.32, 1.0, rawThick) + fineCrust * 0.22 + microBeads * 0.18);
                float2 effBlurR = (_BlurStrength * blurWeight * lerp(0.55, 1.0, distScale)) * blurEdgeGuard;

                half3 bgCol;
                UNITY_BRANCH
                if (max(effBlurR.x, effBlurR.y) <= 0.00025)
                {
                    bgCol = FetchSafeGrab(centerUV);
                }
                else
                {
                    // Deterministic 13-tap 2-ring Gaussian disc (100% ZERO MSAA flicker!)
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

                // Optional subtle prism dispersion (default 0.0 for ultra-clean crystal glass)
                if (_IceDispersion > 0.0001 && seamGuard > 0.25)
                {
                    float2 dispVec = normalize(refrOffset + float2(1e-5, 0.0)) * (_IceDispersion * iceThickness * distScale * seamGuard) * stereoAspect;
                    half rDisp = FetchSafeGrab(centerUV + dispVec).r;
                    half bDisp = FetchSafeGrab(centerUV - dispVec).b;
                    bgCol.r = lerp(bgCol.r, rDisp, 0.38h);
                    bgCol.b = lerp(bgCol.b, bDisp, 0.38h);
                }

                // 3. Natural HD Frozen Ice Optics (Crisp Fine Grain Relief + Clean Glacier Tint + Warm Lamp Catchlights)
                float3 Ldir = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));
                float3 Htop = normalize(Ldir + V);
                float topNdotV = saturate(abs(dot(N_topIce, V)));

                float opticalDepth = saturate(iceThickness * (0.38 + 0.52 * rawThick) + pow(1.0 - absNdotV, 2.3) * 0.28);
                half3 glacierTint = lerp(_GlassTint.rgb, _IceDeepTint.rgb, (half)(opticalDepth * 0.52));
                half3 transCol = bgCol * glacierTint;

                half3 skyTint = (half3)VRCSnow_GetSkyTint(float3(0.84, 0.92, 1.0));
                half3 sh = max(half3(0.28, 0.34, 0.42), ShadeSH9(half4(N_crystal, 1.0)));
                float wrapSun = saturate(dot(N_crystal, Ldir) * 0.50 + 0.50);
                half3 iceLight = _LightColor0.rgb * (wrapSun * 0.62) + sh * 0.84;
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
                        float3 ptDir = normalize(float3(dx[k], dy[k], dz[k]));
                        float3 ptH = normalize(ptDir + V);
                        // Warm cozy indoor cabin lamp & campfire catching glossy frozen glaze & crisp fine ice beads!
                        float ptTopSpec   = pow(saturate(dot(N_topIce, ptH)), 110.0) * 0.56;
                        float ptGrainSpec = pow(saturate(dot(N_crystal, ptH)), 44.0) * (0.28 + fineCrust * 0.48 + microBeads * 0.42);
                        warmPointSpec += unity_LightColor[k].rgb * (half)(atten[k] * (ptTopSpec + ptGrainSpec));
                        ptWarm += unity_LightColor[k].rgb * (half)(atten[k] * 0.32);
                    }
                    iceLight += min(ptWarm, half3(0.65, 0.58, 0.50));
                    warmPointSpec = min(warmPointSpec, half3(0.88, 0.74, 0.56));
                #endif

                half3 clampedLight = min(iceLight, half3(1.24, 1.28, 1.32));

                // Clean translucent frosted ice veil modulated by crisp 2048px fine grain & inner parallax ice depth!
                float innerDepthShadow = saturate((innerCrust * 0.65 + innerBeads * 0.55) * parallaxOn * freezeLevel);
                // Cool glacial inner depth attenuation when slab parallax > 0 (makes thick frozen glass visibly 3D!)
                transCol *= lerp(half3(1.0, 1.0, 1.0), lerp(half3(1.0, 1.0, 1.0), _IceDeepTint.rgb * 0.86h, 0.75h), (half)(innerDepthShadow * saturate(_IceParallaxDepth * 14.0) * 0.42));

                float frostDensity = saturate(iceThickness * (0.24 + 0.52 * rawThick) + fineCrust * 0.34 + microBeads * 0.24);
                float frostVeil = saturate(1.0 - exp(-frostDensity * (_FrostOpacity * 2.05 + fineCrust * 0.14))) * 0.54;
                // Crisp micro-relief shading on the frost body so close-up ice grain & condensation beads read sharply!
                float microReliefShade = lerp(0.80, 1.22, saturate(fineCrust * 0.62 + microBeads * 0.38));
                half3 frostBody = lerp(_IceDeepTint.rgb, _FrostColor.rgb, (half)(0.54 + 0.40 * fineCrust)) * clampedLight * (half)microReliefShade;

                // Crisp inner suspended condensation layer shifted by Snell parallax + backlit micro-beads glow
                half3 innerParallaxGlow = lerp(_IceDeepTint.rgb, _FrostColor.rgb, 0.65h) * clampedLight
                                        * (half)((innerBeads * _BeadStrength * 0.22 + innerCrust * _CrustDetail * 0.14) * parallaxOn * saturate(_IceParallaxDepth * 16.0) * freezeLevel);

                float mieForward = pow(saturate(dot(-V, Ldir) * 0.5 + 0.5), 2.1) * 0.50 + 0.50;
                half3 backlitIce = (bgCol * 0.66h + skyTint * 0.34h) * lerp(_IceDeepTint.rgb, _FrostColor.rgb, 0.58h)
                                 * (half)(mieForward * _BacklitTranslucency * (iceThickness * 0.14 + fineCrust * 0.16 + microBeads * 0.24));

                half3 col = lerp(transCol, frostBody, (half)frostVeil) + innerParallaxGlow + backlitIce;

                // 4. Dielectric Top-Ice Reflection (IOR 1.31 -> F0 = 0.025) & Toksvig-Protected HD Micro-Crystal Sparkle!
                float3 reflDir = IceBoxProject(reflect(-V, N_topIce), i.worldPosDist.xyz);
                float reflMip = lerp(0.50, 2.25, saturate(blurWeight * 0.85));
                half3 envCol = min(DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflDir, reflMip), unity_SpecCube0_HDR), half3(1.45, 1.45, 1.45));
                float iceFresnel = 0.025 + 0.44 * pow(1.0 - topNdotV, 4.2);
                col = lerp(col, lerp(skyTint * 0.84h, envCol, 0.65h), (half)saturate(iceFresnel * _GlassReflection));

                // Toksvig normal-variance AA keeps 2048px fine ice glints crisp up close AND 100% flicker-free afar (ZERO square blocks!)
                float nVarTop = saturate(length(fwidth(N_topIce)) * 1.40);
                float nVarCry = saturate(length(fwidth(N_crystal)) * 1.55);

                float topSunSpec    = pow(saturate(dot(N_topIce, Htop)),  lerp(150.0, 32.0, nVarTop)) * 0.64 * lerp(1.0, 0.36, nVarTop);
                float fineGrainSpec = pow(saturate(dot(N_crystal, Htop)), lerp(68.0,  20.0, nVarCry)) * (0.24 + fineCrust * 0.45 + microBeads * 0.55) * lerp(1.0, 0.34, nVarCry);
                float microPinpoint = pow(saturate(dot(N_crystal, Htop)), lerp(240.0, 38.0, nVarCry)) * (0.35 + microSpark * 1.15) * lerp(1.0, 0.24, nVarCry) * freezeLevel;

                float rimFresnel = pow(1.0 - absNdotV, 3.8);
                col += lerp(skyTint, _IceDeepTint.rgb, 0.44h) * (half)(rimFresnel * _FresnelStrength * (0.28 + 0.24 * iceThickness));
                col += _LightColor0.rgb * (half)((topSunSpec + fineGrainSpec * 0.52 + microPinpoint * 0.72) * _SparkleStrength);
                col += warmPointSpec * (half)(_SparkleStrength * 0.85);

                half4 finalCol = half4(col, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, finalCol);
                return finalCol;
            }
            ENDCG
        }
    }
}
