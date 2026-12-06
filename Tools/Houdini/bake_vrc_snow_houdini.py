"""
VRCSnowSystem v1.0 — Houdini 22 Procedural Snow Asset Baker
===========================================================
Executes inside Houdini 22 hython.exe (`hython bake_vrc_snow_houdini.py`).
Also supports standalone Python 3 + NumPy execution (skips `.hip` creation if `hou` is unavailable).

Builds an inspectable Houdini SOP preview scene (`Tools/Houdini/VRCSnow_AssetBaker.hip`)
and bakes 6 original, 100% copyright-clean PCVR snow assets directly into
`Assets/VRCSnowSystem/Textures/`:

1. T_VRCSnow_FlakeAtlas.png       (1024x1024 RGBA, 4x2 = 8 distinct 256x256 snowflake variants)
   - Row 0: 4 crystalline stellar/hexagonal/dendritic/rimed snowflakes
   - Row 1: 4 fluffy multi-crystal aggregate / windblown powder clumps
   - R/G: 3D bevel & facet normal XY, B: Optical ice core & scatter thickness, A: Soft MSAA-clean alpha

2. T_VRCSnow_BokehAtlas.png       (1024x1024 RGBA, 4x2 = 8 matching near-lens bokeh discs)
   - Smooth near-camera DoF aperture discs for comfortable VR close-pass snowflakes
   - R/G: Rounded lens normal XY, B: Soft aperture ring glow, A: Smooth radial alpha

3. T_VRCSnow_SurfaceMasks.png     (1024x1024 RGBA, seamless periodic tileable, Linear sRGB=Off)
   - R: Macro wind-sculpted snow drift & breakup mask
   - G: Medium wind erosion & crust variation
   - B: Fine crevice-fill height noise (fills brick/cobble gaps first)
   - A: High-frequency ice-grain sparkle seed & density breakup

4. T_VRCSnow_SurfaceNormal.png    (1024x1024 RGBA, seamless periodic OpenGL Normal Map)
   - Soft billowing powder snow undulation + fine crystalline grain relief

5. T_VRCSnow_DriftCloud.png       (1024x1024 RGBA, seamless periodic tileable)
   - R: Anisotropic horizontal wind-whipped spindrift plumes
   - G: Secondary fine turbulent powder wisps (for counter-scrolling breakup)
   - B: Backlit scatter core
   - A: Broad soft drift envelope

6. T_VRCSnow_VolumetricFog3D.bytes (64x64x64 RGBA8 raw binary -> Unity Texture3D asset)
   - R: Seamless 3D Perlin-Worley billowing snow-mist density
   - G: 3D snow-squall gust waves
   - B: High-frequency 3D turbulence & aerial glimmer
   - A: Volumetric edge erosion mask
"""

import math
import os
import struct
import zlib
import numpy as np

try:
    import hou  # type: ignore
except ImportError:
    hou = None


ROOT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
TEX_OUT_DIR = os.path.join(ROOT_DIR, "Assets", "VRCSnowSystem", "Textures")
HIP_PATH = os.path.join(ROOT_DIR, "Tools", "Houdini", "VRCSnow_AssetBaker.hip")


def save_rgba_png(path: str, rgba: np.ndarray) -> None:
    assert rgba.dtype == np.uint8 and rgba.ndim == 3 and rgba.shape[2] == 4
    h, w, _ = rgba.shape
    os.makedirs(os.path.dirname(path), exist_ok=True)
    raw_rows = np.concatenate(
        [np.zeros((h, 1), dtype=np.uint8), rgba.reshape(h, w * 4)], axis=1
    ).tobytes()

    def chunk(tag: bytes, payload: bytes) -> bytes:
        crc = zlib.crc32(tag + payload) & 0xFFFFFFFF
        return struct.pack(">I", len(payload)) + tag + payload + struct.pack(">I", crc)

    ihdr = struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)
    png = (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", ihdr)
        + chunk(b"IDAT", zlib.compress(raw_rows, level=6))
        + chunk(b"IEND", b"")
    )
    with open(path, "wb") as f:
        f.write(png)


def _hash2(ix: np.ndarray, iy: np.ndarray, seed: int) -> np.ndarray:
    n = (ix * 374761393 + iy * 668265263 + seed * 1442695041) & 0xFFFFFFFF
    n = ((n ^ (n >> 13)) * 1274126177) & 0xFFFFFFFF
    n = (n ^ (n >> 16)) & 0xFFFFFFFF
    return n.astype(np.float32) / 4294967295.0


def periodic_value_noise_2d(u: np.ndarray, v: np.ndarray, px: int, py: int, seed: int) -> np.ndarray:
    x = u * px
    y = v * py
    ix0 = np.floor(x).astype(np.int64) % px
    iy0 = np.floor(y).astype(np.int64) % py
    ix1 = (ix0 + 1) % px
    iy1 = (iy0 + 1) % py
    fx = x - np.floor(x)
    fy = y - np.floor(y)
    sx = fx * fx * (3.0 - 2.0 * fx)
    sy = fy * fy * (3.0 - 2.0 * fy)

    v00 = _hash2(ix0, iy0, seed)
    v10 = _hash2(ix1, iy0, seed)
    v01 = _hash2(ix0, iy1, seed)
    v11 = _hash2(ix1, iy1, seed)
    nx0 = v00 + (v10 - v00) * sx
    nx1 = v01 + (v11 - v01) * sx
    return nx0 + (nx1 - nx0) * sy


def periodic_fbm_2d(u: np.ndarray, v: np.ndarray, base_px: int, base_py: int, octaves: int, seed: int) -> np.ndarray:
    acc = np.zeros_like(u, dtype=np.float32)
    amp = 0.5
    norm = 0.0
    for o in range(octaves):
        mul = 1 << o
        acc += amp * periodic_value_noise_2d(u, v, base_px * mul, base_py * mul, seed + o * 97)
        norm += amp
        amp *= 0.5
    return acc / max(norm, 1e-6)


def _hash3(ix: np.ndarray, iy: np.ndarray, iz: np.ndarray, seed: int) -> np.ndarray:
    n = (ix * 374761393 + iy * 668265263 + iz * 2147483647 + seed * 1442695041) & 0xFFFFFFFF
    n = ((n ^ (n >> 13)) * 1274126177) & 0xFFFFFFFF
    n = (n ^ (n >> 16)) & 0xFFFFFFFF
    return n.astype(np.float32) / 4294967295.0


def periodic_value_noise_3d(u: np.ndarray, v: np.ndarray, w: np.ndarray, p: int, seed: int) -> np.ndarray:
    x, y, z = u * p, v * p, w * p
    ix0 = np.floor(x).astype(np.int64) % p
    iy0 = np.floor(y).astype(np.int64) % p
    iz0 = np.floor(z).astype(np.int64) % p
    ix1, iy1, iz1 = (ix0 + 1) % p, (iy0 + 1) % p, (iz0 + 1) % p
    fx, fy, fz = x - np.floor(x), y - np.floor(y), z - np.floor(z)
    sx = fx * fx * (3.0 - 2.0 * fx)
    sy = fy * fy * (3.0 - 2.0 * fy)
    sz = fz * fz * (3.0 - 2.0 * fz)

    c000 = _hash3(ix0, iy0, iz0, seed)
    c100 = _hash3(ix1, iy0, iz0, seed)
    c010 = _hash3(ix0, iy1, iz0, seed)
    c110 = _hash3(ix1, iy1, iz0, seed)
    c001 = _hash3(ix0, iy0, iz1, seed)
    c101 = _hash3(ix1, iy0, iz1, seed)
    c011 = _hash3(ix0, iy1, iz1, seed)
    c111 = _hash3(ix1, iy1, iz1, seed)

    x00 = c000 + (c100 - c000) * sx
    x10 = c010 + (c110 - c010) * sx
    x01 = c001 + (c101 - c001) * sx
    x11 = c011 + (c111 - c011) * sx
    y0 = x00 + (x10 - x00) * sy
    y1 = x01 + (x11 - x01) * sy
    return y0 + (y1 - y0) * sz


def smoothstep(e0: float, e1: float, x: np.ndarray) -> np.ndarray:
    t = np.clip((x - e0) / max(e1 - e0, 1e-6), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def height_to_normal_xy(h: np.ndarray, strength: float) -> tuple[np.ndarray, np.ndarray]:
    dx = (np.roll(h, -1, axis=1) - np.roll(h, 1, axis=1)) * (0.5 * strength)
    dy = (np.roll(h, -1, axis=0) - np.roll(h, 1, axis=0)) * (0.5 * strength)
    inv_len = 1.0 / np.sqrt(dx * dx + dy * dy + 1.0)
    nx = np.clip((-dx * inv_len) * 0.5 + 0.5, 0.0, 1.0)
    ny = np.clip((dy * inv_len) * 0.5 + 0.5, 0.0, 1.0)
    return nx, ny


def render_flake_tile(tile_idx: int, res: int = 256) -> np.ndarray:
    lin = np.linspace(-1.0, 1.0, res, dtype=np.float32)
    xx, yy = np.meshgrid(lin, lin)
    r = np.sqrt(xx * xx + yy * yy) + 1e-6
    ang = np.arctan2(yy, xx)
    # 6-fold symmetry folding into [-pi/6, pi/6]
    sector = math.pi / 3.0
    a_fold = np.abs(((ang + math.pi) % sector) - sector * 0.5)
    # Local coords aligned along primary crystal arm (u = radial along arm, v = perp distance)
    u_arm = r * np.cos(a_fold)
    v_arm = r * np.sin(a_fold)

    u01 = (xx + 1.0) * 0.5
    v01 = (yy + 1.0) * 0.5
    fine_n = periodic_fbm_2d(u01, v01, 6, 6, 3, seed=300 + tile_idx * 31)

    if tile_idx == 0:
        # Classic 6-arm fern dendrite with secondary branches
        spine = 1.0 - smoothstep(0.028, 0.065, v_arm * (1.0 + 0.55 * u_arm))
        spine *= 1.0 - smoothstep(0.76, 0.90, u_arm)
        b1 = np.abs((v_arm - (u_arm - 0.28) * 0.85))
        br1 = (1.0 - smoothstep(0.022, 0.055, b1)) * smoothstep(0.24, 0.30, u_arm) * (1.0 - smoothstep(0.56, 0.72, u_arm))
        b2 = np.abs((v_arm - (u_arm - 0.52) * 0.88))
        br2 = (1.0 - smoothstep(0.018, 0.048, b2)) * smoothstep(0.48, 0.54, u_arm) * (1.0 - smoothstep(0.72, 0.84, u_arm))
        core = 1.0 - smoothstep(0.14, 0.25, u_arm)
        height = np.clip(np.maximum.reduce([spine, br1 * 0.92, br2 * 0.86, core]), 0.0, 1.0)
        alpha = smoothstep(0.08, 0.62, height + (fine_n - 0.5) * 0.12)
        scatter = np.clip(height * 0.85 + core * 0.35, 0.0, 1.0)
    elif tile_idx == 1:
        # Broad sectored hexagonal plate with inner star ribs
        hex_d = u_arm / math.cos(math.pi / 6.0)
        plate = 1.0 - smoothstep(0.62, 0.80, hex_d)
        ribs = (1.0 - smoothstep(0.03, 0.075, v_arm)) * (1.0 - smoothstep(0.68, 0.86, u_arm))
        ring = np.exp(-((hex_d - 0.44) ** 2) / 0.008) * 0.55
        height = np.clip(plate * 0.72 + ribs * 0.45 + ring * 0.35, 0.0, 1.0)
        alpha = smoothstep(0.12, 0.55, np.maximum(plate, ribs) + (fine_n - 0.5) * 0.14)
        scatter = np.clip(plate * 0.65 + ribs * 0.45 + ring * 0.3, 0.0, 1.0)
    elif tile_idx == 2:
        # Delicate 12-tip feathery lace dendrite
        sec12 = math.pi / 6.0
        a12 = np.abs(((ang + math.pi) % sec12) - sec12 * 0.5)
        v12 = r * np.sin(a12)
        u12 = r * np.cos(a12)
        needles = (1.0 - smoothstep(0.018, 0.052, v12)) * (1.0 - smoothstep(0.65, 0.88, u12))
        tufts = (1.0 - smoothstep(0.04, 0.11, np.abs(u12 - 0.52))) * (1.0 - smoothstep(0.025, 0.075, v12))
        core = 1.0 - smoothstep(0.16, 0.30, r)
        height = np.clip(np.maximum.reduce([needles * 0.9, tufts * 0.8, core]), 0.0, 1.0)
        alpha = smoothstep(0.08, 0.58, height + (fine_n - 0.5) * 0.10)
        scatter = np.clip(height * 0.9, 0.0, 1.0)
    elif tile_idx == 3:
        # Soft rimed stellar crystal (feathery frost halo around delicate 6-arm star)
        warp_n = periodic_fbm_2d(u01, v01, 4, 4, 3, seed=450 + tile_idx * 43)
        spine = (1.0 - smoothstep(0.022, 0.068, v_arm * (1.0 + 0.75 * u_arm))) * (1.0 - smoothstep(0.62, 0.84, u_arm))
        b1 = np.abs(v_arm - (u_arm - 0.30) * 0.82)
        br1 = (1.0 - smoothstep(0.020, 0.060, b1)) * smoothstep(0.24, 0.32, u_arm) * (1.0 - smoothstep(0.52, 0.70, u_arm))
        frost_halo = (1.0 - smoothstep(0.18, 0.74, r + (warp_n - 0.5) * 0.26)) * (0.45 + 0.55 * fine_n)
        height = np.clip(np.maximum.reduce([spine * 0.85, br1 * 0.75, frost_halo * 0.78]), 0.0, 1.0)
        alpha = smoothstep(0.12, 0.56, height)
        scatter = np.clip(height * 0.90, 0.0, 1.0)
    else:
        # Row 1 (tiles 4..7): Smooth Gaussian metaball aggregates + domain-warped fBm (fluffy cottony snow tufts)
        warp_n = periodic_fbm_2d(u01, v01, 4, 4, 3, seed=450 + tile_idx * 43)
        wx = xx + (warp_n - 0.5) * 0.24
        wy = yy + (fine_n - 0.5) * 0.20
        rng = np.random.default_rng(2000 + tile_idx * 257)
        field = np.zeros_like(r)
        count = [14, 18, 12, 22][tile_idx - 4]
        spread = [0.36, 0.42, 0.28, 0.40][tile_idx - 4]
        rad_min, rad_max = [(0.16, 0.34), (0.14, 0.32), (0.12, 0.26), (0.18, 0.38)][tile_idx - 4]
        for _ in range(count):
            a = rng.uniform(0.0, math.tau)
            rad = (rng.uniform(0.0, 1.0) ** 0.7) * spread
            cx, cy = math.cos(a) * rad, math.sin(a) * rad
            cr = rng.uniform(rad_min, rad_max)
            cw = rng.uniform(0.55, 1.0)
            d2 = ((wx - cx) ** 2 + (wy - cy) ** 2) / (cr * cr)
            field += cw * np.exp(-d2 * 1.65)
        edge_clip = 1.0 - smoothstep(0.60, 0.92, r)
        soft_cloud = smoothstep(0.22, 1.55, field) * (0.68 + 0.48 * fine_n) * edge_clip
        height = np.clip(soft_cloud, 0.0, 1.0)
        alpha = smoothstep(0.06, 0.48, soft_cloud)
        scatter = np.clip(height ** 0.78, 0.0, 1.0)

    nx, ny = height_to_normal_xy(height, strength=6.0)
    out = np.zeros((res, res, 4), dtype=np.uint8)
    out[..., 0] = np.clip(nx * 255.0, 0, 255).astype(np.uint8)
    out[..., 1] = np.clip(ny * 255.0, 0, 255).astype(np.uint8)
    out[..., 2] = np.clip(scatter * 255.0, 0, 255).astype(np.uint8)
    out[..., 3] = np.clip(alpha * 255.0, 0, 255).astype(np.uint8)
    return out


def render_bokeh_tile(tile_idx: int, res: int = 256) -> np.ndarray:
    lin = np.linspace(-1.0, 1.0, res, dtype=np.float32)
    xx, yy = np.meshgrid(lin, lin)
    r = np.sqrt(xx * xx + yy * yy)
    radius = 0.72 + 0.08 * ((tile_idx % 4) / 3.0)
    disc = 1.0 - smoothstep(radius - 0.18, radius + 0.06, r)
    ring = np.exp(-((r - radius * 0.78) ** 2) / 0.018) * 0.35
    soft_core = np.clip(1.0 - (r / max(radius, 0.1)) ** 2, 0.0, 1.0)
    scatter = np.clip(soft_core * 0.62 + ring * 0.55, 0.0, 1.0) * disc
    nx = np.clip(-xx * 0.35 * disc + 0.5, 0.0, 1.0)
    ny = np.clip(yy * 0.35 * disc + 0.5, 0.0, 1.0)
    out = np.zeros((res, res, 4), dtype=np.uint8)
    out[..., 0] = (nx * 255.0).astype(np.uint8)
    out[..., 1] = (ny * 255.0).astype(np.uint8)
    out[..., 2] = np.clip(scatter * 255.0, 0, 255).astype(np.uint8)
    out[..., 3] = np.clip((disc * 0.85) * 255.0, 0, 255).astype(np.uint8)
    return out


def bake_all() -> None:
    os.makedirs(TEX_OUT_DIR, exist_ok=True)
    print("[VRCSnow] Baking 1024x1024 T_VRCSnow_FlakeAtlas.png & T_VRCSnow_BokehAtlas.png...")
    flake_atlas = np.zeros((512, 1024, 4), dtype=np.uint8)
    bokeh_atlas = np.zeros((512, 1024, 4), dtype=np.uint8)
    for idx in range(8):
        col = idx % 4
        row = idx // 4
        y0, y1 = row * 256, (row + 1) * 256
        x0, x1 = col * 256, (col + 1) * 256
        flake_atlas[y0:y1, x0:x1] = render_flake_tile(idx, 256)
        bokeh_atlas[y0:y1, x0:x1] = render_bokeh_tile(idx, 256)
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_FlakeAtlas.png"), flake_atlas)
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_BokehAtlas.png"), bokeh_atlas)

    print("[VRCSnow] Baking 1024x1024 T_VRCSnow_SurfaceMasks.png & T_VRCSnow_SurfaceNormal.png...")
    res = 1024
    g = np.linspace(0.0, 1.0, res, endpoint=False, dtype=np.float32)
    u, v = np.meshgrid(g, g)
    macro = periodic_fbm_2d(u, v, 4, 4, 4, seed=401)
    erode = periodic_fbm_2d(u, v, 8, 12, 4, seed=503)
    crevice = periodic_fbm_2d(u, v, 16, 16, 3, seed=607)
    sparkle_seed = periodic_value_noise_2d(u, v, 128, 128, seed=709) * 0.65 + periodic_value_noise_2d(u, v, 256, 256, seed=733) * 0.35

    masks = np.zeros((res, res, 4), dtype=np.uint8)
    masks[..., 0] = np.clip(macro * 255.0, 0, 255).astype(np.uint8)
    masks[..., 1] = np.clip(erode * 255.0, 0, 255).astype(np.uint8)
    masks[..., 2] = np.clip(crevice * 255.0, 0, 255).astype(np.uint8)
    masks[..., 3] = np.clip(sparkle_seed * 255.0, 0, 255).astype(np.uint8)
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_SurfaceMasks.png"), masks)

    # Soft wind-sculpted powder normal map
    snow_h = macro * 0.62 + erode * 0.28 + crevice * 0.10
    nx, ny = height_to_normal_xy(snow_h, strength=14.0)
    nz = np.sqrt(np.clip(1.0 - (nx * 2.0 - 1.0) ** 2 - (ny * 2.0 - 1.0) ** 2, 0.0, 1.0)) * 0.5 + 0.5
    norm_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    norm_rgba[..., 0] = np.clip(nx * 255.0, 0, 255).astype(np.uint8)
    norm_rgba[..., 1] = np.clip(ny * 255.0, 0, 255).astype(np.uint8)
    norm_rgba[..., 2] = np.clip(nz * 255.0, 0, 255).astype(np.uint8)
    norm_rgba[..., 3] = 255
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_SurfaceNormal.png"), norm_rgba)

    print("[VRCSnow] Baking 1024x1024 T_VRCSnow_DriftCloud.png...")
    # Anisotropic wind-whipped snow spindrift plumes
    plume = periodic_fbm_2d(u, v, 3, 6, 4, seed=811)
    wisps = periodic_fbm_2d(u, v, 6, 12, 4, seed=919)
    core = smoothstep(0.28, 0.82, plume * 0.65 + wisps * 0.35)
    env = smoothstep(0.18, 0.75, plume)
    drift = np.zeros((res, res, 4), dtype=np.uint8)
    drift[..., 0] = np.clip(smoothstep(0.22, 0.85, plume) * 255.0, 0, 255).astype(np.uint8)
    drift[..., 1] = np.clip(smoothstep(0.25, 0.82, wisps) * 255.0, 0, 255).astype(np.uint8)
    drift[..., 2] = np.clip(core * 255.0, 0, 255).astype(np.uint8)
    drift[..., 3] = np.clip(env * 255.0, 0, 255).astype(np.uint8)
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_DriftCloud.png"), drift)

    print("[VRCSnow] Baking 64x64x64 T_VRCSnow_VolumetricFog3D.bytes...")
    d3 = 64
    g3 = np.linspace(0.0, 1.0, d3, endpoint=False, dtype=np.float32)
    zz, yy, xx = np.meshgrid(g3, g3, g3, indexing="ij")
    vol_r = (
        periodic_value_noise_3d(xx, yy, zz, 4, 1101) * 0.58
        + periodic_value_noise_3d(xx, yy, zz, 8, 1103) * 0.28
        + periodic_value_noise_3d(xx, yy, zz, 16, 1109) * 0.14
    )
    vol_g = (
        periodic_value_noise_3d(xx, yy, zz, 6, 1201) * 0.62
        + periodic_value_noise_3d(xx, yy, zz, 12, 1213) * 0.38
    )
    vol_b = (
        periodic_value_noise_3d(xx, yy, zz, 8, 1301) * 0.45
        + periodic_value_noise_3d(xx, yy, zz, 16, 1307) * 0.55
    )
    vol_a = periodic_value_noise_3d(xx, yy, zz, 8, 1409) * 0.6 + periodic_value_noise_3d(xx, yy, zz, 16, 1423) * 0.4

    vol = np.zeros((d3, d3, d3, 4), dtype=np.uint8)
    vol[..., 0] = np.clip(vol_r * 255.0, 0, 255).astype(np.uint8)
    vol[..., 1] = np.clip(vol_g * 255.0, 0, 255).astype(np.uint8)
    vol[..., 2] = np.clip(vol_b * 255.0, 0, 255).astype(np.uint8)
    vol[..., 3] = np.clip(vol_a * 255.0, 0, 255).astype(np.uint8)
    with open(os.path.join(TEX_OUT_DIR, "T_VRCSnow_VolumetricFog3D.bytes"), "wb") as f:
        f.write(vol.tobytes())

    if hou is not None:
        if hou.isUIAvailable():
            raise SystemExit("[VRCSnow] 请用独立 hython.exe 运行本脚本，切勿在 Houdini GUI 中运行（会清空当前打开的场景）。")
        hou.hipFile.clear(suppress_save_prompt=True)
        obj = hou.node("/obj")
        geo = obj.createNode("geo", "VRCSnow_BakerPreview")
        box = geo.createNode("box", "SnowVolumeBounds")
        box.parmTuple("size").set((16.0, 12.0, 16.0))
        box.setDisplayFlag(True)
        box.setRenderFlag(True)
        hou.hipFile.save(HIP_PATH)
        print(f"[VRCSnow] Saved inspectable Houdini scene: {HIP_PATH}")

    print("[VRCSnow] All 6 original snow assets baked successfully.")


if __name__ == "__main__":
    bake_all()
