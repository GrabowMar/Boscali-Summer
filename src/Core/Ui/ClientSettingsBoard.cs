using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Ui
{
    internal static class ClientPreset
    {
        public static readonly string[] Names = { "QUALITY", "BALANCED", "FAST" };

        public static readonly bool?[] Light = { true, true, false };

        public static readonly bool?[] Heavy = { true, false, false };

        public static readonly bool?[] Saver = { false, true, true };

        public static readonly bool?[] LastResort = { false, false, true };

        public static readonly bool?[] OffOnFast = { null, null, false };

        public static readonly bool?[] OffOnQualityBalanced = { false, false, null };
    }

    internal abstract class ClientSetting
    {
        protected ClientSetting(string section, string label, string help, ConfigEntryBase entry, ClientSettingToggle requires)
        {
            Section = section;
            Label = label;
            Help = help;
            Entry = entry;
            Requires = requires;
        }

        public string Section { get; }
        public string Label { get; }
        public string Help { get; }
        public ConfigEntryBase Entry { get; }
        public ClientSettingToggle Requires { get; }

        public Func<string> Gate { get; set; }
        public bool Available => Gate?.Invoke() == null && (Requires == null || Requires.Value && Requires.Available);
        public string Reason => Gate?.Invoke() ?? (Requires == null ? Help : !Requires.Available ? Requires.Reason : "Turn on " + Requires.Label + " first.");
        public void Reset() => Entry.BoxedValue = Entry.DefaultValue;
    }

    internal sealed class ClientSettingToggle : ClientSetting
    {
        private readonly ConfigEntry<bool> entry;

        internal ClientSettingToggle(string section, string label, string help, ConfigEntry<bool> entry,
            bool?[] presets, ClientSettingToggle requires) : base(section, label, help, entry, requires)
        {
            Presets = presets;
            this.entry = entry;
        }

        public bool?[] Presets { get; }
        public bool Value => entry.Value;
        public void Set(bool value) => entry.Value = value;
    }

    internal sealed class ClientSettingLevel : ClientSetting
    {
        private readonly ConfigEntry<float> entry;
        private readonly Func<float, string> text;

        internal ClientSettingLevel(string section, string label, string help, ConfigEntry<float> entry, float min, float max,
            float step, Func<float, string> text, ClientSettingToggle requires) : base(section, label, help, entry, requires)
        {
            this.entry = entry;
            this.text = text ?? (v => AvNum.Percent(v));
            Min = min;
            Max = max;
            Step = step;
        }

        public float Min { get; }
        public float Max { get; }
        public float Step { get; }
        public float Level01 => Mathf.Clamp01((entry.Value - Min) / (Max - Min));
        public string Text => text(entry.Value);
        public bool CanStep(int d) => d < 0 ? entry.Value > Min + .001f : entry.Value < Max - .001f;
        public void Nudge(int d) => entry.Value = Mathf.Clamp(Mathf.Round((entry.Value + d * Step) * 100f) / 100f, Min, Max);
    }

    internal sealed class ClientSettingChoice : ClientSetting
    {
        private readonly Array values;

        internal ClientSettingChoice(string section, string label, string help, ConfigEntryBase entry, string[] names,
            ClientSettingToggle requires, object[] presets = null, Array values = null) : base(section, label, help, entry, requires)
        {
            this.values = values ?? Enum.GetValues(entry.SettingType);
            Names = names;
            Presets = presets;
        }

        public string[] Names { get; }

        public object[] Presets { get; }
        public int Index => Array.IndexOf(values, Entry.BoxedValue);
        public void Select(int i) => Entry.BoxedValue = values.GetValue(i);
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
            rows.Add(row);
            return row;
        }

        public void Remove(ClientSetting row) => rows.Remove(row);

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
                        c.Entry.BoxedValue = c.Presets[preset];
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
}
