using System;
using BoscaliSummer.Core.Math;
using static BoscaliSummer.Core.Math.Scalar;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class Sa74Firestorm
    {
        public const int CandidateSites = 120, ActivePool = 32;
        public const float ActiveRange = 70000f;

        public static float Reach(float spanX, float spanY) => Sa74Burn.Reach(spanX, spanY);

        public static float Scale(float distance, float reach)
        {
            if (!IsFinite(distance) || !IsFinite(reach) || reach <= 0f) return 1f;
            float near = Math.Max(0f, 1f - 2f * distance / reach);
            return 1f + 2.4f * near;
        }

        public static float IgnitionDelay(uint seed, float distance, float reach)
        {
            if (!IsFinite(distance) || !IsFinite(reach) || reach <= 0f) return 2f;
            float share = Math.Max(0f, Math.Min(1f, distance / reach));
            return 2f + share * 28f + Hash(seed) * 10f;
        }

        public static float Growth(float age, float start) =>
            IsFinite(age) && IsFinite(start) ? SmoothStep(0f, 45f, age - start) : 0f;

        public static float Settle(float age) => IsFinite(age) ? SmoothStep(1200f, 3000f, age) : 0f;

        // Ground embers: hot through the firestorm minutes, a dull residue after ~30 min, fully out by an hour.
        public static float EmberGlow(float age)
        {
            if (!IsFinite(age) || age <= 0f) return 0f;
            float residue = .08f * (1f - SmoothStep(1800f, 3600f, age));
            return SmoothStep(0f, 20f, age) * (residue + (1f - residue) * (1f - SmoothStep(480f, 1800f, age)));
        }

        // Vanilla flame columns only burn through the firestorm proper.
        public static float FlameFade(float age) => IsFinite(age) ? 1f - SmoothStep(300f, 900f, age) : 0f;

        public static float Hash(uint value) => (Deterministic.Avalanche(value) & 0x00ffffffu) / 16777215f;
    }
}
