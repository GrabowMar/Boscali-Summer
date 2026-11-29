"""Check the exported bridge from the game's pilot eye, including its physical apertures.
Run with Blender --background --factory-startup --python-exit-code 1 --python verify_bridge.py.
"""
from pathlib import Path
import sys
import bpy
from math import atan2, cos, degrees, radians, sin

from mathutils import Vector
from mathutils.kdtree import KDTree

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from bsmp import read_model
from bridge_instruments import LEGEND_ROWS

BRIDGE_FACES = 3080   # glareshield + instrument bridge polygons in the current build; the budget allows +10 %


def surface_distance(obj, point):
    ok, hit, _, _ = obj.closest_point_on_mesh(obj.matrix_world.inverted() @ point)
    assert ok, obj.name
    return (obj.matrix_world @ hit - point).length


def check_hands_and_faces(nodes, eye, shell):
    """The seated pilot's palms land on the yoke horn and the throttles (MegaplaneTemplate.FitHandControls),
    6 cm hand spheres clear every display face, and the runtime faces turn to both pilots' eyes."""
    stick = nodes["FlightDeck_StickGrip"].matrix_world.translation
    throttle = nodes["FlightDeck_ThrottleGrip"].matrix_world.translation
    assert nodes["FlightDeck_StickGrip"].parent == shell and nodes["FlightDeck_ThrottleGrip"].parent == shell
    assert surface_distance(nodes["FlightDeck_Yokes"], stick) < .05, "The stick hand misses the yoke horn"
    assert surface_distance(nodes["FlightDeck_Pedestal"], throttle) < .05, "The throttle hand misses the levers"
    assert abs(stick.x - nodes["FlightDeck_SeatMount_Pilot"].matrix_world.translation.x) < .3
    out = Vector((0, -cos(radians(20)), sin(radians(20))))
    sockets = [("TacticalScreen", .372, .36), ("SystemsScreen", .63, .215)]
    for hand in (stick, throttle):
        assert surface_distance(nodes["FlightDeck_Displays"], hand) > .06, "A hand rests on a display face"
        for name, width, height in sockets:
            local = hand - nodes[name].matrix_world.translation
            up = out.cross(Vector((1, 0, 0))).normalized()
            inside = abs(local.x) < width/2 + .06 and abs(local.dot(up)) < height/2 + .06
            assert not (inside and abs(local.dot(out)) < .06), f"A hand rests on the {name} face"
    copilot = Vector((nodes["FlightDeck_SeatMount_Copilot"].matrix_world.translation.x, eye.y, eye.z))
    for name, _, _ in sockets:
        for seat_eye in (eye, copilot):
            look = seat_eye - nodes[name].matrix_world.translation
            # The tilt sign: in side view the face points within 25 deg of each eye (the lateral angle is the
            # seat's); the systems face sits low between the knees and shares the main row's 20 deg, so 35.
            pitch = degrees(out.angle(Vector((0, look.y, look.z))))
            assert pitch < (25 if name == "TacticalScreen" else 35), f"{name} is tilted {pitch:.0f} deg away from a pilot's eye"
        look = (eye - nodes["TacticalScreen"].matrix_world.translation).normalized()
        assert degrees(out.angle(look)) < 25, "The tactical display does not face the captain"


def check_overhead(nodes):
    """Fourteen backlit overhead plates, each printing its own atlas cell."""
    bridge = nodes["FlightDeck_InstrumentBridge"]
    uv = bridge.data.uv_layers.active.uv
    cells = []
    for p in bridge.data.polygons:
        if not bridge.data.materials[p.material_index].name.endswith("DeckLegend_Emit"):
            continue
        if (bridge.matrix_world @ p.center).z < 5.8:
            continue
        u = sum(uv[i].vector.x for i in p.loop_indices) / p.loop_total
        v = sum(uv[i].vector.y for i in p.loop_indices) / p.loop_total
        cells.append((int(u * 4), int(v * LEGEND_ROWS)))    # the export triangulates: two faces per plate
    assert len(set(cells)) == 14 and all(cells.count(c) == 2 for c in cells), \
        f"Overhead plates repeat their print: {sorted(cells)}"


def before_target(obj, inverse, eye, target):
    origin = inverse @ eye
    ray = inverse @ target - origin
    return obj.ray_cast(origin, ray.normalized(), distance=ray.length - .0005)[0]


def inspect(model_file=None, assets=None):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    assets = assets or HERE.parent / "Assets" / "Source" / "megaplane"
    nodes = {o.name:o for o in read_model(model_file or assets/"megaplane.mesh.gz", assets)}
    bpy.context.view_layer.update()
    eye = nodes["pilot"].matrix_world.translation + Vector((0, .30, .26))
    blockers = [(o, o.matrix_world.inverted()) for o in nodes.values() if o.type == "MESH" and o.name.startswith(
        ("FlightDeck_", "Detail_Windscreen", "Glass_Canopy", "Int_Avionics", "Int_Bridge",
         "ForeCheek", "BridgeCrown", "Fuselage_Cockpit"))]
    backs = [nodes[n] for n in ("Fuselage_Cockpit", "Glass_Canopy", "Detail_WindscreenFrames",
                                "BridgeCrown", "ForeCheek_L", "ForeCheek_R")]
    shell = nodes["Fuselage_Cockpit"]
    lining, surround = nodes["Int_BridgeLining"], nodes["Detail_WindscreenFrames"]
    pressure_skin = KDTree(len(lining.data.vertices))
    for v in lining.data.vertices:
        pressure_skin.insert(lining.matrix_world @ v.co, v.index)
    pressure_skin.balance()
    for v in surround.data.vertices:
        p = surround.matrix_world @ v.co
        old = Vector((p.x*.988,p.y-.15,p.z*.986))
        pressed = p + (old-p).normalized()*.012
        assert pressure_skin.find(pressed)[2] < .0001, "A window post lacks its pressed inner cover"
        assert pressure_skin.find(old)[2] > .001, "A split liner triangle stayed at its old offset and tears the header"
    printed_corners = {tuple(round(a,5) for a in v.co) for v in surround.data.vertices}
    bridge = [nodes["FlightDeck_Glareshield"], nodes["FlightDeck_InstrumentBridge"]]
    assert all(o.parent == shell for o in bridge)
    coaming = bridge[0]
    seen, _, normal, _ = coaming.ray_cast(
        coaming.matrix_world.inverted() @ Vector((eye.x, 100.9, 5.222)), (0,1,0))
    assert seen and normal.y < -.95, "The glareshield's mode-control face must face the pilot"
    # Over-nose view: the glareshield top 8-12 deg under the horizontal eye line.
    top = max(atan2((coaming.matrix_world @ v.co).z - eye.z, (coaming.matrix_world @ v.co).y - eye.y)
              for v in coaming.data.vertices if abs((coaming.matrix_world @ v.co).x - eye.x) < .3)
    assert -12 <= degrees(top) <= -8, f"Glareshield top at {degrees(top):.1f} deg from the eye line"
    seat = nodes["FlightDeck_SeatMount_Pilot"].matrix_world.translation
    assert abs(seat.x - eye.x) < .01, "The game eye is not over the pilot seat"
    old_panel = nodes["FlightDeck_Panel"]
    assert all(not old_panel.data.materials[p.material_index].name.endswith("_Annunciator_Emit")
               for p in old_panel.data.polygons), "The legacy unhooded warning blocks are still fitted"
    triangle_count = sum(len(o.data.polygons) for o in bridge)
    assert 350 < triangle_count < BRIDGE_FACES * 1.1, f"Unexpected flight-deck geometry cost: {triangle_count}"
    clearance = 100
    for o in (*bridge, old_panel):
        for v in o.data.vertices:
            p = o.matrix_world @ v.co
            ray_origin = Vector((p.x, 130., p.z))
            hits = []
            for wall in backs:
                found, hit, _, _ = wall.ray_cast(wall.matrix_world.inverted() @ ray_origin, (0,-1,0))
                if found:
                    hits.append((wall.matrix_world @ hit).y)
            assert hits, f"{o.name} extends outside the fuselage silhouette at {tuple(p)}"
            clearance = min(clearance, max(hits) - p.y)
    assert clearance > .045, f"Cockpit instrument mesh approaches the outer skin: {clearance:.3f} m"

    n = 0
    # The game tilts both runtime faces 20 deg back on their sockets (MegaplaneTemplate.ScreenTilt).
    up, out = Vector((0, sin(radians(20)), cos(radians(20)))), Vector((0, -cos(radians(20)), sin(radians(20))))
    for name, width, height in (("TacticalScreen", .372, .36), ("SystemsScreen", .63, .215)):
        socket = nodes[name]
        assert socket.parent == shell
        for i in range(11):
            for j in range(9):
                target = socket.matrix_world.translation + Vector(((i/10-.5)*width,0,0)) + up*(j/8-.5)*height + out*.003
                for o, inv in blockers:
                    assert not before_target(o, inv, eye, target), f"{o.name} obscures {name} at {i},{j}"
                n += 1

    displays = nodes["FlightDeck_Displays"]
    screens, pedestal = {}, set()
    for p in displays.data.polygons:
        if not displays.data.materials[p.material_index].name.endswith("Display_Emit"):
            continue
        points = [displays.matrix_world @ displays.data.vertices[i].co for i in p.vertices]
        if p.normal.z > .7:
            pedestal.update(tuple(q) for q in points)
            continue
        mid = sum(q.x for q in points) / len(points)
        key = next((k for k in screens if abs(k - mid) < .2), mid)
        screens.setdefault(key, set()).update(tuple(round(c, 5) for c in q) for q in points)
    screens = {k: list(map(Vector, v)) for k, v in screens.items()}
    assert len(screens) == 7 and all(len(v) == 4 for v in screens.values()) and len(pedestal) == 4, \
        "Missing a flight-deck display aperture"
    for points in screens.values():
        centre = sum(points, Vector()) / 4
        seat_eye = eye.copy()
        if centre.x > 0:
            seat_eye.x = nodes["FlightDeck_SeatMount_Copilot"].matrix_world.translation.x
        if abs(centre.x - seat_eye.x) < .2:
            # Seats sit SEAT_AFT back for knee room; large-aircraft panels sit 0.7-0.95 m from the eye.
            assert .65 <= (centre - seat_eye).length <= .95, f"Primary display {(centre - seat_eye).length:.2f} m from the eye"
        a, b, c, d = sorted(points, key=lambda q: (q.z, q.x))
        for i in range(1, 10):
            for j in range(1, 10):
                target = a.lerp(b, i/10).lerp(c.lerp(d, i/10), j/10) + (seat_eye - centre).normalized() * .002
                for o, inv in blockers:
                    assert not before_target(o, inv, seat_eye, target), f"{o.name} obscures a main display at {target}"
                n += 1

    front_left, front_right, back_left, back_right = map(Vector, sorted(pedestal, key=lambda q:(q[1], q[0])))
    fascia = [(o, inv) for o, inv in blockers if o.name in ("FlightDeck_Panel", "FlightDeck_CabinLiner")]
    knee_samples = 0
    for label in ("Pilot", "Copilot"):
        mount = nodes["FlightDeck_SeatMount_" + label].matrix_world.translation
        seat_eye = Vector((mount.x, eye.y, eye.z))
        for u in (.15, .5, .85):
            for v in (.15, .5, .85):
                target = front_left.lerp(front_right, u).lerp(back_left.lerp(back_right, u), v)
                for o, inv in blockers:
                    assert not before_target(o, inv, seat_eye, target), f"{o.name} obscures the console display from {label}"
                n += 1
        for side in (-.24, -.12, 0, .12, .24):
            for height in (4.39, 4.47, 4.55, 4.63):
                knee = Vector((mount.x + side, mount.y - .25, height))
                for o, inv in fascia:
                    assert not before_target(o, inv, knee, knee + Vector((0,.79,0))), f"{o.name} crosses the {label} knee well"
                knee_samples += 1
    check_hands_and_faces(nodes, eye, shell)
    check_overhead(nodes)
    print(f"Bridge: {triangle_count} triangles, outer-skin clearance {clearance:.3f} m, {n} pilot sight rays clear.")
    print("Hands on the yoke horn and throttles, clear of every display; runtime faces turned to both eyes; 14 distinct overhead plates.")
    print(f"Main panel: 7 displays and the console display unobstructed, {knee_samples} clear knee-well samples.")
    print(f"Windshield: all {len(printed_corners)} physical surround corners seated on the 12 mm backing, no stranded seam vertices.")
    print("Glareshield sight line, seat/eye alignment and removal of the obsolete warning blocks verified.")


if __name__ == "__main__":
    inspect()
