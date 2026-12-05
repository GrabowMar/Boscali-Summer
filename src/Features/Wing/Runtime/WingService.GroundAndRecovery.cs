using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Presentation;

using BoscaliSummer.Features.Wing.Networking;

namespace BoscaliSummer.Features.Wing.Runtime;

internal sealed partial class WingService
{
    public static float BingoCheckSeconds = 1f, BingoFieldSeconds = 10f, TouchdownFieldRadius = 5000f, RunwayListSeconds = 60f, LandingModeSeconds = 0.5f;
    public static float RescueStandoff = 60f, RescueMinFuel = 0.25f, SettleSeparation = 40f, RescueApproachMargin = 90f;
    public static float LongStopSeconds = 15f, GroundTraceSeconds = 10f;

    private float traceClock;
    private readonly HashSet<FieldTraffic> traced = new HashSet<FieldTraffic>();
    private readonly List<Unit> downed = new List<Unit>();

    public int CargoDeployed { get; private set; }

    private Action<GroundEventKind> GroundSink(WingMember m) =>
        m.GroundEventSink ??= kind => Events?.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = MapGroundEvent(kind) });

    private static WingEventKind MapGroundEvent(GroundEventKind kind) => kind switch
    {
        GroundEventKind.Taxiing => WingEventKind.Taxiing,
        GroundEventKind.HoldingShort => WingEventKind.HoldingShort,
        GroundEventKind.LiningUp => WingEventKind.LiningUp,
        GroundEventKind.Rolling => WingEventKind.Rolling,
        GroundEventKind.Airborne => WingEventKind.Airborne,
        GroundEventKind.Rerouted => WingEventKind.Rerouted,
        GroundEventKind.Relocated => WingEventKind.Relocated,
        GroundEventKind.DepartureAborted => WingEventKind.DepartureAborted,
        GroundEventKind.Parked => WingEventKind.Parked,
        GroundEventKind.PulledAside => WingEventKind.PulledAside,
        GroundEventKind.Landed => WingEventKind.Landed,
        GroundEventKind.LandingFailed => WingEventKind.LandingFailed,
        GroundEventKind.Serviced => WingEventKind.Serviced,
        _ => WingEventKind.Reserved,
    };

    public bool Recover(WingMember m, RecoveryIntent intent)
    {
        if (m.Released) return false;
        if (m.Recovery != null)
        {
            if (intent != RecoveryIntent.Refit || m.Recovery.Field.Field.Attached || !m.Recovery.Upgrade(intent)) return false;
            WingLog.Logger?.LogInfo($"[Wing] #{m.Number} going to refit instead of the reserve");
            return true;
        }
        if (m.Engaged) TakeBack(m, TransitionReason.Commanded);
        EndDefence(m);
        if (m.Settle != null)
        {
            if (m.Job != null && m.Job.Task == SettleTask.Rescue) WingPilotRoster.Touch();
            m.Settle = null; m.Job = null;
            m.Brain.Track(m.Last, EngineSticks.ToPure(ControlWriter.Read(m.Aircraft.GetInputs())), m.Profile);
        }
        if (m.OnGround)
        {
            if (m.Ground.TaxiIn(m.Last, missionTime, GroundSink(m))) { m.Recovery = RecoveryPilot.FromGround(m.Id, m.Ground, intent, m.Profile.Class); return true; }
            m.PendingRecovery = intent; m.HasPendingRecovery = true; return true;
        }
        Airbase airbase = RecoveryField(m, intent);
        FieldTraffic field = airbase != null ? FieldRegistry.For(airbase) : null;
        if (field == null)
        {
            if (intent == RecoveryIntent.Rtb && m.Profile.Class == AirframeClass.FixedWing && FriendlyFields(m.Aircraft).Exists(b => b.AttachedAirbase))
            { ReturnToReserve(m, "no land field; recovered to the carrier"); return true; }
            return false;
        }
        m.Recovery = new RecoveryPilot(m.Id, field, m.Profile.Class, intent, m.Seat);
        WingLog.Logger?.LogInfo($"[Wing] #{m.Number} {(intent == RecoveryIntent.Rtb ? "returning to base" : "going to refit")} at {airbase.name}");
        return true;
    }

    public int CallOffRecovery(Func<WingMember, bool> who = null)
    {
        int home = 0;
        foreach (WingMember m in Members)
        {
            if (m.Released || (m.Recovery == null && !m.HasPendingRecovery) || (who != null && !who(m))) continue;
            RecoveryPhase p = m.Recovery != null ? m.Recovery.Phase : RecoveryPhase.Approach;
            if (p == RecoveryPhase.Departing || p == RecoveryPhase.Done) continue;
            if (p != RecoveryPhase.Approach || m.Bingo.Bingo) { home++; continue; }
            m.Recovery?.Leave(); m.Recovery = null; m.HasPendingRecovery = false;
            WingLog.Logger?.LogInfo($"[Wing] #{m.Number} recovery called off; rejoining");
        }
        return home;
    }

    public int RecoverAll(RecoveryIntent intent, Func<WingMember, bool> who = null)
    {
        int n = 0;
        foreach (WingMember m in Members) if ((who == null || who(m)) && Recover(m, intent)) n++;
        return n;
    }

    private Airbase RecoveryField(WingMember m, RecoveryIntent intent)
    {
        List<Airbase> fields = FriendlyFields(m.Aircraft);
        bool deckOk = m.Profile.Class != AirframeClass.FixedWing && intent == RecoveryIntent.Rtb;
        if (!deckOk) fields.RemoveAll(b => b.AttachedAirbase);
        if (LaunchField != null && fields.Contains(LaunchField)) return LaunchField;
        return fields.Count > 0 ? fields[0] : null;
    }

    private bool StepRecovery(WingMember m, WingFrame frame, float dt)
    {
        if (m.ReserveNow) { ReturnToReserve(m, "no field to take it after landing"); return true; }
        RecoveryPilot r = m.Recovery;
        switch (r.Phase)
        {
            case RecoveryPhase.Approach:
                SenseThreat(m);
                FlightIntent intent = r.ApproachIntent(m.Last, m.Profile, missionTime, dt, out bool handOver,
                    m.Brain.Threat.Present || m.Brain.Defence.Active);
                ControlWriter.Fly(m.Aircraft, m.Brain.FlyIntent(intent, frame, m.Last, m.Profile, dt), m.Profile.Class);
                Trigger(m.Aircraft, m.Brain.LastDefence.Countermeasures);
                if (!handOver) return true;
                r.LandingBegun(missionTime);
                WingLog.Logger?.LogInfo($"[Wing] #{m.Number} handed to the game's landing");
                if (!NativeLandingBridge.Begin(m) && r.Phase == RecoveryPhase.Landing) r.LandingFailed(missionTime, GroundSink(m));
                return true;
            case RecoveryPhase.Released:
                WingToast.Show($"#{m.Number} could not land; back to the reserve");
                ReturnToReserve(m, $"{r.FailedLandings} failed landings");
                return true;
            default: return false;
        }
    }

    private void StepRecoveryGround(WingMember m)
    {
        Aircraft a = m.Aircraft;
        if (m.ListedAt != null && (!m.Recovery.Ground.ArrivingOnRunway || missionTime > m.ListedUntil)) Unlist(m);
        RecoveryAction action = m.Recovery.Update(missionTime, a.GetFuelLevel(), AmmoFraction(a), GroundSink(m));
        if (action == RecoveryAction.Reserve) { Release(m, "back in the reserve"); return; }
        if (action != RecoveryAction.Service) return;
        Service(a);
        FieldTraffic field = m.Recovery.Ground.Field;
        m.Recovery.Serviced(LineupPlanner.Abreast(field.Runway.Width, m.Profile.SpanM), GroundSink(m));
        WingLog.Logger?.LogInfo($"[Wing] #{m.Number} refuelled and rearmed; departing again");
    }

    private void AirborneAfterGround(WingMember m)
    {
        m.Flew = true; ReleasePad(m); m.Recovery = null;
        if (!m.HasPendingRecovery) return;
        m.HasPendingRecovery = false;
        Recover(m, m.PendingRecovery);
    }

    public PilotBaseState LeaveNativeLanding(Pilot pilot, PilotBaseState next)
    {
        WingMember m = null;
        foreach (WingMember x in Members) if (ReferenceEquals(x.Pilot, pilot)) m = x;
        if (m == null || m.Released || m.Recovery == null || m.Recovery.Phase != RecoveryPhase.Landing) return null;
        if (ReferenceEquals(next, m.State) || !NativeLandingBridge.Landing(pilot)) return null;
        try
        {
            bool down = m.Aircraft.radarAlt < 2f;
            bool touchdown = (next != null && ReferenceEquals(next, pilot.AITaxiState)) || (down && ReferenceEquals(next, pilot.parkedState));
            if (touchdown) Touchdown(m);
            else
            {
                NativeLandingBridge.LeavePad(pilot, m.Aircraft);
                m.Recovery.LandingFailed(missionTime, GroundSink(m));
                WingLog.Logger?.LogInfo($"[Wing] #{m.Number} landing failed ({(next == null ? "no runway" : next.GetType().Name)}); approaching again");
            }
        }
        catch (Exception e) { WingLog.Logger?.LogError($"[Wing] #{m.Number} leaving the game's landing failed: {e}"); m.ReserveNow = true; }
        return m.State;
    }

    private void Touchdown(WingMember m)
    {
        m.PadHeld = m.Profile.Class != AirframeClass.FixedWing;
        Aircraft a = m.Aircraft;
        Airbase airbase = NativeLandingBridge.Field(m.Pilot);
        if (airbase == null) airbase = NearestAirbase(a.transform.position);
        FieldTraffic field = airbase != null && !airbase.AttachedAirbase ? FieldRegistry.For(airbase) : null;
        if (field == null) { NativeLandingBridge.Deregister(airbase, a); m.ReserveNow = true; return; }
        m.ListedAt = airbase; m.ListedUntil = missionTime + RunwayListSeconds;
        Transform t = a.transform; Rigidbody rb = a.rb;
        var s = new AircraftState
        {
            Pos = a.GlobalPosition().ToVec3(), Fwd = t.forward.ToVec3(), Up = t.up.ToVec3(), Right = t.right.ToVec3(),
            Vel = rb != null ? rb.velocity.ToVec3() : Vec3.Zero, RadarAlt = a.radarAlt,
        };
        m.Recovery.Landed(field, s, missionTime, GroundSink(m));
        m.Ground = m.Recovery.Ground;
        WingLog.Logger?.LogInfo($"[Wing] #{m.Number} down at {airbase.name}; taxiing in");
    }

    private void SuperviseLandings()
    {
        foreach (WingMember m in Members)
        {
            RecoveryPilot r = m.Recovery;
            bool blocked = m.EjectBlocked;
            m.EjectBlocked = false;
            if (m.Released || r == null || r.Phase != RecoveryPhase.Landing || !NativeLandingBridge.Landing(m.Pilot)) continue;
            LogLandingMode(m);
            if (!blocked && !r.LandingOverdue(missionTime)) continue;
            string why = blocked ? "the game's landing gave up" : "landing overdue";
            if (m.Aircraft.radarAlt < 2f) { Touchdown(m); WingLog.Logger?.LogInfo($"[Wing] #{m.Number} {why} on the ground; taken back there"); }
            else
            {
                NativeLandingBridge.LeavePad(m.Pilot, m.Aircraft);
                r.LandingFailed(missionTime, GroundSink(m));
                WingLog.Logger?.LogInfo($"[Wing] #{m.Number} {why}; approaching again");
            }
            NativeLandingBridge.TakeBack(m);
        }
    }

    public bool Landing(Aircraft a)
    {
        foreach (WingMember m in Members)
            if (ReferenceEquals(m.Aircraft, a)) return !m.Released && m.Recovery != null && m.Recovery.Phase == RecoveryPhase.Landing;
        return false;
    }

    private void LogLandingMode(WingMember m)
    {
        if ((m.LandingModeClock += Time.fixedDeltaTime) < LandingModeSeconds) return;
        m.LandingModeClock = 0f;
        string mode = NativeLandingBridge.Mode(m.Pilot);
        if (mode == m.LandingMode) return;
        Aircraft a = m.Aircraft;
        Airbase field = NativeLandingBridge.Field(m.Pilot);
        float toField = field != null ? (field.transform.position - a.transform.position).magnitude : -1f;
        WingLog.Verbose($"[Recovery] #{m.Number} game landing {(m.LandingMode.Length > 0 ? m.LandingMode : "start")} -> " +
                              $"{(mode.Length > 0 ? mode : "left")} at t={missionTime:0}: {toField:0} m from the field, radar alt " +
                              $"{a.radarAlt:0}, speed {a.speed:0}, gear {a.gearState}");
        m.LandingMode = mode;
    }

    private static void ReleasePad(WingMember m)
    {
        if (!m.PadHeld) return;
        m.PadHeld = false;
        NativeLandingBridge.LeavePad(m.Pilot, m.Aircraft);
    }

    private static void Unlist(WingMember m)
    {
        if (m.ListedAt == null) return;
        if (m.Aircraft != null) NativeLandingBridge.Deregister(m.ListedAt, m.Aircraft);
        m.ListedAt = null;
    }

    private void CheckBingo(WingMember m, float dt) { if (BingoNow(m, dt)) FollowOn(m, TransitionReason.Fuel); }

    private bool BingoNow(WingMember m, float dt)
    {
        m.BingoClock += dt;
        if (m.BingoClock < BingoCheckSeconds) return false;
        float step = m.BingoClock;
        m.BingoClock = 0f;
        if (m.BingoField == null || missionTime - m.BingoFieldAt > BingoFieldSeconds)
        { m.BingoField = RecoveryField(m, RecoveryIntent.Rtb); m.BingoFieldAt = missionTime; }
        if (m.BingoField == null) return false;
        float distance = (m.BingoField.transform.position - m.Aircraft.transform.position).magnitude;
        bool afterburner = m.Profile.Class == AirframeClass.FixedWing && m.Aircraft.GetInputs().throttle >= m.Profile.AfterburnerThrottle;
        bool bingo = m.Bingo.Update(m.Aircraft.GetFuelLevel(), distance, m.Profile.CruiseSpeed, step, afterburner);
        if (m.Bingo.JokerNow) Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Joker });
        if (!bingo) return false;
        Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Bingo });
        return true;
    }

    private void ReturnToReserve(WingMember m, string why)
    {
        if (m.Released) return;
        m.Released = true;
        m.Recovery?.Leave(); m.Recovery = null; m.Ground?.Leave();
        Unlist(m); ReleasePad(m);
        if (m.Aircraft != null && !m.Aircraft.disabled) m.Aircraft.ReturnToInventory();
        WingLog.Logger?.LogInfo($"[Wing] #{m.Number} returned to the reserve: {why}");
    }

    private static Airbase NearestAirbase(Vector3 at)
    {
        Airbase best = null;
        float bestD = TouchdownFieldRadius;
        foreach (Airbase b in FactionRegistry.airbaseLookup.Values)
        {
            if (b == null || b.disabled) continue;
            float d = (b.transform.position - at).magnitude;
            if (d < bestD) { bestD = d; best = b; }
        }
        return best;
    }

    internal float AmmoFraction(WingMember m) => AmmoFraction(m.Aircraft, DoctrineFor(m).Weapons);

    internal static float AmmoFraction(Aircraft a, WeaponsPolicy weapons = WeaponsPolicy.Auto)
    {
        int total = 0, full = 0;
        if (a.weaponStations != null)
            foreach (WeaponStation w in a.weaponStations)
                if (w != null && !w.Cargo && w.FullAmmo > 0 &&
                    (weapons == WeaponsPolicy.Auto || WeaponsFilter.AllowsStation(weapons, StoreOf(w.WeaponInfo), false, true)))
                { total += w.GetAmmoTotal(); full += w.FullAmmo; }
        return full > 0 ? (float)total / full : 1f;
    }

    private static void Service(Aircraft a)
    {
        a.Refuel(a);
        if (a.weaponStations == null || a.weaponStations.Count == 0) return;
        var stations = new int[a.weaponStations.Count];
        bool any = false;
        for (int i = 0; i < stations.Length; i++)
        {
            WeaponStation w = a.weaponStations[i];
            stations[i] = w == null || w.Cargo ? 0 : Math.Max(0, w.FullAmmo - w.GetAmmoTotal());
            any |= stations[i] > 0;
        }
        if (any) a.RpcRearm(new RearmEventArgs { Rearmer = a, Stations = stations });
    }

    public int LandHere(out string refusal, Func<WingMember, bool> who = null) => LandHere(false, out refusal, who);
    public int DeliverCargo(out string refusal, Func<WingMember, bool> who = null) => LandHere(true, out refusal, who);

    public bool CanSettle(Func<WingMember, bool> who, bool cargo, out string reason)
    {
        reason = null;
        foreach (WingMember m in Members)
        {
            if (who != null && !who(m)) continue;
            if (m.Profile.Class == AirframeClass.FixedWing || !m.Alive || m.Released) continue;
            if (cargo && CargoStation(m.Aircraft) == null) continue;
            return true;
        }
        reason = cargo ? "no helicopter carries cargo" : "no helicopters to land";
        return false;
    }

    private int LandHere(bool cargoOnly, out string refusal, Func<WingMember, bool> who)
    {
        refusal = null;
        if (Wing == null || Wing.Frame == null) { refusal = "no formation to land from"; return 0; }
        int rotary = 0, free = 0, n = 0;
        foreach (WingMember m in Members)
        {
            if (who != null && !who(m)) continue;
            if (m.Profile.Class == AirframeClass.FixedWing || (cargoOnly && CargoStation(m.Aircraft) == null)) continue;
            rotary++;
            if (!m.Sendable || m.Engaged) continue;
            WingFrame f = FrameOf(m);
            if (f == null || m.Brain.Slot < 0 || m.Brain.Slot >= f.Count) continue;
            free++;
            Vec3 slot = f.Slots[m.Brain.Slot].Ref.Pos;
            if (!TerrainProbe.Landing(slot, out float groundY, out float normalY) || !SettlePilot.Landable(true, normalY)) continue;
            EndDefence(m);
            m.Settle = new SettlePilot(new Vec3(slot.X, groundY, slot.Z), Vec3.HeadingDeg(m.Last.Fwd), missionTime);
            m.Job = cargoOnly ? new SettleJob(SettleTask.Cargo) : null;
            n++;
        }
        if (rotary == 0) refusal = cargoOnly ? "no helicopter carries cargo" : "no helicopters in the wing";
        else if (free == 0) refusal = "no helicopter free to land";
        else if (n == 0) refusal = "no dry, level ground here";
        WingLog.Logger?.LogInfo($"[Wing] {(cargoOnly ? "deliver cargo" : "land here")}: {n} of {rotary} helicopters{(refusal != null ? " (" + refusal + ")" : "")}");
        return n;
    }

    public WingMember Rescue(out string result, Unit only = null)
    {
        if (!Pick(only, out Unit survivor, out WingMember heli, out result)) return null;
        Vec3 at = survivor.GlobalPosition().ToVec3();
        Vec3 toward = (heli.Last.Pos - at).Horizontal;
        toward = toward.SqrLength > 1f ? toward.Normalized : Vec3.Forward;
        for (int side = 0; side < 4; side++)
        {
            Vec3 dir = side == 0 ? toward : side == 1 ? new Vec3(toward.Z, 0f, -toward.X) : side == 2 ? -toward : new Vec3(-toward.Z, 0f, toward.X);
            Vec3 point = at + dir * RescueStandoff;
            if (!TerrainProbe.Landing(point, out float groundY, out float normalY) || !SettlePilot.Landable(true, normalY)) continue;
            if (NearAnotherSettle(heli, point)) continue;
            EndDefence(heli);
            heli.Settle = new SettlePilot(new Vec3(point.X, groundY, point.Z), Vec3.HeadingDeg(at - point), missionTime)
            {
                ApproachLimit = Math.Max(SettlePilot.ApproachSeconds,
                    (heli.Last.Pos - point).Horizontal.Length / Math.Max(heli.Profile.CruiseSpeed, 20f) * 1.5f + RescueApproachMargin),
            };
            heli.Job = new SettleJob(SettleTask.Rescue);
            heli.RescueTarget = survivor;
            WingPilot pilot = WingSearchAndRescue.PilotOf(survivor as PilotDismounted);
            result = $"#{heli.Number} going for {(pilot != null ? pilot.Callsign : "the downed pilot")}";
            WingLog.Logger?.LogInfo($"[Wing] rescue: {result}");
            WingPilotRoster.Touch();
            return heli;
        }
        result = "no dry, level ground near them";
        return null;
    }

    public bool CanRescue(Unit only, out string why) => Pick(only, out _, out _, out why);

    public int RescuerNumber(WingPilot pilot)
    {
        Unit survivor = WingSearchAndRescue.SurvivorOf(pilot);
        WingMember m = survivor != null ? RescuerOf(survivor) : null;
        return m != null ? m.Number : 0;
    }

    private bool Pick(Unit only, out Unit survivor, out WingMember heli, out string why)
    {
        downed.Clear(); WingSearchAndRescue.CollectDowned(downed);
        Vec3 from = Player != null ? Player.GlobalPosition().ToVec3() : Vec3.Zero;
        survivor = null; heli = null; why = null;
        WingMember already = null; string unreachable = null; float best = float.MaxValue;
        foreach (Unit u in downed)
        {
            if (only != null && !ReferenceEquals(u, only)) continue;
            if (!(u is PilotDismounted p) || p.disabled) continue;
            string block = PickUpBlock(p);
            if (block != null) { unreachable = block; continue; }
            WingMember going = RescuerOf(u);
            if (going != null) { already = going; continue; }
            float d = (u.GlobalPosition().ToVec3() - from).SqrLength;
            if (d < best) { best = d; survivor = u; }
        }
        if (survivor == null) { why = already != null ? $"#{already.Number} is already on the way" : unreachable ?? "no downed wing pilot on land"; return false; }
        Vec3 at = survivor.GlobalPosition().ToVec3(); best = float.MaxValue;
        foreach (WingMember m in Members)
        {
            if (m.Profile.Class == AirframeClass.FixedWing || !m.Sendable || m.Engaged || m.Aircraft.definition == null ||
                m.Aircraft.definition.captureCapacity <= 0 || m.Aircraft.GetFuelLevel() <= RescueMinFuel) continue;
            float d = (m.Last.Pos - at).SqrLength;
            if (d < best) { best = d; heli = m; }
        }
        if (heli != null) return true;
        why = "no helicopter able to rescue";
        return false;
    }

    private static string PickUpBlock(PilotDismounted p) =>
        p.IsSlung() ? "on another helicopter's sling"
        : p.transform.position.GlobalY() < 0.5f ? "down at sea"
        : p.radarAlt > 3f ? "still under the canopy" : null;

    private WingMember RescuerOf(Unit survivor)
    {
        foreach (WingMember m in Members)
            if (m.Settle != null && m.Settle.Phase != SettlePhase.Done && m.Job != null && m.Job.Task == SettleTask.Rescue &&
                ReferenceEquals(m.RescueTarget, survivor)) return m;
        return null;
    }

    private bool NearAnotherSettle(WingMember self, Vec3 point)
    {
        foreach (WingMember m in Members)
            if (!ReferenceEquals(m, self) && m.Settle != null && m.Settle.Phase != SettlePhase.Done &&
                (m.Settle.Point - point).Horizontal.Length < SettleSeparation) return true;
        return false;
    }

    private static WeaponStation CargoStation(Aircraft a)
    {
        if (a == null || a.weaponStations == null) return null;
        foreach (WeaponStation w in a.weaponStations) if (w != null && w.WeaponInfo != null && w.WeaponInfo.cargo && w.Ammo > 0) return w;
        return null;
    }

    private void StepJob(WingMember m, SettlePilot s, float dt)
    {
        SettleJob job = m.Job;
        if (job == null) return;
        Unit t = m.RescueTarget;
        bool rescued = job.Task == SettleTask.Rescue && (t == null || t.disabled || t.IsSlung());
        SettleAction act = job.Step(s.Phase, dt, rescued);
        if ((act & SettleAction.FireCargo) != 0)
        {
            WeaponStation cargo = CargoStation(m.Aircraft);
            if (cargo != null && m.Pilot != null)
            {
                WeaponManager wm = m.Aircraft.weaponManager;
                wm.currentWeaponStation = cargo; wm.ClearTargetList();
                int before = cargo.Ammo; m.Pilot.Fire();
                if (cargo.Ammo < before) { CargoDeployed++; WingLog.Logger?.LogInfo($"[Wing] #{m.Number} cargo deployed"); }
                else WingLog.Logger?.LogInfo($"[Wing] #{m.Number} cargo did not deploy");
            }
        }
        if ((act & SettleAction.TakeOff) != 0)
        {
            if (job.Task == SettleTask.Rescue)
            { WingLog.Logger?.LogInfo($"[Wing] #{m.Number} lifting off from the rescue ({(rescued ? "aboard" : "no pickup")})"); WingPilotRoster.Touch(); }
            s.TakeOff();
        }
    }

    public int TakeOff(Func<WingMember, bool> who = null)
    {
        int n = 0;
        foreach (WingMember m in Members)
            if (m.Settle != null && m.Settle.Phase != SettlePhase.Done && (who == null || who(m))) { m.Settle.TakeOff(); n++; }
        return n;
    }

    public int FillSnapshot(SnapshotMember[] into)
    {
        int n = 0;
        foreach (WingMember m in Members) { if (n >= into.Length || m.Released || !m.Alive) continue; into[n++] = SnapshotOf(m); }
        return n;
    }

    internal SnapshotMember SnapshotOf(WingMember m)
    {
        MemberDuty duty = m.Engaged ? MemberDuty.Engaged
            : m.Recovery != null ? MemberDuty.Recovering
            : m.Brain.Mind.Current == BehaviourId.Defend ? MemberDuty.Defending
            : m.Settle != null ? MemberDuty.Settled
            : m.OnGround ? MemberDuty.Grounded : MemberDuty.Formation;
        float ammo = AmmoFraction(m);
        Station(m, duty == MemberDuty.Formation, out byte err10, out sbyte closure, out byte phase);
        return SnapshotBuilder.Member(m.Aircraft.persistentID.Id, m.Seat, (byte)m.Brain.Mind.Current, duty,
            m.Aircraft.GetFuelLevel(), ammo, m.Brain.LastRejoin.FallingBehind, m.Bingo.Bingo, m.Bingo.Joker, ammo <= 0f, ElementOf(m),
            m.Damage.Damaged, err10, closure, phase);
    }

    private bool StepSettle(WingMember m, WingFrame frame, float dt)
    {
        SettlePilot s = m.Settle;
        if (s == null) return false;
        if (s.Phase == SettlePhase.Done)
        {
            if (m.Job != null && m.Job.Task == SettleTask.Rescue) WingPilotRoster.Touch();
            m.Settle = null; m.Job = null; m.NoFbwSeconds = 0f;
            m.Brain.FormUp(missionTime, Events);
            return false;
        }
        int slot = m.Brain.Slot;
        bool near = frame.HasNearFloor[slot];
        var approach = new LimitContext
        {
            FloorY = near ? frame.NearFloorY[slot] : frame.FloorY, NearFloorY = frame.NearFloorY[slot], HasNearFloor = near,
            Clearance = m.Brain.Clearance, Aggression = 0.3f, CollisionBias = frame.Bias[slot],
        };
        ControlWriter.Fly(m.Aircraft, s.Step(m.Last, m.Profile, m.Brain.Pipeline, missionTime, dt, approach, GroundSink(m)), m.Profile.Class);
        StepJob(m, s, dt);
        return true;
    }

    private void TraceRoll(WingMember m)
    {
        if (m.Ground.Phase != GroundPhase.Roll || missionTime < m.RollTraceAt) return;
        m.RollTraceAt = missionTime + 1f;
        m.Ground.RunwayError(m.Last.Pos, m.Last.Fwd, out float heading, out float lateral);
        var inputs = m.Aircraft.GetInputs();
        WingLog.Verbose($"[Ground] roll t={missionTime:0.0} #{m.Number} v {m.Last.Speed:0.0} heading {heading:0.0} off centreline {lateral:0.0} m, " +
                              $"yaw {inputs.yaw:0.00} pitch {inputs.pitch:0.00} throttle {m.Last.Throttle:0.00} brake {inputs.brake:0.00}, " +
                              $"radar {m.Last.RadarAlt:0.0}, bank {m.Last.BankDeg:0.0}, yaw rate {m.Last.R * 57.2958f:0.0} deg/s");
    }

    private void LogLongStop(WingMember m)
    {
        GroundPhase phase = m.Ground.Phase;
        bool taxiing = phase == GroundPhase.TaxiOut || phase == GroundPhase.HoldShort || phase == GroundPhase.TaxiIn ||
            phase == GroundPhase.LineUp || phase == GroundPhase.Roll;
        if (!taxiing || m.Last.Speed > 0.5f) { m.StoppedSince = float.NaN; m.StopLogged = false; return; }
        if (float.IsNaN(m.StoppedSince)) m.StoppedSince = missionTime;
        if (m.StopLogged || missionTime - m.StoppedSince < LongStopSeconds) return;
        m.StopLogged = true;
        WingLog.Verbose($"[Ground] #{m.Number} stopped {LongStopSeconds:0} s in {phase} at ({m.Last.Pos.X:0}, {m.Last.Pos.Z:0}): " +
                              $"{m.Ground.Stop}{(m.Ground.StopWho >= 0 ? " (member " + NumberOf(m.Ground.StopWho) + ")" : "")}; " +
                              $"command {m.Ground.LastCommand.Speed:0.0} m/s{(m.Ground.LastCommand.Stop ? " stop" : "")} curvature {m.Ground.LastCommand.Curvature:0.000}/m, " +
                              $"yaw {m.Aircraft.GetInputs().yaw:0.00}, {m.Ground.StopDistance:0} m to the stop, throttle {m.Last.Throttle:0.00}, " +
                              $"brake {m.Aircraft.GetInputs().brake:0.00}, radar {m.Last.RadarAlt:0.0}, pitch {m.Last.PitchDeg:0.0}, bank {m.Last.BankDeg:0.0}, " +
                              $"gear {m.Aircraft.gearState}; " + StopDiagnostics(m.Aircraft));
    }

    private static string StopDiagnostics(Aircraft a)
    {
        float thrust = 0f, max = 0f, rpm = -1f, thrustN = 0f, maxN = 0f;
        int n = 0;
        if (a.engineStates != null) foreach (IEngine e in a.engineStates)
        {
            if (e == null) continue;
            if (e is IPowerSource ps) { thrust += ps.GetPower(); max += ps.GetMaxPower(); }
            thrustN += e.GetThrust(); maxN += e.GetMaxThrust();
            if (rpm < 0f) rpm = e.GetRPMRatio();
            n++;
        }
        string etype = "none";
        if (a.engineStates != null) foreach (IEngine e in a.engineStates) { if (e != null) { etype = e.GetType().Name; break; } }
        float fuel = 0f, cap = 0f; int tanks = 0;
        if (a.GetFuelTanks() != null) foreach (FuelTank t in a.GetFuelTanks()) { if (t == null) continue; tanks++; fuel += t.fuelMass; cap += t.GetCapacity(); }
        int gears = 0, gearsOff = 0;
        if (a.partLookup != null) foreach (UnitPart part in a.partLookup)
        {
            if (part == null) continue;
            LandingGear lg = part.GetComponentInChildren<LandingGear>();
            if (lg == null) continue;
            gears++; if (!lg.enabled) gearsOff++;
        }
        Rigidbody rb = a.rb; Pilot p = AircraftReadout.PrimaryPilot(a); ControlInputs i = a.GetInputs();
        return $"engines {n} power {thrust:0} of {max:0} rpm {rpm:0.00}; body kinematic {(rb != null && rb.isKinematic)} sleeping {(rb != null && rb.IsSleeping())} " +
               $"v {(rb != null ? rb.velocity.magnitude : -1f):0.00} m/s mass {(rb != null ? rb.mass : -1f):0}; state {(p != null ? p.GetCurrentState() : "none")}; " +
               $"inputs {i} etype {etype} fuel {fuel:0}/{cap:0} tanks {tanks} ign {a.Ignition} thr {thrustN:0}/{maxN:0}N gears {gears}({gearsOff} off)";
    }

    private void TraceGround()
    {
        traced.Clear();
        foreach (WingMember m in Members)
        {
            if (m.Released) continue;
            if (!m.OnGround)
            {
                RecoveryPilot r = m.Recovery;
                if (r != null && (r.Phase == RecoveryPhase.Approach || r.Phase == RecoveryPhase.Landing))
                {
                    Vec3 pos = m.Aircraft.GlobalPosition().ToVec3();
                    Vec3 point = r.ApproachPoint(m.Last);
                    WingLog.Logger?.LogInfo($"[Recovery] trace t={missionTime:0} #{m.Number} {r.Phase} to {r.Field.Field.Name}: " +
                                          $"{(point - pos).Horizontal.Length:0} m from the approach point, alt {pos.Y:0} (point {point.Y:0}), " +
                                          $"radar {m.Aircraft.radarAlt:0}, v {m.Aircraft.speed:0}, holding {r.Holding}, tries {r.FailedLandings}, " +
                                          $"state {(m.Pilot != null ? m.Pilot.currentState : null)?.GetType().Name ?? "none"} {NativeLandingBridge.Mode(m.Pilot)}");
                }
                else if (r == null && m.Profile.Class != AirframeClass.FixedWing && m.Aircraft != null)
                    WingLog.Logger?.LogInfo($"[Wing] rotor trace t={missionTime:0} #{m.Number} {m.Brain.Mind.Current} alt {m.Last.Pos.Y:0} radar " +
                                          $"{m.Last.RadarAlt:0} vy {m.Last.Vel.Y:0.0} tas {m.Last.Tas:0} rpm {m.Last.RotorRpm:0.000} collective " +
                                          $"{m.Aircraft.GetInputs().throttle:0.00}{Vertical(m)}");
                continue;
            }
            GroundPilot g = m.Ground;
            WingLog.Logger?.LogInfo($"[Ground] trace t={missionTime:0} #{m.Number} id {m.Id} {g.Phase} stop={g.Stop}" +
                                  $"{(g.StopWho >= 0 ? " (" + NumberOf(g.StopWho) + ")" : "")} at ({m.Last.Pos.X:0}, {m.Last.Pos.Z:0}) " +
                                  $"v {m.Last.Speed:0.0} alt {m.Last.RadarAlt:0.0} throttle {m.GroundOutput.Throttle:0.00} brake {m.GroundOutput.Brake:0.0}" +
                                  (m.Profile.Class != AirframeClass.FixedWing
                                      ? $" rpm {m.Last.RotorRpm:0.00} roof {g.RoofOverhead} exited {g.ExitedHangar}{Vertical(m)}" : ""));
            if (traced.Add(g.Field)) WingLog.Logger?.LogInfo($"[Ground] trace {g.Field.Field.Name}: {g.Field.Describe()}");
        }
    }

    private static string Vertical(WingMember m)
    {
        RotaryController c = m.Brain.Pipeline is TiltwingPipeline tw ? tw.Rotary.Controller
            : m.Brain.Pipeline is RotaryPipeline rp ? rp.Controller : null;
        string mode = m.Brain.Pipeline is TiltwingPipeline t ? " " + t.Mode.ToString().ToLowerInvariant() : "";
        string tilt = "";
        TiltWingController nacelles = m.Profile.Class == AirframeClass.Tiltwing ? m.Aircraft.GetComponentInChildren<TiltWingController>() : null;
        if (nacelles != null) tilt = $" nacelles {nacelles.GetWingAngle():0.00} of {nacelles.GetLowerAngleLimit():0.00}..{nacelles.GetUpperAngleLimit():0.00}";
        return c == null ? mode + tilt : $"{mode} trim {c.Trim:0.00} hover {m.Profile.HoverCollective:0.00} ceiling {c.CollectiveCeiling:0.00}{tilt}";
    }

    private string NumberOf(int id)
    {
        foreach (WingMember x in Members) if (x.Id == id) return "#" + x.Number;
        return "id " + id;
    }

    private void LogEvents()
    {
        long fresh = Math.Min(Events.Total - eventsLogged, Events.Count);
        for (int i = Events.Count - (int)fresh; i < Events.Count; i++)
        {
            WingEvent e = Events[i];
            if (e.Kind >= WingEventKind.TaskStarted && e.Kind <= WingEventKind.WaypointReached)
            {
                string task = string.Format(CultureInfo.InvariantCulture, "[Wing] t={0:0.0} task {1} {2} ({3})", e.Time, e.Task, e.Kind, e.Reason);
                if (e.Kind == WingEventKind.TaskFailed) WingLog.Logger?.LogInfo(task);
                else WingLog.Verbose(task);
                continue;
            }
            bool notable = e.Kind == WingEventKind.MemberLost || e.Kind == WingEventKind.DepartureAborted || e.Kind == WingEventKind.LandingFailed;
            if (notable || WingSettings.Instance.VerboseLogging.Value)
                WingLog.Logger?.LogInfo(string.Format(CultureInfo.InvariantCulture, "[Wing] t={0:0.0} #{1} {2} {3}->{4} ({5})",
                    e.Time, e.Member + 2, e.Kind, e.From, e.To, e.Reason));
        }
        eventsLogged = Events.Total;
    }
}
