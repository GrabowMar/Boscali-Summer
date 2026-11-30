"""ASAT launcher on the pad ("Cyber:Launcher:"), drawn over the hidden native unit at the origin. Front +Y.

Parts list (metres, Blender frame, ground z=0):
  SITE
    gravel pad 15 x 15.4 with sunk earth rim; tyre-track strips in from the front (access)
    concrete launch apron under the rear (6 x 3.8), caution-striped edges, scorch patch, deflector cone + blast plate
    bollards on the apron edge with sagging chains, 3 warning signs facing out
  TEL (8x8 transporter-erector-launcher, centred on origin, ~11 m long, 2.9 m wide)
    8 wheels r0.68 on 4 axles (y 3.6, 2.0, -1.6, -3.2), axle beams, diffs
    chassis rails, side skirts / fenders, rear deck plates, empty V-cradles for the canister
    split twin cabs either side of a central gap (MAZ-543 style), raked screens, grilles, lamps, mirrors, red beacon
    equipment compartment behind the cabs: louvres, roof rails, exhaust stacks
    4 stabiliser jacks: outrigger arms, cylinders, rods, ground pads (on the ground)
    rear pivot lugs + pin, launch table on 4 legs over the deflector
    erector strongback (2 box beams + cross ties + clamp bands) on the canister's front side
    2 hydraulic erector rams (barrel + rod + eye lugs) from deck to strongback
    missile canister 1.4 m dia x 10.9 m, erected 80 deg: base skirt, stiffener rings, caution band,
      nose cover hinged open, missile nose cone showing, umbilical connector
  SUPPORT
    fire-control vehicle (6x6, side +X): cab, shelter body with louvres, rear door + steps, AC, telescoping yagi mast;
      cable entry plate facing the TEL, two ground cables to the TEL umbilical
    genset + fuel tank to the rear-right behind a sandbag blast wall, power cable to the fire-control vehicle
    tracking radar trailer (planar array tilted up, IFF strip, jacks) on the left, cable to the fire-control vehicle
    light tower over the pad (rear-left), guyed lattice comms mast (left), sandbag post, crates, drums at the entry
Passes: 1 layout + blocking; 2 profiled cabs, grey canister detail, deck gear, 6x6 fire-control vehicle;
3 clutter moved out of the blast zone;
4 (critic): flush irregular pad (gravel 4 cm up, earth rim feathered under grade) with a gravel access tongue and
  ruts running out of it; nose cover set down beside the apron; black/white roll pattern + red top ring, steel
  strongback; fire-control vehicle angled 18 deg and pulled out to the front corner; jittered cables with
  protector ramps over the ruts; hazard signs with chevrons and pictograms; jittered sandbag walls; light tower aimed
  at the pad; drums/crates moved to the empty patch by the mast.
"""
import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from opskit import *  # noqa: E401,E702,F403

kit = Kit("launcher", budget=55000, footprint=(18.0, 18.0))
rng = random.Random(44)

OL, DK, ST, IV = "OpsField_Olive", "OpsField_Dark", "OpsField_Steel", "OpsField_Ivory"

ELEV = 80.0                      # canister elevation (deg from horizontal), leaning toward the cab
TILT = -(90.0 - ELEV)            # group rx for the canister frame (local +Z = canister axis)
BASE = V(0, -5.8, 1.0)           # canister base centre (world)
CAN_R, CAN_L = 0.70, 10.9


def cw(x, y, z):
    """Canister-frame point -> world."""
    a = math.radians(TILT)
    return BASE + V(x, y * math.cos(a) - z * math.sin(a), y * math.sin(a) + z * math.cos(a))


def solid(mat, pts, faces):
    bm = kit.bm(mat)
    vs = [bm.verts.new(kit.frame @ V(p)) for p in pts]
    for f in faces:
        bm.faces.new([vs[i] for i in f])
    kit._finish_part(bm, vs)


def wheel(at, r=0.68, w=0.46, side=1):
    """Lighter tyre than kit.wheel: lathe carcass, 14 lugs, hub with nuts."""
    x, y, z = at
    prof = [(r * 0.58, 0), (r * 0.92, 0), (r, 0.06), (r, w - 0.06), (r * 0.92, w), (r * 0.58, w)]
    kit.lathe(DK, prof, (x - w / 2, y, z), seg=20, axis="X")
    kit.lathe(DK, [(r * 0.58, w), (r * 0.58, 0)], (x - w / 2, y, z), seg=20, axis="X")
    for k in range(14):
        a = 2 * math.pi * (k + 0.5 * (side > 0)) / 14
        c, s = math.cos(a), math.sin(a)
        for half in (-1, 1):
            kit.box(DK, (w * 0.4, 0.13, 0.04), (x + half * w * 0.22, y + c * r, z + s * r), rx=math.degrees(a) - 90,
                    rz=half * 20, bevel=0, base=False)
    hx = x + side * w / 2
    rr = 0 if side > 0 else 180
    kit.cyl(OL, r * 0.52, 0.05, (hx - side * 0.05, y, z), axis="X", rz=rr, seg=16)
    kit.cyl(ST, r * 0.2, 0.12, (hx, y, z), axis="X", rz=rr, seg=10, r2=r * 0.13)
    for k in range(6):
        a = 2 * math.pi * k / 6
        kit.cyl(ST, 0.025, 0.05, (hx, y + math.cos(a) * r * 0.32, z + math.sin(a) * r * 0.32), axis="X", rz=rr, seg=6)


def arc_panel(mat, r, a0, a1, z0, z1, n=6):
    """Curved paint panel on a cylinder (local Z axis), angles in degrees, faces outward."""
    bm = kit.bm(mat)
    angs = [math.radians(a0 + (a1 - a0) * k / n) for k in range(n + 1)]
    lo = [bm.verts.new(kit.frame @ V(r * math.cos(a), r * math.sin(a), z0)) for a in angs]
    hi = [bm.verts.new(kit.frame @ V(r * math.cos(a), r * math.sin(a), z1)) for a in angs]
    for k in range(n):
        bm.faces.new((lo[k], lo[k + 1], hi[k + 1], hi[k]))
    kit._finish_part(bm, lo + hi, recalc=False)


def ram(a, b, rb=0.13, rr=0.075, split=0.55):
    a, b = V(a), V(b)
    m = a.lerp(b, split)
    kit.beam(OL, a, m + (b - a).normalized() * 0.15, 2 * rb, seg=12)
    kit.beam(ST, m, b, 2 * rr, seg=10)
    kit.beam(OL, m - (b - a).normalized() * 0.05, m + (b - a).normalized() * 0.2, 2 * rb + 0.06, seg=12)  # gland
    for p in (a, b):
        kit.cyl(ST, 0.11, 0.34, p - V(0.17, 0, 0), axis="X", seg=10)


def cab(at, w, L, h=1.85, mat=OL, visor=True):
    """Truck cab from a side profile (front +Y): raked screen, glass, doors, mirrors, roof hatch. at = bottom centre."""
    prof = [(-L / 2, 0), (L / 2, 0), (L / 2, 0.95), (L / 2 - 0.38, h - 0.05), (L / 2 - 0.5, h), (-L / 2, h)]
    with kit.group(at):
        kit.prism(mat, [(-z, y) for y, z in prof], w, (-w / 2, 0, 0), ry=90, bevel=0.035)
        n = V(0, h - 0.05 - 0.95, 0.38).normalized()  # outward screen normal (+Y, +Z)
        a, b = V(0, L / 2 - 0.03, 1.02), V(0, L / 2 - 0.36, h - 0.12)
        for x0, x1 in ((-w / 2 + 0.1, -0.04), (0.04, w / 2 - 0.1)):
            kit.quad("OpsField_Glass", [a + V(x0, 0, 0) + n * 0.012, a + V(x1, 0, 0) + n * 0.012,
                                        b + V(x1, 0, 0) + n * 0.012, b + V(x0, 0, 0) + n * 0.012])
        if visor:
            kit.box(mat, (w - 0.1, 0.35, 0.04), (0, L / 2 - 0.55, h - 0.02), rx=-12, bevel=0)
        for s in (-1, 1):
            kit.box("OpsField_Glass", (0.03, L * 0.35, 0.42), (s * (w / 2 + 0.005), L * 0.12, 1.05), bevel=0)
            kit.box(mat, (0.04, L * 0.45, 0.85), (s * (w / 2 + 0.01), L * 0.1, 0.12), bevel=0.01)       # door skin
            kit.box(ST, (0.04, 0.16, 0.04), (s * (w / 2 + 0.04), -L * 0.05, 0.75), bevel=0)
            kit.beam(DK, (s * w / 2, L / 2 - 0.3, 1.45), (s * (w / 2 + 0.3), L / 2 - 0.1, 1.45), 0.03)
            kit.box(DK, (0.05, 0.2, 0.34), (s * (w / 2 + 0.33), L / 2 - 0.08, 1.28), bevel=0.01)
            kit.box(ST, (0.32, 0.3, 0.04), (s * (w / 2 - 0.12), L * 0.1, -0.28), bevel=0)               # step
            kit.beam(ST, (s * (w / 2 - 0.12), L * 0.1, -0.28), (s * (w / 2 - 0.12), L * 0.1, 0.0), 0.03)
        kit.cyl(DK, 0.24, 0.05, (-w * 0.2, -L * 0.15, h), seg=12)                                     # roof hatch


PAD_Z = 0.04  # gravel top


def round_poly(pts, cuts=(1.0, 0.45)):
    """Corner-cut a closed polygon (fixed-distance Chaikin)."""
    pts = [V(p[0], p[1], 0) for p in pts]
    for c in cuts:
        out = []
        for i, p in enumerate(pts):
            a, b = pts[i - 1], pts[(i + 1) % len(pts)]
            out += [p + (a - p).normalized() * min(c, 0.3 * (a - p).length),
                    p + (b - p).normalized() * min(c, 0.3 * (b - p).length)]
        pts = out
    return pts


def site_pad(key, seed=7):
    """Gravel pad flush with the terrain: irregular jittered outline, earth rim feathered out and just under grade."""
    r = random.Random(seed)
    poly = round_poly(key)
    pts = []
    for a, b in zip(poly, poly[1:] + poly[:1]):  # resample to <= 0.9 m edges
        n = max(1, math.ceil((b - a).length / 0.9))
        pts += [a.lerp(b, k / n) for k in range(n)]
    def normals(ps):
        ns = []
        for i, p in enumerate(ps):
            e0, e1 = p - ps[i - 1], ps[(i + 1) % len(ps)] - p
            ns.append((V(e0.y, -e0.x, 0).normalized() + V(e1.y, -e1.x, 0).normalized()).normalized())
        return ns
    ph = r.uniform(0, 6)
    ns = normals(pts)
    pts = [p + n * (0.16 * math.sin(i * 0.55 + ph) + r.uniform(-0.1, 0.1)) for i, (p, n) in enumerate(zip(pts, ns))]
    ns = normals(pts)
    bm = kit.bm("OpsField_Gravel")
    top = [bm.verts.new(kit.frame @ V(p.x, p.y, PAD_Z)) for p in pts]
    f = bm.faces.new(top)
    f.normal_update()
    if f.normal.z < 0:
        f.normal_flip()
    kit._finish_part(bm, top, recalc=False)
    bm = kit.bm("OpsField_Earth")
    rings = [[bm.verts.new(kit.frame @ V(p.x, p.y, PAD_Z)) for p in pts]]
    for off, z in ((1.0, -0.015), (2.0, -0.2)):
        rings.append([bm.verts.new(kit.frame @ (p + n * (off + r.uniform(-0.2, 0.2)) + V(0, 0, z)))
                      for p, n in zip(pts, ns)])
    for r0, r1 in zip(rings, rings[1:]):
        for i in range(len(pts)):
            j = (i + 1) % len(pts)
            f = bm.faces.new((r0[i], r1[i], r1[j], r0[j]))
            f.normal_update()
            if f.normal.z < 0:
                f.normal_flip()
    kit._finish_part(bm, [v for ring in rings for v in ring], recalc=False)


def ruts(path, half=0.95, w=0.42):
    """Pair of tyre tracks along a ground polyline (centre line)."""
    path = [V(p[0], p[1], 0) for p in path]
    for side in (-1, 1):
        pts = []
        for i, p in enumerate(path):
            d = (path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]).normalized()
            pts.append(p + V(d.y, -d.x, 0) * side * half)
        for a, b in zip(pts, pts[1:]):
            d = b - a
            kit.box("OpsField_Earth", (d.length + 0.25, w, 0.012), ((a.x + b.x) / 2, (a.y + b.y) / 2, PAD_Z - 0.006),
                    rz=math.degrees(math.atan2(d.y, d.x)), bevel=0)


def cable(pts, r=0.03, seed=0, jit=0.12):
    """Ground cable with slack: long runs on the ground get jittered mid points."""
    rr = random.Random(seed)
    pts = [V(p) for p in pts]
    out = [pts[0]]
    for a, b in zip(pts, pts[1:]):
        d = b - a
        if a.z < 0.2 and b.z < 0.2 and d.length > 1.6:
            n = int(d.length / 1.3)
            side = V(-d.y, d.x, 0).normalized()
            out += [a.lerp(b, k / (n + 1)) + side * rr.uniform(-jit, jit) for k in range(1, n + 1)]
        out.append(b)
    kit.pipe(DK, out, r=r, seg=6, joints=False)


def ramp(x, y, rz=0.0):
    """Cable protector ramp (where a cable crosses a wheel track)."""
    kit.box("OpsField_Caution", (0.5, 1.0, 0.07), (x, y, PAD_Z - 0.01), rz=rz, bevel=0.03)
    kit.box(DK, (0.12, 1.02, 0.02), (x, y, PAD_Z + 0.05), rz=rz, bevel=0)


def hazard_sign(at, rz=0.0, w=1.2, h=0.8, post=1.1):
    """Warning sign facing local +Y: chevron bands, red warning triangle with '!', text lines."""
    with kit.group(at, rz):
        for s in (-1, 1):
            kit.cyl(ST, 0.035, post + h, (s * w * 0.38, 0, 0), seg=6)
        kit.box(IV, (w, 0.03, h), (0, 0.04, post), bevel=0.005)
        kit.box("OpsField_Caution", (w * 0.96, 0.012, h * 0.2), (0, 0.058, post + h * 0.76), bevel=0)
        kit.box("OpsField_Caution", (w * 0.96, 0.012, h * 0.08), (0, 0.058, post + h * 0.04), bevel=0)
        s = h * 0.26
        tx, tz = -w * 0.25, post + h * 0.17
        kit.prism("OpsField_PaintRed", [(-s, 0), (s, 0), (0, 1.6 * s)], 0.012, (tx, 0.072, tz), rx=90)
        kit.prism(IV, [(-0.6 * s, 0), (0.6 * s, 0), (0, 0.96 * s)], 0.006, (tx, 0.078, tz + 0.22 * s), rx=90)
        kit.box(DK, (s * 0.14, 0.008, s * 0.42), (tx, 0.082, tz + 0.5 * s), bevel=0)
        kit.box(DK, (s * 0.14, 0.008, s * 0.12), (tx, 0.082, tz + 0.3 * s), bevel=0)
        for k in range(3):
            kit.box(DK, (w * (0.4 - 0.08 * (k == 2)), 0.008, h * 0.06), (w * 0.18, 0.06, post + h * (0.22 + 0.15 * k)),
                    bevel=0)


def bagwall(length, rows, at, rz=0.0, seed=1):
    """Sandbag wall, running bond, each bag jittered in size, yaw and position; top course has gaps."""
    r = random.Random(seed)
    bl, bw, bh = 0.55, 0.32, 0.14
    with kit.group(at, rz):
        for row in range(rows):
            for i in range(int(length / bl) - row % 2):
                if row == rows - 1 and r.random() < 0.2:
                    continue
                x = -length / 2 + bl * (i + 0.5) + (bl / 2 if row % 2 else 0) + r.uniform(-0.05, 0.05)
                kit.box("OpsField_Sand", (bl * r.uniform(0.9, 1.1) - 0.03, bw * r.uniform(0.92, 1.08),
                                          bh * r.uniform(0.9, 1.1)), (x, r.uniform(-0.04, 0.04), row * (bh - 0.03)),
                        rz=r.uniform(-8, 8), bevel=0.05, seg=2)


# ---------------------------------------------------------------------------------------------------------- SITE
# pad tapering into an access tongue out of the front (+Y); CCW key outline, corner-cut and jittered
site_pad([(8.8, -8.5), (8.8, 6.0), (4.0, 10.2), (-2.6, 10.2), (-5.4, 7.6), (-8.4, 4.6), (-8.4, -8.6)])  # convex: rim rings never fold
ruts([(0, 4.6), (0, 7.8), (0.08, 9.6)], half=1.12)  # TEL wheel tracks out along the tongue
ruts([(5.15, 5.6), (4.75, 6.9), (3.95, 8.0), (3.2, 8.7)])  # fire-control vehicle tracks curving onto the tongue

AP_Y, AP = -6.1, (6.0, 3.8)
kit.concrete_pad(AP, (0, AP_Y, 0), h=0.12)
for s in (-1, 1):  # caution edge paint
    kit.box("OpsField_Caution", (0.22, AP[1] - 0.1, 0.01), (s * (AP[0] / 2 - 0.16), AP_Y, 0.12), bevel=0)
kit.box("OpsField_Caution", (AP[0] - 0.1, 0.22, 0.01), (0, AP_Y - AP[1] / 2 + 0.16, 0.12), bevel=0)
for k in range(5):  # scorch fan behind the deflector
    a = math.radians(-90 + (k - 2) * 22)
    kit.box(DK, (0.7, 1.6 + rng.uniform(0, 0.4), 0.004), (math.cos(a) * 1.5, BASE.y + math.sin(a) * 1.5, 0.12),
            rz=math.degrees(a) - 90, bevel=0)
kit.cyl(ST, 1.15, 0.06, (0, BASE.y, 0.12), seg=20)                      # blast plate
kit.cyl(ST, 0.95, 0.5, (0, BASE.y, 0.18), seg=20, r2=0.08)              # deflector cone
for k in range(8):  # plate bolts
    a = 2 * math.pi * k / 8
    kit.cyl(DK, 0.04, 0.04, (math.cos(a) * 1.05, BASE.y + math.sin(a) * 1.05, 0.18), seg=6)

bol = [(-3.3, -4.4), (-3.3, -6.2), (-3.3, -7.85), (-1.1, -7.85), (1.1, -7.85), (3.3, -7.85), (3.3, -6.2), (3.3, -4.4)]
kit.bollards(bol, h=0.95)
for p, q in zip(bol, bol[1:]):
    kit.sag("OpsField_Caution", (p[0], p[1], 0.85), (q[0], q[1], 0.85), droop=0.22, r=0.014, n=6, seg=4)
hazard_sign((-3.75, -5.3, 0), rz=90)
hazard_sign((3.75, -5.3, 0), rz=-90)
hazard_sign((-2.2, -8.1, 0), rz=180, w=0.9, h=0.6)
hazard_sign((-3.7, 8.0, 0), rz=0, w=1.3, h=0.85)  # entry sign, faces the access road

# ---------------------------------------------------------------------------------------------------------- TEL
AXLES = (3.6, 2.0, -1.6, -3.2)
for y in AXLES:
    for s in (-1, 1):
        wheel((s * 1.12, y, 0.68), side=s)
    kit.beam(DK, (-0.9, y, 0.68), (0.9, y, 0.68), 0.15, seg=10)
    kit.box(DK, (0.4, 0.4, 0.32), (0, y, 0.52), bevel=0.02)
for s in (-1, 1):
    kit.box(DK, (0.16, 10.0, 0.36), (s * 0.48, 0.1, 0.9), bevel=0.01)          # chassis rails
    kit.box(OL, (0.1, 2.1, 0.6), (s * 1.3, 0.2, 0.85), bevel=0.02)             # locker skirt between axle groups
    for k in range(2):
        kit.box(OL, (0.04, 0.9, 0.48), (s * 1.36, -0.32 + k * 1.02, 0.9), bevel=0.01)
        kit.box(ST, (0.04, 0.14, 0.04), (s * 1.39, -0.32 + k * 1.02, 1.22), bevel=0)
    kit.box(OL, (0.1, 1.0, 0.5), (s * 1.3, -4.15, 0.95), bevel=0.02)          # rear lockers
    for y in AXLES:
        kit.box(OL, (0.62, 1.4, 0.06), (s * 1.12, y, 1.42), bevel=0.01)       # fenders
        kit.box(DK, (0.05, 0.3, 0.45), (s * 1.12, y - 0.73, 0.95), bevel=0)   # mud flap
    kit.box(DK, (0.06, 4.0, 0.05), (s * 1.38, -1.0, 1.31), bevel=0)           # deck edge rail
kit.box(OL, (2.8, 5.6, 0.1), (0, -1.5, 1.26), bevel=0.02)                       # rear deck
for ys in (-2.4, 0.3):  # empty canister cradles
    kit.prism(OL, [(-0.9, 0), (0.9, 0), (0.9, 0.5), (0.55, 0.5), (0, 0.08), (-0.55, 0.5), (-0.9, 0.5)], 0.3,
              (0, ys + 0.15, 1.36), rx=90)
    kit.prism(DK, [(-0.5, 0.48), (0, 0.1), (0.5, 0.48), (0.5, 0.52), (0, 0.15), (-0.5, 0.52)], 0.32,
              (0, ys + 0.16, 1.36), rx=90)  # rubber pads
# hydraulic power pack + cable reel on the deck
kit.box(OL, (0.8, 1.2, 0.62), (-0.95, -1.6, 1.36), bevel=0.03)
kit.louvre((-0.95, -2.21, 1.75), 0.55, 0.32, normal=-1, slats=5)
kit.cyl(ST, 0.16, 0.5, (-0.95, -1.1, 1.98), seg=10)  # reservoir
with kit.group((0.95, -1.6, 1.36)):
    for x in (-0.3, 0.3):
        kit.box(ST, (0.06, 0.7, 0.62), (x, 0, 0), bevel=0)
    kit.cyl(DK, 0.32, 0.5, (-0.25, 0, 0.62), axis="X", seg=16)
    kit.cyl(ST, 0.07, 0.62, (-0.31, 0, 0.62), axis="X", seg=8)
# rear end: crossmember, caution stripes, tail lamps
kit.box(DK, (2.7, 0.2, 0.3), (0, -5.05, 0.75), bevel=0.02)
for k in range(6):
    kit.box("OpsField_Caution", (0.36, 0.02, 0.26), (-1.1 + k * 0.44, -5.16, 0.77), bevel=0)
for s in (-1, 1):
    kit.box("OpsField_PaintRed", (0.18, 0.04, 0.1), (s * 1.2, -5.16, 1.08), bevel=0)

# equipment compartment
kit.box(OL, (2.8, 1.9, 1.45), (0, 2.25, 1.36), bevel=0.05, seg=2)
for s in (-1, 1):
    with kit.group((s * 1.42, 2.25, 0), rz=-90 * s):
        for y in (-0.45, 0.45):
            kit.louvre((y, 0, 2.15), 0.65, 0.45, normal=1, slats=5)
    kit.cyl(DK, 0.07, 0.85, (s * 1.15, 1.55, 2.81), seg=10)
    kit.cyl(DK, 0.09, 0.08, (s * 1.15, 1.55, 3.6), seg=10, r2=0.07)
    kit.beam(ST, (s * 1.3, 1.45, 3.15), (s * 1.3, 3.05, 3.15), 0.035, seg=6)
    for y in (1.45, 3.05):
        kit.beam(ST, (s * 1.3, y, 2.81), (s * 1.3, y, 3.15), 0.035, seg=6)
kit.box(DK, (1.4, 1.0, 0.06), (0.2, 2.4, 2.81), bevel=0)  # roof grille
for k in range(8):
    kit.box(ST, (1.3, 0.03, 0.04), (0.2, 1.98 + k * 0.12, 2.86), bevel=0)
kit.box(OL, (0.8, 0.04, 1.25), (-0.7, 1.29, 1.45), bevel=0.01)  # rear access door
kit.box(ST, (0.14, 0.05, 0.04), (-0.4, 1.26, 2.0), bevel=0)
for k in range(4):  # ladder up the compartment back
    kit.box(ST, (0.45, 0.04, 0.04), (0.75, 1.24, 1.55 + k * 0.33), bevel=0)
for x in (0.52, 0.98):
    kit.beam(ST, (x, 1.24, 1.36), (x, 1.24, 3.0), 0.04)

# twin cabs either side of the central gap (MAZ-543 style)
for s in (-1, 1):
    cab((s * 0.86, 4.5, 1.0), 1.12, 2.05)
    kit.cyl("OpsField_Lamp", 0.09, 0.05, (s * 1.12, 5.52, 1.6), axis="Y", seg=10)
    kit.box(DK, (1.0, 0.06, 0.42), (s * 0.86, 5.53, 1.15), bevel=0.01)       # cab grille
    for k in range(5):
        kit.box(ST, (0.9, 0.03, 0.025), (s * 0.86, 5.57, 1.2 + k * 0.07), bevel=0)
    kit.box(ST, (0.1, 0.14, 0.2), (s * 1.0, 5.82, 0.55), bevel=0.01)        # tow hooks
kit.box(DK, (2.9, 0.28, 0.34), (0, 5.65, 0.7), bevel=0.03)  # bumper
kit.box(DK, (0.58, 0.1, 0.9), (0, 5.42, 1.0), bevel=0.01)   # radiator between the cabs
for k in range(7):
    kit.box(ST, (0.5, 0.03, 0.03), (0, 5.48, 1.1 + k * 0.11), bevel=0)
kit.sphere("OpsField_PaintRed", 0.11, (-0.86, 4.2, 2.98), seg=10, rings=6)
kit.cyl(DK, 0.08, 0.06, (-0.86, 4.2, 2.85), seg=8)
kit.whip((0.86, 3.75, 2.85), 2.4)

# stabiliser jacks
for y in (0.85, -4.6):
    for s in (-1, 1):
        kit.box(OL, (0.55, 0.32, 0.28), (s * 1.3, y, 0.95), bevel=0.02)
        kit.cyl(OL, 0.14, 0.75, (s * 1.62, y, 0.48), seg=12)
        kit.cyl(ST, 0.08, 0.4, (s * 1.62, y, 0.12), seg=10)
        kit.cyl("OpsField_Caution", 0.36, 0.12, (s * 1.62, y, 0.05), seg=14, r2=0.3)
        kit.box(DK, (0.8, 0.8, 0.05), (s * 1.62, y, 0.0), bevel=0)  # timber mat under the pad

# rear pivot
pv = cw(0, 0.92, 0.35)
for s in (-1, 1):
    for x in (0.48, 0.66):
        kit.box(OL, (0.12, 0.6, 0.55), (s * x, pv.y + 0.1, 0.85), bevel=0.01)
kit.cyl(ST, 0.1, 1.5, (-0.75, pv.y, pv.z), axis="X", seg=10)

# ---------------------------------------------------------------------------------------------------------- CANISTER
CG = "OpsField_PaintGrey"
with kit.group(BASE, rx=TILT):
    kit.lathe(OL, [(0.0, -0.12), (0.95, -0.12), (0.95, 0.0), (0.0, 0.0)], seg=16)  # launch table
    kit.lathe(OL, [(0.0, 0.0), (0.82, 0.0), (0.82, 0.45), (0.78, 0.55), (0.0, 0.55)], seg=24)  # base skirt
    kit.lathe(CG, [(0.0, 0.55), (CAN_R, 0.55), (CAN_R, CAN_L - 0.6), (0.75, CAN_L - 0.55),
                   (0.75, CAN_L), (0.62, CAN_L)], seg=24)
    kit.lathe(DK, [(0.62, CAN_L), (0.6, CAN_L - 0.2), (0.0, CAN_L - 0.2)], seg=24)
    kit.lathe(IV, [(0.52, CAN_L - 0.2), (0.4, CAN_L + 0.15), (0.18, CAN_L + 0.4), (0.0, CAN_L + 0.48)], seg=20)
    for z in (1.8, 3.4, 5.0, 6.6, 8.2):
        kit.lathe(CG, [(CAN_R, z), (CAN_R + 0.04, z + 0.02), (CAN_R + 0.04, z + 0.12), (CAN_R, z + 0.14)], seg=24)
    kit.lathe("OpsField_Caution", [(CAN_R + 0.005, 9.25), (CAN_R + 0.005, 9.75)], seg=24)
    kit.lathe("OpsField_Caution", [(CAN_R + 0.005, 0.7), (CAN_R + 0.005, 1.0)], seg=24)
    # wide red top ring and red lip: a bright ring round the ivory nose from above
    kit.lathe("OpsField_PaintRed", [(0.756, CAN_L - 0.5), (0.756, CAN_L + 0.005), (0.6, CAN_L + 0.005)], seg=24)
    for row, (z0, z1) in enumerate(((6.8, 7.45), (7.5, 8.15))):  # black/white roll pattern
        for q in range(4):
            arc_panel(DK if (q + row) % 2 else IV, CAN_R + 0.006, q * 90, q * 90 + 90, z0, z1)
    kit.cyl(ST, 0.06, 0.5, (-0.25, -0.84, CAN_L - 0.04), axis="X", seg=8)
    for x in (-0.22, 0.22):  # cover hinge brackets
        kit.box(ST, (0.06, 0.12, 0.35), (x, -0.8, CAN_L - 0.35), bevel=0)
    kit.box(DK, (0.2, 0.1, 9.2), (0, -0.76, 1.05), bevel=0.01)                 # cable raceway
    for z in (2.6, 4.2, 5.8, 7.4):
        kit.box(CG, (0.3, 0.08, 0.5), (0.32, -0.66, z), rz=-25, bevel=0.01)    # access hatches
    for s in (-1, 1):
        kit.box(IV, (0.02, 0.36, 1.6), (s * 0.705, -0.05, 3.55), bevel=0)        # stencil panels
        kit.box(DK, (0.03, 0.26, 0.9), (s * 0.71, -0.05, 3.85), bevel=0)
        kit.box(ST, (0.1, 0.2, 0.22), (s * 0.74, 0, CAN_L - 1.2), bevel=0.01)    # lifting lugs
    # strongback
    for x in (-0.45, 0.45):
        kit.box(ST, (0.2, 0.35, CAN_L - 1.2), (x, 0.92, 0.2), bevel=0.02)
    for z in (1.2, 3.0, 4.8, 6.6, 8.4):
        kit.box(ST, (0.9, 0.12, 0.2), (0, 0.98, z), bevel=0.01)
        kit.beam(ST, (-0.42, 1.0, z + 0.2), (0.42, 1.0, z + 1.6), 0.07)  # diagonal lacing
    for z in (2.4, 5.6, 8.9):
        kit.lathe(ST, [(CAN_R + 0.04, z), (CAN_R + 0.07, z), (CAN_R + 0.07, z + 0.18), (CAN_R + 0.04, z + 0.18)], seg=24)
        for x in (-0.45, 0.45):
            kit.box(ST, (0.12, 0.08, 0.18), (x, 0.74, z), bevel=0)
    for x in (-0.45, 0.45):
        kit.box(OL, (0.14, 0.4, 0.4), (x, 1.2, 5.3), bevel=0.01)   # ram lugs
    kit.box(DK, (0.45, 0.22, 0.55), (0, -0.82, 0.62), bevel=0.02)       # umbilical connector

for p in ((0.7, 0.7), (-0.7, 0.7), (0.7, -0.7), (-0.7, -0.7)):  # launch table legs
    top = cw(p[0], p[1], -0.12)
    kit.beam(ST, top, V(top.x, top.y, 0.12), 0.12)
    kit.box(ST, (0.25, 0.25, 0.03), (top.x, top.y, 0.12), bevel=0)

for x in (-0.45, 0.45):
    kit.box(OL, (0.16, 0.5, 0.25), (x, -0.6, 1.36), bevel=0.01)
    a, b = V(x, -0.6, 1.5), cw(x, 1.25, 5.5)
    ram(a, b)
    q = a.lerp(b, 0.3) + V(0, 0.14, 0)  # hydraulic hose from the power pack
    kit.pipe(DK, [(-0.7, -1.05, 1.95), (x * 0.5 - 0.25, -0.95, 1.8), q], r=0.022, seg=5, joints=False)

# ---------------------------------------------------------------------------------------------------------- FIRE CONTROL VEHICLE
FC, FC_RZ = V(5.9, 2.9, 0), 18.0  # angled away from the TEL, cab staggered ahead of the TEL cabs


def fcw(p):
    return FC + Matrix.Rotation(math.radians(FC_RZ), 3, "Z") @ V(p)


with kit.group(FC, rz=FC_RZ):
    kit.box(ST, (0.04, 0.35, 0.35), (1.245, -2.6, 0.95), bevel=0.01)  # power inlet plate (genset side)
    kit.cyl(DK, 0.04, 0.1, (1.27, -2.6, 1.12), axis="X", seg=8)
    for y in (2.3, -1.2, -2.55):
        for s in (-1, 1):
            wheel((s * 1.0, y, 0.55), r=0.55, w=0.4, side=s)
        kit.beam(DK, (-0.8, y, 0.55), (0.8, y, 0.55), 0.13, seg=10)
    for s in (-1, 1):
        kit.box(DK, (0.14, 7.0, 0.3), (s * 0.45, -0.3, 0.75), bevel=0.01)
        for y in (-1.2, -2.55):
            kit.box(OL, (0.55, 1.2, 0.05), (s * 1.0, y, 1.2), bevel=0.01)
        kit.cyl(ST, 0.24, 0.8, (s * 0.85, 0.8, 0.85), axis="Y", seg=12)
        kit.box(OL, (0.45, 0.5, 0.42), (s * 0.95, 0.2, 0.6), bevel=0.02)
    cab((0, 2.7, 0.95), 2.4, 1.9, h=1.8)
    kit.box(DK, (2.45, 0.25, 0.32), (0, 3.7, 0.65), bevel=0.03)
    kit.box(DK, (1.5, 0.06, 0.45), (0, 3.66, 1.05), bevel=0.01)
    for s in (-1, 1):
        kit.cyl("OpsField_Lamp", 0.09, 0.05, (s * 0.95, 3.65, 1.3), axis="Y", seg=10)
    kit.cyl(DK, 0.06, 1.2, (1.05, 1.65, 1.6), seg=8)
    # shelter body on the bed
    kit.box(DK, (2.3, 5.0, 0.12), (0, -0.85, 1.05), bevel=0.01)
    kit.box(OL, (2.45, 4.8, 2.15), (0, -0.85, 1.17), bevel=0.04, seg=2)
    for k in range(1, 4):
        for s in (-1, 1):
            kit.box(OL, (0.03, 0.05, 2.05), (s * 1.235, -0.85 - 2.4 + k * 1.2, 1.22), bevel=0)
    for y in (-0.3, 0.6):
        with kit.group((1.235, y, 0), rz=-90):
            kit.louvre((0, 0, 2.5), 0.6, 0.45, normal=1)
    for y in (-2.2, -1.4):
        kit.box("OpsField_Glass", (0.03, 0.45, 0.3), (-1.24, y, 2.4), bevel=0)
    kit.box(ST, (0.04, 0.5, 0.5), (-1.24, 0.4, 1.6), bevel=0.01)  # cable entry plate (faces the TEL)
    for k in range(4):
        kit.cyl(DK, 0.035, 0.12, (-1.24, 0.22 + k * 0.12, 1.85), axis="X", rz=180, seg=8)
    kit.box(OL, (0.95, 0.05, 1.9), (0.4, -3.26, 1.25), bevel=0.015)  # rear door
    kit.box(ST, (0.14, 0.06, 0.04), (0.75, -3.3, 2.1), bevel=0)
    kit.steps((0.4, -3.4, 0), 5, w=0.85, top=1.25)
    kit.ac_unit((0.0, -2.4, 3.32), rz=90)
    kit.box(ST, (0.5, 0.5, 0.15), (-0.7, 0.9, 3.32), bevel=0.01)
    for r, z0, z1 in ((0.09, 3.32, 5.0), (0.07, 4.9, 6.6), (0.05, 6.5, 8.0)):  # telescoping mast
        kit.cyl(ST, r, z1 - z0, (-0.75, 1.1, z0), seg=10)
    kit.beam(ST, (-1.5, 1.1, 7.9), (0.0, 1.1, 7.9), 0.05)
    for k in range(5):  # yagi elements
        kit.beam(ST, (-1.4 + k * 0.32, 0.8, 7.9), (-1.4 + k * 0.32, 1.4, 7.9), 0.02, seg=4)
    kit.sphere("OpsField_PaintRed", 0.09, (-0.75, 1.1, 8.1), seg=10, rings=6)
    for s in (-1, 1):  # mast guys to the body corners
        kit.beam(ST, (-0.75, 1.1, 6.0), (s * 1.2, 1.5, 3.32), 0.012, seg=3)

# ---------------------------------------------------------------------------------------------------------- CABLES
G = PAD_Z + 0.03  # cable centre on gravel
A = 0.12 + 0.03   # on the apron
um = cw(0, -0.9, 0.5)
plate = [fcw((-1.36, 0.22 + k * 0.12, 1.85)) for k in range(4)]
for k, dx in enumerate((0.0, 0.12)):  # umbilical pair: canister -> fire-control vehicle
    cable([um + V(dx, 0, 0), (dx, -7.05, A), (1.5 + dx, -7.3, A), (2.6 + dx, -5.6, A), (2.95 + dx, -5.0, A),
           (3.2 + dx, -4.75, G), (3.5 + dx, -3.2, G), (3.75 + dx, -0.6, G), (4.0 + dx * 0.5, 2.2, G),
           fcw((-1.65, 0.34 + k * 0.12, G)), plate[k]], r=0.035, seed=11)
# radar -> fire-control vehicle, across the front of the TEL over two protector ramps per track
rd = V(-4.18, 1.74, 1.0)
xs = []
for x in (-1.12, 1.12):
    ramp(x, 6.6, rz=0)
    xs += [(x - 0.3, 6.6, PAD_Z + 0.06), (x, 6.6, PAD_Z + 0.1), (x + 0.3, 6.6, PAD_Z + 0.06)]
cable([rd, (-3.95, 2.3, G), (-3.4, 4.6, G), (-2.4, 6.45, G), (-1.6, 6.6, G)] + xs[:3] + [(-0.6, 6.6, G), (0.6, 6.6, G)]
      + xs[3:] + [(1.7, 6.55, G), (2.6, 6.2, G), (3.5, 4.2, G), (4.05, 2.9, G), fcw((-1.65, 0.58, G)), plate[2]],
      r=0.03, seed=12)
# FC tracks cross nothing; genset -> FC power, round the end of the blast wall
cable([(6.3, -4.85, 0.55), (6.45, -4.85, G), (7.55, -3.9, G), (7.6, -2.9, G), (7.9, -0.8, G), fcw((1.6, -2.6, G)),
       fcw((1.3, -2.6, 1.12))], r=0.035, seed=13)
kit.pipe(DK, [(6.0, -7.0, 0.35), (5.95, -6.95, G), (5.6, -6.95, G), (5.6, -6.75, 0.3)], r=0.025, seg=6, joints=False)

# ---------------------------------------------------------------------------------------------------------- POWER, RADAR, LIGHTS
# canister nose cover, unbolted and set down beside the apron (keeps the canister top a clean nose + red ring)
kit.lathe(OL, [(0.0, 0.0), (0.76, 0.0), (0.76, 0.12), (0.52, 0.28), (0.0, 0.33)], (4.3, -7.7, PAD_Z - 0.01), seg=20,
          close=True)
kit.genset((5.6, -5.4, 0), rz=90)
kit.box(ST, (0.04, 0.18, 0.25), (6.27, -4.85, 0.42), bevel=0.01)  # genset output panel
kit.fuel_tank((6.8, -7.2, 0), rz=0, length=1.6, r=0.42)
bagwall(3.3, 3, (5.6, -3.35, 0), rz=0, seed=21)  # blast wall between genset and pad

with kit.group((-5.0, 2.4, 0), rz=20):  # tracking radar trailer
    kit.box(OL, (1.6, 2.4, 0.7), (0, 0, 0.55), bevel=0.03)
    for s in (-1, 1):
        wheel((s * 0.95, -0.2, 0.42), r=0.42, w=0.28, side=s)
        for y in (-1.0, 1.0):
            kit.cyl(ST, 0.05, 0.55, (s * 0.7, y, 0.0), seg=8)
            kit.box(ST, (0.22, 0.22, 0.03), (s * 0.7, y, 0.0), bevel=0)
    kit.beam(ST, (0, 1.2, 0.6), (0, 2.4, 0.35), 0.1)
    kit.cyl(ST, 0.06, 0.35, (0, 2.4, 0.0), seg=8)
    kit.cyl(ST, 0.45, 0.2, (0, 0, 1.25), seg=16)
    kit.box(OL, (0.9, 0.5, 0.6), (0, 0, 1.45), bevel=0.02)
    for s in (-1, 1):
        kit.box(OL, (0.12, 0.3, 0.75), (s * 0.5, 0, 1.75), bevel=0.01)
    with kit.group((0, 0, 2.35), rx=-40):
        kit.box(IV, (1.8, 0.14, 1.4), (0, 0.1, 0), bevel=0.03, base=False)
        kit.box(ST, (1.6, 0.3, 1.2), (0, -0.1, 0), bevel=0.02, base=False)
        for k in range(5):
            kit.box("OpsField_PaintGrey", (1.7, 0.02, 0.03), (0, 0.18, -0.55 + k * 0.275), bevel=0, base=False)
        kit.box(DK, (1.6, 0.12, 0.16), (0, 0.12, 0.82), bevel=0.01, base=False)  # IFF strip
    kit.cyl(DK, 0.3, 0.35, (0.55, -0.9, 1.25), axis="X", seg=12)  # cable drum

kit.light_tower((-5.0, -6.0, 0), rz=math.degrees(math.atan2(BASE.y + 6.0, 5.0)))  # lamp head aimed at the pad
kit.lattice_mast((-6.0, -1.6, 0), 9.0, guy_r=2.3)
for k in range(3):
    kit.whip((-6.0 + (k - 1) * 0.3, -1.6, 9.0), 1.6, base=0.04)
bagwall(2.6, 3, (-4.6, 6.4, 0), rz=15, seed=22)
kit.crates((-5.4, -2.9, 0), rz=0, n=2)
kit.drums((-4.3, 0.2, 0), n=4, mat="OpsField_PaintTan")

kit.finish()


