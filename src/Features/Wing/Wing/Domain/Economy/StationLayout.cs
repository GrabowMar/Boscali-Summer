using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal sealed class StationLayout
    {
        private readonly string[] names;
        private readonly bool[] withPrev;
        private readonly int[] pylons;
        private readonly int[][] precludes;

        public StationLayout(string[] names, bool[] withPrev, int[] pylons, int[][] precludes)
        {
            Sets = names?.Length ?? 0;
            this.names = names ?? Array.Empty<string>();
            this.withPrev = withPrev ?? new bool[Sets];
            this.pylons = pylons ?? new int[Sets];
            this.precludes = precludes ?? new int[Sets][];
        }

        public int Sets { get; }
        public int Stations => Sets;

        public bool MirrorsPrevious(int st) => st > 0 && st < withPrev.Length && withPrev[st];

        public int Partner(int st) => MirrorsPrevious(st) ? st - 1 : MirrorsPrevious(st + 1) ? st + 1 : -1;

        public int PylonsAt(int set) => set < pylons.Length ? Math.Max(0, pylons[set]) : 0;

        public string Name(int st)
        {
            string n = (Get(names, st) ?? "").Trim();
            return n.Length > 0 ? n : "STATION " + (st + 1);
        }

        public string KeyOf(IReadOnlyList<string> keys, int st) => keys != null && st < keys.Count ? keys[st] : null;

        public int Pick(List<string> keys, int st, string key, IReadOnlyList<string> known = null)
        {
            Normalize(keys);
            if (BlockedBy(known ?? keys, st) >= 0) return -1;
            keys[st] = key;
            if (string.IsNullOrEmpty(key)) return 0;
            int emptied = 0;
            for (int o = 0; o < Stations; o++)
            {
                if (o == st || string.IsNullOrEmpty(KeyOf(keys, o)) || !Precludes(o, st)) continue;
                Clear(keys, o);
                emptied++;
            }
            return emptied;
        }

        public void Clear(List<string> keys, int st)
        {
            Normalize(keys);
            keys[st] = null;
        }

        public int BlockedBy(IReadOnlyList<string> keys, int st)
        {
            int[] p = keys != null ? Get(precludes, st) : null;
            if (p == null) return -1;
            foreach (int j in p)
                if (j >= 0 && j < keys.Count && j < Sets && j != st && !string.IsNullOrEmpty(keys[j])) return j;
            return -1;
        }

        public void Normalize(List<string> keys)
        {
            while (keys.Count < Sets) keys.Add(null);
        }

        public int WillClear(bool[] fitted, bool[] cleared)
        {
            var live = (bool[])fitted.Clone();
            Array.Clear(cleared, 0, cleared.Length);
            int n = 0;
            bool changed;
            do
            {
                changed = false;
                for (int s = 0; s < Sets && s < live.Length; s++)
                {
                    if (!live[s]) continue;
                    int[] p = Get(precludes, s);
                    if (p == null) continue;
                    foreach (int j in p)
                    {
                        if (j < 0 || j >= live.Length || !live[j]) continue;
                        live[s] = false;
                        cleared[s] = true;
                        n++;
                        changed = true;
                        break;
                    }
                }
            }
            while (changed);
            return n;
        }

        private bool Precludes(int blocked, int by)
        {
            int[] p = Get(precludes, blocked);
            if (p == null) return false;
            foreach (int j in p)
                if (j == by && j >= 0 && j < Sets) return true;
            return false;
        }

        private static T Get<T>(T[] a, int i) => a != null && i < a.Length ? a[i] : default;
    }
}
