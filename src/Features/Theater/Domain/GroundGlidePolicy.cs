using System;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Motion rules for ground vehicles far from every player. They keep their normal route and steering, but
/// glide over the ground at a set velocity instead of running suspension, wheel forces and contacts.
/// </summary>
internal static class GroundGlidePolicy
{
    // Fractions of the GroundFarLodMeters setting. The gap stops vehicles flickering between the two modes.
    public const float EnterFraction = 0.6f;
    public const float ExitFraction = 0.5f;

    public const float DeepMeters = 8000f;
    public const float NearIntervalS = 0.2f; // the game's own steering cadence
    public const float DeepIntervalS = 0.4f;

    public const float AccelMps2 = 2f;
    public const float BrakeMps2 = 4f;
    public const float MaxTurnRadPerS = 0.7f; // where the game's steering torque and damping balance out
    public const float SharpTurnSpeedMps = 4f;
    public const float MaxGrade = 1f;

    public static float IntervalSeconds(float metersToPlayer) =>
        metersToPlayer > DeepMeters ? DeepIntervalS : NearIntervalS;

    /// <summary>Returns a finite, strictly positive velocity-integration step for fixed physics updates.</summary>
    public static float SafeStepInterval(float targetInterval, float fixedDt)
    {
        float floor = float.IsFinite(fixedDt) && fixedDt > 0.001f ? fixedDt : 0.02f;
        float interval = float.IsFinite(targetInterval) ? targetInterval : NearIntervalS;
        return MathF.Max(interval, floor);
    }

    /// <summary>
    /// Speed the vehicle should be driving at. The game slows for a bend from 120 km/h at 20 degrees to
    /// 30 km/h at 45, and <paramref name="stopInMeters"/> (negative = not stopping) brakes for the last point.
    /// </summary>
    public static float TargetSpeedMps(
        float topSpeedKmh, float limitKmh, float bendDegrees, float headingDot, float stopInMeters)
    {
        float top = MathF.Min(topSpeedKmh, limitKmh);
        float bend = 120f - 90f * Math.Clamp((bendDegrees - 20f) * 0.04f, 0f, 1f);
        float speed = MathF.Min(top, bend) / 3.6f;
        // A large heading error is turned out slowly, or the vehicle circles its waypoint.
        if (headingDot < 0.5f) speed = MathF.Min(speed, SharpTurnSpeedMps);
        if (stopInMeters >= 0f) speed = MathF.Min(speed, MathF.Sqrt(2f * BrakeMps2 * 0.5f * stopInMeters));
        return float.IsFinite(speed) ? MathF.Max(0f, speed) : 0f;
    }

    public static float StepSpeed(float speed, float target, float dt) =>
        target > speed
            ? MathF.Min(target, speed + AccelMps2 * dt)
            : MathF.Max(target, speed - BrakeMps2 * dt);

    /// <summary>Turns a flat unit heading toward a flat direction by at most <paramref name="maxRadians"/>.</summary>
    public static (float X, float Z) TurnToward(float headingX, float headingZ, float toX, float toZ, float maxRadians)
    {
        float length = MathF.Sqrt(toX * toX + toZ * toZ);
        if (!(length > 1e-3f)) return (headingX, headingZ);
        toX /= length;
        toZ /= length;
        float cross = headingX * toZ - headingZ * toX;
        float dot = headingX * toX + headingZ * toZ;
        float angle = MathF.Atan2(cross, dot);
        return MathF.Abs(angle) <= maxRadians
            ? (toX, toZ)
            : Rotate(headingX, headingZ, angle < 0f ? -maxRadians : maxRadians);
    }

    public static (float X, float Z) Rotate(float x, float z, float radians)
    {
        float sin = MathF.Sin(radians);
        float cos = MathF.Cos(radians);
        return (x * cos - z * sin, x * sin + z * cos);
    }
}
