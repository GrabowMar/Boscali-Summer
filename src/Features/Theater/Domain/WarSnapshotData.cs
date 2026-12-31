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

internal struct SectorStaticSnapshot
{
    public int Id;
    public string Code;
    public string Name;
    public WarSectorArchetype StructuralArchetype;
    public int AnchorZoneId;
    public WarSectorAnchorKind AnchorKind;
    public int[] ZoneIds;
    public int[] NeighborSectorIds;
    public float CenterX;
    public float CenterZ;
    public int AirbaseCount;
    public int FactoryCount;
    public int PortCount;
}

internal struct SectorLinkStaticSnapshot
{
    public int Id;
    public int SectorA;
    public int SectorB;
    public float ShortestLengthM;
    public bool IsSeaOrAirOnly;
    public int[] ZoneLinkIds;
}

internal struct WarSectorSnapshot
{
    public int Id;
    public WarSectorArchetype Archetype;
    public string BonusTag;
    public byte Owner;
    public byte ContenderOwner;
    public float CaptureProgress01;
    public bool IsContested;
    public float Supply01;
    public float Strength01;
    public byte UrbanTier;
    public bool HasTrenchLine;
    public byte ResourceMask;
    public byte PlantMask;
    public byte PlantStandingMask;
    public short PlantRebuildSec;
    public int Fuel;
    public int Munitions;
    public int Components;
    public int Nuclear;
    public int GdpMillions;
    public int ManpowerPerMin;
    public int CashPerMin;
    public byte FactoryIntact;
    public byte FactoryDamaged;
    public float EconEfficiency01;
    public bool UnderInterdiction;
    public bool FortressIntact;
    public float FortressX;
    public float FortressZ;
    public short FortressRebuildSec;
}

internal struct WarSectorOrderSnapshot
{
    public byte Side;
    public int SectorId;
    public WarSectorOrderKind Order;
}

internal struct WarGroupSnapshot
{
    public int Id;
    public byte Side;
    public string Name;
    public WarGroupTemplate Template;
    public int TargetZoneId;
    public int AssignedSectorId;
    public WarSectorOrderKind SectorOrder;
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
    public SectorStaticSnapshot[] Sectors = Array.Empty<SectorStaticSnapshot>();
    public SectorLinkStaticSnapshot[] SectorLinks = Array.Empty<SectorLinkStaticSnapshot>();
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
    public WarSectorSnapshot[] Sectors = Array.Empty<WarSectorSnapshot>();
    public WarSectorOrderSnapshot[] SectorOrders = Array.Empty<WarSectorOrderSnapshot>();
    public WarGroupSnapshot[] Groups = Array.Empty<WarGroupSnapshot>();
    public WarGeneralSnapshot[] Generals = Array.Empty<WarGeneralSnapshot>();
    public WarPoolSnapshot[] Pools = Array.Empty<WarPoolSnapshot>();
    public WarEffectSnapshot[] Effects = Array.Empty<WarEffectSnapshot>();
    public WarSideSnapshot[] Sides = Array.Empty<WarSideSnapshot>();
    public WarContractSnapshot[] Contracts = Array.Empty<WarContractSnapshot>();
}

internal struct WarSideSnapshot
{
    public byte Side;
    public int[] CategoryPoints;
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
    public int Id, TargetZoneId, TargetLinkId, SectorId, Money, Xp;
    public byte Side;
    public WarContractKind Kind;
    public WarContractStatus Status;
    public string SourceTag, Title, Detail, TargetName, AcceptedByName;
    public float X, Z, RadiusM, Progress, ExpiresAt;
    public ulong AcceptedByPlayerId;
}

internal struct WarZoneDelta
{
    public int ZoneId;
    public byte Owner, CandidateOwner;
    public float Strength, Supply, CaptureHoldSeconds;
}

internal struct WarSectorDelta
{
    public int SectorId;
    public WarSectorArchetype Archetype;
    public string BonusTag;
    public byte Owner, ContenderOwner;
    public float CaptureProgress01, Supply01, Strength01;
    public bool IsContested;
    public byte UrbanTier;
    public bool HasTrenchLine;
    public byte ResourceMask, PlantMask, PlantStandingMask;
    public short PlantRebuildSec;
    public int Fuel, Munitions, Components, Nuclear;
    public int GdpMillions, ManpowerPerMin, CashPerMin;
    public byte FactoryIntact, FactoryDamaged;
    public float EconEfficiency01;
    public bool UnderInterdiction;
    public bool FortressIntact;
    public float FortressX;
    public float FortressZ;
    public short FortressRebuildSec;
}

internal struct WarLinkDelta { public int LinkId; public float SupplyFlow, EntrenchProgress; }

internal struct WarGroupDelta
{
    public int GroupId;
    public int AssignedSectorId;
    public WarSectorOrderKind SectorOrder;
    public float X, Z, Readiness, HeadingDeg;
    public int AliveCount;
    public bool IsSettledHold;
    public byte SpottedByMask;
    public WarGroupActivity Activity;
    public float DestX, DestZ;
}

internal struct WarGeneralDelta
{
    public int GeneralId;
    public WarGeneralStatus Status;
    public float X, Z, TransitEtaS;
    public byte SpottedByMask;
}

/// <summary>
/// Delta transmitted between snapshots by the host for Protocol v15.
/// </summary>
internal sealed class WarModelDelta
{
    public int GraphId;
    public int BaseRevision, NewRevision, TopologyRevision, CountersRevision;
    public float GameTime;
    public WarZoneDelta[] ZoneDeltas = Array.Empty<WarZoneDelta>();
    public WarLinkDelta[] LinkDeltas = Array.Empty<WarLinkDelta>();
    public WarSectorDelta[] SectorDeltas = Array.Empty<WarSectorDelta>();
    public WarPoolSnapshot[] Pools = Array.Empty<WarPoolSnapshot>();
    public WarGroupDelta[] GroupDeltas = Array.Empty<WarGroupDelta>();
    public WarGeneralDelta[] GeneralDeltas = Array.Empty<WarGeneralDelta>();
    public bool EffectsChanged, SectorOrdersChanged, SidesChanged, ContractsChanged;
    public bool GroupsChanged, GeneralsChanged;
    public bool IsEmpty => ZoneDeltas.Length == 0 && LinkDeltas.Length == 0 && SectorDeltas.Length == 0 &&
        Pools.Length == 0 && GroupDeltas.Length == 0 && GeneralDeltas.Length == 0 &&
        !EffectsChanged && !SectorOrdersChanged && !SidesChanged && !ContractsChanged &&
        !GroupsChanged && !GeneralsChanged;
    public WarEffectSnapshot[] Effects = Array.Empty<WarEffectSnapshot>();
    public WarSectorOrderSnapshot[] SectorOrders = Array.Empty<WarSectorOrderSnapshot>();
    public WarGroupSnapshot[] Groups = Array.Empty<WarGroupSnapshot>();
    public WarGeneralSnapshot[] Generals = Array.Empty<WarGeneralSnapshot>();
    public WarSideSnapshot[] Sides = Array.Empty<WarSideSnapshot>();
    public WarContractSnapshot[] Contracts = Array.Empty<WarContractSnapshot>();
}
