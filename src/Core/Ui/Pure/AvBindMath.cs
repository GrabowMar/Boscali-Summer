using System;
using System.Globalization;

namespace BoscaliSummer.Core.Ui.Pure;

public struct DirtyKey
{
    private bool valid;
    private ulong hash;

    public bool Changed(ulong nextHash)
    {
        if (valid && hash == nextHash) return false;
        valid = true;
        hash = nextHash;
        return true;
    }

    public bool Changed(int a) => Changed((ulong)(uint)a);

    public bool Changed(int a, int b) => Changed(((ulong)(uint)a << 32) | (uint)b);

    public void Reset()
    {
        valid = false;
        hash = 0;
    }
}

/// <summary>
/// Pure maths that lets displays skip needless redraws: rounds readings to steps, hashes text, and writes integers,
/// decimals and clock times into a buffer without garbage.
/// </summary>
public static class AvBindMath
{
    public const int InvalidQuantized = int.MinValue;

    public static int QuantizeStep(float v, float step)
    {
        if (float.IsNaN(v) || float.IsInfinity(v)) return InvalidQuantized;
        double scaled = step > 0f ? (double)v / step : v;
        if (double.IsNaN(scaled) || double.IsInfinity(scaled)) return InvalidQuantized;
        double rounded = System.Math.Round(scaled, MidpointRounding.AwayFromZero);
        if (rounded <= int.MinValue + 1) return int.MinValue + 1;
        if (rounded >= int.MaxValue) return int.MaxValue;
        return (int)rounded;
    }

    public static int QuantizeTenths(float seconds) => QuantizeStep(seconds, 0.1f);

    public static int QuantizeInt(float v) => QuantizeStep(v, 1f);

    public static ulong HashChars(char[] buf, int len) => HashChars(buf, 0, len);

    public static ulong HashChars(char[] buf, int offset, int len)
    {
        if (buf == null || len <= 0 || offset < 0 || offset >= buf.Length) return 14695981039346656037UL;
        int avail = buf.Length - offset;
        int n = len < avail ? len : avail;
        ulong h = 14695981039346656037UL;
        for (int i = 0; i < n; i++)
        {
            h ^= buf[offset + i];
            h *= 1099511628211UL;
        }
        return h;
    }

    public static int FormatInt(Span<char> dst, int value)
    {
        if (dst.Length == 0) return 0;
        if (value.TryFormat(dst, out int written, default, CultureInfo.InvariantCulture))
            return written;
        return WriteDash(dst);
    }

    public static int FormatFixed(Span<char> dst, float value, int decimals)
    {
        if (dst.Length == 0) return 0;
        if (float.IsNaN(value) || float.IsInfinity(value)) return WriteDash(dst);
        int d = decimals < 0 ? 0 : decimals > 3 ? 3 : decimals;
        string fmt = d == 0 ? "F0" : d == 1 ? "F1" : d == 2 ? "F2" : "F3";
        if (value.TryFormat(dst, out int written, fmt, CultureInfo.InvariantCulture))
            return written;
        return WriteDash(dst);
    }

    public static int FormatClock(Span<char> dst, float seconds)
    {
        if (dst.Length < 5) return 0;
        if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f)
        {
            "--:--".AsSpan().CopyTo(dst);
            return 5;
        }

        long total = (long)System.Math.Floor(seconds);
        long h = total / 3600;
        int m = (int)((total / 60) % 60);
        int s = (int)(total % 60);

        int at = 0;
        if (h > 0)
        {
            if (!h.TryFormat(dst, out int hw, default, CultureInfo.InvariantCulture)) return WriteDash(dst);
            at += hw;
            if (at + 6 > dst.Length) return at;
            dst[at++] = ':';
            dst[at++] = (char)('0' + (m / 10));
            dst[at++] = (char)('0' + (m % 10));
        }
        else
        {
            if (!m.TryFormat(dst, out int mw, default, CultureInfo.InvariantCulture)) return WriteDash(dst);
            at += mw;
            if (at + 3 > dst.Length) return at;
        }

        dst[at++] = ':';
        dst[at++] = (char)('0' + (s / 10));
        dst[at++] = (char)('0' + (s % 10));
        return at;
    }

    private static int WriteDash(Span<char> dst)
    {
        if (dst.Length < 2)
        {
            if (dst.Length == 1) { dst[0] = '-'; return 1; }
            return 0;
        }
        dst[0] = '-';
        dst[1] = '-';
        return 2;
    }
}
