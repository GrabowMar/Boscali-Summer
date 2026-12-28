using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Radio.Domain;
using BoscaliSummer.Features.Radio.Runtime;

namespace BoscaliSummer.Features.Radio.Presentation;

internal sealed class RadioHudLine : HudLineWidget
{
    private const string WidgetOwner = "radio-now-playing";

    private RadioManager manager;
    private string text;
    private string detail;
    private float bar;

    protected override string Owner => WidgetOwner;
    protected override string ChannelKey => "radio";
    protected override float RefreshSeconds => 0.5f;

    internal void Configure(RadioManager source)
    {
        manager = source;
    }

    protected override bool WantsLine()
    {
        text = null;
        if (manager == null || !MissionProfile.AllowsModule("radio")) return false;

        bool deck = manager.DeckEngaged;
        bool receiver = !deck && manager.IsEngaged;
        if (!deck && !receiver) return false;

        text = RadioHudCopy.Text(deck ? "Music" : manager.CurrentChannelName);
        detail = deck
            ? RadioHudCopy.Detail(manager.DeckCurrentTitle, manager.DeckPaused)
            : RadioHudCopy.Detail(manager.CurrentTrackTitle, manager.IsPaused);
        bar = RadioHudCopy.Bar(deck ? manager.DeckProgress : manager.Progress);
        return true;
    }

    protected override void Write(HudLineHandle line) => line.Set(HudTone.Info, text, detail, bar);
}

internal static class RadioMonogram
{
    private const int MaxCache = 64;
    private static readonly char[] SplitChars = { ' ', '-', '.' };
    private static readonly Dictionary<(string name, string code), string> Cache = new Dictionary<(string, string), string>(16);

    public static string FromName(string name, string explicitCode = null)
    {
        var key = (name ?? string.Empty, explicitCode ?? string.Empty);
        if (Cache.TryGetValue(key, out string cached)) return cached;
        string value = Compute(name, explicitCode);
        if (Cache.Count >= MaxCache) Cache.Clear();
        Cache[key] = value;
        return value;
    }

    private static string Compute(string name, string explicitCode)
    {
        if (!string.IsNullOrEmpty(explicitCode) && explicitCode != "--")
            return explicitCode.Length <= 3 ? explicitCode : explicitCode.Substring(0, 3);
        if (string.IsNullOrWhiteSpace(name)) return "Rad";
        string[] parts = name.Split(SplitChars, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3)
            return ("" + char.ToUpperInvariant(parts[0][0]) + char.ToUpperInvariant(parts[1][0]) + char.ToUpperInvariant(parts[2][0]));
        if (parts.Length == 2)
        {
            string a = parts[0], b = parts[1];
            if (char.IsDigit(b[0]) && b.Length >= 2)
                return ("" + char.ToUpperInvariant(a[0]) + b[0] + b[1]);
            return ("" + char.ToUpperInvariant(a[0]) + char.ToUpperInvariant(b[0]));
        }
        string clean = parts[0];
        return clean.Length <= 3 ? clean.ToUpperInvariant() : clean.Substring(0, 3).ToUpperInvariant();
    }
}

internal readonly struct RadioStripItem
{
    public readonly AvControl.Spec Spec;
    public readonly float Weight;
    public readonly bool NewGroup;
    public readonly float FixedWidth;

    public RadioStripItem(string label, Action click, AvButtonStyle style, AvIcon icon, float weight = 1f, bool newGroup = false, float fixedWidth = 0f)
    {
        Spec = new AvControl.Spec(label, click, style, icon);
        Weight = weight;
        NewGroup = newGroup;
        FixedWidth = fixedWidth;
    }
}

/// <summary>
/// One row of buttons on the Radio page, with fixed or weighted widths and group gaps; used for play and track keys,
/// shuffle and repeat, and each military channel.
/// </summary>
internal sealed class RadioStripPart : AvPart
{
    private const float InGap = 6f, GroupGap = 10f;

    private readonly struct Entry
    {
        public readonly AvControl Control;
        public readonly float Weight;
        public readonly bool NewGroup;
        public readonly float FixedWidth;

        public Entry(AvControl control, float weight, bool newGroup, float fixedWidth)
        {
            Control = control;
            Weight = weight;
            NewGroup = newGroup;
            FixedWidth = fixedWidth;
        }
    }

    private readonly Entry[] entries;

    public AvControl this[int index] => entries[index].Control;

    public RadioStripPart(RectTransform parent, params RadioStripItem[] items)
    {
        Rect = AvLay.Child(parent, "Strip");
        entries = new Entry[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            float fw = Mathf.Max(0f, items[i].FixedWidth);
            float w = fw > 0f ? 0f : Mathf.Max(0.1f, items[i].Weight);
            entries[i] = new Entry(AvControl.Make(Rect, items[i].Spec), w, items[i].NewGroup, fw);
        }
    }

    public void SetButtonShown(int index, bool shown)
    {
        if (AvBind.Active(entries[index].Control, shown)) Owner?.RequestRelayout();
    }

    public override float Measure(float width) => 36f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float available = s.W, weight = 0f;
        bool first = true;
        foreach (Entry entry in entries)
        {
            if (!entry.Control.gameObject.activeSelf) continue;
            if (!first) available -= entry.NewGroup ? GroupGap : InGap;
            first = false;
            available -= entry.FixedWidth;
            weight += entry.Weight;
        }
        float unit = Mathf.Max(0f, available) / Mathf.Max(0.1f, weight);
        float x = 0f;
        first = true;
        foreach (Entry entry in entries)
        {
            if (!entry.Control.gameObject.activeSelf) continue;
            if (!first) x += entry.NewGroup ? GroupGap : InGap;
            first = false;
            float w = entry.FixedWidth > 0f ? entry.FixedWidth : unit * entry.Weight;
            AvBind.Place(entry.Control.Rect, x, 0f, w, s.H);
            x += w;
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < entries.Length; i++) entries[i].Control.Restyle();
    }
}

/// <summary>
/// Draws the tuned-station card on the Radio page's Broadcast tab: frequency, station and track name, a dial scale with
/// needle, and signal bars.
/// </summary>
internal sealed class RadioOnAirPart : AvPart
{
    private const float H = 126f, Badge = 32f, Pad = 14f, SignalW = 28f;
    private readonly AvFrame back, badgeFrame;
    private readonly AvVector scaleVector;
    private readonly TMP_Text badgeCode, eyebrow, station, subtitle, freq, band, sigLabel, scaleMin, scaleMax;
    private Color tint = AvTheme.Friendly;
    private float dialNorm = 0.05f, placedW, placedH, drawnNorm = -1f;
    private int signalBars = 4, styledGen = -1, styledFxRev = -1, drawnGen = -1, drawnBars = -1;
    private bool blackout, isLive, drawnBlackout, drawnLive;
    private RadioBand currentBand = RadioBand.Fm;

    public RadioOnAirPart(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "OnAir");
        back = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
        back.Radius = 0f;
        AvLay.Fill(back.rectTransform);
        scaleVector = AvVector.Create(Rect, "ScaleVector", 160);

        badgeFrame = AvLay.Framed(Rect, "Badge", default, Color.clear, Color.clear, 0f);
        badgeFrame.TacticalCut = 4f;
        badgeCode = AvText.Make(badgeFrame.rectTransform, "Code", AvTextRole.Micro, "", TextAlignmentOptions.Center);
        AvText.Fit(badgeCode, false);

        eyebrow = AvText.Make(Rect, "Eyebrow", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(eyebrow, false);
        station = AvText.Make(Rect, "Station", AvTextRole.Headline, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(station, false);
        subtitle = AvText.Make(Rect, "Subtitle", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(subtitle, true);

        freq = AvText.Make(Rect, "Freq", AvTextRole.Display, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(freq, false);
        band = AvText.Make(Rect, "Band", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(band, false);
        sigLabel = AvText.Make(Rect, "SigLabel", AvTextRole.Micro, MfdStrings.Radio.Sig, TextAlignmentOptions.Center);
        AvText.Fit(sigLabel, false);

        scaleMin = AvText.Make(Rect, "ScaleMin", AvTextRole.Micro, "87.5", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(scaleMin, false);
        scaleMax = AvText.Make(Rect, "ScaleMax", AvTextRole.Micro, MfdStrings.Radio.Value1080Mhz, TextAlignmentOptions.MidlineRight);
        AvText.Fit(scaleMax, false);
        Restyle();
    }

    public override float Measure(float width) => H;

    public void Set(Color stationColor, string code, string stateEyebrow, string stationName, string subLine,
        string freqText, string bandText, float normalizedDial = 0.5f, int bars = 4, bool isBlackout = false, bool onAir = false, RadioBand radioBand = RadioBand.Fm)
    {
        AvBind.Text(badgeCode, code);
        AvBind.Text(eyebrow, stateEyebrow);
        AvBind.Text(station, stationName);
        AvBind.Text(subtitle, subLine);
        AvBind.Text(freq, freqText);
        AvBind.Text(band, bandText);

        float nextNorm = Mathf.Clamp01(normalizedDial);
        int nextBars = Mathf.Clamp(bars, 0, 5);
        bool vectorChanged = !Mathf.Approximately(dialNorm, nextNorm) || signalBars != nextBars ||
            blackout != isBlackout || isLive != onAir;
        if (currentBand != radioBand) SetBand(radioBand);
        if (vectorChanged)
        {
            dialNorm = nextNorm;
            signalBars = nextBars;
            blackout = isBlackout;
            isLive = onAir;
            RedrawScale();
        }
        if (tint != stationColor)
        {
            tint = stationColor;
            styledGen = -1;
            Restyle();
        }
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float readoutWidth = Mathf.Min(125f, s.W * .26f);
        float mx = Pad + readoutWidth + 12f;
        float sx = s.W - Pad - SignalW;
        float mw = Mathf.Max(25f, sx - mx - 8f);
        AvBind.Place(freq.rectTransform, Pad, 14f, readoutWidth, 34f);
        AvBind.Place(band.rectTransform, Pad + 2f, 48f, readoutWidth, 18f);
        AvBind.Place(badgeFrame.rectTransform, mx, 10f, Badge, 18f);
        AvLay.Fill(badgeCode.rectTransform);
        AvBind.Place(eyebrow.rectTransform, mx + Badge + 8f, 10f, Mathf.Max(20f, mw - Badge - 8f), 18f);
        AvBind.Place(station.rectTransform, mx, 30f, mw, 26f);
        AvBind.Place(subtitle.rectTransform, mx, 56f, mw, 31f);
        AvBind.Place(sigLabel.rectTransform, sx, 49f, SignalW, 16f);

        AvBind.Place(scaleMin.rectTransform, Pad, H - 17f, 64f, 14f);
        AvBind.Place(scaleMax.rectTransform, s.W - Pad - 84f, H - 17f, 84f, 14f);

        bool resized = !Mathf.Approximately(placedW, s.W) || !Mathf.Approximately(placedH, s.H);
        placedW = s.W;
        placedH = s.H;
        if (resized) RedrawScale(force: true);
    }

    public override void Restyle()
    {
        int gen = AvStyleHost.FuiGeneration;
        int fxRev = AvMotion.Revision;
        if (gen == styledGen && fxRev == styledFxRev) return;
        styledGen = gen;
        styledFxRev = fxRev;

        Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        back.Paint(s2, Color.clear);

        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
        badgeFrame.Paint(Color.Lerp(ground, tint, 0.24f).WithAlpha(1f), Color.clear);
        Color badgeInk = AvTheme.Unity(AvThemes.Lift(tint.ToRgba(), Color.Lerp(ground, tint, 0.24f).ToRgba()));
        AvBind.Color(badgeCode, badgeInk);
        AvBind.Color(eyebrow, AvInk.Muted);
        AvBind.Color(station, AvInk.Ink);
        AvBind.Color(subtitle, AvInk.Dim);
        AvBind.Color(freq, AvInk.Select);
        AvBind.Color(band, AvInk.Dim);
        AvBind.Color(sigLabel, AvInk.Muted);
        AvBind.Color(scaleMin, AvInk.Muted);
        AvBind.Color(scaleMax, AvInk.Muted);
        RedrawScale(force: true);
    }

    private void SetBand(RadioBand next)
    {
        currentBand = next;
        bool mw = next == RadioBand.Mw;
        bool air = next == RadioBand.Air;
        int lo = mw ? RadioBands.MwMinKilohertz : air ? RadioBands.AirMinKilohertz : RadioBands.FmMinKilohertz;
        int hi = mw ? RadioBands.MwMaxKilohertz : air ? RadioBands.AirMaxKilohertz : RadioBands.FmMaxKilohertz;
        AvText.Set(scaleMin, RadioBands.Format(next, lo));
        AvText.Set(scaleMax, RadioBands.Format(next, hi) + " " + (mw ? MfdStrings.Radio.Khz : MfdStrings.Radio.Mhz));
    }

    private void RedrawScale(bool force = false)
    {
        if (scaleVector == null || placedW <= 0f || placedH <= 0f) return;
        int gen = AvStyleHost.FuiGeneration;
        if (!force && drawnGen == gen && Mathf.Approximately(drawnNorm, dialNorm) &&
            drawnBars == signalBars && drawnBlackout == blackout && drawnLive == isLive)
            return;
        drawnGen = gen;
        drawnNorm = dialNorm;
        drawnBars = signalBars;
        drawnBlackout = blackout;
        drawnLive = isLive;

        AvQuadBuffer b = scaleVector.Buffer;
        b.Clear();

        // Separate the frequency readout from the programme and station details.
        float divider = Pad + Mathf.Min(125f, placedW * .26f) + 2f;
        AvStrokes.Line(b, divider, placedH - 12f, divider, placedH - 81f, 1f, AvInk.Hairline.ToRgba());
        float x0 = Pad;
        float x1 = Mathf.Max(x0 + 40f, placedW - Pad);
        float baseY = 22f;
        Rgba trackCol = AvInk.Hairline.WithAlpha(0.65f).ToRgba();
        Rgba tickCol = AvInk.Dim.WithAlpha(0.50f).ToRgba();
        Rgba needleCol = (blackout ? AvInk.State(AvState.Danger) : isLive ? AvInk.State(AvState.Ready) : AvInk.Select).ToRgba();

        AvStrokes.Line(b, x0, baseY, x1, baseY, 1.1f, trackCol);
        const int ticks = 40;
        for (int i = 0; i <= ticks; i++)
        {
            float tx = Mathf.Lerp(x0, x1, i / (float)ticks);
            bool major = i % 10 == 0;
            bool mid = !major && i % 5 == 0;
            float th = major ? 12f : mid ? 7f : 4f;
            AvStrokes.Line(b, tx, baseY, tx, baseY + th, major ? 1.3f : 0.9f, major ? tickCol : trackCol);
        }

        float nx = Mathf.Lerp(x0 + 2f, x1 - 2f, dialNorm);
        AvStrokes.Line(b, Mathf.Max(x0, nx - 10f), baseY, Mathf.Min(x1, nx + 10f), baseY, 1.8f, needleCol);
        AvStrokes.Line(b, nx, baseY - 2f, nx, baseY + 10f, 1.8f, needleCol);
        AvStrokes.Diamond(b, nx, baseY + 11.5f, 2.5f, 1.2f, needleCol);

        // Multi-bar RF signal strength meter beside 88.5 MHz
        float sigX = placedW - Pad - SignalW;
        float sigBottomY = placedH - 44f;
        Rgba barOff = AvInk.Hairline.WithAlpha(0.45f).ToRgba();
        Rgba barOn = (blackout ? AvInk.State(AvState.Danger) : isLive ? AvInk.State(AvState.Ready) : AvInk.Select).ToRgba();
        for (int i = 0; i < 5; i++)
        {
            float bx = sigX + i * 6f;
            float bh = 6f + i * 5f;
            bool lit = !blackout && i < signalBars;
            AvStrokes.Fill(b, bx, sigBottomY, 3f, bh, lit ? barOn : barOff);
        }

        scaleVector.Commit();
    }
}

/// <summary>
/// The draggable broadcast volume bar on the Radio page, with tick marks and a percentage; it only reports the value the
/// mouse picked and stores no setting.
/// </summary>
internal sealed class RadioVolumeSlider : AvPart
{
    private const float H = 42f, IconSize = 16f, LabelW = 144f, ValueW = 46f, TrackH = 4f, ThumbW = 8f, ThumbH = 18f, HaloPad = 3f;
    private readonly AvFrame trackBack, trackFill, thumbHalo, thumb, hitFrame;
    private readonly AvVector tickMarks;
    private readonly TMP_Text icon, title, valueText;
    private float level;
    private bool hover;
    private float trackX, trackW, placedH = H;

    private int styledGen = -1, drawnGen = -1;
    private bool styledHover;
    private float drawnTrackX = -1f, drawnTrackW = -1f;

    public RadioVolumeSlider(RectTransform parent, string titleText, Action<float> onNormalized)
    {
        Rect = AvLay.Child(parent, "VolumeSlider");
        icon = AvIcons.Make(Rect, AvIcon.Volume, IconSize, Color.white);
        title = AvText.Make(Rect, "Label", AvTextRole.Micro, titleText, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false);

        hitFrame = AvLay.Framed(Rect, "Hit", default, Color.clear, Color.clear, 0f);
        hitFrame.raycastTarget = true;

        tickMarks = AvVector.Create(Rect, "DbTicks", 24);

        trackBack = AvLay.Framed(Rect, "TrackBack", default, Color.clear, Color.clear, 0f);
        trackBack.Radius = 0f;

        trackFill = AvLay.Framed(Rect, "TrackFill", default, Color.clear, Color.clear, 0f);
        trackFill.Radius = 0f;

        thumbHalo = AvLay.Framed(Rect, "ThumbHalo", default, Color.clear, Color.clear, 0f);
        thumbHalo.Radius = 0f;

        thumb = AvLay.Framed(Rect, "Thumb", default, Color.clear, Color.clear, 0f);
        thumb.Radius = 0f;

        valueText = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(valueText, false);

        SliderHandler drag = hitFrame.gameObject.AddComponent<SliderHandler>();
        drag.Init(trackBack.rectTransform, onNormalized, h => { hover = h; Restyle(); });
        Restyle();
    }


    public void Set(float value01)
    {
        float clamped = Mathf.Clamp01(value01);
        AvText.Set(valueText, AvNum.Percent(clamped));
        if (!Mathf.Approximately(level, clamped))
        {
            level = clamped;
            PlaceThumb();
        }
    }

    public override float Measure(float width) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        placedH = s.H;
        float lw = Mathf.Min(LabelW, s.W * 0.36f);
        trackX = lw + 10f;
        trackW = Mathf.Max(40f, s.W - trackX - ValueW - 10f);
        AvLay.Place(icon.rectTransform, 0f, (s.H - IconSize) * 0.5f, IconSize, IconSize);
        AvLay.Place(title.rectTransform, 23f, 0f, Mathf.Max(20f, lw - 23f), s.H);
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
        if (drawnGen == gen && Mathf.Approximately(drawnTrackX, trackX) && Mathf.Approximately(drawnTrackW, trackW))
            return;
        drawnGen = gen;
        drawnTrackX = trackX;
        drawnTrackW = trackW;

        AvQuadBuffer b = tickMarks.Buffer;
        b.Clear();
        float trackBottom = placedH * 0.5f + 2f - TrackH * 0.5f;
        float yTop = trackBottom - 2f;
        Rgba majorCol = AvInk.Dim.WithAlpha(0.60f).ToRgba();
        Rgba minorCol = AvInk.Hairline.WithAlpha(0.75f).ToRgba();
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
        if (gen == styledGen && hover == styledHover) return;
        styledGen = gen;
        styledHover = hover;

        Color s1 = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
        Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Frame);
        Color cy = AvInk.Select;
        icon.color = hover ? cy : AvInk.Muted;
        title.color = AvInk.Muted;
        valueText.color = AvInk.Ink;
        trackBack.Paint(s4.WithAlpha(1f), Color.clear);
        trackFill.Paint(cy, Color.clear);
        thumbHalo.Paint(s1.WithAlpha(1f), Color.clear);
        thumb.Paint(hover ? cy : AvInk.Ink, Color.clear);
        DrawTicks();
    }

    private sealed class SliderHandler : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerEnterHandler, IPointerExitHandler
    {
        private RectTransform track;
        private Action<float> onValue;
        private Action<bool> onHover;

        public void Init(RectTransform trackRect, Action<float> cb, Action<bool> hoverCb)
        {
            track = trackRect;
            onValue = cb;
            onHover = hoverCb;
        }

        public void OnPointerEnter(PointerEventData e) => onHover?.Invoke(true);
        public void OnPointerExit(PointerEventData e) => onHover?.Invoke(false);
        public void OnPointerDown(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) Push(e); }
        public void OnDrag(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) Push(e); }

        private void Push(PointerEventData e)
        {
            if (track == null || onValue == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(track, e.position, e.pressEventCamera, out Vector2 local)) return;
            Rect r = track.rect;
            onValue(r.width > 0f ? Mathf.Clamp01((local.x - r.xMin) / r.width) : 0f);
        }
    }
}

/// <summary>
/// One clickable line in the station list of the Radio page's Broadcast tab: code badge, name and frequency, highlighted
/// while that station is tuned.
/// </summary>
internal sealed class RadioStationRow : AvPart
{
    private const float RowH = 44f, Pad = 12f, BadgeSize = 28f, FreqW = 68f, BarW = 3f, KindIconSize = 16f;
    private readonly AvFrame back, badgeFrame;
    private readonly Image bar, divider;
    private readonly TMP_Text badgeText, stationName, kindIcon, freqText;
    private bool tuned, hover, hasDivider = true;
    private Color tint = AvTheme.Friendly;
    private int styledGen = -1;
    private bool styledTuned, styledHover;

    public RadioStationRow(RectTransform parent, Action onClick)
    {
        Rect = AvLay.Child(parent, "StationRow");
        back = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
        AvLay.Fill(back.rectTransform);
        bar = AvLay.Solid(Rect, "PickedBar", Color.clear);

        badgeFrame = AvLay.Framed(Rect, "Badge", default, Color.clear, Color.clear, 0f);
        badgeFrame.Radius = 0f;
        badgeText = AvText.Make(badgeFrame.rectTransform, "Code", AvTextRole.Micro, "", TextAlignmentOptions.Center);
        AvText.Fit(badgeText, false);

        stationName = AvText.Make(Rect, "Name", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(stationName, false);
        kindIcon = AvIcons.Make(Rect, AvIcon.Radio, KindIconSize, Color.white);
        freqText = AvText.Make(Rect, "Freq", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(freqText, false);

        divider = AvLay.Solid(Rect, "Divider", Color.clear);

        AvHit hit = AvHit.On(back);
        hit.Hover = h => { hover = h; Restyle(); };
        hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onClick?.Invoke(); };
        Restyle();
    }


    public void Set(Color stationColor, string code, string name, string sub, string freq, bool isTuned, bool showDivider)
    {
        AvBind.Text(badgeText, code);
        AvBind.Text(stationName, name);
        AvTip.Set(Rect, sub);
        AvBind.Text(freqText, freq);
        if (tint != stationColor || tuned != isTuned || hasDivider != showDivider)
        {
            tint = stationColor;
            tuned = isTuned;
            hasDivider = showDivider;
            styledGen = -1;
            Restyle();
        }
        else
        {
            divider.enabled = showDivider;
        }
    }

    public override float Measure(float width) => RowH;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(bar.rectTransform, 0f, 0f, BarW, s.H);
        AvLay.Place(badgeFrame.rectTransform, Pad, (s.H - BadgeSize) * 0.5f, BadgeSize, BadgeSize);
        AvLay.Fill(badgeText.rectTransform);
        float tx = Pad + BadgeSize + 12f;
        float iconX = s.W - Pad - FreqW - KindIconSize - 6f;
        float tw = Mathf.Max(40f, iconX - tx - 6f);
        AvLay.Place(stationName.rectTransform, tx, 0f, tw, s.H);
        AvLay.Place(kindIcon.rectTransform, iconX, (s.H - KindIconSize) * 0.5f, KindIconSize, KindIconSize);
        AvLay.Place(freqText.rectTransform, s.W - Pad - FreqW, 0f, FreqW, s.H);
        AvLay.Place(divider.rectTransform, 0f, s.H - 1f, s.W, 1f);
    }

    public override void Restyle()
    {
        int gen = AvStyleHost.FuiGeneration;
        if (gen == styledGen && tuned == styledTuned && hover == styledHover)
        {
            divider.enabled = hasDivider;
            return;
        }
        styledGen = gen;
        styledTuned = tuned;
        styledHover = hover;

        Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
        Color picked = AvStyleHost.FuiColor("picked", AvTheme.Picked);

        back.Paint(tuned || hover ? s3 : s2, Color.clear);
        bar.color = tuned ? picked : Color.clear;

        Color badgeBg = Color.Lerp(ground, tint, 0.25f).WithAlpha(1f);
        badgeFrame.Paint(badgeBg, Color.clear);
        badgeText.color = AvTheme.Unity(AvThemes.Lift(tint.ToRgba(), badgeBg.ToRgba()));

        AvIcons.Set(kindIcon, tuned ? AvIcon.Broadcast : AvIcon.Radio, KindIconSize);
        kindIcon.color = tuned ? picked : AvInk.Muted;
        stationName.color = tuned ? picked : AvInk.Ink;
        freqText.color = tuned ? AvInk.Select : AvInk.Ink;
        divider.color = AvInk.Hairline;
        divider.enabled = hasDivider;
    }
}

/// <summary>
/// The notice on the Radio page's Music tab when no local music is found, asking for MP3, OGG or WAV files and a rescan, or
/// when the chosen folder has no tracks.
/// </summary>
internal sealed class RadioEmptyCard : AvPart
{
    private const float PadX = 12f, PadY = 10f, IconSize = 18f, TextGap = 10f;
    private readonly AvFrame frame;
    private readonly TMP_Text icon, title, body;
    private string shownTitle, shownBody;
    private int styledGen = -1;

    public RadioEmptyCard(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "MusicEmptyCard");
        frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
        frame.Radius = 0f;
        AvLay.Fill(frame.rectTransform);
        icon = AvIcons.Make(Rect, AvIcon.Music, IconSize, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, string.Empty, TextAlignmentOptions.TopLeft, true);
        body = AvText.Make(Rect, "Body", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.TopLeft, true);
        Rect.gameObject.SetActive(false);
        Restyle();
    }

    public void Set(string titleText, string bodyText)
    {
        string nextTitle = titleText ?? string.Empty;
        string nextBody = bodyText ?? string.Empty;
        if (string.Equals(shownTitle, nextTitle, StringComparison.Ordinal) &&
            string.Equals(shownBody, nextBody, StringComparison.Ordinal))
            return;
        shownTitle = nextTitle;
        shownBody = nextBody;
        AvBind.Text(title, nextTitle);
        AvBind.Text(body, nextBody);
        Changed();
    }

    private static float TextWidth(float width) => Mathf.Max(60f, width - (PadX + IconSize + TextGap) - PadX);

    public override float Measure(float width)
    {
        if (!Rect.gameObject.activeSelf) return 0f;
        float tw = TextWidth(width);
        float th = AvText.Height(title, tw) + (body.text.Length > 0 ? 3f + AvText.Height(body, tw) : 0f);
        return Mathf.Max(50f, PadY + th + PadY);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float tx = PadX + IconSize + TextGap;
        float tw = TextWidth(s.W);
        float th = AvText.Height(title, tw);
        float bh = body.text.Length > 0 ? AvText.Height(body, tw) : 0f;
        float total = th + (bh > 0f ? 3f + bh : 0f);
        float top = Mathf.Max(PadY, (s.H - total) * 0.5f);
        AvLay.Place(icon.rectTransform, PadX, (s.H - IconSize) * 0.5f, IconSize, IconSize);
        AvLay.Place(title.rectTransform, tx, top, tw, th);
        if (bh > 0f) AvLay.Place(body.rectTransform, tx, top + th + 3f, tw, bh);
    }

    public override void Restyle()
    {
        int gen = AvStyleHost.FuiGeneration;
        if (gen == styledGen) return;
        styledGen = gen;
        Color info = AvInk.State(AvState.Info);
        frame.Paint(AvInk.Surface, Color.clear);
        frame.SetLeftBar(2f, info);
        icon.color = info;
        title.color = AvInk.Ink;
        body.color = AvInk.Dim;
    }
}
