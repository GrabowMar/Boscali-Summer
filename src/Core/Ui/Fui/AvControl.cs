using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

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
    private AvFx fx;
    private AvHit hit;
    private string classes, baseClass;
    private float customGlyphSize;
    private bool hover, pressed, latched, armed, interactable = true, iconRight, iconOnly, groupGlyph, flat, seatDirty;
    private Color? accent;
    private AvUiCue cue = AvUiCue.Press;
    private AvHelpTip tip;

    private string cachedWText;
    private TMP_FontAsset cachedWFont;
    private float cachedWSize, cachedWSpacing, cachedWInset, cachedWValue;
    private FontStyles cachedWStyle;
    private bool hasCachedW;

    public RectTransform Rect => (RectTransform)transform;
    public event Action Clicked;

    public static AvControl Make(RectTransform parent, Spec spec, string cssClass = "control")
    {
        RectTransform root = AvLay.Child(parent, "Control " + spec.Label);
        var c = root.gameObject.AddComponent<AvControl>();
        c.baseClass = cssClass;
        c.classes = ClassesFor(cssClass, spec.Style);
        bool isTab = cssClass == "tab" || spec.Style == AvButtonStyle.Tab;
        bool isTacticalActuator = !isTab && (spec.Style == AvButtonStyle.Primary || spec.Style == AvButtonStyle.Danger);
        c.frame = AvFrame.Add(root, "Frame", default);
        c.frame.Radius = 0f;
        c.frame.TacticalCut = isTacticalActuator ? 4f : 0f;
        c.frame.Bracket = 0f;
        c.frame.Stroke = 1f;
        AvLay.Fill(c.frame.rectTransform);
        c.rail = AvLay.Solid(root, "Rail", Color.clear);
        c.rail.rectTransform.anchorMin = new Vector2(0f, 0f); c.rail.rectTransform.anchorMax = new Vector2(1f, 0f);
        c.rail.rectTransform.pivot = new Vector2(0.5f, 0f); c.rail.rectTransform.sizeDelta = new Vector2(0f, 2f);
        c.rail.rectTransform.anchoredPosition = Vector2.zero;
        float iconSz = isTab ? 12f : AvGridTokens.IconInline;
        if (spec.Icon != AvIcon.None)
        {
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
        c.text.fontSize = 12f;
        AvText.Fit(c.text, !isTab);
        AvLay.Fill(c.text.rectTransform);
        bool hasInlineIcon = c.glyph != null && !c.iconOnly;
        float iconInset = isTab ? 22f : 26f;
        c.SetLabelInsets(hasInlineIcon && !c.iconRight ? iconInset : 10f, 0f, hasInlineIcon && c.iconRight ? iconInset : 10f, 0f);
        c.groupGlyph = hasInlineIcon && !c.iconRight;
        c.SeatGlyph();
        if (spec.OnClick != null) c.Clicked += spec.OnClick;
        AvHit hit = c.hit = AvHit.On(c.frame);
        hit.Hover = h => { c.hover = h; if (h && c.interactable && c.fx != null) c.fx.Play(AvFxKind.Shine, 0.15f); c.Restyle(); };
        hit.Press = p => { c.pressed = p; c.Restyle(); };
        hit.Refuses = true;
        hit.Click = e =>
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            bool was = c.latched;
            c.Clicked?.Invoke();
            hit.Cue = c.cue != AvUiCue.Press || c.latched == was ? c.cue : c.latched ? AvUiCue.Engage : AvUiCue.Release;
        };
        c.fx = AvFx.On(c.frame);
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
        if (Mathf.Approximately(frame.Radius, 0f)) return;
        frame.Radius = 0f;
        frame.SetVerticesDirty();
    }

    public bool Latched { get => latched; set { if (latched == value) return; latched = value; if (value && fx != null) fx.Play(AvFxKind.Shine, 0.2f); Restyle(); } }
    public bool Armed { get => armed; set { if (armed == value) return; armed = value; if (fx != null) fx.Set(value ? AvFxKind.Glow : AvFxKind.None, 0.5f, 10f); Restyle(); } }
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
        }
    }

    // A left icon belongs beside its centred label; pinned to the far edge it drifts away from the text on wide controls.
    // Measured in LateUpdate, never at layout time: on a hidden page the TMP label is still cold and reports width 0.
    private void SeatGlyph() => seatDirty = groupGlyph && !iconOnly;

    private void OnEnable() => SeatGlyph();

    private void OnRectTransformDimensionsChange() => SeatGlyph();

    private void LateUpdate()
    {
        if (!seatDirty) return;
        seatDirty = false;
        float w = Rect.rect.width;
        if (glyph == null || text == null || w <= 1f) return;
        RectTransform t = text.rectTransform;
        float centre = (t.offsetMin.x + w + t.offsetMax.x) * 0.5f;
        float x = Mathf.Max(8f, centre - AvText.Width(text) * 0.5f - 4f - glyph.rectTransform.sizeDelta.x);
        glyph.rectTransform.anchoredPosition = new Vector2(x, 0f);
    }

    // Flat: no outline box; the lit state is a faint face with a rail underneath (map toolbar toggles).
    public bool Flat { get => flat; set { if (flat == value) return; flat = value; Restyle(); } }

    public Color? Accent { get => accent; set { if (accent == value) return; accent = value; Restyle(); } }
    public float Bracket { get => frame.Bracket; set { if (frame.Bracket == value) return; frame.Bracket = value; frame.SetVerticesDirty(); } }
    public AvUiCue Cue { get => cue; set { cue = value; hit.Cue = value; } }
    public TMP_Text Glyph => glyph;

    public void SetGlyphSize(float size)
    {
        customGlyphSize = size;
        if (glyph != null && size > 0f) glyph.fontSize = size;
        hasCachedW = false;
    }

    public void SetIcon(AvIcon icon)
    {
        if (glyph != null && icon != AvIcon.None)
        {
            float size = customGlyphSize > 0f ? customGlyphSize : (baseClass == "tab" ? 12f : AvGridTokens.IconInline);
            AvIcons.Set(glyph, icon, size);
            glyph.color = text.color;
            hasCachedW = false;
        }
    }

    public void SingleLine()
    {
        AvText.Fit(text, false);
        hasCachedW = false;
    }

    public void SetLabelRole(AvTextRole role)
    {
        bool wrap = text.enableWordWrapping;
        AvType.Apply(text, role);
        AvText.Fit(text, wrap);
        hasCachedW = false;
        Restyle();
        SeatGlyph();
    }

    public void SetLabelInsets(float left, float top, float right, float bottom)
    {
        text.rectTransform.offsetMin = new Vector2(left, bottom);
        text.rectTransform.offsetMax = new Vector2(-right, -top);
        hasCachedW = false;
        SeatGlyph();
    }

    public string Help { get => tip != null ? tip.Text : null; set => tip = AvHelpTip.Attach(frame.gameObject, value, text); }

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
            if (classes.Contains("primary")) { back = pressed ? Color.Lerp(a, Color.black, 0.16f) : hover ? Color.Lerp(a, Color.white, 0.25f) : a; edge = Color.clear; ink = AvStyleHost.FuiColor("ground", AvTheme.Ground); railInk = a; }
            else if (latched || armed || pressed) { back = a.WithAlpha(pressed ? 0.32f : hover ? 0.22f : 0.18f); edge = a; ink = Color.Lerp(Color.white, a, 0.25f); railInk = a; }
            else if (hover) { back = a.WithAlpha(0.1f); edge = a.WithAlpha(0.8f); ink = Color.white; }
            else edge = a.WithAlpha(0.35f);
        }
        bool isTab = baseClass == "tab" || classes == "tab";
        // Shut tabs sit flat on the bar so the strip reads as one rule with one open face, not three boxes.
        if (isTab && !latched && !armed && !pressed && !hover) back = back.WithAlpha(0f);
        if (flat)
        {
            Color lit = AvStyleHost.FuiColor("select", AvTheme.Accent);
            edge = Color.clear;
            // The game blends UI in linear space, so a cyan wash reads about 2x brighter than its alpha suggests.
            back = interactable && pressed ? Color.white.WithAlpha(0.07f) : latched ? lit.WithAlpha(0.07f) : interactable && hover ? Color.white.WithAlpha(0.03f) : Color.clear;
            if (latched && interactable) ink = Color.Lerp(Color.white, lit, 0.2f);
            railInk = latched ? lit : Color.clear;
        }
        bool isTacticalActuator = !isTab && (classes.Contains("primary") || classes.Contains("danger"));
        if (isTacticalActuator)
        {
            if (!Mathf.Approximately(frame.TacticalCut, 4f) || !Mathf.Approximately(frame.Radius, 0f))
            {
                frame.TacticalCut = 4f;
                frame.Radius = 0f;
                frame.SetVerticesDirty();
            }
        }
        else if (frame.TacticalCut > 0f || !Mathf.Approximately(frame.Radius, 0f))
        {
            frame.TacticalCut = 0f;
            frame.Radius = 0f;
            frame.SetVerticesDirty();
        }
        bool hasGlyphColorOverride = false;
        if (iconOnly && interactable && !accent.HasValue && (latched || armed))
        {
            Color selectInk = AvStyleHost.FuiColor("select", AvTheme.Accent);
            back = Color.Lerp(back, selectInk, hover ? 0.24f : 0.16f);
            edge = Color.Lerp(edge, selectInk, 0.72f);
            ink = Color.Lerp(Color.white, selectInk, 0.28f);
            hasGlyphColorOverride = true;
        }
        frame.Stroke = edge.a > 0f ? 1f : 0f;
        frame.Paint(back, edge);
        text.color = ink;
        // Dark ink on the bright primary fill renders hair-thin in SDF at 12px; bold dilation keeps it legible.
        FontStyles weight = !isTab && classes.Contains("primary") ? text.fontStyle | FontStyles.Bold : text.fontStyle & ~FontStyles.Bold;
        if (text.fontStyle != weight) { text.fontStyle = weight; hasCachedW = false; }
        if (!isTab && !flat && (latched || (hover && interactable)))
        {
            Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
            frame.SetBracket(4f, select.WithAlpha(hasGlyphColorOverride ? 0.55f : 0.35f));
        }
        else
        {
            frame.SetBracket(0f, Color.clear);
        }
        if (glyph != null) glyph.color = ink;
        rail.color = railInk ?? (s.Rail.HasValue ? AvStyleHost.Resolve(s.Rail, Color.clear) : Color.clear);
        if (!interactable) rail.color = rail.color.WithAlpha(rail.color.a * .55f);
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
        for (int i = 0; i < specs.Length; i++) Controls[i] = AvControl.Make(Rect, specs[i]);
    }

    public override float Measure(float width)
    {
        float w = AvFlowMath.ColumnWidth(width, Controls.Length, AvGridTokens.Gap), h = Mathf.Max(AvGridTokens.Row, MinHeight);
        foreach (AvControl c in Controls) h = Mathf.Max(h, c.PreferredHeight(w));
        return Mathf.Ceil(h);
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        float w = AvFlowMath.ColumnWidth(slot.W, Controls.Length, AvGridTokens.Gap);
        for (int i = 0; i < Controls.Length; i++) AvLay.Place(Controls[i].Rect, i * (w + AvGridTokens.Gap), 0f, w, slot.H);
    }

    public override void Restyle() { foreach (AvControl c in Controls) c.Restyle(); }
}
