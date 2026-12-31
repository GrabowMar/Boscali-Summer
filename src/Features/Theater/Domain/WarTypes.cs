using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal static class WarRules
{
    public const float CaptureHoldMargin = 0.15f;
    public const float CaptureHoldSecondsThreshold = 12f;
    public const float DefaultZoneRadiusM = 1500f;
    /// <summary>Ground units this near a town count for it, however small it is.</summary>
    public const float MinTownReachM = 2500f;
    public const float StrengthChangeEpsilon = 0.002f;
    public const int MaxGroupsPerSide = 48;
    public const int MaxVehiclesPerGroup = 24;
    public const int MinAutoAdoptClusterSize = 4;
    public const float AutoAdoptClusterRadiusM = 2400f;
    public const float LeaderStallTimeoutS = 18f;
}

internal sealed class Zone
{
    public int Id { get; }
    public string Name { get; set; }
    public WarZoneKind Kind { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public float RadiusM { get; set; }
    public byte Owner { get; set; }
    public float Strength { get; set; }
    public float Supply { get; set; }
    public int[] LinkIds { get; set; }
    public float CaptureHoldSeconds { get; set; }
    public byte CandidateOwner { get; set; }
    public bool IsBeingTaken => CandidateOwner != 0 && CandidateOwner != Owner && CaptureHoldSeconds > 0f;

    public Zone(int id, string name, WarZoneKind kind, float x, float z, byte owner = 0, float strength = 0.5f,
        float supply = 1f, float radiusM = WarRules.DefaultZoneRadiusM, int[] linkIds = null,
        float captureHoldSeconds = 0f, byte candidateOwner = 0)
    {
        Id = id; Name = name ?? string.Empty; Kind = kind; X = x; Z = z;
        RadiusM = radiusM > 0f ? radiusM : WarRules.DefaultZoneRadiusM;
        Owner = owner; Strength = Clamp01(strength); Supply = Clamp01(supply);
        LinkIds = linkIds ?? Array.Empty<int>();
        CaptureHoldSeconds = captureHoldSeconds >= 0f ? captureHoldSeconds : 0f;
        CandidateOwner = candidateOwner;
    }

    internal static float Clamp01(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v < 0f ? 0f : v > 1f ? 1f : v;

    /// <summary>Towns that share a name also say in which part of the map they lie: "Vehicle Depot NE", next "Vehicle Depot NE 2".</summary>
    public static void TellApart(IReadOnlyList<Zone> zones)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < zones.Count; i++) if (!taken.Add(zones[i].Name)) shared.Add(zones[i].Name);
        for (int i = 0; i < zones.Count; i++)
        {
            Zone zone = zones[i];
            if (!shared.Contains(zone.Name)) continue;
            string part = zone.Name + " " + Scalar.Point8(MathF.Atan2(zone.X, zone.Z) * (180f / MathF.PI)), name = part;
            for (int n = 2; !taken.Add(name); n++) name = part + " " + n;
            zone.Name = name;
        }
    }
}

internal sealed class Link
{
    private (float X, float Z)[] roadPath;
    private WarPoint[] cachedSnapshotRoadPoints;

    public int Id { get; }
    public int ZoneA { get; }
    public int ZoneB { get; }
    public (float X, float Z)[] RoadPath
    {
        get => roadPath;
        set { roadPath = value ?? Array.Empty<(float X, float Z)>(); cachedSnapshotRoadPoints = null; }
    }
    public float LengthM { get; set; }
    public float SupplyFlow { get; set; }
    public bool IsSeaOrAirFallback { get; set; }
    public float EntrenchProgress { get; set; }

    public Link(int id, int zoneA, int zoneB, (float X, float Z)[] roadPath = null, float lengthM = 0f,
        float supplyFlow = 1f, bool isSeaOrAirFallback = false, float entrenchProgress = 0f)
    {
        Id = id; ZoneA = zoneA; ZoneB = zoneB;
        this.roadPath = roadPath ?? Array.Empty<(float X, float Z)>();
        LengthM = lengthM > 0f ? lengthM : 0f;
        SupplyFlow = Zone.Clamp01(supplyFlow);
        IsSeaOrAirFallback = isSeaOrAirFallback;
        EntrenchProgress = Zone.Clamp01(entrenchProgress);
    }

    internal WarPoint[] GetSnapshotRoadPoints()
    {
        if (cachedSnapshotRoadPoints != null) return cachedSnapshotRoadPoints;
        int nPts = roadPath.Length;
        if (nPts == 0) return cachedSnapshotRoadPoints = Array.Empty<WarPoint>();
        var pts = new WarPoint[nPts];
        for (int p = 0; p < nPts; p++) pts[p] = new WarPoint(roadPath[p].X, roadPath[p].Z);
        return cachedSnapshotRoadPoints = pts;
    }
}

/// <summary>Dynamic strategic sector grouping contiguous zones with shared economy, bonuses, and RTS control.</summary>
internal sealed class Sector
{
    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public WarSectorArchetype StructuralArchetype { get; }
    public WarSectorArchetype Archetype { get; set; }
    public string BonusTag { get; set; }
    public int AnchorZoneId { get; }
    public WarSectorAnchorKind AnchorKind { get; }
    public int[] ZoneIds { get; }
    public int[] NeighborSectorIds { get; }
    public float CenterX { get; }
    public float CenterZ { get; }
    public int AirbaseCount { get; }
    public int FactoryCount { get; }
    public int PortCount { get; }

    public byte Owner { get; set; }
    public byte ContenderOwner { get; set; }
    public float CaptureHoldSeconds { get; set; }
    public float CaptureProgress01 { get; set; }
    public float OwnershipGraceUntil { get; set; }
    public bool IsContested { get; set; }
    public float Supply { get; set; } = 1f;
    public float Strength { get; set; } = 0.5f;
    public byte UrbanTier { get; set; }
    public bool HasTrenchLine { get; set; }

    // Economy & plant overlay fields populated by SectorEconomyModel.
    public byte ResourceMask { get; set; }
    public byte PlantMask { get; set; }
    public byte PlantStandingMask { get; set; }
    public short PlantRebuildSec { get; set; }
    public int Fuel { get; set; }
    public int Munitions { get; set; }
    public int Components { get; set; }
    public int Nuclear { get; set; }
    public int GdpMillions { get; set; }
    public int ManpowerPerMin { get; set; }
    public int CashPerMin { get; set; }
    public byte FactoryIntact { get; set; }
    public byte FactoryDamaged { get; set; }
    public float EconEfficiency01 { get; set; } = 1f;
    public bool UnderInterdiction { get; set; }
    public bool FortressIntact { get; set; }
    public float FortressX { get; set; }
    public float FortressZ { get; set; }
    public short FortressRebuildSec { get; set; }

    public bool IsBeingTaken => ContenderOwner != 0 && ContenderOwner != Owner && CaptureHoldSeconds > 0f;

    public Sector(
        int id,
        string code,
        string name,
        WarSectorArchetype structuralArchetype,
        int anchorZoneId,
        int[] zoneIds,
        int[] neighborSectorIds,
        float centerX,
        float centerZ,
        int airbaseCount,
        int factoryCount,
        int portCount,
        WarSectorAnchorKind anchorKind = WarSectorAnchorKind.Airfield)
    {
        Id = id;
        Code = code ?? ("S" + id);
        Name = name ?? ("Sector " + id);
        StructuralArchetype = structuralArchetype;
        Archetype = structuralArchetype;
        BonusTag = WarSectorArchetypeInfo.DefaultBonusTag(structuralArchetype);
        AnchorZoneId = anchorZoneId;
        AnchorKind = anchorKind;
        ZoneIds = zoneIds ?? Array.Empty<int>();
        NeighborSectorIds = neighborSectorIds ?? Array.Empty<int>();
        CenterX = centerX;
        CenterZ = centerZ;
        AirbaseCount = airbaseCount;
        FactoryCount = factoryCount;
        PortCount = portCount;
        FortressX = centerX;
        FortressZ = centerZ;
        FortressIntact = anchorKind == WarSectorAnchorKind.Fortress;
    }
}

/// <summary>Collapsed corridor link between two adjacent sectors.</summary>
internal sealed class SectorLink
{
    public int Id { get; }
    public int SectorA { get; }
    public int SectorB { get; }
    public int[] ZoneLinkIds { get; }
    public bool IsSeaOrAirOnly { get; }
    public float ShortestLengthM { get; }

    public float SupplyFlow { get; set; } = 1f;
    public float EntrenchProgress { get; set; }
    public float InterdictedUntil { get; set; }
    public bool HasActiveConvoy { get; set; }
    public byte ActiveConvoySide { get; set; }

    public SectorLink(int id, int sectorA, int sectorB, int[] zoneLinkIds, bool isSeaOrAirOnly, float shortestLengthM)
    {
        Id = id;
        SectorA = sectorA;
        SectorB = sectorB;
        ZoneLinkIds = zoneLinkIds ?? Array.Empty<int>();
        IsSeaOrAirOnly = isSeaOrAirOnly;
        ShortestLengthM = shortestLengthM > 0f ? shortestLengthM : 1000f;
    }
}

internal readonly struct SectorSideOrder
{
    public readonly byte Side;
    public readonly int SectorId;
    public readonly WarSectorOrderKind Kind;

    public SectorSideOrder(byte side, int sectorId, WarSectorOrderKind kind)
    {
        Side = side;
        SectorId = sectorId;
        Kind = kind;
    }
}

internal struct Pool
{
    public float Balance, IncomePerMin, SpentTotal;
    public Pool(float balance, float incomePerMin, float spentTotal) { Balance = balance; IncomePerMin = incomePerMin; SpentTotal = spentTotal; }
}

internal sealed class Effect
{
    public int Id { get; }
    public string SourceId { get; set; }
    public WarEffectTargetKind TargetKind { get; set; }
    public int TargetId { get; set; }
    public string Stat { get; set; }
    public WarEffectOp Op { get; set; }
    public float Factor { get; set; }
    public float UntilGameTime { get; set; }
    public string Label { get; set; }

    public Effect(int id, string sourceId, WarEffectTargetKind targetKind, int targetId, string stat,
        WarEffectOp op, float factor, float untilGameTime, string label = "")
    {
        Id = id; SourceId = sourceId ?? string.Empty; TargetKind = targetKind; TargetId = targetId;
        Stat = stat ?? string.Empty; Op = op; Factor = factor; UntilGameTime = untilGameTime; Label = label ?? string.Empty;
    }
}

internal sealed class WarSideState
{
    public byte Side { get; }
    public WarSideCategoryState Production { get; } = new WarSideCategoryState();
    public WarSideEconomyState Economy { get; } = new WarSideEconomyState();

    public WarSideState(byte side)
    {
        Side = side;
        Economy.InitializeDefaults(side);
    }
}

internal sealed class WarContract
{
    public int Id { get; }
    public byte Side { get; set; }
    public WarContractKind Kind { get; set; }
    public int TargetZoneId { get; set; }
    public int TargetLinkId { get; set; }
    public int SectorId { get; set; }
    public string SourceTag { get; set; }
    public string Title { get; set; }
    public string Detail { get; set; }
    public string TargetName { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public float RadiusM { get; set; }
    public int Money { get; set; }
    public int Xp { get; set; }
    public float Progress { get; set; }
    public float ExpiresAt { get; set; }
    public WarContractStatus Status { get; set; }
    public ulong AcceptedByPlayerId { get; set; }
    public string AcceptedByName { get; set; }
    /// <summary>Server only: a convoy drove this escort's road. Not saved, a load waits for the next one.</summary>
    public bool Escorted { get; set; }

    public WarContract(int id, byte side, WarContractKind kind, int targetZoneId, int targetLinkId,
        string sourceTag, string title, string detail, string targetName, float x, float z, float radiusM,
        int money, int xp, float expiresAt, WarContractStatus status = WarContractStatus.Offered, float progress = 0f,
        ulong acceptedByPlayerId = 0UL, string acceptedByName = "", int sectorId = 0)
    {
        Id = id; Side = side; Kind = kind; TargetZoneId = targetZoneId; TargetLinkId = targetLinkId;
        SourceTag = sourceTag ?? string.Empty; Title = title ?? string.Empty; Detail = detail ?? string.Empty;
        TargetName = targetName ?? string.Empty; X = x; Z = z; RadiusM = radiusM > 0f ? radiusM : 2500f;
        Money = money; Xp = xp; ExpiresAt = expiresAt; Status = status; Progress = Zone.Clamp01(progress);
        AcceptedByPlayerId = acceptedByPlayerId; AcceptedByName = acceptedByName ?? string.Empty;
        SectorId = sectorId;
    }

    public WarContractView ToView() => new WarContractView(Id, Side, Kind, TargetZoneId, Title, Detail,
        TargetName, X, Z, RadiusM, Money, Xp, Progress, ExpiresAt, Status, AcceptedByName, AcceptedByPlayerId, SectorId);
}

internal sealed class BattleGroup
{
    public int Id { get; }
    public byte Side { get; set; }
    public string Name { get; set; }
    public WarGroupTemplate Template { get; set; }
    /// <summary>The zone the physical road column holds, takes, or stages at.</summary>
    public int TargetZoneId { get; set; }
    /// <summary>Strategic sector assigned to this group (0 = unassigned).</summary>
    public int AssignedSectorId { get; set; }
    public WarSectorOrderKind SectorOrder { get; set; }
    public WarGroupMission Mission { get; set; }
    public WarGroupStance Stance { get; set; }
    public float Readiness { get; set; }
    public int AliveCount { get; set; }
    public int MaxCount { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public float HeadingDeg { get; set; }
    public int LeaderUnitId { get; set; }
    /// <summary>The AI's to move, merge or drop. False for a group that a player raised or gave a sector order.</summary>
    public bool IsAutoAdopted { get; set; }
    /// <summary>Host only: came out of a save and has to find its vehicles again.</summary>
    public bool Restored { get; set; }
    public bool IsSettledHold { get; set; }
    public byte SpottedByMask { get; set; }
    public float EmptySinceGameTime { get; set; } = -1f;
    public int[] UnitIds { get; set; }
    public string[] NeededVehicleKeys { get; set; }

    /// <summary>What the group is doing now; set by the steerer on the host.</summary>
    public WarGroupActivity Activity { get; set; }
    /// <summary>Where the group is heading; (0, 0) = nowhere.</summary>
    public float DestX { get; set; }
    public float DestZ { get; set; }

    // Host only, set by the AI/controller for the steerer.
    public int RoadId { get; set; }
    public int Lane { get; set; }
    public bool GoesIn { get; set; }

    // Host only, refreshed by the steerer.
    public float Power { get; set; }
    public float EnemyPower { get; set; }
    public float ToGoM { get; set; }
    public int PendingSpawns { get; set; }

    public BattleGroup(
        int id,
        byte side,
        string name,
        WarGroupTemplate template,
        int targetZoneId = 0,
        WarGroupMission mission = WarGroupMission.Objective,
        WarGroupStance stance = WarGroupStance.Balanced,
        float readiness = 1f,
        int aliveCount = 0,
        int maxCount = 0,
        float x = 0f,
        float z = 0f,
        float headingDeg = 0f,
        int leaderUnitId = 0,
        bool isAutoAdopted = false,
        bool isSettledHold = false,
        byte spottedByMask = 0,
        int[] unitIds = null,
        string[] neededVehicleKeys = null,
        int assignedSectorId = 0,
        WarSectorOrderKind sectorOrder = WarSectorOrderKind.Garrison)
    {
        Id = id;
        Side = side;
        Name = string.IsNullOrWhiteSpace(name) ? $"{id} {template}" : name.Trim();
        Template = template;
        TargetZoneId = targetZoneId;
        AssignedSectorId = assignedSectorId;
        SectorOrder = sectorOrder;
        Mission = mission;
        Stance = stance;
        Readiness = Zone.Clamp01(readiness);
        UnitIds = unitIds ?? Array.Empty<int>();
        AliveCount = aliveCount > 0 ? aliveCount : UnitIds.Length;
        MaxCount = maxCount > 0 ? maxCount : Math.Max(AliveCount, 8);
        X = float.IsFinite(x) ? x : 0f;
        Z = float.IsFinite(z) ? z : 0f;
        HeadingDeg = float.IsFinite(headingDeg) ? headingDeg : 0f;
        LeaderUnitId = leaderUnitId;
        IsAutoAdopted = isAutoAdopted;
        IsSettledHold = isSettledHold;
        SpottedByMask = spottedByMask;
        NeededVehicleKeys = neededVehicleKeys ?? Array.Empty<string>();
    }

    public bool IsSpottedBy(byte viewerSide)
    {
        if (viewerSide == 0 || viewerSide == Side) return true;
        return viewerSide <= 8 && (SpottedByMask & (1 << (viewerSide - 1))) != 0;
    }

    public void SetSpottedBy(byte viewerSide, bool spotted)
    {
        if (viewerSide < 1 || viewerSide > 8) return;
        byte bit = (byte)(1 << (viewerSide - 1));
        if (spotted) SpottedByMask |= bit;
        else SpottedByMask &= (byte)~bit;
    }

    public WarGroupView ToView(byte viewerSide = 0)
    {
        bool redactEnemy = viewerSide != 0 && Side != viewerSide;
        int[] ids = !redactEnemy && UnitIds != null && UnitIds.Length > 0 ? (int[])UnitIds.Clone() : Array.Empty<int>();
        return new WarGroupView(
            Id,
            Side,
            Name,
            Template,
            redactEnemy ? 0 : TargetZoneId,
            redactEnemy ? WarGroupMission.Objective : Mission,
            redactEnemy ? WarGroupStance.Balanced : Stance,
            Readiness,
            AliveCount,
            MaxCount,
            X,
            Z,
            HeadingDeg,
            redactEnemy ? 0 : LeaderUnitId,
            IsAutoAdopted,
            IsSettledHold,
            SpottedByMask,
            ids,
            redactEnemy ? WarGroupActivity.Hold : Activity,
            redactEnemy ? 0f : DestX,
            redactEnemy ? 0f : DestZ,
            redactEnemy ? 0 : AssignedSectorId,
            redactEnemy ? WarSectorOrderKind.Garrison : SectorOrder);
    }
}

internal sealed class WarGeneral
{
    public int Id { get; }
    public byte Side { get; set; }
    public string Name { get; set; }
    public string RankTitle { get; set; }
    public WarCommanderTrait Trait { get; set; }
    public string BonusSummary { get; set; }
    public WarGeneralAttachmentKind PreferredRole { get; set; }
    public WarGeneralAttachmentKind AttachmentKind { get; set; }
    public int AttachmentTargetId { get; set; }
    public WarGeneralStatus Status { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public float DestX { get; set; }
    public float DestZ { get; set; }
    public float TransitEtaS { get; set; }
    public int PhysicalUnitId { get; set; }
    public byte SpottedByMask { get; set; }
    public float LastSpottedGameTime { get; set; }

    public bool IsAlive => Status != WarGeneralStatus.Kia;
    public bool IsInTransit => Status == WarGeneralStatus.InTransitRoad || Status == WarGeneralStatus.InTransitAir;

    public WarGeneral(
        int id,
        byte side,
        string name,
        string rankTitle,
        WarCommanderTrait trait,
        string bonusSummary,
        WarGeneralAttachmentKind preferredRole = WarGeneralAttachmentKind.Sector,
        WarGeneralAttachmentKind attachmentKind = WarGeneralAttachmentKind.Unassigned,
        int attachmentTargetId = 0,
        WarGeneralStatus status = WarGeneralStatus.Ready,
        float x = 0f,
        float z = 0f,
        float destX = 0f,
        float destZ = 0f,
        float transitEtaS = 0f,
        int physicalUnitId = 0,
        byte spottedByMask = 0,
        float lastSpottedGameTime = 0f)
    {
        Id = id;
        Side = side;
        Name = name ?? string.Empty;
        RankTitle = rankTitle ?? string.Empty;
        Trait = trait;
        BonusSummary = bonusSummary ?? string.Empty;
        PreferredRole = preferredRole;
        AttachmentKind = attachmentKind;
        AttachmentTargetId = attachmentTargetId;
        Status = status;
        X = float.IsFinite(x) ? x : 0f;
        Z = float.IsFinite(z) ? z : 0f;
        DestX = float.IsFinite(destX) ? destX : X;
        DestZ = float.IsFinite(destZ) ? destZ : Z;
        TransitEtaS = transitEtaS >= 0f && float.IsFinite(transitEtaS) ? transitEtaS : 0f;
        PhysicalUnitId = physicalUnitId;
        SpottedByMask = spottedByMask;
        LastSpottedGameTime = float.IsFinite(lastSpottedGameTime) ? lastSpottedGameTime : 0f;
    }

    public bool IsSpottedBy(byte viewerSide)
    {
        if (viewerSide < 1 || viewerSide > 8) return false;
        return (SpottedByMask & (1 << (viewerSide - 1))) != 0;
    }

    public void SetSpottedBy(byte viewerSide, bool spotted)
    {
        if (viewerSide < 1 || viewerSide > 8) return;
        byte bit = (byte)(1 << (viewerSide - 1));
        if (spotted) SpottedByMask |= bit;
        else SpottedByMask &= (byte)~bit;
    }

    public bool IsSpottedByAnyEnemy
    {
        get
        {
            byte ownBit = Side >= 1 && Side <= 8 ? (byte)(1 << (Side - 1)) : (byte)0;
            return (SpottedByMask & ~ownBit) != 0;
        }
    }

    public WarGeneralView ToView(byte viewerSide = 0)
    {
        bool redactEnemy = viewerSide != 0 && Side != viewerSide && !IsSpottedBy(viewerSide);
        return new WarGeneralView(
            Id,
            Side,
            Name,
            RankTitle,
            Trait,
            BonusSummary,
            redactEnemy ? WarGeneralAttachmentKind.Unassigned : AttachmentKind,
            redactEnemy ? 0 : AttachmentTargetId,
            Status,
            redactEnemy ? 0f : X,
            redactEnemy ? 0f : Z,
            redactEnemy ? 0f : TransitEtaS,
            redactEnemy ? 0 : PhysicalUnitId,
            IsSpottedByAnyEnemy);
    }
}
