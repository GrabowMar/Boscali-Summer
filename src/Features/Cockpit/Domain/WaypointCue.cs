using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Cockpit.Domain;

/// <summary>
/// Writes the text of visor waypoint markers: leg number, distance and time to go from closing speed (none when turning
/// away), plus steerpoint tags and missile time to impact.
/// </summary>
internal static class WaypointCue
{
    // Estimate using motion towards the waypoint on the map. A turn away, a pause,
    // or a near-tangent view of the leg should never produce a spurious countdown.
    internal static int Seconds(float metres, float closing)
    {
        if (!(metres > 0f && closing >= 5f) || !float.IsFinite(closing)) return -1;
        float seconds = metres / closing;
        return seconds < 6000f ? (int)Math.Ceiling(seconds) : -1;
    }

    internal static int Format(char[] buffer, int leg, float metres, AvUnits units, int seconds)
    {
        int n = AvNumFormat.Append(buffer, 0, leg < 10 ? "WP0" : "WP");
        n = AvNumFormat.Write(buffer, n, leg, 0);
        buffer[n++] = ' ';
        n = AvUnitTable.DistanceReading(buffer, n, metres, units);
        for (int i = 0; i < n; i++) buffer[i] = char.ToUpperInvariant(buffer[i]);
        if (seconds < 0) return n;
        n = AvNumFormat.Append(buffer, n, "  ");
        n = AvNumFormat.Write(buffer, n, seconds / 60, 0);
        n = AvNumFormat.Append(buffer, n, seconds % 60 < 10 ? ":0" : ":");
        return AvNumFormat.Write(buffer, n, seconds % 60, 0);
    }

    internal static int FormatSteerpoint(char[] buffer, string tag, float metres, AvUnits units)
    {
        int n = AvNumFormat.Append(buffer, 0, tag);
        n = AvNumFormat.Append(buffer, n, " ");
        n = AvUnitTable.DistanceReading(buffer, n, metres, units);
        for (int i = 0; i < n; i++) buffer[i] = char.ToUpperInvariant(buffer[i]);
        return n;
    }

    internal static int FormatTti(char[] buffer, int seconds)
    {
        int n = AvNumFormat.Append(buffer, 0, "TTI ");
        n = AvNumFormat.Write(buffer, n, Math.Max(0, seconds), 0);
        return AvNumFormat.Append(buffer, n, "S");
    }
}
