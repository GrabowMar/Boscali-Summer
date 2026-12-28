using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Storage;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Radio.Domain;

namespace BoscaliSummer.Features.Radio.Runtime;

/// <summary>
/// Runs station music and the player's own music deck: tuning, next track, adverts between songs, silencing the game's
/// soundtrack, and static after an SA-74N nuclear strike.
/// </summary>
internal sealed class RadioManager : MonoBehaviour, ISceneService
{
    private const float HoldSweepSeconds = 0.5f;
    private const float DeckCrossfadeSeconds = 0.4f;
    private const string EmbeddedPrefix = "embedded:";

    private sealed class VanillaMusicHold
    {
        private bool receiver;
        private bool deck;

        public bool Held => receiver || deck;
        public void EngageReceiver() => receiver = true;
        public void ReleaseReceiver() => receiver = false;
        public void SetDeckEngaged(bool engaged) => deck = engaged;
        public void Reset() { receiver = false; deck = false; }
    }

    private sealed class StationCursor
    {
        public int Track, Break;
        public bool Music;
        public float Elapsed, Duration, LeftAt;
    }

    public static RadioManager Active { get; private set; }

    private RadioSettings settings;
    private ManualLogSource log;
    private PortLease<IRadioRemotePort> remoteLease;
    private PortLease<IRadioExtendedPort> extendedLease;
    private IRadioRemotePort remotePort;
    private IRadioExtendedPort extendedPort;
    private RadioLibrary localLibrary;
    private RadioStation[] stations = Array.Empty<RadioStation>();
    private string libraryPath;
    private RadioProgram receiver, deck;
    private HeatRadio heat;
    private string status = "Choose a station", programText = string.Empty;
    private int selectedChannel, selectedTrack, stationRevision;
    private RadioDial tunedDial = RadioDial.Fm(88500);
    private readonly VanillaMusicHold hold = new VanillaMusicHold();
    private string deckStatus = "Deck stopped";
    private int deckFolder, deckTrack;
    private int deckLastClipGen = -1, deckCrossfadeClipGen = -1, deckLastErrorRev, deckCrossfadeFailures;
    private float nextDeckAdvanceAt, retryReceiverAt;
    private int receiverErrorRevision, failedTracks;
    private bool gameMusicTuned, pauseRequested;
    private bool configured, vanillaHeld;
    private AudioClip interruptedVanillaClip, deferredVanillaClip;
    private float interruptedVanillaTime, deferredVanillaPriority, nextVanillaSweep;
    private bool interruptedVanillaLoop, deferredVanillaRepeat, deferredVanillaCrossfade;
    private float nextProgramRefresh;
    private AudioSource aftermathStatic;
    private int aftermathRevision;
    private int aftermathPhase;
    private float aftermathGhostAt;
    private bool aftermathTrackOn, aftermathTrackServed;
    private const float AftermathTrackWindow = 10f;
    private readonly Queue<RadioStationTrack> breakQueue = new Queue<RadioStationTrack>();
    private RadioStationTrack segmentTrack;
    private int breakIndex;
    private readonly Dictionary<string, StationCursor> cursors = new Dictionary<string, StationCursor>();

    public int ChannelCount => stations.Length;
    public bool HasChannels => ChannelCount > 0;
    public bool BroadcastEnabled => settings != null && settings.Enabled.Value && MissionProfile.AllowsModule("radio");
    public int SelectedChannel => selectedChannel;
    public int StationRevision => stationRevision;
    public string Status => RadioAftermath.Active ? "SA-74N · SIGNAL LOST" : HeatTuned ? HeatStatus : status;
    public string CurrentProgram => RadioAftermath.Active ? "COMMUNICATIONS BLACKOUT" : programText;
    public bool IsEngaged => gameMusicTuned || HeatTuned || (receiver != null && receiver.Engaged);
    // The radio or deck is holding the game's music; 0.35's dynamic layers and map zones read this through the music patches.
    internal static bool HoldsVanilla => Active != null && Active.vanillaHeld;
    public bool IsPaused => HeatTuned ? heat.Paused : receiver != null && receiver.IsPaused;
    private bool HeatTuned => heat != null && heat.Tuned;
    private string HeatStatus => heat.Failed ? "Heat music could not be loaded"
        : heat.Paused ? "Station paused"
        : heat.Level > 0 ? "Heat · " + HeatMusic.Name(heat.Level)
        : float.IsNaN(WingRosterState.Heat) ? "Enemy ace hunts are off · No heat to follow"
        : "No heat · Game music until they notice you";
    public RadioDial TunedDial => tunedDial;
    public float VolumeLevel => settings?.Volume.Value ?? 1f;
    public float Progress => HeatTuned ? heat.Level / (float)HeatMusic.Levels : receiver?.Progress ?? 0f;
    public string CurrentChannelName => CurrentChannel()?.Name ?? "NO STATION";
    public string CurrentChannelCode => CurrentChannel()?.Code ?? "--";
    public string CurrentTrackTitle => RadioAftermath.Active ? "STATIC / NO BROADCAST" : gameMusicTuned ? "GAME MUSIC" : HeatTuned && !heat.Playing && !heat.Paused ? "STANDBY" : CurrentTrack()?.Title ?? "NO TRACK";
    public Color CurrentChannelColor => GetChannelColor(selectedChannel);
    public bool IsPlaylistStation => BuiltInStationRules.IsPlaylist(CurrentStationId);
    public int StationTrackCount => CurrentChannel()?.Tracks.Length ?? 0;
    public int StationTrackIndex => StationTrackCount > 0 ? selectedTrack : -1;
    public bool CanChangeTrack => BroadcastEnabled && !NuclearBlackout && IsPlaylistStation && StationTrackCount > 1;
    public bool IsTalking => !RadioAftermath.Active && segmentTrack != null;
    public string ShowLine => CurrentProgram;
    public bool Shuffle => settings != null && settings.Shuffle.Value;
    public bool RepeatTrack => settings != null && settings.RepeatTrack.Value;
    public bool ReceiveMilitary => settings == null || settings.ReceiveMilitary.Value;
    public bool NuclearBlackout => RadioAftermath.Active;
    public float MilitaryVolume => settings?.MilitaryVolume.Value ?? 0.9f;

    public void ToggleMilitary()
    {
        if (settings != null) settings.ReceiveMilitary.Value = !ReceiveMilitary;
    }
    public void NudgeMilitaryVolume(float delta) => settings.MilitaryVolume.Value = Mathf.Clamp01(MilitaryVolume + delta);
    public string GetChannelCode(int index) => index >= 0 && index < ChannelCount ? stations[index].Code : "--";
    public string GetChannelName(int index) => index >= 0 && index < ChannelCount ? stations[index].Name : string.Empty;
    public RadioDial GetChannelDial(int index) => index >= 0 && index < ChannelCount ? stations[index].Dial : RadioDial.Fm(88500);

    public string GetChannelSubtitle(int index)
    {
        if (index < 0 || index >= ChannelCount) return string.Empty;
        int count = stations[index].Tracks.Length;
        switch (stations[index].Id)
        {
            case BuiltInStationRules.AgrapolId: return "BDF · Republic music / ads / news";
            case BuiltInStationRules.MarisId: return "State broadcast · music / ads / news";
            case BuiltInStationRules.BaseId: return "Mercenary group station · open to every faction";
            case BuiltInStationRules.BasegameId: return "Nuclear Option soundtrack · follows the fight";
            case BuiltInStationRules.HeatId: return "Chase music · rises with your heat";
            case BuiltInStationRules.CustomId: return count == 0 ? "Add songs on the Music tab, then rescan"
                : "Imported music · " + count + (count == 1 ? " track" : " tracks");
            default: return "Local music · " + count + (count == 1 ? " track" : " tracks");
        }
    }

    public Color GetChannelColor(int index)
    {
        if (index < 0 || index >= ChannelCount) return new Color(0.45f, 0.95f, 0.55f);
        switch (stations[index].Id)
        {
            case BuiltInStationRules.AgrapolId: return new Color(0.95f, 0.77f, 0.43f);
            case BuiltInStationRules.MarisId: return new Color(0.89f, 0.41f, 0.41f);
            case BuiltInStationRules.BaseId: return new Color(0.62f, 0.80f, 0.88f);
            case BuiltInStationRules.BasegameId: return new Color(0.54f, 0.73f, 1f);
            case BuiltInStationRules.HeatId: return new Color(1f, 0.55f, 0.20f);
            case BuiltInStationRules.CustomId: return new Color(0.42f, 0.93f, 0.75f);
            default: return new Color(0.45f, 0.95f, 0.55f);
        }
    }

    public int DeckFolderCount => localLibrary == null ? 0 : localLibrary.Channels.Length;
    public int DeckFolder => Mathf.Clamp(deckFolder, 0, Math.Max(0, DeckFolderCount - 1));
    public int DeckTrackIndex => DeckTrackCount == 0 ? -1 : Mathf.Clamp(deckTrack, 0, DeckTrackCount - 1);
    public int DeckTrackCount => DeckFolderTrackCount(DeckFolder);
    public string DeckStatus => RadioAftermath.Active ? "Signal lost · static only" : deckStatus;
    public bool DeckEngaged => deck.Engaged;
    public bool DeckPlaying => deck.IsPlaying;
    public bool DeckPaused => deck.IsPaused;
    public float DeckElapsed => deck.Elapsed;
    public float DeckDuration => deck.Duration;
    public float DeckProgress => deck.Progress;

    public string DeckCurrentTitle
    {
        get
        {
            if (RadioAftermath.Active) return "STATIC / SIGNAL LOST";
            RadioTrack track = DeckTrackAt(DeckFolder, deckTrack);
            return track == null ? "NO TRACK" : track.Title;
        }
    }

    public string DeckFolderName(int index) =>
        index >= 0 && index < DeckFolderCount ? localLibrary.Channels[index].Name : string.Empty;

    public int DeckFolderTrackCount(int index) =>
        index >= 0 && index < DeckFolderCount ? localLibrary.Channels[index].Tracks.Length : 0;

    public string DeckTrackTitle(int index)
    {
        RadioTrack track = DeckTrackAt(DeckFolder, index);
        return track == null ? string.Empty : track.Title;
    }

    internal void Configure(
        RadioSettings radioSettings,
        ManualLogSource logger,
        PortLease<IRadioRemotePort> remote = null,
        PortLease<IRadioExtendedPort> extended = null)
    {
        settings = radioSettings ?? throw new ArgumentNullException(nameof(radioSettings));
        log = logger;
        remoteLease = remote;
        extendedLease = extended;
        remotePort = new RadioRemotePortAdapter(this);
        extendedPort = new RadioExtendedPortAdapter(this);
        libraryPath = ModFolders.UserContent("Music", log);
        receiver = new RadioProgram(this, gameObject, "BoscaliRadio", log);
        deck = new RadioProgram(this, gameObject, "BoscaliDeck", log);
        heat = new HeatRadio(gameObject, log);
        receiver.SetCrossfade(settings.CrossfadeSeconds.Value);
        deck.SetCrossfade(DeckCrossfadeSeconds);
        configured = true;
        Active = this;

        MissionProfile.Changed += OnProfileChanged;
        ApplyProfile(MissionProfile.AllowsModule("radio"));
    }

    private void OnProfileChanged() => ApplyProfile(MissionProfile.AllowsModule("radio"));

    private void ApplyProfile(bool allow)
    {
        if (!configured) return;
        if (!allow || GameManager.IsHeadless)
        {
            StopAll();
            if (aftermathStatic != null) { aftermathStatic.Stop(); aftermathStatic.volume = 0f; }
            EndVanillaHold();
            UnbindRemote();
            enabled = false;
            return;
        }

        BindRemote();
        enabled = true;
        if (localLibrary == null && settings.Enabled.Value) ScanLibrary();
        else if (stations.Length == 0) BuildStations();
    }

    private void BindRemote()
    {
        remoteLease?.Set(remotePort);
        extendedLease?.Set(extendedPort);
    }

    private void UnbindRemote()
    {
        remoteLease?.Clear();
        extendedLease?.Clear();
    }

    private sealed class RadioRemotePortAdapter : IRadioRemotePort
    {
        private readonly RadioManager owner;

        public RadioRemotePortAdapter(RadioManager owner) => this.owner = owner;

        public bool DeckAvailable => owner != null && (owner.IsEngaged ? owner.CanChangeTrack : owner.DeckTrackCount > 0);
        public bool DeckPlaying => owner != null && (owner.IsEngaged ? owner.IsPlaylistStation && !owner.IsPaused : owner.DeckPlaying);
        public string DeckTitle => owner != null ? (owner.IsEngaged ? owner.CurrentTrackTitle : owner.DeckCurrentTitle) : string.Empty;

        public void DeckTogglePlayback()
        {
            if (owner == null) return;
            if (!owner.IsEngaged) owner.DeckTogglePlayback();
            else if (owner.IsPlaylistStation) owner.TogglePlayback();
        }

        public void DeckNext()
        {
            if (owner == null) return;
            if (owner.IsEngaged) owner.ChangeTrack(1);
            else owner.DeckNext();
        }

        public void DeckPrevious()
        {
            if (owner == null) return;
            if (owner.IsEngaged) owner.ChangeTrack(-1);
            else owner.DeckPrevious();
        }

        public bool ReceiverAvailable => owner != null && owner.HasChannels;
        public bool ReceiverOn => owner != null && owner.IsEngaged;
        public string ReceiverStation => owner != null ? owner.CurrentChannelName : string.Empty;

        public void ReceiverToggle()
        {
            if (owner == null) return;
            if (owner.IsEngaged) owner.Stop();
            else owner.TogglePlayback();
        }

        public void ReceiverSeek(int direction) { if (owner != null) owner.SeekStation(direction); }
    }

    private sealed class RadioExtendedPortAdapter : IRadioExtendedPort
    {
        private readonly RadioManager owner;

        public RadioExtendedPortAdapter(RadioManager owner) => this.owner = owner;

        public bool MilitaryChatterOn => owner != null && owner.ReceiveMilitary;
        public void ToggleMilitaryChatter() { if (owner != null) owner.ToggleMilitary(); }
        public int StationCount => owner != null ? owner.ChannelCount : 0;
    }

    public bool ReadScopeGauge(out GaugeSpec gauge)
    {
        gauge = default;
        if (!MissionProfile.AllowsModule("radio") || !IsEngaged || IsPaused) return false;
        gauge = new GaugeSpec
        {
            Id = "radio",
            Label = "RADIO",
            Kind = GaugeKind.Bars,
            Value = 1f,
            Text = CurrentChannelName,
            Sub = IsTalking ? "BROADCAST" : "MUSIC",
            Tone = ScopeTone.Ink,
            Rank = 50
        };
        return true;
    }

    public void ResetForScene()
    {
        if (aftermathStatic != null) aftermathStatic.Stop();
        aftermathRevision = -1;
        aftermathPhase = 0;
        aftermathGhostAt = 0f;
        aftermathTrackOn = aftermathTrackServed = false;
        receiver?.Stop();
        deck?.Stop();
        heat?.Stop();
        status = "Choose a station";
        deckStatus = "Deck stopped";
        nextDeckAdvanceAt = 0f;
        deckLastClipGen = deckCrossfadeClipGen = -1;
        deckCrossfadeFailures = 0;
        hold.Reset();
        receiver?.SetMuted(false);
        deck?.SetMuted(false);
        ClearBreak();
        cursors.Clear();
        selectedTrack = breakIndex = 0;
        ResetReceiverAdvance();
        programText = string.Empty;
        nextProgramRefresh = 0f;

        interruptedVanillaClip = deferredVanillaClip = null;
        vanillaHeld = false;
        nextVanillaSweep = 0f;
        if (!configured || GameManager.IsHeadless || !MissionProfile.AllowsModule("radio"))
        {
            UnbindRemote();
            enabled = false;
            return;
        }
        BindRemote();
        enabled = true;
        if (localLibrary == null && settings.Enabled.Value) ScanLibrary(); else BuildStations();
    }

    private void Update()
    {
        if (!configured || GameManager.IsHeadless || !MissionProfile.AllowsModule("radio")) return;
        bool blackout = RadioAftermath.Active;
        receiver.SetMuted(blackout && !aftermathTrackOn);
        deck.SetMuted(blackout);
        if (blackout && aftermathRevision != RadioAftermath.Revision)
        {
            aftermathRevision = RadioAftermath.Revision;
            ResetReceiverAdvance();
            ClearBreak();
            cursors.Clear();
        }
        UpdateAftermathTrack(blackout);
        if (settings.Enabled.Value && !blackout)
        {
            ProgramTick();
            AdvanceReceiverIfDue();
            AdvanceDeckIfDue();
        }
        else if (!settings.Enabled.Value && (receiver.Engaged || deck.Engaged || gameMusicTuned || heat.Tuned || retryReceiverAt > 0f)) StopAll();
        receiver.SetVolume(Volume);
        deck.SetVolume(Volume);
        TickHeat(blackout);
        UpdateAftermathStatic();
        SyncVanillaHold();
    }

    private void TickHeat(bool blackout)
    {
        if (!heat.Tuned) return;
        float volume = blackout ? 0f : Volume * AudioMixerVolume.GetPref(AudioMixerVolume.Master) * AudioMixerVolume.GetPref(AudioMixerVolume.Music);
        if (heat.Tick(WingRosterState.Heat, WingRosterState.HuntActive, volume))
        {
            selectedTrack = BuiltInStationRules.Step(selectedTrack, StationTrackCount, 1);
            heat.Tune(selectedTrack, false);
        }
        // Between chases the game keeps its own music.
        if (heat.Playing || heat.Paused) hold.EngageReceiver();
        else hold.ReleaseReceiver();
    }

    private void OnDestroy()
    {
        MissionProfile.Changed -= OnProfileChanged;
        if (aftermathStatic != null)
        {
            aftermathStatic.Stop();
            aftermathStatic.clip = null;
            Destroy(aftermathStatic);
            aftermathStatic = null;
        }
        hold.Reset();
        receiver?.Dispose();
        deck?.Dispose();
        heat?.Dispose();
        receiver = deck = null;
        heat = null;
        if (vanillaHeld) { vanillaHeld = false; ReleaseVanillaHold(); }
        ClearBreak();
        cursors.Clear();
        localLibrary = null;
        stations = Array.Empty<RadioStation>();
        settings = null;
        log = null;
        if (ReferenceEquals(Active, this))
        {
            UnbindRemote();
            Active = null;
        }
        remoteLease = null;
        extendedLease = null;
        remotePort = null;
        extendedPort = null;
    }

    private void OnDisable() { if (aftermathStatic != null) aftermathStatic.Stop(); }

    private bool NuclearListening => MissionProfile.AllowsModule("radio") && RadioAftermath.Active && ReceiveMilitary && MilitaryVolume > 0f;

    private void UpdateAftermathStatic()
    {
        float station = BroadcastEnabled && (receiver.Engaged && !receiver.IsPaused || heat.Tuned && !heat.Paused || deck.Engaged && !deck.IsPaused)
            ? Volume * AudioMixerVolume.GetPref(AudioMixerVolume.Music) : 0f;
        float wanted = RadioAftermath.Active ? Mathf.Max(station, ReceiveMilitary ? MilitaryVolume * .45f : 0f) : 0f;
        bool silent = RadioAftermath.Silent(Time.time);

        if (silent) wanted *= .32f + .26f * Mathf.Sin(Time.time * .19f) + .10f * Mathf.Sin(Time.time * .53f + 1.3f);
        if (!RadioAftermath.Active) aftermathPhase = 0;
        if (wanted <= 0f)
        {
            if (aftermathStatic != null) { aftermathStatic.Stop(); aftermathStatic.volume = 0f; }
            return;
        }
        if (aftermathStatic == null)
        {
            AudioClip clip = SfxClips.Get("nuclear-radio-static");
            if (clip == null) return;
            aftermathStatic = gameObject.AddComponent<AudioSource>();
            aftermathStatic.clip = clip;
            AvAudioSynth.Configure2D(aftermathStatic, loop: true, priority: 32);
            aftermathStatic.volume = 0f;
        }
        if (!AudioKit.Route(aftermathStatic, AudioMixerKind.Interface)) return;
        aftermathStatic.volume = Mathf.MoveTowards(aftermathStatic.volume, wanted, Time.unscaledDeltaTime * 4f);
        if (!aftermathStatic.isPlaying) aftermathStatic.Play();

        int phase = silent ? 2 : Time.time < RadioAftermath.SilenceUntil ? 1 : 3;
        if (phase != aftermathPhase)
        {
            float into = Time.time - RadioAftermath.StartedAt;
            if (phase == 1 && into < 2f) Cue("emp-crack", 1f);
            if (phase == 2 && into < RadioAftermath.PanicSeconds + 2f) Cue("emp-grid-die", 1f);
            aftermathPhase = phase;
            aftermathGhostAt = Time.time + 35f;
        }
        if (silent && Time.time >= aftermathGhostAt)
        {
            Cue("emp-crack", .3f);
            aftermathGhostAt = Time.time + 45f + 40f * Mathf.Abs(Mathf.Sin(Time.time * 12.9898f));
        }
    }

    private void Cue(string clipName, float gain)
    {
        AudioClip clip = SfxClips.Get(clipName);
        float level = ReceiveMilitary ? MilitaryVolume : Volume;
        if (clip != null && aftermathStatic != null && level > 0f)
            aftermathStatic.PlayOneShot(clip, gain * Mathf.Clamp01(level) / Mathf.Max(.05f, aftermathStatic.volume));
    }

    // The one broadcast that survives a strike: it airs once over the static bed, then the station is static only.
    private void UpdateAftermathTrack(bool blackout)
    {
        if (!blackout)
        {
            aftermathTrackServed = false;
            if (aftermathTrackOn)
            {
                aftermathTrackOn = false;
                receiver.Stop();
                hold.ReleaseReceiver();
            }
            return;
        }
        if (aftermathTrackOn)
        {
            if (receiver.Finished || !receiver.Engaged)
            {
                aftermathTrackOn = false;
                PlayStaticReceiver();
            }
            return;
        }
        if (aftermathTrackServed || !settings.Enabled.Value || !receiver.Engaged || receiver.IsPaused || deck.Engaged) return;
        aftermathTrackServed = true;
        if (!BuiltInStationRules.IsBroadcast(CurrentStationId) || Time.time - RadioAftermath.StartedAt > AftermathTrackWindow) return;

        string path = RadioBroadcastSegments.AftermathTrack();
        if (path == null) return;
        ClearBreak();
        receiver.Stop();
        receiver.SetCrossfade(0f);
        if (!receiver.PlayFile(path, Path.GetExtension(path), "Footsteps in the Ash", 0f, false)) { PlayStaticReceiver(); return; }
        aftermathTrackOn = true;
        hold.EngageReceiver();
        SyncVanillaHold();
    }

    private void PlayStaticReceiver()
    {
        if (aftermathTrackOn && receiver.Engaged) return;
        deck.Stop();
        ClearBreak();
        receiver.SetMuted(true);
        receiver.SetCrossfade(0f);
        if (receiver.PlayClip(SfxClips.Get("nuclear-radio-static"), false, 0f, false)) hold.EngageReceiver();
        SyncVanillaHold();
    }

    public void SelectChannel(int index)
    {
        if (!BroadcastEnabled || index < 0 || index >= ChannelCount) return;
        if (index != selectedChannel) SelectChannelInternal(index);
        if (!receiver.Engaged && !heat.Tuned) PlayOnTune();
    }

    public void SeekStation(int direction)
    {
        if (!HasChannels || direction == 0) return;
        int index = selectedChannel;
        for (int i = 0; i < ChannelCount; i++)
        {
            index = BuiltInStationRules.Step(index, ChannelCount, direction);
            if (stations[index].Tracks.Length == 0 && stations[index].Id != BuiltInStationRules.BasegameId) continue;
            SelectChannel(index);
            return;
        }
    }

    public void ChangeTrack(int direction)
    {
        if (!CanChangeTrack || direction == 0) return;
        bool paused = IsPaused || pauseRequested;
        ResetReceiverAdvance();
        cursors.Remove(CurrentStationId);
        selectedTrack = BuiltInStationRules.Step(selectedTrack, StationTrackCount, direction);
        PlayCurrent(paused: paused);
    }

    public void TogglePlayback()
    {
        if (!BroadcastEnabled) return;
        if (heat.Tuned) heat.SetPaused(!heat.Paused);
        else if (receiver.IsPlaying) { receiver.Pause(); status = "Station paused"; }
        else if (receiver.IsPaused) { deck.Stop(); receiver.Resume(); pauseRequested = false; status = "On air"; }
        else if (!receiver.Engaged) PlayOnTune();
    }

    public void Stop()
    {
        SaveCursor();
        ResetReceiverAdvance();
        aftermathTrackOn = false;
        receiver?.Stop();
        heat?.Stop();
        hold.ReleaseReceiver();
        status = "Station off";
        SyncVanillaHold();
    }

    public void DeckToggleShuffle()
    {
        settings.Shuffle.Value = !settings.Shuffle.Value;
        status = settings.Shuffle.Value ? "Shuffle enabled" : "Shuffle disabled";
        deckStatus = status;
    }

    public void DeckToggleRepeat()
    {
        settings.RepeatTrack.Value = !settings.RepeatTrack.Value;
        status = settings.RepeatTrack.Value ? "Repeat enabled" : "Repeat disabled";
        deckStatus = status;
    }

    public void Rescan() { StopAll(); cursors.Clear(); ScanLibrary(); }

    public void OpenLibraryFolder()
    {
        try
        {
            RadioLibrary.EnsureStarterLayout(libraryPath, log);
            Application.OpenURL(new Uri(libraryPath).AbsoluteUri);
            status = "Opened music folder";
            deckStatus = status;
        }
        catch (Exception e)
        {
            status = "Could not open music folder";
            log?.LogWarning("Radio station folder could not be opened: " + e.Message);
        }
    }

    public void NudgeVolume(float delta)
    {
        if (settings == null || delta == 0f) return;
        settings.Volume.Value = Mathf.Clamp01(settings.Volume.Value + delta);
        status = "Volume " + Mathf.RoundToInt(settings.Volume.Value * 100f) + "%";
    }

    public void DeckSelectFolder(int index)
    {
        if (index < 0 || index >= DeckFolderCount) return;
        deckFolder = index;
        deckTrack = 0;
        nextDeckAdvanceAt = 0f;
        deckCrossfadeClipGen = -1;
        deckCrossfadeFailures = 0;
        int tracks = DeckFolderTrackCount(index);
        deckStatus = DeckFolderName(index) + " · " + tracks + (tracks == 1 ? " track" : " tracks");
    }

    public void DeckPlay(int trackIndex)
    {
        if (!BroadcastEnabled) return;
        RadioTrack track = DeckTrackAt(DeckFolder, trackIndex);
        if (track == null)
        {
            deckStatus = "No tracks in this folder";
            return;
        }
        deckTrack = trackIndex;
        deck.SetMuted(RadioAftermath.Active);
        bool started = RadioAftermath.Active ? deck.PlayClip(SfxClips.Get("nuclear-radio-static"), false, 0f, false)
            : deck.PlayFile(track.Path, track.Extension, track.Title, 0f, false);
        if (!started)
        {
            deckStatus = deck.LastError ?? "Could not open " + track.Title;
            return;
        }
        deckStatus = "Playing " + track.Title;
        Stop();
    }

    public void DeckTogglePlayback()
    {
        if (!BroadcastEnabled) return;
        if (deck.IsPlaying)
        {
            deck.Pause();
            deckStatus = "Paused";
            return;
        }
        if (deck.IsPaused)
        {
            Stop();
            deck.Resume();
            deckStatus = "Playing " + DeckCurrentTitle;
            return;
        }
        Stop();
        DeckPlay(deckTrack);
    }

    public void DeckStop()
    {
        deck.Stop();
        nextDeckAdvanceAt = 0f;
        deckCrossfadeClipGen = -1;
        deckCrossfadeFailures = 0;
        deckStatus = "Deck stopped";
        SyncVanillaHold();
    }

    public void StopAll()
    {
        Stop();
        DeckStop();
    }

    public void DeckNext()
    {
        if (!BroadcastEnabled) return;
        int count = DeckTrackCount;
        if (count == 0) return;
        int next = settings.Shuffle.Value && count > 1
            ? ShuffleIndex(count, DeckTrackIndex)
            : (DeckTrackIndex + 1) % count;
        DeckPlay(next);
    }

    public void DeckPrevious()
    {
        if (!BroadcastEnabled) return;
        int count = DeckTrackCount;
        if (count == 0) return;
        DeckPlay((DeckTrackIndex - 1 + count) % count);
    }

    private RadioTrack DeckTrackAt(int folder, int index)
    {
        if (localLibrary == null || folder < 0 || folder >= localLibrary.Channels.Length) return null;
        RadioTrack[] tracks = localLibrary.Channels[folder].Tracks;
        return index < 0 || index >= tracks.Length ? null : tracks[index];
    }

    private void ScanLibrary()
    {
        try
        {
            RadioLibrary.EnsureStarterLayout(libraryPath, log);
            localLibrary = RadioLibrary.Scan(libraryPath);
            BuildStations();
            selectedTrack = 0;
            deckFolder = Mathf.Clamp(deckFolder, 0, Math.Max(0, DeckFolderCount - 1));
            deckTrack = 0;
            status = localLibrary.TrackCount == 0
                ? "Add MP3, OGG or WAV files on the Music tab"
                : localLibrary.TrackCount + (localLibrary.TrackCount == 1 ? " local track ready" : " local tracks ready");
            log?.LogInfo("Radio library: " + localLibrary.TrackCount +
                " local track(s) across " + ChannelCount + " station(s).");
        }
        catch (Exception e)
        {
            localLibrary = null;
            BuildStations();
            status = "Could not read the music folder";
            log?.LogWarning("Radio library scan failed: " + e.Message);
        }
    }

    private void BuildStations()
    {
        var result = new List<RadioStation>(RadioLibrary.MaximumChannels);
        var usedFmSlots = new HashSet<int>();
        void AddPreset(string id, string code, string name, string icon, RadioStationTrack[] tracks)
        {
            RadioDialAllocation.TryBuiltIn(id, out RadioDial dial);
            if (RadioDialAllocation.TryFmSlot(dial, out int slot)) usedFmSlots.Add(slot);
            result.Add(new RadioStation(id, code, name, icon, dial, tracks));
        }

        void AddBroadcast(string id, string code, string name)
        {
            RadioChannel local = FindLocalChannel(name);
            var tracks = local != null ? Array.ConvertAll(local.Tracks, RadioStationTrack.Local)
                : RadioBroadcastSegments.Songs(id);
            AddPreset(id, code, name, BuiltInIcon(id + ".png"), tracks);
        }

        AddBroadcast(BuiltInStationRules.AgrapolId, "BDF", BuiltInStationRules.RepublicName);
        AddBroadcast(BuiltInStationRules.MarisId, "PS", BuiltInStationRules.StateName);
        AddBroadcast(BuiltInStationRules.BaseId, "BB", BuiltInStationRules.BaseName);
        // No tracks: tuning it hands the music back to the game (see PlayCurrent).
        AddPreset(BuiltInStationRules.BasegameId, "BG", BuiltInStationRules.BasegameName, null, Array.Empty<RadioStationTrack>());
        AddPreset(BuiltInStationRules.HeatId, "HT", BuiltInStationRules.HeatName, null,
            Array.ConvertAll(HeatMusic.Tracks, track => RadioStationTrack.Local(new RadioTrack(track.Title, null, ".ogg"))));

        // Reserve dedicated broadcast replacements for their station. The rest of the
        // library plays in scan order, including files directly in the Music folder.
        var custom = new List<RadioStationTrack>();
        RadioChannel[] folders = localLibrary?.Channels ?? Array.Empty<RadioChannel>();
        foreach (RadioChannel folder in folders)
        {
            if (BuiltInStationRules.IsBroadcastFolder(folder.Name)) continue;
            foreach (RadioTrack track in folder.Tracks) custom.Add(RadioStationTrack.Local(track));
        }
        AddPreset(BuiltInStationRules.CustomId, "CR", BuiltInStationRules.CustomName, null, custom.ToArray());

        foreach (RadioChannel folder in folders)
        {
            if (result.Count >= RadioLibrary.MaximumChannels) break;
            if (folder.IsLibraryRoot || BuiltInStationRules.IsBroadcastFolder(folder.Name) ||
                string.Equals(folder.Name, BuiltInStationRules.BasegameName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(folder.Name, BuiltInStationRules.HeatName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(folder.Name, BuiltInStationRules.CustomName, StringComparison.OrdinalIgnoreCase)) continue;
            result.Add(new RadioStation(
                "user-" + folder.Name.ToLowerInvariant(), StationCode(folder.Name),
                folder.Name, StationIconPath(folder.Name),
                RadioDialAllocation.Allocate(folder.Name, usedFmSlots), Array.ConvertAll(folder.Tracks, RadioStationTrack.Local)));
        }
        stations = result.ToArray();
        selectedChannel = Mathf.Clamp(selectedChannel, 0, stations.Length - 1);
        tunedDial = GetChannelDial(selectedChannel);
        stationRevision++;
    }

    private static string BuiltInIcon(string fileName) =>
        EmbeddedPrefix + "BoscaliSummer.RadioAssets." + fileName;

    private string StationIconPath(string stationName) =>
        Path.Combine(libraryPath, stationName, "station.png");

    private RadioChannel FindLocalChannel(string name)
    {
        if (localLibrary == null) return null;
        for (int i = 0; i < localLibrary.Channels.Length; i++)
            if (string.Equals(localLibrary.Channels[i].Name, name, StringComparison.OrdinalIgnoreCase))
                return localLibrary.Channels[i];
        return null;
    }

    private static string StationCode(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "--";
        string[] words = name.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length >= 2)
            return char.ToUpperInvariant(words[0][0]).ToString() + char.ToUpperInvariant(words[1][0]);
        string clean = words.Length == 0 ? name.Trim() : words[0];
        return clean.Length == 1 ? clean.ToUpperInvariant() : clean.Substring(0, 2).ToUpperInvariant();
    }

    private void PlayCurrent(float startTime = 0f, bool paused = false)
    {
        if (RadioAftermath.Active) { PlayStaticReceiver(); return; }
        if (CurrentStationId == BuiltInStationRules.BasegameId)
        {
            // The game's own music takes over: 0.35's dynamic layers, map zones and stingers play as in the base game.
            deck.Stop();
            gameMusicTuned = true;
            hold.ReleaseReceiver();
            status = "Game music";
            SyncVanillaHold();
            return;
        }
        if (CurrentStationId == BuiltInStationRules.HeatId)
        {
            deck.Stop();
            heat.Tune(selectedTrack, paused);
            return;
        }
        RadioStationTrack track = CurrentTrack();
        if (track == null)
        {
            status = IsPlaylistStation ? GetChannelSubtitle(selectedChannel) : "No playable track on this station";
            hold.ReleaseReceiver();
            SyncVanillaHold();
            return;
        }
        deck.Stop();
        pauseRequested = paused;
        receiver.SetCrossfade(segmentTrack == null ? settings.CrossfadeSeconds.Value : 0.06f);
        string path = track.BroadcastFile != null ? RadioBroadcastSegments.Unpack(track.BroadcastFile) : track.LocalPath;
        receiverErrorRevision = receiver.ErrorRevision;
        bool started = path != null && receiver.PlayFile(path, track.Extension, track.Title, startTime, paused);
        if (!started) { ReceiverTrackFailed(); return; }
        hold.EngageReceiver();
        status = (segmentTrack == null ? "Music · " : "On air · ") + track.Title;
        SyncVanillaHold();
    }

    private void ResetReceiverAdvance()
    {
        gameMusicTuned = false;
        pauseRequested = false;
        failedTracks = 0;
        retryReceiverAt = 0f;
        receiverErrorRevision = receiver?.ErrorRevision ?? 0;
    }

    private void ReceiverTrackFailed()
    {
        receiverErrorRevision = receiver.ErrorRevision;
        receiver.Stop();
        if (segmentTrack == null && ++failedTracks >= StationTrackCount)
        {
            ResetReceiverAdvance();
            cursors.Remove(CurrentStationId);
            hold.ReleaseReceiver();
            SyncVanillaHold();
            status = "No playable tracks · Check files and rescan";
            return;
        }
        status = "Skipping unreadable track";
        retryReceiverAt = Time.unscaledTime + 0.5f;
    }

    private void AdvanceReceiverIfDue()
    {
        if (receiver.ErrorRevision != receiverErrorRevision) ReceiverTrackFailed();
        if (retryReceiverAt > 0f)
        {
            if (Time.unscaledTime < retryReceiverAt) return;
            retryReceiverAt = 0f;
            NextTrack(skipBreak: true, paused: pauseRequested);
        }
        else if (receiver.Finished)
        {
            failedTracks = 0;
            NextTrack();
        }
    }

    private float Volume => settings?.Volume.Value ?? 1f;
    private RadioStation CurrentChannel() => ChannelCount == 0 ? null : stations[Mathf.Clamp(selectedChannel, 0, ChannelCount - 1)];

    private RadioStationTrack CurrentTrack()
    {
        if (segmentTrack != null) return segmentTrack;
        RadioStation channel = CurrentChannel();
        if (channel == null || channel.Tracks.Length == 0) return null;
        selectedTrack = Mathf.Clamp(selectedTrack, 0, channel.Tracks.Length - 1);
        return channel.Tracks[selectedTrack];
    }

    private void NextTrack(bool skipBreak = false, bool paused = false)
    {
        if (RadioAftermath.Active) { PlayStaticReceiver(); return; }

        if (!skipBreak && breakQueue.Count == 0 && segmentTrack == null && BroadcastBreaks)
            foreach (RadioStationTrack segment in RadioBroadcastSegments.Break(CurrentStationId, breakIndex++))
                breakQueue.Enqueue(segment);
        if (breakQueue.Count > 0)
        {
            segmentTrack = breakQueue.Dequeue();
            PlayCurrent();
            return;
        }
        segmentTrack = null;

        if (StationTrackCount == 0) return;
        selectedTrack = BuiltInStationRules.Step(selectedTrack, StationTrackCount, 1);
        PlayCurrent(paused: paused);
    }

    private void PlayOnTune()
    {
        if (RadioAftermath.Active) { PlayStaticReceiver(); return; }
        ResetReceiverAdvance();
        ClearBreak();
        breakIndex = 0;
        if (CurrentStationId == BuiltInStationRules.HeatId) selectedTrack = UnityEngine.Random.Range(0, StationTrackCount);
        if (!ResumeStation()) PlayCurrent();
    }

    private void SaveCursor()
    {
        if (!receiver.Engaged || ChannelCount == 0 || RadioAftermath.Active) return;
        bool playing = receiver.IsPlaying || receiver.IsPaused;
        cursors[CurrentStationId] = new StationCursor
        {
            Track = selectedTrack,
            Break = breakIndex,
            Music = segmentTrack == null,
            Elapsed = playing ? receiver.Elapsed : 0f,
            Duration = playing ? receiver.Duration : 0f,
            LeftAt = Time.unscaledTime,
        };
    }

    private bool ResumeStation()
    {
        if (!cursors.TryGetValue(CurrentStationId, out StationCursor c)) return false;
        selectedTrack = c.Track;
        breakIndex = c.Break;
        // A personal playlist waits for the listener. Broadcasts keep their on-air clock.
        float at = c.Elapsed + (Time.unscaledTime - c.LeftAt);
        if (IsPlaylistStation) PlayCurrent(c.Elapsed);
        else if (c.Music && (c.Duration <= 0f || at < c.Duration - 3f)) PlayCurrent(at);
        else NextTrack(skipBreak: !c.Music);
        return true;
    }

    private void ClearBreak()
    {
        breakQueue.Clear();
        segmentTrack = null;
    }

    private static int ShuffleIndex(int count, int current)
    {
        int next = UnityEngine.Random.Range(0, count - 1);
        return next >= current ? next + 1 : next;
    }

    private void SelectChannelInternal(int index)
    {
        if (!aftermathTrackOn)
        {
            SaveCursor();
            receiver.Stop();
        }
        heat.Stop();
        selectedChannel = index;
        selectedTrack = 0;
        tunedDial = stations[index].Dial;
        ClearBreak();
        nextProgramRefresh = 0f;
        ProgramTick();
        status = "Selected " + CurrentChannelName;
    }

    private void ProgramTick()
    {
        if (Time.unscaledTime < nextProgramRefresh) return;
        nextProgramRefresh = Time.unscaledTime + 20f;
        programText = RadioProgramming.ProgramName(CurrentStationId, DateTime.Now);
    }

    private bool BroadcastBreaks => BuiltInStationRules.IsBroadcast(CurrentStationId) && settings.BroadcastTalk.Value;
    private string CurrentStationId => CurrentChannel()?.Id ?? string.Empty;

    private void AdvanceDeck()
    {
        if (settings.RepeatTrack.Value) DeckPlay(DeckTrackIndex);
        else DeckNext();
    }

    private void AdvanceDeckIfDue()
    {
        if (deck == null || !deck.IsPlaying) return;
        int clipGen = deck.ClipGeneration;
        if (clipGen != deckLastClipGen)
        {
            deckLastClipGen = clipGen;
            deckLastErrorRev = deck.ErrorRevision;
            deckCrossfadeFailures = 0;
            nextDeckAdvanceAt = 0f;
        }
        if (deck.ErrorRevision != deckLastErrorRev)
        {
            deckLastErrorRev = deck.ErrorRevision;
            deckCrossfadeFailures++;
            nextDeckAdvanceAt = Time.unscaledTime + 0.5f;
        }
        float remaining = deck.Duration - deck.Elapsed;
        bool inCrossfade = remaining > 0f && DeckCrossfadeSeconds > 0.05f && remaining <= DeckCrossfadeSeconds;
        bool finished = deck.Finished;
        if (!inCrossfade && !finished) return;
        if (Time.unscaledTime < nextDeckAdvanceAt) return;

        if (!finished && deckCrossfadeClipGen == clipGen)
        {
            if (settings.RepeatTrack.Value || deckCrossfadeFailures >= Math.Min(Math.Max(1, DeckTrackCount), 3))
                return;
        }

        deckCrossfadeClipGen = clipGen;
        int errBefore = deck.ErrorRevision;
        AdvanceDeck();
        if (deck.ErrorRevision != errBefore)
        {
            deckLastErrorRev = deck.ErrorRevision;
            deckCrossfadeFailures++;
            nextDeckAdvanceAt = Time.unscaledTime + 0.5f;
        }
        else if (finished && deck.Finished)
        {
            // No playable track replaced the finished clip synchronously; bound retry rate.
            nextDeckAdvanceAt = Time.unscaledTime + 0.5f;
        }
    }

    private void SyncVanillaHold()
    {
        hold.SetDeckEngaged(deck != null && deck.Engaged);
        bool want = hold.Held || NuclearListening;
        if (want != vanillaHeld)
        {
            if (want) BeginVanillaHold();
            else EndVanillaHold();
            return;
        }
        if (!vanillaHeld || Time.unscaledTime < nextVanillaSweep) return;
        nextVanillaSweep = Time.unscaledTime + HoldSweepSeconds;
        EnforceVanillaSilence();
    }

    private void BeginVanillaHold()
    {
        if (vanillaHeld) return;
        vanillaHeld = true;
        interruptedVanillaClip = null;
        deferredVanillaClip = null;

        try
        {
            MusicManager music = MusicManager.i;
            AudioSource current = GameAccess.GetCurrentMusicSource(music);
            AudioSource fade = GameAccess.GetFadeMusicSource(music);
            AudioSource audible = current;
            if (fade != null && fade.isPlaying &&
                (audible == null || !audible.isPlaying || fade.volume > audible.volume))
                audible = fade;

            if (audible != null && audible.clip != null && audible.isPlaying)
            {
                interruptedVanillaClip = audible.clip;
                interruptedVanillaTime = audible.time;
                interruptedVanillaLoop = audible.loop;
            }
            if (current != null) current.Stop();
            if (fade != current && fade != null) fade.Stop();
            // 0.35: the dynamic layers fade out (the hold reads as playing music to them), and a map music zone already playing leaves.
            if (music != null && music.dynamicMusic != null) music.dynamicMusic.FadeOut(2f);
            if (music != null && music.musicArea != null) music.musicArea.ForceExit();
        }
        catch (Exception e)
        {
            log?.LogDebug("Could not snapshot vanilla music: " + e.Message);
            try { if (MusicManager.i != null) MusicManager.i.StopMusic(); }
            catch (Exception stopEx) { ModLog.WarnOnce("RadioManager.StopVanillaMusic", stopEx); }
        }
    }

    private void EnforceVanillaSilence()
    {
        try
        {
            MusicManager music = MusicManager.i;
            if (music == null) return;
            AudioSource current = GameAccess.GetCurrentMusicSource(music);
            AudioSource fade = GameAccess.GetFadeMusicSource(music);
            bool audible = (current != null && current.isPlaying) ||
                           (fade != null && fade.isPlaying);
            if (!audible) return;
            if (current != null) current.Stop();
            if (fade != current && fade != null) fade.Stop();
            music.StopMusic();
        }
        catch (Exception e)
        {
            log?.LogDebug("Could not silence vanilla music: " + e.Message);
        }
    }

    private void EndVanillaHold()
    {
        if (!vanillaHeld) return;
        vanillaHeld = false;
        ReleaseVanillaHold();
    }

    private void ReleaseVanillaHold()
    {
        try
        {
            MusicManager music = MusicManager.i;
            if (music == null) return;
            if (deferredVanillaClip != null)
            {
                if (deferredVanillaCrossfade)
                    music.CrossFadeMusic(
                        deferredVanillaClip, 0f, 1f, deferredVanillaRepeat,
                        true, true, deferredVanillaPriority);
                else
                    music.PlayMusic(deferredVanillaClip, deferredVanillaRepeat);
            }
            else if (interruptedVanillaClip != null)
            {
                music.PlayMusic(interruptedVanillaClip, interruptedVanillaLoop);
                AudioSource restored = GameAccess.GetCurrentMusicSource(music);
                if (restored != null && restored.clip == interruptedVanillaClip)
                    restored.time = Mathf.Clamp(interruptedVanillaTime, 0f,
                        Math.Max(0f, interruptedVanillaClip.length - 0.05f));
            }
        }
        catch (Exception e)
        {
            log?.LogDebug("Could not restore vanilla music: " + e.Message);
        }
        finally
        {
            interruptedVanillaClip = null;
            deferredVanillaClip = null;
        }
    }

    internal static bool AllowVanillaMusic(
        AudioClip clip, bool repeat, float priority, bool crossfade)
    {
        RadioManager radio = Active;
        if (radio == null || !MissionProfile.AllowsModule("radio") || (!radio.hold.Held && !radio.NuclearListening)) return true;
        if (clip != null)
        {
            radio.deferredVanillaClip = clip;
            radio.deferredVanillaRepeat = repeat;
            radio.deferredVanillaPriority = priority;
            radio.deferredVanillaCrossfade = crossfade;
        }
        return false;
    }
}
