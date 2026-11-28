using System;
using UnityEngine;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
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

        public void Begin(in ScopePalette palette, float unit, float heightPx, float devicePixel = 1f, float textBoost = 1f)
        {
            pal = palette;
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

        public static float EaseOut(float t) { t = 1f - Scalar.Clamp01(t); return 1f - t * t * t; }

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
            DashedPx(ax, ay, bx, by, Math.Max(pixel, Edge(dash * u)), Math.Max(pixel, Edge(gap * u)), Edge(offset * u), lw, c);
        }

        public void Dashed(float x1, float y1, float x2, float y2, ScopeTone tone = Ink, float alpha = 1f, float w = 1f, float offset = 0f) =>
            Line(x1, y1, x2, y2, tone, alpha, w, 4f, 3f, offset);

        private void DashedPx(float ax, float ay, float bx, float by, float dash, float gap, float offset, float lw, Rgba c)
        {
            float dx = bx - ax, dy = by - ay, len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-3f || dash <= 0f) return;
            float ux = dx / len, uy = dy / len, period = dash + gap;
            float pos = -(((offset % period) + period) % period);
            for (; pos < len; pos += period)
            {
                float s0 = Math.Max(pos, 0f), s1 = Math.Min(pos + dash, len);
                if (s1 > s0) AvStrokes.Line(q, ax + ux * s0, ay + uy * s0, ax + ux * s1, ay + uy * s1, lw, c);
            }
        }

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

        public static float TextW(ReadOnlySpan<char> s, float size = 12f) => TextW0(s, HudType.Snap(size) * TextBoost);

        private static float TextW0(ReadOnlySpan<char> s, float size) => (s.Length * ScopeText.DesignAdvance - PageInk.Decimals(s) * (ScopeText.DesignAdvance - PageInk.DotAdvance)) * size;

        public float Text(ReadOnlySpan<char> s, float x, float y, ScopeTone tone = Ink, float size = 12f, ScopeAlign align = ScopeAlign.Left, bool bold = false, float alpha = 1f)
        {
            if (Open) PageText(s, x, y, size, ref tone, ref bold, ref alpha);
            HudStep step = HudType.StepOf(size);
            bold = HudType.Bold(step, tone == Amber || tone == Red);
            float drawn = HudType.Of(step) * TextBoost;
            if (tone == Ink && alpha >= 0.5f && alpha < 0.95f) tone = Dim;
            alpha = HudInk.Text(alpha);
            Rgba c = pal.Of(tone, alpha);

            text?.Draw(s, X(x), Y2(y) - drawn * u * LineNudge, drawn * u, align, new Color(c.R, c.G, c.B, c.A), bold);
            return TextW0(s, drawn);
        }

        private float Y2(float y) => (oy + y - lift) * u;

        public float FitText(ReadOnlySpan<char> s, float x, float y, float maxW, ScopeTone tone = Ink, float size = 12f, float minSize = 12f, ScopeAlign align = ScopeAlign.Left, bool bold = false, float alpha = 1f)
        {
            while (size > minSize && TextW(s, size) > maxW) size -= 1f;
            if (TextW(s, size) > maxW)
            {
                int keep = Math.Max(1, (int)(maxW / (ScopeText.DesignAdvance * HudType.Snap(size) * TextBoost)) - 1);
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
}
