using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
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

internal static class ConfigMenu
{
    private const string KeysCategory = "Keys";

    private static readonly string[][] Menu =
    {
        new[] { "0 General", "Mission", "AskAtStart", "Ask which systems run at mission start" },
        new[] { "0 General", "Command", "Enabled", "Command map and MFD console (needs restart)" },
        new[] { "0 General", "Meta", "ExpertSettings", "Show all advanced config & keys in F1 (needs restart)" },
        new[] { "1 Essential Keys", "Keys", "MiscMenuKey", "Open standalone MISC window key" },
    };

    private static readonly HashSet<ConfigDefinition> AlwaysHidden = new HashSet<ConfigDefinition>
    {
        new ConfigDefinition("Command", "ExpandedMapUi"),
        new ConfigDefinition("Command", "QuietVisorDefaults"),
        new ConfigDefinition("TacBoard", "SmallerDefaultScale"),
        new ConfigDefinition("TacBoard", "GlowDefaultShade"),
        new ConfigDefinition("TacBoard", "ShadowOffShade"),
        new ConfigDefinition("Performance", "OptimizeCinematicStreaks"),
        new ConfigDefinition("Effects", "Lut"),
        new ConfigDefinition("Effects", "LutStrength"),
        new ConfigDefinition("Progression", "PerkStrength"),
    };

    private static readonly FieldInfo DescriptionField = typeof(ConfigEntryBase)
        .GetField("<Description>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
    private static bool expertEnabled;

    public static void Init(ConfigFile config)
    {
        if (config == null) return;
        expertEnabled = config.Bind("Meta", "ExpertSettings", false,
            "List every setting in the F1 window's advanced view, not only the switches. " +
            "The hidden values are tuning: change them only if you know what they feed. Applies at the next launch.").Value;
    }

    public static void Apply(ConfigFile config)
    {
        if (DescriptionField == null || config == null) return;

        Init(config);

        var listed = new Dictionary<ConfigDefinition, ConfigurationManagerAttributes>(Menu.Length);
        for (int i = 0; i < Menu.Length; i++)
        {
            listed[new ConfigDefinition(Menu[i][1], Menu[i][2])] = new ConfigurationManagerAttributes
            {
                IsAdvanced = false,
                Category = Menu[i][0],
                DispName = Menu[i][3],
                Order = Menu.Length - i
            };
        }

        foreach (KeyValuePair<ConfigDefinition, ConfigEntryBase> bound in config)
        {
            ConfigEntryBase entry = bound.Value;
            if (entry == null) continue;
            if (AlwaysHidden.Contains(bound.Key))
            {
                Tag(DescriptionField, entry, new ConfigurationManagerAttributes { Browsable = false });
                continue;
            }

            string section = bound.Key.Section;
            string key = bound.Key.Key;
            if (section == "Debug" && !key.Contains("Verbose"))
            {
                if (entry.SettingType == typeof(bool)) entry.BoxedValue = false;
                Tag(DescriptionField, entry, new ConfigurationManagerAttributes { Browsable = false });
                continue;
            }

            if (HasExistingAttributes(entry)) continue;

            ConfigurationManagerAttributes hint;
            bool keybind = entry.SettingType == typeof(KeyCode) || entry.SettingType == typeof(KeyboardShortcut);
            if (listed.TryGetValue(bound.Key, out hint))
            {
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
                    DispName = section == "Keys" ? key : section + ": " + key
                };
            }
            else
            {
                hint = new ConfigurationManagerAttributes { IsAdvanced = true };
            }

            Tag(DescriptionField, entry, hint);
        }
    }

    public static void HideLazy(ConfigEntryBase entry)
    {
        if (entry == null || DescriptionField == null) return;
        ConfigDefinition def = entry.Definition;
        if (AlwaysHidden.Contains(def))
        {
            if (!HasExistingNonBrowsable(entry))
                Tag(DescriptionField, entry, new ConfigurationManagerAttributes { Browsable = false });
            return;
        }
        if (HasExistingAttributes(entry)) return;
        bool keybind = entry.SettingType == typeof(KeyCode) || entry.SettingType == typeof(KeyboardShortcut);
        ConfigurationManagerAttributes hint;
        if (def.Section == "Command" && def.Key == "Enabled")
            hint = new ConfigurationManagerAttributes { IsAdvanced = false, Category = "0 General", DispName = "Command map and MFD console (needs restart)", Order = Menu.Length - 1 };
        else if (!expertEnabled)
            hint = new ConfigurationManagerAttributes { IsAdvanced = true, Browsable = false };
        else if (keybind && def.Section != "Debug")
            hint = new ConfigurationManagerAttributes { IsAdvanced = true, Category = KeysCategory, DispName = def.Section == "Keys" ? def.Key : def.Section + ": " + def.Key };
        else
            hint = new ConfigurationManagerAttributes { IsAdvanced = true };
        Tag(DescriptionField, entry, hint);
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

    private static void Tag(FieldInfo field, ConfigEntryBase entry, ConfigurationManagerAttributes hint)
    {
        ConfigDescription current = entry.Description;
        object[] existing = current?.Tags ?? Array.Empty<object>();
        var tags = new object[existing.Length + 1];
        Array.Copy(existing, tags, existing.Length);
        tags[existing.Length] = hint;

        field.SetValue(entry, new ConfigDescription(
            current?.Description ?? string.Empty, current?.AcceptableValues, tags));
    }
}
