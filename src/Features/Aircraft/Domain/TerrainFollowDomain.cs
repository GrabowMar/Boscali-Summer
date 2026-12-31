using BoscaliSummer.Core.Math;
using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Terrain follow of the SV-78: height, climb and bank in, pull in g out.</summary>
internal static class TerrainFollowDomain
{
    /// <summary>The g on top of what an unturned nose gives; positive pulls up. A turn needs some of it just to stay level.</summary>
    public static float Pull(float aglM, float aheadClearanceM, float climbMs, float targetAglM, float upright)
    {
        float wanted = Math.Max(-6f, Math.Min(26f, (targetAglM - Math.Min(aglM, aheadClearanceM)) * 0.4f)); // a steeper dive cannot be pulled out of in time
        float accel = Math.Max(-4f, Math.Min(20f, (wanted - climbMs) * 1.2f));
        float up = Math.Max(0.5f, upright);
        return (Scalar.Pull + accel) / Scalar.G / up - up * (Scalar.Pull / Scalar.G);
    }
}
