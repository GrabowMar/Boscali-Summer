using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

internal sealed partial class CommsMfdPanel
{
    private const int PlayerRows = 10;
    private const int FeedRows = 6;

    private AvSection feedSection;
    private FeedEmptyCard feedEmpty;
    private AvPagedStack<AvRow> feedStack;
    private AvField composeField;
    private readonly List<CommsFeedLine> visibleFeed = new List<CommsFeedLine>(CommsClientState.MaxFeed);
    private int feedRevision = -1;

    private AvSection playersSection;
    private StationsEmptyCard rosterEmpty;
    private AvPagedStack<StationRow> roster;
    private readonly AvControl[] playerMutes = new AvControl[PlayerRows];
    private readonly ulong[] playerIds = new ulong[PlayerRows];
    private readonly List<KeyValuePair<ulong, string>> seenStations = new List<KeyValuePair<ulong, string>>(PlayerRows);
    private readonly Dictionary<ulong, string> lastCallByAuthor = new Dictionary<ulong, string>(16);
    private int rosterRevision = -1;
    private int feedCount = -1;
    private ulong rosterOwner;

    private void ResetLog()
    {
        feedSection = null;
        feedEmpty = null;
        feedStack = null;
        composeField = null;
        visibleFeed.Clear();
        feedRevision = -1;

        playersSection = null;
        rosterEmpty = null;
        roster = null;
        seenStations.Clear();
        lastCallByAuthor.Clear();
        rosterRevision = -1;
        feedCount = -1;
        Array.Clear(playerIds, 0, playerIds.Length);
        Array.Clear(playerMutes, 0, playerMutes.Length);
    }

    private void BuildNetPage(AvFlow page)
    {
        playersSection = page.Section(AvIcon.UsersGroup, "Stations heard", "mute hides a player on your screen only");
        rosterEmpty = page.Add(new StationsEmptyCard(page.Content));
        rosterEmpty.Set(comms != null && comms.Online, comms != null && comms.IsHost, comms != null && comms.HostSilent);
        roster = page.Add(new AvPagedStack<StationRow>(page.Content, page.Ticker, PlayerRows,
            0f, MakeStation, BindStation, "Stations"));
        roster.SetShown(false);
    }

    private void BuildLogPage(AvFlow page)
    {
        feedSection = page.Section(AvIcon.ListDetails, "Traffic feed", "team & all");
        feedEmpty = page.Add(new FeedEmptyCard(page.Content));
        feedStack = page.Add(new AvPagedStack<AvRow>(page.Content, page.Ticker, FeedRows,
            AvGridTokens.Gap, MakeFeedRow, BindFeedRow, "Traffic"));
        feedStack.SetShown(false);

        page.Section(AvIcon.MapPin, "Map label", "type & right-click the map");
        var composeCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
        AvFlow cf = composeCard.Flow;
        composeField = new AvField(cf.Content, "Map label · type & place…", CommsText.MaxLabel, SubmitComposeLabel);
        Tip(composeField, "Type a short map label (up to " + CommsText.MaxLabel + " chars), then press Pin label and right-click the map.");
        AvControl pinBtn = AvControl.Make(cf.Content, new AvControl.Spec("Pin label", SubmitComposeLabel, AvButtonStyle.Primary, AvIcon.MapPin));
        pinBtn.Help = "Arm this map label, then right-click the map to place it on your selected audience net.";
        cf.Add(new ComposeRowPart(cf.Content, composeField, pinBtn));
    }

    private void SubmitComposeLabel() => SubmitComposeLabel(composeField != null ? composeField.Text : "");

    private void SubmitComposeLabel(string text)
    {
        if (comms == null) return;
        comms.LabelText = text ?? "";
        if (labelField != null && labelField.Text != comms.LabelText) labelField.Text = comms.LabelText;
        comms.SetTool(CommsTool.Label);
        RefreshSoon();
    }

    private AvRow MakeFeedRow(RectTransform parent, int slot) => new AvRow(parent);

    private void BindFeedRow(int index, AvRow row)
    {
        CommsFeedLine line = visibleFeed[index];
        string ch = line.Channel == CommsChannel.All ? "[ALL] " : "";
        string header = ch + (line.AuthorName ?? "PILOT");
        string tag = line.Kind == CommsFeedKind.System ? "SYS" : line.HasPosition ? "PING" : "CALL";
        row.Set(header, line.Text ?? "", tag, FeedState(line.Tone));
        row.Help = line.HasPosition
            ? header + ": " + line.Text + ". Map mark at " + CommsText.Grid(line.X, line.Z) + "."
            : header + ": " + line.Text + ".";
    }

    private static AvState FeedState(CommsTone tone)
    {
        switch (tone)
        {
            case CommsTone.Danger: return AvState.Danger;
            case CommsTone.Caution: return AvState.Caution;
            case CommsTone.Friendly: return AvState.Ready;
            default: return AvState.Info;
        }
    }

    private StationRow MakeStation(RectTransform parent, int slot)
    {
        var row = new StationRow(parent, () =>
        {
            if (playerIds[slot] == 0 || comms == null) return;
            comms.State.ToggleMute(playerIds[slot]);
            RefreshLog();
        });
        playerMutes[slot] = row.MuteButton;
        return row;
    }

    private void BindStation(int index, StationRow row)
    {
        KeyValuePair<ulong, string> station = seenStations[index];
        bool muted = comms.State.IsMuted(station.Key);
        int slot = index % PlayerRows;
        playerIds[slot] = station.Key;
        bool lastRow = index == seenStations.Count - 1 || (index % PlayerRows) == PlayerRows - 1;
        string subText = muted
            ? "Muted"
            : lastCallByAuthor.TryGetValue(station.Key, out string lastCall) ? lastCall : "No calls yet";
        row.Set(station.Value, subText, muted, !lastRow);
    }

    private void RefreshLog()
    {
        if (roster == null || comms == null) return;
        CommsClientState state = comms.State;

        if (feedStack != null && feedRevision != state.Revision)
        {
            feedRevision = state.Revision;
            visibleFeed.Clear();
            IReadOnlyList<CommsFeedLine> feed = state.Feed;
            for (int i = feed.Count - 1; i >= 0; i--)
            {
                CommsFeedLine entry = feed[i];
                if (state.IsMuted(entry.Author)) continue;
                visibleFeed.Add(entry);
            }
            feedStack.SetCount(visibleFeed.Count);
            feedStack.SetShown(visibleFeed.Count > 0);
            feedEmpty.SetShown(visibleFeed.Count == 0);
            feedSection.SetCaption(visibleFeed.Count == 0 ? "no traffic" : AvNum.Fixed(visibleFeed.Count, 0) + " entries");
        }

        int others = state.Seen.Count - (state.Seen.ContainsKey(comms.LocalId) ? 1 : 0);
        int currentFeedCount = state.Feed.Count;
        rosterEmpty?.Set(comms.Online, comms.IsHost, comms.HostSilent);

        if (rosterOwner == comms.LocalId && rosterRevision == state.Revision &&
            feedCount == currentFeedCount && seenStations.Count == others)
        {
            bool unchanged = true;
            foreach (var station in seenStations)
                if (!state.Seen.TryGetValue(station.Key, out string name) || name != station.Value)
                { unchanged = false; break; }
            if (unchanged) return;
        }

        rosterOwner = comms.LocalId;
        rosterRevision = state.Revision;
        feedCount = currentFeedCount;
        RebuildLastCalls(state.Feed, Time.unscaledTime);

        seenStations.Clear();
        int muted = 0;
        foreach (var station in state.Seen)
        {
            if (station.Key == comms.LocalId) continue;
            seenStations.Add(station);
            if (state.IsMuted(station.Key)) muted++;
        }
        seenStations.Sort((a, b) =>
        {
            int byName = StringComparer.OrdinalIgnoreCase.Compare(a.Value, b.Value);
            return byName != 0 ? byName : a.Key.CompareTo(b.Key);
        });

        Array.Clear(playerIds, 0, playerIds.Length);
        roster.SetCount(others);
        roster.SetShown(others > 0);
        rosterEmpty.SetShown(others == 0);
        playersSection.SetCaption(others == 0
            ? "mute hides a player on your screen only"
            : AvNum.Fixed(others, 0) + (others == 1 ? " station" : " stations") +
              (muted > 0 ? " · " + AvNum.Fixed(muted, 0) + " muted" : ""));
    }

    private void RebuildLastCalls(IReadOnlyList<CommsFeedLine> feed, float now)
    {
        lastCallByAuthor.Clear();
        if (feed == null) return;
        for (int i = feed.Count - 1; i >= 0; i--)
        {
            CommsFeedLine line = feed[i];
            if (line == null || line.Author == 0UL || lastCallByAuthor.ContainsKey(line.Author)) continue;
            string text = line.Text ?? "";
            int dot = text.IndexOf(" · ", StringComparison.Ordinal);
            if (dot > 0) text = text.Substring(0, dot);
            float age = Mathf.Max(0f, now - line.Time);
            string ageText = age < 60f ? Mathf.RoundToInt(age) + " s ago" : Mathf.RoundToInt(age / 60f) + " min ago";
            lastCallByAuthor[line.Author] = text + " · " + ageText;
        }
    }

    private sealed class StationRow : AvPart
    {
        private const float RowH = 44f, PadL = 12f, PadR = 10f, BtnW = 68f, BtnH = 26f;
        private readonly AvFrame back, sideFrame;
        private readonly Image divider;
        private readonly TMP_Text callsign, sub;
        private bool isMuted, hasDivider = true;
        private int styledGen = -1;
        private bool styledMuted;

        public AvControl MuteButton { get; }

        public StationRow(RectTransform parent, Action onMute)
        {
            Rect = AvLay.Child(parent, "StationRow");
            back = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
            back.Radius = 0f;
            AvLay.Fill(back.rectTransform);

            sideFrame = AvLay.Framed(Rect, "SideFrame", default, Color.clear, Color.clear, 1.5f);
            sideFrame.Fill = false;
            sideFrame.Radius = 1f;

            callsign = AvText.Make(Rect, "Name", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(callsign, false);
            sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(sub, false);

            MuteButton = AvControl.Make(Rect, new AvControl.Spec("MUTE", onMute, AvButtonStyle.Default));
            MuteButton.SingleLine();

            divider = AvLay.Solid(Rect, "Divider", Color.clear);
            Restyle();
        }

        public void Set(string playerName, string lastCall, bool muted, bool showDivider)
        {
            AvText.Set(callsign, playerName);
            AvText.Set(sub, lastCall);
            isMuted = muted;
            hasDivider = showDivider;
            divider.enabled = showDivider;
            MuteButton.Label = muted ? "UNMUTE" : "MUTE";
            MuteButton.SetStyle(muted ? AvButtonStyle.Quiet : AvButtonStyle.Default);
            MuteButton.Help = muted
                ? "Show this station’s marks and calls again."
                : "Hide this station’s marks and calls on your screen.";
            Restyle();
        }

        public override float Measure(float width) => RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(sideFrame.rectTransform, PadL, (s.H - 9f) * 0.5f, 13f, 9f);
            float tx = PadL + 13f + 12f;
            float tw = Mathf.Max(20f, s.W - tx - BtnW - PadR - 8f);
            AvLay.Place(callsign.rectTransform, tx, 6f, tw, 18f);
            AvLay.Place(sub.rectTransform, tx, 24f, tw, 15f);
            AvLay.Place(MuteButton.Rect, s.W - PadR - BtnW, (s.H - BtnH) * 0.5f, BtnW, BtnH);
            AvLay.Place(divider.rectTransform, 0f, s.H - 1f, s.W, 1f);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen && isMuted == styledMuted)
            {
                divider.enabled = hasDivider;
                return;
            }
            styledGen = gen;
            styledMuted = isMuted;

            back.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear);
            Color sideColor = isMuted ? AvInk.Muted : AvStyleHost.FuiColor("info", AvTheme.RailInfo);
            sideFrame.Paint(Color.clear, sideColor);
            callsign.color = isMuted ? AvInk.Muted : AvInk.Ink;
            sub.color = isMuted ? AvInk.Muted : AvInk.Dim;
            divider.color = AvInk.Hairline;
            divider.enabled = hasDivider;
            MuteButton.Restyle();
        }
    }

    private sealed class FeedEmptyCard : AvPart
    {
        private const float PadX = 12f, PadY = 10f, IconSz = 16f;
        private readonly AvFrame frame;
        private readonly TMP_Text icon, readout, detail;
        private int styledGen = -1;

        public FeedEmptyCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "FeedEmptyCard");
            frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 1f);
            frame.Radius = 4f;
            AvLay.Fill(frame.rectTransform);
            icon = AvIcons.Make(Rect, AvIcon.Broadcast, IconSz, Color.white);
            readout = AvText.Make(Rect, "Readout", AvTextRole.Micro, "[NET // LISTENING ON CHANNEL]", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(readout, false);
            detail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall, "No tactical traffic heard on this net yet.", TextAlignmentOptions.TopLeft, true);
            Restyle();
        }

        public override float Measure(float width)
        {
            float tx = PadX + IconSz + 10f;
            float tw = Mathf.Max(80f, width - tx - PadX);
            return Mathf.Max(52f, 2f * PadY + 15f + 2f + AvText.Height(detail, tw));
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float tx = PadX + IconSz + 10f;
            float tw = Mathf.Max(80f, s.W - tx - PadX);
            float dh = AvText.Height(detail, tw);
            float top = (s.H - (17f + dh)) * 0.5f;
            AvLay.Place(icon.rectTransform, PadX, (s.H - IconSz) * 0.5f, IconSz, IconSz);
            AvLay.Place(readout.rectTransform, tx, top, tw, 15f);
            AvLay.Place(detail.rectTransform, tx, top + 17f, tw, dh);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen) return;
            styledGen = gen;
            Color info = AvInk.State(AvState.Info);
            frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), AvInk.Hairline.WithAlpha(0.45f));
            frame.SetBracket(3.5f, info.WithAlpha(0.42f));
            icon.color = info;
            readout.color = info;
            detail.color = AvInk.Dim;
        }
    }

    private sealed class ComposeRowPart : AvPart
    {
        private const float BtnW = 116f, Gap = 8f, H = 32f;
        private readonly AvField field;
        private readonly AvControl button;

        public ComposeRowPart(RectTransform parent, AvField field, AvControl button)
        {
            this.field = field;
            this.button = button;
            Rect = AvLay.Child(parent, "ComposeRow");
            field.Rect.SetParent(Rect, false);
            button.Rect.SetParent(Rect, false);
        }

        public override float Measure(float width) => H;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float bw = Mathf.Min(BtnW, s.W * 0.38f);
            float fw = Mathf.Max(80f, s.W - bw - Gap);
            field.Place(new AvSlot(0f, 0f, fw, s.H));
            AvLay.Place(button.Rect, fw + Gap, 0f, bw, s.H);
        }

        public override void Restyle()
        {
            field.Restyle();
            button.Restyle();
        }
    }
}
