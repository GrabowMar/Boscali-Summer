using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using BepInEx.Bootstrap;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Maps.Domain;

namespace BoscaliSummer.Features.Maps.Runtime
{
    internal sealed class MapMissions
    {
        private readonly Group group;
        private readonly MissionGroup[] groups;

        internal MapMissions()
        {
            group = new Group();
            groups = new MissionGroup[] { group };
        }

        internal IReadOnlyList<MissionGroup> Groups() => MapCatalog.All.Count > 0 ? groups : Array.Empty<MissionGroup>();

        internal Mission Launch(string name)
        {
            if (!Find(name, out _, out _)) return null;
            MissionGroup.Init();
            if (MissionSaveLoad.TryLoad(new MissionKey(name, group), out Mission mission, out string error)) return mission;
            Plugin.Logger?.LogWarning("[Maps] Could not load the " + name + " mission: " + error);
            return null;
        }

        internal string Label(MissionKey key) =>
            ReferenceEquals(key.Group, group) && Find(key.Key, out MapEntry entry, out MapMode mode)
                ? (mode != null ? mode.name.ToUpperInvariant() : "FREE FLIGHT") + " / " + entry.Manifest.displayName : null;

        private static string Title(MapEntry entry, MapMode mode) => entry.Manifest.displayName + " - " + mode.name;

        private static bool Find(string name, out MapEntry entry, out MapMode mode)
        {
            entry = null;
            mode = null;
            foreach (MapEntry e in MapCatalog.All)
            {
                MapMode m = e.Modes.FirstOrDefault(x => string.Equals(Title(e, x), name, StringComparison.OrdinalIgnoreCase));
                if (m == null && !string.Equals(e.Manifest.displayName, name, StringComparison.OrdinalIgnoreCase)) continue;
                entry = e;
                mode = m;
                return true;
            }
            return false;
        }

        private sealed class Group : MissionGroup
        {
            internal Group() : base("Boscali Summer Maps") { }

            public override IEnumerable<MissionKey> GetMissions() =>
                MapCatalog.All.SelectMany(e => new[] { e.Manifest.displayName }.Concat(e.Modes.Select(m => Title(e, m)))).Select(name => new MissionKey(name, this));

            public override bool TryGetJson(MissionKey key, out string json)
            {
                json = null;
                if (!ReferenceEquals(key.Group, this) || !Find(key.Key, out MapEntry entry, out MapMode mode)) return false;
                try
                {
                    JObject root;
                    using (var reader = new JsonTextReader(new StringReader(MissionGroup.Default.ReadFirst() ?? "")) { DateParseHandling = DateParseHandling.None })
                        root = JObject.Load(reader);
                    if (!(root["MapKey"] is JObject map)) root["MapKey"] = map = new JObject();
                    map["Type"] = 1;
                    map["Path"] = entry.Manifest.prefabName;
                    if (root["missionSettings"] is JObject settings)
                        settings["description"] = string.IsNullOrEmpty(entry.Manifest.description)
                            ? entry.Manifest.displayName + ". An empty mission; build your own in the mission editor." : entry.Manifest.description;

                    MapManifest.MissionWeather weather = entry.Manifest.mission;
                    if (weather != null)
                    {
                        if (!(root["environment"] is JObject environment)) root["environment"] = environment = new JObject();
                        environment["weatherIntensity"] = Mathf.Clamp01(weather.conditions);
                        environment["cloudAltitude"] = weather.cloudBaseM;
                        environment["windSpeed"] = ((float?)environment["windSpeed"] ?? 0f) * weather.windScale;
                    }

                    if (entry.Manifest.stats != null && entry.Manifest.stats.landPercent >= 99.9f) root["ships"] = new JArray();
                    if (mode != null)
                    {
                        if (mode.mission != null) root.Merge(mode.mission, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
                        if (mode.bote != null && Chainloader.PluginInfos.ContainsKey("com.minec.bote"))
                            root.Merge(mode.bote, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Concat });
                    }
                    Own(root, entry.Manifest, mode);
                    Stand(root, entry.Manifest, mode?.sides);
                    if (mode != null && root["airbases"] is JArray bases)   // what the mode sims match: "<UniqueName>=<faction>", "off" when disabled
                        Plugin.Logger?.LogInfo("[Maps] " + key.Key + " airbases: " + string.Join(", ", bases.OfType<JObject>().Select(a =>
                            (string)a["UniqueName"] + "=" + ((bool?)a["Disabled"] == true ? "off" : (string)a["faction"]))));
                    json = root.ToString(Formatting.None);
                    return true;
                }
                catch (Exception error) when (error is JsonException || error is InvalidOperationException)
                {
                    Plugin.Logger?.LogWarning("[Maps] Could not make the " + key.Key + " mission: " + error.Message);
                    return false;
                }
            }

            /// <summary>Every strip of the map becomes an airbase. Free flight gives a strip the mission leaves out to its side;
            /// a mode lists the strips it plays on, so one it leaves out is closed (Disabled, no faction), never a live base.</summary>
            private static void Own(JObject root, MapManifest manifest, MapMode mode)
            {
                if (!(root["airbases"] is JArray airbases)) root["airbases"] = airbases = new JArray();
                for (int n = 0; n < manifest.strips.Length; n++)
                {
                    MapManifest.Strip strip = manifest.strips[n];
                    string name = manifest.displayName + " Strip " + (n + 1);
                    if (!(airbases.FirstOrDefault(a => a is JObject && (string)a["UniqueName"] == name) is JObject airbase))
                    {
                        string side = strip?.side == "red" ? "Primeva" : strip?.side == "blue" ? "Boscali" : "Neutral";
                        airbases.Add(airbase = mode != null
                            ? new JObject { ["UniqueName"] = name, ["faction"] = "None", ["Disabled"] = true, ["Capturable"] = false }
                            : new JObject { ["UniqueName"] = name, ["faction"] = side, ["Capturable"] = true });
                    }
                    if (strip == null) continue;
                    // Always from the manifest so the name and map icon follow the current bake.
                    airbase["DisplayName"] = string.IsNullOrEmpty(strip.name) ? name : strip.name;
                    airbase["Center"] = new JObject { ["x"] = strip.x, ["y"] = strip.y, ["z"] = strip.z };
                    airbase["SelectionPosition"] = new JObject { ["x"] = strip.x, ["y"] = strip.y, ["z"] = strip.z };
                }
            }

            private static void Stand(JObject root, MapManifest manifest, Dictionary<string, string> sides)
            {
                if (manifest.structures == null || manifest.structures.Length == 0) return;
                if (!(root["buildings"] is JArray buildings)) root["buildings"] = buildings = new JArray();
                if (!(root["scenery"] is JArray scenery)) root["scenery"] = scenery = new JArray();
                for (int n = 0; n < manifest.structures.Length; n++)
                {
                    MapManifest.Structure s = manifest.structures[n];
                    if (s == null || string.IsNullOrEmpty(s.type)) continue;
                    Quaternion turn = Quaternion.Euler(0f, s.yaw, 0f);
                    Vector3 position = StructurePosition(manifest, s);

                    string owner = sides != null && s.airbase < 0 && sides.TryGetValue("loose", out string free) ? free :
                        sides != null && sides.TryGetValue(s.side ?? "", out string named) ? named : s.side == "red" ? "Primeva" : s.side == "blue" ? "Boscali" : "";
                    var unit = new JObject
                    {
                        ["type"] = s.type,
                        ["faction"] = !string.IsNullOrEmpty(owner) ? owner : s.scenery ? "" : "Neutral",
                        ["UniqueName"] = "bs_" + s.type + "_" + n,
                        ["globalPosition"] = new JObject { ["x"] = position.x, ["y"] = position.y, ["z"] = position.z },
                        ["rotation"] = new JObject { ["x"] = turn.x, ["y"] = turn.y, ["z"] = turn.z, ["w"] = turn.w },
                        ["CaptureStrength"] = new JObject { ["IsOverride"] = false, ["Value"] = 0f },
                        ["CaptureDefense"] = new JObject { ["IsOverride"] = false, ["Value"] = 25f },
                    };
                    if (s.scenery)
                    {
                        unit["indestructible"] = false;
                        scenery.Add(unit);
                        continue;
                    }
                    unit["capturable"] = false;
                    string field = s.airbase >= 0 && s.airbase < manifest.strips.Length ? manifest.displayName + " Strip " + (s.airbase + 1) : "";
                    unit["Airbase"] = field;

                    JToken strip = field == "" ? null : (root["airbases"] as JArray)?.FirstOrDefault(a => (string)a["UniqueName"] == field);
                    if (strip != null) unit["faction"] = (string)strip["faction"] == "None" || string.IsNullOrEmpty((string)strip["faction"]) ? "Neutral" : (string)strip["faction"];
                    unit["factoryOptions"] = new JObject { ["productionType"] = "", ["productionTime"] = 900f };
                    buildings.Add(unit);
                }
            }

            private static Vector3 StructurePosition(MapManifest manifest, MapManifest.Structure structure)
            {
                var position = new Vector3(structure.x, structure.y, structure.z);
                if (structure.type != "VehicleDepot1" || structure.airbase < 0 || structure.airbase >= manifest.strips.Length)
                    return position;

                MapManifest.Strip strip = manifest.strips[structure.airbase];
                if (strip == null || strip.padWidth < 400f) return position;
                var center = new Vector3(strip.x, strip.y, strip.z);
                Vector3 right = Quaternion.Euler(0f, strip.heading, 0f) * Vector3.right;
                float across = Vector3.Dot(position - center, right);
                if (across <= 0f || across >= 180f) return position;
                return position + right * (180f - across);
            }

            public override UniTask<Sprite> GetPreview(string key, CancellationToken token = default) =>
                UniTask.FromResult(Find(key, out MapEntry entry, out _) ? entry.Details.MapImage : null);
        }
    }
}
