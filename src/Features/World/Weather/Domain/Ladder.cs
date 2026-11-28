using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class Ladder
    {
        public const int LobeRungs = 7, PeriodRungs = 13;
        public const float LobeBase = 700f, PeriodBase = 250f;

        public static float LobeMetres(float rung) => LobeBase * (float)Math.Pow(2.0, 0.5 * rung);

        public static float PeriodMetres(float rung) => PeriodBase * (float)Math.Pow(2.0, 0.5 * rung);

        public static float NearestLobeRung(float metres) =>
            Math.Max(0f, Math.Min(LobeRungs - 1, (float)Math.Round(2.0 * Math.Log(metres / LobeBase, 2.0))));

        public static void Split(float index, out float r0, out float w)
        {
            r0 = (float)Math.Floor(index);
            w = WeatherMath.Smoothstep(0.35f, 0.65f, index - r0);
        }

        public static float Mix(float raw0, float raw1, float w, float mean = 0.5f)
        {
            if (w <= 0.02f) return raw0;
            if (w >= 0.98f) return raw1;
            float mixed = raw0 + (raw1 - raw0) * w;
            return mean + (mixed - mean) / (float)Math.Sqrt((1f - w) * (1f - w) + w * w);
        }

        public static float EdgeScale(float lobeMetres) => Scalar.Clamp(0.9f * lobeMetres, 600f, 2500f) / 1250f;
    }
}
