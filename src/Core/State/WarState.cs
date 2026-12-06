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

internal enum WarPosture : byte
{
    Hold = 0,
    Attack = 1,
    FallBack = 2,
}

internal enum WarAggressiveness : byte
{
    Careful = 0,
    Balanced = 1,
    Rush = 2,
}

internal enum WarRegimentRole : byte
{
    Line = 0,
    Strike = 1,
    Reserve = 2,
}

internal enum WarOffensivePhase : byte
{
    BuildUp = 0,
    Attack = 1,
    Exhausted = 2,
    Cooldown = 3,
}

internal enum WarEffectTargetKind : byte
{
    Side = 0,
    Zone = 1,
    Link = 2,
    Front = 3,
    Regiment = 4,
    Unit = 5,
}

internal enum WarEffectOp : byte
{
    Multiply = 0,
    Add = 1,
    Freeze = 2,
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

    public WarLinkView(
        int id,
        int zoneA,
        int zoneB,
        float lengthM,
        float supplyFlow,
        bool isSeaOrAirFallback,
        bool isContested,
        WarPoint[] roadPath)
    {
        Id = id;
        ZoneA = zoneA;
        ZoneB = zoneB;
        LengthM = lengthM;
        SupplyFlow = supplyFlow;
        IsSeaOrAirFallback = isSeaOrAirFallback;
        IsContested = isContested;
        RoadPath = roadPath ?? Array.Empty<WarPoint>();
    }
}

internal readonly struct WarFrontLineView
{
    public readonly int ComponentId;
    public readonly byte SideA;
    public readonly byte SideB;
    public readonly WarPoint[] Points;
    public readonly int[] LinkIds;

    public WarFrontLineView(int componentId, byte sideA, byte sideB, WarPoint[] points, int[] linkIds)
    {
        ComponentId = componentId;
        SideA = sideA;
        SideB = sideB;
        Points = points ?? Array.Empty<WarPoint>();
        LinkIds = linkIds ?? Array.Empty<int>();
    }
}

internal readonly struct WarFrontView
{
    public readonly int Id;
    public readonly int ComponentId;
    public readonly byte Side;
    public readonly WarPosture Posture;
    public readonly int CommanderId;
    public readonly int HqZoneId;
    public readonly WarAggressiveness Aggressiveness;
    public readonly string PlanSentence;
    public readonly int LinkCount;
    public readonly int RegimentCount;

    public WarFrontView(
        int id,
        int componentId,
        byte side,
        WarPosture posture,
        int commanderId,
        int hqZoneId,
        WarAggressiveness aggressiveness,
        string planSentence,
        int linkCount,
        int regimentCount)
    {
        Id = id;
        ComponentId = componentId;
        Side = side;
        Posture = posture;
        CommanderId = commanderId;
        HqZoneId = hqZoneId;
        Aggressiveness = aggressiveness;
        PlanSentence = planSentence ?? string.Empty;
        LinkCount = linkCount;
        RegimentCount = regimentCount;
    }
}

internal readonly struct WarRegimentView
{
    public readonly int Id;
    public readonly byte Side;
    public readonly int FrontId;
    public readonly WarRegimentRole Role;
    public readonly float Readiness;
    public readonly int ZoneId;
    public readonly int TargetFrontId;
    public readonly float EtaSeconds;
    public readonly int UnitCount;

    public WarRegimentView(
        int id,
        byte side,
        int frontId,
        WarRegimentRole role,
        float readiness,
        int zoneId,
        int targetFrontId,
        float etaSeconds,
        int unitCount)
    {
        Id = id;
        Side = side;
        FrontId = frontId;
        Role = role;
        Readiness = readiness;
        ZoneId = zoneId;
        TargetFrontId = targetFrontId;
        EtaSeconds = etaSeconds;
        UnitCount = unitCount;
    }
}

internal readonly struct WarOffensiveView
{
    public readonly int Id;
    public readonly byte Side;
    public readonly int FrontId;
    public readonly WarOffensivePhase Phase;
    public readonly float Progress;
    public readonly float BuildUpRemainingS;
    public readonly bool IsAirAssault;
    public readonly int[] PathZoneIds;

    public WarOffensiveView(
        int id,
        byte side,
        int frontId,
        WarOffensivePhase phase,
        float progress,
        float buildUpRemainingS,
        bool isAirAssault,
        int[] pathZoneIds)
    {
        Id = id;
        Side = side;
        FrontId = frontId;
        Phase = phase;
        Progress = progress;
        BuildUpRemainingS = buildUpRemainingS;
        IsAirAssault = isAirAssault;
        PathZoneIds = pathZoneIds ?? Array.Empty<int>();
    }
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

internal readonly struct WarSnapshotView
{
    public static readonly WarSnapshotView Empty = new WarSnapshotView(
        0,
        0f,
        Array.Empty<WarZoneView>(),
        Array.Empty<WarLinkView>(),
        Array.Empty<WarFrontLineView>(),
        Array.Empty<WarFrontView>(),
        Array.Empty<WarRegimentView>(),
        Array.Empty<WarOffensiveView>(),
        Array.Empty<WarEffectView>());

    public readonly int Revision;
    public readonly float GameTime;
    public readonly IReadOnlyList<WarZoneView> Zones;
    public readonly IReadOnlyList<WarLinkView> Links;
    public readonly IReadOnlyList<WarFrontLineView> FrontLines;
    public readonly IReadOnlyList<WarFrontView> Fronts;
    public readonly IReadOnlyList<WarRegimentView> Regiments;
    public readonly IReadOnlyList<WarOffensiveView> Offensives;
    public readonly IReadOnlyList<WarEffectView> Effects;

    public WarSnapshotView(
        int revision,
        float gameTime,
        IReadOnlyList<WarZoneView> zones,
        IReadOnlyList<WarLinkView> links,
        IReadOnlyList<WarFrontLineView> frontLines,
        IReadOnlyList<WarFrontView> fronts,
        IReadOnlyList<WarRegimentView> regiments,
        IReadOnlyList<WarOffensiveView> offensives,
        IReadOnlyList<WarEffectView> effects)
    {
        Revision = revision;
        GameTime = gameTime;
        Zones = zones ?? Array.Empty<WarZoneView>();
        Links = links ?? Array.Empty<WarLinkView>();
        FrontLines = frontLines ?? Array.Empty<WarFrontLineView>();
        Fronts = fronts ?? Array.Empty<WarFrontView>();
        Regiments = regiments ?? Array.Empty<WarRegimentView>();
        Offensives = offensives ?? Array.Empty<WarOffensiveView>();
        Effects = effects ?? Array.Empty<WarEffectView>();
    }
}

internal static class WarState
{
    public delegate bool TryGetZoneHandler(int zoneId, out WarZoneView zone);
    public delegate bool TryGetPoolHandler(byte side, out WarPoolView pool);

    private static Func<bool> available;
    private static Func<int> revision;
    private static Func<float> gameTime;
    private static Func<WarSnapshotView> snapshot;
    private static TryGetZoneHandler tryGetZone;
    private static TryGetPoolHandler tryGetPool;
    private static Action resetScene;

    public static bool Available => available != null && available();
    public static int Revision => revision != null ? revision() : 0;
    public static float GameTime => gameTime != null ? gameTime() : 0f;
    public static WarSnapshotView Snapshot => snapshot != null ? snapshot() : WarSnapshotView.Empty;

    public static bool TryGetZone(int zoneId, out WarZoneView zone)
    {
        if (tryGetZone != null) return tryGetZone(zoneId, out zone);
        zone = default;
        return false;
    }

    public static bool TryGetPool(byte side, out WarPoolView pool)
    {
        if (tryGetPool != null) return tryGetPool(side, out pool);
        pool = default;
        return false;
    }

    public static void Bind(
        Func<bool> onAvailable,
        Func<int> onRevision,
        Func<float> onGameTime,
        Func<WarSnapshotView> onSnapshot,
        TryGetZoneHandler onTryGetZone,
        TryGetPoolHandler onTryGetPool,
        Action onResetScene = null)
    {
        available = onAvailable;
        revision = onRevision;
        gameTime = onGameTime;
        snapshot = onSnapshot;
        tryGetZone = onTryGetZone;
        tryGetPool = onTryGetPool;
        resetScene = onResetScene;
    }

    public static void Unbind()
    {
        available = null;
        revision = null;
        gameTime = null;
        snapshot = null;
        tryGetZone = null;
        tryGetPool = null;
        resetScene = null;
    }

    public static void ResetForScene() => resetScene?.Invoke();

    public static void ClearBindings() => Unbind();
}
