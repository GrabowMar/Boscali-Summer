using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Radio.Domain;
using BoscaliSummer.Features.Radio.Runtime;

namespace BoscaliSummer.Features.Radio.Presentation;

internal sealed class RadioMfdPanel : MfdPage
{
    private const int TabReceiver = 0, TabDeck = 1, TabChannels = 2, PresetRows = 6, DeckPageSize = 10;
    private const float ListRowHeight = 33f, ActivitySeconds = 3f, VolumeStep = .1f;
    private const string PlayTip = "Play or pause the selected track.";
    private const string PlayNoLibraryTip = "Add MP3, OGG or WAV music, then press RESCAN.";
    private const string PlayNoTracksTip = "This folder has no tracks.";
    private const string FolderPreviousTip = "Previous music folder.", FolderNextTip = "Next music folder.";
    private const string FirstFolderTip = "First folder.", LastFolderTip = "Last folder.";
    private const string OpenFolderTip = "Open the local MP3/OGG/WAV music folder.";
    private const string RescanTip = "Stop music and rescan the local library.";
    private static readonly string[] DensityNames = { "MINIMAL", "STANDARD", "FULL" };

    private sealed class DeckTrackRow
    {
        public int Index;
        public string Number;
        public string Title;
        public bool Active;
        public float Progress;
    }

    private readonly RadioManager manager;
    private RadioOnAirPart onAirPart;
    private RadioStripPart dialStrip, deckStrip, militaryStrip;
    private AvStatRow receiverStats, deckStats, channelStats;
    private AvKeyHeader volumeHeader, presetHeader, folderHeader;
    private readonly AvRow[] stationRows = new AvRow[PresetRows];
    private AvRow nowRow;
    private AvHazardBar deckBar;
    private AvAlert emptyAlert, commsOffAlert;
    private AvTable<DeckTrackRow> trackTable;
    private readonly List<DeckTrackRow> deckRowBuffer = new List<DeckTrackRow>(32);
    private readonly RadioStripPart[] channelRows = new RadioStripPart[(int)ChatterChannel.Enemy + 1];
    private AvSegmented density;
    private bool deckHadFolders = true;
    private int presetShown = PresetRows, stationPage, iconRevision = -1;
    private float cachedPresetViewport = -1f, cachedPresetWidth = -1f;
    private int cachedDeckFolder = -1, cachedDeckCount = -1, cachedDeckRevision = -1, cachedDeckActive = -2, cachedDeckPercent = -2;
    private AvConsole subscribedConsole;
    private readonly long[] stationKey = new long[PresetRows];

    public RadioMfdPanel(RadioManager radio)
        : base(MfdSlots.Rad, "RADIO", "BoscaliRadio.Screen", false, MfdMount.Wrap,
            (AvIcon.Radio, "BROADCAST"), (AvIcon.Music, "MUSIC"), (AvIcon.Antenna, "CHANNELS"))
    {
        Rail = new MfdRailInfo("RADIO", AvIcon.Radio, MfdRailGroup.System, 2);
        manager = radio;
    }

    protected override float RefreshInterval => 0f;
    public override bool Enabled => MissionProfile.AllowsModule("radio");

    protected override void Clear()
    {
        if (subscribedConsole != null)
        {
            subscribedConsole.PageChanged -= RefreshPage;
            subscribedConsole = null;
        }
        RadioStationIconCache.Clear();
        onAirPart = null;
        dialStrip = deckStrip = militaryStrip = null;
        receiverStats = deckStats = channelStats = null;
        volumeHeader = presetHeader = folderHeader = null;
        nowRow = null;
        deckBar = null;
        emptyAlert = commsOffAlert = null;
        trackTable = null;
        deckRowBuffer.Clear();
        density = null;
        Array.Clear(stationRows, 0, stationRows.Length);
        Array.Clear(stationKey, 0, stationKey.Length);
        Array.Clear(channelRows, 0, channelRows.Length);
        presetShown = PresetRows;
        stationPage = 0;
        iconRevision = -1;
        cachedPresetViewport = cachedPresetWidth = -1f;
        cachedDeckFolder = cachedDeckCount = cachedDeckRevision = -1;
        cachedDeckActive = cachedDeckPercent = -2;
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        base.Build(host, height);
        RefreshPage(Console.CurrentPage);
        return null;
    }

    protected override void Compose(AvConsole console)
    {
        console.FillHeight = true; // the receiver fits its preset rows to the viewport, so it must keep the full height
        BuildReceiver(Console.Page(TabReceiver));
        BuildDeck(Console.Page(TabDeck));
        BuildChannels(Console.Page(TabChannels));
        if (subscribedConsole != null) subscribedConsole.PageChanged -= RefreshPage;
        subscribedConsole = console;
        if (subscribedConsole != null) subscribedConsole.PageChanged += RefreshPage;
    }

    private void RefreshPage(int page)
    {
        if (page == TabReceiver) RefreshReceiver();
        else if (page == TabDeck) RefreshDeck();
        else RefreshChannels();
    }

    private void BuildReceiver(AvFlow p)
    {
        onAirPart = p.Add(new RadioOnAirPart(p.Content));
        onAirPart.Help = "Station music, adverts and news. Military communications use the independent channel below.";
        dialStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem("PREV", () => { if (manager != null) manager.SeekStation(-1); }, AvButtonStyle.Quiet, AvIcon.None),
            new RadioStripItem("PLAY", () => { if (manager != null) manager.TogglePlayback(); }, AvButtonStyle.Primary, AvIcon.None, 1.4f),
            new RadioStripItem("NEXT", () => { if (manager != null) manager.SeekStation(1); }, AvButtonStyle.Quiet, AvIcon.None),
            new RadioStripItem("STOP", () => { if (manager != null) manager.Stop(); }, AvButtonStyle.Danger, AvIcon.None)));
        dialStrip[0].Help = "Listen to the previous station.";
        dialStrip[1].Help = "Play or pause this station.";
        dialStrip[2].Help = "Listen to the next station.";
        dialStrip[3].Help = "Stop station programming. Military receive stays on.";

        receiverStats = AvStatRow.AddTo(p, "DIAL", "BROADCAST", "MILITARY");
        receiverStats.SetHelp(0, "Tuned station frequency.");
        receiverStats.SetHelp(1, "Station and local music playback level.");
        receiverStats.SetHelp(2, "Independent military comms receiver state and volume.");

        volumeHeader = p.Add(new AvKeyHeader(p.Content, AvIcon.Music, "BROADCAST VOLUME",
            new AvControl.Spec("−", () => { if (manager != null) manager.NudgeVolume(-.1f); }, AvButtonStyle.Quiet),
            new AvControl.Spec("+", () => { if (manager != null) manager.NudgeVolume(.1f); }, AvButtonStyle.Quiet)));
        volumeHeader[0].Help = "Lower station and music deck volume.";
        volumeHeader[1].Help = "Raise station and music deck volume.";

        militaryStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem("MILITARY ON", () => { if (manager != null) manager.ToggleMilitary(); }, AvButtonStyle.Toggle, AvIcon.None, 4f),
            new RadioStripItem("VOL −", () => { if (manager != null) manager.NudgeMilitaryVolume(-.1f); }, AvButtonStyle.Quiet, AvIcon.None),
            new RadioStripItem("VOL +", () => { if (manager != null) manager.NudgeMilitaryVolume(.1f); }, AvButtonStyle.Quiet, AvIcon.None)));
        militaryStrip[0].Help = "Receive military speech independently of station playback. Off stops the current transmission.";
        militaryStrip[1].Help = "Lower military speech volume.";
        militaryStrip[2].Help = "Raise military speech volume.";

        presetHeader = p.Add(new AvKeyHeader(p.Content, AvIcon.ListDetails, "STATIONS",
            new AvControl.Spec(string.Empty, () => { if (manager != null) manager.Rescan(); }, AvButtonStyle.Quiet, AvIcon.Refresh),
            new AvControl.Spec(string.Empty, () => { if (stationPage > 0) stationPage--; RefreshReceiver(); }, AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec(string.Empty, () => { stationPage++; RefreshReceiver(); }, AvButtonStyle.Quiet, AvIcon.ChevronRight)));
        presetHeader[0].Help = RescanTip;
        presetHeader[1].Help = "Previous station page.";
        presetHeader[2].Help = "Next station page.";

        for (int i = 0; i < PresetRows; i++)
        {
            int slot = i;
            stationRows[i] = p.Add(new AvRow(p.Content, () => { if (manager != null) manager.SelectChannel(stationPage * presetShown + slot); }));
            stationRows[i].BadgeSlot = true;
        }
        p.Ticker.Add(TabReceiver, AvTickRate.Slow, RefreshReceiver);
        Console.Orders(TabReceiver, "Choose a station to listen. Military receive works with music stopped.");
    }

    private void RefreshReceiver()
    {
        if (manager == null || Console == null || onAirPart == null) return;
        if (iconRevision != manager.StationRevision) { RadioStationIconCache.Clear(); iconRevision = manager.StationRevision; }
        onAirPart.SetCompact(Console.Page(TabReceiver).ViewportHeight > 0f && Console.Page(TabReceiver).ViewportHeight < 380f);
        bool live = manager.IsEngaged && !manager.IsPaused;
        int selected = manager.SelectedChannel;
        onAirPart.Set(manager.CurrentChannelColor, manager.HasChannels ? RadioStationIconCache.Get(manager.GetChannelIconPath(selected)) : null,
            manager.CurrentChannelCode + " · " + manager.TunedDial.FrequencyText,
            manager.CurrentChannelName, live && manager.NuclearBlackout ? "STATIC" : live ? "ON AIR" : manager.IsPaused ? "PAUSED" : "OFF", live, manager.ShowLine,
            manager.NuclearBlackout ? "SIGNAL LOST" : live ? (manager.IsTalking ? "BROADCAST" : "NOW PLAYING") : "STATION PROGRAMMING",
            manager.IsEngaged ? manager.CurrentTrackTitle : "Choose a station, then play",
            live && !manager.NuclearBlackout ? manager.Progress : 0f,
            live && !manager.NuclearBlackout && manager.Duration > 0f ? AvNum.Clock(manager.Elapsed) + " / " + AvNum.Clock(manager.Duration) : string.Empty,
            live && !manager.NuclearBlackout ? "NEXT  " + manager.NextBreakText : string.Empty, string.Empty);

        RadioDial dial = manager.TunedDial;
        receiverStats.Set(0, dial.FrequencyText, dial.Band == RadioBand.Mw ? "kHz" : "MHz", live ? AvState.Ready : AvState.Info);
        receiverStats.Set(1, manager.BroadcastEnabled ? AvNum.Percent(manager.VolumeLevel) : "OFF",
            live ? "ON AIR" : manager.IsPaused ? "PAUSED" : "IDLE",
            manager.BroadcastEnabled ? (live ? AvState.Ready : AvState.Info) : AvState.Inert,
            manager.BroadcastEnabled ? manager.VolumeLevel : 0f);
        receiverStats.Set(2, manager.ReceiveMilitary ? AvNum.Percent(manager.MilitaryVolume) : "OFF",
            manager.NuclearBlackout ? "BLACKOUT" : manager.ReceiveMilitary ? "RX" : "MUTED",
            manager.NuclearBlackout ? AvState.Danger : manager.ReceiveMilitary ? AvState.Ready : AvState.Inert,
            manager.ReceiveMilitary ? manager.MilitaryVolume : 0f);

        volumeHeader.SetCaption(AvNum.Percent(manager.VolumeLevel));
        militaryStrip[0].Label = manager.ReceiveMilitary ? "MILITARY ON · " + AvNum.Percent(manager.MilitaryVolume) : "MILITARY OFF";
        militaryStrip[0].Latched = manager.ReceiveMilitary;
        dialStrip[1].Label = live ? "PAUSE" : manager.IsPaused ? "RESUME" : "PLAY";
        dialStrip[1].Latched = live;
        for (int i = 0; i < 4; i++) dialStrip[i].Interactable = manager.HasChannels && manager.BroadcastEnabled;

        FitPresetRows();
        int pages = Math.Max(1, (manager.ChannelCount + presetShown - 1) / presetShown);
        stationPage = Mathf.Clamp(stationPage, 0, pages - 1);
        presetHeader.SetCaption(RangeText(stationPage, presetShown, manager.ChannelCount, "NO STATIONS"));
        presetHeader[1].Interactable = stationPage > 0;
        presetHeader[2].Interactable = stationPage + 1 < pages;
        for (int i = 0; i < PresetRows; i++)
        {
            int index = stationPage * presetShown + i;
            AvRow row = stationRows[i];
            row.SetShown(i < presetShown && index < manager.ChannelCount);
            if (index >= manager.ChannelCount) continue;
            bool active = index == selected;
            long key = ((long)(manager.StationRevision + 1) * 1000 + index + 1) * 2 + (active ? 1 : 0);
            if (stationKey[i] == key) continue;
            stationKey[i] = key;
            row.Set(manager.GetChannelName(index), manager.GetChannelSubtitle(index), active ? "TUNED" : manager.GetChannelDial(index).FrequencyText,
                active ? AvState.Ready : AvState.Info);
            row.Armed = active;
            row.Interactable = true;
            row.Help = "Listen to " + manager.GetChannelName(index) + ".";
            Sprite badge = RadioStationIconCache.Get(manager.GetChannelIconPath(index));
            row.SetBadge(badge != null ? badge.texture : null);
        }
        Console.Footer.Set(manager.Status, AvState.Inert);
    }

    private void FitPresetRows()
    {
        AvFlow p = Console.Page(TabReceiver);
        float vh = p.ViewportHeight;
        float width = p.Inner;
        if (Mathf.Approximately(vh, cachedPresetViewport) && Mathf.Approximately(width, cachedPresetWidth))
            return;
        cachedPresetViewport = vh;
        cachedPresetWidth = width;
        float fixedHeight = 2f * AvGridTokens.Pad + 7f * AvGridTokens.Gap + onAirPart.Measure(width) + dialStrip.Measure(width) +
            receiverStats.Measure(width) + volumeHeader.Measure(width) + militaryStrip.Measure(width) + presetHeader.Measure(width);
        float rowHeight = ListRowHeight;
        foreach (AvRow row in stationRows) if (row != null) rowHeight = Mathf.Max(rowHeight, row.Measure(width) + AvGridTokens.Gap);
        int shown = vh <= 0f ? PresetRows : Mathf.Clamp(Mathf.FloorToInt((vh - fixedHeight) / rowHeight), 1, PresetRows);
        if (shown == presetShown) return;
        int first = stationPage * presetShown;
        presetShown = shown;
        stationPage = first / shown;
    }

    private void BuildDeck(AvFlow p)
    {
        deckStats = AvStatRow.AddTo(p, "FOLDER", "TRACK", "LIBRARY");
        deckStats.SetHelp(0, "Active local music folder.");
        deckStats.SetHelp(1, "Selected track and playback state.");
        deckStats.SetHelp(2, "Total discovered local tracks and playback mode.");

        nowRow = p.Add(new AvRow(p.Content));
        nowRow.Help = "The track on the deck and its place in the folder. Click a track in the list below to play it.";
        deckBar = p.Add(new AvHazardBar(p.Content, "POSITION"));
        deckBar.Help = "Playback position: elapsed and total time of the current track.";

        deckStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.DeckPrevious(); }, AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new RadioStripItem("PLAY", () => { if (manager != null) manager.DeckTogglePlayback(); }, AvButtonStyle.Primary, AvIcon.PlayerPlay, 1.9f),
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.DeckNext(); }, AvButtonStyle.Quiet, AvIcon.ChevronRight),
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.DeckStop(); }, AvButtonStyle.Danger, AvIcon.PlayerStop),
            new RadioStripItem("SHUFFLE", () => { if (manager != null) manager.DeckToggleShuffle(); }, AvButtonStyle.Toggle, AvIcon.None, 1.9f, true),
            new RadioStripItem("REPEAT", () => { if (manager != null) manager.DeckToggleRepeat(); }, AvButtonStyle.Toggle, AvIcon.None, 1.9f),
            new RadioStripItem("STOP ALL", () => { if (manager != null) manager.StopAll(); }, AvButtonStyle.Danger, AvIcon.None, 2.1f, true)));
        deckStrip[0].Help = "Previous track in this folder.";
        deckStrip[1].Help = PlayTip;
        deckStrip[2].Help = "Next track in this folder.";
        deckStrip[3].Help = "Stop the deck. The receiver keeps the soundtrack bus if it is on air.";
        deckStrip[6].Help = "Stop the deck and the receiver, and hand the soundtrack bus back to the game.";

        emptyAlert = p.Add(new AvAlert(p.Content));

        folderHeader = p.Add(new AvKeyHeader(p.Content, AvIcon.Music, "MUSIC",
            new AvControl.Spec(string.Empty, () => { NudgeFolder(-1); RefreshDeck(); }, AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec(string.Empty, () => { NudgeFolder(1); RefreshDeck(); }, AvButtonStyle.Quiet, AvIcon.ChevronRight),
            new AvControl.Spec(string.Empty, () => { if (manager != null) manager.Rescan(); }, AvButtonStyle.Quiet, AvIcon.Refresh),
            new AvControl.Spec(string.Empty, () => { if (manager != null) manager.OpenLibraryFolder(); }, AvButtonStyle.Quiet, AvIcon.Focus2)));
        folderHeader[0].Help = FolderPreviousTip;
        folderHeader[1].Help = FolderNextTip;
        folderHeader[2].Help = RescanTip;
        folderHeader[3].Help = OpenFolderTip;

        trackTable = p.Add(new AvTable<DeckTrackRow>(
            p.Content,
            p.Ticker,
            DeckPageSize,
            new[]
            {
                new AvColumn<DeckTrackRow>("#", r => r.Number, fixedWidth: 32f),
                new AvColumn<DeckTrackRow>("TRACK", r => r.Title, weight: 1f),
            },
            rowState: r => r.Active ? AvState.Ready : AvState.Info,
            rowBadge: r => r.Active ? AvNum.Percent(r.Progress) : string.Empty,
            rowHelp: r => "Play " + r.Title + "."));
        trackTable.EmptyText = string.Empty;
        trackTable.RowClicked += (_, row) => { if (manager != null) manager.DeckPlay(row.Index); };

        p.Ticker.Add(TabDeck, AvTickRate.Slow, RefreshDeck);
        Console.Orders(TabDeck, "Click a track to play it; the deck then steps through its folder in order.");
    }

    private void RefreshDeck()
    {
        if (manager == null || Console == null || nowRow == null) return;

        int folders = manager.DeckFolderCount;
        bool hasFolders = folders > 0;
        int folder = manager.DeckFolder;
        int trackCount = manager.DeckTrackCount;
        int track = trackCount == 0 ? 0 : manager.DeckTrackIndex + 1;
        bool playing = manager.DeckEngaged;
        bool loaded = hasFolders && trackCount > 0;

        deckStats.Set(0, hasFolders ? (folder + 1) + " / " + folders : "0 / 0",
            hasFolders ? manager.DeckFolderName(folder) : "NONE", hasFolders ? AvState.Info : AvState.Inert);
        deckStats.Set(1, loaded ? track + " / " + trackCount : "--",
            playing ? (manager.DeckPaused ? "PAUSED" : "PLAYING") : "STOPPED",
            playing ? AvState.Ready : AvState.Info);
        deckStats.Set(2, manager.LocalTrackCount + " TRK",
            manager.Shuffle ? (manager.RepeatTrack ? "SHUF·RPT" : "SHUFFLE") : (manager.RepeatTrack ? "REPEAT" : "ORDER"),
            manager.LocalTrackCount > 0 ? AvState.Ready : AvState.Inert);

        string trackTitle = loaded ? manager.DeckCurrentTitle : string.Empty;
        string position = loaded
            ? "TRACK " + AvNum.Fixed(track, 0) + " / " + AvNum.Fixed(trackCount, 0)
            : string.Empty;
        string timeText = playing
            ? AvNum.Clock(manager.DeckElapsed) + " / " + AvNum.Clock(manager.DeckDuration)
            : "--:-- / --:--";
        nowRow.Set(trackTitle, position, string.Empty, playing ? AvState.Ready : AvState.Info);
        float progress = playing ? Mathf.Clamp01(manager.DeckProgress) : 0f;
        deckBar.Set(progress, timeText, playing ? AvState.Ready : AvState.Inert);

        nowRow.SetShown(loaded);
        deckBar.SetShown(loaded);
        deckStrip.SetShown(hasFolders);

        bool playEnabled = loaded;
        deckStrip[0].Interactable = playEnabled;
        AvControl play = deckStrip[1];
        play.Label = manager.DeckPaused ? "RESUME" : manager.DeckPlaying ? "PAUSE" : hasFolders ? "PLAY" : "NO LIB";
        play.SetIcon(manager.DeckPlaying && !manager.DeckPaused ? AvIcon.PlayerPause : AvIcon.PlayerPlay);
        Gate(play, playEnabled, PlayTip, hasFolders ? PlayNoTracksTip : PlayNoLibraryTip);
        play.Latched = manager.DeckPlaying && !manager.DeckPaused;
        deckStrip[2].Interactable = playEnabled;

        AvControl shuffle = deckStrip[4];
        shuffle.Latched = manager.Shuffle;
        SetHelp(shuffle, manager.Shuffle
            ? "Shuffle is on: random track order, for the music page and the radio programme. Click to play in order."
            : "Shuffle is off. Click for random track order, on the music page and the radio programme.");
        AvControl repeat = deckStrip[5];
        repeat.Latched = manager.RepeatTrack;
        SetHelp(repeat, manager.RepeatTrack
            ? "Repeat is on: the current track loops. Click to advance to the next track instead."
            : "Repeat is off. Click to loop the current track instead of advancing.");

        folderHeader.SetTitle(hasFolders ? manager.DeckFolderName(folder) : "MUSIC");
        folderHeader.SetCaption(FolderRangeText());
        Gate(folderHeader[0], hasFolders && folder > 0, FolderPreviousTip, hasFolders ? FirstFolderTip : PlayNoTracksTip);
        Gate(folderHeader[1], hasFolders && folder + 1 < folders, FolderNextTip, hasFolders ? LastFolderTip : PlayNoTracksTip);

        trackTable.SetShown(loaded);
        int current = manager.DeckTrackIndex;
        int nextActive = playing ? current : -1;
        int percent = playing && current >= 0 ? Mathf.RoundToInt(progress * 100f) : -1;
        bool listChanged = cachedDeckFolder != folder || cachedDeckCount != trackCount || cachedDeckRevision != manager.StationRevision;
        bool activeChanged = cachedDeckActive != nextActive;
        if (listChanged || activeChanged || cachedDeckPercent != percent)
        {
            int prevActive = cachedDeckActive;
            cachedDeckFolder = folder;
            cachedDeckCount = trackCount;
            cachedDeckRevision = manager.StationRevision;
            cachedDeckActive = nextActive;
            cachedDeckPercent = percent;

            if (listChanged)
            {
                deckRowBuffer.Clear();
                for (int i = 0; i < trackCount; i++)
                {
                    bool active = i == current && playing;
                    deckRowBuffer.Add(new DeckTrackRow
                    {
                        Index = i,
                        Number = active ? ">" : AvNum.Fixed(i + 1, 0),
                        Title = manager.DeckTrackTitle(i),
                        Active = active,
                        Progress = active ? progress : 0f
                    });
                }
                trackTable.SetItems(deckRowBuffer);
            }
            else
            {
                if (prevActive >= 0 && prevActive < deckRowBuffer.Count && prevActive != nextActive)
                {
                    DeckTrackRow prev = deckRowBuffer[prevActive];
                    prev.Active = false;
                    prev.Number = AvNum.Fixed(prev.Index + 1, 0);
                    prev.Progress = 0f;
                }
                if (nextActive >= 0 && nextActive < deckRowBuffer.Count)
                {
                    DeckTrackRow curr = deckRowBuffer[nextActive];
                    curr.Active = true;
                    curr.Number = ">";
                    curr.Progress = progress;
                }
                trackTable.Refresh();
            }
            trackTable.SelectedIndex = nextActive;
        }

        if (hasFolders != deckHadFolders)
        {
            deckHadFolders = hasFolders;
            Console.Page(TabDeck).RequestRelayout();
        }
        if (!hasFolders)
            emptyAlert.Show(AvIcon.AlertTriangle, "NO MUSIC ON FILE",
                "Put MP3, OGG or WAV files in BepInEx/config/BoscaliSummer/Music, then press the rescan key. " +
                "The folder key opens it.", AvState.Caution);
        else if (trackCount == 0)
            emptyAlert.Show(AvIcon.Music, "FOLDER EMPTY",
                "Choose another folder with the arrow keys, or add MP3/OGG/WAV files and press RESCAN.", AvState.Info);
        else emptyAlert.Hide();
        Console.Footer.Set(hasFolders ? manager.DeckStatus : string.Empty, AvState.Inert);
    }

    private void BuildChannels(AvFlow p)
    {
        commsOffAlert = p.Add(new AvAlert(p.Content));
        channelStats = AvStatRow.AddTo(p, "RECEIVING", "DENSITY", "EFFECTS");
        channelStats.SetHelp(0, "Enabled military radio channels.");
        channelStats.SetHelp(1, "Current routine chatter traffic density.");
        channelStats.SetHelp(2, "Radio voice filter and static bed status.");

        for (int i = 0; i < channelRows.Length; i++)
        {
            int channel = i;
            RadioStripPart row = channelRows[i] = p.Add(new RadioStripPart(p.Content,
                new RadioStripItem(string.Empty, () => ToggleChannel(channel), AvButtonStyle.Toggle, AvIcon.None, 4f),
                new RadioStripItem("VOL −", () => NudgeChannel(channel, -VolumeStep), AvButtonStyle.Quiet, AvIcon.None),
                new RadioStripItem("VOL +", () => NudgeChannel(channel, VolumeStep), AvButtonStyle.Quiet, AvIcon.None),
                new RadioStripItem("RX", null, AvButtonStyle.Toggle, AvIcon.None, .8f)));
            row[0].Help = "Receive this channel. Off silences it completely.";
            row[1].Help = "Lower this channel's volume.";
            row[2].Help = "Raise this channel's volume.";
            row[3].Help = "Lit while this channel transmitted in the last 3 seconds.";
            row[3].Interactable = false;
        }

        density = p.Add(new AvSegmented(p.Content, "TRAFFIC DENSITY", DensityNames,
            () => { ChatterService c = ChatterService.Instance; return c != null && c.Active ? (int)c.Density : -1; },
            choice => { ChatterService c = ChatterService.Instance; if (c != null && c.Active) c.Density = (ChatterDensity)choice; }));
        density.Options[0].Help = "No ambient chatter and long gaps between status calls. Combat calls are not thinned.";
        density.Options[1].Help = "Routine calls with breathing room between them.";
        density.Options[2].Help = "All traffic, short gaps.";
        p.Ticker.Add(TabChannels, AvTickRate.Slow, RefreshChannels);
        Console.Orders(TabChannels, "Switch each military channel on or off and set its volume. RX lights while it transmits.");
    }

    private void RefreshChannels()
    {
        if (Console == null || commsOffAlert == null) return;
        ChatterService chatter = ChatterService.Instance;
        bool live = chatter != null && chatter.Active;
        if (live) commsOffAlert.Hide();
        else if (!commsOffAlert.Shown)
            commsOffAlert.Show(AvIcon.Antenna, "COMMS MODULE OFF", "Military radio chatter is not loaded for this mission.", AvState.Caution);

        int receiving = 0;
        int count = live ? chatter.ChannelCount : 0;
        for (int i = 0; i < channelRows.Length; i++)
        {
            RadioStripPart row = channelRows[i];
            bool shown = live && i < count;
            row.SetShown(shown);
            if (!shown) continue;
            bool on = chatter.ChannelEnabled(i);
            if (on) receiving++;
            row[0].Label = on ? chatter.ChannelLabel(i) + " · " + AvNum.Percent(chatter.ChannelVolume(i)) : chatter.ChannelLabel(i) + " OFF";
            row[0].Latched = on;
            row[1].Interactable = on;
            row[2].Interactable = on;
            row[3].Latched = on && chatter.SecondsSinceAired(i) < ActivitySeconds;
        }

        channelStats.SetShown(live);
        if (live)
        {
            channelStats.Set(0, receiving + " / " + count, "ON", receiving > 0 ? AvState.Ready : AvState.Caution,
                count > 0 ? receiving / (float)count : 0f);
            int d = (int)chatter.Density;
            channelStats.Set(1, d >= 0 && d < DensityNames.Length ? DensityNames[d] : "--", "TRAFFIC", AvState.Info);
            channelStats.Set(2, chatter.EffectsEnabled ? "RADIO FX" : "DRY", "AUDIO", chatter.EffectsEnabled ? AvState.Ready : AvState.Inert);
        }

        density.SetShown(live);
        if (live) density.Refresh();
        Console.Footer.Set(live ? AvNum.Fixed(receiving, 0) + " / " + AvNum.Fixed(count, 0) + " CHANNELS ON" : string.Empty, AvState.Inert);
    }

    private void ToggleChannel(int channel)
    {
        ChatterService chatter = ChatterService.Instance;
        if (chatter != null && chatter.Active) chatter.SetChannelEnabled(channel, !chatter.ChannelEnabled(channel));
        RefreshChannels();
    }

    private void NudgeChannel(int channel, float delta)
    {
        ChatterService chatter = ChatterService.Instance;
        if (chatter != null && chatter.Active) chatter.SetChannelVolume(channel, chatter.ChannelVolume(channel) + delta);
        RefreshChannels();
    }

    private static void SetHelp(AvControl control, string help)
    {
        if (control.Help != help) control.Help = help;
    }

    private void NudgeFolder(int direction)
    {
        if (manager == null || manager.DeckFolderCount == 0) return;
        manager.DeckSelectFolder(Mathf.Clamp(manager.DeckFolder + direction, 0, manager.DeckFolderCount - 1));
        if (trackTable != null && trackTable.Page > 0) trackTable.Reveal(0);
    }

    private string FolderRangeText()
    {
        if (manager == null || manager.DeckFolderCount == 0) return "0 / 0";
        return AvNum.Fixed(manager.DeckFolder + 1, 0) + " / " + AvNum.Fixed(manager.DeckFolderCount, 0) +
            " · " + AvNum.Fixed(manager.DeckTrackCount, 0) + " TRK";
    }

    private static string RangeText(int page, int perPage, int count, string empty)
    {
        if (count <= 0) return empty;
        int first = page * perPage + 1;
        int last = Math.Min(count, first + perPage - 1);
        return AvNum.Fixed(first, 0) + " - " + AvNum.Fixed(last, 0) + " OF " + AvNum.Fixed(count, 0);
    }

    private static void Gate(AvControl control, bool enabled, string yes, string no)
    {
        control.Interactable = enabled;
        SetHelp(control, enabled ? yes : no);
    }
}
