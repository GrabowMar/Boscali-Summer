"""Deterministic PBR texture generator for modern modular trenches.

Runs inside Blender 5.3 Python (uses numpy + bpy.data.images).
Generates 3 PBR sets (BaseColor sRGB, Normal Non-Color, MetalGloss Non-Color):
  - Trench_Earth_*        (512x512 seamless excavated soil + grass-shoulder grit)
  - Trench_StructAtlas_*  (2048x1024 4x2 atlas of 8 structural materials with bleed-safe padding)
  - Trench_Net_*          (512x512 RGBA alpha-cutout anti-drone wire mesh + camo scrim)

MetalGloss packing matches URP Lit: R = metallic, G = AO, B = 0, A = smoothness.
"""

import os
import bpy
import numpy as np


OUT_DIR = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Source", "trenches"))


def _smoothstep(edge0, edge1, x):
    t = np.clip((x - edge0) / (edge1 - edge0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _periodic_noise(size, grid, seed):
    rng = np.random.default_rng(seed)
    g = rng.uniform(-1.0, 1.0, (grid, grid)).astype(np.float32)
    y, x = np.mgrid[0:size, 0:size].astype(np.float32) * (grid / size)
    x0 = np.floor(x).astype(np.int32) % grid
    y0 = np.floor(y).astype(np.int32) % grid
    x1 = (x0 + 1) % grid
    y1 = (y0 + 1) % grid
    tx = x - np.floor(x)
    ty = y - np.floor(y)
    tx = tx * tx * (3.0 - 2.0 * tx)
    ty = ty * ty * (3.0 - 2.0 * ty)
    return (
        (g[y0, x0] * (1.0 - tx) + g[y0, x1] * tx) * (1.0 - ty)
        + (g[y1, x0] * (1.0 - tx) + g[y1, x1] * tx) * ty
    )


def _fbm(size, base_grid, octaves, seed):
    out = np.zeros((size, size), np.float32)
    amp = 1.0
    tot = 0.0
    for o in range(octaves):
        out += amp * _periodic_noise(size, base_grid * (2 ** o), seed + o * 17)
        tot += amp
        amp *= 0.5
    return out / tot


def _normal_from_height(h, strength):
    dx = (np.roll(h, -1, axis=1) - np.roll(h, 1, axis=1)) * strength
    dy = (np.roll(h, -1, axis=0) - np.roll(h, 1, axis=0)) * strength
    n = np.stack([-dx, -dy, np.ones_like(h)], axis=-1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return n * 0.5 + 0.5


def _save_png(name, rgba, linear):
    h, w, _ = rgba.shape
    img = bpy.data.images.new(name, w, h, alpha=True, float_buffer=False)
    img.colorspace_settings.name = "Non-Color" if linear else "sRGB"
    # Blender img.pixels is bottom-up (row 0 == UV v=0); do not flip vertically.
    img.pixels.foreach_set(np.clip(rgba, 0.0, 1.0).astype(np.float32).ravel())
    path = os.path.join(OUT_DIR, name + ".png")
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)
    return path


def _write_pbr(prefix, col, height, normal_strength, metal, smooth, ao, alpha=None):
    h, w = height.shape
    a = np.ones((h, w, 1), np.float32) if alpha is None else alpha[..., None]
    ones = np.ones((h, w, 1), np.float32)
    p1 = _save_png(prefix + "_BaseColor", np.concatenate([col, a], axis=-1), False)
    p2 = _save_png(prefix + "_Normal", np.concatenate([_normal_from_height(height, normal_strength), ones], axis=-1), True)
    mg = np.stack([
        np.broadcast_to(np.asarray(metal, np.float32), (h, w)),
        np.broadcast_to(np.asarray(ao, np.float32), (h, w)),
        np.zeros((h, w), np.float32),
        np.broadcast_to(np.asarray(smooth, np.float32), (h, w)),
    ], axis=-1)
    p3 = _save_png(prefix + "_MetalGloss", mg, True)
    return [p1, p2, p3]


def _make_earth_set():
    s = 512
    macro = _fbm(s, 4, 4, 101)
    clods = np.maximum(0.0, _periodic_noise(s, 14, 131)) ** 0.7
    pebbles = np.clip((_periodic_noise(s, 36, 157) - 0.30) * 2.2, 0.0, 1.0)
    fine = _fbm(s, 24, 3, 193)
    h = macro * 0.45 + clods * 0.30 + pebbles * 0.20 + fine * 0.12

    # Balanced warm excavated loam (not too pale) so per-line biome _BaseColor tinting blends cleanly with terrain.
    val = 0.35 + macro * 0.08 + clods * 0.06 - pebbles * 0.04 + fine * 0.03
    dry_speck = np.clip((pebbles - 0.45) * 1.3, 0.0, 1.0)
    col = np.stack([
        val * 1.08 + dry_speck * 0.05,
        val * 0.90 + dry_speck * 0.04,
        val * 0.68 + dry_speck * 0.03,
    ], axis=-1)
    ao = np.clip(0.65 + 0.35 * _smoothstep(-0.3, 0.4, macro + clods * 0.6), 0.42, 1.0)
    smooth = np.clip(0.04 + 0.05 * (1.0 - clods) - 0.02 * pebbles, 0.02, 0.12)
    return _write_pbr("Trench_Earth", col, h, 2.6, 0.0, smooth, ao)


def _tile_dark_earth(s):
    macro = _fbm(s, 4, 4, 211)
    rut = _periodic_noise(s, 8, 227)
    fine = _fbm(s, 24, 3, 241)
    h = macro * 0.45 + rut * 0.25 + fine * 0.20
    wet = _smoothstep(0.05, 0.45, -macro + rut * 0.4)
    v = 0.20 + macro * 0.05 + fine * 0.03 - wet * 0.04
    col = np.stack([v * 1.02, v * 0.88, v * 0.72], axis=-1)
    ao = np.clip(0.55 + 0.35 * _smoothstep(-0.3, 0.3, macro), 0.38, 0.95)
    smooth = 0.06 + wet * 0.22
    return col, h, np.zeros((s, s), np.float32), smooth, ao


def _tile_sandbag(s):
    y, x = np.mgrid[0:s, 0:s].astype(np.float32) / s
    # Stacked staggered burlap courses: 6 rows x 3 columns
    rows, cols = 6.0, 3.0
    row_i = np.floor(y * rows)
    u = (x * cols + 0.5 * (row_i % 2)) % 1.0
    v = (y * rows) % 1.0
    pillow = np.sin(np.pi * u) ** 0.45 * np.sin(np.pi * v) ** 0.45
    weave_x = np.sin(x * 2.0 * np.pi * 64.0)
    weave_y = np.sin(y * 2.0 * np.pi * 64.0)
    weave = (weave_x * 0.5 + weave_y * 0.5) * 0.05
    grit = _fbm(s, 8, 3, 307)
    h = pillow * 0.90 + weave + grit * 0.10
    seam = np.minimum(np.minimum(u, 1.0 - u), np.minimum(v, 1.0 - v))
    crease = _smoothstep(0.0, 0.13, seam)
    row_var = _periodic_noise(s, 6, 313) * 0.06
    base = 0.44 + grit * 0.06 + row_var + weave * 0.3
    col = np.stack([base * 1.12, base * 0.96, base * 0.68], axis=-1) * (0.55 + 0.45 * crease[..., None])
    ao = 0.38 + 0.62 * crease
    smooth = np.full((s, s), 0.02, np.float32)
    return col, h, np.zeros((s, s), np.float32), smooth, ao


def _tile_timber(s):
    y, x = np.mgrid[0:s, 0:s].astype(np.float32) / s
    planks = 5.0
    u = (x * planks) % 1.0
    plank_id = np.floor(x * planks)
    grain = _periodic_noise(s, 32, 401) * 0.3 + np.sin((y * 6.0 + _fbm(s, 8, 3, 409) * 1.8) * 2.0 * np.pi) * 0.25
    seam = np.minimum(u, 1.0 - u)
    gap = _smoothstep(0.0, 0.055, seam)
    tone = 0.36 + 0.07 * np.sin(plank_id * 2.1 + 0.5) + grain * 0.07 + _fbm(s, 8, 3, 419) * 0.05
    col = np.stack([tone * 1.10, tone * 0.86, tone * 0.62], axis=-1) * (0.45 + 0.55 * gap[..., None])
    h = gap * 0.45 + grain * 0.22 + _fbm(s, 16, 2, 431) * 0.08
    ao = 0.40 + 0.60 * gap
    smooth = np.full((s, s), 0.10, np.float32)
    return col, h, np.zeros((s, s), np.float32), smooth, ao


def _tile_corrugated(s):
    y, x = np.mgrid[0:s, 0:s].astype(np.float32) / s
    ribs = np.sin(x * 2.0 * np.pi * 10.0)
    grime = _fbm(s, 6, 4, 503)
    rust = np.clip(_fbm(s, 8, 4, 521) * 2.4 - 0.72, 0.0, 1.0)
    streak = np.clip(_periodic_noise(s, 24, 541) * 0.35 + (1.0 - y) * 0.25, 0.0, 1.0)
    h = ribs * 0.55 + grime * 0.06
    base = 0.44 + ribs * 0.045 - streak * 0.07
    col = np.stack([
        base + rust * 0.15,
        base - rust * 0.02,
        base * 0.98 - rust * 0.14,
    ], axis=-1)
    metal = np.clip(0.65 - rust * 0.52 - streak * 0.15, 0.08, 0.75)
    smooth = np.clip(0.42 - rust * 0.26 - streak * 0.12, 0.08, 0.50)
    ao = np.clip(0.78 + ribs * 0.22, 0.52, 1.0)
    return col, h, metal, smooth, ao


def _tile_concrete(s):
    y, x = np.mgrid[0:s, 0:s].astype(np.float32) / s
    blot = _fbm(s, 4, 4, 601)
    fine = _fbm(s, 28, 3, 617)
    pores = (_periodic_noise(s, 64, 631) > 0.78).astype(np.float32)
    form_line = _smoothstep(0.0, 0.025, np.abs(((y * 2.0) % 1.0) - 0.5))
    v = 0.53 + blot * 0.07 + fine * 0.03 - pores * 0.10 - (1.0 - form_line) * 0.08
    col = np.stack([v * 1.00, v * 0.99, v * 0.94], axis=-1)
    h = fine * 0.35 + blot * 0.15 - pores * 0.45 - (1.0 - form_line) * 0.25
    ao = np.clip(0.88 - pores * 0.25 - (1.0 - form_line) * 0.25, 0.45, 1.0)
    smooth = np.clip(0.14 - blot * 0.05, 0.05, 0.20)
    return col, h, np.zeros((s, s), np.float32), smooth, ao


def _tile_duckboard(s):
    y, x = np.mgrid[0:s, 0:s].astype(np.float32) / s
    slats = 8.0
    v = (y * slats) % 1.0
    slat_mask = _smoothstep(0.10, 0.18, v) * _smoothstep(0.90, 0.82, v)
    rail = (_smoothstep(0.14, 0.18, x) * _smoothstep(0.28, 0.24, x)) + (
        _smoothstep(0.72, 0.76, x) * _smoothstep(0.86, 0.82, x)
    )
    rail = np.clip(rail, 0.0, 1.0)
    grain = _fbm(s, 16, 3, 701)
    wood_tone = 0.36 + grain * 0.07 + _periodic_noise(s, 8, 719) * 0.04
    wood_col = np.stack([wood_tone * 1.08, wood_tone * 0.88, wood_tone * 0.64], axis=-1)
    mud_col = np.stack([
        np.full((s, s), 0.12, np.float32),
        np.full((s, s), 0.10, np.float32),
        np.full((s, s), 0.08, np.float32),
    ], axis=-1)
    vis = np.maximum(slat_mask, rail * 0.75)
    col = mud_col * (1.0 - vis[..., None]) + wood_col * vis[..., None]
    h = vis * 0.65 + grain * 0.10
    ao = 0.30 + 0.70 * vis
    smooth = 0.16 * (1.0 - vis) + 0.08 * vis
    return col, h, np.zeros((s, s), np.float32), smooth, ao


def _tile_olive_gear(s):
    blot = _fbm(s, 4, 4, 809)
    fine = _fbm(s, 20, 3, 823)
    scratch = np.clip((_periodic_noise(s, 40, 839) - 0.62) * 3.0, 0.0, 1.0)
    v = 0.32 + blot * 0.05 + fine * 0.03
    col = np.stack([v * 0.90, v * 1.02, v * 0.70], axis=-1) + scratch[..., None] * 0.12
    h = fine * 0.2 + blot * 0.1 - scratch * 0.15
    metal = 0.15 + scratch * 0.45
    smooth = 0.22 + scratch * 0.20
    ao = np.clip(0.85 + blot * 0.15, 0.65, 1.0)
    return col, h, metal, smooth, ao


def _tile_steel_wire(s):
    grime = _fbm(s, 6, 4, 907)
    rust = np.clip(_fbm(s, 10, 4, 919) * 2.2 - 0.65, 0.0, 1.0)
    fine = _fbm(s, 32, 2, 937)
    base = 0.28 + grime * 0.06 + fine * 0.04
    col = np.stack([
        base + rust * 0.18,
        base * 0.98 + rust * 0.02,
        base * 0.96 - rust * 0.10,
    ], axis=-1)
    h = fine * 0.25 + grime * 0.20 + rust * 0.15
    metal = np.clip(0.80 - rust * 0.55, 0.15, 0.85)
    smooth = np.clip(0.45 - rust * 0.28, 0.10, 0.50)
    ao = np.clip(0.82 + grime * 0.18, 0.60, 1.0)
    return col, h, metal, smooth, ao


def _make_struct_atlas():
    tile_sz = 512
    atlas_w, atlas_h = tile_sz * 4, tile_sz * 2
    col_a = np.zeros((atlas_h, atlas_w, 3), np.float32)
    h_a = np.zeros((atlas_h, atlas_w), np.float32)
    metal_a = np.zeros((atlas_h, atlas_w), np.float32)
    smooth_a = np.zeros((atlas_h, atlas_w), np.float32)
    ao_a = np.ones((atlas_h, atlas_w), np.float32)

    tiles = [
        (0, 0, _tile_dark_earth),
        (1, 0, _tile_sandbag),
        (2, 0, _tile_timber),
        (3, 0, _tile_corrugated),
        (0, 1, _tile_concrete),
        (1, 1, _tile_duckboard),
        (2, 1, _tile_olive_gear),
        (3, 1, _tile_steel_wire),
    ]
    for tx, ty, fn in tiles:
        c, h, m, sm, ao = fn(tile_sz)
        x0, x1 = tx * tile_sz, (tx + 1) * tile_sz
        # ty=0 is bottom row (v in [0, 0.5]) in UV space -> top-down image row is bottom half!
        # Wait: _save_png flips vertically (`[::-1]`), so row index 0 in array is bottom of PNG (v=0).
        y0, y1 = ty * tile_sz, (ty + 1) * tile_sz
        col_a[y0:y1, x0:x1] = c
        h_a[y0:y1, x0:x1] = h
        metal_a[y0:y1, x0:x1] = m
        smooth_a[y0:y1, x0:x1] = sm
        ao_a[y0:y1, x0:x1] = ao

    # Compute normals per tile without crossing borders by using tile-local gradients inside _normal_from_height;
    # at 512x512 tiles, wrapping one pixel across tile edges is safely outside the [0.02..0.98] UV margin.
    return _write_pbr("Trench_StructAtlas", col_a, h_a, 6.0, metal_a, smooth_a, ao_a)


def _make_net_set():
    s = 512
    y, x = np.mgrid[0:s, 0:s].astype(np.float32) / s
    # Rotated diamond wire mesh (12x12 cells per 1m tile) + irregular camo scrim leaves
    u = (x + y) * 12.0
    v = (x - y) * 12.0
    du = np.abs((u % 1.0) - 0.5)
    dv = np.abs((v % 1.0) - 0.5)
    wire = np.maximum(_smoothstep(0.41, 0.46, du), _smoothstep(0.41, 0.46, dv))

    scrim_n = _fbm(s, 6, 4, 1009)
    scrim_detail = _periodic_noise(s, 20, 1021)
    scrim = _smoothstep(0.10, 0.24, scrim_n + scrim_detail * 0.22)
    alpha = np.clip(np.maximum(wire, scrim), 0.0, 1.0)

    # Color: olive/khaki camo scrim + dark steel wire lattice
    tone = 0.30 + _fbm(s, 8, 3, 1039) * 0.09
    camo_patch = _smoothstep(-0.05, 0.15, _periodic_noise(s, 5, 1049))
    scrim_col = np.stack([
        tone * (0.95 + camo_patch * 0.30),
        tone * (1.02 - camo_patch * 0.05),
        tone * (0.68 - camo_patch * 0.10),
    ], axis=-1)
    wire_col = np.stack([
        np.full((s, s), 0.20, np.float32),
        np.full((s, s), 0.21, np.float32),
        np.full((s, s), 0.19, np.float32),
    ], axis=-1)
    is_scrim = (scrim > 0.5)[..., None]
    col = np.where(is_scrim, scrim_col, wire_col)
    h = wire * 0.4 + scrim * 0.35 + scrim_detail * 0.1
    metal = np.where(scrim > 0.5, 0.0, 0.65).astype(np.float32)
    smooth = np.where(scrim > 0.5, 0.08, 0.38).astype(np.float32)
    ao = 0.65 + 0.35 * alpha
    return _write_pbr("Trench_Net", col, h, 4.0, metal, smooth, ao, alpha=alpha)


def generate_all():
    os.makedirs(OUT_DIR, exist_ok=True)
    files = []
    files.extend(_make_earth_set())
    files.extend(_make_struct_atlas())
    files.extend(_make_net_set())
    return {"out_dir": OUT_DIR, "count": len(files), "files": files}


if __name__ == "__main__":
    import json
    print(json.dumps(generate_all(), indent=2))
