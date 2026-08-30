using System.Collections.Generic;

namespace BoscaliSummer.Core.Net
{
    internal sealed class SenderThrottle
    {
        private const float PruneInterval = 10f, StaleAfter = 30f;
        private readonly Dictionary<ulong, float> next;
        private readonly List<ulong> stale = new List<ulong>(16);
        private readonly int capacity;
        private float nextPrune;

        internal SenderThrottle(int capacity = 64) { this.capacity = capacity; next = new Dictionary<ulong, float>(16); }

        internal void Clear() => next.Clear();

        internal bool Allow(ulong id, float now, float interval, bool enforce = true)
        {
            if (next.TryGetValue(id, out float until) ? enforce && now < until : next.Count >= capacity) return false;
            next[id] = now + interval;
            return true;
        }

        internal void Prune(float now, System.Action<ulong> removed = null)
        {
            if (now < nextPrune) return;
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
            string.IsNullOrEmpty(value) ? "" : value.Length > max ? value.Substring(0, max) : value;
    }
}
