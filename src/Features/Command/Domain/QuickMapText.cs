using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>The words and thresholds of the quick map's info fields.</summary>
internal static class QuickMapText
{
    public static string Percent(float fraction) => (int)MathF.Round(Clamp01(fraction) * 100f) + "%";

    public static AvState FuelState(float fraction) =>
        fraction <= .12f ? AvState.Danger : fraction <= .25f ? AvState.Caution : AvState.Ready;

    public static AvState HealthState(float fraction) =>
        fraction < .5f ? AvState.Danger : fraction < .9f ? AvState.Caution : AvState.Ready;

    /// <summary>What is wrong with the airframe, or "" when nothing is.</summary>
    public static string Condition(bool leak, bool fire, bool partsLost)
    {
        string text = fire ? "On fire" : "";
        if (leak) text += text.Length > 0 ? " · Fuel leak" : "Fuel leak";
        if (partsLost) text += text.Length > 0 ? " · Parts lost" : "Parts lost";
        return text;
    }

    /// <summary>Mission time as h:mm:ss, or m:ss in the first hour.</summary>
    public static string Clock(float seconds)
    {
        int s = float.IsFinite(seconds) && seconds > 0f ? (int)seconds : 0;
        return s < 3600
            ? (s / 60) + ":" + (s % 60).ToString("00")
            : (s / 3600) + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00");
    }

    public static string Bearing(float eastMetres, float northMetres) =>
        QuickMapMath.BearingDeg(eastMetres, northMetres).ToString("000") + "°";

    private static float Clamp01(float v) => !float.IsFinite(v) || v < 0f ? 0f : v > 1f ? 1f : v;
}
