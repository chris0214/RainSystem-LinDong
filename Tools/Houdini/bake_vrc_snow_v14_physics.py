"""
VRCSnowSystem v1.4 — Physics-Based DLA Dendritic Window Frost (A+B Hybrid) & Blue Noise Baker
==============================================================================================
Runs via Houdini 22 hython.exe (M:\\HoudiniEngine\\bin\\hython.exe) with NumPy.

Outputs in Assets/VRCSnowSystem/Textures/:
  1. T_VRCSnow_BlueNoise64.png       (64x64 tileable Void-and-Cluster spectral Blue Noise for VR Raymarch fog)
  2. T_VRCSnow_WindowFrost_DLA.png   (1024x1024 A+B Hybrid Window Frost:
        R: Physical ArrivalTime (0 = freezes first at cold corners/bottom, 1 = freezes last / stays clear!)
        G: Crisp 60-deg Dendritic Fern / Pine Ice Crystal Plume heightfield (Kim & Lin SCA growth morphology)
        B: Angular Solid Crushed-Ice Plate fracture & rime crust ridges (A-style frozen ice plate)
        A: Soft organic vapor condensation cloud & crystal facet sparkle seed)
  3. T_VRCSnow_WindowFrost_N.png     (1024x1024 combined crushed-ice facet + dendritic crystal ridge OpenGL NormalMap)
"""

import math
import os
import struct
import zlib
import numpy as np

ROOT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
TEX_OUT_DIR = os.path.join(ROOT_DIR, "Assets", "VRCSnowSystem", "Textures")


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


def smoothstep(e0: float, e1: float, x: np.ndarray) -> np.ndarray:
    t = np.clip((x - e0) / max(e1 - e0, 1e-6), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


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
    return (v00 + (v10 - v00) * sx) * (1.0 - sy) + (v01 + (v11 - v01) * sx) * sy


def periodic_fbm_2d(u: np.ndarray, v: np.ndarray, bpx: int, bpy: int, octaves: int, seed: int) -> np.ndarray:
    acc = np.zeros_like(u, dtype=np.float32)
    amp = 0.5
    norm = 0.0
    for o in range(octaves):
        m = 1 << o
        acc += amp * periodic_value_noise_2d(u, v, bpx * m, bpy * m, seed + o * 97)
        norm += amp
        amp *= 0.5
    return acc / max(norm, 1e-6)


def periodic_voronoi_f1_f2(u: np.ndarray, v: np.ndarray, px: int, py: int, seed: int):
    x = u * px
    y = v * py
    ix = np.floor(x).astype(np.int64)
    iy = np.floor(y).astype(np.int64)
    fx = x - ix
    fy = y - iy

    f1 = np.full_like(u, 10.0, dtype=np.float32)
    f2 = np.full_like(u, 10.0, dtype=np.float32)
    best_id = np.zeros_like(u, dtype=np.float32)
    best_dx = np.zeros_like(u, dtype=np.float32)
    best_dy = np.zeros_like(u, dtype=np.float32)

    for oy in (-1, 0, 1):
        for ox in (-1, 0, 1):
            cx = (ix + ox) % px
            cy = (iy + oy) % py
            jx = _hash2(cx, cy, seed)
            jy = _hash2(cx, cy, seed + 7919)
            cid = _hash2(cx, cy, seed + 15485)
            dx = (ox + jx) - fx
            dy = (oy + jy) - fy
            d = np.sqrt(dx * dx + dy * dy)
            closer1 = d < f1
            closer2 = (~closer1) & (d < f2)
            f2 = np.where(closer1, f1, np.where(closer2, d, f2))
            f1 = np.where(closer1, d, f1)
            best_id = np.where(closer1, cid, best_id)
            best_dx = np.where(closer1, dx, best_dx)
            best_dy = np.where(closer1, dy, best_dy)

    return f1, f2, best_id, best_dx, best_dy


def height_to_normal_rgb(h: np.ndarray, strength: float) -> tuple:
    dx = (np.roll(h, -1, axis=1) - np.roll(h, 1, axis=1)) * (0.5 * strength)
    dy = (np.roll(h, -1, axis=0) - np.roll(h, 1, axis=0)) * (0.5 * strength)
    nx = -dx
    ny = dy
    nz = np.ones_like(h, dtype=np.float32)
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    return (
        np.clip(nx * inv * 0.5 + 0.5, 0.0, 1.0),
        np.clip(ny * inv * 0.5 + 0.5, 0.0, 1.0),
        np.clip(nz * inv * 0.5 + 0.5, 0.0, 1.0),
    )


# =============================================================================
# PART 1: TRUE 64x64 VOID-AND-CLUSTER SPECTRAL BLUE NOISE (For VR Raymarch Fog)
# =============================================================================
def generate_blue_noise_channel(size: int, seed: int) -> np.ndarray:
    """
    Fast toroidal Void-and-Cluster Blue Noise (Ulichney 1993) on size x size grid.
    Produces an ideal uniform-histogram, high-frequency blue-noise dither mask with zero clumping!
    """
    rng = np.random.default_rng(seed)
    n = size * size
    sigma = 1.9

    # Precompute toroidal Gaussian energy kernel (shifted centered at [0,0])
    idx = np.arange(size, dtype=np.float32)
    d = np.minimum(idx, size - idx)
    dx2, dy2 = np.meshgrid(d * d, d * d)
    kernel = np.exp(-(dx2 + dy2) / (2.0 * sigma * sigma)).astype(np.float32)

    # Seed initial binary pattern (~10% white pixels) and relax clusters -> voids
    m_init = max(16, n // 10)
    perm = rng.permutation(n)
    binary = np.zeros((size, size), dtype=np.bool_)
    energy = np.zeros((size, size), dtype=np.float32)

    def add_point(y: int, x: int):
        binary[y, x] = True
        energy[:] += np.roll(np.roll(kernel, y, axis=0), x, axis=1)

    def remove_point(y: int, x: int):
        binary[y, x] = False
        energy[:] -= np.roll(np.roll(kernel, y, axis=0), x, axis=1)

    for p in perm[:m_init]:
        add_point(int(p // size), int(p % size))

    # Relax initial seed to well-distributed blue noise prototype
    for _ in range(m_init * 2):
        # Tightest cluster among 1s
        e_ones = np.where(binary, energy, -1e9)
        cy, cx = divmod(int(np.argmax(e_ones)), size)
        remove_point(cy, cx)
        # Largest void among 0s
        e_zeros = np.where(~binary, energy, 1e9)
        vy, vx = divmod(int(np.argmin(e_zeros)), size)
        add_point(vy, vx)
        if vy == cy and vx == cx:
            break

    ranks = np.zeros((size, size), dtype=np.int32)
    proto_bin = binary.copy()
    proto_energy = energy.copy()

    # Phase 1: Drain prototype down to 0 (ranks m_init-1 down to 0)
    b1 = proto_bin.copy()
    e1 = proto_energy.copy()
    for r in range(m_init - 1, -1, -1):
        e_ones = np.where(b1, e1, -1e9)
        cy, cx = divmod(int(np.argmax(e_ones)), size)
        b1[cy, cx] = False
        e1 -= np.roll(np.roll(kernel, cy, axis=0), cx, axis=1)
        ranks[cy, cx] = r

    # Phase 2: Fill voids up to n/2
    b2 = proto_bin.copy()
    e2 = proto_energy.copy()
    half_n = n // 2
    for r in range(m_init, half_n):
        e_zeros = np.where(~b2, e2, 1e9)
        vy, vx = divmod(int(np.argmin(e_zeros)), size)
        b2[vy, vx] = True
        e2 += np.roll(np.roll(kernel, vy, axis=0), vx, axis=1)
        ranks[vy, vx] = r

    # Phase 3: Invert and drain remaining voids (ranks half_n .. n-1)
    b3 = ~b2
    # Recompute exact energy of inverted binary mask via FFT
    e3 = np.real(np.fft.ifft2(np.fft.fft2(b3.astype(np.float32)) * np.fft.fft2(kernel))).astype(np.float32)
    for r in range(half_n, n):
        e_ones = np.where(b3, e3, -1e9)
        cy, cx = divmod(int(np.argmax(e_ones)), size)
        b3[cy, cx] = False
        e3 -= np.roll(np.roll(kernel, cy, axis=0), cx, axis=1)
        ranks[cy, cx] = r

    return (ranks.astype(np.float32) + 0.5) / float(n)


def bake_blue_noise_64() -> None:
    print("[Houdini 22] Generating 64x64 Void-and-Cluster spectral Blue Noise (T_VRCSnow_BlueNoise64.png)...")
    size = 64
    rgba = np.zeros((size, size, 4), dtype=np.uint8)
    for ch, seed in enumerate([1013, 2029, 3041, 4057]):
        bn = generate_blue_noise_channel(size, seed)
        rgba[..., ch] = np.clip(bn * 255.0, 0, 255).astype(np.uint8)
    out_path = os.path.join(TEX_OUT_DIR, "T_VRCSnow_BlueNoise64.png")
    save_rgba_png(out_path, rgba)
    print(f"  -> Saved {out_path}")


# =============================================================================
# PART 2: PHYSICS-INSPIRED A+B HYBRID WINDOW FROST (CRUSHED ICE PLATE + DLA 60° FERN PLUMES!)
# =============================================================================
def stamp_crystal_segment(
    height_buf: np.ndarray,
    time_buf: np.ndarray,
    x0: float, y0: float,
    x1: float, y1: float,
    w0: float, w1: float,
    h0: float, h1: float,
    t0: float, t1: float,
    res: int,
) -> None:
    """Rasterizes a crisp bevelled crystalline ice-fern segment onto height_buf & arrival time_buf."""
    max_w = max(w0, w1) + 1.5
    min_x = max(0, int(math.floor(min(x0, x1) - max_w)))
    max_x = min(res - 1, int(math.ceil(max(x0, x1) + max_w)))
    min_y = max(0, int(math.floor(min(y0, y1) - max_w)))
    max_y = min(res - 1, int(math.ceil(max(y0, y1) + max_w)))
    if min_x > max_x or min_y > max_y:
        return

    xs = np.arange(min_x, max_x + 1, dtype=np.float32)[None, :]
    ys = np.arange(min_y, max_y + 1, dtype=np.float32)[:, None]

    vx = x1 - x0
    vy = y1 - y0
    len2 = vx * vx + vy * vy + 1e-6
    proj = np.clip(((xs - x0) * vx + (ys - y0) * vy) / len2, 0.0, 1.0)

    px = x0 + vx * proj
    py = y0 + vy * proj
    dist = np.sqrt((xs - px) ** 2 + (ys - py) ** 2)

    width = w0 + (w1 - w0) * proj
    # Sharp triangular crystalline ridge profile (real prismatic ice needle cross-section!)
    profile = np.clip(1.0 - dist / np.maximum(width, 0.45), 0.0, 1.0)
    profile = np.power(profile, 0.72)

    h_val = (h0 + (h1 - h0) * proj) * profile
    t_val = (t0 + (t1 - t0) * proj) + (1.0 - profile) * 0.045

    sub_h = height_buf[min_y:max_y + 1, min_x:max_x + 1]
    sub_t = time_buf[min_y:max_y + 1, min_x:max_x + 1]

    hit = profile > 0.02
    sub_h[:] = np.maximum(sub_h, h_val)
    sub_t[:] = np.where(hit, np.minimum(sub_t, t_val), sub_t)


def grow_dendritic_fern_plume(
    height_buf: np.ndarray,
    time_buf: np.ndarray,
    rng: np.random.Generator,
    sx: float, sy: float,
    angle: float,
    length: float,
    width: float,
    t_start: float,
    t_span: float,
    depth: int,
    res: int,
) -> None:
    """
    Recursive 60-degree anisotropic crystalline fern/pine growth (Kim & Lin SCA morphology).
    Curves gently along glass micro-stress lines and sprouts feathery 60-deg side needles!
    """
    steps = max(4, int(length / (7.0 if depth == 0 else 5.0)))
    step_len = length / float(steps)
    cur_x, cur_y = sx, sy
    cur_ang = angle
    curvature = rng.uniform(-0.045, 0.045) if depth == 0 else rng.uniform(-0.03, 0.03)

    for s in range(steps):
        frac0 = s / float(steps)
        frac1 = (s + 1) / float(steps)

        cur_ang += curvature + rng.uniform(-0.05, 0.05)
        nx = cur_x + math.cos(cur_ang) * step_len
        ny = cur_y + math.sin(cur_ang) * step_len

        w0 = width * (1.0 - frac0 * 0.78)
        w1 = width * (1.0 - frac1 * 0.78)
        h0 = (1.0 - 0.18 * depth) * (1.0 - frac0 * 0.45)
        h1 = (1.0 - 0.18 * depth) * (1.0 - frac1 * 0.45)
        t0 = t_start + frac0 * t_span
        t1 = t_start + frac1 * t_span

        stamp_crystal_segment(height_buf, time_buf, cur_x, cur_y, nx, ny, w0, w1, h0, h1, t0, t1, res)

        # Sprout characteristic 60-degree hexagonal ice crystal side fronds!
        if depth < 2 and frac0 > 0.08 and frac0 < 0.92:
            # Bilateral 60° crystalline needles (slightly varied 42°..66° for natural feathering)
            branch_prob = 0.88 if depth == 0 else 0.72
            for side in (-1.0, 1.0):
                if rng.random() < branch_prob:
                    sub_ang = cur_ang + side * math.radians(rng.uniform(44.0, 64.0))
                    # Envelope: longest fronds near lower/mid trunk, tapering gracefully toward tip!
                    env = math.sin(min(1.0, (frac0 + 0.12) * 0.88) * math.pi)
                    sub_len = length * (0.34 if depth == 0 else 0.42) * (0.45 + 0.65 * env) * rng.uniform(0.72, 1.28)
                    if sub_len >= 5.5:
                        sub_w = max(1.0, w0 * 0.68)
                        grow_dendritic_fern_plume(
                            height_buf, time_buf, rng,
                            nx, ny, sub_ang, sub_len, sub_w,
                            t1 + 0.015, t_span * (0.45 if depth == 0 else 0.35),
                            depth + 1, res,
                        )

        cur_x, cur_y = nx, ny
        if cur_x < -20 or cur_x > res + 20 or cur_y < -20 or cur_y > res + 20:
            break


def bake_window_frost_dla_ab(res: int = 1024) -> None:
    """
    Bakes A+B Hybrid Window Frost (1024x1024):
      A: Asymmetric thick fractured crushed-ice plate along cold sill, corners & edges
      B: True sweeping 60-deg dendritic ice fern/pine crystal plumes growing from discrete nucleation points
      + Smooth vapor condensation halo for Walter et al. 2007 continuous roughness transition!
    Note: UV origin (0,0) is bottom-left in Unity -> row 0 = bottom (v=0) when saved bottom-up?
    PNG row 0 is TOP of image (Unity v = 1.0), row res-1 is BOTTOM of image (Unity v = 0.0)!
    """
    print("[Houdini 22] Simulating A+B Hybrid Window Frost (Crushed-Ice Plate + 60-deg Dendritic Fern Plumes)...")
    g = np.linspace(0.0, 1.0, res, endpoint=False, dtype=np.float32)
    # In PNG: row 0 = top (Unity v=1), row res-1 = bottom (Unity v=0)!
    u, v_topdown = np.meshgrid(g, g)
    v = 1.0 - v_topdown  # Unity V: 0 = bottom sill, 1 = top frame!

    # 1. Multi-scale angular crushed-ice crystal facets (A-style frozen ice plate!)
    f1_a, f2_a, id_a, dx_a, dy_a = periodic_voronoi_f1_f2(u, v, 42, 42, seed=6101)
    edge_a = smoothstep(0.0, 0.22, f2_a - f1_a)
    ang_a = id_a * math.tau * 3.7
    tilt_a = np.clip(0.5 + (dx_a * np.cos(ang_a) + dy_a * np.sin(ang_a)) * 0.65, 0.0, 1.0)

    f1_b, f2_b, id_b, dx_b, dy_b = periodic_voronoi_f1_f2(u, v, 92, 92, seed=6209)
    edge_b = smoothstep(0.0, 0.26, f2_b - f1_b)
    ang_b = id_b * math.tau * 5.3
    tilt_b = np.clip(0.5 + (dx_b * np.cos(ang_b) + dy_b * np.sin(ang_b)) * 0.70, 0.0, 1.0)

    f1_c, f2_c, id_c, _, _ = periodic_voronoi_f1_f2(u, v, 176, 176, seed=6323)
    edge_c = smoothstep(0.0, 0.30, f2_c - f1_c)

    crushed_plate_h = tilt_a * edge_a * 0.46 + tilt_b * edge_b * 0.36 + (1.0 - f1_c) * edge_c * 0.18
    crushed_ridges = np.clip((1.0 - edge_a) * 0.62 + (1.0 - edge_b) * 0.52 + (1.0 - edge_c) * 0.34, 0.0, 1.0)

    # 2. Asymmetric thermal cold-frame plate arrival time (breaks the uniform rectangular donut completely!)
    # Notice: thick cold freeze at bottom-left, bottom sill, and upper-right corner; lighter & irregular elsewhere!
    edge_l = u
    edge_r = 1.0 - u
    edge_b = v
    edge_t = 1.0 - v

    # Asymmetric spatial thermal bias (real windows have uneven drafts & sunlight!)
    asymm_flow = periodic_fbm_2d(u, v, 2, 2, 4, seed=6401)
    jagged_warp = periodic_fbm_2d(u, v, 10, 10, 4, seed=6449)
    fine_splinter = periodic_fbm_2d(u, v, 36, 36, 3, seed=6521)

    # Distance to cold borders weighted asymmetrically (bottom & corners freeze deepest; top-middle stays much clearer!)
    d_bottom = edge_b / (0.26 + 0.18 * asymm_flow)
    d_left   = edge_l / (0.19 + 0.16 * (1.0 - v) + 0.10 * asymm_flow)
    d_right  = edge_r / (0.15 + 0.14 * asymm_flow + 0.10 * v)
    d_top    = edge_t / (0.10 + 0.12 * asymm_flow)

    # Corner pockets freeze rapidly into thick triangular ice crusts
    d_bl = np.sqrt(edge_l ** 2 + edge_b ** 2) / 0.44
    d_br = np.sqrt(edge_r ** 2 + edge_b ** 2) / 0.38
    d_tl = np.sqrt(edge_l ** 2 + edge_t ** 2) / 0.32
    d_tr = np.sqrt(edge_r ** 2 + edge_t ** 2) / 0.36

    d_min = np.minimum.reduce([d_bottom, d_left, d_right, d_top, d_bl, d_br, d_tl, d_tr])
    # Add fractal crystal breakup so ice-plate frontier snaps along jagged shard boundaries
    plate_arrival = np.clip(
        d_min * 0.66
        + (1.0 - jagged_warp) * 0.24
        + (1.0 - fine_splinter) * 0.11
        + (0.5 - id_a) * 0.08,
        0.0, 1.0,
    )

    # 3. True 60-degree Dendritic Fern / Pine Crystal Plumes growing from discrete nucleation points (B-style!)
    # Coordinate convention in pixel buffer: y = 0 is TOP (v=1), y = res-1 is BOTTOM (v=0)!
    fern_h = np.zeros((res, res), dtype=np.float32)
    fern_t = np.ones((res, res), dtype=np.float32)
    rng = np.random.default_rng(20261204)

    # Bottom-left sweeping fern bouquet (rich asymmetric focal corner)
    seeds = [
        # (x_norm, y_png_norm, base_angle_deg, length_px, width_px, t_start, t_span)
        # Bottom-left corner dramatic pine/fern sprays sweeping up-right
        (0.01, 0.99, -42.0, 390.0, 4.8, 0.10, 0.52),
        (0.02, 0.93, -24.0, 310.0, 4.2, 0.14, 0.48),
        (0.09, 0.99, -64.0, 340.0, 4.4, 0.12, 0.50),
        (0.00, 0.80, -15.0, 240.0, 3.6, 0.18, 0.46),
        (0.18, 0.99, -78.0, 250.0, 3.8, 0.16, 0.48),
        # Bottom sill medium organic fern tufts (uneven heights — zero flat line!)
        (0.32, 0.99, -95.0, 185.0, 3.4, 0.20, 0.45),
        (0.45, 0.99, -72.0, 220.0, 3.6, 0.22, 0.46),
        (0.62, 0.99, -108.0, 195.0, 3.4, 0.20, 0.45),
        (0.76, 0.99, -118.0, 265.0, 3.9, 0.16, 0.48),
        # Bottom-right corner sweeping plumes up-left
        (0.99, 0.98, -138.0, 355.0, 4.5, 0.12, 0.50),
        (0.99, 0.87, -156.0, 260.0, 3.8, 0.18, 0.46),
        (0.91, 0.99, -115.0, 290.0, 4.0, 0.15, 0.48),
        # Left frame mid-height asymmetric feathery crystal plumes
        (0.00, 0.62, -6.0, 210.0, 3.5, 0.22, 0.46),
        (0.00, 0.44, 14.0, 175.0, 3.2, 0.28, 0.44),
        (0.00, 0.24, 28.0, 230.0, 3.6, 0.20, 0.48),
        # Top-left corner delicate crystalline spray
        (0.02, 0.02, 46.0, 280.0, 4.0, 0.18, 0.48),
        (0.14, 0.01, 74.0, 175.0, 3.1, 0.28, 0.45),
        # Top-right corner graceful fern bouquet (stronger than top-left -> natural asymmetry!)
        (0.99, 0.02, 134.0, 330.0, 4.4, 0.15, 0.50),
        (0.88, 0.01, 112.0, 225.0, 3.6, 0.22, 0.46),
        (0.99, 0.18, 160.0, 235.0, 3.6, 0.20, 0.48),
        # Right frame lower-mid accent plume
        (0.99, 0.54, 195.0, 190.0, 3.3, 0.26, 0.46),
        (0.99, 0.72, 172.0, 215.0, 3.5, 0.22, 0.46),
        # Subtle delicate top-center wisps (very short so upper-center window stays clear!)
        (0.38, 0.01, 98.0, 110.0, 2.6, 0.36, 0.42),
        (0.66, 0.01, 82.0, 130.0, 2.8, 0.34, 0.42),
    ]

    # Add 26 smaller secondary edge crystal tufts scattered organically around the frame perimeter
    for _ in range(26):
        side = int(rng.integers(0, 4))
        if side == 0:  # bottom
            sx_n, sy_n = rng.uniform(0.05, 0.95), 0.995
            ang_d = rng.uniform(-130.0, -50.0)
            lpx = rng.uniform(75.0, 165.0)
        elif side == 1:  # left
            sx_n, sy_n = 0.005, rng.uniform(0.08, 0.92)
            ang_d = rng.uniform(-42.0, 42.0)
            lpx = rng.uniform(65.0, 145.0)
        elif side == 2:  # right
            sx_n, sy_n = 0.995, rng.uniform(0.08, 0.92)
            ang_d = rng.uniform(138.0, 222.0)
            lpx = rng.uniform(65.0, 145.0)
        else:  # top
            sx_n, sy_n = rng.uniform(0.08, 0.92), 0.005
            ang_d = rng.uniform(55.0, 125.0)
            lpx = rng.uniform(50.0, 105.0)
        seeds.append((sx_n, sy_n, ang_d, lpx, rng.uniform(2.2, 3.2), rng.uniform(0.18, 0.36), 0.42))

    for sx_n, sy_n, ang_d, lpx, wpx, ts, tspan in seeds:
        grow_dendritic_fern_plume(
            fern_h, fern_t, rng,
            sx_n * res, sy_n * res,
            math.radians(ang_d), lpx, wpx,
            ts, tspan, 0, res,
        )

    # Subtle frosty crystalline micro-texture inside the fern fronds (so needles shimmer like real frost!)
    fern_crystal = np.clip(fern_h * (0.76 + 0.34 * fine_splinter + 0.18 * crushed_ridges), 0.0, 1.0)

    # Combined Physical ArrivalTime (0 = freezes first, 1 = stays clear):
    # Thick crushed-ice plate dominates near cold sill/edges; sweeping DLA fern plumes shoot far ahead of the plate!
    combined_arrival = np.minimum(plate_arrival, fern_t)
    combined_arrival = np.clip(combined_arrival, 0.0, 1.0)

    # Vapor condensation cloud & sparkle seed (for Walter 2007 continuous roughness halo ahead of ice front!)
    vapor_cloud = smoothstep(0.18, 0.85, periodic_fbm_2d(u, v, 4, 4, 4, seed=6607) * 0.65 + jagged_warp * 0.35)
    sparkle_mix = np.clip(vapor_cloud * 0.55 + (id_b * 0.5 + id_c * 0.5) * 0.45, 0.0, 1.0)

    dla_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    dla_rgba[..., 0] = np.clip(combined_arrival * 255.0, 0, 255).astype(np.uint8)  # R: Physical ArrivalTime
    dla_rgba[..., 1] = np.clip(fern_crystal * 255.0, 0, 255).astype(np.uint8)      # G: 60-deg Dendritic Fern Plumes (B)
    dla_rgba[..., 2] = np.clip(crushed_ridges * 255.0, 0, 255).astype(np.uint8)    # B: Crushed-Ice Plate Ridges (A)
    dla_rgba[..., 3] = np.clip(sparkle_mix * 255.0, 0, 255).astype(np.uint8)       # A: Vapor Halo + Sparkle Seed
    dla_path = os.path.join(TEX_OUT_DIR, "T_VRCSnow_WindowFrost_DLA.png")
    save_rgba_png(dla_path, dla_rgba)

    # Combined Optical Normal Map: crushed-ice angular facets + sharp crystalline dendritic fern bevels!
    # Keep fern ridges extra crisp while crushed-ice facets provide solid ice-plate prism refraction!
    combined_h = crushed_plate_h * 0.58 + fern_crystal * 0.42
    nx, ny, nz = height_to_normal_rgb(combined_h, strength=14.0)
    n_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    n_rgba[..., 0] = (nx * 255.0).astype(np.uint8)
    n_rgba[..., 1] = (ny * 255.0).astype(np.uint8)
    n_rgba[..., 2] = (nz * 255.0).astype(np.uint8)
    n_rgba[..., 3] = 255
    n_path = os.path.join(TEX_OUT_DIR, "T_VRCSnow_WindowFrost_N.png")
    save_rgba_png(n_path, n_rgba)
    print(f"  -> Saved {dla_path} & {n_path}")


if __name__ == "__main__":
    bake_blue_noise_64()
    bake_window_frost_dla_ab(1024)
    print("[Houdini 22] v1.4 Blue Noise & A+B DLA Window Frost baked cleanly!")
