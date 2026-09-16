using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class RainVisualMath
    {
        public const int MaxParticles = 2500;
        public const float BaseEmissionSlow = 800f;
        public const float BaseEmissionFast = 12000f;
        public const float ReferenceSpeed = 250f;

        public static float EmissionRate(float apparentSpeed, float intensity, float density, float gust)
        {
            float t = Scalar.Clamp01(apparentSpeed / ReferenceSpeed);
            float rate = BaseEmissionSlow + (BaseEmissionFast - BaseEmissionSlow) * t;
            return rate * Scalar.Clamp01(intensity) * Math.Max(0f, density) * Math.Max(0f, gust);
        }

        public static float StreakAlpha(float intensity)
        {
            float i = Scalar.Clamp01(intensity);
            return 0.18f * i + 0.20f * i * i;
        }

        public static void ViewCoverage(float fieldOfView, float aspect, out float width, out float height)
        {
            float fov = Math.Max(20f, Math.Min(110f, fieldOfView));
            float ratio = Math.Max(0.6f, Math.Min(2.4f, aspect));
            float span = 16f * (float)Math.Tan(fov * Math.PI / 360.0);
            height = Math.Max(14f, Math.Min(20f, span));
            width = Math.Max(18f, Math.Min(26f, span * ratio));
        }

        public static float CloudRoughness(float heapCover, float coreDepth, float turbulence) =>
            Scalar.Clamp01(0.10f + 0.50f * Scalar.Clamp01(heapCover) + 0.60f * Scalar.Clamp01(coreDepth) +
                0.20f * Scalar.Clamp01(turbulence));

        public static float GustFactor(float missionTime, int seed)
        {
            double g = 1.0
                + 0.15 * Math.Sin(missionTime * 0.6 + seed * 0.37)
                + 0.10 * Math.Sin(missionTime * 1.9 + seed * 1.31);
            return (float)Math.Max(0.75, Math.Min(1.25, g));
        }

        public static float ClampRateToBudget(float emissionRate, float lifetime, int maxParticles)
        {
            if (lifetime <= 0.01f || maxParticles <= 0) return Math.Max(0f, emissionRate);
            return Math.Min(Math.Max(0f, emissionRate), maxParticles / lifetime);
        }
    }
}
