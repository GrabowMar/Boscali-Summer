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
    /// <summary>The host's front line on this road; 0 = not sent.</summary>
    public float FrontRatio;
}

internal struct WarFrontSnapshot
{
    public int Id;
    public byte Side;
    public int ComponentId;
    public int[] LinkIds;
    public int[] RegimentIds; // PHASE-2C-REMOVE
    public int[] GroupIds;
    public int UnitCount;
    public float FacingX;
    public float FacingZ;
    public WarPosture Posture;
    public int CommanderId;
    public int HqZoneId;
    public WarAggressiveness Aggressiveness;
    public string PlanSentence;
    public string CommanderName;
    public WarCommanderTrait CommanderTrait;
    public bool HqAlive;
    public float FrozenUntilGameTime;
    public WarDirective Directive;
    public bool IsPlayerDrawn;
    public bool IsFallbackLine;
    public WarPoint[] ControlPoints;
    public int AssignedGeneralId;
    public float EntrenchAvg01;
    public bool ExecutePlan;
}

internal struct WarBrigadeSnapshot
{
    public int Id;
    public byte Side;
    public string Name;
    public WarBrigadeTemplate Template;
    public int FrontId;
    public int TargetZoneId;
    public int TargetLinkId;
    public WarBrigadeMission Mission;
    public WarBrigadeStance Stance;
    public float Readiness;
    public int AliveCount;
    public int MaxCount;
    public float X;
    public float Z;
    public float MicroTargetX;
    public float MicroTargetZ;
    public bool HasMicroOrder;
    public int FocusUnitId;
    public float EtaSeconds;
    public bool IsAutoAdopted;
    public int[] UnitIds;
}

internal struct WarGroupSnapshot
{
    public int Id;
    public byte Side;
    public string Name;
    public WarGroupTemplate Template;
    public int FrontId;
    public int FrontSlotIndex;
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
    public int TargetFrontId;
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

internal struct WarRegimentSnapshot
{
    public int Id;
    public byte Side;
    public int[] UnitIds;
    public int FrontId;
    public WarRegimentRole Role;
    public float Readiness;
    public int ZoneId;
    public int TargetFrontId;
    public float EtaSeconds;
}

internal struct WarOffensiveSnapshot
{
    public int Id;
    public byte Side;
    public int FrontId;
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
    public WarFrontSnapshot[] Fronts = Array.Empty<WarFrontSnapshot>();
    public WarRegimentSnapshot[] Regiments = Array.Empty<WarRegimentSnapshot>(); // PHASE-2C-REMOVE
    public WarBrigadeSnapshot[] Brigades = Array.Empty<WarBrigadeSnapshot>(); // PHASE-2C-REMOVE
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
    public int Id, TargetZoneId, TargetFrontId, TargetLinkId, Money, Xp;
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

internal struct WarLinkDelta { public int LinkId; public float SupplyFlow, EntrenchProgress, FrontRatio; }
internal struct WarRegimentDelta { public int RegimentId; public float Readiness, EtaSeconds; }
internal struct WarBrigadeDelta
{
    public int BrigadeId;
    public float X, Z, Readiness, EtaSeconds;
    public int AliveCount;
}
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
    public WarRegimentDelta[] RegimentDeltas = Array.Empty<WarRegimentDelta>(); // PHASE-2C-REMOVE
    public WarBrigadeDelta[] BrigadeDeltas = Array.Empty<WarBrigadeDelta>(); // PHASE-2C-REMOVE
    public WarGroupDelta[] GroupDeltas = Array.Empty<WarGroupDelta>();
    public WarAirPackageDelta[] AirPackageDeltas = Array.Empty<WarAirPackageDelta>();
    public WarGeneralDelta[] GeneralDeltas = Array.Empty<WarGeneralDelta>();
    public WarOffensiveDelta[] OffensiveDeltas = Array.Empty<WarOffensiveDelta>();
    public bool EffectsChanged, FrontsChanged, SidesChanged, ContractsChanged, WorldEventChanged, FlaresChanged;
    public bool BrigadesChanged, GroupsChanged, AirPackagesChanged, AirDoctrinesChanged, GeneralsChanged, ReconChanged, AssetsIntelChanged;
    public bool IsEmpty => ZoneDeltas.Length == 0 && LinkDeltas.Length == 0 && Pools.Length == 0 && RegimentDeltas.Length == 0 &&
        BrigadeDeltas.Length == 0 && GroupDeltas.Length == 0 && AirPackageDeltas.Length == 0 && GeneralDeltas.Length == 0 &&
        OffensiveDeltas.Length == 0 && !EffectsChanged && !FrontsChanged && !SidesChanged && !ContractsChanged &&
        !WorldEventChanged && !FlaresChanged && !BrigadesChanged && !GroupsChanged && !AirPackagesChanged &&
        !AirDoctrinesChanged && !GeneralsChanged && !ReconChanged && !AssetsIntelChanged;
    public WarEffectSnapshot[] Effects = Array.Empty<WarEffectSnapshot>();
    public WarFrontSnapshot[] Fronts = Array.Empty<WarFrontSnapshot>();
    public WarBrigadeSnapshot[] Brigades = Array.Empty<WarBrigadeSnapshot>(); // PHASE-2C-REMOVE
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
