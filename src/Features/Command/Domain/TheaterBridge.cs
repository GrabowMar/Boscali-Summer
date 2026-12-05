using System;
using System.Globalization;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Domain;

internal sealed class TacticalTheaterState
{
    public int ContestedAirbaseCount;
    public int ActiveClashesCount;

    public float TerritoryControlRatio = float.NaN;
    public float AirSuperiorityRatio = float.NaN;

    public int DefconLevel;
    public string ActiveThreatWarning = "";

    public void Reset()
    {
        ContestedAirbaseCount = 0;
        ActiveClashesCount = 0;
        TerritoryControlRatio = float.NaN;
        AirSuperiorityRatio = float.NaN;
        DefconLevel = 0;
        ActiveThreatWarning = "";
    }
}

internal static class CensusBag
{
    internal static void Apply(TacticalTheaterState s, in TheaterCensus c)
    {
        s.ContestedAirbaseCount = c.BasesContested;
        s.ActiveClashesCount = c.SectorsContested;
        s.TerritoryControlRatio = TheaterReadout.AlliedShare(c.SectorsFriendly, c.SectorsHostile);

        int air = c.AirFriendly + c.AirHostileTracked;
        s.AirSuperiorityRatio = c.AirFriendly >= 0 && c.AirHostileTracked >= 0 && air > 0 ? c.AirFriendly / (float)air : float.NaN;

        s.DefconLevel = c.Threat;
        s.ActiveThreatWarning = c.Threat == 0 ? "" : TheaterWords.Threat(c.Threat, c.ThreatWhy);
    }
}

internal static class TheaterReadout
{
    public static float AlliedShare(int friendly, int hostile)
    {
        if (friendly < 0 || hostile < 0) return float.NaN;
        long total = (long)friendly + hostile;
        return total == 0 ? float.NaN : friendly / (float)total;
    }

    public static string Percent(float ratio) => AvNum.PercentWhole(ratio);

    public static string Kilometres(float metres)
    {
        if (!float.IsFinite(metres)) return "—";
        return (Math.Max(0f, metres) / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km";
    }

    public static string Age(float seconds)
    {
        if (!float.IsFinite(seconds)) return "—";
        int value = (int)Math.Round(Math.Max(0f, seconds), MidpointRounding.AwayFromZero);
        if (value < 60) return value.ToString(CultureInfo.InvariantCulture) + "s";
        if (value < 3600) return (value / 60).ToString(CultureInfo.InvariantCulture) + "m";
        return (value / 3600).ToString(CultureInfo.InvariantCulture) + "h";
    }

    public static int KnownSites(bool ready, AirDefenceRing[] rings, int count)
    {
        if (!ready || rings == null) return -1;
        if (count > rings.Length) count = rings.Length;
        int sites = 0;
        for (int i = 0; i < count; i++)
        {
            bool counted = false;
            for (int j = 0; j < i && !counted; j++) counted = rings[j].SiteHash == rings[i].SiteHash;
            if (!counted) sites++;
        }
        return sites;
    }
}
