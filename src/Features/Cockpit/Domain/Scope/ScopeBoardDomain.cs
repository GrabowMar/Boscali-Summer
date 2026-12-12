using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Domain.Scope;

internal struct BoardRect
{
    public float X, Y, W, H;

    public BoardRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }

    public readonly float Right => X + W;
    public readonly float Bottom => Y + H;
    public readonly bool Present => W > 0f && H > 0f;
}

internal struct BoardBlocks
{
    public BoardLayout Layout;

    public bool Hero, Exp;

    public bool StoresHidden;

    public bool Sys, Info;

    public float MissionH;

    public float RwrH, FiresH, WingH;

    public bool WingSide;

    public readonly float SlotH(int i) => i == 0 ? RwrH : i == 1 ? FiresH : i == 2 ? WingH : 0f;

    public int GaugeLines;
}

internal struct BoardGeometry
{
    public float Width, Height;

    public BoardRect Wpn, Cm, Sys, Info, Mission, Gauges;

    public BoardRect Bar0, Bar1;

    public float FrameLeft0, FrameLeft1;

    public BoardRect Slot0, Slot1, Slot2, Page;

    public const int BlockCount = 8;

    public readonly BoardRect Slot(int i) => i == 0 ? Slot0 : i == 1 ? Slot1 : i == 2 ? Slot2 : default;

    public void SetSlot(int i, BoardRect r)
    {
        if (i == 0) Slot0 = r;
        else if (i == 1) Slot1 = r;
        else if (i == 2) Slot2 = r;
    }

    public readonly BoardRect Block(int i)
    {
        switch (i)
        {
            case 0: return Wpn;
            case 1: return Cm;
            case 2: return Sys;
            case 3: return Slot0;
            case 4: return Gauges;
            case 5: return Slot2;
            case 6: return Info;
            case 7: return Slot1;
            default: return default;
        }
    }
}

internal static class ScopeLayout
{
    public const float Margin = HudZones.Margin, MinScale = 0.85f;

    public const float CloudAlpha = 0.60f, CloudFeather = 200f, CloudFall = 0.35f, CloudFallY = 380f, CloudWobble = 0.12f, CloudMottle = 0.12f, CloudWarp = 18f, CloudCell = 4f;
    public const float BandAlpha = 0.55f, BandHeight = 130f, BandRamp = 280f, BandFadeTop = 60f;

    public const float BarH = 96f, ShelfY = 9f, RuleY = 19f, R1 = 35f, R2 = 59f, R3 = 82f;
    public const float CellGap = 14f, StackLineGap = 10f;

    public const float WideW = 944f, WingW = 440f;
    public const float WpnX = 0f, WpnW = 280f, CmX = 294f, CmW = 196f, SysX = 504f, SysW = 226f, InfoX = 744f, InfoW = 200f;

    public const float Fold = SysX;

    public const float StackX = 4f, StackInnerW = 440f, StackWpnW = 250f, StackCmX = 264f, StackCmW = 176f;

    public static float CmWOf(bool stack) => stack ? StackCmW : CmW;

    public const float PageGap = HudZones.Gutter;

    public const float MissionRowsH = 50f;

    public const float GaugeLine1 = 12f, GaugeLine2 = 30f, GaugePitch = 18f, GaugeSpace = 16f;

    public const float Full = 290f;
    public const float Head = 28f, HeadCompact = 22f, Strip = 26f, ShelfRow = 18f;
    public const float WipeSeconds = 0.18f;

    public const int MaxSlots = 3, SlotRwr = 0, SlotFires = 1, SlotWing = 2;

    public const float RwrClear = ShelfRow, ShotH = 160f, WingH = 168f;

    public const float SpineH = (666f - 12f) / 0.85f;

    public const float AirframeW = 190f, AirframeStackW = 140f, AirframeH = 198f;

    public static BoardRect AirframeSlot(in BoardGeometry geo, bool stack)
    {
        if (stack) return new BoardRect(StackX - CellGap - AirframeStackW, 0f, AirframeStackW, AirframeH);
        float sysLeft = geo.Sys.Present ? geo.Sys.X : geo.Width - WingW;
        bool wingBeside = geo.Slot2.Present && geo.Slot2.X < sysLeft;
        float y = wingBeside ? BarH + PageGap + WingH + PageGap : BarH + PageGap;
        return new BoardRect(sysLeft - CellGap - AirframeW, y, AirframeW, AirframeH);
    }

    public static float BarLinesH(bool stack) => stack ? BarH * 2f + StackLineGap : BarH;

    public static float RwrHeight(bool open) => open ? Full : RwrClear;

    public static float FiresHeight(ScopePage host) => host == ScopePage.Strike ? Full : ShotH;

    public static bool WingFits(float barH, float rwrH, float firesH, float missionH = 0f, float gaugesH = 0f) =>
        barH + PageGap + (missionH > 0f ? missionH + PageGap : 0f) + rwrH + PageGap + (firesH > 0f ? firesH + PageGap : 0f) + WingH + (gaugesH > 0f ? PageGap + gaugesH : 0f) <= SpineH;

    public static bool UseSideWing(bool stack, bool storesHidden, float rwrH, float firesH, float wingH, float missionH = 0f, float gaugesH = 0f) =>
        !stack && !storesHidden && wingH > 0f && !WingFits(BarLinesH(false), rwrH, firesH, missionH, gaugesH);

    public static BoardGeometry Compute(in BoardBlocks b)
    {
        bool stack = b.Layout == BoardLayout.Stack;
        bool hero = b.Hero && !b.StoresHidden, exp = b.Exp && !b.StoresHidden, sys = b.Sys, info = b.Info;
        float inset = stack ? StackX : 0f;
        float headW = stack ? StackInnerW : b.StoresHidden ? WingW : WideW;
        var g = new BoardGeometry { Width = inset * 2f + headW };
        float spineX = g.Width - inset - WingW;
        if (stack)
        {
            float lineB = BarH + StackLineGap;
            if (hero) g.Wpn = new BoardRect(StackX + WpnX, 0f, StackWpnW, BarH);
            if (exp) g.Cm = new BoardRect(StackX + StackCmX, 0f, StackCmW, BarH);
            if (sys) g.Sys = new BoardRect(StackX + SysX - Fold, lineB, SysW, BarH);
            if (info) g.Info = new BoardRect(StackX + InfoX - Fold, lineB, InfoW, BarH);
            if (hero || exp) { g.Bar0 = new BoardRect(StackX, 0f, StackInnerW, BarH); g.FrameLeft0 = hero ? g.Wpn.X : g.Cm.X; }
            if (sys || info) { g.Bar1 = new BoardRect(StackX, lineB, StackInnerW, BarH); g.FrameLeft1 = sys ? g.Sys.X : g.Info.X; }
        }
        else
        {
            float shift = g.Width - WideW;
            if (hero) g.Wpn = new BoardRect(WpnX, 0f, WpnW, BarH);
            if (exp) g.Cm = new BoardRect(CmX, 0f, CmW, BarH);
            if (sys) g.Sys = new BoardRect(SysX + shift, 0f, SysW, BarH);
            if (info) g.Info = new BoardRect(InfoX + shift, 0f, InfoW, BarH);
            if (hero || exp || sys || info)
            {
                g.Bar0 = new BoardRect(0f, 0f, g.Width, BarH);
                g.FrameLeft0 = hero ? g.Wpn.X : exp ? g.Cm.X : sys ? g.Sys.X : g.Info.X;
            }
        }
        float y = g.Bar1.Present ? g.Bar1.Bottom + PageGap : g.Bar0.Present ? g.Bar0.Bottom + PageGap : 0f;
        if (b.MissionH > 0f) { g.Mission = new BoardRect(spineX, y, WingW, b.MissionH); y = g.Mission.Bottom + PageGap; }
        bool sideWing = b.WingSide && !stack && !b.StoresHidden && b.WingH > 0f;
        float sideY = g.Bar0.Present ? g.Bar0.Bottom + PageGap : 0f;
        for (int i = 0; i < MaxSlots; i++)
        {
            float h = b.SlotH(i);
            if (h <= 0f) continue;
            if (i == SlotWing && sideWing)
            {
                g.SetSlot(i, new BoardRect(SysX - CellGap - WingW, sideY, WingW, h));
                continue;
            }
            g.SetSlot(i, new BoardRect(spineX, y, WingW, h));
            y += h + PageGap;
        }
        float px0 = float.MaxValue, py0 = float.MaxValue, px1 = float.MinValue, py1 = float.MinValue;
        for (int i = 0; i < MaxSlots; i++)
        {
            BoardRect s = g.Slot(i);
            if (!s.Present) continue;
            if (s.X < px0) px0 = s.X;
            if (s.Y < py0) py0 = s.Y;
            if (s.Right > px1) px1 = s.Right;
            if (s.Bottom > py1) py1 = s.Bottom;
        }
        if (px0 < px1) g.Page = new BoardRect(px0, py0, px1 - px0, py1 - py0);
        if (b.GaugeLines > 0) g.Gauges = new BoardRect(spineX, y, WingW, b.GaugeLines > 1 ? GaugeLine2 : GaugeLine1);

        if (g.Mission.Present) g.Height = g.Mission.Bottom;
        for (int i = 0; i < BoardGeometry.BlockCount; i++)
        {
            BoardRect r = g.Block(i);
            if (r.Present && r.Bottom > g.Height) g.Height = r.Bottom;
        }
        return g;
    }

    public static void Anchor(float screenW, float screenH, float baseUnit, float unit, float offsetX, float offsetY, float boxW, float boxH, out float fromRight, out float fromTop)
    {
        fromRight = Math.Min((Margin + offsetX) * baseUnit, Math.Max(0f, screenW - boxW * unit));
        fromTop = Math.Min((Margin + offsetY) * baseUnit, Math.Max(0f, screenH - boxH * unit));
    }

    public static float FitUnit(float requested, float pixel, float screenW, float screenH, float boxW, float boxH) =>
        boxW <= 0f || boxH <= 0f ? requested : Math.Max(pixel * 0.1f, Math.Min(requested, Math.Min((screenW - pixel * 2f) / boxW, (screenH - pixel * 2f) / boxH)));

    public static RectF Box(float screenW, float screenH, float fromRight, float fromTop, float boxW, float boxH) =>
        new RectF(screenW * 0.5f - fromRight - boxW * 0.5f, screenH * 0.5f - fromTop - boxH * 0.5f, boxW, boxH);

    public static float Lift(bool compact) => (compact ? HeadCompact : Head) - ShelfRow;

    public static float Body(float pageH, bool strip) => pageH + Lift(false) - (strip ? Strip : 0f);

    public static float SafeTop(bool compact) => (compact ? HeadCompact : Head) + 2f;
}

internal static class ScopePick
{
    public static bool RwrOpen(ushort liveMask, bool missileInbound) => missileInbound || CuePriority.Has(liveMask, ScopePage.Threat);

    public static bool Fires(ushort liveMask, out ScopePage host)
    {
        if (CuePriority.Has(liveMask, ScopePage.Shot)) host = ScopePage.Shot;
        else if (CuePriority.Has(liveMask, ScopePage.Strike)) host = ScopePage.Strike;
        else { host = ScopePage.Threat; return false; }
        return true;
    }

    public static bool Route(ushort liveMask, out ScopePage face)
    {
        if (CuePriority.Has(liveMask, ScopePage.Approach)) face = ScopePage.Approach;
        else if (CuePriority.Has(liveMask, ScopePage.Dock)) face = ScopePage.Dock;
        else if (CuePriority.Has(liveMask, ScopePage.Cargo)) face = ScopePage.Cargo;
        else if (CuePriority.Has(liveMask, ScopePage.Objective)) face = ScopePage.Objective;
        else { face = ScopePage.Threat; return false; }
        return true;
    }
}

internal readonly struct ScopePalette
{
    public static readonly Rgba PlateColor = new Rgba(0.043f, 0.110f, 0.157f), BgColor = new Rgba(0.020f, 0.051f, 0.078f);

    public const float HiLift = HudInk.HiLift;

    private readonly Rgba ink, hi, dim, amber, red;

    public ScopePalette(Rgba ink, Rgba amber, Rgba red)
    {
        this.ink = ink.WithAlpha(1f);
        this.amber = amber.WithAlpha(1f);
        this.red = red.WithAlpha(1f);
        hi = HudInk.Hi(this.ink);
        dim = HudInk.Dim(this.ink);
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

    public static ReadOnlySpan<char> Cat(string a, string b) => Cat(a, b, null);

    public static ReadOnlySpan<char> Cat(string a, string b, string c)
    {
        int n = Put(0, a);
        n = Put(n, b);
        n = Put(n, c);
        return new ReadOnlySpan<char>(Scratch, 0, n);
    }

    public static ReadOnlySpan<char> Cat(string a, string b, int value, string c)
    {
        int n = Put(0, a);
        n = Put(n, b);
        n = PutInt(n, value);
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
            n = cut ? room - 1 : b - a;
            for (int i = 0; i < n; i++) Scratch[i] = char.ToUpperInvariant(name[a + i]);
            if (cut) Scratch[n++] = '…';
        }
        if (n > 0) Scratch[n++] = ' ';
        Array.Copy(Scratch, 100, Scratch, n, dist);
        for (int i = n; i < n + dist; i++) Scratch[i] = char.ToUpperInvariant(Scratch[i]);
        return new ReadOnlySpan<char>(Scratch, 0, n + dist);
    }

    private static readonly string[] AbbrFrom = { "GENERAL AVIATION", "INTERNATIONAL", "HIGHWAY", "AIRPORT", "AIRFIELD", "AIR BASE", "AIRBASE", "NORTH", "SOUTH", "EAST", "WEST", "STRIP" };
    private static readonly string[] AbbrTo = { "GA", "INTL", "HWY", "AP", "AF", "AB", "AB", "N", "S", "E", "W", "STR" };
    private static string abbrIn, abbrOut;
    private static int abbrMax;

    public static string Abbreviate(string name, int maxChars)
    {
        if (string.IsNullOrEmpty(name) || name.Trim().Length <= maxChars) return name;
        if (ReferenceEquals(name, abbrIn) && maxChars == abbrMax) return abbrOut;
        string s = name.Trim().ToUpperInvariant();
        for (int i = 0; i < AbbrFrom.Length && s.Length > maxChars; i++) s = System.Text.RegularExpressions.Regex.Replace(s, @"\b" + AbbrFrom[i] + @"\b", AbbrTo[i]);
        abbrIn = name; abbrMax = maxChars; abbrOut = s;
        return s;
    }

    public static ReadOnlySpan<char> Name(string name, int maxChars)
    {
        if (string.IsNullOrEmpty(name) || maxChars < 1) return default;
        name = Abbreviate(name, maxChars);
        int a = 0, b = name.Length;
        while (a < b && char.IsWhiteSpace(name[a])) a++;
        while (b > a && char.IsWhiteSpace(name[b - 1])) b--;
        int len = Math.Min(Math.Min(b - a, maxChars), Scratch.Length), keep = b - a > len ? len - 1 : len;
        for (int i = 0; i < keep; i++) Scratch[i] = char.ToUpperInvariant(name[a + i]);
        if (keep < len) Scratch[keep] = '…';
        return new ReadOnlySpan<char>(Scratch, 0, len);
    }

    public const int MarginGap = 1;

    public static int FitMargin(string name, float metres, AvUnits units, int totalChars, int fullChars, int shortChars, out int room)
    {
        int dist = AvUnitTable.DistanceReading(Scratch, 100, metres, units) - 100;
        int whole = (string.IsNullOrEmpty(name) ? 0 : name.Trim().Length + 1) + dist;
        int form = whole + MarginGap + fullChars <= totalChars ? 0 : shortChars > 0 && whole + MarginGap + shortChars <= totalChars ? 1 : 2;
        room = form == 2 ? totalChars : totalChars - MarginGap - (form == 0 ? fullChars : shortChars);
        return form;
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

internal sealed class ScopeTransition
{
    private int key = int.MinValue;
    private float from, to, at = float.NegativeInfinity;

    public float Height { get; private set; }

    public float Wipe { get; private set; } = 1f;

    public bool Running => Wipe < 1f || Math.Abs(Height - to) > 0.01f;

    public void Update(int pageKey, float targetHeight, float now, bool resizeInPlace = false)
    {
        if (pageKey != key)
        {
            from = key == int.MinValue ? targetHeight : Height;
            to = targetHeight;
            at = key == int.MinValue ? float.NegativeInfinity : now;
            key = pageKey;
        }
        else if (targetHeight != to)
        {
            // A row-count change must not restart the page entrance wipe.
            if (resizeInPlace) from = to = targetHeight;
            else { from = Height; to = targetHeight; at = now; }
        }
        float p = at == float.NegativeInfinity ? 1f : Math.Max(0f, Math.Min(1f, (now - at) / ScopeLayout.WipeSeconds));
        Wipe = p;
        float e = p * p * (3f - 2f * p);
        Height = (float)Math.Round(from + (to - from) * e);
    }

    public void Reset()
    {
        key = int.MinValue;
        Wipe = 1f;
        Height = to = from = 0f;
        at = float.NegativeInfinity;
    }
}

internal static class ShadeField
{
    public const float Reach = ScopeLayout.CloudFeather * (1f + ScopeLayout.CloudWobble) + 2f * ScopeLayout.CloudWarp;

    public static BoardRect Area(in BoardGeometry geo)
    {
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        for (int i = 0; i < BoardGeometry.BlockCount; i++)
        {
            BoardRect r = geo.Block(i);
            if (!r.Present) continue;
            x0 = Math.Min(x0, r.X);
            y0 = Math.Min(y0, r.Y);
            x1 = Math.Max(x1, r.Right);
            y1 = Math.Max(y1, r.Bottom);
        }
        if (x0 > x1) return default;
        const float cell = ScopeLayout.CloudCell;
        x0 = MathF.Floor((x0 - Reach) / cell) * cell;
        y0 = MathF.Floor((y0 - Reach) / cell) * cell;
        x1 = MathF.Ceiling((x1 + Reach) / cell) * cell;
        y1 = MathF.Ceiling((y1 + Reach) / cell) * cell;
        return new BoardRect(x0, y0, x1 - x0, y1 - y0);
    }

    public static void Texels(in BoardRect area, out int w, out int h)
    {
        w = (int)MathF.Round(area.W / ScopeLayout.CloudCell);
        h = (int)MathF.Round(area.H / ScopeLayout.CloudCell);
    }

    public static float Profile(float u) => 0.5f * u + 0.5f * u * u * (3f - 2f * u);

    public static float Fall(float y) => 1f - ScopeLayout.CloudFall * Math.Min(1f, Math.Max(0f, y / ScopeLayout.CloudFallY));

    public static bool SameBlocks(in BoardGeometry a, in BoardGeometry b)
    {
        for (int i = 0; i < BoardGeometry.BlockCount; i++)
        {
            BoardRect p = a.Block(i), q = b.Block(i);
            if (p.X != q.X || p.Y != q.Y || p.W != q.W || p.H != q.H) return false;
        }
        return true;
    }

    private static float[] colX = Array.Empty<float>(), colWarp = Array.Empty<float>(), colS1, colC1, colS2, colC2, colS3, colC3, colS4, colC4;
    private static float[] rowY = Array.Empty<float>(), rowWarp = Array.Empty<float>(), rowS1, rowC1, rowS2, rowC2, rowS3, rowC3, rowS4, rowC4, rowFall;

    public static void Bake(in BoardGeometry geo, in BoardRect area, byte[] alpha)
    {
        const float cell = ScopeLayout.CloudCell, warp = ScopeLayout.CloudWarp;
        Texels(area, out int w, out int h);
        if (colX.Length < w) { colX = new float[w]; colWarp = new float[w]; colS1 = new float[w]; colC1 = new float[w]; colS2 = new float[w]; colC2 = new float[w]; colS3 = new float[w]; colC3 = new float[w]; colS4 = new float[w]; colC4 = new float[w]; }
        if (rowY.Length < h) { rowY = new float[h]; rowWarp = new float[h]; rowS1 = new float[h]; rowC1 = new float[h]; rowS2 = new float[h]; rowC2 = new float[h]; rowS3 = new float[h]; rowC3 = new float[h]; rowS4 = new float[h]; rowC4 = new float[h]; rowFall = new float[h]; }
        for (int i = 0; i < w; i++)
        {
            float x = area.X + (i + 0.5f) * cell;
            colX[i] = x;
            colWarp[i] = warp * 0.7f * MathF.Sin(0.017f * x + 1.3f);
            float a1 = 0.043f * x + 1.7f, a2 = 0.017f * x + 4.1f, a3 = 0.027f * x + 0.6f, a4 = 2.2f - 0.011f * x;
            colS1[i] = MathF.Sin(a1); colC1[i] = MathF.Cos(a1);
            colS2[i] = MathF.Sin(a2); colC2[i] = MathF.Cos(a2);
            colS3[i] = MathF.Sin(a3); colC3[i] = MathF.Cos(a3);
            colS4[i] = MathF.Sin(a4); colC4[i] = MathF.Cos(a4);
        }
        for (int j = 0; j < h; j++)
        {
            float y = area.Y + (j + 0.5f) * cell;
            rowY[j] = y;
            rowWarp[j] = warp * (MathF.Sin(0.021f * y + 0.9f) + 0.6f * MathF.Sin(0.057f * y + 2.4f));
            float b1 = 0.021f * y, b2 = -0.052f * y, b3 = 0.019f * y, b4 = 0.033f * y;
            rowS1[j] = MathF.Sin(b1); rowC1[j] = MathF.Cos(b1);
            rowS2[j] = MathF.Sin(b2); rowC2[j] = MathF.Cos(b2);
            rowS3[j] = MathF.Sin(b3); rowC3[j] = MathF.Cos(b3);
            rowS4[j] = MathF.Sin(b4); rowC4[j] = MathF.Cos(b4);
            rowFall[j] = Fall(y);
        }
        Span<float> left = stackalloc float[BoardGeometry.BlockCount], top = stackalloc float[BoardGeometry.BlockCount], right = stackalloc float[BoardGeometry.BlockCount], bottom = stackalloc float[BoardGeometry.BlockCount];
        Span<int> near = stackalloc int[BoardGeometry.BlockCount];
        int n = 0;
        for (int i = 0; i < BoardGeometry.BlockCount; i++)
        {
            BoardRect r = geo.Block(i);
            if (!r.Present) continue;
            left[n] = r.X; top[n] = r.Y; right[n] = r.Right; bottom[n] = r.Bottom;
            n++;
        }
        const float longest = ScopeLayout.CloudFeather * (1f + ScopeLayout.CloudWobble), warpDown = warp * 0.7f;
        for (int j = 0; j < h; j++)
        {
            float y = rowY[j], wx = rowWarp[j];
            int m = 0;
            for (int k = 0; k < n; k++)
                if (y + warpDown + longest > top[k] && y - warpDown - longest < bottom[k]) near[m++] = k;
            for (int i = 0; i < w; i++)
            {
                float fade = ScopeLayout.CloudFeather * (1f + ScopeLayout.CloudWobble * 0.5f * (colS1[i] * rowC1[j] + colC1[i] * rowS1[j] + colS2[i] * rowC2[j] + colC2[i] * rowS2[j]));
                float px = colX[i] + wx, py = y + colWarp[i], nearest = float.MaxValue, best = 0f;
                for (int q = 0; q < m; q++)
                {
                    int k = near[q];
                    float dx = px < left[k] ? left[k] - px : px > right[k] ? px - right[k] : 0f, dy = py < top[k] ? top[k] - py : py > bottom[k] ? py - bottom[k] : 0f, d2 = dx * dx + dy * dy;
                    if (d2 < nearest) nearest = d2;
                }
                if (nearest < fade * fade) best = Profile(1f - MathF.Sqrt(nearest) / fade);
                float mottle = 1f - ScopeLayout.CloudMottle * (0.5f + 0.5f * (colS3[i] * rowC3[j] + colC3[i] * rowS3[j]) * (colS4[i] * rowC4[j] + colC4[i] * rowS4[j]));
                alpha[j * w + i] = (byte)(best * mottle * rowFall[j] * 255f + 0.5f);
            }
        }
    }
}

internal enum InkFill : byte { Draw, Drop, Chip }

internal enum InkBox : byte { Draw, Nothing, Brackets }

internal static class PageInk
{
    public const float DotAdvance = 0.45f, DotShift = 0.07f;

    private static bool Dark(ScopeTone t) => t == ScopeTone.Bg || t == ScopeTone.Plate;

    private static float Strength(float alpha) => alpha;

    public static InkFill Fill(float w, float h, ScopeTone tone, float alpha)
    {
        if (Dark(tone)) return InkFill.Drop;
        float a = Strength(alpha);
        if (a <= 0.45f && w >= 40f && h >= 40f) return InkFill.Drop;
        return a > 0.85f && w >= 14f && h >= 12f ? InkFill.Chip : InkFill.Draw;
    }

    public static bool Poly(ScopeTone tone, float alpha) => !Dark(tone) && Strength(alpha) > 0.45f;

    public static InkBox Box(float w, float h, ScopeTone tone, ScopeTone fill, float fillAlpha, bool chamfered, out float arm, out bool chip)
    {
        arm = 0f;
        chip = false;
        if (w < 14f || h < 12f) return InkBox.Draw;
        bool filled = fillAlpha > 0f, solid = filled && !Dark(fill), card = filled && !solid && w >= 60f && h >= 20f, big = w >= 120f && h >= 60f;
        bool cell = !filled && w >= 40f && w <= 120f && h >= 16f && h <= 32f && !chamfered;
        if (!(solid || card || big || cell)) return InkBox.Draw;
        chip = solid;
        if (!solid && (tone == ScopeTone.Dim || tone == ScopeTone.Faint)) return InkBox.Nothing;
        arm = big ? 10f : card ? 7f : cell ? 4f : 6f;
        return InkBox.Brackets;
    }

    public static void Text(ref ScopeTone tone, ref bool bold, ref float alpha, float size, bool digits, bool onChip, ScopeTone chipTone)
    {
        if (Dark(tone))
        {
            tone = onChip ? chipTone : ScopeTone.Hi;
            bold = true;
        }
        if ((tone == ScopeTone.Dim || tone == ScopeTone.Faint) && (bold || size > 12f || digits)) { tone = ScopeTone.Ink; alpha = 1f; }
        if (tone == ScopeTone.Amber || tone == ScopeTone.Red) bold = true;
    }

    public static bool HasDigit(ReadOnlySpan<char> s)
    {
        foreach (char c in s) if ((uint)(c - '0') <= 9u) return true;
        return false;
    }

    public static bool IsDecimal(ReadOnlySpan<char> s, int i) => s[i] == '.' && i > 0 && i + 1 < s.Length && (uint)(s[i - 1] - '0') <= 9u && (uint)(s[i + 1] - '0') <= 9u;

    public static int Decimals(ReadOnlySpan<char> s)
    {
        int n = 0;
        for (int i = 1; i + 1 < s.Length; i++) if (IsDecimal(s, i)) n++;
        return n;
    }
}

internal static class GaugeRow
{
    public const int Slots = 4;

    public const float GlyphW = 22f, WordGap = 6f, SubGap = 8f;

    public static float Width(float label, float value, float sub) =>
        GlyphW + (float)Math.Ceiling(label) + WordGap + (float)Math.Ceiling(value) + (sub > 0f ? SubGap + (float)Math.Ceiling(sub) : 0f);

    public static int Pack(ReadOnlySpan<float> widths, Span<float> x, Span<int> row)
    {
        int rows = widths.Length == 0 ? 0 : 1;
        float at = 0f;
        for (int i = 0; i < widths.Length; i++)
        {
            if (at > 0f && at + ScopeLayout.GaugeSpace + widths[i] > ScopeLayout.WingW) { rows++; at = 0f; }
            if (at > 0f) at += ScopeLayout.GaugeSpace;
            x[i] = at;
            row[i] = rows - 1;
            at += widths[i];
        }
        return rows;
    }

    public static int Lines(ReadOnlySpan<float> widths)
    {
        Span<float> x = stackalloc float[widths.Length];
        Span<int> row = stackalloc int[widths.Length];
        return Pack(widths, x, row);
    }

    public static int Lay(float[] label, float[] value, float[] sub, int count, float[] widths, out bool subs)
    {
        int lines = 0;
        subs = true;
        for (int pass = 0; pass < 2; pass++)
        {
            subs = pass == 0;
            for (int i = 0; i < count; i++) widths[i] = Width(label[i], value[i], subs ? sub[i] : 0f);
            lines = Lines(new ReadOnlySpan<float>(widths, 0, count));
            if (lines <= 2) break;
        }
        return Math.Min(lines, 2);
    }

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

    public const float NorthTick = 8f, NorthGap = 3f, NorthClear = 8f;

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

internal static class RouteLayout
{
    public const float W = 281f, H = 133f, RowH = 24f, RowsTop = 26f, DialTop = 20f, Dial = 109f, Gap = 12f, BarY = 123f;

    public static BoardRect Row(int i) => new BoardRect(0f, RowsTop + i * RowH, W, RowH);

    public static BoardRect DialBox() => new BoardRect(0f, DialTop, Dial, Dial);

    public static BoardRect RowBesideDial(int i) => new BoardRect(Dial + Gap, RowsTop + i * RowH, W - Dial - Gap, RowH);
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
    public int LongCount => longCount;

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

    public void Long(int i, out float x, out float y, out float z)
    {
        x = lx[i]; y = ly[i]; z = lz[i];
    }
}
