using System.Collections.Generic;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum LanceClaim : byte { Matched, Duplicate, Unmatched }

    internal sealed class LancePending
    {
        private sealed class Entry
        {
            public float Power, At, UsedAt;
            public bool Used;
        }

        public const int Capacity = 8;

        public const float DuplicateWindow = 0.5f;

        public const float StaleSeconds = 1.5f;

        private readonly List<Entry> entries = new List<Entry>(Capacity);

        public void Add(float power, float now)
        {
            entries.Add(new Entry { Power = power, At = now });
            if (entries.Count > Capacity) entries.RemoveAt(0);
        }

        public LanceClaim Claim(float now, out float power)
        {
            Entry open = null, recent = null;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                Entry entry = entries[i];
                if (now - entry.At > LanceCapacitor.PendingTtl) break;
                if (!entry.Used) open ??= entry;
                else if (recent == null && now - entry.UsedAt < DuplicateWindow) recent = entry;
            }
            power = LanceCapacitor.UnmatchedPower;
            bool stale = open != null && recent != null && open.At < recent.At - 0.01f && now - open.At >= StaleSeconds;
            if (open != null && !stale)
            {
                open.Used = true;
                open.UsedAt = now;
                power = open.Power;
                return LanceClaim.Matched;
            }
            return recent != null ? LanceClaim.Duplicate : LanceClaim.Unmatched;
        }
    }
}
