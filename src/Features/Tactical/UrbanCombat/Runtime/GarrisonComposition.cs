using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal static class GarrisonComposition
    {
        public const int HeavyTier = 3;
        public const int HeavySlot = 0;
        public const int HeavyDefinition = 2;
        public const int EncampmentTypes = 3;
        public const float EncampmentCellMeters = 16f;

        public static int ZoneSeed(string zone) => (int)(Deterministic.HashString(zone) % 3);

        public static int DefinitionIndex(int slot, int seed, int tier, int count)
        {
            if (count <= 0) return 0;
            if (tier >= HeavyTier && slot == HeavySlot && count > HeavyDefinition) return HeavyDefinition;
            int rotated = (slot + seed) % count;
            if (rotated < 0) rotated += count;
            return rotated;
        }

        public static int EncampmentTypeIndex(float x, float z)
        {
            int cx = (int)Math.Floor(x / EncampmentCellMeters);
            int cz = (int)Math.Floor(z / EncampmentCellMeters);
            return (int)(Deterministic.Hash(cx, cz, 11) % (uint)EncampmentTypes);
        }
    }
}
