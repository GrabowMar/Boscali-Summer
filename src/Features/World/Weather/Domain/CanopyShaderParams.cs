using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class CanopyShaderParams
    {
        public static float Wetness(float current, float rain, float speedNorm, float dt)
        {
            current = Scalar.Clamp01(current);
            float target = Scalar.Clamp01(rain);
            float rate = target > current ? 0.5f : 0.025f + Scalar.Clamp01(speedNorm) * 0.12f;
            float step = Math.Max(0f, dt) * rate;
            return current < target ? Math.Min(target, current + step) : Math.Max(target, current - step);
        }

        public static float Evaporation(float temperatureC, float dewpointC)
        {
            float deficit = Scalar.Clamp01((temperatureC - dewpointC) / 15f);
            float warmth = Scalar.Clamp01((temperatureC + 10f) / 40f);
            return 0.2f + deficit * 0.8f + warmth * 0.4f;
        }

        // Per-second melt of flakes resting on glass; cockpit heat melts them slowly even below 0 C.
        public static float SnowMelt(float temperatureC) => 0.25f + 0.75f * Scalar.Clamp01((temperatureC + 3f) / 6f);
    }
}
