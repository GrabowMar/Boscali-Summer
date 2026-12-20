using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>
/// Pure C# domain model for a multi-ship fixed-wing or helicopter air formation package.
/// Contains zero Unity/game types so BoscaliSummer.Tests can compile and test it offline.
/// </summary>
internal sealed class WarAirPackage
{
    public int Id { get; }
    public byte Side { get; set; }
    public string Callsign { get; set; }
    public WarAirPackageKind Kind { get; set; }
    public WarAirPhase Phase { get; set; }
    public string FormationId { get; set; }
    public bool IsRotary { get; set; }
    public int TargetFrontId { get; set; }
    public int TargetZoneId { get; set; }
    public int BaseZoneId { get; set; }
    public int PlannedCount { get; set; }
    public int AliveCount { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public float HeadingDeg { get; set; }
    public float TargetX { get; set; }
    public float TargetZ { get; set; }
    public float AltitudeM { get; set; }
    public int LeaderUnitId { get; set; }
    public int[] UnitIds { get; set; }
    public byte SpottedByMask { get; set; }
    public bool PlayerOrdered { get; set; }
    public float CreatedAtGameTime { get; set; }
    public float MissionDeadlineGameTime { get; set; }

    public WarAirPackage(
        int id,
        byte side,
        string callsign,
        WarAirPackageKind kind,
        string formationId,
        bool isRotary,
        int targetFrontId = 0,
        int targetZoneId = 0,
        int baseZoneId = 0,
        int plannedCount = 4,
        int aliveCount = 0,
        WarAirPhase phase = WarAirPhase.Launching,
        float x = 0f,
        float z = 0f,
        float headingDeg = 0f,
        float targetX = 0f,
        float targetZ = 0f,
        float altitudeM = 2000f,
        int leaderUnitId = 0,
        int[] unitIds = null,
        byte spottedByMask = 0,
        bool playerOrdered = false,
        float createdAtGameTime = 0f,
        float missionDeadlineGameTime = 0f)
    {
        Id = id;
        Side = side;
        Callsign = string.IsNullOrWhiteSpace(callsign) ? $"FLIGHT {id}" : callsign.Trim();
        Kind = kind;
        FormationId = string.IsNullOrWhiteSpace(formationId) ? (isRotary ? "staggered-trail" : "fluid-four") : formationId;
        IsRotary = isRotary;
        TargetFrontId = targetFrontId;
        TargetZoneId = targetZoneId;
        BaseZoneId = baseZoneId;
        PlannedCount = Math.Clamp(plannedCount, 1, 6);
        UnitIds = unitIds ?? Array.Empty<int>();
        AliveCount = aliveCount > 0 ? aliveCount : UnitIds.Length;
        Phase = phase;
        X = float.IsFinite(x) ? x : 0f;
        Z = float.IsFinite(z) ? z : 0f;
        HeadingDeg = float.IsFinite(headingDeg) ? headingDeg : 0f;
        TargetX = float.IsFinite(targetX) ? targetX : X;
        TargetZ = float.IsFinite(targetZ) ? targetZ : Z;
        AltitudeM = float.IsFinite(altitudeM) && altitudeM > 0f ? altitudeM : (isRotary ? 120f : 2200f);
        LeaderUnitId = leaderUnitId;
        SpottedByMask = spottedByMask;
        PlayerOrdered = playerOrdered;
        CreatedAtGameTime = float.IsFinite(createdAtGameTime) ? createdAtGameTime : 0f;
        MissionDeadlineGameTime = float.IsFinite(missionDeadlineGameTime) ? missionDeadlineGameTime : 0f;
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

    public WarAirPackageView ToView(byte viewerSide = 0)
    {
        bool redactEnemy = viewerSide != 0 && Side != viewerSide;
        return new WarAirPackageView(
            Id,
            Side,
            redactEnemy ? "HOSTILE FLIGHT" : Callsign,
            Kind,
            Phase,
            redactEnemy ? string.Empty : FormationId,
            IsRotary,
            redactEnemy ? 0 : TargetFrontId,
            redactEnemy ? 0 : TargetZoneId,
            redactEnemy ? 0 : BaseZoneId,
            AliveCount,
            PlannedCount,
            X,
            Z,
            HeadingDeg,
            redactEnemy ? 0f : TargetX,
            redactEnemy ? 0f : TargetZ,
            redactEnemy ? 0 : LeaderUnitId,
            !redactEnemy && PlayerOrdered,
            SpottedByMask);
    }
}

internal sealed class WarAirDoctrineState
{
    public byte Side { get; }
    public WarAirPriority Priority { get; set; } = WarAirPriority.Balanced;
    public WarFormationSize FormationSize { get; set; } = WarFormationSize.Flight4;

    public WarAirDoctrineState(byte side)
    {
        Side = side;
    }
}
