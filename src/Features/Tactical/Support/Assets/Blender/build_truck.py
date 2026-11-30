"""Cyber / EW truck ("Cyber:Truck:"): deployed electronic-warfare 6x6 with a raised telescoping mast.

Parts list (metres, +Y forward, +Z up, native unit at the origin):
  site      gravel apron 11 x 15 with sunk earth rim; chocks at the rear axle
  truck     kit.truck_6x6 at y=+0.2 (front +Y): cab, 3 axles, chassis rails
  subframe  two longitudinal sills + cross members between chassis rails and shelter floor (z 1.15 -> 1.40)
  shelter   6.2 x 2.45 x 2.3 box body: corner posts, roof rim, side panel seams, side louvres (both sides),
            two roof AC units, roof walkway + handrail stanchions, rear door (hinges, handle) with folding steps to
            the ground, rear ladder to the roof, power entry panel with plugs, side cable reels, roof whips
  jacks     4 stabiliser jacks: outrigger arm from the chassis rail, housing, extended leg, foot, timber ground pad
  mast      telescoping 4-section mast from a hinged bracket on the rear-left wall, collars at each joint,
            ~13.5 m; antenna head: rotator, horizontal LPDA + vertical LPDA, DF ring of 8 dipoles, 0.9 m ivory
            dish, lightning rod, red beacon; feeder cable down the mast
  guys      two guy levels to 4 ground stakes (pickets + caution flags)
  trailer   single-axle generator trailer behind-right: frame, drawbar to a parked jockey stand, axle + 2 wheels,
            fenders, genset, jerry cans, rear stands; ground power cable to the shelter entry panel
  awning    left-side awning: 2 poles, sloped canvas from the shelter eave, camo net draped over it to the ground;
            field table, crates, drums under it
"""
import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from opskit import *  # noqa: E401,E702,F403

# --factory-startup leaves the default 2 m Cube at the origin; it is not exported but shows in the preview renders
for _ob in [o for o in bpy.data.objects if o.name == "Cube"]:
    bpy.data.objects.remove(_ob)
kit = Kit("truck", budget=50000, footprint=(16.0, 16.0))
rng = random.Random(44)
# finer gravel next to a 2.5 m truck: only changes this script's exported UVs (MATERIALS is a per-process dict)
MATERIALS["OpsField_Gravel"] = MATERIALS["OpsField_Gravel"][:6] + (1.5,)


def light_wheel(at, r=0.55, w=0.38, side=1, mat="OpsField_Dark", hub="OpsField_Olive"):
    """kit.wheel with unbevelled lugs and fewer segments (the kit's bevelled lugs cost ~1.4k tris a wheel)."""
    x, y, z = at
    x0 = x - w / 2
    kit.lathe(mat, [(r * 0.55, 0), (r * 0.92, 0), (r, 0.06), (r, w - 0.06), (r * 0.92, w), (r * 0.55, w)], (x0, y, z), seg=22, axis="X")
    kit.lathe(mat, [(r * 0.55, w), (r * 0.55, 0)], (x0, y, z), seg=22, axis="X")
    for k in range(16):
        a = 2 * math.pi * (k + 0.5) / 16
        c, s = math.cos(a), math.sin(a)
        for half in (-1, 1):
            kit.box(mat, (w * 0.4, 0.13, 0.04), (x + half * w * 0.22, y + c * r, z + s * r), rx=math.degrees(a) - 90,
                    rz=half * 18, bevel=0, base=False)
    hx = x + side * (w / 2)
    kit.cyl(hub, r * 0.5, 0.06, (hx - side * 0.04, y, z), axis="X", rz=0 if side > 0 else 180, seg=14)
    kit.cyl("OpsField_Steel", r * 0.18, 0.1, (hx, y, z), axis="X", rz=0 if side > 0 else 180, seg=10, r2=r * 0.12)
    for k in range(6):
        a = 2 * math.pi * k / 6
        kit.cyl("OpsField_Steel", 0.022, 0.05, (hx, y + math.cos(a) * r * 0.32, z + math.sin(a) * r * 0.32),
                axis="X", rz=0 if side > 0 else 180, seg=5)


kit.wheel = light_wheel  # truck_6x6 calls self.wheel

TY = 0.2                      # truck offset so the vehicle middle sits on the origin
Z0 = 1.40                     # shelter floor
SW, SL, SH = 2.45, 6.2, 2.30  # shelter width (x), length (y), height
SY = -1.25                    # shelter centre y
YR, YF = SY - SL / 2, SY + SL / 2   # rear / front wall y
ZR = Z0 + SH                  # roof
MAST = V(-0.80, YR - 0.32, 0)  # mast axis x, y


# --- site ----------------------------------------------------------------------------------------------------------
kit.ground(10.4, 15, at=(-0.4, -1.6, 0), margin=2.0, corner=2.5)

# --- truck ---------------------------------------------------------------------------------------------------------
kit.truck_6x6((0, TY, 0))
YA = TY + 3.1 - 4.75  # rear axle
for s in (-1, 1):  # caution wedge chocks against the rear tyres (front and back)
    for d in (-1, 1):
        prof = [(0, 0), (d * 0.34, 0), (0, 0.24)]
        kit.prism("OpsField_Caution", prof, 0.3, (s * 1.02 - 0.15, YA - d * 0.47, 0), rz=90, rx=90)
# olive cover sleeves over the kit's bare steel air tanks (they read as a white box under the body)
for s in (-1, 1):
    kit.cyl("OpsField_Olive", 0.3, 0.96, (s * 0.85, TY + 0.57, 1.05), axis="Y", seg=14)
    for k in range(2):
        kit.cyl("OpsField_Dark", 0.31, 0.05, (s * 0.85, TY + 0.72 + k * 0.55, 1.05), axis="Y", seg=14)
# windscreen: dark frame + glass set proud of the kit's raked frame plate (its own glass sits inside the plate)
with kit.group((0, TY + 3.3 + 0.85, 1.05 + 1.0 + 0.45), rx=-28):
    kit.box("OpsField_Dark", (2.18, 0.03, 0.78), (0, 0.235, 0.04), bevel=0.005, base=False)
    for x in (-0.53, 0.53):
        kit.box("OpsField_Glass", (0.98, 0.03, 0.6), (x, 0.255, 0.05), bevel=0.005, base=False)
    kit.box("OpsField_Dark", (0.08, 0.04, 0.7), (0, 0.26, 0.04), bevel=0, base=False)  # centre pillar

# --- subframe ------------------------------------------------------------------------------------------------------
for x in (-0.5, 0.5):
    kit.box("OpsField_Dark", (0.16, SL - 0.2, 0.25), (x, SY, 1.15), bevel=0.01)
for k in range(6):
    kit.box("OpsField_Dark", (SW - 0.1, 0.12, 0.1), (0, YR + 0.3 + k * (SL - 0.6) / 5, 1.3), bevel=0.01)

# --- shelter body --------------------------------------------------------------------------------------------------
kit.box("OpsField_Olive", (SW, SL, SH), (0, SY, Z0), bevel=0.05, seg=2)
kit.box("OpsField_Olive", (SW + 0.08, SL + 0.08, 0.1), (0, SY, ZR - 0.04), bevel=0.02)  # roof rim
for sx in (-1, 1):
    for sy in (-1, 1):
        kit.box("OpsField_Olive", (0.12, 0.12, SH), (sx * (SW / 2 - 0.02), SY + sy * (SL / 2 - 0.02), Z0), bevel=0.015)
    for i in range(1, 6):  # panel seams
        kit.box("OpsField_Olive", (0.03, 0.06, SH - 0.2), (sx * (SW / 2 + 0.01), YR + i * SL / 6, Z0 + 0.1), bevel=0.008)
# side louvres (rotated into the side faces)
for sx in (-1, 1):
    for y in (YR + 1.2, YF - 1.0):
        with kit.group((sx * (SW / 2 + 0.01), y, 0), rz=-90 * sx):
            kit.louvre((0, 0, Z0 + 1.55), 0.7, 0.5, normal=1)
# roof AC units
kit.ac_unit((0.35, YF - 0.7, ZR + 0.06), mat="OpsField_Olive")
kit.ac_unit((0.35, YF - 1.8, ZR + 0.06), mat="OpsField_Olive")
# rear door + folding steps to the ground
DX = 0.50
kit.box("OpsField_Olive", (0.92, 0.06, 1.95), (DX, YR - 0.02, Z0 + 0.08), bevel=0.015)
kit.box("OpsField_Steel", (0.16, 0.06, 0.04), (DX + 0.3, YR - 0.07, Z0 + 1.0), bevel=0.01)
for k in range(3):
    kit.box("OpsField_Steel", (0.05, 0.07, 0.16), (DX - 0.47, YR - 0.04, Z0 + 0.3 + k * 0.7), bevel=0.01)
kit.steps((DX, YR - 0.18, 0), 5, w=0.9, top=Z0 - 0.02)
# power entry panel with plugs
kit.box("OpsField_Steel", (0.5, 0.05, 0.45), (-0.05, YR - 0.03, Z0 + 0.3), bevel=0.01)
for k in range(3):
    kit.cyl("OpsField_Dark", 0.04, 0.12, (-0.2 + k * 0.15, YR - 0.05, Z0 + 0.5), axis="Y", rz=180, seg=8)

# roof: anti-slip walkway, whips, floodlights; side ladder; spare wheel behind the cab
kit.box("OpsField_PaintGrey", (0.6, SL - 2.6, 0.03), (0.75, SY - 1.2, ZR + 0.06), bevel=0)
for x, y, h in ((-0.95, YF - 0.3, 3.2), (0.95, YF - 0.25, 2.6), (1.0, YR + 0.3, 3.6)):
    kit.whip((x, y, ZR + 0.06), h)
for sx in (-1, 1):
    with kit.group((sx * 0.9, YR + 0.1, ZR + 0.06), rz=180):
        kit.cyl("OpsField_Dark", 0.03, 0.25, (0, 0, 0), seg=6)
        kit.box("OpsField_PaintGrey", (0.3, 0.2, 0.22), (0, 0, 0.22), rx=-25, bevel=0.02)
        kit.box("OpsField_Lamp", (0.26, 0.02, 0.18), (0, 0.1, 0.24), rx=-25, bevel=0)
LY = YR + 0.75
for y in (LY - 0.22, LY + 0.22):
    kit.beam("OpsField_Steel", (SW / 2 + 0.12, y, 0.0), (SW / 2 + 0.12, y, ZR + 0.9), 0.045)
    for z in (Z0 + 0.4, ZR - 0.3):
        kit.beam("OpsField_Steel", (SW / 2 + 0.12, y, z), (SW / 2, y, z), 0.04)
for k in range(int((ZR + 0.7) / 0.3)):
    kit.beam("OpsField_Steel", (SW / 2 + 0.12, LY - 0.22, 0.3 + k * 0.3), (SW / 2 + 0.12, LY + 0.22, 0.3 + k * 0.3), 0.03, seg=6)
with kit.group((0, (YF + 2.5) / 2 - 0.02, 1.83), rz=90):
    kit.wheel((0, 0, 0), 0.6, 0.38, side=1)
kit.box("OpsField_Dark", (0.25, 0.1, 0.6), (0, YF + 0.05, 1.3), bevel=0.01)
# side stowage lockers under the shelter floor, between the axles
for sx in (-1, 1):
    kit.box("OpsField_Olive", (0.5, 1.2, 0.5), (sx * 0.95, -3.35, 0.8), bevel=0.02)
    kit.box("OpsField_Steel", (0.03, 0.16, 0.04), (sx * 1.21, -3.35, 1.1), bevel=0)

# --- stabiliser jacks ----------------------------------------------------------------------------------------------
for sx in (-1, 1):
    for y in (YR + 0.25, 2.25):
        x = sx * 1.48
        kit.beam("OpsField_Dark", (sx * 0.5, y, 1.0), (x, y, 1.0), 0.14, 0.16)
        kit.cyl("OpsField_Olive", 0.1, 0.75, (x, y, 0.5), seg=10)
        kit.cyl("OpsField_Steel", 0.065, 0.45, (x, y, 0.1), seg=10)
        kit.box("OpsField_Dark", (0.32, 0.32, 0.04), (x, y, 0.06), bevel=0.005)
        kit.box("OpsField_PaintTan", (0.55, 0.55, 0.06), (x, y, 0.0), rz=rng.uniform(-10, 10), bevel=0.01)

# --- telescoping mast + antenna head --------------------------------------------------------------------------------
mx, my = MAST.x, MAST.y
kit.box("OpsField_Dark", (0.35, 0.3, 0.6), (mx, YR - 0.15, 1.0), bevel=0.02)  # hinge bracket on the rear wall
kit.box("OpsField_Dark", (0.4, 0.4, 0.25), (mx, my, 0.9), bevel=0.02)
# foot jack under the mast base (to a pad on the ground) + diagonal strut to the chassis rail end
kit.cyl("OpsField_Steel", 0.06, 0.84, (mx, my, 0.06), seg=10)
kit.box("OpsField_Dark", (0.34, 0.34, 0.04), (mx, my, 0.06), bevel=0.005)
kit.box("OpsField_PaintTan", (0.55, 0.55, 0.06), (mx, my, 0.0), rz=7, bevel=0.01)
kit.beam("OpsField_Dark", (mx + 0.15, my + 0.1, 1.0), (-0.45, TY - 4.7, 0.95), 0.08)
sections = ((0.145, 1.15, 5.2), (0.12, 5.0, 8.4), (0.10, 8.2, 11.1), (0.085, 10.9, 13.2))
for r, z0, z1 in sections:
    kit.cyl("OpsField_Olive", r, z1 - z0, (mx, my, z0), seg=16)
    kit.cyl("OpsField_Dark", r + 0.03, 0.14, (mx, my, z1 - 0.14), seg=12)
for z in (2.6, ZR - 0.3):  # wall clamps
    kit.beam("OpsField_Dark", (mx, my, z), (mx, YR, z), 0.06)
HZ = 13.2
with kit.group((mx, my, HZ)):
    kit.box("OpsField_Dark", (0.32, 0.32, 0.3), (0, 0, 0), bevel=0.02)  # rotator
    kit.cyl("OpsField_Steel", 0.05, 2.35, (0, 0, 0.3), seg=8)
    # main vertical-polarised LPDA (2.2 m boom along Y, twin booms beside the pole, 11 tapered elements)
    for xb in (0.1, 0.18):
        kit.beam("OpsField_Steel", (xb, -1.15, 1.0), (xb, 1.05, 1.0), 0.06)
    for i in range(11):
        L = 2.1 * (0.86 ** i)
        y = -1.1 + i * 0.21
        xb = 0.1 if i % 2 else 0.18
        kit.beam("OpsField_Steel", (xb, y, 1.0), (xb, y, 1.0 + (L / 2 if i % 2 else -L / 2)), 0.04)
        kit.beam("OpsField_Steel", (xb, y, 1.0), (xb, y, 1.0 + (-L / 2 if i % 2 else L / 2)), 0.04)
    kit.box("OpsField_Dark", (0.3, 0.14, 0.16), (0.09, 0, 0.92), bevel=0.01)  # boom clamp to the pole
    # horizontal LPDA on top (boom along X, elements along Y)
    for zb in (2.3, 2.38):
        kit.beam("OpsField_Steel", (-0.9, 0, zb), (1.1, 0, zb), 0.05)
    for i in range(9):
        L = 2.4 * (0.83 ** i)
        x = -0.85 + i * 0.24
        zb = 2.3 if i % 2 else 2.38
        kit.beam("OpsField_Steel", (x, -L / 2, zb), (x, L / 2, zb), 0.03, seg=4)
    kit.box("OpsField_Dark", (0.14, 0.14, 0.18), (0, 0, 2.27), bevel=0.01)
    kit.cyl("OpsField_Steel", 0.015, 1.0, (0, 0, 2.65), seg=5)          # lightning rod
    kit.sphere("OpsField_PaintRed", 0.09, (0, 0, 3.7), seg=10, rings=6)  # beacon
    # 1.0 m ivory dish on the -X side of the pole, facing out
    kit.dish((-0.12, 0, 0.0), 1.0, rz=90, elev=8, mount_h=0.0, pedestal=False, feed="offset")
# DF ring below the head
with kit.group((mx, my, HZ - 1.2)):
    kit.lathe("OpsField_Steel", [(0.75, -0.02), (0.78, 0.0), (0.75, 0.02)], seg=24)
    for k in range(8):
        a = 2 * math.pi * k / 8
        p = V(math.cos(a) * 0.76, math.sin(a) * 0.76, 0)
        kit.beam("OpsField_Steel", (0, 0, 0), p, 0.03)
        kit.cyl("OpsField_Ivory", 0.025, 0.9, p - V(0, 0, 0.45), seg=6)
# work lamp on the mast
with kit.group((mx, my, 6.2), rz=200):
    kit.beam("OpsField_Dark", (0, 0, 0), (0, 0.45, 0), 0.05)
    kit.box("OpsField_PaintGrey", (0.35, 0.2, 0.25), (0, 0.5, -0.12), rx=-30, bevel=0.02)
    kit.box("OpsField_Lamp", (0.3, 0.02, 0.2), (0, 0.61, -0.12), rx=-30, bevel=0)
# feeder cable down the mast
kit.pipe("OpsField_Dark", [(mx + 0.14, my, HZ), (mx + 0.14, my, 1.2), (mx + 0.14, YR - 0.05, ZR - 0.4)], 0.025, 6)

# --- guys ----------------------------------------------------------------------------------------------------------
STAKES = [(-6.3, -3.2), (-4.4, -10.0), (4.4, -9.6), (4.8, 1.4)]
for sx_, sy_ in STAKES:
    g = V(sx_, sy_, 0)
    kit.cyl("OpsField_Steel", 0.03, 0.45, g, seg=6)
    kit.quad("OpsField_Caution", [g + V(0, 0, 0.3), g + V(0.25, 0, 0.3), g + V(0.25, 0, 0.42), g + V(0, 0, 0.42)])
    for z in (8.3, 12.9):
        kit.beam("OpsField_Steel", (mx, my, z), g + V(0, 0, 0.42), 0.016, seg=4)

# --- generator trailer -----------------------------------------------------------------------------------------------
TR = (2.7, -7.5, 0)
with kit.group(TR, rz=-12):
    kit.box("OpsField_Dark", (1.5, 2.9, 0.12), (0, 0, 0.55), bevel=0.01)
    for s in (-1, 1):
        kit.wheel((s * 0.95, -0.1, 0.4), 0.4, 0.26, side=s)
        kit.box("OpsField_Olive", (0.36, 1.0, 0.04), (s * 0.95, -0.1, 0.88), bevel=0.01)
        kit.beam("OpsField_Dark", (s * 0.7, 1.45, 0.6), (0, 2.6, 0.5), 0.08)  # A-frame drawbar
        kit.beam("OpsField_Steel", (s * 0.6, -1.4, 0.55), (s * 0.6, -1.4, 0.0), 0.06)  # rear stands
    kit.beam("OpsField_Dark", (-0.75, -0.1, 0.4), (0.75, -0.1, 0.4), 0.08, seg=8)
    kit.cyl("OpsField_Steel", 0.05, 0.5, (0, 2.6, 0.0), seg=8)       # jockey stand
    kit.cyl("OpsField_Dark", 0.08, 0.08, (0, 2.7, 0.45), axis="Y", seg=10)  # hitch eye
    kit.genset((0, -0.1, 0.67), rz=90, size=(2.4, 1.25, 1.3))
    for k in range(2):
        kit.box("OpsField_Olive", (0.17, 0.35, 0.47), (-0.5 + k * 0.22, 1.25, 0.67), bevel=0.02)
# ground power cable: genset -> along the ground -> shelter entry panel
gp = place(TR, -12) @ V(0.7, 0.4, 0.9)
kit.pipe("OpsField_Dark", [gp, (gp.x + 0.15, gp.y, 0.04), (1.6, -6.0, 0.04), (-0.05, YR - 0.6, 0.04),
                           (-0.05, YR - 0.1, 0.6), (-0.05, YR - 0.08, Z0 + 0.32)], 0.03, 6)

# --- awning + camo net (left side) ----------------------------------------------------------------------------------
AX0, AX1, AY0, AY1 = -SW / 2, -4.4, YR + 0.4, YF - 1.6
for y in (AY0, AY1):
    kit.cyl("OpsField_Dark", 0.04, 2.25, (AX1 + 0.3, y, 0), seg=8)
    kit.beam("OpsField_Sand", (AX1 + 0.3, y, 2.2), (AX1 - 0.6, y, 0.02), 0.012, seg=3)
kit.quad("OpsField_Canvas", [V(AX0, AY0, ZR - 0.2), V(AX0, AY1, ZR - 0.2), V(AX1 + 0.3, AY1, 2.25), V(AX1 + 0.3, AY0, 2.25)])
NX0, NX1 = AX1 - 1.7, -0.25           # net spans from its ground hem over the eave onto the roof (clear of AC + walkway)
NY0, NY1 = AY0 - 0.9, AY1 + 0.9        # runs past the awning ends, where it drapes down to the ground
bumps = [(rng.uniform(NX0, NX1), rng.uniform(NY0, NY1), rng.uniform(-0.22, 0.22)) for _ in range(30)]
XP = AX1 + 0.3                         # awning pole line


def smooth(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3 - 2 * t)


def net_z(x, y):
    lump = sum(b * math.exp(-((x - bx) ** 2 + (y - by) ** 2) / 0.25) for bx, by, b in bumps)
    if x >= AX0 - 0.02:  # lying on the roof
        return ZR + 0.12 + max(0.0, lump) + 0.04 * math.sin(y * 5.0)
    hem = 1.35 + 0.3 * math.sin(y * 1.5 + 1.3) + 0.15 * math.sin(y * 3.8)  # irregular drop at the outer edge
    over = AY0 - 0.1 <= y <= AY1 + 0.1
    if x > XP:  # over the awning, sagging between the eave and the pole line, never through the canvas
        t = (x - XP) / (AX0 - XP)
        sagv = 0.25 * math.sin(math.pi * t) * (0.6 + 0.4 * math.sin(y * 1.6) ** 2)
        z = 2.3 + t * (ZR + 0.05 - 2.3) - sagv + lump * 0.6
        if over:
            z = max(z, 2.25 + t * (ZR - 0.2 - 2.25) + 0.08)
    else:
        z = 2.3 * max(0.0, 1 - (XP - x) / hem) ** 1.4 + lump * 0.6
    # past the awning ends the net slopes to the ground (kept up next to the wall so it does not cut the body)
    ey = smooth((min(y - NY0, NY1 - y) - 0.2) / 0.7)
    wall = smooth((x - (AX0 - 0.6)) / 0.5)
    return max(0.04, z * max(ey, wall, 0.0) + 0.04)


def camo_field(x, y):
    """Blotch field in metres (~1-1.5 m patches) for the three net colours."""
    return (math.sin(x * 2.1 + 2 * math.sin(y * 1.2)) + math.sin(y * 1.8 + 1.7 * math.sin(x * 1.5))
            + 0.6 * math.sin((x + y) * 3.1 + 0.7))


def net_outline(x, y):
    """>= 0 inside the net: rounded rectangle with a wavy hem; the roof part also stays clear of the rear floodlights."""
    cx, cy, hx, hy, r = (NX0 + NX1) / 2, (NY0 + NY1) / 2, (NX1 - NX0) / 2, (NY1 - NY0) / 2, 1.2
    qx, qy = abs(x - cx) - (hx - r), abs(y - cy) - (hy - r)
    d = math.hypot(max(qx, 0), max(qy, 0)) + min(max(qx, qy), 0) - r
    m = -d - (0.18 + 0.1 * math.sin(x * 4.3 + y * 2.9) + 0.06 * math.sin(y * 9.1 - x * 3.0))
    if x > AX0 - 0.15:
        m = min(m, y - (YR + 0.55) - 0.08 * math.sin(x * 7.0))
    return m


def clip(poly, k, t, above):
    """Sutherland-Hodgman clip of a polygon [(P, vals)] to vals[k] >= t (above) or < t, interpolating P and vals."""
    out = []
    for i in range(len(poly)):
        (a, fa), (b, fb) = poly[i], poly[(i + 1) % len(poly)]
        ina, inb = (fa[k] >= t) == above, (fb[k] >= t) == above
        if ina:
            out.append((a, fa))
        if ina != inb:
            s = (t - fa[k]) / (fb[k] - fa[k])
            out.append((a.lerp(b, s), tuple(p + (q - p) * s for p, q in zip(fa, fb))))
    return out


def camo_net_sheet(nx, ny):
    """Draped net with smooth-edged camo blotches: each grid triangle is clipped by the outline and by the blotch
    contours, so colour boundaries and the hem follow curves instead of cell stair-steps."""
    pts = {}
    for j in range(ny + 1):
        for i in range(nx + 1):
            x, y = NX0 + (NX1 - NX0) * i / nx, NY0 + (NY1 - NY0) * j / ny
            pts[i, j] = (V(x, y, net_z(x, y)), (camo_field(x, y), net_outline(x, y)))
    made = {m: [] for m in ("OpsField_Olive", "OpsField_CanvasDark", "OpsField_Sand")}

    def emit(m, poly):
        if len(poly) >= 3:
            bm = kit.bm(m)
            vs = [bm.verts.new(kit.frame @ p) for p, _ in poly]
            bm.faces.new(vs)
            made[m].extend(vs)
    for j in range(ny):
        for i in range(nx):
            a, b, c, d = pts[i, j], pts[i + 1, j], pts[i + 1, j + 1], pts[i, j + 1]
            for tri in ((a, b, c), (a, c, d)):
                tri = clip(list(tri), 1, 0.0, True)
                if len(tri) < 3:
                    continue
                emit("OpsField_CanvasDark", clip(tri, 0, 0.7, True))
                rest = clip(tri, 0, 0.7, False)
                emit("OpsField_Sand", clip(rest, 0, -1.3, False))
                emit("OpsField_Olive", clip(rest, 0, -1.3, True))
    for m, vs in made.items():
        if vs:
            kit._finish_part(kit.bm(m), vs, two_sided=True, recalc=False)


camo_net_sheet(60, 62)
kit.box("OpsField_PaintTan", (0.8, 1.6, 0.05), (-2.7, SY - 0.4, 0.72), bevel=0.01)  # field table
for sx in (-1, 1):
    for sy in (-1, 1):
        kit.beam("OpsField_Steel", (-2.7 + sx * 0.35, SY - 0.4 + sy * 0.7, 0), (-2.7 + sx * 0.35, SY - 0.4 + sy * 0.7, 0.72), 0.03)
kit.crates((-3.2, YR + 0.9, 0), rz=90, n=3)
for dx, dy in ((-4.55, 1.55), (-3.98, 1.82), (-4.42, 2.15)):  # fuel drums in a loose cluster, one tipped over
    kit.cyl("OpsField_Olive", 0.29, 0.88, (dx, dy, 0), seg=18)
    kit.cyl("OpsField_Dark", 0.03, 0.02, (dx + 0.15, dy, 0.88), seg=6)
kit.cyl("OpsField_Olive", 0.29, 0.88, (-3.3, 2.5, 0.29), axis="X", rz=-25, seg=14)
with kit.group((-3.3, 2.5, 0.29), rz=-25):
    kit.box("OpsField_PaintTan", (0.12, 0.5, 0.08), (0.2, 0, -0.29), bevel=0.01)  # chock under the tipped drum
    kit.box("OpsField_PaintTan", (0.12, 0.5, 0.08), (0.68, 0, -0.29), bevel=0.01)

# --- right side: field DF tripod with its own cable run, jerry-can rack, crates ------------------------------------
TP = V(3.7, -1.6, 0)
for k in range(3):
    a = 2 * math.pi * k / 3 + 0.3
    kit.beam("OpsField_Dark", TP + V(math.cos(a) * 0.75, math.sin(a) * 0.75, 0), TP + V(0, 0, 1.3), 0.04, seg=5)
kit.cyl("OpsField_Olive", 0.04, 3.2, TP + V(0, 0, 1.2), seg=8)
with kit.group(TP + V(0, 0, 4.2), rz=35):  # 5-element yagi on a short boom
    kit.beam("OpsField_Steel", (0, -0.9, 0), (0, 0.9, 0), 0.04)
    for i in range(5):
        L = 1.05 * (0.9 ** i)
        kit.beam("OpsField_Steel", (-L / 2, -0.8 + i * 0.38, 0), (L / 2, -0.8 + i * 0.38, 0), 0.025, seg=4)
    kit.box("OpsField_Dark", (0.1, 0.12, 0.12), (0, 0, -0.06), bevel=0.01)
kit.pipe("OpsField_Dark", [TP + V(0.05, 0, 4.1), TP + V(0.05, 0, 0.9), TP + V(-0.3, 0.1, 0.03),
                           (SW / 2 + 0.4, -1.4, 0.03), (SW / 2 + 0.06, -1.4, 0.4), (SW / 2 + 0.06, -1.4, Z0 + 0.35)], 0.022, 5)
kit.box("OpsField_Steel", (0.05, 0.3, 0.25), (SW / 2 + 0.02, -1.4, Z0 + 0.25), bevel=0.01)  # cable gland plate
with kit.group((3.3, 2.6, 0), rz=12):  # jerry-can rack and crates by the cab, right side
    kit.box("OpsField_Dark", (1.3, 0.5, 0.05), (0, 0, 0), bevel=0.005)
    for k in range(5):
        kit.box("OpsField_Olive", (0.17, 0.35, 0.47), (-0.48 + k * 0.24, 0, 0.05), rz=rng.uniform(-6, 6), bevel=0.02)
    kit.crates((0.2, -1.2, 0), rz=-8, n=2, seed=9)
for k in range(2):  # folding stools at the table
    kit.box("OpsField_Dark", (0.4, 0.4, 0.04), (-2.0, SY - 0.9 + k * 0.9, 0.42), bevel=0.005)
    for d in (-0.15, 0.15):
        kit.beam("OpsField_Steel", (-2.0 + d, SY - 1.05 + k * 0.9, 0), (-2.0 - d, SY - 0.75 + k * 0.9, 0.42), 0.025)
# cable reel on a stand at the rear-left, its cable into the entry panel
with kit.group((-2.5, YR - 1.3, 0), rz=10):
    for x in (-0.3, 0.3):
        kit.beam("OpsField_Steel", (x, -0.3, 0), (x, 0, 0.55), 0.04)
        kit.beam("OpsField_Steel", (x, 0.3, 0), (x, 0, 0.55), 0.04)
    kit.lathe("OpsField_Dark", [(0.18, -0.28), (0.45, -0.28), (0.45, -0.24), (0.32, -0.24), (0.32, 0.24), (0.45, 0.24),
                                 (0.45, 0.28), (0.18, 0.28)], (0, 0, 0.55), seg=20, axis="X")
kit.pipe("OpsField_Dark", [(-2.4, YR - 1.0, 0.3), (-2.3, YR - 0.8, 0.04), (-0.5, YR - 0.45, 0.04), (-0.2, YR - 0.1, 0.5),
                           (-0.2, YR - 0.08, Z0 + 0.32)], 0.025, 6)
# earthing rod + strap, fire extinguisher by the steps
kit.cyl("OpsField_Steel", 0.02, 0.5, (1.55, YR - 0.6, 0), seg=6)
kit.pipe("OpsField_Steel", [(1.55, YR - 0.6, 0.45), (1.3, YR - 0.2, 0.3), (1.15, YR - 0.03, Z0 + 0.1)], 0.012, 4, joints=False)
kit.cyl("OpsField_PaintRed", 0.09, 0.55, (1.25, YR - 0.85, 0), seg=10)
kit.cyl("OpsField_Dark", 0.03, 0.1, (1.25, YR - 0.85, 0.55), seg=6)

kit.finish()
