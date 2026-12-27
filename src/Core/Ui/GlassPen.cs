using System;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Core.Ui;

internal enum GlassAlign : byte { Left, Center, Right }

/// <summary>Sizes on the glass in pixels at 1080p. The game's own readouts are 21 px high with 2 px strokes.</summary>
internal static class GlassType
{
    public const float Label = 18f, Body = 21f, Value = 26f, Alert = 34f, Hero = 42f;
    public const float Thin = 1.5f, Line = 2f, Bold = 3f;
}

/// <summary>
/// Draws strokes and words on a HUD canvas. Coordinates are pixels at 1080p from the middle of the view, x right and y down,
/// so a block keeps the same numbers on the nose glass, on the visor and at every screen shape. Compass angles: 0 up, clockwise.
/// </summary>
internal sealed class GlassPen
{
    private const float Feather = 0.9f;

    private sealed class Word
    {
        public TextMeshProUGUI Text;
        public char[] Chars = new char[24];
        public int Length = -1;
        public float Size;
        public Color Color;
        public GlassAlign Align;
        public Vector2 At = new Vector2(float.NaN, 0f);
        public bool On = true;
    }

    public readonly RectTransform Root;
    private readonly CanvasGroup group;
    private readonly AvVector ink;
    private readonly AvPool<Word> words;
    private readonly TMP_FontAsset font;
    private readonly Material material;
    private readonly float advance;
    private readonly Vector2 centre;
    private readonly Rgba[] tones = new Rgba[9];

    /// <summary>The size of the words, 1 as the game draws them. Row heights scale with it.</summary>
    public float K { get; private set; } = 1f;

    /// <summary>Multiplies every colour drawn until it is set again; Begin puts it back to 1.</summary>
    public float Alpha = 1f;

    private GlassPen(RectTransform root, Vector2 centre, TMP_FontAsset font, Material material)
    {
        Root = root;
        this.centre = centre;
        this.font = font;
        this.material = material;
        advance = AvLabelPool.MeasureFont(font).Advance;
        group = root.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = group.interactable = false;
        ink = AvVector.Create(root, "Strokes", 64);
        ink.Buffer.Grows = true;
        ink.gameObject.layer = root.gameObject.layer;
        RectTransform strokes = ink.rectTransform;
        strokes.anchorMin = strokes.anchorMax = strokes.pivot = new Vector2(0.5f, 0.5f);
        strokes.anchoredPosition = strokes.sizeDelta = Vector2.zero;
        words = new AvPool<Word>(NewWord, Toggle, initialCapacity: 16, maxCapacity: 256);
    }

    /// <summary>A surface over the whole parent, or null while the game has no 3D HUD font yet. Centre is where the parent's middle sits in the view.</summary>
    public static GlassPen On(RectTransform parent, string name, Vector2 centre = default)
    {
        if (parent == null || !VanillaHudStyle.TryGlassFont(out TMP_FontAsset font, out Material material)) return null;
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        go.layer = parent.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = Vector2.zero;
        go.GetComponent<Canvas>().additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
        return new GlassPen(rect, centre, font, material);
    }

    public bool Alive => Root != null;

    /// <summary>Keeps a painter's surface on a parent that may die with the aircraft or the scene. False while there is nothing to draw on.</summary>
    public static bool Ready(ref GlassPen pen, RectTransform parent, string name, Vector2 centre = default)
    {
        if (pen != null && pen.Alive) return true;
        pen = On(parent, name, centre);
        return pen != null;
    }

    public void Begin()
    {
        HudTokens t = VanillaHudStyle.Tokens;
        tones[(int)ScopeTone.Ink] = t.InkRgba;
        tones[(int)ScopeTone.Hi] = t.HiRgba;
        tones[(int)ScopeTone.Dim] = t.InkRgba.WithAlpha(0.68f);
        tones[(int)ScopeTone.Faint] = t.InkRgba.WithAlpha(0.32f);
        tones[(int)ScopeTone.Amber] = t.CautionRgba;
        tones[(int)ScopeTone.Red] = t.WarningRgba;
        tones[(int)ScopeTone.Plate] = new Rgba(0f, 0.02f, 0.01f, Mathf.Lerp(0.5f, 0.92f, TacBoardState.Shade));
        tones[(int)ScopeTone.Bg] = new Rgba(0f, 0.02f, 0.01f, 0.95f);
        tones[(int)ScopeTone.White] = new Rgba(1f, 1f, 1f);
        K = HudGlass.K;
        Alpha = 1f;
        ink.Buffer.Clear();
        words.BeginFrame();
    }

    public void End()
    {
        words.EndFrame();
        ink.Commit();
    }

    /// <summary>Fades or hides the whole surface without a repaint.</summary>
    public void Show(float alpha)
    {
        AvBind.Alpha(group, alpha);
        AvBind.Active(Root.gameObject, alpha > 0.001f);
    }

    public void Destroy()
    {
        if (Root != null) UnityEngine.Object.Destroy(Root.gameObject);
    }

    private Rgba Tone(ScopeTone tone, float alpha)
    {
        Rgba c = tones[(int)tone];
        return c.WithAlpha(c.A * alpha * Alpha);
    }

    /// <summary>A tone as this surface draws it, for pictures placed beside the strokes.</summary>
    public Color Paint(ScopeTone tone, float alpha = 1f)
    {
        Rgba c = Tone(tone, alpha);
        return new Color(c.R, c.G, c.B, c.A);
    }

    /// <summary>A view position in the surface's own canvas space, for pictures placed beside the strokes.</summary>
    public Vector2 Local(float x, float y) => new Vector2(X(x), Y(y));

    private float X(float x) => x - centre.x;
    private float Y(float y) => centre.y - y;

    // ---- strokes ----

    public void Line(float x0, float y0, float x1, float y1, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line) =>
        AvStrokes.Line(ink.Buffer, X(x0), Y(y0), X(x1), Y(y1), w, Tone(tone, alpha), Feather);

    public void Dashes(float x0, float y0, float x1, float y1, float dash, float gap, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line) =>
        AvStrokes.DashedLine(ink.Buffer, X(x0), Y(y0), X(x1), Y(y1), dash, gap, w, Tone(tone, alpha));

    public void Arc(float x, float y, float r, float fromDeg, float toDeg, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line)
    {
        int segments = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(toDeg - fromDeg) * Mathf.Deg2Rad * Mathf.Sqrt(r) * 0.55f), 1, 96);
        AvStrokes.Arc(ink.Buffer, X(x), Y(y), r, 90f - fromDeg, 90f - toDeg, segments, w, Tone(tone, alpha), Feather);
    }

    public void Ring(float x, float y, float r, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line) => Arc(x, y, r, 0f, 360f, tone, alpha, w);

    public void Fill(float x, float y, float w, float h, ScopeTone tone = ScopeTone.Ink, float alpha = 1f)
    {
        if (w > 0f && h > 0f) AvStrokes.Fill(ink.Buffer, X(x), Y(y + h), w, h, Tone(tone, alpha));
    }

    /// <summary>A fill in a colour of its own, such as a team's.</summary>
    public void Swatch(float x, float y, float w, float h, Rgba color) =>
        AvStrokes.Fill(ink.Buffer, X(x), Y(y + h), w, h, color.WithAlpha(color.A * Alpha));

    public void Box(float x, float y, float w, float h, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float line = GlassType.Thin)
    {
        Line(x, y, x + w, y, tone, alpha, line);
        Line(x + w, y, x + w, y + h, tone, alpha, line);
        Line(x + w, y + h, x, y + h, tone, alpha, line);
        Line(x, y + h, x, y, tone, alpha, line);
    }

    public void Brackets(float x, float y, float w, float h, float arm, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float line = GlassType.Line)
    {
        float r = x + w, b = y + h;
        Line(x, y, x + arm, y, tone, alpha, line); Line(x, y, x, y + arm, tone, alpha, line);
        Line(r, y, r - arm, y, tone, alpha, line); Line(r, y, r, y + arm, tone, alpha, line);
        Line(x, b, x + arm, b, tone, alpha, line); Line(x, b, x, b - arm, tone, alpha, line);
        Line(r, b, r - arm, b, tone, alpha, line); Line(r, b, r, b - arm, tone, alpha, line);
    }

    /// <summary>An outline from unit points, x right and y down, turned to a compass angle. A convex outline can be filled.</summary>
    public void Shape(float[] points, float x, float y, float sx, float sy, float deg = 0f, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line, bool fill = false, bool closed = true)
    {
        int n = points.Length / 2;
        float sin = Mathf.Sin(deg * Mathf.Deg2Rad), cos = Mathf.Cos(deg * Mathf.Deg2Rad);
        Vector2 At(int i)
        {
            float px = points[2 * i] * sx, py = points[2 * i + 1] * sy;
            return new Vector2(x + px * cos - py * sin, y + px * sin + py * cos);
        }
        if (fill)
        {
            Rgba c = Tone(tone, alpha);
            Vector2 a = At(0);
            for (int i = 1; i < n - 1; i += 2)
            {
                Vector2 p = At(i), q = At(i + 1), r = i + 2 < n ? At(i + 2) : q;
                ink.Buffer.Add(X(a.x), Y(a.y), X(p.x), Y(p.y), X(q.x), Y(q.y), X(r.x), Y(r.y), c, c, c, c);
            }
        }
        if (w <= 0f) return;
        Vector2 from = At(0);
        for (int i = 1; i < n + (closed ? 1 : 0); i++)
        {
            Vector2 to = At(i % n);
            Line(from.x, from.y, to.x, to.y, tone, alpha, w);
            from = to;
        }
    }

    public void Diamond(float x, float y, float r, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line, bool fill = false) =>
        Shape(GlassShapes.Diamond, x, y, r, r, 0f, tone, alpha, w, fill);

    /// <summary>An arrowhead pointing along a compass angle.</summary>
    public void Arrow(float x, float y, float deg, float size, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line, bool fill = false) =>
        Shape(GlassShapes.Arrow, x, y, size, size, deg, tone, alpha, w, fill);

    public static void Polar(float deg, float r, out float x, out float y)
    {
        x = Mathf.Sin(deg * Mathf.Deg2Rad) * r;
        y = -Mathf.Cos(deg * Mathf.Deg2Rad) * r;
    }

    /// <summary>A bar on a dim track, with a mark at each limit.</summary>
    public void Bar(float x, float y, float w, float h, float fraction, ScopeTone tone = ScopeTone.Ink, float mark = float.NaN)
    {
        Box(x, y, w, h, ScopeTone.Dim, 1f, GlassType.Thin);
        Fill(x + 3f, y + 3f, (w - 6f) * Scalar.Clamp01(fraction), h - 6f, tone);
        if (mark > 0f && mark < 1f) Line(x + 3f + (w - 6f) * mark, y - 4f, x + 3f + (w - 6f) * mark, y + h + 4f, ScopeTone.Amber);
    }

    // ---- words ----

    public float Width(int characters, float size) => characters * size * K * advance;

    /// <summary>Writes one line with the middle of its capitals at y and returns its width.</summary>
    public float Text(ReadOnlySpan<char> text, float x, float y, float size, ScopeTone tone = ScopeTone.Ink, GlassAlign align = GlassAlign.Left, float alpha = 1f)
    {
        if (text.IsEmpty) return 0f;
        Rgba rgba = Tone(tone, alpha);
        float width = Width(text.Length, size);
        if (rgba.A <= 0.004f) return width;
        Word word = words.Rent();
        if (word == null) return width;

        size *= K;
        if (word.Size != size) word.Text.fontSize = word.Size = size;
        var color = new Color(rgba.R, rgba.G, rgba.B, rgba.A);
        if (word.Color != color) word.Text.color = word.Color = color;
        if (word.Align != align || word.Length < 0)
        {
            word.Align = align;
            word.Text.alignment = align == GlassAlign.Left ? TextAlignmentOptions.CaplineLeft : align == GlassAlign.Right ? TextAlignmentOptions.CaplineRight : TextAlignmentOptions.Capline;
            word.Text.rectTransform.pivot = new Vector2(align == GlassAlign.Left ? 0f : align == GlassAlign.Right ? 1f : 0.5f, 0.5f);
            word.At.x = float.NaN;
        }
        if (word.Length != text.Length || !text.SequenceEqual(new ReadOnlySpan<char>(word.Chars, 0, word.Length)))
        {
            if (word.Chars.Length < text.Length) word.Chars = new char[text.Length * 2];
            text.CopyTo(word.Chars);
            word.Length = text.Length;
            word.Text.SetCharArray(word.Chars, 0, text.Length);
        }
        var at = new Vector2(X(x), Y(y));
        if (word.At != at) word.Text.rectTransform.anchoredPosition = word.At = at;
        return width;
    }

    /// <summary>The same line on a dark plate, for warnings that must read against any sky.</summary>
    public float Plate(ReadOnlySpan<char> text, float x, float y, float size, ScopeTone tone, GlassAlign align = GlassAlign.Left, bool frame = true, float alpha = 1f)
    {
        float w = Width(text.Length, size) + 20f, h = size * K * 1.35f;
        float left = align == GlassAlign.Left ? x : align == GlassAlign.Right ? x - w : x - w * 0.5f;
        Fill(left, y - h * 0.5f, w, h, ScopeTone.Plate, alpha);
        if (frame) Box(left, y - h * 0.5f, w, h, tone, alpha, GlassType.Line);
        Text(text, left + w * 0.5f, y, size, tone, GlassAlign.Center, alpha);
        return w;
    }

    private static void Toggle(Word word, bool on)
    {
        if (word.On == on) return;
        word.On = on;
        word.Text.gameObject.SetActive(on);
    }

    private Word NewWord()
    {
        var go = new GameObject("Word", typeof(RectTransform), typeof(TextMeshProUGUI));
        go.layer = Root.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(Root, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = Vector2.zero;
        TextMeshProUGUI text = go.GetComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSharedMaterial = material;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.richText = text.raycastTarget = text.enableAutoSizing = false;
        text.fontFeatures.Remove(UnityEngine.TextCore.OTL_FeatureTag.kern);
        return new Word { Text = text };
    }
}

/// <summary>Unit outlines for GlassPen.Shape: x right, y down, pointing up.</summary>
internal static class GlassShapes
{
    public static readonly float[] Diamond = { 0f, -1f, 1f, 0f, 0f, 1f, -1f, 0f };
    public static readonly float[] Arrow = { 0f, -1f, 0.72f, 0.7f, 0f, 0.28f, -0.72f, 0.7f };
    public static readonly float[] Triangle = { 0f, -1f, 0.87f, 0.6f, -0.87f, 0.6f };
}
