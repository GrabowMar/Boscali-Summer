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
    public float EntrenchProgress;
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
    public string CommanderName;
    public WarCommanderTrait CommanderTrait;
    public bool HqAlive;
    public float FrozenUntilGameTime;
    public WarDirective Directive;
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
    public WarCabinetCardSnapshot Card;
}

internal struct WarCabinetChoiceSnapshot { public string Label, Summary; }

internal struct WarCabinetCardSnapshot
{
    public int Serial, DefaultChoice, ChosenIndex;
    public WarCabinetCardKind Kind;
    public byte Side;
    public string Title, Prompt, ArtKey, ChosenBy;
    public float ExpiresAt;
    public WarCabinetChoiceSnapshot[] Choices;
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

internal struct WarLinkDelta { public int LinkId; public float SupplyFlow, EntrenchProgress; }
internal struct WarRegimentDelta { public int RegimentId; public float Readiness, EtaSeconds; }
internal struct WarOffensiveDelta { public int OffensiveId; public WarOffensivePhase Phase; public float Progress, BuildUpRemainingS; }

internal sealed class WarModelDelta
{
    public int BaseRevision, NewRevision;
    public float GameTime;
    public WarZoneDelta[] ZoneDeltas = Array.Empty<WarZoneDelta>();
    public WarLinkDelta[] LinkDeltas = Array.Empty<WarLinkDelta>();
    public WarPoolSnapshot[] Pools = Array.Empty<WarPoolSnapshot>();
    public WarRegimentDelta[] RegimentDeltas = Array.Empty<WarRegimentDelta>();
    public WarOffensiveDelta[] OffensiveDeltas = Array.Empty<WarOffensiveDelta>();
    public bool EffectsChanged, FrontsChanged, SidesChanged, ContractsChanged, WorldEventChanged, FlaresChanged;
    public WarEffectSnapshot[] Effects = Array.Empty<WarEffectSnapshot>();
    public WarFrontSnapshot[] Fronts = Array.Empty<WarFrontSnapshot>();
    public WarSideSnapshot[] Sides = Array.Empty<WarSideSnapshot>();
    public WarContractSnapshot[] Contracts = Array.Empty<WarContractSnapshot>();
    public WarWorldEventSnapshot WorldEvent;
    public WarBattleFlare[] Flares = Array.Empty<WarBattleFlare>();
}
