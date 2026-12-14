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
    public const int PerimeterSides = 12;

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
        // 18 PerimeterWire (Fortification L1): field engineering post, HESCO divider, barrier stores.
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
        null, null, null, null, null,
        // 9 EwDetachment alt: C4ISR comms shelter + jammer trailer + whip mast + genset + cable drums.
        new[]
        {
            new Item(OpsProp.CommsShelter, 13.8f, 5.0f, 0f), new Item(OpsProp.JammerTrailer, 8.6f, -4.4f, 0f),
            new Item(OpsProp.MastWhips, 14.8f, -4.4f, 0f), new Item(OpsProp.Genset, 5.4f, 5.4f, 0f),
            new Item(OpsProp.CableDrums, 5.4f, 0.6f, 0f),
        },
        null, null,
        // 12 TeamHide alt: compact tent + operator tarp + netted stash + sandbag corner.
        new[]
        {
            new Item(OpsProp.TentS, 13.6f, 4.4f, -90f), new Item(OpsProp.TarpShade, 11.8f, -5.0f, 0f),
            new Item(OpsProp.TableRadio, 11.8f, -5.0f, 180f, true), new Item(OpsProp.CratesS, 5.4f, -6.2f, 90f),
            new Item(OpsProp.Jerrycans, 5.2f, 0.6f, 0f), new Item(OpsProp.SandbagCorner, 5.8f, 6.8f, 0f),
            new Item(OpsProp.LightPole, 16.8f, -0.8f, 0f),
        },
        null, null, null, null, null, null, null,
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
        if (plot.Ring == 0 && plot.Module == OpsModule.CommandPost)
        {
            // Ring 0 octagonal concrete kerbs sit directly on the continuous FOB-wide command plaza ground.
            into.Add(new OpsPiece(OpsProp.HubPad, 0f, 0f, 0f));
        }
        else
        {
            // Ring 1 & 2 plots receive floor-less 3D concrete curbs, wheel stops & bollards on top of the FOB-wide surface.
            ToBase(in plot, 7.8f, 0f, plot.Side > 0 ? 0f : 180f, out float ax, out float az, out float ayaw);
            into.Add(new OpsPiece(OpsProp.PlotApron, ax, az, ayaw));
        }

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
    /// Computes the adaptive 12-sided bastion perimeter polygon tightly hugging all grown radial plots (never a fixed
    /// rectangle). Vertex azimuths sit at 15, 45, 75, ..., 345 deg clockwise from +Z so edge 11->0 is the North Front
    /// Gate and edge 5->6 is the South Rear Gate.
    /// </summary>
    public static void PerimeterPolygon(IReadOnlyList<OpsPlot> plots, Span<(float X, float Z)> verts)
    {
        Span<float> r = stackalloc float[PerimeterSides];
        const float minR = 32f;
        for (int i = 0; i < PerimeterSides; i++) r[i] = minR;

        for (int p = 0; p < plots.Count; p++)
        {
            OpsPlot plot = plots[p];
            for (int c = 0; c < 4; c++)
            {
                // Envelope the full curbed PlotApron footprint (u in [-2.4, 20.2], v in [-10.8, +10.8]) so perimeter
                // walls, watchtowers and guard bunkers never clip into concrete plot curbs at any base stage.
                float u = (c & 1) == 0 ? -2.4f : 20.2f;
                float v = (c & 2) == 0 ? -10.8f : 10.8f;
                ToBase(in plot, u, v, 0f, out float cx, out float cz, out _);
                float dist = MathF.Sqrt(cx * cx + cz * cz) + 8.2f;
                float ang = Wrap(MathF.Atan2(cx, cz) * (180f / MathF.PI));
                for (int i = 0; i < PerimeterSides; i++)
                {
                    float vAng = 15f + i * 30f;
                    float da = MathF.Abs(DeltaAngle(ang, vAng));
                    if (da < 40f)
                    {
                        float influence = dist * (da <= 20f ? 1f : 0.94f);
                        if (influence > r[i]) r[i] = influence;
                    }
                }
            }
        }

        // Smooth neighbour vertices so the polygon stays convex-looking and bastion facets have even, natural lengths.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < PerimeterSides; i++)
            {
                float prev = r[(i + PerimeterSides - 1) % PerimeterSides];
                float next = r[(i + 1) % PerimeterSides];
                float floor = 0.88f * MathF.Max(prev, next);
                if (r[i] < floor) r[i] = floor;
            }
        }
        // Keep gate-framing pairs (11,0) North and (5,6) South symmetric so gates square up cleanly on the N/S road.
        float northR = MathF.Max(r[11], r[0]);
        r[11] = r[0] = northR;
        float southR = MathF.Max(r[5], r[6]);
        r[5] = r[6] = southR;

        for (int i = 0; i < PerimeterSides; i++)
        {
            float a = (15f + i * 30f) * (MathF.PI / 180f);
            verts[i] = (MathF.Sin(a) * r[i], MathF.Cos(a) * r[i]);
        }
    }

    /// <summary>Backwards-compatible perimeter overload (assumes Fortify = 0, Security = 0, no breaches).</summary>
    public static void Perimeter(IReadOnlyList<OpsPlot> plots, byte core, IOpsGround ground, List<OpsPiece> into) =>
        Perimeter(plots, core, 0, 0, ground, into, 0, 0);

    /// <summary>
    /// Lays down internal HESCO blast dividers, conex logistics yards, seeded lived-in compound life clutter, and the
    /// adaptive 12-sided fortified perimeter scaled across Core (1-3), Fortification (0-3), Security (0-3), and live
    /// enemy wall breaches (<paramref name="breachedMask"/>).
    /// </summary>
    public static void Perimeter(
        IReadOnlyList<OpsPlot> plots,
        byte core,
        byte fortify,
        byte security,
        IOpsGround ground,
        List<OpsPiece> into,
        ushort breachedMask = 0,
        int seed = 0)
    {
        if (plots.Count == 0) return;

        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        float frontZ = poly[0].Z;
        float rearZ = poly[6].Z;

        // Compound floor, ring roads, N/S MSR, and plot aprons are rendered seamlessly as ONE FOB-wide terrain-draped
        // surface (OpsBaseGround) with zero individual square floor tiles.

        // 1. Core L2+: logistics conex yards, light poles, Jersey gate guides, and forward MG bunkers.
        if (core >= 2)
        {
            Add(into, ground, OpsProp.MgNest, -(LaneHalf + 4.8f), frontZ - 4.0f, -20f);
            Add(into, ground, OpsProp.MgNest, LaneHalf + 4.8f, frontZ - 4.0f, 20f);
            Add(into, ground, OpsProp.Hesco3, -(LaneHalf + 4.8f), frontZ - 1.2f, 0f);
            Add(into, ground, OpsProp.Hesco3, LaneHalf + 4.8f, frontZ - 1.2f, 0f);
            // Concrete Jersey barriers channeling entry traffic inside North and South gates.
            Add(into, ground, OpsProp.JerseyBarrier6, -5.6f, frontZ - 8.5f, 90f);
            Add(into, ground, OpsProp.JerseyBarrier6, 5.6f, frontZ - 8.5f, 90f);
            Add(into, ground, OpsProp.JerseyBarrier6, -5.6f, rearZ + 8.5f, 90f);
            Add(into, ground, OpsProp.JerseyBarrier6, 5.6f, rearZ + 8.5f, 90f);
            // Logistics conex yards tucked beside the N/S corridor directly on the FOB-wide gravel apron.
            static void AddSupplyYard(List<OpsPiece> target, IOpsGround g, float sx, float sz, float syaw, OpsProp stores)
            {
                float cx = sx, cz = sz + 1.2f;
                if ((g != null && !PropFits(g, OpsProp.ConexStack, cx, cz, syaw)) || Clashes(target, OpsProp.ConexStack, cx, cz, syaw))
                    return;
                target.Add(new OpsPiece(OpsProp.ConexStack, cx, cz, Wrap(syaw)));
                Add(target, g, stores, sx, sz - 4.2f, 0f);
            }
            AddSupplyYard(into, ground, -10.2f, -31.5f, 90f, OpsProp.Pallets);
            AddSupplyYard(into, ground, 10.2f, 31.5f, -90f, OpsProp.Drums);
            Add(into, ground, OpsProp.LightPole, -7.2f, 15.0f, 90f);
            Add(into, ground, OpsProp.LightPole, 7.2f, -15.0f, -90f);

            // Seeded lived-in interior clutter tucked into open compound pockets (strictly clash-checked).
            uint clutterRng = Hash((uint)seed, 311u, (uint)core);
            OpsProp[] pocketKit = { OpsProp.Pallets, OpsProp.Drums, OpsProp.CratesS, OpsProp.SandbagCorner, OpsProp.CableDrums, OpsProp.TarpShade };
            for (int k = 0; k < 4; k++)
            {
                float cSide = (k & 1) == 0 ? 1f : -1f;
                float cz = (k < 2 ? 1f : -1f) * (20.5f + Unit(ref clutterRng) * 6.0f);
                float cx = cSide * (9.2f + Unit(ref clutterRng) * 4.0f);
                OpsProp prop = pocketKit[(int)(Hash((uint)seed, (uint)k, 73u) % (uint)pocketKit.Length)];
                Add(into, ground, prop, cx, cz, Wrap(Unit(ref clutterRng) * 360f));
            }
        }

        // Core L3 provides baseline L1 perimeter fencing even before dedicated Fortification upgrades are purchased.
        byte fort = Math.Max(fortify, core >= 3 ? (byte)1 : (byte)0);
        if (fort < 1) return;

        // 3. Neat procedural plot dividers placed ONLY along the shared radial boundaries between built adjacent plots.
        OpsProp dividerProp = fort >= 2 ? OpsProp.HescoDivider : OpsProp.JerseyBarrier6;
        for (int i = 0; i < plots.Count; i++)
        {
            if (plots[i].Ring <= 0) continue;
            float azI = MathF.Atan2(plots[i].X, plots[i].Z) * (180f / MathF.PI);
            for (int j = i + 1; j < plots.Count; j++)
            {
                if (plots[j].Ring != plots[i].Ring || plots[j].Side != plots[i].Side) continue;
                float azJ = MathF.Atan2(plots[j].X, plots[j].Z) * (180f / MathF.PI);
                float gap = MathF.Abs(DeltaAngle(azI, azJ));
                float maxGap = plots[i].Ring == 1 ? 52f : 40f;
                if (gap > maxGap) continue;
                float midAz = Wrap(azI + 0.5f * DeltaAngle(azJ, azI));
                float a = midAz * (MathF.PI / 180f);
                float rMid = (plots[i].Ring == 1 ? Ring1PadR : Ring2PadR) + 9.2f;
                Add(into, ground, dividerProp, MathF.Sin(a) * rMid, MathF.Cos(a) * rMid, Wrap(midAz - 90f));
            }
        }

        // 4. Gates across North (front) and South (rear) roads: field gates at L1-L2, heavy gantry checkpoints at L3.
        OpsProp gateProp = fort >= 3 ? OpsProp.CheckpointHeavy : OpsProp.Gate;
        Add(into, ground, gateProp, 0f, frontZ, 0f);
        Add(into, ground, gateProp, 0f, rearZ, 180f);

        // Light towers illuminating both gate approaches.
        Add(into, ground, OpsProp.LightTower, -8.2f, frontZ + 3.0f, 0f);
        Add(into, ground, OpsProp.LightTower, 8.2f, frontZ + 3.0f, 0f);
        Add(into, ground, OpsProp.LightTower, -8.2f, rearZ - 3.0f, 180f);
        Add(into, ground, OpsProp.LightTower, 8.2f, rearZ - 3.0f, 180f);

        // 5. Corner watchtowers (vertices 1, 4, 7, 10) set cleanly inside the bastion corners (skipped if both adjacent edges breached).
        int[] towerVerts = { 1, 4, 7, 10 };
        for (int i = 0; i < towerVerts.Length; i++)
        {
            int v = towerVerts[i];
            int prevE = (v + PerimeterSides - 1) % PerimeterSides;
            if (((breachedMask >> prevE) & 1) != 0 && ((breachedMask >> v) & 1) != 0) continue;
            (float vx, float vz) = poly[v];
            float len = MathF.Sqrt(vx * vx + vz * vz);
            if (len < 1f) continue;
            float nx = vx / len, nz = vz / len;
            float yaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI));
            Add(into, ground, OpsProp.Watchtower, vx - nx * 3.0f, vz - nz * 3.0f, yaw);
        }

        // Fortify L2+ adds fortified perimeter pillbox bunkers inside the 4 flank bastions (vertices 2, 3, 8, 9).
        if (fort >= 2)
        {
            int[] bunkerVerts = { 2, 3, 8, 9 };
            for (int i = 0; i < bunkerVerts.Length; i++)
            {
                int v = bunkerVerts[i];
                int prevE = (v + PerimeterSides - 1) % PerimeterSides;
                if (((breachedMask >> prevE) & 1) != 0 && ((breachedMask >> v) & 1) != 0) continue;
                (float vx, float vz) = poly[v];
                float len = MathF.Sqrt(vx * vx + vz * vz);
                if (len < 1f) continue;
                float nx = vx / len, nz = vz / len;
                float yaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI));
                Add(into, ground, OpsProp.BunkerGuard, vx - nx * 2.8f, vz - nz * 2.8f, yaw);
            }
        }

        // Fortify L2/L3 bevel-seals every intact non-gate 150 deg polygon vertex symmetrically (Hesco3 L2, Twall4 L3).
        if (fort >= 2)
        {
            OpsProp cornerProp = fort >= 3 ? OpsProp.Twall4 : OpsProp.Hesco3;
            int[] cornerVerts = { 1, 2, 3, 4, 7, 8, 9, 10 };
            for (int i = 0; i < cornerVerts.Length; i++)
            {
                int v = cornerVerts[i];
                int prevE = (v + PerimeterSides - 1) % PerimeterSides;
                if (((breachedMask >> prevE) & 1) != 0 && ((breachedMask >> v) & 1) != 0) continue;
                (float vx, float vz) = poly[v];
                float len = MathF.Sqrt(vx * vx + vz * vz);
                if (len < 1f) continue;
                float nx = vx / len, nz = vz / len;
                float yaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI));
                AddWall(into, ground, cornerProp, vx, vz, yaw);
            }
        }

        // Security L2+ adds an elevated air-defense radar mast inside the forward NE bastion plus perimeter lights.
        if (security >= 2)
        {
            (float rx, float rz) = poly[0];
            float rlen = MathF.Sqrt(rx * rx + rz * rz);
            int beforeMast = into.Count;
            if (rlen >= 1f)
                Add(into, ground, OpsProp.RadarMastAd, rx - (rx / rlen) * 3.8f, rz - (rz / rlen) * 3.8f, 0f);
            if (into.Count == beforeMast)
            {
                (float sx, float sz) = poly[5];
                float slen = MathF.Sqrt(sx * sx + sz * sz);
                if (slen >= 1f)
                    Add(into, ground, OpsProp.RadarMastAd, sx - (sx / slen) * 3.8f, sz - (sz / slen) * 3.8f, 180f);
            }
            Add(into, ground, OpsProp.LightPole, -12.5f, frontZ - 2.6f, 0f);
            Add(into, ground, OpsProp.LightPole, 12.5f, frontZ - 2.6f, 0f);
        }

        // 6. Hermetically sealed perimeter walls along all 12 polygon facets; breached facets collapse into WreckedWall rubble gaps.
        static void FillWallSpan(List<OpsPiece> target, IOpsGround g, byte fortLv, float ax, float az, float bx, float bz, float outYaw, float wireYaw, bool breached)
        {
            float dx = bx - ax, dz = bz - az;
            float len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 1.5f) return;
            float tx = dx / len, tz = dz / len;
            float step = fortLv >= 3 ? 3.85f : fortLv == 2 ? 5.65f : 5.75f;
            int count = Math.Max(1, (int)MathF.Ceiling(len / step));
            float stride = len / count;
            OpsProp prop = fortLv == 1 ? OpsProp.Wire6 : fortLv == 2 ? OpsProp.BarrierHesco6 : OpsProp.Twall4;
            float yaw = fortLv == 1 ? wireYaw : outYaw;
            for (int k = 0; k < count; k++)
            {
                float frac = (k + 0.5f) / count;
                float s = (k + 0.5f) * stride;
                float px = ax + tx * s, pz = az + tz * s;
                if (breached && frac > 0.25f && frac < 0.75f)
                {
                    if (MathF.Abs(frac - 0.5f) > 0.10f)
                        AddWall(target, g, OpsProp.WreckedWall, px, pz, frac < 0.5f ? outYaw : Wrap(outYaw + 180f));
                    continue;
                }
                AddWall(target, g, prop, px, pz, yaw);
            }
        }

        float gateHalfGap = fort >= 3 ? 5.85f : 5.45f;
        for (int e = 0; e < PerimeterSides; e++)
        {
            (float ax, float az) = poly[e];
            (float bx, float bz) = poly[(e + 1) % PerimeterSides];
            float dx = bx - ax, dz = bz - az;
            float len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 4f) continue;
            float tx = dx / len, tz = dz / len;
            float mx = 0.5f * (ax + bx), mz = 0.5f * (az + bz);
            float nx = tz, nz = -tx;
            if (nx * mx + nz * mz < 0f) { nx = -nx; nz = -nz; }
            float outYaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI));
            float wireYaw = Wrap(outYaw + 90f);
            bool gateEdge = e == 11 || e == 5;
            bool breached = ((breachedMask >> e) & 1) != 0;

            if (gateEdge)
            {
                float minX = MathF.Min(ax, bx), maxX = MathF.Max(ax, bx);
                float edgeZ = 0.5f * (az + bz);
                FillWallSpan(into, ground, fort, minX, edgeZ, -gateHalfGap, edgeZ, outYaw, wireYaw, breached);
                FillWallSpan(into, ground, fort, gateHalfGap, edgeZ, maxX, edgeZ, outYaw, wireYaw, breached);
            }
            else
            {
                FillWallSpan(into, ground, fort, ax, az, bx, bz, outYaw, wireYaw, breached);
            }

            // Layered outer concertina razor-wire apron outside HESCO/T-walls on non-gate facets (blown clear across breaches).
            if (fort >= 2 && !gateEdge)
            {
                int wCount = Math.Max(1, (int)MathF.Floor((len - 4f) / 6.0f));
                for (int k = 0; k < wCount; k++)
                {
                    float frac = (k + 0.5f) / wCount;
                    if (breached && frac > 0.25f && frac < 0.75f) continue;
                    float s = 2.0f + frac * (len - 4f);
                    AddWall(into, ground, OpsProp.Wire6, ax + tx * s + nx * 2.4f, az + tz * s + nz * 2.4f, wireYaw);
                }
            }

            // Outer earth berms reinforcing flank facets.
            if (!gateEdge && (e % 2 == 0))
            {
                Add(into, ground, OpsProp.Berm6, mx + nx * (fort >= 2 ? 4.4f : 2.8f), mz + nz * (fort >= 2 ? 4.4f : 2.8f), outYaw);
            }
        }
    }

    /// <summary>
    /// Plans live defensive emplacement and escort defense vehicle slots integrated tightly along the FOB perimeter
    /// bastions based on standing Fortification and Security upgrade levels. Pure &amp; deterministic in base space.
    /// </summary>
    public static void DefenseSlots(IReadOnlyList<OpsPlot> plots, byte fortify, byte security, List<OpsDefenseSlot> into)
    {
        into.Clear();
        if (fortify == 0 && security == 0) return;

        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        float frontZ = poly[0].Z;
        float rearZ = poly[6].Z;

        static void AddAtVertex(ReadOnlySpan<(float X, float Z)> p, List<OpsDefenseSlot> target, int slotId, OpsDefenseKind kind, OpsModule src, int vertIndex, float outOffset, float yawOffset = 0f)
        {
            (float vx, float vz) = p[vertIndex];
            float len = MathF.Sqrt(vx * vx + vz * vz);
            if (len < 1f) return;
            float nx = vx / len, nz = vz / len;
            float yaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI) + yawOffset);
            target.Add(new OpsDefenseSlot(slotId, kind, src, vx + nx * outOffset, vz + nz * outOffset, yaw));
        }

        // Fortification L1: 2x live MG emplacements cleanly outside front & rear checkpoint flanks.
        if (fortify >= 1)
        {
            into.Add(new OpsDefenseSlot(1, OpsDefenseKind.MgEmplacement, OpsModule.PerimeterWire, -13.5f, frontZ + 5.5f, -18f));
            into.Add(new OpsDefenseSlot(2, OpsDefenseKind.MgEmplacement, OpsModule.PerimeterWire, 13.5f, rearZ - 5.5f, 162f));
        }
        // Fortification L2: 2x live 23mm AAA emplacements outside NE/NW bastions + 1x live ATGM guarding front gate.
        if (fortify >= 2)
        {
            AddAtVertex(poly, into, 3, OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HescoWalls, 1, 5.8f);
            AddAtVertex(poly, into, 4, OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HescoWalls, 10, 5.8f);
            into.Add(new OpsDefenseSlot(5, OpsDefenseKind.AtgmEmplacement, OpsModule.HescoWalls, 13.5f, frontZ + 5.5f, 15f));
        }
        // Fortification L3: 2x live MANPADS outside E/W bastions + 1x rear ATGM + 2x SE/SW 23mm AAA.
        if (fortify >= 3)
        {
            AddAtVertex(poly, into, 6, OpsDefenseKind.ManpadsEmplacement, OpsModule.HardenedBastion, 2, 5.8f);
            AddAtVertex(poly, into, 7, OpsDefenseKind.ManpadsEmplacement, OpsModule.HardenedBastion, 9, 5.8f);
            into.Add(new OpsDefenseSlot(8, OpsDefenseKind.AtgmEmplacement, OpsModule.HardenedBastion, -13.5f, rearZ - 5.5f, 195f));
            AddAtVertex(poly, into, 9, OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HardenedBastion, 4, 5.8f);
            AddAtVertex(poly, into, 10, OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HardenedBastion, 7, 5.8f);
        }

        // Security L1-L3: live AA / radar / C-RAM escorts parked tangentially on dedicated exterior gravel hardstands.
        if (security >= 1)
            AddAtVertex(poly, into, 11, OpsDefenseKind.AaTruckEscort, OpsModule.ShoradPost, 0, 11.5f, 90f);
        if (security >= 2)
            AddAtVertex(poly, into, 12, OpsDefenseKind.RadarTruckEscort, OpsModule.SamRadarScreen, 3, 11.5f, 90f);
        if (security >= 3)
            AddAtVertex(poly, into, 13, OpsDefenseKind.SpaagEscort, OpsModule.CramAirShield, 8, 11.5f, 90f);
    }

    /// <summary>Where the module's truck parks: on its radial pad along the ring road.</summary>
    public static void TruckSpot(in OpsPlot plot, out float x, out float z, out float yaw) => ToBase(in plot, 0f, 0f, 0f, out x, out z, out yaw);

    /// <summary>Point on the ring road a truck turns off from to reach its pad.</summary>
    public static void TurnOff(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -4.5f, -9.5f, 0f, out x, out z, out _);

    /// <summary>Behind the truck's spot and slightly road-side, where it aligns before pulling onto its pad.</summary>
    public static void Approach(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -1.0f, -8.0f, 0f, out x, out z, out _);

    /// <summary>Where a truck is sent to stop: a metre past its spot, square on the gravel pad.</summary>
    public static void ParkAim(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -0.6f, 1f, 0f, out x, out z, out _);

    /// <summary>Where a truck pulling off its pad rejoins its ring road: ahead of the plot, road-side.</summary>
    public static void Merge(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -4.5f, 9.0f, 0f, out x, out z, out _);

    /// <summary>Where trucks join the south entry road: outside the rear gate, with room to align.</summary>
    public static void LaneEntry(IReadOnlyList<OpsPlot> plots, out float x, out float z)
    {
        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        x = 0f;
        z = poly[6].Z - 22f;
    }

    /// <summary>Out past the front gate: trucks leaving the base drive here first.</summary>
    public static void Exit(IReadOnlyList<OpsPlot> plots, out float x, out float z)
    {
        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        x = 0f;
        z = poly[0].Z + 26f;
    }

    /// <summary>Convenience overload using default minimum front exit distance.</summary>
    public static void Exit(out float x, out float z)
    {
        x = 0f;
        z = 48f;
    }

    /// <summary>
    /// Builds the full one-way inbound waypoint path in base space: Rear Entry -> Rear Gate -> Ring Road arc ->
    /// Approach -> ParkAim. Never drives through props or against traffic.
    /// </summary>
    public static void InboundWaypoints(IReadOnlyList<OpsPlot> plots, in OpsPlot plot, List<(float X, float Z)> into)
    {
        into.Clear();
        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        float rearZ = poly[6].Z;
        into.Add((0f, rearZ - 22f));
        into.Add((0f, rearZ - 2f));

        if (plot.Ring == 0)
        {
            into.Add((0f, -Ring1RoadR));
            Approach(in plot, out float ax, out float az);
            ParkAim(in plot, out float px, out float pz);
            into.Add((ax, az));
            into.Add((px, pz));
            return;
        }

        float ringR = plot.Ring == 1 ? Ring1RoadR : Ring2RoadR;
        if (rearZ - 2f < -ringR - 4f) into.Add((0f, -ringR));
        float plotAz = MathF.Atan2(plot.X, plot.Z) * (180f / MathF.PI);
        float startAz = plot.Side > 0 ? 180f : -180f;
        float targetAz = plot.Side > 0 ? MathF.Max(plotAz + 12f, 20f) : MathF.Min(plotAz - 12f, -20f);
        float span = targetAz - startAz;
        int steps = Math.Clamp((int)MathF.Ceiling(MathF.Abs(span) / 42f), 1, 5);
        for (int s = 1; s <= steps; s++)
        {
            float a = (startAz + span * (s / (float)steps)) * (MathF.PI / 180f);
            into.Add((MathF.Sin(a) * ringR, MathF.Cos(a) * ringR));
        }
        Approach(in plot, out float rax, out float raz);
        ParkAim(in plot, out float rpx, out float rpz);
        into.Add((rax, raz));
        into.Add((rpx, rpz));
    }

    /// <summary>
    /// Builds the full one-way outbound waypoint path in base space: Merge -> Ring Road arc -> Front Gate -> Front Exit.
    /// </summary>
    public static void OutboundWaypoints(IReadOnlyList<OpsPlot> plots, in OpsPlot plot, List<(float X, float Z)> into)
    {
        into.Clear();
        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        float frontZ = poly[0].Z;

        if (plot.Ring == 0)
        {
            into.Add((plot.X, plot.Z + 9f));
            into.Add((0f, Ring1RoadR));
            into.Add((0f, frontZ + 2f));
            into.Add((0f, frontZ + 26f));
            return;
        }

        Merge(in plot, out float mx, out float mz);
        into.Add((mx, mz));
        float ringR = plot.Ring == 1 ? Ring1RoadR : Ring2RoadR;
        float plotAz = MathF.Atan2(plot.X, plot.Z) * (180f / MathF.PI);
        float startAz = plot.Side > 0 ? MathF.Max(plotAz - 15f, 10f) : MathF.Min(plotAz + 15f, -10f);
        float span = -startAz;
        int steps = Math.Clamp((int)MathF.Ceiling(MathF.Abs(span) / 42f), 1, 5);
        for (int s = 1; s <= steps; s++)
        {
            float a = (startAz + span * (s / (float)steps)) * (MathF.PI / 180f);
            into.Add((MathF.Sin(a) * ringR, MathF.Cos(a) * ringR));
        }
        into.Add((0f, frontZ + 2f));
        into.Add((0f, frontZ + 26f));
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

    /// <summary>Axis-aligned bounding box enclosing the adaptive polygonal perimeter.</summary>
    public static void Bounds(IReadOnlyList<OpsPlot> plots, out float xl, out float xr, out float zr, out float zf)
    {
        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        xl = zr = float.MaxValue;
        xr = zf = float.MinValue;
        for (int i = 0; i < PerimeterSides; i++)
        {
            xl = MathF.Min(xl, poly[i].X);
            xr = MathF.Max(xr, poly[i].X);
            zr = MathF.Min(zr, poly[i].Z);
            zf = MathF.Max(zf, poly[i].Z);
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
