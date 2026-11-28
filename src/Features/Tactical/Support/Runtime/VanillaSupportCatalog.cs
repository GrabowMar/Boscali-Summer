using System;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed class VanillaSupportCatalog
    {
        public MissileDefinition Artillery(string key) => Resolve(key, BallisticShell.Is, HeavyWords, 200f);

        public MissileDefinition Cruise(string key) => Resolve(key, IsCruiseSeeker, CruiseWords, 10000f);

        private static readonly string[] HeavyWords = { "heavy", "penetrator" };
        private static readonly string[] CruiseWords = { "cruise" };

        private static MissileDefinition Resolve(string key, Func<MissileDefinition, bool> flies, string[] prefer, float maxYield)
        {
            if (Encyclopedia.i == null || Encyclopedia.i.missiles == null)
                return null;
            string wanted = string.IsNullOrEmpty(key) ? null : key.Trim();
            MissileDefinition fallback = null;
            MissileDefinition preferred = null;

            for (int i = 0; i < Encyclopedia.i.missiles.Count; i++)
            {
                MissileDefinition definition = Encyclopedia.i.missiles[i];
                if (definition == null || definition.unitPrefab == null) continue;

                bool keyed = wanted != null && string.Equals(definition.jsonKey, wanted, StringComparison.Ordinal);
                if (!flies(definition))
                {
                    if (keyed) return null;
                    continue;
                }

                Missile missile = definition.unitPrefab.GetComponent<Missile>();
                float yield = missile != null ? missile.GetYield() : 0f;

                if (yield > maxYield)
                {
                    if (keyed) return null;
                    continue;
                }

                if (keyed) return definition;
                string name = definition.jsonKey ?? string.Empty;

                if (name.StartsWith("VG_", StringComparison.Ordinal)) continue;
                if (fallback == null) fallback = definition;

                foreach (string word in prefer)
                    if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) preferred = definition;
            }

            if (wanted != null) return null;
            return preferred != null ? preferred : fallback;
        }

        internal static bool IsCruiseSeeker(MissileDefinition definition)
        {
            if (definition == null || definition.unitPrefab == null) return false;
            return definition.unitPrefab.GetComponentInChildren<OpticalSeekerCruiseMissile>(true) != null;
        }
    }
}
