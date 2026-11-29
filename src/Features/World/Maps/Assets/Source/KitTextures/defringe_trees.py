"""Removes the light photo matte from the forest card cutouts (tree_<species>.png): pixels near the edge are darkened to
the local leaf colour, transparent ones take it, alpha unchanged. Without it the edge pixels the 0.75 alpha cut keeps, and
the transparent ones bilinear filtering and mipmaps blend in, draw a white rim around every tree. Idempotent.

  python defringe_trees.py
"""

from pathlib import Path

import numpy as np
from PIL import Image
from scipy.ndimage import distance_transform_edt, gaussian_filter

HERE = Path(__file__).resolve().parent


CORE = 3   # px inside the opaque area: the matte reaches about 2 px into it
SIGMA = 4.0   # px, the reach of the local leaf colour
SNOWY = {"tree_conifer_snow"}   # their light edges are snow: only the transparent pixels are recoloured


def defringe(rgba: np.ndarray, darken: bool = True) -> np.ndarray:
    core = distance_transform_edt(rgba[..., 3] == 255) >= CORE
    if not core.any():
        return rgba
    # Local leaf colour: a blurred average of the core (one stray light core pixel must not paint a whole branch tip),
    # carried out to the rest of the card from the nearest pixel that has one.
    rgb = rgba[..., :3].astype(np.float32)
    weight = gaussian_filter(core.astype(np.float32), SIGMA)
    leaf = np.stack([gaussian_filter(rgb[..., c] * core, SIGMA) for c in range(3)], -1) / np.maximum(weight, 1e-6)[..., None]
    _, (rows, cols) = distance_transform_edt(weight < 1e-3, return_indices=True)
    leaf = leaf[rows, cols]
    out = rgba.copy()
    # Near the edge only darken towards the leaf colour (the matte is light; darker needle detail stays); past it, leaf.
    near = ~core & (rgba[..., 3] > 0) & darken
    out[near, :3] = np.minimum(rgb[near], leaf[near]).round().astype(np.uint8)
    out[rgba[..., 3] == 0, :3] = leaf[rgba[..., 3] == 0].round().astype(np.uint8)
    return out


def main():
    for path in sorted(HERE.glob("tree_*.png")):
        if path.stem.endswith("_n"):
            continue
        rgba = np.asarray(Image.open(path).convert("RGBA"))
        snow = path.stem in SNOWY
        out = defringe(rgba, darken=not snow)
        a = out[..., 3]
        depth = distance_transform_edt(a == 255)
        edge, behind = (a >= 191) & (a < 255), (depth >= CORE) & (depth < 2 * CORE)   # kept by the cut / leaves just inside
        before, after, leaves = (float(x[m][:, :3].mean()) for x, m in ((rgba, edge), (out, edge), (out, behind)))
        assert (a == rgba[..., 3]).all() and (snow or after <= leaves + 15), path.name   # no light rim left
        Image.fromarray(out, "RGBA").save(path, optimize=True)
        print(path.name, "edge", round(before), "->", round(after), "leaves", round(leaves))


if __name__ == "__main__":
    main()
