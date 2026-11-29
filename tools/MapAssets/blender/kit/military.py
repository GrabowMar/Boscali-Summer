"""Military airbase, defense, radar, and fortification assets (12 kinds, 15 shapes)."""

import math
import random

from mathutils import Matrix, Vector

from .builder import KitMesh, around, door, ladder, lattice, railing, vent, window
from .palette import (
    BLACK,
    CONCRETE,
    CONCRETE_D,
    DARK,
    GLASS,
    GUNMETAL,
    HULL,
    IRON,
    MAT_CONCRETE,
    MAT_GABION,
    MAT_GLASS,
    MAT_METAL,
    OLIVE,
    OLIVE_D,
    PANEL,
    PANEL_D,
    RED,
    RUST,
    SANDBAG,
    SAND_D,
    STEEL,
    WHITE,
    YELLOW,
    mul_rgb,
)


def hangar_shelter(b: KitMesh, v: int):
    """Hardened Aircraft Shelter (HAS): open-front ribbed concrete arch vault, 30m x 22m, Z-up (+Y open).
    v=0 weathered concrete, v=1 olive camouflage painted."""
    shell = CONCRETE if v == 0 else OLIVE
    trim = CONCRETE_D if v == 0 else OLIVE_D
    inside = mul_rgb(CONCRETE_D, 0.72)
    steps = 10 if b.fine else 8 if b.mid else 6
    half_d = 11.2
    outer, inner = [], []
    for k in range(steps + 1):
        a = math.pi * k / steps
        outer.append((-15.0 * math.cos(a), 0.0, 9.2 * math.sin(a)))
        inner.append((-13.9 * math.cos(a), 0.0, 8.45 * math.sin(a)))

    # Concrete apron slab & deep side footings (-1.0m grounding skirt)
    b.box((0, 2.5, -0.45), (15.4, half_d + 4.0, 0.50), CONCRETE_D, alpha=MAT_CONCRETE)

    # Outer vault, inner vault, and front rim face
    for k in range(steps):
        p0, p1 = Vector(outer[k]), Vector(outer[k + 1])
        q0, q1 = Vector(inner[k]), Vector(inner[k + 1])
        f_off = Vector((0, half_d, 0))
        b_off = Vector((0, -half_d, 0))
        # Loft outer shell quad
        b.loft([[p0 + b_off, p1 + b_off, p1 + f_off, p0 + f_off]], shell, close_start=False)
        # Explicit outer/inner quads cleanly wound:
        from .palette import lin
        rgb_out = lin(mul_rgb(shell, 0.90 + 0.10 * math.sin(math.pi * (k + 0.5) / steps)))
        rgb_in = lin(inside)
        rgb_rim = lin(trim)
        a_shell = MAT_CONCRETE if v == 0 else MAT_METAL

        def add_quad(pts, rgb, alpha):
            vs = [b.bm.verts.new(pt) for pt in pts]
            f = b.bm.faces.new(vs)
            for lp in f.loops:
                lp[b.c] = (*rgb, alpha)

        add_quad((p0 + b_off, p0 + f_off, p1 + f_off, p1 + b_off), rgb_out, a_shell)
        add_quad((q0 + f_off, q0 + b_off, q1 + b_off, q1 + f_off), rgb_in, MAT_CONCRETE)
        add_quad((p0 + f_off, q0 + f_off, q1 + f_off, p1 + f_off), rgb_rim, MAT_CONCRETE)
        add_quad((p1 + b_off, q1 + b_off, q0 + b_off, p0 + b_off), rgb_rim, MAT_CONCRETE)

    # Closed rear wall (both outer & inner faces so inside never culls)
    back_poly = [(pt[0], -half_d, pt[2]) for pt in outer]
    from .palette import lin
    rgb_b = lin(mul_rgb(shell, 0.85))
    rgb_bi = lin(inside)
    f_back = b.bm.faces.new([b.bm.verts.new(pt) for pt in reversed(back_poly)])
    for lp in f_back.loops:
        lp[b.c] = (*rgb_b, MAT_CONCRETE if v == 0 else MAT_METAL)
    back_in = [(pt[0], -half_d + 0.05, pt[2]) for pt in inner]
    f_back_in = b.bm.faces.new([b.bm.verts.new(pt) for pt in back_in])
    for lp in f_back_in.loops:
        lp[b.c] = (*rgb_bi, MAT_CONCRETE)

    if b.mid:
        # Heavy structural arch ribs & recessed blast door pockets flanking the entrance
        for y in (-half_d + 1.4, 0.0, half_d - 1.4):
            for k in range(steps):
                p0, p1 = Vector(outer[k]) * 1.035, Vector(outer[k + 1]) * 1.035
                p0.y, p1.y = y - 0.55, y + 0.55
                b.beam((p0.x, y, p0.z), (p1.x, y, p1.z), 0.35, trim, 4, alpha=MAT_CONCRETE)
        for side in (-1, 1):
            b.box((side * 15.2, half_d - 1.0, 2.6), (1.3, 1.5, 2.8), trim, bevel=0.1, alpha=MAT_CONCRETE)
            b.box((side * 14.2, half_d + 0.1, 2.2), (0.35, 0.15, 2.2), YELLOW, alpha=MAT_METAL)
        # Rear jet-blast exhaust louver bay
        vent(b, (0, -half_d - 0.15, 2.8), (5.5, 0.5, 2.4), yaw=180, louvres=4)
    if b.fine:
        # Roof ventilation cowls & lightning rods + doorway stencil
        for y in (-5.0, 5.0):
            b.cyl((0, y, 9.2), 0.7, 0.9, PANEL_D, 6)
        b.decal((15.2, half_d + 0.52, 3.2), (0.8, 0.8), (-90, 0, 0), (1, 0))


def control_tower(b: KitMesh, v: int):
    """Nuclear Option airbase ATC tower: chamfered shaft, stair core, cantilevered angled glass cab & ASR radar."""
    # Deep foundation plinth
    b.box((0, 0, -0.2), (3.4, 3.4, 0.8), CONCRETE_D, alpha=MAT_CONCRETE)
    # Main chamfered concrete shaft + attached stairwell core
    b.box((0, 0, 5.4), (2.3, 2.3, 5.4), CONCRETE, bevel=0.14, alpha=MAT_CONCRETE)
    b.box((3.2, -0.6, 5.0), (1.1, 1.8, 5.0), CONCRETE_D, bevel=0.10, alpha=MAT_CONCRETE)
    # Ground mechanical annex
    b.box((-3.8, -0.8, 1.7), (1.8, 2.6, 1.8), PANEL, bevel=0.08)
    if b.mid:
        door(b, (-3.8, 1.82, 1.2), 1.3, 2.2, 0)
        vent(b, (-5.62, -0.8, 1.8), (0.2, 2.2, 1.1), yaw=-90, louvres=4)
        for z in (3.0, 5.8, 8.6):
            window(b, (0, 2.32, z), 1.1, 1.4, yaw=0)
    # Cantilevered catwalk deck at 10.8m
    b.box((0, 0, 10.95), (3.6, 3.6, 0.22), CONCRETE_D, bevel=0.08, alpha=MAT_CONCRETE)
    if b.fine:
        railing(b, (-3.4, -3.4, 11.17), (3.4, -3.4, 11.17), 0.9, 4)
        railing(b, (-3.4, 3.4, 11.17), (3.4, 3.4, 11.17), 0.9, 4)
        railing(b, (-3.4, -3.4, 11.17), (-3.4, 3.4, 11.17), 0.9, 4)
        railing(b, (3.4, -3.4, 11.17), (3.4, 3.4, 11.17), 0.9, 4)

    # Angled tinted observation cab (flare outward toward top, octagonal/square)
    sides = 8 if b.mid else 4
    sill_r, head_r = 2.65, 3.35
    phase = math.pi / sides
    sill_ring = [(math.cos(phase + i * math.tau / sides) * sill_r, math.sin(phase + i * math.tau / sides) * sill_r, 11.17) for i in range(sides)]
    head_ring = [(math.cos(phase + i * math.tau / sides) * head_r, math.sin(phase + i * math.tau / sides) * head_r, 13.55) for i in range(sides)]
    b.loft([sill_ring, head_ring], [GLASS, GLASS], smooth=False, alpha=MAT_GLASS)
    if b.mid:
        # Structural mullions around cab
        for i in range(sides):
            b.beam(sill_ring[i], head_ring[i], 0.11, PANEL_D, 4)
    # Overhanging cab roof + roof radar & comms
    b.box((0, 0, 13.78), (3.75, 3.75, 0.25), CONCRETE, bevel=0.1, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 14.0), 0.55, 1.0, PANEL_D, 6)
    b.box((0, 0, 15.2), (1.8, 0.22, 0.48), WHITE, rot=(0, 0, 28))
    if b.mid:
        b.box((-1.8, -1.6, 14.35), (0.7, 0.6, 0.4), PANEL)
        b.beam((2.0, 1.8, 14.0), (2.0, 1.8, 16.8), 0.06, IRON, 3)
        b.beam((-2.2, 1.8, 14.0), (-2.2, 1.8, 16.2), 0.05, RED, 3)


def radar_dome(b: KitMesh, v: int):
    """Geodesic radome on chamfered octagonal concrete pedestal with equipment annex & stair."""
    b.cyl((0, 0, -0.6), 5.6, 1.2, CONCRETE_D, 8, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 0.6), 5.1, 5.4, CONCRETE, 8, r2=4.9, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 6.0), 5.4, 0.55, CONCRETE_D, 8, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 6.55), 4.3, 0.6, PANEL_D, 10)
    # True geodesic dome sphere (seated deeply into collar at all subdivisions)
    subdiv = 2 if b.fine else 1
    import bmesh
    vs = bmesh.ops.create_icosphere(b.bm, subdivisions=subdiv, radius=6.05)["verts"]
    bmesh.ops.delete(b.bm, geom=[q for q in vs if q.co.z < -4.75], context='VERTS')
    vs = [q for q in vs if q.is_valid]
    b._add(vs, WHITE, Matrix.Translation((0, 0, 10.1)), smooth=lambda f: False, alpha=MAT_CONCRETE)
    if b.mid:
        door(b, (0, 5.02, 2.0), 1.3, 2.3, 0)
        b.box((0, 5.8, 0.5), (1.4, 1.0, 0.35), CONCRETE_D, alpha=MAT_CONCRETE)
        b.box((-6.4, -1.5, 1.6), (2.0, 2.8, 1.6), PANEL, bevel=0.08)
        b.beam((0, 0, 16.05), (0, 0, 18.8), 0.06, IRON, 3)
    if b.fine:
        ladder(b, (4.95, 0, 0.6), 5.4, 90, rungs=8)
        vent(b, (-8.42, -1.5, 1.8), (0.2, 1.6, 0.9), yaw=-90, louvres=3)
        b.decal((0, 5.05, 4.0), (0.8, 0.8), (-90, 0, 0), (1, 1))


def radar_tower(b: KitMesh, v: int):
    """38m lattice search radar tower with curved phased-array sail, work platform, and shelter."""
    b.box((0, 0, -0.4), (4.2, 4.2, 0.8), CONCRETE_D, alpha=MAT_CONCRETE)
    lattice(b, (0, 0, 0.4), (0, 0, 29.0), 6.8, 4.2, IRON, bays=6)
    b.box((0, 0, 29.3), (4.0, 4.0, 0.35), PANEL_D)
    b.box((0, 0, 31.0), (2.2, 2.2, 1.4), PANEL, bevel=0.1)
    b.cyl((0, 0, 32.4), 1.0, 1.5, IRON, 8)
    # Curved search radar sail (3-panel concave curve)
    for dx, ang in ((-4.2, -14), (0.0, 0), (4.2, 14)):
        b.box((dx, 0.6 - abs(dx) * 0.12, 36.2), (2.2, 0.25, 2.6), DARK, (-10, 0, ang))
    if b.mid:
        # Rear truss support + feed horn boom
        b.beam((0, -0.5, 34.4), (0, 4.2, 35.4), 0.20, IRON, 4)
        b.box((0, 4.3, 35.4), (0.45, 0.35, 0.45), WHITE)
        b.box((7.2, -4.8, 1.6), (2.8, 2.2, 1.6), OLIVE, bevel=0.06)
        b.box((7.2, -4.8, 3.3), (3.0, 2.4, 0.18), PANEL_D)
    if b.fine:
        door(b, (7.2, -2.58, 1.4), 1.1, 2.1, 0)
        ladder(b, (3.2, 0, 0.4), 28.6, 90, cage=True, rungs=16)
        railing(b, (-3.9, -3.9, 29.65), (3.9, -3.9, 29.65), 0.9, 4)
        railing(b, (-3.9, 3.9, 29.65), (3.9, 3.9, 29.65), 0.9, 4)


def dish(b: KitMesh, v: int):
    """26m deep-space / SATCOM tracking dish: v=0 skyward (-24 deg), v=1 horizon (-76 deg)."""
    tilt = -24.0 if v == 0 else -76.0
    m = Matrix.Translation((0, 0, 14.5)) @ Matrix.Rotation(math.radians(tilt), 4, 'X')
    b.box((0, 0, -0.3), (5.2, 5.2, 1.2), CONCRETE_D, alpha=MAT_CONCRETE)
    b.box((0, 0, 2.2), (4.6, 4.6, 1.6), CONCRETE, bevel=0.12, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 3.8), 3.3, 7.6, WHITE, 10, r2=2.5, alpha=MAT_CONCRETE)
    for side in (-1, 1):
        b.box((side * 3.3, 0, 13.0), (0.7, 1.6, 3.0), PANEL_D)
    # True parabolic reflector dish (lofted double-sided rim + central feed cap)
    segs = 14 if b.fine else 10 if b.mid else 6
    r_steps = (1.2, 4.5, 8.6, 12.6) if b.mid else (1.2, 12.6)
    z_steps = (0.0, 0.6, 2.1, 4.4) if b.mid else (0.0, 4.4)
    rings_front, rings_back = [], []
    for rad, zz in zip(r_steps, z_steps):
        ring_f, ring_b = [], []
        for i in range(segs):
            a = i * math.tau / segs
            p_f = m @ Vector((math.cos(a) * rad, math.sin(a) * rad, zz))
            p_b = m @ Vector((math.cos(a) * rad, math.sin(a) * rad, zz - 0.35))
            ring_f.append(tuple(p_f))
            ring_b.append(tuple(p_b))
        rings_front.append(ring_f)
        rings_back.append(ring_b)
    b.loft(rings_front, [WHITE] * len(rings_front), close_start=False, smooth=True, alpha=MAT_METAL)
    b.loft(list(reversed(rings_back)), [PANEL_D] * len(rings_back), close_end=True, smooth=False, alpha=MAT_METAL)
    # Central feed cap & rear hub + counterweight
    b.cyl(m @ Vector((0, 0, -0.2)), 1.6, 0.7, PANEL_D, 10, rot=(tilt, 0, 0))
    hub = m @ Vector((0, 0, -1.8))
    b.cyl(hub, 3.2, 2.2, PANEL_D, 8, rot=(tilt, 0, 0))
    if b.mid:
        focus = m @ Vector((0, 0, 11.2))
        for k in range(3):
            a = k * math.tau / 3.0 + 0.5
            base_pt = m @ Vector((10.8 * math.sin(a), 10.8 * math.cos(a), 3.6))
            b.beam(base_pt, focus, 0.14, IRON, 4)
        b.box(focus, (0.75, 0.75, 0.8), PANEL_D, (tilt, 0, 0))
        b.cyl(m @ Vector((0, 0, -5.4)), 2.4, 3.6, IRON, 8, r2=3.0, rot=(tilt, 0, 0))
        door(b, (0, 4.62, 2.0), 1.2, 2.0, 0)
    if b.fine:
        b.box((6.5, -1.0, 1.2), (1.6, 2.2, 1.2), PANEL_D)
        ladder(b, (-3.4, 0, 3.8), 7.2, -90, rungs=8)


def radio_mast(b: KitMesh, v: int):
    """45m aviation-painted red/white triangular steel lattice mast with guy wires & microwave horns."""
    b.box((0, 0, -0.3), (2.2, 2.2, 0.6), CONCRETE_D, alpha=MAT_CONCRETE)
    h = 45.0
    reach = 1.25
    bands = 5 if b.mid else 3
    if b.lod == 2:
        b.cyl((0, 0, 0.3), 1.1, h, RED, 3, r2=0.8)
    else:
        legs = [(math.cos(math.pi * (0.5 + i * 2.0 / 3.0)) * reach, math.sin(math.pi * (0.5 + i * 2.0 / 3.0)) * reach) for i in range(3)]
        for k in range(bands):
            z0 = 0.3 + (h - 0.3) * k / bands
            z1 = 0.3 + (h - 0.3) * (k + 1) / bands
            col = RED if k % 2 == 0 else WHITE
            for i in range(3):
                j = (i + 1) % 3
                b.beam((legs[i][0], legs[i][1], z0), (legs[i][0], legs[i][1], z1), 0.14, col, 4)
                b.beam((legs[i][0], legs[i][1], z1), (legs[j][0], legs[j][1], z1), 0.08, col, 3)
                if b.fine:
                    b.beam((legs[i][0], legs[i][1], z0), (legs[j][0], legs[j][1], z1), 0.07, col, 3)
        if b.mid:
            for lx, ly in legs:
                vdir = Vector((lx, ly, 0)).normalized()
                b.beam((lx, ly, 31.0), (vdir.x * 20.0, vdir.y * 20.0, 0.0), 0.05, STEEL, 3)
    if b.mid:
        b.cyl((0, 1.3, 24.0), 0.85, 0.6, WHITE, 8, r2=0.3, rot=(90, 0, 0))
        b.box((3.2, 0, 1.2), (1.4, 1.6, 1.2), PANEL, bevel=0.06)
    b.ball((0, 0, h + 0.5), 0.35, RED, 6)


def antenna_field(b: KitMesh, v: int):
    """3x3 HF dipole mast array (60m x 60m) with feeder bus lines & armored comms hut."""
    for i in (-1, 0, 1):
        for j in (-1, 0, 1):
            x, y = i * 26.0, j * 26.0
            b.box((x, y, -0.1), (0.85, 0.85, 0.45), CONCRETE_D, alpha=MAT_CONCRETE)
            b.cyl((x, y, 0.3), 0.28, 22.0, IRON, 4 if b.mid else 3, r2=0.14)
            if b.fine or (b.mid and (i + j) % 2 == 0):  # LOD1 keeps the dipoles on 5 of the 9 masts
                b.box((x, y, 20.5), (3.4, 0.10, 0.10), STEEL)
                b.box((x, y, 18.5), (0.10, 3.4, 0.10), STEEL)
    if b.fine:
        for j in (-1, 0, 1):
            b.beam((-26, j * 26, 21.5), (26, j * 26, 21.5), 0.04, IRON, 3)
            b.beam((j * 26, -26, 21.5), (j * 26, 26, 21.5), 0.04, IRON, 3)
    b.box((34, 34, 1.4), (3.0, 2.4, 1.6), HULL, bevel=0.08)
    if b.mid:
        door(b, (34, 31.58, 1.2), 1.1, 2.1, 180)
        vent(b, (37.02, 34, 1.6), (0.2, 1.4, 0.8), yaw=90, louvres=3)


def tunnel_portal(b: KitMesh, v: int):
    """Reinforced mountain bunker portal (30m wide, +Y outward, open doorway interior)."""
    b.box((0, 13.0, -0.35), (12.0, 8.0, 0.45), CONCRETE_D, alpha=MAT_CONCRETE)
    for side in (-1, 1):
        b.box((side * 12.8, 0, 6.8), (2.2, 8.2, 7.6), CONCRETE, bevel=0.14, alpha=MAT_CONCRETE)
        b.box((side * 20.0, 3.5, 4.6), (5.2, 5.2, 5.4), CONCRETE_D, taper=0.58, alpha=MAT_CONCRETE)
    b.box((0, 0, 15.6), (15.6, 8.4, 1.6), CONCRETE, bevel=0.15, alpha=MAT_CONCRETE)
    b.box((0, -1.0, 18.0), (12.6, 6.2, 1.0), CONCRETE_D, alpha=MAT_CONCRETE)
    b.box((0, -6.2, 7.0), (10.6, 0.5, 7.0), BLACK)
    # Sliding armored blast door leaves (left shut, right half-retracted)
    b.box((-5.3, 4.2, 7.0), (5.3, 0.65, 7.0), PANEL_D, bevel=0.08)
    b.box((9.2, 3.2, 7.0), (1.6, 0.65, 7.0), PANEL_D, bevel=0.08)
    if b.mid:
        b.box((-5.3, 4.9, 1.0), (5.2, 0.06, 0.9), YELLOW)
        for z in (7.5, 11.8):
            b.box((-5.3, 4.9, z), (5.0, 0.08, 0.30), IRON)
        b.cyl((8, -3, 18.8), 1.4, 3.8, STEEL, 8)
    if b.fine:
        for x in (-10.0, 10.0):
            b.cyl((x, 20.0, 0), 0.35, 1.3, YELLOW, 6)
        b.box((15.8, 11.5, 1.5), (1.3, 1.3, 1.5), PANEL_D)
        b.decal((-5.3, 4.9, 4.8), (1.8, 1.3), (-90, 0, 0), (1, 2))


def bunker(b: KitMesh, v: int):
    """2 concrete fortifications: v=0 hexagonal pillbox with embrasures, v=1 command bunker with blast wall."""
    if v == 0:
        b.cyl((0, 0, -0.6), 8.2, 1.6, CONCRETE_D, 6, r2=7.4, alpha=MAT_CONCRETE)
        b.cyl((0, 0, 1.0), 7.1, 3.3, CONCRETE, 6, r2=6.4, alpha=MAT_CONCRETE)
        b.cyl((0, 0, 4.3), 7.5, 1.1, CONCRETE_D, 6, r2=6.6, alpha=MAT_CONCRETE)
        for k in (-1, 0, 1):
            a = k * math.pi / 3.0
            b.box((5.85 * math.sin(a), 5.85 * math.cos(a), 3.1), (2.2, 0.32, 0.42), BLACK, (0, 0, -math.degrees(a)))
        b.box((0, -8.0, 1.4), (2.0, 3.0, 1.6), CONCRETE, bevel=0.1, alpha=MAT_CONCRETE)
        if b.mid:
            b.box((0, -11.02, 1.3), (0.85, 0.12, 1.2), BLACK)
            b.cyl((2.4, -2.0, 5.4), 0.45, 0.9, IRON, 6)
            for k in (-1, 1):
                b.rock((k * 8.4, 3.0, 0.3), 2.5, SANDBAG, 12 + k, (1.2, 1.0, 0.48), alpha=MAT_GABION)
        if b.fine:
            b.decal((0, -10.02, 2.0), (0.9, 0.7), (90, 0, 0), (3, 1))
        return

    b.box((0, 0, 2.8), (10.0, 8.0, 3.4), CONCRETE, taper=0.88, bevel=0.16, alpha=MAT_CONCRETE)
    b.box((0, 0, 6.4), (9.8, 7.8, 0.5), CONCRETE_D, bevel=0.1, alpha=MAT_CONCRETE)
    b.box((0, 12.0, 2.0), (6.0, 0.85, 2.4), CONCRETE_D, bevel=0.1, alpha=MAT_CONCRETE)
    b.box((0, 7.6, 1.7), (1.3, 0.35, 1.7), BLACK)
    b.box((-13.0, -2.0, 1.8), (3.5, 5.0, 2.2), CONCRETE, taper=0.86, bevel=0.1, alpha=MAT_CONCRETE)
    if b.mid:
        for x in (-6.0, 6.0):
            b.box((x, 7.3, 4.0), (1.6, 0.25, 0.35), BLACK)
        b.beam((-7.0, -5.0, 6.9), (-7.0, -5.0, 20.5), 0.18, IRON, 4)
        b.box((-7.0, -5.0, 18.5), (2.0, 0.08, 0.08), IRON)
        vent(b, (-16.52, -2.0, 2.0), (0.2, 2.2, 1.0), yaw=-90, louvres=3)
    if b.fine:
        for k in range(3):
            b.rock((-8.0 + 8.0 * k, 13.4, 0.4), 1.5, SANDBAG, 20 + k, (1.4, 1.0, 0.55), alpha=MAT_GABION)
        b.decal((0, 12.86, 2.3), (1.2, 0.8), (-90, 0, 0), (2, 1))


def revetment(b: KitMesh, v: int):
    """HESCO gabion U-wall aircraft/artillery revetment (34m, open toward +Y)."""
    b.box((0, 0, 0.0), (13.2, 13.2, 0.35), CONCRETE_D, alpha=MAT_CONCRETE)
    cells = [(x, -15.0, 0) for x in (-12.75, -4.25, 4.25, 12.75)] + [
        (s * 15.0, y, 90) for s in (-1, 1) for y in (-6.5, 2.0, 10.5)
    ]
    if not b.mid:
        b.box((0, -15.0, 2.2), (17.0, 2.0, 2.6), SANDBAG, taper=0.82, alpha=MAT_GABION)
        for side in (-1, 1):
            b.box((side * 15.0, 2.0, 2.2), (2.0, 13.0, 2.6), SANDBAG, taper=0.82, alpha=MAT_GABION)
        return
    for k, (x, y, yaw) in enumerate(cells):
        tall = 2.25 + 0.22 * (k % 3)
        b.box((x, y, tall - 0.2), (4.2, 2.0, tall + 0.2), SANDBAG, (0, 0, yaw), 0.88, alpha=MAT_GABION)
        b.box((x, y, 2.0 * tall + 0.05), (3.5, 1.5, 0.14), SAND_D, (0, 0, yaw), alpha=MAT_GABION)
    if b.fine:
        b.box((-9.0, -9.0, 1.0), (1.2, 2.2, 0.8), OLIVE, bevel=0.06)
        for k in range(3):
            b.cyl((9.0, -10.0 + 1.4 * k, 0.35), 0.45, 1.2, RED if k == 1 else OLIVE, 6)
        b.beam((11.5, 11.0, 0.3), (11.5, 11.0, 6.2), 0.10, IRON, 3)
        b.decal((0, -2.0, 0.36), (2.4, 1.2), (0, 0, 0), (0, 0))


def gun_emplacement(b: KitMesh, v: int):
    """Coastal artillery battery pit (24m), rotating armored gun house & long rifled barrel (+Y)."""
    b.cyl((0, 0, -0.5), 13.2, 1.7, CONCRETE_D, 8, alpha=MAT_CONCRETE)
    for k, x, y, yaw in around(8, 10.8):
        if k not in ((0,) if b.mid else (0, 1, 7)):
            b.box((x, y, 2.6), (4.7, 1.15, 1.45), CONCRETE, (0, 0, yaw), 0.84, bevel=0.08, alpha=MAT_CONCRETE)
    b.cyl((0, 0, 1.2), 4.6, 0.8, IRON, 10)
    b.box((0, 0.5, 3.8), (3.3, 2.7, 1.85), OLIVE, taper=0.74, bevel=0.14)
    b.box((0, -2.6, 3.2), (2.4, 1.4, 1.2), OLIVE, bevel=0.08)
    # Main gun barrel + muzzle brake
    b.beam((0, 2.0, 4.6), (0, 15.2, 6.8), 0.42, GUNMETAL, 8)
    if b.mid:
        b.beam((0, 14.4, 6.7), (0, 16.5, 7.05), 0.64, IRON, 8)
        b.beam((0, 2.4, 4.66), (0, 6.0, 5.27), 0.78, OLIVE_D, 8)
        b.cyl((1.3, -1.2, 5.4), 0.65, 0.75, OLIVE_D, 6)
        for side in (-1, 1):
            b.box((side * 7.0, -6.5, 1.9), (1.4, 0.9, 0.7), OLIVE, (0, 0, side * 40))
    if b.fine:
        b.box((0, -13.0, 0.6), (2.0, 3.0, 0.6), CONCRETE_D, alpha=MAT_CONCRETE)
        for k in range(3):
            b.rock((-6.0 + 6.0 * k, 12.6, 1.4), 1.6, SANDBAG, 30 + k, (1.4, 1.0, 0.55), alpha=MAT_GABION)


def tank_trap(b: KitMesh, v: int):
    """Line of steel Czech hedgehogs + post wire barrier (14m)."""
    for x in (-4.5, 0.0, 4.5):
        for k, (dx, dy) in enumerate(((1.0, 1.0), (-1.0, 1.0), (0.0, -1.2))):
            if b.mid or k < 2:
                b.beam((x - dx, -dy, -0.1), (x + dx, dy, 1.9), 0.13, RUST, 4)
    posts = (-7.0, -2.3, 2.3, 7.0)
    if b.mid:
        for x in posts:
            b.beam((x, 3.0, -0.1), (x, 3.0, 1.6), 0.07, IRON, 3)
    if b.fine:
        for k in range(3):
            b.beam((posts[k], 3.0, 1.5), (posts[k + 1], 3.0, 1.5), 0.025, IRON, 3)
            b.beam((posts[k], 3.0, 0.45), (posts[k + 1], 3.0, 1.5), 0.025, IRON, 3)
            b.beam((posts[k], 3.0, 1.5), (posts[k + 1], 3.0, 0.45), 0.025, IRON, 3)


KINDS = (
    ("hangar_shelter", hangar_shelter, 2, 1, "l", "m"),
    ("control_tower", control_tower, 1, 1, "l", "m"),
    ("radar_dome", radar_dome, 1, 1, "l", "m"),
    ("radar_tower", radar_tower, 1, 1, "l", "m"),
    ("dish", dish, 2, 1, "l", "m"),
    ("radio_mast", radio_mast, 1, 1, "l", "m"),
    ("antenna_field", antenna_field, 1, 0, "m", "m"),
    ("tunnel_portal", tunnel_portal, 1, 1, "l", "m"),
    ("bunker", bunker, 2, 1, "m", "m"),
    ("revetment", revetment, 1, 1, "m", "m"),
    ("gun_emplacement", gun_emplacement, 1, 1, "m", "m"),
    ("tank_trap", tank_trap, 1, 0, "s", "m"),
)
