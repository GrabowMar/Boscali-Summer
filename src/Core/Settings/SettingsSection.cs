using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace BoscaliSummer.Core.Settings;

/// <summary>
/// Declares the settings of one config section: binds each key and places it on the client options, the key list or the
/// host table, or shares it from the host.
/// </summary>
internal sealed class SettingsSection
{
    private readonly SettingsRegistry registry;
    private readonly Action<ClientSetting> trackClient;
    private readonly Action<ClientKeySetting> trackKey;
    private readonly Action<HostSettingsTable> trackHostTable;
    private readonly Action<ConfigEntryBase> trackHostEntry;
    private readonly Action<ConfigEntryBase> trackSwitchEntry;
    private readonly Action<Action> trackTeardown;
    private readonly Dictionary<(string section, HostSettingsPage page), HostSettingsTable> hostTables =
        new Dictionary<(string, HostSettingsPage), HostSettingsTable>();

    public string Name { get; }

    internal SettingsSection(
        SettingsRegistry registry,
        string name,
        Action<ClientSetting> trackClient = null,
        Action<ClientKeySetting> trackKey = null,
        Action<HostSettingsTable> trackHostTable = null,
        Action<ConfigEntryBase> trackHostEntry = null,
        Action<ConfigEntryBase> trackSwitchEntry = null,
        Action<Action> trackTeardown = null)
    {
        this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        this.trackClient = trackClient;
        this.trackKey = trackKey;
        this.trackHostTable = trackHostTable;
        this.trackHostEntry = trackHostEntry;
        this.trackSwitchEntry = trackSwitchEntry;
        this.trackTeardown = trackTeardown;
    }

    internal void OnTeardown(Action action)
    {
        if (action != null) trackTeardown?.Invoke(action);
    }

    public ConfigEntry<T> Entry<T>(string key, T defaultValue, string description, AcceptableValueBase acceptable = null)
    {
        ConfigDescription desc = acceptable != null
            ? new ConfigDescription(description ?? string.Empty, acceptable)
            : new ConfigDescription(description ?? string.Empty);
        ConfigEntry<T> entry = registry.File.Bind(Name, key, defaultValue, desc);
        ConfigMenu.HideLazy(entry);
        return entry;
    }

    public ConfigEntry<bool> Toggle(string key, bool defaultValue, string description) =>
        Entry(key, defaultValue, description);

    public ConfigEntry<bool> Switch(string key, bool defaultValue, string description)
    {
        ConfigEntry<bool> entry = Entry(key, defaultValue, description);
        RegisterSwitch(entry);
        return entry;
    }

    public ConfigEntry<bool> ClientToggle(
        string key, bool defaultValue, string configDesc,
        string label, string help,
        out ClientSettingToggle row,
        SettingsTab tab = SettingsTab.Visuals, string uiSection = null,
        bool?[] presets = null, ClientSettingToggle requires = null,
        Func<string> gate = null, Action<bool> onChanged = null,
        Func<bool> visible = null)
    {
        ConfigEntry<bool> entry = Entry(key, defaultValue, configDesc);
        row = new ClientSettingToggle(uiSection ?? Name.ToUpperInvariant(), label, help, entry, presets, requires, tab, onChanged);
        if (gate != null) row.Gate = gate;
        if (visible != null) row.Visible = visible;
        RegisterClient(row);
        return entry;
    }

    public ConfigEntry<bool> ClientToggle(
        string key, bool defaultValue, string configDesc,
        string label, string help,
        SettingsTab tab = SettingsTab.Visuals, string uiSection = null,
        bool?[] presets = null, ClientSettingToggle requires = null,
        Func<string> gate = null, Action<bool> onChanged = null,
        Func<bool> visible = null) =>
        ClientToggle(key, defaultValue, configDesc, label, help, out _, tab, uiSection, presets, requires, gate, onChanged, visible);

    public ConfigEntry<float> ClientLevel(
        string key, float defaultValue, string configDesc,
        float min, float max, float step,
        string label, string help,
        SettingsTab tab = SettingsTab.Visuals, string uiSection = null,
        Func<float, string> format = null, ClientSettingToggle requires = null,
        string ringGroup = null, Func<string> gate = null,
        Func<bool> visible = null, float?[] presets = null)
    {
        ConfigEntry<float> entry = Entry(key, defaultValue, configDesc, new AcceptableValueRange<float>(min, max));
        var row = new ClientSettingLevel(uiSection ?? Name.ToUpperInvariant(), label, help, entry, min, max, step, format, requires, tab, ringGroup, presets);
        if (gate != null) row.Gate = gate;
        if (visible != null) row.Visible = visible;
        RegisterClient(row);
        return entry;
    }

    public ConfigEntry<TEnum> ClientChoice<TEnum>(
        string key, TEnum defaultValue, string configDesc,
        string label, string help, string[] names,
        SettingsTab tab = SettingsTab.Visuals, string uiSection = null,
        ClientSettingToggle requires = null,
        TEnum?[] presets = null, TEnum[] values = null, Func<string> gate = null,
        Func<bool> visible = null) where TEnum : struct, Enum
    {
        ConfigEntry<TEnum> entry = Entry(key, defaultValue, configDesc);
        var row = new ClientSettingChoice<TEnum>(uiSection ?? Name.ToUpperInvariant(), label, help, entry, names, requires, presets, values, tab);
        if (gate != null) row.Gate = gate;
        if (visible != null) row.Visible = visible;
        RegisterClient(row);
        return entry;
    }

    public ConfigEntry<KeyCode> Key(
        string key, KeyCode defaultValue, string configDesc,
        string label, string help, bool onPrompt = true)
    {
        ConfigEntry<KeyCode> entry = Entry(key, defaultValue, configDesc);
        var row = new ClientKeySetting(label, help, entry, onPrompt);
        if (trackKey != null) trackKey(row);
        else ClientSettingsBoard.Live?.AddKey(label, help, entry, onPrompt);
        return entry;
    }

    public ConfigEntry<KeyboardShortcut> Shortcut(
        string key, KeyboardShortcut defaultValue, string configDesc) =>
        Entry(key, defaultValue, configDesc);

    public ConfigEntry<bool> HostToggle(
        int rowId, string key, bool defaultValue, string configDesc,
        string label, string help,
        HostSettingsPage page = HostSettingsPage.Settings,
        Func<string> unavailable = null, string tableSection = null)
    {
        ConfigEntry<bool> entry = HostOnly(key, defaultValue, configDesc);
        GetOrCreateTable(tableSection, page).Toggle(rowId, entry, label, help, unavailable);
        return entry;
    }

    public ConfigEntry<float> HostNumber(
        int rowId, string key, float defaultValue, float min, float max, float step, string configDesc,
        string label, string help,
        Func<float, string> format = null, HostSettingsPage page = HostSettingsPage.Settings,
        Func<string> unavailable = null, string tableSection = null)
    {
        ConfigEntry<float> entry = HostOnly(key, defaultValue, configDesc, new AcceptableValueRange<float>(min, max));
        GetOrCreateTable(tableSection, page).Number(rowId, entry, label, help, step, format, unavailable);
        return entry;
    }

    public ConfigEntry<int> HostNumber(
        int rowId, string key, int defaultValue, int min, int max, int step, string configDesc,
        string label, string help,
        Func<int, string> format = null, HostSettingsPage page = HostSettingsPage.Settings,
        Func<string> unavailable = null, string tableSection = null)
    {
        ConfigEntry<int> entry = HostOnly(key, defaultValue, configDesc, new AcceptableValueRange<int>(min, max));
        GetOrCreateTable(tableSection, page).Number(rowId, entry, label, help, step, format, unavailable);
        return entry;
    }

    public ConfigEntry<TEnum> HostChoice<TEnum>(
        int rowId, string key, TEnum defaultValue, string configDesc,
        string label, string help,
        HostSettingsPage page = HostSettingsPage.Settings,
        Func<string> unavailable = null, string tableSection = null) where TEnum : struct, Enum
    {
        ConfigEntry<TEnum> entry = HostOnly(key, defaultValue, configDesc);
        GetOrCreateTable(tableSection, page).Choice(rowId, entry, label, help, unavailable);
        return entry;
    }

    public ConfigEntry<T> HostOnly<T>(string key, T defaultValue, string description, AcceptableValueBase acceptable = null)
    {
        ConfigEntry<T> entry = Entry(key, defaultValue, description, acceptable);
        RegisterHost(entry);
        return entry;
    }

    private HostSettingsTable GetOrCreateTable(string tableSection, HostSettingsPage page)
    {
        string title = string.IsNullOrEmpty(tableSection) ? Name.ToUpperInvariant() : tableSection;
        (string title, HostSettingsPage page) key = (title, page);
        if (!hostTables.TryGetValue(key, out HostSettingsTable table))
        {
            table = new HostSettingsTable(title, page);
            hostTables.Add(key, table);
            if (trackHostTable != null) trackHostTable(table);
            else HostSettingsBoard.Live?.Add(table);
        }
        return table;
    }

    private void RegisterClient(ClientSetting setting)
    {
        if (trackClient != null) trackClient(setting);
        else ClientSettingsBoard.Live?.Add(setting);
    }

    private void RegisterHost(ConfigEntryBase entry)
    {
        if (trackHostEntry != null) trackHostEntry(entry);
        else registry.RegisterHostEntry(entry);
    }

    private void RegisterSwitch(ConfigEntryBase entry)
    {
        if (trackSwitchEntry != null) trackSwitchEntry(entry);
        else registry.RegisterSwitchEntry(entry);
    }
}
