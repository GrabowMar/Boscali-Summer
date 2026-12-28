using System;

namespace BoscaliSummer.Core.State;

internal struct MissionDashboardStatus
{
    public string Name, Phase, Objective, Route, Detail;
    public bool Ready, HasScores, HasTimer;
    /// <summary>The mode draws its own score on the HUD.</summary>
    public bool OwnScoreboard;
    public float RemainingSeconds;
    public int Score0, Score1;
}

internal static class MapBuilds
{
    internal static Func<string> Catalog = () => "";
    internal static Func<string> Hosted = () => "";
    internal static Func<string, bool> HasRelief = _ => false;
    internal static Func<string, (int side, float width, float height, float seaLevel, ushort[] encoded)?> ReliefGrid = _ => null;

    internal static bool Mismatch(string hosted, string clientCatalog) =>
        !string.IsNullOrEmpty(hosted) && Array.IndexOf((clientCatalog ?? "").Split(','), hosted) < 0;

    internal static string NameOf(string entry)
    {
        int at = (entry ?? "").IndexOf(':');
        return at < 0 ? entry ?? "" : entry.Substring(0, at);
    }
}

/// <summary>Passes the running gamemode's status (phase, objective, scores, timer) to the HUD status panel, the mission prompt and the war economy.</summary>
internal static class MissionState
{
    public delegate bool DashboardReader(out MissionDashboardStatus status);

    private static DashboardReader dashboardReader;

    public static void BindDashboard(DashboardReader reader) => dashboardReader = reader;
    public static void UnbindDashboard() => dashboardReader = null;

    public static bool TryReadDashboard(out MissionDashboardStatus status)
    {
        if (dashboardReader != null) return dashboardReader(out status);
        status = default;
        return false;
    }

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        dashboardReader = null;
        MapBuilds.Catalog = () => "";
        MapBuilds.Hosted = () => "";
        MapBuilds.HasRelief = _ => false;
        MapBuilds.ReliefGrid = _ => null;
    }
}
