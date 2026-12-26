import math
import os
import bpy
import numpy as np

TEX_DIR = r"c:\Users\PC\Desktop\oyun\My project\Assets\Textures"
os.makedirs(TEX_DIR, exist_ok=True)


def _save_rgba(name, rgba, srgb=True):
    h, w, _ = rgba.shape
    arr = np.clip(rgba, 0.0, 1.0).astype(np.float32)
    img = bpy.data.images.get(name)
    if img is not None:
        bpy.data.images.remove(img)
    img = bpy.data.images.new(name=name, width=w, height=h, alpha=True, float_buffer=False)
    img.colorspace_settings.name = "sRGB" if srgb else "Non-Color"
    img.pixels.foreach_set(np.flipud(arr).ravel())
    path = os.path.join(TEX_DIR, name)
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    return path


def _load_rgba(name):
    path = os.path.join(TEX_DIR, name)
    if not os.path.exists(path):
        return None
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    return np.flipud(buf.reshape((h, w, 4))).copy()


def _tile_noise(h, w, cy, cx, seed=0):
    rng = np.random.default_rng(seed)
    grid = rng.random((cy, cx), dtype=np.float32)
    ys = np.linspace(0, cy, h, endpoint=False)
    xs = np.linspace(0, cx, w, endpoint=False)
    y0 = np.floor(ys).astype(np.int32) % cy
    x0 = np.floor(xs).astype(np.int32) % cx
    y1 = (y0 + 1) % cy
    x1 = (x0 + 1) % cx
    fy = (ys - np.floor(ys)).astype(np.float32)
    fx = (xs - np.floor(xs)).astype(np.float32)
    sy = fy * fy * (3.0 - 2.0 * fy)
    sx = fx * fx * (3.0 - 2.0 * fx)
    g00 = grid[y0[:, None], x0[None, :]]
    g10 = grid[y0[:, None], x1[None, :]]
    g01 = grid[y1[:, None], x0[None, :]]
    g11 = grid[y1[:, None], x1[None, :]]
    top = g00 + (g10 - g00) * sx[None, :]
    bot = g01 + (g11 - g01) * sx[None, :]
    return top + (bot - top) * sy[:, None]


def _fbm(h, w, octs, seed=1):
    acc = np.zeros((h, w), dtype=np.float32)
    tot = 0.0
    for i, (cy, cx, wt) in enumerate(octs):
        acc += _tile_noise(h, w, cy, cx, seed + i * 29) * wt
        tot += wt
    return acc / max(tot, 1e-6)


def _height_to_normal(height, strength=4.0):
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * strength
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * strength
    nz = np.ones_like(height)
    nx, ny = -dx, dy
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    rgb = np.stack([(nx * inv) * 0.5 + 0.5, (ny * inv) * 0.5 + 0.5, (nz * inv) * 0.5 + 0.5], axis=-1)
    a = np.ones((height.shape[0], height.shape[1], 1), dtype=np.float32)
    return np.concatenate([rgb, a], axis=-1)


def _pack_met_smooth(metallic, smoothness):
    # URP Lit _MetallicGlossMap reads Metallic from R and Smoothness from A.
    h, w = smoothness.shape
    rgba = np.zeros((h, w, 4), dtype=np.float32)
    rgba[..., 0] = metallic
    rgba[..., 1] = metallic
    rgba[..., 2] = metallic
    rgba[..., 3] = np.clip(smoothness, 0.0, 1.0)
    return rgba


def build_asphalt_pbr():
    h, w = 1024, 1024
    rng = np.random.default_rng(11)
    u = np.linspace(0.0, 1.0, w, endpoint=False)[None, :]
    v = np.linspace(0.0, 1.0, h, endpoint=False)[:, None]
    rough_tex = _load_rgba("TEX_Asfalt_Rough.png")
    base_rough = rough_tex[..., 0] if rough_tex is not None else np.full((h, w), 0.78, dtype=np.float32)

    # Damp micro-puddle gloss patches + polished tire wear strips so SSR reflects skyline & brake lights!
    puddles = np.clip((_fbm(h, w, ((6, 6, 0.5), (12, 12, 0.3), (24, 24, 0.2)), seed=61) - 0.56) * 3.8, 0.0, 1.0)
    wear = np.zeros((h, w), dtype=np.float32)
    for c in (0.20, 0.50, 0.80):
        wear += np.exp(-((u - (c - 0.055)) / 0.036) ** 2) * 0.70
        wear += np.exp(-((u - (c + 0.055)) / 0.036) ** 2) * 0.70
    wear = np.clip(wear, 0.0, 1.0)

    smooth_hw = np.clip(1.0 - base_rough + wear * 0.28 + puddles * 0.42, 0.16, 0.88)
    _save_rgba("TEX_Asfalt_MetSmooth.png", _pack_met_smooth(0.03, smooth_hw), srgb=False)

    # Mountain frosted asphalt: damp black ice patches catch sparkling SSR!
    ice_noise = _fbm(h, w, ((8, 8, 0.45), (16, 16, 0.35), (40, 40, 0.20)), seed=88)
    edge_dist = np.minimum(u, 1.0 - u)
    snow_mask = np.clip((0.18 - edge_dist) / 0.13 + (ice_noise - 0.55) * 0.4, 0.0, 1.0)
    black_ice = np.clip((ice_noise - 0.50) * 3.0, 0.0, 1.0) * (1.0 - snow_mask)
    smooth_mtn = np.clip(0.32 + wear * 0.22 + black_ice * 0.44 - snow_mask * 0.20, 0.18, 0.90)
    _save_rgba("TEX_Asfalt_Dag_MetSmooth.png", _pack_met_smooth(0.04, smooth_mtn), srgb=False)

    # Upgraded sharper normal map with aggregate chips + subtle longitudinal cracks
    agg = rng.random((h, w), dtype=np.float32) * 0.32 + _fbm(h, w, ((32, 32, 0.4), (64, 64, 0.3), (128, 128, 0.3)), seed=52) * 0.68
    crack_wave = np.abs(np.sin((u * 14.0 + _fbm(h, w, ((4, 4, 0.6), (12, 12, 0.4)), seed=73) * 1.4) * math.pi))
    crack = np.clip(1.0 - crack_wave * 24.0, 0.0, 1.0) * 0.28
    _save_rgba("TEX_Asfalt_Normal.png", _height_to_normal(agg - crack, strength=5.0), srgb=False)


def build_concrete_and_steel_pbr():
    h, w = 512, 512
    u = np.linspace(0.0, 1.0, w, endpoint=False)[None, :]
    v = np.linspace(0.0, 1.0, h, endpoint=False)[:, None]
    alpha = np.ones((h, w, 1), dtype=np.float32)

    # Precast architectural concrete with panel seams & form-tie dimples
    macro = _fbm(h, w, ((4, 4, 0.45), (12, 12, 0.35), (32, 32, 0.20)), seed=120)
    fine = _fbm(h, w, ((48, 48, 0.6), (96, 96, 0.4)), seed=121)
    seam_v = ((np.abs(((v * 4.0) % 1.0) - 0.5) > 0.485) | (np.abs(((u * 2.0) % 1.0) - 0.5) > 0.488)).astype(np.float32)
    height = macro * 0.45 + fine * 0.35 - seam_v * 0.45
    val = np.clip(0.56 + (macro - 0.5) * 0.14 + (fine - 0.5) * 0.06 - seam_v * 0.12, 0.25, 0.78)
    rgb = np.stack([val * 0.99, val * 1.00, val * 1.02], axis=-1)
    _save_rgba("TEX_Beton_Base.png", np.concatenate([rgb, alpha], axis=-1), srgb=True)
    _save_rgba("TEX_Beton_Normal.png", _height_to_normal(height, strength=4.2), srgb=False)
    _save_rgba("TEX_Beton_MetSmooth.png", _pack_met_smooth(0.0, np.clip(0.18 + (macro - 0.5) * 0.16, 0.08, 0.42)), srgb=False)

    # Brushed galvanized steel guardrail / bridge pylon PBR
    brush = _fbm(h, w, ((6, 64, 0.55), (12, 128, 0.35), (24, 256, 0.10)), seed=133)
    weath = _fbm(h, w, ((8, 8, 0.6), (20, 20, 0.4)), seed=134)
    sval = np.clip(0.60 + (brush - 0.5) * 0.12 + (weath - 0.5) * 0.10, 0.35, 0.85)
    srgb = np.stack([sval * 0.97, sval * 1.00, sval * 1.05], axis=-1)
    _save_rgba("TEX_Celik_Base.png", np.concatenate([srgb, alpha], axis=-1), srgb=True)
    _save_rgba("TEX_Celik_Normal.png", _height_to_normal(brush * 0.7 + weath * 0.3, strength=2.6), srgb=False)
    _save_rgba("TEX_Celik_MetSmooth.png", _pack_met_smooth(0.88, np.clip(0.56 + (brush - 0.5) * 0.22 + (weath - 0.5) * 0.16, 0.32, 0.82)), srgb=False)

    # Alpine carbon weave micro-detail for car trim/wings
    cu = ((u * 48.0) % 1.0)
    cv = ((v * 48.0) % 1.0)
    weave = (np.sin(cu * math.tau) * np.cos(cv * math.tau)) * 0.5 + 0.5
    c_val = 0.055 + weave * 0.045
    c_rgb = np.stack([c_val * 0.95, c_val * 1.00, c_val * 1.12], axis=-1)
    _save_rgba("TEX_Karbon_Base.png", np.concatenate([c_rgb, alpha], axis=-1), srgb=True)
    _save_rgba("TEX_Karbon_Normal.png", _height_to_normal(weave, strength=2.2), srgb=False)
    _save_rgba("TEX_Karbon_MetSmooth.png", _pack_met_smooth(0.32, 0.54 + weave * 0.24), srgb=False)

    # Rock roughness + snow micro-glint
    rock = _load_rgba("TEX_Kaya_Base.png")
    if rock is not None:
        rl = rock[..., 0]
        _save_rgba("TEX_Kaya_MetSmooth.png", _pack_met_smooth(0.04, np.clip(0.14 + (1.0 - rl) * 0.22, 0.08, 0.42)), srgb=False)


def build_building_glass_met_smooth():
    # Generate matching _MetSmooth maps directly from existing facade Base/Emis brightness:
    # dark glass windows become glossy reflective glass (Smoothness 0.86, Metallic 0.38) while concrete piers stay matte (0.20)!
    for key in ("KuleA", "OfisB", "KonutC", "PlazaD", "AtolyeE", "KuleF"):
        base = _load_rgba(f"TEX_Bina_{key}_Base.png")
        emis = _load_rgba(f"TEX_Bina_{key}_Emis.png")
        if base is None:
            continue
        lum = base[..., 0] * 0.299 + base[..., 1] * 0.587 + base[..., 2] * 0.114
        is_lit = (emis[..., 0] + emis[..., 1] + emis[..., 2] > 0.15) if emis is not None else np.zeros_like(lum, dtype=bool)
        is_glass = (lum < 0.26) | is_lit
        met = np.where(is_glass, 0.42 if key == "KuleA" else 0.22, 0.04).astype(np.float32)
        smo = np.where(is_glass, 0.88 if key == "KuleA" else 0.78, 0.20).astype(np.float32)
        _save_rgba(f"TEX_Bina_{key}_MetSmooth.png", _pack_met_smooth(met, smo), srgb=False)


def run_all():
    build_asphalt_pbr()
    build_concrete_and_steel_pbr()
    build_building_glass_met_smooth()
    print("Generated all PBR Metallic/Smoothness & Normal maps in:", TEX_DIR)


if __name__ == "__main__":
    run_all()
