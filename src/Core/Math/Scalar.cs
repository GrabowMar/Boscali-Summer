namespace BoscaliSummer.Core.Math;

/// <summary>Float maths without Unity: clamp, lerp, smoothstep, flat distance, angle wrapping to 180 or 360 degrees, and eight-point compass names.</summary>
internal static class Scalar
{
    public const float G = 9.81f;                 // the unit g: load factors, limits, instruments
    public static float Pull = G;                 // the local pull, m/s^2: WorldGravity keeps it with Physics.gravity
    public const float Deg2Rad = (float)(System.Math.PI / 180.0);
    public const float Rad2Deg = (float)(180.0 / System.Math.PI);

    public static float Clamp(float v, float lo, float hi) => !(v > lo) ? lo : v > hi ? hi : v;
    public static float Clamp01(float v) => Clamp(v, 0f, 1f);
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    public static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    public static float Distance2D(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return (float)System.Math.Sqrt(dx * dx + dz * dz);
    }

    public static float Distance2DSquared(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return dx * dx + dz * dz;
    }

    public static float Smooth01(float v)
    {
        float t = Clamp01(v);
        return t * t * (3f - 2f * t);
    }

    public static float SmoothStep(float edge0, float edge1, float x)
    {
        if (edge1 == edge0) return x < edge0 ? 0f : 1f;
        return Smooth01((x - edge0) / (edge1 - edge0));
    }

    public static float Wrap180(float degrees)
    {
        degrees %= 360f;
        if (degrees > 180f) degrees -= 360f;
        else if (degrees <= -180f) degrees += 360f;
        return degrees;
    }

    public static float Wrap360(float degrees)
    {
        degrees %= 360f;
        return degrees < 0f ? degrees + 360f : degrees;
    }

    public static readonly string[] Compass8 = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    public static string Point8(float degrees) => Compass8[(int)((Wrap360(degrees) + 22.5f) / 45f) % 8];
}

internal static class Isa
{
    public const float SeaLevelDensity = 1.225f;
}

internal static class EscalationStage
{
    public static int Of(float current, float tactical, float strategic)
    {
        if (strategic > 0f) return current >= strategic ? 2 : tactical > 0f && current < tactical ? 0 : 1;
        if (tactical > 0f) return current < tactical ? 0 : 1;
        return 2;
    }
}

internal static class FlightLoad
{
    public const float DefaultLimit = 9f;
    public const float CautionShare = 0.8f;
    public const float AoaMinSpeed = 10f;

    public static float Factor(float ax, float ay, float az, float upX, float upY, float upZ) =>
        ax * upX + (ay + Scalar.Pull / Scalar.G) * upY + az * upZ;

    public static float AngleOfAttackDeg(float velocityUp, float velocityForward) =>
        -(float)(System.Math.Atan2(velocityUp, velocityForward) * 180.0 / System.Math.PI);

    public static float CautionAt(float limit) => (limit > 1f ? limit : DefaultLimit) * CautionShare;
}
