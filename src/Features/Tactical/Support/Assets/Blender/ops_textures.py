"""Tiling PBR sets for the OPS compounds that the original OpsField palette lacks: Concrete, Gravel, Corrugated.

  blender -b --factory-startup --python ops_textures.py

Writes OpsField_<Set>_{BaseColor,Normal,MetalGloss}.png (512^2) into ../Source/ops-compounds. Deterministic: periodic
value noise only (seeded), no images in. MetalGloss: R metallic, G occlusion, A smoothness (URP Lit mask layout).
"""
import os

import bpy
import numpy as np

S = 512
OUT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Source", "ops-compounds"))


def noise(grid, seed):
    """Periodic smooth value noise on an S x S tile, grid cells per side."""
    rng = np.random.default_rng(seed)
    g = rng.uniform(-1, 1, (grid, grid)).astype(np.float32)
    y, x = np.mgrid[0:S, 0:S].astype(np.float32) * (grid / S)
    x0, y0 = np.floor(x).astype(int) % grid, np.floor(y).astype(int) % grid
    x1, y1 = (x0 + 1) % grid, (y0 + 1) % grid
    tx, ty = x - np.floor(x), y - np.floor(y)
    tx, ty = tx * tx * (3 - 2 * tx), ty * ty * (3 - 2 * ty)
    return (g[y0, x0] * (1 - tx) + g[y0, x1] * tx) * (1 - ty) + (g[y1, x0] * (1 - tx) + g[y1, x1] * tx) * ty


def fbm(base, octaves, seed):
    out, amp, tot = np.zeros((S, S), np.float32), 1.0, 0.0
    for o in range(octaves):
        out += amp * noise(base * 2 ** o, seed + o)
        tot += amp
        amp *= 0.5
    return out / tot


def normal_from_height(h, strength):
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * strength
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * strength
    n = np.stack([-dx, -dy, np.ones_like(h)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return n * 0.5 + 0.5


def save(name, rgba, linear):
    img = bpy.data.images.new(name, S, S, alpha=True, float_buffer=False)
    img.colorspace_settings.name = "Non-Color" if linear else "sRGB"
    img.pixels.foreach_set(np.clip(rgba, 0, 1).astype(np.float32)[::-1].ravel())  # Blender rows are bottom-up
    img.filepath_raw = os.path.join(OUT, name + ".png")
    img.file_format = "PNG"
    img.save()
    print("wrote", img.filepath_raw)


def write_set(name, color, height, nstrength, metal, smooth, ao):
    a = np.ones((S, S, 1), np.float32)
    save("OpsField_%s_BaseColor" % name, np.concatenate([color, a], -1), False)
    save("OpsField_%s_Normal" % name, np.concatenate([normal_from_height(height, nstrength), a], -1), True)
    mask = np.stack([np.full((S, S), metal, np.float32), ao, np.zeros((S, S), np.float32), smooth], -1)
    save("OpsField_%s_MetalGloss" % name, mask, True)


def concrete():
    blot = fbm(4, 5, 11)
    fine = fbm(32, 3, 23)
    pores = (noise(96, 37) > 0.82).astype(np.float32)
    stain = np.clip(fbm(2, 4, 41) * 1.6, 0, 1)
    v = 0.58 + blot * 0.06 + fine * 0.03 - pores * 0.12 - stain * 0.07
    col = np.stack([v * 1.0, v * 0.98, v * 0.93], -1)
    h = fine * 0.5 + blot * 0.2 - pores * 0.6
    write_set("Concrete", col, h, 3.0, 0.0, 0.18 - stain * 0.08 + pores * 0.0, 1 - pores * 0.35)


def gravel():
    h = np.zeros((S, S), np.float32)
    tone = np.zeros((S, S), np.float32)
    for k, cells in enumerate((24, 40, 64)):  # three stone sizes as Worley-like bumps from periodic noise peaks
        n = noise(cells, 101 + k)
        bump = np.clip((n - 0.15) * 2.2, 0, 1) ** 0.6
        h = np.maximum(h, bump * (1.0 - 0.25 * k))
        tone += noise(cells, 211 + k) * bump * 0.5
    dirt = fbm(3, 4, 7)
    v = 0.30 + tone * 0.10 + h * 0.10 + dirt * 0.05
    col = np.stack([v * 1.04, v * 0.98, v * 0.86], -1)
    write_set("Gravel", col, h, 6.0, 0.0, 0.06 + h * 0.08, 0.55 + h * 0.45)


def corrugated():
    y, x = np.mgrid[0:S, 0:S].astype(np.float32) / S
    ribs = np.sin(x * 2 * np.pi * 8)  # 8 ribs per 1 m tile, running along v (vertical on walls)
    h = ribs * 0.5 + fbm(16, 3, 3) * 0.05
    streak = np.clip(fbm(1, 3, 9) * 0.5 + (noise(4, 17)[:, :1] * 0.0) + np.abs(noise(24, 29)) * 0.3 * (1 - y), 0, 1)
    rust = np.clip(fbm(6, 4, 55) * 2.5 - 0.8, 0, 1)
    v = 0.50 + ribs * 0.03 - streak * 0.08
    col = np.stack([v + rust * 0.10, v - rust * 0.02, v * 0.98 - rust * 0.10], -1)
    write_set("Corrugated", col, h, 10.0, 0.6 - rust * 0.5, 0.45 - streak * 0.2 - rust * 0.25, 0.85 + ribs * 0.15)


os.makedirs(OUT, exist_ok=True)
concrete()
gravel()
corrugated()
