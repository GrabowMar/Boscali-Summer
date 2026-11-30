"""KY-44 Skywell pod: the faired ventral keel the Skywell tender drone stows in and launches from.

A ventral keel under the tail cone, aft of the petal doors, so the cargo ramp and the hold exit stay clear (the first
pod sat under the ramp hinge). The drone and its tether are the kit's own; everything else of the kit is hidden in
game (MegaplaneSkywellPod). Run on the editable master (nomodkit mods/boscalisummer/art/KY44Groza/KY-44 Groza.blend)
with GROZA_TOOLS set to nomodkit mods/boscalisummer/tools/Megaplane, where the shared helpers live:
    blender -b "<master>" --factory-startup --python-exit-code 1 --python skywell_pod.py -- --review
It writes ../Assets/megaplane.skywell.gz (BSMP v2, read at runtime), with --review renders into ./renders, and does
not save the master.

Metres, Blender frame of the master (+Y forward, +Z up). The pod root sits on the Skywell anchor (MegaplaneStores
.SkywellAnchor: aircraft 0, 3.41, -81.95), so the runtime only parents it there.

Measured in game (anchor frame): the stowed tender spans x +-1.12, 1.24..2.52 m above the anchor, 4.06 m aft to
1.26 m fore of it. On deploy the kit slides it straight aft at stow height for ~2.9 s (about 5 m), then drops it away
on the tether. So the pod opens aft: a ramp door hinged on the keel folds down level with the floor rails and the
drone rolls out over it; the way back is the same in reverse.

Parts, one mesh each, in build order:
  SkywellPod_Shell    keel fairing: long nose behind the petal doors, closed flat keel, a brow over the aft
                      opening that sweeps up into the tail cone. Its top runs 0.3 m up into the hull so no seam shows.
                      The tail cone rises aft, so the keel deepens into a ventral fin and replaces the tail bumper.
  SkywellPod_Strakes  chine strake and rub strip along each lower edge, three vortex fins per side on the nose
  SkywellPod_Trim     hazard band round the aft opening, tail light housing, door hinge knuckles
  SkywellPod_Liner    the launch tunnel: walls, floor, roof and fore bulkhead, so the hold never shows through
  SkywellPod_Frames   ring frames round the tunnel and the two floor launch rails
  SkywellPod_Winch    tether drum, fairlead and the two roof latch rails the drone hangs from when stowed
  SkywellRamp         the aft door, origin on the keel hinge line; skin and chevrons outside, lined inside with the
                      launch rails' continuation. The runtime swings it 95 degrees, top aft (Unity -95 about +X).

Left out of the sheet-first method: no generated reference sheet (the pod is shaped to the hull and the measured
drone, which are the reference); no texture bake (the hull's own panel materials are reused by name).
"""
import os
import sys
from math import sqrt
from pathlib import Path

import bpy
from mathutils import Matrix, Vector

HERE = Path(__file__).resolve().parent
sys.path.insert(0, os.environ.get("GROZA_TOOLS", str(HERE)))
from hold_interior import Fittings
from forebody import child_mesh
from export_bsmp import write_model

OUT = HERE.parent / "Assets" / "megaplane.skywell.gz"
RENDERS = HERE / "renders"

ANCHOR = Vector((0, -81.95, 3.41))
# y stations, the same offsets from the anchor as the measured drone needs; the petal doors end at -76.25
NOSE, BAY_FORE, AFT_END, TAIL = (ANCHOR.y + d for d in (3.75, 1.7, -4.45, -6.3))
HALF_W = 1.62                          # outer half width
KEEL = ANCHOR.z + 1.04                 # flat keel 0.2 m under the stowed drone
BROW = KEEL + 1.85                     # tunnel roof; the drone tops out 1.66 m over the keel
EMBED = .30                            # how far the shell runs up into the hull
INSET = .07                            # liner inside the shell
RAMP_T = .07
RAILS = (-.55, .55)
BUDGET = 9000


def hull_z(x, y):
    """Tail cone underside over the pod."""
    best = None
    for name in ("Fuselage_TailCone",):
        obj = bpy.data.objects[name]
        inv = obj.matrix_world.inverted()
        ok, loc, _, _ = obj.ray_cast(inv @ Vector((x, y, -30)), (inv.to_3x3() @ Vector((0, 0, 1))).normalized())
        if ok:
            z = (obj.matrix_world @ loc).z
            best = z if best is None else min(best, z)
    if best is None:
        raise RuntimeError(f"no hull above {x:.2f}, {y:.2f}")
    return best


def ease(t):
    t = max(0., min(1., t))
    return sqrt(1 - (1 - t) ** 2)


def station(y):
    """Half width, keel and top of the shell at y: quarter-ellipse nose, full section aft of BAY_FORE."""
    s = ease((NOSE - y) / (NOSE - BAY_FORE)) if y > BAY_FORE else 1.
    w = HALF_W * (.30 + .70 * s)
    top = hull_z(w, y)
    return w, top + (KEEL - top) * s, top + EMBED, s


def profile(y):
    """Half section, hull to keel centre, as (x, z)."""
    w, keel, top, s = station(y)
    depth = max(top - keel, 1e-3)
    return [(w + .16, top), (w + .02, top - .45 * depth), (w, keel + min(.5, .3 * depth)),
            (w - .1, keel + min(.1, .05 * depth)), (w - .3 * s, keel), (0., keel)]


def ring(points, y):
    right = [Vector((x, y, z)) for x, z in points]
    return right + [Vector((-p.x, y, p.z)) for p in reversed(right[:-1])]


def ys(a, b, step):
    n = max(1, round(abs(b - a) / step))
    return [a + (b - a) * i / n for i in range(n + 1)]


def loft_rings(f, rings, material, centre_z):
    for a, b in zip(rings, rings[1:]):
        for i in range(len(a) - 1):
            quad = [a[i], a[i + 1], b[i + 1], b[i]]
            mid = sum(quad, Vector()) / 4
            f.face(quad, material, Vector((mid.x, 0, mid.z - centre_z)))


def opening(y=AFT_END):
    """The aft opening (and ramp door) outline: the shell section under the brow."""
    w, keel, top, _ = station(y)
    pts = [(x, z) for x, z in profile(y) if z < BROW]
    return [(w, BROW)] + pts


def shell(f):
    stations = ys(NOSE, BAY_FORE, .2)[:-1] + ys(BAY_FORE, AFT_END, .6)
    loft_rings(f, [ring(profile(y), y) for y in stations], "Skin", KEEL + 2.2)
    nose = ring(profile(NOSE), NOSE)
    c = sum(nose, Vector()) / len(nose)
    for i in range(len(nose) - 1):
        f.face([c, nose[i], nose[i + 1]], "Skin", (0, 1, 0))
    # Brow: the shell section above the opening, swept aft and up until it meets the ramp skin.
    brow = []
    for y in ys(AFT_END, TAIL, .3):
        t = (AFT_END - y) / (AFT_END - TAIL)
        upper = [(x, z) for x, z in profile(AFT_END) if z > BROW] + [(HALF_W, BROW), (0., BROW)]
        pts = []
        for x, z in upper:
            x2 = x * (1 - .35 * t)
            hull = hull_z(max(x2, .05), y) + EMBED * (1 - t) + .05
            pts.append((x2, z + (hull - z) * t ** 1.4 if z <= BROW + 1e-6 else max(z, hull)))
        brow.append(ring(pts, y))
    loft_rings(f, brow, "Skin", BROW + 1.5)
    end = brow[-1]
    c = sum(end, Vector()) / len(end)
    for i in range(len(end) - 1):
        f.face([c, end[i], end[i + 1]], "Skin", (0, -1, 0))
    # Aft face between the opening and the shell's outer skin above the brow line is the brow's own first ring.


def strakes(f):
    for sx in (1, -1):
        prev = None
        for y in ys(NOSE - .6, AFT_END + .05, .35):
            w, keel, top, s = station(y)
            if s < .35:
                prev = None
                continue
            p = Vector((sx * (w + .01), y, keel + min(.5, .3 * (top - keel)) - .05))
            if prev is not None:
                o = Vector((sx * .2, 0, -.04))
                f.loft([prev, p, p + Vector((0, 0, .03))], [prev + o, p + o, p + o + Vector((0, 0, .03))], "Mech")
                f.rod(prev + Vector((0, 0, .32)), p + Vector((0, 0, .32)), .035, "Dark", 6)
            prev = p
        for y in (NOSE - .5, NOSE - .85, NOSE - 1.2):
            w, keel, top, s = station(y)
            base = Vector((sx * (w + .02), y, keel + .55 * (top - keel) - .2))
            f.loft([base + Vector((0, .14, -.18)), base + Vector((0, -.14, -.18)), base + Vector((0, -.14, .18))],
                   [base + Vector((sx * .14, .02, -.1)), base + Vector((sx * .14, -.12, -.1)), base + Vector((sx * .14, -.12, .1))],
                   "Mech")


def trim(f):
    w = HALF_W
    y = AFT_END - .005
    # Hazard band on the brow's lower lip and down both jambs of the opening, black chevrons on it.
    band = .16
    f.face([Vector((-w + .1, y, BROW)), Vector((w - .1, y, BROW)), Vector((w - .1, y, BROW + band)), Vector((-w + .1, y, BROW + band))],
           "Hazard", (0, -1, 0))
    for x in ys(-w + .3, w - .3, .36):
        f.face([Vector((x, y - .002, BROW)), Vector((x + .12, y - .002, BROW)), Vector((x + .24, y - .002, BROW + band)),
                Vector((x + .12, y - .002, BROW + band))], "Dark", (0, -1, 0))
    # Tail light housing centred on the brow face, and the hinge knuckles under the keel edge.
    f.box((0, AFT_END - .12, BROW + .55), (.5, .24, .22), "Mech")
    f.box((0, AFT_END - .245, BROW + .55), (.36, .02, .12), "Hazard")
    for x in (-1.05, -.35, .35, 1.05):
        f.rod(Vector((x - .22, AFT_END - RAMP_T, KEEL)), Vector((x + .22, AFT_END - RAMP_T, KEEL)), .05, "Mech", 10)


def liner(f):
    y0, y1 = BAY_FORE + .2, AFT_END + .01
    w = HALF_W - INSET
    floor, roof = KEEL + .06, BROW - .02
    for sx in (1, -1):
        f.face([Vector((sx * w, y0, floor)), Vector((sx * w, y1, floor)), Vector((sx * w, y1, roof)), Vector((sx * w, y0, roof))],
               "BayLining", (-sx, 0, 0))
    f.face([Vector((-w, y0, floor)), Vector((w, y0, floor)), Vector((w, y1, floor)), Vector((-w, y1, floor))], "BayDeck", (0, 0, 1))
    f.face([Vector((-w, y0, roof)), Vector((w, y0, roof)), Vector((w, y1, roof)), Vector((-w, y1, roof))], "Dark", (0, 0, -1))
    f.face([Vector((-w, y0, floor)), Vector((w, y0, floor)), Vector((w, y0, roof)), Vector((-w, y0, roof))], "BayLining", (0, -1, 0))
    # The rim between the liner and the outer skin, round the opening.
    pts = opening()
    for (xa, za), (xb, zb) in zip(pts, pts[1:]):
        for sx in (1, -1):
            a, b = Vector((sx * xa, y1, za)), Vector((sx * xb, y1, zb))
            ai, bi = Vector((sx * min(abs(xa), w), y1, max(min(za, roof), floor))), Vector((sx * min(abs(xb), w), y1, max(min(zb, roof), floor)))
            f.face([a, b, bi, ai], "BayFrame", (0, -1, 0))


def frames(f):
    w = HALF_W - INSET
    floor, roof = KEEL + .06, BROW - .02
    for y in ys(BAY_FORE + .5, AFT_END + .35, .9):
        for sx in (1, -1):
            f.box((sx * (w - .05), y, (floor + roof) / 2), (.1, .12, roof - floor), "BayFrame")
        f.box((0, y, roof - .05), (2 * w, .12, .1), "BayFrame")
    for x in RAILS:
        f.box((x, (BAY_FORE + .3 + AFT_END) / 2, floor + .05), (.12, BAY_FORE + .3 - AFT_END, .1), "Mech")
        f.box((x, (BAY_FORE + .3 + AFT_END) / 2, floor + .105), (.05, BAY_FORE + .3 - AFT_END, .012), "Hazard")


def winch(f):
    roof = BROW - .02
    y = BAY_FORE + .75
    c = Vector((0, y, roof - .3))
    f.rod(c - Vector((.5, 0, 0)), c + Vector((.5, 0, 0)), .22, "Mech", 16)                  # drum
    for sx in (1, -1):
        f.rod(c + Vector((sx * .5, 0, 0)), c + Vector((sx * .56, 0, 0)), .29, "Dark", 16)    # flanges
        f.box((sx * .6, y, roof - .2), (.08, .45, .4), "BayFrame")                           # cheeks
    f.box((0, y - .45, c.z - .22), (.32, .2, .16), "Mech")                                  # fairlead
    for x in RAILS:                                                                         # roof latch rails
        f.box((x, (y - .4 + AFT_END + .3) / 2, roof - .07), (.12, y - .4 - AFT_END - .3, .12), "Mech")
        for yy in ys(y - .7, AFT_END + .6, 1.6):
            f.box((x, yy, roof - .19), (.08, .16, .14), "Dark")                             # latch hooks


def ramp():
    """The aft door, built closed in the plane y = AFT_END, in world coordinates."""
    f = Fittings()
    y_in, y_out = AFT_END - .01, AFT_END - .01 - RAMP_T
    pts = opening()
    outline = [Vector((x, 0, z)) for x, z in pts] + [Vector((-x, 0, z)) for x, z in reversed(pts) if x > 1e-6]
    inner = [p + Vector((0, y_in, 0)) for p in outline]
    outer = [p + Vector((0, y_out, 0)) for p in outline]
    centre = sum(inner, Vector()) / len(inner)
    for i in range(len(outline)):
        j = (i + 1) % len(outline)
        f.face([centre, inner[i], inner[j]], "BayLining", (0, 1, 0))
        f.face([centre + Vector((0, -RAMP_T, 0)), outer[i], outer[j]], "Skin", (0, -1, 0))
        q = [inner[i], inner[j], outer[j], outer[i]]
        f.face(q, "Dark", sum(q, Vector()) / 4 - centre)
    # Launch rail continuation on the inside face (on top once open); chevrons outside.
    for x in RAILS:
        f.box((x, y_in + .05, (KEEL + BROW) / 2), (.12, .1, BROW - KEEL - .1), "Mech")
    for z in ys(KEEL + .25, BROW - .35, .4):
        for x in (-.75, .75):
            a = Vector((x, y_out - .002, z))
            f.face([a + Vector((-.25, 0, 0)), a, a + Vector((.0, 0, .14)), a + Vector((-.25, 0, .14))], "Hazard", (0, -1, 0))
    f.box((0, y_out - .04, BROW - .25), (.6, .08, .12), "Mech")                              # top latch
    return f


def build():
    for old in [o for o in bpy.data.objects if o.name.startswith(("SkywellPod", "SkywellDoor", "SkywellRamp"))]:
        bpy.data.objects.remove(old)
    root = bpy.data.objects.new("SkywellPod", None)
    bpy.context.collection.objects.link(root)
    root.matrix_world = Matrix.Translation(ANCHOR)
    tris = 0
    for name, maker in (("SkywellPod_Shell", shell), ("SkywellPod_Strakes", strakes), ("SkywellPod_Trim", trim),
                        ("SkywellPod_Liner", liner), ("SkywellPod_Frames", frames), ("SkywellPod_Winch", winch)):
        f = Fittings()
        maker(f)
        obj = child_mesh(name, root)
        obj.matrix_world = Matrix.Translation(ANCHOR)
        f.install(obj)
        tris += sum(len(p.vertices) - 2 for p in obj.data.polygons)
    obj = child_mesh("SkywellRamp", root)
    obj.matrix_world = Matrix.Translation(Vector((0, AFT_END - .01 - RAMP_T, KEEL)))
    ramp().install(obj)
    tris += sum(len(p.vertices) - 2 for p in obj.data.polygons)
    assert tris <= BUDGET, f"Skywell pod is {tris} triangles, budget {BUDGET}"
    return root, tris


def review(root, opened):
    """Belly shots: forward quarter, side, below, and from aft looking into the tunnel."""
    RENDERS.mkdir(exist_ok=True)
    scene = bpy.context.scene
    door = bpy.data.objects["SkywellRamp"]
    door.rotation_euler = (1.658 * opened, 0, 0)          # top aft, 95 degrees
    cam = bpy.data.objects.get("SkywellReviewCam") or bpy.data.objects.new("SkywellReviewCam", bpy.data.cameras.new("SkywellReviewCam"))
    if cam.name not in scene.collection.objects:
        scene.collection.objects.link(cam)
    cam.data.lens = 35
    scene.camera = cam
    target = Vector((0, ANCHOR.y - 1, KEEL + 1.5))
    shots = {"quarter": target + Vector((-9, 13, -8.7)), "side": target + Vector((-16, 0, -.7)), "aft": target + Vector((-4, -15, -3.2))}
    scene.render.resolution_x, scene.render.resolution_y = 960, 600
    paths = []
    for label, eye in shots.items():
        cam.location = eye
        cam.rotation_euler = (target - eye).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = str(RENDERS / f"skywell_{label}_{'open' if opened else 'closed'}.png")
        bpy.ops.render.render(write_still=True)
        paths.append(scene.render.filepath)
    door.rotation_euler = (0, 0, 0)
    return paths


if __name__ == "__main__":
    root, tris = build()
    nodes, total = write_model(root, OUT)
    print(f"Skywell pod: {nodes} nodes, {total} triangles -> {OUT}")
    if "--review" in sys.argv:
        print(review(root, 1), review(root, 0))
