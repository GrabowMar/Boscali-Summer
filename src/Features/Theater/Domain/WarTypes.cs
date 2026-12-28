using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal static class WarRules
{
    public const float CaptureHoldMargin = 0.15f;
    public const float CaptureHoldSecondsThreshold = 12f;
    public const float MinFrontRatioBothPositive = 0.08f;
    public const float MaxFrontRatioBothPositive = 0.92f;
    public const float MinFrontRatioOneZero = 0.05f;
    public const float MaxFrontRatioOneZero = 0.95f;
    public const float DefaultZoneRadiusM = 1500f;
    public const float MinLinkWingHalfSpanM = 900f;
    public const float MaxLinkWingHalfSpanM = 3600f;
    public const float LinkWingLengthFraction = 0.18f;
    public const float StrengthChangeEpsilon = 0.002f;
    public const int MaxFrontControlPoints = 20;
    public const int MaxBrigadesPerSide = 32; // PHASE-2C-REMOVE
    public const int MaxGroupsPerSide = 48;
    public const int MaxVehiclesPerGroup = 24;
    public const int MinAutoAdoptClusterSize = 4;
    public const float AutoAdoptClusterRadiusM = 2400f;
    public const float FrontRatioEmaAlpha = 0.20f;
    public const float FrontRatioDeadband = 0.08f;
    public const float FrontAnchorMinShiftM = 120f;
    /// <summary>Troops that hold a line stand this far behind it, so two holding sides face each other at twice that.</summary>
    public const float FrontStandoffM = 900f;
    public const float FrontReachM = 3000f;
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
    public float SmoothedFrontRatio { get; set; } = 0.5f;
    public float CommittedFrontRatio { get; set; } = 0.5f;
    /// <summary>Host only: where the battle groups on the road put the line; NaN until the first look.</summary>
    public float HeldRatio { get; set; } = float.NaN;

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

internal sealed class Front
{
    public WarDirective Directive { get; set; }
    public int Id { get; }
    public byte Side { get; }
    public int ComponentId { get; }
    public int[] LinkIds { get; set; }
    public int[] RegimentIds { get; set; } // PHASE-2C-REMOVE
    public int[] GroupIds { get; set; }
    public int UnitCount { get; set; }
    public float FacingX { get; set; }
    public float FacingZ { get; set; }
    public WarPosture Posture { get; set; }
    public int CommanderId { get; set; }
    public int HqZoneId { get; set; }
    public WarAggressiveness Aggressiveness { get; set; }
    public string PlanSentence { get; set; }
    public string CommanderName { get; set; }
    public WarCommanderTrait CommanderTrait { get; set; }
    public bool HqAlive { get; set; }
    public float FrozenUntilGameTime { get; set; }
    public bool IsPlayerDrawn { get; set; }
    public bool IsFallbackLine { get; set; }
    public WarPoint[] ControlPoints { get; set; }
    public int AssignedGeneralId { get; set; }
    public float EntrenchAvg01 { get; set; }
    public bool ExecutePlan { get; set; }

    public Front(int id, byte side, int componentId, int[] linkIds = null, int[] regimentIds = null,
        WarPosture posture = WarPosture.Hold, int commanderId = 0, int hqZoneId = 0,
        WarAggressiveness aggressiveness = WarAggressiveness.Balanced, string planSentence = "",
        string commanderName = "", WarCommanderTrait commanderTrait = WarCommanderTrait.None,
        bool hqAlive = true, float frozenUntilGameTime = 0f,
        bool isPlayerDrawn = false, bool isFallbackLine = false, WarPoint[] controlPoints = null,
        int assignedGeneralId = 0, float entrenchAvg01 = 0f, bool executePlan = true)
    {
        Id = id; Side = side; ComponentId = componentId;
        LinkIds = linkIds ?? Array.Empty<int>(); RegimentIds = regimentIds ?? Array.Empty<int>();
        GroupIds = Array.Empty<int>();
        Posture = posture; CommanderId = commanderId; HqZoneId = hqZoneId; Aggressiveness = aggressiveness;
        PlanSentence = planSentence ?? string.Empty; CommanderName = commanderName ?? string.Empty;
        CommanderTrait = commanderTrait; HqAlive = hqAlive;
        FrozenUntilGameTime = frozenUntilGameTime >= 0f ? frozenUntilGameTime : 0f;
        IsPlayerDrawn = isPlayerDrawn;
        IsFallbackLine = isFallbackLine;
        ControlPoints = ClampControlPoints(controlPoints);
        AssignedGeneralId = assignedGeneralId;
        EntrenchAvg01 = Zone.Clamp01(entrenchAvg01);
        ExecutePlan = executePlan;
    }

    internal static WarPoint[] ClampControlPoints(WarPoint[] pts)
    {
        if (pts == null || pts.Length == 0) return Array.Empty<WarPoint>();
        int len = Math.Min(pts.Length, WarRules.MaxFrontControlPoints);
        var copy = new WarPoint[len];
        Array.Copy(pts, copy, len);
        return copy;
    }
}

internal sealed class FrontLineComponent
{
    private WarPoint[] cachedSnapshotPoints;
    private int[] cachedSnapshotLinkIds;

    public int ComponentId { get; }
    public byte SideA { get; }
    public byte SideB { get; }
    public int[] LinkIds { get; }
    public (float X, float Z)[] Points { get; }

    public FrontLineComponent(int componentId, byte sideA, byte sideB, int[] linkIds, (float X, float Z)[] points)
    {
        ComponentId = componentId; SideA = sideA; SideB = sideB;
        LinkIds = linkIds ?? Array.Empty<int>(); Points = points ?? Array.Empty<(float X, float Z)>();
    }

    internal WarPoint[] GetSnapshotPoints()
    {
        if (cachedSnapshotPoints != null) return cachedSnapshotPoints;
        if (Points.Length == 0) return cachedSnapshotPoints = Array.Empty<WarPoint>();
        var pts = new WarPoint[Points.Length];
        for (int p = 0; p < Points.Length; p++) pts[p] = new WarPoint(Points[p].X, Points[p].Z);
        return cachedSnapshotPoints = pts;
    }

    internal int[] GetSnapshotLinkIds()
    {
        if (cachedSnapshotLinkIds != null) return cachedSnapshotLinkIds;
        if (LinkIds.Length == 0) return cachedSnapshotLinkIds = Array.Empty<int>();
        return cachedSnapshotLinkIds = (int[])LinkIds.Clone();
    }
}

internal sealed class Regiment
{
    public int Id { get; }
    public byte Side { get; set; }
    public int[] UnitIds { get; set; }
    public int FrontId { get; set; }
    public WarRegimentRole Role { get; set; }
    public float Readiness { get; set; }
    public int ZoneId { get; set; }
    public int TargetFrontId { get; set; }
    public float EtaSeconds { get; set; }

    public Regiment(int id, byte side, int frontId = 0, WarRegimentRole role = WarRegimentRole.Line,
        float readiness = 1f, int zoneId = 0, int targetFrontId = 0, float etaSeconds = 0f, int[] unitIds = null)
    {
        Id = id; Side = side; FrontId = frontId; Role = role;
        Readiness = Zone.Clamp01(readiness); ZoneId = zoneId; TargetFrontId = targetFrontId;
        EtaSeconds = etaSeconds >= 0f ? etaSeconds : 0f; UnitIds = unitIds ?? Array.Empty<int>();
    }
}

internal sealed class Offensive
{
    private int[] pathZoneIds;
    private int[] cachedSnapshotPath;

    public int Id { get; }
    public byte Side { get; set; }
    public int FrontId { get; set; }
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

    public Offensive(int id, byte side, int frontId, int[] pathZoneIds, WarOffensivePhase phase = WarOffensivePhase.BuildUp,
        float progress = 0f, float buildUpRemainingS = 0f, bool isAirAssault = false)
    {
        Id = id; Side = side; FrontId = frontId; this.pathZoneIds = ValidatePath(pathZoneIds);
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
        if (path.Length <= 3) return (int[])path.Clone();
        var trimmed = new int[3]; Array.Copy(path, trimmed, 3); return trimmed;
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
    public int TargetFrontId { get; set; }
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

    public WarContract(int id, byte side, WarContractKind kind, int targetZoneId, int targetFrontId, int targetLinkId,
        string sourceTag, string title, string detail, string targetName, float x, float z, float radiusM,
        int money, int xp, float expiresAt, WarContractStatus status = WarContractStatus.Offered, float progress = 0f,
        ulong acceptedByPlayerId = 0UL, string acceptedByName = "")
    {
        Id = id; Side = side; Kind = kind; TargetZoneId = targetZoneId; TargetFrontId = targetFrontId; TargetLinkId = targetLinkId;
        SourceTag = sourceTag ?? string.Empty; Title = title ?? string.Empty; Detail = detail ?? string.Empty;
        TargetName = targetName ?? string.Empty; X = x; Z = z; RadiusM = radiusM > 0f ? radiusM : 2500f;
        Money = money; Xp = xp; ExpiresAt = expiresAt; Status = status; Progress = Zone.Clamp01(progress);
        AcceptedByPlayerId = acceptedByPlayerId; AcceptedByName = acceptedByName ?? string.Empty;
    }

    public WarContractView ToView() => new WarContractView(Id, Side, Kind, TargetZoneId, TargetFrontId, Title, Detail,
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

/// <summary>
/// Legacy ground formation with template, front, mission and vehicle list that the running war no longer creates; brigade
/// deploy and command orders are passed on to battle groups instead.
/// </summary>
internal sealed class Brigade
{
    public int Id { get; }
    public byte Side { get; set; }
    public string Name { get; set; }
    public WarBrigadeTemplate Template { get; set; }
    public int FrontId { get; set; }
    public int TargetZoneId { get; set; }
    public int TargetLinkId { get; set; }
    public WarBrigadeMission Mission { get; set; }
    public WarBrigadeStance Stance { get; set; }
    public float Readiness { get; set; }
    public int AliveCount { get; set; }
    public int MaxCount { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public float MicroTargetX { get; set; }
    public float MicroTargetZ { get; set; }
    public bool HasMicroOrder { get; set; }
    public int FocusUnitId { get; set; }
    public float EtaSeconds { get; set; }
    public bool IsAutoAdopted { get; set; }
    public int[] UnitIds { get; set; }
    public string[] NeededVehicleKeys { get; set; }

    public Brigade(
        int id,
        byte side,
        string name,
        WarBrigadeTemplate template,
        int frontId = 0,
        int targetZoneId = 0,
        int targetLinkId = 0,
        WarBrigadeMission mission = WarBrigadeMission.Frontline,
        WarBrigadeStance stance = WarBrigadeStance.Balanced,
        float readiness = 1f,
        int aliveCount = 0,
        int maxCount = 0,
        float x = 0f,
        float z = 0f,
        float microTargetX = 0f,
        float microTargetZ = 0f,
        bool hasMicroOrder = false,
        int focusUnitId = 0,
        float etaSeconds = 0f,
        bool isAutoAdopted = false,
        int[] unitIds = null,
        string[] neededVehicleKeys = null)
    {
        Id = id;
        Side = side;
        Name = string.IsNullOrWhiteSpace(name) ? WarBrigadeCatalog.BuildDefaultBrigadeName(template, id) : name.Trim();
        Template = template;
        FrontId = frontId;
        TargetZoneId = targetZoneId;
        TargetLinkId = targetLinkId;
        Mission = mission;
        Stance = stance;
        Readiness = Zone.Clamp01(readiness);
        UnitIds = unitIds ?? Array.Empty<int>();
        AliveCount = aliveCount > 0 ? aliveCount : UnitIds.Length;
        MaxCount = maxCount > 0 ? maxCount : Math.Max(AliveCount, WarBrigadeCatalog.GetTotalUnitCount(template, side));
        X = float.IsFinite(x) ? x : 0f;
        Z = float.IsFinite(z) ? z : 0f;
        MicroTargetX = float.IsFinite(microTargetX) ? microTargetX : 0f;
        MicroTargetZ = float.IsFinite(microTargetZ) ? microTargetZ : 0f;
        HasMicroOrder = hasMicroOrder;
        FocusUnitId = focusUnitId;
        EtaSeconds = etaSeconds >= 0f && float.IsFinite(etaSeconds) ? etaSeconds : 0f;
        IsAutoAdopted = isAutoAdopted;
        NeededVehicleKeys = neededVehicleKeys ?? Array.Empty<string>();
    }

    public WarBrigadeView ToView()
    {
        int[] ids = UnitIds != null && UnitIds.Length > 0 ? (int[])UnitIds.Clone() : Array.Empty<int>();
        return new WarBrigadeView(
            Id, Side, Name, Template, FrontId, TargetZoneId, TargetLinkId,
            Mission, Stance, Readiness, AliveCount, MaxCount, X, Z,
            MicroTargetX, MicroTargetZ, HasMicroOrder, FocusUnitId, EtaSeconds, IsAutoAdopted, ids);
    }
}

/// <summary>
/// A company-sized group of ground vehicles on the war map: its members, front, mission, stance, readiness, destination and
/// which sides have spotted it.
/// </summary>
internal sealed class BattleGroup
{
    public int Id { get; }
    public byte Side { get; set; }
    public string Name { get; set; }
    public WarGroupTemplate Template { get; set; }
    public int FrontId { get; set; }
    public int FrontSlotIndex { get; set; } = -1;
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
        int frontId = 0,
        int frontSlotIndex = -1,
        int targetZoneId = 0,
        WarGroupMission mission = WarGroupMission.Frontline,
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
        FrontId = frontId;
        FrontSlotIndex = frontSlotIndex;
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
            redactEnemy ? 0 : FrontId,
            redactEnemy ? -1 : FrontSlotIndex,
            redactEnemy ? 0 : TargetZoneId,
            redactEnemy ? WarGroupMission.Frontline : Mission,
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

/// <summary>
/// A named commander on the war map: rank, trait, the front, factory, city or HQ he is attached to, his journey there, and
/// whether the enemy has spotted him or he is dead.
/// </summary>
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
        WarGeneralAttachmentKind preferredRole = WarGeneralAttachmentKind.Front,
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
