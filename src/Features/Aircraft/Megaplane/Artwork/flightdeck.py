"""Groza pilot station: one contoured main panel with flush multifunction displays under a
glareshield, a centre pedestal between the seats, side consoles and a roof-mounted overhead.
Metres, +Y forward, +Z up. The seats, the game's eye locator ("pilot") and every display
socket are placed here so the ergonomics stay consistent:
  eye 0.80 m over the seat cushion, glareshield top ~9 deg under the eye line,
  main displays ~0.8 m from the eye and tilted 20 deg back to face it.
"""
from math import cos, pi, radians, sin, tan

import bmesh
import bpy
import numpy as np
from mathutils import Vector

from bridge_instruments import (DARK, GO, LEGEND, RUBBER, SKIN, TRIM, bolt,
                                finished_quad, install_finished, join_rings, locator,
                                registration, spindle)
from forebody import Surface, child_mesh

SEATS = (-.52, .52)            # crew_room seats and seat mounts use the same x
SEAT_AFT = .07                 # seats, mounts and the eye sit this far aft of the source layout (knee and yoke room)
EYE_Z = 5.40                   # game eye = pilot locator + (0, .30, .26) in Blender axes
Y0, Z_ROW = 101.42, 4.97       # main panel face line at the centre, display row height
TILT = radians(20)
T = tan(TILT)
BOUNDS = (-2.0, -1.76, -1.32, -.88, -.44, 0., .44, .88, 1.32, 1.76, 2.0)
SCREEN = .34                   # atlas display faces, square
SYSTEMS = Vector((0, 101.34, 4.58))
TACTICAL_X = -.22
PEDESTAL_W = .18
RISE = .04                     # yoke lift over its first lap-height layout; more hides the captain's console display from the copilot
HUB = 4.661 + RISE
STICK_GRIP = Vector((SEATS[0] - .204, 100.962, 4.775 + RISE))   # on the aft face of the left yoke horn
THROTTLE_GRIP = Vector((-.07, 100.94, 4.90))             # on top of the two inboard T-handles


def plan_y(x):
    """The panel line is straight between the seats and wraps aft toward each pilot outboard."""
    return Y0 - .172 * max(0., abs(x) - .44) ** 2


class Plate:
    """A local frame: r to the right, f up the face, n out of the face."""

    def __init__(self, origin, right, up):
        self.o = Vector(origin)
        self.r = Vector(right).normalized()
        self.n = self.r.cross(Vector(up)).normalized()
        self.f = self.n.cross(self.r).normalized()

    def p(self, a, b, c=0.):
        return self.o + self.r * a + self.f * b + self.n * c

    def quad(self, a0, a1, b0, b1, c=0.):
        """BL, BR, TR, TL, the corner order the print registration expects."""
        return [self.p(a0, b0, c), self.p(a1, b0, c), self.p(a1, b1, c), self.p(a0, b1, c)]

    def box(self, s, a0, a1, b0, b1, c0, c1, mat, front=None):
        lo, hi = self.quad(a0, a1, b0, b1, c0), self.quad(a0, a1, b0, b1, c1)
        s.face(hi, front or mat, self.n)
        s.face(lo, mat, -self.n)
        for i in range(4):
            j = (i + 1) % 4
            side = (lo[i] + lo[j]) / 2 - (lo[0] + lo[2]) / 2
            s.face([lo[i], lo[j], hi[j], hi[i]], mat, side)


def ring_join(s, first, second, mat, outward):
    for i in range(len(first)):
        j = (i + 1) % len(first)
        s.face([first[i], first[j], second[j], second[i]], mat, outward(first[i], first[j]))


def mfd(s, plate, w, h, recess):
    """Flush display bezel with option keys down both sides and along the bottom."""
    def ring(dw, dh, c):
        return plate.quad(-(w+dw)/2, (w+dw)/2, -(h+dh)/2, (h+dh)/2, c)
    inner, chamfer = ring(.004, .004, .003), ring(.018, .018, .014)
    front, side = ring(.074, .062, .014), ring(.082, .070, 0)
    centre = plate.p(0, 0)

    def radial(a, b):
        return ((a + b) / 2 - centre) + plate.n * .02
    ring_join(s, inner, chamfer, DARK, lambda a, b: plate.n)
    ring_join(s, chamfer, front, RUBBER, lambda a, b: plate.n)
    ring_join(s, front, side, RUBBER, radial)
    if recess:
        s.face(plate.quad(-w/2-.003, w/2+.003, -h/2-.003, h/2+.003, .001), DARK, plate.n)
    keys = [(side * (w/2 + .021), (k - 2) * h * .2, .013, .011) for side in (-1, 1) for k in range(5)]
    keys += [((k - 2) * w * .19, -(h/2 + .017), .018, .009) for k in range(5)]
    for a, b, kw, kh in keys:
        plate.box(s, a - kw/2, a + kw/2, b - kh/2, b + kh/2, .014, .020, TRIM)


def switch_plate(s, finish, plate, width, depth, tile, tiles=None):
    """A 2:1 printed switch tile on a raised frame, with toggles standing on its painted insets
    (build_cabin_finish and build_deck_labels paint them at u .22/.41/.59/.78, v .33).
    tile is a cabin-finish print, or with tiles a backlit legend-atlas cell."""
    plate.box(s, -width/2 - .012, width/2 + .012, -depth/2 - .012, depth/2 + .012, 0, .006, TRIM, DARK)
    face = plate.quad(-width/2, width/2, -depth/2, depth/2, .0065)
    if tiles is None:
        finished_quad(s, finish, tile, face, plate.n)
    else:
        tiles[len(s.faces)] = tile
        s.face(face, LEGEND, plate.n)
    for i in range(4):
        a, b = (i - 1.5) * width * .185, -depth * .167
        plate.box(s, a - width*.045, a + width*.045, b - depth*.07, b + depth*.07, .0065, .011, DARK)
        stem = Plate(plate.p(a, b, .011), plate.r, plate.f)
        stem.box(s, -.0025, .0025, -.0025, .0025, 0, .022, TRIM if i != 1 else SKIN)


def profile(x, sill):
    """Panel cross-section at x, as world points: the display face, the glareshield hood with
    its mode-control face and lip, the deck forward to the windscreen sill, then the underside."""
    yc = plan_y(x)
    def Y(z): return (z - Z_ROW) * T
    sy, sz = sill(x)
    pts = ((Y(4.75), 4.75), (Y(5.185), 5.185), (.016, 5.188), (.010, 5.19), (.010, 5.255),
           (.060, 5.27), (.30, 5.222), (sy - .30 - yc, sz + .03), (sy - .30 - yc, sz - .12),
           (.22, 4.745), (-.03, 4.75))
    # Outboard of the last display the hood rolls down onto the panel top instead of ending blunt.
    fall = min(1., max(0., (abs(x) - 1.76) / (BOUNDS[-1] - 1.76))) * .85
    pts = [(dy, z - fall * (z - 5.188)) if 2 <= i <= 6 else (dy, z) for i, (dy, z) in enumerate(pts)]
    return [Vector((x, yc + dy, z)) for dy, z in pts]


def sill_from(glass):
    pts = [glass.matrix_world @ v.co for v in glass.data.vertices]
    low = min(p.z for p in pts)
    bottom = sorted((abs(p.x), p.y, p.z) for p in pts if p.z < low + .12)
    xs = [b[0] for b in bottom]
    def sill(x):
        a = abs(x)
        return float(np.interp(a, xs, [b[1] for b in bottom])), float(np.interp(a, xs, [b[2] for b in bottom]))
    return sill


def outward_of(a, b, extrude):
    return extrude.cross(b - a)


def main_panel(panel, glare, sill, finish):
    rings = [profile(x, sill) for x in BOUNDS]
    # The whole glareshield, lip included, is matte charcoal so nothing bright mirrors in the windscreen.
    bands = (SKIN, RUBBER, RUBBER, RUBBER, RUBBER, RUBBER, DARK, DARK, SKIN, SKIN, TRIM)
    for k, (a, b) in enumerate(zip(rings, rings[1:])):
        for i, mat in enumerate(bands):
            j = (i + 1) % len(a)
            target = glare if 1 <= i <= 6 else panel
            quad = [a[i], a[j], b[j], b[i]]
            if mat == SKIN:
                finished_quad(target, finish, "charcoal", quad, (b[i] - a[i]).cross(a[j] - a[i]))
            else:
                target.face(quad, mat, (b[i] - a[i]).cross(a[j] - a[i]))
        # The knee-well front wall drops from the underside to the floor.
        yc_a, yc_b = plan_y(a[0].x), plan_y(b[0].x)
        wall = [Vector((a[0].x, yc_a+.22, 4.11)), Vector((b[0].x, yc_b+.22, 4.11)),
                Vector((b[0].x, yc_b+.22, 4.745)), Vector((a[0].x, yc_a+.22, 4.745))]
        finished_quad(panel, finish, "charcoal", wall, (0, -1, 0))
    for ring, side in ((rings[0], -1), (rings[-1], 1)):
        # Start on the forward-most (convex) corner so Surface orients the concave cap correctly.
        k = max(range(len(ring)), key=lambda i: (ring[i].y, -ring[i].z))
        panel.face(ring[k-1:] + ring[:k-1], SKIN, (side, 0, 0))
        x, yc = ring[0].x, plan_y(ring[0].x)
        panel.face([Vector((x, yc+.22, 4.11)), Vector((x, yc+.22, 4.745)), Vector((x, yc+.5, 4.745)),
                    Vector((x, yc+.5, 4.11))], SKIN, (side, 0, 0))


def slot_plate(k, z=Z_ROW):
    xa, xb = BOUNDS[k], BOUNDS[k+1]
    a, b = Vector((xa, plan_y(xa), z)), Vector((xb, plan_y(xb), z))
    return Plate((a + b) / 2, b - a, (0, T, 1))


def prism(s, finish, x0, x1, rows):
    """A block of constant section across x: printed charcoal quads, plain end caps."""
    left = [Vector((x0, y, z)) for y, z in rows]
    right = [Vector((x1, y, z)) for y, z in rows]
    for i in range(len(rows)):
        j = (i + 1) % len(rows)
        finished_quad(s, finish, "charcoal", [left[i], left[j], right[j], right[i]],
                      (right[i] - left[i]).cross(left[j] - left[i]))
    s.face(left, SKIN, (-1, 0, 0))
    s.face(right, SKIN, (1, 0, 0))


def centre_stack(panel, finish):
    """Between the knee wells: carries the systems display, tilted like the main row."""
    def S(z): return SYSTEMS.y + (z - SYSTEMS.z) * T
    prism(panel, finish, -.36, .36,
          ((S(4.44), 4.11), (S(4.44), 4.44), (S(4.735), 4.735), (Y0+.22, 4.735), (Y0+.22, 4.11)))


def side_consoles(panel, finish, hw, tiles):
    for sign in (-1, 1):
        # Out to the sill: the outboard shelf carries the flight-control (captain) or cargo plate.
        x0, x1 = sorted((sign*.86, sign*1.62))
        rows = ((100.20, 4.11), (100.20, 4.66), (100.26, 4.70), (101.36, 4.72), (101.36, 4.11))
        prism(panel, finish, x0, x1, rows)
        rake = .02 / 1.10
        plates = ((100.46, "power"), (100.72, "breakers"), (100.98, "thermal"), (101.22, "comms_strip"))
        for y, tile in plates[:2] if sign < 0 else plates:
            z = 4.70 + (y - 100.26) * rake
            switch_plate(panel, finish, Plate((sign*1.08, y, z), (1, 0, 0), (0, 1, rake)),
                         .32, .16, tile)
        y = 100.62
        switch_plate(hw, None, Plate((sign*1.43, y, 4.70 + (y - 100.26) * rake), (1, 0, 0), (0, 1, rake)),
                     .30, .158, 10 if sign < 0 else 11, tiles)
    # The captain's radio/FMS display leans up from the front of the port console.
    y0, y1, a = 100.86, 101.17, radians(12)
    z0 = 4.70 + (y0 - 100.26) * rake
    z1 = z0 + (y1 - y0) * tan(a)
    wedge = ((y0 - .01, z0 - .01), (y0, z0 + .004), (y1, z1 + .004), (y1 + .03, z1 - .02), (y1 + .03, z0 - .01))
    left = [Vector((-1.27, y, z)) for y, z in wedge]
    right = [Vector((-.89, y, z)) for y, z in wedge]
    for i in range(len(wedge)):
        j = (i + 1) % len(wedge)
        panel.face([left[i], left[j], right[j], right[i]], SKIN, (right[i] - left[i]).cross(left[j] - left[i]))
    panel.face(left, SKIN, (-1, 0, 0))
    panel.face(right, SKIN, (1, 0, 0))
    return Plate((-1.08, (y0 + y1) / 2, (z0 + z1) / 2 + .004), (1, 0, 0), (0, cos(a), sin(a)))


def pedestal(nodes):
    """Centre pedestal between the seats: two switch strips, four throttles, trim wheel."""
    s, finish, smooth = Surface(), [], []
    w = PEDESTAL_W
    prism(s, finish, -w, w, ((100.10, 4.11), (100.10, 4.58), (100.14, 4.62), (101.02, 4.62), (101.10, 4.60),
                             (101.27, 4.45), (101.27, 4.11)))
    switch_plate(s, finish, Plate((0, 100.23, 4.62), (1, 0, 0), (0, 1, 0)), .30, .15, "comms_strip")
    switch_plate(s, finish, Plate((0, 100.45, 4.62), (1, 0, 0), (0, 1, 0)), .30, .15, "power")
    # Throttle quadrant: four levers in a raised gate, light T-handles standing clear of the knees.
    gate = Plate((0, 100.87, 4.62), (1, 0, 0), (0, 1, 0))
    gate.box(s, -.15, .15, -.14, .14, 0, .075, SKIN)
    for k in range(4):
        x = (k - 1.5) * .07
        gate.box(s, x - .010, x + .010, -.11, .11, .075, .0755, DARK)
        foot = Vector((x, 100.89, 4.695))
        grip = Vector((x, THROTTLE_GRIP.y + .01, THROTTLE_GRIP.z - .025))
        rise = grip - foot
        Plate(foot, (1, 0, 0), rise).box(s, -.0075, .0075, 0, rise.length, -.0075, .0075, DARK)
        Plate(grip, (1, 0, 0), (0, 0, 1)).box(s, -.03, .03, -.012, .012, -.016, .016, TRIM)
    # Trim wheel half sunk into the forward slope.
    centre, radius, n = Vector((0, 101.08, 4.575)), .068, 16
    rim =[[centre + Vector((dx, sin(a*2*pi/n)*radius*(.93 if a % 2 else 1), cos(a*2*pi/n)*radius*(.93 if a % 2 else 1)))
            for a in range(n)] for dx in (-.016, .016)]
    first = len(s.faces)
    join_rings(s, rim[0], rim[1], RUBBER, centre)
    smooth.extend(range(first, len(s.faces)))
    s.face(rim[0], DARK, (-1, 0, 0))
    s.face(rim[1], DARK, (1, 0, 0))
    install_finished(s, nodes["FlightDeck_Pedestal"], finish, smooth)


def glareshield_controls(hw, tiles, smooth):
    """Mode-control strip with four selectors, flanked by the warning and caution lamp strips."""
    # The strip stands 22 mm proud of the hood face (10 mm forward of Y0); the captions sit far
    # enough outboard that it never hides them from the other seat.
    face_y = Y0 - .012
    mcp = Plate((0, face_y, 5.222), (1, 0, 0), (0, 0, 1))
    mcp.box(hw, -.33, .33, -.033, .033, -.035, 0, RUBBER)
    tiles[len(hw.faces)] = 0
    hw.face(mcp.quad(-.32, .32, -.029, .029, .001), LEGEND, mcp.n)
    for u in (-.3125, -.104, .104, .3125):
        spindle(hw, smooth, u * .64, face_y - .001, 5.204, .0095)
    for x in (-.30, .30):
        lamp(hw, x, face_y - .001, 5.204, GO)
    def hood_face(x):
        # The faceted hood face between ring stations, not the smooth plan curve it is cut from.
        return float(np.interp(x, BOUNDS, [plan_y(b) for b in BOUNDS])) + .010
    for sign, tile, caps in ((-1, 2, 8), (1, 3, 9)):
        # Six legended annunciator caps per strip, printed left to right (build_deck_labels CAPS).
        for k in range(6):
            x = sign * (.52 + k * .068)
            lamp(hw, x, hood_face(x) - .001, 5.222, LEGEND, .05, .03)
            slot = 5 - k if sign < 0 else k
            tiles[len(hw.faces) - 1] = (caps, slot / 6, (slot + 1) / 6)
        x = sign * .42
        plate = Plate((x, hood_face(x) - .001, 5.222), (1, 0, 0), (0, 0, 1))
        plate.box(hw, -.05, .05, -.022, .022, -.012, 0, RUBBER)
        tiles[len(hw.faces)] = tile
        hw.face(plate.quad(-.047, .047, -.019, .019, .001), LEGEND, plate.n)


def lamp(s, x, y, z, lens, w=.026, h=.022):
    """Push-lamp standing 12 mm out of a vertical face at y, its lens facing aft."""
    plate = Plate((x, y, z), (1, 0, 0), (0, 0, 1))
    plate.box(s, -w/2, w/2, -h/2, h/2, -.012, .006, DARK)
    s.face(plate.quad(-w/2 + .004, w/2 - .004, -h/2 + .004, h/2 - .004, .0065), lens, plate.n)


OVERHEAD_TILES = (range(12, 19), range(19, 26))   # aft row, forward row: build_deck_labels SWITCHES


def overhead(hw, tiles, roof):
    """A roof-fixed overhead across the deck, faceted in seven columns that follow the roof's curve
    down outboard, its face sloping down toward the windscreen. Each column carries two backlit plates."""
    aft, fwd, half = 100.98, 101.74, .95
    columns = len(OVERHEAD_TILES[0])
    pitch = 2 * half / columns
    xs = [-half + i * pitch for i in range(columns + 1)]
    front = [Vector((x, fwd, roof(x, fwd) - .07)) for x in xs]
    back = [Vector((x, aft, roof(x, aft) - .13)) for x in xs]
    def lid(p): return Vector((p.x, p.y, roof(p.x, p.y) + .03))
    for col in range(columns):
        corners = [front[col], front[col + 1], back[col + 1], back[col]]
        face = Plate(sum(corners, Vector()) / 4, (front[col + 1] + back[col + 1] - front[col] - back[col]) / 2,
                     (back[col] + back[col + 1] - front[col] - front[col + 1]) / 2)
        hw.face(corners, SKIN, face.n)
        for a, b, out in ((front[col], front[col + 1], (0, 1, 0)), (back[col + 1], back[col], (0, -1, 0))):
            hw.face([a, b, lid(b), lid(a)], SKIN, out)
        for row, b in ((0, .15), (1, -.15)):        # face.f points aft: +b is the row nearer the crew
            switch_plate(hw, None, Plate(face.p(0, b, .003), face.r, face.f), pitch - .04, (pitch - .04) / 1.9,
                         OVERHEAD_TILES[row][col], tiles)
    for i, out in ((0, (-1, 0, 0)), (-1, (1, 0, 0))):
        a, b = front[i], back[i]
        hw.face([a, b, lid(b), lid(a)], SKIN, out)


def move_displays(nodes, plates, slanted_plate):
    """Carry each atlas display face rigidly onto its new socket; drop the old stand boxes."""
    displays = nodes["FlightDeck_Displays"]
    mesh = bmesh.new()
    mesh.from_mesh(displays.data)
    emit = {i for i, m in enumerate(displays.data.materials) if m.name.endswith("Display_Emit")}
    bmesh.ops.delete(mesh, geom=[f for f in mesh.faces if f.material_index not in emit], context="FACES")
    world, inverse = displays.matrix_world, displays.matrix_world.inverted()
    groups = []
    for f in mesh.faces:
        n = (world.to_3x3() @ f.normal).normalized()
        centre = world @ f.calc_center_median()
        for g in groups:
            if g["n"].dot(n) > .99 and (g["c"] - centre).length < .3:
                g["faces"].append(f)
                break
        else:
            groups.append({"n": n, "c": centre, "faces": [f]})
    upright = sorted((g for g in groups if abs(g["n"].z) < .3), key=lambda g: g["c"].x)
    inclined = [g for g in groups if abs(g["n"].z) >= .3]
    assert len(upright) == 7 and len(inclined) == 1, (len(upright), len(inclined))
    for g, target in [*zip(upright, plates), (inclined[0], slanted_plate)]:
        verts = {v for f in g["faces"] for v in f.verts}
        pts = [world @ v.co for v in verts]
        centre = sum(pts, Vector()) / len(pts)
        normal = g["n"]
        right = Vector((1, 0, 0))
        up = normal.cross(right).normalized()
        if up.z < 0:
            up = -up
        for v, p in zip(verts, pts):
            d = p - centre
            v.co = inverse @ target.p(d.dot(right), d.dot(up), .004)
    mesh.to_mesh(displays.data)
    mesh.free()
    displays.data.update()


def roof_probe(nodes):
    shells = [bpy.data.objects[n] for n in ("FlightDeck_CabinLiner", "Int_BridgeLining")]
    def roof(x, y):
        best = None
        for obj in shells:
            origin = obj.matrix_world.inverted() @ Vector((x, y, 5.5))
            ok, hit, _, _ = obj.ray_cast(origin, (0, 0, 1))
            if ok:
                z = (obj.matrix_world @ hit).z
                best = z if best is None else min(best, z)
        assert best is not None, (x, y)
        return best
    return roof


def place_locator(nodes, name, point):
    owner = nodes["Fuselage_Cockpit"]
    if name in nodes:
        obj = nodes[name]
        obj.location = Vector(point) - obj.parent.matrix_world.translation
    else:
        nodes[name] = locator(name, point, owner)


def fit_pilot_fascia(nodes):
    owner = nodes["Fuselage_Cockpit"]
    pilot = nodes["pilot"]
    p = pilot.matrix_world.translation
    pilot.location += Vector((SEATS[0], p.y - SEAT_AFT, EYE_Z - .26)) - p
    sill = sill_from(nodes["Glass_Canopy"])
    roof = roof_probe(nodes)

    panel, glare, bezels, hw = Surface(), Surface(), Surface(), Surface()
    panel_finish, hw_finish, tiles, smooth = [], [], {}, []
    main_panel(panel, glare, sill, panel_finish)
    centre_stack(panel, panel_finish)
    slanted = side_consoles(panel, panel_finish, hw, tiles)
    glareshield_controls(hw, tiles, smooth)
    overhead(hw, tiles, roof)

    slots = [slot_plate(k) for k in range(1, 9)]
    tactical = slots[3]
    atlas = slots[:3] + slots[4:]
    for plate in atlas:
        mfd(bezels, plate, SCREEN, SCREEN, False)
    mfd(hw, tactical, .372, .36, True)
    systems = Plate(SYSTEMS, (1, 0, 0), (0, T, 1))
    mfd(hw, systems, .63, .215, True)
    pedestal(nodes)
    mfd(bezels, slanted, .27, .262, False)
    move_displays(nodes, atlas, slanted)
    place_locator(nodes, "TacticalScreen", tactical.o)
    place_locator(nodes, "SystemsScreen", systems.o)
    # Panel flood (MegaplaneCabinLights) just aft of the overhead, aimed down the main panel.
    place_locator(nodes, "FlightDeck_LampPanel", (0, 100.90, roof(0, 100.90) - .26))
    # Where the game's seated pilot puts the captain's palms (MegaplaneTemplate.FitCockpit moves
    # the donor stick and throttle levers there): the yoke's left horn and the inboard throttles.
    place_locator(nodes, "FlightDeck_StickGrip", STICK_GRIP)
    place_locator(nodes, "FlightDeck_ThrottleGrip", THROTTLE_GRIP)

    install_finished(panel, nodes["FlightDeck_Panel"], panel_finish)
    for name, surface in (("FlightDeck_Glareshield", glare), ("FlightDeck_InstrumentBridge", hw),
                          ("Int_AvionicsBezels", bezels)):
        obj = nodes.get(name) or child_mesh(name, owner)
        nodes[name] = obj
        if surface is hw:
            install_finished(hw, obj, hw_finish, smooth)
            registration(obj, tiles)
        else:
            surface.install(obj)
    flight_yokes(nodes)


def flight_yokes(nodes):
    """Short control columns between each pilot's knees, hubs just above the knees (the seated
    pilot's knees reach z 4.69, so a lower hub disappears into them)."""
    from bridge_instruments import AFT, rounded_rectangle, finished_quad as fq
    controls, finish, smooth_faces = Surface(), [], []
    for x in SEATS:
        column = ((101.31, 4.12), (101.27, 4.44+RISE/2), (101.067, 4.64+RISE), (101.085, 4.70+RISE), (101.374, 4.51+RISE), (101.414, 4.12))
        left = [Vector((x-.062, y, z)) for y, z in column]
        right = [Vector((x+.062, y, z)) for y, z in column]
        for i in range(len(column)):
            j = (i + 1) % len(column)
            controls.face([left[i], left[j], right[j], right[i]], SKIN,
                          (right[i] - left[i]).cross(left[j] - left[i]))
        controls.face(left, SKIN, (-1, 0, 0))
        controls.face(right, SKIN, (1, 0, 0))
        hub_front = rounded_rectangle(x, 100.97, HUB, .158, .158, .022)
        hub_lip = rounded_rectangle(x, 100.985, HUB, .176, .169, .024)
        hub_back = rounded_rectangle(x, 101.067, HUB, .186, .182, .026)
        centre = Vector((x, 101.021, HUB))
        join_rings(controls, hub_front, hub_lip, TRIM, centre)
        join_rings(controls, hub_lip, hub_back, SKIN, centre)
        controls.face(hub_front, TRIM, AFT)
        controls.face(hub_back, SKIN, (0, 1, 0))
        fq(controls, finish, "charcoal", [Vector((x+u, 100.968, HUB+v)) for u, v in
                                          ((-.064,-.060),(.064,-.060),(.064,.060),(-.064,.060))], AFT)
        for side in (-1, 1):
            shape = ((.068,101.015,4.632+RISE,.021), (.182,101.002,4.676+RISE,.019), (.201,100.995,4.710+RISE,.023),
                     (.207,100.984,4.744+RISE,.029), (.201,100.981,4.776+RISE,.026),
                     (.203,100.982,4.808+RISE,.030), (.204,100.987,4.823+RISE,.023))
            path = [Vector((x+side*dx, y, z)) for dx, y, z, _ in shape]
            rings = []
            for i, point in enumerate(path):
                tangent = (path[min(i+1, len(path)-1)] - path[max(i-1, 0)]).normalized()
                across = tangent.cross(Vector((0, 1, 0))).normalized()
                forward = across.cross(tangent).normalized()
                rings.append([point + shape[i][3] * (forward*cos(k*pi/4) + across*sin(k*pi/4)*.86)
                              for k in range(8)])
            first = len(controls.faces)
            for i, (a, b) in enumerate(zip(rings, rings[1:])):
                join_rings(controls, a, b, RUBBER if i >= 2 else TRIM, (path[i]+path[i+1])*.5)
            smooth_faces.extend(range(first, len(controls.faces)))
            controls.face(rings[-1], RUBBER, (0, 0, 1))
            for z in (4.61+RISE, 4.711+RISE):
                bolt(controls, x+side*.052, 100.967, z, .0055)
    install_finished(controls, nodes["FlightDeck_Yokes"], finish, smooth_faces)



def frame_displays(nodes):
    """The crew room trims this node; fit_pilot_fascia fills it with the pilot-station bezels."""
    bezel = child_mesh("Int_AvionicsBezels", nodes["Fuselage_Cockpit"])
    nodes[bezel.name] = bezel