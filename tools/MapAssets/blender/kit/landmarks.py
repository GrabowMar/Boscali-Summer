"""Hero landmark & monument scenery kinds (10 kinds, 19 shapes)."""

import math
import random

from mathutils import Vector

from .builder import KitMesh, around, door, ladder, lattice, pipe_run, railing, rubble, vent, window
from .palette import (
    BLACK,
    BLUE,
    CONCRETE,
    CONCRETE_D,
    DARK,
    GLASS,
    HULL,
    IRON,
    LEAD,
    MAT_CONCRETE,
    MAT_GLASS,
    MAT_METAL,
    MAT_ROCK,
    ORANGE,
    PANEL,
    PANEL_D,
    RED,
    RUST,
    SANDSTONE,
    SAND_D,
    STEEL,
    STONE,
    STONE_D,
    TILE,
    WHITE,
    WOOD,
    YELLOW,
    mul_rgb,
)


def helios_core(b: KitMesh, v: int):
    """Monumental brutalist Helios Array citadel (220m across): stepped concrete bunker, broken focusing ring & collapsed piers."""
    b.cyl((0, 0, -2.0), 112.0, 8.0, CONCRETE, 8, r2=105.0, rot=(0, 0, 22.5), alpha=MAT_CONCRETE)
    b.cyl((0, 0, 6.0), 96.0, 4.2, CONCRETE_D, 8, r2=92.0, rot=(0, 0, 22.5), alpha=MAT_CONCRETE)
    b.box((0, 0, 25.0), (62.0, 52.0, 12.5), CONCRETE, taper=0.94, bevel=0.4, alpha=MAT_CONCRETE)
    b.box((0, -2.0, 48.0), (50.0, 41.0, 10.5), CONCRETE, taper=0.96, bevel=0.35, alpha=MAT_CONCRETE)
    b.box((0, 1.0, 67.0), (34.0, 27.0, 8.5), CONCRETE, bevel=0.3, alpha=MAT_CONCRETE)

    for k, x, y, yaw in around(6, 94.0, 0.2):
        tall = (118.0, 118.0, 34.0, 118.0, 22.0, 118.0)[k]
        b.box((x, y, 12.5 + tall * 0.5), (6.0, 7.0, tall * 0.5), CONCRETE,
              (7.0 if k == 1 else 0.0, 0.0, yaw), 0.74, bevel=0.25, alpha=MAT_CONCRETE)
        if b.mid and tall > 100.0 and k != 1:
            b.box((x, y, 131.5), (7.2, 8.2, 1.5), CONCRETE_D, (0, 0, yaw), alpha=MAT_CONCRETE)
        if b.mid and tall < 100.0:
            b.rock((x * 1.08, y * 1.08, 11.0), 11.0, CONCRETE_D, 50 + k, (1.5, 1.2, 0.5), alpha=MAT_CONCRETE)

    if b.mid:
        b.cyl((36, -18, 76), 6.5, 34.0, CONCRETE_D, 8, r2=5.0, alpha=MAT_CONCRETE)
        b.beam((0, 0, 82), (4, 0, 144), 2.2, IRON, 6)
        for k, x, y, yaw in around(12, 94.0, 0.2):
            if k in (0, 2, 6, 10):
                b.box((x, y, 130.0), (21.0, 4.0, 3.4), CONCRETE_D, (0, 0, yaw), alpha=MAT_CONCRETE)
        for side in (-1, 1):
            for y in (-36, -12, 12, 36):
                b.box((side * 63.0, y, 21.0), (4.0, 4.0, 11.0), CONCRETE_D, taper=0.6, alpha=MAT_CONCRETE)
            b.box((side * 49.2, -2.0, 50.0), (0.6, 34.0, 1.6), GLASS, alpha=MAT_GLASS)
        b.box((0, 51.6, 17.0), (9.0, 0.7, 7.0), BLACK)
        b.box((0, 39.2, 50.0), (38.0, 0.6, 1.6), GLASS, alpha=MAT_GLASS)
    if b.fine:
        b.box((-18, -8, 77.5), (9.0, 7.0, 2.0), PANEL_D)
        b.box((14, 12, 77.0), (5.0, 5.0, 1.5), STEEL)
        b.cyl((-20, 14, 75.5), 6.0, 5.0, PANEL_D, 8)
        b.box((0, 66, 11.5), (12.0, 14.0, 1.5), CONCRETE_D, alpha=MAT_CONCRETE)
        for k in range(4):
            b.rock((-70 + k * 9, -62 - 5 * (k % 2), 11.0), 6.0 + (k % 2) * 3.0, CONCRETE_D, 70 + k, (1.3, 1.0, 0.6), alpha=MAT_CONCRETE)
        b.decal((0, 39.6, 45.0), (3.5, 2.4), (-90, 0, 0), (0, 2))


def railgun(b: KitMesh, v: int):
    """Helios Array 190m electromagnetic rail accelerator: v=0 intact, v=1 broken barrel ahead, v=2 gutted mount."""
    b.cyl((0, 0, -2.0), 47.0, 4.5, CONCRETE_D, 8, r2=44.0, rot=(0, 0, 22.5), alpha=MAT_CONCRETE)
    b.cyl((0, 0, 2.5), 40.0, 2.0, CONCRETE, 8, r2=38.0, rot=(0, 0, 22.5), alpha=MAT_CONCRETE)
    b.cyl((0, 0, 4.5), 33.0, 8.5, CONCRETE, 14, alpha=MAT_CONCRETE)
    b.box((0, 42.0, 1.5), (7.0, 6.0, 1.5), CONCRETE_D, alpha=MAT_CONCRETE)
    if b.mid:
        b.cyl((0, 0, 12.4), 34.0, 0.8, CONCRETE_D, 14, alpha=MAT_CONCRETE)
        for k, x, y, yaw in around(8, 37.0, math.pi / 8.0):
            if k not in (0, 7):
                b.box((x, y, 6.7), (5.0, 3.0, 2.2), CONCRETE, (0, 0, yaw), 0.7, alpha=MAT_CONCRETE)
        b.box((-32, 22, 7.5), (8.0, 5.0, 3.0), CONCRETE_D, (0, 0, 35), alpha=MAT_CONCRETE)
        door(b, (0, 36.2, 3.4), 7.6, 2.8, 0)
    if b.fine:
        b.box((0, 0, 14.2), (10.0, 0.3, 0.3), YELLOW)

    if v == 2:
        b.cyl((0, 0, 13.0), 31.0, 0.6, STEEL, 14)
        b.cyl((0, 0, 13.6), 22.0, 0.3, BLACK, 10)
        b.box((-10, 6, 16.5), (10.0, 7.0, 0.5), RUST, (18, -12, 25))
        b.box((12, -10, 17.0), (2.0, 9.0, 4.0), HULL, (0, 8, -15))
        b.box((-14, -12, 15.5), (1.5, 6.0, 2.5), HULL, (0, -6, 30))
        if b.mid:
            b.beam((4, 10, 14), (22, 30, 20), 1.2, IRON, 4)
            b.rock((20, 4, 14.5), 4.0, CONCRETE_D, 31, (1.3, 1.0, 0.5), alpha=MAT_CONCRETE)
            b.rock((-4, -18, 14.5), 3.0, RUST, 32, (1.2, 1.0, 0.6))
        return

    b.cyl((0, 0, 13.0), 31.0, 1.0, STEEL, 14)
    b.box((0, -2.0, 21.0), (13.0, 19.0, 7.0), HULL, taper=0.86, bevel=0.35)
    b.box((0, -24.0, 19.0), (9.0, 5.0, 5.0), PANEL_D, bevel=0.2)
    for side in (-1, 1):
        b.box((side * 15.0, 2.0, 19.0), (2.5, 12.0, 5.0), PANEL_D, taper=0.9, bevel=0.15)
    if b.mid:
        b.box((0, -4.0, 28.4), (8.0, 10.0, 0.5), PANEL_D)
        b.box((6.0, -10.0, 30.0), (1.6, 1.6, 1.4), STEEL)
        b.beam((-7.0, -12.0, 28.0), (-7.0, -12.0, 40.0), 0.25, IRON, 4)

    e = math.radians(6.0)
    o, ax, up = Vector((0, 14, 22)), Vector((0, math.cos(e), math.sin(e))), Vector((0, -math.sin(e), math.cos(e)))

    def part(s, u, half, col):
        b.box(o + ax * s + up * u, half, col, (6, 0, 0))

    long_len = 190.0 if v == 0 else 46.0
    for u in (-2.2, 2.2):
        part(long_len * 0.5, u, (2.2, long_len * 0.5, 1.1), IRON)
    part(long_len * 0.5, 0.0, (0.9, long_len * 0.5 - 1.0, 1.2), BLACK)
    part(30.0 if v == 0 else 16.0, -5.0, (4.5, 26.0 if v == 0 else 14.0, 2.0), PANEL_D)
    if b.mid:
        for k in range(int(long_len // 24)):
            part(12.0 + k * 24.0, 0.0, (3.4, 1.5, 4.2), STEEL)
    if v == 0:
        part(189.0, 0.0, (3.6, 3.0, 4.4), STEEL)
        return
    b.box((18, 120, 2.2), (2.2, 60.0, 1.1), IRON, (0, 0, -12))
    b.box((23, 121, 1.2), (2.2, 57.0, 1.1), IRON, (0, 0, -9))
    if b.mid:
        for k in range(4):
            b.box((8 + k * 6.5, 75 + k * 30, 2.2), (4.6, 1.5, 2.2), STEEL, (0, 0, -11))


def capacitor(b: KitMesh, v: int):
    """58m high-voltage relay mast: v=0 standing with ceramic insulators & corona ball, v=1 toppled."""
    b.box((0, 0, 0.6), (5.2, 5.2, 1.4), CONCRETE_D, alpha=MAT_CONCRETE)
    b.box((0, 0, 2.5), (3.5, 3.5, 0.6), CONCRETE, alpha=MAT_CONCRETE)
    if v == 1:
        lattice(b, (2, 1, 2.6), (50, 20, 1.6), 4.5, 1.6, IRON, 7)
        if b.mid:
            for k in range(3):
                b.cyl((30 + 7 * k, 14 + 3 * k - 5 * (k % 2), 0.2), 3.4, 0.8, PANEL_D, 8, rot=(8 * k, 14, 0))
        if b.fine:
            b.box((40, 16, 0.8), (1.2, 1.2, 0.6), PANEL_D)
        return
    lattice(b, (0, 0, 3.1), (0, 0, 46.0), 4.5, 1.6, IRON, 7)
    b.cyl((0, 0, 46.0), 0.9, 10.0, IRON, 8, r2=0.45)
    for k in range(3 if b.mid else 1):
        b.cyl((0, 0, 47.0 + 2.6 * k), 3.6 - 0.7 * k, 0.8, PANEL_D, 10)
    if b.mid:
        b.ball((0, 0, 56.6), 1.35, STEEL, 10)
        for z in (18.0, 32.0):
            b.box((0, 0, z), (5.5, 0.3, 0.3), PANEL_D)
            for side in (-1, 1):
                b.cyl((side * 5.2, 0, z - 2.4), 0.48, 2.2, WHITE, 6)
    if b.fine:
        b.box((0, 0, 30.0), (0.3, 5.0, 0.3), PANEL_D)
        b.decal((0, 3.52, 2.4), (0.9, 0.6), (-90, 0, 0), (1, 1))


def station_hub(b: KitMesh, v: int):
    """Polaris Station core: raised insulated command dome (88m across) on heavy stilts with airlock ramp."""
    b.cyl((0, 0, 9.0), 44.0, 2.6, PANEL_D, 8, rot=(0, 0, 22.5))
    b.cyl((0, 0, 11.6), 42.0, 0.8, PANEL, 8, rot=(0, 0, 22.5))
    for k, x, y, yaw in around(8 if b.mid else 4, 36.0, math.pi / 8.0 if b.mid else math.pi / 4.0):
        b.cyl((x, y, -1.0), 1.6, 10.0, IRON, 6)
        if b.fine:
            b.box((x, y, 0.1), (2.8, 2.8, 0.5), CONCRETE_D, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 12.4), 28.0, 3.0, PANEL, 16)
    b.ball((0, 0, 15.4), 27.5, WHITE, 16, (1, 1, 0.55), dome=True, alpha=MAT_CONCRETE)
    if b.mid:
        b.cyl((0, 0, 13.3), 28.2, 1.3, GLASS, 16, caps=False, alpha=MAT_GLASS)
        b.box((0, 34.0, 14.6), (5.0, 7.0, 2.2), PANEL, bevel=0.1)
        door(b, (0, 41.05, 14.2), 3.0, 3.4, 0)
        b.box((0, 50.0, 6.0), (2.6, 10.0, 0.4), IRON, (-37, 0, 0))
        for side in (-1, 1):
            b.box((side * 38.0, 0, 14.6), (8.0, 3.0, 2.2), PANEL)
        b.cyl((0, 0, 30.0), 3.0, 1.5, PANEL_D, 8)
        b.beam((0, 0, 31.0), (0, 0, 50.0), 0.35, IRON, 4)
    if b.fine:
        b.cyl((-20, -26, 12.4), 3.0, 3.5, ORANGE, 8)
        b.box((22, -26, 14.0), (4.0, 3.0, 1.6), ORANGE, bevel=0.1)
        b.cyl((16, 26, 12.4), 2.2, 2.6, WHITE, 8, r2=0.4)
        b.decal((0, 41.15, 15.6), (1.2, 1.2), (-90, 0, 0), (1, 0))


def station_module(b: KitMesh, v: int):
    """Raised polar research module (40m long) on insulated steel legs: v=0 lab, v=1 habitat, v=2 plant."""
    band = (RED, BLUE, ORANGE)[v]
    b.box((0, 0, 9.0), (20.0, 6.0, 4.0), WHITE, bevel=0.2, alpha=MAT_CONCRETE)
    for x in (-15.0, -5.0, 5.0, 15.0) if b.mid else (-15.0, 15.0):
        for y in (-4.5, 4.5):
            b.box((x, y, 2.2), (0.6, 0.6, 3.2), IRON)
        if b.mid:
            b.box((x, 0, 4.7), (0.5, 5.0, 0.3), IRON)
    if b.mid:
        b.box((0, 0, 7.4), (20.15, 6.15, 0.5), band)
        b.box((0, 0, 13.2), (19.0, 5.0, 0.25), PANEL_D)
        for side in (-1, 1):
            b.box((side * 21.0, 0, 9.0), (1.0, 2.2, 2.4), PANEL)
        for side in (-1, 1):
            b.box((0, side * 6.04, 10.2), (16.0, 0.08, 0.75), GLASS, alpha=MAT_GLASS)
        b.box((13.0, 8.5, 3.3), (1.4, 3.0, 0.3), IRON, (-38, 0, 0))
    if b.fine:
        for side in (-1, 1):
            for k in (-6.0, 6.0):
                window(b, (k, side * 6.05, 10.2), 2.8, 1.4, yaw=0 if side > 0 else 180, sill=False)
        b.decal((16.0, 6.12, 10.2), (1.0, 0.8), (-90, 0, 0), (1, 0))
    if v == 0:
        b.cyl((-10, 0, 13.3), 2.4, 2.0, WHITE, 8, r2=0.6)
        if b.mid:
            b.box((8, 0, 14.2), (3.0, 2.0, 0.9), PANEL)
            b.beam((14, 2, 13.3), (14, 2, 21.0), 0.12, IRON, 3)
    elif v == 1:
        b.box((-8, 0, 14.4), (6.0, 3.0, 1.1), PANEL)
        if b.mid:
            b.ball((10, 0, 13.3), 2.6, WHITE, 8, dome=True)
    else:
        b.cyl((-9, 0, 13.3), 3.6, 5.0, STEEL, 10)
        b.cyl((4, 2, 13.3), 2.2, 3.5, STEEL, 8)
        b.cyl((13, -2, 13.3), 0.9, 9.0, IRON, 6)
        if b.mid:
            b.beam((-9, 0, 17.0), (4, 2, 16.0), 0.4, PANEL_D, 4)


def drill_rig(b: KitMesh, v: int):
    """38m polar/desert drilling derrick on raised steel substructure with winch house & pipe rack."""
    for x in (-4.0, 4.0):
        for y in (-4.0, 4.0):
            b.box((x, y, 2.8), (0.42, 0.42, 3.4), IRON)
    b.box((0, 0, 6.2), (5.2, 5.2, 0.35), PANEL_D)
    lattice(b, (0, 0, 6.5), (0, 0, 35.0), 7.0, 2.1, IRON, 7)
    b.box((0, 0, 36.0), (1.9, 1.9, 1.0), ORANGE, bevel=0.1)
    b.box((8.5, 0, 2.6), (4.0, 3.0, 2.8), ORANGE, bevel=0.1)
    if b.mid:
        b.gable_roof((8.5, 0, 5.3), (4.2, 3.2, 0.9), PANEL_D, ridge_axis='x')
        b.beam((0, 0, 0), (0, 0, 35.0), 0.25, STEEL, 4)
        b.beam((5, 0, 5.0), (0.6, 0, 35.4), 0.06, BLACK, 3)
        b.box((0, -8.5, 3.3), (1.2, 4.0, 0.25), IRON, (38, 0, 0))
        b.box((-9, 0, 0.5), (1.6, 8.0, 0.25), IRON)
        for k in range(4):
            b.beam((-10.2 + 0.8 * k, -8.0, 1.0), (-10.2 + 0.8 * k, 8.0, 1.0), 0.26, STEEL, 4)
        b.box((0, 0, 20.0), (2.6, 2.6, 0.16), PANEL_D)
    if b.fine:
        b.cyl((7, -8, -0.2), 2.0, 3.2, WHITE, 8)
        door(b, (4.48, 0, 2.2), 1.8, 2.8, -90)
        railing(b, (-4.2, -8.0, 6.5), (4.2, -8.0, 6.5), 0.9, 4)


def oil_rig(b: KitMesh, v: int):
    """Offshore production platform (70m deck, legs -40m underwater, flare boom, helideck, derrick, crane)."""
    legs = [(x, y) for x in (-24.0, 24.0) for y in (-24.0, 24.0)]
    for x, y in legs:
        b.cyl((x, y, -40.0), 3.0, 71.0, IRON, 8)
    b.box((0, 0, 32.5), (30.0, 30.0, 1.5), PANEL_D)
    b.box((0, 0, 39.5), (33.0, 33.0, 1.0), PANEL_D)
    b.box((-18, -16, 48.0), (11.0, 12.0, 7.5), WHITE, bevel=0.2, alpha=MAT_CONCRETE)
    b.box((16, 10, 45.0), (12.0, 16.0, 4.5), STEEL, bevel=0.15)
    b.cyl((-36, 26, 47.0), 12.0, 1.0, DARK, 8, rot=(0, 0, 22.5))
    lattice(b, (12, -18, 40.5), (12, -18, 84.0), 11.0, 3.0, IRON, 6)
    b.box((12, -18, 42.5), (7.0, 7.0, 2.0), PANEL_D)
    if b.mid:
        for i in range(4):
            (x0, y0), (x1, y1) = legs[(0, 1, 3, 2)[i]], legs[(1, 3, 2, 0)[i]]
            b.beam((x0, y0, 2.0), (x1, y1, 30.0), 1.0, IRON, 4)
            b.beam((x1, y1, 2.0), (x0, y0, 30.0), 1.0, IRON, 4)
        b.box((0, 0, 36.0), (27.0, 27.0, 2.0), IRON)
        b.box((12, -18, 85.0), (2.4, 2.4, 1.0), PANEL_D)
        b.beam((-36, 26, 40.0), (-36, 26, 47.0), 1.5, IRON, 4)
        lattice(b, (30, 30, 41.0), (62, 46, 60.0), 2.4, 1.4, RUST, 6)
        b.cyl((-6, -30, 40.5), 2.2, 8.0, YELLOW, 8)
        b.box((-6, -30, 50.0), (2.4, 3.0, 1.6), YELLOW)
        lattice(b, (-6, -28, 50.0), (-26, -54, 64.0), 1.8, 1.0, YELLOW, 5)
        b.box((-18, -3.9, 51.0), (9.0, 0.12, 0.85), GLASS, alpha=MAT_GLASS)
        b.box((-6.9, -16, 51.0), (0.12, 10.0, 0.85), GLASS, alpha=MAT_GLASS)
        b.cyl((20, 2, 49.5), 4.0, 6.0, WHITE, 8)
        b.cyl((10, 14, 49.5), 3.0, 4.0, WHITE, 8)
    if b.fine:
        for y in (-22.0, -12.0):
            b.box((-30.4, y, 44.0), (1.4, 4.0, 1.4), ORANGE, bevel=0.1)
        b.beam((4, 22, 50.0), (28, 22, 50.0), 0.6, STEEL, 4)
        for x, y in legs:
            b.cyl((x, y, -1.0), 3.6, 4.0, RUST, 8)
        railing(b, (-33, -33, 40.5), (33, -33, 40.5), 1.0, 6)
        railing(b, (33, -33, 40.5), (33, 33, 40.5), 1.0, 6)
        pipe_run(b, [(-24, -10, 40.5), (-24, 18, 40.5), (-16, 18, 40.5)], 0.18, IRON, 2)


def castle(b: KitMesh, v: int):
    """Stone fortress / Saharan ksar on rocky crag (90m across): v=0 intact, v=1 breached ruin."""
    b.cyl((0, 0, -4.0), 58.0, 14.0, SAND_D, 8, r2=50.5, rot=(0, 0, 0.0), alpha=MAT_ROCK)
    if b.mid:
        for k in range(4):
            a = 0.6 + k * 1.7
            b.rock((44 * math.sin(a), 44 * math.cos(a), 1.5), 9.0 + 3 * (k % 2), SAND_D, 80 + k, (1.3, 1.0, 0.7), alpha=MAT_ROCK)
    for k, x, y, yaw in around(4, 30.0):
        tall = 9.0 if v == 0 else (3.0, 5.0, 0.0, 2.5)[k]
        if tall:
            b.box((x, y, 10.0 + tall * 0.5), (30.0, 1.8, tall * 0.5), STONE, (0, 0, yaw), alpha=MAT_ROCK)
        if v == 0 and b.fine:
            a = math.radians(-yaw)
            for t in (-21.0, -10.5, 10.5, 21.0):
                b.box((x + t * math.cos(a), y - t * math.sin(a), 19.7), (2.5, 1.8, 0.7), STONE, (0, 0, yaw), alpha=MAT_ROCK)
    for k, x, y, yaw in around(4, 42.4, math.pi / 4.0):
        tall = 16.0 if v == 0 else (12.0, 5.0, 14.0, 8.0)[k]
        b.box((x, y, 10.0 + tall * 0.5), (5.0, 5.0, tall * 0.5), STONE, taper=0.92, alpha=MAT_ROCK)
        if v == 0 and b.mid:
            b.box((x, y, 26.6), (5.4, 5.4, 0.8), STONE_D, alpha=MAT_ROCK)
    b.box((0, 31.0, 15.5 - 2 * v), (6.0, 4.0, 5.5 - 2 * v), STONE, alpha=MAT_ROCK)
    keep = (13.0, 6.0)[v]
    b.box((0, -8.0, 10.0 + keep), (9.0, 9.0, keep), STONE, taper=0.94, alpha=MAT_ROCK)
    if v == 0:
        b.box((0, -8.0, 36.8), (9.4, 9.4, 0.9), STONE_D, alpha=MAT_ROCK)
        b.box((5, -13.0, 41.5), (3.0, 3.0, 4.0), STONE, alpha=MAT_ROCK)
        b.box((-16, 10.0, 14.0), (7.0, 10.0, 4.0), STONE, alpha=MAT_ROCK)
        b.gable_roof((-16, 10.0, 18.0), (7.2, 10.2, 3.0), TILE, ridge_axis='y', overhang=0.35)
    if b.mid:
        b.box((0, 35.05, 13.0 - v), (2.5, 0.12, 3.0 - v), BLACK)
        b.box((0, 43.0, 6.0), (3.0, 9.0, 0.5), STONE_D, (-27, 0, 0), alpha=MAT_ROCK)
        if v == 1:
            b.rock((26, 14, 10.5), 5.0, STONE, 3, (1.4, 1.0, 0.5), alpha=MAT_ROCK)
            b.rock((-20, -24, 10.5), 4.0, STONE, 4, (1.2, 1.0, 0.5), alpha=MAT_ROCK)
            b.box((7, -3, 19.0), (1.5, 5.0, 4.0), STONE, (0, 12, 0), alpha=MAT_ROCK)
    if b.fine and v == 0:
        b.beam((5, -13, 45.5), (5, -13, 53.0), 0.15, IRON, 3)
        b.box((6.6, -13, 51.5), (1.6, 0.05, 1.0), RED)


def ruins(b: KitMesh, v: int):
    """3 ancient stone ruins: v=0 temple colonnade, v=1 broken aqueduct arches, v=2 round watchtower stump."""
    if v == 0:
        b.box((0, 0, 0.2), (24.0, 14.0, 0.8), STONE_D, alpha=MAT_ROCK)
        b.box((0, 0, 1.5), (22.0, 12.0, 0.5), STONE, alpha=MAT_ROCK)
        for k in range(12):
            tall = (11, 11, 4, 11, 7, 11, 11, 2, 11, 11, 5, 11)[k]
            x, y = (k % 6 - 2.5) * 7.4, (k // 6 - 0.5) * 16.0
            if not b.mid:
                if tall == 11:
                    b.box((x, y, 2.0 + tall * 0.5), (1.0, 1.0, tall * 0.5), STONE, alpha=MAT_ROCK)
                continue
            b.cyl((x, y, 2.0), 1.15, tall, STONE, 8, r2=0.98, alpha=MAT_ROCK)
            if tall == 11:
                b.box((x, y, 13.3), (1.5, 1.5, 0.35), STONE, alpha=MAT_ROCK)
        b.box((-14.8, -8.0, 14.4), (5.6, 1.4, 0.8), STONE, alpha=MAT_ROCK)
        b.box((11.1, 8.0, 14.4), (9.3, 1.4, 0.8), STONE, alpha=MAT_ROCK)
        if b.fine:
            b.cyl((-6, 3, 2.9), 1.1, 5.0, STONE, 8, rot=(90, 0, 25), alpha=MAT_ROCK)
            b.cyl((9, -2, 2.9), 1.1, 3.0, STONE, 8, rot=(90, 0, -50), alpha=MAT_ROCK)
            rubble(b, (0, 0, 0.3), 10.0, 61, 4, col=STONE_D)
        return
    if v == 1:
        for k, tall in enumerate((9, 9, 5, 9, 9, 3)):
            b.box((k * 7.0 - 17.5, 0, tall * 0.5 - 0.3), (1.4, 1.6, tall * 0.5 + 0.3), STONE, alpha=MAT_ROCK)
        for x in (-14.0, 7.0):
            b.box((x, 0, 9.8), (5.0, 1.6, 0.8), STONE, alpha=MAT_ROCK)
            if b.mid:
                for side in (-1, 1):
                    b.box((x + side * 1.7, 0, 8.2), (1.2, 1.5, 1.0), STONE, (0, side * 40, 0), alpha=MAT_ROCK)
        if b.mid:
            b.box((-14.0, 0, 11.4), (3.0, 1.4, 0.8), STONE, alpha=MAT_ROCK)
            b.rock((-2, 3, 0.8), 2.2, STONE_D, 5, (1.3, 1.0, 0.6), alpha=MAT_ROCK)
            b.box((1, -3, 0.7), (2.4, 1.0, 0.7), STONE, (0, 5, 30), alpha=MAT_ROCK)
        return
    b.cyl((0, 0, -0.5), 7.5, 1.7, STONE_D, 10, alpha=MAT_ROCK)
    b.cyl((0, 0, 1.2), 7.0, 8.0, STONE, 10, r2=6.5, alpha=MAT_ROCK)
    b.cyl((0, 0, 9.2), 5.0, 0.2, BLACK, 10)
    for k, x, y, yaw in around(10, 5.9):
        tall = (3.0, 2.2, 0.0, 0.0, 1.0, 2.6, 4.0, 0.0, 0.8, 1.6)[k]
        if tall and (b.mid or tall > 2.0):
            b.box((x, y, 9.2 + tall * 0.5), (2.0, 0.8, tall * 0.5), STONE, (0, 0, yaw), alpha=MAT_ROCK)
    if b.mid:
        b.box((0, 7.0, 2.6), (1.0, 0.3, 1.5), BLACK)
        b.rock((8, -7, 0.7), 2.0, STONE_D, 9, (1.3, 1.0, 0.6), alpha=MAT_ROCK)


def chapel(b: KitMesh, v: int):
    """Town religious landmark: v=0 coastal whitewashed chapel with belfry, v=1 sandstone mosque with dome & minaret."""
    if v == 0:
        b.box((0, 0, 3.8), (5.0, 11.0, 4.4), WHITE, alpha=MAT_CONCRETE)
        b.gable_roof((0, 0, 8.2), (5.2, 11.2, 3.4), TILE, ridge_axis='y', overhang=0.4)
        b.cyl((0, -11.0, -0.4), 3.6, 6.4, WHITE, 8, alpha=MAT_CONCRETE)
        b.cyl((0, -11.0, 6.0), 3.9, 2.1, TILE, 8, r2=0.3)
        b.box((0, 13.6, 7.8), (2.9, 2.9, 8.4), WHITE, alpha=MAT_CONCRETE)
        b.box((0, 13.6, 16.3), (3.3, 3.3, 0.3), PANEL)
        b.box((0, 13.6, 18.4), (3.3, 3.3, 1.8), TILE, taper=0.05)
        if b.mid:
            for k, x, y, yaw in around(4, 2.92):
                b.box((x, 13.6 + y, 13.2), (0.9, 0.08, 1.5), BLACK, (0, 0, yaw))
            b.box((0, 16.56, 2.0), (1.1, 0.1, 2.0), WOOD)
            for k in range(-2, 3):
                for side in (-1, 1):
                    window(b, (side * 5.02, k * 3.8, 4.8), 1.1, 2.8, yaw=90 if side > 0 else -90, sill=False)
            b.box((0, 17.5, 0.1), (3.5, 1.2, 0.3), CONCRETE_D, alpha=MAT_CONCRETE)
        if b.fine:
            b.beam((0, 13.6, 20.0), (0, 13.6, 23.0), 0.09, IRON, 3)
            b.box((0, 13.6, 22.0), (0.8, 0.09, 0.09), IRON)
            for side in (-1, 1):
                for y in (-7.6, 0.0, 7.6):
                    b.box((side * 5.5, y + 1.9, 2.6), (0.5, 0.5, 2.6), WHITE, taper=0.6, alpha=MAT_CONCRETE)
        return

    stone = (196, 184, 162)
    b.box((0, 0, 4.6), (10.0, 10.0, 5.2), stone, alpha=MAT_CONCRETE)
    b.box((0, 0, 9.9), (10.4, 10.4, 0.3), SANDSTONE, alpha=MAT_ROCK)
    b.cyl((0, 0, 10.2), 7.0, 2.2, stone, 12, alpha=MAT_CONCRETE)
    b.ball((0, 0, 12.4), 6.8, LEAD, 12, (1, 1, 1.05), dome=True)
    b.cyl((13.0, 9.0, -0.4), 1.9, 19.4, stone, 8, r2=1.6, alpha=MAT_CONCRETE)
    b.cyl((13.0, 9.0, 19.0), 2.6, 1.0, SANDSTONE, 8, alpha=MAT_ROCK)
    b.cyl((13.0, 9.0, 20.0), 1.4, 5.0, stone, 8, alpha=MAT_CONCRETE)
    b.cyl((13.0, 9.0, 25.0), 1.7, 4.6, LEAD, 8, r2=0.1)
    b.box((0, 11.5, 3.8), (3.4, 1.5, 3.8), stone, alpha=MAT_CONCRETE)
    if b.mid:
        b.box((0, 13.05, 2.8), (1.7, 0.1, 2.8), BLACK)
        for k, x, y, yaw in around(4, 10.9, math.pi / 4.0):
            b.ball((x, y, 10.2), 2.3, LEAD, 8, dome=True)
        for k in (-1, 0, 1):
            for side in (-1, 1):
                window(b, (side * 10.02, k * 5.5, 5.4), 1.5, 3.2, yaw=90 if side > 0 else -90, sill=False)
        b.box((0, 18.0, 0.1), (10.0, 5.0, 0.3), CONCRETE_D, alpha=MAT_CONCRETE)
    if b.fine:
        b.beam((0, 0, 19.4), (0, 0, 21.8), 0.10, IRON, 3)
        for k, x, y, yaw in around(8, 7.02):
            window(b, (x, y, 11.3), 1.1, 1.3, yaw=yaw, sill=False)


KINDS = (
    ("helios_core", helios_core, 1, 1, "l", "m"),
    ("railgun", railgun, 3, 1, "l", "m"),
    ("capacitor", capacitor, 2, 1, "l", "m"),
    ("station_hub", station_hub, 1, 1, "l", "m"),
    ("station_module", station_module, 3, 1, "l", "m"),
    ("drill_rig", drill_rig, 1, 1, "l", "m"),
    ("oil_rig", oil_rig, 1, 1, "l", "m"),
    ("castle", castle, 2, 1, "l", "m"),
    ("ruins", ruins, 3, 1, "l", "m"),
    ("chapel", chapel, 2, 1, "l", "m"),
)
