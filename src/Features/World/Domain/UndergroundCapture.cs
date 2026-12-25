using System;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>
/// Vertical capture bounds for airbases situated beneath solid terrain (such as subterranean cave
/// hangars), preventing units on the surface above from capturing through the mountain roof.
/// </summary>
public static class UndergroundCapture
{
    /// <summary>Minimum depth below surface terrain (metres) for an airbase to require vertical capture filtering.</summary>
    public const float BuriedDepth = 20f;

    /// <summary>Maximum vertical distance (metres) from an underground airbase's deck allowed to contribute capture strength.</summary>
    public const float VerticalMargin = 65f;

    public static bool IsUnderground(float baseY, float surfaceGroundY) =>
        !float.IsNaN(baseY) && !float.IsNaN(surfaceGroundY) &&
        !float.IsInfinity(surfaceGroundY) && baseY < surfaceGroundY - BuriedDepth;

    public static bool WithinVerticalBand(float unitY, float baseY, float surfaceGroundY) =>
        !IsUnderground(baseY, surfaceGroundY) || (!float.IsNaN(unitY) && Math.Abs(unitY - baseY) <= VerticalMargin);
}
