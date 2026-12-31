using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal readonly struct ScopePalette
{
    // Dark green-black backing tones matching the visor shade, not navy.
    public static readonly Rgba PlateColor = new Rgba(0.020f, 0.051f, 0.031f), BgColor = new Rgba(0.008f, 0.024f, 0.014f);

    public const float HiLift = HudInk.HiLift;

    private readonly Rgba ink, hi, dim, amber, red;

    public ScopePalette(Rgba ink, Rgba amber, Rgba red)
    {
        this.ink = ink.WithAlpha(1f);
        this.amber = amber.WithAlpha(1f);
        this.red = red.WithAlpha(1f);
        hi = HudInk.Lift(this.ink, HiLift);
        dim = this.ink.WithAlpha(HudInk.DimText);
    }

    public Rgba Of(ScopeTone tone, float alpha = 1f)
    {
        Rgba c;
        switch (tone)
        {
            case ScopeTone.Hi: c = hi; break;
            case ScopeTone.Dim:
            case ScopeTone.Faint: c = dim; break;
            case ScopeTone.Amber: c = amber; break;
            case ScopeTone.Red: c = red; break;
            case ScopeTone.Plate: c = PlateColor; break;
            case ScopeTone.Bg: c = BgColor; break;
            case ScopeTone.White: c = new Rgba(1f, 1f, 1f); break;
            default: c = ink; break;
        }
        return alpha >= 1f ? c : c.WithAlpha(c.A * (alpha < 0f ? 0f : alpha));
    }
}

internal static class ScopeStr
{
    public const int IntCache = 10000;

    private static readonly string[] Ints = new string[IntCache];
    private static readonly string[] Pcts = new string[101];
    private static readonly char[] Scratch = new char[128];

    private static readonly string[] SpeedUnits = { "KM/H", "KT" }, SpeedUnitsSp = { " KM/H", " KT" };

    public static string SpeedUnit(AvUnits units) => SpeedUnits[units == AvUnits.Imperial ? 1 : 0];

    public static string SpeedUnitSp(AvUnits units) => SpeedUnitsSp[units == AvUnits.Imperial ? 1 : 0];

    public static ReadOnlySpan<char> Elapsed(int seconds)
    {
        int n = Put(0, MfdStrings.Scope.T);
        if (seconds >= 3600)
        {
            n = PutInt(n, seconds / 3600);
            Scratch[n++] = ':';
        }
        int minutes = seconds / 60 % 60;
        if (minutes < 10) Scratch[n++] = '0';
        n = PutInt(n, minutes);
        Scratch[n++] = ':';
        if (seconds % 60 < 10) Scratch[n++] = '0';
        n = PutInt(n, seconds % 60);
        return new ReadOnlySpan<char>(Scratch, 0, n);
    }

    public static string Int(int n)
    {
        if ((uint)n >= Ints.Length) return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Ints[n] ?? (Ints[n] = n.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public static string Pct(int n)
    {
        n = n < 0 ? 0 : n > 100 ? 100 : n;
        return Pcts[n] ?? (Pcts[n] = n + "%");
    }

    public static ReadOnlySpan<char> Cat(string a, string b, string c)
    {
        int n = Put(0, a);
        n = Put(n, b);
        n = Put(n, c);
        return new ReadOnlySpan<char>(Scratch, 0, n);
    }

    public static ReadOnlySpan<char> Cat(string a, int value) => Cat(a, value, null);

    public static ReadOnlySpan<char> Cat(string a, int value, string b)
    {
        int n = Put(0, a);
        n = PutInt(n, value);
        n = Put(n, b);
        return new ReadOnlySpan<char>(Scratch, 0, n);
    }

    public static ReadOnlySpan<char> Cat(string a, double value, int decimals, string b, bool plus = false)
    {
        int n = Put(0, a);
        n = AvNumFormat.Write(Scratch, n, value, decimals, plus);
        n = Put(n, b);
        return new ReadOnlySpan<char>(Scratch, 0, n);
    }

    public static ReadOnlySpan<char> Cat(string a, int v1, string sep, int v2, string b)
    {
        int n = Put(0, a);
        n = PutInt(n, v1);
        n = Put(n, sep);
        n = PutInt(n, v2);
        n = Put(n, b);
        return new ReadOnlySpan<char>(Scratch, 0, n);
    }

    public static ReadOnlySpan<char> Distance(string name, float metres, AvUnits units, int maxChars, bool wholeWords = false)
    {
        int dist = AvUnitTable.DistanceReading(Scratch, 100, metres, units) - 100;
        int room = maxChars - dist - 1, n = 0;
        if (!string.IsNullOrEmpty(name) && room >= 3 && wholeWords)
        {
            n = ThreatMath.TagName(name, new Span<char>(Scratch, 0, room), room);
            for (int i = 0; i < n; i++) Scratch[i] = char.ToUpperInvariant(Scratch[i]);
        }
        else if (!string.IsNullOrEmpty(name) && room >= 3)
        {
            int a = 0, b = name.Length;
            while (a < b && char.IsWhiteSpace(name[a])) a++;
            while (b > a && char.IsWhiteSpace(name[b - 1])) b--;
            bool cut = b - a > room;
            n = cut ? room - 2 : b - a;
            for (int i = 0; i < n; i++) Scratch[i] = char.ToUpperInvariant(name[a + i]);
            // The HUD font has no ellipsis.
            if (cut) Scratch[n++] = Scratch[n++] = '.';
        }
        if (n > 0) Scratch[n++] = ' ';
        Array.Copy(Scratch, 100, Scratch, n, dist);
        return new ReadOnlySpan<char>(Scratch, 0, n + dist);
    }

    private static int Put(int at, string s)
    {
        if (string.IsNullOrEmpty(s)) return at;
        int len = Math.Min(s.Length, Scratch.Length - at);
        s.CopyTo(0, Scratch, at, len);
        return at + len;
    }

    private static int PutInt(int at, int value)
    {
        if (at >= Scratch.Length - 11) return at;
        if (value < 0) { Scratch[at++] = '-'; value = -value; }
        int start = at;
        do { Scratch[at++] = (char)('0' + value % 10); value /= 10; } while (value > 0);
        Array.Reverse(Scratch, start, at - start);
        return at;
    }
}

internal static class GaugeRow
{
    public const int Slots = 4;

    public static int Merge(GaugeSpec[] page, int pageCount, GaugeSpec[] registered, int registeredCount, GaugeSpec[] into)
    {
        int n = 0;
        for (int i = 0; i < pageCount && n < Slots && n < into.Length; i++) into[n++] = page[i];
        int pageEnd = n;
        ulong taken = 0;
        while (n < Slots && n < into.Length)
        {
            int best = -1;
            for (int i = 0; i < registeredCount && i < 64; i++)
            {
                if ((taken & (1UL << i)) != 0) continue;
                if (best < 0 || registered[i].Rank > registered[best].Rank) best = i;
            }
            if (best < 0) break;
            taken |= 1UL << best;
            bool dup = false;
            for (int k = 0; k < pageEnd; k++) if (into[k].Id == registered[best].Id) dup = true;
            if (!dup) into[n++] = registered[best];
        }
        return n;
    }
}

internal struct CornerFurniture
{
    public float X0, Y0, X1, Y1, Arm;
    public bool Both;

    public readonly bool Present => Arm >= 2f && Y1 > Y0;
}

internal static class CornerLayout
{
    public const float MapInsetX = 4f, MapInsetTop = 6f, MapInsetBottom = 12f, MapArm = 18f;

    public const float NorthTick = 10f, NorthGap = 4f, NorthClear = 8f;

    public static CornerFurniture Map(float l, float t, float r, float b, float screenBottom, float k)
    {
        return new CornerFurniture
        {
            X0 = (l + MapInsetX) * k, Y0 = (t + MapInsetTop) * k, X1 = (r - MapInsetX) * k, Y1 = (Math.Min(b, screenBottom) - MapInsetBottom) * k, Arm = MathF.Round(MapArm * k), Both = true,
        };
    }

    public struct MapNorth
    {
        public bool Present;

        public int Side;

        public float X, Y, InX, InY, LabelX, LabelY;
    }

    public static MapNorth North(in CornerFurniture f, float turnedCcwDeg)
    {
        var n = default(MapNorth);
        if (!float.IsFinite(turnedCcwDeg) || !f.Present || !f.Both) return n;
        float a = turnedCcwDeg * (MathF.PI / 180f), dx = -MathF.Sin(a), dy = -MathF.Cos(a);
        float cx = (f.X0 + f.X1) * 0.5f, cy = (f.Y0 + f.Y1) * 0.5f;
        float tx = dx > 1e-4f ? (f.X1 - cx) / dx : dx < -1e-4f ? (f.X0 - cx) / dx : float.MaxValue;
        float ty = dy > 1e-4f ? (f.Y1 - cy) / dy : dy < -1e-4f ? (f.Y0 - cy) / dy : float.MaxValue;
        float arm = f.Arm + NorthClear;
        n.Present = true;
        if (tx < ty)
        {
            n.Side = dx > 0f ? 1 : 3;
            n.X = n.Side == 1 ? f.X1 : f.X0;
            n.Y = Math.Min(Math.Max(cy + dy * tx, f.Y0 + arm), f.Y1 - arm);
            float inward = n.Side == 1 ? -1f : 1f;
            n.InX = n.X + inward * NorthTick; n.InY = n.Y;
            n.LabelX = n.X + inward * (NorthTick + NorthGap + 4f); n.LabelY = n.Y;
        }
        else
        {
            n.Side = dy > 0f ? 2 : 0;
            n.Y = n.Side == 2 ? f.Y1 : f.Y0;
            n.X = Math.Min(Math.Max(cx + dx * ty, f.X0 + arm), f.X1 - arm);
            float inward = n.Side == 2 ? -1f : 1f;
            n.InX = n.X; n.InY = n.Y + inward * NorthTick;
            n.LabelX = n.X; n.LabelY = n.Y + inward * (NorthTick + NorthGap + 6f);
        }
        return n;
    }
}

internal sealed class LampChange
{
    public const float Seconds = 2.5f;
    private const int Slots = 16;

    private readonly LampState[] last = new LampState[Slots];
    private readonly float[] changedAt = new float[Slots];
    private readonly bool[] seen = new bool[Slots];

    public bool Recent(int index, LampState state, float now)
    {
        if ((uint)index >= Slots) return false;
        if (!seen[index]) { seen[index] = true; last[index] = state; changedAt[index] = float.NegativeInfinity; return false; }
        if (last[index] != state) { last[index] = state; changedAt[index] = now; }
        return now - changedAt[index] < Seconds;
    }

    public void Forget(int index)
    {
        if ((uint)index < Slots) seen[index] = false;
    }

    public void Reset() => System.Array.Clear(seen, 0, Slots);
}

internal sealed class CapacitorTrend
{
    public const float WindowS = 0.45f;
    private const int Size = 12;

    private readonly float[] time = new float[Size], kj = new float[Size];
    private int count, head;

    public void Reset() { count = head = 0; }

    public float Push(float now, float kJ)
    {
        if (count > 0 && now < time[(head + Size - 1) % Size]) Reset();
        time[head] = now;
        kj[head] = kJ;
        head = (head + 1) % Size;
        if (count < Size) count++;
        for (int back = 2; back <= count; back++)
        {
            int i = (head + Size - back) % Size;
            float age = now - time[i];
            if (age >= WindowS) return (kJ - kj[i]) / age;
        }
        return 0f;
    }
}

internal sealed class TrailRing
{
    private readonly float[] data;
    private readonly int width, capacity;
    private readonly float step;
    private int head, count;
    private float last = float.NegativeInfinity;

    public TrailRing(int capacity, int width, float step)
    {
        this.capacity = capacity;
        this.width = width;
        this.step = step;
        data = new float[capacity * width];
    }

    public int Count => count;

    public bool Add(float now, float a, float b = 0f, float c = 0f)
    {
        if (now - last < step) return false;
        last = now;
        int at = (head + count) % capacity;
        if (count == capacity) head = (head + 1) % capacity; else count++;
        int o = at * width;
        data[o] = a;
        if (width > 1) data[o + 1] = b;
        if (width > 2) data[o + 2] = c;
        return true;
    }

    public float Get(int i, int k) => data[((head + i) % capacity) * width + k];

    public int CopyTo(float[] into)
    {
        int n = Math.Min(count, into.Length / width);
        for (int i = 0; i < n; i++)
            for (int k = 0; k < width; k++) into[i * width + k] = Get(i, k);
        return n;
    }
}

internal sealed class MissilePath
{
    public const int RecentSamples = 36, LongSamples = 96;
    public const float RecentStep = 0.3f, LongStep = 0.5f;

    private readonly TrailRing recent = new TrailRing(RecentSamples, 3, RecentStep);
    private readonly float[] lx = new float[LongSamples], ly = new float[LongSamples], lz = new float[LongSamples];
    private int longCount;
    private float longStep = LongStep, longLast = float.NegativeInfinity;

    public int RecentCount => recent.Count;

    public void Add(float now, float x, float y, float z)
    {
        recent.Add(now, x, y, z);
        if (now - longLast < longStep) return;
        longLast = now;
        if (longCount == LongSamples)
        {
            int keep = 0;
            for (int i = 0; i < longCount; i += 2) { lx[keep] = lx[i]; ly[keep] = ly[i]; lz[keep] = lz[i]; keep++; }
            longCount = keep;
            longStep *= 2f;
        }
        lx[longCount] = x; ly[longCount] = y; lz[longCount] = z;
        longCount++;
    }

    public void Recent(int i, out float x, out float y, out float z)
    {
        x = recent.Get(i, 0); y = recent.Get(i, 1); z = recent.Get(i, 2);
    }
}
