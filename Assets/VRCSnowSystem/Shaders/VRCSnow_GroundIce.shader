Shader "VRCSnow/Surface/GroundIcePuddle"
{
    Properties
    {
        [NoScaleOffset] _IceMasksTex ("Ground Ice Masks (R:StressCracks G:AirBubbles B:Clarity A:Scratches)", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _IceNormalTex ("Frozen Ice Glassy Ripple & Crack Normal", 2D) = "bump" {}
        [NoScaleOffset] _SnowMaskTex ("Packed Snow Masks (for Organic Snow-Rim Encroachment)", 2D) = "gray" {}

        _SurfaceTint ("Surface Clear Ice Tint", Color) = (0.48, 0.64, 0.78, 1.0)
        _DeepIceColor ("Deep Black-Ice Water Absorption", Color) = (0.045, 0.085, 0.135, 1.0)
        _CrackColor ("Internal Cleavage Crack Silver-Cyan", Color) = (0.86, 0.94, 1.0, 1.0)
        _BubbleColor ("Trapped Air-Bubble Crisp Milky White", Color) = (0.82, 0.90, 0.97, 1.0)
        _SnowDustColor ("Shoreline Snow-Rim & Crack Dust Color", Color) = (0.86, 0.90, 0.94, 1.0)

        _IceTiling ("World Ice Pattern Tiling", Range(0.08, 1.5)) = 0.42
        _NormalScale ("Top Glassy Ripple & Crack Relief", Range(0.0, 2.0)) = 0.58
        _ParallaxDepth ("4-Layer Internal Ice Depth (m)", Range(0.0, 0.18)) = 0.085
        _CrackIntensity ("Thermal Stress Crack Visibility", Range(0.0, 2.5)) = 1.45
        _BubbleIntensity ("Suspended Frozen Air Bubbles", Range(0.0, 2.0)) = 1.05
        _ScuffRoughness ("Skate/Boot Micro-Scratch Frost", Range(0.0, 1.0)) = 0.35
        _IceSmoothness ("Mirror Black-Ice Smoothness", Range(0.60, 0.99)) = 0.96
        _ReflectionBoost ("Sky & Environment Mirror Reflection", Range(0.0, 1.5)) = 0.72
        _SnowDustAmount ("Shoreline Snow Crust & Crack Dust", Range(0.0, 1.5)) = 0.88

        [ToggleUI] _UseRadialEdgeMask ("Feathered Organic Puddle Mesh Edge (SM_VRCSnow_FrozenPuddle)", Float) = 1.0
        _EdgeSoftness ("Shoreline Edge Feather Softness", Range(0.04, 0.45)) = 0.16
        [ToggleUI] _UseRoofOcclusion ("Respect Roof Occlusion & Warm Melt Boxes", Float) = 1.0
        _FallbackFreeze ("Preview Freeze Level", Range(0.0, 1.0)) = 0.88
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent-20"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }
        LOD 300
        Offset -2, -2

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows alpha:fade
        #pragma target 3.5
        #pragma multi_compile_instancing

        #include "Includes/VRCSnow_Common.cginc"

        UNITY_DECLARE_TEX2D(_IceMasksTex);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_IceNormalTex);
        UNITY_DECLARE_TEX2D_NOSAMPLER(_SnowMaskTex);

        fixed4 _SurfaceTint;
        fixed4 _DeepIceColor;
        fixed4 _CrackColor;
        fixed4 _BubbleColor;
        fixed4 _SnowDustColor;

        float _IceTiling;
        float _NormalScale;
        float _ParallaxDepth;
        float _CrackIntensity;
        float _BubbleIntensity;
        float _ScuffRoughness;
        float _IceSmoothness;
        float _ReflectionBoost;
        float _SnowDustAmount;

        float _UseRadialEdgeMask;
        float _EdgeSoftness;
        float _UseRoofOcclusion;
        float _FallbackFreeze;

        struct Input
        {
            float2 uv_IceMasksTex;
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        };

        inline float3 VRCSnow_IceBoxProject(float3 reflDir, float3 worldPos)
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

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float3 geomN = normalize(WorldNormalVector(IN, float3(0.0, 0.0, 1.0)));
            float3 V     = normalize(_WorldSpaceCameraPos.xyz - IN.worldPos);

            float2 worldUV = IN.worldPos.xz * _IceTiling;
            half4 topMasks = UNITY_SAMPLE_TEX2D(_IceMasksTex, worldUV);
            half4 snowMask = UNITY_SAMPLE_TEX2D_SAMPLER(_SnowMaskTex, _IceMasksTex, IN.worldPos.xz * 0.24);
            half4 fineSnow = UNITY_SAMPLE_TEX2D_SAMPLER(_SnowMaskTex, _IceMasksTex, IN.worldPos.xz * 0.85 + float2(0.31, 0.17));

            // Crisp organic puddle shoreline with encroaching white snow-rim crust (eliminates blurry sticker look!)
            float puddleAlpha = 1.0;
            float rimSnowBand = 0.0;
            float innerIceCore = 1.0;
            if (_UseRadialEdgeMask > 0.5)
            {
                float r = length((IN.uv_IceMasksTex - float2(0.5, 0.5)) * 2.0);
                float edgeNoise = ((float)snowMask.r - 0.5) * 0.16 + ((float)fineSnow.g - 0.5) * 0.08 + ((float)topMasks.b - 0.5) * 0.08;
                float noisyR = r + edgeNoise;
                puddleAlpha = 1.0 - smoothstep(1.0 - _EdgeSoftness, 1.0, noisyR);
                if (puddleAlpha <= 0.005)
                {
                    o.Albedo = half3(0.0, 0.0, 0.0);
                    o.Normal = half3(0.0, 0.0, 1.0);
                    o.Alpha = 0.0;
                    return;
                }
                rimSnowBand = smoothstep(0.64, 0.90, noisyR);
                innerIceCore = 1.0 - smoothstep(0.55, 0.86, noisyR);
            }

            // Weather freeze & warm campfire melt box responsiveness (melts cleanly into dark mirror water near campfire!)
            float accum = VRCSnow_GetAccumulation(_FallbackFreeze);
            float boxCold = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleCustomMaskBoxes(IN.worldPos, (float)snowMask.r) : 1.0;
            float roofExp = (_UseRoofOcclusion > 0.5) ? VRCSnow_SampleBuildingRoofNormal(IN.worldPos, geomN) : 1.0;
            float freezeState = saturate(smoothstep(0.05, 0.45, accum) * boxCold);

            // Top glassy normal + Snell-refracted 4-layer parallax sampling (IOR = 1.31 -> 1/1.31 = 0.763)
            half3 topNormal = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_IceNormalTex, _IceMasksTex, worldUV), _NormalScale * lerp(0.16, 1.0, freezeState));
            float2 refractWarp = (float2)topNormal.xy * 0.018;

            float vY = max(0.30, abs(V.y));
            float2 viewXZ = V.xz / vY;
            float depthStep = _ParallaxDepth * _IceTiling * 0.763;
            float2 pShift1 = -viewXZ * (depthStep * 0.28) + refractWarp;
            float2 pShift2 = -viewXZ * (depthStep * 0.62) + refractWarp * 1.4;
            float2 pShift3 = -viewXZ * (depthStep * 1.05) + refractWarp * 1.8;

            // Layer 0 (Surface): Razor-fine top crack grooves & curved skate micro-scratches
            float topCracks = (float)topMasks.r;
            float scuffs    = (float)topMasks.a;

            // Layer 1 (Upper Sub-Ice): Bright tilted cleavage planes + shallow trapped bubbles
            half4 lyr1 = UNITY_SAMPLE_TEX2D(_IceMasksTex, worldUV + pShift1);
            // Layer 2 (Mid Sub-Ice): Deep silvery-cyan internal fracture echo + mid suspended bubble columns
            half4 lyr2 = UNITY_SAMPLE_TEX2D(_IceMasksTex, worldUV + pShift2);
            // Layer 3 (Deep Sub-Ice Floor): Cool absorbed deep cracks + deep muted bubble discs
            half4 lyr3 = UNITY_SAMPLE_TEX2D(_IceMasksTex, worldUV * 1.06 + pShift3 + float2(0.21, 0.37));

            // 1. Deep Clear Black-Ice Base (dark glacial slate-teal in center, subtle shallow clarity variation)
            float clarity = (float)topMasks.b;
            half3 iceCol = lerp(_DeepIceColor.rgb, _DeepIceColor.rgb * 1.55h + _SurfaceTint.rgb * 0.20h, (half)(clarity * 0.55 + (1.0 - innerIceCore) * 0.35));

            // 2. Layered 3D Internal Bubbles (deep cool muted -> mid crisp milky discs -> shallow bright pinpricks!)
            float deepBub = (float)lyr3.g;
            float midBub  = (float)lyr2.g;
            float nearBub = (float)lyr1.g;
            iceCol = lerp(iceCol, lerp(_DeepIceColor.rgb, _BubbleColor.rgb, 0.38h), (half)saturate(deepBub * 0.42 * _BubbleIntensity * freezeState));
            iceCol = lerp(iceCol, lerp(_SurfaceTint.rgb, _BubbleColor.rgb, 0.68h),  (half)saturate(midBub  * 0.56 * _BubbleIntensity * freezeState));
            iceCol = lerp(iceCol, _BubbleColor.rgb,                                (half)saturate(nearBub * 0.62 * _BubbleIntensity * freezeState));

            // 3. 4-Layer Volumetric Thermal-Stress Cleavage Planes (gives real 3D slab thickness!)
            // Deep fracture casts cool teal depth shadow; mid & upper slices gleam silvery-cyan; top crack catches sharp white!
            float deepCrack = (float)lyr3.r;
            float midCrack  = (float)lyr2.r;
            float nearCrack = (float)lyr1.r;
            iceCol = lerp(iceCol, _DeepIceColor.rgb * 0.42h, (half)saturate(deepCrack * 0.55 * freezeState));
            iceCol = lerp(iceCol, lerp(_SurfaceTint.rgb, _CrackColor.rgb, 0.55h), (half)saturate(midCrack * 0.68 * _CrackIntensity * freezeState));
            iceCol = lerp(iceCol, _CrackColor.rgb, (half)saturate((nearCrack * 0.72 + topCracks * 0.92) * 0.64 * _CrackIntensity * freezeState));

            float crackMask = saturate((topCracks * 0.85 + nearCrack * 0.65 + midCrack * 0.40) * _CrackIntensity * freezeState);
            float bubbleMask = saturate((nearBub * 0.65 + midBub * 0.55 + deepBub * 0.30) * _BubbleIntensity * freezeState);

            // 4. Delicate curved skate/boot surface scratches (light specular frosting)
            float scuffMask = saturate(scuffs * _ScuffRoughness * freezeState);
            iceCol = lerp(iceCol, _CrackColor.rgb * 0.88h, (half)(scuffMask * 0.26));

            // 5. Crisp Organic Snow-Rim Encroachment & Windblown Crack Snow Dust!
            // Blends the puddle perimeter seamlessly into the surrounding courtyard snow (responds to global Coverage!)
            float globalCov = VRCSnow_GetGlobalCoverage(1.0);
            float covRimBoost = lerp(0.75, 1.38, smoothstep(0.65, 1.75, globalCov));
            float snowDriftNoise = (float)snowMask.r * 0.62 + (float)fineSnow.r * 0.38;
            float rimCrust = smoothstep(0.28, 0.72, rimSnowBand * (0.55 + 0.75 * snowDriftNoise) * covRimBoost);
            float interiorDust = smoothstep(0.54, 0.86, (scuffs * 0.45 + topCracks * 0.55) * snowDriftNoise) * 0.42;
            float snowDust = saturate((rimCrust * 0.95 + interiorDust) * _SnowDustAmount * accum * roofExp * boxCold);

            // Match surrounding matte winter snow color along shoreline crust
            iceCol = lerp(iceCol, _SnowDustColor.rgb, (half)snowDust);

            // 6. Mirror Black-Ice Smoothness + Real Box-Projected Environment Reflection & Grazing Fresnel!
            float baseSmooth = lerp(0.97, _IceSmoothness, freezeState);
            float roughDrop = saturate(scuffMask * 0.42 + crackMask * 0.22);
            float finalSmooth = lerp(baseSmooth - roughDrop * 0.26, 0.14, snowDust);

            float3 worldN = normalize(WorldNormalVector(IN, lerp(topNormal, half3(0.0, 0.0, 1.0), (half)(snowDust * 0.75))));
            float ndv = saturate(dot(worldN, V));
            float fresnel = 0.04 + 0.96 * pow(1.0 - ndv, 4.2);

            float3 reflDir = VRCSnow_IceBoxProject(reflect(-V, worldN), IN.worldPos);
            float reflMip = lerp(0.25, 3.8, 1.0 - finalSmooth);
            half3 probeCol = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflDir, reflMip), unity_SpecCube0_HDR);
            half3 skyTint = (half3)VRCSnow_GetSkyTint(float3(0.78, 0.86, 0.96));
            half3 mirrorRef = lerp(skyTint * 0.68h, min(probeCol, half3(1.6, 1.6, 1.6)), 0.55h);

            // Sharp crisp directional ice reflection + gentle deep internal crack glow
            half3 iceEmissive = mirrorRef * (half)(fresnel * _ReflectionBoost * 0.42 * (1.0 - snowDust * 0.92));
            iceEmissive += _CrackColor.rgb * (half)(crackMask * 0.042 * (1.0 - snowDust * 0.85));

            // Solid glossy frozen interior (0.94..0.98) prevents footprints beneath from ghostly bleeding through thick ice;
            // liquid melted ice near campfire stays darker translucent water (0.76)!
            float bodyOpacity = lerp(0.76, 0.97, saturate(freezeState * 0.80 + crackMask * 0.25 + bubbleMask * 0.20 + snowDust * 0.50));

            o.Albedo = iceCol;
            o.Normal = lerp(topNormal, half3(0.0, 0.0, 1.0), (half)(snowDust * 0.72));
            o.Metallic = 0.0h;
            o.Smoothness = (half)saturate(finalSmooth);
            o.Emission = iceEmissive;
            o.Alpha = saturate(puddleAlpha * bodyOpacity);
        }
        ENDCG
    }

    FallBack "Transparent/Diffuse"
}
