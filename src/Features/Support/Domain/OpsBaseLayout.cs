using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>Field-kit props the base is built from; the art is <c>OpsProp_&lt;snake name&gt;</c> in ops-compounds.</summary>
internal enum OpsProp : byte
{
    TentS, TentM, TentL, TentMNet, TentLNet, NetVehicle, NetSmall, TarpShade,
    Sandbag2, Sandbag4, SandbagCorner, Hesco3, HescoCorner, Berm6, Wire6, MgNest, Watchtower, Gate, LightTower, RevetmentU,
    Genset, Bladder, ShelterIso, AmmoRows, CratesS, Jerrycans, Drums, Pallets, TableRadio, CableDrums,
    MastLpda, MastWhips, MastLattice, DishTripod, DishTrailer, RadarTrailer, JammerTrailer,
    AsatErector, PropellantTanks, LzPanels, Windsock, AimingCircle, LightPole,
    HubPad, PadGravel, HelipadMat, Twall4, TwallCorner, BunkerCmd, BunkerGuard, Flagpole, CheckpointHeavy, RevetmentHeavy, BarrierHesco6, RadarMastAd,
    RoadPlate, PlotApron, HescoDivider, ConexStack, JerseyBarrier6,
    FuelFarm, MotorPool, CommsShelter, HeliPadFuel, RubbleCrater, WreckedWall,
    // Appended temporary-camp props (kept strictly append-only so existing prop IDs never shift).
    CamoScreen, FieldTable, GearPile, SandbagArc, ScrapBarricade, WaterPoint,
}

/// <summary>Ground under a base, in base space: x right, z towards the front, origin at the FOB command hub.</summary>
internal interface IOpsGround
{
    /// <summary>Ground height, or false where nothing may stand: water, trees, roads, buildings, off the map.</summary>
    bool TryHeight(float x, float z, out float y);
}

/// <summary>One fixed localized field-work anchor seat in base space (indices 0..11 map to BreachedMask bits 0..11).</summary>
internal readonly struct OpsWorkSlot
{
    public readonly int SlotId;
    public readonly float X, Z, Yaw;

    public OpsWorkSlot(int slotId, float x, float z, float yaw)
    {
        SlotId = slotId;
        X = x;
        Z = z;
        Yaw = yaw;
    }
}

/// <summary>Where a module stands in the dispersed open truck laager.</summary>
internal readonly struct OpsPlot
{
    public readonly OpsModule Module;
    /// <summary>Dispersion band: 0 = command hub, 1 = close cluster, 2 = outer cluster.</summary>
    public readonly sbyte Ring;
    /// <summary>Flank preference: -1 west/left, +1 east/right.</summary>
    public readonly sbyte Side;
    /// <summary>Truck pad centre in base space, metres from FOB origin (0, 0).</summary>
    public readonly float X;
    /// <summary>Truck pad centre in base space, metres from FOB origin (0, 0).</summary>
    public readonly float Z;
    /// <summary>Parked truck heading in base space, degrees (0 facing +Z front, 90 facing +X right).</summary>
    public readonly float Yaw;

    public OpsPlot(OpsModule module, sbyte ring, sbyte side, float x, float z, float yaw)
    {
        Module = module;
        Ring = ring;
        Side = side < 0 ? (sbyte)-1 : (sbyte)1;
        X = x;
        Z = z;
        Yaw = yaw;
    }
}

/// <summary>One prop in base space; <see cref="Yaw"/> in degrees, 0 facing the front.</summary>
internal readonly struct OpsPiece
{
    public readonly OpsProp Prop;
    public readonly float X, Z, Yaw;

    public OpsPiece(OpsProp prop, float x, float z, float yaw)
    {
        Prop = prop;
        X = x;
        Z = z;
        Yaw = yaw;
    }
}

/// <summary>Kind of live defensive unit spawned by FOB Fortification / Security upgrades.</summary>
internal enum OpsDefenseKind : byte
{
    MgEmplacement = 0,
    Aaa23mmEmplacement = 1,
    AtgmEmplacement = 2,
    ManpadsEmplacement = 3,
    AaTruckEscort = 4,
    RadarTruckEscort = 5,
    SpaagEscort = 6,
}

/// <summary>One planned live defense emplacement or escort vehicle slot anchored to a stable alert hide.</summary>
internal readonly struct OpsDefenseSlot
{
    public readonly int SlotId;
    public readonly OpsDefenseKind Kind;
    public readonly OpsModule SourceModule;
    public readonly float X, Z, Yaw;

    public OpsDefenseSlot(int slotId, OpsDefenseKind kind, OpsModule sourceModule, float x, float z, float yaw)
    {
        SlotId = slotId;
        Kind = kind;
        SourceModule = sourceModule;
        X = x;
        Z = z;
        Yaw = yaw;
    }

    public bool IsBuilding => Kind <= OpsDefenseKind.ManpadsEmplacement;
}

/// <summary>
/// Open, dispersed truck-laager FOB layout. A base founds with the Command Post truck near (0, 0) and grows into
/// loose role-grouped clusters (HQ/logistics, fires/SOF, cyber/space, skill/defense) connected by branching dirt tracks
/// from a rear staging lane. No continuous perimeter wall, ring road, gate, watchtower, checkpoint or concrete slab is
/// ever generated at any tier; Fortification adds localized field works only at 12 stable reserved seats.
/// </summary>
internal static class OpsBaseLayout
{
    // Geometry in metres. Plot space: u away from track side (0 on truck centreline), v forward along truck heading.
    public const float LaneHalf = 4.2f, TruckHalfW = 1.85f, TruckHalfL = 5.4f;
    public const float PlotU0 = 3.2f, PlotU1 = 18.0f, PlotHalfV = 9.0f;
    public const float HubTruckX = -5.8f, HubTruckZ = 0.0f;
    public const float RearStageZ = -78f, FrontExitZ = 78f;
    public const float ApproachDistM = 22f;
    public const float MergeDistM = 14f;
    public const int WorkSlotCount = 12;

    // Zero-VRAM two-tier hero LOD shadow culling + early detail culling thresholds (screen-height fraction).
    public const float HeroShadowCullHeight = 0.045f;
    public const float HeroCullHeight = 0.005f;
    public const float DetailCullHeight = 0.028f;

    // Conservative AFV/SPAAG envelope headroom: larger vehicles cannot clip kit or sneak past parking clearance.
    public const float MaxTruckHalfW = 2.4f, MaxTruckHalfL = 6.2f;

    private const float MaxPlotSpreadM = 2.8f, MaxTruckSpreadM = 1.15f, MaxRoadStepM = 2.4f;
    private const float PropJitterM = 0.34f, PropJitterDeg = 7.0f, PlotJitterDeg = 5.5f, MinPlotSeparationM = 17.5f;
    private const float TruckPadSepM = 13.5f;
    public const float DefensePadSepM = 11.5f;
    public const float DefenseKitSepM = 10.5f;

    // Three seeded cluster archetypes: 18 loose candidate pads in 18..64 m around the CP hub, grouped by flank.
    // East (+1) puts kit on +u; West (-1) mirrors kit onto -u. Each pad stays clear of the rear/front dirt track corridor.
    private readonly struct PadSeed
    {
        public readonly sbyte Band; // 1 = close cluster, 2 = outer cluster
        public readonly sbyte Side; // -1 west, +1 east
        public readonly float X, Z, Yaw;

        public PadSeed(sbyte band, sbyte side, float x, float z, float yaw)
        {
            Band = band;
            Side = side;
            X = x;
            Z = z;
            Yaw = yaw;
        }
    }

    private static readonly PadSeed[][] ClusterArchetypes =
    {
        // 0: Dispersed Wing Laager
        new[]
        {
            // Close band (6 loose pads, ~22-35 m)
            new PadSeed(1, -1, -21f,  15f,  -12f), new PadSeed(1,  1,  22f,  14f,   14f),
            new PadSeed(1, -1, -26f, -14f,    8f), new PadSeed(1,  1,  25f, -15f,  -10f),
            new PadSeed(1, -1, -18f,  34f,  -22f), new PadSeed(1,  1,  20f,  35f,   20f),
            // Outer band (12 loose pads, ~39-62 m)
            new PadSeed(2, -1, -43f,   4f,   -6f), new PadSeed(2,  1,  44f,   6f,    9f),
            new PadSeed(2, -1, -40f,  29f,  -18f), new PadSeed(2,  1,  42f,  28f,   16f),
            new PadSeed(2, -1, -44f, -24f,   14f), new PadSeed(2,  1,  43f, -26f,  -12f),
            new PadSeed(2, -1, -24f,  52f,  -28f), new PadSeed(2,  1,  24f,  53f,   24f),
            new PadSeed(2, -1, -30f, -44f,   18f), new PadSeed(2,  1,  29f, -43f,  -16f),
            new PadSeed(2, -1, -57f,  19f,   -8f), new PadSeed(2,  1,  56f,  20f,   12f),
        },
        // 1: Forward Staggered Dispersal
        new[]
        {
            new PadSeed(1, -1, -23f,  21f,  -18f), new PadSeed(1,  1,  20f,  12f,    8f),
            new PadSeed(1, -1, -20f, -16f,   14f), new PadSeed(1,  1,  27f, -12f,  -14f),
            new PadSeed(1, -1, -27f,  42f,  -10f), new PadSeed(1,  1,  23f,  33f,   22f),
            new PadSeed(2, -1, -45f,   9f,   12f), new PadSeed(2,  1,  42f,  -2f,   -8f),
            new PadSeed(2, -1, -46f, -19f,  -10f), new PadSeed(2,  1,  44f,  23f,   18f),
            new PadSeed(2, -1, -39f,  34f,  -26f), new PadSeed(2,  1,  40f, -31f,  -18f),
            new PadSeed(2, -1, -19f,  58f,  -12f), new PadSeed(2,  1,  21f,  56f,   15f),
            new PadSeed(2, -1, -28f, -46f,    8f), new PadSeed(2,  1,  31f, -48f,  -10f),
            new PadSeed(2, -1, -59f,  -4f,    6f), new PadSeed(2,  1,  58f,   8f,   14f),
        },
        // 2: Asymmetric Tree-Line Camp
        new[]
        {
            new PadSeed(1, -1, -19f,  19f,   -8f), new PadSeed(1,  1,  24f,  18f,   16f),
            new PadSeed(1, -1, -24f, -11f,   18f), new PadSeed(1,  1,  21f, -18f,  -15f),
            new PadSeed(1, -1, -16f,  38f,  -20f), new PadSeed(1,  1,  26f,  39f,   12f),
            new PadSeed(2, -1, -42f,  12f,  -14f), new PadSeed(2,  1,  46f,   2f,   10f),
            new PadSeed(2, -1, -46f, -16f,    6f), new PadSeed(2,  1,  41f, -24f,  -20f),
            new PadSeed(2, -1, -37f,  37f,  -24f), new PadSeed(2,  1,  44f,  30f,   22f),
            new PadSeed(2, -1, -25f,  56f,  -15f), new PadSeed(2,  1,  27f,  58f,   18f),
            new PadSeed(2, -1, -34f, -40f,   12f), new PadSeed(2,  1,  32f, -45f,  -14f),
            new PadSeed(2, -1, -56f,  26f,  -10f), new PadSeed(2,  1,  59f,  16f,    8f),
        },
    };

    // 12 fixed localized field-work anchor seats (index 0..11 = BreachedMask bits 0..11).
    // Never change position when upgrading L1 -> L2 -> L3 or adding modules.
    private static readonly OpsWorkSlot[] FixedWorkSlots =
    {
        // Fortify L1 seats (0..3): forward/rear flank earthworks & sentry scrapes.
        new OpsWorkSlot(0,  -11f,  16f, -28f),
        new OpsWorkSlot(1,   11f,  16f,  28f),
        new OpsWorkSlot(2,  -11f, -18f, -152f),
        new OpsWorkSlot(3,   11f, -18f,  152f),
        // Fortify L2 seats (4..7): localized HESCO revetment arcs near hub/logistics flanks.
        new OpsWorkSlot(4,  -14f,   1f, -90f),
        new OpsWorkSlot(5,   15f,   2f,  90f),
        new OpsWorkSlot(6,   -8f,  26f, -14f),
        new OpsWorkSlot(7,    9f, -27f, 166f),
        // Fortify L3 seats (8..11): hardened CP T-wall redoubt & repair cover near core.
        new OpsWorkSlot(8,    3f,  12f,   0f),
        new OpsWorkSlot(9,   13f,  -8f, 118f),
        new OpsWorkSlot(10, -14f, -29f, -135f),
        new OpsWorkSlot(11,  14f,  28f,  45f),
    };

    // 13 fixed alert-hide defense seats (independent of WorkSlots and module count; SlotId 1..13).
    // Positioned in clear central corridor pockets and perimeter flank hides well clear of every truck pad (>= 11.5 m)
    // and kit cluster (>= 10.5 m) across all 3 cluster archetypes.
    private static readonly (int Id, OpsDefenseKind Kind, OpsModule Src, float X, float Z, float Yaw)[] FixedDefenseSeats =
    {
        // Fortify L1 (SlotId 1..2): 2x MG hides flanking central approach corridors
        (1,  OpsDefenseKind.MgEmplacement,      OpsModule.PerimeterWire,    -7f,  27f, -15f),
        (2,  OpsDefenseKind.MgEmplacement,      OpsModule.PerimeterWire,     8f, -26f, 165f),
        // Fortify L2 (SlotId 3..5): 2x forward flank 23mm AAA + 1x forward ATGM
        (3,  OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HescoWalls,       48f,  48f,  35f),
        (4,  OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HescoWalls,      -48f,  48f, -35f),
        (5,  OpsDefenseKind.AtgmEmplacement,    OpsModule.HescoWalls,        8f,  27f,  15f),
        // Fortify L3 (SlotId 6..10): 2x outer flank MANPADS + rear ATGM + 2x rear flank 23mm AAA
        (6,  OpsDefenseKind.ManpadsEmplacement, OpsModule.HardenedBastion,  68f,  35f,  70f),
        (7,  OpsDefenseKind.ManpadsEmplacement, OpsModule.HardenedBastion, -68f,  35f, -70f),
        (8,  OpsDefenseKind.AtgmEmplacement,    OpsModule.HardenedBastion,  -9f, -29f, 195f),
        (9,  OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HardenedBastion,  55f, -46f, 140f),
        (10, OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HardenedBastion, -56f, -46f, -140f),
        // Security L1..L3 (SlotId 11..13): dispersed mobile AA/radar/SPAAG alert hides
        (11, OpsDefenseKind.AaTruckEscort,      OpsModule.ShoradPost,        7f,  47f,  10f),
        (12, OpsDefenseKind.RadarTruckEscort,   OpsModule.SamRadarScreen,   68f, -14f,  95f),
        (13, OpsDefenseKind.SpaagEscort,        OpsModule.CramAirShield,   -72f, -18f, -95f),
    };

    private static readonly string[] PropNames =
    {
        "tent_s", "tent_m", "tent_l", "tent_m_net", "tent_l_net", "net_vehicle", "net_small", "tarp_shade",
        "sandbag_2", "sandbag_4", "sandbag_corner", "hesco_3", "hesco_corner", "berm_6", "wire_6", "mg_nest", "watchtower", "gate", "light_tower", "revetment_u",
        "genset", "bladder", "shelter_iso", "ammo_rows", "crates_s", "jerrycans", "drums", "pallets", "table_radio", "cable_drums",
        "mast_lpda", "mast_whips", "mast_lattice", "dish_tripod", "dish_trailer", "radar_trailer", "jammer_trailer",
        "asat_erector", "propellant_tanks", "lz_panels", "windsock", "aiming_circle", "light_pole",
        "hub_pad", "pad_gravel", "helipad_mat", "twall_4", "twall_corner", "bunker_cmd", "bunker_guard", "flagpole", "checkpoint_heavy", "revetment_heavy", "barrier_hesco_6", "radar_mast_ad",
        "road_plate", "plot_apron", "hesco_divider", "conex_stack", "jersey_barrier_6",
        "fuel_farm", "motor_pool", "comms_shelter", "heli_pad_fuel", "rubble_crater", "wrecked_wall",
        "camo_screen", "field_table", "gear_pile", "sandbag_arc", "scrap_barricade", "water_point",
    };

    /// <summary>Ground footprint, width along prop x by depth along z, guy lines and wire included (synced 1:1 with props.json).</summary>
    private static readonly (float W, float D)[] Feet =
    {
        (4.2f, 5.34f), (6.0f, 6.14f), (8.0f, 6.94f), (9.74f, 7.24f), (11.94f, 8.24f), (12.14f, 7.84f), (5.94f, 4.94f), (5.6f, 4.6f),
        (2.02f, 0.38f), (3.82f, 0.38f), (2.14f, 1.94f), (3.32f, 1.1f), (2.18f, 2.14f), (6.0f, 2.38f), (0.82f, 6.04f), (2.72f, 2.86f), (4.04f, 4.58f), (11.02f, 3.9f), (2.92f, 3.2f), (8.98f, 7.78f),
        (2.86f, 1.18f), (7.1f, 5.72f), (2.64f, 8.0f), (4.44f, 3.14f), (4.36f, 0.84f), (0.82f, 1.32f), (2.18f, 1.72f), (3.92f, 1.16f), (1.76f, 1.36f), (2.56f, 2.3f),
        (4.64f, 5.36f), (2.72f, 4.26f), (7.68f, 6.66f), (1.46f, 1.36f), (2.5f, 3.64f), (2.12f, 3.64f), (4.12f, 5.06f),
        (5.06f, 12.9f), (8.88f, 3.24f), (5.3f, 6.14f), (3.08f, 3.7f), (1.42f, 1.12f), (1.7f, 1.72f),
        (20.08f, 20.08f), (13.0f, 7.4f), (14.26f, 14.04f), (4.12f, 1.32f), (2.66f, 2.86f), (7.26f, 5.38f), (3.66f, 3.64f), (1.9f, 2.67f), (11.86f, 4.18f), (9.74f, 8.22f), (6.02f, 1.22f), (2.68f, 2.68f),
        (7.22f, 12.34f), (20.52f, 18.58f), (7.44f, 1.08f), (6.04f, 6.12f), (5.94f, 0.62f),
        (6.0f, 4.66f), (7.96f, 4.96f), (5.82f, 3.88f), (5.1f, 3.3f), (6.38f, 5.52f), (4.08f, 2.84f),
        (4.58f, 1.64f), (1.84f, 1.38f), (2.48f, 1.76f), (3.46f, 1.2f), (4.14f, 0.94f), (2.16f, 2.06f),
    };

    private readonly struct Item
    {
        public readonly OpsProp Prop;
        public readonly float U, V, Yaw;
        /// <summary>Sits under a tarp/net or ground mat; exempt from the 0.8 m sibling overlap test.</summary>
        public readonly bool Nested;

        public Item(OpsProp prop, float u, float v, float yaw, bool nested = false)
        {
            Prop = prop;
            U = u;
            V = v;
            Yaw = yaw;
            Nested = nested;
        }
    }

    // 24 temporary truck-camp recipes in plot space (u in [3.2, 18.0], v in [-9.0, 9.0], non-nested >= 0.8 m apart).
    // ZERO Watchtower, Gate, CheckpointHeavy, BarrierHesco6, HescoDivider, JerseyBarrier6, HubPad, or PlotApron.
    // Heavily features NetVehicle, TarpShade, NetSmall, Tent*Net, LightPole, and the 6 new temp-camp props.
    private static readonly Item[][] Recipes =
    {

        // 0 CommandPost: netted CP tent facing truck lane, flagpole, water point, whip mast, field table, genset, camo screen, gear, light pole.
        new[]
        {
            new Item(OpsProp.TentLNet, 13.4f, 0.0f, -90f), new Item(OpsProp.Flagpole, 5.2f, 1.6f, 0f),
            new Item(OpsProp.WaterPoint, 5.4f, -2.0f, 0f), new Item(OpsProp.MastWhips, 5.4f, -6.5f, 0f),
            new Item(OpsProp.FieldTable, 4.8f, 5.2f, -90f), new Item(OpsProp.CamoScreen, 7.4f, 6.4f, 90f),
            new Item(OpsProp.Genset, 11.4f, 7.8f, 0f), new Item(OpsProp.GearPile, 11.6f, -7.9f, 0f),
            new Item(OpsProp.LightPole, 15.4f, 7.95f, 0f),
        },

        // 1 LogisticsHub: fuel farm, pallets, drums, water point, gear pile, light pole.
        new[]
        {
            new Item(OpsProp.FuelFarm, 13.8f, -5.2f, 0f), new Item(OpsProp.ConexStack, 14.2f, 4.8f, 0f),
            new Item(OpsProp.AmmoRows, 6.6f, -5.6f, 90f), new Item(OpsProp.Pallets, 5.8f, 5.6f, 0f),
            new Item(OpsProp.WaterPoint, 6.2f, 0.4f, 0f), new Item(OpsProp.GearPile, 9.8f, 0.0f, 15f),
            new Item(OpsProp.LightPole, 13.0f, -0.8f, 0f),
        },

        // 2 FortifiedFob: hardened command bunker, sandbag arcs, ammo crates, genset, camo screen (no enclosing wall!).
        new[]
        {
            new Item(OpsProp.BunkerCmd, 11.8f, 0.0f, -90f), new Item(OpsProp.SandbagArc, 5.4f, 6.4f, -35f),
            new Item(OpsProp.SandbagArc, 5.4f, -6.4f, -145f), new Item(OpsProp.CratesS, 5.0f, 0.0f, 90f),
            new Item(OpsProp.Genset, 11.8f, -7.2f, 0f), new Item(OpsProp.CamoScreen, 16.6f, 5.6f, 90f),
            new Item(OpsProp.LightPole, 10.2f, 7.2f, 0f),
        },

        // 3 Battery: sandbag firing arc, netted ammo stash, tarp shade with field table, aiming circle.
        new[]
        {
            new Item(OpsProp.SandbagArc, 4.6f, 0.8f, 90f), new Item(OpsProp.GearPile, 6.2f, -5.6f, 0f),
            new Item(OpsProp.CratesS, 6.2f, 5.6f, 15f), new Item(OpsProp.TarpShade, 9.0f, 0.8f, 90f),
            new Item(OpsProp.TableRadio, 9.0f, 0.8f, -90f, true), new Item(OpsProp.AimingCircle, 10.6f, 7.6f, 0f),
            new Item(OpsProp.NetSmall, 15.0f, -3.2f, 90f), new Item(OpsProp.AmmoRows, 15.0f, -3.2f, 90f, true),
            new Item(OpsProp.Jerrycans, 4.2f, -8.0f, 25f),
        },

        // 4 FireDirection: netted FDC tent facing lane, whip mast, genset, sandbag arc, flank camo screen, cable drums.
        new[]
        {
            new Item(OpsProp.TentMNet, 11.6f, 0.0f, -90f), new Item(OpsProp.MastWhips, 5.2f, 6.2f, 0f),
            new Item(OpsProp.Genset, 5.4f, -6.4f, 90f), new Item(OpsProp.SandbagArc, 15.8f, 7.2f, 0f),
            new Item(OpsProp.CamoScreen, 15.2f, -7.2f, 0f), new Item(OpsProp.CableDrums, 5.2f, 0.0f, 0f),
        },

        // 5 PrecisionCell: counter-battery radar trailer, ammo under net, gear pile, whip mast.
        new[]
        {
            new Item(OpsProp.RadarTrailer, 8.6f, 1.2f, 0f), new Item(OpsProp.CamoScreen, 15.0f, 0.4f, 90f),
            new Item(OpsProp.AmmoRows, 10.6f, -6.4f, 0f), new Item(OpsProp.GearPile, 5.8f, 6.4f, 20f),
            new Item(OpsProp.MastWhips, 15.0f, 6.0f, 0f),
        },

        // 6 GroundStation: comms shelter, dish trailer, tripod dish, genset, LPDA mast.
        new[]
        {
            new Item(OpsProp.CommsShelter, 14.0f, -5.4f, 0f), new Item(OpsProp.DishTrailer, 7.0f, -3.0f, 0f),
            new Item(OpsProp.DishTripod, 5.8f, 6.6f, 200f), new Item(OpsProp.Genset, 6.0f, 2.2f, 90f),
            new Item(OpsProp.MastLpda, 14.0f, 2.2f, 0f),
        },

        // 7 TrackingArray: radar trailer, lattice mast, tarp shade + radio, genset.
        new[]
        {
            new Item(OpsProp.MastLattice, 13.8f, -4.6f, 0f), new Item(OpsProp.RadarTrailer, 5.8f, -4.6f, 0f),
            new Item(OpsProp.TarpShade, 7.2f, 5.4f, 0f), new Item(OpsProp.TableRadio, 7.2f, 5.4f, 0f, true),
            new Item(OpsProp.Genset, 14.6f, 6.4f, 0f),
        },

        // 8 LaunchComplex: ASAT erector, propellant tanks, sandbag arc, windsock, light pole.
        new[]
        {
            new Item(OpsProp.AsatErector, 11.0f, 0.0f, 90f), new Item(OpsProp.PropellantTanks, 11.4f, -6.8f, 0f),
            new Item(OpsProp.SandbagArc, 4.6f, -5.2f, 90f), new Item(OpsProp.Windsock, 5.4f, 6.4f, 0f),
            new Item(OpsProp.LightPole, 9.0f, 4.4f, 0f),
        },

        // 9 EwDetachment: jammer trailer, whip mast, tarp shade + field table, genset, cable drums.
        new[]
        {
            new Item(OpsProp.JammerTrailer, 9.8f, -2.5f, 0f), new Item(OpsProp.MastWhips, 14.8f, 5.2f, 0f),
            new Item(OpsProp.TarpShade, 7.6f, 5.8f, 0f), new Item(OpsProp.FieldTable, 7.6f, 5.8f, 180f, true),
            new Item(OpsProp.Genset, 4.8f, -7.2f, 90f), new Item(OpsProp.CableDrums, 15.4f, -3.5f, 30f),
        },

        // 10 NetworkCell: ISO shelter, lattice mast, genset, cable drums, tarp shade.
        new[]
        {
            new Item(OpsProp.ShelterIso, 9.5f, -0.5f, 90f), new Item(OpsProp.MastLattice, 13.8f, 5.2f, 0f),
            new Item(OpsProp.Genset, 5.6f, 6.6f, 0f), new Item(OpsProp.CableDrums, 5.4f, -6.4f, 0f),
            new Item(OpsProp.TarpShade, 12.2f, -6.2f, 0f),
        },

        // 11 DataCenter: comms shelter, ISO shelter, fuel bladder, dual gensets, cable drums.
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.8f, 5.2f, 0f), new Item(OpsProp.ShelterIso, 5.4f, 3.6f, 0f),
            new Item(OpsProp.Bladder, 13.4f, -5.2f, 0f), new Item(OpsProp.Genset, 5.6f, -5.0f, 0f),
            new Item(OpsProp.Genset, 5.6f, -7.4f, 0f), new Item(OpsProp.CableDrums, 10.2f, 0.2f, 0f),
        },

        // 12 TeamHide: netted tent, gear pile, water point, camo screen.
        new[]
        {
            new Item(OpsProp.TentMNet, 11.4f, 0.0f, -90f), new Item(OpsProp.GearPile, 5.4f, -6.4f, 12f),
            new Item(OpsProp.WaterPoint, 5.4f, 6.4f, 0f), new Item(OpsProp.CamoScreen, 17.0f, 6.4f, 90f),
            new Item(OpsProp.Jerrycans, 5.0f, 0.0f, 0f),
        },

        // 13 AirCell: AM-2 helipad mat, FARP refueling skid, windsock, light pole, crates, jerrycans.
        new[]
        {
            new Item(OpsProp.HelipadMat, 10.6f, 0.0f, 0f, true), new Item(OpsProp.HeliPadFuel, 6.2f, -6.6f, 0f),
            new Item(OpsProp.Windsock, 5.2f, 6.6f, 0f), new Item(OpsProp.LightPole, 15.8f, 7.2f, 0f),
            new Item(OpsProp.GearPile, 14.8f, -7.2f, 0f), new Item(OpsProp.Jerrycans, 16.6f, 0.0f, 0f),
        },

        // 14 StrikeCell: netted ops tent, demolition crates, camo screens, sandbag arc.
        new[]
        {
            new Item(OpsProp.TentLNet, 13.0f, 0.0f, -90f), new Item(OpsProp.CratesS, 4.6f, -2.8f, 90f),
            new Item(OpsProp.CratesS, 4.6f, 5.6f, 90f), new Item(OpsProp.SandbagArc, 5.8f, -7.2f, 0f),
            new Item(OpsProp.CamoScreen, 11.0f, 8.0f, 0f),
        },

        // 15 AidStation: medical tent, water point, field table, gear pile, genset, light pole.
        new[]
        {
            new Item(OpsProp.TentM, 11.2f, 0.0f, -90f), new Item(OpsProp.WaterPoint, 6.0f, -6.2f, 0f),
            new Item(OpsProp.GearPile, 5.8f, 6.4f, 0f), new Item(OpsProp.Genset, 16.0f, 6.6f, 90f),
            new Item(OpsProp.FieldTable, 5.2f, 0.0f, -90f), new Item(OpsProp.LightPole, 10.4f, 7.6f, 0f),
        },

        // 16 FlightSchool: netted briefing tent, field table, whip mast, gear pile, genset, light pole.
        new[]
        {
            new Item(OpsProp.TentLNet, 13.0f, 0.0f, -90f), new Item(OpsProp.FieldTable, 5.0f, 1.6f, -90f),
            new Item(OpsProp.MastWhips, 5.4f, 6.0f, 0f), new Item(OpsProp.GearPile, 5.4f, -6.0f, 0f),
            new Item(OpsProp.Genset, 15.8f, -7.6f, 0f), new Item(OpsProp.LightPole, 10.6f, 8.0f, 0f),
        },

        // 17 TacticsCell: dual ISO shelters, lattice mast, dish tripod, genset, cable drums.
        new[]
        {
            new Item(OpsProp.ShelterIso, 9.4f, 0.8f, 90f), new Item(OpsProp.ShelterIso, 9.4f, 4.4f, 90f),
            new Item(OpsProp.MastLattice, 13.4f, -5.2f, 0f), new Item(OpsProp.DishTripod, 16.2f, 1.2f, 200f),
            new Item(OpsProp.Genset, 5.0f, -6.8f, 90f), new Item(OpsProp.CableDrums, 16.2f, 6.4f, 0f),
        },

        // 18 PerimeterWire (Fortify L1): field engineer hide, scrap barricade, tarp shade, field table, pallets, crates.
        new[]
        {
            new Item(OpsProp.ScrapBarricade, 16.4f, 0.0f, 90f), new Item(OpsProp.TarpShade, 9.6f, 0.0f, 90f),
            new Item(OpsProp.FieldTable, 9.6f, 0.0f, -90f, true), new Item(OpsProp.Pallets, 5.8f, -6.4f, 0f),
            new Item(OpsProp.CratesS, 6.0f, 6.4f, 0f), new Item(OpsProp.CableDrums, 13.2f, -5.8f, 0f),
            new Item(OpsProp.LightPole, 13.4f, 6.8f, 0f),
        },

        // 19 HescoWalls (Fortify L2): combat engineer bunker, sandbag arc, ammo, tent, camo screen (NO watchtower!).
        new[]
        {
            new Item(OpsProp.BunkerGuard, 15.0f, 0.0f, 90f), new Item(OpsProp.CamoScreen, 15.0f, 6.0f, 90f),
            new Item(OpsProp.SandbagArc, 5.4f, 6.4f, -35f), new Item(OpsProp.SandbagArc, 15.0f, -6.4f, -145f),
            new Item(OpsProp.TentS, 9.4f, -5.2f, 0f), new Item(OpsProp.AmmoRows, 9.0f, 3.2f, 0f),
            new Item(OpsProp.LightPole, 5.0f, -6.8f, 0f),
        },

        // 20 HardenedBastion (Fortify L3): field repair motor pool, guard bunker, ammo, HESCO corner, genset, light tower.
        new[]
        {
            new Item(OpsProp.MotorPool, 13.4f, -5.0f, 0f), new Item(OpsProp.BunkerGuard, 14.6f, 5.4f, 90f),
            new Item(OpsProp.AmmoRows, 6.2f, -5.6f, 0f), new Item(OpsProp.HescoCorner, 5.2f, 6.6f, 0f),
            new Item(OpsProp.Genset, 6.0f, 1.8f, 0f), new Item(OpsProp.LightTower, 9.6f, 5.4f, 0f),
        },

        // 21 ShoradPost (Security L1): open gun pit revetment, ammo, sandbag arc, field table, jerrycans, light pole.
        new[]
        {
            new Item(OpsProp.RevetmentU, 13.4f, 0.0f, 90f), new Item(OpsProp.AmmoRows, 6.0f, -6.8f, 0f),
            new Item(OpsProp.SandbagArc, 5.2f, 6.4f, 90f), new Item(OpsProp.FieldTable, 8.2f, 6.8f, -90f),
            new Item(OpsProp.Jerrycans, 5.6f, 0.5f, 0f), new Item(OpsProp.LightPole, 14.2f, 7.2f, 0f),
        },

        // 22 SamRadarScreen (Security L2): AD radar mast, radar trailer, ISO shelter, genset, cable drums, camo screen.
        new[]
        {
            new Item(OpsProp.RadarMastAd, 15.6f, 5.8f, 0f), new Item(OpsProp.RadarTrailer, 9.6f, 4.6f, 0f),
            new Item(OpsProp.ShelterIso, 12.2f, -5.4f, 90f), new Item(OpsProp.Genset, 5.6f, -6.6f, 0f),
            new Item(OpsProp.CableDrums, 5.4f, 6.2f, 0f), new Item(OpsProp.CamoScreen, 16.4f, -0.4f, 90f),
        },

        // 23 CramAirShield (Security L3): heavy revetment, secondary AD radar mast, dual gensets, light tower, cables.
        new[]
        {
            new Item(OpsProp.RevetmentHeavy, 12.6f, 0.0f, 90f), new Item(OpsProp.RadarMastAd, 5.0f, -7.2f, 90f),
            new Item(OpsProp.Genset, 11.8f, -7.6f, 0f), new Item(OpsProp.Genset, 11.8f, 7.6f, 0f),
            new Item(OpsProp.LightTower, 5.0f, 6.8f, 0f), new Item(OpsProp.CableDrums, 5.0f, 0.0f, 0f),
        },
    };

    // Alternate seeded recipes across all 24 modules for organic camp variety (uses NetVehicle hero truck hide heavily).
    private static readonly Item[][] AltRecipes =
    {
        // 0 CommandPost alt: open vehicle camo hide + nested field table, flagpole, water point, whip mast, genset, camo screen, gear, light pole.
        new[]
        {
            new Item(OpsProp.NetVehicle, 12.4f, 0.0f, -90f), new Item(OpsProp.FieldTable, 12.4f, 0.0f, -90f, true),
            new Item(OpsProp.Flagpole, 5.2f, 2.6f, 0f), new Item(OpsProp.WaterPoint, 5.2f, -1.6f, 0f),
            new Item(OpsProp.MastWhips, 5.2f, -6.2f, 0f), new Item(OpsProp.CamoScreen, 5.8f, 8.0f, 0f),
            new Item(OpsProp.Genset, 10.6f, 7.9f, 0f), new Item(OpsProp.GearPile, 11.2f, -8.0f, 0f),
            new Item(OpsProp.LightPole, 15.2f, 8.0f, 0f),
        },

        // 1 LogisticsHub alt
        new[]
        {
            new Item(OpsProp.MotorPool, 13.4f, -5.2f, 0f), new Item(OpsProp.Bladder, 13.8f, 5.6f, 0f),
            new Item(OpsProp.AmmoRows, 5.8f, 4.4f, 90f), new Item(OpsProp.Pallets, 5.4f, -4.4f, 0f),
            new Item(OpsProp.Drums, 5.0f, -1.2f, 0f), new Item(OpsProp.GearPile, 6.2f, -7.2f, 0f),
        },

        // 2 FortifiedFob alt
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.8f, -4.4f, 0f), new Item(OpsProp.BunkerGuard, 14.6f, 5.2f, 90f),
            new Item(OpsProp.SandbagArc, 5.4f, 6.4f, -35f), new Item(OpsProp.SandbagArc, 5.4f, -6.4f, -145f),
            new Item(OpsProp.MgNest, 6.6f, 0.0f, 90f), new Item(OpsProp.Genset, 9.8f, 7.6f, 0f),
            new Item(OpsProp.LightPole, 9.0f, -4.8f, 0f),
        },

        // 3 Battery alt
        new[]
        {
            new Item(OpsProp.RevetmentU, 12.6f, 3.6f, 90f), new Item(OpsProp.AmmoRows, 13.0f, -5.6f, 0f),
            new Item(OpsProp.TarpShade, 6.6f, -5.4f, 0f), new Item(OpsProp.FieldTable, 6.6f, -5.4f, -90f, true),
            new Item(OpsProp.SandbagArc, 4.8f, 2.5f, 90f), new Item(OpsProp.AimingCircle, 5.6f, 7.4f, 0f),
        },

        // 4 FireDirection alt
        new[]
        {
            new Item(OpsProp.NetVehicle, 10.6f, -0.4f, -90f), new Item(OpsProp.TableRadio, 10.6f, -0.4f, -90f, true),
            new Item(OpsProp.Genset, 5.4f, 7.6f, 0f), new Item(OpsProp.GearPile, 16.6f, 6.4f, 90f),
            new Item(OpsProp.CamoScreen, 16.6f, -6.4f, 90f),
        },

        // 5 PrecisionCell alt
        new[]
        {
            new Item(OpsProp.NetSmall, 9.0f, 1.2f, 0f), new Item(OpsProp.TableRadio, 9.0f, 1.2f, 0f, true),
            new Item(OpsProp.RadarTrailer, 14.6f, 2.4f, 0f), new Item(OpsProp.AmmoRows, 10.6f, -6.4f, 0f),
            new Item(OpsProp.CratesS, 5.8f, -3.2f, 0f), new Item(OpsProp.CamoScreen, 5.8f, 6.4f, 0f),
        },

        // 6 GroundStation alt
        new[]
        {
            new Item(OpsProp.TentS, 14.2f, -5.2f, -90f), new Item(OpsProp.DishTrailer, 7.0f, -3.2f, 0f),
            new Item(OpsProp.DishTripod, 15.8f, 6.8f, 200f), new Item(OpsProp.Genset, 5.8f, 2.8f, 90f),
            new Item(OpsProp.MastLpda, 12.2f, 2.4f, 0f),
        },

        // 7 TrackingArray alt
        new[]
        {
            new Item(OpsProp.RadarTrailer, 6.0f, 4.8f, 0f), new Item(OpsProp.MastLattice, 13.6f, 4.4f, 0f),
            new Item(OpsProp.TarpShade, 7.4f, -5.2f, 0f), new Item(OpsProp.FieldTable, 7.4f, -5.2f, 0f, true),
            new Item(OpsProp.Genset, 15.4f, -6.6f, 0f),
        },

        // 8 LaunchComplex alt
        new[]
        {
            new Item(OpsProp.AsatErector, 11.0f, 0.0f, 90f), new Item(OpsProp.PropellantTanks, 11.4f, 6.4f, 0f),
            new Item(OpsProp.ScrapBarricade, 4.6f, 6.0f, 90f), new Item(OpsProp.Windsock, 5.4f, -6.4f, 0f),
            new Item(OpsProp.LightPole, 9.0f, -4.4f, 0f),
        },

        // 9 EwDetachment alt
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.8f, 5.0f, 0f), new Item(OpsProp.JammerTrailer, 8.6f, -4.4f, 0f),
            new Item(OpsProp.MastWhips, 14.8f, -4.4f, 0f), new Item(OpsProp.Genset, 5.4f, 5.4f, 0f),
            new Item(OpsProp.CableDrums, 5.4f, 0.6f, 0f),
        },

        // 10 NetworkCell alt
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.6f, -4.6f, 0f), new Item(OpsProp.MastLattice, 13.6f, 4.8f, 0f),
            new Item(OpsProp.Genset, 5.6f, -6.4f, 0f), new Item(OpsProp.FieldTable, 5.4f, 1.4f, -90f),
            new Item(OpsProp.CamoScreen, 5.8f, 6.8f, 0f),
        },

        // 11 DataCenter alt
        new[]
        {
            new Item(OpsProp.ShelterIso, 13.4f, 4.4f, 0f), new Item(OpsProp.Bladder, 13.4f, -5.2f, 0f),
            new Item(OpsProp.Genset, 5.4f, -5.2f, 0f), new Item(OpsProp.Genset, 5.4f, -7.6f, 0f),
            new Item(OpsProp.CamoScreen, 5.8f, 5.6f, 0f), new Item(OpsProp.CableDrums, 5.8f, 0.4f, 0f),
        },

        // 12 TeamHide alt
        new[]
        {
            new Item(OpsProp.TentS, 13.6f, 4.4f, -90f), new Item(OpsProp.TarpShade, 11.8f, -5.0f, 0f),
            new Item(OpsProp.FieldTable, 11.8f, -5.0f, 180f, true), new Item(OpsProp.CratesS, 5.4f, -6.2f, 90f),
            new Item(OpsProp.WaterPoint, 5.4f, 0.4f, 0f), new Item(OpsProp.SandbagArc, 5.8f, 6.6f, 0f),
            new Item(OpsProp.LightPole, 16.4f, -0.8f, 0f),
        },

        // 13 AirCell alt
        new[]
        {
            new Item(OpsProp.HelipadMat, 10.6f, 0.0f, 0f, true), new Item(OpsProp.Bladder, 13.8f, -5.6f, 0f),
            new Item(OpsProp.Windsock, 5.2f, 6.6f, 0f), new Item(OpsProp.WaterPoint, 5.4f, -5.8f, 0f),
            new Item(OpsProp.GearPile, 5.6f, 0.2f, 0f), new Item(OpsProp.LightPole, 16.0f, 7.2f, 0f),
        },

        // 14 StrikeCell alt
        new[]
        {
            new Item(OpsProp.NetVehicle, 11.0f, 0.0f, -90f), new Item(OpsProp.GearPile, 11.0f, 0.0f, 0f, true),
            new Item(OpsProp.CratesS, 5.0f, -6.0f, 90f), new Item(OpsProp.CamoScreen, 11.0f, -8.0f, 0f),
            new Item(OpsProp.LightPole, 5.0f, 6.4f, 0f),
        },

        // 15 AidStation alt
        new[]
        {
            new Item(OpsProp.TentMNet, 11.4f, 0.0f, -90f), new Item(OpsProp.WaterPoint, 5.4f, 6.0f, 0f),
            new Item(OpsProp.FieldTable, 5.0f, -6.0f, -90f), new Item(OpsProp.GearPile, 15.8f, -7.2f, 0f),
            new Item(OpsProp.Genset, 16.6f, 6.4f, 90f),
        },

        // 16 FlightSchool alt
        new[]
        {
            new Item(OpsProp.TarpShade, 7.8f, 2.2f, 0f), new Item(OpsProp.FieldTable, 7.8f, 2.2f, 0f, true),
            new Item(OpsProp.TentM, 13.4f, -4.6f, -90f), new Item(OpsProp.MastWhips, 5.4f, -6.0f, 0f),
            new Item(OpsProp.WaterPoint, 15.2f, 5.8f, 0f), new Item(OpsProp.LightPole, 11.0f, 7.4f, 0f),
        },

        // 17 TacticsCell alt
        new[]
        {
            new Item(OpsProp.NetVehicle, 11.0f, -0.4f, -90f), new Item(OpsProp.TableRadio, 11.0f, -0.4f, -90f, true),
            new Item(OpsProp.DishTripod, 5.0f, 6.4f, 180f), new Item(OpsProp.Genset, 5.4f, -3.2f, 90f),
            new Item(OpsProp.CableDrums, 4.6f, -6.8f, 0f),
        },

        // 18 PerimeterWire alt
        new[]
        {
            new Item(OpsProp.ScrapBarricade, 16.4f, 0.0f, 90f), new Item(OpsProp.GearPile, 5.8f, 0.2f, 0f),
            new Item(OpsProp.Pallets, 6.0f, -6.4f, 0f), new Item(OpsProp.CratesS, 6.0f, 6.6f, 0f),
            new Item(OpsProp.CamoScreen, 11.8f, 6.6f, 0f), new Item(OpsProp.CableDrums, 12.6f, -5.8f, 0f),
        },

        // 19 HescoWalls alt
        new[]
        {
            new Item(OpsProp.BunkerGuard, 15.0f, 0.0f, 90f), new Item(OpsProp.ScrapBarricade, 5.8f, 6.8f, 0f),
            new Item(OpsProp.ScrapBarricade, 5.8f, -6.4f, 0f), new Item(OpsProp.Pallets, 9.0f, -4.0f, 0f),
            new Item(OpsProp.AmmoRows, 9.0f, 3.6f, 0f), new Item(OpsProp.CamoScreen, 15.0f, 6.0f, 90f),
        },

        // 20 HardenedBastion alt
        new[]
        {
            new Item(OpsProp.ConexStack, 13.8f, -4.8f, 0f), new Item(OpsProp.BunkerGuard, 14.6f, 5.6f, 90f),
            new Item(OpsProp.TwallCorner, 15.8f, 0.8f, 0f), new Item(OpsProp.AmmoRows, 6.6f, -5.6f, 0f),
            new Item(OpsProp.Genset, 5.8f, 6.8f, 0f), new Item(OpsProp.LightTower, 6.6f, 1.2f, 0f),
        },

        // 21 ShoradPost alt
        new[]
        {
            new Item(OpsProp.SandbagArc, 14.2f, 0.0f, 90f), new Item(OpsProp.AmmoRows, 6.0f, -6.6f, 0f),
            new Item(OpsProp.CamoScreen, 14.2f, -6.4f, 90f), new Item(OpsProp.FieldTable, 6.4f, 6.6f, -90f),
            new Item(OpsProp.GearPile, 10.6f, 5.8f, 0f), new Item(OpsProp.LightPole, 15.8f, 7.2f, 0f),
        },

        // 22 SamRadarScreen alt
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.8f, -5.0f, 0f), new Item(OpsProp.RadarMastAd, 14.8f, 5.2f, 0f),
            new Item(OpsProp.RadarTrailer, 6.6f, 4.4f, 0f), new Item(OpsProp.Genset, 5.8f, -5.2f, 0f),
            new Item(OpsProp.CableDrums, 5.4f, -0.4f, 0f),
        },

        // 23 CramAirShield alt
        new[]
        {
            new Item(OpsProp.RevetmentU, 12.6f, 0.0f, 90f), new Item(OpsProp.RadarMastAd, 5.0f, -6.8f, 0f),
            new Item(OpsProp.Genset, 11.8f, -7.2f, 0f), new Item(OpsProp.Genset, 11.8f, 7.2f, 0f),
            new Item(OpsProp.CamoScreen, 5.8f, 6.8f, 0f), new Item(OpsProp.CableDrums, 5.0f, 0.0f, 0f),
        },
    };

    /// <summary>Deterministic open-laager cluster archetype (0..2) derived from base seed.</summary>
    public static int Archetype(int seed) => (int)(Hash((uint)seed, 41u, 13u) % (uint)ClusterArchetypes.Length);

    public static string PrefabName(OpsProp prop) => "OpsProp_" + PropNames[(int)prop];

    public static int PropCount => PropNames.Length;

    public static (float W, float D) Foot(OpsProp prop) => Feet[(int)prop];

    /// <summary>Flat ground pads/mats that structures and vehicles stand on top of.</summary>
    public static bool IsGroundPad(OpsProp prop) =>
        prop is OpsProp.HubPad or OpsProp.PadGravel or OpsProp.HelipadMat or OpsProp.LzPanels or OpsProp.RoadPlate or OpsProp.PlotApron;

    /// <summary>
    /// Low ground-hugging camp clutter, pads and field-hide edges that skip shadow passes and LOD-cull earlier
    /// (<see cref="DetailCullHeight"/>). Hero structures stay in the shadow-casting near LOD and shadow-free far LOD.
    /// </summary>
    public static bool IsDetailProp(OpsProp prop) => prop switch
    {
        OpsProp.PlotApron or OpsProp.HubPad or OpsProp.PadGravel or OpsProp.HelipadMat or OpsProp.LzPanels or OpsProp.RoadPlate or
            OpsProp.Sandbag2 or OpsProp.Sandbag4 or OpsProp.SandbagCorner or OpsProp.SandbagArc or
            OpsProp.Berm6 or OpsProp.Wire6 or OpsProp.JerseyBarrier6 or OpsProp.ScrapBarricade or
            OpsProp.CratesS or OpsProp.Pallets or OpsProp.Drums or OpsProp.GearPile or
            OpsProp.Jerrycans or OpsProp.CableDrums or OpsProp.TableRadio or OpsProp.FieldTable or
            OpsProp.WaterPoint or OpsProp.AimingCircle or OpsProp.WreckedWall => true,
        _ => false,
    };

    /// <summary>Flank preference: fires and SOF west (-1), cyber and space east (+1), core/skill/defense balanced (0).</summary>
    public static sbyte PreferredSide(OpsModule module)
    {
        ref readonly OpsModuleDef d = ref OpsDoctrine.Def(module);
        if (d.IsCore || d.IsSkill || d.IsDefense) return 0;
        return d.Family == WarOpsFamily.Fires || d.Family == WarOpsFamily.Sof ? (sbyte)-1 : (sbyte)1;
    }

    /// <summary>Whether a new base fits here: central command truck, kit, rear dirt approach and front exit.</summary>
    public static bool FoundingFits(IOpsGround ground, int seed, out OpsPlot commandPost,
        float truckHalfW = MaxTruckHalfW, float truckHalfL = MaxTruckHalfL)
    {
        commandPost = default;
        if (!RoadSegmentClear(ground, 0f, -32f, 0f, -14f) ||
            !RoadSegmentClear(ground, 0f, 14f, 0f, 32f))
            return false;

        uint rng = Hash((uint)seed, 0u, 1u);
        float yaw = (Unit(ref rng) - 0.5f) * 2f * PlotJitterDeg;
        var center = new OpsPlot(OpsModule.CommandPost, 0, 1, HubTruckX, HubTruckZ, yaw);
        if (PlotFits(ground, in center, truckHalfW, truckHalfL)) { commandPost = center; return true; }
        var mirror = new OpsPlot(OpsModule.CommandPost, 0, -1, -HubTruckX, HubTruckZ, yaw);
        if (PlotFits(ground, in mirror, truckHalfW, truckHalfL)) { commandPost = mirror; return true; }
        return false;
    }

    /// <summary>
    /// Places one new module into a loose role-grouped cluster pad (band 0 hub, 1 close, 2 outer) around (0, 0),
    /// steering around woods, water, roads, steep slopes, and reserved defense/work seats.
    /// </summary>
    public static bool TryPlan(IOpsGround ground, IReadOnlyList<OpsPlot> existing, OpsModule module, int seed, out OpsPlot plot,
        float truckHalfW = MaxTruckHalfW, float truckHalfL = MaxTruckHalfL)
    {
        plot = default;
        if (module == OpsModule.CommandPost && existing.Count == 0)
            return FoundingFits(ground, seed, out plot, truckHalfW, truckHalfL);

        sbyte pref = PreferredSide(module);
        if (pref == 0)
        {
            int left = 0, right = 0;
            for (int i = 0; i < existing.Count; i++)
            {
                if (existing[i].Ring == 0) continue;
                if (existing[i].Side < 0) left++; else right++;
            }
            pref = left <= right ? (sbyte)-1 : (sbyte)1;
        }

        PadSeed[] pads = ClusterArchetypes[Archetype(seed)];
        int rot = (int)(Hash((uint)seed, (uint)module, 19u) % (uint)pads.Length);
        // Pass 1: clean authored archetype pads (+-1.5 m jitter). Pass 2: local micro-nudge pockets (5..9.5 m)
        // so a single coastal lip, tree line or steep patch never rejects an otherwise valid cluster site.
        for (int nudgePass = 0; nudgePass < 2; nudgePass++)
        {
            for (sbyte band = 1; band <= 2; band++)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    sbyte wantSide = pass == 0 ? pref : (sbyte)-pref;
                    for (int k = 0; k < pads.Length; k++)
                    {
                        int idx = (k + rot) % pads.Length;
                        PadSeed pad = pads[idx];
                        if (pad.Band != band || pad.Side != wantSide) continue;

                        uint rng = Hash((uint)seed, (uint)module, (uint)(band * 37 + idx));
                        float dx = (Unit(ref rng) - 0.5f) * 3.0f;
                        float dz = (Unit(ref rng) - 0.5f) * 3.0f;
                        float dyaw = (Unit(ref rng) - 0.5f) * 2f * PlotJitterDeg;

                        if (nudgePass == 0)
                        {
                            var candidate = new OpsPlot(module, pad.Band, pad.Side, pad.X + dx, pad.Z + dz, Wrap(pad.Yaw + dyaw));
                            if (Taken(existing, in candidate) || !PlotFits(ground, in candidate, truckHalfW, truckHalfL)) continue;
                            plot = candidate;
                            return true;
                        }

                        for (int radStep = 0; radStep < 2; radStep++)
                        {
                            float nr = radStep == 0 ? 5.0f : 9.5f;
                            for (int d = 0; d < 8; d++)
                            {
                                float ang = (d * 45f + (idx & 3) * 11f) * (MathF.PI / 180f);
                                float nx = pad.X + dx + MathF.Sin(ang) * nr;
                                float nz = pad.Z + dz + MathF.Cos(ang) * nr;
                                float nyaw = Wrap(pad.Yaw + dyaw + ((d & 1) == 0 ? 12f : -12f) * (radStep + 1) * 0.7f);
                                var candidate = new OpsPlot(module, pad.Band, pad.Side, nx, nz, nyaw);
                                if (Taken(existing, in candidate) || !PlotFits(ground, in candidate, truckHalfW, truckHalfL)) continue;
                                plot = candidate;
                                return true;
                            }
                        }
                    }
                }
            }
        }
        return false;
    }

    /// <summary>Checks whether the rear dirt approach lane and immediate front exit corridor stay clear and level.</summary>
    public static bool ApproachClear(IOpsGround ground) =>
        RoadSegmentClear(ground, 0f, RearStageZ, 0f, -14f) &&
        RoadSegmentClear(ground, 0f, 14f, 0f, 52f);

    /// <summary>
    /// Scores a planned FOB layout on terrain flatness variance and truck-pad tilt (lower is better).
    /// Returns <see cref="float.MaxValue"/> if any sampled plot corner fails ground validation.
    /// </summary>
    public static float ScorePlots(IOpsGround ground, IReadOnlyList<OpsPlot> plots, out float maxSpread)
    {
        maxSpread = float.MaxValue;
        if (ground == null || plots == null || plots.Count == 0) return float.MaxValue;
        float worst = 0f, totalSpread = 0f;
        float baseLo = float.MaxValue, baseHi = float.MinValue;
        for (int i = 0; i < plots.Count; i++)
        {
            OpsPlot plot = plots[i];
            float plo = float.MaxValue, phi = float.MinValue;
            for (int c = 0; c < 4; c++)
            {
                float u = (c & 1) == 0 ? -MaxTruckHalfW : PlotU1 * 0.85f;
                float v = (c & 2) == 0 ? -PlotHalfV * 0.8f : PlotHalfV * 0.8f;
                ToBase(in plot, u, v, 0f, out float x, out float z, out _);
                if (!ground.TryHeight(x, z, out float y)) return float.MaxValue;
                plo = MathF.Min(plo, y);
                phi = MathF.Max(phi, y);
            }
            float sp = phi - plo;
            totalSpread += sp;
            if (sp > worst) worst = sp;
            baseLo = MathF.Min(baseLo, plo);
            baseHi = MathF.Max(baseHi, phi);
        }
        maxSpread = worst;
        float approachBonus = ApproachClear(ground) ? 0f : 3.5f;
        return (totalSpread / plots.Count) * 2.0f + worst * 1.4f + (baseHi - baseLo) * 0.25f + approachBonus;
    }

    /// <summary>Ten-module template kept for quick compatibility probes.</summary>
    public static readonly OpsModule[] FullBase =
    {
        OpsModule.CommandPost, OpsModule.Battery, OpsModule.GroundStation, OpsModule.EwDetachment, OpsModule.TeamHide,
        OpsModule.LogisticsHub, OpsModule.FireDirection, OpsModule.NetworkCell, OpsModule.FortifiedFob, OpsModule.TrackingArray,
    };

    /// <summary>True maximum reachable roster (Core L3 + 7 branch/skill slots + 3 Fortify + 3 Security = 16 modules) for founding checks.</summary>
    public static readonly OpsModule[] MaxBase =
    {
        OpsModule.CommandPost, OpsModule.Battery, OpsModule.GroundStation, OpsModule.EwDetachment, OpsModule.TeamHide,
        OpsModule.PerimeterWire, OpsModule.ShoradPost, OpsModule.LogisticsHub, OpsModule.HescoWalls, OpsModule.SamRadarScreen,
        OpsModule.FireDirection, OpsModule.NetworkCell, OpsModule.FortifiedFob, OpsModule.HardenedBastion, OpsModule.CramAirShield, OpsModule.TrackingArray,
    };

    /// <summary>Plans a whole base together, in order: false if any module cannot fit.</summary>
    public static bool PlanAll(IOpsGround ground, IReadOnlyList<OpsModule> modules, int seed, List<OpsPlot> into,
        float truckHalfW = MaxTruckHalfW, float truckHalfL = MaxTruckHalfL)
    {
        into.Clear();
        if (modules == null || modules.Count == 0) return false;
        for (int i = 0; i < modules.Count; i++)
        {
            if (!TryPlan(ground, into, modules[i], seed, out OpsPlot plot, truckHalfW, truckHalfL)) { into.Clear(); return false; }
            into.Add(plot);
        }
        return true;
    }

    /// <summary>Expands one standing plot into its seeded temporary field-kit props (zero concrete slabs or aprons).</summary>
    public static void Expand(in OpsPlot plot, int seed, IOpsGround ground, List<OpsPiece> into)
    {
        Item[] recipe = SelectRecipe(plot.Module, seed);
        uint rng = Hash((uint)seed, (uint)plot.Module, (uint)(plot.Ring * 197 + (int)MathF.Round(plot.X * 10f) * 13 + (int)MathF.Round(plot.Z * 10f)));
        float vSign = plot.Ring > 0 && (Hash((uint)seed, (uint)plot.Module, 97u) & 1u) != 0u ? -1f : 1f;
        for (int i = 0; i < recipe.Length; i++)
        {
            Item it = recipe[i];
            float du = it.Nested ? 0f : (Unit(ref rng) - 0.5f) * 2f * PropJitterM;
            float dv = it.Nested ? 0f : (Unit(ref rng) - 0.5f) * 2f * PropJitterM;
            float dy = it.Nested ? 0f : (Unit(ref rng) - 0.5f) * 2f * PropJitterDeg;
            float yawLocal = vSign < 0f ? Wrap(180f - it.Yaw) : it.Yaw;
            ToBase(in plot, it.U + du, it.V * vSign + dv, yawLocal + dy, out float x, out float z, out float yaw);
            if (ground != null && !PropFits(ground, it.Prop, x, z, yaw)) continue;
            if (!it.Nested && Clashes(into, it.Prop, x, z, yaw)) continue;
            into.Add(new OpsPiece(it.Prop, x, z, yaw));
        }
    }

    private static Item[] SelectRecipe(OpsModule module, int seed)
    {
        int idx = (int)module;
        Item[] alt = AltRecipes[idx];
        if (alt != null && (Hash((uint)seed, (uint)idx, 59u) & 1u) != 0u) return alt;
        return Recipes[idx];
    }

    /// <summary>Centroid of a plot's field-kit / cargo cluster in base space (clear of parked truck wheels).</summary>
    public static void CargoSpot(in OpsPlot plot, out float x, out float z) => ToBase(in plot, 10.2f, 0f, 0f, out x, out z, out _);

    /// <summary>Marks a plot while its truck is inbound (staged loose stores, no concrete apron) or renders charred rubble when destroyed.</summary>
    public static void Stores(in OpsPlot plot, bool lost, IOpsGround ground, List<OpsPiece> into)
    {
        if (lost)
        {
            float ruinYaw = Hash((uint)plot.Module, (uint)(int)MathF.Round(plot.X * 10f), 17u) % 360u;
            CargoSpot(in plot, out float rx, out float rz);
            Add(into, ground, OpsProp.RubbleCrater, rx, rz, ruinYaw);
            ToBase(in plot, 6.2f, -3.4f, 35f, out float dx, out float dz, out float dyaw);
            Add(into, ground, OpsProp.Drums, dx, dz, dyaw);
            ToBase(in plot, 6.4f, 4.2f, -20f, out float cx, out float cz, out float cyaw);
            Add(into, ground, OpsProp.CratesS, cx, cz, cyaw);
            return;
        }
        ToBase(in plot, 6.4f, -2.2f, 15f, out float x, out float z, out float yaw);
        Add(into, ground, OpsProp.Pallets, x, z, yaw);
        ToBase(in plot, 6.8f, 2.4f, 0f, out x, out z, out yaw);
        Add(into, ground, OpsProp.GearPile, x, z, yaw);
        ToBase(in plot, 10.8f, 0f, -90f, out x, out z, out yaw);
        Add(into, ground, OpsProp.TarpShade, x, z, yaw);
    }

    /// <summary>
    /// Emits the active subset of the 12 fixed localized field-work seats (L1: 0..3, L2: 0..7, L3: 0..11).
    /// Seat indices and positions never shift as Fortification upgrades or plots are added.
    /// </summary>
    public static void WorkSlots(IReadOnlyList<OpsPlot> plots, byte fortify, byte security, int seed, List<OpsWorkSlot> into)
    {
        into.Clear();
        if (fortify == 0 || plots == null || plots.Count == 0) return;
        int active = Math.Clamp(fortify * 4, 0, WorkSlotCount);
        for (int i = 0; i < active; i++)
            into.Add(FixedWorkSlots[i]);
    }

    /// <summary>
    /// Localized field works only (replaces the old walled 12-gon Perimeter). Core L3 never auto-fortifies;
    /// zero Gate, Watchtower, CheckpointHeavy, BarrierHesco6, HescoDivider, JerseyBarrier6, HubPad, or PlotApron emitted.
    /// Damaged bits 0..11 replace only that seat's work with local WreckedWall rubble.
    /// </summary>
    public static void FieldWorks(
        IReadOnlyList<OpsPlot> plots,
        byte core,
        byte fortify,
        byte security,
        IOpsGround ground,
        List<OpsPiece> into,
        ushort damagedMask = 0,
        int seed = 0)
    {
        if (plots == null || plots.Count == 0) return;
        if (security >= 2)
            Add(into, ground, OpsProp.RadarMastAd, 14.5f, 8.5f, 0f);
        if (fortify == 0) return;

        int active = Math.Clamp(fortify * 4, 0, WorkSlotCount);
        uint rng = Hash((uint)seed, (uint)fortify, (uint)security);
        for (int i = 0; i < active; i++)
        {
            OpsWorkSlot s = FixedWorkSlots[i];
            float jy = (Unit(ref rng) - 0.5f) * 6f;
            float yaw = Wrap(s.Yaw + jy);
            if (((damagedMask >> i) & 1) != 0)
            {
                Add(into, ground, OpsProp.WreckedWall, s.X, s.Z, yaw);
                continue;
            }

            if (i < 4)
            {
                // L1 localized field works: low sandbag arc / berm / scrap barricade + wire pickets spaced clear.
                OpsProp main = (i & 1) == 0 ? OpsProp.SandbagArc : OpsProp.ScrapBarricade;
                Add(into, ground, main, s.X, s.Z, yaw);
                Offset(s.X, s.Z, yaw, 0f, 3.0f, out float wx, out float wz);
                Add(into, ground, i < 2 ? OpsProp.Wire6 : OpsProp.Berm6, wx, wz, Wrap(yaw + 90f));
            }
            else if (i < 8)
            {
                // L2 localized HESCO revetment clusters (spaced >= 3.6 m apart so props never stack), plus flank camo screen on hub flanks.
                Add(into, ground, OpsProp.Hesco3, s.X, s.Z, yaw);
                Offset(s.X, s.Z, yaw, 3.6f, 0.8f, out float hx, out float hz);
                Add(into, ground, OpsProp.HescoCorner, hx, hz, Wrap(yaw + 90f));
                if (i == 4)
                {
                    Offset(s.X, s.Z, yaw, -3.6f, -1.6f, out float cx, out float cz);
                    Add(into, ground, OpsProp.CamoScreen, cx, cz, yaw);
                }
                else if (i == 5)
                {
                    Offset(s.X, s.Z, yaw, -2.4f, -3.8f, out float cx, out float cz);
                    Add(into, ground, OpsProp.CamoScreen, cx, cz, yaw);
                }
            }
            else
            {
                // L3 localized T-wall redoubt + guard bunker near CP (spaced cleanly, never a closed ring).
                Add(into, ground, OpsProp.Twall4, s.X, s.Z, yaw);
                Offset(s.X, s.Z, yaw, 4.4f, 0.4f, out float tx, out float tz);
                Add(into, ground, i == 8 ? OpsProp.BunkerGuard : OpsProp.TwallCorner, tx, tz, yaw);
            }
        }
    }

    /// <summary>
    /// Plans live defensive emplacement and escort defense vehicle slots at fixed alert hides around the camp.
    /// Stable counts: (0,0)->0, (1,0)->2, (2,1)->6, (3,3)->13; works even when Fortify==0 and Security&gt;0.
    /// </summary>
    public static void DefenseSlots(IReadOnlyList<OpsPlot> plots, byte fortify, byte security, List<OpsDefenseSlot> into)
    {
        into.Clear();
        if (fortify == 0 && security == 0) return;

        for (int i = 0; i < FixedDefenseSeats.Length; i++)
        {
            var seat = FixedDefenseSeats[i];
            bool include = seat.Kind switch
            {
                OpsDefenseKind.MgEmplacement => fortify >= 1,
                OpsDefenseKind.Aaa23mmEmplacement => seat.Src == OpsModule.HescoWalls ? fortify >= 2 : fortify >= 3,
                OpsDefenseKind.AtgmEmplacement => seat.Src == OpsModule.HescoWalls ? fortify >= 2 : fortify >= 3,
                OpsDefenseKind.ManpadsEmplacement => fortify >= 3,
                OpsDefenseKind.AaTruckEscort => security >= 1,
                OpsDefenseKind.RadarTruckEscort => security >= 2,
                OpsDefenseKind.SpaagEscort => security >= 3,
                _ => false,
            };
            if (include)
                into.Add(new OpsDefenseSlot(seat.Id, seat.Kind, seat.Src, seat.X, seat.Z, seat.Yaw));
        }
    }

    /// <summary>Where the module's truck parks on its dispersed pad.</summary>
    public static void TruckSpot(in OpsPlot plot, out float x, out float z, out float yaw) => ToBase(in plot, 0f, 0f, 0f, out x, out z, out yaw);

    /// <summary>Straight alignment point 22 m behind the pad (&gt; 10 m game pathfinder cache threshold).</summary>
    public static void Approach(in OpsPlot plot, out float x, out float z) => ToBase(in plot, 0f, -ApproachDistM, 0f, out x, out z, out _);

    /// <summary>Stop target right on the truck spot (straight 22 m leg from Approach).</summary>
    public static void ParkAim(in OpsPlot plot, out float x, out float z) => ToBase(in plot, 0f, 0f, 0f, out x, out z, out _);

    /// <summary>
    /// Where a truck is sent so that it comes to stand on its pad, <paramref name="ahead"/> metres past it: the game keeps
    /// every vehicle 2 m to the right of its goal.
    /// </summary>
    public static void DriveAim(in OpsPlot plot, float ahead, out float x, out float z) => ToBase(in plot, -2f * plot.Side, ahead, 0f, out x, out z, out _);

    /// <summary>
    /// How far past its pad a truck that stopped short of it is sent on its second go. The game counts a goal as reached from 5 m away and
    /// the truck then rolls on, further the faster it came: from afar it must aim short, as on the way in, from close by a little past the pad.
    /// </summary>
    public static float SecondGoAhead(float shortBy) => shortBy > 0f ? Math.Clamp(4.5f - 0.45f * shortBy, -4f, 4f) : 0f;

    /// <summary>Departure merge point 14 m ahead of the pad (&gt; 10 m game pathfinder cache threshold).</summary>
    public static void Merge(in OpsPlot plot, out float x, out float z) => ToBase(in plot, 0f, MergeDistM, 0f, out x, out z, out _);

    /// <summary>Fixed front departure track endpoint, independent of camp growth.</summary>
    public static void Exit(IReadOnlyList<OpsPlot> plots, out float x, out float z)
    {
        x = 0f;
        z = FrontExitZ;
    }

    /// <summary>
    /// Inbound route, a lane of its own for every plot: straight up behind it from the back of the camp, then 22 m along its heading.
    /// The game gives a vehicle full throttle when its goal lies over 60° off its nose, and drops a goal this near past 90°: out of a
    /// shared centre lane trucks had to turn up to 125° beside their pads and shot past them.
    /// </summary>
    public static void InboundWaypoints(IReadOnlyList<OpsPlot> plots, in OpsPlot plot, List<(float X, float Z)> into)
    {
        into.Clear();
        Approach(in plot, out float ax, out float az);
        ParkAim(in plot, out float px, out float pz);
        into.Add((ax, MathF.Min(RearStageZ, az - 30f)));
        into.Add((ax, az));
        into.Add((px, pz));
    }

    /// <summary>
    /// Branching dirt-track outbound route off the pad onto the front exit track:
    /// Merge -> BranchTrunk -> FrontLead -> Exit.
    /// </summary>
    public static void OutboundWaypoints(IReadOnlyList<OpsPlot> plots, in OpsPlot plot, List<(float X, float Z)> into)
    {
        into.Clear();
        Merge(in plot, out float mx, out float mz);
        float trunkZ = Math.Clamp(mz + 12f, -20f, FrontExitZ - 26f);
        into.Add((mx, mz));
        into.Add((plot.Ring == 0 ? 0f : plot.Side * 8f, trunkZ));
        into.Add((0f, MathF.Max(trunkZ + 14f, FrontExitZ - 14f)));
        into.Add((0f, FrontExitZ));
    }

    /// <summary>The launch rail of a launch complex (the ASAT lifts off here), in base space.</summary>
    public static void AsatRail(in OpsPlot plot, out float x, out float z)
    {
        const float railX = -1.28f, railZ = -2.85f;
        ToBase(in plot, 11.0f, 0f, 90f, out float ex, out float ez, out float yaw);
        float r = yaw * (MathF.PI / 180f), c = MathF.Cos(r), sn = MathF.Sin(r);
        x = ex + railX * c + railZ * sn;
        z = ez - railX * sn + railZ * c;
    }

    /// <summary>Centre of an air cell's landing pad, in base space.</summary>
    public static void LandingZone(in OpsPlot plot, out float x, out float z) => ToBase(in plot, 10.6f, 0f, 0f, out x, out z, out _);

    /// <summary>Axis-aligned bounding box enclosing all standing plots and their kit envelopes (with margin).</summary>
    public static void Bounds(IReadOnlyList<OpsPlot> plots, out float xl, out float xr, out float zr, out float zf)
    {
        xl = -26f; xr = 26f; zr = -28f; zf = 28f;
        if (plots == null) return;
        for (int p = 0; p < plots.Count; p++)
        {
            OpsPlot plot = plots[p];
            for (int c = 0; c < 4; c++)
            {
                float u = (c & 1) == 0 ? -MaxTruckHalfW - 2f : PlotU1 + 2f;
                float v = (c & 2) == 0 ? -PlotHalfV - 2f : PlotHalfV + 2f;
                ToBase(in plot, u, v, 0f, out float cx, out float cz, out _);
                xl = MathF.Min(xl, cx);
                xr = MathF.Max(xr, cx);
                zr = MathF.Min(zr, cz);
                zf = MathF.Max(zf, cz);
            }
        }
    }

    /// <summary>Plot space to base space: outward along +u*Side, forward along truck heading plot.Yaw.</summary>
    public static void ToBase(in OpsPlot plot, float u, float v, float yawDeg, out float x, out float z, out float yaw)
    {
        float s = plot.Side;
        float r = plot.Yaw * (MathF.PI / 180f), c = MathF.Cos(r), sn = MathF.Sin(r);
        float dx = s * u, dz = v;
        x = plot.X + dx * c + dz * sn;
        z = plot.Z - dx * sn + dz * c;
        yaw = Wrap(plot.Yaw + s * yawDeg);
    }

    /// <summary>A module's primary recipe as authored, for checks that recipes stay in their plot and apart.</summary>
    internal static void RecipeItems(OpsModule module, List<(OpsProp Prop, float U, float V, float Yaw, bool Nested)> into)
    {
        Item[] recipe = Recipes[(int)module];
        for (int i = 0; i < recipe.Length; i++) into.Add((recipe[i].Prop, recipe[i].U, recipe[i].V, recipe[i].Yaw, recipe[i].Nested));
    }

    /// <summary>The exact seeded recipe selected for <paramref name="module"/> (primary or alternate variant).</summary>
    internal static void RecipeItemsForSeed(OpsModule module, int seed, List<(OpsProp Prop, float U, float V, float Yaw, bool Nested)> into)
    {
        Item[] recipe = SelectRecipe(module, seed);
        for (int i = 0; i < recipe.Length; i++) into.Add((recipe[i].Prop, recipe[i].U, recipe[i].V, recipe[i].Yaw, recipe[i].Nested));
    }

    /// <summary>A module's alternate seeded recipe (if authored), for spacing and bounds verification.</summary>
    internal static bool AltRecipeItems(OpsModule module, List<(OpsProp Prop, float U, float V, float Yaw, bool Nested)> into)
    {
        Item[] alt = AltRecipes[(int)module];
        if (alt == null) return false;
        for (int i = 0; i < alt.Length; i++) into.Add((alt[i].Prop, alt[i].U, alt[i].V, alt[i].Yaw, alt[i].Nested));
        return true;
    }

    /// <summary>Half extents of a footprint turned by <paramref name="yawDeg"/>, along x and z.</summary>
    internal static void HalfExtents(OpsProp prop, float yawDeg, out float hx, out float hz)
    {
        (float w, float d) = Foot(prop);
        float r = yawDeg * (MathF.PI / 180f), c = MathF.Abs(MathF.Cos(r)), s = MathF.Abs(MathF.Sin(r));
        hx = 0.5f * (w * c + d * s);
        hz = 0.5f * (w * s + d * c);
    }

    /// <summary>Separating-axis test for two footprints (centre, yaw in degrees) on the ground plane.</summary>
    internal static bool Overlap(OpsProp a, float ax, float az, float ayaw, OpsProp b, float bx, float bz, float byaw, float slack = 0f)
    {
        (float aw, float ad) = Foot(a);
        (float bw, float bd) = Foot(b);
        Span<float> axes = stackalloc float[8];
        Axes(ayaw, axes.Slice(0, 4));
        Axes(byaw, axes.Slice(4, 4));
        float dx = bx - ax, dz = bz - az;
        for (int i = 0; i < 4; i++)
        {
            float nx = axes[i * 2], nz = axes[i * 2 + 1];
            float ra = Extent(aw, ad, axes.Slice(0, 4), nx, nz);
            float rb = Extent(bw, bd, axes.Slice(4, 4), nx, nz);
            if (MathF.Abs(dx * nx + dz * nz) >= ra + rb - slack) return false;
        }
        return true;
    }

    /// <summary>Pure parking OBB check supporting actual runtime vehicle dimensions (width/length).</summary>
    internal static bool FitsTruckPad(in OpsPlot plot, float x, float z, float yawDeg, float halfW, float halfL, float tolLat = 1.6f, float tolLon = 2.0f, float tolYawDeg = 35f)
    {
        float dyaw = MathF.Abs(DeltaAngle(yawDeg, plot.Yaw));
        if (dyaw > tolYawDeg) return false;
        float r = plot.Yaw * (MathF.PI / 180f), c = MathF.Cos(r), s = MathF.Sin(r);
        float dx = x - plot.X, dz = z - plot.Z;
        float lat = dx * c - dz * s;
        float lon = dx * s + dz * c;
        float maxLat = tolLat + MathF.Max(0f, MaxTruckHalfW - halfW);
        float maxLon = tolLon + MathF.Max(0f, MaxTruckHalfL - halfL);
        return MathF.Abs(lat) <= maxLat && MathF.Abs(lon) <= maxLon;
    }

    private static void Axes(float yawDeg, Span<float> into)
    {
        float r = yawDeg * (MathF.PI / 180f);
        into[0] = MathF.Cos(r);
        into[1] = -MathF.Sin(r);
        into[2] = MathF.Sin(r);
        into[3] = MathF.Cos(r);
    }

    private static float Extent(float w, float d, ReadOnlySpan<float> axes, float nx, float nz) =>
        w * 0.5f * MathF.Abs(axes[0] * nx + axes[1] * nz) + d * 0.5f * MathF.Abs(axes[2] * nx + axes[3] * nz);

    private static void Offset(float x, float z, float yawDeg, float right, float fwd, out float ox, out float oz)
    {
        float r = yawDeg * (MathF.PI / 180f), c = MathF.Cos(r), s = MathF.Sin(r);
        ox = x + right * c + fwd * s;
        oz = z - right * s + fwd * c;
    }

    private static bool Taken(IReadOnlyList<OpsPlot> existing, in OpsPlot candidate)
    {
        CargoSpot(in candidate, out float cx, out float cz);
        for (int i = 0; i < FixedDefenseSeats.Length; i++)
        {
            var seat = FixedDefenseSeats[i];
            float tdx = seat.X - candidate.X, tdz = seat.Z - candidate.Z;
            if (tdx * tdx + tdz * tdz < DefensePadSepM * DefensePadSepM) return true;
            float kdx = seat.X - cx, kdz = seat.Z - cz;
            if (kdx * kdx + kdz * kdz < DefenseKitSepM * DefenseKitSepM) return true;
        }
        for (int i = 0; i < existing.Count; i++)
        {
            OpsPlot e = existing[i];
            float tdx = e.X - candidate.X, tdz = e.Z - candidate.Z;
            if (tdx * tdx + tdz * tdz < TruckPadSepM * TruckPadSepM) return true;
            CargoSpot(in e, out float ex, out float ez);
            float pdx = ex - cx, pdz = ez - cz;
            if (pdx * pdx + pdz * pdz < MinPlotSeparationM * MinPlotSeparationM) return true;
        }
        return false;
    }

    private static bool PlotFits(IOpsGround ground, in OpsPlot plot, float truckHalfW, float truckHalfL)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int iu = 0; iu < 3; iu++)
        {
            for (int iv = 0; iv < 3; iv++)
            {
                float u = PlotU0 + (PlotU1 - PlotU0) * iu / 2f;
                float v = (iv - 1) * (PlotHalfV - 1f);
                ToBase(in plot, u, v, 0f, out float x, out float z, out _);
                if (!ground.TryHeight(x, z, out float y)) return false;
                lo = MathF.Min(lo, y);
                hi = MathF.Max(hi, y);
            }
        }
        if (hi - lo > MaxPlotSpreadM) return false;
        if (!ground.TryHeight(plot.X, plot.Z, out float yc)) return false;
        float tlo = yc, thi = yc;
        float hw = MathF.Max(TruckHalfW, truckHalfW);
        float hl = MathF.Max(TruckHalfL, truckHalfL);
        for (int i = 0; i < 4; i++)
        {
            ToBase(in plot, (i & 1) == 0 ? -hw : hw, (i & 2) == 0 ? -hl : hl, 0f, out float x, out float z, out _);
            if (!ground.TryHeight(x, z, out float y)) return false;
            tlo = MathF.Min(tlo, y);
            thi = MathF.Max(thi, y);
        }
        return thi - tlo <= MaxTruckSpreadM;
    }

    private static bool RoadSegmentClear(IOpsGround ground, float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az;
        float len = MathF.Sqrt(dx * dx + dz * dz);
        int steps = Math.Max(2, (int)MathF.Ceiling(len / 4f));
        float nx = len > 0.01f ? -dz / len : 1f;
        float nz = len > 0.01f ? dx / len : 0f;
        float prevL = float.NaN, prevR = float.NaN;
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            float x = ax + dx * t, z = az + dz * t;
            if (!ground.TryHeight(x - nx * 2.4f, z - nz * 2.4f, out float yl) ||
                !ground.TryHeight(x + nx * 2.4f, z + nz * 2.4f, out float yr)) return false;
            if (MathF.Abs(yl - yr) > MaxRoadStepM * 0.7f) return false;
            if (!float.IsNaN(prevL) && (MathF.Abs(yl - prevL) > MaxRoadStepM || MathF.Abs(yr - prevR) > MaxRoadStepM)) return false;
            prevL = yl;
            prevR = yr;
        }
        return true;
    }

    private static bool PropFits(IOpsGround ground, OpsProp prop, float x, float z, float yaw)
    {
        (float w, float d) = Foot(prop);
        float r = yaw * (MathF.PI / 180f), c = MathF.Cos(r), s = MathF.Sin(r);
        if (!ground.TryHeight(x, z, out float y0)) return false;
        float lo = y0, hi = y0;
        float maxSpread = IsGroundPad(prop) ? 1.8f : 1.4f;
        for (int i = 0; i < 4; i++)
        {
            float px = ((i & 1) == 0 ? -0.4f : 0.4f) * w, pz = ((i & 2) == 0 ? -0.4f : 0.4f) * d;
            if (!ground.TryHeight(x + px * c + pz * s, z - px * s + pz * c, out float y)) return false;
            lo = MathF.Min(lo, y);
            hi = MathF.Max(hi, y);
        }
        return hi - lo <= maxSpread;
    }

    private static void Add(List<OpsPiece> into, IOpsGround ground, OpsProp prop, float x, float z, float yaw)
    {
        if ((ground == null || PropFits(ground, prop, x, z, yaw)) && !Clashes(into, prop, x, z, yaw))
            into.Add(new OpsPiece(prop, x, z, Wrap(yaw)));
    }

    private static bool Clashes(List<OpsPiece> placed, OpsProp prop, float x, float z, float yaw)
    {
        bool pad = IsGroundPad(prop);
        for (int i = 0; i < placed.Count; i++)
        {
            OpsPiece p = placed[i];
            if (pad || IsGroundPad(p.Prop)) continue;
            // Fast bounding-radius reject before SAT.
            (float aw, float ad) = Foot(prop);
            (float bw, float bd) = Foot(p.Prop);
            float maxR = 0.5f * (aw + ad + bw + bd);
            float dx = p.X - x, dz = p.Z - z;
            if (dx * dx + dz * dz >= maxR * maxR) continue;
            if (Overlap(prop, x, z, yaw, p.Prop, p.X, p.Z, p.Yaw)) return true;
        }
        return false;
    }

    private static float Wrap(float deg)
    {
        deg %= 360f;
        return deg < 0f ? deg + 360f : deg;
    }

    private static float DeltaAngle(float a, float b)
    {
        float d = (a - b) % 360f;
        if (d > 180f) d -= 360f;
        else if (d < -180f) d += 360f;
        return d;
    }

    private static uint Hash(uint a, uint b, uint c)
    {
        uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u ^ c * 0xC2B2AE3Du;
        h ^= h >> 15;
        h *= 0x2C1B3C6Du;
        h ^= h >> 12;
        return h == 0 ? 1u : h;
    }

    private static float Unit(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0xFFFFFF) / 16777216f;
    }
}
