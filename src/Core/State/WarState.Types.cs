using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal enum WarZoneKind : byte
{
    Airbase = 0,
    Town = 1,
    Factory = 2,
    Port = 3,
    OpsSite = 4,
}

/// <summary>What a side has to do at a town.</summary>
internal enum WarObjectiveTask : byte
{
    None = 0,
    /// <summary>Ours, and the enemy can get at it.</summary>
    Hold = 1,
    /// <summary>Not ours, and we can get at it.</summary>
    Seize = 2,
}

internal enum WarAggressiveness : byte
{
    Careful = 0,
    Balanced = 1,
    Rush = 2,
}

internal enum WarOffensivePhase : byte
{
    BuildUp = 0,
    Attack = 1,
    Exhausted = 2,
    Cooldown = 3,
}

/// <summary>Why an operation has not crossed its start line yet, or stands still in its attack.</summary>
internal enum WarAttackWait : byte
{
    None = 0,
    Assembling = 1,
    Odds = 2,
    Readiness = 3,
    Supply = 4,
    CommanderLost = 6,
}

internal enum WarEffectTargetKind : byte
{
    Side = 0,
    Zone = 1,
    Link = 2,
    /// <summary>Target id = <see cref="WarObjectiveKey"/>.</summary>
    Objective = 3,
    Group = 4,
    Unit = 5,
    AirPackage = 6,
}

internal enum WarEffectOp : byte
{
    Multiply = 0,
    Add = 1,
    Freeze = 2,
}

internal enum WarDoctrine : byte
{
    None = 0,
    TotalWar = 1,
    Fortress = 2,
    ShadowWar = 3,
}

internal enum WarCommanderTrait : byte
{
    None = 0,
    Spearhead = 1,
    Engineer = 2,
    Signal = 3,
    Quartermaster = 4,
}

internal enum WarContractKind : byte
{
    Sead = 0,
    ConvoyEscort = 1,
    ConvoyInterdict = 2,
    StrikeHq = 3,
    HuntOps = 4,
    InterceptAsatSof = 5,
    Cas = 6,
    SiegeSupport = 7,
    VipStrike = 8,
}

internal enum WarGroupTemplate : byte
{
    Armor = 0,
    Mechanized = 1,
    AirDefense = 2,
    FireSupport = 3,
    AssaultRecon = 4,
    Logistics = 5,
}

// The numbers are in saves. 1 was the fallback line of the old fronts and reads as Objective.
internal enum WarGroupMission : byte
{
    /// <summary>Holds or takes the town in TargetZoneId.</summary>
    Objective = 0,
    Garrison = 2,
    Reserve = 3,
}

internal enum WarGroupStance : byte
{
    Balanced = 0,
    Aggressive = 1,
    Defensive = 2,
    HoldFire = 3,
}

/// <summary>What a battle group is doing right now, as opposed to its ordered mission.</summary>
internal enum WarGroupActivity : byte
{
    Hold = 0,
    March = 1,
    Deploy = 2,
    Fight = 3,
    Assault = 4,
    Withdraw = 5,
}

internal enum WarAirPackageKind : byte
{
    CapSweep = 0,
    CasStrike = 1,
    Sead = 2,
    EscortedStrike = 3,
    HeloAttack = 4,
    HeloGunshipEscort = 5,
    HeloAirAssault = 6,
}

internal enum WarAirPhase : byte
{
    Launching = 0,
    Ingress = 1,
    OnStation = 2,
    Engaging = 3,
    Rejoining = 4,
    Rtb = 5,
}

internal enum WarAirPriority : byte
{
    Balanced = 0,
    AirSuperiority = 1,
    CloseAirSupport = 2,
    Sead = 3,
    AirAssault = 4,
}

internal enum WarFormationSize : byte
{
    Pair2 = 2,
    Flight4 = 4,
    Package6 = 6,
}

internal enum WarEconomyPreset : byte
{
    Balanced = 0,
    ArmorSurge = 1,
    AirBlitz = 2,
    Fortress = 3,
}

internal enum WarGeneralAttachmentKind : byte
{
    Unassigned = 0,
    Objective = 1,
    Factory = 2,
    City = 3,
    TheaterHq = 4,
}

internal enum WarGeneralStatus : byte
{
    Ready = 0,
    InTransitRoad = 1,
    InTransitAir = 2,
    Kia = 3,
}

internal enum WarContractStatus : byte
{
    Offered = 0,
    Active = 1,
    Completed = 2,
}

internal readonly struct WarPoint
{
    public readonly float X;
    public readonly float Z;

    public WarPoint(float x, float z)
    {
        X = x;
        Z = z;
    }
}

internal readonly struct WarZoneView
{
    public readonly int Id;
    public readonly string Name;
    public readonly WarZoneKind Kind;
    public readonly float X;
    public readonly float Z;
    public readonly float RadiusM;
    public readonly byte Owner;
    public readonly byte CandidateOwner;
    public readonly float Strength;
    public readonly float Supply;
    public readonly float CaptureHoldSeconds;

    public WarZoneView(
        int id,
        string name,
        WarZoneKind kind,
        float x,
        float z,
        float radiusM,
        byte owner,
        byte candidateOwner,
        float strength,
        float supply,
        float captureHoldSeconds)
    {
        Id = id;
        Name = name ?? string.Empty;
        Kind = kind;
        X = x;
        Z = z;
        RadiusM = radiusM;
        Owner = owner;
        CandidateOwner = candidateOwner;
        Strength = strength;
        Supply = supply;
        CaptureHoldSeconds = captureHoldSeconds;
    }
}

internal readonly struct WarLinkView
{
    public readonly int Id;
    public readonly int ZoneA;
    public readonly int ZoneB;
    public readonly float LengthM;
    public readonly float SupplyFlow;
    public readonly bool IsSeaOrAirFallback;
    public readonly bool IsContested;
    public readonly WarPoint[] RoadPath;
    public readonly float EntrenchProgress;
    /// <summary>Contested land roads only: where each end's owner stands to hold it.</summary>
    public readonly WarPoint HoldA, HoldB;

    public WarLinkView(
        int id,
        int zoneA,
        int zoneB,
        float lengthM,
        float supplyFlow,
        bool isSeaOrAirFallback,
        bool isContested,
        WarPoint[] roadPath,
        float entrenchProgress = 0f,
        WarPoint holdA = default,
        WarPoint holdB = default)
    {
        Id = id;
        ZoneA = zoneA;
        ZoneB = zoneB;
        LengthM = lengthM;
        SupplyFlow = supplyFlow;
        IsSeaOrAirFallback = isSeaOrAirFallback;
        IsContested = isContested;
        RoadPath = roadPath ?? Array.Empty<WarPoint>();
        EntrenchProgress = entrenchProgress;
        HoldA = holdA;
        HoldB = holdB;
    }
}

/// <summary>One side's business with one town. The place is the town's; side and town name it for the whole war.</summary>
internal readonly struct WarObjectiveView
{
    public readonly int ZoneId;
    public readonly byte Side;
    public readonly WarObjectiveTask Task;
    public readonly WarDirective Directive;
    public readonly WarAggressiveness Aggressiveness;
    public readonly string PlanSentence;
    public readonly int GroupCount;
    public readonly int UnitCount;
    public readonly int GeneralId;
    public readonly string CommanderName;
    public readonly WarCommanderTrait CommanderTrait;
    public readonly float FrozenUntilGameTime;
    public readonly float Entrench01;
    /// <summary>Strength on the way to or at the town, and what we know of the enemy's there.</summary>
    public readonly float OwnPower, EnemyPower;
    /// <summary>Known enemy strength can fall on our town, or it is changing hands.</summary>
    public readonly bool Pressed;

    public bool Exists => ZoneId > 0;

    public WarObjectiveView(
        int zoneId,
        byte side,
        WarObjectiveTask task,
        WarDirective directive = default,
        WarAggressiveness aggressiveness = WarAggressiveness.Balanced,
        string planSentence = "",
        int groupCount = 0,
        int unitCount = 0,
        int generalId = 0,
        string commanderName = "",
        WarCommanderTrait commanderTrait = WarCommanderTrait.None,
        float frozenUntilGameTime = 0f,
        float entrench01 = 0f,
        float ownPower = 0f,
        float enemyPower = 0f,
        bool pressed = false)
    {
        ZoneId = zoneId;
        Side = side;
        Task = task;
        Directive = directive;
        Aggressiveness = aggressiveness;
        PlanSentence = planSentence ?? string.Empty;
        GroupCount = groupCount;
        UnitCount = unitCount;
        GeneralId = generalId;
        CommanderName = commanderName ?? string.Empty;
        CommanderTrait = commanderTrait;
        FrozenUntilGameTime = frozenUntilGameTime;
        Entrench01 = entrench01;
        OwnPower = ownPower;
        EnemyPower = enemyPower;
        Pressed = pressed;
    }
}

/// <summary>Side and town in one number, for effects that hang on an objective.</summary>
internal static class WarObjectiveKey
{
    public static int Of(byte side, int zoneId) => zoneId * 16 + side;
    public static int Zone(int key) => key / 16;
    public static byte Side(int key) => (byte)(key % 16);
}

internal readonly struct WarGroupView
{
    public readonly int Id;
    public readonly byte Side;
    public readonly string Name;
    public readonly WarGroupTemplate Template;
    public readonly int TargetZoneId;
    public readonly WarGroupMission Mission;
    public readonly WarGroupStance Stance;
    public readonly float Readiness;
    public readonly int AliveCount;
    public readonly int MaxCount;
    public readonly float X;
    public readonly float Z;
    public readonly float HeadingDeg;
    public readonly int LeaderUnitId;
    public readonly bool IsAutoAdopted;
    public readonly bool IsSettledHold;
    public readonly byte SpottedByMask;
    public readonly int[] UnitIds;

    // Own side only: hostile groups always read as holding with no destination.
    public readonly WarGroupActivity Activity;
    public readonly float DestX;
    public readonly float DestZ;
    public bool HasDestination => DestX != 0f || DestZ != 0f;

    public bool IsSpottedBy(byte viewerSide)
    {
        if (viewerSide == 0 || viewerSide == Side) return true;
        return viewerSide <= 8 && (SpottedByMask & (1 << (viewerSide - 1))) != 0;
    }

    public WarGroupView(
        int id,
        byte side,
        string name,
        WarGroupTemplate template,
        int targetZoneId,
        WarGroupMission mission,
        WarGroupStance stance,
        float readiness,
        int aliveCount,
        int maxCount,
        float x,
        float z,
        float headingDeg = 0f,
        int leaderUnitId = 0,
        bool isAutoAdopted = false,
        bool isSettledHold = false,
        byte spottedByMask = 0,
        int[] unitIds = null,
        WarGroupActivity activity = WarGroupActivity.Hold,
        float destX = 0f,
        float destZ = 0f)
    {
        Id = id;
        Side = side;
        Name = name ?? string.Empty;
        Template = template;
        TargetZoneId = targetZoneId;
        Mission = mission;
        Stance = stance;
        Readiness = readiness;
        AliveCount = aliveCount;
        MaxCount = maxCount;
        X = x;
        Z = z;
        HeadingDeg = headingDeg;
        LeaderUnitId = leaderUnitId;
        IsAutoAdopted = isAutoAdopted;
        IsSettledHold = isSettledHold;
        SpottedByMask = spottedByMask;
        UnitIds = unitIds ?? Array.Empty<int>();
        Activity = activity;
        DestX = destX;
        DestZ = destZ;
    }
}

internal readonly struct WarGroupTemplateStatusView
{
    public readonly WarGroupTemplate Template;
    public readonly string Label;
    public readonly string ShortTag;
    public readonly bool CanDeployFromStock;
    public readonly float EmergencyCost;
    public readonly string CompositionSummary;
    public readonly string MissingSummary;
    public readonly int UnitCount;

    public WarGroupTemplateStatusView(
        WarGroupTemplate template,
        string label,
        string shortTag,
        bool canDeployFromStock,
        float emergencyCost,
        string compositionSummary,
        string missingSummary,
        int unitCount)
    {
        Template = template;
        Label = label ?? string.Empty;
        ShortTag = shortTag ?? string.Empty;
        CanDeployFromStock = canDeployFromStock;
        EmergencyCost = emergencyCost;
        CompositionSummary = compositionSummary ?? string.Empty;
        MissingSummary = missingSummary ?? string.Empty;
        UnitCount = unitCount;
    }
}

internal readonly struct WarAirPackageView
{
    public readonly int Id;
    public readonly byte Side;
    public readonly string Callsign;
    public readonly WarAirPackageKind Kind;
    public readonly WarAirPhase Phase;
    public readonly string FormationId;
    public readonly bool IsRotary;
    public readonly int TargetZoneId;
    public readonly int BaseZoneId;
    public readonly int AliveCount;
    public readonly int PlannedCount;
    public readonly float X;
    public readonly float Z;
    public readonly float HeadingDeg;
    public readonly float TargetX;
    public readonly float TargetZ;
    public readonly int LeaderUnitId;
    public readonly bool PlayerOrdered;
    public readonly byte SpottedByMask;

    public bool IsSpottedBy(byte viewerSide)
    {
        if (viewerSide == 0 || viewerSide == Side) return true;
        return viewerSide <= 8 && (SpottedByMask & (1 << (viewerSide - 1))) != 0;
    }

    public WarAirPackageView(
        int id,
        byte side,
        string callsign,
        WarAirPackageKind kind,
        WarAirPhase phase,
        string formationId,
        bool isRotary,
        int targetZoneId,
        int baseZoneId,
        int aliveCount,
        int plannedCount,
        float x,
        float z,
        float headingDeg = 0f,
        float targetX = 0f,
        float targetZ = 0f,
        int leaderUnitId = 0,
        bool playerOrdered = false,
        byte spottedByMask = 0)
    {
        Id = id;
        Side = side;
        Callsign = callsign ?? string.Empty;
        Kind = kind;
        Phase = phase;
        FormationId = formationId ?? string.Empty;
        IsRotary = isRotary;
        TargetZoneId = targetZoneId;
        BaseZoneId = baseZoneId;
        AliveCount = aliveCount;
        PlannedCount = plannedCount;
        X = x;
        Z = z;
        HeadingDeg = headingDeg;
        TargetX = targetX;
        TargetZ = targetZ;
        LeaderUnitId = leaderUnitId;
        PlayerOrdered = playerOrdered;
        SpottedByMask = spottedByMask;
    }
}

internal readonly struct WarAirDoctrineView
{
    public readonly byte Side;
    public readonly WarAirPriority Priority;
    public readonly WarFormationSize FormationSize;
    public readonly int ActivePackages;
    public readonly int ActiveAircraft;
    public readonly int MaxAircraft;
    public readonly int ReadyAirframesFixed;
    public readonly int ReadyAirframesRotary;

    public WarAirDoctrineView(
        byte side,
        WarAirPriority priority,
        WarFormationSize formationSize,
        int activePackages = 0,
        int activeAircraft = 0,
        int maxAircraft = 16,
        int readyAirframesFixed = 0,
        int readyAirframesRotary = 0)
    {
        Side = side;
        Priority = priority;
        FormationSize = formationSize;
        ActivePackages = activePackages;
        ActiveAircraft = activeAircraft;
        MaxAircraft = maxAircraft;
        ReadyAirframesFixed = readyAirframesFixed;
        ReadyAirframesRotary = readyAirframesRotary;
    }
}

internal readonly struct WarStockpileUnitView
{
    public readonly string JsonKey;
    public readonly string Code;
    public readonly string Name;
    public readonly WarProductionCategory Category;
    public readonly bool IsAircraft;
    public readonly int Stock;
    public readonly int DeficitCount;
    public readonly float CycleSeconds;
    public readonly float EmergencyCost;

    public WarStockpileUnitView(
        string jsonKey,
        string code,
        string name,
        WarProductionCategory category,
        bool isAircraft,
        int stock,
        int deficitCount,
        float cycleSeconds,
        float emergencyCost)
    {
        JsonKey = jsonKey ?? string.Empty;
        Code = code ?? string.Empty;
        Name = name ?? string.Empty;
        Category = category;
        IsAircraft = isAircraft;
        Stock = stock;
        DeficitCount = deficitCount;
        CycleSeconds = cycleSeconds;
        EmergencyCost = emergencyCost;
    }
}

internal readonly struct WarGeneralView
{
    public readonly int Id;
    public readonly byte Side;
    public readonly string Name;
    public readonly string RankTitle;
    public readonly WarCommanderTrait Trait;
    public readonly string BonusSummary;
    public readonly WarGeneralAttachmentKind AttachmentKind;
    public readonly int AttachmentTargetId;
    public readonly WarGeneralStatus Status;
    public readonly float X;
    public readonly float Z;
    public readonly float TransitEtaS;
    public readonly int PhysicalUnitId;
    public readonly bool SpottedByEnemy;

    public bool IsAlive => Status != WarGeneralStatus.Kia;
    public bool IsInTransit => Status == WarGeneralStatus.InTransitRoad || Status == WarGeneralStatus.InTransitAir;

    public WarGeneralView(
        int id,
        byte side,
        string name,
        string rankTitle,
        WarCommanderTrait trait,
        string bonusSummary,
        WarGeneralAttachmentKind attachmentKind,
        int attachmentTargetId,
        WarGeneralStatus status,
        float x,
        float z,
        float transitEtaS = 0f,
        int physicalUnitId = 0,
        bool spottedByEnemy = false)
    {
        Id = id;
        Side = side;
        Name = name ?? string.Empty;
        RankTitle = rankTitle ?? string.Empty;
        Trait = trait;
        BonusSummary = bonusSummary ?? string.Empty;
        AttachmentKind = attachmentKind;
        AttachmentTargetId = attachmentTargetId;
        Status = status;
        X = x;
        Z = z;
        TransitEtaS = transitEtaS;
        PhysicalUnitId = physicalUnitId;
        SpottedByEnemy = spottedByEnemy;
    }
}

internal readonly struct WarReconZoneView
{
    public readonly int ZoneId;
    public readonly int EstimatedUnitsMin;
    public readonly int EstimatedUnitsMax;
    public readonly float LastObservedGameTime;
    public readonly float Confidence01;
    public readonly byte TrenchStage;
    public readonly byte UrbanTier;
    public readonly int IntactNests;
    public readonly int InitialNests;

    public WarReconZoneView(
        int zoneId,
        int estimatedUnitsMin,
        int estimatedUnitsMax,
        float lastObservedGameTime,
        float confidence01,
        byte trenchStage = 0,
        byte urbanTier = 0,
        int intactNests = 0,
        int initialNests = 0)
    {
        ZoneId = zoneId;
        EstimatedUnitsMin = estimatedUnitsMin;
        EstimatedUnitsMax = estimatedUnitsMax;
        LastObservedGameTime = lastObservedGameTime;
        Confidence01 = confidence01;
        TrenchStage = trenchStage;
        UrbanTier = urbanTier;
        IntactNests = intactNests;
        InitialNests = initialNests;
    }
}

internal readonly struct WarSpottedGeneralView
{
    public readonly int GeneralId;
    public readonly byte Side;
    public readonly string Name;
    public readonly float X;
    public readonly float Z;
    public readonly float LastSeenGameTime;
    public readonly bool InTransit;

    public WarSpottedGeneralView(
        int generalId,
        byte side,
        string name,
        float x,
        float z,
        float lastSeenGameTime,
        bool inTransit)
    {
        GeneralId = generalId;
        Side = side;
        Name = name ?? string.Empty;
        X = x;
        Z = z;
        LastSeenGameTime = lastSeenGameTime;
        InTransit = inTransit;
    }
}

internal readonly struct WarTheaterAssetsIntelView
{
    public readonly int NavalPatrols;
    public readonly int NavalScreens;
    public readonly int FriendlyAirSorties;
    public readonly int EnemyAirSpotted;
    public readonly int ActiveTrenchLines;
    public readonly int ActiveUrbanSieges;

    public WarTheaterAssetsIntelView(
        int navalPatrols,
        int navalScreens,
        int friendlyAirSorties,
        int enemyAirSpotted,
        int activeTrenchLines,
        int activeUrbanSieges)
    {
        NavalPatrols = navalPatrols;
        NavalScreens = navalScreens;
        FriendlyAirSorties = friendlyAirSorties;
        EnemyAirSpotted = enemyAirSpotted;
        ActiveTrenchLines = activeTrenchLines;
        ActiveUrbanSieges = activeUrbanSieges;
    }
}

internal readonly struct WarIntelFowView
{
    public static readonly WarIntelFowView Empty = new WarIntelFowView(
        0,
        Array.Empty<WarReconZoneView>(),
        Array.Empty<WarSpottedGeneralView>(),
        default);

    public readonly byte ViewerSide;
    public readonly WarReconZoneView[] ReconZones;
    public readonly WarSpottedGeneralView[] SpottedGenerals;
    public readonly WarTheaterAssetsIntelView AssetsIntel;

    public WarIntelFowView(
        byte viewerSide,
        WarReconZoneView[] reconZones,
        WarSpottedGeneralView[] spottedGenerals,
        WarTheaterAssetsIntelView assetsIntel)
    {
        ViewerSide = viewerSide;
        ReconZones = reconZones ?? Array.Empty<WarReconZoneView>();
        SpottedGenerals = spottedGenerals ?? Array.Empty<WarSpottedGeneralView>();
        AssetsIntel = assetsIntel;
    }
}

internal readonly struct WarOffensiveView
{
    public readonly int Id;
    public readonly byte Side;
    public readonly WarOffensivePhase Phase;
    public readonly float Progress;
    public readonly float BuildUpRemainingS;
    public readonly bool IsAirAssault;
    /// <summary>The towns on the way; the last one is what the attack is for.</summary>
    public readonly int[] PathZoneIds;
    public int GoalZoneId => PathZoneIds != null && PathZoneIds.Length > 0 ? PathZoneIds[PathZoneIds.Length - 1] : 0;
    public readonly WarAttackWait Wait;
    /// <summary>Share of the committed strength that stands at its start line, 0-1.</summary>
    public readonly float Assembled;

    public WarOffensiveView(
        int id,
        byte side,
        WarOffensivePhase phase,
        float progress,
        float buildUpRemainingS,
        bool isAirAssault,
        int[] pathZoneIds,
        WarAttackWait wait = WarAttackWait.None,
        float assembled = 0f)
    {
        Id = id;
        Side = side;
        Phase = phase;
        Progress = progress;
        BuildUpRemainingS = buildUpRemainingS;
        IsAirAssault = isAirAssault;
        PathZoneIds = pathZoneIds ?? Array.Empty<int>();
        Wait = wait;
        Assembled = assembled;
    }
}

/// <summary>One wording for how an attack stands: order answers, the STR panel and the map.</summary>
internal static class WarAttackText
{
    public const string NoSlot = "NO ATTACK SLOT FREE";
    public const string NoPool = "WAITING: WAR POOL";
    public const string NoGroup = "WAITING: NO BATTLE GROUP";
    public const string LowSupply = "WAITING: LOW SUPPLY";
    public const string CommanderLost = "WAITING: COMMANDER LOST";
    public const string Regrouping = "REGROUPING";
    public const string Queued = "QUEUED";
    public const string OutOfReach = "OUT OF REACH";
    /// <summary>The staff has settled on this town and gathers the strength for it.</summary>
    public const string NextTarget = "NEXT TARGET";

    private static readonly string[] Staging =
    {
        "STAGING", "STAGING 10%", "STAGING 20%", "STAGING 30%", "STAGING 40%", "STAGING 50%",
        "STAGING 60%", "STAGING 70%", "STAGING 80%", "STAGING 90%", "STAGING 100%",
    };

    public static string Describe(WarOffensivePhase phase, WarAttackWait wait, float assembled) => phase switch
    {
        WarOffensivePhase.Attack when wait is not (WarAttackWait.Supply or WarAttackWait.CommanderLost) => "ATTACKING",
        WarOffensivePhase.BuildUp or WarOffensivePhase.Attack => wait switch
        {
            WarAttackWait.Odds => "WAITING: ODDS",
            WarAttackWait.Readiness => "WAITING: READINESS",
            WarAttackWait.Supply => LowSupply,
            WarAttackWait.CommanderLost => CommanderLost,
            // The margin keeps a share that travelled as a byte on its step of 10 %.
            _ => Staging[System.Math.Clamp((int)(assembled * 10f + 0.05f), 0, Staging.Length - 1)],
        },
        _ => Regrouping,
    };
}

internal struct WarPoolView
{
    public float Balance;
    public float IncomePerMin;
    public float SpentTotal;

    public WarPoolView(float balance, float incomePerMin, float spentTotal)
    {
        Balance = balance;
        IncomePerMin = incomePerMin;
        SpentTotal = spentTotal;
    }
}

internal readonly struct WarEffectView
{
    public readonly int Id;
    public readonly string SourceId;
    public readonly WarEffectTargetKind TargetKind;
    public readonly int TargetId;
    public readonly string Stat;
    public readonly WarEffectOp Op;
    public readonly float Factor;
    public readonly float UntilGameTime;
    public readonly string Label;

    public WarEffectView(
        int id,
        string sourceId,
        WarEffectTargetKind targetKind,
        int targetId,
        string stat,
        WarEffectOp op,
        float factor,
        float untilGameTime,
        string label)
    {
        Id = id;
        SourceId = sourceId ?? string.Empty;
        TargetKind = targetKind;
        TargetId = targetId;
        Stat = stat ?? string.Empty;
        Op = op;
        Factor = factor;
        UntilGameTime = untilGameTime;
        Label = label ?? string.Empty;
    }
}

internal enum WarVerbKind : byte
{
    Directive = 0,
    Aggressiveness = 1,
}

/// <summary>The order for one town. Auto leaves it to the staff; on a town that is not ours, Hold means: leave it alone.</summary>
internal enum WarIntent : byte { Auto = 0, Hold = 1, Withdraw = 2, Secure = 4 }
internal enum WarPriority : byte { Normal, Main, Economy }
internal enum WarSupport : byte { Auto, Opening, Manual }

internal struct WarDirective
{
    public WarIntent Intent;
    public WarPriority Priority;
    public WarSupport Support;
    public bool AirAssault;

    public readonly bool IsValid =>
        Intent is WarIntent.Auto or WarIntent.Hold or WarIntent.Withdraw or WarIntent.Secure &&
        Priority <= WarPriority.Economy && Support <= WarSupport.Manual && (!AirAssault || Intent == WarIntent.Secure);

    public readonly bool AllowsOffensive => Intent is WarIntent.Auto or WarIntent.Secure;

    /// <summary>Nobody gave this town an order.</summary>
    public readonly bool IsDefault => Intent == WarIntent.Auto && Priority == WarPriority.Normal && Support == WarSupport.Auto;

    public readonly int PriorityRank => Priority == WarPriority.Main ? 0 : Priority == WarPriority.Economy ? 2 : 1;
}

internal enum WarSeatMode : byte
{
    AiControlled = 0,
    PlayerSeated = 1,
}

internal readonly struct WarSeatView
{
    public readonly byte Side;
    public readonly bool HasPlayerSeat;
    public readonly string HolderName;
    public readonly ulong HolderPlayerId;
    public readonly bool LocalCanTake;
    public readonly bool CanAppointSeat;
    public readonly bool SeatLocked;

    public WarSeatMode Mode => HasPlayerSeat ? WarSeatMode.PlayerSeated : WarSeatMode.AiControlled;

    public WarSeatView(
        byte side,
        bool hasPlayerSeat,
        string holderName,
        ulong holderPlayerId,
        bool localCanTake,
        bool canAppointSeat)
        : this(side, hasPlayerSeat, holderName, holderPlayerId, localCanTake, canAppointSeat, false)
    {
    }

    public WarSeatView(
        byte side,
        bool hasPlayerSeat,
        string holderName,
        ulong holderPlayerId,
        bool localCanTake,
        bool canAppointSeat,
        bool seatLocked)
    {
        Side = side;
        HasPlayerSeat = hasPlayerSeat;
        HolderName = holderName ?? string.Empty;
        HolderPlayerId = holderPlayerId;
        LocalCanTake = localCanTake;
        CanAppointSeat = canAppointSeat;
        SeatLocked = seatLocked;
    }
}

internal struct WarOrder
{
    public WarDirective Directive;
    public byte Side;
    public WarVerbKind Verb;
    /// <summary>The town the order is about.</summary>
    public int ZoneId;
    public WarAggressiveness Aggressiveness;
    /// <summary>Battle groups to send to <see cref="ZoneId"/> with this order; null = leave them where they are.</summary>
    public int[] GroupIds;
}

internal readonly struct WarContractView
{
    public readonly int Id;
    public readonly byte Side;
    public readonly WarContractKind Kind;
    public readonly int TargetZoneId;
    public readonly string Title;
    public readonly string Detail;
    public readonly string TargetName;
    public readonly float X;
    public readonly float Z;
    public readonly float RadiusM;
    public readonly int Money;
    public readonly int Xp;
    public readonly float Progress;
    public readonly float ExpiresAt;
    public readonly WarContractStatus Status;
    public readonly string AcceptedByName;
    public readonly ulong AcceptedByPlayerId;

    public WarContractView(
        int id,
        byte side,
        WarContractKind kind,
        int targetZoneId,
        string title,
        string detail,
        string targetName,
        float x,
        float z,
        float radiusM,
        int money,
        int xp,
        float progress,
        float expiresAt,
        WarContractStatus status,
        string acceptedByName,
        ulong acceptedByPlayerId = 0)
    {
        Id = id;
        Side = side;
        Kind = kind;
        TargetZoneId = targetZoneId;
        Title = title ?? string.Empty;
        Detail = detail ?? string.Empty;
        TargetName = targetName ?? string.Empty;
        X = x;
        Z = z;
        RadiusM = radiusM;
        Money = money;
        Xp = xp;
        Progress = progress;
        ExpiresAt = expiresAt;
        Status = status;
        AcceptedByName = acceptedByName ?? string.Empty;
        AcceptedByPlayerId = acceptedByPlayerId;
    }
}

internal readonly struct WarWorldEventView
{
    public readonly string Id;
    public readonly string Title;
    public readonly string Summary;
    public readonly string PosterId;
    public readonly byte TargetSide;
    public readonly float StartedAt;
    public readonly float EndsAt;

    public bool Active => !string.IsNullOrEmpty(Id);

    public WarWorldEventView(
        string id,
        string title,
        string summary,
        string posterId,
        byte targetSide,
        float startedAt,
        float endsAt)
    {
        Id = id ?? string.Empty;
        Title = title ?? string.Empty;
        Summary = summary ?? string.Empty;
        PosterId = posterId ?? string.Empty;
        TargetSide = targetSide;
        StartedAt = startedAt;
        EndsAt = endsAt;
    }
}

internal readonly struct WarBattleFlareView
{
    public readonly float X;
    public readonly float Z;
    public readonly int ZoneId;
    public readonly byte Side;
    public readonly float UntilGameTime;

    public WarBattleFlareView(float x, float z, int zoneId, byte side, float untilGameTime)
    {
        X = x;
        Z = z;
        ZoneId = zoneId;
        Side = side;
        UntilGameTime = untilGameTime;
    }
}

internal readonly struct WarOrderPreview
{
    public readonly bool Valid;
    public readonly WarVerbKind Verb;
    public readonly int ZoneId;
    public readonly WarDirective Directive;
    public readonly WarAggressiveness Aggressiveness;
    public readonly float OddsRatio;
    public readonly float EtaSeconds;
    public readonly string SummaryLine;
    /// <summary>An attack's towns, the ordered one last.</summary>
    public readonly int[] PathZoneIds;

    public WarOrderPreview(
        bool valid,
        WarVerbKind verb,
        int zoneId,
        WarDirective directive,
        WarAggressiveness aggressiveness,
        float oddsRatio,
        float etaSeconds,
        string summaryLine,
        int[] pathZoneIds = null)
    {
        Valid = valid;
        Verb = verb;
        ZoneId = zoneId;
        Directive = directive;
        Aggressiveness = aggressiveness;
        OddsRatio = oddsRatio;
        EtaSeconds = etaSeconds;
        SummaryLine = summaryLine ?? string.Empty;
        PathZoneIds = pathZoneIds ?? Array.Empty<int>();
    }
}

internal readonly struct WarOrderResult
{
    public readonly bool Accepted;
    public readonly string CausalSentence;

    public WarOrderResult(bool accepted, string causalSentence)
    {
        Accepted = accepted;
        CausalSentence = causalSentence ?? string.Empty;
    }
}

internal enum WarOpsFamily : byte
{
    Fires = 0,
    Space = 1,
    Cyber = 2,
    Sof = 3,
}

internal enum WarOpsSiteKind : byte
{
    Artillery = 0,
    LaunchPad = 1,
    Satellite = 2,
    EwTruck = 3,
    DataCenter = 4,
    SofCamp = 5,
}

internal enum WarOpsActionId : byte
{
    Barrage = 0,
    PrecisionStrike = 1,
    SmokeEmp = 2,
    ReconPass = 3,
    MoverTracking = 4,
    AsatLaunch = 5,
    JamRadar = 6,
    AdNetDown = 7,
    CommsBlackout = 8,
    Lase = 9,
    Sabotage = 10,
    WatchPost = 11,
    TungstenRod = 12,
}

internal readonly struct WarOpsSiteView
{
    public readonly int Id;
    public readonly byte Side;
    public readonly WarOpsSiteKind Kind;
    public readonly WarOpsFamily Family;
    public readonly int ZoneId;
    public readonly float X;
    public readonly float Z;
    public readonly float Health01;
    public readonly bool Alive;
    public readonly string ActiveActionLabel;
    public readonly WarOpsActionId ActiveAction;
    public readonly byte Mode;
    public readonly float ActiveFrom;
    /// <summary>Game times (WarState.GameTime); 0 = none.</summary>
    public readonly float ActiveUntil;
    public readonly float CooldownUntil;
    /// <summary>Game time a destroyed site is replaced; 0 = no rebuild pending.</summary>
    public readonly float RebuildAt;
    public readonly bool RebuildPriority;
    public readonly float TargetX;
    public readonly float TargetZ;
    public readonly float TargetRadiusM;
    /// <summary>Game time the mission starts to tell: the first round lands, the jam comes on, the team is down. 0 = none.</summary>
    public readonly float EffectAt;
    /// <summary>Persistent id of the unit the mission is on right now (what the team lases); 0 = none.</summary>
    public readonly uint TargetUnit;
    /// <summary>Multi-step mission stage (SOF: 1 inbound, 2 on target; satellite: 1 tasked, 2 imaging); 0 = none.</summary>
    public readonly byte Stage;
    /// <summary>Trucks parked at a ground site's camp (0-3); actions unlock by tier.</summary>
    public readonly byte Tier;
    /// <summary><see cref="PhaseReady"/>, <see cref="PhaseSupply"/> (a truck is driving in) or <see cref="PhaseMoving"/>.</summary>
    public readonly byte Phase;
    /// <summary>Game time the inbound truck or the move should be done; 0 = none.</summary>
    public readonly float PhaseUntil;

    public const byte PhaseReady = 0, PhaseSupply = 1, PhaseMoving = 2;

    public WarOpsSiteView(
        int id,
        byte side,
        WarOpsSiteKind kind,
        WarOpsFamily family,
        int zoneId,
        float x,
        float z,
        float health01,
        bool alive,
        string activeActionLabel,
        float activeUntil = 0f,
        float cooldownUntil = 0f,
        float rebuildAt = 0f,
        bool rebuildPriority = false,
        float targetX = 0f,
        float targetZ = 0f,
        byte stage = 0,
        byte tier = 0,
        byte phase = 0,
        float phaseUntil = 0f,
        WarOpsActionId activeAction = default,
        byte mode = 0,
        float activeFrom = 0f,
        float targetRadiusM = 0f,
        float effectAt = 0f,
        uint targetUnit = 0)
    {
        Id = id;
        Side = side;
        Kind = kind;
        Family = family;
        ZoneId = zoneId;
        X = x;
        Z = z;
        Health01 = health01;
        Alive = alive;
        ActiveActionLabel = activeActionLabel ?? string.Empty;
        ActiveAction = activeAction;
        Mode = mode;
        ActiveFrom = activeFrom;
        ActiveUntil = activeUntil;
        CooldownUntil = cooldownUntil;
        RebuildAt = rebuildAt;
        RebuildPriority = rebuildPriority;
        TargetX = targetX;
        TargetZ = targetZ;
        TargetRadiusM = targetRadiusM;
        EffectAt = effectAt;
        TargetUnit = targetUnit;
        Stage = stage;
        Tier = tier;
        Phase = phase;
        PhaseUntil = phaseUntil;
    }
}

/// <summary>Where a FOB is in its life: what the OPS page says about it and how the map marks it.</summary>
internal enum WarOpsBasePhase : byte
{
    /// <summary>At least one module stands, or is out on a mission.</summary>
    Online = 0,
    /// <summary>Nothing stands yet, but trucks are driving in.</summary>
    SettingUp = 1,
    /// <summary>The whole base is packed up and driving to new ground.</summary>
    Moving = 2,
    /// <summary>Nothing stands and nothing is coming: every module was lost.</summary>
    Wrecked = 3,
}

/// <summary>A forward operating base as the map draws it, so a map layer never reaches into the Support feature.</summary>
internal readonly struct WarOpsBaseView
{
    /// <summary>Metres: the ring a map draws round a base to show the ground it takes.</summary>
    public const float FootprintM = 140f;

    public readonly int Id;
    public readonly byte Side;
    /// <summary>The local player's own base.</summary>
    public readonly bool Own;
    /// <summary>An enemy base this side has found: an enemy base nobody has found never reaches the map.</summary>
    public readonly bool Tracked;
    public readonly int ZoneId;
    public readonly float X;
    public readonly float Z;
    /// <summary>Degrees, the way the base faces (toward the front).</summary>
    public readonly float Heading;
    public readonly WarOpsBasePhase Phase;
    /// <summary>Highest core step standing (0-3).</summary>
    public readonly byte Core;
    /// <summary>Trucks still driving in.</summary>
    public readonly byte Inbound;
    /// <summary>Game times (WarState.GameTime) the first and the last inbound truck should park; 0 = none.</summary>
    public readonly float FirstEta;
    public readonly float LastEta;
    private readonly int[] siteIds;

    /// <summary>One of this base's modules is the site a <see cref="WarOpsSiteView"/> describes.</summary>
    public bool Runs(int siteId) => siteId != 0 && siteIds != null && Array.IndexOf(siteIds, siteId) >= 0;

    public WarOpsBaseView(
        int id,
        byte side,
        bool own,
        bool tracked,
        int zoneId,
        float x,
        float z,
        float heading,
        WarOpsBasePhase phase,
        byte core,
        byte inbound,
        float firstEta,
        float lastEta,
        int[] siteIds = null)
    {
        Id = id;
        Side = side;
        Own = own;
        Tracked = tracked;
        ZoneId = zoneId;
        X = x;
        Z = z;
        Heading = heading;
        Phase = phase;
        Core = core;
        Inbound = inbound;
        FirstEta = firstEta;
        LastEta = lastEta;
        this.siteIds = siteIds;
    }
}

internal readonly struct WarOpsActionChoice
{
    public readonly WarOpsActionId ActionId;
    public readonly WarOpsFamily Family;
    public readonly string Label;
    public readonly float Cost;
    public readonly float DurationS;
    public readonly float CooldownS;
    public readonly float RangeM;
    public readonly bool Available;
    public readonly string PreviewLine;

    public WarOpsActionChoice(
        WarOpsActionId actionId,
        WarOpsFamily family,
        string label,
        float cost,
        float durationS,
        float cooldownS,
        float rangeM,
        bool available,
        string previewLine)
    {
        ActionId = actionId;
        Family = family;
        Label = label ?? string.Empty;
        Cost = cost;
        DurationS = durationS;
        CooldownS = cooldownS;
        RangeM = rangeM;
        Available = available;
        PreviewLine = previewLine ?? string.Empty;
    }
}

internal readonly struct WarOpsResult
{
    public readonly bool Accepted;
    public readonly string CausalSentence;

    public WarOpsResult(bool accepted, string causalSentence)
    {
        Accepted = accepted;
        CausalSentence = causalSentence ?? string.Empty;
    }
}

/// <summary>Per-player (or AI) Operation Points ledger snapshot exposed across features without referencing Support.</summary>
internal readonly struct WarOpsOpView
{
    public readonly float Balance;
    public readonly float Cap;
    public readonly float RankPerMin;
    public readonly float FobPerMin;
    public readonly float TotalPerMin;
    public readonly int Rank;
    public readonly bool HasBase;

    public WarOpsOpView(
        float balance,
        float cap,
        float rankPerMin,
        float fobPerMin,
        float totalPerMin,
        int rank,
        bool hasBase)
    {
        Balance = balance;
        Cap = cap;
        RankPerMin = rankPerMin;
        FobPerMin = fobPerMin;
        TotalPerMin = totalPerMin;
        Rank = rank;
        HasBase = hasBase;
    }
}

internal struct WarEffectSpec
{
    public int Id;
    public string SourceId;
    public WarEffectTargetKind TargetKind;
    public int TargetId;
    public string Stat;
    public WarEffectOp Op;
    public float Factor;
    public float UntilGameTime;
    public string Label;
}

internal readonly struct WarSnapshotView
{
    public static readonly WarSnapshotView Empty = new WarSnapshotView(0, 0, 0, 0f, null, null, null);

    public readonly int Revision;
    public readonly int TopologyRevision;
    public readonly int CountersRevision;
    public readonly float GameTime;
    public readonly IReadOnlyList<WarZoneView> Zones;
    public readonly IReadOnlyList<WarLinkView> Links;
    /// <summary>Towns somebody has to hold or take, both sides; a viewer's snapshot has only their own side's.</summary>
    public readonly IReadOnlyList<WarObjectiveView> Objectives;
    public readonly IReadOnlyList<WarOffensiveView> Offensives;
    public readonly IReadOnlyList<WarEffectView> Effects;
    public readonly IReadOnlyList<WarContractView> Contracts;
    public readonly IReadOnlyList<WarBattleFlareView> BattleFlares;
    public readonly WarWorldEventView ActiveWorldEvent;
    public readonly WarGroupView[] Groups;
    public readonly WarAirPackageView[] AirPackages;
    public readonly WarAirDoctrineView[] AirDoctrines;
    public readonly WarGeneralView[] Generals;
    public readonly WarReconZoneView[] ReconZones;
    public readonly WarSpottedGeneralView[] SpottedGenerals;
    public readonly WarTheaterAssetsIntelView AssetsIntel;

    public WarSnapshotView(
        int revision,
        int topologyRevision,
        int countersRevision,
        float gameTime,
        IReadOnlyList<WarZoneView> zones,
        IReadOnlyList<WarLinkView> links,
        IReadOnlyList<WarObjectiveView> objectives,
        IReadOnlyList<WarOffensiveView> offensives = null,
        IReadOnlyList<WarEffectView> effects = null,
        IReadOnlyList<WarContractView> contracts = null,
        IReadOnlyList<WarBattleFlareView> battleFlares = null,
        WarWorldEventView activeWorldEvent = default,
        WarGroupView[] groups = null,
        WarAirPackageView[] airPackages = null,
        WarAirDoctrineView[] airDoctrines = null,
        WarGeneralView[] generals = null,
        WarReconZoneView[] reconZones = null,
        WarSpottedGeneralView[] spottedGenerals = null,
        WarTheaterAssetsIntelView assetsIntel = default)
    {
        Revision = revision;
        TopologyRevision = topologyRevision;
        CountersRevision = countersRevision;
        GameTime = gameTime;
        Zones = zones ?? Array.Empty<WarZoneView>();
        Links = links ?? Array.Empty<WarLinkView>();
        Objectives = objectives ?? Array.Empty<WarObjectiveView>();
        Offensives = offensives ?? Array.Empty<WarOffensiveView>();
        Effects = effects ?? Array.Empty<WarEffectView>();
        Contracts = contracts ?? Array.Empty<WarContractView>();
        BattleFlares = battleFlares ?? Array.Empty<WarBattleFlareView>();
        ActiveWorldEvent = activeWorldEvent;
        Groups = groups ?? Array.Empty<WarGroupView>();
        AirPackages = airPackages ?? Array.Empty<WarAirPackageView>();
        AirDoctrines = airDoctrines ?? Array.Empty<WarAirDoctrineView>();
        Generals = generals ?? Array.Empty<WarGeneralView>();
        ReconZones = reconZones ?? Array.Empty<WarReconZoneView>();
        SpottedGenerals = spottedGenerals ?? Array.Empty<WarSpottedGeneralView>();
        AssetsIntel = assetsIntel;
    }

    /// <summary>Default with <see cref="WarObjectiveView.Exists"/> false when the side has no business there.</summary>
    public bool TryGetObjective(byte side, int zoneId, out WarObjectiveView objective)
    {
        for (int i = 0; zoneId > 0 && i < Objectives.Count; i++)
        {
            objective = Objectives[i];
            if (objective.ZoneId == zoneId && objective.Side == side) return true;
        }
        objective = default;
        return false;
    }
}

internal struct WarFactoryView
{
    public int Id;
    public string Name, OutputKey, OutputLabel;
    public float X, Z, Interval, Remaining;
    public float NominalInterval, ProductionRate;
    public bool Idle;
    public int Stock;
    public bool Aircraft;
}

internal enum WarProductionCategory : byte
{
    Economy = 0,
    Resources = 1,
    LightAir = 2,
    HeavyRotaryAir = 3,
    ArmorMech = 4,
    SamSupport = 5,
}

internal struct WarCategoryLineView
{
    public WarProductionCategory Category;
    public string Name;
    public int Points;
    public float Share;
    public string OutputSummary;
    public string UnitBreakdown;
    public int StockTotal;
    public int UnitTypeCount;
}

internal struct WarCategoryProductionView
{
    public bool Enabled;
    public int IntactFactories;
    public int DamagedFactories;
    public float SyntheticCapacity;
    public int TotalPoints;
    public float IndustrialEfficiencyPct;
    public float EconomyGrowthPerMin;
    public float ResourceBoostPct;
    public WarCategoryLineView[] Categories;
}

internal struct WarResourceBalanceView
{
    public WarResource Resource;
    public int BaseSupply;
    public int SyntheticBonus;
    public int TotalSupply;
    public int Demand;
    public float Efficiency;
}

internal struct WarEconomyTelemetryView
{
    public float Funds;
    public float IncomePerMin;
    public float UpkeepPerMin;
    public float NetCashflowPerMin;
    public float GdpMillions;
    public float GdpGrowthPctPerMin;
    public int IntactFactories;
    public int DamagedFactories;
    public int TotalFactories;
    public float SyntheticFactories;
    public float IndustrialEfficiencyPct;
    public int ManpowerTotal;
    public int ManpowerFielded;
    public int ManpowerReserve;
    public int ManpowerCasualties;
    public float ManpowerReplenishPerMin;
    public WarResourceBalanceView[] Resources;
    public float[] GdpHistory;
    public float[] FundsHistory;
    public float[] IndustryHistory;
    public float[] ManpowerHistory;
}

internal enum WarFocusStatus : byte
{
    Locked = 0,
    Available = 1,
    Active = 2,
    Completed = 3,
    MutuallyExcluded = 4,
}

/// <summary>One focus. Nodes sharing a lane and tier are an either-or pick; a tier opens once the tier above it is done.</summary>
internal struct WarFocusNodeView
{
    public int Id;
    public byte Lane, Tier;
    public int DurationSec;
    public string Title, Lore, Effects;
    public WarFocusStatus Status;
}

internal struct WarFocusTreeView
{
    public byte Side;
    public int ActiveFocusId;
    public float ActiveProgress01;
    public float RemainingSeconds;
    public WarFocusNodeView[] Nodes;
}

