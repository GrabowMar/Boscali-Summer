using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class RainSkyMath
    {
        public const float MaxFogMultiplier = 2.6f;

        public const float MinAmbientMultiplier = 0.62f;

        public static float FogMultiplier(float rain) => 1f + (MaxFogMultiplier - 1f) * Scalar.Clamp01(rain);

        public static void FogTint(float rain, ref float r, ref float g, ref float b)
        {
            float k = Scalar.Clamp01(rain);
            if (k <= 0f) return;
            float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            float grey = 0.55f * k;
            float dark = 1f - 0.28f * k;
            r = Scalar.Clamp01((r + (lum - r) * grey) * dark);
            g = Scalar.Clamp01((g + (lum - g) * grey) * dark);
            b = Scalar.Clamp01((b + (lum - b) * grey) * dark);
        }

        public static float AmbientMultiplier(float rain) => 1f - (1f - MinAmbientMultiplier) * Scalar.Clamp01(rain);

        public static float ShadeAmbient(float shade) => 1f - 0.55f * Scalar.Clamp01(shade);

        public static float ShadeFog(float shade) => 1f + 1.6f * Scalar.Clamp01(shade);

        public static float HazeFloor(float rain, float shade) => 0.00012f * Scalar.Clamp01(rain) + 0.00015f * Scalar.Clamp01(shade);

        public const float ShadeAmbientGrey = 0.65f;

        public static bool IsOwnWrite(float written, float now)
        {
            float tolerance = Math.Max(1e-7f, Math.Abs(written) * 1e-4f);
            return Math.Abs(now - written) <= tolerance;
        }

        public static void StreakColor(float fogR, float fogG, float fogB, float lightLevel,
            out float r, out float g, out float b)
        {
            float light = Math.Max(Scalar.Clamp01(lightLevel), 0.22f) * 0.55f;
            const float blend = 0.45f;
            r = (fogR + (0.80f - fogR) * blend) * light;
            g = (fogG + (0.86f - fogG) * blend) * light;
            b = (fogB + (0.95f - fogB) * blend) * light;
        }
    }
}
