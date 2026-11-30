import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from opskit import *  # noqa: E401,E702,F403
"""Uplink OPS compound: satellite ground station drawn over the hidden native "Uplink:" unit at the origin.

Layout (plan, +Y north, metres; pad 28 x 28, fence inset, gate + apron on the south side):

  NW  lattice comms mast + whips        N   radome, storage container    NE  3.6 m prime-focus dish on plinth
  W   8.5 m prime-focus tracking dish on a concrete pedestal (centrepiece, looks south-south-west at ~40 deg)
  E   2.6 m offset-feed dish on plinth
  SW  power yard: bunded genset + fuel tank, transformer on plinth fed from a utility pole
  S   prefab ops building (corrugated, door + steps toward the gate), gate booth + barrier, driveway, parked 4x4
  cable trays from the ops building to every antenna and to the power yard; light poles at the corners

Parts list
  site     gravel pad + sunk earth rim; concrete driveway gate->building; sloped apron down the rim; paving-slab
           walkways building -> each antenna
  fence    chain-link perimeter, outward outriggers with 3 barbed strands, two-leaf gate, gate booth, barrier arm,
           gate sign, caution bollards
  dish8    own parabola (front + back shell, curved back ribs, rim, hub, quadripod, feed housing, beacon),
           octagonal concrete pedestal with door, az bearing, az head, yoke, el axle, cradle, counterweight,
           service platform with railing, ladder to the slab
  dish3    plinth, king post, az head, yoke, jack strut, parabola 3.6 m prime focus
  dish2    plinth, king post, az head, yoke, jack strut, parabola 2.6 m offset feed
  radome   kit.radome on base
  ops      slab, corrugated walls, corner trims, monopitch roof with overhang, gutter + downpipe, door + canopy,
           steps, windows, louvres, wall-bracket AC units, cable entry panel, roof whips + GPS mast, wall lamps
  power    bund floor + kerb walls, genset, fuel tank, transformer (radiator fins, bushings), utility pole + drop,
           genset -> transformer cable
  comms    lattice mast with crossarm whips, yagi and beacon; guy anchors inside the fence
  store    ISO container with crates and drums
  light    4 light poles
  cables   cable trays building -> each antenna, power yard -> building, risers into each pedestal
  vehicle  light 4x4 pickup by the building
"""

kit = Kit("uplink", budget=65000, footprint=(28.0, 28.0))
_seen = [0]


def tris():
    return sum(sum(len(f.verts) - 2 for f in bm.faces) for bm in kit.meshes.values())


def cost(label):
    t = tris()
    print("OPSKIT cost %-10s %6d" % (label, t - _seen[0]))
    _seen[0] = t


FX, FS, FN = 12.8, -12.0, 12.8  # fence: east/west x, south y, north y
GX, GW = 4.0, 4.4               # gate centre x, width
IV, ST, GR, DK, CO = "OpsField_Ivory", "OpsField_Steel", "OpsField_PaintGrey", "OpsField_Dark", "OpsField_Concrete"


# --- helpers -------------------------------------------------------------------------------------------------------
def parabola(R, seg=32, feed="prime", ribs=8, beacon=False, backing=False):
    """Reflector opening toward local +Z, vertex at the origin (call inside a tilted group)."""
    depth = R * 0.30
    f = R * R / (4 * depth)
    rings = 9
    prof = [(max(0.05, R * k / (rings - 1)), depth * (k / (rings - 1)) ** 2) for k in range(rings)]
    kit.lathe(IV, [(0.0, 0.0)] + prof, seg=seg)
    kit.lathe(IV, [(r, z - 0.05) for r, z in prof][::-1] + [(0.0, -0.05)], seg=seg)   # back shell
    kit.lathe(GR, [(R - 0.02, depth - 0.06), (R + 0.04, depth - 0.02), (R + 0.04, depth + 0.02), (R - 0.01, depth + 0.02)],
              seg=seg)                                                                  # rim band
    for k in range(ribs):  # back ribs follow the shell
        a = 2 * math.pi * (k + 0.5) / ribs
        pts = [V(math.cos(a) * r, math.sin(a) * r, z - 0.05 - 0.10 * (1 - r / R) - 0.03) for r, z in prof[1::2]]
        kit.pipe(ST, [V(0, 0, -0.25)] + pts, r=0.025 + 0.01 * R / 2, seg=4, joints=False)
    kit.lathe(ST, [(R * 0.55, depth * 0.30 - 0.14), (R * 0.55 + 0.04, depth * 0.30 - 0.10)], seg=ribs * 2)  # rib hoop
    kit.cyl(GR, R * 0.17 + 0.05, 0.35, (0, 0, -0.38), seg=12)                             # hub
    if backing:  # backing truss: square-section ring set back behind the shell, struts to the shell and hub
        rb, zb = R * 0.6, -0.55
        kit.lathe(ST, [(rb - 0.06, zb - 0.06), (rb + 0.06, zb - 0.06), (rb + 0.06, zb + 0.06), (rb - 0.06, zb + 0.06),
                       (rb - 0.06, zb - 0.06)], seg=16)
        zs = depth * 0.36 - 0.12
        for k in range(8):
            a, a2 = 2 * math.pi * k / 8, 2 * math.pi * (k + 1) / 8
            ring = V(math.cos(a) * rb, math.sin(a) * rb, zb)
            kit.beam(ST, ring, V(math.cos(a) * rb, math.sin(a) * rb, zs), 0.07)
            kit.beam(ST, ring, V(math.cos(a2) * rb, math.sin(a2) * rb, zs), 0.05)
            kit.beam(ST, ring, V(math.cos(a) * 0.6, math.sin(a) * 0.6, -0.3), 0.07)
    if feed == "prime":
        tip = V(0, 0, f - 0.25)
        for k in range(4):
            a = 2 * math.pi * (k + 0.5) / 4  # legs at 45 deg so all four read from the quarter views
            kit.beam(ST, V(math.cos(a) * R * 0.82, math.sin(a) * R * 0.82, depth * 0.67 + 0.02), tip,
                     0.03 + 0.012 * R, seg=6)
        kit.cyl(GR, R * 0.1 + 0.05, R * 0.15, tip - V(0, 0, R * 0.06), seg=14, r2=R * 0.1 + 0.05)   # feed housing
        kit.cyl(GR, R * 0.1 + 0.05, R * 0.04, tip + V(0, 0, R * 0.09), seg=14, r2=R * 0.06 + 0.04)  # back cap
        kit.cyl(IV, R * 0.04 + 0.04, R * 0.1, tip - V(0, 0, R * 0.06 + R * 0.1), seg=14, r2=R * 0.1 + 0.03)  # horn
        if beacon:
            kit.sphere("OpsField_PaintRed", 0.13, tip + V(0, 0, R * 0.13 + 0.1), seg=10, rings=6)
    else:  # offset feed: boom from the low rim to the focus
        p0 = V(0, -R * 0.92, depth * 0.85)
        tip = V(0, -R * 0.35, f * 0.95)
        kit.beam(ST, p0, tip, 0.06, seg=6)
        kit.beam(ST, V(R * 0.3, -R * 0.88, depth * 0.75), tip, 0.03, seg=5)
        kit.beam(ST, V(-R * 0.3, -R * 0.88, depth * 0.75), tip, 0.03, seg=5)
        kit.box(GR, (0.16, 0.16, 0.22), tip, bevel=0.02, base=False)
        kit.cyl(IV, 0.06, 0.12, tip + V(0, 0, 0.1), seg=10, r2=0.08)


def small_dish(at, D, rz, elev, feed="prime", post=1.6):
    """Plinth-mounted az-el antenna: king post, az head, yoke and elevation jack."""
    R = D / 2
    with kit.group(at, rz):
        kit.box(CO, (D * 0.62 + 0.4, D * 0.62 + 0.4, 0.3), (0, 0, 0), bevel=0.04)
        kit.cyl(ST, 0.42, 0.06, (0, 0, 0.3), seg=12)                       # base flange
        for k in range(6):
            a = 2 * math.pi * k / 6
            kit.cyl(ST, 0.03, 0.1, (math.cos(a) * 0.34, math.sin(a) * 0.34, 0.33), seg=6)
        kit.cyl(GR, 0.17, post, (0, 0, 0.36), seg=12)
        top = 0.36 + post
        kit.box(GR, (0.7, 0.6, 0.45), (0, 0, top), bevel=0.04)              # az head
        piv = top + 0.75
        for s in (-1, 1):
            kit.box(GR, (0.08, 0.36, 0.85), (s * 0.4, 0, top + 0.3), bevel=0.02)
        kit.cyl(DK, 0.07, 1.0, (-0.5, 0, piv), axis="X", seg=10)
        kit.beam(ST, (0, -0.3, top + 0.2), (0, -0.7, piv - 0.1), 0.07, seg=8)  # elevation jack
        with kit.group((0, 0, piv), 0, rx=-(90 - elev)):
            kit.box(GR, (0.7, 0.45, 0.45), (0, 0, -0.35), bevel=0.03)
            with kit.group((0, 0, 0.3)):
                parabola(R, seg=32, feed=feed, ribs=8)


def big_dish(at, D=8.5, rz=200, elev=40):
    """Centrepiece: 8.5 m prime-focus tracking antenna on an octagonal concrete pedestal with service platform."""
    R = D / 2
    ped_h, ped_r = 2.4, 1.55
    with kit.group(at, rz):
        kit.box(CO, (6.4, 6.4, 0.35), (0, 0, 0), bevel=0.05)
        octo = [(ped_r * math.cos(math.radians(22.5 + 45 * k)), ped_r * math.sin(math.radians(22.5 + 45 * k))) for k in range(8)]
        kit.prism(CO, octo, ped_h, at=(0, 0, 0.35), bevel=0.03)
        y_back = -ped_r * math.cos(math.radians(22.5)) - 0.03
        kit.box(GR, (0.9, 0.06, 1.9), (0, y_back, 0.4), bevel=0.015)       # pedestal door (rear)
        kit.box(ST, (0.14, 0.05, 0.04), (0.3, y_back - 0.04, 1.3), bevel=0.01)
        top = 0.35 + ped_h
        kit.cyl(ST, 1.95, 0.12, (0, 0, top), seg=24)                        # platform deck (grating)
        kit.cyl(ST, 1.35, 0.3, (0, 0, top + 0.12), seg=24, bevel=0.02)      # az bearing
        for k in range(12):  # railing stanchions
            a = 2 * math.pi * (k + 0.5) / 12
            kit.cyl(ST, 0.025, 1.05, (math.cos(a) * 1.9, math.sin(a) * 1.9, top + 0.12), seg=5)
        for z in (0.55, 1.1):
            kit.lathe(ST, [(1.88, top + 0.12 + z - 0.02), (1.92, top + 0.12 + z - 0.02),
                           (1.92, top + 0.12 + z + 0.02), (1.88, top + 0.12 + z + 0.02)], seg=24, close=False)
        for k in range(8):  # platform brackets under the deck
            a = 2 * math.pi * k / 8
            kit.beam(ST, (math.cos(a) * ped_r * 0.9, math.sin(a) * ped_r * 0.9, top - 0.6),
                     (math.cos(a) * 1.85, math.sin(a) * 1.85, top - 0.01), 0.06, 0.08)
        # ladder slab -> platform, on the rear side
        ly = -2.0
        for s in (-1, 1):
            kit.beam(ST, (s * 0.22, ly, 0.35), (s * 0.22, ly, top + 1.2), 0.05, seg=6)
        for i in range(int((top - 0.35) / 0.3)):
            kit.beam(ST, (-0.22, ly, 0.6 + i * 0.3), (0.22, ly, 0.6 + i * 0.3), 0.03, seg=4)
        kit.beam(ST, (0, -1.85, top - 0.2), (0, ly, top - 0.2), 0.05)
        # az head (alidade housing) and yoke
        hz = top + 0.42
        kit.box(IV, (2.4, 2.0, 1.3), (0, -0.15, hz), bevel=0.06, seg=2)
        kit.box(GR, (2.5, 2.1, 0.08), (0, -0.15, hz + 1.3), bevel=0.02)
        kit.louvre((0.6, -1.17, hz + 0.75), 0.5, 0.4, normal=-1)
        kit.box(GR, (0.7, 0.06, 1.0), (-0.55, -1.17, hz + 0.15), bevel=0.01)   # access hatch
        piv = hz + 2.4
        for s in (-1, 1):
            kit.prism(IV, [(-0.55, 0), (0.55, 0), (0.25, 1.4), (-0.25, 1.4)], 0.22, at=(s * 1.15 - 0.11, 0, hz + 1.3),
                      rx=90, rz=90)
            kit.cyl(GR, 0.32, 0.25, (s * 1.0, 0, piv), axis="X", rz=0 if s > 0 else 180, seg=14)   # el bearings
        kit.cyl(DK, 0.18, 2.2, (-1.1, 0, piv), axis="X", seg=12)                 # el axle
        with kit.group((0, 0, piv), 0, rx=-(90 - elev)):
            kit.box(IV, (1.7, 1.4, 1.2), (0, 0, -0.35), bevel=0.05)             # cradle around the axle
            for s in (-1, 1):  # counterweight blocks behind the axle, either side of the jack
                kit.beam(ST, (s * 0.85, -0.3, -0.35), (s * 0.85, -0.6, -1.2), 0.16, 0.16)
                kit.box(CO, (0.6, 0.6, 0.9), (s * 0.85, -0.6, -1.6), bevel=0.04, base=False)
            with kit.group((0, 0, 0.95)):
                parabola(R, seg=48, feed="prime", ribs=12, beacon=True, backing=True)
        tilt = Matrix.Translation((0, 0, piv)) @ Matrix.Rotation(math.radians(-(90 - elev)), 4, "X")
        j0, j1 = V(0, -1.0, hz + 1.38), tilt @ V(0, -R * 0.6, 0.95 - 0.55)   # elevation screw jack -> backing ring
        jm = j0.lerp(j1, 0.55)
        kit.box(GR, (0.4, 0.4, 0.12), j0, bevel=0.02)
        kit.beam(GR, j0, jm, 0.24, seg=10)
        kit.beam(ST, jm - (j1 - j0).normalized() * 0.2, j1, 0.11, seg=8)
        kit.sphere("OpsField_PaintRed", 0.1, (0, -0.15, hz + 1.42), seg=8, rings=5)


def path(pts, w=1.0, slab=1.2):
    """Paving-slab walkway along a polyline (slabs with joints)."""
    pts = [V(p[0], p[1], 0) for p in pts]
    for a, b in zip(pts, pts[1:]):
        d = b - a
        n = max(1, round(d.length / slab))
        ang = math.degrees(math.atan2(d.y, d.x))
        for i in range(n):
            c = a + d * ((i + 0.5) / n)
            kit.box(CO, (d.length / n - 0.06, w, 0.06), c, rz=ang, bevel=0.012)


def fence_outriggers(pts, gate_seg, gate_t, gate_w, height=2.4, post=3.0):
    """Outward-leaning arms with three barbed strands (kit.fence razor=False leaves them out)."""
    pts = [V(p[0], p[1], 0) for p in pts] + [V(pts[0][0], pts[0][1], 0)]
    for si, (a, b) in enumerate(zip(pts, pts[1:])):
        d = b - a
        L = d.length
        dirv = d.normalized()
        side = V(-dirv.y, dirv.x, 0)
        spans = [(0.0, L)] if si != gate_seg else [(0.0, gate_t * L - gate_w / 2), (gate_t * L + gate_w / 2, L)]
        for s0, s1 in spans:
            n = max(1, round((s1 - s0) / post))
            for k in range(n + 1):
                p = a + dirv * (s0 + (s1 - s0) * k / n)
                kit.beam(ST, p + V(0, 0, height - 0.05), p + V(0, 0, height + 0.45) + side * 0.35, 0.04)
            for j in range(3):
                t = (j + 1) / 3
                off = side * (0.35 * t)
                z = height + 0.45 * t
                kit.beam(ST, a + dirv * s0 + off + V(0, 0, z), a + dirv * s1 + off + V(0, 0, z), 0.012, seg=3)


def pickup(at, rz=0.0, mat="OpsField_Olive"):
    """Light 4x4 pickup, front +Y: chassis, bonnet, cab with glass, bed with tailgate, roll bar, bumpers, lamps."""
    r, w = 0.38, 0.27
    with kit.group(at, rz):
        for y in (1.5, -1.45):
            for s in (-1, 1):
                x = s * 0.78
                kit.lathe(DK, [(r * 0.6, -w / 2), (r * 0.95, -w / 2), (r, -w / 2 + 0.05), (r, w / 2 - 0.05),
                               (r * 0.95, w / 2), (r * 0.6, w / 2)], (x, y, r), seg=16, axis="X")
                kit.cyl(mat, r * 0.58, 0.04, (x + s * (w / 2 - 0.05), y, r), axis="X", rz=0 if s > 0 else 180, seg=12)
                kit.box(mat, (0.2, 1.0, 0.08), (s * 0.84, y, r + 0.38), bevel=0.02)          # wheel arch flare
        kit.box(DK, (1.2, 4.6, 0.2), (0, 0, 0.32), bevel=0.02)                              # chassis
        kit.box(mat, (1.82, 4.95, 0.5), (0, 0, 0.55), bevel=0.06, seg=2)                    # lower body
        kit.box(mat, (1.78, 1.25, 0.18), (0, 1.75, 1.05), rx=-4, bevel=0.06, seg=2)         # bonnet
        kit.box(mat, (1.72, 1.55, 0.25), (0, 0.4, 1.05), bevel=0.05)                        # cab waist
        kit.box(mat, (1.6, 1.15, 0.06), (0, 0.3, 1.86), bevel=0.03)                         # roof
        for s in (-1, 1):
            kit.beam(mat, (s * 0.78, 0.97, 1.3), (s * 0.74, 0.62, 1.86), 0.07)              # A pillars
            kit.beam(mat, (s * 0.78, -0.3, 1.3), (s * 0.76, -0.25, 1.86), 0.09)             # B pillars
            kit.quad("OpsField_Glass", [V(s * 0.8, 0.9, 1.32), V(s * 0.8, -0.25, 1.32), V(s * 0.78, -0.22, 1.83),
                                        V(s * 0.76, 0.6, 1.83)])
            kit.box(DK, (0.05, 0.12, 0.14), (s * 0.95, 0.85, 1.32), bevel=0.01)             # mirror
            kit.box(mat, (0.06, 2.0, 0.42), (s * 0.88, -1.45, 1.05), bevel=0.02)            # bed sides
        kit.quad("OpsField_Glass", [V(-0.75, 0.98, 1.32), V(0.75, 0.98, 1.32), V(0.72, 0.62, 1.84), V(-0.72, 0.62, 1.84)])
        kit.quad("OpsField_Glass", [V(-0.7, -0.33, 1.35), V(0.7, -0.33, 1.35), V(0.7, -0.3, 1.8), V(-0.7, -0.3, 1.8)])
        kit.box(mat, (1.7, 0.06, 0.55), (0, -0.4, 1.3), bevel=0.02)                         # cab rear wall
        kit.box(mat, (1.82, 0.06, 0.42), (0, -2.45, 1.05), bevel=0.02)                      # tailgate
        kit.box("OpsField_Canvas", (1.6, 1.9, 0.3), (0, -1.45, 1.05), bevel=0.08, seg=2)    # tarped load
        for y in (-0.55, -2.35):
            kit.beam(DK, (-0.82, y, 1.47), (-0.82, y, 1.9), 0.05, seg=6)
            kit.beam(DK, (0.82, y, 1.47), (0.82, y, 1.9), 0.05, seg=6)
            kit.beam(DK, (-0.82, y, 1.9), (0.82, y, 1.9), 0.05, seg=6)
        kit.box(DK, (1.9, 0.18, 0.22), (0, 2.5, 0.45), bevel=0.03)                          # bumpers
        kit.box(DK, (1.9, 0.15, 0.2), (0, -2.5, 0.45), bevel=0.03)
        kit.box(DK, (1.1, 0.05, 0.3), (0, 2.46, 0.72), bevel=0.01)                          # grille
        for s in (-0.65, 0.65):
            kit.cyl("OpsField_Lamp", 0.09, 0.04, (s, 2.46, 0.82), axis="Y", seg=10)
            kit.box("OpsField_PaintRed", (0.15, 0.04, 0.1), (s * 1.2, -2.49, 0.85), bevel=0.0)
        kit.whip((0.7, -0.5, 1.89), 1.6)


def ops_building(at, rz=0.0, L=7.2, W=3.6, H=2.8):
    """Prefab corrugated equipment building; long axis X, door on -Y, monopitch roof falling to +Y."""
    with kit.group(at, rz):
        kit.box(CO, (L + 0.6, W + 0.6, 0.3), (0, 0, 0), bevel=0.04)
        kit.box("OpsField_Corrugated", (L, W, H), (0, 0, 0.3), bevel=0.02)
        for sx in (-1, 1):
            for sy in (-1, 1):
                kit.box(GR, (0.12, 0.12, H), (sx * (L / 2 - 0.04), sy * (W / 2 - 0.04), 0.3), bevel=0.01)
        z0 = 0.3 + H
        kit.box(GR, (L + 0.04, W + 0.04, 0.22), (0, 0, z0 - 0.12), bevel=0.01)                 # eave band
        roof = [(-L / 2 - 0.25, -W / 2 - 0.35), (L / 2 + 0.25, -W / 2 - 0.35), (L / 2 + 0.25, W / 2 + 0.35),
                (-L / 2 - 0.25, W / 2 + 0.35)]
        kit.prism(ST, roof, 0.16, at=(0, 0.1, z0 + 0.12), rx=-4)                              # galvanised roof
        for i in range(6):  # standing-seam ribs
            x = -L / 2 + (i + 0.5) * L / 6
            kit.box(ST, (0.05, W + 0.6, 0.05), (x, 0.1, z0 + 0.28), rx=-4, bevel=0.0)
        gy = W / 2 + 0.42
        kit.cyl(GR, 0.07, L + 0.5, (-(L + 0.5) / 2, gy, z0 - 0.02), axis="X", seg=8, two_sided=False)  # gutter
        kit.pipe(GR, [(L / 2 - 0.1, gy, z0 - 0.02), (L / 2 - 0.1, gy - 0.4, z0 - 0.3), (L / 2 - 0.1, gy - 0.4, 0.35)],
                 r=0.05, seg=6)
        y = -W / 2 - 0.03
        kit.box(GR, (1.0, 0.06, 2.1), (-1.6, y, 0.3), bevel=0.015)
        kit.box(ST, (0.16, 0.05, 0.04), (-1.25, y - 0.04, 1.3), bevel=0.01)
        kit.box(GR, (1.5, 0.9, 0.08), (-1.6, -W / 2 - 0.45, 2.55), bevel=0.01)                  # door canopy
        for s in (-1, 1):
            kit.beam(ST, (-1.6 + s * 0.7, -W / 2, 2.2), (-1.6 + s * 0.7, -W / 2 - 0.8, 2.55), 0.04)
        kit.box("OpsField_Lamp", (0.25, 0.08, 0.12), (-1.6, -W / 2 - 0.35, 2.43), bevel=0.0)
        kit.box(CO, (1.6, 0.8, 0.3), (-1.6, -W / 2 - 0.7, 0), bevel=0.03)                     # door landing
        kit.steps((-1.6, -W / 2 - 1.1, 0), 2, w=1.2, top=0.3)
        for s in (-1, 1):  # landing handrails
            x = -1.6 + s * 0.78
            for yy in (-W / 2 - 0.4, -W / 2 - 1.0):
                kit.beam(GR, (x, yy, 0.3), (x, yy, 1.3), 0.05, seg=6)
            kit.beam(GR, (x, -W / 2 - 0.35, 1.3), (x, -W / 2 - 1.05, 1.3), 0.05, seg=6)
        for x in (0.6, 2.4):
            kit.box(GR, (1.0, 0.06, 0.8), (x, y, 1.3), bevel=0.01)
            kit.box("OpsField_Glass", (0.86, 0.07, 0.66), (x, y, 1.37), bevel=0.005)
            kit.box(GR, (1.1, 0.14, 0.05), (x, y - 0.05, 1.25), bevel=0.005)                    # sill
        kit.box(GR, (0.8, 0.25, 1.1), (L / 2 - 0.7, y - 0.1, 0.45), bevel=0.02)               # electrical panel
        kit.box("OpsField_Caution", (0.3, 0.02, 0.2), (L / 2 - 0.7, y - 0.23, 1.2), bevel=0.0)
        for x in (-3.0, 3.0):
            kit.louvre((x * 0.95, W / 2 + 0.03, 1.9), 0.7, 0.5, normal=1)
        for x in (-1.6, 1.6):  # wall-bracket split AC condensers on the back
            for dx in (-0.35, 0.35):
                kit.beam(ST, (x + dx, W / 2, 0.9), (x + dx, W / 2 + 0.6, 0.9), 0.05)
                kit.beam(ST, (x + dx, W / 2, 1.35), (x + dx, W / 2 + 0.55, 0.92), 0.035)
            kit.ac_unit((x, W / 2 + 0.4, 0.93), rz=180, size=(0.95, 0.42, 0.7))
            kit.pipe(DK, [(x + 0.3, W / 2 + 0.2, 1.4), (x + 0.3, W / 2 + 0.06, 1.72)], r=0.03, seg=5, joints=False)
            kit.box(GR, (0.2, 0.06, 0.2), (x + 0.3, W / 2 + 0.03, 1.65), bevel=0.01)            # wall penetration
        # cable entry on the west end wall, trays land under it
        kit.box(ST, (0.05, 0.9, 0.7), (-L / 2 - 0.03, 0.4, 0.5), bevel=0.01)
        for k in range(4):
            kit.pipe(DK, [(-L / 2 - 0.05, 0.1 + k * 0.2, 0.9), (-L / 2 - 0.35, 0.1 + k * 0.2, 0.9),
                          (-L / 2 - 0.35, 0.1 + k * 0.2, 0.2)], r=0.04, seg=6)
        kit.cyl(ST, 0.04, 1.2, (L / 2 - 0.6, W / 2 - 0.4, z0 + 0.25), seg=6)                  # GPS mast
        kit.lathe(IV, [(0.0, 0.0), (0.09, 0.02), (0.08, 0.08), (0.0, 0.1)], (L / 2 - 0.6, W / 2 - 0.4, z0 + 1.45), seg=10)
        kit.cyl(GR, 0.2, 0.35, (L / 2 - 1.8, 0.0, z0 + 0.22), seg=10)                         # roof vent cowl
        kit.cyl(GR, 0.26, 0.06, (L / 2 - 1.8, 0.0, z0 + 0.57), seg=10)


def gate_booth(at, rz=0.0):
    """Small guard booth with windows and flat roof, plus a striped barrier arm."""
    with kit.group(at, rz):
        kit.box(CO, (2.0, 2.0, 0.15), (0, 0, 0), bevel=0.02)
        kit.box(IV, (1.6, 1.6, 2.2), (0, 0, 0.15), bevel=0.03)
        for a in (0, 90, 270):  # windows south, east, west; door faces into the compound
            with kit.group((0, 0, 0), a):
                kit.box("OpsField_Glass", (1.1, 0.04, 0.7), (0, -0.81, 1.25), bevel=0.0)
        kit.box(GR, (0.8, 0.05, 1.95), (0, 0.81, 0.18), bevel=0.01)
        kit.box(GR, (2.0, 2.0, 0.12), (0, 0, 2.35), bevel=0.02)
        kit.cyl(ST, 0.03, 0.8, (0.6, 0.6, 2.47), seg=6)


def barrier(at, rz=0.0, length=4.0):
    with kit.group(at, rz):
        kit.box(GR, (0.35, 0.35, 1.0), (0, 0, 0), bevel=0.03)
        kit.box(DK, (0.6, 0.2, 0.25), (-0.4, 0, 0.75), bevel=0.02)                          # counterweight
        n = 8
        for i in range(n):
            kit.box("OpsField_Caution" if i % 2 == 0 else "OpsField_PaintRed", (length / n, 0.08, 0.1),
                    (0.2 + (i + 0.5) * length / n, 0, 0.9), bevel=0.0)
        kit.box(ST, (0.08, 0.08, 0.9), (length + 0.1, 0, 0), bevel=0.01)                     # rest post


def striped_mast(at, h, w=0.5, bay=1.2, guy_r=3.0):
    """kit.lattice_mast with red/white obstruction bands (alternate bays), top beacon and guys."""
    pts = [V(w / math.sqrt(3) * math.cos(2 * math.pi * k / 3 + math.pi / 2),
             w / math.sqrt(3) * math.sin(2 * math.pi * k / 3 + math.pi / 2), 0) for k in range(3)]
    with kit.group(at):
        kit.box(CO, (w + 0.8, w + 0.8, 0.3), (0, 0, 0), bevel=0.03)
        n = max(1, int(h / bay))
        for i in range(n):
            mat = "OpsField_PaintRed" if (n - 1 - i) % 2 == 0 else IV
            z0, z1 = 0.3 + i * (h - 0.3) / n, 0.3 + (i + 1) * (h - 0.3) / n
            for k in range(3):
                a, b = pts[k], pts[(k + 1) % 3]
                kit.beam(mat, a + V(0, 0, z0), a + V(0, 0, z1), 0.06, seg=6)
                kit.beam(mat, a + V(0, 0, z0), b + V(0, 0, z1) if i % 2 == 0 else b + V(0, 0, z0), 0.03, seg=4)
                kit.beam(mat, a + V(0, 0, z1), b + V(0, 0, z1), 0.03, seg=4)
        kit.sphere("OpsField_PaintRed", 0.12, (0, 0, h + 0.14), seg=10, rings=6)
        for k in range(3):
            ang = 2 * math.pi * k / 3 + 0.4
            g = V(math.cos(ang) * guy_r, math.sin(ang) * guy_r, 0)
            kit.box(CO, (0.5, 0.5, 0.25), g, bevel=0.03)
            for frac in (0.55, 0.95):
                kit.beam(ST, V(0, 0, h * frac), g + V(0, 0, 0.25), 0.012, seg=3)


def tray(pts, z=0.12):
    """Cable tray raised on concrete sleepers (reads as hardware, not a painted stripe)."""
    kit.cable_tray(pts, z=z)
    pts = [V(p[0], p[1], 0) for p in pts]
    for a, b in zip(pts, pts[1:]):
        d = b - a
        n = max(1, round(d.length / 1.6))
        ang = math.degrees(math.atan2(d.y, d.x))
        for k in range(n):
            kit.box(CO, (0.18, 0.5, z), a + d * ((k + 0.5) / n), rz=ang, bevel=0.0)


def cctv(h):
    """Camera on a short arm pointing along local +X (call inside a pole's group)."""
    kit.beam(GR, (0.06, 0, h), (0.4, 0, h), 0.05)
    kit.box(IV, (0.38, 0.16, 0.16), (0.55, 0, h - 0.1), ry=15, bevel=0.03)
    kit.box(DK, (0.03, 0.12, 0.1), (0.75, 0, h - 0.13), ry=15, bevel=0.0)


# --- site ----------------------------------------------------------------------------------------------------------
kit.ground(28, 28, rim="OpsField_Sand")                                                     # light berm frames the pad
kit.concrete_pad((GW + 0.4, 3.4), (GX, -10.3, 0), h=0.07)                                   # gate apron inside
kit.concrete_pad((3.6, 1.6), (GX - 0.6, -8.0, 0), h=0.07)                                   # driveway to door
kit.concrete_pad((GW + 0.4, 2.1), (GX, -13.05, 0), h=0.07)                                  # apron outside gate
kit.grid_sheet(CO, GW + 0.4, 2.5, 2, 3, lambda u, v: 0.06 - 0.44 * (1 - v) ** 1.1, at=(GX, -15.35, 0),
               two_sided=False)                                                             # apron down the rim
path([(-0.6, -3.7), (-0.6, 1.6)], w=0.9)                                     # walkways to antennas
path([(5.0, -3.7), (5.0, 5.2)], w=0.9)
path([(6.8, -3.7), (6.8, -2.0), (9.3, -2.0)], w=0.9)
cost("site")

# --- fence + gate --------------------------------------------------------------------------------------------------
FP = [(-FX, FS), (-FX, FN), (FX, FN), (FX, FS)]  # clockwise: outriggers lean out
GT = (FX - GX) / (2 * FX)
kit.fence(FP, gate=(3, GT, GW), razor=False)
fence_outriggers(FP, 3, GT, GW)
kit.sign((GX + 3.2, FS - 1.2, 0), rz=180, w=1.2, h=0.7)
kit.sign((GX - 3.2, FS - 0.25, 0), rz=180, w=0.8, h=0.5, mat="OpsField_Caution", post=1.2)
kit.bollards([(GX - 2.6, FS - 0.7), (GX + 2.6, FS - 0.7), (GX - 2.6, FS - 1.6), (GX + 2.6, FS - 1.6)])
gate_booth((GX + 3.8, FS + 1.6, 0), rz=0)
kit.sandbags(2.4, rows=3, at=(GX + 3.8, FS + 0.4, 0))                                       # blast wall at the booth
barrier((GX - 2.4, FS + 0.6, 0))
cost("fence")

# --- antennas ------------------------------------------------------------------------------------------------------
DX, DY = -5.0, 3.4
big_dish((DX, DY, 0), 8.5, rz=200, elev=40)
cost("dish8")
small_dish((6.5, 7.2, 0), 3.6, rz=195, elev=38, post=1.7)
small_dish((10.4, -1.2, 0), 2.6, rz=215, elev=32, feed="offset", post=1.4)
kit.radome((1.2, 10.4, 0), 1.5, base_h=1.2)
kit.bollards([(-0.2, 9.0), (2.6, 9.0), (-0.2, 11.8)], h=0.9)
cost("dishes")

ops_building((3.2, -5.6, 0))
cost("ops")

# --- equipment pad in the middle: UPS / baseband cabinets, chiller, cable pit -----------------------------------------
EX, EY = 2.75, -0.6
kit.box(CO, (3.4, 2.4, 0.2), (EX, EY, 0), bevel=0.03)
for x in (-1.1, -0.35):
    kit.box(GR, (0.7, 0.65, 1.8), (EX + x, EY + 0.55, 0.2), bevel=0.02)                       # cabinets, doors south
    kit.box(GR, (0.62, 0.03, 1.6), (EX + x, EY + 0.22, 0.3), bevel=0.005)
    kit.box(ST, (0.04, 0.04, 0.2), (EX + x + 0.22, EY + 0.2, 1.1), bevel=0.0)
    kit.louvre((EX + x, EY + 0.88, 1.6), 0.4, 0.3, normal=1, slats=4)
kit.box(GR, (1.55, 0.75, 0.08), (EX - 0.72, EY + 0.55, 2.0), bevel=0.01)                      # rain hood
kit.ac_unit((EX + 0.9, EY - 0.1, 0.2), size=(1.3, 1.1, 0.9))                                 # chiller, top discharge
kit.pipe(DK, [(EX + 0.25, EY + 0.1, 0.6), (EX + 0.1, EY + 0.1, 0.6), (EX + 0.1, EY + 0.55, 0.6)], r=0.04, seg=6)
kit.box(CO, (0.8, 0.8, 0.1), (0.45, EY, 0), bevel=0.02)                                     # cable pit, duct under walk
for dy in (-0.18, 0.18):
    kit.box(ST, (0.7, 0.34, 0.02), (0.45, EY + dy, 0.1), bevel=0.0)
for dy in (-0.1, 0.1):                                                                       # pit -> cabinet bases
    kit.pipe(DK, [(0.7, EY + 0.45 + dy, 0.12), (EX - 1.45, EY + 0.45 + dy, 0.12), (EX - 1.45, EY + 0.45 + dy, 0.4)],
             r=0.035, seg=5)
kit.box(CO, (0.8, 0.8, 0.1), (-1.6, EY, 0), bevel=0.02)                                     # pit on the trunk
cost("equip")

# --- power yard ----------------------------------------------------------------------------------------------------
PX, PY = -8.4, -8.6
kit.box(CO, (7.0, 5.0, 0.12), (PX, PY, 0), bevel=0.03)
for (sx, sy), (ax, ay) in (((7.0, 0.25), (0, -2.4)), ((7.0, 0.25), (0, 2.4)), ((0.25, 5.0), (-3.4, 0)), ((0.25, 5.0), (3.4, 0))):
    kit.box(CO, (sx, sy, 0.5), (PX + ax, PY + ay, 0), bevel=0.03)
kit.steps((PX + 3.4, PY + 1.4, 0), 2, w=0.7, rz=90, top=0.5, rails=False)                   # stile over the bund wall
kit.steps((PX + 3.4, PY + 1.4, 0.12), 2, w=0.7, rz=-90, top=0.38, rails=False)
kit.genset((PX - 1.2, PY + 1.0, 0.12), rz=0)
kit.fuel_tank((PX + 0.3, PY - 1.1, 0.12), rz=0, length=3.0, r=0.65)
kit.pipe(DK, [(PX + 0.3 - 1.85, PY - 1.1, 0.6), (PX - 2.6, PY - 0.2, 0.3), (PX - 2.6, PY + 0.6, 0.3),
              (PX - 2.2, PY + 0.6, 0.5)], r=0.03, seg=5)                                   # fuel line tank -> genset
kit.box("OpsField_PaintRed", (0.3, 0.2, 0.6), (PX + 3.0, PY - 2.0, 0.12), bevel=0.03)        # extinguisher cabinet
# transformer on its plinth, fed by a pole drop from the outside line
TX, TY = -3.6, -10.6
kit.box(CO, (2.2, 1.8, 0.25), (TX, TY, 0), bevel=0.03)
kit.box(GR, (1.3, 0.9, 1.5), (TX, TY, 0.25), bevel=0.03)
for s in (-1, 1):
    for k in range(6):
        kit.box(GR, (0.04, 0.3, 1.1), (TX - 0.5 + k * 0.2, TY + s * 0.6, 0.4), bevel=0.0)
for k in range(3):
    kit.cyl("OpsField_Ivory", 0.06, 0.3, (TX - 0.35 + k * 0.35, TY, 1.75), seg=8, r2=0.035)
kit.bollards([(TX - 1.3, TY - 1.1), (TX + 1.3, TY - 1.1), (TX - 1.3, TY + 1.1), (TX + 1.3, TY + 1.1)], h=0.9)
UX, UY = -3.6, -13.3                                                                        # utility pole outside fence
kit.cyl("OpsField_PaintTan", 0.13, 8.0, (UX, UY, -0.3), seg=10, r2=0.1)
kit.box("OpsField_PaintTan", (1.8, 0.1, 0.12), (UX, UY, 7.3), bevel=0.01)
for k in range(3):
    xx = UX - 0.7 + k * 0.7
    kit.cyl("OpsField_Ivory", 0.05, 0.22, (xx, UY, 7.42), seg=8, r2=0.03)
    kit.sag(DK, (xx, UY, 7.62), (TX - 0.35 + k * 0.35, TY, 2.05), droop=0.25, r=0.012, n=6)
kit.box(GR, (0.5, 0.3, 0.6), (UX, UY + 0.2, 4.5), bevel=0.02)                                 # pole-top fuse box
cost("power")

# --- comms mast, storage, lights ---------------------------------------------------------------------------------
MX, MY = -9.6, 9.6
striped_mast((MX, MY, 0), 14.0, guy_r=3.0)
for z, L in ((13.2, 1.6), (10.5, 1.2)):
    kit.beam(ST, (MX - L / 2, MY, z), (MX + L / 2, MY, z), 0.06)
    for s in (-1, 1):
        kit.whip((MX + s * L / 2, MY, z + 0.03), 2.6 if z > 12 else 1.8)
with kit.group((MX + 0.3, MY - 0.3, 8.0), rz=-45):                                          # yagi pointing SE
    kit.beam(ST, (0, 0, 0), (0, 2.2, 0), 0.05, seg=6)
    for i in range(6):
        kit.beam(ST, (-0.45 + i * 0.03, 0.3 + i * 0.35, 0), (0.45 - i * 0.03, 0.3 + i * 0.35, 0), 0.02, seg=4)
with kit.group((MX, MY, 6.0), rz=-45):                                                      # floods light the NW corner
    kit.beam(GR, (0.1, -0.5, 0), (0.1, 0.5, 0), 0.06)
    for y in (-0.4, 0.4):
        kit.box(GR, (0.3, 0.36, 0.26), (0.3, y, -0.13), ry=-25, bevel=0.02)
        kit.box("OpsField_Lamp", (0.02, 0.3, 0.2), (0.46, y, -0.1), ry=-25, bevel=0.0)
JX, JY = MX + 0.6, MY - 1.0                                                                 # mast junction box on legs
for s in (-1, 1):
    kit.beam(ST, (JX + s * 0.28, JY, 0), (JX + s * 0.28, JY, 0.45), 0.05)
kit.box(GR, (0.7, 0.35, 0.9), (JX, JY, 0.4), bevel=0.02)
kit.pipe(DK, [(JX, JY + 0.1, 1.3), (JX, JY + 0.1, 1.45), (MX + 0.25, MY - 0.14, 1.6), (MX + 0.25, MY - 0.14, 7.95)],
         r=0.03, seg=5)                                                                     # feeder up the SE leg
kit.iso_container((11.0, 3.2, 0), rz=90, length=2.99, mat="OpsField_Olive")                 # 10 ft store, doors north
kit.crates((8.8, 8.2, 0), n=3, mat="OpsField_Olive", seed=11)
kit.drums((8.6, 3.6, 0), n=4, seed=7)
kit.pallet_stack((-6.2, 9.4, 0), rz=12)
for p, rz in (((-12.1, -11.3, 0), 45), ((12.1, -11.3, 0), 135), ((12.1, 12.1, 0), 225), ((-12.1, 2.0, 0), 0)):
    kit.light_pole(p, 6.5, rz=rz, heads=2)
    with kit.group(p, rz):
        cctv(5.2)
cost("mast")

# --- cables (trays from the ops building west end to each antenna and the power yard) ----------------------------
tray([(-0.75, -5.2), (-1.6, -5.2), (-1.6, 3.4), (-1.68, 3.4)])                              # -> big dish pedestal
tray([(6.2, -3.45), (6.2, 7.2), (5.1, 7.2)])                                                # -> 3.6 m dish
tray([(6.2, -1.2), (9.35, -1.2)])                                                           # -> 2.6 m dish
tray([(-1.6, 0.0), (-9.0, 0.0), (-9.0, JY - 0.2)])                                          # -> comms mast
tray([(-1.6, -5.2), (-1.6, -9.6), (-2.5, -9.6)])                                            # transformer -> building
tray([(-4.72, -7.6), (-4.72, -9.4)])                                                        # genset -> transformer
# risers: tray end -> up the slab edge -> across the slab -> into the pedestal / king post
for (x0, y0), top, (x1, y1) in (((-1.68, 3.4), 0.35, (-3.45, 3.4)), ((5.1, 7.2), 0.3, (6.33, 7.2)),
                                 ((9.35, -1.2), 0.25, (10.23, -1.2))):
    sx = -1 if x1 < x0 else 1
    for dy in (-0.07, 0.07):
        kit.pipe(DK, [(x0, y0 + dy, 0.18), (x0 + sx * 0.08, y0 + dy, top + 0.05), (x1 - sx * 0.25, y0 + dy, top + 0.05),
                      (x1, y0 + dy, top + 0.45)], r=0.035, seg=5)
for dx in (-0.08, 0.08):
    kit.pipe(DK, [(-9.0 + dx, JY - 0.2, 0.18), (-9.0 + dx, JY - 0.2, 0.3), (-9.0 + dx, JY, 0.42)], r=0.03, seg=5)
    kit.pipe(DK, [(-2.5, -9.6 + dx, 0.18), (-2.7, -9.9 + dx, 0.32), (-2.95, -10.35 + dx, 0.6)], r=0.035, seg=5)
    kit.pipe(DK, [(-4.72 + dx, -9.4, 0.18), (-4.6 + dx, -9.75, 0.3), (-4.25, -10.4 + dx, 0.6)], r=0.035, seg=5)
kit.pipe(DK, [(-8.08, -7.6, 0.9), (-6.0, -7.6, 0.9), (-4.72, -7.6, 0.7), (-4.72, -7.6, 0.18)], r=0.04, seg=6)  # genset out
kit.box(GR, (0.4, 0.1, 0.4), (6.2, -3.75, 0.8), bevel=0.01)                                  # wall entry plate
kit.pipe(DK, [(6.2, -3.72, 1.0), (6.2, -3.4, 1.0), (6.2, -3.4, 0.18)], r=0.05, seg=6)          # wall exit north
cost("cables")

pickup((10.3, -7.0, 0), rz=175)
cost("vehicle")

import bpy  # noqa: E402  (renders only: the factory-startup cube sits at the origin)
if "Cube" in bpy.data.objects:
    bpy.data.objects.remove(bpy.data.objects["Cube"])
kit.finish()
