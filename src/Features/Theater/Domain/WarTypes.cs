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
    /// <summary>The most towns one attack goes through.</summary>
    public const int MaxPathZones = 3;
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

    /// <summary>Towns that share a name also say in which part of the map they lie: "Vehicle Depot NE", the next one there "Vehicle Depot NE 2".</summary>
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

/// <summary>
/// One side's business with one town: hold it, or take it. Side and town are all that identifies it, so a capture
/// elsewhere never changes which objective a group, an order or a general belongs to.
/// </summary>
internal sealed class WarObjective
{
    public byte Side { get; }
    public int ZoneId { get; }
    public int Key => WarObjectiveKey.Of(Side, ZoneId);
    public WarObjectiveTask Task { get; set; }
    public WarDirective Directive { get; set; }
    public WarAggressiveness Aggressiveness { get; set; } = WarAggressiveness.Balanced;
    public string PlanSentence { get; set; } = string.Empty;
    /// <summary>After the death of its commander nobody plans here until then.</summary>
    public float FrozenUntilGameTime { get; set; }

    // The staff's last look.
    public float OwnPower { get; set; }
    public float EnemyPower { get; set; }
    public bool Pressed { get; set; }

    public bool HasOrders => !Directive.IsDefault || Aggressiveness != WarAggressiveness.Balanced;

    public WarObjective(byte side, int zoneId, WarObjectiveTask task = WarObjectiveTask.None)
    {
        Side = side;
        ZoneId = zoneId;
        Task = task;
    }
}

internal sealed class Offensive
{
    private int[] pathZoneIds;
    private int[] cachedSnapshotPath;

    public int Id { get; }
    public byte Side { get; set; }
    /// <summary>The towns on the way; the last one is the objective.</summary>
    public int[] PathZoneIds
    {
        get => pathZoneIds;
        set { pathZoneIds = value ?? Array.Empty<int>(); cachedSnapshotPath = null; }
    }
    public WarOffensivePhase Phase { get; set; }
    public float Progress { get; set; }
    public float BuildUpRemainingS { get; set; }
    public bool IsAirAssault { get; set; }
    public WarAttackWait Wait { get; set; }
    /// <summary>Share of the committed strength that stands at its start line, 0-1.</summary>
    public float Assembled { get; set; }

    public int GoalZoneId => pathZoneIds.Length > 0 ? pathZoneIds[pathZoneIds.Length - 1] : 0;

    public Offensive(int id, byte side, int[] pathZoneIds, WarOffensivePhase phase = WarOffensivePhase.BuildUp,
        float progress = 0f, float buildUpRemainingS = 0f, bool isAirAssault = false)
    {
        Id = id; Side = side; this.pathZoneIds = ValidatePath(pathZoneIds);
        Phase = phase; Progress = Zone.Clamp01(progress);
        BuildUpRemainingS = buildUpRemainingS >= 0f ? buildUpRemainingS : 0f; IsAirAssault = isAirAssault;
    }

    internal int[] GetSnapshotPathZoneIds()
    {
        if (cachedSnapshotPath != null) return cachedSnapshotPath;
        if (pathZoneIds.Length == 0) return cachedSnapshotPath = Array.Empty<int>();
        return cachedSnapshotPath = (int[])pathZoneIds.Clone();
    }

    private static int[] ValidatePath(int[] path)
    {
        if (path == null || path.Length == 0) return Array.Empty<int>();
        if (path.Length <= WarRules.MaxPathZones) return (int[])path.Clone();
        var trimmed = new int[WarRules.MaxPathZones]; Array.Copy(path, trimmed, trimmed.Length); return trimmed;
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
    public float Morale { get; set; } = 50f;
    public WarDoctrine Doctrine { get; set; }
    public WarSideCategoryState Production { get; } = new WarSideCategoryState();
    public WarSideEconomyState Economy { get; } = new WarSideEconomyState();
    public WarSideFocusState Focus { get; } = new WarSideFocusState();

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
        ulong acceptedByPlayerId = 0UL, string acceptedByName = "")
    {
        Id = id; Side = side; Kind = kind; TargetZoneId = targetZoneId; TargetLinkId = targetLinkId;
        SourceTag = sourceTag ?? string.Empty; Title = title ?? string.Empty; Detail = detail ?? string.Empty;
        TargetName = targetName ?? string.Empty; X = x; Z = z; RadiusM = radiusM > 0f ? radiusM : 2500f;
        Money = money; Xp = xp; ExpiresAt = expiresAt; Status = status; Progress = Zone.Clamp01(progress);
        AcceptedByPlayerId = acceptedByPlayerId; AcceptedByName = acceptedByName ?? string.Empty;
    }

    public WarContractView ToView() => new WarContractView(Id, Side, Kind, TargetZoneId, Title, Detail,
        TargetName, X, Z, RadiusM, Money, Xp, Progress, ExpiresAt, Status, AcceptedByName, AcceptedByPlayerId);
}

internal sealed class WarWorldEvent
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string PosterId { get; set; } = string.Empty;
    public byte TargetSide { get; set; }
    public float StartedAt { get; set; }
    public float EndsAt { get; set; }
    public WarWorldEventView ToView() => new WarWorldEventView(Id, Title, Summary, PosterId, TargetSide, StartedAt, EndsAt);
}

internal struct WarBattleFlare
{
    public float X, Z, UntilGameTime;
    public int ZoneId;
    public byte Side;
}

internal sealed class BattleGroup
{
    public int Id { get; }
    public byte Side { get; set; }
    public string Name { get; set; }
    public WarGroupTemplate Template { get; set; }
    /// <summary>The town the group holds, takes or waits in.</summary>
    public int TargetZoneId { get; set; }
    public WarGroupMission Mission { get; set; }
    public WarGroupStance Stance { get; set; }
    public float Readiness { get; set; }
    public int AliveCount { get; set; }
    public int MaxCount { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public float HeadingDeg { get; set; }
    public int LeaderUnitId { get; set; }
    /// <summary>The staff's to move, merge or drop. False for a group that a player raised or gave a task.</summary>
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

    // Host only, set by the general for the steerer.
    /// <summary>The road it holds in front of its town, or takes into a hostile one; 0 = the town itself.</summary>
    public int RoadId { get; set; }
    /// <summary>Its place among the groups with the same town and road.</summary>
    public int Lane { get; set; }
    /// <summary>The attack on its town has begun for it; until then it forms up on the road.</summary>
    public bool GoesIn { get; set; }

    // Host only, refreshed by the steerer for the general.
    /// <summary>Weighted strength of the living vehicles, on the same scale as known enemy strength.</summary>
    public float Power { get; set; }
    /// <summary>Known hostile ground strength around the group.</summary>
    public float EnemyPower { get; set; }
    /// <summary>Metres left to the ordered position.</summary>
    public float ToGoM { get; set; }
    /// <summary>Vehicles ordered for the group that are not on the map yet; a group with any is not empty.</summary>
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
        string[] neededVehicleKeys = null)
    {
        Id = id;
        Side = side;
        Name = string.IsNullOrWhiteSpace(name) ? $"{id} {template}" : name.Trim();
        Template = template;
        TargetZoneId = targetZoneId;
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
            redactEnemy ? 0f : DestZ);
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
        WarGeneralAttachmentKind preferredRole = WarGeneralAttachmentKind.Objective,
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

internal sealed class WarReconZone
{
    public byte ViewerSide { get; set; }
    public int ZoneId { get; }
    public int EstimatedUnitsMin { get; set; }
    public int EstimatedUnitsMax { get; set; }
    public float LastObservedGameTime { get; set; }
    public float Confidence01 { get; set; }
    public byte TrenchStage { get; set; }
    public byte UrbanTier { get; set; }
    public int IntactNests { get; set; }
    public int InitialNests { get; set; }

    public WarReconZone(
        byte viewerSide,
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
        ViewerSide = viewerSide;
        ZoneId = zoneId;
        EstimatedUnitsMin = Math.Max(0, estimatedUnitsMin);
        EstimatedUnitsMax = Math.Max(EstimatedUnitsMin, estimatedUnitsMax);
        LastObservedGameTime = float.IsFinite(lastObservedGameTime) ? lastObservedGameTime : 0f;
        Confidence01 = Zone.Clamp01(confidence01);
        TrenchStage = trenchStage;
        UrbanTier = urbanTier;
        IntactNests = Math.Max(0, intactNests);
        InitialNests = Math.Max(0, initialNests);
    }

    public WarReconZoneView ToView() => new WarReconZoneView(
        ZoneId,
        EstimatedUnitsMin,
        EstimatedUnitsMax,
        LastObservedGameTime,
        Confidence01,
        TrenchStage,
        UrbanTier,
        IntactNests,
        InitialNests);
}
