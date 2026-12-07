using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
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
    private const float H = 132f, Crest = 86f, Pad = 10f, ClockW = 92f;
    private readonly AvFrame back, crestBack;
    private readonly Image crestIcon, rule, barBack, barFill, slabBack, hit;
    private readonly TMP_Text crestCode, station, slab, show, label, title, clock, next, nextIn;
    private Color tint = AvTheme.Friendly;
    private float placedW = -1f, progress;
    private bool slabLive, compact;

    private float CardHeight => compact ? 92f : H;
    public void SetCompact(bool value) { if (compact == value) return; compact = value; Changed(); }

    public RadioOnAirPart(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "OnAir");
        back = AvFrame.Add(Rect, "Back", default);
        back.Stroke = 1f;
        hit = AvLay.Solid(Rect, "Hit", Color.clear);
        hit.raycastTarget = true;
        crestBack = AvFrame.Add(Rect, "CrestBack", default);
        crestBack.Stroke = 1f;
        crestIcon = AvLay.Solid(Rect, "CrestIcon", Color.white);
        crestIcon.preserveAspect = true;
        crestIcon.enabled = false;
        crestCode = AvText.Make(Rect, "CrestCode", AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
        station = AvText.Make(Rect, "Station", AvTextRole.Title);
        AvText.Fit(station, false);
        slabBack = AvLay.Solid(Rect, "SlabBack", Color.clear);
        slab = AvText.Make(Rect, "Slab", AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
        show = AvText.Make(Rect, "Show", AvTextRole.Micro);
        AvText.Fit(show, false);
        rule = AvLay.Solid(Rect, "Rule", Color.clear);
        label = AvText.Make(Rect, "Label", AvTextRole.Micro);
        title = AvText.Make(Rect, "Title", AvTextRole.Label);
        AvText.Fit(title, false);
        barBack = AvLay.Solid(Rect, "BarBack", Color.clear);
        barFill = AvLay.Solid(Rect, "BarFill", Color.clear);
        clock = AvText.Make(Rect, "Clock", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
        next = AvText.Make(Rect, "Next", AvTextRole.Micro);
        AvText.Fit(next, false);
        nextIn = AvText.Make(Rect, "NextIn", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
        Restyle();
    }

    public string Help { set => AvHelpTip.Attach(hit.gameObject, value); }

    public override float Measure(float width) => CardHeight;

    public void Set(Color stationColor, Sprite crest, string code, string stationName, string stateWord, bool live,
        string showLine, string labelText, string titleText, float progress01, string clockText, string nextText, string nextInText)
    {
        if (crestIcon.sprite != crest) { crestIcon.sprite = crest; crestIcon.enabled = crest != null; }
        AvBind.Text(crestCode, code);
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
            if (slabChanged) Arrange(placedW);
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
        float crest = compact ? 64f : Crest;
        float x = Pad * 2f + crest;
        float rw = Mathf.Max(40f, w - x - Pad);
        float barW = Mathf.Max(10f, rw - ClockW - 6f);
        AvBind.Place(barFill.rectTransform, x, Pad + 86f, barW * progress, 4f);
    }

    private void Arrange(float w)
    {
        float crest = compact ? 64f : Crest;
        bool showFull = !compact;
        if (barBack.enabled != showFull)
            barBack.enabled = barFill.enabled = clock.enabled = next.enabled = nextIn.enabled = showFull;
        AvBind.Place(crestBack.rectTransform, Pad, Pad, crest, crest);
        AvBind.Place(crestIcon.rectTransform, Pad + 17f, Pad + 8f, crest - 34f, crest - 34f);
        AvBind.Place(crestCode.rectTransform, Pad, Pad + crest - 22f, crest, 18f);

        float x = Pad * 2f + crest, rw = Mathf.Max(40f, w - x - Pad);
        float slabW = Mathf.Min(rw * 0.35f, AvText.Width(slab) + 14f);
        AvBind.Place(station.rectTransform, x, Pad - 2f, Mathf.Max(20f, rw - slabW - 6f), 22f);
        AvBind.Place(slabBack.rectTransform, x + rw - slabW, Pad, slabW, 17f);
        AvBind.Place(slab.rectTransform, x + rw - slabW, Pad, slabW, 17f);
        AvBind.Place(show.rectTransform, x, Pad + 21f, rw, 16f);
        AvBind.Place(rule.rectTransform, x, Pad + 41f, rw, 1f);
        AvBind.Place(label.rectTransform, x, Pad + 45f, rw, 18f);
        AvBind.Place(title.rectTransform, x, Pad + 63f, rw, 18f);
        float barW = Mathf.Max(10f, rw - ClockW - 6f);
        AvBind.Place(barBack.rectTransform, x, Pad + 86f, barW, 4f);
        AvBind.Place(barFill.rectTransform, x, Pad + 86f, barW * progress, 4f);
        AvBind.Place(clock.rectTransform, x + rw - ClockW, Pad + 80f, ClockW, 16f);

        AvBind.Place(next.rectTransform, Pad, H - 26f, Mathf.Max(20f, w - 2f * Pad - 70f), 18f);
        AvBind.Place(nextIn.rectTransform, w - Pad - 70f, H - 26f, 70f, 18f);
    }

    public override void Restyle()
    {
        Color dark = AvStyleHost.FuiFill("panel", AvTheme.Surface);
        back.Paint(Color.Lerp(dark, tint, 0.07f), tint.WithAlpha(0.45f));
        crestBack.Paint(Color.Lerp(dark, tint, 0.14f), tint);
        AvBind.Color(crestCode, tint);
        AvBind.Color(station, Color.Lerp(tint, Color.white, 0.55f));

        AvBind.Color(slabBack, slabLive ? tint : AvTheme.Dim.WithAlpha(0.6f));
        AvBind.Color(slab, Color.black);
        AvBind.Color(show, Color.Lerp(tint, AvTheme.Dim, 0.45f));
        AvBind.Color(rule, tint.WithAlpha(0.25f));
        AvBind.Color(label, Color.Lerp(tint, AvTheme.Dim, 0.6f));
        AvBind.Color(title, AvStyleHost.FuiInk("readout", AvTheme.TextPrimary));
        AvBind.Color(barBack, tint.WithAlpha(0.18f));
        AvBind.Color(barFill, tint);
        AvBind.Color(clock, Color.Lerp(tint, AvTheme.Dim, 0.4f));
        Color sub = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        AvBind.Color(next, sub);
        AvBind.Color(nextIn, sub);
    }
}
