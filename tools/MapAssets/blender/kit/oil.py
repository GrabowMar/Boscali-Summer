"""Oilfield, refinery and mine kinds (13 kinds, 20 shapes). Linear pieces (pipe_rack, pipeline, gate, mine_conveyor)
run along X; vehicles face +Y."""

import math

from .builder import KitMesh, door, ladder, lattice, pipe_run, railing, window
from .palette import *  # noqa: F401,F403


def pumpjack(b: KitMesh, v: int):
    """Beam pump on a gravel pad, wellhead at +Y: v=0 working (painted), v=1 idle and rusted, head down."""
    paint, dark = (GREEN, GREEN_D) if v == 0 else (RUST, RUST_D)
    tilt = 10.0 if v == 0 else -14.0
    t = math.radians(tilt)
    b.box((0, 0, 0.05), (4.5, 8.0, 0.2), SAND_D)
    b.box((0, -1.0, 0.45), (1.3, 5.5, 0.2), dark)
    for sx in (-1, 1):
        b.beam((sx * 1.3, 1.6, 0.5), (0, 0.4, 6.0), 0.16, paint, 4)
        b.beam((sx * 1.3, -0.8, 0.5), (0, 0.4, 6.0), 0.16, paint, 4)
    front = (0, 0.4 + 4.6 * math.cos(t), 6.2 + 4.6 * math.sin(t))
    back = (0, 0.4 - 3.4 * math.cos(t), 6.2 - 3.4 * math.sin(t))
    b.box((0, 0.4 + 0.6 * math.cos(t), 6.2 + 0.6 * math.sin(t)), (0.28, 4.0, 0.36), paint, (tilt, 0, 0))
    b.box((front[0], front[1] + 0.3, front[2] - 0.6), (0.34, 0.7, 1.5), paint, (tilt, 0, 0), taper=(1.0, 0.5))
    b.cyl((-0.9, -3.4, 2.4), 1.5, 0.5, dark, 10, rot=(0, 90, 0))
    b.box((0, -5.2, 1.2), (0.8, 1.0, 0.7), dark, bevel=0.08)
    b.cyl((0, 5.4, 0.2), 0.3, 1.5, IRON, 6)
    if b.mid:
        for sx in (-1, 1):
            b.beam((sx * 0.7, -3.4, 3.2), (sx * 0.5, back[1], back[2]), 0.09, IRON, 4)
        b.beam((0, front[1] + 0.9, front[2] - 1.6), (0, 5.4, 1.7), 0.05, STEEL, 3)
        b.box((0, 5.4, 1.8), (0.5, 0.2, 0.2), RED if v == 0 else RUST_D)
    if b.fine:
        b.beam((0.3, 5.4, 0.9), (2.6, 5.4, 0.4), 0.09, IRON, 4)
        ladder(b, (0, 2.0, 0.5), 5.0, 0, rungs=8)


def flare_stack(b: KitMesh, v: int):
    """58 m flare stack in a lattice derrick with its knock-out drum (no flame is modelled)."""
    lattice(b, (0, 0, 0), (0, 0, 54.0), 6.0, 1.8, IRON, 8)
    b.beam((0, 0, 0), (0, 0, 57.0), 0.45, STEEL, 6)
    b.cyl((0, 0, 56.0), 0.8, 2.2, DARK, 8, r2=0.6)
    b.box((0, 0, 0.3), (4.0, 4.0, 0.3), CONCRETE_D)
    b.cyl((7.5, -3.0, 2.0), 1.5, 6.0, WHITE, 10, rot=(-90, 0, 0))
    if b.mid:
        for y in (-2.0, 2.0):
            b.box((7.5, y, 0.6), (1.2, 0.3, 0.7), CONCRETE_D)
        pipe_run(b, [(7.5, 0, 3.4), (7.5, 0, 5.0), (0.4, 0, 5.0)], 0.3, STEEL, 1)
        b.box((0, 0, 30.0), (2.4, 2.4, 0.12), PANEL_D)
    if b.fine:
        ladder(b, (0, -0.55, 0.6), 53.0, 180, rungs=30)
        b.box((0, 0, 54.0), (1.3, 1.3, 0.1), PANEL_D)


def _bund(b: KitMesh, half, h=1.6):
    for sx, sy, hx, hy in ((0, 1, half, 0.3), (0, -1, half, 0.3), (1, 0, 0.3, half), (-1, 0, 0.3, half)):
        b.box((sx * half, sy * half, h * 0.5 - 0.2), (hx, hy, h * 0.5 + 0.2), CONCRETE)


def storage_tank(b: KitMesh, v: int):
    """Crude storage: v=0 fixed cone roof 28 m in a concrete bund, v=1 floating roof 36 m with wind girder."""
    if v == 0:
        b.cyl((0, 0, -0.2), 14.0, 14.2, WHITE, 20)
        b.cyl((0, 0, 14.0), 14.15, 2.2, STEEL_L, 20, r2=0.8)
        _bund(b, 20.0)
        if b.mid:
            b.beam((14.3, -6, 0.3), (12.0, 7.6, 13.6), 0.25, IRON, 4)
            pipe_run(b, [(0, -14.0, 0.8), (0, -19.5, 0.8), (0, -19.5, 2.4), (0, -22.0, 2.4)], 0.35, STEEL, 1)
            b.cyl((0, 0, 16.0), 0.8, 0.9, STEEL, 8)
        if b.fine:
            b.annulus((0, 0, 9.4), 14.0, 14.25, 0.25, PANEL, 20)
            b.decal((0, -14.02, 9.0), (2.6, 1.3), (90, 0, 0), (3, 0))
        return
    n = b.seg(22)

    def ring(r, z):
        return [(r * math.cos(k * math.tau / n), r * math.sin(k * math.tau / n), z) for k in range(n)]

    b.loft([ring(18.0, -0.2), ring(18.0, 12.0), ring(17.6, 12.0), ring(17.6, 8.2)], WHITE)
    b.cyl((0, 0, 7.8), 17.6, 0.4, PANEL_D, 22)
    b.annulus((0, 0, 10.6), 18.0, 18.9, 0.3, PANEL, 22)
    _bund(b, 25.0)
    if b.mid:
        b.beam((18.4, -8, 0.3), (15.0, 10.0, 11.8), 0.25, IRON, 4)
        b.beam((16.5, 4.0, 12.2), (4.0, 1.0, 8.4), 0.2, YELLOW, 4)
        b.cyl((0, 0, 8.2), 1.2, 0.5, STEEL, 8)
        pipe_run(b, [(0, -18.0, 0.8), (0, -24.5, 0.8), (0, -24.5, 2.4), (0, -27.0, 2.4)], 0.4, STEEL, 1)
    if b.fine:
        for k in range(6):
            a = k * math.tau / 6 + 0.4
            b.cyl((11 * math.cos(a), 11 * math.sin(a), 8.2), 0.35, 0.6, STEEL, 6)


def sphere_tank(b: KitMesh, v: int):
    """Pressurised LPG sphere 18 m across on eight legs, with stair and top platform."""
    b.ball((0, 0, 11.5), 9.0, WHITE, 16)
    for k in range(8 if b.mid else 4):
        a = k * math.tau / (8 if b.mid else 4) + 0.39
        b.beam((8.4 * math.cos(a), 8.4 * math.sin(a), -0.2), (8.4 * math.cos(a), 8.4 * math.sin(a), 11.5), 0.45, STEEL, 5)
    b.cyl((0, 0, 20.3), 2.2, 0.25, PANEL_D, 8)
    if b.mid:
        b.beam((10.5, -6, 0), (2.0, 0, 20.4), 0.22, IRON, 4)
        b.beam((0, 0, 20.5), (0, 0, 23.0), 0.2, STEEL, 4)
        pipe_run(b, [(0, 0, 2.6), (0, 0, 0.8), (0, -12.0, 0.8)], 0.3, YELLOW, 1)
    if b.fine:
        b.annulus((0, 0, 11.3), 9.0, 9.2, 0.4, RED, 16)
        b.decal((0, -9.0, 11.5), (2.2, 1.1), (90, 0, 0), (0, 1))


def distillation_column(b: KitMesh, v: int):
    """Refinery process unit: v=0 46 m fractionating column with platforms and a side frame, v=1 twin strippers and a drum."""
    def column(x, y, r, h, col):
        b.cyl((x, y, -0.2), r * 1.15, 3.2, CONCRETE_D, 10)
        b.cyl((x, y, 3.0), r, h - 3.0, col, 12)
        b.ball((x, y, h), r, col, 12, scale=(1, 1, 0.5), dome=True)
        for z in ([h * 0.3, h * 0.55, h * 0.8] if b.mid else []):
            b.annulus((x, y, z), r, r + 1.3, 0.2, PANEL_D, 10)
        if b.mid:
            b.beam((x + r + 0.5, y, 1.0), (x + r + 0.5, y, h - 1.0), 0.3, STEEL, 5)
            b.beam((x + r + 0.5, y, h - 1.0), (x, y, h + r * 0.4), 0.3, STEEL, 4)
        if b.fine:
            ladder(b, (x, y - r - 0.3, 3.0), h * 0.8 - 3.0, 180, rungs=int(h / 3))

    if v == 0:
        column(0, 0, 2.4, 46.0, STEEL_L)
        for x in (5.0, 11.0):
            for y in (-3.0, 3.0):
                b.box((x, y, 11.0), (0.25, 0.25, 11.0), IRON)
        for z in (7.0, 14.0, 21.5):
            b.box((8.0, 0, z), (3.4, 3.4, 0.2), PANEL_D)
        b.cyl((8.0, -2.4, 15.2), 1.4, 5.0, WHITE, 10, rot=(-90, 0, 0))
        if b.mid:
            pipe_run(b, [(2.4, 0, 40.0), (8.0, 0, 40.0), (8.0, 0, 22.0)], 0.35, STEEL, 1)
            b.cyl((8.0, 0, 7.3), 1.1, 4.0, STEEL, 8)
        if b.fine:
            railing(b, (4.6, -3.4, 21.7), (11.4, -3.4, 21.7), 1.0, 3)
            railing(b, (4.6, 3.4, 21.7), (11.4, 3.4, 21.7), 1.0, 3)
        return
    column(-4.0, 0, 1.8, 30.0, STEEL_L)
    column(4.0, 0, 1.5, 22.0, WHITE)
    b.cyl((-5.0, 6.5, 3.4), 1.6, 10.0, WHITE, 10, rot=(0, 90, 0))
    for x in (-3.0, 3.0):
        b.box((x, 6.5, 0.8), (0.4, 1.3, 1.0), CONCRETE_D)
    if b.mid:
        pipe_run(b, [(-4.0, 0, 30.9), (-4.0, 0, 32.0), (4.0, 0, 32.0), (4.0, 0, 22.8)], 0.3, STEEL, 1)
        pipe_run(b, [(0, 6.5, 5.0), (0, 6.5, 7.0), (0, 1.0, 7.0)], 0.25, YELLOW, 1)


def pipe_rack(b: KitMesh, v: int):
    """Two-tier pipe rack, 6 m wide: v=0 40 m straight along X, v=1 corner from -X to +Y (20 m arms)."""
    def bent(x, y, yaw):
        a = math.radians(yaw)
        for s in (-3.0, 3.0):
            b.box((x - s * math.sin(a), y + s * math.cos(a), 3.6), (0.22, 0.22, 3.8), IRON, (0, 0, yaw))
        for z in (5.0, 7.3):
            b.box((x, y, z), (0.2, 3.3, 0.2), IRON, (0, 0, yaw))

    pipes = ((-2.2, 5.5, 0.4, STEEL), (-0.9, 5.45, 0.3, YELLOW), (0.6, 5.55, 0.45, WHITE), (2.1, 5.4, 0.25, STEEL),
             (-1.4, 7.85, 0.4, WHITE), (1.2, 7.8, 0.3, RED))
    use = pipes if b.mid else pipes[::2]
    if v == 0:
        for x in (-20.0, -10.0, 0.0, 10.0, 20.0)[::1 if b.mid else 2]:
            bent(x, 0, 0)
        for y, z, r, col in use:
            b.beam((-20, y, z), (20, y, z), r, col, 6)
        return
    for x in (-20.0, -10.0):
        bent(x, 0, 0)
    for y in (10.0, 20.0):
        bent(0, y, 90)
    bent(0, 0, 45)
    for y, z, r, col in use:
        b.beam((-20, y, z), (-y, y, z), r, col, 6)
        b.beam((-y, y, z), (-y, 20, z), r, col, 6)


def pipeline(b: KitMesh, v: int):
    """Cross-country pipeline 0.9 m, axis 1.3 m above ground: v=0 40 m straight along X, v=1 90 degree elbow
    (-X to +Y, 10 m arms), v=2 fenced valve station (the only variant with a collider)."""
    def support(x, y, yaw=0):
        b.box((x, y, 0.35), (0.35, 0.7, 0.5), CONCRETE_D, (0, 0, yaw))

    if v == 0:
        b.beam((-20, 0, 1.3), (20, 0, 1.3), 0.45, STEEL_L, 8)
        for x in (-15.0, -5.0, 5.0, 15.0)[::1 if b.mid else 3]:
            support(x, 0)
        if b.fine:
            for x in (-20.0, 0.0, 20.0):
                b.cyl((x - 0.1, 0, 1.3), 0.56, 0.2, IRON, 8, rot=(0, 90, 0))
        return
    if v == 1:
        pts = [(-10, 0, 1.3), (-2.0, 0, 1.3), (-0.6, 0.6, 1.3), (0, 2.0, 1.3), (0, 10, 1.3)]
        for a, c in zip(pts, pts[1:]):
            b.beam(a, c, 0.45, STEEL_L, 8)
        support(-6, 0)
        support(0, 6, 90)
        return
    b.box((0, 0, 0.05), (8.0, 6.0, 0.15), SAND_D)
    b.beam((-8, 0, 1.3), (8, 0, 1.3), 0.45, STEEL_L, 8)
    for x in (-3.0, 3.0):
        b.box((x, 0, 1.3), (0.6, 0.7, 0.7), RED, bevel=0.08)
        b.beam((x, 0, 2.0), (x, 0, 3.0), 0.08, IRON, 4)
        b.cyl((x, 0, 3.0), 0.6, 0.1, RED, 8)
        support(x * 2.0, 0)
    pipe_run(b, [(-5.0, 0, 1.3), (-5.0, 3.0, 1.3), (5.0, 3.0, 1.3), (5.0, 0, 1.3)], 0.22, YELLOW, 1)
    b.box((5.5, -4.0, 1.1), (1.0, 0.8, 1.1), WHITE, bevel=0.06, alpha=MAT_CONCRETE)
    if b.mid:
        for x, y, hx, hy in ((0, 6, 8.0, 0.03), (0, -6, 8.0, 0.03), (8, 0, 0.03, 6.0), (-8, 0, 0.03, 6.0)):
            b.box((x, y, 1.1), (hx, hy, 1.1), STEEL)
        for x in (-8.0, 8.0):
            for y in (-6.0, 6.0):
                b.beam((x, y, 0), (x, y, 2.4), 0.06, IRON, 3)
    if b.fine:
        b.decal((5.5, -4.82, 1.3), (0.7, 0.5), (90, 0, 0), (1, 1))


def loading_arm(b: KitMesh, v: int):
    """Three marine loading arms on a jetty-head slab, reaching +Y over the ship's manifold."""
    b.box((0, 0, 0.3), (9.0, 4.0, 0.3), CONCRETE)
    for x in (-5.0, 0.0, 5.0):
        b.cyl((x, 0, 0.6), 0.5, 8.5, WHITE, 8)
        b.beam((x, -2.2, 12.0), (x, 3.2, 17.5), 0.3, WHITE, 6)
        b.beam((x, 3.2, 17.5), (x, 10.5 + x * 0.2, 9.0), 0.26, WHITE, 6)
        b.box((x, -2.6, 11.6), (0.6, 0.8, 0.9), DARK)
        if b.mid:
            b.beam((x, 0, 9.1), (x, 0.5, 14.6), 0.2, RED, 4)
            b.cyl((x, 10.5 + x * 0.2, 8.2), 0.4, 0.8, RED, 6)
            b.beam((x, 0, 1.2), (x, -4.0, 1.2), 0.3, STEEL, 5)
    if b.fine:
        railing(b, (-9, 4.0, 0.6), (9, 4.0, 0.6), 1.1, 6)
        b.box((7.5, -2.5, 1.5), (0.8, 0.6, 0.9), PANEL_D)


def company_cabin(b: KitMesh, v: int):
    """Site offices: v=0 single portacabin 12 x 3.6 m, v=1 two stacked cabins with an outside stair."""
    def cabin(z, trim):
        b.box((0, 0, z + 1.55), (6.0, 1.8, 1.35), WHITE, bevel=0.05)
        b.box((0, 0, z + 2.95), (6.1, 1.9, 0.08), trim)
        if b.mid:
            door(b, (-4.0, 1.82, z + 1.25), 0.9, 2.0, 0)
            for x in (-1.5, 1.5, 4.0):
                window(b, (x, 1.82, z + 1.8), 1.2, 0.9, 0, sill=False)

    cabin(0.0, PANEL_D if v == 0 else BLUE)
    for x in (-5.0, 0.0, 5.0):
        b.box((x, 0, 0.1), (0.4, 1.6, 0.14), CONCRETE_D)
    if v == 0:
        if b.mid:
            b.box((-4.0, 2.5, 0.12), (0.8, 0.6, 0.12), IRON)
        if b.fine:
            b.box((6.2, 0, 2.0), (0.25, 0.5, 0.35), PANEL_D)
            b.decal((3.0, 1.84, 2.55), (1.0, 0.3), (-90, 0, 0), (1, 0))
        return
    cabin(3.0, BLUE)
    b.box((-4.0, 2.8, 3.0), (2.2, 0.9, 0.06), IRON)
    b.box((-8.2, 2.8, 1.5), (2.4, 0.6, 0.06), IRON, (0, 37, 0))
    if b.mid:
        for x in (-6.2, -1.8):
            b.beam((x, 3.6, 0), (x, 3.6, 3.0), 0.06, IRON, 3)
        railing(b, (-6.2, 3.7, 3.03), (-1.8, 3.7, 3.03), 1.0, 3)


def gate(b: KitMesh, v: int):
    """Site gate across a 9 m road (road along Y): posts, sliding mesh leaf half open, barrier arm, guard hut."""
    for x in (-4.5, 4.5):
        b.box((x, 0, 1.3), (0.2, 0.2, 1.5), IRON)
    b.box((-6.8, 0.3, 1.2), (2.4, 0.04, 1.0), STEEL)
    for z in (0.2, 2.2):
        b.beam((-9.2, 0.3, z), (-4.4, 0.3, z), 0.06, IRON, 3)
    b.box((4.9, 1.2, 0.5), (0.25, 0.25, 0.6), YELLOW)
    b.beam((4.9, 1.2, 1.0), (-3.6, 1.2, 1.0), 0.07, RED, 4)
    b.box((7.4, -1.5, 1.3), (1.4, 1.4, 1.5), PANEL, bevel=0.05)
    b.box((7.4, -1.5, 2.9), (1.7, 1.7, 0.1), PANEL_D)
    if b.mid:
        b.box((5.98, -1.5, 1.8), (0.05, 1.0, 0.5), GLASS, alpha=MAT_GLASS)
        b.box((7.4, -0.08, 1.8), (1.0, 0.05, 0.5), GLASS, alpha=MAT_GLASS)
        for x in (-4.5, 4.5):
            b.box((x, 0, 2.9), (0.25, 0.25, 0.12), LAMP_GLOW)
    if b.fine:
        b.decal((-6.8, 0.36, 1.3), (0.9, 0.6), (-90, 0, 0), (2, 1))


def mine_crusher(b: KitMesh, v: int):
    """Primary crusher station: retaining wall and dump hopper (-Y, +10 m), crusher house, inclined gallery to a stockpile (+Y)."""
    b.box((0, -11, 5.0), (12.0, 3.0, 5.2), CONCRETE, taper=(1.0, 0.8))
    b.box((0, -15, 9.9), (12.0, 4.0, 0.3), SAND_D)
    b.box((0, -6.0, 9.0), (5.0, 4.0, 2.2), RUST, (180, 0, 0), taper=0.45)
    b.box((0, -2.0, 7.0), (6.5, 6.0, 7.2), PANEL, bevel=0.1)
    b.box((0, -2.0, 14.6), (7.0, 6.5, 0.5), PANEL_D, (6, 0, 0))
    b.box((0, 15.0, 9.0), (1.6, 15.0, 1.3), PANEL, (22, 0, 0))
    b.cyl((0, 34.0, -0.3), 13.0, 9.0, STONE_D, 10, r2=0.6, alpha=MAT_ROCK)
    if b.mid:
        for y in (10.0, 20.0):
            for x in (-1.4, 1.4):
                b.beam((x, y, 0), (x, y, 5.0 + (y - 4.0) * 0.4), 0.2, IRON, 4)
        b.box((6.6, -2.0, 4.0), (0.1, 2.5, 3.2), PANEL_D)
        b.box((-9.0, 4.0, 2.0), (2.2, 3.0, 2.2), WHITE, bevel=0.08, alpha=MAT_CONCRETE)
        b.cyl((4.0, 2.5, 14.8), 0.6, 3.0, STEEL, 6)
    if b.fine:
        railing(b, (-12, -11.5, 10.2), (-5, -11.5, 10.2), 1.1, 4)
        railing(b, (5, -11.5, 10.2), (12, -11.5, 10.2), 1.1, 4)
        ladder(b, (6.75, 2.0, 0), 14.0, 90, rungs=12)
        b.decal((0, 4.06, 10.5), (2.0, 1.0), (-90, 0, 0), (0, 0))


def mine_conveyor(b: KitMesh, v: int):
    """60 m overland belt conveyor along X on trestles, belt at +4 m, walkway on the -Y side."""
    for y in (-0.8, 0.8):
        b.box((0, y, 3.7), (30.0, 0.1, 0.3), YELLOW)
    b.box((0, 0, 3.95), (30.0, 0.7, 0.06), BLACK)
    for x in (-28.0, -14.0, 0.0, 14.0, 28.0)[::1 if b.mid else 2]:
        for y in (-1.3, 1.3):
            b.beam((x, y, -0.2), (x, y * 0.6, 3.5), 0.12, IRON, 4)
        if b.mid:
            b.box((x, 0, 1.8), (0.08, 0.9, 0.08), IRON)
    for x in (-30.0, 30.0):
        b.cyl((x, -0.8, 3.75), 0.45, 1.6, IRON, 8, rot=(-90, 0, 0))
    if b.mid:
        b.box((0, -1.6, 3.4), (30.0, 0.5, 0.05), PANEL_D)
        b.box((29.0, 0, 4.6), (1.6, 1.1, 0.7), PANEL)
    if b.fine:
        railing(b, (-30, -2.1, 3.45), (30, -2.1, 3.45), 1.0, 12)


def haul_truck(b: KitMesh, v: int):
    """Mining dump truck, 13 m long, facing +Y (not a collider)."""
    for x in (-2.6, 2.6):
        b.cyl((x - 0.6, 3.6, 1.7), 1.7, 1.2, BLACK, 10, rot=(0, 90, 0))
        for dx in (-0.65, 0.65):
            b.cyl((x + dx - 0.6, -3.0, 1.7), 1.7, 1.2, BLACK, 10, rot=(0, 90, 0))
    b.box((0, 0, 2.2), (1.8, 6.0, 0.7), DARK)
    b.box((0, -2.0, 4.4), (3.6, 4.4, 1.5), YELLOW, (180, 0, 0), taper=(0.8, 0.75))
    b.box((0, 3.6, 6.1), (3.4, 2.2, 0.15), YELLOW, (-6, 0, 0))
    b.box((-1.6, 4.2, 4.3), (1.1, 1.2, 1.1), YELLOW, bevel=0.08)
    b.box((0, 5.6, 3.0), (2.6, 0.8, 1.1), YELLOW)
    if b.mid:
        b.box((-1.6, 5.42, 4.6), (0.9, 0.04, 0.5), GLASS, alpha=MAT_GLASS)
        b.box((0, 6.42, 3.0), (1.6, 0.04, 0.7), IRON)
        b.box((1.2, 4.6, 3.9), (1.0, 1.4, 0.06), IRON)
    if b.fine:
        ladder(b, (1.6, 6.45, 0.9), 3.0, 0, rungs=6)
        for x in (-2.2, 2.2):
            b.box((x, 6.44, 3.6), (0.3, 0.04, 0.2), LAMP_GLOW)


KINDS = (
    ("pumpjack", pumpjack, 2, 1, "m", "m"),
    ("flare_stack", flare_stack, 1, 1, "l", "m"),
    ("storage_tank", storage_tank, 2, 1, "l", "m"),
    ("sphere_tank", sphere_tank, 1, 1, "l", "m"),
    ("distillation_column", distillation_column, 2, 1, "l", "m"),
    ("pipe_rack", pipe_rack, 2, 1, "m", "m"),
    ("pipeline", pipeline, 3, (0, 0, 1), "m", "m"),  # REBUILD-82 R1: the 40 m runs are instanced props, only the valve station collides
    ("loading_arm", loading_arm, 1, 1, "m", "m"),
    ("company_cabin", company_cabin, 2, 1, "m", "m"),
    ("gate", gate, 1, 1, "m", "m"),
    ("mine_crusher", mine_crusher, 1, 1, "l", "m"),
    ("mine_conveyor", mine_conveyor, 1, 1, "m", "m"),
    ("haul_truck", haul_truck, 1, 0, "m", "m"),
)
