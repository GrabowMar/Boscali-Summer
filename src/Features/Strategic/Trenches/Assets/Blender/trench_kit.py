"""Modular modern trench segment kit builder (Blender 5.3).

Generates 11 curved-segmentable modern fortification types across 3 authored LODs,
exports them as gzipped `.tseg` binary meshes (Unity frame), and renders showcase
previews via EEVEE + AgX for visual inspection.

Blender coordinate frame (before Unity export):
  +X = enemy threat side (front parapet)
  -X = friendly rear (parados / communication link side)
  +Y = forward along trench axis (segment nominal span y in [-5.0, +5.0], L = 10.0m)
  +Z = up (ground surface at z = 0; outer skirts sink to z = -1.6m for slope conformance)

Unity export conversion:
  pos (x, y, z) -> (x, z, y)
  nrm (x, y, z) -> (x, z, y)
  tri (a, b, c) -> (a, c, b)   (reflection winding flip)
"""

import gzip
import json
import math
import os
import random
import struct

import bmesh
import bpy
from mathutils import Matrix, Vector


HERE = os.path.dirname(os.path.abspath(__file__))
SOURCE_DIR = os.path.normpath(os.path.join(HERE, "..", "Source", "trenches"))
PREVIEW_DIR = os.path.normpath(os.path.join(HERE, "..", "..", "..", "..", "..", "..", "..", "..", "plans", "trench-remake-previews"))

SEG_LEN = 10.0
HALF_LEN = 5.0
OVERLAP = 0.45
SKIRT_DEPTH = -1.60
MAX_SMOOTH_DEG = 38.0

# Submesh order in .tseg and Unity prefabs
MAT_EARTH = 0
MAT_STRUCT = 1
MAT_NET = 2

# 4x2 StructAtlas tiles: (tx, ty) where ty=0 is bottom row (v in [0, 0.5]), ty=1 is top row (v in [0.5, 1.0])
TILE_DARK_EARTH = (0, 0)
TILE_SANDBAG    = (1, 0)
TILE_TIMBER     = (2, 0)
TILE_CORRUGATED = (3, 0)
TILE_CONCRETE   = (0, 1)
TILE_DUCKBOARD  = (1, 1)
TILE_OLIVE      = (2, 1)
TILE_STEEL      = (3, 1)


def _v(x, y=None, z=None):
    return Vector(x) if y is None else Vector((x, y, z))


def _place(at=(0.0, 0.0, 0.0), rz=0.0, rx=0.0, ry=0.0):
    return (
        Matrix.Translation(_v(at))
        @ Matrix.Rotation(math.radians(rz), 4, "Z")
        @ Matrix.Rotation(math.radians(ry), 4, "Y")
        @ Matrix.Rotation(math.radians(rx), 4, "X")
    )


def _noise_disp(x, y, seed=0):
    """Deterministic multi-frequency organic soil displacement."""
    return (
        0.045 * math.sin(y * 1.15 + x * 0.7 + seed * 1.3)
        + 0.030 * math.cos(y * 2.4 - x * 1.3 + seed * 2.1)
        + 0.018 * math.sin(y * 4.3 + x * 2.9 + seed * 0.7)
    )


class SegmentBuilder:
    """Builds one trench segment LOD across Earth, Structure (atlas), and Net submeshes."""

    def __init__(self, kind, lod, seed=100):
        self.kind = kind
        self.lod = lod
        self.rng = random.Random(seed + lod * 31)
        self.bms = {
            MAT_EARTH: bmesh.new(),
            MAT_STRUCT: bmesh.new(),
            MAT_NET: bmesh.new(),
        }
        # Face metadata for atlas tile / UV scale
        self.tile_layers = {}
        self.uv_scale_layers = {}
        for mat_id, bm in self.bms.items():
            self.tile_layers[mat_id] = bm.faces.layers.int.new("tile_id")
            self.uv_scale_layers[mat_id] = bm.faces.layers.float.new("uv_tile")

    def _tag_faces(self, mat_id, faces, tile=(0, 0), uv_tile=1.0):
        tl = self.tile_layers[mat_id]
        sl = self.uv_scale_layers[mat_id]
        tid = tile[0] + tile[1] * 4
        for f in faces:
            if f.is_valid:
                f[tl] = tid
                f[sl] = uv_tile

    def add_ribbon(self, mat_id, y_samples, profile_fn, tile=TILE_DARK_EARTH, uv_tile=4.0,
                   end_drop=0.0, clamp_tile=False, cap_ends=False):
        """Sweeps a cross-section profile [(x, z), ...] along y_samples.

        profile_fn(y, iy) -> list of (x, z) points from left (-X) to right (+X) or closed loop.
        Uses ping-pong UVs when clamp_tile=True so continuous strips stay inside atlas tiles cleanly.
        """
        bm = self.bms[mat_id]
        uv_layer = bm.loops.layers.uv.verify()
        rings = []
        n_y = len(y_samples)
        for iy, y in enumerate(y_samples):
            drop = end_drop if (iy == 0 or iy == n_y - 1) else 0.0
            pts = profile_fn(y, iy)
            ring = [bm.verts.new((px, y, pz + drop)) for (px, pz) in pts]
            rings.append(ring)

        n_p = len(rings[0])
        tx, ty = tile
        new_faces = []
        for iy in range(n_y - 1):
            r0 = rings[iy]
            r1 = rings[iy + 1]
            # Ping-pong V in [0.03, 0.97] for atlas tiles so adjacent rings share continuous UVs with zero bleed
            v0 = 0.03 if (iy % 2 == 0) else 0.97
            v1 = 0.97 if (iy % 2 == 0) else 0.03
            for ip in range(n_p - 1):
                a, b, c, d = r0[ip], r0[ip + 1], r1[ip + 1], r1[ip]
                # Skip degenerate quads
                if len({a, b, c, d}) < 3:
                    continue
                try:
                    f = bm.faces.new((a, b, c, d))
                except ValueError:
                    continue
                new_faces.append(f)
                if clamp_tile:
                    u0 = 0.03 + 0.94 * (ip / max(1, n_p - 1))
                    u1 = 0.03 + 0.94 * ((ip + 1) / max(1, n_p - 1))
                    uvs = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
                    for loop, (lu, lv) in zip(f.loops, uvs):
                        loop[uv_layer].uv = (tx * 0.25 + lu * 0.25, ty * 0.5 + lv * 0.5)
                else:
                    for loop in f.loops:
                        co = loop.vert.co
                        loop[uv_layer].uv = (co.x / uv_tile + ip * 0.05, co.y / uv_tile)

        if cap_ends and len(rings[0]) >= 3:
            for ring in (rings[0], rings[-1][::-1]):
                try:
                    f = bm.faces.new(ring)
                    new_faces.append(f)
                except ValueError:
                    pass

        self._tag_faces(mat_id, new_faces, tile=tile, uv_tile=uv_tile)
        return new_faces

    def add_box(self, mat_id, size, at=(0, 0, 0), rz=0.0, rx=0.0, ry=0.0,
                tile=TILE_TIMBER, bevel=0.0, seg=1, base=True, uv_tile=1.5):
        bm = self.bms[mat_id]
        before = set(bm.faces)
        sx, sy, sz = size
        c = _v(at) + (_v(0, 0, sz * 0.5) if base else _v(0, 0, 0))
        m = _place(c, rz, rx, ry) @ Matrix.Diagonal((sx, sy, sz, 1.0))
        ret = bmesh.ops.create_cube(bm, size=1.0, matrix=m)
        verts = ret["verts"]
        faces = [f for f in bm.faces if f not in before]
        bmesh.ops.recalc_face_normals(bm, faces=faces)
        if bevel > 0.0 and self.lod == 0:
            edges = list({e for v in verts for e in v.link_edges})
            bmesh.ops.bevel(
                bm, geom=edges, offset=min(bevel, 0.4 * min(size)),
                offset_type="OFFSET", segments=seg, profile=0.5,
                affect="EDGES", clamp_overlap=True,
            )
            faces = [f for f in bm.faces if f not in before]
        self._map_box_uvs(mat_id, faces, tile, uv_tile)
        return faces

    def add_cyl(self, mat_id, r, h, at=(0, 0, 0), axis="Z", rz=0.0, rx=0.0, ry=0.0,
                seg=10, r2=None, caps=True, tile=TILE_TIMBER, uv_tile=1.0):
        bm = self.bms[mat_id]
        rot = {
            "Z": Matrix.Identity(4),
            "X": Matrix.Rotation(math.radians(90), 4, "Y"),
            "Y": Matrix.Rotation(math.radians(-90), 4, "X"),
        }[axis]
        m = _place(at, rz, rx, ry) @ rot @ Matrix.Translation((0, 0, h * 0.5))
        verts = bmesh.ops.create_cone(
            bm, cap_ends=caps, cap_tris=False, segments=seg,
            radius1=r, radius2=r if r2 is None else r2, depth=h, matrix=m,
        )["verts"]
        faces = list({f for v in verts for f in v.link_faces})
        bmesh.ops.recalc_face_normals(bm, faces=faces)
        self._map_box_uvs(mat_id, faces, tile, uv_tile)
        return faces

    def add_beam(self, mat_id, a, b, w=0.08, h=None, seg=0, tile=TILE_TIMBER):
        a, b = _v(a), _v(b)
        d = b - a
        L = d.length
        if L < 1e-4:
            return []
        q = d.to_track_quat("Z", "X" if abs(d.normalized().z) > 0.99 else "Y")
        m = Matrix.Translation(a) @ q.to_matrix().to_4x4()
        bm = self.bms[mat_id]
        if seg >= 3:
            verts = bmesh.ops.create_cone(
                bm, cap_ends=True, cap_tris=False, segments=seg,
                radius1=w * 0.5, radius2=w * 0.5, depth=L,
                matrix=m @ Matrix.Translation((0, 0, L * 0.5)),
            )["verts"]
        else:
            verts = bmesh.ops.create_cube(
                bm, size=1.0,
                matrix=m @ Matrix.Translation((0, 0, L * 0.5)) @ Matrix.Diagonal((w, h or w, L, 1.0)),
            )["verts"]
        faces = list({f for v in verts for f in v.link_faces})
        bmesh.ops.recalc_face_normals(bm, faces=faces)
        self._map_box_uvs(mat_id, faces, tile, 1.0)
        return faces

    def add_prism(self, mat_id, outline, h, at=(0, 0, 0), rz=0.0, tile=TILE_CONCRETE, uv_tile=1.5):
        bm = self.bms[mat_id]
        m = _place(at, rz)
        bot = [bm.verts.new(m @ _v(x, y, 0.0)) for x, y in outline]
        top = [bm.verts.new(m @ _v(x, y, h)) for x, y in outline]
        f_bot = bm.faces.new(bot)
        f_top = bm.faces.new(top)
        faces = [f_bot, f_top]
        n = len(outline)
        for i in range(n):
            j = (i + 1) % n
            faces.append(bm.faces.new((bot[i], bot[j], top[j], top[i])))
        bmesh.ops.recalc_face_normals(bm, faces=faces)
        self._map_box_uvs(mat_id, faces, tile, uv_tile)
        return faces

    def add_tetra_tooth(self, at, rz=0.0, size=1.15, h=1.05):
        """Precast concrete dragon's tooth anti-tank obstacle."""
        bm = self.bms[MAT_STRUCT]
        m = _place(at, rz)
        r = size * 0.55
        b0 = bm.verts.new(m @ _v(-r, -r * 0.85, -0.25))
        b1 = bm.verts.new(m @ _v(r, -r * 0.85, -0.25))
        b2 = bm.verts.new(m @ _v(0.0, r * 1.05, -0.25))
        t0 = bm.verts.new(m @ _v(-r * 0.16, -r * 0.12, h))
        t1 = bm.verts.new(m @ _v(r * 0.16, -r * 0.12, h))
        t2 = bm.verts.new(m @ _v(0.0, r * 0.15, h))
        faces = [
            bm.faces.new((b0, b1, b2)),
            bm.faces.new((t0, t1, t2)),
            bm.faces.new((b0, b1, t1, t0)),
            bm.faces.new((b1, b2, t2, t1)),
            bm.faces.new((b2, b0, t0, t2)),
        ]
        bmesh.ops.recalc_face_normals(bm, faces=faces)
        self._map_box_uvs(MAT_STRUCT, faces, TILE_CONCRETE, 1.5)
        return faces

    def add_net_grid(self, w, length, nx, ny, z_fn, at=(0, 0, 0), rz=0.0, tile_m=1.5):
        """Draped perforated anti-drone net surface (submesh MAT_NET)."""
        bm = self.bms[MAT_NET]
        uv_layer = bm.loops.layers.uv.verify()
        m = _place(at, rz)
        rows = []
        for iy in range(ny + 1):
            v_frac = iy / ny
            row = []
            for ix in range(nx + 1):
                u_frac = ix / nx
                px = (u_frac - 0.5) * w
                py = (v_frac - 0.5) * length
                pz = z_fn(u_frac, v_frac)
                row.append(bm.verts.new(m @ _v(px, py, pz)))
            rows.append(row)
        faces = []
        for iy in range(ny):
            for ix in range(nx):
                f = bm.faces.new((rows[iy][ix], rows[iy][ix + 1], rows[iy + 1][ix + 1], rows[iy + 1][ix]))
                faces.append(f)
                for loop in f.loops:
                    co = loop.vert.co
                    loop[uv_layer].uv = (co.x / tile_m, co.y / tile_m)
        self._tag_faces(MAT_NET, faces, tile=(0, 0), uv_tile=tile_m)
        return faces

    def _map_box_uvs(self, mat_id, faces, tile, uv_tile):
        bm = self.bms[mat_id]
        uv_layer = bm.loops.layers.uv.verify()
        tx, ty = tile
        for f in faces:
            if not f.is_valid:
                continue
            f.normal_update()
            fn = f.normal
            ax = max(range(3), key=lambda i: abs(fn[i]))
            coords = []
            for loop in f.loops:
                co = loop.vert.co
                if ax == 2:
                    u, v = co.x, co.y
                elif ax == 0:
                    u, v = co.y, co.z
                else:
                    u, v = co.x, co.z
                coords.append((u / uv_tile, v / uv_tile))
            if mat_id == MAT_STRUCT:
                # Fit within this face's atlas tile safely without bleeding outside [0.03..0.97]
                us = [c[0] for c in coords]
                vs = [c[1] for c in coords]
                u_min, u_max = min(us), max(us)
                v_min, v_max = min(vs), max(vs)
                du = max(u_max - u_min, 1e-4)
                dv = max(v_max - v_min, 1e-4)
                # Preserve aspect up to 1.0 span inside the tile
                span_u = min(0.94, max(0.35, du * 0.85))
                span_v = min(0.94, max(0.35, dv * 0.85))
                for loop, (u, v) in zip(f.loops, coords):
                    nu = 0.03 + span_u * ((u - u_min) / du)
                    nv = 0.03 + span_v * ((v - v_min) / dv)
                    loop[uv_layer].uv = (tx * 0.25 + nu * 0.25, ty * 0.5 + nv * 0.5)
            else:
                for loop, (u, v) in zip(f.loops, coords):
                    loop[uv_layer].uv = (u, v)
        self._tag_faces(mat_id, faces, tile=tile, uv_tile=uv_tile)

    def bend_arc(self, angle_deg, chord=SEG_LEN):
        """Smoothly bends the entire built segment along a circular arc whose chord endpoints sit at (0, +-chord/2).

        angle_deg > 0 bends right (concave toward +X enemy side); angle_deg < 0 bends left.
        """
        theta = math.radians(angle_deg)
        if abs(theta) < 1e-4:
            return
        half_theta = theta * 0.5
        R = (chord * 0.5) / math.sin(abs(half_theta))
        cos_ht = math.cos(abs(half_theta))
        sign = 1.0 if angle_deg > 0 else -1.0

        for bm in self.bms.values():
            for v in bm.verts:
                x0, y0, z0 = v.co.x, v.co.y, v.co.z
                # Linearly map y0 / (chord/2) -> phi in [-|theta|/2, +|theta|/2]
                u = y0 / (chord * 0.5)
                phi = u * abs(half_theta)
                if sign > 0:
                    # Center at (+R*cos_ht, 0)
                    r = R - x0
                    v.co.x = R * cos_ht - r * math.cos(phi)
                    v.co.y = r * math.sin(phi)
                else:
                    # Center at (-R*cos_ht, 0)
                    r = R + x0
                    v.co.x = -R * cos_ht + r * math.cos(phi)
                    v.co.y = r * math.sin(phi)
                v.co.z = z0
            bm.normal_update()

    def export_tseg(self, out_path):
        """Converts to Unity frame (x, z, y) with flipped winding and writes gzipped .tseg."""
        subs = []
        total_tris = 0
        lo = [1e9, 1e9, 1e9]
        hi = [-1e9, -1e9, -1e9]

        for mat_id in (MAT_EARTH, MAT_STRUCT, MAT_NET):
            bm = self.bms[mat_id]
            if len(bm.faces) == 0:
                continue
            bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0005)
            bm.normal_update()
            me = bpy.data.meshes.new(f"tmp_{self.kind}_{self.lod}_{mat_id}")
            bm.to_mesh(me)
            me.set_sharp_from_angle(angle=math.radians(MAX_SMOOTH_DEG))
            me.calc_loop_triangles()

            uv_layer = me.uv_layers.active
            normals = [c.vector.copy() for c in me.corner_normals]
            verts = []
            indices = []
            remap = {}

            for tri in me.loop_triangles:
                ids = []
                for li in tri.loops:
                    vi = me.loops[li].vertex_index
                    co = me.vertices[vi].co
                    n = normals[li]
                    uv = uv_layer.data[li].uv if uv_layer else (0.0, 0.0)
                    key = (vi, round(n.x, 3), round(n.y, 3), round(n.z, 3), round(uv[0], 4), round(uv[1], 4))
                    if key not in remap:
                        remap[key] = len(verts)
                        # Unity frame: (bx, bz, by)
                        verts.append((co.x, co.z, co.y, n.x, n.z, n.y, uv[0], uv[1]))
                        for i, c in enumerate((co.x, co.y, co.z)):
                            lo[i] = min(lo[i], c)
                            hi[i] = max(hi[i], c)
                    ids.append(remap[key])
                # Reflection (x, z, y) swaps handedness -> flip triangle winding
                indices.extend((ids[0], ids[2], ids[1]))

            bpy.data.meshes.remove(me)
            if indices:
                subs.append((mat_id, verts, indices))
                total_tris += len(indices) // 3

        os.makedirs(os.path.dirname(out_path), exist_ok=True)
        with gzip.open(out_path, "wb") as fh:
            fh.write(b"TSEG" + struct.pack("<ii", 1, len(subs)))
            for mat_id, verts, indices in subs:
                fh.write(struct.pack("<iii", mat_id, len(verts), len(indices)))
                fh.write(b"".join(struct.pack("<8f", *v) for v in verts))
                fh.write(struct.pack(f"<{len(indices)}i", *indices))

        return {
            "tris": total_tris,
            "submeshes": {m: len(idx) // 3 for m, _, idx in subs},
            "bbox_min": [round(x, 2) for x in lo],
            "bbox_max": [round(x, 2) for x in hi],
        }

    def dispose(self):
        for bm in self.bms.values():
            bm.free()


# --- Shared earth & trench corridor builders --------------------------------------------------------------------

def _y_grid(n, span=HALF_LEN + OVERLAP):
    return [-span + (2.0 * span) * i / n for i in range(n + 1)]


def _berm_profile(y, iy, x_shift=0.0, half_cut=0.60, front_h=1.12, rear_h=0.78,
                  front_outer=2.75, rear_outer=2.55, seed=0, detail=2):
    """Cross-section of the earthwork: gentle sloped outer berms rooting below grade + steep inner cut."""
    d_f = _noise_disp(1.0, y, seed)
    d_r = _noise_disp(-1.0, y, seed + 7)
    fc = half_cut + 0.42
    rc = -half_cut - 0.38
    if detail == 0:
        return [
            (x_shift - rear_outer, SKIRT_DEPTH),
            (x_shift + rc, rear_h),
            (x_shift - half_cut, 0.02),
            (x_shift + half_cut, 0.02),
            (x_shift + fc, front_h),
            (x_shift + front_outer, SKIRT_DEPTH),
        ]
    return [
        (x_shift - rear_outer - 0.25, SKIRT_DEPTH),
        (x_shift - rear_outer * 0.90, -0.04 + d_r * 0.25),
        (x_shift - rear_outer * 0.68, 0.22 + d_r * 0.45),
        (x_shift + rc - 0.32, rear_h * 0.80 + d_r * 0.8),
        (x_shift + rc, rear_h + d_r * 0.5),
        (x_shift - half_cut, 0.0),
        (x_shift - half_cut, -0.06),
    ], [
        (x_shift + half_cut, -0.06),
        (x_shift + half_cut, 0.0),
        (x_shift + fc, front_h + d_f * 0.5),
        (x_shift + fc + 0.36, front_h * 0.82 + d_f * 0.8),
        (x_shift + front_outer * 0.70, 0.26 + d_f * 0.45),
        (x_shift + front_outer * 0.92, -0.04 + d_f * 0.25),
        (x_shift + front_outer + 0.25, SKIRT_DEPTH),
    ]


def _add_earth_and_cut(sb, y_samples, shift_fn, half_cut=0.60, front_h=1.22, rear_h=0.84,
                       front_outer=2.65, rear_outer=2.45, seed=0):
    if sb.lod == 2:
        # LOD2: clean 2-berm + dark floor ribbon
        sb.add_ribbon(
            MAT_EARTH, y_samples,
            lambda y, iy: [
                (shift_fn(y) - rear_outer, SKIRT_DEPTH),
                (shift_fn(y) - half_cut - 0.35, rear_h),
                (shift_fn(y) - half_cut, 0.01),
            ],
            end_drop=-0.06,
        )
        sb.add_ribbon(
            MAT_EARTH, y_samples,
            lambda y, iy: [
                (shift_fn(y) + half_cut, 0.01),
                (shift_fn(y) + half_cut + 0.38, front_h),
                (shift_fn(y) + front_outer, SKIRT_DEPTH),
            ],
            end_drop=-0.06,
        )
        sb.add_ribbon(
            MAT_STRUCT, y_samples,
            lambda y, iy: [(shift_fn(y) - half_cut, 0.02), (shift_fn(y) + half_cut, 0.02)],
            tile=TILE_DARK_EARTH, clamp_tile=True, end_drop=-0.02,
        )
        return

    # LOD0 / LOD1 sculpted berms + dark excavated floor
    sb.add_ribbon(
        MAT_EARTH, y_samples,
        lambda y, iy: _berm_profile(y, iy, shift_fn(y), half_cut, front_h, rear_h, front_outer, rear_outer, seed)[0],
        end_drop=-0.10,
    )
    sb.add_ribbon(
        MAT_EARTH, y_samples,
        lambda y, iy: _berm_profile(y, iy, shift_fn(y), half_cut, front_h, rear_h, front_outer, rear_outer, seed)[1],
        end_drop=-0.10,
    )
    # Recessed dark cut floor + lower ditch walls (visual depth!)
    sb.add_ribbon(
        MAT_STRUCT, y_samples,
        lambda y, iy: [
            (shift_fn(y) - half_cut + 0.02, 0.42),
            (shift_fn(y) - half_cut + 0.04, 0.01),
            (shift_fn(y) + half_cut - 0.04, 0.01),
            (shift_fn(y) + half_cut - 0.02, 0.42),
        ],
        tile=TILE_DARK_EARTH, clamp_tile=True, end_drop=-0.02,
    )


def _add_revetment_and_duckboards(sb, y_samples, shift_fn, half_cut=0.60, front_h=1.02, rear_h=0.72,
                                  front_tile=TILE_CORRUGATED, rear_tile=TILE_TIMBER,
                                  posts=True, duckboards=True, sandbags=True, fire_step=True):
    """Adds inner corrugated steel / timber walls, shoring posts, duckboards, and sandbags."""
    if sb.lod == 0 or sb.lod == 1:
        # Corrugated steel front revetment wall
        sb.add_ribbon(
            MAT_STRUCT, y_samples,
            lambda y, iy: [
                (shift_fn(y) + half_cut - 0.03, front_h),
                (shift_fn(y) + half_cut - 0.03, 0.02),
            ],
            tile=front_tile, clamp_tile=True,
        )
        # Rear timber plank wall
        sb.add_ribbon(
            MAT_STRUCT, y_samples,
            lambda y, iy: [
                (shift_fn(y) - half_cut + 0.03, 0.02),
                (shift_fn(y) - half_cut + 0.03, rear_h),
            ],
            tile=rear_tile, clamp_tile=True,
        )

    if sb.lod == 0 and fire_step:
        # Firing step along the front inner wall
        sb.add_ribbon(
            MAT_STRUCT, y_samples,
            lambda y, iy: [
                (shift_fn(y) + half_cut - 0.34, 0.02),
                (shift_fn(y) + half_cut - 0.34, 0.32),
                (shift_fn(y) + half_cut - 0.04, 0.32),
            ],
            tile=TILE_TIMBER, clamp_tile=True,
        )

    if duckboards and sb.lod <= 1:
        # Slatted timber duckboard walkway centered in corridor
        sb.add_ribbon(
            MAT_STRUCT, y_samples,
            lambda y, iy: [
                (shift_fn(y) - 0.32, 0.04),
                (shift_fn(y) + 0.14, 0.04),
            ],
            tile=TILE_DUCKBOARD, clamp_tile=True,
        )

    if sb.lod == 0 and posts:
        # Vertical timber shoring posts + cross-tie cap beams every 2.5m
        for py in (-3.75, -1.25, 1.25, 3.75):
            sx = shift_fn(py)
            yaw = math.degrees(math.atan2(-(shift_fn(py + 0.2) - shift_fn(py - 0.2)), 0.4))
            sb.add_box(MAT_STRUCT, (0.10, 0.10, front_h + 0.06), (sx + half_cut - 0.07, py, 0.0), rz=yaw, tile=TILE_TIMBER)
            sb.add_box(MAT_STRUCT, (0.10, 0.10, rear_h + 0.06), (sx - half_cut + 0.07, py, 0.0), rz=yaw, tile=TILE_TIMBER)

    if sandbags and sb.lod <= 1:
        # Staggered segmented sandbag breastwork runs along the front parapet crest
        runs = ((-4.3, -1.3), (-0.4, 3.4)) if sb.lod == 0 else ((-3.5, 3.5),)
        for y0, y1 in runs:
            segs = max(1, round((y1 - y0) / 1.15)) if sb.lod == 0 else 1
            step = (y1 - y0) / segs
            for k in range(segs):
                ym = y0 + step * (k + 0.5)
                sx = shift_fn(ym)
                yaw = math.degrees(math.atan2(-(shift_fn(ym + 0.4) - shift_fn(ym - 0.4)), 0.8))
                jit_z = 0.02 * ((k % 2) - 0.5) if sb.lod == 0 else 0.0
                sb.add_box(
                    MAT_STRUCT, (0.48, step - 0.03, 0.32), (sx + half_cut + 0.30, ym, 1.02 + jit_z),
                    rz=yaw + (1.5 if k % 2 else -1.5) * (1 if sb.lod == 0 else 0),
                    tile=TILE_SANDBAG, bevel=0.05 if sb.lod == 0 else 0.0,
                )


def _add_hesco_wall(sb, length, at=(0, 0, 0), rz=0.0, h=1.25, w=1.05, cell=1.05):
    """HESCO-style gabion bastion row: geotextile liner, steel corner mesh frame, bulging earth fill."""
    n = max(1, round(length / cell))
    cw = length / n
    ca = math.cos(math.radians(rz))
    sa = math.sin(math.radians(rz))

    def xf(lx, ly, lz):
        return (at[0] + lx * ca - ly * sa, at[1] + lx * sa + ly * ca, at[2] + lz)

    for i in range(n):
        ly = -length * 0.5 + cw * (i + 0.5)
        sb.add_box(MAT_STRUCT, (w, cw - 0.04, h - 0.04), xf(0, ly, 0), rz=rz, tile=TILE_SANDBAG, bevel=0.03)
        sb.add_box(MAT_EARTH, (w - 0.14, cw - 0.14, 0.12), xf(0, ly, h - 0.06), rz=rz, bevel=0.02)
        if sb.lod == 0:
            for sx in (-1, 1):
                for sy in (-1, 1):
                    p = xf(sx * (w * 0.5 + 0.01), ly + sy * (cw * 0.5 - 0.03), 0)
                    sb.add_box(MAT_STRUCT, (0.035, 0.035, h), p, rz=rz, tile=TILE_STEEL)


def _add_sniker_niche(sb, at_x, at_y, side=-1, length=1.35):
    """Recessed wall sleeping/blast shelter alcove ("sniker") carved into trench wall."""
    if sb.lod == 2:
        return
    depth = 0.85
    h = 0.95
    cx = at_x + side * (depth * 0.5 + 0.15)
    # Timber box frame + earth mound overhead
    sb.add_box(MAT_STRUCT, (depth, length, 0.10), (cx, at_y, h), tile=TILE_TIMBER)
    sb.add_box(MAT_STRUCT, (depth, 0.10, h), (cx, at_y - length * 0.5, 0.0), tile=TILE_TIMBER)
    sb.add_box(MAT_STRUCT, (depth, 0.10, h), (cx, at_y + length * 0.5, 0.0), tile=TILE_TIMBER)
    sb.add_box(MAT_STRUCT, (0.10, length, h), (cx + side * depth * 0.48, at_y, 0.0), tile=TILE_DARK_EARTH)
    sb.add_box(MAT_EARTH, (depth + 0.55, length + 0.55, 0.34), (cx, at_y, h + 0.08), bevel=0.08)


# --- The 11 Modular Trench Segments ----------------------------------------------------------------------------

def build_straight_timber(sb):
    y_s = _y_grid(8 if sb.lod == 0 else (4 if sb.lod == 1 else 2))
    _add_earth_and_cut(sb, y_s, lambda y: 0.0, seed=11)
    _add_revetment_and_duckboards(sb, y_s, lambda y: 0.0)


def build_zigzag_traverse(sb):
    """Blast-deflecting dogleg traverse with corner cribbing and recessed sniker nook."""
    y_s = _y_grid(12 if sb.lod == 0 else (6 if sb.lod == 1 else 4))

    def shift(y):
        # Smoothly clamped dogleg jog +-1.35m inside [-3.8, +3.8], returning to 0 at ends y=+-5
        if abs(y) >= 4.0:
            return 0.0
        # S-wave that hits 0 at y = +-4 and 0, peaking at +-1.35 around y = +-2.0
        t = y / 4.0
        return -1.35 * math.sin(math.pi * t) * (1.0 - 0.15 * abs(t))

    _add_earth_and_cut(sb, y_s, shift, front_outer=2.85, rear_outer=2.65, seed=23)
    _add_revetment_and_duckboards(sb, y_s, shift, posts=True, duckboards=True, sandbags=True)
    if sb.lod <= 1:
        # Corner sandbag blast-baffle shoulder & rear sniker nook
        sb.add_box(MAT_STRUCT, (0.75, 1.35, 1.05), (0.95, 0.0, 0.25), rz=18.0, tile=TILE_SANDBAG, bevel=0.05)
        _add_sniker_niche(sb, shift(2.0) - 0.55, 2.0, side=-1, length=1.25)


def build_curve_left(sb):
    build_straight_timber(sb)
    sb.bend_arc(-18.0, SEG_LEN)


def build_curve_right(sb):
    build_straight_timber(sb)
    sb.bend_arc(+18.0, SEG_LEN)


def _add_earth_mound(sb, cx, cy, rx, ry, peak_z, base_z=SKIRT_DEPTH, n_sides=10):
    """Sloped organic earth mound rooted down to base_z (never floats)."""
    bm = sb.bms[MAT_EARTH]
    uv_layer = bm.loops.layers.uv.verify()
    rings_spec = [
        (1.18, base_z),
        (1.00, 0.05),
        (0.76, peak_z * 0.65),
        (0.45, peak_z),
    ]
    rings = []
    for scale, z in rings_spec:
        ring = []
        for k in range(n_sides):
            ang = 2.0 * math.pi * k / n_sides
            px = cx + math.cos(ang) * rx * scale
            py = cy + math.sin(ang) * ry * scale
            nz = z + (_noise_disp(px, py, 13) * 0.4 if z > 0.0 else 0.0)
            ring.append(bm.verts.new((px, py, nz)))
        rings.append(ring)

    new_faces = []
    for r0, r1 in zip(rings, rings[1:]):
        for k in range(n_sides):
            nk = (k + 1) % n_sides
            f = bm.faces.new((r0[k], r0[nk], r1[nk], r1[k]))
            new_faces.append(f)
    top_f = bm.faces.new(rings[-1])
    new_faces.append(top_f)
    for f in new_faces:
        for loop in f.loops:
            co = loop.vert.co
            loop[uv_layer].uv = (co.x / 4.0, co.y / 4.0)
    sb._tag_faces(MAT_EARTH, new_faces, tile=(0, 0), uv_tile=4.0)


def build_firing_bay(sb):
    """Flared HESCO & sandbag fighting emplacement cradling native weapon nests."""
    y_s = _y_grid(10 if sb.lod == 0 else (5 if sb.lod == 1 else 3))

    def half_cut_flare(y):
        t = max(0.0, 1.0 - (abs(y) / 3.4) ** 2)
        return 0.60 + 0.85 * t

    if sb.lod == 2:
        _add_earth_and_cut(sb, y_s, lambda y: 0.35 * max(0.0, 1.0 - (abs(y) / 3.5) ** 2),
                           half_cut=0.90, front_h=1.22, front_outer=3.35, rear_outer=2.70, seed=31)
        sb.add_box(MAT_STRUCT, (1.2, 3.2, 0.85), (1.45, 0.0, 0.25), tile=TILE_SANDBAG)
        return

    sb.add_ribbon(
        MAT_EARTH, y_s,
        lambda y, iy: _berm_profile(
            y, iy, x_shift=0.0, half_cut=half_cut_flare(y) * 0.72,
            front_h=1.18, rear_h=0.84, front_outer=2.75 + half_cut_flare(y) * 0.7,
            rear_outer=2.60, seed=37,
        )[0],
        end_drop=-0.10,
    )
    sb.add_ribbon(
        MAT_EARTH, y_s,
        lambda y, iy: _berm_profile(
            y, iy, x_shift=0.55 * max(0.0, 1.0 - (abs(y) / 3.4) ** 2),
            half_cut=half_cut_flare(y), front_h=1.18, rear_h=0.84,
            front_outer=2.85 + half_cut_flare(y) * 0.85, rear_outer=2.60, seed=41,
        )[1],
        end_drop=-0.10,
    )
    sb.add_ribbon(
        MAT_STRUCT, y_s,
        lambda y, iy: [
            (-half_cut_flare(y) * 0.72, 0.02),
            (0.55 * max(0.0, 1.0 - (abs(y) / 3.4) ** 2) + half_cut_flare(y), 0.02),
        ],
        tile=TILE_DARK_EARTH, clamp_tile=True, end_drop=-0.02,
    )
    sb.add_ribbon(MAT_STRUCT, y_s, lambda y, iy: [(-0.48, 0.04), (-0.02, 0.04)], tile=TILE_DUCKBOARD, clamp_tile=True)

    # 3-sided HESCO bastion arc protecting the firing bay front & shoulders
    _add_hesco_wall(sb, 3.1, at=(1.95, 0.0, 0.0), rz=0.0, h=1.15, w=0.95)
    _add_hesco_wall(sb, 2.2, at=(1.25, 2.15, 0.0), rz=55.0, h=1.10, w=0.90)
    _add_hesco_wall(sb, 2.2, at=(1.25, -2.15, 0.0), rz=-55.0, h=1.10, w=0.90)

    sb.add_ribbon(MAT_STRUCT, y_s, lambda y, iy: [(-0.62, 0.02), (-0.62, 0.78)], tile=TILE_TIMBER, clamp_tile=True)
    if sb.lod == 0:
        # Integrated earth-covered timber splinter hood sheltering one flank of the bay
        sb.add_box(MAT_STRUCT, (1.45, 2.05, 0.14), (-0.32, -2.35, 1.08), ry=6.0, tile=TILE_TIMBER)
        sb.add_box(MAT_EARTH, (1.65, 2.25, 0.24), (-0.36, -2.35, 1.20), ry=6.0, bevel=0.10)
        for sx in (-0.85, 0.28):
            for sy in (-3.25, -1.45):
                sb.add_box(MAT_STRUCT, (0.12, 0.12, 1.14), (sx, sy, 0.0), tile=TILE_TIMBER)
        # Olive ammo crates tucked cleanly under the hood
        sb.add_box(MAT_STRUCT, (0.58, 0.36, 0.32), (-0.25, -2.10, 0.04), rz=8.0, tile=TILE_OLIVE, bevel=0.02)
        sb.add_box(MAT_STRUCT, (0.48, 0.30, 0.26), (-0.20, -2.55, 0.04), rz=-12.0, tile=TILE_OLIVE, bevel=0.02)


def build_anti_drone_net(sb):
    """2024+ FPV counter-drone segment: angled steel stanchions + tensioned camo wire net canopy."""
    y_s = _y_grid(8 if sb.lod == 0 else (4 if sb.lod == 1 else 2))
    _add_earth_and_cut(sb, y_s, lambda y: 0.0, seed=53)
    _add_revetment_and_duckboards(sb, y_s, lambda y: 0.0)

    if sb.lod == 2:
        sb.add_box(MAT_STRUCT, (2.1, 8.8, 0.08), (0.0, 0.0, 1.85), tile=TILE_OLIVE)
        return

    stations = (-4.4, -2.2, 0.0, 2.2, 4.4) if sb.lod == 0 else (-4.2, 0.0, 4.2)
    for py in stations:
        sb.add_beam(MAT_STRUCT, (1.15, py, 0.95), (0.95, py, 1.98), w=0.08, seg=6, tile=TILE_STEEL)
        sb.add_beam(MAT_STRUCT, (-1.10, py, 0.75), (-0.95, py, 1.82), w=0.08, seg=6, tile=TILE_STEEL)
        sb.add_beam(MAT_STRUCT, (-0.95, py, 1.82), (0.95, py, 1.98), w=0.07, seg=6, tile=TILE_STEEL)

    if sb.lod == 0:
        for px, pz in ((-0.95, 1.82), (0.0, 1.94), (0.95, 1.98)):
            sb.add_beam(MAT_STRUCT, (px, -4.6, pz), (px, 4.6, pz), w=0.035, seg=4, tile=TILE_STEEL)
        _add_sniker_niche(sb, -0.58, 0.0, side=-1, length=1.40)

    nx, ny = (8, 12) if sb.lod == 0 else (4, 6)

    def net_height(u, v):
        span_phase = abs(math.sin((v * 9.2 - 4.6) / 2.2 * math.pi))
        across_sag = 4.0 * u * (1.0 - u) * 0.16
        eave_drop = 0.28 * max(0.0, abs(u - 0.5) * 2.0 - 0.78) / 0.22
        tilt = (u - 0.5) * 0.16
        return 1.92 + tilt - across_sag - 0.12 * span_phase - eave_drop

    sb.add_net_grid(2.35, 9.2, nx, ny, net_height, at=(0.0, 0.0, 0.0))


def build_dugout_bunker(sb):
    """Deep-buried log & corrugated culvert personnel dugout ("Blindazh") with grounded earth mound."""
    y_s = _y_grid(10 if sb.lod == 0 else (5 if sb.lod == 1 else 2))

    def shift(y):
        return 0.45 * max(0.0, 1.0 - (abs(y) / 3.8) ** 2)

    _add_earth_and_cut(sb, y_s, shift, front_outer=2.85, rear_outer=2.65, seed=67)
    _add_revetment_and_duckboards(sb, y_s, shift, sandbags=True, posts=(sb.lod == 0))

    if sb.lod == 2:
        _add_earth_mound(sb, -2.15, 0.0, 2.35, 2.85, 1.75, n_sides=6)
        sb.add_box(MAT_STRUCT, (0.8, 2.2, 1.05), (-0.75, 0.0, 0.10), tile=TILE_CONCRETE)
        return

    # Grounded multi-layer earth cover mound (extends smoothly to SKIRT_DEPTH=-1.6m!)
    _add_earth_mound(sb, -2.35, 0.0, 2.35, 3.05, 1.85, n_sides=10 if sb.lod == 0 else 6)

    # Exposed timber log roof beams + precast concrete lintel facing the trench
    sb.add_box(MAT_STRUCT, (0.55, 3.4, 0.32), (-0.64, 0.0, 1.12), tile=TILE_CONCRETE, bevel=0.03)
    if sb.lod == 0:
        for k in range(4):
            lz = 1.40 + k * 0.14
            sb.add_cyl(MAT_STRUCT, 0.10, 3.5 - k * 0.28, (-0.78 - k * 0.14, -(1.75 - k * 0.14), lz),
                       axis="Y", seg=8, tile=TILE_TIMBER)
        sb.add_box(MAT_STRUCT, (0.18, 2.7, 1.12), (-0.82, 0.0, 0.04), tile=TILE_CORRUGATED)
        sb.add_box(MAT_STRUCT, (0.35, 1.10, 0.98), (-0.98, 0.0, 0.04), tile=TILE_DARK_EARTH)
        sb.add_box(MAT_STRUCT, (0.50, 1.45, 0.88), (-0.18, 0.35, 0.02), tile=TILE_SANDBAG, bevel=0.04)
        sb.add_cyl(MAT_STRUCT, 0.07, 0.85, (-2.4, 0.85, 1.72), seg=8, tile=TILE_STEEL)
        sb.add_cyl(MAT_STRUCT, 0.13, 0.04, (-2.4, 0.85, 2.55), seg=8, tile=TILE_STEEL)
        sb.add_box(MAT_STRUCT, (0.55, 0.42, 0.34), (-0.45, -1.25, 0.04), rz=12.0, tile=TILE_OLIVE, bevel=0.02)
        sb.add_net_grid(2.1, 4.2, 5, 8, lambda u, v: 1.48 - u * 0.50 - 0.08 * math.sin(u * math.pi),
                        at=(-1.18, 0.0, 0.0))


def build_junction_t(sb):
    """Reinforced T-junction with sloped -X communication trench branch & opposing blast-baffle."""
    y_s = _y_grid(8 if sb.lod == 0 else (4 if sb.lod == 1 else 2))
    # Continuous front (+X) berm
    sb.add_ribbon(
        MAT_EARTH, y_s,
        lambda y, iy: _berm_profile(y, iy, 0.0, 0.60, 1.16, 0.82, 2.85, 2.55, 79)[1],
        end_drop=-0.10,
    )

    if sb.lod == 2:
        for sign in (-1.0, 1.0):
            y_half = [sign * (0.72 + (HALF_LEN + OVERLAP - 0.72) * i / 2) for i in range(3)]
            if sign < 0:
                y_half = y_half[::-1]
            sb.add_ribbon(
                MAT_EARTH, y_half,
                lambda y, iy: [(-2.55, SKIRT_DEPTH), (-0.98, 0.82), (-0.60, 0.01)],
                end_drop=-0.06,
            )
        sb.add_ribbon(MAT_STRUCT, y_s, lambda y, iy: [(-0.60, 0.02), (0.60, 0.02)], tile=TILE_DARK_EARTH, clamp_tile=True)
        sb.add_box(MAT_STRUCT, (4.0, 1.20, 0.02), (-2.60, 0.0, 0.01), tile=TILE_DARK_EARTH)
        return

    # Two rear berm halves along Y leaving [-0.72, +0.72] open for the -X communication branch
    for sign in (-1.0, 1.0):
        y_half = [sign * (0.72 + (HALF_LEN + OVERLAP - 0.72) * i / 4) for i in range(5)]
        if sign < 0:
            y_half = y_half[::-1]
        sb.add_ribbon(
            MAT_EARTH, y_half,
            lambda y, iy: _berm_profile(y, iy, 0.0, 0.60, 1.16, 0.82, 2.85, 2.55, 83)[0],
            end_drop=-0.08,
        )
        sb.add_ribbon(
            MAT_STRUCT, y_half,
            lambda y, iy: [(-0.57, 0.02), (-0.57, 0.74)],
            tile=TILE_TIMBER, clamp_tile=True,
        )

    # Sloped earth berms along the -X branch (x in [-4.8, -0.98]) matching main berm profile!
    x_branch = [-4.80 + 3.82 * i / 4 for i in range(5)]
    for side_y in (-1.0, 1.0):
        bm_e = sb.bms[MAT_EARTH]
        uv_e = bm_e.loops.layers.uv.verify()
        rings = []
        for ix, px in enumerate(x_branch):
            # Profile in (y, z) rotated 90 deg from main trench
            prof = [
                (side_y * 2.55, SKIRT_DEPTH),
                (side_y * 2.10, -0.02),
                (side_y * 1.55, 0.24),
                (side_y * 0.98, 0.82),
                (side_y * 0.60, 0.0),
                (side_y * 0.60, -0.05),
            ]
            if side_y < 0:
                prof = prof[::-1]
            ring = [bm_e.verts.new((px, py, pz + (-0.08 if ix == 0 else 0.0))) for (py, pz) in prof]
            rings.append(ring)
        new_f = []
        for r0, r1 in zip(rings, rings[1:]):
            for k in range(len(r0) - 1):
                f = bm_e.faces.new((r0[k], r0[k + 1], r1[k + 1], r1[k]))
                new_f.append(f)
                for loop in f.loops:
                    co = loop.vert.co
                    loop[uv_e].uv = (co.x / 4.0, co.y / 4.0)
        sb._tag_faces(MAT_EARTH, new_f, tile=(0, 0), uv_tile=4.0)

        for ix in range(4):
            cx = -1.2 - ix * 0.95
            sb.add_box(MAT_STRUCT, (0.94, 0.08, 0.74), (cx, side_y * 0.58, 0.02), tile=TILE_TIMBER)

    sb.add_ribbon(MAT_STRUCT, y_s, lambda y, iy: [(-0.58, 0.01), (0.58, 0.01)], tile=TILE_DARK_EARTH, clamp_tile=True)
    sb.add_box(MAT_STRUCT, (4.2, 1.15, 0.04), (-2.6, 0.0, 0.0), tile=TILE_DARK_EARTH)
    sb.add_box(MAT_STRUCT, (3.8, 0.48, 0.04), (-2.4, 0.0, 0.02), tile=TILE_DUCKBOARD)
    sb.add_ribbon(MAT_STRUCT, y_s, lambda y, iy: [(-0.32, 0.04), (0.14, 0.04)], tile=TILE_DUCKBOARD, clamp_tile=True)
    sb.add_ribbon(MAT_STRUCT, y_s, lambda y, iy: [(0.57, 1.00), (0.57, 0.02)], tile=TILE_CORRUGATED, clamp_tile=True)

    if sb.lod == 0:
        sb.add_box(MAT_STRUCT, (0.18, 1.55, 0.16), (-0.65, 0.0, 1.02), tile=TILE_TIMBER)
        for sy in (-0.68, 0.68):
            sb.add_box(MAT_STRUCT, (0.16, 0.16, 1.08), (-0.65, sy, 0.0), tile=TILE_TIMBER)
        sb.add_box(MAT_STRUCT, (0.48, 2.20, 0.34), (0.94, 0.0, 1.00), tile=TILE_SANDBAG, bevel=0.04)


def build_scrape_shallow(sb):
    """Early hasty fighting scrape (Stage 0): shallow raw excavation + hasty sandbag stacks."""
    y_s = _y_grid(6 if sb.lod == 0 else (3 if sb.lod == 1 else 2))
    _add_earth_and_cut(sb, y_s, lambda y: 0.0, half_cut=0.52, front_h=0.58, rear_h=0.38,
                       front_outer=2.05, rear_outer=1.85, seed=97)
    if sb.lod <= 1:
        sb.add_box(MAT_STRUCT, (0.44, 2.40, 0.26), (0.76, -1.60, 0.45), tile=TILE_SANDBAG, bevel=0.03)
        sb.add_box(MAT_STRUCT, (0.44, 2.20, 0.26), (0.76, +1.80, 0.45), tile=TILE_SANDBAG, bevel=0.03)
    if sb.lod == 0:
        sb.add_box(MAT_STRUCT, (0.52, 0.36, 0.28), (-0.15, 0.25, 0.01), rz=14.0, tile=TILE_OLIVE, bevel=0.02)


def build_end_cap(sb):
    """Closed symmetric rounded trench terminus / listening post (open at -Y, capped at +Y)."""
    y_s = [-HALF_LEN - OVERLAP + (7.2 + OVERLAP) * i / (6 if sb.lod == 0 else 3) for i in range((6 if sb.lod == 0 else 3) + 1)]
    _add_earth_and_cut(sb, y_s, lambda y: 0.0, half_cut=0.58, front_h=0.98, rear_h=0.98,
                       front_outer=2.45, rear_outer=2.45, seed=109)
    _add_revetment_and_duckboards(sb, y_s, lambda y: 0.0, front_h=0.86, rear_h=0.86,
                                  front_tile=TILE_TIMBER, rear_tile=TILE_TIMBER,
                                  posts=(sb.lod == 0), duckboards=(sb.lod <= 1), sandbags=False, fire_step=False)
    # Grounded rounded earth cap sealing the end cleanly
    _add_earth_mound(sb, 0.0, 2.70, 2.30, 1.85, 1.04, n_sides=10 if sb.lod == 0 else 6)
    if sb.lod <= 1:
        sb.add_box(MAT_STRUCT, (1.40, 0.65, 0.88), (0.0, 2.25, 0.02), tile=TILE_SANDBAG, bevel=0.04)
        sb.add_box(MAT_STRUCT, (0.52, 0.36, 0.28), (0.0, 1.40, 0.04), rz=15.0, tile=TILE_OLIVE, bevel=0.02)


def build_wire_obstacle(sb):
    """Modern 10m forward obstacle belt: concertina razor-wire coils on angled pickets + dragon's teeth."""
    if sb.lod == 2:
        # Ultra-light dark metallic obstacle strip + 2 concrete tooth silhouettes
        sb.add_box(MAT_STRUCT, (0.65, 9.4, 0.42), (0.0, 0.0, 0.0), tile=TILE_STEEL)
        sb.add_tetra_tooth((0.95, -2.5, 0.0), rz=15.0)
        sb.add_tetra_tooth((0.95, +2.5, 0.0), rz=-20.0)
        return

    # 2 concrete tetrahedral dragon's teeth on the forward edge
    sb.add_tetra_tooth((1.15, -2.4, 0.0), rz=18.0)
    sb.add_tetra_tooth((1.15, +2.6, 0.0), rz=-22.0)

    # 4 steel X-frame pickets along 10m
    pickets = (-4.2, -1.4, 1.4, 4.2)
    for py in pickets:
        sb.add_beam(MAT_STRUCT, (-0.42, py, -0.20), (0.42, py, 0.88), w=0.045, seg=4, tile=TILE_STEEL)
        sb.add_beam(MAT_STRUCT, (0.42, py, -0.20), (-0.42, py, 0.88), w=0.045, seg=4, tile=TILE_STEEL)

    # Helical concertina wire coils (LOD0: 14 turns, LOD1: 6 diamond turns)
    turns = 14 if sb.lod == 0 else 6
    steps_per_turn = 7 if sb.lod == 0 else 4
    r_coil = 0.38
    pts = []
    total_steps = turns * steps_per_turn
    for i in range(total_steps + 1):
        t = i / total_steps
        ang = 2.0 * math.pi * turns * t
        py = -4.6 + 9.2 * t
        px = r_coil * math.cos(ang)
        pz = 0.36 + r_coil * math.sin(ang)
        pts.append((px, py, pz))
    for a, b in zip(pts, pts[1:]):
        sb.add_beam(MAT_STRUCT, a, b, w=0.024 if sb.lod == 0 else 0.038, seg=3, tile=TILE_STEEL)

    if sb.lod == 0:
        # Upper stabilizer strand along pickets
        sb.add_beam(MAT_STRUCT, (0.0, -4.6, 0.72), (0.0, 4.6, 0.72), w=0.022, seg=3, tile=TILE_STEEL)


SEGMENTS = [
    ("straight_timber", build_straight_timber),
    ("zigzag_traverse", build_zigzag_traverse),
    ("curve_left", build_curve_left),
    ("curve_right", build_curve_right),
    ("firing_bay", build_firing_bay),
    ("anti_drone_net", build_anti_drone_net),
    ("dugout_bunker", build_dugout_bunker),
    ("junction_t", build_junction_t),
    ("scrape_shallow", build_scrape_shallow),
    ("end_cap", build_end_cap),
    ("wire_obstacle", build_wire_obstacle),
]


# --- Showcase preview scene & EEVEE AgX renders ----------------------------------------------------------------

def _make_preview_materials():
    mats = {}
    specs = [
        (MAT_EARTH, "TrenchEarth", "Trench_Earth", (0.95, 0.92, 0.86, 1.0), False),
        (MAT_STRUCT, "TrenchStructure", "Trench_StructAtlas", (1.0, 1.0, 1.0, 1.0), False),
        (MAT_NET, "TrenchNet", "Trench_Net", (1.0, 1.0, 1.0, 1.0), True),
    ]
    for mid, name, tex_prefix, tint, alpha_clip in specs:
        m = bpy.data.materials.new(name)
        m.use_nodes = True
        nt = m.node_tree
        bsdf = nt.nodes["Principled BSDF"]
        bsdf.inputs["Roughness"].default_value = 0.85

        b_path = os.path.join(SOURCE_DIR, tex_prefix + "_BaseColor.png")
        if os.path.exists(b_path):
            tex = nt.nodes.new("ShaderNodeTexImage")
            tex.image = bpy.data.images.load(b_path, check_existing=True)
            mix = nt.nodes.new("ShaderNodeMix")
            mix.data_type, mix.blend_type = "RGBA", "MULTIPLY"
            mix.inputs["Factor"].default_value = 1.0
            nt.links.new(tex.outputs["Color"], mix.inputs[6])
            mix.inputs[7].default_value = tint
            nt.links.new(mix.outputs[2], bsdf.inputs["Base Color"])
            if alpha_clip:
                nt.links.new(tex.outputs["Alpha"], bsdf.inputs["Alpha"])
                m.alpha_threshold = 0.42

        n_path = os.path.join(SOURCE_DIR, tex_prefix + "_Normal.png")
        if os.path.exists(n_path):
            ntex = nt.nodes.new("ShaderNodeTexImage")
            ntex.image = bpy.data.images.load(n_path, check_existing=True)
            ntex.image.colorspace_settings.name = "Non-Color"
            nmap = nt.nodes.new("ShaderNodeNormalMap")
            nt.links.new(ntex.outputs["Color"], nmap.inputs["Color"])
            nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])

        mg_path = os.path.join(SOURCE_DIR, tex_prefix + "_MetalGloss.png")
        if os.path.exists(mg_path):
            mtex = nt.nodes.new("ShaderNodeTexImage")
            mtex.image = bpy.data.images.load(mg_path, check_existing=True)
            mtex.image.colorspace_settings.name = "Non-Color"
            sep = nt.nodes.new("ShaderNodeSeparateColor")
            nt.links.new(mtex.outputs["Color"], sep.inputs["Color"])
            nt.links.new(sep.outputs["Red"], bsdf.inputs["Metallic"])
            inv = nt.nodes.new("ShaderNodeMath")
            inv.operation = "SUBTRACT"
            inv.inputs[0].default_value = 1.0
            nt.links.new(mtex.outputs["Alpha"], inv.inputs[1])
            nt.links.new(inv.outputs["Value"], bsdf.inputs["Roughness"])

        mats[mid] = m
    return mats


def _load_tseg_to_blender(tseg_path, name, mats):
    with gzip.open(tseg_path, "rb") as fh:
        magic = fh.read(4)
        assert magic == b"TSEG"
        _, sub_count = struct.unpack("<ii", fh.read(8))
        verts = []
        faces = []
        uvs = []
        face_mats = []
        for _ in range(sub_count):
            mat_id, vc, ic = struct.unpack("<iii", fh.read(12))
            base_v = len(verts)
            raw_v = struct.unpack(f"<{vc * 8}f", fh.read(vc * 32))
            for i in range(vc):
                o = i * 8
                # Back from Unity (x, z, y) to Blender (x, y, z)
                verts.append((raw_v[o], raw_v[o + 2], raw_v[o + 1]))
                uvs.append((raw_v[o + 6], raw_v[o + 7]))
            raw_i = struct.unpack(f"<{ic}i", fh.read(ic * 4))
            for i in range(0, ic, 3):
                faces.append((base_v + raw_i[i], base_v + raw_i[i + 2], base_v + raw_i[i + 1]))
                face_mats.append(mat_id)

    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    uv_layer = me.uv_layers.new()
    for li, loop in enumerate(me.loops):
        uv_layer.data[li].uv = uvs[loop.vertex_index]

    used_mats = []
    mat_to_slot = {}
    for mid in (MAT_EARTH, MAT_STRUCT, MAT_NET):
        if mid in face_mats:
            mat_to_slot[mid] = len(used_mats)
            used_mats.append(mats[mid])
            me.materials.append(mats[mid])
    for poly, mid in zip(me.polygons, face_mats):
        poly.material_index = mat_to_slot[mid]
        poly.use_smooth = (mid == MAT_EARTH)

    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def _setup_render_world():
    bpy.ops.wm.read_homefile(use_empty=True, use_factory_startup=True)
    sc = bpy.context.scene
    engines = [e.identifier for e in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    sc.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in engines else "BLENDER_EEVEE"
    sc.render.resolution_x = 1400
    sc.render.resolution_y = 900
    try:
        sc.eevee.use_raytracing = True
        sc.eevee.use_shadows = True
    except AttributeError:
        pass
    sc.view_settings.view_transform = "AgX"
    sc.view_settings.exposure = -0.35

    w = bpy.data.worlds.new("Sky")
    sc.world = w
    w.use_nodes = True
    sky = w.node_tree.nodes.new("ShaderNodeTexSky")
    try:
        sky.sky_type = "NISHITA"
        sky.sun_elevation = math.radians(34)
        sky.sun_rotation = math.radians(135)
    except (AttributeError, TypeError):
        pass
    w.node_tree.links.new(sky.outputs[0], w.node_tree.nodes["Background"].inputs[0])
    w.node_tree.nodes["Background"].inputs[1].default_value = 0.25

    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
    sun.data.energy = 3.6
    sun.data.angle = math.radians(1.5)
    sun.rotation_euler = (math.radians(52), 0.0, math.radians(135))
    sc.collection.objects.link(sun)

    # Grass/loam terrain bed at z = 0
    gme = bpy.data.meshes.new("Ground")
    gme.from_pydata([(-240, -240, 0.0), (240, -240, 0.0), (240, 240, 0.0), (-240, 240, 0.0)], [], [(0, 1, 2, 3)])
    gm = bpy.data.materials.new("GroundMat")
    gm.use_nodes = True
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.16, 0.19, 0.10, 1.0)
    gm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.95
    gme.materials.append(gm)
    sc.collection.objects.link(bpy.data.objects.new("Ground", gme))

    cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
    cam.data.lens = 38
    sc.collection.objects.link(cam)
    sc.camera = cam
    return sc, cam


def _render_to(sc, cam, eye, target, filepath):
    cam.location = _v(eye)
    cam.rotation_euler = (_v(target) - _v(eye)).to_track_quat("-Z", "Y").to_euler()
    sc.render.filepath = filepath
    bpy.ops.render.render(write_still=True)


def render_previews():
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    sc, cam = _setup_render_world()
    mats = _make_preview_materials()

    # 1. Segments Grid: all 11 LOD0 segments arranged cleanly
    grid_objs = []
    for idx, (kind, _) in enumerate(SEGMENTS):
        col_i = idx % 4
        row_i = idx // 4
        px = (col_i - 1.5) * 11.0
        py = (1.0 - row_i) * 13.5
        ob = _load_tseg_to_blender(os.path.join(SOURCE_DIR, f"{kind}_lod0.tseg"), f"grid_{kind}", mats)
        ob.location = (px, py, 0.0)
        grid_objs.append(ob)
    _render_to(sc, cam, (22.0, -34.0, 26.0), (0.0, -1.0, 0.5), os.path.join(PREVIEW_DIR, "segments_grid.png"))
    for ob in grid_objs:
        bpy.data.objects.remove(ob, do_unlink=True)

    # 2. LODs Compare: dugout_bunker + firing_bay LOD0 / LOD1 / LOD2 side by side
    lod_objs = []
    for li in range(3):
        ob1 = _load_tseg_to_blender(os.path.join(SOURCE_DIR, f"dugout_bunker_lod{li}.tseg"), f"cmp_bunker_{li}", mats)
        ob1.location = ((li - 1) * 9.5, 5.2, 0.0)
        ob2 = _load_tseg_to_blender(os.path.join(SOURCE_DIR, f"firing_bay_lod{li}.tseg"), f"cmp_bay_{li}", mats)
        ob2.location = ((li - 1) * 9.5, -5.2, 0.0)
        lod_objs.extend([ob1, ob2])
    _render_to(sc, cam, (16.0, -21.0, 14.0), (0.0, 0.0, 0.5), os.path.join(PREVIEW_DIR, "lods_compare.png"))
    for ob in lod_objs:
        bpy.data.objects.remove(ob, do_unlink=True)

    # 3. Curved S-bend Frontline Hero Network (demonstrates interlocking segments along a curved trace!)
    # Chain along a smooth curved spline:
    # start end_cap (flipped) -> straight -> curve_right -> curve_right -> firing_bay ->
    # curve_left -> anti_drone_net -> junction_t -> dugout_bunker -> zigzag_traverse -> curve_left -> end_cap
    seq = [
        ("end_cap", 180.0),
        ("straight_timber", 0.0),
        ("curve_right", +18.0),
        ("curve_right", +18.0),
        ("firing_bay", 0.0),
        ("curve_left", -18.0),
        ("anti_drone_net", 0.0),
        ("junction_t", 0.0),
        ("dugout_bunker", 0.0),
        ("zigzag_traverse", 0.0),
        ("curve_left", -18.0),
        ("end_cap", 0.0),
    ]
    hero_objs = []
    pos = Vector((-6.0, -52.0, 0.0))
    heading_deg = 0.0  # 0 deg = +Y, +X is right (enemy side)

    def forward_vec(deg):
        r = math.radians(deg)
        return Vector((math.sin(r), math.cos(r), 0.0))

    for idx, (kind, d_ang) in enumerate(seq):
        if kind == "end_cap" and idx == 0:
            # Start cap sits on same heading, rotated 180 so open throat connects to segment 1
            f = forward_vec(heading_deg)
            mid = pos + f * HALF_LEN
            ob = _load_tseg_to_blender(os.path.join(SOURCE_DIR, f"{kind}_lod0.tseg"), f"hero_{idx}_{kind}", mats)
            ob.location = mid
            ob.rotation_euler = (0.0, 0.0, math.radians(-heading_deg + 180.0))
            hero_objs.append(ob)
            pos = pos + f * SEG_LEN
            continue

        seg_heading = heading_deg + d_ang * 0.5
        f = forward_vec(seg_heading)
        mid = pos + f * HALF_LEN
        ob = _load_tseg_to_blender(os.path.join(SOURCE_DIR, f"{kind}_lod0.tseg"), f"hero_{idx}_{kind}", mats)
        ob.location = mid
        ob.rotation_euler = (0.0, 0.0, math.radians(-seg_heading))
        hero_objs.append(ob)

        # Parallel wire obstacle belt 9m forward (+X) on middle segments
        if 1 <= idx <= 10:
            right = Vector((f.y, -f.x, 0.0))
            w_ob = _load_tseg_to_blender(os.path.join(SOURCE_DIR, "wire_obstacle_lod0.tseg"), f"wire_{idx}", mats)
            w_ob.location = mid + right * 9.0
            w_ob.rotation_euler = (0.0, 0.0, math.radians(-seg_heading))
            hero_objs.append(w_ob)

        # Rear communication trench branch from junction_t (idx == 7)
        if kind == "junction_t":
            right = Vector((f.y, -f.x, 0.0))
            for k in range(3):
                c_ob = _load_tseg_to_blender(
                    os.path.join(SOURCE_DIR, ("straight_timber" if k != 1 else "curve_left") + "_lod0.tseg"),
                    f"link_{k}", mats,
                )
                c_ob.location = mid - right * (9.0 + k * 10.0)
                c_ob.rotation_euler = (0.0, 0.0, math.radians(-seg_heading + 90.0))
                hero_objs.append(c_ob)

        pos = pos + f * SEG_LEN
        heading_deg += d_ang

    _render_to(sc, cam, (20.0, -14.0, 12.5), (-3.0, -2.0, 0.8), os.path.join(PREVIEW_DIR, "curved_hero_close.png"))
    _render_to(sc, cam, (44.0, -40.0, 48.0), (-2.0, -4.0, 0.0), os.path.join(PREVIEW_DIR, "curved_hero_aerial.png"))


def build_all(render=True):
    os.makedirs(SOURCE_DIR, exist_ok=True)
    stats = {}
    for kind, fn in SEGMENTS:
        stats[kind] = {}
        for lod in (0, 1, 2):
            sb = SegmentBuilder(kind, lod)
            fn(sb)
            out_path = os.path.join(SOURCE_DIR, f"{kind}_lod{lod}.tseg")
            stats[kind][f"lod{lod}"] = sb.export_tseg(out_path)
            sb.dispose()
    if render:
        render_previews()
    return {"source_dir": SOURCE_DIR, "preview_dir": PREVIEW_DIR, "segments": stats}


if __name__ == "__main__":
    print(json.dumps(build_all(render=True), indent=2))
