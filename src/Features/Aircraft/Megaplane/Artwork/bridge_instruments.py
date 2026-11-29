"""Groza flight-deck palette and shared mesh helpers, and the pressed inner faces of the
windscreen posts. +Y is forward. The pilot station itself is built in flightdeck.py.
"""
from math import cos, pi, sin
from pathlib import Path

import bpy
from mathutils import Vector, kdtree

from cabin_finish import assign_finish, assign_projected_finish
from finish import new_paint

SKIN = "DeckBinnacle"
RUBBER = "DeckPadding"
TRIM = "DeckRail"
DARK = "DeckRecess"
WITNESS = "DeckWitness_Emit"
WARN = "DeckWarn_Emit"
GO = "DeckGo_Emit"
LEGEND = "DeckLegend_Emit"
AFT = (0, -1, 0)
# Charcoal panels (the concept's), light grey hardware, black screens. Large panel faces carry
# the cabin-finish "charcoal" print (seams and screw heads), so SKIN is their fallback colour.
LEGEND_ROWS = 7                # build_deck_labels atlas: 4 columns x LEGEND_ROWS cells
BRIDGE_PALETTE = (
    (SKIN, (.062, .068, .074), .28),
    (RUBBER, (.042, .047, .052), .21),
    (TRIM, (.30, .31, .32), .39),
    (DARK, (.019, .023, .024), .24),
    (WITNESS, (.61, .239, .048), .32),
    (WARN, (.62, .045, .03), .32),
    (GO, (.09, .46, .16), .32),
    (LEGEND, (.55, .61, .58), .27),
)


def materials():
    for name, rgb, gloss in BRIDGE_PALETTE:
        mat = new_paint(name, rgb, gloss)
        if name == TRIM:
            mat["bsmp_values"] = [*rgb, .30, gloss, 1.]
            mat.node_tree.nodes["Principled BSDF"].inputs["Metallic"].default_value = .30
        if name.endswith("_Emit"):
            shader = mat.node_tree.nodes["Principled BSDF"]
            shader.inputs["Emission Color"].default_value = (*rgb, 1.)
            shader.inputs["Emission Strength"].default_value = .8
            if name == LEGEND:
                filename = Path(__file__).resolve().parents[1] / "Assets" / "Source" / "megaplane" / (mat.name + "_Tex.png")
                texture = mat.node_tree.nodes.new("ShaderNodeTexImage")
                texture.image = bpy.data.images.load(str(filename), check_existing=True)
                texture.image.pack()
                for slot in ("Base Color", "Emission Color"):
                    mat.node_tree.links.new(texture.outputs["Color"], shader.inputs[slot])


def rectangle(x, y, z, width, height, clip):
    w, h = width / 2, height / 2
    return [Vector((x+dx, y, z+dz)) for dx, dz in
            ((-w+clip,-h), (w-clip,-h), (w,-h+clip), (w,h-clip),
             (w-clip,h), (-w+clip,h), (-w,h-clip), (-w,-h+clip))]


def rounded_rectangle(x, y, z, width, height, radius):
    """Three samples per corner for visible castings and gasket edges."""
    w, h = width / 2, height / 2
    corners = ((w-radius,-h+radius), (w-radius,h-radius),
               (-w+radius,h-radius), (-w+radius,-h+radius))
    return [Vector((x + u + radius*cos((2*corner+step-2)*pi/4), y,
                    z + v + radius*sin((2*corner+step-2)*pi/4)))
            for corner, (u,v) in enumerate(corners) for step in range(3)]


def join_rings(surf, first, second, mat, centre):
    for i, a in enumerate(first):
        j=(i+1) % len(first)
        face=[a, first[j], second[j], second[i]]
        outward=sum(face, Vector()) / 4 - centre
        surf.face(face, mat, outward)


def finished_quad(surface, finish, tile, points, normal, uv=None):
    """uv, when given, holds tile-local coordinates for BL, BR, TR, TL; otherwise the whole tile."""
    face = len(surface.faces)
    surface.face(points, SKIN, normal)
    corners = [surface.index[tuple(round(float(axis), 6) for axis in point)] for point in points]
    finish.append((face, tile, corners, uv))


def install_finished(surface, obj, finish, smooth_faces=()):
    surface.install(obj)
    for face in smooth_faces:
        obj.data.polygons[face].use_smooth = True
    for face, tile, corners, uv in finish:
        if uv:
            assign_projected_finish(obj, face, tile, dict(zip(corners, uv)))
        else:
            assign_finish(obj, face, tile, corners=corners)


def bolt(surface, x, y, z, radius=.009):
    points = [Vector((x + cos(k*pi/4)*radius, y, z + sin(k*pi/4)*radius)) for k in range(8)]
    surface.face(points, TRIM, AFT)
    surface.face([(x-r*.55,y-.0005,z-r*.13) for r in (-radius,radius)] +
                 [(x-r*.55,y-.0005,z+r*.13) for r in (radius,-radius)], DARK, AFT)


def spindle(surf, smooth_faces, x, y, z, radius):
    """A rotary selector with a flange, castellated grip, relieved face and witness line."""
    count = 16
    def disc(ypos, r, knurl=False):
        return [Vector((x + cos(a*2*pi/count)*r*(.88 if knurl and a%2 else 1),
                        ypos,z + sin(a*2*pi/count)*r*(.88 if knurl and a%2 else 1))) for a in range(count)]
    base, collar = disc(y+.012, radius*1.28), disc(y-.002, radius*1.28)
    rear, grip, top = disc(y-.004,radius,True), disc(y-.029,radius,True), disc(y-.038,radius*.73)
    centre = Vector((x,y,z))
    start = len(surf.faces)
    join_rings(surf,base,collar,TRIM,centre)
    smooth_faces.extend(range(start, len(surf.faces)))
    surf.face(collar,SKIN,AFT)
    join_rings(surf,rear,grip,RUBBER,centre)
    start = len(surf.faces)
    join_rings(surf,grip,top,SKIN,centre)
    smooth_faces.extend(range(start, len(surf.faces)))
    surf.face(top, SKIN,AFT)
    mark = radius*.136
    surf.face([(x+dx,y-.0385,z+dz) for dx,dz in
               ((-mark,.003),(mark,.003),(mark*.74,radius*.67),(-mark*.74,radius*.67))],WITNESS,AFT)


def registration(obj,tiles):
    """Each printed module owns one atlas rectangle, including a two-pixel bleed margin.
    A tile given as (index, u0, u1) prints only that horizontal slice of the cell."""
    uv=obj.data.uv_layers.active
    for face,tile in tiles.items():
        tile, u0, u1 = tile if isinstance(tile, tuple) else (tile, 0., 1.)
        c,r = tile%4, tile//4
        for loop, (u,v) in zip(obj.data.polygons[face].loop_indices, ((0,0),(1,0),(1,1),(0,1))):
            u = u0 + u*(u1-u0)
            uv.uv[loop].vector = ((c+.006+u*.988)/4,(LEGEND_ROWS-1-r+.014+v*.972)/LEGEND_ROWS)


def locator(name, point, owner):
    obj=bpy.data.objects.new(name,None)
    bpy.context.collection.objects.link(obj)
    obj.parent=owner
    obj.location=Vector(point)-owner.matrix_world.translation
    obj.empty_display_size=.065
    return obj


def line_posts():
    # The pressure liner was uniformly inset from the airframe. At eye distance its
    # displaced mullions read as a second shadow frame. Press this lining against
    # the actual metal surround while retaining the stitched vertices at its edge.
    frame = bpy.data.objects["Detail_WindscreenFrames"]
    inner = bpy.data.objects["Int_BridgeLining"]
    tree = kdtree.KDTree(len(inner.data.vertices))
    for v in inner.data.vertices:
        tree.insert(inner.matrix_world@v.co,v.index)
    tree.balance()
    inv=inner.matrix_world.inverted()
    matched=set()
    for v in frame.data.vertices:
        p=frame.matrix_world@v.co
        old=(p.x*.988,p.y-.15,p.z*.986)
        copies=tree.find_range(old,.00002)
        assert copies, "Windscreen surround and pressure liner have lost registration"
        delta=Vector(old)-p
        pressed=inv@(p+delta.normalized()*.012)
        # The imported pressure liner has separate vertices for adjacent triangles
        # at shading and UV seams. All of them share this physical press line.
        for _,i,_ in copies:
            inner.data.vertices[i].co=pressed
            matched.add(i)
    inner.data.materials.append(bpy.data.materials["BS_Megaplane_"+SKIN])
    slot=len(inner.data.materials)-1
    for p in inner.data.polygons:
        if all(i in matched for i in p.vertices):
            p.material_index=slot
            p.use_smooth=False
    inner.data.update()


def fit_bridge(nodes):
    materials()
    line_posts()
