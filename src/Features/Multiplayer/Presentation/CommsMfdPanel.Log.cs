using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

internal sealed partial class CommsMfdPanel
{
    private const int PlayerRows = 10;
    private const int FeedRows = 5;

    private AvSection feedSection;
    private AvNote feedEmpty;
    private AvPagedStack<AvRow> feedStack;
    private AvField composeField;
    private readonly List<CommsFeedLine> visibleFeed = new List<CommsFeedLine>(CommsClientState.MaxFeed);
    private int feedRevision = -1;

    private AvSection playersSection;
    private AvNote rosterEmpty;
    private AvPagedStack<AvRow> roster;
    private readonly AvControl[] playerMutes = new AvControl[PlayerRows];
    private readonly ulong[] playerIds = new ulong[PlayerRows];
    private readonly List<KeyValuePair<ulong, string>> seenStations = new List<KeyValuePair<ulong, string>>(PlayerRows);
    private int rosterRevision = -1;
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
        rosterRevision = -1;
        Array.Clear(playerIds, 0, playerIds.Length);
        Array.Clear(playerMutes, 0, playerMutes.Length);
    }

    private void BuildNetPage(AvFlow page)
    {
        AvCard feedCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "TACTICAL TRAFFIC LOG"));
        AvFlow ff = feedCard.Flow;
        feedSection = ff.Section(AvIcon.ListDetails, "TRAFFIC FEED", "TEAM & ALL");
        feedEmpty = ff.Add(new AvNote(ff.Content, "No tactical traffic heard on this net yet."));
        feedStack = ff.Add(new AvPagedStack<AvRow>(ff.Content, ff.Ticker, FeedRows,
            AvGridTokens.Gap, MakeFeedRow, BindFeedRow, "Traffic"));
        feedStack.SetShown(false);

        composeField = new AvField(ff.Content, "MAP LABEL · TYPE & PLACE…", CommsText.MaxLabel, SubmitComposeLabel);
        Tip(composeField, "Type a short map label (up to " + CommsText.MaxLabel + " chars), then press PIN LABEL and right-click the map.");
        var pinRow = new AvButtons(ff.Content, new[] { new AvControl.Spec("PIN LABEL", SubmitComposeLabel, AvButtonStyle.Primary, AvIcon.MapPin) });
        pinRow.Controls[0].Help = "Arm this map label, then right-click the map to place it on your selected audience net.";
        ff.Row(composeField, pinRow);

        AvCard stationsCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "STATIONS ON NET"));
        AvFlow sf = stationsCard.Flow;
        playersSection = sf.Section(AvIcon.UsersGroup, "STATIONS HEARD");
        rosterEmpty = sf.Add(new AvNote(sf.Content, "No other stations heard yet."));
        roster = sf.Add(new AvPagedStack<AvRow>(sf.Content, sf.Ticker, PlayerRows,
            AvGridTokens.Gap, MakeStation, BindStation, "Stations"));
        roster.SetShown(false);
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

    private AvRow MakeStation(RectTransform parent, int slot)
    {
        var row = new AvRow(parent);
        playerMutes[slot] = row.AddTrailing(new AvControl.Spec("MUTE", () =>
        {
            if (playerIds[slot] == 0 || comms == null) return;
            comms.State.ToggleMute(playerIds[slot]);
            RefreshLog();
        }, AvButtonStyle.Toggle));
        return row;
    }

    private void BindStation(int index, AvRow row)
    {
        KeyValuePair<ulong, string> station = seenStations[index];
        bool muted = comms.State.IsMuted(station.Key);
        int slot = index % PlayerRows;
        playerIds[slot] = station.Key;
        row.Set(station.Value, "", muted ? "MUTED" : "", muted ? AvState.Inert : AvState.Info);
        AvControl control = playerMutes[slot];
        control.Label = muted ? "UNMUTE" : "MUTE";
        control.Latched = muted;
        control.Help = muted
            ? "Show this station’s marks and calls again."
            : "Hide this station’s marks and calls on your screen.";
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
            feedSection.SetCaption(visibleFeed.Count == 0 ? "NO TRAFFIC" : AvNum.Fixed(visibleFeed.Count, 0) + " ENTRIES");
        }

        int others = state.Seen.Count - (state.Seen.ContainsKey(comms.LocalId) ? 1 : 0);

        if (rosterOwner == comms.LocalId && rosterRevision == state.Revision && seenStations.Count == others)
        {
            bool unchanged = true;
            foreach (var station in seenStations)
                if (!state.Seen.TryGetValue(station.Key, out string name) || name != station.Value)
                { unchanged = false; break; }
            if (unchanged) return;
        }

        rosterOwner = comms.LocalId;
        rosterRevision = state.Revision;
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
        playersSection.SetCaption(others == 0 ? "" : AvNum.Fixed(others, 0) +
            (others == 1 ? " PLAYER" : " PLAYERS") + (muted > 0 ? " · " + AvNum.Fixed(muted, 0) + " MUTED" : ""));
    }
}
