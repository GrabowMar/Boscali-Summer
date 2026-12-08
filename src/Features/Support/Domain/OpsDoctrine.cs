using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// One piece of a player's forward operating base: a step of the core track or one level of an OPS branch.
/// Branch modules are family-major (<see cref="OpsDoctrine.Branch"/>); each unlocks exactly one OPS action.
/// </summary>
internal enum OpsModule : byte
{
    CommandPost = 0,
    LogisticsHub = 1,
    FortifiedFob = 2,
    Battery = 3,
    FireDirection = 4,
    PrecisionCell = 5,
    GroundStation = 6,
    TrackingArray = 7,
    LaunchComplex = 8,
    EwDetachment = 9,
    NetworkCell = 10,
    DataCenter = 11,
    TeamHide = 12,
    AirCell = 13,
    StrikeCell = 14,
}

internal readonly struct OpsModuleDef
{
    public readonly OpsModule Module;
    public readonly bool IsCore;
    /// <summary>Branch of a branch module; meaningless for the core track.</summary>
    public readonly WarOpsFamily Family;
    public readonly byte Level;
    public readonly string Name;
    public readonly string Role;
    public readonly float Cost;
    /// <summary>Stock vehicles (encyclopedia keys) that bring the module, in order of preference.</summary>
    public readonly string[] TruckKeys;

    public OpsModuleDef(OpsModule module, bool isCore, WarOpsFamily family, byte level, string name, string role, float cost, params string[] truckKeys)
    {
        Module = module;
        IsCore = isCore;
        Family = family;
        Level = level;
        Name = name;
        Role = role;
        Cost = cost;
        TruckKeys = truckKeys;
    }
}

/// <summary>What a base has standing: the core level and each branch's level (modules whose truck is parked).</summary>
internal readonly struct OpsDoctrineState
{
    public readonly byte Core;
    public readonly byte Fires, Space, Cyber, Sof;
    /// <summary>Branch modules built, standing or not: a lost module keeps its slot until it is rebuilt or dismantled.</summary>
    public readonly byte Built;

    public OpsDoctrineState(byte core, byte fires, byte space, byte cyber, byte sof, byte built)
    {
        Core = core;
        Fires = fires;
        Space = space;
        Cyber = cyber;
        Sof = sof;
        Built = built;
    }

    public byte Level(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Fires => Fires,
        WarOpsFamily.Space => Space,
        WarOpsFamily.Cyber => Cyber,
        WarOpsFamily.Sof => Sof,
        _ => 0,
    };

    public int Branches => (Fires > 0 ? 1 : 0) + (Space > 0 ? 1 : 0) + (Cyber > 0 ? 1 : 0) + (Sof > 0 ? 1 : 0);
}

/// <summary>
/// The FOB doctrine: one base per player, grown a module at a time. The core track sets how many branch modules
/// the base can hold (3 / 5 / 7 of the 12), so a player either goes deep (a level-3 specialist branch is cheaper
/// to use) or wide (three or four branches turn every mission round faster).
/// </summary>
internal static class OpsDoctrine
{
    public const byte MaxLevel = 3;
    public const int ModuleCount = 15;
    public const float FoundCost = 30f, RelocateCost = 10f, RebuildFactor = 0.5f;
    public const float SpecialistCostFactor = 0.75f, CombinedArmsCooldown3 = 0.9f, CombinedArmsCooldown4 = 0.8f;

    private static readonly OpsModuleDef[] Defs =
    {
        new OpsModuleDef(OpsModule.CommandPost, true, default, 1, "COMMAND POST", "3 module slots", FoundCost, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.LogisticsHub, true, default, 2, "LOGISTICS HUB", "5 slots, supply dump, MG nests", 30f, "HLT-FT", "Truck2-FT"),
        new OpsModuleDef(OpsModule.FortifiedFob, true, default, 3, "FORTIFIED FOB", "7 slots, wire, towers, AA", 40f, "LightTruck1_AA", "Truck2-MRAP"),
        new OpsModuleDef(OpsModule.Battery, false, WarOpsFamily.Fires, 1, "BATTERY", "Gun truck, drives out to fire", 15f, "HLT-MART", "Truck2-MLRS"),
        new OpsModuleDef(OpsModule.FireDirection, false, WarOpsFamily.Fires, 2, "FIRE DIRECTION", "Smoke and EMP rounds", 25f, "HLT-M", "Truck2-M"),
        new OpsModuleDef(OpsModule.PrecisionCell, false, WarOpsFamily.Fires, 3, "PRECISION CELL", "Guided rounds", 35f, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.GroundStation, false, WarOpsFamily.Space, 1, "GROUND STATION", "Satellite uplink", 15f, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.TrackingArray, false, WarOpsFamily.Space, 2, "TRACKING ARRAY", "Moving-target tracking", 25f, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.LaunchComplex, false, WarOpsFamily.Space, 3, "LAUNCH COMPLEX", "ASAT erector", 35f, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.EwDetachment, false, WarOpsFamily.Cyber, 1, "EW DETACHMENT", "Jammer truck, drives out to jam", 15f, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.NetworkCell, false, WarOpsFamily.Cyber, 2, "NETWORK CELL", "Comms intrusion", 25f, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.DataCenter, false, WarOpsFamily.Cyber, 3, "DATA CENTER", "Air-defence net attack", 35f, "HLT-FT", "Truck2-FT"),
        new OpsModuleDef(OpsModule.TeamHide, false, WarOpsFamily.Sof, 1, "TEAM HIDE", "Recon team", 15f, "Truck2-MRAP", "HLT-L"),
        new OpsModuleDef(OpsModule.AirCell, false, WarOpsFamily.Sof, 2, "AIR CELL", "Helicopter LZ", 25f, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.StrikeCell, false, WarOpsFamily.Sof, 3, "STRIKE CELL", "Demolition team", 35f, "Truck2-MRAP", "HLT-L"),
    };

    // AI commanders grow their bases along a fixed doctrine: one deep, one wide.
    private static readonly OpsModule[] DeepPlan =
    {
        OpsModule.CommandPost, OpsModule.Battery, OpsModule.EwDetachment, OpsModule.FireDirection, OpsModule.LogisticsHub,
        OpsModule.PrecisionCell, OpsModule.NetworkCell, OpsModule.FortifiedFob, OpsModule.GroundStation, OpsModule.DataCenter,
    };

    private static readonly OpsModule[] WidePlan =
    {
        OpsModule.CommandPost, OpsModule.GroundStation, OpsModule.TeamHide, OpsModule.Battery, OpsModule.LogisticsHub,
        OpsModule.EwDetachment, OpsModule.AirCell, OpsModule.FortifiedFob, OpsModule.TrackingArray, OpsModule.LaunchComplex,
    };

    public static ref readonly OpsModuleDef Def(OpsModule module) => ref Defs[Math.Clamp((int)module, 0, Defs.Length - 1)];

    public static bool IsValid(byte raw) => raw < ModuleCount;

    public static OpsModule Branch(WarOpsFamily family, int level) =>
        (OpsModule)(3 + (int)family * 3 + Math.Clamp(level, 1, MaxLevel) - 1);

    public static OpsModule Core(int level) => (OpsModule)(Math.Clamp(level, 1, MaxLevel) - 1);

    /// <summary>Branch modules the core track lets the base hold.</summary>
    public static int Slots(int core) => core <= 0 ? 0 : core == 1 ? 3 : core == 2 ? 5 : 7;

    /// <summary>The module that unlocks an action: its family's branch at the action's level.</summary>
    public static OpsModule UnlockOf(in OpsActionDef def) => Branch(def.Family, Math.Max(1, (int)def.MinTier));

    /// <summary>Specialist: a branch built to level 3 pays a quarter less for its missions.</summary>
    public static float CostFactor(in OpsDoctrineState s, WarOpsFamily family) => s.Level(family) >= MaxLevel ? SpecialistCostFactor : 1f;

    /// <summary>Combined arms: three branches standing turn missions round 10% faster, all four 20%.</summary>
    public static float CooldownFactor(in OpsDoctrineState s) =>
        s.Branches >= 4 ? CombinedArmsCooldown4 : s.Branches >= 3 ? CombinedArmsCooldown3 : 1f;

    /// <summary>
    /// Whether <paramref name="module"/> is the next one the base can order. <paramref name="levels"/> are the
    /// levels built (standing or lost), so a lost module blocks the next level until it is rebuilt.
    /// </summary>
    public static bool CanBuild(byte core, ReadOnlySpan<byte> levels, OpsModule module, out string reason)
    {
        ref readonly OpsModuleDef d = ref Def(module);
        if (d.IsCore)
        {
            if (core == 0) { reason = d.Level == 1 ? string.Empty : "Found a base first"; return d.Level == 1; }
            if (d.Level <= core) { reason = d.Name + " is built"; return false; }
            if (d.Level != core + 1) { reason = "Needs " + Def(Core(d.Level - 1)).Name; return false; }
            reason = string.Empty;
            return true;
        }
        if (core == 0) { reason = "Found a base first"; return false; }
        int built = 0;
        for (int i = 0; i < levels.Length; i++) built += levels[i];
        int have = levels[(int)d.Family];
        if (d.Level <= have) { reason = d.Name + " is built"; return false; }
        if (d.Level != have + 1) { reason = "Needs " + Def(Branch(d.Family, d.Level - 1)).Name; return false; }
        if (d.Level == MaxLevel && core < 2) { reason = "Needs " + Def(OpsModule.LogisticsHub).Name; return false; }
        if (built >= Slots(core)) { reason = core < MaxLevel ? "No free slot: build " + Def(Core(core + 1)).Name : "All 7 slots used"; return false; }
        reason = string.Empty;
        return true;
    }

    /// <summary>The next module of the side's AI doctrine the base can order, if any.</summary>
    public static bool TryNextAiModule(byte side, byte core, ReadOnlySpan<byte> levels, out OpsModule module)
    {
        OpsModule[] plan = (side & 1) == 1 ? DeepPlan : WidePlan;
        for (int i = 0; i < plan.Length; i++)
        {
            if (!CanBuild(core, levels, plan[i], out _)) continue;
            module = plan[i];
            return true;
        }
        module = default;
        return false;
    }
}
