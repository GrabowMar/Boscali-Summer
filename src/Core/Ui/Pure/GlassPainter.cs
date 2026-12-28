using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Ui.Pure;

public struct GlassRun
{
    /// <summary>Left, middle or right end of the text, and the middle of its capitals, in units from the top left corner.</summary>
    public float X, Y;
    public float Cap, Width;
    public int Start, Length;
    public GlassFace Face;
    public GlassAlign Align;
    public Rgba Ink;
    public uint Hash;

    public float Left => Align == GlassAlign.Left ? X : Align == GlassAlign.Right ? X - Width : X - Width * 0.5f;
}

/// <summary>
/// One cockpit display as lines, areas and texts, in units of <see cref="GlassRules"/> from the top left corner. Pages draw on it in pure
/// code; the game puts the result on the glass and the tests put the same result into pictures. Drawing allocates nothing.
/// </summary>
public sealed class GlassPainter
{
    public readonly AvQuadBuffer Quads;
    public readonly GlassRun[] Runs;
    public readonly char[] Chars;
    public int RunCount { get; private set; }
    public int CharCount { get; private set; }

    public float W { get; private set; }
    public float H { get; private set; }
    public Rgba AccentColour = new Rgba(0.6f, 0.7f, 0.75f);

    /// <summary>Fades everything but the ground.</summary>
    public float Alpha = 1f;
    /// <summary>Brightness of the picture: 1 by day.</summary>
    public float Gain = 1f;

    /// <summary>Set by the tests: collects every breach of the standard.</summary>
    public List<string> Audit;

    private float clipL, clipT, clipR, clipB;

    public GlassPainter(int quads = GlassRules.MaxQuads, int runs = GlassRules.MaxRuns) : this(new AvQuadBuffer(quads), runs) { }

    public GlassPainter(AvQuadBuffer quads, int runs = GlassRules.MaxRuns)
    {
        Quads = quads;
        Runs = new GlassRun[runs];
        Chars = new char[GlassRules.MaxChars];
    }

    public bool Full => W >= GlassRules.FullWidth && H >= GlassRules.FullHeight;

    public void Begin(float width, float height)
    {
        W = width;
        H = height;
        Quads.Clear();
        RunCount = CharCount = 0;
        Alpha = 1f;
        NoClip();
    }

    public void Clip(in GlassRect r)
    {
        clipL = r.X; clipT = r.Y; clipR = r.Right; clipB = r.Bottom;
    }

    public void NoClip()
    {
        clipL = clipT = 0f;
        clipR = W;
        clipB = H;
    }

    public Rgba Colour(GlassInk ink, float alpha = 1f)
    {
        Rgba c = GlassRules.Colour(ink, AccentColour);
        return new Rgba(c.R * Gain, c.G * Gain, c.B * Gain, alpha * Alpha);
    }

    // ---- lines and areas ----

    public void Line(float x0, float y0, float x1, float y1, GlassInk ink, float width = GlassRules.Thin, float alpha = 1f)
    {
        if (!ClipLine(ref x0, ref y0, ref x1, ref y1)) return;
        AvStrokes.Line(Quads, x0, H - y0, x1, H - y1, width, Colour(ink, alpha), 0.22f);
    }

    public void Dashed(float x0, float y0, float x1, float y1, GlassInk ink, float width = GlassRules.Hair, float dash = 2f, float gap = 1.6f, float alpha = 1f)
    {
        if (!ClipLine(ref x0, ref y0, ref x1, ref y1)) return;
        AvStrokes.DashedLine(Quads, x0, H - y0, x1, H - y1, dash, gap, width, Colour(ink, alpha));
    }

    public void Fill(float x, float y, float w, float h, GlassInk ink, float alpha = 1f)
    {
        float r = System.Math.Min(x + w, clipR), b = System.Math.Min(y + h, clipB);
        x = System.Math.Max(x, clipL);
        y = System.Math.Max(y, clipT);
        if (r <= x || b <= y) return;
        AvStrokes.Fill(Quads, x, H - b, r - x, b - y, Colour(ink, alpha));
    }

    public void Fill(in GlassRect r, GlassInk ink, float alpha = 1f) => Fill(r.X, r.Y, r.W, r.H, ink, alpha);

    public void Quad(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3, GlassInk ink, float alpha = 1f)
    {
        Rgba c = Colour(ink, alpha);
        Quads.Add(x0, H - y0, x1, H - y1, x2, H - y2, x3, H - y3, c, c, c, c);
    }

    public void Quad(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3, Rgba colour, float alpha = 1f)
    {
        var c = new Rgba(colour.R * Gain, colour.G * Gain, colour.B * Gain, colour.A * alpha * Alpha);
        Quads.Add(x0, H - y0, x1, H - y1, x2, H - y2, x3, H - y3, c, c, c, c);
    }

    public void Triangle(float x0, float y0, float x1, float y1, float x2, float y2, GlassInk ink, float alpha = 1f) =>
        Quad(x0, y0, x1, y1, x2, y2, x2, y2, ink, alpha);

    public void Box(float x, float y, float w, float h, GlassInk ink, float width = GlassRules.Hair, float alpha = 1f)
    {
        float o = width * 0.5f;
        Line(x, y + o, x + w, y + o, ink, width, alpha);
        Line(x, y + h - o, x + w, y + h - o, ink, width, alpha);
        Line(x + o, y, x + o, y + h, ink, width, alpha);
        Line(x + w - o, y, x + w - o, y + h, ink, width, alpha);
    }

    public void Arc(float cx, float cy, float radius, float fromDeg, float toDeg, GlassInk ink, float width, float alpha = 1f)
    {
        float sweep = System.Math.Abs(toDeg - fromDeg);
        if (sweep < 0.2f) return;
        // Degrees run clockwise from twelve o'clock, as on a dial.
        int n = System.Math.Max(2, (int)System.Math.Ceiling(sweep / 7.5f));
        AvStrokes.Arc(Quads, cx, H - cy, radius, 90f - toDeg, 90f - fromDeg, n, width, Colour(ink, alpha));
    }

    public void Ring(float cx, float cy, float radius, GlassInk ink, float width = GlassRules.Thin, float alpha = 1f) =>
        Arc(cx, cy, radius, 0f, 360f, ink, width, alpha);

    public void Dot(float cx, float cy, float radius, GlassInk ink, float alpha = 1f)
    {
        float k = radius * 0.7071f;
        Quad(cx - radius, cy, cx - k, cy - k, cx + k, cy - k, cx + radius, cy, ink, alpha);
        Quad(cx - radius, cy, cx - k, cy + k, cx + k, cy + k, cx + radius, cy, ink, alpha);
        Triangle(cx - k, cy - k, cx, cy - radius, cx + k, cy - k, ink, alpha);
        Triangle(cx - k, cy + k, cx, cy + radius, cx + k, cy + k, ink, alpha);
    }

    public void Diamond(float cx, float cy, float r, GlassInk ink, float alpha = 1f) =>
        Quad(cx - r, cy, cx, cy - r, cx + r, cy, cx, cy + r, ink, alpha);

    // ---- text ----

    public float Measure(string text, float cap, GlassFace face = GlassFace.Label)
    {
        float w = 0f;
        if (text != null)
            for (int i = 0; i < text.Length; i++) w += GlassFont.Advance(face, text[i]);
        return w * cap / GlassFont.CapHeight(face);
    }

    /// <summary>Writes a text whose capitals are <paramref name="cap"/> high about y. It shrinks to fit <paramref name="room"/>, never below the minimum.</summary>
    public void Text(float x, float y, string text, float cap = GlassRules.Text, GlassInk ink = GlassInk.Data, GlassAlign align = GlassAlign.Left,
        float room = 0f, GlassFace face = GlassFace.Label, float alpha = 1f)
    {
        if (string.IsNullOrEmpty(text)) return;
        int start = CharCount;
        for (int i = 0; i < text.Length && CharCount < Chars.Length; i++) Chars[CharCount++] = text[i];
        Emit(x, y, start, cap, ink, align, room, face, alpha);
    }

    /// <summary>Writes a number with fixed decimals and an optional unit behind it, without building a string.</summary>
    public void Number(float x, float y, double value, int decimals = 0, float cap = GlassRules.Value, GlassInk ink = GlassInk.Data,
        GlassAlign align = GlassAlign.Right, bool sign = false, int pad = 0, string suffix = null, float room = 0f, float alpha = 1f)
    {
        if (Chars.Length - CharCount < 40) { Note("too many characters"); return; }
        int start = CharCount;
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            for (int i = 0; i < System.Math.Max(2, pad); i++) Chars[CharCount++] = '-';
        }
        else
        {
            double round = System.Math.Pow(10, decimals);
            value = System.Math.Round(value * round, MidpointRounding.AwayFromZero) / round;
            if (value == 0) { value = 0; sign = false; }
            if (value < 0) Chars[CharCount++] = '-';
            else if (sign) Chars[CharCount++] = '+';
            Digits(System.Math.Abs(value), decimals, pad);
        }
        if (suffix != null)
            for (int i = 0; i < suffix.Length; i++) Chars[CharCount++] = suffix[i];
        Emit(x, y, start, cap, ink, align, room, GlassFace.Number, alpha);
    }

    /// <summary>Hours, minutes and seconds; without hours 47:54, and from a hundred minutes on 3H12.</summary>
    public void Clock(float x, float y, float seconds, float cap = GlassRules.Text, GlassInk ink = GlassInk.Data, GlassAlign align = GlassAlign.Right, bool hours = true)
    {
        if (Chars.Length - CharCount < 12) { Note("too many characters"); return; }
        int start = CharCount;
        if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f)
        {
            Chars[CharCount++] = '-'; Chars[CharCount++] = '-'; Chars[CharCount++] = ':'; Chars[CharCount++] = '-'; Chars[CharCount++] = '-';
        }
        else
        {
            int s = (int)seconds;
            if (hours) { Digits(s / 3600 % 100, 0, 2); Chars[CharCount++] = ':'; Digits(s / 60 % 60, 0, 2); }
            else if (s < 6000) Digits(s / 60, 0, 2);
            else { Digits(System.Math.Min(99, s / 3600), 0, 0); Chars[CharCount++] = 'H'; Digits(s / 60 % 60, 0, 2); }
            if (hours || s < 6000) { Chars[CharCount++] = ':'; Digits(s % 60, 0, 2); }
        }
        Emit(x, y, start, cap, ink, align, 0f, GlassFace.Number, 1f);
    }

    private void Digits(double value, int decimals, int pad)
    {
        long scale = 1;
        for (int i = 0; i < decimals; i++) scale *= 10;
        long all = (long)System.Math.Round(value * scale), whole = all / scale, part = all % scale;
        int n = 1;
        for (long t = whole; t >= 10; t /= 10) n++;
        n = System.Math.Max(n, pad);
        for (int i = n - 1; i >= 0; i--) { Chars[CharCount + i] = (char)('0' + whole % 10); whole /= 10; }
        CharCount += n;
        if (decimals == 0) return;
        Chars[CharCount++] = '.';
        for (int i = decimals - 1; i >= 0; i--) { Chars[CharCount + i] = (char)('0' + part % 10); part /= 10; }
        CharCount += decimals;
    }

    private void Emit(float x, float y, int start, float cap, GlassInk ink, GlassAlign align, float room, GlassFace face, float alpha)
    {
        int length = CharCount - start;
        if (length == 0) return;
        if (RunCount >= Runs.Length) { Note("too many texts"); CharCount = start; return; }
        float em = 0f;
        uint hash = 2166136261u;
        for (int i = start; i < CharCount; i++)
        {
            em += GlassFont.Advance(face, Chars[i]);
            hash = (hash ^ Chars[i]) * 16777619u;
            if (Audit != null && !GlassFont.Has(Chars[i])) Note("letter missing in the font: " + (int)Chars[i]);
        }
        em /= GlassFont.CapHeight(face);
        if (room > 0f && em * cap > room)
        {
            cap = System.Math.Max(GlassRules.MinCap, room / em);
            // Still too long at the smallest size: cut it, whole letters only.
            while (length > 1 && em * cap > room + 0.01f)
            {
                length--;
                em -= GlassFont.Advance(face, Chars[start + length]) / GlassFont.CapHeight(face);
                if (Audit != null && em * cap <= room + 0.01f) Note("cut: '" + new string(Chars, start, CharCount - start) + "' to '" + new string(Chars, start, length) + "'");
                hash = (hash ^ 0x5Fu) * 16777619u;
            }
            CharCount = start + length;
        }
        ref GlassRun run = ref Runs[RunCount++];
        run.X = x;
        run.Y = y;
        run.Cap = cap;
        run.Width = em * cap;
        run.Start = start;
        run.Length = length;
        run.Face = face;
        run.Align = align;
        run.Ink = Colour(ink, alpha);
        run.Hash = hash;
        if (Audit != null && cap < GlassRules.MinCap - 0.01f) Note("letters of " + cap.ToString("0.0") + " mm: '" + new string(Chars, start, length) + "'");
    }

    private void Note(string text) => Audit?.Add(text);

    /// <summary>For the tests: texts off the glass, texts over each other, and pages that need more than the display has.</summary>
    public void Check()
    {
        if (Audit == null) return;
        if (Quads.Overflowed) Note("too many lines");
        for (int i = 0; i < RunCount; i++)
        {
            ref GlassRun a = ref Runs[i];
            if (a.Ink.A < 0.05f) continue;
            float al = a.Left, ar = al + a.Width, at = a.Y - a.Cap * 0.5f, ab = at + a.Cap;
            if (al < 1f || ar > W - 1f || at < 1f || ab > H - 1f)
                Note("off the glass: '" + new string(Chars, a.Start, a.Length) + "'");
            for (int j = i + 1; j < RunCount; j++)
            {
                ref GlassRun b = ref Runs[j];
                if (b.Ink.A < 0.05f) continue;
                float bl = b.Left, br = bl + b.Width, bt = b.Y - b.Cap * 0.5f, bb = bt + b.Cap;
                // Letters closer than a unit run together at the size the player sees.
                if (al < br + 0.8f && bl < ar + 0.8f && at < bb + 0.9f && bt < ab + 0.9f)
                    Note("overlap: '" + new string(Chars, a.Start, a.Length) + "' and '" + new string(Chars, b.Start, b.Length) + "'");
            }
        }
    }

    // ---- clipping ----

    private bool ClipLine(ref float x0, ref float y0, ref float x1, ref float y1)
    {
        float t0 = 0f, t1 = 1f, dx = x1 - x0, dy = y1 - y0;
        if (!Edge(-dx, x0 - clipL, ref t0, ref t1) || !Edge(dx, clipR - x0, ref t0, ref t1) ||
            !Edge(-dy, y0 - clipT, ref t0, ref t1) || !Edge(dy, clipB - y0, ref t0, ref t1)) return false;
        float ax = x0, ay = y0;
        x0 = ax + t0 * dx; y0 = ay + t0 * dy;
        x1 = ax + t1 * dx; y1 = ay + t1 * dy;
        return true;
    }

    private static bool Edge(float p, float q, ref float t0, ref float t1)
    {
        if (System.Math.Abs(p) < 1e-6f) return q >= 0f;
        float r = q / p;
        if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
        else { if (r < t0) return false; if (r < t1) t1 = r; }
        return true;
    }
}

public readonly struct GlassRect
{
    public readonly float X, Y, W, H;
    public GlassRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
    public float Right => X + W;
    public float Bottom => Y + H;
    public float MidX => X + W * 0.5f;
    public float MidY => Y + H * 0.5f;
    public GlassRect Inset(float d) => new GlassRect(X + d, Y + d, W - 2f * d, H - 2f * d);

    /// <summary>One of n equal columns with the standard gap between them.</summary>
    public GlassRect Column(int i, int n, float gap = GlassRules.Gap)
    {
        float w = (W - gap * (n - 1)) / n;
        return new GlassRect(X + i * (w + gap), Y, w, H);
    }

    public GlassRect Row(int i, int n, float gap = GlassRules.Gap)
    {
        float h = (H - gap * (n - 1)) / n;
        return new GlassRect(X, Y + i * (h + gap), W, h);
    }

    public GlassRect Left(float w) => new GlassRect(X, Y, w, H);
    public GlassRect AfterLeft(float w, float gap = GlassRules.Gap) => new GlassRect(X + w + gap, Y, W - w - gap, H);
    public GlassRect Top(float h) => new GlassRect(X, Y, W, h);
    public GlassRect AfterTop(float h, float gap = GlassRules.Gap) => new GlassRect(X, Y + h + gap, W, H - h - gap);
}
