using System;

namespace BoscaliSummer.Features.Theater.Domain.AirSurvival;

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

    internal static bool ComputeOrbitWaypoint(
        float centerX,
        float centerZ,
        float orbitRadiusM,
        float gameTime,
        float angularSpeedRadPerSec,
        float phaseOffsetRad,
        out float outX,
        out float outZ)
    {
        outX = centerX;
        outZ = centerZ;
        if (!float.IsFinite(centerX) || !float.IsFinite(centerZ) || !float.IsFinite(orbitRadiusM))
            return false;

        float r = Math.Clamp(orbitRadiusM, 600f, 15000f);
        float t = float.IsFinite(gameTime) ? gameTime : 0f;
        float w = float.IsFinite(angularSpeedRadPerSec) ? angularSpeedRadPerSec : 0.045f;
        float p = float.IsFinite(phaseOffsetRad) ? phaseOffsetRad : 0f;
        float theta = t * w + p;
        outX = centerX + MathF.Cos(theta) * r;
        outZ = centerZ + MathF.Sin(theta) * r;
        return float.IsFinite(outX) && float.IsFinite(outZ);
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

internal static class AirFlarePolicy
{
    internal const int MaximumTrackedAircraft = 64;
    internal const int MaximumMissilesPerCheck = 8;
    internal const float CheckSeconds = .2f;

    internal static bool ShouldPop(float distanceMeters, float closingMetersPerSecond,
        float flareProportion, bool alreadyFiring, float secondsSinceFlare)
    {
        if (alreadyFiring || !float.IsFinite(distanceMeters) || !float.IsFinite(closingMetersPerSecond) ||
            !float.IsFinite(flareProportion) || !float.IsFinite(secondsSinceFlare) ||
            distanceMeters <= 0f || closingMetersPerSecond < 50f ||
            flareProportion <= .05f || secondsSinceFlare < 3f)
            return false;
        float timeToImpact = distanceMeters / closingMetersPerSecond;
        return timeToImpact >= .15f && timeToImpact <= 3.5f;
    }
}
