"""Trench line: a 60 m zig-zag fire trench; v0 is manned and tidy, v1 is collapsed and abandoned (WP7 story kinds).

Parts breakdown (real-world sizes, metres; the trench runs +Y, the enemy is to +X):
  - trench cut, 1.4 wide: dark duckboard floor strip at ground level (the cut itself cannot dip below the terrain)
  - 4 legs, each ~16.5 m on the diagonal (x +-3.5, y -30..30): the zig-zag stops a shell or a rifle burst running the line
  - parapet berm, front 1.8 wide x 0.9 high (tapered), rear spoil 1.4 wide x 0.55 high: spoil dug out of the cut
  - sandbag course on the front berm, 0.4 wide x 0.3 high, laid in 3-4 m runs (alternating tone = bag rows)
  - timber revetment: plank wall 0.6 high behind a 0.07 board, held by 0.12 posts every ~4 m
  - MG nest on the +Y front corner: 3 sandbag walls 0.9 high around a 2.6 x 2.8 pit, timber roof 0.2 thick at 1.05 m,
    earth cover, gun barrel 1.1 m poking through the front slit
  - tell-tales (LOD0): ammo crates 0.5 x 0.3 x 0.3, rifle leaning on the wall, fuel can, scorch under the nest slit,
    wire posts 1.2 m with strands (v1: rusted, leaning, one strand down)
v1 keeps the same plan: berms slumped to ~0.6x, sandbag runs split and spilled, planks fallen across the cut, nest
roof caved in on one side, wire posts rusted and leaning, nobody home.
"""

import math
import random

from .builder import KitMesh
from .palette import *  # noqa: F401,F403  (colours and MAT_* classes)

PATH = ((-3.5, -30.0), (3.5, -15.0), (-3.5, 0.0), (3.5, 15.0), (-3.5, 30.0))
EARTH = MUD
FLOOR = DARK


def _leg(p, q, s, off):
    """World xy at fraction s along leg p->q, off metres to its front (+x) side."""
    dx, dy = q[0] - p[0], q[1] - p[1]
    n = math.hypot(dx, dy)
    return p[0] + dx * s + off * dy / n, p[1] + dy * s - off * dx / n


def trench_line(b: KitMesh, v: int):
    """60 m x ~12 m. v=0 manned zig-zag with MG nest, v=1 collapsed and abandoned."""
    rng = random.Random(7200 + v)
    ruin = v == 1
    legs = list(zip(PATH, PATH[1:]))
    for i, (p, q) in enumerate(legs):
        dx, dy = q[0] - p[0], q[1] - p[1]
        L = math.hypot(dx, dy)
        yaw = math.degrees(math.atan2(-dx, dy))
        z = 0.01 * i  # offsets the overlapping corner tops against z-fighting
        mx, my = _leg(p, q, 0.5, 0)
        hl = L / 2 + 0.9  # legs overlap at the corners so the cut stays continuous
        sag = 0.5 if ruin else 1.0

        def put(off, hx, hz, col, zc=0.0, hy=hl, taper=1.0, shade=1.0, alpha=None, ds=0.5, tilt=(0, 0)):
            x, y = _leg(p, q, ds, off)
            b.box((x, y, zc + hz + z), (hx, hy, hz), col, (tilt[0], tilt[1], yaw), taper, shade=shade, alpha=alpha)

        # silhouette (all LODs): floor strip, front berm, rear spoil
        put(0.0, 0.7, 0.03, FLOOR, -0.02, shade=0.5, alpha=MAT_GABION)
        put(1.9, 1.15, 0.45 * sag, EARTH, -0.05, taper=0.6, alpha=MAT_ROCK)
        put(-1.6, 0.9, 0.28 * sag, EARTH, -0.05, taper=0.6, shade=0.9, alpha=MAT_ROCK)
        if b.mid:
            # sandbag course on the front berm: runs of 3 alternating tones (v1 splits into two runs on LOD0)
            runs = 2 if ruin and b.fine else 1
            for k in range(runs):
                s0 = 0.08 + k * 0.5
                span = 0.4 if not ruin else 0.3
                x, y = _leg(p, q, s0 + span / 2, 1.0)
                b.box((x, y, 0.45 * sag + 0.17 + z), (0.36, L * span / 2, 0.17), SANDBAG,
                      (0, 0, yaw + (rng.uniform(-5, 5) if ruin else 0)), 0.8, alpha=MAT_GABION,
                      shade=1.1 if k % 2 else 1.25)
            # timber revetment on the front wall (rear wall is LOD0 only)
            if ruin and i % 2:
                put(0.74, 0.04, 0.3, TIMBER, 0.0, hy=L * 0.3, ds=0.35, tilt=(0, 22), alpha=MAT_GABION)
            else:
                put(0.73, 0.04, 0.3, TIMBER, 0.0, alpha=MAT_GABION, shade=0.85 if ruin else 1.0)
        if b.fine:
            if ruin:  # earth slumped off the berm into the cut, blocking it
                put(0.0, 0.62, 0.17, EARTH, 0.0, hy=1.1, taper=0.5, ds=0.3 + 0.4 * (i % 2), alpha=MAT_ROCK)
            if i % 2 == 0:  # rear wall boarded on every other leg
                put(-0.73, 0.04, 0.3, WOOD, 0.0, alpha=MAT_GABION, shade=0.8 if ruin else 1.0)
            if not ruin:
                # one 0.12 post per leg on the front wall (every ~4 m in life, thinned for the budget); v1 loses them
                for s in (0.5,):
                    x, y = _leg(p, q, s, 0.68)
                    b.box((x, y, 0.38), (0.06, 0.06, 0.38), WOOD_D, (0, 0, yaw), alpha=MAT_GABION)

    # MG nest on the +Y front corner (corner point 3), open to the rear
    nx, ny = 5.0, 15.0
    if b.mid:
        wall = 0.45 if not ruin else 0.3
        b.box((nx + 1.4, ny, wall), (0.35, 1.5, wall), SANDBAG, alpha=MAT_GABION)  # front wall
        b.box((nx, ny + 1.35, wall), (1.4, 0.32, wall), SANDBAG, (0, 0, 0), alpha=MAT_GABION, shade=0.94)
        b.box((nx, ny - 1.35, wall * (0.7 if ruin else 1.0)), (1.4, 0.32, wall * (0.7 if ruin else 1.0)),
              SANDBAG, alpha=MAT_GABION, shade=0.97)
        if ruin:
            # roof caved in: slab fallen against the back, earth cover slumped beside it
            b.box((nx - 0.4, ny + 0.2, 0.75), (1.2, 1.2, 0.1), WOOD_D, (24, 8, 6), alpha=MAT_GABION)
        else:
            b.box((nx, ny, 1.05), (2.0, 1.9, 0.1), TIMBER, alpha=MAT_GABION)
            b.box((nx, ny, 1.32), (1.8, 1.7, 0.17), EARTH, taper=0.7, alpha=MAT_ROCK)
            b.beam((nx + 0.2, ny, 0.8), (nx + 2.3, ny, 0.85), 0.045, GUNMETAL, 4)  # barrel through the slit
    if b.fine:
        b.box((nx + 2.0, ny, 0.012), (0.7, 0.8, 0.012), BLACK, (0, 0, rng.uniform(-15, 15)), alpha=MAT_GABION)  # muzzle scorch
        if ruin:
            b.box((nx + 0.3, ny - 0.5, 0.15), (0.22, 0.15, 0.15), WOOD_D, (0, 0, 20), alpha=MAT_GABION)  # smashed crate
            b.beam((nx - 0.9, ny + 0.7, 0.05), (nx + 0.5, ny + 1.0, 0.25), 0.05, GUNMETAL, 3)  # gun on its side
        else:
            b.box((nx - 0.8, ny - 0.8, 0.15), (0.28, 0.16, 0.15), OLIVE_D)  # ammo crate
            # rifle leaning on the second leg's revetment
            x, y = _leg(*legs[2], 0.6, 0.55)
            b.beam((x, y, 0.0), (x + 0.15, y - 0.1, 0.9), 0.025, GUNMETAL, 3)
            x, y = _leg(*legs[0], 0.5, -0.55)
            b.box((x, y, 0.15), (0.12, 0.18, 0.15), ORANGE)  # fuel can

        # wire belt: 4 posts 1.2 m with strands 8 m in front of the line (v1: rusted, leaning, a strand down)
        posts = [(11.0, -22.0 + 11.0 * k + rng.uniform(-1.0, 1.0)) for k in range(4)]
        col = RUST if ruin else IRON
        tops = []
        for k, (x, y) in enumerate(posts):
            lean = rng.uniform(-0.5, 0.5) if ruin else 0.0
            tops.append((x + lean * 0.5, y + lean))
            b.beam((x, y, -0.05), (x + lean * 0.5, y + lean * 0.8, 1.2), 0.035, col, 3)
        for k in range(len(posts) - 1):
            for z0 in (0.8,):
                lo = 0.5 if ruin and k == 2 else 0.0  # fallen strand
                b.beam((tops[k][0], tops[k][1], z0 - lo), (tops[k + 1][0], tops[k + 1][1], z0 - lo), 0.012, RUST_D, 3)


KINDS = (
    ("trench_line", trench_line, 2, 0, "m", "m"),
)
