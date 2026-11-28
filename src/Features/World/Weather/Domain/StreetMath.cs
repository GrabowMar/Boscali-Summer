using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class StreetMath
    {
        public const float Stretch = 3f;

        public const float RowAmplitude = 0.45f;

        public static float Compress(float streets)
        {
            float k = Stretch * Scalar.Clamp01(streets);
            return k / (1f + k);
        }

        public static float Rows(float across, float spacing, float phase, float wobble) =>
            0.5f + 0.5f * (float)Math.Sin(2.0 * Math.PI * across / spacing + phase + wobble);

        public static float Body(float body, float streets, float rows) =>
            Scalar.Clamp01(body + Scalar.Clamp01(streets) * RowAmplitude * (rows - 0.5f));
    }
}
