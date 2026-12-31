using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// One ON/OFF switch on the SET page, with icon, label and sliding knob; reads its state through a callback so it follows
/// changes made elsewhere.
/// </summary>
internal sealed class SetToggleBar : AvPart
{
    private const float H = 36f, IconSize = 14f, TrackW = 34f, TrackH = 18f, KnobSize = 12f, KnobPad = 3f;
    private const float Inset = 6f, TitleX = Inset + IconSize + 6f;
    private readonly AvFrame hitFrame, pill, knob;
    private readonly Image divider;
    private readonly TMP_Text icon, title;
    private readonly Func<bool> get;
    private readonly KnobMotion knobMotion;
    private bool on, hover, focused, interactable = true;

    private int styledKey = -1, styledGen = -1;

    public SetToggleBar(RectTransform parent, string titleText, Func<bool> get, Action<bool> set, bool dividerAtBottom = true, AvIcon glyph = AvIcon.None)
    {
        this.get = get;
        _ = dividerAtBottom;
        Rect = AvLay.Child(parent, "Toggle " + titleText);

        hitFrame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 1f);
        AvLay.Fill(hitFrame.rectTransform);

        icon = AvIcons.Make(Rect, glyph != AvIcon.None ? glyph : SettingsIconLookup.For(titleText, toggle: true), IconSize, Color.white);

        title = AvText.Make(Rect, "Title", AvTextRole.Prose, titleText, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, true);

        pill = AvLay.Framed(Rect, "Track", default, Color.clear, Color.clear, 1f);
        pill.Radius = 0f;
        pill.Recessed = true;

        knob = AvLay.Framed(pill.rectTransform, "Knob", default, Color.clear, Color.clear, 0f);
        knob.Radius = 0f;
        knobMotion = knob.gameObject.AddComponent<KnobMotion>();
        knobMotion.Target = knob.rectTransform;
        knobMotion.enabled = false;

        divider = AvLay.Solid(Rect, "Divider", Color.clear);
        divider.enabled = false;

        AvHit hit = AvHit.On(hitFrame);
        hit.Hover = h => { hover = h; Restyle(); };
        hit.FocusChanged = f => { focused = f; Restyle(); };
        hit.Click = e =>
        {
            if (e.button != PointerEventData.InputButton.Left || !interactable) return;
            set(!on);
            Refresh();
        };
        Refresh();
    }


    public bool Interactable
    {
        get => interactable;
        set { if (interactable == value) return; interactable = value; hitFrame.GetComponent<AvHit>().Interactable = value; Restyle(); }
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
        // In the folded sidebar only the icon has room; its colour shows the state.
        bool iconOnly = s.W < TitleX + TrackW + Inset;
        AvBind.Active(title.gameObject, !iconOnly);
        AvBind.Active(pill.gameObject, !iconOnly);
        float trackX = Mathf.Max(0f, s.W - Inset - TrackW);
        AvLay.Place(icon.rectTransform, iconOnly ? (s.W - IconSize) * 0.5f : Inset, (s.H - IconSize) * 0.5f, IconSize, IconSize);
        AvLay.Place(title.rectTransform, TitleX, 0f, Mathf.Max(0f, trackX - TitleX - Inset), s.H);
        AvLay.Place(pill.rectTransform, trackX, (s.H - TrackH) * 0.5f, TrackW, TrackH);
        AvLay.Place(divider.rectTransform, Inset, s.H - 1f, s.W - 2f * Inset, 1f);
        PlaceKnob();
    }

    private void PlaceKnob()
    {
        float kx = on ? TrackW - KnobPad - KnobSize : KnobPad;
        knobMotion.MoveTo(kx, KnobPad, KnobSize);
    }

    private sealed class KnobMotion : MonoBehaviour
    {
        public RectTransform Target;
        private float currentX, targetX, y, size;
        private bool initialized;

        public void MoveTo(float nextX, float topY, float sz)
        {
            targetX = nextX;
            y = topY;
            size = sz;
            if (!initialized || !Application.isPlaying || AvMotion.ReducedMotion || !isActiveAndEnabled)
            {
                initialized = true;
                currentX = nextX;
                enabled = false;
                AvLay.Place(Target, currentX, y, size, size);
                return;
            }
            enabled = Mathf.Abs(currentX - targetX) > 0.1f;
        }

        private void OnDisable()
        {
            if (initialized && Target != null)
            {
                currentX = targetX;
                AvLay.Place(Target, currentX, y, size, size);
            }
            enabled = false;
        }

        private void Update()
        {
            if (Target == null) { enabled = false; return; }
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * (6f / Mathf.Max(0.01f, AvMotion.HoverSeconds)));
            currentX = Mathf.Lerp(currentX, targetX, k);
            if (Mathf.Abs(currentX - targetX) <= 0.1f) { currentX = targetX; enabled = false; }
            AvLay.Place(Target, currentX, y, size, size);
        }
    }

    public override void Restyle()
    {
        int key = (on ? 1 : 0) | (interactable ? 2 : 0) | (hover ? 4 : 0) | (focused ? 8 : 0);
        int gen = AvStyleHost.FuiGeneration;
        if (key == styledKey && gen == styledGen) return;
        styledKey = key;
        styledGen = gen;

        Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        Color cy = AvInk.Select;
        Color ink = AvInk.Ink;
        Color muted = AvInk.Muted;

        bool hot = (hover || focused) && interactable;
        hitFrame.Paint(hot ? s3.WithAlpha(.45f) : Color.clear, focused && interactable ? cy : Color.clear);
        hitFrame.SetBottomBar(1f, AvInk.Hairline.WithAlpha(.34f));
        title.color = !interactable ? muted : on || hot ? ink : AvInk.Dim;
        icon.color = !interactable ? muted : on ? cy : AvInk.Dim;
        Color active = interactable ? cy : muted;
        pill.Paint(on ? Color.Lerp(s0, active, .22f) : s0, hot ? ink : on ? active.WithAlpha(.75f) : AvInk.Frame.WithAlpha(.65f));
        knob.Paint(on ? active : hot ? ink : muted, Color.clear);
        divider.enabled = false;
    }
}

internal sealed class SetToggleGrid : AvPart
{
    private const float ColGap = 8f, RowGap = 2f;
    private int Columns(float width) => items.Count > 1 && width >= 404f ? 2 : 1;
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
        int cols = Columns(width);
        int rows = (count + cols - 1) / cols;
        return rows * items[0].Measure(width) + (rows - 1) * RowGap;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        int cols = Columns(s.W);
        float colW = AvFlowMath.ColumnWidth(s.W, cols, ColGap);
        int idx = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (!items[i].Shown) continue;
            int col = idx % cols;
            int row = idx / cols;
            float h = items[i].Measure(colW);
            items[i].Place(new AvSlot(col * (colW + ColGap), row * (h + RowGap), colW, h));
            idx++;
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < items.Count; i++) items[i].Restyle();
    }
}

/// <summary>
/// One slider on the SET page, with label, tick marks and value text; dragging reports a 0 to 1 position, or single steps
/// if the setting can only step.
/// </summary>
internal sealed class SetSliderRow : AvPart
{
    private const float H = 36f, IconSize = 14f, LabelW = 152f, ValueW = 68f, TrackH = 4f, ThumbW = 6f, ThumbH = 16f, HaloPad = 2f;
    private const float Inset = 6f, TitleX = Inset + IconSize + 6f;
    private readonly AvFrame trackBack, trackFill, thumbHalo, thumb, hitFrame;
    private readonly AvVector tickMarks;
    private readonly TMP_Text icon, title, valueText;
    private readonly Action<float> setNormalized;
    private readonly Action<int> stepDelta;
    private float level;
    private bool available = true, hover, focused;
    private float trackX, trackW, placedH = H;

    private int styledGen = -1, drawnGen = -1;
    private bool styledAvail = true, styledHover, drawnAvail = true;
    private float drawnTrackX = -1f, drawnTrackW = -1f;
    private string boundHelp;

    public SetSliderRow(RectTransform parent, string titleText, Action<float> onNormalized, Action<int> onStep = null, AvIcon glyph = AvIcon.None)
    {
        setNormalized = onNormalized;
        stepDelta = onStep;
        Rect = AvLay.Child(parent, "Slider " + titleText);

        if (glyph != AvIcon.None)
            icon = AvIcons.Make(Rect, glyph, IconSize, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Prose, titleText, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, true);
        title.raycastTarget = true;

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
        AvText.Fit(valueText, true);
        valueText.raycastTarget = true;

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
        AvHit sliderHit = AvHit.On(hitFrame);
        sliderHit.FocusChanged = f => { focused = f; Restyle(); };
        sliderHit.Adjust = dir =>
        {
            if (!available) return;
            if (stepDelta != null) stepDelta(dir > 0f ? 1 : -1);
            else setNormalized?.Invoke(Mathf.Clamp01(level + (dir > 0f ? 0.05f : -0.05f)));
        };
        Restyle();
    }

    public void Bind(string text, float level01, bool isAvailable, string help)
    {
        if (boundHelp != help)
        {
            boundHelp = help;
            AvTip.Set(Rect, help);
        }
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
    }

    public override float Measure(float width) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        placedH = s.H;
        float lw = Mathf.Min(LabelW, s.W * 0.38f);
        trackX = lw + 10f;
        trackW = Mathf.Max(40f, s.W - trackX - ValueW - 10f - Inset);
        float titleX = icon != null ? TitleX : Inset;
        if (icon != null) AvLay.Place(icon.rectTransform, Inset, (s.H - IconSize) * 0.5f, IconSize, IconSize);
        AvLay.Place(title.rectTransform, titleX, 0f, Mathf.Max(20f, lw - titleX), s.H);
        AvLay.Place(hitFrame.rectTransform, trackX - 6f, 0f, trackW + 12f, s.H);
        AvLay.Place(trackBack.rectTransform, trackX, (s.H - TrackH) * 0.5f - 2f, trackW, TrackH);
        AvLay.Place(valueText.rectTransform, s.W - ValueW - Inset, 0f, ValueW, s.H);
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
        const int steps = 10;
        for (int i = 0; i <= steps; i++)
        {
            float tx = trackX + trackW * (i / (float)steps);
            bool major = i % 5 == 0;
            float th = major ? 5f : 3f;
            AvStrokes.Line(b, tx, yTop, tx, yTop - th, major ? 1.1f : 0.9f, major ? majorCol : minorCol);
        }
        tickMarks.Commit();
    }

    public override void Restyle()
    {
        int gen = AvStyleHost.FuiGeneration;
        if (gen == styledGen && available == styledAvail && (hover || focused) == styledHover) return;
        styledGen = gen;
        styledAvail = available;
        styledHover = hover || focused;

        Color s1 = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
        Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Frame);
        Color cy = AvInk.Select;
        Color ink = AvInk.Ink;
        Color muted = AvInk.Muted;

        bool hot = hover || focused;
        Color offInk = muted.WithAlpha(.62f);
        Color offTrack = muted.WithAlpha(.40f);
        if (icon != null) icon.color = available ? (hot ? cy : AvInk.Dim) : offInk;
        title.color = available ? ink : offInk;
        valueText.color = available ? (hot ? cy : ink) : offInk;
        trackBack.Paint(available ? s4.WithAlpha(1f) : s4.WithAlpha(.55f), focused && available ? cy.WithAlpha(.75f) : Color.clear);
        trackFill.Paint(available ? cy : offTrack, Color.clear);
        thumbHalo.Paint(available && hot ? Color.Lerp(s1, cy, .27f) : s1.WithAlpha(1f), Color.clear);
        thumb.Paint(available ? (hot ? cy : ink) : offTrack, available ? s1.WithAlpha(0.8f) : Color.clear);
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
        string k = (AvStyleHost.WordingSource(label) ?? "").ToUpperInvariant();
        if (k.Contains("CONTROLLER") || k.Contains("GAMEPAD") || k.Contains("PAD")) return AvIcon.Gamepad;
        if (k.Contains("HOTAS") || k.Contains("STICK") || k.Contains("THROTTLE") || k.Contains("JOY")) return AvIcon.Joystick;
        if (k.Contains("KEY") || k.Contains("BIND")) return AvIcon.Keyboard;
        if (k.Contains("FUEL")) return AvIcon.Fuel;
        if (k.Contains("MISSILE") || k.Contains("WEAPON") || k.Contains("ORDNANCE")) return AvIcon.Missile;
        if (k.Contains("LIVERY") || k.Contains("PAINT") || k.Contains("CAMO")) return AvIcon.Livery;
        if (k.Contains("TUNING") || k.Contains("MAINT")) return AvIcon.Wrench;
        if (k.Contains("CODEX") || k.Contains("ENCYC")) return AvIcon.Codex;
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
        if (k.Contains("BEACON") || k.Contains("RETICLE") || k.Contains("TAC")) return AvIcon.Target;
        if (k.Contains("VISOR") || k.Contains("HUD") || k.Contains("FRAME") || k.Contains("BROW")) return AvIcon.Focus2;
        if (k.Contains("STORE") || k.Contains("LAMP") || k.Contains("GAUGE") || k.Contains("SYSTEM")) return AvIcon.Gauge;
        if (k.Contains("CLOUD") || k.Contains("WEATHER") || k.Contains("RAIN")) return AvIcon.CloudRain;
        if (k.Contains("SIZE") || k.Contains("SCALE")) return AvIcon.Maximize;
        if (k.Contains("TEXT") || k.Contains("LABEL")) return AvIcon.Typography;
        if (k.Contains("PILOT")) return AvIcon.Pilot;
        if (k.Contains("SERVER") || k.Contains("HOST") || k.Contains("LOCK")) return AvIcon.Shield;
        return toggle ? AvIcon.None : AvIcon.AdjustmentsHorizontal;
    }
}
