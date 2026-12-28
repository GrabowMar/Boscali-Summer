using System;

namespace BoscaliSummer.Features.Command.Domain;

internal enum MapBoxSide { All, Hostile, Friendly }

internal enum MapBoxMode { None, Add, Drop }

internal enum MapRightClick { Tool, StrOrder, Wing, Native, Card }

/// <summary>
/// Pure rules for the mouse on the big map: whether a drag boxes, adds or drops contacts, and who gets a right click (armed
/// tool, STR order, wing, stock waypoint or the menu card).
/// </summary>
internal static class MapClickRules
{
    public static MapBoxMode BoxMode(bool ctrl, bool shift, bool dragBoxes) =>
        ctrl ? MapBoxMode.Drop : shift != dragBoxes ? MapBoxMode.Add : MapBoxMode.None;

    public static MapRightClick RightClick(bool toolArmed, bool wingTakes, bool nativeCommand) =>
        RightClick(toolArmed, strOrder: false, wingTakes, nativeCommand);

    public static MapRightClick RightClick(bool toolArmed, bool strOrder, bool wingTakes, bool nativeCommand) =>
        toolArmed ? MapRightClick.Tool
        : strOrder ? MapRightClick.StrOrder
        : wingTakes ? MapRightClick.Wing
        : nativeCommand ? MapRightClick.Native
        : MapRightClick.Card;

    public static bool NativeCommandApplies(bool isEditor, bool hasFriendlyCommandableSelection, bool shiftHeld, bool overContact) =>
        !isEditor && hasFriendlyCommandableSelection && (shiftHeld || !overContact);

    public static bool PreferSelectedPick(
        float candidateDist,
        bool candidateSelected,
        float currentBestDist,
        bool currentBestSelected,
        float tieSlack)
    {
        if (candidateSelected && !currentBestSelected)
            return candidateDist <= currentBestDist + tieSlack;
        if (!candidateSelected && currentBestSelected)
            return candidateDist + tieSlack < currentBestDist;
        return candidateDist <= currentBestDist;
    }

    public static bool BoxTakes(MapBoxSide side, bool hasFaction, bool own) =>
        side == MapBoxSide.All || (hasFaction && own == (side == MapBoxSide.Friendly));
}

internal enum OrderRoute { EnRoute, Stuck, Arrived }

/// <summary>How far a sent vehicle has got, which is how its line reads on the map.</summary>
internal struct OrderProgress
{
    // The game counts a vehicle as arrived 50 m out. A blocked one is never still: it pushes for 2 s, backs off for 3 s and
    // tries again, so what tells is that it does not get away from one spot.
    public const float ArrivedMeters = 60f, StuckMeters = 30f, StuckSeconds = 20f;

    private float x, z, toX, toZ, since;

    public OrderRoute Step(float atX, float atZ, float goalX, float goalZ, float now)
    {
        if (goalX != toX || goalZ != toZ || !Within(atX - x, atZ - z, StuckMeters)) (x, z, toX, toZ, since) = (atX, atZ, goalX, goalZ, now);
        return Within(goalX - atX, goalZ - atZ, ArrivedMeters) ? OrderRoute.Arrived
            : now - since >= StuckSeconds ? OrderRoute.Stuck
            : OrderRoute.EnRoute;
    }

    private static bool Within(float dx, float dz, float meters) => dx * dx + dz * dz < meters * meters;
}

internal static class FlatFocus
{
    public const float AreaZoom = 3f, MinZoom = 1f, MaxZoom = 40f;

    public static void Offset(float worldX, float worldZ, float displayFactor, float stationaryX, float stationaryZ, out float x, out float z)
    {
        x = worldX * displayFactor - stationaryX;
        z = worldZ * displayFactor - stationaryZ;
    }

    public static float Zoom(float current, bool zoomIn)
    {
        if (!zoomIn) return current;
        float z = float.IsNaN(current) ? AreaZoom : Math.Max(current, AreaZoom);
        return z < MinZoom ? MinZoom : z > MaxZoom ? MaxZoom : z;
    }
}

internal static class MapFix
{
    internal enum Hold { Unknown, Unclaimed, Friendly, Contested, Hostile }

    private const float HeldAbove = .35f;
    private const float NoClaim = .01f;

    internal static int Bearing(float ax, float az, float bx, float bz)
    {
        int degrees = (int)Math.Round(Math.Atan2(bx - ax, bz - az) * 180.0 / Math.PI);
        return (degrees % 360 + 360) % 360;
    }

    internal static float Range(float ax, float az, float bx, float bz)
    {
        double dx = bx - ax, dz = bz - az;
        return (float)Math.Sqrt(dx * dx + dz * dz);
    }

    internal static int EtaSeconds(float metres, float speed)
    {
        if (!(speed >= 30f) || !(metres >= 0f)) return -1;
        float seconds = metres / speed;
        return seconds < 6000f ? (int)seconds : -1;
    }

    internal static Hold Classify(bool known, float hold) =>
        !known || float.IsNaN(hold) ? Hold.Unknown :
        hold > HeldAbove ? Hold.Friendly :
        hold < -HeldAbove ? Hold.Hostile :
        Math.Abs(hold) <= NoClaim ? Hold.Unclaimed : Hold.Contested;
}

internal static class GridLabelsMath
{
    public const float MajorPadding = 10f;
    public const float MinorPadding = 30f;
    public const float FallbackSize = 900f;

    public static float CalculateTopEdge(float viewportHeight, float padding = MajorPadding) =>
        viewportHeight * 0.5f - padding;

    public static float CalculateLeftEdge(float viewportWidth, float padding = MajorPadding) =>
        -viewportWidth * 0.5f + padding;

    public static float CalculateTopEdgeMinor(float viewportHeight, float padding = MinorPadding) =>
        viewportHeight * 0.5f - padding;

    public static float CalculateLeftEdgeMinor(float viewportWidth, float padding = MinorPadding) =>
        -viewportWidth * 0.5f + padding;

    public static void CalculateTooltipPosition(float viewportWidth, float viewportHeight, out float x, out float y)
    {
        x = viewportWidth * 0.5f - 20f;
        y = -viewportHeight * 0.5f + 60f;
    }

    public static void CalculateAircraftCoordPosition(float viewportWidth, float viewportHeight, out float x, out float y)
    {
        x = viewportWidth * 0.5f - 20f;
        y = -viewportHeight * 0.5f + 30f;
    }
}
