using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class AtmosphericSurfaceMath
    {
        internal static float AdvanceWetness(float wetness, float rain, float seconds)
        {
            float from = Scalar.Clamp01(wetness), target = Scalar.Clamp01(rain);
            float amount = Math.Max(0f, seconds) / (target > from ? 35f : 180f);
            return target > from ? Math.Min(target, from + amount) : Math.Max(target, from - amount);
        }

        internal static float ColdTarget(float temperatureC, float recentLiquid)
            => WeatherMath.Smoothstep(0f, 10f, -temperatureC) * Scalar.Clamp01(recentLiquid) * 0.35f;

        // Full cover after ~10 min of heavy snowfall; melts above 1 C, faster the warmer it is.
        internal static float AdvanceSnow(float cover, float snowfall, float temperatureC, float seconds)
        {
            float dt = Math.Max(0f, seconds);
            return Scalar.Clamp01(cover + Scalar.Clamp01(snowfall) * dt / 600f - Math.Max(0f, temperatureC - 1f) * dt / 1800f);
        }

        // Global altitude where WeatherClimate.Snow reaches half (0.5 C) under the 6.5 C/km lapse rate.
        internal static float SnowLine(float seaLevelC) => (seaLevelC - 0.5f) / 0.0065f;

        internal static float GroundDrawRange(float cameraAltitude)
            => Math.Min(26000f, 3500f + 2f * Math.Max(0f, cameraAltitude));
    }
}
