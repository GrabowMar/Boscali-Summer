"""Calibrated Nuclear Option palette and surface material-class constants."""

# Surface alpha encoding decoded by MapSurface.shader (_TEXTURED):
#   0.00 : painted / sheet metal (_TexB / _TexBN)
#   0.20 : reflective tinted glazing (no albedo tex)
#   0.40 : rock / stone / masonry (_TexD / _TexDN)
#   0.55 : gabion / timber / canvas / sandbag (_TexC / _TexCN)
#   192/255 : cutout decal atlas (_DecalTex)
#   1.00 : weathered concrete / plaster (_TexA / _TexAN)
MAT_METAL = 0.0
MAT_GLASS = 0.20
MAT_ROCK = 0.40
MAT_GABION = 0.55
MAT_DECAL = 192 / 255.0
MAT_CONCRETE = 1.0

# Concrete & masonry
CONCRETE = (166, 161, 151)
CONCRETE_L = (186, 182, 174)
CONCRETE_D = (120, 117, 110)
PLASTER = (204, 196, 180)
PLASTER_W = (224, 222, 214)
STONE = (150, 142, 126)
STONE_D = (114, 108, 96)
SANDSTONE = (164, 146, 118)
BASALT = (58, 57, 56)
BASALT_L = (86, 84, 82)
LICHEN = (122, 124, 84)
GUANO = (222, 218, 204)

# Metals & painted military/industrial hulls
STEEL = (148, 152, 154)
STEEL_L = (182, 186, 188)
PANEL = (138, 142, 144)
PANEL_D = (92, 96, 100)
HULL = (116, 120, 124)
HULL_D = (50, 54, 60)
IRON = (56, 59, 62)
GUNMETAL = (44, 48, 54)
LEAD = (78, 84, 88)
RUST = (104, 66, 48)
RUST_D = (74, 44, 34)
COPPER_OX = (86, 102, 92)
WHITE = (210, 210, 206)
DARK = (74, 75, 74)
BLACK = (22, 24, 26)

# Military & maritime paints (muted, weathered, non-neon)
OLIVE = (82, 88, 66)
OLIVE_D = (62, 68, 52)
NAVY_BLUE = (58, 76, 90)
BLUE = (68, 94, 118)
RED = (136, 48, 42)
RED_D = (100, 42, 38)
MAROON = (92, 46, 44)
ORANGE = (168, 92, 46)
YELLOW = (168, 142, 64)
GREEN = (62, 102, 68)
GREEN_D = (44, 72, 48)

# Timber, earth, roofs & glazing
WOOD = (102, 82, 60)
WOOD_D = (72, 56, 40)
TIMBER = (122, 98, 72)
SANDBAG = (154, 140, 112)
SAND = (164, 152, 128)
SAND_D = (126, 116, 98)
TILE = (126, 78, 58)
TILE_D = (96, 62, 48)
SLATE = (66, 72, 78)
GLASS = (28, 44, 56)
GLASS_TINT = (42, 62, 76)
LAMP_GLOW = (224, 210, 152)

# Nature & polar
BARK = (92, 72, 54)
BARK_D = (68, 52, 40)
PALM_LEAF = (64, 100, 42)
PALM_LEAF_D = (44, 74, 30)
PINE = (38, 74, 48)
PINE_D = (28, 54, 36)
ACACIA_LEAF = (86, 104, 52)
ICE = (158, 198, 222)
ICE_DEEP = (96, 156, 192)
SNOW = (224, 230, 236)

# Map overhaul 2 kinds (harbour, oil, medit, polar, helios, nature)
WHITEWASH = (232, 228, 218)
TERRACOTTA = (170, 96, 64)
MUD = (156, 126, 92)
MUD_D = (124, 98, 72)
LIMESTONE = (178, 172, 156)
LIMESTONE_D = (140, 134, 120)
LAVA = (40, 36, 36)
LAVA_L = (66, 58, 54)
DUNE = (198, 172, 124)
DUNE_D = (170, 142, 98)
TURQUOISE = (58, 128, 136)
OLIVE_LEAF = (108, 120, 84)
CYPRESS = (34, 60, 40)
JUNGLE = (40, 88, 42)
JUNGLE_D = (26, 60, 32)
MANGROVE = (52, 84, 50)
SCRUB = (112, 116, 76)
VINE = (74, 104, 52)
ATLAS_W = (255, 255, 255)  # untinted atlas face: the tile's own colour

# Automatic surface-class lookup when explicit mat= is omitted
ROCK_NEW = {LIMESTONE, LIMESTONE_D, LAVA, LAVA_L}
METAL_COLS = {
    STEEL, STEEL_L, PANEL, PANEL_D, HULL, HULL_D, IRON, GUNMETAL, LEAD,
    RUST, RUST_D, COPPER_OX, DARK, BLACK, OLIVE, OLIVE_D, NAVY_BLUE, BLUE,
    RED, RED_D, MAROON, ORANGE, YELLOW, GREEN, GREEN_D, LAMP_GLOW, SLATE,
}
GLASS_COLS = {GLASS, GLASS_TINT}
ROCK_COLS = {STONE, STONE_D, SANDSTONE, BASALT, BASALT_L, LICHEN, GUANO} | ROCK_NEW
GABION_COLS = {SANDBAG, SAND, SAND_D, WOOD, WOOD_D, TIMBER, TILE, TILE_D}


def lin(c):
    return tuple(((v / 255.0 + 0.055) / 1.055) ** 2.4 if v > 10 else v / 255.0 / 12.92 for v in c)


def mix_rgb(a, b, t):
    return tuple(int(round(x + (y - x) * t)) for x, y in zip(a, b))


def mul_rgb(c, k):
    return tuple(max(0, min(255, int(round(v * k)))) for v in c)


def default_mat_alpha(col):
    t = tuple(col)
    if t in GLASS_COLS:
        return MAT_GLASS
    if t in METAL_COLS:
        return MAT_METAL
    if t in ROCK_COLS:
        return MAT_ROCK
    if t in GABION_COLS:
        return MAT_GABION
    return MAT_CONCRETE
