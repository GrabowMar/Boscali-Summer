using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Cockpit.Domain;

/// <summary>The words of the short HUD calls and the rules behind them. Pure, so the offline suite can read them.</summary>
internal static class HudCalls
{
    private static readonly char[] scratch = new char[32];

    /// <summary>"BINGO - 6 MIN AT CRUISE"; just the word while the burn rate is unknown.</summary>
    public static string WithMinutes(string word, float enduranceSeconds) =>
        !float.IsFinite(enduranceSeconds) || enduranceSeconds <= 0f ? word
        : word + " - " + Math.Max(1, (int)(enduranceSeconds / 60f)) + " MIN AT CRUISE";

    /// <summary>"RTB GRAND FORKS 34KM"; null without a field to go to.</summary>
    public static string Home(string field, float metres, AvUnits units)
    {
        if (string.IsNullOrWhiteSpace(field)) return null;
        string name = field.Trim().ToUpperInvariant();
        if (!float.IsFinite(metres)) return "RTB " + name;
        int n = AvUnitTable.DistanceReading(scratch, 0, metres, units);
        return "RTB " + name + " " + new string(scratch, 0, n).ToUpperInvariant();
    }
}
