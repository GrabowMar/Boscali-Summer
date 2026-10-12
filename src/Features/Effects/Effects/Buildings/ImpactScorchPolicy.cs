using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Effects.Buildings
{
    internal static class ImpactScorchPolicy
    {
        internal const float MinimumSize = 5f;

        internal const float MaximumSize = 22f;

        internal static float DecalSize(float blastYield)
        {
            float size = MinimumSize + Math.Max(0f, blastYield) * 0.85f;
            return Scalar.Clamp(size, MinimumSize, MaximumSize);
        }

        internal static int DecalCount(float blastYield) => blastYield >= 6f ? 3 : blastYield >= 0.75f ? 2 : 1;

        internal static float TangentJitter(uint seed) => UnitSigned(seed);

        internal static float BitangentJitter(uint seed) => UnitSigned(seed ^ 0x9e3779b9u);

        internal static float RollDegrees(uint seed) =>
            Deterministic.UnitFloat(seed ^ 0x85ebca6bu) * 360f;

        internal static float JitterOffset(float size, float unitSigned) => unitSigned * size * 0.25f;

        private static float UnitSigned(uint hash) => Deterministic.UnitFloat(hash) * 2f - 1f;
    }
}
