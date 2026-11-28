using System;
using UnityEngine;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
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

        public void Frame(float x, float y, float w, float h)
        {
            Box(x, y, w, h, Dim, 0.75f);
            Line(x + 0.5f, y + 0.5f, x + 7.5f, y + 0.5f, Ink); Line(x + 0.5f, y + 0.5f, x + 0.5f, y + 7.5f, Ink);
            Line(x + w - 0.5f, y + 0.5f, x + w - 7.5f, y + 0.5f, Ink); Line(x + w - 0.5f, y + 0.5f, x + w - 0.5f, y + 7.5f, Ink);
            Line(x + w - 0.5f, y + h - 0.5f, x + w - 7.5f, y + h - 0.5f, Ink); Line(x + w - 0.5f, y + h - 0.5f, x + w - 0.5f, y + h - 7.5f, Ink);
            Line(x + 0.5f, y + h - 0.5f, x + 7.5f, y + h - 0.5f, Ink); Line(x + 0.5f, y + h - 0.5f, x + 0.5f, y + h - 7.5f, Ink);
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
            float w = Mathf.Round(TextW(s, size) + 14f), h = size + 8f;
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
}
