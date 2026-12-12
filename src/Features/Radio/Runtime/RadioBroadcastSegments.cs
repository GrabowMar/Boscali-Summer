using System;
using System.Collections.Generic;
using System.IO;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Radio.Domain;

namespace BoscaliSummer.Features.Radio.Runtime;

internal static class RadioBroadcastSegments
{
    private const string Prefix = "BoscaliSummer.RadioAssets.Broadcast.";
    private const string AftermathPrefix = "BoscaliSummer.RadioAssets.Aftermath.";
    private const int MaxClipBytes = 4 * 1024 * 1024, MaxAftermathBytes = 12 * 1024 * 1024;

    private sealed class Segment
    {
        public string File;
        public string Title;
    }

    private static Dictionary<string, Dictionary<string, List<Segment>>> sets;
    private static readonly Dictionary<string, string> unpacked = new Dictionary<string, string>(StringComparer.Ordinal);

    public static List<RadioStationTrack> Break(string stationId, string playerFaction, int breakIndex) =>
        Build(stationId, playerFaction, BreakPlan.Kinds(breakIndex));

    public static RadioStationTrack Song(string stationId, string playerFaction, int pick)
    {
        List<RadioStationTrack> one = Build(stationId, playerFaction, new[] { ("song", pick) });
        return one.Count > 0 ? one[0] : null;
    }

    private static List<RadioStationTrack> Build(string stationId, string playerFaction, IEnumerable<(string Kind, int Pick)> plan)
    {
        var result = new List<RadioStationTrack>(3);
        string set = SetFor(stationId, playerFaction);
        if (set == null || !Load().TryGetValue(set, out Dictionary<string, List<Segment>> kinds)) return result;

        foreach ((string kind, int pick) in plan)
        {
            if (!kinds.TryGetValue(kind, out List<Segment> pool) || pool.Count == 0) continue;
            Segment segment = pool[Math.Max(0, pick) % pool.Count];
            string path = Unpack(segment.File);
            if (path != null)
                result.Add(RadioStationTrack.Local(new RadioTrack(segment.Title, path, ".mp3")));
        }
        return result;
    }

    internal static string SetFor(string stationId, string playerFaction)
    {
        switch (stationId)
        {
            case BuiltInStationRules.AgrapolId: return "br";
            case BuiltInStationRules.MarisId: return "ps";
            case BuiltInStationRules.BaseId: return "bb-pmc";
            default: return null;
        }
    }

    private static Dictionary<string, Dictionary<string, List<Segment>>> Load()
    {
        if (sets != null) return sets;
        sets = new Dictionary<string, Dictionary<string, List<Segment>>>(StringComparer.Ordinal);
        string text = AssetStore.Text(Prefix + "broadcast.tsv", 256 * 1024);
        if (string.IsNullOrEmpty(text)) return sets;

        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            string[] cells = line.Split('\t');
            if (cells.Length < 3) continue;

            string[] parts = Path.GetFileNameWithoutExtension(cells[0]).Split('-');
            int kindAt = Array.FindLastIndex(parts, BreakPlan.IsKind);
            if (kindAt <= 0) continue;
            string set = string.Join("-", parts, 0, kindAt);
            if (!sets.TryGetValue(set, out Dictionary<string, List<Segment>> kinds))
                sets[set] = kinds = new Dictionary<string, List<Segment>>(StringComparer.Ordinal);
            if (!kinds.TryGetValue(parts[kindAt], out List<Segment> pool))
                kinds[parts[kindAt]] = pool = new List<Segment>();
            pool.Add(new Segment { File = cells[0], Title = cells[2] });
        }
        return sets;
    }

    internal static string AftermathTrack() => Unpack("footsteps-in-the-ash.mp3", AftermathPrefix, MaxAftermathBytes);

    private static string Unpack(string file, string prefix = Prefix, int maxBytes = MaxClipBytes)
    {
        if (unpacked.TryGetValue(file, out string known) && File.Exists(known)) return known;
        try
        {
            string folder = Path.Combine(BepInEx.Paths.CachePath, "BoscaliSummer", "Radio");
            string cached = Path.Combine(folder, file);
            byte[] bytes = AssetStore.Bytes(prefix + file, maxBytes);
            if (bytes == null) return null;
            if (File.Exists(cached) && new FileInfo(cached).Length == bytes.Length) { unpacked[file] = cached; return cached; }
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(cached, bytes);
            unpacked[file] = cached;
            return cached;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
