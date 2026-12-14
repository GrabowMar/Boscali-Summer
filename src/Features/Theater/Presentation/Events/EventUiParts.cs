using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Presentation.Events;

internal static class EventArt
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

    public static Sprite Get(string posterId, bool allowPictures)
    {
        if (!allowPictures || string.IsNullOrEmpty(posterId)) return null;
        if (Cache.TryGetValue(posterId, out Sprite cached)) return cached;
        Sprite loaded = AssetStore.Sprite("BoscaliSummer.EventsArt." + posterId + ".jpg", 100f, MaxBytes);
        Cache[posterId] = loaded;
        return loaded;
    }

    public static void Clear() => Cache.Clear();

    public static Rect CoverUv(Sprite sprite, float width, float height)
    {
        if (sprite == null || sprite.texture == null || sprite.texture.width <= 0 || sprite.texture.height <= 0 ||
            width <= 1f || height <= 1f)
            return new Rect(0f, 0f, 1f, 1f);
        float texAspect = (float)sprite.texture.width / sprite.texture.height;
        float dstAspect = width / height;
        if (texAspect > dstAspect)
        {
            float keep = dstAspect / texAspect;
            return new Rect((1f - keep) * 0.5f, 0f, keep, 1f);
        }
        float keepH = texAspect / dstAspect;
        return new Rect(0f, (1f - keepH) * 0.5f, 1f, keepH);
    }

    public static AvState AccentFor(WarEventDef def)
    {
        if (def == null) return AvState.Info;
        if (def.Tier == WarEventTier.Super) return def.Category == WarEventCategory.Hazard ? AvState.Danger : AvState.Caution;
        if (def.Category == WarEventCategory.Hazard) return AvState.Danger;
        int pos = 0, neg = 0;
        for (int i = 0; i < def.Modifiers.Length; i++)
            if (def.Modifiers[i].IsPositive) pos++;
            else neg++;
        if (pos > neg) return AvState.Ready;
        if (neg > pos) return AvState.Caution;
        return AvState.Info;
    }

    public static AvIcon IconFor(WarEventCategory category) => category switch
    {
        WarEventCategory.Political => AvIcon.Flag,
        WarEventCategory.Hazard => AvIcon.AlertTriangle,
        _ => AvIcon.Coins,
    };

    public static string Clock(float seconds)
    {
        int t = Mathf.Max(0, Mathf.CeilToInt(seconds));
        return (t / 60).ToString(CultureInfo.InvariantCulture) + ":" + (t % 60).ToString("00", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Post-rework hero card for an active or catalog theater event: crisp cropped poster plate,
/// tier/category/target tags, countdown badge + progress strip, briefing copy, and modifier pills.
/// </summary>
internal sealed class EventDispatchCard : AvPart
{
    private const float Pad = 10f;
    private const float DefaultPlateH = 114f;
    private const float ChipH = 20f;
    private const float ChipGap = 6f;
    private const int MaxChips = 4;

    private readonly float plateH;
    private readonly AvFrame frame;
    private readonly Image plateBack, scrimTop, scrimBot, progressTrack, progressFill;
    private readonly RawImage poster;
    private readonly TMP_Text fallbackGlyph;
    private readonly AvFrame badgeFrame, clockFrame;
    private readonly TMP_Text badgeText, clockText;
    private readonly TMP_Text titleText, targetText, briefText;
    private readonly AvFrame[] chipFrames = new AvFrame[MaxChips];
    private readonly TMP_Text[] chipTexts = new TMP_Text[MaxChips];
    private readonly AvState[] chipStates = new AvState[MaxChips];

    private Sprite boundSprite;
    private string boundKey = string.Empty;
    private bool boundPictures = true;
    private AvState accent = AvState.Info;
    private float progress;
    private bool showProgress;
    private int chipCount;
    private AvSlot lastSlot;

    public EventDispatchCard(RectTransform parent, string name = "EventDispatchCard", float plateHeight = DefaultPlateH)
    {
        plateH = Mathf.Max(80f, plateHeight);
        Rect = AvLay.Child(parent, name);
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f;
        frame.Stroke = 1f;
        frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);

        plateBack = AvLay.Solid(Rect, "PlateBack", AvTheme.SurfaceSunken);
        var imgGo = new GameObject("Poster", typeof(RectTransform), typeof(CanvasRenderer));
        imgGo.transform.SetParent(Rect, false);
        poster = imgGo.AddComponent<RawImage>();
        poster.raycastTarget = false;
        poster.enabled = false;

        fallbackGlyph = AvIcons.Make(Rect, AvIcon.Broadcast, 30f, AvTheme.Dim);
        scrimTop = AvLay.Solid(Rect, "ScrimTop", AvTheme.SurfaceSunken);
        scrimBot = AvLay.Solid(Rect, "ScrimBot", AvTheme.SurfaceSunken);
        progressTrack = AvLay.Solid(Rect, "ProgTrack", AvTheme.Hairline);
        progressFill = AvLay.Solid(Rect, "ProgFill", Color.clear);

        badgeFrame = AvFrame.Add(Rect, "BadgeFrame", default);
        badgeFrame.Radius = 0f;
        badgeFrame.Stroke = 1f;
        badgeText = AvText.Make(Rect, "Badge", AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
        AvText.Fit(badgeText, false);

        clockFrame = AvFrame.Add(Rect, "ClockFrame", default);
        clockFrame.Radius = 0f;
        clockFrame.Stroke = 1f;
        clockText = AvText.Make(Rect, "Clock", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.Center);
        AvText.Fit(clockText, false);

        titleText = AvText.Make(Rect, "Title", AvTextRole.Title, string.Empty, TextAlignmentOptions.TopLeft, true);
        targetText = AvText.Make(Rect, "Target", AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopLeft, false);
        briefText = AvText.Make(Rect, "Brief", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.TopLeft, true);

        for (int i = 0; i < MaxChips; i++)
        {
            chipFrames[i] = AvFrame.Add(Rect, "Chip" + i, default);
            chipFrames[i].Radius = 0f;
            chipFrames[i].Stroke = 1f;
            chipTexts[i] = AvText.Make(Rect, "ChipText" + i, AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
            AvText.Fit(chipTexts[i], false);
            AvBind.Active(chipFrames[i], false);
            AvBind.Active(chipTexts[i], false);
        }

        Restyle();
    }

    public void Bind(
        string posterId,
        bool picturesEnabled,
        AvIcon fallbackIcon,
        string badge,
        string clock,
        string title,
        string targetLine,
        string briefing,
        WarEventMod[] modifiers,
        float strength,
        AvState cardAccent,
        float remainingFraction = -1f)
    {
        string key = posterId ?? string.Empty;
        if (!string.Equals(boundKey, key, StringComparison.Ordinal) || boundPictures != picturesEnabled)
        {
            boundKey = key;
            boundPictures = picturesEnabled;
            boundSprite = EventArt.Get(key, picturesEnabled);
        }

        bool hasArt = boundSprite != null && boundSprite.texture != null;
        poster.texture = hasArt ? boundSprite.texture : null;
        poster.enabled = hasArt;
        AvBind.Active(fallbackGlyph, !hasArt);
        if (!hasArt) AvIcons.Set(fallbackGlyph, fallbackIcon, 30f);

        bool hasBadge = !string.IsNullOrEmpty(badge);
        AvBind.Active(badgeFrame, hasBadge);
        AvBind.Active(badgeText, hasBadge);
        AvText.Set(badgeText, badge ?? string.Empty);

        bool hasClock = !string.IsNullOrEmpty(clock);
        AvBind.Active(clockFrame, hasClock);
        AvBind.Active(clockText, hasClock);
        AvText.Set(clockText, clock ?? string.Empty);

        showProgress = remainingFraction >= 0f;
        progress = Mathf.Clamp01(remainingFraction);
        AvBind.Active(progressTrack, showProgress);
        AvBind.Active(progressFill, showProgress);

        bool grew = AvText.Set(titleText, title ?? string.Empty);
        grew |= AvText.Set(targetText, targetLine ?? string.Empty);
        grew |= AvText.Set(briefText, briefing ?? string.Empty);

        int prevChips = chipCount;
        chipCount = 0;
        if (modifiers != null && modifiers.Length > 0 && strength > 0.001f)
        {
            for (int i = 0; i < modifiers.Length && chipCount < MaxChips; i++)
            {
                string label = modifiers[i].FormatChip(strength);
                AvText.Set(chipTexts[chipCount], label);
                chipStates[chipCount] = modifiers[i].IsPositive ? AvState.Ready : AvState.Danger;
                chipCount++;
            }
        }
        else if (modifiers != null && modifiers.Length == 0)
        {
            AvText.Set(chipTexts[0], "NO MODIFIER · WIRE NOTICE");
            chipStates[0] = AvState.Inert;
            chipCount = 1;
        }
        else if (strength <= 0.001f && modifiers != null && modifiers.Length > 0)
        {
            AvText.Set(chipTexts[0], "EFFECT STRENGTH 0% · FLAVOR ONLY");
            chipStates[0] = AvState.Inert;
            chipCount = 1;
        }

        for (int i = 0; i < MaxChips; i++)
        {
            bool active = i < chipCount;
            AvBind.Active(chipFrames[i], active);
            AvBind.Active(chipTexts[i], active);
        }

        if (accent != cardAccent || prevChips != chipCount)
        {
            accent = cardAccent;
            Restyle();
        }
        else
        {
            PaintChips();
        }

        if (grew || prevChips != chipCount) Changed();
        else if (showProgress && lastSlot.W > 4f) UpdateProgressBar(lastSlot.W);
    }

    public override float Measure(float width)
    {
        float w = Mathf.Max(80f, width - 2f * Pad);
        float y = plateH + 10f;
        if (!string.IsNullOrEmpty(titleText.text)) y += AvText.Height(titleText, w) + 2f;
        if (!string.IsNullOrEmpty(targetText.text)) y += 16f + 4f;
        if (!string.IsNullOrEmpty(briefText.text)) y += AvText.Height(briefText, w) + 8f;
        if (chipCount > 0) y += MeasureChipRows(w) + 6f;
        return y + 4f;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s;
        float w = Mathf.Max(80f, s.W - 2f * Pad);
        float innerW = Mathf.Max(2f, s.W - 2f);

        AvLay.Place(plateBack.rectTransform, 1f, 1f, innerW, plateH);
        AvLay.Place(poster.rectTransform, 1f, 1f, innerW, plateH);
        if (boundSprite != null && boundSprite.texture != null)
            poster.uvRect = EventArt.CoverUv(boundSprite, innerW, plateH);
        AvLay.Place(fallbackGlyph.rectTransform, (s.W - 30f) * 0.5f, (plateH - 30f) * 0.5f, 30f, 30f);

        AvLay.Place(scrimTop.rectTransform, 1f, 1f, innerW, 28f);
        AvLay.Place(scrimBot.rectTransform, 1f, plateH - 18f, innerW, 19f);
        UpdateProgressBar(s.W);

        if (badgeFrame.gameObject.activeSelf)
        {
            float bw = Mathf.Clamp(AvText.Width(badgeText) + 14f, 64f, innerW * 0.62f);
            AvLay.Place(badgeFrame.rectTransform, 8f, 7f, bw, 20f);
            AvLay.Place(badgeText.rectTransform, 8f, 7f, bw, 20f);
        }
        if (clockFrame.gameObject.activeSelf)
        {
            float cw = Mathf.Clamp(AvText.Width(clockText) + 14f, 54f, 110f);
            float cx = s.W - cw - 8f;
            AvLay.Place(clockFrame.rectTransform, cx, 7f, cw, 20f);
            AvLay.Place(clockText.rectTransform, cx, 7f, cw, 20f);
        }

        float y = plateH + 10f;
        if (!string.IsNullOrEmpty(titleText.text))
        {
            float th = AvText.Height(titleText, w);
            AvLay.Place(titleText.rectTransform, Pad, y, w, th);
            y += th + 2f;
        }
        if (!string.IsNullOrEmpty(targetText.text))
        {
            AvLay.Place(targetText.rectTransform, Pad, y, w, 16f);
            y += 20f;
        }
        if (!string.IsNullOrEmpty(briefText.text))
        {
            float bh = AvText.Height(briefText, w);
            AvLay.Place(briefText.rectTransform, Pad, y, w, bh);
            y += bh + 8f;
        }
        if (chipCount > 0) PlaceChips(Pad, y, w);
    }

    private void UpdateProgressBar(float totalW)
    {
        if (!showProgress) return;
        float barW = Mathf.Max(2f, totalW - 2f);
        AvLay.Place(progressTrack.rectTransform, 1f, plateH - 2f, barW, 3f);
        AvLay.Place(progressFill.rectTransform, 1f, plateH - 2f, barW * progress, 3f);
    }

    private float MeasureChipRows(float maxW)
    {
        float x = 0f;
        int rows = 1;
        for (int i = 0; i < chipCount; i++)
        {
            float cw = Mathf.Clamp(AvText.Width(chipTexts[i]) + 14f, 52f, maxW);
            if (x > 0f && x + cw > maxW) { rows++; x = 0f; }
            x += cw + ChipGap;
        }
        return rows * ChipH + (rows - 1) * 4f;
    }

    private void PlaceChips(float startX, float startY, float maxW)
    {
        float x = 0f, y = startY;
        for (int i = 0; i < chipCount; i++)
        {
            float cw = Mathf.Clamp(AvText.Width(chipTexts[i]) + 14f, 52f, maxW);
            if (x > 0f && x + cw > maxW) { y += ChipH + 4f; x = 0f; }
            AvLay.Place(chipFrames[i].rectTransform, startX + x, y, cw, ChipH);
            AvLay.Place(chipTexts[i].rectTransform, startX + x, y, cw, ChipH);
            x += cw + ChipGap;
        }
    }

    public override void Restyle()
    {
        Color acc = AvInk.State(accent);
        frame.Paint(AvInk.Surface, AvInk.Hairline);
        frame.SetLeftBar(2.5f, acc);
        plateBack.color = AvInk.Inert;
        fallbackGlyph.color = acc.WithAlpha(0.65f);
        scrimTop.color = AvInk.Ground.WithAlpha(0.58f);
        scrimBot.color = AvInk.Ground.WithAlpha(0.42f);
        progressTrack.color = AvInk.Hairline.WithAlpha(0.55f);
        progressFill.color = acc;

        badgeFrame.Paint(AvInk.Ground.WithAlpha(0.86f), acc.WithAlpha(0.75f));
        badgeText.color = acc;
        clockFrame.Paint(AvInk.Ground.WithAlpha(0.86f), AvInk.Hairline);
        clockText.color = AvInk.Ink;

        titleText.color = AvInk.Ink;
        targetText.color = AvInk.Key;
        briefText.color = AvInk.Dim;
        PaintChips();
    }

    private void PaintChips()
    {
        for (int i = 0; i < chipCount; i++)
        {
            Color col = chipStates[i] == AvState.Inert ? AvInk.Dim : AvInk.State(chipStates[i]);
            chipFrames[i].Paint(col.WithAlpha(chipStates[i] == AvState.Inert ? 0.08f : 0.14f), col.WithAlpha(0.48f));
            chipTexts[i].color = chipStates[i] == AvState.Inert ? AvInk.Dim : col;
        }
    }
}

/// <summary>
/// Compact selectable row used in the Mission Event Log and Event Dossier Catalog.
/// </summary>
internal sealed class EventListRow : AvPart
{
    private const float Height = 40f;

    private readonly AvFrame frame;
    private readonly TMP_Text iconText, titleText, metaText, tagText;
    private readonly AvHit hit;
    private bool selected, hover;
    private AvState accent = AvState.Inert;

    public EventListRow(RectTransform parent, string name, Action onClick)
    {
        Rect = AvLay.Child(parent, name);
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f;
        frame.Stroke = 1f;
        AvLay.Fill(frame.rectTransform);

        iconText = AvIcons.Make(Rect, AvIcon.Broadcast, 14f, AvTheme.Dim);
        titleText = AvText.Make(Rect, "Title", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft, false);
        metaText = AvText.Make(Rect, "Meta", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft, false);
        tagText = AvText.Make(Rect, "Tag", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight, false);
        titleText.overflowMode = TextOverflowModes.Ellipsis;
        metaText.overflowMode = TextOverflowModes.Ellipsis;
        AvText.Fit(tagText, false);

        hit = AvHit.On(frame);
        hit.Hover = h => { hover = h; Restyle(); };
        hit.Click = _ => onClick?.Invoke();
        hit.Cue = AvUiCue.Press;
        Restyle();
    }

    public void Bind(AvIcon icon, string title, string meta, string rightTag, AvState rowAccent, bool isSelected)
    {
        AvIcons.Set(iconText, icon, 14f);
        AvText.Set(titleText, title ?? string.Empty);
        AvText.Set(metaText, meta ?? string.Empty);
        AvText.Set(tagText, rightTag ?? string.Empty);
        if (accent != rowAccent || selected != isSelected)
        {
            accent = rowAccent;
            selected = isSelected;
            Restyle();
        }
    }

    public override float Measure(float width) => Height;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float tagW = Mathf.Clamp(AvText.Width(tagText) + 6f, 44f, 108f);
        float textW = Mathf.Max(60f, s.W - 34f - tagW - 12f);
        AvLay.Place(iconText.rectTransform, 9f, (s.H - 16f) * 0.5f, 16f, 16f);
        AvLay.Place(titleText.rectTransform, 30f, 3f, textW, 18f);
        AvLay.Place(metaText.rectTransform, 30f, 20f, textW, 18f);
        AvLay.Place(tagText.rectTransform, s.W - tagW - 8f, 0f, tagW, s.H);
    }

    public override void Restyle()
    {
        Color acc = accent == AvState.Inert ? AvInk.Dim : AvInk.State(accent);
        Color back = selected ? AvInk.Select.WithAlpha(0.18f) : hover ? AvInk.Surface : AvInk.Inert.WithAlpha(0.75f);
        Color border = selected ? AvInk.Select : hover ? AvInk.Hairline : AvInk.Hairline.WithAlpha(0.55f);
        frame.Paint(back, border);
        frame.SetLeftBar(selected ? 2.5f : 1.5f, selected ? AvInk.Select : acc.WithAlpha(0.75f));
        iconText.color = selected ? AvInk.Select : acc;
        titleText.color = AvInk.Ink;
        metaText.color = AvInk.Dim;
        tagText.color = selected ? AvInk.Select : acc;
    }
}
