using System;
using System.Globalization;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain;

internal enum BehaviourId : byte { Rejoin, StationKeep, HoldOverhead, Trail, Defend, React }

internal enum WingEventKind : byte
{
    BehaviourChanged, FallingBehind, FallingBehindCleared, GcasActivated, CollisionEmergency, AnchorLost, Converted,
    GroundSpawned, Taxiing, HoldingShort, LiningUp, Rolling, Airborne, Rerouted, Relocated, DepartureAborted, Parked, PulledAside,
    Landed, LandingFailed, Serviced, Reserved, Bingo,
    TaskStarted, TaskCompleted, TaskCancelled, TaskFailed, WaypointReached,
    Engaged, Disengaged, Joker,
    MemberLost, Damaged, TargetDestroyed, Winchester,
}

internal enum TransitionReason : byte
{
    None, Captured, LostSlot, LeaderSlow, LeaderNotFlying, LeaderLost, LeaderRecovered, Commanded, LeaderFast, FollowOn,
    NoWing, NoTarget, Fuel, Leash, Winchester, Outnumbered, MissileInbound, MissileClear,
    Plan, Rule, Killed, Ejected, Released, Gone,
    ManeuverDone
}

internal struct WingEvent
{
    public float Time;
    public int Member;
    public WingEventKind Kind;
    public BehaviourId From, To;
    public TransitionReason Reason;
    public TaskKind Task;
    public byte Element;
    public uint Id;
}

internal sealed class WingEventRing
{
    public const int Capacity = 256;
    private readonly WingEvent[] items = new WingEvent[Capacity];
    private int next;

    public int Count { get; private set; }
    public long Total { get; private set; }

    public WingEvent this[int index] => items[(next - Count + index + Capacity) % Capacity];

    public const int MaxSeats = 32;
    private readonly uint[] seats = new uint[MaxSeats];

    public void Seat(int seat, uint id)
    {
        if (seat >= 0 && seat < MaxSeats) seats[seat] = id;
    }

    public void Push(in WingEvent e)
    {
        items[next] = e;
        if (e.Id == 0u && e.Member >= 0 && e.Member < MaxSeats) items[next].Id = seats[e.Member];
        next = (next + 1) % Capacity;
        if (Count < Capacity) Count++;
        Total++;
    }

    public int CountOf(WingEventKind kind, int member = -1)
    {
        int n = 0;
        for (int i = 0; i < Count; i++)
        {
            WingEvent e = this[i];
            if (e.Kind == kind && (member < 0 || e.Member == member)) n++;
        }
        return n;
    }
}

internal static class WingTuning
{
    public const float ReachSlotMetres = 6000f;
    public const float ReachLongMetres = 12000f;
    public const int XpPerKill = 25;
    public const int XpPerSortie = 40;
    public const int XpPerRank = 120;
}

internal static class SkywellRendezvous
{
    public static Vec3 Depart(Vec3 tanker, Vec3 receiver, Vec3 track, Vec3 slot, float lane)
    {
        Vec3 right = Vec3.Cross(Vec3.Up, track);
        float side = Vec3.Dot(slot - receiver, right);
        float ahead = Vec3.Dot(tanker - receiver, track);
        float clearance = Math.Abs(lane);
        if (Math.Abs(side) > 1f) lane = side > 0f ? clearance : -clearance;
        // Ease out at the lead's speed. Cross back behind it only after opening a full lane.
        float clear = Scalar.SmoothStep(0.55f * clearance, 0.9f * clearance, Math.Abs(Vec3.Dot(tanker - receiver, right)));
        float astern = Scalar.SmoothStep(0f, clearance, -ahead);
        Vec3 outboard = receiver + right * lane + Vec3.Up * 20f;
        float along = ahead + (-clearance - ahead) * clear;
        Vec3 pass = outboard + track * along;
        return pass + (slot - pass) * astern;
    }

    // Work in the receiver's horizontal track frame. ServiceOffset points from the
    // tanker to the receiver, so invert it to find the tanker's actual station.
    public static Vec3 Station(Vec3 tanker, Vec3 receiver, Vec3 track, Vec3 serviceOffset, float passLane)
    {
        Vec3 right = Vec3.Cross(Vec3.Up, track);
        float ahead = Vec3.Dot(tanker - receiver, track);
        float forward = -serviceOffset.Z;
        float merge = Scalar.SmoothStep(forward * 0.6f, forward * 0.9f, ahead);
        // A tanker in trail must open lateral separation before it accelerates past the lead.
        if (ahead < 0f && Math.Abs(Vec3.Dot(tanker - receiver, right)) < Math.Abs(passLane) * 0.7f)
            forward = Math.Min(ahead, -Math.Abs(passLane));
        return receiver + track * forward - Vec3.Up * serviceOffset.Y +
            right * (passLane * (1f - merge) - serviceOffset.X);
    }
}

internal static class MemberLoss
{
    public static TransitionReason Of(bool released, bool home, bool disabled, bool dead, bool ejected) =>
        released || home ? TransitionReason.Released
        : ejected ? TransitionReason.Ejected
        : dead || disabled ? TransitionReason.Killed
        : TransitionReason.Gone;

    public static bool IsLoss(TransitionReason r) =>
        r == TransitionReason.Killed || r == TransitionReason.Ejected || r == TransitionReason.Gone;
}

internal sealed class BingoMonitor
{
    public static float RateTau = 60f, ReserveFraction = 0.1f, ClearMargin = 0.05f, MinSpeed = 50f, JokerMargin = 0.15f;

    private float lastFuel = float.NaN, rate = float.NaN, need;

    public bool Bingo { get; private set; }
    public bool Joker { get; private set; }
    public bool JokerNow { get; private set; }

    public float SecondsToBingo => float.IsNaN(rate) || rate <= 0f ? float.PositiveInfinity : (lastFuel - need) / rate;

    public bool Update(float fuel, float distanceToField, float cruiseSpeed, float dt, bool afterburner = false)
    {
        JokerNow = false;
        if (!float.IsNaN(lastFuel) && dt > 0f && !afterburner)
        {
            float instant = Math.Max(0f, (lastFuel - fuel) / dt);
            rate = float.IsNaN(rate) ? instant : rate + (instant - rate) * Math.Min(1f, dt / RateTau);
        }
        lastFuel = fuel;
        if (float.IsNaN(rate) || rate <= 0f) return false;
        float needed = rate * distanceToField / Math.Max(cruiseSpeed, MinSpeed) + ReserveFraction;
        need = needed;
        if (Joker && fuel > needed + JokerMargin + ClearMargin) Joker = false;
        if (!Joker && fuel < needed + JokerMargin)
        {
            Joker = true;
            JokerNow = fuel >= needed;
        }
        if (Bingo && fuel > needed + ClearMargin) Bingo = false;
        if (Bingo || fuel >= needed) return false;
        Bingo = true;
        return true;
    }
}

internal enum Role : byte { Slot, HighCover, Trail }
internal enum RoleReason : byte { None, AnchorSlow, AnchorFast, AnchorRecovered }

internal struct RoleInput
{
    public float AnchorSpeed, MinSpeed, TopSpeed;
}

internal sealed class RolePolicy
{
    internal const float RecoverFactor = 1.3f;
    internal const float ConfirmSeconds = 0.8f;

    public Role Current { get; private set; } = Role.Slot;
    private Role candidate;
    private float seconds;

    public void Reset()
    {
        Current = candidate = Role.Slot;
        seconds = 0f;
    }

    public bool Tick(in RoleInput input, float dt, out RoleReason reason)
    {
        Role next = FeasibleRole(input);
        reason = RoleReason.None;
        if (next == Current || next != candidate) seconds = 0f;
        candidate = next;
        if (next == Current) return false;
        seconds += Math.Max(0f, dt);
        if (seconds + 1e-6f < ConfirmSeconds) return false;

        Current = next;
        seconds = 0f;
        reason = next == Role.HighCover ? RoleReason.AnchorSlow
            : next == Role.Trail ? RoleReason.AnchorFast : RoleReason.AnchorRecovered;
        return true;
    }

    private Role FeasibleRole(in RoleInput input)
    {
        float lower = input.MinSpeed * (Current == Role.HighCover ? RecoverFactor : 1.15f);
        float upper = input.TopSpeed * (Current == Role.Trail ? 0.85f : 1f);
        if (input.MinSpeed > 0f && input.AnchorSpeed < lower) return Role.HighCover;
        if (input.TopSpeed > 0f && input.AnchorSpeed > upper) return Role.Trail;
        return Role.Slot;
    }
}

internal struct MindInput
{
    public float Sigma, SlotError, Spacing;
    public Role Role;
    public bool LeaderFlying, LeaderLost;
}

/// <summary>
/// Decides when a wingman changes between rejoin, station keeping, trail and overhead hold, with short confirmation delays
/// so that the state does not flicker.
/// </summary>
internal sealed class PilotMind
{
    internal const float CaptureSeconds = 0.6f;
    internal const float LostSlotSeconds = 0.35f;
    internal const float RecoverLeaderSeconds = 0.4f;

    public BehaviourId Current { get; private set; } = BehaviourId.Rejoin;
    private BehaviourId candidate = BehaviourId.Rejoin;
    private float confirmedFor;

    public bool Tick(in MindInput input, float dt, out BehaviourId from, out TransitionReason reason)
    {
        from = Current;
        reason = TransitionReason.None;
        if (Current == BehaviourId.Defend || Current == BehaviourId.React) return false;

        BehaviourId next = Choose(input, out TransitionReason cause, out float delay);
        if (candidate != next || next == Current) confirmedFor = 0f;
        candidate = next;
        if (next == Current) return false;

        confirmedFor += Math.Max(0f, dt);
        if (confirmedFor + 1e-6f < delay) return false;
        reason = cause;
        return Force(next);
    }

    private BehaviourId Choose(in MindInput input, out TransitionReason cause, out float delay)
    {
        delay = 0f;
        if (input.LeaderLost || !input.LeaderFlying || input.Role == Role.HighCover)
        {
            cause = input.LeaderLost ? TransitionReason.LeaderLost
                : input.LeaderFlying ? TransitionReason.LeaderSlow : TransitionReason.LeaderNotFlying;
            return BehaviourId.HoldOverhead;
        }

        // Require a continuous airborne signal before leaving the hold. A single
        // airborne sample while the player is taxiing must not restart a rejoin.
        if (Current == BehaviourId.HoldOverhead) delay = RecoverLeaderSeconds;
        if (input.Role == Role.Trail)
        {
            cause = TransitionReason.LeaderFast;
            return BehaviourId.Trail;
        }
        if (Current == BehaviourId.HoldOverhead || Current == BehaviourId.Trail)
        {
            cause = TransitionReason.LeaderRecovered;
            return BehaviourId.Rejoin;
        }

        float spacing = Math.Max(1f, input.Spacing);
        if (Current == BehaviourId.StationKeep && input.SlotError > 2.5f * spacing)
        {
            cause = TransitionReason.LostSlot;
            delay = input.SlotError >= 5f * spacing ? 0f : LostSlotSeconds;
            return BehaviourId.Rejoin;
        }
        if (Current == BehaviourId.Rejoin && input.Sigma >= 0.95f && input.SlotError <= 0.45f * spacing)
        {
            cause = TransitionReason.Captured;
            delay = CaptureSeconds;
            return BehaviourId.StationKeep;
        }
        cause = TransitionReason.None;
        return Current;
    }

    public bool Force(BehaviourId next)
    {
        bool changed = Current != next;
        Current = candidate = next;
        confirmedFor = 0f;
        return changed;
    }
}

internal struct HoldOrbit
{
    public static float BaseHeight = 250f, SlotHeight = 50f, MinRadius = 400f, BankDeg = 20f, LeadDeg = 30f;

    public Vec3 Center;
    public float Radius, Angle, Speed;

    public static float RadiusFor(float speed) =>
        Math.Max(MinRadius, speed * speed / (Scalar.Pull * (float)Math.Tan(BankDeg * Scalar.Deg2Rad)));

    public void Begin(Vec3 center, float speed, Vec3 memberPos)
    {
        Center = center;
        Speed = speed;
        Radius = RadiusFor(speed);
        Vec3 d = memberPos - center;
        Angle = (float)Math.Atan2(d.X, d.Z) + LeadDeg * Scalar.Deg2Rad;
    }

    public RefState Step(Vec3 center, Vec3 centerVel, float dt)
    {
        Center = center;
        if (Radius > 1f) Angle += Speed / Radius * dt;
        float s = (float)Math.Sin(Angle), c = (float)Math.Cos(Angle);
        var radial = new Vec3(s, 0f, c);
        var tangent = new Vec3(c, 0f, -s);
        return new RefState(center + radial * Radius, tangent * Speed + centerVel.Horizontal,
            radial * (-Speed * Speed / Math.Max(1f, Radius)));
    }
}

internal enum ManeuverKind
{
    BreakLeft,
    BreakRight,
    SplitS,
    Immelmann,
    BarrelRoll,
    AileronRoll,
    Loop,
    WingWaggle,
    NotchThreat,
    MaskTerrain,
}

internal static class ManeuverCatalog
{
    public static float MinEntryAltitudeAgl(ManeuverKind kind)
    {
        switch (kind)
        {
            case ManeuverKind.SplitS: return 1400f;
            case ManeuverKind.Loop: return 900f;
            case ManeuverKind.BarrelRoll: return 500f;
            case ManeuverKind.Immelmann: return 400f;
            case ManeuverKind.AileronRoll: return 350f;
            case ManeuverKind.BreakLeft:
            case ManeuverKind.BreakRight: return 120f;
            case ManeuverKind.NotchThreat: return 80f;
            case ManeuverKind.WingWaggle: return 60f;
            case ManeuverKind.MaskTerrain: return 40f;
            default: return 400f;
        }
    }

    public static float MinEntrySpeedFraction(ManeuverKind kind)
    {
        switch (kind)
        {
            case ManeuverKind.Loop:
            case ManeuverKind.Immelmann: return 0.55f;
            case ManeuverKind.SplitS:
            case ManeuverKind.BarrelRoll: return 0.40f;
            case ManeuverKind.AileronRoll: return 0.30f;
            default: return 0.20f;
        }
    }
}

internal enum ReactionKind : byte { BreakLeft, BreakRight, PullUp, Split, Beam }

internal struct ReactionOrder
{
    public ReactionKind Kind;
    public int Side;
    public bool HasThreat;
    public Vec3 Threat;
}

/// <summary>
/// Flies the REACT orders BRK L, BRK R, PULL UP, SPLIT and BEAM: refuses when too low or too slow, and gives the heading
/// and height to fly until done.
/// </summary>
internal sealed class ReactionManeuver
{
    public static float BreakSeconds = 8f, SplitSeconds = 8f, PullUpSeconds = 10f, BeamSeconds = 20f, MaxSeconds = 120f;
    public static float MinDwell = 4f;
    public static float PullUpHeight = 500f, PullUpDone = 50f, SplitAngleDeg = 60f;
    public static float Aggression = 1f;

    private Vec3 goal;
    private float goalY, duration;

    public bool Active { get; private set; }
    public ReactionKind Kind { get; private set; }
    public float Elapsed { get; private set; }

    public static string Refusal(ReactionKind kind, in AircraftState s, float agl, AirframeProfile p, bool hasThreat)
    {
        if (kind == ReactionKind.Beam && !hasThreat) return "no threat to beam";
        float gate = kind == ReactionKind.PullUp ? 0f
            : ManeuverCatalog.MinEntryAltitudeAgl(kind == ReactionKind.Beam ? ManeuverKind.NotchThreat : ManeuverKind.BreakLeft);
        if (agl < gate) return "too low (below " + ((int)gate).ToString(CultureInfo.InvariantCulture) + " m)";
        if (s.Tas < ManeuverCatalog.MinEntrySpeedFraction(ManeuverKind.BreakLeft) * p.MaxSpeed ||
            s.Eas < ConstraintChain.SpeedProtectFactor * p.MinimumSpeed(1f)) return "too slow";
        return null;
    }

    public void Begin(in ReactionOrder o, in AircraftState s)
    {
        Vec3 h = s.Vel.Horizontal;
        if (h.SqrLength < 1f) h = s.Fwd.Horizontal;
        h = h.SqrLength > 1e-6f ? h.Normalized : Vec3.Forward;
        Vec3 right = Vec3.Cross(Vec3.Up, h);
        goalY = s.Pos.Y;
        switch (o.Kind)
        {
            case ReactionKind.BreakLeft:
                goal = -right;
                duration = BreakSeconds;
                break;
            case ReactionKind.BreakRight:
                goal = right;
                duration = BreakSeconds;
                break;
            case ReactionKind.Split:
            {
                double a = SplitAngleDeg * Math.PI / 180.0;
                goal = (h * (float)Math.Cos(a) + right * ((o.Side >= 0 ? 1f : -1f) * (float)Math.Sin(a))).Normalized;
                duration = SplitSeconds;
                break;
            }
            case ReactionKind.PullUp:
                goal = h;
                goalY = s.Pos.Y + PullUpHeight;
                duration = PullUpSeconds;
                break;
            default:
            {
                Vec3 source = s.Pos - o.Threat;
                (float x, float z, int _) = RadarDefenceGeometry.Notch(source.X, source.Z, h.X, h.Z, 0f, 0f, false, 0);
                goal = new Vec3(x, 0f, z);
                goal = goal.SqrLength > 1e-6f ? goal.Normalized : h;
                duration = BeamSeconds;
                break;
            }
        }
        duration = Math.Min(duration, MaxSeconds);
        Kind = o.Kind;
        Elapsed = 0f;
        Active = true;
    }

    public RefState Step(in AircraftState s, in RefState home, float dt, out bool done)
    {
        Elapsed += dt;
        float speed = Math.Max(home.Vel.Length, s.Vel.Length);
        done = !Active || Elapsed >= duration || (Kind == ReactionKind.PullUp && s.Pos.Y >= goalY - PullUpDone);
        return new RefState(new Vec3(s.Pos.X, goalY, s.Pos.Z), goal * speed, Vec3.Zero);
    }

    public void End() => Active = false;

    public static string Label(ReactionKind k)
    {
        switch (k)
        {
            case ReactionKind.BreakLeft: return "BRK L";
            case ReactionKind.BreakRight: return "BRK R";
            case ReactionKind.PullUp: return "PULL UP";
            case ReactionKind.Split: return "SPLIT";
            default: return "BEAM";
        }
    }

    public static string Words(ReactionKind k)
    {
        switch (k)
        {
            case ReactionKind.BreakLeft: return "breaking left";
            case ReactionKind.BreakRight: return "breaking right";
            case ReactionKind.PullUp: return "pulling up";
            case ReactionKind.Split: return "splitting";
            default: return "beaming";
        }
    }

    public static int SplitSide(Vec3 pos, Vec3 centroid, bool haveCentroid, Vec3 leaderPos, Vec3 leaderTrack, int seat)
    {
        Vec3 t = leaderTrack.Horizontal;
        t = t.SqrLength > 1e-6f ? t.Normalized : Vec3.Forward;
        Vec3 right = Vec3.Cross(Vec3.Up, t);
        if (haveCentroid)
        {
            float d = Vec3.Dot(pos - centroid, right);
            if (Math.Abs(d) > 1f) return d > 0f ? 1 : -1;
        }
        float l = Vec3.Dot(pos - leaderPos, right);
        if (Math.Abs(l) > 1f) return l > 0f ? 1 : -1;
        return seat % 2 == 0 ? 1 : -1;
    }
}

internal static class StanceDoctrine
{
    public static byte[] Axes(WingDoctrine d)
    {
        var a = new byte[Stance.AxisCount];
        FillAxes(d, a);
        return a;
    }

    public static void FillAxes(WingDoctrine d, byte[] into)
    {
        if (into == null || into.Length < Stance.AxisCount) return;
        for (int i = 0; i < Stance.AxisCount; i++) into[i] = d.Get((DoctrineAxis)i);
    }

    public static WingDoctrine ToDoctrine(byte[] axes)
    {
        WingDoctrine d = WingDoctrine.Reserve;
        if (axes == null || axes.Length < Stance.AxisCount) return d;
        for (int i = 0; i < Stance.AxisCount; i++) d = d.With((DoctrineAxis)i, axes[i]);
        return d;
    }

    public static Stance[] BuiltIns => new[]
    {
        new Stance { Id = "reserve", Name = "RESERVE", Axes = Axes(WingDoctrine.Reserve), BuiltIn = true },
        new Stance { Id = "escort", Name = "ESCORT", Axes = Axes(WingDoctrine.Escort), BuiltIn = true },
        new Stance { Id = "sweep", Name = "SWEEP", Axes = Axes(WingDoctrine.Sweep), BuiltIn = true },
        new Stance
        {
            Id = "intercept", Name = "INTERCEPT", BuiltIn = true,
            Axes = Axes(new WingDoctrine(MissileGuard.Self, MissileResponse.Press, FormationInterval.Standard, true,
                TargetPolicy.Air, EngagementReach.Long, WeaponsPolicy.Missiles, RadarPolicy.On)),
        },
        new Stance
        {
            Id = "strike", Name = "STRIKE", BuiltIn = true, Winchester = (sbyte)WinchesterAction.Rtb,
            Axes = Axes(new WingDoctrine(MissileGuard.Self, MissileResponse.Break, FormationInterval.Open, true,
                TargetPolicy.Ground, EngagementReach.Long, WeaponsPolicy.Auto, RadarPolicy.Silent)),
        },
        new Stance
        {
            Id = "silent", Name = "SILENT", BuiltIn = true,
            Axes = Axes(new WingDoctrine(MissileGuard.Off, MissileResponse.Break, FormationInterval.Close, false,
                TargetPolicy.Hold, EngagementReach.Slot, WeaponsPolicy.Auto, RadarPolicy.Off)),
        },
    };
}
