using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Scope;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation.Scope;

internal sealed partial class ScopeCanvas
{
    private const int MaxPoints = 64;

    private const float LineNudge = 0.07f;

    private readonly AvQuadBuffer q;
    private readonly ScopeText text;
    private readonly float[] px = new float[MaxPoints], py = new float[MaxPoints];
    private readonly float[] ysort = new float[MaxPoints + 2], cx0 = new float[MaxPoints], cx1 = new float[MaxPoints], cxm = new float[MaxPoints];
    private readonly string surface;
    private ScopePalette pal;
    private float u = 1f, height, ox, oy, lift, pixel = 1f;

    public ScopeCanvas(AvQuadBuffer quads, ScopeText words, string name = "scope") { q = quads; text = words; surface = name; }

    public bool Furniture { get; set; } = true;

    public static float TextBoost = 1f;
    private float prevTextBoost = 1f;

    /// <summary>The game's HUD text-size setting, capped so board text still fits its fixed rows. StatusPanel sets it each frame; pure code sees 1.</summary>
    public static float TypeScale = 1f;

    // Default draws the original visor scale (12 px labels, 22 px figures); Vanilla+ matches the game's own readouts.
    private static float Drawn(float size) => (HudLooks.Default ? HudType.Snap(size) : NativeType.Drawn(size, TypeScale)) * TextBoost;

    public void Begin(in ScopePalette palette, float unit, float heightPx, float devicePixel = 1f, float textBoost = 1f)
    {
        pal = palette;
        prevTextBoost = TextBoost;
        TextBoost = textBoost;
        u = unit;
        pixel = devicePixel > 0.001f ? devicePixel : 1f;
        height = heightPx;
        ox = oy = lift = 0f;
        chipSet = false;
        q.Clear();
        text?.Begin();
    }

    public void End()
    {
        TextBoost = prevTextBoost;
        text?.End();
        BufferGuard.Check(q, surface);
    }

    public void Origin(float x, float y) { ox = x; oy = y; }

    public void Raise(float units) { lift = units; }

    public static void Polar(float bearingDeg, float r, out float dx, out float dy)
    {
        float a = bearingDeg * Mathf.Deg2Rad;
        dx = Mathf.Sin(a) * r;
        dy = -Mathf.Cos(a) * r;
    }

    public static float Seg(float t, float a, float b) => Scalar.Clamp01((t - a) / (b - a));

    public static float Pulse(float t, float hz) => 0.5f + 0.5f * Mathf.Sin(t * hz * 6.28318f);

    public static bool Blink(float t, float hz, float duty = 0.5f) => (t * hz % 1f + 1f) % 1f < duty;

    public static float Hash(float n)
    {
        unchecked
        {
            uint a = (uint)((int)Mathf.Floor(n) * 2654435761u + 12345u);
            a += 0x6d2b79f5u;
            uint t = (a ^ (a >> 15)) * (1u | a);
            t = (t + (t ^ (t >> 7)) * (61u | t)) ^ t;
            return Math.Min(0.99999994f, (float)((t ^ (t >> 14)) / 4294967296.0));
        }
    }

    private float X(float x) => (ox + x) * u;

    private float Y(float y) => height - (oy + y - lift) * u;

    private Rgba C(ScopeTone tone, float alpha) => tone == Dim || tone == Faint ? pal.Of(Ink, HudInk.Line(alpha * HudInk.LineMid)) : pal.Of(tone, HudInk.Line(alpha));

    private float Lw(float w) => Math.Max(pixel, Mathf.Round((w <= 2.25f ? HudStroke.Snap(w) : w) * u / pixel) * pixel);

    private float Snap(float v, float lw) => ((int)Math.Round(lw / pixel) & 1) == 1 ? Mathf.Floor(v / pixel) * pixel + pixel * 0.5f : Mathf.Round(v / pixel) * pixel;

    private float SnapY(float v, float lw) => height - Snap(height - v, lw);

    private float Edge(float v) => Mathf.Floor(v / pixel + 0.5f) * pixel;

    public void Line(float x1, float y1, float x2, float y2, ScopeTone tone = Ink, float alpha = 1f, float w = 1f, float dash = 0f, float gap = 0f, float offset = 0f)
    {
        float lw = Lw(w), ax = X(x1), ay = Y(y1), bx = X(x2), by = Y(y2);
        if (ax == bx) ax = bx = Snap(ax, lw);
        else if (ay == by) ay = by = SnapY(ay, lw);
        Rgba c = C(tone, alpha);
        if (dash <= 0f) { AvStrokes.Line(q, ax, ay, bx, by, lw, c); return; }
        AvStrokes.DashedLine(q, ax, ay, bx, by, Math.Max(pixel, Edge(dash * u)), Math.Max(pixel, Edge(gap * u)), lw, c, Edge(offset * u));
    }

    public void Dashed(float x1, float y1, float x2, float y2, ScopeTone tone = Ink, float alpha = 1f, float w = 1f, float offset = 0f) =>
        Line(x1, y1, x2, y2, tone, alpha, w, 4f, 3f, offset);

    public void Arrow(float x1, float y1, float x2, float y2, ScopeTone tone = Ink, float alpha = 1f, float w = 1f, float head = 5f)
    {
        Line(x1, y1, x2, y2, tone, alpha, w);
        float a = Mathf.Atan2(y2 - y1, x2 - x1);
        Line(x2 - Mathf.Cos(a - 0.5f) * head, y2 - Mathf.Sin(a - 0.5f) * head, x2, y2, tone, alpha, w);
        Line(x2 - Mathf.Cos(a + 0.5f) * head, y2 - Mathf.Sin(a + 0.5f) * head, x2, y2, tone, alpha, w);
    }

    public void Trail(float[] xy, int points, ScopeTone tone = Ink, float alpha = 1f, float w = 1f, int steps = 6)
    {
        int n = points - 1;
        for (int i = 0; i < n; i++)
        {
            float k = (float)Math.Ceiling((i + 1f) / n * steps) / steps;
            Line(xy[2 * i], xy[2 * i + 1], xy[2 * i + 2], xy[2 * i + 3], tone, alpha * (0.12f + 0.88f * k), w);
        }
    }

    public void Fill(float x, float y, float w, float h, ScopeTone tone = Ink, float alpha = 1f)
    {
        if (w <= 0f || h <= 0f || !KeepFill(x, y, w, h, tone, alpha)) return;
        float x0 = Edge(X(x)), y0 = Edge(Y(y + h)), x1 = Math.Max(Edge(X(x + w)), x0 + pixel), y1 = Math.Max(Edge(Y(y)), y0 + pixel);
        AvStrokes.Fill(q, x0, y0, x1 - x0, y1 - y0, C(tone, alpha));
    }

    public void Box(float x, float y, float w, float h, ScopeTone tone = Ink, float alpha = 1f, float lw = 1f, ScopeTone fill = Bg, float fillAlpha = 0f,
        float chamTL = 0f, float chamTR = 0f, float chamBR = 0f, float chamBL = 0f)
    {
        if (OpenBox(x, y, w, h, tone, alpha, lw, fill, fillAlpha, chamTL + chamTR + chamBR + chamBL > 0f)) return;
        if (fillAlpha > 0f)
        {
            if (chamTL + chamTR + chamBR + chamBL <= 0f) Fill(x, y, w, h, fill, fillAlpha);
            else
            {
                BoxPath(x, y, w, h, chamTL, chamTR, chamBR, chamBL, 0f, out int n);
                FillPoly(n, fill, fillAlpha);
            }
        }
        if (lw <= 0f) return;
        if (lw == 1f && chamTL + chamTR + chamBR + chamBL <= 0f) { Outline(x, y, w, h, tone, alpha); return; }
        float a = lw % 2f == 1f ? 0.5f : 0f;
        BoxPath(x, y, w, h, chamTL, chamTR, chamBR, chamBL, a, out int m);
        Path(m, tone, alpha, lw);
    }

    private void Outline(float x, float y, float w, float h, ScopeTone tone, float alpha)
    {
        if (w <= 2f || h <= 2f) { Fill(x, y, w, h, tone, alpha); return; }
        Fill(x, y, w, 1f, tone, alpha);
        Fill(x, y + h - 1f, w, 1f, tone, alpha);
        Fill(x, y + 1f, 1f, h - 2f, tone, alpha);
        Fill(x + w - 1f, y + 1f, 1f, h - 2f, tone, alpha);
    }

    private void BoxPath(float x, float y, float w, float h, float tl, float tr, float br, float bl, float a, out int n)
    {
        float x0 = x + a, y0 = y + a, x1 = x + w - a, y1 = y + h - a;
        n = 0;
        Add(ref n, x0 + tl, y0); Add(ref n, x1 - tr, y0); if (tr > 0f) Add(ref n, x1, y0 + tr);
        Add(ref n, x1, y1 - br); if (br > 0f) Add(ref n, x1 - br, y1);
        Add(ref n, x0 + bl, y1); if (bl > 0f) Add(ref n, x0, y1 - bl);
        Add(ref n, x0, y0 + tl);
    }

    private void Add(ref int n, float x, float y)
    {
        if (n >= MaxPoints) return;
        px[n] = x; py[n] = y; n++;
    }

    public void Ring(float cx, float cy, float r, ScopeTone tone = Ink, float alpha = 1f, float w = 1f, ScopeTone fill = Ink, float fillAlpha = 0f, float dash = 0f, float gap = 0f, float offset = 0f)
    {
        float rp = r * u, cxp = X(cx), cyp = Y(cy);
        if (rp <= 0f) return;
        if (fillAlpha > 0f && KeepPoly(fill, fillAlpha)) AvStrokes.Ring(q, cxp, cyp, rp * 0.5f, Segs(rp, 360f), rp, C(fill, fillAlpha));
        if (w <= 0f) return;
        if (dash <= 0f) AvStrokes.Ring(q, cxp, cyp, rp, Segs(rp, 360f), Lw(w), C(tone, alpha));
        else DashedArcPx(cxp, cyp, rp, 90f, 90f - 360f, dash * u, gap * u, offset * u, Lw(w), C(tone, alpha));
    }

    public void Arc(float cx, float cy, float r, float a0, float a1, ScopeTone tone = Ink, float alpha = 1f, float w = 1f, float dash = 0f, float gap = 0f, float offset = 0f)
    {
        if (a1 < a0) a1 += 360f;
        float rp = r * u;
        if (rp <= 0f || a1 - a0 < 0.01f) return;
        if (dash <= 0f) AvStrokes.Arc(q, X(cx), Y(cy), rp, 90f - a0, 90f - a1, Segs(rp, a1 - a0), Lw(w), C(tone, alpha));
        else DashedArcPx(X(cx), Y(cy), rp, 90f - a0, 90f - a1, dash * u, gap * u, offset * u, Lw(w), C(tone, alpha));
    }

    private static int Segs(float rp, float degrees) => Math.Max(6, Math.Min(256, (int)(rp * degrees * 0.0174533f / 6f) + 1));

    private void DashedArcPx(float cx, float cy, float rp, float th0, float th1, float dash, float gap, float offset, float lw, Rgba c)
    {
        float span = th0 - th1, len = Math.Abs(span) * 0.0174533f * rp, period = dash + gap;
        if (len < 1e-3f || dash <= 0f) return;
        float dir = span >= 0f ? -1f : 1f, pos = -(((offset % period) + period) % period);
        for (; pos < len; pos += period)
        {
            float s0 = Math.Max(pos, 0f), s1 = Math.Min(pos + dash, len);
            if (s1 <= s0) continue;
            float t0 = th0 + dir * s0 / rp * 57.29578f, t1 = th0 + dir * s1 / rp * 57.29578f;
            AvStrokes.Arc(q, cx, cy, rp, t0, t1, Math.Max(1, (int)((s1 - s0) / 6f) + 1), lw, c);
        }
    }

    public int Load(float[] pts, int n, float x, float y, float scale = 1f, float rotDeg = 0f, bool mirrorX = false)
    {
        n = Math.Min(n, MaxPoints);
        float a = rotDeg * Mathf.Deg2Rad, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
        for (int i = 0; i < n; i++)
        {
            float vx = pts[2 * i] * scale * (mirrorX ? -1f : 1f), vy = pts[2 * i + 1] * scale;
            px[i] = x + vx * ca - vy * sa;
            py[i] = y + vx * sa + vy * ca;
        }
        return n;
    }

    public int LoadXY(float[] pts, int n, float x, float y, float sx, float sy)
    {
        n = Math.Min(n, MaxPoints);
        for (int i = 0; i < n; i++)
        {
            px[i] = Mathf.Round(x + pts[2 * i] * sx - 0.5f) + 0.5f;
            py[i] = Mathf.Round(y + pts[2 * i + 1] * sy - 0.5f) + 0.5f;
        }
        return n;
    }

    public int Poly(float[] xy, int n) => Load(xy, n, 0f, 0f);

    public void Path(int n, ScopeTone tone = Ink, float alpha = 1f, float w = 1f, bool close = true, float dash = 0f, float gap = 0f)
    {
        int segs = close ? n : n - 1;
        for (int i = 0; i < segs; i++)
        {
            int j = (i + 1) % n;
            Line(px[i], py[i], px[j], py[j], tone, alpha, w, dash, gap);
        }
    }

    public void FillPoly(int n, ScopeTone tone, float alpha)
    {
        if (n < 3 || !KeepPoly(tone, alpha)) return;
        int m = 0;
        for (int i = 0; i < n; i++) ysort[m++] = py[i];
        Array.Sort(ysort, 0, m);
        Rgba c = C(tone, alpha);
        for (int k = 0; k + 1 < m; k++)
        {
            float y0 = ysort[k], y1 = ysort[k + 1];
            if (y1 - y0 < 1e-3f) continue;
            float ym = (y0 + y1) * 0.5f;
            int cn = 0;
            for (int i = 0; i < n && cn < MaxPoints; i++)
            {
                int j = (i + 1) % n;
                float ay = py[i], by = py[j];
                if (!((ay <= ym && by > ym) || (by <= ym && ay > ym))) continue;
                float dx = px[j] - px[i], dy = by - ay;
                cx0[cn] = px[i] + dx * (y0 - ay) / dy;
                cx1[cn] = px[i] + dx * (y1 - ay) / dy;
                cxm[cn] = px[i] + dx * (ym - ay) / dy;
                cn++;
            }
            for (int a = 1; a < cn; a++)
                for (int b = a; b > 0 && cxm[b] < cxm[b - 1]; b--)
                {
                    (cx0[b], cx0[b - 1]) = (cx0[b - 1], cx0[b]);
                    (cx1[b], cx1[b - 1]) = (cx1[b - 1], cx1[b]);
                    (cxm[b], cxm[b - 1]) = (cxm[b - 1], cxm[b]);
                }
            for (int a = 0; a + 1 < cn; a += 2)
                q.Add(X(cx0[a]), Y(y0), X(cx0[a + 1]), Y(y0), X(cx1[a + 1]), Y(y1), X(cx1[a]), Y(y1), c, c, c, c);
        }
    }

    public void Hatch(int n, float spacing, ScopeTone tone, float alpha, float w = 1f)
    {
        if (n < 3 || spacing <= 0f) return;
        float s0 = float.MaxValue, s1 = float.MinValue;
        for (int i = 0; i < n; i++) { float s = px[i] + py[i]; if (s < s0) s0 = s; if (s > s1) s1 = s; }
        for (float s = (float)Math.Ceiling(s0 / spacing) * spacing; s < s1; s += spacing)
        {
            int cn = 0;
            for (int i = 0; i < n && cn < MaxPoints; i++)
            {
                int j = (i + 1) % n;
                float fa = px[i] + py[i] - s, fb = px[j] + py[j] - s;
                if ((fa < 0f) == (fb < 0f)) continue;
                cxm[cn++] = px[i] + (px[j] - px[i]) * (fa / (fa - fb));
            }
            for (int a = 1; a < cn; a++)
                for (int b = a; b > 0 && cxm[b] < cxm[b - 1]; b--) (cxm[b], cxm[b - 1]) = (cxm[b - 1], cxm[b]);
            for (int a = 0; a + 1 < cn; a += 2) Line(cxm[a], s - cxm[a], cxm[a + 1], s - cxm[a + 1], tone, alpha, w);
        }
    }

    public static float TextW(ReadOnlySpan<char> s, float size = 12f) => TextW0(s.Length, PageInk.Decimals(s), Drawn(size));

    private static float TextW0(int length, int decimals, float size) => (length * ScopeText.DesignAdvance - decimals * (ScopeText.DesignAdvance - PageInk.DotAdvance)) * size;

    public float Text(ReadOnlySpan<char> s, float x, float y, ScopeTone tone = Ink, float size = 12f, ScopeAlign align = ScopeAlign.Left, bool bold = false, float alpha = 1f)
    {
        if (s.IsEmpty) return 0f;
        if (Open) PageText(s, x, y, size, ref tone, ref bold, ref alpha);
        HudStep step = HudType.StepOf(size);
        bold |= HudType.Bold(step, tone == Amber || tone == Red);
        float drawn = Drawn(size);
        // A middle alpha on ink is the dim tier at full opacity, never dim times a fade.
        if (alpha >= HudInk.FadeBelow && alpha < HudInk.FullFrom && (tone == Ink || tone == Dim || tone == Faint)) { tone = Dim; alpha = 1f; }
        else alpha = HudInk.Text(alpha);
        Rgba c = pal.Of(tone, alpha);

        float pt = drawn * u;
        int decimals = text == null ? PageInk.Decimals(s) :
            text.Draw(s, Edge(X(x)), Edge(Y2(y) - pt * LineNudge), pt, align, new Color(c.R, c.G, c.B, c.A), bold);
        return TextW0(s.Length, decimals, drawn);
    }

    private float Y2(float y) => (oy + y - lift) * u;

    public float FitText(ReadOnlySpan<char> s, float x, float y, float maxW, ScopeTone tone = Ink, float size = 12f, float minSize = 12f, ScopeAlign align = ScopeAlign.Left, bool bold = false, float alpha = 1f)
    {
        while (size > minSize && TextW(s, size) > maxW) size -= 1f;
        if (TextW(s, size) > maxW)
        {
            int keep = Math.Max(1, (int)(maxW / (ScopeText.DesignAdvance * Drawn(size))) - 1);
            if (keep < s.Length)
            {
                Span<char> cut = stackalloc char[keep + 1];
                s.Slice(0, keep).CopyTo(cut);
                cut[keep] = '…';
                return Text(cut, x, y, tone, size, align, bold, alpha);
            }
        }
        return Text(s, x, y, tone, size, align, bold, alpha);
    }
}

internal sealed partial class ScopeCanvas
{
    public void CaptionShelf(float x, float y, float w, string caption, string flag = null) => Shelf(x, y, w, caption, flag, Dim, 1f);

    public const float RuleDy = 14f;

    // Vanilla+: a clean 1 px hairline. Default: the original brighter rule ending in two cut marks.
    public void SectionRule(float x, float y, float w)
    {
        if (!Furniture || w <= 0f) return;
        float left = Edge(X(x)), right = Edge(X(x + w));
        float stroke = Lw(HudStroke.Hairline), bottom = Snap(Y(y), stroke) - stroke * 0.5f;
        if (!HudLooks.Default) { AvStrokes.Fill(q, left, bottom, right - left, stroke, C(Dim, 0.28f)); return; }
        // Cut marks are sized in device pixels so they stay apart at small scales.
        float pitch = Math.Max(4f * pixel, Edge(5f * u));
        bool cuts = right - left >= 6f * pitch;
        float end = cuts ? right - 3f * pitch : right;
        AvStrokes.Fill(q, left, bottom, end - left, stroke, C(Dim, 0.72f));
        if (!cuts) return;
        Rgba ink = C(Ink, 0.75f);
        float rise = pitch * 0.5f;
        for (int i = 0; i < 2; i++)
        {
            float tip = right - i * pitch, foot = tip - rise;
            q.Add(foot - stroke, bottom - rise, foot, bottom - rise, tip, bottom + rise, tip - stroke, bottom + rise, ink, ink, ink, ink);
        }
    }

    private void Shelf(float x, float y, float w, string caption, string flag, ScopeTone tone, float alpha)
    {
        if (!Furniture) return;
        float cy = y + 6f;
        ShelfWord(caption, x, cy, ScopeAlign.Left, tone, alpha, true);
        if (!string.IsNullOrEmpty(flag)) ShelfWord(flag, x + w, cy, ScopeAlign.Right, tone, alpha, false);
        SectionRule(x, y + RuleDy, w);
    }

    private void ShelfWord(string s, float x, float cy, ScopeAlign align, ScopeTone tone, float alpha, bool bold)
    {
        Text(s, x, cy, tone, 12f, align, bold, alpha);
    }

    public void PageShelf(float x, float y, float w, ReadOnlySpan<char> title, ReadOnlySpan<char> headline, ScopeTone tone, float size, bool bold, float alpha)
    {
        float cy = y + 6f;
        if (!Furniture)
        {
            if (!headline.IsEmpty) Text(headline, x + w, cy, tone, size, ScopeAlign.Right, bold, alpha);
            return;
        }
        if (!title.IsEmpty) Text(title, x, cy, Dim, 12f, ScopeAlign.Left, true);
        if (!headline.IsEmpty) Text(headline, x + w, cy, tone, size, ScopeAlign.Right, bold, alpha);
        SectionRule(x, y + RuleDy, w);
    }

    public void Marker(float x, float cy, float size, ScopeTone tone, bool filled, float alpha = 1f)
    {
        if (filled) Fill(x, cy - size / 2f, size, size, tone, alpha);
        else Box(x, cy - size / 2f, size, size, tone, alpha);
    }

    public void Swatch(float x, float cy, float size, Rgba color, float alpha = 1f)
    {
        if (alpha <= 0f) return;
        float x0 = Edge(X(x)), y0 = Edge(Y(cy + size / 2f)), x1 = Math.Max(Edge(X(x + size)), x0 + pixel), y1 = Math.Max(Edge(Y(cy - size / 2f)), y0 + pixel);
        AvStrokes.Fill(q, x0, y0, x1 - x0, y1 - y0, alpha >= 1f ? color : color.WithAlpha(color.A * alpha));
    }

    public void ToneTick(float x, float y, ScopeTone tone, float alpha = 1f, float w = 3f, float h = 12f) => Fill(x, y, w, h, tone, alpha);

    /// <summary>The navy text plate behind a block (y down, page units). Drawn straight to the buffer: Open mode never turns it into brackets.</summary>
    public void Plate(float x, float y, float w, float h, bool warn, PlateCut cut = PlateCut.None)
    {
        if (w <= 0f || h <= 0f) return;
        HudPlate.Fill(q, Edge(X(x)), Edge(Y(y + h)), Edge(X(x + w)), Edge(Y(y)), warn ? HudPlate.NavyWarn : HudPlate.Navy, cut, HudPlate.Chamfer * u);
    }

    public ScopeRect OpenTag(ReadOnlySpan<char> s, float x, float y, ScopeTone tone = Ink, float size = 12f, ScopeAlign align = ScopeAlign.Left, float pad = 3f, float alpha = 1f)
    {
        ScopeRect box = TagBox(s, x, y, size, align, pad);
        Fill(box.X, box.Y + 1f, 2f, box.H - 2f, tone, alpha);
        Text(s, box.X + box.W / 2f + 1f, box.Y + box.H / 2f + 0.5f, tone, size, ScopeAlign.Center, true, alpha);
        Line(box.X, box.Y + box.H, box.X + box.W, box.Y + box.H, tone, alpha * 0.55f);
        return box;
    }
}

internal sealed partial class ScopeCanvas
{
    public bool Open { get; set; }

    private bool chipSet;
    private float chipX, chipY, chipW, chipH;
    private ScopeTone chipTone;

    private void Chip(float x, float y, float w, float h, ScopeTone tone)
    {
        chipSet = true;
        chipX = x; chipY = y; chipW = w; chipH = h;
        chipTone = tone;
    }

    private bool KeepFill(float x, float y, float w, float h, ScopeTone tone, float alpha)
    {
        if (!Open) return true;
        InkFill fill = PageInk.Fill(w, h, tone, alpha);
        if (fill == InkFill.Chip)
        {
            Chip(x, y, w, h, tone);
        }
        return fill == InkFill.Draw;
    }

    private bool KeepPoly(ScopeTone tone, float alpha) => !Open || PageInk.Poly(tone, alpha);

    private bool OpenBox(float x, float y, float w, float h, ScopeTone tone, float alpha, float lw, ScopeTone fill, float fillAlpha, bool chamfered)
    {
        if (!Open) return false;
        InkBox box = PageInk.Box(w, h, tone, fill, fillAlpha, chamfered, out _, out bool chip);
        if (box == InkBox.Draw) return false;
        if (chip) Chip(x, y, w, h, fill);
        if (box == InkBox.Brackets) Box(x, y, w, h, tone, alpha, Math.Max(lw, 1f));
        return true;
    }

    private void PageText(ReadOnlySpan<char> s, float x, float y, float size, ref ScopeTone tone, ref bool bold, ref float alpha)
    {
        bool onChip = chipSet && x >= chipX - 6f && x <= chipX + chipW + 6f && y >= chipY - 6f && y <= chipY + chipH + 6f;
        bool digits = (tone == Dim || tone == Faint) && !bold && size <= HudType.Label && PageInk.HasDigit(s);
        PageInk.Text(ref tone, ref bold, ref alpha, size, digits, onChip, chipTone);
    }
}

internal readonly struct ScopeRect
{
    public readonly float X, Y, W, H;
    public ScopeRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
}

internal sealed partial class ScopeCanvas
{
    public void Chevron(float x, float y, float hdg, float size, ScopeTone tone = Ink, bool fill = false, float alpha = 1f, float w = 1f)
    {
        int n = Load(ScopeShapes.Chevron, 4, x, y, size, hdg);
        if (fill) FillPoly(n, tone, alpha);
        Path(n, tone, alpha, w);
    }

    public void Diamond(float x, float y, float r, ScopeTone tone = Ink, bool fill = false, float alpha = 1f, float w = 1f)
    {
        int n = Load(ScopeShapes.Diamond, 4, x, y, r);
        if (fill) FillPoly(n, tone, alpha);
        Path(n, tone, alpha, w);
    }

    public void Tri(float x, float y, float dirDeg, float size, ScopeTone tone = Ink, bool fill = true, float alpha = 1f, float w = 1f)
    {
        int n = Load(ScopeShapes.Triangle, 3, x, y, size, dirDeg);
        if (fill) FillPoly(n, tone, alpha);
        Path(n, tone, alpha, w);
    }

    public void Jet(float x, float y, float hdg, float halfLength, ScopeTone tone = Ink, bool fill = false, float fillAlpha = 1f, float alpha = 1f, float w = 1f)
    {
        int n = Load(ScopeShapes.Jet, ScopeShapes.JetPoints, x, y, halfLength, hdg);
        if (fill) FillPoly(n, tone, fillAlpha);
        Path(n, tone, alpha, w);
    }

    public void Brackets(float x, float y, float w, float h, float len = 8f, ScopeTone tone = Ink, float alpha = 1f, float lw = 1f)
    {
        float r = x + w - lw, b = y + h - lw;
        Line(x, y, x + len, y, tone, alpha, lw); Line(x, y, x, y + len, tone, alpha, lw);
        Line(r, y, r - len, y, tone, alpha, lw); Line(r, y, r, y + len, tone, alpha, lw);
        Line(x, b, x + len, b, tone, alpha, lw); Line(x, b, x, b - len, tone, alpha, lw);
        Line(r, b, r - len, b, tone, alpha, lw); Line(r, b, r, b - len, tone, alpha, lw);
    }

    public void Check(float x, float y, float size, ScopeTone tone = Ink, float alpha = 1f, float w = 1f)
    {
        Line(x - size * 0.5f, y, x - size * 0.15f, y + size * 0.4f, tone, alpha, w);
        Line(x - size * 0.15f, y + size * 0.4f, x + size * 0.55f, y - size * 0.45f, tone, alpha, w);
    }

    public void Cross(float x, float y, float size, ScopeTone tone = Ink, float alpha = 1f, float w = 1f)
    {
        Line(x - size / 2f, y - size / 2f, x + size / 2f, y + size / 2f, tone, alpha, w);
        Line(x - size / 2f, y + size / 2f, x + size / 2f, y - size / 2f, tone, alpha, w);
    }

    public ScopeRect PlateTag(ReadOnlySpan<char> s, float x, float y, ScopeTone tone = Ink, float size = 12f, ScopeAlign align = ScopeAlign.Left, float pad = 3f, float alpha = 1f) =>
        OpenTag(s, x, y, tone, size, align, pad, alpha);

    private static ScopeRect TagBox(ReadOnlySpan<char> s, float x, float y, float size, ScopeAlign align, float pad)
    {
        float w = Mathf.Round(TextW(s, size) + pad * 2f), h = size + 5f;
        return new ScopeRect(Mathf.Round(align == ScopeAlign.Right ? x - w : align == ScopeAlign.Center ? x - w / 2f : x), Mathf.Round(y - h / 2f), w, h);
    }

    public void Stamp(ReadOnlySpan<char> s, float x, float y, ScopeTone tone = Ink, float size = 14f, float angle = 0f, float alpha = 1f)
    {
        Text(s, x, y + 1f, tone, size, ScopeAlign.Center, true, alpha);
    }

    public void Bar(float x, float y, float w, float h, float frac, ScopeTone tone = Ink, int segs = 0)
    {
        frac = Scalar.Clamp01(frac);
        if (segs > 0)
        {
            float sw = (w - (segs - 1)) / segs; int lit = (int)Mathf.Round(frac * segs);
            for (int i = 0; i < segs; i++) Fill(Mathf.Round(x + i * (sw + 1f)), y, Math.Max(1f, Mathf.Round(sw)), h, i < lit ? tone : Faint);
            return;
        }
        float fw = Mathf.Round(w * frac);
        if (fw < w) Fill(x + fw, y, w - fw, h, Faint);
        if (fw > 0f) Fill(x, y, fw, h, tone);
    }

    public void BarTick(float x, float y, float w, float h, float at, ScopeTone tone = Amber, ReadOnlySpan<char> label = default, bool up = false, ScopeAlign align = ScopeAlign.Center)
    {
        float tx = Mathf.Round(x + w * Scalar.Clamp01(at));
        Line(tx, y - 3f, tx, y + h + 3f, tone);
        if (!label.IsEmpty) Text(label, tx, up ? y - 11f : y + h + 11f, tone, 12f, align);
    }
}
