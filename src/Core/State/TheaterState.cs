using System;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;

namespace BoscaliSummer.Core.State;

internal enum TheaterWarPosture : byte { Cautious = 0, Steady = 1, Bold = 2 }
internal enum TheaterOpKind : byte { Assault = 0, Defend = 1, Recon = 2 }
internal enum TheaterPhase : byte { Awaiting = 0, Forming = 1, Advancing = 2, InContact = 3, Holding = 4, Scouting = 5, Withdrawing = 6 }
internal enum TheaterPhaseNote : byte { None = 0, NoSteering = 1, NoForces = 2 }
internal enum TheaterFrontStatus : byte { Unconfirmed = 0, Holding = 1, UnderPressure = 2, InContact = 3 }
internal enum TheaterCarrier : byte { None = 0, Ground = 1, AirNaval = 2 }
internal enum TheaterRisk : byte { Unknown = 0, Moderate = 1, High = 2 }
internal enum TheaterOutcome : byte { None = 0, Secured = 1, Repulsed = 2, Stalled = 3, CalledOff = 4, Redirected = 5 }
internal enum TheaterWhy : byte
{
    None = 0, ObjectiveCaptured = 1, FrontAdvanced = 2, HeldClear = 3, Observed = 4, ForcesLost = 5,
    FrontPushedBack = 6, ObjectiveLost = 7, NoForces = 8, TimeLimit = 9, BaseLost = 10, FrontVanished = 11,
}
internal enum TheaterThreatWhy : byte
{ None = 0, Nominal = 1, AirContact = 2, AirOutnumbered = 3, GroundContact = 4, BaseContested = 5, BasesContested = 6 }
internal enum TheaterEmptyReason : byte
{
    None = 0, StaffOff = 1, HostLacksModule = 2, NoFaction = 3, WaitingForHost = 4, FirstReview = 5, NoFronts = 6,
    NoGroundWar = 7, NoFriendlyGroundNearFront = 8, FrontsQuiet = 9, PostureTooCautious = 10, CalledOff = 11,
    StaffFault = 12, OperationLive = 13, TacticsOff = 14, RtsOwnsOrders = 15, NoTerritoryField = 16,
}
internal enum TheaterViewState : byte { Live = 0, WaitingForHost = 1, HostLacksModule = 2, StaffOff = 3, NoFaction = 4, Stale = 5 }

internal static class TheaterDrawLimits
{
    public const float MinimumMetres = 1500f, MaximumMetres = 30000f, SnapMetres = 8000f;
}

internal enum TheaterCommandCode : byte
{
    None = 0, Accepted = 1, StaleChoice = 2, Locked = 3, RateLimited = 4, Invalid = 5, NoOperation = 6,
    SessionChanged = 7, Unconfirmed = 8, NotAllowed = 9,
}

[Flags]
internal enum TheaterCaps : ushort
{
    None = 0, StaffRunning = 1, GroundSteering = 2, GroundCarriers = 4, GroundWar = 8,
    ConvoyGroups = 16, HumanPilot = 32, TerritoryField = 64, Objectives = 128, Intel = 256,
}

internal enum GroundStage : byte { None = 0, Rally = 1, Line = 2, Assault = 3, Contact = 4, Withdraw = 5 }

internal enum GroundReason : byte
{
    Ready = 0, TacticsOff = 1, RtsOwnsOrders = 2, Unsupported = 3, NotHost = 4, NoVehicles = 5, NoFront = 6, Pending = 7,
    Unknown = 255,
}

internal enum WaveState : byte { Off = 0, Earning = 1, Blocked = 2 }

internal enum WaveBlock : byte
{ None = 0, SwitchedOff = 1, NoSorties = 2, MissionForbids = 3, NoOperation = 4, NoDepot = 5, NoGroup = 6, Cooling = 7, PoolShort = 8 }

internal static class ContactWindow { public const float FreshSeconds = 30f; }

internal static class PostureRule
{
    public const float CautiousRatio = 1.25f, SteadyRatio = 1.0f, BoldRatio = 0.75f;
    public static float Ratio(TheaterWarPosture posture) =>
        posture == TheaterWarPosture.Cautious ? CautiousRatio : posture == TheaterWarPosture.Bold ? BoldRatio : SteadyRatio;
}

internal sealed class TheaterFrontView
{
    public string Key = "", Name = "";
    public float X, Z, Pressure, Trend;
    public float ObservedAgeSeconds = -1f;
    public TheaterFrontStatus Status;
    public bool Observed, Objective, Held;
    public byte NearFriendly = 255, NearHostile = 255, Carriers = 255;
}

internal sealed class TheaterProposalView
{
    public int Id, Revision;
    public TheaterOpKind Kind;
    public string Name = "", TargetKey = "";
    public float X, Z, Radius, Pressure;
    public TheaterRisk Risk;
    public TheaterCarrier Carrier;
    public byte FriendlyGround = 255, FriendlyOther = 255, HostileTracked = 255;
    public bool Recommended;
}

internal sealed class TheaterForceMark { public float X, Z; public byte Stage, Alive; }

internal sealed class TheaterForcesView
{
    public byte Groups = 255, Vehicles = 255, Formed = 255, Rally = 255, Line = 255, Assault = 255, Contact = 255, Withdraw = 255,
        Moving = 255, Steered = 255, OnSlot = 255, Stalled = 255;
    public ushort EtaSeconds = 65535;
    public float NearestToFixMeters = -1f;
    public TheaterForceMark[] Marks = Array.Empty<TheaterForceMark>();
}

internal sealed class TheaterOperationView
{
    public int Id, Revision;
    public TheaterOpKind Kind;
    public string TargetKey = "", Name = "";
    public float X, Z, OriginX, OriginZ, Radius;
    public TheaterPhase Phase;
    public TheaterPhaseNote PhaseNote;
    public float ElapsedSeconds, LimitSeconds;
    public float Progress = -1f;
    public TheaterForcesView Forces = new TheaterForcesView();
    public string PickedBy = "";
    public ulong PickedById;
    public bool PickedByStaff;
    public float LockSeconds;
}

internal sealed class TheaterResultView
{
    public int OperationId;
    public TheaterOpKind Kind;
    public string Name = "";
    public TheaterOutcome Outcome;
    public TheaterWhy Why;
    public float AgeSeconds;
    public int Funds, Morale;
}

internal sealed class TheaterCommandResult
{
    public TheaterCommandCode Code;
    public string Detail = "";
    public float LockSeconds, SecondsAgo;
}

internal struct TheaterCensus
{
    public bool Known;
    public short AirFriendly, AirParked, AirHostileTracked, GroundFriendly, GroundHostileTracked, ShipsFriendly, ShipsHostileTracked;
    public short BasesFriendly, BasesHostile, BasesNeutral, BasesContested, Radars;
    public short SectorsFriendly, SectorsHostile, SectorsContested, SectorsNeutral;
    public short SortieCap, SortieSead, SortieCas, SortieStrike, SortieTransit;
    public float FrontMetres;
    public byte Threat;
    public TheaterThreatWhy ThreatWhy;

    public static TheaterCensus Unmeasured => new TheaterCensus
    {
        Known = false,
        AirFriendly = -1, AirParked = -1, AirHostileTracked = -1, GroundFriendly = -1, GroundHostileTracked = -1,
        ShipsFriendly = -1, ShipsHostileTracked = -1,
        BasesFriendly = -1, BasesHostile = -1, BasesNeutral = -1, BasesContested = -1, Radars = -1,
        SectorsFriendly = -1, SectorsHostile = -1, SectorsContested = -1, SectorsNeutral = -1,
        SortieCap = -1, SortieSead = -1, SortieCas = -1, SortieStrike = -1, SortieTransit = -1,
        FrontMetres = -1f, Threat = 0, ThreatWhy = TheaterThreatWhy.None,
    };
}

internal sealed class TheaterWaveView
{
    public WaveState State { get; }
    public WaveBlock Block { get; }
    public int Credits { get; }
    public int CreditsPerWave { get; }
    public string Group { get; }
    public int Cost { get; }
    public int Pool { get; }
    public int CooldownSeconds { get; }
    public int Bought { get; }
    public float LastBoughtAgo { get; }
    public bool DepotKnown { get; }
    public float DepotX { get; }
    public float DepotZ { get; }

    public TheaterWaveView(WaveState state, WaveBlock block, int credits, int creditsPerWave, string group, int cost,
        int pool, int cooldownSeconds, int bought, float lastBoughtAgo, bool depotKnown, float depotX, float depotZ)
    {
        State = state; Block = block; Credits = credits; CreditsPerWave = creditsPerWave; Group = group ?? string.Empty;
        Cost = cost; Pool = pool; CooldownSeconds = cooldownSeconds; Bought = bought; LastBoughtAgo = lastBoughtAgo;
        DepotKnown = depotKnown; DepotX = depotX; DepotZ = depotZ;
    }
}

internal sealed class TheaterOutcomeView
{
    public int Seq { get; }
    public string Title { get; }
    public string Pilot { get; }
    public float X { get; }
    public float Z { get; }
    public bool Counted { get; }
    public bool ByWing { get; }
    public int Credits { get; }

    public TheaterOutcomeView(int seq, string title, string pilot, float x, float z, bool counted, bool byWing, int credits)
    {
        Seq = seq; Title = title ?? string.Empty; Pilot = pilot ?? string.Empty; X = x; Z = z;
        Counted = counted; ByWing = byWing; Credits = credits;
    }
}

internal sealed class TheaterWarSnapshot
{
    public string Faction = "";
    public TheaterWarPosture Posture;
    public TheaterCaps Caps;
    public TheaterEmptyReason Reason;
    public float ReasonSeconds;
    public float SensedAgeSeconds;
    public float StaffPickSeconds = -1f;
    public GroundReason GroundReason = GroundReason.Unknown;
    public TheaterFrontView[] Fronts = Array.Empty<TheaterFrontView>();
    public TheaterProposalView[] Proposals = Array.Empty<TheaterProposalView>();
    public TheaterOperationView Operation;
    public TheaterWaveView Wave;
    public TheaterResultView LastResult;
    public TheaterOutcomeView LastOutcome;
    public TheaterCensus Census = TheaterCensus.Unmeasured;
    public string[] Log = Array.Empty<string>();
}

internal static class TheaterWords
{
    private const int LogLine = 64;

    internal static string Kind(TheaterOpKind kind) =>
        kind == TheaterOpKind.Defend ? "DEFEND" : kind == TheaterOpKind.Recon ? "RECON" : "ASSAULT";

    internal static string Aim(TheaterOpKind kind, bool objective, bool baseFront) =>
        kind == TheaterOpKind.Defend
            ? baseFront ? "HOLD THE AIRBASE; CLEAR THE HOSTILES AT ITS FENCE" : "RETAIN HELD GROUND; CLEAR OBSERVED PRESSURE"
        : kind == TheaterOpKind.Recon ? "OBSERVE THIS UNCERTAIN FRONT; RESISTANCE UNKNOWN"
        : objective || baseFront ? "SECURE THE MISSION TARGET AT THIS FIX" : "GAIN SIGNED CONTROL OF THIS SECTOR";

    internal static string Phase(TheaterPhase phase, TheaterPhaseNote note) => phase switch
    {
        TheaterPhase.Awaiting => note == TheaterPhaseNote.NoSteering ? "AWAITING FORCES - GROUND STEERING OFF"
            : note == TheaterPhaseNote.NoForces ? "AWAITING FORCES - NO GROUP ON THIS EFFORT YET" : "AWAITING FORCES",
        TheaterPhase.Forming => "FORMING UP",
        TheaterPhase.Advancing => "ADVANCING",
        TheaterPhase.InContact => "IN CONTACT",
        TheaterPhase.Holding => "HOLDING",
        TheaterPhase.Scouting => "SCOUTING",
        _ => "WITHDRAWING"
    };

    internal static string Outcome(TheaterOutcome outcome) => outcome switch
    {
        TheaterOutcome.Secured => "SECURED",
        TheaterOutcome.Repulsed => "REPULSED",
        TheaterOutcome.Stalled => "STALLED",
        TheaterOutcome.CalledOff => "CALLED OFF",
        TheaterOutcome.Redirected => "REDIRECTED",
        _ => ""
    };

    internal static string Why(TheaterWhy why) => why switch
    {
        TheaterWhy.ObjectiveCaptured => "OBJECTIVE CAPTURED",
        TheaterWhy.FrontAdvanced => "THE LINE MOVED UP",
        TheaterWhy.HeldClear => "HELD AND CLEAR",
        TheaterWhy.Observed => "FRONT OBSERVED",
        TheaterWhy.ForcesLost => "FORCES LOST",
        TheaterWhy.FrontPushedBack => "PUSHED BACK",
        TheaterWhy.ObjectiveLost => "OBJECTIVE LOST",
        TheaterWhy.NoForces => "NO FORCES REACHED THE FRONT",
        TheaterWhy.TimeLimit => "TIME LIMIT",
        TheaterWhy.BaseLost => "AIRBASE LOST",
        TheaterWhy.FrontVanished => "FRONT NO LONGER SENSED",
        _ => ""
    };

    internal static string Result(TheaterOpKind kind, string name, TheaterOutcome outcome, int funds, string picker)
    {
        string n = name ?? "";
        string paid = funds > 0 ? " +" + funds.ToString(CultureInfo.InvariantCulture) : "";
        string line;
        switch (outcome)
        {
            case TheaterOutcome.Secured:
                line = n + (kind == TheaterOpKind.Defend ? " HELD - ENEMY BROKEN OFF" : kind == TheaterOpKind.Recon
                    ? " SCOUTED - PICTURE UPDATED" : " TAKEN - THE LINE MOVES UP") + paid;
                break;
            case TheaterOutcome.Repulsed: line = n + " LOST GROUND - STAFF REASSESSING"; break;
            case TheaterOutcome.Stalled: line = n + " STALLED - STAFF REASSESSING"; break;
            case TheaterOutcome.CalledOff:
                line = n + " CALLED OFF" + (string.IsNullOrEmpty(picker) ? "" : " - " + picker.ToUpperInvariant());
                break;
            case TheaterOutcome.Redirected: line = "MAIN EFFORT SHIFTED TO " + n; break;
            default: return "";
        }
        return line.Length > LogLine ? line.Substring(0, LogLine) : line;
    }

    internal static string Announce(string name, TheaterOutcome outcome, int funds) => outcome switch
    {
        TheaterOutcome.Secured => "OPERATION " + name + " SECURED" + (funds > 0 ? " - +" + funds.ToString(CultureInfo.InvariantCulture) + " FUNDS, MORALE UP" : ""),
        TheaterOutcome.Repulsed => "OPERATION " + name + " LOST GROUND - STAFF REASSESSING",
        TheaterOutcome.Stalled => "OPERATION " + name + " STALLED - STAFF REASSESSING",
        _ => ""
    };

    internal static string Empty(TheaterEmptyReason reason, float seconds)
    {
        string n = Seconds(seconds);
        return reason switch
        {
            TheaterEmptyReason.StaffOff => "STAFF OFF - enable LIVING FRONT in F1 and restart",
            TheaterEmptyReason.HostLacksModule => "HOST HAS NO STAFF - ask the host to enable LIVING FRONT, or the host runs a different build",
            TheaterEmptyReason.NoFaction => "NO FACTION - take a seat on a side to see its war",
            TheaterEmptyReason.WaitingForHost => "WAITING FOR HOST - the first staff report has not arrived; controls unlock when it does",
            TheaterEmptyReason.FirstReview => "FIRST REVIEW IN " + n + " S - the staff is surveying the front before it proposes; wait for its deck",
            TheaterEmptyReason.NoFronts => "NO FRONT TO WORK - no contested ground yet; move ground forces up or wait for contact",
            TheaterEmptyReason.NoGroundWar => "NO GROUND WAR HERE - this mission fields no mobile ground force; fly sorties from MIS JOBS",
            TheaterEmptyReason.NoFriendlyGroundNearFront => "NO GROUND FORCE NEAR ANY FRONT - bring ground units within 20 km of the line",
            TheaterEmptyReason.FrontsQuiet => "ALL QUIET - held ground, no hostile contact; nothing to defend yet, wait for contact",
            TheaterEmptyReason.PostureTooCautious => "POSTURE TOO CAUTIOUS - raise it to see assaults at these odds",
            TheaterEmptyReason.CalledOff => "FRONT CALLED OFF - back in the deck in " + n + " S; pick another front meanwhile",
            TheaterEmptyReason.StaffFault => "STAFF FAULT - three reviews failed in a row; see the BepInEx log",
            TheaterEmptyReason.OperationLive => "OPERATION UNDER WAY - pick another front to redirect it",
            TheaterEmptyReason.TacticsOff => "GROUND STEERING OFF - SET SERVER > THEATER OPS > FRONTLINE TACTICS",
            TheaterEmptyReason.RtsOwnsOrders => "GROUND CONTROL RTS COMMANDS THE GROUND - THE STAFF ONLY PLANS; GIVE GROUND ORDERS FROM THE RTS",
            TheaterEmptyReason.NoTerritoryField => "NO FRONT LINE DRAWN - the Command map is off (it needs PROGRESSION in F1); restart after enabling",
            _ => ""
        };
    }

    internal static string ViewState(TheaterViewState state, float ageSeconds) => state switch
    {
        TheaterViewState.StaffOff => Empty(TheaterEmptyReason.StaffOff, 0f),
        TheaterViewState.HostLacksModule => Empty(TheaterEmptyReason.HostLacksModule, 0f),
        TheaterViewState.NoFaction => Empty(TheaterEmptyReason.NoFaction, 0f),
        TheaterViewState.WaitingForHost => Empty(TheaterEmptyReason.WaitingForHost, 0f),
        TheaterViewState.Stale => "STAFF REPORT STALE - " + Seconds(ageSeconds) + " S OLD; commands wait for a fresh report",
        _ => ""
    };

    internal static string Command(TheaterCommandCode code, string detail, float lockSeconds) => code switch
    {
        TheaterCommandCode.Accepted => "STAFF UPDATED",
        TheaterCommandCode.StaleChoice => "CHOICE CHANGED - REVIEW THE CURRENT OPTIONS",
        TheaterCommandCode.Locked => "LOCKED " + (string.IsNullOrEmpty(detail) ? "" : "BY " + detail.ToUpperInvariant() + " ") + "FOR " + Seconds(lockSeconds) + " S",
        TheaterCommandCode.RateLimited => "ONE COMMAND PER HALF SECOND",
        TheaterCommandCode.Invalid => "COMMAND NOT UNDERSTOOD",
        TheaterCommandCode.NoOperation => "NO OPERATION TO CALL OFF",
        TheaterCommandCode.SessionChanged => "MISSION OR FACTION CHANGED - REFRESHING",
        TheaterCommandCode.Unconfirmed => "HOST DID NOT ANSWER - REFRESHING STAFF",
        TheaterCommandCode.NotAllowed => "STAFF NOT RUNNING",
        _ => ""
    };

    internal static string Ground(GroundReason reason) => reason switch
    {
        GroundReason.Ready => "GROUND STEERING READY",
        GroundReason.TacticsOff => Empty(TheaterEmptyReason.TacticsOff, 0f),
        GroundReason.RtsOwnsOrders => Empty(TheaterEmptyReason.RtsOwnsOrders, 0f),
        GroundReason.Unsupported => "GAME UPDATE BROKE GROUND STEERING",
        GroundReason.NoVehicles => "NO MOBILE GROUND FORCE IN THIS MISSION - AIR AND SUPPLY ONLY",
        GroundReason.NoFront => "NO FRONT LINE DRAWN - NEEDS THE COMMAND MAP",
        _ => "-"
    };

    internal static string Wave(WaveBlock block) => block switch
    {
        WaveBlock.SwitchedOff => "WAVES SWITCHED OFF BY THE HOST",
        WaveBlock.NoSorties => "SORTIES ARE OFF ON THIS HOST - NO WAVES TO EARN",
        WaveBlock.MissionForbids => "THIS MISSION FORBIDS PURCHASED WAVES",
        WaveBlock.NoOperation => "NO OPERATION - PICK A FRONT TO EARN A WAVE",
        WaveBlock.NoDepot => "NO DEPOT LEFT TO DELIVER A WAVE",
        WaveBlock.NoGroup => "NO COMBAT CONVOY GROUP DEFINED",
        WaveBlock.Cooling => "CONVOY GROUP COOLING DOWN",
        WaveBlock.PoolShort => "POOL TOO SHORT FOR THE WAVE - CREDITS KEPT",
        _ => ""
    };

    internal static string Threat(byte level, TheaterThreatWhy why)
    {
        if (level == 0) return "-";
        string title = ThreatTitle(why);
        return "DEFCON " + level.ToString(CultureInfo.InvariantCulture) + (title.Length == 0 ? "" : " - " + title);
    }

    internal static string ThreatTitle(TheaterThreatWhy why) => why switch
    {
        TheaterThreatWhy.Nominal => "NOMINAL",
        TheaterThreatWhy.AirContact => "TRACKED HOSTILE AIR",
        TheaterThreatWhy.AirOutnumbered => "TRACKED HOSTILE AIR OUTNUMBERS OURS",
        TheaterThreatWhy.GroundContact => "GROUND CONTACT ALONG THE FRONT",
        TheaterThreatWhy.BaseContested => "ONE AIRBASE CONTESTED",
        TheaterThreatWhy.BasesContested => "SEVERAL AIRBASES CONTESTED",
        _ => ""
    };

    internal static string Risk(TheaterRisk risk) =>
        risk == TheaterRisk.Moderate ? "MODERATE" : risk == TheaterRisk.High ? "HIGH" : "-";

    internal static string FrontStatus(TheaterFrontStatus status) => status switch
    {
        TheaterFrontStatus.Holding => "HOLDING",
        TheaterFrontStatus.UnderPressure => "UNDER PRESSURE",
        TheaterFrontStatus.InContact => "IN CONTACT",
        _ => "UNCONFIRMED"
    };

    internal static string Posture(TheaterWarPosture posture) =>
        "ASSAULTS NEED " + PostureRule.Ratio(posture).ToString("0.0#", CultureInfo.InvariantCulture) +
        " FRIENDLY PER HOSTILE. A LIVE OPERATION IS NEVER AFFECTED.";

    private static string Seconds(float seconds) =>
        (seconds > 0f && seconds < 100000f ? (int)System.Math.Ceiling(seconds) : 0).ToString(CultureInfo.InvariantCulture);
}

internal enum CommanderLogTone : byte { Staff = 0, Economy = 1, Order = 2, Contact = 3, Loss = 4, Alert = 5 }

internal sealed class CommanderLogLine
{
    public int TargetId { get; }
    public CommanderLogTone Tone { get; }
    public string Text { get; }
    public float Age { get; }

    public CommanderLogLine(int targetId, CommanderLogTone tone, string text, float age)
    {
        TargetId = targetId;
        Tone = tone;
        Text = text ?? "";
        Age = age;
    }
}

internal sealed class CommanderView
{
    public int Id { get; }
    public int Tier { get; }
    public int ParentId { get; }
    public bool IsFriendly { get; }
    public bool Alert { get; }
    public string Name { get; }
    public string Rank { get; }
    public string Role { get; }
    public string Site { get; }
    public string Bonus { get; }
    public string Bio { get; }
    public int PortraitSeed { get; }
    public Sprite Portrait { get; }
    public float IntelAge { get; }
    public float X { get; }
    public float Z { get; }
    public int Bounty { get; }
    public bool BountyClaimed { get; }

    public CommanderView(int id, int tier, bool isFriendly, bool alert, string name, string rank, string role, string site,
        string bonus, string bio, int portraitSeed, Sprite portrait, float intelAge, float x, float z, int bounty, bool bountyClaimed, int parentId = -1)
    {
        Id = id; Tier = tier; IsFriendly = isFriendly; Alert = alert; Name = name ?? ""; Rank = rank ?? ""; Role = role ?? "";
        Site = site ?? ""; Bonus = bonus ?? ""; Bio = bio ?? ""; PortraitSeed = portraitSeed; Portrait = portrait;
        IntelAge = intelAge; X = x; Z = z; Bounty = bounty; BountyClaimed = bountyClaimed; ParentId = parentId;
    }
}

internal readonly struct CommandPostTarget
{
    public readonly int Id;
    public readonly Unit Post;
    public readonly float X, Y, Z;
    public readonly string Rank, Name, Role, Site;
    public readonly int Bounty;

    public CommandPostTarget(int id, Unit post, float x, float y, float z, string rank, string name, string role, string site, int bounty)
    { Id = id; Post = post; X = x; Y = y; Z = z; Rank = rank; Name = name; Role = role; Site = site; Bounty = bounty; }
}

internal enum UrbanSiegeEventKind : byte
{ FloorHeld, StrongpointCollapsed, BreachStarted, BreachCleared, StrongpointSurrendered, CityCleared }

internal readonly struct UrbanZoneSummary
{
    public readonly string AirbaseName;
    public readonly int UrbanTier, IntactStrongpoints, InitialStrongpoints, ActiveBreaches;
    public readonly float SiegeFloor, DefenseMultiplier, ArmorMultiplier;
    public readonly bool IsHostile, IsContested;

    public UrbanZoneSummary(string airbaseName, int urbanTier, int intactStrongpoints, int initialStrongpoints,
        float siegeFloor, float defenseMultiplier, float armorMultiplier, int activeBreaches, bool isHostile, bool isContested)
    {
        AirbaseName = airbaseName; UrbanTier = urbanTier; IntactStrongpoints = intactStrongpoints;
        InitialStrongpoints = initialStrongpoints; SiegeFloor = siegeFloor; DefenseMultiplier = defenseMultiplier;
        ArmorMultiplier = armorMultiplier; ActiveBreaches = activeBreaches; IsHostile = isHostile; IsContested = isContested;
    }
}

internal readonly struct StrongpointPip
{
    public readonly GlobalPosition Position;
    public readonly bool IsFriendly, IsBreaching, IsSpotted;
    public readonly int DamageStage;

    public StrongpointPip(GlobalPosition position, bool isFriendly, int damageStage, bool isBreaching, bool isSpotted)
    {
        Position = position; IsFriendly = isFriendly; DamageStage = damageStage; IsBreaching = isBreaching; IsSpotted = isSpotted;
    }
}

internal sealed class ActiveEventStep
{
    public string Label { get; }
    public int AtSeconds { get; }
    public ActiveEventStep(string label, int atSeconds) { Label = label ?? ""; AtSeconds = atSeconds; }
}

internal sealed class ActiveEventView
{
    private static readonly IReadOnlyList<ActiveEventStep> NoSteps = Array.Empty<ActiveEventStep>();
    public string Id { get; }
    public string Title { get; }
    public string FlavorText { get; }
    public string Category { get; }
    public string IconKey { get; }
    public string Tier { get; }
    public string Target { get; }
    public bool TargetResolved { get; }
    public bool IsSuper { get; }
    public string EffectSummary { get; }
    public string TempoSummary { get; }
    public IReadOnlyList<ActiveEventStep> Steps { get; }
    public float StartedAtMissionTime { get; }
    public float EndsAtMissionTime { get; }

    public ActiveEventView(string id, string title, string flavorText, string category,
        string tier, string target, bool isSuper, string iconKey, string effectSummary,
        IReadOnlyList<ActiveEventStep> steps, float startedAtMissionTime, float endsAtMissionTime,
        bool targetResolved = true, string tempoSummary = "")
    {
        Id = id; Title = title; FlavorText = flavorText; Category = category; Tier = tier;
        Target = target; TargetResolved = targetResolved; IsSuper = isSuper; IconKey = iconKey;
        EffectSummary = effectSummary; TempoSummary = tempoSummary ?? ""; Steps = steps ?? NoSteps;
        StartedAtMissionTime = startedAtMissionTime; EndsAtMissionTime = endsAtMissionTime;
    }
}

internal readonly struct FrontlineTracePoint
{
    public readonly float X, Z;
    public FrontlineTracePoint(float x, float z) { X = x; Z = z; }
}

internal static class FrontlineTraceLimits
{
    public const int MaximumTraces = 64;
    public const int MaximumPoints = 4096 + MaximumTraces;
}

internal enum EconomyPolicy : byte { Civilian, Balanced, War }
internal enum PriorityPolicy : byte { Air, Balanced, Ground }
internal enum Doctrine : byte { None, TotalWar, Fortress, Shadow }
internal enum LineKind : byte { Idle, Aircraft, Vehicle, Construction }
internal enum NationOutcome : byte
{ Ok, Off, Locked, NotOpen, NoFunds, NoSlot, NoSite, Busy, Unknown, NotMember, NotProduced, NoSupport }
internal enum NationVerb : byte { Economy, Priority, Line, Unpin, Build, Answer, Decide }

internal struct PlantView
{
    public int Id, Row;
    public LineKind Kind;
    public bool Pinned, Raided;
    public float NextIn, Interval, Health01, X, Z;
}

internal struct StockView
{
    public string Name, Code;
    public bool Aircraft;
    public int Count, Target;
}

internal struct SupportMove
{
    public float Delta, Age;
    public string Text;
}

internal sealed class NationView
{
    public int Slots;
    public float Output = 1f, Stability = 50f, Funds, FactoryCost;
    public EconomyPolicy Economy = EconomyPolicy.Balanced;
    public PriorityPolicy Priority = PriorityPolicy.Balanced;
    public float EconomyLock, PriorityLock;
    public bool Building;
    public float BuildLeft, BuildTotal;
    public int Escalation;
    public readonly List<PlantView> Plants = new List<PlantView>(12);
    public readonly List<StockView> Stock = new List<StockView>(24);
    public float WarSupport = 40f;
    public readonly List<SupportMove> Moves = new List<SupportMove>(4);
    public Doctrine Doctrine;
    public int Rank;
    public float DoctrineAge = -1f;
    public string DoctrineBy = "";
    public byte PostureFloor, PostureCeiling = 2;
    public int JetsDelta;
    public readonly float[] Cooldown = new float[Decisions.Count], InForce = new float[Decisions.Count];
    public int Decided = -1, DecidedSerial;
    public string DecidedBy = "";
    public float DecidedAge;
    public string EnemyName = "", EnemyIntel = "";
    public Doctrine EnemyDoctrine;
    public int EnemyRank, EnemyDecided = -1, EnemyDecidedSerial;
    public float EnemyWarSupport = 40f, EnemyDecidedAge, EnemyDecidedLeft;
    public int CabinetSerial, CabinetId = -1, CabinetStaff, CabinetChosen = -1;
    public string CabinetPlace = "", CabinetChosenBy = "";
    public float CabinetLeft;
}

internal static class NationWords
{
    public static string EconomyWord(EconomyPolicy p) =>
        p == EconomyPolicy.War ? "WAR ECONOMY" : p == EconomyPolicy.Civilian ? "CIVILIAN ECONOMY" : "BALANCED ECONOMY";

    public static string PriorityWord(PriorityPolicy p) =>
        p == PriorityPolicy.Air ? "AIR FIRST" : p == PriorityPolicy.Ground ? "GROUND FIRST" : "BALANCED";

    public static string Outcome(NationOutcome o) => o switch
    {
        NationOutcome.Off => "NATION OFF",
        NationOutcome.Locked => "LOCKED",
        NationOutcome.NotOpen => "NOT OPEN YET",
        NationOutcome.NoFunds => "NO FUNDS",
        NationOutcome.NoSlot => "NO FREE SLOT",
        NationOutcome.NoSite => "NO GROUND FOR IT",
        NationOutcome.Busy => "BUSY",
        NationOutcome.Unknown => "UNKNOWN",
        NationOutcome.NotMember => "NOT YOUR FACTION",
        NationOutcome.NotProduced => "NOT PRODUCED",
        NationOutcome.NoSupport => "NOT ENOUGH WAR SUPPORT",
        _ => ""
    };
}

internal enum DecisionId : byte
{
    WarBonds, SurgeProduction,
    GeneralOffensive, AirSurge, StrategicStrike,
    HoldTheLine, Shield, Counterattack,
    Sabotage, Propaganda, Defector,
}

internal static class Decisions
{
    public const int Count = 11, PerSide = 5;
    public const float CooldownSeconds = 600f;

    private static readonly string[] Names =
    {
        "WAR BONDS", "SURGE PRODUCTION",
        "GENERAL OFFENSIVE", "AIR SURGE", "STRATEGIC STRIKE",
        "HOLD THE LINE", "SHIELD", "COUNTERATTACK",
        "SABOTAGE", "PROPAGANDA", "DEFECTOR",
    };

    private static readonly string[] Effects =
    {
        "+3 000 FUNDS", "PLANTS +50 % FOR 10 MIN",
        "STAFF BOLD 10 MIN · FREE WAVE · TAKEN: +15 BACK", "+4 AI JETS FOR 10 MIN", "+1 NUCLEAR WARHEAD",
        "STRONGPOINTS AT THE MOST THREATENED BASE", "THEIR ASSAULTS NEED x1.5 FOR 10 MIN", "STAFF OFFENSIVE AND A FREE WAVE ON THE LAST BASE LOST",
        "ONE ENEMY PLANT STOPS 5 MIN · DESTROY IT: +5", "ENEMY WAR SUPPORT -20", "THEIR MAIN EFFORT SHOWN · THEIR AI SKILL -10 % 10 MIN",
    };

    private static readonly byte[] Costs = { 15, 20, 30, 25, 60, 20, 25, 30, 20, 25, 40 };
    private static readonly short[] Durations = { 0, 600, 600, 600, 0, 0, 600, 0, 300, 0, 600 };

    public static bool Valid(int id) => id >= 0 && id < Count;
    public static string Name(int id) => Valid(id) ? Names[id] : "";
    public static string Effect(int id) => Valid(id) ? Effects[id] : "";
    public static int Cost(int id) => Valid(id) ? Costs[id] : 0;
    public static float Lasts(int id) => Valid(id) ? Durations[id] : 0f;
    public static Doctrine DoctrineOf(int id) => !Valid(id) || id < 2 ? Doctrine.None : (Doctrine)(1 + (id - 2) / 3);
    public static int Rank(int id) => !Valid(id) || id < 2 ? 0 : 1 + (id - 2) % 3;
    public static int Of(Doctrine doctrine, int rank) => doctrine == Doctrine.None || rank < 1 || rank > 3 ? -1 : 2 + ((int)doctrine - 1) * 3 + rank - 1;

    public static int Shown(Doctrine doctrine, int[] into)
    {
        int n = 0;
        for (int rank = 1; rank <= 3 && doctrine != Doctrine.None; rank++) into[n++] = Of(doctrine, rank);
        into[n++] = (int)DecisionId.WarBonds;
        into[n++] = (int)DecisionId.SurgeProduction;
        return n;
    }
}

internal static class Doctrines
{
    private static readonly string[] Names = { "NO DOCTRINE", "TOTAL WAR", "FORTRESS", "SHADOW WAR" };
    private static readonly string[] Art = { "", "doctrine_total_war", "doctrine_fortress", "doctrine_shadow_war" };
    public static string Name(Doctrine d) => (int)d < Names.Length ? Names[(int)d] : "";
    public static string ArtKey(Doctrine d) => (int)d < Art.Length ? Art[(int)d] : "";
}

internal static class PoliticsWire
{
    public static event Action<string> Posted;

    public static void Post(string headline)
    {
        if (string.IsNullOrEmpty(headline)) return;
        try { Posted?.Invoke(headline); }
        catch (Exception ex) { ModLog.WarnOnce("PoliticsWire.Post", ex); }
    }

    internal static void Clear() => Posted = null;
}

internal static class TheaterState
{
    internal interface IWarView
    {
        bool Available { get; }
        TheaterViewState State { get; }
        TheaterWarSnapshot Snapshot { get; }
        bool HasSnapshot { get; }
        float SnapshotAgeSeconds { get; }
        float SecondsSincePublished { get; }
        bool IsFresh { get; }
        bool CommandPending { get; }
        TheaterCommandResult LastCommand { get; }
        bool CanCommand { get; }
        IReadOnlyList<TheaterProposalView> Proposals { get; }
        TheaterOperationView ActiveOperation { get; }
        void Refresh();
        bool RequestPick(int proposalId, int revision);
        bool RequestCancel(int operationId, int revision);
        bool RequestPosture(TheaterWarPosture posture);
    }

    internal interface IHighCommandHandler
    {
        bool Available { get; }
        string Status { get; }
        float AgeSeconds { get; }
        IReadOnlyList<CommanderView> Commanders { get; }
        IReadOnlyList<CommanderLogLine> Log { get; }
        bool TryPickStrikePost(FactionHQ attacker, float nearX, float nearZ, float maxMetres, Predicate<int> skip, out CommandPostTarget target);
    }

    internal interface IUrbanSiegeHandler
    {
        bool TryGetZoneAt(GlobalPosition point, FactionHQ viewer, out UrbanZoneSummary summary);
        bool TryGetApproachStatus(out UrbanZoneSummary summary);
        void CopyVisibleStrongpoints(FactionHQ viewer, List<StrongpointPip> buffer);
        event Action<UrbanSiegeEventKind, string, int> OnSiegeEvent;
    }

    internal interface IActiveEventsHandler
    {
        event Action<ActiveEventView> EventStarted;
        bool Available { get; }
        ActiveEventView Current { get; }
        float SupportCostMultiplierFor(ulong playerId);
        float SupportCooldownMultiplierFor(ulong playerId);
        bool AffectsFaction(string factionName);
        string PriceSummaryForFaction(string factionName);
    }

    internal interface ITerritoryHandler
    {
        TacticalSectorGrid Read(FactionHQ hq);
        bool TryNearestEdge(int factionId, float playerX, float playerZ, out float x, out float z);
        bool TryGetHoldStrength(int factionId, float x, float z, out float hold);
        int CopyFrontlineTraces(int factionId, FrontlineTracePoint[] points, int[] lengths, float[] pressure);
    }

    internal interface IAirAssaultHandler
    {
        bool ObservationAvailable { get; }
        event Action<int, float, float, int> Landed;
        bool TryRooftop(float x, float z, out int shellId, out float roofX, out float roofZ);
        bool IsRooftopAvailable(int shellId);
        bool CanRequestExfil { get; }
        void RequestExfil();
    }

    internal interface INationHandler
    {
        bool Active { get; }
        NationView Local { get; }
        NationOutcome Request(NationVerb verb, int a = 0, int b = 0);
        NationOutcome LastOutcome { get; }
        float LastOutcomeAt { get; }
    }

    public delegate bool CensusMeasureHandler(FactionHQ hq, out TheaterCensus census);
    public delegate bool CensusLatestHandler(out TheaterCensus census, out float appliedAtUnscaled);
    public delegate bool MoraleValueHandler(int factionId, out float morale);
    public delegate bool ShownMoraleHandler(int factionId, out float morale, out float contractMultiplier);
    public delegate bool MainEffortHandler(string factionName, out string objectiveLabel);
    public delegate bool FortifyRequesterHandler(Airbase airbase, FactionHQ owner, Player requester, int shells);
    public delegate bool FortifyAiHandler(Airbase airbase, FactionHQ owner, int shells);

    private static IWarView warView;
    private static IHighCommandHandler highCommand;
    private static IUrbanSiegeHandler urbanSiege;
    private static IActiveEventsHandler activeEvents;
    private static ITerritoryHandler territory;
    private static IAirAssaultHandler airAssault;
    private static INationHandler nation;

    private static CensusMeasureHandler censusMeasure;
    private static CensusLatestHandler censusLatest;
    private static MoraleValueHandler contractMultiplierReader;
    private static MoraleValueHandler moraleReader;
    private static ShownMoraleHandler shownMoraleReader;
    private static Action<int, float> awardMorale;
    private static MainEffortHandler mainEffortReader;
    private static Func<bool> baseUnderAttackReader;
    private static FortifyRequesterHandler fortifyPlayer;
    private static FortifyAiHandler fortifyAi;

    public static IWarView War => warView;
    public static TheaterWarSnapshot Snapshot => warView?.Snapshot;
    public static bool WarAvailable => warView != null && warView.Available;
    public static void BindWar(IWarView impl) => warView = impl;

    public static bool TryMeasureCensus(FactionHQ hq, out TheaterCensus census)
    {
        if (censusMeasure != null) return censusMeasure(hq, out census);
        census = TheaterCensus.Unmeasured;
        return false;
    }

    public static bool TryGetLatestCensus(out TheaterCensus census, out float appliedAtUnscaled)
    {
        if (censusLatest != null) return censusLatest(out census, out appliedAtUnscaled);
        census = TheaterCensus.Unmeasured;
        appliedAtUnscaled = 0f;
        return false;
    }

    public static void BindCensus(CensusMeasureHandler measure, CensusLatestHandler latest)
    {
        censusMeasure = measure;
        censusLatest = latest;
    }

    public static bool TryGetContractMultiplier(int factionId, out float multiplier)
    {
        if (contractMultiplierReader != null) return contractMultiplierReader(factionId, out multiplier);
        multiplier = 1f;
        return false;
    }

    public static bool TryGetMorale(int factionId, out float morale)
    {
        if (moraleReader != null) return moraleReader(factionId, out morale);
        morale = 0f;
        return false;
    }

    public static bool TryGetShownMorale(int factionId, out float morale, out float contractMultiplier)
    {
        if (shownMoraleReader != null) return shownMoraleReader(factionId, out morale, out contractMultiplier);
        morale = 0f;
        contractMultiplier = 1f;
        return false;
    }

    public static void AwardMorale(int factionId, float delta) => awardMorale?.Invoke(factionId, delta);

    public static void BindMorale(
        MoraleValueHandler contractMultiplier,
        MoraleValueHandler morale,
        ShownMoraleHandler shownMorale,
        Action<int, float> award)
    {
        contractMultiplierReader = contractMultiplier;
        moraleReader = morale;
        shownMoraleReader = shownMorale;
        awardMorale = award;
    }

    public static bool TryGetMainEffort(string factionName, out string objectiveLabel)
    {
        if (mainEffortReader != null) return mainEffortReader(factionName, out objectiveLabel);
        objectiveLabel = null;
        return false;
    }

    public static void BindMainEffort(MainEffortHandler handler) => mainEffortReader = handler;

    public static TacticalSectorGrid TerritoryRead(FactionHQ hq) => territory?.Read(hq);

    public static bool TryNearestFrontlineEdge(int factionId, float playerX, float playerZ, out float x, out float z)
    {
        if (territory != null) return territory.TryNearestEdge(factionId, playerX, playerZ, out x, out z);
        x = z = 0f;
        return false;
    }

    public static bool TryGetHoldStrength(int factionId, float x, float z, out float hold)
    {
        if (territory != null) return territory.TryGetHoldStrength(factionId, x, z, out hold);
        hold = 0f;
        return false;
    }

    public static int CopyFrontlineTraces(int factionId, FrontlineTracePoint[] points, int[] lengths, float[] pressure) =>
        territory != null ? territory.CopyFrontlineTraces(factionId, points, lengths, pressure) : 0;

    public static void BindTerritory(ITerritoryHandler handler) => territory = handler;

    public static bool TryFortify(Airbase airbase, FactionHQ owner, Player requester, int shells) =>
        fortifyPlayer != null && fortifyPlayer(airbase, owner, requester, shells);

    public static bool TryFortifyFor(Airbase airbase, FactionHQ owner, int shells) =>
        fortifyAi != null && fortifyAi(airbase, owner, shells);

    public static void BindFortification(FortifyRequesterHandler player, FortifyAiHandler ai)
    {
        fortifyPlayer = player;
        fortifyAi = ai;
    }

    public static bool IsBaseUnderAttack => baseUnderAttackReader != null && baseUnderAttackReader();
    public static void BindBaseDefenseAlarm(Func<bool> reader) => baseUnderAttackReader = reader;

    public static IHighCommandHandler HighCommand => highCommand;
    public static bool TryGetHighCommand(out IHighCommandHandler handler) { handler = highCommand; return handler != null; }
    public static void BindHighCommand(IHighCommandHandler handler) => highCommand = handler;

    public static IUrbanSiegeHandler UrbanSiege => urbanSiege;
    public static bool TryGetUrbanSiege(out IUrbanSiegeHandler handler) { handler = urbanSiege; return handler != null; }
    public static void BindUrbanSiege(IUrbanSiegeHandler handler) => urbanSiege = handler;

    public static IActiveEventsHandler ActiveEvents => activeEvents;
    public static bool TryGetActiveEvents(out IActiveEventsHandler handler) { handler = activeEvents; return handler != null; }
    public static void BindActiveEvents(IActiveEventsHandler handler) => activeEvents = handler;

    internal static class AirAssault
    {
        public static bool ObservationAvailable => airAssault != null && airAssault.ObservationAvailable;
        public static bool CanRequestExfil => airAssault != null && airAssault.CanRequestExfil;
        public static void RequestExfil() => airAssault?.RequestExfil();

        public static bool TryRooftop(float x, float z, out int shellId, out float roofX, out float roofZ)
        {
            if (airAssault != null) return airAssault.TryRooftop(x, z, out shellId, out roofX, out roofZ);
            shellId = 0;
            roofX = roofZ = 0f;
            return false;
        }

        public static bool IsRooftopAvailable(int shellId) => airAssault != null && airAssault.IsRooftopAvailable(shellId);
        public static IAirAssaultHandler Events => airAssault;
        public static void Bind(IAirAssaultHandler handler) => airAssault = handler;
    }

    public static bool NationActive => nation != null && nation.Active;
    public static NationView LocalNation => nation?.Local;
    public static NationOutcome LastNationOutcome => nation != null ? nation.LastOutcome : NationOutcome.Off;
    public static float LastNationOutcomeAt => nation != null ? nation.LastOutcomeAt : 0f;

    public static bool TryGetNationView(out NationView view)
    {
        view = nation != null && nation.Active ? nation.Local : null;
        return view != null;
    }

    public static NationOutcome IssueNationDecision(int decisionId) => RequestNation(NationVerb.Decide, decisionId);
    public static NationOutcome SetNationEconomy(EconomyPolicy policy) => RequestNation(NationVerb.Economy, (int)policy);
    public static NationOutcome SetNationPriority(PriorityPolicy policy) => RequestNation(NationVerb.Priority, (int)policy);
    public static NationOutcome RequestNation(NationVerb verb, int a = 0, int b = 0) =>
        nation != null ? nation.Request(verb, a, b) : NationOutcome.Off;

    public static void BindNation(INationHandler handler) => nation = handler;

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        warView = null;
        highCommand = null;
        urbanSiege = null;
        activeEvents = null;
        territory = null;
        airAssault = null;
        nation = null;
        censusMeasure = null;
        censusLatest = null;
        contractMultiplierReader = null;
        moraleReader = null;
        shownMoraleReader = null;
        awardMorale = null;
        mainEffortReader = null;
        baseUnderAttackReader = null;
        fortifyPlayer = null;
        fortifyAi = null;
        PoliticsWire.Clear();
    }
}
