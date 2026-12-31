using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

// Scrollable tactical event feed below the docked console; collapsed header toggles open/shut.
internal static class MfdFieldLog
{
    private const float CollapsedH = 36f;
    private const float OpenH = 258f;
    private const float HeadH = 34f;
    private const float MinRowH = 23f;
    private const float RowGap = 1f;
    private const float PadX = 10f;
    private const float SegWidth = 232f;
    private const float SegHeight = 24f;
    private const float ScrollbarReserve = 14f;
    private const int MaxRows = 80;

    private static readonly string[] Filters = { MfdStrings.Map.LogAll, MfdStrings.Map.LogCombat, MfdStrings.Map.LogWire };

    private sealed class CachedEntry
    {
        public string Sentence;
        public AvState Tone;
        public float MeasuredWidth = -1f;
        public float MeasuredHeight;
        public int MeasuredStyleGen = -1;
    }

    private readonly struct RowPalette
    {
        public readonly Color Dim, Ink, Select, Raised, Hairline, Danger, Caution, Ready, Muted;

        public RowPalette(Color dim, Color ink, Color select, Color raised, Color hairline, Color danger, Color caution, Color ready, Color muted)
        {
            Dim = dim; Ink = ink; Select = select; Raised = raised; Hairline = hairline;
            Danger = danger; Caution = caution; Ready = ready; Muted = muted;
        }

        public Color ForTone(AvState tone) => tone switch
        {
            AvState.Danger => Danger,
            AvState.Caution => Caution,
            AvState.Ready => Ready,
            _ => Muted,
        };
    }

    private static readonly ConditionalWeakTable<TacticalLogEntry, CachedEntry> entryCache =
        new ConditionalWeakTable<TacticalLogEntry, CachedEntry>();

    private static CachedEntry GetCached(TacticalLogEntry entry)
    {
        if (entryCache.TryGetValue(entry, out CachedEntry cached)) return cached;
        cached = new CachedEntry
        {
            Sentence = FormatSentence(entry.Text),
            Tone = LogLine.Tone(entry.Text),
        };
        entryCache.Add(entry, cached);
        return cached;
    }

    private static string FormatSentence(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        string trimmed = text.Trim();
        return trimmed.Length > 1 ? char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1) : trimmed.ToUpperInvariant();
    }

    private static RowPalette ReadRowPalette() => new RowPalette(
        AvStyleHost.FuiColor("ink-dim", AvTheme.Dim),
        AvStyleHost.FuiColor("ink", AvTheme.TextPrimary),
        AvStyleHost.FuiColor("select", AvTheme.Accent),
        AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised),
        AvStyleHost.FuiColor("hairline", AvTheme.Hairline),
        AvStyleHost.FuiColor("danger", AvTheme.Alert),
        AvStyleHost.FuiColor("caution", AvTheme.Warning),
        AvStyleHost.FuiColor("ready", AvTheme.Friendly),
        AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled));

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
        public TacticalLogEntry BoundEntry;
        public AvIcon BoundIcon = (AvIcon)(-1);
        public bool BoundTipInit;
        public bool BoundTipHasPlace;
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
    private static Image topRule;
    private static AvFrame back, badgePill, segWell, collapsedHitFrame, collapsedBadge;
    private static AvEdgeFade bottomFade;
    private static AvScrollView scrollView;
    private static TMP_Text titleIcon, titleLabel, badgeText;
    private static TMP_Text collapsedIcon, collapsedStamp, collapsedMessage, collapsedBadgeText;
    private static AvControl foldBtn, collapsedFoldBtn;
    private static readonly SegButton[] filterButtons = new SegButton[3];
    private static readonly List<RowSlot> rows = new List<RowSlot>(MaxRows);

    private static bool folded = true;
    private static bool collapsedHover, collapsedThreat;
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
        Vector2 logPos = MfdLayout.TopLeftOf(columns.Log);
        if (Mathf.Abs(root.anchoredPosition.x - logPos.x) > 0.01f || Mathf.Abs(root.anchoredPosition.y - logPos.y) > 0.01f)
            root.anchoredPosition = logPos;
        bool wasActive = root.gameObject.activeSelf;
        if (!wasActive) root.gameObject.SetActive(true);
        AvBind.SiblingLast(root);

        float scale = Mathf.Max(1f, columns.PanelScale);
        var nextScale = new Vector3(scale, scale, 1f);
        if (root.localScale != nextScale) root.localScale = nextScale;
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
            CachedEntry chosenCached = null;
            for (int i = 0; i < total; i++)
            {
                TacticalLogEntry e = entries[i];
                if (!Passes(e)) continue;
                matched++;
                CachedEntry c = GetCached(e);
                if (chosen == null) { chosen = e; chosenCached = c; }
                else if (chosenCached.Tone == AvState.Inert && c.Tone != AvState.Inert)
                {
                    chosen = e;
                    chosenCached = c;
                }
            }
            if (chosen != null)
            {
                AvState tone = chosenCached.Tone;
                AvIcons.Set(collapsedIcon, IconFor(chosen.Category), 14f);
                AvBind.Color(collapsedIcon, ToneColor(tone));
                AvText.Set(collapsedStamp, chosen.Stamp);
                AvText.Set(collapsedMessage, chosenCached.Sentence);
                // Only a shot at the player fills the strip; other news keeps its colour on the sign.
                collapsedThreat = LogLine.Threat(chosen.Text);
                PaintCollapsed();
                AvBind.Color(collapsedMessage, collapsedThreat || tone != AvState.Inert
                    ? AvStyleHost.FuiColor("ink", AvTheme.TextPrimary)
                    : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim));
            }
            else
            {
                collapsedThreat = false;
                PaintCollapsed();
                AvIcons.Set(collapsedIcon, AvIcon.ListDetails, 14f);
                AvBind.Color(collapsedIcon, AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled));
                AvText.Set(collapsedStamp, MfdStrings.Chrome.EmptyStamp);
                AvText.Set(collapsedMessage, MfdStrings.Map.NoFeedEventsYet);
                AvBind.Color(collapsedMessage, AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled));
            }
            bool showBadge = matched > 0;
            AvBind.Active(collapsedBadge, showBadge);
            if (showBadge) AvText.Set(collapsedBadgeText, AvNum.Fixed(matched, 0));
            return;
        }

        if (scrollView == null) return;

        RowPalette pal = ReadRowPalette();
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
            CachedEntry cached = GetCached(e);
            AvState tone = cached.Tone;
            AvBind.Active(slot.Rect, true);
            slot.Tone = tone;
            slot.Important = tone != AvState.Inert || shown == 0;
            slot.HasPlace = e.HasPlace;
            slot.WorldX = e.X;
            slot.WorldZ = e.Z;
            slot.Hit.Interactable = e.HasPlace;
            slot.Hit.Cue = e.HasPlace ? AvUiCue.Navigate : AvUiCue.Press;
            if (!slot.BoundTipInit || slot.BoundTipHasPlace != e.HasPlace)
            {
                slot.BoundTipInit = true;
                slot.BoundTipHasPlace = e.HasPlace;
                AvTip.Set(slot.Rect, e.HasPlace ? MfdStrings.Chrome.LogFocusEventTip : "");
            }
            if (!ReferenceEquals(slot.BoundEntry, e))
            {
                slot.BoundEntry = e;
                AvIcon icon = IconFor(e.Category);
                if (slot.BoundIcon != icon)
                {
                    slot.BoundIcon = icon;
                    AvIcons.Set(slot.Icon, icon, 14f);
                }
                AvText.Set(slot.Stamp, e.Stamp);
                AvText.Set(slot.Message, cached.Sentence);
            }
            AvBind.Active(slot.Locate, e.HasPlace);
            if (!e.HasPlace) slot.Hover = false;

            float rowH = LayoutRow(slot, rowW, y, cached);
            PaintRow(slot, pal);
            y += rowH + RowGap;
            shown++;
        }

        if (matched == 0)
        {
            RowSlot first = EnsureRow(0);
            AvBind.Active(first.Rect, true);
            first.BoundEntry = null;
            first.Tone = AvState.Inert;
            first.Important = false;
            first.HasPlace = false;
            first.Hover = false;
            first.Hit.Interactable = false;
            if (!first.BoundTipInit || first.BoundTipHasPlace)
            {
                first.BoundTipInit = true;
                first.BoundTipHasPlace = false;
                AvTip.Set(first.Rect, "");
            }
            if (first.BoundIcon != AvIcon.Broadcast)
            {
                first.BoundIcon = AvIcon.Broadcast;
                AvIcons.Set(first.Icon, AvIcon.Broadcast, 14f);
            }
            AvText.Set(first.Stamp, MfdStrings.Chrome.EmptyStamp);
            AvText.Set(first.Message, filter == 0
                ? MfdStrings.Map.NoEventsYet
                : filter == 1
                    ? MfdStrings.Map.NoCombatEventsYet
                    : MfdStrings.Map.NoTheaterNewsYet);
            AvBind.Active(first.Locate, false);

            float rowH = LayoutRow(first, rowW, y, null);
            PaintRow(first, pal);
            y += rowH + RowGap;
            shown = 1;
        }

        for (int i = shown; i < rows.Count; i++)
            AvBind.Active(rows[i].Rect, false);

        float contentH = Mathf.Max(listHeight, y);
        RectTransform content = scrollView.Content;
        float maxScroll = Mathf.Max(0f, contentH - listHeight);
        float offset = Mathf.Clamp(content.anchoredPosition.y, 0f, maxScroll);
        var topLeft = new Vector2(0f, 1f);
        if (content.anchorMin != topLeft) content.anchorMin = topLeft;
        if (content.anchorMax != topLeft) content.anchorMax = topLeft;
        if (content.pivot != topLeft) content.pivot = topLeft;
        if (Mathf.Abs(content.sizeDelta.x - w) > 0.01f || Mathf.Abs(content.sizeDelta.y - contentH) > 0.01f)
            content.sizeDelta = new Vector2(w, contentH);
        if (Mathf.Abs(content.anchoredPosition.x) > 0.01f || Mathf.Abs(content.anchoredPosition.y - offset) > 0.01f)
            content.anchoredPosition = new Vector2(0f, offset);
        scrollView.Scroll.vertical = contentH > listHeight + 0.5f;
        if (bottomFade != null)
        {
            AvBind.Active(bottomFade, scrollView.Scroll.vertical);
            bottomFade.transform.SetAsLastSibling();
        }

        bool showOpenBadge = matched > 0;
        AvBind.Active(badgePill, showOpenBadge);
        if (showOpenBadge) AvText.Set(badgeText, AvNum.Fixed(matched, 0));
    }

    private static float LayoutRow(RowSlot slot, float rowW, float y, CachedEntry cached)
    {
        const float iconX = 11f;
        const float stampX = 29f;
        const float stampW = 40f;
        const float msgX = 72f;
        float rightPad = slot.HasPlace ? 22f : 8f;
        float msgW = Mathf.Max(40f, rowW - msgX - rightPad);
        float textH;
        if (cached != null && cached.MeasuredStyleGen == lastStyleGen && Mathf.Abs(cached.MeasuredWidth - msgW) < 0.05f)
        {
            textH = cached.MeasuredHeight;
        }
        else
        {
            textH = AvText.Height(slot.Message, msgW);
            if (cached != null)
            {
                cached.MeasuredWidth = msgW;
                cached.MeasuredHeight = textH;
                cached.MeasuredStyleGen = lastStyleGen;
            }
        }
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

    private static bool Urgent(AvState tone) => tone == AvState.Danger || tone == AvState.Caution;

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
        topRule = AvLay.Solid(root, "TopRule", Color.clear);
        topRule.raycastTarget = false;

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
        titleIcon = AvIcons.Make(headerRoot, AvIcon.Broadcast, 18f, Color.white);
        titleIcon.raycastTarget = false;

        titleLabel = AvText.Make(headerRoot, "Title", AvTextRole.Title, MfdStrings.Map.EventLog, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(titleLabel, false);
        titleLabel.overflowMode = TextOverflowModes.Ellipsis;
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
            AvTip.Set(btnRt, i == 0 ? MfdStrings.Chrome.LogFilterAllTip : i == 1 ? MfdStrings.Chrome.LogFilterCombatTip : MfdStrings.Chrome.LogFilterWireTip);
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
        AvTip.Set(foldBtn.Rect, MfdStrings.Chrome.LogCollapseTip);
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
        AvTip.Set(collapsedFoldBtn.Rect, MfdStrings.Chrome.LogExpandTip);
    }

    private static void BuildScrollList()
    {
        scrollHost = AvLay.Child(root, "ScrollHost");
        scrollView = new AvScrollView(scrollHost, withContent: true);
        bottomFade = AvEdgeFade.Add(scrollHost, "BottomFade", AvFadeEdge.Bottom);
        bottomFade.gameObject.SetActive(false);
    }

    private static void Apply()
    {
        if (root == null) return;
        float w = width > 0f ? width : AvTokens.PanelWidth;
        float h = Height;
        root.sizeDelta = new Vector2(w, h);
        AvLay.Fill(back.rectTransform);
        MfdChromeLay.Place(topRule.rectTransform, new Rect(14f, 0f, w - 28f, 1f));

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
            float foldX = w - 34f;
            MfdChromeLay.Place(foldBtn.Rect, new Rect(foldX, -(HeadH - 24f) * 0.5f, 24f, 24f));
            float segW = Mathf.Min(SegWidth, Mathf.Max(120f, w * .46f));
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
            listHeight = Mathf.Max(1f, h - listY - 6f);
            MfdChromeLay.Place(scrollHost, new Rect(0f, -listY, w, listHeight));
            scrollView.Place(w, listHeight);
            if (bottomFade != null)
                MfdChromeLay.Place(bottomFade.rectTransform, new Rect(0f, -(listHeight - 14f), Mathf.Max(1f, w - ScrollbarReserve), 14f));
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
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        topRule.color = AvInk.Hairline.WithAlpha(.6f);

        if (titleIcon != null) titleIcon.color = ink;
        titleLabel.color = ink;
        badgePill.Paint(Color.clear, Color.clear);
        badgeText.color = dim;
        segWell.Paint(Color.clear, Color.clear);
        if (bottomFade != null) bottomFade.Paint(AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert));
        if (scrollView != null) scrollView.Restyle();

        for (int i = 0; i < filterButtons.Length; i++) PaintSeg(filterButtons[i]);
        if (foldBtn != null) foldBtn.Restyle();

        PaintCollapsed();
        collapsedStamp.color = dim;
        collapsedBadge.Paint(Color.clear, Color.clear);
        collapsedBadgeText.color = dim;
        if (collapsedFoldBtn != null) collapsedFoldBtn.Restyle();

        RowPalette rowPal = ReadRowPalette();
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Rect.gameObject.activeSelf) PaintRow(rows[i], rowPal);

        if (folded) Fill();
    }

    private static void PaintCollapsed()
    {
        if (collapsedHitFrame == null) return;
        Color hoverFill = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised).WithAlpha(0.4f);
        // A deep red under light text: thin dark letters wash out on the bright one.
        Color fill = collapsedThreat ? Color.Lerp(AvStyleHost.FuiColor("danger", AvTheme.Alert), AvInk.Ground, .5f) : collapsedHover ? hoverFill : Color.clear;
        collapsedHitFrame.Paint(fill, Color.clear);
        if (!collapsedThreat) return;
        collapsedIcon.color = collapsedStamp.color = collapsedBadgeText.color = AvInk.Ink;
    }

    private static void PaintRow(RowSlot slot) => PaintRow(slot, ReadRowPalette());

    private static void PaintRow(RowSlot slot, RowPalette pal)
    {
        Color toneColor = pal.ForTone(slot.Tone);
        bool toned = slot.Tone != AvState.Inert;

        slot.Back.Paint(slot.Hover && slot.HasPlace ? pal.Raised.WithAlpha(0.65f) : Color.clear, Color.clear);
        AvBind.Color(slot.Stamp, pal.Dim);
        AvBind.Color(slot.Icon, toned ? toneColor : pal.Dim);
        AvBind.Color(slot.Message, Urgent(slot.Tone) ? toneColor : slot.Important || (slot.Hover && slot.HasPlace) ? pal.Ink : pal.Dim);
        AvBind.Color(slot.Locate, slot.Hover ? pal.Select : pal.Dim);
    }

    private static void PaintSeg(SegButton seg)
    {
        if (seg == null) return;
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color dim = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        Color hoverFill = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);

        if (seg.Active)
        {
            seg.Frame.Paint(select.WithAlpha(0.07f), Color.clear);
            seg.Frame.SetBottomBar(2f, ink);
            seg.Label.color = ink;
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
        back = badgePill = segWell = collapsedHitFrame = collapsedBadge = null;
        bottomFade = null;
        scrollView = null;
        topRule = null;
        titleIcon = titleLabel = badgeText = null;
        collapsedIcon = collapsedStamp = collapsedMessage = collapsedBadgeText = null;
        foldBtn = collapsedFoldBtn = null;
        for (int i = 0; i < filterButtons.Length; i++) filterButtons[i] = null;
        rows.Clear();
        folded = true;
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
