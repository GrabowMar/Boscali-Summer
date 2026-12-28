using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Presentation;

internal sealed class MenuPalette
{
    private static MenuPalette cached, cachedDim;
    private static Color cachedInk, cachedWarn, cachedAlert, cachedReady;
    private static int frame = -1;

    public readonly Rgba Ink, InkHi, Ink2, InkDim, Hair, Txt, OnInk, OnInk2, Line, Plate, PlateHi, Panel, Scrim,
        Amber, Red, Ready, Casing, Hub, Glow, Flash, FocusFill, DangerFill, DangerArmedFill, PillBg;

    private MenuPalette(Color ink, Color warn, Color alert, Color ready, float dim)
    {
        var glass = new Color(0.012f, 0.020f, 0.012f, 1f);
        Color inkHi = Scale(ink, 0.99f / Mathf.Max(0.001f, Mathf.Max(ink.r, Mathf.Max(ink.g, ink.b))));
        Ink = Rgb(ink, dim); InkHi = Rgb(inkHi, 1f);
        Ink2 = Rgb(ink, 0.62f * dim);
        InkDim = Rgb(ink, 0.38f);
        Hair = Rgb(ink, 1f).WithAlpha(0.24f);
        Txt = Rgb(inkHi, dim).WithAlpha(0.96f);

        OnInk = Rgb(glass, 1f);
        OnInk2 = Rgb(inkHi, 0.85f);
        Line = Rgb(ink, dim).WithAlpha(0.58f);
        Plate = Rgb(glass, 1f).WithAlpha(0.84f);
        PlateHi = Rgb(Color.Lerp(glass, ink, 0.14f), 1f).WithAlpha(0.90f);

        Panel = Rgb(glass, 1f).WithAlpha(0.86f);
        Scrim = new Rgba(0f, 0f, 0f, 0f);
        Amber = Rgb(warn, 1f); Red = Rgb(alert, 1f); Ready = Rgb(ready, 1f);
        Casing = Rgb(glass, 1f).WithAlpha(0.90f);
        Hub = Rgb(glass, 1f).WithAlpha(0.92f);
        Glow = Rgb(inkHi, 1f).WithAlpha(0.28f);
        Flash = Rgb(inkHi, 1f);
        FocusFill = InkHi.WithAlpha(0.14f);
        DangerFill = Red.WithAlpha(0.14f);
        DangerArmedFill = Red.WithAlpha(0.30f);
        PillBg = Rgb(Color.Lerp(glass, ink, 0.08f), 1f).WithAlpha(0.82f);
    }

    public static MenuPalette Get(bool dimmed = false)
    {
        if (frame != Time.frameCount || cached == null)
        {
            frame = Time.frameCount;
            VanillaHudStyle.Palette pal = VanillaHudStyle.Colours;
            Color ink = pal.AllClear, warn = pal.Warning, alert = pal.Alert, ready = pal.AllClear;
            if (cached == null || ink != cachedInk || warn != cachedWarn || alert != cachedAlert || ready != cachedReady)
            {
                cachedInk = ink; cachedWarn = warn; cachedAlert = alert; cachedReady = ready;
                cached = new MenuPalette(ink, warn, alert, ready, 1f);
                cachedDim = new MenuPalette(ink, warn, alert, ready, 0.72f);
            }
        }
        return dimmed ? cachedDim : cached;
    }

    public static Color ToColor(Rgba c) => new Color(c.R, c.G, c.B, c.A);
    private static Rgba Rgb(Color c, float scale) => new Rgba(c.r * scale, c.g * scale, c.b * scale, 1f);
    private static Color Scale(Color c, float k) => new Color(Mathf.Min(1f, c.r * k), Mathf.Min(1f, c.g * k), Mathf.Min(1f, c.b * k), 1f);
}

/// <summary>Reuses Unity images for sprite pictures in the interaction menu, so a repaint each frame creates no objects and moves only what changed.</summary>
internal sealed class MenuSpritePool
{
    private sealed class Slot
    {
        public Image Image;
        public Sprite Last;
        public float X, Y, W, H;
    }

    private readonly RectTransform parent;
    private readonly AvPool<Slot> pool;
    private int created;
    private float screenHeight;

    public MenuSpritePool(RectTransform parent)
    {
        this.parent = parent;
        pool = new AvPool<Slot>(() => new Slot { Image = NewImage("Sprite" + created++) }, (s, on) => AvBind.Active(s.Image, on), initialCapacity: 16, maxCapacity: 128);
    }

    public void Begin(float screenH)
    {
        pool.BeginFrame();
        screenHeight = screenH;
    }

    public void Draw(Sprite sprite, MenuRect r, Color color)
    {
        if (sprite == null) return;
        Slot s = pool.Rent();
        if (s == null) return;
        if (s.Last != sprite) { s.Image.sprite = sprite; s.Last = sprite; }
        AvBind.Color(s.Image, color);
        float y = screenHeight - r.B;
        if (s.X != r.L || s.Y != y || s.W != r.W || s.H != r.H)
        {
            RectTransform rt = s.Image.rectTransform;
            rt.anchoredPosition = new Vector2(r.L, y);
            rt.sizeDelta = new Vector2(r.W, r.H);
            s.X = r.L; s.Y = y; s.W = r.W; s.H = r.H;
        }
    }

    public void End() => pool.EndFrame();

    public void Prewarm(int count)
    {
        pool.BeginFrame();
        for (int i = 0; i < count; i++) pool.Rent();
        pool.BeginFrame();
        pool.EndFrame();
    }

    private Image NewImage(string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero;
        Image img = go.GetComponent<Image>();
        img.preserveAspect = true;
        img.raycastTarget = false;
        return img;
    }
}

/// <summary>
/// Reuses text labels for the interaction menu and measures word widths and line spacing in the menu fonts, which the menu
/// layout needs to size its plates.
/// </summary>
internal sealed class MenuTextPool : IMenuMetrics
{
    public enum Align : byte { Left, Center, Right }

    private sealed class Slot
    {
        public TMP_Text Text;
        public string Last;
        public float Size = -1f, Spacing, Lines, X, Y, W, H;
        public TextAlignmentOptions Alignment;
        public bool Strong;
    }

    private static bool Strong(MenuFont f) => f != MenuFont.Badge && f != MenuFont.State && f != MenuFont.Group;

    private const int MaxWidthCache = 512;

    private readonly RectTransform parent;
    private readonly AvPool<Slot> pool;
    private readonly Dictionary<(MenuFont, string), float> widths = new Dictionary<(MenuFont, string), float>(256);
    private readonly Dictionary<MenuFont, float> naturalLines = new Dictionary<MenuFont, float>(8);
    private readonly Dictionary<MenuFont, float> lineSpacings = new Dictionary<MenuFont, float>(8);
    private TMP_Text probe;
    private int created;
    private float screenHeight;

    public MenuTextPool(RectTransform parent)
    {
        this.parent = parent;
        pool = new AvPool<Slot>(() => new Slot { Text = NewLabel("Label" + created++) }, (s, on) => AvBind.Active(s.Text, on), initialCapacity: 96, maxCapacity: 512);
    }

    public void Reset() => widths.Clear();

    public float Width(string text, MenuFont font)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        if (widths.TryGetValue((font, text), out float cached)) return cached;
        Probe(font);

        bool blank = text[0] == ' ' || text[text.Length - 1] == ' ';
        float raw = blank ? probe.GetPreferredValues("|" + text + "|", 0f, 0f).x - probe.GetPreferredValues("||", 0f, 0f).x : probe.GetPreferredValues(text, 0f, 0f).x;

        float w = raw * 1.02f;
        if (widths.Count >= MaxWidthCache) widths.Clear();
        widths[(font, text)] = w;
        return w;
    }

    private void Probe(MenuFont font)
    {
        if (probe == null)
        {
            probe = NewLabel("Probe");
            probe.gameObject.SetActive(false);
            probe.textWrappingMode = TextWrappingModes.NoWrap;
        }
        probe.font = Face(Strong(font));
        probe.fontSize = MenuFonts.Size(font);
        probe.characterSpacing = MenuFonts.Tracking(font) * 100f;
    }

    private static TMP_FontAsset Face(bool strong)
    {
        TMP_FontAsset face = AvType.Face(strong ? AvFace.MonoStrong : AvFace.Mono);
        return face != null ? face : TMP_Settings.defaultFontAsset;
    }

    private float NaturalLine(MenuFont font)
    {
        if (naturalLines.TryGetValue(font, out float cached)) return cached;
        Probe(font);
        probe.lineSpacing = 0f;
        float pitch = (probe.GetPreferredValues("A\nA", 0f, 0f).y - probe.GetPreferredValues("A", 0f, 0f).y) / probe.fontSize;
        naturalLines[font] = pitch;
        return pitch;
    }

    private float LineSpacing(MenuFont font)
    {
        if (lineSpacings.TryGetValue(font, out float cached)) return cached;
        float natural = NaturalLine(font), spacing = 0f;
        if (natural > MenuFonts.LinePitch)
        {
            Probe(font);
            probe.lineSpacing = -10f;
            float tighter = (probe.GetPreferredValues("A\nA", 0f, 0f).y - probe.GetPreferredValues("A", 0f, 0f).y) / probe.fontSize;
            probe.lineSpacing = 0f;
            float perUnit = (natural - tighter) / 10f;
            if (perUnit > 1e-5f) spacing = -(natural - MenuFonts.LinePitch) / perUnit;
        }
        lineSpacings[font] = spacing;
        return spacing;
    }

    public void Begin(float screenH) { pool.BeginFrame(); screenHeight = screenH; }

    public void Draw(string text, MenuFont font, float size, MenuRect r, Align align, Color color, bool top = false)
    {
        if (string.IsNullOrEmpty(text)) return;

        int lineCount = 1;
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lineCount++;
        float minH = size * (NaturalLine(font) + MenuFonts.LinePitch * (lineCount - 1) + 0.1f);
        if (r.H < minH)
        {
            float mid = (r.T + r.B) / 2f;
            r = top ? new MenuRect(r.L, r.T, r.R, r.T + minH) : new MenuRect(r.L, mid - minH / 2f, r.R, mid + minH / 2f);
        }
        Slot s = pool.Rent();
        if (s == null) return;
        TextAlignmentOptions alignment = top
            ? (align == Align.Left ? TextAlignmentOptions.TopLeft : align == Align.Right ? TextAlignmentOptions.TopRight : TextAlignmentOptions.Top)
            : (align == Align.Left ? TextAlignmentOptions.MidlineLeft : align == Align.Right ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Midline);
        float spacing = MenuFonts.Tracking(font) * 100f;
        if (s.Size != size) { s.Text.fontSize = size; s.Size = size; }
        if (s.Spacing != spacing) { s.Text.characterSpacing = spacing; s.Spacing = spacing; }
        float lines = LineSpacing(font);
        if (s.Lines != lines) { s.Text.lineSpacing = lines; s.Lines = lines; }
        bool strong = Strong(font);
        if (s.Strong != strong) { s.Text.font = Face(strong); s.Strong = strong; }
        if (s.Alignment != alignment) { s.Text.alignment = alignment; s.Alignment = alignment; }
        AvBind.Color(s.Text, color);
        if (s.Last != text) { s.Text.text = text; s.Last = text; }
        float y = screenHeight - r.B;
        if (s.X != r.L || s.Y != y || s.W != r.W || s.H != r.H)
        {
            var rt = s.Text.rectTransform;
            rt.anchoredPosition = new Vector2(r.L, y);
            rt.sizeDelta = new Vector2(r.W, r.H);
            s.X = r.L; s.Y = y; s.W = r.W; s.H = r.H;
        }
    }

    public void End() => pool.EndFrame();

    public void Prewarm(int count)
    {
        pool.BeginFrame();
        for (int i = 0; i < count; i++) pool.Rent();
        pool.BeginFrame();
        pool.EndFrame();
    }

    private TMP_Text NewLabel(string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero;
        var label = go.GetComponent<TextMeshProUGUI>();
        label.font = Face(false);
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.richText = false;
        label.raycastTarget = false;
        label.enableAutoSizing = false;
        label.isTextObjectScaleStatic = true;
        return label;
    }
}
