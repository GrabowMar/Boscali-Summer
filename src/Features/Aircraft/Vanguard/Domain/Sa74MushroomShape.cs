using System;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class Sa74MushroomShape
    {
        public const float GrowthTau = 110f;

        public const float StemSettleStart = 18f, StemSettleEnd = 95f;

        public const float FireballMorphStart = 18f, FireballMorphEnd = 60f;

        public const float SkirtShear = .30f;

        public const float FastPoseSeconds = 30f, ThrottledPoseInterval = .05f;

        private static readonly float[] CalmDispersal = Normalized(14000f, 5000f);

        public static float Growth(float age) => 1f - (float)Math.Exp(-Math.Max(0f, age) / GrowthTau);
        public static float StemFactor(float age) => .50f + .50f * Smooth(StemSettleStart, StemSettleEnd, age);

        public static float CapDrift(float age, float windSpeed) => Math.Max(0f, age) * windSpeed;
        public static float WindShear(float heightFraction) =>
            SkirtShear + (1f - SkirtShear) * Math.Max(0f, Math.Min(1f, heightFraction));
        public static void DispersalDirection(float windX, float windZ, out float dirX, out float dirZ)
        {
            float magnitude = (float)Math.Sqrt(windX * windX + windZ * windZ);
            if (magnitude < .001f) { dirX = CalmDispersal[0]; dirZ = CalmDispersal[1]; return; }
            dirX = windX / magnitude; dirZ = windZ / magnitude;
        }
        public static float TorusMorph(float age) => Smooth(FireballMorphStart, FireballMorphEnd, age);
        public static float PoseInterval(float age) => age < FastPoseSeconds ? 0f : ThrottledPoseInterval;

        private static float Smooth(float from, float to, float value)
        {
            float t = Math.Max(0f, Math.Min(1f, (value - from) / (to - from)));
            return t * t * (3f - 2f * t);
        }
        private static float[] Normalized(float x, float z)
        {
            float magnitude = (float)Math.Sqrt(x * x + z * z);
            return magnitude < .001f ? new[] { 1f, 0f } : new[] { x / magnitude, z / magnitude };
        }
    }
}
