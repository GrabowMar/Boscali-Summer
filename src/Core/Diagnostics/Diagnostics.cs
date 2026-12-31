using System;
using System.Collections.Generic;
using System.Reflection;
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
        if (Plugin.Logger == null) return;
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

internal readonly struct IssueSnapshot
{
    public readonly int Sites;
    public readonly long Repeats;
    public readonly long Overflow;
    public readonly string MostFrequent;
    public readonly int Peak;

    public IssueSnapshot(int sites, long repeats, long overflow, string mostFrequent, int peak)
    {
        Sites = sites;
        Repeats = repeats;
        Overflow = overflow;
        MostFrequent = mostFrequent;
        Peak = peak;
    }

    public bool IsEmpty => Sites == 0 && Repeats == 0 && Overflow == 0;

    public string Format(string category) =>
        $"[Diagnostics] {category} sites={Sites} repeats={Repeats} overLimit={Overflow} mostFrequent={MostFrequent} count={Peak}";
}

// Limit memory and log volume even when a patch faults on every rendered frame.
// Count inside the lock. Never call a BepInEx listener while holding it.
internal sealed class IssueCounts
{
    internal const int Limit = 256;
    private readonly Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
    private long overflow, repeated;
    private string mostFrequent;
    private int peak;

    // 0 suppresses the event, -1 announces the capacity limit exactly once.
    internal int Record(string site)
    {
        if (string.IsNullOrEmpty(site)) return 0;
        lock (counts)
        {
            if (!counts.TryGetValue(site, out int n) && counts.Count >= Limit)
                return ++overflow == 1 ? -1 : 0;
            if (n != 0) repeated++;
            if (n == int.MaxValue) return 0;
            counts[site] = ++n;
            if (n > peak) { mostFrequent = site; peak = n; }
            return n;
        }
    }

    internal IssueSnapshot Snapshot()
    {
        lock (counts)
        {
            return new IssueSnapshot(counts.Count, repeated, overflow, mostFrequent, peak);
        }
    }

    internal string Drain(string category)
    {
        lock (counts)
        {
            string summary = repeated == 0 && overflow == 0 ? null :
                $"[Diagnostics] {category} sites={counts.Count} repeats={repeated} overLimit={overflow} mostFrequent={mostFrequent} count={peak}";
            counts.Clear();
            overflow = repeated = peak = 0;
            mostFrequent = null;
            return summary;
        }
    }
}

internal static class ModLog
{
    private static readonly IssueCounts warnings = new IssueCounts();
    private static readonly FieldInfo ManualLogEventField =
        typeof(ManualLogSource).GetField("LogEvent", BindingFlags.Instance | BindingFlags.NonPublic);

    public static ManualLogSource For(ManualLogSource root, string tag)
    {
        var source = new ManualLogSource(root.SourceName + "/" + tag);
        source.LogEvent += (_, e) =>
        {
            if (e == null || !HasListeners(root)) return;
            string message = e.Data as string ?? e.Data?.ToString();
            root.Log(e.Level, LogTag.Format(tag, message));
        };
        return source;
    }

    private static bool HasListeners(ManualLogSource root)
    {
        if (root == null) return false;
        if (ManualLogEventField == null) return true;
        var handlers = ManualLogEventField.GetValue(root) as EventHandler<LogEventArgs>;
        if (handlers == null) return false;
        ICollection<ILogListener> listeners = BepInEx.Logging.Logger.Listeners;
        if (listeners != null && listeners.Count > 0) return true;
        // When global BepInEx listeners are absent, still forward to direct subscribers (e.g. unit tests).
        return handlers.Target != null || handlers.Method.DeclaringType != typeof(BepInEx.Logging.Logger);
    }

    public static void WarnOnce(string key, Exception ex)
    {
        if (!TryAcquireWarnKey(key)) return;
        Plugin.Logger?.LogWarning("[" + key + "] " + (ex?.ToString() ?? "unknown error"));
    }

    public static void WarnOnce(string key, string message)
    {
        if (!TryAcquireWarnKey(key)) return;
        Plugin.Logger?.LogWarning("[" + key + "] " + (message ?? string.Empty));
    }

    private static bool TryAcquireWarnKey(string key)
    {
        int count = warnings.Record(key);
        if (count < 0) Plugin.Logger?.LogWarning($"[ModLog] Warning limit reached ({IssueCounts.Limit} distinct keys).");
        return count == 1;
    }

    internal static IssueSnapshot SnapshotWarnings() => warnings.Snapshot();

    internal static void EndMission()
    {
        string warningSummary = warnings.Drain("warnings");
        string patchSummary = PatchGuard.Drain();
        if (warningSummary != null) Plugin.Logger?.LogInfo(warningSummary);
        if (patchSummary != null) Plugin.Logger?.LogWarning(patchSummary);
    }
}

internal static class PatchGuard
{
    private static readonly IssueCounts failures = new IssueCounts();

    internal static IssueSnapshot Snapshot() => failures.Snapshot();

    internal static string Drain() => failures.Drain("patch failures");

    public static void Report(string site, Exception error)
    {
        int count = failures.Record(site);
        if (count < 0)
            Plugin.Logger?.LogWarning($"[PatchGuard] Patch failure limit reached ({IssueCounts.Limit} distinct sites).");
        else if (count == 1)
            Plugin.Logger?.LogWarning("[" + site + "] patch body failed (first occurrence) " + (error?.ToString() ?? "unknown error"));
        else if (count == 10 || count == 100 || count == 1000 || count == 10000)
            Plugin.Logger?.LogWarning($"[{site}] patch body failed {count} times ({error?.GetType().Name ?? "unknown error"})");
    }
}
