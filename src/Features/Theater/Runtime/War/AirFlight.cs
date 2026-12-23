using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

/// <summary>
/// Flies the aircraft of one air package in formation, with the controller the player's own wing uses. They form on a
/// point of their own (<see cref="FlightPath"/>), or on the leading transport of an air assault. Host only.
/// </summary>
internal sealed class AirFlight
{
    private sealed class Member
    {
        public readonly Aircraft Aircraft;
        public readonly AirframeProfile Profile;
        public readonly IFlightPipeline Pipeline;
        public readonly AircraftSensor Sensor = new AircraftSensor();
        public readonly RejoinPlanner Rejoin = new RejoinPlanner();
        public readonly TerrainFloor Floor = new TerrainFloor();
        public AircraftState State;
        /// <summary>In formation; false while it fights, lands or is still taking off.</summary>
        public bool Flying;
        public float Ahead = float.NaN, Near, FlownAt = -1f, OffPlace;
        public int Revision = -1;

        public Member(Aircraft aircraft)
        {
            Aircraft = aircraft;
            Profile = AirframeProfiles.For(aircraft, null);
            Pipeline = FlightStack.NewPipeline(Profile.Class);
        }

        public bool Sampled => Flying && Aircraft != null && !Aircraft.disabled;
    }

    // One look at the ground per physics step, taken in turns: everyone is checked about four times a second.
    private const int ProbeTurns = 12;
    private const float GapSeconds = 0.1f, InPlace = 120f, LagSlack = 300f, SprintMetres = 600f, WithFlight = 3000f;
    private const float JetClearance = 60f, HeloClearance = 35f;

    private readonly bool rotary;
    private readonly FormationWing wing;
    private readonly FlightPath path = new FlightPath();
    private readonly List<Member> members = new List<Member>(6);
    private readonly WingMemberInput[] inputs = new WingMemberInput[FormationCatalog.MaxSlots];
    private TerrainFloor floor = new TerrainFloor();
    private Member anchor;
    private float steppedAt = -1f, lag;
    private int turn;

    public FlightOrder Order;

    public AirFlight(FormationDefinition shape, bool rotary)
    {
        this.rotary = rotary;
        wing = new FormationWing(shape, shape.SpacingDefault);
    }

    /// <summary>Where the flight is; before anyone has flown it, the origin.</summary>
    public Vec3 At => anchor != null ? anchor.State.Pos : path.Pos;
    public bool Formed => steppedAt >= 0f && Time.fixedTime - steppedAt <= GapSeconds;
    public string Shape => wing.Frame.Definition.Id;

    public void SetShape(FormationDefinition shape) => wing.SetFormation(shape, shape.SpacingDefault);

    /// <summary>Forms on a real aircraft instead of the flight's own point.</summary>
    public void FormOn(Aircraft aircraft)
    {
        if (aircraft == null) aircraft = null; // a destroyed one counts as none
        if (ReferenceEquals(anchor?.Aircraft, aircraft)) return;
        anchor = aircraft != null ? new Member(aircraft) : null;
        steppedAt = -1f; // the flight's own point starts again from where the flight is, not from the map's origin
    }

    /// <summary>Gives the aircraft its place, counted from the leader's 0. Call for every place in turn, then <see cref="Trim"/>.</summary>
    public void Seat(int place, Aircraft aircraft, bool flying)
    {
        Member m = null;
        for (int i = place; i < members.Count && m == null; i++)
            if (members[i].Aircraft == aircraft) m = members[i];
        m ??= new Member(aircraft);
        m.Flying = flying;
        if (place < members.Count) members[place] = m;
        else members.Add(m);
    }

    public void Trim(int places)
    {
        if (members.Count > places) members.RemoveRange(places, members.Count - places);
    }

    /// <summary>Metres from its place; infinite when it is not being flown in formation.</summary>
    public float OffPlace(Aircraft aircraft)
    {
        int i = IndexOf(aircraft);
        return i >= 0 && members[i].Sampled && Formed ? members[i].OffPlace : float.PositiveInfinity;
    }

    /// <summary>The slowest member's comfortable speed. The rest have to be able to catch up, so it is well below what they can do.</summary>
    public float Pace()
    {
        float pace = float.MaxValue;
        foreach (Member m in members)
        {
            AirframeProfile p = m.Profile;
            pace = Mathf.Min(pace, p.Class == AirframeClass.FixedWing
                ? Mathf.Clamp(0.6f * p.MaxSpeed, 1.4f * p.MinimumSpeed(1f), 260f)
                : 0.85f * p.CruiseSpeed);
        }
        return members.Count > 0 ? pace : 0f;
    }

    /// <summary>Where a member's place will be in ten seconds. False when it is not flown in formation.</summary>
    public bool TryPlace(Aircraft aircraft, out GlobalPosition ahead)
    {
        ahead = default;
        int i = IndexOf(aircraft);
        if (i < 0 || i >= FormationCatalog.MaxSlots || !members[i].Sampled) return false;
        Step();
        RefState slot = wing.Frame.Slots[i].Ref;
        ahead = (slot.Pos + slot.Vel * 10f).ToGlobal();
        return true;
    }

    /// <summary>Flies one physics step of a member. False when it is not flown in formation.</summary>
    public bool Fly(Aircraft aircraft)
    {
        int i = IndexOf(aircraft);
        if (i < 0 || i >= FormationCatalog.MaxSlots || !members[i].Sampled) return false;
        Step();

        Member m = members[i];
        WingFrame f = wing.Frame;
        AircraftState s = m.State;
        AirframeProfile p = m.Profile;
        RefState slot = f.Slots[i].Ref;
        float dt = Time.fixedDeltaTime, gap = (slot.Pos - s.Pos).Length;
        bool sprint = p.Class != AirframeClass.Rotary && p.HasAfterburner && gap > SprintMetres;

        if (m.Revision != f.Revision)
        {
            m.Revision = f.Revision;
            m.Rejoin.Reset();
        }
        m.Rejoin.LaneStepM = System.Math.Max(RejoinPlanner.LaneStep,
            CollisionBias.RadiusFor(p.MaxRadius, f.Spacing) + RejoinPlanner.LaneClearance);
        float top = p.Class == AirframeClass.Rotary ? p.CruiseSpeed : sprint ? p.MaxSpeed : p.MilSpeed;
        RefState to = m.Rejoin.Step(s, f.Slots[i], f.Leader, i, f.Spacing, top, f.StaggerClear[i], dt).Ref;
        if (!s.FbwActive)
        {
            Hand(aircraft, to, slot.Vel.Length);
            m.FlownAt = -1f;
            return true;
        }

        if (steppedAt - m.FlownAt > 1.5f * dt) m.Pipeline.Track(s, EngineSticks.ToPure(ControlWriter.Read(aircraft.GetInputs())), p);
        m.FlownAt = steppedAt;
        var intent = new FlightIntent
        {
            Ref = to, Limits = new SpeedLimits(p.MinimumSpeed(1f), p.MaxSpeed, sprint, true),
            Precision = 1f, Aggression = 0.5f, Spacing = f.Spacing, TerrainClearance = f.Clearance,
            HasHeading = true, HeadingDeg = Vec3.HeadingDeg(f.Leader.Track),
        };
        var limits = new LimitContext
        {
            FloorY = FormationWing.FloorFor(f, i, (slot.Pos - s.Pos).Horizontal.Length),
            NearFloorY = f.NearFloorY[i], HasNearFloor = f.HasNearFloor[i],
            Clearance = f.Clearance, Aggression = intent.Aggression, CollisionBias = f.Bias[i],
        };
        ControlOutput o = m.Pipeline.Step(m.Pipeline.Guide(intent, s, p), s, limits, p, dt);
        ControlWriter.Fly(aircraft, o, p.Class);
        return true;
    }

    /// <summary>Too slow or too badly damaged for our controller: the game's own autopilot takes it along.</summary>
    private void Hand(Aircraft a, in RefState to, float speed)
    {
        if (rotary)
        {
            a.autopilot.AutoAim(to.Pos.ToGlobal(), Mathf.Max(Order.AltitudeM, 30f), Vector3.zero, to.Vel.ToUnity(), followTerrain: true);
            return;
        }
        a.GetInputs().throttle = Mathf.Clamp01(a.GetAircraftParameters().cruiseThrottle + (speed - a.speed) * 0.02f);
        a.autopilot.AutoAim((to.Pos + to.Vel * 12f).ToGlobal(), aimVelocity: true, ignoreCollisions: false, runwayAlign: false, effort: 0.4f,
            bankAllowed: 60f, followTerrain: true, altitudeHold: Mathf.Max(a.radarAlt, 150f), targetVelocity: Vector3.zero);
    }

    /// <summary>Moves the formation on; the first member to ask in a physics step does it for all of them.</summary>
    private void Step()
    {
        float now = Time.fixedTime, dt = Time.fixedDeltaTime;
        if (now == steppedAt) return;
        bool restart = !Formed;
        steppedAt = now;
        if (restart)
        {
            turn = 0;
            lag = 0f;
            floor = new TerrainFloor();
            anchor?.Sensor.Restart();
        }

        int count = Mathf.Min(members.Count, inputs.Length);
        float slowest = 0f;
        Member first = null;
        for (int i = 0; i < count; i++)
        {
            Member m = members[i];
            AirframeProfile p = m.Profile;
            bool here = m.Sampled;
            if (restart || !here) m.Sensor.Restart();
            if (here)
            {
                m.State = m.Sensor.Read(m.Aircraft, dt);
                first ??= m;
                slowest = Mathf.Max(slowest, p.MinimumSpeed(1f));
            }
            bool probed = !float.IsNaN(m.Ahead);
            inputs[i] = new WingMemberInput
            {
                State = m.State, Capability = new MemberCapability { MaxSpeed = p.MaxSpeed, MinSpeed = p.MinimumSpeed(1f) },
                Radius = p.MaxRadius, NearFloorY = m.Near, HasNearFloor = probed, OwnFloorY = m.Floor.Value, HasOwnFloor = probed,
                Role = FormationRole.Slot, Id = m.Aircraft.GetInstanceID(), MissingSample = !here, Away = !here,
            };
        }

        AnchorSample lead;
        if (anchor != null)
        {
            bool here = anchor.Aircraft != null && !anchor.Aircraft.disabled;
            if (here) anchor.State = anchor.Sensor.Read(anchor.Aircraft, dt);
            lead = new AnchorSample
            {
                Kind = AnchorKind.Aircraft, Pos = anchor.State.Pos, Vel = anchor.State.Vel, BankDeg = anchor.State.BankDeg,
                Fwd = anchor.State.Fwd, Present = here, Airborne = here && !anchor.Aircraft.IsLanded(), CanHover = rotary,
            };
        }
        else
        {
            if (restart)
            {
                path.Start(first.State.Pos, first.State.Vel, first.State.Fwd);
                wing.ResetLeader();
            }
            path.Step(Order, floor.Value, 1.25f * slowest, lag, rotary, dt);
            lead = new AnchorSample
            {
                Kind = AnchorKind.Aircraft, Pos = path.Pos, Vel = path.Vel, BankDeg = path.BankDeg,
                Fwd = Vec3.FromHeading(path.HeadingDeg), Present = true, Airborne = true, CanHover = rotary,
            };
        }

        Look(lead, count, dt);
        float clearance = rotary ? HeloClearance : JetClearance;
        WingFrame f = wing.Update(lead, separateBody: anchor == null, default, inputs, count, null, 0, floor.Value, clearance,
            anchor?.Profile.MaxRadius ?? 0f, dt);
        lag = 0f;
        for (int i = 0; i < count; i++)
        {
            Member m = members[i];
            if (!m.Sampled) continue;
            m.OffPlace = (f.Slots[i].Ref.Pos - m.State.Pos).Length;
            lag = Mathf.Max(lag, m.OffPlace - LagSlack);
        }
    }

    private void Look(in AnchorSample lead, int count, float dt)
    {
        int now = turn;
        turn = (turn + 1) % ProbeTurns;
        if (now == 0)
        {
            float ahead = TerrainProbe.LookAhead(lead.Pos, lead.Vel);
            if (!rotary) ahead = Mathf.Max(ahead, TerrainProbe.LookAheadFar(lead.Pos, lead.Vel));
            for (int i = 0; i < count; i++)
            {
                Member m = members[i];
                if (m.Sampled && !float.IsNaN(m.Ahead) && m.OffPlace < WithFlight) ahead = Mathf.Max(ahead, m.Ahead);
            }
            floor.Update(ahead, ProbeTurns * dt);
        }
        else if (now <= count && members[now - 1].Sampled)
        {
            Member m = members[now - 1];
            m.Ahead = TerrainProbe.LookAhead(m.State.Pos, m.State.Vel, out m.Near);
            m.Floor.Update(m.Ahead, ProbeTurns * dt);
        }
    }

    private int IndexOf(Aircraft aircraft)
    {
        for (int i = 0; i < members.Count; i++)
            if (members[i].Aircraft == aircraft) return i;
        return -1;
    }
}
