using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal enum PlateCut : byte { None, BottomLeft, BottomRight }

/// <summary>The one backing for mod text. Vanilla+: the game's navy plate, opaque enough to read over white cloud. Default: none, like the
/// original cyan visor HUD: its text floats on the sky and its navy text edge carries it over cloud. Never tied to Shade.</summary>
internal static class HudPlate
{
    private static readonly Rgba NavySolid = new Rgba(0.020f, 0.051f, 0.078f, 0.92f), NavyWarnSolid = new Rgba(0.012f, 0.031f, 0.047f, 0.95f);

    public static Rgba Navy => HudLooks.Default ? default : NavySolid;
    public static Rgba NavyWarn => HudLooks.Default ? default : NavyWarnSolid;
    public static readonly Rgba Key = new Rgba(0f, 0.035f, 0f, 0.85f);
    public static Color NavyColor => C(Navy);
    public static Color NavyWarnColor => C(NavyWarn);

    private static Color C(Rgba c) => new Color(c.R, c.G, c.B, c.A);

    public const float Chamfer = 8f, PadX = 12f, PadY = 4f, KeyExtra = 2f;

    /// <summary>A plate in y-up buffer space (x0 &lt; x1, y0 &lt; y1), optionally with one bottom corner cut like the game's plates. At most 3 quads.</summary>
    public static void Fill(AvQuadBuffer q, float x0, float y0, float x1, float y1, Rgba c, PlateCut cut = PlateCut.None, float chamfer = Chamfer)
    {
        if (!(x1 > x0 && y1 > y0) || !(c.A > 0f)) return;
        float k = System.Math.Min(chamfer, System.Math.Min(x1 - x0, y1 - y0));
        if (cut == PlateCut.None || !(k > 0f)) { AvStrokes.Fill(q, x0, y0, x1 - x0, y1 - y0, c); return; }
        if (cut == PlateCut.BottomLeft)
        {
            AvStrokes.Fill(q, x0 + k, y0, x1 - x0 - k, y1 - y0, c);
            AvStrokes.Fill(q, x0, y0 + k, k, y1 - y0 - k, c);
            q.Add(x0, y0 + k, x0 + k, y0 + k, x0 + k, y0, x0 + k, y0, c, c, c, c);
            return;
        }
        AvStrokes.Fill(q, x0, y0, x1 - x0 - k, y1 - y0, c);
        AvStrokes.Fill(q, x1 - k, y0 + k, k, y1 - y0 - k, c);
        q.Add(x1, y0 + k, x1 - k, y0 + k, x1 - k, y0, x1 - k, y0, c, c, c, c);
    }

    /// <summary>A w-wide frame inside the plate's edge, following the same cut so it never overhangs the chamfer.</summary>
    public static void Frame(AvQuadBuffer q, float x0, float y0, float x1, float y1, float w, Rgba c, PlateCut cut = PlateCut.None, float chamfer = Chamfer)
    {
        if (!(x1 - x0 > 2f * w && y1 - y0 > 2f * w)) return;
        float k = cut == PlateCut.None ? 0f : System.Math.Min(chamfer, System.Math.Min(x1 - x0, y1 - y0));
        float bl = cut == PlateCut.BottomLeft ? k : 0f, br = cut == PlateCut.BottomRight ? k : 0f;
        AvStrokes.Fill(q, x0, y1 - w, x1 - x0, w, c);
        AvStrokes.Fill(q, x0 + bl, y0, x1 - x0 - bl - br, w, c);
        AvStrokes.Fill(q, x0, y0 + System.Math.Max(w, bl), w, y1 - w - y0 - System.Math.Max(w, bl), c);
        AvStrokes.Fill(q, x1 - w, y0 + System.Math.Max(w, br), w, y1 - w - y0 - System.Math.Max(w, br), c);
        // The cut edge: a w-wide diagonal from the side edge to the bottom edge.
        if (bl > 0f) AvStrokes.Line(q, x0 + w * 0.5f, y0 + bl, x0 + bl, y0 + w * 0.5f, w, c);
        if (br > 0f) AvStrokes.Line(q, x1 - w * 0.5f, y0 + br, x1 - br, y0 + w * 0.5f, w, c);
    }
}

/// <summary>Strokes with a dark keyline under them, so mod vectors read over cloud and snow. The keyline fades with the stroke.</summary>
internal static class HudKey
{
    private static Rgba KeyFor(Rgba c) => HudPlate.Key.WithAlpha(HudPlate.Key.A * c.A);

    public static void Line(AvQuadBuffer q, float ax, float ay, float bx, float by, float w, Rgba c)
    {
        float dx = bx - ax, dy = by - ay, len = (float)System.Math.Sqrt(dx * dx + dy * dy);
        if (!(len > 1e-4f)) return;
        float ex = dx / len * HudPlate.KeyExtra * 0.5f, ey = dy / len * HudPlate.KeyExtra * 0.5f;
        AvStrokes.Line(q, ax - ex, ay - ey, bx + ex, by + ey, w + HudPlate.KeyExtra, KeyFor(c));
        AvStrokes.Line(q, ax, ay, bx, by, w, c);
    }

    public static void Chevron(AvQuadBuffer q, float x, float y, float size, float angleDeg, float w, Rgba c)
    {
        AvStrokes.Chevron(q, x, y, size, angleDeg, w + HudPlate.KeyExtra, KeyFor(c));
        AvStrokes.Chevron(q, x, y, size, angleDeg, w, c);
    }

    public static void Diamond(AvQuadBuffer q, float x, float y, float r, float w, Rgba c)
    {
        AvStrokes.Diamond(q, x, y, r, w + HudPlate.KeyExtra, KeyFor(c));
        AvStrokes.Diamond(q, x, y, r, w, c);
    }
}
