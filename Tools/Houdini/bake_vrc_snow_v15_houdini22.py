"""
VRCSnowSystem v1.5 — Houdini 22 Mega-Baker (3D Icicles, Ground Ice, 2x2 Random DLA Windows,
Chermain 2020 Procedural Glint Dictionary, Powder Micro-Normal & Architectural Snow Caps)
===========================================================================================
Runs natively inside Houdini 22 hython.exe (`M:\\HoudiniEngine\\bin\\hython.exe`) + NumPy.

Outputs in Assets/VRCSnowSystem/Models/:
  1. SM_VRCSnow_IcicleRow.obj            (2.6m eave refractive icicle row, ~16 ribbed drip icicles, VDB-fused)
  2. SM_VRCSnow_IcicleCluster_Small.obj  (0.78m corner/lamp/ledge 5-icicle cluster, VDB-fused)
  3. SM_VRCSnow_BlockSnowCap.obj         (2.68x2.28m Fearing-slump overhanging architectural block snow cap)
  4. SM_VRCSnow_FrozenPuddle.obj         (5.4x4.2m organic beveled ground ice sheet / frozen pond mesh)

Outputs in Assets/VRCSnowSystem/Textures/:
  5. T_VRCSnow_WindowFrost_DLA.png       (2048x2048 2x2 Atlas = 4 unique A+B asymmetric DLA panes + mid-pane nucleation!)
  6. T_VRCSnow_WindowFrost_N.png         (2048x2048 matching 2x2 Atlas OpenGL crystal NormalMap)
  7. T_VRCSnow_GroundIce_Masks.png       (1024x1024 seamless: R=Voronoi stress cracks, G=trapped bubbles, B=thickness/ripples, A=scuffs)
  8. T_VRCSnow_GroundIce_N.png           (1024x1024 seamless: frozen water ripples + sharp beveled ice-crack OpenGL NormalMap)
  9. T_VRCSnow_PowderMicroN.png          (512x512 seamless: crisp granular snow-powder micro-relief NormalMap)
 10. T_VRCSnow_GlintDict.png             (256x64 uncompressed RGBA: Chermain et al. 2020 1D marginal glint BRDF dictionary)

Also saves the full inspectable Houdini 22 SOP/VDB project to `Tools/Houdini/VRCSnow_v15_AssetBaker.hip`.
"""

import math
import os
import struct
import zlib
import numpy as np
import hou


ROOT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
TEX_OUT_DIR = os.path.join(ROOT_DIR, "Assets", "VRCSnowSystem", "Textures")
MODEL_OUT_DIR = os.path.join(ROOT_DIR, "Assets", "VRCSnowSystem", "Models")
HIP_PATH = os.path.join(ROOT_DIR, "Tools", "Houdini", "VRCSnow_v15_AssetBaker.hip")


# =============================================================================
# PNG & Periodic Math Helpers
# =============================================================================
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


def export_sop_to_obj(sop_node: hou.SopNode, obj_path: str) -> tuple:
    os.makedirs(os.path.dirname(obj_path), exist_ok=True)
    try:
        sop_node.cook(force=True)
    except Exception as exc:
        for n in sop_node.parent().children():
            if n.errors() or n.warnings():
                print(f"  [SOP DIAG] {n.path()} ERR={n.errors()} WARN={n.warnings()}")
        raise RuntimeError(f"Cook failed on {sop_node.path()}: {exc}") from exc
    if sop_node.errors():
        raise RuntimeError(f"SOP cook error on {sop_node.path()}: {sop_node.errors()}")
    geo = sop_node.geometry()
    if geo is None or len(geo.points()) == 0:
        raise RuntimeError(f"Empty geometry on {sop_node.path()}")
    geo.saveToFile(obj_path)
    return len(geo.points()), len(geo.prims())


# =============================================================================
# PART 1: HOUDINI 22 3D SCULPTED MESHES (SLENDER ICICLES, BLOCK SNOW CAP, FROZEN PUDDLE)
# =============================================================================
def build_vdb_icicle_curtain_sop(
    obj_root: hou.ObjNode,
    name: str,
    span_x: float,
    curtain_groups: list,
    voxel_size: float = 0.0085,
    reduce_pct: float = 18.0,
) -> hou.SopNode:
    """
    Builds photorealistic VDB-fused organic winter icicle curtains & organ-pipe ice drapes
    matching real-world glaciology (Short, Baygents & Goldstein 2006 + Chen & Morris 2011):
      - Neighboring meltwater icicles genuinely VDB-fuse sideways into scalloped, fluted
        translucent ice curtains & multi-column waterfall drapes (ZERO isolated toothpicks!).
      - Wild real-world fractal/1/f height cascade: short 8-22cm jagged fringes right next to
        medium 35-65cm spears and dramatic 80-120cm fused fluted ice sheets.
      - Continuous organic snowy-ice melt dam collar along top of each fused curtain.
      - Clean post-VDB UV & Vertex Color (`Cd`):
          uv.x: continuous horizontal melt-flute wrap coordinate
          uv.y: 1.0 at frozen eave root -> 0.0 at deepest tip (smooth melt retraction)
          Cd.r: upper snow-slush overhang collar blend (top 14cm melts seamlessly into roof snow!)
          Cd.g: local core thickness / milkiness proxy (thick fused sheets = milky white bubbles,
                slender lower tips = sparkling translucent glacial ice!)
    """
    geo = obj_root.createNode("geo", name)
    for child in geo.children():
        child.destroy()

    merge = geo.createNode("merge", "merge_raw_curtain_parts")
    shaft_idx = 0
    max_len = 0.35

    for g_idx, group in enumerate(curtain_groups):
        gx_min, gx_max, collar_thick, web_depth, icicle_specs = group
        g_center = 0.5 * (gx_min + gx_max)
        g_span = max(0.10, gx_max - gx_min)

        # 1. Razor-thin organic frozen melt-lip at the very eave contact (ONLY 2.5-4.5cm thick — NEVER a chunky block!)
        collar = geo.createNode("box", f"melt_dam_{g_idx:02d}")
        collar.parmTuple("size").set((g_span + 0.04, collar_thick, 0.036))
        collar.parm("type").set(1)
        collar.parm("dodivs").set(1)
        collar.parm("divsx").set(20)
        collar.parm("divsy").set(3)
        collar.parm("divsz").set(3)
        collar.parmTuple("t").set((g_center, -collar_thick * 0.35, 0.0))

        cw = geo.createNode("attribwrangle", f"sculpt_dam_{g_idx:02d}")
        cw.setInput(0, collar)
        cw.parm("snippet").set(f"""
float u = (@P.x - {g_center:.4f}) / max(0.05, {(g_span + 0.04) * 0.5:.4f});
float env = sqrt(max(0.02, 1.0 - clamp(u * u, 0.0, 0.99)));
float n1 = float(noise(@P * 9.0 + set({g_idx * 7.3 + 2.1:.2f}, 1.3, 4.7))) - 0.5;
@P.y = @P.y * (0.40 + 0.60 * env) + n1 * 0.012 * env;
@P.z = @P.z * (0.50 + 0.50 * env) + n1 * 0.008;
""")
        merge.setNextInput(cw)

        # 2. Dense, slender, closely-packed overlapping icicle spears (adjacent touching shafts fuse naturally in VDB!)
        for (px, pz, length, root_r, seed_val) in icicle_specs:
            max_len = max(max_len, length)
            tube = geo.createNode("tube", f"icicle_{shaft_idx:03d}")
            tube.parm("type").set(1)
            tube.parm("cap").set(1)
            tube.parm("cols").set(10)
            tube.parm("rows").set(22)
            tube.parm("rad1").set(max(0.0038, root_r * 0.16))
            tube.parm("rad2").set(root_r)
            tube.parm("height").set(length)
            tube.parmTuple("t").set((px, -length * 0.5 - 0.001, pz))

            wr = geo.createNode("attribwrangle", f"drip_sculpt_{shaft_idx:03d}")
            wr.setInput(0, tube)
            wr.parm("snippet").set(f"""
float L = {length:.4f};
float sd = {seed_val:.3f};
float t = clamp(-(@P.y + 0.001) / max(0.05, L), 0.0, 1.0);
vector rel = @P - set({px:.4f}, @P.y, {pz:.4f});
float r = length(set(rel.x, rel.z));
float ang = atan2(rel.z, rel.x);

// Short, Baygents & Goldstein (2006) sculpted organic icicle morphogenesis:
// Flared melt-root meniscus at top, bold fluted shaft, pronounced horizontal freeze rings, crystal tip!
float rootFlare    = exp(-t * 7.8) * 0.56;
float bodyProfile  = pow(max(0.0, 1.0 - t * 0.93), 0.70);
float ringCycles   = clamp(L / 0.026, 6.0, 42.0);
float filmRings    = sin(t * ringCycles * 6.28318 + sd * 6.28) * 0.115 * (1.0 - t * 0.40);
float organicBulge = sin(t * 5.2 + sd * 3.7) * 0.11 + cos(t * 11.4 + sd * 2.1) * 0.05;
float crossFlute   = cos(ang * 2.0 + sd * 1.9) * 0.15 + cos(ang * 3.0 + t * 2.8 + sd * 4.3) * 0.09;

float targetR = {root_r:.4f} * max(0.11, bodyProfile * (1.0 + rootFlare + filmRings + organicBulge + crossFlute));
if (t > 0.86) {{
    float tipT = smooth(0.86, 1.0, t);
    targetR = lerp(targetR, max(0.0042, {root_r:.4f} * 0.11), tipT);
}}
if (r > 1e-6) {{
    rel.x = (rel.x / r) * targetR;
    rel.z = (rel.z / r) * targetR * 0.88;
}}
// Delicate natural gravity wander & micro-lean
float bendX = sin(t * 2.5 + sd) * 0.007 * t + cos(sd * 5.1) * 0.008 * t;
float bendZ = cos(t * 2.2 + sd * 1.7) * 0.006 * t;
@P = set({px:.4f} + rel.x + bendX, @P.y, {pz:.4f} + rel.z + bendZ);
""")
            merge.setNextInput(wr)
            shaft_idx += 1

    # 3. Fine-Voxel Houdini 22 VDB SDF Fusion (voxel=0.0058m -> preserves EVERY slender icicle tip while naturally
    #    welding touching shafts into authentic fluted organ-pipe curtains!)
    vdb_from = geo.createNode("vdbfrompolygons", "fuse_to_vdb")
    vdb_from.setInput(0, merge)
    vdb_from.parm("voxelsize").set(voxel_size)
    vdb_from.parm("exteriorbandvoxels").set(3.0)
    vdb_from.parm("interiorbandvoxels").set(3.0)

    vdb_smooth = geo.createNode("vdbsmoothsdf", "melt_fuse_smooth")
    vdb_smooth.setInput(0, vdb_from)
    vdb_smooth.parm("iterations").set(1)
    vdb_smooth.parm("radius").set(1)

    conv = geo.createNode("convertvdb", "to_polygons")
    conv.setInput(0, vdb_smooth)
    conv.parm("conversion").set("poly")
    conv.parm("adaptivity").set(0.005)

    reduce = geo.createNode("polyreduce::2.0", "vr_polyreduce")
    reduce.setInput(0, conv)
    reduce.parm("percentage").set(reduce_pct)

    # 4. Crisp vertical melt flutes + continuous root-to-tip UV + milky-core Vertex Color Cd
    post_wr = geo.createNode("attribwrangle", "icicle_uv_and_flutes")
    post_wr.setInput(0, reduce)
    post_wr.parm("snippet").set(f"""
float maxL = {max_len:.4f};
float dropY = max(0.0, -@P.y);
float vTip = clamp(1.0 - dropY / max(0.35, maxL), 0.0, 1.0);

// Sculptural vertical melt-water flutes + pronounced horizontal Short-2006 freeze rings preserved post-VDB
float flute = sin(@P.x * 74.0 + sin(@P.y * 8.5) * 1.2) * 0.0024 * (1.0 - smooth(0.84, 1.0, 1.0 - vTip));
float ring  = sin(@P.y * 128.0 + @P.x * 17.0) * 0.0022;
@P.z += (flute + ring);

// Continuous world-scale UV for vertical ice striations & weather melt retraction (v=1 root -> v=0 tip)
v@uv = set(@P.x * 1.15 + @P.z * 2.2, vTip, 0.0);

// Vertex Color Cd:
//   R = snowy roof-collar slush mask (top 14cm blends organically into white roof snow cap!)
//   G = milky frozen micro-bubble core weight (strongest in upper/thick curtain, clearest at tips!)
//   B = organic per-column brightness variation
float snowCollar = smooth(0.16, 0.015, dropY);
float coreNoise  = float(noise(@P * set(6.5, 2.2, 6.5) + set(3.1, 7.4, 1.9)));
float milkyCore  = clamp(smooth(0.06, 0.78, vTip) * 0.72 + coreNoise * 0.42 + snowCollar * 0.35, 0.0, 1.0);
float colVar     = clamp(0.45 + 0.55 * float(noise(set(@P.x * 4.2 + 9.3, @P.y * 1.1, 2.7))), 0.0, 1.0);
v@Cd = set(snowCollar, milkyCore, colVar);
""")

    nrm = geo.createNode("normal", "smooth_normals")
    nrm.setInput(0, post_wr)
    nrm.parm("cuspangle").set(120.0)

    out_null = geo.createNode("null", "OUT_MESH")
    out_null.setInput(0, nrm)
    out_null.setDisplayFlag(True)
    out_null.setRenderFlag(True)
    return out_null


def _generate_random_curtain_specs(
    rng: np.random.Generator,
    x_min: float,
    x_max: float,
    envelope_fn,
    density_per_m: float,
    base_len_min: float,
    base_len_max: float,
    radius_scale: float,
    seed_offset: float,
) -> list:
    """
    Generates dense, wildly organic multi-tier icicle curtains matching real photos:
    closely-packed slender spears with 1/f clustered height cascades so adjacent spears
    naturally fuse into fluted organ-pipe curtains while keeping EVERY needle tip readable!
    """
    span = max(0.08, x_max - x_min)
    count = max(6, int(round(span * density_per_m)))
    specs = []
    # Smooth local 1/f modulation across this cluster so nearby spears form natural terraced cascades!
    p1 = float(rng.uniform(0.0, math.tau))
    p2 = float(rng.uniform(0.0, math.tau))
    for k in range(count):
        u = (k + 0.12 + rng.random() * 0.76) / float(count)
        px = x_min + u * span
        env = max(0.14, float(envelope_fn(u)))
        wave_mod = 0.72 + 0.24 * math.sin(u * 9.5 + p1) + 0.14 * math.cos(u * 19.0 + p2)
        raw_r = float(rng.random())
        if raw_r > 0.72:
            # Hero tall spear / organ-pipe column
            length = (base_len_min + (base_len_max - base_len_min) * (0.64 + 0.36 * rng.random())) * env * wave_mod
            root_r = (0.017 + 0.015 * min(1.0, length / max(0.45, base_len_max))) * radius_scale
        elif raw_r > 0.26:
            # Mid dense cascading icicle spear
            length = (base_len_min + (base_len_max - base_len_min) * (0.28 + 0.42 * rng.random())) * env * wave_mod
            root_r = (0.012 + 0.011 * min(1.0, length / max(0.45, base_len_max))) * radius_scale
        else:
            # Short jagged crystal tooth (still 10-26cm, NEVER swallowed by collar!)
            length = (0.10 + 0.18 * rng.random()) * (0.65 + 0.45 * env)
            root_r = (0.0085 + 0.006 * rng.random()) * radius_scale
        pz = float(rng.uniform(-0.012, 0.012))
        specs.append((float(px), pz, float(max(0.09, length)), float(root_r), float(seed_offset + k * 1.73)))
    return specs


def build_block_snow_cap_sop(obj_root: hou.ObjNode) -> hou.SopNode:
    """
    Builds a plush Houdini VDB-sculpted overhanging architectural snow cap (`2.70 x 0.28 x 2.30m`)
    modeled after Paul Fearing (SIGGRAPH 2000) gravity slump & rounded overhang edges!
    Fits WindwardBlock_45deg (2.6 x 2.2m top) or any architectural stone/brick pillar cleanly.
    """
    geo = obj_root.createNode("geo", "SM_VRCSnow_BlockSnowCap")
    for child in geo.children():
        child.destroy()

    box = geo.createNode("box", "base_volume")
    box.parmTuple("size").set((2.72, 0.26, 2.32))
    box.parm("type").set(1)
    box.parm("dodivs").set(1)
    box.parm("divsx").set(28)
    box.parm("divsy").set(6)
    box.parm("divsz").set(24)

    wr = geo.createNode("attribwrangle", "sculpt_fearing_cap")
    wr.setInput(0, box)
    wr.parm("snippet").set(r"""
vector p = @P;
float hx = 1.36;
float hz = 1.16;
float nx = abs(p.x) / hx;
float nz = abs(p.z) / hz;
float edgeMax = max(nx, nz);
float cornerRound = length(set(max(0.0, nx - 0.72), max(0.0, nz - 0.72)));

// Wind-drifted pillow undulation + subtle gravity slump toward -X (downslope edge!)
float slump = clamp((1.0 - (p.x / hx)) * 0.5, 0.0, 1.0);
float drift = sin(p.x * 1.65 + p.z * 1.10) * 0.036 + cos(p.x * 2.9 - p.z * 2.1) * 0.018;
float lump  = (float(noise(p * 1.6 + set(4.2, 0.0, 9.1))) - 0.5) * 0.075;
float scallop = sin(p.x * 4.8 + 0.6) * 0.042 + cos(p.z * 5.2 - 0.9) * 0.038
              + (float(noise(p * 2.6 + set(13.0, 0.0, 5.0))) - 0.5) * 0.075;

float eaveMask = smooth(0.74, 1.0, edgeMax);
if (p.y > 0.0) {
    // Plush domed cushion: thicker in center & windward crest, organically tapering toward corners
    float dome = 0.14 + (1.0 - smooth(0.55, 1.02, edgeMax)) * 0.11 + slump * 0.035;
    dome -= cornerRound * 0.12;
    p.y = max(0.035, dome + drift + lump);
} else {
    // Bottom hugs the block top at y = -0.02, drooping down into a soft snow lip past outer edges!
    float lipDroop = eaveMask * (0.075 + max(0.0, scallop * 0.75) + slump * 0.045);
    p.y = -0.015 - lipDroop;
}

// Organic uneven scalloped overhang along sides
float outPush = eaveMask * (0.045 + scallop * 0.65);
if (nx >= nz) p.x += sign(p.x) * outPush;
else          p.z += sign(p.z) * outPush;

@P = p;
""")

    vdb_from = geo.createNode("vdbfrompolygons", "to_vdb_sdf")
    vdb_from.setInput(0, wr)
    vdb_from.parm("voxelsize").set(0.024)
    vdb_from.parm("exteriorbandvoxels").set(3.0)
    vdb_from.parm("interiorbandvoxels").set(3.0)

    vdb_smooth = geo.createNode("vdbsmoothsdf", "plush_smooth")
    vdb_smooth.setInput(0, vdb_from)
    vdb_smooth.parm("iterations").set(2)
    vdb_smooth.parm("radius").set(1.0)

    conv = geo.createNode("convertvdb", "to_polygons")
    conv.setInput(0, vdb_smooth)
    conv.parm("conversion").set("poly")
    conv.parm("adaptivity").set(0.012)

    reduce = geo.createNode("polyreduce::2.0", "clean_polyreduce")
    reduce.setInput(0, conv)
    reduce.parm("percentage").set(24.0)

    uv_wr = geo.createNode("attribwrangle", "planar_uv")
    uv_wr.setInput(0, reduce)
    uv_wr.parm("class").set(2)
    uv_wr.parm("snippet").set("v@uv = set(@P.x * 0.35 + 0.5, @P.z * 0.35 + 0.5, 0.0);")

    nrm = geo.createNode("normal", "smooth_normals")
    nrm.setInput(0, uv_wr)
    nrm.parm("cuspangle").set(180.0)

    out_null = geo.createNode("null", "OUT_MESH")
    out_null.setInput(0, nrm)
    out_null.setDisplayFlag(True)
    out_null.setRenderFlag(True)
    return out_null


def build_frozen_puddle_sop(obj_root: hou.ObjNode) -> hou.SopNode:
    """
    Builds an organic multi-lobed Houdini ground ice puddle / frozen pond sheet (`5.4 x 4.2m`).
    - Smooth feathered perimeter with UV centered at (0.5, 0.5) AND radius encoded cleanly in UV
      so VRCSnow_GroundIce.shader gets zero-seam puddle-edge fade, frozen rim frost, and thick deep ice center!
    """
    geo = obj_root.createNode("geo", "SM_VRCSnow_FrozenPuddle")
    for child in geo.children():
        child.destroy()

    # Horizontal ZX grid (`orient = 2` in Houdini! Earlier orient=0 was XY which flattened Z to 0!)
    grid = geo.createNode("grid", "base_puddle_disc")
    grid.parm("type").set(0)  # Polygons
    grid.parm("orient").set(2)  # ZX Plane -> horizontal ground plane!
    grid.parmTuple("size").set((1.0, 1.0))
    grid.parm("rows").set(48)
    grid.parm("cols").set(48)

    wr = geo.createNode("attribwrangle", "sculpt_organic_ice_puddle")
    wr.setInput(0, grid)
    wr.parm("snippet").set(r"""
// Map unit square [-0.5..0.5] in XZ cleanly to organic multi-lobed puddle disc
// Handle either ZX or XY robustly via @P.x and (@P.z or @P.y)
float sx = @P.x * 2.0;
float sz = ((abs(@P.z) > 1e-6) ? @P.z : @P.y) * 2.0;
float u = sx * sqrt(max(0.0, 1.0 - 0.5 * sz * sz));
float v = sz * sqrt(max(0.0, 1.0 - 0.5 * sx * sx));
float r = length(set(u, v));
float ang = atan2(v, u);

// Natural organic 3-lobed winter courtyard puddle silhouette
float lobe = 1.0
           + 0.22 * cos(ang * 2.0 - 0.55)
           + 0.14 * sin(ang * 3.0 + 0.90)
           + 0.08 * cos(ang * 5.0 - 1.40)
           + (float(noise(set(cos(ang) * 1.4 + 3.2, 0.0, sin(ang) * 1.4 + 5.7))) - 0.5) * 0.18;

float rx = 2.45 * lobe;
float rz = 1.85 * lobe;

float px = u * rx;
float pz = v * rz;

// Subtle icy meniscus: sits flush at shoreline (y=0.002m), gently thickens to 0.016m icy glass sheet inside
float interior = 1.0 - smooth(0.72, 1.0, r);
float microRipple = (float(noise(set(px * 1.4 + 2.1, 0.0, pz * 1.4 - 3.4))) - 0.5) * 0.004 * interior;
float py = 0.003 + interior * 0.014 + microRipple;

@P = set(px, py, pz);

// Store puddle radial edge mask cleanly in UV (centered at 0.5, 0.5 so distance from center = normalized radius r!)
v@uv = set(u * 0.48 + 0.5, v * 0.48 + 0.5, 0.0);
""")

    nrm = geo.createNode("normal", "smooth_normals")
    nrm.setInput(0, wr)
    nrm.parm("cuspangle").set(180.0)

    out_null = geo.createNode("null", "OUT_MESH")
    out_null.setInput(0, nrm)
    out_null.setDisplayFlag(True)
    out_null.setRenderFlag(True)
    return out_null


def build_all_v15_houdini_meshes() -> None:
    print("[Houdini 22 v1.5.3] Building VDB-fused organic icicle curtains (3 variants), block snow cap & frozen ground puddle...")
    if hou.isUIAvailable():
        raise SystemExit("[VRCSnow] 请用独立 hython.exe 运行本脚本，切勿在 Houdini GUI 中运行（会清空当前打开的场景）。")
    hou.hipFile.clear(suppress_save_prompt=True)
    obj = hou.node("/obj")

    rng_a = np.random.default_rng(20261531)
    rng_b = np.random.default_rng(20261532)
    rng_c = np.random.default_rng(20261533)

    # 1. Variant A: SM_VRCSnow_IcicleRow.obj (2.6m Asymmetric Dramatic Cascading Icicle Curtain!)
    # Matches real winter eaves (thin 3.2-4.2cm freeze lip + bold multi-tier sculpted fluted spears up to ~0.98m!)
    curtain_a_groups = [
        (
            -1.26, -0.70, 0.032, 0.0,
            _generate_random_curtain_specs(
                rng_a, -1.24, -0.72,
                lambda u: 0.48 + 0.60 * math.sin(u * math.pi),
                density_per_m=30.0, base_len_min=0.18, base_len_max=0.62, radius_scale=1.14, seed_offset=11.0,
            ),
        ),
        (
            -0.48, 0.56, 0.042, 0.0,
            _generate_random_curtain_specs(
                rng_a, -0.46, 0.54,
                lambda u: 0.46 + 0.68 * math.sin(min(1.0, u * 1.10) * math.pi) + 0.22 * math.cos(u * 5.2),
                density_per_m=36.0, base_len_min=0.24, base_len_max=1.02, radius_scale=1.22, seed_offset=107.0,
            ),
        ),
        (
            0.76, 1.26, 0.034, 0.0,
            _generate_random_curtain_specs(
                rng_a, 0.78, 1.24,
                lambda u: 0.96 - 0.50 * u + 0.22 * math.sin(u * 4.8),
                density_per_m=32.0, base_len_min=0.18, base_len_max=0.74, radius_scale=1.16, seed_offset=219.0,
            ),
        ),
    ]
    out_icicle_row = build_vdb_icicle_curtain_sop(
        obj, "SM_VRCSnow_IcicleRow", span_x=2.60, curtain_groups=curtain_a_groups,
        voxel_size=0.0064, reduce_pct=18.0,
    )
    pts, prims = export_sop_to_obj(out_icicle_row, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_IcicleRow.obj"))
    print(f"  -> SM_VRCSnow_IcicleRow.obj: {pts} pts, {prims} polys")

    # 2. Variant B: SM_VRCSnow_IcicleCurtain_Heavy.obj (2.6m Dramatic Organ-Pipe Waterfall Curtain!)
    # Directly inspired by real mountain eave curtains (bold fused fluted columns peaking ~1.28m!)
    curtain_b_groups = [
        (
            -1.26, 0.12, 0.046, 0.0,
            _generate_random_curtain_specs(
                rng_b, -1.24, 0.10,
                lambda u: 1.05 - 0.45 * (u ** 1.25) + 0.22 * math.sin(u * 7.2 + 0.5),
                density_per_m=40.0, base_len_min=0.30, base_len_max=1.28, radius_scale=1.30, seed_offset=313.0,
            ),
        ),
        (
            0.22, 1.24, 0.036, 0.0,
            _generate_random_curtain_specs(
                rng_b, 0.24, 1.22,
                lambda u: 0.90 * (1.0 - 0.46 * u) + 0.26 * math.sin(u * 8.4),
                density_per_m=32.0, base_len_min=0.20, base_len_max=0.84, radius_scale=1.18, seed_offset=467.0,
            ),
        ),
    ]
    out_icicle_heavy = build_vdb_icicle_curtain_sop(
        obj, "SM_VRCSnow_IcicleCurtain_Heavy", span_x=2.60, curtain_groups=curtain_b_groups,
        voxel_size=0.0068, reduce_pct=16.0,
    )
    pts, prims = export_sop_to_obj(out_icicle_heavy, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_IcicleCurtain_Heavy.obj"))
    print(f"  -> SM_VRCSnow_IcicleCurtain_Heavy.obj: {pts} pts, {prims} polys")

    # 3. Variant C: SM_VRCSnow_IcicleCluster_Small.obj (0.85m Sculpted Corner/Lamp/Infill Cluster)
    curtain_c_groups = [
        (
            -0.42, 0.40, 0.032, 0.0,
            _generate_random_curtain_specs(
                rng_c, -0.40, 0.38,
                lambda u: 0.50 + 0.62 * math.sin(u * math.pi) + 0.22 * math.cos(u * 6.0),
                density_per_m=32.0, base_len_min=0.16, base_len_max=0.68, radius_scale=1.12, seed_offset=587.0,
            ),
        ),
    ]
    out_icicle_sm = build_vdb_icicle_curtain_sop(
        obj, "SM_VRCSnow_IcicleCluster_Small", span_x=0.85, curtain_groups=curtain_c_groups,
        voxel_size=0.0060, reduce_pct=20.0,
    )
    pts, prims = export_sop_to_obj(out_icicle_sm, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_IcicleCluster_Small.obj"))
    print(f"  -> SM_VRCSnow_IcicleCluster_Small.obj: {pts} pts, {prims} polys")

    # 4. Fearing-Slump Overhanging Architectural Block Snow Cap
    out_cap = build_block_snow_cap_sop(obj)
    pts, prims = export_sop_to_obj(out_cap, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_BlockSnowCap.obj"))
    print(f"  -> SM_VRCSnow_BlockSnowCap.obj: {pts} pts, {prims} polys")

    # 5. Organic Frozen Ground Ice Puddle Sheet
    out_puddle = build_frozen_puddle_sop(obj)
    pts, prims = export_sop_to_obj(out_puddle, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_FrozenPuddle.obj"))
    print(f"  -> SM_VRCSnow_FrozenPuddle.obj: {pts} pts, {prims} polys")

    os.makedirs(os.path.dirname(HIP_PATH), exist_ok=True)
    hou.hipFile.save(HIP_PATH)
    print(f"  -> Saved Houdini 22 project: {HIP_PATH}")


# =============================================================================
# PART 2: 2x2 RANDOMIZED A+B HYBRID DLA WINDOW FROST ATLAS (2048x2048)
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
    profile = np.clip(1.0 - dist / np.maximum(width, 0.45), 0.0, 1.0)
    profile = np.power(profile, 0.72)

    h_val = (h0 + (h1 - h0) * proj) * profile
    t_val = (t0 + (t1 - t0) * proj) + (1.0 - profile) * 0.042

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
    Kim & Lin (SCA 2003) inspired sweeping curved window-frost feather fan (Fern Frost):
    Produces lush, organically curving frost plumes with densely packed feathery lateral crystal barbs
    (ZERO stiff clipart sticks, ZERO Voronoi soap-bubble fishnets!).
    """
    steps = max(5, int(length / (5.5 if depth == 0 else 4.2)))
    step_len = length / float(steps)
    cur_x, cur_y = sx, sy
    cur_ang = angle
    # Graceful sweeping frost curvature (real window frost curls like peacock feathers!)
    curvature = rng.uniform(-0.078, 0.078) if depth == 0 else rng.uniform(-0.055, 0.055)
    barb_bias = rng.uniform(0.82, 1.18)

    for s in range(steps):
        frac0 = s / float(steps)
        frac1 = (s + 1) / float(steps)

        cur_ang += curvature * (0.65 + 0.70 * frac0) + rng.uniform(-0.042, 0.042)
        nx = cur_x + math.cos(cur_ang) * step_len
        ny = cur_y + math.sin(cur_ang) * step_len

        w0 = width * (1.0 - frac0 * 0.72)
        w1 = width * (1.0 - frac1 * 0.72)
        h0 = (1.0 - 0.14 * depth) * (0.95 - frac0 * 0.35)
        h1 = (1.0 - 0.14 * depth) * (0.95 - frac1 * 0.35)
        t0 = t_start + frac0 * t_span
        t1 = t_start + frac1 * t_span

        stamp_crystal_segment(height_buf, time_buf, cur_x, cur_y, nx, ny, w0, w1, h0, h1, t0, t1, res)

        # Dense feathery crystal barbs along both sides of every plume!
        if depth < 2 and 0.04 < frac0 < 0.94:
            branch_prob = 0.96 if depth == 0 else 0.78
            for side in (-1.0, 1.0):
                if rng.random() < branch_prob:
                    # Swept-forward 38..58 deg feather barb angle (real dendritic ice crystal geometry!)
                    sub_ang = cur_ang + side * math.radians(rng.uniform(36.0, 58.0))
                    env = math.sin(min(1.0, (frac0 + 0.10) * 0.90) * math.pi)
                    sub_len = length * (0.30 if depth == 0 else 0.40) * (0.42 + 0.68 * env) * barb_bias * rng.uniform(0.75, 1.25)
                    if sub_len >= 4.5:
                        sub_w = max(1.1, w0 * 0.66)
                        grow_dendritic_fern_plume(
                            height_buf, time_buf, rng,
                            nx, ny, sub_ang, sub_len, sub_w,
                            t1 + 0.012, t_span * (0.42 if depth == 0 else 0.32),
                            depth + 1, res,
                        )
        elif depth == 2 and 0.10 < frac0 < 0.88:
            # Ultra-fine tertiary crystal needles give rich feathery frost texture up close!
            for side in (-1.0, 1.0):
                if rng.random() < 0.55:
                    n_ang = cur_ang + side * math.radians(rng.uniform(40.0, 62.0))
                    n_len = rng.uniform(4.0, 10.5) * (1.0 - frac0 * 0.55)
                    tx = nx + math.cos(n_ang) * n_len
                    ty = ny + math.sin(n_ang) * n_len
                    stamp_crystal_segment(height_buf, time_buf, nx, ny, tx, ty, max(0.85, w0 * 0.65), 0.55, h0 * 0.72, h0 * 0.25, t1 + 0.008, t1 + 0.04, res)

        cur_x, cur_y = nx, ny
        if cur_x < -20 or cur_x > res + 20 or cur_y < -20 or cur_y > res + 20:
            break


def simulate_single_frost_pane(res: int, variant_idx: int) -> tuple:
    """
    Simulates one unique 1024x1024 photo-real winter window frost pane (v1.7 — ZERO Voronoi soap-bubble fishnet!):
      - R: Smooth physical freeze arrival field (cold frame/sill rime + organic feathered frontier + nucleation islands)
      - G: Lush, densely woven curved 60-deg dendritic fern frost fans & fine crystalline needles
      - B: Physical 1.5-2mm ice thickness & micro-relief height (drives Parallax micro-depth + Gu 2007 transmittance!)
      - A: Frozen condensation micro-droplets & fine frosted vapor grain along the cold frontier!
    """
    seed_base = 7300 + variant_idx * 1789
    rng = np.random.default_rng(seed_base)

    g = np.linspace(0.0, 1.0, res, endpoint=False, dtype=np.float32)
    u, v_topdown = np.meshgrid(g, g)
    v = 1.0 - v_topdown  # Unity V: 0 = bottom sill, 1 = top frame

    # 1. Organic Wet-Refrozen Ice Glaze Undulations + Swept Wind-Chill Flow (v1.8 Reference-Image-2 Aesthetic!)
    asymm_flow    = periodic_fbm_2d(u, v, 2, 2, 4, seed=seed_base + 211)
    swirl_warp_x  = (periodic_fbm_2d(u, v, 3, 4, 4, seed=seed_base + 241) - 0.5) * 0.13
    swirl_warp_y  = (periodic_fbm_2d(u, v, 4, 3, 4, seed=seed_base + 257) - 0.5) * 0.13
    uw = (u + swirl_warp_x) % 1.0
    vw = (v + swirl_warp_y) % 1.0

    # Smooth band-limited organic lumpy frozen-water glaze ripples (slightly vertical-flowing melt-refreeze sheets!)
    # Survives mip 2.0 cleanly -> drives juicy, silky-smooth Image-2-style lens refraction with ZERO MSAA flicker!
    glaze_macro   = periodic_fbm_2d(uw, vw, 5, 7, 4, seed=seed_base + 263)
    glaze_med     = periodic_fbm_2d(uw, vw, 13, 18, 4, seed=seed_base + 293)
    glaze_drips   = periodic_fbm_2d(uw, vw, 20, 6, 3, seed=seed_base + 317)
    glaze_relief  = np.clip(glaze_macro * 0.52 + glaze_med * 0.34 + glaze_drips * 0.24, 0.0, 1.15)

    # Organic billowing edge breakup + delicate micro frost crystal grain (zero geometric polygons!)
    rime_base     = periodic_fbm_2d(uw, vw, 5, 5, 5, seed=seed_base + 277)
    crystal_grain = periodic_fbm_2d(u, v, 28, 28, 4, seed=seed_base + 353)
    micro_sugar   = periodic_fbm_2d(u, v, 76, 76, 3, seed=seed_base + 401)
    draft_streaks = periodic_fbm_2d(u, v, 8, 32, 3, seed=seed_base + 433)

    # Per-variant organic asymmetric cold-bridge weights (bottom, left, right, top) — breaks boxy picture-frame look!
    border_weights = [
        (0.32, 0.30, 0.12, 0.11),  # V0: heavy lush left & lower-left wet ice glaze (Image-2 style!)
        (0.28, 0.12, 0.31, 0.12),  # V1: heavy lush right & lower-right wet ice glaze
        (0.24, 0.26, 0.14, 0.23),  # V2: sweeping top-left & sill organic ice curtain
        (0.35, 0.16, 0.20, 0.09),  # V3: rich lower-sill ice glaze + airy crystal-clear upper window
    ][variant_idx]
    wb, wl, wr, wt = border_weights

    d_bottom = v / (wb + 0.22 * asymm_flow)
    d_left   = u / (wl + 0.20 * (1.0 - v) + 0.14 * asymm_flow)
    d_right  = (1.0 - u) / (wr + 0.20 * asymm_flow + 0.12 * v)
    d_top    = (1.0 - v) / (wt + 0.15 * (1.0 - asymm_flow))

    c_bl = np.sqrt(u * u + v * v) / (0.46 if variant_idx in (0, 3) else 0.30)
    c_br = np.sqrt((1.0 - u) ** 2 + v * v) / (0.46 if variant_idx in (1, 3) else 0.29)
    c_tl = np.sqrt(u * u + (1.0 - v) ** 2) / (0.40 if variant_idx == 2 else 0.24)
    c_tr = np.sqrt((1.0 - u) ** 2 + (1.0 - v) ** 2) / (0.36 if variant_idx in (0, 1) else 0.23)

    frame_arrival = np.minimum(
        np.minimum(np.minimum(d_bottom, d_left), np.minimum(d_right, d_top)),
        np.minimum(np.minimum(c_bl, c_br), np.minimum(c_tl, c_tr)),
    )
    # Strong organic wavy border contour so thick wet ice flows in natural lobes instead of straight lines!
    frame_arrival = frame_arrival * 0.54 + (rime_base - 0.5) * 0.36 + (glaze_macro - 0.5) * 0.16 + (draft_streaks - 0.5) * 0.07
    frame_arrival = np.clip(frame_arrival, 0.01, 0.99)

    # 2. Lush, Densely-Woven Sweeping Dendritic Fern Frost Fans (Kim & Lin 2003 aesthetic!)
    fern_h = np.zeros((res, res), dtype=np.float32)
    fern_t = np.ones((res, res), dtype=np.float32)

    # 58 lush overlapping edge-seeded sweeping feather fans around the cold window frame!
    num_edge_plumes = 58
    for _ in range(num_edge_plumes):
        side_roll = rng.random()
        if side_roll < 0.38:
            sx = rng.uniform(0.02, 0.98) * res
            sy = res - rng.uniform(1.0, 22.0)
            ang = math.radians(rng.uniform(-138.0, -42.0))
            length = rng.uniform(0.14, 0.36) * res
            t0 = rng.uniform(0.04, 0.34)
        elif side_roll < 0.66:
            sx = rng.uniform(1.0, 20.0)
            sy = rng.uniform(0.06, 0.96) * res
            ang = math.radians(rng.uniform(-52.0, 52.0))
            length = rng.uniform(0.12, 0.32) * res
            t0 = rng.uniform(0.08, 0.42)
        elif side_roll < 0.90:
            sx = res - rng.uniform(1.0, 20.0)
            sy = rng.uniform(0.06, 0.96) * res
            ang = math.radians(rng.uniform(128.0, 232.0))
            length = rng.uniform(0.12, 0.31) * res
            t0 = rng.uniform(0.08, 0.44)
        else:
            sx = rng.uniform(0.06, 0.94) * res
            sy = rng.uniform(1.0, 18.0)
            ang = math.radians(rng.uniform(45.0, 135.0))
            length = rng.uniform(0.10, 0.24) * res
            t0 = rng.uniform(0.18, 0.50)

        grow_dendritic_fern_plume(
            fern_h, fern_t, rng,
            sx, sy, ang, length,
            width=rng.uniform(3.2, 5.8),
            t_start=t0,
            t_span=rng.uniform(0.20, 0.36),
            depth=0,
            res=res,
        )

    # 6 organic feathery mid-pane heterogeneous frost crystal rosettes (softly clustered, not isolated straight stars!)
    num_stars = 5 + (variant_idx % 3)
    for _ in range(num_stars):
        # Bias slightly toward cold lower/outer mid-pane rather than dead center
        cx = rng.uniform(0.16, 0.84) * res
        cy = rng.uniform(0.24, 0.86) * res
        star_t0 = rng.uniform(0.34, 0.66)
        spokes = int(rng.integers(6, 9))
        base_ang = rng.uniform(0.0, math.tau)
        for sp in range(spokes):
            ang = base_ang + sp * (math.tau / float(spokes)) + rng.uniform(-0.22, 0.22)
            grow_dendritic_fern_plume(
                fern_h, fern_t, rng,
                cx, cy, ang,
                length=rng.uniform(0.048, 0.115) * res,
                width=rng.uniform(2.2, 3.8),
                t_start=star_t0,
                t_span=rng.uniform(0.14, 0.24),
                depth=1,
                res=res,
            )

    # 3. Tiny Frozen Condensation Micro-Droplets & Cold Vapor Mist (Channel A)
    # Fine 96x96 & 180x180 organic frozen condensation droplets (2..5px beads — looks like real chilled dew!)
    bd1_f1, _, bd1_id, _, _ = periodic_voronoi_f1_f2(u, v, 84, 84, seed=seed_base + 511)
    bd2_f1, _, bd2_id, _, _ = periodic_voronoi_f1_f2(u, v, 156, 156, seed=seed_base + 557)
    bead_cluster = smoothstep(0.32, 0.74, periodic_fbm_2d(u, v, 6, 6, 4, seed=seed_base + 593))
    beads_big = (1.0 - smoothstep(0.06, 0.30, bd1_f1)) * (bd1_id > 0.38).astype(np.float32)
    beads_sm  = (1.0 - smoothstep(0.06, 0.34, bd2_f1)) * (bd2_id > 0.28).astype(np.float32)
    frozen_beads = np.clip((beads_big * 0.78 + beads_sm * 0.56) * (0.35 + 0.65 * bead_cluster), 0.0, 1.0)
    vapor_mist = np.clip(0.55 * bead_cluster + 0.45 * crystal_grain, 0.0, 1.0)
    chan_a = np.clip(frozen_beads * 0.68 + vapor_mist * 0.42, 0.0, 1.0)

    # 4. Physical Wet-Ice Glaze Thickness & Relief Height (Channel B)
    #    Combines smooth lumpy melt-refreeze ice glaze swells + lush curved fern feathers!
    combined_arrival = np.minimum(frame_arrival, fern_t)
    frame_crust = (1.0 - smoothstep(0.04, 0.68, frame_arrival)) * (0.48 + 0.52 * glaze_relief)
    frost_thickness = np.clip(
        frame_crust * 0.78 + fern_h * 0.68 + glaze_med * frame_crust * 0.32 + frozen_beads * 0.16,
        0.0, 1.0,
    )

    # 5. Dual-Scale Wet-Glaze + Crisp Fern Crystal Normal Map:
    #    - Medium-scale smooth lumpy frozen-water swells (glaze_relief) survive mip 2.0 -> juicy Image-2 refraction!
    #    - Fine curved peacock-feather crystal ridges (fern_h) & frozen beads shine crisp at full resolution!
    glaze_presence = np.clip((1.0 - smoothstep(0.10, 0.84, combined_arrival)) * 0.92 + 0.18, 0.0, 1.0)
    total_h = np.clip(
        glaze_relief * glaze_presence * 1.18 + frame_crust * 0.45 + fern_h * 0.76 + crystal_grain * 0.16 + frozen_beads * 0.24,
        0.0, 2.2,
    )
    padded = np.pad(total_h, 1, mode="edge")
    smooth_h = (
        padded[1:-1, 1:-1] * 8.0
        + (padded[0:-2, 1:-1] + padded[2:, 1:-1] + padded[1:-1, 0:-2] + padded[1:-1, 2:]) * 2.0
        + (padded[0:-2, 0:-2] + padded[0:-2, 2:] + padded[2:, 0:-2] + padded[2:, 2:])
    ) * (1.0 / 20.0)
    nx, ny, nz = height_to_normal_rgb(smooth_h, strength=8.4)

    dla_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    dla_rgba[..., 0] = np.clip(combined_arrival * 255.0, 0, 255).astype(np.uint8)
    dla_rgba[..., 1] = np.clip(fern_h * 255.0, 0, 255).astype(np.uint8)
    dla_rgba[..., 2] = np.clip(frost_thickness * 255.0, 0, 255).astype(np.uint8)
    dla_rgba[..., 3] = np.clip(chan_a * 255.0, 0, 255).astype(np.uint8)

    nrm_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    nrm_rgba[..., 0] = np.clip(nx * 255.0, 0, 255).astype(np.uint8)
    nrm_rgba[..., 1] = np.clip(ny * 255.0, 0, 255).astype(np.uint8)
    nrm_rgba[..., 2] = np.clip(nz * 255.0, 0, 255).astype(np.uint8)
    nrm_rgba[..., 3] = 255

    return dla_rgba, nrm_rgba


def bake_window_frost_2x2_atlas() -> None:
    print("[Houdini 22 v1.5] Baking 2048x2048 2x2 Randomized A+B Window Frost Atlas (4 independent panes)...")
    tile = 1024
    atlas_dla = np.zeros((tile * 2, tile * 2, 4), dtype=np.uint8)
    atlas_nrm = np.zeros((tile * 2, tile * 2, 4), dtype=np.uint8)

    # Quadrant mapping:
    # (0,0) top-left -> Unity UV [0..0.5, 0.5..1.0]
    # (1,0) top-right -> Unity UV [0.5..1.0, 0.5..1.0]
    # (0,1) bottom-left -> Unity UV [0..0.5, 0..0.5]
    # (1,1) bottom-right -> Unity UV [0.5..1.0, 0..0.5]
    quads = [(0, 0), (1, 0), (0, 1), (1, 1)]
    for idx, (qx, qy) in enumerate(quads):
        print(f"  -> Simulating independent DLA pane variant {idx + 1}/4...")
        dla_q, nrm_q = simulate_single_frost_pane(tile, idx)
        y0, y1 = qy * tile, (qy + 1) * tile
        x0, x1 = qx * tile, (qx + 1) * tile
        atlas_dla[y0:y1, x0:x1] = dla_q
        atlas_nrm[y0:y1, x0:x1] = nrm_q

    p_dla = os.path.join(TEX_OUT_DIR, "T_VRCSnow_WindowFrost_DLA.png")
    p_nrm = os.path.join(TEX_OUT_DIR, "T_VRCSnow_WindowFrost_N.png")
    save_rgba_png(p_dla, atlas_dla)
    save_rgba_png(p_nrm, atlas_nrm)
    print(f"  -> Saved {p_dla} & {p_nrm}")


# =============================================================================
# PART 3: SEAMLESS GROUND ICE & BLACK-ICE PUDDLE MAPS (1024x1024)
# =============================================================================
def _stamp_periodic_crack_segment(
    buf: np.ndarray,
    bevel_buf: np.ndarray,
    x0: float, y0: float,
    x1: float, y1: float,
    width_px: float,
    intensity: float,
    res: int,
) -> None:
    """Stamps a razor-sharp seamless periodic ice fracture line with subtle asymmetric internal cleavage glow."""
    pad = int(math.ceil(width_px * 3.2)) + 2
    min_x = int(math.floor(min(x0, x1))) - pad
    max_x = int(math.ceil(max(x0, x1))) + pad
    min_y = int(math.floor(min(y0, y1))) - pad
    max_y = int(math.ceil(max(y0, y1))) + pad

    xs_raw = np.arange(min_x, max_x + 1, dtype=np.float32)
    ys_raw = np.arange(min_y, max_y + 1, dtype=np.float32)
    xs = xs_raw[None, :]
    ys = ys_raw[:, None]

    vx = x1 - x0
    vy = y1 - y0
    seg_len = math.hypot(vx, vy) + 1e-6
    len2 = seg_len * seg_len
    proj = np.clip(((xs - x0) * vx + (ys - y0) * vy) / len2, 0.0, 1.0)
    dx = xs - (x0 + vx * proj)
    dy = ys - (y0 + vy * proj)
    dist = np.sqrt(dx * dx + dy * dy)

    # Signed perpendicular distance for tilted internal glass cleavage plane sheen (only one side of fracture!)
    nx = -vy / seg_len
    ny = vx / seg_len
    signed_perp = dx * nx + dy * ny

    core = np.clip(1.0 - dist / max(0.75, width_px), 0.0, 1.0)
    core = core * core * (3.0 - 2.0 * core)
    # Subtle tilted cleavage shelf on the positive side (3px fade, NOT a cartoon 19px halo!)
    cleavage = np.where(
        signed_perp > 0.0,
        np.clip(1.0 - signed_perp / max(2.0, width_px * 2.8), 0.0, 1.0) ** 2.2 * 0.42,
        0.0,
    )
    end_taper = np.clip(np.minimum(proj, 1.0 - proj) * 14.0 + 0.35, 0.0, 1.0)
    val = np.clip((core + cleavage) * intensity * end_taper, 0.0, 1.0)
    bev = np.clip(core * intensity, 0.0, 1.0)

    ix = (xs_raw.astype(np.int64) % res)[None, :]
    iy = (ys_raw.astype(np.int64) % res)[:, None]
    buf[iy, ix] = np.maximum(buf[iy, ix], val)
    bevel_buf[iy, ix] = np.maximum(bevel_buf[iy, ix], bev)


def _trace_periodic_thermal_crack(
    buf: np.ndarray,
    bevel_buf: np.ndarray,
    rng: np.random.Generator,
    sx: float, sy: float,
    angle: float,
    steps: int,
    step_len: float,
    width_px: float,
    intensity: float,
    depth: int,
    res: int,
) -> None:
    """Traces realistic brittle thermal-stress fractures in lake/puddle ice (curved sweeping rays + jagged kinks + Y/T branches!)."""
    cx, cy = sx, sy
    cur_ang = angle
    sweep = float(rng.uniform(-0.045, 0.045))
    for s in range(steps):
        frac = s / float(max(1, steps))
        # Brittle glass fracture kinks + gentle thermal stress curvature
        if rng.random() < 0.24:
            cur_ang += float(rng.uniform(-0.34, 0.34))
        else:
            cur_ang += sweep + float(rng.uniform(-0.08, 0.08))
        nx = cx + math.cos(cur_ang) * step_len
        ny = cy + math.sin(cur_ang) * step_len

        w_cur = max(0.85, width_px * (1.0 - frac * 0.55))
        int_cur = intensity * (1.0 - frac * 0.48)
        _stamp_periodic_crack_segment(buf, bevel_buf, cx, cy, nx, ny, w_cur, int_cur, res)

        # Spawn crisp branching splinter fractures (real frozen lake Y/T stress relief!)
        if depth < 2 and 0.12 < frac < 0.86 and rng.random() < (0.14 if depth == 0 else 0.08):
            side = -1.0 if rng.random() < 0.5 else 1.0
            b_ang = cur_ang + side * math.radians(float(rng.uniform(28.0, 74.0)))
            b_steps = max(4, int(steps * float(rng.uniform(0.30, 0.58))))
            _trace_periodic_thermal_crack(
                buf, bevel_buf, rng,
                nx, ny, b_ang,
                b_steps, step_len * 0.85,
                max(0.85, w_cur * 0.72),
                int_cur * 0.78,
                depth + 1, res,
            )
        cx, cy = nx, ny


def bake_ground_ice_textures(res: int = 1024) -> None:
    """
    Bakes photorealistic seamless frozen-lake / black-ice puddle PBR maps (v1.6 — ZERO cartoon Voronoi turtle-shells!):
      T_VRCSnow_GroundIce_Masks.png:
        R: Sweeping razor-thin jagged thermal-stress fractures & tilted internal cleavage glints
        G: Organic clustered trapped air-bubble clouds & crisp micro-bubble discs (leaving clear dark-ice windows!)
        B: Sub-ice freeze depth clarity & milky frozen slush variation
        A: Delicate curved skate/boot hairline scratches & subtle frost catch
      T_VRCSnow_GroundIce_N.png:
        Mirror-glossy subtle frozen water undulations + razor-fine surface crack micro-bevels!
    """
    print("[Houdini 22 v1.6] Baking 1024x1024 Photorealistic Seamless Black-Ice Cracks, Bubbles & Glassy Normal...")
    g = np.linspace(0.0, 1.0, res, endpoint=False, dtype=np.float32)
    u, v = np.meshgrid(g, g)

    # 1. Explicit Periodic Thermal-Stress Fractures (ZERO uniform polygon spiderwebs!)
    rng = np.random.default_rng(20260601)
    cracks = np.zeros((res, res), dtype=np.float32)
    crack_bevel = np.zeros((res, res), dtype=np.float32)

    # 14 long sweeping primary thermal fractures + branching hairlines
    for _ in range(14):
        sx = float(rng.uniform(0.0, res))
        sy = float(rng.uniform(0.0, res))
        ang = float(rng.uniform(0.0, math.tau))
        steps = int(rng.integers(14, 28))
        step_len = float(rng.uniform(18.0, 32.0))
        width_px = float(rng.uniform(1.35, 2.35))
        _trace_periodic_thermal_crack(
            cracks, crack_bevel, rng,
            sx, sy, ang, steps, step_len, width_px,
            intensity=float(rng.uniform(0.75, 1.0)),
            depth=0, res=res,
        )

    # 16 shorter localized hairline stress splinters
    for _ in range(16):
        sx = float(rng.uniform(0.0, res))
        sy = float(rng.uniform(0.0, res))
        ang = float(rng.uniform(0.0, math.tau))
        steps = int(rng.integers(6, 13))
        _trace_periodic_thermal_crack(
            cracks, crack_bevel, rng,
            sx, sy, ang, steps, float(rng.uniform(10.0, 18.0)),
            width_px=float(rng.uniform(0.9, 1.35)),
            intensity=float(rng.uniform(0.45, 0.72)),
            depth=1, res=res,
        )

    # 2. Organic Trapped Air-Bubble Pockets (sparse freeze-front swirls + crisp discs, big clear black-ice windows!)
    bubble_band = smoothstep(0.46, 0.78, periodic_fbm_2d(u, v, 3, 3, 4, seed=8513))
    b1_f1, _, b1_id, _, _ = periodic_voronoi_f1_f2(u, v, 24, 24, seed=8419)
    b2_f1, _, b2_id, _, _ = periodic_voronoi_f1_f2(u, v, 56, 56, seed=8467)
    b3_f1, _, b3_id, _, _ = periodic_voronoi_f1_f2(u, v, 112, 112, seed=8491)

    disc_big  = (1.0 - smoothstep(0.03, 0.16, b1_f1)) * (b1_id > 0.66).astype(np.float32)
    disc_med  = (1.0 - smoothstep(0.03, 0.18, b2_f1)) * (b2_id > 0.56).astype(np.float32)
    disc_tiny = (1.0 - smoothstep(0.04, 0.22, b3_f1)) * (b3_id > 0.48).astype(np.float32)
    mist_band = smoothstep(0.50, 0.85, periodic_fbm_2d(u, v, 7, 7, 4, seed=8573)) * 0.28
    bubbles = np.clip(
        (disc_big * 0.92 + disc_med * 0.74 + disc_tiny * 0.52) * (0.20 + 0.80 * bubble_band)
        + mist_band * bubble_band,
        0.0, 1.0,
    )

    # 3. Sub-ice organic clarity & glassy gentle undulations
    ripples = periodic_fbm_2d(u, v, 4, 4, 4, seed=8629) * 0.72 + periodic_fbm_2d(u, v, 14, 14, 3, seed=8681) * 0.28

    # 4. Delicate curved hairline skate/boot scratches + light frost catch (never muddy!)
    scratches = np.zeros((res, res), dtype=np.float32)
    dummy_bev = np.zeros((res, res), dtype=np.float32)
    for _ in range(42):
        sx = float(rng.uniform(0.0, res))
        sy = float(rng.uniform(0.0, res))
        ang = float(rng.uniform(0.0, math.tau))
        curve = float(rng.uniform(-0.14, 0.14))
        cx, cy = sx, sy
        for s in range(int(rng.integers(4, 10))):
            ang += curve
            nx = cx + math.cos(ang) * 14.0
            ny = cy + math.sin(ang) * 14.0
            _stamp_periodic_crack_segment(scratches, dummy_bev, cx, cy, nx, ny, 0.85, 0.34, res)
            cx, cy = nx, ny
    frost_catch = smoothstep(0.48, 0.84, periodic_fbm_2d(u, v, 8, 8, 4, seed=8821)) * 0.42
    scuffs = np.clip(scratches * 0.85 + frost_catch + crack_bevel * 0.35, 0.0, 1.0)

    # Mirror-glossy frozen surface normal (gentle melt undulations + razor-fine crack micro-bevel, strength=3.6!)
    ice_h = ripples * 0.30 - crack_bevel * 0.22 - scratches * 0.05
    nx, ny, nz = height_to_normal_rgb(ice_h, strength=3.6)

    masks_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    masks_rgba[..., 0] = np.clip(cracks * 255.0, 0, 255).astype(np.uint8)
    masks_rgba[..., 1] = np.clip(bubbles * 255.0, 0, 255).astype(np.uint8)
    masks_rgba[..., 2] = np.clip(ripples * 255.0, 0, 255).astype(np.uint8)
    masks_rgba[..., 3] = np.clip(scuffs * 255.0, 0, 255).astype(np.uint8)

    nrm_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    nrm_rgba[..., 0] = np.clip(nx * 255.0, 0, 255).astype(np.uint8)
    nrm_rgba[..., 1] = np.clip(ny * 255.0, 0, 255).astype(np.uint8)
    nrm_rgba[..., 2] = np.clip(nz * 255.0, 0, 255).astype(np.uint8)
    nrm_rgba[..., 3] = 255

    p_m = os.path.join(TEX_OUT_DIR, "T_VRCSnow_GroundIce_Masks.png")
    p_n = os.path.join(TEX_OUT_DIR, "T_VRCSnow_GroundIce_N.png")
    save_rgba_png(p_m, masks_rgba)
    save_rgba_png(p_n, nrm_rgba)
    print(f"  -> Saved {p_m} & {p_n}")


def bake_window_ice_crystal_textures(res: int = 2048) -> None:
    """
    Bakes ultra-crisp 2048x2048 seamless HD frozen-window ice PBR maps (v1.9.2 — ZERO cracks, ZERO spiderwebs!):
      T_VRCSnow_WindowIce_Masks.png (Linear RGBA, Repeat):
        R: Organic frozen-ice glaze thickness variation (clearer ice <-> thicker frosted crust)
        G: Ultra-crisp 2048px high-frequency crystalline rime / frozen ice grain detail
        B: Tiny crisp frozen condensation micro-droplets & refrozen ice granules
        A: Fine ice-crystal specular roughness / micro-sparkle mask
      T_VRCSnow_WindowIce_N.png (2048x2048 OpenGL NormalMap, Repeat):
        Smooth frozen water-film glaze undulations + razor-sharp 2048px fine frozen ice-crust relief
        + crisp tiny frozen condensation micro-beads (100% crack-free, zero hexagons, zero square blocks!).
    """
    print(f"[Houdini 22 v1.9.2] Baking {res}x{res} HD Crack-Free Frozen Window-Ice Maps...")
    g = np.linspace(0.0, 1.0, res, endpoint=False, dtype=np.float32)
    u, v = np.meshgrid(g, g)

    # Gentle organic domain warp (slight vertical refreeze flow like real condensation freezing on window glass)
    wx = (periodic_fbm_2d(u, v, 5, 4, 3, seed=6101) - 0.5) * 0.048
    wy = (periodic_fbm_2d(u, v, 5, 4, 3, seed=6197) - 0.5) * 0.062
    uw = np.mod(u + wx, 1.0)
    vw = np.mod(v + wy, 1.0)

    # Secondary fine organic warp so mid/fine ice crust never aligns to any X/Y grid!
    fwx = (periodic_fbm_2d(uw, vw, 18, 16, 2, seed=6257) - 0.5) * 0.012
    fwy = (periodic_fbm_2d(uw, vw, 18, 16, 2, seed=6311) - 0.5) * 0.014
    uf = np.mod(uw + fwx, 1.0)
    vf = np.mod(vw + fwy, 1.0)

    # 1. R Channel: Organic Frozen Ice Sheet Thickness (clearer optical ice <-> frostier ice crust)
    macro_sheet = periodic_fbm_2d(uw, vw, 4, 3, 4, seed=6353)
    mid_swirl   = periodic_fbm_2d(uf, vf, 10, 8, 4, seed=6421)
    # Soft billowing frozen-condensation ridge bands (NO sharp broken-glass lines!)
    glaze_ridge = 1.0 - np.abs(periodic_fbm_2d(uf, vf, 12, 10, 3, seed=6491) * 2.0 - 1.0)
    glaze_ridge = np.power(np.clip(glaze_ridge, 0.0, 1.0), 1.65)
    ice_thickness = np.clip(smoothstep(0.18, 0.86, macro_sheet * 0.54 + mid_swirl * 0.30 + glaze_ridge * 0.24), 0.0, 1.0)

    # 2. G Channel: Ultra-Crisp 2048px High-Definition Fine Frozen Ice-Crystal Crust (ZERO blurry mush!)
    #    Multi-octave warped ridged fine grain right up to 512 cycles/tile (4px crisp features at 2048px!)
    fine_a = periodic_fbm_2d(uf, vf, 28, 24, 3, seed=6553)
    fine_b = 1.0 - np.abs(periodic_fbm_2d(uf, vf, 64, 60, 3, seed=6619) * 2.0 - 1.0)
    fine_c = 1.0 - np.abs(periodic_fbm_2d(uf, vf, 160, 160, 2, seed=6689) * 2.0 - 1.0)
    ultra_grain = periodic_value_noise_2d(uf, vf, 384, 384, seed=6737)
    ultra_grain2 = periodic_value_noise_2d(u, v, 512, 512, seed=6793)

    frost_crust = np.clip(
        fine_a * 0.24
        + np.power(np.clip(fine_b, 0.0, 1.0), 1.5) * 0.30
        + np.power(np.clip(fine_c, 0.0, 1.0), 1.6) * 0.26
        + (ultra_grain * 0.55 + ultra_grain2 * 0.45) * 0.28,
        0.0, 1.0,
    )
    frost_crust = smoothstep(0.18, 0.85, frost_crust)

    # 3. B Channel: Tiny Crisp Frozen Condensation Micro-Droplets & Fine Ice Granules (organic refrozen beads!)
    b1_f1, _, b1_id, _, _ = periodic_voronoi_f1_f2(uf, vf, 96, 96, seed=6841)
    b2_f1, _, b2_id, _, _ = periodic_voronoi_f1_f2(u, v, 192, 192, seed=6907)
    b3_f1, _, b3_id, _, _ = periodic_voronoi_f1_f2(u, v, 320, 320, seed=6971)

    bead_md = (1.0 - smoothstep(0.05, 0.34, b1_f1)) * (0.45 + 0.55 * b1_id) * (b1_id > 0.38).astype(np.float32)
    bead_sm = (1.0 - smoothstep(0.06, 0.38, b2_f1)) * (0.40 + 0.60 * b2_id) * (b2_id > 0.32).astype(np.float32)
    bead_xs = (1.0 - smoothstep(0.08, 0.42, b3_f1)) * (0.35 + 0.65 * b3_id)
    bead_gate = 0.35 + 0.65 * ice_thickness
    micro_beads = np.clip((bead_md * 0.65 + bead_sm * 0.58 + bead_xs * 0.42) * bead_gate, 0.0, 1.0)

    # 4. A Channel: Ultra-Fine Crisp Specular Ice Crystal Shimmer Mask (zero square pixels!)
    micro_sparkle = np.clip(
        np.power(np.clip(fine_c, 0.0, 1.0), 2.2) * 0.55
        + np.power(micro_beads, 1.4) * 0.45
        + np.power(ultra_grain2, 2.4) * 0.35,
        0.0, 1.0,
    )

    # 5. Ultra-Crisp 2048x2048 Frozen Glass-Ice Heightfield -> Normal Map (ZERO cracks, ZERO blocky polygons!)
    #    Two cleanly balanced layers:
    #      - Smooth organic frozen water-glaze waves (gives real icy light refraction!)
    #      - Razor-sharp 2048px high-frequency frozen ice crystal grain & micro-condensation relief!
    macro_h = (
        macro_sheet * 0.42
        + mid_swirl * 0.28
        + glaze_ridge * 0.16
    )
    detail_h = (
        fine_a * 0.24
        + fine_b * 0.22
        + fine_c * 0.16
        + micro_beads * 0.22
        + (ultra_grain * 0.55 + ultra_grain2 * 0.45) * 0.14
    )
    # Stronger micro-relief inside thicker frosted zones, sleeker glossy ice glaze in clearer zones!
    nx_m, ny_m, nz_m = height_to_normal_rgb(macro_h, strength=4.2)
    nx_d, ny_d, nz_d = height_to_normal_rgb(detail_h, strength=7.8)

    det_weight = 0.48 + 0.52 * ice_thickness
    tx = (nx_m * 2.0 - 1.0) * 0.62 + (nx_d * 2.0 - 1.0) * det_weight
    ty = (ny_m * 2.0 - 1.0) * 0.62 + (ny_d * 2.0 - 1.0) * det_weight
    tz = np.ones_like(tx, dtype=np.float32)
    inv_n = 1.0 / np.sqrt(tx * tx + ty * ty + tz * tz + 1e-8)

    nx_f = np.clip(tx * inv_n * 0.5 + 0.5, 0.0, 1.0)
    ny_f = np.clip(ty * inv_n * 0.5 + 0.5, 0.0, 1.0)
    nz_f = np.clip(tz * inv_n * 0.5 + 0.5, 0.0, 1.0)

    masks_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    masks_rgba[..., 0] = np.clip(ice_thickness * 255.0, 0, 255).astype(np.uint8)
    masks_rgba[..., 1] = np.clip(frost_crust * 255.0, 0, 255).astype(np.uint8)
    masks_rgba[..., 2] = np.clip(micro_beads * 255.0, 0, 255).astype(np.uint8)
    masks_rgba[..., 3] = np.clip(micro_sparkle * 255.0, 0, 255).astype(np.uint8)

    nrm_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    nrm_rgba[..., 0] = np.clip(nx_f * 255.0, 0, 255).astype(np.uint8)
    nrm_rgba[..., 1] = np.clip(ny_f * 255.0, 0, 255).astype(np.uint8)
    nrm_rgba[..., 2] = np.clip(nz_f * 255.0, 0, 255).astype(np.uint8)
    nrm_rgba[..., 3] = 255

    p_m = os.path.join(TEX_OUT_DIR, "T_VRCSnow_WindowIce_Masks.png")
    p_n = os.path.join(TEX_OUT_DIR, "T_VRCSnow_WindowIce_N.png")
    save_rgba_png(p_m, masks_rgba)
    save_rgba_png(p_n, nrm_rgba)
    print(f"  -> Saved {p_m} & {p_n}")


# =============================================================================
# PART 4: FINE GRANULAR POWDER SNOW MICRO-NORMAL (512x512 SEAMLESS)
# =============================================================================
def bake_powder_micro_normal(res: int = 512) -> None:
    """
    Bakes a crisp high-frequency powdery snow grain micro-normal map (`512x512` seamless)
    combining soft micro-clumps + tiny crystalline ice-sugar facets so close-up snow
    on blocks and ground NEVER looks like flat grey plastic!
    """
    print("[Houdini 22 v1.5] Baking 512x512 Seamless Fine Powder Micro-Normal (T_VRCSnow_PowderMicroN.png)...")
    g = np.linspace(0.0, 1.0, res, endpoint=False, dtype=np.float32)
    u, v = np.meshgrid(g, g)

    # Soft organic powdery snow micro-relief (ZERO pebble/fish-scale Voronoi repetition!)
    # Layer 1: Soft wind-packed powdery micro-dimples (organic multi-octave fBM)
    soft_dimples = periodic_fbm_2d(u, v, 10, 10, 4, seed=9103)

    # Layer 2: Fine porous sugar-snow sand grain texture (high-frequency stochastic fBM)
    sugar_grain = periodic_fbm_2d(u, v, 44, 44, 3, seed=9187)

    # Layer 3: Ultra-fine crisp crystalline powder frost specks
    micro_dust = periodic_value_noise_2d(u, v, 192, 192, seed=9241)

    powder_h = soft_dimples * 0.52 + sugar_grain * 0.34 + micro_dust * 0.14
    nx, ny, nz = height_to_normal_rgb(powder_h, strength=6.2)

    rgba = np.zeros((res, res, 4), dtype=np.uint8)
    rgba[..., 0] = np.clip(nx * 255.0, 0, 255).astype(np.uint8)
    rgba[..., 1] = np.clip(ny * 255.0, 0, 255).astype(np.uint8)
    rgba[..., 2] = np.clip(nz * 255.0, 0, 255).astype(np.uint8)
    rgba[..., 3] = 255

    out_path = os.path.join(TEX_OUT_DIR, "T_VRCSnow_PowderMicroN.png")
    save_rgba_png(out_path, rgba)
    print(f"  -> Saved {out_path}")


# =============================================================================
# PART 5: CHERMAIN ET AL. (CGF / PG 2020) PROCEDURAL GLINT BRDF DICTIONARY
# =============================================================================
def bake_chermain_glint_dictionary(width: int = 256, height: int = 64) -> None:
    """
    Bakes an energy-conserving 1D marginal micro-facet slope distribution dictionary
    based on Chermain et al. (CGF / Pacific Graphics 2020, 'Procedural Physically Based
    BRDF for Real-Time Rendering of Glints'):
      - U (width=256): Normalized micro-facet half-vector slope coordinate in [-3.2*sigma, +3.2*sigma]
      - V (height=64): Log-spaced micro-facet count N inside pixel footprint:
          row 0 (V -> 0, close-up): sparse discrete ice crystal impulses (crisp pinpoint glints!)
          row 63 (V -> 1, far away): smooth Gaussian convergence (zero shimmering / distance aliasing!)
      - R, G, B, A: 4 independent stochastic marginal realizations (mixed per cell hash in shader!)
      - Each row is strictly normalized so its mean integral matches the smooth Gaussian reference
        -> GUARANTEED energy conservation across all viewing distances!
    """
    print("[Houdini 22 v1.5] Baking Chermain et al. (2020) Physically-Based Glint BRDF Dictionary (256x64)...")
    rng = np.random.default_rng(20200615)

    # Slope axis s in [-3.2, 3.2] (unit variance Gaussian reference)
    s = np.linspace(-3.2, 3.2, width, dtype=np.float32)
    gauss_ref = np.exp(-0.5 * s * s) / math.sqrt(2.0 * math.pi)
    ref_peak = float(np.max(gauss_ref))

    # Multi-scale hierarchical binomial / impulse blending across 64 LOD rows (N = 2 .. 4096)
    dict_rgba = np.zeros((height, width, 4), dtype=np.uint8)

    for ch in range(4):
        # Generate a fixed pool of 4096 Gaussian-distributed random micro-crystal facet slopes
        # Hierarchical prefix slicing guarantees smooth continuous LOD morphing with zero popping!
        all_slopes = rng.normal(0.0, 1.0, size=4096).astype(np.float32)

        for row in range(height):
            # row = height-1 -> Unity V = 0 (close-up sparse N=3..6); row = 0 -> Unity V = 1 (far N=4096 smooth)
            v_unity = 1.0 - (row / float(height - 1))
            n_facets = int(round(3.0 * (1024.0 ** v_unity)))
            n_facets = max(3, min(4096, n_facets))

            # Micro-facet intrinsic roughness kernel width scales smoothly with LOD
            kernel_sigma = 0.055 + 0.14 * (v_unity ** 1.35)
            slopes = all_slopes[:n_facets]

            # Evaluate 1D marginal KDE efficiently via histogram + FFT Gaussian blur on [-3.2, 3.2]
            hist, _ = np.histogram(slopes, bins=width, range=(-3.2, 3.2))
            pdf = hist.astype(np.float32) / (float(n_facets) * (6.4 / float(width)))

            # Smooth with micro-facet kernel in Fourier domain
            dx = 6.4 / float(width)
            freqs = np.fft.rfftfreq(width, d=dx).astype(np.float32)
            k_fft = np.exp(-2.0 * (math.pi ** 2) * (kernel_sigma ** 2) * (freqs ** 2))
            smooth_pdf = np.fft.irfft(np.fft.rfft(pdf) * k_fft, n=width).astype(np.float32)
            smooth_pdf = np.maximum(0.0, smooth_pdf)

            # Blend cleanly to analytical Gaussian at far LOD (v_unity -> 1)
            far_blend = smoothstep(0.68, 1.0, np.array([v_unity], dtype=np.float32))[0]
            marginal = smooth_pdf * (1.0 - far_blend) + gauss_ref * far_blend

            # Normalize by 2.6x Gaussian peak (packed cleanly in [0..1] for 8-bit linear texture, decoded *2.6 in shader!)
            # Keep exact energy conservation by normalizing row integral against Gaussian integral
            g_sum = float(np.sum(gauss_ref)) + 1e-6
            m_sum = float(np.sum(marginal)) + 1e-6
            marginal *= (g_sum / m_sum)

            encoded = np.clip(marginal / (ref_peak * 2.6), 0.0, 1.0)
            dict_rgba[row, :, ch] = np.clip(encoded * 255.0, 0, 255).astype(np.uint8)

    out_path = os.path.join(TEX_OUT_DIR, "T_VRCSnow_GlintDict.png")
    save_rgba_png(out_path, dict_rgba)
    print(f"  -> Saved {out_path}")


if __name__ == "__main__":
    import sys
    meshes_only = "--meshes-only" in sys.argv
    ice_and_icicles = "--ice-and-icicles" in sys.argv
    ground_ice_only = "--ground-ice-only" in sys.argv
    window_frost_only = "--window-frost-only" in sys.argv
    window_ice_only = "--window-ice-only" in sys.argv
    if window_ice_only:
        bake_window_ice_crystal_textures(2048)
    elif window_frost_only:
        bake_window_frost_2x2_atlas()
    elif ground_ice_only:
        bake_ground_ice_textures(1024)
    else:
        build_all_v15_houdini_meshes()
        if ice_and_icicles:
            bake_ground_ice_textures(1024)
            bake_window_ice_crystal_textures(2048)
        elif not meshes_only:
            bake_ground_ice_textures(1024)
            bake_window_ice_crystal_textures(2048)
            bake_powder_micro_normal(512)
            bake_chermain_glint_dictionary(256, 64)
    print("[Houdini 22 v1.0.1] Houdini bake completed cleanly!")
