using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class SeaState
    {
        internal const int WaveCount = 16;
        internal const int SwellCount = 4;
        private const double Gravity = 9.81;

        private const double LongestWave = 320.0, WaveRatio = 0.76;

        internal const float HeightCap = 4.5f;

        private const double WindCap = 15.5;

        internal const float SwellHeight = 0.7f;

        internal static double Wavelength(int i) => LongestWave * Math.Pow(WaveRatio, i);

        internal static float DirectionOffset(int i)
        {
            if (i < SwellCount)
                return (i - 1.5f) * 22f + WeatherMath.HashRange(0x5EA5u, i, 0, 0, -6f, 6f);
            float width = 25f + 40f * (i - SwellCount) / (WaveCount - SwellCount - 1f);
            float sample = (i * 0.61803399f + 0.17f) % 1f;
            return (sample * 2f - 1f) * width;
        }

        internal static float SeaWind(float nativeWind, float cover, float rain)
            => Math.Max(Math.Max(nativeWind, CalmFloor), 5f * Scalar.Clamp01(cover) + 17f * Scalar.Clamp01(rain));

        internal static float SeaWindFromConditions(float nativeWind, float conditions)
            => Math.Max(Math.Max(nativeWind, CalmFloor), 22f * WeatherMath.Smoothstep(0.75f, 1f, conditions));

        internal const float CalmFloor = 3.5f;

        internal static float Ease(float current, float target, float dt)
        {
            if (current < 0f) return target;
            float tau = target > current ? 45f : 90f;
            return current + (target - current) * (1f - (float)Math.Exp(-Math.Max(dt, 0f) / tau));
        }

        internal static void Amplitudes(float wind, float[] amplitudes)
        {
            double u = Math.Max(wind, 0.5);
            double grown = u / Math.Pow(1.0 + Math.Pow(u / WindCap, 4), 0.25);
            double peak = 0.877 * Gravity / grown;
            double peakLength = 2.0 * Math.PI * Gravity / (peak * peak);
            float chop = 1f + 0.8f * Storminess(wind);

            double band = (Math.Sqrt(1.0 / WaveRatio) - Math.Sqrt(WaveRatio)) / 2.0;
            for (int i = 0; i < WaveCount; i++)
            {
                double omega = Math.Sqrt(Gravity * 2.0 * Math.PI / Wavelength(i));
                double s = 0.0081 * Gravity * Gravity * Math.Pow(omega, -5) * Math.Exp(-1.25 * Math.Pow(peak / omega, 4));
                amplitudes[i] = (float)(Math.Sqrt(2.0 * s * omega * band) * (Wavelength(i) < 0.7 * peakLength ? chop : 1f));
            }

            double swellEnergy = 0;
            for (int i = 0; i < SwellCount; i++) swellEnergy += Math.Exp(-0.6 * i);
            double swell = SwellHeight / Math.Sqrt(8.0 * swellEnergy);
            for (int i = 0; i < SwellCount; i++)
                amplitudes[i] = Math.Max(amplitudes[i], (float)(swell * Math.Exp(-0.3 * i)));
            float hs = SignificantHeight(amplitudes);
            if (hs > HeightCap)
                for (int i = 0; i < WaveCount; i++) amplitudes[i] *= HeightCap / hs;
        }

        internal static float SignificantHeight(float[] amplitudes)
        {
            double sum = 0;
            for (int i = 0; i < amplitudes.Length; i++) sum += amplitudes[i] * amplitudes[i] / 2.0;
            return (float)(4.0 * Math.Sqrt(sum));
        }

        internal static float Steepness(float wind) => Scalar.Lerp(0.35f, 0.85f, WeatherMath.Smoothstep(6f, 22f, wind));

        internal static float Whitecaps(float wind) => (float)Math.Min(0.35, 1.5 * 3.84e-6 * Math.Pow(Math.Max(wind, 0f), 3.41));

        internal static float WhitecapSigma(float coverage)
        {
            double p = Math.Min(Math.Max(coverage, 1e-6), 0.5);
            double t = Math.Sqrt(-2.0 * Math.Log(p));
            return (float)(t - (2.515517 + 0.802853 * t + 0.010328 * t * t) / (1.0 + 1.432788 * t + 0.189269 * t * t + 0.001308 * t * t * t));
        }

        internal static float Streaks(float wind) => WeatherMath.Smoothstep(14f, 22f, wind);

        internal static float Ripples(float wind) => Scalar.Lerp(0.25f, 1f, WeatherMath.Smoothstep(1f, 12f, wind));

        internal static float Roughness(float wind) => Scalar.Lerp(0.03f, 0.1f, WeatherMath.Smoothstep(2f, 20f, wind));

        internal static float Storminess(float wind) => WeatherMath.Smoothstep(9f, 22f, wind);

        internal static float SprayCeiling(float radius) => 18f + 1.6f * Math.Max(radius, 0f);

        internal static float SprayIntensity(float heightAboveSea, float speed, float radius)
        {
            float low = 1f - Scalar.Clamp01(heightAboveSea / SprayCeiling(radius));
            return low * (float)Math.Sqrt(low) * WeatherMath.Smoothstep(20f, 110f, speed);
        }

        internal static float WashIntensity(float heightAboveSea, float radius)
            => 1f - Scalar.Clamp01(heightAboveSea / (1.6f * SprayCeiling(radius)));

        internal static float ShipWakeIntensity(float speed) => 0.8f * WeatherMath.Smoothstep(0.75f, 10f, speed);

        internal static float ShipWakeLength(float speed, float radius)
            => Math.Min(650f, Math.Max(40f, Math.Max(radius, 0f) * 3f + Math.Max(speed, 0f) * 7f));

        internal static float LiquidRain(float rain, float snow)
            => Scalar.Clamp01(rain) * (1f - Scalar.Clamp01(snow));

        internal static float RainRippleIntensity(float liquidRain, float wind)
            => Scalar.Clamp01(liquidRain) * Scalar.Lerp(1f, 0.35f, WeatherMath.Smoothstep(8f, 22f, wind));

        internal static float Turbidity(float storminess, float rain, float cover)
            => Scalar.Clamp01(0.60f * Scalar.Clamp01(storminess) + 0.25f * Scalar.Clamp01(rain) + 0.25f * Scalar.Clamp01(cover));

        internal static float ScatterStrength(float storminess, float cover, float sunElevation)
            => Scalar.Lerp(1.0f, 0.32f, Scalar.Clamp01(cover) * 0.7f + Scalar.Clamp01(storminess) * 0.3f)
                * WeatherMath.Smoothstep(-0.04f, 0.22f, sunElevation);
    }
}
