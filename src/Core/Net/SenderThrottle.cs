using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Net;

/// <summary>Per-player rate limit for incoming requests: refuses a sender who asks again too soon, or a new sender while the table is full.</summary>
internal sealed class SenderThrottle
{
    private const float PruneInterval = 10f, StaleAfter = 30f;
    private readonly Dictionary<ulong, float> next;
    private readonly List<ulong> stale = new List<ulong>(16);
    private readonly int capacity;
    private float nextPrune;

    internal SenderThrottle(int capacity = 64)
    {
        this.capacity = capacity;
        next = new Dictionary<ulong, float>(16);
    }

    internal int Count => next.Count;

    internal void Clear()
    {
        next.Clear();
        nextPrune = 0f;
    }

    internal bool Remove(ulong id) => next.Remove(id);

    internal int RemovePrefix(ulong prefix, int shift)
    {
        if (next.Count == 0) return 0;
        stale.Clear();
        foreach (KeyValuePair<ulong, float> pair in next)
            if ((pair.Key >> shift) == prefix) stale.Add(pair.Key);
        for (int i = 0; i < stale.Count; i++) next.Remove(stale[i]);
        return stale.Count;
    }

    internal int RemoveWhere(Func<ulong, bool> predicate)
    {
        if (predicate == null || next.Count == 0) return 0;
        stale.Clear();
        foreach (KeyValuePair<ulong, float> pair in next)
            if (predicate(pair.Key)) stale.Add(pair.Key);
        for (int i = 0; i < stale.Count; i++) next.Remove(stale[i]);
        return stale.Count;
    }

    internal bool Allow(ulong id, float now, float interval, bool enforce = true)
    {
        if (float.IsNaN(now) || float.IsInfinity(now)) return false;
        if (next.TryGetValue(id, out float until) ? enforce && now < until : next.Count >= capacity) return false;
        next[id] = now + interval;
        return true;
    }

    internal void Prune(float now, Action<ulong> removed = null)
    {
        if (now < nextPrune || next.Count == 0) return;
        nextPrune = now + PruneInterval;
        stale.Clear();
        foreach (KeyValuePair<ulong, float> pair in next)
            if (now - pair.Value > StaleAfter) stale.Add(pair.Key);
        for (int i = 0; i < stale.Count; i++)
        {
            next.Remove(stale[i]);
            removed?.Invoke(stale[i]);
        }
    }
}

internal static class NetText
{
    internal static string Clip(string value, int max) =>
        max <= 0 || string.IsNullOrEmpty(value) ? "" : value.Length > max ? value.Substring(0, max) : value;
}
