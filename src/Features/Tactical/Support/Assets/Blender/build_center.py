import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from opskit import *  # noqa: E401,E702,F403
"""OPS compound "center": hardened cyber data centre (Cyber:Center:). Native unit hidden at the origin.

Parts list (metres, +Y forward/north, +Z up, pad 28 x 28 centred on the origin):
  SITE      gravel pad 28x28 + sunk earth rim; concrete access road from the south gate to the hall door and the
            generator yard; concrete aprons round the hall; painted parking bay.
  PERIMETER chain-link fence at +-13.2 with outrigger arms, 3 barbed strands and a razor coil; double gate on the
            south side (x = -6); guard booth (glazed band, flat overhanging roof, AC, door, steps); barrier arm on a
            pedestal; caution bollards at the gate and in front of the hall door; warning sign.
  HALL      15 x 9 x 4.5 single-storey modular data hall at (-3, 2.5): concrete plinth, corrugated insulated wall panels,
            steel pilasters, parapet with coping, pale membrane roof; 8 roof chillers (2 clusters of 2x2) on steel
            dunnage with twin fans; roof hatch with guard rail; exterior caged ladder (west end) from ground to parapet;
            personnel door with canopy + steps (south); double loading door with dock, ramp and rails (south-east);
            louvred intakes (north, west, east); downpipes; wall lamps, CCTV heads, extinguisher cabinets; roof
            chilled-water headers, cable tray, exhaust stubs, GPS pucks, walkway pads, lightning rods.
  ANNEX     two ISO network/UPS containers (rotated, door ends south) on concrete sleepers east of the hall, each with a
            wall AC unit on a bracket and a roof cable hood; steel sun-shade canopy (corrugated) over both with whips;
            cable tray hall -> containers on low stands and between the container roofs.
  POWER     generator yard SE behind a T-wall blast wall: 2 large gensets on pads, bulk fuel tank in a concrete bund,
            pad-mounted transformer with radiator fins and bushings, caution bollards; cable trays to the hall.
  COMMS     self-supporting lattice mast NW (16 m) with 2 dishes, whips, beacon; 3 m ivory satcom dish NE on a pad.
  NORTH     vertical fire-water tank with ladder + red fire-pump skid piped to the hall; tan UPS/battery shelter
            (kit.shelter) with a tray to the hall; pallet stack, drums; CCTV poles at three corners.
  LIGHTING  light poles at the corners and the gate; wall lamps over doors.
  VEHICLE   two light 4x4s in a striped parking bay by the gate (pass 2 replaced a 6x6 truck: ~11k tris, off spec).
Pass 4 (critic): annex shade -> open dark slats; mast -> tapered self-supporting 3-leg tower with top platform and
  dishes on clamped standoff pipes; gen yard re-laid (bund off the fence, bollards at the transformer, SW wall return);
  hall walls -> per-bay concrete kick panel + corrugated panels, louvres centred in bays; west external stair replaces
  the caged ladder; fire pipe on supports with flanges; aprons/road no longer overlap; road runs down the rim;
  lighter chain-link + coil to pay for it.
"""

kit = Kit("center", budget=70000, footprint=(28.0, 28.0))
k = kit

HX, HY = -3.0, 2.5            # hall centre
HL, HW = 15.0, 9.0            # hall length (x) and width (y)
PL = 0.5                      # plinth height
WH = 3.6                      # wall height above plinth
ROOF = PL + WH                # roof deck level
F = 13.2                      # fence half size
GATE_X, GATE_W = -6.0, 4.6


# --- helpers ----------------------------------------------------------------------------------------------------------
def wall_stair(xc, y_bot, top, xwall, w=1.0, going=0.25, rise_max=0.21):
    """External steel stair rising +Y along a wall on its -X side, top landing against the wall, step-over stile."""
    S = "OpsField_Steel"
    n = math.ceil(top / rise_max)
    rise = top / n
    y_top = y_bot + n * going
    for i in range(n):
        k.box(S, (w, going + 0.02, 0.04), (xc, y_bot + (i + 0.5) * going, (i + 1) * rise - 0.04), bevel=0)
    for s in (-1, 1):
        k.beam(S, (xc + s * (w / 2 + 0.03), y_bot - 0.05, 0), (xc + s * (w / 2 + 0.03), y_top, top), 0.06, 0.25)
    # landing reaching the wall, posts, mid-run supports
    lx0, lx1, ly1 = xc - w / 2 - 0.1, xwall - 0.02, y_top + 1.2
    k.box(S, (lx1 - lx0, ly1 - y_top, 0.1), ((lx0 + lx1) / 2, (y_top + ly1) / 2, top - 0.1), bevel=0.01)
    for px in (lx0 + 0.05, lx1 - 0.35):
        for py in (y_top + 0.05, ly1 - 0.05):
            k.beam(S, (px, py, 0), (px, py, top - 0.1), 0.08)
            k.box("OpsField_Concrete", (0.3, 0.3, 0.1), (px, py, 0), bevel=0.01)
    ym = y_bot + n * going * 0.5
    for s in (-1, 1):
        k.beam(S, (xc + s * (w / 2 + 0.03), ym, 0), (xc + s * (w / 2 + 0.03), ym, top * 0.5 - 0.1), 0.07)
    k.box("OpsField_Concrete", (w + 0.5, 0.4, 0.1), (xc, ym, 0), bevel=0.01)
    # handrails: both sides of the flight, round the open landing edges
    for s in (-1, 1):
        x = xc + s * (w / 2 + 0.03)
        k.pipe("OpsField_Caution" if s < 0 else S, [(x, y_bot, 0.95), (x, y_top, top + 0.95)], 0.025, 6, joints=False)
        k.beam(S, (x, y_bot, 0.12), (x, y_bot, 0.95), 0.04)
    k.pipe("OpsField_Caution", [(lx0 + 0.03, y_top, top + 0.95), (lx0 + 0.03, ly1 - 0.03, top + 0.95),
                                (lx1, ly1 - 0.03, top + 0.95)], 0.025, 6)
    for p in ((lx0 + 0.03, y_top), (lx0 + 0.03, ly1 - 0.03), ((lx0 + lx1) / 2, ly1 - 0.03)):
        k.beam(S, (p[0], p[1], top), (p[0], p[1], top + 0.95), 0.04)
    # step-over stile on the landing against the parapet
    k.box(S, (0.3, 0.8, 0.3), (lx1 - 0.15, (y_top + ly1) / 2, top), bevel=0.01)


def tower(at, h, wb, wt, bays=9):
    """Self-supporting tapered 3-leg lattice tower on piers, X-braced faces, top platform with rail.
    Returns leg(i, z) -> world point, for mounting kit to the legs."""
    S = "OpsField_Steel"
    ox, oy = at[0], at[1]
    z0 = 0.4

    def leg(i, z):
        r = (wb + (wt - wb) * (z / h)) / math.sqrt(3)
        a = math.radians(90 + 120 * (i % 3))
        return V(ox + r * math.cos(a), oy + r * math.sin(a), z)

    k.box("OpsField_Concrete", (wb + 0.9, wb + 0.9, 0.06), (ox, oy, 0), bevel=0.02)   # gravel-stop slab
    for i in range(3):
        p = leg(i, 0)
        k.box("OpsField_Concrete", (0.75, 0.75, z0), (p.x, p.y, 0), bevel=0.03)
        k.beam(S, leg(i, z0), leg(i, h), 0.1, seg=6)
    lv = [z0 + (h - z0) * (j / bays) ** 0.92 for j in range(bays + 1)]  # bays shorten slightly toward the top
    for j in range(bays):
        za, zb = lv[j], lv[j + 1]
        for i in range(3):
            a0, b0, a1, b1 = leg(i, za), leg(i + 1, za), leg(i, zb), leg(i + 1, zb)
            k.beam(S, a0, b1, 0.045)
            k.beam(S, b0, a1, 0.045)
            k.beam(S, a1, b1, 0.055)
    # top platform (grating) + rail
    tri = [leg(i, h - 0.6) for i in range(3)]
    out = [(ox + (p.x - ox) * 1.9, oy + (p.y - oy) * 1.9) for p in tri]
    k.prism("OpsField_Dark", out, 0.06, (0, 0, h - 0.66))
    for i in range(3):
        a, b = out[i], out[(i + 1) % 3]
        k.beam(S, (a[0], a[1], h - 0.6), (a[0], a[1], h + 0.45), 0.04)
        k.beam(S, (a[0], a[1], h + 0.45), (b[0], b[1], h + 0.45), 0.035, seg=5)
        k.beam(S, (a[0], a[1], h - 0.6), tri[i], 0.05)   # platform bracket to the leg
    k.cyl(S, 0.05, 1.6, (ox, oy, h), seg=8)          # beacon pole
    k.sphere("OpsField_PaintRed", 0.13, (ox, oy, h + 1.68), seg=10, rings=6)
    k.cyl(S, 0.012, 1.2, (ox, oy, h + 1.8), seg=4)    # lightning rod
    return leg


def face_dish(leg, face, z, diameter, elev=6.0, standoff=0.18):
    """Dish on a vertical standoff pipe clamped to the two legs of `face` (legs face, face+1); faces outward."""
    S = "OpsField_Steel"
    a, b = leg(face, z), leg(face + 1, z)
    mid = (a + b) / 2
    c = V(leg(0, z).x + leg(1, z).x + leg(2, z).x, leg(0, z).y + leg(1, z).y + leg(2, z).y, 0) / 3
    n = V(mid.x - c.x, mid.y - c.y, 0).normalized()
    p = mid + n * standoff
    k.cyl(S, 0.055, 1.9, (p.x, p.y, z - 0.95), seg=8)
    for dz in (-0.7, 0.7):
        q = V(p.x, p.y, z + dz)
        k.beam(S, q, leg(face, z + dz), 0.05)
        k.beam(S, q, leg(face + 1, z + dz), 0.05)
    R = diameter / 2
    v = p + n * 0.5
    k.beam(S, V(p.x, p.y, z), V(p.x, p.y, z) + n * 0.12, 0.12)   # clamp plate to the hub
    k.dish((v.x, v.y, z), diameter, rz=math.degrees(math.atan2(-n.x, n.y)), elev=elev, mount_h=-R * 0.45,
           pedestal=False, feed="offset")


def chiller(at, rz=0.0):
    """Air-cooled chiller/condenser: dunnage feet, grey casing with V-coil louvred sides, 2 fans with guards on top."""
    sx, sy, sz = 2.3, 1.2, 1.15
    with k.group(at, rz):
        for x in (-sx / 2 + 0.2, sx / 2 - 0.2):
            k.box("OpsField_Steel", (0.12, sy + 0.3, 0.22), (x, 0, 0), bevel=0.01)
        k.box("OpsField_PaintGrey", (sx, sy, sz), (0, 0, 0.22), bevel=0.03, seg=1)
        for s in (-1, 1):  # coil grilles on both long sides
            k.box("OpsField_Dark", (sx - 0.25, 0.03, sz - 0.35), (0, s * (sy / 2 + 0.005), 0.4), bevel=0)
            for i in range(6):
                k.box("OpsField_Steel", (0.03, 0.04, sz - 0.35), (-sx / 2 + 0.3 + i * (sx - 0.6) / 5, s * (sy / 2 + 0.01), 0.4), bevel=0)
        top = 0.22 + sz
        for fx in (-sx / 4, sx / 4):
            k.cyl("OpsField_PaintGrey", 0.46, 0.12, (fx, 0, top), seg=18)       # fan shroud
            k.cyl("OpsField_Dark", 0.42, 0.125, (fx, 0, top + 0.005), seg=18)
            for rr in (0.15, 0.3, 0.44):
                k.lathe("OpsField_Steel", [(rr, top + 0.13), (rr + 0.015, top + 0.13)], seg=18)
            k.box("OpsField_Steel", (0.9, 0.025, 0.02), (fx, 0, top + 0.12), bevel=0)
            k.box("OpsField_Steel", (0.025, 0.9, 0.02), (fx, 0, top + 0.12), bevel=0)
        k.box("OpsField_Ivory", (0.35, 0.03, 0.25), (sx / 2 - 0.3, -sy / 2 - 0.01, 0.6), bevel=0)  # control panel
        k.pipe("OpsField_Steel", [(-sx / 2 - 0.05, 0.25, 0.5), (-sx / 2 - 0.25, 0.25, 0.5), (-sx / 2 - 0.25, 0.25, -0.05)], 0.05, 8)
        k.pipe("OpsField_Steel", [(-sx / 2 - 0.05, -0.25, 0.5), (-sx / 2 - 0.25, -0.25, 0.5), (-sx / 2 - 0.25, -0.25, -0.05)], 0.05, 8)


def t_wall(at, rz=0.0, n=6, h=1.9, seg_w=1.25):
    """Row of precast T-wall sections (stem + footing), small gaps, lifting loops."""
    with k.group(at, rz):
        for i in range(n):
            x = (i - (n - 1) / 2) * seg_w
            k.box("OpsField_Concrete", (seg_w - 0.06, 1.0, 0.3), (x, 0.2, 0), bevel=0.03)
            k.prism("OpsField_Concrete", [(-(seg_w - 0.06) / 2, -0.18), ((seg_w - 0.06) / 2, -0.18),
                                          ((seg_w - 0.06) / 2, 0.12), (-(seg_w - 0.06) / 2, 0.12)], h - 0.3,
                    (x, 0, 0.3), bevel=0.02)
            k.cyl("OpsField_Steel", 0.05, 0.08, (x, -0.03, h), seg=6)


def transformer(at, rz=0.0):
    with k.group(at, rz):
        k.box("OpsField_Concrete", (3.0, 2.4, 0.25), (0, 0, 0), bevel=0.03)
        k.box("OpsField_PaintGrey", (1.6, 1.1, 1.6), (0, 0, 0.25), bevel=0.03)
        for s in (-1, 1):  # radiator fin banks
            for i in range(7):
                k.box("OpsField_PaintGrey", (0.04, 0.35, 1.3), (-0.6 + i * 0.2, s * 0.73, 0.35), bevel=0)
            k.beam("OpsField_PaintGrey", (-0.7, s * 0.73, 1.68), (0.7, s * 0.73, 1.68), 0.08)
        k.box("OpsField_PaintGrey", (0.7, 0.4, 0.9), (0.95, 0, 0.35), bevel=0.02)  # LV cable box
        k.cyl("OpsField_PaintGrey", 0.25, 0.45, (-0.45, 0, 1.85), seg=12)        # conservator
        for i in range(3):  # HV bushings
            p = (-0.1 + i * 0.32, -0.25, 1.85)
            k.lathe("OpsField_Ivory", [(0.09, 0), (0.12, 0.08), (0.07, 0.12), (0.11, 0.2), (0.06, 0.24), (0.1, 0.32),
                                       (0.04, 0.38), (0.0, 0.42)], p, seg=10)
        k.box("OpsField_Caution", (0.3, 0.02, 0.2), (0, -0.56, 1.2), bevel=0)


def guard_booth(at, rz=0.0):
    with k.group(at, rz):
        k.box("OpsField_Concrete", (2.6, 2.6, 0.2), (0, 0, 0), bevel=0.03)
        k.box("OpsField_PaintTan", (2.2, 2.2, 1.0), (0, 0, 0.2), bevel=0.02)
        k.box("OpsField_Glass", (2.16, 2.16, 0.9), (0, 0, 1.2), bevel=0.0)
        for sx in (-1, 1):
            for sy in (-1, 1):
                k.box("OpsField_PaintTan", (0.12, 0.12, 0.9), (sx * 1.04, sy * 1.04, 1.2), bevel=0.01)
        k.box("OpsField_PaintTan", (2.2, 2.2, 0.35), (0, 0, 2.1), bevel=0.02)
        k.box("OpsField_PaintGrey", (2.8, 2.8, 0.12), (0, 0, 2.45), bevel=0.02)  # overhanging roof
        k.box("OpsField_PaintTan", (0.9, 0.04, 2.0), (0.4, 1.12, 0.2), bevel=0.01)  # door (faces +y local)
        k.ac_unit((-0.6, 0.6, 2.57), size=(0.7, 0.5, 0.4))
        k.whip((0.9, -0.9, 2.57), 2.2)
        k.cyl("OpsField_Lamp", 0.1, 0.12, (1.25, 1.25, 2.33), seg=8)


def barrier(at, length, rz=0.0):
    """Boom barrier: pedestal cabinet, striped arm along local +X, rest post at the far end."""
    with k.group(at, rz):
        k.box("OpsField_Concrete", (0.8, 0.8, 0.15), (0, 0, 0), bevel=0.02)
        k.box("OpsField_Ivory", (0.45, 0.4, 1.05), (0, 0, 0.15), bevel=0.03)
        k.cyl("OpsField_Dark", 0.08, 0.12, (0.23, 0, 0.95), axis="X", seg=10)
        n = 8
        for i in range(n):
            mat = "OpsField_PaintRed" if i % 2 else "OpsField_Ivory"
            x0 = 0.3 + i * (length - 0.3) / n
            k.box(mat, ((length - 0.3) / n, 0.09, 0.09), (x0 + (length - 0.3) / n / 2, 0, 0.92), bevel=0.01)
        k.cyl("OpsField_Steel", 0.05, 0.85, (length, 0, 0), seg=8)
        k.box("OpsField_Steel", (0.15, 0.15, 0.08), (length, 0, 0.85), bevel=0)


def road(pts, w=4.0, slab=4.0):
    """Concrete road as jointed slabs following a polyline (sits on the gravel pad)."""
    for a, b in zip(pts, pts[1:]):
        a, b = V(a[0], a[1], 0), V(b[0], b[1], 0)
        d = b - a
        L = d.length
        ang = math.degrees(math.atan2(d.y, d.x))
        n = max(1, round(L / slab))
        for i in range(n):
            c = a + d * ((i + 0.5) / n)
            k.box("OpsField_Concrete", (L / n - 0.04, w, 0.08), (c.x, c.y, 0.0), rz=ang, bevel=0.015)


def barbed_fence(pts, gate_seg, gate_t, gate_w, h=2.4):
    """kit.fence frame only (posts, rails, gate frames); own coarser chain-link (0.34 m pitch, invisible from the air
    either way), outriggers, 3 strands and a light coil. Pass 4 cut ~4k tris here."""
    S = "OpsField_Steel"
    k.fence(pts, height=h, gate=(gate_seg, gate_t, gate_w), wire=False, razor=False)
    pp = [V(p[0], p[1], 0) for p in pts] + [V(pts[0][0], pts[0][1], 0)]
    for si, (a, b) in enumerate(zip(pp, pp[1:])):
        d = b - a
        L = d.length
        dirv = d.normalized()
        side = V(dirv.y, -dirv.x, 0)  # outward for a CCW polygon
        spans = [(0.0, L)]
        if si == gate_seg:
            gc = gate_t * L
            spans = [(0.0, gc - gate_w / 2), (gc + gate_w / 2, L)]
            # mesh on the two gate leaves, same leaf geometry as kit.fence
            for g, s in ((a + dirv * (gc - gate_w / 2), 1), (a + dirv * (gc + gate_w / 2), -1)):
                ang = math.atan2(dirv.y, dirv.x) + (math.radians(-25) if s > 0 else 0)
                leafd = V(math.cos(ang), math.sin(ang), 0) * s
                q0 = g + leafd * 0.08
                k._mesh_panel(S, q0 + V(0, 0, 0.15), q0 + leafd * (gate_w / 2 - 0.1) + V(0, 0, 0.15), h - 0.25, pitch=0.34)
        for s0, s1 in spans:
            k._mesh_panel(S, a + dirv * s0 + V(0, 0, 0.08), a + dirv * s1 + V(0, 0, 0.08), h - 0.12, pitch=0.34)
            n = max(1, round((s1 - s0) / 3.0))
            for kk in range(n + 1):
                p = a + dirv * (s0 + (s1 - s0) * kk / n)
                k.beam("OpsField_Steel", p + V(0, 0, h - 0.05), p + V(0, 0, h + 0.45) + side * 0.4, 0.04)
            p0, p1 = a + dirv * s0, a + dirv * s1
            for z, off in ((h + 0.12, 0.1), (h + 0.27, 0.22), (h + 0.42, 0.36)):
                k.beam("OpsField_Steel", p0 + V(0, 0, z) + side * off, p1 + V(0, 0, z) + side * off, 0.008, seg=3)
            # light razor coil resting in the arms
            r, pitch, steps = 0.25, 0.6, 4
            turns = max(1, int((s1 - s0) / pitch))
            c0 = p0 + V(0, 0, h + 0.62) + side * 0.3
            up = V(0, 0, 1)
            cpts = [c0 + dirv * (i / steps * pitch) + side * (r * math.cos(2 * math.pi * i / steps))
                    + up * (r * math.sin(2 * math.pi * i / steps)) for i in range(turns * steps + 1)]
            k.pipe("OpsField_Steel", cpts, 0.007, 3, joints=False)


def suv(at, rz=0.0, mat="OpsField_Olive"):
    """Light 4x4 utility vehicle, front +Y."""
    with k.group(at, rz):
        k.box(mat, (1.9, 4.6, 0.75), (0, 0, 0.45), bevel=0.08, seg=2)
        k.box(mat, (1.8, 2.7, 0.7), (0, -0.5, 1.2), bevel=0.06, seg=1)
        k.box("OpsField_Glass", (1.82, 2.4, 0.42), (0, -0.4, 1.32), bevel=0.0)
        k.box("OpsField_Dark", (1.95, 0.2, 0.3), (0, 2.32, 0.35), bevel=0.03)  # bumper
        for s_ in (-1, 1):  # roof rack rails + stowed kit
            k.box("OpsField_Steel", (0.05, 2.2, 0.06), (s_ * 0.8, -0.6, 1.9), bevel=0)
        k.box(mat, (1.0, 0.8, 0.3), (0, -1.1, 1.9), bevel=0.04)
        for s_ in (-0.65, 0.65):
            k.cyl("OpsField_Lamp", 0.09, 0.04, (s_, 2.29, 0.85), axis="Y", seg=10)
        for y in (1.45, -1.45):
            for s_ in (-1, 1):
                k.cyl("OpsField_Dark", 0.38, 0.28, (s_ * 0.82, y, 0.38), axis="X", rz=0 if s_ > 0 else 180, seg=14)
        k.cyl("OpsField_Dark", 0.36, 0.25, (0, -2.3, 0.95), axis="Y", rz=180, seg=12)  # spare wheel
        k.whip((0.7, -1.6, 1.93), 2.0)


def water_tank(at, r=1.5, h=3.3):
    """Vertical fire-water tank on a ring pad: bands, cone roof, ladder, outlet to a red fire-pump skid."""
    with k.group(at):
        k.cyl("OpsField_Concrete", r + 0.3, 0.25, (0, 0, 0), seg=24, bevel=0.03)
        k.cyl("OpsField_PaintTan", r, h, (0, 0, 0.25), seg=24)
        k.lathe("OpsField_PaintTan", [(r, h + 0.25), (r + 0.04, h + 0.27), (0.25, h + 0.75), (0.0, h + 0.78)], seg=24)
        for z in (1.2, 2.3):
            k.lathe("OpsField_Steel", [(r + 0.02, z - 0.04), (r + 0.02, z + 0.04)], seg=24)
        k.cyl("OpsField_Steel", 0.12, 0.25, (0.6, 0.0, h + 0.5), seg=8)
        for s_ in (-1, 1):
            k.beam("OpsField_Steel", (r + 0.25, s_ * 0.22, 0.25), (r + 0.25, s_ * 0.22, h + 1.0), 0.05)
            k.beam("OpsField_Steel", (r - 0.02, s_ * 0.22, h - 0.3), (r + 0.25, s_ * 0.22, h - 0.3), 0.04)
        z = 0.55
        while z < h + 0.9:
            k.beam("OpsField_Steel", (r + 0.25, -0.22, z), (r + 0.25, 0.22, z), 0.025, seg=4)
            z += 0.3
        k.pipe("OpsField_Steel", [(-r, 0, 0.6), (-r - 0.5, 0, 0.6)], 0.08, 8)   # suction into the skid side
        k.cyl("OpsField_Steel", 0.13, 0.05, (-r - 0.05, 0, 0.6), axis="X", rz=180, seg=10)
        k.box("OpsField_PaintRed", (1.0, 0.7, 0.6), (-r - 1.0, 0, 0.25), bevel=0.03)  # fire pump skid
        k.cyl("OpsField_PaintRed", 0.18, 0.4, (-r - 1.2, 0, 0.85), seg=10)


def cctv(at, h=4.5, rz=0.0):
    with k.group(at, rz):
        k.box("OpsField_Concrete", (0.4, 0.4, 0.2), (0, 0, 0), bevel=0.02)
        k.cyl("OpsField_PaintGrey", 0.06, h, (0, 0, 0.2), seg=8)
        k.beam("OpsField_PaintGrey", (0, 0, h + 0.1), (0, 0.45, h + 0.1), 0.04)
        k.box("OpsField_Ivory", (0.16, 0.4, 0.16), (0, 0.6, h), rx=-15, bevel=0.02)
        k.box("OpsField_Dark", (0.12, 0.03, 0.1), (0, 0.81, h - 0.03), rx=-15, bevel=0)


# --- SITE -------------------------------------------------------------------------------------------------------------
k.ground(28, 28, margin=2.6, corner=2.5)
road([(GATE_X, -14.0), (GATE_X, -3.6)], w=4.2)            # meets the south apron
road([(GATE_X + 2.1, -6.0), (1.8, -6.0)], w=3.2)          # spur to the generator yard / parking
k.quad("OpsField_Concrete", [(GATE_X - 2.1, -14.0, 0.08), (GATE_X + 2.1, -14.0, 0.08),     # road runs down the rim
                             (GATE_X + 2.1, -16.6, -0.36), (GATE_X - 2.1, -16.6, -0.36)])
k.concrete_pad((HL + 2.0, 1.6), (HX, HY - HW / 2 - 0.8, 0), h=0.1)   # apron south of the hall (y -3.6..-2.0)
k.concrete_pad((1.6, HW + 0.8), (HX + HL / 2 + 0.8, HY + 0.4, 0), h=0.1)   # apron east, starts where the south one ends

# --- PERIMETER --------------------------------------------------------------------------------------------------------
fence_pts = [(-F, -F), (F, -F), (F, F), (-F, F)]
barbed_fence(fence_pts, 0, (GATE_X + F) / (2 * F), GATE_W)
guard_booth((GATE_X - 3.6, -11.0, 0), rz=-90)
k.hesco(3.0, h=1.2, at=(GATE_X - 3.6, -8.9, 0))
k.hesco(2.0, h=1.2, at=(GATE_X - 5.6, -10.4, 0), rz=90)
barrier((GATE_X - 2.0, -11.6, 0), 4.0)
k.bollards([(GATE_X - 2.4, -12.6), (GATE_X + 2.4, -12.6), (GATE_X + 2.4, -11.0)])
k.sign((GATE_X + 3.2, -13.9, 0), rz=180, w=1.2, h=0.7)

# --- HALL -------------------------------------------------------------------------------------------------------------
with k.group((HX, HY, 0)):
    k.box("OpsField_Concrete", (HL + 0.5, HW + 0.5, PL), (0, 0, 0), bevel=0.04)
    k.box("OpsField_Dark", (HL - 0.12, HW - 0.12, WH), (0, 0, PL), bevel=0)   # core: reads as panel joints
    # per-bay cladding: precast blast kick panel, flashing strip, corrugated panel; alternate bays stand 2 cm proud
    KICK = 1.1

    def bays(n, span, depth, along_x):
        for i in range(n):
            c = -span / 2 + (i + 0.5) * span / n
            t = 0.06 + (0.02 if i % 2 else 0.0)
            for s in (-1, 1):
                o = s * (depth / 2 - 0.06 + t / 2)
                for mat, z, hh, tt in (("OpsField_Concrete", PL, KICK, t + 0.02), ("OpsField_PaintGrey", PL + KICK, 0.08, t + 0.03),
                                       ("OpsField_Corrugated", PL + KICK + 0.08, WH - KICK - 0.08, t)):
                    oo = o + s * (tt - t) / 2
                    size = (span / n - 0.06, tt, hh) if along_x else (tt, span / n - 0.06, hh)
                    k.box(mat, size, (c, oo, z) if along_x else (oo, c, z), bevel=0)
    bays(6, HL, HW, True)
    bays(3, HW, HL, False)
    # pilasters
    nx = 6
    for i in range(nx + 1):
        x = -HL / 2 + i * HL / nx
        for s in (-1, 1):
            k.box("OpsField_PaintGrey", (0.3, 0.16, WH + 0.6), (x, s * (HW / 2 + 0.05), PL), bevel=0.01)
    for j in range(1, 3):
        y = -HW / 2 + j * HW / 3
        for s in (-1, 1):
            k.box("OpsField_PaintGrey", (0.16, 0.3, WH + 0.6), (s * (HL / 2 + 0.05), y, PL), bevel=0.01)
    # parapet + coping, roof deck
    for s in (-1, 1):
        k.box("OpsField_PaintGrey", (HL + 0.1, 0.22, 0.6), (0, s * (HW / 2 - 0.06), ROOF), bevel=0.01)
        k.box("OpsField_PaintGrey", (0.22, HW - 0.3, 0.6), (s * (HL / 2 - 0.06), 0, ROOF), bevel=0.01)
        k.box("OpsField_Steel", (HL + 0.3, 0.34, 0.06), (0, s * (HW / 2 - 0.06), ROOF + 0.6), bevel=0.01)
        k.box("OpsField_Steel", (0.34, HW + 0.3, 0.06), (s * (HL / 2 - 0.06), 0, ROOF + 0.6), bevel=0.01)
    k.box("OpsField_Ivory", (HL - 0.3, HW - 0.3, 0.08), (0, 0, ROOF), bevel=0.0)
    # chillers: two clusters of 2x2 on dunnage beams
    for cx in (-3.4, 2.9):
        for s in (-1, 1):
            k.box("OpsField_Steel", (5.6, 0.2, 0.25), (cx, s * 1.9, ROOF + 0.08), bevel=0.01)
        for dx in (-1.35, 1.35):
            for dy in (-1.0, 1.0):
                chiller((cx + dx, dy * 0.95 + 0.0, ROOF + 0.33))
    # roof hatch + guard rail
    hx, hy = -6.4, 2.6
    k.box("OpsField_PaintGrey", (1.0, 1.0, 0.4), (hx, hy, ROOF + 0.08), bevel=0.02)
    k.box("OpsField_PaintGrey", (1.1, 1.1, 0.06), (hx, hy, ROOF + 0.48), rx=0, bevel=0.01)
    for px, py in ((-0.7, -0.7), (0.7, -0.7), (0.7, 0.7), (-0.7, 0.7)):
        k.cyl("OpsField_Caution", 0.025, 1.05, (hx + px, hy + py, ROOF + 0.08), seg=6)
    k.pipe("OpsField_Caution", [(hx - 0.7, hy - 0.7, ROOF + 1.1), (hx + 0.7, hy - 0.7, ROOF + 1.1),
                                (hx + 0.7, hy + 0.7, ROOF + 1.1), (hx - 0.7, hy + 0.7, ROOF + 1.1)], 0.025, 6)
    # roof cable tray, exhaust stubs, GPS pucks
    k.cable_tray([(-6.6, -2.8), (5.6, -2.8)], z=ROOF + 0.2, w=0.3)
    for x in (-6.6, -2.2, 5.6):
        k.box("OpsField_Steel", (0.08, 0.3, 0.2), (x, -2.8, ROOF + 0.08), bevel=0)
    for x in (-5.0, -4.2):
        k.cyl("OpsField_Steel", 0.15, 0.9, (x, -3.6, ROOF + 0.08), seg=10)
        k.cyl("OpsField_Steel", 0.2, 0.12, (x, -3.6, ROOF + 0.98), seg=10)
    for x in (-6.8, -6.0):
        k.cyl("OpsField_Steel", 0.02, 0.4, (x, -1.0, ROOF + 0.08), seg=6)
        k.cyl("OpsField_Ivory", 0.07, 0.06, (x, -1.0, ROOF + 0.48), seg=10)
    # south personnel door + canopy + steps
    dx = -2.5
    y0 = -HW / 2
    k.box("OpsField_PaintGrey", (1.3, 0.12, 2.3), (dx, y0 - 0.02, PL), bevel=0.01)
    k.box("OpsField_Dark", (1.0, 0.06, 2.1), (dx, y0 - 0.06, PL), bevel=0.005)
    k.box("OpsField_Steel", (0.15, 0.06, 0.05), (dx + 0.35, y0 - 0.11, PL + 1.0), bevel=0)
    k.box("OpsField_Steel", (2.4, 1.5, 0.12), (dx, y0 - 0.75, PL + 2.55), bevel=0.02)
    for s in (-1, 1):
        k.beam("OpsField_Steel", (dx + s * 1.1, y0 - 1.45, PL + 2.62), (dx + s * 1.1, y0, PL + 3.4), 0.03, seg=5)
    k.cyl("OpsField_Lamp", 0.1, 0.08, (dx, y0 - 0.6, PL + 2.47), seg=10)
    k.steps((dx, y0 - 0.35, 0), 2, w=1.4, top=PL)
    # access control keypad
    k.box("OpsField_Dark", (0.18, 0.05, 0.28), (dx - 0.9, y0 - 0.04, PL + 1.1), bevel=0.01)
    # south double loading door, dock platform + ramp running west along the wall
    k.box("OpsField_PaintGrey", (2.8, 0.12, 3.0), (5.0, y0 - 0.02, PL), bevel=0.01)
    for s in (-1, 1):
        k.box("OpsField_PaintGrey", (1.25, 0.06, 2.8), (5.0 + s * 0.65, y0 - 0.08, PL), bevel=0.005)
    k.box("OpsField_Steel", (0.06, 0.05, 2.6), (5.0, y0 - 0.12, PL + 0.1), bevel=0)
    k.prism("OpsField_Concrete", [(3.7, y0), (6.3, y0), (6.3, y0 - 1.6), (3.7, y0 - 1.6)], PL, (0, 0, 0), bevel=0.02)
    k.prism("OpsField_Concrete", [(1.2, 0), (3.7, 0), (3.7, PL)], 1.6, (0, y0, 0), rx=90)
    k.pipe("OpsField_Caution", [(6.3, y0 - 0.05, PL + 1.0), (6.3, y0 - 1.55, PL + 1.0), (3.7, y0 - 1.55, PL + 1.0),
                                (1.2, y0 - 1.55, 1.0)], 0.03, 6)
    for x, z in ((6.3, PL), (3.7, PL), (1.2, 0.0)):
        k.cyl("OpsField_Caution", 0.03, 1.0, (x, y0 - 1.55, z), seg=6)
    k.cyl("OpsField_Caution", 0.03, 1.0, (6.3, y0 - 0.05, PL), seg=6)
    k.box("OpsField_Steel", (3.2, 1.3, 0.1), (5.0, y0 - 0.65, PL + 3.15), bevel=0.02)  # dock canopy
    for s in (-1, 1):
        k.beam("OpsField_Steel", (5.0 + s * 1.5, y0 - 1.25, PL + 3.2), (5.0 + s * 1.5, y0, PL + 3.6), 0.03, seg=5)
    # east wall: louvre bank + electrical intake panels
    with k.group((HL / 2 + 0.03, 0, 0), rz=-90):   # local x -> hall -y; louvres centred in the bays (y 0, +3)
        k.louvre((0, 0, PL + 2.6), 2.4, 1.4, normal=1, slats=9)
        k.louvre((-3.0, 0, PL + 2.8), 1.2, 1.0, normal=1, slats=6)
    for y in (-3.0, 3.2):
        k.box("OpsField_PaintGrey", (0.3, 0.8, 1.2), (HL / 2 + 0.15, y, PL + 0.5), bevel=0.02)
    # wall lamps, corner CCTV heads, extinguisher cabinets, lightning rods
    for x, y in ((-2.5 - 1.5, -HW / 2 - 0.1), (5.0 + 1.9, -HW / 2 - 0.1), (-HL / 2 + 1.0, HW / 2 + 0.1),
                 (HL / 2 - 1.0, HW / 2 + 0.1)):
        k.box("OpsField_PaintGrey", (0.3, 0.2, 0.18), (x, y, ROOF - 0.5), bevel=0.02)
        k.box("OpsField_Lamp", (0.24, 0.16, 0.02), (x, y, ROOF - 0.52), bevel=0)
    for x, y in ((-HL / 2 - 0.15, -HW / 2 - 0.15), (HL / 2 + 0.15, HW / 2 + 0.15)):
        k.box("OpsField_Ivory", (0.2, 0.2, 0.35), (x, y, ROOF - 0.2), rz=45, bevel=0.02)
    for x in (-6.5, 1.0):
        k.box("OpsField_PaintRed", (0.5, 0.12, 0.7), (x, -HW / 2 - 0.08, PL + 0.8), bevel=0.02)
    for sx in (-1, 1):
        for sy in (-1, 1):
            k.cyl("OpsField_Steel", 0.015, 1.0, (sx * (HL / 2 - 0.1), sy * (HW / 2 - 0.1), ROOF + 0.66), seg=4)
    # roof chilled-water headers along the dunnage, dropping into roof penetrations; walkway pads
    for s in (-1, 1):
        k.pipe("OpsField_Steel", [(-6.4, s * 2.25, ROOF + 0.45), (6.4, s * 2.25, ROOF + 0.45), (6.4, s * 2.25, ROOF + 0.08)],
               0.09, 10)
        k.cyl("OpsField_Steel", 0.18, 0.3, (6.4, s * 2.25, ROOF + 0.08), seg=10)
        for x in (-6.4, -0.3):
            k.box("OpsField_Steel", (0.15, 0.25, 0.37), (x, s * 2.25, ROOF + 0.08), bevel=0)
    for i in range(6):
        k.box("OpsField_Concrete", (0.6, 0.6, 0.05), (-5.4 + i * 0.75, 3.4, ROOF + 0.08), bevel=0.01)
    # north louvred intakes
    for x, w_, h_ in ((-6.25, 1.8, 1.2), (-1.25, 2.0, 1.4), (1.25, 1.2, 1.0), (6.25, 1.8, 1.2)):   # in bays, varied
        k.louvre((x, HW / 2 + 0.05, PL + 2.4), w_, h_, normal=1, slats=max(5, round(h_ * 6.5)))
    # west louvre (north bay, clear of the stair) + downpipes
    with k.group((-HL / 2 - 0.03, 3.3, 0), rz=90):
        k.louvre((0, 0, PL + 2.6), 1.2, 1.0, normal=1, slats=7)
    for x, y in ((-HL / 2 + 0.25, -HW / 2 - 0.12), (HL / 2 - 0.25, -HW / 2 - 0.12), (-HL / 2 + 0.25, HW / 2 + 0.12),
                 (HL / 2 - 0.25, HW / 2 + 0.12)):
        k.pipe("OpsField_PaintGrey", [(x, y * 0.98, ROOF + 0.3), (x, y, ROOF + 0.1), (x, y, 0.15), (x, y - math.copysign(0.25, y), 0.02)], 0.06, 8)
    # external steel stair to the roof, west end (replaces the caged ladder: reads from the air, people-scale)
    wall_stair(-8.4, -3.8, ROOF, -HL / 2 - 0.06)

# --- ANNEX: network / UPS containers ---------------------------------------------------------------------------------
for i, cx in enumerate((7.3, 10.05)):
    for y in (1.2, 5.8):
        k.box("OpsField_Concrete", (2.8, 0.45, 0.25), (cx, y, 0), bevel=0.03)
    k.iso_container((cx, 3.5, 0.25), rz=-90, mat="OpsField_PaintTan" if i else "OpsField_Olive")
    ax = cx + (1.45 if i else -1.45)
    k.ac_unit((ax, 4.6, 1.2), rz=90 if i else -90, size=(0.8, 0.45, 0.6))
    k.box("OpsField_Steel", (0.5, 0.9, 0.05), (ax, 4.6, 1.15), bevel=0)
    for s in (-1, 1):
        k.beam("OpsField_Steel", (ax + (0.25 if i else -0.25), 4.6 + s * 0.4, 1.15), (cx + (1.22 if i else -1.22), 4.6 + s * 0.4, 0.75), 0.04)
    k.box("OpsField_Steel", (0.5, 0.6, 0.25), (cx, 2.2, 2.84), bevel=0.02)  # cable entry hood
# sun-shade canopy over both containers: steel posts + corrugated roof, antennas on top
SX0, SX1, SY0, SY1, SZ = 5.8, 11.6, 0.0, 7.0, 3.5
for x in (SX0, (SX0 + SX1) / 2, SX1):
    for y in (SY0, SY1):
        k.box("OpsField_Concrete", (0.4, 0.4, 0.15), (x, y, 0), bevel=0.02)
        k.box("OpsField_Steel", (0.12, 0.12, SZ - 0.15), (x, y, 0.15), bevel=0.005)
    k.box("OpsField_Steel", (0.12, SY1 - SY0 + 0.12, 0.2), (x, (SY0 + SY1) / 2, SZ - 0.2), bevel=0.005)
for y in (SY0, SY1):
    k.box("OpsField_Steel", (SX1 - SX0 + 0.12, 0.12, 0.2), ((SX0 + SX1) / 2, y, SZ - 0.2), bevel=0.005)
for i in range(7):   # open dark slatted shade (~65 % cover) so the container roofs still read from the air
    k.box("OpsField_Dark", (SX1 - SX0 + 0.8, 0.75, 0.06), ((SX0 + SX1) / 2, SY0 + 0.075 + i * 1.14, SZ), bevel=0.0)
k.whip((SX0 + 0.3, SY1 - 0.3, SZ + 0.06), 2.6)
k.whip((SX1 - 0.3, SY1 - 0.3, SZ + 0.06), 2.0)
k.cable_tray([(7.3, 2.2), (10.05, 2.2)], z=3.04, w=0.25)
k.steps((7.3, 0.2, 0), 1, w=1.0, top=0.25)
k.steps((10.05, 0.2, 0), 1, w=1.0, top=0.25)
# trays: hall -> containers on low stands
for x in (5.0, 5.6):
    k.box("OpsField_Steel", (0.08, 0.08, 1.0), (x, 3.5, 0), bevel=0)
k.cable_tray([(HX + HL / 2 + 0.1, 3.5), (6.1, 3.5)], z=1.0, w=0.35)

# --- POWER: generator yard behind T-walls -------------------------------------------------------------------------------
# yard slab x 3.3..12.4, y -12.7..-5.1 (clear of the T-wall footings); transformer W, gensets E, bund S
k.concrete_pad((9.1, 7.6), (7.85, -8.9, 0), h=0.12)
t_wall((7.4, -4.4, 0), rz=180, n=7)
t_wall((2.6, -7.0, 0), rz=-90, n=4)
t_wall((2.6, -11.8, 0), rz=-90, n=2)       # SW return: yard enclosed, 1 m personnel gap at y -10
for gy in (-6.4, -8.9):
    k.concrete_pad((5.2, 2.2), (9.0, gy, 0.12), h=0.15)
    k.genset((9.0, gy, 0.27), rz=0, size=(4.6, 1.8, 2.2))
for y in (-10.5, -12.5):                     # fuel bund walls (tank 0.6 m clear of the walls, bund 0.6 m off the fence)
    k.box("OpsField_Concrete", (6.0, 0.2, 0.5), (7.0, y, 0.12), bevel=0.02)
for x in (4.1, 9.9):
    k.box("OpsField_Concrete", (0.2, 1.8, 0.5), (x, -11.5, 0.12), bevel=0.02)
k.fuel_tank((7.0, -11.5, 0.12), rz=0, length=4.6, r=0.68)
transformer((4.6, -8.0, 0.12), rz=90)
k.bollards([(3.6, -9.8), (6.05, -9.8), (6.05, -6.2), (3.6, -6.2)])   # transformer corners
# genset -> hall ground trays: on the slab, out past the T-wall end, along the apron, into the east intake panel
k.cable_tray([(11.5, -8.9), (12.1, -8.9), (12.1, -5.1)], z=0.12, w=0.4)
k.cable_tray([(11.5, -6.4), (12.1, -6.4)], z=0.12, w=0.4)
k.cable_tray([(12.1, -5.1), (12.1, -3.0), (6.3, -3.0), (6.3, -0.5)], z=0.02, w=0.4)
k.cable_tray([(6.1, -0.5), (4.95, -0.5)], z=0.1, w=0.4)
k.pipe("OpsField_Dark", [(4.85, -0.5, 0.12), (4.85, -0.5, 1.2), (4.76, -0.5, 1.2)], 0.06, 8)

# --- COMMS ------------------------------------------------------------------------------------------------------------
MX, MY = -11.4, 11.0
MH = 16.0
leg = tower((MX, MY, 0), MH, 2.4, 0.9)
face_dish(leg, 1, 11.0, 1.4, elev=6)      # south face (toward the hall / sat)
face_dish(leg, 2, 13.4, 1.0, elev=4)      # north-east face
for i in range(3):                        # whips on the platform corners
    p = leg(i, MH - 0.6)
    q = V(MX + (p.x - MX) * 1.75, MY + (p.y - MY) * 1.75, MH - 0.6)
    k.whip(q, 2.6, r=0.025)
# feeder bundle down the inside of leg 2 to its pier, then a ground tray to a wall entry on the hall's north face
top, bot = leg(2, 13.0), leg(2, 0.4)
k.beam("OpsField_Dark", V(top.x - 0.1, top.y + 0.08, 13.0), V(bot.x - 0.1, bot.y + 0.08, 0.4), 0.07, seg=5)
k.beam("OpsField_Dark", V(bot.x - 0.1, bot.y + 0.08, 0.4), V(bot.x, bot.y - 0.4, 0.05), 0.07, seg=5)
EW = HY + HW / 2                           # hall north wall line
k.cable_tray([(bot.x, bot.y - 0.4), (bot.x, EW + 0.6), (-9.5, EW + 0.6), (-9.5, EW + 0.35)], z=0.02, w=0.3)
k.pipe("OpsField_Dark", [(-9.5, EW + 0.32, 0.1), (-9.5, EW + 0.32, 1.1), (-9.5, EW + 0.03, 1.1)], 0.06, 8)

# --- NORTH STRIP: fire-water tank + pump, UPS/battery shelter, stores, CCTV ------------------------------------------------
water_tank((-4.2, 10.4, 0))
# fire-main from the skid's south face to a flanged wall entry, on two pipe stands
k.pipe("OpsField_PaintRed", [(-6.9, 10.05, 0.6), (-6.9, HY + HW / 2 + 0.06, 0.6)], 0.07, 8)
for y in (10.0, HY + HW / 2 + 0.03):
    k.cyl("OpsField_PaintRed", 0.13, 0.05, (-6.9, y, 0.6), axis="Y", seg=10)
for y in (8.2, 9.2):
    k.box("OpsField_Concrete", (0.3, 0.3, 0.08), (-6.9, y, 0), bevel=0.01)
    k.box("OpsField_Steel", (0.08, 0.08, 0.45), (-6.9, y, 0.08), bevel=0)
    k.box("OpsField_Steel", (0.3, 0.08, 0.04), (-6.9, y, 0.49), bevel=0)
k.shelter((3.8, 2.3, 2.3), (3.6, 10.6, 0), mat="OpsField_PaintTan", door_side=-1)
k.cable_tray([(4.6, 9.0), (4.6, HY + HW / 2 + 0.6)], z=0.02, w=0.3)
k.pallet_stack((-0.6, 10.2, 0), rz=8)
k.drums((0.6, 9.6, 0), n=4)
for at, rz in (((-12.3, -5.0, 0), -90), ((12.3, 7.5, 0), 90), ((1.8, 12.4, 0), 180)):
    cctv(at, rz=rz)
k.dish((10.0, 10.3, 0), 3.0, rz=200, elev=30)

# --- LIGHTING ---------------------------------------------------------------------------------------------------------
# (x, y, rz, cable handhole offset); gate pole moved off the parking bay (it clipped a 4x4 in pass 3)
for x, y, rz, hb in ((-12.4, -12.4, 45, (0.4, -0.4)), (12.4, 12.4, 225, (-0.4, 0.4)), (12.4, -2.2, 180, (0, 0.55)),
                     (-12.4, 1.0, 0, (0, -0.55)), (-8.7, -12.8, 0, (-0.55, 0))):
    k.light_pole((x, y, 0), h=7.0, rz=rz, heads=2)
    k.box("OpsField_Concrete", (0.4, 0.4, 0.1), (x + hb[0], y + hb[1], 0), bevel=0.02)
    k.box("OpsField_Steel", (0.32, 0.32, 0.02), (x + hb[0], y + hb[1], 0.1), bevel=0)

# --- VEHICLE ----------------------------------------------------------------------------------------------------------
k.concrete_pad((5.6, 5.4), (-0.6, -10.3, 0), h=0.08)     # y -13..-7.6: meets the spur slab, no overlap
for x in (-3.2, -0.6, 2.0):
    k.box("OpsField_Ivory", (0.1, 5.0, 0.01), (x, -10.3, 0.08), bevel=0)
suv((-1.9, -10.3, 0.08), rz=183)
suv((0.7, -10.0, 0.08), rz=176, mat="OpsField_PaintTan")

kit.finish()
