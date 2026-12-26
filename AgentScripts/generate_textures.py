import math
import os
import bpy
import numpy as np

OUT_DIR = r"c:\Users\PC\Desktop\oyun\My project\Assets\Textures"
os.makedirs(OUT_DIR, exist_ok=True)


def _save_rgba(name, rgba, srgb=True):
    h, w, _ = rgba.shape
    arr = np.clip(rgba, 0.0, 1.0).astype(np.float32)
    img = bpy.data.images.get(name)
    if img is not None:
        bpy.data.images.remove(img)
    img = bpy.data.images.new(name=name, width=w, height=h, alpha=True, float_buffer=False)
    img.colorspace_settings.name = "sRGB" if srgb else "Non-Color"
    # Blender stores rows bottom-to-top; flip vertically for standard top-down coordinates
    img.pixels.foreach_set(np.flipud(arr).ravel())
    path = os.path.join(OUT_DIR, name)
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    return path


def _tile_noise(h, w, cell_y, cell_x, seed=0):
    rng = np.random.default_rng(seed)
    grid = rng.random((cell_y, cell_x), dtype=np.float32)
    ys = np.linspace(0, cell_y, h, endpoint=False)
    xs = np.linspace(0, cell_x, w, endpoint=False)
    y0 = np.floor(ys).astype(np.int32) % cell_y
    x0 = np.floor(xs).astype(np.int32) % cell_x
    y1 = (y0 + 1) % cell_y
    x1 = (x0 + 1) % cell_x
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


def _fbm_tile(h, w, octaves=((8, 8, 0.5), (16, 16, 0.25), (32, 32, 0.15), (64, 64, 0.10)), seed=1):
    acc = np.zeros((h, w), dtype=np.float32)
    total = 0.0
    for i, (cy, cx, weight) in enumerate(octaves):
        acc += _tile_noise(h, w, cy, cx, seed + i * 31) * weight
        total += weight
    return acc / max(total, 1e-6)


def _height_to_normal(height, strength=3.0):
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * strength
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * strength
    nz = np.ones_like(height)
    nx = -dx
    ny = dy
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    rgb = np.stack([(nx * inv) * 0.5 + 0.5, (ny * inv) * 0.5 + 0.5, (nz * inv) * 0.5 + 0.5], axis=-1)
    a = np.ones((height.shape[0], height.shape[1], 1), dtype=np.float32)
    return np.concatenate([rgb, a], axis=-1)


def generate_asphalt():
    h, w = 1024, 1024
    rng = np.random.default_rng(10)
    grain_fine = rng.random((h, w), dtype=np.float32)
    grain_med = _fbm_tile(h, w, ((32, 32, 0.45), (64, 64, 0.35), (128, 128, 0.20)), seed=2)
    macro = _fbm_tile(h, w, ((4, 4, 0.6), (8, 8, 0.4)), seed=9)
    height = grain_fine * 0.35 + grain_med * 0.45 + macro * 0.20

    u = np.linspace(0.0, 1.0, w, endpoint=False)[None, :]
    v = np.linspace(0.0, 1.0, h, endpoint=False)[:, None]

    # Subtle tire wear bands across 3 lanes
    lane_centers = (0.20, 0.50, 0.80)
    wear = np.zeros((h, w), dtype=np.float32)
    for c in lane_centers:
        wear += np.exp(-((u - (c - 0.055)) / 0.032) ** 2) * 0.55
        wear += np.exp(-((u - (c + 0.055)) / 0.032) ** 2) * 0.55
    wear = np.clip(wear, 0.0, 1.0)

    base_val = 0.145 + (macro - 0.5) * 0.035 + (grain_med - 0.5) * 0.045 + (grain_fine - 0.5) * 0.035 - wear * 0.025
    rgb = np.stack([base_val * 0.98, base_val * 1.00, base_val * 1.05], axis=-1)

    # Shoulder edge gravel tint
    shoulder_mask = ((u < 0.055) | (u > 0.945)).astype(np.float32)
    rgb = rgb * (1.0 - shoulder_mask[..., None] * 0.18) + np.array([0.24, 0.24, 0.23])[None, None, :] * (shoulder_mask[..., None] * 0.18)

    # Crisp highway lane markings (solid edges + dashed lane dividers)
    solid_left = (u > 0.058) & (u < 0.072)
    solid_right = (u > 0.928) & (u < 0.942)
    dash_phase = (v * 2.0) % 1.0
    dash_on = dash_phase < 0.42
    dash_1 = (u > 0.343) & (u < 0.357) & dash_on
    dash_2 = (u > 0.643) & (u < 0.657) & dash_on
    lines = (solid_left | solid_right | dash_1 | dash_2).astype(np.float32)
    line_wear = 0.88 + 0.12 * grain_med
    paint_col = np.array([0.92, 0.93, 0.91], dtype=np.float32)[None, None, :]
    rgb = rgb * (1.0 - lines[..., None] * 0.92) + paint_col * (lines[..., None] * 0.92 * line_wear[..., None])

    # Subtle rumble stripes in apex orange-white hint near far edges
    rumble_on = ((v * 8.0) % 1.0) < 0.45
    rumble = (((u > 0.015) & (u < 0.032)) | ((u > 0.968) & (u < 0.985))) & rumble_on
    rgb = np.where(rumble[..., None], np.array([0.72, 0.72, 0.69], dtype=np.float32)[None, None, :], rgb)

    alpha = np.ones((h, w, 1), dtype=np.float32)
    _save_rgba("TEX_Asfalt_Base.png", np.concatenate([rgb, alpha], axis=-1), srgb=True)
    _save_rgba("TEX_Asfalt_Normal.png", _height_to_normal(height, strength=4.2), srgb=False)
    rough = np.clip(0.84 - wear * 0.18 + (grain_med - 0.5) * 0.12 - lines * 0.22, 0.45, 0.96)
    _save_rgba("TEX_Asfalt_Rough.png", np.concatenate([np.repeat(rough[..., None], 3, axis=-1), alpha], axis=-1), srgb=False)

    # Mountain frosted 2-lane asphalt variant
    frost = _fbm_tile(h, w, ((6, 6, 0.5), (16, 16, 0.3), (48, 48, 0.2)), seed=44)
    edge_dist = np.minimum(u, 1.0 - u)
    snow_dust = np.clip((0.20 - edge_dist) / 0.14 + (frost - 0.52) * 0.55, 0.0, 1.0)
    snow_dust = np.where(edge_dist < 0.16, snow_dust, snow_dust * 0.22)
    m_base = 0.16 + (grain_med - 0.5) * 0.055 + (grain_fine - 0.5) * 0.04
    m_rgb = np.stack([m_base * 0.97, m_base * 1.00, m_base * 1.06], axis=-1)
    # Center dashed yellow-amber warning line for mountain road
    m_center = ((u > 0.489) & (u < 0.511)) & (((v * 3.0) % 1.0) < 0.46)
    m_edge = np.broadcast_to(((u > 0.068) & (u < 0.084)) | ((u > 0.916) & (u < 0.932)), (h, w))
    m_rgb = np.where(m_edge[..., None], np.array([0.88, 0.90, 0.90], dtype=np.float32)[None, None, :], m_rgb)
    m_rgb = np.where(m_center[..., None], np.array([0.90, 0.72, 0.22], dtype=np.float32)[None, None, :], m_rgb)
    snow_col = np.array([0.86, 0.90, 0.94], dtype=np.float32)[None, None, :]
    m_rgb = m_rgb * (1.0 - snow_dust[..., None] * 0.78) + snow_col * (snow_dust[..., None] * 0.78)
    _save_rgba("TEX_Asfalt_Dag_Base.png", np.concatenate([m_rgb, alpha], axis=-1), srgb=True)


def generate_snow_and_rock():
    h, w = 1024, 1024
    alpha = np.ones((h, w, 1), dtype=np.float32)

    # Soft wind-rippled snow
    ripples = _fbm_tile(h, w, ((4, 8, 0.45), (8, 16, 0.30), (24, 32, 0.15), (64, 64, 0.10)), seed=17)
    u = np.linspace(0, 2 * math.pi, w, endpoint=False)[None, :]
    v = np.linspace(0, 2 * math.pi, h, endpoint=False)[:, None]
    drift = 0.5 + 0.28 * np.sin(v * 2.0 + np.sin(u * 1.0) * 1.2) + 0.12 * np.sin(u * 3.0 + v * 1.0)
    snow_h = np.clip(ripples * 0.65 + drift * 0.35, 0.0, 1.0)
    snow_rgb = np.stack([
        0.86 + snow_h * 0.11,
        0.90 + snow_h * 0.08,
        0.95 + snow_h * 0.04,
    ], axis=-1)
    _save_rgba("TEX_Kar_Base.png", np.concatenate([snow_rgb, alpha], axis=-1), srgb=True)
    _save_rgba("TEX_Kar_Normal.png", _height_to_normal(snow_h, strength=2.4), srgb=False)

    # Stratified granite cliff rock
    strata = _fbm_tile(h, w, ((16, 4, 0.40), (32, 8, 0.30), (64, 16, 0.18), (128, 32, 0.12)), seed=77)
    crag = _fbm_tile(h, w, ((8, 8, 0.5), (24, 24, 0.3), (64, 64, 0.2)), seed=91)
    rock_h = np.clip(strata * 0.6 + crag * 0.4, 0.0, 1.0)
    rock_rgb = np.stack([
        0.24 + rock_h * 0.24,
        0.25 + rock_h * 0.23,
        0.27 + rock_h * 0.22,
    ], axis=-1)
    _save_rgba("TEX_Kaya_Base.png", np.concatenate([rock_rgb, alpha], axis=-1), srgb=True)
    _save_rgba("TEX_Kaya_Normal.png", _height_to_normal(rock_h, strength=5.0), srgb=False)

    # Bark
    bark_v = _fbm_tile(h, w, ((6, 32, 0.45), (12, 64, 0.35), (24, 128, 0.20)), seed=33)
    bark_rgb = np.stack([
        0.18 + bark_v * 0.18,
        0.12 + bark_v * 0.13,
        0.08 + bark_v * 0.09,
    ], axis=-1)
    _save_rgba("TEX_Kabuk_Base.png", np.concatenate([bark_rgb, alpha], axis=-1), srgb=True)
    _save_rgba("TEX_Kabuk_Normal.png", _height_to_normal(bark_v, strength=4.8), srgb=False)


def _generate_facade(name, bg_rgb, spandrel_rgb, win_dark, win_lit, rows, cols,
                     pad_x, pad_y, style_mode, seed):
    h, w = 512, 512
    rng = np.random.default_rng(seed)
    grain = _fbm_tile(h, w, ((16, 16, 0.5), (64, 64, 0.5)), seed=seed + 5)
    base = np.ones((h, w, 3), dtype=np.float32) * np.array(bg_rgb, dtype=np.float32)[None, None, :]
    base *= (0.93 + 0.14 * grain[..., None])
    emis = np.zeros((h, w, 3), dtype=np.float32)
    height = grain * 0.18 + 0.5

    cell_h = h / rows
    cell_w = w / cols
    for r in range(rows):
        y0 = int(round(r * cell_h))
        y1 = int(round((r + 1) * cell_h))
        # Floor slab band / spandrel
        sp_h = max(2, int(cell_h * 0.18))
        base[y0:min(h, y0 + sp_h), :] = np.array(spandrel_rgb) * (0.92 + 0.12 * grain[y0:min(h, y0 + sp_h), :, None])
        height[y0:min(h, y0 + sp_h), :] = 0.72
        # Ribbon office band option
        if style_mode == "ribbon":
            wy0 = y0 + int(cell_h * pad_y)
            wy1 = y1 - int(cell_h * pad_y)
            base[wy0:wy1, :] = win_dark
            height[wy0:wy1, :] = 0.22
            # Vertical mullions + lit rooms
            for c in range(cols):
                x0 = int(round(c * cell_w))
                x1 = int(round((c + 1) * cell_w))
                if rng.random() < 0.42:
                    tone = 0.75 + rng.random() * 0.35
                    wcol = np.array(win_lit) * tone
                    base[wy0:wy1, x0 + 2:x1 - 2] = base[wy0:wy1, x0 + 2:x1 - 2] * 0.45 + wcol * 0.55
                    emis[wy0:wy1, x0 + 2:x1 - 2] = wcol * 1.15
                base[wy0:wy1, max(0, x0 - 1):min(w, x0 + 2)] = spandrel_rgb
                height[wy0:wy1, max(0, x0 - 1):min(w, x0 + 2)] = 0.65
            continue

        for c in range(cols):
            x0 = int(round(c * cell_w))
            x1 = int(round((c + 1) * cell_w))
            px = int(cell_w * pad_x)
            py = int(cell_h * pad_y)
            wx0, wx1 = x0 + px, x1 - px
            wy0, wy1 = y0 + py, y1 - py
            if wx1 <= wx0 + 2 or wy1 <= wy0 + 2:
                continue
            # Slight interior blind gradient
            sky_refl = np.linspace(1.12, 0.76, wy1 - wy0, dtype=np.float32)[:, None, None]
            base[wy0:wy1, wx0:wx1] = np.array(win_dark)[None, None, :] * sky_refl
            height[wy0:wy1, wx0:wx1] = 0.18
            # Subtle window frame
            base[wy0:wy0 + 2, wx0:wx1] = np.array(spandrel_rgb) * 0.75
            base[wy1 - 2:wy1, wx0:wx1] = np.array(spandrel_rgb) * 0.75
            lit_prob = 0.46 if style_mode != "hangar" else 0.58
            if rng.random() < lit_prob:
                tone = 0.65 + rng.random() * 0.45
                warm_shift = np.array([1.0, 0.90 + rng.random() * 0.15, 0.72 + rng.random() * 0.25], dtype=np.float32)
                wcol = np.array(win_lit, dtype=np.float32) * tone * warm_shift
                base[wy0 + 2:wy1 - 2, wx0 + 2:wx1 - 2] = base[wy0 + 2:wy1 - 2, wx0 + 2:wx1 - 2] * 0.35 + wcol * 0.65
                emis[wy0 + 2:wy1 - 2, wx0 + 2:wx1 - 2] = wcol * 1.35
                # Venetian blind half-shadow on some windows
                if rng.random() < 0.30:
                    mid = wy0 + (wy1 - wy0) // 2
                    emis[wy0 + 2:mid, wx0 + 2:wx1 - 2] *= 0.25
            # Balcony accent on residential facade
            if style_mode == "balcony" and (c % 2 == r % 2):
                bal_y = max(wy0, wy1 - 6)
                base[bal_y:y1 - 2, x0 + 2:x1 - 2] = np.array(spandrel_rgb) * 1.12
                height[bal_y:y1 - 2, x0 + 2:x1 - 2] = 0.90
                emis[bal_y:y1 - 2, x0 + 2:x1 - 2] *= 0.15

    # Panel vertical seams
    for c in range(cols):
        sx = int(round(c * cell_w))
        base[:, max(0, sx - 1):min(w, sx + 1)] *= 0.86
        height[:, max(0, sx - 1):min(w, sx + 1)] -= 0.08

    alpha = np.ones((h, w, 1), dtype=np.float32)
    _save_rgba(f"TEX_Bina_{name}_Base.png", np.concatenate([base, alpha], axis=-1), srgb=True)
    _save_rgba(f"TEX_Bina_{name}_Emis.png", np.concatenate([emis, alpha], axis=-1), srgb=True)
    _save_rgba(f"TEX_Bina_{name}_Normal.png", _height_to_normal(height, strength=3.4), srgb=False)


def generate_facades():
    # A: Glass curtain skyscraper (teal-slate steel + warm/cool offices)
    _generate_facade("KuleA", (0.19, 0.26, 0.33), (0.34, 0.40, 0.46), (0.11, 0.18, 0.25), (1.0, 0.86, 0.62), 14, 10, 0.10, 0.16, "grid", 101)
    # B: Brutalist limestone office grid
    _generate_facade("OfisB", (0.66, 0.63, 0.57), (0.48, 0.46, 0.42), (0.16, 0.19, 0.23), (1.0, 0.82, 0.52), 10, 8, 0.18, 0.24, "grid", 202)
    # C: Terracotta/cream residential with balconies
    _generate_facade("KonutC", (0.72, 0.42, 0.30), (0.85, 0.80, 0.72), (0.14, 0.16, 0.20), (1.0, 0.78, 0.46), 8, 6, 0.20, 0.20, "balcony", 303)
    # D: Horizontal ribbon modernism plaza
    _generate_facade("PlazaD", (0.78, 0.80, 0.82), (0.42, 0.48, 0.52), (0.12, 0.20, 0.24), (0.94, 0.90, 0.74), 8, 12, 0.08, 0.24, "ribbon", 404)
    # E: Industrial corrugated workshop / showroom
    _generate_facade("AtolyeE", (0.28, 0.32, 0.35), (0.76, 0.34, 0.16), (0.12, 0.15, 0.18), (0.98, 0.88, 0.68), 4, 6, 0.12, 0.20, "hangar", 505)
    # F: Warm sandstone & bronze modernist tower
    _generate_facade("KuleF", (0.58, 0.51, 0.42), (0.29, 0.24, 0.19), (0.13, 0.16, 0.21), (1.0, 0.84, 0.56), 12, 8, 0.16, 0.15, "grid", 606)


def generate_foliage_cards():
    # 1. Broadleaf cluster RGBA card (real overlapping almond leaves + twigs)
    h, w = 512, 512
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    rgba = np.zeros((h, w, 4), dtype=np.float32)
    rng = np.random.default_rng(707)

    # Central woody twig & side stems
    stem_mask = (np.abs(xx - w * 0.5 + np.sin(yy / 80.0) * 14.0) < (6.0 * (1.0 - yy / h * 0.65))) & (yy > 90)
    rgba[stem_mask] = [0.24, 0.16, 0.09, 1.0]

    # Paint 42 distinct pointed leaves arranged organically around twig
    for i in range(42):
        cx = w * 0.5 + rng.uniform(-165, 165) * (0.45 + 0.55 * (1.0 - abs(rng.uniform(-1, 1)) * 0.5))
        cy = rng.uniform(70, 445)
        dist_center = math.hypot((cx - w * 0.5) / 195.0, (cy - h * 0.52) / 215.0)
        if dist_center > 1.02:
            continue
        ang = math.atan2(cy - h * 0.72, cx - w * 0.5) + rng.uniform(-0.65, 0.65)
        length = rng.uniform(52, 88)
        width_l = length * rng.uniform(0.36, 0.50)
        ca, sa = math.cos(ang), math.sin(ang)
        dx = xx - cx
        dy = yy - cy
        lx = dx * ca + dy * sa
        ly = -dx * sa + dy * ca
        t = lx / length
        # Tapered almond leaf silhouette
        half_w = width_l * np.maximum(0.0, np.sin(np.clip((t + 0.5) * math.pi, 0.0, math.pi))) ** 0.8
        leaf = (t >= -0.5) & (t <= 0.5) & (np.abs(ly) <= half_w)
        shade = 0.72 + 0.35 * (1.0 - cy / h) + rng.uniform(-0.08, 0.12)
        hue_mix = rng.uniform(0.0, 1.0)
        col = np.array([
            0.16 + 0.12 * hue_mix,
            0.34 + 0.18 * (1.0 - 0.3 * hue_mix),
            0.11 + 0.05 * hue_mix,
        ], dtype=np.float32) * shade
        # Midrib vein highlight
        vein = np.exp(-(ly / 2.2) ** 2) * 0.16
        pix = np.clip(col[None, None, :] + vein[..., None] * np.array([0.35, 0.55, 0.15]), 0.0, 1.0)
        rgba[leaf, :3] = pix[leaf]
        rgba[leaf, 3] = 1.0

    _save_rgba("TEX_Yaprak_Genis.png", rgba, srgb=True)

    # 2. Alpine pine needle fan RGBA card (crisp radial needles along curved shoots)
    p_rgba = np.zeros((h, w, 4), dtype=np.float32)
    rng = np.random.default_rng(808)
    for branch_i in range(9):
        bx0 = w * 0.5
        by0 = h * 0.90
        spread = (branch_i - 4) * 0.24
        b_len = h * rng.uniform(0.55, 0.82)
        for s in np.linspace(0.12, 1.0, 56):
            px = bx0 + math.sin(spread) * b_len * s + math.sin(s * 3.0 + branch_i) * 8.0
            py = by0 - math.cos(spread) * b_len * s
            # Twig dot
            tmask = (xx - px) ** 2 + (yy - py) ** 2 < 3.5 ** 2
            p_rgba[tmask] = [0.16, 0.11, 0.07, 1.0]
            # Left/right pine needles radiating upward-outward
            for side in (-1, 1):
                nang = spread - math.pi * 0.5 + side * rng.uniform(0.45, 0.95)
                nlen = rng.uniform(28, 56) * (1.15 - 0.55 * s)
                ca, sa = math.cos(nang), math.sin(nang)
                dx = xx - px
                dy = yy - py
                proj = dx * ca + dy * sa
                perp = np.abs(-dx * sa + dy * ca)
                nmask = (proj >= 0.0) & (proj <= nlen) & (perp <= (2.7 - 1.9 * proj / nlen))
                shade = 0.72 + 0.32 * s + rng.uniform(-0.08, 0.10)
                ncol = np.array([0.08, 0.22 + 0.06 * s, 0.12 + 0.03 * s]) * shade
                p_rgba[nmask, :3] = np.clip(ncol, 0.0, 1.0)
                p_rgba[nmask, 3] = 1.0
    _save_rgba("TEX_Yaprak_Cam.png", p_rgba, srgb=True)

    # 3. Shrub / bush leaf spray RGBA card
    b_rgba = np.zeros((256, 256, 4), dtype=np.float32)
    yy2, xx2 = np.mgrid[0:256, 0:256].astype(np.float32)
    rng = np.random.default_rng(909)
    for i in range(34):
        cx = 128 + rng.uniform(-92, 92)
        cy = 138 + rng.uniform(-86, 86)
        if math.hypot((cx - 128) / 104, (cy - 134) / 100) > 1.0:
            continue
        ang = rng.uniform(0, math.tau)
        ln = rng.uniform(24, 42)
        wd = ln * 0.44
        ca, sa = math.cos(ang), math.sin(ang)
        dx, dy = xx2 - cx, yy2 - cy
        lx, ly = dx * ca + dy * sa, -dx * sa + dy * ca
        t = lx / ln
        hw = wd * np.maximum(0.0, np.sin(np.clip((t + 0.5) * math.pi, 0.0, math.pi)))
        mask = (t >= -0.5) & (t <= 0.5) & (np.abs(ly) <= hw)
        shade = 0.75 + 0.3 * (1.0 - cy / 256.0) + rng.uniform(-0.1, 0.1)
        col = np.array([0.14 + rng.uniform(0, 0.08), 0.32 + rng.uniform(0, 0.10), 0.12]) * shade
        b_rgba[mask, :3] = np.clip(col, 0.0, 1.0)
        b_rgba[mask, 3] = 1.0
    _save_rgba("TEX_Yaprak_Cali.png", b_rgba, srgb=True)


# Crisp 5x7 bitmap font for Turkish highway signs (no external font dependency needed inside Blender)
_FONT_5X7 = {
    "A": ["01110", "10001", "10001", "11111", "10001", "10001", "10001"],
    "B": ["11110", "10001", "10001", "11110", "10001", "10001", "11110"],
    "C": ["01110", "10001", "10000", "10000", "10000", "10001", "01110"],
    "D": ["11110", "10001", "10001", "10001", "10001", "10001", "11110"],
    "E": ["11111", "10000", "10000", "11110", "10000", "10000", "11111"],
    "F": ["11111", "10000", "10000", "11110", "10000", "10000", "10000"],
    "G": ["01110", "10001", "10000", "10111", "10001", "10001", "01111"],
    "H": ["10001", "10001", "10001", "11111", "10001", "10001", "10001"],
    "I": ["01110", "00100", "00100", "00100", "00100", "00100", "01110"],
    "J": ["00111", "00010", "00010", "00010", "10010", "10010", "01100"],
    "K": ["10001", "10010", "10100", "11000", "10100", "10010", "10001"],
    "L": ["10000", "10000", "10000", "10000", "10000", "10000", "11111"],
    "M": ["10001", "11011", "10101", "10101", "10001", "10001", "10001"],
    "N": ["10001", "11001", "10101", "10011", "10001", "10001", "10001"],
    "O": ["01110", "10001", "10001", "10001", "10001", "10001", "01110"],
    "P": ["11110", "10001", "10001", "11110", "10000", "10000", "10000"],
    "R": ["11110", "10001", "10001", "11110", "10100", "10010", "10001"],
    "S": ["01111", "10000", "10000", "01110", "00001", "00001", "11110"],
    "T": ["11111", "00100", "00100", "00100", "00100", "00100", "00100"],
    "U": ["10001", "10001", "10001", "10001", "10001", "10001", "01110"],
    "V": ["10001", "10001", "10001", "10001", "10001", "01010", "00100"],
    "Y": ["10001", "10001", "01010", "00100", "00100", "00100", "00100"],
    "Z": ["11111", "00001", "00010", "00100", "01000", "10000", "11111"],
    "0": ["01110", "10001", "10011", "10101", "11001", "10001", "01110"],
    "1": ["00100", "01100", "00100", "00100", "00100", "00100", "01110"],
    "2": ["01110", "10001", "00001", "00110", "01000", "10000", "11111"],
    "3": ["11110", "00001", "00001", "01110", "00001", "00001", "11110"],
    "5": ["11111", "10000", "11110", "00001", "00001", "10001", "01110"],
    "8": ["01110", "10001", "10001", "01110", "10001", "10001", "01110"],
    ".": ["00000", "00000", "00000", "00000", "00000", "01100", "01100"],
    "-": ["00000", "00000", "00000", "11111", "00000", "00000", "00000"],
    " ": ["00000", "00000", "00000", "00000", "00000", "00000", "00000"],
}


def _draw_text(canvas, text, x0, y0, scale, color):
    h, w, _ = canvas.shape
    cx = x0
    for ch in text:
        glyph = _FONT_5X7.get(ch.upper(), _FONT_5X7[" "])
        for ry, row in enumerate(glyph):
            for rx, bit in enumerate(row):
                if bit == "1":
                    y_s = max(0, y0 + ry * scale)
                    y_e = min(h, y0 + (ry + 1) * scale)
                    x_s = max(0, cx + rx * scale)
                    x_e = min(w, cx + (rx + 1) * scale)
                    canvas[y_s:y_e, x_s:x_e] = color
        cx += 6 * scale


def generate_signs():
    h, w = 256, 512
    alpha = np.ones((h, w, 1), dtype=np.float32)

    # Green alpine highway gantry billboard
    c1 = np.ones((h, w, 3), dtype=np.float32) * np.array([0.09, 0.34, 0.25], dtype=np.float32)
    c1[10:246, 10:502] = np.array([0.92, 0.94, 0.94])
    c1[18:238, 18:494] = np.array([0.09, 0.34, 0.25])
    # Accent chevron strip on left
    c1[18:238, 18:44] = np.array([0.90, 0.38, 0.14])
    _draw_text(c1, "ZIRVE GECIDI", 68, 56, 6, np.array([0.96, 0.97, 0.97]))
    _draw_text(c1, "RAKIM 1850 M", 68, 134, 5, np.array([0.94, 0.80, 0.32]))
    _save_rgba("TEX_Tabela_Otoban.png", np.concatenate([c1, alpha], axis=-1), srgb=True)

    # Dark slate summit banner
    c2 = np.ones((h, w, 3), dtype=np.float32) * np.array([0.07, 0.09, 0.13], dtype=np.float32)
    c2[12:244, 12:500] = np.array([0.95, 0.42, 0.19])
    c2[20:236, 20:492] = np.array([0.07, 0.09, 0.13])
    _draw_text(c2, "ZIRVE 1850 M", 62, 62, 6, np.array([0.96, 0.97, 0.98]))
    _draw_text(c2, "TEBRIKLER", 112, 144, 5, np.array([0.95, 0.42, 0.19]))
    _save_rgba("TEX_Tabela_Zirve.png", np.concatenate([c2, alpha], axis=-1), srgb=True)


def run_all():
    generate_asphalt()
    generate_snow_and_rock()
    generate_facades()
    generate_foliage_cards()
    generate_signs()
    print("Generated all PBR textures in:", OUT_DIR)


if __name__ == "__main__":
    run_all()
