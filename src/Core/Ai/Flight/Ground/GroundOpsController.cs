using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Ground;

internal enum GroundEventKind : byte
{
    Taxiing,
    HoldingShort,
    LiningUp,
    Rolling,
    Airborne,
    Rerouted,
    Relocated,
    DepartureAborted,
    Parked,
    PulledAside,
    Landed,
    LandingFailed,
    Serviced,
    Reserved,
}

internal struct GroundCommand
{
    public float Curvature, Speed;
    public bool Stop;
}

internal static class GroundGuidance
{
    public static float Lookahead = 12f, LookaheadTime = 1.5f, TaxiSpeed = 12f, TurnAccel = 1.5f, BrakeDecel = 1.5f, StopRadius = 1f;
    public static float MinTurnRadius = 15f;
    public static int ProgressWindow = 3;

    public static GroundCommand Pursue(Vec3[] path, ref int progress, in AircraftState s, float stopDistance, bool extendEnd = false)
    {
        if (stopDistance < StopRadius || path == null || path.Length < 2) return new GroundCommand { Stop = true };
        Vec3 pos = s.Pos.Horizontal;
        Vec3 fwd = s.Fwd.Horizontal.SqrLength > 1e-4f ? s.Fwd.Horizontal.Normalized : Vec3.Forward;
        Vec3 right = Vec3.Cross(Vec3.Up, fwd);
        float speed = System.Math.Max(0f, Vec3.Dot(s.Vel, fwd));

        while (progress < path.Length - 2 && Along(path[progress].Horizontal, path[progress + 1].Horizontal, pos) >= 1f) progress++;
        float nearest = SegmentDistance(path, progress, pos);
        int searchEnd = System.Math.Min(progress + ProgressWindow, path.Length - 2);
        for (int k = progress + 1; k <= searchEnd; k++)
        {
            float d = SegmentDistance(path, k, pos);
            if (d <= Lookahead && d < nearest) { nearest = d; progress = k; }
        }
        Vec3 a = path[progress].Horizontal, b = path[progress + 1].Horizontal;
        float projection = Along(a, b, pos);
        float t = Scalar.Clamp(projection, 0f, 1f);

        float lookahead = System.Math.Max(Lookahead, LookaheadTime * speed);
        Vec3 target = Walk(path, progress, a + (b - a) * t, lookahead, extendEnd);
        if (extendEnd && progress == path.Length - 2 && projection > 1f)
            target += (b - a) * (projection - 1f);
        Vec3 toTarget = target - pos;
        float d2 = System.Math.Max(toTarget.SqrLength, 1e-2f);
        float lateral = Vec3.Dot(toTarget, right);
        float curvature = 2f * lateral / d2;
        if (Vec3.Dot(toTarget, fwd) < 0f)
            curvature = (lateral < 0f ? -1f : 1f) * System.Math.Max(System.Math.Abs(curvature), 1f / MinTurnRadius);

        float limit = System.Math.Min(TaxiSpeed, (float)System.Math.Sqrt(2f * BrakeDecel * stopDistance));
        if (System.Math.Abs(curvature) > 1e-4f) limit = System.Math.Min(limit, (float)System.Math.Sqrt(TurnAccel / System.Math.Abs(curvature)));

        float reach = TaxiSpeed * TaxiSpeed / (2f * BrakeDecel) + lookahead;
        float distance = (b - (a + (b - a) * t)).Length;
        for (int k = progress + 1; k < path.Length - 1 && distance <= reach; k++)
        {
            Vec3 inDir = (path[k].Horizontal - path[k - 1].Horizontal).Normalized;
            Vec3 outDir = (path[k + 1].Horizontal - path[k].Horizontal).Normalized;
            float theta = (float)System.Math.Acos(Scalar.Clamp(Vec3.Dot(inDir, outDir), -1f, 1f));
            if (theta > 0.05f)
            {
                float corner = (float)System.Math.Sqrt(TurnAccel * lookahead / theta);
                limit = System.Math.Min(limit, (float)System.Math.Sqrt(corner * corner + 2f * BrakeDecel * distance));
            }
            distance += (path[k + 1].Horizontal - path[k].Horizontal).Length;
        }
        return new GroundCommand { Curvature = curvature, Speed = limit };
    }

    private static float SegmentDistance(Vec3[] path, int k, Vec3 p)
    {
        Vec3 a = path[k].Horizontal, b = path[k + 1].Horizontal;
        return (a + (b - a) * Scalar.Clamp(Along(a, b, p), 0f, 1f) - p).Length;
    }

    private static float Along(Vec3 a, Vec3 b, Vec3 p)
    {
        Vec3 ab = b - a;
        float len2 = ab.SqrLength;
        return len2 < 1e-6f ? 1f : Vec3.Dot(p - a, ab) / len2;
    }

    private static Vec3 Walk(Vec3[] path, int segment, Vec3 from, float distance, bool extendEnd)
    {
        Vec3 at = from;
        for (int k = segment; k < path.Length - 1; k++)
        {
            Vec3 next = path[k + 1].Horizontal;
            float leg = (next - at).Length;
            if (leg >= distance) return at + (next - at) * (distance / System.Math.Max(leg, 1e-4f));
            distance -= leg;
            at = next;
        }
        Vec3 last = (path[path.Length - 1] - path[path.Length - 2]).Horizontal.Normalized;
        return extendEnd ? at + last * distance : at;
    }
}

internal sealed class GroundController
{
    public static float SpeedKp = 0.15f, SpeedKi = 0.05f, BrakeGain = 0.3f, ThrottleMax = 0.6f, OverspeedBand = 1f;
    public static float BreakawayMax = 0.85f, BreakawaySeconds = 3f, BreakawayRate = 0.05f, StuckSpeed = 0.5f;

    private float integrator, stuck;

    public ControlOutput Step(in GroundCommand c, in AircraftState s, AirframeProfile p, float dt)
    {
        float lock_ = System.Math.Abs(p.SteerLockDeg) > 1f ? p.SteerLockDeg : 45f;
        float yaw = Scalar.Clamp((float)System.Math.Atan(c.Curvature * p.WheelbaseM) * Scalar.Rad2Deg / lock_, -1f, 1f);
        Vec3 fwd = s.Fwd.Horizontal.SqrLength > 1e-4f ? s.Fwd.Horizontal.Normalized : Vec3.Forward;
        float speed = Vec3.Dot(s.Vel, fwd);

        yaw *= 0.25f + 0.75f * Scalar.Clamp01((speed - 0.5f) / 3.5f);
        if (c.Stop)
        {
            integrator = stuck = 0f;
            return new ControlOutput { Yaw = yaw, Brake = 1f };
        }
        float error = c.Speed - speed;
        stuck = c.Speed > StuckSpeed && speed < StuckSpeed ? stuck + dt : 0f;
        float limit = System.Math.Min(BreakawayMax, ThrottleMax + BreakawayRate * System.Math.Max(0f, stuck - BreakawaySeconds));
        if (error < -OverspeedBand)
        {
            integrator = System.Math.Max(0f, integrator - SpeedKi * dt);
            return new ControlOutput { Yaw = yaw, Brake = Scalar.Clamp01(BrakeGain * -error) };
        }
        integrator = Scalar.Clamp(integrator + SpeedKi * error * dt, 0f, limit);
        return new ControlOutput { Yaw = yaw, Throttle = Scalar.Clamp(SpeedKp * error + integrator, 0f, limit) };
    }
}

internal enum GroundPhase : byte { Parked, TaxiOut, HoldShort, LineUp, Roll, ClimbOut, LiftOff, Done, Aborted, TaxiIn, Stand }
internal enum GroundStop : byte { None, Claims, Member, Foreign, Blocked, Goal, Relocating, PulledAside }

internal sealed class GroundPilot
{
    public static float ParkedSeconds = 2f, ClaimAhead = 80f, NodeClearRadius = 15f, FollowGap = 40f, QueueReach = 400f;
    public static float ObstacleCorridor = 15f, ObstacleGap = 30f, ObstacleLookahead = 150f, PassMargin = 2f, ForeignHalfSpan = 8f;
    public static float VehicleHalfWidth = 3f, VehicleGap = 8f;
    public static float FollowMargin = 10f;
    public static float TowTurnDeg = 100f, TowLookMetres = 20f;
    public static float ThresholdEntry = 10f, ClearedPastThreshold = 30f, LineupRunIn = 25f, AlignTail = 80f;
    public static float LineupTolerance = 3f, LineupAlignDeg = 10f, StoppedSpeed = 0.5f;
    public static float LiftOffHeight = 30f, HoverExitHeight = 3f, HoverExitReached = 5f;
    public static float LiftOffStuckSeconds = 40f, LiftOffAirborneHeight = 2f;
    public static float ClimbOutHeight = 150f, ClimbOutSeconds = 30f, ClimbOutAboveRunway = 300f, ClimbOutSpeedFactor = 1.3f;
    public static float RotateFraction = 0.7f, RotatePitchDeg = 10f, RotateGain = 0.25f, RotateForceFactor = 1.1f, WheelsOffHeight = 1.5f;
    public static float RerouteCost = 1e4f, OppositeCost = 1000f, RelocateClearRadius = 30f, RelocateCancelMetres = 10f, RelocateSpanMargin = 10f;
    public static float AlignSettleSeconds = 5f, LineUpSeconds = 120f, RollSeconds = 60f;
    public static float LineUpStuckSeconds = 20f, LineupProgressMetres = 25f;
    public static float PullAsideMetres = 45f, PullAsideSeconds = 90f;
    public static float SpoolRpm = 0.9f, SpoolCollective = 0.05f, SpoolSeconds = 30f;
    public static float StandRunwayMargin = 30f;
    public static int MaxRestands = 2;
    public static float ClimbOutClearance = 40f;

    public readonly int Owner;
    public readonly StuckWatchdog Watchdog = new StuckWatchdog();
    public GroundPhase Phase { get; private set; } = GroundPhase.Parked;
    public bool Done => Phase == GroundPhase.Done;
    public FieldTraffic Field => traffic;
    public GroundStop Stop { get; private set; }
    public GroundCommand LastCommand { get; private set; }
    public float StopDistance { get; private set; }
    public int StopWho { get; private set; } = -1;
    public bool RoofOverhead;
    public ControlOutput LastOutput;
    public bool ExitedHangar => exitedHangar;
    public bool ArrivingOnRunway => arriving && Phase == GroundPhase.TaxiIn && OnRunway(lastPose.Pos, 0f);

    private readonly FieldTraffic traffic;
    private readonly AirframeClass cls;
    private WingPose spawn, lastPose;
    private float lineUpStuckSince = float.NaN, lineUpStuckToSlot;
    private bool lineUpMoved;
    private int hangar, startNode, standNode = -1;
    private Vec3[] initialTaxiPrefix, holdLead;
    private bool arriving, pulledAside;
    private int asideFor = -1, asideNode = -1, asideBack = -1;
    private float asideSince;
    private readonly GroundController controller = new GroundController();
    private readonly List<int> nodes = new List<int>(), edges = new List<int>();
    private readonly List<int> nodePathIndex = new List<int>();
    private readonly int[] holdClaim = new int[1], noEdges = Array.Empty<int>();
    private readonly List<int> candidateNodes = new List<int>(), candidateEdges = new List<int>();
    private int waitEdge = -1, waitNode = -1, deadEndEdge = -1, backEdge = -1;
    private Vec3[] path = Array.Empty<Vec3>();
    private float[] cum = Array.Empty<float>();
    private int progress;
    private float phaseStart = float.NaN, liftoffTime = float.NaN, settleStart = float.NaN, rollStart = float.NaN;
    private float lane;
    private bool liftOffMoved;
    private float liftOffBest = float.NaN, liftOffProgressAt = float.NaN;
    private float standHeight;
    private LimitContext air;
    private bool hasAir;
    private int restands;
    private bool enqueued, taxiReleased, clearedThreshold, rolling, airborneReported, exitedHangar, relocationPending, relocationWanted;
    private WingPose relocation;
    private Vec3 relocateFrom;
    private int lineupSlotIndex, lineupEntryIndex;

    public GroundPilot(int owner, FieldTraffic field, AirframeClass cls, WingPose spawn, int hangarIndex, int startNode = -1, Vec3[] taxiPrefix = null)
    {
        Owner = owner;
        traffic = field;
        this.cls = cls;
        this.spawn = spawn;
        hangar = hangarIndex;
        this.startNode = startNode;
        initialTaxiPrefix = taxiPrefix;
        lastPose = spawn;
    }

    private int StartNode(Vec3 pos) =>
        hangar >= 0 ? traffic.Graph.HangarExit(hangar) : startNode >= 0 ? startNode : traffic.Graph.NearestNode(pos);

    private bool Vertical => cls != AirframeClass.FixedWing;
    private int Goal => arriving ? standNode : traffic.Graph.HoldShort(traffic.RunwayIndex, traffic.Reverse);

    public bool TaxiIn(in AircraftState s, float time, Action<GroundEventKind> onEvent = null)
    {
        if (Phase == GroundPhase.Stand || Phase == GroundPhase.TaxiIn) return true;
        if (Vertical || (Phase != GroundPhase.Parked && Phase != GroundPhase.TaxiOut && Phase != GroundPhase.HoldShort)) return false;
        int stand = ChooseStand(s.Pos);
        if (stand < 0) return false;
        traffic.Departures.Remove(Owner);
        traffic.Reservations.ReleaseAll(Owner);
        traffic.TakeStand(Owner, stand);
        arriving = true;
        standNode = stand;
        enqueued = relocationWanted = false;
        restands = 0;
        backEdge = deadEndEdge = -1;
        RouteFrom(new[] { s.Pos }, ArrivalStart(s));
        Watchdog.Rearm(s.Pos);
        Enter(GroundPhase.TaxiIn, time);
        onEvent?.Invoke(GroundEventKind.Taxiing);
        return true;
    }

    public void StandHere(WingPose at, float time)
    {
        traffic.Departures.Remove(Owner);
        lastPose = at;
        arriving = true;
        standNode = -1;
        Enter(GroundPhase.Stand, time);
    }

    public void Depart()
    {
        if (Phase != GroundPhase.Stand) return;
        traffic.LeaveStand(Owner);
        arriving = false;
        startNode = standNode;
        standNode = hangar = -1;
        spawn = lastPose;
        initialTaxiPrefix = null;
        RoofOverhead = false;
        enqueued = taxiReleased = clearedThreshold = rolling = airborneReported = exitedHangar = false;
        liftoffTime = settleStart = rollStart = float.NaN;
        lane = 0f;
        liftOffMoved = false;
        liftOffBest = liftOffProgressAt = float.NaN;
        Phase = GroundPhase.Parked;
        phaseStart = float.NaN;
    }

    private int ChooseStand(Vec3 pos, int except = -1)
    {
        TaxiGraph g = traffic.Graph;
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < traffic.Field.ServicePoints.Length; i++) ConsiderStand(g.ServiceNode(i), except, pos, ref best, ref bestD);
        if (best < 0)
            for (int h = 0; h < traffic.Field.Hangars.Length; h++) ConsiderStand(g.HangarExit(h), except, pos, ref best, ref bestD);
        if (best >= 0) return best;
        int end = -1;
        float endD = float.MaxValue;
        for (int n = 0; n < g.NodeCount; n++)
        {
            if (g.Kind(n) != NodeKind.Road || OnRunway(g.NodePos(n), StandRunwayMargin)) continue;
            if (g.EdgesOf(n).Count == 1) ConsiderStand(n, except, pos, ref end, ref endD);
            else ConsiderStand(n, except, pos, ref best, ref bestD);
        }
        return end >= 0 ? end : best;
    }

    private void ConsiderStand(int node, int except, Vec3 pos, ref int best, ref float bestD)
    {
        if (node < 0 || node == except || !traffic.StandFree(node, Owner)) return;
        int owner = traffic.Reservations.OwnerOfNode(node);
        Vec3 at = traffic.Graph.NodePos(node);
        if ((owner >= 0 && owner != Owner) || traffic.Occupied(at, ServiceSpots.ClearRadius, Owner)) return;
        float d = (at - pos).Horizontal.Length;
        if (d >= bestD) return;
        bestD = d;
        best = node;
    }

    private bool OnRunway(Vec3 pos, float margin)
    {
        foreach (RunwaySample r in traffic.Field.Runways)
            if (r.Contains(pos, margin)) return true;
        return false;
    }

    private bool Restand(in AircraftState s, float time, Action<GroundEventKind> onEvent)
    {
        relocationWanted = false;
        int next = restands < MaxRestands ? ChooseStand(s.Pos, standNode) : -1;
        if (next >= 0)
        {
            restands++;
            traffic.Reservations.ReleaseAll(Owner);
            traffic.TakeStand(Owner, next);
            standNode = next;
            backEdge = deadEndEdge = -1;
            RouteFrom(new[] { s.Pos }, ArrivalStart(s));
            Watchdog.Rearm(s.Pos);
            onEvent?.Invoke(GroundEventKind.Taxiing);
            return true;
        }
        if (OnRunway(s.Pos, 0f))
        {
            Watchdog.Rearm(s.Pos);
            return false;
        }
        traffic.Reservations.ReleaseAll(Owner);
        traffic.LeaveStand(Owner);
        holdClaim[0] = traffic.Graph.NearestNode(s.Pos);
        traffic.Reservations.TryAdvance(Owner, TaxiPriority.TaxiIn, holdClaim, noEdges, 0, 0);
        StandHere(new WingPose(s.Pos, s.Fwd), time);
        onEvent?.Invoke(GroundEventKind.Parked);
        return true;
    }

    private int ArrivalStart(in AircraftState s)
    {
        TaxiGraph g = traffic.Graph;
        bool onRunway = false;
        foreach (RunwaySample r in traffic.Field.Runways) onRunway |= r.Contains(s.Pos, 0f);
        if (!onRunway || g.RunwayExits.Count == 0) return g.NearestNode(s.Pos);
        Vec3 fwd = s.Fwd.Horizontal.SqrLength > 1e-4f ? s.Fwd.Horizontal.Normalized : Vec3.Forward;
        int ahead = -1, any = -1;
        float aheadD = float.MaxValue, anyD = float.MaxValue;
        foreach (int n in g.RunwayExits)
        {
            Vec3 d = (g.NodePos(n) - s.Pos).Horizontal;
            float length = d.Length;
            if (length < anyD) { anyD = length; any = n; }
            if (Vec3.Dot(d, fwd) > 0f && length < aheadD) { aheadD = length; ahead = n; }
        }
        return ahead >= 0 ? ahead : any;
    }

    private TaxiPriority Priority(Vec3 pos)
    {
        if (!arriving) return TaxiPriority.Departing;
        foreach (RunwaySample r in traffic.Field.Runways)
            if (r.Contains(pos, 0f)) return TaxiPriority.Landing;
        return TaxiPriority.TaxiIn;
    }

    public ControlOutput Step(in AircraftState s, AirframeProfile p, IFlightPipeline pipeline, float time, float dt,
        Action<GroundEventKind> onEvent = null)
    {
        traffic.Report(Owner, s.Pos);
        lastPose = new WingPose(s.Pos, s.Fwd);
        traffic.ReportArriving(Owner, ArrivingOnRunway);
        ControlOutput o;
        switch (Phase)
        {
            case GroundPhase.Parked:
                o = new ControlOutput { Brake = 1f, Throttle = Vertical ? SpoolCollective : 0f };
                if (float.IsNaN(phaseStart)) phaseStart = time;
                bool spooled = cls != AirframeClass.Rotary || s.RotorRpm >= SpoolRpm || time - phaseStart >= SpoolSeconds;
                if (time - phaseStart >= ParkedSeconds && (!Vertical || spooled))
                {
                    if (Vertical)
                    {
                        pipeline.Track(s, LastOutput, p);
                        standHeight = System.Math.Max(0f, s.Pos.Y - spawn.Pos.Y);
                        Enter(GroundPhase.LiftOff, time);
                    }
                    else
                    {
                        RouteFrom(initialTaxiPrefix ?? new[] { s.Pos }, StartNode(s.Pos));
                        initialTaxiPrefix = null;
                        TowRound(s, p);
                        Enter(GroundPhase.TaxiOut, time);
                        onEvent?.Invoke(GroundEventKind.Taxiing);
                    }
                }
                break;
            case GroundPhase.TaxiOut:
            case GroundPhase.HoldShort:
            case GroundPhase.TaxiIn:
                o = pulledAside ? Aside(s, p, time, dt) : Taxi(s, p, time, dt, onEvent);
                break;
            case GroundPhase.Stand:
                o = new ControlOutput { Brake = 1f };
                break;
            case GroundPhase.LineUp:
                o = LineUp(s, p, time, dt, onEvent);
                break;
            case GroundPhase.Roll:
                o = Roll(s, p, pipeline, time, onEvent);
                break;
            case GroundPhase.ClimbOut:
                o = ClimbOut(s, p, pipeline, time, dt, onEvent);
                break;
            case GroundPhase.LiftOff:
                o = LiftOff(s, p, pipeline, time, dt, onEvent);
                break;
            case GroundPhase.Aborted:
                o = new ControlOutput { Brake = 1f };
                break;
            default:
                o = LastOutput;
                break;
        }
        LastOutput = o;
        return o;
    }

    private void TowRound(in AircraftState s, AirframeProfile p)
    {
        if (hangar >= 0 || path.Length < 2) return;
        if (traffic.Occupied(s.Pos, System.Math.Max(ServiceSpots.ClearRadius, p.SpanM + PassMargin), Owner)) return;
        Vec3 nose = s.Fwd.Horizontal;
        if (nose.SqrLength < 1e-4f) return;
        Vec3 way = Vec3.Zero;
        for (int i = 1; i < path.Length && way.SqrLength < 1e-4f; i++)
            if ((path[i] - s.Pos).Horizontal.Length >= TowLookMetres || i == path.Length - 1) way = (path[i] - s.Pos).Horizontal;
        if (way.SqrLength < 1e-4f) return;
        float cos = Vec3.Dot(nose.Normalized, way.Normalized);
        if (cos >= (float)System.Math.Cos(TowTurnDeg * Scalar.Deg2Rad)) return;
        relocation = new WingPose(s.Pos, way.Normalized);
        relocationPending = true;
        spawn = relocation;
    }

    public void RunwayError(Vec3 pos, Vec3 fwd, out float headingDeg, out float lateral)
    {
        RunwaySample r = traffic.Runway;
        Vec3 d = r.Direction(traffic.Reverse);
        headingDeg = Scalar.Wrap180(Vec3.HeadingDeg(fwd) - Vec3.HeadingDeg(d));
        lateral = Vec3.Dot(pos - (traffic.Reverse ? r.End : r.Start), Vec3.Cross(Vec3.Up, d).Normalized);
    }

    public bool TakeRelocation(out WingPose pose)
    {
        pose = relocation;
        if (!relocationPending) return false;
        relocationPending = false;
        return true;
    }

    public bool DespawnOnRelease(in AircraftState s) =>
        Phase <= GroundPhase.Roll || Phase == GroundPhase.Aborted || Phase == GroundPhase.TaxiIn || Phase == GroundPhase.Stand ||
        (Phase == GroundPhase.LiftOff && s.RadarAlt < 0.5f * LiftOffHeight);

    public void Leave() => traffic.Leave(Owner);

    private ControlOutput Taxi(in AircraftState s, AirframeProfile p, float time, float dt, Action<GroundEventKind> onEvent)
    {
        if (relocationWanted)
        {
            if ((s.Pos - relocateFrom).Horizontal.Length > RelocateCancelMetres)
            {
                relocationWanted = false;
                Watchdog.Rearm(s.Pos);
            }
            else if (Relocate(s, p.SpanM, time, onEvent)) return new ControlOutput { Brake = 1f };
        }
        float along = Along(s.Pos);
        int step = StepAt(along);
        ReleaseBehind(along, step);
        traffic.ReportRoute(Owner, nodes, edges, step);

        float total = cum[cum.Length - 1];
        float goalDistance = (s.Pos - path[path.Length - 1]).Horizontal.Length;
        bool passedGoal = PassedEnd(s, p.SpanM);

        float stopAt = passedGoal ? along : System.Math.Max(total, along + goalDistance);
        GroundStop binding = GroundStop.None;
        bool reservationWait = false;
        float obstacle = ObstacleStop(along, s, p, out int member);
        if (edges.Count > 0)
        {
            int steps = 1;
            while (step + steps < edges.Count && NodeAt(step + steps) < along + ClaimAhead) steps++;
            if (member >= 0)
            {
                int limit = 0;
                while (step + limit < edges.Count && NodeAt(step + limit + 1) < obstacle + Follow(p)) limit++;
                steps = System.Math.Min(steps, limit);
            }
            for (int k = step; k < edges.Count; k++)
            {
                if (!traffic.Reservations.Blocked(edges[k])) continue;
                if (edges[k] != deadEndEdge)
                {
                    if (Reroute(s.Pos, k, -1, along, onEvent)) return new ControlOutput { Brake = 1f };
                    deadEndEdge = edges[k];
                }
                steps = System.Math.Min(steps, k - step);
                stopAt = NodeAt(k);
                binding = GroundStop.Blocked;
                break;
            }

            bool lastNode = NodeAt(step + steps) < along + ClaimAhead;
            int items = steps > 0
                ? traffic.Reservations.TryAdvance(Owner, Priority(s.Pos), nodes, edges, step, steps,
                    along <= NodeAt(0) + NodeClearRadius, lastNode)
                : 0;
            bool toGoal = step + steps >= edges.Count && items >= 2 * steps;
            waitEdge = waitNode = -1;
            if (!toGoal && steps > 0)
            {
                int full = items / 2;
                waitEdge = step + full;
                float claimed;
                if (items % 2 == 1)
                {
                    waitNode = nodes[step + full + 1];
                    claimed = NodeAt(step + full + 1) - NodeClearRadius;
                }
                else if (items == 0 && along < NodeAt(0)) claimed = NodeAt(0) - NodeClearRadius;
                else claimed = NodeAt(step + full);
                if (claimed < stopAt) { stopAt = claimed; binding = GroundStop.Claims; }
                reservationWait = stopAt - along < 3f && traffic.WaitsFor(traffic.Reservations.WaitingFor(Owner)) != Owner;
            }
        }
        traffic.ReportWait(Owner, obstacle < stopAt ? member : -1);
        if (obstacle < stopAt)
        {
            if (member >= 0 && edges.Count > 0)
            {
                waitEdge = System.Math.Min(StepAt(obstacle + Follow(p)), edges.Count - 1);
                waitNode = -1;
            }
            stopAt = obstacle;
            binding = member >= 0 ? GroundStop.Member : GroundStop.Foreign;
            reservationWait |= member >= 0 && traffic.WaitsFor(member) != Owner && stopAt - along < 3f;
        }

        if (!arriving && !enqueued && (edges.Count == 0 || along >= NodeAt(edges.Count - 1) || total - along <= QueueReach))
        {
            enqueued = true;
            traffic.Departures.Enqueue(Owner, time);
            Enter(GroundPhase.HoldShort, time);
            onEvent?.Invoke(GroundEventKind.HoldingShort);
        }
        float speed = s.Vel.Horizontal.Length;
        bool atGoal = (passedGoal || total - along < LineupTolerance + 2f && goalDistance < LineupTolerance + 2f) && speed < StoppedSpeed;
        Stop = relocationWanted ? GroundStop.Relocating : atGoal ? GroundStop.Goal : binding;
        StopWho = Stop == GroundStop.Member ? member : Stop == GroundStop.Claims ? traffic.Reservations.WaitingForAny(Owner) : -1;
        if (arriving && atGoal)
        {
            traffic.Reservations.ReleaseAll(Owner);
            holdClaim[0] = standNode;
            traffic.Reservations.TryAdvance(Owner, TaxiPriority.TaxiIn, holdClaim, noEdges, 0, 0);
            traffic.ReportRoute(Owner, nodes, edges, nodes.Count);
            Enter(GroundPhase.Stand, time);
            onEvent?.Invoke(GroundEventKind.Parked);
            return new ControlOutput { Brake = 1f };
        }
        if (Phase == GroundPhase.HoldShort && atGoal && !traffic.OtherLinesUpFirst(Owner, s.Pos) && traffic.Departures.MayLineUp(Owner, time))
        {
            BeginLineUp(s.Pos, time);
            onEvent?.Invoke(GroundEventKind.LiningUp);
            return new ControlOutput { Brake = 1f };
        }

        if (traffic.Victim == Owner)
        {
            traffic.ConsumeVictim(Owner);
            if (waitEdge < 0 || !Reroute(s.Pos, waitEdge, waitNode, along, onEvent))
            {
                if (PullAside(s, along, time, onEvent)) return new ControlOutput { Brake = 1f };
                traffic.NoDetour(Owner);
            }
        }
        switch (Watchdog.Update(s.Pos, reservationWait || atGoal, dt))
        {
            case WatchdogAction.Reroute:
                Reroute(s.Pos, step, -1, along, onEvent);
                break;
            case WatchdogAction.Relocate:
                relocationWanted = true;
                relocateFrom = s.Pos;
                if (Relocate(s, p.SpanM, time, onEvent)) return new ControlOutput { Brake = 1f };
                break;
        }

        float stopDistance = stopAt - along;
        GroundCommand c = GroundGuidance.Pursue(path, ref progress, s, stopDistance);
        LastCommand = c;
        StopDistance = stopDistance;
        return controller.Step(c, s, p, dt);
    }

    private bool PullAside(in AircraftState s, float along, float time, Action<GroundEventKind> onEvent)
    {
        int other = traffic.Reservations.WaitingForAny(Owner);
        if (other < 0 || edges.Count == 0) return false;
        TaxiGraph g = traffic.Graph;
        int on = StepAt(along);
        bool atNode = along < NodeAt(on) + 0.5f;
        int u = nodes[on];
        if (!atNode && !traffic.Reservations.SoleUser(Owner, edges[on])) return false;

        if (!traffic.RouteAhead(other, u)) return false;
        foreach (int e in g.EdgesOf(u))
        {
            bool ahead = false;
            for (int k = on; k < edges.Count; k++) ahead |= edges[k] == e;
            if (ahead || traffic.RouteUses(other, e) || traffic.Reservations.Blocked(e) || !traffic.Reservations.SoleUser(Owner, e)) continue;
            Vec3 refuge = PointAlong(e, u, PullAsideMetres);
            int back = atNode ? -1 : edges[on], far = atNode ? -1 : nodes[on + 1];
            traffic.Reservations.ReleaseAll(Owner);
            if (back >= 0) traffic.Reservations.TryClaimEdge(Owner, back, far);
            holdClaim[0] = u;
            traffic.Reservations.TryAdvance(Owner, Priority(s.Pos), holdClaim, noEdges, 0, 0);
            traffic.Reservations.TryClaimEdge(Owner, e, u);
            SetPath(atNode ? new[] { s.Pos, refuge } : new[] { s.Pos, g.NodePos(u), refuge });
            traffic.ReportWait(Owner, -1);
            pulledAside = true;
            asideFor = other;
            asideNode = u;
            asideBack = back;
            asideSince = time;
            onEvent?.Invoke(GroundEventKind.PulledAside);
            return true;
        }
        return false;
    }

    private ControlOutput Aside(in AircraftState s, AirframeProfile p, float time, float dt)
    {
        Stop = GroundStop.PulledAside;
        StopWho = asideFor;

        float fromNode = (s.Pos - traffic.Graph.NodePos(asideNode)).Horizontal.Length;
        if (progress >= path.Length - 2 && fromNode > NodeClearRadius + 5f)
        {
            traffic.Reservations.ReleaseNode(Owner, asideNode);
            if (asideBack >= 0) traffic.Reservations.ReleaseEdge(Owner, asideBack);
            asideBack = -1;
        }
        bool passed = !traffic.RouteAhead(asideFor, asideNode) || !traffic.Positions.ContainsKey(asideFor);
        if (passed || time - asideSince > PullAsideSeconds)
        {
            pulledAside = false;
            traffic.Reservations.ReleaseAll(Owner);
            RouteFrom(new[] { s.Pos }, asideNode);
            if (!passed) { relocationWanted = true; relocateFrom = s.Pos; }
            return new ControlOutput { Brake = 1f };
        }
        if (Watchdog.Update(s.Pos, false, dt) == WatchdogAction.Relocate)
        {
            pulledAside = false;
            relocationWanted = true;
            relocateFrom = s.Pos;
            traffic.Reservations.ReleaseAll(Owner);
            RouteFrom(new[] { s.Pos }, asideNode);
            return new ControlOutput { Brake = 1f };
        }
        float along = Along(s.Pos);
        float stopDistance = PassedEnd(s, p.SpanM) ? 0f : System.Math.Max(cum[cum.Length - 1] - along, (s.Pos - path[path.Length - 1]).Horizontal.Length);
        GroundCommand c = GroundGuidance.Pursue(path, ref progress, s, stopDistance);
        return controller.Step(c, s, p, dt);
    }

    private bool PassedEnd(in AircraftState s, float span)
    {
        Vec3 toEnd = (path[path.Length - 1] - s.Pos).Horizontal;
        return toEnd.Length < System.Math.Max(NodeClearRadius, 0.5f * span) && Vec3.Dot(toEnd, s.Fwd.Horizontal) <= 0f;
    }

    private Vec3 PointAlong(int e, int from, float metres)
    {
        TaxiGraph g = traffic.Graph;
        Vec3[] pts = g.EdgePoints(e);
        bool forward = g.EdgeFrom(e) == from;
        float left = System.Math.Min(metres, 0.5f * g.EdgeLength(e));
        for (int i = 1; i < pts.Length; i++)
        {
            Vec3 a = forward ? pts[i - 1] : pts[pts.Length - i], b = forward ? pts[i] : pts[pts.Length - 1 - i];
            float segment = (b - a).Horizontal.Length;
            if (segment >= left || i == pts.Length - 1) return a + (b - a) * (segment > 1e-4f ? System.Math.Min(1f, left / segment) : 0f);
            left -= segment;
        }
        return g.NodePos(from);
    }

    private void BeginLineUp(Vec3 pos, float time)
    {
        RunwaySample r = traffic.Runway;
        Vec3 dir = r.Direction(traffic.Reverse);
        Vec3 threshold = traffic.Reverse ? r.End : r.Start;
        traffic.Departures.SlotOf(Owner, out int row, out int column);
        Vec3 laneSlot = LineupPlanner.Slot(r, traffic.Reverse, row, column, traffic.Departures.Abreast, traffic.Departures.Rows);

        Vec3[] road = holdLead ?? traffic.Graph.Lineup(traffic.RunwayIndex, traffic.Reverse) ?? new[] { pos, threshold };
        int from = road.Length - 1;
        float nearest = float.MaxValue;
        for (int k = 0; k + 1 < road.Length; k++)
        {
            Vec3 a = road[k].Horizontal, ab = road[k + 1].Horizontal - a;
            float t = ab.SqrLength < 1e-6f ? 0f : Scalar.Clamp(Vec3.Dot(pos.Horizontal - a, ab) / ab.SqrLength, 0f, 1f);
            float d = (a + ab * t - pos.Horizontal).Length;
            if (d >= nearest) continue;
            nearest = d;
            from = k + 1;
        }
        int bends = road.Length - 1 - from;
        var points = new Vec3[5 + bends];
        points[0] = pos;
        Array.Copy(road, from, points, 1, bends);
        points[1 + bends] = threshold + dir * ThresholdEntry;
        points[2 + bends] = laneSlot - dir * LineupRunIn;
        points[3 + bends] = laneSlot;
        points[4 + bends] = laneSlot + dir * AlignTail;
        SetPath(points);
        lineupEntryIndex = 1 + bends;
        lineupSlotIndex = 3 + bends;
        taxiReleased = clearedThreshold = lineUpMoved = false;
        settleStart = lineUpStuckSince = float.NaN;
        Enter(GroundPhase.LineUp, time);
    }

    private ControlOutput LineUp(in AircraftState s, AirframeProfile p, float time, float dt, Action<GroundEventKind> onEvent)
    {
        if (time - phaseStart > LineUpSeconds) return Abort(time, onEvent);
        float along = Along(s.Pos);
        if (!taxiReleased && along > NodeClearRadius) { taxiReleased = true; traffic.Reservations.ReleaseAll(Owner); }
        if (!clearedThreshold && along > cum[lineupEntryIndex] + ClearedPastThreshold)
        {
            clearedThreshold = true;
            traffic.Departures.ClearedThreshold(Owner);
        }
        float toSlot = cum[lineupSlotIndex] - along;
        float speed = s.Vel.Horizontal.Length;
        Vec3 dir = traffic.Runway.Direction(traffic.Reverse);
        if (!lineUpMoved && toSlot > LineupTolerance)
        {
            if (float.IsNaN(lineUpStuckSince)) { lineUpStuckSince = time; lineUpStuckToSlot = toSlot; }
            else if (lineUpStuckToSlot - toSlot > LineupProgressMetres) { lineUpStuckSince = time; lineUpStuckToSlot = toSlot; }
            else if (time - lineUpStuckSince > LineUpStuckSeconds && PutOnSlot(p.SpanM, dir, onEvent))
                return new ControlOutput { Brake = 1f };
        }
        else lineUpStuckSince = float.NaN;
        float heading = System.Math.Abs(Scalar.Wrap180(Vec3.HeadingDeg(s.Fwd) - Vec3.HeadingDeg(dir)));
        bool stoppedAtProjection = toSlot < LineupTolerance && speed < StoppedSpeed;
        bool stoppedOnSlot = stoppedAtProjection && (s.Pos - path[lineupSlotIndex]).Horizontal.Length < LineupTolerance;
        if (!stoppedAtProjection) settleStart = float.NaN;
        else if (float.IsNaN(settleStart)) settleStart = time;
        if (stoppedOnSlot && heading < LineupAlignDeg)
        {
            if (!clearedThreshold) { clearedThreshold = true; traffic.Departures.ClearedThreshold(Owner); }
            traffic.Departures.LinedUp(Owner);
            Enter(GroundPhase.Roll, time);
            return new ControlOutput { Brake = 1f };
        }

        if (stoppedAtProjection && time - settleStart >= AlignSettleSeconds && !lineUpMoved &&
            PutOnSlot(p.SpanM, dir, onEvent)) return new ControlOutput { Brake = 1f };
        GroundCommand c = GroundGuidance.Pursue(path, ref progress, s, toSlot);
        return controller.Step(c, s, p, dt);
    }

    private bool PutOnSlot(float span, Vec3 dir, Action<GroundEventKind> onEvent)
    {
        Vec3 slotPos = path[lineupSlotIndex];
        float clear = System.Math.Max(RelocateClearRadius, span + RelocateSpanMargin);
        if (traffic.Occupied(slotPos, clear, Owner) || traffic.RelocatedNear(slotPos, clear, Owner)) return false;
        lineUpMoved = true;
        if (!taxiReleased) { taxiReleased = true; traffic.Reservations.ReleaseAll(Owner); }
        relocation = new WingPose(slotPos, dir);
        relocationPending = true;
        traffic.NoteRelocation(Owner, slotPos);
        SetPath(new[] { slotPos, slotPos + dir * AlignTail });
        lineupSlotIndex = 0;
        lineupEntryIndex = 1;
        lineUpStuckSince = float.NaN;
        onEvent?.Invoke(GroundEventKind.Relocated);
        return true;
    }

    private ControlOutput Roll(in AircraftState s, AirframeProfile p, IFlightPipeline pipeline, float time, Action<GroundEventKind> onEvent)
    {
        if (!rolling)
        {
            if (!traffic.Departures.MayRoll(Owner, time)) return new ControlOutput { Brake = 1f };
            rolling = true;
            rollStart = time;
            Vec3 dir = traffic.Runway.Direction(traffic.Reverse);
            SetPath(new[] { s.Pos, s.Pos + dir * System.Math.Max(500f, traffic.Runway.Length) });
            onEvent?.Invoke(GroundEventKind.Rolling);
        }
        GroundCommand c = GroundGuidance.Pursue(path, ref progress, s, 1e6f, extendEnd: true);
        ControlOutput o = controller.Step(c, s, p, 0f);

        float along = Along(s.Pos);
        bool blocked = false;
        foreach (Vec3 obstacle in traffic.Obstacles) blocked |= OnPathAt(obstacle, along, s, ObstacleCorridor, out _) < float.MaxValue;
        o.Throttle = blocked ? 0f : 1f;
        o.Brake = blocked ? 1f : 0f;
        float speed = Vec3.Dot(s.Vel, s.Fwd.Horizontal.Normalized);

        if (!blocked) o.Pitch = System.Math.Max(o.Pitch, RotateStick(speed, System.Math.Max(p.TakeoffSpeed, p.StallSpeed), s.PitchDeg));
        if (s.RadarAlt > WheelsOffHeight)
        {
            pipeline.Track(s, o, p);
            liftoffTime = time;
            RunwaySample rw = traffic.Runway;
            Vec3 d = rw.Direction(traffic.Reverse);
            lane = Vec3.Dot(s.Pos - (traffic.Reverse ? rw.End : rw.Start), Vec3.Cross(Vec3.Up, d).Normalized);
            Enter(GroundPhase.ClimbOut, time);
            return o;
        }

        if (time - rollStart > RollSeconds) return Abort(time, onEvent);
        return o;
    }

    internal static float RotateStick(float speed, float takeoffSpeed, float pitchDeg)
    {
        if (speed < RotateFraction * takeoffSpeed) return 0f;
        if (speed >= RotateForceFactor * takeoffSpeed) return 1f;
        return Scalar.Clamp((RotatePitchDeg - pitchDeg) * RotateGain, 0f, 1f);
    }

    public void SetAir(in LimitContext context)
    {
        air = context;
        hasAir = true;
    }

    internal static LimitContext ClimbOutLimits(in AircraftState s, in LimitContext air, bool hasAir)
    {
        float ground = s.Pos.Y - System.Math.Max(0f, s.RadarAlt);
        float floor = hasAir && !float.IsNaN(air.FloorY) ? System.Math.Max(air.FloorY, ground) : ground;
        return new LimitContext
        {
            FloorY = floor, NearFloorY = floor, HasNearFloor = false, Clearance = ClimbOutClearance, Aggression = 0.3f,
            CollisionBias = hasAir ? air.CollisionBias : Vec3.Zero,
        };
    }

    private ControlOutput ClimbOut(in AircraftState s, AirframeProfile p, IFlightPipeline pipeline, float time, float dt,
        Action<GroundEventKind> onEvent)
    {
        RunwaySample r = traffic.Runway;
        Vec3 dir = r.Direction(traffic.Reverse);
        Vec3 threshold = traffic.Reverse ? r.End : r.Start;
        float along = Vec3.Dot(s.Pos - threshold, dir);
        Vec3 line = threshold + dir * along + Vec3.Cross(Vec3.Up, dir).Normalized * lane;
        var intent = new FlightIntent
        {
            Ref = new RefState(new Vec3(line.X, threshold.Y + ClimbOutAboveRunway, line.Z), dir * (ClimbOutSpeedFactor * p.TakeoffSpeed), Vec3.Zero),
            Limits = new SpeedLimits(p.MinimumSpeed(1f), p.MaxSpeed, true, false),
            Precision = 1f,
            Aggression = 0.3f,
            HasHeading = true,
            HeadingDeg = Vec3.HeadingDeg(dir),
        };
        GuidanceCommand g = pipeline.Guide(intent, s, p);
        ControlOutput o = pipeline.Step(g, s, ClimbOutLimits(s, air, hasAir), p, dt);
        o.Throttle = 1f;
        o.Airbrake = false;
        if (!airborneReported && s.RadarAlt > DepartureSequencer.ClearHeight)
        {
            airborneReported = true;
            traffic.Departures.Airborne(Owner);
            onEvent?.Invoke(GroundEventKind.Airborne);
        }
        if (s.RadarAlt >= ClimbOutHeight || time - liftoffTime > ClimbOutSeconds) Finish(time);
        return o;
    }

    private ControlOutput LiftOff(in AircraftState s, AirframeProfile p, IFlightPipeline pipeline, float time, float dt,
        Action<GroundEventKind> onEvent)
    {
        Vec3 fwd = spawn.Fwd.Horizontal.Normalized;
        Vec3 exit = spawn.Pos + fwd * TaxiGraph.HangarExitDistance;

        bool roof = RoofOverhead || hangar >= 0;
        if (roof && !exitedHangar && (s.Pos - exit).Horizontal.Length < HoverExitReached) exitedHangar = true;
        bool outside = !roof || exitedHangar;
        Vec3 over = roof ? exit : spawn.Pos;

        float progressValue = System.Math.Max(0f, s.RadarAlt) + (s.Pos - spawn.Pos).Horizontal.Length;
        if (float.IsNaN(liftOffBest) || progressValue > liftOffBest + 1f)
        {
            liftOffBest = progressValue;
            liftOffProgressAt = time;
        }
        bool stuck = !float.IsNaN(liftOffProgressAt) && time - liftOffProgressAt > LiftOffStuckSeconds && s.RadarAlt < LiftOffHeight - 3f;
        bool handOver = stuck && outside && s.RadarAlt >= LiftOffAirborneHeight;

        if (stuck && outside && !handOver) return Abort(time, onEvent);
        if (!liftOffMoved && stuck && !handOver)
        {
            liftOffMoved = true;
            exitedHangar = true;
            relocation = new WingPose(new Vec3(exit.X, spawn.Pos.Y, exit.Z), fwd);
            relocationPending = true;
            onEvent?.Invoke(GroundEventKind.Relocated);
        }

        var target = new Vec3(over.X, spawn.Pos.Y + standHeight + (outside ? LiftOffHeight : HoverExitHeight), over.Z);
        var intent = new FlightIntent
        {
            Ref = new RefState(target, Vec3.Zero, Vec3.Zero),
            Limits = new SpeedLimits(0f, p.CruiseSpeed, false, true),
            Precision = 1f,
            Aggression = 0.3f,
            HasHeading = true,
            HeadingDeg = Vec3.HeadingDeg(fwd),
        };
        GuidanceCommand g = pipeline.Guide(intent, s, p);
        ControlOutput o = pipeline.Step(g, s, new LimitContext { FloorY = float.NaN, Aggression = 0.3f }, p, dt);
        if (handOver || (outside && s.RadarAlt >= LiftOffHeight - 3f))
        {
            onEvent?.Invoke(GroundEventKind.Airborne);
            Finish(time);
        }
        return o;
    }

    private ControlOutput Abort(float time, Action<GroundEventKind> onEvent)
    {
        traffic.Leave(Owner);
        Enter(GroundPhase.Aborted, time);
        onEvent?.Invoke(GroundEventKind.DepartureAborted);
        return new ControlOutput { Brake = 1f };
    }

    private void Finish(float time)
    {
        if (!airborneReported && !Vertical) traffic.Departures.Airborne(Owner);
        airborneReported = true;
        traffic.Leave(Owner);
        Enter(GroundPhase.Done, time);
    }

    private bool Reroute(Vec3 pos, int k, int avoidNode, float along, Action<GroundEventKind> onEvent)
    {
        if (edges.Count == 0) return false;
        k = System.Math.Max(0, System.Math.Min(k, edges.Count - 1));
        int avoidEdge = edges[k];
        for (int j = k; j >= 0 && along < NodeAt(j) + 0.5f; j--)
        {
            if (!TryRoute(nodes[j], j, avoidEdge, avoidNode, -1)) continue;
            Divert(j);
            onEvent?.Invoke(GroundEventKind.Rerouted);
            return true;
        }
        int on = StepAt(along);
        int behind = nodes[on], owner = traffic.Reservations.OwnerOfNode(behind);
        if (along < NodeAt(on) + 0.5f || (owner >= 0 && owner != Owner) || !traffic.Reservations.SoleUser(Owner, edges[on]) ||
            !TryRoute(behind, 0, avoidEdge, avoidNode, edges[on])) return false;

        int back = edges[on], far = nodes[on + 1];
        traffic.Reservations.ReleaseAll(Owner);
        backEdge = traffic.Reservations.TryClaimEdge(Owner, back, far) ? back : -1;
        nodes.Clear();
        nodes.AddRange(candidateNodes);
        edges.Clear();
        edges.AddRange(candidateEdges);
        traffic.Reservations.TryAdvance(Owner, TaxiPriority.Departing, nodes, edges, 0, 0);
        SetRoutePath(new[] { pos });
        deadEndEdge = -1;
        holdLead = null;
        onEvent?.Invoke(GroundEventKind.Rerouted);
        return true;
    }

    private bool TryRoute(int start, int keptEdges, int avoidEdge, int avoidNode, int alsoAvoid)
    {
        TaxiGraph g = traffic.Graph;
        Func<int, bool> avoid = e => e == avoidEdge || e == alsoAvoid || traffic.Reservations.Blocked(e) || Kept(e, keptEdges) ||
                                     (avoidNode >= 0 && (g.EdgeFrom(e) == avoidNode || g.EdgeTo(e) == avoidNode));
        if (!TaxiRouter.Route(g, start, Goal, (e, from) => RouteCost(e, from) + (avoid(e) ? RerouteCost : 0f),
                candidateNodes, candidateEdges)) return false;
        foreach (int e in candidateEdges)
            if (avoid(e)) return false;
        return true;
    }

    private void Divert(int j)
    {
        TaxiGraph g = traffic.Graph;
        for (int i = j; i < edges.Count; i++) traffic.Reservations.ReleaseEdge(Owner, edges[i]);
        for (int i = j + 1; i < nodes.Count; i++) traffic.Reservations.ReleaseNode(Owner, nodes[i]);
        Vec3[] tail = g.PathPoints(candidateNodes, candidateEdges);
        int keep = nodePathIndex[j] + 1;
        var points = new Vec3[keep + tail.Length - 1];
        Array.Copy(path, points, keep);
        Array.Copy(tail, 1, points, keep, tail.Length - 1);
        nodes.RemoveRange(j + 1, nodes.Count - j - 1);
        for (int i = 1; i < candidateNodes.Count; i++) nodes.Add(candidateNodes[i]);
        edges.RemoveRange(j, edges.Count - j);
        edges.AddRange(candidateEdges);
        nodePathIndex.RemoveRange(j + 1, nodePathIndex.Count - j - 1);
        int index = nodePathIndex[j];
        foreach (int e in candidateEdges)
        {
            index += g.EdgePoints(e).Length - 1;
            nodePathIndex.Add(index);
        }
        int kept = progress;
        SetPath(points);
        progress = System.Math.Min(kept, points.Length - 2);
        deadEndEdge = -1;
        holdLead = null;
    }

    private bool Kept(int edge, int keptEdges)
    {
        for (int j = 0; j < keptEdges; j++)
            if (edges[j] == edge) return true;
        return false;
    }

    private float RouteCost(int e, int from) =>
        (traffic.Reservations.Blocked(e) ? RerouteCost : 0f) + (traffic.Reservations.Against(e, from) ? OppositeCost : 0f);

    private bool Relocate(in AircraftState s, float span, float time, Action<GroundEventKind> onEvent)
    {
        int hold = Goal;
        Vec3 at = traffic.Graph.NodePos(hold);
        int owner = traffic.Reservations.OwnerOfNode(hold);

        float clear = System.Math.Max(RelocateClearRadius, span + RelocateSpanMargin);
        if ((owner >= 0 && owner != Owner) || traffic.Occupied(at, clear, Owner) || traffic.RelocatedNear(at, clear, Owner))
            return arriving ? Restand(s, time, onEvent) : RecoverLineup(s, span, time, onEvent);
        traffic.Reservations.ReleaseAll(Owner);
        holdClaim[0] = hold;
        traffic.Reservations.TryAdvance(Owner, arriving ? TaxiPriority.TaxiIn : TaxiPriority.Departing, holdClaim, noEdges, 0, 0);
        if (traffic.Reservations.OwnerOfNode(hold) != Owner) return false;
        relocationWanted = false;
        Vec3 threshold = traffic.Reverse ? traffic.Runway.End : traffic.Runway.Start;
        Vec3 facing = arriving ? lastPose.Fwd.Horizontal : (threshold - at).Horizontal;
        relocation = new WingPose(at, facing.SqrLength > 1e-4f ? facing.Normalized : Vec3.Forward);
        relocationPending = true;
        traffic.NoteRelocation(Owner, at);
        backEdge = -1;
        RouteFrom(new[] { at }, hold);
        Watchdog.Restart(at);
        onEvent?.Invoke(GroundEventKind.Relocated);
        return true;
    }

    private bool RecoverLineup(in AircraftState s, float span, float time, Action<GroundEventKind> onEvent)
    {
        if (!enqueued || Phase != GroundPhase.HoldShort || traffic.Departures.NativeLandingPending ||
            traffic.Departures.RunwayBusy || !LineupSlotFree(span) ||
            !traffic.Departures.MayLineUp(Owner, time) || !LineupSlotFree(span)) return false;
        BeginLineUp(s.Pos, time);
        relocationWanted = false;
        onEvent?.Invoke(GroundEventKind.LiningUp);
        return PutOnSlot(span, traffic.Runway.Direction(traffic.Reverse), onEvent);
    }

    private bool LineupSlotFree(float span)
    {
        traffic.Departures.SlotOf(Owner, out int row, out int column);
        Vec3 at = LineupPlanner.Slot(traffic.Runway, traffic.Reverse, row, column, traffic.Departures.Abreast, traffic.Departures.Rows);
        float clear = System.Math.Max(RelocateClearRadius, span + RelocateSpanMargin);
        return !traffic.Occupied(at, clear, Owner) && !traffic.RelocatedNear(at, clear, Owner);
    }

    private void RouteFrom(Vec3[] prefix, int start)
    {
        int goal = Goal;
        holdLead = null;
        if (start < 0 || goal < 0 || !TaxiRouter.Route(traffic.Graph, start, goal, RouteCost, nodes, edges))
        {
            nodes.Clear();
            edges.Clear();
            SetPath(new[] { prefix[0], goal >= 0 ? traffic.Graph.NodePos(goal) : prefix[0] + spawn.Fwd * 10f });
            nodePathIndex.Clear();
            return;
        }

        if (nodes.Count >= 2 && OnTheWay(prefix[prefix.Length - 1], nodes[0], nodes[1]))
        {
            nodes.RemoveAt(0);
            edges.RemoveAt(0);
        }
        int entry = arriving ? -1 : ThresholdNode();
        if (entry > 0)
        {
            nodes.RemoveRange(entry + 1, nodes.Count - entry - 1);
            edges.RemoveRange(entry, edges.Count - entry);
        }
        SetRoutePath(prefix);
        if (entry > 0) EndShortOfRunway();
    }

    private int ThresholdNode()
    {
        RunwaySample r = traffic.Runway;
        Vec3 threshold = traffic.Reverse ? r.End : r.Start;
        for (int k = 1; k + 1 < nodes.Count; k++)
            if ((traffic.Graph.NodePos(nodes[k]) - threshold).Horizontal.Length < NodeClearRadius) return k;
        return -1;
    }

    private void EndShortOfRunway()
    {
        int last = nodePathIndex[nodePathIndex.Count - 1], before = nodePathIndex[nodePathIndex.Count - 2];
        float stop = System.Math.Max(cum[before], cum[last] - TaxiGraph.HoldShortClear);
        int i = before;
        while (i + 1 < last && cum[i + 1] <= stop) i++;
        float segment = cum[i + 1] - cum[i];
        Vec3 clip = segment > 1e-4f ? path[i] + (path[i + 1] - path[i]) * ((stop - cum[i]) / segment) : path[i];
        holdLead = new Vec3[last - i + 1];
        holdLead[0] = clip;
        Array.Copy(path, i + 1, holdLead, 1, last - i);
        var points = new Vec3[i + 2];
        Array.Copy(path, points, i + 1);
        points[i + 1] = clip;
        SetPath(points);
        nodePathIndex[nodePathIndex.Count - 1] = i + 1;
    }

    private bool OnTheWay(Vec3 from, int first, int next)
    {
        Vec3 a = from.Horizontal, ab = traffic.Graph.NodePos(first).Horizontal - a, an = traffic.Graph.NodePos(next).Horizontal - a;
        float length = ab.Length;
        if (length < 1f) return false;
        float ahead = Vec3.Dot(an, ab) / length, lateral = (an - ab * (ahead / length)).Length;
        return ahead > 0f && lateral <= NodeClearRadius && length - ahead > lateral;
    }

    private void SetRoutePath(Vec3[] prefix)
    {
        Vec3[] pts = traffic.Graph.PathPoints(nodes, edges);
        var full = new Vec3[prefix.Length + pts.Length];
        Array.Copy(prefix, 0, full, 0, prefix.Length);
        Array.Copy(pts, 0, full, prefix.Length, pts.Length);
        SetPath(full);
        nodePathIndex.Clear();
        int index = prefix.Length;
        nodePathIndex.Add(index);
        for (int k = 0; k < edges.Count; k++)
        {
            index += traffic.Graph.EdgePoints(edges[k]).Length - 1;
            nodePathIndex.Add(index);
        }
    }

    private void SetPath(Vec3[] points)
    {
        path = points;
        cum = new float[points.Length];
        for (int i = 1; i < points.Length; i++) cum[i] = cum[i - 1] + (points[i] - points[i - 1]).Horizontal.Length;
        progress = 0;
    }

    private float NodeAt(int k) => k < nodePathIndex.Count ? cum[nodePathIndex[k]] : cum[cum.Length - 1];

    private int StepAt(float along)
    {
        int step = 0;
        for (int k = 0; k < edges.Count; k++)
            if (NodeAt(k) <= along + 0.5f) step = k;
        return step;
    }

    private void ReleaseBehind(float along, int step)
    {
        if (backEdge >= 0 && along > NodeAt(0) + NodeClearRadius)
        {
            traffic.Reservations.ReleaseEdge(Owner, backEdge);
            backEdge = -1;
        }
        for (int k = 0; k <= step && k < nodes.Count; k++)
            if (along > NodeAt(k) + NodeClearRadius) traffic.Reservations.ReleaseNode(Owner, nodes[k]);
        for (int k = 0; k < step; k++)
            if (along > NodeAt(k + 1) + NodeClearRadius) traffic.Reservations.ReleaseEdge(Owner, edges[k]);
    }

    private float Along(Vec3 pos)
    {
        if (path.Length < 2) return 0f;
        int i = System.Math.Min(progress, path.Length - 2);
        Vec3 a = path[i].Horizontal, b = path[i + 1].Horizontal, ab = b - a;
        float len = ab.Length;
        float t = len < 1e-4f ? 0f : Scalar.Clamp(Vec3.Dot(pos.Horizontal - a, ab) / len, 0f, len);
        return cum[i] + t;
    }

    private static float Follow(AirframeProfile p) => System.Math.Max(FollowGap, p.LengthM + FollowMargin);

    private float ObstacleStop(float along, in AircraftState s, AirframeProfile p, out int member)
    {
        float stop = float.MaxValue;
        member = -1;
        if (path.Length < 2) return stop;

        float foreign = System.Math.Max(ObstacleCorridor, 0.5f * p.SpanM + ForeignHalfSpan), members = System.Math.Max(ObstacleCorridor, p.SpanM + PassMargin);
        float follow = Follow(p), gap = System.Math.Max(ObstacleGap, 0.5f * p.LengthM + ForeignHalfSpan + PassMargin);
        foreach (Vec3 o in traffic.Obstacles)
        {
            float at = OnPathAt(o, along, s, foreign, out _);
            if (at - gap < stop) stop = at - gap;
        }

        float truck = 0.5f * p.SpanM + VehicleHalfWidth, truckGap = 0.5f * p.LengthM + VehicleGap;
        foreach (Vec3 o in traffic.Vehicles)
        {
            float at = OnPathAt(o, along, s, truck, out _);
            if (at - truckGap < stop) stop = at - truckGap;
        }
        foreach (KeyValuePair<int, Vec3> m in traffic.Positions)
        {
            if (m.Key == Owner) continue;
            float at = OnPathAt(m.Value, along, s, members, out float lateral);
            if (at == float.MaxValue) continue;

            if (Owner < m.Key && traffic.WaitsFor(m.Key) == Owner && lateral >= p.SpanM + PassMargin) continue;
            if (at - follow >= stop) continue;
            stop = at - follow;
            member = m.Key;
        }
        return stop;
    }

    private float OnPathAt(Vec3 o, float along, in AircraftState s, float corridor, out float lateral)
    {
        float at = float.MaxValue;
        lateral = float.MaxValue;
        Vec3 nose = s.Fwd.Horizontal.SqrLength > 1e-4f ? s.Fwd.Horizontal.Normalized : Vec3.Forward;
        Vec3 d = (o - s.Pos).Horizontal;
        float ahead = Vec3.Dot(d, nose), side = System.Math.Abs(Vec3.Dot(d, Vec3.Cross(Vec3.Up, nose)));
        if (ahead > 0f && ahead < ObstacleLookahead && side < corridor) { at = along + ahead; lateral = side; }
        for (int i = System.Math.Min(progress, path.Length - 2); i < path.Length - 1 && cum[i] < along + ObstacleLookahead; i++)
        {
            Vec3 a = path[i].Horizontal, ab = path[i + 1].Horizontal - a;
            float len = ab.Length;
            if (len < 1e-4f) continue;
            Vec3 u = ab / len, ao = o.Horizontal - a;
            float t = Vec3.Dot(ao, u), off = (ao - u * t).Length;
            if (t < 0f || t > len || off >= corridor || cum[i] + t <= along) continue;
            at = System.Math.Min(at, cum[i] + t);
            lateral = System.Math.Min(lateral, off);
            break;
        }
        return at;
    }

    private void Enter(GroundPhase phase, float time)
    {
        Phase = phase;
        phaseStart = time;
    }
}

internal enum RecoveryIntent : byte { Rtb, Refit }
internal enum RecoveryPhase : byte { Approach, Landing, Ground, Servicing, Departing, Reserve, Released, Done }
internal enum RecoveryAction : byte { None, Reserve, Service }

internal sealed class RecoveryPilot
{
    public static float ApproachDistance = 5000f, ApproachHeight = 450f, ApproachReached = 800f;
    public static float HeloApproachDistance = 1500f, HeloApproachHeight = 150f, LandingSeconds = 300f;
    public static float StackStep = 150f, HeloStackStep = 40f, RetrySeconds = 20f;
    public static int MaxLandingTries = 3;
    public static float RefitBaseSeconds = 30f, RefitFuelSeconds = 60f, RefitAmmoSeconds = 60f;

    public RecoveryIntent Intent { get; private set; }
    public readonly FieldTraffic Field;
    public RecoveryPhase Phase { get; private set; } = RecoveryPhase.Approach;
    public int FailedLandings { get; private set; }
    public GroundPilot Ground { get; private set; }
    public bool Holding => holding;

    private readonly int owner, stack;
    private readonly AirframeClass cls;
    private float landingSince = float.NaN, serviceUntil = float.NaN, retryAt = float.NegativeInfinity;
    private HoldOrbit hold;
    private bool holding, noStand;

    public RecoveryPilot(int owner, FieldTraffic field, AirframeClass cls, RecoveryIntent intent, int stack = 0)
    {
        this.owner = owner;
        Field = field;
        this.cls = cls;
        Intent = intent;
        this.stack = System.Math.Max(0, stack);
    }

    public static RecoveryPilot FromGround(int owner, GroundPilot ground, RecoveryIntent intent, AirframeClass cls = AirframeClass.FixedWing) =>
        new RecoveryPilot(owner, ground.Field, cls, intent) { Ground = ground, Phase = RecoveryPhase.Ground };

    public static float RefitSeconds(float fuelRemaining, float ammoRemaining) =>
        RefitBaseSeconds + RefitFuelSeconds * (1f - Scalar.Clamp01(fuelRemaining)) + RefitAmmoSeconds * (1f - Scalar.Clamp01(ammoRemaining));

    private static float OrbitSpeed(AirframeProfile p) =>
        System.Math.Max(1.5f * p.MinimumSpeed(1f), 0.75f * p.CruiseSpeed);

    private bool Vertical => cls != AirframeClass.FixedWing;

    public Vec3 ApproachPoint(in AircraftState s)
    {
        if (Vertical)
        {
            Vec3 centre = Field.Field.Center, away = (s.Pos - centre).Horizontal;
            away = away.SqrLength > 1e-4f ? away.Normalized : Vec3.Forward;
            Vec3 p = centre + away * HeloApproachDistance;
            return new Vec3(p.X, centre.Y + HeloApproachHeight + HeloStackStep * stack, p.Z);
        }
        RunwaySample r = Field.Runway;
        Vec3 threshold = Field.Reverse ? r.End : r.Start, dir = r.Direction(Field.Reverse);
        Vec3 point = threshold - dir * ApproachDistance;
        return new Vec3(point.X, threshold.Y + ApproachHeight + StackStep * stack, point.Z);
    }

    public FlightIntent ApproachIntent(in AircraftState s, AirframeProfile p, float time, float dt, out bool handOver,
        bool threatened = false)
    {
        Vec3 point = ApproachPoint(s);
        Vec3 to = (point - s.Pos).Horizontal;

        float orbitSpeed = OrbitSpeed(p);
        float reach = holding ? 2f * HoldOrbit.RadiusFor(orbitSpeed) + ApproachReached : ApproachReached;
        bool reached = to.Length < reach;
        handOver = reached && !threatened && time >= retryAt && (Vertical || Field.TryClaimLanding(owner, time));
        Vec3 dir = to.SqrLength > 1e-4f ? to.Normalized : s.Fwd.Horizontal.Normalized;
        Vec3 heading = Vertical ? dir : Field.Runway.Direction(Field.Reverse);
        var reference = new RefState(point, dir * p.CruiseSpeed, Vec3.Zero);
        if (reached && !handOver)
        {
            if (Vertical) reference = new RefState(point, Vec3.Zero, Vec3.Zero);
            else
            {
                if (!holding) hold.Begin(point, orbitSpeed, s.Pos);
                reference = hold.Step(point, Vec3.Zero, dt);
            }
        }
        holding = reached && !handOver && !Vertical;
        return new FlightIntent
        {
            Ref = reference,
            Limits = new SpeedLimits(Vertical ? 0f : p.MinimumSpeed(1f), p.CruiseSpeed, false, true),
            Precision = 1f,
            Aggression = 0.3f,
            HasHeading = !holding,
            HeadingDeg = Vec3.HeadingDeg(heading),
        };
    }

    public void LandingBegun(float time)
    {
        Phase = RecoveryPhase.Landing;
        landingSince = time;
    }

    public bool LandingOverdue(float time) => Phase == RecoveryPhase.Landing && time - landingSince > LandingSeconds;

    public void LandingFailed(float time, Action<GroundEventKind> onEvent = null)
    {
        Field.ReleaseLanding(owner);
        retryAt = time + RetrySeconds;
        FailedLandings++;
        Phase = FailedLandings >= MaxLandingTries ? RecoveryPhase.Released : RecoveryPhase.Approach;
        onEvent?.Invoke(GroundEventKind.LandingFailed);
    }

    public void Landed(FieldTraffic landedAt, in AircraftState s, float time, Action<GroundEventKind> onEvent = null)
    {
        Field.ReleaseLanding(owner);
        Ground = new GroundPilot(owner, landedAt, cls, new WingPose(s.Pos, s.Fwd), -1);

        noStand = !Vertical && !Ground.TaxiIn(s, time, onEvent);
        if (Vertical || noStand) Ground.StandHere(new WingPose(s.Pos, s.Fwd), time);
        Phase = RecoveryPhase.Ground;
        onEvent?.Invoke(GroundEventKind.Landed);
    }

    public bool Upgrade(RecoveryIntent intent)
    {
        if (intent == Intent || intent != RecoveryIntent.Refit) return false;
        if (Phase != RecoveryPhase.Approach && Phase != RecoveryPhase.Landing && Phase != RecoveryPhase.Ground) return false;
        Intent = intent;
        return true;
    }

    public RecoveryAction Update(float time, float fuel, float ammo, Action<GroundEventKind> onEvent = null)
    {
        switch (Phase)
        {
            case RecoveryPhase.Ground when Ground.Phase == GroundPhase.Stand:
                if (Intent == RecoveryIntent.Rtb || noStand)
                {
                    Phase = RecoveryPhase.Reserve;
                    onEvent?.Invoke(GroundEventKind.Reserved);
                    return RecoveryAction.Reserve;
                }
                Phase = RecoveryPhase.Servicing;
                serviceUntil = time + RefitSeconds(fuel, ammo);
                return RecoveryAction.None;
            case RecoveryPhase.Servicing when time >= serviceUntil:
                return RecoveryAction.Service;
            case RecoveryPhase.Departing when Ground.Done:
                Phase = RecoveryPhase.Done;
                return RecoveryAction.None;
            default:
                return RecoveryAction.None;
        }
    }

    public void Serviced(int abreast, Action<GroundEventKind> onEvent = null)
    {
        if (Phase != RecoveryPhase.Servicing) return;
        if (!Vertical) Ground.Field.Departures.Expect(owner, abreast);
        Ground.Depart();
        Phase = RecoveryPhase.Departing;
        onEvent?.Invoke(GroundEventKind.Serviced);
    }

    public void Leave() => Field.ReleaseLanding(owner);
}

internal enum SettlePhase : byte { Approach, Descend, Down, LiftOff, Done }
internal enum SettleTask : byte { Hold, Cargo, Rescue }

[Flags]
internal enum SettleAction : byte { None = 0, FireCargo = 1, TakeOff = 2 }

internal sealed class SettleJob
{
    public static float CargoDelay = 2f, CargoWait = 8f, RescueWait = 90f;

    public readonly SettleTask Task;
    private bool done;

    public SettleJob(SettleTask task) => Task = task;

    public bool Fired { get; private set; }
    public float DownTotal { get; private set; }

    public SettleAction Step(SettlePhase phase, float dt, bool rescued)
    {
        if (done || Task == SettleTask.Hold) return SettleAction.None;
        if (Task == SettleTask.Rescue && rescued && phase != SettlePhase.Down)
        {
            done = true;
            return SettleAction.TakeOff;
        }
        if (phase != SettlePhase.Down) return SettleAction.None;
        DownTotal += dt;
        SettleAction act = SettleAction.None;
        if (Task == SettleTask.Cargo)
        {
            if (!Fired && DownTotal >= CargoDelay - 1e-4f) { Fired = true; act |= SettleAction.FireCargo; }
            if (Fired && DownTotal >= CargoDelay + CargoWait - 1e-4f) act |= SettleAction.TakeOff;
        }
        else if (rescued || DownTotal >= RescueWait - 1e-4f) act |= SettleAction.TakeOff;
        if ((act & SettleAction.TakeOff) != 0) done = true;
        return act;
    }
}

internal sealed class SettlePilot
{
    public static float ApproachHeight = 15f, ApproachReached = 3f, ApproachNear = 50f, DescentRate = 1.5f,
        TouchdownRate = 0.4f, FlareGain = 0.25f, ContactHeight = 0.2f, TouchdownSpeed = 1f, TouchdownSlide = 1f,
        MaxSlopeDeg = 15f, ContactDwell = 0.5f, CollectiveRampSeconds = 1f, BounceHeight = 2f, LiftOffHeight = 20f,
        SettleSeconds = 60f, ApproachSeconds = 180f;

    public readonly Vec3 Point;
    private readonly float headingDeg;
    private float since, contact, downFor, rampFrom;
    private ControlOutput last;
    private bool trackOnLift;

    public SettlePilot(Vec3 groundPoint, float headingDeg, float time)
    {
        Point = groundPoint;
        this.headingDeg = headingDeg;
        since = time;
    }

    public SettlePhase Phase { get; private set; }
    public float ApproachLimit = ApproachSeconds;
    public Vec3 Target { get; private set; }

    public static bool Landable(bool dryLand, float normalY) =>
        dryLand && normalY >= (float)System.Math.Cos(MaxSlopeDeg * System.Math.PI / 180.0);

    public void TakeOff()
    {
        if (Phase == SettlePhase.Done || Phase == SettlePhase.LiftOff) return;
        trackOnLift = Phase == SettlePhase.Down;
        Phase = SettlePhase.LiftOff;
    }

    public ControlOutput Step(in AircraftState s, AirframeProfile p, IFlightPipeline pipeline, float time, float dt,
        in LimitContext approach, Action<GroundEventKind> onEvent = null)
    {
        var groundOff = new LimitContext { FloorY = float.NaN, Aggression = 0.3f };
        switch (Phase)
        {
            case SettlePhase.Approach:
            {
                if (time - since > ApproachLimit) return GiveUp(onEvent);
                Vec3 over = Point + Vec3.Up * ApproachHeight;
                bool near = (over - s.Pos).Horizontal.Length < ApproachNear;
                if (!near) over = new Vec3(over.X, System.Math.Max(over.Y, s.Pos.Y), over.Z);
                else if ((over - s.Pos).Horizontal.Length < ApproachReached && System.Math.Abs(s.Pos.Y - over.Y) < ApproachReached)
                {
                    Phase = SettlePhase.Descend;
                    since = time;
                    contact = 0f;
                }
                return last = Fly(over, Vec3.Zero, s, p, pipeline, dt, near ? groundOff : approach);
            }
            case SettlePhase.Descend:
            {
                if (time - since > SettleSeconds) return GiveUp(onEvent);
                bool touching = s.RadarAlt < ContactHeight && System.Math.Abs(s.Vel.Y) < TouchdownSpeed &&
                                s.Vel.Horizontal.Length < TouchdownSlide && s.Up.Y >= (float)System.Math.Cos(MaxSlopeDeg * System.Math.PI / 180.0);
                contact = touching ? contact + dt : 0f;
                if (contact >= ContactDwell - 1e-4f)
                {
                    Phase = SettlePhase.Down;
                    downFor = 0f;
                    rampFrom = last.Throttle;
                    onEvent?.Invoke(GroundEventKind.Landed);
                    return last = Held();
                }
                float rate = Scalar.Clamp(s.RadarAlt * FlareGain, TouchdownRate, DescentRate);
                return last = Fly(new Vec3(Point.X, s.Pos.Y, Point.Z), new Vec3(0f, -rate, 0f), s, p, pipeline, dt, groundOff);
            }
            case SettlePhase.Down:
                if (s.RadarAlt > BounceHeight)
                {
                    Phase = SettlePhase.Descend;
                    since = time;
                    contact = 0f;
                    pipeline.Track(s, last, p);
                    return last;
                }
                downFor += dt;
                return last = Held();
            case SettlePhase.LiftOff:
                if (trackOnLift) { pipeline.Track(s, last, p); trackOnLift = false; }
                if (s.RadarAlt >= LiftOffHeight - 3f)
                {
                    Phase = SettlePhase.Done;
                    onEvent?.Invoke(GroundEventKind.Airborne);
                }
                return last = Fly(Point + Vec3.Up * LiftOffHeight, Vec3.Zero, s, p, pipeline, dt, groundOff);
            default:
                return last;
        }
    }

    private ControlOutput Held() => new ControlOutput
    {
        Throttle = rampFrom * System.Math.Max(0f, 1f - downFor / CollectiveRampSeconds), Brake = 1f,
    };

    private ControlOutput Fly(Vec3 target, Vec3 vel, in AircraftState s, AirframeProfile p, IFlightPipeline pipeline, float dt,
        in LimitContext limits)
    {
        Target = target;
        var intent = new FlightIntent
        {
            Ref = new RefState(target, vel, Vec3.Zero),
            Limits = new SpeedLimits(0f, p.CruiseSpeed, false, true),
            Precision = 1f,
            Aggression = 0.3f,
            HasHeading = true,
            HeadingDeg = headingDeg,
        };
        GuidanceCommand g = pipeline.Guide(intent, s, p);
        return pipeline.Step(g, s, limits, p, dt);
    }

    private ControlOutput GiveUp(Action<GroundEventKind> onEvent)
    {
        Phase = SettlePhase.Done;
        onEvent?.Invoke(GroundEventKind.LandingFailed);
        return last;
    }
}

internal static class GroundOpsController
{
    public static AirbaseSample ReadAirbase(Airbase a, Action<string> logWarning = null)
    {
        var sample = new AirbaseSample
        {
            Name = a.name,
            Center = a.center != null ? a.center.GlobalPosition().ToVec3() : a.transform.GlobalPosition().ToVec3(),
            Radius = a.GetRadius(),
            Attached = a.AttachedAirbase,
        };
        var runways = new List<RunwaySample>();
        if (a.runways != null)
            foreach (Airbase.Runway r in a.runways)
            {
                if (r == null || r.Start == null || r.End == null) continue;
                runways.Add(new RunwaySample
                {
                    Index = r.index,
                    Start = r.Start.GlobalPosition().ToVec3(),
                    End = r.End.GlobalPosition().ToVec3(),
                    Width = r.GetWidth(),
                    Length = r.Length,
                    Reversable = r.Reversable, Takeoff = r.Takeoff, Landing = r.Landing, Arrestor = r.Arrestor, SkiJump = r.SkiJump,
                    Entries = Poses(r.entryPoints),
                    Exits = Poses(r.exitPoints),
                });
            }
        sample.Runways = runways.ToArray();

        var roads = new List<Vec3[]>();
        RoadPathfinding.RoadNetwork network = a.GetTaxiNetwork();
        if (network != null && network.roads != null)
            foreach (RoadPathfinding.Road road in network.roads)
            {
                if (road == null || road.points == null || road.points.Count < 2) continue;
                var points = new Vec3[road.points.Count];
                for (int i = 0; i < points.Length; i++) points[i] = road.points[i].ToVec3();
                roads.Add(points);
            }
        sample.Roads = roads.ToArray();

        var hangars = new List<HangarSample>();
        if (a.hangars != null)
            for (int i = 0; i < a.hangars.Count; i++)
            {
                Hangar h = a.hangars[i];
                Transform spawn = h != null ? h.GetSpawnTransform() : null;
                if (spawn == null) continue;
                hangars.Add(new HangarSample
                {
                    Index = i,
                    Spawn = new WingPose(spawn.GlobalPosition().ToVec3(), spawn.forward.ToVec3()),
                    Available = h.Available,
                    CarrierDoors = h.waitForOpenBeforeSpawn,
                });
            }
        sample.Hangars = hangars.ToArray();
        sample.ServicePoints = Poses(a.servicePoints);

        var pads = new List<WingPose>();
        if (a.verticalLandingPoints != null)
            foreach (Airbase.VerticalLandingPoint v in a.verticalLandingPoints)
                if (v != null && v.point != null) pads.Add(new WingPose(v.point.GlobalPosition().ToVec3(), v.point.forward.ToVec3()));
        sample.Pads = pads.ToArray();

        string dropped = FieldBounds.Prune(sample);
        if (dropped != null) logWarning?.Invoke("[Ground] " + a.name + ": not part of the field, not used: " + dropped);
        return sample;
    }

    public static bool TryReservePad(Aircraft aircraft, out Airbase airbase, out Airbase.VerticalLandingPoint pad)
    {
        airbase = null;
        pad = null;
        if (aircraft == null || aircraft.NetworkHQ == null) return false;
        var query = new RunwayQuery
        {
            RunwayType = RunwayQueryType.Vertical,
            MinSize = aircraft.maxRadius,
        };
        return aircraft.NetworkHQ.TryGetNearestAirbase(aircraft.transform.position, out airbase, query) &&
               airbase != null && airbase.TryRequestVerticalLanding(aircraft, query, out pad);
    }

    public static bool TryReserveRunway(
        Aircraft aircraft, float minSize, float landingSpeed, bool tailHook,
        out Airbase airbase, out Airbase.Runway.RunwayUsage usage)
    {
        airbase = null;
        usage = default;
        if (aircraft == null || aircraft.NetworkHQ == null) return false;
        var query = new RunwayQuery
        {
            RunwayType = RunwayQueryType.Landing,
            MinSize = minSize,
            LandingSpeed = landingSpeed,
            TailHook = tailHook,
        };
        airbase = aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position, query);
        Airbase.Runway.RunwayUsage? result = airbase != null ? airbase.RequestLanding(aircraft, query) : null;
        if (!result.HasValue) return false;
        usage = result.Value;
        return true;
    }

    public static bool IsRunwaySuitable(Airbase.Runway runway, float minSize, float landingSpeed, bool tailHook)
    {
        if (runway == null) return false;
        var query = new RunwayQuery
        {
            RunwayType = RunwayQueryType.Landing,
            MinSize = minSize,
            LandingSpeed = landingSpeed,
            TailHook = tailHook,
        };
        return runway.IsSuitable(query);
    }

    public static void DeregisterPad(Airbase.VerticalLandingPoint pad, Aircraft aircraft)
    {
        if (pad == null || aircraft == null) return;
        Queue<Aircraft> queue = pad.GetLandingQueue();
        if (queue == null) return;
        for (int i = queue.Count; i > 0; i--)
        {
            Aircraft queued = queue.Dequeue();
            if (queued != null && queued != aircraft) queue.Enqueue(queued);
        }
    }

    public static void DeregisterRunway(Airbase airbase, Aircraft aircraft)
    {
        if (airbase == null || aircraft == null || airbase.runways == null) return;
        foreach (Airbase.Runway r in airbase.runways)
            if (r != null) r.DeregisterLanding(aircraft);
    }

    public static float SampleSeverity(Aircraft aircraft, bool baseline, ref float startHitPoints)
    {
        if (aircraft == null) return 0f;
        IList<UnitPart> parts = aircraft.partLookup;
        if (parts == null || parts.Count == 0) parts = aircraft.GetComponentsInChildren<UnitPart>(true);
        int count = parts == null ? 0 : parts.Count;
        float hp = 0f;
        for (int i = 0; i < count; i++)
        {
            UnitPart part = parts[i];
            if (part != null) hp += part.hitPoints;
        }
        if (baseline) startHitPoints = hp;
        return AirframeSeverity.FromParts(count, hp, startHitPoints, 0);
    }

    private static WingPose[] Poses(Transform[] transforms)
    {
        var poses = new List<WingPose>();
        if (transforms != null)
            foreach (Transform t in transforms)
                if (t != null) poses.Add(new WingPose(t.GlobalPosition().ToVec3(), t.forward.ToVec3()));
        return poses.ToArray();
    }
}
