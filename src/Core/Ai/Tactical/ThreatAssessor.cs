using System;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Tactical;

internal static class ClearSix
{
    public static float RearAngleDeg = 110f, RangeMetres = 6000f;

    public static bool OnSix(Vec3 toTarget, Vec3 leaderFwd, float range)
    {
        Vec3 h = toTarget.Horizontal, f = leaderFwd.Horizontal;
        if (h.SqrLength > range * range || h.SqrLength < 1f || f.SqrLength < 1e-6f) return false;
        return Vec3.Dot(h.Normalized, f.Normalized) < (float)System.Math.Cos(RearAngleDeg * System.Math.PI / 180.0);
    }
}

internal sealed class DamageWatch
{
    public static float DamagedAt = 0.85f, ClearAt = 0.90f;

    private int baseline;

    public float Hull { get; private set; } = 1f;
    public bool Damaged { get; private set; }

    public bool Update(float healthSum, int parts, bool detached)
    {
        if (parts > baseline) baseline = parts;
        Hull = baseline > 0 ? Scalar.Clamp01(healthSum / baseline) : 1f;
        if (Damaged)
        {
            if (!detached && Hull >= ClearAt) Damaged = false;
            return false;
        }
        if (!detached && Hull > DamagedAt) return false;
        Damaged = true;
        return true;
    }
}

internal struct WinchesterLatch
{
    public bool Latched;

    public bool Update(bool dry, bool inFormation)
    {
        if (!dry)
        {
            Latched = false;
            return false;
        }
        if (Latched) return false;
        Latched = true;
        return inFormation;
    }
}

internal struct RadarGate
{
    public bool Toggled;
    public float SinceToggle;
}

internal static class RadarDiscipline
{
    public static float MinGap = 2f;

    public static bool Wanted(RadarPolicy policy, bool engaged) =>
        policy == RadarPolicy.On || (policy == RadarPolicy.Silent && engaged);

    public static bool Step(ref RadarGate g, bool hasRadar, bool isOn, bool wanted, float dt)
    {
        g.SinceToggle += dt;
        if (!hasRadar || isOn == wanted) return false;
        if (g.Toggled && g.SinceToggle < MinGap) return false;
        g.Toggled = true;
        g.SinceToggle = 0f;
        return true;
    }
}

internal static class RadarDefenceGeometry
{
    public static (float x, float z, int side) Notch(float sourceX, float sourceZ,
        float headingX, float headingZ, float leaderX, float leaderZ,
        bool preferLeader, int previousSide)
    {
        float length = (float)System.Math.Sqrt(sourceX * sourceX + sourceZ * sourceZ);
        if (length < 1f) return (headingX, headingZ, previousSide);
        float x = -sourceZ / length, z = sourceX / length;
        float alignment = x * headingX + z * headingZ;
        int side = previousSide;
        if (side == 0)
        {
            float leaderLength = (float)System.Math.Sqrt(leaderX * leaderX + leaderZ * leaderZ);
            if (preferLeader && System.Math.Abs(alignment) < 0.7f && leaderLength > 1f)
                alignment += 0.75f * (x * leaderX + z * leaderZ) / leaderLength;
            side = alignment >= 0f ? 1 : -1;
        }
        return (x * side, z * side, side);
    }
}

internal enum WingMissileSeeker : byte { Radar, Infrared }

internal struct MissileThreat
{
    public bool Present;
    public int Id;
    public Vec3 Pos, Vel;
    public WingMissileSeeker Seeker;
}

internal struct DefenceCommand
{
    public bool Active, Idle, Full, Countermeasures;
    public RefState Ref;
    public float ImpactSeconds;
}

internal sealed class MissileDefence
{
    public static float MinReaction = 1f, MaxReaction = 4f, ClearSeconds = 1f;
    public static float NotchDistance = 1000f, NotchDescent = 300f, EarlyImpactSeconds = 7f, EarlyBlend = 0.3f;
    public static float ChaffImpactSeconds = 8f, ChaffAlignDeg = 20f, PullUpImpactSeconds = 2f, PullUpHeight = 1000f;
    public static float DefendAggression = 1f;
    public static float IdleMinSpeedFactor = 1.3f;
    public static float SwitchCloserFraction = 0.8f;
    public static float PressBreakSeconds = 3f;

    private float seen, clear;
    private int lastId;

    public bool Active { get; private set; }
    public int Side { get; private set; }

    public void End()
    {
        Active = false;
        Side = 0;
        seen = clear = 0f;
        lastId = 0;
    }

    public static bool KeepCurrent(float currentSqr, float nearestSqr) =>
        nearestSqr >= SwitchCloserFraction * SwitchCloserFraction * currentSqr;

    public static float ReactionFor(float precision) => MaxReaction - (MaxReaction - MinReaction) * Scalar.Clamp01(precision);

    public static bool HoldsCourse(bool guardOff, bool pressing, WingMissileSeeker seeker, float impactSeconds) =>
        guardOff || pressing && seeker == WingMissileSeeker.Radar && impactSeconds > PressBreakSeconds;

    public DefenceCommand Step(in MissileThreat t, in AircraftState s, in RefState home, float precision, float dt,
        float reactionDelta = 0f, float breakRange = 0f, bool guardOff = false, bool pressing = false)
    {
        if (!t.Present)
        {
            seen = 0f;
            if (!Active) return default;
            clear += dt;
            if (clear < ClearSeconds - 1e-4f) return new DefenceCommand { Active = true, Ref = home, ImpactSeconds = float.PositiveInfinity };
            Active = false;
            Side = 0;
            return default;
        }
        clear = 0f;

        if (t.Id != lastId) Side = 0;
        lastId = t.Id;
        if (!Active)
        {
            seen += dt;
            float reaction = System.Math.Max(0f, ReactionFor(precision) + reactionDelta);
            if (breakRange > 0f && (s.Pos - t.Pos).Length < breakRange) reaction = 0f;
            if (seen < reaction - 1e-4f) return default;
            Active = true;
        }
        Vec3 los = s.Pos - t.Pos;
        float range = System.Math.Max(los.Length, 1f);
        float closing = System.Math.Max(Vec3.Dot(los / range, t.Vel - s.Vel), 1f);
        float impact = range / closing;
        if (HoldsCourse(guardOff, pressing, t.Seeker, impact))
            return new DefenceCommand
            {
                Active = true, Ref = home, ImpactSeconds = impact,
                Countermeasures = t.Seeker == WingMissileSeeker.Infrared || impact < ChaffImpactSeconds,
            };
        if (t.Seeker == WingMissileSeeker.Infrared)
            return new DefenceCommand { Active = true, Idle = true, Countermeasures = true, Ref = home, ImpactSeconds = impact };

        Vec3 heading = s.Vel.Horizontal.SqrLength > 1f ? s.Vel.Horizontal.Normalized : s.Fwd.Horizontal.Normalized;
        Vec3 toHome = home.Pos - s.Pos;
        (float nx, float nz, int side) = RadarDefenceGeometry.Notch(los.X, los.Z, heading.X, heading.Z, toHome.X, toHome.Z, true, Side);
        Side = side;
        var notch = new Vec3(nx, 0f, nz);
        float speed = System.Math.Max(home.Vel.Length, s.Vel.Length);
        Vec3 point, vel = notch * speed;
        if (impact < PullUpImpactSeconds) point = s.Pos + notch * NotchDistance + Vec3.Up * PullUpHeight;
        else
        {
            point = s.Pos + notch * NotchDistance - Vec3.Up * NotchDescent;
            if (impact > EarlyImpactSeconds)
            {
                point = Vec3.Lerp(home.Pos, point, EarlyBlend);
                vel = Vec3.Lerp(home.Vel, vel, EarlyBlend);
            }
        }
        float aligned = s.Vel.Horizontal.SqrLength > 1f ? Vec3.Dot(s.Vel.Horizontal.Normalized, notch) : -1f;
        bool chaff = impact < ChaffImpactSeconds && aligned >= (float)System.Math.Cos(ChaffAlignDeg * Scalar.Deg2Rad);
        return new DefenceCommand { Active = true, Full = true, Countermeasures = chaff, Ref = new RefState(point, vel, Vec3.Zero), ImpactSeconds = impact };
    }
}
