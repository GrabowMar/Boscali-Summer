"""Headless Blender 5.3 generator for Space Warfare 3D models & PBR textures.

Exports 6 FBX models + procedural PBR textures into Assets/Source/space-models/:
  - Sat_Optical.fbx   (Body + sun-tracking Wings)
  - Sat_Radar.fbx     (Body + sun-tracking Wings)
  - Sat_Kinetic.fbx   (Body + sun-tracking Wings)
  - Asat_Ground.fbx   (10.5 m 2-stage direct-ascent ground ASAT, nose +Y)
  - Slv_Orbital.fbx   (18.0 m orbital launch vehicle with strap-ons, nose +Y)
  - Asat_Air.fbx      (5.1 m fighter-carried air-launched ASAT, nose +Y, CoM origin)

Usage:
  blender -b --factory-startup --python build_space_models.py -- [--out DIR] [--render DIR]
"""
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_OUT = os.path.normpath(os.path.join(HERE, "..", "Source", "space-models"))
MAX_SMOOTH = 35.0

# material name: (base_rgb, metallic, smoothness, texture_kind)
MAT_SPECS = {
    "Space_GoldFoil":   ((0.95, 0.72, 0.22), 0.82, 0.58, "foil"),
    "Space_SolarCells": ((0.12, 0.22, 0.48), 0.35, 0.82, "cells"),
    "Space_AeroWhite":  ((0.88, 0.90, 0.92), 0.12, 0.48, "panel"),
    "Space_AeroGrey":   ((0.52, 0.56, 0.60), 0.28, 0.42, "panel"),
    "Space_AeroDark":   ((0.14, 0.16, 0.19), 0.45, 0.50, "panel"),
    "Space_Titanium":   ((0.68, 0.70, 0.74), 0.90, 0.62, "metal"),
    "Space_Olive":      ((0.28, 0.32, 0.24), 0.15, 0.32, "panel"),
    "Space_AccentRed":  ((0.76, 0.12, 0.10), 0.18, 0.45, "panel"),
    "Space_AccentAmber":((0.92, 0.62, 0.12), 0.20, 0.48, "panel"),
    "Space_OpticLens":  ((0.05, 0.10, 0.22), 0.20, 0.94, "lens"),
}


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    opts = {"out": DEFAULT_OUT, "render": None}
    i = 0
    while i < len(argv):
        if argv[i] == "--out" and i + 1 < len(argv):
            opts["out"] = os.path.abspath(argv[i + 1])
            i += 1
        elif argv[i] == "--render" and i + 1 < len(argv):
            opts["render"] = os.path.abspath(argv[i + 1])
            i += 1
        i += 1
    return opts


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def write_png(path, rgba_float):
    h, w, _ = rgba_float.shape
    img = bpy.data.images.new("tmp", width=w, height=h, alpha=True, float_buffer=False)
    img.pixels.foreach_set(np.clip(rgba_float, 0.0, 1.0).astype(np.float32).ravel())
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def generate_textures(out_dir):
    """Generates clean 256x256 procedural PBR maps per texture family."""
    os.makedirs(out_dir, exist_ok=True)
    res = 256
    yy, xx = np.mgrid[0:res, 0:res].astype(np.float32) / res

    def save_set(kind, base_rgb, nx, ny, nz, rough, metal):
        # Normal map RGB in [0, 1]
        norm = np.stack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, nz * 0.5 + 0.5, np.ones_like(nx)], axis=-1)
        write_png(os.path.join(out_dir, f"Space_{kind}_Normal.png"), norm)
        # Unity URP MetallicGloss: R = metallic, A = smoothness (1 - rough)
        smooth = np.clip(1.0 - rough, 0.05, 0.98)
        mg = np.stack([metal, metal, metal, smooth], axis=-1)
        write_png(os.path.join(out_dir, f"Space_{kind}_MetalGloss.png"), mg)
        # BaseColor (neutral shading modulation around 1.0 so material tint controls color)
        albedo = np.stack([base_rgb[0], base_rgb[1], base_rgb[2], np.ones_like(nx)], axis=-1)
        write_png(os.path.join(out_dir, f"Space_{kind}_Albedo.png"), albedo)

    # 1. MLI Gold Foil: diamond crinkle pattern
    crinkle = (
        np.sin(xx * 28.0 * math.pi + np.sin(yy * 16.0 * math.pi) * 1.4)
        * np.cos(yy * 26.0 * math.pi + np.cos(xx * 14.0 * math.pi) * 1.3)
    )
    dx = np.gradient(crinkle, axis=1) * 0.45
    dy = np.gradient(crinkle, axis=0) * 0.45
    nz = np.sqrt(np.clip(1.0 - dx * dx - dy * dy, 0.2, 1.0))
    tone = 0.88 + 0.12 * crinkle
    save_set("foil", (tone, tone * 0.96, tone * 0.88), -dx, -dy, nz, 0.36 - 0.10 * crinkle, np.full_like(xx, 0.85))

    # 2. Solar Cells: crisp photovoltaic grid + silver busbars
    cell_x = (xx * 8.0) % 1.0
    cell_y = (yy * 16.0) % 1.0
    gap = (cell_x < 0.06) | (cell_y < 0.06)
    bus = (np.abs(cell_x - 0.5) < 0.025) & (~gap)
    r = np.where(gap, 0.58, np.where(bus, 0.45, 0.14))
    g = np.where(gap, 0.62, np.where(bus, 0.52, 0.26))
    b = np.where(gap, 0.68, np.where(bus, 0.66, 0.58))
    rough = np.where(gap, 0.48, 0.16)
    metal = np.where(gap | bus, 0.75, 0.25)
    gx = np.where(cell_x < 0.06, -0.25, 0.0)
    gy = np.where(cell_y < 0.06, -0.25, 0.0)
    gz = np.sqrt(np.clip(1.0 - gx * gx - gy * gy, 0.5, 1.0))
    save_set("cells", (r, g, b), gx, gy, gz, rough, metal)

    # 3. Aerospace Panel: subtle seam grid + micro variation
    seam = ((xx * 4.0) % 1.0 < 0.02) | ((yy * 4.0) % 1.0 < 0.02)
    shade = np.where(seam, 0.82, 0.96 + 0.04 * np.sin(xx * 18.0) * np.cos(yy * 18.0))
    px = np.where((xx * 4.0) % 1.0 < 0.02, -0.22, 0.0)
    py = np.where((yy * 4.0) % 1.0 < 0.02, -0.22, 0.0)
    pz = np.sqrt(np.clip(1.0 - px * px - py * py, 0.5, 1.0))
    save_set("panel", (shade, shade, shade), px, py, pz, np.where(seam, 0.65, 0.48), np.full_like(xx, 0.15))

    # 4. Brushed Titanium / Metal
    streak = 0.92 + 0.08 * np.sin(yy * 90.0 * math.pi + np.sin(xx * 6.0) * 0.5)
    save_set("metal", (streak, streak, streak), np.zeros_like(xx), np.zeros_like(xx), np.ones_like(xx), np.full_like(xx, 0.34), np.full_like(xx, 0.90))

    # 5. Optical Lens: deep anti-reflective radial gradient
    dist = np.sqrt((xx - 0.5) ** 2 + (yy - 0.5) ** 2) * 2.0
    glow = np.clip(1.0 - dist, 0.0, 1.0)
    save_set("lens", (0.12 + 0.15 * glow, 0.25 + 0.35 * glow, 0.55 + 0.45 * glow), np.zeros_like(xx), np.zeros_like(xx), np.ones_like(xx), np.full_like(xx, 0.06), np.full_like(xx, 0.30))


def build_materials(tex_dir):
    mats = {}
    tex_cache = {}

    def load_tex(kind, map_type):
        key = (kind, map_type)
        if key not in tex_cache:
            path = os.path.join(tex_dir, f"Space_{kind}_{map_type}.png")
            img = bpy.data.images.load(path)
            if map_type != "Albedo":
                img.colorspace_settings.name = "Non-Color"
            tex_cache[key] = img
        return tex_cache[key]

    for name, (rgb, metallic, smooth, kind) in MAT_SPECS.items():
        mat = bpy.data.materials.new(name=name)
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        links = mat.node_tree.links
        bsdf = nodes.get("Principled BSDF")
        bsdf.inputs["Base Color"].default_value = (rgb[0], rgb[1], rgb[2], 1.0)
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = 1.0 - smooth

        tex_albedo = nodes.new("ShaderNodeTexImage")
        tex_albedo.image = load_tex(kind, "Albedo")
        mix = nodes.new("ShaderNodeMix")
        mix.data_type = "RGBA"
        mix.blend_type = "MULTIPLY"
        mix.inputs["Factor"].default_value = 1.0
        mix.inputs["B"].default_value = (rgb[0], rgb[1], rgb[2], 1.0)
        links.new(tex_albedo.outputs["Color"], mix.inputs["A"])
        links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])

        tex_norm = nodes.new("ShaderNodeTexImage")
        tex_norm.image = load_tex(kind, "Normal")
        norm_map = nodes.new("ShaderNodeNormalMap")
        norm_map.inputs["Strength"].default_value = 0.65
        links.new(tex_norm.outputs["Color"], norm_map.inputs["Color"])
        links.new(norm_map.outputs["Normal"], bsdf.inputs["Normal"])

        mats[name] = mat
    return mats


class MeshBuilder:
    """Multi-material bmesh builder in Blender coordinates (+X right, +Y fwd, +Z up)."""

    def __init__(self, name, mats):
        self.name = name
        self.mats = mats
        self.mat_order = []
        self.mat_idx = {}
        self.bm = bmesh.new()
        self.uv_layer = self.bm.loops.layers.uv.new("UVMap")
        self.xf = Matrix.Identity(4)

    def _slot(self, mat_name):
        if mat_name not in self.mat_idx:
            self.mat_idx[mat_name] = len(self.mat_order)
            self.mat_order.append(mat_name)
        return self.mat_idx[mat_name]

    def _finish(self, verts, mat_name, uv_scale=0.5):
        slot = self._slot(mat_name)
        faces = list({f for v in verts for f in v.link_faces})
        if not faces:
            return
        bmesh.ops.recalc_face_normals(self.bm, faces=faces)
        for f in faces:
            f.material_index = slot
            f.smooth = True
            n = f.normal
            ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
            for loop in f.loops:
                co = loop.vert.co
                if az >= ax and az >= ay:
                    u, v = co.x, co.y
                elif ax >= ay:
                    u, v = co.y, co.z
                else:
                    u, v = co.x, co.z
                loop[self.uv_layer].uv = (u * uv_scale, v * uv_scale)

    def box(self, mat_name, size, center=(0, 0, 0), rot=(0, 0, 0), uv_scale=0.5):
        m = self.xf @ Matrix.Translation(Vector(center)) @ Euler(tuple(math.radians(a) for a in rot), "XYZ").to_matrix().to_4x4()
        sx, sy, sz = size
        res = bmesh.ops.create_cube(self.bm, size=1.0, matrix=m @ Matrix.Diagonal((sx, sy, sz, 1.0)))
        self._finish(res["verts"], mat_name, uv_scale)

    def cyl(self, mat_name, r1, r2, depth, center=(0, 0, 0), axis="Z", seg=16, rot=(0, 0, 0), uv_scale=0.5, cap=True):
        ax_rot = {"Z": (0, 0, 0), "Y": (-90, 0, 0), "X": (0, 90, 0)}[axis]
        m = (
            self.xf
            @ Matrix.Translation(Vector(center))
            @ Euler(tuple(math.radians(a) for a in rot), "XYZ").to_matrix().to_4x4()
            @ Euler(tuple(math.radians(a) for a in ax_rot), "XYZ").to_matrix().to_4x4()
        )
        res = bmesh.ops.create_cone(
            self.bm, cap_ends=cap, cap_tris=False, segments=seg, radius1=r1, radius2=r2, depth=depth, matrix=m
        )
        self._finish(res["verts"], mat_name, uv_scale)

    def dish(self, mat_name, radius, depth, center=(0, 0, 0), rot=(0, 0, 0), seg=18, rings=5):
        """Parabolic dish facing local +Z."""
        m = self.xf @ Matrix.Translation(Vector(center)) @ Euler(tuple(math.radians(a) for a in rot), "XYZ").to_matrix().to_4x4()
        all_verts = []
        ring_verts = []
        center_v = self.bm.verts.new(m @ Vector((0, 0, 0)))
        all_verts.append(center_v)
        for j in range(1, rings + 1):
            t = j / rings
            rr = radius * t
            zz = depth * (t * t)
            rv = []
            for i in range(seg):
                a = 2.0 * math.pi * i / seg
                v = self.bm.verts.new(m @ Vector((math.cos(a) * rr, math.sin(a) * rr, zz)))
                rv.append(v)
                all_verts.append(v)
            ring_verts.append(rv)
        for i in range(seg):
            ni = (i + 1) % seg
            self.bm.faces.new((center_v, ring_verts[0][i], ring_verts[0][ni]))
        for j in range(rings - 1):
            for i in range(seg):
                ni = (i + 1) % seg
                self.bm.faces.new((ring_verts[j][i], ring_verts[j + 1][i], ring_verts[j + 1][ni], ring_verts[j][ni]))
        self._finish(all_verts, mat_name, 0.7)

    def fin(self, mat_name, root_chord, tip_chord, span, sweep, thick, center=(0, 0, 0), rz=0.0):
        """Aerodynamic cropped-delta fin extending along +X, chord along +Y, centered at `center`."""
        m = self.xf @ Matrix.Translation(Vector(center)) @ Matrix.Rotation(math.radians(rz), 4, "Z")
        ht = thick * 0.5
        pts = [
            Vector((0.0, -root_chord * 0.5, -ht)),
            Vector((0.0, root_chord * 0.5, -ht)),
            Vector((span, root_chord * 0.5 - sweep, -ht)),
            Vector((span, root_chord * 0.5 - sweep - tip_chord, -ht)),
            Vector((0.0, -root_chord * 0.5, ht)),
            Vector((0.0, root_chord * 0.5, ht)),
            Vector((span, root_chord * 0.5 - sweep, ht)),
            Vector((span, root_chord * 0.5 - sweep - tip_chord, ht)),
        ]
        vs = [self.bm.verts.new(m @ p) for p in pts]
        faces = [
            (vs[0], vs[3], vs[2], vs[1]),
            (vs[4], vs[5], vs[6], vs[7]),
            (vs[0], vs[1], vs[5], vs[4]),
            (vs[1], vs[2], vs[6], vs[5]),
            (vs[2], vs[3], vs[7], vs[6]),
            (vs[3], vs[0], vs[4], vs[7]),
        ]
        for f in faces:
            self.bm.faces.new(f)
        self._finish(vs, mat_name, 0.8)

    def to_object(self, parent=None):
        mesh = bpy.data.meshes.new(self.name)
        ngons = [f for f in self.bm.faces if len(f.verts) > 4]
        if ngons:
            bmesh.ops.triangulate(self.bm, faces=ngons)
        self.bm.normal_update()
        self.bm.to_mesh(mesh)
        self.bm.free()
        for mat_name in self.mat_order:
            mesh.materials.append(self.mats[mat_name])
        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.scene.collection.objects.link(obj)
        if parent is not None:
            obj.parent = parent
        # Edge split sharpness for crisp aerospace chamfers
        mod = obj.modifiers.new("EdgeSplit", "EDGE_SPLIT")
        mod.split_angle = math.radians(MAX_SMOOTH)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.modifier_apply(modifier=mod.name)
        return obj


def add_solar_wings(root_obj, mats, panels=3, root_x=1.45, panel_w=1.8, panel_h=1.9):
    """Builds `Wings` child centered on X axis (y=0, z=0) so SatelliteSky rotates around X."""
    b = MeshBuilder("Wings", mats)
    gap = 0.14
    for side in (-1, 1):
        # Root drive actuator & truss yoke
        b.cyl("Space_Titanium", 0.12, 0.12, 0.85, center=(side * (root_x + 0.35), 0, 0), axis="X", seg=10)
        b.cyl("Space_AeroDark", 0.05, 0.05, 0.40, center=(side * (root_x + 0.78), 0, 0), axis="X", seg=8)
        for s_arm in (-1, 1):
            b.box("Space_Titanium", (0.55, 0.07, 0.07), center=(side * (root_x + 0.95), s_arm * panel_h * 0.32, 0))
        for i in range(panels):
            cx = side * (root_x + 1.15 + gap + i * (panel_w + gap) + panel_w * 0.5)
            # Frame backing
            b.box("Space_AeroDark", (panel_w + 0.06, panel_h + 0.06, 0.05), center=(cx, 0, -0.015))
            # Photovoltaic face (+Z and -Z faces)
            b.box("Space_SolarCells", (panel_w - 0.06, panel_h - 0.06, 0.04), center=(cx, 0, 0.012), uv_scale=0.65)
            # Hinge pins between panels
            if i < panels - 1:
                hx = side * (root_x + 1.15 + gap + (i + 1) * (panel_w + gap) - gap * 0.5)
                for sy in (-panel_h * 0.36, panel_h * 0.36):
                    b.cyl("Space_Titanium", 0.04, 0.04, gap + 0.08, center=(hx, sy, 0), axis="X", seg=6)
    return b.to_object(parent=root_obj)


def build_sat_optical(mats):
    root = bpy.data.objects.new("Sat_Optical", None)
    bpy.context.scene.collection.objects.link(root)

    b = MeshBuilder("Body", mats)
    # Octagonal gold-MLI main avionics bus
    b.cyl("Space_GoldFoil", 1.35, 1.35, 2.2, center=(0, 0, 1.1), seg=8)
    # Structural top & bottom adapter rings
    b.cyl("Space_Titanium", 1.40, 1.40, 0.16, center=(0, 0, 2.22), seg=16)
    b.cyl("Space_Titanium", 1.40, 1.40, 0.16, center=(0, 0, -0.02), seg=16)
    # Nadir optical telescope tube (-Z toward Earth)
    b.cyl("Space_AeroWhite", 1.12, 1.12, 3.6, center=(0, 0, -1.85), seg=20)
    b.cyl("Space_AeroDark", 1.16, 1.16, 0.24, center=(0, 0, -1.0), seg=20)
    b.cyl("Space_AeroDark", 1.16, 1.16, 0.24, center=(0, 0, -2.5), seg=20)
    # Angled sun baffle shroud at nadir aperture
    b.cyl("Space_AeroDark", 1.24, 1.12, 1.35, center=(0, 0.12, -4.15), rot=(12, 0, 0), seg=20)
    # Recessed dark sapphire optical primary lens
    b.cyl("Space_OpticLens", 0.96, 0.96, 0.12, center=(0, 0, -3.55), seg=20)
    # High-gain parabolic downlink dish on zenith-aft mast
    b.cyl("Space_Titanium", 0.07, 0.07, 1.2, center=(0, -0.75, 2.75), rot=(22, 0, 0), seg=8)
    b.dish("Space_AeroWhite", 0.95, 0.30, center=(0, -1.05, 3.35), rot=(135, 0, 0), seg=18)
    b.cyl("Space_Titanium", 0.04, 0.02, 0.55, center=(0, -1.25, 3.15), rot=(135, 0, 0), seg=6)
    # Star trackers & RCS thrusters
    for sx in (-1, 1):
        b.cyl("Space_AeroDark", 0.20, 0.28, 0.55, center=(sx * 0.72, 0.85, 2.45), rot=(-35, sx * 25, 0), seg=10)
        b.box("Space_Titanium", (0.28, 0.28, 0.28), center=(sx * 1.32, 0, 1.85))
    b.to_object(parent=root)

    add_solar_wings(root, mats, panels=3, root_x=1.40, panel_w=1.85, panel_h=1.9)
    return root


def build_sat_radar(mats):
    root = bpy.data.objects.new("Sat_Radar", None)
    bpy.context.scene.collection.objects.link(root)

    b = MeshBuilder("Body", mats)
    # Hexagonal gold-MLI + dark avionics bus
    b.cyl("Space_GoldFoil", 1.48, 1.42, 2.1, center=(0, 0, 0.6), seg=6)
    b.box("Space_AeroDark", (1.9, 2.1, 0.5), center=(0, 0, -0.55))
    # Tilted deployable SAR phased-array antenna panel along Y (8.6 m long x 2.0 m wide)
    b.cyl("Space_Titanium", 0.14, 0.14, 1.1, center=(0, 0, -1.1), seg=10)
    b.box("Space_AeroDark", (2.1, 8.6, 0.18), center=(0.25, 0, -1.75), rot=(0, 26, 0))
    b.box("Space_AeroGrey", (1.95, 8.4, 0.08), center=(0.20, 0, -1.84), rot=(0, 26, 0), uv_scale=0.8)
    for k in range(-3, 4):
        b.box("Space_Titanium", (2.15, 0.14, 0.24), center=(0.25, k * 1.25, -1.72), rot=(0, 26, 0))
    # Dorsal waveguide truss spine
    b.box("Space_Titanium", (0.28, 7.6, 0.22), center=(0.35, 0, -1.55), rot=(0, 26, 0))
    # X-band downlink dish & radiator fins
    b.cyl("Space_Titanium", 0.07, 0.07, 1.0, center=(-0.6, -0.8, 2.1), rot=(18, -12, 0), seg=8)
    b.dish("Space_AeroWhite", 0.80, 0.26, center=(-0.75, -1.0, 2.55), rot=(140, 0, -15), seg=18)
    for sy in (-1.05, 1.05):
        b.box("Space_AeroWhite", (1.3, 0.08, 0.9), center=(0, sy, 1.55))
    b.to_object(parent=root)

    add_solar_wings(root, mats, panels=4, root_x=1.50, panel_w=1.75, panel_h=2.1)
    return root


def build_sat_kinetic(mats):
    root = bpy.data.objects.new("Sat_Kinetic", None)
    bpy.context.scene.collection.objects.link(root)

    b = MeshBuilder("Body", mats)
    # Armored hexagonal weapons bus + titanium shielding
    b.cyl("Space_AeroDark", 1.55, 1.55, 2.2, center=(0, 0, 1.3), seg=6)
    b.cyl("Space_GoldFoil", 1.48, 1.48, 1.0, center=(0, 0, 1.35), seg=6)
    b.cyl("Space_Titanium", 1.62, 1.62, 0.22, center=(0, 0, 0.2), seg=6)
    # Thermal radiator wings fore & aft
    for sy in (-1.55, 1.55):
        b.box("Space_AeroWhite", (1.6, 0.09, 1.3), center=(0, sy, 1.4))
    # 6-rod rotary tungsten penetrator magazine pointing nadir (-Z)
    b.cyl("Space_AeroDark", 1.25, 1.25, 0.45, center=(0, 0, -0.2), seg=12)
    b.cyl("Space_AccentRed", 1.28, 1.28, 0.18, center=(0, 0, -0.52), seg=12)
    b.cyl("Space_Titanium", 1.10, 1.10, 0.30, center=(0, 0, -2.5), seg=12)
    for i in range(6):
        a = i * math.pi / 3.0
        rx, ry = math.cos(a) * 0.72, math.sin(a) * 0.72
        b.cyl("Space_AeroGrey", 0.24, 0.24, 3.6, center=(rx, ry, -2.2), seg=10)
        b.cyl("Space_Titanium", 0.24, 0.02, 1.1, center=(rx, ry, -4.55), seg=10)
    # Central spine & aft OMS engine bell
    b.cyl("Space_Titanium", 0.22, 0.22, 3.6, center=(0, 0, -2.1), seg=10)
    b.cyl("Space_AeroDark", 0.35, 0.75, 0.95, center=(0, 0, 2.85), seg=14)
    # Armored encrypted comms dish
    b.dish("Space_AeroGrey", 0.65, 0.20, center=(0.85, -0.95, 2.55), rot=(125, 25, 0), seg=14)
    b.to_object(parent=root)

    add_solar_wings(root, mats, panels=2, root_x=1.60, panel_w=1.8, panel_h=1.7)
    return root


def build_asat_ground(mats):
    """10.5 m 2-stage direct-ascent ground ASAT interceptor, nose +Y, nozzle base y = 0."""
    root = bpy.data.objects.new("Asat_Ground", None)
    bpy.context.scene.collection.objects.link(root)

    b = MeshBuilder("Body", mats)
    # Nozzle bell (y = -0.3..0.4)
    b.cyl("Space_AeroDark", 0.52, 0.34, 0.65, center=(0, 0.25, 0), axis="Y", seg=16)
    # Stage 1 solid booster (y = 0.55..6.15, r = 0.58)
    b.cyl("Space_Olive", 0.58, 0.58, 5.6, center=(0, 3.35, 0), axis="Y", seg=20)
    # Stiffener rings & roll-pattern interstage collar
    b.cyl("Space_AeroDark", 0.61, 0.61, 0.22, center=(0, 1.8, 0), axis="Y", seg=20)
    b.cyl("Space_AeroDark", 0.61, 0.61, 0.22, center=(0, 4.4, 0), axis="Y", seg=20)
    b.cyl("Space_AccentAmber", 0.595, 0.595, 0.28, center=(0, 5.75, 0), axis="Y", seg=20)
    # 4 cruciform cropped-delta tail fins
    for k in range(4):
        ang = k * 90.0 + 45.0
        rad = math.radians(ang)
        cx, cz = math.cos(rad) * 0.55, math.sin(rad) * 0.55
        with_rot = Matrix.Translation(Vector((cx, 1.25, cz))) @ Matrix.Rotation(rad, 4, "Y")
        b.xf = with_rot
        b.fin("Space_AeroDark", root_chord=1.45, tip_chord=0.55, span=0.82, sweep=0.65, thick=0.06)
    b.xf = Matrix.Identity(4)
    # Tapered interstage & Stage 2 kick motor (y = 6.15..8.95)
    b.cyl("Space_AeroGrey", 0.58, 0.44, 0.65, center=(0, 6.47, 0), axis="Y", seg=20)
    b.cyl("Space_AeroWhite", 0.44, 0.44, 2.25, center=(0, 7.90, 0), axis="Y", seg=20)
    b.cyl("Space_AccentRed", 0.45, 0.45, 0.24, center=(0, 8.75, 0), axis="Y", seg=20)
    # KKV fairing & pointed nose shroud (y = 9.02..10.5)
    b.cyl("Space_AeroWhite", 0.44, 0.28, 0.85, center=(0, 9.45, 0), axis="Y", seg=20)
    b.cyl("Space_AeroDark", 0.28, 0.04, 0.68, center=(0, 10.21, 0), axis="Y", seg=20)
    # Dorsal cable raceway
    b.box("Space_AeroDark", (0.14, 7.4, 0.12), center=(0, 4.9, 0.54))
    b.to_object(parent=root)
    return root


def build_slv_orbital(mats):
    """18.0 m orbital Satellite Launch Vehicle with twin strap-on boosters, nose +Y, base y = 0."""
    root = bpy.data.objects.new("Slv_Orbital", None)
    bpy.context.scene.collection.objects.link(root)

    b = MeshBuilder("Body", mats)
    # Main engine bell & skirt
    b.cyl("Space_AeroDark", 0.62, 0.42, 0.85, center=(0, 0.35, 0), axis="Y", seg=18)
    # Core Stage 1 (y = 0.75..11.2, r = 0.72)
    b.cyl("Space_AeroWhite", 0.72, 0.72, 10.45, center=(0, 5.97, 0), axis="Y", seg=24)
    b.cyl("Space_AeroDark", 0.74, 0.74, 0.75, center=(0, 1.35, 0), axis="Y", seg=24)
    b.cyl("Space_AeroDark", 0.74, 0.74, 0.55, center=(0, 10.8, 0), axis="Y", seg=24)
    # Twin side strap-on solid boosters
    for sx in (-1, 1):
        bx = sx * 1.08
        b.cyl("Space_AeroDark", 0.32, 0.22, 0.55, center=(bx, 0.25, 0), axis="Y", seg=14)
        b.cyl("Space_AeroGrey", 0.36, 0.36, 7.2, center=(bx, 4.10, 0), axis="Y", seg=16)
        b.cyl("Space_AccentAmber", 0.37, 0.37, 0.22, center=(bx, 7.35, 0), axis="Y", seg=16)
        b.cyl("Space_AeroWhite", 0.36, 0.04, 1.05, center=(bx - sx * 0.06, 8.22, 0), axis="Y", rot=(0, 0, sx * 7), seg=16)
        for sy in (1.6, 6.8):
            b.box("Space_Titanium", (0.55, 0.22, 0.20), center=(sx * 0.82, sy, 0))
    # Interstage & Upper Stage (y = 11.2..14.6)
    b.cyl("Space_AeroDark", 0.70, 0.70, 0.85, center=(0, 11.62, 0), axis="Y", seg=20)
    b.cyl("Space_AeroWhite", 0.68, 0.68, 2.55, center=(0, 13.32, 0), axis="Y", seg=24)
    # Bulbous Payload Fairing (y = 14.6..18.0)
    b.cyl("Space_AeroWhite", 0.68, 0.88, 0.75, center=(0, 14.97, 0), axis="Y", seg=24)
    b.cyl("Space_AeroWhite", 0.88, 0.88, 1.45, center=(0, 16.07, 0), axis="Y", seg=24)
    b.cyl("Space_AccentRed", 0.89, 0.89, 0.24, center=(0, 15.85, 0), axis="Y", seg=24)
    b.cyl("Space_AeroWhite", 0.88, 0.42, 0.95, center=(0, 17.27, 0), axis="Y", seg=24)
    b.cyl("Space_AeroDark", 0.42, 0.04, 0.62, center=(0, 18.05, 0), axis="Y", seg=24)
    b.to_object(parent=root)
    return root


def build_asat_air(mats):
    """5.1 m fighter-carried ASAT-79 Apogee, nose +Y, centered at origin y in [-2.55, +2.55]."""
    root = bpy.data.objects.new("Asat_Air", None)
    bpy.context.scene.collection.objects.link(root)

    b = MeshBuilder("Body", mats)
    # Nozzle cone (y = -2.65..-2.35)
    b.cyl("Space_AeroDark", 0.22, 0.16, 0.30, center=(0, -2.50, 0), axis="Y", seg=16)
    # Stage 1 booster fuselage (y = -2.35..+0.45, r = 0.25)
    b.cyl("Space_AeroGrey", 0.25, 0.25, 2.80, center=(0, -0.95, 0), axis="Y", seg=20)
    # 4 X-configuration cropped-delta stability fins (45 deg offset clears pylon & wing!)
    for k in range(4):
        ang = k * 90.0 + 45.0
        rad = math.radians(ang)
        cx, cz = math.cos(rad) * 0.23, math.sin(rad) * 0.23
        b.xf = Matrix.Translation(Vector((cx, -1.92, cz))) @ Matrix.Rotation(rad, 4, "Y")
        b.fin("Space_AeroDark", root_chord=0.72, tip_chord=0.28, span=0.40, sweep=0.35, thick=0.028)
    b.xf = Matrix.Identity(4)
    # Interstage & roll-band collar (y = +0.45..+0.85)
    b.cyl("Space_AeroDark", 0.255, 0.22, 0.40, center=(0, 0.65, 0), axis="Y", seg=20)
    b.cyl("Space_AccentRed", 0.226, 0.226, 0.14, center=(0, 0.92, 0), axis="Y", seg=20)
    # Stage 2 upper motor (y = +0.85..+1.85)
    b.cyl("Space_AeroWhite", 0.215, 0.215, 1.00, center=(0, 1.35, 0), axis="Y", seg=20)
    # Ogive KKV nose shroud (y = +1.85..+2.65)
    b.cyl("Space_AeroWhite", 0.215, 0.12, 0.48, center=(0, 2.09, 0), axis="Y", seg=20)
    b.cyl("Space_AeroDark", 0.12, 0.02, 0.34, center=(0, 2.50, 0), axis="Y", seg=20)
    # Dorsal umbilical raceway & swaybrace lugs (+Z top for pylon attachment)
    b.box("Space_AeroDark", (0.06, 2.6, 0.05), center=(0, -0.5, 0.245))
    for ly in (-0.8, 0.1):
        b.box("Space_Titanium", (0.08, 0.12, 0.08), center=(0, ly, 0.27))
    b.to_object(parent=root)
    return root


def export_fbx(root_obj, filepath):
    bpy.ops.object.select_all(action="DESELECT")
    root_obj.select_set(True)
    for child in root_obj.children_recursive:
        child.select_set(True)
    bpy.context.view_layer.objects.active = root_obj
    bpy.ops.export_scene.fbx(
        filepath=filepath,
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        apply_scale_options="FBX_SCALE_NONE",
        bake_space_transform=False,
        object_types={"MESH", "EMPTY"},
        mesh_smooth_type="EDGE",
        use_tspace=True,
        use_triangles=False,
        use_custom_props=True,
        add_leaf_bones=False,
    )
    tris = sum(len(c.data.polygons) for c in [root_obj] + list(root_obj.children_recursive) if c.type == "MESH")
    print(f"[SpaceModels] Exported {os.path.basename(filepath)} ({tris} polys)")


def render_preview(root_obj, out_png):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in [e.identifier for e in scene.render.bl_rna.properties["engine"].enum_items] else "CYCLES"
    scene.render.resolution_x = 640
    scene.render.resolution_y = 480
    scene.render.film_transparent = False
    world = bpy.data.worlds.new("PreviewWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.04, 0.07, 0.12, 1.0)
        bg.inputs["Strength"].default_value = 0.9

    # Bounds across children
    pts = []
    for obj in [root_obj] + list(root_obj.children_recursive):
        if obj.type != "MESH":
            continue
        for corner in obj.bound_box:
            pts.append(obj.matrix_world @ Vector(corner))
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    center = (lo + hi) * 0.5
    radius = max(1.0, (hi - lo).length * 0.5)

    cam_data = bpy.data.cameras.new("Cam")
    cam_obj = bpy.data.objects.new("Cam", cam_data)
    scene.collection.objects.link(cam_obj)
    cam_obj.location = center + Vector((radius * 1.65, -radius * 1.75, radius * 1.05))
    direction = (center - cam_obj.location).normalized()
    cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam_obj

    sun_data = bpy.data.lights.new("Sun", type="SUN")
    sun_data.energy = 3.5
    sun_obj = bpy.data.objects.new("Sun", sun_data)
    scene.collection.objects.link(sun_obj)
    sun_obj.rotation_euler = (math.radians(48), math.radians(20), math.radians(-35))

    fill_data = bpy.data.lights.new("Fill", type="AREA")
    fill_data.energy = 120.0
    fill_data.size = radius * 2.0
    fill_obj = bpy.data.objects.new("Fill", fill_data)
    scene.collection.objects.link(fill_obj)
    fill_obj.location = center + Vector((-radius * 2.0, radius * 1.5, -radius * 1.2))
    fill_obj.rotation_euler = (center - fill_obj.location).normalized().to_track_quat("-Z", "Y").to_euler()

    scene.render.filepath = out_png
    bpy.ops.render.render(write_still=True)

    for tmp in (cam_obj, sun_obj, fill_obj):
        bpy.data.objects.remove(tmp, do_unlink=True)


def main():
    opts = parse_args()
    out_dir = opts["out"]
    render_dir = opts["render"]
    os.makedirs(out_dir, exist_ok=True)
    if render_dir:
        os.makedirs(render_dir, exist_ok=True)

    clear_scene()
    generate_textures(out_dir)

    builders = [
        ("Sat_Optical", build_sat_optical),
        ("Sat_Radar", build_sat_radar),
        ("Sat_Kinetic", build_sat_kinetic),
        ("Asat_Ground", build_asat_ground),
        ("Slv_Orbital", build_slv_orbital),
        ("Asat_Air", build_asat_air),
    ]

    for name, fn in builders:
        clear_scene()
        mats = build_materials(out_dir)
        obj = fn(mats)
        export_fbx(obj, os.path.join(out_dir, f"{name}.fbx"))
        if render_dir:
            render_preview(obj, os.path.join(render_dir, f"{name}.png"))


if __name__ == "__main__":
    main()
