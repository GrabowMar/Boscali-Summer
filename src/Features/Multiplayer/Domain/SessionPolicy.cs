using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Multiplayer.Domain;

internal sealed class HostValueLedger
{
    private readonly Dictionary<string, string> originals = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Keys the host has set during this session.</summary>
    public int Count => originals.Count;

    public bool Apply(string key, string hostValue, Func<string, string> read, Action<string, string> write)
    {
        if (string.IsNullOrEmpty(key) || hostValue == null) return false;
        string current = read(key);
        if (current == null) return false;
        if (!originals.ContainsKey(key)) originals[key] = current;
        if (string.Equals(current, hostValue, StringComparison.Ordinal)) return false;
        write(key, hostValue);
        return true;
    }

    public void Restore(Action<string, string> write)
    {
        foreach (KeyValuePair<string, string> pair in originals) write(pair.Key, pair.Value);
        originals.Clear();
    }
}

/// <summary>
/// Splits the host's settings into message-sized batches, for a player who joins and for changes made during the session,
/// and leaves out any key or value too long to send.
/// </summary>
internal static class HostValueChunks
{
    public const int MaximumEntries = 24;
    public const int MaximumKeyLength = 96;
    public const int MaximumValueLength = 256;

    public static List<KeyValuePair<string[], string[]>> Split(IReadOnlyList<KeyValuePair<string, string>> entries)
    {
        var chunks = new List<KeyValuePair<string[], string[]>>();
        var keys = new List<string>(MaximumEntries);
        var values = new List<string>(MaximumEntries);
        for (int i = 0; i < entries.Count; i++)
        {
            string key = entries[i].Key, value = entries[i].Value;
            if (!Fits(key, value)) continue;
            keys.Add(key);
            values.Add(value);
            if (keys.Count < MaximumEntries) continue;
            chunks.Add(new KeyValuePair<string[], string[]>(keys.ToArray(), values.ToArray()));
            keys.Clear();
            values.Clear();
        }
        if (keys.Count > 0 || chunks.Count == 0)
            chunks.Add(new KeyValuePair<string[], string[]>(keys.ToArray(), values.ToArray()));
        return chunks;
    }

    public static bool Fits(string key, string value) =>
        !string.IsNullOrEmpty(key) && key.Length <= MaximumKeyLength &&
        value != null && value.Length <= MaximumValueLength;
}

internal static class SpawnPriorityPolicy
{
    internal static bool CanEvict(bool playerRequested, bool aiOccupied,
        bool wingMember, bool closeToSpawn) =>
        playerRequested && aiOccupied && !wingMember && closeToSpawn;
}
