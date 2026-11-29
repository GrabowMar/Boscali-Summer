"""Geology & polar ice scenery kinds (8 kinds, 31 shapes)."""

import math
import random

from mathutils import Vector, noise

from .builder import KitMesh
from .palette import (
    BASALT,
    BASALT_L,
    GUANO,
    ICE,
    ICE_DEEP,
    LICHEN,
    MAT_ROCK,
    SANDSTONE,
    SNOW,
    STONE,
    STONE_D,
    mix_rgb,
    mul_rgb,
)


def _organic_rock_lump(b: KitMesh, center, radii, seed, col, subdiv=2, rough=0.42, lean=(0.0, 0.0), flat_base=True):
    """Stratified angular rock lump with flat-seated bottom."""
    import bmesh
    v = bmesh.ops.create_icosphere(b.bm, subdivisions=subdiv, radius=1.0)["verts"]
    svec = Vector((seed * 7.3, seed * 3.7, seed * 2.1))
    for q in v:
        p = q.co
        n1 = noise.noise(p * 1.3 + svec)
        n2 = noise.noise(p * 2.9 + Vector((seed * 1.1, 0.0, seed * 2.7)))
        # Angular planar facet cuts + bedding strata
        strata = 0.16 * math.sin(p.z * 6.5 + seed)
        disp = 1.0 + rough * n1 + rough * 0.38 * n2 + strata * rough
        p.x *= disp * radii[0]
        p.y *= disp * radii[1]
        p.z *= disp * radii[2]
        if flat_base and p.z < -radii[2] * 0.45:
            p.z = -radii[2] * 0.45 + (p.z + radii[2] * 0.45) * 0.2
        p.x += lean[0] * max(0.0, p.z + radii[2] * 0.4)
        p.y += lean[1] * max(0.0, p.z + radii[2] * 0.4)
        p.x += center[0]
        p.y += center[1]
        p.z += center[2]
    faces = b._add(v, col, None, alpha=MAT_ROCK)
    # Tint upward faces slightly lighter / weathered
    for f in faces:
        f.normal_update()
        up = max(0.0, f.normal.z)
        if up > 0.35:
            tint = mix_rgb(col, LICHEN if sum(col) > 250 else BASALT_L, up * 0.32)
            from .palette import lin
            rgb = lin(tint)
            for loop in f.loops:
                loop[b.c] = (rgb[0], rgb[1], rgb[2], MAT_ROCK)
    return faces


def boulder(b: KitMesh, v: int):
    """5 desert/alpine weathered boulders (1.5m - 6m). Non-solid scatter, tight LOD1/LOD2 budget."""
    rng = random.Random(300 + v * 41)
    size = 1.6 + v * 1.05
    r = size * 0.5
    col = mix_rgb(SANDSTONE, STONE, (v % 3) * 0.35)
    subdiv = 2 if b.fine else 1
    squash = rng.uniform(0.54, 0.78)
    _organic_rock_lump(
        b, (0, 0, r * squash * 0.32),
        (r * rng.uniform(0.95, 1.15), r * rng.uniform(0.75, 1.0), r * squash),
        seed=20 + v * 7, col=col, subdiv=subdiv, rough=0.38,
        lean=(rng.uniform(-0.18, 0.18), rng.uniform(-0.15, 0.15)),
    )


def boulder_dark(b: KitMesh, v: int):
    """3 dark volcanic basalt blocks for Hvitsund/ash zones."""
    rng = random.Random(400 + v * 53)
    size = 1.8 + v * 1.4
    r = size * 0.5
    col = mix_rgb(BASALT, BASALT_L, (v % 2) * 0.45)
    subdiv = 2 if b.fine else 1
    squash = rng.uniform(0.58, 0.85)
    _organic_rock_lump(
        b, (0, 0, r * squash * 0.30),
        (r * rng.uniform(0.9, 1.2), r * rng.uniform(0.72, 1.0), r * squash),
        seed=60 + v * 11, col=col, subdiv=subdiv, rough=0.46,
        lean=(rng.uniform(-0.22, 0.22), rng.uniform(-0.18, 0.18)),
    )


def outcrop(b: KitMesh, v: int):
    """4 tilted strata rock outcrops (10m - 28m, Z-up fixed). Grounding skirt extends to -1.5m."""
    rng = random.Random(900 + v * 37)
    primary, secondary = (SANDSTONE, STONE_D) if v % 2 else (BASALT_L, BASALT)
    width = 11.5 + v * 4.2
    height = width * rng.uniform(0.52, 0.72)
    yaw = rng.uniform(0, 360)
    lean = (rng.uniform(-0.22, 0.22), rng.uniform(-0.18, 0.18))

    # Main fractured rock body + grounding talus
    _organic_rock_lump(
        b, (0, 0, height * 0.24 - 0.8),
        (width * 0.48, width * 0.36, height * 0.56),
        seed=100 + v * 13, col=primary, subdiv=2 if b.fine else 1, rough=0.45, lean=lean,
    )
    if b.mid:
        # Tilted sedimentary bedding slabs jutting out of the main mass
        layers = 4 if b.fine else 2
        for k in range(layers):
            ang = math.radians(yaw + k * 75 + rng.uniform(-15, 15))
            dist = width * rng.uniform(0.18, 0.34)
            cx, cy = math.cos(ang) * dist, math.sin(ang) * dist
            cz = height * (0.14 + 0.15 * k)
            b.box(
                (cx, cy, cz),
                (width * rng.uniform(0.18, 0.28), width * rng.uniform(0.14, 0.22), rng.uniform(0.9, 1.8)),
                secondary if k % 2 else primary,
                rot=(rng.uniform(-12, 12), rng.uniform(-14, 14), yaw + k * 35),
                taper=0.78, alpha=MAT_ROCK,
            )
    if b.mid:
        # Weathered side buttress
        ang2 = math.radians(yaw + 145)
        _organic_rock_lump(
            b, (math.cos(ang2) * width * 0.30, math.sin(ang2) * width * 0.30, height * 0.10 - 0.6),
            (width * 0.26, width * 0.22, height * 0.34),
            seed=140 + v * 9, col=secondary, subdiv=1, rough=0.42,
        )


def sea_stack(b: KitMesh, v: int):
    """3 towering wave-undercut coastal sea stacks (26m - 54m) with wet tide line and guano cap."""
    rng = random.Random(550 + v * 29)
    height = 28.0 + v * 12.0
    radius = height * rng.uniform(0.21, 0.27)
    sides = 9 if b.fine else 7 if b.mid else 5
    rings_n = 7 if b.fine else 5 if b.mid else 4
    # Wave-cut undercut near waterline (z=0..4), bulging mid-cliff, tapered jagged summit
    profile = [1.35, 1.15, 0.78, 0.96, 0.90, 0.72, 0.42]
    z_fracs = [-6.0, 0.5, 4.0, height * 0.32, height * 0.60, height * 0.84, height]
    lean_ang = rng.uniform(0, math.tau)
    lean_amt = height * rng.uniform(0.04, 0.11)
    rings = []
    cols = []
    for k in range(rings_n):
        idx = round(k * (len(profile) - 1) / (rings_n - 1))
        z = z_fracs[idx]
        t = max(0.0, z / height)
        cx = math.cos(lean_ang) * lean_amt * t * t
        cy = math.sin(lean_ang) * lean_amt * t * t
        ring = []
        for i in range(sides):
            a = i * math.tau / sides + k * 0.19
            r = radius * profile[idx] * rng.uniform(0.80, 1.18)
            ring.append((cx + math.cos(a) * r, cy + math.sin(a) * r * 0.86, z + rng.uniform(-0.03, 0.03) * height))
        rings.append(ring)
        if z < 3.0:
            cols.append(BASALT)
        elif k >= rings_n - 1:
            cols.append(GUANO)
        elif k >= rings_n - 2:
            cols.append(mix_rgb(STONE_D, GUANO, 0.45))
        else:
            cols.append(mul_rgb(BASALT_L, 0.92 if k % 2 else 1.05))
    b.loft(rings, cols, close_end=True, smooth=False, alpha=MAT_ROCK)
    if b.mid:
        # Secondary companion skerry spire at the base
        ang = lean_ang + math.pi * 0.75
        sx, sy = math.cos(ang) * radius * 1.15, math.sin(ang) * radius * 1.15
        _organic_rock_lump(
            b, (sx, sy, height * 0.14 - 2.0),
            (radius * 0.44, radius * 0.36, height * 0.28),
            seed=200 + v * 17, col=BASALT_L, subdiv=1, rough=0.45, flat_base=False,
        )


def cairn(b: KitMesh, v: int):
    """2 weathered Saharan route-marker stone cairns."""
    rng = random.Random(620 + v * 19)
    col = mix_rgb(SANDSTONE, STONE, 0.3)
    segs = 6 if b.fine else 5 if b.mid else 4
    b.cyl((0, 0, -0.1), 1.35, 0.35, SANDSTONE, segs, r2=0.85, alpha=MAT_ROCK)
    tiers = 5 if b.fine else 3
    z = 0.20
    for k in range(tiers):
        t = k / max(1, tiers - 1)
        r = (0.72 - 0.44 * t) * rng.uniform(0.9, 1.1)
        h = (0.38 - 0.10 * t) * rng.uniform(0.85, 1.15)
        ox = rng.uniform(-0.08, 0.08) + (0.06 * v if k > 1 else 0.0)
        oy = rng.uniform(-0.08, 0.08)
        b.cyl((ox, oy, z), r, h, mul_rgb(col, 0.88 + 0.14 * (k % 2)), segs,
              r2=r * 0.86, rot=(rng.uniform(-4, 4), rng.uniform(-4, 4), k * 27), alpha=MAT_ROCK)
        z += h * 0.92


def ice_floe(b: KitMesh, v: int):
    """6 jagged polygonal sea-ice floe plates (Z-up fixed, 14m - 26m across)."""
    rng = random.Random(1700 + v * 23)
    sides = 8 if b.fine else 6 if b.mid else 4
    rx = rng.uniform(7.5, 13.5)
    ry = rx * rng.uniform(0.65, 0.95)
    phase = rng.uniform(0, math.tau)
    outline = []
    for i in range(sides):
        a = phase + (i + rng.uniform(-0.22, 0.22)) * math.tau / sides
        rad = rng.uniform(0.76, 1.12)
        outline.append((math.cos(a) * rx * rad, math.sin(a) * ry * rad))
    bot = [(x * 0.92, y * 0.92, -1.2) for x, y in outline]
    rim = [(x, y, rng.uniform(0.7, 1.25)) for x, y in outline]
    top = [(x * 0.78, y * 0.78, rng.uniform(0.9, 1.35)) for x, y in outline]
    b.loft([bot, rim, top], [ICE_DEEP, ICE, SNOW], close_end=True, smooth=False)
    if b.mid:
        # Low tapered snowdrift hummock on the plate
        b.box((rng.uniform(-rx * 0.2, rx * 0.2), rng.uniform(-ry * 0.2, ry * 0.2), 1.20),
              (rx * 0.28, ry * 0.18, 0.28), SNOW, rot=(0, 0, rng.uniform(0, 180)), taper=0.40)


def iceberg(b: KitMesh, v: int):
    """5 sculpted polar icebergs (28m - 58m, Z-up fixed) with deep submerged keel, wave notch, and snow crown."""
    rng = random.Random(1300 + v * 17)
    rx = rng.uniform(16.0, 26.0)
    ry = rx * rng.uniform(0.68, 0.92)
    h = rng.uniform(22.0, 36.0) if v % 2 == 0 else rng.uniform(15.0, 23.0)
    sides = 10 if b.fine else 7 if b.mid else 5
    wedge = (v % 2 == 1)
    turn_a = rng.uniform(0, math.tau)
    peak_off = Vector((math.cos(turn_a) * rx * 0.22, math.sin(turn_a) * ry * 0.22))

    # Rings from -7m submerged keel -> waterline notch -> vertical fluted ice cliff -> snow crown
    z_steps = [-7.0, 0.6, 2.8, h * 0.45, h * 0.78, h]
    w_steps = [0.94, 1.03, 0.92, 0.80 if wedge else 0.64, 0.56 if wedge else 0.36, 0.24 if wedge else 0.14]
    rings = []
    cols = []
    for k, (zk, wk) in enumerate(zip(z_steps, w_steps)):
        t = max(0.0, zk / h)
        ring = []
        for i in range(sides):
            a = i * math.tau / sides + (0.08 * k)
            jitter = rng.uniform(0.94, 1.06) if k < 3 else rng.uniform(0.78, 1.18)
            z_mod = zk
            if wedge and k >= 3:
                z_mod *= 0.48 + 0.52 * (0.5 + 0.5 * math.cos(a - turn_a))
            px = peak_off.x * t * t + math.cos(a) * rx * wk * jitter
            py = peak_off.y * t * t + math.sin(a) * ry * wk * jitter
            ring.append((px, py, z_mod))
        rings.append(ring)
        cols.append(ICE_DEEP if k == 0 else ICE if k < 4 else SNOW)
    b.loft(rings, cols, close_end=True, smooth=False)

    if b.mid:
        # Calved secondary spur / ice shelf at waterline
        ang = turn_a + math.pi * 0.85
        sx, sy = math.cos(ang) * rx * 0.78, math.sin(ang) * ry * 0.78
        b.box((sx, sy, h * 0.16), (rx * 0.32, ry * 0.24, h * 0.26), ICE,
              rot=(rng.uniform(-8, 8), rng.uniform(-8, 8), math.degrees(ang)), taper=0.68)
    if b.fine:
        # Angular faceted ice crag near summit
        b.cyl((peak_off.x, peak_off.y, h * 0.76), rx * 0.20, h * 0.28, SNOW, 5, r2=rx * 0.04,
              rot=(rng.uniform(-10, 10), rng.uniform(-10, 10), rng.uniform(0, 180)))


def iceberg_tabular(b: KitMesh, v: int):
    """3 monumental flat-topped Antarctic tabular shelf bergs (100m - 190m, Z-up fixed)."""
    rng = random.Random(1500 + v * 19)
    rx = rng.uniform(46.0, 82.0)
    ry = rx * rng.uniform(0.65, 0.85)
    h = rng.uniform(16.0, 24.0)
    sides = 12 if b.fine else 8 if b.mid else 6
    phase = rng.uniform(0, math.tau)

    outline = []
    for i in range(sides):
        a = phase + (i + rng.uniform(-0.18, 0.18)) * math.tau / sides
        c, s = math.cos(a), math.sin(a)
        # Superellipse rounded-rectangle shelf footprint
        r = (abs(c) ** 3.5 + abs(s) ** 3.5) ** (-1.0 / 3.5) * rng.uniform(0.90, 1.06)
        outline.append((c * r * rx, s * r * ry))

    z_steps = [-8.0, 0.8, 3.2, h * 0.92, h]
    w_steps = [0.96, 1.01, 0.99, 0.98, 0.93]
    rings = []
    cols = []
    for k, (zk, wk) in enumerate(zip(z_steps, w_steps)):
        rings.append([(x * wk, y * wk, zk + (rng.uniform(-0.8, 0.6) if k == 3 else 0.0)) for x, y in outline])
        cols.append(ICE_DEEP if k == 0 else ICE if k < 4 else SNOW)
    b.loft(rings, cols, close_end=True, smooth=False)

    if b.mid:
        # Calved buttress terrace along one flank
        b.box((rx * 0.72, 0, h * 0.28), (rx * 0.18, ry * 0.36, h * 0.32), ICE,
              rot=(0, rng.uniform(-6, 6), rng.uniform(-15, 15)), taper=0.88)


KINDS = (
    ("boulder", boulder, 5, 0, "s", "m"),
    ("boulder_dark", boulder_dark, 3, 0, "s", "m"),
    ("outcrop", outcrop, 4, 1, "m", "m"),
    ("sea_stack", sea_stack, 3, 1, "l", "m"),
    ("cairn", cairn, 2, 0, "s", "m"),
    ("ice_floe", ice_floe, 6, 0, "m", "i"),
    ("iceberg", iceberg, 5, 1, "l", "i"),
    ("iceberg_tabular", iceberg_tabular, 3, 1, "l", "i"),
)
