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

internal readonly struct RadioStripItem
{
    public readonly AvControl.Spec Spec;
    public readonly float Weight;
    public readonly bool NewGroup;

    public RadioStripItem(string label, Action click, AvButtonStyle style, AvIcon icon, float weight = 1f, bool newGroup = false)
    {
        Spec = new AvControl.Spec(label, click, style, icon);
        Weight = weight;
        NewGroup = newGroup;
    }
}

internal sealed class RadioStripPart : AvPart
{
    private const float InGap = 3f, GroupGap = 9f;

    private readonly struct Entry
    {
        public readonly AvControl Control;
        public readonly float Weight;
        public readonly bool NewGroup;

        public Entry(AvControl control, float weight, bool newGroup)
        {
            Control = control;
            Weight = weight;
            NewGroup = newGroup;
        }
    }

    private readonly Entry[] entries;
    private readonly float totalWeight;
    private readonly float totalGaps;

    public AvControl this[int index] => entries[index].Control;

    public RadioStripPart(RectTransform parent, params RadioStripItem[] items)
    {
        Rect = AvLay.Child(parent, "Strip");
        entries = new Entry[items.Length];
        float weightSum = 0f, gapSum = 0f;
        for (int i = 0; i < items.Length; i++)
        {
            float w = Mathf.Max(0.1f, items[i].Weight);
            bool g = items[i].NewGroup;
            entries[i] = new Entry(AvControl.Make(Rect, items[i].Spec), w, g);
            weightSum += w;
            if (i > 0) gapSum += g ? GroupGap : InGap;
        }
        totalWeight = Mathf.Max(0.1f, weightSum);
        totalGaps = gapSum;
    }

    public override float Measure(float width) => AvGridTokens.Row + 2f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float unit = Mathf.Max(0f, s.W - totalGaps) / totalWeight;
        float x = 0f;
        for (int i = 0; i < entries.Length; i++)
        {
            if (i > 0) x += entries[i].NewGroup ? GroupGap : InGap;
            float w = unit * entries[i].Weight;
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
    private const float H = 152f, Crest = 82f, Pad = 10f, ClockW = 92f;
    private readonly AvFrame back, crestBack, slabBack;
    private readonly Image crestIcon, rule, barBack, barFill, hit;
    private readonly TMP_Text crestCode, freqReadout, freqUnit, station, slab, show, label, title, clock, next, nextIn;
    private Color tint = AvTheme.Friendly;
    private float placedW = -1f, progress;
    private bool slabLive, compact;

    private float CardHeight => compact ? 104f : H;
    public void SetCompact(bool value) { if (compact == value) return; compact = value; Changed(); }

    public RadioOnAirPart(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "OnAir");
        back = AvFrame.Add(Rect, "Back", AvChamfer.Diagonal(6f));
        back.Stroke = 1f;
        back.Bracket = 6f;
        hit = AvLay.Solid(Rect, "Hit", Color.clear);
        hit.raycastTarget = true;
        crestBack = AvFrame.Add(Rect, "CrestBack", AvChamfer.Diagonal(4f));
        crestBack.Stroke = 1f;
        crestIcon = AvLay.Solid(Rect, "CrestIcon", Color.white);
        crestIcon.preserveAspect = true;
        crestIcon.enabled = false;
        crestCode = AvText.Make(Rect, "CrestCode", AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
        freqReadout = AvText.Make(Rect, "Freq", AvTextRole.Display, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(freqReadout, false);
        freqUnit = AvText.Make(Rect, "FreqUnit", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
        station = AvText.Make(Rect, "Station", AvTextRole.Head, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(station, false);
        slabBack = AvFrame.Add(Rect, "SlabBack", AvChamfer.Diagonal(3f));
        slabBack.Stroke = 1f;
        slab = AvText.Make(Rect, "Slab", AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
        AvText.Fit(slab, false);
        show = AvText.Make(Rect, "Show", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(show, false);
        rule = AvLay.Solid(Rect, "Rule", Color.clear);
        label = AvText.Make(Rect, "Label", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
        title = AvText.Make(Rect, "Title", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false);
        barBack = AvLay.Solid(Rect, "BarBack", Color.clear);
        barFill = AvLay.Solid(Rect, "BarFill", Color.clear);
        clock = AvText.Make(Rect, "Clock", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
        next = AvText.Make(Rect, "Next", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(next, false);
        nextIn = AvText.Make(Rect, "NextIn", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
        Restyle();
    }

    public string Help { set => AvHelpTip.Attach(hit.gameObject, value); }

    public override float Measure(float width) => CardHeight;

    public void Set(Color stationColor, Sprite crest, string code, string frequency, string unit, string stationName,
        string stateWord, bool live, string showLine, string labelText, string titleText, float progress01,
        string clockText, string nextText, string nextInText)
    {
        if (crestIcon.sprite != crest) { crestIcon.sprite = crest; crestIcon.enabled = crest != null; }
        AvBind.Text(crestCode, code);
        bool freqChanged = AvBind.Text(freqReadout, frequency);
        AvBind.Text(freqUnit, unit);
        AvBind.Text(station, stationName);
        bool slabChanged = AvBind.Text(slab, stateWord);
        AvBind.Text(show, showLine);
        AvBind.Text(label, labelText);
        AvBind.Text(title, titleText);
        AvBind.Text(clock, clockText);
        AvBind.Text(next, nextText);
        AvBind.Text(nextIn, nextInText);

        float nextProgress = Mathf.Clamp01(progress01);
        bool progressChanged = !Mathf.Approximately(progress, nextProgress);
        progress = nextProgress;
        if (tint != stationColor || slabLive != live) { tint = stationColor; slabLive = live; Restyle(); }
        if (placedW > 0f)
        {
            if (slabChanged || freqChanged) Arrange(placedW);
            else if (progressChanged) PlaceBarFill(placedW);
        }
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        placedW = s.W;
        AvBind.Place(back.rectTransform, 0f, 0f, s.W, CardHeight);
        AvBind.Place(hit.rectTransform, 0f, 0f, s.W, CardHeight);
        Arrange(s.W);
    }

    private void PlaceBarFill(float w)
    {
        float crest = compact ? 62f : Crest;
        float x = Pad * 2f + crest;
        float rw = Mathf.Max(40f, w - x - Pad);
        float barW = Mathf.Max(10f, rw - ClockW - 6f);
        AvBind.Place(barFill.rectTransform, x, Pad + 106f, barW * progress, 4f);
    }

    private void Arrange(float w)
    {
        float crest = compact ? 62f : Crest;
        bool showFull = !compact;
        if (barBack.enabled != showFull)
            barBack.enabled = barFill.enabled = clock.enabled = next.enabled = nextIn.enabled = showFull;
        AvBind.Place(crestBack.rectTransform, Pad, Pad, crest, crest);
        AvBind.Place(crestIcon.rectTransform, Pad + 16f, Pad + 6f, crest - 32f, crest - 32f);
        AvBind.Place(crestCode.rectTransform, Pad + 2f, Pad + crest - 22f, crest - 4f, 18f);

        float x = Pad * 2f + crest, rw = Mathf.Max(40f, w - x - Pad);
        float slabW = Mathf.Clamp(AvText.Width(slab) + 16f, 54f, rw * 0.34f);
        float freqW = Mathf.Clamp(AvText.Width(freqReadout) + 8f, 44f, Mathf.Max(44f, rw - slabW - 44f));
        AvBind.Place(freqReadout.rectTransform, x, Pad - 3f, freqW, 32f);
        AvBind.Place(freqUnit.rectTransform, x + freqW + 4f, Pad + 8f, 36f, 18f);
        AvBind.Place(slabBack.rectTransform, x + rw - slabW, Pad + 2f, slabW, 20f);
        AvBind.Place(slab.rectTransform, x + rw - slabW, Pad + 2f, slabW, 20f);

        AvBind.Place(station.rectTransform, x, Pad + 30f, rw, 19f);
        AvBind.Place(show.rectTransform, x, Pad + 49f, rw, 17f);
        AvBind.Place(rule.rectTransform, x, Pad + 68f, rw, 1f);
        AvBind.Place(label.rectTransform, x, Pad + 71f, rw, 17f);
        AvBind.Place(title.rectTransform, x, Pad + 87f, rw, 18f);
        float barW = Mathf.Max(10f, rw - ClockW - 6f);
        AvBind.Place(barBack.rectTransform, x, Pad + 106f, barW, 4f);
        AvBind.Place(barFill.rectTransform, x, Pad + 106f, barW * progress, 4f);
        AvBind.Place(clock.rectTransform, x + rw - ClockW, Pad + 100f, ClockW, 17f);

        if (showFull)
        {
            AvBind.Place(next.rectTransform, Pad, H - 24f, Mathf.Max(20f, w - 2f * Pad - 72f), 18f);
            AvBind.Place(nextIn.rectTransform, w - Pad - 72f, H - 24f, 72f, 18f);
        }
    }

    public override void Restyle()
    {
        Color dark = AvStyleHost.FuiFill("card", AvTheme.Surface);
        Color border = AvStyleHost.FuiBorder("card", AvTheme.Hairline);
        back.Paint(Color.Lerp(dark, tint, 0.08f), Color.Lerp(border, tint, 0.45f));
        back.BracketColor = tint.WithAlpha(0.75f);
        back.SetVerticesDirty();
        crestBack.Paint(Color.Lerp(dark, tint, 0.14f), tint);
        Color ink = AvStyleHost.FuiInk("readout", AvTheme.TextPrimary);
        Color dim = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        AvBind.Color(crestCode, ink);
        AvBind.Color(freqReadout, ink);
        AvBind.Color(freqUnit, dim);
        AvBind.Color(station, Color.Lerp(ink, tint, 0.35f));

        if (slabLive)
        {
            slabBack.Paint(tint, tint);
            AvBind.Color(slab, Color.black);
        }
        else
        {
            slabBack.Paint(AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground), AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
            AvBind.Color(slab, dim);
        }
        AvBind.Color(show, dim);
        AvBind.Color(rule, tint.WithAlpha(0.32f));
        AvBind.Color(label, dim);
        AvBind.Color(title, ink);
        AvBind.Color(barBack, AvStyleHost.FuiFill("gauge-track", AvTheme.Hairline));
        AvBind.Color(barFill, tint);
        AvBind.Color(clock, dim);
        AvBind.Color(next, dim);
        AvBind.Color(nextIn, dim);
    }
}

internal sealed class RadioSliderHit : MonoBehaviour, IPointerDownHandler, IDragHandler
{
    public RectTransform TrackRect;
    public Action<float> Changed;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        Pick(eventData);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        Pick(eventData);
    }

    private void Pick(PointerEventData eventData)
    {
        if (TrackRect == null || Changed == null) return;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(TrackRect, eventData.position, eventData.pressEventCamera, out Vector2 local))
            return;
        Rect r = TrackRect.rect;
        if (r.width <= 1f) return;
        float v = Mathf.Clamp01((local.x - r.xMin) / r.width);
        Changed(v);
    }
}

internal sealed class RadioSliderRow : AvPart
{
    private const float H = 30f, Pad = 8f, ValueW = 44f, Gap = 8f;
    private readonly AvFrame frame, trackFrame;
    private readonly Image fill, knob;
    private readonly AvControl button;
    private readonly TMP_Text valueText;
    private readonly RadioSliderHit sliderHit;
    private readonly float buttonWidth;
    private float level01;
    private bool active = true;
    private AvHelpTip trackTip;

    public AvControl Button => button;

    public RadioSliderRow(RectTransform parent, string buttonLabel, AvIcon icon, Action onButton,
        Action<float> onSlide, float buttonWidth = 118f)
    {
        this.buttonWidth = buttonWidth;
        Rect = AvLay.Child(parent, "Slider " + buttonLabel);
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(4f));
        frame.Stroke = 1f;
        AvLay.Fill(frame.rectTransform);

        button = AvControl.Make(Rect, new AvControl.Spec(buttonLabel, onButton, AvButtonStyle.Toggle, icon));
        button.SingleLine();

        trackFrame = AvFrame.Add(Rect, "Track", AvChamfer.Diagonal(2f));
        trackFrame.Stroke = 1f;
        trackFrame.raycastTarget = true;
        fill = AvLay.Solid(trackFrame.rectTransform, "Fill", Color.clear);
        knob = AvLay.Solid(trackFrame.rectTransform, "Knob", Color.clear);
        sliderHit = trackFrame.gameObject.AddComponent<RadioSliderHit>();
        sliderHit.TrackRect = trackFrame.rectTransform;
        sliderHit.Changed = v => { if (active) onSlide?.Invoke(v); };

        valueText = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "0%", TextAlignmentOptions.MidlineRight);
        AvText.Fit(valueText, false);
        Restyle();
    }

    public string SliderHelp
    {
        set
        {
            if (trackTip == null) trackTip = AvHelpTip.Attach(trackFrame.gameObject, value, valueText);
            else trackTip.Text = value;
        }
    }

    public void Set(float value01, bool isOn, string label = null, string text = null)
    {
        level01 = Mathf.Clamp01(value01);
        active = isOn;
        if (label != null) button.Label = label;
        button.Latched = isOn;
        AvText.Set(valueText, text ?? AvNum.Percent(level01));
        PlaceFill();
        Restyle();
    }

    public override float Measure(float width) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float bx = 4f;
        AvLay.Place(button.Rect, bx, 2f, buttonWidth, s.H - 4f);
        float tx = bx + buttonWidth + Gap;
        float tw = Mathf.Max(24f, s.W - tx - Pad - ValueW - Gap);
        AvLay.Place(trackFrame.rectTransform, tx, (s.H - 12f) * 0.5f, tw, 12f);
        AvLay.Place(valueText.rectTransform, s.W - Pad - ValueW, 0f, ValueW, s.H);
        PlaceFill();
    }

    private void PlaceFill()
    {
        float tw = trackFrame.rectTransform.sizeDelta.x;
        if (tw <= 0f) return;
        float fw = Mathf.Max(0f, (tw - 2f) * level01);
        AvLay.Place(fill.rectTransform, 1f, 2f, fw, 8f);
        AvLay.Place(knob.rectTransform, Mathf.Clamp(1f + fw - 2f, 1f, Mathf.Max(1f, tw - 4f)), 1f, 3f, 10f);
    }

    public override void Restyle()
    {
        AvStyle c = AvStyleHost.FuiStyle("cell", active ? null : "disabled");
        frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color hair = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color barCol = active ? AvStyleHost.FuiFill("metric-fill", AvState.Ready, AvTheme.Accent) : AvInk.Muted;
        trackFrame.Paint(sunken, active ? AvInk.Frame : hair);
        fill.color = barCol;
        knob.color = active ? AvInk.Ink : AvInk.Muted;
        valueText.color = active ? AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary) : AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        button.Restyle();
    }
}

internal sealed class RadioMixerRow : AvPart
{
    private const float H = 32f, Pad = 8f, ToggleW = 112f, ValueW = 42f, RxW = 34f, Gap = 6f;
    private readonly AvFrame frame, trackFrame, rxFrame;
    private readonly Image rail, fill, knob;
    private readonly AvControl toggle;
    private readonly TMP_Text valueText, rxText;
    private readonly RadioSliderHit sliderHit;
    private float level01;
    private bool channelOn = true, rxLit;
    private AvHelpTip sliderTip, rxTip;

    public AvControl Toggle => toggle;

    public RadioMixerRow(RectTransform parent, Action onToggle, Action<float> onVolume)
    {
        Rect = AvLay.Child(parent, "MixerRow");
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(4f));
        frame.Stroke = 1f;
        AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);

        toggle = AvControl.Make(Rect, new AvControl.Spec("", onToggle, AvButtonStyle.Toggle));
        toggle.SingleLine();

        trackFrame = AvFrame.Add(Rect, "Track", AvChamfer.Diagonal(2f));
        trackFrame.Stroke = 1f;
        trackFrame.raycastTarget = true;
        fill = AvLay.Solid(trackFrame.rectTransform, "Fill", Color.clear);
        knob = AvLay.Solid(trackFrame.rectTransform, "Knob", Color.clear);
        sliderHit = trackFrame.gameObject.AddComponent<RadioSliderHit>();
        sliderHit.TrackRect = trackFrame.rectTransform;
        sliderHit.Changed = v => { if (channelOn) onVolume?.Invoke(v); };

        valueText = AvText.Make(Rect, "Value", AvTextRole.DataSmall, "100%", TextAlignmentOptions.MidlineRight);
        AvText.Fit(valueText, false);

        rxFrame = AvFrame.Add(Rect, "RxBadge", AvChamfer.Diagonal(3f));
        rxFrame.Stroke = 1f;
        rxFrame.raycastTarget = true;
        rxText = AvText.Make(rxFrame.rectTransform, "RxText", AvTextRole.Micro, "RX", TextAlignmentOptions.Center);
        AvText.Fit(rxText, false);
        Restyle();
    }

    public string SliderHelp
    {
        set
        {
            if (sliderTip == null) sliderTip = AvHelpTip.Attach(trackFrame.gameObject, value, valueText);
            else sliderTip.Text = value;
        }
    }

    public string RxHelp
    {
        set
        {
            if (rxTip == null) rxTip = AvHelpTip.Attach(rxFrame.gameObject, value, rxText);
            else rxTip.Text = value;
        }
    }

    public void Set(string channelName, bool on, float volume01, bool transmitting)
    {
        channelOn = on;
        rxLit = on && transmitting;
        level01 = Mathf.Clamp01(volume01);
        toggle.Label = channelName;
        toggle.Latched = on;
        AvText.Set(valueText, on ? AvNum.Percent(level01) : "OFF");
        PlaceFill();
        Restyle();
    }

    public override float Measure(float width) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(rail.rectTransform, 0f, 3f, 2f, s.H - 6f);
        float bx = 6f;
        AvLay.Place(toggle.Rect, bx, 3f, ToggleW, s.H - 6f);
        float rxX = s.W - Pad - RxW;
        float vx = rxX - Gap - ValueW;
        float tx = bx + ToggleW + Gap;
        float tw = Mathf.Max(24f, vx - Gap - tx);
        AvLay.Place(trackFrame.rectTransform, tx, (s.H - 12f) * 0.5f, tw, 12f);
        AvLay.Place(valueText.rectTransform, vx, 0f, ValueW, s.H);
        AvLay.Place(rxFrame.rectTransform, rxX, 5f, RxW, s.H - 10f);
        AvLay.Place(rxText.rectTransform, 0f, 0f, RxW, s.H - 10f);
        PlaceFill();
    }

    private void PlaceFill()
    {
        float tw = trackFrame.rectTransform.sizeDelta.x;
        if (tw <= 0f) return;
        float fw = Mathf.Max(0f, (tw - 2f) * (channelOn ? level01 : 0f));
        AvLay.Place(fill.rectTransform, 1f, 2f, fw, 8f);
        AvLay.Place(knob.rectTransform, Mathf.Clamp(1f + fw - 2f, 1f, Mathf.Max(1f, tw - 4f)), 1f, 3f, 10f);
    }

    public override void Restyle()
    {
        AvStyle c = AvStyleHost.FuiStyle("cell", channelOn ? null : "disabled");
        frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
        rail.color = rxLit ? AvInk.State(AvState.Ready) : channelOn ? AvInk.State(AvState.Info) : AvInk.Muted;
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color hair = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color barCol = channelOn ? AvStyleHost.FuiFill("metric-fill", AvState.Ready, AvTheme.Accent) : AvInk.Muted;
        trackFrame.Paint(sunken, channelOn ? AvInk.Frame : hair);
        fill.color = barCol;
        knob.color = channelOn ? AvInk.Ink : AvInk.Muted;
        valueText.color = channelOn ? AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary) : AvStyleHost.FuiInk("row-sub", AvTheme.Dim);

        Color rxReady = AvInk.State(AvState.Ready);
        if (rxLit)
        {
            rxFrame.Paint(rxReady.WithAlpha(0.24f), rxReady);
            rxText.color = AvInk.Ink;
        }
        else
        {
            rxFrame.Paint(sunken, hair);
            rxText.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        }
        toggle.Restyle();
    }
}
