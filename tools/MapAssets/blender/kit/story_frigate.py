"""Frigate: a navy-grey escort at anchor, her burnt-out sister listing in the water, and a seized patrol boat (WP7 story kinds).

Parts breakdown (anymachine method; real-world sizes, metres, +Y bow, waterline z=0, deck about z 5.6):
  v0/v1 frigate 125 x 14 beam, draught 4.8, freeboard 5.6 amidships rising to 9 at the stem (Type-23/Halifax class)
    hull loft ......... 9 stations, flared bow, flat deck, raked transom
    5in gun + barbette . y 42, dome 3.4 m wide, barrel 7 m
    VLS farm .......... y 31, 6 x 3 m deck block with 6 hatches
    CIWS .............. one on the foredeck (y 25), one on the hangar roof
    bridge block ...... y 6..22, 11.6 x 16 x 5.6 m, tier above 9 x 9 x 2.8, glazing band, wings
    plated mast ....... on the bridge roof, 14 m tall, yardarm, air-search array, whip
    deckhouse ......... y -22..4, 9.6 x 26 x 3.6 m, two stacks 5 x 5.8 x 4.2 m, Harpoon pairs, raft canisters
    hangar ............ y -44..-28, 10.8 x 16 x 6 m, forward door
    helideck .......... y -62..-44, 12.8 x 18 m, H and edge lines
    boats ............. two 5 m RIBs on davits (v0)
  v0 tells: one RIB lost, the other hanging bow-down; scorched stack, bridge front and hull side; shell hole in the
            hangar; spent cases by the gun; drums, a tarp pile and a torn ensign aft.
  v1 burnt hulk: same hull, blackened, rolled 8 deg and 2 m low; mast sheared to a stump with girders, bridge roof
            sagged, one stack down, hangar blown open, helideck slumped, gun barrel drooping, hull gash.
  v2 patrol boat 40 x 7 beam, draught 1.6: hull loft, wheelhouse 5.2 x 8 x 2.6 m, 8 m mast and radar, 30 mm gun
            forward, RIB aft. Seized smuggler: bullet pocks, tarped cargo, drums, life ring, red stripe.
"""

import math
import random

import bmesh
from mathutils import Matrix

from .builder import KitMesh
from .industrial import _hull_loft
from .palette import *  # noqa: F401,F403

# (y, half_beam, deck_z, keel_z): see _hull_loft
FRIGATE_ST = [(-62.0, 5.5, 5.0, -1.5), (-52.0, 6.6, 5.2, -4.0), (-30.0, 7.0, 5.4, -4.8), (0.0, 7.0, 5.6, -4.8),
              (25.0, 6.8, 6.0, -4.6), (42.0, 6.0, 6.6, -4.2), (52.0, 4.6, 7.4, -3.4), (58.0, 2.8, 8.2, -2.2),
              (62.5, 0.3, 9.0, -0.5)]
PATROL_ST = [(-19.0, 3.0, 2.2, -0.9), (-14.0, 3.5, 2.3, -1.6), (0.0, 3.6, 2.4, -1.6), (10.0, 3.3, 2.7, -1.5),
             (16.0, 2.2, 3.0, -1.0), (20.5, 0.2, 3.4, -0.3)]


def _lerp(st, y, i):
    for a, c in zip(st, st[1:]):
        if a[0] <= y <= c[0]:
            return a[i] + (c[i] - a[i]) * (y - a[0]) / (c[0] - a[0])
    return st[0][i] if y < st[0][0] else st[-1][i]


def _dz(st, y):
    """Deck height at y."""
    return _lerp(st, y, 2)


def _hx(st, y, z):
    """Hull half-width at (y, z), matching the loft's flare, to pin details onto the plating."""
    beam, top, keel = _lerp(st, y, 1), _lerp(st, y, 2), _lerp(st, y, 3)
    bil = keel + (top - keel) * 0.28
    return beam * (1.0 - 0.15 * min(1.0, max(0.0, (top - z) / (top - bil))))


def _hull(b, st, hull_c, deck_c):
    n = len(st)
    keep = range(n) if b.mid else [i for i in range(n) if i % 2 == 0 or i == n - 1]
    _hull_loft(b, [st[i] for i in keep], hull_c, RUST_D, deck_c)


def _rails(b, st, h, inset=0.15):
    for a, c in zip(st, st[1:]):
        for s in (-1, 1):
            b.beam((s * (a[1] - inset), a[0], a[2] + h), (s * (c[1] - inset), c[0], c[2] + h), 0.04, IRON, 3)


def _frigate(b: KitMesh, rng, burnt):
    st = FRIGATE_ST
    hull_c, sup_c, deck_c = (DARK, BLACK, RUST_D) if burnt else (HULL, STEEL, HULL_D)

    def tone(col, k):  # the hulk is a patchwork of char and rust
        return (BLACK, DARK, RUST_D)[k % 3] if burnt else col

    glass = BLACK if burnt else GLASS
    gal = None if burnt else MAT_GLASS
    _hull(b, st, hull_c, deck_c)

    # foredeck: 5in gun on its barbette, VLS farm, CIWS
    z = _dz(st, 42)
    b.cyl((0, 42, z - 0.1), 2.0, 1.2, tone(sup_c, 0), 8)
    b.ball((0, 42, z + 1.1), 1.7, tone(sup_c, 1), 8, scale=(1, 1.35, 0.8), dome=True)
    if burnt:
        b.beam((0, 43.2, z + 1.6), (0, 47.0, z + 4.4), 0.22, GUNMETAL, 4)  # barrel drooped by the fire
    else:
        b.beam((0, 43.2, z + 1.6), (0, 50.0, z + 1.9), 0.22, GUNMETAL, 4)
    zv = _dz(st, 31)
    b.box((0, 31, zv + 0.15), (3.0, 3.8, 0.15), GUNMETAL)
    z = _dz(st, 25)
    b.cyl((0, 25, z - 0.1), 0.9, 1.4, tone(sup_c, 2), 6)
    b.ball((0, 25, z + 1.3), 1.0, tone(WHITE, 0) if burnt else PANEL, 8, dome=True)
    if b.mid:
        b.beam((0, 25.5, z + 1.5), (0, 27.8, z + 1.5), 0.12, GUNMETAL, 3)
        b.cyl((0, 48, _dz(st, 48) - 0.05), 0.5, 0.8, IRON, 6)  # windlass

    # bridge block, tier, roof
    b.box((0, 14, 8.4), (5.8, 8.0, 2.8), tone(sup_c, 1), taper=(0.88, 0.9), bevel=0.2)
    if burnt:
        b.box((0, 15.5, 12.4), (4.5, 4.4, 1.2), BLACK)
        b.box((1.0, 15.5, 13.9), (3.6, 4.2, 0.1), DARK, rot=(5, 7, 0))  # roof sagged into the burnt tier
    else:
        b.box((0, 15.5, 12.6), (4.5, 4.4, 1.4), sup_c, bevel=0.15)
        b.box((0, 15.5, 14.1), (4.7, 4.6, 0.1), PANEL_D)
    if b.mid:
        b.box((0, 19.95, 12.9), (4.2, 0.04, 0.55), glass, alpha=gal)
        for s in (-1, 1):
            b.box((s * 4.52, 15.5, 12.9), (0.04, 3.0, 0.5), glass, alpha=gal)
            b.box((s * 5.4, 15.5, 12.4), (1.0, 2.2, 0.12), tone(PANEL_D, 2))  # bridge wings

    # mast
    if burnt:
        b.box((0, 12, 16.1), (1.3, 1.9, 2.0), BLACK, taper=0.85)
        b.beam((0.5, 12, 18.0), (2.5, 12.8, 21.5), 0.15, DARK, 4)  # sheared girders
        if b.mid:
            b.beam((-0.6, 11.5, 18.0), (-3.0, 11.5, 20.2), 0.12, RUST_D, 4)
    else:
        b.box((0, 12, 21.1), (1.3, 1.9, 7.0), STEEL_L, taper=0.55)
        b.ball((0, 16.8, 14.5), 0.9, STEEL_L, 8, dome=True)
        if b.mid:
            b.beam((-4.2, 12, 23.5), (4.2, 12, 23.5), 0.12, IRON, 4)
            b.box((0, 12.6, 28.7), (1.8, 0.12, 0.7), STEEL)  # air-search array
            b.beam((0, 12, 28.1), (0, 12, 35.0), 0.07, IRON, 3)

    # deckhouse, stacks
    b.box((0, -9, 7.4), (4.8, 13.0, 1.8), tone(sup_c, 0), taper=0.95, bevel=0.15)
    for k, y in enumerate((-3.0, -15.0)):
        if burnt and k == 1:
            b.box((0, y, 9.9), (2.5, 2.9, 0.7), BLACK)
            b.box((2.6, y, 10.0), (1.2, 2.6, 1.0), BLACK, rot=(0, -35, 10))  # the stack lies across the deck
            continue
        b.box((0, y, 11.3), (2.5, 2.9, 2.1), tone(PANEL_D, k), taper=(0.72, 0.7))
        b.box((0, y, 13.5), (1.75, 2.0, 0.1), GUNMETAL)
    if b.mid:
        for s in (-1, 1):
            b.cyl((s * 3.2, -10, 9.6), 0.4, 2.0, ORANGE, 6, rot=(-90, 0, 0))  # raft canisters
        for k, s in enumerate((-1, 1)):
            rot = (-20, 0, 0) if not (burnt and k) else (-5, 0, 35)
            b.box((s * 1.4, -9, 10.0), (0.45, 1.9, 0.45), tone(OLIVE, k), rot=rot)  # Harpoon pairs

    # hangar
    zh = _dz(st, -36)
    if burnt:
        for s in (-1, 1):
            b.box((s * 5.0, -36, zh + 3.0), (0.4, 8.0, 3.0), BLACK if s < 0 else DARK)
        b.box((0, -43.6, zh + 3.0), (5.4, 0.4, 3.0), DARK)
        b.box((1.0, -36, zh + 2.7), (5.0, 7.0, 0.15), BLACK, rot=(0, -15, 5))  # roof fallen in
    else:
        b.box((0, -36, zh + 3.0), (5.4, 8.0, 3.0), sup_c, taper=0.97, bevel=0.15)
        b.box((0, -27.95, zh + 2.15), (3.6, 0.1, 2.3), GUNMETAL)  # hangar door
        b.cyl((0, -30, zh + 6.0), 0.9, 1.0, sup_c, 6)
        b.ball((0, -30, zh + 7.0), 1.0, PANEL, 8, dome=True)

    # helideck
    if burnt:
        b.box((0, -53, 5.1), (6.4, 9.0, 0.15), RUST_D, rot=(-6, 0, 0))  # slumped
        b.box((0.5, -53, 5.5), (2.6, 2.6, 0.02), BLACK)
    else:
        b.box((0, -53, 5.45), (6.4, 9.0, 0.15), deck_c)
        if b.mid:
            for s in (-1, 1):
                b.box((s * 1.4, -53, 5.64), (0.35, 2.6, 0.015), WHITE, alpha=MAT_METAL)
                b.box((s * 5.9, -53, 5.64), (0.1, 8.5, 0.015), YELLOW)
            b.box((0, -53, 5.64), (1.4, 0.35, 0.015), WHITE, alpha=MAT_METAL)
            for s in (-1, 1):
                b.beam((s * 5.0, -60, 3.0), (s * 6.2, -60, 5.4), 0.15, IRON, 3)
    if b.mid:
        _rails(b, st, 1.0)

    # boats: the starboard RIB hangs bow-down from a davit, the port one is gone
    if not burnt:
        b.cyl((5.9, -14, 7.7), 0.8, 5.0, ORANGE, 8, rot=(-120, 0, 0))
        if b.mid:
            for s in (-1, 1):
                b.beam((s * 4.8, -11, 9.0), (s * 5.9, -11, 8.5), 0.1, IRON, 3)

    if b.fine:
        _frigate_story(b, rng, st, burnt)
    if burnt:  # roll and sink
        v = b.bm.verts[:]
        bmesh.ops.rotate(b.bm, cent=(0, 0, 0), matrix=Matrix.Rotation(math.radians(8), 3, 'Y'), verts=v)
        bmesh.ops.translate(b.bm, vec=(0, 0, -2.0), verts=v)


def _frigate_story(b, rng, st, burnt):
    """LOD0 only: the small tell-tale details."""
    zh = _dz(st, -36)
    if burnt:
        x0 = _hx(st, -5, 0.8)
        b.box((x0, -5, 0.6), (0.12, 3.5, 1.1), BLACK)  # shell breach at the waterline
        b.box((-_hx(st, 18, 3.0), 18, 3.0), (0.06, 6.0, 1.6), BLACK)
        for s, y in ((1, 30), (-1, 8), (1, -28), (-1, -40)):  # fire-blistered rust patches on the plating
            b.box((s * (_hx(st, y, 3.5) + 0.04), y, 3.5), (0.05, 3.0, 1.4), RUST)
        for k in range(6):  # twisted girders and cable ends standing out of the wreck
            x, y = rng.uniform(-3.5, 3.5), rng.uniform(-24, 6)
            b.beam((x, y, 9.2), (x + rng.uniform(-1.2, 1.2), y + rng.uniform(-1, 1), 9.2 + rng.uniform(1.5, 3.2)), 0.07, RUST_D if k % 2 else DARK, 3)
        for k in range(4):  # blown vent hatches and soot trails up the bridge
            b.box((rng.uniform(-3.5, 3.5), 19.93, 11.5 + k * 0.6), (rng.uniform(0.3, 0.9), 0.03, 0.2), BLACK)
        b.box((-6.0, -22, 5.9), (0.9, 1.3, 0.35), RUST, rot=(0, 0, 30))  # a drum burst open
        b.cyl((4.5, -26, 5.4), 0.3, 0.9, RUST, 6, rot=(90, 12, 0))
        b.box((2.4, -43.0, zh + 0.5), (0.7, 0.3, 0.5), BLACK)  # what is left of the helicopter
        b.cyl((-4, 36, 6.6), 0.4, 1.8, ORANGE, 6, rot=(0, 90, 0))  # the lone raft canister
        return
    for s in (-1, 1):  # hull number
        for k, dy in enumerate((-1.2, 1.2)):
            b.box((s * (_hx(st, 34, 3.2) + 0.04), 34 + dy, 3.2), (0.05, 0.9 if k else 0.5, 0.55), WHITE, alpha=MAT_METAL)
    b.box((-_hx(st, -5, 3.5) - 0.03, -5, 3.5), (0.04, 3.5, 1.6), BLACK)  # scorch down the port side
    b.box((-_hx(st, -34, 3.0) - 0.04, -34, 3.0), (0.1, 1.0, 0.7), BLACK)  # shell hole in the hangar
    b.beam((-_hx(st, -34, 3.0) - 0.1, -34.8, 3.9), (-_hx(st, -34, 3.0) - 1.1, -34.2, 5.0), 0.08, RUST_D, 3)  # torn plate
    b.box((0, -3.0, 13.6), (1.5, 1.8, 0.03), BLACK)  # scorched stack cap
    b.box((0, 19.93, 13.5), (3.5, 0.03, 0.18), BLACK)
    z = _dz(st, 36)
    for k in range(5):  # spent cases and an ammo crate by the gun
        b.box((1.2 + 0.35 * k, 38.5 + 0.4 * (k % 2), z + 0.05), (0.09, 0.09, 0.05), YELLOW)
    b.box((2.4, 41.0, z + 0.25), (0.5, 0.35, 0.25), OLIVE_D)
    for k, (x, y) in enumerate(((-3.0, -24.0), (-2.2, -25.5), (3.4, -25.0), (3.8, -23.0))):  # drums, one tipped
        b.cyl((x, y, 5.4), 0.3, 0.9, (RUST, OLIVE, RUST_D, OLIVE)[k], 6, rot=(90, 0, 0) if k == 3 else (0, 0, 0))
    b.box((-3.0, -57.0, 5.8), (1.2, 1.5, 0.35), OLIVE_D, rot=(0, 0, 18))  # tarp pile
    b.beam((0, -60, 5.8), (0, -60, 10.5), 0.05, IRON, 3)  # ensign pole and what is left of the flag
    b.box((0.02, -60.1, 9.8), (0.02, 0.8, 0.4), RED_D, rot=(8, 0, 0))
    b.beam((-5.9, -11, 8.5), (-5.9, -11, 6.3), 0.03, IRON, 3)  # cut falls under the empty davit


def _patrol(b: KitMesh, rng):
    st = PATROL_ST
    _hull(b, st, HULL, PANEL_D)
    b.box((0, 2, 3.7), (2.6, 4.0, 1.3), WHITE, taper=(0.9, 0.85), alpha=MAT_METAL)
    b.box((0, 2, 5.05), (2.5, 3.9, 0.08), PANEL_D)
    b.box((0, -6.5, 3.3), (1.3, 1.5, 0.9), PANEL, taper=0.8)  # funnel
    b.cyl((0, 13, 2.8), 0.5, 0.5, HULL_D, 6)
    b.ball((0, 13, 3.3), 0.6, PANEL, 8, dome=True)
    if b.mid:
        b.beam((0, 13.4, 3.7), (0, 16.4, 3.8), 0.07, GUNMETAL, 3)  # 30 mm gun
        b.box((0, 5.95, 4.0), (2.2, 0.04, 0.4), GLASS, alpha=MAT_GLASS)
        b.beam((0, 0, 5.1), (0, 0, 10.0), 0.12, IRON, 4)  # mast, yard and radar
        b.box((0, 0.4, 10.3), (0.9, 0.1, 0.3), STEEL)
        b.beam((-1.6, 0, 8.0), (1.6, 0, 8.0), 0.06, IRON, 3)
        b.cyl((0, -14, 2.4), 0.55, 3.4, ORANGE, 8, rot=(-90, 0, 0))  # RIB on the stern
        _rails(b, st, 0.9)
        for s in (-1, 1):  # red stripe at the bow
            b.box((s * (_hx(st, 8, 1.6) + 0.03), 8, 1.6), (0.04, 4.0, 0.25), RED)
    if b.fine:  # a seized smuggler: bullet pocks, tarped cargo, drums, life ring
        for k in range(7):
            b.box((rng.uniform(-2.3, 2.3), 5.97, rng.uniform(3.4, 4.2)), (0.05, 0.02, 0.05), BLACK)
        b.box((1.0, -10.0, 2.6), (1.3, 1.6, 0.5), OLIVE_D, rot=(0, 0, 12))
        b.box((-1.4, -9.0, 2.5), (0.9, 1.1, 0.4), TIMBER)
        for k, (x, y) in enumerate(((-2.2, -4.5), (-2.0, -3.7), (2.3, -4.0))):
            b.cyl((x, y, 2.4), 0.28, 0.85, (RUST, OLIVE, RUST_D)[k], 6)
        b.annulus((2.55, 3.0, 3.9), 0.2, 0.42, 0.1, ORANGE, 8)
        b.box((0, 1.0, 5.3), (0.5, 0.35, 0.2), BLACK)  # searchlight, shot out


def frigate(b: KitMesh, v: int):
    """125 m frigate: v=0 navy grey at anchor, v=1 burnt listing hulk, v=2 40 m patrol boat."""
    rng = random.Random(7000 + v)
    if v == 2:
        _patrol(b, rng)
    else:
        _frigate(b, rng, v == 1)


KINDS = (
    ("frigate", frigate, 3, 1, "l", "m"),
)
