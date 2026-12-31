using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain;

internal enum TaskKind : byte { Form, Move, Route, Patrol, Orbit, Hold }

internal enum FollowOn : byte { Default, Orbit, Form }

internal enum ArrivalAction : byte { None, Orbit, Land, Cargo }

internal struct Waypoint
{
    public float X, Z, Altitude, Speed;
    public ArrivalAction Action;
    public float Seconds;

    public static Waypoint At(float x, float z) => new Waypoint { X = x, Z = z, Altitude = float.NaN, Speed = float.NaN };
}

internal sealed class WingTask
{
    public TaskKind Kind;
    public Waypoint[] Points = Array.Empty<Waypoint>();
    public bool Loop;
    public bool Left;
    public float Seconds;
    public float HeadingDeg;
    public float Altitude = float.NaN, Speed = float.NaN;
    public FollowOn Then = FollowOn.Default;
    public bool Scout;
    public Waypoint Center;
    public float GuardRadius;

    internal WingTask Copy()
    {
        var task = (WingTask)MemberwiseClone();
        task.Points = (Waypoint[])Points.Clone();
        return task;
    }

    public static WingTask Form() => new WingTask { Kind = TaskKind.Form };
    public static WingTask Move(Waypoint to) => new WingTask { Kind = TaskKind.Move, Points = new[] { to } };
    public static WingTask Route(params Waypoint[] points) => new WingTask { Kind = TaskKind.Route, Points = points };
    public static WingTask Patrol(bool loop, params Waypoint[] points) =>
        new WingTask { Kind = TaskKind.Patrol, Points = points, Loop = loop };
    public static WingTask Orbit(Waypoint at, float seconds = 0f) =>
        new WingTask { Kind = TaskKind.Orbit, Points = new[] { at }, Seconds = seconds };

    public static WingTask Cap(Waypoint at, float radius) =>
        new WingTask { Kind = TaskKind.Orbit, Points = new[] { at }, Center = at, GuardRadius = AreaGuard.Clamp(radius) };

    public static WingTask Sweep(Waypoint at, float radius)
    {
        float r = AreaGuard.Clamp(radius);
        return new WingTask { Kind = TaskKind.Patrol, Loop = true, Points = AreaGuard.Circuit(at, r), Center = at, GuardRadius = r };
    }

    public static WingTask Hold(Waypoint at, float headingDeg, float seconds = 0f) =>
        new WingTask { Kind = TaskKind.Hold, Points = new[] { at }, HeadingDeg = headingDeg, Seconds = seconds };
}

internal struct OrderResult
{
    public bool Accepted;
    public string Reason;
    public string Ack;
    public int Element;

    public static OrderResult Ok => new OrderResult { Accepted = true, Element = -1 };
    public static OrderResult Refused(string reason) => new OrderResult { Reason = reason, Element = -1 };
    public static OrderResult Acked(string ack, int element = -1) => new OrderResult { Accepted = true, Ack = ack, Element = element };
}

internal struct WingSnapshot
{
    public int Members, Recovering;
    public Vec3 AnchorPos, AnchorVel;
    public bool AnchorPresent;
    public Vec3 AnchorFwd;
    public float AnchorBankDeg;
    public bool AnchorAirborne;
    public bool WingAirborne;
    public Vec3 Centroid, MeanVel;
    public float CruiseSpeed, MinSpeed;
    public bool AllRotary;
    public float FloorY;
    public float MapHalfX, MapHalfZ;
}

internal static class AreaGuard
{
    public static float MinRadius = 2000f, MaxRadius = 40000f, CapRadius = 8000f, SweepRadius = 12000f, MinLeash = 10000f;
    public static float LeashFactor = 1.5f;
    public static float ReEngageSeconds = 20f;
    public const int SweepPoints = 6;
    public static float SweepCircuit = 0.6f;

    public static float Clamp(float radius) =>
        float.IsNaN(radius) ? CapRadius : radius < MinRadius ? MinRadius : radius > MaxRadius ? MaxRadius : radius;

    public static string Word(WingTask t) =>
        t == null || t.GuardRadius <= 0f ? null : t.Kind == TaskKind.Patrol ? "SWEEP" : "CAP";

    public static bool Inside(WingTask t, Vec3 p)
    {
        if (t == null || t.GuardRadius <= 0f) return false;
        float dx = p.X - t.Center.X, dz = p.Z - t.Center.Z;
        return dx * dx + dz * dz <= t.GuardRadius * t.GuardRadius;
    }

    public static float Leash(WingTask t) =>
        t == null || t.GuardRadius <= 0f ? 0f : Math.Max(MinLeash, LeashFactor * t.GuardRadius);

    public static bool MayEngage(WingTask t, float fromCentre, float sinceTakeBack) =>
        t != null && t.GuardRadius > 0f && fromCentre <= Leash(t) && !(sinceTakeBack < ReEngageSeconds);

    public static Waypoint[] Circuit(Waypoint center, float radius)
    {
        var points = new Waypoint[SweepPoints];
        float r = SweepCircuit * radius;
        for (int i = 0; i < SweepPoints; i++)
        {
            double a = 2.0 * Math.PI * i / SweepPoints;
            points[i] = new Waypoint
            {
                X = center.X + (float)(Math.Sin(a) * r), Z = center.Z + (float)(Math.Cos(a) * r),
                Altitude = center.Altitude, Speed = center.Speed,
            };
        }
        return points;
    }
}

/// <summary>
/// Invisible lead aircraft that a tasked wing formates on: flies route legs, orbits and helicopter hovers with gentle bank,
/// climb and speed limits.
/// </summary>
internal sealed class TaskLead
{
    public static float MaxBankDeg = 25f, OrbitBankDeg = 20f, RollRateDps = 30f, SpeedRate = 2f;
    public static float MaxGammaDeg = 5f, GammaRateDps = 2f, ClimbTau = 20f;
    public static float UrgentClimbMetres = 50f, UrgentGammaDeg = 15f;
    public static float CourseGain = 1.5f, Capture = 1500f, OrbitTurnInMaxDeg = 70f;
    public static float HoverBrake = 1f, HoverStop = 5f, HoverFace = 30f, HoverYawDps = 20f, MinOrbitRadius = 300f;
    public static float HoverClimbRate = 3f, HoverClimbTau = 5f;

    public readonly bool CanHover;

    public TaskLead(Vec3 position, Vec3 velocity, bool canHover) : this(position, velocity, canHover, Vec3.Zero, 0f) { }

    public TaskLead(Vec3 position, Vec3 velocity, bool canHover, Vec3 fwd, float bankDeg)
    {
        Position = position;
        Speed = velocity.Length;
        HeadingDeg = velocity.Horizontal.SqrLength > 1f ? Vec3.HeadingDeg(velocity)
            : fwd.Horizontal.SqrLength > 1e-4f ? Vec3.HeadingDeg(fwd) : 0f;
        GammaDeg = Speed > 1f ? Scalar.Clamp((float)Math.Asin(Scalar.Clamp(velocity.Y / Speed, -1f, 1f)) * Scalar.Rad2Deg, -MaxGammaDeg, MaxGammaDeg) : 0f;
        BankDeg = Scalar.Clamp(bankDeg, -MaxBankDeg, MaxBankDeg);
        CanHover = canHover;
        track = Vec3.FromHeading(HeadingDeg);
    }

    private Vec3 track, slide;
    private float climb;
    private bool sliding;

    public Vec3 Position { get; private set; }
    public float Speed { get; private set; }
    public float HeadingDeg { get; private set; }
    public float BankDeg { get; private set; }
    public float GammaDeg { get; private set; }

    public Vec3 Velocity => sliding
        ? track * Speed + Vec3.Up * climb
        : Vec3.FromHeading(HeadingDeg, Speed * Cos(GammaDeg)) + Vec3.Up * (Speed * Sin(GammaDeg));

    public static float OrbitRadius(float speed) =>
        Math.Max(MinOrbitRadius, speed * speed / (Scalar.Pull * (float)Math.Tan(OrbitBankDeg * Scalar.Deg2Rad)));

    public void FlyLeg(Vec3 from, Vec3 to, float altitude, float speed, float dt)
    {
        Vec3 dir = (to - from).Horizontal;
        if (dir.SqrLength < 1f) dir = (to - Position).Horizontal;
        if (dir.SqrLength < 1f) dir = Vec3.FromHeading(HeadingDeg);
        dir = dir.Normalized;
        var right = new Vec3(dir.Z, 0f, -dir.X);
        float cross = Vec3.Dot((Position - from).Horizontal, right);
        float turnIn = (float)Math.Atan(cross / Capture);
        Vec3 course = dir * (float)Math.Cos(turnIn) - right * (float)Math.Sin(turnIn);
        Steer(Vec3.HeadingDeg(course), 0f, altitude, speed, dt);
    }

    public void FlyOrbit(Vec3 centre, float radius, bool left, float altitude, float speed, float dt)
    {
        Vec3 rel = (Position - centre).Horizontal;
        float d = rel.Length;
        Vec3 radial = d > 1f ? rel * (1f / d) : Vec3.FromHeading(HeadingDeg - 90f);
        Vec3 tangent = left ? new Vec3(-radial.Z, 0f, radial.X) : new Vec3(radial.Z, 0f, -radial.X);
        float limit = OrbitTurnInMaxDeg * Scalar.Deg2Rad;
        float turnIn = Scalar.Clamp((float)Math.Atan(2f * (d - radius) / Math.Max(radius, 1f)), -limit, limit);
        Vec3 course = tangent * (float)Math.Cos(turnIn) - radial * (float)Math.Sin(turnIn);
        float vh = Math.Max(1f, Speed * Cos(GammaDeg));
        float feed = (float)Math.Atan(vh * vh / (Scalar.Pull * Math.Max(radius, 1f))) * Scalar.Rad2Deg;
        Steer(Vec3.HeadingDeg(course), left ? -feed : feed, altitude, speed, dt);
    }

    public void FlyHover(Vec3 point, float headingDeg, float altitude, float cruise, float dt)
    {
        Vec3 to = (point - Position).Horizontal;
        float d = to.Length;
        float speed = Math.Min(cruise, (float)Math.Sqrt(2f * HoverBrake * Math.Max(0f, d - HoverStop)));
        if (!sliding && d > HoverFace)
        {
            Steer(Vec3.HeadingDeg(to), 0f, altitude, speed, dt);
            return;
        }
        if (!sliding)
        {
            sliding = true;
            slide = Velocity.Horizontal;
        }

        Vec3 want = d > 0.01f ? to * (speed / d) : Vec3.Zero;
        Vec3 change = want - slide;
        float most = SpeedRate * dt;
        if (change.Length > most) change = change * (most / change.Length);
        slide += change;
        Speed = slide.Length;
        if (Speed > 0.01f) track = slide * (1f / Speed);
        BankDeg = Slew.Step(BankDeg, 0f, RollRateDps, dt);
        GammaDeg = 0f;
        climb = float.IsNaN(altitude) ? 0f : Scalar.Clamp((altitude - Position.Y) / HoverClimbTau, -HoverClimbRate, HoverClimbRate);
        HeadingDeg = Scalar.Wrap360(HeadingDeg + Scalar.Clamp(Scalar.Wrap180(headingDeg - HeadingDeg), -HoverYawDps * dt, HoverYawDps * dt));
        Position += Velocity * dt;
    }

    public AnchorSample Sample() => new AnchorSample
    {
        Kind = AnchorKind.Aircraft, Pos = Position, Vel = Velocity, BankDeg = BankDeg, Present = true, Airborne = true,
        IsPlayer = false, Fwd = Vec3.FromHeading(HeadingDeg), CanHover = CanHover,
    };

    private void Steer(float courseDeg, float bankFeedDeg, float altitude, float speed, float dt)
    {
        sliding = false;
        float error = Scalar.Wrap180(courseDeg - HeadingDeg);
        Speed = Slew.Step(Speed, Math.Max(CanHover ? 0f : 1f, speed), SpeedRate, dt);
        float vh = Speed * Cos(GammaDeg);
        float up = !float.IsNaN(altitude) && altitude - Position.Y > UrgentClimbMetres ? UrgentGammaDeg : MaxGammaDeg;
        float gammaCmd = float.IsNaN(altitude) ? 0f
            : Scalar.Clamp((float)Math.Atan2(altitude - Position.Y, Math.Max(vh, 1f) * ClimbTau) * Scalar.Rad2Deg,
                -MaxGammaDeg, up);
        GammaDeg = Slew.Step(GammaDeg, gammaCmd, GammaRateDps, dt);
        if (vh > 1f)
        {
            float bankCmd = Scalar.Clamp(bankFeedDeg + CourseGain * error, -MaxBankDeg, MaxBankDeg);
            BankDeg = Slew.Step(BankDeg, bankCmd, RollRateDps, dt);
            float turn = Scalar.Pull * (float)Math.Tan(BankDeg * Scalar.Deg2Rad) / vh * Scalar.Rad2Deg;
            HeadingDeg = Scalar.Wrap360(HeadingDeg + turn * dt);
        }
        else
        {
            BankDeg = Slew.Step(BankDeg, 0f, RollRateDps, dt);
            HeadingDeg = Scalar.Wrap360(HeadingDeg + Scalar.Clamp(error, -HoverYawDps * dt, HoverYawDps * dt));
        }
        Position += Velocity * dt;
    }

    private static float Cos(float deg) => (float)Math.Cos(deg * Scalar.Deg2Rad);
    private static float Sin(float deg) => (float)Math.Sin(deg * Scalar.Deg2Rad);
}

/// <summary>
/// Runs the current task of one wing element (move, route, patrol, orbit, hold): checks it, steps through waypoints, steers
/// its invisible lead and decides what follows.
/// </summary>
internal sealed class WingPlanner
{
    public const int MaxPoints = 16;
    public static float ArriveRadius = 800f, SettleArriveRadius = 150f;
    public static float CruiseFraction = 0.85f, MinSpeedMargin = 0.1f, LeadClearance = 150f, MaxAltitude = 15000f;

    public readonly int Element;
    public WingTask Current { get; private set; }
    public TaskLead Lead { get; private set; }
    public int Leg { get; private set; } = -1;
    public bool Active => Current != null;

    private int direction;
    private Vec3 legStart;
    private float defaultAltitude, finishAt;
    private float? resumeRouteAt;
    private ArrivalAction arrival;
    private bool awaitingDeparture;

    public WingPlanner(int element = 0) => Element = element;

    public void Reset()
    {
        Current = null;
        Lead = null;
        Leg = -1;
        resumeRouteAt = null;
        arrival = ArrivalAction.None;
        awaitingDeparture = false;
    }

    public AnchorSample Sample() => awaitingDeparture ? default : Lead?.Sample() ?? default;

    public OrderResult Apply(WingTask task, in WingSnapshot wing, float time, WingEventRing events, TransitionReason reason)
    {
        bool form = task == null || task.Kind == TaskKind.Form;
        if (!form)
        {
            string refusal = Validate(task, wing);
            if (refusal != null) return OrderResult.Refused(refusal);
        }
        if (Active) Log(events, time, WingEventKind.TaskCancelled, reason);
        if (form)
        {
            Reset();
            return OrderResult.Ok;
        }

        Start(task.Copy(), wing, time, events, reason);
        return OrderResult.Ok;
    }

    private void Start(WingTask task, in WingSnapshot wing, float time, WingEventRing events, TransitionReason reason)
    {
        bool previouslyGrounded = awaitingDeparture;
        awaitingDeparture = !wing.WingAirborne;
        if (awaitingDeparture)
            Lead = new TaskLead(wing.Centroid, Vec3.Zero, wing.AllRotary);
        else if (Lead == null || previouslyGrounded)
            Lead = CreateLead(wing, allowAnchor: !previouslyGrounded);
        else if (Lead.CanHover != wing.AllRotary)
            Lead = new TaskLead(Lead.Position, Lead.Velocity, wing.AllRotary, Vec3.FromHeading(Lead.HeadingDeg), Lead.BankDeg);

        Current = task;
        Leg = IsRoute(task.Kind) ? 0 : -1;
        direction = 1;
        SetOrigin(wing, time);
        resumeRouteAt = null;
        arrival = ArrivalAction.None;
        Log(events, time, WingEventKind.TaskStarted, reason);
    }

    private void SetOrigin(in WingSnapshot wing, float time)
    {
        legStart = Lead.Position;
        defaultAltitude = wing.Centroid.Y;
        finishAt = Current.Seconds > 0f ? time + Current.Seconds : float.PositiveInfinity;
    }

    private static bool IsRoute(TaskKind kind) => kind == TaskKind.Move || kind == TaskKind.Route || kind == TaskKind.Patrol;

    internal static string Validate(WingTask task, in WingSnapshot wing)
    {
        if (task == null || task.Kind == TaskKind.Form) return null;
        if (wing.Members <= wing.Recovering) return "no wingman to give it to";
        if (task.Kind > TaskKind.Hold || task.Then > FollowOn.Form) return "unknown task";
        int count = task.Points?.Length ?? 0;
        if (task.Kind == TaskKind.Patrol && count < 2) return "a patrol needs two points";
        if (count == 0) return "it needs one point";
        bool multiple = task.Kind == TaskKind.Route || task.Kind == TaskKind.Patrol;
        if (count > (multiple ? MaxPoints : 1)) return multiple ? $"at most {MaxPoints} points" : "it takes one point";
        if (!OptionalRange(task.Altitude, MaxAltitude)) return "the altitude is out of range";
        if (!OptionalRange(task.Speed, float.MaxValue)) return "the speed is out of range";
        if (!Scalar.IsFinite(task.HeadingDeg) || !Duration(task.Seconds)) return "invalid heading or duration";

        foreach (Waypoint p in task.Points)
        {
            if (!Scalar.IsFinite(p.X) || !Scalar.IsFinite(p.Z)) return "a point is not a number";
            if ((wing.MapHalfX > 0f && Math.Abs(p.X) > wing.MapHalfX) ||
                (wing.MapHalfZ > 0f && Math.Abs(p.Z) > wing.MapHalfZ)) return "a point is off the map";
            if (!OptionalRange(p.Altitude, MaxAltitude)) return "a point's altitude is out of range";
            if (!OptionalRange(p.Speed, float.MaxValue)) return "a point's speed is out of range";
            if (p.Action > ArrivalAction.Cargo || !Duration(p.Seconds)) return "invalid waypoint action or duration";
        }
        return null;
    }

    private static bool OptionalRange(float value, float maximum) => float.IsNaN(value) || (value >= 0f && value <= maximum);
    private static bool Duration(float value) => Scalar.IsFinite(value) && value >= 0f;

    public ArrivalAction TakeArrival()
    {
        var action = arrival;
        arrival = ArrivalAction.None;
        return action;
    }

    public bool Skip(in WingSnapshot wing, float time, WingEventRing events)
    {
        if (Leg < 0) return false;
        Advance(wing, time, events);
        return true;
    }

    public void Step(in WingSnapshot wing, float time, float dt, WingEventRing events)
    {
        if (!Active) return;
        if (wing.Members <= wing.Recovering)
        {
            Log(events, time, WingEventKind.TaskFailed, TransitionReason.NoWing);
            Reset();
            return;
        }
        if (dt <= 0f || !Scalar.IsFinite(dt)) return;
        if (awaitingDeparture)
        {
            if (!wing.WingAirborne) return;
            Lead = CreateLead(wing, allowAnchor: false);
            SetOrigin(wing, time);
            awaitingDeparture = false;
        }

        if (Leg < 0 && time >= finishAt)
        {
            Complete(wing, time, events);
            return;
        }
        if (resumeRouteAt.HasValue && time >= resumeRouteAt.Value)
        {
            Advance(wing, time, events);
            return;
        }

        Waypoint waypoint = Current.Points[Leg < 0 ? 0 : Leg];
        Vec3 to = new Vec3(waypoint.X, Lead.Position.Y, waypoint.Z);
        float altitude = !float.IsNaN(waypoint.Altitude) ? waypoint.Altitude : Current.Altitude;
        if (float.IsNaN(altitude)) altitude = defaultAltitude;
        if (!float.IsNaN(wing.FloorY)) altitude = Math.Max(altitude, wing.FloorY + LeadClearance);
        float cruise = wing.CruiseSpeed > 0f ? wing.CruiseSpeed : Math.Max(Lead.Speed, 1f);
        float minimum = MinimumSpeed(wing);
        float requested = !float.IsNaN(waypoint.Speed) ? waypoint.Speed : Current.Speed;
        float speed = Scalar.Clamp(float.IsNaN(requested) ? CruiseFraction * cruise : requested, minimum, Math.Max(minimum, cruise));

        if (Leg < 0 || resumeRouteAt.HasValue)
        {
            if (Current.Kind == TaskKind.Hold && Lead.CanHover) Lead.FlyHover(to, Current.HeadingDeg, altitude, speed, dt);
            else Lead.FlyOrbit(to, TaskLead.OrbitRadius(speed), Current.Left, altitude, speed, dt);
            return;
        }

        Vec3 before = Lead.Position;
        bool settling = waypoint.Action == ArrivalAction.Land || waypoint.Action == ArrivalAction.Cargo;
        if (settling && Lead.CanHover) Lead.FlyHover(to, Current.HeadingDeg, altitude, speed, dt);
        else
        {
            if (Vec3.Dot((to - before).Horizontal, (to - legStart).Horizontal) < 0f) legStart = before;
            Lead.FlyLeg(legStart, to, altitude, speed, dt);
        }
        float radius = settling ? SettleArriveRadius : ArriveRadius;
        if (!PassedWithin(before, Lead.Position, to, radius)) return;

        Log(events, time, WingEventKind.WaypointReached, TransitionReason.None);
        if (waypoint.Action == ArrivalAction.Orbit && waypoint.Seconds > 0f)
            resumeRouteAt = time + waypoint.Seconds;
        else
        {
            Advance(wing, time, events);
            if (waypoint.Action == ArrivalAction.Land || waypoint.Action == ArrivalAction.Cargo) arrival = waypoint.Action;
        }
    }

    internal static bool PassedWithin(Vec3 from, Vec3 to, Vec3 waypoint, float radius)
    {
        Vec3 travel = (to - from).Horizontal;
        Vec3 offset = (waypoint - from).Horizontal;
        float lengthSquared = travel.SqrLength;
        float t = lengthSquared > 0f ? Scalar.Clamp01(Vec3.Dot(offset, travel) / lengthSquared) : 0f;
        return (offset - travel * t).SqrLength <= radius * radius;
    }

    private void Advance(in WingSnapshot wing, float time, WingEventRing events)
    {
        resumeRouteAt = null;
        Waypoint previous = Current.Points[Leg];
        legStart = new Vec3(previous.X, Lead.Position.Y, previous.Z);
        int next = Leg + direction;
        int count = Current.Points.Length;
        if (next >= 0 && next < count) Leg = next;
        else if (Current.Kind != TaskKind.Patrol) Complete(wing, time, events);
        else if (Current.Loop) Leg = 0;
        else
        {
            direction = -direction;
            Leg += direction;
        }
    }

    private void Complete(in WingSnapshot wing, float time, WingEventRing events)
    {
        WingTask done = Current;
        Log(events, time, WingEventKind.TaskCompleted, TransitionReason.None);
        bool orbit = done.Then == FollowOn.Orbit ||
            (done.Then == FollowOn.Default && (done.Kind == TaskKind.Move || done.Kind == TaskKind.Route));
        if (!orbit)
        {
            Reset();
            return;
        }
        var next = WingTask.Orbit(done.Points[done.Points.Length - 1]);
        next.Altitude = done.Altitude;
        next.Speed = done.Speed;
        next.Left = done.Left;
        next.Scout = done.Scout;
        Start(next, wing, time, events, TransitionReason.FollowOn);
    }

    private static float MinimumSpeed(in WingSnapshot wing) =>
        wing.AllRotary ? 0f : (RolePolicy.RecoverFactor + MinSpeedMargin) * wing.MinSpeed;

    private static TaskLead CreateLead(in WingSnapshot wing, bool allowAnchor)
    {
        bool useAnchor = allowAnchor && wing.AnchorPresent && wing.AnchorAirborne;
        Vec3 velocity = useAnchor ? wing.AnchorVel : wing.MeanVel;
        Vec3 forward = useAnchor ? wing.AnchorFwd : wing.MeanVel.Horizontal;
        float minimum = MinimumSpeed(wing);
        float cruise = wing.CruiseSpeed > 0f ? wing.CruiseSpeed : velocity.Length;
        float speed = Scalar.Clamp(velocity.Length, minimum, Math.Max(minimum, cruise));
        Vec3 direction = velocity.SqrLength > 1f ? velocity.Normalized : forward.Horizontal.Normalized;
        if (direction.SqrLength < 0.01f) direction = Vec3.Forward;
        return new TaskLead(useAnchor ? wing.AnchorPos : wing.Centroid, direction * speed, wing.AllRotary, forward,
            useAnchor ? wing.AnchorBankDeg : 0f);
    }

    private void Log(WingEventRing events, float time, WingEventKind kind, TransitionReason reason) =>
        events?.Push(new WingEvent { Time = time, Member = -1, Kind = kind, Reason = reason, Task = Current.Kind, Element = (byte)Element });
}

internal enum OrderKind : byte
{
    FormUp, Task, Rtb, Refit, Engage, Attack, Splash, BreakOff, BogeyDope, ClearSix, LandHere, TakeOff, DeliverCargo,
    Rescue, EscortMe, EscortTarget, Release, Dismiss, Recruit, Call, SetShape, NextShape, NextFamily, SetSpacing, Stack,
    Afterburner, SetDoctrine, NextDoctrine, SkipLeg, RenameElement,
    Eject, SetOverride, Maneuver, Ecm, ClearDoctrine,
    SkywellRearm, SkywellCancel,
}

internal enum ScopeKind : byte { Wing, Element, Members }

internal enum OrderSource : byte { Player, Plan, Rule }

internal struct WingScope
{
    public const int MaxMembers = 8, MaxElements = 4;
    public ScopeKind Kind;
    public int Element;
    public uint[] Members;

    public static WingScope Wing => default;
    public static WingScope OfElement(int element) => new WingScope { Kind = ScopeKind.Element, Element = element };
    public static WingScope OfMembers(params uint[] ids) => new WingScope { Kind = ScopeKind.Members, Members = ids };
}

internal struct CallSpec
{
    public const string YourLoadout = "YOURS";
    public string Airframe, Field, Pilot, Fit;
    public float Fuel;
}

internal sealed class WingOrder
{
    public const int MaxUnits = 8, MaxText = 64;
    public OrderKind Kind;
    public WingScope Scope;
    public WingTask Task;
    public uint[] Units;
    public float Number;
    public string Text;
    public bool Flag;
    public CallSpec Call;
    public OrderSource Source;

    public TransitionReason Reason =>
        Source == OrderSource.Plan ? TransitionReason.Plan : Source == OrderSource.Rule ? TransitionReason.Rule : TransitionReason.Commanded;

    public static WingOrder Of(OrderKind kind, WingScope scope = default) => new WingOrder { Kind = kind, Scope = scope };

    public static WingOrder Tasked(WingTask task, WingScope scope = default) =>
        new WingOrder { Kind = OrderKind.Task, Task = task, Scope = scope };
}

internal struct ScopeTarget
{
    public int Element, From;
    public bool Everyone, Detached;
    public string Reason;
}

/// <summary>
/// Keeps which wingman belongs to element A, B, C or D, with element names, and splits selected wingmen into a free element
/// when an order is meant for them alone.
/// </summary>
internal sealed class ElementRoster
{
    public const int MaxElements = WingScope.MaxElements, MaxName = 12;
    private readonly Dictionary<uint, int> elements = new Dictionary<uint, int>();
    private readonly List<uint> members = new List<uint>();
    private readonly int[] counts = new int[MaxElements];
    private readonly string[] names = new string[MaxElements];
    private readonly List<uint> selection = new List<uint>();
    private readonly List<int> formerElements = new List<int>();
    private readonly string[] formerNames = new string[MaxElements];

    public static string Letter(int element) => ((char)('A' + element)).ToString();
    public int Count(int element) => element >= 0 && element < MaxElements ? counts[element] : 0;
    public bool InUse(int element) => element == 0 || Count(element) != 0;
    public string Name(int element) => names[element] ?? Letter(element);
    public int ElementOf(uint id) => elements.TryGetValue(id, out int element) ? element : 0;

    public void Add(uint id)
    {
        if (elements.ContainsKey(id)) return;
        members.Add(id);
        elements.Add(id, 0);
        counts[0]++;
    }

    public void Remove(uint id)
    {
        if (!elements.TryGetValue(id, out int element)) return;
        elements.Remove(id);
        members.Remove(id);
        Vacate(element);
    }

    public string Rename(int element, string name)
    {
        if (!InUse(element)) return "no such element";
        string value = (name ?? "").Trim().ToUpperInvariant();
        if (value.Length == 0) return "no name";
        if (value.Length > MaxName) return "name too long";
        names[element] = value;
        return null;
    }

    public string Check(in WingScope scope)
    {
        switch (scope.Kind)
        {
            case ScopeKind.Wing: return null;
            case ScopeKind.Element: return InUse(scope.Element) ? null : "element " + Letter(scope.Element) + " is empty";
            case ScopeKind.Members:
                if (scope.Members != null)
                    foreach (uint id in scope.Members)
                        if (elements.ContainsKey(id)) return null;
                return "nobody selected is in the wing";
            default: return "no such scope";
        }
    }

    public ScopeTarget Resolve(in WingScope scope)
    {
        selection.Clear();
        formerElements.Clear();
        string refusal = Check(scope);
        if (refusal != null) return new ScopeTarget { Element = -1, Reason = refusal };
        if (scope.Kind == ScopeKind.Wing) return new ScopeTarget { Everyone = true };
        if (scope.Kind == ScopeKind.Element) return new ScopeTarget { Element = scope.Element };

        foreach (uint id in scope.Members)
            if (elements.ContainsKey(id) && !selection.Contains(id)) selection.Add(id);
        if (selection.Count == members.Count) return new ScopeTarget { Everyone = true };

        int source = elements[selection[0]];
        bool sameElement = true;
        foreach (uint id in selection)
            if (elements[id] != source) sameElement = false;
        if (sameElement && counts[source] == selection.Count) return new ScopeTarget { Element = source };

        int free = 1;
        while (free < MaxElements && counts[free] != 0) free++;
        if (free == MaxElements) return new ScopeTarget { Element = -1, Reason = "all four elements are in use" };

        Array.Copy(names, formerNames, MaxElements);
        foreach (uint id in selection)
        {
            formerElements.Add(elements[id]);
            Move(id, free);
        }
        return new ScopeTarget { Element = free, Detached = true, From = source };
    }

    public void UndoDetach()
    {
        if (formerElements.Count == 0) return;
        for (int i = 0; i < formerElements.Count; i++)
            if (elements.ContainsKey(selection[i])) Move(selection[i], formerElements[i]);
        Array.Copy(formerNames, names, MaxElements);
        formerElements.Clear();
    }

    public void Rejoin(uint id)
    {
        if (elements.TryGetValue(id, out int element) && element != 0) Move(id, 0);
    }

    public void Merge(int element)
    {
        if (element <= 0 || !InUse(element)) return;
        foreach (uint id in members)
            if (elements[id] == element) Move(id, 0);
    }

    private void Move(uint id, int destination)
    {
        Vacate(elements[id]);
        elements[id] = destination;
        counts[destination]++;
    }

    private void Vacate(int element)
    {
        counts[element]--;
        if (element != 0 && counts[element] == 0) names[element] = null;
    }
}

/// <summary>Behaviour settings that differ for single wingmen (targets, reach, weapons, radar), laid over the doctrine of their element.</summary>
internal sealed class MemberDoctrines
{
    public const int Max = 8;

    private struct Slot
    {
        public uint Id;
        public bool HasBase;
        public WingDoctrine Base;
        public byte Mask;
        public WingDoctrine Over;
    }

    private readonly Slot[] slots = new Slot[Max];

    public static bool PerAircraft(DoctrineAxis axis) =>
        axis == DoctrineAxis.Targets || axis == DoctrineAxis.Reach || axis == DoctrineAxis.Weapons || axis == DoctrineAxis.Radar;

    public WingDoctrine Resolve(uint id, WingDoctrine element)
    {
        int i = Find(id);
        if (i < 0) return element;
        WingDoctrine d = slots[i].HasBase ? slots[i].Base : element;
        byte mask = slots[i].Mask;
        for (int a = (int)DoctrineAxis.Targets; a <= (int)DoctrineAxis.Radar; a++)
            if ((mask & (1 << a)) != 0) d = d.With((DoctrineAxis)a, slots[i].Over.Get((DoctrineAxis)a));
        return d;
    }

    public bool Has(uint id, DoctrineAxis axis)
    {
        int i = Find(id);
        return i >= 0 && (slots[i].HasBase || (slots[i].Mask & (1 << (int)axis)) != 0);
    }

    public bool SetOverride(uint id, DoctrineAxis axis, byte value)
    {
        if (!PerAircraft(axis)) return false;
        int i = Claim(id);
        if (i < 0) return false;
        slots[i].Over = slots[i].Over.With(axis, value);
        slots[i].Mask |= (byte)(1 << (int)axis);
        return true;
    }

    public bool SetBase(uint id, WingDoctrine d)
    {
        int i = Claim(id);
        if (i < 0) return false;
        slots[i].HasBase = true;
        slots[i].Base = d;
        slots[i].Mask = 0;
        return true;
    }

    public bool Has(uint id) => Find(id) >= 0;

    public bool Forget(uint id)
    {
        int i = Find(id);
        if (i < 0) return false;
        slots[i] = default;
        return true;
    }

    public void Clear() => Array.Clear(slots, 0, slots.Length);

    private int Find(uint id)
    {
        if (id == 0u) return -1;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].Id == id) return i;
        return -1;
    }

    private int Claim(uint id)
    {
        if (id == 0u) return -1;
        int i = Find(id);
        if (i >= 0) return i;
        for (i = 0; i < slots.Length; i++)
            if (slots[i].Id == 0u)
            {
                slots[i].Id = id;
                return i;
            }
        return -1;
    }
}

internal sealed class ElementSettings
{
    public readonly MemberDoctrines Members = new MemberDoctrines();

    private readonly string[] shapes = new string[ElementRoster.MaxElements];
    private readonly WingDoctrine?[] doctrines = new WingDoctrine?[ElementRoster.MaxElements];

    public string ShapeOf(int e, string wingShape) => e > 0 && shapes[e] != null ? shapes[e] : wingShape;

    public WingDoctrine DoctrineOf(int e, WingDoctrine wing) => e > 0 && doctrines[e].HasValue ? doctrines[e].Value : wing;

    public bool HasDoctrine(int e) => e > 0 && e < doctrines.Length && doctrines[e].HasValue;

    public void SetShape(int e, string id)
    {
        if (e > 0) shapes[e] = id;
    }

    public void SetDoctrine(int e, WingDoctrine d)
    {
        if (e > 0) doctrines[e] = d;
    }

    public void Copy(int from, int to)
    {
        if (to <= 0) return;
        shapes[to] = from > 0 ? shapes[from] : null;
        doctrines[to] = from > 0 ? doctrines[from] : null;
    }

    public void Forget(int e)
    {
        if (e <= 0) return;
        shapes[e] = null;
        doctrines[e] = null;
    }

    public void Clear()
    {
        for (int e = 1; e < ElementRoster.MaxElements; e++) Forget(e);
        Members.Clear();
    }
}

internal struct EjectFacts
{
    public bool Host;
    public bool Released, PlayerFlown;
    public bool Lost;
    public bool PilotDead;
    public bool Ejected;
    public bool Supervised;
    public GroundPhase Phase;
    public bool Landing;
    public bool SettledDown;
    public float RadarAlt, Speed;
}

internal static class EjectRules
{
    public static float LandedHeight = 5f, LandedSpeed = 2.5f;
    public static float HoverSpeed = 2f;

    public static bool Guarded(bool disabled, bool released, bool supervised, bool landing) =>
        !disabled && !released && (supervised || landing);

    public static string Refusal(in EjectFacts f)
    {
        if (!f.Host) return "host only";
        if (f.Released || f.PlayerFlown) return "not flying for the wing";
        if (f.Lost) return "aircraft already lost";
        if (f.PilotDead) return "pilot dead";
        if (f.Ejected) return "already ejected";
        if (f.Supervised)
            return f.Phase == GroundPhase.ClimbOut || f.Phase == GroundPhase.LiftOff ? "still climbing out" : "on the ground, send it home";
        if (f.Landing) return "landing";
        if (f.SettledDown || (f.RadarAlt < LandedHeight && f.Speed < LandedSpeed)) return "on the ground";
        if (f.Speed < HoverSpeed) return "hovering, land it or send it home";
        return null;
    }
}

/// <summary>
/// Checks the form of a wing order before anything runs it: scope, target count, text length, number ranges, and that
/// ejection or Skywell comes from the player.
/// </summary>
internal static class OrderValidator
{
    public static float MaxStack = 1000f;

    private static bool Long(string s) => s != null && s.Length > WingOrder.MaxText;

    public static string Check(WingOrder o)
    {
        if (o == null) return "no order";
        switch (o.Scope.Kind)
        {
            case ScopeKind.Wing: break;
            case ScopeKind.Element:
                if (o.Scope.Element < 0 || o.Scope.Element >= WingScope.MaxElements) return "no such element";
                break;
            case ScopeKind.Members:
                if (o.Scope.Members == null || o.Scope.Members.Length == 0) return "nobody selected";
                if (o.Scope.Members.Length > WingScope.MaxMembers) return "too many selected";
                break;
            default: return "no such scope";
        }
        switch (o.Kind)
        {
            case OrderKind.Task:
                return o.Task == null ? "no task" : null;
            case OrderKind.Attack:
            case OrderKind.EscortTarget:
                if (o.Units == null || o.Units.Length == 0) return "no target";
                return o.Units.Length > WingOrder.MaxUnits ? "too many targets" : null;
            case OrderKind.Recruit:
                if (o.Units == null || o.Units.Length == 0) return "nothing selected to adopt";
                return o.Units.Length > WingOrder.MaxUnits ? "too many selected" : null;
            case OrderKind.SetShape:
            case OrderKind.SetDoctrine:
            case OrderKind.RenameElement:
                if (string.IsNullOrEmpty(o.Text)) return "no name";
                return o.Text.Length > WingOrder.MaxText ? "name too long" : null;
            case OrderKind.Call:
            {
                if (!(o.Number >= 1f && o.Number <= 7f)) return "call 1 to 7 aircraft";
                CallSpec c = o.Call;
                if (!(c.Fuel >= 0f && c.Fuel <= 1f)) return "no such fuel level";
                return Long(c.Airframe) || Long(c.Field) || Long(c.Pilot) || Long(c.Fit) ? "name too long" : null;
            }
            case OrderKind.Stack:
                return !float.IsNaN(o.Number) && Math.Abs(o.Number) <= MaxStack ? null : "stack out of range";
            case OrderKind.SetSpacing:
                return o.Number >= 0f && o.Number <= 3f ? null : "no such spacing";
            case OrderKind.SetOverride:
            {
                float n = o.Number;
                if (!(n >= 0f && n <= (float)DoctrineAxis.Radar) || n != (int)n) return "no such doctrine setting";
                return WingDoctrine.TryAxisValue((DoctrineAxis)(int)n, o.Text, out _) ? null : "no such value";
            }
            case OrderKind.Maneuver:
            {
                float n = o.Number;
                return n >= 0f && n <= (float)ReactionKind.Beam && n == (int)n ? null : "no such maneuver";
            }
            case OrderKind.ClearDoctrine:
                return o.Scope.Kind == ScopeKind.Members ? null : "select the aircraft";
            case OrderKind.SkywellRearm:
            case OrderKind.SkywellCancel:
                return o.Source == OrderSource.Player ? null : "only you can request Skywell";
            case OrderKind.Eject:
                if (o.Scope.Kind != ScopeKind.Members || o.Scope.Members.Length != 1) return "eject one wingman at a time";
                if (o.Source != OrderSource.Player) return "only you can order an ejection";
                return o.Flag ? null : "not confirmed";
            default:
                return null;
        }
    }
}
