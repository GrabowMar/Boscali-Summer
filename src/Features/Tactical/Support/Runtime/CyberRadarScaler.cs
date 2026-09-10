using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed class CyberRadarScaler
    {
        private sealed class Entry { public Radar Radar; public float Baseline, Factor; public bool Touched; }

        private readonly Dictionary<int, Entry> applied = new Dictionary<int, Entry>(32);
        private readonly List<int> drop = new List<int>(8);

        public bool Active => applied.Count > 0;

        public void Begin()
        {
            foreach (var pair in applied) pair.Value.Touched = false;
        }

        public void Apply(Radar radar, float factor)
        {
            if (radar == null) return;
            int id = radar.GetInstanceID();
            if (factor >= 0.999f)
            {
                if (applied.TryGetValue(id, out Entry back)) { Restore(back); applied.Remove(id); }
                return;
            }
            if (!applied.TryGetValue(id, out Entry entry))
            {
                if (applied.Count >= 256) return;
                entry = new Entry { Radar = radar, Baseline = radar.RadarParameters.maxRange, Factor = 1f };
                applied.Add(id, entry);
            }
            entry.Touched = true;
            if (Mathf.Abs(entry.Factor - factor) < 0.001f) return;
            RadarParams p = radar.RadarParameters;
            p.maxRange = entry.Baseline * factor;
            radar.RadarParameters = p;
            entry.Factor = factor;
        }

        public void End()
        {
            drop.Clear();
            foreach (var pair in applied)
                if (!pair.Value.Touched || pair.Value.Radar == null) drop.Add(pair.Key);
            for (int i = 0; i < drop.Count; i++)
            {
                Entry e = applied[drop[i]];
                Restore(e);
                applied.Remove(drop[i]);
            }
            drop.Clear();
        }

        public void RestoreAll()
        {
            foreach (var pair in applied) Restore(pair.Value);
            applied.Clear();
        }

        private static void Restore(Entry e)
        {
            if (e.Radar == null) return;
            RadarParams p = e.Radar.RadarParameters;
            p.maxRange = e.Baseline;
            e.Radar.RadarParameters = p;
        }
    }
}
