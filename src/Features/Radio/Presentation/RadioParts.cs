using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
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

        text = RadioHudCopy.Text(deck ? "MUSIC" : manager.CurrentChannelName);
        detail = deck
            ? RadioHudCopy.Detail(manager.DeckCurrentTitle, manager.DeckPaused)
            : RadioHudCopy.Detail(manager.CurrentTrackTitle, manager.IsPaused);
        bar = RadioHudCopy.Bar(deck ? manager.DeckProgress : manager.Progress);
        return true;
    }

    protected override void Write(HudLineHandle line) => line.Set(HudTone.Info, text, detail, bar);
}

internal static class RadioStationIconCache
{
    internal const string EmbeddedPrefix = "embedded:";
    private const int MaximumFileBytes = 256 * 1024;
    private const int MaximumDimension = 256;

    private sealed class Entry
    {
        public Texture2D Texture;
        public Sprite Sprite;
        public bool Owned;
    }

    private static readonly Dictionary<string, Entry> Entries =
        new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

    public static Sprite Get(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        bool embedded = path.StartsWith(EmbeddedPrefix, StringComparison.Ordinal);
        if (!embedded && !string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            return null;

        if (Entries.TryGetValue(path, out Entry cached)) return cached?.Sprite;

        Entry entry = Load(path, embedded);
        Entries[path] = entry;
        return entry?.Sprite;
    }

    public static void Clear()
    {
        foreach (Entry entry in Entries.Values)
        {
            if (entry == null || !entry.Owned) continue;
            if (entry.Sprite != null) UnityEngine.Object.Destroy(entry.Sprite);
            if (entry.Texture != null) UnityEngine.Object.Destroy(entry.Texture);
        }
        Entries.Clear();
    }

    private static Entry Load(string path, bool embedded)
    {
        try
        {
            if (embedded)
            {
                Sprite sprite = AssetStore.Sprite(path.Substring(EmbeddedPrefix.Length), 100f, MaximumFileBytes);
                return sprite != null ? new Entry { Sprite = sprite, Owned = false } : null;
            }

            if (!File.Exists(path)) return null;
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaximumFileBytes) return null;
            byte[] data = File.ReadAllBytes(path);
            return data != null && AssetStore.TryDecodeSprite(data, MaximumDimension, "BoscaliRadio.Icon",
                out Texture2D texture, out Sprite loaded)
                ? new Entry { Texture = texture, Sprite = loaded, Owned = true }
                : null;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("RadioParts.IconLoad:" + path, ex);
            return null;
        }
    }
}

internal static class RadioMonogram
{
    public static string FromName(string name, string explicitCode = null)
    {
        if (!string.IsNullOrEmpty(explicitCode) && explicitCode != "--")
            return explicitCode.Length <= 3 ? explicitCode : explicitCode.Substring(0, 3);
        if (string.IsNullOrWhiteSpace(name)) return "RAD";
        string[] parts = name.Split(new[] { ' ', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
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
    private readonly float flexWeight, fixedTotal, totalGaps;

    public AvControl this[int index] => entries[index].Control;

    public RadioStripPart(RectTransform parent, params RadioStripItem[] items)
    {
        Rect = AvLay.Child(parent, "Strip");
        entries = new Entry[items.Length];
        float weightSum = 0f, fixedSum = 0f, gapSum = 0f;
        for (int i = 0; i < items.Length; i++)
        {
            float fw = Mathf.Max(0f, items[i].FixedWidth);
            float w = fw > 0f ? 0f : Mathf.Max(0.1f, items[i].Weight);
            bool g = items[i].NewGroup;
            entries[i] = new Entry(AvControl.Make(Rect, items[i].Spec), w, g, fw);
            if (fw > 0f) fixedSum += fw;
            else weightSum += w;
            if (i > 0) gapSum += g ? GroupGap : InGap;
        }
        flexWeight = Mathf.Max(0.1f, weightSum);
        fixedTotal = fixedSum;
        totalGaps = gapSum;
    }

    public override float Measure(float width) => 32f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float unit = Mathf.Max(0f, s.W - totalGaps - fixedTotal) / flexWeight;
        float x = 0f;
        for (int i = 0; i < entries.Length; i++)
        {
            if (i > 0) x += entries[i].NewGroup ? GroupGap : InGap;
            float w = entries[i].FixedWidth > 0f ? entries[i].FixedWidth : unit * entries[i].Weight;
            AvBind.Place(entries[i].Control.Rect, x, 0f, w, s.H);
            x += w;
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < entries.Length; i++) entries[i].Control.Restyle();
    }
}

internal sealed class RadioOnAirPart : AvPart
{
    private const float H = 98f, Badge = 52f, Pad = 12f, FreqW = 72f, SignalW = 24f;
    private readonly AvFrame back, badgeFrame;
    private readonly AvVector scaleVector;
    private readonly Image hit;
    private readonly TMP_Text badgeCode, eyebrow, station, subtitle, freq, band, sigLabel, scaleMin, scaleMax;
    private Color tint = AvTheme.Friendly;
    private float dialNorm = 0.05f, placedW, placedH, drawnNorm = -1f;
    private int signalBars = 4, styledGen = -1, styledFxRev = -1, drawnGen = -1, drawnBars = -1;
    private bool blackout, isLive, isMw, drawnBlackout, drawnLive, drawnMw;

    public RadioOnAirPart(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "OnAir");
        back = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
        back.Radius = 0f;
        AvLay.Fill(back.rectTransform);
        scaleVector = AvVector.Create(Rect, "ScaleVector", 160);
        hit = AvLay.Solid(Rect, "Hit", Color.clear);
        hit.raycastTarget = true;

        badgeFrame = AvLay.Framed(Rect, "Badge", default, Color.clear, Color.clear, 0f);
        badgeFrame.Radius = 0f;
        badgeCode = AvText.Make(badgeFrame.rectTransform, "Code", AvTextRole.Title, "", TextAlignmentOptions.Center);
        AvText.Fit(badgeCode, false);

        eyebrow = AvText.Make(Rect, "Eyebrow", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(eyebrow, false);
        station = AvText.Make(Rect, "Station", AvTextRole.Title, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(station, false);
        subtitle = AvText.Make(Rect, "Subtitle", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(subtitle, false);

        freq = AvText.Make(Rect, "Freq", AvTextRole.Display, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(freq, false);
        band = AvText.Make(Rect, "Band", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(band, false);
        sigLabel = AvText.Make(Rect, "SigLabel", AvTextRole.Micro, "SIG", TextAlignmentOptions.Center);
        AvText.Fit(sigLabel, false);

        scaleMin = AvText.Make(Rect, "ScaleMin", AvTextRole.Micro, "87.5", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(scaleMin, false);
        scaleMax = AvText.Make(Rect, "ScaleMax", AvTextRole.Micro, "108.0 MHz", TextAlignmentOptions.MidlineRight);
        AvText.Fit(scaleMax, false);
        Restyle();
    }

    public string Help { set => AvHelpTip.Attach(hit.gameObject, value); }

    public override float Measure(float width) => H;

    public void Set(Color stationColor, string code, string stateEyebrow, string stationName, string subLine,
        string freqText, string bandText, float normalizedDial = 0.5f, int bars = 4, bool isBlackout = false, bool onAir = false, bool mwBand = false)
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
            blackout != isBlackout || isLive != onAir || isMw != mwBand;
        if (vectorChanged)
        {
            dialNorm = nextNorm;
            signalBars = nextBars;
            blackout = isBlackout;
            isLive = onAir;
            isMw = mwBand;
            AvText.Set(scaleMin, mwBand ? "530" : "87.5");
            AvText.Set(scaleMax, mwBand ? "1700 kHz" : "108.0 MHz");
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
        AvBind.Place(hit.rectTransform, 0f, 0f, s.W, H);
        AvBind.Place(badgeFrame.rectTransform, Pad, 10f, Badge, Badge);
        AvLay.Fill(badgeCode.rectTransform);

        float sx = s.W - Pad - SignalW;
        float fx = sx - 8f - FreqW;
        float mx = Pad + Badge + 12f;
        float mw = Mathf.Max(40f, fx - mx - 8f);
        AvBind.Place(eyebrow.rectTransform, mx, 10f, mw, 14f);
        AvBind.Place(station.rectTransform, mx, 25f, mw, 22f);
        AvBind.Place(subtitle.rectTransform, mx, 48f, mw, 16f);

        AvBind.Place(freq.rectTransform, fx, 12f, FreqW, 26f);
        AvBind.Place(band.rectTransform, fx, 40f, FreqW, 16f);
        AvBind.Place(sigLabel.rectTransform, sx, 40f, SignalW, 16f);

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
        int fxRev = AvFxDriver.Revision;
        if (gen == styledGen && fxRev == styledFxRev) return;
        styledGen = gen;
        styledFxRev = fxRev;

        Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        back.Paint(s2, Color.clear);
        back.SetBracket(4f, AvInk.Frame.WithAlpha(0.38f));
        Color scopeTint = Color.Lerp(AvStyleHost.FuiColor("select", AvTheme.RailInfo), new Color(0.72f, 0.88f, 0.96f, 1f), 0.45f).WithAlpha(0.14f);
        AvTextures.AttachBacking(Rect, "PhosphorScope", AvTextures.PhosphorScope, scopeTint);
        back.rectTransform.SetAsFirstSibling();
        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
        badgeFrame.Paint(Color.Lerp(ground, tint, 0.24f).WithAlpha(1f), Color.clear);
        Color badgeInk = AvTheme.Unity(AvThemes.Lift(tint.ToRgba(), Color.Lerp(ground, tint, 0.24f).ToRgba()));
        AvBind.Color(badgeCode, badgeInk);
        AvBind.Color(eyebrow, AvInk.Muted);
        AvBind.Color(station, AvInk.Ink);
        AvBind.Color(subtitle, AvInk.Dim);
        AvBind.Color(freq, AvInk.Ink);
        AvBind.Color(band, AvInk.Dim);
        AvBind.Color(sigLabel, AvInk.Muted);
        AvBind.Color(scaleMin, AvInk.Muted);
        AvBind.Color(scaleMax, AvInk.Muted);
        RedrawScale(force: true);
    }

    private void RedrawScale(bool force = false)
    {
        if (scaleVector == null || placedW <= 0f || placedH <= 0f) return;
        int gen = AvStyleHost.FuiGeneration;
        if (!force && drawnGen == gen && Mathf.Approximately(drawnNorm, dialNorm) &&
            drawnBars == signalBars && drawnBlackout == blackout && drawnLive == isLive && drawnMw == isMw)
            return;
        drawnGen = gen;
        drawnNorm = dialNorm;
        drawnBars = signalBars;
        drawnBlackout = blackout;
        drawnLive = isLive;
        drawnMw = isMw;

        AvQuadBuffer b = scaleVector.Buffer;
        b.Clear();

        // Graduated RF MHz/kHz frequency scale ruler + needle marker along bottom strip
        float x0 = Pad;
        float x1 = Mathf.Max(x0 + 40f, placedW - Pad);
        float baseY = 20f;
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
            float th = major ? 7.5f : mid ? 5f : 3f;
            AvStrokes.Line(b, tx, baseY, tx, baseY + th, major ? 1.3f : 0.9f, major ? tickCol : trackCol);
        }

        float nx = Mathf.Lerp(x0 + 2f, x1 - 2f, dialNorm);
        AvStrokes.Line(b, Mathf.Max(x0, nx - 10f), baseY, Mathf.Min(x1, nx + 10f), baseY, 1.8f, needleCol);
        AvStrokes.Line(b, nx, baseY - 2f, nx, baseY + 10f, 1.8f, needleCol);
        AvStrokes.Diamond(b, nx, baseY + 11.5f, 2.5f, 1.2f, needleCol);

        // Multi-bar RF signal strength meter beside 88.5 MHz
        float sigX = placedW - Pad - SignalW;
        float sigBottomY = placedH - 38f;
        Rgba barOff = AvInk.Hairline.WithAlpha(0.45f).ToRgba();
        Rgba barOn = (blackout ? AvInk.State(AvState.Danger) : isLive ? AvInk.State(AvState.Ready) : AvInk.Select).ToRgba();
        for (int i = 0; i < 5; i++)
        {
            float bx = sigX + i * 5f;
            float bh = 5f + i * 4f;
            bool lit = !blackout && i < signalBars;
            AvStrokes.Fill(b, bx, sigBottomY, 3f, bh, lit ? barOn : barOff);
        }

        scaleVector.Commit();
    }
}

internal sealed class RadioVolumeSlider : AvPart
{
    private const float H = 38f, IconSize = 13f, LabelW = 134f, ValueW = 42f, TrackH = 4f, ThumbW = 6f, ThumbH = 16f, HaloPad = 3f;
    private readonly AvFrame trackBack, trackFill, thumbHalo, thumb, hitFrame;
    private readonly AvVector tickMarks;
    private readonly TMP_Text icon, title, valueText;
    private float level;
    private bool hover;
    private float trackX, trackW, placedH = H;
    private AvHelpTip helpTip;
    private string lastHelp;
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
        AvLay.Place(title.rectTransform, 18f, 0f, Mathf.Max(20f, lw - 18f), s.H);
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

internal sealed class RadioStationRow : AvPart
{
    private const float RowH = 46f, Pad = 12f, BadgeSize = 30f, FreqW = 54f, BarW = 3f, KindIconSize = 14f;
    private readonly AvFrame back, badgeFrame;
    private readonly Image bar, divider;
    private readonly TMP_Text badgeText, stationName, tagline, kindIcon, freqText;
    private bool tuned, hover, hasDivider = true;
    private Color tint = AvTheme.Friendly;
    private AvHelpTip helpTip;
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
        tagline = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(tagline, false);
        kindIcon = AvIcons.Make(Rect, AvIcon.Radio, KindIconSize, Color.white);
        freqText = AvText.Make(Rect, "Freq", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(freqText, false);

        divider = AvLay.Solid(Rect, "Divider", Color.clear);

        AvHit hit = AvHit.On(back);
        hit.Hover = h => { hover = h; Restyle(); };
        hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onClick?.Invoke(); };
        Restyle();
    }

    public string Help
    {
        set
        {
            if (helpTip == null) helpTip = AvHelpTip.Attach(back.gameObject, value, stationName);
            else helpTip.Text = value;
        }
    }

    public void Set(Color stationColor, string code, string name, string sub, string freq, bool isTuned, bool showDivider)
    {
        AvBind.Text(badgeText, code);
        AvBind.Text(stationName, name);
        AvBind.Text(tagline, sub);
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
        AvLay.Place(stationName.rectTransform, tx, 7f, tw, 18f);
        AvLay.Place(tagline.rectTransform, tx, 25f, tw, 15f);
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
        tagline.color = AvInk.Dim;
        freqText.color = AvInk.Dim;
        divider.color = AvInk.Hairline;
        divider.enabled = hasDivider;
    }
}

internal sealed class RadioStatRow : AvPart
{
    private const float PadX = 12f, PadY = 8f, IconSize = 16f;

    private sealed class StatCell
    {
        public RectTransform Rect;
        public AvFrame Frame;
        public TMP_Text Icon, Key, Value, Unit;
        public AvGaugeGraphic Gauge;
        public AvHelpTip Tip;
        public AvState State = AvState.Ready;
    }

    private readonly StatCell[] cells;
    private AvSlot lastSlot;
    private bool placed;
    public float CellHeight = 62f;

    public RadioStatRow(RectTransform parent, params (string Key, AvIcon Icon)[] specs)
    {
        Rect = AvLay.Child(parent, "RadioStatRow");
        int n = specs != null ? specs.Length : 0;
        cells = new StatCell[n];
        for (int i = 0; i < n; i++)
        {
            var c = new StatCell { Rect = AvLay.Child(Rect, "Stat " + (specs[i].Key ?? "")) };
            c.Frame = AvFrame.Add(c.Rect, "Frame", default);
            c.Frame.Radius = 0f; c.Frame.Stroke = 0f; c.Frame.Bracket = 3.5f;
            AvLay.Fill(c.Frame.rectTransform);
            c.Icon = AvIcons.Make(c.Rect, specs[i].Icon, IconSize, Color.white);
            c.Key = AvText.Make(c.Rect, "Key", AvTextRole.Label, specs[i].Key ?? "");
            c.Value = AvText.Make(c.Rect, "Value", AvTextRole.Display, "");
            c.Unit = AvText.Make(c.Rect, "Unit", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(c.Key, false);
            AvText.Fit(c.Value, false);
            AvText.Fit(c.Unit, false);

            var go = new GameObject("Gauge", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(c.Rect, false);
            c.Gauge = go.AddComponent<AvGaugeGraphic>();
            c.Gauge.Shape = AvGaugeShape.Segments;
            c.Gauge.Segments = 12;
            c.Gauge.SegmentGap = 1.5f;
            c.Gauge.raycastTarget = false;
            c.Gauge.gameObject.SetActive(false);

            cells[i] = c;
        }
        Restyle();
    }

    public static RadioStatRow AddTo(AvFlow flow, params (string Key, AvIcon Icon)[] specs) =>
        flow.Add(new RadioStatRow(flow.Content, specs));

    public void Set(int index, string value, string unit = null, AvState state = AvState.Ready, float fill01 = -1f)
    {
        if (index < 0 || index >= cells.Length) return;
        StatCell c = cells[index];
        bool hadUnit = c.Unit.text.Length > 0;
        bool hadGauge = c.Gauge.gameObject.activeSelf;
        bool changed = AvText.Set(c.Value, value);
        changed |= AvText.Set(c.Unit, unit);
        bool showGauge = fill01 >= 0f && !float.IsNaN(fill01);
        AvBind.Active(c.Gauge, showGauge);
        if (showGauge) c.Gauge.Value = fill01;
        if ((changed || hadUnit != (c.Unit.text.Length > 0) || hadGauge != showGauge) && placed) PlaceCell(index, lastSlot);
        if (c.State != state)
        {
            c.State = state;
            RestyleCell(c);
        }
    }

    public void SetHelp(int index, string help)
    {
        if (index < 0 || index >= cells.Length) return;
        StatCell c = cells[index];
        c.Frame.raycastTarget = !string.IsNullOrEmpty(help);
        if (c.Tip == null) c.Tip = AvHelpTip.Attach(c.Frame.gameObject, help, c.Key);
        else c.Tip.Text = help;
    }

    public override float Measure(float width) => cells.Length == 0 ? 0f : CellHeight;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s;
        placed = true;
        for (int i = 0; i < cells.Length; i++) PlaceCell(i, s);
    }

    private void PlaceCell(int i, AvSlot s)
    {
        float w = AvFlowMath.ColumnWidth(s.W, cells.Length, 8f);
        StatCell c = cells[i];
        AvLay.Place(c.Rect, i * (w + 8f), 0f, w, s.H);
        float innerW = Mathf.Max(0f, w - 2f * PadX);
        AvLay.Place(c.Key.rectTransform, PadX, PadY, Mathf.Max(0f, innerW - IconSize - 4f), 14f);
        AvLay.Place(c.Icon.rectTransform, w - PadX - IconSize, PadY - 1f, IconSize, IconSize);
        bool hasUnit = c.Unit.text.Length > 0;
        bool hasGauge = c.Gauge.gameObject.activeSelf;
        if (hasGauge)
        {
            float unitW = hasUnit ? Mathf.Min(innerW * 0.45f, AvText.Width(c.Unit) + 4f) : 0f;
            AvLay.Place(c.Value.rectTransform, PadX, PadY + 13f, Mathf.Max(0f, innerW - unitW - (hasUnit ? 6f : 0f)), 26f);
            c.Unit.alignment = TextAlignmentOptions.MidlineRight;
            c.Unit.gameObject.SetActive(hasUnit);
            if (hasUnit) AvLay.Place(c.Unit.rectTransform, PadX + innerW - unitW, PadY + 21f, unitW, 16f);
            AvLay.Place((RectTransform)c.Gauge.transform, PadX, s.H - 10f, innerW, 4f);
        }
        else
        {
            AvLay.Place(c.Value.rectTransform, PadX, PadY + 13f, Mathf.Max(0f, innerW - IconSize - 4f), 26f);
            c.Unit.alignment = TextAlignmentOptions.MidlineLeft;
            c.Unit.gameObject.SetActive(hasUnit);
            if (hasUnit) AvLay.Place(c.Unit.rectTransform, PadX, s.H - 22f, innerW, 16f);
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < cells.Length; i++) RestyleCell(cells[i]);
    }

    private static void RestyleCell(StatCell c)
    {
        AvStyle m = AvStyleHost.FuiStyle("metric");
        Color edge = m.Border.HasValue ? AvStyleHost.Resolve(m.Border, Color.clear) : Color.clear;
        Color hair = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        c.Frame.Stroke = edge.a > 0f ? 1f : 0f;
        c.Frame.SetTopSpecular(Color.white.WithAlpha(0.055f));
        c.Frame.SetBracket(3.5f, hair.WithAlpha(0.55f));
        c.Frame.Paint(AvStyleHost.Resolve(m.Background, AvTheme.Surface), edge);

        c.Key.color = AvStyleHost.FuiInk("metric-key", AvTheme.Disabled);
        c.Value.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? AvInk.State(c.State)
            : AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary);
        c.Unit.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? AvStyleHost.FuiInk("chip", c.State, AvTheme.Warning)
            : AvStyleHost.FuiInk("metric-unit", AvTheme.Dim);
        c.Icon.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? AvInk.State(c.State).WithAlpha(0.65f)
            : c.State == AvState.Inert
                ? AvStyleHost.FuiInk("ink-dim", AvTheme.Dim).WithAlpha(0.35f)
                : select.WithAlpha(0.50f);
        c.Gauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        c.Gauge.FillColor = c.Gauge.FillEnd = AvStyleHost.FuiFill("metric-fill", c.State, AvTheme.Accent);
        c.Gauge.SetVerticesDirty();
    }
}
