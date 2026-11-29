"""Stilt house: thatched palafito dwellings of Los Palafitos, shot-up and abandoned (WP7 story kinds).

Parts breakdown (real-world metres, anymachine method), 'm' solid, LOD0 <= 260 tris:
  v0 house over water: deck 3.4 x 3.0 x 0.14 at z 1.5 on 6 piles (0.1 r, down to -1.2 below the waterline);
     woven timber walls 2.6 x 2.2 x 1.9; thatch gable 2.6+0.9 eave overhang, ridge 4.6 m; door 0.8 x 1.4 facing +y;
     boarded dock 1.4 x 3.0 at z 0.5 on 4 piles; ladder 1.0 m rise from dock to deck.
  v1 hut on land: floor 2.8 x 2.4 at z 0.7 on 6 short stilts (0.7 m); walls 2.4 x 2.0 x 1.7; thatch gable ridge along x,
     ridge 3.5 m; 3 plank steps; fish-drying frame 2.0 m wide, 1.5 m high beside it.
  v2 boat shed: open timber shed 4.8 x 6.0 m, posts 2.3 m, thatch gable ridge 3.2 m; dugout canoe 4.8 x 0.9 x 0.4 m
     with an outrigger float 3.6 m long 1.25 m off the hull on two cross booms.
Story: war has passed through. Scorch on walls and roof, a smashed dock plank, a fallen roof corner, a holed canoe,
abandoned jerrycans, drum and rope. All tell-tale props are LOD0 only (b.fine).
"""

import math
import random

from .builder import KitMesh
from .palette import *  # noqa: F401,F403


def _post(b, x, y, z0, z1, r=0.1, col=WOOD_D):
    b.beam((x, y, z0), (x, y, z1), r, col, 3)


def _roof(b, c, half, ridge_axis, over=0.45):
    b.gable_roof(c, half, SAND_D, ridge_axis=ridge_axis, overhang=over)


def _stilt_house_water(b, rng):
    zf = 1.5  # deck level above the waterline
    for x in (-1.5, 1.5):
        for y in (-2.4, -1.0, 0.4):
            if b.mid or y != -1.0:
                _post(b, x, y, -1.2, zf, 0.11)
    b.box((0, -1.0, zf), (1.7, 1.5, 0.07), TIMBER)                       # deck
    b.box((0, -1.0, zf + 1.07), (1.3, 1.1, 0.95), WOOD)                  # walls
    _roof(b, (0, -1.0, zf + 2.0), (1.3, 1.1, 1.1), 'y')
    b.box((0, 0.11, zf + 0.82), (0.4, 0.03, 0.7), WOOD_D)                # doorway
    b.box((0, 2.1, 0.5), (0.7, 1.5, 0.05), TIMBER)                       # dock
    if b.mid:
        for x in (-0.6, 0.6):
            for y in (0.8, 3.4):
                _post(b, x, y, -1.0, 0.55, 0.08)
        for x in (-0.3, 0.3):                                            # ladder rails, dock to deck
            b.beam((x, 0.95, 0.55), (x, 0.55, zf + 0.05), 0.03, WOOD_D, 3)
        for t in (0.3, 0.65):
            b.box((0, 0.95 - 0.4 * t, 0.55 + (zf - 0.5) * t), (0.3, 0.03, 0.02), WOOD_D)
        b.box((0, -1.0, zf + 2.0 + 1.1), (0.04, 1.65, 0.05), WOOD_D)    # ridge pole
    if b.fine:
        b.box((1.0, 0.12, zf + 1.1), (0.45, 0.02, 0.6), BLACK)           # scorched front wall
        b.box((1.31, -1.4, zf + 1.1), (0.02, 0.5, 0.55), BLACK)          # scorch on the side wall
        b.box((-0.35, 3.0, 0.5 + 0.02 + 0.08), (0.3, 0.45, 0.06), WOOD_D, (rng.uniform(8, 12), 0, 0))  # smashed plank
        b.box((0.4, 2.9, 0.62), (0.12, 0.08, 0.14), OLIVE)               # abandoned jerrycan
        b.box((-0.2, 3.35, 0.58), (0.2, 0.2, 0.05), SAND_D)              # rope coil
        b.beam((-1.3, -2.1, zf + 0.1), (-1.9, -2.7, zf - 0.55), 0.04, WOOD_D, 3)  # broken rail hanging off the deck


def _stilt_house_land(b, rng):
    zf = 0.75
    for x in (-1.3, 1.3):
        for y in (-1.1, 0.0, 1.1):
            if b.mid or y != 0.0:
                _post(b, x, y, -0.15, zf, 0.1)
    b.box((0, 0, zf - 0.05), (1.45, 1.25, 0.06), TIMBER)
    b.box((0, 0, zf + 0.85), (1.2, 1.0, 0.85), WOOD)
    _roof(b, (0, 0, zf + 1.7), (1.2, 1.0, 1.0), 'x', 0.4)
    b.box((0, 1.03, zf + 0.7), (0.38, 0.03, 0.62), WOOD_D)               # door
    for i in range(3 if b.mid else 1):                                   # steps
        b.box((0, 1.45 + 0.2 * i, 0.5 - 0.2 * i), (0.4, 0.12, 0.03), TIMBER)
    # fish-drying frame
    for x in (2.6, 4.4):
        b.beam((x, -0.2, -0.1), (x, -0.2, 1.5), 0.05, WOOD_D, 3)
    if b.mid:
        b.beam((2.6, -0.2, 1.45), (4.4, -0.2, 1.45), 0.04, WOOD_D, 3)
        b.box((3.5, -0.2, 1.1), (0.8, 0.015, 0.35), SAND_D)              # net on the rack
    if b.fine:
        b.box((0, 0, zf + 2.7 + 0.04), (1.65, 0.04, 0.05), WOOD_D)       # ridge pole
        b.box((0.9, -1.03, zf + 0.95), (0.4, 0.02, 0.55), BLACK)         # scorched rear wall
        b.box((-0.9, 0.7, zf + 1.75), (0.5, 0.4, 0.04), SAND_D, (-40, 0, 12))   # thatch slid off the eave
        b.cyl((-1.9, 0.9, 0.0), 0.22, 0.55, OLIVE, 6, rot=(80, 0, 20))   # tipped drum
        b.box((-1.7, -1.5, 0.08), (0.2, 0.15, 0.08), WOOD_D, (0, 0, rng.uniform(10, 30)))  # dropped crate


def _boat_shed(b, rng):
    b.box((0, 0, 0.0), (2.4, 2.7, 0.04), SAND_D)                         # beaten floor
    for x in (-2.0, 2.0):
        for y in (-2.5, 0.0, 2.5):
            if b.mid or y != 0.0:
                _post(b, x, y, -0.15, 2.3, 0.1)
    _roof(b, (0, 0, 2.3), (2.0, 2.5, 0.9), 'y', 0.4)
    b.ball((0, 1.2, 0.12), 1.0, WOOD, 8, scale=(0.45, 2.4, 0.4), dome=True)         # dugout canoe
    b.ball((1.25, 1.2, 0.1), 1.0, TIMBER, 8, scale=(0.15, 1.8, 0.15), dome=True)   # outrigger float
    if b.mid:
        for y in (0.4, 2.0):
            b.beam((0, y, 0.45), (1.25, y, 0.25), 0.04, WOOD_D, 3)       # cross booms
        b.box((0, -2.54, 0.9), (2.0, 0.04, 0.8), WOOD)                   # rear wall boards
        b.box((0, 0, 2.3 + 0.9 + 0.04), (0.05, 2.9, 0.05), WOOD_D)       # ridge pole
    if b.fine:
        b.box((-0.4, 2.3, 0.34), (0.02, 0.5, 0.12), BLACK, (0, 0, 0))     # hole blown in the hull
        b.box((0.0, -2.3, 2.35 + 0.3), (0.5, 0.3, 0.04), BLACK, (-20, 0, 0))  # scorch on the thatch
        b.beam((-2.0, 2.5, 2.3), (-2.4, 2.9, 2.7), 0.04, WOOD_D, 3)      # snapped rafter end
        b.cyl((-1.6, -1.6, 0.0), 0.28, 0.8, OLIVE, 6)                    # oil drum
        b.cyl((-1.1, -2.0, 0.0), 0.28, 0.8, RUST, 6, rot=(90, 0, rng.uniform(0, 40)))  # drum on its side
        b.beam((-1.9, 1.9, 0.0), (-1.7, 1.6, 1.5), 0.03, WOOD_D, 3)      # paddle leaning on a post
        b.box((1.6, -1.2, 0.06), (0.2, 0.2, 0.05), SAND_D)                # rope coil


def stilt_house(b: KitMesh, v: int):
    """m. v=0 thatched house on stilts over water with ladder and dock, v=1 thatched hut on short stilts, v=2 boat shed."""
    rng = random.Random(7400 + v)
    (_stilt_house_water, _stilt_house_land, _boat_shed)[v](b, rng)


KINDS = (
    ("stilt_house", stilt_house, 3, 1, "m", "m"),
)
