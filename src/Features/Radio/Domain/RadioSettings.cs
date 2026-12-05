using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Ai.Flight.Game;

namespace BoscaliSummer.Features.Radio.Domain;

internal sealed class RadioSettings : IChatterSettings
{
    private const string CommsSection = "RADIO COMMS";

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
        BroadcastTalk = radio.ClientToggle("BroadcastTalk", true,
            "Play station adverts and news between music. Base Broadcast is the same mercenary station for every faction.",
            "CIVILIAN RADIO",
            "Play civilian station adverts and news bulletins between radio music tracks.",
            SettingsTab.Visuals, CommsSection);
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
            "character (its pack.txt says so); each speaker keeps one pack for the mission. Folders under " +
            "config/BoscaliSummer/voicepacks, config/WingCommand/v1/voicepacks or plugins/WSOYappinator/audio (WSO Yappinator packs " +
            "work as they are). A line with no clip is shown and not voiced.");
        PackConditions = radio.Entry("PackConditions", "",
            "Extra condition words that are always true for chatter pack lines, comma-separated (docs/CHATTER_PACKS.md): a pack " +
            "can keep lines behind a word of its own, such as profanity, and you switch them on here.");
        VoicePackVolume = radio.Entry("VoicePackVolume", 0.8f,
            "Voice pack volume.", new AcceptableValueRange<float>(0f, 1f));
        AnswerYes = radio.Shortcut("AnswerYes", new KeyboardShortcut(KeyCode.Y),
            "Answer YES to a radio question (a new contract, an OPS perk, drones, the wing asking to engage or to clear your six). Only read while a question is up.");
        AnswerNo = radio.Shortcut("AnswerNo", new KeyboardShortcut(KeyCode.N),
            "Answer NO to a radio question. No answer within the window also counts as NO.");

        SettingsSection chatter = ctx.Settings("Chatter");
        AwacsEnabled = chatter.ClientToggle("AwacsEnabled", true,
            "Play AWACS (SKYWATCH) traffic: radar contact, bandits, missiles, SAM launches, kills and fuel/gear reminders.",
            "AWACS COMMS",
            "Play AWACS (SKYWATCH) traffic: picture, bandits, missile warnings, kills and fuel reminders.",
            out ClientSettingToggle awacsToggle, SettingsTab.Visuals, CommsSection);
        GroundForcesEnabled = chatter.ClientToggle("GroundForcesEnabled", true,
            "Play ground forces and paratrooper traffic: base captures, withdrawals and air assault insertions.",
            "GROUND FORCES",
            "Play ground forces and paratrooper traffic: base captures, withdrawals and air assault insertions.",
            out ClientSettingToggle groundToggle, SettingsTab.Visuals, CommsSection);
        NavalEnabled = chatter.ClientToggle("NavalEnabled", true,
            "Play naval traffic: carrier evacuation orders and friendly ship loss reports.",
            "NAVAL COMMS",
            "Play naval traffic: carrier evacuation orders and ship loss reports.",
            out ClientSettingToggle navalToggle, SettingsTab.Visuals, CommsSection);
        CommandEnabled = chatter.ClientToggle("CommandEnabled", true,
            "Play theater command traffic: world events, operations, OPS perks, contracts, drones and support control.",
            "COMMAND & HQ",
            "Play theater command traffic: world events, operations, OPS perks, contracts, drones and support.",
            out ClientSettingToggle commandToggle, SettingsTab.Visuals, CommsSection);
        TowerEnabled = chatter.ClientToggle("TowerEnabled", true,
            "Play airfield tower traffic: startup, taxi, landing clearances, takeoff calls and airfield attack alarms.",
            "AIRFIELD TOWER",
            "Play airfield tower traffic: startup, taxi, takeoff and landing clearances and airfield alarms.",
            out ClientSettingToggle towerToggle, SettingsTab.Visuals, CommsSection);
        WingmenEnabled = chatter.ClientToggle("WingmenEnabled", true,
            "Play wingman traffic: order acknowledgements, weapon calls, kills, damage and fuel calls.",
            "WINGMEN COMMS",
            "Play wingman traffic: acknowledgements, weapon calls, kills, damage and fuel calls.",
            out ClientSettingToggle wingmenToggle, SettingsTab.Visuals, CommsSection);
        AlliedFlightsEnabled = chatter.ClientToggle("AlliedFlightsEnabled", true,
            "Play allied AI flight traffic: nearby friendly kills, ejections and thanks.",
            "ALLIED FLIGHTS",
            "Play other friendly flights nearby: kills, ejections and thanks.",
            out ClientSettingToggle alliedToggle, SettingsTab.Visuals, CommsSection);
        EnemySigintEnabled = chatter.ClientToggle("EnemySigintEnabled", false,
            "Play rare intercepted enemy pilot transmissions (SIGINT) from aircraft you are fighting.",
            "ENEMY SIGINT",
            "Play rare intercepted transmissions from enemy pilots you are fighting.",
            out ClientSettingToggle sigintToggle, SettingsTab.Visuals, CommsSection);
        RadioEffects = chatter.ClientToggle("RadioEffects", true,
            "Process voices like real radios (band-pass, distortion, static and battlefield beds per channel). " +
            "Off plays clean, dry voices; key-up clicks and squelch tails stay.",
            "RADIO EFFECTS",
            "Band-pass, distortion, static and battlefield beds per channel. Off plays clean voices; key-up clicks stay.",
            SettingsTab.Visuals, CommsSection);

        AwacsVolume = BindVolume(chatter, "AwacsVolume", 1f, "AWACS", "AWACS VOLUME", awacsToggle);
        GroundForcesVolume = BindVolume(chatter, "GroundForcesVolume", 1f, "ground forces", "GROUND VOLUME", groundToggle);
        NavalVolume = BindVolume(chatter, "NavalVolume", 1f, "naval", "NAVAL VOLUME", navalToggle);
        CommandVolume = BindVolume(chatter, "CommandVolume", 1f, "theater command", "COMMAND VOLUME", commandToggle);
        TowerVolume = BindVolume(chatter, "TowerVolume", 1f, "airfield tower", "TOWER VOLUME", towerToggle);
        WingmenVolume = BindVolume(chatter, "WingmenVolume", 1f, "wingman", "WINGMEN VOLUME", wingmenToggle);
        AlliedFlightsVolume = BindVolume(chatter, "AlliedFlightsVolume", 1f, "allied flight", "ALLIED VOLUME", alliedToggle);
        EnemySigintVolume = BindVolume(chatter, "EnemySigintVolume", 0.8f, "enemy SIGINT", "SIGINT VOLUME", sigintToggle);

        TrafficDensity = chatter.ClientChoice("TrafficDensity", ChatterDensity.Standard,
            "How much routine radio traffic airs. Minimal: no ambient chatter, long gaps between status calls. " +
            "Standard: routine calls with breathing room. Full: everything, short gaps. Combat and emergency calls are not thinned.",
            "TRAFFIC DENSITY",
            "MINIMAL: no ambient chatter, long gaps. STANDARD: routine calls with breathing room. FULL: everything. Combat and emergency calls are never thinned.",
            new[] { "MINIMAL", "STANDARD", "FULL" },
            SettingsTab.Visuals, CommsSection);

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
    }

    private static ConfigEntry<float> BindVolume(
        SettingsSection chatter,
        string key,
        float value,
        string what,
        string uiLabel,
        ClientSettingToggle requires) =>
        chatter.ClientLevel(
            key, value,
            "Volume of " + what + " traffic, on top of the military receiver volume.",
            0f, 1f, .1f,
            uiLabel,
            "Loudness of this channel, on top of the military receiver volume.",
            SettingsTab.Visuals, CommsSection, requires: requires);

    public ChatterDensity Density { get => TrafficDensity.Value; set => TrafficDensity.Value = value; }
    public bool Effects => RadioEffects.Value;

    public bool Allows(ChatterChannel channel) => (int)channel >= channelToggles.Length || channelToggles[(int)channel].Value;
    public float VolumeOf(ChatterChannel channel) => (int)channel < channelVolumes.Length ? channelVolumes[(int)channel].Value : 1f;

    public void SetEnabled(ChatterChannel channel, bool on)
    {
        if ((int)channel < channelToggles.Length) channelToggles[(int)channel].Value = on;
    }

    public void SetVolume(ChatterChannel channel, float value)
    {
        if ((int)channel < channelVolumes.Length) channelVolumes[(int)channel].Value = Mathf.Round(Mathf.Clamp01(value) * 100f) / 100f;
    }

    ChatterLevel IChatterSettings.Radio => Level.Value;
    string IChatterSettings.VoicePacks => VoicePacks.Value;
    string IChatterSettings.PackConditions => PackConditions.Value;
    float IChatterSettings.VoicePackVolume => VoicePackVolume.Value;
    string IChatterSettings.DataRoot => AirframeProfiles.DataRoot;
    bool IChatterSettings.AnswerDown(bool yes) => (yes ? AnswerYes : AnswerNo).Value.IsDown();
    string IChatterSettings.AnswerKey(bool yes) => (yes ? AnswerYes : AnswerNo).Value.ToString().ToUpperInvariant();
}
