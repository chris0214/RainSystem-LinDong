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
// Triplanar / Planar Shared-Sampler Helpers (Zero Stretching on 45-deg & Vertical Props!)
// ============================================================================
inline half4 VRCSnow_SampleMaskTriplanar(float3 worldPos, float3 triW, float scale, bool useTriplanar, bool isLocalMode, float2 localUV)
{
    half4 res = half4(0.5, 0.5, 0.5, 0.5);
    if (isLocalMode)
    {
        res = UNITY_SAMPLE_TEX2D(_SnowMaskTex, localUV * (5.0 * scale));
    }
    else if (!useTriplanar || triW.y > 0.94)
    {
        res = UNITY_SAMPLE_TEX2D(_SnowMaskTex, worldPos.xz * scale);
    }
    else
    {
        half4 mx = UNITY_SAMPLE_TEX2D(_SnowMaskTex, worldPos.zy * scale);
        half4 my = UNITY_SAMPLE_TEX2D(_SnowMaskTex, worldPos.xz * scale);
        half4 mz = UNITY_SAMPLE_TEX2D(_SnowMaskTex, worldPos.xy * scale);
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
    float2 localUV)
{
    half3 macroN;
    half3 microN;

    if (isLocalMode)
    {
        float2 uv = localUV * 5.0;
        macroN = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowNormalTex, _SnowMaskTex, uv * macroScale), macroStrength);
        microN = (microStrength > 0.01)
            ? UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowPowderNormalTex, _SnowMaskTex, uv * microScale), microStrength)
            : half3(0.0, 0.0, 1.0);
    }
    else if (!useTriplanar || triW.y > 0.94)
    {
        macroN = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowNormalTex, _SnowMaskTex, worldPos.xz * macroScale), macroStrength);
        microN = (microStrength > 0.01)
            ? UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowPowderNormalTex, _SnowMaskTex, worldPos.xz * microScale), microStrength)
            : half3(0.0, 0.0, 1.0);
    }
    else
    {
        half3 nx = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowNormalTex, _SnowMaskTex, worldPos.zy * macroScale), macroStrength);
        half3 ny = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowNormalTex, _SnowMaskTex, worldPos.xz * macroScale), macroStrength);
        half3 nz = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowNormalTex, _SnowMaskTex, worldPos.xy * macroScale), macroStrength);
        macroN = normalize(nx * (half)triW.x + ny * (half)triW.y + nz * (half)triW.z);

        if (microStrength > 0.01)
        {
            half3 px = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowPowderNormalTex, _SnowMaskTex, worldPos.zy * microScale), microStrength);
            half3 py = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowPowderNormalTex, _SnowMaskTex, worldPos.xz * microScale), microStrength);
            half3 pz = UnpackScaleNormal(UNITY_SAMPLE_TEX2D_SAMPLER(_SnowPowderNormalTex, _SnowMaskTex, worldPos.xy * microScale), microStrength);
            microN = normalize(px * (half)triW.x + py * (half)triW.y + pz * (half)triW.z);
        }
        else
        {
            microN = half3(0.0, 0.0, 1.0);
        }
    }

    // RNM / Whiteout micro-normal combination preserves sharp fine powder grain over macro drifts
    return normalize(half3(macroN.xy + microN.xy, max(0.15h, macroN.z * microN.z)));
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
    half4 marg = UNITY_SAMPLE_TEX2D_SAMPLER(_SnowGlintDictTex, _SnowMaskTex, float2(u, v));
    return dot((float4)marg, chWeights) * 2.6;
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
    float intensity)
{
    float globalGlimmer = VRCSnow_GetGlimmerScale(1.0);
    float effInt = intensity * globalGlimmer;
    if (effInt <= 0.005)
    {
        return half3(0.0, 0.0, 0.0);
    }

    // World-space pixel footprint drives exact Chermain LOD (log2 N facets per pixel!)
    float footprint = max(length(ddx(worldPos)), length(ddy(worldPos)));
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
        float3 Ldir = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));
        float ndl = saturate(dot(worldN, Ldir));
        if (ndl > 0.01)
        {
            float3 Hdir = normalize(Ldir + V);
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

        // 4-Point-Light warm streetlamp & campfire ice-crystal glints (strictly guarded by VERTEXLIGHT_ON!)
        #if defined(VERTEXLIGHT_ON)
        if (VRCSnow_GetQualityTier() < 1.5)
        {
            float4 dx = unity_4LightPosX0 - worldPos.x;
            float4 dy = unity_4LightPosY0 - worldPos.y;
            float4 dz = unity_4LightPosZ0 - worldPos.z;
            float4 distSq = max(0.30, dx * dx + dy * dy + dz * dz);
            float4 atten = 1.0 / (1.0 + distSq * (unity_4LightAtten0 * 1.15 + 0.08));

            [unroll]
            for (int k = 0; k < 4; k++)
            {
                if (atten[k] > 0.025)
                {
                    float3 Lk = normalize(float3(dx[k], dy[k], dz[k]));
                    float ndlk = saturate(dot(worldN, Lk));
                    if (ndlk > 0.01)
                    {
                        float3 Hk = normalize(Lk + V);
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
    #endif

    float viewFade = 0.35 + 0.65 * saturate(dot(worldN, V) * 0.65 + 0.35);
    return min(sparkleCol * (effInt * viewFade), half3(1.35, 1.45, 1.65));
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

    float accum = VRCSnow_GetAccumulation(inp.localSnowFallback);
    float globalCov = VRCSnow_GetGlobalCoverage(1.0);
    float globalThick = VRCSnow_GetGlobalThickness(0.75);
    float effCoverage = inp.snowCoverage * globalCov;
    if (accum <= 0.002 || effCoverage <= 0.002)
    {
        return;
    }

    float3 geomN = normalize(inp.worldGeomNormal);
    bool isLocalMode = (inp.useLocalUV > 0.5);
    bool useTri = (inp.useTriplanar > 0.5) && !isLocalMode;

    // Crisp triplanar projection weights (eliminates stretching on 45-deg & vertical brick/stone faces!)
    float3 triW = pow(abs(geomN), 4.0);
    triW /= max(dot(triW, float3(1.0, 1.0, 1.0)), 1e-4);

    // Sample 3-octave packed snow masks (macro wind-scour drifts + medium pillows + crisp granular breakup!)
    half4 macroDriftSample = VRCSnow_SampleMaskTriplanar(inp.worldPos + float3(11.3, 4.7, 7.1), triW, inp.snowScale * 0.46, useTri, isLocalMode, inp.localUV);
    half4 maskSample       = VRCSnow_SampleMaskTriplanar(inp.worldPos, triW, inp.snowScale, useTri, isLocalMode, inp.localUV);
    half4 fineBreakSample  = VRCSnow_SampleMaskTriplanar(inp.worldPos + float3(3.7, 1.9, 5.3), triW, inp.snowScale * 3.1, useTri, isLocalMode, inp.localUV);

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

    // Gentle bump-normal coupling so cobbles & stone tops hold snow organically without triggering wall blotches
    float3 T = normalize(inp.worldTangent);
    float3 B = normalize(inp.worldBitangent);
    float3 detailWorldN = normalize(T * tangentNormal.x + B * tangentNormal.y + geomN * tangentNormal.z);
    float3 effectiveN = normalize(lerp(geomN, detailWorldN, 0.38));

    float verticalness = saturate(1.0 - abs(geomN.y));
    float windFacing = saturate(dot(geomN.xz, -windDir) * 0.55 + 0.45);
    float brickLedgeCatch = saturate((detailWorldN.y - geomN.y) * 2.4) * verticalness * inp.creviceFill;

    // Distinguish architectural props (snowCoverage < 1.65) from solid Houdini 3D snow caps/banks/beds (>= 1.65)
    bool isArchProp = (inp.snowCoverage < 1.65);

    // Clean gravity stability mask: upward/sloped architectural faces take full snow blankets;
    // strictly vertical walls & overhangs NEVER accumulate giant patchy white blotches!
    // Solid 3D Houdini snow caps/mounds (isArchProp == false) keep full snow wrap around their drooping lips.
    float dirAlign = dot(effectiveN, accumAxis);
    float gravityKeep = isArchProp ? smoothstep(0.08, 0.34, geomN.y) : 1.0;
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

    // Rich 3-octave stochastic drift field with contrast stretch [0.28..0.72] -> [0..1]
    float macroDrift = (float)macroDriftSample.r * 0.65 + (float)macroDriftSample.g * 0.35;
    float medDrift   = (float)maskSample.r * 0.58 + (float)maskSample.g * 0.42;
    float fineDrift  = (float)fineBreakSample.g * 0.60 + (float)fineBreakSample.r * 0.40;
    float rawNoise   = macroDrift * 0.46 + medDrift * 0.34 + fineDrift * 0.20;
    float noiseField = smoothstep(0.28, 0.72, rawNoise);

    float scourFactor = isArchProp ? (1.05 + 0.38 * (1.0 - geomN.y)) : 0.46;
    float edgeStability = smoothstep(0.0, 0.52, slopeMask);
    float edgeErosion = (1.0 - edgeStability) * (1.0 - fineDrift) * 0.38 * (1.0 - fullCoverBlanket);

    // Subtle wind-driven mortar/ledge frost dusting on vertical masonry ONLY (capped <= 0.22, NEVER giant opaque blotches!)
    float wallMortarFrost = isArchProp
        ? (verticalness * windFacing * saturate(mortarGroove * 0.50 + brickLedgeCatch * 0.85) * (0.35 + 0.65 * fineDrift) * accum * exposure * 0.22)
        : 0.0;

    // Strictly gate fullCoverBlanket by slopeMask so FULL coverage blankets 100% of upward ground, slopes & rooftops
    // with ZERO bare gaps, while vertical walls stay honest clean brick/wood!
    float snowDriver = accum * effCoverage * exposure * slopeMask;
    float heightSignal = snowDriver
                       + (creviceBias * (0.26 + 0.14 * thickNorm) + fullCoverBlanket * 0.92 + inp.heightOffset) * slopeMask
                       - (1.0 - noiseField) * (effBreakup * scourFactor)
                       - edgeErosion;

    float cutThresh = isArchProp ? lerp(0.30, 0.04, fullCoverBlanket) : 0.14;
    float sharpness = max(1.0, inp.transitionSharpness * (isArchProp ? lerp(0.84, 1.25, thickNorm) : 1.0));
    float rawThick = saturate((heightSignal - cutThresh) * sharpness);
    float upwardSnow = rawThick * smoothstep(0.0, 0.04, snowDriver + fullCoverBlanket * slopeMask * accum * exposure);
    float snowMask = max(upwardSnow, wallMortarFrost * saturate(windPush * 1.4 + 0.20));
    // Dedicated pillow thickness metric (0 = thin dusted rim, 1 = plush thick snow blanket)
    float snowThickness = saturate(smoothstep(0.06, 0.90, upwardSnow) * lerp(0.32, 1.0, thickNorm) * (0.48 + 0.52 * macroDrift) + fullCoverBlanket * slopeMask * thickNorm * 0.42);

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

    // 4. Dual-Scale Triplanar Snow Normals + Cushioned Snow-Edge Bevel Relief (Makes Snow Look 2-4cm Thick!)
    float viewDist = length(inp.worldViewDir);
    float microFade = 1.0 - smoothstep(5.5, 18.0, viewDist);
    float effMicroScale = inp.powderNormalScale * microFade;

    // Along transition rim (snowEdgeLip), boost pillowy macro normal proportionally to snow thickness!
    float snowEdgeLip = smoothstep(0.04, 0.46, snowMask) * (1.0 - smoothstep(0.46, 0.94, snowMask));
    float effMacroNormal = inp.snowNormalScale * lerp(0.62, 1.38, thickNorm) * (1.0 + snowEdgeLip * lerp(0.65, 1.55, thickNorm));

    half3 snowNorm = VRCSnow_SampleSnowNormalsTriplanar(
        inp.worldPos,
        triW,
        inp.snowScale * 2.1,
        inp.snowScale * 14.5,
        effMacroNormal,
        effMicroScale,
        useTri,
        isLocalMode,
        inp.localUV);

    // Thin frost conforms to cobble/brick texture; thick deep snow completely buries cobbles under plush smooth pillows!
    half flattenWeight = (half)saturate(snowThickness * saturate(inp.snowFlatten * lerp(0.45, 1.25, thickNorm)));
    half3 flattenedBase = normalize(lerp(tangentNormal, half3(0.0, 0.0, 1.0), flattenWeight));
    tangentNormal = normalize(lerp(flattenedBase, snowNorm, (half)(smoothstep(0.06, 0.84, snowMask) * lerp(0.68, 0.98, thickNorm))));

    // 4b. Persistent Avatar-Snow Footprints
    // Bug 1 Fix: Only apply 2-step POM parallax on flat non-displaced floors (inp.useFootprintPOM > 0.5)!
    // v1.5.1 Fix: Smooth slope feather (smoothstep 0.42..0.78) eliminates hard straight chops on snowbanks!
    float3 V = inp.worldViewDir / max(viewDist, 1e-4);
    float3 Ldir = normalize(_WorldSpaceLightPos0.xyz + float3(0.0, 0.001, 0.0));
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

    // 5. Luminous Multi-Scattered Powder Snow Albedo + Snow Velvet Backscatter (ZERO Dark Lead-Grey Slabs!)
    float shadowWrap = saturate(dot(finalWorldN, Ldir) * 0.42 + 0.58);
    float pillowAO = lerp(0.74, 1.0, (float)maskSample.b * 0.62 + (float)macroDriftSample.b * 0.38);
    half3 snowTint = lerp((half3)inp.snowShadowTint, (half3)inp.snowColor, (half)(0.54 + 0.46 * shadowWrap * pillowAO));

    // Subtle bright crest lift on thick puffy snow pillows vs slightly cooler translucent thin rim
    half thicknessLift = (half)lerp(0.92, 1.05, snowThickness);

    // Oren-Nayar / Velvet grazing retroreflection of porous snow grains (keeps angled overcast snow bright & soft!)
    float nv = saturate(dot(finalWorldN, V));
    float velvetFactor = pow(1.0 - nv, 2.1) * saturate(inp.snowVelvet) * (0.55 + 0.45 * shadowWrap);
    half3 velvetLift = lerp(half3(1.0, 1.0, 1.0), half3(1.14, 1.16, 1.19), (half)velvetFactor);

    half3 erosionVar = lerp((half3)0.95, (half3)1.04, (half)((float)maskSample.g * 0.55 + (float)fineBreakSample.r * 0.45));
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
        float grazing = pow(1.0 - nv, 2.8);
        half3 sceneLightRef = saturate(_LightColor0.rgb * 0.58 + max(half3(0.08, 0.10, 0.13), ShadeSH9(half4(finalWorldN, 1.0))) * 0.48);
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
            inp.glimmerIntensity);

        snowEmission = sssGlow + sparkle * (half)(snowMask * snowMask * (1.0 - fpPit * 0.45));
    #else
        snowEmission = half3(0.0, 0.0, 0.0);
    #endif
}

#endif // VRCSNOW_SURFACE_ACCUMULATION_INCLUDED
