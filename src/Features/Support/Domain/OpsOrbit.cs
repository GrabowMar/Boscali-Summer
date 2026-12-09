using System;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// Deterministic satellite ground track: each orbit crosses the theater once along the short axis, then the
/// track steps to the next lane so the whole theater is revisited within a few passes. Pure: server, clients,
/// panel and map layer all evaluate the same game time and agree.
/// </summary>
internal static class OpsOrbit
{
    public const float FootprintM = 40000f;
    public const float PeriodS = 72f;
    /// <summary>Satellite actions are tasked for the next pass, so any point in the theater is in range.</summary>
    public const float TaskRangeM = 1000000f;
    /// <summary>How far ahead a tasking may wait for its pass.</summary>
    public const float TaskHorizonS = 600f;
    private const float OverFraction = 0.55f;

    public static int LaneCount(float spanX, float spanZ)
    {
        float wide = MathF.Max(spanX, spanZ);
        return Math.Clamp((int)MathF.Ceiling(wide / (1.5f * FootprintM)), 2, 5);
    }

    /// <summary>Index of the orbit (pass) the satellite of <paramref name="side"/> is on at <paramref name="gameTime"/>.</summary>
    public static int PassIndex(byte side, float gameTime) => (int)MathF.Floor(PassTime(side, gameTime) / PeriodS);

    private static float PassTime(byte side, float gameTime) => gameTime + (side <= 1 ? 0f : PeriodS * 0.5f);

    /// <summary>Sub-satellite point at <paramref name="gameTime"/>; false while the satellite is off the theater.</summary>
    public static bool GroundPoint(byte side, float gameTime, float spanX, float spanZ, out float x, out float z)
    {
        float t = PassTime(side, gameTime);
        int pass = (int)MathF.Floor(t / PeriodS);
        float phase = t / PeriodS - pass;
        TrackFor(side, pass, spanX, spanZ, out float ax, out float az, out float bx, out float bz);
        float s = phase / OverFraction;
        x = ax + (bx - ax) * s;
        z = az + (bz - az) * s;
        return s <= 1f;
    }

    /// <summary>Entry and exit points of pass <paramref name="pass"/>, one footprint radius beyond the theater edges.</summary>
    public static void TrackFor(byte side, int pass, float spanX, float spanZ, out float ax, out float az, out float bx, out float bz)
    {
        int lanes = LaneCount(spanX, spanZ);
        int stride = lanes % 2 == 0 ? lanes - 1 : 2;
        int lane = (int)(((long)pass * stride + side) % lanes);
        if (lane < 0) lane += lanes;
        bool alongZ = spanX >= spanZ;
        float wide = alongZ ? spanX : spanZ, narrow = alongZ ? spanZ : spanX;
        float across = -wide * 0.5f + (lane + 0.5f) * wide / lanes;
        float half = narrow * 0.5f + FootprintM;
        // Small tilt only: a steeper track pulls the outer lanes off the theater corners.
        float tilt = half * (side <= 1 ? 0.12f : -0.16f);
        bool ascending = (pass & 1) == 0;
        float a0 = ascending ? -half : half, a1 = -a0;
        float c0 = across - tilt * (ascending ? 1f : -1f), c1 = across + tilt * (ascending ? 1f : -1f);
        if (alongZ) { ax = c0; az = a0; bx = c1; bz = a1; }
        else { ax = a0; az = c0; bx = a1; bz = c1; }
    }

    /// <summary>Seconds until the footprint covers the point: 0 while it does now, -1 if not within the horizon.</summary>
    public static float SecondsUntilOverhead(byte side, float gameTime, float spanX, float spanZ, float tx, float tz,
        float horizonS = 600f, float stepS = 1f)
    {
        for (float dt = 0f; dt <= horizonS; dt += stepS)
            if (Covers(side, gameTime + dt, spanX, spanZ, tx, tz)) return dt;
        return -1f;
    }

    /// <summary>Seconds the footprint keeps covering the point from now (0 when it does not cover it now).</summary>
    public static float SecondsOverheadLeft(byte side, float gameTime, float spanX, float spanZ, float tx, float tz, float stepS = 1f)
    {
        float dt = 0f;
        while (dt <= PeriodS && Covers(side, gameTime + dt, spanX, spanZ, tx, tz)) dt += stepS;
        return dt;
    }

    public static bool Covers(byte side, float gameTime, float spanX, float spanZ, float tx, float tz)
    {
        if (!GroundPoint(side, gameTime, spanX, spanZ, out float x, out float z)) return false;
        float dx = x - tx, dz = z - tz;
        return dx * dx + dz * dz <= FootprintM * FootprintM;
    }
}
