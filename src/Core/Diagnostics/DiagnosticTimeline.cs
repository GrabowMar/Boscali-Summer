using System;
using System.Diagnostics;

namespace BoscaliSummer.Core.Diagnostics;

internal enum DiagnosticEventKind : byte
{
    ModuleLoaded,
    ModuleDegraded,
    ModuleUnloaded,
    ModuleFailed,
    UnitLoaded,
    UnitFailed,
    ProfileChanged,
    SceneReset,
    PortBound,
    PortUnbound,
    PortOverwritten,
    JobFault,
}

internal readonly struct DiagnosticEvent
{
    public readonly long Sequence;
    public readonly float UptimeS;
    public readonly DiagnosticEventKind Kind;
    public readonly string Subject;
    public readonly string Detail;

    public DiagnosticEvent(
        long sequence,
        float uptimeS,
        DiagnosticEventKind kind,
        string subject,
        string detail)
    {
        Sequence = sequence;
        UptimeS = uptimeS;
        Kind = kind;
        Subject = subject;
        Detail = detail;
    }
}

/// <summary>
/// Fixed-capacity thread-safe ring buffer recording recent lifecycle, port, profile, and first-fault events
/// with zero heap allocation on steady-state <see cref="Record"/> calls and no Unity <c>Time</c> dependency.
/// </summary>
internal static class DiagnosticTimeline
{
    public const int Capacity = 128;

    private static readonly object sync = new object();
    private static readonly DiagnosticEvent[] ring = new DiagnosticEvent[Capacity];
    private static readonly long startTimestamp = Stopwatch.GetTimestamp();
    private static readonly double ticksToSeconds = 1.0 / Stopwatch.Frequency;
    private static int head;
    private static int count;
    private static long nextSequence = 1;

    public static int Count
    {
        get
        {
            lock (sync) return count;
        }
    }

    public static void Record(DiagnosticEventKind kind, string subject, string detail = null)
    {
        try
        {
            string safeSubject = subject ?? string.Empty;
            string safeDetail = detail ?? string.Empty;
            lock (sync)
            {
                double elapsed = (Stopwatch.GetTimestamp() - startTimestamp) * ticksToSeconds;
                float uptimeS = elapsed > 0.0 ? (float)elapsed : 0f;
                ring[head] = new DiagnosticEvent(nextSequence++, uptimeS, kind, safeSubject, safeDetail);
                head = (head + 1) % Capacity;
                if (count < Capacity) count++;
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report("DiagnosticTimeline.Record", ex);
        }
    }

    public static DiagnosticEvent[] Snapshot(int maxCount = 32)
    {
        if (maxCount <= 0) return Array.Empty<DiagnosticEvent>();
        lock (sync)
        {
            if (count == 0) return Array.Empty<DiagnosticEvent>();
            int take = maxCount < count ? maxCount : count;
            var result = new DiagnosticEvent[take];
            int start = (head - take + Capacity) % Capacity;
            for (int i = 0; i < take; i++)
                result[i] = ring[(start + i) % Capacity];
            return result;
        }
    }

    public static void Clear()
    {
        lock (sync)
        {
            Array.Clear(ring, 0, ring.Length);
            head = 0;
            count = 0;
            nextSequence = 1;
        }
    }
}
