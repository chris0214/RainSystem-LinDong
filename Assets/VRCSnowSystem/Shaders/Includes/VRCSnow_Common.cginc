#ifndef VRCSNOW_COMMON_INCLUDED
#define VRCSNOW_COMMON_INCLUDED

#include "UnityCG.cginc"

// ============================================================================
// VRChat Global Snow Weather Uniforms (MUST start with _Udon for VRCShader API!)
// Completely isolated from _UdonVRCRain_* so both sister packages coexist cleanly.
// ============================================================================
// x: snowIntensity (0..1), y: snowAccumulation (0..1), z: driftIntensity (0..1), w: controllerActive (0 or 1)
float4 _UdonVRCSnow_Params;

// xyz: world-space wind velocity (m/s), w: turbulence / chaos multiplier (0..2)
float4 _UdonVRCSnow_Wind;

// rgb: winter sky / snow ambient tint, a: subsurface backlight scattering boost
float4 _UdonVRCSnow_SkyTint;

// x: snowDensityMultiplier (0.2..6.0), y: windBuildupWeight (0..1),
// z: globalGlimmerIntensity (0..2), w: globalBreakupContrast (0..1)
float4 _UdonVRCSnow_Style;

// x: globalSnowCoverage (0..2, 1.0=natural patchy cobbles, 1.6+=100% full snow blanket),
// y: globalSnowThickness (0..2, 0.3=thin frost, 0.75=balanced, 1.5+=deep thick snow blanket),
// z: deepSnowDepthMeters (0..1.0m extreme waist-deep snowpack),
// w: activeFlag & walkMode (0 = inactive, 1 = active Wade-Through 趟雪开深沟, 2 = active Walk-On-Top 踩在厚雪顶上)
float4 _UdonVRCSnow_Cover;

// Local per-player runtime quality tier (0 = Ultra, 1 = Balanced, 2 = VR Lite)
float _UdonVRCSnow_QualityTier;

// Unity Edit-Mode SceneView-only NoSnowBlocker visibility flag (strictly 0 in GameView, Play Mode & VRChat!)
float _UdonVRCSnow_ShowBlockersInEditor;

// Overhead Orthographic Roof-Occlusion Depth Map
// x: snapped camX, y: camTopY, z: snapped camZ, w: invOrthoDiameter (1 / (2 * orthoSize), 0 = disabled)
float4 _UdonVRCSnow_OccOrigin;

// x: nearClip, y: farClip, z: surfaceBias, w: verticalSoftness
float4 _UdonVRCSnow_OccRange;

// Non-stereo 2D depth RenderTexture from overhead orthographic camera
sampler2D_float _UdonVRCSnow_OccDepthTex;
float4 _UdonVRCSnow_OccDepthTex_TexelSize;

// Up to 4 Dynamic 3D Snow Exclusion / Melt Mask Boxes (EasySnow BP_EasySnowMask equivalent!)
// Pos: xyz = world center, w = Y-axis rotation in radians
// Ext: xyz = half extents (hx, hy, hz), w = edge falloff in meters (<= 0 means inactive)
float4 _UdonVRCSnow_MaskPos0;
float4 _UdonVRCSnow_MaskExt0;
float4 _UdonVRCSnow_MaskPos1;
float4 _UdonVRCSnow_MaskExt1;
float4 _UdonVRCSnow_MaskPos2;
float4 _UdonVRCSnow_MaskExt2;
float4 _UdonVRCSnow_MaskPos3;
float4 _UdonVRCSnow_MaskExt3;

// Persistent Multiplayer Avatar-Snow Footprint Deformation Map (24m x 24m World-Locked Sliding Window)
// R: compressed footprint pit depth (0..1), G: pushed-out raised snow rim ridge (0..1)
sampler2D _UdonVRCSnow_TrailTex;
float4 _UdonVRCSnow_TrailTex_TexelSize;
// xyz: world-snapped center (y = local player foot ground height), w: invSpan (1 / 24m, 0 = disabled)
float4 _UdonVRCSnow_TrailOrigin;
// xy: texel-snapped UV scroll delta, z: per-frame snow refill decay, w: activeWeight (< -0.5 clears buffer)
float4 _UdonVRCSnow_TrailDeltaUV;
// Up to 8 active player foot / seated body contact stamps (x: worldX, y: bootYawRad or 999=circular seat, z: worldZ, w: radiusMeters, <= 0 inactive)
float4 _UdonVRCSnow_Stamp0;
float4 _UdonVRCSnow_Stamp1;
float4 _UdonVRCSnow_Stamp2;
float4 _UdonVRCSnow_Stamp3;
float4 _UdonVRCSnow_Stamp4;
float4 _UdonVRCSnow_Stamp5;
float4 _UdonVRCSnow_Stamp6;
float4 _UdonVRCSnow_Stamp7;

// ============================================================================
// Safe Accessors (gracefully fall back to local material defaults if controller absent)
// ============================================================================
inline float VRCSnow_GetIntensity(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? saturate(_UdonVRCSnow_Params.x) : localFallback;
}

inline float VRCSnow_GetAccumulation(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? saturate(_UdonVRCSnow_Params.y) : localFallback;
}

inline float VRCSnow_GetDriftIntensity(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? saturate(_UdonVRCSnow_Params.z) : localFallback;
}

inline float3 VRCSnow_GetWindVelocity(float3 localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? _UdonVRCSnow_Wind.xyz : localFallback;
}

inline float VRCSnow_GetTurbulence(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? max(0.0, _UdonVRCSnow_Wind.w) : localFallback;
}

inline float3 VRCSnow_GetSkyTint(float3 localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? _UdonVRCSnow_SkyTint.rgb : localFallback;
}

inline float VRCSnow_GetSubsurfaceBoost(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? max(0.0, _UdonVRCSnow_SkyTint.a) : localFallback;
}

inline float VRCSnow_GetDensityMul(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Style.x > 0.01) ? _UdonVRCSnow_Style.x : localFallback;
}

inline float VRCSnow_GetWindBuildup(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? saturate(_UdonVRCSnow_Style.y) : localFallback;
}

inline float VRCSnow_GetGlimmerScale(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? max(0.0, _UdonVRCSnow_Style.z) : localFallback;
}

inline float VRCSnow_GetBreakupBias(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5) ? saturate(_UdonVRCSnow_Style.w) : localFallback;
}

inline float VRCSnow_GetGlobalCoverage(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 0.5) ? clamp(_UdonVRCSnow_Cover.x, 0.0, 4.0) : localFallback;
}

inline float VRCSnow_GetGlobalThickness(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 0.5) ? clamp(_UdonVRCSnow_Cover.y, 0.0, 4.0) : localFallback;
}

inline float VRCSnow_GetDeepSnowDepth(float localFallback)
{
    return (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 0.5) ? clamp(_UdonVRCSnow_Cover.z, 0.0, 1.25) : localFallback;
}

// 0.0 = Wade-Through (趟雪埋腿开深沟), 1.0 = Walk-On-Top (踩在厚雪顶上)
inline float VRCSnow_GetDeepSnowWalkMode()
{
    return (_UdonVRCSnow_Params.w > 0.5 && _UdonVRCSnow_Cover.w > 1.5) ? 1.0 : 0.0;
}

inline float VRCSnow_GetQualityTier()
{
    return (_UdonVRCSnow_Params.w > 0.5) ? _UdonVRCSnow_QualityTier : 0.0;
}

// ============================================================================
// Internal Depth Tap Helper (handles Reversed-Z cleanly across D3D11 / OpenGL)
// ============================================================================
inline float VRCSnow_DecodeOccDepthToTopY(float2 uv, out float validHit)
{
    float rawDepth = tex2Dlod(_UdonVRCSnow_OccDepthTex, float4(saturate(uv), 0.0, 0.0)).r;

    #if defined(UNITY_REVERSED_Z)
        float lin01 = 1.0 - rawDepth;
    #else
        float lin01 = rawDepth;
    #endif

    if (lin01 >= 0.998)
    {
        validHit = 0.0;
        return -99999.0;
    }

    validHit = 1.0;
    float distFromCam = lerp(_UdonVRCSnow_OccRange.x, _UdonVRCSnow_OccRange.y, lin01);
    return _UdonVRCSnow_OccOrigin.y - distFromCam;
}

// ============================================================================
// Overhead Exposed Surface Height Lookup (used by DriftingSnow & GpuSnowVolume!)
// Returns 1.0 when a solid open-sky surface exists under worldXZ (outputs surfaceY).
// Automatically snaps onto plazas, terrain, AND rooftops — NEVER onto indoor floors!
// ============================================================================
inline float VRCSnow_SampleOverheadSurfaceY(float2 worldXZ, out float surfaceY)
{
    surfaceY = 0.0;
    float invDiam = _UdonVRCSnow_OccOrigin.w;
    if (invDiam <= 1e-5)
    {
        return 0.0;
    }

    float2 uv;
    uv.x = (worldXZ.x - _UdonVRCSnow_OccOrigin.x) * invDiam + 0.5;
    uv.y = (worldXZ.y - _UdonVRCSnow_OccOrigin.z) * invDiam + 0.5;

    float2 edgeDist = min(uv, 1.0 - uv);
    float boundsMask = step(0.015, min(edgeDist.x, edgeDist.y));
    if (boundsMask <= 0.5)
    {
        return 0.0;
    }

    float validHit = 0.0;
    float topY = VRCSnow_DecodeOccDepthToTopY(uv, validHit);
    surfaceY = topY;
    return validHit * boundsMask;
}

inline float VRCSnow_EvalSingleOccExposure(float2 uv, float worldY, float bias, float softness)
{
    float validHit = 0.0;
    float roofTopY = VRCSnow_DecodeOccDepthToTopY(uv, validHit);
    if (validHit < 0.5)
    {
        return 1.0;
    }
    return saturate((worldY - (roofTopY - bias - softness)) / max(softness, 1e-4));
}

// ============================================================================
// Custom 3D Snow Exclusion / Melt Mask Zones (up to 4 OBB boxes with soft breakup)
// Returns 1.0 outside mask zones (snow allowed), 0.0 inside mask zones (snow cleared).
// ============================================================================
inline float VRCSnow_EvalSingleMaskBox(float3 worldPos, float4 maskPos, float4 maskExt, float breakupNoise)
{
    float falloff = maskExt.w;
    if (falloff <= 0.001)
    {
        return 1.0;
    }

    float3 rel = worldPos - maskPos.xyz;
    float s, c;
    // Unity left-handed Y-up inverse of Quaternion.Euler(0, +yaw, 0):
    // localX = rel.x * cos(yaw) - rel.z * sin(yaw), localZ = rel.x * sin(yaw) + rel.z * cos(yaw)
    sincos(maskPos.w, s, c);
    float3 localP = float3(
        rel.x * c - rel.z * s,
        rel.y,
        rel.x * s + rel.z * c
    );

    float3 q = abs(localP) - maskExt.xyz;
    // Signed distance to oriented box (negative inside, positive outside)
    float signedDist = length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0);
    float noisyDist = signedDist + (breakupNoise - 0.5) * falloff * 0.65;
    return smoothstep(-falloff * 0.5, falloff * 0.5, noisyDist);
}

inline float VRCSnow_SampleCustomMaskBoxes(float3 worldPos, float breakupNoise)
{
    float m = 1.0;
    m = min(m, VRCSnow_EvalSingleMaskBox(worldPos, _UdonVRCSnow_MaskPos0, _UdonVRCSnow_MaskExt0, breakupNoise));
    m = min(m, VRCSnow_EvalSingleMaskBox(worldPos, _UdonVRCSnow_MaskPos1, _UdonVRCSnow_MaskExt1, breakupNoise));
    m = min(m, VRCSnow_EvalSingleMaskBox(worldPos, _UdonVRCSnow_MaskPos2, _UdonVRCSnow_MaskExt2, breakupNoise));
    m = min(m, VRCSnow_EvalSingleMaskBox(worldPos, _UdonVRCSnow_MaskPos3, _UdonVRCSnow_MaskExt3, breakupNoise));
    return m;
}

// ============================================================================
// Overhead Height-Depth Roof Occlusion (Sub-Texel Bilinear + Concentric Ring PCF)
// Eliminates both diagonal staircase aliasing AND coarse world-space hash grain!
// Returns 1.0 when exposed to open sky, 0.0 when sheltered under a roof/ceiling.
// ============================================================================
inline float VRCSnow_EvalBilinearOccExposure(float2 uv, float worldY, float bias, float softness, float2 texelSize)
{
    float2 invTexel = 1.0 / max(texelSize, float2(1e-5, 1e-5));
    float2 texCoord = uv * invTexel - 0.5;
    float2 baseIdx  = floor(texCoord);
    float2 f        = frac(texCoord);
    // Smooth Hermite interpolation prevents linear kinks along diagonal roofs
    f = f * f * (3.0 - 2.0 * f);

    float2 uv00 = (baseIdx + float2(0.5, 0.5)) * texelSize;
    float2 uv10 = uv00 + float2(texelSize.x, 0.0);
    float2 uv01 = uv00 + float2(0.0, texelSize.y);
    float2 uv11 = uv00 + texelSize;

    float e00 = VRCSnow_EvalSingleOccExposure(uv00, worldY, bias, softness);
    float e10 = VRCSnow_EvalSingleOccExposure(uv10, worldY, bias, softness);
    float e01 = VRCSnow_EvalSingleOccExposure(uv01, worldY, bias, softness);
    float e11 = VRCSnow_EvalSingleOccExposure(uv11, worldY, bias, softness);

    return lerp(lerp(e00, e10, f.x), lerp(e01, e11, f.x), f.y);
}

inline float VRCSnow_SampleBuildingRoofNormal(float3 worldPos, float3 worldNormal)
{
    float invDiam = _UdonVRCSnow_OccOrigin.w;
    if (invDiam <= 1e-5)
    {
        return 1.0;
    }

    float horizFactor = saturate(1.0 - abs(worldNormal.y));
    float2 horizN = worldNormal.xz;
    float horizLen = length(horizN);
    // Tight 0.08m lateral bias avoids pushing sheltered dormers/valleys out past overhanging eaves
    float2 normBiasXZ = (horizLen > 1e-4) ? ((horizN / max(horizLen, 1e-5)) * (horizFactor * 0.08)) : float2(0.0, 0.0);

    float2 uv;
    uv.x = (worldPos.x + normBiasXZ.x - _UdonVRCSnow_OccOrigin.x) * invDiam + 0.5;
    uv.y = (worldPos.z + normBiasXZ.y - _UdonVRCSnow_OccOrigin.z) * invDiam + 0.5;

    float2 edgeDist = min(uv, 1.0 - uv);
    float boundsFade = saturate(min(edgeDist.x, edgeDist.y) * 16.0);
    if (boundsFade <= 0.001)
    {
        return 1.0;
    }

    float2 texel = (_UdonVRCSnow_OccDepthTex_TexelSize.x > 1e-5)
        ? _UdonVRCSnow_OccDepthTex_TexelSize.xy
        : float2(1.0 / 2048.0, 1.0 / 2048.0);
    float worldSpan = 1.0 / max(invDiam, 1e-5);
    float texelWorld = worldSpan * max(texel.x, texel.y);

    // v1.2.4 Tight Slope-Adaptive Receiver Bias:
    // - Flat sheltered surfaces (indoor floors, lower railings, benches) get tight ~0.30m total margin -> ZERO leak!
    // - Steep 45-65 deg exposed pitched roofs gain exact texel-rise compensation -> ZERO self-occlusion holes!
    float upWeight = smoothstep(0.15, 0.55, worldNormal.y);
    float nyClamped = max(worldNormal.y, 0.25);
    float slopeTan = min(2.4, sqrt(max(0.0, 1.0 - worldNormal.y * worldNormal.y)) / nyClamped);
    float slopeSelfOccBias = min(0.22, slopeTan * texelWorld * 1.4) * upWeight;

    float bias     = lerp(0.02, max(0.04, _UdonVRCSnow_OccRange.z * 0.45), upWeight) + slopeSelfOccBias;
    float softness = lerp(0.08, max(0.05, _UdonVRCSnow_OccRange.w * 0.50), upWeight);

    // Core bilinear sample strictly gates ring softening so open sky beside narrow railings/eaves NEVER leaks underneath!
    float core = VRCSnow_EvalBilinearOccExposure(uv, worldPos.y, bias, softness, texel);
    float2 rOff = texel * 1.15;
    float ring = (
        VRCSnow_EvalSingleOccExposure(uv + float2( rOff.x,  rOff.y), worldPos.y, bias, softness) +
        VRCSnow_EvalSingleOccExposure(uv + float2(-rOff.x,  rOff.y), worldPos.y, bias, softness) +
        VRCSnow_EvalSingleOccExposure(uv + float2( rOff.x, -rOff.y), worldPos.y, bias, softness) +
        VRCSnow_EvalSingleOccExposure(uv + float2(-rOff.x, -rOff.y), worldPos.y, bias, softness)
    ) * 0.25;

    float exposed = core * (0.70 + 0.30 * ring);
    return lerp(1.0, saturate(exposed), boundsFade);
}

inline float VRCSnow_SampleBuildingRoofFast(float3 worldPos)
{
    float invDiam = _UdonVRCSnow_OccOrigin.w;
    if (invDiam <= 1e-5)
    {
        return 1.0;
    }

    float2 uv;
    uv.x = (worldPos.x - _UdonVRCSnow_OccOrigin.x) * invDiam + 0.5;
    uv.y = (worldPos.z - _UdonVRCSnow_OccOrigin.z) * invDiam + 0.5;

    float2 edgeDist = min(uv, 1.0 - uv);
    float boundsFade = saturate(min(edgeDist.x, edgeDist.y) * 16.0);
    if (boundsFade <= 0.001)
    {
        return 1.0;
    }

    float bias     = max(0.05, _UdonVRCSnow_OccRange.z);
    float softness = max(0.05, _UdonVRCSnow_OccRange.w);
    float exposed = VRCSnow_EvalSingleOccExposure(uv, worldPos.y, bias, softness);
    return lerp(1.0, exposed, boundsFade);
}

// ============================================================================
// Strict Zero-Penetration Air-Snow Occlusion (Adopted from VRCRain v1.4.0!)
// Falling snowflakes & volumetric fog MUST stop strictly AT/ABOVE roofTopY (+0.09m margin),
// preventing snowflakes from leaking through thin roofs, curved ceilings & NoSnowBlocker air-walls!
// ============================================================================
inline float VRCSnow_SampleAirSnowBuildingOnly(float3 worldPos)
{
    float invDiam = _UdonVRCSnow_OccOrigin.w;
    if (invDiam <= 1e-5)
    {
        return 1.0;
    }

    float2 uv;
    uv.x = (worldPos.x - _UdonVRCSnow_OccOrigin.x) * invDiam + 0.5;
    uv.y = (worldPos.z - _UdonVRCSnow_OccOrigin.z) * invDiam + 0.5;

    float2 edgeDist = min(uv, 1.0 - uv);
    float boundsFade = saturate(min(edgeDist.x, edgeDist.y) * 16.0);
    if (boundsFade <= 0.001)
    {
        return 1.0;
    }

    float validHit = 0.0;
    float roofTopY = VRCSnow_DecodeOccDepthToTopY(uv, validHit);
    if (validHit < 0.5)
    {
        return 1.0;
    }

    // Strictly 0.0 for any air snowflake at or below roofTopY + 0.09m; fades smoothly to 1.0 by +0.21m!
    float exposed = saturate((worldPos.y - (roofTopY + 0.09)) / 0.12);
    return lerp(1.0, exposed, boundsFade);
}

// Combined strict air-snow exposure (building roof + NoSnowBlocker + custom 3D mask zones)
inline float VRCSnow_SampleAirExposure(float3 worldPos)
{
    float roofExp = VRCSnow_SampleAirSnowBuildingOnly(worldPos);
    float maskExp = VRCSnow_SampleCustomMaskBoxes(worldPos, 0.5);
    return min(roofExp, maskExp);
}

// Surface-biased fast exposure (for Terrain & Foliage vertex lofting so rooftops/hills never self-clip!)
inline float VRCSnow_SampleSurfaceExposureFast(float3 worldPos)
{
    float roofExp = VRCSnow_SampleBuildingRoofFast(worldPos);
    float maskExp = VRCSnow_SampleCustomMaskBoxes(worldPos, 0.5);
    return min(roofExp, maskExp);
}

// Smooth 5-tap blurred sky + mask-zone exposure (+/-0.95m) for 1.0m deep snowbanks!
// Strictly 0.0 indoors & inside melt zones, smoothly sloping upward into natural 1m snowdrifts outside doorways & eaves!
inline float VRCSnow_SampleDeepSnowSlopeMask(float3 worldPos)
{
    float3 p = worldPos + float3(0.0, 0.14, 0.0);
    float e0 = VRCSnow_SampleSurfaceExposureFast(p);
    if (e0 <= 0.005)
    {
        return 0.0;
    }
    float e1 = VRCSnow_SampleSurfaceExposureFast(p + float3( 0.95, 0.0,  0.0));
    float e2 = VRCSnow_SampleSurfaceExposureFast(p + float3(-0.95, 0.0,  0.0));
    float e3 = VRCSnow_SampleSurfaceExposureFast(p + float3( 0.0,  0.0,  0.95));
    float e4 = VRCSnow_SampleSurfaceExposureFast(p + float3( 0.0,  0.0, -0.95));
    float avg = (e0 * 2.0 + e1 + e2 + e3 + e4) * 0.166667;
    return saturate(e0 * smoothstep(0.08, 0.94, avg));
}

// ============================================================================
// Persistent Multiplayer Avatar-Snow Footprint Trail Samplers
// ============================================================================
inline void VRCSnow_SampleFootprintVertexDisp(float3 worldPos, out float pitOut, out float rimOut)
{
    pitOut = 0.0;
    rimOut = 0.0;
    float invSpan = _UdonVRCSnow_TrailOrigin.w;
    float weight = saturate(_UdonVRCSnow_TrailDeltaUV.w);
    if (invSpan <= 1e-5 || weight <= 0.005)
    {
        return;
    }

    float deepPad = VRCSnow_GetDeepSnowDepth(0.0) * 1.15;
    float yFade = 1.0 - smoothstep(0.55 + deepPad, 1.35 + deepPad, abs(worldPos.y - _UdonVRCSnow_TrailOrigin.y));
    if (yFade <= 0.005)
    {
        return;
    }

    float2 uv = (worldPos.xz - _UdonVRCSnow_TrailOrigin.xz) * invSpan + 0.5;
    float2 edgeDist = min(uv, 1.0 - uv);
    float edgeFade = saturate(min(edgeDist.x, edgeDist.y) * 14.0);
    if (edgeFade <= 0.005)
    {
        return;
    }

    // Smooth 5-tap pre-filtered vertex sample prevents aliasing beads on 8cm vertex snow bed
    float2 vTexel = (_UdonVRCSnow_TrailTex_TexelSize.x > 1e-5)
        ? (_UdonVRCSnow_TrailTex_TexelSize.xy * 1.65)
        : float2(1.65 / 1024.0, 1.65 / 1024.0);
    float2 c0 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv, 0.0, 0.0)).rg;
    float2 c1 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv + float2( vTexel.x, 0.0), 0.0, 0.0)).rg;
    float2 c2 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv + float2(-vTexel.x, 0.0), 0.0, 0.0)).rg;
    float2 c3 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv + float2(0.0,  vTexel.y), 0.0, 0.0)).rg;
    float2 c4 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv + float2(0.0, -vTexel.y), 0.0, 0.0)).rg;
    float2 rg = (c0 * 2.0 + c1 + c2 + c3 + c4) * 0.166667;
    float w = weight * yFade * edgeFade;
    pitOut = rg.r * w;
    rimOut = rg.g * w;
}

inline void VRCSnow_SampleFootprintTrail(
    float3 worldPos,
    out float2 slopeXZ,
    out float pitDepth,
    out float rimHeight)
{
    slopeXZ = float2(0.0, 0.0);
    pitDepth = 0.0;
    rimHeight = 0.0;

    float invSpan = _UdonVRCSnow_TrailOrigin.w;
    float weight = saturate(_UdonVRCSnow_TrailDeltaUV.w);
    if (invSpan <= 1e-5 || weight <= 0.005)
    {
        return;
    }

    float deepPad = VRCSnow_GetDeepSnowDepth(0.0) * 1.15;
    float yFade = 1.0 - smoothstep(0.55 + deepPad, 1.35 + deepPad, abs(worldPos.y - _UdonVRCSnow_TrailOrigin.y));
    if (yFade <= 0.005)
    {
        return;
    }

    float2 uv = (worldPos.xz - _UdonVRCSnow_TrailOrigin.xz) * invSpan + 0.5;
    float2 edgeDist = min(uv, 1.0 - uv);
    float edgeFade = saturate(min(edgeDist.x, edgeDist.y) * 14.0);
    if (edgeFade <= 0.005)
    {
        return;
    }

    float2 texel = (_UdonVRCSnow_TrailTex_TexelSize.x > 1e-5)
        ? (_UdonVRCSnow_TrailTex_TexelSize.xy * 1.25)
        : float2(1.25 / 1024.0, 1.25 / 1024.0);

    float2 c  = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv, 0.0, 0.0)).rg;
    float2 rL = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv - float2(texel.x, 0.0), 0.0, 0.0)).rg;
    float2 rR = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv + float2(texel.x, 0.0), 0.0, 0.0)).rg;
    float2 rD = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv - float2(0.0, texel.y), 0.0, 0.0)).rg;
    float2 rU = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv + float2(0.0, texel.y), 0.0, 0.0)).rg;

    float hL = rL.g * 0.36 - rL.r;
    float hR = rR.g * 0.36 - rR.r;
    float hD = rD.g * 0.36 - rD.r;
    float hU = rU.g * 0.36 - rU.r;

    float w = weight * yFade * edgeFade;
    pitDepth  = c.r * w;
    rimHeight = c.g * w;
    slopeXZ   = float2(hL - hR, hD - hU) * (2.35 * w);
}

// ============================================================================
// Directional Footprint Cavity Self-Shadowing (GDC 2014 Arkham Origins style!)
// Returns 0..1 shadow factor (1 = unshadowed, <1 = shadowed inside boot trench wall)
// ============================================================================
inline float VRCSnow_EvalFootprintSelfShadow(float3 worldPos, float3 lightDirWS, float curPit, float curRim)
{
    float invSpan = _UdonVRCSnow_TrailOrigin.w;
    float weight = saturate(_UdonVRCSnow_TrailDeltaUV.w);
    if (invSpan <= 1e-5 || weight <= 0.01 || (curPit <= 0.02 && curRim <= 0.02))
    {
        return 1.0;
    }

    float2 uv = (worldPos.xz - _UdonVRCSnow_TrailOrigin.xz) * invSpan + 0.5;
    float2 edgeDist = min(uv, 1.0 - uv);
    float edgeFade = saturate(min(edgeDist.x, edgeDist.y) * 14.0);
    if (edgeFade <= 0.01)
    {
        return 1.0;
    }

    // Match exact yFade window from VRCSnow_SampleFootprintTrail & compare in consistent raw trail height space!
    float deepPad = VRCSnow_GetDeepSnowDepth(0.0) * 1.15;
    float yFade = 1.0 - smoothstep(0.55 + deepPad, 1.35 + deepPad, abs(worldPos.y - _UdonVRCSnow_TrailOrigin.y));
    float w = weight * yFade * edgeFade;
    if (w <= 0.01)
    {
        return 1.0;
    }

    float2 lXZ = lightDirWS.xz;
    float lLen = length(lXZ);
    if (lLen <= 0.02)
    {
        return 1.0;
    }
    float2 marchDirUV = (lXZ / lLen) * invSpan;
    float2 c0 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(uv, 0.0, 0.0)).rg * w;
    float curH = c0.g * 0.34 - c0.r;
    float lightSlope = max(0.30, lightDirWS.y);

    float occ = 0.0;
    // 3 micro-steps along sunlight direction to detect raised rim/wall blocking light into boot pit
    float2 s1 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(saturate(uv + marchDirUV * 0.055), 0.0, 0.0)).rg * w;
    float h1 = s1.g * 0.34 - s1.r;
    occ = max(occ, saturate((h1 - curH - 0.055 * lightSlope * 0.45 * w) * 2.4));

    float2 s2 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(saturate(uv + marchDirUV * 0.130), 0.0, 0.0)).rg * w;
    float h2 = s2.g * 0.34 - s2.r;
    occ = max(occ, saturate((h2 - curH - 0.130 * lightSlope * 0.45 * w) * 2.1));

    float2 s3 = tex2Dlod(_UdonVRCSnow_TrailTex, float4(saturate(uv + marchDirUV * 0.220), 0.0, 0.0)).rg * w;
    float h3 = s3.g * 0.34 - s3.r;
    occ = max(occ, saturate((h3 - curH - 0.220 * lightSlope * 0.45 * w) * 1.8));

    return 1.0 - occ * 0.58 * w;
}

// ============================================================================
// Combined Single-Tap Overhead Height + Roof/Mask Exposure (v1.2.0)
// Used by VolumetricSnowFog so ground-hugging snow mist & spindrift track
// sloped roads/terrain with 0 extra depth texture reads!
// ============================================================================
inline float VRCSnow_SampleOverheadHeightAndExposure(float3 worldPos, out float surfaceY, out float hasSurface)
{
    surfaceY = 0.0;
    hasSurface = 0.0;

    float boxExp = VRCSnow_SampleCustomMaskBoxes(worldPos, 0.5);
    float invDiam = _UdonVRCSnow_OccOrigin.w;
    if (invDiam <= 1e-5)
    {
        return boxExp;
    }

    float2 uv;
    uv.x = (worldPos.x - _UdonVRCSnow_OccOrigin.x) * invDiam + 0.5;
    uv.y = (worldPos.z - _UdonVRCSnow_OccOrigin.z) * invDiam + 0.5;

    float2 edgeDist = min(uv, 1.0 - uv);
    float boundsFade = saturate(min(edgeDist.x, edgeDist.y) * 16.0);
    if (boundsFade <= 0.001)
    {
        return boxExp;
    }

    float validHit = 0.0;
    float topY = VRCSnow_DecodeOccDepthToTopY(uv, validHit);
    surfaceY = topY;
    hasSurface = validHit * boundsFade;
    if (validHit < 0.5)
    {
        return boxExp;
    }

    float bias = max(0.05, _UdonVRCSnow_OccRange.z);
    float softness = max(0.05, _UdonVRCSnow_OccRange.w);
    float exposed = saturate((worldPos.y - (topY - bias - softness)) / softness);
    return min(boxExp, lerp(1.0, exposed, boundsFade));
}

// ============================================================================
// 3D Aerial Glimmer / Scintillation Helper
// ============================================================================
inline float VRCSnow_SampleAerialGlimmer(sampler3D volumeTex, float3 worldPos, float randomSeed, float scale, float speed)
{
    float3 uvw = worldPos * scale + float3(randomSeed * 3.17, _Time.y * speed, randomSeed * 7.41);
    float g = tex3D(volumeTex, uvw).b;
    return saturate((g - 0.38) * 2.55);
}

// ============================================================================
// Zero-Dependency Local Scene Illumination (VRC Light Volumes v2/v3 Auto-Compat + Unity Light Probes!)
// Enabled in SM 3.5+ atmospheric/particle shaders via #define VRCSNOW_ENABLE_VRCLV.
// Zero cost (1 scalar branch) when VRCLV is not installed; auto-reads baked 3D voxel light
// & dynamic VRCLV point/spot/area lights when active, falling back cleanly to Unity Light Probes!
// ============================================================================
#if defined(VRCSNOW_ENABLE_VRCLV) && SHADER_TARGET >= 35

uniform float _UdonLightVolumeEnabled;
uniform float _UdonLightVolumeCount;
uniform float _UdonLightVolumeAdditiveCount;
uniform float _UdonLightVolumeAdditiveMaxOverdraw;
uniform float _UdonLightVolumeProbesBlend;
uniform float _UdonLightVolumeSharpBounds;
uniform float _UdonPointLightVolumeCount;

uniform float4x4 _UdonLightVolumeInvWorldMatrix[32];
uniform float4   _UdonLightVolumeUvwScale[96];
uniform float4   _UdonLightVolumeColor[32];
uniform float4   _UdonLightVolumeInvLocalEdgeSmooth[32];

uniform float4   _UdonPointLightVolumePosition[128];
uniform float4   _UdonPointLightVolumeColor[128];
uniform float4   _UdonPointLightVolumeDirection[128];
uniform float4   _UdonPointLightVolumeCustomID[128];

uniform Texture3D _UdonLightVolume;
uniform SamplerState sampler_UdonLightVolume;

inline float3 VRCSnow_VRCLV_SampleL0Atlas(uint volId, float3 localUVW)
{
    uint idx = volId * 3u;
    float4 p0 = _UdonLightVolumeUvwScale[idx];
    float4 p1 = _UdonLightVolumeUvwScale[idx + 1u];
    float4 p2 = _UdonLightVolumeUvwScale[idx + 2u];
    float3 atlasScale = float3(p0.w, p1.w, p2.w);
    float3 uvw0 = p0.xyz + saturate(localUVW + 0.5) * atlasScale;
    float3 l0 = _UdonLightVolume.SampleLevel(sampler_UdonLightVolume, uvw0, 0).rgb;
    return max(float3(0.0, 0.0, 0.0), l0 * _UdonLightVolumeColor[volId].rgb);
}

inline float VRCSnow_VRCLV_EdgeMask(float3 localUVW, uint volId)
{
    float3 fade = saturate((0.5 - abs(localUVW)) * _UdonLightVolumeInvLocalEdgeSmooth[volId].xyz);
    return fade.x * fade.y * fade.z;
}

// Strictly guarded Light Probe / Ambient fallback: NEVER reads stale unity_SHAr/g/b when LIGHTPROBE_SH is inactive (fixes DX12/Bakery flicker!)
inline float3 VRCSnow_SafeUnityProbeOrAmbient()
{
    #if defined(LIGHTPROBE_SH)
        return max(float3(0.0, 0.0, 0.0), float3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w));
    #else
        return max(float3(0.0, 0.0, 0.0), UNITY_LIGHTMODEL_AMBIENT.rgb);
    #endif
}

// Samples local baked 3D radiance (VRCLV 3D Voxel Atlas when active, or guarded Light Probes / Ambient otherwise)
inline float3 VRCSnow_SampleLocalSceneRadiance(float3 worldPos)
{
    float3 probeL0 = VRCSnow_SafeUnityProbeOrAmbient();
    float3 accum = probeL0;

    [branch] if (_UdonLightVolumeEnabled > 0.5)
    {
        uint volCount = min((uint)max(0.0, _UdonLightVolumeCount), 32u);
        uint addCount = min((uint)max(0.0, _UdonLightVolumeAdditiveCount), volCount);
        accum = float3(0.0, 0.0, 0.0);

        // 1. Primary regular baked light volume (with smooth edge blend)
        if (volCount > addCount)
        {
            uint idA = addCount;
            float3 localA = float3(0.0, 0.0, 0.0);
            [loop]
            for (; idA < volCount; idA++)
            {
                localA = mul(_UdonLightVolumeInvWorldMatrix[idA], float4(worldPos, 1.0)).xyz;
                if (all(abs(localA) <= 0.5)) break;
            }

            if (idA >= volCount)
            {
                accum = (_UdonLightVolumeProbesBlend > 0.5)
                    ? probeL0
                    : VRCSnow_VRCLV_SampleL0Atlas(volCount - 1u, localA);
            }
            else
            {
                float3 colA = VRCSnow_VRCLV_SampleL0Atlas(idA, localA);
                float maskA = VRCSnow_VRCLV_EdgeMask(localA, idA);
                if (maskA >= 0.995 || _UdonLightVolumeSharpBounds > 0.5)
                {
                    accum = colA;
                }
                else
                {
                    uint idB = idA + 1u;
                    float3 localB = float3(0.0, 0.0, 0.0);
                    [loop]
                    for (; idB < volCount; idB++)
                    {
                        localB = mul(_UdonLightVolumeInvWorldMatrix[idB], float4(worldPos, 1.0)).xyz;
                        if (all(abs(localB) <= 0.5)) break;
                    }
                    float3 colB = (idB < volCount)
                        ? VRCSnow_VRCLV_SampleL0Atlas(idB, localB)
                        : ((_UdonLightVolumeProbesBlend > 0.5) ? probeL0 : colA);
                    accum = lerp(colB, colA, maskA);
                }
            }
        }
        else
        {
            accum = probeL0;
        }

        // 2. Additive glow volumes (warm cabin windows, neon signs, campfires; capped at 4 overdraw)
        if (addCount > 0u)
        {
            uint maxOver = min(max((uint)max(0.0, _UdonLightVolumeAdditiveMaxOverdraw), 1u), 4u);
            uint hits = 0u;
            [loop]
            for (uint aid = 0u; aid < addCount && hits < maxOver; aid++)
            {
                float3 localAdd = mul(_UdonLightVolumeInvWorldMatrix[aid], float4(worldPos, 1.0)).xyz;
                if (all(abs(localAdd) <= 0.5))
                {
                    float m = VRCSnow_VRCLV_EdgeMask(localAdd, aid);
                    accum += VRCSnow_VRCLV_SampleL0Atlas(aid, localAdd) * m;
                    hits++;
                }
            }
        }
    }

    return max(float3(0.0, 0.0, 0.0), accum);
}

// Spatial-only VRCLV 3D Voxel radiance for world-scale atmospheric volumes (VolumetricSnowFog).
// Never smears a single-point Unity Light Probe (or stale SH register on DX12) across the entire 260m sky!
inline float3 VRCSnow_SampleSpatialVolumeRadianceOnly(float3 worldPos)
{
    float3 res = float3(0.0, 0.0, 0.0);
    [branch] if (_UdonLightVolumeEnabled > 0.5)
    {
        res = VRCSnow_SampleLocalSceneRadiance(worldPos);
    }
    return res;
}

// Samples VRCLV dynamic Point / Spot / Area lights for winter snow-mist & aerial snowflake scattering
inline float3 VRCSnow_EvalVRCLV_DynamicLights(float3 worldPos, float3 viewDirToCam, float hgG, uint maxActive)
{
    float3 sumLit = float3(0.0, 0.0, 0.0);

    [branch] if (_UdonLightVolumeEnabled > 0.5 && _UdonPointLightVolumeCount > 0.5)
    {
        uint lightCount = min((uint)_UdonPointLightVolumeCount, 128u);
        uint activeHits = 0u;
        float g2 = hgG * hgG;

        [loop]
        for (uint pid = 0u; pid < lightCount && activeHits < maxActive; pid++)
        {
            float4 posData = _UdonPointLightVolumePosition[pid];
            float3 toLight = posData.xyz - worldPos;
            float distSq = dot(toLight, toLight);
            float4 cidData = _UdonPointLightVolumeCustomID[pid];
            float rangeSq = cidData.z;
            if (rangeSq <= 1e-4 || distSq > rangeSq) continue;

            float4 colData = _UdonPointLightVolumeColor[pid];
            float invDist = rsqrt(max(distSq, 0.04));
            float3 L = toLight * invDist;

            float rangeFade = saturate(1.0 - distSq / rangeSq);
            rangeFade *= rangeFade;
            float att = rangeFade / (0.65 + distSq * 0.32);

            // Spot light cone attenuation (negative posData.w indicates Spot light in VRCLV protocol)
            if (posData.w < 0.0)
            {
                float4 spotDir = _UdonPointLightVolumeDirection[pid];
                float cosOuter = (cidData.x < -0.5) ? rsqrt(1.0 + colData.w * colData.w) : colData.w;
                float cosAng = dot(normalize(spotDir.xyz + float3(0.0, 1e-5, 0.0)), -L);
                if (cosAng <= cosOuter) continue;
                float coneFall = saturate((cosAng - cosOuter) / max(0.08, 1.0 - cosOuter));
                att *= coneFall * coneFall;
            }
            else if (colData.w > 1.5)
            {
                // Area light (warm lit cabin windows / streetlamp signs): soft volumetric bloom
                att = rangeFade / (1.0 + distSq * 0.22) * 0.72;
            }

            float cosTheta = dot(-viewDirToCam, L);
            float denom = max(0.08, 1.0 + g2 - 2.0 * hgG * cosTheta);
            float phase = lerp(0.55, (1.0 - g2) / pow(denom, 1.5), 0.55);

            sumLit += max(float3(0.0, 0.0, 0.0), colData.rgb) * (att * phase);
            activeHits++;
        }
    }

    return sumLit;
}

#else

inline float3 VRCSnow_SampleLocalSceneRadiance(float3 worldPos)
{
    #if defined(LIGHTPROBE_SH)
        return max(float3(0.0, 0.0, 0.0), float3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w));
    #else
        return max(float3(0.0, 0.0, 0.0), UNITY_LIGHTMODEL_AMBIENT.rgb);
    #endif
}

inline float3 VRCSnow_SampleSpatialVolumeRadianceOnly(float3 worldPos)
{
    return float3(0.0, 0.0, 0.0);
}

inline float3 VRCSnow_EvalVRCLV_DynamicLights(float3 worldPos, float3 viewDirToCam, float hgG, uint maxActive)
{
    return float3(0.0, 0.0, 0.0);
}

#endif

#endif // VRCSNOW_COMMON_INCLUDED
