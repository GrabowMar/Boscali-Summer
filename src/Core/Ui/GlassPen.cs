using System;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Ui;

internal enum GlassAlign : byte { Left, Center, Right }

/// <summary>The only sizes on the glass, in pixels at 1080p. Alert is kept for the seconds of an incoming missile.</summary>
internal static class GlassType
{
    public const float Label = 18f, Body = 20f, Value = 28f, Title = 38f, Hero = 40f, Alert = 50f;
    public const float Thin = 1.5f, Line = 2f, Bold = 3f;
}

/// <summary>
/// Draws strokes, words and dark plates on a HUD canvas. Numbers are pixels at 1080p, x right and y down: from the middle of the view,
/// or after Place from the block's own top left corner. Compass angles: 0 up, clockwise. Words always lie above strokes.
/// </summary>
internal sealed class GlassPen
{
    private const float Feather = 0.9f, HaloWidth = 2f, HaloFeather = 4f, HaloAlpha = 0.6f, ChipPad = 8f, SmallRedLift = 0.32f;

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
    private readonly AvVector shade, ink;
    private readonly AvPool<Word> words;
    private readonly TMP_FontAsset font;
    private readonly Material material;
    private readonly float advance;
    private readonly Rgba[] tones = new Rgba[11];
    private Vector2 centre;
    private bool block;

    /// <summary>The size of words and rows, 1 as designed. Always 1 in a block, which scales as a whole.</summary>
    public float K { get; private set; } = 1f;

    /// <summary>Multiplies every colour drawn until it is set again; Begin puts it back to 1.</summary>
    public float Alpha = 1f;

    /// <summary>Dims words and strokes but not the dark plates behind them, which must keep them readable. Begin puts it back to 1.</summary>
    public float Quiet = 1f;

    /// <summary>A soft dark edge under strokes, so they read on bright clouds. Off where a plate lies behind them; Begin turns it on.</summary>
    public bool Halo = true;

    private GlassPen(RectTransform root, Vector2 centre, TMP_FontAsset font, Material material)
    {
        Root = root;
        this.centre = centre;
        this.font = font;
        this.material = material;
        advance = AvLabelPool.MeasureFont(font).Advance;
        group = root.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = group.interactable = false;
        shade = Strokes(root, "Shade");
        ink = Strokes(root, "Strokes");
        words = new AvPool<Word>(NewWord, Toggle, initialCapacity: 16, maxCapacity: 256);
    }

    private static AvVector Strokes(RectTransform root, string name)
    {
        AvVector v = AvVector.Create(root, name, 64);
        v.Buffer.Grows = true;
        v.gameObject.layer = root.gameObject.layer;
        RectTransform rect = v.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = rect.sizeDelta = Vector2.zero;
        return v;
    }

    private static bool TryFont(bool flat, out TMP_FontAsset font, out Material material)
    {
        if (!flat) return VanillaHudStyle.TryGlassFont(out font, out material);
        if (VanillaHudStyle.TryHudFont(out font, out material)) return true;
        font = AvType.Face(AvFace.Mono);
        material = font != null ? font.material : null;
        return font != null;
    }

    /// <summary>
    /// A surface over the whole parent, or null while the game has no 3D HUD font yet. Centre is where the parent's middle sits in the view.
    /// Flat is for a canvas on the screen instead of the glass, where the pilot has no 3D HUD.
    /// </summary>
    public static GlassPen On(RectTransform parent, string name, Vector2 centre = default, bool flat = false)
    {
        if (parent == null || !TryFont(flat, out TMP_FontAsset font, out Material material)) return null;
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
    public static bool Ready(ref GlassPen pen, RectTransform parent, string name, Vector2 centre = default, bool flat = false)
    {
        if (pen != null && pen.Alive) return true;
        pen = On(parent, name, centre, flat);
        return pen != null;
    }

    /// <summary>Makes the surface a block k times its design size, whose numbers count from this corner of the view.</summary>
    public void Place(float x, float y, float k)
    {
        block = true;
        K = 1f;
        centre = default;
        Vector2 view = HudGlass.View, at = new Vector2(x - view.x * 0.5f, view.y * 0.5f - y);
        if (Root.anchoredPosition != at) Root.anchoredPosition = at;
        if (Root.localScale.x != k) Root.localScale = new Vector3(k, k, 1f);
    }

    /// <summary>In a block: moves the corner that the following numbers count from. Begin puts it back.</summary>
    public void Origin(float x, float y) => centre = new Vector2(-x, -y);

    public void Begin()
    {
        if (block) centre = default;
        HudTokens t = VanillaHudStyle.Tokens;
        tones[(int)ScopeTone.Ink] = t.InkRgba;
        tones[(int)ScopeTone.Hi] = HudInk.Lift(t.InkRgba, 0.8f);
        tones[(int)ScopeTone.Dim] = t.InkRgba.WithAlpha(0.68f);
        tones[(int)ScopeTone.Faint] = t.InkRgba.WithAlpha(0.32f);
        tones[(int)ScopeTone.Amber] = t.CautionRgba;
        tones[(int)ScopeTone.Red] = t.WarningRgba;
        tones[(int)ScopeTone.Plate] = new Rgba(0.004f, 0.03f, 0.015f, Mathf.Lerp(PlateAlpha, 0.96f, TacBoardState.Shade));
        tones[(int)ScopeTone.Bg] = new Rgba(0.004f, 0.02f, 0.01f, 0.97f);
        tones[(int)ScopeTone.White] = new Rgba(1f, 1f, 1f);
        tones[(int)ScopeTone.Friend] = new Rgba(0.486f, 0.784f, 1f);
        tones[(int)ScopeTone.Foe] = new Rgba(1f, 0.45f, 0.376f);
        K = block ? 1f : HudGlass.K;
        Alpha = Quiet = 1f;
        Halo = true;
        shade.Buffer.Clear();
        ink.Buffer.Clear();
        words.BeginFrame();
    }

    public void End()
    {
        words.EndFrame();
        shade.Commit();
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
        if (tone != ScopeTone.Plate && tone != ScopeTone.Bg) alpha *= Quiet;
        return c.WithAlpha(c.A * alpha * Alpha);
    }

    /// <summary>A tone as this surface draws it, for pictures placed beside the strokes.</summary>
    public Color Paint(ScopeTone tone, float alpha = 1f)
    {
        Rgba c = Tone(tone, alpha);
        return new Color(c.R, c.G, c.B, c.A);
    }

    private float X(float x) => x - centre.x;
    private float Y(float y) => centre.y - y;

    // ---- strokes ----

    private bool Edged(ScopeTone tone) => Halo && tone != ScopeTone.Plate && tone != ScopeTone.Bg;
    private static Rgba Dark(in Rgba stroke) => new Rgba(0f, 0.02f, 0.01f, HaloAlpha * stroke.A);

    public void Line(float x0, float y0, float x1, float y1, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line)
    {
        Rgba c = Tone(tone, alpha);
        if (Edged(tone)) AvStrokes.Line(shade.Buffer, X(x0), Y(y0), X(x1), Y(y1), w + HaloWidth, Dark(c), HaloFeather);
        AvStrokes.Line(ink.Buffer, X(x0), Y(y0), X(x1), Y(y1), w, c, Feather);
    }

    public void Dashes(float x0, float y0, float x1, float y1, float dash, float gap, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line)
    {
        Rgba c = Tone(tone, alpha);
        if (Edged(tone)) AvStrokes.Line(shade.Buffer, X(x0), Y(y0), X(x1), Y(y1), w + HaloWidth, Dark(c), HaloFeather);
        AvStrokes.DashedLine(ink.Buffer, X(x0), Y(y0), X(x1), Y(y1), dash, gap, w, c);
    }

    public void Arc(float x, float y, float r, float fromDeg, float toDeg, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line)
    {
        Rgba c = Tone(tone, alpha);
        int segments = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(toDeg - fromDeg) * Mathf.Deg2Rad * Mathf.Sqrt(r) * 0.55f), 1, 96);
        if (Edged(tone)) AvStrokes.Arc(shade.Buffer, X(x), Y(y), r, 90f - fromDeg, 90f - toDeg, segments, w + HaloWidth, Dark(c), HaloFeather);
        AvStrokes.Arc(ink.Buffer, X(x), Y(y), r, 90f - fromDeg, 90f - toDeg, segments, w, c, Feather);
    }

    public void Ring(float x, float y, float r, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float w = GlassType.Line) => Arc(x, y, r, 0f, 360f, tone, alpha, w);

    public void Disc(float x, float y, float r, ScopeTone tone = ScopeTone.Ink, float alpha = 1f) => Arc(x, y, r * 0.5f, 0f, 360f, tone, alpha, r);

    public void Fill(float x, float y, float w, float h, ScopeTone tone = ScopeTone.Ink, float alpha = 1f)
    {
        if (w > 0f && h > 0f) AvStrokes.Fill(ink.Buffer, X(x), Y(y + h), w, h, Tone(tone, alpha));
    }

    /// <summary>A fill in a colour of its own, such as a team's.</summary>
    public void Swatch(float x, float y, float w, float h, Rgba color) =>
        AvStrokes.Fill(ink.Buffer, X(x), Y(y + h), w, h, color.WithAlpha(color.A * Alpha * Quiet));

    public void Box(float x, float y, float w, float h, ScopeTone tone = ScopeTone.Ink, float alpha = 1f, float line = GlassType.Thin)
    {
        float half = line * 0.5f;
        Line(x - half, y, x + w + half, y, tone, alpha, line);
        Line(x + w, y, x + w, y + h, tone, alpha, line);
        Line(x + w + half, y + h, x - half, y + h, tone, alpha, line);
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

    /// <summary>A thin progress line on a dim track.</summary>
    public void Progress(float x, float y, float w, float fraction, ScopeTone tone = ScopeTone.Ink, float h = 3f)
    {
        Fill(x, y, w, h, ScopeTone.Faint, 0.8f);
        Fill(x, y, w * Scalar.Clamp01(fraction), h, tone);
    }

    // ---- plates ----

    /// <summary>In linear light: the sky behind keeps about half its brightness to the eye.</summary>
    public const float PlateAlpha = 0.74f;

    /// <summary>
    /// The dark glass behind a block, its top right and bottom left corners cut. In peace only short strokes stand on the cuts;
    /// a frame all round belongs to a warning. Turns the halo off for what is drawn on it.
    /// </summary>
    public void Glass(float x, float y, float w, float h, float cut = 16f, float strength = 1f, ScopeTone frame = ScopeTone.Plate, float frameAlpha = 1f)
    {
        Rgba c = Tone(ScopeTone.Plate, 1f);
        c = c.WithAlpha(Mathf.Min(0.97f * Alpha, c.A * strength));
        float r = x + w, b = y + h;
        Quad(x, y, r - cut, y, r, y + cut, x, y + cut, c);
        AvStrokes.Fill(ink.Buffer, X(x), Y(b - cut), w, h - 2f * cut, c);
        Quad(x, b - cut, r, b - cut, r, b, x + cut, b, c);
        Halo = false;
        if (frame == ScopeTone.Plate)
        {
            const float arm = 14f, a = 0.6f;
            Line(r - cut - arm, y, r - cut, y, ScopeTone.Ink, a, GlassType.Thin); Line(r - cut, y, r, y + cut, ScopeTone.Ink, a, GlassType.Thin); Line(r, y + cut, r, y + cut + arm, ScopeTone.Ink, a, GlassType.Thin);
            Line(x + cut + arm, b, x + cut, b, ScopeTone.Ink, a, GlassType.Thin); Line(x + cut, b, x, b - cut, ScopeTone.Ink, a, GlassType.Thin); Line(x, b - cut, x, b - cut - arm, ScopeTone.Ink, a, GlassType.Thin);
            return;
        }
        Line(x, y, r - cut, y, frame, frameAlpha); Line(r - cut, y, r, y + cut, frame, frameAlpha); Line(r, y + cut, r, b, frame, frameAlpha);
        Line(r, b, x + cut, b, frame, frameAlpha); Line(x + cut, b, x, b - cut, frame, frameAlpha); Line(x, b - cut, x, y, frame, frameAlpha);
    }

    private void Quad(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3, in Rgba c) =>
        ink.Buffer.Add(X(x0), Y(y0), X(x1), Y(y1), X(x2), Y(y2), X(x3), Y(y3), c, c, c, c);

    /// <summary>A plain dark strip behind one line of words.</summary>
    public void Strip(float x, float y, float w, float h, float strength = 0.9f) => Fill(x, y, w, h, ScopeTone.Plate, strength);

    /// <summary>One word in a box with its middle at y. A filled box carries a dark word and is kept for what matters now. Returns the width.</summary>
    public float Chip(ReadOnlySpan<char> text, float x, float y, ScopeTone tone, bool fill, GlassAlign align = GlassAlign.Left, float size = GlassType.Label, float h = 24f, float alpha = 1f, float flash = 1f)
    {
        float w = Width(text.Length, size) + 2f * ChipPad * K, left = align == GlassAlign.Left ? x : align == GlassAlign.Right ? x - w : x - w * 0.5f;
        h *= K;
        if (fill) Fill(left, y - h * 0.5f, w, h, tone, alpha * Mathf.Max(0.7f, flash));
        else Box(left, y - h * 0.5f, w, h, tone, alpha * flash);
        Text(text, left + w * 0.5f, y, size, fill ? ScopeTone.Bg : tone, GlassAlign.Center, alpha);
        return w;
    }

    public float ChipWidth(int characters, float size = GlassType.Label) => Width(characters, size) + 2f * ChipPad * K;

    // ---- words ----

    public float Width(int characters, float size) => characters * size * K * advance;

    /// <summary>How many characters fit in a width.</summary>
    public int Cells(float width, float size) => Mathf.Max(0, (int)(width / (size * K * advance) + 0.01f));

    /// <summary>Writes one line with the middle of its capitals at y and returns its width.</summary>
    public float Text(ReadOnlySpan<char> text, float x, float y, float size, ScopeTone tone = ScopeTone.Ink, GlassAlign align = GlassAlign.Left, float alpha = 1f)
    {
        if (text.IsEmpty) return 0f;
        Rgba rgba = Tone(tone, alpha);
        // Small red words keep their contrast on a dark plate only in a lighter red.
        if (tone == ScopeTone.Red && size < GlassType.Value) rgba = HudInk.Lift(rgba, SmallRedLift).WithAlpha(rgba.A);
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
            if (typed.Length < text.Length) typed = new char[text.Length * 2];
            for (int i = 0; i < text.Length; i++) typed[i] = Typed(text[i]);
            word.Text.SetCharArray(typed, 0, text.Length);
        }
        var at = new Vector2(X(x), Y(y));
        if (word.At != at) word.Text.rectTransform.anchoredPosition = word.At = at;
        return width;
    }

    private static char[] typed = new char[64];

    // The game's HUD font knows only plain ASCII. One sign for one keeps every measured width right.
    private static char Typed(char c) => c switch
    {
        '…' => '.',
        '·' or '–' or '—' or '−' => '-',
        '×' => 'x',
        '›' or '»' => '>',
        '‹' or '«' => '<',
        '°' => ' ',
        _ => c,
    };

    /// <summary>The same line in at most this much room: a longer one ends in two dots.</summary>
    public float Fit(ReadOnlySpan<char> text, float x, float y, float room, float size, ScopeTone tone = ScopeTone.Ink, GlassAlign align = GlassAlign.Left, float alpha = 1f)
    {
        int cells = Cells(room, size);
        if (text.Length <= cells) return Text(text, x, y, size, tone, align, alpha);
        if (cells < 4) return Text(text.Slice(0, cells), x, y, size, tone, align, alpha);
        Span<char> cut = stackalloc char[cells];
        text.Slice(0, cells - 2).CopyTo(cut);
        cut[cells - 2] = cut[cells - 1] = '.';
        return Text(cut, x, y, size, tone, align, alpha);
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

    // ---- pictures ----

    /// <summary>A picture between the strokes and the words, or under both, where the strokes may mark it.</summary>
    public RawImage Picture(string name, bool under = false)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(RawImage)) { layer = Root.gameObject.layer };
        var rect = (RectTransform)go.transform;
        rect.SetParent(Root, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0f, 1f);
        rect.SetSiblingIndex(under ? 0 : ink.transform.GetSiblingIndex() + 1);
        RawImage image = go.GetComponent<RawImage>();
        image.raycastTarget = false;
        return image;
    }

    public void Put(RawImage image, float x, float y, float w, float h, Color color)
    {
        RectTransform rect = image.rectTransform;
        Vector2 at = new Vector2(X(x), Y(y)), size = new Vector2(w, h);
        if (rect.anchoredPosition != at) rect.anchoredPosition = at;
        if (rect.sizeDelta != size) rect.sizeDelta = size;
        AvBind.Color(image, color);
    }
}

/// <summary>Unit outlines for GlassPen.Shape: x right, y down, pointing up.</summary>
internal static class GlassShapes
{
    public static readonly float[] Diamond = { 0f, -1f, 1f, 0f, 0f, 1f, -1f, 0f };
    public static readonly float[] Arrow = { 0f, -1f, 0.72f, 0.7f, 0f, 0.28f, -0.72f, 0.7f };
    public static readonly float[] Triangle = { 0f, -1f, 0.87f, 0.6f, -0.87f, 0.6f };
    /// <summary>A thick arrow with a notched tail, for the one thing to look at.</summary>
    public static readonly float[] Pointer = { 0f, 0.23f, -1f, 1f, -1f, -0.15f, 0f, -1f, 1f, -0.15f, 1f, 1f };
}
