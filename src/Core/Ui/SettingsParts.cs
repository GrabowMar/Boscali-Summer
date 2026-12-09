using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed class SetToggleBar : AvPart
{
    private const float H = 40f, IconSize = 13f, TrackW = 34f, TrackH = 18f, KnobW = 14f, KnobH = 12f, KnobPad = 3f;
    private readonly AvFrame hitFrame, pill, knob;
    private readonly Image divider;
    private readonly TMP_Text icon, title;
    private readonly Func<bool> get;
    private bool on, hover, interactable = true, showDivider = true;
    private float width;
    private AvHelpTip helpTip;
    private string lastHelp;
    private int styledKey = -1, styledGen = -1;

    public SetToggleBar(RectTransform parent, string titleText, Func<bool> get, Action<bool> set, bool dividerAtBottom = true, AvIcon glyph = AvIcon.None)
    {
        this.get = get;
        showDivider = dividerAtBottom;
        Rect = AvLay.Child(parent, "Toggle " + titleText);

        hitFrame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
        AvLay.Fill(hitFrame.rectTransform);

        icon = AvIcons.Make(Rect, glyph != AvIcon.None ? glyph : SettingsIconLookup.For(titleText, toggle: true), IconSize, Color.white);

        title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false);

        pill = AvLay.Framed(Rect, "Track", default, Color.clear, Color.clear, 1f);
        pill.Radius = 0f;
        pill.Recessed = true;

        knob = AvLay.Framed(Rect, "Knob", default, Color.clear, Color.clear, 1f);
        knob.Radius = 0f;

        divider = AvLay.Solid(Rect, "Divider", Color.clear);
        divider.enabled = showDivider;

        AvHit hit = AvHit.On(hitFrame);
        hit.Hover = h => { hover = h; Restyle(); };
        hit.Click = e =>
        {
            if (e.button != PointerEventData.InputButton.Left || !interactable) return;
            set(!on);
            Refresh();
        };
        Refresh();
    }

    public string Help
    {
        set
        {
            if (lastHelp == value) return;
            lastHelp = value;
            if (helpTip == null) helpTip = AvHelpTip.Attach(hitFrame.gameObject, value, title);
            else helpTip.Text = value;
        }
    }

    public bool Interactable
    {
        get => interactable;
        set { if (interactable == value) return; interactable = value; hitFrame.GetComponent<AvHit>().Interactable = value; Restyle(); }
    }

    public bool ShowDivider
    {
        get => showDivider;
        set { if (showDivider == value) return; showDivider = value; divider.enabled = value; }
    }

    public void Refresh()
    {
        bool now = get();
        if (now != on) { on = now; PlaceKnob(); }
        Restyle();
    }

    public override float Measure(float w) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        width = s.W;
        float trackX = Mathf.Max(0f, s.W - TrackW);
        AvLay.Place(icon.rectTransform, 2f, (s.H - IconSize) * 0.5f, IconSize, IconSize);
        AvLay.Place(title.rectTransform, 20f, 0f, Mathf.Max(0f, trackX - 28f), s.H);
        AvLay.Place(pill.rectTransform, trackX, (s.H - TrackH) * 0.5f, TrackW, TrackH);
        AvLay.Place(divider.rectTransform, 0f, s.H - 1f, s.W, 1f);
        PlaceKnob();
    }

    private void PlaceKnob()
    {
        if (width <= 0f) return;
        float trackX = Mathf.Max(0f, width - TrackW);
        float kx = trackX + (on ? TrackW - KnobPad - KnobW : KnobPad);
        AvLay.Place(knob.rectTransform, kx, (H - KnobH) * 0.5f, KnobW, KnobH);
    }

    public override void Restyle()
    {
        int key = (on ? 1 : 0) | (interactable ? 2 : 0) | (hover ? 4 : 0);
        int gen = AvStyleHost.FuiGeneration;
        if (key == styledKey && gen == styledGen) return;
        styledKey = key;
        styledGen = gen;

        Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        Color cy = AvInk.Select;
        Color ink = AvInk.Ink;
        Color muted = AvInk.Muted;
        Color hair = AvInk.Hairline;

        hitFrame.Paint(hover && interactable ? s3.WithAlpha(0.35f) : Color.clear, Color.clear);
        title.color = interactable ? ink : muted;
        bool lit = on && interactable;
        icon.color = !interactable ? muted : lit ? cy.WithAlpha(0.88f) : AvInk.Dim.WithAlpha(0.75f);
        pill.Paint(lit ? cy.WithAlpha(0.18f) : s0, lit ? cy.WithAlpha(0.55f) : hair);
        knob.Paint(lit ? Color.Lerp(s3, cy, 0.28f) : s3, lit ? cy.WithAlpha(0.65f) : hair);
        knob.SetLeftBar(2f, lit ? cy : muted.WithAlpha(0.65f));
        divider.color = hair;
        divider.enabled = showDivider;
    }
}

internal sealed class SetToggleGrid : AvPart
{
    private const float ColGap = 24f;
    private readonly List<SetToggleBar> items = new List<SetToggleBar>(8);

    public SetToggleGrid(RectTransform parent) { Rect = AvLay.Child(parent, "ToggleGrid"); }

    public SetToggleBar Add(SetToggleBar bar)
    {
        bar.Parent = this;
        items.Add(bar);
        bar.Rect.SetParent(Rect, false);
        return bar;
    }

    public override float Measure(float width)
    {
        int count = 0;
        for (int i = 0; i < items.Count; i++) if (items[i].Shown) count++;
        if (count == 0) return 0f;
        int rows = (count + 1) / 2;
        return rows * items[0].Measure(width);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float colW = AvFlowMath.ColumnWidth(s.W, 2, ColGap);
        int idx = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (!items[i].Shown) continue;
            int col = idx % 2;
            int row = idx / 2;
            float h = items[i].Measure(colW);
            items[i].Place(new AvSlot(col * (colW + ColGap), row * h, colW, h));
            idx++;
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < items.Count; i++) items[i].Restyle();
    }
}

internal sealed class SetSliderRow : AvPart
{
    private const float H = 40f, IconSize = 13f, LabelW = 140f, ValueW = 48f, TrackH = 4f, ThumbW = 6f, ThumbH = 16f, HaloPad = 2f;
    private readonly AvFrame trackBack, trackFill, thumbHalo, thumb, hitFrame;
    private readonly AvVector tickMarks;
    private readonly TMP_Text icon, title, valueText;
    private readonly Action<float> setNormalized;
    private readonly Action<int> stepDelta;
    private float level;
    private bool available = true, hover;
    private float trackX, trackW, placedH = H;
    private AvHelpTip helpTip;
    private string lastHelp;
    private int styledGen = -1, drawnGen = -1;
    private bool styledAvail = true, styledHover, drawnAvail = true;
    private float drawnTrackX = -1f, drawnTrackW = -1f;

    public SetSliderRow(RectTransform parent, string titleText, Action<float> onNormalized, Action<int> onStep = null, AvIcon glyph = AvIcon.None)
    {
        setNormalized = onNormalized;
        stepDelta = onStep;
        Rect = AvLay.Child(parent, "Slider " + titleText);

        icon = AvIcons.Make(Rect, glyph != AvIcon.None ? glyph : SettingsIconLookup.For(titleText, toggle: false), IconSize, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false);

        hitFrame = AvLay.Framed(Rect, "Hit", default, Color.clear, Color.clear, 0f);
        hitFrame.raycastTarget = true;

        tickMarks = AvVector.Create(Rect, "TrackTicks", 24);

        trackBack = AvLay.Framed(Rect, "TrackBack", default, Color.clear, Color.clear, 0f);
        trackBack.Radius = 0f;
        trackBack.Recessed = true;

        trackFill = AvLay.Framed(Rect, "TrackFill", default, Color.clear, Color.clear, 0f);
        trackFill.Radius = 0f;

        thumbHalo = AvLay.Framed(Rect, "ThumbHalo", default, Color.clear, Color.clear, 0f);
        thumbHalo.Radius = 0f;

        thumb = AvLay.Framed(Rect, "Thumb", default, Color.clear, Color.clear, 1f);
        thumb.Radius = 0f;

        valueText = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(valueText, false);

        SliderDrag drag = hitFrame.gameObject.AddComponent<SliderDrag>();
        drag.Init(trackBack.rectTransform,
            norm =>
            {
                if (!available) return;
                if (setNormalized != null) setNormalized(norm);
                else if (stepDelta != null)
                {
                    if (norm < level - 0.03f) stepDelta(-1);
                    else if (norm > level + 0.03f) stepDelta(1);
                }
            },
            h => { hover = h; Restyle(); });
        Restyle();
    }

    public void Bind(string text, float level01, bool isAvailable, string help)
    {
        AvText.Set(valueText, text);
        float next = Mathf.Clamp01(float.IsNaN(level01) ? 0f : level01);
        if (!Mathf.Approximately(level, next))
        {
            level = next;
            PlaceThumb();
        }
        if (available != isAvailable)
        {
            available = isAvailable;
            Restyle();
        }
        if (lastHelp != help)
        {
            lastHelp = help;
            if (helpTip == null) helpTip = AvHelpTip.Attach(hitFrame.gameObject, help, title);
            else helpTip.Text = help;
        }
    }

    public override float Measure(float width) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        placedH = s.H;
        float lw = Mathf.Min(LabelW, s.W * 0.38f);
        trackX = lw + 10f;
        trackW = Mathf.Max(40f, s.W - trackX - ValueW - 10f);
        AvLay.Place(icon.rectTransform, 2f, (s.H - IconSize) * 0.5f, IconSize, IconSize);
        AvLay.Place(title.rectTransform, 20f, 0f, Mathf.Max(20f, lw - 20f), s.H);
        AvLay.Place(hitFrame.rectTransform, trackX - 6f, 0f, trackW + 12f, s.H);
        AvLay.Place(trackBack.rectTransform, trackX, (s.H - TrackH) * 0.5f - 2f, trackW, TrackH);
        AvLay.Place(valueText.rectTransform, s.W - ValueW, 0f, ValueW, s.H);
        PlaceThumb();
        DrawTicks();
    }

    private void PlaceThumb()
    {
        if (trackW <= 0f) return;
        float fillW = trackW * level;
        float cy = placedH * 0.5f - 2f;
        float ty = cy - TrackH * 0.5f;
        AvLay.Place(trackFill.rectTransform, trackX, ty, Mathf.Max(0f, fillW), TrackH);
        float cx = trackX + fillW;
        float haloW = ThumbW + 2f * HaloPad;
        float haloH = ThumbH + 2f * HaloPad;
        AvLay.Place(thumbHalo.rectTransform, cx - haloW * 0.5f, cy - haloH * 0.5f, haloW, haloH);
        AvLay.Place(thumb.rectTransform, cx - ThumbW * 0.5f, cy - ThumbH * 0.5f, ThumbW, ThumbH);
    }

    private void DrawTicks()
    {
        if (tickMarks == null || trackW <= 0f) return;
        int gen = AvStyleHost.FuiGeneration;
        if (drawnGen == gen && drawnAvail == available &&
            Mathf.Approximately(drawnTrackX, trackX) && Mathf.Approximately(drawnTrackW, trackW))
            return;
        drawnGen = gen;
        drawnAvail = available;
        drawnTrackX = trackX;
        drawnTrackW = trackW;

        AvQuadBuffer b = tickMarks.Buffer;
        b.Clear();
        // Bottom-up coordinates: track bottom sits at (placedH * 0.5f + 2f) - TrackH * 0.5f
        float trackBottom = placedH * 0.5f + 2f - TrackH * 0.5f;
        float yTop = trackBottom - 2f;
        Rgba majorCol = (available ? AvInk.Dim.WithAlpha(0.55f) : AvInk.Muted.WithAlpha(0.35f)).ToRgba();
        Rgba minorCol = (available ? AvInk.Hairline.WithAlpha(0.70f) : AvInk.Muted.WithAlpha(0.25f)).ToRgba();
        const int steps = 8;
        for (int i = 0; i <= steps; i++)
        {
            float tx = trackX + trackW * (i / (float)steps);
            bool major = (i & 1) == 0;
            float th = major ? 5f : 3f;
            AvStrokes.Line(b, tx, yTop, tx, yTop - th, major ? 1.1f : 0.9f, major ? majorCol : minorCol);
        }
        tickMarks.Commit();
    }

    public override void Restyle()
    {
        int gen = AvStyleHost.FuiGeneration;
        if (gen == styledGen && available == styledAvail && hover == styledHover) return;
        styledGen = gen;
        styledAvail = available;
        styledHover = hover;

        Color s1 = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
        Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Frame);
        Color cy = AvInk.Select;
        Color ink = AvInk.Ink;
        Color muted = AvInk.Muted;

        icon.color = available ? (hover ? cy : AvInk.Dim.WithAlpha(0.80f)) : muted;
        title.color = available ? ink : muted;
        valueText.color = available ? ink : muted;
        trackBack.Paint(s4.WithAlpha(1f), Color.clear);
        trackFill.Paint(available ? cy : muted, Color.clear);
        thumbHalo.Paint(s1.WithAlpha(1f), Color.clear);
        thumb.Paint(available ? (hover ? cy : ink) : muted, available ? s1.WithAlpha(0.8f) : Color.clear);
        DrawTicks();
    }

    private sealed class SliderDrag : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerEnterHandler, IPointerExitHandler
    {
        private RectTransform track;
        private Action<float> onValue;
        private Action<bool> onHover;

        public void Init(RectTransform trackRect, Action<float> onVal, Action<bool> hoverCb)
        {
            track = trackRect;
            onValue = onVal;
            onHover = hoverCb;
        }

        public void OnPointerEnter(PointerEventData e) => onHover?.Invoke(true);
        public void OnPointerExit(PointerEventData e) => onHover?.Invoke(false);

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) Push(e);
        }

        public void OnDrag(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) Push(e);
        }

        private void Push(PointerEventData e)
        {
            if (track == null || onValue == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(track, e.position, e.pressEventCamera, out Vector2 local)) return;
            Rect r = track.rect;
            float norm = r.width > 0f ? Mathf.Clamp01((local.x - r.xMin) / r.width) : 0f;
            onValue(norm);
        }
    }
}

internal sealed class SetRingRow : AvPart
{
    private const float Gap = 0f;
    private readonly List<AvPart> cells = new List<AvPart>(4);

    public SetRingRow(RectTransform parent) { Rect = AvLay.Child(parent, "SliderGroup"); }

    public T Add<T>(T part) where T : AvPart
    {
        part.Parent = this;
        cells.Add(part);
        part.Rect.SetParent(Rect, false);
        return part;
    }

    public override float Measure(float width)
    {
        float total = 0f;
        bool any = false;
        for (int i = 0; i < cells.Count; i++)
        {
            if (!cells[i].Shown) continue;
            if (any) total += Gap;
            total += cells[i].Measure(width);
            any = true;
        }
        return total;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float y = 0f;
        for (int i = 0; i < cells.Count; i++)
        {
            if (!cells[i].Shown) continue;
            float h = cells[i].Measure(s.W);
            cells[i].Place(new AvSlot(0f, y, s.W, h));
            y += h + Gap;
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < cells.Count; i++) cells[i].Restyle();
    }
}

internal static class SettingsIconLookup
{
    public static AvIcon For(string label, bool toggle)
    {
        string k = (label ?? "").ToUpperInvariant();
        if (k.Contains("GLASS") || k.Contains("VIGNETTE") || k.Contains("VISIB") || k.Contains("BACKDROP") || k.Contains("OPACITY")) return AvIcon.Eye;
        if (k.Contains("SCANLINE") || k.Contains("LIFE") || k.Contains("REACT") || k.Contains("SWAY") || k.Contains("SHAKE")) return AvIcon.Activity;
        if (k.Contains("EFFECT") || k.Contains("PART") || k.Contains("ARC")) return AvIcon.LayersSubtract;
        if (k.Contains("LIGHT") || k.Contains("GLARE") || k.Contains("HUE") || k.Contains("TINT")) return AvIcon.Star;
        if (k.Contains("MOTION") || k.Contains("POWER") || k.Contains("BOOT") || k.Contains("BOOST")) return AvIcon.Bolt;
        if (k.Contains("ORDER") || k.Contains("NOTICE") || k.Contains("COMM")) return AvIcon.Message2;
        if (k.Contains("HELP")) return AvIcon.InfoCircle;
        if (k.Contains("VOLUME") || k.Contains("SOUND") || k.Contains("AUDIO")) return AvIcon.Volume;
        if (k.Contains("WING") || k.Contains("AIR") || k.Contains("JET")) return AvIcon.Plane;
        if (k.Contains("MAP") || k.Contains("FEED") || k.Contains("TERRAIN") || k.Contains("GRID")) return AvIcon.Map2;
        if (k.Contains("ALERT") || k.Contains("WARN")) return AvIcon.AlertTriangle;
        if (k.Contains("MISSILE") || k.Contains("BEACON") || k.Contains("RETICLE") || k.Contains("TAC")) return AvIcon.Target;
        if (k.Contains("VISOR") || k.Contains("HUD") || k.Contains("FRAME") || k.Contains("BROW")) return AvIcon.Focus2;
        if (k.Contains("STORE") || k.Contains("LAMP") || k.Contains("GAUGE") || k.Contains("SYSTEM")) return AvIcon.Gauge;
        if (k.Contains("CLOUD") || k.Contains("WEATHER") || k.Contains("RAIN")) return AvIcon.CloudRain;
        if (k.Contains("SIZE") || k.Contains("SCALE")) return AvIcon.Maximize;
        if (k.Contains("TEXT") || k.Contains("LABEL")) return AvIcon.Typography;
        if (k.Contains("PILOT")) return AvIcon.Pilot;
        if (k.Contains("SERVER") || k.Contains("HOST") || k.Contains("LOCK")) return AvIcon.Shield;
        return toggle ? AvIcon.Settings : AvIcon.AdjustmentsHorizontal;
    }
}
