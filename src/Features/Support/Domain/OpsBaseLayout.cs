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
/// Procedural center-out radial FOB layout. A base founds with the Command Post at the centre (0, 0) surrounded by a
/// circular inner ring road, then grows organically outward through radial sectors on Ring 1 (6 inner sectors) and
/// Ring 2 (10 outer sectors), steering around trees, water, roads and steep slopes. Trucks enter through the rear
/// gate, follow the one-way ring road clockwise (west) or counterclockwise (east) to their radial pad, and leave
/// forward through the front gate. Fortifications wrap the actual compound silhouette in an adaptive 12-sided bastion
/// polygon (never a fixed rectangle) that scales through three Fortification and three Security tiers.
/// </summary>
internal static class OpsBaseLayout
{
    // Geometry in metres. Plot space: u away from the ring road (0 on the truck's centre line), v forward along the truck.
    public const float LaneHalf = 4.5f, TruckHalfW = 1.5f, TruckHalfL = 5f;
    public const float PlotU0 = 3.8f, PlotU1 = 21f, PlotHalfV = 10f;
    public const float Ring1RoadR = 22.0f, Ring1PadR = 28.5f;
    public const float Ring2RoadR = 56.0f, Ring2PadR = 62.5f;
    public const float HubTruckX = -8.0f, HubTruckZ = 0.0f;
    public const int PerimeterSides = 12;

    private const float MaxPlotSpreadM = 2.5f, MaxTruckSpreadM = 0.95f, MaxRoadStepM = 2.2f;
    private const float PropJitterM = 0.3f, PropJitterDeg = 4f, PlotJitterDeg = 2.0f, MinPlotSeparationM = 21.5f;

    // Sector azimuths in degrees clockwise from +Z (front). Ring 1: 6 sectors; Ring 2: 10 sectors.
    // East (> 0) drives CCW (yaw = az - 90, side = +1); West (< 0) drives CW (yaw = az + 90, side = -1).
    private static readonly float[] Ring1Angles = { 46f, -46f, 90f, -90f, 134f, -134f };
    private static readonly float[] Ring2Angles = { 24f, -24f, 57f, -57f, 90f, -90f, 123f, -123f, 156f, -156f };

    private static readonly string[] PropNames =
    {
        "tent_s", "tent_m", "tent_l", "tent_m_net", "tent_l_net", "net_vehicle", "net_small", "tarp_shade",
        "sandbag_2", "sandbag_4", "sandbag_corner", "hesco_3", "hesco_corner", "berm_6", "wire_6", "mg_nest", "watchtower", "gate", "light_tower", "revetment_u",
        "genset", "bladder", "shelter_iso", "ammo_rows", "crates_s", "jerrycans", "drums", "pallets", "table_radio", "cable_drums",
        "mast_lpda", "mast_whips", "mast_lattice", "dish_tripod", "dish_trailer", "radar_trailer", "jammer_trailer",
        "asat_erector", "propellant_tanks", "lz_panels", "windsock", "aiming_circle", "light_pole",
        "hub_pad", "pad_gravel", "helipad_mat", "twall_4", "twall_corner", "bunker_cmd", "bunker_guard", "flagpole", "checkpoint_heavy", "revetment_heavy", "barrier_hesco_6", "radar_mast_ad",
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
        (16.62f, 16.62f), (13.0f, 7.4f), (14.36f, 14.14f), (3.96f, 1.36f), (2.7f, 2.9f), (7.88f, 6.02f), (3.8f, 4.08f), (2.0f, 3.08f), (11.96f, 4.3f), (10.46f, 10.28f), (6.02f, 1.22f), (3.4f, 3.2f),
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

    // Recipes in plot space, by module (0..23). Yaw 0 faces +V, 90 faces outward (+U), -90 faces inward (-U, toward the road/hub).
    // Everything non-nested stays within u in [3.8, 21.0], v in [-10, +10] and >= 0.8 m apart.
    private static readonly Item[][] Recipes =
    {
        // 0 Command post: central courtyard CP tent under its net, command flagpole dead centre, masts, duty radio, genset.
        new[]
        {
            new Item(OpsProp.TentLNet, 15.0f, 0f, -90f), new Item(OpsProp.Flagpole, 8.6f, 0f, 0f),
            new Item(OpsProp.MastLpda, 7.0f, -6.5f, 0f), new Item(OpsProp.MastWhips, 5.8f, 7.2f, 0f),
            new Item(OpsProp.TableRadio, 5.2f, 1.5f, -90f), new Item(OpsProp.Genset, 19.0f, -8.2f, 0f),
            new Item(OpsProp.Jerrycans, 19.5f, 8.0f, 20f), new Item(OpsProp.LightPole, 12.5f, 8.4f, 0f),
        },
        // 1 Logistics hub: the supply dump.
        new[]
        {
            new Item(OpsProp.AmmoRows, 10f, -4.5f, 90f), new Item(OpsProp.Pallets, 6.5f, 6.2f, 0f), new Item(OpsProp.Pallets, 6.5f, 8.3f, 0f),
            new Item(OpsProp.Bladder, 16f, 5f, 0f), new Item(OpsProp.Drums, 6f, -8f, 0f), new Item(OpsProp.Jerrycans, 5.5f, -4.5f, 0f),
            new Item(OpsProp.TentM, 17.3f, -5f, 90f),
        },
        // 2 Fortified FOB (Core L3 HQ complex): hardened command bunker, HESCO corners, MG nest, generator.
        new[]
        {
            new Item(OpsProp.BunkerCmd, 14.2f, 0f, -90f), new Item(OpsProp.HescoCorner, 5.5f, 7.2f, 0f), new Item(OpsProp.HescoCorner, 5.5f, -7.2f, 90f),
            new Item(OpsProp.CratesS, 7.2f, 0f, 90f), new Item(OpsProp.Genset, 12.5f, -7.8f, 0f),
            new Item(OpsProp.LightPole, 11.5f, 7.8f, 0f), new Item(OpsProp.MgNest, 18.6f, 7.4f, 90f),
        },
        // 3 Battery: blast wall by the gun truck, ammunition under a net, the aiming circle.
        new[]
        {
            new Item(OpsProp.Sandbag4, 5f, 1f, 90f), new Item(OpsProp.CratesS, 7.5f, -5.5f, 0f), new Item(OpsProp.CratesS, 7.5f, 6f, 15f),
            new Item(OpsProp.TarpShade, 12f, 0.5f, 90f), new Item(OpsProp.TableRadio, 12f, 0.5f, -90f, true), new Item(OpsProp.AimingCircle, 11f, 8.5f, 0f),
            new Item(OpsProp.Jerrycans, 7f, -8.5f, 30f), new Item(OpsProp.NetSmall, 17.9f, -3.4f, 90f), new Item(OpsProp.AmmoRows, 17.9f, -3.4f, 90f, true),
        },
        // 4 Fire direction: FDC tent, whip mast, generator.
        new[]
        {
            new Item(OpsProp.TentMNet, 12.5f, 0f, -90f), new Item(OpsProp.MastWhips, 6f, 7f, 0f), new Item(OpsProp.Genset, 6f, -6.5f, 90f),
            new Item(OpsProp.SandbagCorner, 19f, 7.5f, 0f), new Item(OpsProp.SandbagCorner, 19f, -7.5f, 90f), new Item(OpsProp.CableDrums, 18.5f, 0f, 0f),
        },
        // 5 Precision cell: counter-battery radar, guided-round stock.
        new[]
        {
            new Item(OpsProp.RadarTrailer, 10f, 1.5f, 0f), new Item(OpsProp.Hesco3, 16.5f, 1.5f, 90f), new Item(OpsProp.AmmoRows, 11.5f, -6.5f, 0f),
            new Item(OpsProp.CratesS, 6.4f, 6.5f, 20f), new Item(OpsProp.MastWhips, 16f, 7.6f, 0f),
        },
        // 6 Ground station: dishes and the uplink shelter.
        new[]
        {
            new Item(OpsProp.DishTrailer, 9f, -2.5f, 30f), new Item(OpsProp.DishTripod, 13f, 6.5f, 200f), new Item(OpsProp.ShelterIso, 14.2f, -7.5f, 90f),
            new Item(OpsProp.Genset, 6f, 6.5f, 90f), new Item(OpsProp.MastLpda, 18f, 0f, 0f),
        },
        // 7 Tracking array: search radar and a guyed relay mast.
        new[]
        {
            new Item(OpsProp.RadarTrailer, 10f, 3.5f, 45f), new Item(OpsProp.MastLattice, 16.5f, -5f, 0f), new Item(OpsProp.TentM, 7.5f, -6f, -90f),
            new Item(OpsProp.Genset, 5.5f, 7.5f, 0f),
        },
        // 8 Launch complex: the ASAT erector on its blast plate, propellant in a revetment.
        new[]
        {
            new Item(OpsProp.AsatErector, 12.5f, 0f, 90f), new Item(OpsProp.PropellantTanks, 12.5f, -7.2f, 0f), new Item(OpsProp.Sandbag4, 4.5f, 0f, 90f),
            new Item(OpsProp.Windsock, 5.6f, 7.9f, 0f), new Item(OpsProp.LightPole, 5f, -8.5f, 0f),
        },
        // 9 EW detachment: trailer jammer and the operators' shade by the jammer truck.
        new[]
        {
            new Item(OpsProp.JammerTrailer, 10f, -3f, 0f), new Item(OpsProp.MastWhips, 14.5f, 5.5f, 0f), new Item(OpsProp.TarpShade, 8.5f, 6f, 0f),
            new Item(OpsProp.TableRadio, 8.5f, 6f, 180f, true), new Item(OpsProp.Genset, 5.6f, -8f, 90f), new Item(OpsProp.CableDrums, 15.5f, -4f, 30f),
        },
        // 10 Network cell: intrusion shelter and its relay mast.
        new[]
        {
            new Item(OpsProp.ShelterIso, 11.5f, -1f, 90f), new Item(OpsProp.MastLattice, 17f, 5.5f, 0f), new Item(OpsProp.Genset, 6.5f, 6.5f, 0f),
            new Item(OpsProp.CableDrums, 6.5f, -6f, 0f), new Item(OpsProp.TarpShade, 12f, -7f, 0f),
        },
        // 11 Data center: shelters in a row on generators, fuel bladder, blast wall.
        new[]
        {
            new Item(OpsProp.ShelterIso, 10.5f, 5f, 90f), new Item(OpsProp.ShelterIso, 10.5f, -0.5f, 90f), new Item(OpsProp.Genset, 17f, 5f, 90f),
            new Item(OpsProp.Genset, 17f, -0.5f, 90f), new Item(OpsProp.Bladder, 11.5f, -7f, 0f), new Item(OpsProp.Hesco3, 19.8f, 2.3f, 90f),
            new Item(OpsProp.CableDrums, 5.5f, 8.5f, 0f),
        },
        // 12 Team hide: the team's tent under a net beside its vehicle.
        new[]
        {
            new Item(OpsProp.TentMNet, 13f, 0f, -90f), new Item(OpsProp.CratesS, 7.2f, -6.4f, 0f), new Item(OpsProp.Jerrycans, 7f, 6.5f, 0f),
            new Item(OpsProp.Sandbag2, 18.5f, 7.5f, 0f),
        },
        // 13 Air cell: expedient aluminum AM-2 matting helipad, windsock, floodlight, flight stores.
        new[]
        {
            new Item(OpsProp.HelipadMat, 13.8f, 0f, 0f, true), new Item(OpsProp.Windsock, 5.5f, 7.9f, 0f),
            new Item(OpsProp.LightPole, 5.4f, -8.3f, 0f), new Item(OpsProp.CratesS, 18.2f, -8.5f, 0f),
            new Item(OpsProp.Jerrycans, 5.0f, 0f, 0f),
        },
        // 14 Strike cell: demolition team's tent and charges.
        new[]
        {
            new Item(OpsProp.TentLNet, 14f, 0f, -90f), new Item(OpsProp.CratesS, 6.4f, -7.2f, 0f), new Item(OpsProp.CratesS, 6.4f, 7.2f, 25f),
            new Item(OpsProp.SandbagCorner, 19.8f, -8.5f, 0f), new Item(OpsProp.SandbagCorner, 19.8f, 8.5f, 90f),
        },
        // 15 Aid station: the aid tent, medical stores and water, a generator behind.
        new[]
        {
            new Item(OpsProp.TentM, 13f, 0f, -90f), new Item(OpsProp.CratesS, 7f, -6.4f, 0f), new Item(OpsProp.Jerrycans, 6.5f, 6.5f, 0f),
            new Item(OpsProp.Genset, 18.5f, 6.8f, 90f), new Item(OpsProp.Sandbag2, 19.5f, -7.5f, 0f), new Item(OpsProp.LightPole, 11f, 8.5f, 0f),
        },
        // 16 Flight school: the classroom under its net, the briefing radio, a whip mast, the generator.
        new[]
        {
            new Item(OpsProp.TentLNet, 14f, 0f, -90f), new Item(OpsProp.TableRadio, 5.5f, 1.5f, -90f), new Item(OpsProp.MastWhips, 6f, 7f, 0f),
            new Item(OpsProp.CratesS, 6.2f, -6.5f, 0f), new Item(OpsProp.Genset, 19.4f, -7.8f, 0f), new Item(OpsProp.LightPole, 11f, 8.5f, 0f),
        },
        // 17 Tactics cell: two shelters in a row for the briefings and the EW trainer, dish, relay mast, generator.
        new[]
        {
            new Item(OpsProp.ShelterIso, 12f, 0f, 90f), new Item(OpsProp.ShelterIso, 12f, 4.2f, 90f), new Item(OpsProp.MastLattice, 16.5f, -6.5f, 0f),
            new Item(OpsProp.DishTripod, 6f, 6.5f, 200f), new Item(OpsProp.Genset, 6f, -7f, 90f), new Item(OpsProp.CableDrums, 19f, 6f, 0f),
        },
        // 18 PerimeterWire (Fortification L1): field engineering post, HESCO blocks, barrier stores.
        new[]
        {
            new Item(OpsProp.TarpShade, 10.0f, 0f, 90f), new Item(OpsProp.TableRadio, 10.0f, 0f, -90f, true),
            new Item(OpsProp.Hesco3, 17.5f, 5.8f, 90f), new Item(OpsProp.Hesco3, 17.5f, -5.8f, 90f),
            new Item(OpsProp.Pallets, 6.6f, -7.2f, 0f), new Item(OpsProp.CratesS, 6.8f, 7.2f, 0f),
            new Item(OpsProp.CableDrums, 16.5f, 0f, 0f), new Item(OpsProp.LightPole, 12.5f, 8.0f, 0f),
        },
        // 19 HescoWalls (Fortification L2): combat engineer bastion with guard pillbox, watchtower, ammo.
        new[]
        {
            new Item(OpsProp.BunkerGuard, 17.8f, 0f, 90f), new Item(OpsProp.Watchtower, 17.2f, 6.8f, 90f),
            new Item(OpsProp.HescoCorner, 5.5f, 7.4f, 0f), new Item(OpsProp.HescoCorner, 5.5f, -7.4f, 90f),
            new Item(OpsProp.TentS, 10.5f, -5.8f, 0f), new Item(OpsProp.AmmoRows, 10.0f, 3.8f, 0f),
            new Item(OpsProp.LightPole, 5.4f, 0f, 0f),
        },
        // 20 HardenedBastion (Fortification L3): armored command bunker, concrete T-wall bastions, light tower.
        new[]
        {
            new Item(OpsProp.BunkerCmd, 14.2f, 0f, 90f), new Item(OpsProp.TwallCorner, 18.6f, 7.6f, 0f),
            new Item(OpsProp.TwallCorner, 18.6f, -7.6f, 90f), new Item(OpsProp.AmmoRows, 7.5f, -6.8f, 0f),
            new Item(OpsProp.Genset, 6.6f, 7.4f, 0f), new Item(OpsProp.LightTower, 12.5f, 7.6f, 0f),
        },
        // 21 ShoradPost (Security L1): AA gun revetment, ammo point, spotting post.
        new[]
        {
            new Item(OpsProp.RevetmentU, 15.5f, 0f, 90f), new Item(OpsProp.AmmoRows, 7.4f, -7.2f, 0f),
            new Item(OpsProp.Sandbag4, 4.8f, 6.8f, 90f), new Item(OpsProp.TableRadio, 7.6f, 7.2f, -90f),
            new Item(OpsProp.Jerrycans, 6.8f, 0.5f, 0f), new Item(OpsProp.LightPole, 15.0f, 8.2f, 0f),
        },
        // 22 SamRadarScreen (Security L2): air-defense radar mast, fire-control shelter, tracking radar.
        new[]
        {
            new Item(OpsProp.RadarMastAd, 18.2f, 6.4f, 0f), new Item(OpsProp.RadarTrailer, 11.5f, 4.8f, 0f),
            new Item(OpsProp.ShelterIso, 14.2f, -5.8f, 90f), new Item(OpsProp.Genset, 6.4f, -7.0f, 0f),
            new Item(OpsProp.CableDrums, 6.4f, 6.2f, 0f), new Item(OpsProp.Hesco3, 19.0f, -0.5f, 90f),
        },
        // 23 CramAirShield (Security L3): heavy concrete revetment, secondary IADS radar tower, dual gensets.
        new[]
        {
            new Item(OpsProp.RevetmentHeavy, 15.2f, 0f, 90f), new Item(OpsProp.RadarMastAd, 17.5f, -7.8f, 0f),
            new Item(OpsProp.Genset, 6.2f, -7.4f, 0f), new Item(OpsProp.Genset, 6.2f, 7.4f, 0f),
            new Item(OpsProp.LightTower, 14.5f, 7.8f, 0f), new Item(OpsProp.CableDrums, 6.4f, 0f, 0f),
        },
    };

    public static string PrefabName(OpsProp prop) => "OpsProp_" + PropNames[(int)prop];

    public static int PropCount => PropNames.Length;

    public static (float W, float D) Foot(OpsProp prop) => Feet[(int)prop];

    /// <summary>Flat ground surfaces (gravel pads, helipads) that vertical props and trucks stand on top of.</summary>
    public static bool IsGroundPad(OpsProp prop) => prop is OpsProp.HubPad or OpsProp.PadGravel or OpsProp.HelipadMat or OpsProp.LzPanels;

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
        return TryPlan(ground, Array.Empty<OpsPlot>(), OpsModule.CommandPost, seed, out commandPost) && commandPost.Ring == 0;
    }

    /// <summary>A representative grown base (Core + Defense + 4 branches) for sizing new ground.</summary>
    public static readonly OpsModule[] FullBase =
    {
        OpsModule.CommandPost, OpsModule.LogisticsHub, OpsModule.FortifiedFob, OpsModule.PerimeterWire, OpsModule.ShoradPost,
        OpsModule.Battery, OpsModule.GroundStation, OpsModule.EwDetachment, OpsModule.TeamHide, OpsModule.FireDirection,
    };

    /// <summary>
    /// Plans every module of <paramref name="modules"/> on this ground in order, the command post at Ring 0:
    /// false when any finds no plot. <paramref name="plots"/> gets one plot per module, in the same order.
    /// </summary>
    public static bool PlanAll(IOpsGround ground, IReadOnlyList<OpsModule> modules, int seed, List<OpsPlot> plots)
    {
        plots.Clear();
        if (!FoundingFits(ground, seed, out OpsPlot commandPost)) return false;
        for (int i = 0; i < modules.Count; i++)
        {
            OpsPlot plot = commandPost;
            if (modules[i] != OpsModule.CommandPost && !TryPlan(ground, plots, modules[i], seed, out plot)) return false;
            plots.Add(plot);
        }
        return true;
    }

    /// <summary>
    /// Finds a radial plot for <paramref name="module"/> growing outward from the centre hub (Ring 0 -> Ring 1 -> Ring 2).
    /// Steers around obstacles with radial shift and angular nudge; false when no drivable sector remains.
    /// </summary>
    public static bool TryPlan(IOpsGround ground, IReadOnlyList<OpsPlot> existing, OpsModule module, int seed, out OpsPlot plot)
    {
        uint rng = Hash((uint)seed, (uint)module, 0x9E37u);
        if (module == OpsModule.CommandPost)
        {
            // Center hub: truck parks just left (or right if left is blocked) of centre so the CP courtyard straddles (0, 0).
            for (int k = 0; k < 2; k++)
            {
                sbyte side = k == 0 ? (sbyte)1 : (sbyte)-1;
                float cx = side > 0 ? HubTruckX : -HubTruckX;
                float jx = (Unit(ref rng) * 2f - 1f) * 0.25f;
                float jz = (Unit(ref rng) * 2f - 1f) * 0.25f;
                float jyaw = (Unit(ref rng) * 2f - 1f) * 1.5f;
                var candidate = new OpsPlot(module, 0, side, cx + jx, HubTruckZ + jz, Wrap(jyaw));
                if (!Taken(existing, candidate) && PlotFits(ground, candidate))
                {
                    plot = candidate;
                    return true;
                }
            }
            plot = default;
            return false;
        }

        int west = 0, east = 0;
        for (int i = 0; i < existing.Count; i++)
        {
            if (existing[i].Ring == 0) continue;
            if (existing[i].Side < 0) west++;
            else east++;
        }
        sbyte pref = PreferredSide(module);
        if (pref == 0) pref = west < east ? (sbyte)-1 : (sbyte)1;
        else if ((pref < 0 ? west - east : east - west) >= 2) pref = (sbyte)-pref;

        ref readonly OpsModuleDef def = ref OpsDoctrine.Def(module);
        // Core and L1-L2 modules grow tight around the central hub first (Ring 1), then spill organically into Ring 2.
        // Security L2-L3 prefer forward/outer Ring 2 sectors when Ring 1 is busy, giving wide air-defense arcs.
        bool outerFirst = def.IsSecurity && def.Level >= 2 && existing.Count >= 4;
        for (int pass = 0; pass < 2; pass++)
        {
            sbyte ring = (sbyte)(outerFirst ? (pass == 0 ? 2 : 1) : (pass == 0 ? 1 : 2));
            float basePadR = ring == 1 ? Ring1PadR : Ring2PadR;
            float[] angles = ring == 1 ? Ring1Angles : Ring2Angles;
            // Core / Logistics prefer rear & flank sectors; Security prefers forward/flank sectors; others start near front/flank.
            bool rearBias = def.IsCore || def.IsSkill;

            for (int sidePass = 0; sidePass < 2; sidePass++)
            {
                sbyte wantSide = sidePass == 0 ? pref : (sbyte)-pref;
                int count = angles.Length;
                for (int idx = 0; idx < count; idx++)
                {
                    int i = rearBias ? count - 1 - idx : idx;
                    float azDeg = angles[i];
                    sbyte side = azDeg < 0f ? (sbyte)-1 : (sbyte)1;
                    if (side != wantSide) continue;

                    // Verify the ring road arc leading to this sector is drivable.
                    if (!RingRoadClear(ground, ring, side, azDeg)) continue;

                    for (int attempt = 0; attempt < 5; attempt++)
                    {
                        float rShift = attempt < 3 ? attempt * (ring == 1 ? 1.25f : 2.5f) : 0f;
                        float aShift = attempt == 3 ? -6f : attempt == 4 ? 6f : 0f;
                        float az = azDeg + aShift + (Unit(ref rng) * 2f - 1f) * 1.2f;
                        float r = basePadR + rShift + (Unit(ref rng) * 2f - 1f) * 0.25f;
                        float rad = az * (MathF.PI / 180f);
                        float px = MathF.Sin(rad) * r;
                        float pz = MathF.Cos(rad) * r;
                        // East (side +1) drives CCW (az - 90), West (side -1) drives CW (az + 90).
                        float yaw = Wrap(az - side * 90f + (Unit(ref rng) * 2f - 1f) * PlotJitterDeg);
                        var candidate = new OpsPlot(module, ring, side, px, pz, yaw);
                        if (Taken(existing, candidate) || !PlotFits(ground, candidate)) continue;
                        plot = candidate;
                        return true;
                    }
                }
            }
        }

        plot = default;
        return false;
    }

    /// <summary>
    /// The plot's props in base space, jittered by the base seed, including a gravel truck hardstand and (for the Command Post)
    /// the central octagonal command courtyard pad. Props over bad ground or overlapping neighbours are omitted.
    /// </summary>
    public static void Expand(in OpsPlot plot, int seed, IOpsGround ground, List<OpsPiece> into)
    {
        // Central command courtyard pad sits right under the Ring 0 hub (0, 0).
        if (plot.Module == OpsModule.CommandPost && plot.Ring == 0)
        {
            if (ground == null || PropFits(ground, OpsProp.HubPad, 0f, 0f, 0f))
                into.Add(new OpsPiece(OpsProp.HubPad, 0f, 0f, 0f));
        }

        // Compacted gravel hardstand directly underneath the module's parked truck pad.
        if (ground == null || PropFits(ground, OpsProp.PadGravel, plot.X, plot.Z, Wrap(plot.Yaw + 90f)))
            into.Add(new OpsPiece(OpsProp.PadGravel, plot.X, plot.Z, Wrap(plot.Yaw + 90f)));

        Item[] recipe = Recipes[(int)plot.Module];
        uint rng = Hash((uint)seed, (uint)plot.Module, 0x51EDu);
        float lastU = 0f, lastV = 0f;
        bool lastPlaced = false;
        for (int i = 0; i < recipe.Length; i++)
        {
            Item it = recipe[i];
            float ju = (Unit(ref rng) * 2f - 1f) * PropJitterM;
            float jv = (Unit(ref rng) * 2f - 1f) * PropJitterM;
            float jy = (Unit(ref rng) * 2f - 1f) * PropJitterDeg;
            float x, z, yaw;
            if (it.Nested && !IsGroundPad(it.Prop))
            {
                // Sits on or under the prop before it, so it goes where that one went, or not at all.
                if (!lastPlaced) continue;
                ToBase(in plot, lastU, lastV, it.Yaw + jy, out x, out z, out yaw);
            }
            else if (IsGroundPad(it.Prop))
            {
                ToBase(in plot, it.U, it.V, it.Yaw, out x, out z, out yaw);
                if (ground != null && !PropFits(ground, it.Prop, x, z, yaw)) continue;
            }
            else
            {
                lastPlaced = false;
                float u = it.U + ju, v = it.V + jv;
                ToBase(in plot, u, v, it.Yaw + jy, out x, out z, out yaw);
                if (Clashes(into, it.Prop, x, z, yaw))
                {
                    u = it.U;
                    v = it.V;
                    ToBase(in plot, u, v, it.Yaw, out x, out z, out yaw);
                    if (Clashes(into, it.Prop, x, z, yaw)) continue;
                }
                if (ground != null && !PropFits(ground, it.Prop, x, z, yaw)) continue;
                lastU = u;
                lastV = v;
                lastPlaced = true;
            }
            if (it.Nested && !IsGroundPad(it.Prop) && ground != null && !PropFits(ground, it.Prop, x, z, yaw)) continue;
            into.Add(new OpsPiece(it.Prop, x, z, yaw));
        }
    }

    /// <summary>The delivery bay before a truck arrives, or the stores left on a lost module's plot.</summary>
    public static void Stores(in OpsPlot plot, bool lost, IOpsGround ground, List<OpsPiece> into)
    {
        ToBase(in plot, 10f, 1f, 0f, out float x, out float z, out float yaw);
        Add(into, ground, OpsProp.Pallets, x, z, yaw);
        ToBase(in plot, 10f, -1.5f, lost ? 18f : 0f, out x, out z, out yaw);
        Add(into, ground, OpsProp.CratesS, x, z, yaw);
        ToBase(in plot, 6f, 4f, 0f, out x, out z, out yaw);
        Add(into, ground, lost ? OpsProp.Drums : OpsProp.LightPole, x, z, yaw);
    }

    /// <summary>
    /// Computes the adaptive 12-sided polygonal perimeter hull around the actual placed plots.
    /// Vertices lie at azimuths 15, 45, 75 ... 345 deg so edge 11->0 is the North Front Gate wall and edge 5->6 is the South Rear Gate wall.
    /// </summary>
    public static void PerimeterPolygon(IReadOnlyList<OpsPlot> plots, Span<(float X, float Z)> verts)
    {
        Span<float> radii = stackalloc float[PerimeterSides];
        const float minR = 25.0f;
        for (int k = 0; k < PerimeterSides; k++) radii[k] = minR;

        // Push every vertex outside all plots that fall near its sector, with /cos(15 deg) so straight chords never clip plots.
        const float invCos15 = 1.0352762f;
        for (int i = 0; plots != null && i < plots.Count; i++)
        {
            OpsPlot p = plots[i];
            for (int c = 0; c < 4; c++)
            {
                float u = (c & 1) == 0 ? -TruckHalfW - 2f : PlotU1 + 4.5f;
                float v = (c & 2) == 0 ? -(PlotHalfV + 2.5f) : (PlotHalfV + 2.5f);
                ToBase(in p, u, v, 0f, out float cx, out float cz, out _);
                float r = MathF.Sqrt(cx * cx + cz * cz) * invCos15 + 3.5f;
                float az = Wrap(MathF.Atan2(cx, cz) * (180f / MathF.PI));
                // Influence the bracketing vertices so the facet hugs the plot's outer arc cleanly.
                for (int k = 0; k < PerimeterSides; k++)
                {
                    float va = (k + 0.5f) * 30f;
                    float da = MathF.Abs(DeltaAngle(az, va));
                    if (da <= 34f)
                    {
                        float w = da <= 18f ? 1f : 1f - (da - 18f) / 16f * 0.12f;
                        radii[k] = MathF.Max(radii[k], r * w);
                    }
                }
            }
        }

        // Smooth sudden inward indentations while keeping the organic compound silhouette.
        Span<float> smooth = stackalloc float[PerimeterSides];
        for (int k = 0; k < PerimeterSides; k++)
        {
            float prev = radii[(k + PerimeterSides - 1) % PerimeterSides];
            float next = radii[(k + 1) % PerimeterSides];
            smooth[k] = MathF.Max(radii[k], 0.5f * (prev + next) - 5.0f);
        }
        // Keep North (11, 0) and South (5, 6) gate walls square across x = 0.
        float northR = MathF.Max(smooth[11], smooth[0]);
        float southR = MathF.Max(smooth[5], smooth[6]);
        smooth[11] = smooth[0] = northR;
        smooth[5] = smooth[6] = southR;

        for (int k = 0; k < PerimeterSides && k < verts.Length; k++)
        {
            float rad = ((k + 0.5f) * 30f) * (MathF.PI / 180f);
            verts[k] = (MathF.Sin(rad) * smooth[k], MathF.Cos(rad) * smooth[k]);
        }
    }

    /// <summary>
    /// Adaptive radial fortifications round the base. Scales across Core (baseline apron &amp; guard posts) and the
    /// dedicated Fortification track (L1 wire/gates/towers -> L2 HESCO bastions &amp; pillboxes -> L3 concrete T-walls &amp; heavy checkpoints).
    /// </summary>
    public static void Perimeter(IReadOnlyList<OpsPlot> plots, byte core, IOpsGround ground, List<OpsPiece> into) =>
        Perimeter(plots, core, 0, 0, ground, into);

    public static void Perimeter(IReadOnlyList<OpsPlot> plots, byte core, byte fortify, byte security, IOpsGround ground, List<OpsPiece> into)
    {
        if (core < 1) return;
        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        float frontZ = poly[0].Z;
        float rearZ = poly[6].Z;

        // Core L2+ adds logistics apron stores and front-gate security pickets.
        if (core >= 2)
        {
            float apronZ = MathF.Min(frontZ - 5.5f, Ring1RoadR - 6.5f);
            Add(into, ground, OpsProp.MgNest, -(LaneHalf + 5.5f), frontZ - 4.5f, -25f);
            Add(into, ground, OpsProp.MgNest, LaneHalf + 5.5f, frontZ - 4.5f, 25f);
            Add(into, ground, OpsProp.Hesco3, -(LaneHalf + 5.5f), frontZ - 1.5f, 0f);
            Add(into, ground, OpsProp.Hesco3, LaneHalf + 5.5f, frontZ - 1.5f, 0f);
            if (apronZ > 11f)
            {
                Add(into, ground, OpsProp.Pallets, -9.5f, apronZ, 0f);
                Add(into, ground, OpsProp.Drums, 9.5f, apronZ, 15f);
            }
        }

        // Core L3 provides baseline L1 perimeter fencing even before dedicated Fortification upgrades are purchased.
        byte fort = Math.Max(fortify, core >= 3 ? (byte)1 : (byte)0);
        if (fort < 1) return;

        // Gates across North (front) and South (rear) roads: field gates at L1-L2, heavy gantry checkpoints at L3.
        OpsProp gateProp = fort >= 3 ? OpsProp.CheckpointHeavy : OpsProp.Gate;
        Add(into, ground, gateProp, 0f, frontZ, 0f);
        Add(into, ground, gateProp, 0f, rearZ, 180f);

        // Light towers illuminating both gate approaches.
        Add(into, ground, OpsProp.LightTower, -9.5f, frontZ + 4.2f, 0f);
        Add(into, ground, OpsProp.LightTower, 9.5f, frontZ + 4.2f, 0f);
        Add(into, ground, OpsProp.LightTower, -9.5f, rearZ - 4.2f, 180f);
        Add(into, ground, OpsProp.LightTower, 9.5f, rearZ - 4.2f, 180f);

        // Corner watchtowers (45, 135, 225, 315 deg -> vertices 1, 4, 7, 10) placed BEFORE walls so walls stop cleanly beside them.
        int[] towerVerts = { 1, 4, 7, 10 };
        for (int i = 0; i < towerVerts.Length; i++)
        {
            int v = towerVerts[i];
            (float vx, float vz) = poly[v];
            float len = MathF.Sqrt(vx * vx + vz * vz);
            if (len < 1f) continue;
            float nx = vx / len, nz = vz / len;
            float yaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI));
            Add(into, ground, OpsProp.Watchtower, vx - nx * 4.2f, vz - nz * 4.2f, yaw);
        }

        // Fortify L2+ adds fortified perimeter pillbox bunkers at the 4 cardinal flank bastions (vertices 2, 3, 8, 9).
        if (fort >= 2)
        {
            int[] bunkerVerts = { 2, 3, 8, 9 };
            for (int i = 0; i < bunkerVerts.Length; i++)
            {
                int v = bunkerVerts[i];
                (float vx, float vz) = poly[v];
                float len = MathF.Sqrt(vx * vx + vz * vz);
                if (len < 1f) continue;
                float nx = vx / len, nz = vz / len;
                float yaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI));
                Add(into, ground, OpsProp.BunkerGuard, vx - nx * 3.8f, vz - nz * 3.8f, yaw);
            }
        }

        // Fortify L3 reinforces outer bastion corners with concrete T-wall corners.
        if (fort >= 3)
        {
            for (int i = 0; i < towerVerts.Length; i++)
            {
                int v = towerVerts[i];
                (float vx, float vz) = poly[v];
                float len = MathF.Sqrt(vx * vx + vz * vz);
                if (len < 1f) continue;
                float nx = vx / len, nz = vz / len;
                float yaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI));
                Add(into, ground, OpsProp.TwallCorner, vx + nx * 1.4f, vz + nz * 1.4f, yaw);
            }
        }

        // Security L2+ adds an elevated air-defense radar mast on the forward flank bastion plus perimeter lights.
        if (security >= 2)
        {
            (float rx, float rz) = poly[0];
            Add(into, ground, OpsProp.RadarMastAd, rx + 11.5f, rz - 4.5f, 0f);
            Add(into, ground, OpsProp.LightPole, -13.5f, frontZ - 2.8f, 0f);
            Add(into, ground, OpsProp.LightPole, 13.5f, frontZ - 2.8f, 0f);
        }

        // Perimeter walls along all 12 adaptive polygon edges (skipping the 13 m gate gaps on edges 11->0 and 5->6).
        for (int e = 0; e < PerimeterSides; e++)
        {
            (float ax, float az) = poly[e];
            (float bx, float bz) = poly[(e + 1) % PerimeterSides];
            float dx = bx - ax, dz = bz - az;
            float len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 4f) continue;
            float tx = dx / len, tz = dz / len;
            // Outward normal for CW polygon: (tz, -tx) -> verify with midpoint dot product.
            float mx = 0.5f * (ax + bx), mz = 0.5f * (az + bz);
            float nx = tz, nz = -tx;
            if (nx * mx + nz * mz < 0f) { nx = -nx; nz = -nz; }
            float outYaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI));
            // Wire6 runs along local Z; BarrierHesco6 & Twall4 run along local X (perpendicular to outward normal!).
            float wireYaw = Wrap(outYaw + 90f);
            bool gateEdge = e == 11 || e == 5;

            float step = fort >= 3 ? 5.2f : fort == 2 ? 6.2f : 6.1f;
            float margin = 3.2f;
            for (float s = margin; s + step * 0.5f <= len - margin; s += step)
            {
                float px = ax + tx * (s + step * 0.5f);
                float pz = az + tz * (s + step * 0.5f);
                if (gateEdge && MathF.Abs(px) < 7.5f) continue;

                if (fort == 1)
                {
                    Add(into, ground, OpsProp.Wire6, px, pz, wireYaw);
                }
                else if (fort == 2)
                {
                    Add(into, ground, OpsProp.BarrierHesco6, px, pz, outYaw);
                }
                else
                {
                    // L3: alternating concrete T-walls & heavy double-tier HESCO bastions!
                    int idx = (int)MathF.Floor((s - margin) / step);
                    OpsProp wall = (idx & 1) == 0 ? OpsProp.Twall4 : OpsProp.BarrierHesco6;
                    Add(into, ground, wall, px, pz, outYaw);
                }
            }

            // Outer earth berms breaking up flank walls on non-gate facets.
            if (!gateEdge && (e % 2 == 0))
            {
                Add(into, ground, OpsProp.Berm6, mx + nx * 3.4f, mz + nz * 3.4f, outYaw);
            }
        }
    }

    /// <summary>
    /// Plans live defensive emplacement and escort defense vehicle slots around the FOB perimeter based on standing
    /// Fortification and Security upgrade levels. Pure &amp; deterministic in base space.
    /// </summary>
    public static void DefenseSlots(IReadOnlyList<OpsPlot> plots, byte fortify, byte security, List<OpsDefenseSlot> into)
    {
        into.Clear();
        if (fortify == 0 && security == 0) return;

        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        float frontZ = poly[0].Z;
        float rearZ = poly[6].Z;

        static void AddAtVertex(ReadOnlySpan<(float X, float Z)> p, List<OpsDefenseSlot> target, int slotId, OpsDefenseKind kind, OpsModule src, int vertIndex, float outOffset)
        {
            (float vx, float vz) = p[vertIndex];
            float len = MathF.Sqrt(vx * vx + vz * vz);
            if (len < 1f) return;
            float nx = vx / len, nz = vz / len;
            float yaw = Wrap(MathF.Atan2(nx, nz) * (180f / MathF.PI));
            target.Add(new OpsDefenseSlot(slotId, kind, src, vx + nx * outOffset, vz + nz * outOffset, yaw));
        }

        // Fortification L1: 2x live MG emplacements flanking front & rear checkpoints.
        if (fortify >= 1)
        {
            into.Add(new OpsDefenseSlot(1, OpsDefenseKind.MgEmplacement, OpsModule.PerimeterWire, -14.5f, frontZ + 4.5f, -20f));
            into.Add(new OpsDefenseSlot(2, OpsDefenseKind.MgEmplacement, OpsModule.PerimeterWire, 14.5f, rearZ - 4.5f, 160f));
        }
        // Fortification L2: 2x live 23mm AAA emplacements at NE/NW bastions + 1x live ATGM watching front approach.
        if (fortify >= 2)
        {
            AddAtVertex(poly, into, 3, OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HescoWalls, 1, 5.5f);
            AddAtVertex(poly, into, 4, OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HescoWalls, 10, 5.5f);
            into.Add(new OpsDefenseSlot(5, OpsDefenseKind.AtgmEmplacement, OpsModule.HescoWalls, 14.5f, frontZ + 5.0f, 15f));
        }
        // Fortification L3: 2x live MANPADS on E/W flanks + 1x rear ATGM + 2x SE/SW 23mm AAA.
        if (fortify >= 3)
        {
            AddAtVertex(poly, into, 6, OpsDefenseKind.ManpadsEmplacement, OpsModule.HardenedBastion, 2, 6.0f);
            AddAtVertex(poly, into, 7, OpsDefenseKind.ManpadsEmplacement, OpsModule.HardenedBastion, 9, 6.0f);
            into.Add(new OpsDefenseSlot(8, OpsDefenseKind.AtgmEmplacement, OpsModule.HardenedBastion, -14.5f, rearZ - 5.0f, 195f));
            AddAtVertex(poly, into, 9, OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HardenedBastion, 4, 5.5f);
            AddAtVertex(poly, into, 10, OpsDefenseKind.Aaa23mmEmplacement, OpsModule.HardenedBastion, 7, 5.5f);
        }

        // Security L1: live AA truck picket guarding the opposite forward perimeter flank.
        if (security >= 1)
            AddAtVertex(poly, into, 11, OpsDefenseKind.AaTruckEscort, OpsModule.ShoradPost, 0, 8.5f);
        // Security L2: live early-warning radar vehicle outside the perimeter on the eastern flank.
        if (security >= 2)
            AddAtVertex(poly, into, 12, OpsDefenseKind.RadarTruckEscort, OpsModule.SamRadarScreen, 3, 9.5f);
        // Security L3: live SPAAG2 point-defense escort guarding the western flank.
        if (security >= 3)
            AddAtVertex(poly, into, 13, OpsDefenseKind.SpaagEscort, OpsModule.CramAirShield, 8, 9.5f);
    }

    /// <summary>Where the module's truck parks: on its radial pad along the ring road.</summary>
    public static void TruckSpot(in OpsPlot plot, out float x, out float z, out float yaw) => ToBase(in plot, 0f, 0f, 0f, out x, out z, out yaw);

    /// <summary>Point on the ring road a truck turns off from to reach its pad.</summary>
    public static void TurnOff(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -5.5f, -11f, 0f, out x, out z, out _);

    /// <summary>Behind the truck's spot and slightly road-side, where it aligns before pulling onto its pad.</summary>
    public static void Approach(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -1.2f, -9f, 0f, out x, out z, out _);

    /// <summary>Where a truck is sent to stop: a metre past its spot, square on the gravel pad.</summary>
    public static void ParkAim(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -0.6f, 1f, 0f, out x, out z, out _);

    /// <summary>Where a truck pulling off its pad rejoins its ring road: ahead of the plot, road-side.</summary>
    public static void Merge(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -5.5f, 10f, 0f, out x, out z, out _);

    /// <summary>Where trucks join the south entry road: outside the rear gate, with room to align.</summary>
    public static void LaneEntry(IReadOnlyList<OpsPlot> plots, out float x, out float z)
    {
        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        x = 0f;
        z = poly[6].Z - 24f;
    }

    /// <summary>Out past the front gate: trucks leaving the base drive here first.</summary>
    public static void Exit(IReadOnlyList<OpsPlot> plots, out float x, out float z)
    {
        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        x = 0f;
        z = poly[0].Z + 28f;
    }

    /// <summary>Convenience overload using default minimum front exit distance.</summary>
    public static void Exit(out float x, out float z)
    {
        x = 0f;
        z = 54f;
    }

    /// <summary>
    /// Builds the full one-way inbound waypoint path in base space: Rear Entry -> Rear Gate -> Ring Road arc ->
    /// TurnOff -> Approach -> ParkAim. Never drives through props or against traffic.
    /// </summary>
    public static void InboundWaypoints(IReadOnlyList<OpsPlot> plots, in OpsPlot plot, List<(float X, float Z)> into)
    {
        into.Clear();
        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[PerimeterSides];
        PerimeterPolygon(plots, poly);
        float rearZ = poly[6].Z;
        into.Add((0f, rearZ - 24f));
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
        // Drive along the south road up to this ring's south junction (0, -ringR).
        if (rearZ - 2f < -ringR - 4f) into.Add((0f, -ringR));
        float plotAz = MathF.Atan2(plot.X, plot.Z) * (180f / MathF.PI); // (-180, 180]
        // Walk from south (180° east or -180° west) around the ring road toward plotAz in ~40 deg arcs.
        float startAz = plot.Side > 0 ? 180f : -180f;
        float targetAz = plot.Side > 0 ? MathF.Max(plotAz + 12f, 20f) : MathF.Min(plotAz - 12f, -20f);
        float span = targetAz - startAz; // negative for east CCW, positive for west CW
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
            into.Add((plot.X, plot.Z + 10f));
            into.Add((0f, Ring1RoadR));
            into.Add((0f, frontZ + 2f));
            into.Add((0f, frontZ + 28f));
            return;
        }

        Merge(in plot, out float mx, out float mz);
        into.Add((mx, mz));
        float ringR = plot.Ring == 1 ? Ring1RoadR : Ring2RoadR;
        float plotAz = MathF.Atan2(plot.X, plot.Z) * (180f / MathF.PI);
        float startAz = plot.Side > 0 ? MathF.Max(plotAz - 15f, 10f) : MathF.Min(plotAz + 15f, -10f);
        float span = -startAz; // towards 0 deg (North Front Gate junction)
        int steps = Math.Clamp((int)MathF.Ceiling(MathF.Abs(span) / 42f), 1, 5);
        for (int s = 1; s <= steps; s++)
        {
            float a = (startAz + span * (s / (float)steps)) * (MathF.PI / 180f);
            into.Add((MathF.Sin(a) * ringR, MathF.Cos(a) * ringR));
        }
        into.Add((0f, frontZ + 2f));
        into.Add((0f, frontZ + 28f));
    }

    /// <summary>The launch rail of a launch complex (the ASAT lifts off here), in base space.</summary>
    public static void AsatRail(in OpsPlot plot, out float x, out float z)
    {
        const float railX = -1.28f, railZ = -2.85f;
        ToBase(in plot, 12.5f, 0f, 90f, out float ex, out float ez, out float yaw);
        float r = yaw * (MathF.PI / 180f), c = MathF.Cos(r), sn = MathF.Sin(r);
        x = ex + railX * c + railZ * sn;
        z = ez - railX * sn + railZ * c;
    }

    /// <summary>Centre of an air cell's landing pad, in base space.</summary>
    public static void LandingZone(in OpsPlot plot, out float x, out float z) => ToBase(in plot, 13.8f, 0f, 0f, out x, out z, out _);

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

    /// <summary>A module's recipe as authored, for checks that recipes stay in their plot and apart.</summary>
    internal static void RecipeItems(OpsModule module, List<(OpsProp Prop, float U, float V, float Yaw, bool Nested)> into)
    {
        Item[] recipe = Recipes[(int)module];
        for (int i = 0; i < recipe.Length; i++) into.Add((recipe[i].Prop, recipe[i].U, recipe[i].V, recipe[i].Yaw, recipe[i].Nested));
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
        ToBase(in candidate, 12f, 0f, 0f, out float cx, out float cz, out _);
        for (int i = 0; i < existing.Count; i++)
        {
            OpsPlot e = existing[i];
            float tdx = e.X - candidate.X, tdz = e.Z - candidate.Z;
            if (tdx * tdx + tdz * tdz < 14f * 14f) return true;
            ToBase(in e, 12f, 0f, 0f, out float ex, out float ez, out _);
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

    /// <summary>Checks the central north/south gate approaches and inner ring road around the founding hub.</summary>
    private static bool HubRoadsClear(IOpsGround ground)
    {
        // North and south approach spines out to +/- 34 m.
        if (!RoadSegmentClear(ground, 0f, -34f, 0f, -Ring1RoadR) || !RoadSegmentClear(ground, 0f, Ring1RoadR, 0f, 34f))
            return false;
        // At least one semicircle of the inner ring road must be drivable for founding.
        return RingRoadClear(ground, 1, 1, 45f) || RingRoadClear(ground, 1, -1, -45f);
    }

    private static bool RingRoadClear(IOpsGround ground, sbyte ring, sbyte side, float targetAzDeg)
    {
        float r = ring == 1 ? Ring1RoadR : Ring2RoadR;
        // Check south gate approach to this ring, then ring arc to targetAzDeg, then forward to north gate.
        float southEnd = ring == 1 ? -Ring1RoadR - 12f : -Ring2RoadR - 12f;
        float northEnd = ring == 1 ? Ring1RoadR + 12f : Ring2RoadR + 12f;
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
            if (!ground.TryHeight(sx * (r - 2.2f), sz * (r - 2.2f), out float yi) ||
                !ground.TryHeight(sx * (r + 2.2f), sz * (r + 2.2f), out float yo)) return false;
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
            if (!ground.TryHeight(x - nx * 2.5f, z - nz * 2.5f, out float yl) ||
                !ground.TryHeight(x + nx * 2.5f, z + nz * 2.5f, out float yr)) return false;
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
        float maxSpread = IsGroundPad(prop) ? 1.8f : 1.25f;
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
            // Vertical structures sit freely on top of ground pads (HubPad, PadGravel, HelipadMat).
            if (pad != IsGroundPad(p.Prop)) continue;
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
