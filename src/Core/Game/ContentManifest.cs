using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Core.Game;

// The content bundle's patch_manifest.json, reduced to what this mod's pack uses. No Unity types: tests parse it directly.
internal sealed class ContentManifest
{
    internal readonly struct AssetRef
    {
        public readonly string Locator, Name, Type;
        public AssetRef(string locator, string name, string type) { Locator = locator; Name = name; Type = type; }
    }

    internal readonly struct Target
    {
        public readonly AssetRef Asset;
        public readonly string HierarchyPath, ComponentType, MemberPath;
        public readonly int ComponentIndex;
        public Target(AssetRef asset, string hierarchyPath, string componentType, int componentIndex, string memberPath)
        {
            Asset = asset; HierarchyPath = hierarchyPath; ComponentType = componentType;
            ComponentIndex = componentIndex; MemberPath = memberPath;
        }
    }

    internal sealed class Fixup
    {
        public AssetRef Game;
        public readonly List<Target> Targets = new List<Target>();
    }

    internal sealed class Hardpoint
    {
        public string Weapon;
        public readonly List<KeyValuePair<string, int[]>> Aircraft = new List<KeyValuePair<string, int[]>>();
    }

    // One step of a member path: a member name, or (Name == null) a list index.
    internal readonly struct Segment
    {
        public readonly string Name;
        public readonly int Index;
        public Segment(string name, int index) { Name = name; Index = index; }
    }

    public readonly List<Fixup> Fixups = new List<Fixup>();
    public readonly List<AssetRef> Entries = new List<AssetRef>();
    public readonly List<Hardpoint> Hardpoints = new List<Hardpoint>();
    public readonly List<string> UnknownOps = new List<string>();

    public static ContentManifest Parse(string json)
    {
        // The TextAsset carries a UTF-8 BOM.
        if (!JsonHelp.TryParseObject(json?.TrimStart((char)0xFEFF), out JObject root)) return null;
        var manifest = new ContentManifest();
        foreach (JToken patch in Items(root["Patches"]))
        {
            if (!(patch["GameAsset"] is JObject game) || !TryAsset(game["asset"], out AssetRef gameAsset)) continue;
            var fixup = new Fixup { Game = gameAsset };
            foreach (JToken location in Items(patch["PatchLocations"]))
                if (TryAsset(location["asset"], out AssetRef asset))
                    fixup.Targets.Add(new Target(asset, Text(location["hierarchyPath"]), Text(location["componentType"]),
                        (int?)location["componentIndex"] ?? 0, Text(location["memberPath"])));
            if (fixup.Targets.Count > 0) manifest.Fixups.Add(fixup);
        }
        foreach (JToken op in Items(root["Ops"]))
        {
            string id = Text(op["opId"]);
            if (!JsonHelp.TryParseObject(Text(op["payloadJson"]), out JObject payload)) { manifest.UnknownOps.Add(id); continue; }
            if (id == "OpAddToEncyclopedia")
            {
                foreach (JToken entry in Items(payload["entries"]))
                    if (TryAsset(entry, out AssetRef asset)) manifest.Entries.Add(asset);
            }
            else if (id == "OpAddWeaponToHardpoint")
            {
                var hardpoint = new Hardpoint { Weapon = Text(payload["weaponJsonKey"]) };
                foreach (JToken aircraft in Items(payload["aircraft"]))
                {
                    var indices = new List<int>();
                    foreach (JToken index in Items(aircraft["hardpointIndices"])) indices.Add((int)index);
                    string key = Text(aircraft["aircraftJsonKey"]);
                    if (key.Length > 0 && indices.Count > 0)
                        hardpoint.Aircraft.Add(new KeyValuePair<string, int[]>(key, indices.ToArray()));
                }
                if (hardpoint.Weapon.Length > 0) manifest.Hardpoints.Add(hardpoint);
            }
            else manifest.UnknownOps.Add(id);
        }
        return manifest;
    }

    // "motors[0].destructEffects[1]" -> motors, [0], destructEffects, [1]. False on an empty path or a bad index.
    public static bool TryParsePath(string path, out List<Segment> segments)
    {
        segments = new List<Segment>();
        if (string.IsNullOrEmpty(path)) return false;
        int start = 0;
        for (int i = 0; i <= path.Length; i++)
        {
            char c = i < path.Length ? path[i] : '.';
            if (c != '.' && c != '[') continue;
            if (i > start) segments.Add(new Segment(path.Substring(start, i - start), -1));
            if (c == '[')
            {
                int close = path.IndexOf(']', i);
                if (close < 0 || !int.TryParse(path.Substring(i + 1, close - i - 1), out int index) || index < 0) return false;
                segments.Add(new Segment(null, index));
                i = close;
            }
            start = i + 1;
        }
        return segments.Count > 0;
    }

    // Encyclopedia append order. It is wire protocol (IndexLookup position), so it must never depend on load order.
    public static int Order(string keyA, string typeA, string keyB, string typeB)
    {
        int byKey = string.CompareOrdinal(keyA, keyB);
        return byKey != 0 ? byKey : string.CompareOrdinal(typeA, typeB);
    }

    private static bool TryAsset(JToken token, out AssetRef asset)
    {
        asset = new AssetRef(Text(token?["locator"]), Text(token?["name"]), Text(token?["type"]));
        return asset.Type.Length > 0 && (asset.Locator.Length > 0 || asset.Name.Length > 0);
    }

    private static IEnumerable<JToken> Items(JToken token) => token as JArray ?? (IEnumerable<JToken>)Array.Empty<JToken>();

    private static string Text(JToken token) =>
        token != null && token.Type == JTokenType.String ? (string)token : string.Empty;
}
