using System;
using System.Text;

namespace BoscaliSummer.Core.Ui.Pure;

/// <summary>
/// Fixed-size ring buffer tracking recent frame times and computing 1% low FPS without heap allocation.
/// </summary>
public sealed class FrameTimeRing
{
    public const int DefaultCapacity = 240;

    private readonly double[] samples;
    private readonly double[] scratch;
    private int head;
    private int count;

    public int Count => count;
    public int Capacity => samples.Length;

    public FrameTimeRing(int capacity = DefaultCapacity)
    {
        int cap = capacity > 0 ? capacity : DefaultCapacity;
        samples = new double[cap];
        scratch = new double[cap];
    }

    public void Push(double frameMs)
    {
        if (double.IsNaN(frameMs) || double.IsInfinity(frameMs) || frameMs <= 0.0) return;
        samples[head] = frameMs;
        head++;
        if (head >= samples.Length) head = 0;
        if (count < samples.Length) count++;
    }

    public void Reset()
    {
        head = 0;
        count = 0;
    }

    public double OnePercentLowFps()
    {
        if (count == 0) return 0.0;
        Array.Copy(samples, 0, scratch, 0, count);
        Array.Sort(scratch, 0, count);
        int worstCount = System.Math.Max(1, (count + 99) / 100);
        int start = count - worstCount;
        double sum = 0.0;
        for (int i = start; i < count; i++) sum += scratch[i];
        double avgWorstMs = sum / worstCount;
        return avgWorstMs > 0.0 ? 1000.0 / avgWorstMs : 0.0;
    }
}

/// <summary>
/// Value snapshot displayed in the Performance panel live telemetry strip.
/// </summary>
public readonly struct PerfTelemetrySnapshot
{
    public const double HighVramFraction = 0.85;

    public readonly double CpuMs;
    public readonly double GpuMs;
    public readonly ulong VramUsedBytes;
    public readonly ulong VramBudgetBytes;
    public readonly double Low1Fps;

    public PerfTelemetrySnapshot(double cpuMs, double gpuMs, ulong vramUsedBytes, ulong vramBudgetBytes, double low1Fps)
    {
        CpuMs = cpuMs;
        GpuMs = gpuMs;
        VramUsedBytes = vramUsedBytes;
        VramBudgetBytes = vramBudgetBytes;
        Low1Fps = low1Fps;
    }

    public bool HasVram => VramBudgetBytes > 0UL;

    public int VramPercent
    {
        get
        {
            if (VramBudgetBytes == 0UL) return -1;
            double pct = (double)VramUsedBytes * 100.0 / VramBudgetBytes;
            if (double.IsNaN(pct) || double.IsInfinity(pct)) return -1;
            return (int)System.Math.Min(999.0, System.Math.Max(0.0, System.Math.Round(pct, MidpointRounding.AwayFromZero)));
        }
    }

    public bool IsVramHigh => VramBudgetBytes > 0UL && (double)VramUsedBytes / VramBudgetBytes > HighVramFraction;

    public bool RoughlyEquals(in PerfTelemetrySnapshot other) =>
        RoundTenths(CpuMs) == RoundTenths(other.CpuMs) &&
        RoundTenths(GpuMs) == RoundTenths(other.GpuMs) &&
        RoundTenths(VramUsedBytes / PerfTelemetryFormat.BytesPerGiB) == RoundTenths(other.VramUsedBytes / PerfTelemetryFormat.BytesPerGiB) &&
        RoundTenths(VramBudgetBytes / PerfTelemetryFormat.BytesPerGiB) == RoundTenths(other.VramBudgetBytes / PerfTelemetryFormat.BytesPerGiB) &&
        VramPercent == other.VramPercent &&
        RoundWhole(Low1Fps) == RoundWhole(other.Low1Fps);

    private static long RoundTenths(double v) =>
        double.IsNaN(v) || double.IsInfinity(v) || v <= 0.0 ? -1L : (long)System.Math.Round(v * 10.0, MidpointRounding.AwayFromZero);

    private static long RoundWhole(double v) =>
        double.IsNaN(v) || double.IsInfinity(v) || v <= 0.0 ? -1L : (long)System.Math.Round(v, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Allocation-free formatter for the Performance panel telemetry strip using a caller-owned <see cref="StringBuilder"/>.
/// </summary>
public static class PerfTelemetryFormat
{
    public const double BytesPerGiB = 1024.0 * 1024.0 * 1024.0;

    public static void Append(
        StringBuilder sb,
        in PerfTelemetrySnapshot snap,
        string cpuLabel = "CPU ",
        string gpuLabel = " \u00b7 GPU ",
        string vramLabel = " \u00b7 VRAM ",
        string lowLabel = " \u00b7 1% low ",
        string msUnit = " ms",
        string gbMid = " GB (",
        string pctEnd = "%)",
        string fpsUnit = " FPS")
    {
        if (sb == null) return;
        sb.Clear();
        sb.Append(cpuLabel);
        AppendTenthsOrDash(sb, snap.CpuMs);
        sb.Append(msUnit);

        sb.Append(gpuLabel);
        AppendTenthsOrDash(sb, snap.GpuMs);
        sb.Append(msUnit);

        if (snap.HasVram)
        {
            sb.Append(vramLabel);
            AppendTenths(sb, snap.VramUsedBytes / BytesPerGiB);
            sb.Append('/');
            AppendTenths(sb, snap.VramBudgetBytes / BytesPerGiB);
            sb.Append(gbMid);
            AppendUInt(sb, (ulong)System.Math.Max(0, snap.VramPercent));
            sb.Append(pctEnd);
        }

        sb.Append(lowLabel);
        AppendWholeOrDash(sb, snap.Low1Fps);
        sb.Append(fpsUnit);
    }

    private static void AppendTenthsOrDash(StringBuilder sb, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0)
        {
            sb.Append("--");
            return;
        }
        AppendTenths(sb, value);
    }

    private static void AppendTenths(StringBuilder sb, double value)
    {
        long scaled = (long)System.Math.Round(System.Math.Max(0.0, value) * 10.0, MidpointRounding.AwayFromZero);
        AppendUInt(sb, (ulong)(scaled / 10L));
        sb.Append('.');
        sb.Append((char)('0' + (scaled % 10L)));
    }

    private static void AppendWholeOrDash(StringBuilder sb, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0)
        {
            sb.Append("--");
            return;
        }
        long whole = (long)System.Math.Round(value, MidpointRounding.AwayFromZero);
        AppendUInt(sb, (ulong)System.Math.Max(0L, whole));
    }

    private static void AppendUInt(StringBuilder sb, ulong value)
    {
        if (value == 0UL)
        {
            sb.Append('0');
            return;
        }
        ulong div = 1UL;
        while (value / div >= 10UL) div *= 10UL;
        while (div > 0UL)
        {
            sb.Append((char)('0' + (value / div)));
            value %= div;
            div /= 10UL;
        }
    }
}
