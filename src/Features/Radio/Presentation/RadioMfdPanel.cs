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
    private const int TabReceiver = 0, TabChannels = 1, TabDeck = 2, PresetRows = 6, DeckPageSize = 10;
    private const float ActivitySeconds = 3f, VolumeStep = .1f;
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
    private AvChip[] chips;
    private RadioOnAirPart onAirPart;
    private RadioStripPart dialStrip, deckStrip, militaryStrip;
    private RadioStatRow receiverStats, deckStats, channelStats;
    private RadioVolumeSlider volumeSlider;
    private AvKeyHeader presetHeader, folderHeader;
    private readonly RadioStationRow[] stationRows = new RadioStationRow[PresetRows];
    private AvRow nowRow;
    private AvHazardBar deckBar;
    private AvAlert emptyAlert, commsOffAlert;
    private AvTable<DeckTrackRow> trackTable;
    private readonly List<DeckTrackRow> deckRowBuffer = new List<DeckTrackRow>(32);
    private readonly RadioStripPart[] channelRows = new RadioStripPart[(int)ChatterChannel.Enemy + 1];
    private AvSegmented density;
    private bool deckHadFolders = true;
    private int presetShown = PresetRows, stationPage;
    private AvConsole subscribedConsole;
    private readonly long[] stationKey = new long[PresetRows];

    public RadioMfdPanel(RadioManager radio)
        : base(MfdSlots.Rad, "Radio", "BoscaliRadio.Screen", false, MfdMount.Wrap,
            (AvIcon.Radio, "Broadcast"), (AvIcon.Antenna, "Military"), (AvIcon.Music, "Music"))
    {
        Rail = new MfdRailInfo("Radio", AvIcon.Radio, MfdRailGroup.System, 2);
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
        chips = null;
        onAirPart = null;
        dialStrip = deckStrip = militaryStrip = null;
        receiverStats = deckStats = channelStats = null;
        volumeSlider = null;
        presetHeader = folderHeader = null;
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
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        base.Build(host, height);
        RefreshPage(Console.CurrentPage);
        return null;
    }

    protected override void Compose(AvConsole console)
    {
        console.SetEyebrow("SYSTEM");
        chips = console.Chips(1);
        chips[0].Set("Receiving", AvState.Ready);
        BuildReceiver(Console.Page(TabReceiver));
        BuildChannels(Console.Page(TabChannels));
        BuildDeck(Console.Page(TabDeck));
        if (subscribedConsole != null) subscribedConsole.PageChanged -= RefreshPage;
        subscribedConsole = console;
        if (subscribedConsole != null) subscribedConsole.PageChanged += RefreshPage;
    }

    private void RefreshPage(int page)
    {
        if (page == TabReceiver) RefreshReceiver();
        else if (page == TabChannels) RefreshChannels();
        else RefreshDeck();
    }

    private void BuildReceiver(AvFlow p)
    {
        onAirPart = p.Add(new RadioOnAirPart(p.Content));
        onAirPart.Help = "Station music, adverts and news. Military communications use the independent tab.";

        dialStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.SeekStation(-1); }, AvButtonStyle.Default, AvIcon.ChevronLeft, fixedWidth: 34f),
            new RadioStripItem("Play", () => { if (manager != null) manager.TogglePlayback(); }, AvButtonStyle.Primary, AvIcon.PlayerPlay, 1.8f),
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.SeekStation(1); }, AvButtonStyle.Default, AvIcon.ChevronRight, fixedWidth: 34f),
            new RadioStripItem("Stop all", () => { if (manager != null) manager.StopAll(); }, AvButtonStyle.Danger, AvIcon.PlayerStop, 1.1f)));
        dialStrip[0].Help = "Listen to the previous station.";
        dialStrip[1].Help = "Play or pause this station.";
        dialStrip[2].Help = "Listen to the next station.";
        dialStrip[3].Help = "Stop station and music deck, handing audio back to the game.";

        receiverStats = RadioStatRow.AddTo(p, ("DIAL", AvIcon.WaveSine), ("BROADCAST", AvIcon.Radio), ("MILITARY", AvIcon.Headset));
        receiverStats.SetHelp(0, "Tuned station frequency.");
        receiverStats.SetHelp(1, "Station playback state.");
        receiverStats.SetHelp(2, "Independent military comms receiver state.");

        volumeSlider = p.Add(new RadioVolumeSlider(p.Content, "Broadcast volume", target =>
        {
            if (manager == null) return;
            float snapped = Mathf.Clamp01(Mathf.Round(target * 20f) / 20f);
            manager.NudgeVolume(snapped - manager.VolumeLevel);
            RefreshReceiver();
        }));
        volumeSlider.Help = "Drag or click to adjust broadcast and music deck volume.";

        presetHeader = p.Add(new AvKeyHeader(p.Content, AvIcon.ListDetails, "Stations",
            new AvControl.Spec(string.Empty, () => { if (manager != null) manager.Rescan(); }, AvButtonStyle.Quiet, AvIcon.Refresh),
            new AvControl.Spec(string.Empty, () => { if (stationPage > 0) stationPage--; RefreshReceiver(); }, AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec(string.Empty, () => { stationPage++; RefreshReceiver(); }, AvButtonStyle.Quiet, AvIcon.ChevronRight)));
        presetHeader[0].Help = RescanTip;
        presetHeader[1].Help = "Previous station page.";
        presetHeader[2].Help = "Next station page.";

        for (int i = 0; i < PresetRows; i++)
        {
            int slot = i;
            stationRows[i] = p.Add(new RadioStationRow(p.Content, () => { if (manager != null) manager.SelectChannel(stationPage * presetShown + slot); }));
        }
        p.Ticker.Add(TabReceiver, AvTickRate.Slow, RefreshReceiver);
        Console.Orders(TabReceiver, "Choose a station, then play.");
    }

    private void RefreshReceiver()
    {
        if (manager == null || Console == null || onAirPart == null) return;
        bool live = manager.IsEngaged && !manager.IsPaused;
        int selected = manager.SelectedChannel;
        if (chips != null && chips.Length > 0)
        {
            if (manager.NuclearBlackout) chips[0].Set("Signal lost", AvState.Danger);
            else if (live) chips[0].Set("Receiving", AvState.Ready);
            else if (manager.ReceiveMilitary) chips[0].Set("Receiving", AvState.Ready);
            else chips[0].Set("Stand-by", AvState.Info);
        }

        RadioDial dial = manager.TunedDial;
        string stateWord = manager.NuclearBlackout ? "TUNED · STATIC"
            : live ? "TUNED · ON AIR"
            : manager.IsPaused ? "TUNED · PAUSED" : "TUNED · IDLE";
        string subLine = manager.NuclearBlackout ? "SIGNAL LOST"
            : manager.IsEngaged ? (!string.IsNullOrEmpty(manager.ShowLine) ? manager.ShowLine + " · " + manager.CurrentTrackTitle : manager.CurrentTrackTitle)
            : manager.GetChannelSubtitle(selected);
        string bandWord = dial.Band == RadioBand.Mw ? "kHz" : "MHz";
        string mono = RadioMonogram.FromName(manager.CurrentChannelName, manager.CurrentChannelCode);
        float dialNorm = dial.Band == RadioBand.Mw
            ? Mathf.InverseLerp(RadioBands.MwMinKilohertz, RadioBands.MwMaxKilohertz, dial.Kilohertz)
            : dial.Band == RadioBand.Air
                ? Mathf.InverseLerp(RadioBands.AirMinKilohertz, RadioBands.AirMaxKilohertz, dial.Kilohertz)
                : Mathf.InverseLerp(RadioBands.FmMinKilohertz, RadioBands.FmMaxKilohertz, dial.Kilohertz);
        int sigBars = manager.NuclearBlackout ? 0
            : live ? 5
            : manager.IsPaused ? 3
            : manager.HasChannels ? 4 : 0;
        onAirPart.Set(manager.CurrentChannelColor, mono, stateWord, manager.CurrentChannelName, subLine,
            dial.FrequencyText, bandWord, dialNorm, sigBars, manager.NuclearBlackout, live, dial.Band == RadioBand.Mw);

        receiverStats.Set(0, dial.FrequencyText + " " + bandWord,
            manager.HasChannels ? "station " + (selected + 1) + " of " + manager.ChannelCount : "none", AvState.Info);
        receiverStats.Set(1, live ? "On air" : manager.IsPaused ? "Paused" : "Off",
            live ? AvNum.Percent(manager.VolumeLevel) : "press Play",
            live ? AvState.Ready : AvState.Inert);

        ChatterService chatter = ChatterService.Instance;
        int milCount = chatter != null && chatter.Active ? chatter.ChannelCount : 0;
        receiverStats.Set(2, manager.ReceiveMilitary ? (milCount > 0 ? "On · " + milCount + " ch" : "On") : "Off",
            manager.NuclearBlackout ? "blackout" : manager.ReceiveMilitary ? "standard traffic" : "muted",
            manager.NuclearBlackout ? AvState.Danger : manager.ReceiveMilitary ? AvState.Ready : AvState.Inert);

        volumeSlider.Set(manager.VolumeLevel);

        dialStrip[1].Label = live ? "Pause" : manager.IsPaused ? "Resume" : "Play";
        dialStrip[1].SetIcon(live ? AvIcon.PlayerPause : AvIcon.PlayerPlay);
        dialStrip[1].Latched = live;
        for (int i = 0; i < 3; i++) dialStrip[i].Interactable = manager.HasChannels && manager.BroadcastEnabled;

        int pages = Math.Max(1, (manager.ChannelCount + presetShown - 1) / presetShown);
        stationPage = Mathf.Clamp(stationPage, 0, pages - 1);
        presetHeader.SetCaption(manager.ChannelCount == 0 ? "no stations"
            : pages > 1 ? AvNum.Fixed(stationPage * presetShown + 1, 0) + " - " + AvNum.Fixed(Math.Min(manager.ChannelCount, (stationPage + 1) * presetShown), 0) + " of " + AvNum.Fixed(manager.ChannelCount, 0)
            : "pick one, then Play");
        presetHeader[1].Interactable = stationPage > 0;
        presetHeader[2].Interactable = stationPage + 1 < pages;

        int visibleOnPage = Mathf.Clamp(manager.ChannelCount - stationPage * presetShown, 0, presetShown);
        for (int i = 0; i < PresetRows; i++)
        {
            int index = stationPage * presetShown + i;
            RadioStationRow row = stationRows[i];
            bool show = i < presetShown && index < manager.ChannelCount;
            row.SetShown(show);
            if (!show) continue;
            bool active = index == selected;
            bool last = i == visibleOnPage - 1;
            long key = ((long)(manager.StationRevision + 1) * 1000 + index + 1) * 4 + (active ? 2 : 0) + (last ? 1 : 0);
            if (stationKey[i] == key) continue;
            stationKey[i] = key;
            string name = manager.GetChannelName(index);
            row.Set(manager.GetChannelColor(index), RadioMonogram.FromName(name, active ? manager.CurrentChannelCode : null),
                name, manager.GetChannelSubtitle(index), manager.GetChannelDial(index).FrequencyText, active, !last);
            row.Help = "Listen to " + name + ".";
        }
        Console.Footer.Set(manager.Status, AvState.Inert);
    }

    private void BuildDeck(AvFlow p)
    {
        deckStats = RadioStatRow.AddTo(p, ("FOLDER", AvIcon.Folder), ("TRACK", AvIcon.Music), ("LIBRARY", AvIcon.ListDetails));
        deckStats.SetHelp(0, "Active local music folder.");
        deckStats.SetHelp(1, "Selected track and playback state.");
        deckStats.SetHelp(2, "Total discovered local tracks and playback mode.");

        nowRow = p.Add(new AvRow(p.Content));
        nowRow.Help = "The track on the deck and its place in the folder. Click a track in the list below to play it.";
        deckBar = p.Add(new AvHazardBar(p.Content, "Position"));
        deckBar.Help = "Playback position: elapsed and total time of the current track.";

        deckStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.DeckPrevious(); }, AvButtonStyle.Default, AvIcon.ChevronLeft, fixedWidth: 34f),
            new RadioStripItem("Play", () => { if (manager != null) manager.DeckTogglePlayback(); }, AvButtonStyle.Primary, AvIcon.PlayerPlay, 1.8f),
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.DeckNext(); }, AvButtonStyle.Default, AvIcon.ChevronRight, fixedWidth: 34f),
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.DeckStop(); }, AvButtonStyle.Danger, AvIcon.PlayerStop, fixedWidth: 34f),
            new RadioStripItem("Shuffle", () => { if (manager != null) manager.DeckToggleShuffle(); }, AvButtonStyle.Toggle, AvIcon.Refresh, 1.6f, true),
            new RadioStripItem("Repeat", () => { if (manager != null) manager.DeckToggleRepeat(); }, AvButtonStyle.Toggle, AvIcon.History, 1.6f),
            new RadioStripItem("Stop all", () => { if (manager != null) manager.StopAll(); }, AvButtonStyle.Danger, AvIcon.PlayerStop, 1.7f, true)));
        deckStrip[0].Help = "Previous track in this folder.";
        deckStrip[1].Help = PlayTip;
        deckStrip[2].Help = "Next track in this folder.";
        deckStrip[3].Help = "Stop the deck. The receiver keeps the soundtrack bus if it is on air.";
        deckStrip[6].Help = "Stop the deck and the receiver, and hand the soundtrack bus back to the game.";

        emptyAlert = p.Add(new AvAlert(p.Content));

        folderHeader = p.Add(new AvKeyHeader(p.Content, AvIcon.Music, "Music",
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
                new AvColumn<DeckTrackRow>("Track", r => r.Title, weight: 1f),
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
            hasFolders ? manager.DeckFolderName(folder) : "none", hasFolders ? AvState.Info : AvState.Inert);
        deckStats.Set(1, loaded ? track + " / " + trackCount : "--",
            playing ? (manager.DeckPaused ? "paused" : "playing") : "stopped",
            playing ? AvState.Ready : AvState.Info);
        deckStats.Set(2, manager.LocalTrackCount + " trk",
            manager.Shuffle ? (manager.RepeatTrack ? "shuf · rpt" : "shuffle") : (manager.RepeatTrack ? "repeat" : "order"),
            manager.LocalTrackCount > 0 ? AvState.Ready : AvState.Inert);

        string trackTitle = loaded ? manager.DeckCurrentTitle : string.Empty;
        string position = loaded
            ? "Track " + AvNum.Fixed(track, 0) + " / " + AvNum.Fixed(trackCount, 0)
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
        play.Label = manager.DeckPaused ? "Resume" : manager.DeckPlaying ? "Pause" : hasFolders ? "Play" : "No lib";
        play.SetIcon(manager.DeckPlaying && !manager.DeckPaused ? AvIcon.PlayerPause : AvIcon.PlayerPlay);
        Gate(play, playEnabled, PlayTip, hasFolders ? PlayNoTracksTip : PlayNoLibraryTip);
        play.Latched = manager.DeckPlaying && !manager.DeckPaused;
        deckStrip[2].Interactable = playEnabled;

        AvControl shuffle = deckStrip[4];
        shuffle.Latched = manager.Shuffle;
        SetHelp(shuffle, manager.Shuffle
            ? "Shuffle is on: random track order."
            : "Shuffle is off. Click for random track order.");
        AvControl repeat = deckStrip[5];
        repeat.Latched = manager.RepeatTrack;
        SetHelp(repeat, manager.RepeatTrack
            ? "Repeat is on: current track loops."
            : "Repeat is off. Click to loop current track.");

        folderHeader.SetTitle(hasFolders ? manager.DeckFolderName(folder) : "Music");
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
            emptyAlert.Show(AvIcon.AlertTriangle, "No music on file",
                "Put MP3, OGG or WAV files in BepInEx/config/BoscaliSummer/Music, then press Rescan.", AvState.Caution);
        else if (trackCount == 0)
            emptyAlert.Show(AvIcon.Music, "Folder empty",
                "Choose another folder or add MP3/OGG/WAV files and press Rescan.", AvState.Info);
        else emptyAlert.Hide();
        Console.Footer.Set(hasFolders ? manager.DeckStatus : string.Empty, AvState.Inert);
    }

    private int cachedDeckFolder = -1, cachedDeckCount = -1, cachedDeckRevision = -1, cachedDeckActive = -2, cachedDeckPercent = -2;

    private void BuildChannels(AvFlow p)
    {
        commsOffAlert = p.Add(new AvAlert(p.Content));
        channelStats = RadioStatRow.AddTo(p, ("RECEIVING", AvIcon.Antenna), ("DENSITY", AvIcon.Activity), ("EFFECTS", AvIcon.WaveSine));
        channelStats.SetHelp(0, "Enabled military radio channels.");
        channelStats.SetHelp(1, "Current routine chatter traffic density.");
        channelStats.SetHelp(2, "Radio voice filter and static bed status.");

        militaryStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem("Military Rx", () => { if (manager != null) manager.ToggleMilitary(); }, AvButtonStyle.Toggle, AvIcon.Antenna, 3.5f),
            new RadioStripItem("Vol −", () => { if (manager != null) manager.NudgeMilitaryVolume(-.1f); }, AvButtonStyle.Default, AvIcon.None, 1f),
            new RadioStripItem("Vol +", () => { if (manager != null) manager.NudgeMilitaryVolume(.1f); }, AvButtonStyle.Default, AvIcon.None, 1f)));
        militaryStrip[0].Help = "Receive military speech independently of station playback.";
        militaryStrip[1].Help = "Lower military speech volume.";
        militaryStrip[2].Help = "Raise military speech volume.";

        for (int i = 0; i < channelRows.Length; i++)
        {
            int channel = i;
            RadioStripPart row = channelRows[i] = p.Add(new RadioStripPart(p.Content,
                new RadioStripItem(string.Empty, () => ToggleChannel(channel), AvButtonStyle.Toggle, AvIcon.Headset, 4f),
                new RadioStripItem("Vol −", () => NudgeChannel(channel, -VolumeStep), AvButtonStyle.Quiet, AvIcon.None),
                new RadioStripItem("Vol +", () => NudgeChannel(channel, VolumeStep), AvButtonStyle.Quiet, AvIcon.None),
                new RadioStripItem("RX", null, AvButtonStyle.Toggle, AvIcon.None, .8f)));
            row[0].Help = "Receive this channel. Off silences it completely.";
            row[1].Help = "Lower this channel's volume.";
            row[2].Help = "Raise this channel's volume.";
            row[3].Help = "Lit while this channel transmitted in the last 3 seconds.";
            row[3].Interactable = false;
        }

        density = p.Add(new AvSegmented(p.Content, "Traffic density", DensityNames,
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
        if (manager != null && militaryStrip != null)
        {
            militaryStrip[0].Label = manager.ReceiveMilitary ? "Military Rx · " + AvNum.Percent(manager.MilitaryVolume) : "Military Rx · Off";
            militaryStrip[0].Latched = manager.ReceiveMilitary;
        }
        ChatterService chatter = ChatterService.Instance;
        bool live = chatter != null && chatter.Active;
        if (live) commsOffAlert.Hide();
        else if (!commsOffAlert.Shown)
            commsOffAlert.Show(AvIcon.Antenna, "Comms module off", "Military radio chatter is not loaded for this mission.", AvState.Caution);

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
            row[0].Label = on ? chatter.ChannelLabel(i) + " · " + AvNum.Percent(chatter.ChannelVolume(i)) : chatter.ChannelLabel(i) + " Off";
            row[0].Latched = on;
            row[1].Interactable = on;
            row[2].Interactable = on;
            row[3].Latched = on && chatter.SecondsSinceAired(i) < ActivitySeconds;
        }

        channelStats.SetShown(live);
        if (live)
        {
            channelStats.Set(0, receiving + " / " + count, "on", receiving > 0 ? AvState.Ready : AvState.Caution,
                count > 0 ? receiving / (float)count : 0f);
            int d = (int)chatter.Density;
            channelStats.Set(1, d >= 0 && d < DensityNames.Length ? DensityNames[d] : "--", "traffic", AvState.Info);
            channelStats.Set(2, chatter.EffectsEnabled ? "Radio FX" : "Dry", "audio", chatter.EffectsEnabled ? AvState.Ready : AvState.Inert);
        }

        density.SetShown(live);
        if (live) density.Refresh();
        Console.Footer.Set(live ? AvNum.Fixed(receiving, 0) + " / " + AvNum.Fixed(count, 0) + " channels on" : string.Empty, AvState.Inert);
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
            " · " + AvNum.Fixed(manager.DeckTrackCount, 0) + " trk";
    }

    private static void Gate(AvControl control, bool enabled, string yes, string no)
    {
        control.Interactable = enabled;
        SetHelp(control, enabled ? yes : no);
    }
}
