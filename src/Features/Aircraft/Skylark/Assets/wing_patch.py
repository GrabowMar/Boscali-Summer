"""Builds the Skylark wing-skin patch: the two upper-wing islands of the skin atlas (bottom-left corner, 800x836 px of 4096)
without rivet rows, panel seams or the patchy per-panel tones; the chevron and walkway stay.

Inputs: a folder with the atlas maps as `nomod asset extract --type Texture2D` writes them (BS_Skylark_Skin_{b,N,AO,MS}_*.png),
and an OBJ of the spawned aircraft with uvs (SkylarkMeshDumpProbe.Dump) whose Wing_L / Wing_R triangles outline the islands
(the atlas is edge-padded, so the islands cannot be told apart by colour).
Output: SkylarkWing{Base,Normal,Ao,Mask,Ms}.png beside this script at the 2048 shipping scale; SkylarkMaterials pastes them over
the loaded atlas at runtime (the pack has no Skylark authoring source to rebake).
Run with the nomodkit venv (numpy, scipy, Pillow):  python wing_patch.py <extracted textures folder> <dump.obj>
"""
import glob
import os
import sys

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

REGION = 800, 836  # px at 4096, anchored at the atlas's bottom-left corner (u 0..0.1953, v 0..0.2041)
OUT = 400, 418  # the region at 2048


def load(folder, key):
    path = glob.glob(os.path.join(folder, f"BS_Skylark_Skin_{key}_*.png"))
    if len(path) != 1:
        sys.exit(f"need exactly one BS_Skylark_Skin_{key}_*.png in {folder}")
    img = Image.open(path[0])
    scale = img.size[0] / 4096
    w, h = round(REGION[0] * scale), round(REGION[1] * scale)
    return np.asarray(img.crop((0, img.size[1] - h, w, img.size[1])).resize(REGION, Image.LANCZOS)).astype(np.float32)


def islands(obj):
    uvs, faces, name = [], [], None
    for line in open(obj, encoding="utf-8"):
        if line.startswith("o "):
            name = line[2:].split("|")[0]
        elif line.startswith("vt "):
            uvs.append([float(x) for x in line.split()[1:3]])
        elif line.startswith("f ") and name in ("Wing_L", "Wing_R"):
            faces.append([int(t.split("/")[1]) - 1 for t in line.split()[1:4]])
    if not faces:
        sys.exit(f"no Wing_L / Wing_R faces with uvs in {obj}")
    canvas = Image.new("L", REGION, 0)
    draw = ImageDraw.Draw(canvas)
    for face in faces:  # crop pixels: x = u * 4096, y down from the region's top edge
        draw.polygon([(uvs[i][0] * 4096, REGION[1] - uvs[i][1] * 4096) for i in face], fill=255)
    return ndimage.binary_erosion(np.asarray(canvas) > 0, iterations=3)  # stay off the island border so mips never bleed the edge


def main(folder, obj):
    base, normal, ao, ms = (load(folder, k) for k in ("b", "N", "AO", "MS"))
    lum = base[..., :3].mean(axis=2)
    wing = islands(obj)
    tone = np.median(base[wing][:, :3], axis=0)
    # Paint worth keeping is broad and dark (chevron, walkway); seams, rivet rings and the thin stencil vanish in an opening,
    # and the specks an opening leaves of them are dropped.
    paint = ndimage.binary_opening(wing & (lum < tone.mean() - 35), np.ones((4, 4)))
    labels, count = ndimage.label(paint)
    paint = np.isin(labels, [i + 1 for i, n in enumerate(ndimage.sum(paint, labels, range(1, count + 1))) if n >= 400])
    paint = ndimage.gaussian_filter(ndimage.binary_dilation(paint, iterations=2).astype(np.float32), 1.2)[..., None]

    out_base = base.copy()
    out_base[..., :3] = tone * (1 - paint) + base[..., :3] * paint
    out_normal = normal.copy()
    out_normal[..., :2] = 127.5
    out_ao = ndimage.gaussian_filter(ndimage.median_filter(ao, size=(11, 11, 1)), (6, 6, 0))
    out_ms = ms.copy()
    out_ms[...] = np.median(ms[wing], axis=0) * (1 - paint) + ms * paint
    feather = ndimage.gaussian_filter(wing.astype(np.float32), 1.5) * 255

    here = os.path.dirname(os.path.abspath(__file__))
    for name, data in (("Base", out_base), ("Normal", out_normal), ("Ao", out_ao), ("Ms", out_ms), ("Mask", feather)):
        img = Image.fromarray(np.clip(data + .5, 0, 255).astype(np.uint8))
        img.resize(OUT, Image.LANCZOS).save(os.path.join(here, f"SkylarkWing{name}.png"), optimize=True)
    print("wing pixels", int(wing.sum()), "tone", tone.round(1).tolist(), "paint pixels", int((paint[..., 0] > .5).sum()))


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2])
