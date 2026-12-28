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

/// <summary>
/// The Radio page (RAD) of the cockpit MFD: Broadcast tunes stations, Military mutes and mixes chatter channels, and Music
/// plays the player's own MP3, OGG and WAV folders.
/// </summary>
internal sealed class RadioMfdPanel : MfdPage
{
    private const int TabReceiver = 0, TabChannels = 1, TabDeck = 2, PresetRows = 6, DeckPageSize = 10;
    private const int PrevStation = 0, PrevTrack = 1, StationPlay = 2, NextTrack = 3, NextStation = 4, StationStop = 5;
    private const float ActivitySeconds = 3f, VolumeStep = .1f;
    // Sentinels matched against RadioManager's default status strings (not localized display copy).
    private const string StatusChooseStationSentinel = "Choose a station";
    private const string StatusDeckStoppedSentinel = "Deck stopped";
    private static readonly string[] DensityNames = { MfdStrings.Radio.Minimal, MfdStrings.Radio.Standard, MfdStrings.Radio.Full };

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
    private RadioStripPart dialStrip, deckStrip, queueStrip, militaryStrip;
    private AvSection channelsHeading;
    private RadioVolumeSlider volumeSlider;
    private AvKeyHeader presetHeader, folderHeader;
    private readonly RadioStationRow[] stationRows = new RadioStationRow[PresetRows];
    private AvRow nowRow;
    private AvHazardBar deckBar;
    private RadioEmptyCard emptyCard;
    private AvAlert commsOffAlert;
    private AvButtons libraryActions;
    private AvTable<DeckTrackRow> trackTable;
    private readonly List<DeckTrackRow> deckRowBuffer = new List<DeckTrackRow>(32);
    private readonly RadioStripPart[] channelRows = new RadioStripPart[(int)ChatterChannel.Enemy + 1];
    private AvSegmented density;
    private bool deckHadFolders = true;
    private int presetShown = PresetRows, stationPage, shownCommsAlert;
    private int cachedBroadcastRev = -1, cachedBroadcastCount = -1;
    private int lastPlayIconState = -1, lastDeckIconState = -1;
    private int lastDeckEmptyState = -1, lastChannelsEffectsState = -1;
    private int lastPlayGate = -1, lastFolderPrevGate = -1, lastFolderNextGate = -1;
    private AvConsole subscribedConsole;
    private readonly long[] stationKey = new long[PresetRows];
    private readonly List<int> broadcastIndices = new List<int>(8);

    public RadioMfdPanel(RadioManager radio)
        : base(MfdSlots.Rad, MfdStrings.Radio.Title, "BoscaliRadio.Screen", false, MfdMount.Host | MfdMount.Wrap,
            (AvIcon.Radio, "Broadcast"), (AvIcon.Antenna, "Military"), (AvIcon.Music, "Music"))
    {
        Rail = new MfdRailInfo(MfdStrings.Radio.Title, AvIcon.Radio, MfdRailGroup.System, 2);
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
        chips = null;
        onAirPart = null;
        dialStrip = deckStrip = queueStrip = militaryStrip = null;
        channelsHeading = null;
        volumeSlider = null;
        presetHeader = folderHeader = null;
        libraryActions = null;
        nowRow = null;
        deckBar = null;
        emptyCard = null;
        commsOffAlert = null;
        trackTable = null;
        deckRowBuffer.Clear();
        broadcastIndices.Clear();
        density = null;
        Array.Clear(stationRows, 0, stationRows.Length);
        Array.Clear(stationKey, 0, stationKey.Length);
        Array.Clear(channelRows, 0, channelRows.Length);
        presetShown = PresetRows;
        stationPage = 0;
        shownCommsAlert = 0;
        cachedBroadcastRev = cachedBroadcastCount = -1;
        lastPlayIconState = lastDeckIconState = -1;
        lastDeckEmptyState = lastChannelsEffectsState = -1;
        lastPlayGate = lastFolderPrevGate = lastFolderNextGate = -1;
        deckHadFolders = true;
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
        console.SetEyebrow(MfdStrings.Radio.System);
        chips = console.Chips(1);
        console.SetChipsShown(false);
        console.SetTabTip(TabReceiver, MfdStrings.Radio.TabReceiverTip);
        console.SetTabTip(TabChannels, MfdStrings.Radio.TabChannelsTip);
        console.SetTabTip(TabDeck, MfdStrings.Radio.TabDeckTip);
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
        Action ReceiverAction(Action<RadioManager> action) => () =>
        {
            if (manager == null) return;
            action(manager);
            RefreshReceiver();
        };

        onAirPart = p.Add(new RadioOnAirPart(p.Content));

        dialStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem(string.Empty, ReceiverAction(r => r.SeekStation(-1)), AvButtonStyle.Default, AvIcon.ChevronLeft, fixedWidth: 34f),
            new RadioStripItem(MfdStrings.Radio.PrevTrack, ReceiverAction(r => r.ChangeTrack(-1)), AvButtonStyle.Default, AvIcon.None, newGroup: true),
            new RadioStripItem(MfdStrings.Radio.Play, ReceiverAction(r => r.TogglePlayback()), AvButtonStyle.Primary, AvIcon.PlayerPlay, 1.1f),
            new RadioStripItem(MfdStrings.Radio.NextTrack, ReceiverAction(r => r.ChangeTrack(1)), AvButtonStyle.Default, AvIcon.None),
            new RadioStripItem(string.Empty, ReceiverAction(r => r.SeekStation(1)), AvButtonStyle.Default, AvIcon.ChevronRight, newGroup: true, fixedWidth: 34f),
            new RadioStripItem(MfdStrings.Radio.StopAll, ReceiverAction(r => r.StopAll()), AvButtonStyle.Default, AvIcon.PlayerStop, newGroup: true, fixedWidth: 108f)));

        volumeSlider = p.Add(new RadioVolumeSlider(p.Content, MfdStrings.Radio.BroadcastVolume, target =>
        {
            if (manager == null) return;
            float snapped = Mathf.Clamp01(Mathf.Round(target * 20f) / 20f);
            manager.NudgeVolume(snapped - manager.VolumeLevel);
            RefreshReceiver();
        }));

        presetHeader = p.Add(new AvKeyHeader(p.Content, AvIcon.ListDetails, MfdStrings.Radio.Stations,
            new AvControl.Spec(string.Empty, () => { if (stationPage > 0) stationPage--; RefreshReceiver(); }, AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec(string.Empty, () => { stationPage++; RefreshReceiver(); }, AvButtonStyle.Quiet, AvIcon.ChevronRight)));
        AvTip.Set(dialStrip[PrevStation].Rect, MfdStrings.Radio.PrevStationTip);
        AvTip.Set(dialStrip[PrevTrack].Rect, MfdStrings.Radio.PrevStationTrackTip);
        AvTip.Set(dialStrip[StationPlay].Rect, MfdStrings.Radio.PlayStationTip);
        AvTip.Set(dialStrip[NextTrack].Rect, MfdStrings.Radio.NextStationTrackTip);
        AvTip.Set(dialStrip[NextStation].Rect, MfdStrings.Radio.NextStationTip);
        AvTip.Set(dialStrip[StationStop].Rect, MfdStrings.Radio.StopBroadcastTip);
        AvTip.Set(volumeSlider.Rect, MfdStrings.Radio.VolumeTip);
        AvTip.Set(presetHeader[0].Rect, MfdStrings.Radio.PrevStationPageTip);
        AvTip.Set(presetHeader[1].Rect, MfdStrings.Radio.NextStationPageTip);
        for (int i = 0; i < PresetRows; i++)
        {
            int slot = i;
            stationRows[i] = p.Add(new RadioStationRow(p.Content, ReceiverAction(r =>
            {
                int listIdx = stationPage * presetShown + slot;
                if (listIdx >= 0 && listIdx < broadcastIndices.Count) r.SelectChannel(broadcastIndices[listIdx]);
            })));
        }
        p.Ticker.Add(TabReceiver, AvTickRate.Slow, RefreshReceiver);
    }

    private void RefreshReceiver()
    {
        if (manager == null || Console == null || onAirPart == null) return;
        UpdateHeaderChip();
        bool live = manager.IsEngaged && !manager.IsPaused;
        bool playlist = manager.IsPlaylistStation && !manager.NuclearBlackout;
        int selected = manager.SelectedChannel;

        RadioDial dial = manager.TunedDial;
        string stateWord = manager.NuclearBlackout ? MfdStrings.Radio.TunedStatic
            : live ? MfdStrings.Radio.TunedOnAir
            : manager.IsPaused ? MfdStrings.Radio.TunedPaused : MfdStrings.Radio.TunedIdle;
        if (playlist && manager.IsEngaged && manager.StationTrackCount > 0)
            stateWord = MfdStrings.Radio.StationStateTrack(stateWord, AvNum.Fixed(manager.StationTrackIndex + 1, 0), AvNum.Fixed(manager.StationTrackCount, 0));
        string subLine = manager.NuclearBlackout ? MfdStrings.Radio.SignalLost
            : manager.IsEngaged ? (!string.IsNullOrEmpty(manager.ShowLine) ? MfdStrings.Radio.ShowAndTrack(manager.ShowLine, manager.CurrentTrackTitle) : manager.CurrentTrackTitle)
            : manager.GetChannelSubtitle(selected);
        string bandWord = dial.Band == RadioBand.Mw ? MfdStrings.Radio.Khz : MfdStrings.Radio.Mhz;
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
            dial.FrequencyText, bandWord, dialNorm, sigBars, manager.NuclearBlackout, live, dial.Band);

        volumeSlider.Set(manager.VolumeLevel);

        bool canTune = manager.HasChannels && manager.BroadcastEnabled;
        dialStrip[PrevStation].Interactable = dialStrip[NextStation].Interactable = canTune;
        dialStrip.SetButtonShown(PrevTrack, playlist);
        dialStrip.SetButtonShown(NextTrack, playlist);
        dialStrip[PrevTrack].Interactable = dialStrip[NextTrack].Interactable = playlist && manager.CanChangeTrack;
        AvControl play = dialStrip[StationPlay];
        play.Label = live ? MfdStrings.Radio.Pause : manager.IsPaused ? MfdStrings.Radio.Resume : MfdStrings.Radio.Play;
        int nextPlayIcon = live ? 1 : 0;
        if (lastPlayIconState != nextPlayIcon)
        {
            lastPlayIconState = nextPlayIcon;
            play.SetIcon(live ? AvIcon.PlayerPause : AvIcon.PlayerPlay);
        }
        play.Latched = live;
        play.Interactable = canTune && (!manager.IsPlaylistStation || manager.StationTrackCount > 0);
        dialStrip[StationStop].Interactable = manager.IsEngaged || manager.DeckEngaged;

        int stationRev = manager.StationRevision;
        int channelCount = manager.ChannelCount;
        if (cachedBroadcastRev != stationRev || cachedBroadcastCount != channelCount)
        {
            cachedBroadcastRev = stationRev;
            cachedBroadcastCount = channelCount;
            broadcastIndices.Clear();
            for (int i = 0; i < channelCount; i++)
            {
                if (IsBroadcastStationName(manager.GetChannelName(i)))
                    broadcastIndices.Add(i);
            }
        }
        int listedCount = broadcastIndices.Count;
        int pages = System.Math.Max(1, (listedCount + presetShown - 1) / presetShown);
        stationPage = Mathf.Clamp(stationPage, 0, pages - 1);
        presetHeader.SetCaption(listedCount == 0 ? MfdStrings.Radio.NoStations
            : pages > 1 ? MfdStrings.Radio.Of(AvNum.Fixed(stationPage * presetShown + 1, 0), AvNum.Fixed(System.Math.Min(listedCount, (stationPage + 1) * presetShown), 0), AvNum.Fixed(listedCount, 0))
            : string.Empty);
        presetHeader[0].Interactable = stationPage > 0;
        presetHeader[1].Interactable = stationPage + 1 < pages;
        presetHeader.SetButtonShown(0, pages > 1);
        presetHeader.SetButtonShown(1, pages > 1);

        int visibleOnPage = Mathf.Clamp(listedCount - stationPage * presetShown, 0, presetShown);
        for (int i = 0; i < PresetRows; i++)
        {
            int listIdx = stationPage * presetShown + i;
            RadioStationRow row = stationRows[i];
            bool show = i < presetShown && listIdx < listedCount;
            row.SetShown(show);
            if (!show) continue;
            int index = broadcastIndices[listIdx];
            bool active = index == selected;
            bool last = i == visibleOnPage - 1;
            long key = ((long)(manager.StationRevision + 1) * 1000 + index + 1) * 4 + (active ? 2 : 0) + (last ? 1 : 0);
            if (stationKey[i] == key) continue;
            stationKey[i] = key;
            string name = manager.GetChannelName(index);
            row.Set(manager.GetChannelColor(index), RadioMonogram.FromName(name, manager.GetChannelCode(index)),
                name, manager.GetChannelSubtitle(index), manager.GetChannelDial(index).FrequencyText, active, !last);
        }
        string status = manager.NuclearBlackout || manager.IsEngaged || manager.IsPaused
            ? manager.Status
            : string.Equals(manager.Status, StatusChooseStationSentinel, StringComparison.Ordinal) ? string.Empty : manager.Status;
        Console.Footer.Set(status, manager.NuclearBlackout ? AvState.Danger : AvState.Inert);
    }

    private void BuildDeck(AvFlow p)
    {

        nowRow = p.Add(new AvRow(p.Content));
        deckBar = p.Add(new AvHazardBar(p.Content, MfdStrings.Radio.Position));

        deckStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.DeckPrevious(); }, AvButtonStyle.Default, AvIcon.ChevronLeft, fixedWidth: 34f),
            new RadioStripItem(MfdStrings.Radio.Play, () => { if (manager != null) manager.DeckTogglePlayback(); }, AvButtonStyle.Primary, AvIcon.PlayerPlay, 1.8f),
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.DeckNext(); }, AvButtonStyle.Default, AvIcon.ChevronRight, fixedWidth: 34f),
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.DeckStop(); }, AvButtonStyle.Quiet, AvIcon.PlayerStop, fixedWidth: 34f)));
        queueStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem(MfdStrings.Radio.Shuffle, () => { if (manager != null) manager.DeckToggleShuffle(); }, AvButtonStyle.Toggle, AvIcon.Refresh, 1f),
            new RadioStripItem(MfdStrings.Radio.Repeat, () => { if (manager != null) manager.DeckToggleRepeat(); }, AvButtonStyle.Toggle, AvIcon.History, 1f)));

        emptyCard = p.Add(new RadioEmptyCard(p.Content));
        libraryActions = p.Add(new AvButtons(p.Content, new[]
        {
            new AvControl.Spec(MfdStrings.Radio.OpenFolder, () => { if (manager != null) manager.OpenLibraryFolder(); }, AvButtonStyle.Primary, AvIcon.Folder),
            new AvControl.Spec(MfdStrings.Radio.Rescan, () => { if (manager != null) manager.Rescan(); }, AvButtonStyle.Default, AvIcon.Refresh)
        }));
        AvTip.Set(libraryActions.Controls[0].Rect, MfdStrings.Radio.OpenFolderTip);
        AvTip.Set(libraryActions.Controls[1].Rect, MfdStrings.Radio.RescanTip);

        folderHeader = p.Add(new AvKeyHeader(p.Content, AvIcon.Music, MfdStrings.Radio.Music,
            new AvControl.Spec(string.Empty, () => { NudgeFolder(-1); RefreshDeck(); }, AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec(string.Empty, () => { NudgeFolder(1); RefreshDeck(); }, AvButtonStyle.Quiet, AvIcon.ChevronRight),
            new AvControl.Spec(string.Empty, () => { if (manager != null) manager.Rescan(); }, AvButtonStyle.Quiet, AvIcon.Refresh),
            new AvControl.Spec(string.Empty, () => { if (manager != null) manager.OpenLibraryFolder(); }, AvButtonStyle.Quiet, AvIcon.Folder)));
        AvTip.Set(deckStrip[0].Rect, MfdStrings.Radio.PrevDeckTrackTip);
        AvTip.Set(deckStrip[2].Rect, MfdStrings.Radio.NextDeckTrackTip);
        AvTip.Set(deckStrip[3].Rect, MfdStrings.Radio.StopDeckTip);
        AvTip.Set(queueStrip[0].Rect, MfdStrings.Radio.ShuffleTip);
        AvTip.Set(queueStrip[1].Rect, MfdStrings.Radio.RepeatTip);
        AvTip.Set(folderHeader[2].Rect, MfdStrings.Radio.RescanTip);
        AvTip.Set(folderHeader[3].Rect, MfdStrings.Radio.OpenFolderTip);
        trackTable = p.Add(new AvTable<DeckTrackRow>(
            p.Content,
            p.Ticker,
            DeckPageSize,
            new[]
            {
                new AvColumn<DeckTrackRow>("#", r => r.Number, fixedWidth: 32f),
                new AvColumn<DeckTrackRow>(MfdStrings.Radio.TrackLabel, r => r.Title, weight: 1f),
            },
            rowState: r => r.Active ? AvState.Ready : AvState.Info,
            rowBadge: r => r.Active ? AvNum.Percent(r.Progress) : string.Empty));
        trackTable.EmptyText = string.Empty;
        trackTable.RowClicked += (_, row) => { if (manager != null) manager.DeckPlay(row.Index); };

        p.Ticker.Add(TabDeck, AvTickRate.Slow, RefreshDeck);
    }

    private void RefreshDeck()
    {
        if (manager == null || Console == null || nowRow == null) return;
        UpdateHeaderChip();

        int folders = manager.DeckFolderCount;
        bool hasFolders = folders > 0;
        int folder = manager.DeckFolder;
        int trackCount = manager.DeckTrackCount;
        int track = trackCount == 0 ? 0 : manager.DeckTrackIndex + 1;
        bool playing = manager.DeckEngaged;
        bool loaded = hasFolders && trackCount > 0;

        string trackTitle = loaded ? manager.DeckCurrentTitle : string.Empty;
        string position = loaded
            ? MfdStrings.Radio.TrackOf(AvNum.Fixed(track, 0), AvNum.Fixed(trackCount, 0))
            : string.Empty;
        string timeText = playing
            ? MfdStrings.Radio.ClockPair(AvNum.Clock(manager.DeckElapsed), AvNum.Clock(manager.DeckDuration))
            : MfdStrings.Radio.EmptyClockPair;
        nowRow.Set(trackTitle, position, string.Empty, playing ? AvState.Ready : AvState.Info);
        float progress = playing ? Mathf.Clamp01(manager.DeckProgress) : 0f;
        deckBar.Set(progress, timeText, playing ? AvState.Ready : AvState.Inert);

        nowRow.SetShown(loaded);
        deckBar.SetShown(playing);
        deckStrip.SetShown(loaded);
        queueStrip.SetShown(loaded);

        bool playEnabled = loaded;
        deckStrip[0].Interactable = playEnabled;
        AvControl play = deckStrip[1];
        play.Label = manager.DeckPaused ? MfdStrings.Radio.Resume : manager.DeckPlaying ? MfdStrings.Radio.Pause : hasFolders ? MfdStrings.Radio.Play : MfdStrings.Radio.NoLib;
        int nextDeckIcon = manager.DeckPlaying && !manager.DeckPaused ? 1 : 0;
        if (lastDeckIconState != nextDeckIcon)
        {
            lastDeckIconState = nextDeckIcon;
            play.SetIcon(nextDeckIcon == 1 ? AvIcon.PlayerPause : AvIcon.PlayerPlay);
        }
        Gate(play, ref lastPlayGate, playEnabled ? 1 : (hasFolders ? 2 : 3), playEnabled,
            MfdStrings.Radio.PlayTip, hasFolders ? MfdStrings.Radio.PlayNoTracksTip : MfdStrings.Radio.PlayNoLibraryTip);
        play.Latched = manager.DeckPlaying && !manager.DeckPaused;
        deckStrip[2].Interactable = playEnabled;
        deckStrip[3].Interactable = playing;

        AvControl shuffle = queueStrip[0];
        shuffle.Latched = manager.Shuffle;
        AvControl repeat = queueStrip[1];
        repeat.Latched = manager.RepeatTrack;

        folderHeader.SetTitle(hasFolders ? manager.DeckFolderName(folder) : MfdStrings.Radio.Music);
        folderHeader.SetCaption(FolderRangeText());
        libraryActions.SetShown(!hasFolders);
        folderHeader.SetShown(hasFolders);
        folderHeader.SetButtonShown(0, folders > 1);
        folderHeader.SetButtonShown(1, folders > 1);
        bool prevFolderOk = hasFolders && folder > 0;
        bool nextFolderOk = hasFolders && folder + 1 < folders;
        Gate(folderHeader[0], ref lastFolderPrevGate, prevFolderOk ? 1 : (hasFolders ? 2 : 3), prevFolderOk,
            MfdStrings.Radio.FolderPreviousTip, hasFolders ? MfdStrings.Radio.FirstFolderTip : MfdStrings.Radio.PlayNoTracksTip);
        Gate(folderHeader[1], ref lastFolderNextGate, nextFolderOk ? 1 : (hasFolders ? 2 : 3), nextFolderOk,
            MfdStrings.Radio.FolderNextTip, hasFolders ? MfdStrings.Radio.LastFolderTip : MfdStrings.Radio.PlayNoTracksTip);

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
                        Number = active ? MfdStrings.Radio.ActiveTrackMarker : AvNum.Fixed(i + 1, 0),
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
                    curr.Number = MfdStrings.Radio.ActiveTrackMarker;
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
        int nextEmptyState = !hasFolders ? 1 : trackCount == 0 ? 2 : 0;
        if (nextEmptyState != lastDeckEmptyState)
        {
            lastDeckEmptyState = nextEmptyState;
            if (nextEmptyState == 1)
            {
                emptyCard.Set(MfdStrings.Radio.NoMusicOnFile, MfdStrings.Radio.AddMusicHint);
                emptyCard.SetShown(true);
                AvTip.Set(emptyCard.Rect, MfdStrings.Radio.PutMp3OggOrWavFilesIn);
            }
            else if (nextEmptyState == 2)
            {
                emptyCard.Set(MfdStrings.Radio.FolderEmpty, "");
                emptyCard.SetShown(true);
                AvTip.Set(emptyCard.Rect, MfdStrings.Radio.ChooseAnotherFolderOrAddMp3Ogg);
            }
            else emptyCard.SetShown(false);
        }
        string deckFooter = hasFolders && (manager.NuclearBlackout || !string.Equals(manager.DeckStatus, StatusDeckStoppedSentinel, StringComparison.Ordinal))
            ? manager.DeckStatus
            : string.Empty;
        Console.Footer.Set(deckFooter, manager.NuclearBlackout ? AvState.Danger : AvState.Inert);
    }

    private int cachedDeckFolder = -1, cachedDeckCount = -1, cachedDeckRevision = -1, cachedDeckActive = -2, cachedDeckPercent = -2;

    private void BuildChannels(AvFlow p)
    {
        commsOffAlert = p.Add(new AvAlert(p.Content));

        militaryStrip = p.Add(new RadioStripPart(p.Content,
            new RadioStripItem(MfdStrings.Radio.MilitaryRx, () => { if (manager != null) manager.ToggleMilitary(); }, AvButtonStyle.Toggle, AvIcon.Antenna, 3.5f),
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.NudgeMilitaryVolume(-.1f); }, AvButtonStyle.Default, AvIcon.Minus, fixedWidth: 44f),
            new RadioStripItem(string.Empty, () => { if (manager != null) manager.NudgeMilitaryVolume(.1f); }, AvButtonStyle.Default, AvIcon.Plus, fixedWidth: 44f)));
        AvTip.Set(militaryStrip[0].Rect, MfdStrings.Radio.MilitaryRxTip);
        AvTip.Set(militaryStrip[1].Rect, MfdStrings.Radio.MilitaryVolDownTip);
        AvTip.Set(militaryStrip[2].Rect, MfdStrings.Radio.MilitaryVolUpTip);
        channelsHeading = p.Section(AvIcon.Headset, MfdStrings.Radio.Channels, string.Empty);

        for (int i = 0; i < channelRows.Length; i++)
        {
            int channel = i;
            RadioStripPart row = channelRows[i] = p.Add(new RadioStripPart(p.Content,
                new RadioStripItem(string.Empty, () => ToggleChannel(channel), AvButtonStyle.Toggle, AvIcon.Headset, 4f),
                new RadioStripItem(string.Empty, () => NudgeChannel(channel, -VolumeStep), AvButtonStyle.Quiet, AvIcon.Minus, fixedWidth: 44f),
                new RadioStripItem(string.Empty, () => NudgeChannel(channel, VolumeStep), AvButtonStyle.Quiet, AvIcon.Plus, fixedWidth: 44f),
                new RadioStripItem(string.Empty, null, AvButtonStyle.Quiet, AvIcon.Activity, fixedWidth: 36f)));
            AvTip.Set(row[0].Rect, MfdStrings.Radio.ChannelMuteTip);
            AvTip.Set(row[1].Rect, MfdStrings.Radio.ChannelVolDownTip);
            AvTip.Set(row[2].Rect, MfdStrings.Radio.ChannelVolUpTip);
            AvTip.Set(row[3].Rect, MfdStrings.Radio.ChannelActivityTip);
            row[3].Interactable = false;
        }

        density = p.Add(new AvSegmented(p.Content, MfdStrings.Radio.TrafficDensity, DensityNames,
            () => { ChatterService c = ChatterService.Instance; return c != null && c.Active ? (int)c.Density : -1; },
            choice => { ChatterService c = ChatterService.Instance; if (c != null && c.Active) c.Density = (ChatterDensity)choice; }));
        AvTip.Set(density.Rect, MfdStrings.Radio.DensityTip);
        p.Ticker.Add(TabChannels, AvTickRate.Slow, RefreshChannels);
    }

    private void RefreshChannels()
    {
        if (Console == null || commsOffAlert == null) return;
        UpdateHeaderChip();
        bool rxOn = manager == null || manager.ReceiveMilitary;
        bool blackout = manager != null && manager.NuclearBlackout;
        ChatterService chatter = ChatterService.Instance;
        bool live = chatter != null && chatter.Active;
        bool radioLevelOff = live && rxOn && !blackout && chatter.Director != null && chatter.Director.Level == ChatterLevel.Off;
        bool controlsActive = rxOn && !radioLevelOff;

        if (manager != null && militaryStrip != null)
        {
            militaryStrip[0].Label = rxOn ? MfdStrings.Radio.MilitaryRxFormat(AvNum.Percent(manager.MilitaryVolume)) : MfdStrings.Radio.MilitaryRxOff;
            militaryStrip[0].Latched = rxOn;
            militaryStrip[1].Interactable = controlsActive;
            militaryStrip[2].Interactable = controlsActive;
        }
        int nextAlert = !live ? 1 : radioLevelOff ? 2 : 0;
        if (nextAlert != shownCommsAlert)
        {
            shownCommsAlert = nextAlert;
            if (nextAlert == 1)
                commsOffAlert.Show(AvIcon.Antenna, MfdStrings.Radio.CommsModuleOff, MfdStrings.Radio.MilitaryRadioChatterIsNotLoadedFor, AvState.Caution);
            else if (nextAlert == 2)
                commsOffAlert.Show(AvIcon.Antenna, MfdStrings.Radio.RadioLevelOffTitle, MfdStrings.Radio.RadioLevelOffDetail, AvState.Caution);
            else
                commsOffAlert.Hide();
        }

        int receiving = 0;
        int count = live ? chatter.ChannelCount : 0;
        for (int i = 0; i < channelRows.Length; i++)
        {
            RadioStripPart row = channelRows[i];
            bool shown = live && i < count;
            row.SetShown(shown);
            if (!shown) continue;
            bool on = chatter.ChannelEnabled(i);
            if (on && controlsActive) receiving++;
            row[0].Label = on ? MfdStrings.Radio.ChannelLabelPercent(chatter.ChannelLabel(i), AvNum.Percent(chatter.ChannelVolume(i))) : MfdStrings.Radio.Off(chatter.ChannelLabel(i));
            row[0].Latched = on && controlsActive;
            row[0].Interactable = controlsActive;
            row[1].Interactable = controlsActive && on;
            row[2].Interactable = controlsActive && on;
            row[3].Latched = controlsActive && on && chatter.SecondsSinceAired(i) < ActivitySeconds;
        }

        channelsHeading.SetShown(live);
        if (live)
        {
            channelsHeading.SetCaption(MfdStrings.Radio.ChannelsOn(AvNum.Fixed(receiving, 0), AvNum.Fixed(count, 0)));
            int effectsState = chatter.EffectsEnabled ? 1 : 0;
            if (effectsState != lastChannelsEffectsState)
            {
                lastChannelsEffectsState = effectsState;
                AvTip.Set(channelsHeading.Rect, effectsState == 1 ? MfdStrings.Radio.EffectsOnTip : MfdStrings.Radio.EffectsOffTip);
            }
        }

        density.SetShown(live);
        if (live) density.Refresh();
        Console.Footer.Set(string.Empty, AvState.Inert);
    }

    private static bool IsBroadcastStationName(string name) =>
        string.Equals(name, BuiltInStationRules.RepublicName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, BuiltInStationRules.StateName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, BuiltInStationRules.BaseName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, BuiltInStationRules.BasegameName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, BuiltInStationRules.HeatName, StringComparison.OrdinalIgnoreCase);

    private void UpdateHeaderChip()
    {
        if (Console == null || manager == null) return;
        bool live = manager.IsEngaged && !manager.IsPaused;
        bool deckPlaying = manager.DeckPlaying && !manager.DeckPaused;
        bool showChip = manager.NuclearBlackout || live || deckPlaying;
        Console.SetChipsShown(showChip);
        if (showChip && chips != null && chips.Length > 0)
        {
            if (manager.NuclearBlackout) chips[0].Set(MfdStrings.Radio.SignalLostLabel, AvState.Danger);
            else chips[0].Set(MfdStrings.Radio.ReceivingLabel, AvState.Ready);
        }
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


    private void NudgeFolder(int direction)
    {
        if (manager == null || manager.DeckFolderCount == 0) return;
        manager.DeckSelectFolder(Mathf.Clamp(manager.DeckFolder + direction, 0, manager.DeckFolderCount - 1));
        if (trackTable != null && trackTable.Page > 0) trackTable.Reveal(0);
    }

    private string FolderRangeText()
    {
        if (manager == null || manager.DeckFolderCount == 0) return string.Empty;
        return MfdStrings.Radio.TrkFormat(AvNum.Fixed(manager.DeckFolder + 1, 0), AvNum.Fixed(manager.DeckFolderCount, 0), AvNum.Fixed(manager.DeckTrackCount, 0));
    }

    private static void Gate(AvControl control, ref int cachedState, int stateKey, bool enabled, string yes, string no)
    {
        control.Interactable = enabled;
        if (cachedState == stateKey) return;
        cachedState = stateKey;
        AvTip.Set(control.Rect, enabled ? yes : no);
    }
}
