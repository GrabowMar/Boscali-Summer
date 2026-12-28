using System;
using System.Collections.Generic;
using System.IO;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Radio.Domain;

namespace BoscaliSummer.Features.Radio.Runtime;

/// <summary>
/// Songs, adverts and news that ship with the three broadcast stations: reads their list from the asset pack and unpacks a
/// clip to the cache folder only when it is due.
/// </summary>
internal static class RadioBroadcastSegments
{
    private const string Prefix = "BoscaliSummer.RadioAssets.Broadcast.";
    private const string AftermathPrefix = "BoscaliSummer.RadioAssets.Aftermath.";
    private const int MaxClipBytes = 16 * 1024 * 1024, MaxAftermathBytes = 12 * 1024 * 1024;

    private static Dictionary<string, Dictionary<string, List<RadioStationTrack>>> sets;
    private static readonly Dictionary<string, string> unpacked = new Dictionary<string, string>(StringComparer.Ordinal);

    // Keep only manifest entries in the rotation. Extract the selected MP3 on demand.
    public static RadioStationTrack[] Songs(string stationId)
    {
        var kinds = Programming(stationId);
        return kinds != null && kinds.TryGetValue("song", out var songs)
            ? songs.ToArray() : Array.Empty<RadioStationTrack>();
    }

    public static IEnumerable<RadioStationTrack> Break(string stationId, int breakIndex)
    {
        var kinds = Programming(stationId);
        if (kinds == null) yield break;
        foreach ((string kind, int pick) in BreakPlan.Kinds(breakIndex))
            if (kinds.TryGetValue(kind, out var pool) && pool.Count > 0)
                yield return pool[pick % pool.Count];
    }

    private static Dictionary<string, List<RadioStationTrack>> Programming(string stationId)
    {
        string set = stationId switch
        {
            BuiltInStationRules.AgrapolId => "br",
            BuiltInStationRules.MarisId => "ps",
            BuiltInStationRules.BaseId => "bb-pmc",
            _ => null
        };
        return set != null && Load().TryGetValue(set, out var kinds) ? kinds : null;
    }

    private static Dictionary<string, Dictionary<string, List<RadioStationTrack>>> Load()
    {
        if (sets != null) return sets;
        sets = new Dictionary<string, Dictionary<string, List<RadioStationTrack>>>(StringComparer.Ordinal);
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
            if (!sets.TryGetValue(set, out Dictionary<string, List<RadioStationTrack>> kinds))
                sets[set] = kinds = new Dictionary<string, List<RadioStationTrack>>(StringComparer.Ordinal);
            if (!kinds.TryGetValue(parts[kindAt], out List<RadioStationTrack> pool))
                kinds[parts[kindAt]] = pool = new List<RadioStationTrack>();
            pool.Add(RadioStationTrack.Broadcast(cells[2], cells[0]));
        }
        return sets;
    }

    internal static string AftermathTrack() =>
        Unpack("footsteps-in-the-ash.ogg", AftermathPrefix, MaxAftermathBytes)
        ?? Unpack("footsteps-in-the-ash.mp3", AftermathPrefix, MaxAftermathBytes);

    internal static string Unpack(string file, string prefix = Prefix, int maxBytes = MaxClipBytes)
    {
        if (unpacked.TryGetValue(file, out string known) && File.Exists(known)) return known;
        try
        {
            string folder = Path.Combine(BepInEx.Paths.CachePath, "BoscaliSummer", "Radio");
            string cached = Path.Combine(folder, file);
            byte[] bytes = AssetStore.Bytes(prefix + file, maxBytes);
            if (bytes == null) return null;
            if (File.Exists(cached) && new FileInfo(cached).Length == bytes.Length &&
                bytes.AsSpan().SequenceEqual(File.ReadAllBytes(cached))) return unpacked[file] = cached;
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(cached, bytes);
            unpacked[file] = cached;
            return cached;
        }
        catch (IOException ex) { ModLog.WarnOnce("RadioBroadcastSegments.Unpack", ex); return null; }
        catch (UnauthorizedAccessException ex) { ModLog.WarnOnce("RadioBroadcastSegments.Unpack", ex); return null; }
    }
}
