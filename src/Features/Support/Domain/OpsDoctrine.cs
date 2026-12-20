using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// One piece of a player's forward operating base: a step of the core track, one level of an OPS branch, one level
/// of the skill line, or a compound fortification / security defense upgrade. Branch modules are branch-major
/// (<see cref="OpsDoctrine.BranchModule"/>); each OPS branch module unlocks one OPS action, each skill module grants
/// wing perks (<see cref="OpsSkillPerks"/>), and fortification/security modules harden the perimeter and deploy live
/// emplacements and air-defense units without consuming OPS branch slots.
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
    PerimeterWire = 18,
    HescoWalls = 19,
    HardenedBastion = 20,
    ShoradPost = 21,
    SamRadarScreen = 22,
    CramAirShield = 23,
}

internal readonly struct OpsModuleDef
{
    public readonly OpsModule Module;
    public readonly bool IsCore;
    /// <summary>Branch of an OPS branch module; meaningless for core, skill, fortification or security (see <see cref="Branch"/>).</summary>
    public readonly WarOpsFamily Family;
    /// <summary>The line of levels the module belongs to: 0-3 OPS families, <see cref="OpsDoctrine.SkillBranch"/>, <see cref="OpsDoctrine.FortifyBranch"/>, <see cref="OpsDoctrine.SecurityBranch"/>, or <see cref="OpsDoctrine.CoreBranch"/>.</summary>
    public readonly byte Branch;
    public readonly byte Level;
    public readonly string Name;
    public readonly string Role;
    /// <summary>Build cost in millions of dollars ($M), paid from player Allocation or AI faction funds (not scaled by Theater ops_cost).</summary>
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
    public bool IsFortify => Branch == OpsDoctrine.FortifyBranch;
    public bool IsSecurity => Branch == OpsDoctrine.SecurityBranch;
    /// <summary>Compound fortification or active security defense line (does not consume OPS branch slots).</summary>
    public bool IsDefense => IsFortify || IsSecurity;
    /// <summary>One of the four OPS families' branches (Fires, Space, Cyber, SOF).</summary>
    public bool IsOpsBranch => Branch < OpsDoctrine.FamilyCount;
    /// <summary>Whether building this module occupies one of the FOB's 3/5/7 (+mastery) branch slots.</summary>
    public bool UsesBranchSlot => IsOpsBranch || IsSkill;

    public OpsPath Path => OpsPaths.PathOf(Subpath);
}

/// <summary>What a base has standing: core, defense tracks (fortification &amp; security), OPS branches and skill line.</summary>
internal readonly struct OpsDoctrineState
{
    public readonly byte Core;
    public readonly byte Fires, Space, Cyber, Sof;
    /// <summary>OPS/Skill branch modules built, standing or not: a lost module keeps its slot until rebuilt or dismantled.</summary>
    public readonly byte Built;
    /// <summary>The skill line's standing level (0-3).</summary>
    public readonly byte Skill;
    /// <summary>The compound fortification line's standing level (0-3).</summary>
    public readonly byte Fortify;
    /// <summary>The active security / air-defense line's standing level (0-3).</summary>
    public readonly byte Security;

    public OpsDoctrineState(byte core, byte fires, byte space, byte cyber, byte sof, byte built, byte skill = 0, byte fortify = 0, byte security = 0)
    {
        Core = core;
        Fires = fires;
        Space = space;
        Cyber = cyber;
        Sof = sof;
        Built = built;
        Skill = skill;
        Fortify = fortify;
        Security = security;
    }

    public byte Level(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Fires => Fires,
        WarOpsFamily.Space => Space,
        WarOpsFamily.Cyber => Cyber,
        WarOpsFamily.Sof => Sof,
        _ => 0,
    };

    /// <summary>The standing level of any branch line (OPS family, skill, fortification or security).</summary>
    public byte LevelOf(int branch) => branch switch
    {
        OpsDoctrine.SkillBranch => Skill,
        OpsDoctrine.FortifyBranch => Fortify,
        OpsDoctrine.SecurityBranch => Security,
        _ when branch >= 0 && branch < OpsDoctrine.FamilyCount => Level((WarOpsFamily)branch),
        _ => 0,
    };

    /// <summary>OPS branches standing (skill, fortification and security run no missions, so they do not count).</summary>
    public int Branches => (Fires > 0 ? 1 : 0) + (Space > 0 ? 1 : 0) + (Cyber > 0 ? 1 : 0) + (Sof > 0 ? 1 : 0);
}

/// <summary>
/// The FOB doctrine: one open truck laager per player, grown outward from a central command truck a module at a time.
/// The core track sets branch-slot capacity (3 / 5 / 7) and unlocks higher defense tiers; dedicated Fortification and
/// Security tracks add localized field works and live SHORAD, SAM, radar and C-RAM air defenses without enclosing walls
/// and without competing for OPS branch slots.
/// </summary>
internal static class OpsDoctrine
{
    public const byte MaxLevel = 3;
    public const int ModuleCount = 24;
    /// <summary>0-3 OPS families, 4 Skill, 5 Fortification, 6 Security; first 5 lines share branch slots.</summary>
    public const byte FamilyCount = 4, SkillBranch = 4, SlotBranchCount = 5, FortifyBranch = 5, SecurityBranch = 6, BranchCount = 7, CoreBranch = 255;
    public const float FoundCost = OpsEconomy.FoundCost, RelocateCost = OpsEconomy.RelocateCost,
        ReinforceCost = OpsEconomy.ReinforceCost, RebuildFactor = OpsEconomy.RebuildFactor;
    public const float CombinedArmsCooldown3 = 0.9f, CombinedArmsCooldown4 = 0.8f;

    private const byte FiresLine = (byte)WarOpsFamily.Fires, SpaceLine = (byte)WarOpsFamily.Space,
        CyberLine = (byte)WarOpsFamily.Cyber, SofLine = (byte)WarOpsFamily.Sof;

    private static readonly OpsModuleDef[] Defs =
    {
        new OpsModuleDef(OpsModule.CommandPost, CoreBranch, 1, "COMMAND POST", "Central hub · 3 slots · +4 OP/m · 140 OP cap", OpsEconomy.CoreCostL1, OpsSubpath.Strategic, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.LogisticsHub, CoreBranch, 2, "LOGISTICS HUB", "5 slots · +6 OP/m · 180 OP cap · L3 branches & L2 defense", OpsEconomy.CoreCostL2, OpsSubpath.Strategic, "HLT-FT", "Truck2-FT"),
        new OpsModuleDef(OpsModule.FortifiedFob, CoreBranch, 3, "FORTIFIED FOB", "7 slots · +10 OP/m · 240 OP cap · L3 defense", OpsEconomy.CoreCostL3, OpsSubpath.Strategic, "LightTruck1_AA", "Truck2-MRAP"),
        new OpsModuleDef(OpsModule.Battery, FiresLine, 1, "BATTERY", "Gun truck, drives out to fire · +1 OP/m", OpsEconomy.BranchCostL1, OpsSubpath.Artillery, "HLT-MART", "Truck2-MLRS"),
        new OpsModuleDef(OpsModule.FireDirection, FiresLine, 2, "FIRE DIRECTION", "Smoke and EMP rounds · +2 OP/m", OpsEconomy.BranchCostL2, OpsSubpath.Artillery, "HLT-M", "Truck2-M"),
        new OpsModuleDef(OpsModule.PrecisionCell, FiresLine, 3, "PRECISION CELL", "Guided rounds · +4.5 OP/m", OpsEconomy.BranchCostL3, OpsSubpath.Artillery, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.GroundStation, SpaceLine, 1, "GROUND STATION", "Satellite uplink · +1 OP/m", OpsEconomy.BranchCostL1, OpsSubpath.Space, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.TrackingArray, SpaceLine, 2, "TRACKING ARRAY", "Moving-target tracking · +2 OP/m", OpsEconomy.BranchCostL2, OpsSubpath.Space, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.LaunchComplex, SpaceLine, 3, "LAUNCH COMPLEX", "ASAT erector & orbital strike · +4.5 OP/m", OpsEconomy.BranchCostL3, OpsSubpath.Space, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.EwDetachment, CyberLine, 1, "EW DETACHMENT", "Jammer truck, drives out to jam · +1 OP/m", OpsEconomy.BranchCostL1, OpsSubpath.EwCyber, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.NetworkCell, CyberLine, 2, "NETWORK CELL", "Comms intrusion · +2 OP/m", OpsEconomy.BranchCostL2, OpsSubpath.EwCyber, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.DataCenter, CyberLine, 3, "DATA CENTER", "Air-defense net attack · +4.5 OP/m", OpsEconomy.BranchCostL3, OpsSubpath.EwCyber, "HLT-FT", "Truck2-FT"),
        new OpsModuleDef(OpsModule.TeamHide, SofLine, 1, "TEAM HIDE", "Recon team · +1 OP/m", OpsEconomy.BranchCostL1, OpsSubpath.SpecOps, "Truck2-MRAP", "HLT-L"),
        new OpsModuleDef(OpsModule.AirCell, SofLine, 2, "AIR CELL", "Helicopter LZ · +2 OP/m", OpsEconomy.BranchCostL2, OpsSubpath.SpecOps, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.StrikeCell, SofLine, 3, "STRIKE CELL", "Demolition team · +4.5 OP/m", OpsEconomy.BranchCostL3, OpsSubpath.SpecOps, "Truck2-MRAP", "HLT-L"),
        new OpsModuleDef(OpsModule.AidStation, SkillBranch, 1, "AID STATION", "Medics and a chute loft: survival perks · +1 OP/m", OpsEconomy.BranchCostL1, OpsSubpath.Pilot, "HLT-L", "Truck2-L"),
        new OpsModuleDef(OpsModule.FlightSchool, SkillBranch, 2, "FLIGHT SCHOOL", "Classroom and trainers: wing training perks · +2 OP/m", OpsEconomy.BranchCostL2, OpsSubpath.Wing, "HLT-FT", "Truck2-FT"),
        new OpsModuleDef(OpsModule.TacticsCell, SkillBranch, 3, "TACTICS CELL", "EW lessons: missile-defense perks · +4.5 OP/m", OpsEconomy.BranchCostL3, OpsSubpath.Pilot, "HLT-R", "Truck2-R"),
        new OpsModuleDef(OpsModule.PerimeterWire, FortifyBranch, 1, "PERIMETER WIRE", "Localized berms, wire hides, 2× MG emplacements · +1 OP/m", OpsEconomy.FortifyCostL1, OpsSubpath.Fortification, "Truck2-L", "HLT-L"),
        new OpsModuleDef(OpsModule.HescoWalls, FortifyBranch, 2, "HESCO BASTIONS", "Localized HESCO revetments, 2× 23mm + ATGM · +2 OP/m", OpsEconomy.FortifyCostL2, OpsSubpath.Fortification, "Truck2-MRAP", "HLT-FT"),
        new OpsModuleDef(OpsModule.HardenedBastion, FortifyBranch, 3, "HARDENED BASTION", "Local T-wall redoubt, field repair, 2× MANPADS + ATGM · +4.5 OP/m", OpsEconomy.FortifyCostL3, OpsSubpath.Fortification, "AFV8_IFV", "AFV8_APC", "Truck2-MRAP"),
        new OpsModuleDef(OpsModule.ShoradPost, SecurityBranch, 1, "SHORAD BATTERY", "Live SPAAG + AA truck picket defending base · +1 OP/m", OpsEconomy.SecurityCostL1, OpsSubpath.Security, "SPAAG1", "LightTruck1_AA"),
        new OpsModuleDef(OpsModule.SamRadarScreen, SecurityBranch, 2, "SAM & RADAR NET", "Live mobile SAM launcher + early-warning radar · +2 OP/m", OpsEconomy.SecurityCostL2, OpsSubpath.Security, "AFV8_SAM", "Truck2-RSAM", "SPAAG2"),
        new OpsModuleDef(OpsModule.CramAirShield, SecurityBranch, 3, "C-RAM / IADS SHIELD", "Live C-RAM point defense + SPAAG2 interceptor · +4.5 OP/m", OpsEconomy.SecurityCostL3, OpsSubpath.Security, "Truck2-CRAM", "Truck2-LADS", "SPAAG2"),
    };

    // AI commanders grow their bases along a fixed doctrine (including security & fortifications): one deep, one wide.
    private static readonly OpsModule[] DeepPlan =
    {
        OpsModule.CommandPost, OpsModule.Battery, OpsModule.PerimeterWire, OpsModule.EwDetachment, OpsModule.ShoradPost,
        OpsModule.FireDirection, OpsModule.LogisticsHub, OpsModule.HescoWalls, OpsModule.PrecisionCell, OpsModule.SamRadarScreen,
        OpsModule.NetworkCell, OpsModule.FortifiedFob, OpsModule.GroundStation, OpsModule.DataCenter,
    };

    private static readonly OpsModule[] WidePlan =
    {
        OpsModule.CommandPost, OpsModule.GroundStation, OpsModule.PerimeterWire, OpsModule.TeamHide, OpsModule.ShoradPost,
        OpsModule.Battery, OpsModule.LogisticsHub, OpsModule.HescoWalls, OpsModule.EwDetachment, OpsModule.SamRadarScreen,
        OpsModule.AirCell, OpsModule.FortifiedFob, OpsModule.TrackingArray, OpsModule.LaunchComplex,
    };

    public static ref readonly OpsModuleDef Def(OpsModule module) => ref Defs[Math.Clamp((int)module, 0, Defs.Length - 1)];

    public static bool IsValid(byte raw) => raw < ModuleCount;

    /// <summary>The module of an OPS family's branch at a level.</summary>
    public static OpsModule Branch(WarOpsFamily family, int level) => BranchModule((int)family, level);

    /// <summary>The module of any branch line (OPS family, skill, fortification or security) at a level.</summary>
    public static OpsModule BranchModule(int branch, int level) =>
        (OpsModule)(3 + Math.Clamp(branch, 0, BranchCount - 1) * 3 + Math.Clamp(level, 1, MaxLevel) - 1);

    public static OpsModule SkillModule(int level) => BranchModule(SkillBranch, level);
    public static OpsModule FortifyModule(int level) => BranchModule(FortifyBranch, level);
    public static OpsModule SecurityModule(int level) => BranchModule(SecurityBranch, level);

    public static OpsModule Core(int level) => (OpsModule)(Math.Clamp(level, 1, MaxLevel) - 1);

    /// <summary>Branch modules the core track lets the base hold.</summary>
    public static int Slots(int core) => core <= 0 ? 0 : core == 1 ? 3 : core == 2 ? 5 : 7;

    /// <summary>Branch modules the base holds: the core track's slots plus the owner's authorization slots.</summary>
    public static int Slots(int core, OpsAuthority authority) =>
        core <= 0 ? 0 : Slots(core) + (authority ?? OpsAuthority.Cleared).ExtraSlots;

    /// <summary>The module that unlocks an action: its family's branch at the action's level.</summary>
    public static OpsModule UnlockOf(in OpsActionDef def) => Branch(def.Family, Math.Max(1, (int)def.MinTier));

    /// <summary>
    /// Per-family FOB cost multiplier (always 1.0): Tier-3 buildings now reward specialization through
    /// <see cref="OpsEconomy.ModuleOpPerMin(byte, byte)"/> (+4.5 OP/m passive income) instead of hidden cost stacking.
    /// </summary>
    public static float CostFactor(in OpsDoctrineState s, WarOpsFamily family) => 1f;

    /// <summary>Combined arms: three branches standing turn missions round 10% faster, all four 20%.</summary>
    public static float CooldownFactor(in OpsDoctrineState s) =>
        s.Branches >= 4 ? CombinedArmsCooldown4 : s.Branches >= 3 ? CombinedArmsCooldown3 : 1f;

    /// <summary>
    /// Whether <paramref name="module"/> is the next one the base can order, for a player with every tier cleared.
    /// <paramref name="levels"/> are the levels built per branch line (standing or lost).
    /// </summary>
    public static bool CanBuild(byte core, ReadOnlySpan<byte> levels, OpsModule module, out string reason) =>
        CanBuild(core, levels, module, OpsAuthority.Cleared, out reason);

    /// <summary>
    /// Whether <paramref name="module"/> is the next one the base can order for a player holding
    /// <paramref name="authority"/>: OPS lanes need clearance, defense lines gate on Core level without using branch slots.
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
        int have = d.Branch < levels.Length ? levels[d.Branch] : 0;
        if (d.Level <= have) { reason = d.Name + " is built"; return false; }
        if (d.Level != have + 1) { reason = "Needs " + Def(BranchModule(d.Branch, d.Level - 1)).Name; return false; }

        if (d.IsDefense)
        {
            if (d.Level > core) { reason = "Needs " + Def(Core(d.Level)).Name; return false; }
            reason = string.Empty;
            return true;
        }

        int built = 0;
        int slotLines = Math.Min(levels.Length, SlotBranchCount);
        for (int i = 0; i < slotLines; i++) built += levels[i];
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
