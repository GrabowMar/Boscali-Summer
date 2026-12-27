using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BoscaliSummer.Core.Diagnostics;

internal enum ExtensionHealthStatus : byte
{
    Loaded,
    Degraded,
    FailedInstall,
    FailedPatch,
    Disabled,
}

internal enum UnitHealthStatus : byte
{
    Loaded,
    Disabled,
    Failed,
}

internal readonly struct ExtensionHealthRecord
{
    public readonly string Id;
    public readonly string DisplayName;
    public readonly ExtensionHealthStatus Status;
    public readonly long InstallMs;
    public readonly long PatchMs;
    public readonly int PatchCount;
    public readonly int FailedPatchCount;
    public readonly int UnitCount;
    public readonly int PortCount;

    public ExtensionHealthRecord(
        string id,
        string displayName,
        ExtensionHealthStatus status,
        long installMs,
        long patchMs,
        int patchCount,
        int failedPatchCount,
        int unitCount,
        int portCount)
    {
        Id = id;
        DisplayName = displayName;
        Status = status;
        InstallMs = installMs;
        PatchMs = patchMs;
        PatchCount = patchCount;
        FailedPatchCount = failedPatchCount;
        UnitCount = unitCount;
        PortCount = portCount;
    }
}

internal readonly struct UnitHealthRecord
{
    public readonly string ExtensionId;
    public readonly string UnitId;
    public readonly UnitHealthStatus Status;
    public readonly long InstallMs;
    public readonly int PatchCount;

    public UnitHealthRecord(
        string extensionId,
        string unitId,
        UnitHealthStatus status,
        long installMs,
        int patchCount)
    {
        ExtensionId = extensionId;
        UnitId = unitId;
        Status = status;
        InstallMs = installMs;
        PatchCount = patchCount;
    }
}

internal readonly struct ExtensionReport
{
    public readonly ExtensionHealthRecord[] Extensions;
    public readonly UnitHealthRecord[] Units;
    public readonly StateChannelInfo[] Channels;
    public readonly StatePortInfo[] Ports;
    public readonly CoreLoopJobSnapshot[] Jobs;
    public readonly IssueSnapshot Warnings;
    public readonly IssueSnapshot PatchFailures;
    public readonly int TotalFaults;
    public readonly int BoundPorts;
    public readonly DiagnosticEvent[] RecentEvents;

    public ExtensionReport(
        ExtensionHealthRecord[] extensions,
        UnitHealthRecord[] units,
        StateChannelInfo[] channels,
        StatePortInfo[] ports,
        CoreLoopJobSnapshot[] jobs,
        IssueSnapshot warnings,
        IssueSnapshot patchFailures,
        int totalFaults,
        int boundPorts,
        DiagnosticEvent[] recentEvents = null)
    {
        Extensions = extensions ?? Array.Empty<ExtensionHealthRecord>();
        Units = units ?? Array.Empty<UnitHealthRecord>();
        Channels = channels ?? Array.Empty<StateChannelInfo>();
        Ports = ports ?? Array.Empty<StatePortInfo>();
        Jobs = jobs ?? Array.Empty<CoreLoopJobSnapshot>();
        Warnings = warnings;
        PatchFailures = patchFailures;
        TotalFaults = totalFaults;
        BoundPorts = boundPorts;
        RecentEvents = recentEvents ?? Array.Empty<DiagnosticEvent>();
    }
}

/// <summary>
/// Cross-subsystem health and profiling report kept separate from <c>Diagnostics.cs</c> so standalone diagnostic
/// tests remain free of <see cref="CoreLoop"/> and <see cref="StateHub"/> dependencies.
/// </summary>
internal static class ExtensionDiagnostics
{
    private static readonly object sync = new object();
    private static readonly List<ExtensionHealthRecord> extensions = new List<ExtensionHealthRecord>(16);
    private static readonly Dictionary<string, int> extensionIndex = new Dictionary<string, int>(16, StringComparer.Ordinal);
    private static readonly List<UnitHealthRecord> units = new List<UnitHealthRecord>(32);
    private static readonly Dictionary<string, int> unitIndex = new Dictionary<string, int>(32, StringComparer.Ordinal);

    public static void Reset()
    {
        lock (sync)
        {
            extensions.Clear();
            extensionIndex.Clear();
            units.Clear();
            unitIndex.Clear();
        }
    }

    public static void RecordExtension(
        string id,
        string displayName,
        ExtensionHealthStatus status,
        long installMs,
        long patchMs,
        int patchCount,
        int failedPatchCount,
        int unitCount,
        int portCount)
    {
        if (string.IsNullOrEmpty(id)) return;
        var record = new ExtensionHealthRecord(
            id, displayName ?? id, status, installMs, patchMs, patchCount, failedPatchCount, unitCount, portCount);
        lock (sync)
        {
            if (extensionIndex.TryGetValue(id, out int index))
                extensions[index] = record;
            else
            {
                extensionIndex[id] = extensions.Count;
                extensions.Add(record);
            }
        }
    }

    public static void RecordUnit(
        string extensionId,
        string unitId,
        UnitHealthStatus status,
        long installMs,
        int patchCount)
    {
        if (string.IsNullOrEmpty(extensionId) || string.IsNullOrEmpty(unitId)) return;
        string key = extensionId + "\0" + unitId;
        var record = new UnitHealthRecord(extensionId, unitId, status, installMs, patchCount);
        lock (sync)
        {
            if (unitIndex.TryGetValue(key, out int index))
                units[index] = record;
            else
            {
                unitIndex[key] = units.Count;
                units.Add(record);
            }
        }
    }

    internal static void MarkExtensionUnits(string extensionId, UnitHealthStatus status)
    {
        if (string.IsNullOrEmpty(extensionId)) return;
        lock (sync)
        {
            for (int i = 0; i < units.Count; i++)
            {
                UnitHealthRecord existing = units[i];
                if (!string.Equals(existing.ExtensionId, extensionId, StringComparison.Ordinal)) continue;
                if (status == UnitHealthStatus.Failed && existing.Status != UnitHealthStatus.Loaded) continue;
                units[i] = new UnitHealthRecord(
                    existing.ExtensionId, existing.UnitId, status, existing.InstallMs, existing.PatchCount);
            }
        }
    }

    public static ExtensionReport Capture(CoreLoop loop = null)
    {
        ExtensionHealthRecord[] extSnapshot;
        UnitHealthRecord[] unitSnapshot;
        lock (sync)
        {
            extSnapshot = extensions.Count == 0 ? Array.Empty<ExtensionHealthRecord>() : extensions.ToArray();
            unitSnapshot = units.Count == 0 ? Array.Empty<UnitHealthRecord>() : units.ToArray();
        }

        StateChannelInfo[] channels = StateHub.SnapshotChannels() ?? Array.Empty<StateChannelInfo>();
        StatePortInfo[] ports = StateHub.SnapshotPorts() ?? Array.Empty<StatePortInfo>();
        CoreLoop targetLoop = loop != null ? loop : CoreLoop.Live;
        CoreLoopJobSnapshot[] jobs = targetLoop != null
            ? (targetLoop.SnapshotJobs() ?? Array.Empty<CoreLoopJobSnapshot>())
            : Array.Empty<CoreLoopJobSnapshot>();
        IssueSnapshot warnings = ModLog.SnapshotWarnings();
        IssueSnapshot patchFailures = PatchGuard.Snapshot();

        int totalFaults = 0;
        for (int i = 0; i < jobs.Length; i++)
            totalFaults += jobs[i].Faults;

        int boundPorts = 0;
        for (int i = 0; i < ports.Length; i++)
            if (ports[i].Bound) boundPorts++;

        DiagnosticEvent[] recentEvents = DiagnosticTimeline.Snapshot(32) ?? Array.Empty<DiagnosticEvent>();

        return new ExtensionReport(
            extSnapshot, unitSnapshot, channels, ports, jobs, warnings, patchFailures, totalFaults, boundPorts, recentEvents);
    }

    public static string FormatSummaryLine(in ExtensionReport report)
    {
        int loaded = 0, degraded = 0, failed = 0, disabled = 0;
        ExtensionHealthRecord[] exts = report.Extensions ?? Array.Empty<ExtensionHealthRecord>();
        for (int i = 0; i < exts.Length; i++)
        {
            switch (exts[i].Status)
            {
                case ExtensionHealthStatus.Loaded: loaded++; break;
                case ExtensionHealthStatus.Degraded: degraded++; break;
                case ExtensionHealthStatus.FailedInstall:
                case ExtensionHealthStatus.FailedPatch: failed++; break;
                case ExtensionHealthStatus.Disabled: disabled++; break;
            }
        }

        int unitCount = report.Units?.Length ?? 0;
        int channelCount = report.Channels?.Length ?? 0;
        int portCount = report.Ports?.Length ?? 0;
        int jobCount = report.Jobs?.Length ?? 0;

        return "Extensions: " + loaded + " loaded (" + degraded + " degraded, " + failed + " failed, " +
            disabled + " disabled), " + unitCount + " units, " + channelCount + " state channels, " +
            report.BoundPorts + "/" + portCount + " ports bound, " + jobCount + " jobs, " +
            report.TotalFaults + " job faults, " + report.Warnings.Sites + " warn sites, " +
            report.PatchFailures.Sites + " patch-guard sites.";
    }

    public static string Format(in ExtensionReport report)
    {
        var sb = new StringBuilder(512);
        sb.Append(FormatSummaryLine(in report));

        ExtensionHealthRecord[] exts = Clone(report.Extensions);
        Array.Sort(exts, (a, b) => string.CompareOrdinal(a.Id, b.Id));
        for (int i = 0; i < exts.Length; i++)
        {
            ExtensionHealthRecord e = exts[i];
            sb.Append('\n').Append("  [").Append(e.Status).Append("] ").Append(e.Id)
              .Append(" (").Append(e.DisplayName).Append(") install=").Append(e.InstallMs)
              .Append("ms patch=").Append(e.PatchMs).Append("ms patches=").Append(e.PatchCount)
              .Append('/').Append(e.FailedPatchCount).Append(" units=").Append(e.UnitCount)
              .Append(" ports=").Append(e.PortCount);
        }

        UnitHealthRecord[] unitList = Clone(report.Units);
        Array.Sort(unitList, (a, b) =>
        {
            int cmp = string.CompareOrdinal(a.ExtensionId, b.ExtensionId);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.UnitId, b.UnitId);
        });
        for (int i = 0; i < unitList.Length; i++)
        {
            UnitHealthRecord u = unitList[i];
            sb.Append('\n').Append("  unit [").Append(u.Status).Append("] ").Append(u.ExtensionId)
              .Append('/').Append(u.UnitId).Append(" install=").Append(u.InstallMs)
              .Append("ms patches=").Append(u.PatchCount);
        }

        StatePortInfo[] ports = Clone(report.Ports);
        Array.Sort(ports, (a, b) => string.CompareOrdinal(a.Name, b.Name));
        for (int i = 0; i < ports.Length; i++)
        {
            StatePortInfo p = ports[i];
            sb.Append('\n').Append("  port ").Append(p.Name).Append(' ')
              .Append(p.Bound ? "bound" : "unbound")
              .Append(" contract=").Append(p.ContractType ?? string.Empty)
              .Append(" provider=").Append(p.ProviderName ?? string.Empty);
        }

        CoreLoopJobSnapshot[] jobs = Clone(report.Jobs);
        Array.Sort(jobs, (a, b) =>
        {
            int faultsCmp = b.Faults.CompareTo(a.Faults);
            if (faultsCmp != 0) return faultsCmp;
            int timeCmp = b.TotalMs.CompareTo(a.TotalMs);
            if (timeCmp != 0) return timeCmp;
            return string.CompareOrdinal(a.ReportKey, b.ReportKey);
        });
        for (int i = 0; i < jobs.Length; i++)
        {
            CoreLoopJobSnapshot j = jobs[i];
            sb.Append('\n').Append("  job ").Append(j.ReportKey).Append(" [").Append(j.ModuleId)
              .Append("] calls=").Append(j.Calls)
              .Append(" total=").Append(j.TotalMs.ToString("0.000", CultureInfo.InvariantCulture))
              .Append("ms max=").Append(j.MaxMs.ToString("0.000", CultureInfo.InvariantCulture))
              .Append("ms faults=").Append(j.Faults);
        }

        if (!report.Warnings.IsEmpty)
            sb.Append('\n').Append("  ").Append(report.Warnings.Format("warnings"));
        if (!report.PatchFailures.IsEmpty)
            sb.Append('\n').Append("  ").Append(report.PatchFailures.Format("patch failures"));

        if (report.RecentEvents != null && report.RecentEvents.Length > 0)
        {
            sb.Append('\n').Append("  Recent Timeline (").Append(report.RecentEvents.Length).Append("):");
            for (int i = 0; i < report.RecentEvents.Length; i++)
            {
                DiagnosticEvent ev = report.RecentEvents[i];
                sb.Append('\n').Append("    #").Append(ev.Sequence)
                  .Append(" +").Append(ev.UptimeS.ToString("0.000", CultureInfo.InvariantCulture)).Append("s ")
                  .Append(ev.Kind).Append(' ').Append(ev.Subject ?? string.Empty);
                if (!string.IsNullOrEmpty(ev.Detail))
                    sb.Append(" (").Append(ev.Detail).Append(')');
            }
        }

        return sb.ToString();
    }

    private static T[] Clone<T>(T[] source)
    {
        if (source == null || source.Length == 0) return Array.Empty<T>();
        var copy = new T[source.Length];
        Array.Copy(source, copy, source.Length);
        return copy;
    }
}
