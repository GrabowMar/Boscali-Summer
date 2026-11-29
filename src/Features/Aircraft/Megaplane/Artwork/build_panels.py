"""Rebuild the KY-44's seamless 16 m exterior sheet-metal tile with Blender's bundled NumPy.

Run this file with Blender's Python. The Unity loader expects sRGB paint, tangent-space
normal RGB (OpenGL, +Y up), and a linear mask with metallic in R, ambient occlusion in G,
smoothness in A.

Everything smaller than about 8 mm (rivets, screw heads, panel-line grooves, lap steps,
lid chamfers) lives only in these maps, never in the mesh. Normal and mask are 4096 px
(256 px/m) so a rivet head spans a few texels; the paint only carries soft tone, so it
is box-filtered down to 2048 px.
"""

from math import ceil, floor, hypot
from pathlib import Path
import struct
import zlib

import numpy as np


RES = 4096
METRES = 16
PPM = RES / METRES
PAINT_RES = 2048
# Height is modelled in millimetres; this exaggerates its slopes so sub-mm relief reads at 5-30 m.
RELIEF = 3.0


def save_png(path, image):
    image = np.clip(np.rint(image), 0, 255).astype(np.uint8)
    height, width, channels = image.shape
    # PNG's Sub filter keeps the quiet painted areas small.
    filtered = image.copy()
    filtered[:, 1:] -= image[:, :-1]
    stream = b"".join(b"\1" + row.tobytes() for row in filtered)

    def chunk(tag, data):
        return (struct.pack(">I", len(data)) + tag + data
                + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff))

    header = struct.pack(">2I5B", width, height, 8, 2 if channels == 3 else 6, 0, 0, 0)
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header)
                     + chunk(b"IDAT", zlib.compress(stream, 8)) + chunk(b"IEND", b""))


def noise(rng, width, height):
    """Continuous periodic value noise, including where the 16 m tile wraps."""
    lattice = rng.uniform(-1, 1, (height, width))
    x = np.arange(RES) * (width / RES)
    y = np.arange(RES) * (height / RES)
    ix, iy = x.astype(int), y.astype(int)
    tx, ty = x - ix, (y - iy)[:, None]
    tx, ty = tx*tx*(3-2*tx), ty*ty*(3-2*ty)
    top = (1-tx) * lattice[iy[:, None], ix] + tx * lattice[iy[:, None], (ix+1) % width]
    bottom = (1-tx) * lattice[((iy+1) % height)[:, None], ix] + tx * lattice[((iy+1) % height)[:, None], (ix+1) % width]
    return ((1-ty) * top + ty * bottom).astype(np.float32)


def fractal(rng, base, octaves, aspect=1):
    """Periodic fBm; aspect > 1 stretches features down the rows (aft streaks)."""
    out = np.zeros((RES, RES), np.float32)
    amp, total = 1.0, 0.0
    for o in range(octaves):
        f = base * 2**o
        out += amp * noise(rng, f, max(1, f // aspect))
        total += amp
        amp *= .55
    return out / total


def smear_aft(src, decay):
    """One-sided exponential blur down the rows (aft on most of the skin), periodic."""
    out = np.empty_like(src)
    acc = np.zeros(src.shape[1], np.float32)
    for _ in range(2):  # the second lap carries the tail across the wrap
        for r in range(src.shape[0]):
            acc = acc*decay + src[r]
            out[r] = acc
    return out * (1 - decay)


def blur(img, passes):
    """Periodic separable 1-2-1 blur."""
    for _ in range(passes):
        img = (2*img + np.roll(img, 1, 0) + np.roll(img, -1, 0)) / 4
        img = (2*img + np.roll(img, 1, 1) + np.roll(img, -1, 1)) / 4
    return img


def build(directory):
    rng = np.random.default_rng(44017)
    layer = lambda: np.zeros((RES, RES), np.float32)
    groove = layer()   # 0..1 V-profile panel lines
    lap = layer()      # mm, sheet step at the course laps
    recess = layer()   # mm below the skin (lids, ports, grilles)
    head = layer()     # mm, fastener domes
    ring = layer()     # 0..1 dimple and contact shadow around heads
    slot = layer()     # 0..1 screw slots (AO and paint only)
    tone = layer()     # per-panel paint tone
    gloss = layer()    # per-panel smoothness offset
    source = layer()   # grime sources: vents, latches, fastener heads
    edge = layer()     # bands where paint can wear
    seam = layer()     # 0..1 painted seam line, wide enough to survive the 2048 paint mips

    def stroke(target, start, end, width, profile="v"):
        """Distance-field line in metres; 'v' is a bevelled groove, 'band' a filled stripe."""
        x0, y0 = (p*PPM for p in start)
        x1, y1 = (p*PPM for p in end)
        w = max(width*PPM, 1.25)
        dx, dy = x1-x0, y1-y0
        ix = np.arange(floor(min(x0, x1)-w-2), ceil(max(x0, x1)+w+2))
        iy = np.arange(floor(min(y0, y1)-w-2), ceil(max(y0, y1)+w+2))
        x, y = ix+.5-x0, iy[:, None]+.5-y0
        t = np.clip((x*dx + y*dy) / max(dx*dx + dy*dy, .00001), 0, 1)
        dist = np.hypot(x - t*dx, y - t*dy)
        cov = np.clip(1 - dist/w, 0, 1) if profile == "v" else np.clip(w + .5 - dist, 0, 1)
        index = np.ix_(iy % RES, ix % RES)
        target[index] = np.maximum(target[index], cov)

    def rivet(p, radius, rise, slotted=False, angle=0.0):
        cx, cy = p[0]*PPM, p[1]*PPM
        r = max(radius*PPM, 1.1)
        ix = np.arange(floor(cx-2.2*r-1), ceil(cx+2.2*r+1))
        iy = np.arange(floor(cy-2.2*r-1), ceil(cy+2.2*r+1))
        index = np.ix_(iy % RES, ix % RES)
        x, y = ix+.5-cx, iy[:, None]+.5-cy
        d = np.hypot(x, y) / r
        head[index] = np.maximum(head[index], rise * np.sqrt(np.clip(1 - d*d, 0, 1)))
        ring[index] = np.maximum(ring[index], np.clip(1 - np.abs(d - 1.3)/.7, 0, 1))
        source[index] = np.maximum(source[index], (d < 1) * .22)
        if slotted:
            ca, sa = np.cos(angle), np.sin(angle)
            along, across = x*ca + y*sa, -x*sa + y*ca
            cut = np.clip(1 - np.abs(across), 0, 1) * (np.abs(along) < r*.75)
            slot[index] = np.maximum(slot[index], cut)

    # Lids sit inside one sheet, clear of joints and lap rows; vents and ports likewise.
    lids = [(2.25,.65,.74,.46), (9.75,3.1,1.12,.54), (4.3,6.15,.48,.38), (12.9,8.95,.88,.64),
            (6.85,11.7,1.25,.52), (13.9,14.6,.53,.68), (9.9,6.1,.62,.42), (.35,9.3,.56,.82),
            (7.7,14.25,.44,.36), (13.6,3.3,.7,.5)]
    ports = [(5.6,1.5,.11), (11.2,4.2,.09), (2.4,12.6,.13), (8.9,9.6,.1), (15.1,11.4,.08)]
    vents = [(3.1,4.1,.34,7), (12.3,12.4,.26,5), (7.2,7.4,.3,6)]
    keep_out = ([(x-.04, y-.04, x+w+.04, y+h+.04) for x, y, w, h in lids]
                + [(x-r-.04, y-r-.04, x+r+.04, y+r+.04) for x, y, r in ports]
                + [(x-.04, y-.04, x+w+.04, y+n*.032+.04) for x, y, w, n in vents])

    def row(start, end, pitch, radius, rise, jitter=.06, offset=.5, clear=False):
        dx, dy = end[0]-start[0], end[1]-start[1]
        count = max(1, round(hypot(dx, dy)/pitch))
        for i in range(count):
            t = (i + offset + rng.normal(0, jitter)) / count
            p = ((start[0]+dx*t) % METRES, start[1]+dy*t)
            if clear and any(a <= p[0] <= c and b <= p[1] <= d for a, b, c, d in keep_out):
                continue
            rivet(p, radius*rng.uniform(.92, 1.08), rise)

    # Stagger the butt joints from course to course. Most of each sheet is uninterrupted paint.
    courses = [
        (0.0, 2.4, (1.65, 7.5, 12.2)),
        (2.4, 5.0, (3.8, 9.45, 15.0)),
        (5.0, 8.5, (.7, 5.85, 11.25)),
        (8.5, 10.7, (2.95, 8.6, 13.95)),
        (10.7, 13.75, (1.3, 6.6, 11.9)),
        (13.75, 16.0, (4.15, 9.85, 15.35)),
    ]
    for y0, y1, joints in courses:
        r0, r1 = round(y0*PPM), round(y1*PPM)
        # Each sheet laps over the next course: a thin step at y0 that tapers away across the sheet,
        # so the tile stays periodic.
        lap[r0:r1] += (.55 * (1 - (np.arange(r0, r1) - r0) / (r1 - r0)))[:, None]
        pitch = rng.uniform(.042, .056)
        for xa, xb in ((0., 8.), (8., 16.)):
            stroke(groove, (xa, y0), (xb, y0), .0048)
            stroke(seam, (xa, y0), (xb, y0), .0085)
            stroke(edge, (xa, y0), (xb, y0), .012, "band")
            # Double staggered lap row, slightly irregular like hand-shot rivets.
            row((xa, y0+.022), (xb, y0+.022), pitch, .0072, .5)
            row((xa, y0+.047), (xb, y0+.047), pitch, .0072, .5, offset=1.0)
        for i, x0 in enumerate(joints):
            x1 = joints[(i+1) % len(joints)] + (METRES if i == len(joints)-1 else 0)
            stroke(groove, (x0, y0), (x0, y1), .0042)
            stroke(seam, (x0, y0), (x0, y1), .0075)
            stroke(edge, (x0, y0), (x0, y1), .011, "band")
            jp = rng.uniform(.040, .052)
            for side in (-.026, .026):
                row((x0+side, y0+.07), (x0+side, y1-.07), jp, .0066, .48)
            # Internal frames show as single, lighter rivet lines through each sheet.
            span = x1 - x0
            frames = max(1, round(span / rng.uniform(.56, .68)))
            fp = rng.uniform(.065, .085)
            for k in range(1, frames):
                fx = (x0 + span*k/frames + rng.normal(0, .015)) % METRES
                row((fx, y0+.09), (fx, y1-.09), fp, .0054, .32, jitter=.08, clear=True)
            ix = np.arange(round(x0*PPM), round(x1*PPM)) % RES
            tone[r0:r1, ix] = rng.uniform(-9, 7)
            gloss[r0:r1, ix] = rng.uniform(-6, 5)

    # Chamfered inspection lids: slightly recessed, slotted screws, a captive latch.
    for x, y, w, h in lids:
        c = min(.07, w*.15, h*.15)
        points = [(x+c,y),(x+w-c,y),(x+w,y+c),(x+w,y+h-c),
                  (x+w-c,y+h),(x+c,y+h),(x,y+h-c),(x,y+c)]
        for i, p in enumerate(points):
            stroke(groove, p, points[(i+1)%8], .0075)
            stroke(seam, p, points[(i+1)%8], .006)
            stroke(edge, p, points[(i+1)%8], .016, "band")
        recess[round(y*PPM):round((y+h)*PPM), round(x*PPM):round((x+w)*PPM)] = .3
        n_w, n_h = max(2, round(w/.16)), max(2, round(h/.16))
        for k in range(n_w+1):
            for yy in (y+.035, y+h-.035):
                rivet((x+.035+(w-.07)*k/n_w, yy), .0105, .35, True, rng.uniform(0, np.pi))
        for k in range(1, n_h):
            for xx in (x+.035, x+w-.035):
                rivet((xx, y+.035+(h-.07)*k/n_h), .0105, .35, True, rng.uniform(0, np.pi))
        if w >= .6:  # latch slot sits well inside the outline; small lids have none
            stroke(groove, (x+w-.2,y+h*.5), (x+w-.12,y+h*.5), .009)
            stroke(source, (x+w-.2,y+h*.5), (x+w-.12,y+h*.5), .009, "band")

    # Round access ports and flush vent grilles; the grilles are where streaks start.
    for x, y, rad in ports:
        pts = [(x+rad*np.cos(a), y+rad*np.sin(a)) for a in np.linspace(0, 2*np.pi, 33)]
        for a, b in zip(pts, pts[1:]):
            stroke(groove, a, b, .0065)
        for a in np.linspace(0, 2*np.pi, 7)[:-1]:
            rivet((x+(rad-.022)*np.cos(a), y+(rad-.022)*np.sin(a)), .0085, .32, True, a)
    for x, y, w, n in vents:
        for k in range(n):
            yy = y + k*.032
            stroke(groove, (x, yy), (x+w, yy), .0085)
        stroke(source, (x+.02, y+(n-1)*.032), (x+w-.02, y+(n-1)*.032), .008, "band")
        recess[round(y*PPM):round((y+n*.032)*PPM), round(x*PPM):round((x+w)*PPM)] += .25

    # Touch-up patches: fresher, slightly glossier repaint over a few service areas.
    yy, xx = np.arange(RES)[:, None]/PPM, np.arange(RES)[None, :]/PPM
    for x, y, w, h, dt in [(1.0,3.0,1.4,.9,2.6), (9.6,10.9,1.1,1.6,-2.4), (13.2,.6,1.8,1.0,1.8), (5.2,13.9,.9,.7,-1.6)]:
        soft = (np.clip(1 - np.abs(xx-(x+w/2))*2/w, 0, 1)**.25) * (np.clip(1 - np.abs(yy-(y+h/2))*2/h, 0, 1)**.25)
        tone += dt * soft
        gloss += 9 * soft

    # Feather per-panel smoothness over ~10 cm: blur at 1/8 res, then bilinear back up (periodic).
    g = blur(gloss.reshape(RES//8, 8, RES//8, 8).mean(axis=(1, 3)), 12)
    g = (g + np.roll(g, -1, 0)) / 2
    g = (g + np.roll(g, -1, 1)) / 2
    gloss = np.repeat(np.repeat(blur(g, 1), 8, 0), 8, 1)
    del g

    # ---- Height and tangent-space normal (OpenGL: +X right, +Y up the texture) ----
    height = blur(lap - recess - .62*groove + head - .12*ring, 1)
    mm_per_px = 1000 / PPM
    dhdx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * .5 / mm_per_px
    dhdy = (np.roll(height, 1, 0) - np.roll(height, -1, 0)) * .5 / mm_per_px  # rows run down, v runs up
    nx, ny = -dhdx*RELIEF, -dhdy*RELIEF
    inv = 1/np.sqrt(1 + nx*nx + ny*ny)
    save_png(directory/"BS_Megaplane_Panels_N.png", np.stack((nx*inv, ny*inv, inv), axis=2)*127.5 + 127.5)
    del dhdx, dhdy, nx, ny, inv

    # ---- Wear: soft grime streaks aft of vents, latches and fasteners; sparse edge wear ----
    streaks = np.clip(.55 + .45*fractal(rng, 64, 3, aspect=8), 0, 1)
    grime = blur(smear_aft(np.clip(source, 0, 1), .9975), 3) * streaks
    grime = np.clip(grime / max(float(np.percentile(grime, 99.8)), 1e-6), 0, 1) ** 1.3
    micro = fractal(rng, 48, 4)
    haze = noise(rng, 12, 8)
    worn = blur(((fractal(rng, 512, 2) > .5) * np.clip(edge - groove, 0, 1)).astype(np.float32), 1)
    domed = (head > .05).astype(np.float32)
    cavity = np.clip(.62*groove + .3*ring + .5*slot, 0, 1)
    seam = blur(seam, 1)

    paint = 243 + tone + haze*1.4 + micro*1.6 - grime*5 - cavity*9 - seam*26 - domed*13 - ring*5 + worn*6
    # The paint only carries soft tone: a 2x2 box filter keeps it at 2048 px.
    paint = paint.reshape(PAINT_RES, 2, PAINT_RES, 2).mean(axis=(1, 3))
    save_png(directory/"BS_Megaplane_Panels.png", np.stack((paint, paint, paint), axis=2))

    red = 11 + domed*22 + worn*55
    green = 255 - groove*70 - seam*30 - ring*45 - slot*60 - recess*20 - grime*6
    alpha = 196 + gloss + micro*6 + haze*4 - grime*16 - groove*32 - seam*14 - domed*8 + worn*14
    save_png(directory/"BS_Megaplane_Panels_M.png", np.stack((red, green, np.zeros_like(red), alpha), axis=2))


if __name__ == "__main__":
    build(Path(__file__).resolve().parent.parent / "Assets" / "Source" / "megaplane")
