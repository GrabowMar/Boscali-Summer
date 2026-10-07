using System;
using BoscaliSummer.Core.Math;
using static BoscaliSummer.Core.Math.Scalar;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class Sa74Firestorm
    {
        public const int CandidateSites = 72, ActivePool = 24;
        public const float ActiveRange = 45000f;

        public static float Reach(float spanX, float spanY) => Sa74Burn.Reach(spanX, spanY);

        public static float Scale(float distance, float reach)
        {
            if (!IsFinite(distance) || !IsFinite(reach) || reach <= 0f) return 1f;
            float near = Math.Max(0f, 1f - 2f * distance / reach);
            return 1f + 1.6f * near * near;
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

        public static float Hash(uint value) => (Deterministic.Avalanche(value) & 0x00ffffffu) / 16777215f;
    }
}
