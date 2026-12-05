using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.UrbanCombat.Domain;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal static class StrikeSuppression
    {
        private sealed class Entry
        {
            public Building Nest;
            public float Value;
            public float LastHit;
        }

        private const int MaxEntries = 96;

        private static readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>(MaxEntries);
        private static readonly List<Building> scratchNests = new List<Building>(MaxEntries);
        private static readonly List<int> pruneKeys = new List<int>(MaxEntries);

        public static bool Any { get; private set; }

        public static void OnBlast(Vector3 localPos, float yield, Unit dealer)
        {
            if (yield <= 0f) return;
            float reach = SuppressionMath.ReachFromYield(yield);
            float strength = SuppressionMath.StrengthFromYield(yield);
            float reachSq = reach * reach;

            scratchNests.Clear();
            NestRegistry.CopyLiveNests(scratchNests, MaxEntries);
            float now = Time.timeSinceLevelLoad;
            FactionHQ dealerHq = dealer != null ? dealer.NetworkHQ : null;

            for (int i = 0; i < scratchNests.Count; i++)
            {
                Building nest = scratchNests[i];
                if (nest == null || nest.disabled) continue;
                if (dealerHq != null && nest.NetworkHQ == dealerHq) continue;
                float distSq = (nest.transform.position - localPos).sqrMagnitude;
                if (distSq >= reachSq) continue;
                float impulse = SuppressionMath.Impulse(Mathf.Sqrt(distSq), reach, strength);
                if (impulse <= 0f) continue;

                int id = nest.GetInstanceID();
                if (entries.TryGetValue(id, out Entry entry))
                {
                    entry.Value = SuppressionMath.Add(entry.Value, impulse);
                    entry.LastHit = now;
                }
                else if (entries.Count < MaxEntries)
                {
                    entries[id] = new Entry
                    {
                        Nest = nest,
                        Value = SuppressionMath.Add(0f, impulse),
                        LastHit = now
                    };
                }
            }
            scratchNests.Clear();
            Any = entries.Count > 0;
        }

        public static void Tick(float dt)
        {
            if (entries.Count == 0)
            {
                Any = false;
                return;
            }
            float now = Time.timeSinceLevelLoad;
            pruneKeys.Clear();
            foreach (KeyValuePair<int, Entry> pair in entries)
            {
                Entry entry = pair.Value;
                if (entry == null || entry.Nest == null || entry.Nest.disabled)
                {
                    pruneKeys.Add(pair.Key);
                    continue;
                }
                entry.Value = SuppressionMath.Decay(entry.Value, now - entry.LastHit, dt);
                if (entry.Value <= 0f) pruneKeys.Add(pair.Key);
            }
            for (int i = 0; i < pruneKeys.Count; i++)
                entries.Remove(pruneKeys[i]);
            pruneKeys.Clear();
            Any = entries.Count > 0;
        }

        public static float Get(Building nest)
        {
            if (nest == null || !entries.TryGetValue(nest.GetInstanceID(), out Entry entry)) return 0f;
            return entry.Value;
        }

        public static bool IsPinned(Unit unit)
        {
            if (!Any || unit == null || !(unit is Building building)) return false;
            return SuppressionMath.IsPinned(Get(building));
        }

        public static float AverageFor(Airbase airbase)
        {
            if (!Any || airbase == null || airbase.CurrentHQ == null) return 0f;
            float sum = 0f;
            int count = 0;
            FactionHQ owner = airbase.CurrentHQ;
            foreach (KeyValuePair<int, Entry> pair in entries)
            {
                Entry entry = pair.Value;
                if (entry == null || entry.Nest == null || entry.Nest.disabled) continue;
                if (entry.Nest.Networkairbase != airbase || entry.Nest.NetworkHQ != owner) continue;
                sum += entry.Value;
                count++;
            }
            if (count == 0) return 0f;
            int total = Mathf.Max(count, ZoneGarrisonManager.IntactNestsFor(airbase));
            return sum / total;
        }

        public static void Reset()
        {
            entries.Clear();
            scratchNests.Clear();
            pruneKeys.Clear();
            Any = false;
        }
    }
}
