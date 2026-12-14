using System;
using System.Collections.Generic;
using BepInEx.Configuration;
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

    public CoreSettings(ConfigFile config)
    {
        MissionAskAtStart = config.Bind("Mission", "AskAtStart", true,
            "Ask at the start of each mission which Boscali Summer systems run in it. " +
            "The prompt switches this off when you choose never to be asked.");
        MissionDisabledModules = config.Bind("Mission", "DisabledModules", "",
            "Module ids switched off by the last mission-start answer, comma separated. Empty runs everything.");
        MissionRemembered = config.Bind("Mission", "RememberedMissions", "{}",
            "Answers remembered per mission name (JSON: mission name to switched-off module ids). " +
            "Set to {} to be asked on those missions again.");
        MiscMenuKey = config.Bind("Keys", "MiscMenuKey", KeyCode.F7,
            "Toggle the standalone MISC (ARES / EXTRAS) window directly, including when the tactical map extension (AVIONICS) is turned off. None disables the shortcut.");
    }
}

internal sealed class SettingsRegistry
{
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
