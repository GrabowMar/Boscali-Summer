"""End-to-end Blender + PIL QA pipeline for the Boscali Summer scenery kit.

Extracts basegame reference textures into D:/DEV/nuclear-option/cache/mapkit-ref (never inside git),
runs Blender 5.3 to build kit_models.bytes + render 3/4 thumbnails, and stitches 6 labeled contact sheets.
"""

import argparse
import json
import os
import subprocess
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont
import UnityPy

MOD_ROOT = Path(__file__).resolve().parents[3]  # the checkout this script is in, so a worktree builds its own kit
GAME_DATA = Path(r"C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option\NuclearOption_Data")
BLENDER = Path(r"C:\Program Files\Blender Foundation\Blender 5.3\blender.exe")
CACHE = Path(os.environ.get("NO_DEV_ROOT") or r"D:\DEV\nuclear-option") / "cache"
CACHE_REF = CACHE / "mapkit-ref"
CACHE_QA = CACHE / "mapkit-qa"
OUT_BYTES = MOD_ROOT / "src/Features/World/Maps/Assets/Source/kit_models.bytes"

REF_TEXTURES = ("concrete_paving_b", "hangar_b", "gabion_b", "rocky_b")


def extract_ref_textures():
    CACHE_REF.mkdir(parents=True, exist_ok=True)
    needed = {n for n in REF_TEXTURES if not (CACHE_REF / f"{n}.png").is_file()}
    if not needed:
        return
    for fn in ("resources.assets", "sharedassets1.assets"):
        p = GAME_DATA / fn
        if not p.is_file() or not needed:
            continue
        env = UnityPy.load(str(p))
        for obj in env.objects:
            if obj.type.name == "Texture2D":
                name = obj.peek_name() or ""
                if name in needed:
                    img = obj.read().image
                    img.save(CACHE_REF / f"{name}.png")
                    needed.discard(name)
                    print(f"Extracted ref texture {name} ({img.size[0]}x{img.size[1]})")


def make_contact_sheets(thumbs_dir: Path, sheets_dir: Path, only_group: str | None = None):
    sheets_dir.mkdir(parents=True, exist_ok=True)
    mpath = thumbs_dir / "manifest.json"
    manifest = json.loads(mpath.read_text(encoding="utf-8")) if mpath.is_file() else {}
    try:
        font = ImageFont.truetype("C:/Windows/Fonts/consola.ttf", 14)
        font_title = ImageFont.truetype("C:/Windows/Fonts/bahnschrift.ttf", 22)
    except OSError:
        font = font_title = ImageFont.load_default()

    by_group = {}
    for p in sorted(thumbs_dir.glob("*__*.png")):
        grp, shape = p.stem.split("__", 1)
        if only_group and grp != only_group:
            continue
        by_group.setdefault(grp, []).append((shape, p))

    for grp, items in by_group.items():
        cols = 6 if len(items) > 30 else 4 if len(items) > 9 else 3
        rows = (len(items) + cols - 1) // cols
        cw, ch = 360, 310
        header = 44
        sheet = Image.new("RGB", (cols * cw, header + rows * ch), (24, 28, 34))
        dr = ImageDraw.Draw(sheet)
        dr.text((16, 10), f"Boscali Summer Kit QA — {grp.upper()} ({len(items)} shown)", fill=(230, 234, 238), font=font_title)
        for idx, (shape, tpath) in enumerate(items):
            r, c = divmod(idx, cols)
            x0, y0 = c * cw, header + r * ch
            thumb = Image.open(tpath).convert("RGB")
            sheet.paste(thumb, (x0 + 10, y0 + 8))
            info = manifest.get(shape, {})
            lods = "/".join(str(x) for x in info.get("lods", []))
            dim = info.get("dim", ())
            dim_s = f"{dim[0]}x{dim[1]}x{dim[2]}m" if len(dim) == 3 else ""
            dr.text((x0 + 12, y0 + 272), f"{shape}  [{lods} tris]", fill=(235, 220, 175), font=font)
            dr.text((x0 + 12, y0 + 289), dim_s, fill=(165, 178, 192), font=font)
        out = sheets_dir / f"{grp}.png"
        sheet.save(out, optimize=True)
        print(f"Wrote contact sheet: {out} ({len(items)} items)")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", default=None, help="Only render/rebuild QA sheet for one group")
    ap.add_argument("--no-render", action="store_true")
    args = ap.parse_args()

    extract_ref_textures()
    thumbs = CACHE_QA / "thumbs"
    sheets = CACHE_QA / "sheets"
    script = MOD_ROOT / "tools/MapAssets/blender/make_kit.py"
    cmd = [
        str(BLENDER), "-b", "--factory-startup", "--python-exit-code", "1",
        "--python", str(script), "--", str(OUT_BYTES),
    ]
    if not args.no_render:
        cmd.extend([str(thumbs), str(CACHE_REF)])
    if args.only:
        cmd.extend(["--only", args.only])

    res = subprocess.run(cmd, check=False)
    if res.returncode != 0:
        raise SystemExit(res.returncode)
    if not args.no_render:
        make_contact_sheets(thumbs, sheets, args.only)


if __name__ == "__main__":
    main()
