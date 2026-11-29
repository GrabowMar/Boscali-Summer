"""Forest clumps built like the game's own (TreeClump1): each tree three vertical cards in a small triangular prism,
facing out, all showing one photo cutout of the species (KitTextures/tree_<species>.png, alpha-tested at the game
tree shader's 0.75). Single LOD; the game's TreeRenderer draws one clump per forest position."""

import math
import random

from .builder import KitMesh

# species: (trees in a clump, clump radius m, tree height m min-max, plant height and width as shares of the square
# card texture: cutout.py stands the plant on the bottom edge and centres it)
SPECIES = {
    "tree_jungle": (9, 14.0, (16.0, 28.0), 0.962, 0.632),
    "tree_pine": (6, 12.0, (11.0, 17.0), 0.961, 0.926),
    "tree_conifer": (11, 13.0, (13.0, 24.0), 0.961, 0.555),
    "tree_conifer_snow": (11, 13.0, (13.0, 24.0), 0.961, 0.555),
    "tree_palm": (3, 6.0, (9.0, 15.0), 0.962, 0.617),
    "tree_date_palm": (3, 6.0, (7.0, 12.0), 0.962, 0.823),
    "tree_acacia": (1, 0.0, (5.0, 8.0), 0.508, 0.961),
    "tree_olive": (3, 7.0, (5.0, 8.0), 0.961, 0.932),
    "tree_cypress": (3, 5.0, (10.0, 16.0), 0.962, 0.168),
    "tree_mangrove": (5, 8.0, (5.0, 9.0), 0.951, 0.962),
    "tree_scrub": (5, 5.0, (1.0, 2.2), 0.537, 0.962),
}
INSET = 0.17   # card offset from the trunk, as a share of its width: the game's clump has its cards cross


def _cards(b: KitMesh, name: str, seed: int):
    trees, radius, heights, hfrac, wfrac = SPECIES[name]
    rng = random.Random(seed)
    placed = []
    for n in range(trees):
        for _ in range(12):   # a few tries for room between trunks
            a, d = rng.uniform(0, math.tau), (0.0 if n == 0 else radius * math.sqrt(rng.uniform(0.15, 1.0)))
            x, y = math.cos(a) * d, math.sin(a) * d
            if all(math.hypot(x - px, y - py) > radius * 0.3 for px, py in placed):
                break
        placed.append((x, y))
        h = rng.uniform(*heights)
        width = h * wfrac / hfrac
        u0, u1 = 0.5 - wfrac / 2, 0.5 + wfrac / 2
        sink = 0.4 + 0.02 * h
        phase = rng.uniform(0, math.tau)
        for k in range(3):
            t = phase + k * math.tau / 3
            nx, ny = math.cos(t), math.sin(t)      # the card faces out along (nx, ny)
            rx, ry = -ny, nx                       # its right, seen from outside
            cx, cy = x + nx * width * INSET, y + ny * width * INSET
            hw = width / 2
            pts = [(cx - rx * hw, cy - ry * hw, -sink), (cx + rx * hw, cy + ry * hw, -sink),
                   (cx + rx * hw, cy + ry * hw, h - sink), (cx - rx * hw, cy - ry * hw, h - sink)]
            f = b.bm.faces.new([b.bm.verts.new(p) for p in pts])
            f.smooth = False
            for loop, uv, sway in zip(f.loops, ((u0, 0.0), (u1, 0.0), (u1, hfrac), (u0, hfrac)), (0.0, 0.0, 0.6, 0.6)):
                loop[b.uv].uv = uv
                loop[b.c] = (1.0, 1.0, 1.0, sway)   # white: the tree shader tints; sway in alpha, as the kit's clumps


def _kind(name, seed):
    return lambda b, v: _cards(b, name, seed + 97 * v)


KINDS = tuple((name, _kind(name, 6100 + 211 * i), 1, 0, "", "t") for i, name in enumerate(SPECIES))
