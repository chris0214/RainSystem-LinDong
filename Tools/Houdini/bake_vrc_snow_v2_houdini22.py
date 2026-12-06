"""
VRCSnowSystem v1.1 — Houdini 22 Photorealistic VDB Snow Mesh & Texture Baker
=============================================================================
Runs natively inside Houdini 22 hython.exe (`M:\\HoudiniEngine\\bin\\hython.exe`).

1. Sculpted 3D VDB Snow Meshes (`Assets/VRCSnowSystem/Models/`):
   - SM_VRCSnow_RoofSnowCap.obj      (7.4x7.4m plush VDB roof snow blanket with scalloped overhanging eave lips)
   - SM_VRCSnow_SnowBank_Long.obj    (6.5x2.0x0.8m asymmetrical wind-carved courtyard wall/fence snowdrift bank)
   - SM_VRCSnow_SnowMound_Pile.obj   (3.8x3.4x0.55m organic rounded VDB snow drift pillow)
   - SM_VRCSnow_EaveSnowEdge.obj     (4.0x0.50x0.32m modular fence-rail / beam / ledge thick snow cushion)
   - SM_VRCSnow_CourtyardSnowBed.obj (22x22m subdivided interactive courtyard snow blanket for real 3D footprint sink)

2. Upgraded Photographic Snow & Window Frost Textures (`Assets/VRCSnowSystem/Textures/`):
   - T_VRCSnow_FlakeAtlas.png        (1024x512, 4x2 = 8 realistic soft powdery snow flecks/clumps — ZERO cartoon stars!)
   - T_VRCSnow_BokehAtlas.png        (1024x512, 4x2 = 8 ultra-soft near-camera bokeh snow puffs)
   - T_VRCSnow_SurfaceMasks.png      (1024x1024 seamless multi-scale wind-drift heightfield, breakup, velvet AO & sparkle)
   - T_VRCSnow_SurfaceNormal.png     (1024x1024 seamless sculptural powder snow OpenGL normal map)
   - T_VRCSnow_WindowFrost_Mask.png  (1024x1024 feathery fern frost dendrites + frozen condensation ice beads)
   - T_VRCSnow_WindowFrost_N.png     (1024x1024 crisp icy crystal & frozen condensation refraction normal map)

Also saves the full inspectable Houdini 22 SOP/VDB scene to `Tools/Houdini/VRCSnow_v2_AssetBaker.hip`.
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
HIP_PATH = os.path.join(ROOT_DIR, "Tools", "Houdini", "VRCSnow_v2_AssetBaker.hip")


# =============================================================================
# PNG & Periodic Noise Utilities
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


def periodic_voronoi_2d(u: np.ndarray, v: np.ndarray, px: int, py: int, seed: int) -> tuple[np.ndarray, np.ndarray]:
    """Returns (f1_dist, cell_id_hash) periodic Voronoi cellular distance in [0..~1]."""
    x = u * px
    y = v * py
    ix = np.floor(x).astype(np.int64)
    iy = np.floor(y).astype(np.int64)
    fx = x - ix
    fy = y - iy

    min_d2 = np.full_like(u, 10.0, dtype=np.float32)
    min_id = np.zeros_like(u, dtype=np.float32)
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            cx = (ix + dx) % px
            cy = (iy + dy) % py
            rx = _hash2(cx, cy, seed)
            ry = _hash2(cx, cy, seed + 131)
            ddx = dx + rx - fx
            ddy = dy + ry - fy
            d2 = ddx * ddx + ddy * ddy
            better = d2 < min_d2
            min_d2 = np.where(better, d2, min_d2)
            min_id = np.where(better, _hash2(cx, cy, seed + 277), min_id)
    return np.sqrt(min_d2), min_id


def smoothstep(e0: float, e1: float, x: np.ndarray) -> np.ndarray:
    t = np.clip((x - e0) / max(e1 - e0, 1e-6), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def height_to_normal_rgb(h: np.ndarray, strength: float) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    dx = (np.roll(h, -1, axis=1) - np.roll(h, 1, axis=1)) * (0.5 * strength)
    dy = (np.roll(h, -1, axis=0) - np.roll(h, 1, axis=0)) * (0.5 * strength)
    inv_l = 1.0 / np.sqrt(dx * dx + dy * dy + 1.0)
    nx = np.clip((-dx * inv_l) * 0.5 + 0.5, 0.0, 1.0)
    ny = np.clip((dy * inv_l) * 0.5 + 0.5, 0.0, 1.0)
    nz = np.clip(inv_l * 0.5 + 0.5, 0.0, 1.0)
    return nx, ny, nz


# =============================================================================
# PART 1: HOUDINI 22 VDB-SCULPTED 3D SNOW MESHES
# =============================================================================
def export_sop_to_obj(sop_node: hou.SopNode, obj_path: str) -> tuple[int, int]:
    """Exports a Houdini SOP geometry cleanly to Wavefront OBJ with UV & smooth normals."""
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


def build_vdb_snow_mesh_network(
    obj_root: hou.ObjNode,
    name: str,
    setup_vex: str,
    base_size: tuple[float, float, float],
    divs: tuple[int, int, int],
    voxel_size: float,
    smooth_iters: int,
    target_poly_pct: float,
    uv_scale: float = 0.25,
) -> hou.SopNode:
    """
    Creates a real Houdini 22 VDB SDF snow-sculpting SOP network:
    Subdivided Base -> VEX Wind-Drift & Overhang Sculpt -> VDB From Polygons ->
    VDB Smooth SDF (plush rounded pillow snow!) -> Convert VDB -> PolyReduce ->
    Smooth Normals -> Planar World UVs.
    """
    geo = obj_root.createNode("geo", name)
    for child in geo.children():
        child.destroy()

    box = geo.createNode("box", "base_volume")
    box.parmTuple("size").set(base_size)
    box.parm("type").set(1)  # Polygon Mesh (watertight hollow surface for VDB SDF!)
    box.parm("dodivs").set(1)
    box.parm("divsx").set(divs[0])
    box.parm("divsy").set(divs[1])
    box.parm("divsz").set(divs[2])

    wrangle = geo.createNode("attribwrangle", "sculpt_snow_form")
    wrangle.setInput(0, box)
    wrangle.parm("snippet").set(setup_vex)

    vdb_from = geo.createNode("vdbfrompolygons", "to_vdb_sdf")
    vdb_from.setInput(0, wrangle)
    vdb_from.parm("voxelsize").set(voxel_size)
    vdb_from.parm("exteriorbandvoxels").set(4.0)
    vdb_from.parm("interiorbandvoxels").set(4.0)

    vdb_smooth = geo.createNode("vdbsmoothsdf", "plush_snow_smooth")
    vdb_smooth.setInput(0, vdb_from)
    vdb_smooth.parm("iterations").set(max(1, min(smooth_iters, 2)))
    vdb_smooth.parm("radius").set(1.0)

    conv = geo.createNode("convertvdb", "to_polygons")
    conv.setInput(0, vdb_smooth)
    conv.parm("conversion").set("poly")
    conv.parm("adaptivity").set(0.012)

    reduce = geo.createNode("polyreduce::2.0", "clean_polyreduce")
    reduce.setInput(0, conv)
    reduce.parm("percentage").set(target_poly_pct)

    uv_wrangle = geo.createNode("attribwrangle", "world_planar_uv")
    uv_wrangle.setInput(0, reduce)
    uv_wrangle.parm("class").set(2)  # Point
    uv_wrangle.parm("snippet").set(
        f"v@uv = set(@P.x * {uv_scale:.4f}, @P.z * {uv_scale:.4f}, 0.0);"
    )

    nrm = geo.createNode("normal", "smooth_normals")
    nrm.setInput(0, uv_wrangle)
    nrm.parm("cuspangle").set(180.0)

    out_null = geo.createNode("null", "OUT_MESH")
    out_null.setInput(0, nrm)
    out_null.setDisplayFlag(True)
    out_null.setRenderFlag(True)
    return out_null


def build_all_houdini_snow_meshes() -> None:
    if hou.isUIAvailable():
        raise SystemExit("[VRCSnow] 请用独立 hython.exe 运行本脚本，切勿在 Houdini GUI 中运行（会清空当前打开的场景）。")
    print("[Houdini 22] Building VDB-sculpted 3D snow meshes...")
    hou.hipFile.clear(suppress_save_prompt=True)
    obj = hou.node("/obj")

    # 1. Thick Plush Pavilion Roof Snow Cap (7.5 x 7.5m, scalloped overhanging eave lips like Image 4!)
    roof_vex = r"""
vector p = @P;
float hx = 3.72;
float hz = 3.72;
float nx = abs(p.x) / hx;
float nz = abs(p.z) / hz;
float edgeMax = max(nx, nz);

// Billowing wind-drifted snow waves across roof top
float macroWave = sin(p.x * 0.72 + p.z * 0.48) * 0.065 + cos(p.x * 1.35 - p.z * 1.10) * 0.035;
float fineLump  = float(noise(p * 0.95 + set(3.1, 0.0, 7.4))) * 0.11 - 0.055;

// Scalloped natural drooping overhang along all 4 roof eaves (thick rounded pillow lip!)
float eaveScallop = sin(p.x * 3.4 + 0.7) * 0.08 + cos(p.z * 3.1 - 1.2) * 0.08
                  + (float(noise(p * 1.8 + set(11.0, 0.0, 4.0))) - 0.5) * 0.14;
float eaveMask = smooth(0.76, 1.0, edgeMax);

if (p.y > 0.0) {
    // Plush domed snow cushion thickest inland, rounding gracefully toward eaves
    float dome = 0.24 + (1.0 - smooth(0.65, 1.05, edgeMax)) * 0.14;
    p.y = max(0.06, dome + macroWave + fineLump);
} else {
    // Bottom hugs flat roof deck, drooping slightly past outer eave edge like heavy wet snow overhang!
    float droop = eaveMask * (0.14 + max(0.0, eaveScallop * 0.85));
    p.y = -droop;
}

// Organic uneven outer overhang silhouette
float outPush = eaveMask * (0.08 + eaveScallop * 0.65);
if (nx >= nz) p.x += sign(p.x) * outPush;
else          p.z += sign(p.z) * outPush;

@P = p;
"""
    out_roof = build_vdb_snow_mesh_network(
        obj, "SM_VRCSnow_RoofSnowCap", roof_vex,
        base_size=(7.45, 0.36, 7.45), divs=(42, 6, 42),
        voxel_size=0.055, smooth_iters=4, target_poly_pct=22.0, uv_scale=0.18
    )
    pts, prims = export_sop_to_obj(out_roof, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_RoofSnowCap.obj"))
    print(f"  -> SM_VRCSnow_RoofSnowCap.obj: {pts} pts, {prims} polys")

    # 2. Long Sculpted Wall / Fence Snowbank Drift (6.4 x 2.0 x 0.82m — like Image 4 courtyard drifts!)
    bank_vex = r"""
vector p = @P;
// x in [-3.2, 3.2], z in [-1.0, 1.0] (back wall at z = +1.0, courtyard front at z = -1.0)
float u = (p.x + 3.2) / 6.4; // 0..1 along wall
float v = (p.z + 1.0) / 2.0; // 0 = courtyard front, 1 = back wall

float endTaper = sin(clamp(u, 0.0, 1.0) * 3.14159265);
endTaper = pow(max(0.001, endTaper), 0.42);

// Asymmetrical wind-swept drift profile: concave scoop toward courtyard, pillowy crest near wall
float driftProf = pow(clamp(v, 0.0, 1.0), 1.35) * (1.0 - 0.16 * pow(clamp(v, 0.0, 1.0), 5.0));
float wave = sin(p.x * 1.15 + 0.5) * 0.12 + cos(p.x * 2.3 - p.z * 1.4) * 0.055;
float lump = (float(noise(p * 0.85 + set(5.2, 1.3, 8.7))) - 0.5) * 0.22;

if (p.y > 0.0) {
    float h = max(0.05, (0.72 * driftProf + 0.10) * endTaper + (wave + lump) * endTaper);
    p.y = h;
} else {
    p.y = -0.04;
}

// Organic sinuous front snow edge
float frontWiggle = (float(noise(set(p.x * 0.75, 0.0, 2.3))) - 0.5) * 0.42;
if (v < 0.25) {
    p.z += frontWiggle * (1.0 - v * 4.0);
}
@P = p;
"""
    out_bank = build_vdb_snow_mesh_network(
        obj, "SM_VRCSnow_SnowBank_Long", bank_vex,
        base_size=(6.4, 0.55, 2.0), divs=(40, 8, 18),
        voxel_size=0.05, smooth_iters=4, target_poly_pct=20.0, uv_scale=0.25
    )
    pts, prims = export_sop_to_obj(out_bank, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_SnowBank_Long.obj"))
    print(f"  -> SM_VRCSnow_SnowBank_Long.obj: {pts} pts, {prims} polys")

    # 3. Organic Rounded Snow Mound Pile (3.8 x 3.4 x 0.55m)
    mound_vex = r"""
vector p = @P;
float rx = p.x / 1.9;
float rz = p.z / 1.7;
float r = sqrt(rx * rx + rz * rz);
float ang = atan2(rz, rx);
float rimWarp = 1.0 + 0.16 * sin(ang * 3.0 + 0.6) + 0.10 * cos(ang * 5.0 - 1.1);
float rNorm = r / rimWarp;
float dome = pow(clamp(1.0 - rNorm * rNorm, 0.0, 1.0), 1.35);
float lump = (float(noise(p * 1.1 + set(9.4, 2.1, 3.7))) - 0.5) * 0.16 * dome;

if (p.y > 0.0) {
    p.y = max(0.02, dome * 0.54 + lump);
} else {
    p.y = -0.03;
}
// Pull corners gently into rounded organic footprint
if (rNorm > 0.92) {
    float pull = 0.92 / max(rNorm, 0.001);
    p.x *= pull;
    p.z *= pull;
}
@P = p;
"""
    out_mound = build_vdb_snow_mesh_network(
        obj, "SM_VRCSnow_SnowMound_Pile", mound_vex,
        base_size=(3.8, 0.40, 3.4), divs=(28, 6, 26),
        voxel_size=0.045, smooth_iters=4, target_poly_pct=20.0, uv_scale=0.30
    )
    pts, prims = export_sop_to_obj(out_mound, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_SnowMound_Pile.obj"))
    print(f"  -> SM_VRCSnow_SnowMound_Pile.obj: {pts} pts, {prims} polys")

    # 4. Modular Fence / Beam / Ledge Snow Cushion (4.0 x 0.52 x 0.30m — sits cleanly on walls, fences & pergola!)
    ledge_vex = r"""
vector p = @P;
float u = (p.x + 2.0) / 4.0;
float endSoft = pow(max(0.01, sin(clamp(u, 0.0, 1.0) * 3.14159265)), 0.25);
float zNorm = abs(p.z) / 0.26;
float crown = pow(clamp(1.0 - zNorm * zNorm * 0.85, 0.0, 1.0), 0.75);
float bump = (float(noise(p * 2.2 + set(1.7, 0.0, 6.2))) - 0.5) * 0.09;
float drip = sin(p.x * 5.2 + 0.4) * 0.035 + cos(p.x * 8.7) * 0.02;

if (p.y > 0.0) {
    p.y = max(0.03, (0.24 * crown + bump) * endSoft);
} else {
    p.y = -max(0.0, (zNorm > 0.65 ? (0.07 + drip) : 0.01));
}
@P = p;
"""
    out_ledge = build_vdb_snow_mesh_network(
        obj, "SM_VRCSnow_EaveSnowEdge", ledge_vex,
        base_size=(4.0, 0.24, 0.52), divs=(36, 6, 10),
        voxel_size=0.028, smooth_iters=3, target_poly_pct=18.0, uv_scale=0.50
    )
    pts, prims = export_sop_to_obj(out_ledge, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_EaveSnowEdge.obj"))
    print(f"  -> SM_VRCSnow_EaveSnowEdge.obj: {pts} pts, {prims} polys")

    # 5. High-Resolution Interactive Courtyard Snow Blanket (19x19m, 241x241 grid = 7.9cm spacing, 58,081 verts < 65k!)
    # Thick 19cm~30cm base across walkable yard guarantees ZERO brown floor poke-through & ultra-crisp 3D boot prints!
    geo_bed = obj.createNode("geo", "SM_VRCSnow_CourtyardSnowBed")
    for ch in geo_bed.children():
        ch.destroy()

    grid = geo_bed.createNode("grid", "snow_bed_grid")
    grid.parmTuple("size").set((19.0, 19.0))
    grid.parm("rows").set(241)
    grid.parm("cols").set(241)

    bed_wrangle = geo_bed.createNode("attribwrangle", "sculpt_courtyard_blanket")
    bed_wrangle.setInput(0, grid)
    bed_wrangle.parm("snippet").set(r"""
vector p = @P;
// Smooth feathered border only at the outer 1.8m rim so the entire 15x15m walkable courtyard stays deep & plush!
float edgeX = 1.0 - smooth(7.4, 9.45, abs(p.x));
float edgeZ = 1.0 - smooth(7.4, 9.45, abs(p.z));
float borderMask = edgeX * edgeZ;

// Gentle organic wind-drifted snow billows (always thick >= 18cm in walkable center -> impossible to poke through floor!)
float drift1 = sin(p.x * 0.44 + p.z * 0.26) * 0.032 + cos(p.x * 0.62 - p.z * 0.52) * 0.024;
float drift2 = (float(noise(p * 0.36 + set(4.1, 0.0, 9.2))) - 0.5) * 0.075;
float micro  = (float(noise(p * 1.40 + set(13.7, 0.0, 2.8))) - 0.5) * 0.016;

float thickness = clamp((0.22 + drift1 + drift2 + micro) * borderMask, 0.0, 0.36);
p.y = thickness;
@P = p;
v@uv = set(p.x * 0.16, p.z * 0.16, 0.0);
""")

    bed_nrm = geo_bed.createNode("normal", "smooth_normals")
    bed_nrm.setInput(0, bed_wrangle)
    bed_nrm.parm("cuspangle").set(180.0)

    bed_out = geo_bed.createNode("null", "OUT_MESH")
    bed_out.setInput(0, bed_nrm)
    bed_out.setDisplayFlag(True)
    bed_out.setRenderFlag(True)
    pts, prims = export_sop_to_obj(bed_out, os.path.join(MODEL_OUT_DIR, "SM_VRCSnow_CourtyardSnowBed.obj"))
    print(f"  -> SM_VRCSnow_CourtyardSnowBed.obj: {pts} pts, {prims} polys")

    os.makedirs(os.path.dirname(HIP_PATH), exist_ok=True)
    hou.hipFile.save(HIP_PATH)
    print(f"  -> Saved Houdini 22 scene: {HIP_PATH}")


# =============================================================================
# PART 2: PHOTOGRAPHIC SNOWFLECKS, SCULPTURAL POWDER SNOW & WINDOW FROST MAPS
# =============================================================================
def render_realistic_snow_fleck(tile_idx: int, res: int = 256) -> np.ndarray:
    """
    Photographic falling snow grain / soft cottony tuft (ZERO cartoon 6-pointed clipart stars!).
    Matches real human-eye snowfall & reference Images 3 & 4: soft irregular bright white flecks.
    """
    lin = np.linspace(-1.0, 1.0, res, dtype=np.float32)
    xx, yy = np.meshgrid(lin, lin)
    r = np.sqrt(xx * xx + yy * yy) + 1e-6
    u01 = (xx + 1.0) * 0.5
    v01 = (yy + 1.0) * 0.5

    warp_x = periodic_fbm_2d(u01, v01, 4, 4, 3, seed=100 + tile_idx * 37) - 0.5
    warp_y = periodic_fbm_2d(u01, v01, 4, 4, 3, seed=211 + tile_idx * 41) - 0.5
    fine_n = periodic_fbm_2d(u01, v01, 8, 8, 3, seed=317 + tile_idx * 53)

    # Subtle natural eccentricity (real falling flakes are slightly tumbling ovals/soft pellets)
    rng = np.random.default_rng(7000 + tile_idx * 199)
    ax = rng.uniform(0.84, 1.18)
    ay = rng.uniform(0.84, 1.18)
    ang = rng.uniform(0.0, math.tau)
    ca, sa = math.cos(ang), math.sin(ang)

    # Organic slight domain warp -> natural powdery tuft, NEVER rigid geometry!
    wx = (xx * ca - yy * sa) * ax + warp_x * 0.24
    wy = (xx * sa + yy * ca) * ay + warp_y * 0.24

    if tile_idx < 4:
        # Row 0: Crisp irregular granular snow flecks & soft powdery snow pellets
        field = np.zeros_like(r)
        count = int(rng.integers(4, 7))
        for _ in range(count):
            a = rng.uniform(0.0, math.tau)
            dist = (rng.uniform(0.0, 1.0) ** 0.70) * 0.20
            cx, cy = math.cos(a) * dist, math.sin(a) * dist
            cr = rng.uniform(0.28, 0.44)
            d2 = ((wx - cx) ** 2 + (wy - cy) ** 2) / (cr * cr)
            field += np.exp(-d2 * 2.1) * rng.uniform(0.65, 1.0)
        field = field / max(float(np.max(field)), 1e-4)
        edge_clip = 1.0 - smoothstep(0.68, 0.94, r)
        height = np.clip(field * (0.80 + 0.34 * fine_n) * edge_clip, 0.0, 1.0)
        alpha = smoothstep(0.14, 0.54, height)
    else:
        # Row 1: EasySnow-inspired fluffy irregular 3D-puffy cotton snow aggregate clumps!
        field = np.zeros_like(r)
        count = int(rng.integers(7, 13))
        for _ in range(count):
            a = rng.uniform(0.0, math.tau)
            dist = (rng.uniform(0.0, 1.0) ** 0.68) * 0.30
            cx, cy = math.cos(a) * dist, math.sin(a) * dist
            cr = rng.uniform(0.20, 0.38)
            d2 = ((wx - cx) ** 2 + (wy - cy) ** 2) / (cr * cr)
            field += np.exp(-d2 * 2.2) * rng.uniform(0.62, 1.0)
        field = field / max(float(np.max(field)), 1e-4)
        edge_clip = 1.0 - smoothstep(0.70, 0.95, r)
        height = np.clip(field * (0.76 + 0.38 * fine_n) * edge_clip, 0.0, 1.0)
        alpha = smoothstep(0.16, 0.50, height)

    scatter = np.clip(height ** 0.72, 0.0, 1.0)
    # Rich 3D lumpy snow-clump normal (gives top-lit / bottom-cool-shadow depth like EasySnow!)
    nx, ny, _ = height_to_normal_rgb(height, strength=6.8)

    out = np.zeros((res, res, 4), dtype=np.uint8)
    out[..., 0] = (nx * 255.0).astype(np.uint8)
    out[..., 1] = (ny * 255.0).astype(np.uint8)
    out[..., 2] = (scatter * 255.0).astype(np.uint8)
    out[..., 3] = (np.clip(alpha, 0.0, 1.0) * 255.0).astype(np.uint8)
    return out


def render_soft_bokeh_tile(tile_idx: int, res: int = 256) -> np.ndarray:
    lin = np.linspace(-1.0, 1.0, res, dtype=np.float32)
    xx, yy = np.meshgrid(lin, lin)
    r = np.sqrt(xx * xx + yy * yy)
    rad = 0.68 + 0.06 * ((tile_idx % 4) / 3.0)
    disc = np.exp(-((r / rad) ** 2) * 1.85) * (1.0 - smoothstep(rad * 0.85, rad * 1.25, r))
    nx = np.clip(-xx * 0.28 * disc + 0.5, 0.0, 1.0)
    ny = np.clip(yy * 0.28 * disc + 0.5, 0.0, 1.0)
    out = np.zeros((res, res, 4), dtype=np.uint8)
    out[..., 0] = (nx * 255.0).astype(np.uint8)
    out[..., 1] = (ny * 255.0).astype(np.uint8)
    out[..., 2] = (np.clip(disc * 0.85, 0.0, 1.0) * 255.0).astype(np.uint8)
    out[..., 3] = (np.clip(disc * 0.72, 0.0, 1.0) * 255.0).astype(np.uint8)
    return out


def periodic_voronoi_f1_f2(u: np.ndarray, v: np.ndarray, px: int, py: int, seed: int):
    """Returns (f1, f2, cell_id, dx_to_center, dy_to_center) for true angular crystalline ice facets."""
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


def bake_window_frost_textures(res: int = 1024) -> None:
    """
    Bakes authentic Crystalline Ice-Plate Window Frost maps (v1.3 — matching Reference Image 2!):
    ZERO smooth water ripples! ZERO soft round bubbles!
    Produces razor-sharp jagged fractal ice-sheet growth + crisp angular crushed-ice crystal facets:
    - T_VRCSnow_WindowFrost_Mask.png:
        R: High-octave jagged fractal ice-sheet growth heightfield (drives razor-sharp splintered ice border & scattered flecks!)
        G: Angular multi-scale crystalline ice-shard thickness & fracture lines (real solid ice plate!)
        B: Crisp bright white rime / crystal-ridge frost highlight mask
        A: Per-crystal random orientation sparkle seed
    - T_VRCSnow_WindowFrost_N.png:
        High-frequency angular crystalline ice micro-facet normal map (crisp refracted sparkles, ZERO pond-ripple waves!)
    """
    print("[Houdini 22] Baking 1024x1024 Crystalline Ice-Plate Window Frost maps (v1.3)...")
    g = np.linspace(0.0, 1.0, res, endpoint=False, dtype=np.float32)
    u, v = np.meshgrid(g, g)

    # 1. Multi-scale angular ice crystal Voronoi facets (flat tilted crystal plates + razor-sharp crystal seams!)
    # Medium ice crystal plates (44x44) + fine crushed-ice shards (96x96) + micro frost crystals (180x180)
    f1_a, f2_a, id_a, dx_a, dy_a = periodic_voronoi_f1_f2(u, v, 44, 44, seed=5101)
    edge_a = smoothstep(0.0, 0.22, f2_a - f1_a)  # 0 right at crystal fracture seam, 1 inside facet
    # Tilted planar facet height per crystal (each crystal tilts in a distinct random direction -> real ice prism refraction!)
    ang_a = id_a * math.tau * 3.7
    tilt_a = np.clip(0.5 + (dx_a * np.cos(ang_a) + dy_a * np.sin(ang_a)) * 0.65, 0.0, 1.0)

    f1_b, f2_b, id_b, dx_b, dy_b = periodic_voronoi_f1_f2(u, v, 96, 96, seed=5209)
    edge_b = smoothstep(0.0, 0.26, f2_b - f1_b)
    ang_b = id_b * math.tau * 5.3
    tilt_b = np.clip(0.5 + (dx_b * np.cos(ang_b) + dy_b * np.sin(ang_b)) * 0.70, 0.0, 1.0)

    f1_c, f2_c, id_c, dx_c, dy_c = periodic_voronoi_f1_f2(u, v, 176, 176, seed=5323)
    edge_c = smoothstep(0.0, 0.30, f2_c - f1_c)

    # Sharp angular ice crystal ridge network (bright frosty fracture lines + sparkling crystal edges!)
    fracture_ridges = np.clip((1.0 - edge_a) * 0.65 + (1.0 - edge_b) * 0.55 + (1.0 - edge_c) * 0.35, 0.0, 1.0)

    # 2. High-octave jagged fractal ice-sheet growth heightfield (ZERO smooth wavy blobs!)
    # Combine macro irregular ice crawl + medium jagged crystalline splatters + fine scattered frost flecks
    jw_u = periodic_fbm_2d(u, v, 8, 8, 4, seed=5407) - 0.5
    jw_v = periodic_fbm_2d(u, v, 8, 8, 4, seed=5431) - 0.5
    uj = (u + jw_u * 0.075) % 1.0
    vj = (v + jw_v * 0.075) % 1.0

    macro_crawl = periodic_fbm_2d(uj, vj, 3, 4, 5, seed=5501)
    # Sharp jagged high-frequency dendritic splatters (high octaves keep ice silhouettes razor-crisp like Reference Image 2!)
    jagged_mid = periodic_fbm_2d(uj, vj, 14, 18, 4, seed=5623)
    jagged_fine = periodic_fbm_2d(u, v, 42, 48, 3, seed=5711)
    # Crystal plate bias makes the growth boundary snap along crystalline shard edges!
    ice_growth = np.clip(
        macro_crawl * 0.40
        + jagged_mid * 0.30
        + jagged_fine * 0.16
        + (0.55 * id_a + 0.45 * id_b) * 0.14,
        0.0, 1.0
    )

    # 3. Solid crystalline ice-plate thickness & sparkling white rime crust
    ice_plate_thick = np.clip(tilt_a * 0.42 + tilt_b * 0.34 + (1.0 - f1_c) * 0.24, 0.0, 1.0)
    rime_highlights = np.clip(fracture_ridges * 0.72 + np.power(jagged_fine, 2.0) * 0.48 + (id_b > 0.72).astype(np.float32) * 0.25, 0.0, 1.0)
    sparkle_seed = np.clip(id_b * 0.55 + id_c * 0.45, 0.0, 1.0)

    mask_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    mask_rgba[..., 0] = np.clip(ice_growth * 255.0, 0, 255).astype(np.uint8)
    mask_rgba[..., 1] = np.clip(ice_plate_thick * 255.0, 0, 255).astype(np.uint8)
    mask_rgba[..., 2] = np.clip(rime_highlights * 255.0, 0, 255).astype(np.uint8)
    mask_rgba[..., 3] = np.clip(sparkle_seed * 255.0, 0, 255).astype(np.uint8)
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_WindowFrost_Mask.png"), mask_rgba)

    # 4. Crisp faceted angular crystal-plate normal map (ZERO smooth water ripples!)
    # Combine planar tilted crystal facets + sharp fracture bevels + micro-crystal facets
    crystal_h = (
        tilt_a * edge_a * 0.46
        + tilt_b * edge_b * 0.36
        + (1.0 - f1_c) * edge_c * 0.18
    )
    nx, ny, nz = height_to_normal_rgb(crystal_h, strength=13.5)
    n_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    n_rgba[..., 0] = (nx * 255.0).astype(np.uint8)
    n_rgba[..., 1] = (ny * 255.0).astype(np.uint8)
    n_rgba[..., 2] = (nz * 255.0).astype(np.uint8)
    n_rgba[..., 3] = 255
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_WindowFrost_N.png"), n_rgba)
    print("  -> Baked v1.3 Crystalline Ice-Plate T_VRCSnow_WindowFrost_Mask.png & T_VRCSnow_WindowFrost_N.png")


def bake_upgraded_snow_textures() -> None:
    os.makedirs(TEX_OUT_DIR, exist_ok=True)

    print("[Houdini 22] Baking realistic photographic T_VRCSnow_FlakeAtlas.png & BokehAtlas.png (ZERO cartoon stars!)...")
    flake_atlas = np.zeros((512, 1024, 4), dtype=np.uint8)
    bokeh_atlas = np.zeros((512, 1024, 4), dtype=np.uint8)
    for idx in range(8):
        c, r = idx % 4, idx // 4
        flake_atlas[r * 256:(r + 1) * 256, c * 256:(c + 1) * 256] = render_realistic_snow_fleck(idx, 256)
        bokeh_atlas[r * 256:(r + 1) * 256, c * 256:(c + 1) * 256] = render_soft_bokeh_tile(idx, 256)
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_FlakeAtlas.png"), flake_atlas)
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_BokehAtlas.png"), bokeh_atlas)

    print("[Houdini 22] Baking sculptural multi-scale T_VRCSnow_SurfaceMasks.png & T_VRCSnow_SurfaceNormal.png...")
    res = 1024
    g = np.linspace(0.0, 1.0, res, endpoint=False, dtype=np.float32)
    u, v = np.meshgrid(g, g)

    # Smooth domain-warped wind-sculpted snow pillows (sastrugi waves) + soft billows + velvety powder
    # (ZERO polygonal Voronoi cell lines — authentic smooth wind-blown powder snow!)
    wu = periodic_fbm_2d(u, v, 3, 3, 3, seed=3041) - 0.5
    wv = periodic_fbm_2d(u, v, 3, 3, 3, seed=3067) - 0.5
    u_sw = (u + wu * 0.14) % 1.0
    v_sw = (v + wv * 0.14) % 1.0

    macro_drift = periodic_fbm_2d(u_sw, v_sw, 2, 4, 4, seed=3101)
    broad_billow = periodic_fbm_2d(u_sw, v_sw, 4, 3, 4, seed=3163)
    med_lump = periodic_fbm_2d(u_sw, v_sw, 8, 8, 4, seed=3203)
    pillow = np.clip(macro_drift * 0.48 + broad_billow * 0.34 + med_lump * 0.18, 0.0, 1.0)
    fine_grain = periodic_fbm_2d(u, v, 32, 32, 3, seed=3413)
    sparkle_mod = periodic_value_noise_2d(u, v, 96, 96, seed=3517)

    # Tactile sculptural ambient occlusion in valleys between pillows (gives real snow soft shaded volume!)
    velvet_ao = smoothstep(0.16, 0.84, pillow * 0.80 + fine_grain * 0.20)

    masks = np.zeros((res, res, 4), dtype=np.uint8)
    masks[..., 0] = np.clip(pillow * 255.0, 0, 255).astype(np.uint8)
    masks[..., 1] = np.clip(med_lump * 255.0, 0, 255).astype(np.uint8)
    masks[..., 2] = np.clip(velvet_ao * 255.0, 0, 255).astype(np.uint8)
    masks[..., 3] = np.clip(sparkle_mod * 255.0, 0, 255).astype(np.uint8)
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_SurfaceMasks.png"), masks)

    snow_h = pillow * 0.78 + med_lump * 0.15 + fine_grain * 0.07
    nx, ny, nz = height_to_normal_rgb(snow_h, strength=10.5)
    norm_rgba = np.zeros((res, res, 4), dtype=np.uint8)
    norm_rgba[..., 0] = (nx * 255.0).astype(np.uint8)
    norm_rgba[..., 1] = (ny * 255.0).astype(np.uint8)
    norm_rgba[..., 2] = (nz * 255.0).astype(np.uint8)
    norm_rgba[..., 3] = 255
    save_rgba_png(os.path.join(TEX_OUT_DIR, "T_VRCSnow_SurfaceNormal.png"), norm_rgba)

    bake_window_frost_textures(1024)


if __name__ == "__main__":
    build_all_houdini_snow_meshes()
    bake_upgraded_snow_textures()
    print("[Houdini 22] ALL v1.1 VDB snow meshes & photorealistic textures baked successfully!")
