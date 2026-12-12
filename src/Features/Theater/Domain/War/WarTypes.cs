using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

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
    public int[] RegimentIds { get; set; }
    public WarPosture Posture { get; set; }
    public int CommanderId { get; set; }
    public int HqZoneId { get; set; }
    public WarAggressiveness Aggressiveness { get; set; }
    public string PlanSentence { get; set; }
    public string CommanderName { get; set; }
    public WarCommanderTrait CommanderTrait { get; set; }
    public bool HqAlive { get; set; }
    public float FrozenUntilGameTime { get; set; }

    public Front(int id, byte side, int componentId, int[] linkIds = null, int[] regimentIds = null,
        WarPosture posture = WarPosture.Hold, int commanderId = 0, int hqZoneId = 0,
        WarAggressiveness aggressiveness = WarAggressiveness.Balanced, string planSentence = "",
        string commanderName = "", WarCommanderTrait commanderTrait = WarCommanderTrait.None,
        bool hqAlive = true, float frozenUntilGameTime = 0f)
    {
        Id = id; Side = side; ComponentId = componentId;
        LinkIds = linkIds ?? Array.Empty<int>(); RegimentIds = regimentIds ?? Array.Empty<int>();
        Posture = posture; CommanderId = commanderId; HqZoneId = hqZoneId; Aggressiveness = aggressiveness;
        PlanSentence = planSentence ?? string.Empty; CommanderName = commanderName ?? string.Empty;
        CommanderTrait = commanderTrait; HqAlive = hqAlive;
        FrozenUntilGameTime = frozenUntilGameTime >= 0f ? frozenUntilGameTime : 0f;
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

internal sealed class WarCabinetChoice
{
    public string Label { get; set; }
    public string Summary { get; set; }
    public Effect[] Effects { get; set; }
    public WarCabinetChoice(string label, string summary, Effect[] effects = null)
    { Label = label ?? string.Empty; Summary = summary ?? string.Empty; Effects = effects ?? Array.Empty<Effect>(); }
}

internal sealed class WarCabinetCard
{
    public int Serial { get; set; }
    public WarCabinetCardKind Kind { get; set; }
    public byte Side { get; set; }
    public string Title { get; set; }
    public string Prompt { get; set; }
    public string ArtKey { get; set; }
    public float ExpiresAt { get; set; }
    public int DefaultChoice { get; set; }
    public int ChosenIndex { get; set; } = -1;
    public string ChosenBy { get; set; } = string.Empty;
    public WarCabinetChoice[] Choices { get; set; } = Array.Empty<WarCabinetChoice>();

    public WarCabinetCardView ToView()
    {
        var list = new WarCabinetChoiceView[Choices.Length];
        for (int i = 0; i < Choices.Length; i++) list[i] = new WarCabinetChoiceView(Choices[i].Label, Choices[i].Summary);
        return new WarCabinetCardView(Serial, Kind, Side, Title, Prompt, ArtKey, ExpiresAt, DefaultChoice, ChosenIndex, ChosenBy, list);
    }
}

internal sealed class WarSideState
{
    public byte Side { get; }
    public float Morale { get; set; } = 50f;
    public WarDoctrine Doctrine { get; set; }
    public WarCabinetCard ActiveCard { get; set; }
    public float LastCardAt { get; set; } = -999f;
    public WarSideState(byte side) => Side = side;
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
