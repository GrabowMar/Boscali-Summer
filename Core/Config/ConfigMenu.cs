using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using UnityEngine;

namespace BoscaliSummer.Core.Config
{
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
            new[] { "0 Mission", "Mission", "AskAtStart", "Ask which systems run at mission start" },
            new[] { "1 Battlefield", "Support", "Enabled", "Support calls (OPS) - needs Perk board" },
            new[] { "1 Battlefield", "Command", "Enabled", "Command map and STR - off also drops Trenches" },
            new[] { "1 Battlefield", "HighCommand", "Enabled", "Chain of command" },
            new[] { "1 Battlefield", "Intel", "Enabled", "Threat picture (AI intel)" },
            new[] { "1 Battlefield", "TheaterOps", "Enabled", "Living Front (AI ground staff)" },
            new[] { "1 Battlefield", "DynamicOperations", "Enabled", "Contracts" },
            new[] { "1 Battlefield", "Events", "Enabled", "World events" },
            new[] { "1 Battlefield", "Trenches", "Enabled", "Trenches and fortifications - needs Command" },
            new[] { "1 Battlefield", "Garrisons", "Enabled", "Zone garrisons" },
            new[] { "1 Battlefield", "Fires", "Enabled", "Fire ignition and spread" },
            new[] { "1 Battlefield", "CombatAdjust", "Enabled", "Combat adjustments (fog, missile failures, smoke)" },
            new[] { "1 Battlefield", "SeaStructures", "Enabled", "Sea structures (oil platforms, sea forts)" },
            new[] { "1 Battlefield", "Weather", "Enabled", "Dynamic weather" },
            new[] { "1 Battlefield", "Kaiju", "Enabled", "Kaiju" },
            new[] { "1 Battlefield", "Kaiju", "Summon", "KAIJU: summon / dismiss" },
            new[] { "1 Battlefield", "Spooktober", "Enabled", "Spooktober" },
            new[] { "1 Battlefield", "Spooktober", "AceDamageScale", "Spooktober ace: damage taken (x)" },
            new[] { "1 Battlefield", "Spooktober", "AcePhantomRangeKm", "Spooktober ace: phantom missile range (km)" },
            new[] { "1 Battlefield", "Spooktober", "AceBlinkCooldown", "Spooktober ace: blink cooldown (s)" },
            new[] { "1 Battlefield", "Spooktober", "AceRepairPerSecond", "Spooktober ace: self-repair (hull/s)" },
            new[] { "1 Battlefield", "Spooktober", "AceGunDamageScale", "Spooktober ace: gun damage (x)" },

            new[] { "2 Pilot and squadron", "Progression", "Enabled", "Perk board - off also drops OPS" },
            new[] { "2 Pilot and squadron", "Squad", "EnemyAceHunts", "Enemy ace hunts" },
            new[] { "2 Pilot and squadron", "Squadron", "SandboxFreeCalls", "Sandbox: calls cost nothing" },
            new[] { "2 Pilot and squadron", "Comms", "Enabled", "Map comms, polls and games" },

            new[] { "3 Cockpit", "Radio", "Enabled", "Cockpit radio" },
            new[] { "3 Cockpit", "Autopilot", "Enabled", "Autopilot and interaction menu" },
            new[] { "3 Cockpit", "QoL", "Enabled", "Quality of life" },
            new[] { "3 Cockpit", "Immersion", "Enabled", "Cockpit immersion (tune it on SET > COCKPIT)" },
        };

        public static void Apply(ConfigFile config)
        {
            FieldInfo description = typeof(ConfigEntryBase)
                .GetField("<Description>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            if (description == null) return;

            bool expert = config.Bind("Meta", "ExpertSettings", false,
                "List every setting in the F1 window's advanced view, not only the switches. " +
                "The hidden values are tuning: change them only if you know what they feed. Applies at the next launch.").Value;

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
                string section = bound.Key.Section;
                if (section == "Command" && bound.Key.Key == "ExpandedMapUi")
                {
                    Tag(description, entry, new ConfigurationManagerAttributes { Browsable = false });
                    continue;
                }

#if PUBLIC_RELEASE

                string key = bound.Key.Key;
                if (section == "Debug" && !key.Contains("Verbose") && key != "ExportLogs")
                {
                    if (entry.SettingType == typeof(bool)) entry.BoxedValue = false;
                    Tag(description, entry, new ConfigurationManagerAttributes { Browsable = false });
                    continue;
                }
#endif

                ConfigurationManagerAttributes hint;
                bool keybind = entry.SettingType == typeof(KeyCode) || entry.SettingType == typeof(KeyboardShortcut);
                if (listed.TryGetValue(bound.Key, out hint))
                {
                }
                else if (keybind && section != "Debug")
                {
                    hint = new ConfigurationManagerAttributes
                    {
                        IsAdvanced = false,
                        Category = KeysCategory,
                        DispName = section == "Keys" ? bound.Key.Key : section + ": " + bound.Key.Key
                    };
                }
                else
                {
                    hint = new ConfigurationManagerAttributes { IsAdvanced = true };
                    if (!expert) hint.Browsable = false;
                }

                Tag(description, entry, hint);
            }
        }

        public static void SetReadOnly(ConfigEntryBase[] entries, bool readOnly)
        {
            for (int i = 0; i < entries.Length; i++)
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
}
