using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Newtonsoft.Json;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Settings;

internal sealed class CoreSettings
{
    public ConfigEntry<bool> MissionAskAtStart { get; }
    public ConfigEntry<string> MissionDisabledModules { get; }
    public ConfigEntry<string> MissionRemembered { get; }
    public ConfigEntry<KeyCode> MiscMenuKey { get; }
    public ConfigEntry<int> AutosaveMinutes { get; }

    public CoreSettings(ConfigFile config)
    {
        MissionAskAtStart = config.Bind("Mission", "AskAtStart", true,
            "Ask at the start of each mission which Boscali Summer systems run in it. " +
            "The prompt switches this off when you choose never to be asked.");
        MissionDisabledModules = config.Bind("Mission", "DisabledModules", MissionProfile.VanillaPlusOff,
            "Module ids switched off by the last mission-start answer, comma separated. Empty runs everything. " +
            "The default is vanilla+: aircraft, mission, support, wing and world run; " +
            "fire-and-destruction and theater stay off. Gamemodes such as WarBox bring their own.");
        MissionRemembered = config.Bind("Mission", "RememberedMissions", "{}",
            "Answers remembered per mission name, as JSON mapping mission name to switched-off module ids. " +
            "Set to {} to be asked on those missions again.");
        ConfigEntry<int> revision = config.Bind("Mission", "DefaultsRevision", 0, new ConfigDescription(
            "Which change of the mission defaults this file has taken. Written by the game; do not edit.", null,
            new ConfigurationManagerAttributes { Browsable = false }));
        if (revision.Value < 1)
        {
            // Files from before the vanilla+ default ran every module; switch the mission-changing ones off once, keep the player's other choices.
            var off = new HashSet<string>(MissionProfile.Parse(MissionDisabledModules.Value), StringComparer.Ordinal);
            off.UnionWith(MissionProfile.Parse(MissionProfile.VanillaPlusOff));
            MissionDisabledModules.Value = MissionProfile.Format(off);
            MissionRemembered.Value = WithTheaterOff(MissionRemembered.Value);
            revision.Value = 1;
        }
        MiscMenuKey = config.Bind("Keys", "MiscMenuKey", KeyCode.F7,
            "Toggle the standalone MISC (ARES / EXTRAS) window, including when the tactical map extension (AVIONICS) is turned off. None disables the shortcut.");
        AutosaveMinutes = config.Bind("Saves", "AutosaveMinutes", 5, new ConfigDescription(
            "Save a running single-player battle every this many minutes of game time, keeping the newest 6 autosaves of each mission. In flight it waits for you to land, open the map or pause, up to half an interval. 0 turns it off.",
            new AcceptableValueRange<int>(0, 60)));
    }

    // A remembered answer predates the module-level theater switch and its mission never asks again, so it keeps theater off.
    // Only base-game missions are remembered: the prompt never opens for gamemodes such as WarBox.
    private static string WithTheaterOff(string remembered)
    {
        try
        {
            Dictionary<string, string> map = JsonConvert.DeserializeObject<Dictionary<string, string>>(remembered);
            if (map == null || map.Count == 0) return remembered;
            var next = new Dictionary<string, string>(map.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in map)
                next[kv.Key] = MissionProfile.Format(new HashSet<string>(MissionProfile.Parse(kv.Value), StringComparer.Ordinal) { "theater" });
            return JsonConvert.SerializeObject(next);
        }
        catch (JsonException) { return remembered; }
    }
}

/// <summary>Owns the mod's config file and core settings, and lists the entries the host shares with joining players and those only compared at join.</summary>
internal sealed class SettingsRegistry
{
    private static readonly ConfigDefinition[] RetiredConfigKeys =
    {
        new ConfigDefinition("Weather", "TerrainRainEnabled"), // off by default; WetGroundEnabled starts on for everyone
        new ConfigDefinition("QoL", "SeparateSpeedbrake"), // off by default; OwnSpeedbrakeControl starts on for everyone
        new ConfigDefinition("KeyHints", "FlownSeconds"), // Auto now hides at liftoff instead of after 10 min
        new ConfigDefinition("Avionics", "FxTier"),
        new ConfigDefinition("Avionics", "FrostedGlass"),
        new ConfigDefinition("Avionics", "PanelOrders"),
        new ConfigDefinition("Avionics", "PanelGrid"),
        new ConfigDefinition("Command", "DisplayLife"),
        new ConfigDefinition("Command", "DisplayEffects"),
        new ConfigDefinition("Command", "DisplayAutoLight"),
        new ConfigDefinition("Command", "DisplayGlass"),
        new ConfigDefinition("Command", "DisplayScanlines"),
        new ConfigDefinition("Command", "DisplayVignette"),
        new ConfigDefinition("Compatibility", "NoAtmoFxLink"),
        new ConfigDefinition("Compatibility", "NoAtmoFxSky"),
        new ConfigDefinition("Compatibility", "WeatherLink"),
        new ConfigDefinition("Compatibility", "Rain"),
        new ConfigDefinition("Compatibility", "KellyLink"),
        new ConfigDefinition("Compatibility", "Overlaps"),
        new ConfigDefinition("Compatibility", "MoveKeys"),
        new ConfigDefinition("Compatibility", "Expansion2082Link"),
        new ConfigDefinition("Compatibility", "ShipHaze"),
        new ConfigDefinition("Compatibility", "ShipAaRules"),
        new ConfigDefinition("Command", "FrontlineTrace"),
        new ConfigDefinition("Command", "GridCellSizeMetres"),
        new ConfigDefinition("Command", "GridRefreshInterval"),
        new ConfigDefinition("Spooktober", "ChristmasBestRound"),
        new ConfigDefinition("Spooktober", "ChristmasWon"),
        new ConfigDefinition("Events", "Enabled"),
        new ConfigDefinition("Events", "SuperEventsEnabled"),
        new ConfigDefinition("Events", "EffectStrength"),
        new ConfigDefinition("Events", "RotationGapMinSeconds"),
        new ConfigDefinition("Events", "RotationGapMaxSeconds"),
        new ConfigDefinition("Events", "HistoryLength"),
        new ConfigDefinition("Events", "AlertsEnabled"),
        new ConfigDefinition("Events", "PicturesEnabled"),
        new ConfigDefinition("Events", "AlertSeconds"),
        new ConfigDefinition("AirFormations", "Enabled"),
        new ConfigDefinition("AirFormations", "MaxAiAircraftPerSide"),
        new ConfigDefinition("AirFormations", "MaxActivePackagesPerSide"),
        new ConfigDefinition("AirFormations", "AutoSortieIntervalSeconds"),
        new ConfigDefinition("AirFormations", "AllowAirborneIngressSpawn"),
    };

    private readonly List<ConfigEntryBase> hostEntries = new List<ConfigEntryBase>();
    private readonly List<ConfigEntryBase> switchEntries = new List<ConfigEntryBase>();

    public ConfigFile File { get; }
    public CoreSettings Core { get; }
    public UiSettings Ui { get; }
    public IntelSettings Intel { get; }
    public DiagnosticSettings Diagnostics { get; }

    public IReadOnlyList<ConfigEntryBase> HostEntries => hostEntries;
    public IReadOnlyList<ConfigEntryBase> SwitchEntries => switchEntries;

    public SettingsRegistry(ConfigFile config)
    {
        File = config ?? throw new ArgumentNullException(nameof(config));
        bool saveOnSet = config.SaveOnConfigSet;
        config.SaveOnConfigSet = false;
        try
        {
            ConfigMenu.Init(config);
            Core = new CoreSettings(config);
            Diagnostics = new DiagnosticSettings(config);
            Intel = new IntelSettings(config);
            Ui = new UiSettings(this);
            SettingsMaintenance.RetireKeys(config, RetiredConfigKeys);

            RegisterHostEntry(Diagnostics.BypassRequirements);
            RegisterHostEntry(Diagnostics.DisableOpsCooldowns);
            // Each faction's fog of war: a joiner must not start the mission knowing more than the host allows.
            RegisterHostEntry(Intel.PreWarIntel);
            // Read at startup, so it cannot follow the host; a mismatch is warned about at join instead.
            RegisterSwitchEntry(Intel.Enabled);

            ConfigMenu.Apply(config);
        }
        finally
        {
            config.SaveOnConfigSet = saveOnSet;
        }
        config.Save();
    }

    public SettingsSection Section(string section) => new SettingsSection(this, section);

    public bool TryGet<T>(string section, string key, out ConfigEntry<T> entry)
    {
        if (((IDictionary<ConfigDefinition, ConfigEntryBase>)File).TryGetValue(
                new ConfigDefinition(section, key), out ConfigEntryBase raw) &&
            raw is ConfigEntry<T> typed)
        {
            entry = typed;
            return true;
        }
        entry = null;
        return false;
    }

    public static string Key(ConfigEntryBase entry) =>
        entry == null ? string.Empty : entry.Definition.Section + "/" + entry.Definition.Key;

    internal void RegisterHostEntry(ConfigEntryBase entry)
    {
        if (entry != null && !hostEntries.Contains(entry)) hostEntries.Add(entry);
    }

    internal void UnregisterHostEntry(ConfigEntryBase entry)
    {
        if (entry != null) hostEntries.Remove(entry);
    }

    internal void RegisterSwitchEntry(ConfigEntryBase entry)
    {
        if (entry != null && !switchEntries.Contains(entry)) switchEntries.Add(entry);
    }

    internal void UnregisterSwitchEntry(ConfigEntryBase entry)
    {
        if (entry != null) switchEntries.Remove(entry);
    }
}

internal sealed class IntelSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> PreWarIntel { get; }

    public IntelSettings(ConfigFile config)
    {
        const string section = "Intel";
        Enabled = config.Bind(section, "Enabled", true,
            "Build each faction's fog-of-war threat picture: known enemy air defence with vanilla's real " +
            "engagement cones, launch memory and scouted ground. It reads only each faction's own tracking, " +
            "patches nothing and sends nothing. The theater staff and the SA page read it and fall back to " +
            "their old behaviour without it. Read at startup.");
        PreWarIntel = config.Bind(section, "PreWarIntel", true,
            "Each faction starts the mission knowing the other factions' fixed, mission-placed air-defence " +
            "sites, labelled PRE-WAR until its own tracking confirms them. Mobile units, factory output and " +
            "garrisons are never pre-war. Off: knowledge comes strictly from live tracking. Read when a " +
            "mission starts.");
    }
}
