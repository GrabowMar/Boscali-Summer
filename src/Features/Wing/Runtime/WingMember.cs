using System;
using System.Collections;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Everything the host remembers about one AI wingman: aircraft, pilot, formation brain, landing or recovery job, target,
/// threat missile, fuel state, perks and wing number.
/// </summary>
internal sealed class WingMember
{
    public readonly Aircraft Aircraft;
    public readonly PersistentID AircraftId;
    public readonly Pilot Pilot;
    public readonly FormationPilot Brain;

    public readonly RadarJammerPulser Jammer = new RadarJammerPulser();
    public float JamUntil = float.NaN;
    public readonly AircraftSensor Sensor = new AircraftSensor();
    public readonly AirframeProfile Profile;
    public readonly FaultGuard Faults = new FaultGuard();
    public WingFlightState State;

    public GroundPilot Ground;
    public RecoveryPilot Recovery;
    public RecoveryIntent PendingRecovery;
    public bool HasPendingRecovery, ReserveNow;

    public bool Flew;
    public readonly BingoMonitor Bingo = new BingoMonitor();
    public float BingoClock, BingoFieldAt;
    public float StoppedSince = float.NaN;
    public Airbase ListedAt;
    public float ListedUntil;
    public bool EjectBlocked;
    public bool PadHeld;

    public bool Engaged;
    public Unit AssignedTarget;
    public float NoTargetClock;
    public float TakenBackAt = float.NegativeInfinity;
    public float TargetLost;
    public Missile ThreatMissile;
    public FlarePacer Flares;
    public readonly FireCadence Cadence = new FireCadence();

    public SettlePilot Settle;
    public float RollTraceAt;
    public readonly TerrainFloor OwnFloor = new TerrainFloor();
    public PerkEffects Perks = PerkEffects.None;
    /// <summary>The <see cref="BaseBenefitState.Revision"/> these perks were worked out at, so a base's change refreshes them.</summary>
    public int BasePerkRevision = -1;
    public int Voice;
    public SettleJob Job;
    public Unit RescueTarget;
    public Unit StandingTarget;
    public WingMissileSeeker ThreatSeeker;
    public int ThreatSerial;
    public string LandingMode = "";
    public float LandingModeClock;
    public string ThreatSeekerType, ThreatChoice;
    public ControlOutput GroundOutput;
    public Action<GroundEventKind> GroundEventSink;
    public bool StopLogged;
    public Airbase BingoField;

    public int Id;
    public AircraftState Last;
    public double SampledAt = double.NaN, DrivenAt = double.NaN;
    public float NextConditionSample;
    public ClosureSample StationClosure;
    public WingFrame StationFrame;
    public int StationRevision, StationSlot;
    public float NearFloorY = float.NaN;
    public float NoFbwSeconds;
    public float SkywellClearUntil, SkywellLane;
    public bool Released;

    public readonly DamageWatch Damage = new DamageWatch();
    public WinchesterLatch Winchester;
    public float Ammo = 1f;
    public RadarGate RadarGate;

    public WingMember(Aircraft aircraft, int slot, AirframeProfile profile)
    {
        Aircraft = aircraft;
        AircraftId = aircraft.persistentID;
        Pilot = aircraft.pilots[0];
        Brain = new FormationPilot(slot, profile.Class);
        Profile = profile;
    }

    public int Seat;
    public int Number => Seat + 2;

    public bool OnGround => Ground != null && !Ground.Done;
    public bool Sendable => !Released && Alive && !OnGround && Recovery == null && Settle == null;
    public bool Alive => Aircraft != null && !Aircraft.disabled && !Aircraft.HasEjected() && Pilot != null && !Pilot.dead && !Pilot.ejected;
    public bool CanControl => CanControlPilot(Aircraft, Pilot);

    internal static bool CanControlPilot(Aircraft aircraft, Pilot pilot) =>
        aircraft != null && !aircraft.disabled && aircraft.IsServer && aircraft.LocalSim && aircraft.Player == null &&
        pilot != null && !pilot.dead && !pilot.ejected && !pilot.playerControlled &&
        ReferenceEquals(AircraftReadout.PrimaryPilot(aircraft), pilot) && ReferenceEquals(pilot.aircraft, aircraft) &&
        !ReferenceEquals(pilot.currentState, pilot.playerState);
}

internal sealed class FaultGuard
{
    public static int Limit = 3;
    public static float WindowSeconds = 10f;

    private readonly float[] times = new float[8];
    private int count;

    public bool Record(float time)
    {
        int limit = Math.Max(1, Math.Min(Limit, times.Length));
        if (count == limit)
        {
            for (int i = 1; i < count; i++) times[i - 1] = times[i];
            count--;
        }
        times[count++] = time;
        return count == limit && time - times[0] <= WindowSeconds;
    }
}

internal static class CountermeasureAccess
{
    private static bool warned;

    public static bool TryFindRadarJammer(CountermeasureManager manager, out int index, out string reason)
    {
        index = -1;
        reason = null;
        try
        {
            IList stations = AircraftReadout.Stations(manager);
            if (stations == null)
            {
                reason = "native countermeasure station list is unavailable";
                if (manager != null && !warned)
                {
                    warned = true;
                    WingLog.Logger?.LogWarning("Countermeasure station access unavailable; panic ECM support is disabled.");
                }
                return false;
            }
            for (int i = 0; i < stations.Count; i++)
            {
                if (!(AircraftReadout.FirstCountermeasure(stations[i]) is RadarJammer)) continue;
                index = i;
                return true;
            }
            return false;
        }
        catch (Exception e)
        {
            reason = e.GetType().Name + ": " + e.Message;
            return false;
        }
    }
}

/// <summary>Fires a wingman's radar jammer in short pulses for the ECM order, then restores the countermeasure the aircraft had selected.</summary>
internal sealed class RadarJammerPulser
{
    private const float PulseSeconds = 0.075f;
    private const float ResolveSeconds = 5f;

    private int index = -1;
    private bool resolved;
    private bool errorReported;
    private float nextPulse;
    private float nextResolve;

    public bool HasJammer(Aircraft aircraft)
    {
        Resolve(aircraft);
        return index >= 0;
    }

    public bool Pulse(Aircraft aircraft)
    {
        CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
        if (manager == null) return false;

        Resolve(aircraft);
        if (index < 0 || index > byte.MaxValue) return false;
        if (Time.timeSinceLevelLoad < nextPulse) return false;
        nextPulse = Time.timeSinceLevelLoad + PulseSeconds;

        byte? previous = manager.activeIndex;
        try
        {
            manager.activeIndex = (byte)index;
            manager.DeployCountermeasure(aircraft);
            return true;
        }
        catch (Exception e)
        {
            Report(aircraft, "Could not activate ECM on ", e.GetType().Name + ": " + e.Message);
            return false;
        }
        finally
        {
            manager.activeIndex = previous;
        }
    }

    private void Resolve(Aircraft aircraft)
    {
        CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
        if (manager == null) return;
        if (resolved && Time.timeSinceLevelLoad < nextResolve) return;

        resolved = true;
        nextResolve = Time.timeSinceLevelLoad + ResolveSeconds;
        index = -1;
        if (!CountermeasureAccess.TryFindRadarJammer(manager, out index, out string reason) && !string.IsNullOrEmpty(reason))
            Report(aircraft, "Could not inspect ECM on ", reason);
    }

    private void Report(Aircraft aircraft, string prefix, string detail)
    {
        if (errorReported) return;
        errorReported = true;
        string name = aircraft != null ? aircraft.unitName : "(unknown)";
        WingLog.Logger?.LogWarning("[ECM] " + prefix + name + ": " + detail);
    }
}

/// <summary>
/// The AI pilot state that lets the mod fly a wingman instead of the game's combat AI: steps it every physics tick and
/// hands the aircraft back in the air or on the ground.
/// </summary>
internal sealed class WingFlightState : PilotBaseState
{
    private WingService owner;
    private readonly WingMember member;
    private bool handbackStarted;

    public WingFlightState(WingService owner, WingMember member)
    {
        this.owner = owner;
        this.member = member;
        stateDisplayName = "wing command";
    }

    public override void EnterState(Pilot pilot)
    {
        this.pilot = pilot;
        aircraft = pilot.aircraft;
        controlInputs = aircraft.GetInputs();
        aircraft.SetFlightAssist(true);

        if (!member.OnGround && aircraft.gearState != LandingGear.GearState.LockedRetracted) aircraft.SetGear(false);
        switch (member.Profile.Class)
        {
            case AirframeClass.Rotary:
                var controlsFilter = aircraft.GetControlsFilter();
                if (controlsFilter != null) controlsFilter.SetAutoHover(false);
                controlInputs.customAxis1 = RotaryController.AuxNeutral;
                break;
            case AirframeClass.FixedWing:
                controlInputs.customAxis1 = 1f;
                break;
        }

        member.Sensor.Restart();
        member.Last = member.Sensor.Read(aircraft, Time.fixedDeltaTime);
        member.Brain.Track(member.Last, EngineSticks.ToPure(ControlWriter.Read(controlInputs)), member.Profile);
    }

    public override void UpdateState(Pilot pilot)
    {
        if (owner == null) HandBack();
    }

    public override void FixedUpdateState(Pilot pilot)
    {
        if (owner != null && !member.Released && member.CanControl && ReferenceEquals(pilot, member.Pilot))
            owner.StepMember(member);
    }

    internal void Detach() => owner = null;

    internal void HandBack(bool onGround = false)
    {
        if (handbackStarted || !member.CanControl || !ReferenceEquals(member.Pilot.currentState, this)) return;
        Pilot p = member.Pilot;
        Aircraft a = member.Aircraft;
        bool airborne = !onGround && a.radarAlt > a.definition.spawnOffset.y + 1f;
        PilotBaseState native = airborne ? WingService.NativeCombatState(p)
            : p.pilotType == Pilot.PilotType.Plane ? (PilotBaseState)p.AITaxiState : p.AIHeloTakeoffState;
        handbackStarted = true;
        p.SwitchState(native ?? p.parkedState);
    }

    public override void LeaveState() { }
}
