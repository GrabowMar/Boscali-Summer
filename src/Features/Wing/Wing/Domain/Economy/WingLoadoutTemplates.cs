using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal static class WingLoadoutTemplates
    {
        private const string CustomName = "CUSTOM";

        private static readonly List<LoadoutTemplateRecord> records = new List<LoadoutTemplateRecord>();
        private static readonly List<(LiveryKey key, string label)> nativeScratch = new List<(LiveryKey, string)>();
        private static readonly List<LiveryOption> spawnScratch = new List<LiveryOption>();
        private static Dictionary<string, string> liveries = new Dictionary<string, string>();
        private static bool loaded;

        private static readonly Dictionary<(AircraftDefinition, Faction), (bool found, LiveryKey key)> savedLiveries =
            new Dictionary<(AircraftDefinition, Faction), (bool, LiveryKey)>();
        private static int savedLiveriesRevision = -1;
        private const int SavedLiveryCeiling = 64;

        public static int Revision { get; private set; }

        public struct LiveryOption
        {
            public LiveryKey Key;
            public string Label, Token;
        }

        public static void Liveries(AircraftDefinition definition, Faction faction, List<LiveryOption> into)
        {
            into.Clear();
            into.Add(new LiveryOption { Label = LoadoutWords.Standard });
            if (definition == null || definition.aircraftParameters == null || faction == null) return;
            try
            {
                nativeScratch.Clear();
                LoadoutSelector.GetLiveryOptions(nativeScratch, definition, faction.factionName, true);
                foreach ((LiveryKey key, string label) in nativeScratch)
                    into.Add(new LiveryOption
                    {
                        Key = key, Token = TokenOf(key), Label = LoadoutWords.Livery(string.IsNullOrEmpty(label) ? "LIVERY " + into.Count : label),
                    });
            }
            catch (Exception e)
            {
                WingLog.Verbose("[Loadout] liveries for " + definition.unitName + " could not be listed: " + e.Message);
            }
        }

        public static string TokenOf(LiveryKey key)
        {
            key.Save(out LiveryKey.KeyType type, out int index, out string name);
            return LiveryChoice.Token((LiveryKind)(byte)type, index, name);
        }

        public static string LiveryTokenOf(AircraftDefinition definition)
        {
            EnsureLoaded();
            string key = KeyOf(definition);
            return key != null && liveries.TryGetValue(key, out string token) ? token : null;
        }

        public static void SetLivery(AircraftDefinition definition, string token)
        {
            EnsureLoaded();
            string key = KeyOf(definition);
            if (key == null || LiveryTokenOf(definition) == token) return;
            if (token == null) liveries.Remove(key);
            else liveries[key] = token;
            try
            {
                if (!WingConfig.SimRun) WingSettings.Instance.LoadoutLiveries.Value = LiveryChoice.Encode(liveries);
            }
            catch (Exception e)
            {
                WingLog.Logger.LogWarning("[Loadout] liveries could not be saved: " + e.Message);
            }
            Revision++;
        }

        public static LiveryKey LiveryFor(AircraftDefinition definition, FactionHQ hq)
        {
            Faction faction = hq != null ? hq.faction : null;
            string token = LiveryTokenOf(definition);
            if (token != null && faction != null)
            {
                if (savedLiveriesRevision != Revision || savedLiveries.Count >= SavedLiveryCeiling)
                {
                    savedLiveries.Clear();
                    savedLiveriesRevision = Revision;
                }
                var at = (definition, faction);
                if (!savedLiveries.TryGetValue(at, out (bool found, LiveryKey key) hit))
                {
                    Liveries(definition, faction, spawnScratch);
                    foreach (LiveryOption o in spawnScratch)
                        if (o.Token == token)
                        {
                            hit = (true, o.Key);
                            break;
                        }
                    savedLiveries[at] = hit;
                }
                if (hit.found) return hit.key;
            }
            AircraftParameters p = definition != null ? definition.aircraftParameters : null;
            return p != null && faction != null ? new LiveryKey(p.GetRandomLiveryForFaction(faction)) : default;
        }

        private static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                records.Clear();
                records.AddRange(LoadoutTemplateCodec.Decode(WingSettings.Instance.LoadoutTemplates.Value));
                var seen = new HashSet<string>();
                records.RemoveAll(r => !seen.Add(r.AirframeKey));
            }
            catch (Exception e)
            {
                records.Clear();
                WingLog.Logger.LogWarning("[Loadout] saved loadouts could not be read and have been ignored: " + e.Message);
            }
            try
            {
                liveries = LiveryChoice.Decode(WingSettings.Instance.LoadoutLiveries.Value);
            }
            catch (Exception e)
            {
                liveries = new Dictionary<string, string>();
                WingLog.Logger.LogWarning("[Loadout] saved liveries could not be read and have been ignored: " + e.Message);
            }
        }

        private static void Save()
        {
            try
            {
                if (!WingConfig.SimRun) WingSettings.Instance.LoadoutTemplates.Value = LoadoutTemplateCodec.Encode(records);
            }
            catch (Exception e)
            {
                WingLog.Logger.LogWarning("[Loadout] loadouts could not be saved: " + e.Message);
            }
            Revision++;
        }

        public static LoadoutTemplateRecord CustomFor(AircraftDefinition definition)
        {
            EnsureLoaded();
            string key = KeyOf(definition);
            if (key == null) return null;
            foreach (LoadoutTemplateRecord r in records)
                if (r.AirframeKey == key) return r;
            return null;
        }

        public static LoadoutTemplateRecord ById(string id)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(id)) return null;
            foreach (LoadoutTemplateRecord r in records)
                if (r.Id == id) return r;
            return null;
        }

        public static LoadoutTemplateRecord Start(AircraftDefinition definition, IEnumerable<string> mountKeys)
        {
            LoadoutTemplateRecord have = CustomFor(definition);
            string key = KeyOf(definition);
            if (have != null || key == null) return have;
            var record = new LoadoutTemplateRecord(NewId(), key, CustomName, mountKeys);
            records.Add(record);
            Save();
            return record;
        }

        public static void SetMounts(LoadoutTemplateRecord record, IReadOnlyList<string> keys)
        {
            EnsureLoaded();
            if (record == null || keys == null) return;
            bool changed = record.MountKeys.Count != keys.Count;
            for (int i = 0; i < keys.Count && !changed; i++) changed = record.KeyAt(i) != keys[i];
            if (!changed) return;
            record.MountKeys.Clear();
            record.MountKeys.AddRange(keys);
            Save();
        }

        private static string KeyOf(AircraftDefinition definition) =>
            definition != null && !string.IsNullOrEmpty(definition.jsonKey) ? definition.jsonKey : null;

        private static string NewId()
        {
            for (int attempt = 0; attempt < 64; attempt++)
            {
                string id = "t" + Guid.NewGuid().ToString("N").Substring(0, 8);
                if (ById(id) == null) return id;
            }
            return "t" + Guid.NewGuid().ToString("N");
        }
    }
}
