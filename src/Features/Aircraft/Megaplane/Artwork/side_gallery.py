"""Close the voids behind the Groza's raked glazing band. Metres, +Y forward, absolute z.

The band sweeps back to x 7.3, y 90.6, but the crew capsule is only 2.4 m wide, so its outer panes
looked into the open forebody. Each side now has an equipment gallery between the capsule and the
glass, the flight deck gets window shelves under its side panes, and a headliner roofs the deck
below the crown bay frames that used to hang into it.
"""
import bpy
import numpy as np
from mathutils import Vector

from crew_room import (BODY, DARK, EDGE, FLOOR, FLOOR_MAT, INSULATION, LINER, PANEL, PIPING,
                       THROAT, Frame, section)

W_IN = 2.52          # gallery inner wall: just outboard of the capsule (widest floor half-width 2.47, at the throat)
Y_AFT = 90.45        # gallery aft wall, behind the last pane
CAP = 6.22           # deck headliner crown: under the crown bay frames (lowest 6.26) and the crew roof bridges
HEAD_FROM = 98.10    # headliner starts aft of the crown frames (98.15) and forward of the 98.01 roof bridge
RACK_TILES = ("breakers", "power", "thermal", "comms_strip", "engineering", "cargo", "nav", "comms")


def glass_edges(glass):
    """Lower and upper edges of the starboard glazing band as (y, |x|, z), aft to nose; port mirrors it."""
    world = [glass.matrix_world @ v.co for v in glass.data.vertices]
    bottom, top = [], []
    for poly in glass.data.polygons:
        corners = sorted((world[i] for i in poly.vertices), key=lambda p: p.z)
        bottom += corners[:2]
        top += corners[2:]
    return [sorted((p.y, p.x, p.z) for p in edge if p.x > 0) for edge in (bottom, top)]


def along(edge, y):
    ys, xs, zs = zip(*edge)
    return float(np.interp(y, ys, xs)), float(np.interp(y, ys, zs))


def capsule(y):
    """The crew capsule's cross-section at y, interpolated between BODY rows."""
    rows = [section(r) for r in BODY]
    stations = [r[0] for r in BODY]
    return [(float(np.interp(y, stations, [s[k][0] for s in rows])),
             float(np.interp(y, stations, [s[k][1] for s in rows])) + FLOOR) for k in range(len(rows[0]))]


def lining_probe(lining):
    inverse = lining.matrix_world.inverted()
    def lining_z(x, y):
        ok, hit, _, _ = lining.ray_cast(inverse @ Vector((x, y, 5.5)), (0, 0, 1))
        return (lining.matrix_world @ hit).z if ok else None
    return lining_z


def deck_headliner(f, glass, lining):
    """A shallow vaulted headliner from the crew roof step to the windscreen header, edge-sealed to the
    capsule roof aft of the throat and to the glazing's top edge forward of it. f has an absolute origin."""
    _, top = glass_edges(glass)
    lining_z = lining_probe(lining)
    us = (-1, -.78, -.52, -.26, 0, .26, .52, .78, 1)
    rows = []
    for y in (HEAD_FROM, 98.95, THROAT, 99.74, 100.24, 100.76, 101.25, 101.75, 102.26, 102.77):
        if y < THROAT:
            span, edge_z = capsule(y)[4]                       # roof corner of the capsule
        else:
            span, edge_z = along(top, y)
            span, edge_z = span - .03, edge_z - .01
        centre = min(CAP, (lining_z(0, y) or CAP + 1) - .03)
        row = []
        for u in us:
            x = u * span
            z = edge_z + (centre - edge_z) * (1 - u * u)
            above = lining_z(x, y)
            if above is not None and abs(u) < 1:
                z = max(edge_z, min(z, above - .02))
            row.append((x, y, z))
        rows.append(row)
    for a, b in zip(rows, rows[1:]):
        for j in range(len(us) - 1):
            quad = [a[j], a[j+1], b[j+1], b[j]]
            if a[0][1] >= THROAT and abs(us[j]) < .9 and abs(us[j+1]) < .9:
                f.finish_face(quad, "headliner", (0, 0, -1))
            else:
                f.face(quad, INSULATION, (0, 0, -1))
    # Transverse ribs: the throat beam and one over the seats, shallow enough to keep 2.05 m over the aisle.
    for row in (rows[2], rows[4]):
        lo_a = [(x, y - .04, z - .035) for x, y, z in row]
        lo_b = [(x, y + .04, z - .035) for x, y, z in row]
        hi_a = [(x, y - .04, z + .01) for x, y, z in row]
        hi_b = [(x, y + .04, z + .01) for x, y, z in row]
        for j in range(len(row) - 1):
            f.face([lo_a[j], lo_a[j+1], lo_b[j+1], lo_b[j]], LINER, (0, 0, -1))
            f.face([hi_a[j], hi_a[j+1], lo_a[j+1], lo_a[j]], LINER, (0, -1, 0))
            f.face([hi_b[j], hi_b[j+1], lo_b[j+1], lo_b[j]], LINER, (0, 1, 0))

    def head_z(x, row):
        return float(np.interp(x, [p[0] for p in row], [p[2] for p in row]))

    # Aft step: the crew roof stands higher than the headliner; close the gap facing aft.
    roof = capsule(HEAD_FROM)
    for sign in (-1, 1):
        xs = (0, .47, .935, 1.29, roof[4][0])
        cap_z = [float(np.interp(x, [roof[6][0], roof[5][0], roof[4][0]], [roof[6][1], roof[5][1], roof[4][1]]))
                 for x in xs]
        for x0, x1, z0, z1 in zip(xs, xs[1:], cap_z, cap_z[1:]):
            h0, h1 = head_z(sign*x0, rows[0]), head_z(sign*x1, rows[0])
            if z0 - h0 > .003 or z1 - h1 > .003:
                f.face([(sign*x0, HEAD_FROM, h0), (sign*x1, HEAD_FROM, h1),
                        (sign*x1, HEAD_FROM, max(z1, h1)), (sign*x0, HEAD_FROM, max(z0, h0))], LINER, (0, -1, 0))
    # Throat header: between the capsule's sloped shoulder and the headliner, facing the deck.
    throat = capsule(THROAT)
    kick, shoulder, corner = throat[2], throat[3], throat[4]
    gallery_top = along(top, THROAT)[1]
    span = rows[2][-1][0]
    for sign in (-1, 1):
        cols = [(float(x), float(np.interp(x, [corner[0], shoulder[0]], [corner[1], shoulder[1]])))
                for x in np.linspace(corner[0] - .03, shoulder[0], 5)]
        cols += [kick, (kick[0] + .001, FLOOR), (W_IN, FLOOR), (W_IN + .001, gallery_top), (span, gallery_top)]
        for (x0, b0), (x1, b1) in zip(cols, cols[1:]):
            t0, t1 = head_z(sign*x0, rows[2]), head_z(sign*x1, rows[2])
            if t0 - b0 > .003 or t1 - b1 > .003:
                f.face([(sign*x0, THROAT, b0), (sign*x1, THROAT, b1),
                        (sign*x1, THROAT, max(t1, b1)), (sign*x0, THROAT, max(t0, b0))], PANEL, (0, 1, 0))


def gallery(f, bottom, top, sign):
    """One side's equipment gallery: floor, sill wall, ceiling, inner wall, end walls and its fittings."""
    knots = {round(y, 2) for y, _, _ in bottom + top if Y_AFT + .2 < y < THROAT - .2}
    sections = []
    for y in sorted(knots | {Y_AFT, THROAT}):
        (xb, zb), (xt, zt) = along(bottom, y), along(top, y)
        sections.append((y, xt - .03, zt, [(W_IN, FLOOR), (xb - .04, FLOOR), (xb - .04, zb - .01),
                                           (xt - .03, zt), (W_IN, zt)]))
    s = sign
    for (ya, _, _, a), (yb, _, _, b) in zip(sections, sections[1:]):
        for i, mat, normal in ((0, FLOOR_MAT, (0, 0, 1)), (1, PANEL, (-s, 0, 0)),
                               (3, LINER, (0, 0, -1)), (4, PANEL, (s, 0, 0))):
            j = (i + 1) % 5
            f.face([(s*a[i][0], ya, a[i][1]), (s*a[j][0], ya, a[j][1]),
                    (s*b[j][0], yb, b[j][1]), (s*b[i][0], yb, b[i][1])], mat, normal)
    for (y, _, _, ring), facing, lift in ((sections[0], 1, 0), (sections[-1], -1, 0), (sections[-1], 1, .01)):
        f.face([(s*x, y + facing*lift, z) for x, z in ring], PANEL, (0, facing, 0))
    # Ceiling ribs at each pane station, and a hand/sill rail just inside the glass.
    for y, xt, zt, ring in sections[1:-1]:
        f.slab(s*(W_IN + xt) / 2, y, zt - .035, xt - W_IN, .07, .07, LINER, .015)
    for (ya, _, _, a), (yb, _, _, b) in zip(sections, sections[1:]):
        f.rod((s*(a[2][0] - .05), ya, a[2][1] - .05), (s*(b[2][0] - .05), yb, b[2][1] - .05), .018, EDGE, 6)
    # Services along the inner wall: a pipe run and a cable conduit above the racks.
    for z, radius, mat in ((FLOOR + 1.74, .032, PIPING), (FLOOR + 1.83, .016, EDGE)):
        f.rod((s*(W_IN + .06), Y_AFT, z), (s*(W_IN + .06), THROAT, z), radius, mat, 8)
    # Avionics racks against the inner wall, each with a louvred lower door and a printed upper panel.
    for k, y in enumerate(np.arange(Y_AFT + .75, THROAT - .45, 1.0)):
        y = float(y)
        f.slab(s*(W_IN + .21), y, FLOOR + .80, .42, .86, 1.60, PANEL, .02)
        x = s*(W_IN + .422)
        for z0, z1, tile in ((FLOOR + .12, FLOOR + .88, "vent"),
                             (FLOOR + 1.02, FLOOR + 1.40, RACK_TILES[k % len(RACK_TILES)])):
            f.finish_face([(x, y - s*.38, z0), (x, y + s*.38, z0), (x, y + s*.38, z1), (x, y - s*.38, z1)],
                          tile, (s, 0, 0))
    # Walkway treads outboard of the racks.
    for y in np.arange(Y_AFT + .45, THROAT - .9, .92):
        y = float(y)
        x0, x1 = W_IN + .55, W_IN + 1.45
        f.finish_face([(s*x0, y, FLOOR + .006), (s*x1, y, FLOOR + .006),
                       (s*x1, y + .84, FLOOR + .006), (s*x0, y + .84, FLOOR + .006)], "nonskid", (0, 0, 1))
    # Service hatch in the aft wall.
    c, w, h = s*(W_IN + 1.05), .78, 1.56
    f.panel(c, Y_AFT + .02, FLOOR + .82, w + .12, h + .14, .04, DARK, .05)
    y = Y_AFT + .042
    f.finish_face([(c + w/2, y, FLOOR + .04), (c - w/2, y, FLOOR + .04),
                   (c - w/2, y, FLOOR + .04 + h), (c + w/2, y, FLOOR + .04 + h)], "hatch", (0, 1, 0))


def window_shelves(f, bottom):
    """Forward of the throat the deck is open to its side panes: shelve the drop under them."""
    stations = [r[0] for r in BODY]
    for sign in (-1, 1):
        rows = []
        for y in (THROAT, 99.73, 100.24, 100.74, 101.25, 101.76, 102.25, BODY[-1][0]):
            wall = float(np.interp(y, stations, [r[2] for r in BODY]))
            sill = float(np.interp(y, stations, [r[4] for r in BODY])) + FLOOR
            xb, zb = along(bottom, y)
            rows.append(((sign*wall, y, sill), (sign*(xb - .03), y, zb - .012)))
        for (a_in, a_out), (b_in, b_out) in zip(rows, rows[1:]):
            f.face([a_in, a_out, b_out, b_in], PANEL, (0, 0, 1))
        for (_, a_out), (_, b_out) in zip(rows, rows[1:]):
            f.rod(Vector(a_out) + Vector((-sign*.04, 0, .015)), Vector(b_out) + Vector((-sign*.04, 0, .015)),
                  .015, EDGE, 6)


def fit_side_galleries(nodes, owner):
    bottom, top = glass_edges(bpy.data.objects["Glass_Canopy"])
    f = Frame((0, 0, 0))
    for sign in (-1, 1):
        gallery(f, bottom, top, sign)
    window_shelves(f, bottom)
    return f.finish("FlightDeck_SideGalleries", owner)
