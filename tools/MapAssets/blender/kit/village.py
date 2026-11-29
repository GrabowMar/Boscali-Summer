"""Civilian village, outpost, checkpoint, clutter, and wreckage kinds (17 kinds, 34 shapes)."""

import math
import random

from .builder import KitMesh, door, ladder, pipe_run, railing, rubble, vent, window
from .palette import (
    BLACK,
    BLUE,
    CONCRETE,
    CONCRETE_D,
    DARK,
    GLASS,
    HULL,
    HULL_D,
    IRON,
    LAMP_GLOW,
    MAT_CONCRETE,
    MAT_GABION,
    MAT_GLASS,
    MAT_METAL,
    NAVY_BLUE,
    OLIVE,
    ORANGE,
    PANEL,
    PANEL_D,
    PLASTER,
    RED,
    RUST,
    RUST_D,
    SANDBAG,
    SANDSTONE,
    SAND_D,
    SLATE,
    STEEL,
    STONE,
    TILE,
    WHITE,
    WOOD,
    YELLOW,
    mul_rgb,
)


def house(b: KitMesh, v: int):
    """Clean civilian homes (no military decals): v=0 rural 1-storey, v=1 village 2-storey, v=2 shelled ruin."""
    if v == 0:
        b.box((0, 0, 1.8), (5.0, 4.0, 2.2), PLASTER, bevel=0.06, alpha=MAT_CONCRETE)
        b.gable_roof((0, 0, 4.0), (5.0, 4.0, 1.9), TILE, ridge_axis='x', overhang=0.45)
        b.box((2.4, -1.0, 5.7), (0.48, 0.48, 1.4), CONCRETE_D, alpha=MAT_CONCRETE)
        if b.mid:
            door(b, (0, 4.02, 1.3), 1.2, 2.3, 0)
            for x in (-2.9, 2.9):
                window(b, (x, 4.02, 2.1), 1.3, 1.2, 0)
            b.box((0, 5.0, 0.05), (2.0, 1.1, 0.35), CONCRETE_D, alpha=MAT_CONCRETE)
        if b.fine:
            for side in (-1, 1):
                window(b, (side * 5.02, -1.0, 2.1), 1.3, 1.1, 90 if side > 0 else -90)
        return

    if v == 1:
        b.box((0, 0, 3.4), (4.5, 3.5, 3.8), WHITE, bevel=0.06, alpha=MAT_CONCRETE)
        b.hip_roof((0, 0, 7.2), (4.5, 3.5, 1.8), SLATE, overhang=0.45)
        if b.mid:
            door(b, (0, 3.52, 1.4), 1.3, 2.5, 0)
            for z in (2.2, 5.0):
                for x in (-2.4, 2.4):
                    window(b, (x, 3.52, z), 1.2, 1.1, 0)
            b.box((2.0, 3.85, 3.0), (0.9, 0.45, 0.25), IRON)
            b.beam((1.4, 3.5, 2.2), (1.4, 4.1, 2.85), 0.05, IRON, 3)
            b.beam((2.6, 3.5, 2.2), (2.6, 4.1, 2.85), 0.05, IRON, 3)
        if b.fine:
            b.box((-4.5, 4.3, 0.05), (1.0, 0.7, 0.35), CONCRETE_D, alpha=MAT_CONCRETE)
        return

    b.box((0, 0, 1.6), (4.8, 3.8, 2.0), CONCRETE, alpha=MAT_CONCRETE)
    b.box((0, 0, 3.9), (4.6, 3.6, 0.6), TILE, taper=(0.1, 1.0))
    if b.mid:
        for x in (-3.0, 0.0, 3.0):
            b.box((x, 3.82, 1.8), (0.9, 0.08, 0.9), BLACK)
        b.box((1.5, 0.0, 3.2), (1.6, 2.5, 0.8), TILE, (0, 18, 0))
        b.box((-2.0, 3.8, 0.9), (1.2, 0.1, 1.0), WOOD)
    if b.fine:
        rubble(b, (0, 5.0, 0.2), 3.0, 71, 4)


def shop(b: KitMesh, v: int):
    """v=0 corner shop with striped awning & parapet; v=1 roadside cafe kiosk."""
    if v == 0:
        b.box((0, 0, 2.0), (4.0, 3.0, 2.4), PLASTER, alpha=MAT_CONCRETE)
        b.box((0, 0, 4.6), (4.2, 3.2, 0.35), PANEL_D)
        b.box((0, 3.04, 3.4), (4.0, 0.1, 0.5), RED)
        if b.mid:
            for x in (-2.2, 0.0, 2.2):
                window(b, (x, 3.02, 2.1), 1.4, 1.4, 0)
            door(b, (4.02, -1.0, 1.2), 1.0, 2.2, 90)
            b.box((0, 4.2, 2.95), (4.2, 1.2, 0.1), RED, (-10, 0, 0))
            b.box((0, 4.2, 3.08), (4.0, 1.15, 0.05), WHITE, (-10, 0, 0))
            for sx in (-3.8, 3.8):
                b.beam((sx, 3.0, 3.8), (sx, 5.2, 2.75), 0.04, IRON, 3)
        if b.fine:
            for x in (-1.2, 0.8):
                b.box((x, 4.5, 0.6), (0.6, 0.6, 0.55), WOOD)
        return

    b.box((0, 0, 1.4), (2.6, 2.2, 1.8), PANEL)
    b.box((0, 0, 3.3), (3.0, 2.6, 0.22), RED)
    b.box((0, 2.22, 2.1), (2.2, 0.08, 0.5), GLASS, alpha=MAT_GLASS)
    if b.mid:
        door(b, (0, -2.22, 1.1), 1.0, 2.0, 180)
        b.box((0, 3.0, 2.2), (2.6, 0.8, 0.1), PANEL_D)
    if b.fine:
        for x in (-1.4, 1.4):
            b.cyl((x, 2.7, 0), 0.22, 1.0, IRON, 6)
            b.cyl((x, 2.7, 1.0), 0.42, 0.08, WOOD, 8)


def barn(b: KitMesh, v: int):
    """v=0 timber farm barn with lean-to; v=1 open timber hay shed with bales."""
    if v == 0:
        b.box((0, 0, 2.3), (6.0, 4.0, 2.7), WOOD)
        b.gable_roof((0, 0, 5.0), (6.0, 4.0, 2.2), TILE, ridge_axis='x', overhang=0.4)
        b.box((-4.0, 2.0, 1.3), (2.0, 3.0, 1.5), WOOD)
        b.box((-4.0, 2.0, 3.1), (2.4, 3.4, 0.25), TILE, (-12, 0, 0))
        if b.mid:
            door(b, (0, 4.02, 1.8), 2.6, 3.4, 0, frame_col=WOOD)
            b.box((0, 4.02, 5.2), (1.2, 0.08, 1.0), PANEL_D)
        if b.fine:
            for x in (-3.5, 3.5):
                window(b, (x, 4.02, 2.2), 1.1, 0.9, 0, frame_col=WOOD, sill=False)
            for x in (-2.0, 0.0, 2.0):
                b.box((x, -4.5, 0.7), (0.6, 0.8, 0.6), SAND_D)
        return

    for x in (-4.5, 4.5):
        for y in (-2.5, 2.5):
            b.beam((x, y, -0.3), (x, y, 4.4), 0.18, WOOD, 4)
    b.box((0, 0, 4.4), (5.2, 3.2, 0.28), TILE, (-8, 0, 0))
    if b.mid:
        for x in (-3.0, 0.0, 3.0):
            b.box((x, 0, 0.6), (0.85, 1.2, 0.6), SAND_D)
    if b.fine:
        b.box((0, -2.7, 1.2), (5.0, 0.3, 0.3), WOOD)


def shed(b: KitMesh, v: int):
    """Corrugated metal workshop shed with sloped roof and workbench."""
    b.box((0, 0, 1.2), (2.2, 1.6, 1.6), PANEL)
    b.box((0, 0, 3.0), (2.4, 1.8, 0.18), PANEL_D, (-8, 0, 0))
    if b.mid:
        door(b, (0, 1.62, 1.1), 0.9, 2.0, 0)
    if b.fine:
        window(b, (-2.22, 0, 1.7), 0.9, 0.7, -90, sill=False)
        b.box((1.2, 1.9, 1.0), (0.8, 0.45, 0.12), WOOD)
        for lx in (0.6, 1.8):
            b.beam((lx, 2.2, 0.0), (lx, 2.2, 0.95), 0.05, WOOD, 3)


def hut(b: KitMesh, v: int):
    """3 regional huts: v=0 desert mudbrick ghurfa, v=1 corrugated Nissen hut, v=2 red Nordic arctic cabin."""
    if v == 0:
        b.box((0, 0, 1.6), (3.6, 2.8, 1.9), SANDSTONE, alpha=MAT_CONCRETE)
        b.box((0, 0, 3.65), (3.8, 3.0, 0.25), SAND_D, alpha=MAT_CONCRETE)
        if b.mid:
            door(b, (0, 2.82, 1.1), 1.0, 2.0, 0, frame_col=WOOD)
            window(b, (-1.8, 2.82, 1.8), 0.8, 0.8, 0, frame_col=WOOD, sill=False)
        return
    if v == 1:
        b.box((0, 0, 1.3), (3.8, 2.6, 1.6), OLIVE, bevel=0.35)
        b.box((0, 0, 2.8), (3.9, 2.7, 0.25), PANEL_D)
        if b.mid:
            door(b, (0, 2.62, 1.1), 1.0, 1.9, 0)
            vent(b, (3.82, 0, 1.6), (0.18, 1.0, 0.6), yaw=90, louvres=3)
        return
    b.box((0, 0, 1.4), (3.4, 2.6, 1.7), RED, bevel=0.06)
    b.gable_roof((0, 0, 3.1), (3.5, 2.7, 1.3), SLATE, ridge_axis='x', overhang=0.35)
    b.box((-1.8, -0.8, 4.1), (0.25, 0.25, 0.9), DARK)
    if b.mid:
        door(b, (0, 2.62, 1.1), 0.95, 1.9, 0, frame_col=WHITE)
        for x in (-1.9, 1.9):
            window(b, (x, 2.62, 1.7), 0.85, 0.8, 0, frame_col=WHITE, sill=False)


def fence(b: KitMesh, v: int):
    """6m modular boundary: v=0 chain-link security fence, v=1 timber rail, v=2 precast concrete wall."""
    if v == 0:
        for x in (-2.8, 2.8):
            b.beam((x, 0, -0.2), (x, 0, 2.2), 0.07, IRON, 4)
        b.beam((-2.8, 0, 2.1), (2.8, 0, 2.1), 0.05, STEEL, 3)
        b.box((0, 0, 1.1), (2.8, 0.03, 1.0), STEEL)
        b.box((0, 0, 2.25), (2.8, 0.03, 0.05), STEEL)
        return
    if v == 1:
        for x in (-2.8, 2.8):
            b.box((x, 0, 0.8), (0.09, 0.09, 1.0), WOOD)
        for z in (0.7, 1.5):
            b.beam((-2.8, 0, z), (2.8, 0, z), 0.05, WOOD, 3)
        for x in (-1.2, 1.2):
            b.box((x, 0, 1.1), (0.08, 0.04, 0.8), WOOD)
        return
    b.box((0, 0, 0.6), (3.0, 0.18, 0.9), CONCRETE, alpha=MAT_CONCRETE)
    b.box((0, 0, 1.48), (3.1, 0.22, 0.08), CONCRETE_D, alpha=MAT_CONCRETE)


def utility_pole(b: KitMesh, v: int):
    """v=0 timber power pole with crossarm & transformer; v=1 tapered steel streetlamp."""
    if v == 0:
        b.beam((0, 0, -0.4), (0, 0, 8.0), 0.14, WOOD, 5)
        b.box((0, 0, 7.2), (1.4, 0.1, 0.1), WOOD)
        for x in (-1.2, 0.0, 1.2):
            b.cyl((x, 0, 7.25), 0.09, 0.25, GLASS, 5, alpha=MAT_GLASS)
        b.cyl((0, 0.35, 4.7), 0.32, 0.9, PANEL_D, 6)
        b.box((0, 0, 0.2), (0.28, 0.28, 0.4), CONCRETE_D, alpha=MAT_CONCRETE)
        return
    b.cyl((0, 0, -0.3), 0.14, 7.3, IRON, 6, r2=0.08)
    b.beam((0, 0, 7.0), (2.0, 0, 7.2), 0.06, IRON, 4)
    b.box((2.1, 0, 7.15), (0.35, 0.2, 0.12), PANEL_D)
    b.box((2.1, 0, 7.02), (0.3, 0.15, 0.04), LAMP_GLOW)
    b.box((0, 0, 0.2), (0.24, 0.24, 0.4), CONCRETE_D, alpha=MAT_CONCRETE)


def water_pump(b: KitMesh, v: int):
    """Rural steel lattice windpump with multi-blade rotor & tail vane."""
    for x in (-1.2, 1.2):
        for y in (-1.2, 1.2):
            b.beam((x, y, -0.2), (x * 0.5, y * 0.5, 6.0), 0.08, IRON, 3)
    b.box((0, 0, 6.1), (1.2, 1.2, 0.2), PANEL_D)
    b.cyl((0, 1.6, 6.4), 0.3, 0.8, IRON, 6, rot=(90, 0, 0))
    b.cyl((0, 2.0, 6.4), 1.15, 0.08, PANEL, 10, rot=(90, 0, 0))
    if b.mid:
        for k in range(4):
            a = k * math.pi * 0.5
            b.box((0.9 * math.sin(a), 2.0, 6.4 + 0.9 * math.cos(a)), (0.58, 0.05, 0.16),
                  PANEL, (0, -math.degrees(a), 0))
    b.box((0, -2.2, 6.4), (0.1, 1.2, 0.6), PANEL_D)
    b.box((0, 0, 0.6), (0.5, 0.5, 0.7), CONCRETE_D, alpha=MAT_CONCRETE)


def market(b: KitMesh, v: int):
    """Row of 3 shaded market stalls with timber counters & produce crates."""
    for k, x in enumerate((-2.4, 0.0, 2.4)):
        for dx in (-1.0, 1.0):
            for dy in (-0.8, 0.8):
                b.beam((x + dx, dy, -0.1), (x + dx, dy, 2.2), 0.06, WOOD, 3)
        b.box((x, 0, 2.3), (1.2, 1.0, 0.1), (RED, BLUE, OLIVE)[k % 3], (0, 0, 4 * k))
        b.box((x, 0, 0.8), (1.0, 0.7, 0.08), WOOD)
    if b.mid:
        b.box((0, -1.3, 0.4), (2.0, 0.3, 0.3), RED)
    if b.fine:
        for x in (-2.4, 0.0, 2.4):
            b.box((x + 0.3, -0.5, 1.0), (0.3, 0.3, 0.25), WOOD)


def checkpoint(b: KitMesh, v: int):
    """Roadside military checkpoint: guard booth, striped boom gate, lamp posts & sandbags."""
    b.box((0, 0, 1.2), (1.4, 1.2, 1.6), PANEL, bevel=0.06)
    b.box((0, 0, 3.0), (1.6, 1.4, 0.2), PANEL_D)
    b.box((0, 1.22, 2.0), (1.0, 0.06, 0.6), GLASS, alpha=MAT_GLASS)
    b.box((1.4, 0, 0.8), (0.28, 0.28, 1.2), CONCRETE_D, alpha=MAT_CONCRETE)
    b.beam((1.4, 0, 1.8), (6.5, 0, 1.8), 0.08, YELLOW, 4)
    if b.mid:
        for x in (-1.8, 4.5):
            b.beam((x, 2.0, -0.1), (x, 2.0, 3.6), 0.08, IRON, 3)
            b.box((x, 2.0, 3.7), (0.25, 0.25, 0.15), PANEL_D)
    if b.fine:
        for x in (-2.4, 4.8):
            b.rock((x, 1.4, 0.35), 0.9, SANDBAG, 81 + int(x), (1.4, 0.9, 0.5), alpha=MAT_GABION)
        b.decal((0, 1.25, 1.3), (0.8, 0.6), (-90, 0, 0), (2, 1))


def watchtower(b: KitMesh, v: int):
    """Field military observation watchtower with caged platform, pitched roof & radio aerial."""
    for x in (-1.8, 1.8):
        for y in (-1.8, 1.8):
            b.beam((x, y, -0.3), (x * 0.7, y * 0.7, 6.5), 0.14, WOOD, 4)
    b.box((0, 0, 6.4), (2.4, 2.4, 0.2), WOOD)
    if b.mid:
        railing(b, (-2.2, -2.2, 6.5), (2.2, -2.2, 6.5), 0.9, 4)
        railing(b, (-2.2, 2.2, 6.5), (2.2, 2.2, 6.5), 0.9, 4)
    b.gable_roof((0, 0, 8.3), (2.5, 2.5, 1.1), TILE, ridge_axis='x', overhang=0.35)
    b.box((1.5, 1.2, 7.4), (0.5, 0.5, 0.6), PANEL_D)
    if b.fine:
        ladder(b, (0, -2.2, 0), 6.4, 180, rungs=8)
        b.beam((1.5, 1.2, 8.0), (1.5, 1.2, 10.6), 0.05, IRON, 3)
        b.rock((0, -3.0, 0.35), 0.8, SANDBAG, 88, (1.4, 0.9, 0.5), alpha=MAT_GABION)


def camp(b: KitMesh, v: int):
    """Field camp: v=0 twin pitched olive canvas tents, v=1 covered field kitchen."""
    if v == 0:
        for k, x in enumerate((-2.2, 2.2)):
            b.box((x, 0, 0.8), (1.6, 2.2, 1.0), OLIVE, (0, 0, 8 * k), alpha=MAT_GABION)
            b.gable_roof((x, 0, 1.8), (1.6, 2.2, 0.9), OLIVE, (0, 0, 8 * k), ridge_axis='y', overhang=0.2, alpha=MAT_GABION)
            if b.mid:
                for dy in (-2.0, 2.0):
                    b.beam((x - 1.4, dy, 0), (x, dy * 0.2, 1.9), 0.03, IRON, 3)
        b.box((0, -2.5, 0.5), (0.8, 0.8, 0.5), WOOD)
        return
    for x in (-2.4, 2.4):
        for y in (-1.6, 1.6):
            b.beam((x, y, -0.1), (x, y, 2.6), 0.08, IRON, 3)
    b.box((0, 0, 2.5), (2.8, 2.0, 0.12), PANEL_D, (-6, 0, 0))
    b.box((0, 0, 0.9), (2.2, 0.8, 0.15), WOOD)
    b.cyl((-1.2, 0, 1.0), 0.4, 0.5, IRON, 6)
    b.cyl((-0.4, 0, 1.0), 0.35, 0.4, PANEL_D, 6)
    if b.mid:
        b.box((0, 1.1, 1.6), (1.2, 0.08, 0.4), RED)


def fuel_point(b: KitMesh, v: int):
    """v=0 field fuel tank + pump dispenser; v=1 containerized diesel generator set."""
    if v == 0:
        b.cyl((0, 0, 0.2), 2.2, 2.5, WHITE, 10)
        b.cyl((0, 0, 2.7), 2.3, 0.45, PANEL, 10, r2=0.5)
        b.box((3.0, 0, 0.8), (0.8, 0.6, 0.8), PANEL_D)
        b.beam((3.0, 0, 1.6), (3.8, 0, 0.4), 0.08, IRON, 3)
        b.box((0, 2.3, 0.5), (2.6, 0.3, 0.5), CONCRETE_D, alpha=MAT_CONCRETE)
        if b.fine:
            b.decal((0, 2.05, 1.6), (0.8, 0.6), (-90, 0, 0), (3, 0))
        return
    b.box((0, 0, 0.4), (1.8, 1.2, 0.6), CONCRETE_D, alpha=MAT_CONCRETE)
    b.box((0, 0, 1.4), (1.4, 1.0, 0.9), PANEL, bevel=0.06)
    b.beam((0.8, 0, 2.0), (0.8, 0, 3.0), 0.08, IRON, 4)
    b.cyl((-2.1, 0, 0.4), 0.9, 1.2, WHITE, 8)
    b.box((2.3, 0, 0.9), (0.6, 0.6, 0.7), PANEL_D)
    if b.fine:
        b.decal((0, 1.02, 1.5), (0.7, 0.5), (-90, 0, 0), (3, 0))


def clutter(b: KitMesh, v: int):
    """Small lived-in clutter: 0 crates, 1 oil drums, 2 pallet + tyres, 3 cable reel."""
    if v == 0:
        for k, (x, y, z) in enumerate(((-0.6, 0, 0.4), (0.6, 0, 0.4), (-0.2, 0, 1.2), (0.4, 0.4, 1.8))):
            b.box((x, y, z), (0.45, 0.45, 0.45), WOOD, (0, 0, 12 * k))
        return
    if v == 1:
        for k, x in enumerate((-0.9, 0.0, 0.9)):
            b.cyl((x, 0, 0), 0.35, 1.0, (RED, BLUE, OLIVE)[k], 8 if b.fine else 6)
        b.cyl((0, 0.8, 0), 0.35, 1.0, OLIVE, 8 if b.fine else 6)
        return
    if v == 2:
        b.box((0, 0, 0.14), (1.2, 0.9, 0.14), WOOD)
        for x in (-0.5, 0.5):
            b.cyl((x, 0, 0.28), 0.36, 0.26, BLACK, 8 if b.fine else 6)
        return
    b.cyl((-0.7, 0, 0.7), 0.8, 0.15, WOOD, 8, rot=(0, 90, 0))
    b.cyl((0.7, 0, 0.7), 0.8, 0.15, WOOD, 8, rot=(0, 90, 0))
    b.beam((-0.7, 0, 0.7), (0.7, 0, 0.7), 0.25, IRON, 6)


def vehicle_wreck(b: KitMesh, v: int):
    """Burned-out vehicles: v=0 4x4 SUV/pickup wreck, v=1 6x6 military cargo truck wreck."""
    if v == 0:
        # Chassis + sloped hood + cabin shell + 4 wheels
        b.box((0, 0, 0.62), (0.95, 2.2, 0.32), RUST)
        b.box((0, 1.35, 0.95), (0.85, 0.75, 0.16), RUST_D, (-8, 0, 0))
        b.box((0, -0.3, 1.22), (0.86, 1.05, 0.38), HULL, taper=0.82)
        for x in (-0.9, 0.9):
            for y in (-1.35, 1.35):
                b.cyl((x, y, 0.36), 0.36, 0.24, BLACK, 6, rot=(0, 90, 0))
        return
    # 6x6 truck: cab, hood, cargo bed with ribs, 6 wheels
    b.box((0, 0, 0.78), (1.15, 3.6, 0.38), HULL_D)
    b.box((0, 2.5, 1.78), (1.08, 1.1, 0.88), RUST, taper=0.90)
    b.box((0, -1.35, 1.68), (1.12, 2.35, 0.88), HULL_D, (3, 0, 0))
    if b.mid:
        b.box((0, 3.05, 1.95), (0.95, 0.08, 0.4), BLACK)
    for x in (-1.1, 1.1):
        for y in (-2.7, -1.2, 2.4):
            b.cyl((x, y, 0.46), 0.46, 0.30, BLACK, 6, rot=(0, 90, 0))


def billboard(b: KitMesh, v: int):
    """Twin-post steel roadside gantry billboard."""
    for x in (-2.0, 2.0):
        b.beam((x, 0, -0.2), (x, 0, 6.0), 0.16, IRON, 4)
    b.box((0, 0, 5.0), (3.4, 0.15, 1.6), PANEL_D)
    b.box((0, 0, 5.0), (3.2, 0.06, 1.45), PANEL)
    if b.mid:
        b.box((0, 0.20, 5.0), (2.8, 0.04, 0.5), RED)
        b.box((0, 0.20, 4.2), (2.8, 0.04, 0.25), YELLOW)
        b.box((0, 0.20, 5.7), (0.8, 0.04, 0.25), WHITE)


def debris(b: KitMesh, v: int):
    """Battlefield wreckage: shattered concrete slab, twisted steel plate, bent girder & rubble (8m - 16m)."""
    b.box((0, 0, 0.7), (4.0 + v, 2.5, 0.5), CONCRETE, (12, -8 + 6 * v, 30 * v), alpha=MAT_CONCRETE)
    b.box((2.5 - v, 2.0, 1.2), (3.0, 2.0, 0.12), RUST, (25, 15, 70 + 40 * v))
    b.beam((-5.0, -2.0, 0.2), (4.0, 3.0 - v, 2.5 + v), 0.30, IRON, 4)
    if b.mid:
        b.rock((-3.0, 2.5, 0.4), 1.4, CONCRETE_D, 40 + v, (1.3, 1.0, 0.6), alpha=MAT_CONCRETE)
        b.rock((3.5, -2.5, 0.3), 1.1, CONCRETE, 44 + v, (1.2, 1.0, 0.6), alpha=MAT_CONCRETE)
        b.beam((1.0, -4.0, 0.2), (5.0 + v, -1.0, 1.2), 0.20, RUST, 3)
    if b.fine:
        for k in range(2 + v):
            b.beam((-4.0 + k * 2.4, -2.0, 0.1), (-2.5 + k * 2.4, 3.0, 1.8), 0.05, IRON, 3)


KINDS = (
    ("house", house, 3, 1, "l", "m"),
    ("shop", shop, 2, 1, "l", "m"),
    ("barn", barn, 2, 1, "l", "m"),
    ("shed", shed, 1, 1, "l", "m"),
    ("hut", hut, 3, 1, "m", "m"),
    ("fence", fence, 3, 1, "m", "m"),
    ("utility_pole", utility_pole, 2, 1, "m", "m"),
    ("water_pump", water_pump, 1, 1, "m", "m"),
    ("market", market, 1, 0, "m", "m"),
    ("checkpoint", checkpoint, 1, 1, "m", "m"),
    ("watchtower", watchtower, 1, 1, "m", "m"),
    ("camp", camp, 2, 0, "m", "m"),
    ("fuel_point", fuel_point, 2, 1, "m", "m"),
    ("clutter", clutter, 4, 0, "m", "m"),
    ("vehicle_wreck", vehicle_wreck, 2, 0, "m", "m"),
    ("billboard", billboard, 1, 0, "m", "m"),
    ("debris", debris, 3, 0, "m", "m"),
)
