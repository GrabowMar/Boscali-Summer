using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal readonly struct ObjectiveCount
    {
        public readonly int held, contested, n;

        public ObjectiveCount(int held, int contested, int n)
        {
            this.held = held;
            this.contested = contested;
            this.n = n;
        }
    }

    internal sealed partial class SupportManager
    {
        private const float CensusSeconds = 2f;
        private readonly Dictionary<FactionHQ, (float at, ObjectiveCount count)> census =
            new Dictionary<FactionHQ, (float, ObjectiveCount)>();

        internal ObjectiveCount Census(FactionHQ hq)
        {
            if (hq == null) return default;
            float t = Time.unscaledTime;
            if (census.TryGetValue(hq, out var cached) && t - cached.at < CensusSeconds) return cached.count;

            int held = 0, contested = 0, n = 0;
            if (FactionRegistry.airbaseLookup != null)
            {
                foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                {
                    if (airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed()) continue;
                    n++;
                    if (airbase.CurrentHQ == hq) held++;
                    else if (airbase.capture != null && airbase.capture.capturingHQ == hq) contested++;
                }
            }
            var count = new ObjectiveCount(held, contested, n);
            census[hq] = (t, count);
            return count;
        }
    }
}
