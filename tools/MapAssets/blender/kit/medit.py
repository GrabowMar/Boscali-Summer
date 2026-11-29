"""Mediterranean and North African town kinds (14 kinds, 26 shapes). Front doors face +Y; walls run along X.

Atlas kinds (med_house, townhouse, mosque, resort_hotel) take their openings and roof tiles from the kit atlas;
the others are vertex colour over the game's surfaces.
"""

import math
import random

from .builder import KitMesh, around, door, rubble, window
from .palette import *  # noqa: F401,F403


def _block(b: KitMesh, c, half, wall, roof="roof_flat", tint=ATLAS_W, parapet=0.35):
    """An atlas building block: walls on one cell, a flat roof slab on another. c is the centre of the base."""
    b.atlas(wall)
    b.box((c[0], c[1], c[2] + half[2]), half, tint)
    b.atlas(roof)
    b.box((c[0], c[1], c[2] + 2 * half[2] + parapet * 0.5), (half[0] + 0.12, half[1] + 0.12, parapet * 0.5), tint)
    b.atlas("plain")


def _tiled(b: KitMesh, c, half, wall, rise, hip=False, axis='x'):
    """An atlas block under a terracotta roof. c is the centre of the base, half[2] the half wall height."""
    b.atlas(wall)
    b.box((c[0], c[1], c[2] + half[2]), half, ATLAS_W)
    b.atlas("roof_terracotta")
    top = (c[0], c[1], c[2] + 2 * half[2])
    if hip:
        b.hip_roof(top, (half[0], half[1], rise), ATLAS_W, overhang=0.4)
    else:
        b.gable_roof(top, (half[0], half[1], rise), ATLAS_W, ridge_axis=axis, overhang=0.4)
    b.atlas("plain")


def med_house(b: KitMesh, v: int):
    """Whitewashed flat-roofed island houses: v=0 single cube with roof hut, v=1 two-storey L with terrace, v=2 walled yard."""
    if v == 0:
        _block(b, (0, 0, 0), (4.5, 3.6, 1.7), "wall_white")
        _block(b, (-2.4, -1.4, 3.75), (1.6, 1.6, 1.1), "wall_plain", parapet=0.2)
        if b.mid:
            for k in range(6):  # outside stair up to the roof
                top = (k + 1) * 0.56
                b.box((5.3, 2.8 - k * 1.0, top * 0.5), (0.8, 0.5, top * 0.5), WHITEWASH)
        if b.fine:
            for x in (0.8, 3.8):
                for y in (-0.6, 2.8):
                    b.beam((x, y, 3.75), (x, y, 5.9), 0.07, WOOD, 3)
            b.box((2.3, 1.1, 5.95), (1.8, 2.0, 0.05), WOOD)
        return
    if v == 1:
        _block(b, (-1.5, 0, 0), (4.0, 3.5, 3.2), "wall_white")
        _block(b, (4.2, 0.8, 0), (2.4, 2.7, 1.7), "wall_plain")
        if b.mid:
            b.box((4.2, 3.4, 3.9), (2.4, 0.08, 0.45), WHITEWASH)
            b.box((6.55, 0.8, 3.9), (0.08, 2.7, 0.45), WHITEWASH)
            b.box((-1.5, 3.9, 3.3), (1.4, 0.5, 0.08), BLUE)
        if b.fine:
            b.cyl((5.0, 1.5, 3.75), 0.4, 0.6, TERRACOTTA, 6)
            b.box((-4.6, -2.6, 7.2), (0.4, 0.4, 0.6), WHITEWASH)
        return
    _block(b, (-3.0, -2.0, 0), (4.2, 3.4, 1.8), "wall_white")
    _block(b, (3.6, -2.6, 0), (2.6, 2.8, 2.9), "wall_plain")
    for x, y, hx, hy in ((0.5, 5.0, 7.7, 0.2), (8.0, 1.6, 0.2, 3.6), (-7.0, 3.2, 0.2, 2.0)):
        b.box((x, y, 0.85), (hx, hy, 1.0), WHITEWASH)
    if b.mid:
        b.box((1.0, 5.22, 1.0), (0.7, 0.06, 0.95), BLUE)
        b.cyl((4.5, 2.0, 0), 0.7, 0.5, TERRACOTTA, 6)
    if b.fine:
        b.rock((4.5, 2.0, 1.0), 0.9, OLIVE_LEAF, 5, (1, 1, 0.8), alpha=1.0)


def townhouse(b: KitMesh, v: int):
    """White-walled town houses under terracotta roofs: v=0 three-storey gabled, v=1 terrace of two, v=2 corner house with turret."""
    if v == 0:
        _tiled(b, (0, 0, 0), (3.6, 4.5, 4.6), "townhouse", 2.0, axis='x')
        b.box((2.0, -2.0, 10.6), (0.4, 0.4, 0.9), WHITEWASH)
        if b.mid:
            b.box((0, 4.9, 3.3), (1.6, 0.4, 0.06), IRON)
        return
    if v == 1:
        _tiled(b, (-3.8, 0, 0), (3.8, 4.4, 4.4), "townhouse", 1.9, hip=True)
        _tiled(b, (3.6, -0.4, 0), (3.6, 4.0, 3.2), "townhouse", 1.7, axis='x')
        if b.mid:
            b.box((-1.5, 0, 9.9), (0.35, 0.35, 0.8), WHITEWASH)
            b.box((3.6, 3.9, 2.9), (1.8, 0.4, 0.06), IRON)
        return
    _tiled(b, (0, 0, 0), (5.0, 4.2, 4.0), "townhouse", 1.9, hip=True)
    _tiled(b, (-5.2, 3.0, 0), (1.9, 1.9, 5.6), "wall_plain", 1.6, hip=True)
    if b.mid:
        b.box((1.5, 4.5, 4.2), (2.4, 0.5, 0.08), IRON)
        b.box((1.5, 4.95, 4.7), (2.4, 0.04, 0.45), IRON)
    if b.fine:
        b.box((3.4, -1.8, 9.3), (0.4, 0.4, 0.9), WHITEWASH)


def courtyard_house(b: KitMesh, v: int):
    """Mud-brick courtyard houses (16-20 m): v=0 single storey, v=1 with a corner tower room, v=2 two-storey street wing."""
    wall, dark = (MUD, MUD_D) if v != 1 else (SANDSTONE, SAND_D)
    h = 3.6
    wings = [(0, 7.0, 9.0, 2.0, h + (3.0 if v == 2 else 0.0)), (0, -7.0, 9.0, 2.0, h), (-7.0, 0, 2.0, 5.0, h), (7.0, 0, 2.0, 5.0, h * 0.85)]
    for x, y, hx, hy, top in wings:
        b.box((x, y, top * 0.5 - 0.1), (hx, hy, top * 0.5 + 0.1), wall, taper=0.97, alpha=MAT_CONCRETE)
        b.box((x, y, top + 0.15), (hx + 0.1, hy + 0.1, 0.2), dark, alpha=MAT_CONCRETE)
    b.box((0, 0, 0.05), (5.0, 5.0, 0.1), SAND_D)
    if v == 1:
        b.box((-7.0, 7.0, 3.6), (2.3, 2.3, 3.8), wall, taper=0.92, alpha=MAT_CONCRETE)
        b.box((-7.0, 7.0, 7.5), (2.3, 2.3, 0.2), dark, alpha=MAT_CONCRETE)
    if b.mid:
        door(b, (0, 9.02, 1.2), 1.3, 2.3, 0, frame_col=WOOD_D)
        for x in (-5.5, 5.5):
            b.box((x, 9.02, 2.5), (0.35, 0.06, 0.5), BLACK)
        if v == 2:
            for x in (-6.0, -2.0, 2.0, 6.0):
                b.box((x, 9.02, 5.2), (0.45, 0.06, 0.6), BLACK)
    if b.fine:
        b.cyl((2.0, -1.5, 0.1), 0.9, 0.7, STONE, 8)
        for x in (-8.0, -4.0, 4.0, 8.0):
            b.beam((x, 8.9, h - 0.4), (x, 9.6, h - 0.4), 0.07, WOOD, 3)


def mosque(b: KitMesh, v: int):
    """v=0 town mosque: tiled prayer hall 18 m, turquoise dome, 20 m minaret; v=1 village mosque with a square minaret."""
    if v == 0:
        _block(b, (0, 0, 0), (9.0, 9.0, 3.6), "mosque_tile")
        b.cyl((0, 0, 7.5), 5.4, 1.6, WHITEWASH, 12)
        b.atlas("dome")
        b.ball((0, 0, 9.1), 5.2, TURQUOISE, 14, scale=(1, 1, 0.9), dome=True)
        b.atlas("plain")
        b.cyl((11.5, 7.0, -0.2), 1.5, 15.0, WHITEWASH, 10, r2=1.25)
        b.annulus((11.5, 7.0, 14.6), 1.2, 2.1, 0.3, WHITEWASH, 10)
        b.cyl((11.5, 7.0, 14.9), 1.0, 3.0, WHITEWASH, 8)
        b.cyl((11.5, 7.0, 17.9), 1.25, 2.6, TURQUOISE, 8, r2=0.08)
        if b.mid:
            b.beam((0, 0, 13.6), (0, 0, 15.4), 0.08, YELLOW, 4)
            for x, y, hx, hy in ((0, 14.5, 9.0, 0.25), (-9.0, 11.8, 0.25, 2.9), (9.0, 11.8, 0.25, 2.9)):
                b.box((x, y, 1.1), (hx, hy, 1.2), WHITEWASH)
        if b.fine:
            for k, x, y, yaw in around(4, 7.0, 0.78):
                b.ball((x, y, 7.55), 1.2, WHITEWASH, 8, dome=True)
        return
    _block(b, (0, 0, 0), (5.5, 4.5, 2.6), "mosque_tile")
    b.atlas("dome")
    b.ball((0, 0, 5.5), 2.8, ATLAS_W, 12, scale=(1, 1, 0.85), dome=True)
    b.atlas("wall_plain")
    b.box((-4.2, 3.2, 5.5), (1.3, 1.3, 5.7), ATLAS_W, taper=0.9)
    b.atlas("plain")
    b.box((-4.2, 3.2, 11.4), (1.5, 1.5, 0.15), WHITEWASH)
    b.box((-4.2, 3.2, 12.3), (0.8, 0.8, 0.8), WHITEWASH)
    b.ball((-4.2, 3.2, 13.1), 0.85, TURQUOISE, 8, dome=True)


def mud_fort(b: KitMesh, v: int):
    """Desert ksar 44 m square: battered mud walls, four corner towers, gate on +Y, keep and store inside."""
    for x, y, hx, hy in ((0, 20, 20.0, 1.4), (0, -20, 20.0, 1.4), (20, 0, 1.4, 20.0), (-20, 0, 1.4, 20.0)):
        b.box((x, y, 3.9), (hx, hy, 4.1), MUD, taper=(1.0, 0.7) if hx > hy else (0.7, 1.0), alpha=MAT_CONCRETE)
    for sx in (-1, 1):
        for sy in (-1, 1):
            b.box((sx * 20, sy * 20, 5.4), (3.4, 3.4, 5.6), MUD, taper=0.82, alpha=MAT_CONCRETE)
            if b.mid:
                for k, x, y, yaw in around(4, 2.3, 0.78):
                    b.box((sx * 20 + x, sy * 20 + y, 11.4), (0.5, 0.5, 0.5), MUD_D, alpha=MAT_CONCRETE)
    b.box((0, 20.5, 4.8), (4.0, 2.2, 5.0), MUD, taper=0.9, alpha=MAT_CONCRETE)
    b.box((0, 22.6, 2.2), (1.6, 0.3, 2.3), BLACK)
    b.box((-8, -8, 4.5), (6.0, 5.0, 4.6), MUD, taper=0.92, alpha=MAT_CONCRETE)
    b.box((9, -11, 2.0), (5.0, 4.0, 2.1), MUD_D, alpha=MAT_CONCRETE)
    if b.mid:
        b.box((-8, -8, 9.3), (6.0, 5.0, 0.25), MUD_D, alpha=MAT_CONCRETE)
        b.box((10, 8, 1.5), (4.0, 6.0, 1.6), MUD_D, alpha=MAT_CONCRETE)
    if b.fine:
        for x in (-12.0, -4.0, 4.0, 12.0):  # wall merlons: LOD0 only, the towers keep theirs at LOD1
            for sy in (-1, 1):
                b.box((x, sy * 20, 8.3), (1.6, 0.9, 0.45), MUD_D, alpha=MAT_CONCRETE)
        b.cyl((2, 2, 0), 1.2, 0.8, STONE, 8)
        for x in (-10.0, -6.0):
            b.box((x, -2.95, 6.5), (0.4, 0.06, 0.6), BLACK)
        for z in (3.0, 6.0, 9.0):
            for sx in (-1, 1):
                b.beam((sx * 17.2, 22.9, z), (sx * 17.2, 23.6, z), 0.08, WOOD_D, 3)


def monastery(b: KitMesh, v: int):
    """Hill monastery 34 m: domed church, bell tower, two cell wings round a yard, perimeter wall."""
    b.box((0, 0, 4.0), (4.5, 9.0, 4.2), PLASTER_W, alpha=MAT_CONCRETE)
    b.gable_roof((0, 0, 8.2), (4.5, 9.0, 2.2), TILE, ridge_axis='y', overhang=0.4)
    b.cyl((0, 2.0, 9.0), 3.0, 2.2, PLASTER_W, 10, alpha=MAT_CONCRETE)
    b.ball((0, 2.0, 11.2), 3.1, TILE, 12, scale=(1, 1, 0.85), dome=True)
    b.box((6.2, 8.0, 8.5), (2.0, 2.0, 8.7), STONE, taper=0.92, alpha=MAT_ROCK)
    b.hip_roof((6.2, 8.0, 17.2), (1.9, 1.9, 2.4), TILE, ridge_ratio=0.02, overhang=0.35)
    b.box((-11, -6, 2.6), (3.0, 10.0, 2.8), PLASTER, alpha=MAT_CONCRETE)
    b.gable_roof((-11, -6, 5.4), (3.0, 10.0, 1.5), TILE, ridge_axis='y', overhang=0.35)
    b.box((2, -14, 2.6), (10.0, 3.0, 2.8), PLASTER, alpha=MAT_CONCRETE)
    b.gable_roof((2, -14, 5.4), (10.0, 3.0, 1.5), TILE, ridge_axis='x', overhang=0.35)
    if b.mid:
        for x, y, hx, hy in ((0, 17, 15.0, 0.4), (15, 0, 0.4, 17.0), (-15, 8, 0.4, 9.0)):
            b.box((x, y, 1.3), (hx, hy, 1.5), STONE, alpha=MAT_ROCK)
        door(b, (0, 9.02, 1.5), 1.6, 2.8, 0, frame_col=WOOD_D)
        for z in (11.0, 14.0):
            b.box((6.2, 10.02, z), (0.5, 0.06, 0.8), BLACK)
        b.beam((0, 2.0, 13.7), (0, 2.0, 15.5), 0.07, IRON, 3)
        b.box((0, 2.0, 15.0), (0.5, 0.06, 0.06), IRON)
    if b.fine:
        for y in (-13.0, -9.0, -5.0, -1.0):
            window(b, (-7.98, y, 3.0), 0.8, 1.0, -90, frame_col=WOOD_D, sill=False)
        for x in (-4.0, 0.0, 4.0, 8.0):
            window(b, (x, -10.98, 3.0), 0.8, 1.0, 0, frame_col=WOOD_D, sill=False)
        b.rock((8, -4, 2.0), 2.4, CYPRESS, 3, (0.5, 0.5, 2.4), alpha=MAT_GABION)


def _merlons(b: KitMesh, x0, x1, y, z, n):
    for k in range(n):
        x = x0 + (x1 - x0) * (k + 0.5) / n
        b.box((x, y, z + 0.6), ((x1 - x0) / n * 0.3, 0.4, 0.6), SANDSTONE, alpha=MAT_ROCK)


def city_wall(b: KitMesh, v: int):
    """Old town wall along X, outer face +Y, walkway at +9 m: v=0 curtain 60 m, v=1 square tower with stubs (24 m),
    v=2 gatehouse with twin towers (36 m, opening 6 x 7 m along Y)."""
    def curtain(x0, x1):
        b.box(((x0 + x1) * 0.5, 0, 4.4), ((x1 - x0) * 0.5, 2.0, 4.6), SANDSTONE, taper=(1.0, 0.8), alpha=MAT_ROCK)
        b.box(((x0 + x1) * 0.5, 1.1, 9.6), ((x1 - x0) * 0.5, 0.4, 0.6), SANDSTONE, alpha=MAT_ROCK)
        if b.mid:
            _merlons(b, x0, x1, 1.1, 10.2, max(2, int((x1 - x0) / (4 if b.fine else 8))))

    def tower(x, half, h):
        b.box((x, 1.0, h * 0.5 - 0.1), (half, half, h * 0.5 + 0.1), SANDSTONE, taper=0.9, alpha=MAT_ROCK)
        b.box((x, 1.0, h + 0.3), (half * 0.96, half * 0.96, 0.3), SAND_D, alpha=MAT_ROCK)
        if b.mid:
            for sy in (-1, 1):
                _merlons(b, x - half * 0.9, x + half * 0.9, 1.0 + sy * half * 0.82, h + 0.5, 3)
        if b.fine:
            b.box((x, 1.0 + half * 0.96, h * 0.6), (0.3, 0.08, 0.9), BLACK)

    if v == 0:
        curtain(-30, 30)
        if b.fine:
            for x in (-20.0, 0.0, 20.0):
                b.box((x, 2.4, 3.0), (1.2, 0.8, 3.2), SAND_D, taper=(1.0, 0.4), alpha=MAT_ROCK)
        return
    if v == 1:
        curtain(-12, -4)
        curtain(4, 12)
        tower(0, 4.6, 15.0)
        return
    curtain(-18, -10)
    curtain(10, 18)
    tower(-7.0, 4.0, 14.0)
    tower(7.0, 4.0, 14.0)
    b.box((0, 0.5, 9.5), (3.2, 3.0, 2.5), SANDSTONE, alpha=MAT_ROCK)
    if b.mid:
        b.box((0, 0.5, 12.3), (3.2, 3.0, 0.3), SAND_D, alpha=MAT_ROCK)
        _merlons(b, -3.0, 3.0, 3.1, 12.4, 3)
    if b.fine:
        b.box((0, 3.52, 9.4), (1.2, 0.06, 0.8), RED_D)


def bastion(b: KitMesh, v: int):
    """Ruined star-fort bastion 56 m: arrowhead ramparts with an earth fill, one face breached (point toward +Y)."""
    outer = [(-22, -24), (22, -24), (28, 2), (0, 30), (-28, 2)]
    b.extrude_poly(outer, -0.3, 6.5, STONE_D, taper=0.86, alpha=MAT_ROCK)
    b.extrude_poly([(x * 0.74, y * 0.74 + 0.5) for x, y in outer], 6.4, 8.2, STONE, taper=0.95, cap_top=False, alpha=MAT_ROCK)
    b.extrude_poly([(x * 0.62, y * 0.62 + 0.5) for x, y in outer], 6.4, 7.0, SAND_D)
    b.rock((21, 15, 2.5), 7.5, STONE_D, 61, (1.3, 1.0, 0.6), alpha=MAT_ROCK)
    if b.mid:
        b.box((0, -16, 7.9), (5.0, 3.0, 1.4), STONE, taper=0.85, alpha=MAT_ROCK)
        b.box((0, -12.9, 7.6), (1.0, 0.1, 1.0), BLACK)
        rubble(b, (24, 18, 0.3), 7.0, 62, 6, STONE)
        for x, y, yaw in ((-13, 12, 46), (9, 17, -46)):
            b.beam((x, y, 7.6), (x + 2.6 * math.sin(math.radians(yaw)), y + 2.6, 8.0), 0.3, GUNMETAL, 5)
    if b.fine:
        rubble(b, (16, 9, 6.6), 4.0, 63, 5, STONE_D)
        b.rock((-8, 4, 7.3), 1.6, SCRUB, 64, (1, 1, 0.6), alpha=MAT_GABION)


def resort_hotel(b: KitMesh, v: int):
    """Beach hotels with a pool on the +Y (sea) side: v=0 six-floor slab 60 m, v=1 stepped terraces 48 m."""
    if v == 0:
        _block(b, (0, -6, 0), (30.0, 7.0, 10.5), "hotel", parapet=0.8)
        _block(b, (0, 4.5, 0), (9.0, 4.0, 2.2), "wall_plain")
        _block(b, (22, -6, 21.8), (4.0, 3.0, 1.6), "wall_plain", parapet=0.2)
    else:
        for k, (hx, hy) in enumerate(((24.0, 9.0), (19.0, 7.0), (14.0, 5.0), (9.0, 3.5))):
            _block(b, (0, -8 - k * 1.5, k * 6.0), (hx, hy, 3.0), "hotel", parapet=0.7)
    b.box((0, 20, 0.1), (16.0, 8.0, 0.15), PLASTER)
    b.box((0, 20, 0.2), (11.0, 4.5, 0.1), TURQUOISE, alpha=MAT_GLASS)
    if b.mid:
        b.box((0, 9.2, 3.0), (5.0, 1.6, 0.12), WHITEWASH)
        for x in (-4.5, 4.5):
            b.beam((x, 10.4, 0), (x, 10.4, 3.0), 0.12, WHITEWASH, 4)
        for x in (-13.0, 13.0):
            b.rock((x, 14, 1.2), 1.6, PALM_LEAF, 7 + int(x), (1, 1, 0.8), alpha=MAT_GABION)
    if b.fine:
        for x in (-12.0, -8.0, 8.0, 12.0):
            b.box((x, 26.5, 0.4), (0.4, 0.9, 0.12), WHITEWASH)
        b.box((0, 8.6, 4.6), (3.0, 0.06, 0.5), BLUE)


def beach_umbrellas(b: KitMesh, v: int):
    """Five thatched beach umbrellas with sunbeds on a 12 m patch (scatter, not a collider)."""
    rng = random.Random(410)
    spots = [(-4.0, -1.5), (-0.5, 1.8), (3.6, -0.6), (1.2, -3.6), (-3.0, 3.6)]
    for k, (x, y) in enumerate(spots[:5 if b.mid else 3]):
        col = (SANDBAG, BLUE, RED_D)[k % 3]
        if b.mid:
            b.beam((x, y, 0), (x, y, 2.3), 0.05, WOOD, 3)
        b.cyl((x, y, 2.0), 1.5, 0.6, col, 6, r2=0.06, rot=(rng.uniform(-6, 6), rng.uniform(-6, 6), 0), alpha=MAT_GABION)
        if b.fine:
            for s in (-0.8, 0.8):
                b.box((x + s, y + 0.3, 0.25), (0.32, 0.95, 0.06), WHITE, (8, 0, rng.uniform(-10, 10)))


def airport_terminal(b: KitMesh, v: int):
    """Small civil terminal 72 m: glazed hall, wave roof, landside canopy (-Y), two piers with boarding bridges airside (+Y)."""
    b.box((0, 0, 4.4), (36.0, 11.0, 4.6), PLASTER_W, alpha=MAT_CONCRETE)
    b.box((0, 11.05, 5.0), (33.0, 0.1, 3.2), GLASS_TINT, alpha=MAT_GLASS)
    b.box((0, 0, 9.6), (38.0, 13.5, 0.5), PANEL, (3, 0, 0))
    b.box((0, -13.5, 4.2), (16.0, 3.0, 0.2), PANEL_D)
    b.box((-27, -2, 11.5), (5.0, 5.0, 1.6), PLASTER_W, alpha=MAT_CONCRETE)
    for x in (-16.0, 16.0):
        b.box((x, 19, 5.0), (2.0, 8.0, 1.5), PANEL)
        b.box((x, 26, 2.0), (0.6, 0.6, 2.2), IRON)
    if b.mid:
        b.box((0, -11.05, 3.0), (10.0, 0.1, 2.4), GLASS_TINT, alpha=MAT_GLASS)
        for x in (-14.0, -5.0, 5.0, 14.0):
            b.beam((x, -15.8, 0), (x, -15.8, 4.1), 0.18, STEEL, 5)
        for x in (-33.0, -22.0, -11.0, 0.0, 11.0, 22.0, 33.0):
            b.box((x, 11.2, 5.0), (0.15, 0.15, 3.3), PANEL_D)
        for x in (-16.0, 16.0):
            b.box((x, 19, 5.2), (2.05, 6.0, 0.5), GLASS, alpha=MAT_GLASS)
        b.box((-27, -2, 12.0), (5.05, 5.05, 0.6), GLASS, alpha=MAT_GLASS)
    if b.fine:
        b.box((0, -13.5, 5.2), (6.0, 0.2, 0.7), BLUE)
        for x in (8.0, 20.0):
            b.box((x, 2, 10.6), (2.0, 1.6, 0.7), PANEL_D)
        b.decal((0, -16.6, 4.3), (1.0, 0.1), (90, 0, 0), (0, 0))


def town_hall(b: KitMesh, v: int):
    """Colonial town hall 30 m: portico on +Y, copper dome, slim 26 m clock tower."""
    b.box((0, 0, 4.4), (14.0, 8.0, 4.6), PLASTER, bevel=0.1, alpha=MAT_CONCRETE)
    b.box((0, 0, 9.3), (14.4, 8.4, 0.35), PLASTER_W, alpha=MAT_CONCRETE)
    b.box((0, 9.5, 0.3), (7.0, 1.8, 0.4), CONCRETE)
    b.box((0, 9.5, 7.4), (7.0, 1.8, 0.6), PLASTER_W, alpha=MAT_CONCRETE)
    b.gable_roof((0, 9.5, 8.0), (7.0, 1.8, 1.6), PLASTER_W, ridge_axis='y', overhang=0.2, alpha=MAT_CONCRETE)
    b.cyl((0, -1, 9.6), 4.4, 2.4, PLASTER_W, 12, alpha=MAT_CONCRETE)
    b.ball((0, -1, 12.0), 4.3, COPPER_OX, 14, scale=(1, 1, 0.9), dome=True)
    b.box((10.5, -4, 13.0), (1.7, 1.7, 13.2), PLASTER, taper=0.94, alpha=MAT_CONCRETE)
    b.hip_roof((10.5, -4, 26.2), (1.6, 1.6, 3.4), COPPER_OX, ridge_ratio=0.02, overhang=0.3)
    for x in ((-6.0, -2.0, 2.0, 6.0) if b.mid else (-6.0, 6.0)):
        b.cyl((x, 10.6, 0.7), 0.5, 6.1, PLASTER_W, 8, alpha=MAT_CONCRETE)
    if b.mid:
        door(b, (0, 8.02, 2.4), 2.2, 3.6, 0, frame_col=WOOD_D)
        for x in (-11.0, -7.0, 7.0, 11.0):
            for z in (2.6, 6.2):
                window(b, (x, 8.02, z), 1.2, 1.8, 0, frame_col=PLASTER_W)
        b.cyl((10.5, -2.3, 21.5), 1.0, 0.1, WHITE, 8, rot=(-90, 0, 0))
        b.beam((0, -1, 15.8), (0, -1, 18.5), 0.08, IRON, 3)
    if b.fine:
        for x in (-11.0, -6.0, -1.0, 4.0):
            window(b, (x, -8.02, 6.2), 1.2, 1.8, 180, frame_col=PLASTER_W, sill=False)
        b.box((0.95, -1, 17.9), (0.9, 0.04, 0.55), RED)


def vineyard_rows(b: KitMesh, v: int):
    """Vine rows on a 24 m patch, rows along X: v=0 eight full rows, v=1 six broken rows with gaps."""
    rng = random.Random(520 + v)
    rows = 8 if v == 0 else 6
    for k in range(rows):
        y = (k - (rows - 1) * 0.5) * (24.0 / rows)
        spans = [(-12.0, 12.0)] if v == 0 else [(-12.0, rng.uniform(-5, 0)), (rng.uniform(2, 6), 12.0)][:rng.choice((1, 2, 2))]
        for x0, x1 in spans:
            b.box(((x0 + x1) * 0.5, y, 0.6), ((x1 - x0) * 0.5, 0.4, 0.7), VINE if k % 2 else mul_rgb(VINE, 0.88), taper=(1.0, 0.7), alpha=MAT_GABION)
            if b.fine:
                for x in (x0, x1):
                    b.box((x, y, 0.8), (0.05, 0.05, 0.9), WOOD)


def dry_stone_wall(b: KitMesh, v: int):
    """Field wall 1.2 m high along X: v=0 straight 12 m, v=1 12 m with a tumbled gap."""
    spans = [(-6.0, 6.0)] if v == 0 else [(-6.0, -0.8), (1.6, 6.0)]
    for x0, x1 in spans:
        b.box(((x0 + x1) * 0.5, 0, 0.5), ((x1 - x0) * 0.5, 0.4, 0.7), STONE, taper=(1.0, 0.7), alpha=MAT_ROCK)
    if v == 1 and b.mid:
        rubble(b, (0.4, 0.3, 0.1), 1.3, 77, 4 if b.fine else 2, STONE_D)
    if b.fine:
        for k, x in enumerate((-4.5, -2.0, 3.0, 5.0)):
            b.rock((x, 0, 1.2), 0.32, STONE_D, 70 + k, (1.3, 0.9, 0.6), alpha=MAT_ROCK)


KINDS = (
    ("med_house", med_house, 3, 1, "l", "a"),
    ("townhouse", townhouse, 3, 1, "l", "a"),
    ("courtyard_house", courtyard_house, 3, 1, "l", "m"),
    ("mosque", mosque, 2, 1, "l", "a"),
    ("mud_fort", mud_fort, 1, 1, "l", "m"),
    ("monastery", monastery, 1, 1, "l", "m"),
    ("city_wall", city_wall, 3, 1, "l", "m"),
    ("bastion", bastion, 1, 1, "l", "m"),
    ("resort_hotel", resort_hotel, 2, 1, "l", "a"),
    ("beach_umbrellas", beach_umbrellas, 1, 0, "s", "m"),
    ("airport_terminal", airport_terminal, 1, 1, "l", "m"),
    ("town_hall", town_hall, 1, 1, "l", "m"),
    ("vineyard_rows", vineyard_rows, 2, 0, "m", "m"),
    ("dry_stone_wall", dry_stone_wall, 2, 0, "m", "m"),
)
