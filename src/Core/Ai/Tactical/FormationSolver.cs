using System;
using System.Numerics;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Tactical;

internal enum FormationRole : byte { Slot, HighCover, Trail }

internal enum AnchorKind : byte { Player, Aircraft, Ground }

internal struct AnchorSample
{
    public AnchorKind Kind;
    public Vec3 Pos, Vel;
    public float BankDeg;
    public bool Present;
    public bool Airborne;
    public bool IsPlayer;
    public Vec3 Fwd;
    public bool CanHover;
}

internal struct LeaderEstimate
{
    public Vec3 Pos, Vel, Acc;
    public Vec3 Track;
    public float BankDeg, BankRateDps;
    public float TurnRate;
    public float TurnAccel;
    public bool Flying;

    public float Speed => Vel.Length;
}

/// <summary>
/// Smooths the formation leader's motion into acceleration, bank and turn rate, so wingmen follow without copying every
/// twitch; reacts faster when the leader is a player.
/// </summary>
internal sealed class LeaderEstimator
{
    public static float AccelTau = 0.25f, PlayerAccelTau = 0.12f, JerkLimit = 40f;
    public static float BankRateLimit = 180f, PlayerBankRateLimit = 360f, MinFlyingSpeed = 25f;
    public static float TrackHoldSpeed = 5f, TrackBlendSpeed = 15f;

    private Vec3 lastVel, filtered, acc, track = Vec3.Forward;
    private float bank, turnRate;
    private bool primed;

    public LeaderEstimate Estimate;

    public void Reset()
    {
        primed = false;
        track = Vec3.Forward;
        Estimate = default;
    }

    public LeaderEstimate Update(in AnchorSample s, float dt, float latency = 0f)
    {
        if (!s.Present)
        {
            primed = false;
            Estimate.Flying = false;
            return Estimate;
        }
        if (!primed)
        {
            lastVel = s.Vel;
            bank = s.BankDeg;
            filtered = Vec3.Zero;
            acc = Vec3.Zero;
            turnRate = 0f;
            primed = true;
        }
        if (dt > 0f)
        {
            Vec3 raw = (s.Vel - lastVel) / dt;
            float k = 1f - (float)System.Math.Exp(-dt / (s.IsPlayer ? PlayerAccelTau : AccelTau));
            filtered += (raw - filtered) * k;
            Vec3 step = filtered - acc;
            float maxStep = JerkLimit * dt, length = step.Length;
            acc += length > maxStep ? step * (maxStep / length) : step;

            float previousBank = bank;
            bank = ConstraintChain.SlewBank(bank, s.BankDeg, (s.IsPlayer ? PlayerBankRateLimit : BankRateLimit) * dt);
            Estimate.BankRateDps = Scalar.Wrap180(bank - previousBank) / dt;
            float previousRate = turnRate;
            turnRate = TurnRateOf(s.Vel, acc);
            Estimate.TurnAccel = (turnRate - previousRate) / dt;
        }
        lastVel = s.Vel;
        Vec3 horizontal = s.Vel.Horizontal, nose = s.Fwd.Horizontal;
        float speed = horizontal.Length;
        if (nose.SqrLength > 0.25f && speed < TrackBlendSpeed)
        {
            Vec3 n = nose.Normalized;
            float w = speed > 1e-3f ? Scalar.SmoothStep(TrackHoldSpeed, TrackBlendSpeed, speed) : 0f;
            Vec3 blended = w > 0f ? Vec3.Lerp(n, horizontal / speed, w) : n;
            track = blended.SqrLength > 1e-4f ? blended.Normalized : n;
        }
        else if (speed > 1f) track = horizontal.Normalized;

        float d = System.Math.Max(0f, dt + latency);
        Estimate.Pos = s.Pos + s.Vel * d + acc * (0.5f * d * d);
        Estimate.Vel = s.Vel + acc * d;
        Estimate.Acc = acc;
        Estimate.Track = track;
        Estimate.BankDeg = bank;
        Estimate.TurnRate = turnRate;
        Estimate.Flying = s.Kind == AnchorKind.Ground || s.Airborne && (s.CanHover || s.Vel.Length >= MinFlyingSpeed);
        return Estimate;
    }

    private static float TurnRateOf(Vec3 vel, Vec3 acc)
    {
        Vec3 horizontal = vel.Horizontal;
        float speed = horizontal.Length;
        if (speed < 1f) return 0f;
        return Vec3.Dot(acc, Vec3.Cross(Vec3.Up, horizontal / speed)) / speed;
    }
}

/// <summary>
/// Recent leader motion by time: gives where the leader was some seconds ago, so aircraft far behind fly the same path
/// through a turn instead of cutting the corner.
/// </summary>
internal sealed class LeaderHistory
{
    public const int Capacity = 512;

    private readonly LeaderEstimate[] items = new LeaderEstimate[Capacity];
    private readonly float[] times = new float[Capacity];
    private float clock;
    private int newest = -1, count;

    public void Push(in LeaderEstimate e, float dt)
    {
        if (count > 0 && dt <= 0f)
        {
            items[newest] = e;
            return;
        }
        clock += System.Math.Max(0f, dt);
        newest = (newest + 1) % Capacity;
        items[newest] = e;
        times[newest] = clock;
        if (count < Capacity) count++;
    }

    public void Clear()
    {
        count = 0;
        newest = -1;
        clock = 0f;
    }

    public LeaderEstimate At(float seconds)
    {
        if (count == 0) return default;
        if (seconds <= 0f) return TurnFrame.Delayed(items[newest], seconds);
        float target = clock - seconds;
        int oldest = Index(0);
        if (target <= times[oldest]) return TurnFrame.Delayed(items[oldest], times[oldest] - target);

        int lo = 0, hi = count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (times[Index(mid)] <= target) lo = mid;
            else hi = mid;
        }
        int a = Index(lo), b = Index(hi);
        float span = times[b] - times[a];
        return Blend(items[a], items[b], span > 0f ? Scalar.Clamp01((target - times[a]) / span) : 1f);
    }

    private int Index(int fromOldest) => (newest - count + 1 + fromOldest + Capacity) % Capacity;

    public static LeaderEstimate Blend(in LeaderEstimate a, in LeaderEstimate b, float t)
    {
        Vec3 track = Vec3.Lerp(a.Track, b.Track, t).Normalized;
        return new LeaderEstimate
        {
            Pos = Vec3.Lerp(a.Pos, b.Pos, t),
            Vel = Vec3.Lerp(a.Vel, b.Vel, t),
            Acc = Vec3.Lerp(a.Acc, b.Acc, t),
            Track = track.SqrLength > 0.5f ? track : b.Track,
            BankDeg = a.BankDeg + Scalar.Wrap180(b.BankDeg - a.BankDeg) * t,
            BankRateDps = Scalar.Lerp(a.BankRateDps, b.BankRateDps, t),
            TurnRate = Scalar.Lerp(a.TurnRate, b.TurnRate, t),
            TurnAccel = Scalar.Lerp(a.TurnAccel, b.TurnAccel, t),
            Flying = b.Flying,
        };
    }
}

/// <summary>Breadcrumbs of the leader's route by distance flown, not time; wingmen in the trail role look up their point and direction on it.</summary>
internal sealed class AnchorTrail
{
    public const int Capacity = 512;
    public static float CrumbSpacing = 150f;

    private readonly Vec3[] points = new Vec3[Capacity];
    private readonly float[] arcs = new float[Capacity];
    private int newest = -1, count;
    private Vec3 current;

    public float Head { get; private set; }
    public float Start => count == 0 ? 0f : arcs[Index(0)];

    public void Clear()
    {
        count = 0;
        newest = -1;
        Head = 0f;
    }

    public void Push(Vec3 anchor)
    {
        if (count == 0)
        {
            Add(anchor, 0f);
            current = anchor;
            Head = 0f;
            return;
        }
        Head += (anchor - current).Length;
        current = anchor;
        if (Head - arcs[newest] >= CrumbSpacing) Add(anchor, Head);
    }

    public Vec3 PointAt(float s, out Vec3 direction)
    {
        direction = Vec3.Forward;
        if (count == 0) return Vec3.Zero;
        int oldest = Index(0);
        if (s <= arcs[oldest])
        {
            direction = Direction(points[oldest], count > 1 ? points[Index(1)] : current, direction);
            return points[oldest];
        }
        if (s >= arcs[newest])
        {
            float span = Head - arcs[newest];
            if (span <= 1e-3f)
            {
                if (count > 1) direction = Direction(points[Index(count - 2)], points[newest], direction);
                return current;
            }
            direction = Direction(points[newest], current, direction);
            return Vec3.Lerp(points[newest], current, Scalar.Clamp01((s - arcs[newest]) / span));
        }
        int lo = 0, hi = count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (arcs[Index(mid)] <= s) lo = mid;
            else hi = mid;
        }
        int a = Index(lo), b = Index(hi);
        direction = Direction(points[a], points[b], direction);
        return Vec3.Lerp(points[a], points[b], (s - arcs[a]) / System.Math.Max(1e-3f, arcs[b] - arcs[a]));
    }

    public float Nearest(Vec3 p)
    {
        if (count == 0) return 0f;
        float best = float.MaxValue, bestArc = arcs[Index(0)];
        for (int i = 0; i < count; i++)
        {
            int a = Index(i);
            Vec3 from = points[a], to = i + 1 < count ? points[Index(i + 1)] : current;
            float arcTo = i + 1 < count ? arcs[Index(i + 1)] : Head;
            Vec3 seg = (to - from).Horizontal;
            float length2 = seg.SqrLength;
            float t = length2 > 1e-6f ? Scalar.Clamp01(Vec3.Dot((p - from).Horizontal, seg) / length2) : 0f;
            float d = ((from + (to - from) * t) - p).Horizontal.SqrLength;
            if (d < best) { best = d; bestArc = arcs[a] + (arcTo - arcs[a]) * t; }
        }
        return bestArc;
    }

    private void Add(Vec3 p, float arc)
    {
        newest = (newest + 1) % Capacity;
        points[newest] = p;
        arcs[newest] = arc;
        if (count < Capacity) count++;
    }

    private int Index(int fromOldest) => (newest - count + 1 + fromOldest + Capacity) % Capacity;

    private static Vec3 Direction(Vec3 from, Vec3 to, Vec3 fallback)
    {
        Vec3 d = (to - from).Horizontal;
        return d.SqrLength > 1e-6f ? d.Normalized : fallback;
    }
}

internal static class AirStart
{
    public static float BehindM = 2000f, BelowM = 150f, LateralM = 200f, LateralStepM = 150f;
    public static float TerrainClearanceM = 300f, MinSpeedFactor = 1.5f;
    public static float RotaryBehindM = 1000f, RotaryAboveM = 50f, RotaryTerrainClearanceM = 150f;

    public static Vec3 Velocity(Vec3 leaderVel, float loadedMinimum)
    {
        float floor = MinSpeedFactor * loadedMinimum;
        return leaderVel.Length >= floor ? leaderVel : Direction(leaderVel) * floor;
    }

    public static Vec3 Heading(Vec3 leaderVel)
    {
        Vec3 h = leaderVel.Horizontal;
        return h.SqrLength > 1f ? h.Normalized : Vec3.Forward;
    }

    public static Vec3 Direction(Vec3 leaderVel) => leaderVel.SqrLength > 1f ? leaderVel.Normalized : Heading(leaderVel);

    public static Vec3 ForSlot(FormationDefinition def, int slot, Vec3 leaderPos, Vec3 leaderVel, float groundY) =>
        Position(leaderPos, leaderVel, SlotSolver.SlotFor(def, slot).Right, slot, groundY);

    public static Vec3 RotaryPosition(Vec3 leaderPos, Vec3 leaderVel, float slotRight, int index, float groundY)
    {
        Vec3 fwd = Heading(leaderVel);
        Vec3 right = Vec3.Cross(Vec3.Up, fwd);
        float side = slotRight < 0f ? -1f : 1f;
        Vec3 p = leaderPos - fwd * RotaryBehindM + right * (side * (LateralM + LateralStepM * index));
        float y = System.Math.Max(leaderPos.Y + RotaryAboveM, groundY + RotaryTerrainClearanceM);
        return new Vec3(p.X, y, p.Z);
    }

    public static Vec3 RotaryVelocity(Vec3 leaderVel, float cruise)
    {
        Vec3 h = leaderVel.Horizontal;
        float speed = h.Length;
        return speed > 1e-3f ? h * (System.Math.Min(speed, cruise) / speed) : Vec3.Zero;
    }

    public static Vec3 Position(Vec3 leaderPos, Vec3 leaderVel, float slotRight, int index, float groundY)
    {
        Vec3 fwd = Heading(leaderVel);
        Vec3 right = Vec3.Cross(Vec3.Up, fwd);
        float side = slotRight < 0f ? -1f : 1f;
        Vec3 p = leaderPos - fwd * BehindM + right * (side * (LateralM + LateralStepM * index));
        float y = System.Math.Max(leaderPos.Y - BelowM, groundY + TerrainClearanceM);
        return new Vec3(p.X, y, p.Z);
    }
}

/// <summary>
/// Pure maths for where a formation slot is and how it moves while the leader turns: close slots roll with the leader's
/// wings, distant ones stay level, slots behind lag in time.
/// </summary>
internal static class TurnFrame
{
    public static float RollFollowNear = 15f, RollFollowFar = 45f;
    public static float DiffStep = 0.1f;
    public static float PathSpeedFloor = 50f;

    public static float PathDelay(float aft, float speed, out float rigidAft)
    {
        float delay = aft / System.Math.Max(PathSpeedFloor, speed);
        rigidAft = speed >= PathSpeedFloor ? 0f : aft * (1f - speed / PathSpeedFloor);
        return delay;
    }

    public static float RigidAftRate(float aft, float speed, float along) =>
        speed < PathSpeedFloor ? -aft * along / PathSpeedFloor : 0f;

    public static float Along(in LeaderEstimate leader)
    {
        float speed = leader.Vel.Length;
        return speed > 0.1f ? Vec3.Dot(leader.Acc, leader.Vel / speed) : Vec3.Dot(leader.Acc, leader.Track);
    }

    public static float RollFollowWeight(float distanceM, float overrideWeight) =>
        overrideWeight >= 0f
            ? Scalar.Clamp01(overrideWeight)
            : 1f - Scalar.SmoothStep(RollFollowNear, RollFollowFar, System.Math.Abs(distanceM));

    public static float Reach(float right, float aft, float up) => (float)System.Math.Sqrt(right * right + aft * aft + up * up);

    public static Vec3 Offset(Vec3 velocity, Vec3 track, float bankDeg, float right, float aft, float up, float w)
    {
        Vec3 t = velocity.Horizontal;
        t = t.Length >= LeaderEstimator.TrackBlendSpeed ? t.Normalized : track;
        Vec3 c = Vec3.Cross(Vec3.Up, t);
        if (w <= 0f) return c * right - t * aft + Vec3.Up * up;

        Vec3 path = velocity.Length >= LeaderEstimator.TrackBlendSpeed ? velocity.Normalized : t;
        Vec3 f = w >= 1f ? path : Vec3.Lerp(t, path, w).Normalized;
        if (f.SqrLength < 0.5f) f = t;
        Vec3 r = Vec3.Cross(Vec3.Up, f);
        r = r.SqrLength > 1e-4f ? r.Normalized : c;
        Vec3 u = Vec3.Cross(f, r);
        float phi = Scalar.Clamp01(w) * bankDeg * Scalar.Deg2Rad;
        float cb = (float)System.Math.Cos(phi), sb = (float)System.Math.Sin(phi);
        return (r * cb - u * sb) * right - f * aft + (u * cb + r * sb) * up;
    }

    public static RefState Evaluate(in LeaderEstimate leader, float frameBankDeg, float frameBankRateDps,
        float right, float aft, float up, float w, float rigidAft = 0f, float rigidAftRate = 0f)
    {
        LeaderEstimate at = leader;
        if (aft != 0f)
        {
            float speed = leader.Vel.Length;
            at = Delayed(leader, PathDelay(aft, speed, out float uncovered));
            rigidAft += uncovered;
            rigidAftRate += RigidAftRate(aft, speed, Along(leader));
        }
        float h = DiffStep;
        Vec3 back = Relative(at, -h, frameBankDeg, frameBankRateDps, right, rigidAft - rigidAftRate * h, up, w);
        Vec3 now = Relative(at, 0f, frameBankDeg, frameBankRateDps, right, rigidAft, up, w);
        Vec3 ahead = Relative(at, h, frameBankDeg, frameBankRateDps, right, rigidAft + rigidAftRate * h, up, w);
        return new RefState(at.Pos + now, (ahead - back) / (2f * h), (ahead - now * 2f + back) / (h * h));
    }

    public static LeaderEstimate Delayed(in LeaderEstimate leader, float seconds)
    {
        LeaderEstimate d = leader;
        Vec3 horizontal = leader.Vel.Horizontal;
        float speed = horizontal.Length;
        if (speed < LeaderEstimator.TrackBlendSpeed)
        {
            d.Pos = leader.Pos - leader.Vel * seconds + leader.Acc * (0.5f * seconds * seconds);
            d.Vel = leader.Vel - leader.Acc * seconds;
            return d;
        }
        Vec3 t = horizontal / speed, c = Vec3.Cross(Vec3.Up, t);
        double angle = -leader.TurnRate * seconds, squared = angle * angle;
        double sinc = System.Math.Abs(angle) < 1e-3 ? 1d - squared / 6d : System.Math.Sin(angle) / angle;
        double cosc = System.Math.Abs(angle) < 1e-3 ? angle / 2d : (1d - System.Math.Cos(angle)) / angle;
        float along = Vec3.Dot(leader.Acc, t), lateral = Vec3.Dot(leader.Acc, c);
        d.Pos = leader.Pos + (t * (float)sinc + c * (float)cosc) * (-seconds * speed)
                + t * (0.5f * along * seconds * seconds)
                + Vec3.Up * (-leader.Vel.Y * seconds + 0.5f * leader.Acc.Y * seconds * seconds);
        Vec3 tBack = t * (float)System.Math.Cos(angle) + c * (float)System.Math.Sin(angle);
        d.Vel = tBack * (speed - along * seconds) + Vec3.Up * (leader.Vel.Y - leader.Acc.Y * seconds);
        d.Acc = tBack * along + Vec3.Cross(Vec3.Up, tBack) * lateral + Vec3.Up * leader.Acc.Y;
        d.Track = tBack;
        return d;
    }

    public static Vec3 PredictVelocity(in LeaderEstimate leader, float tau)
    {
        Vec3 horizontal = leader.Vel.Horizontal;
        float speed = horizontal.Length;
        if (speed < 1f) return leader.Vel + leader.Acc * tau;
        Vec3 t = horizontal / speed;
        float psi = leader.TurnRate * tau + 0.5f * leader.TurnAccel * tau * tau;
        Vec3 turned = t * (float)System.Math.Cos(psi) + Vec3.Cross(Vec3.Up, t) * (float)System.Math.Sin(psi);
        return turned * (speed + Vec3.Dot(leader.Acc, t) * tau) + Vec3.Up * (leader.Vel.Y + leader.Acc.Y * tau);
    }

    private static Vec3 Relative(in LeaderEstimate leader, float tau, float bank, float bankRate,
        float right, float aft, float up, float w)
    {
        Vec3 travel = leader.Vel * tau + leader.Acc * (0.5f * tau * tau);
        return travel + Offset(PredictVelocity(leader, tau), leader.Track, bank + bankRate * tau, right, aft, up, w);
    }
}

/// <summary>
/// Pure maths for the cut-off course to a moving, turning formation slot: how many seconds until a wingman can meet it and
/// where the slot will be then.
/// </summary>
internal static class FormationIntercept
{
    internal readonly struct Plan
    {
        public readonly Vector2 Gap, ArrivalVelocity;
        public readonly float Seconds;
        public Plan(Vector2 gap, Vector2 arrivalVelocity, float seconds)
        { Gap = gap; ArrivalVelocity = arrivalVelocity; Seconds = seconds; }
    }

    public static Plan Solve(Vector2 toSlot, Vector2 leaderVelocity, Vector2 slotOffset,
        Vector2 slotVelocity, float ownSpeed, float maximumSpeed, float turnRate)
    {
        float distance = toSlot.Length();
        float shortLead = System.Math.Min(6f, distance / System.Math.Max(50f, ownSpeed));

        float horizon = System.Math.Min(45f, 0.7853982f / System.Math.Max(0.001f, System.Math.Abs(turnRate)));
        float intercept = InterceptSeconds(toSlot, leaderVelocity,
            System.Math.Max(ownSpeed, maximumSpeed * 0.9f), horizon);
        float blend = LongRangeBlend(distance);
        float seconds = shortLead + (intercept - shortLead) * blend;
        seconds = System.Math.Min(seconds, horizon);
        var travel = FormationTracking.Arc(leaderVelocity.X, 0f, leaderVelocity.Y, turnRate, seconds);
        float sweep = FormationTracking.Sweep(turnRate, seconds);
        Vector2 offset = Rotate(slotOffset, sweep);
        return new Plan(toSlot + new Vector2(travel.x, travel.z) + offset - slotOffset,
            Rotate(slotVelocity, sweep), seconds);
    }

    internal static float InterceptSeconds(Vector2 gap, Vector2 velocity, float speed, float horizon)
    {
        double a = (double)velocity.X * velocity.X + (double)velocity.Y * velocity.Y - (double)speed * speed;
        double b = 2d * ((double)gap.X * velocity.X + (double)gap.Y * velocity.Y);
        double c = (double)gap.X * gap.X + (double)gap.Y * gap.Y;
        if (c < 1d) return 0f;
        double time = double.PositiveInfinity;
        if (System.Math.Abs(a) < 0.001d)
        {
            if (b < -0.001d) time = -c / b;
        }
        else
        {
            double discriminant = b * b - 4d * a * c;
            if (discriminant >= 0d)
            {
                double root = System.Math.Sqrt(discriminant);
                double q = -0.5d * (b + (b >= 0d ? root : -root));
                double t1 = q / a, t2 = System.Math.Abs(q) > 1e-9d ? c / q : double.PositiveInfinity;
                if (t1 >= 0d) time = t1;
                if (t2 >= 0d) time = System.Math.Min(time, t2);
            }
        }
        return (float)System.Math.Max(0d, System.Math.Min(System.Math.Max(0f, horizon), time));
    }

    internal static float LongRangeBlend(float distance) => Scalar.SmoothStep(600f, 2400f, distance);

    private static Vector2 Rotate(Vector2 v, float angle)
    {
        float c = (float)System.Math.Cos(angle), s = (float)System.Math.Sin(angle);
        return new Vector2(v.X * c + v.Y * s, v.Y * c - v.X * s);
    }
}

internal static class FormationTracking
{
    public static float Sweep(float turnRate, float seconds) =>
        Scalar.Clamp(turnRate * System.Math.Max(0f, seconds), -(float)System.Math.PI / 2f, (float)System.Math.PI / 2f);

    public static (float x, float y, float z) Arc(float vx, float vy, float vz, float turnRate, float seconds)
    {
        double time = System.Math.Max(0f, seconds);
        double angle = Sweep(turnRate, seconds);
        double squared = angle * angle;
        double sinc = System.Math.Abs(angle) < 0.001d
            ? 1d - squared / 6d + squared * squared / 120d : System.Math.Sin(angle) / angle;
        double cosc = System.Math.Abs(angle) < 0.001d
            ? angle * (0.5d - squared / 24d + squared * squared / 720d)
            : (1d - System.Math.Cos(angle)) / angle;
        return ((float)(time * (vx * sinc + vz * cosc)),
                (float)(time * vy),
                (float)(time * (vz * sinc - vx * cosc)));
    }
}

internal struct RejoinOutput
{
    public RefState Ref;
    public float Sigma;
    public bool FallingBehind, FallingBehindStarted, FallingBehindCleared;
    public float InterceptSeconds;
}

/// <summary>
/// Brings one wingman back into formation: cut-off course at its own height lane, then a point behind and below, then the
/// slot in turn; reports when it is falling behind.
/// </summary>
internal sealed class RejoinPlanner
{
    public static float LaneStep = 30f, LaneClearance = 5f, LaneCapture = 10f, LaneRelease = 100f, PreSlotLow = 20f;
    public static float SigmaNear = 1f, SigmaFar = 2f, SigmaTauDown = 0.7f, SigmaTauUp = 2.5f;
    public static float InSlotFraction = 0.3f, AdvancedSigma = 0.95f, StaggerDeadlockSeconds = 30f;
    public static float BehindEnterSeconds = 120f, BehindExitSeconds = 60f, BehindPersistSeconds = 10f;
    public static float InterceptHorizon = 1000f;

    private float sigmaPre, sigmaSlot, waited;
    private bool primed, behind, above, onLane;
    private Persistence behindTimer;

    public float LaneStepM = LaneStep;

    public void Reset()
    {
        primed = behind = above = onLane = false;
        sigmaPre = sigmaSlot = waited = 0f;
        behindTimer = default;
    }

    public RejoinOutput Step(in AircraftState s, in SlotTarget slot, in LeaderEstimate leader, int lane,
        float spacing, float availableSpeed, bool staggerClear, float dt, float stack = 0f)
    {
        RefState target = slot.Ref;
        var pre = new RefState(target.Pos - leader.Track * spacing - Vec3.Up * PreSlotLow, target.Vel, target.Acc);

        float intercept = FormationIntercept.InterceptSeconds(Flat(target.Pos - s.Pos), Flat(target.Vel),
            availableSpeed, InterceptHorizon);
        bool wasBehind = behind;
        if (!behind) behind = behindTimer.Update(intercept > BehindEnterSeconds, BehindPersistSeconds, dt);
        else if (intercept < BehindExitSeconds) { behind = false; behindTimer = default; }

        float baseY = leader.Pos.Y + stack;
        if (!above && s.Pos.Y > baseY + LaneStepM) above = true;
        else if (above && s.Pos.Y < baseY - LaneStepM) above = false;
        float laneDepth = (above ? -1f : 1f) * LaneStepM * lane;

        float offLane = System.Math.Abs(s.Pos.Y - (baseY - laneDepth));
        if (offLane < LaneCapture) onLane = true;
        else if (offLane > LaneRelease) onLane = false;

        float dSlot = (target.Pos - s.Pos).Length;
        float d = System.Math.Min(LaneAwareDistance(s.Pos, pre.Pos, baseY - laneDepth), dSlot);
        float rawPre = behind ? 0f : 1f - Scalar.SmoothStep(SigmaNear, SigmaFar, d / System.Math.Max(1f, spacing));
        bool inSlot = dSlot < InSlotFraction * spacing;
        if (staggerClear) waited = 0f;
        else if (!inSlot && sigmaPre >= AdvancedSigma) waited += dt;
        bool advancing = staggerClear || inSlot || sigmaSlot > AdvancedSigma || waited >= StaggerDeadlockSeconds;
        float rawSlot = advancing ? rawPre : 0f;

        if (!primed) { sigmaPre = rawPre; sigmaSlot = rawSlot; primed = true; }
        sigmaPre = Filter(sigmaPre, rawPre, dt);
        sigmaSlot = Filter(sigmaSlot, rawSlot, dt);

        RefState reference = target;
        if (sigmaSlot < 0.99999f)
        {
            RefState approach = pre;
            if (sigmaPre < 0.99999f)
            {
                RefState rendezvous = behind ? target : Rendezvous(s, pre, leader, baseY - laneDepth, availableSpeed, onLane);
                approach = Blend(rendezvous, pre, sigmaPre);
            }
            reference = Blend(approach, target, sigmaSlot);
        }

        return new RejoinOutput
        {
            Ref = reference,
            Sigma = sigmaPre * sigmaSlot,
            FallingBehind = behind,
            FallingBehindStarted = behind && !wasBehind,
            FallingBehindCleared = wasBehind && !behind,
            InterceptSeconds = intercept,
        };
    }

    private static RefState Rendezvous(in AircraftState s, in RefState pre, in LeaderEstimate leader, float laneY,
        float availableSpeed, bool onLane)
    {
        FormationIntercept.Plan plan = FormationIntercept.Solve(Flat(pre.Pos - s.Pos), Flat(leader.Vel),
            Flat(pre.Pos - leader.Pos), Flat(pre.Vel), s.Speed, availableSpeed, leader.TurnRate);
        var cutoff = new RefState(
            new Vec3(s.Pos.X + plan.Gap.X, laneY, s.Pos.Z + plan.Gap.Y),
            new Vec3(plan.ArrivalVelocity.X, 0f, plan.ArrivalVelocity.Y), Vec3.Zero);

        Vec3 across = Vec3.Cross(Vec3.Up, leader.Track);
        Vec3 gap = (pre.Pos - s.Pos).Horizontal;
        float length = gap.Length;
        float ahead = length > 1f ? Scalar.Clamp01(Vec3.Dot(gap, leader.Track) / length) : 1f;
        RefState faded = Blend(pre, cutoff, ahead);
        Vec3 pos = pre.Pos + across * Vec3.Dot(faded.Pos - pre.Pos, across);
        pos = new Vec3(pos.X, cutoff.Pos.Y, pos.Z);

        float memberSide = Vec3.Dot(s.Pos - leader.Pos, across), refSide = Vec3.Dot(pos - leader.Pos, across);
        float hold = onLane ? 0f : Scalar.SmoothStep(LaneCapture, 2f * LaneCapture, System.Math.Abs(s.Pos.Y - cutoff.Pos.Y));
        pos += across * ((memberSide - refSide) * hold);
        return new RefState(pos, new Vec3(faded.Vel.X, leader.Vel.Y, faded.Vel.Z), new Vec3(faded.Acc.X, 0f, faded.Acc.Z));
    }

    private static float LaneAwareDistance(Vec3 member, Vec3 pre, float laneY)
    {
        float low = System.Math.Min(laneY, pre.Y), high = System.Math.Max(laneY, pre.Y);
        float outside = member.Y < low ? low - member.Y : member.Y > high ? member.Y - high : 0f;
        float horizontal = (pre - member).Horizontal.Length;
        return (float)System.Math.Sqrt(horizontal * horizontal + outside * outside);
    }

    private static float Filter(float current, float target, float dt)
    {
        if (dt <= 0f) return current;
        float tau = target < current ? SigmaTauDown : SigmaTauUp;
        return current + (target - current) * (1f - (float)System.Math.Exp(-dt / tau));
    }

    private static RefState Blend(in RefState a, in RefState b, float t) =>
        new RefState(Vec3.Lerp(a.Pos, b.Pos, t), Vec3.Lerp(a.Vel, b.Vel, t), Vec3.Lerp(a.Acc, b.Acc, t));

    private static Vector2 Flat(Vec3 v) => new Vector2(v.X, v.Z);
}

internal struct SlotTarget
{
    public RefState Ref;
    public float Lateral;
    public float RollFollow;
    public float FrameBankDeg;
    public int Element;
    public bool Crossing;
}

internal struct MemberCapability
{
    public float MaxSpeed, MinSpeed;
}

/// <summary>
/// Places every formation slot each step from shape, spacing and leader motion; shapes that allow it squeeze in hard turns,
/// swap sides in long ones and stay above the terrain floor.
/// </summary>
internal sealed class SlotSolver
{
    public static float SpeedMargin = 5f, CompressOmega = 2.4f, RollSwingMax = 20f;
    public static float CrossoverTriggerDeg = 60f, CrossoverSeconds = 8f, RearmLevelSeconds = 20f;
    public static float LevelTurnRate = 0.02f;
    public static float HistoryBlendStart = 0.5f, HistoryBlendFull = 1.5f;
    public static float StackRate = 15f;

    public float StackOffset;
    public float StackNow { get; private set; }

    private const int N = FormationCatalog.MaxSlots;
    private float compress = 1f, compressRate;
    private readonly float[] frameBank = new float[N];
    private readonly bool[] framePrimed = new bool[N];
    private float mirror = 1f, crossTime = -1f;
    private float turnAccum, levelTime;
    private int turnDir;

    public void ResetStack() => StackOffset = StackNow = 0f;

    public void ResetShape()
    {
        mirror = 1f;
        crossTime = -1f;
        turnAccum = 0f;
        turnDir = 0;
        levelTime = 0f;
        compress = 1f;
        compressRate = 0f;
        Array.Clear(framePrimed, 0, framePrimed.Length);
    }

    public void ResetSlot(int slot) => framePrimed[slot] = false;

    public void Solve(FormationDefinition def, float spacing, in LeaderEstimate leader, MemberCapability[] caps,
        int count, float floorY, float clearance, float dt, SlotTarget[] output, LeaderHistory history = null)
    {
        spacing = def.ClampSpacing(spacing);
        float step = StackRate * dt, stackWas = StackNow;
        StackNow += Scalar.Clamp(StackOffset - StackNow, -step, step);
        float stackRate = dt > 0f ? (StackNow - stackWas) / dt : 0f;
        count = System.Math.Min(count, N);
        if ((def.Modifiers & FormationModifiers.Crossover) != 0) TrackTurn(leader.TurnRate, dt);
        float sign = Crossover(def, spacing, count, dt, out float bump);
        bool crossing = crossTime >= 0f;

        float k = 1f;
        if ((def.Modifiers & FormationModifiers.TurnCompress) != 0)
        {
            float target = 1f;
            for (int i = 0; i < count; i++)
                target = System.Math.Min(target, CompressTarget(SlotFor(def, i).Right * spacing * mirror, leader, caps[i]));
            k = EaseCompress(target, dt);
        }
        float speed = leader.Speed;
        float along = TurnFrame.Along(leader);
        for (int i = 0; i < count; i++)
        {
            SlotDef slot = SlotFor(def, i);
            float baseRight = slot.Right * spacing;
            float extraAft = bump * (1 + i), dip = -FormationCatalog.StackMetres * bump;
            float right = baseRight * sign * k;
            float w = TurnFrame.RollFollowWeight(TurnFrame.Reach(baseRight * k, slot.Aft * spacing,
                slot.Up * FormationCatalog.StackMetres), slot.RollFollow);
            float bankRate = FrameBank(i, right, leader.BankDeg, dt);

            float aftM = (slot.Aft + extraAft) * spacing, upM = slot.Up * FormationCatalog.StackMetres + dip;
            float delay = TurnFrame.PathDelay(aftM, speed, out float rigidAft);
            float rigidRate = TurnFrame.RigidAftRate(aftM, speed, along);
            LeaderEstimate at;
            if (history != null && delay >= HistoryBlendFull)
                at = history.At(delay);
            else
            {
                at = delay == 0f ? leader : TurnFrame.Delayed(leader, delay);
                if (history != null && delay > HistoryBlendStart)
                    at = LeaderHistory.Blend(at, history.At(delay), Scalar.SmoothStep(HistoryBlendStart, HistoryBlendFull, delay));
            }
            RefState r = TurnFrame.Evaluate(at, frameBank[i], bankRate, right, 0f, upM, w, rigidAft, rigidRate);

            if (StackNow != 0f || stackRate != 0f)
                r = new RefState(r.Pos + Vec3.Up * StackNow, r.Vel + Vec3.Up * stackRate, r.Acc);
            if ((def.Modifiers & FormationModifiers.TerrainFlatten) != 0 && !float.IsNaN(floorY))
                r = Flatten(r, floorY + clearance);
            output[i] = new SlotTarget
            {
                Ref = r,
                Lateral = right,
                RollFollow = w,
                FrameBankDeg = frameBank[i],
                Element = def.Element.Length == 0 ? 0 : def.Element[System.Math.Min(i, def.Element.Length - 1)],
                Crossing = crossing,
            };
        }
    }

    public static SlotDef SlotFor(FormationDefinition def, int i)
    {
        int n = def.Slots.Length;
        if (i < n) return def.Slots[i];
        SlotDef last = def.Slots[n - 1];
        int extra = i - n + 1;
        return new SlotDef(last.Right, last.Aft + extra, last.Up - extra, last.RollFollow);
    }

    private float FrameBank(int i, float right, float leaderBank, float dt)
    {
        if (!framePrimed[i])
        {
            frameBank[i] = leaderBank;
            framePrimed[i] = true;
            return 0f;
        }
        if (dt <= 0f) return 0f;
        float rate = RollSwingMax / System.Math.Max(1f, System.Math.Abs(right)) * Scalar.Rad2Deg;
        float previous = frameBank[i];
        frameBank[i] = ConstraintChain.SlewBank(previous, leaderBank, rate * dt);
        return Scalar.Wrap180(frameBank[i] - previous) / dt;
    }

    private static float CompressTarget(float right, in LeaderEstimate leader, MemberCapability cap)
    {
        float lateral = System.Math.Abs(right), omega = leader.TurnRate;
        if (System.Math.Abs(omega) <= 1e-3f || lateral <= 1f) return 1f;
        float speed = leader.Vel.Horizontal.Length;
        float arc = speed - omega * right;
        float allowed = lateral;
        if (arc > cap.MaxSpeed - SpeedMargin)
            allowed = System.Math.Max(0f, cap.MaxSpeed - SpeedMargin - speed) / System.Math.Abs(omega);
        else if (arc < cap.MinSpeed + SpeedMargin)
            allowed = System.Math.Max(0f, speed - cap.MinSpeed - SpeedMargin) / System.Math.Abs(omega);
        return Scalar.Clamp(allowed / lateral, FormationCatalog.CompressMin, 1f);
    }

    private float EaseCompress(float target, float dt)
    {
        if (dt > 0f)
        {
            float accel = CompressOmega * CompressOmega * (target - compress) - 2f * CompressOmega * compressRate;
            compressRate += accel * dt;
            compress = Scalar.Clamp(compress + compressRate * dt, FormationCatalog.CompressMin, 1f);
        }
        return compress;
    }

    private void TrackTurn(float turnRate, float dt)
    {
        if (System.Math.Abs(turnRate) < LevelTurnRate)
        {
            levelTime += dt;
            if (levelTime >= RearmLevelSeconds) turnAccum = 0f;
            return;
        }
        levelTime = 0f;
        int dir = System.Math.Sign(turnRate);
        if (dir != turnDir) { turnDir = dir; turnAccum = 0f; }
        turnAccum += System.Math.Abs(turnRate) * dt * Scalar.Rad2Deg;
    }

    private float Crossover(FormationDefinition def, float spacing, int count, float dt, out float bump)
    {
        bump = 0f;
        if ((def.Modifiers & FormationModifiers.Crossover) == 0) return mirror;
        if (crossTime < 0f && turnDir != 0 && turnAccum > CrossoverTriggerDeg && WideSide(def, spacing, count) == turnDir)
            crossTime = 0f;
        if (crossTime < 0f) return mirror;

        crossTime += dt;
        float x = System.Math.Min(1f, crossTime / CrossoverSeconds);
        if (x >= 1f)
        {
            mirror = -mirror;
            crossTime = -1f;
            return mirror;
        }
        bump = (float)System.Math.Sin(System.Math.PI * x);
        return mirror * (float)System.Math.Cos(System.Math.PI * x);
    }

    private int WideSide(FormationDefinition def, float spacing, int count)
    {
        float weight = 0f;
        for (int i = 0; i < count; i++)
        {
            float right = SlotFor(def, i).Right * spacing * mirror;
            if (System.Math.Abs(right) >= TurnFrame.RollFollowFar) weight += right;
        }
        return System.Math.Sign(weight);
    }

    private static RefState Flatten(in RefState r, float minY)
    {
        if (r.Pos.Y >= minY) return r;
        return new RefState(new Vec3(r.Pos.X, minY, r.Pos.Z),
            new Vec3(r.Vel.X, System.Math.Max(0f, r.Vel.Y), r.Vel.Z),
            new Vec3(r.Acc.X, System.Math.Max(0f, r.Acc.Y), r.Acc.Z));
    }
}

internal struct WingMemberInput
{
    public AircraftState State;
    public MemberCapability Capability;
    public float Radius;
    public float NearFloorY;
    public bool HasNearFloor;
    public float OwnFloorY;
    public bool HasOwnFloor;
    public FormationRole Role;
    public int Id;
    public bool MissingSample;
    public int Rank;
    public bool Grounded;
    public bool Away;
    public bool Servicing;
}

internal sealed class WingFrame
{
    public int Revision;
    public LeaderEstimate Leader;
    public bool LeaderLost;
    public FormationDefinition Definition;
    public float Spacing, FloorY = float.NaN, Clearance;
    public float Stack;
    public int Count;
    public readonly SlotTarget[] Slots = new SlotTarget[FormationCatalog.MaxSlots];
    public readonly Vec3[] Bias = new Vec3[FormationCatalog.MaxSlots];
    public readonly bool[] Emergency = new bool[FormationCatalog.MaxSlots];
    public readonly bool[] Established = new bool[FormationCatalog.MaxSlots];
    public readonly bool[] StaggerClear = new bool[FormationCatalog.MaxSlots];
    public readonly float[] NearFloorY = new float[FormationCatalog.MaxSlots];
    public readonly bool[] HasNearFloor = new bool[FormationCatalog.MaxSlots];
    public readonly float[] OwnFloorY = new float[FormationCatalog.MaxSlots];
    public readonly bool[] HasOwnFloor = new bool[FormationCatalog.MaxSlots];
    public readonly RefState[] TrailRef = new RefState[FormationCatalog.MaxSlots];
    public readonly bool[] TrailValid = new bool[FormationCatalog.MaxSlots];
}

/// <summary>
/// Runs one formation for a leader and its wingmen each step: slots, trail positions, collision pushes, and who is
/// established on station or may move in; restarts when the leader is lost.
/// </summary>
internal sealed class FormationWing
{
    public static float OwnFloorMetres = 3000f;
    public static float EstablishedFraction = 0.3f, EstablishedSeconds = 2f;
    public static float TrailBelow = 150f, TrailStagger = 0.5f, TrailGapSpacings = 2f;
    private const int N = FormationCatalog.MaxSlots;

    public static float FloorFor(WingFrame frame, int slot, float slotDistance) =>
        frame.HasOwnFloor[slot] && slotDistance > OwnFloorMetres ? frame.OwnFloorY[slot] : frame.FloorY;

    public readonly LeaderEstimator Estimator = new LeaderEstimator();
    public readonly SlotSolver Solver = new SlotSolver();
    public readonly LeaderHistory History = new LeaderHistory();
    public readonly AnchorTrail Route = new AnchorTrail();
    public readonly CollisionBias Collision = new CollisionBias(1 + 2 * N);
    public readonly WingFrame Frame = new WingFrame();

    private struct Station
    {
        public int MemberId;
        public Persistence Established;
        public bool FollowingTrail;
        public float DistanceAlongTrail;
    }

    private readonly Station[] stations = new Station[N];
    private readonly MemberCapability[] caps = new MemberCapability[N];
    private readonly CollisionBody[] bodies = new CollisionBody[1 + 2 * N];

    public FormationWing(FormationDefinition definition, float spacing)
    {
        Frame.LeaderLost = true;
        SetFormation(definition, spacing);
    }

    public void ResetLeader()
    {
        Frame.LeaderLost = true;
        Estimator.Reset();
        Frame.Leader = Estimator.Estimate;
        ClearPath();
    }

    private void ClearPath()
    {
        Frame.Revision++;
        History.Clear();
        Route.Clear();
        Solver.ResetShape();
        for (int i = 0; i < Frame.Count; i++) ResetStation(i);
    }

    public void SetFormation(FormationDefinition definition, float spacing)
    {
        float clamped = definition.ClampSpacing(spacing);
        bool newShape = !ReferenceEquals(Frame.Definition, definition);
        if (!newShape && Frame.Spacing == clamped) return;
        if (newShape) Solver.ResetShape();
        Frame.Revision++;
        Frame.Definition = definition;
        Frame.Spacing = clamped;
        for (int i = 0; i < Frame.Count; i++) ResetStation(i);
    }

    private void ResetStation(int slot)
    {
        stations[slot].Established = default;
        stations[slot].FollowingTrail = false;
        Solver.ResetSlot(slot);
        Collision.ResetBody(slot + 1);
        Frame.Established[slot] = false;
        Frame.TrailValid[slot] = false;
        Frame.StaggerClear[slot] = false;
        Frame.Emergency[slot] = false;
        Frame.Bias[slot] = Vec3.Zero;
    }

    public WingFrame Update(in AnchorSample leader, bool separateBody, in AnchorSample body, WingMemberInput[] members,
        int count, CollisionBody[] others, int otherCount, float floorY, float clearance, float leaderRadius, float dt)
    {
        dt = System.Math.Max(0f, dt);
        count = System.Math.Clamp(count, 0, System.Math.Min(N, members != null ? members.Length : 0));
        Frame.FloorY = floorY;
        Frame.Clearance = clearance;
        bool hadLeader = !Frame.LeaderLost;
        if (leader.Present != hadLeader)
        {
            ClearPath();
            if (leader.Present) Estimator.Reset();
        }
        Frame.Leader = Estimator.Update(leader, dt);
        Frame.LeaderLost = !leader.Present;
        if (leader.Present)
        {
            History.Push(Frame.Leader, dt);
            Route.Push(leader.Pos);
        }

        var physicalLeader = separateBody ? body : leader;
        bodies[0] = new CollisionBody
        {
            Pos = physicalLeader.Pos, Vel = physicalLeader.Vel, Radius = leaderRadius, Ignored = !physicalLeader.Present,
        };
        for (int i = count; i < Frame.Count; i++) ResetStation(i);
        for (int i = 0; i < count; i++)
        {
            ref readonly WingMemberInput member = ref members[i];
            if (i >= Frame.Count || stations[i].MemberId != member.Id)
            {
                ResetStation(i);
                stations[i].MemberId = member.Id;
            }
            caps[i] = member.Capability;
            Frame.NearFloorY[i] = member.NearFloorY;
            Frame.HasNearFloor[i] = member.HasNearFloor;
            Frame.OwnFloorY[i] = member.OwnFloorY;
            Frame.HasOwnFloor[i] = member.HasOwnFloor;
            bodies[i + 1] = new CollisionBody
            {
                Pos = member.State.Pos, Vel = member.State.Vel, Radius = member.Radius,
                Rank = member.Rank == 0 ? i + 1 : member.Rank, Ignored = member.Grounded || member.MissingSample,
                SkipsLead = member.Servicing,
            };
        }
        Frame.Count = count;
        if (count == 0) return Frame;

        Solver.Solve(Frame.Definition, Frame.Spacing, Frame.Leader, caps, count, floorY, clearance, dt, Frame.Slots,
            leader.Present ? History : null);
        Frame.Stack = Solver.StackNow;
        int extra = System.Math.Clamp(otherCount, 0, System.Math.Min(N, others != null ? others.Length : 0));
        if (extra > 0) Array.Copy(others, 0, bodies, count + 1, extra);
        Collision.Update(bodies, count + 1 + extra, Frame.Spacing, dt);

        float tolerance = EstablishedFraction * Frame.Spacing;
        float trailLimit = Route.Head - TrailGapSpacings * Frame.Spacing;
        for (int i = 0; i < count; i++)
        {
            ref readonly WingMemberInput member = ref members[i];
            ref Station station = ref stations[i];
            if (member.MissingSample)
            {
                Frame.Bias[i] = Vec3.Zero;
                Frame.Emergency[i] = Frame.TrailValid[i] = false;
                if (station.FollowingTrail)
                    trailLimit = System.Math.Min(trailLimit, station.DistanceAlongTrail - Frame.Spacing);
                continue;
            }
            bool following = leader.Present && !member.Grounded && !member.Away;
            bool onStation = following && member.Role == FormationRole.Slot &&
                (Frame.Slots[i].Ref.Pos - member.State.Pos).SqrLength < tolerance * tolerance;
            Frame.Established[i] = station.Established.Update(onStation, EstablishedSeconds, dt);
            Frame.StaggerClear[i] = i == 0 || Frame.Established[i - 1] || members[i - 1].Role != FormationRole.Slot ||
                members[i - 1].Grounded || members[i - 1].Away || Side(Frame.Slots[i].Lateral) != Side(Frame.Slots[i - 1].Lateral);
            Frame.Bias[i] = Collision.Bias[i + 1];
            Frame.Emergency[i] = Collision.Emergency[i + 1];
            Frame.TrailValid[i] = false;
            if (following && member.Role == FormationRole.Trail && trailLimit >= Route.Start)
            {
                UpdateTrail(member, ref station, i, trailLimit, dt);
                trailLimit = station.DistanceAlongTrail - Frame.Spacing;
            }
            else station.FollowingTrail = false;
        }
        return Frame;
    }

    private void UpdateTrail(in WingMemberInput member, ref Station station, int slot, float limit, float dt)
    {
        float previous = station.FollowingTrail && station.DistanceAlongTrail >= Route.Start
            ? station.DistanceAlongTrail : Route.Nearest(member.State.Pos);
        previous = System.Math.Min(previous, limit);
        float distance = System.Math.Min(previous + System.Math.Max(0f, member.Capability.MaxSpeed) * dt, limit);
        station.DistanceAlongTrail = distance;
        station.FollowingTrail = true;

        Vec3 position = Route.PointAt(distance, out Vec3 direction);
        float side = (member.Id & 1) == 0 ? 1f : -1f;
        position += Vec3.Cross(Vec3.Up, direction) * (side * TrailStagger * Frame.Spacing);
        float height = Frame.Leader.Pos.Y - TrailBelow;
        if (!float.IsNaN(Frame.FloorY)) height = System.Math.Max(height, Frame.FloorY + Frame.Clearance);
        float speed = dt > 0f ? (distance - previous) / dt : 0f;
        Frame.TrailRef[slot] = new RefState(new Vec3(position.X, height, position.Z), direction * speed, Vec3.Zero);
        Frame.TrailValid[slot] = true;
    }

    private static int Side(float lateral) => lateral > 1f ? 1 : lateral < -1f ? -1 : 0;
}
