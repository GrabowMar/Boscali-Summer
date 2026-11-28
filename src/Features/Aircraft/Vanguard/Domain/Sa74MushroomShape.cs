using System;
using static BoscaliSummer.Core.Math.Scalar;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class Sa74MushroomShape
    {
        public const float GrowthTau = 110f;

        public const float StemSettleStart = 18f, StemSettleEnd = 95f;

        public const float FireballMorphStart = 18f, FireballMorphEnd = 60f;

        public const float FastPoseSeconds = 30f, ThrottledPoseInterval = .05f;

        public static float Growth(float age) => 1f - (float)Math.Exp(-Math.Max(0f, age) / GrowthTau);
        public static float StemFactor(float age) => .50f + .50f * SmoothStep(StemSettleStart, StemSettleEnd, age);

        public static float TorusMorph(float age) => SmoothStep(FireballMorphStart, FireballMorphEnd, age);
        public static float PoseInterval(float age) => age < FastPoseSeconds ? 0f : ThrottledPoseInterval;
    }
}
