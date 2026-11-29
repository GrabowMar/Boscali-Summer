"""Aircraft wreck: a downed aircraft with its scorch trail, broken parts and abandoned gear (WP7 story kinds).

Parts breakdown (real-world dimensions, metres; model to these, then shrink nothing):
  v0 cargo plane (C-130 class, 29 m fuselage, 40 m span, 4 m fuselage diameter), broken behind the wing:
     forward fuselage 20 m x dia 3.8 (cockpit, windshield, high-wing root stub torn off at 3.0 m);
     detached wing panel 13 m x chord 4.2->2.2, 0.8 m thick, two engine nacelles (dia 1.2), one 3-blade prop;
     tail section 9 m taper dia 3.6->1.7, fin 5.5 m tall, tailplane 6 m span (one side torn);
     scorch streak 20 m x 4 m, spilled cargo (crates, drums, pallet), survivors' marker pole.
  v1 fighter (F-16 class, 15 m long, 9 m span), nose-down 30 deg in a gouge:
     fuselage 15 m x dia 1.8 with intake, canopy (blown off, 3 m away), fin 2.8 m, nozzle 1.3 m dia;
     starboard wing torn at 3 m, port wing 4.5 m panel lying aside with an unfired missile (3 m, dia 0.25);
     drop tank 3.5 m x dia 0.7; gouge 14 m x 2.6 m scorched with 0.6 m earth berms; ejected pilot's chute 3 x 4 m.
  v2 helicopter (UH-60 class: cabin 4.5 x 2.4 x 2.5 m, boom 7 m, rotor dia 16 m) lying on its side:
     cabin + nose, tail boom kinked, fin 2 m and tail rotor dia 3 m, skids 4 m, open sliding door;
     four main blades 7 m x chord 0.6: one up and kinked, one bent to the ground, one snapped stub, one across the boom;
     scorch 6 x 5 m under the engine deck, stretcher, medic bag and ammo cans.
Detail ladder: LOD0 everything; LOD1 drops props, ribs, thin parts, small debris and gear; LOD2 keeps only the silhouette."""

import math
import random

from mathutils import Matrix, Vector

from .builder import KitMesh, turn
from .palette import *  # noqa: F401,F403

SCORCH = mul_rgb(CONCRETE_D, 0.42)  # burnt ground, concrete class (matt)
_ORG = Matrix.Identity(4)  # per-variant shift that centres the footprint on x = y = 0


def _M(x=0.0, y=0.0, z=0.0, yaw=0.0, pitch=0.0, roll=0.0):
    """Placement: translate, then yaw (Z), pitch (X, negative = nose down), roll (Y). Degrees."""
    r = lambda a, ax: Matrix.Rotation(math.radians(a), 4, ax)
    return _ORG @ Matrix.Translation((x, y, z)) @ r(yaw, 'Z') @ r(pitch, 'X') @ r(roll, 'Y')


def _paint(b, f, alpha):
    for corner in f.loops:
        corner[b.c] = (*corner[b.c][:3], alpha)


def _hex(b, M, pts, col, shade=1.0, alpha=None):
    """Six-sided solid from 8 corners (bottom 4, top 4, same order), moved by M. Tilted, tapered, swept parts."""
    p = [M @ Vector(q) for q in pts]
    mid = sum(p, Vector()) / 8
    for f in ((0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
        q = b.quad([p[i] for i in f], col, away=mid, shade=shade)
        if alpha is not None:
            _paint(b, q, alpha)


def _bx(b, M, c, h, col, rot=(0, 0, 0), taper=1.0, shade=1.0, alpha=None):
    """Box at c with half-extents h, rotated rot (degrees), then placed by M."""
    R = turn(rot)
    tx, ty = taper if isinstance(taper, tuple) else (taper, taper)
    pts = []
    for z in (-1, 1):
        for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            k = (tx, ty) if z > 0 else (1, 1)
            pts.append(R @ Vector((sx * h[0] * k[0], sy * h[1] * k[1], z * h[2])) + Vector(c))
    _hex(b, M, pts, col, shade, alpha)


def _strip(b, M, p0, p1, hw, th, col, shade=1.0):
    """Thin flat bar (blade, spar, plank) from p0 to p1, width 2*hw, thickness th; width axis is horizontal."""
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    w = d.cross(Vector((0, 0, 1)))
    w = (w.normalized() if w.length > 1e-4 else Vector((1, 0, 0))) * hw
    t = w.cross(d).normalized() * th
    ring = [p0 - w - t, p0 + w - t, p1 + w - t, p1 - w - t]
    _hex(b, M, ring + [q + 2 * t for q in ring], col, shade)


def _lod(b, st):
    """Stations for this LOD: LOD2 keeps the ends and every other one between."""
    return st if b.lod < 2 else [st[0]] + st[1:-1:2] + [st[-1]]


def _tube(b, M, st, n, cols, cap0=None, cap1=None):
    """Smooth oval tube through stations (y, cx, cz, rx, rz), one colour per segment, optional end caps."""
    st = _lod(b, st)
    rings = [[M @ Vector((cx + rx * math.cos(-math.tau * i / n), y, cz + rz * math.sin(-math.tau * i / n))) for i in range(n)]
             for y, cx, cz, rx, rz in st]
    b.loft(rings, [cols[min(k, len(cols) - 1)] for k in range(len(rings))], smooth=True)
    c0 = sum(rings[0], Vector()) / n
    c1 = sum(rings[-1], Vector()) / n
    if cap0:
        b.quad(rings[0], cap0, away=c1)
    if cap1:
        b.quad(rings[-1], cap1, away=c0)
    return rings


def _shards(b, ring, rng, out, col, step=2):
    """Torn skin: triangles fanning out of a broken ring along direction `out`."""
    n = len(ring)
    for i in range(0, n, step):
        a, c = ring[i], ring[(i + 1) % n]
        tip = (a + c) / 2 + out * rng.uniform(0.5, 1.9) + Vector((rng.uniform(-.3, .3), rng.uniform(-.3, .3), rng.uniform(-.2, .4)))
        b.quad([a, c, tip], col, away=sum(ring, Vector()) / n)


def _plates(b, rng, count, centre, spread, size, cols, M=None, mid=3):
    """Scattered torn panels lying on the ground. The first `mid` stay at LOD1, the rest are LOD0 only."""
    M = M or _ORG
    for k in range(count):
        p = M @ Vector((centre[0] + rng.uniform(-spread[0], spread[0]), centre[1] + rng.uniform(-spread[1], spread[1]), 0.0))
        h = (rng.uniform(size * .4, size), rng.uniform(size * .3, size * .7), 0.04)
        rot = (rng.uniform(-9, 9), rng.uniform(-9, 9), rng.uniform(0, 180))
        col = cols[k % len(cols)]
        if k < mid or b.fine:
            _bx(b, Matrix.Identity(4), (p.x, p.y, 0.1 + h[0] * .08), h, col, rot, shade=rng.uniform(.85, 1.05))


def _drum(b, M, a, c, col, r=0.3):
    b.beam(M @ Vector(a), M @ Vector(c), r, col, 6)


def _prop(b, M, hub, rng, broken):
    """Three propeller blades in the x-z plane at hub; one bent, one snapped when broken."""
    hub = Vector(hub)
    for k, ang in enumerate((90, 210, 330)):
        a = math.radians(ang)
        ln = 1.9 if not (broken and k == 1) else 0.8
        tip = hub + Vector((math.cos(a) * ln, rng.uniform(-.1, .1), math.sin(a) * ln))
        _strip(b, M, hub, tip, 0.14, 0.03, GUNMETAL)
        if broken and k == 0:
            _strip(b, M, tip, tip + Vector((0.5, -0.5, 0.35)), 0.12, 0.03, GUNMETAL)  # bent tip


def _cargo(b, rng):
    F = _M(-1, 0, -0.1, yaw=-18, pitch=-2, roll=4)  # forward fuselage, nose +y, resting on the belly
    n = b.seg(10)
    fus = [(-9, 0.1, 1.7, 1.85, 1.95), (-3, 0, 1.75, 1.9, 1.95), (3, 0, 1.75, 1.9, 1.95),
           (6.5, 0, 1.7, 1.7, 1.8), (9, 0, 1.45, 1.2, 1.4), (11, 0, 1.1, 0.6, 0.75)]
    rings = _tube(b, F, fus, n, (BLACK, DARK, PANEL_D, HULL_D, DARK), cap0=BLACK, cap1=DARK)
    if b.mid:
        _bx(b, F, (0, 9.9, 2.0), (0.7, 0.05, 0.33), GLASS, (-18, 0, 0), alpha=MAT_GLASS)  # windscreen
        for s in (-1, 1):
            _bx(b, F, (s * 1.45, 8.4, 2.35), (0.05, 0.55, 0.3), GLASS, alpha=MAT_GLASS)
        _hex(b, F, [(1.8, -5, 3.2), (1.8, -0.8, 3.2), (4.2, -1.2, 3.2), (4.2, -4.4, 3.2),
                    (1.8, -5, 3.7), (1.8, -0.8, 3.7), (4.2, -1.2, 3.7), (4.2, -4.4, 3.7)], HULL_D)  # torn wing root
        _shards(b, rings[0], rng, F.to_3x3() @ Vector((0, -1, 0)), DARK, 2)
        _bx(b, F, (0, -7.0, 0.1), (1.2, 2.0, 0.05), BLACK, alpha=MAT_CONCRETE)  # burnt belly under the break
    if b.fine:
        for i in range(0, n, 2):  # bare ribs sticking out of the break
            a = -math.tau * i / n
            p = Vector((0.1 + 1.85 * math.cos(a), -9.0, 1.7 + 1.95 * math.sin(a)))
            b.beam(F @ p, F @ (p + Vector((0.0, -rng.uniform(.8, 1.7), rng.uniform(-.2, .2)))), 0.07, GUNMETAL, 4)
        for y in (-2.5, 1.5):  # panel seams: fuselage frames
            _bx(b, F, (0, y, 3.68), (1.2, 0.05, 0.03), BLACK)
    # detached wing, tip propped up on a rock
    W = _M(10, -4, 0.0, yaw=-30, roll=-7)
    _hex(b, W, [(0, -2.1, 0), (0, 2.1, 0), (13, 1.3, 0), (13, -1.1, 0),
                (0, -1.9, 0.8), (0, 1.9, 0.8), (13, 1.2, 0.35), (13, -1.0, 0.35)], PANEL_D)
    if b.mid:
        for x, torn in ((4.4, False), (8.8, True)):
            b.beam(W @ Vector((x, -1.4, 0.55)), W @ Vector((x, 3.4 if not torn else 2.2, 0.55)), 0.62, GUNMETAL, 8)
        _bx(b, W, (6.5, -2.6, 0.45), (6.4, 0.5, 0.07), DARK, (0, 0, 0))  # trailing-edge flaps
        b.rock(W @ Vector((12.4, 0, -0.2)), 0.9, STONE_D, 71, (1.5, 1.1, 0.8), subdiv=1)
    if b.fine:
        _prop(b, W, Vector((4.4, 3.5, 0.55)), rng, True)
        _bx(b, W, (11.0, -2.1, 0.7), (1.0, 0.5, 0.05), HULL_D, (0, 14, 8))  # drooping aileron
        for k in range(3):  # torn root spars
            b.beam(W @ Vector((0, -1.6 + k * 1.6, 0.4)), W @ Vector((-rng.uniform(.7, 1.6), -1.6 + k * 1.6, 0.4 + rng.uniform(-.2, .3))), 0.06, STEEL, 4)
    # tail section, leaning on its tailplane
    T = _M(-6, -19, 0.1, yaw=-38, roll=22)
    tail = [(0, 0, 1.8, 1.7, 1.8), (-3, 0, 2.0, 1.4, 1.5), (-6, 0, 2.3, 1.1, 1.2), (-9, 0, 2.6, 0.8, 0.9)]
    rt = _tube(b, T, tail, b.seg(10), (DARK, HULL_D, GUNMETAL), cap0=BLACK, cap1=GUNMETAL)
    _hex(b, T, [(-0.12, -3.5, 2.7), (0.12, -3.5, 2.7), (0.12, -8.8, 3.2), (-0.12, -8.8, 3.2),
                (-0.1, -6.0, 8.2), (0.1, -6.0, 8.2), (0.1, -9.2, 8.0), (-0.1, -9.2, 8.0)], PANEL_D)  # fin
    _bx(b, T, (2.7, -8.2, 3.2), (2.6, 1.0, 0.07), DARK)  # tailplane
    if b.mid:
        _bx(b, T, (-1.7, -8.2, 3.2), (1.5, 1.0, 0.07), DARK)  # torn side
        _shards(b, rt[0], rng, T.to_3x3() @ Vector((0, 1, 0)), DARK, 2)
    if b.fine:
        _bx(b, T, (0, -4.0, 3.0), (0.14, 0.3, 0.5), RED_D)  # fin flash
    # scorch streak from the break back to the tail
    for k, (y, w, ln) in enumerate(((-12, 2.2, 3.4), (-17, 1.7, 3.0), (-22, 1.2, 2.6))):
        _bx(b, F, (rng.uniform(-.5, .5), y, 0.03), (w, ln, 0.03), SCORCH, alpha=MAT_CONCRETE)
    _plates(b, rng, 9, (0, -14), (8, 9), 1.5, (HULL_D, DARK, GUNMETAL, RUST_D), F, mid=3)
    if b.fine:
        # abandoned gear: spilled crates, a tipped drum, a pallet, a survivors' marker
        for c, h, yw, col in (((2.6, -11.0), (0.55, 0.55, 0.5), 12, TIMBER), ((3.8, -12.2), (0.6, 0.4, 0.38), -30, OLIVE_D),
                              ((1.4, -13.2), (0.5, 0.45, 0.4), 70, TIMBER)):
            _bx(b, F, (c[0], c[1], h[2]), h, col, (0, 0, yw))
        _drum(b, F, (-2.5, -11.5, 0.3), (-2.5, -11.5, 1.2), OLIVE)
        _drum(b, F, (-3.6, -12.8, 0.31), (-4.5, -12.2, 0.4), RED_D)
        _bx(b, F, (-1.2, -14.5, 0.07), (0.9, 0.6, 0.07), WOOD, (0, 0, 20))
        pole = F @ Vector((4.5, 9.0, 0))
        b.beam(pole, pole + Vector((0, 0, 2.4)), 0.03, WOOD_D, 3)
        b.quad([pole + Vector((0, 0.03, 2.4)), pole + Vector((0.8, 0.03, 2.35)), pole + Vector((0.7, 0.03, 1.8)), pole + Vector((0, 0.03, 1.9))], WHITE)


def _fighter(b, rng):
    # nose-down 30 degrees, nose tip buried; tail ~7 m up
    F = _M(0, 4.5, 3.4, yaw=-14, pitch=-30)
    st = [(-8.0, 0, 0, 0.6, 0.6), (-7.2, 0, 0, 0.65, 0.65), (-4, 0, 0.1, 0.9, 0.9), (1, 0, 0.1, 0.9, 0.95),
          (4.5, 0, 0.05, 0.7, 0.75), (6.5, 0, 0, 0.35, 0.35), (7.5, 0, 0, 0.08, 0.08)]
    n = b.seg(10)
    _tube(b, F, st, n, (BLACK, PANEL_D, HULL_D, PANEL_D, BLACK, DARK), cap0=BLACK, cap1=DARK)
    _hex(b, F, [(-0.1, -7.3, 0.9), (0.1, -7.3, 0.9), (0.1, -4.4, 0.8), (-0.1, -4.4, 0.8),
                (-0.1, -8.0, 3.4), (0.1, -8.0, 3.4), (0.1, -6.2, 3.3), (-0.1, -6.2, 3.3)], HULL_D)  # fin
    _bx(b, F, (0, 2.6, -0.95), (0.55, 1.5, 0.4), DARK)  # intake
    # starboard wing torn at 3 m
    _hex(b, F, [(0.8, -4.8, -0.05), (0.8, -0.2, -0.05), (3.6, -0.9, -0.05), (3.6, -2.6, -0.05),
                (0.8, -4.5, 0.2), (0.8, -0.3, 0.2), (3.6, -1.0, 0.12), (3.6, -2.5, 0.12)], GUNMETAL)
    G = _M(0, 0, 0, yaw=-14)  # ground frame along the gouge
    # port wing lying aside
    P = _M(-6.5, 0.5, 0.3, yaw=35, roll=9)
    _hex(b, P, [(0, -2.2, 0), (0, 2.0, 0), (4.5, 0.6, 0), (4.5, -0.6, 0),
                (0, -2.0, 0.3), (0, 1.8, 0.3), (4.5, 0.5, 0.15), (4.5, -0.5, 0.15)], HULL_D)
    if b.mid:
        _bx(b, F, (0, 3.4, 0.95), (0.45, 0.45, 0.04), BLACK, (0, 0, 0))  # empty cockpit tub (canopy gone)
        _bx(b, _ORG, (3.4, 1.0, 0.55), (0.45, 1.3, 0.28), GLASS, (0, 0, 40), alpha=MAT_GLASS, taper=(0.6, 0.5))  # canopy aside
        _bx(b, F, (0, -7.3, 0.0), (0.3, 0.04, 0.3), BLACK)  # nozzle shadow
        b.beam(F @ Vector((2.1, -2.2, -0.85)), F @ Vector((2.1, 1.1, -0.85)), 0.38, GUNMETAL, 8)  # drop tank on the stub
        b.rock(G @ Vector((0.8, 6.3, 0.5)), 0.9, MUD_D, 5, (1.7, 1.0, 0.7), subdiv=1, alpha=MAT_CONCRETE)  # earth thrown over the nose
        b.rock(G @ Vector((-1.7, 5.2, 0.45)), 0.8, MUD_D, 6, (1.3, 1.5, 0.7), subdiv=1, alpha=MAT_CONCRETE)
        for k, (x, y) in enumerate(((1.7, -1.0), (-1.7, -2.5), (1.9, -4.2), (-1.8, -6.0))):  # berms along the gouge
            b.rock(G @ Vector((x, y, 0.2)), 0.65, MUD_D, 10 + k, (0.8, 1.7, 0.6), subdiv=1, alpha=MAT_CONCRETE)
    _bx(b, G, (0, 1.0, 0.03), (1.4, 5.8, 0.03), SCORCH, alpha=MAT_CONCRETE)
    _bx(b, G, (0.2, -8.0, 0.03), (1.0, 2.8, 0.03), SCORCH, alpha=MAT_CONCRETE)
    if b.fine:
        _bx(b, P, (2.0, -1.4, 0.08), (0.9, 0.4, 0.03), DARK, (0, 0, 20))  # panel torn off the wing
        m0 = P @ Vector((2.2, 1.6, -0.12))  # unfired missile on a pylon
        b.beam(m0, m0 + P.to_3x3() @ Vector((0, 3.0, 0)), 0.13, OLIVE_D, 6)
        for s in (-1, 1):
            _bx(b, P, (2.2 + s * .3, 1.9, 0.0), (0.3, 0.2, 0.02), OLIVE_D)
        for i in range(2):  # torn wing spikes
            b.beam(F @ Vector((3.6, -1.3 - i * 1.0, 0.05)), F @ Vector((4.5 - i * .3, -1.0 - i * 1.4, 0.4 + i * .4)), 0.05, STEEL, 4)
        _plates(b, rng, 8, (0, 2.0), (4, 8), 1.1, (HULL_D, DARK, GUNMETAL, RUST_D), G, mid=0)
        for k, (cx, cy, sx, sy, yw) in enumerate(((4.5, -3.5, 1.8, 1.4, 15), (6.0, -5.2, 1.4, 1.2, -25), (3.4, -6.4, 1.2, 1.0, 40))):
            _bx(b, G, (cx, cy, 0.05 + k * .015), (sx, sy, 0.02), WHITE, (0, 0, yw), alpha=MAT_GABION)  # the pilot's chute
        _bx(b, G, (-2.8, -9.4, 0.12), (0.18, 0.12, 0.12), RED_D)  # survival kit
        _bx(b, F, (0.0, -3.0, -0.8), (0.3, 0.9, 0.04), RUST_D)  # scorch on the belly


def _heli(b, rng):
    # on its starboard side: local +x is down, mast points +x
    R = _M(0, 0, 1.15, yaw=25, roll=84)
    st = [(-2.5, 0, 1.35, 0.9, 1.0), (-1, 0, 1.3, 1.2, 1.2), (1.5, 0, 1.3, 1.25, 1.2), (3.2, 0, 1.1, 1.0, 1.0), (4.5, 0, 0.95, 0.45, 0.6)]
    _tube(b, R, st, b.seg(10), (HULL_D, BLACK, PANEL_D, HULL_D), cap1=DARK)
    boom = [(-2.5, 0, 1.5, 0.55, 0.6), (-6, 0.1, 1.7, 0.4, 0.45), (-9.5, 0.3, 1.45, 0.28, 0.3)]  # kinked
    _tube(b, R, boom, b.seg(8), (HULL_D, DARK), cap0=BLACK, cap1=GUNMETAL)
    _bx(b, R, (0, -0.5, 2.6), (0.8, 1.4, 0.3), BLACK, taper=0.8)  # engine deck, burnt
    _hex(b, R, [(-0.1, -8.4, 1.3), (0.1, -8.4, 1.3), (0.1, -9.7, 1.4), (-0.1, -9.7, 1.4),
                (-0.1, -8.8, 3.3), (0.1, -8.8, 3.3), (0.1, -9.8, 3.2), (-0.1, -9.8, 3.2)], HULL_D)  # tail fin
    # rotor: hub on the mast, blades in the local xy plane, bent into the ground
    hub = Vector((0, 0, 3.1))
    _bx(b, R, (0, 0, 2.9), (0.3, 0.3, 0.45), GUNMETAL)
    if b.mid:
        _bx(b, R, (0, 0, 3.15), (0.45, 0.45, 0.12), GUNMETAL)
        for s in (-1, 1):
            _bx(b, R, (s * 1.27, 1.6, 1.35), (0.05, 0.55, 0.4), GLASS, alpha=MAT_GLASS)
        _bx(b, R, (0, 3.85, 1.2), (0.6, 0.06, 0.35), GLASS, (-25, 0, 0), alpha=MAT_GLASS)
        _bx(b, R, (-1.55, -0.2, 1.1), (0.05, 0.9, 0.7), HULL_D, (0, 0, 14))  # sliding door flung open
        for s in (-1, 1):  # skids
            b.beam(R @ Vector((s * 1.15, -2.5, 0.0)), R @ Vector((s * 1.15, 3.6, 0.0 if s > 0 else 0.1)), 0.09, GUNMETAL, 4)
        blades = ((90, 7.0, 0.0), (0, 2.1, 0.0), (270, 3.8, 0.0), (180, 6.2, 0.0))
        for ang, ln, _ in blades:
            a = math.radians(ang)
            d = Vector((math.cos(a), math.sin(a), 0))
            tip = hub + d * ln
            if ang == 0:       # snapped stub, driven into the earth
                _strip(b, R, hub, tip, 0.3, 0.05, GUNMETAL)
            elif ang == 90:    # bent down at 3.5 m
                k = hub + d * 3.5
                _strip(b, R, hub, k, 0.3, 0.05, GUNMETAL)
                _strip(b, R, k, k + d * 3.0 + Vector((0, 0, -1.1)), 0.3, 0.05, GUNMETAL)
            elif ang == 180:   # up in the air, kinked
                k = hub + d * 4.2
                _strip(b, R, hub, k, 0.3, 0.05, GUNMETAL)
                _strip(b, R, k, k + d * 2.0 + Vector((0, 0.6, 0.5)), 0.3, 0.05, DARK)
            else:              # laid back across the boom
                _strip(b, R, hub, tip + Vector((0.1, 0, -0.4)), 0.3, 0.05, DARK)
    if b.fine:
        for s in (-1, 1):  # skid struts, the upper pair bent
            for y in (-1.5, 2.2):
                b.beam(R @ Vector((s * 1.15, y, 0.0)), R @ Vector((s * (0.95 if s > 0 else 0.7), y + (0.3 if s < 0 else 0), 0.95)), 0.06, GUNMETAL, 4)
        t = Vector((0.3, -9.8, 3.0))  # tail rotor: one blade left
        _strip(b, R, t, t + Vector((0, 0.1, 1.2)), 0.1, 0.03, GUNMETAL)
        _strip(b, R, t, t + Vector((0.4, 0.2, -0.5)), 0.1, 0.03, DARK)
        _bx(b, R, (-0.9, 2.6, 2.2), (0.35, 0.6, 0.04), RUST_D, (0, 0, 20))  # peeled cowling
    # scorch under the engine deck and the skid line, scattered panels
    G = _M(0, 0, 0, yaw=25)
    for x, y, w, ln in ((1.0, -0.5, 2.8, 3.0), (-1.0, 3.0, 1.6, 2.0), (0.5, 6.5, 0.9, 1.6)):
        _bx(b, G, (x, y, 0.03), (w, ln, 0.03), SCORCH, alpha=MAT_CONCRETE)
    _plates(b, rng, 7, (0, -1), (5, 9), 1.0, (HULL_D, DARK, GUNMETAL, RUST_D), G, mid=2)
    if b.fine:
        for sx in (-0.4, 0.4):  # a stretcher, a medic bag and ammo cans left behind
            _bx(b, G, (-4.0 + sx, 3.5, 0.1), (0.03, 1.0, 0.03), WOOD_D)
        _bx(b, G, (-4.0, 3.5, 0.09), (0.4, 0.95, 0.015), SAND_D)
        _bx(b, G, (-5.2, 2.0, 0.17), (0.2, 0.15, 0.15), RED_D, (0, 0, 20))
        for k in range(2):
            _bx(b, G, (-4.8 + k * 0.5, 5.2 - k * .3, 0.14), (0.2, 0.15, 0.14), OLIVE_D, (0, 0, 20 + k * 40))


def aircraft_wreck(b: KitMesh, v: int):
    """m. v=0 cargo plane broken behind the wing, v=1 fighter nose-down in a gouge, v=2 helicopter on its side."""
    global _ORG
    _ORG = Matrix.Translation(((-2.75, 11.15, 0), (0.6, 0, 0), (-0.55, 0.15, 0))[v])
    rng = random.Random(7100 + v)
    (_cargo, _fighter, _heli)[v](b, rng)


KINDS = (
    ("aircraft_wreck", aircraft_wreck, 3, 0, "m", "m"),
)
