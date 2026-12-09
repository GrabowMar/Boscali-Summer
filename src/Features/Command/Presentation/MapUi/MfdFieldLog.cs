using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation.Str;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Unified tactical feed tucked directly below the docked console: 4 pooled 28px slots, zero-alloc fill.
internal static class MfdFieldLog
{
    private const float CollapsedH = 36f;
    private const float OpenH = 168f;
    private const float HeadH = 40f;
    private const float RowH = 28f;
    private const float PadX = 16f;
    private const float SegWidth = 102f;
    private const float SegHeight = 28f;
    private const int RowCount = 4;

    private static readonly AvIcon[] FilterIcons = { AvIcon.ListDetails, AvIcon.Swords, AvIcon.Broadcast };
    private static readonly string[] FilterTips = { "All Events", "Combat Feed", "Command Wire" };

    private sealed class RowSlot
    {
        public RectTransform Rect;
        public TMP_Text Stamp;
        public TMP_Text Icon;
        public AvFrame TagPill;
        public TMP_Text Tag;
        public TMP_Text Message;
        public AvState Tone;
        public bool Important;
        public bool EmptyHint;
    }

    private sealed class SegButton
    {
        public RectTransform Rect;
        public AvFrame Frame;
        public TMP_Text Label;
        public AvHit Hit;
        public bool Hover;
        public bool Active;
    }

    private static RectTransform root, headerRoot, collapsedRoot;
    private static AvFrame back, badgePill, segWell, collapsedBadge;
    private static Image timelineRule;
    private static TMP_Text titleIcon, titleLabel, badgeText;
    private static TMP_Text collapsedIcon, collapsedStamp, collapsedMessage, collapsedBadgeText;
    private static AvControl foldBtn, collapsedFoldBtn;
    private static readonly SegButton[] filterButtons = new SegButton[3];
    private static readonly RowSlot[] rows = new RowSlot[RowCount];

    private static bool folded;
    private static int filter;
    private static int revision = int.MinValue;
    private static int lastStyleGen = -1;
    private static int lastFxGen = -1;
    private static float width = -1f;

    internal static bool Hidden { get; set; }

    internal static float Height => folded ? CollapsedH : OpenH;

    internal static bool Shown => root != null && root.gameObject.activeInHierarchy;

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null || Hidden || MfdColumnFold.Folded || MfdColumnFold.CardsHidden ||
            columns.Log.width <= 0f || columns.Log.height <= 0f)
        {
            Hide();
            return;
        }
        if (root == null || root.parent != canvas.transform) Build((RectTransform)canvas.transform);
        root.anchoredPosition = MfdLayout.TopLeftOf(columns.Log);
        bool wasActive = root.gameObject.activeSelf;
        if (!wasActive) root.gameObject.SetActive(true);
        root.SetAsLastSibling();

        float w = columns.Log.width;
        if (Mathf.Abs(w - width) > 0.5f)
        {
            width = w;
            Apply();
            revision = int.MinValue;
        }
        if (lastStyleGen != AvStyleHost.FuiGeneration || lastFxGen != AvFxDriver.Revision)
        {
            Restyle();
        }
        if (!wasActive || TacticalLog.Revision != revision)
        {
            revision = TacticalLog.Revision;
            Fill();
        }
    }

    internal static void Tick(DynamicMap map)
    {
        if (!MfdRailPatch.IsApplied || Hidden || MfdColumnFold.Folded || MfdColumnFold.CardsHidden)
        {
            Hide();
            return;
        }
        if (!Shown) return;

        if (lastStyleGen != AvStyleHost.FuiGeneration || lastFxGen != AvFxDriver.Revision) Restyle();

        int now = TacticalLog.Revision;
        if (now == revision) return;
        revision = now;
        Fill();
    }

    private static bool Passes(TacticalLogEntry entry) =>
        filter == 0 ||
        (filter == 1
            ? entry.Category == TacticalLogEntry.Air || entry.Category == TacticalLogEntry.Ground
            : entry.Category == TacticalLogEntry.News);

    private static void Fill()
    {
        var entries = TacticalLog.Entries;
        int total = entries.Count;
        int matched = 0;

        if (folded)
        {
            TacticalLogEntry chosen = null;
            for (int i = 0; i < total; i++)
            {
                TacticalLogEntry e = entries[i];
                if (!Passes(e)) continue;
                matched++;
                if (chosen == null) chosen = e;
                else if (LogLine.Tone(chosen.Text) == AvState.Inert && LogLine.Tone(e.Text) != AvState.Inert)
                    chosen = e;
            }
            if (chosen != null)
            {
                AvState tone = LogLine.Tone(chosen.Text);
                AvIcons.Set(collapsedIcon, IconFor(chosen.Category), 13f);
                collapsedIcon.color = ToneColor(tone);
                AvText.Set(collapsedStamp, chosen.Stamp);
                AvText.Set(collapsedMessage, StrUiKit.Sentence(chosen.Text));
                collapsedMessage.color = tone != AvState.Inert
                    ? AvStyleHost.FuiColor("ink", AvTheme.TextPrimary)
                    : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
            }
            else
            {
                AvIcons.Set(collapsedIcon, AvIcon.ListDetails, 14f);
                collapsedIcon.color = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
                AvText.Set(collapsedStamp, "--:--");
                AvText.Set(collapsedMessage, "No feed events yet");
                collapsedMessage.color = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
            }
            bool showBadge = matched > 0;
            if (collapsedBadge != null) collapsedBadge.gameObject.SetActive(showBadge);
            if (showBadge) AvText.Set(collapsedBadgeText, "[" + AvNum.Fixed(matched, 0) + "]");
            if (timelineRule != null) timelineRule.gameObject.SetActive(false);
            return;
        }

        int shown = 0;
        for (int i = 0; i < total; i++)
        {
            TacticalLogEntry e = entries[i];
            if (!Passes(e)) continue;
            matched++;
            if (shown >= RowCount) continue;

            RowSlot slot = rows[shown];
            AvState tone = LogLine.Tone(e.Text);
            slot.Rect.gameObject.SetActive(true);
            slot.Tone = tone;
            slot.Important = tone != AvState.Inert || shown == 0;
            slot.EmptyHint = false;
            AvText.Set(slot.Stamp, e.Stamp);
            AvIcons.Set(slot.Icon, IconFor(e.Category), 13f);
            AvText.Set(slot.Tag, TagFor(e.Category));
            AvText.Set(slot.Message, StrUiKit.Sentence(e.Text));
            PaintRow(slot);
            shown++;
        }

        if (matched == 0)
        {
            RowSlot first = rows[0];
            first.Rect.gameObject.SetActive(true);
            first.Tone = AvState.Inert;
            first.Important = false;
            first.EmptyHint = true;
            AvText.Set(first.Stamp, "--:--");
            AvIcons.Set(first.Icon, AvIcon.Broadcast, 13f);
            AvText.Set(first.Tag, filter == 1 ? "COMBAT" : filter == 2 ? "WIRE" : "FEED");
            AvText.Set(first.Message, filter == 0
                ? "No lines yet — kills, captures, radio and wire file here"
                : filter == 1
                    ? "No combat lines yet — kills and losses file here"
                    : "No wire lines yet — theater news files here");
            PaintRow(first);
            shown = 1;
        }

        for (int i = shown; i < RowCount; i++)
            rows[i].Rect.gameObject.SetActive(false);

        if (timelineRule != null)
        {
            bool showLine = shown >= 2;
            timelineRule.gameObject.SetActive(showLine);
            if (showLine)
            {
                float lineTop = 44f + 6f;
                float lineH = Mathf.Max(4f, (shown - 1) * RowH + (RowH - 12f));
                MfdChromeLay.Place(timelineRule.rectTransform, new Rect(PadX + 40f, -lineTop, 1f, lineH));
            }
        }

        bool showOpenBadge = matched > 0;
        if (badgePill != null) badgePill.gameObject.SetActive(showOpenBadge);
        if (showOpenBadge) AvText.Set(badgeText, "[" + AvNum.Fixed(matched, 0) + "]");
    }

    private static AvIcon IconFor(string category)
    {
        if (category == TacticalLogEntry.News) return AvIcon.Broadcast;
        if (category == TacticalLogEntry.RadioTraffic) return AvIcon.Antenna;
        if (category == TacticalLogEntry.Air) return AvIcon.Plane;
        return AvIcon.Burst;
    }

    private static string TagFor(string category)
    {
        if (category == TacticalLogEntry.News) return "WIRE";
        if (category == TacticalLogEntry.RadioTraffic) return "NET";
        return category;
    }

    private static Color ToneColor(AvState tone)
    {
        switch (tone)
        {
            case AvState.Danger: return AvStyleHost.FuiColor("danger", AvTheme.Alert);
            case AvState.Caution: return AvStyleHost.FuiColor("caution", AvTheme.Warning);
            case AvState.Ready: return AvStyleHost.FuiColor("ready", AvTheme.Friendly);
            default: return AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
        }
    }

    private static void Build(RectTransform layer)
    {
        Reset();
        root = AvLay.Child(layer, "NOAvionics.FieldLog");
        AvLay.Nest(root, true);
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0f, 1f);

        back = AvFrame.Add(root, "Back", default);
        back.Radius = 0f;
        back.Stroke = 1f;
        back.Bracket = 0f;
        back.Shadow = 0f;
        back.raycastTarget = true;
        AvLay.Fill(back.rectTransform);

        BuildHeader();
        BuildCollapsed();
        BuildRows();

        MapUiPointer.Register(root);
        revision = int.MinValue;
        lastStyleGen = -1;
        lastFxGen = -1;
        width = -1f;
        Latch();
        Restyle();
    }

    private static void BuildHeader()
    {
        headerRoot = AvLay.Child(root, "Header");

        titleIcon = AvIcons.Make(headerRoot, AvIcon.Broadcast, 14f, Color.white);
        titleIcon.raycastTarget = false;

        titleLabel = AvText.Make(headerRoot, "Title", AvTextRole.Micro, "EVENT LOG", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(titleLabel, false);
        titleLabel.raycastTarget = false;

        badgePill = AvFrame.Add(headerRoot, "Badge", default);
        badgePill.Radius = 0f;
        badgePill.Stroke = 0f;
        badgePill.raycastTarget = false;
        badgeText = AvText.Make(badgePill.rectTransform, "Text", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
        badgeText.fontSize = 11f;
        badgeText.raycastTarget = false;
        AvText.Fit(badgeText, false);
        badgePill.gameObject.SetActive(false);

        segWell = AvFrame.Add(headerRoot, "Segments", default);
        segWell.Radius = 0f;
        segWell.Stroke = 0f;
        segWell.raycastTarget = false;

        for (int i = 0; i < filterButtons.Length; i++)
        {
            int idx = i;
            RectTransform btnRt = AvLay.Child(segWell.rectTransform, "Seg " + idx);
            AvFrame btnFrame = AvFrame.Add(btnRt, "Frame", default);
            btnFrame.Radius = 0f;
            btnFrame.Stroke = 0f;
            btnFrame.Bracket = 0f;
            AvLay.Fill(btnFrame.rectTransform);

            TMP_Text btnIcon = AvIcons.Make(btnRt, FilterIcons[i], 14f, Color.white);
            btnIcon.alignment = TextAlignmentOptions.Center;
            btnIcon.raycastTarget = false;
            AvLay.Fill(btnIcon.rectTransform);

            var seg = new SegButton { Rect = btnRt, Frame = btnFrame, Label = btnIcon };
            AvHit hit = AvHit.On(btnFrame);
            hit.Cue = AvUiCue.Navigate;
            hit.Hover = on => { seg.Hover = on; PaintSeg(seg); };
            hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) SetFilter(idx); };
            MfdMapControls.BindToolbarTip(btnFrame, () => FilterTips[idx], null);
            seg.Hit = hit;
            filterButtons[i] = seg;
        }

        foldBtn = AvControl.Make(headerRoot, new AvControl.Spec("", Fold, AvButtonStyle.Quiet, AvIcon.ChevronDown));
        foldBtn.Bracket = 0f;
        foldBtn.Flat = true;
        foldBtn.Help = "Collapse the feed to a single newest line.";
    }

    private static void BuildCollapsed()
    {
        collapsedRoot = AvLay.Child(root, "Collapsed");

        collapsedIcon = AvIcons.Make(collapsedRoot, AvIcon.Broadcast, 13f, Color.white);
        collapsedIcon.raycastTarget = false;

        collapsedStamp = AvText.Make(collapsedRoot, "Stamp", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(collapsedStamp, false);
        collapsedStamp.raycastTarget = false;

        collapsedMessage = AvText.Make(collapsedRoot, "Message", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(collapsedMessage, false);
        collapsedMessage.overflowMode = TextOverflowModes.Ellipsis;
        collapsedMessage.raycastTarget = false;

        collapsedBadge = AvFrame.Add(collapsedRoot, "Badge", default);
        collapsedBadge.Radius = 0f;
        collapsedBadge.Stroke = 0f;
        collapsedBadge.raycastTarget = false;
        collapsedBadgeText = AvText.Make(collapsedBadge.rectTransform, "Text", AvTextRole.DataSmall, "0", TextAlignmentOptions.Center);
        collapsedBadgeText.fontSize = 11f;
        collapsedBadgeText.raycastTarget = false;
        AvText.Fit(collapsedBadgeText, false);

        collapsedFoldBtn = AvControl.Make(collapsedRoot, new AvControl.Spec("", Fold, AvButtonStyle.Quiet, AvIcon.ChevronUp));
        collapsedFoldBtn.Bracket = 0f;
        collapsedFoldBtn.Flat = true;
        collapsedFoldBtn.Help = "Open the feed.";
    }

    private static void BuildRows()
    {
        timelineRule = AvLay.Solid(root, "Timeline", Color.clear);
        timelineRule.raycastTarget = false;
        timelineRule.gameObject.SetActive(false);

        for (int i = 0; i < RowCount; i++)
        {
            RectTransform rowRt = AvLay.Child(root, "Row " + i);
            TMP_Text stamp = AvText.Make(rowRt, "Stamp", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(stamp, false);
            stamp.raycastTarget = false;

            TMP_Text icon = AvIcons.Make(rowRt, AvIcon.Burst, 13f, Color.white);
            icon.raycastTarget = false;

            AvFrame tagPill = AvFrame.Add(rowRt, "TagPill", default);
            tagPill.Radius = 0f;
            tagPill.Stroke = 0f;
            tagPill.Bracket = 0f;
            tagPill.raycastTarget = false;

            TMP_Text tag = AvText.Make(rowRt, "Tag", AvTextRole.Micro, "", TextAlignmentOptions.Center);
            AvText.Fit(tag, false);
            tag.raycastTarget = false;

            TMP_Text msg = AvText.Make(rowRt, "Msg", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(msg, false);
            msg.overflowMode = TextOverflowModes.Ellipsis;
            msg.raycastTarget = false;

            rows[i] = new RowSlot
            {
                Rect = rowRt,
                Stamp = stamp,
                Icon = icon,
                TagPill = tagPill,
                Tag = tag,
                Message = msg,
            };
        }
    }

    private static void Apply()
    {
        if (root == null) return;
        float w = width > 0f ? width : AvTokens.PanelWidth;
        float h = Height;
        root.sizeDelta = new Vector2(w, h);
        AvLay.Fill(back.rectTransform);

        headerRoot.gameObject.SetActive(!folded);
        collapsedRoot.gameObject.SetActive(folded);

        if (folded)
        {
            MfdChromeLay.Place(collapsedRoot, new Rect(0f, 0f, w, CollapsedH));
            MfdChromeLay.Place(collapsedIcon.rectTransform, new Rect(14f, -(CollapsedH - 14f) * 0.5f, 14f, 14f));
            MfdChromeLay.Place(collapsedStamp.rectTransform, new Rect(36f, 0f, 38f, CollapsedH));
            MfdChromeLay.Place(collapsedFoldBtn.Rect, new Rect(w - 34f, -(CollapsedH - 26f) * 0.5f, 26f, 26f));
            float badgeW = 24f;
            MfdChromeLay.Place(collapsedBadge.rectTransform, new Rect(w - 34f - 6f - badgeW, -(CollapsedH - 18f) * 0.5f, badgeW, 18f));
            AvLay.Fill(collapsedBadgeText.rectTransform);
            float msgX = 78f;
            float msgW = Mathf.Max(20f, w - 34f - 6f - badgeW - 8f - msgX);
            MfdChromeLay.Place(collapsedMessage.rectTransform, new Rect(msgX, 0f, msgW, CollapsedH));
            for (int i = 0; i < RowCount; i++) rows[i].Rect.gameObject.SetActive(false);
            if (timelineRule != null) timelineRule.gameObject.SetActive(false);
        }
        else
        {
            MfdChromeLay.Place(headerRoot, new Rect(0f, 0f, w, HeadH));
            MfdChromeLay.Place(titleIcon.rectTransform, new Rect(PadX, -(HeadH - 14f) * 0.5f, 14f, 14f));
            MfdChromeLay.Place(titleLabel.rectTransform, new Rect(PadX + 18f, -6f, 96f, 28f));
            MfdChromeLay.Place(badgePill.rectTransform, new Rect(PadX + 118f, -11f, 52f, 18f));
            AvLay.Fill(badgeText.rectTransform);

            float foldX = w - 8f - 26f;
            MfdChromeLay.Place(foldBtn.Rect, new Rect(foldX, -7f, 26f, 26f));

            float segW = Mathf.Min(SegWidth, Mathf.Max(84f, foldX - 6f - (PadX + 176f)));
            float segX = foldX - 6f - segW;
            MfdChromeLay.Place(segWell.rectTransform, new Rect(segX, -6f, segW, SegHeight));
            float segItemW = (segW - 8f) / 3f;
            for (int i = 0; i < filterButtons.Length; i++)
                MfdChromeLay.Place(filterButtons[i].Rect, new Rect(2f + i * (segItemW + 2f), -2f, segItemW, SegHeight - 4f));

            float rowY = 44f;
            for (int i = 0; i < RowCount; i++)
            {
                RowSlot slot = rows[i];
                MfdChromeLay.Place(slot.Rect, new Rect(0f, -(rowY + i * RowH), w, RowH));
                MfdChromeLay.Place(slot.Stamp.rectTransform, new Rect(PadX, 0f, 36f, RowH));
                MfdChromeLay.Place(slot.Icon.rectTransform, new Rect(PadX + 46f, -(RowH - 13f) * 0.5f, 13f, 13f));
                MfdChromeLay.Place(slot.TagPill.rectTransform, new Rect(PadX + 64f, -(RowH - 18f) * 0.5f, 54f, 18f));
                MfdChromeLay.Place(slot.Tag.rectTransform, new Rect(PadX + 64f, 0f, 54f, RowH));
                float msgX = PadX + 128f;
                MfdChromeLay.Place(slot.Message.rectTransform, new Rect(msgX, 0f, Mathf.Max(20f, w - PadX - msgX), RowH));
            }
        }
    }

    private static void Restyle()
    {
        if (root == null) return;
        lastStyleGen = AvStyleHost.FuiGeneration;
        lastFxGen = AvFxDriver.Revision;

        MfdChromeLay.PaintSurface(back);
        PaintTextures();
        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(1f);
        Color neutralBadge = AvStyleHost.FuiColor("inert", AvTheme.SurfaceRaised).WithAlpha(1f);

        if (titleIcon != null) titleIcon.color = AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.85f);
        titleLabel.color = muted;
        badgePill.Paint(neutralBadge, Color.clear);
        badgeText.color = ink;
        segWell.Paint(sunken, Color.clear);

        for (int i = 0; i < filterButtons.Length; i++) PaintSeg(filterButtons[i]);
        if (foldBtn != null) foldBtn.Restyle();

        collapsedStamp.color = muted;
        collapsedBadge.Paint(neutralBadge, Color.clear);
        collapsedBadgeText.color = ink;
        if (collapsedFoldBtn != null) collapsedFoldBtn.Restyle();

        for (int i = 0; i < RowCount; i++)
            if (rows[i].Rect.gameObject.activeSelf) PaintRow(rows[i]);

        if (timelineRule != null) timelineRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline).WithAlpha(0.75f);
    }

    private static void PaintRow(RowSlot slot)
    {
        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
        Color dim = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color toneColor = ToneColor(slot.Tone);
        bool toned = slot.Tone != AvState.Inert;
        // Same quiet chip as the Theater pills: faint fill, thin tinted outline, so a run of red rows is not a column of red blocks.
        Color pillFill = toned
            ? toneColor.WithAlpha(0.08f)
            : AvStyleHost.FuiColor("inert", AvTheme.SurfaceRaised).WithAlpha(0.35f);

        slot.Stamp.color = muted;
        slot.Icon.color = toneColor;
        slot.Tag.color = toned ? toneColor : dim;
        slot.TagPill.Stroke = toned ? 1f : 0f;
        slot.TagPill.SetVerticesDirty();
        slot.TagPill.Paint(pillFill, toned ? toneColor.WithAlpha(0.5f) : Color.clear);
        slot.Message.color = slot.EmptyHint ? muted : slot.Important ? ink : dim;
    }

    private static void PaintSeg(SegButton seg)
    {
        if (seg == null) return;
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color dim = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        Color raised = AvStyleHost.FuiColor("inert", AvTheme.SurfaceRaised).WithAlpha(1f);
        Color hoverFill = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);

        if (seg.Active)
        {
            seg.Frame.Paint(Color.Lerp(raised, select, 0.14f), Color.clear);
            seg.Frame.SetBottomBar(2f, select);
            seg.Label.color = Color.Lerp(Color.white, select, 0.28f);
        }
        else
        {
            seg.Frame.Paint(seg.Hover ? hoverFill : Color.clear, Color.clear);
            seg.Frame.SetBottomBar(0f, Color.clear);
            seg.Label.color = seg.Hover ? ink : dim;
        }
    }

    private static void SetFilter(int index)
    {
        filter = index;
        Latch();
        revision = int.MinValue;
        Fill();
    }

    private static void Latch()
    {
        for (int i = 0; i < filterButtons.Length; i++)
        {
            if (filterButtons[i] == null) continue;
            filterButtons[i].Active = i == filter;
            PaintSeg(filterButtons[i]);
        }
    }

    private static void Fold()
    {
        folded = !folded;
        Apply();
        PaintTextures();
        revision = int.MinValue;
        Fill();
        MfdRailPatch.ReLayoutNow();
    }

    private static void PaintTextures()
    {
        if (root == null) return;
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        float headH = folded ? CollapsedH : HeadH;
        RawImage carbon = AvTextures.AttachBacking(root, "TexHeaderCarbon", AvTextures.HeaderCarbon, Color.Lerp(Color.white, select, 0.2f).WithAlpha(0.055f), headH, new Vector2(1.2f, 1f));
        if (carbon != null) carbon.rectTransform.SetAsFirstSibling();
        if (back != null) back.rectTransform.SetAsFirstSibling();
    }

    internal static void Hide()
    {
        if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
    }

    internal static void Reset()
    {
        if (root != null)
        {
            MapUiPointer.Unregister(root);
            Object.Destroy(root.gameObject);
        }
        root = headerRoot = collapsedRoot = null;
        back = badgePill = segWell = collapsedBadge = null;
        timelineRule = null;
        titleIcon = titleLabel = badgeText = null;
        collapsedIcon = collapsedStamp = collapsedMessage = collapsedBadgeText = null;
        foldBtn = collapsedFoldBtn = null;
        for (int i = 0; i < filterButtons.Length; i++) filterButtons[i] = null;
        for (int i = 0; i < rows.Length; i++) rows[i] = null;
        folded = false;
        filter = 0;
        Hidden = false;
        revision = int.MinValue;
        lastStyleGen = -1;
        lastFxGen = -1;
        width = -1f;
    }
}
