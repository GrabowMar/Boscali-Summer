using System;

namespace BoscaliSummer.Features.Wing.Domain;

/// <summary>How the marks of other units look from a controlled unit: the rules of the game's own markers in an aircraft.</summary>
internal static class UnitMarkerMath
{
    private const float IconPx = 30f, HostileDot = 6f, FriendlyDot = 3f;

    /// <summary>A far unit is only a dot. Aircraft always keep their icon.</summary>
    /// <param name="fullRange">Metres the player's HUD options give this kind of unit; 0 when it is switched to dots.</param>
    public static bool Dot(bool air, float metres, float threat, float fullRange) =>
        !air && (fullRange <= 0f || metres > (0.1f + threat) * fullRange);

    /// <summary>Side of the mark in pixels at 1080p.</summary>
    public static float Size(float iconSize, bool dot, bool hostile, bool air, float metres, float factor)
    {
        if (dot) return (hostile ? HostileDot : FriendlyDot) * factor;
        float near = air ? 1f - 0.55f * Math.Clamp(metres * 4e-5f - 0.5f, 0f, 1f) : 1f;
        return IconPx * iconSize * near * factor;
    }
}
