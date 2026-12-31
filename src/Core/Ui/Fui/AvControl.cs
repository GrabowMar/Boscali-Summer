using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The standard clickable button of panels, tab bars and choice strips: draws label and icon, fades between hover, pressed,
/// latched, armed and disabled looks, and sets the click sound.
/// </summary>
public sealed class AvControl : MonoBehaviour
{
    public struct Spec
    {
        public string Label; public AvIcon Icon; public AvButtonStyle Style; public Action OnClick; public bool IconRight;
        public Spec(string label, Action onClick, AvButtonStyle style = AvButtonStyle.Default, AvIcon icon = AvIcon.None, bool iconRight = false)
        { Label = label; OnClick = onClick; Style = style; Icon = icon; IconRight = iconRight; }
    }

    private AvFrame frame;
    private UnityEngine.UI.Image rail;
    private TMP_Text text, glyph;
    private AvHit hit;
    private string classes, baseClass;
    private AvIcon currentIcon;
    private float customGlyphSize;
    private float explicitBracket;
    private float lastSeatedWidth = -1f;
    private bool hover, focused, pressed, latched, armed, interactable = true, iconRight, iconOnly, groupGlyph, flat, shut, stacked, seatDirty;
    private Color? accent;
    private AvUiCue cue = AvUiCue.Press;
    private ControlMotion motion;

    private Color curBack, curEdge, curInk, curRail;
    private Color targetBack, targetEdge, targetInk, targetRail;
    private float animDuration = AvMotion.HoverSeconds;
    private bool hasPainted;

    private string cachedWText;
    private TMP_FontAsset cachedWFont;
    private float cachedWSize, cachedWSpacing, cachedWInset, cachedWValue;
    private FontStyles cachedWStyle;
    private bool hasCachedW;

    public RectTransform Rect => (RectTransform)transform;
    public event Action Clicked;
    internal Action LabelChanged;

    public static AvControl Make(RectTransform parent, Spec spec, string cssClass = "control")
    {
        RectTransform root = AvLay.Child(parent, "Control " + spec.Label);
        var c = root.gameObject.AddComponent<AvControl>();
        c.motion = root.gameObject.AddComponent<ControlMotion>();
        c.motion.Owner = c;
        c.motion.enabled = false;
        c.baseClass = cssClass;
        c.classes = ClassesFor(cssClass, spec.Style);
        bool isTab = cssClass == "tab" || spec.Style == AvButtonStyle.Tab;
        c.frame = AvFrame.Add(root, "Frame", default);
        c.frame.Radius = 0f;
        c.frame.Bracket = 0f;
        c.frame.Stroke = 1f;
        AvLay.Fill(c.frame.rectTransform);
        c.rail = AvLay.Solid(root, "Rail", Color.clear);
        c.rail.rectTransform.anchorMin = new Vector2(0f, 0f); c.rail.rectTransform.anchorMax = new Vector2(1f, 0f);
        c.rail.rectTransform.pivot = new Vector2(0.5f, 0f); c.rail.rectTransform.sizeDelta = new Vector2(0f, 3f);
        c.rail.rectTransform.anchoredPosition = Vector2.zero;
        float iconSz = isTab ? 18f : AvGridTokens.IconInline;
        if (spec.Icon != AvIcon.None)
        {
            c.currentIcon = spec.Icon;
            c.glyph = AvIcons.Make(root, spec.Icon, iconSz, Color.white);
            c.iconRight = spec.IconRight && !string.IsNullOrEmpty(spec.Label);
            c.iconOnly = string.IsNullOrEmpty(spec.Label);
            var g = c.glyph.rectTransform;
            g.anchorMin = g.anchorMax = c.iconOnly ? new Vector2(0.5f, 0.5f) : c.iconRight ? new Vector2(1f, 0.5f) : new Vector2(0f, 0.5f);
            g.pivot = c.iconOnly ? new Vector2(0.5f, 0.5f) : c.iconRight ? new Vector2(1f, 0.5f) : new Vector2(0f, 0.5f);
            g.sizeDelta = new Vector2(16f, 16f);
            g.anchoredPosition = c.iconOnly ? Vector2.zero : c.iconRight ? new Vector2(-8f, 0f) : new Vector2(8f, 0f);
        }
        c.text = AvText.Make(root, "Label", AvTextRole.Label, spec.Label, TextAlignmentOptions.Center);
        if (isTab) AvText.Size(c.text, TabSize);
        AvText.Clip(c.text, !isTab);
        AvLay.Fill(c.text.rectTransform);
        bool hasInlineIcon = c.glyph != null && !c.iconOnly;
        float iconInset = isTab ? 27f : 25f;
        c.SetLabelInsets(hasInlineIcon && !c.iconRight ? iconInset : 10f, 0f, hasInlineIcon && c.iconRight ? iconInset : 10f, 0f);
        c.groupGlyph = hasInlineIcon && !c.iconRight;
        c.SeatGlyph();
        if (spec.OnClick != null) c.Clicked += spec.OnClick;
        AvHit hit = c.hit = AvHit.On(c.frame);
        hit.Hover = h => { c.hover = h; c.Restyle(); };
        hit.FocusChanged = f => { c.focused = f; c.Restyle(); };
        hit.Press = p =>
        {
            c.pressed = p;
            c.Restyle();
            if (p && c.hasPainted && Application.isPlaying && !AvMotion.ReducedMotion && c.gameObject.activeInHierarchy)
            {
                c.curBack = Color.Lerp(c.curBack, c.targetBack, 0.55f);
                c.curEdge = Color.Lerp(c.curEdge, c.targetEdge, 0.55f);
                c.ApplyPaint(c.curBack, c.curEdge, c.curInk, c.curRail);
            }
        };
        hit.Refuses = true;
        hit.Click = e =>
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            bool was = c.latched;
            c.Clicked?.Invoke();
            hit.Cue = c.cue != AvUiCue.Press || c.latched == was ? c.cue : c.latched ? AvUiCue.Engage : AvUiCue.Release;
        };
        c.Restyle();
        return c;
    }

    // Tab draws as the tab bar's own tabs; Toggle is a control whose Latched state carries on/off.
    private static string ClassesFor(string cssClass, AvButtonStyle style) => style == AvButtonStyle.Tab ? "tab"
        : cssClass + (style == AvButtonStyle.Primary ? " primary" : style == AvButtonStyle.Quiet ? " quiet"
        : style == AvButtonStyle.Danger ? " danger" : "");

    public void SetStyle(AvButtonStyle style)
    {
        string next = ClassesFor(baseClass, style);
        if (next == classes) return;
        classes = next;
        Restyle();
    }

    public void SetRadius(float radius)
    {
        _ = radius;
        if (frame == null || Mathf.Approximately(frame.Radius, 0f)) return;
        frame.Radius = 0f;
        frame.SetVerticesDirty();
    }

    internal bool IsPrimary => classes.Contains("primary");
    public bool Latched { get => latched; set { if (latched == value) return; latched = value; Restyle(); } }
    public bool Armed { get => armed; set { if (armed == value) return; armed = value; Restyle(); } }
    public bool Interactable { get => interactable; set { if (interactable == value) return; interactable = value; hit.Interactable = value; Restyle(); } }
    public string Label
    {
        get => text.text;
        set
        {
            if (!AvText.Set(text, value)) return;
            hasCachedW = false;
            if (glyph != null)
            {
                bool nowIconOnly = string.IsNullOrEmpty(value);
                if (nowIconOnly != iconOnly)
                {
                    iconOnly = nowIconOnly;
                    RectTransform g = glyph.rectTransform;
                    g.anchorMin = g.anchorMax = iconOnly ? new Vector2(0.5f, 0.5f) : iconRight ? new Vector2(1f, 0.5f) : new Vector2(0f, 0.5f);
                    g.pivot = iconOnly ? new Vector2(0.5f, 0.5f) : iconRight ? new Vector2(1f, 0.5f) : new Vector2(0f, 0.5f);
                    g.anchoredPosition = iconOnly ? Vector2.zero : iconRight ? new Vector2(-8f, 0f) : new Vector2(8f, 0f);
                }
            }
            SeatGlyph();
            LabelChanged?.Invoke();
        }
    }

    // Measure after layout settles. Only controls whose label or bounds changed enter the canvas callback.
    private static readonly List<AvControl> pendingSeats = new List<AvControl>(32);

    private void SeatGlyph()
    {
        if (seatDirty || !groupGlyph || iconOnly || !gameObject.activeInHierarchy) return;
        seatDirty = true;
        if (pendingSeats.Count == 0) Canvas.preWillRenderCanvases += PlacePendingGlyphs;
        pendingSeats.Add(this);
    }

    private void OnEnable() => SeatGlyph();

    private void SnapToTarget()
    {
        if (!hasPainted) return;
        curBack = targetBack; curEdge = targetEdge; curInk = targetInk; curRail = targetRail;
        ApplyPaint(curBack, curEdge, curInk, curRail);
    }

    private bool StepMotion(float dt)
    {
        curBack = AvMotion.StepColor(curBack, targetBack, dt, animDuration);
        curEdge = AvMotion.StepColor(curEdge, targetEdge, dt, animDuration);
        curInk = AvMotion.StepColor(curInk, targetInk, dt, animDuration);
        curRail = AvMotion.StepColor(curRail, targetRail, dt, animDuration);
        ApplyPaint(curBack, curEdge, curInk, curRail);
        if (AvMotion.ColorEqual(curBack, targetBack) &&
            AvMotion.ColorEqual(curEdge, targetEdge) &&
            AvMotion.ColorEqual(curInk, targetInk) &&
            AvMotion.ColorEqual(curRail, targetRail))
        {
            curBack = targetBack; curEdge = targetEdge; curInk = targetInk; curRail = targetRail;
            ApplyPaint(curBack, curEdge, curInk, curRail);
            return false;
        }
        return true;
    }

    private sealed class ControlMotion : MonoBehaviour
    {
        public AvControl Owner;

        private void OnDisable()
        {
            if (Owner != null) Owner.SnapToTarget();
            enabled = false;
        }

        private void Update()
        {
            if (Owner == null || !Owner.StepMotion(Time.unscaledDeltaTime))
                enabled = false;
        }
    }

    private void OnRectTransformDimensionsChange() => SeatGlyph();

    private static void PlacePendingGlyphs()
    {
        Canvas.preWillRenderCanvases -= PlacePendingGlyphs;
        for (int i = 0; i < pendingSeats.Count; i++)
        {
            AvControl c = pendingSeats[i];
            if (c == null) continue;
            c.seatDirty = false;
            if (c.gameObject.activeInHierarchy && !c.iconOnly) c.PlaceGlyph();
        }
        pendingSeats.Clear();
    }

    internal static void ClearPendingSeats()
    {
        Canvas.preWillRenderCanvases -= PlacePendingGlyphs;
        foreach (AvControl c in pendingSeats)
            if (c != null) c.seatDirty = false;
        pendingSeats.Clear();
    }

    private void PlaceGlyph()
    {
        float w = Rect.rect.width;
        if (glyph == null || text == null || stacked || w <= 1f) return;
        lastSeatedWidth = w;
        RectTransform t = text.rectTransform;
        float centre = (t.offsetMin.x + w + t.offsetMax.x) * 0.5f;
        float iconWidth = glyph.rectTransform.sizeDelta.x;
        float labelWidth = Mathf.Min(AvText.Width(text), Mathf.Max(0f, t.rect.width));
        float x = Mathf.Max(3f, centre - labelWidth * .5f - iconWidth - 4f);
        RectTransform g = glyph.rectTransform;
        Vector2 pos = g.anchoredPosition;
        if (Mathf.Abs(pos.x - x) > 0.05f || Mathf.Abs(pos.y) > 0.05f)
            g.anchoredPosition = new Vector2(x, 0f);
    }

    // Flat: no outline box; the lit state is a faint face with a rail underneath (map toolbar toggles).
    public bool Flat { get => flat; set { if (flat == value) return; flat = value; Restyle(); } }

    /// <summary>Can still be opened to read about, but not used yet: no plate and faint ink until pointed at.</summary>
    public bool Shut { get => shut; set { if (shut == value) return; shut = value; Restyle(); } }

    /// <summary>Puts the sign of a tab above its word instead of beside it.</summary>
    internal bool Stacked
    {
        get => stacked;
        set
        {
            if (stacked == value || glyph == null) return;
            stacked = value;
            groupGlyph = !value;
            AvText.Size(text, value ? StackedSize : TabSize);
            hasCachedW = false;
            RectTransform g = glyph.rectTransform;
            g.anchorMin = g.anchorMax = g.pivot = value ? new Vector2(.5f, 1f) : new Vector2(0f, .5f);
            g.anchoredPosition = value ? new Vector2(0f, -5f) : new Vector2(8f, 0f);
            SetLabelInsets(value ? 2f : 27f, value ? 20f : 0f, value ? 2f : 10f, value ? 3f : 0f);
            SeatGlyph();
        }
    }

    internal const float TabSize = 17f, StackedSize = 15f;
    // The width this tab needs with its sign beside the word, or above it, whichever way it is drawn now.
    internal float TabWidth(bool stack) =>
        AvText.Width(text) / text.fontSize * (stack ? StackedSize : TabSize) + (stack ? 6f : glyph != null ? 37f : 20f);

    public Color? Accent { get => accent; set { if (accent == value) return; accent = value; Restyle(); } }
    public float Bracket { get => explicitBracket; set { explicitBracket = value; if (frame == null) return; float next = Mathf.Max(explicitBracket, focused && interactable ? 4f : 0f); if (frame.Bracket == next) return; frame.Bracket = next; frame.SetVerticesDirty(); } }
    public AvUiCue Cue { get => cue; set { cue = value; hit.Cue = value; } }
    public TMP_Text Glyph => glyph;

    public void SetGlyphSize(float size)
    {
        if (Mathf.Approximately(customGlyphSize, size)) return;
        customGlyphSize = size;
        if (glyph != null && size > 0f && !Mathf.Approximately(glyph.fontSize, size)) glyph.fontSize = size;
        hasCachedW = false;
    }

    public void SetIcon(AvIcon icon)
    {
        if (glyph == null || icon == AvIcon.None) return;
        float size = customGlyphSize > 0f ? customGlyphSize : AvGridTokens.IconInline;
        FontStyles gw = baseClass != "tab" && classes.Contains("primary") ? FontStyles.Bold : FontStyles.Normal;
        if (currentIcon == icon && Mathf.Approximately(glyph.fontSize, size) && glyph.fontStyle == gw)
            return;
        currentIcon = icon;
        AvIcons.Set(glyph, icon, size);
        if (glyph.fontStyle != gw) glyph.fontStyle = gw;
        if (glyph.color != text.color) glyph.color = text.color;
        hasCachedW = false;
    }

    public void SingleLine()
    {
        AvText.Clip(text, false);
        hasCachedW = false;
    }

    public void SetLabelRole(AvTextRole role)
    {
        bool wrap = text.textWrappingMode == TextWrappingModes.Normal;
        AvType.Apply(text, role);
        AvText.Clip(text, wrap);
        hasCachedW = false;
        Restyle();
        SeatGlyph();
    }

    public void SetLabelInsets(float left, float top, float right, float bottom)
    {
        RectTransform rt = text.rectTransform;
        Vector2 nextMin = new Vector2(left, bottom);
        Vector2 nextMax = new Vector2(-right, -top);
        if (rt.offsetMin == nextMin && rt.offsetMax == nextMax) return;
        rt.offsetMin = nextMin;
        rt.offsetMax = nextMax;
        hasCachedW = false;
        SeatGlyph();
    }


    public float PreferredHeight(float width) =>
        AvText.Height(text, Mathf.Max(1f, width + text.rectTransform.sizeDelta.x)) - text.rectTransform.sizeDelta.y + 12f;

    internal float PreferredWidth
    {
        get
        {
            if (text == null) return 0f;
            float inset = text.rectTransform.sizeDelta.x;
            if (!text.isActiveAndEnabled || text.font == null)
                return AvText.Width(text) - inset;
            string cur = text.text;
            if (hasCachedW &&
                ReferenceEquals(cachedWFont, text.font) &&
                Mathf.Approximately(cachedWSize, text.fontSize) &&
                Mathf.Approximately(cachedWSpacing, text.characterSpacing) &&
                cachedWStyle == text.fontStyle &&
                Mathf.Approximately(cachedWInset, inset) &&
                (ReferenceEquals(cachedWText, cur) || cachedWText == cur))
                return cachedWValue;
            float val = AvText.Width(text) - inset;
            cachedWText = cur;
            cachedWFont = text.font;
            cachedWSize = text.fontSize;
            cachedWSpacing = text.characterSpacing;
            cachedWStyle = text.fontStyle;
            cachedWInset = inset;
            cachedWValue = val;
            hasCachedW = true;
            return val;
        }
    }

    public void Restyle()
    {
        string state = !interactable ? "disabled" : pressed ? "pressed" : armed ? "armed" : latched ? "latched" : hover ? "hover" : null;
        AvStyle s = AvStyleHost.FuiStyle(classes, state);
        Color back = AvStyleHost.Resolve(s.Background, AvTheme.SurfaceRaised);
        Color edge = s.Border.HasValue ? AvStyleHost.Resolve(s.Border, Color.clear) : Color.clear;
        Color ink = AvStyleHost.Resolve(s.Color, AvTheme.TextPrimary);

        if (!interactable && latched)
        {
            s = AvStyleHost.FuiStyle(classes, "latched");
            Color on = AvStyleHost.Resolve(s.Background, AvTheme.SurfaceRaised);
            back = on.WithAlpha(on.a * 0.7f);
            edge = s.Border.HasValue ? AvStyleHost.Resolve(s.Border, Color.clear).WithAlpha(0.75f) : Color.clear;
            ink = AvStyleHost.Resolve(s.Color, AvTheme.TextPrimary).WithAlpha(0.82f);
        }
        if (interactable && !accent.HasValue && classes.Contains("primary"))
        {
            if (pressed) back = Color.Lerp(back, Color.black, 0.16f);
            else if (hover) back = Color.Lerp(back, Color.white, 0.25f);
        }
        if (interactable && hover && !pressed && (latched || armed) && edge.a > 0f) edge = Color.Lerp(edge, ink, 0.35f);
        Color? railInk = null;
        if (accent.HasValue && interactable && !classes.Contains("danger"))
        {
            Color a = accent.Value;
            if (classes.Contains("primary")) { back = pressed ? Color.Lerp(a, Color.black, 0.16f) : hover ? Color.Lerp(a, Color.white, 0.25f) : a; ink = AvStyleHost.FuiColor("ground", AvTheme.Ground); railInk = a; }
            else if (latched || armed || pressed) { back = a.WithAlpha(pressed ? 0.32f : hover ? 0.22f : 0.18f); ink = Color.white; railInk = armed ? a : AvInk.Ink; }
            else if (hover) { back = a.WithAlpha(0.1f); ink = Color.white; railInk = a; }
            else railInk = a.WithAlpha(0.45f);
            edge = Color.clear;
        }
        bool isTab = baseClass == "tab" || classes == "tab";
        // Shut tabs sit flat on the bar so the strip reads as one rule with one open face, not three boxes.
        if (isTab && !latched && !armed && !pressed && !hover) back = back.WithAlpha(0f);
        if (flat)
        {
            Color lit = AvInk.Ink;
            edge = Color.clear;
            // The game blends UI in linear space, so a cyan wash reads about 2x brighter than its alpha suggests.
            back = interactable && pressed ? Color.white.WithAlpha(0.07f) : latched ? lit.WithAlpha(0.04f) : interactable && hover ? Color.white.WithAlpha(0.03f) : Color.clear;
            if (latched && interactable) ink = Color.Lerp(Color.white, lit, 0.2f);
            railInk = latched ? lit : Color.clear;
        }
        if (shut && interactable && !latched && !hover && !pressed && !focused)
        {
            back = edge = Color.clear;
            railInk = Color.clear;
            ink = AvInk.Muted;
        }
        if (iconOnly && interactable && !accent.HasValue && (latched || armed))
        {
            Color selectInk = AvStyleHost.FuiColor("select", AvTheme.Accent);
            back = Color.Lerp(back, selectInk, hover ? 0.24f : 0.16f);
            ink = Color.white;
        }
        bool primary = classes.Contains("primary");
        bool tabOrSegment = isTab || baseClass == "seg-option";
        if (tabOrSegment && interactable && latched && hover && !pressed)
            back = Color.Lerp(back, ink, .08f);
        const float nextShade = 0f;
        if (!Mathf.Approximately(frame.Shade, nextShade)) { frame.Shade = nextShade; frame.SetVerticesDirty(); }
        float nextStroke = edge.a > 0f ? 1f : 0f;
        if (!Mathf.Approximately(frame.Stroke, nextStroke)) { frame.Stroke = nextStroke; frame.SetVerticesDirty(); }
        if (focused && interactable && !pressed)
        {
            Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
            edge = select;
            if (!Mathf.Approximately(frame.Stroke, 1f)) { frame.Stroke = 1f; frame.SetVerticesDirty(); }
            frame.SetBracket(Mathf.Max(explicitBracket, 4f), select.WithAlpha(0.85f));
        }
        else
        {
            frame.SetBracket(explicitBracket, explicitBracket > 0f ? AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.65f) : Color.clear);
        }
        // Dark ink on the bright primary fill renders hair-thin in SDF at 12px; bold dilation keeps it legible.
        bool styleChanged = false;
        FontStyles weight = !isTab && primary ? text.fontStyle | FontStyles.Bold : text.fontStyle & ~FontStyles.Bold;
        if (text.fontStyle != weight) { text.fontStyle = weight; hasCachedW = false; styleChanged = true; }
        if (glyph != null)
        {
            FontStyles gw = !isTab && primary ? FontStyles.Bold : FontStyles.Normal;
            if (glyph.fontStyle != gw) { glyph.fontStyle = gw; styleChanged = true; }
        }
        Color railColor = primary && !latched && !armed ? Color.clear
            : railInk ?? (s.Rail.HasValue ? AvStyleHost.Resolve(s.Rail, Color.clear) : Color.clear);
        if (!interactable) railColor = railColor.WithAlpha(railColor.a * .55f);

        targetBack = back; targetEdge = edge; targetInk = ink; targetRail = railColor;
        if (groupGlyph && !iconOnly && (styleChanged || !hasPainted || Mathf.Abs(Rect.rect.width - lastSeatedWidth) > 0.5f)) SeatGlyph();
        if (!hasPainted || !Application.isPlaying || AvMotion.ReducedMotion || !gameObject.activeInHierarchy)
        {
            curBack = back; curEdge = edge; curInk = ink; curRail = railColor;
            hasPainted = true;
            if (motion != null) motion.enabled = false;
            ApplyPaint(curBack, curEdge, curInk, curRail);
            return;
        }
        animDuration = pressed ? AvMotion.PressSeconds : AvMotion.HoverSeconds;
        if (motion != null)
        {
            motion.enabled = !AvMotion.ColorEqual(curBack, targetBack) ||
                             !AvMotion.ColorEqual(curEdge, targetEdge) ||
                             !AvMotion.ColorEqual(curInk, targetInk) ||
                             !AvMotion.ColorEqual(curRail, targetRail);
        }
    }

    private void ApplyPaint(Color back, Color edge, Color ink, Color railColor)
    {
        frame.Paint(back, edge);
        if (text.color != ink) text.color = ink;
        if (glyph != null && glyph.color != ink) glyph.color = ink;
        if (rail.color != railColor) rail.color = railColor;
    }
}

public sealed class AvButtons : AvPart
{
    public AvControl[] Controls { get; }
    public float MinHeight = 32f;

    public AvButtons(RectTransform parent, AvControl.Spec[] specs)
    {
        Rect = AvLay.Child(parent, "Buttons");
        Controls = new AvControl[specs.Length];
        for (int i = 0; i < specs.Length; i++)
        {
            Controls[i] = AvControl.Make(Rect, specs[i]);
            Controls[i].LabelChanged += Changed;
        }
    }

    private int Columns(float width)
    {
        float preferred = 60f;
        foreach (AvControl item in Controls) preferred = Mathf.Max(preferred, Mathf.Min(132f, item.PreferredWidth));
        return Mathf.Clamp(Mathf.FloorToInt((width + AvGridTokens.Gap) / (preferred + AvGridTokens.Gap)), 1, Mathf.Max(1, Controls.Length));
    }

    public override float Measure(float width)
    {
        if (Controls.Length == 0) return 0f;
        int columns = Columns(width), rows = (Controls.Length + columns - 1) / columns;
        float columnWidth = AvFlowMath.ColumnWidth(width, columns, AvGridTokens.Gap);
        float rowHeight = Mathf.Max(AvGridTokens.Row, MinHeight);
        foreach (AvControl c in Controls) rowHeight = Mathf.Max(rowHeight, c.PreferredHeight(columnWidth));
        return rows * Mathf.Ceil(rowHeight) + (rows - 1) * AvGridTokens.Gap;
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        if (Controls.Length == 0) return;
        int columns = Columns(slot.W), rows = (Controls.Length + columns - 1) / columns;
        float w = AvFlowMath.ColumnWidth(slot.W, columns, AvGridTokens.Gap);
        float h = (slot.H - (rows - 1) * AvGridTokens.Gap) / rows;
        for (int i = 0; i < Controls.Length; i++)
            AvLay.Place(Controls[i].Rect, (i % columns) * (w + AvGridTokens.Gap), (i / columns) * (h + AvGridTokens.Gap), w, h);
    }

    public override void Restyle() { foreach (AvControl c in Controls) c.Restyle(); }
}
