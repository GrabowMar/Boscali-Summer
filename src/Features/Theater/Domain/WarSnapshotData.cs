using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal struct WarZoneSnapshot
{
    public int Id;
    public string Name;
    public WarZoneKind Kind;
    public float X;
    public float Z;
    public float RadiusM;
    public byte Owner;
    public float Strength;
    public float Supply;
    public float CaptureHoldSeconds;
    public byte CandidateOwner;
    public int[] LinkIds;
}

internal struct WarLinkSnapshot
{
    public int Id;
    public int ZoneA;
    public int ZoneB;
    public WarPoint[] RoadPath;
    public float LengthM;
    public float SupplyFlow;
    public bool IsSeaOrAirFallback;
    public float EntrenchProgress;
}

internal struct WarObjectiveSnapshot
{
    public byte Side;
    public int ZoneId;
    public WarObjectiveTask Task;
    public WarDirective Directive;
    public WarAggressiveness Aggressiveness;
    public string PlanSentence;
    public float FrozenUntilGameTime;
    public float OwnPower;
    public float EnemyPower;
    public bool Pressed;
}

internal struct WarGroupSnapshot
{
    public int Id;
    public byte Side;
    public string Name;
    public WarGroupTemplate Template;
    public int TargetZoneId;
    public WarGroupMission Mission;
    public WarGroupStance Stance;
    public float Readiness;
    public int AliveCount;
    public int MaxCount;
    public float X;
    public float Z;
    public float HeadingDeg;
    public int LeaderUnitId;
    public bool IsAutoAdopted;
    public bool IsSettledHold;
    public byte SpottedByMask;
    public int[] UnitIds;
    public WarGroupActivity Activity;
    public float DestX;
    public float DestZ;
}

internal struct WarAirPackageSnapshot
{
    public int Id;
    public byte Side;
    public string Callsign;
    public WarAirPackageKind Kind;
    public WarAirPhase Phase;
    public string FormationId;
    public bool IsRotary;
    public int TargetZoneId;
    public int BaseZoneId;
    public int AliveCount;
    public int PlannedCount;
    public float X;
    public float Z;
    public float HeadingDeg;
    public float TargetX;
    public float TargetZ;
    public int LeaderUnitId;
    public bool PlayerOrdered;
    public byte SpottedByMask;
}

internal struct WarAirDoctrineSnapshot
{
    public byte Side;
    public WarAirPriority Priority;
    public WarFormationSize FormationSize;
    public int ActivePackages;
    public int ActiveAircraft;
    public int MaxAircraft;
    public int ReadyAirframesFixed;
    public int ReadyAirframesRotary;
}

internal struct WarZoneStaticSnapshot
{
    public int Id;
    public string Name;
    public WarZoneKind Kind;
    public float X;
    public float Z;
    public float RadiusM;
    public int[] LinkIds;
}

internal struct WarLinkStaticSnapshot
{
    public int Id;
    public int ZoneA;
    public int ZoneB;
    public float LengthM;
    public bool IsSeaOrAirFallback;
    public WarPoint[] RoadPath;
}

internal sealed class WarGraphSnapshot
{
    public int GraphId;
    public WarZoneStaticSnapshot[] Zones = Array.Empty<WarZoneStaticSnapshot>();
    public WarLinkStaticSnapshot[] Links = Array.Empty<WarLinkStaticSnapshot>();
}

internal struct WarGeneralSnapshot
{
    public int Id;
    public byte Side;
    public string Name;
    public string RankTitle;
    public WarCommanderTrait Trait;
    public string BonusSummary;
    public WarGeneralAttachmentKind PreferredRole;
    public WarGeneralAttachmentKind AttachmentKind;
    public int AttachmentTargetId;
    public WarGeneralStatus Status;
    public float X;
    public float Z;
    public float DestX;
    public float DestZ;
    public float TransitEtaS;
    public int PhysicalUnitId;
    public byte SpottedByMask;
    public float LastSpottedGameTime;
}

internal struct WarReconZoneSnapshot
{
    public byte ViewerSide;
    public int ZoneId;
    public int EstimatedUnitsMin;
    public int EstimatedUnitsMax;
    public float LastObservedGameTime;
    public float Confidence01;
    public byte TrenchStage;
    public byte UrbanTier;
    public int IntactNests;
    public int InitialNests;
}

internal struct WarAssetsIntelSnapshot
{
    public int NavalPatrols;
    public int NavalScreens;
    public int FriendlyAirSorties;
    public int EnemyAirSpotted;
    public int ActiveTrenchLines;
    public int ActiveUrbanSieges;
}

internal struct WarOffensiveSnapshot
{
    public int Id;
    public byte Side;
    public int[] PathZoneIds;
    public WarOffensivePhase Phase;
    public float Progress;
    public float BuildUpRemainingS;
    public bool IsAirAssault;
    public WarAttackWait Wait;
    public float Assembled;
}

internal struct WarPoolSnapshot
{
    public byte Side;
    public float Balance;
    public float IncomePerMin;
    public float SpentTotal;
}

internal struct WarEffectSnapshot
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

internal sealed class WarModelSnapshot
{
    public int GraphId;
    public int Revision;
    public int TopologyRevision;
    public int CountersRevision;
    public float GameTime;
    public WarZoneSnapshot[] Zones = Array.Empty<WarZoneSnapshot>();
    public WarLinkSnapshot[] Links = Array.Empty<WarLinkSnapshot>();
    public WarObjectiveSnapshot[] Objectives = Array.Empty<WarObjectiveSnapshot>();
    public WarGroupSnapshot[] Groups = Array.Empty<WarGroupSnapshot>();
    public WarAirPackageSnapshot[] AirPackages = Array.Empty<WarAirPackageSnapshot>();
    public WarAirDoctrineSnapshot[] AirDoctrines = Array.Empty<WarAirDoctrineSnapshot>();
    public WarGeneralSnapshot[] Generals = Array.Empty<WarGeneralSnapshot>();
    public WarReconZoneSnapshot[] ReconZones = Array.Empty<WarReconZoneSnapshot>();
    public WarAssetsIntelSnapshot AssetsIntel;
    public WarOffensiveSnapshot[] Offensives = Array.Empty<WarOffensiveSnapshot>();
    public WarPoolSnapshot[] Pools = Array.Empty<WarPoolSnapshot>();
    public WarEffectSnapshot[] Effects = Array.Empty<WarEffectSnapshot>();
    public WarSideSnapshot[] Sides = Array.Empty<WarSideSnapshot>();
    public WarContractSnapshot[] Contracts = Array.Empty<WarContractSnapshot>();
    public WarWorldEventSnapshot WorldEvent;
    public WarBattleFlare[] Flares = Array.Empty<WarBattleFlare>();
}

internal struct WarSideSnapshot
{
    public byte Side;
    public float Morale;
    public WarDoctrine Doctrine;

    public int[] CategoryPoints;
    public int ActiveFocusId;
    public float ActiveFocusElapsed;
    public ulong CompletedFocusMask;

    public int IntactFactories;
    public int DamagedFactories;
    public float SyntheticFactories;
    public float Funds;
    public float IncomePerMin;
    public float UpkeepPerMin;
    public float GdpMillions;
    public float GdpGrowthPctPerMin;
    public float IndustrialEfficiencyPct;
    public int ManpowerTotal;
    public int ManpowerFielded;
    public int ManpowerCasualties;
    public float ManpowerReplenishPerMin;

    public int[] CategoryStocks;
    public int[] CategoryUnitCounts;
    public string[] CategoryBreakdowns;
    public float[] GdpHistory;
    public float[] FundsHistory;
    public float[] IndustryHistory;
    public float[] ManpowerHistory;
}

internal struct WarContractSnapshot
{
    public int Id, TargetZoneId, TargetLinkId, Money, Xp;
    public byte Side;
    public WarContractKind Kind;
    public WarContractStatus Status;
    public string SourceTag, Title, Detail, TargetName, AcceptedByName;
    public float X, Z, RadiusM, Progress, ExpiresAt;
    public ulong AcceptedByPlayerId;
}

internal struct WarWorldEventSnapshot
{
    public string Id, Title, Summary, PosterId;
    public byte TargetSide;
    public float StartedAt, EndsAt;
}

internal struct WarZoneDelta
{
    public int ZoneId;
    public byte Owner, CandidateOwner;
    public float Strength, Supply, CaptureHoldSeconds;
}

internal struct WarLinkDelta { public int LinkId; public float SupplyFlow, EntrenchProgress; }
internal struct WarGroupDelta
{
    public int GroupId;
    public float X, Z, Readiness, HeadingDeg;
    public int AliveCount;
    public bool IsSettledHold;
    public byte SpottedByMask;
    public WarGroupActivity Activity;
    public float DestX, DestZ;
}
internal struct WarAirPackageDelta
{
    public int PackageId;
    public WarAirPhase Phase;
    public float X, Z, HeadingDeg;
    public int AliveCount;
    public byte SpottedByMask;
}
internal struct WarGeneralDelta
{
    public int GeneralId;
    public WarGeneralStatus Status;
    public float X, Z, TransitEtaS;
    public byte SpottedByMask;
}
internal struct WarOffensiveDelta { public int OffensiveId; public WarOffensivePhase Phase; public float Progress, BuildUpRemainingS; public WarAttackWait Wait; public float Assembled; }

/// <summary>
/// What changed in the war since a given revision, sent by the host to clients between full snapshots; a client on another
/// revision or map graph must refuse it.
/// </summary>
internal sealed class WarModelDelta
{
    public int GraphId;
    public int BaseRevision, NewRevision, TopologyRevision, CountersRevision;
    public float GameTime;
    public WarZoneDelta[] ZoneDeltas = Array.Empty<WarZoneDelta>();
    public WarLinkDelta[] LinkDeltas = Array.Empty<WarLinkDelta>();
    public WarPoolSnapshot[] Pools = Array.Empty<WarPoolSnapshot>();
    public WarGroupDelta[] GroupDeltas = Array.Empty<WarGroupDelta>();
    public WarAirPackageDelta[] AirPackageDeltas = Array.Empty<WarAirPackageDelta>();
    public WarGeneralDelta[] GeneralDeltas = Array.Empty<WarGeneralDelta>();
    public WarOffensiveDelta[] OffensiveDeltas = Array.Empty<WarOffensiveDelta>();
    public bool EffectsChanged, ObjectivesChanged, SidesChanged, ContractsChanged, WorldEventChanged, FlaresChanged;
    public bool GroupsChanged, AirPackagesChanged, AirDoctrinesChanged, GeneralsChanged, ReconChanged, AssetsIntelChanged;
    public bool IsEmpty => ZoneDeltas.Length == 0 && LinkDeltas.Length == 0 && Pools.Length == 0 &&
        GroupDeltas.Length == 0 && AirPackageDeltas.Length == 0 && GeneralDeltas.Length == 0 &&
        OffensiveDeltas.Length == 0 && !EffectsChanged && !ObjectivesChanged && !SidesChanged && !ContractsChanged &&
        !WorldEventChanged && !FlaresChanged && !GroupsChanged && !AirPackagesChanged &&
        !AirDoctrinesChanged && !GeneralsChanged && !ReconChanged && !AssetsIntelChanged;
    public WarEffectSnapshot[] Effects = Array.Empty<WarEffectSnapshot>();
    public WarObjectiveSnapshot[] Objectives = Array.Empty<WarObjectiveSnapshot>();
    public WarGroupSnapshot[] Groups = Array.Empty<WarGroupSnapshot>();
    public WarAirPackageSnapshot[] AirPackages = Array.Empty<WarAirPackageSnapshot>();
    public WarAirDoctrineSnapshot[] AirDoctrines = Array.Empty<WarAirDoctrineSnapshot>();
    public WarGeneralSnapshot[] Generals = Array.Empty<WarGeneralSnapshot>();
    public WarReconZoneSnapshot[] ReconZones = Array.Empty<WarReconZoneSnapshot>();
    public WarAssetsIntelSnapshot AssetsIntel;
    public WarSideSnapshot[] Sides = Array.Empty<WarSideSnapshot>();
    public WarContractSnapshot[] Contracts = Array.Empty<WarContractSnapshot>();
    public WarWorldEventSnapshot WorldEvent;
    public WarBattleFlare[] Flares = Array.Empty<WarBattleFlare>();
}
