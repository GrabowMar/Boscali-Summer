using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.CockpitControls.Domain.Menu;

namespace BoscaliSummer.Features.Cockpit.CockpitControls.Presentation;

internal sealed class MenuPalette
{
    private static MenuPalette cached, cachedDim;
    private static Color cachedInk, cachedWarn, cachedAlert, cachedReady;
    private static int frame = -1, generation = -1;

    public readonly Rgba Ink, InkHi, Ink2, InkDim, Hair, Txt, OnInk, OnInk2, Line, Plate, PlateHi, Panel, Scrim,
        Amber, Red, Ready, Casing, Hub, Glow, Flash, FocusFill, DangerFill, DangerArmedFill, PillBg;

    private MenuPalette(Color ink, Color warn, Color alert, Color ready, float dim)
    {
        Color inkHi = Scale(ink, 0.99f / Mathf.Max(0.001f, Mathf.Max(ink.r, Mathf.Max(ink.g, ink.b))));
        Ink = Rgb(ink, dim); InkHi = Rgb(inkHi, 1f); Ink2 = Rgb(AvInk.Dim, dim);
        InkDim = Rgb(AvInk.Muted, 1f);
        Hair = Rgb(AvInk.Hairline, 1f).WithAlpha(0.45f);
        Txt = Rgb(AvInk.Ink, dim);

        OnInk = Rgb(AvInk.Ground, 1f);
        OnInk2 = new Rgba(OnInk.R + (inkHi.r - OnInk.R) * 0.15f, OnInk.G + (inkHi.g - OnInk.G) * 0.15f, OnInk.B + (inkHi.b - OnInk.B) * 0.15f);
        Line = Rgb(AvInk.Frame, dim).WithAlpha(0.75f);
        Plate = Rgb(AvInk.Surface, 1f); PlateHi = Rgb(AvInk.Raised, 1f);

        Panel = Plate.WithAlpha(0.93f);
        Scrim = Rgb(AvInk.Ground, 1f).WithAlpha(0.38f);
        Amber = Rgb(warn, 1f); Red = Rgb(alert, 1f); Ready = Rgb(ready, 1f);
        Casing = Rgb(AvInk.Ground, 1f).WithAlpha(0.92f);
        Hub = Rgb(AvInk.Ground, 1f).WithAlpha(0.96f);
        Glow = Rgb(inkHi, 1f).WithAlpha(0.35f);
        Flash = Rgb(AvInk.Ink, 1f);
        FocusFill = InkHi.WithAlpha(0.16f);
        DangerFill = Red.WithAlpha(0.14f);
        DangerArmedFill = Red.WithAlpha(0.30f);
        PillBg = Rgb(AvInk.Inert, 1f).WithAlpha(0.90f);
    }

    public static MenuPalette Get(bool dimmed = false)
    {
        if (frame != Time.frameCount || cached == null || generation != AvStyleHost.FuiGeneration)
        {
            frame = Time.frameCount;
            Color ink = AvInk.Select, warn = AvInk.State(AvState.Caution), alert = AvInk.State(AvState.Danger), ready = AvInk.State(AvState.Ready);
            if (cached == null || generation != AvStyleHost.FuiGeneration || ink != cachedInk || warn != cachedWarn || alert != cachedAlert || ready != cachedReady)
            {
                generation = AvStyleHost.FuiGeneration;
                cachedInk = ink; cachedWarn = warn; cachedAlert = alert; cachedReady = ready;
                cached = new MenuPalette(ink, warn, alert, ready, 1f);
                cachedDim = new MenuPalette(ink, warn, alert, ready, 0.78f);
            }
        }
        return dimmed ? cachedDim : cached;
    }

    public static Color ToColor(Rgba c) => new Color(c.R, c.G, c.B, c.A);
    private static Rgba Rgb(Color c, float scale) => new Rgba(c.r * scale, c.g * scale, c.b * scale, 1f);
    private static Color Scale(Color c, float k) => new Color(Mathf.Min(1f, c.r * k), Mathf.Min(1f, c.g * k), Mathf.Min(1f, c.b * k), 1f);

    public Rgba Fade(Rgba c, float opacity) =>
        new Rgba(Plate.R + (c.R - Plate.R) * opacity, Plate.G + (c.G - Plate.G) * opacity, Plate.B + (c.B - Plate.B) * opacity, 1f);
}

internal sealed class MenuSpritePool
{
    private struct Slot
    {
        public Image Image;
        public Sprite Last;
        public Color Color;
        public float X, Y, W, H;
    }

    private readonly RectTransform parent;
    private readonly List<Slot> slots = new List<Slot>(16);
    private int used;
    private float screenHeight;

    public MenuSpritePool(RectTransform parent) { this.parent = parent; }

    public void Begin(float screenH)
    {
        used = 0;
        screenHeight = screenH;
    }

    public void Draw(Sprite sprite, MenuRect r, Color color)
    {
        if (sprite == null) return;
        Slot s = used < slots.Count ? slots[used] : new Slot { Image = NewImage("Sprite" + slots.Count) };
        if (!s.Image.gameObject.activeSelf) s.Image.gameObject.SetActive(true);
        if (s.Last != sprite) { s.Image.sprite = sprite; s.Last = sprite; }
        if (s.Color != color) { s.Image.color = color; s.Color = color; }
        float y = screenHeight - r.B;
        if (s.X != r.L || s.Y != y || s.W != r.W || s.H != r.H)
        {
            RectTransform rt = s.Image.rectTransform;
            rt.anchoredPosition = new Vector2(r.L, y);
            rt.sizeDelta = new Vector2(r.W, r.H);
            s.X = r.L; s.Y = y; s.W = r.W; s.H = r.H;
        }
        if (used < slots.Count) slots[used] = s; else slots.Add(s);
        used++;
    }

    public void End()
    {
        for (int i = used; i < slots.Count; i++)
            if (slots[i].Image != null && slots[i].Image.gameObject.activeSelf)
                slots[i].Image.gameObject.SetActive(false);
    }

    public void Prewarm(int count)
    {
        while (slots.Count < count)
        {
            Image img = NewImage("Sprite" + slots.Count);
            img.gameObject.SetActive(false);
            slots.Add(new Slot { Image = img });
        }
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

internal sealed class MenuTextPool : IMenuMetrics
{
    public enum Align : byte { Left, Center, Right }

    private struct Slot
    {
        public TMP_Text Text;
        public string Last;
        public float Size, Spacing, Lines, X, Y, W, H;
        public Color Color;
        public TextAlignmentOptions Alignment;
        public bool Strong;
    }

    private static bool Strong(MenuFont f) => f != MenuFont.Badge && f != MenuFont.State && f != MenuFont.Group;

    private readonly RectTransform parent;
    private readonly List<Slot> slots = new List<Slot>(96);
    private readonly Dictionary<(MenuFont, string), float> widths = new Dictionary<(MenuFont, string), float>(256);
    private readonly Dictionary<MenuFont, float> naturalLines = new Dictionary<MenuFont, float>(8);
    private readonly Dictionary<MenuFont, float> lineSpacings = new Dictionary<MenuFont, float>(8);
    private TMP_Text probe;
    private int used;
    private float screenHeight;

    public MenuTextPool(RectTransform parent) { this.parent = parent; }

    public float Width(string text, MenuFont font)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        if (widths.TryGetValue((font, text), out float cached)) return cached;
        Probe(font);

        bool blank = text[0] == ' ' || text[text.Length - 1] == ' ';
        float raw = blank ? probe.GetPreferredValues("|" + text + "|", 0f, 0f).x - probe.GetPreferredValues("||", 0f, 0f).x : probe.GetPreferredValues(text, 0f, 0f).x;

        float w = raw * 1.02f;
        widths[(font, text)] = w;
        return w;
    }

    private void Probe(MenuFont font)
    {
        if (probe == null)
        {
            probe = NewLabel("Probe");
            probe.gameObject.SetActive(false);
            probe.enableWordWrapping = false;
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

    public void Begin(float screenH) { used = 0; screenHeight = screenH; }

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
        Slot s;
        if (used < slots.Count) s = slots[used];
        else s = new Slot { Text = NewLabel("Label" + slots.Count), Size = -1f };
        TextAlignmentOptions alignment = top
            ? (align == Align.Left ? TextAlignmentOptions.TopLeft : align == Align.Right ? TextAlignmentOptions.TopRight : TextAlignmentOptions.Top)
            : (align == Align.Left ? TextAlignmentOptions.MidlineLeft : align == Align.Right ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Midline);
        float spacing = MenuFonts.Tracking(font) * 100f;
        if (!s.Text.gameObject.activeSelf) s.Text.gameObject.SetActive(true);
        if (s.Size != size) { s.Text.fontSize = size; s.Size = size; }
        if (s.Spacing != spacing) { s.Text.characterSpacing = spacing; s.Spacing = spacing; }
        float lines = LineSpacing(font);
        if (s.Lines != lines) { s.Text.lineSpacing = lines; s.Lines = lines; }
        bool strong = Strong(font);
        if (s.Strong != strong) { s.Text.font = Face(strong); s.Strong = strong; }
        if (s.Alignment != alignment) { s.Text.alignment = alignment; s.Alignment = alignment; }
        if (s.Color != color) { s.Text.color = color; s.Color = color; }
        if (s.Last != text) { s.Text.text = text; s.Last = text; }
        float y = screenHeight - r.B;
        if (s.X != r.L || s.Y != y || s.W != r.W || s.H != r.H)
        {
            var rt = s.Text.rectTransform;
            rt.anchoredPosition = new Vector2(r.L, y);
            rt.sizeDelta = new Vector2(r.W, r.H);
            s.X = r.L; s.Y = y; s.W = r.W; s.H = r.H;
        }
        if (used < slots.Count) slots[used] = s; else slots.Add(s);
        used++;
    }

    public void End()
    {
        for (int i = used; i < slots.Count; i++)
            if (slots[i].Text.gameObject.activeSelf) slots[i].Text.gameObject.SetActive(false);
    }

    public void Prewarm(int count)
    {
        while (slots.Count < count)
        {
            TMP_Text label = NewLabel("Label" + slots.Count);
            label.gameObject.SetActive(false);
            slots.Add(new Slot { Text = label, Size = -1f });
        }
    }

    private TMP_Text NewLabel(string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero;
        var label = go.GetComponent<TextMeshProUGUI>();
        label.font = Face(false);
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.richText = false;
        label.raycastTarget = false;
        label.enableAutoSizing = false;
        label.isTextObjectScaleStatic = true;
        return label;
    }
}
