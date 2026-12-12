using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// One piece of a player's forward operating base: a step of the core track, one level of an OPS branch, or one level
/// of the skill line. Branch modules are branch-major (<see cref="OpsDoctrine.BranchModule"/>); each OPS branch module
/// unlocks exactly one OPS action, and each skill module grants wing perks (<see cref="OpsSkillPerks"/>).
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
    AidStation = 15,
    FlightSchool = 16,
    TacticsCell = 17,
}

internal readonly struct OpsModuleDef
{
    public readonly OpsModule Module;
    public readonly bool IsCore;
    /// <summary>Branch of an OPS branch module; meaningless for the core track and the skill line (see <see cref="Branch"/>).</summary>
    public readonly WarOpsFamily Family;
    /// <summary>The line of levels the module belongs to: the family number of an OPS branch, <see cref="OpsDoctrine.SkillBranch"/> or <see cref="OpsDoctrine.CoreBranch"/>.</summary>
    public readonly byte Branch;
    public readonly byte Level;
    public readonly string Name;
    public readonly string Role;
    public readonly float Cost;
    public readonly OpsSubpath Subpath;
    /// <summary>Stock vehicles (encyclopedia keys) that bring the module, in order of preference.</summary>
    public readonly string[] TruckKeys;

    public OpsModuleDef(OpsModule module, byte branch, byte level, string name, string role, float cost, OpsSubpath subpath, params string[] truckKeys)
    {
        Module = module;
        Branch = branch;
        IsCore = branch == OpsDoctrine.CoreBranch;
        Family = branch < OpsDoctrine.FamilyCount ? (WarOpsFamily)branch : default;
        Level = level;
        Name = name;
        Role = role;
        Cost = cost;
        Subpath = subpath;
        TruckKeys = truckKeys;
    }

    public bool IsSkill => Branch == OpsDoctrine.SkillBranch;

    /// <summary>One of the four OPS families' branches (Fires, Space, Cyber, SOF): not the core track, not the skill line.</summary>
    public bool IsOpsBranch => Branch < OpsDoctrine.FamilyCount;

    public OpsPath Path => OpsPaths.PathOf(Subpath);
}

/// <summary>What a base has standing: the core level and each branch's level (modules whose truck is parked).</summary>
internal readonly struct OpsDoctrineState
{
    public readonly byte Core;
    public readonly byte Fires, Space, Cyber, Sof;
    /// <summary>Branch modules built, standing or not: a lost module keeps its slot until it is rebuilt or dismantled.</summary>
    public readonly byte Built;
    /// <summary>The skill line's standing level (0-3).</summary>
    public readonly byte Skill;

    public OpsDoctrineState(byte core, byte fires, byte space, byte cyber, byte sof, byte built, byte skill = 0)
    {
        Core = core;
        Fires = fires;
        Space = space;
        Cyber = cyber;
        Sof = sof;
        Built = built;
        Skill = skill;
    }

    public byte Level(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Fires => Fires,
        WarOpsFamily.Space => Space,
        WarOpsFamily.Cyber => Cyber,
        WarOpsFamily.Sof => Sof,
        _ => 0,
    };

    /// <summary>The standing level of any line: an OPS family's number, or the skill line's.</summary>
    public byte LevelOf(int branch) => branch == OpsDoctrine.SkillBranch ? Skill : branch < OpsDoctrine.FamilyCount ? Level((WarOpsFamily)branch) : (byte)0;

    /// <summary>OPS branches standing (the skill line runs no missions, so it does not count).</summary>
    public int Branches => (Fires > 0 ? 1 : 0) + (Space > 0 ? 1 : 0) + (Cyber > 0 ? 1 : 0) + (Sof > 0 ? 1 : 0);
}

/// <summary>
/// The FOB doctrine: one base per player, grown a module at a time. The core track sets how many branch modules
/// the base can hold (3 / 5 / 7), so a player either goes deep (a level-3 specialist branch is cheaper to use) or
/// wide (three or four branches turn every mission round faster). A base grows along three paths (<see cref="OpsPaths"/>):
/// COMMAND (the core track, Fires, SOF), OPS (Space, Cyber) and SKILL (the skill line); the player's authorizations
/// (<see cref="OpsAuthority"/>) clear how far each OPS lane may go.
/// </summary>
internal static class OpsDoctrine
{
    public const byte MaxLevel = 3;
    public const int ModuleCount = 18;
    /// <summary>The OPS families a branch can belong to, then the skill line after them.</summary>
    public const byte FamilyCount = 4, SkillBranch = 4, BranchCount = 5, CoreBranch = 255;
    public const float FoundCost = 30f, RelocateCost = 10f, RebuildFactor = 0.5f;
    public const float SpecialistCostFactor = 0.75f, CombinedArmsCooldown3 = 0.9f, CombinedArmsCooldown4 = 0.8f;

    private const byte FiresLine = (byte)WarOpsFamily.Fires, SpaceLine = (byte)WarOpsFamily.Space,
        CyberLine = (byte)WarOpsFamily.Cyber, SofLine = (byte)WarOpsFamily.Sof;

    private static readonly OpsModuleDef[] Defs =
    {
        new OpsModuleDef(OpsModule.CommandPost, CoreBranch, 1, "COMMAND POST", "3 module slots", FoundCost, OpsSubpath.Strategic, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.LogisticsHub, CoreBranch, 2, "LOGISTICS HUB", "5 slots, supply dump, MG nests", 30f, OpsSubpath.Strategic, "HLT-FT", "Truck2-FT"),
        new OpsModuleDef(OpsModule.FortifiedFob, CoreBranch, 3, "FORTIFIED FOB", "7 slots, wire, towers, AA", 40f, OpsSubpath.Strategic, "LightTruck1_AA", "Truck2-MRAP"),
        new OpsModuleDef(OpsModule.Battery, FiresLine, 1, "BATTERY", "Gun truck, drives out to fire", 15f, OpsSubpath.Artillery, "HLT-MART", "Truck2-MLRS"),
        new OpsModuleDef(OpsModule.FireDirection, FiresLine, 2, "FIRE DIRECTION", "Smoke and EMP rounds", 25f, OpsSubpath.Artillery, "HLT-M", "Truck2-M"),
        new OpsModuleDef(OpsModule.PrecisionCell, FiresLine, 3, "PRECISION CELL", "Guided rounds", 35f, OpsSubpath.Artillery, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.GroundStation, SpaceLine, 1, "GROUND STATION", "Satellite uplink", 15f, OpsSubpath.Space, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.TrackingArray, SpaceLine, 2, "TRACKING ARRAY", "Moving-target tracking", 25f, OpsSubpath.Space, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.LaunchComplex, SpaceLine, 3, "LAUNCH COMPLEX", "ASAT erector", 35f, OpsSubpath.Space, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.EwDetachment, CyberLine, 1, "EW DETACHMENT", "Jammer truck, drives out to jam", 15f, OpsSubpath.EwCyber, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.NetworkCell, CyberLine, 2, "NETWORK CELL", "Comms intrusion", 25f, OpsSubpath.EwCyber, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.DataCenter, CyberLine, 3, "DATA CENTER", "Air-defence net attack", 35f, OpsSubpath.EwCyber, "HLT-FT", "Truck2-FT"),
        new OpsModuleDef(OpsModule.TeamHide, SofLine, 1, "TEAM HIDE", "Recon team", 15f, OpsSubpath.SpecOps, "Truck2-MRAP", "HLT-L"),
        new OpsModuleDef(OpsModule.AirCell, SofLine, 2, "AIR CELL", "Helicopter LZ", 25f, OpsSubpath.SpecOps, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.StrikeCell, SofLine, 3, "STRIKE CELL", "Demolition team", 35f, OpsSubpath.SpecOps, "Truck2-MRAP", "HLT-L"),
        new OpsModuleDef(OpsModule.AidStation, SkillBranch, 1, "AID STATION", "Medics and a chute loft: survival perks", 15f, OpsSubpath.Pilot, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.FlightSchool, SkillBranch, 2, "FLIGHT SCHOOL", "Classroom and trainers: wing training perks", 25f, OpsSubpath.Wing, "HLT-FT", "Truck2-FT"),
        new OpsModuleDef(OpsModule.TacticsCell, SkillBranch, 3, "TACTICS CELL", "EW lessons: missile-defence perks", 35f, OpsSubpath.Pilot, "HLT-R", "Truck2-R"),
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

    /// <summary>The module of an OPS family's branch at a level.</summary>
    public static OpsModule Branch(WarOpsFamily family, int level) => BranchModule((int)family, level);

    /// <summary>The module of any branch line (an OPS family's number, or <see cref="SkillBranch"/>) at a level.</summary>
    public static OpsModule BranchModule(int branch, int level) =>
        (OpsModule)(3 + Math.Clamp(branch, 0, BranchCount - 1) * 3 + Math.Clamp(level, 1, MaxLevel) - 1);

    public static OpsModule SkillModule(int level) => BranchModule(SkillBranch, level);

    public static OpsModule Core(int level) => (OpsModule)(Math.Clamp(level, 1, MaxLevel) - 1);

    /// <summary>Branch modules the core track lets the base hold.</summary>
    public static int Slots(int core) => core <= 0 ? 0 : core == 1 ? 3 : core == 2 ? 5 : 7;

    /// <summary>Branch modules the base holds: the core track's slots plus the owner's authorization slots.</summary>
    public static int Slots(int core, OpsAuthority authority) =>
        core <= 0 ? 0 : Slots(core) + (authority ?? OpsAuthority.Cleared).ExtraSlots;

    /// <summary>The module that unlocks an action: its family's branch at the action's level.</summary>
    public static OpsModule UnlockOf(in OpsActionDef def) => Branch(def.Family, Math.Max(1, (int)def.MinTier));

    /// <summary>Specialist: a branch built to level 3 pays a quarter less for its missions.</summary>
    public static float CostFactor(in OpsDoctrineState s, WarOpsFamily family) => s.Level(family) >= MaxLevel ? SpecialistCostFactor : 1f;

    /// <summary>Combined arms: three branches standing turn missions round 10% faster, all four 20%.</summary>
    public static float CooldownFactor(in OpsDoctrineState s) =>
        s.Branches >= 4 ? CombinedArmsCooldown4 : s.Branches >= 3 ? CombinedArmsCooldown3 : 1f;

    /// <summary>
    /// Whether <paramref name="module"/> is the next one the base can order, for a player with every tier cleared.
    /// <paramref name="levels"/> are the levels built per branch line (standing or lost), so a lost module blocks the
    /// next level until it is rebuilt; a span of four leaves out the skill line.
    /// </summary>
    public static bool CanBuild(byte core, ReadOnlySpan<byte> levels, OpsModule module, out string reason) =>
        CanBuild(core, levels, module, OpsAuthority.Cleared, out reason);

    /// <summary>
    /// Whether <paramref name="module"/> is the next one the base can order for a player holding
    /// <paramref name="authority"/>: the OPS lanes need their tier cleared, and mastery can add slots.
    /// </summary>
    public static bool CanBuild(byte core, ReadOnlySpan<byte> levels, OpsModule module, OpsAuthority authority, out string reason)
    {
        authority ??= OpsAuthority.Cleared;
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
        int have = d.Branch < levels.Length ? levels[d.Branch] : 0;
        if (d.Level <= have) { reason = d.Name + " is built"; return false; }
        if (d.Level != have + 1) { reason = "Needs " + Def(BranchModule(d.Branch, d.Level - 1)).Name; return false; }
        if (d.Level == MaxLevel && core < 2) { reason = "Needs " + Def(OpsModule.LogisticsHub).Name; return false; }
        if (d.IsOpsBranch && !authority.Clears(d.Family, d.Level)) { reason = authority.LockReason(d.Family, d.Level); return false; }
        int slots = Slots(core, authority);
        if (built >= slots) { reason = core < MaxLevel ? "No free slot: build " + Def(Core(core + 1)).Name : "All " + slots + " slots used"; return false; }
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
