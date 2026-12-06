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

    public Zone(
        int id,
        string name,
        WarZoneKind kind,
        float x,
        float z,
        byte owner = 0,
        float strength = 0.5f,
        float supply = 1f,
        float radiusM = WarRules.DefaultZoneRadiusM,
        int[] linkIds = null,
        float captureHoldSeconds = 0f,
        byte candidateOwner = 0)
    {
        Id = id;
        Name = name ?? string.Empty;
        Kind = kind;
        X = x;
        Z = z;
        RadiusM = radiusM > 0f ? radiusM : WarRules.DefaultZoneRadiusM;
        Owner = owner;
        Strength = Clamp01(strength);
        Supply = Clamp01(supply);
        LinkIds = linkIds ?? Array.Empty<int>();
        CaptureHoldSeconds = captureHoldSeconds >= 0f ? captureHoldSeconds : 0f;
        CandidateOwner = candidateOwner;
    }

    internal static float Clamp01(float v) =>
        float.IsNaN(v) || float.IsInfinity(v) ? 0f : v < 0f ? 0f : v > 1f ? 1f : v;
}

internal sealed class Link
{
    public int Id { get; }
    public int ZoneA { get; }
    public int ZoneB { get; }
    public (float X, float Z)[] RoadPath { get; set; }
    public float LengthM { get; set; }
    public float SupplyFlow { get; set; }
    public bool IsSeaOrAirFallback { get; set; }

    public Link(
        int id,
        int zoneA,
        int zoneB,
        (float X, float Z)[] roadPath = null,
        float lengthM = 0f,
        float supplyFlow = 1f,
        bool isSeaOrAirFallback = false)
    {
        Id = id;
        ZoneA = zoneA;
        ZoneB = zoneB;
        RoadPath = roadPath ?? Array.Empty<(float X, float Z)>();
        LengthM = lengthM > 0f ? lengthM : 0f;
        SupplyFlow = Zone.Clamp01(supplyFlow);
        IsSeaOrAirFallback = isSeaOrAirFallback;
    }
}

internal sealed class Front
{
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

    public Front(
        int id,
        byte side,
        int componentId,
        int[] linkIds = null,
        int[] regimentIds = null,
        WarPosture posture = WarPosture.Hold,
        int commanderId = 0,
        int hqZoneId = 0,
        WarAggressiveness aggressiveness = WarAggressiveness.Balanced,
        string planSentence = "")
    {
        Id = id;
        Side = side;
        ComponentId = componentId;
        LinkIds = linkIds ?? Array.Empty<int>();
        RegimentIds = regimentIds ?? Array.Empty<int>();
        Posture = posture;
        CommanderId = commanderId;
        HqZoneId = hqZoneId;
        Aggressiveness = aggressiveness;
        PlanSentence = planSentence ?? string.Empty;
    }
}

internal sealed class FrontLineComponent
{
    public int ComponentId { get; }
    public byte SideA { get; }
    public byte SideB { get; }
    public int[] LinkIds { get; }
    public (float X, float Z)[] Points { get; }

    public FrontLineComponent(
        int componentId,
        byte sideA,
        byte sideB,
        int[] linkIds,
        (float X, float Z)[] points)
    {
        ComponentId = componentId;
        SideA = sideA;
        SideB = sideB;
        LinkIds = linkIds ?? Array.Empty<int>();
        Points = points ?? Array.Empty<(float X, float Z)>();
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

    public Regiment(
        int id,
        byte side,
        int frontId = 0,
        WarRegimentRole role = WarRegimentRole.Line,
        float readiness = 1f,
        int zoneId = 0,
        int targetFrontId = 0,
        float etaSeconds = 0f,
        int[] unitIds = null)
    {
        Id = id;
        Side = side;
        FrontId = frontId;
        Role = role;
        Readiness = Zone.Clamp01(readiness);
        ZoneId = zoneId;
        TargetFrontId = targetFrontId;
        EtaSeconds = etaSeconds >= 0f ? etaSeconds : 0f;
        UnitIds = unitIds ?? Array.Empty<int>();
    }
}

internal sealed class Offensive
{
    public int Id { get; }
    public byte Side { get; set; }
    public int FrontId { get; set; }
    public int[] PathZoneIds { get; set; }
    public WarOffensivePhase Phase { get; set; }
    public float Progress { get; set; }
    public float BuildUpRemainingS { get; set; }
    public bool IsAirAssault { get; set; }

    public Offensive(
        int id,
        byte side,
        int frontId,
        int[] pathZoneIds,
        WarOffensivePhase phase = WarOffensivePhase.BuildUp,
        float progress = 0f,
        float buildUpRemainingS = 0f,
        bool isAirAssault = false)
    {
        Id = id;
        Side = side;
        FrontId = frontId;
        PathZoneIds = ValidatePath(pathZoneIds);
        Phase = phase;
        Progress = Zone.Clamp01(progress);
        BuildUpRemainingS = buildUpRemainingS >= 0f ? buildUpRemainingS : 0f;
        IsAirAssault = isAirAssault;
    }

    private static int[] ValidatePath(int[] path)
    {
        if (path == null || path.Length == 0) return Array.Empty<int>();
        if (path.Length <= 3) return (int[])path.Clone();
        var trimmed = new int[3];
        Array.Copy(path, trimmed, 3);
        return trimmed;
    }
}

internal struct Pool
{
    public float Balance;
    public float IncomePerMin;
    public float SpentTotal;

    public Pool(float balance, float incomePerMin, float spentTotal)
    {
        Balance = balance;
        IncomePerMin = incomePerMin;
        SpentTotal = spentTotal;
    }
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

    public Effect(
        int id,
        string sourceId,
        WarEffectTargetKind targetKind,
        int targetId,
        string stat,
        WarEffectOp op,
        float factor,
        float untilGameTime,
        string label = "")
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
