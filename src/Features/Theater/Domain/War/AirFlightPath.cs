using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>Where a flight goes: straight to a point, or round it when it has a radius.</summary>
internal struct FlightOrder
{
    public Vec3 Point;
    public float RadiusM, AltitudeM, PaceMps;
}

/// <summary>A circle on the map an aircraft should stay out of.</summary>
internal readonly struct DangerCircle
{
    public readonly float X, Z, Radius;

    public DangerCircle(float x, float z, float radius)
    {
        X = x;
        Z = z;
        Radius = radius;
    }

    public bool Holds(Vec3 p) => Scalar.Distance2DSquared(p.X, p.Z, X, Z) <= Radius * Radius;
}

/// <summary>
/// The point a flight forms on. It is nobody's aircraft, so the formation holds together whoever is fighting, shot
/// down or late: it turns and climbs gently, keeps a pace everyone can hold and waits for those who fall back.
/// </summary>
internal sealed class FlightPath
{
    public const float JetBankDeg = 30f, HeloBankDeg = 15f;
    private const float TurnGain = 0.3f, RollInSeconds = 2f, SpeedChange = 3f;
    private const float ClimbSeconds = 6f, ClimbChange = 3f, HeloClimb = 6f;
    private const float WaitMetres = 1500f, WaitShare = 0.7f;
    private const float OutsideStep = 1000f;

    private float turnDps, climb;

    public Vec3 Pos { get; private set; }
    public float HeadingDeg { get; private set; }
    public float Speed { get; private set; }
    public float BankDeg { get; private set; }
    public Vec3 Vel => Vec3.FromHeading(HeadingDeg, Speed) + Vec3.Up * climb;

    public void Start(Vec3 pos, Vec3 vel, Vec3 nose)
    {
        Pos = pos;
        Vec3 along = vel.Horizontal;
        Speed = along.Length;
        HeadingDeg = Vec3.HeadingDeg(Speed > 5f ? along : nose);
        turnDps = climb = BankDeg = 0f;
    }

    /// <param name="floorY">The highest ground ahead; NaN when nobody has looked yet.</param>
    /// <param name="minSpeed">The slowest member's safe speed; 0 for helicopters.</param>
    /// <param name="lagMetres">How far the last member is behind its place.</param>
    public void Step(in FlightOrder order, float floorY, float minSpeed, float lagMetres, bool rotary, float dt)
    {
        float bank = (float)System.Math.Tan((rotary ? HeloBankDeg : JetBankDeg) * Scalar.Deg2Rad) * Scalar.G;
        float pace = order.PaceMps * Scalar.Lerp(1f, WaitShare, Scalar.Clamp01(lagMetres / WaitMetres));
        float radius = order.RadiusM;
        if (radius > 0f)
        {
            // A wider ring for those who cannot fly slowly, and slow enough to stay on it.
            radius = System.Math.Max(radius, minSpeed * minSpeed / (0.81f * bank));
            if ((Pos - order.Point).Horizontal.Length < 2.5f * radius) pace = System.Math.Min(pace, 0.9f * (float)System.Math.Sqrt(bank * radius));
        }

        float rise = float.IsNaN(floorY) ? 0f : floorY + order.AltitudeM - Pos.Y;
        if (rotary) pace *= Scalar.Clamp(1.3f - rise / 100f, 0.3f, 1f);   // a helicopter cannot climb a ridge at full speed
        pace = System.Math.Max(pace, minSpeed);
        Speed += Scalar.Clamp(pace - Speed, -SpeedChange * dt, SpeedChange * dt);

        float most = bank / System.Math.Max(Speed, 10f) * Scalar.Rad2Deg;
        float want = Scalar.Clamp(Scalar.Wrap180(Course(order.Point, radius) - HeadingDeg) * TurnGain, -most, most);
        turnDps += Scalar.Clamp(want - turnDps, -most / RollInSeconds * dt, most / RollInSeconds * dt);
        HeadingDeg = Scalar.Wrap360(HeadingDeg + turnDps * dt);
        BankDeg = (float)System.Math.Atan(turnDps * Scalar.Deg2Rad * Speed / Scalar.G) * Scalar.Rad2Deg;

        float up = rotary ? HeloClimb : Scalar.Clamp(0.08f * Speed, 8f, 25f), down = rotary ? HeloClimb : 1.6f * up;
        climb += Scalar.Clamp(Scalar.Clamp(rise / ClimbSeconds, -down, up) - climb, -ClimbChange * dt, ClimbChange * dt);
        Pos += Vel * dt;
    }

    private float Course(Vec3 point, float radius)
    {
        Vec3 from = (Pos - point).Horizontal;
        float bearing = Vec3.HeadingDeg(from);
        if (radius <= 0f) return bearing + 180f;
        // Clockwise round the point: turned inwards when outside the ring, outwards when inside it.
        return bearing + 90f + (float)System.Math.Atan(2f * (from.Length - radius) / radius) * Scalar.Rad2Deg;
    }

    /// <summary>
    /// The next point on the way to <paramref name="to"/> that keeps out of the circles: the edge of the first one in the
    /// way. <paramref name="side"/> remembers which way round was chosen, so the flight does not change its mind.
    /// </summary>
    public static Vec3 Around(Vec3 from, Vec3 to, DangerCircle[] circles, int count, ref int side)
    {
        Vec3 leg = (to - from).Horizontal;
        float length = leg.Length, first = float.MaxValue, best = 0f, across = 0f;
        if (length < 1f) return to;
        Vec3 ahead = leg / length, right = Vec3.Cross(Vec3.Up, ahead);
        Vec3 blocked = default;
        for (int i = 0; i < count; i++)
        {
            // Inside it already, or going into it on purpose: there is no way round.
            if (circles[i].Holds(from) || circles[i].Holds(to)) continue;
            Vec3 off = new Vec3(circles[i].X - from.X, 0f, circles[i].Z - from.Z);
            float along = Vec3.Dot(off, ahead), aside = Vec3.Dot(off, right);
            if (along <= 0f || along >= length || System.Math.Abs(aside) >= circles[i].Radius || along >= first) continue;
            first = along;
            best = circles[i].Radius;
            across = aside;
            blocked = off;
        }
        if (first == float.MaxValue)
        {
            side = 0;
            return to;
        }
        if (side == 0) side = across > 0f ? -1 : 1;
        float distance = blocked.Length;
        float swing = (float)System.Math.Asin(Scalar.Clamp01(best / distance)) * Scalar.Rad2Deg + 2f;
        Vec3 edge = Vec3.FromHeading(Vec3.HeadingDeg(blocked) + side * swing, distance);
        return new Vec3(from.X + edge.X, to.Y, from.Z + edge.Z);
    }

    /// <summary>The nearest point to <paramref name="point"/> on the way back <paramref name="towards"/> home that no circle covers.</summary>
    public static Vec3 Outside(Vec3 point, Vec3 towards, DangerCircle[] circles, int count)
    {
        Vec3 back = (towards - point).Horizontal;
        float length = back.Length;
        for (float d = 0f; d < length; d += OutsideStep)
        {
            Vec3 at = point + back * (d / length);
            bool covered = false;
            for (int i = 0; i < count && !covered; i++) covered = circles[i].Holds(at);
            if (!covered) return at;
        }
        return length > 0f ? towards : point;
    }
}
