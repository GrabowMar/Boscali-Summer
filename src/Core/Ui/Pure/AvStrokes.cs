using System;

namespace BoscaliSummer.Core.Ui.Pure;

/// <summary>
/// Fixed-size store of coloured four-corner shapes for HUD and map line art, with a content hash so unchanged drawings are
/// not uploaded again and a flag when it is full.
/// </summary>
public sealed class AvQuadBuffer
{
    public AvQuadBuffer(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
        X = new float[4 * capacity];
        Y = new float[4 * capacity];
        C = new Rgba[4 * capacity];
    }

    public int Capacity { get; private set; }

    /// <summary>Makes room instead of dropping strokes when it is full.</summary>
    public bool Grows { get; set; }
    public int Count { get; private set; }
    public bool Overflowed { get; private set; }
    public ulong ContentHash { get; private set; }

    public float[] X { get; private set; }
    public float[] Y { get; private set; }
    public Rgba[] C { get; private set; }

    public void Clear()
    {
        Count = 0;
        Overflowed = false;
        ContentHash = 0;
        if (FollowStyle)
        {
            Glow = StyleGlow;
            GlowAlpha = StyleGlowAlpha;
        }
    }

    public bool Hashing { get; set; } = true;
    public float Glow { get; set; }
    public float GlowAlpha { get; set; } = 0.3f;

    /// <summary>Takes the HUD style's halo at every Clear, so a style switch restyles the next repaint.</summary>
    public bool FollowStyle { get; set; }
    public static float StyleGlow, StyleGlowAlpha = 0.3f;

    private bool Grow()
    {
        if (!Grows) return false;
        int size = 4 * (Capacity *= 2);
        float[] x = X, y = Y;
        Rgba[] c = C;
        Array.Resize(ref x, size);
        Array.Resize(ref y, size);
        Array.Resize(ref c, size);
        (X, Y, C) = (x, y, c);
        return true;
    }

    private void Fold(float v) => ContentHash = (ContentHash ^ (uint)BitConverter.SingleToInt32Bits(v)) * 1099511628211UL;

    public bool Add(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3,
                     Rgba c0, Rgba c1, Rgba c2, Rgba c3)
    {
        if (Count >= Capacity && !Grow())
        {
            Overflowed = true;
            return false;
        }

        int i = Count * 4;
        X[i] = x0; Y[i] = y0; C[i] = c0;
        X[i + 1] = x1; Y[i + 1] = y1; C[i + 1] = c1;
        X[i + 2] = x2; Y[i + 2] = y2; C[i + 2] = c2;
        X[i + 3] = x3; Y[i + 3] = y3; C[i + 3] = c3;
        Count++;
        if (!Hashing) return true;
        Fold(x0); Fold(y0); Fold(x1); Fold(y1); Fold(x2); Fold(y2); Fold(x3); Fold(y3);
        Fold(c0.R); Fold(c0.G); Fold(c0.B); Fold(c0.A);
        Fold(c1.R); Fold(c1.G); Fold(c1.B); Fold(c1.A);
        Fold(c2.R); Fold(c2.G); Fold(c2.B); Fold(c2.A);
        Fold(c3.R); Fold(c3.G); Fold(c3.B); Fold(c3.A);
        return true;
    }
}

/// <summary>
/// Draws lines, dashes, arcs, rings, corner brackets, chevrons, diamonds and filled boxes as quads for HUD and map symbols,
/// with soft edges and glow; pure maths.
/// </summary>
public static class AvStrokes
{
    public static bool Line(AvQuadBuffer b, float ax, float ay, float bx, float by, float width, Rgba c, float feather = 0f)
    {
        if (float.IsNaN(ax) || float.IsNaN(ay) || float.IsNaN(bx) || float.IsNaN(by)) return true;

        float dx = bx - ax, dy = by - ay;
        float len = (float)System.Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-4f) return true;

        float nx = -dy / len, ny = dx / len;
        float hw = width * 0.5f;

        bool ok = AddStrip(b, ax, ay, bx, by, nx, ny, hw, -hw, c, c);
        if (feather > 0f)
        {
            Rgba fade = c.WithAlpha(0f);
            ok &= AddStrip(b, ax, ay, bx, by, nx, ny, hw, hw + feather, c, fade);
            ok &= AddStrip(b, ax, ay, bx, by, nx, ny, -hw, -(hw + feather), c, fade);
        }
        if (b.Glow > 0f)
        {
            float g = hw + System.Math.Max(feather, width * b.Glow);
            Rgba halo = c.WithAlpha(c.A * b.GlowAlpha), none = c.WithAlpha(0f);
            ok &= AddStrip(b, ax, ay, bx, by, nx, ny, hw, g, halo, none);
            ok &= AddStrip(b, ax, ay, bx, by, nx, ny, -hw, -g, halo, none);
        }
        return ok;
    }

    public static bool DashedLine(AvQuadBuffer b, float ax, float ay, float bx, float by, float dash, float gap, float width, Rgba c) =>
        DashedLine(b, ax, ay, bx, by, dash, gap, width, c, 0f);

    public static bool DashedLine(AvQuadBuffer b, float ax, float ay, float bx, float by, float dash, float gap, float width, Rgba c, float offset)
    {
        if (float.IsNaN(ax) || float.IsNaN(ay) || float.IsNaN(bx) || float.IsNaN(by)) return true;
        if (dash <= 0f || gap < 0f) return true;

        float dx = bx - ax, dy = by - ay;
        float len = (float)System.Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-4f) return true;

        float ux = dx / len, uy = dy / len;
        float period = dash + gap;
        float phase = period > 0f ? ((offset % period) + period) % period : 0f;
        bool ok = true;
        float t = -phase;
        while (t < len)
        {
            float t0 = t < 0f ? 0f : t;
            float t1 = System.Math.Min(t + dash, len);
            if (t1 > t0)
                ok &= Line(b, ax + ux * t0, ay + uy * t0, ax + ux * t1, ay + uy * t1, width, c);
            t += period;
        }
        return ok;
    }

    public static bool Polyline(AvQuadBuffer b, float[] xs, float[] ys, int count, bool closed, float width, Rgba c)
    {
        if (xs == null || ys == null) return true;
        int n = System.Math.Min(count, System.Math.Min(xs.Length, ys.Length));
        if (n < 2) return true;

        bool ok = true;
        for (int i = 0; i < n - 1; i++)
            ok &= Line(b, xs[i], ys[i], xs[i + 1], ys[i + 1], width, c);
        if (closed)
            ok &= Line(b, xs[n - 1], ys[n - 1], xs[0], ys[0], width, c);
        return ok;
    }

    public static bool Arc(AvQuadBuffer b, float cx, float cy, float radius, float fromDeg, float toDeg, int segments, float width, Rgba c) =>
        Arc(b, cx, cy, radius, fromDeg, toDeg, segments, width, c, 0f);

    public static bool Arc(AvQuadBuffer b, float cx, float cy, float radius, float fromDeg, float toDeg, int segments, float width, Rgba c, float feather)
    {
        if (float.IsNaN(cx) || float.IsNaN(cy) || float.IsNaN(radius) || float.IsNaN(fromDeg) || float.IsNaN(toDeg)) return true;
        if (radius <= 0f) return true;

        int segs = segments < 1 ? 1 : segments > 256 ? 256 : segments;
        float hw = width * 0.5f;

        double fromRad = fromDeg * System.Math.PI / 180.0;
        double stepRad = (toDeg - fromDeg) * System.Math.PI / 180.0 / segs;
        Rgba fade = feather > 0f ? c.WithAlpha(0f) : default;

        bool ok = true;
        for (int i = 0; i < segs; i++)
        {
            double a0 = fromRad + stepRad * i;
            double a1 = fromRad + stepRad * (i + 1);
            float cosA = (float)System.Math.Cos(a0), sinA = (float)System.Math.Sin(a0);
            float cosB = (float)System.Math.Cos(a1), sinB = (float)System.Math.Sin(a1);

            float outerAx = cx + cosA * (radius + hw), outerAy = cy + sinA * (radius + hw);
            float outerBx = cx + cosB * (radius + hw), outerBy = cy + sinB * (radius + hw);
            float innerBx = cx + cosB * (radius - hw), innerBy = cy + sinB * (radius - hw);
            float innerAx = cx + cosA * (radius - hw), innerAy = cy + sinA * (radius - hw);

            ok &= b.Add(outerAx, outerAy, outerBx, outerBy, innerBx, innerBy, innerAx, innerAy, c, c, c, c);
            if (feather > 0f)
            {
                float fo = radius + hw + feather, fi = System.Math.Max(0f, radius - hw - feather);
                ok &= b.Add(outerAx, outerAy, outerBx, outerBy, cx + cosB * fo, cy + sinB * fo, cx + cosA * fo, cy + sinA * fo, c, c, fade, fade);
                ok &= b.Add(innerAx, innerAy, innerBx, innerBy, cx + cosB * fi, cy + sinB * fi, cx + cosA * fi, cy + sinA * fi, c, c, fade, fade);
            }
            if (b.Glow > 0f)
            {
                float g = width * b.Glow, ro = radius + hw + System.Math.Max(feather, g), ri = System.Math.Max(0f, radius - hw - System.Math.Max(feather, g));
                Rgba halo = c.WithAlpha(c.A * b.GlowAlpha), none = c.WithAlpha(0f);
                ok &= b.Add(outerAx, outerAy, outerBx, outerBy, cx + cosB * ro, cy + sinB * ro, cx + cosA * ro, cy + sinA * ro, halo, halo, none, none);
                ok &= b.Add(innerAx, innerAy, innerBx, innerBy, cx + cosB * ri, cy + sinB * ri, cx + cosA * ri, cy + sinA * ri, halo, halo, none, none);
            }
        }
        return ok;
    }

    public static bool Ring(AvQuadBuffer b, float cx, float cy, float radius, int segments, float width, Rgba c) =>
        Arc(b, cx, cy, radius, 0f, 360f, segments, width, c, 0f);

    public static bool DashedRing(AvQuadBuffer b, float cx, float cy, float radius, int dashes, float dutyCycle, float width, Rgba c) =>
        DashedRing(b, cx, cy, radius, dashes, dutyCycle, width, c, 0f);

    public static bool DashedRing(AvQuadBuffer b, float cx, float cy, float radius, int dashes, float dutyCycle, float width, Rgba c, float offsetDeg)
    {
        if (dashes < 1) return true;

        float step = 360f / dashes;
        float dashSpan = step * dutyCycle;

        bool ok = true;
        for (int i = 0; i < dashes; i++)
        {
            float from = offsetDeg + i * step;
            ok &= Arc(b, cx, cy, radius, from, from + dashSpan, 2, width, c, 0f);
        }
        return ok;
    }

    public static bool Bracket(AvQuadBuffer b, float x, float y, float w, float h, float arm, float width, Rgba c)
    {
        if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(w) || float.IsNaN(h)) return true;

        float a = arm;
        float halfW = w * 0.5f, halfH = h * 0.5f;
        if (a > halfW) a = halfW;
        if (a > halfH) a = halfH;

        bool ok = true;
        ok &= Line(b, x, y, x + a, y, width, c);
        ok &= Line(b, x, y, x, y + a, width, c);
        ok &= Line(b, x + w, y, x + w - a, y, width, c);
        ok &= Line(b, x + w, y, x + w, y + a, width, c);
        ok &= Line(b, x + w, y + h, x + w - a, y + h, width, c);
        ok &= Line(b, x + w, y + h, x + w, y + h - a, width, c);
        ok &= Line(b, x, y + h, x + a, y + h, width, c);
        ok &= Line(b, x, y + h, x, y + h - a, width, c);
        return ok;
    }

    public static bool Chevron(AvQuadBuffer b, float cx, float cy, float size, float angleDeg, float width, Rgba c)
    {
        if (float.IsNaN(cx) || float.IsNaN(cy) || float.IsNaN(size) || float.IsNaN(angleDeg)) return true;

        double rad = angleDeg * System.Math.PI / 180.0;
        float dx = (float)System.Math.Cos(rad), dy = (float)System.Math.Sin(rad);
        float nx = -dy, ny = dx;
        float half = size * 0.5f;

        float tipX = cx + dx * half, tipY = cy + dy * half;
        float baseX = cx - dx * half, baseY = cy - dy * half;

        bool ok = true;
        ok &= Line(b, baseX + nx * half, baseY + ny * half, tipX, tipY, width, c);
        ok &= Line(b, baseX - nx * half, baseY - ny * half, tipX, tipY, width, c);
        return ok;
    }

    public static bool Diamond(AvQuadBuffer b, float cx, float cy, float r, float width, Rgba c)
    {
        bool ok = true;
        ok &= Line(b, cx + r, cy, cx, cy + r, width, c);
        ok &= Line(b, cx, cy + r, cx - r, cy, width, c);
        ok &= Line(b, cx - r, cy, cx, cy - r, width, c);
        ok &= Line(b, cx, cy - r, cx + r, cy, width, c);
        return ok;
    }

    public static bool Cross(AvQuadBuffer b, float cx, float cy, float r, float width, Rgba c)
    {
        bool ok = true;
        ok &= Line(b, cx - r, cy, cx + r, cy, width, c);
        ok &= Line(b, cx, cy - r, cx, cy + r, width, c);
        return ok;
    }

    public static bool Fill(AvQuadBuffer b, float x, float y, float w, float h, Rgba c)
    {
        if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(w) || float.IsNaN(h)) return true;
        return b.Add(x, y, x + w, y, x + w, y + h, x, y + h, c, c, c, c);
    }

    private static bool AddStrip(AvQuadBuffer b, float ax, float ay, float bx, float by, float nx, float ny,
                                  float r0, float r1, Rgba c0, Rgba c1) =>
        b.Add(ax + nx * r0, ay + ny * r0, bx + nx * r0, by + ny * r0,
              bx + nx * r1, by + ny * r1, ax + nx * r1, ay + ny * r1,
              c0, c0, c1, c1);
}
