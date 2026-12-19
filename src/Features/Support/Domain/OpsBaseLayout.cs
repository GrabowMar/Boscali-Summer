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
    CamoScreen, FieldTable, GearPile, SandbagArc, ScrapBarricade, WaterPoint,
}

/// <summary>Ground under a base, in base space: x right, z towards the front, origin at the FOB centre hub.</summary>
internal interface IOpsGround
{
    /// <summary>Ground height, or false where nothing may stand: water, trees, roads, buildings, off the map.</summary>
    bool TryHeight(float x, float z, out float y);
}

/// <summary>Where a module stands: a radial plot pulled off the central hub (Ring 0) or concentric ring roads (Rings 1-2).</summary>
internal readonly struct OpsPlot
{
    public readonly OpsModule Module;
    /// <summary>0 = central command hub, 1 = inner ring, 2 = outer ring.</summary>
    public readonly sbyte Ring;
    /// <summary>-1 west semicircle (props extend left of truck), +1 east semicircle (props extend right of truck).</summary>
    public readonly sbyte Side;
    /// <summary>Truck pad centre in base space, metres from FOB centre (0, 0).</summary>
    public readonly float X;
    /// <summary>Truck pad centre in base space, metres from FOB centre (0, 0).</summary>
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

/// <summary>One planned live defense emplacement or escort vehicle slot around the FOB perimeter, in base space.</summary>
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
/// Procedural center-out radial FOB layout tuned for tight, realistic military compound density. A base founds with
/// the Command Post on a 25 m compacted-gravel central plaza at (0, 0) surrounded by a crushed-gravel ring road, then
/// grows tightly outward through radial bulldozed bays on Ring 1 (6 inner sectors) and Ring 2 (10 outer sectors),
/// separated by internal HESCO blast dividers and conex stacks. Fortifications wrap the grown silhouette in a flush,
/// continuous 12-sided perimeter wall (wire/berms -> HESCO bastions -> precast concrete T-walls + outer wire apron)
/// with watchtowers, guard pillboxes, heavy checkpoints, and live perimeter emplacements integrated onto the walls.
/// </summary>
internal static class OpsBaseLayout
{
    // Compact geometry in metres. Plot space: u away from ring road (0 on truck centre line), v forward along truck.
    public const float LaneHalf = 4.2f, TruckHalfW = 1.5f, TruckHalfL = 5f;
    public const float PlotU0 = 3.2f, PlotU1 = 18.0f, PlotHalfV = 9.0f;
    public const float Ring1RoadR = 17.5f, Ring1PadR = 22.0f;
    public const float Ring2RoadR = 45.0f, Ring2PadR = 49.5f;
    public const float HubTruckX = -6.8f, HubTruckZ = 0.0f;
    public const int WorkSlotCount = 12;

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

    private const float MaxPlotSpreadM = 2.5f, MaxTruckSpreadM = 0.95f, MaxRoadStepM = 2.2f;
    private const float PropJitterM = 0.22f, PropJitterDeg = 3.5f, PlotJitterDeg = 1.8f, MinPlotSeparationM = 17.0f;

    // Three seeded compound layout archetypes so each FOB has a distinct angular footprint while preserving clean spacing.
    // East (> 0) drives CCW (yaw = az - 90, side = +1); West (< 0) drives CW (yaw = az + 90, side = -1).
    private static readonly float[][] Ring1Archetypes =
    {
        new[] { 46f, -46f, 90f, -90f, 134f, -134f },   // 0: Symmetric Radial Bastion
        new[] { 39f, -39f, 84f, -84f, 132f, -132f },   // 1: Forward-Weighted Fire-Base
        new[] { 52f, -42f, 96f, -86f, 138f, -130f },   // 2: Staggered Tactical Compound
    };
    private static readonly float[][] Ring2Archetypes =
    {
        new[] { 24f, -24f, 57f, -57f, 90f, -90f, 123f, -123f, 156f, -156f },
        new[] { 22f, -22f, 52f, -52f, 86f, -86f, 120f, -120f, 152f, -152f },
        new[] { 26f, -22f, 60f, -54f, 94f, -88f, 127f, -120f, 158f, -152f },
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

    /// <summary>Ground footprint, width along the prop's x by depth along its z, guy lines and wire included
    /// (measured off the built art: props.json beside the prop sources in the nomodkit Support assets).</summary>
    private static readonly (float W, float D)[] Feet =
    {
        (4.5f, 6.24f), (6.5f, 7.24f), (8.5f, 8.24f), (9.94f, 7.4f), (12.22f, 8.4f), (12.44f, 8.0f), (6.0f, 5.0f), (5.64f, 4.64f),
        (2.22f, 0.38f), (3.88f, 0.38f), (2.24f, 2.0f), (3.32f, 1.12f), (2.22f, 2.22f), (6.0f, 2.38f), (0.86f, 6.08f), (2.8f, 2.9f), (4.18f, 4.78f), (11.12f, 4.02f), (3.0f, 3.3f), (9.02f, 7.84f),
        (3.04f, 1.24f), (7.1f, 5.72f), (2.7f, 8.14f), (4.58f, 3.22f), (4.8f, 0.9f), (0.82f, 1.34f), (2.24f, 1.9f), (3.98f, 1.18f), (1.8f, 1.4f), (2.66f, 2.36f),
        (5.58f, 5.94f), (3.16f, 4.54f), (8.02f, 6.94f), (1.62f, 1.5f), (2.86f, 4.46f), (2.9f, 5.06f), (4.88f, 5.54f),
        (5.04f, 12.9f), (9.02f, 3.32f), (5.3f, 6.14f), (3.16f, 3.76f), (1.48f, 1.18f), (1.84f, 1.82f),
        (20.10f, 20.10f), (13.0f, 7.4f), (14.36f, 14.14f), (4.16f, 1.36f), (2.7f, 2.9f), (7.88f, 6.02f), (3.8f, 4.08f), (2.0f, 3.08f), (11.96f, 4.3f), (10.46f, 10.28f), (6.02f, 1.22f), (3.4f, 3.2f),
        (7.22f, 12.34f), (20.52f, 18.58f), (7.64f, 1.1f), (6.16f, 6.24f), (5.94f, 0.64f),
        (6.26f, 4.68f), (8.10f, 5.08f), (6.00f, 4.00f), (5.40f, 3.60f), (6.36f, 5.72f), (4.18f, 2.90f),
        (4.8f, 1.8f),   // CamoScreen
        (2.2f, 1.6f),   // FieldTable
        (2.4f, 2.0f),   // GearPile
        (3.6f, 2.2f),   // SandbagArc
        (4.6f, 1.2f),   // ScrapBarricade
        (2.4f, 2.4f),   // WaterPoint
    };

    private readonly struct Item
    {
        public readonly OpsProp Prop;
        public readonly float U, V, Yaw;
        /// <summary>Sits on or under its neighbour (a radio under a tarp, or a ground mat under structures); kept out of the overlap rule.</summary>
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

    // Compact recipes in plot space, by module (0..23). Yaw 0 faces +V, 90 faces outward (+U), -90 faces inward (-U).
    // Everything non-nested stays strictly inside u in [3.2, 18.0], v in [-9.0, +9.0] and >= 0.8 m apart.
    private static readonly Item[][] Recipes =
    {
        // 0 Command post: central courtyard CP tent under its net, flagpole dead centre (u=6.8 -> x=0,z=0), comms masts, radio, genset.
        new[]
        {
            new Item(OpsProp.TentLNet, 13.5f, 0f, -90f), new Item(OpsProp.Flagpole, 6.8f, 0f, 0f),
            new Item(OpsProp.MastWhips, 5.2f, -6.2f, 0f), new Item(OpsProp.TableRadio, 4.3f, 2.4f, -90f),
            new Item(OpsProp.Genset, 5.2f, 7.6f, 0f), new Item(OpsProp.LightPole, 10.4f, 8.0f, 0f),
            new Item(OpsProp.Jerrycans, 16.8f, -7.8f, 20f), new Item(OpsProp.Sandbag2, 4.0f, -1.2f, 90f),
        },
        // 1 Logistics hub: armored JP-8 fuel farm, twin ISO conex stack, ammo dump, pallets, drums & floodlight.
        new[]
        {
            new Item(OpsProp.FuelFarm, 14.2f, -5.2f, 0f), new Item(OpsProp.ConexStack, 14.2f, 5.2f, 0f),
            new Item(OpsProp.AmmoRows, 6.6f, -5.6f, 90f), new Item(OpsProp.Pallets, 5.8f, 5.6f, 0f),
            new Item(OpsProp.Pallets, 5.8f, 7.8f, 0f), new Item(OpsProp.Drums, 5.2f, 0.8f, 0f),
            new Item(OpsProp.LightPole, 9.6f, 0.0f, 0f),
        },
        // 2 Fortified FOB (Core L3 HQ complex): hardened concrete command bunker, HESCO corners, MG nest, generator.
        new[]
        {
            new Item(OpsProp.BunkerCmd, 11.8f, 0f, -90f), new Item(OpsProp.HescoCorner, 4.8f, 6.8f, 0f),
            new Item(OpsProp.HescoCorner, 4.8f, -6.8f, 90f), new Item(OpsProp.CratesS, 5.2f, 0f, 90f),
            new Item(OpsProp.Genset, 11.8f, -7.3f, 0f), new Item(OpsProp.LightPole, 10.2f, 7.2f, 0f),
            new Item(OpsProp.MgNest, 16.3f, 6.8f, 90f),
        },
        // 3 Battery: blast wall by the gun truck, ammunition under a net, the aiming circle.
        new[]
        {
            new Item(OpsProp.Sandbag4, 4.0f, 1.0f, 90f), new Item(OpsProp.CratesS, 6.4f, -5.4f, 0f),
            new Item(OpsProp.CratesS, 6.4f, 5.8f, 15f), new Item(OpsProp.TarpShade, 9.2f, 0.8f, 90f),
            new Item(OpsProp.TableRadio, 9.2f, 0.8f, -90f, true), new Item(OpsProp.AimingCircle, 10.2f, 7.8f, 0f),
            new Item(OpsProp.Jerrycans, 5.2f, -8.0f, 30f), new Item(OpsProp.NetSmall, 15.2f, -3.2f, 90f),
            new Item(OpsProp.AmmoRows, 15.2f, -3.2f, 90f, true),
        },
        // 4 Fire direction: FDC tent, whip mast, generator, sandbagged corners.
        new[]
        {
            new Item(OpsProp.TentMNet, 11.1f, 0f, -90f), new Item(OpsProp.MastWhips, 4.9f, 6.6f, 0f),
            new Item(OpsProp.Genset, 5.2f, -6.5f, 90f), new Item(OpsProp.SandbagCorner, 16.5f, 7.2f, 0f),
            new Item(OpsProp.SandbagCorner, 16.5f, -7.2f, 90f), new Item(OpsProp.CableDrums, 5.2f, 0.2f, 0f),
        },
        // 5 Precision cell: counter-battery radar, blast wall, guided-round stock.
        new[]
        {
            new Item(OpsProp.RadarTrailer, 8.6f, 1.2f, 0f), new Item(OpsProp.Hesco3, 14.5f, 1.2f, 90f),
            new Item(OpsProp.AmmoRows, 10.6f, -6.2f, 0f), new Item(OpsProp.CratesS, 6.0f, 6.6f, 20f),
            new Item(OpsProp.MastWhips, 15.0f, 6.4f, 0f),
        },
        // 6 Ground station: hardened C4ISR comms shelter, dishes, LPDA mast, genset.
        new[]
        {
            new Item(OpsProp.CommsShelter, 14.2f, -5.4f, 0f), new Item(OpsProp.DishTrailer, 7.0f, -3.0f, 0f),
            new Item(OpsProp.DishTripod, 5.8f, 6.8f, 200f), new Item(OpsProp.Genset, 6.0f, 2.2f, 90f),
            new Item(OpsProp.MastLpda, 14.2f, 2.2f, 0f),
        },
        // 7 Tracking array: search radar, lattice relay mast, ops tent.
        new[]
        {
            new Item(OpsProp.RadarTrailer, 5.8f, -5.2f, 0f), new Item(OpsProp.MastLattice, 13.8f, -4.6f, 0f),
            new Item(OpsProp.TentM, 7.1f, 4.8f, -90f), new Item(OpsProp.Genset, 15.5f, 6.8f, 0f),
        },
        // 8 Launch complex: the ASAT erector on its blast plate, propellant in a revetment.
        new[]
        {
            new Item(OpsProp.AsatErector, 11.4f, 0f, 90f), new Item(OpsProp.PropellantTanks, 11.4f, -6.8f, 0f),
            new Item(OpsProp.Sandbag4, 3.6f, 0f, 90f), new Item(OpsProp.Windsock, 5.2f, 6.8f, 0f),
            new Item(OpsProp.LightPole, 4.6f, -7.6f, 0f),
        },
        // 9 EW detachment: trailer jammer and the operators' shade by the jammer truck.
        new[]
        {
            new Item(OpsProp.JammerTrailer, 9.8f, -2.5f, 0f), new Item(OpsProp.MastWhips, 14.8f, 5.2f, 0f),
            new Item(OpsProp.TarpShade, 7.6f, 5.8f, 0f), new Item(OpsProp.TableRadio, 7.6f, 5.8f, 180f, true),
            new Item(OpsProp.Genset, 4.8f, -7.2f, 90f), new Item(OpsProp.CableDrums, 15.4f, -3.5f, 30f),
        },
        // 10 Network cell: intrusion shelter, lattice relay mast, genset.
        new[]
        {
            new Item(OpsProp.ShelterIso, 9.5f, -0.5f, 90f), new Item(OpsProp.MastLattice, 13.8f, 5.2f, 0f),
            new Item(OpsProp.Genset, 5.6f, 6.6f, 0f), new Item(OpsProp.CableDrums, 5.4f, -6.4f, 0f),
            new Item(OpsProp.TarpShade, 12.2f, -6.4f, 0f),
        },
        // 11 Data center: C4ISR stacked shelter complex, secondary ISO shelter, fuel bladder, dual gensets, cables.
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.8f, 5.2f, 0f), new Item(OpsProp.ShelterIso, 5.4f, 3.6f, 0f),
            new Item(OpsProp.Bladder, 13.4f, -5.2f, 0f), new Item(OpsProp.Genset, 5.6f, -5.0f, 0f),
            new Item(OpsProp.Genset, 5.6f, -7.4f, 0f), new Item(OpsProp.CableDrums, 10.2f, 0.2f, 0f),
        },
        // 12 Team hide: camo tent, stores, sandbag firing corner.
        new[]
        {
            new Item(OpsProp.TentMNet, 11.4f, 0f, -90f), new Item(OpsProp.CratesS, 6.0f, -6.4f, 0f),
            new Item(OpsProp.Jerrycans, 5.8f, 6.5f, 0f), new Item(OpsProp.Sandbag2, 16.2f, 7.2f, 0f),
        },
        // 13 Air cell: AM-2 matting helipad, FARP refueling skid, windsock, floodlight, ordnance stores.
        new[]
        {
            new Item(OpsProp.HelipadMat, 10.6f, 0f, 0f, true), new Item(OpsProp.HeliPadFuel, 6.2f, -6.8f, 0f),
            new Item(OpsProp.Windsock, 5.2f, 6.6f, 0f), new Item(OpsProp.LightPole, 15.8f, 7.4f, 0f),
            new Item(OpsProp.CratesS, 14.8f, -7.8f, 0f), new Item(OpsProp.Jerrycans, 16.6f, 0f, 0f),
        },
        // 14 Strike cell: netted ops tent, demolition stores, sandbag corners.
        new[]
        {
            new Item(OpsProp.TentLNet, 13.2f, 0f, -90f), new Item(OpsProp.CratesS, 4.8f, -5.6f, 90f),
            new Item(OpsProp.CratesS, 4.8f, 5.6f, 90f), new Item(OpsProp.Sandbag2, 11.4f, -8.0f, 0f),
            new Item(OpsProp.Sandbag2, 11.4f, 8.0f, 0f),
        },
        // 15 Aid station: aid tent, medical stores, generator, floodlight.
        new[]
        {
            new Item(OpsProp.TentM, 11.2f, 0f, -90f), new Item(OpsProp.CratesS, 6.0f, -6.4f, 0f),
            new Item(OpsProp.Jerrycans, 5.6f, 6.5f, 0f), new Item(OpsProp.Genset, 16.2f, 6.6f, 90f),
            new Item(OpsProp.Sandbag2, 16.4f, -7.2f, 0f), new Item(OpsProp.LightPole, 10.2f, 7.8f, 0f),
        },
        // 16 Flight school: netted classroom tent, briefing radio, whip mast, generator.
        new[]
        {
            new Item(OpsProp.TentLNet, 13.2f, 0f, -90f), new Item(OpsProp.TableRadio, 4.8f, 1.5f, -90f),
            new Item(OpsProp.MastWhips, 5.4f, 6.2f, 0f), new Item(OpsProp.CratesS, 5.0f, -6.0f, 90f),
            new Item(OpsProp.Genset, 15.8f, -7.6f, 0f), new Item(OpsProp.LightPole, 10.4f, 8.0f, 0f),
        },
        // 17 Tactics cell: dual EW shelters, lattice mast, dish, generator.
        new[]
        {
            new Item(OpsProp.ShelterIso, 9.6f, 0.5f, 90f), new Item(OpsProp.ShelterIso, 9.6f, 4.5f, 90f),
            new Item(OpsProp.MastLattice, 13.6f, -5.2f, 0f), new Item(OpsProp.DishTripod, 16.5f, 1.2f, 200f),
            new Item(OpsProp.Genset, 5.2f, -6.8f, 90f), new Item(OpsProp.CableDrums, 16.2f, 6.4f, 0f),
        },
        // 18 PerimeterWire (Fortification L1) alt: field engineering post, HESCO divider, enhanced barrier stores.
        new[]
        {
            new Item(OpsProp.HescoDivider, 16.8f, 0f, 90f), new Item(OpsProp.TarpShade, 9.4f, 0f, 90f),
            new Item(OpsProp.TableRadio, 9.4f, 0f, -90f, true), new Item(OpsProp.Pallets, 5.8f, -6.6f, 0f),
            new Item(OpsProp.CratesS, 6.0f, 6.6f, 0f), new Item(OpsProp.CableDrums, 13.2f, -5.8f, 0f),
            new Item(OpsProp.ScrapBarricade, 13.4f, 6.8f, 0f),
        },
        // 19 HescoWalls (Fortification L2) alt: combat engineer bastion with guard pillbox, enhanced ammo.
        new[]
        {
            new Item(OpsProp.BunkerGuard, 15.2f, 0f, 90f), new Item(OpsProp.Watchtower, 14.8f, 6.2f, 90f),
            new Item(OpsProp.HescoCorner, 4.8f, 6.6f, 0f), new Item(OpsProp.HescoCorner, 4.8f, -6.6f, 90f),
            new Item(OpsProp.TentM, 9.6f, -5.0f, 0f), new Item(OpsProp.AmmoRows, 8.8f, 3.2f, 0f),
            new Item(OpsProp.FieldTable, 15.4f, -6.6f, 0f),
        },
        // 20 HardenedBastion (Fortification L3) alt: armored motor pool & field-repair bastion with guard pillbox, ammo & light tower.
        new[]
        {
            new Item(OpsProp.MotorPool, 13.5f, -5.0f, 0f), new Item(OpsProp.BunkerGuard, 14.6f, 5.4f, 90f),
            new Item(OpsProp.AmmoRows, 6.2f, -5.6f, 0f), new Item(OpsProp.HescoCorner, 5.2f, 6.8f, 0f),
            new Item(OpsProp.Genset, 6.0f, 1.8f, 0f), new Item(OpsProp.LightTower, 9.6f, 5.4f, 0f),
            new Item(OpsProp.WreckedWall, 13.5f, 0f, 0f),
        },
        // 21 ShoradPost (Security L1) alt: AA gun revetment, ammo point, spotting post.
        new[]
        {
            new Item(OpsProp.RevetmentU, 13.4f, 0f, 90f), new Item(OpsProp.AmmoRows, 6.0f, -6.8f, 0f),
            new Item(OpsProp.Sandbag4, 4.2f, 6.4f, 90f), new Item(OpsProp.TableRadio, 6.8f, 6.8f, -90f),
            new Item(OpsProp.Jerrycans, 5.8f, 0.5f, 0f), new Item(OpsProp.LightPole, 14.2f, 7.4f, 0f),
            new Item(OpsProp.GearPile, 5.8f, 0.5f, 0f),
        },
        // 22 SamRadarScreen (Security L2) alt: air-defense radar mast, fire-control shelter, tracking radar.
        new[]
        {
            new Item(OpsProp.RadarMastAd, 15.8f, 5.8f, 0f), new Item(OpsProp.RadarTrailer, 9.8f, 4.6f, 0f),
            new Item(OpsProp.ShelterIso, 12.2f, -5.6f, 90f), new Item(OpsProp.Genset, 5.6f, -6.8f, 0f),
            new Item(OpsProp.CableDrums, 5.4f, 6.2f, 0f), new Item(OpsProp.Hesco3, 16.8f, -0.5f, 90f),
            new Item(OpsProp.RadarMastAd, 14.8f, 5.2f, 0f),
        },
        // 23 CramAirShield (Security L3) alt: heavy concrete revetment, secondary IADS radar tower, dual gensets.
        new[]
        {
            new Item(OpsProp.RevetmentHeavy, 12.8f, 0f, 90f), new Item(OpsProp.RadarMastAd, 5.0f, -7.2f, 0f),
            new Item(OpsProp.Genset, 11.8f, -7.6f, 0f), new Item(OpsProp.Genset, 11.8f, 7.6f, 0f),
            new Item(OpsProp.LightTower, 4.9f, 7.2f, 0f), new Item(OpsProp.CableDrums, 4.8f, 0f, 0f),
            new Item(OpsProp.WaterPoint, 12.8f, 0f, 0f),
        },
    };
        new[]
        {
            new Item(OpsProp.HescoDivider, 16.8f, 0f, 90f), new Item(OpsProp.TarpShade, 9.4f, 0f, 90f),
            new Item(OpsProp.TableRadio, 9.4f, 0f, -90f, true), new Item(OpsProp.Pallets, 5.8f, -6.6f, 0f),
            new Item(OpsProp.CratesS, 6.0f, 6.6f, 0f), new Item(OpsProp.CableDrums, 13.2f, -5.8f, 0f),
            new Item(OpsProp.LightPole, 13.4f, 6.8f, 0f),
        },
        // 19 HescoWalls (Fortification L2): combat engineer bastion with guard pillbox, watchtower, ammo.
        new[]
        {
            new Item(OpsProp.BunkerGuard, 15.2f, 0f, 90f), new Item(OpsProp.Watchtower, 14.8f, 6.2f, 90f),
            new Item(OpsProp.HescoCorner, 4.8f, 6.8f, 0f), new Item(OpsProp.HescoCorner, 4.8f, -6.8f, 90f),
            new Item(OpsProp.TentS, 9.6f, -5.0f, 0f), new Item(OpsProp.AmmoRows, 8.8f, 3.2f, 0f),
            new Item(OpsProp.LightPole, 15.4f, -6.6f, 0f),
        },
        // 20 HardenedBastion (Fortification L3): armored motor pool & field-repair bastion with guard pillbox, ammo & light tower.
        new[]
        {
            new Item(OpsProp.MotorPool, 13.5f, -5.0f, 0f), new Item(OpsProp.BunkerGuard, 14.6f, 5.4f, 90f),
            new Item(OpsProp.AmmoRows, 6.2f, -5.6f, 0f), new Item(OpsProp.HescoCorner, 5.2f, 6.8f, 0f),
            new Item(OpsProp.Genset, 6.0f, 1.8f, 0f), new Item(OpsProp.LightTower, 9.6f, 5.4f, 0f),
        },
        // 21 ShoradPost (Security L1): AA gun revetment, ammo point, spotting post.
        new[]
        {
            new Item(OpsProp.RevetmentU, 13.4f, 0f, 90f), new Item(OpsProp.AmmoRows, 6.0f, -6.8f, 0f),
            new Item(OpsProp.Sandbag4, 4.2f, 6.4f, 90f), new Item(OpsProp.TableRadio, 6.8f, 6.8f, -90f),
            new Item(OpsProp.Jerrycans, 5.8f, 0.5f, 0f), new Item(OpsProp.LightPole, 14.2f, 7.4f, 0f),
        },
        // 22 SamRadarScreen (Security L2): air-defense radar mast, fire-control shelter, tracking radar.
        new[]
        {
            new Item(OpsProp.RadarMastAd, 15.8f, 5.8f, 0f), new Item(OpsProp.RadarTrailer, 9.8f, 4.6f, 0f),
            new Item(OpsProp.ShelterIso, 12.2f, -5.6f, 90f), new Item(OpsProp.Genset, 5.6f, -6.8f, 0f),
            new Item(OpsProp.CableDrums, 5.4f, 6.2f, 0f), new Item(OpsProp.Hesco3, 16.8f, -0.5f, 90f),
        },
        // 23 CramAirShield (Security L3): heavy concrete revetment, secondary IADS radar tower, dual gensets.
        new[]
        {
            new Item(OpsProp.RevetmentHeavy, 12.8f, 0f, 90f), new Item(OpsProp.RadarMastAd, 5.0f, -7.2f, 0f),
            new Item(OpsProp.Genset, 11.8f, -7.6f, 0f), new Item(OpsProp.Genset, 11.8f, 7.6f, 0f),
            new Item(OpsProp.LightTower, 4.9f, 7.2f, 0f), new Item(OpsProp.CableDrums, 4.8f, 0f, 0f),
        },
    };

    // Alternate seeded recipes for major modules so different FOBs vary their silhouettes & equipment mix.
    // Null entries reuse the primary recipe (still eligible for deterministic V-mirroring on Ring 1/2).
    private static readonly Item[][] AltRecipes =
    {
        null, // 0 CommandPost (always keeps signature central netted CP tent + flagpole)
        // 1 LogisticsHub alt: open steel-frame motor pool + fuel bladder + ammo dump + pallets & crates.
        new[]
        {
            new Item(OpsProp.MotorPool, 13.4f, -5.2f, 0f), new Item(OpsProp.Bladder, 13.8f, 5.4f, 0f),
            new Item(OpsProp.AmmoRows, 6.0f, 4.6f, 90f), new Item(OpsProp.Pallets, 5.6f, -5.4f, 0f),
            new Item(OpsProp.Drums, 5.2f, -1.0f, 0f), new Item(OpsProp.CratesS, 6.0f, -7.8f, 0f),
        },
        // 2 FortifiedFob alt: stacked C4ISR comms shelter + perimeter pillbox + HESCO corners + MG nest + genset.
        new[]
        {
            new Item(OpsProp.CommsShelter, 14.0f, -4.4f, 0f), new Item(OpsProp.BunkerGuard, 14.4f, 5.2f, 90f),
            new Item(OpsProp.HescoCorner, 5.0f, 6.6f, 0f), new Item(OpsProp.HescoCorner, 5.0f, -6.6f, 90f),
            new Item(OpsProp.MgNest, 6.4f, 0.2f, 90f), new Item(OpsProp.Genset, 9.5f, 7.2f, 0f),
            new Item(OpsProp.LightPole, 9.0f, -7.8f, 0f),
        },
        // 3 Battery alt: heavy U-revetment, fire-direction shade & ammo dump.
        new[]
        {
            new Item(OpsProp.RevetmentU, 12.6f, 3.6f, 90f), new Item(OpsProp.AmmoRows, 13.0f, -5.6f, 0f),
            new Item(OpsProp.TarpShade, 6.6f, -5.4f, 0f), new Item(OpsProp.TableRadio, 6.6f, -5.4f, -90f, true),
            new Item(OpsProp.Sandbag4, 4.2f, 2.5f, 90f), new Item(OpsProp.AimingCircle, 5.6f, 7.4f, 0f),
        },
        // 4 Fire direction alt: open FDC tent, smoke generator, enhanced whip mast.
        new[]
        {
            new Item(OpsProp.TentMNet, 11.1f, 0f, -90f), new Item(OpsProp.MastWhips, 4.9f, 6.6f, 0f),
            new Item(OpsProp.Genset, 5.2f, -6.5f, 90f), new Item(OpsProp.SandbagCorner, 16.5f, 7.2f, 0f),
            new Item(OpsProp.SandbagCorner, 16.5f, -7.2f, 90f), new Item(OpsProp.CableDrums, 5.2f, 0.2f, 0f),
            new Item(OpsProp.TableRadio, 9.2f, 0.8f, -90f, true),
        },
        // 5 Precision cell alt: guided-radar setup, blast shield, targeting scope.
        new[]
        {
            new Item(OpsProp.RadarTrailer, 8.6f, 1.2f, 0f), new Item(OpsProp.Hesco3, 14.5f, 1.2f, 90f),
            new Item(OpsProp.AimingCircle, 10.6f, 7.8f, 0f), new Item(OpsProp.CratesS, 6.0f, 6.6f, 20f),
            new Item(OpsProp.MastWhips, 15.0f, 6.4f, 0f), new Item(OpsProp.TableRadio, 9.2f, 2.4f, -90f, true),
        },
        // 6 Ground station alt: open comms shelter, satellite dishes, LPDA mast, enhanced genset.
        new[]
        {
            new Item(OpsProp.CommsShelter, 14.2f, -5.4f, 0f), new Item(OpsProp.DishTrailer, 7.0f, -3.0f, 0f),
            new Item(OpsProp.DishTripod, 5.8f, 6.8f, 200f), new Item(OpsProp.Genset, 6.0f, 2.2f, 90f),
            new Item(OpsProp.MastLpda, 14.2f, 2.2f, 0f), new Item(OpsProp.TableRadio, 4.3f, 2.4f, -90f),
        },
        // 7 Tracking array alt: search radar, lattice relay mast, larger ops tent.
        new[]
        {
            new Item(OpsProp.RadarTrailer, 5.8f, -5.2f, 0f), new Item(OpsProp.MastLattice, 13.8f, -4.6f, 0f),
            new Item(OpsProp.TentL, 7.1f, 4.8f, -90f), new Item(OpsProp.Genset, 15.5f, 6.8f, 0f),
            new Item(OpsProp.TableRadio, 4.8f, 1.5f, -90f), new Item(OpsProp.AmmoRows, 15.2f, -3.2f, 90f),
        },
        // 8 Launch complex alt: ASAT erector with revised propellant layout, additional sensors.
        new[]
        {
            new Item(OpsProp.AsatErector, 11.4f, 0f, 90f), new Item(OpsProp.PropellantTanks, 11.4f, -6.8f, 0f),
            new Item(OpsProp.Sandbag4, 3.6f, 0f, 90f), new Item(OpsProp.Windsock, 5.2f, 6.8f, 0f),
            new Item(OpsProp.LightPole, 4.6f, -7.6f, 0f), new Item(OpsProp.RadarMastAd, 11.0f, 0f, 90f),
        },
        // 9 EwDetachment alt: C4ISR comms shelter + jammer trailer + whip mast + genset + cable drums.
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.8f, 5.0f, 0f), new Item(OpsProp.JammerTrailer, 8.6f, -4.4f, 0f),
            new Item(OpsProp.MastWhips, 14.8f, -4.4f, 0f), new Item(OpsProp.Genset, 5.4f, 5.4f, 0f),
            new Item(OpsProp.CableDrums, 5.4f, 0.6f, 0f),
        },
        // 10 Network cell alt: intrusion shelter, lattice relay mast, enhanced genset, cable drums.
        new[]
        {
            new Item(OpsProp.ShelterIso, 9.5f, -0.5f, 90f), new Item(OpsProp.MastLattice, 13.8f, 5.2f, 0f),
            new Item(OpsProp.Genset, 5.6f, 6.6f, 0f), new Item(OpsProp.CableDrums, 5.4f, -6.4f, 0f),
            new Item(OpsProp.TarpShade, 12.2f, -6.4f, 0f), new Item(OpsProp.TableRadio, 7.6f, 5.8f, 180f, true),
        },
        // 11 Data center alt: C4ISR stacked shelter complex, secondary ISO shelter, fuel bladder, dual gensets.
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.8f, 5.2f, 0f), new Item(OpsProp.ShelterIso, 5.4f, 3.6f, 0f),
            new Item(OpsProp.Bladder, 13.4f, -5.2f, 0f), new Item(OpsProp.Genset, 5.6f, -5.0f, 0f),
            new Item(OpsProp.Genset, 5.6f, -7.4f, 0f), new Item(OpsProp.CableDrums, 10.2f, 0.2f, 0f),
            new Item(OpsProp.TableRadio, 6.6f, 3.6f, 0f, true),
        },
        // 12 TeamHide alt: compact tent + operator tarp + netted stash + sandbag corner.
        new[]
        {
            new Item(OpsProp.TentS, 13.6f, 4.4f, -90f), new Item(OpsProp.TarpShade, 11.8f, -5.0f, 0f),
            new Item(OpsProp.TableRadio, 11.8f, -5.0f, 180f, true), new Item(OpsProp.CratesS, 5.4f, -6.2f, 90f),
            new Item(OpsProp.Jerrycans, 5.2f, 0.6f, 0f), new Item(OpsProp.SandbagCorner, 5.8f, 6.8f, 0f),
            new Item(OpsProp.LightPole, 16.8f, -0.8f, 0f),
        },
        // 13 Air cell alt: AM-2 matting helipad, FARP refueling skid, enhanced windsock, floodlight, ordnance stores.
        new[]
        {
            new Item(OpsProp.HelipadMat, 10.6f, 0f, 0f, true), new Item(OpsProp.HeliPadFuel, 6.2f, -6.8f, 0f),
            new Item(OpsProp.Windsock, 5.2f, 6.6f, 0f), new Item(OpsProp.LightPole, 15.8f, 7.4f, 0f),
            new Item(OpsProp.CratesS, 14.8f, -7.8f, 0f), new Item(OpsProp.Jerrycans, 16.6f, 0f, 0f),
            new Item(OpsProp.TableRadio, 5.2f, 1.5f, -90f),
        },
        // 14 Strike cell alt: netted ops tent, enhanced demolition stores, additional sandbag corners.
        new[]
        {
            new Item(OpsProp.TentLNet, 13.2f, 0f, -90f), new Item(OpsProp.CratesS, 4.8f, -5.6f, 90f),
            new Item(OpsProp.CratesS, 4.8f, 5.6f, 90f), new Item(OpsProp.Sandbag2, 11.4f, -8.0f, 0f),
            new Item(OpsProp.Sandbag2, 11.4f, 8.0f, 0f), new Item(OpsProp.GearPile, 11.4f, 0f, 0f),
        },
        // 15 Aid station alt: aid tent, medical stores, generator, floodlight, enhanced layout.
        new[]
        {
            new Item(OpsProp.TentM, 11.2f, 0f, -90f), new Item(OpsProp.CratesS, 6.0f, -6.4f, 0f),
            new Item(OpsProp.Jerrycans, 5.6f, 6.5f, 0f), new Item(OpsProp.Genset, 16.2f, 6.6f, 90f),
            new Item(OpsProp.Sandbag2, 16.4f, -7.2f, 0f), new Item(OpsProp.LightPole, 10.2f, 7.8f, 0f),
            new Item(OpsProp.FieldTable, 11.2f, 0f, 0f),
        },
        // 16 Flight school alt: netted classroom tent, briefing radio, enhanced whip mast, generator.
        new[]
        {
            new Item(OpsProp.TentLNet, 13.2f, 0f, -90f), new Item(OpsProp.TableRadio, 4.8f, 1.5f, -90f),
            new Item(OpsProp.MastWhips, 5.4f, 6.2f, 0f), new Item(OpsProp.CratesS, 5.0f, -6.0f, 90f),
            new Item(OpsProp.Genset, 15.8f, -7.6f, 0f), new Item(OpsProp.LightPole, 10.4f, 8.0f, 0f),
        },
        null, null, null, null, null, null, null, null,
        // 20 HardenedBastion alt: conex armored stores + guard bunker + T-wall corner + ammo + genset + light tower.
        new[]
        {
            new Item(OpsProp.ConexStack, 13.8f, -4.8f, 0f), new Item(OpsProp.BunkerGuard, 14.6f, 5.4f, 90f),
            new Item(OpsProp.TwallCorner, 16.2f, 0.8f, 0f), new Item(OpsProp.AmmoRows, 6.6f, -5.6f, 0f),
            new Item(OpsProp.Genset, 6.0f, 7.2f, 0f), new Item(OpsProp.LightTower, 6.6f, 1.4f, 0f),
        },
        null,
        // 22 SamRadarScreen alt: C4ISR shelter + AD radar mast + tracking radar trailer + genset.
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.8f, -5.0f, 0f), new Item(OpsProp.RadarMastAd, 14.8f, 5.2f, 0f),
            new Item(OpsProp.RadarTrailer, 6.6f, 4.4f, 0f), new Item(OpsProp.Genset, 5.8f, -5.2f, 0f),
            new Item(OpsProp.CableDrums, 5.4f, -0.4f, 0f),
        },
        null,
    };

    /// <summary>Deterministic compound layout archetype (0..2) derived from base seed.</summary>
    public static int Archetype(int seed) => (int)(Hash((uint)seed, 41u, 13u) % (uint)Ring1Archetypes.Length);

    public static string PrefabName(OpsProp prop) => "OpsProp_" + PropNames[(int)prop];

    public static int PropCount => PropNames.Length;

    public static (float W, float D) Foot(OpsProp prop) => Feet[(int)prop];

    /// <summary>Flat ground surfaces (gravel plaza, roads, bay aprons, helipads) that structures and vehicles stand on top of.</summary>
    public static bool IsGroundPad(OpsProp prop) =>
        prop is OpsProp.HubPad or OpsProp.PadGravel or OpsProp.HelipadMat or OpsProp.LzPanels or OpsProp.RoadPlate or OpsProp.PlotApron;

    /// <summary>Continuous perimeter wall segments allowed to butt tightly edge-to-edge against adjacent wall blocks.</summary>
    private static bool IsWallSegment(OpsProp prop) =>
        prop is OpsProp.Twall4 or OpsProp.TwallCorner or OpsProp.BarrierHesco6 or OpsProp.Hesco3 or OpsProp.HescoCorner or OpsProp.Wire6 or OpsProp.WreckedWall;

    /// <summary>Semicircle a module prefers: fires and SOF west (-1), cyber and space east (+1), core/skill/defense balanced (0).</summary>
    public static sbyte PreferredSide(OpsModule module)
    {
        ref readonly OpsModuleDef d = ref OpsDoctrine.Def(module);
        if (d.IsCore || d.IsSkill || d.IsDefense) return 0;
        return d.Family == WarOpsFamily.Fires || d.Family == WarOpsFamily.Sof ? (sbyte)-1 : (sbyte)1;
    }

    /// <summary>Deterministic, stable local field-work anchors around the CP/center/threat axis.</summary>
    /// <param name="plots">Standing plots (only used for CP position reference).</param>
    /// <param name="fortify">Fortification upgrade level (0-3).</param>
    /// <param name="security">Security upgrade level (0-3).</param>
    /// <param name="seed">Seeded RNG for deterministic placement.</param>
    /// <param name="into">Receives the computed work slots.</param>
    public static void WorkSlots(IReadOnlyList<OpsPlot> plots, byte fortify, byte security, int seed, List<OpsWorkSlot> into)
    {
        into.Clear();
        if (fortify == 0) return;

        uint rng = Hash((uint)seed, 0u, 1u);
        float cpX = 0f, cpZ = 0f;
        if (plots != null && plots.Count > 0)
        {
            // Find closest plot to CP for reference
            float bestD2 = float.MaxValue;
            foreach (var p in plots)
            {
                float d2 = p.X * p.X + p.Z * p.Z;
                if (d2 < bestD2) { bestD2 = d2; cpX = p.X; cpZ = p.Z; }
            }
        }

        int active = fortify >= 3 ? 12 : fortify * 2 + 2; // L1:4, L2:8, L3:12
        active = Math.Min(active, WorkSlotCount);

        // Place slots in a rough circle around the CP, respecting existing plots
        for (int i = 0; i < active; i++)
        {
            float angle = (i / (float)active) * 2f * MathF.PI;
            float r = 8f + (i % 4) * 4f + Unit(ref rng) * 3f; // 8-20 m radius
            float x = cpX + MathF.Cos(angle) * r;
            float z = cpZ + MathF.Sin(angle) * r;
            float yaw = Wrap(angle * 180f / MathF.PI - 90f);
            into.Add(new OpsWorkSlot(i, x, z, yaw));
        }
    }

    /// <summary>Localized field works only — replaces the old Perimeter. No gates, no ring, no continuous wall.</summary>
    public static void FieldWorks(IReadOnlyList<OpsPlot> plots, byte core, byte fortify, byte security, IOpsGround ground, List<OpsPiece> into, ushort damagedMask = 0, int seed = 0)
    {
        into.Clear();
        if (plots == null || plots.Count == 0) return;

        uint rng = Hash((uint)seed, (uint)core, (uint)fortify, (uint)security);

        if (fortify == 0)
        {
            // L1: low berms, wire pickets, shell scrapes, sandbag arcs, sentry hides + 2 MG nests
            if (fortify < 1) return;
            // 2 MG nests near flanks
            float mgX = 12f * (security >= 1 ? 1f : 0f);
            float mgZ = 0f;
            ToBase(in plots[0], mgX, 0f, 0f, out float gx, out float gz, out float gyaw);
            into.Add(new OpsPiece(OpsProp.MgNest, gx, gz, gyaw));
            into.Add(new OpsPiece(OpsProp.MgNest, -mgX, 0f, 180f));

            // Low berms/wire pickets/shell scrapes/sandbag arcs - localized clusters within ~12 m
            for (int i = 0; i < 6; i++)
            {
                float a = (i / 6f) * 2f * MathF.PI + (Unit(ref rng) - 0.5f) * 1.0f;
                float r = 3f + Unit(ref rng) * 6f; // 3-9 m from CP
                float x = MathF.Cos(a) * r;
                float z = MathF.Sin(a) * r;
                ToBase(in plots[0], x, z, 0f, out float bx, out float bz, out float byw);
                // Sandbag arcs
                if (i % 3 == 0) into.Add(new OpsPiece(OpsProp.SandbagArc, bx, bz, byw));
                // Wire pickets
                else if (i % 3 == 1) into.Add(new OpsPiece(OpsProp.Wire6, bx, bz, byw));
                // Shell scrapes
                else into.Add(new OpsPiece(OpsProp.Berm6, bx, bz, byw));
            }
            return;
        }

        if (fortify == 1)
        {
            // L1 additional works already handled above; L1 has low berms/wire
            // Already added L1 works, just ensure sentry posts if security >= 2
            if (security >= 2)
            {
                ToBase(in plots[0], 10f, 0f, 0f, out float sx, out float sz, out float syaw);
                into.Add(new OpsPiece(OpsProp.RadarMastAd, sx, sz, syaw));
            }
            return;
        }

        if (fortify == 2)
        {
            // L2: local HESCO revetments around CP/ammo/fuel/logistics + sentry posts, no ring
            // HESCO revetment clusters around CP, ammo, fuel, logistics anchors
            OpsPlot cpPlot = plots.Count > 0 ? plots[0] : new OpsPlot(OpsModule.CommandPost, 0, 1, 0f, 0f, 0f);

            // CP area HESCO cluster
            for (int i = 0; i < 4; i++)
            {
                float a = (i / 4f) * 2f * MathF.PI;
                float r = 6f + Unit(ref rng) * 4f; // 6-10 m
                float x = MathF.Cos(a) * r;
                float z = MathF.Sin(a) * r;
                ToBase(in cpPlot, x, z, 0f, out float hx, out float hz, out float hyaw);
                into.Add(new OpsPiece(OpsProp.Hesco3, hx, hz, hyaw));
                into.Add(new OpsPiece(OpsProp.HescoCorner, hx, hz, hyaw));
            }

            // Ammo/fuel/logistics HESCO clusters (2-3 pieces each)
            float[] anchorR = { 10f, 12f, 14f };
            int[] anchorCount = { 2, 2, 2 };
            for (int a = 0; a < 3; a++)
            {
                float ang = (a / 3f) * 2f * MathF.PI + Unit(ref rng) * 0.5f;
                for (int j = 0; j < anchorCount[a]; j++)
                {
                    float r = anchorR[a] + Unit(ref rng) * 2f;
                    float x = MathF.Cos(ang) * r;
                    float z = MathF.Sin(ang) * r;
                    ToBase(in cpPlot, x, z, 0f, out float hx, out float hz, out float hyaw);
                    into.Add(new OpsPiece(OpsProp.Hesco3, hx, hz, hyaw));
                    if (j == 0) into.Add(new OpsPiece(OpsProp.HescoCorner, hx, hz, hyaw));
                }
            }

            // Sentry posts
            if (security >= 2)
            {
                for (int s = 0; s < 2; s++)
                {
                    float a = s * MathF.PI + Unit(ref rng) * 0.5f;
                    float r = 12f + Unit(ref rng) * 4f;
                    float x = MathF.Cos(a) * r;
                    float z = MathF.Sin(a) * r;
                    ToBase(in cpPlot, x, z, 0f, out float sx, out float sz, out float syaw);
                    into.Add(new OpsPiece(OpsProp.RadarMastAd, sx, sz, syaw));
                }
            }
            return;
        }

        if (fortify == 3)
        {
            // L3: local T-wall redoubt (Twall4/TwallCorner small count around CP/repair bay) + guard bunker
            // plus all L2 works plus additional redoubt

            // First add L2 works (HESCO clusters, sentry posts)
            // CP area HESCO cluster
            OpsPlot cpPlot = plots.Count > 0 ? plots[0] : new OpsPlot(OpsModule.CommandPost, 0, 1, 0f, 0f, 0f);
            for (int i = 0; i < 4; i++)
            {
                float a = (i / 4f) * 2f * MathF.PI;
                float r = 6f + Unit(ref rng) * 4f;
                float x = MathF.Cos(a) * r;
                float z = MathF.Sin(a) * r;
                ToBase(in cpPlot, x, z, 0f, out float hx, out float hz, out float hyaw);
                into.Add(new OpsPiece(OpsProp.Hesco3, hx, hz, hyaw));
                into.Add(new OpsPiece(OpsProp.HescoCorner, hx, hz, hyaw));
            }

            // T-wall redoubt around CP/repair bay - small count, bounded within ~18 m
            for (int i = 0; i < 3; i++)
            {
                float a = (i / 3f) * 2f * MathF.PI + Unit(ref rng) * 0.5f;
                float r = 8f + Unit(ref rng) * 6f; // 8-14 m from CP
                float x = MathF.Cos(a) * r;
                float z = MathF.Sin(a) * r;
                ToBase(in cpPlot, x, z, 0f, out float wx, out float wz, out float wyaw);
                into.Add(new OpsPiece(OpsProp.Twall4, wx, wz, wyaw));
                into.Add(new OpsPiece(OpsProp.TwallCorner, wx, wz, wyaw));
            }

            // Guard bunker near CP
            ToBase(in cpPlot, 10f, 0f, 0f, out float bx, out float bz, out float byaw);
            into.Add(new OpsPiece(OpsProp.BunkerGuard, bx, bz, byaw));

            // Security>=2: RadarMastAd near CP seat
            if (security >= 2)
            {
                ToBase(in cpPlot, 12f, 0f, 0f, out float rx, out float rz, out float ryaw);
                into.Add(new OpsPiece(OpsProp.RadarMastAd, rx, rz, ryaw));
            }
            return;
        }
    }

    /// <summary>Kit/ruin centroid in base space for a plot — use in Stores(lost) for RubbleCrater and anywhere plot cluster center needed.</summary>
    public static void CargoSpot(in OpsPlot plot, out float x, out float z)
    {
        ToBase(in plot, 0f, 0f, 0f, out x, out z, out _);
    }

    /// <summary>Whether a new base fits here: central command hub, inner ring road, and north/south gate approaches.</summary>
    public static bool FoundingFits(IOpsGround ground, int seed, out OpsPlot commandPost)
    {
        commandPost = default;
        if (!HubRoadsClear(ground)) return false;
        uint rng = Hash((uint)seed, 0u, 1u);
        float yaw = (Unit(ref rng) - 0.5f) * 2f * PlotJitterDeg;
        var center = new OpsPlot(OpsModule.CommandPost, 0, 1, HubTruckX, HubTruckZ, yaw);
        if (PlotFits(ground, in center)) { commandPost = center; return true; }
        var mirror = new OpsPlot(OpsModule.CommandPost, 0, -1, -HubTruckX, HubTruckZ, yaw);
        if (PlotFits(ground, in mirror)) { commandPost = mirror; return true; }
        return false;
    }

    /// <summary>
    /// Places one new module outward from the centre: Ring 0 for the founding Command Post, then Ring 1 (6 inner
    /// sectors around the hub), then Ring 2 (10 outer sectors), steering around trees, water, roads and steep slopes.
    /// </summary>
    public static bool TryPlan(IOpsGround ground, IReadOnlyList<OpsPlot> existing, OpsModule module, int seed, out OpsPlot plot)
    {
        plot = default;
        if (module == OpsModule.CommandPost && existing.Count == 0)
            return FoundingFits(ground, seed, out plot);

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

        // Fill inner Ring 1 first so the compound expands tightly from the centre, then spill into Ring 2.
        int arch = Archetype(seed);
        for (sbyte ring = 1; ring <= 2; ring++)
        {
            float[] angles = ring == 1 ? Ring1Archetypes[arch] : Ring2Archetypes[arch];
            float baseR = ring == 1 ? Ring1PadR : Ring2PadR;
            int count = angles.Length;
            int rotOffset = (int)(Hash((uint)seed, (uint)ring, 7u) % (uint)count);

            for (int pass = 0; pass < 2; pass++)
            {
                sbyte wantSide = pass == 0 ? pref : (sbyte)-pref;
                for (int idx = 0; idx < count; idx++)
                {
                    float azDeg = angles[(idx + rotOffset) % count];
                    sbyte side = azDeg >= 0f ? (sbyte)1 : (sbyte)-1;
                    if (side != wantSide) continue;

                    uint rng = Hash((uint)seed, (uint)module, (uint)(ring * 31 + idx));
                    float azJit = (Unit(ref rng) - 0.5f) * 3.6f;
                    float rJit = (Unit(ref rng) - 0.5f) * 1.8f;
                    float yawJit = (Unit(ref rng) - 0.5f) * 2f * PlotJitterDeg;

                    float az = (azDeg + azJit) * (MathF.PI / 180f);
                    float rad = baseR + rJit;
                    float px = MathF.Sin(az) * rad;
                    float pz = MathF.Cos(az) * rad;
                    // East semicircle drives CCW (yaw = az - 90), West drives CW (yaw = az + 90).
                    float yaw = Wrap((side > 0 ? azDeg - 90f : azDeg + 90f) + yawJit);

                    var candidate = new OpsPlot(module, ring, side, px, pz, yaw);
                    if (Taken(existing, in candidate)) continue;
                    if (!PlotFits(ground, in candidate)) continue;
                    if (!RingRoadClear(ground, ring, side, azDeg)) continue;
                    plot = candidate;
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Ten-module template used to verify a site has room to grow across Ring 0, Ring 1 and Ring 2.</summary>
    public static readonly OpsModule[] FullBase =
    {
        OpsModule.CommandPost, OpsModule.Battery, OpsModule.GroundStation, OpsModule.EwDetachment, OpsModule.TeamHide,
        OpsModule.LogisticsHub, OpsModule.FireDirection, OpsModule.NetworkCell, OpsModule.FortifiedFob, OpsModule.TrackingArray,
    };

    /// <summary>Plans a whole base together, in order: false if any module cannot fit.</summary>
    public static bool PlanAll(IOpsGround ground, IReadOnlyList<OpsModule> modules, int seed, List<OpsPlot> into)
    {
        into.Clear();
        if (modules == null || modules.Count == 0) return false;
        for (int i = 0; i < modules.Count; i++)
        {
            if (!TryPlan(ground, into, modules[i], seed, out OpsPlot plot)) { into.Clear(); return false; }
            into.Add(plot);
        }
        return true;
    }

    /// <summary>Expands one standing plot into its floor-less 3D boundary curbs and seeded field-kit props.</summary>
    public static void Expand(in OpsPlot plot, int seed, IOpsGround ground, List<OpsPiece> into)
    {
        Item[] recipe = SelectRecipe(plot.Module, seed);
        uint rng = Hash((uint)seed, (uint)plot.Module, (uint)(plot.Ring * 197 + (int)MathF.Round(plot.X * 10f) * 13 + (int)MathF.Round(plot.Z * 10f)));
        // Deterministically mirror Ring 1/2 plots along V on half the seeds for richer visual variety.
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

    /// <summary>Marks a plot while its truck is inbound (3D curb frame with staged stores), or renders bombed-out rubble when destroyed.</summary>
    public static void Stores(in OpsPlot plot, bool lost, IOpsGround ground, List<OpsPiece> into)
    {
        if (plot.Ring > 0)
        {
            ToBase(in plot, 7.8f, 0f, plot.Side > 0 ? 0f : 180f, out float ax, out float az, out float ayaw);
            into.Add(new OpsPiece(OpsProp.PlotApron, ax, az, ayaw));
        }
        if (lost)
        {
            // Destroyed module leaves charred blast rubble, shattered concrete & toppled blackened stores.
            float ruinYaw = Hash((uint)plot.Module, (uint)(int)MathF.Round(plot.X * 10f), 17u) % 360u;
            ToBase(in plot, 10.6f, 0f, ruinYaw, out float rx, out float rz, out float ryaw);
            Add(into, ground, OpsProp.RubbleCrater, rx, rz, ryaw);
            ToBase(in plot, 5.8f, -3.4f, 35f, out float dx, out float dz, out float dyaw);
            Add(into, ground, OpsProp.Drums, dx, dz, dyaw);
            ToBase(in plot, 6.2f, 4.2f, -20f, out float cx, out float cz, out float cyaw);
            Add(into, ground, OpsProp.CratesS, cx, cz, cyaw);
            return;
        }
        ToBase(in plot, 6.2f, -2.0f, 15f, out float x, out float z, out float yaw);
        Add(into, ground, OpsProp.Pallets, x, z, yaw);
        ToBase(in plot, 6.8f, 2.4f, 0f, out x, out z, out yaw);
        Add(into, ground, OpsProp.CratesS, x, z, yaw);
        ToBase(in plot, 10.6f, 0f, -90f, out x, out z, out yaw);
        Add(into, ground, OpsProp.TarpShade, x, z, yaw);
    }

    /// <summary>
    /// Plans live defensive emplacement and escort defense vehicle slots anchored to stable reserved seats
    /// around CP/approach/flanks (not polygon vertices), independent of unrelated plot growth.
    /// </summary>
    public static void DefenseSlots(IReadOnlyList<OpsPlot> plots, byte fortify, byte security, List<OpsDefenseSlot> into)
    {
        into.Clear();
        if (fortify == 0 && security == 0) return;

        // Reserve stable seats so pad placement won't overlap them
        List<OpsWorkSlot> reserved = new List<OpsWorkSlot>();
        WorkSlots(plots, fortify, security, 0, reserved);

        // Slot mapping: (fortify, security) -> (count, starting SlotId, sourceModule)
        // (0,0):0, (1,0):2, (2,1):6, (3,3):13
        int[] slotCounts = { 0, 2, 6, 13 }; // cumulative: 0, 2, 8, 21
        int targetCount = slotCounts[Math.Min(fortify, 3)];
        if (security > 0 && fortify <= 3) targetCount = slotCounts[Math.Min(fortify, 3) + (security - 1)];
        // Actually the mapping is: (0,0)->0, (1,0)->2, (2,1)->6, (3,3)->13
        // So for (fortify, security):
        //   fortify=0, security=0 -> 0 slots
        //   fortify>=1, security=0 -> 2 slots (L1 MG)
        //   fortify>=2, security=1 -> 6 slots (L2 MG+AAA+ATGM)
        //   fortify>=3, security>=3 -> 13 slots (L3 full)
        // Let's compute correctly:
        int count = 0;
        if (fortify >= 3 && security >= 3) count = 13;
        else if (fortify >= 2 && security >= 1) count = 6;
        else if (fortify >= 1) count = 2;

        // Reserve the first 'count' slots from WorkSlots
        for (int i = 0; i < Math.Min(count, reserved.Count); i++)
        {
            var slot = reserved[i];
            // Map slot ID based on index
            int slotId = i + 1;
            // Determine kind based on slot position and fortify/security level
            OpsDefenseKind kind;
            OpsModule sourceModule = OpsModule.PerimeterWire; // default

            if (i == 0 || i == 1)
            {
                // MG emplacements at front/rear flanks
                kind = OpsDefenseKind.MgEmplacement;
                sourceModule = OpsModule.PerimeterWire;
                // Position at front/rear reserved seats
                float fx = slot.X, fz = slot.Z;
                float yaw = slot.Yaw;
                into.Add(new OpsDefenseSlot(slotId, kind, sourceModule, fx, fz, yaw));
            }
            else if (i >= 2 && i < 4)
            {
                // AAA emplacements
                kind = OpsDefenseKind.Aaa23mmEmplacement;
                sourceModule = OpsModule.HescoWalls;
                float fx = slot.X, fz = slot.Z;
                float yaw = slot.Yaw + 90f;
                into.Add(new OpsDefenseSlot(slotId, kind, sourceModule, fx, fz, yaw));
            }
            else if (i >= 4 && i < 6)
            {
                // ATGM emplacements
                kind = OpsDefenseKind.AtgmEmplacement;
                sourceModule = OpsModule.HardenedBastion;
                float fx = slot.X, fz = slot.Z;
                float yaw = slot.Yaw;
                into.Add(new OpsDefenseSlot(slotId, kind, sourceModule, fx, fz, yaw));
            }
            else if (i >= 6 && i < 8)
            {
                // MANPADS emplacements
                kind = OpsDefenseKind.ManpadsEmplacement;
                sourceModule = OpsModule.HardenedBastion;
                float fx = slot.X, fz = slot.Z;
                float yaw = slot.Yaw + 90f;
                into.Add(new OpsDefenseSlot(slotId, kind, sourceModule, fx, fz, yaw));
            }
            else if (i >= 8 && i < 11)
            {
                // AAA23mm escorts
                kind = OpsDefenseKind.Aaa23mmEmplacement;
                sourceModule = OpsModule.ShoradPost;
                float fx = slot.X, fz = slot.Z;
                float yaw = slot.Yaw;
                into.Add(new OpsDefenseSlot(slotId, kind, sourceModule, fx, fz, yaw));
            }
            else if (i >= 11 && i < 13)
            {
                // SPAAG escorts
                kind = OpsDefenseKind.SpaagEscort;
                sourceModule = OpsModule.CramAirShield;
                float fx = slot.X, fz = slot.Z;
                float yaw = slot.Yaw;
                into.Add(new OpsDefenseSlot(slotId, kind, sourceModule, fx, fz, yaw));
            }
        }
    }

    /// <summary>Where the module's truck parks: on its radial pad along the ring road.</summary>
    public static void TruckSpot(in OpsPlot plot, out float x, out float z, out float yaw) => ToBase(in plot, 0f, 0f, 0f, out x, out z, out yaw);

    /// <summary>Behind the truck's spot and slightly road-side, where it aligns before pulling onto its pad.</summary>
    public static void Approach(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -1.0f, -8.0f, 0f, out x, out z, out _);

    /// <summary>Where a truck is sent to stop: a metre past its spot, square on the gravel pad.</summary>
    public static void ParkAim(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -0.6f, 1f, 0f, out x, out z, out _);

    /// <summary>Where a truck pulling off its pad rejoins its ring road: ahead of the plot, road-side.</summary>
    public static void Merge(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -4.5f, 9.0f, 0f, out x, out z, out _);

    /// <summary>Front exit: trucks leave the base along the +Z direction from the CP.</summary>
    public static void Exit(IReadOnlyList<OpsPlot> plots, out float x, out float z)
    {
        // Front exit at +Z from centre, 26 m out, independent of perimeter growth
        x = 0f;
        z = 26f;
    }

    /// <summary>
    /// Builds the full one-way inbound waypoint path in base space:
    /// Rear staging -> branch trunk -> plot Approach -> ParkAim (>=4 points, last == ParkAim).
    /// </summary>
    public static void InboundWaypoints(IReadOnlyList<OpsPlot> plots, in OpsPlot plot, List<(float X, float Z)> into)
    {
        into.Clear();

        // Rear staging position (behind the CP, 22 m back)
        into.Add((0f, -22f));

        // Branch trunk entry (moves outward from centre)
        into.Add((0f, -10f));

        // Plot Approach and ParkAim
        Approach(in plot, out float ax, out float az);
        ParkAim(in plot, out float px, out float pz);
        into.Add((ax, az));
        into.Add((px, pz));
    }

    /// <summary>
    /// Builds the full one-way outbound waypoint path in base space:
    /// Merge -> branch trunk -> Exit (>=4 points, last == Exit).
    /// </summary>
    public static void OutboundWaypoints(IReadOnlyList<OpsPlot> plots, in OpsPlot plot, List<(float X, float Z)> into)
    {
        into.Clear();

        // Merge position ahead along +V
        Merge(in plot, out float mx, out float mz);
        into.Add((mx, mz));

        // Branch trunk exit
        into.Add((0f, 10f));

        // Front exit
        Exit(plots, out float ex, out float ez);
        into.Add((ex, ez));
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

    /// <summary>Axis-aligned bounding box enclosing all plots + kit extents.</summary>
    public static void Bounds(IReadOnlyList<OpsPlot> plots, out float xl, out float xr, out float zr, out float zf)
    {
        xl = zr = float.MaxValue;
        xr = zf = float.MinValue;
        if (plots != null)
        {
            foreach (var p in plots)
            {
                xl = MathF.Min(xl, p.X - 5f); // truck + kit conservative offset
                xr = MathF.Max(xr, p.X + 5f);
                zr = MathF.Min(zr, p.Z - 5f);
                zf = MathF.Max(zf, p.Z + 5f);
            }
        }
    }

    /// <summary>Plot space to base space: radial outward along +u*Side, forward along truck heading plot.Yaw.</summary>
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

    private static bool Taken(IReadOnlyList<OpsPlot> existing, in OpsPlot candidate)
    {
        ToBase(in candidate, 10.5f, 0f, 0f, out float cx, out float cz, out _);
        for (int i = 0; i < existing.Count; i++)
        {
            OpsPlot e = existing[i];
            float tdx = e.X - candidate.X, tdz = e.Z - candidate.Z;
            if (tdx * tdx + tdz * tdz < 13f * 13f) return true;
            ToBase(in e, 10.5f, 0f, 0f, out float ex, out float ez, out _);
            float pdx = ex - cx, pdz = ez - cz;
            if (pdx * pdx + pdz * pdz < MinPlotSeparationM * MinPlotSeparationM) return true;
        }
        return false;
    }

    private static bool PlotFits(IOpsGround ground, in OpsPlot plot)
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
        float tlo = float.MaxValue, thi = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            ToBase(in plot, (i & 1) == 0 ? -TruckHalfW : TruckHalfW, (i & 2) == 0 ? -TruckHalfL : TruckHalfL, 0f, out float x, out float z, out _);
            if (!ground.TryHeight(x, z, out float y)) return false;
            tlo = MathF.Min(tlo, y);
            thi = MathF.Max(thi, y);
        }
        return thi - tlo <= MaxTruckSpreadM;
    }

    private static bool HubRoadsClear(IOpsGround ground)
    {
        if (!RoadSegmentClear(ground, 0f, -28f, 0f, -Ring1RoadR) || !RoadSegmentClear(ground, 0f, Ring1RoadR, 0f, 28f))
            return false;
        return RingRoadClear(ground, 1, 1, 45f) || RingRoadClear(ground, 1, -1, -45f);
    }

    private static bool RingRoadClear(IOpsGround ground, sbyte ring, sbyte side, float targetAzDeg)
    {
        float r = ring == 1 ? Ring1RoadR : Ring2RoadR;
        float southEnd = ring == 1 ? -Ring1RoadR - 10f : -Ring2RoadR - 10f;
        float northEnd = ring == 1 ? Ring1RoadR + 10f : Ring2RoadR + 10f;
        if (!RoadSegmentClear(ground, 0f, southEnd, 0f, -r) || !RoadSegmentClear(ground, 0f, r, 0f, northEnd))
            return false;

        float startDeg = side > 0 ? 180f : -180f;
        float endDeg = 0f;
        const int steps = 8;
        float prevY = float.NaN;
        for (int i = 0; i <= steps; i++)
        {
            float a = (startDeg + (endDeg - startDeg) * (i / (float)steps)) * (MathF.PI / 180f);
            float sx = MathF.Sin(a), sz = MathF.Cos(a);
            if (!ground.TryHeight(sx * (r - 2.0f), sz * (r - 2.0f), out float yi) ||
                !ground.TryHeight(sx * (r + 2.0f), sz * (r + 2.0f), out float yo)) return false;
            if (MathF.Abs(yi - yo) > MaxRoadStepM * 0.65f) return false;
            float mid = 0.5f * (yi + yo);
            if (!float.IsNaN(prevY) && MathF.Abs(mid - prevY) > MaxRoadStepM) return false;
            prevY = mid;
        }
        return true;
    }

    private static bool RoadSegmentClear(IOpsGround ground, float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az;
        float len = MathF.Sqrt(dx * dx + dz * dz);
        int steps = Math.Max(2, (int)MathF.Ceiling(len / 6f));
        float nx = len > 0.01f ? -dz / len : 1f;
        float nz = len > 0.01f ? dx / len : 0f;
        float prevL = float.NaN, prevR = float.NaN;
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            float x = ax + dx * t, z = az + dz * t;
            if (!ground.TryHeight(x - nx * 2.2f, z - nz * 2.2f, out float yl) ||
                !ground.TryHeight(x + nx * 2.2f, z + nz * 2.2f, out float yr)) return false;
            if (MathF.Abs(yl - yr) > MaxRoadStepM * 0.65f) return false;
            if (!float.IsNaN(prevL) && (MathF.Abs(yl - prevL) > MaxRoadStepM || MathF.Abs(yr - prevR) > MaxRoadStepM)) return false;
            prevL = yl;
            prevR = yr;
        }
        return true;
    }

    /// <summary>A prop stands where its centre and footprint corners have ground lying within 1.25 m.</summary>
    private static bool PropFits(IOpsGround ground, OpsProp prop, float x, float z, float yaw)
    {
        (float w, float d) = Foot(prop);
        float r = yaw * (MathF.PI / 180f), c = MathF.Cos(r), s = MathF.Sin(r);
        if (!ground.TryHeight(x, z, out float y0)) return false;
        float lo = y0, hi = y0;
        float maxSpread = IsGroundPad(prop) ? 1.8f : 1.35f;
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

    /// <summary>Adds a continuous perimeter wall block, allowing flush edge-to-edge contact with neighbour wall segments.</summary>
    private static void AddWall(List<OpsPiece> into, IOpsGround ground, OpsProp prop, float x, float z, float yaw)
    {
        if ((ground == null || PropFits(ground, prop, x, z, yaw)) && !ClashesWall(into, prop, x, z, yaw))
            into.Add(new OpsPiece(prop, x, z, Wrap(yaw)));
    }

    private static bool Clashes(List<OpsPiece> placed, OpsProp prop, float x, float z, float yaw)
    {
        bool pad = IsGroundPad(prop);
        for (int i = 0; i < placed.Count; i++)
        {
            OpsPiece p = placed[i];
            if (pad || IsGroundPad(p.Prop)) continue;
            if (Overlap(prop, x, z, yaw, p.Prop, p.X, p.Z, p.Yaw)) return true;
        }
        return false;
    }

    private static bool ClashesWall(List<OpsPiece> placed, OpsProp prop, float x, float z, float yaw)
    {
        for (int i = 0; i < placed.Count; i++)
        {
            OpsPiece p = placed[i];
            if (IsGroundPad(p.Prop)) continue;
            // Allow adjacent wall segments to interlock smoothly at 150 deg corners/gates while never clipping buildings/plots.
            float slack = IsWallSegment(p.Prop) ? 1.25f : 0f;
            if (Overlap(prop, x, z, yaw, p.Prop, p.X, p.Z, p.Yaw, slack)) return true;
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
