using System;
using System.Diagnostics;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Presentation;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// The part of the wing brain run every physics step: samples aircraft, places formation slots, steps tasks and flies each
/// wingman, handing the wing back after repeated failures.
/// </summary>
internal sealed partial class WingService
{
    public static float GearUpHeight = 20f, SensorGapSeconds = 0.1f, SampleSeconds = 1f, AnchorAirborneHeight = 5f;
    public readonly WingPlanner Planner = new WingPlanner();
    private int failedFrames;
    private bool plannerWas;

    private void BuildFrames(in AnchorSample leader, float dt)
    {
        for (int e = 1; e < ElementRoster.MaxElements; e++)
            if (Roster.InUse(e) && planners[e]?.Active != true) MergeElement(e);
        AnchorSample playerBody = PlayerBody();
        for (int e = 0; e < ElementRoster.MaxElements; e++)
        {
            if (!Roster.InUse(e)) continue;
            FormationWing wing = WingOf(e);
            if (wing == null) continue;
            wing.SetFormation(wing.Frame.Definition, Selection.SpacingMetres * WingDoctrineRules.SpacingScale(DoctrineOf(e).Interval));
            int n = CollectFormationMembers(e, inputs, others, out int o);
            if (e > 0)
                wing.Update(PlannerOf(e).Sample(), true, playerBody, inputs, n, others, o, floor.Value, Clearance, AnchorRadius(AnchorKind.Aircraft), dt);
            else if (Planner.Active)
                wing.Update(leader, true, playerBody, inputs, n, others, o, floor.Value, Clearance, AnchorRadius(leader.Kind), dt);
            else
                wing.Update(leader, false, default, inputs, n, others, o, floor.Value, Clearance, AnchorRadius(leader.Kind), dt);
        }
    }

    internal int CollectFormationMembers(int element, WingMemberInput[] members, CollisionBody[] traffic, out int trafficCount)
    {
        int count = 0; trafficCount = 0;
        foreach (WingMember m in Members)
        {
            if (m.Released) continue;
            if (ElementOf(m) == element)
            { m.Brain.Slot = count; m.Brain.Seat = m.Seat; members[count++] = Input(m); }
            else if (m.SampledAt == frameTime && trafficCount < traffic.Length)
                traffic[trafficCount++] = new CollisionBody
                { Pos = m.Last.Pos, Vel = m.Last.Vel, Radius = m.Profile.MaxRadius, Rank = CollisionRank(m), Ignored = m.OnGround };
        }
        return count;
    }

    private WingMemberInput Input(WingMember m) => new WingMemberInput
    {
        State = m.Last,
        Capability = new MemberCapability
        {
            MaxSpeed = WingDutyRules.EffectiveMaxSpeed(m.Profile.Class, m.Profile.CruiseSpeed,
                m.Brain.AfterburnerAllowed, m.Profile.HasAfterburner, m.Profile.MaxSpeed, m.Profile.MilSpeed),
            MinSpeed = m.Profile.MinimumSpeed(1f),
        },
        Radius = m.Profile.MaxRadius, NearFloorY = m.NearFloorY, HasNearFloor = !float.IsNaN(m.NearFloorY),
        OwnFloorY = m.OwnFloor.Value, HasOwnFloor = !float.IsNaN(m.OwnFloor.Value),
        Role = (FormationRole)(byte)m.Brain.Roles.Current, Id = m.Id, MissingSample = m.SampledAt != frameTime, Grounded = m.OnGround,
        Away = m == skywell || m.Engaged || m.Recovery != null || m.Settle != null || m.Brain.Mind.Current == BehaviourId.Defend || m.Brain.Mind.Current == BehaviourId.React,
        Rank = CollisionRank(m), Servicing = m == skywell,
    };

    private static int CollisionRank(WingMember m) => WingDutyRules.CollisionRank(m.Engaged, Landing(m), m.Seat);
    public WingFrame FrameOf(WingMember m) => WingOf(ElementOf(m))?.Frame ?? Wing?.Frame;
    public int ElementOf(WingMember m) => Roster.ElementOf(m.AircraftId.Id);
    public WingPlanner PlannerOf(int e) => e == 0 ? Planner : planners[e] ?? (planners[e] = new WingPlanner(e));

    private FormationWing WingOf(int e)
    {
        if (e == 0) return Wing;
        if (wings[e] == null && Selection != null)
        {
            wings[e] = new FormationWing(ShapeOf(e), Selection.SpacingMetres);
            wings[e].Solver.StackOffset = Wing != null ? Wing.Solver.StackOffset : 0f;
        }
        return wings[e];
    }

    private void AssignSlots()
    {
        for (int e = 0; e < ElementRoster.MaxElements; e++)
        {
            int k = 0;
            foreach (WingMember m in Members)
                if (ElementOf(m) == e) { m.Brain.Slot = k++; m.Brain.Seat = m.Seat; }
        }
    }

    public void MergeElement(int e, TransitionReason reason = TransitionReason.Commanded)
    {
        if (e <= 0) return;
        Roster.Merge(e);
        CloseEmptyElements(reason);
        WingLog.Logger?.LogInfo($"[Wing] element {ElementRoster.Letter(e)} rejoined A");
    }

    internal void CloseEmptyElements(TransitionReason reason)
    {
        for (int e = 1; e < ElementRoster.MaxElements; e++)
        {
            if (Roster.InUse(e)) continue;
            if (planners[e]?.Active == true) planners[e].Apply(WingTask.Form(), default, missionTime, Events, reason);
            planners[e] = null; wings[e] = null; Settings.Forget(e);
        }
        AssignSlots();
    }

    private void ResetElements()
    {
        Roster = new ElementRoster();
        Settings.Clear();
        for (int e = 1; e < ElementRoster.MaxElements; e++) { wings[e] = null; planners[e] = null; }
    }

    private void PreparePhysicsStep(double time, float dt)
    {
        if (Wing == null || time == frameTime || dt <= 0f) return;
        bool gap = WingDutyRules.IsSimulationGap(frameTime, time, dt, SensorGapSeconds);
        frameTime = time; frameReady = false; missionTime += dt;
        long start = Stopwatch.GetTimestamp();
        try
        {
            if (gap)
            {
                leaderSensor.Restart();
                foreach (WingMember member in Members) member.Sensor.Restart();
                Wing.ResetLeader();
                for (int e = 1; e < wings.Length; e++) wings[e]?.ResetLeader();
            }
            Prune(); TrackLeader(); CaptureMembers(time, dt);
            CheckSkywell();
            try { SampleMembers(); } catch (Exception e) { StepFailed(WingStep.Condition, e); }
            StepPlanner(dt);
            if (Members.Count == 0) { failedFrames = 0; return; }
            FieldRegistry.Step(dt, this);
            try { SuperviseLandings(); } catch (Exception e) { StepFailed(WingStep.Landing, e); }
            try { SuperviseCombat(dt); } catch (Exception e) { StepFailed(WingStep.NativePilot, e); }
            try { DisciplineRadars(dt); } catch (Exception e) { StepFailed(WingStep.Radar, e); }

            AnchorSample anchor = SampleAnchor(dt);
            terrainElapsed += dt;
            if (terrainElapsed >= TerrainInterval) { Probe(anchor, terrainElapsed); terrainElapsed = 0f; }
            BuildFrames(anchor, dt);
            frameReady = true; failedFrames = 0;
            if (WingSettings.Instance.DevTools.Value && (traceClock += dt) >= GroundTraceSeconds) { traceClock = 0f; TraceGround(); }
        }
        catch (Exception error)
        {
            StepFailed(WingStep.Formation, error);
            if (!frameReady && Members.Count > 0 && ++failedFrames >= 3)
            {
                failedFrames = 0;
                foreach (WingMember member in Members)
                {
                    try { ReleaseControl(member, "formation data unavailable", returnGroundAircraft: false); }
                    catch (Exception releaseError) { WingLog.Logger?.LogError($"[Wing] failed to hand back #{member.Number}: {releaseError}"); }
                }
            }
        }
        finally { aiTicks += Stopwatch.GetTimestamp() - start; }
    }

    private void CaptureMembers(double time, float dt)
    {
        foreach (WingMember member in Members)
        {
            if (member.Released || !member.Alive) continue;
            try { member.Last = member.Sensor.Read(member.Aircraft, dt); member.SampledAt = time; }
            catch (Exception error)
            {
                member.Sensor.Restart(); StepFailed(WingStep.Sensor, error);
                if (member.Faults.Record(missionTime)) Release(member, "aircraft sensors unavailable");
            }
        }
    }

    public void StepMember(WingMember m)
    {
        if (Wing == null || m.Released) return;
        if (m.BasePerkRevision != BaseBenefitState.Revision) RefreshPerks(m);
        double time = Time.fixedTimeAsDouble;
        float dt = Time.fixedDeltaTime;
        PreparePhysicsStep(time, dt);
        if (!frameReady || m.SampledAt != time || m.DrivenAt == time || m.Released ||
            m.Pilot == null || !ReferenceEquals(m.Pilot.currentState, m.State)) return;
        m.DrivenAt = time;
        long start = Stopwatch.GetTimestamp();
        try
        {
            WingFrame frame = FrameOf(m);
            bool framed = frame != null && m.Brain.Slot >= 0 && m.Brain.Slot < frame.Count;
            if (framed && (m.Recovery != null || m.ReserveNow) && StepRecovery(m, frame, dt)) return;
            if (m.OnGround) { StepGround(m, dt); return; }
            if (!framed) return;
            if (StepSettle(m, frame, dt)) return;
            m.NoFbwSeconds = m.Last.FbwActive ? 0f : m.NoFbwSeconds + dt;
            if (m.NoFbwSeconds >= NoFbwReleaseSeconds) { Release(m, "no fly-by-wire (too slow or on the ground)"); return; }
            if (m.Recovery == null && !m.HasPendingRecovery) CheckBingo(m, dt);
            SenseThreat(m);
            if (FlySkywell(m, frame, dt)) return;
            ControlOutput o = m.Brain.Step(frame, m.Last, m.Profile, missionTime, dt, Events);
            ControlWriter.Fly(m.Aircraft, o, m.Profile.Class);
            Trigger(m.Aircraft, m.Brain.Mind.Current == BehaviourId.Defend && m.Brain.LastDefence.Countermeasures);
            FireFromSlot(m, dt);
        }
        catch (Exception e)
        {
            if (m.OnGround)
            {
                ControlWriter.Fly(m.Aircraft, new ControlOutput { Brake = 1f }, m.Profile.Class);
                if (!m.Faults.Record(missionTime)) { WingLog.Verbose($"[Wing] #{m.Number} ground step failed: {e.Message}"); return; }
                WingLog.Logger?.LogError($"[Wing] #{m.Number} failed three times in 10 s on the ground; releasing it: {e}");
                Release(m, null);
                return;
            }
            if (m.Faults.Record(missionTime)) { WingLog.Logger?.LogError($"[Wing] #{m.Number} failed three times in 10 s; handing it to the game's AI: {e}"); Release(m, null); }
            else WingLog.Verbose($"[Wing] #{m.Number} step failed: {e.Message}");
        }
        finally { aiTicks += Stopwatch.GetTimestamp() - start; }
    }

    private void StepGround(WingMember m, float dt)
    {
        m.NoFbwSeconds = 0f;
        WingFrame f = FrameOf(m);
        int slot = m.Brain.Slot;
        if (f != null && slot >= 0 && slot < f.Count)
            m.Ground.SetAir(new LimitContext
            { FloorY = f.HasNearFloor[slot] ? f.NearFloorY[slot] : f.FloorY, NearFloorY = f.NearFloorY[slot], CollisionBias = f.Bias[slot] });
        ControlOutput o = m.Ground.Step(m.Last, m.Profile, m.Brain.Pipeline, missionTime, dt, GroundSink(m));
        m.GroundOutput = o;
        ControlWriter.Fly(m.Aircraft, o, m.Profile.Class);
        LogLongStop(m); TraceRoll(m);
        if (m.Ground.TakeRelocation(out WingPose to)) SafeRelocate.Move(m.Aircraft, to);
        if (m.Ground.Phase == GroundPhase.Aborted) { Release(m, "could not take off"); return; }
        if (m.Recovery != null) { StepRecoveryGround(m); if (m.Released) return; }
        bool climbing = m.Ground.Phase == GroundPhase.ClimbOut || m.Ground.Done;
        if (climbing && m.Last.RadarAlt > GearUpHeight && m.Aircraft.gearState != LandingGear.GearState.LockedRetracted) m.Aircraft.SetGear(false);
        if (!m.Ground.Done) return;
        m.Brain.Track(m.Last, o, m.Profile);
        m.Brain.FormUp(missionTime, Events);
        WingLog.Logger?.LogInfo($"[Wing] #{m.Number} airborne from the field; rejoining");
        AirborneAfterGround(m);
    }

    private void SampleMembers()
    {
        foreach (WingMember m in Members)
        {
            if (m.SampledAt != frameTime || missionTime < m.NextConditionSample) continue;
            m.NextConditionSample = missionTime + (m.NextConditionSample == 0f
                ? WingDutyRules.FirstConditionSampleDelay(m.Id, FormationCatalog.MaxSlots, SampleSeconds)
                : SampleSeconds);
            Aircraft a = m.Aircraft;
            float sum = 0f; int n = 0; bool off = false;
            var parts = a.partLookup;
            if (parts != null)
                for (int i = 0; i < parts.Count; i++)
                {
                    UnitPart p = parts[i];
                    if (p == null) continue;
                    n++;
                    if (p.IsDetached()) off = true;
                    else sum += Mathf.Clamp01(p.hitPoints / 100f);
                }
            if (m.Damage.Update(sum, n, off))
                Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Damaged, Element = (byte)ElementOf(m) });
            bool inFormation = !m.Engaged && m.Recovery == null && !m.OnGround && m.Settle == null;
            m.Ammo = AmmoFraction(m);
            if (m.Winchester.Update(m.Ammo <= 0f, inFormation))
                Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Winchester, Element = (byte)ElementOf(m) });
        }
    }

    internal void Station(WingMember m, bool formation, out byte err10, out sbyte closure, out byte phase)
    {
        err10 = 0; closure = 0; phase = (byte)StationPhase.InSlot;
        WingFrame f = formation ? FrameOf(m) : null;
        if (f == null || m.Brain.Slot < 0 || m.Brain.Slot >= f.Count) { m.StationFrame = null; m.StationClosure = default; return; }
        int slot = m.Brain.Slot;
        if (m.StationFrame != f || m.StationRevision != f.Revision || m.StationSlot != slot)
        { m.StationClosure = default; m.StationFrame = f; m.StationRevision = f.Revision; m.StationSlot = slot; }
        float err = (f.Slots[slot].Ref.Pos - m.Last.Pos).Length;
        float c = StationMath.Sample(ref m.StationClosure, err, Time.time);
        err10 = StationMath.QuantiseError(err);
        closure = StationMath.QuantiseClosure(c);
        phase = (byte)StationMath.Phase(m.Brain.LastRejoin.Sigma, m.Brain.LastRejoin.FallingBehind, err);
    }

    public OrderResult Order(WingTask task) => OrderElement(0, task);

    public OrderResult OrderElement(int e, WingTask task, TransitionReason reason = TransitionReason.Commanded)
    {
        if (e < 0 || e >= ElementRoster.MaxElements || (e > 0 && !Roster.InUse(e))) return OrderResult.Refused("that element has no wingmen");
        if (e > 0)
        {
            if (task == null || task.Kind == TaskKind.Form) { MergeElement(e, reason); return OrderResult.Ok; }
            OrderResult d = PlannerOf(e).Apply(task, Snapshot(e), missionTime, Events, reason);
            if (d.Accepted) WingOf(e)?.ResetLeader();
            WingLog.Logger?.LogInfo(d.Accepted
                ? $"[Wing] element {ElementRoster.Letter(e)}: task {task.Kind} ordered"
                : $"[Wing] element {ElementRoster.Letter(e)}: task refused: {d.Reason}");
            return d;
        }
        OrderResult r = Planner.Apply(task, Snapshot(0), missionTime, Events, reason);
        if (r.Accepted && task != null && task.Kind != TaskKind.Form && Escorting) { Anchor = null; Escorting = false; }
        WingLog.Logger?.LogInfo(r.Accepted
            ? $"[Wing] task {(task != null ? task.Kind : TaskKind.Form)} ordered"
            : $"[Wing] task {(task != null ? task.Kind : TaskKind.Form)} refused: {r.Reason}");
        return r;
    }

    public string TaskRefusal(WingTask task) =>
        task == null || task.Kind == TaskKind.Form ? null : WingPlanner.Validate(task, Snapshot(-1));

    public bool SkipLeg(int e) => e >= 0 && e < ElementRoster.MaxElements &&
        (e == 0 || Roster.InUse(e)) && PlannerOf(e).Skip(Snapshot(e), missionTime, Events);

    private void StepPlanner(float dt)
    {
        for (int e = 1; e < ElementRoster.MaxElements; e++)
        {
            WingPlanner p = planners[e];
            if (p == null || !p.Active || !Roster.InUse(e)) continue;
            p.Step(Snapshot(e), missionTime, dt, Events);
            Settle(e, p.TakeArrival());
        }
        if (Planner.Active) Planner.Step(Snapshot(0), missionTime, dt, Events);
        Settle(0, Planner.TakeArrival());
        if (Planner.Active == plannerWas) return;
        plannerWas = Planner.Active;
        Wing?.ResetLeader();
    }

    private void Settle(int e, ArrivalAction a)
    {
        if (a != ArrivalAction.Land && a != ArrivalAction.Cargo) return;
        int n = LandHere(a == ArrivalAction.Cargo, out string refusal, m => ElementOf(m) == e);
        if (n == 0) WingToast.Show(Roster.Name(e) + ": cannot land here: " + refusal);
    }

    private AnchorSample PlayerBody()
    {
        Aircraft p = Player;
        if (!Flying(p) || IsMember(p)) return default;
        return new AnchorSample { Pos = p.GlobalPosition().ToVec3(), Vel = p.rb != null ? p.rb.linearVelocity.ToVec3() : Vec3.Zero, Present = true };
    }

    private WingSnapshot Snapshot(int element)
    {
        var s = new WingSnapshot { FloorY = floor != null ? floor.Value : float.NaN, CruiseSpeed = float.MaxValue, AllRotary = true };
        Vec3 sum = Vec3.Zero, vel = Vec3.Zero, allSum = Vec3.Zero, allVel = Vec3.Zero;
        int airborne = 0;
        foreach (WingMember m in Members)
        {
            if (m.Released || !m.Alive || (element >= 0 && ElementOf(m) != element)) continue;
            s.Members++;
            if (m.Recovery != null) { s.Recovering++; continue; }
            allSum += m.Last.Pos; allVel += m.Last.Vel;
            s.CruiseSpeed = Math.Min(s.CruiseSpeed, m.Profile.CruiseSpeed);
            s.MinSpeed = Math.Max(s.MinSpeed, m.Profile.MinimumSpeed(1f));
            s.AllRotary &= m.Profile.Class == AirframeClass.Rotary;
            if (m.OnGround) continue;
            sum += m.Last.Pos; vel += m.Last.Vel; airborne++; s.WingAirborne = true;
        }
        int active = s.Members - s.Recovering;
        if (active == 0) { s.CruiseSpeed = 0f; s.AllRotary = false; }
        if (airborne > 0) { s.Centroid = sum * (1f / airborne); s.MeanVel = vel * (1f / airborne); }
        else if (active > 0) { s.Centroid = allSum * (1f / active); s.MeanVel = allVel * (1f / active); }

        Unit u = element > 0 ? null : Anchor != null ? Anchor : (Unit)Player;
        if (Alive(u))
        {
            s.AnchorPresent = true; s.AnchorPos = u.GlobalPosition().ToVec3();
            s.AnchorVel = u.rb != null ? u.rb.linearVelocity.ToVec3() : Vec3.Zero;
            Transform t = u.transform; s.AnchorFwd = t.forward.ToVec3();
            s.AnchorBankDeg = u is Aircraft ? Vector3.SignedAngle(Vector3.Cross(Vector3.up, t.forward), t.right, t.forward) : 0f;
            s.AnchorAirborne = u is Aircraft a && a.radarAlt > AnchorAirborneHeight;
        }
        var map = NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.LoadedMapSettings : null;
        if (map != null) { s.MapHalfX = map.MapSize.x * 0.5f; s.MapHalfZ = map.MapSize.y * 0.5f; }
        return s;
    }
}
