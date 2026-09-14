using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Events.Domain
{
    internal static class EventSelector
    {
        public const int RecentWindow = 3;

        private const int Attempts = 8;

        public static int SelectIndex(uint seed, int count, IReadOnlyList<int> recent)
        {
            if (count <= 1) return 0;
            int fallback = Draw(seed, 0, count);
            for (int attempt = 1; attempt <= Attempts; attempt++)
            {
                int index = Draw(seed, attempt, count);
                if (!Contains(recent, index)) return index;
            }
            return fallback;
        }

        public static int RollDuration(uint seed, int minSeconds, int maxSeconds)
        {
            if (maxSeconds <= minSeconds) return Math.Max(0, minSeconds);
            int span = maxSeconds - minSeconds + 1;
            float unit = Deterministic.UnitFloat(Deterministic.Hash(unchecked((int)seed), 0x4455, 0x5555));
            return minSeconds + Math.Min(span - 1, (int)(unit * span));
        }

        public static float EffectiveSupportMultiplier(float catalogMultiplier, float strength)
        {
            float scale = strength < 0f ? 0f : strength;
            return 1f + (catalogMultiplier - 1f) * scale;
        }

        public static string EffectSummary(float effectiveMultiplier)
        {
            int percent = (int)Math.Round((effectiveMultiplier - 1f) * 100f);
            return percent == 0 ? "NO EFFECT"
                : (percent > 0 ? "+" : "") + percent + "% SUPPORT COST";
        }

        private static int Draw(uint seed, int attempt, int count) =>
            (int)(Deterministic.Hash(unchecked((int)seed), attempt * 7919 + 0x4556, 0x4556) % (uint)count);

        private static bool Contains(IReadOnlyList<int> recent, int index)
        {
            if (recent == null) return false;
            for (int i = 0; i < recent.Count; i++)
                if (recent[i] == index) return true;
            return false;
        }
    }
}
