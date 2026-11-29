"""Helios Array kinds for Ashkara (5 kinds, 10 shapes): the brutalist concrete of helios_core, with clad emitters
and heliostat mirrors on the kit atlas."""

import math
import random

from .builder import KitMesh, around, ladder, lattice, rubble
from .palette import *  # noqa: F401,F403


def _scaffold_tower(b: KitMesh, x, y, half, h, lift=4.0):
    """Tube-and-plank scaffold tower with its base centre at (x, y)."""
    corners = [(x + sx * half, y + sy * half) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    for cx, cy in corners:
        b.beam((cx, cy, 0), (cx, cy, h), 0.09, IRON, 3)
    levels = int(h / lift)
    for k in range(1, levels + 1):
        z = k * lift
        if b.fine or k == levels or (b.mid and k % 2 == 0):  # LOD1: ledgers on every second lift
            for i in range(4):
                b.beam((*corners[i], z), (*corners[(i + 1) % 4], z), 0.07, IRON, 3)
        if b.mid and k % 2:
            b.box((x, y, z + 0.08), (half, half * 0.6, 0.05), WOOD)
        if b.fine:
            i = k % 4
            b.beam((*corners[i], z - lift), (*corners[(i + 1) % 4], z), 0.05, IRON, 3)


def helios_emitter(b: KitMesh, v: int):
    """Helios emitter pylon, 78 m: octagonal plinth, clad mast, three focusing rings round a lens.
    v=0 intact, v=1 broken off above the first ring with a fallen ring, v=2 intact but wrapped in scaffold."""
    b.atlas("plain")
    b.cyl((0, 0, -1.0), 17.0, 5.0, CONCRETE, 8, r2=15.0, rot=(0, 0, 22.5))
    b.atlas("emitter")
    top = 30.0 if v == 1 else 62.0
    b.cyl((0, 0, 4.0), 6.0, top - 4.0, ATLAS_W, 12, r2=6.0 - (top - 4.0) * 0.035)
    for k, x, y, yaw in around(8 if b.mid else 4, 9.5, 0.0):
        b.box((x, y, 10.0), (0.8, 4.0, 6.5), ATLAS_W, (0, 0, yaw), taper=(1.0, 0.3))
    rings = (38.0,) if v == 1 else (38.0, 50.0, 62.0)
    for z in rings:
        r = 15.0 - (z - 38.0) * 0.12
        b.atlas("emitter")
        b.annulus((0, 0, z), r - 2.0, r, 2.2, ATLAS_W, 16)
        b.atlas("plain")
        for k, x, y, yaw in around(4, r - 1.0, 0.78):
            b.beam((x * 0.3, y * 0.3, z - 7.0), (x, y, z + 1.0), 0.6, PANEL_D, 4)
    b.atlas("plain")
    if v == 1:
        b.box((0.8, 0, 30.8), (4.6, 4.6, 1.6), PANEL_D, (14, 9, 30), taper=0.5)
        b.atlas("emitter")
        b.annulus((24, -8, 0.4), 11.0, 13.0, 2.2, ATLAS_W, 16)
        b.cyl((-20, 16, 2.6), 4.4, 20.0, ATLAS_W, 12, rot=(0, 84, 40))
        b.atlas("plain")
        if b.mid:
            rubble(b, (-12, 10, 0.3), 9.0, 91, 6 if b.fine else 3, CONCRETE_D)
            for a in (0.4, 2.3, 4.1):
                b.beam((4 * math.cos(a), 4 * math.sin(a), 30.0), (6 * math.cos(a), 6 * math.sin(a), 35.0 + a), 0.25, RUST, 3)
        return
    b.cyl((0, 0, 62.0), 3.6, 9.0, PANEL_D, 10, r2=2.4)
    b.ball((0, 0, 73.0), 4.2, TURQUOISE, 12)
    b.cyl((0, 0, 76.5), 0.3, 6.0, IRON, 5, r2=0.08)
    if b.mid:
        for k, x, y, yaw in around(4, 5.4, 0.0):
            b.beam((x, y, 6.0), (x * 0.75, y * 0.75, 60.0), 0.35, YELLOW, 4)
        b.annulus((0, 0, 26.0), 5.2, 7.4, 0.3, PANEL_D, 12)
    if b.fine:
        b.box((0, 15.3, 2.0), (2.0, 0.2, 2.4), BLACK)
        b.annulus((0, 0, 70.6), 4.3, 5.0, 0.5, LAMP_GLOW, 12)
    if v == 2:
        for x, y in ((11.0, 0.0), (-11.0, 0.0), (0.0, 11.0)):
            _scaffold_tower(b, x, y, 3.0, 48.0 if x else 36.0, 6.0)
        if b.mid:
            b.box((11.0, 0, 30.0), (3.2, 3.2, 3.0), GREEN_D)
            b.beam((0, 11.0, 36.0), (0, 5.0, 40.0), 0.12, IRON, 3)


def capacitor_hall(b: KitMesh, v: int):
    """Capacitor hall 56 x 30 m with a row of roof capacitors: v=0 intact, v=1 ruined (east end collapsed)."""
    x1 = 28.0 if v == 0 else 8.0
    b.box(((x1 - 28.0) * 0.5, 0, 7.8), ((x1 + 28.0) * 0.5, 15.0, 8.0), CONCRETE, bevel=0.3)
    b.box(((x1 - 28.0) * 0.5, 0, 16.2), ((x1 + 28.0) * 0.5 + 0.6, 15.6, 0.5), CONCRETE_D)
    xs = [x for x in (-22.0, -11.0, 0.0, 11.0, 22.0) if x < x1 - 2]
    for x in xs:
        b.cyl((x, -4, 16.6), 2.6, 7.0, COPPER_OX, 10)
        b.ball((x, -4, 23.6), 2.6, STEEL_L, 10, scale=(1, 1, 0.6), dome=True)
        if b.mid:
            for z in (18.5, 20.5, 22.5):
                b.annulus((x, -4, z), 2.6, 3.2, 0.25, IRON, 10)
    for x in [x for x in (-28.0, -18.7, -9.3, 0.0, 9.3, 18.7, 28.0) if x <= x1 + 0.1]:
        b.box((x, 15.3, 7.6), (0.9, 0.5, 8.0), CONCRETE_D, taper=(1.0, 0.6))
        b.box((x, -15.3, 7.6), (0.9, 0.5, 8.0), CONCRETE_D, taper=(1.0, 0.6))
    b.box((-20, 15.2, 4.0), (4.0, 0.3, 4.0), PANEL_D)
    if b.mid:
        if len(xs) > 1:
            b.beam((xs[0], -4, 25.6), (xs[-1], -4, 25.6), 0.2, STEEL, 4)
        b.box((-6, 8, 17.6), (5.0, 3.0, 1.2), PANEL_D, bevel=0.1)
        b.box(((x1 - 28.0) * 0.5, 15.08, 12.5), ((x1 + 28.0) * 0.5 - 2.0, 0.08, 0.8), GLASS, alpha=MAT_GLASS)
    if v == 1:
        b.box((16, 0, 5.0), (9.0, 15.0, 0.6), CONCRETE_D, (0, 28, 0))
        b.box((27.5, 4, 5.0), (0.6, 9.0, 5.2), CONCRETE, (0, -8, 0))
        b.cyl((20, -12, 2.4), 2.6, 7.0, COPPER_OX, 10, rot=(80, 0, 35))
        if b.mid:
            for y in (-10.0, 0.0, 10.0):
                b.beam((8.2, y, 15.5), (17.0, y + 1.5, 9.0), 0.3, RUST, 4)
            rubble(b, (18, 2, 0.4), 10.0, 95, 8 if b.fine else 4, CONCRETE_D)
    if b.fine:
        b.decal((-20, 15.54, 9.6), (2.4, 1.2), (-90, 0, 0), (1, 1))
        ladder(b, (-27.0, -15.9, 0), 16.4, 180, cage=True, rungs=14)


def mirror_field(b: KitMesh, v: int):
    """Nine heliostats on a 30 m patch, mirrors tilted toward +Y: v=0 working, v=1 derelict (broken, tipped, missing)."""
    rng = random.Random(960 + v)
    for i in range(3):
        for j in range(3):
            x, y = (i - 1) * 10.0 + rng.uniform(-0.6, 0.6), (j - 1) * 10.0 + rng.uniform(-0.6, 0.6)
            if v == 1 and (i, j) in ((0, 2), (2, 0)):
                if b.mid:
                    b.beam((x, y, -0.2), (x, y, 2.2), 0.14, RUST, 3)
                continue
            tilt = 38.0 + rng.uniform(-4, 4) if v == 0 else rng.choice((38.0, 8.0, 70.0, 88.0))
            b.atlas("plain")
            if b.mid:
                b.beam((x, y, -0.2), (x, y, 3.2), 0.16, IRON if v == 0 else RUST, 3)
            b.atlas("mirror" if v == 0 else "mirror_broken")
            b.box((x, y + 0.2, 3.4 if tilt < 80 else 2.4), (3.4, 2.5, 0.07), ATLAS_W, (tilt, 0, rng.uniform(-3, 3) if v == 0 else rng.uniform(-25, 25)))
    b.atlas("plain")


def scaffold(b: KitMesh, v: int):
    """Construction scaffold: v=0 free-standing tower 6 x 6 x 20 m, v=1 facade scaffold 20 m long (along X), 16 m high."""
    if v == 0:
        _scaffold_tower(b, 0, 0, 3.0, 20.0)
        if b.fine:
            ladder(b, (0, -3.1, 0), 20.0, 180, rungs=14)
        return
    for x in (-8.0, -3.0, 2.0, 7.0):
        _scaffold_tower(b, x + 0.5, 0, 2.5 if b.mid else 2.5, 16.0)
    if b.fine:
        b.box((0, 1.6, 9.0), (10.0, 0.02, 5.0), GREEN_D)


def tower_crane(b: KitMesh, v: int):
    """Hammerhead tower crane: 54 m mast, 48 m jib toward +Y, counter-jib with ballast."""
    b.box((0, 0, 0.5), (4.0, 4.0, 0.7), CONCRETE)
    lattice(b, (0, 0, 1.0), (0, 0, 53.0), 2.4, 2.4, YELLOW, 12)
    b.box((0, 0, 53.8), (1.6, 1.6, 0.8), YELLOW)
    lattice(b, (0, 1.5, 55.2), (0, 49.0, 55.2), 1.7, 1.0, YELLOW, 10)
    lattice(b, (0, -1.5, 55.2), (0, -17.0, 55.2), 1.7, 1.5, YELLOW, 4)
    b.box((0, -14.5, 54.0), (1.6, 2.6, 1.6), CONCRETE_D)
    b.beam((0, 0, 54.6), (0, 0, 64.0), 0.3, YELLOW, 4)
    b.beam((0, 0, 64.0), (0, 34.0, 56.0), 0.1, IRON, 3)
    b.beam((0, 0, 64.0), (0, -16.0, 56.0), 0.1, IRON, 3)
    b.box((1.9, 1.2, 52.6), (1.0, 1.2, 1.1), WHITE)
    if b.mid:
        b.box((1.9, 2.42, 52.8), (0.8, 0.04, 0.6), GLASS, alpha=MAT_GLASS)
        b.box((0, 30.0, 54.0), (0.9, 1.2, 0.4), IRON)
        b.beam((0, 30.0, 53.8), (0, 30.0, 24.0), 0.05, IRON, 3)
        b.box((0, 30.0, 23.4), (0.4, 0.4, 0.6), RED)
    if b.fine:
        ladder(b, (0, -1.3, 1.2), 51.0, 180, rungs=30)
        b.box((0, 49.3, 55.2), (0.2, 0.1, 0.2), RED)


KINDS = (
    ("helios_emitter", helios_emitter, 3, 1, "l", "a"),
    ("capacitor_hall", capacitor_hall, 2, 1, "l", "m"),
    ("mirror_field", mirror_field, 2, 0, "m", "a"),
    ("scaffold", scaffold, 2, 1, "m", "m"),
    ("tower_crane", tower_crane, 1, 1, "l", "m"),
)
