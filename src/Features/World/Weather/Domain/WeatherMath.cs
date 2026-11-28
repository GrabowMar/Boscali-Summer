using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class WeatherMath
    {
        public static float Smoothstep(float edge0, float edge1, float x)
        {
            float t = Scalar.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        public static float Envelope(float x, float riseStart, float riseEnd, float fallStart, float fallEnd)
            => Smoothstep(riseStart, riseEnd, x) * (1f - Smoothstep(fallStart, fallEnd, x));

        public static float Gauss(float x, float width)
        {
            float u = x / width;
            return (float)Math.Exp(-u * u);
        }

        public static float Hash01(uint seed, int a, int b = 0, int c = 0)
            => Deterministic.UnitFloat(Deterministic.Hash((int)seed, a, b, c));

        public static float HashRange(uint seed, int a, int b, int c, float min, float max)
            => Scalar.Lerp(min, max, Hash01(seed, a, b, c));

        public static void HeadingToVector(float headingDeg, out float x, out float z)
        {
            float r = headingDeg * Scalar.Deg2Rad;
            x = (float)Math.Sin(r);
            z = (float)Math.Cos(r);
        }

        public static float VectorToHeading(float x, float z)
        {
            float h = (float)Math.Atan2(x, z) * Scalar.Rad2Deg;
            return WrapHeading(h);
        }

        public static float WrapHeading(float deg)
        {
            deg %= 360f;
            return deg < 0f ? deg + 360f : deg;
        }

        public static float ValueNoise(uint seed, float x, float y)
        {
            double fx = Math.Floor(x);
            double fy = Math.Floor(y);
            int ix = (int)fx;
            int iy = (int)fy;
            float tx = (float)(x - fx);
            float ty = (float)(y - fy);
            float ux = tx * tx * tx * (tx * (tx * 6f - 15f) + 10f);
            float uy = ty * ty * ty * (ty * (ty * 6f - 15f) + 10f);

            float a = Hash01(seed, ix, iy, 911);
            float b = Hash01(seed, ix + 1, iy, 911);
            float c = Hash01(seed, ix, iy + 1, 911);
            float d = Hash01(seed, ix + 1, iy + 1, 911);
            return Scalar.Lerp(Scalar.Lerp(a, b, ux), Scalar.Lerp(c, d, ux), uy);
        }

        public static float Fbm(uint seed, float x, float y)
        {
            float n = ValueNoise(seed, x, y) * 0.57f
                    + ValueNoise(seed + 101u, x * 2.03f + 17.1f, y * 2.03f - 9.3f) * 0.29f
                    + ValueNoise(seed + 202u, x * 4.11f - 5.7f, y * 4.11f + 3.9f) * 0.14f;
            return Scalar.Clamp01(n);
        }
    }
}
