"""Core Blender BMesh procedural architecture & organic geometry builder (Z-up, +Y forward).

All rotations follow Blender Z-up Euler XYZ conventions: yaw is always rotation around Z: rot=(0, 0, deg).
All half-extents are (half_x, half_y, half_z) where z is vertical height.
"""

import math
import random

import bmesh
import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector, noise
from mathutils.bvhtree import BVHTree

from .atlas import CELLS, GRID
from .palette import (
    BLACK,
    CONCRETE_D,
    GLASS,
    IRON,
    MAT_CONCRETE,
    MAT_DECAL,
    MAT_GLASS,
    MAT_METAL,
    MAT_ROCK,
    PANEL,
    PANEL_D,
    STEEL,
    WHITE,
    default_mat_alpha,
    lin,
    mul_rgb,
)

RAYS = [
    Vector((math.sin(a) * math.cos(e), math.cos(a) * math.cos(e), math.sin(e)))
    for e in (0.22, 0.78)
    for a in np.linspace(0, 2 * math.pi, 7)[:-1]
] + [Vector((0, 0, 1))]


def turn(rot):
    return Euler([math.radians(a) for a in rot], 'XYZ').to_matrix().to_4x4()


def around(n, r, start=0.0):
    """Yield (k, x, y, yaw_deg) for n stations on a circle, facing radially outward."""
    for k in range(n):
        a = start + k * 2.0 * math.pi / n
        yield k, r * math.sin(a), r * math.cos(a), -math.degrees(a)


class KitMesh:
    """One scenery shape at one level of detail: primitives in, AO-baked triangle mesh out."""

    def __init__(self, lod: int, mode: str = "model"):
        """mode: 'model' (material classes in alpha), 'sway' (wind sway in alpha), 'ice' (snow mask in alpha),
        'tree' (forest clump), 'atlas' (every face UV-mapped onto a cell of the kit atlas, alpha 1)."""
        self.bm = bmesh.new()
        self.lod = lod
        self.mode = mode
        self.k = 0
        self.c = self.bm.loops.layers.float_color.new("c")
        self.uv = self.bm.loops.layers.uv.new("uv")
        self.duv = self.bm.loops.layers.uv.new("duv")
        self.cell = CELLS["plain"] if mode == "atlas" else None

    def atlas(self, cell: str = "plain"):
        """Atlas mode: the faces added from here on are mapped onto this cell (each primitive fills it once)."""
        self.cell = CELLS[cell]

    def _cell_uv(self, s, t):
        """A point (s, t) in 0..1 of the current cell as atlas UV; 6 px of padding against mip bleed."""
        c, r, w, h = self.cell
        pad = 6.0 / 2048.0
        return (c / GRID + pad + s * (w / GRID - 2 * pad), 1.0 - (r + h) / GRID + pad + t * (h / GRID - 2 * pad))

    def _map_cell(self, faces, verts):
        lo = [min(q.co[i] for q in verts) for i in range(3)]
        span = [max(max(q.co[i] for q in verts) - lo[i], 1e-6) for i in range(3)]
        for f in faces:
            f.normal_update()
            n = f.normal
            a, b = (0, 1) if abs(n.z) >= max(abs(n.x), abs(n.y)) else (1, 2) if abs(n.x) > abs(n.y) else (0, 2)
            for corner in f.loops:
                p = corner.vert.co
                corner[self.uv].uv = self._cell_uv((p[a] - lo[a]) / span[a], (p[b] - lo[b]) / span[b])

    def quad(self, pts, col, away=None, shade=1.0):
        """One flat face from 3+ points; turned to face away from the point `away`. In atlas mode the first four
        corners take the cell's corners (0,0) (1,0) (1,1) (0,1)."""
        pts = [Vector(p) for p in pts]
        uvs = [(0, 0), (1, 0), (1, 1), (0, 1)]
        if away is not None:
            mid = sum(pts, Vector()) / len(pts)
            if (pts[1] - pts[0]).cross(pts[2] - pts[0]).dot(mid - Vector(away)) < 0:
                pts.reverse()
                uvs = uvs[:len(pts)][::-1]
        f = self.bm.faces.new([self.bm.verts.new(p) for p in pts])
        rgb, a = lin(col), self._alpha_for(col, None)
        for i, corner in enumerate(f.loops):
            corner[self.c] = (rgb[0] * shade, rgb[1] * shade, rgb[2] * shade, a)
            if self.cell:
                corner[self.uv].uv = self._cell_uv(*uvs[min(i, 3)])
        return f

    fine = property(lambda s: s.lod == 0)
    mid = property(lambda s: s.lod <= 1)

    def seg(self, n: int) -> int:
        return max(4, round(n * (1.0, 0.6, 0.38)[self.lod]))

    def _alpha_for(self, col, alpha):
        if self.mode == "atlas":
            return 1.0  # not a surface class: the atlas shader branch ignores alpha, and 1 keeps clear of the decal band
        if alpha is not None:
            return float(alpha)
        if self.mode == "sway":
            return 0.0
        if self.mode == "ice":
            return 1.0 if sum(col) > 580 else 0.0
        if self.mode == "tree":
            return 0.0
        return default_mat_alpha(col)

    def _add(self, verts, col, m, smooth=None, shade=1.0, alpha=None, keep_uv=False):
        faces = list({f for v in verts for f in v.link_faces})
        for f in faces:
            f.smooth = bool(smooth and smooth(f))
        if self.cell:
            self._map_cell(faces, verts)
        if m is not None:
            bmesh.ops.transform(self.bm, matrix=m, verts=verts)
        rgb = lin(col)
        a = self._alpha_for(col, alpha)
        for f in faces:
            self.k += 1
            j = shade * (0.965 + 0.07 * ((self.k * 7919) % 13) / 12.0)
            for corner in f.loops:
                corner[self.c] = (rgb[0] * j, rgb[1] * j, rgb[2] * j, a)
                if keep_uv:
                    corner[self.duv].uv = corner[self.uv].uv
        return faces

    def box(self, c, half, col, rot=(0, 0, 0), taper=1.0, bevel=0.0, shade=1.0, alpha=None):
        """Box centered at c, half-extents (hx, hy, hz). taper narrows top; bevel chamfers edges at LOD0."""
        tx, ty = taper if isinstance(taper, tuple) else (taper, taper)
        res = bmesh.ops.create_cube(self.bm, size=2.0)
        verts = res["verts"]
        for q in verts:
            if q.co.z > 0:
                q.co.x *= tx
                q.co.y *= ty
        bmesh.ops.transform(self.bm, matrix=Matrix.Diagonal((*half, 1.0)), verts=verts)
        if bevel > 0.0 and self.fine:
            edges = list({e for v in verts for e in v.link_edges})
            b_amt = min(bevel, min(half) * 0.35)
            if b_amt > 0.005:
                out = bmesh.ops.bevel(
                    self.bm, geom=edges, offset=b_amt, segments=1,
                    affect='EDGES', clamp_overlap=True,
                )
                verts = list({v for g in out.get("verts", []) for v in [g]} | {v for v in verts if v.is_valid})
        return self._add(verts, col, Matrix.Translation(c) @ turn(rot), shade=shade, alpha=alpha)

    def gable_roof(self, c, half, col, rot=(0, 0, 0), ridge_axis='y', overhang=0.25, alpha=None):
        """True triangular-prism pitched roof with overhanging eaves; c is base center of roof."""
        hx, hy, hz = half[0] + overhang, half[1] + overhang, half[2]
        if ridge_axis == 'y':
            pts = [
                (-hx, -hy, 0), (hx, -hy, 0), (hx, hy, 0), (-hx, hy, 0),
                (0, -hy, hz), (0, hy, hz),
            ]
        else:
            pts = [
                (-hx, -hy, 0), (hx, -hy, 0), (hx, hy, 0), (-hx, hy, 0),
                (-hx, 0, hz), (hx, 0, hz),
            ]
        v = [self.bm.verts.new(p) for p in pts]
        if ridge_axis == 'y':
            fdefs = [(0, 3, 2, 1), (0, 1, 4), (2, 3, 5), (0, 4, 5, 3), (1, 2, 5, 4)]
        else:
            fdefs = [(0, 3, 2, 1), (0, 4, 5, 1), (3, 2, 5, 4), (0, 3, 4), (1, 5, 2)]
        for fd in fdefs:
            self.bm.faces.new([v[i] for i in fd])
        return self._add(v, col, Matrix.Translation(c) @ turn(rot), alpha=alpha)

    def hip_roof(self, c, half, col, rot=(0, 0, 0), ridge_ratio=0.55, overhang=0.22, alpha=None):
        """Four-sided hipped roof; c is eave plane center."""
        hx, hy, hz = half[0] + overhang, half[1] + overhang, half[2]
        rx, ry = (hx * ridge_ratio, 0.0) if hx >= hy else (0.0, hy * ridge_ratio)
        pts = [
            (-hx, -hy, 0), (hx, -hy, 0), (hx, hy, 0), (-hx, hy, 0),
            (-rx, -ry, hz), (rx, ry, hz),
        ]
        v = [self.bm.verts.new(p) for p in pts]
        if hx >= hy:
            fdefs = [(0, 3, 2, 1), (0, 1, 5, 4), (2, 3, 4, 5), (0, 4, 3), (1, 2, 5)]
        else:
            fdefs = [(0, 3, 2, 1), (0, 1, 4), (2, 3, 5), (0, 4, 5, 3), (1, 2, 5, 4)]
        for fd in fdefs:
            self.bm.faces.new([v[i] for i in fd])
        return self._add(v, col, Matrix.Translation(c) @ turn(rot), alpha=alpha)

    def cyl(self, base, r, h, col, seg=16, r2=None, rot=(0, 0, 0), caps=True, shade=1.0, alpha=None):
        n = 3 if self.lod == 2 and r < 0.1 else seg if seg <= 8 else self.seg(seg)  # thin rods: 3 sides at LOD2
        v = bmesh.ops.create_cone(
            self.bm, cap_ends=caps, segments=n, radius1=r,
            radius2=r if r2 is None else r2, depth=h,
        )["verts"]
        return self._add(
            v, col,
            Matrix.Translation(base) @ turn(rot) @ Matrix.Translation((0, 0, h / 2.0)),
            smooth=lambda f: len(f.verts) != n, shade=shade, alpha=alpha,
        )

    def ball(self, c, r, col, seg=16, scale=(1, 1, 1), dome=False, rot=(0, 0, 0), shade=1.0, alpha=None):
        n = self.seg(seg)
        v = bmesh.ops.create_uvsphere(
            self.bm, u_segments=n, v_segments=2 * max(2, n // 4), radius=r,
        )["verts"]
        if dome:
            bmesh.ops.delete(self.bm, geom=[q for q in v if q.co.z < -1e-4], context='VERTS')
            v = [q for q in v if q.is_valid]
        return self._add(
            v, col, Matrix.Translation(c) @ turn(rot) @ Matrix.Diagonal((*scale, 1.0)),
            smooth=lambda f: True, shade=shade, alpha=alpha,
        )

    def beam(self, a, b, r, col, seg=6, alpha=None):
        a, d = Vector(a), Vector(b) - Vector(a)
        if d.length < 1e-5 or (self.lod == 2 and r < 0.06):  # under 6 cm radius a beam is sub-pixel at LOD2 range
            return []
        n = 3 if self.lod == 2 and r < 0.1 else seg if seg <= 4 else self.seg(seg)
        v = bmesh.ops.create_cone(
            self.bm, cap_ends=self.mid, segments=n, radius1=r, radius2=r, depth=d.length,
        )["verts"]
        return self._add(
            v, col,
            Matrix.Translation(a) @ d.to_track_quat('Z', 'Y').to_matrix().to_4x4() @ Matrix.Translation((0, 0, d.length / 2.0)),
            smooth=lambda f: n > 4 and len(f.verts) == 4, alpha=alpha,
        )

    def extrude_poly(self, pts2d, z0, z1, col, rot=(0, 0, 0), taper=1.0, cap_bottom=False, cap_top=True, alpha=None):
        """Extrude a 2D counter-clockwise polygon [(x, y), ...] from z0 to z1 with optional top taper."""
        n = len(pts2d)
        cx = sum(p[0] for p in pts2d) / n
        cy = sum(p[1] for p in pts2d) / n
        bot = [self.bm.verts.new((p[0], p[1], z0)) for p in pts2d]
        top = [self.bm.verts.new((cx + (p[0] - cx) * taper, cy + (p[1] - cy) * taper, z1)) for p in pts2d]
        for i in range(n):
            j = (i + 1) % n
            self.bm.faces.new((bot[i], bot[j], top[j], top[i]))
        if cap_top:
            self.bm.faces.new(top)
        if cap_bottom:
            self.bm.faces.new(list(reversed(bot)))
        return self._add(bot + top, col, turn(rot), alpha=alpha)

    def loft(self, rings, colors, close_start=False, close_end=False, smooth=False, rot=(0, 0, 0), offset=(0, 0, 0), alpha=None):
        """Loft between equal-length 3D rings. colors can be one RGB tuple or a list of per-ring RGB tuples."""
        m = Matrix.Translation(offset) @ turn(rot)
        n_rings = len(rings)
        n_pts = len(rings[0])
        vrings = [[self.bm.verts.new(m @ Vector(p)) for p in ring] for ring in rings]
        per_ring = isinstance(colors[0], (tuple, list))
        for k in range(n_rings - 1):
            col = colors[k] if per_ring else colors
            rgb = lin(col)
            a = self._alpha_for(col, alpha)
            for i in range(n_pts):
                j = (i + 1) % n_pts
                f = self.bm.faces.new((vrings[k][i], vrings[k][j], vrings[k + 1][j], vrings[k + 1][i]))
                f.smooth = smooth
                st = ((k, i), (k, i + 1), (k + 1, i + 1), (k + 1, i))
                for loop, (kk, ii) in zip(f.loops, st):
                    loop[self.c] = (*rgb, a)
                    if self.cell:
                        loop[self.uv].uv = self._cell_uv(kk / (n_rings - 1), ii / n_pts)
        if close_start:
            col = colors[0] if per_ring else colors
            rgb = lin(col)
            a = self._alpha_for(col, alpha)
            f = self.bm.faces.new(list(reversed(vrings[0])))
            for loop in f.loops:
                loop[self.c] = (*rgb, a)
        if close_end:
            col = colors[-1] if per_ring else colors
            rgb = lin(col)
            a = self._alpha_for(col, alpha)
            f = self.bm.faces.new(vrings[-1])
            for loop in f.loops:
                loop[self.c] = (*rgb, a)
        return [v for ring in vrings for v in ring]

    def annulus(self, c, r_in, r_out, h, col, seg=16, alpha=None):
        """Flat ring (walkway, rim, collar) with base centre c: outer wall, top, inner wall and underside."""
        n = seg if seg <= 8 else self.seg(seg)

        def ring(r, z):
            return [(c[0] + r * math.cos(k * math.tau / n), c[1] + r * math.sin(k * math.tau / n), c[2] + z) for k in range(n)]

        rings = [ring(r_out, 0), ring(r_out, h), ring(r_in, h), ring(r_in, 0), ring(r_out, 0)]
        return self.loft(rings, col, alpha=alpha)

    def rock(self, c, r, col, seed, scale=(1, 1, 1), rough=0.35, rot=(0, 0, 0), subdiv=1, flat_base=True, alpha=None):
        """Angular faceted rock mass; subdiv=1 (20 tris) or subdiv=2 (80 tris), flat-seated at base."""
        v = bmesh.ops.create_icosphere(self.bm, subdivisions=subdiv, radius=1.0)["verts"]
        svec = Vector((seed * 7.1, seed * 3.3, seed * 1.9))
        for q in v:
            n1 = noise.noise(q.co * 1.35 + svec)
            n2 = noise.noise(q.co * 3.1 + Vector((seed, 0.0, seed * 1.7)))
            # Subtle stratification along Z for sedimentary cleavage
            strata = 0.14 * math.sin(q.co.z * 5.2 + seed)
            disp = 1.0 + rough * n1 + rough * 0.42 * n2 + strata * rough
            q.co *= disp
            if flat_base and q.co.z < -0.55:
                q.co.z = -0.55 + (q.co.z + 0.55) * 0.25
        return self._add(
            v, col,
            Matrix.Translation(c) @ turn(rot) @ Matrix.Diagonal((r * scale[0], r * scale[1], r * scale[2], 1.0)),
            alpha=alpha,
        )

    def decal(self, center, half, rot, cell, col=WHITE):
        """Atlas-mapped cutout quad raycast-snapped onto existing surface; alpha=192/255."""
        n = (turn(rot).to_3x3() @ Vector((0, 0, 1))).normalized()
        tree = BVHTree.FromBMesh(self.bm)
        hit = tree.ray_cast(Vector(center) + n * 2.5, -n, 5.0)
        if hit[0] is not None:
            center = hit[0]
        v = bmesh.ops.create_grid(self.bm, x_segments=1, y_segments=1, size=1.0)["verts"]
        m = (Matrix.Translation(center) @ turn(rot)
             @ Matrix.Translation((0, 0, 0.02))
             @ Matrix.Diagonal((half[0], half[1], 1.0, 1.0)))
        f = self._add(v, col, m, alpha=MAT_DECAL)[0]
        i, j = cell
        pad = 10 / 1024.0
        x0, y0 = i * 0.25 + pad, (3 - j) * 0.25 + pad
        x1, y1 = (i + 1) * 0.25 - pad, (4 - j) * 0.25 - pad
        for corner, uv in zip(f.loops, ((x0, y0), (x1, y0), (x1, y1), (x0, y1))):
            corner[self.duv].uv = uv
        return f

    def finish(self, name: str, wet_line: float | None = None, ground_dirt: float = 0.0):
        """Triangulate, compute BVH ambient occlusion + weathering gradients, and pack Blender Mesh + arrays."""
        bm = self.bm
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.normal_update()
        bm.verts.ensure_lookup_table()
        tree = BVHTree.FromBMesh(bm)
        top = max((v.co.z for v in bm.verts), default=1.0)
        reach = max(1.6, 0.30 * max((max(abs(x) for x in v.co) for v in bm.verts), default=1.0))

        # Pass 1: per-vertex AO & height/waterline weathering
        ao_cache = []
        for v in bm.verts:
            q = v.normal.to_track_quat('Z', 'Y')
            start, hit = v.co + v.normal * 0.05, 0
            for ray in RAYS:
                d = q @ ray
                if tree.ray_cast(start, d, reach)[0] is not None:
                    hit += 1
                elif d.z < -0.05 and start.z > 0.0 and -start.z / d.z < reach:
                    hit += 1
            k = (1.0 - 0.34 * hit / len(RAYS)) * (0.95 + 0.08 * max(0.0, v.co.z) / max(top, 1e-3))
            if ground_dirt > 0.0 and v.co.z < ground_dirt:
                t = max(0.0, v.co.z) / ground_dirt
                k *= 0.80 + 0.20 * t
            if wet_line is not None and v.co.z < wet_line:
                t = max(0.0, (wet_line - v.co.z) / max(1.5, wet_line + 1.5))
                k *= max(0.56, 1.0 - 0.36 * t)
            ao_cache.append(k)

        for f in bm.faces:
            for corner in f.loops:
                c = corner[self.c]
                if self.mode == "tree":
                    # TreeRenderer expects white/tinted vertex RGB and sway in alpha; skip heavy darkening
                    pass
                else:
                    k = ao_cache[corner.vert.index]
                    corner[self.c] = (c[0] * k, c[1] * k, c[2] * k, c[3])
                if self.mode in ("tree", "atlas"):
                    # Preserve explicit UV0 written by the tree clump builder or mapped onto an atlas cell
                    pass
                elif 0.72 <= c[3] <= 0.78:
                    corner[self.uv].uv = corner[self.duv].uv
                else:
                    p, n = corner.vert.co, f.normal
                    if abs(n.z) >= max(abs(n.x), abs(n.y)):
                        corner[self.uv].uv = (p.x, p.y)
                    elif abs(n.x) > abs(n.y):
                        corner[self.uv].uv = (p.y, p.z)
                    else:
                        corner[self.uv].uv = (p.x, p.z)

        me = bpy.data.meshes.new(name)
        bm.to_mesh(me)
        me.color_attributes.active_color = me.color_attributes["c"]
        n = len(me.loops)
        at = np.zeros(len(me.vertices) * 3, np.float32)
        nrm = np.zeros(n * 3, np.float32)
        col = np.zeros(n * 4, np.float32)
        vi = np.zeros(n, np.int32)
        uv = np.zeros(n * 2, np.float32)
        me.vertices.foreach_get("co", at)
        me.loops.foreach_get("vertex_index", vi)
        me.corner_normals.foreach_get("vector", nrm)
        me.color_attributes["c"].data.foreach_get("color", col)
        me.uv_layers["uv"].data.foreach_get("uv", uv)
        rows = np.concatenate(
            [at.reshape(-1, 3)[vi], nrm.reshape(-1, 3), col.reshape(-1, 4), uv.reshape(-1, 2)],
            axis=1,
        ).round(4)
        rows, index = np.unique(rows, axis=0, return_inverse=True)
        return me, rows.astype(np.float32), index.reshape(-1).astype(np.uint32)


# ---- Shared architectural & mechanical helpers ---------------------------------------------------------------------

def door(b: KitMesh, center, width, height, yaw=0.0, roller=False, frame_col=PANEL_D):
    """Recessed framed personnel or roller door; local +Y is outward."""
    s, c0 = math.sin(math.radians(yaw)), math.cos(math.radians(yaw))
    b.box(center, (width * 0.5 + 0.16, 0.10, height * 0.5 + 0.14), frame_col, (0, 0, yaw))
    b.box(
        (center[0] - 0.06 * s, center[1] + 0.06 * c0, center[2]),
        (width * 0.5, 0.08, height * 0.5),
        PANEL if roller else BLACK, (0, 0, yaw),
    )
    if roller and b.mid:
        for z in (-height * 0.3, 0.0, height * 0.3):
            b.box(
                (center[0] - 0.16 * s, center[1] + 0.16 * c0, center[2] + z),
                (width * 0.5 - 0.06, 0.03, 0.03), STEEL, (0, 0, yaw),
            )


def window(b: KitMesh, center, width, height, yaw=0.0, frame_col=PANEL_D, sill=True):
    """Recessed framed glazing window; local +Y is outward."""
    s, c0 = math.sin(math.radians(yaw)), math.cos(math.radians(yaw))
    b.box(center, (width * 0.5 + 0.10, 0.06, height * 0.5 + 0.10), frame_col, (0, 0, yaw))
    b.box(
        (center[0] - 0.05 * s, center[1] + 0.05 * c0, center[2]),
        (width * 0.5, 0.04, height * 0.5), GLASS, (0, 0, yaw), alpha=MAT_GLASS,
    )
    if sill and b.fine:
        b.box(
            (center[0] - 0.10 * s, center[1] + 0.10 * c0, center[2] - height * 0.5 - 0.08),
            (width * 0.5 + 0.14, 0.12, 0.05), CONCRETE_D, (0, 0, yaw),
        )


def vent(b: KitMesh, center, size, yaw=0.0, louvres=4):
    """Louvred wall or roof vent; local +Y is outward."""
    s, c0 = math.sin(math.radians(yaw)), math.cos(math.radians(yaw))
    b.box(center, (size[0] * 0.5, size[1] * 0.5, size[2] * 0.5), PANEL_D, (0, 0, yaw))
    if b.mid:
        for k in range(louvres):
            z = (k - (louvres - 1) * 0.5) * size[2] / max(1, louvres)
            b.box(
                (center[0] - size[1] * 0.5 * s, center[1] + size[1] * 0.5 * c0, center[2] + z),
                (size[0] * 0.42, 0.025, 0.025), IRON, (0, 0, yaw),
            )


def ladder(b: KitMesh, base, height, yaw=0.0, cage=False, rungs=None):
    """Steel ladder standing at base along local +Z, facing +Y at yaw=0."""
    c, s, c0 = Vector(base), math.sin(math.radians(yaw)), math.cos(math.radians(yaw))
    for side in (-0.26, 0.26):
        a = (c.x + side * c0, c.y + side * s, c.z)
        b.beam(a, (a[0], a[1], a[2] + height), 0.035, IRON, 3)
    n = rungs if rungs is not None else max(2, int(height / 0.35))
    for k in range(n):
        z = 0.35 + (height - 0.7) * k / max(n - 1, 1)
        b.box((c.x, c.y, c.z + z), (0.28, 0.03, 0.025), IRON, (0, 0, yaw))
    if cage and b.fine:
        for z in (height * 0.35, height * 0.68, height * 0.94):
            b.cyl((c.x, c.y, c.z + z - 0.03), 0.44, 0.04, IRON, 8, caps=False)


def pipe_run(b: KitMesh, points, radius, col, clamps=2):
    for a, c in zip(points, points[1:]):
        b.beam(a, c, radius, col, 6)
    for p in points[1:-1]:
        b.cyl((p[0], p[1], p[2] - radius), radius * 1.45, radius * 0.8, IRON, 6)
    if b.fine:
        for a, c in zip(points, points[1:]):
            for k in np.linspace(0.22, 0.78, clamps):
                b.box(
                    (a[0] + (c[0] - a[0]) * k, a[1] + (c[1] - a[1]) * k, a[2] + (c[2] - a[2]) * k),
                    (radius * 1.5, radius * 1.5, radius * 0.4), IRON,
                )


def railing(b: KitMesh, a, c, height, posts):
    a, c = Vector(a), Vector(c)
    for k in range(posts + 1):
        p = a.lerp(c, k / max(1, posts))
        b.box((p.x, p.y, p.z + height * 0.5), (0.04, 0.04, height * 0.5), IRON)
    for z in (height * 0.52, height):
        b.beam((a.x, a.y, a.z + z), (c.x, c.y, c.z + z), 0.035, IRON, 3)


def rubble(b: KitMesh, center, radius, seed, count, col=CONCRETE_D):
    rng = random.Random(seed)
    for k in range(count):
        r = rng.uniform(0.18, 0.55)
        a = rng.uniform(0, 2 * math.pi)
        d = rng.uniform(0, radius)
        b.rock(
            (center[0] + math.cos(a) * d, center[1] + math.sin(a) * d, center[2] + r * 0.28),
            r, col, seed * 31 + k,
            (rng.uniform(1.0, 1.8), rng.uniform(0.6, 1.2), rng.uniform(0.25, 0.55)),
        )


def lattice(b: KitMesh, a, c, w0, w1, col, bays=5, mat_alpha=MAT_METAL):
    """Square tapered lattice tower/boom from a to c; solid tapered core at LOD2."""
    a, c = Vector(a), Vector(c)
    d = c - a
    if d.length < 1e-4:
        return
    q = d.to_track_quat('Z', 'Y')
    if b.lod == 2:
        v = bmesh.ops.create_cone(
            b.bm, cap_ends=False, segments=4,
            radius1=w0 * 0.62, radius2=max(w1 * 0.62, 0.06), depth=d.length,
        )["verts"]
        b._add(
            v, col,
            Matrix.Translation(a) @ q.to_matrix().to_4x4() @ Matrix.Translation((0, 0, d.length * 0.5)) @ turn((0, 0, 45)),
            alpha=mat_alpha,
        )
        return
    r = max(w0, w1) * 0.045

    def corner(t, i):
        w = (w0 + (w1 - w0) * t) * 0.5
        return a + d * t + q @ Vector(((1, 1, -1, -1)[i] * w, (1, -1, -1, 1)[i] * w, 0))

    for i in range(4):
        b.beam(corner(0, i), corner(1, i), r, col, 3, alpha=mat_alpha)
    n = bays if b.fine else max(2, bays // 2)
    for k in range(n):
        for i in range(4):
            b.beam(corner(k / n, i), corner((k + 1) / n, (i + 1) % 4), r * 0.68, col, 3, alpha=mat_alpha)
