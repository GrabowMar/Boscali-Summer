using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>Routes an OPS flight around known air-defence circles (x, z, radius), in plain map metres.</summary>
internal static class OpsRoute
{
    private const float StepM = 3000f;

    /// <summary>True when the leg a-b stays outside every circle; a == b tests a point.</summary>
    internal static bool LegClear(float ax, float az, float bx, float bz, IReadOnlyList<(float X, float Z, float R)> threats)
    {
        for (int i = 0; i < threats.Count; i++)
            if (!LegClear(ax, az, bx, bz, threats[i])) return false;
        return true;
    }

    private static bool LegClear(float ax, float az, float bx, float bz, (float X, float Z, float R) c)
    {
        float abx = bx - ax, abz = bz - az, ab2 = abx * abx + abz * abz;
        float t = ab2 > 1f ? Math.Clamp(((c.X - ax) * abx + (c.Z - az) * abz) / ab2, 0f, 1f) : 0f;
        float ex = ax + abx * t - c.X, ez = az + abz * t - c.Z;
        return ex * ex + ez * ez >= c.R * c.R;
    }

    /// <summary>
    /// A route a-b clear of every circle that can be flown around (not one over either end of the trip): the
    /// direct leg, or one dog-leg corner out from its midpoint in 3 km steps on either side. False when neither clears.
    /// </summary>
    internal static bool TryRoute(
        float fromX, float fromZ, float toX, float toZ, IReadOnlyList<(float X, float Z, float R)> threats,
        out bool dogLeg, out float viaX, out float viaZ)
    {
        dogLeg = false;
        viaX = toX;
        viaZ = toZ;
        var avoid = new List<(float X, float Z, float R)>(threats.Count);
        for (int i = 0; i < threats.Count; i++)
            if (LegClear(fromX, fromZ, fromX, fromZ, threats[i]) && LegClear(toX, toZ, toX, toZ, threats[i])) avoid.Add(threats[i]);
        if (LegClear(fromX, fromZ, toX, toZ, avoid)) return true;
        float dx = toX - fromX, dz = toZ - fromZ, len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 1f) return false;
        float nx = -dz / len, nz = dx / len;
        for (int k = 1; k <= 6; k++)
        for (int sgn = -1; sgn <= 1; sgn += 2)
        {
            float cx = fromX + dx * 0.5f + nx * sgn * k * StepM, cz = fromZ + dz * 0.5f + nz * sgn * k * StepM;
            if (!LegClear(fromX, fromZ, cx, cz, avoid) || !LegClear(cx, cz, toX, toZ, avoid)) continue;
            dogLeg = true;
            viaX = cx;
            viaZ = cz;
            return true;
        }
        return false;
    }
}
