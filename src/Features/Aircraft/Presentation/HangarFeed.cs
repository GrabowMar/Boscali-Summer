using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Integrated compact feed pill in the top-right corner of the Hangar, replacing the raw vanilla MessageUI overlay.
internal sealed class HangarFeed
{
    private const float CollapsedHeight = 28f, QuietPillWidth = 132f, ExpandedHeight = 196f, RowHeight = 26f, RowGap = 2f;
    private const int MaxStored = 12, MaxVisibleRows = 6;

    private struct Entry
    {
        public bool IsKill;
        public string Text;
    }

    private sealed class Row
    {
        public RectTransform Rect;
        public Image Bar;
        public TMP_Text Label;
        public string RawText = "";
        public bool IsKill;
    }

    private readonly RectTransform root, listRoot;
    private readonly AvFrame frame, countBadge;
    private readonly AvHit hit;
    private readonly TMP_Text icon, preview, countText, chevron;
    private readonly Row[] rows = new Row[MaxVisibleRows];
    private readonly List<Entry> entries = new(MaxStored);
    private readonly List<string> msgScratch = new(8), killScratch = new(8);

    private int lastMsgHash, lastMsgLen, lastKillHash, lastKillLen;
    private float rightEdge, topY, maxWidth = HangarSortie.Width, lastPreviewW = -1f;
    private string lastHeader;
    private bool expanded, hovered, quietPill;
    private int unread, lastShownCount = -1;

    internal bool Expanded => expanded;

    public HangarFeed(HangarScreen screen, AvTicker ticker)
    {
        root = AvLay.Child(screen.Root, "Feed");
        frame = AvFrame.Add(root, "Frame", default);
        frame.Radius = 2f;
        frame.Stroke = 1f;
        frame.Shade = 0.04f;
        AvLay.Fill(frame.rectTransform);
        hit = AvHit.On(frame);
        hit.Cue = AvUiCue.Navigate;
        hit.Hover = on => { hovered = on; Restyle(); };
        hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) Toggle(); };

        icon = AvIcons.Make(root, AvIcon.Broadcast, 14f, Color.white);
        icon.raycastTarget = false;
        preview = AvText.Make(root, "Preview", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
        preview.raycastTarget = false;
        AvText.Fit(preview, false);
        countBadge = AvFrame.Add(root, "Count", default);
        countBadge.Radius = 2f;
        countBadge.Stroke = 1f;
        countBadge.Bracket = 0f;
        countBadge.raycastTarget = false;
        countText = AvText.Make(countBadge.rectTransform, "Num", AvTextRole.Micro, "", TextAlignmentOptions.Center);
        countText.raycastTarget = false;
        AvText.Fit(countText, false);
        AvLay.Fill(countText.rectTransform);
        chevron = AvIcons.Make(root, AvIcon.ChevronDown, 13f, Color.white);
        chevron.raycastTarget = false;

        listRoot = AvLay.Child(root, "Rows");
        for (int i = 0; i < MaxVisibleRows; i++)
        {
            RectTransform rowRt = AvLay.Child(listRoot, "Row" + i);
            Image bar = AvLay.Solid(rowRt, "Tone", Color.clear);
            bar.raycastTarget = false;
            TMP_Text lbl = AvText.Make(rowRt, "Text", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            lbl.raycastTarget = false;
            AvText.Fit(lbl, false);
            AvLay.Show(rowRt, false);
            rows[i] = new Row { Rect = rowRt, Bar = bar, Label = lbl };
        }
        AvLay.Show(listRoot, false);

        ticker.Register(new AvRestyleHook(Restyle));
        ticker.Add(-1, AvTickRate.Fast, Tick);
        Layout();
        Restyle();
    }

    public void Place(float freeRight, float top, float width)
    {
        rightEdge = freeRight + width;
        topY = top;
        maxWidth = width;
        Layout();
    }

    public void Collapse()
    {
        if (!expanded) return;
        expanded = false;
        Layout();
        Restyle();
    }

    private void Toggle()
    {
        expanded = !expanded;
        if (expanded) unread = 0;
        Layout();
        Restyle();
    }

    public void Tick()
    {
        MessageUI ui = SceneSingleton<MessageUI>.i;
        MessageFeed mFeed = ui != null ? ui.messageFeed : null;
        MessageFeed kFeed = ui != null ? ui.killFeed : null;
        bool mEmpty = mFeed == null || mFeed.NoText || mFeed._sb == null || mFeed._sb.Length == 0;
        bool kEmpty = kFeed == null || kFeed.NoText || kFeed._sb == null || kFeed._sb.Length == 0;
        int mLen = mEmpty ? 0 : mFeed._sb.Length;
        int kLen = kEmpty ? 0 : kFeed._sb.Length;
        int mHash = SbHash(mFeed != null ? mFeed._sb : null, mEmpty);
        int kHash = SbHash(kFeed != null ? kFeed._sb : null, kEmpty);
        if (mHash == lastMsgHash && mLen == lastMsgLen && kHash == lastKillHash && kLen == lastKillLen) return;

        int prevCount = entries.Count;
        string prevLatest = prevCount > 0 ? entries[prevCount - 1].Text : "";
        lastMsgHash = mHash;
        lastMsgLen = mLen;
        lastKillHash = kHash;
        lastKillLen = kLen;
        Rebuild(mEmpty ? "" : mFeed._sb.ToString(), kEmpty ? "" : kFeed._sb.ToString());
        if (!expanded && entries.Count > 0 && (entries.Count > prevCount || entries[entries.Count - 1].Text != prevLatest))
            unread = Mathf.Min(99, unread + 1);
        Layout();
        Restyle();
    }

    private static int SbHash(StringBuilder sb, bool empty)
    {
        if (empty || sb == null) return 0;
        int n = sb.Length;
        int h = 17 + n * 31;
        for (int i = 0; i < n; i++) h = unchecked(h * 31 + sb[i]);
        return h == 0 ? 1 : h;
    }

    private void Rebuild(string msgRaw, string killRaw)
    {
        ExtractLines(msgRaw, msgScratch);
        ExtractLines(killRaw, killScratch);
        entries.Clear();
        for (int i = 0; i < msgScratch.Count; i++) AddEntry(false, msgScratch[i]);
        for (int i = 0; i < killScratch.Count; i++) AddEntry(true, killScratch[i]);
    }

    private void AddEntry(bool isKill, string line)
    {
        if (entries.Count == MaxStored) entries.RemoveAt(0);
        entries.Add(new Entry { IsKill = isKill, Text = line });
    }

    private static void ExtractLines(string raw, List<string> into)
    {
        into.Clear();
        if (string.IsNullOrWhiteSpace(raw)) return;
        int start = 0;
        for (int i = 0; i <= raw.Length; i++)
        {
            if (i < raw.Length && raw[i] != '\n' && raw[i] != '\r') continue;
            if (i > start)
            {
                string cleaned = TextClean.Plain(raw.Substring(start, i - start));
                if (cleaned.Length > 0) into.Add(cleaned);
            }
            start = i + 1;
        }
    }

    private void Layout()
    {
        bool quiet = !expanded && entries.Count == 0;
        quietPill = quiet;
        float w = quiet ? Mathf.Min(QuietPillWidth, maxWidth) : maxWidth;
        float h = expanded ? ExpandedHeight : CollapsedHeight;
        AvLay.Place(root, rightEdge - w, topY, w, h);

        AvLay.Place(icon, 10f, 7f, 14f, 14f);
        AvLay.Show(chevron, !quiet);
        if (!quiet) AvLay.Place(chevron, w - 22f, 7f, 14f, 14f);

        bool showCount = entries.Count > 0 && !quiet;
        AvLay.Show(countBadge.rectTransform, showCount);
        float badgeW = 0f;
        if (showCount)
        {
            string label = (unread > 0 && !expanded ? unread : entries.Count).ToString();
            AvText.Set(countText, label);
            badgeW = Mathf.Max(20f, AvText.Width(countText) + 10f);
            AvLay.Place(countBadge.rectTransform, w - 26f - badgeW, 5f, badgeW, 18f);
        }

        float previewX = 30f;
        float previewW = Mathf.Max(24f, w - previewX - (quiet ? 10f : 32f + badgeW));
        AvLay.Place(preview, previewX, 4f, previewW, 20f);
        string rawHeader = expanded ? MfdStrings.Hangar.FeedTitle
            : entries.Count == 0 ? MfdStrings.Hangar.FeedQuiet
            : entries[entries.Count - 1].Text;
        if (Mathf.Abs(previewW - lastPreviewW) > 0.5f || lastHeader != rawHeader)
        {
            lastPreviewW = previewW;
            lastHeader = rawHeader;
            HangarCard.FitClip(preview, rawHeader, previewW);
        }
        AvIcons.Set(chevron, expanded ? AvIcon.ChevronUp : AvIcon.ChevronDown, 13f);
        AvTip.Set(root, expanded ? MfdStrings.Hangar.FeedCollapseTip : MfdStrings.Hangar.FeedExpandTip);

        AvLay.Show(listRoot, expanded);
        if (!expanded) return;
        AvLay.Place(listRoot, 0f, CollapsedHeight + 2f, w, h - CollapsedHeight - 6f);
        int shown = Mathf.Min(MaxVisibleRows, entries.Count);
        lastShownCount = shown;
        float rowW = w - 16f;
        for (int i = 0; i < MaxVisibleRows; i++)
        {
            Row row = rows[i];
            if (i >= shown) { AvLay.Show(row.Rect, false); continue; }
            Entry e = entries[entries.Count - shown + i];
            AvLay.Show(row.Rect, true);
            float y = 2f + i * (RowHeight + RowGap);
            AvLay.Place(row.Rect, 8f, y, rowW, RowHeight);
            AvLay.Place(row.Bar.rectTransform, 0f, 4f, 2f, RowHeight - 8f);
            float textW = Mathf.Max(24f, rowW - 12f);
            AvLay.Place(row.Label, 8f, 2f, textW, RowHeight - 4f);
            row.IsKill = e.IsKill;
            if (row.RawText != e.Text)
            {
                row.RawText = e.Text;
                HangarCard.FitClip(row.Label, e.Text, textW);
            }
            else
            {
                HangarCard.FitClip(row.Label, row.RawText, textW);
            }
        }
    }

    private void Restyle()
    {
        float alpha = Mathf.Clamp(AvConsoleLook.Opacity * (quietPill && !hovered ? 0.72f : 0.94f), 0.35f, 0.96f);
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.SurfaceSunken);
        frame.Paint(Color.Lerp(sunken, AvInk.Ground, 0.30f).WithAlpha(alpha), hovered ? AvInk.Select.WithAlpha(0.75f) : AvInk.Hairline.WithAlpha(quietPill ? 0.45f : 0.65f));
        Color accentBar = expanded || unread > 0 ? AvInk.Select : AvInk.Hairline.WithAlpha(quietPill ? 0.35f : 0.70f);
        frame.SetLeftBar(2f, accentBar);
        frame.SetTopSpecular(AvInk.Ink.WithAlpha(quietPill ? 0.03f : 0.06f));
        icon.color = expanded || unread > 0 ? AvInk.Select : AvInk.Muted;
        preview.color = expanded || entries.Count > 0 ? (hovered ? AvInk.Ink : AvInk.Dim) : AvInk.Muted;
        chevron.color = hovered ? AvInk.Select : AvInk.Dim;
        bool hot = unread > 0 && !expanded;
        countBadge.Paint(hot ? AvInk.Select.WithAlpha(0.18f) : AvInk.Raised.WithAlpha(0.55f),
            hot ? AvInk.Select.WithAlpha(0.75f) : AvInk.Hairline.WithAlpha(0.65f));
        countText.color = hot ? AvInk.Select : AvInk.Dim;
        for (int i = 0; i < lastShownCount && i < MaxVisibleRows; i++)
        {
            Row row = rows[i];
            row.Bar.color = row.IsKill ? AvInk.State(AvState.Caution).WithAlpha(0.85f) : AvInk.Hairline.WithAlpha(0.8f);
            row.Label.color = row.IsKill ? AvInk.Ink : AvInk.Dim;
        }
    }
}
