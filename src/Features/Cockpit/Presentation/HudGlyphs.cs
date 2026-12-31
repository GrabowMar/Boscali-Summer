using BoscaliSummer.Core.Ui;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Small line drawings of the HUD, one stroke weight for all of them. Scale 1 is about 12 px.</summary>
internal static class HudGlyphs
{
    // A jet from above, nose up.
    private static readonly float[] JetOutline =
    {
        0f, -1f, 0.13f, -0.62f, 0.15f, -0.3f, 0.7f, 0.3f, 0.7f, 0.46f, 0.18f, 0.38f, 0.16f, 0.62f, 0.38f, 0.86f, 0.38f, 0.98f, 0f, 0.86f,
        -0.38f, 0.98f, -0.38f, 0.86f, -0.16f, 0.62f, -0.18f, 0.38f, -0.7f, 0.46f, -0.7f, 0.3f, -0.15f, -0.3f, -0.13f, -0.62f,
    };

    private static readonly float[] ChaffStrips =
    {
        0f, -4.6f, 70f, -3.8f, -2.6f, 20f, 3.8f, -2.6f, 150f, -1.4f, -0.6f, 120f, 1.6f, 0.2f, 40f,
        -4.6f, 1.6f, 100f, 4.6f, 1.8f, 80f, -2.2f, 4.2f, 160f, 2.4f, 4.4f, 15f,
    };

    public static void Jet(GlassPen g, float x, float y, float half, float deg, ScopeTone tone, float alpha = 1f, float w = GlassType.Thin) => g.Shape(JetOutline, x, y, half, half, deg, tone, alpha, w);

    /// <summary>Every round instrument on the glass: a thin ring, a mark each thirty degrees, the nose at the top.</summary>
    public static void Dial(GlassPen g, float x, float y, float r)
    {
        g.Ring(x, y, r, ScopeTone.Ink, 0.7f, GlassType.Thin);
        for (int deg = 30; deg < 360; deg += 30)
        {
            GlassPen.Polar(deg, 1f, out float ux, out float uy);
            float inner = r - (deg % 90 == 0 ? 7f : 4f);
            g.Line(x + ux * inner, y + uy * inner, x + ux * r, y + uy * r, ScopeTone.Ink, 0.7f, GlassType.Thin);
        }
        g.Shape(GlassShapes.Triangle, x, y - r, 5f, 5f, 0f, ScopeTone.White, 1f, 0f, fill: true);
    }

    /// <summary>The part of a circle out on the ground that lies inside a dial.</summary>
    public static void Within(GlassPen g, float cx, float cy, float dial, float x, float y, float r, ScopeTone tone, float alpha, float w, bool dashed)
    {
        if (!(r > 1f)) return;
        int n = Mathf.Clamp(2 * (int)(r * 0.3f), 24, 120);
        float x0 = x, y0 = y - r, edge = dial * dial;
        bool was = (x0 - cx) * (x0 - cx) + (y0 - cy) * (y0 - cy) <= edge;
        for (int i = 1; i <= n; i++)
        {
            GlassPen.Polar(360f * i / n, r, out float dx, out float dy);
            float x1 = x + dx, y1 = y + dy;
            bool now = (x1 - cx) * (x1 - cx) + (y1 - cy) * (y1 - cy) <= edge;
            if (was && now && (!dashed || (i & 1) == 0)) g.Line(x0, y0, x1, y1, tone, alpha, w);
            x0 = x1; y0 = y1; was = now;
        }
    }

    /// <summary>The steps of a job on one line: done ones are full, the one at hand fills up in a ring, later ones are small and empty.</summary>
    public static void Steps(GlassPen g, float x, float y, float w, int count, int current, float progress, ScopeTone tone)
    {
        const float ring = 11f;
        count = Mathf.Max(1, count);
        float step = count > 1 ? (w - 2f * ring) / (count - 1) : 0f;
        for (int i = 0; i < count; i++)
        {
            float at = x + ring + i * step, half = i == current ? ring + 3f : 8f, next = i + 1 == current ? ring + 3f : 8f;
            if (i + 1 < count) g.Line(at + half, y, at + step - next, y, i < current ? ScopeTone.Ink : ScopeTone.Faint, 1f, i < current ? GlassType.Bold : GlassType.Line);
            if (i < current) g.Diamond(at, y, 6f, ScopeTone.Ink, 1f, GlassType.Thin, fill: true);
            else if (i > current) g.Diamond(at, y, 5f, ScopeTone.Dim, 1f, GlassType.Thin);
            else
            {
                g.Ring(at, y, ring, ScopeTone.Faint, 1f, 4f);
                if (progress > 0.005f) g.Arc(at, y, ring, 0f, 360f * Mathf.Clamp01(progress), tone, 1f, 4f);
                g.Diamond(at, y, 4f, tone, 1f, 0f, fill: true);
            }
        }
    }

    /// <summary>A clock ring that empties as time runs out.</summary>
    public static void Countdown(GlassPen g, float x, float y, float r, float share, ScopeTone tone)
    {
        g.Ring(x, y, r, ScopeTone.Faint, 1f, 3f);
        g.Arc(x, y, r, 0f, 360f * Mathf.Clamp01(share), tone, 1f, 3f);
        g.Line(x, y, x, y - r * 0.55f, tone, 1f, GlassType.Thin);
        g.Line(x, y, x + r * 0.4f, y, tone, 1f, GlassType.Thin);
    }

    public static void Flare(GlassPen g, float x, float y, float s, ScopeTone tone)
    {
        g.Disc(x, y + 3f * s, 1.8f * s, tone);
        g.Line(x, y + 0.5f * s, x, y - 6f * s, tone, 1f, GlassType.Thin);
        for (int side = -1; side <= 1; side += 2)
        {
            g.Line(x + side * 1.4f * s, y + s, x + side * 3.5f * s, y - s, tone, 1f, GlassType.Thin);
            g.Line(x + side * 3.5f * s, y - s, x + side * 5f * s, y - 5f * s, tone, 1f, GlassType.Thin);
        }
    }

    public static void Chaff(GlassPen g, float x, float y, float s, ScopeTone tone)
    {
        for (int k = 0; k < ChaffStrips.Length; k += 3)
        {
            GlassPen.Polar(ChaffStrips[k + 2], 1.5f * s, out float dx, out float dy);
            float px = x + ChaffStrips[k] * s, py = y + ChaffStrips[k + 1] * s;
            g.Line(px - dx, py - dy, px + dx, py + dy, tone, 1f, GlassType.Thin);
        }
    }

    public static void Jammer(GlassPen g, float x, float y, float s, ScopeTone tone)
    {
        g.Line(x, y - s, x, y + 6f * s, tone, 1f, GlassType.Thin);
        g.Line(x - 2f * s, y + 6f * s, x + 2f * s, y + 6f * s, tone, 1f, GlassType.Thin);
        g.Disc(x, y - 2f * s, 1.2f * s, tone);
        for (int ring = 0; ring < 2; ring++)
        {
            float r = (ring == 0 ? 3.5f : 6f) * s;
            g.Arc(x, y - 2f * s, r, 57f, 123f, tone, 1f, GlassType.Thin);
            g.Arc(x, y - 2f * s, r, 237f, 303f, tone, 1f, GlassType.Thin);
        }
    }

    public static void Darts(GlassPen g, float x, float y, float s, ScopeTone tone)
    {
        for (int i = -1; i <= 1; i++)
        {
            float mid = x + i * 3.5f * s, tip = y - (i == 0 ? 5.5f : 3.5f) * s;
            g.Line(mid, tip, mid, y + 5f * s, tone, 1f, GlassType.Thin);
            g.Line(mid - 1.4f * s, tip + 2.2f * s, mid, tip, tone, 1f, GlassType.Thin);
            g.Line(mid, tip, mid + 1.4f * s, tip + 2.2f * s, tone, 1f, GlassType.Thin);
        }
    }

    public static void Clock(GlassPen g, float x, float y, float r, float hours, ScopeTone tone)
    {
        g.Ring(x, y, r, tone, 1f, GlassType.Thin);
        if (float.IsNaN(hours)) return;
        GlassPen.Polar(hours % 12f * 30f, r * 0.5f, out float hx, out float hy);
        GlassPen.Polar(hours % 1f * 360f, r * 0.75f, out float mx, out float my);
        g.Line(x, y, x + hx, y + hy, tone, 1f, GlassType.Thin);
        g.Line(x, y, x + mx, y + my, tone, 1f, GlassType.Thin);
    }

    /// <summary>A ring with an arrow through it, pointing where the wind goes.</summary>
    public static void Wind(GlassPen g, float x, float y, float r, float deg, ScopeTone tone)
    {
        g.Ring(x, y, r, tone, 0.5f, GlassType.Thin);
        GlassPen.Polar(deg, r * 0.8f, out float dx, out float dy);
        g.Line(x - dx, y - dy, x + dx * 0.4f, y + dy * 0.4f, tone, 1f, GlassType.Line);
        g.Arrow(x + dx * 0.5f, y + dy * 0.5f, deg, r * 0.5f, tone, 1f, 0f, fill: true);
    }

    /// <summary>A cloud whose underside fills with the cover, and strokes of rain below it.</summary>
    public static void Cloud(GlassPen g, float x, float y, float r, float cover, int rain, ScopeTone tone)
    {
        float low = y + r * 0.45f;
        g.Arc(x - r * 0.5f, low - r * 0.35f, r * 0.35f, 180f, 360f, tone, 1f, GlassType.Thin);
        g.Arc(x, low - r * 0.55f, r * 0.55f, 290f, 430f, tone, 1f, GlassType.Thin);
        g.Arc(x + r * 0.6f, low - r * 0.3f, r * 0.3f, 0f, 180f, tone, 1f, GlassType.Thin);
        g.Line(x - r * 0.5f, low, x + r * 0.6f, low, tone, 1f, GlassType.Thin);
        if (cover > 0f) g.Fill(x - r * 0.5f, low - r * 0.4f, r * 1.1f * Mathf.Clamp01(cover), r * 0.4f, tone, 0.8f);
        for (int i = 0; i < rain; i++) g.Line(x - r * 0.3f + i * r * 0.4f, low + 3f, x - r * 0.5f + i * r * 0.4f, low + 3f + r * 0.6f, tone, 1f, GlassType.Thin);
    }
}
