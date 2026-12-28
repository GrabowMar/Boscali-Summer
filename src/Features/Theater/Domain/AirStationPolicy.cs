using System;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Pure maths for where AI aircraft go: which nearby objective each jet picks, a spread-out station over an attack, and the
/// ingress waypoint away from the home base.
/// </summary>
internal static class AirStationPolicy
{
    internal const int MaximumObjectives = 12;
    private const float NearbyObjectiveRange = 25000f;

    internal static int ChooseObjectiveRank(int identity, float nearest, float second, float third)
    {
        int choices = 1;
        if (second - nearest <= NearbyObjectiveRange) choices++;
        if (third - nearest <= NearbyObjectiveRange) choices++;
        return (identity & int.MaxValue) % choices;
    }

    internal static bool TryOperationFix(int identity, float x, float z, float radius,
                                          out float stationX, out float stationZ)
    {
        stationX = stationZ = 0f;
        if (!float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(radius) ||
            radius < 0f || radius > 12000f)
            return false;

        if (radius < 1f)
        {
            stationX = x;
            stationZ = z;
            return true;
        }

        float offset = MathF.Min(radius * 0.35f, 1800f);
        float angleRad = ((identity & 7) * 0.25f) * MathF.PI;
        stationX = x + MathF.Cos(angleRad) * offset;
        stationZ = z + MathF.Sin(angleRad) * offset;
        return float.IsFinite(stationX) && float.IsFinite(stationZ);
    }

    internal static bool ComputeIngressWaypoint(
        float baseX,
        float baseZ,
        float targetX,
        float targetZ,
        float standoffFromBaseM,
        out float outX,
        out float outZ)
    {
        outX = baseX;
        outZ = baseZ;
        if (!float.IsFinite(baseX) || !float.IsFinite(baseZ) ||
            !float.IsFinite(targetX) || !float.IsFinite(targetZ))
            return false;

        float dx = targetX - baseX;
        float dz = targetZ - baseZ;
        float dist = MathF.Sqrt(dx * dx + dz * dz);
        if (dist < 1f)
        {
            outX = baseX;
            outZ = baseZ + MathF.Max(0f, standoffFromBaseM);
            return true;
        }

        float step = MathF.Min(MathF.Max(0f, standoffFromBaseM), dist * 0.45f);
        float inv = 1f / dist;
        outX = baseX + dx * inv * step;
        outZ = baseZ + dz * inv * step;
        return float.IsFinite(outX) && float.IsFinite(outZ);
    }
}
