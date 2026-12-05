using System;

namespace BoscaliSummer.Features.UrbanCombat.Domain
{
    internal static class CrowdBudget
    {
        public const int HardCap = 512;
        public const int MaxActiveZones = 3;
        public const float ZoneActivateRange = 6000f;
        public const float ZoneReleaseRange = 7000f;
        public const float NearRange = 350f;
        public const float FigureRange = 1500f;
        public const float FxRange = 4000f;

        public static UrbanWarzoneLevel Effective(UrbanWarzoneLevel setting, int fxQuality)
        {
            int cap = Math.Clamp(fxQuality, 0, 2) + 1;
            return (int)setting <= cap ? setting : (UrbanWarzoneLevel)cap;
        }

        public static int Soldiers(UrbanWarzoneLevel level)
        {
            switch (level)
            {
                case UrbanWarzoneLevel.Low: return 96;
                case UrbanWarzoneLevel.Medium: return 192;
                case UrbanWarzoneLevel.High: return 384;
                default: return 0;
            }
        }

        public static int FxQuads(UrbanWarzoneLevel level)
        {
            switch (level)
            {
                case UrbanWarzoneLevel.Low: return 192;
                case UrbanWarzoneLevel.Medium: return 384;
                case UrbanWarzoneLevel.High: return 768;
                default: return 0;
            }
        }

        public static float ZoomFactor(float fovDegrees) =>
            Math.Clamp(60f / Math.Max(1f, fovDegrees), 1f, 3f);

        public static int Lod(float distSq, float zoom)
        {
            float near = NearRange * zoom;
            if (distSq <= near * near) return 0;
            float far = FigureRange * zoom;
            if (distSq <= far * far) return 1;
            return -1;
        }

        public static void Allocate(int budget, int[] wants, int count, int[] grants)
        {
            int remaining = Math.Max(0, budget);
            for (int i = 0; i < count; i++)
            {
                int want = Math.Max(0, wants[i]);
                int grant = Math.Min(want, remaining);
                grants[i] = grant;
                remaining -= grant;
            }
        }
    }
}
