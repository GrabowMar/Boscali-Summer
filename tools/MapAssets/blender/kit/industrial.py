"""Industrial, port, maritime, and infrastructure scenery kinds (15 kinds, 28 shapes)."""

import math

from mathutils import Vector

from .builder import KitMesh, around, door, ladder, lattice, pipe_run, railing, vent, window
from .palette import (
    BLACK,
    BLUE,
    CONCRETE,
    CONCRETE_D,
    DARK,
    GLASS,
    GREEN,
    HULL,
    HULL_D,
    IRON,
    LAMP_GLOW,
    MAT_CONCRETE,
    MAT_GLASS,
    MAT_METAL,
    MAT_ROCK,
    NAVY_BLUE,
    OLIVE,
    ORANGE,
    PANEL,
    PANEL_D,
    RED,
    RUST,
    RUST_D,
    STEEL,
    STONE,
    TILE,
    WHITE,
    WOOD,
    YELLOW,
    mul_rgb,
)


def crane(b: KitMesh, v: int):
    """48m harbour gantry crane: bogie rails, portal legs, boom over water (+Y), glass cab & suspended container."""
    for x in (-8.0, 8.0):
        for y in (-7.0, 7.0):
            b.box((x, y, 15.5), (0.9, 0.9, 14.5), YELLOW)
        b.box((x, 0, 0.5), (1.2, 9.5, 0.7), IRON)
    b.box((0, 0, 31.0), (9.2, 8.0, 1.2), YELLOW)
    b.box((0, -5.0, 35.2), (4.5, 5.0, 3.0), PANEL, bevel=0.15)
    b.box((0, -13.0, 31.0), (5.0, 3.0, 2.0), DARK)
    lattice(b, (0, -4, 33.2), (0, 42, 33.2), 3.0, 3.0, YELLOW, 9)
    lattice(b, (0, 2, 32.0), (0, 2, 47.0), 4.0, 1.0, YELLOW, 4)
    b.box((0, 20.0, 30.2), (1.6, 2.0, 1.4), WHITE, bevel=0.08)
    if b.mid:
        b.beam((0, 2, 47.0), (0, 40, 35.0), 0.22, IRON, 4)
        b.beam((0, 2, 47.0), (0, -13, 33.0), 0.22, IRON, 4)
        for y in (-7.0, 7.0):
            b.beam((-8, y, 2), (8, y, 14), 0.30, YELLOW, 3)
            b.beam((8, y, 2), (-8, y, 14), 0.30, YELLOW, 3)
            b.box((0, y, 14.5), (8.0, 0.5, 0.5), YELLOW)
        b.box((0, 22.02, 30.4), (1.3, 0.1, 0.75), GLASS, alpha=MAT_GLASS)
        b.box((4.52, -5.0, 35.6), (0.1, 3.4, 0.9), GLASS, alpha=MAT_GLASS)
        b.box((0, 30.0, 31.4), (1.8, 1.6, 0.5), IRON)
        for x in (-1.2, 1.2):
            b.beam((x, 30, 31), (x, 30, 14), 0.06, IRON, 3)
        b.box((0, 30.0, 13.6), (1.3, 6.2, 0.4), YELLOW)
        b.box((0, 30.0, 12.0), (1.22, 6.1, 1.3), NAVY_BLUE)
    if b.fine:
        railing(b, (0, -3, 33.2), (0, 42, 33.2), 1.0, 9)
        ladder(b, (8.9, -7, 1.2), 29.8, 90, rungs=16)


def containers(b: KitMesh, v: int):
    """40ft shipping container stacks: v=0 port block, v=1 depot row, v=2 scattered."""
    boxes = {
        0: [(x, 0, z, 0) for x in range(4) for z in range((3, 3, 2, 1)[x])]
           + [(x, 1.04, z, 0) for x in range(3) for z in range((2, 1, 2)[x])],
        1: [(x, 0, z, 0) for x in range(6) for z in range(2) if z == 0 or x % 3],
        2: [(0, 0, 0, 0), (1, 0, 0, 0), (0.1, 0.02, 1, 4), (2.6, 0.5, 0, 24), (-1.6, 0.8, 0, -12)],
    }[v]
    paints = (RED, NAVY_BLUE, OLIVE, PANEL, RUST, (150, 118, 66), STEEL)
    for k, (x, y, z, yaw) in enumerate(boxes):
        c, col = (x * 2.6, y * 12.4, 1.3 + z * 2.6), paints[(k * 3 + v) % len(paints)]
        b.box(c, (1.22, 6.1, 1.3), col, (0, 0, yaw))
        if b.fine and yaw == 0 and y == 0:
            b.box((c[0], c[1] - 6.12, c[2]), (1.1, 0.03, 1.15), mul_rgb(col, 0.78))
            for dx in (-0.45, 0.45):
                b.box((c[0] + dx, c[1] - 6.17, c[2]), (0.04, 0.03, 1.1), STEEL)
        if b.fine and k == 0:
            b.decal((c[0] + 1.24, c[1] - 1.0, c[2]), (0.55, 0.45), (0, 90, 0), (1, 0))


def warehouse(b: KitMesh, v: int):
    """Industrial depot shed: v=0 44m warehouse, v=1 60m warehouse with side lean-to & clerestory skylights."""
    long_half = 22.0 if v == 0 else 30.0
    roof_col = NAVY_BLUE if v == 0 else RUST
    b.box((0, 0, 0.1), (12.6, long_half + 1.5, 0.5), CONCRETE_D, alpha=MAT_CONCRETE)
    b.box((0, 0, 4.3), (11.0, long_half, 4.0), PANEL)
    b.gable_roof((0, 0, 8.3), (11.2, long_half + 0.3, 3.1), roof_col, ridge_axis='y', overhang=0.55)
    if v == 1:
        b.box((-14.0, 6.0, 2.5), (3.0, 14.0, 2.4), PANEL_D)
        b.box((-14.2, 6.0, 5.0), (3.4, 14.4, 0.2), roof_col, (0, -9, 0))
    if b.mid:
        b.box((0, 0, 0.9), (11.08, long_half + 0.08, 0.6), CONCRETE, alpha=MAT_CONCRETE)
        for k in (-1, 0, 1):
            door(b, (11.04, k * long_half * 0.58, 2.6), 4.6, 3.8, yaw=90, roller=True)
        door(b, (0, long_half + 0.04, 2.1), 3.0, 3.8, yaw=0)
        vent(b, (0, 0, 11.45), (1.4, 1.4, 0.9), yaw=0, louvres=2)
    if b.fine:
        for k in ((-1, 1) if v == 1 else (-1,)):
            window(b, (11.04, k * long_half * 0.32, 6.5), 4.2, 1.2, yaw=90, sill=False)
        b.decal((11.04, long_half * 0.32, 4.5), (0.9, 0.9), (0, 90, 0), (1, 0))
        b.box((13.4, -long_half * 0.3, 0.9), (1.0, 2.0, 0.6), BLUE)
        b.box((7.0, long_half + 2.4, 1.0), (1.2, 1.2, 0.8), WOOD)


def silo(b: KitMesh, v: int):
    """v=0 four-bin grain silo complex with elevator leg & catwalk; v=1 twin fuel tanks inside concrete bund."""
    if v == 0:
        b.box((-3.0, 0, 0.1), (20.2, 6.2, 0.45), CONCRETE_D, alpha=MAT_CONCRETE)
        for k in range(4):
            x = k * 8.5 - 12.75
            b.cyl((x, 0, 0.5), 4.0, 23.0, STEEL, 12)
            b.cyl((x, 0, 23.5), 4.1, 2.6, PANEL_D, 12, r2=0.7)
            if b.fine:
                for z in (8.0, 16.0):
                    b.cyl((x, 0, z), 4.02, 0.3, PANEL_D, 12, caps=False)
        b.box((-19.5, 0, 16.0), (2.0, 2.0, 16.0), PANEL_D)
        b.box((-19.5, 0, 33.0), (2.6, 2.6, 1.6), PANEL)
        b.box((-2.0, 0, 27.6), (17.0, 1.2, 1.0), PANEL_D)
        if b.mid:
            b.beam((-19.5, 2, 30.0), (-19.5, 12, 2.0), 0.7, PANEL, 4)
            b.box((-19.5, 12, 2.0), (3.0, 3.0, 2.0), PANEL)
            b.gable_roof((-19.5, 12, 4.0), (3.1, 3.1, 1.1), TILE, ridge_axis='x', overhang=0.25)
            for k in range(4):
                b.beam((k * 8.5 - 12.75, 0, 26.0), (k * 8.5 - 12.75, 0, 27.0), 0.5, PANEL_D, 4)
        if b.fine:
            ladder(b, (16.75, 0, 0.5), 23.0, 90, rungs=12)
            railing(b, (-18, 0, 28.6), (14, 0, 28.6), 0.8, 8)
            b.decal((-19.5, 2.04, 20.0), (1.0, 1.0), (-90, 0, 0), (3, 0))
        return

    for x, y, hx, hy in ((0, -9, 15, 0.4), (0, 10, 15, 0.4), (-15, 0.5, 0.4, 9.9), (15, 0.5, 0.4, 9.9)):
        b.box((x, y, 0.6), (hx, hy, 0.8), CONCRETE_D, alpha=MAT_CONCRETE)
    b.box((0, 0.5, 0.05), (15.0, 9.5, 0.25), CONCRETE, alpha=MAT_CONCRETE)
    for x, y, r, tall in ((-7.0, 0.0, 6.0, 8.0), (7.0, 1.0, 5.0, 10.0)):
        b.cyl((x, y, 0.2), r, tall, WHITE, 14)
        b.cyl((x, y, tall + 0.2), r, 0.9, PANEL, 14, r2=0.5)
        if b.mid:
            b.cyl((x, y, tall - 1.4), r + 0.05, 0.9, RED, 14, caps=False)
            b.beam((x + r, y - 1.0, 0.4), (x + r * 0.5, y - r * 0.87, tall), 0.12, IRON, 3)
    if b.mid:
        b.beam((-1, 0, 1.0), (2, 1, 1.0), 0.3, STEEL, 4)
        b.beam((7, -4, 1.0), (7, -11, 1.0), 0.3, STEEL, 4)
        b.box((7, -12.5, 1.3), (1.8, 1.4, 1.3), PANEL_D)
    if b.fine:
        ladder(b, (6.0, 0, 0.2), 8.0, 0, rungs=8)
        b.decal((7.0, 6.02, 5.0), (1.0, 1.0), (-90, 0, 0), (3, 0))


def fuel_tank(b: KitMesh, v: int):
    """v=0 horizontal fuel tank on concrete saddles; v=1 vertical riveted storage tank on plinth."""
    if v == 0:
        b.cyl((-3.4, 0, 1.8), 1.3, 6.8, WHITE, 12, rot=(0, 90, 0))
        b.cyl((-3.4, 0, 1.8), 1.3, 0.65, PANEL, 12, r2=0.75, rot=(0, -90, 0))
        b.cyl((3.4, 0, 1.8), 1.3, 0.65, PANEL, 12, r2=0.75, rot=(0, 90, 0))
        for x in (-2.2, 2.2):
            b.box((x, 0, 0.4), (0.35, 1.25, 0.65), CONCRETE, alpha=MAT_CONCRETE)
        if b.mid:
            b.box((0.8, 0, 3.2), (0.35, 0.35, 0.16), DARK)
            b.box((-0.7, 1.31, 1.8), (0.55, 0.04, 0.28), RED)
        if b.fine:
            b.decal((0.8, 1.31, 1.8), (0.55, 0.45), (-90, 0, 0), (3, 0))
        return

    b.cyl((0, 0, -0.3), 3.25, 0.6, CONCRETE, 12, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 0.3), 3.0, 5.3, WHITE, 12)
    b.cyl((0, 0, 5.6), 3.05, 0.5, PANEL_D, 12)
    b.cyl((0, 0, 6.1), 3.0, 0.9, WHITE, 12, r2=0.4)
    if b.mid:
        b.box((0, 0, 7.0), (0.3, 0.3, 0.22), DARK)
        b.box((0, 3.5, 0.55), (0.2, 0.6, 0.2), RED)
    if b.fine:
        ladder(b, (0, -3.15, 0.3), 5.3, 180, rungs=8)


def water_tower(b: KitMesh, v: int):
    """v=0 26m steel lattice water tower; v=1 34m brutalist concrete mushroom tower."""
    if v == 0:
        feet = [(x, y) for _, x, y, _ in around(6 if b.mid else 4, 7.0)]
        for x, y in feet:
            b.box((x, y, 0.0), (0.65, 0.65, 0.4), CONCRETE_D, alpha=MAT_CONCRETE)
            b.beam((x, y, 0.2), (x * 0.78, y * 0.78, 16.5), 0.28, IRON, 4)
        if b.mid:
            for k, (x, y) in enumerate(feet):
                nx, ny = feet[(k + 1) % len(feet)]
                b.beam((x * 0.89, y * 0.89, 8.2), (nx * 0.89, ny * 0.89, 8.2), 0.14, IRON, 3)
                if b.fine:
                    b.beam((x, y, 0.3), (nx * 0.89, ny * 0.89, 8.2), 0.09, IRON, 3)
        b.cyl((0, 0, 14.5), 1.2, 2.5, WHITE, 12, r2=6.0)
        b.cyl((0, 0, 17.0), 6.0, 6.5, WHITE, 12)
        b.cyl((0, 0, 23.5), 6.3, 2.2, TILE, 12, r2=0.5)
        b.cyl((0, 0, 0), 0.6, 15.0, IRON, 6)
        if b.mid:
            b.cyl((0, 0, 21.0), 6.02, 0.8, RED, 12, caps=False)
            b.cyl((0, 0, 16.6), 6.6, 0.3, IRON, 12)
            b.beam((0, 0, 25.6), (0, 0, 27.6), 0.08, IRON, 3)
        if b.fine:
            ladder(b, (5.46, 0, 0.2), 16.2, 90, rungs=10)
        return

    b.cyl((0, 0, -0.4), 5.0, 1.4, CONCRETE_D, 10, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 1.0), 3.5, 21.0, CONCRETE, 10, r2=2.6, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 22.0), 2.6, 5.0, CONCRETE, 12, r2=9.0, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 27.0), 9.0, 4.0, CONCRETE, 12, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 31.0), 9.0, 1.8, CONCRETE_D, 12, r2=2.0, alpha=MAT_CONCRETE)
    if b.mid:
        b.cyl((0, 0, 28.6), 9.02, 0.7, BLUE, 12, caps=False)
        door(b, (0, 3.4, 2.1), 1.4, 2.2, 0)
        b.cyl((0, 0, 32.8), 1.4, 1.0, CONCRETE_D, 6, alpha=MAT_CONCRETE)
        b.beam((0, 0, 33.8), (0, 0, 37.0), 0.08, IRON, 3)
    if b.fine:
        ladder(b, (2.9, 0, 1.2), 19.8, 90, rungs=12)


def pylon(b: KitMesh, v: int):
    """34m high-voltage steel lattice transmission pylon with ceramic insulators."""
    lattice(b, (0, 0, 0), (0, 0, 20.0), 6.5, 2.4, STEEL, 4)
    lattice(b, (0, 0, 20.0), (0, 0, 34.0), 2.4, 0.5, STEEL, 4)
    for k in range(3):
        z, w = 20.5 + 4.5 * k, 8.5 - 2.0 * k
        for side in (-1, 1):
            if b.mid:
                b.beam((side * 0.8, 0, z + 1.5), (side * w, 0, z), 0.12, STEEL, 3)
                b.beam((side * 1.0, 0, z - 0.3), (side * w, 0, z), 0.12, STEEL, 3)
            else:
                b.beam((0, 0, z + 0.6), (side * w, 0, z), 0.28, STEEL, 3)
            if b.fine:
                b.cyl((side * (w - 0.2), 0, z - 1.7), 0.18, 1.7, GLASS, 5, alpha=MAT_GLASS)
    if b.fine:
        for x in (-3.25, 3.25):
            for y in (-3.25, 3.25):
                b.box((x, y, 0.2), (0.6, 0.6, 0.4), CONCRETE_D, alpha=MAT_CONCRETE)


def wind_turbine(b: KitMesh, v: int):
    """80m tubular wind turbine with 45m tapered blades facing +Y."""
    b.cyl((0, 0, -0.5), 3.4, 1.5, CONCRETE_D, 10, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 1.0), 2.3, 78.5, WHITE, 12, r2=1.3)
    b.box((0, -0.5, 81.0), (1.9, 4.5, 1.9), WHITE, taper=0.9, bevel=0.25)
    b.cyl((0, 4.0, 81.0), 1.7, 3.2, WHITE, 10, r2=0.4, rot=(-90, 0, 0))
    for k in range(3):
        d = 120.0 * k + 20.0
        a = math.radians(d)
        s, c = math.sin(a), math.cos(a)
        b.box((3.5 * s, 5.2, 81.0 + 3.5 * c), (0.9, 0.8, 3.5), WHITE, (0, d, 0), 0.9)
        b.box((26.0 * s, 5.2, 81.0 + 26.0 * c), (1.9, 0.28, 20.0), WHITE, (0, d, 12), 0.22)
    if b.mid:
        door(b, (0, 2.32, 2.0), 1.1, 2.0, 0)
        b.cyl((0, 0, 30.0), 2.0, 0.4, RED, 10, caps=False)


def lighthouse(b: KitMesh, v: int):
    """Coastal lighthouse (24m): red/white banded tower, corbeled gallery, glass lantern & optional keeper house."""
    sides = 10 if v == 0 else 8
    b.cyl((0, 0, -1.0), 4.4, 2.2, STONE, sides, r2=4.1, alpha=MAT_ROCK)
    marks = (1.2, 4.3, 7.4, 10.5, 13.6, 16.8) if v == 0 else (1.2, 6.4, 11.6, 16.8)
    for k in range(len(marks) - 1):
        z0, z1 = marks[k], marks[k + 1]
        r0 = 3.4 + (2.25 - 3.4) * (z0 - 1.2) / 15.6
        r1 = 3.4 + (2.25 - 3.4) * (z1 - 1.2) / 15.6
        b.cyl((0, 0, z0), r0, z1 - z0, RED if k % 2 == 1 else WHITE, sides, r2=r1)
    b.cyl((0, 0, 16.8), 2.25, 0.55, PANEL_D, sides, r2=3.35)
    b.cyl((0, 0, 17.35), 3.25, 0.95, IRON, sides, caps=False)
    b.cyl((0, 0, 17.35), 1.9, 2.9, LAMP_GLOW, sides)
    if b.mid:
        b.cyl((0, 0, 17.35), 2.02, 2.9, GLASS, sides, caps=False, alpha=MAT_GLASS)
    b.cyl((0, 0, 20.25), 2.3, 2.4, RED, sides, r2=0.1)
    b.cyl((0, 0, 22.65), 0.12, 1.3, IRON, 4)
    if v == 1:
        b.box((6.2, 0, 1.3), (3.0, 2.4, 1.3), WHITE, alpha=MAT_CONCRETE)
        b.gable_roof((6.2, 0, 2.6), (3.0, 2.4, 1.4), RED, ridge_axis='x', overhang=0.3)
        if b.mid:
            door(b, (6.0, 2.42, 1.0), 0.9, 1.8, 0)
            window(b, (8.0, 2.42, 1.4), 0.9, 0.9, 0)


def pier(b: KitMesh, v: int):
    """60m coastal wharf: v=0 timber pile pier with bollards & crates; v=1 concrete naval quay with kerbs."""
    timber = (v == 0)
    deck_col = WOOD if timber else CONCRETE
    pile_col = mul_rgb(WOOD, 0.72) if timber else CONCRETE_D
    post_col = mul_rgb(WOOD, 0.58) if timber else YELLOW
    b.box((0, 0, 1.95), (3.0, 30.0, 0.25), deck_col)
    n_bents = 7 if timber else 4
    for n in range(n_bents):
        y = -27.0 + n * (54.0 / (n_bents - 1))
        for x in (-2.5, 2.5):
            b.cyl((x, y, -14.0), 0.32 if timber else 0.44, 16.0, pile_col, 5 if b.mid else 4)
        if not timber:
            b.box((0, y, 1.5), (3.0, 0.6, 0.2), CONCRETE_D, alpha=MAT_CONCRETE)
    if b.mid:
        for y in (-24.0, -8.0, 8.0, 24.0):
            b.box((2.4, y, 2.45), (0.22, 0.22, 0.30), post_col)
        if not timber:
            for x in (-2.85, 2.85):
                b.box((x, 0, 2.32), (0.15, 30.0, 0.13), YELLOW)


def jetty(b: KitMesh, v: int):
    """v=0 compact timber boat jetty; v=1 boathouse on pilings with slipway ramp."""
    if v == 0:
        b.box((0, 0, 1.2), (2.2, 8.0, 0.2), WOOD)
        for y in (-7.0, -3.0, 1.0, 5.0, 8.0):
            for x in (-1.8, 1.8):
                b.cyl((x, y, -2.0), 0.18, 3.2, WOOD, 4)
        if b.mid:
            railing(b, (-2.1, -8.0, 1.4), (-2.1, 8.0, 1.4), 0.8, 6)
            b.box((1.4, 3.0, 1.5), (0.7, 0.9, 0.4), WOOD)
        return
    b.box((0, 0, 1.6), (4.0, 3.0, 1.6), HULL)
    b.gable_roof((0, 0, 3.2), (4.1, 3.1, 1.3), TILE, ridge_axis='x', overhang=0.3)
    b.box((0, 3.1, 0.8), (2.0, 2.5, 0.2), WOOD, (-8, 0, 0))
    for x in (-3.2, 3.2):
        b.cyl((x, 0, -2.0), 0.18, 3.6, WOOD, 4)
    if b.mid:
        door(b, (0, 3.04, 1.3), 1.6, 2.2, 0)
        for x in (-2.2, 2.2):
            window(b, (x, 3.04, 2.0), 0.8, 0.6, 0, sill=False)


def _hull_loft(b: KitMesh, stations, hull_col, bottom_col, deck_col, close_aft=True, close_fore=True, rot=(0, 0, 0), offset=(0, 0, 0)):
    """Loft realistic ship hull from (y, half_beam, deck_z, keel_z) stations along +Y with outward winding."""
    rings = []
    for y, beam, top_z, keel_z in stations:
        bilge_z = keel_z + (top_z - keel_z) * 0.28
        rings.append([
            (beam, y, top_z), (beam * 0.85, y, bilge_z),
            (0.0, y, keel_z),
            (-beam * 0.85, y, bilge_z), (-beam, y, top_z),
        ])
    b.loft(rings, [hull_col] * len(rings), close_start=close_aft, close_end=close_fore, smooth=False, rot=rot, offset=offset)
    # Close flat deck top (normal pointing +Z outward)
    from .palette import lin
    from mathutils import Matrix
    from .builder import turn
    m = Matrix.Translation(offset) @ turn(rot)
    rgb = lin(deck_col)
    for k in range(len(rings) - 1):
        pts = [m @ Vector(p) for p in (rings[k][4], rings[k][0], rings[k + 1][0], rings[k + 1][4])]
        f = b.bm.faces.new([b.bm.verts.new(p) for p in pts])
        for lp in f.loops:
            lp[b.c] = (*rgb, MAT_METAL)


def boat(b: KitMesh, v: int):
    """Afloat vessels (+Y bow): v=0 16m fishing boat, v=1 46m coastal cargo freighter."""
    if v == 0:
        stations = [(-7.5, 1.8, 1.6, 0.2), (-4.0, 2.4, 1.5, -0.4), (1.0, 2.35, 1.6, -0.4), (5.5, 1.4, 1.85, 0.0), (8.0, 0.12, 2.1, 0.6)]
        _hull_loft(b, stations, NAVY_BLUE, RUST_D, WOOD)
        b.box((0, -3.6, 2.6), (1.4, 1.8, 1.0), WHITE, bevel=0.06)
        b.box((0, -3.6, 3.7), (1.6, 2.1, 0.1), PANEL_D)
        if b.mid:
            b.box((0, -1.78, 2.9), (1.2, 0.06, 0.4), GLASS, alpha=MAT_GLASS)
            b.beam((0, 1.0, 1.6), (0, 1.0, 7.0), 0.10, IRON, 4)
            b.beam((0, 1.0, 3.0), (0, 5.5, 5.0), 0.07, IRON, 3)
            b.cyl((-1.0, -6.3, 2.1), 0.7, 2.0, ORANGE, 6, rot=(0, 90, 0))
        return

    stations = [(-22.0, 3.8, 4.3, 0.2), (-15.0, 5.0, 4.1, -0.8), (0.0, 5.1, 4.1, -0.8), (15.0, 4.4, 4.4, -0.4), (21.0, 2.2, 4.9, 0.2), (23.5, 0.15, 5.4, 1.2)]
    _hull_loft(b, stations, HULL_D, RUST_D, RUST)
    b.box((0, 16.0, 4.9), (4.0, 3.6, 0.8), HULL_D)
    b.box((0, -17.0, 6.4), (4.4, 4.0, 2.4), WHITE, bevel=0.1)
    b.box((0, -16.0, 10.0), (4.8, 2.6, 1.2), WHITE, bevel=0.1)
    b.cyl((0, -19.4, 8.8), 1.1, 5.0, HULL_D, 8)
    if b.mid:
        b.cyl((0, -19.4, 12.2), 1.12, 0.9, RED, 8, caps=False)
        for y in (-5.0, 7.0):
            b.box((0, y, 4.6), (3.4, 5.0, 0.6), PANEL_D)
        b.box((0, -13.38, 10.4), (4.4, 0.06, 0.5), GLASS, alpha=MAT_GLASS)
        b.beam((0, 1.0, 4.0), (0, 1.0, 13.0), 0.20, IRON, 4)
        b.beam((0, 1.0, 5.5), (0, 8.0, 10.0), 0.14, IRON, 3)
        b.beam((0, 1.0, 5.5), (0, -6.0, 10.0), 0.14, IRON, 3)


def landing_craft(b: KitMesh, v: int):
    """24m beaching LCU/LCM (+Y ramp): v=0 intact ramp down, v=1 burnt listing wreck."""
    hull_c, steel_c, roll = ((OLIVE, HULL, 0.0), (DARK, RUST, 9.0))[v]
    b.box((0, 0, 0.4), (3.5, 11.0, 0.4), hull_c, (0, roll, 0))
    for side in (-1, 1):
        b.box((side * 3.2, 0, 1.7), (0.35, 11.0, 1.5), steel_c if v and side > 0 else hull_c, (0, roll, 0))
        b.box((side * 3.2, 11.6, 2.2), (0.35, 0.6, 2.0), hull_c, (0, roll, 0))
    b.box((0, -9.0, 3.6), (3.4, 2.0, 1.5), steel_c, (0, roll, 0))
    b.box((0, -9.0, 1.6), (3.4, 2.0, 0.5), hull_c, (0, roll, 0))
    if b.mid:
        b.box((0, -6.96, 3.9), (2.6, 0.06, 0.45), GLASS, (0, roll, 0), alpha=MAT_GLASS)
        b.box((0, -9.0, 5.2), (3.6, 2.2, 0.1), hull_c, (0, roll, 0))
    if v == 0:
        b.box((0, 13.8, 0.55), (2.9, 2.8, 0.15), HULL, (-12, 0, 0))
        if b.mid:
            for side in (-1, 1):
                b.beam((side * 3.2, 11.6, 4.1), (side * 2.7, 16.0, 0.4), 0.05, IRON, 3)
        if b.fine:
            b.box((0, 2.0, 1.4), (1.1, 1.6, 0.6), WOOD)
    elif b.mid:
        b.box((1.0, 14.5, 0.3), (2.9, 2.6, 0.15), RUST, (0, 4, 25))


def wreck(b: KitMesh, v: int):
    """Lofted shipwrecks: v=0 55m coaster broken in two, v=1 30m trawler heeled 64 deg on her beam."""
    if v == 0:
        stern = [(-27.5, 3.4, 5.2, 1.2), (-25.0, 4.6, 5.0, 0.2), (-18.0, 5.0, 4.6, 0.0), (-9.0, 5.0, 4.4, 0.0), (-1.5, 5.0, 4.4, 0.0)]
        _hull_loft(b, stern, RUST, RUST_D, PANEL_D, rot=(-2, 7, 0), offset=(0, 0, -1.6))
        b.box((0, -20.0, 5.4), (3.6, 3.4, 2.4), WHITE, rot=(-2, 7, 0))
        b.box((0, -19.2, 8.8), (2.8, 2.0, 1.0), PANEL, rot=(-2, 7, 0))
        b.box((0, -23.0, 9.6), (0.9, 1.1, 1.8), DARK, rot=(-2, 7, 0))
        bow = [(1.5, 5.0, 4.4, 0.0), (10.0, 5.0, 4.5, 0.0), (18.0, 4.6, 4.9, 0.1), (24.0, 2.8, 5.6, 0.6), (27.5, 0.25, 6.2, 2.2)]
        _hull_loft(b, bow, RUST, RUST_D, PANEL_D, rot=(5, -19, 16), offset=(2.5, 3.5, -1.2))
        if b.mid:
            b.box((2.5, 12.5, 3.8), (3.2, 5.0, 0.45), RUST_D, rot=(5, -19, 16))
            b.beam((2.5, 20.5, 4.0), (4.5, 20.5, 11.5), 0.22, DARK, 4)
        return

    stations = [(-15.0, 2.4, 4.2, 1.4), (-12.5, 3.3, 3.9, 0.3), (-5.0, 3.6, 3.6, 0.0), (4.0, 3.5, 3.8, 0.0), (11.0, 2.4, 4.5, 0.3), (15.0, 0.2, 5.2, 1.8)]
    _hull_loft(b, stations, (52, 84, 96), RUST_D, PANEL_D, rot=(3, 64, 0), offset=(1.6, 0, 1.2))
    b.box((1.6, 5.5, 4.0), (2.2, 2.4, 1.5), WHITE, rot=(3, 64, 0))
    if b.mid:
        b.beam((-2.0, -4.0, 4.5), (-7.0, -4.0, 7.5), 0.18, DARK, 4)
        b.box((1.6, -9.5, 2.8), (2.2, 2.0, 0.5), RUST, rot=(3, 64, 0))


def buoy(b: KitMesh, v: int):
    """Maritime channel buoys: v=0 red can buoy, v=1 green conical nun buoy."""
    paint = RED if v == 0 else GREEN
    b.cyl((0, 0, -0.7), 0.85, 0.85, DARK, 8, r2=0.95)
    b.cyl((0, 0, 0.15), 0.95, 0.45, paint, 8)
    if v == 0:
        b.cyl((0, 0, 0.6), 0.55, 1.7, paint, 8)
        b.box((0, 0, 2.65), (0.2, 0.2, 0.32), paint)
    else:
        b.cyl((0, 0, 0.6), 0.60, 0.4, WHITE, 8, r2=0.52)
        b.cyl((0, 0, 1.0), 0.52, 1.6, paint, 8, r2=0.08)
        b.cyl((0, 0, 2.55), 0.28, 0.55, paint, 4, r2=0.02)


KINDS = (
    ("crane", crane, 1, 1, "l", "m"),
    ("containers", containers, 3, 1, "m", "m"),
    ("warehouse", warehouse, 2, 1, "l", "m"),
    ("silo", silo, 2, 1, "l", "m"),
    ("fuel_tank", fuel_tank, 2, 1, "m", "m"),
    ("water_tower", water_tower, 2, 1, "l", "m"),
    ("pylon", pylon, 1, 1, "m", "m"),
    ("wind_turbine", wind_turbine, 1, 1, "l", "m"),
    ("lighthouse", lighthouse, 2, 1, "l", "m"),
    ("pier", pier, 2, 1, "m", "m"),
    ("jetty", jetty, 2, 1, "l", "m"),
    ("boat", boat, 2, 0, "m", "m"),
    ("landing_craft", landing_craft, 2, 1, "m", "m"),
    ("wreck", wreck, 2, 1, "m", "m"),
    ("buoy", buoy, 2, 0, "s", "m"),
)
