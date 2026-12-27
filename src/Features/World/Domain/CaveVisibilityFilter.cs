using System;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>
/// Decides which MapRoot renderers stay visible when a camera is deep inside a buried cave cube
/// (no daylight). Keeps cave rock, interior built structures (<c>Built/inside</c>), and underground
/// airfields/roads/water beneath terrain, while hiding exterior built structures, waterfalls, and
/// surface geometry.
/// </summary>
public static class CaveVisibilityFilter
{
    /// <summary>Minimum depth below surface terrain (metres) for airfields, roads, or water to count as underground.</summary>
    public const float BuriedDepth = 20f;

    public static bool KeepWhenBuried(string topChildName, string subChildName, float mapY, float surfaceGroundY)
    {
        if (string.IsNullOrEmpty(topChildName)) return false;
        if (string.Equals(topChildName, "Caves", StringComparison.Ordinal)) return true;
        if (string.Equals(topChildName, "Built", StringComparison.Ordinal))
            return string.Equals(subChildName, "inside", StringComparison.Ordinal);
        if (string.Equals(topChildName, "Airfields", StringComparison.Ordinal) ||
            string.Equals(topChildName, "Roads", StringComparison.Ordinal) ||
            string.Equals(topChildName, "Water", StringComparison.Ordinal))
        {
            return !float.IsNaN(mapY) && !float.IsNaN(surfaceGroundY) &&
                   !float.IsInfinity(surfaceGroundY) && mapY < surfaceGroundY - BuriedDepth;
        }
        return false;
    }
}
