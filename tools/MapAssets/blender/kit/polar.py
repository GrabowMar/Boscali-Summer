"""Hvitsund vault and polar kinds (8 kinds, 15 shapes).

Vault pieces fit the 60 m wide x 45 m high tunnel section of DESIGN.md section 5, floor at z = 0:
vault_portal faces +Y (out of the mountain) and its opening is clear from x = -30..30, z = 0..45 in every LOD
(its collider is the coarsest LOD, so aircraft fly through it); tunnel_rib stands across the tunnel (rib in the XZ
plane); core_catwalk runs along X with its deck at z = 0.
"""

import math
import random

from .builder import KitMesh, around, lattice, railing
from .geology import _organic_rock_lump
from .palette import *  # noqa: F401,F403


def vault_portal(b: KitMesh, v: int):
    """Concrete hood 90 x 60 m over the 60 x 45 m tunnel mouth, blast doors slid open across the piers."""
    for s in (-1, 1):
        b.box((s * 37.5, -4, 26.0), (7.5, 20.0, 26.4), CONCRETE, bevel=0.4)
        b.box((s * 52.0, 6, 15.0), (8.0, 9.0, 15.4), CONCRETE_D, taper=(0.5, 0.8))
        b.box((s * 42.5, 17.6, 22.5), (11.0, 1.3, 22.5), PANEL_D, bevel=0.2)
    b.box((0, -4, 52.5), (45.0, 20.0, 7.5), CONCRETE, bevel=0.4)
    b.box((0, -2, 61.0), (36.0, 16.0, 1.2), CONCRETE_D)
    b.box((0, 24, -0.45), (30.0, 22.0, 0.5), CONCRETE_D)
    if b.mid:
        for s in (-1, 1):
            b.box((s * 42.5, 19.0, 2.0), (10.8, 0.1, 1.6), YELLOW)
            for z in (14.0, 28.0, 40.0):
                b.box((s * 42.5, 19.0, z), (10.6, 0.15, 0.5), IRON)
            b.box((s * 30.6, 16.2, 22.5), (0.5, 0.5, 22.5), IRON)
        b.box((0, 16.8, 46.2), (54.0, 1.0, 0.9), IRON)
        for x in (-24.0, -12.0, 0.0, 12.0, 24.0):
            b.box((x, 10, 44.8), (2.0, 0.6, 0.15), LAMP_GLOW)
    if b.fine:
        for s in (-1, 1):
            for y in (-18.0, -6.0, 6.0):
                b.box((s * 29.9, y, 22.5), (0.25, 0.8, 22.5), CONCRETE_D)
            b.cyl((s * 20, 42, 0), 0.4, 1.4, YELLOW, 6)
            b.decal((s * 42.5, 19.02, 9.0), (4.0, 2.4), (-90, 0, 0), (0, 1))
        b.cyl((20, -2, 62.2), 2.2, 4.0, STEEL, 8)
        b.decal((0, 16.02, 52.0), (7.0, 3.0), (-90, 0, 0), (1, 0))


def tunnel_rib(b: KitMesh, v: int):
    """Steel portal rib lining the 60 x 45 m tunnel section, with a strip light (stand one every 40 m)."""
    for s in (-1, 1):
        b.box((s * 29.2, 0, 22.0), (0.8, 0.6, 22.0), PANEL_D)
        b.beam((s * 28.6, 0, 36.0), (s * 21.0, 0, 43.6), 0.5, PANEL_D, 4)
    b.box((0, 0, 44.2), (30.0, 0.6, 0.8), PANEL_D)
    if b.mid:
        b.box((0, 0, 43.3), (12.0, 0.3, 0.12), LAMP_GLOW)
        for s in (-1, 1):
            b.box((s * 28.3, 0, 2.0), (0.15, 0.7, 2.0), YELLOW)
    if b.fine:
        for s in (-1, 1):
            b.beam((s * 28.2, 0.5, 4.0), (s * 28.2, 0.5, 40.0), 0.15, STEEL, 4)


def core_column(b: KitMesh, v: int):
    """Reactor core: clad cylinder 60 m across and 74 m high with a ring gantry at +30 m (walk surface +31 m)."""
    b.cyl((0, 0, -0.5), 34.0, 3.5, CONCRETE, 24)
    b.atlas("reactor")
    b.cyl((0, 0, 3.0), 30.0, 62.0, ATLAS_W, 24)
    b.ball((0, 0, 65.0), 30.0, ATLAS_W, 24, scale=(1, 1, 0.3), dome=True)
    b.atlas("plain")
    b.annulus((0, 0, 30.0), 30.5, 38.0, 1.0, PANEL_D, 24)
    b.cyl((0, 0, 50.0), 30.4, 1.6, LAMP_GLOW, 24, caps=False)
    for k, x, y, yaw in around(8 if b.mid else 4, 37.0, 0.2):
        b.beam((x * 0.84, y * 0.84, 18.0), (x, y, 30.0), 0.7, IRON, 4)
    if b.mid:
        for k, x, y, yaw in around(8, 31.6, 0.6):
            b.beam((x, y, 3.0), (x, y, 64.0), 1.1, STEEL, 6)
        b.cyl((0, 0, 73.5), 6.0, 3.0, PANEL_D, 12)
        b.annulus((0, 0, 12.0), 30.3, 31.4, 1.2, YELLOW, 24)
    if b.fine:
        n = 16
        for k in range(n):
            a0, a1 = k * math.tau / n, (k + 1) * math.tau / n
            railing(b, (38 * math.cos(a0), 38 * math.sin(a0), 31.0), (38 * math.cos(a1), 38 * math.sin(a1), 31.0), 1.2, 2)
        for k, x, y, yaw in around(4, 30.6, 0.0):
            b.box((x, y, 33.0), (1.6, 0.5, 2.0), BLACK, (0, 0, yaw))


def core_catwalk(b: KitMesh, v: int):
    """100 m truss walkway along X, deck at z = 0 (the truss hangs around it): stand it at the gantry height."""
    lattice(b, (-50, 0, 1.3), (50, 0, 1.3), 3.4, 3.4, IRON, 16)
    b.box((0, 0, -0.06), (50.0, 1.5, 0.08), PANEL_D)
    if b.mid:
        b.beam((-50, 1.3, 0.25), (50, 1.3, 0.25), 0.18, YELLOW, 4)
        for x in (-50.0, 0.0, 50.0):
            b.box((x, 0, 1.3), (0.25, 1.9, 1.9), IRON)
    if b.fine:
        for x in range(-40, 50, 20):
            b.box((x, 0, 2.85), (1.0, 0.25, 0.08), LAMP_GLOW)


def snow_cat(b: KitMesh, v: int):
    """Tracked over-snow vehicles facing +Y: v=0 red cabin carrier 7 m, v=1 orange groomer with blade and flat bed."""
    paint = RED if v == 0 else ORANGE
    for s in (-1, 1):
        b.box((s * 1.25, 0, 0.55), (0.42, 3.3, 0.55), BLACK, bevel=0.2)
        if b.mid:
            b.box((s * 1.25, 0, 0.55), (0.46, 2.4, 0.3), IRON)
    b.box((0, 0, 1.0), (0.9, 3.0, 0.3), DARK)
    b.box((0, 1.6, 2.0), (1.25, 1.2, 0.85), paint, taper=(0.9, 0.85), bevel=0.06)
    if v == 0:
        b.box((0, -1.3, 1.95), (1.3, 1.7, 0.8), paint, bevel=0.06)
        b.box((0, -1.3, 2.8), (1.35, 1.75, 0.06), WHITE)
    else:
        b.box((0, -1.4, 1.25), (1.3, 1.7, 0.08), PANEL_D)
        b.box((0, 3.9, 0.7), (1.9, 0.12, 0.6), PANEL, (-14, 0, 0))
        b.beam((0, 2.8, 1.1), (0, 3.8, 0.8), 0.1, IRON, 4)
    if b.mid:
        b.box((0, 2.72, 2.25), (1.0, 0.05, 0.4), GLASS, alpha=MAT_GLASS)
        for s in (-1, 1):
            b.box((s * 1.2, 1.7, 2.25), (0.05, 0.8, 0.4), GLASS, alpha=MAT_GLASS)
    if b.fine:
        b.beam((0.9, 0.6, 2.8), (0.9, 0.6, 4.4), 0.03, IRON, 3)
        for s in (-0.8, 0.8):
            b.box((s, 2.85, 1.5), (0.18, 0.04, 0.12), LAMP_GLOW)


def serac(b: KitMesh, v: int):
    """Ice towers of an icefall, 14-30 m high, snow-capped (ice shader: snow mask in alpha)."""
    rng = random.Random(3100 + v * 13)
    for k in range((3, 4, 2)[v]):
        r = rng.uniform(3.2, 5.5) * (1.3 if k == 0 else 1.0)
        tall = rng.uniform(2.0, 3.2)
        x, y = (0.0, 0.0) if k == 0 else (rng.uniform(-9, 9), rng.uniform(-7, 7))
        tilt = (rng.uniform(-10, 10), rng.uniform(-10, 10), rng.uniform(0, 360))
        b.rock((x, y, r * tall * 0.5), r, ICE if k % 2 else ICE_DEEP, 3100 + v * 13 + k, (1.0, 0.8, tall), rough=0.5,
               rot=tilt, subdiv=2 if b.fine else 1)
        if b.mid:
            b.rock((x, y, r * tall * 1.02), r * 0.8, SNOW, 3200 + k, (1.0, 0.85, 0.35), rough=0.3, rot=tilt)
    if b.fine:
        for k in range(3):
            b.rock((rng.uniform(-10, 10), rng.uniform(-8, 8), 0.8), rng.uniform(1.2, 2.2), ICE, 3300 + k, (1.2, 1.0, 0.7))


def nunatak(b: KitMesh, v: int):
    """Rock crest breaking through flat ice, 200-400 m long along X, 55-90 m high, snow on the lee (+Y) side."""
    rng = random.Random(3400 + v * 17)
    length = (220.0, 320.0, 400.0)[v]
    n = (3, 4, 5)[v]
    sub = 3 if b.fine else 2 if b.mid else 1
    for k in range(n):
        t = (k + 0.5) / n - 0.5
        peak = 1.0 - 1.4 * t * t
        rx, ry, rz = length / n * rng.uniform(0.75, 1.0), rng.uniform(36, 52) * peak, rng.uniform(60, 95) * peak
        x, y = t * length * 0.8, rng.uniform(-12, 12)
        _organic_rock_lump(b, (x, y, rz * 0.3), (rx, ry, rz), 3400 + v * 17 + k, BASALT_L if k % 2 else STONE_D, subdiv=sub,
                           rough=0.5, lean=(rng.uniform(-0.15, 0.15), -0.25))
        if b.mid:
            b.rock((x + rng.uniform(-10, 10), y + ry * 0.75, rz * 0.12), ry * 0.9, SNOW, 3500 + k, (rx / ry * 0.8, 0.8, 0.45), rough=0.25)
    if b.fine:
        for k in range(5):
            b.rock((rng.uniform(-0.45, 0.45) * length, -rng.uniform(40, 58), 3.0), rng.uniform(5, 10), STONE_D, 3600 + k, alpha=MAT_ROCK)


def berg_bit(b: KitMesh, v: int):
    """Small floating ice, 3-9 m, mostly awash (not a collider)."""
    rng = random.Random(3700 + v * 7)
    for k in range((1, 2, 3)[v]):
        r = rng.uniform(1.8, 3.6) if k == 0 else rng.uniform(1.0, 1.8)
        x, y = (0.0, 0.0) if k == 0 else (rng.uniform(-5, 5), rng.uniform(-5, 5))
        b.rock((x, y, r * 0.05), r, ICE if k else SNOW, 3700 + v * 7 + k, (1.2, 1.0, rng.uniform(0.45, 0.8)), rough=0.4,
               rot=(0, 0, rng.uniform(0, 360)), subdiv=2 if (b.fine and k == 0) else 1, flat_base=False)


KINDS = (
    ("vault_portal", vault_portal, 1, 1, "l", "m"),
    ("tunnel_rib", tunnel_rib, 1, 0, "m", "m"),
    ("core_column", core_column, 1, 1, "l", "a"),
    ("core_catwalk", core_catwalk, 1, 1, "l", "m"),
    ("snow_cat", snow_cat, 2, 0, "m", "m"),
    ("serac", serac, 3, 1, "m", "i"),
    ("nunatak", nunatak, 3, 1, "l", "m"),
    ("berg_bit", berg_bit, 3, 0, "m", "i"),
)
