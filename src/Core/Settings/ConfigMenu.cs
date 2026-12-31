using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BoscaliSummer.Core.Ui;
using UnityEngine;

namespace BoscaliSummer.Core.Settings;

internal sealed class ConfigurationManagerAttributes
{
    public bool? IsAdvanced;
    public string Category;
    public string DispName;
    public int? Order;
    public bool? ReadOnly;
    public bool? Browsable;
    public Action<ConfigEntryBase> CustomDrawer;
    public bool? HideDefaultButton;
}

/// <summary>
/// Decides which config entries the F1 configuration window lists and under what name, hides the rest unless ExpertSettings
/// is on, and marks entries read-only.
/// </summary>
internal static class ConfigMenu
{
    private static readonly string KeysCategory = MfdStrings.Shell.ConfigCatKeys;

    private static readonly string[][] Menu =
    {
        new[] { MfdStrings.Shell.ConfigCatGeneral, "Effects", "VisualQuality", MfdStrings.Settings.VisualQuality },
        new[] { MfdStrings.Shell.ConfigCatGeneral, "Performance", "OptimizationLevel", MfdStrings.Settings.CpuOptimizations },
        new[] { MfdStrings.Shell.ConfigCatGeneral, "Mission", "AskAtStart", MfdStrings.Shell.ConfigDispAskAtStart },
        new[] { MfdStrings.Shell.ConfigCatGeneral, "Command", "Enabled", MfdStrings.Shell.ConfigDispCommandEnabled },
        new[] { MfdStrings.Shell.ConfigCatGeneral, "Meta", "ExpertSettings", MfdStrings.Shell.ConfigDispExpertSettings },
        new[] { MfdStrings.Shell.ConfigCatEssentialKeys, "Keys", "MiscMenuKey", MfdStrings.Shell.ConfigDispMiscMenuKey },
    };

    private static readonly Dictionary<ConfigDefinition, ConfigurationManagerAttributes> ListedMenu = BuildListedMenu();

    private static readonly HashSet<ConfigDefinition> AlwaysHidden = new HashSet<ConfigDefinition>
    {
        new ConfigDefinition("Command", "ExpandedMapUi"),
        new ConfigDefinition("Command", "QuietVisorDefaults"),
    };

    private static bool expertEnabled;

    private static Dictionary<ConfigDefinition, ConfigurationManagerAttributes> BuildListedMenu()
    {
        var listed = new Dictionary<ConfigDefinition, ConfigurationManagerAttributes>(Menu.Length);
        for (int i = 0; i < Menu.Length; i++)
        {
            listed[new ConfigDefinition(Menu[i][1], Menu[i][2])] = new ConfigurationManagerAttributes
            {
                IsAdvanced = false,
                Category = Menu[i][0],
                DispName = Menu[i][3],
                Order = Menu.Length - i,
            };
        }
        return listed;
    }

    public static void Init(ConfigFile config)
    {
        if (config == null) return;
        expertEnabled = config.Bind("Meta", "ExpertSettings", false,
            "List every setting in the F1 window's advanced view, not only the switches. " +
            "The hidden values are for tuning. Change them only if you know what they affect. Applies at the next launch.").Value;
    }

    public static void Apply(ConfigFile config)
    {
        if (GameRefs.BepInExRefs.ConfigEntryDescriptionRef == null || config == null) return;
        Init(config);

        foreach (KeyValuePair<ConfigDefinition, ConfigEntryBase> bound in config)
            ApplyEntry(bound.Value, resetDebugBools: true);
    }

    public static void HideLazy(ConfigEntryBase entry)
    {
        if (entry == null || GameRefs.BepInExRefs.ConfigEntryDescriptionRef == null) return;
        ApplyEntry(entry, resetDebugBools: false);
    }

    private static void ApplyEntry(ConfigEntryBase entry, bool resetDebugBools)
    {
        if (entry == null) return;
        ConfigDefinition def = entry.Definition;
        if (AlwaysHidden.Contains(def))
        {
            if (resetDebugBools || !HasExistingNonBrowsable(entry))
                Tag(entry, new ConfigurationManagerAttributes { Browsable = false });
            return;
        }

        string section = def.Section;
        string key = def.Key;
        if (resetDebugBools && section == "Debug" && !key.Contains("Verbose"))
        {
            if (entry.SettingType == typeof(bool)) entry.BoxedValue = false;
            Tag(entry, new ConfigurationManagerAttributes { Browsable = false });
            return;
        }

        if (HasExistingAttributes(entry)) return;

        bool keybind = entry.SettingType == typeof(KeyCode) || entry.SettingType == typeof(KeyboardShortcut);
        ConfigurationManagerAttributes hint;
        if (ListedMenu.TryGetValue(def, out ConfigurationManagerAttributes listed))
        {
            hint = new ConfigurationManagerAttributes
            {
                IsAdvanced = listed.IsAdvanced,
                Category = listed.Category,
                DispName = listed.DispName,
                Order = listed.Order,
            };
        }
        else if (!expertEnabled)
        {
            hint = new ConfigurationManagerAttributes { IsAdvanced = true, Browsable = false };
        }
        else if (keybind && section != "Debug")
        {
            hint = new ConfigurationManagerAttributes
            {
                IsAdvanced = true,
                Category = KeysCategory,
                DispName = section == "Keys" ? key : section + ": " + key,
            };
        }
        else
        {
            hint = new ConfigurationManagerAttributes { IsAdvanced = true };
        }

        Tag(entry, hint);
    }

    private static bool HasExistingAttributes(ConfigEntryBase entry)
    {
        object[] tags = entry?.Description?.Tags;
        if (tags == null) return false;
        for (int i = 0; i < tags.Length; i++)
            if (tags[i] is ConfigurationManagerAttributes) return true;
        return false;
    }

    private static bool HasExistingNonBrowsable(ConfigEntryBase entry)
    {
        object[] tags = entry?.Description?.Tags;
        if (tags == null) return false;
        for (int i = 0; i < tags.Length; i++)
            if (tags[i] is ConfigurationManagerAttributes attr && attr.Browsable == false) return true;
        return false;
    }

    public static void SetReadOnly(IReadOnlyList<ConfigEntryBase> entries, bool readOnly)
    {
        if (entries == null) return;
        for (int i = 0; i < entries.Count; i++)
        {
            object[] tags = entries[i]?.Description?.Tags;
            if (tags == null) continue;
            for (int t = tags.Length - 1; t >= 0; t--)
            {
                if (!(tags[t] is ConfigurationManagerAttributes hint)) continue;
                hint.ReadOnly = readOnly ? true : (bool?)null;
                break;
            }
        }
    }

    private static void Tag(ConfigEntryBase entry, ConfigurationManagerAttributes hint)
    {
        var descRef = GameRefs.BepInExRefs.ConfigEntryDescriptionRef;
        if (descRef == null) return;
        ConfigDescription current = entry.Description;
        object[] existing = current?.Tags ?? Array.Empty<object>();
        var tags = new object[existing.Length + 1];
        Array.Copy(existing, tags, existing.Length);
        tags[existing.Length] = hint;

        descRef(entry) = new ConfigDescription(
            current?.Description ?? string.Empty, current?.AcceptableValues, tags);
    }
}
