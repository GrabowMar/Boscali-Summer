using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using BoscaliSummer.Core.Ui;
using UnityEngine;

namespace BoscaliSummer.Core.Settings;

public enum SettingsTab : byte
{
    Panels = 0,
    Map = 1,
    Hud = 2,
    Visuals = 3,
    Performance = 4,
    Compat = 5
}

internal static class ClientPreset
{
    public static readonly string[] Names = { "QUALITY", "BALANCED", "FAST" };
    public static readonly bool?[] Light = { true, true, false };
    public static readonly bool?[] Heavy = { true, false, false };
    public static readonly bool?[] Saver = { false, true, true };
    public static readonly bool?[] LastResort = { false, false, true };
    public static readonly bool?[] OffOnQualityBalanced = { false, false, null };
}

internal abstract class ClientSetting
{
    protected ClientSetting(
        string section,
        string label,
        string help,
        ConfigEntryBase entry,
        ClientSettingToggle requires,
        SettingsTab tab = SettingsTab.Visuals,
        string ringGroup = null,
        Action changed = null)
    {
        Section = section;
        Label = label;
        Help = help;
        Entry = entry;
        Requires = requires;
        Tab = tab;
        RingGroup = ringGroup;
        Changed = changed;
    }

    public string Section { get; }
    public string Label { get; }
    public string Help { get; }
    public ConfigEntryBase Entry { get; }
    public ClientSettingToggle Requires { get; }
    public SettingsTab Tab { get; }
    public string RingGroup { get; }
    public Action Changed { get; set; }

    public Func<string> Gate { get; set; }
    public Func<bool> Visible { get; set; }
    public bool Available => Gate?.Invoke() == null && (Requires == null || Requires.Value && Requires.Available);
    public string Reason => Gate?.Invoke() ?? (Requires == null ? Help : !Requires.Available ? Requires.Reason : MfdStrings.Shell.TurnOnFirst(Requires.Label));
    public void Reset() => Entry.BoxedValue = Entry.DefaultValue;
}

internal sealed class ClientSettingToggle : ClientSetting
{
    private readonly ConfigEntry<bool> entry;

    internal ClientSettingToggle(
        string section,
        string label,
        string help,
        ConfigEntry<bool> entry,
        bool?[] presets,
        ClientSettingToggle requires,
        SettingsTab tab = SettingsTab.Visuals,
        Action<bool> onChanged = null)
        : base(section, label, help, entry, requires, tab, null, onChanged == null ? null : () => onChanged(entry.Value))
    {
        Presets = presets;
        this.entry = entry;
    }

    public bool?[] Presets { get; }
    public bool Value => entry.Value;
    public void Set(bool value)
    {
        entry.Value = value;
        Changed?.Invoke();
    }
}

internal sealed class ClientSettingLevel : ClientSetting
{
    private readonly ConfigEntry<float> entry;
    private readonly Func<float, string> text;

    internal ClientSettingLevel(
        string section,
        string label,
        string help,
        ConfigEntry<float> entry,
        float min,
        float max,
        float step,
        Func<float, string> text,
        ClientSettingToggle requires,
        SettingsTab tab = SettingsTab.Visuals,
        string ringGroup = null)
        : base(section, label, help, entry, requires, tab, ringGroup)
    {
        this.entry = entry;
        this.text = text ?? (v => Mathf.RoundToInt(v * 100f).ToString(CultureInfo.InvariantCulture) + "%");
        Min = min;
        Max = max;
        Step = step;
    }

    public float Min { get; }
    public float Max { get; }
    public float Step { get; }
    public float Level01 => Max > Min ? Mathf.Clamp01((entry.Value - Min) / (Max - Min)) : 0f;
    public string Text => text(entry.Value);
    public void Nudge(int d)
    {
        entry.Value = Mathf.Clamp(Mathf.Round((entry.Value + d * Step) * 100f) / 100f, Min, Max);
        Changed?.Invoke();
    }
    public void SetNormalized(float norm)
    {
        if (Max <= Min || float.IsNaN(norm)) return;
        float next = HostSettingMath.FromNormalized(norm, Min, Max, Step);
        if (System.Math.Abs(entry.Value - next) <= 1e-5f) return;
        entry.Value = next;
        Changed?.Invoke();
    }
}

internal sealed class ClientSettingChoice : ClientSetting
{
    private readonly Array values;

    internal ClientSettingChoice(
        string section,
        string label,
        string help,
        ConfigEntryBase entry,
        string[] names,
        ClientSettingToggle requires,
        object[] presets = null,
        Array values = null,
        SettingsTab tab = SettingsTab.Visuals)
        : base(section, label, help, entry, requires, tab)
    {
        this.values = values ?? Enum.GetValues(entry.SettingType);
        Names = names;
        Presets = presets;
    }

    public string[] Names { get; }
    public object[] Presets { get; }
    public int Index => Array.IndexOf(values, Entry.BoxedValue);
    public void Select(int i)
    {
        Entry.BoxedValue = values.GetValue(i);
        Changed?.Invoke();
    }
}

internal sealed class ClientKeySetting
{
    internal ClientKeySetting(string label, string help, ConfigEntry<KeyCode> entry, bool onPrompt)
    {
        Label = label;
        Help = help;
        Entry = entry;
        OnPrompt = onPrompt;
    }

    public string Label { get; }
    public string Help { get; }
    public ConfigEntry<KeyCode> Entry { get; }
    public bool OnPrompt { get; }
}

/// <summary>
/// The local player's option rows and key bindings shown on the in-game settings page, with the visual quality presets that
/// set many of them at once.
/// </summary>
internal sealed class ClientSettingsBoard
{
    private readonly List<ClientSetting> rows = new List<ClientSetting>();
    private readonly List<ClientKeySetting> keys = new List<ClientKeySetting>();

    internal static ClientSettingsBoard Live { get; private set; }
    internal ClientSettingsBoard() => Live = this;

    public IReadOnlyList<ClientSetting> Rows => rows;
    public IReadOnlyList<ClientKeySetting> Keys => keys;

    public ClientKeySetting AddKey(string label, string help, ConfigEntry<KeyCode> entry, bool onPrompt = true)
    {
        var key = new ClientKeySetting(label, help, entry, onPrompt);
        keys.Add(key);
        return key;
    }

    public void Remove(ClientKeySetting key) => keys.Remove(key);

    public T Add<T>(T row) where T : ClientSetting
    {
        if (row != null) rows.Add(row);
        return row;
    }

    public void Remove(ClientSetting row)
    {
        if (row != null) rows.Remove(row);
    }

    public void ApplyPreset(int preset)
    {
        ConfigFile file = null;
        for (int i = 0; i < rows.Count && file == null; i++) file = rows[i]?.Entry?.ConfigFile;
        bool save = file != null && file.SaveOnConfigSet;
        if (file != null) file.SaveOnConfigSet = false;
        try
        {
            foreach (ClientSetting row in rows)
            {
                if (row is ClientSettingToggle t && t.Presets != null && t.Presets[preset].HasValue && t.Value != t.Presets[preset].Value)
                    t.Set(t.Presets[preset].Value);
                else if (row is ClientSettingChoice c && c.Presets != null && c.Presets[preset] != null && !Equals(c.Entry.BoxedValue, c.Presets[preset]))
                {
                    c.Entry.BoxedValue = c.Presets[preset];
                    c.Changed?.Invoke();
                }
            }
        }
        finally
        {
            if (file != null) file.SaveOnConfigSet = save;
        }
        if (save) file.Save();
    }

    public bool MatchesPreset(int preset)
    {
        foreach (ClientSetting row in rows)
        {
            if (row is ClientSettingToggle t && t.Presets != null && t.Presets[preset].HasValue && t.Value != t.Presets[preset].Value) return false;
            if (row is ClientSettingChoice c && c.Presets != null && c.Presets[preset] != null && !Equals(c.Entry.BoxedValue, c.Presets[preset])) return false;
        }
        return true;
    }
}
