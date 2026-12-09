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
    private bool hover, pressed, latched, armed, interactable = true, iconRight, iconOnly;
    private Color? accent;
    private AvUiCue cue = AvUiCue.Press;
    private AvHelpTip tip;
    private float preferredWidth = -1f, preferredFontSize, preferredDeltaX;
    private string preferredText;
    private TMP_FontAsset preferredFont;

    public RectTransform Rect => (RectTransform)transform;
    public event Action Clicked;

    public static AvControl Make(RectTransform parent, Spec spec, string cssClass = "control")
    {
        RectTransform root = AvLay.Child(parent, "Control " + spec.Label);
        var c = root.gameObject.AddComponent<AvControl>();
        c.baseClass = cssClass;
        c.classes = ClassesFor(cssClass, spec.Style);
        c.frame = AvFrame.Add(root, "Frame", AvChamfer.Diagonal(4f));
        c.frame.Bracket = cssClass == "tab" || spec.Style == AvButtonStyle.Quiet ? 0f : 3f;
        AvLay.Fill(c.frame.rectTransform);
        c.rail = AvLay.Solid(root, "Rail", Color.clear);
        c.rail.rectTransform.anchorMin = new Vector2(0f, 0f); c.rail.rectTransform.anchorMax = new Vector2(1f, 0f);
        c.rail.rectTransform.pivot = new Vector2(0.5f, 0f); c.rail.rectTransform.sizeDelta = new Vector2(0f, 2f);
        c.rail.rectTransform.anchoredPosition = Vector2.zero;
        if (spec.Icon != AvIcon.None)
        {
            c.glyph = AvIcons.Make(root, spec.Icon, AvGridTokens.IconInline, Color.white);
            c.iconRight = spec.IconRight && !string.IsNullOrEmpty(spec.Label);
            c.iconOnly = string.IsNullOrEmpty(spec.Label);
            var g = c.glyph.rectTransform;
            g.anchorMin = g.anchorMax = c.iconOnly ? new Vector2(0.5f, 0.5f) : c.iconRight ? new Vector2(1f, 0.5f) : new Vector2(0f, 0.5f);
            g.pivot = c.iconOnly ? new Vector2(0.5f, 0.5f) : c.iconRight ? new Vector2(1f, 0.5f) : new Vector2(0f, 0.5f);
            g.sizeDelta = new Vector2(16f, 16f);
            g.anchoredPosition = c.iconOnly ? Vector2.zero : c.iconRight ? new Vector2(-8f, 0f) : new Vector2(8f, 0f);
        }
        c.text = AvText.Make(root, "Label", AvTextRole.Head, spec.Label, TextAlignmentOptions.Center);
        AvText.Fit(c.text, true);
        AvLay.Fill(c.text.rectTransform);
        bool hasInlineIcon = c.glyph != null && !c.iconOnly;
        c.SetLabelInsets(hasInlineIcon && !c.iconRight ? 24f : 8f, 0f, hasInlineIcon && c.iconRight ? 24f : 8f, 0f);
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

    private static string ClassesFor(string cssClass, AvButtonStyle style) => cssClass + (style == AvButtonStyle.Primary ? " primary" : style == AvButtonStyle.Quiet ? " quiet"
        : style == AvButtonStyle.Danger ? " danger" : "");

    public void SetStyle(AvButtonStyle style)
    {
        string next = ClassesFor(baseClass, style);
        if (next == classes) return;
        classes = next;
        Restyle();
    }

    public bool Latched { get => latched; set { if (latched == value) return; latched = value; if (value && fx != null) fx.Play(AvFxKind.Shine, 0.2f); Restyle(); } }
    public bool Armed { get => armed; set { if (armed == value) return; armed = value; if (fx != null) fx.Set(value ? AvFxKind.Glow : AvFxKind.None, 0.5f, 10f); Restyle(); } }
    public bool Interactable { get => interactable; set { if (interactable == value) return; interactable = value; hit.Interactable = value; Restyle(); } }
    public string Label { get => text.text; set { if (AvText.Set(text, value)) preferredWidth = -1f; } }
    public Color? Accent { get => accent; set { if (accent == value) return; accent = value; Restyle(); } }
    public float Bracket { get => frame.Bracket; set { if (frame.Bracket == value) return; frame.Bracket = value; frame.SetVerticesDirty(); } }
    public AvUiCue Cue { get => cue; set { cue = value; hit.Cue = value; } }
    public TMP_Text Glyph => glyph;

    public void SetIcon(AvIcon icon)
    {
        if (glyph != null && icon != AvIcon.None)
        {
            AvIcons.Set(glyph, icon, AvGridTokens.IconInline);
            glyph.color = text.color;
            preferredWidth = -1f;
        }
    }

    public void SingleLine()
    {
        AvText.Fit(text, false);
        preferredWidth = -1f;
    }

    public void SetLabelRole(AvTextRole role)
    {
        bool wrap = text.enableWordWrapping;
        AvType.Apply(text, role);
        AvText.Fit(text, wrap);
        preferredWidth = -1f;
    }

    public void SetLabelInsets(float left, float top, float right, float bottom)
    {
        text.rectTransform.offsetMin = new Vector2(left, bottom);
        text.rectTransform.offsetMax = new Vector2(-right, -top);
        preferredWidth = -1f;
    }

    public string Help { get => tip != null ? tip.Text : null; set => tip = AvHelpTip.Attach(frame.gameObject, value, text); }

    public float PreferredHeight(float width) =>
        AvText.Height(text, Mathf.Max(1f, width + text.rectTransform.sizeDelta.x)) - text.rectTransform.sizeDelta.y + 10f;

    internal float PreferredWidth
    {
        get
        {
            if (text == null) return 0f;
            float dx = text.rectTransform.sizeDelta.x;
            if (!text.isActiveAndEnabled || text.font == null)
                return AvText.Width(text) - dx;
            if (preferredWidth >= 0f &&
                ReferenceEquals(preferredText, text.text) &&
                ReferenceEquals(preferredFont, text.font) &&
                preferredFontSize == text.fontSize &&
                preferredDeltaX == dx)
                return preferredWidth;
            float width = AvText.Width(text) - dx;
            if (!text.isActiveAndEnabled) return width;
            preferredText = text.text;
            preferredFont = text.font;
            preferredFontSize = text.fontSize;
            preferredDeltaX = dx;
            preferredWidth = width;
            return preferredWidth;
        }
    }

    public void Restyle()
    {
        string state = !interactable ? "disabled" : pressed ? "pressed" : armed ? "armed" : latched ? "latched" : hover ? "hover" : null;
        AvStyle s = AvStyleHost.FuiStyle(classes, state);
        Color back = AvStyleHost.Resolve(s.Background, AvTheme.Surface), edge = AvStyleHost.Resolve(s.Border, AvTheme.Frame);
        Color ink = AvStyleHost.Resolve(s.Color, AvTheme.TextPrimary);

        if (!interactable && latched)
        {
            s = AvStyleHost.FuiStyle(classes, "latched");
            Color on = AvStyleHost.Resolve(s.Background, AvTheme.Surface);
            back = on.WithAlpha(on.a * 0.7f);
            edge = AvStyleHost.Resolve(s.Border, AvTheme.Frame).WithAlpha(0.75f);
            ink = AvStyleHost.Resolve(s.Color, AvTheme.TextPrimary).WithAlpha(0.82f);
        }
        if (interactable && hover && !pressed && (latched || armed)) edge = Color.Lerp(edge, ink, 0.35f);
        Color? railInk = null;
        if (accent.HasValue && interactable && !classes.Contains("danger"))
        {
            Color a = accent.Value;
            if (classes.Contains("primary")) { back = a.WithAlpha(pressed ? 0.36f : hover ? 0.25f : 0.14f); edge = a; ink = Color.Lerp(Color.white, a, 0.15f); railInk = a; }
            else if (latched || armed || pressed) { back = a.WithAlpha(pressed ? 0.32f : hover ? 0.22f : 0.18f); edge = a; ink = Color.Lerp(Color.white, a, 0.25f); railInk = a; }
            else if (hover) { back = a.WithAlpha(0.1f); edge = a.WithAlpha(0.8f); ink = Color.white; }
            else edge = a.WithAlpha(0.35f);
        }
        frame.Paint(back, edge);
        text.color = ink;
        Color bracket = (accent ?? ink).WithAlpha(!interactable ? 0f : hover ? 1f : latched || armed ? 0.85f : 0f);
        if (bracket != frame.BracketColor) { frame.BracketColor = bracket; frame.SetVerticesDirty(); }
        if (glyph != null) glyph.color = ink;
        rail.color = railInk ?? (s.Rail.HasValue ? AvStyleHost.Resolve(s.Rail, Color.clear) : Color.clear);
        if (!interactable) rail.color = rail.color.WithAlpha(rail.color.a * .55f);
    }
}

public sealed class AvButtons : AvPart
{
    public AvControl[] Controls { get; }
    public float MinHeight;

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
