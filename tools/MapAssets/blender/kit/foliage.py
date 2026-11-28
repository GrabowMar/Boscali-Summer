"""Trees, palms, acacias, forest clumps, and windsock (7 kinds, 20 shapes)."""

import math
import random

from mathutils import Vector

from .builder import KitMesh
from .palette import (
    ACACIA_LEAF,
    BARK,
    BARK_D,
    CONCRETE_D,
    IRON,
    ORANGE,
    PALM_LEAF,
    PALM_LEAF_D,
    PINE,
    PINE_D,
    SNOW,
    WHITE,
    lin,
    mix_rgb,
    mul_rgb,
)


def palm(b: KitMesh, v: int):
    """5 curved tropical palms (10m - 15m) with ringed trunks and arched V-creased fronds."""
    rng = random.Random(2100 + v * 31)
    height = rng.uniform(10.0, 15.0)
    lean = rng.uniform(0.9, 2.8)
    turn_a = rng.uniform(0, math.tau)
    lean_dir = Vector((math.cos(turn_a), math.sin(turn_a), 0.0))
    sides = 5 if b.mid else 4
    rings_n = 5 if b.fine else 4 if b.mid else 3

    rings, cols = [], []
    for k in range(rings_n):
        t = k / (rings_n - 1)
        r = (0.30 if k == 0 else 0.24 - 0.12 * t)
        c = Vector((0, 0, height * t - (0.35 if k == 0 else 0.0))) + lean_dir * (lean * t * t)
        ring = []
        for i in range(sides):
            a = i * math.tau / sides + k * 0.25
            ring.append((c.x + math.cos(a) * r, c.y + math.sin(a) * r, c.z))
        rings.append(ring)
        cols.append(mix_rgb(BARK_D, BARK, 0.35 + 0.55 * t))

    # Trunk with sway gradient in vertex alpha
    v_trunk = b.loft(rings, cols, close_end=True, smooth=True, alpha=0.0)
    for vert in v_trunk:
        t = max(0.0, min(1.0, vert.co.z / height))
        for loop in vert.link_loops:
            c = loop[b.c]
            loop[b.c] = (c[0], c[1], c[2], 0.45 * t * t)

    crown = Vector((0, 0, height)) + lean_dir * lean
    if b.fine:
        # Coconut cluster under crown
        for i in range(3):
            a = turn_a + i * math.tau / 3.0
            b.ball((crown.x + math.cos(a) * 0.24, crown.y + math.sin(a) * 0.24, crown.z - 0.25),
                   0.18, BARK_D, seg=5, alpha=0.45)

    fronds = 8 if b.fine else 6 if b.mid else 4
    segs = 4 if b.fine else 3 if b.mid else 2
    phase = rng.uniform(0, math.tau)
    for f in range(fronds):
        a = phase + f * math.tau / fronds + rng.uniform(-0.18, 0.18)
        length = rng.uniform(3.8, 5.4)
        droop = rng.uniform(1.4, 2.6)
        high = (f % 2 == 0)
        along = Vector((math.cos(a), math.sin(a), 0.0))
        across = Vector((-along.y, along.x, 0.0))
        leaf_col = mix_rgb(PALM_LEAF_D, PALM_LEAF, rng.uniform(0.25, 0.95))
        prev = None
        for s in range(segs + 1):
            t = s / segs
            w = math.sin(max(0.08, min(0.98, 0.18 + 0.82 * t)) * math.pi) * 0.78 + 0.04
            arch = (1.15 if high else 0.75) * t - droop * t * t
            spine = crown + along * (length * t) + Vector((0, 0, arch))
            sag = Vector((0, 0, -w * 0.42))
            rgb = lin(mul_rgb(leaf_col, 0.82 + 0.28 * t))
            sway = 0.50 + 0.50 * t
            vl = b.bm.verts.new(spine - across * w + sag)
            vc = b.bm.verts.new(spine)
            vr = b.bm.verts.new(spine + across * w + sag)
            if prev is not None:
                for p0, p1, p2, p3 in ((prev[0], prev[1], vc, vl), (prev[1], prev[2], vr, vc)):
                    face = b.bm.faces.new((p0, p1, p2, p3))
                    for loop in face.loops:
                        edge_dim = 0.86 if loop.vert in (vl, vr, prev[0], prev[2]) else 1.0
                        loop[b.c] = (rgb[0] * edge_dim, rgb[1] * edge_dim, rgb[2] * edge_dim, sway)
            prev = (vl, vc, vr)


def acacia(b: KitMesh, v: int):
    """3 flat-topped desert umbrella acacias (7m - 10m) with forked gnarled trunks."""
    rng = random.Random(2200 + v * 37)
    h = rng.uniform(7.2, 9.8)
    forks = 4 if b.fine else 3 if b.mid else 2
    b.cyl((0, 0, -0.3), 0.34, h * 0.48, BARK_D, 5, r2=0.20, rot=(rng.uniform(-5, 5), rng.uniform(-5, 5), 0), alpha=0.05)
    fork_base = Vector((0, 0, h * 0.42))
    phase = rng.uniform(0, math.tau)
    for k in range(forks):
        a = phase + k * math.tau / forks + rng.uniform(-0.25, 0.25)
        reach = rng.uniform(2.8, 4.5)
        top_z = h * rng.uniform(0.84, 1.0)
        tip = Vector((math.cos(a) * reach, math.sin(a) * reach, top_z))
        b.beam(fork_base, tip, 0.14, BARK, 4, alpha=0.25)
        # Flat umbrella canopy disc
        rx = rng.uniform(2.5, 3.6)
        ry = rx * rng.uniform(0.75, 1.0)
        col = mix_rgb(PALM_LEAF_D, ACACIA_LEAF, rng.uniform(0.2, 0.9))
        b.cyl((tip.x, tip.y, tip.z - 0.15), rx, 0.95, col, 7 if b.fine else 5,
              r2=rx * 0.72, rot=(rng.uniform(-4, 4), rng.uniform(-4, 4), rng.uniform(0, 360)), alpha=0.65)
        if b.fine:
            b.cyl((tip.x * 0.75, tip.y * 0.75, tip.z + 0.45), rx * 0.72, 0.65, mul_rgb(col, 1.08), 6,
                  r2=rx * 0.45, alpha=0.80)


def _single_conifer(b: KitMesh, rng: random.Random, snow: bool, origin=(0, 0, 0)):
    h = rng.uniform(14.5, 22.0)
    girth = rng.uniform(0.17, 0.22)
    ox, oy, oz = origin
    # Bark trunk extending slightly below ground
    b.cyl((ox, oy, oz - 0.4), h * 0.02 + 0.16, h * 0.28 + 0.4, BARK_D, 5 if b.mid else 4, r2=h * 0.012 + 0.08, alpha=0.02)
    tiers = 4 if b.fine else 3 if b.mid else 2
    sides = 7 if b.fine else 5 if b.mid else 4
    green = mul_rgb(PINE, rng.uniform(0.88, 1.15))
    for t_idx in range(tiers):
        frac = t_idx / tiers
        z_low = oz + h * (0.14 + 0.20 * t_idx * (3.0 / tiers))
        z_high = oz + h if t_idx == tiers - 1 else z_low + h * (0.44 * (3.0 / tiers))
        rad = h * girth * (1.0 - 0.23 * t_idx * (3.0 / tiers))
        sway_low = max(0.05, (z_low - oz) / h * 0.45)
        sway_high = max(0.10, (z_high - oz) / h * 0.75)
        phase = rng.uniform(0, math.tau)
        rim = []
        for i in range(sides):
            a = phase + i * math.tau / sides
            r = rad * rng.uniform(0.86, 1.12)
            rim.append((ox + math.cos(a) * r, oy + math.sin(a) * r, z_low + rng.uniform(-0.025, 0.02) * h))
        apex = Vector((ox + rng.uniform(-0.10, 0.10), oy + rng.uniform(-0.10, 0.10), z_high))
        if snow:
            # Green lower skirt + thick snow-covered upper bough mantle capped to a single apex vertex
            line = rng.uniform(0.36, 0.48)
            mid_ring = [tuple(Vector(p).lerp(apex, line)) for p in rim]
            b.loft([rim, mid_ring], [mul_rgb(green, 0.8), green], close_start=b.mid, smooth=False, alpha=sway_low)
            v_mid = [b.bm.verts.new(p) for p in mid_ring]
            v_apex = b.bm.verts.new(apex)
            rgb_s0, rgb_s1 = lin(mul_rgb(SNOW, 0.92)), lin(SNOW)
            for i in range(sides):
                j = (i + 1) % sides
                f = b.bm.faces.new((v_mid[i], v_mid[j], v_apex))
                for lp, cl in zip(f.loops, (rgb_s0, rgb_s0, rgb_s1)):
                    lp[b.c] = (*cl, sway_high)
        else:
            v_rim = [b.bm.verts.new(p) for p in rim]
            v_apex = b.bm.verts.new(apex)
            if b.mid:
                f_bot = b.bm.faces.new(list(reversed(v_rim)))
                rgb_bot = lin(mul_rgb(green, 0.55))
                for lp in f_bot.loops:
                    lp[b.c] = (*rgb_bot, sway_low)
            rgb_lo, rgb_hi = lin(mul_rgb(green, 0.76)), lin(mul_rgb(green, 1.15))
            for i in range(sides):
                j = (i + 1) % sides
                f = b.bm.faces.new((v_rim[i], v_rim[j], v_apex))
                for lp, cl, sw in zip(f.loops, (rgb_lo, rgb_lo, rgb_hi), (sway_low, sway_low, sway_high)):
                    lp[b.c] = (*cl, sw)


def conifer(b: KitMesh, v: int):
    """4 boreal spruce/pine trees (14m - 22m)."""
    _single_conifer(b, random.Random(2300 + v * 29), snow=False)


def conifer_snow(b: KitMesh, v: int):
    """3 snow-laden arctic spruces (14m - 22m)."""
    _single_conifer(b, random.Random(2400 + v * 31), snow=True)


def _conifer_clump_mesh(b: KitMesh, v: int, snow: bool):
    """5-tree boreal cluster for GPU-instanced TreeRenderer (single LOD, <= 120 tris, exact UV0 u=around, v=height)."""
    rng = random.Random((2600 if snow else 2500) + v * 43)
    sides = 5
    spots = [(rng.uniform(-0.6, 0.6), rng.uniform(-0.6, 0.6))]
    start = rng.uniform(0, math.tau)
    for k in range(4):
        a = start + k * math.pi * 0.5 + rng.uniform(-0.3, 0.3)
        r = rng.uniform(2.6, 4.1)
        spots.append((math.cos(a) * r, math.sin(a) * r))

    for n, (sx, sy) in enumerate(spots):
        h = rng.uniform(18.5, 22.0) if n == 0 else rng.uniform(14.0, 19.5)
        girth = rng.uniform(0.15, 0.19)
        # Minimal 3-sided trunk
        tr = 0.28
        for i in range(3):
            a0, a1 = i * math.tau / 3.0, ((i + 1) % 3) * math.tau / 3.0
            p0 = Vector((sx + math.cos(a0) * tr, sy + math.sin(a0) * tr, 0.0))
            p1 = Vector((sx + math.cos(a1) * tr, sy + math.sin(a1) * tr, 0.0))
            p2 = Vector((sx + math.cos(a1) * tr * 0.65, sy + math.sin(a1) * tr * 0.65, h * 0.22))
            p3 = Vector((sx + math.cos(a0) * tr * 0.65, sy + math.sin(a0) * tr * 0.65, h * 0.22))
            verts = [b.bm.verts.new(p) for p in (p0, p1, p2, p3)]
            f = b.bm.faces.new(verts)
            col_t = (0.42, 0.33, 0.26, 0.0)
            for loop, uv in zip(f.loops, ((0.5, 0.0), (0.5, 0.0), (0.5, 0.02), (0.5, 0.02))):
                loop[b.c] = col_t
                loop[b.uv].uv = uv
        # Two overlapping cone whorls (total 20 tris per tree = 100 tris + 30 trunk? wait: 2*5 = 10 tris per tree = 50 + 30 = 80 tris total!)
        for tier in range(2):
            low = h * (0.12 if tier == 0 else 0.44)
            high = h * (0.66 if tier == 0 else 1.0)
            rad = h * girth * (1.0 if tier == 0 else 0.70)
            phase = rng.uniform(0, 1.0)
            shade_lo = 0.84 if tier == 0 else 0.92
            shade_hi = 1.0
            if snow and tier == 1:
                col_lo = (0.86, 0.90, 0.94)
                col_hi = (1.0, 1.0, 1.0)
            else:
                col_lo = (shade_lo, shade_lo, shade_lo)
                col_hi = (shade_hi, shade_hi, shade_hi)
            sw_lo = ((low / h) ** 2) * 0.6
            sw_hi = ((high / h) ** 2) * 0.6
            for i in range(sides):
                a0 = phase + i * math.tau / sides
                a1 = phase + (i + 1) * math.tau / sides
                q0 = Vector((sx + math.cos(a0) * rad, sy + math.sin(a0) * rad, low))
                q1 = Vector((sx + math.cos(a1) * rad, sy + math.sin(a1) * rad, low))
                qt = Vector((sx, sy, high))
                f = b.bm.faces.new([b.bm.verts.new(q0), b.bm.verts.new(q1), b.bm.verts.new(qt)])
                f.smooth = True
                uvs = ((i / sides, low / h), ((i + 1) / sides, low / h), ((i + 0.5) / sides, high / h))
                cols = ((*col_lo, sw_lo), (*col_lo, sw_lo), (*col_hi, sw_hi))
                for loop, uv, cl in zip(f.loops, uvs, cols):
                    loop[b.uv].uv = uv
                    loop[b.c] = cl


def conifer_clump(b: KitMesh, v: int):
    _conifer_clump_mesh(b, v, snow=False)


def conifer_snow_clump(b: KitMesh, v: int):
    _conifer_clump_mesh(b, v, snow=True)


def windsock(b: KitMesh, v: int):
    """Airfield mast with segmented orange/white wind cone swaying in the breeze."""
    b.box((0, 0, 0.12), (0.35, 0.35, 0.22), CONCRETE_D, alpha=0.0)
    b.cyl((0, 0, 0.20), 0.08, 5.9, WHITE, 6 if b.mid else 4, r2=0.05, alpha=0.0)
    if b.fine:
        b.box((0, 0.14, 5.95), (0.04, 0.16, 0.03), IRON, alpha=0.0)
    # 5 alternating orange/white cone bands streaming along +Y
    bands = 5 if b.fine else 3
    sides = 6 if b.mid else 4
    mouth = Vector((0, 0.25, 5.85))
    along = Vector((0, 1.0, -0.22)).normalized()
    rings, cols = [], []
    for k in range(bands + 1):
        t = k / bands
        r = 0.44 * (1.0 - 0.56 * t)
        c = mouth + along * (2.5 * t)
        ring = []
        for i in range(sides):
            a = i * math.tau / sides
            ring.append((c.x + math.cos(a) * r, c.y, c.z + math.sin(a) * r))
        rings.append(ring)
        cols.append(ORANGE if k % 2 == 0 else WHITE)
    verts = b.loft(rings, cols, smooth=True, alpha=0.0)
    for vert in verts:
        t = max(0.0, min(1.0, (vert.co.y - 0.25) / 2.5))
        for loop in vert.link_loops:
            c = loop[b.c]
            loop[b.c] = (c[0], c[1], c[2], t)


KINDS = (
    ("palm", palm, 5, 0, "s", "s"),
    ("acacia", acacia, 3, 0, "s", "s"),
    ("conifer", conifer, 4, 0, "s", "s"),
    ("conifer_snow", conifer_snow, 3, 0, "s", "s"),
    ("conifer_clump", conifer_clump, 2, 0, "", "t"),
    ("conifer_snow_clump", conifer_snow_clump, 2, 0, "", "t"),
    ("windsock", windsock, 1, 0, "s", "s"),
)
