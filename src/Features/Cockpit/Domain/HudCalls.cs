using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum ArmsState : byte { None, Armed, Empty }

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

    /// <summary>The call when a countermeasure runs dry, from the station's tag (HudCm.TagOf).</summary>
    public static string CountermeasureOut(string tag) =>
        (tag == "IR" ? "FLARES" : tag == "RDR" ? "CHAFF" : tag == "SMK" ? "SMOKE" : tag) + " OUT";

    /// <summary>Folds one weapon station into "is there anything left to shoot?". Kit (cargo, jammer, boosters, tanks) does not count;
    /// an energy weapon or a reload keeps the aircraft armed.</summary>
    public static ArmsState Arms(ArmsState soFar, bool kit, bool energy, int ammo, int max, bool reloading)
    {
        if (soFar == ArmsState.Armed || kit) return soFar;
        if (energy || reloading || ammo > 0) return ArmsState.Armed;
        return max > 0 ? ArmsState.Empty : soFar;
    }
}
