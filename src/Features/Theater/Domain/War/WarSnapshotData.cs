using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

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
}

internal struct WarFrontSnapshot
{
    public int Id;
    public byte Side;
    public int ComponentId;
    public int[] LinkIds;
    public int[] RegimentIds;
    public WarPosture Posture;
    public int CommanderId;
    public int HqZoneId;
    public WarAggressiveness Aggressiveness;
    public string PlanSentence;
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
    public int Revision;
    public float GameTime;
    public WarZoneSnapshot[] Zones = Array.Empty<WarZoneSnapshot>();
    public WarLinkSnapshot[] Links = Array.Empty<WarLinkSnapshot>();
    public WarFrontSnapshot[] Fronts = Array.Empty<WarFrontSnapshot>();
    public WarRegimentSnapshot[] Regiments = Array.Empty<WarRegimentSnapshot>();
    public WarOffensiveSnapshot[] Offensives = Array.Empty<WarOffensiveSnapshot>();
    public WarPoolSnapshot[] Pools = Array.Empty<WarPoolSnapshot>();
    public WarEffectSnapshot[] Effects = Array.Empty<WarEffectSnapshot>();
}

internal struct WarZoneDelta
{
    public int ZoneId;
    public byte Owner;
    public float Strength;
    public float Supply;
    public float CaptureHoldSeconds;
    public byte CandidateOwner;
}

internal struct WarLinkDelta
{
    public int LinkId;
    public float SupplyFlow;
}

internal sealed class WarModelDelta
{
    public int BaseRevision;
    public int NewRevision;
    public float GameTime;
    public WarZoneDelta[] ZoneDeltas = Array.Empty<WarZoneDelta>();
    public WarLinkDelta[] LinkDeltas = Array.Empty<WarLinkDelta>();
    public WarPoolSnapshot[] Pools = Array.Empty<WarPoolSnapshot>();
    public bool EffectsChanged;
    public WarEffectSnapshot[] Effects = Array.Empty<WarEffectSnapshot>();
    public bool FrontsChanged;
    public WarFrontSnapshot[] Fronts = Array.Empty<WarFrontSnapshot>();
}
