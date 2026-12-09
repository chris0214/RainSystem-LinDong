# VRCSnowSystem v1.2.3 Technical Architecture & Developer Reference

## 1. Global Shader Uniform Contract (`_UdonVRCSnow_*`)

`VRCSnowWeatherController` publishes snow intensity, surface accumulation, drifting snow, wind/turbulence, coverage/thickness/1m deep snow, overhead roof occlusion, up to 4 custom 3D exclusion/melt boxes, and multiplayer avatar footprints every frame (and via `VRCSnowSceneViewPreview` in Edit Mode). All global uniforms strictly use the `_UdonVRCSnow_*` namespace for 100% isolation from `_UdonVRCRain_*`.

| Global Property | Type | Packing / Meaning |
| :--- | :---: | :--- |
| `_UdonVRCSnow_Params` | `float4` | `x` = SnowIntensity `[0..1]`, `y` = SnowAccumulation `[0..1]`, `z` = DriftIntensity `[0..1]`, `w` = ActiveFlag (`1.0`) |
| `_UdonVRCSnow_Wind` | `float4` | `xyz` = WindVelocity (m/s), `w` = Turbulence (soft `0..2`, hard `0..6`) |
| `_UdonVRCSnow_SkyTint` | `float4` | `rgb` = Winter Ambient Sky Tint, `a` = SubsurfaceBoost (soft `0..3`, hard `0..6`) |
| `_UdonVRCSnow_Style` | `float4` | `x` = DensityMul (soft `0.2..6.0`, hard `0.1..12.0`), `y` = WindBuildup `[0..1]`, `z` = GlobalGlimmer (soft `0..2`, hard `0..6`), `w` = BreakupContrast `[0..1]` |
| `_UdonVRCSnow_Cover` | `float4` | `x` = GlobalCoverage (soft `0..2`, hard `0..4`), `y` = GlobalThickness (soft `0..2`, hard `0..4`), `z` = DeepSnowDepthMeters `[0..1.0]`, `w` = WalkMode (`1`=Wade-Through, `2`=Walk-On-Top) |
| `_UdonVRCSnow_QualityTier` | `float` | Local per-player quality tier (`0=Ultra`, `1=Balanced`, `2=VR Lite`) |
| `_UdonVRCSnow_ShowBlockersInEditor` | `float` | SceneView-only `NoSnowBlocker` preview flag (`0.0` in Game/VRChat) |
| `_UdonVRCSnow_OccDepthTex` | `sampler2D` | 2048×2048 Orthographic Roof-Occlusion Depth RT (`RT_VRCSnow_HeightDepth`) + `_UdonVRCSnow_OccDepthTex_TexelSize` |
| `_UdonVRCSnow_OccOrigin` | `float4` | `xyz` = Overhead Camera World Position, `w` = `1.0 / (2 * orthoSize)` (`0` = disabled) |
| `_UdonVRCSnow_OccRange` | `float4` | `x` = Near, `y` = Far, `z` = SurfaceBias, `w` = VerticalSoftness |
| `_UdonVRCSnow_MaskPos0..3` | `float4` | Up to 4 custom 3D exclusion/melt boxes: `xyz` = World Center, `w` = Y-axis rotation (rad) |
| `_UdonVRCSnow_MaskExt0..3` | `float4` | Half-extents `xyz` = `(hx, hy, hz)`, `w` = Edge falloff meters (`<= 0` inactive) |
| `_UdonVRCSnow_TrailTex` | `sampler2D` | 1024×1024 `R16G16B16A16_SFloat` ping-pong avatar footprint heightfield (R: pit, G: displaced rim) |
| `_UdonVRCSnow_TrailOrigin` | `float4` | `xyz` = World-snapped window center (`y` = local foot ground Y), `w` = `1 / spanMeters` |
| `_UdonVRCSnow_TrailDeltaUV` | `float4` | `xy` = UV scroll delta, `z` = fp16-safe quantized refill pulse, `w` = activeWeight (`< -0.5` clears buffer) |
| `_UdonVRCSnow_Stamp0..7` | `float4` | Up to 8 multiplayer contact stamps (`x`=worldX, `y`=bootYawRad or `999`=circular seat, `z`=worldZ, `w`=radiusMeters) |

---

## 2. Shader Suite (16 Self-Contained PCVR / Single-Pass Stereo Shaders)

| Shader Name | File | Purpose & PCVR Design Notes |
| :--- | :--- | :--- |
| `VRCSnow/Particle/GpuSnowVolume` | `VRCSnow_GpuSnowVolume.shader` | Zero-CPU 72,000-flake dual-box GPU snow volume (56% dense near box + 44% wide mid/far box, soft `0.2~6.0x` / hard `0.1~12.0x` blizzard density), single-pass `ForwardBase` with zero-dependency **VRCLV v2/v3** local radiance + dynamic point/spot/area lights, dark-scene snow restraint (`_ShadowVisibility`), strict zero-penetration roof occlusion & `VERTEXLIGHT_ON` 4-point-light scatter |
| `VRCSnow/Particle/HeroSnowflake` | `VRCSnow_HeroSnowflake.shader` | Ultra-tier close-pass hero crystal particles, foot-step snow puffs & roof snow-shedding cascades (`_GateBySnowfall` toggle), zero-dependency **VRCLV v2/v3** local radiance + dynamic light scatter |
| `VRCSnow/Atmosphere/ParallaxSnowShells` | `VRCSnow_ParallaxSnowShells.shader` | 6 concentric wind-sheared snow cylinders + 2 zenith canopies; VR stereo eye-midpoint anchored; zero-dependency **VRCLV v2/v3** lighting, dark-scene snow restraint (`_ShadowVisibility`) & **Pass 2 `ForwardAdd`** real-time Unity Point/Spot light illumination (early range discard, auto-disabled in VR Lite) |
| `VRCSnow/Atmosphere/VolumetricSnowFog` | `VRCSnow_VolumetricSnowFog.shader` | 64² spectral blue-noise 3D Raymarch snow mist + single-tap slope-following ground spindrift (wide `2.2~4.5m` slope tolerance) + analytical far fog + indoor `<6.5m` early-out + zero-dependency **VRCLV v2/v3** local tinting (`_LocalLightTintStrength`) + **Pass 2 `ForwardAdd`** closed-form analytical `atan` Point Light halos (0 loop, 0 banding) & 10-step volumetric Spot Light god-ray cones |
| `VRCSnow/Atmosphere/DriftingSnow` | `VRCSnow_DriftingSnow.shader` | Optional legacy billboard ground spindrift (OFF by default; falls back safely when roof occlusion is off) |
| `VRCSnow/Surface/LitSnowSurface` | `VRCSnow_SnowSurface.shader` | Standard PBR world snow: Triplanar, windward buildup, crevice-first fill, snow velvet, Chermain (2020) glint BRDF, optional vertex footprint sink & `UNITY_PASS_META` guard |
| `VRCSnow/Overlay/SnowAccumOverlay` | `VRCSnow_SnowOverlay.shader` | Non-destructive transparent snow overlay (`Queue=Transparent-50`, `Layer 1`, `Offset -1, -1`) preserving `lilToon` / `Poiyomi` / custom shaders; supports SH + sun + `VERTEXLIGHT_ON` 4-point lights + lightweight `ForwardAdd`, Chermain glints, footprints & roof/blocker/mask-zone occlusion |
| `VRCSnow/Surface/LitSnowTessellated` | `VRCSnow_InteractiveSnowBed.shader` | DX11 adaptive footprint tessellation + 0~1.0m deep physical snow blanket with finite-difference slope normals & `UNITY_PASS_META` guard |
| `VRCSnow/Terrain/LitSnowTerrain` | `VRCSnow_TerrainSnowSurface.shader` | 4-splat Unity Terrain snow sharing `_Splat0` & `_SnowMaskTex` samplers (**6 / 16 explicit D3D11 samplers** — safe under Lightmap + Shadowmask + Realtime GI), `addshadow` & 1m deep snow lofting |
| `VRCSnow/Foliage/LitSnowFoliage` | `VRCSnow_SnowFoliage.shader` | Double-sided cutout foliage with snow-weight branch droop, smooth wind sway, top snow cap & `UNITY_PASS_META` guard |
| `VRCSnow/Surface/GroundIcePuddle` | `VRCSnow_GroundIce.shader` | 4-layer Snell-refracted black-ice stress cracks, suspended bubbles, snow-rim transition & campfire melt |
| `VRCSnow/Props/FrostedWindow` | `VRCSnow_FrostedWindow.shader` | Neutral clear glass + uneven creeping crystalline ice refraction & soft frost scatter (`[ToggleUI] _UsePaneUVEdge`, 64m pre-wrapped `relWorld` precision safe at ±50km & curved panes, isotropic stereo grab texel aspect, 4-point `VERTEXLIGHT_ON` & `LIGHTPROBE_SH` guarded, zero night self-glow) |
| `VRCSnow/Props/RefractiveIcicle` | `VRCSnow_Icicle.shader` | Crystal-clear refractive VDB icicle curtains (`Blend Off + ZWrite On` zero depth-hole melt transition, pre-blend fog, soft top snow collar, roof-shadowed specular balance, per-vertex `TEXCOORD1` eave-root melt scaling with `w = 2.0` sentinel immune to D3D11/DX12 2D Lightmap UV2 expansion) |
| `VRCSnow/Internal/FootprintAccumulate` | `VRCSnow_FootprintAccumulate.shader` | Double-buffered `VRCGraphics.Blit` footprint heightfield accumulator with `_MainTex_TexelSize` diffusion & quantized snowfall refill |
| `VRCSnow/Utility/NoSnowBlocker` | `VRCSnow_NoSnowBlocker.shader` | Invisible dry/wet separation anti-snow air-wall (`RenderType=VRCSnowBlocker`, writes only to overhead depth camera, 0 shadows, Game/VRChat invisible, SceneView cyan preview with `Offset -1, -1` for 1:1 glass roof sealing) |
| `Hidden/VRCSnow/OccDepthOnly` | `VRCSnow_OccDepthOnly.shader` | Edit-mode pure-depth replacement pass (`VRCSnowBlocker`, `Opaque`, `TreeOpaque`, `TransparentCutout`, `TreeTransparentCutout`, `OpaqueDoubleSided`; `ColorMask 0`, `ZWrite On`, zero `GrabPass`, zero-default uniform guards, `Cull Back` on `Opaque` for Edit/Play WYSIWYG parity, `Cull Off` on `VRCSnowBlocker`/`Cutout`/`OpaqueDoubleSided`) |

---

## 3. Original Asset Pipeline & Runtime Architecture

- **Offline Houdini 22 / NumPy Bakers**: See [Tools/Houdini/README.md](../Tools/Houdini/README.md) for the exact 4-script ownership matrix (`bake_vrc_snow_houdini.py` → `v2` → `v14` → `v15`). All scripts guard `hou.isUIAvailable()` to prevent clearing an open Houdini GUI scene.
- **In-Unity Non-Destructive Builder**: `Assets/VRCSnowSystem/Editor/VRCSnowAssetBuilder.cs` creates missing procedural meshes, RTs, materials, and prefabs while preserving existing user material/prefab customizations (explicit reset lives under `Tools → VRCSnow → 重置默认材质与预制体（覆盖）`).
- **Artist Turnkey Quick Setup & Zero-Footprint Rollback (`VRCSnowQuickSetupTool.cs` + `VRCSnowMaterialBackupStore.cs`)**: Provides 1-click `.mat`/folder snow conversion (with automatic embedded-material cloning & scene swap), dual-mode scene object snow application (non-destructive `SnowAccumOverlay` for `lilToon`/`Poiyomi`/custom shaders vs PBR conversion with per-submesh vertical-wall fool-proofing, 2D-validated fallback albedo/normal ST migration, and wall-floor shared material isolation + 1-click `Terrain` setup), unlimited Box/Cylinder `NoSnowBlocker` zones with smart selection bounds wrapping, auto-detected 1:1 transparent glass roof sealing, per-object snow overrides (Block / Follow Roof / Force Snow), and 3D soft-edge melt zones (`VRCSnowMaskZone`). `VRCSnowMaterialBackupStore` records pre-snow renderer materials and in-place shader metadata strictly inside Editor-only `Library/VRCSnow_MaterialBackup.json` (zero scene components, zero VRChat upload footprint) with 3-tier `Tier 1 (Ledger) -> Tier 3 (In-Place Shader) -> Tier 2 (Per-Slot Prefab Fallback)` restoration and `EditorSceneManager.sceneSaved` backfill across first-time scene saves and Domain Reloads.
- **Zero-Dependency VRC Light Volumes (`VRCLV` v2/v3) + Real-Time Point/Spot `ForwardAdd` Lighting + DX12 / Bakery Safety (`v1.2.0` → `v1.2.1`)**:
  - `VRCSnow_Common.cginc` optionally enables (`#define VRCSNOW_ENABLE_VRCLV` on `SHADER_TARGET >= 35`) REDSIM's VRC Light Volumes v2/v3 global shader protocol. `VRCSnow_SafeUnityProbeOrAmbient()` strictly guards `unity_SHAr/g/b` with `#if defined(LIGHTPROBE_SH)` (falling back to `UNITY_LIGHTMODEL_AMBIENT.rgb`), while `VolumetricSnowFog` uses spatial-only `VRCSnow_SampleSpatialVolumeRadianceOnly()` with `VolumetricSnowFogVolume.lightProbeUsage = Off` so Bakery / multi-probe worlds never flicker or smear a single room probe across the 260m sky.
  - `VRCSnowSceneViewPreview` binds a `1×1×1` black `Texture3D` placeholder to `_UdonLightVolume` when VRCLV is absent, renders edit-mode occlusion strictly via `Hidden/VRCSnow/OccDepthOnly` + `CameraClearFlags.Depth`, excludes `Layer 4 (Water)` & `Layer 14` across all edit/runtime paths, and invalidates snapshots across Play Mode transitions for DX12 safety (see `docs/TROUBLESHOOTING_v1.2.1.md`).
  - `VolumetricSnowFog` and `ParallaxSnowShells` add dedicated `ForwardAdd` passes for real-time Unity `Point` and `Spot` lights (analytical `atan` integral for zero-banding point halos + sphere-intersected 10-step god-ray cone march for spotlights; auto-skips Directional lights and VR Lite). `GpuSnowVolume` (72,000 quads) intentionally stays single-pass `ForwardBase` (`VERTEXLIGHT_ON` + VRCLV dynamic lights) to prevent multiplying vertex cost by light count.
- **Blender/Houdini Soft Sliders & Dark-Scene Snow Restraint (`v1.2.0`)**:
  - `VRCSnowEditorUI.DrawSoftSlider` keeps mouse dragging inside calibrated daily ranges while allowing direct numeric entry up to relaxed hard bounds (warm-gold highlight when out of soft bounds, zero snap-back). `_ShadowVisibility` (`0.08..1.0`) prevents airborne snowflakes and distant snow shells from glowing unnaturally in dark unlit corners while popping brightly under real-time or VRCLV lights.
- **Multiplayer UdonSharp Sync**: `VRCSnowWeatherController` uses `BehaviourSyncMode.Manual` (0 continuous bandwidth), instant late-joiner first-packet snapping, round-robin stationary-filtered remote footprint stamping, and `SendCustomEvent("ApplySyncedEditorState")` for Play Mode / ClientSim editor tooling.
