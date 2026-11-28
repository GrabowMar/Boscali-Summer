"""Harbour, coast defence and offshore kinds (9 kinds, 17 shapes).

Linear pieces (breakwater, quay, rig_bridge) run along X; a quay's sea face is +Y. Sea level is z = 0.
rig_platform decks and the rig_bridge walkway are at +34 m, the lower deck of the existing oil_rig.
"""

import math
import random

from .builder import KitMesh, around, ladder, lattice, railing
from .industrial import _hull_loft
from .palette import *  # noqa: F401,F403


def _off(c, yaw, dx, dy, dz=0.0):
    a = math.radians(yaw)
    return (c[0] + dx * math.cos(a) - dy * math.sin(a), c[1] + dx * math.sin(a) + dy * math.cos(a), c[2] + dz)


def _mound(b: KitMesh, c, half, yaw, seed):
    """Rubble mound section along local X: crown wall at +3.7 m, toe at -7 m."""
    b.box(_off(c, yaw, 0, 0, -2.0), (half, 9.0, 5.0), STONE_D, (0, 0, yaw), taper=(1.0, 0.36), alpha=MAT_ROCK)
    b.box(_off(c, yaw, 0, 0, 3.3), (half, 2.0, 0.45), CONCRETE, (0, 0, yaw))
    if b.mid:
        rng = random.Random(seed)
        for k in range(int(half / (4 if b.fine else 8))):
            side = 1 if k % 2 else -1
            at = _off(c, yaw, rng.uniform(-half, half), side * rng.uniform(4.0, 7.5), rng.uniform(-0.5, 1.6))
            b.rock(at, rng.uniform(1.3, 2.2), STONE if k % 3 else STONE_D, seed + k, alpha=MAT_ROCK)


def breakwater(b: KitMesh, v: int):
    """v=0 straight 80 m, v=1 curved 80 m (radius 80), v=2 roundhead with a harbour light."""
    if v == 0:
        _mound(b, (0, 0, 0), 40.0, 0, 300)
        return
    if v == 1:
        for k in range(4):
            a = (k - 1.5) * 0.25
            _mound(b, (80 * math.sin(a), 80 * math.cos(a) - 80, 0), 10.8, -math.degrees(a), 310 + k * 7)
        return
    _mound(b, (-14, 0, 0), 14.0, 0, 330)
    b.cyl((6, 0, -7), 13.0, 10.0, STONE_D, 12, r2=6.0, alpha=MAT_ROCK)
    b.cyl((6, 0, 3.0), 4.2, 0.8, CONCRETE, 10)
    b.cyl((6, 0, 3.8), 1.0, 7.0, WHITE, 8, r2=0.7, alpha=MAT_CONCRETE)
    b.cyl((6, 0, 10.8), 0.9, 1.3, LAMP_GLOW, 8)
    b.cyl((6, 0, 12.1), 1.1, 0.9, RED, 8, r2=0.1)
    if b.mid:
        b.cyl((6, 0, 6.6), 1.0, 1.4, RED, 8, r2=0.9)
        b.annulus((6, 0, 10.6), 0.9, 1.6, 0.15, IRON, 8)


def quay(b: KitMesh, v: int):
    """Concrete quay wall, deck at +2 m, 14 m wide: v=0 straight 60 m, v=1 corner (two 30 m arms, outer corner +X +Y)."""
    arms = [((0, 0), (30.0, 7.0))] if v == 0 else [((-8, 0), (15.0, 7.0)), ((0, -8), (7.0, 15.0))]
    for (x, y), (hx, hy) in arms:
        b.box((x, y, -3.0), (hx, hy, 5.0), CONCRETE)
    edges = [((-30 + 7.5 * k, 6.4), 0) for k in range(9)] if v == 0 else \
        [((-20 + 6.5 * k, 6.4), 0) for k in range(5)] + [((6.4, -20 + 6.5 * k), 1) for k in range(4)]
    for (x, y), turned in edges[::1 if b.mid else 2]:
        b.cyl((x, y, 2.0), 0.36, 0.7, IRON, 6)
        if b.mid:
            b.cyl((x, y, 2.7), 0.5, 0.2, IRON, 6)
        if b.fine:
            b.cyl((x + (0.75 if turned else 3.0), y + (3.0 if turned else 0.75), -1.2), 0.5, 2.6, BLACK, 6)
    if b.mid:
        if v == 0:
            b.box((0, 6.7, 2.08), (30.0, 0.3, 0.1), YELLOW)
            ladder(b, (-12, 7.05, -1.5), 3.5, 0, rungs=6)
        else:
            b.box((-8, 6.7, 2.08), (15.0, 0.3, 0.1), YELLOW)
            b.box((6.7, -8, 2.08), (0.3, 15.0, 0.1), YELLOW)


def gantry_crane(b: KitMesh, v: int):
    """Ship-to-shore container crane: 26 m gauge, girder at +44 m, boom 52 m out over the water (+Y)."""
    for x in (-13.0, 13.0):
        for y in (-9.0, 9.0):
            b.box((x, y, 21.5), (0.9, 0.9, 21.5), BLUE)
        b.box((x, 0, 1.0), (1.2, 12.0, 1.0), BLUE)
        b.box((x, 0, 42.0), (0.9, 10.0, 1.0), BLUE)
        if b.mid:
            b.beam((x, -9, 2), (x, 9, 24), 0.4, BLUE, 4)
            b.beam((x, 9, 2), (x, -9, 24), 0.4, BLUE, 4)
            b.box((x, 0, 24.0), (0.6, 9.0, 0.6), BLUE)
    for y in (-9.0, 9.0):
        b.box((0, y, 30.0), (13.0, 0.7, 0.8), BLUE)
    b.box((0, 12, 44.4), (2.2, 40.0, 1.3), BLUE)
    b.box((0, -17, 48.6), (5.0, 7.0, 3.0), WHITE, bevel=0.15)
    for x in (-4.0, 4.0):
        b.beam((x, 9, 43), (0, 6, 64), 0.5, BLUE, 4)
        b.beam((x, -9, 43), (0, 6, 64), 0.5, BLUE, 4)
    b.beam((0, 6, 64), (0, 48, 45.8), 0.25, IRON, 4)
    b.beam((0, 6, 64), (0, -26, 45.8), 0.25, IRON, 4)
    b.box((0, 24, 42.2), (2.6, 2.6, 0.9), YELLOW)
    if b.mid:
        b.box((3.4, 22, 40.2), (1.3, 1.6, 1.2), WHITE)
        b.box((3.4, 23.65, 40.3), (1.1, 0.06, 0.7), GLASS, alpha=MAT_GLASS)
        b.box((0, 24, 30.0), (1.3, 6.2, 0.3), YELLOW)
        for x, y in ((-1, 19), (1, 19), (-1, 29), (1, 29)):
            b.beam((x, y, 41.4), (x, y, 30.3), 0.06, IRON, 3)
        b.beam((0, 6, 64), (0, 26, 45.8), 0.2, IRON, 3)
    if b.fine:
        ladder(b, (-13.95, -9, 2), 40.0, 90, rungs=24)
        railing(b, (2.2, -28, 45.7), (2.2, 52, 45.7), 1.1, 10)
        for x in (-13.0, 13.0):
            for y in (-10.0, 10.0):
                b.box((x, y, 0.35), (0.7, 1.6, 0.35), IRON)


def coastal_gun(b: KitMesh, v: int):
    """Coast defence battery, muzzle +Y: v=0 concrete casemate, v=1 open twin turret in a ring pit."""
    if v == 0:
        b.box((0, -2, 3.2), (9.0, 8.0, 3.6), CONCRETE, taper=(0.86, 0.8), bevel=0.2)
        b.box((0, 5.0, 3.4), (3.2, 1.6, 1.3), BLACK)
        b.beam((0, 4, 3.4), (0, 14.0, 4.0), 0.42, GUNMETAL, 8)
        b.box((0, -10, 1.6), (11.0, 4.0, 2.0), SAND_D, taper=0.55)
        if b.mid:
            b.box((-4.5, -2, 7.3), (1.6, 1.6, 0.6), CONCRETE_D, taper=0.8)
            b.box((-4.5, -1.1, 7.4), (1.2, 0.3, 0.25), BLACK)
            b.box((0, 14.2, 4.0), (0.6, 0.5, 0.6), GUNMETAL)
        if b.fine:
            b.box((9.05, -4, 1.5), (0.1, 1.0, 1.5), IRON)
            b.decal((0, 6.3, 5.6), (1.6, 0.7), (-80, 0, 0), (2, 0))
        return
    b.annulus((0, 0, -0.3), 7.2, 8.8, 1.7, CONCRETE, 12)
    b.cyl((0, 0, -0.3), 7.2, 0.5, CONCRETE_D, 12)
    b.cyl((0, 0, 0.2), 2.4, 1.2, IRON, 10)
    b.box((0, 0.4, 2.7), (2.6, 3.4, 1.3), OLIVE, taper=0.8, bevel=0.1)
    for x in (-0.9, 0.9):
        b.beam((x, 3, 2.9), (x, 12.5, 4.2), 0.3, GUNMETAL, 6)
    if b.mid:
        b.box((0, 3.7, 2.6), (2.0, 0.25, 0.9), OLIVE_D)
        for k, x, y, yaw in around(4, 6.2, 0.6):
            b.box((x, y, 0.8), (1.0, 0.6, 0.6), OLIVE_D, (0, 0, yaw))
    if b.fine:
        b.box((0, -9.6, 0.6), (1.4, 0.9, 0.9), CONCRETE_D)
        ladder(b, (0, -7.25, -0.3), 1.7, 180, rungs=4)


def sea_fortress(b: KitMesh, v: int):
    """Hexagonal concrete caisson 92 m across standing in the sea: deck +16 m, helipad, radar mast, gun mounts,
    boat dock on the -Y side."""
    def hexagon(r):
        return [(r * math.cos(k * math.pi / 3), r * math.sin(k * math.pi / 3)) for k in range(6)]

    b.extrude_poly(hexagon(46.0), -14.0, 12.0, CONCRETE, taper=0.94)
    b.extrude_poly(hexagon(41.0), 12.0, 16.0, CONCRETE_L)
    b.box((-8, -4, 22.0), (14.0, 10.0, 6.0), CONCRETE_L, bevel=0.25)
    b.box((-8, -4, 31.0), (9.0, 7.0, 3.0), WHITE, bevel=0.2, alpha=MAT_CONCRETE)
    b.box((-8, -4, 32.0), (9.1, 7.1, 0.7), GLASS, alpha=MAT_GLASS)
    b.cyl((22, 16, 18.5), 11.5, 0.8, DARK, 12)
    b.cyl((22, 16, 16.0), 3.0, 2.5, CONCRETE_D, 8)
    lattice(b, (-8, -4, 34.0), (-8, -4, 58.0), 3.4, 1.2, IRON, 5)
    b.box((-8, -4, 59.0), (5.5, 0.5, 1.6), PANEL, (0, 0, 30))
    b.box((0, -47, 0.3), (9.0, 8.0, 1.0), CONCRETE_D)
    b.box((0, -40, 8.0), (2.2, 6.5, 0.5), CONCRETE_D, (38, 0, 0))
    for k, x, y, yaw in around(3, 31.0, 0.5):
        b.cyl((x, y, 16.0), 4.2, 1.4, CONCRETE_D, 10)
        b.box((x, y, 18.4), (2.2, 2.6, 1.0), OLIVE, (0, 0, yaw), taper=0.8)
        a = math.radians(-yaw)
        b.beam((x, y, 18.6), (x + 9 * math.sin(a), y + 9 * math.cos(a), 19.8), 0.3, GUNMETAL, 6)
    if b.mid:
        for x in (-7.0, 7.0):
            for y in (-52.0, -42.0):
                b.cyl((x, y, -14.0), 0.8, 14.5, IRON, 6)
        b.box((22, 16, 19.32), (0.6, 4.0, 0.03), WHITE)
        b.box((18.5, 16, 19.32), (0.6, 4.0, 0.03), WHITE)
        b.box((20.25, 16, 19.32), (1.6, 0.6, 0.03), WHITE)
        b.cyl((14, -20, 16.0), 1.4, 6.0, YELLOW, 8)
        lattice(b, (14, -20, 22.0), (30, -38, 30.0), 1.6, 0.9, YELLOW, 5)
        b.box((18, -2, 18.0), (5.0, 6.0, 2.0), PANEL_D, bevel=0.15)
        b.cyl((-26, 14, 16.0), 3.0, 5.0, WHITE, 10)
        b.ball((-26, 14, 21.0), 3.0, WHITE, 10, dome=True)
    if b.fine:
        pts = hexagon(40.5)
        for k in range(6):
            railing(b, (*pts[k], 16.0), (*pts[(k + 1) % 6], 16.0), 1.1, 5)
        for x in (-18.0, -13.0, -8.0, -3.0, 2.0):
            b.box((x, 6.02, 22.5), (1.3, 0.05, 0.9), GLASS, alpha=MAT_GLASS)
        b.decal((-8, 6.3, 25.5), (2.4, 1.2), (-90, 0, 0), (1, 0))


def rig_platform(b: KitMesh, v: int):
    """Satellite platform, deck top +34 m, legs to -30 m: v=0 four-leg production deck 28 m, v=1 wellhead tower 16 m."""
    if v == 0:
        legs = [(x, y) for x in (-11.0, 11.0) for y in (-11.0, 11.0)]
        for x, y in legs:
            b.cyl((x, y, -30.0), 1.4, 63.2, IRON, 8)
        b.box((0, 0, 33.2), (14.0, 14.0, 0.8), PANEL_D)
        b.box((-5, -4, 37.0), (6.0, 5.0, 3.0), WHITE, bevel=0.15, alpha=MAT_CONCRETE)
        b.box((6, 6, 36.0), (4.5, 5.0, 2.0), STEEL, bevel=0.1)
        b.cyl((16, -14, 36.6), 7.0, 0.5, DARK, 8, rot=(0, 0, 22.5))
        b.beam((12, -11, 33.0), (16, -14, 36.6), 0.7, IRON, 4)
        if b.mid:
            for i in range(4):
                (x0, y0), (x1, y1) = legs[(0, 1, 3, 2)[i]], legs[(1, 3, 2, 0)[i]]
                b.beam((x0, y0, 3.0), (x1, y1, 31.0), 0.5, IRON, 4)
                b.beam((x1, y1, 3.0), (x0, y0, 31.0), 0.5, IRON, 4)
            b.cyl((-10, 10, 34.0), 1.0, 5.0, YELLOW, 8)
            lattice(b, (-10, 10, 39.0), (-26, 18, 46.0), 1.2, 0.7, YELLOW, 5)
            b.beam((10, -3, 34.0), (10, -3, 46.0), 0.35, STEEL, 5)
            b.box((0, -14.6, 1.5), (5.0, 1.2, 0.3), RUST)
        if b.fine:
            for a, c in (((-14, -14), (14, -14)), ((14, -14), (14, 14)), ((14, 14), (-14, 14)), ((-14, 14), (-14, -14))):
                railing(b, (*a, 34.0), (*c, 34.0), 1.1, 5)
            ladder(b, (0, -14.05, 1.8), 31.0, 180, rungs=20)
        return
    for sx in (-1, 1):
        for sy in (-1, 1):
            b.beam((sx * 8.5, sy * 8.5, -30.0), (sx * 5.5, sy * 5.5, 33.2), 0.9, IRON, 6)
    b.box((0, 0, 33.5), (8.0, 8.0, 0.5), PANEL_D)
    b.box((0, 0, 24.0), (6.6, 6.6, 0.35), PANEL_D)
    for x, y in ((-2.5, -2.5), (2.5, -2.5), (-2.5, 2.5), (2.5, 2.5)):
        b.beam((x, y, -30.0), (x, y, 34.0), 0.4, RUST, 5)
        b.cyl((x, y, 34.0), 0.5, 2.6, RED, 6)
        if b.mid:
            b.box((x, y, 35.6), (1.1, 0.25, 0.25), RED)
    b.box((5, 0, 35.6), (2.0, 3.0, 1.6), WHITE, bevel=0.1, alpha=MAT_CONCRETE)
    if b.mid:
        for s in (-1, 1):
            b.beam((s * 7.6, -7.6, 0.0), (-s * 6.0, -6.0, 23.0), 0.4, IRON, 4)
            b.beam((s * 7.6, 7.6, 0.0), (-s * 6.0, 6.0, 23.0), 0.4, IRON, 4)
        b.beam((-6, 6, 34.0), (-6, 6, 44.0), 0.15, IRON, 4)
        b.box((-6, 6, 44.2), (0.3, 0.3, 0.3), LAMP_GLOW)
    if b.fine:
        for a, c in (((-8, -8), (8, -8)), ((8, -8), (8, 8)), ((8, 8), (-8, 8)), ((-8, 8), (-8, -8))):
            railing(b, (*a, 34.0), (*c, 34.0), 1.1, 3)


def rig_bridge(b: KitMesh, v: int):
    """60 m truss footbridge between platforms, along X, walkway at +34 m (stand it at sea level)."""
    lattice(b, (-30, 0, 35.6), (30, 0, 35.6), 3.2, 3.2, IRON, 10)
    b.box((0, 0, 34.05), (30.0, 1.4, 0.08), PANEL_D)
    if b.mid:
        b.beam((-30, 1.2, 34.5), (30, 1.2, 34.5), 0.22, YELLOW, 5)
        b.beam((-30, -1.2, 34.4), (30, -1.2, 34.4), 0.16, STEEL, 4)
    if b.fine:
        for x in (-30.0, 30.0):
            b.box((x, 0, 35.6), (0.2, 1.8, 1.8), IRON)


def _ship_hull(b: KitMesh, stations, hull_col, deck_col, boot_col=RED_D):
    """Hull from (y, half_beam, deck_z, keel_z) stations, bow +Y: topsides on the 'hull' cell tinted hull_col,
    boot-topping below +1 m, deck on the 'deck' cell tinted deck_col."""
    rings = [[(hb, y, top), (hb, y, 1.0), (hb * 0.8, y, keel), (-hb * 0.8, y, keel), (-hb, y, 1.0), (-hb, y, top)]
             for y, hb, top, keel in stations]
    for k in range(len(rings) - 1):
        r0, r1 = rings[k], rings[k + 1]
        inside = (0, (stations[k][0] + stations[k + 1][0]) * 0.5, 2.0)
        for i, (cell, col) in enumerate((("hull", hull_col), ("plain", boot_col), ("plain", boot_col), ("plain", boot_col), ("hull", hull_col))):
            b.atlas(cell)
            b.quad([r0[i + 1], r1[i + 1], r1[i], r0[i]], col, away=inside)
        b.atlas("deck")
        b.quad([r0[5], r0[0], r1[0], r1[5]], deck_col, away=(0, inside[1], -60))
    b.atlas("plain")
    b.quad(rings[0], hull_col, away=(0, stations[0][0] + 10, 2))
    b.quad(rings[-1], hull_col, away=(0, stations[-1][0] - 10, 2))


def _accommodation(b: KitMesh, y, deck, beam, funnel_col):
    """Aft house: three decks of windows, bridge wings, funnel, masts."""
    b.atlas("superstructure")
    b.box((0, y, deck + 8.0), (beam * 0.82, 7.0, 8.0), ATLAS_W)
    b.box((0, y + 1.5, deck + 18.2), (beam + 1.5, 4.5, 2.2), ATLAS_W)
    b.atlas("plain")
    b.box((0, y, deck + 16.1), (beam * 0.86, 7.4, 0.15), PANEL)
    b.box((0, y + 1.5, deck + 20.5), (beam + 1.7, 4.8, 0.15), PANEL)
    b.box((0, y - 10.5, deck + 9.0), (3.2, 3.2, 9.0), funnel_col, taper=0.85)
    b.box((0, y - 10.5, deck + 17.0), (3.0, 3.0, 0.8), BLACK)
    if b.mid:
        b.beam((0, y + 1.5, deck + 20.6), (0, y + 1.5, deck + 30.0), 0.3, WHITE, 5)
        b.box((0, y + 1.5, deck + 27.0), (3.0, 0.2, 0.2), WHITE)
        for sx in (-1, 1):
            b.box((sx * beam * 0.7, y - 4, deck + 3.0), (1.3, 4.0, 1.4), ORANGE, bevel=0.3)
    if b.fine:
        b.ball((0, y + 1.5, deck + 30.6), 1.2, WHITE, 8)
        railing(b, (-beam - 1.5, y + 6.0, deck + 20.6), (beam + 1.5, y + 6.0, deck + 20.6), 1.1, 8)


def cargo_ship(b: KitMesh, v: int):
    """Deep-sea ships afloat, bow +Y, waterline z = 0: v=0 container ship 190 m, v=1 bulk carrier 170 m, v=2 tanker 210 m."""
    rng = random.Random(900 + v)
    if v == 0:
        st = [(-95, 12.0, 13.0, -4.0), (-84, 15.0, 12.5, -9.0), (58, 15.0, 12.5, -9.0), (82, 9.5, 13.5, -8.0), (95, 0.4, 15.0, -2.0)]
        _ship_hull(b, st, NAVY_BLUE, MAROON)
        _accommodation(b, -72.0, 12.5, 15.0, NAVY_BLUE)
        b.atlas("containers")
        for k in range(6):
            y, h = -50 + k * 21.5, rng.choice((8.0, 10.5, 13.0))
            half_x = 13.6 if k < 5 else 9.5
            b.box((0, y, 12.5 + h * 0.5), (half_x, 10.0, h * 0.5), ATLAS_W)
        b.atlas("plain")
        b.box((0, 86, 14.6), (4.0, 5.0, 1.0), WHITE)
        if b.mid:
            b.beam((0, 88, 15.0), (0, 88, 26.0), 0.3, WHITE, 5)
        return
    if v == 1:
        st = [(-85, 11.0, 12.0, -4.0), (-75, 13.5, 11.5, -10.0), (55, 13.5, 11.5, -10.0), (74, 9.0, 12.5, -9.0), (85, 0.4, 14.0, -2.0)]
        _ship_hull(b, st, HULL_D, RED_D)
        _accommodation(b, -64.0, 11.5, 13.5, HULL_D)
        for k in range(5):
            y = -42 + k * 22.0
            b.atlas("hatch")
            b.box((0, y, 12.6), (10.0, 8.5, 1.1), ATLAS_W)
            b.atlas("plain")
            if k < 4:
                b.cyl((0, y + 11, 11.5), 1.3, 12.0, YELLOW, 8)
                b.box((0, y + 11, 24.2), (1.8, 1.8, 1.0), YELLOW)
                if b.mid:
                    b.beam((0, y + 11, 24.5), ((-1) ** k * 9.0, y + 24, 20.0), 0.45, YELLOW, 4)
        b.box((0, 77, 13.4), (4.0, 5.0, 0.9), RED_D)
        return
    st = [(-105, 13.0, 13.5, -4.0), (-93, 17.0, 13.0, -11.0), (70, 17.0, 13.0, -11.0), (92, 10.5, 14.0, -10.0), (105, 0.4, 15.5, -2.0)]
    _ship_hull(b, st, RUST, GREEN_D)
    _accommodation(b, -82.0, 13.0, 17.0, RUST)
    b.atlas("plain")
    for x in (-2.2, 0.0, 2.2):
        b.beam((x, -66, 15.2), (x, 82, 15.2), 0.55, STEEL if x else RED, 6)
    b.box((0, 8, 14.2), (1.2, 74.0, 0.12), PANEL)
    b.box((0, 4, 15.6), (17.0, 2.2, 0.8), STEEL)
    for y in (-40.0, 4.0, 48.0):
        b.box((0, y, 14.0), (3.4, 0.5, 1.0), PANEL_D)
    if b.mid:
        for sx in (-1, 1):
            for y in (2.0, 6.0):
                b.cyl((sx * 16.0, y, 15.0), 0.5, 1.6, RED, 6)
            b.cyl((sx * 9.0, 30, 13.0), 0.9, 7.0, YELLOW, 6)
            b.beam((sx * 9.0, 30, 19.5), (sx * 15.0, 12, 17.0), 0.3, YELLOW, 4)
        b.beam((0, 98, 15.0), (0, 98, 24.0), 0.3, WHITE, 5)


def fishing_boat(b: KitMesh, v: int):
    """Inshore fishing boats afloat, bow +Y: v=0 12 m open caique with a small wheelhouse, v=1 22 m trawler with gantry."""
    if v == 0:
        st = [(-6.0, 1.5, 1.3, 0.1), (-3.0, 2.1, 1.2, -0.5), (1.5, 2.0, 1.3, -0.5), (4.6, 1.1, 1.6, -0.1), (6.2, 0.1, 1.9, 0.5)]
        _hull_loft(b, st, WHITE, RED_D, WOOD)
        b.box((0, -3.4, 2.0), (1.1, 1.3, 0.8), BLUE, bevel=0.05)
        b.box((0, -3.4, 2.86), (1.3, 1.5, 0.06), WHITE)
        b.box((0, 0.0, 1.32), (2.02, 4.6, 0.09), BLUE)
        if b.mid:
            b.box((0, -2.08, 2.2), (0.9, 0.05, 0.35), GLASS, alpha=MAT_GLASS)
            b.beam((0, 1.2, 1.3), (0, 1.2, 5.2), 0.07, WOOD, 4)
            b.box((0.8, 2.6, 1.6), (0.5, 0.7, 0.3), ORANGE)
        return
    st = [(-11.0, 2.6, 2.6, 0.2), (-7.0, 3.4, 2.4, -1.2), (2.0, 3.4, 2.5, -1.2), (8.0, 2.2, 3.0, -0.6), (11.0, 0.12, 3.6, 0.8)]
    _hull_loft(b, st, GREEN_D, RED_D, WOOD_D)
    b.box((0, 4.0, 4.2), (2.4, 2.6, 1.7), WHITE, bevel=0.08)
    b.box((0, 4.0, 6.0), (2.6, 2.8, 0.1), PANEL_D)
    for sx in (-1, 1):
        b.beam((sx * 2.6, -8.5, 2.5), (sx * 1.2, -8.5, 8.0), 0.14, IRON, 4)
    b.beam((-1.2, -8.5, 8.0), (1.2, -8.5, 8.0), 0.14, IRON, 4)
    if b.mid:
        b.box((0, 6.62, 4.7), (2.0, 0.05, 0.5), GLASS, alpha=MAT_GLASS)
        b.beam((0, 1.0, 6.0), (0, 1.0, 10.5), 0.1, IRON, 4)
        b.beam((0, 1.0, 7.0), (0, -7.5, 5.0), 0.08, IRON, 3)
        b.cyl((-1.0, -4.5, 3.2), 0.8, 2.0, ORANGE, 8, rot=(0, 90, 0))
    if b.fine:
        b.box((1.6, -1.0, 2.9), (0.6, 0.9, 0.4), BLUE)
        b.box((-1.5, -1.5, 2.9), (0.5, 0.5, 0.4), WOOD)


KINDS = (
    ("breakwater", breakwater, 3, 1, "l", "m"),
    ("quay", quay, 2, 1, "l", "m"),
    ("gantry_crane", gantry_crane, 1, 1, "l", "m"),
    ("coastal_gun", coastal_gun, 2, 1, "m", "m"),
    ("sea_fortress", sea_fortress, 1, 1, "l", "m"),
    ("rig_platform", rig_platform, 2, 1, "l", "m"),
    ("rig_bridge", rig_bridge, 1, 1, "l", "m"),
    ("cargo_ship", cargo_ship, 3, 1, "l", "a"),
    ("fishing_boat", fishing_boat, 2, 0, "m", "m"),
)
