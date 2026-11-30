"""SOF forward camp ("Cyber:Camp:"), drawn over the hidden native unit at the origin.

Parts list (metres, +Y north, ground z = 0, pad 28 x 28):
  ground      gravel pad 28 x 28 + sunk earth rim; worn earth vehicle track gate -> corridor -> parking
  perimeter   HESCO walls (1.9 m) N/E/W full, S split by a 4 m gap at x -8..-4; inner baffle wall at y -9.3 makes
              the chicane (enter north, turn east, exit at x -3.5); stacked gate pillars; concertina on the S walls;
              caution bollards + sign outside the gap
  watchtower  NE corner: 4 timber legs, X-bracing, deck at 2.9 m, sandbag parapet with ladder gap, MG, searchlight,
              corrugated lean roof, ladder to the ground
  guard post  sandbagged U-position at the corridor exit, tarp roof on 4 poles, MG on tripod
  TOC         olive frame tent 8 x 5 (door east), AC unit with duct on the west gable, flag pole by the door
  comms       guyed lattice mast 10 m (red beacon), telescopic mast with yagi, 2 whips, 1.4 m SATCOM dish on a tripod
              facing south with modem case; cables mast/dish -> TOC
  tents       sleeping tent (sand) west, door south; med/ops tent (sand) east under a draped camo net, door west
  vehicles    GMV-style 4x4 under a draped camo net (NW); second GMV parked open near the centre
  power       genset in SE corner behind a sandbag berm, fuel drums, distribution box, ground cables to TOC,
              tents, light tower, comms
  water       onion tank by the sleeping tent, jerrycans
  services    latrine pair + burn barrel on the east wall, crates, pallets, duckboard paths
  lights      2 light poles, 1 towable light tower
"""
import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from opskit import *  # noqa: E401,E702,F403

for _ob in list(bpy.data.objects):  # --factory-startup's default cube sits at the origin in the preview renders
    bpy.data.objects.remove(_ob)
kit = Kit("camp", budget=65000, footprint=(28.0, 28.0))
R = random.Random(41)
HH = 1.9   # hesco height
WALL = 12.9  # wall centre line


# --- local helpers -------------------------------------------------------------------------------------------------
def net_sheet(w, d, hfn, at, rz, seed, mats=("OpsField_Olive", "OpsField_CanvasDark", "OpsField_Sand"), cellsz=0.5,
              holes=0.0):
    """Three-tone camo net: a displaced grid whose quads are split between materials by a low-frequency noise field
    (blobs 2-4 m, so no pixel camo from above); quads are dropped at random, mostly near the ragged hem, so the
    net reads as see-through fabric."""
    rng = random.Random(seed)
    waves = [(rng.uniform(0.35, 0.8), rng.uniform(0.35, 0.8), rng.uniform(0, 6.3)) for _ in range(3)]
    nx, ny = max(8, int(w / cellsz)), max(8, int(d / cellsz))
    m = kit._xf(place(at, rz))
    pos = [[m @ V((i / nx - 0.5) * w, (j / ny - 0.5) * d, hfn((i / nx - 0.5) * w, (j / ny - 0.5) * d))
            for i in range(nx + 1)] for j in range(ny + 1)]
    vmaps = {mt: {} for mt in mats}

    def vert(mt, i, j):
        vm = vmaps[mt]
        if (i, j) not in vm:
            vm[(i, j)] = kit.bm(mt).verts.new(pos[j][i])
        return vm[(i, j)]
    for j in range(ny):
        for i in range(nx):
            x, y = ((i + 0.5) / nx - 0.5) * w, ((j + 0.5) / ny - 0.5) * d
            n = sum(math.sin(a * x + b * y + c) for a, b, c in waves)
            edge = min(x + w / 2, w / 2 - x, y + d / 2, d / 2 - y)
            if rng.random() < holes + 0.5 * max(0.0, 1 - edge / 0.75):  # ragged hem row, few holes inside
                continue
            mt = mats[2] if n > 1.3 else mats[0] if n > -0.4 else mats[1]
            kit.bm(mt).faces.new((vert(mt, i, j), vert(mt, i + 1, j), vert(mt, i + 1, j + 1), vert(mt, i, j + 1)))
    for mt in mats:
        if vmaps[mt]:
            kit._finish_part(kit.bm(mt), list(vmaps[mt].values()), two_sided=True, recalc=False)


def drape(at, rz, w, d, iw, idp, top, clear=0.3, seed=1, peaks=(), hem=0.8, holes=0.0):
    """Camo net resting on an object: follows top(x, y) + clear over the iw x idp core, then runs in straight
    flat spans down to a free hem `hem` m above the ground at the net edge (held there by corner poles);
    peaks = [(x, y, z)] spreader poles that lift the net into points."""
    rng = random.Random(seed)
    bumps = [(rng.uniform(-w / 2, w / 2), rng.uniform(-d / 2, d / 2), rng.uniform(-0.08, 0.08)) for _ in range(int(w * d / 4))]
    run = min(w - iw, d - idp) / 2

    def h(x, y):
        cx, cy = max(-iw / 2, min(iw / 2, x)), max(-idp / 2, min(idp / 2, y))
        t = min(1.0, math.hypot(x - cx, y - cy) / run)
        z = hem + (top(cx, cy) + clear - hem) * (1 - t)
        for px, py, pz in peaks:
            dd = math.hypot(x - px, y - py)
            z = max(z, hem + (pz - hem) * max(0.0, 1 - dd / 2.4))
        edge = min(x + w / 2, w / 2 - x, y + d / 2, d / 2 - y)
        z += min(1.0, edge / 0.8) * sum(b * math.exp(-((x - bx) ** 2 + (y - by) ** 2) / 1.2) for bx, by, b in bumps)
        return max(hem, z)
    net_sheet(w, d, h, at, rz, seed, holes=holes)
    with kit.group(at, rz):
        for sx in (-1, 1):  # hem poles at the corners keep the free edge up
            for sy in (-1, 1):
                px, py = sx * (w / 2 - 0.35), sy * (d / 2 - 0.35)
                kit.cyl("OpsField_Dark", 0.03, h(px, py) - 0.03, (px, py, 0), seg=6)
        for px, py, pz in peaks:
            kit.cyl("OpsField_Dark", 0.035, pz - 0.04, (px, py, 0), seg=6)
            kit.cyl("OpsField_Dark", 0.16, 0.03, (px, py, pz - 0.07), seg=8)  # spreader disc


def hesco_wall(length, at=(0, 0, 0), rz=0.0, h=HH, w=1.1, z0=0.0):
    """Gap-free HESCO run (cells touch, so no light leaks), per-cell height/lean variation, earth mound tops, mesh
    frame as cell posts plus continuous wires."""
    n = max(1, round(length / 1.0))
    cell = length / n
    olive = R.random() < 0.3
    with kit.group(at, rz):
        for i in range(n):
            x = -length / 2 + cell * (i + 0.5)
            hh = h + R.uniform(-0.05, 0.03)
            slump = z0 == 0 and R.random() < 0.05
            if slump:  # one settled/half-emptied cell now and then
                hh -= 0.45
            if R.random() < (0.3 if olive else 0.12):  # geotextile delivered in batches: runs of olive cells among the sand ones
                olive = not olive
            liner = "OpsField_Olive" if olive else "OpsField_Sand"
            kit.box(liner, (cell + 0.012, w + R.uniform(0, 0.05), hh), (x, R.uniform(-0.02, 0.02), z0),
                    rz=R.uniform(-0.8, 0.8), bevel=0.05)
            kit.cyl("OpsField_Earth", (w - 0.12) * 0.7, 0.07 + R.uniform(0, 0.05), (x, 0, z0 + hh - 0.06), rz=45, seg=4,
                    r2=(w - 0.3) * 0.7)
            if i:
                for sy in (-1, 1):
                    kit.beam("OpsField_Steel", (x - cell / 2, sy * (w / 2 + 0.03), z0), (x - cell / 2, sy * (w / 2 + 0.03), z0 + h - 0.02), 0.03)
        for z in (h * 0.34, h * 0.67, h - 0.05):
            for sy in (-1, 1):
                kit.beam("OpsField_Steel", (-length / 2, sy * (w / 2 + 0.035), z0 + z), (length / 2, sy * (w / 2 + 0.035), z0 + z), 0.014)


def canvas_tent(at, length, width, rz=0.0, wall=1.8, ridge=3.0, mat="OpsField_Sand", flysheet=None, sag=0.13):
    """kit.frame_tent with a canvas roof: the fly sags between the frame arches (bays ~2.2 m) and droops past the
    eave, so it reads as fabric, not a prefab hut. Long axis X, door on +X."""
    with kit.group(at, rz):
        hw, hl = width / 2, length / 2
        for x in (-hl, hl):  # gable ends
            kit._poly(mat, [V(x, y, z) for y, z in [(-hw, 0), (hw, 0), (hw, wall), (0, ridge), (-hw, wall)]])
        nb = max(2, round(length / 2.2))
        rl, rd = length + 0.5, hw + 0.3
        for s in (-1, 1):
            kit.quad(mat, [V(-hl, s * hw, 0), V(hl, s * hw, 0), V(hl, s * hw, wall), V(-hl, s * hw, wall)])

            def roof(u, v, s=s):
                e = v if s > 0 else 1 - v  # 0 at the ridge, 1 at the eave
                bay = (u * rl - 0.25) / (length / nb)
                dip = sag * abs(math.sin(math.pi * bay)) * math.sin(math.pi * min(1.0, e * 1.1))
                return ridge + 0.05 + (wall - 0.2 - ridge - 0.05) * e - dip - 0.12 * max(0.0, e - 0.88) / 0.12
            kit.grid_sheet(flysheet or mat, rl, rd, nb * 4, 5, roof, at=(0, s * rd / 2, 0))
            n = max(2, int(length / 2.4))
            for i in range(n):  # rolled flaps, windows, guy ropes
                x = -hl + (i + 0.5) * length / n
                kit.cyl(mat, 0.07, length / n * 0.7, (x - length / n * 0.35, s * (hw + 0.04), wall - 0.25), axis="X", seg=8)
                kit.quad("OpsField_CanvasDark", [V(x - 0.4, s * (hw + 0.012), 1.0), V(x + 0.4, s * (hw + 0.012), 1.0),
                                                 V(x + 0.4, s * (hw + 0.012), 1.45), V(x - 0.4, s * (hw + 0.012), 1.45)])
                stake = V(x, s * (hw + 1.6), 0)
                kit.beam("OpsField_Sand", V(x, s * (hw + 0.27), wall - 0.3), stake, 0.012, seg=3)
                kit.cyl("OpsField_Steel", 0.02, 0.25, stake - V(0, 0, 0.05), seg=4)
        for k in range(nb + 1):  # frame arches under the fly
            x = -hl + k * length / nb
            for s in (-1, 1):
                kit.beam("OpsField_Steel", (x, s * hw, wall), (x, 0, ridge), 0.04, seg=4)
        kit.quad("OpsField_CanvasDark", [V(hl + 0.012, -0.6, 0), V(hl + 0.012, 0.6, 0), V(hl + 0.012, 0.6, 1.9), V(hl + 0.012, -0.6, 1.9)])
        kit.quad(mat, [V(hl + 0.03, 0.6, 0.1), V(hl + 0.6, 1.0, 0.1), V(hl + 0.6, 1.0, 1.9), V(hl + 0.03, 0.6, 1.9)])


def tent_top(length, width, wall=1.8, ridge=3.0):
    hw = width / 2
    return lambda x, y: wall + (ridge - wall) * max(0.0, 1 - abs(y) / hw)


def ground_cable(pts, r=0.022):
    """Cable lying on the gravel, meandering a little between the given points."""
    out = []
    for a, b in zip(pts, pts[1:]):
        a, b = V(a[0], a[1], 0.045), V(b[0], b[1], 0.045)
        n = max(1, int((b - a).length / 1.6))
        side = V(-(b - a).y, (b - a).x, 0).normalized()
        for k in range(n):
            p = a.lerp(b, k / n)
            out.append(p + side * (R.uniform(-0.12, 0.12) if k else 0))
    out.append(V(pts[-1][0], pts[-1][1], 0.045))
    kit.pipe("OpsField_Dark", out, r, seg=4, joints=False)


def boardwalk(a, b, w=0.8):
    a, b = V(a[0], a[1], 0), V(b[0], b[1], 0)
    d = b - a
    ang = math.degrees(math.atan2(d.y, d.x))
    for s in (-1, 1):
        off = V(-d.normalized().y, d.normalized().x, 0) * s * (w / 2 - 0.08)
        kit.beam("OpsField_Dark", a + off + V(0, 0, 0.05), b + off + V(0, 0, 0.05), 0.08, 0.06)
    n = int(d.length / 0.32)
    for k in range(n + 1):
        p = a.lerp(b, k / max(1, n))
        kit.box("OpsField_PaintTan", (0.24, w, 0.035), p + V(0, 0, 0.08), rz=ang + R.uniform(-2, 2), bevel=0)


def bags(length, rows, at=(0, 0, 0), rz=0.0, mat="OpsField_Sand", bag=(0.55, 0.32, 0.14)):
    """kit.sandbags with single-segment bevels (a third of the triangles; reads the same from 5 m on)."""
    bl, bw, bh = bag
    n = max(1, int(length / bl))
    with kit.group(at, rz):
        for r in range(rows):
            off = bl / 2 if r % 2 else 0
            for i in range(n - (r % 2)):
                x = -length / 2 + bl * (i + 0.5) + off + R.uniform(-0.03, 0.03)
                kit.box(mat, (bl - 0.03, bw, bh), (x, R.uniform(-0.02, 0.02), r * (bh - 0.025)), rz=R.uniform(-4, 4),
                        bevel=0.05, seg=1)


def wheel(at, r=0.46, w=0.36, side=1):
    """Light tyre (axis X): lathed sidewall/tread with shoulder grooves, hub and cap."""
    x, y, z = at
    kit.lathe("OpsField_Dark", [(r * 0.58, 0), (r * 0.9, 0), (r * 0.98, 0.04), (r, 0.07), (r * 0.97, 0.1), (r, 0.13),
                                (r, w - 0.13), (r * 0.97, w - 0.1), (r, w - 0.07), (r * 0.98, w - 0.04), (r * 0.9, w),
                                (r * 0.58, w), (r * 0.58, 0)], (x - w / 2, y, z), seg=18, axis="X")
    hx = x + side * (w / 2)
    rzz = 0 if side > 0 else 180
    kit.cyl("OpsField_Olive", r * 0.52, 0.05, (hx - side * 0.04, y, z), axis="X", rz=rzz, seg=14)
    kit.cyl("OpsField_Steel", r * 0.18, 0.08, (hx, y, z), axis="X", rz=rzz, seg=8, r2=r * 0.12)


def jerrycans(at, rz=0.0, n=4):
    with kit.group(at, rz):
        for i in range(n):
            kit.box("OpsField_Olive", (0.17, 0.35, 0.47), (i * 0.2, R.uniform(-0.02, 0.02), 0), rz=R.uniform(-4, 4), bevel=0.02)
            kit.box("OpsField_Dark", (0.05, 0.12, 0.06), (i * 0.2, 0.1, 0.47), bevel=0.005)


def gmv(at, rz=0.0):
    """Open-top SOF 4x4 (GMV-like), front +Y, ~5.0 x 2.2 m."""
    r = 0.46
    with kit.group(at, rz):
        for y in (1.55, -1.45):
            for s in (-1, 1):
                wheel((s * 0.98, y, r), r, 0.36, side=s)
            kit.beam("OpsField_Dark", (-0.8, y, r), (0.8, y, r), 0.12, seg=8)
        kit.box("OpsField_Dark", (1.2, 4.6, 0.3), (0, 0, 0.42), bevel=0.02)
        kit.box("OpsField_Olive", (2.0, 4.4, 0.55), (0, -0.05, 0.66), bevel=0.06, seg=2)        # hull
        kit.box("OpsField_Olive", (1.9, 1.35, 0.38), (0, 1.5, 1.18), rx=-4, bevel=0.06, seg=2)  # hood
        kit.box("OpsField_Dark", (1.6, 0.06, 0.45), (0, 2.18, 0.72), bevel=0.01)               # grille
        kit.box("OpsField_Dark", (2.1, 0.22, 0.25), (0, 2.3, 0.45), bevel=0.03)                # bumper
        kit.beam("OpsField_Dark", (-0.6, 2.42, 0.55), (-0.6, 2.42, 1.1), 0.06)                  # brush guard
        kit.beam("OpsField_Dark", (0.6, 2.42, 0.55), (0.6, 2.42, 1.1), 0.06)
        kit.beam("OpsField_Dark", (-0.6, 2.42, 1.1), (0.6, 2.42, 1.1), 0.06)
        for s in (-1, 1):
            kit.cyl("OpsField_Lamp", 0.09, 0.05, (s * 0.7, 2.2, 0.9), axis="Y", seg=10)
            for y in (1.55, -1.45):
                kit.box("OpsField_Olive", (0.46, 1.1, 0.07), (s * 0.98, y, 1.0), bevel=0.01)  # fenders
            kit.box("OpsField_Olive", (0.06, 1.15, 0.5), (s * 0.97, 0.2, 1.21), bevel=0.01)   # cab half-doors
        kit.box("OpsField_Olive", (1.95, 0.1, 0.5), (0, 0.85, 1.21), bevel=0.01)              # cowl
        kit.box("OpsField_Glass", (1.75, 0.05, 0.5), (0, 0.88, 1.72), rx=-12, bevel=0.01)       # windscreen
        for s in (-1, 1):  # roll cage
            kit.beam("OpsField_Dark", (s * 0.9, 0.9, 1.7), (s * 0.9, 0.9, 2.25), 0.07, seg=6)
            kit.beam("OpsField_Dark", (s * 0.9, -0.5, 1.2), (s * 0.9, -0.5, 2.25), 0.07, seg=6)
            kit.beam("OpsField_Dark", (s * 0.9, 0.9, 2.25), (s * 0.9, -0.5, 2.25), 0.07, seg=6)
            kit.beam("OpsField_Dark", (s * 0.9, -0.5, 2.25), (s * 0.9, -2.1, 1.25), 0.06, seg=6)
            kit.box("OpsField_CanvasDark", (0.5, 0.55, 0.12), (s * 0.45, 0.15, 1.21), bevel=0.04)  # seats
            kit.box("OpsField_CanvasDark", (0.5, 0.12, 0.55), (s * 0.45, -0.15, 1.3), bevel=0.04)
        kit.beam("OpsField_Dark", (-0.9, 0.9, 2.25), (0.9, 0.9, 2.25), 0.07, seg=6)
        kit.beam("OpsField_Dark", (-0.9, -0.5, 2.25), (0.9, -0.5, 2.25), 0.07, seg=6)
        # turret ring + MG on the rear bar
        kit.cyl("OpsField_Olive", 0.42, 0.1, (0, -0.9, 1.88), seg=16)
        kit.beam("OpsField_Dark", (0, -0.9, 1.2), (0, -0.9, 1.88), 0.12, seg=6)
        kit.cyl("OpsField_Dark", 0.05, 0.4, (0, -0.6, 1.98), seg=6)
        kit.box("OpsField_Dark", (0.16, 0.7, 0.2), (0, -0.55, 2.38), bevel=0.02)
        kit.beam("OpsField_Dark", (0, -0.2, 2.48), (0, 0.75, 2.48), 0.05, seg=6)
        kit.box("OpsField_Olive", (0.7, 0.05, 0.45), (0, -0.15, 2.25), bevel=0.01)  # gun shield
        # rear bed and cargo
        for s in (-1, 1):
            kit.box("OpsField_Olive", (0.06, 2.0, 0.3), (s * 0.97, -1.25, 1.21), bevel=0.01)
        kit.box("OpsField_Olive", (1.95, 0.06, 0.3), (0, -2.25, 1.21), bevel=0.01)
        for i, (x, y) in enumerate(((-0.55, -1.0), (0.1, -1.3), (0.6, -0.9), (-0.3, -1.8), (0.55, -1.85))):
            if i % 2:
                kit.sphere("OpsField_CanvasDark", 0.3, (x, y, 1.45), seg=10, rings=6, scale=(1.0, 0.8, 0.7))
            else:
                kit.box("OpsField_Sand", (0.5, 0.4, 0.35), (x, y, 1.21), rz=R.uniform(-10, 10), bevel=0.02)
        for k in range(3):
            kit.box("OpsField_Olive", (0.17, 0.35, 0.47), (-0.6 + k * 0.2, -2.45, 0.85), bevel=0.02)
        kit.lathe("OpsField_Dark", [(0.2, -0.13), (0.4, -0.13), (0.43, -0.05), (0.43, 0.05), (0.4, 0.13), (0.2, 0.13)],
                  (0.45, -2.4, 1.0), seg=16, axis="Y", close=True)  # spare tyre
        kit.whip((0.85, -2.05, 1.51), 3.0)
        kit.whip((-0.85, -2.05, 1.51), 2.2)


def watchtower(at, rz=0.0, deck=2.9):
    with kit.group(at, rz):
        for sx in (-1, 1):
            for sy in (-1, 1):
                kit.box("OpsField_Concrete", (0.4, 0.4, 0.15), (sx * 1.32, sy * 1.32, 0), bevel=0.02)
                kit.beam("OpsField_PaintTan", (sx * 1.32, sy * 1.32, 0.1), (sx * 1.15, sy * 1.15, deck), 0.18)
                kit.beam("OpsField_PaintTan", (sx * 1.15, sy * 1.15, deck + 0.12), (sx * 1.2, sy * 1.2, deck + 1.95), 0.1)
        for k in range(4):  # X bracing per side
            a = math.radians(90 * k)
            c, s = math.cos(a), math.sin(a)
            p = lambda u, z, t=0.0: V(c * 1.25 * (1 - t) - s * u, s * 1.25 * (1 - t) + c * u, z)
            kit.beam("OpsField_Steel", p(-1.25, 0.4, 0.0), p(1.2, deck - 0.2, 0.07), 0.05)
            kit.beam("OpsField_Steel", p(1.25, 0.4, 0.0), p(-1.2, deck - 0.2, 0.07), 0.05)
        kit.box("OpsField_PaintTan", (2.75, 2.75, 0.12), (0, 0, deck), bevel=0.02)
        # sandbag parapet, ladder gap on local -Y at +x
        bags(2.6, 5, (0, 1.2, deck + 0.12))
        bags(2.0, 5, (1.2, 0, deck + 0.12), rz=90)
        bags(2.0, 5, (-1.2, 0, deck + 0.12), rz=90)
        bags(1.6, 5, (-0.5, -1.2, deck + 0.12))
        kit.box("OpsField_Corrugated", (3.1, 3.1, 0.05), (0, 0, deck + 1.95), rx=5, bevel=0)
        kit.box("OpsField_Dark", (0.16, 0.9, 0.18), (0, 1.45, deck + 0.85), bevel=0.02)       # MG over the parapet
        kit.beam("OpsField_Dark", (0, 1.9, deck + 0.95), (0, 2.6, deck + 0.95), 0.05, seg=6)
        kit.cyl("OpsField_PaintGrey", 0.16, 0.3, (-1.15, 1.15, deck + 0.82), axis="Y", rz=45, seg=12)  # searchlight
        kit.cyl("OpsField_Lamp", 0.14, 0.02, (-1.15 - 0.21, 1.15 + 0.21, deck + 0.82), axis="Y", rz=45, seg=12)
        # ladder from the gap to the ground
        for s in (0.45, 1.05):
            kit.beam("OpsField_Steel", (s, -2.25, 0.0), (s, -1.38, deck + 0.12), 0.05)
        for k in range(1, 10):
            t = k / 10
            kit.beam("OpsField_Steel", (0.45, -2.25 + 0.87 * t, deck * t), (1.05, -2.25 + 0.87 * t, deck * t), 0.03, seg=4)


def guard_post(at, rz=0.0):
    """Sandbag U opening to local -Y, firing over local +Y."""
    with kit.group(at, rz):
        bags(2.4, 6, (0, 0.95, 0))
        bags(1.7, 6, (-1.05, 0.0, 0), rz=90)
        bags(1.1, 6, (1.05, 0.35, 0), rz=90)
        for x, y, z in ((-1.25, 1.2, 2.0), (1.25, 1.2, 2.0), (-1.25, -1.0, 1.75), (1.25, -1.0, 1.75)):
            kit.cyl("OpsField_Dark", 0.035, z, (x, y, 0), seg=6)
        kit.quad("OpsField_CanvasDark", [V(-1.45, -1.15, 1.72), V(1.45, -1.15, 1.72), V(1.45, 1.4, 2.02), V(-1.45, 1.4, 2.02)])
        for a in (90, 210, 330):  # tripod MG
            kit.beam("OpsField_Dark", (0, 0.5, 0.7), (math.cos(math.radians(a)) * 0.35, 0.5 + math.sin(math.radians(a)) * 0.35,
                                                       0.0), 0.03, seg=4)
        kit.box("OpsField_Dark", (0.14, 0.75, 0.18), (0, 0.65, 0.72), bevel=0.02)
        kit.beam("OpsField_Dark", (0, 1.0, 0.82), (0, 1.7, 0.86), 0.04, seg=6)
        kit.box("OpsField_Olive", (0.4, 0.25, 0.22), (0.6, -0.3, 0), bevel=0.02)  # ammo cans


def onion_tank(at, r=1.1, h=0.85):
    with kit.group(at):
        kit.lathe("OpsField_Olive", [(r * 1.04, 0.02), (r, 0.25), (r * 0.94, h - 0.08), (r * 0.98, h)], seg=22)
        kit.lathe("OpsField_CanvasDark", [(r * 0.98, h), (r * 0.6, h + 0.02), (0.0, h - 0.06)], seg=22)
        kit.lathe("OpsField_Dark", [(r * 1.0, h - 0.05), (r * 1.06, h), (r * 1.0, h + 0.05)], seg=22)  # float collar
        kit.pipe("OpsField_Dark", [(r * 1.02, 0, 0.15), (r + 0.5, 0, 0.1), (r + 0.9, 0.3, 0.05)], 0.045, seg=6)
        kit.box("OpsField_Steel", (0.25, 0.2, 0.3), (r + 0.95, 0.3, 0), bevel=0.02)  # tap stand


def latrine(at, rz=0.0):
    with kit.group(at, rz):
        kit.box("OpsField_PaintTan", (1.15, 1.15, 2.2), (0, 0, 0), bevel=0.03)
        kit.box("OpsField_PaintTan", (1.3, 1.3, 0.06), (0, 0, 2.2), rx=-4, bevel=0.01)
        kit.box("OpsField_PaintTan", (0.75, 0.04, 1.85), (0, -0.59, 0.1), bevel=0.01)
        kit.cyl("OpsField_Dark", 0.06, 0.4, (0.35, 0.35, 2.2), seg=8)  # vent stack
        kit.box("OpsField_Steel", (0.2, 0.2, 0.2), (0.15, 0.35, -0.0), bevel=0.0)


def tele_mast(at, h=7.0):
    with kit.group(at):
        kit.box("OpsField_Olive", (0.7, 0.7, 0.35), (0, 0, 0), bevel=0.03)
        for r, z0, z1 in ((0.07, 0.35, h * 0.45), (0.055, h * 0.43, h * 0.75), (0.04, h * 0.73, h)):
            kit.cyl("OpsField_Steel", r, z1 - z0, (0, 0, z0), seg=8)
        kit.beam("OpsField_Steel", (0, -0.9, h - 0.1), (0, 0.9, h - 0.1), 0.04, seg=5)  # yagi boom
        for k in range(7):
            y = -0.8 + k * 0.27
            hl = 0.42 - k * 0.03
            kit.beam("OpsField_Steel", (-hl, y, h - 0.1), (hl, y, h - 0.1), 0.018, seg=3)
        for a in (30, 150, 270):
            g = V(math.cos(math.radians(a)) * 2.0, math.sin(math.radians(a)) * 2.0, 0)
            kit.box("OpsField_Steel", (0.12, 0.12, 0.2), g, bevel=0)
            kit.beam("OpsField_Dark", V(0, 0, h * 0.7), g + V(0, 0, 0.15), 0.01, seg=3)


def satcom(at, rz=180.0, dia=1.4):
    x, y, _ = at
    mh = 0.95
    hub = mh + dia / 2 * 0.45
    for a in (0, 120, 240):  # tripod
        kit.beam("OpsField_Steel", (x, y, hub - 0.3), (x + math.cos(math.radians(a + 30)) * 0.85,
                                                      y + math.sin(math.radians(a + 30)) * 0.85, 0), 0.04, seg=5)
    kit.cyl("OpsField_Steel", 0.06, hub - 0.3 - 0.4, (x, y, 0.4), seg=8)
    kit.dish(at, dia, rz=rz, elev=35, mount_h=mh, pedestal=False, feed="offset")
    kit.box("OpsField_Dark", (0.55, 0.4, 0.3), (x + 0.6, y - 0.7, 0), bevel=0.03)  # modem case


# --- ground ---------------------------------------------------------------------------------------------------------
kit.ground(28, 28)
# packed-earth floor inside the walls (own top face, so its normals stay flat; the gravel shows at the wall feet)
kit.box("OpsField_Sand", (24.4, 24.4, 0.01), (0, 0, 0.018), bevel=0)
for poly in ([(-7.6, -14.2), (-4.4, -14.2), (-4.3, -10.6), (-7.5, -10.4)],            # worn track through the gap
             [(-7.5, -11.9), (-2.5, -11.9), (-2.0, -9.9), (-7.4, -9.9)],
             [(-3.6, -11.6), (-0.8, -11.6), (-0.2, -3.6), (-2.6, -3.4)],
             [(-11.9, 5.4), (-5.2, 5.6), (-5.0, 11.9), (-11.9, 11.9)],                # parking hardstanding
             [(5.6, -11.9), (11.9, -11.9), (11.9, -8.4), (5.4, -8.6)]):               # genset/fuel hardstanding
    kit.prism("OpsField_Gravel", poly, 0.008, (0, 0, 0.026))

for cx, cy, rx, ry, rot in ((0.6, -0.8, 2.4, 1.3, 20), (9.9, 3.2, 1.0, 2.2, 0), (-8.0, -7.0, 1.2, 0.9, 10),
                            (11.2, 8.4, 0.9, 0.8, 0), (-0.6, -8.6, 1.6, 1.0, -30), (-5.6, 1.0, 0.9, 1.6, 5)):
    kit.prism("OpsField_Earth", [(cx + math.cos(math.radians(rot)) * rx * math.cos(a) * R.uniform(0.8, 1.1)
                                  - math.sin(math.radians(rot)) * ry * math.sin(a),
                                  cy + math.sin(math.radians(rot)) * rx * math.cos(a) + math.cos(math.radians(rot)) * ry
                                  * math.sin(a) * R.uniform(0.8, 1.1))
                                 for a in (2 * math.pi * k / 10 for k in range(10))], 0.006, (0, 0, 0.026))  # worn foot patches

# --- perimeter ------------------------------------------------------------------------------------------------------
xw, xe = -WALL - 0.55, WALL + 0.55
hesco_wall(xe - xw, at=(0, WALL, 0))
hesco_wall(2 * WALL - 1.1, at=(WALL, 0, 0), rz=90)
hesco_wall(2 * WALL - 1.1, at=(-WALL, 0, 0), rz=90)
hesco_wall(-8.0 - xw, at=((xw - 8.0) / 2, -WALL, 0))
hesco_wall(xe + 4.0, at=((xe - 4.0) / 2, -WALL, 0))
hesco_wall(-3.5 + WALL - 0.55, at=((-3.5 - WALL + 0.55) / 2, -9.3, 0))   # chicane baffle
for x in (-9.0, -3.0):  # stacked gate pillars, two cells long
    hesco_wall(2.0, at=(x, -WALL, 0), z0=HH - 0.02)
hesco_wall(3.0, at=(-11.4, WALL, 0), z0=HH - 0.02)  # NW corner bastion (raised firing step for the parking side)
hesco_wall(2.0, at=(-WALL, 10.4, 0), rz=90, z0=HH - 0.02)
bags(2.0, 3, (-WALL, -2.0, HH + 0.05), rz=90)  # sandbag crowns on the west wall (low spots)
bags(1.8, 3, (WALL, -4.5, HH + 0.05), rz=90)
hesco_wall(2.0, at=(11.4, WALL, 0), z0=HH - 0.02)  # raised berm behind the tower
for a, b in (((xw, -WALL - 0.2), (-9.0, -WALL - 0.2)), ((-3.0, -WALL - 0.2), (xe, -WALL - 0.2))):
    kit._coil("OpsField_Steel", V(a[0], a[1], HH + 0.3), V(b[0], b[1], HH + 0.3), 0.3, pitch=0.4, steps=6)
for a, b in (((xw + 0.3, WALL), (xe - 3.4, WALL)), ((WALL, -WALL + 0.6), (WALL, WALL - 2.6)), ((-WALL, -WALL + 0.6), (-WALL, WALL - 0.6))):
    kit._coil("OpsField_Steel", V(a[0], a[1], HH + 0.3), V(b[0], b[1], HH + 0.3), 0.3, pitch=0.5, steps=5)
kit.bollards([(-8.4, -13.8), (-3.6, -13.8), (-9.4, -13.8)])
kit.sign((-10.6, -13.75, 0), rz=180, w=0.9, h=0.6, post=1.0)
bags(2.2, 3, (-1.6, -13.75, 0))  # sandbag stub at the gate mouth

# --- buildings ------------------------------------------------------------------------------------------------------
watchtower((10.6, 10.6, 0), rz=0)
kit.sphere("OpsField_PaintRed", 0.11, (10.6, 10.6, 5.0), seg=10, rings=6)  # tower beacon
guard_post((1.5, -11.2, 0), rz=90)

canvas_tent((-1.0, 3.5, 0), 8.0, 5.0, mat="OpsField_Olive", flysheet="OpsField_CanvasDark")                     # TOC, door east
kit.box("OpsField_Steel", (1.0, 0.8, 0.3), (-5.75, 3.5, 0), bevel=0.01)              # AC on a stand
kit.ac_unit((-5.75, 3.5, 0.3), rz=90, mat="OpsField_PaintTan")
kit.pipe("OpsField_CanvasDark", [(-5.4, 3.5, 0.6), (-5.2, 3.5, 1.0), (-5.0, 3.5, 1.15)], 0.14, seg=8)
kit.cyl("OpsField_Steel", 0.04, 6.5, (4.0, 1.2, 0), seg=6)
kit.box("OpsField_CanvasDark", (0.025, 1.05, 0.62), (4.03, 1.75, 5.75), rx=-3, bevel=0)  # unit pennant
kit.shelter((3.0, 2.1, 1.9), (-3.8, -2.0, 0), door_side=-1, vents=1, ac=False)
kit.ac_unit((-3.8 + 0.95, -2.0, 2.2), mat="OpsField_PaintTan")                # comms shelter

canvas_tent((-8.2, -1.5, 0), 6.5, 4.5, rz=-90)                                     # sleeping, door south
canvas_tent((7.5, -3.0, 0), 6.0, 4.5, rz=180)                                      # med/ops, door west
drape((7.5, -3.0, 0), 180, 9.4, 8.4, 6.6, 5.1, tent_top(6.0, 4.5), seed=7,
      peaks=[(-4.1, 0.0, 3.25), (4.1, 0.0, 3.25)])

# shade net over the sitting area
drape((7.4, 5.2, 0), 8, 5.6, 4.6, 3.0, 2.0, lambda x, y: 2.05, clear=0.0, seed=11, hem=1.45,
      peaks=[(-1.9, -1.4, 2.5), (1.9, -1.4, 2.5), (-1.9, 1.4, 2.5), (1.9, 1.4, 2.5), (0, 0, 2.75)])
with kit.group((7.4, 5.2, 0), 8):
    kit.box("OpsField_PaintTan", (2.0, 0.8, 0.05), (0, 0, 0.72), bevel=0.01)
    for sx in (-0.9, 0.9):
        for sy in (-0.32, 0.32):
            kit.beam("OpsField_Steel", (sx, sy, 0), (sx, sy, 0.72), 0.04)
    for sy in (-0.8, 0.8):
        kit.box("OpsField_PaintTan", (2.0, 0.28, 0.04), (0, sy, 0.42), bevel=0.005)
        for sx in (-0.85, 0.85):
            kit.box("OpsField_Steel", (0.05, 0.25, 0.42), (sx, sy, 0), bevel=0)
    kit.box("OpsField_Olive", (0.4, 0.25, 0.22), (0.3, 0.05, 0.77), bevel=0.02)

# comms
kit.lattice_mast((5.5, 9.5, 0), 10.0, w=0.42, guys=True, guy_r=2.8)
kit.cyl("OpsField_Steel", 0.03, 0.4, (5.5, 9.5, 10.0), seg=6)
kit.sphere("OpsField_PaintRed", 0.14, (5.5, 9.5, 10.45), seg=10, rings=6)
tele_mast((1.2, 10.0, 0))
kit.whip((0.4, 8.2, 0), 5.0)
kit.whip((-0.6, 8.5, 0), 4.0)
satcom((-3.2, 9.6, 0))
kit.sag("OpsField_Dark", (5.5, 9.5, 2.2), (3.0, 4.8, 2.3), droop=0.5)
kit.sag("OpsField_Dark", (1.2, 10.0, 2.5), (1.0, 6.08, 1.6), droop=0.3)
ground_cable([(-2.6, 8.9), (-2.4, 6.1)])
ground_cable([(0.4, 8.1), (0.2, 6.1)])
for x in (-2.4, 0.2, 1.0):  # cable-entry boxes on the TOC north wall
    kit.box("OpsField_PaintGrey", (0.45, 0.12, 0.35), (x, 6.07, 0.0 if x < 1 else 1.35), bevel=0.01)
kit.box("OpsField_PaintGrey", (0.12, 0.4, 0.35), (3.07, 1.6, 0.0), bevel=0.01)
kit.box("OpsField_PaintGrey", (0.12, 0.35, 0.3), (3.07, 4.8, 1.95), bevel=0.01)

# vehicles
gmv((-8.6, 8.6, 0), rz=-90)
drape((-8.6, 8.6, 0), -90, 6.4, 7.4, 2.4, 5.2, lambda x, y: 2.3, clear=0.15, seed=3,
      peaks=[(-1.95, 1.4, 2.6), (1.95, -1.3, 2.55), (1.95, 1.6, 2.5)])
gmv((-1.3, -5.6, 0), rz=165)

# power
kit.genset((8.8, -10.6, 0))
bags(4.0, 4, (8.8, -9.1, 0))
kit.drums((10.9, -11.7, 0), n=4)
kit.drums((6.7, -11.6, 0), n=2, seed=9)
kit.box("OpsField_PaintGrey", (0.6, 0.35, 0.8), (5.9, -7.6, 0.35), bevel=0.02)  # distribution box
for x in (5.7, 6.1):
    kit.beam("OpsField_Steel", (x, -7.6, 0), (x, -7.6, 0.35), 0.05)
ground_cable([(7.6, -10.1), (6.4, -9.0), (5.9, -7.8)])
ground_cable([(5.9, -7.45), (4.2, -4.0), (3.8, 1.0), (3.0, 1.6)])
ground_cable([(6.1, -7.45), (6.8, -5.4)])
ground_cable([(5.7, -7.45), (2.0, -6.5), (-2.6, -4.0), (-3.0, -3.1)])
ground_cable([(5.7, -7.5), (2.0, -7.0), (-3.6, -7.6), (-6.0, -5.4)])
ground_cable([(5.7, -7.7), (4.8, -9.4)])
ground_cable([(6.2, -7.5), (7.6, 2.8), (7.4, 5.0)])
kit.light_tower((4.6, -10.6, 0))

# water, services, clutter
onion_tank((-9.4, -7.2, 0))
jerrycans((-7.4, -7.6, 0), n=5)
kit.pallet_stack((-11.3, -5.6, 0), rz=90)
kit.pallet_stack((-11.3, -4.1, 0), rz=92, h=0.6)
latrine((11.45, 2.6, 0), rz=-90)
latrine((11.45, 3.9, 0), rz=-90)
kit.cyl("OpsField_Dark", 0.29, 0.75, (10.9, 0.9, 0), seg=12)  # burn barrel
kit.crates((0.0, -1.9, 0), rz=4, n=3)
kit.crates((-6.2, 11.4, 0), rz=-3, n=3, mat="OpsField_PaintTan", seed=8)
kit.pallet_stack((-3.4, 11.3, 0))
kit.pallet_stack((-2.1, 11.5, 0), rz=8, h=0.7)
kit.light_pole((-2.4, -8.2, 0), h=5.5, rz=200)
kit.light_pole((-11.4, 4.8, 0), h=5.5, rz=0)
boardwalk((3.6, 3.5), (3.6, -3.0))
boardwalk((3.6, -3.0), (4.4, -3.0))
boardwalk((-8.2, -4.9), (-8.2, -6.0))
# tarp lean-to on the west wall: workbench and kit
for y in (2.4, 4.6):
    kit.cyl("OpsField_Dark", 0.04, 1.75, (-9.6, y, 0), seg=6)
kit.quad("OpsField_PaintTan", [V(-12.3, 2.2, HH + 0.15), V(-12.3, 4.8, HH + 0.15), V(-9.4, 4.8, 1.75), V(-9.4, 2.2, 1.75)])
kit.box("OpsField_PaintTan", (0.7, 1.8, 0.06), (-11.7, 3.5, 0.85), bevel=0.01)
for y in (2.75, 4.25):
    kit.box("OpsField_Steel", (0.6, 0.06, 0.85), (-11.7, y, 0), bevel=0)
kit.box("OpsField_PaintRed", (0.45, 0.3, 0.6), (-10.6, 2.8, 0), bevel=0.02)   # tool chest
kit.crates((-10.9, 4.1, 0), rz=90, n=2, seed=12)
# washing line between two poles by the sleeping tent
for p in ((-5.3, -6.6), (-5.3, -3.4)):
    kit.cyl("OpsField_Dark", 0.035, 1.9, (p[0], p[1], 0), seg=6)
kit.sag("OpsField_Dark", (-5.3, -6.6, 1.85), (-5.3, -3.4, 1.85), droop=0.15, r=0.008, n=6, seg=3)
for k, y in enumerate((-6.0, -5.4, -4.7, -4.1)):
    z = 1.85 - 0.15 * 4 * ((y + 6.6) / 3.2) * (1 - (y + 6.6) / 3.2)
    kit.quad(("OpsField_Olive", "OpsField_Sand", "OpsField_CanvasDark", "OpsField_Olive")[k],
             [V(-5.3, y - 0.25, z - 0.01), V(-5.3, y + 0.25, z - 0.01), V(-5.3, y + 0.25, z - 0.6), V(-5.3, y - 0.25, z - 0.6)])

kit.finish()
