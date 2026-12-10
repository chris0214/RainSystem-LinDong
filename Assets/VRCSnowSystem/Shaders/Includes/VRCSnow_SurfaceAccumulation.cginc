#ifndef VRCSNOW_SURFACE_ACCUMULATION_INCLUDED
#define VRCSNOW_SURFACE_ACCUMULATION_INCLUDED

#include "VRCSnow_Common.cginc"

// Shared sampler group (adds ONLY 1 D3D11 sampler slot so 4-splat Unity Terrain stays safely <= 12 / 16 samplers!)
UNITY_DECLARE_TEX2D(_SnowMaskTex);
UNITY_DECLARE_TEX2D_NOSAMPLER(_SnowNormalTex);
UNITY_DECLARE_TEX2D_NOSAMPLER(_SnowPowderNormalTex);
UNITY_DECLARE_TEX2D_NOSAMPLER(_SnowGlintDictTex);

struct VRCSnowSurfaceInputs
{
    float3 worldPos;
    float2 localUV;
    float3 worldTangent;
    float3 worldBitangent;
    float3 worldGeomNormal;
    float3 worldViewDir;

    float localSnowFallback;
    float useRoofOcclusion;
    float useLocalUV;
    float useTriplanar;
    float useFootprintPOM;

    // Accumulation & Windward Buildup
    float snowScale;
    float snowCoverage;
    float snowThickness;
    float slopeCutoff;
    float slopeFalloff;
    float windBuildupMul;
    float transitionSharpness;
    float breakupIntensity;
    float creviceFill;
    float heightOffset;

    // Snow Optical Appearance & Architectural Realism (Fearing 2000 + Frostbite/GoW + Powder Micro-Grain)
    float3 snowColor;
    float3 snowShadowTint;
    float snowSmoothness;
    float snowNormalScale;
    float powderNormalScale;
    float snowFlatten;
    float sssStrength;
    float snowVelvet;
    float wetEdgeDarken;
    float iceGlazeStrength;

    // Chermain et al. (2020) Physically-Based Procedural Glint BRDF (VR Stereo-Safe!)
    float glimmerIntensity;
    float glimmerDensity;
    float glimmerThreshold;

    // Persistent Avatar-Snow Footprint Deformation Strength
    float footprintStrength;
};

// Fast deterministic 3D -> 3D hash for VR-safe world-space ice crystal cells
inline float3 VRCSnow_Hash33(float3 p3)
{
    p3 = frac(p3 * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yxz + 33.33);
    return frac((p3.xxy + p3.yxx) * p3.zyx);
}

// ============================================================================
// Triplanar / Planar Shared-Sampler Helpers with Explicit Gradients
// (Zero stretching on 45-deg props & ZERO divergent quad mip-LOD seams across eave/rim borders!)
// ============================================================================
#if defined(UNITY_SEPARATE_TEXTURE_SAMPLER)
    #define VRCSNOW_SAMPLE_MASK_GRAD(uv, dx, dy)   _SnowMaskTex.SampleGrad(sampler_SnowMaskTex, (uv), (dx), (dy))
    #define VRCSNOW_SAMPLE_NORM_GRAD(uv, dx, dy)   _SnowNormalTex.SampleGrad(sampler_SnowMaskTex, (uv), (dx), (dy))
    #define VRCSNOW_SAMPLE_POWDER_GRAD(uv, dx, dy) _SnowPowderNormalTex.SampleGrad(sampler_SnowMaskTex, (uv), (dx), (dy))
#else
    #define VRCSNOW_SAMPLE_MASK_GRAD(uv, dx, dy)   tex2Dgrad(_SnowMaskTex, (uv), (dx), (dy))
    #define VRCSNOW_SAMPLE_NORM_GRAD(uv, dx, dy)   tex2Dgrad(_SnowNormalTex, (uv), (dx), (dy))
    #define VRCSNOW_SAMPLE_POWDER_GRAD(uv, dx, dy) tex2Dgrad(_SnowPowderNormalTex, (uv), (dx), (dy))
#endif

inline half4 VRCSnow_SampleMaskTriplanar(
    float3 worldPos, float3 triW, float scale, bool useTriplanar, bool isLocalMode, float2 localUV,
    float3 dwpX, float3 dwpY, float2 duvX, float2 duvY)
{
    half4 res = half4(0.5, 0.5, 0.5, 0.5);
    if (isLocalMode)
    {
        float ls = 5.0 * scale;
        res = VRCSNOW_SAMPLE_MASK_GRAD(localUV * ls, duvX * ls, duvY * ls);
    }
    else if (!useTriplanar || triW.y > 0.94)
    {
        res = VRCSNOW_SAMPLE_MASK_GRAD(worldPos.xz * scale, dwpX.xz * scale, dwpY.xz * scale);
    }
    else
    {
        half4 mx = VRCSNOW_SAMPLE_MASK_GRAD(worldPos.zy * scale, dwpX.zy * scale, dwpY.zy * scale);
        half4 my = VRCSNOW_SAMPLE_MASK_GRAD(worldPos.xz * scale, dwpX.xz * scale, dwpY.xz * scale);
        half4 mz = VRCSNOW_SAMPLE_MASK_GRAD(worldPos.xy * scale, dwpX.xy * scale, dwpY.xy * scale);
        res = mx * (half)triW.x + my * (half)triW.y + mz * (half)triW.z;
    }
    return res;
}

inline half3 VRCSnow_SampleSnowNormalsTriplanar(
    float3 worldPos,
    float3 triW,
    float macroScale,
    float microScale,
    float macroStrength,
    float microStrength,
    bool useTriplanar,
    bool isLocalMode,
    float2 localUV,
    float3 dwpX,
    float3 dwpY,
    float2 duvX,
    float2 duvY)
{
    half3 broadN;
    half3 macroN;
    half3 microN;
    float broadScale = macroScale * 0.42;
    // Balanced amplification of baked Houdini SurfaceNormal slopes so wind-drift dunes read softly without smoky blotches
    float broadStrength = macroStrength * 0.85;
    float effMacroStr   = macroStrength * 1.45;

    if (isLocalMode)
    {
        float2 uv = localUV * 5.0;
        float2 dux = duvX * 5.0;
        float2 duy = duvY * 5.0;
        broadN = UnpackScaleNormal(VRCSNOW_SAMPLE_NORM_GRAD(uv * broadScale + float2(0.37, 0.71), dux * broadScale, duy * broadScale), broadStrength);
        macroN = UnpackScaleNormal(VRCSNOW_SAMPLE_NORM_GRAD(uv * macroScale, dux * macroScale, duy * macroScale), effMacroStr);
        microN = (microStrength > 0.01)
            ? UnpackScaleNormal(VRCSNOW_SAMPLE_POWDER_GRAD(uv * microScale, dux * microScale, duy * microScale), microStrength)
            : half3(0.0, 0.0, 1.0);
    }
    else if (!useTriplanar || triW.y > 0.94)
    {
        broadN = UnpackScaleNormal(VRCSNOW_SAMPLE_NORM_GRAD(worldPos.xz * broadScale + float2(0.37, 0.71), dwpX.xz * broadScale, dwpY.xz * broadScale), broadStrength);
        macroN = UnpackScaleNormal(VRCSNOW_SAMPLE_NORM_GRAD(worldPos.xz * macroScale, dwpX.xz * macroScale, dwpY.xz * macroScale), effMacroStr);
        microN = (microStrength > 0.01)
            ? UnpackScaleNormal(VRCSNOW_SAMPLE_POWDER_GRAD(worldPos.xz * microScale, dwpX.xz * microScale, dwpY.xz * microScale), microStrength)
            : half3(0.0, 0.0, 1.0);
    }
    else
    {
        // Broad rolling snow-drift normal (planar XZ + gentle triplanar blend to keep steep roofs billowy without extra texture slots)
        broadN = UnpackScaleNormal(VRCSNOW_SAMPLE_NORM_GRAD(worldPos.xz * broadScale + float2(0.37, 0.71), dwpX.xz * broadScale, dwpY.xz * broadScale), broadStrength);

        half3 nx = UnpackScaleNormal(VRCSNOW_SAMPLE_NORM_GRAD(worldPos.zy * macroScale, dwpX.zy * macroScale, dwpY.zy * macroScale), effMacroStr);
        half3 ny = UnpackScaleNormal(VRCSNOW_SAMPLE_NORM_GRAD(worldPos.xz * macroScale, dwpX.xz * macroScale, dwpY.xz * macroScale), effMacroStr);
        half3 nz = UnpackScaleNormal(VRCSNOW_SAMPLE_NORM_GRAD(worldPos.xy * macroScale, dwpX.xy * macroScale, dwpY.xy * macroScale), effMacroStr);
        half3 macroBlend = nx * (half)triW.x + ny * (half)triW.y + nz * (half)triW.z;
        half macroLen2 = dot(macroBlend, macroBlend);
        macroN = (macroLen2 > 1e-4h) ? (macroBlend * rsqrt(macroLen2)) : half3(0.0h, 0.0h, 1.0h);

        if (microStrength > 0.01)
        {
            half3 px = UnpackScaleNormal(VRCSNOW_SAMPLE_POWDER_GRAD(worldPos.zy * microScale, dwpX.zy * microScale, dwpY.zy * microScale), microStrength);
            half3 py = UnpackScaleNormal(VRCSNOW_SAMPLE_POWDER_GRAD(worldPos.xz * microScale, dwpX.xz * microScale, dwpY.xz * microScale), microStrength);
            half3 pz = UnpackScaleNormal(VRCSNOW_SAMPLE_POWDER_GRAD(worldPos.xy * microScale, dwpX.xy * microScale, dwpY.xy * microScale), microStrength);
            half3 microBlend = px * (half)triW.x + py * (half)triW.y + pz * (half)triW.z;
            half microLen2 = dot(microBlend, microBlend);
            microN = (microLen2 > 1e-4h) ? (microBlend * rsqrt(microLen2)) : half3(0.0h, 0.0h, 1.0h);
        }
        else
        {
            microN = half3(0.0, 0.0, 1.0);
        }
    }

    // 3-scale RNM / Whiteout blend: rolling broad snowdrifts + soft medium pillows + crisp sugar-powder micro-grain
    half3 driftN = normalize(half3(broadN.xy + macroN.xy, max(0.18h, broadN.z * macroN.z)));
    return normalize(half3(driftN.xy + microN.xy, max(0.15h, driftN.z * microN.z)));
}

// Analytical 4-direction non-orthogonal billowy snow-pillow height & tangent-space normal (0 texture samplers!)
// Scale-aware distance fade eliminates VR shimmering at any _SnowScale; works cleanly in localUV & on steep 55-deg roofs!
inline void VRCSnow_EvalPillowBillow(
    float3 worldPos,
    float2 localUV,
    float3 T,
    float3 B,
    bool isLocalMode,
    float snowScale,
    float viewDist,
    float reliefScale,
    out float pillowH,
    out half3 pillowTS)
{
    float s = max(0.03, snowScale) / 0.14;
    float distFreq = viewDist * s;
    float fade2 = 1.0 - smoothstep(16.0, 42.0, distFreq);
    float fade3 = 1.0 - smoothstep(7.0, 22.0, distFreq);

    float2 p = isLocalMode ? (localUV * (5.2 * s)) : ((worldPos.xz + worldPos.y * float2(0.31, -0.23)) * s);

    // Smooth organic domain warp eliminates any periodic grid/ripple pattern
    float w1 = sin(p.x * 0.85 + p.y * 0.62);
    float w2 = cos(p.x * 0.58 - p.y * 0.91);
    float2 q = p + float2(w1, w2) * 0.44;

    float2 u0 = float2( 0.866,  0.500);
    float2 u1 = float2(-0.469,  0.883);
    float2 u2 = float2( 0.276, -0.961);
    float2 u3 = float2(-0.927, -0.375);

    float a0 = dot(q, u0) * 2.35 + 0.7;
    float a1 = dot(q, u1) * 3.65 + 2.1;
    float a2 = dot(q, u2) * 6.20 + 4.3;
    float a3 = dot(q, u3) * 9.80 + 1.4;

    float rawH = sin(a0) * 0.24 + sin(a1) * 0.32 + sin(a2) * (0.28 * fade2) + sin(a3) * (0.16 * fade3);
    pillowH = smoothstep(0.08, 0.92, saturate(0.50 + rawH * 0.56));

    // Frequency-normalized soft pillow slopes (~8-14 deg creamy rounded cushions, never smoky steep blotches)
    float2 grad2 = cos(a0) * (u0 * 0.11)
                 + cos(a1) * (u1 * 0.14)
                 + cos(a2) * (u2 * (0.14 * fade2))
                 + cos(a3) * (u3 * (0.09 * fade3));

    float2 tsSlope;
    if (isLocalMode)
    {
        // Local UV coordinates live directly in tangent space -> rotation/tilt-invariant on moving props!
        tsSlope = grad2 * (reliefScale * 0.54);
    }
    else
    {
        // Full 3D chain-rule world gradient (includes dH/dy so steep 55-deg roofs keep full pillow relief!)
        float gradY = dot(grad2, float2(0.31, -0.23));
        float3 grad3D = float3(grad2.x, gradY, grad2.y) * (reliefScale * 0.54);
        tsSlope = float2(dot(grad3D, T), dot(grad3D, B));
    }
    pillowTS = normalize(half3((half)(-tsSlope.x), (half)(-tsSlope.y), 1.0h));
}

// ============================================================================
// Chermain et al. (CGF / Pacific Graphics 2020) Physically-Based Procedural Glint BRDF
// Energy-conserving 1D marginal dictionary lookup indexed by world-space pixel footprint:
// - Up close: discrete sparkling needle-pinpoint ice crystals
// - Far away: smooth Gaussian integration (ZERO distance shimmer, ZERO VR stereo disparity!)
// ============================================================================
inline float VRCSnow_EvalChermainMarginal(float slopeCoord, float lodV, float4 chWeights)
{
    // Slope coordinate in [-3.2, +3.2] -> UV.x in [0.015, 0.985] (safe under Repeat sampler!)
    float u = clamp(slopeCoord * (0.5 / 3.2) + 0.5, 0.015, 0.985);
    float v = clamp(lodV, 0.02, 0.98);
    #if defined(UNITY_SEPARATE_TEXTURE_SAMPLER)
        half4 marg = _SnowGlintDictTex.SampleLevel(sampler_SnowMaskTex, float2(u, v), 0.0);
    #else
        half4 marg = tex2Dlod(_SnowGlintDictTex, float4(u, v, 0.0, 0.0));
    #endif
    return dot((float4)marg, chWeights) * 2.6;
}

inline half3 VRCSnow_EvalChermainGlintBRDFEx(
    float3 worldPos,
    float3 worldT,
    float3 worldB,
    float3 worldN,
    float3 V,
    float sparkleSeed,
    float density,
    float threshold,
    float intensity,
    float worldFootprint,
    float dynamicVertexLights)
{
    float globalGlimmer = VRCSnow_GetGlimmerScale(1.0);
    float effInt = intensity * globalGlimmer;
    if (effInt <= 0.005)
    {
        return half3(0.0, 0.0, 0.0);
    }

    // World-space pixel footprint drives exact Chermain LOD (precomputed before divergent returns!)
    float footprint = max(worldFootprint, 1e-5);
    float facetsAcross = max(1.0, footprint * density * 0.65);
    float lodV = saturate(log2(facetsAcross) / 6.5);

    // Distance & grazing envelope so far hills stay soft velvety snow
    float nearPinpoint = 1.0 - smoothstep(0.012, 0.085, footprint * density * 0.065);

    // Dual-layer world-space 3D micro-crystal cells (100% locked across VR left & right eyes!)
    float3 pA = worldPos * density + worldN * 0.14;
    float3 cellA = floor(pA);
    float3 fracA = frac(pA);
    float3 hA = VRCSnow_Hash33(cellA);
    float3 centerA = 0.16 + 0.68 * hA;
    float dotA = smoothstep(0.26, 0.03, length(fracA - centerA)) * step(0.38, hA.x);

    // Deterministic stochastic channel weights for the 4 independent Chermain marginal distributions
    float4 chW_X = normalize(float4(hA.x, hA.y, hA.z, frac(hA.x + hA.z * 1.73)) + 0.05);
    chW_X /= max(dot(chW_X, 1.0), 1e-4);
    float4 chW_Y = chW_X.yzwx;

    // Slight per-cell micro-facet slope offset so adjacent crystals catch slightly different angles
    float2 cellJitter = (hA.xy * 2.0 - 1.0) * 1.15;
    float sigmaSlope = lerp(0.18, 0.28, lodV);

    half3 sparkleCol = half3(0.0, 0.0, 0.0);
    #if defined(UNITY_PASS_FORWARDBASE)
        float lLen2 = dot(_WorldSpaceLightPos0.xyz, _WorldSpaceLightPos0.xyz);
        if (lLen2 > 1e-5)
        {
            float3 Ldir = _WorldSpaceLightPos0.xyz * rsqrt(lLen2);
            float ndl = saturate(dot(worldN, Ldir));
            if (ndl > 0.01)
            {
                float3 rawH = Ldir + V;
                float hLen2 = dot(rawH, rawH);
                float3 Hdir = (hLen2 > 1e-6) ? (rawH * rsqrt(hLen2)) : worldN;
                float hz = max(0.08, dot(Hdir, worldN));
                float2 hSlope = float2(dot(Hdir, worldT), dot(Hdir, worldB)) / hz;
                float2 sCoord = (hSlope / sigmaSlope) + cellJitter * (1.0 - lodV * 0.65);

                float dxM = VRCSnow_EvalChermainMarginal(sCoord.x, lodV, chW_X);
                float dyM = VRCSnow_EvalChermainMarginal(sCoord.y, lodV, chW_Y);
                float dGlint = dxM * dyM;

                // Blend sharp pinpoint crystal kernel up close with energy-conserving Chermain glint lobe
                float pinBoost = lerp(0.28, 1.45, dotA * nearPinpoint);
                float glintMask = smoothstep(threshold * 0.55, 1.15, dGlint * pinBoost * (0.72 + 0.48 * sparkleSeed));
                sparkleCol = _LightColor0.rgb * (glintMask * ndl * 1.35);
            }
        }

        // 4-Point-Light warm streetlamp & campfire ice-crystal glints
        // Supports both fragment-stage VERTEXLIGHT_ON (Surface shaders) and vertex-forwarded dynamicVertexLights (Overlay ForwardBase)!
        #if defined(VERTEXLIGHT_ON)
        if (VRCSnow_GetQualityTier() < 1.5)
        #else
        [branch] if (dynamicVertexLights > 0.5 && VRCSnow_GetQualityTier() < 1.5)
        #endif
        {
            float4 dx = unity_4LightPosX0 - worldPos.x;
            float4 dy = unity_4LightPosY0 - worldPos.y;
            float4 dz = unity_4LightPosZ0 - worldPos.z;
            float4 rawDistSq = dx * dx + dy * dy + dz * dz;
            float4 distSq = max(0.30, rawDistSq);
            float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.15 + 0.08));

            [unroll]
            for (int k = 0; k < 4; k++)
            {
                if (atten[k] > 0.025 && rawDistSq[k] > 1e-5 && dot(unity_LightColor[k].rgb, half3(1.0, 1.0, 1.0)) > 1e-4)
                {
                    float3 Lk = float3(dx[k], dy[k], dz[k]) * rsqrt(rawDistSq[k]);
                    float ndlk = saturate(dot(worldN, Lk));
                    if (ndlk > 0.01)
                    {
                        float3 rawHk = Lk + V;
                        float hkLen2 = dot(rawHk, rawHk);
                        float3 Hk = (hkLen2 > 1e-6) ? (rawHk * rsqrt(hkLen2)) : worldN;
                        float hzk = max(0.10, dot(Hk, worldN));
                        float2 sK = (float2(dot(Hk, worldT), dot(Hk, worldB)) / (hzk * sigmaSlope)) + cellJitter * (1.0 - lodV * 0.65);
                        float dK = VRCSnow_EvalChermainMarginal(sK.x, lodV, chW_X)
                                 * VRCSnow_EvalChermainMarginal(sK.y, lodV, chW_Y);
                        float spk = smoothstep(threshold * 0.50, 1.05, dK * lerp(0.32, 1.55, dotA * nearPinpoint));
                        sparkleCol += unity_LightColor[k].rgb * (atten[k] * spk * ndlk * 1.55);
                    }
                }
            }
        }
    #endif

    float viewFade = 0.35 + 0.65 * saturate(dot(worldN, V) * 0.65 + 0.35);
    return min(sparkleCol * (effInt * viewFade), half3(1.35, 1.45, 1.65));
}

inline half3 VRCSnow_EvalChermainGlintBRDF(
    float3 worldPos,
    float3 worldT,
    float3 worldB,
    float3 worldN,
    float3 V,
    float sparkleSeed,
    float density,
    float threshold,
    float intensity,
    float worldFootprint)
{
    return VRCSnow_EvalChermainGlintBRDFEx(
        worldPos, worldT, worldB, worldN, V,
        sparkleSeed, density, threshold, intensity, worldFootprint, 0.0);
}

inline void VRCSnow_ApplyWorldSnow(
    VRCSnowSurfaceInputs inp,
    inout half3 albedo,
    inout half3 tangentNormal,
    inout half metallic,
    inout half smoothness,
    out half3 snowEmission)
{
    snowEmission = half3(0.0, 0.0, 0.0);
    // Precompute screen-space derivatives before ANY divergent returns (clean 2x2 quad SampleGrad & Chermain footprint!)
    float3 dwpX = ddx(inp.worldPos);
    float3 dwpY = ddy(inp.worldPos);
    float2 duvX = ddx(inp.localUV);
    float2 duvY = ddy(inp.localUV);
    float worldFootprint = max(length(dwpX), length(dwpY));

    float accum = VRCSnow_GetAccumulation(inp.localSnowFallback);
    float globalCov = VRCSnow_GetGlobalCoverage(1.0);
    float globalThick = VRCSnow_GetGlobalThickness(0.75);
    float effCoverage = inp.snowCoverage * globalCov;
    if (accum <= 0.002 || effCoverage <= 0.002)
    {
        return;
    }

    float gnLen2 = dot(inp.worldGeomNormal, inp.worldGeomNormal);
    float3 geomN = (gnLen2 > 1e-6) ? (inp.worldGeomNormal * rsqrt(gnLen2)) : float3(0.0, 1.0, 0.0);
    bool isLocalMode = (inp.useLocalUV > 0.5);
    bool useTri = (inp.useTriplanar > 0.5) && !isLocalMode;

    // Crisp triplanar projection weights (eliminates stretching on 45-deg & vertical brick/stone faces!)
    float3 absGN = abs(geomN);
    float3 triW = absGN * absGN;
    triW *= triW;
    triW /= max(dot(triW, float3(1.0, 1.0, 1.0)), 1e-4);

    // Sample 3-octave packed snow masks with explicit derivatives
    half4 macroDriftSample = VRCSnow_SampleMaskTriplanar(inp.worldPos + float3(11.3, 4.7, 7.1), triW, inp.snowScale * 0.46, useTri, isLocalMode, inp.localUV, dwpX, dwpY, duvX, duvY);
    half4 maskSample       = VRCSnow_SampleMaskTriplanar(inp.worldPos, triW, inp.snowScale, useTri, isLocalMode, inp.localUV, dwpX, dwpY, duvX, duvY);
    half4 fineBreakSample  = VRCSnow_SampleMaskTriplanar(inp.worldPos + float3(3.7, 1.9, 5.3), triW, inp.snowScale * 3.1, useTri, isLocalMode, inp.localUV, dwpX, dwpY, duvX, duvY);

    // 1. Building roof occlusion + custom 3D exclusion/melt boxes
    float roofExp = (inp.useRoofOcclusion > 0.5) ? VRCSnow_SampleBuildingRoofNormal(inp.worldPos, geomN) : 1.0;
    float boxExp  = VRCSnow_SampleCustomMaskBoxes(inp.worldPos, (float)maskSample.r);
    float exposure = min(roofExp, boxExp);
    if (exposure <= 0.002)
    {
        return;
    }

    // 2. Windward Snow Buildup Axis + Clean Gravity-Respecting Slope Cutoff (ZERO creepy cow-spots on vertical walls!)
    float3 windVel = VRCSnow_GetWindVelocity(float3(2.2, 0.0, 1.1));
    float windMag = length(windVel.xz);
    float2 windDir = (windMag > 0.05) ? (windVel.xz / windMag) : float2(0.0, 0.0);
    float globalWindBuildup = VRCSnow_GetWindBuildup(0.55);
    float windPush = saturate(windMag / 7.5) * globalWindBuildup * inp.windBuildupMul;
    // Physically realistic max wind-drift tilt (~17 deg) so vertical 90-deg brick walls never masquerade as flat roofs!
    float3 accumAxis = normalize(float3(-windDir.x * windPush * 0.30, 1.0, -windDir.y * windPush * 0.30));

    // NaN-safe Gram-Schmidt orthonormal tangent basis (protects meshes lacking vertex tangents from exploding VRChat Bloom!)
    float3 rawT = inp.worldTangent - geomN * dot(inp.worldTangent, geomN);
    float tLen2 = dot(rawT, rawT);
    float3 T = (tLen2 > 1e-6)
        ? (rawT * rsqrt(tLen2))
        : normalize(cross((abs(geomN.y) < 0.99) ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), geomN));
    float3 rawB = inp.worldBitangent - geomN * dot(inp.worldBitangent, geomN) - T * dot(inp.worldBitangent, T);
    float bLen2 = dot(rawB, rawB);
    float3 B = (bLen2 > 1e-6) ? (rawB * rsqrt(bLen2)) : cross(geomN, T);
    float3 detailWorldN = normalize(T * tangentNormal.x + B * tangentNormal.y + geomN * tangentNormal.z);
    float3 effectiveN = normalize(lerp(geomN, detailWorldN, 0.38));

    float verticalness = saturate(1.0 - abs(geomN.y)) * smoothstep(-0.08, 0.05, geomN.y);
    float windFacing = saturate(dot(geomN.xz, -windDir) * 0.55 + 0.45);
    float brickLedgeCatch = saturate((detailWorldN.y - geomN.y) * 2.4) * verticalness * inp.creviceFill;

    // Distinguish architectural props (snowCoverage < 1.65) from solid Houdini 3D snow caps/banks/beds (>= 1.65)
    bool isArchProp = (inp.snowCoverage < 1.65);

    // Clean gravity stability mask: upward/sloped architectural faces & narrow railings take snow cleanly;
    // strictly vertical walls & overhangs NEVER accumulate giant patchy white blotches!
    // Solid 3D Houdini snow caps/mounds (isArchProp == false) keep full snow wrap around their drooping lips.
    float dirAlign = dot(effectiveN, accumAxis);
    float gravityKeep = isArchProp ? smoothstep(0.06, 0.28, geomN.y) : 1.0;
    float slopeMask = saturate((dirAlign - inp.slopeCutoff) / max(0.04, inp.slopeFalloff)) * gravityKeep;

    // 3. Organic Multi-Scale Random Drift & Crevice-First Height-Blend + True 100% ALL-Over Full Snow Blanket!
    float thickNorm = saturate(inp.snowThickness * globalThick * 0.85);

    float baseLuma = dot((float3)albedo, float3(0.299, 0.587, 0.114));
    float mortarGroove = (1.0 - saturate(baseLuma * 1.35)) * saturate(inp.creviceFill * (0.70 + 0.55 * thickNorm));
    float creviceBias = saturate(mortarGroove * 0.72 + brickLedgeCatch * 0.48);

    // Smooth Patchy-Cobbles (globalCov ~ 1.0) <-> TRUE 100% ALL-Over Unbroken Thick Snow Blanket (globalCov >= 1.60)!
    float fullCoverBlanket = smoothstep(1.06, 1.60, globalCov);
    float globalBreakup = VRCSnow_GetBreakupBias(0.45);
    // At fullCoverBlanket == 1.0, breakup & edge erosion drop strictly to 0.0 so ALL upward snow-receiving surfaces cover 100% cleanly!
    float effBreakup = saturate(inp.breakupIntensity * (0.60 + 0.95 * globalBreakup)) * (1.0 - fullCoverBlanket);

    // Rich 3-octave stochastic drift field with contrast stretch [0.24..0.76] -> [0..1]
    float macroDrift = (float)macroDriftSample.r * 0.65 + (float)macroDriftSample.g * 0.35;
    float medDrift   = (float)maskSample.r * 0.58 + (float)maskSample.g * 0.42;
    float fineDrift  = (float)fineBreakSample.g * 0.60 + (float)fineBreakSample.r * 0.40;
    float rawNoise   = macroDrift * 0.46 + medDrift * 0.34 + fineDrift * 0.20;
    float noiseField = smoothstep(0.24, 0.76, rawNoise);

    // Gentle edge erosion (0.18 vs old 0.38 so narrow open-sky railings & handrails keep snow instead of being eaten bare!)
    float scourFactor = isArchProp ? (0.95 + 0.30 * (1.0 - geomN.y)) : 0.44;
    float edgeStability = smoothstep(0.0, 0.44, slopeMask);
    float edgeErosion = (1.0 - edgeStability) * (1.0 - fineDrift) * 0.18 * (1.0 - fullCoverBlanket);

    // Subtle wind-driven mortar/ledge frost dusting on vertical masonry ONLY (capped <= 0.22, NEVER giant opaque blotches!)
    float wallMortarFrost = isArchProp
        ? (verticalness * windFacing * saturate(mortarGroove * 0.50 + brickLedgeCatch * 0.85) * (0.35 + 0.65 * fineDrift) * accum * exposure * 0.22)
        : 0.0;

    // Strictly gate fullCoverBlanket & heightOffset by accum & exposure so accumulation and roof feathering stay smooth!
    float snowDriver = accum * effCoverage * exposure * slopeMask;
    float accumExpGate = saturate(accum * 2.2) * exposure;
    float heightSignal = snowDriver
                       + (creviceBias * (0.26 + 0.14 * thickNorm) + fullCoverBlanket * 0.92 + inp.heightOffset) * slopeMask * accumExpGate
                       - (1.0 - noiseField) * (effBreakup * scourFactor)
                       - edgeErosion;

    // Dual-stage soft-edge / solid-core accumulation curve:
    // Soft powdery frost along narrow patch rims while steep roofs & drifts stay solid opaque piled snow!
    float cutThresh = isArchProp ? lerp(0.26, 0.04, fullCoverBlanket) : 0.14;
    float sharpness = max(1.0, inp.transitionSharpness * (isArchProp ? lerp(0.75, 1.05, thickNorm) : 0.90));
    float outerFrost = saturate((heightSignal - (cutThresh - 0.06)) * (sharpness * 0.85));
    float innerCore  = saturate((heightSignal - (cutThresh + 0.02)) * (sharpness * 1.55));
    float rawThick   = smoothstep(0.0, 1.0, lerp(outerFrost, innerCore, 0.65));
    float upwardSnow = rawThick * smoothstep(0.0, 0.04, snowDriver + fullCoverBlanket * slopeMask * accum * exposure);
    float snowMask = max(upwardSnow, wallMortarFrost * saturate(windPush * 1.4 + 0.20));

    // Dedicated billowy snow-pillow height & tangent-space curvature (zero extra samplers!)
    float viewDist = length(inp.worldViewDir);
    float microFade = 1.0 - smoothstep(5.5, 18.0, viewDist);
    float snowEdgeLip = smoothstep(0.04, 0.46, snowMask) * (1.0 - smoothstep(0.46, 0.94, snowMask));
    float effMacroNormal = inp.snowNormalScale * lerp(0.62, 1.38, thickNorm) * (1.0 + snowEdgeLip * lerp(0.65, 1.55, thickNorm));
    float pillowH;
    half3 pillowTS;
    VRCSnow_EvalPillowBillow(inp.worldPos, inp.localUV, T, B, isLocalMode, inp.snowScale, viewDist, effMacroNormal, pillowH, pillowTS);

    float moundHeight = smoothstep(0.12, 0.88, pillowH * 0.56 + macroDrift * 0.24 + medDrift * 0.12 + (float)maskSample.b * 0.08);
    float snowThickness = saturate(smoothstep(0.06, 0.90, upwardSnow) * lerp(0.32, 1.0, thickNorm) * (0.34 + 0.66 * moundHeight) + fullCoverBlanket * slopeMask * thickNorm * accumExpGate * 0.42);

    // 3b. Damp Melt-Rim + Thick Snow Contact-AO Shadow on Brick/Stone Margin!
    if (inp.wetEdgeDarken > 0.01)
    {
        float dampBand = smoothstep(0.00, 0.26, heightSignal) * (1.0 - smoothstep(0.16, 0.70, snowMask)) * exposure * accum;
        float contactShadow = smoothstep(0.02, 0.24, snowMask) * (1.0 - smoothstep(0.24, 0.52, snowMask));
        float dampW = saturate(dampBand * inp.wetEdgeDarken + contactShadow * 0.45);
        albedo *= (1.0h - (half)(dampW * 0.38));
        smoothness = lerp(smoothness, max(smoothness, 0.60h), (half)(dampW * 0.55));
    }

    if (inp.iceGlazeStrength > 0.01 && snowMask < 0.85)
    {
        float glazeMask = saturate((mortarGroove * 0.65 + (1.0 - (float)maskSample.r) * 0.35) * (1.0 - snowMask) * exposure * accum * inp.iceGlazeStrength);
        albedo = lerp(albedo, albedo * half3(0.84, 0.90, 0.98), (half)(glazeMask * 0.55));
        smoothness = lerp(smoothness, 0.84h, (half)(glazeMask * 0.72));
    }

    if (snowMask <= 0.002)
    {
        return;
    }

    // 4. Dual-Scale Triplanar Snow Normals + Analytical Snow-Pillow Relief (Makes Snow Look Plush & Uneven!)
    float effMicroScale = inp.powderNormalScale * microFade;

    half3 snowNorm = VRCSnow_SampleSnowNormalsTriplanar(
        inp.worldPos,
        triW,
        inp.snowScale * 2.1,
        inp.snowScale * 14.5,
        effMacroNormal,
        effMicroScale,
        useTri,
        isLocalMode,
        inp.localUV,
        dwpX,
        dwpY,
        duvX,
        duvY);

    // Combine baked Houdini snow ripples + smooth analytical pillow curvature
    snowNorm = normalize(half3(snowNorm.xy + pillowTS.xy, max(0.18h, snowNorm.z * pillowTS.z)));

    // Thin frost conforms to cobble/brick texture; thick deep snow completely buries cobbles under plush smooth pillows!
    half flattenWeight = (half)saturate(snowThickness * saturate(inp.snowFlatten * lerp(0.45, 1.25, thickNorm)));
    half3 flattenedBase = normalize(lerp(tangentNormal, half3(0.0, 0.0, 1.0), flattenWeight));
    tangentNormal = normalize(lerp(flattenedBase, snowNorm, (half)(smoothstep(0.06, 0.84, snowMask) * lerp(0.68, 0.98, thickNorm))));

    // 4b. Persistent Avatar-Snow Footprints
    // Bug 1 Fix: Only apply 2-step POM parallax on flat non-displaced floors (inp.useFootprintPOM > 0.5)!
    // v1.5.1 Fix: Smooth slope feather (smoothstep 0.42..0.78) eliminates hard straight chops on snowbanks!
    float3 V = inp.worldViewDir / max(viewDist, 1e-4);
    // Pass-safe directional key vector (never treats ForwardAdd point light position or zero no-sun light as sun direction!)
    float3 Ldir = float3(0.32, 0.88, 0.35);
    #if defined(UNITY_PASS_FORWARDBASE)
        float dirL2 = dot(_WorldSpaceLightPos0.xyz, _WorldSpaceLightPos0.xyz);
        if (dirL2 > 1e-5) Ldir = _WorldSpaceLightPos0.xyz * rsqrt(dirL2);
    #endif
    float fpPit = 0.0;
    float fpRim = 0.0;
    float fpSelfShadow = 1.0;
    float slopeFpFade = smoothstep(0.42, 0.78, geomN.y);
    if (!isLocalMode && slopeFpFade > 0.005 && inp.footprintStrength > 0.01)
    {
        float3 sampleWorldPos = inp.worldPos;
        float2 fpSlopeXZ;
        VRCSnow_SampleFootprintTrail(sampleWorldPos, fpSlopeXZ, fpPit, fpRim);

        if (inp.useFootprintPOM > 0.5 && fpPit > 0.02 && geomN.y > 0.85)
        {
            float vY = max(0.35, abs(V.y));
            float2 viewOffsetXZ = -(V.xz / vY) * 0.032;
            sampleWorldPos.xz += viewOffsetXZ * fpPit;
            VRCSnow_SampleFootprintTrail(sampleWorldPos, fpSlopeXZ, fpPit, fpRim);
        }

        float deepDepth = VRCSnow_GetDeepSnowDepth(0.0);
        float fpGain = saturate(inp.footprintStrength * (0.48 + 0.68 * thickNorm + deepDepth * 0.35)) * slopeFpFade;
        fpPit = saturate(fpPit * fpGain);
        fpRim = saturate(fpRim * fpGain);

        if (fpPit > 0.005 || fpRim > 0.005)
        {
            float slopeAmp = 1.05 + deepDepth * 0.85;
            float3 worldSlope = float3(fpSlopeXZ.x * fpGain, 0.0, fpSlopeXZ.y * fpGain);
            tangentNormal.x += (half)(dot(worldSlope, T) * snowMask * slopeAmp);
            tangentNormal.y += (half)(dot(worldSlope, B) * snowMask * slopeAmp);
            tangentNormal = normalize(tangentNormal);

            fpSelfShadow = VRCSnow_EvalFootprintSelfShadow(sampleWorldPos, Ldir, fpPit, fpRim);
            fpSelfShadow *= lerp(1.0, 1.0 - fpPit * 0.28, saturate(deepDepth));

            float thinScuff = saturate(1.0 - accum * 1.25) * 0.35 * (1.0 - saturate(deepDepth * 2.0));
            snowMask *= (1.0 - fpPit * thinScuff);
        }
    }

    float3 finalWorldN = normalize(T * tangentNormal.x + B * tangentNormal.y + geomN * tangentNormal.z);

    // 5. Luminous Multi-Scattered Powder Snow Albedo + Ambient/Night-Visible Pillow Undulation Relief!
    // Combines directional lighting WITH ambient sky-hemisphere & multi-scale snow-mound crest/valley depth,
    // so snow reads as soft, bumpy, accumulated pillows even in dark/baked night worlds with weak or no sun!
    float shadowWrap = saturate(dot(finalWorldN, Ldir) * 0.48 + 0.52);
    float3 skyKeyDir = normalize(float3(-windDir.x * 0.34 + 0.28, 0.84, -windDir.y * 0.34 + 0.22));
    float pillowTilt = saturate(dot(finalWorldN, skyKeyDir) * 0.65 + 0.35);
    float pillowShade = smoothstep(0.10, 0.92, saturate(moundHeight * 0.54 + pillowTilt * 0.36 + (float)maskSample.b * 0.10));
    float reliefStrength = saturate(inp.snowNormalScale * 0.62) * lerp(0.55, 1.05, thickNorm);
    float pillowAO = lerp(1.0, lerp(0.84, 1.05, pillowShade), saturate(reliefStrength));
    float edgeCushionLift = smoothstep(0.18, 0.72, snowMask) * (1.0 - smoothstep(0.72, 0.98, snowMask)) * 0.055 * thickNorm;
    half3 snowTint = lerp((half3)inp.snowShadowTint, (half3)inp.snowColor, (half)saturate(0.46 + 0.54 * shadowWrap * pillowAO));

    // Soft bright crests on puffy snow pillows vs gently cool recessed valleys (multi-scattered snow never turns blotchy dark)
    half thicknessLift = (half)(lerp(0.90, 1.06, saturate(snowThickness * 0.62 + pillowShade * 0.38)) + edgeCushionLift);

    // Oren-Nayar / Velvet grazing retroreflection of porous snow grains (neutral snow tint, avoids neon-cyan shift)
    float nv = saturate(dot(finalWorldN, V));
    float velvetFactor = pow(max(1e-4, 1.0 - nv), 2.2) * saturate(inp.snowVelvet) * (0.50 + 0.50 * shadowWrap);
    half3 velvetLift = lerp(half3(1.0, 1.0, 1.0), half3(1.10, 1.11, 1.13), (half)velvetFactor);

    half3 erosionVar = lerp((half3)0.91, (half3)1.06, (half)((float)maskSample.g * 0.52 + (float)fineBreakSample.r * 0.48));
    half3 targetSnowAlbedo = snowTint * erosionVar * velvetLift * thicknessLift;

    // Pressed boot crater cools & darkens with directional self-shadowing; disturbed powder rim lifts softly!
    half3 compressedPitCol = (half3)inp.snowShadowTint * (half)(0.56 + 0.16 * fpSelfShadow);
    targetSnowAlbedo = lerp(targetSnowAlbedo, compressedPitCol, (half)saturate(fpPit * 0.72 + (1.0 - fpSelfShadow) * 0.55));
    targetSnowAlbedo *= (1.0h + (half)(fpRim * 0.065));

    albedo = lerp(albedo, targetSnowAlbedo, (half)snowMask);
    metallic = lerp(metallic, 0.0h, (half)snowMask);
    half targetSmooth = lerp((half)inp.snowSmoothness, 0.28h, (half)(fpPit * 0.60));
    smoothness = lerp(smoothness, targetSmooth, (half)snowMask);

    // 6. Luminous Snow Multiple-Scattering Depth + Chermain (2020) Physically-Based Procedural Glint BRDF!
    #if defined(UNITY_PASS_FORWARDBASE)
        float sssBoost = VRCSnow_GetSubsurfaceBoost(1.0);
        float backScatter = pow(saturate(dot(-V, Ldir) * 0.5 + 0.5), 2.6);
        float grazing = pow(max(1e-4, 1.0 - nv), 2.8);
        half3 safeAmbSH;
        #if defined(LIGHTPROBE_SH)
            safeAmbSH = max(half3(0.0, 0.0, 0.0), ShadeSH9(half4(finalWorldN, 1.0)));
        #else
            safeAmbSH = max(half3(0.0, 0.0, 0.0), (half3)UNITY_LIGHTMODEL_AMBIENT.rgb);
        #endif
        half3 sceneLightRef = saturate(_LightColor0.rgb * 0.58 + safeAmbSH * 0.48);
        half3 sssGlow = lerp((half3)inp.snowShadowTint, (half3)inp.snowColor, 0.35h) * sceneLightRef
                      * (half)((0.28 + backScatter * 0.42 + grazing * 0.38) * inp.sssStrength * sssBoost * lerp(0.65, 1.28, thickNorm) * 0.14 * snowMask * (1.0 - fpPit * 0.65));
        sssGlow = min(sssGlow, half3(0.095, 0.102, 0.115));

        half3 sparkle = VRCSnow_EvalChermainGlintBRDF(
            inp.worldPos,
            T,
            B,
            finalWorldN,
            V,
            (float)maskSample.a,
            inp.glimmerDensity,
            inp.glimmerThreshold,
            inp.glimmerIntensity,
            worldFootprint);

        snowEmission = sssGlow + sparkle * (half)(snowMask * snowMask * (1.0 - fpPit * 0.45));
    #else
        snowEmission = half3(0.0, 0.0, 0.0);
    #endif
}

#endif // VRCSNOW_SURFACE_ACCUMULATION_INCLUDED
