using System.Collections.Generic;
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

// Scrollable tactical event feed below the docked console; collapsed header toggles open/shut.
internal static class MfdFieldLog
{
    private const float CollapsedH = 36f;
    private const float OpenH = 258f;
    private const float HeadH = 34f;
    private const float MinRowH = 23f;
    private const float RowGap = 1f;
    private const float PadX = 10f;
    private const float SegWidth = 198f;
    private const float SegHeight = 24f;
    private const float ScrollbarReserve = 14f;
    private const int MaxRows = 80;

    private static readonly string[] Filters = { MfdStrings.Map.LogAll, MfdStrings.Map.LogCombat, MfdStrings.Map.LogWire };

    private sealed class RowSlot
    {
        public RectTransform Rect;
        public AvFrame Back;
        public TMP_Text Icon;
        public TMP_Text Stamp;
        public TMP_Text Message;
        public TMP_Text Locate;
        public AvHit Hit;
        public AvState Tone;
        public bool Important;
        public bool Hover;
        public bool HasPlace;
        public float WorldX;
        public float WorldZ;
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

    private static RectTransform root, headerRoot, collapsedRoot, scrollHost;
    private static AvFrame back, headerBand, badgePill, segWell, collapsedHitFrame, collapsedBadge;
    private static AvScrollView scrollView;
    private static TMP_Text titleIcon, titleLabel, badgeText;
    private static TMP_Text collapsedIcon, collapsedStamp, collapsedMessage, collapsedBadgeText;
    private static AvControl foldBtn, collapsedFoldBtn;
    private static readonly SegButton[] filterButtons = new SegButton[3];
    private static readonly List<RowSlot> rows = new List<RowSlot>(MaxRows);

    private static bool folded;
    private static bool collapsedHover;
    private static int filter;
    private static int revision = int.MinValue;
    private static int lastStyleGen = -1;
    private static int lastMotionGen = -1;
    private static float width = -1f;
    private static float listHeight = 1f;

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
        AvBind.SiblingLast(root);

        float scale = Mathf.Max(1f, columns.PanelScale);
        root.localScale = new Vector3(scale, scale, 1f);
        float w = columns.Log.width / scale;
        if (Mathf.Abs(w - width) > 0.5f)
        {
            width = w;
            Apply();
            revision = int.MinValue;
        }
        if (lastStyleGen != AvStyleHost.FuiGeneration || lastMotionGen != AvMotion.Revision)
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

        if (lastStyleGen != AvStyleHost.FuiGeneration || lastMotionGen != AvMotion.Revision) Restyle();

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
                AvIcons.Set(collapsedIcon, IconFor(chosen.Category), 14f);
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
                AvText.Set(collapsedMessage, MfdStrings.Map.NoFeedEventsYet);
                collapsedMessage.color = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
            }
            bool showBadge = matched > 0;
            if (collapsedBadge != null) collapsedBadge.gameObject.SetActive(showBadge);
            if (showBadge) AvText.Set(collapsedBadgeText, AvNum.Fixed(matched, 0));
            return;
        }

        if (scrollView == null) return;

        float w = width > 0f ? width : AvTokens.PanelWidth;
        float rowW = Mathf.Max(80f, w - ScrollbarReserve);
        float y = 2f;
        int shown = 0;

        for (int i = 0; i < total; i++)
        {
            TacticalLogEntry e = entries[i];
            if (!Passes(e)) continue;
            matched++;
            if (shown >= MaxRows) continue;

            RowSlot slot = EnsureRow(shown);
            AvState tone = LogLine.Tone(e.Text);
            slot.Rect.gameObject.SetActive(true);
            slot.Tone = tone;
            slot.Important = tone != AvState.Inert || shown == 0;
            slot.HasPlace = e.HasPlace;
            slot.WorldX = e.X;
            slot.WorldZ = e.Z;
            slot.Hit.Interactable = e.HasPlace;
            slot.Hit.Cue = e.HasPlace ? AvUiCue.Navigate : AvUiCue.Press;
            AvTip.Set(slot.Rect, e.HasPlace ? "Click to focus map on this event." : "");
            AvIcons.Set(slot.Icon, IconFor(e.Category), 14f);
            AvText.Set(slot.Stamp, e.Stamp);
            AvText.Set(slot.Message, StrUiKit.Sentence(e.Text));
            slot.Locate.gameObject.SetActive(e.HasPlace);
            if (!e.HasPlace) slot.Hover = false;

            float rowH = LayoutRow(slot, rowW, y);
            PaintRow(slot);
            y += rowH + RowGap;
            shown++;
        }

        if (matched == 0)
        {
            RowSlot first = EnsureRow(0);
            first.Rect.gameObject.SetActive(true);
            first.Tone = AvState.Inert;
            first.Important = false;
            first.HasPlace = false;
            first.Hover = false;
            first.Hit.Interactable = false;
            AvTip.Set(first.Rect, "");
            AvIcons.Set(first.Icon, AvIcon.Broadcast, 14f);
            AvText.Set(first.Stamp, "--:--");
            AvText.Set(first.Message, filter == 0
                ? MfdStrings.Map.NoEventsYet
                : filter == 1
                    ? MfdStrings.Map.NoCombatEventsYet
                    : MfdStrings.Map.NoTheaterNewsYet);
            first.Locate.gameObject.SetActive(false);

            float rowH = LayoutRow(first, rowW, y);
            PaintRow(first);
            y += rowH + RowGap;
            shown = 1;
        }

        for (int i = shown; i < rows.Count; i++)
            rows[i].Rect.gameObject.SetActive(false);

        float contentH = Mathf.Max(listHeight, y);
        RectTransform content = scrollView.Content;
        float maxScroll = Mathf.Max(0f, contentH - listHeight);
        float offset = Mathf.Clamp(content.anchoredPosition.y, 0f, maxScroll);
        content.anchorMin = content.anchorMax = content.pivot = new Vector2(0f, 1f);
        content.sizeDelta = new Vector2(w, contentH);
        content.anchoredPosition = new Vector2(0f, offset);
        scrollView.Scroll.vertical = contentH > listHeight + 0.5f;

        bool showOpenBadge = matched > 0;
        if (badgePill != null) badgePill.gameObject.SetActive(showOpenBadge);
        if (showOpenBadge) AvText.Set(badgeText, AvNum.Fixed(matched, 0));
    }

    private static float LayoutRow(RowSlot slot, float rowW, float y)
    {
        const float iconX = 11f;
        const float stampX = 29f;
        const float stampW = 40f;
        const float msgX = 72f;
        float rightPad = slot.HasPlace ? 22f : 8f;
        float msgW = Mathf.Max(40f, rowW - msgX - rightPad);
        float textH = AvText.Height(slot.Message, msgW);
        float rowH = Mathf.Max(MinRowH, textH + 6f);

        MfdChromeLay.Place(slot.Rect, new Rect(0f, -y, rowW, rowH));
        MfdChromeLay.Place(slot.Icon.rectTransform, new Rect(iconX, -4f, 14f, 14f));
        MfdChromeLay.Place(slot.Stamp.rectTransform, new Rect(stampX, -3f, stampW, 16f));
        MfdChromeLay.Place(slot.Message.rectTransform, new Rect(msgX, -3f, msgW, textH));
        MfdChromeLay.Place(slot.Locate.rectTransform, new Rect(rowW - 18f, -5f, 13f, 13f));
        return rowH;
    }

    private static RowSlot EnsureRow(int index)
    {
        while (rows.Count <= index)
            rows.Add(CreateRow(rows.Count));
        return rows[index];
    }

    private static RowSlot CreateRow(int index)
    {
        RectTransform rowRt = AvLay.Child(scrollView.Content, "Row " + index);
        AvFrame rowBack = AvFrame.Add(rowRt, "Back", default);
        rowBack.Radius = 0f;
        rowBack.Stroke = 0f;
        rowBack.Bracket = 0f;
        rowBack.Shadow = 0f;
        rowBack.Shade = 0f;
        AvLay.Fill(rowBack.rectTransform);

        TMP_Text icon = AvIcons.Make(rowRt, AvIcon.Burst, 14f, Color.white);
        icon.raycastTarget = false;

        TMP_Text stamp = AvText.Make(rowRt, "Stamp", AvTextRole.DataSmall, "", TextAlignmentOptions.TopLeft);
        AvText.Fit(stamp, false);
        stamp.raycastTarget = false;

        TMP_Text msg = AvText.Make(rowRt, "Msg", AvTextRole.Prose, "", TextAlignmentOptions.TopLeft, wrap: true);
        AvText.Fit(msg, true);
        msg.overflowMode = TextOverflowModes.Overflow;
        msg.raycastTarget = false;

        TMP_Text locate = AvIcons.Make(rowRt, AvIcon.ChevronRight, 13f, Color.white);
        locate.raycastTarget = false;

        var slot = new RowSlot
        {
            Rect = rowRt,
            Back = rowBack,
            Icon = icon,
            Stamp = stamp,
            Message = msg,
            Locate = locate,
        };

        AvHit hit = AvHit.On(rowBack);
        hit.Refuses = false;
        hit.Cue = AvUiCue.Navigate;
        hit.Hover = on => { slot.Hover = on; PaintRow(slot); };
        hit.Click = e =>
        {
            if (e.button == PointerEventData.InputButton.Left && slot.HasPlace)
                FocusEntry(slot.WorldX, slot.WorldZ);
        };
        slot.Hit = hit;
        return slot;
    }

    private static void FocusEntry(float worldX, float worldZ)
    {
        if (!DynamicMap.mapMaximized) return;
        MapFocus.To(worldX, worldZ, zoomIn: true);
    }

    private static AvIcon IconFor(string category)
    {
        if (category == TacticalLogEntry.News) return AvIcon.Broadcast;
        if (category == TacticalLogEntry.RadioTraffic) return AvIcon.Antenna;
        if (category == TacticalLogEntry.Air) return AvIcon.Plane;
        return AvIcon.Burst;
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
        back.Stroke = 0f;
        back.Bracket = 0f;
        back.Shadow = 0f;
        back.raycastTarget = true;
        AvLay.Fill(back.rectTransform);

        BuildHeader();
        BuildCollapsed();
        BuildScrollList();

        MapUiPointer.Register(root);
        revision = int.MinValue;
        lastStyleGen = -1;
        lastMotionGen = -1;
        width = -1f;
        Latch();
        Restyle();
    }

    private static void BuildHeader()
    {
        headerRoot = AvLay.Child(root, "Header");

        headerBand = AvFrame.Add(headerRoot, "Band", default);
        headerBand.Stroke = 0f;
        AvLay.Fill(headerBand.rectTransform);
        titleIcon = AvIcons.Make(headerRoot, AvIcon.Broadcast, 18f, Color.white);
        titleIcon.raycastTarget = false;

        titleLabel = AvText.Make(headerRoot, "Title", AvTextRole.Title, MfdStrings.Map.EventLog, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(titleLabel, false);
        titleLabel.raycastTarget = false;

        badgePill = AvFrame.Add(headerRoot, "Badge", default);
        badgePill.Radius = 0f;
        badgePill.Stroke = 0f;
        badgePill.raycastTarget = false;
        badgeText = AvText.Make(badgePill.rectTransform, "Text", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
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

            TMP_Text label = AvText.Make(btnRt, "Filter", AvTextRole.Prose, Filters[i], TextAlignmentOptions.Center);
            label.raycastTarget = false;
            AvText.Fit(label, false);
            AvLay.Fill(label.rectTransform);

            var seg = new SegButton { Rect = btnRt, Frame = btnFrame, Label = label };
            AvHit hit = AvHit.On(btnFrame);
            hit.Cue = AvUiCue.Navigate;
            hit.Hover = on => { seg.Hover = on; PaintSeg(seg); };
            hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) SetFilter(idx); };
            seg.Hit = hit;
            filterButtons[i] = seg;
        }

        foldBtn = AvControl.Make(headerRoot, new AvControl.Spec("", Fold, AvButtonStyle.Quiet, AvIcon.ChevronDown));
        foldBtn.Bracket = 0f;
        foldBtn.Flat = true;
    }

    private static void BuildCollapsed()
    {
        collapsedRoot = AvLay.Child(root, "Collapsed");

        collapsedHitFrame = AvFrame.Add(collapsedRoot, "Hit", default);
        collapsedHitFrame.Radius = 0f;
        collapsedHitFrame.Stroke = 0f;
        collapsedHitFrame.Bracket = 0f;
        collapsedHitFrame.Shadow = 0f;
        collapsedHitFrame.Shade = 0f;
        AvLay.Fill(collapsedHitFrame.rectTransform);
        AvHit headerHit = AvHit.On(collapsedHitFrame);
        headerHit.Cue = AvUiCue.Navigate;
        headerHit.Hover = on => { collapsedHover = on; PaintCollapsed(); };
        headerHit.Click = e => { if (e.button == PointerEventData.InputButton.Left) Fold(); };

        collapsedIcon = AvIcons.Make(collapsedRoot, AvIcon.Broadcast, 14f, Color.white);
        collapsedIcon.raycastTarget = false;

        collapsedStamp = AvText.Make(collapsedRoot, "Stamp", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(collapsedStamp, false);
        collapsedStamp.raycastTarget = false;

        collapsedMessage = AvText.Make(collapsedRoot, "Message", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(collapsedMessage, true);
        collapsedMessage.overflowMode = TextOverflowModes.Ellipsis;
        collapsedMessage.raycastTarget = false;

        collapsedBadge = AvFrame.Add(collapsedRoot, "Badge", default);
        collapsedBadge.Radius = 0f;
        collapsedBadge.Stroke = 0f;
        collapsedBadge.raycastTarget = false;
        collapsedBadgeText = AvText.Make(collapsedBadge.rectTransform, "Text", AvTextRole.DataSmall, "0", TextAlignmentOptions.Center);
        collapsedBadgeText.raycastTarget = false;
        AvText.Fit(collapsedBadgeText, false);

        collapsedFoldBtn = AvControl.Make(collapsedRoot, new AvControl.Spec("", Fold, AvButtonStyle.Quiet, AvIcon.ChevronUp));
        collapsedFoldBtn.Bracket = 0f;
        collapsedFoldBtn.Flat = true;
    }

    private static void BuildScrollList()
    {
        scrollHost = AvLay.Child(root, "ScrollHost");
        scrollView = new AvScrollView(scrollHost, withContent: true);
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
        if (scrollHost != null) scrollHost.gameObject.SetActive(!folded);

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
            for (int i = 0; i < rows.Count; i++) rows[i].Rect.gameObject.SetActive(false);
        }
        else
        {
            MfdChromeLay.Place(headerRoot, new Rect(0f, 0f, w, HeadH));
            MfdChromeLay.Place(titleIcon.rectTransform, new Rect(PadX, -(HeadH - 16f) * 0.5f, 16f, 16f));
            float foldX = w - 32f;
            MfdChromeLay.Place(foldBtn.Rect, new Rect(foldX, -(HeadH - 24f) * 0.5f, 24f, 24f));
            float segW = Mathf.Min(SegWidth, Mathf.Max(120f, w * .44f));
            float segX = foldX - 6f - segW;
            float titleX = PadX + 22f;
            float titleW = Mathf.Clamp(AvText.Width(titleLabel) + 2f, 32f, Mathf.Max(32f, segX - titleX - 34f));
            MfdChromeLay.Place(titleLabel.rectTransform, new Rect(titleX, 0f, titleW, HeadH));
            MfdChromeLay.Place(badgePill.rectTransform, new Rect(titleX + titleW + 5f, -(HeadH - 18f) * 0.5f, 26f, 18f));
            AvLay.Fill(badgeText.rectTransform);

            MfdChromeLay.Place(segWell.rectTransform, new Rect(segX, -(HeadH - SegHeight) * 0.5f, segW, SegHeight));
            float segItemW = (segW - 8f) / 3f;
            for (int i = 0; i < filterButtons.Length; i++)
                MfdChromeLay.Place(filterButtons[i].Rect, new Rect(2f + i * (segItemW + 2f), -2f, segItemW, SegHeight - 4f));

            float listY = HeadH + 2f;
            listHeight = Mathf.Max(1f, h - listY - 4f);
            MfdChromeLay.Place(scrollHost, new Rect(0f, -listY, w, listHeight));
            scrollView.Place(w, listHeight);
        }
    }

    private static void Restyle()
    {
        if (root == null) return;
        lastStyleGen = AvStyleHost.FuiGeneration;
        lastMotionGen = AvMotion.Revision;

        MfdChromeLay.PaintSurface(back);
        Color dim = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(1f);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color neutralBadge = select.WithAlpha(.12f);
        headerBand.Paint(AvInk.Surface, Color.clear);

        if (titleIcon != null) titleIcon.color = select;
        titleLabel.color = ink;
        badgePill.Paint(neutralBadge, Color.clear);
        badgeText.color = select;
        segWell.Paint(sunken, Color.clear);
        if (scrollView != null) scrollView.Restyle();

        for (int i = 0; i < filterButtons.Length; i++) PaintSeg(filterButtons[i]);
        if (foldBtn != null) foldBtn.Restyle();

        PaintCollapsed();
        collapsedStamp.color = dim;
        collapsedBadge.Paint(neutralBadge, Color.clear);
        collapsedBadgeText.color = select;
        if (collapsedFoldBtn != null) collapsedFoldBtn.Restyle();

        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Rect.gameObject.activeSelf) PaintRow(rows[i]);

        if (folded) Fill();
    }

    private static void PaintCollapsed()
    {
        if (collapsedHitFrame == null) return;
        Color hoverFill = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised).WithAlpha(0.4f);
        collapsedHitFrame.Paint(collapsedHover ? hoverFill : Color.clear, Color.clear);
    }

    private static void PaintRow(RowSlot slot)
    {
        Color dim = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color raised = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        Color toneColor = ToneColor(slot.Tone);
        bool toned = slot.Tone != AvState.Inert;

        slot.Back.Paint(slot.Hover && slot.HasPlace ? raised.WithAlpha(0.65f) : Color.clear, Color.clear);
        slot.Back.SetLeftBar(3f, toned ? toneColor : AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        slot.Stamp.color = dim;
        slot.Icon.color = toned ? toneColor : dim;
        slot.Message.color = slot.Important || (slot.Hover && slot.HasPlace) ? ink : dim;
        slot.Locate.color = slot.Hover ? select : dim;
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
            seg.Label.color = select;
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
        if (scrollView != null && scrollView.Content != null)
        {
            scrollView.Scroll.StopMovement();
            scrollView.Content.anchoredPosition = new Vector2(0f, 0f);
        }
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
        collapsedHover = false;
        if (scrollView != null) scrollView.Scroll.StopMovement();
        Apply();
        revision = int.MinValue;
        Fill();
        MfdRailPatch.ReLayoutNow();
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
        root = headerRoot = collapsedRoot = scrollHost = null;
        back = headerBand = badgePill = segWell = collapsedHitFrame = collapsedBadge = null;
        scrollView = null;
        titleIcon = titleLabel = badgeText = null;
        collapsedIcon = collapsedStamp = collapsedMessage = collapsedBadgeText = null;
        foldBtn = collapsedFoldBtn = null;
        for (int i = 0; i < filterButtons.Length; i++) filterButtons[i] = null;
        rows.Clear();
        folded = false;
        collapsedHover = false;
        filter = 0;
        Hidden = false;
        revision = int.MinValue;
        lastStyleGen = -1;
        lastMotionGen = -1;
        width = -1f;
        listHeight = 1f;
    }
}
