"""Trees, scrub and landforms of the four new maps (15 kinds, 44 shapes).

Trees are modelled foliage in vertex colour with wind sway in alpha (no cutout atlas); the two clump kinds are
single-LOD forest meshes for the tree renderer, like conifer_clump (UV0 = around, height; grey vertex colour).
"""

import math
import random

from mathutils import Vector

from .builder import KitMesh
from .geology import _organic_rock_lump
from .palette import *  # noqa: F401,F403


def _crown(b: KitMesh, rng, c, r, col, flat=0.55, sway=0.7, big=False):
    """One foliage lump: a displaced icosphere, 20 triangles (80 when big at LOD0)."""
    b.rock(c, r, mul_rgb(col, rng.uniform(0.85, 1.15)), rng.randrange(10000), (1.0, rng.uniform(0.8, 1.0), flat), rough=0.3,
           rot=(0, 0, rng.uniform(0, 360)), subdiv=2 if (big and b.fine) else 1, flat_base=False, alpha=sway)


def pine(b: KitMesh, v: int):
    """Aleppo and stone pines, 9-15 m: leaning bare trunk, flat umbrella crown."""
    rng = random.Random(4100 + v * 31)
    h, lean = rng.uniform(9.0, 15.0), rng.uniform(-1.8, 1.8)
    b.beam((0, 0, -0.4), (lean * 0.4, 0, h * 0.45), 0.28, BARK_D, 5, alpha=0.03)
    b.beam((lean * 0.4, 0, h * 0.45), (lean, 0.3, h * 0.8), 0.2, BARK, 4, alpha=0.2)
    r = h * rng.uniform(0.26, 0.34)
    _crown(b, rng, (lean, 0.3, h * 0.86), r, PINE, 0.42, 0.7, big=True)
    for k in range(3 if b.fine else 2 if b.mid else 0):
        a = rng.uniform(0, math.tau)
        at = (lean + math.cos(a) * r * 0.75, 0.3 + math.sin(a) * r * 0.75, h * rng.uniform(0.74, 0.86))
        _crown(b, rng, at, r * rng.uniform(0.5, 0.7), PINE_D, 0.45, 0.6)
        if b.fine:
            b.beam((lean * 0.7, 0.2, h * 0.62), at, 0.08, BARK, 3, alpha=0.3)


def olive(b: KitMesh, v: int):
    """Old olive trees, 5-7 m: short twisted trunk, silver-green crown wider than high."""
    rng = random.Random(4200 + v * 29)
    h = rng.uniform(5.0, 7.0)
    b.cyl((0, 0, -0.3), 0.45, h * 0.4, BARK_D, 5, r2=0.3, rot=(rng.uniform(-8, 8), rng.uniform(-8, 8), 0), alpha=0.02)
    for k in range(4 if b.fine else 3 if b.mid else 2):
        a = k * math.tau / 3 + rng.uniform(-0.4, 0.4)
        d = h * rng.uniform(0.2, 0.32)
        at = (math.cos(a) * d, math.sin(a) * d, h * rng.uniform(0.62, 0.78))
        _crown(b, rng, at, h * rng.uniform(0.3, 0.38), OLIVE_LEAF, 0.7, 0.55, big=k == 0)
        if b.mid:
            b.beam((0, 0, h * 0.34), at, 0.12, BARK, 3, alpha=0.2)


def cypress(b: KitMesh, v: int):
    """Italian cypress, 12-18 m: a dark narrow spindle."""
    rng = random.Random(4300 + v * 23)
    h, r = rng.uniform(12.0, 18.0), rng.uniform(1.0, 1.5)
    col = mul_rgb(CYPRESS, rng.uniform(0.9, 1.15))
    n = 7 if b.fine else 5 if b.mid else 4
    b.cyl((0, 0, -0.3), 0.22, h * 0.12 + 0.3, BARK_D, 4, alpha=0.0)
    b.cyl((0, 0, h * 0.08), r * 0.55, h * 0.24, mul_rgb(col, 0.85), n, r2=r, alpha=0.15)
    b.cyl((0, 0, h * 0.32), r, h * 0.68, col, n, r2=0.08, alpha=0.6)


def jungle_tree(b: KitMesh, v: int):
    """Rainforest emergents, 22-32 m: buttressed pale trunk, crown high up."""
    rng = random.Random(4400 + v * 37)
    h = rng.uniform(22.0, 32.0)
    b.cyl((0, 0, -0.5), 0.75, h * 0.7, BARK, 6 if b.mid else 4, r2=0.42, alpha=0.03)
    if b.fine:
        for k in range(3):
            a = k * math.tau / 3 + rng.uniform(-0.3, 0.3)
            b.box((math.cos(a) * 1.0, math.sin(a) * 1.0, 1.4), (1.2, 0.12, 1.6), BARK_D, (0, 0, math.degrees(a)), taper=(0.15, 1.0), alpha=0.0)
    r = h * rng.uniform(0.2, 0.26)
    _crown(b, rng, (0, 0, h * 0.84), r, JUNGLE, 0.6, 0.6, big=True)
    for k in range(3 if b.mid else 1):
        a = k * math.tau / 3 + rng.uniform(-0.5, 0.5)
        at = (math.cos(a) * r * 0.8, math.sin(a) * r * 0.8, h * rng.uniform(0.68, 0.8))
        _crown(b, rng, at, r * rng.uniform(0.6, 0.8), JUNGLE_D, 0.6, 0.5)
        if b.mid:
            b.beam((0, 0, h * 0.62), at, 0.16, BARK, 3, alpha=0.25)


def mangrove(b: KitMesh, v: int):
    """Mangrove, 5-8 m, on stilt roots that reach 1 m below the tide line."""
    rng = random.Random(4500 + v * 19)
    h = rng.uniform(5.0, 8.0)
    for k in range(6 if b.fine else 4 if b.mid else 3):
        a = k * math.tau / (6 if b.fine else 4 if b.mid else 3) + rng.uniform(-0.3, 0.3)
        d = rng.uniform(1.4, 2.4)
        b.beam((math.cos(a) * d, math.sin(a) * d, -1.0), (0, 0, rng.uniform(1.4, 2.2)), 0.09, BARK_D, 3, alpha=0.0)
    b.beam((0, 0, 1.4), (0, 0, h * 0.55), 0.18, BARK, 4, alpha=0.1)
    for k in range(3 if b.mid else 2):
        a = k * math.tau / 3 + rng.uniform(-0.5, 0.5)
        _crown(b, rng, (math.cos(a) * h * 0.22, math.sin(a) * h * 0.22, h * rng.uniform(0.6, 0.75)), h * rng.uniform(0.3, 0.38),
               MANGROVE, 0.6, 0.5, big=k == 0)


def date_palm(b: KitMesh, v: int):
    """Date palms, 9-15 m: straight thick trunk, dense crown of stiff grey-green fronds, date bunches."""
    rng = random.Random(4600 + v * 41)
    h = rng.uniform(9.0, 15.0)
    b.cyl((0, 0, -0.4), 0.42, h + 0.4, BARK, 6 if b.mid else 4, r2=0.3, alpha=0.05)
    b.cyl((0, 0, h - 0.6), 0.34, 1.0, BARK_D, 6 if b.mid else 4, r2=0.6, alpha=0.3)
    leaf = mix_rgb(PALM_LEAF_D, OLIVE_LEAF, 0.45)
    crown = Vector((0, 0, h + 0.2))
    n = 14 if b.fine else 9 if b.mid else 5
    for f in range(n):
        a = f * math.tau / n + rng.uniform(-0.15, 0.15)
        rise = (0.9, 0.35, -0.25)[f % 3]
        along, across = Vector((math.cos(a), math.sin(a), 0)), Vector((-math.sin(a), math.cos(a), 0))
        length, w = rng.uniform(3.6, 4.8), 0.5
        p1 = crown + along * length * 0.55 + Vector((0, 0, rise * length * 0.5))
        p2 = crown + along * length + Vector((0, 0, rise * length * 0.5 - length * 0.42))
        rgb = lin(mul_rgb(leaf, rng.uniform(0.85, 1.15)))
        strips = ((crown, p1, 0.4, 0.75), (p1, p2, 0.75, 1.0)) if b.mid else ((crown, p2, 0.4, 1.0),)
        for q0, q1, s0, s1 in strips:
            face = b.bm.faces.new([b.bm.verts.new(p) for p in (q0 - across * w * 0.5, q0 + across * w * 0.5, q1 + across * w, q1 - across * w)])
            for loop, sway in zip(face.loops, (s0, s0, s1, s1)):
                loop[b.c] = (*rgb, sway)
    if b.fine:
        for k in range(3):
            a = k * math.tau / 3
            b.ball((math.cos(a) * 0.6, math.sin(a) * 0.6, h - 0.5), 0.3, ORANGE, 5, alpha=0.4)


def scrub(b: KitMesh, v: int):
    """Maquis and desert bushes, 1-3 m across."""
    rng = random.Random(4700 + v * 13)
    col = (SCRUB, OLIVE_LEAF, mul_rgb(SCRUB, 0.8), ACACIA_LEAF)[v]
    for k in range((2, 3, 1, 3)[v] if b.mid else 1):
        r = rng.uniform(0.7, 1.4)
        at = (0.0, 0.0, r * 0.4) if k == 0 else (rng.uniform(-1.4, 1.4), rng.uniform(-1.4, 1.4), r * 0.4)
        _crown(b, rng, at, r, col, 0.7, 0.3, big=k == 0)
    if b.fine:
        b.beam((0, 0, -0.1), (0.2, 0.1, 0.8), 0.05, BARK_D, 3, alpha=0.0)


def _clump(b: KitMesh, seed, heights, crown_r, crown_low):
    """Five-tree forest clump for the tree renderer: single LOD, 80 triangles, UV0 = (around, height), grey vertex
    colour (the renderer tints it), sway in alpha."""
    rng = random.Random(seed)
    sides = 5
    for n in range(5):
        a, d = rng.uniform(0, math.tau), (0.0 if n == 0 else rng.uniform(3.0, 6.0))
        sx, sy, h = math.cos(a) * d, math.sin(a) * d, rng.uniform(*heights)

        def face(points, uvs, cols):
            f = b.bm.faces.new([b.bm.verts.new(p) for p in points])
            f.smooth = len(points) == 3
            for loop, uv, col in zip(f.loops, uvs, cols):
                loop[b.uv].uv = uv
                loop[b.c] = col

        for i in range(3):
            a0, a1 = i * math.tau / 3, (i + 1) * math.tau / 3
            pts = [(sx + math.cos(a0) * 0.3, sy + math.sin(a0) * 0.3, 0.0), (sx + math.cos(a1) * 0.3, sy + math.sin(a1) * 0.3, 0.0),
                   (sx + math.cos(a1) * 0.2, sy + math.sin(a1) * 0.2, h * crown_low), (sx + math.cos(a0) * 0.2, sy + math.sin(a0) * 0.2, h * crown_low)]
            face(pts, [(0.5, 0.0), (0.5, 0.0), (0.5, 0.02), (0.5, 0.02)], [(0.42, 0.33, 0.26, 0.0)] * 4)
        rad, mid, phase = h * crown_r * rng.uniform(0.85, 1.15), h * (crown_low + 1.0) * 0.5, rng.uniform(0, 1)
        sw_mid, sw_top = (mid / h) ** 2 * 0.6, 0.6
        for i in range(sides):
            a0, a1 = phase + i * math.tau / sides, phase + (i + 1) * math.tau / sides
            q0 = (sx + math.cos(a0) * rad, sy + math.sin(a0) * rad, mid)
            q1 = (sx + math.cos(a1) * rad, sy + math.sin(a1) * rad, mid)
            u0, u1, um = i / sides, (i + 1) / sides, (i + 0.5) / sides
            face([q0, q1, (sx, sy, h)], [(u0, mid / h), (u1, mid / h), (um, 1.0)],
                 [(0.9, 0.9, 0.9, sw_mid), (0.9, 0.9, 0.9, sw_mid), (1.0, 1.0, 1.0, sw_top)])
            face([q1, q0, (sx, sy, h * crown_low)], [(u1, mid / h), (u0, mid / h), (um, crown_low)],
                 [(0.78, 0.78, 0.78, sw_mid), (0.78, 0.78, 0.78, sw_mid), (0.66, 0.66, 0.66, crown_low ** 2 * 0.6)])


def pine_clump(b: KitMesh, v: int):
    _clump(b, 4800 + v * 43, (9.0, 14.0), 0.34, 0.62)


def jungle_clump(b: KitMesh, v: int):
    _clump(b, 4900 + v * 43, (20.0, 30.0), 0.28, 0.5)


def limestone_outcrop(b: KitMesh, v: int):
    """Karst blocks and pinnacles, 16-34 m across, pale grey with lichen on top."""
    rng = random.Random(5000 + v * 11)
    for k in range((2, 3, 4)[v]):
        r = rng.uniform(5.0, 9.0) * (1.4 if k == 0 else 1.0)
        at = (0.0, 0.0) if k == 0 else (rng.uniform(-11, 11), rng.uniform(-9, 9))
        _organic_rock_lump(b, (*at, r * 0.5), (r, r * rng.uniform(0.7, 1.0), r * rng.uniform(1.0, 1.9)), 5000 + v * 11 + k,
                           LIMESTONE if k % 2 == 0 else LIMESTONE_D, subdiv=2 if b.fine else 1, rough=0.5)
    if b.fine:
        for k in range(3):
            b.rock((rng.uniform(-13, 13), rng.uniform(-11, 11), 0.6), rng.uniform(1.2, 2.4), LIMESTONE_D, 5050 + k, alpha=MAT_ROCK)


def limestone_stack(b: KitMesh, v: int):
    """Jungle-capped limestone sea stack, 45-80 m high, undercut at the waterline, root 12 m under water."""
    rng = random.Random(5100 + v * 17)
    r, h = (20.0, 26.0, 16.0)[v], (55.0, 45.0, 80.0)[v]
    sub = 3 if b.fine else 2 if b.mid else 1
    _organic_rock_lump(b, (0, 0, -4.0), (r * 0.78, r * 0.72, 10.0), 5100 + v, LIMESTONE_D, subdiv=max(1, sub - 1), rough=0.3, flat_base=False)
    _organic_rock_lump(b, (0, 0, h * 0.52), (r, r * 0.9, h * 0.5), 5110 + v, LIMESTONE, subdiv=sub, rough=0.42,
                       lean=(rng.uniform(-0.08, 0.08), rng.uniform(-0.08, 0.08)), flat_base=False)
    for k in range(4 if b.fine else 3 if b.mid else 1):
        a = k * math.tau / 4 + rng.uniform(-0.4, 0.4)
        d = 0.0 if k == 0 else r * 0.45
        b.rock((math.cos(a) * d, math.sin(a) * d, h * 0.98), r * (0.7 if k == 0 else 0.45), JUNGLE if k % 2 == 0 else JUNGLE_D,
               5120 + k, (1, 1, 0.5), rough=0.3, subdiv=2 if (b.fine and k == 0) else 1, flat_base=False, alpha=MAT_GABION)
    if b.mid and v == 1:
        _organic_rock_lump(b, (r * 1.3, r * 0.4, 9.0), (7.0, 6.0, 14.0), 5130, LIMESTONE_D, subdiv=max(1, sub - 1), rough=0.4, flat_base=False)


def mesa(b: KitMesh, v: int):
    """Sandstone butte about 150 m across: caprock cliff over a talus skirt. v=0 one table 46 m high, v=1 table and spire."""
    rng = random.Random(5200 + v * 7)

    def table(cx, cy, r, h, n):
        ring = []
        for k in range(n):
            a = k * math.tau / n
            d = r * rng.uniform(0.82, 1.1)
            ring.append((cx + math.cos(a) * d, cy + math.sin(a) * d * 0.85))
        b.extrude_poly([(cx + (x - cx) * 1.55, cy + (y - cy) * 1.55) for x, y in ring], -2.0, h * 0.42, SAND_D, taper=0.62, cap_top=False, alpha=MAT_ROCK)
        b.extrude_poly(ring, h * 0.3, h, SANDSTONE, taper=0.9, alpha=MAT_ROCK)
        if b.mid:
            b.extrude_poly([(cx + (x - cx) * 1.05, cy + (y - cy) * 1.05) for x, y in ring], h * 0.56, h * 0.62, STONE_D, taper=0.99, cap_bottom=True, alpha=MAT_ROCK)
            b.extrude_poly([(cx + (x - cx) * 0.93, cy + (y - cy) * 0.93) for x, y in ring], h * 0.99, h * 1.03, mul_rgb(SANDSTONE, 0.86), taper=0.9, alpha=MAT_ROCK)

    n = 12 if b.fine else 9 if b.mid else 6
    if v == 0:
        table(0, 0, 50.0, 46.0, n)
    else:
        table(-22, 0, 36.0, 40.0, n)
        table(40, 10, 11.0, 52.0, max(5, n - 4))
    if b.fine:
        for k in range(6):
            a = rng.uniform(0, math.tau)
            b.rock((math.cos(a) * 70, math.sin(a) * 60, 2.0), rng.uniform(3, 6), SANDSTONE, 5250 + k, alpha=MAT_ROCK)


def lava_rock(b: KitMesh, v: int):
    """Clinkery black lava blocks, 8-18 m, for young flows (no glow)."""
    rng = random.Random(5300 + v * 9)
    for k in range((2, 3, 4)[v]):
        r = rng.uniform(2.6, 4.6) * (1.5 if k == 0 else 1.0)
        at = (0.0, 0.0) if k == 0 else (rng.uniform(-6, 6), rng.uniform(-5, 5))
        _organic_rock_lump(b, (*at, r * 0.22), (r * rng.uniform(1.0, 1.5), r, r * rng.uniform(0.6, 1.0)), 5300 + v * 9 + k,
                           LAVA if k % 2 == 0 else LAVA_L, subdiv=2 if b.fine else 1, rough=0.7)


def scree_cluster(b: KitMesh, v: int):
    """Loose rock on a 10 m patch below cliffs (scatter): v=0 grey, v=1 sandstone, v=2 dark."""
    rng = random.Random(5400 + v * 5)
    col = (STONE, SANDSTONE, BASALT_L)[v]
    for k in range(9 if b.fine else 5 if b.mid else 3):
        r = rng.uniform(0.5, 1.5) if k else 1.9
        b.rock((rng.uniform(-4.5, 4.5) if k else 0, rng.uniform(-4.5, 4.5) if k else 0, r * 0.25), r, mul_rgb(col, rng.uniform(0.85, 1.1)),
               5400 + v * 5 + k, (rng.uniform(1.0, 1.5), 1.0, rng.uniform(0.5, 0.8)), rot=(0, 0, rng.uniform(0, 360)), alpha=MAT_ROCK)


def dune_piece(b: KitMesh, v: int):
    """Barchan dune for erg edges, wind from -Y (slip face and horns toward +Y): 80, 130 and 200 m wide, 7-16 m high."""
    width, height = (80.0, 130.0, 200.0)[v], (7.0, 11.0, 16.0)[v]
    nx, ny = (16, 14) if b.fine else (10, 9) if b.mid else (6, 6)
    half_w, y0, y1 = width * 0.5, -width * 0.55, width * 0.6
    slip = 1.0 / math.tan(math.radians(31.0))
    grid = []
    for j in range(ny + 1):
        row = []
        for i in range(nx + 1):
            u = -1.0 + 2.0 * i / nx
            y = y0 + (y1 - y0) * j / ny
            env = max(0.0, 1.0 - u * u) ** 0.8
            s = y - (-width * 0.08 + width * 0.42 * u * u)  # the crest line bends downwind toward the horns
            top = height * env
            z = top * max(0.0, 1.0 + s / (width * 0.42 * max(env, 0.05))) ** 1.3 if s < 0 else max(0.0, top - s / slip)
            row.append(b.bm.verts.new((u * half_w, y, z if z > 0.02 else -0.4)))
        grid.append(row)
    for j in range(ny):
        for i in range(nx):
            b.bm.faces.new((grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i]))
    faces = b._add([q for row in grid for q in row], DUNE, None, smooth=lambda f: True, alpha=MAT_CONCRETE)
    dark = lin(DUNE_D)
    for f in faces:
        f.normal_update()
        if f.normal.y > 0.35:  # the slip face in shade
            for loop in f.loops:
                loop[b.c] = (*dark, MAT_CONCRETE)


KINDS = (
    ("pine", pine, 4, 0, "s", "s"),
    ("pine_clump", pine_clump, 2, 0, "", "t"),
    ("olive", olive, 3, 0, "s", "s"),
    ("cypress", cypress, 3, 0, "s", "s"),
    ("jungle_tree", jungle_tree, 4, 0, "s", "s"),
    ("jungle_clump", jungle_clump, 2, 0, "", "t"),
    ("mangrove", mangrove, 2, 0, "s", "s"),
    ("date_palm", date_palm, 3, 0, "s", "s"),
    ("scrub", scrub, 4, 0, "s", "s"),
    ("limestone_outcrop", limestone_outcrop, 3, 1, "m", "m"),
    ("limestone_stack", limestone_stack, 3, 1, "l", "m"),
    ("mesa", mesa, 2, 1, "l", "m"),
    ("lava_rock", lava_rock, 3, 1, "m", "m"),
    ("scree_cluster", scree_cluster, 3, 0, "s", "m"),
    ("dune_piece", dune_piece, 3, 0, "l", "m"),
)
