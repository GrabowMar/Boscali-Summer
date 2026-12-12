using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace BoscaliSummer.Core.Diagnostics;

internal static class AdaptiveBudgetReport
{
    public static bool Enabled;
    public static bool Reduced;
    public static float LastAverageMs;
    public static float LastFps;
}

internal static class CapabilityReport
{
    public static void Log()
    {
        Plugin.Logger.LogInfo(
            "Capabilities: " +
            $"MapBuildingHP={GameAccess.MapBuildingHitPointsAvailable}, " +
            $"SetIndex={GameAccess.MapBuildingSetBuildingsAvailable}, " +
            $"RadioMFD={GameAccess.MfdAvailable}, " +
            $"MusicOwnership={GameAccess.MusicSourcesAvailable}, " +
            $"SquadWingCommandApi={WingRosterState.SquadAvailable}.");
        Plugin.Logger.LogInfo(
            "Wing Command API: squad " +
            (WingRosterState.SquadAvailable ? "OK" : WingRosterState.SquadUnavailableReason) + ".");
    }
}

internal sealed class DiagnosticSettings
{
    public readonly ConfigEntry<bool> VerboseLogging;
    public readonly ConfigEntry<bool> BypassRequirements;
    public readonly ConfigEntry<bool> DisableOpsCooldowns;

    public DiagnosticSettings(ConfigFile config)
    {
        VerboseLogging = config.Bind("Debug", "VerboseLogging", false,
            "Log bounded runtime diagnostics and individual feature events. " +
            "Client-local: affects this machine's log only.");
        BypassRequirements = config.Bind("Debug", "BypassRequirements", false,
            "TESTING AID, NOT A PLAY MODE. Grants every authorization for free, clears every " +
            "OPS tier and mastery for your base, and charges no allocation, so the authorization " +
            "board shows FREE and no point is ever spent. Leave this false for normal play. " +
            "Host-authoritative: on a server, only the host's value decides what is allowed.");
        DisableOpsCooldowns = config.Bind("Debug", "DisableOpsCooldowns", false,
            "DEBUG CHEAT: Disable loading times (cooldowns) between abilities in OPS, " +
            "allowing consecutive support requests without waiting. " +
            "Host-authoritative: on a server, only the host's value decides what is allowed.");
    }
}

internal static class ModLog
{
    private const int MaxWarnKeys = 256;
    private static readonly HashSet<string> warnedKeys = new HashSet<string>(StringComparer.Ordinal);
    private static bool warnCapLogged;

    public static ManualLogSource For(ManualLogSource root, string tag)
    {
        var source = new ManualLogSource(root.SourceName + "/" + tag);
        source.LogEvent += (_, e) => root.Log(e.Level, LogTag.Format(tag, e.Data?.ToString()));
        return source;
    }

    public static void WarnOnce(string key, Exception ex)
    {
        if (!TryAcquireWarnKey(key)) return;
        string detail = ex != null ? ex.GetType().Name + ": " + ex.Message : "unknown error";
        Plugin.Logger?.LogWarning("[" + key + "] " + detail);
    }

    public static void WarnOnce(string key, string message)
    {
        if (!TryAcquireWarnKey(key)) return;
        Plugin.Logger?.LogWarning("[" + key + "] " + (message ?? string.Empty));
    }

    private static bool TryAcquireWarnKey(string key)
    {
        if (string.IsNullOrEmpty(key)) return false;
        lock (warnedKeys)
        {
            if (warnedKeys.Contains(key)) return false;
            if (warnedKeys.Count >= MaxWarnKeys)
            {
                if (!warnCapLogged)
                {
                    warnCapLogged = true;
                    Plugin.Logger?.LogWarning("[ModLog] WarnOnce key cap (" + MaxWarnKeys + ") reached; further unique warning keys suppressed.");
                }
                return false;
            }
            return warnedKeys.Add(key);
        }
    }
}

internal static class PatchGuard
{
    private const int MaxSites = 256;
    private static readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);

    public static void Report(string site, Exception error)
    {
        if (string.IsNullOrEmpty(site)) return;
        bool first;
        lock (reported)
            first = reported.Count < MaxSites && reported.Add(site);
        if (first)
            Plugin.Logger?.LogWarning(
                "[" + site + "] patch body failed; further reports from this site are suppressed: " + error);
    }
}
