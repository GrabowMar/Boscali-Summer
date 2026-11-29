"""Cells of the kit atlas (kit_atlas_b.png, 8 x 8 grid of 256 px): name -> (col, row, w, h), row 0 at the top.

The table lives in src/Features/World/Maps/Assets/Source/KitTextures/atlas_prompts.json, which the packer
(make_kit_textures.py) reads too, so the builder and the texture cannot disagree.
"""

import json
from pathlib import Path

GRID = 8
_PROMPTS = Path(__file__).resolve().parents[4] / "src/Features/World/Maps/Assets/Source/KitTextures/atlas_prompts.json"
CELLS = {name: tuple(e["cell"]) for name, e in json.loads(_PROMPTS.read_text(encoding="utf-8"))["cells"].items()}
assert "plain" in CELLS and all(c + w <= GRID and r + h <= GRID for c, r, w, h in CELLS.values())
