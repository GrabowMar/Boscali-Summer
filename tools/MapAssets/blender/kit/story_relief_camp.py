"""Relief camp: an aid agency's tent rows or container clinic, shot-up and half abandoned (WP7 story kinds).

Parts breakdown (real-world sizes, metres):
  v0 tent camp, about 30 x 30
    family tent    4.0 wide x 5.0 long, eaves 1.1, ridge 2.1 (UN/UNHCR ridge tent); 8 in two rows, 2 with blue tarp roofs
    water bladder  onion tank 3.0 x 2.0 x 0.7 on a pallet, two tap stand posts
    latrine block  4 cubicles, 4.0 x 1.2 x 2.2, mono-pitch roof
    perimeter      rope fence posts 1.2 high, 3 m apart, open on the front side
    flag pole      7 m, light-blue flag 1.8 x 1.0
  v1 container clinic, about 22 x 22
    3 shipping containers 6.06 x 2.44 x 2.59 in a U round a courtyard, red cross on the roof and the door sides
    awning         tarp 6 x 3 at 2.6 m on 4 poles over the entrance; generator 1.2 x 0.6 x 0.8 with a fuel drum
    sandbag wall   round the generator; ambulance-bay tent 4 x 5 beside the clinic
  Wartime tell-tales (LOD0 only): one tent burnt and collapsed, a scorch patch, abandoned crates and bedding, a
  toppled latrine door; v1 has a burnt container end, a hanging door, a shrapnel-peppered wall and dropped stretchers.
"""

import random

from .builder import KitMesh
from .palette import *  # noqa: F401,F403


def tent(b: KitMesh, x, y, yaw, roof=WHITE):
    """Ridge tent 4 x 5 m, ridge along y. LOD2 is a single prism."""
    if not b.mid:
        b.gable_roof((x, y, 0), (2.0, 2.5, 2.1), roof, (0, 0, yaw), overhang=0.0, alpha=MAT_GABION)
        return
    b.box((x, y, 0.5), (2.0, 2.5, 0.6), WHITE, (0, 0, yaw), alpha=MAT_GABION)
    b.gable_roof((x, y, 1.1), (2.0, 2.5, 1.0), roof, (0, 0, yaw), overhang=0.0, alpha=MAT_GABION)


def posts(b: KitMesh, pts, h=1.2):
    for p in pts:
        b.beam((p[0], p[1], -0.05), (p[0], p[1], h), 0.05, WOOD, 3)


def flag_pole(b: KitMesh, x, y, h, ragged=False):
    b.beam((x, y, -0.1), (x, y, h), 0.06, STEEL, 4)
    if b.mid:
        b.box((x + 0.9, y, h - 0.55), (0.9, 0.01, 0.5), BLUE, (0, 0, 0), alpha=MAT_GABION)
        if ragged and b.fine:  # tattered fly: the lower corner hangs torn
            b.box((x + 1.4, y, h - 1.25), (0.35, 0.01, 0.18), BLUE, (0, 0, 12), alpha=MAT_GABION)


def camp_tents(b: KitMesh, rng):
    for row, y in enumerate((-5.5, 4.0)):
        for k, x in enumerate((-9.0, -3.0, 3.0, 9.0)):
            yaw = rng.uniform(-3, 3)
            if (row, k) == (1, 2):
                if b.fine:  # burnt, collapsed tent: slumped black roof, bent poles, stakes left in the ground
                    b.gable_roof((x, y, 0), (1.7, 2.2, 0.7), BLACK, (6, 0, yaw), overhang=0.1, alpha=MAT_GABION)
                    b.beam((x - 1.6, y - 2.3, 0), (x - 0.4, y + 0.6, 1.5), 0.04, RUST_D, 3)
                    b.beam((x + 1.4, y + 2.0, 0), (x + 1.8, y - 0.5, 1.0), 0.04, RUST_D, 3)
                    b.box((x - 2.6, y + 1.0, 0.04), (1.0, 1.4, 0.04), DARK, (0, 0, 9), alpha=MAT_GABION)  # scorch
                continue
            tent(b, x, y, yaw, BLUE if (row, k) in ((0, 1), (1, 3)) else WHITE)
            if b.fine:
                b.quad([(x - 0.6, y + 2.52, 0.0), (x + 0.6, y + 2.52, 0.0), (x + 0.6, y + 2.52, 1.0), (x - 0.6, y + 2.52, 1.0)],
                       DARK, away=(x, y, 0.5))


def relief_camp(b: KitMesh, v: int):
    """Aid camp, about 30 m: v=0 tent rows with water bladder and latrines, v=1 container clinic."""
    rng = random.Random(7300 + v)
    if v == 0:
        camp_tents(b, rng)
        # water bladder on a pallet, tap stand
        b.box((-8, 12, 0.08), (1.6, 1.1, 0.08), WOOD, alpha=MAT_GABION)
        b.box((-8, 12, 0.4), (1.5, 1.0, 0.32), OLIVE_D, taper=0.8)
        # latrine block: long cabin, mono-pitch roof
        b.box((9, 13, 1.0), (2.0, 0.6, 1.0), WHITE, (0, 0, 4), alpha=MAT_METAL)
        b.box((9, 13, 2.12), (2.1, 0.7, 0.07), BLUE, (-6, 0, 4), alpha=MAT_METAL)
        # perimeter rope posts, open on the +y front; flag pole in the front gap
        if b.mid:
            run = [(-14 + 3 * i, -10) for i in range(10)] + [(14, -10 + 3 * i) for i in range(1, 7)]
            run += [(-14, -10 + 3 * i) for i in range(1, 7)]
            posts(b, run if b.fine else run[::2])
        flag_pole(b, 0, 14, 7.0, ragged=True)
        if b.mid:
            b.box((-8, 10.4, 0.2), (0.15, 0.15, 0.2), STEEL)  # tap
        if b.fine:
            b.beam((-8, 10.5, 0.08), (-6.8, 9.2, 0.04), 0.04, BLUE, 3)  # hose dropped from the bladder
            b.box((9, 12.35, 1.0), (0.45, 0.04, 0.9), WHITE, (0, 0, 34), alpha=MAT_METAL)  # toppled latrine door
            b.box((12.3, 13.4, 0.7), (0.6, 0.45, 0.2), WHITE, (35, 0, 20), alpha=MAT_METAL)  # blown-out roof panel
            for i, (cx, cy, rz) in enumerate(((-2.0, 9.0, 8), (-0.7, 9.6, -12), (-1.2, 8.1, 30))):  # abandoned crates
                b.box((cx, cy, 0.25 + 0.02 * i), (0.5, 0.4, 0.25), TIMBER, (0, 0, rz), alpha=MAT_GABION)
            b.box((-1.3, 9.0, 0.75), (0.5, 0.4, 0.25), WOOD, (0, 0, 40), alpha=MAT_GABION)
            b.box((4.0, -9.0, 0.05), (0.8, 0.4, 0.05), OLIVE_D, (0, 0, 70), alpha=MAT_GABION)  # dropped bedding rolls
            b.box((5.5, -9.4, 0.05), (0.7, 0.3, 0.05), SAND_D, (0, 0, 20), alpha=MAT_GABION)
            b.box((0.0, 0.0, 0.01), (1.9, 1.4, 0.01), DARK, (0, 0, 15), alpha=MAT_GABION)  # shell scorch on the lane
        return
    # v1: three containers in a U round the courtyard (back along x, wings along y), open to +y
    b.box((0, -5.0, 1.3), (3.03, 1.22, 1.3), WHITE, alpha=MAT_METAL)
    for sx in (-4.25, 4.25):
        b.box((sx, -3.19, 1.3), (1.22, 3.03, 1.3), WHITE, (0, 0, 0), alpha=MAT_METAL)
    # red crosses on the roofs, readable from the air
    for cx, cy in ((0, -5.0), (-4.25, -3.19), (4.25, -3.19)):
        b.box((cx, cy, 2.62), (0.9, 0.9, 0.03), WHITE, alpha=MAT_METAL)
        b.box((cx, cy, 2.65), (0.7, 0.2, 0.02), RED)
        b.box((cx, cy, 2.65), (0.2, 0.7, 0.02), RED)
    # awning over the courtyard mouth on poles, side tent, generator
    b.box((0, 1.6, 2.6), (3.0, 1.8, 0.04), BLUE, (-6, 0, 0), alpha=MAT_GABION)
    posts(b, [(-2.8, 3.2), (2.8, 3.2)], 2.5)
    posts(b, [(-2.8, 0.0), (2.8, 0.0)], 2.7)
    tent(b, 11.0, -3.0, 0)
    b.box((-9.0, -1.0, 0.4), (0.6, 0.35, 0.4), OLIVE)  # generator
    b.box((-9.0, -1.0, 0.85), (0.5, 0.3, 0.06), OLIVE_D)
    if b.mid:
        b.cyl((-9.9, 0.2, 0), 0.3, 0.8, RUST, 8)  # fuel drum
        for k in range(4):  # sandbag wall round the generator
            b.box((-10.6, -2.3 + 0.5 * k, 0.2), (0.3, 0.25, 0.2), SANDBAG, (0, 0, 3 * k), alpha=MAT_GABION)
            if b.fine:
                b.box((-10.0 + 0.55 * k, -2.5, 0.2), (0.3, 0.25, 0.2), SANDBAG, alpha=MAT_GABION)
        # doors on the courtyard faces, red-cross panels on the outer faces
        for sx in (-1, 1):
            b.box((sx * 3.0, -3.2, 1.2), (0.02, 0.6, 1.0), PANEL_D)
            b.box((sx * 5.49, -3.19, 1.5), (0.02, 1.0, 1.0), WHITE, alpha=MAT_METAL)
            b.box((sx * 5.51, -3.19, 1.5), (0.02, 0.6, 0.16), RED)
            b.box((sx * 5.51, -3.19, 1.5), (0.02, 0.16, 0.6), RED)
    if b.fine:
        # tell-tales: burnt container end, shrapnel scorch, door hanging off, dropped stretchers, spilled supplies
        b.box((-4.25, -0.14, 1.3), (1.2, 0.04, 1.28), BLACK, alpha=MAT_METAL)
        b.box((-3.02, -4.3, 1.9), (0.02, 1.8, 0.35), DARK, alpha=MAT_METAL)
        b.box((3.4, -2.2, 1.0), (0.04, 0.5, 0.9), PANEL_D, (0, 0, 50))  # door swung and sagging
        for i, (sx, sy, rz) in enumerate(((0.8, -2.0, 15), (-1.6, -1.2, -20))):
            b.box((sx, sy, 0.12), (0.45, 1.0, 0.04), OLIVE, (0, 0, rz), alpha=MAT_GABION)
            b.box((sx, sy, 0.05), (0.35, 0.9, 0.05), STEEL)
        for i, (cx, cy, rz) in enumerate(((2.0, -0.8, 10), (2.9, -0.3, -25), (2.4, -1.6, 40))):
            b.box((cx, cy, 0.2 + 0.02 * i), (0.4, 0.3, 0.2), TIMBER, (0, 0, rz), alpha=MAT_GABION)
        b.box((2.0, 1.5, 0.01), (1.8, 1.4, 0.01), DARK, (0, 0, 20), alpha=MAT_GABION)  # scorched ground under the awning
        b.beam((-2.8, 3.2, 2.5), (-1.0, 3.4, 2.0), 0.03, RUST_D, 3)  # awning sagging off a snapped pole


KINDS = (
    ("relief_camp", relief_camp, 2, 0, "m", "m"),
)
