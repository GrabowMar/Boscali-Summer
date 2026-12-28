using System;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Pure rules that give a modded missile a working missile warning tone: maps an unknown seeker name to a stock one and an
/// invalid seeker mode to passive.
/// </summary>
internal static class MissileThreatRules
{
    public static string ResolveFallbackSeekerKey(string seekerType)
    {
        if (string.IsNullOrWhiteSpace(seekerType)) return "ARH";

        if (Contains(seekerType, "LASER") || Contains(seekerType, "SALH") || Contains(seekerType, "LASE"))
            return "Laser";
        if (Contains(seekerType, "IR") || Contains(seekerType, "HEAT") || Contains(seekerType, "THERM"))
            return "IR";
        if (Contains(seekerType, "OPT") || Contains(seekerType, "EO") || Contains(seekerType, "TV") || Contains(seekerType, "CCD"))
            return "Optical";
        if (Contains(seekerType, "ARAD") || Contains(seekerType, "ARM") || Contains(seekerType, "RADIAT"))
            return "ARAD";
        if (Contains(seekerType, "SARH") || Contains(seekerType, "SEMI"))
            return "SARH";
        return "ARH";
    }

    // Missile.SeekerMode enum values are 1 (activeLock), 2 (activeSearch), 3 (passive).
    // Custom missile prefabs leaving default 0 cause ThreatList.MissileAlarm.ManageAlarmSound to index alarmClips[-1].
    public static byte NormalizeSeekerModeByte(byte rawMode) =>
        rawMode >= 1 && rawMode <= 3 ? rawMode : (byte)3;

    private static bool Contains(string haystack, string needle) =>
        haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
}
