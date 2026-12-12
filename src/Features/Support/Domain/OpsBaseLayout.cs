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
}

/// <summary>Ground under a base, in base space: x right, z towards the front, origin on the lane at the front exit.</summary>
internal interface IOpsGround
{
    /// <summary>Ground height, or false where nothing may stand: water, trees, roads, buildings, off the map.</summary>
    bool TryHeight(float x, float z, out float y);
}

/// <summary>Where a module stands: a plot pulled off one side of the base's lane.</summary>
internal readonly struct OpsPlot
{
    public readonly OpsModule Module;
    /// <summary>-1 left of the lane, +1 right.</summary>
    public readonly sbyte Side;
    /// <summary>Plot centre along the lane (base z); its truck parks at the roadside abreast of it.</summary>
    public readonly float Z;
    /// <summary>Extra distance off the lane where the roadside was blocked.</summary>
    public readonly float Shift;
    /// <summary>Small turn of the whole plot about its truck, degrees.</summary>
    public readonly float Yaw;

    public OpsPlot(OpsModule module, sbyte side, float z, float shift, float yaw)
    {
        Module = module;
        Side = side < 0 ? (sbyte)-1 : (sbyte)1;
        Z = z;
        Shift = shift;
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

/// <summary>
/// Procedural FOB layout. A base is a one-way lane: trucks come in through the rear, pull off to the roadside
/// of their module's plot facing the front, and leave forward through the exit, so a truck never has to turn
/// round among props. Plots line both sides of the lane, one row per 22 m going rearwards; each module takes
/// the nearest row on its branch's side whose ground holds, shifted off the road or skipping a row round trees,
/// water, roads and slopes, so every base comes out shaped by the ground it stands on. Props come from
/// per-module recipes in plot space with a seeded jitter and drop out where the ground under them is bad; a
/// fortified base gets a wire perimeter with gates round whatever shape grew.
/// </summary>
internal static class OpsBaseLayout
{
    // Geometry in metres. Plot space: u away from the lane (0 on the parked truck's centre line), v towards the front.
    public const float LaneHalf = 4.5f, ParkX = 6.8f, TruckHalfW = 1.5f, TruckHalfL = 5f;
    public const float RowZ0 = -12f, RowPitch = 22f, PlotU0 = 3.8f, PlotU1 = 21f, PlotHalfV = 10f, ForecourtZ = 14f;
    public const int MaxRows = 6;
    private const float MaxPlotSpreadM = 2.4f, MaxTruckSpreadM = 0.9f, MaxLaneStepM = 2.2f, LaneStepM = 6f;
    private const float PropJitterM = 0.3f, PropJitterDeg = 4f, PlotJitterDeg = 1.5f, PlotGapM = 21.5f;

    private static readonly string[] PropNames =
    {
        "tent_s", "tent_m", "tent_l", "tent_m_net", "tent_l_net", "net_vehicle", "net_small", "tarp_shade",
        "sandbag_2", "sandbag_4", "sandbag_corner", "hesco_3", "hesco_corner", "berm_6", "wire_6", "mg_nest", "watchtower", "gate", "light_tower", "revetment_u",
        "genset", "bladder", "shelter_iso", "ammo_rows", "crates_s", "jerrycans", "drums", "pallets", "table_radio", "cable_drums",
        "mast_lpda", "mast_whips", "mast_lattice", "dish_tripod", "dish_trailer", "radar_trailer", "jammer_trailer",
        "asat_erector", "propellant_tanks", "lz_panels", "windsock", "aiming_circle", "light_pole",
    };

    /// <summary>Ground footprint, width along the prop's x by depth along its z, guy lines and wire included
    /// (measured off the built art: props.json beside the prop sources in the nomodkit Support assets).</summary>
    private static readonly (float W, float D)[] Feet =
    {
        (4.5f, 6.24f), (6.5f, 7.24f), (8.5f, 8.24f), (9.94f, 7.4f), (12.22f, 8.4f), (12.44f, 8.0f), (6.0f, 5.0f), (5.64f, 4.64f),
        (2.22f, 0.38f), (3.88f, 0.38f), (2.24f, 2.0f), (3.32f, 1.12f), (2.22f, 2.22f), (6.0f, 2.38f), (0.86f, 6.08f), (2.9f, 2.86f), (3.2f, 4.88f), (10.42f, 2.12f), (3.0f, 3.3f), (9.02f, 7.72f),
        (3.04f, 1.24f), (7.1f, 5.72f), (2.7f, 8.14f), (4.58f, 3.22f), (4.8f, 0.9f), (0.82f, 1.34f), (2.24f, 1.9f), (3.98f, 1.18f), (1.8f, 1.4f), (2.66f, 2.36f),
        (5.58f, 5.94f), (3.16f, 4.54f), (8.02f, 6.94f), (1.62f, 1.5f), (2.86f, 4.46f), (2.9f, 5.06f), (4.88f, 5.54f),
        (5.04f, 12.9f), (9.02f, 3.32f), (5.3f, 6.14f), (3.16f, 3.76f), (1.48f, 1.18f), (1.84f, 1.82f),
    };

    private readonly struct Item
    {
        public readonly OpsProp Prop;
        public readonly float U, V, Yaw;
        /// <summary>Sits on or under its neighbour (a radio under a tarp); kept out of the overlap rule.</summary>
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

    // Recipes in plot space, by module. Yaw 0 faces the front, 90 faces away from the lane, -90 towards it.
    // Everything stays 3.8 m off the truck's centre line, so a truck parked at an angle clears it.
    private static readonly Item[][] Recipes =
    {
        // Command post: CP tent under its net, masts, the duty radio by the truck.
        new[]
        {
            new Item(OpsProp.TentLNet, 15f, 0f, -90f), new Item(OpsProp.MastLpda, 7f, -6.5f, 0f), new Item(OpsProp.MastWhips, 6f, 7f, 0f),
            new Item(OpsProp.TableRadio, 5.5f, 1.5f, -90f), new Item(OpsProp.Genset, 19.4f, -7.8f, 0f), new Item(OpsProp.Jerrycans, 19.5f, 7.9f, 20f),
            new Item(OpsProp.LightPole, 11f, 8.5f, 0f),
        },
        // Logistics hub: the supply dump.
        new[]
        {
            new Item(OpsProp.AmmoRows, 10f, -4.5f, 90f), new Item(OpsProp.Pallets, 6.5f, 6.2f, 0f), new Item(OpsProp.Pallets, 6.5f, 8.3f, 0f),
            new Item(OpsProp.Bladder, 16f, 5f, 0f), new Item(OpsProp.Drums, 6f, -8f, 0f), new Item(OpsProp.Jerrycans, 5.5f, -4.5f, 0f),
            new Item(OpsProp.TentM, 17.3f, -5f, 90f),
        },
        // Fortified FOB: the AA truck's guard post.
        new[]
        {
            new Item(OpsProp.SandbagCorner, 5f, 6.5f, 0f), new Item(OpsProp.SandbagCorner, 5f, -6.5f, 90f), new Item(OpsProp.TentS, 12f, 0f, -90f),
            new Item(OpsProp.CratesS, 9.5f, -5.2f, 0f), new Item(OpsProp.LightPole, 8f, 7.5f, 0f), new Item(OpsProp.Jerrycans, 15f, 6f, 0f),
            new Item(OpsProp.MgNest, 18f, 0f, 90f),
        },
        // Battery: blast wall by the gun truck, ammunition under a net, the aiming circle.
        new[]
        {
            new Item(OpsProp.Sandbag4, 5f, 1f, 90f), new Item(OpsProp.CratesS, 7.5f, -5.5f, 0f), new Item(OpsProp.CratesS, 7.5f, 6f, 15f),
            new Item(OpsProp.TarpShade, 12f, 0.5f, 90f), new Item(OpsProp.TableRadio, 12f, 0.5f, -90f, true), new Item(OpsProp.AimingCircle, 11f, 8.5f, 0f),
            new Item(OpsProp.Jerrycans, 7f, -8.5f, 30f), new Item(OpsProp.NetSmall, 17.9f, -3.4f, 90f), new Item(OpsProp.AmmoRows, 17.9f, -3.4f, 90f, true),
        },
        // Fire direction: FDC tent, whip mast, generator.
        new[]
        {
            new Item(OpsProp.TentMNet, 12.5f, 0f, -90f), new Item(OpsProp.MastWhips, 6f, 7f, 0f), new Item(OpsProp.Genset, 6f, -6.5f, 90f),
            new Item(OpsProp.SandbagCorner, 19f, 7.5f, 0f), new Item(OpsProp.SandbagCorner, 19f, -7.5f, 90f), new Item(OpsProp.CableDrums, 18.5f, 0f, 0f),
        },
        // Precision cell: counter-battery radar, guided-round stock.
        new[]
        {
            new Item(OpsProp.RadarTrailer, 10f, 1.5f, 0f), new Item(OpsProp.Hesco3, 16.5f, 1.5f, 90f), new Item(OpsProp.AmmoRows, 11.5f, -6.5f, 0f),
            new Item(OpsProp.CratesS, 6.4f, 6.5f, 20f), new Item(OpsProp.MastWhips, 16f, 7.6f, 0f),
        },
        // Ground station: dishes and the uplink shelter.
        new[]
        {
            new Item(OpsProp.DishTrailer, 9f, -2.5f, 30f), new Item(OpsProp.DishTripod, 13f, 6.5f, 200f), new Item(OpsProp.ShelterIso, 14.2f, -7.5f, 90f),
            new Item(OpsProp.Genset, 6f, 6.5f, 90f), new Item(OpsProp.MastLpda, 18f, 0f, 0f),
        },
        // Tracking array: search radar and a guyed relay mast.
        new[]
        {
            new Item(OpsProp.RadarTrailer, 10f, 3.5f, 45f), new Item(OpsProp.MastLattice, 16.5f, -5f, 0f), new Item(OpsProp.TentM, 7.5f, -6f, -90f),
            new Item(OpsProp.Genset, 5.5f, 7.5f, 0f),
        },
        // Launch complex: the ASAT erector on its blast plate, propellant in a revetment.
        new[]
        {
            new Item(OpsProp.AsatErector, 12.5f, 0f, 90f), new Item(OpsProp.PropellantTanks, 12.5f, -7.2f, 0f), new Item(OpsProp.Sandbag4, 4.5f, 0f, 90f),
            new Item(OpsProp.Windsock, 5.6f, 7.9f, 0f), new Item(OpsProp.LightPole, 5f, -8.5f, 0f),
        },
        // EW detachment: trailer jammer and the operators' shade by the jammer truck.
        new[]
        {
            new Item(OpsProp.JammerTrailer, 10f, -3f, 0f), new Item(OpsProp.MastWhips, 14.5f, 5.5f, 0f), new Item(OpsProp.TarpShade, 8.5f, 6f, 0f),
            new Item(OpsProp.TableRadio, 8.5f, 6f, 180f, true), new Item(OpsProp.Genset, 5.6f, -8f, 90f), new Item(OpsProp.CableDrums, 15.5f, -4f, 30f),
        },
        // Network cell: intrusion shelter and its relay mast.
        new[]
        {
            new Item(OpsProp.ShelterIso, 11.5f, -1f, 90f), new Item(OpsProp.MastLattice, 17f, 5.5f, 0f), new Item(OpsProp.Genset, 6.5f, 6.5f, 0f),
            new Item(OpsProp.CableDrums, 6.5f, -6f, 0f), new Item(OpsProp.TarpShade, 12f, -7f, 0f),
        },
        // Data center: shelters in a row on generators, fuel bladder, blast wall.
        new[]
        {
            new Item(OpsProp.ShelterIso, 10.5f, 5f, 90f), new Item(OpsProp.ShelterIso, 10.5f, -0.5f, 90f), new Item(OpsProp.Genset, 17f, 5f, 90f),
            new Item(OpsProp.Genset, 17f, -0.5f, 90f), new Item(OpsProp.Bladder, 11.5f, -7f, 0f), new Item(OpsProp.Hesco3, 19.8f, 2.3f, 90f),
            new Item(OpsProp.CableDrums, 5.5f, 8.5f, 0f),
        },
        // Team hide: the team's tent under a net beside its vehicle.
        new[]
        {
            new Item(OpsProp.TentMNet, 13f, 0f, -90f), new Item(OpsProp.CratesS, 7.2f, -6.4f, 0f), new Item(OpsProp.Jerrycans, 7f, 6.5f, 0f),
            new Item(OpsProp.Sandbag2, 18.5f, 7.5f, 0f),
        },
        // Air cell: the helicopter LZ.
        new[]
        {
            new Item(OpsProp.LzPanels, 13.5f, 0f, 0f), new Item(OpsProp.Windsock, 6.2f, 7.9f, 0f), new Item(OpsProp.LightPole, 5.5f, -8.5f, 0f),
            new Item(OpsProp.CratesS, 18.4f, -8f, 0f),
        },
        // Strike cell: demolition team's tent and charges.
        new[]
        {
            new Item(OpsProp.TentLNet, 14f, 0f, -90f), new Item(OpsProp.CratesS, 6.4f, -7.2f, 0f), new Item(OpsProp.CratesS, 6.4f, 7.2f, 25f),
            new Item(OpsProp.SandbagCorner, 19.8f, -8.5f, 0f), new Item(OpsProp.SandbagCorner, 19.8f, 8.5f, 90f),
        },
        // Aid station: the aid tent, medical stores and water, a generator behind.
        new[]
        {
            new Item(OpsProp.TentM, 13f, 0f, -90f), new Item(OpsProp.CratesS, 7f, -6.4f, 0f), new Item(OpsProp.Jerrycans, 6.5f, 6.5f, 0f),
            new Item(OpsProp.Genset, 18.5f, 6.8f, 90f), new Item(OpsProp.Sandbag2, 19.5f, -7.5f, 0f), new Item(OpsProp.LightPole, 11f, 8.5f, 0f),
        },
        // Flight school: the classroom under its net, the briefing radio, a whip mast, the generator.
        new[]
        {
            new Item(OpsProp.TentLNet, 14f, 0f, -90f), new Item(OpsProp.TableRadio, 5.5f, 1.5f, -90f), new Item(OpsProp.MastWhips, 6f, 7f, 0f),
            new Item(OpsProp.CratesS, 6.2f, -6.5f, 0f), new Item(OpsProp.Genset, 19.4f, -7.8f, 0f), new Item(OpsProp.LightPole, 11f, 8.5f, 0f),
        },
        // Tactics cell: two shelters in a row for the briefings and the EW trainer, dish, relay mast, generator.
        new[]
        {
            new Item(OpsProp.ShelterIso, 12f, 0f, 90f), new Item(OpsProp.ShelterIso, 12f, 4.2f, 90f), new Item(OpsProp.MastLattice, 16.5f, -6.5f, 0f),
            new Item(OpsProp.DishTripod, 6f, 6.5f, 200f), new Item(OpsProp.Genset, 6f, -7f, 90f), new Item(OpsProp.CableDrums, 19f, 6f, 0f),
        },
    };

    public static string PrefabName(OpsProp prop) => "OpsProp_" + PropNames[(int)prop];

    public static int PropCount => PropNames.Length;

    public static (float W, float D) Foot(OpsProp prop) => Feet[(int)prop];

    /// <summary>Side of the lane a module prefers: fires and SOF left, cyber and space right, core and skill where there is room.</summary>
    public static sbyte PreferredSide(OpsModule module)
    {
        ref readonly OpsModuleDef d = ref OpsDoctrine.Def(module);
        if (d.IsCore || d.IsSkill) return 0;
        return d.Family == WarOpsFamily.Fires || d.Family == WarOpsFamily.Sof ? (sbyte)-1 : (sbyte)1;
    }

    public static float RowZ(int row) => RowZ0 - row * RowPitch;

    /// <summary>Whether a new base fits here: the lane from the exit back three rows, and the command post's plot.</summary>
    public static bool FoundingFits(IOpsGround ground, int seed, out OpsPlot commandPost)
    {
        commandPost = default;
        return LaneClearTo(ground, RowZ(2) - PlotHalfV) &&
               TryPlan(ground, Array.Empty<OpsPlot>(), OpsModule.CommandPost, seed, out commandPost) && commandPost.Z > RowZ(1);
    }

    /// <summary>A full base, 3 core and 7 branch modules spread over both sides of the lane, for sizing new ground.</summary>
    public static readonly OpsModule[] FullBase =
    {
        OpsModule.CommandPost, OpsModule.LogisticsHub, OpsModule.FortifiedFob, OpsModule.Battery, OpsModule.GroundStation,
        OpsModule.EwDetachment, OpsModule.TeamHide, OpsModule.FireDirection, OpsModule.TrackingArray, OpsModule.NetworkCell,
    };

    /// <summary>
    /// Plans every module of <paramref name="modules"/> on this ground in order, the command post where founding puts
    /// it: false when any finds no plot. <paramref name="plots"/> gets one plot per module, in the same order.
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
    /// Finds a plot for <paramref name="module"/>: the nearest free row on its side whose ground holds (shifted
    /// off the road if it must), else the other side. False when the lane has run out of good ground.
    /// </summary>
    public static bool TryPlan(IOpsGround ground, IReadOnlyList<OpsPlot> existing, OpsModule module, int seed, out OpsPlot plot)
    {
        int left = 0, right = 0;
        for (int i = 0; i < existing.Count; i++)
        {
            if (existing[i].Side < 0) left++;
            else right++;
        }
        sbyte pref = PreferredSide(module);
        if (pref == 0) pref = left < right ? (sbyte)-1 : (sbyte)1;
        // Keep the lane even: a branch spills to the far side once its own is two plots longer.
        else if ((pref < 0 ? left - right : right - left) >= 2) pref = (sbyte)-pref;

        // The lane reaches back as far as it stays drivable.
        int rows = 0;
        while (rows < MaxRows && LaneClearTo(ground, RowZ(rows) - PlotHalfV)) rows++;

        // A branch keeps to its side as far back as the lane goes; the core track keeps to the front rows.
        bool rowFirst = OpsDoctrine.Def(module).IsCore;
        uint rng = Hash((uint)seed, (uint)module, 0x9E37u);
        for (int a = 0; a < 2 * rows; a++)
        {
            int k = rowFirst ? a % 2 : a / rows;
            float z = RowZ(rowFirst ? a / 2 : a % rows);
            sbyte side = k == 0 ? pref : (sbyte)-pref;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                float shift = attempt < 3 ? attempt * 2.5f : 0f;
                float dz = attempt == 3 ? -2.5f : attempt == 4 ? 2.5f : 0f;
                var candidate = new OpsPlot(module, side, z + dz + (Unit(ref rng) * 2f - 1f) * 0.2f, shift,
                    (Unit(ref rng) * 2f - 1f) * PlotJitterDeg);
                if (Taken(existing, side, candidate.Z) || !PlotFits(ground, candidate)) continue;
                plot = candidate;
                return true;
            }
        }
        plot = default;
        return false;
    }

    /// <summary>
    /// The plot's props in base space, jittered by the base seed. Props over bad ground, or that would touch one
    /// already in <paramref name="into"/> (a neighbour's), are left out.
    /// </summary>
    public static void Expand(in OpsPlot plot, int seed, IOpsGround ground, List<OpsPiece> into)
    {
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
            if (it.Nested)
            {
                // Sits on or under the prop before it, so it goes where that one went, or not at all.
                if (!lastPlaced) continue;
                ToBase(in plot, lastU, lastV, it.Yaw + jy, out x, out z, out yaw);
            }
            else
            {
                lastPlaced = false;
                float u = it.U + ju, v = it.V + jv;
                ToBase(in plot, u, v, it.Yaw + jy, out x, out z, out yaw);
                // A jittered prop that touches a neighbour goes back to its authored spot, which recipes keep clear.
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
            if (it.Nested && ground != null && !PropFits(ground, it.Prop, x, z, yaw)) continue;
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
    /// Fortifications round the whole base: from the logistics hub on, MG nests and HESCO either side of the
    /// exit; from the fortified FOB on, wire round every plot with a gate across each end of the lane, towers at
    /// the corners and lights outside the gates.
    /// </summary>
    public static void Perimeter(IReadOnlyList<OpsPlot> plots, byte core, IOpsGround ground, List<OpsPiece> into)
    {
        if (core < 2) return;
        Bounds(plots, out float xl, out float xr, out float zr, out float zf);
        Add(into, ground, OpsProp.MgNest, -(LaneHalf + 10f), 7f, -30f);
        Add(into, ground, OpsProp.MgNest, LaneHalf + 10f, 7f, 30f);
        Add(into, ground, OpsProp.Hesco3, -10.5f, 10.5f, 0f);
        Add(into, ground, OpsProp.Hesco3, 10.5f, 10.5f, 0f);
        // The logistics yard grows on the apron between the front plots and the exit.
        Add(into, ground, OpsProp.Pallets, -10f, 2f, 0f);
        Add(into, ground, OpsProp.CratesS, -10f, 4f, 0f);
        Add(into, ground, OpsProp.Drums, 10f, 3f, 15f);
        Add(into, ground, OpsProp.LightPole, 10f, 7f, 0f);
        if (core < 3) return;

        const float seg = 6f;
        for (float z = zr + 4f; z + seg <= zf - 2f; z += seg)
        {
            Add(into, ground, OpsProp.Wire6, xl, z + seg * 0.5f, 0f);
            Add(into, ground, OpsProp.Wire6, xr, z + seg * 0.5f, 0f);
        }
        // Front and rear wire stop short of the gates, which span the lane.
        for (float x = xl + 4f; x + seg <= -5.6f; x += seg)
        {
            Add(into, ground, OpsProp.Wire6, x + seg * 0.5f, zf, 90f);
            Add(into, ground, OpsProp.Wire6, x + seg * 0.5f, zr, 90f);
        }
        for (float x = 5.6f; x + seg <= xr - 2f; x += seg)
        {
            Add(into, ground, OpsProp.Wire6, x + seg * 0.5f, zf, 90f);
            Add(into, ground, OpsProp.Wire6, x + seg * 0.5f, zr, 90f);
        }
        Add(into, ground, OpsProp.Gate, 0f, zf, 0f);
        Add(into, ground, OpsProp.Gate, 0f, zr, 180f);
        Add(into, ground, OpsProp.Watchtower, xl + 2.5f, zf - 2.5f, -45f);
        Add(into, ground, OpsProp.Watchtower, xr - 2.5f, zf - 2.5f, 45f);
        Add(into, ground, OpsProp.Watchtower, xl + 2.5f, zr + 2.5f, -135f);
        Add(into, ground, OpsProp.Watchtower, xr - 2.5f, zr + 2.5f, 135f);
        Add(into, ground, OpsProp.LightTower, -8.5f, zr - 4f, 180f);
        Add(into, ground, OpsProp.LightTower, 8.5f, zr - 4f, 180f);
        Add(into, ground, OpsProp.LightTower, -8.5f, zf + 4f, 0f);
        Add(into, ground, OpsProp.LightTower, 8.5f, zf + 4f, 0f);
        // Earth banks break up the long wire runs. Leave room at the corners for the towers.
        for (float z = zf - 12f; z > zr + 8f; z -= RowPitch)
        {
            Add(into, ground, OpsProp.Berm6, xl - 2f, z, 90f);
            Add(into, ground, OpsProp.Berm6, xr + 2f, z, -90f);
        }
    }

    /// <summary>Where the module's truck parks: at the roadside abreast of its plot, facing the front.</summary>
    public static void TruckSpot(in OpsPlot plot, out float x, out float z, out float yaw) => ToBase(in plot, 0f, 0f, 0f, out x, out z, out yaw);

    /// <summary>The point on the lane a truck turns off from to reach its spot: far enough back for a gentle diagonal.</summary>
    public static void TurnOff(in OpsPlot plot, out float x, out float z)
    {
        x = 0f;
        z = plot.Z - 18f;
    }

    /// <summary>Behind the truck's spot and just lane-side of it, where a truck lines up before pulling onto its pad.</summary>
    public static void Approach(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -0.8f, -9f, 0f, out x, out z, out _);

    /// <summary>Where a truck is sent to stop: a metre past its spot, so it halts square on the pad, clear of the props.</summary>
    public static void ParkAim(in OpsPlot plot, out float x, out float z) => ToBase(in plot, -0.8f, 1f, 0f, out x, out z, out _);

    /// <summary>Where a truck pulling off its pad rejoins the lane: just ahead of the plot, on its own side.</summary>
    public static void Merge(in OpsPlot plot, out float x, out float z)
    {
        x = plot.Side * 1.5f;
        z = plot.Z + 10f;
    }

    /// <summary>Where trucks join the lane: out past the rear gate, with room to come round.</summary>
    public static void LaneEntry(IReadOnlyList<OpsPlot> plots, out float x, out float z)
    {
        Bounds(plots, out _, out _, out float zr, out _);
        x = 0f;
        z = zr - 24f;
    }

    /// <summary>Out past the front gate: trucks leaving the base drive here first.</summary>
    public static void Exit(out float x, out float z)
    {
        x = 0f;
        z = ForecourtZ + 30f;
    }

    /// <summary>The launch rail of a launch complex (the ASAT lifts off here), in base space.</summary>
    public static void AsatRail(in OpsPlot plot, out float x, out float z)
    {
        // The erector's blast-plate centre, off the built art (prop space), turned with the erector as the recipe stands it.
        const float railX = -1.28f, railZ = -2.85f;
        ToBase(in plot, 12.5f, 0f, 90f, out float ex, out float ez, out float yaw);
        float r = yaw * (MathF.PI / 180f), c = MathF.Cos(r), sn = MathF.Sin(r);
        x = ex + railX * c + railZ * sn;
        z = ez - railX * sn + railZ * c;
    }

    /// <summary>Centre of an air cell's landing panels, in base space.</summary>
    public static void LandingZone(in OpsPlot plot, out float x, out float z) => ToBase(in plot, 13.5f, 0f, 0f, out x, out z, out _);

    /// <summary>Base extents (left, right, rear, front) on the line the perimeter wire runs.</summary>
    public static void Bounds(IReadOnlyList<OpsPlot> plots, out float xl, out float xr, out float zr, out float zf)
    {
        xl = -20f;
        xr = 20f;
        zr = RowZ0 - PlotHalfV - 6f;
        zf = ForecourtZ;
        for (int i = 0; i < plots.Count; i++)
        {
            // Wide enough that the corner towers stand clear of the outermost props.
            OpsPlot p = plots[i];
            float outer = ParkX + p.Shift + PlotU1 + 5.5f;
            if (p.Side < 0) xl = MathF.Min(xl, -outer);
            else xr = MathF.Max(xr, outer);
            zr = MathF.Min(zr, p.Z - PlotHalfV - 6f);
        }
    }

    /// <summary>Plot space to base space: mirrored left of the lane, turned about the truck by the plot's jitter.</summary>
    public static void ToBase(in OpsPlot plot, float u, float v, float yawDeg, out float x, out float z, out float yaw)
    {
        float s = plot.Side;
        float r = plot.Yaw * (MathF.PI / 180f), c = MathF.Cos(r), sn = MathF.Sin(r);
        float dx = s * u, dz = v;
        x = s * (ParkX + plot.Shift) + dx * c + dz * sn;
        z = plot.Z - dx * sn + dz * c;
        yaw = Wrap(s * yawDeg + plot.Yaw);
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
        // The prop's x then z axis, as (x, z) unit vectors (yaw turns +z towards +x).
        into[0] = MathF.Cos(r);
        into[1] = -MathF.Sin(r);
        into[2] = MathF.Sin(r);
        into[3] = MathF.Cos(r);
    }

    private static float Extent(float w, float d, ReadOnlySpan<float> axes, float nx, float nz) =>
        w * 0.5f * MathF.Abs(axes[0] * nx + axes[1] * nz) + d * 0.5f * MathF.Abs(axes[2] * nx + axes[3] * nz);

    private static bool Taken(IReadOnlyList<OpsPlot> plots, sbyte side, float z)
    {
        for (int i = 0; i < plots.Count; i++)
            if (plots[i].Side == side && MathF.Abs(plots[i].Z - z) < PlotGapM) return true;
        return false;
    }

    private static bool PlotFits(IOpsGround ground, in OpsPlot plot)
    {
        // A grid over the whole plot: level enough, and nothing standing on it.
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
        // Then the truck's pad, which must be flat enough to park on.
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

    /// <summary>The lane from the front exit back to <paramref name="zEnd"/>: drivable, with no sudden steps.</summary>
    private static bool LaneClearTo(IOpsGround ground, float zEnd)
    {
        float prevL = float.NaN, prevR = float.NaN;
        for (float z = ForecourtZ; z >= zEnd; z -= LaneStepM)
        {
            if (!ground.TryHeight(-2.5f, z, out float yl) || !ground.TryHeight(2.5f, z, out float yr)) return false;
            if (MathF.Abs(yl - yr) > MaxLaneStepM * 0.6f) return false;
            if (!float.IsNaN(prevL) && (MathF.Abs(yl - prevL) > MaxLaneStepM || MathF.Abs(yr - prevR) > MaxLaneStepM)) return false;
            prevL = yl;
            prevR = yr;
        }
        return true;
    }

    /// <summary>A prop stands where its centre and footprint corners have ground lying within 1.2 m.</summary>
    private static bool PropFits(IOpsGround ground, OpsProp prop, float x, float z, float yaw)
    {
        (float w, float d) = Foot(prop);
        float r = yaw * (MathF.PI / 180f), c = MathF.Cos(r), s = MathF.Sin(r);
        if (!ground.TryHeight(x, z, out float y0)) return false;
        float lo = y0, hi = y0;
        for (int i = 0; i < 4; i++)
        {
            float px = ((i & 1) == 0 ? -0.4f : 0.4f) * w, pz = ((i & 2) == 0 ? -0.4f : 0.4f) * d;
            if (!ground.TryHeight(x + px * c + pz * s, z - px * s + pz * c, out float y)) return false;
            lo = MathF.Min(lo, y);
            hi = MathF.Max(hi, y);
        }
        return hi - lo <= 1.2f;
    }

    private static void Add(List<OpsPiece> into, IOpsGround ground, OpsProp prop, float x, float z, float yaw)
    {
        if ((ground == null || PropFits(ground, prop, x, z, yaw)) && !Clashes(into, prop, x, z, yaw)) into.Add(new OpsPiece(prop, x, z, Wrap(yaw)));
    }

    private static bool Clashes(List<OpsPiece> placed, OpsProp prop, float x, float z, float yaw)
    {
        for (int i = 0; i < placed.Count; i++)
        {
            OpsPiece p = placed[i];
            if (Overlap(prop, x, z, yaw, p.Prop, p.X, p.Z, p.Yaw)) return true;
        }
        return false;
    }

    private static float Wrap(float deg)
    {
        deg %= 360f;
        return deg < 0f ? deg + 360f : deg;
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
