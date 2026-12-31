using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Ai.Flight.Game;

namespace BoscaliSummer.Features.Radio.Domain;

/// <summary>
/// Config entries of the Radio and Chatter sections: music volume, crossfade, shuffle, voice packs, the YES / NO answer
/// keys, and a mute and volume for each military channel.
/// </summary>
internal sealed class RadioSettings : IChatterSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<float> CrossfadeSeconds { get; }
    public ConfigEntry<bool> Shuffle { get; }
    public ConfigEntry<bool> RepeatTrack { get; }
    public ConfigEntry<float> Volume { get; }
    public ConfigEntry<bool> BroadcastTalk { get; }
    public ConfigEntry<bool> ReceiveMilitary { get; }
    public ConfigEntry<float> MilitaryVolume { get; }
    public ConfigEntry<ChatterLevel> Level { get; }
    public ConfigEntry<string> VoicePacks { get; }
    public ConfigEntry<string> PackConditions { get; }
    public ConfigEntry<float> VoicePackVolume { get; }
    public ConfigEntry<KeyboardShortcut> AnswerYes { get; }
    public ConfigEntry<KeyboardShortcut> AnswerNo { get; }

    public ConfigEntry<bool> AwacsEnabled { get; }
    public ConfigEntry<bool> GroundForcesEnabled { get; }
    public ConfigEntry<bool> NavalEnabled { get; }
    public ConfigEntry<bool> CommandEnabled { get; }
    public ConfigEntry<bool> TowerEnabled { get; }
    public ConfigEntry<bool> WingmenEnabled { get; }
    public ConfigEntry<bool> AlliedFlightsEnabled { get; }
    public ConfigEntry<bool> EnemySigintEnabled { get; }
    public ConfigEntry<float> AwacsVolume { get; }
    public ConfigEntry<float> GroundForcesVolume { get; }
    public ConfigEntry<float> NavalVolume { get; }
    public ConfigEntry<float> CommandVolume { get; }
    public ConfigEntry<float> TowerVolume { get; }
    public ConfigEntry<float> WingmenVolume { get; }
    public ConfigEntry<float> AlliedFlightsVolume { get; }
    public ConfigEntry<float> EnemySigintVolume { get; }
    public ConfigEntry<ChatterDensity> TrafficDensity { get; }
    public ConfigEntry<bool> RadioEffects { get; }

    // Indexed by (int)ChatterChannel.
    private readonly ConfigEntry<bool>[] channelToggles;
    private readonly ConfigEntry<float>[] channelVolumes;
    private readonly bool[] cachedToggles;
    private readonly float[] cachedVolumes;
    private ChatterLevel cachedLevel;
    private ChatterDensity cachedDensity;
    private float cachedVoicePackVolume;
    private bool cachedEffects;
    private bool cachedEnabled;
    private float cachedCrossfadeSeconds;
    private bool cachedShuffle;
    private bool cachedRepeatTrack;
    private float cachedVolume;
    private bool cachedBroadcastTalk;
    private bool cachedReceiveMilitary;
    private float cachedMilitaryVolume;

    public RadioSettings(ModuleContext ctx)
    {
        SettingsSection radio = ctx.Settings("Radio");
        Enabled = radio.Toggle("Enabled", true,
            "Enable local radio stations, music deck and RAD controls. Military receive is independent. Client-local.");
        CrossfadeSeconds = radio.Entry("CrossfadeSeconds", 1.2f,
            "Music transition time. Spoken station items always finish before the next item.",
            new AcceptableValueRange<float>(0f, 4f));
        Shuffle = radio.Toggle("Shuffle", false, "Shuffle the local music deck.");
        RepeatTrack = radio.Toggle("RepeatTrack", false, "Repeat the local music deck's current track.");
        Volume = radio.Entry("Volume", 0.8f,
            "Station and local music volume; military speech plays on top of it.",
            new AcceptableValueRange<float>(0f, 1f));
        BroadcastTalk = radio.Toggle("BroadcastTalk", true,
            "Play station adverts and news between music. Base Broadcast is the same mercenary station for every faction.");
        ReceiveMilitary = radio.Toggle("ReceiveMilitary", true,
            "Receive military communications: command, AWACS, tower and battlefield traffic. Works while station music is stopped.");
        MilitaryVolume = radio.Entry("MilitaryVolume", 0.9f,
            "Military receiver volume, independent of station music volume.",
            new AcceptableValueRange<float>(0f, 1f));

        Level = radio.Entry("Level", ChatterLevel.Full,
            "The radio (wingmen, AWACS, tower, command, intercepted enemy traffic): Off, Essential (urgent, tactical and status calls) " +
            "or Full (also ground chatter and pilots talking in quiet flight).");
        VoicePacks = radio.Entry("VoicePacks", "",
            "Recorded voice packs, comma-separated folder names (docs/CHATTER_PACKS.md). A pack may be recorded for one persona or one " +
            "character, as its pack.txt says. Each speaker keeps one pack for the mission. Folders under " +
            "config/BoscaliSummer/voicepacks, config/WingCommand/v1/voicepacks or plugins/WSOYappinator/audio. WSO Yappinator packs " +
            "work as they are. A line with no clip is shown and not voiced.");
        PackConditions = radio.Entry("PackConditions", "",
            "Extra condition words that are always true for chatter pack lines, comma-separated (docs/CHATTER_PACKS.md). A pack " +
            "can keep lines behind a word of its own, such as profanity, and you switch them on here.");
        VoicePackVolume = radio.Entry("VoicePackVolume", 0.8f,
            "Voice pack volume.", new AcceptableValueRange<float>(0f, 1f));
        AnswerYes = radio.Shortcut("AnswerYes", new KeyboardShortcut(KeyCode.Y),
            "Answer YES to a radio question (a new contract, an OPS mission, drones, the wing asking to engage or to clear your six). Only read while a question is up.");
        AnswerNo = radio.Shortcut("AnswerNo", new KeyboardShortcut(KeyCode.N),
            "Answer NO to a radio question. No answer within the window also counts as NO.");

        SettingsSection chatter = ctx.Settings("Chatter");
        AwacsEnabled = chatter.Toggle("AwacsEnabled", true,
            "Play AWACS (SKYWATCH) traffic: radar contact, bandits, missiles, SAM launches, kills and fuel/gear reminders.");
        GroundForcesEnabled = chatter.Toggle("GroundForcesEnabled", true,
            "Play ground forces and paratrooper traffic: base captures, withdrawals and air assault insertions.");
        NavalEnabled = chatter.Toggle("NavalEnabled", true,
            "Play naval traffic: carrier evacuation orders and friendly ship loss reports.");
        CommandEnabled = chatter.Toggle("CommandEnabled", true,
            "Play theater command traffic: world events, operations, OPS missions, contracts, drones and support control.");
        TowerEnabled = chatter.Toggle("TowerEnabled", true,
            "Play airfield tower traffic: startup, taxi, landing clearances, takeoff calls and airfield attack alarms.");
        WingmenEnabled = chatter.Toggle("WingmenEnabled", true,
            "Play wingman traffic: order acknowledgements, weapon calls, kills, damage and fuel calls.");
        AlliedFlightsEnabled = chatter.Toggle("AlliedFlightsEnabled", true,
            "Play allied AI flight traffic: nearby friendly kills, ejections and thanks.");
        EnemySigintEnabled = chatter.Toggle("EnemySigintEnabled", false,
            "Play rare intercepted enemy pilot transmissions (SIGINT) from aircraft you are fighting.");
        RadioEffects = chatter.Toggle("RadioEffects", true,
            "Process voices like real radios (band-pass, distortion, static and battlefield beds per channel). " +
            "Off plays clean, dry voices; key-up clicks and squelch tails stay.");

        AwacsVolume = BindVolume(chatter, "AwacsVolume", 1f, "AWACS");
        GroundForcesVolume = BindVolume(chatter, "GroundForcesVolume", 1f, "ground forces");
        NavalVolume = BindVolume(chatter, "NavalVolume", 1f, "naval");
        CommandVolume = BindVolume(chatter, "CommandVolume", 1f, "theater command");
        TowerVolume = BindVolume(chatter, "TowerVolume", 1f, "airfield tower");
        WingmenVolume = BindVolume(chatter, "WingmenVolume", 1f, "wingman");
        AlliedFlightsVolume = BindVolume(chatter, "AlliedFlightsVolume", 1f, "allied flight");
        EnemySigintVolume = BindVolume(chatter, "EnemySigintVolume", 0.8f, "enemy SIGINT");

        TrafficDensity = chatter.Entry("TrafficDensity", ChatterDensity.Minimal,
            "How much routine radio traffic airs. Minimal: no ambient chatter, long gaps between status calls. " +
            "Standard: routine calls with medium gaps. Full: everything, short gaps. Combat and emergency calls are not thinned. " +
            "Set from the Radio panel's Military tab.");

        channelToggles = new[]
        {
            AwacsEnabled, GroundForcesEnabled, NavalEnabled, CommandEnabled,
            TowerEnabled, WingmenEnabled, AlliedFlightsEnabled, EnemySigintEnabled
        };
        channelVolumes = new[]
        {
            AwacsVolume, GroundForcesVolume, NavalVolume, CommandVolume,
            TowerVolume, WingmenVolume, AlliedFlightsVolume, EnemySigintVolume
        };
        cachedToggles = new bool[channelToggles.Length];
        cachedVolumes = new float[channelVolumes.Length];
        RefreshHot();
        Enabled.SettingChanged += OnHotChanged;
        CrossfadeSeconds.SettingChanged += OnHotChanged;
        Shuffle.SettingChanged += OnHotChanged;
        RepeatTrack.SettingChanged += OnHotChanged;
        Volume.SettingChanged += OnHotChanged;
        BroadcastTalk.SettingChanged += OnHotChanged;
        ReceiveMilitary.SettingChanged += OnHotChanged;
        MilitaryVolume.SettingChanged += OnHotChanged;
        Level.SettingChanged += OnHotChanged;
        TrafficDensity.SettingChanged += OnHotChanged;
        VoicePackVolume.SettingChanged += OnHotChanged;
        RadioEffects.SettingChanged += OnHotChanged;
        for (int i = 0; i < channelToggles.Length; i++) channelToggles[i].SettingChanged += OnHotChanged;
        for (int i = 0; i < channelVolumes.Length; i++) channelVolumes[i].SettingChanged += OnHotChanged;
    }

    private void OnHotChanged(object sender, System.EventArgs e) => RefreshHot();

    public void Unsubscribe()
    {
        Enabled.SettingChanged -= OnHotChanged;
        CrossfadeSeconds.SettingChanged -= OnHotChanged;
        Shuffle.SettingChanged -= OnHotChanged;
        RepeatTrack.SettingChanged -= OnHotChanged;
        Volume.SettingChanged -= OnHotChanged;
        BroadcastTalk.SettingChanged -= OnHotChanged;
        ReceiveMilitary.SettingChanged -= OnHotChanged;
        MilitaryVolume.SettingChanged -= OnHotChanged;
        Level.SettingChanged -= OnHotChanged;
        TrafficDensity.SettingChanged -= OnHotChanged;
        VoicePackVolume.SettingChanged -= OnHotChanged;
        RadioEffects.SettingChanged -= OnHotChanged;
        for (int i = 0; i < channelToggles.Length; i++) channelToggles[i].SettingChanged -= OnHotChanged;
        for (int i = 0; i < channelVolumes.Length; i++) channelVolumes[i].SettingChanged -= OnHotChanged;
    }

    private void RefreshHot()
    {
        cachedEnabled = Enabled.Value;
        cachedCrossfadeSeconds = CrossfadeSeconds.Value;
        cachedShuffle = Shuffle.Value;
        cachedRepeatTrack = RepeatTrack.Value;
        cachedVolume = Volume.Value;
        cachedBroadcastTalk = BroadcastTalk.Value;
        cachedReceiveMilitary = ReceiveMilitary.Value;
        cachedMilitaryVolume = MilitaryVolume.Value;
        cachedLevel = Level.Value;
        cachedDensity = TrafficDensity.Value;
        cachedVoicePackVolume = VoicePackVolume.Value;
        cachedEffects = RadioEffects.Value;
        for (int i = 0; i < channelToggles.Length; i++) cachedToggles[i] = channelToggles[i].Value;
        for (int i = 0; i < channelVolumes.Length; i++) cachedVolumes[i] = channelVolumes[i].Value;
    }

    private static ConfigEntry<float> BindVolume(
        SettingsSection chatter,
        string key,
        float value,
        string what) =>
        chatter.Entry(
            key, value,
            "Volume of " + what + " traffic, on top of the military receiver volume.",
            new AcceptableValueRange<float>(0f, 1f));

    public ChatterDensity Density { get => cachedDensity; set => TrafficDensity.Value = value; }
    public bool Effects => cachedEffects;
    public bool IsEnabled => cachedEnabled;
    public float CrossfadeSec => cachedCrossfadeSeconds;
    public bool IsShuffle => cachedShuffle;
    public bool IsRepeat => cachedRepeatTrack;
    public float CachedVolume => cachedVolume;
    public bool IsBroadcastTalk => cachedBroadcastTalk;
    public bool IsReceiveMilitary => cachedReceiveMilitary;
    public float CachedMilitaryVolume => cachedMilitaryVolume;

    public bool Allows(ChatterChannel channel) => (int)channel >= cachedToggles.Length || cachedToggles[(int)channel];
    public float VolumeOf(ChatterChannel channel) => (int)channel < cachedVolumes.Length ? cachedVolumes[(int)channel] : 1f;

    public void SetEnabled(ChatterChannel channel, bool on)
    {
        if ((int)channel < channelToggles.Length) channelToggles[(int)channel].Value = on;
    }

    public void SetVolume(ChatterChannel channel, float value)
    {
        if ((int)channel < channelVolumes.Length) channelVolumes[(int)channel].Value = Mathf.Round(Mathf.Clamp01(value) * 100f) / 100f;
    }

    ChatterLevel IChatterSettings.Radio => cachedLevel;
    string IChatterSettings.VoicePacks => VoicePacks.Value;
    string IChatterSettings.PackConditions => PackConditions.Value;
    float IChatterSettings.VoicePackVolume => cachedVoicePackVolume;
    string IChatterSettings.DataRoot => AirframeProfiles.DataRoot;
    bool IChatterSettings.AnswerDown(bool yes) => (yes ? AnswerYes : AnswerNo).Value.IsDown();
    string IChatterSettings.AnswerKey(bool yes) => (yes ? AnswerYes : AnswerNo).Value.ToString().ToUpperInvariant();
}
