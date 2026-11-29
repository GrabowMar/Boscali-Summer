"""Print the Groza's illuminated cockpit legends. The geometry supplies the switches and knobs."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

DEST = Path(__file__).resolve().parents[1] / "Assets/Source/megaplane/BS_Megaplane_DeckLegend_Emit_Tex.png"
# A 4 x ROWS atlas (bridge_instruments.LEGEND_ROWS). Each instrument face has a gutter and a
# consistent engraved edge. aspect is the printed face's width/height and pos its knob offsets
# as fractions of the face width, as in flightdeck.glareshield_controls (tiles 0, 2, 3).
# Each tile is drawn at its face's aspect and squeezed into the cell, so it reads undistorted.
TILES = (
    ("AUTOPILOT", "FLIGHT GUIDANCE", (("SPD", -.3125), ("HDG", -.104), ("ALT", .104), ("V/S", .3125)), .64/.058),
    ("PANEL LIGHTS", "FLIGHT DECK", (("FLOOD", -.29), ("LOCAL", .29)), .234/.169),
    ("WARN", "", (), .094/.038),
    ("CAUT", "", (), .094/.038),
    ("WINDSCREEN", "ENVIRONMENT", (("HEAT", -.34), ("DEMIST", 0), ("WASH", .34)), .534/.205),
    ("DISTRIBUTION", "SERVICE BUS", (("MAIN", -.34), ("AUX", 0), ("TIE", .34)), .554/.205),
    ("BACKUP COMMS", "AUDIO", (("CREW", -.29), ("RADIO", .29)), .334/.158),
    ("FLIGHT DECK", "02 / OBSERVER", (), None),
)
# Annunciator caps, left to right as seen from the seats (flightdeck.glareshield_controls, tiles
# 8 and 9). A colour means the cap is lit; None is a dark cap whose legend still reads.
CAPS = {
    8: (("REACT", "green"), ("CABIN", "amber"), ("FUEL", None), ("HYD", None), ("ENG", None), ("FIRE", None)),
    9: (("GEN", "amber"), ("ICE", None), ("BLEED", None), ("PUMP", "green"), ("DOOR", None), ("BAY", "green")),
}
CAP_ASPECT = .042 / .022
# Switch plates: a title and four toggle legends over the insets flightdeck.switch_plate raises
# at u .2225/.4075/.5925/.7775, v .333. 10-11 sit on the sill shelves, 12-25 on the overhead.
SWITCH_ASPECT = 1.9
SWITCHES = {
    10: ("FLT CTRL", ("SPOILER", "BRAKE", "GEAR", "HOOK")),
    11: ("CARGO", ("RAMP", "BAY", "WINCH", "LOCK")),
    12: ("ELEC", ("BAT", "GEN 1", "GEN 2", "APU")),
    13: ("PWR DIST", ("MAIN", "AUX", "TIE", "ESS")),
    14: ("FUEL", ("XFEED", "PUMP L", "PUMP R", "DUMP")),
    15: ("ENG", ("START", "IGN", "FADEC", "PODS")),
    16: ("REACTOR", ("SCRAM", "COOL", "SHIELD", "TRIM")),
    17: ("AUX", ("APU", "HOOK", "TOW", "WINCH")),
    18: ("CB", ("BUS A", "BUS B", "INST", "BACKUP")),
    19: ("HYD", ("SYS 1", "SYS 2", "STBY", "PTU")),
    20: ("ENV", ("PACK 1", "PACK 2", "TEMP", "PRESS")),
    21: ("FLT CTRL", ("YAW D", "TRIM", "SPOIL", "FLAP")),
    22: ("ANTI-ICE", ("WING", "ENG", "PROBE", "WSHLD")),
    23: ("LIGHTS", ("NAV", "STROBE", "LAND", "DOME")),
    24: ("AVIONICS", ("FMS", "RADAR", "IFF", "DATA")),
    25: ("COMMS", ("VHF", "UHF", "SAT", "INTER")),
}
ROWS = 7
CELL_W, CELL_H = 320, 140
INK, DIM, PLATE = (150, 172, 166), (73, 103, 105), (21, 28, 30)
LIT = {"green": (70, 190, 96), "amber": (226, 150, 46)}


def canvas(aspect, scale):
    w = round(CELL_H * (aspect or CELL_W / CELL_H))
    image = Image.new("RGB", (w * scale, CELL_H * scale), (17, 23, 25))
    return w, image, ImageDraw.Draw(image)


def writer(draw, scale):
    def points(rect):
        return tuple(round(q * scale) for q in rect)

    def font(size):
        return ImageFont.load_default(size=int(size * scale))

    def label(x, y, value, size, color, anchor="la", bold=False):
        draw.text(points((x, y)), value, font=font(size), fill=color, anchor=anchor,
                  stroke_width=scale if bold else 0, stroke_fill=color)

    def fit(value, size, room):
        while size > 8 and draw.textlength(value, font=font(size)) > room * scale:
            size -= 1
        return size
    return points, label, fit


def tile_image(index, title, subtitle, legends, aspect, scale):
    w, image, draw = canvas(aspect, scale)
    points, label, fit = writer(draw, scale)
    if index in (2, 3):
        # Lamp-strip caption: one word, centred, in the strip's own colour.
        draw.rounded_rectangle(points((4, 4, w-4, 136)), radius=8*scale, fill=(21, 28, 30),
                               outline=(51, 64, 65), width=scale)
        label(w/2, 70, title, fit(title, 70, w-24), (196, 70, 52) if index == 2 else (205, 150, 62), "mm", True)
        return image
    if index == 0:
        # Glareshield mode-control strip: the knobs sit in the lower half of the face (flightdeck.py),
        # so the selector legends fill the upper half and the title sits between the HDG and ALT knobs.
        draw.rectangle(points((0, 0, w, 140)), fill=PLATE)
        for mark, pos in legends:
            label(w*(.006+.988*(.5+pos)), 8, mark, 58, INK, "ma", True)
        label(w/2, 112, title, fit(title, 34, w*.15), DIM, "mm", True)
        return image
    accent = (163, 134, 85) if index in (0, 4) else (88, 146, 144)
    draw.rounded_rectangle(points((6, 6, w-6, 134)), radius=7*scale,
                           fill=PLATE, outline=(51, 64, 65), width=scale)
    draw.line(points((18, 18, 18, 47)), fill=accent, width=3*scale)
    label(29, 12, title, fit(title, 23, w-44), INK)
    label(31, 47, subtitle, fit(subtitle, 13, w-44), DIM)
    draw.line(points((20, 71, w-22, 71)), fill=(48, 62, 62), width=scale)
    for mark, pos in legends:
        # Centred over its knob: the face spans u .006-.994 of the cell (bridge_instruments.registration).
        label(w*(.006+.988*(.5+pos)), 80, mark, 12, INK, "ma")
    if not legends:
        for x in (29, 38, 47):
            draw.line(points((x, 108, x+5, 96)), fill=accent, width=2*scale)
    return image


def caps_image(caps, scale):
    """A row of square-edged annunciator caps; dark caps keep a readable grey legend."""
    w, image, draw = canvas(CAP_ASPECT * len(caps), scale)
    points, label, fit = writer(draw, scale)
    cap = w / len(caps)
    for k, (text, lit) in enumerate(caps):
        x0 = k * cap
        fill = LIT[lit] if lit else (58, 63, 64)
        ink = (24, 22, 18) if lit else (168, 174, 170)
        draw.rectangle(points((x0 + 6, 8, x0 + cap - 6, 132)), fill=fill, outline=(12, 14, 15), width=2*scale)
        label(x0 + cap/2, 70, text, fit(text, 64, cap - 26), ink, "mm", True)
    return image


def switch_image(title, labels, scale):
    w, image, draw = canvas(SWITCH_ASPECT, scale)
    points, label, fit = writer(draw, scale)
    draw.rounded_rectangle(points((4, 4, w-4, 136)), radius=6*scale, fill=PLATE, outline=(60, 74, 75), width=2*scale)
    for x, y in ((12, 12), (w-12, 12), (12, 128), (w-12, 128)):
        draw.ellipse(points((x-4, y-4, x+4, y+4)), fill=(70, 78, 80))
    label(16, 10, title, fit(title, 34, w*.62), INK, bold=True)
    label(w-16, 16, "K/44", 16, DIM, "ra")
    draw.line(points((14, 48, w-14, 48)), fill=(62, 80, 80), width=scale)
    for i, text in enumerate(labels):
        u = .5 + (i - 1.5) * .185
        label(w*u, 54, text, fit(text, 20, w*.17), INK, "ma")
        # The raised inset the toggle stands on (switch_plate: +-.045 w, +-.07 h around v .333).
        x, y = w*u, 140*(1-.333)
        draw.rectangle(points((x - w*.05, y - 12, x + w*.05, y + 12)), outline=(84, 100, 100), width=scale)
    return image


def build():
    atlas = Image.new("RGB", (CELL_W * 4, CELL_H * ROWS), (17, 23, 25))
    cells = {i: tile_image(i, *t, 2) for i, t in enumerate(TILES)}
    cells.update({i: caps_image(c, 2) for i, c in CAPS.items()})
    cells.update({i: switch_image(*s, 2) for i, s in SWITCHES.items()})
    for i, image in cells.items():
        atlas.paste(image.resize((CELL_W, CELL_H), Image.Resampling.LANCZOS), (i % 4 * CELL_W, i // 4 * CELL_H))
    atlas.save(DEST, optimize=True)


if __name__ == "__main__":
    build()
