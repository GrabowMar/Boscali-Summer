using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class WeatherClimate
    {
        public const byte None = 0, Tropical = 1, Alpine = 2, Arctic = 3;
        public const int Count = 4;

        public const float ReferenceSeaLevelC = 21f;

        public const float DefaultDiurnalC = 5f;

        public static volatile ClimateProfile Local;

        private static readonly float[][] ClassBias =
        {
            null,
            new[] { 0.6f, 1.2f, 1.6f, 1.0f, 0.5f, 1.4f, 1.2f },
            new[] { 1.0f, 1.2f, 1.2f, 1.2f, 0.9f, 0.7f, 0.6f },
            new[] { 1.3f, 0.8f, 0.6f, 1.3f, 1.8f, 0.5f, 0f },
        };

        private static readonly float[][] StoryBiasRows =
        {
            null,
            new[] { 0.3f, 0.3f, 3.0f, 0.2f, 1.0f },
            new[] { 1.0f, 1.2f, 1.5f, 0.8f, 1.0f },
            new[] { 1.5f, 0.6f, 0f, 2.0f, 1.5f },
        };

        private static readonly bool[] LenticularRows = { false, false, true, false }, FogBankRows = { false, false, true, true },
            StormRows = { true, true, true, false };

        private static readonly float[] Kernel = { 1f, 0.6f, 0.25f, 0.08f };

        public static byte Clean(byte id) => id < Count ? id : None;

        public static byte Id(ClimateProfile profile) => profile != null ? Clean(profile.id) : None;

        public static bool Storms(byte id) => StormRows[Clean(id)];

        public static float StoryBias(byte id, int story)
        {
            float[] row = StoryBiasRows[Clean(id)];
            return row != null && (uint)story < (uint)row.Length ? row[story] : 1f;
        }

        public static void RemapWeights(byte id, int cls, float[] into)
        {
            float[] bias = ClassBias[Clean(id)];
            float total = 0f;
            for (int k = 0; k < WeatherKey.ClassCount; k++)
            {
                int away = System.Math.Abs(k - cls);
                into[k] = bias != null && away < Kernel.Length ? bias[k] * Kernel[away] : 0f;
                total += into[k];
            }
            for (int k = 0; k < WeatherKey.ClassCount; k++) into[k] = total > 0f ? into[k] / total : k == cls ? 1f : 0f;
        }

        public static byte RemapClass(byte id, byte cls, uint seed)
        {
            if (Clean(id) == None || cls >= WeatherKey.ClassCount) return cls;
            var weights = new float[WeatherKey.ClassCount];
            RemapWeights(id, cls, weights);
            float roll = WeatherMath.Hash01(seed, 0xC11A);
            byte last = cls;
            for (int k = 0; k < weights.Length; k++)
            {
                if (weights[k] <= 0f) continue;
                last = (byte)k;
                roll -= weights[k];
                if (roll < 0f) return last;
            }
            return last;
        }

        public static byte Sets(byte id, uint seed)
        {
            id = Clean(id);
            byte sets = 0;
            if (LenticularRows[id] && WeatherMath.Hash01(seed, 0xC11B) < 0.6f) sets |= Superstructures.LenticularSet;
            if (FogBankRows[id] && WeatherMath.Hash01(seed, 0xC11C) < 0.35f) sets |= Superstructures.FogBankSet;
            return sets;
        }

        public static float Snow(float temperatureC) => Scalar.Clamp01((1.5f - temperatureC) / 2f);

        public static float SnowNow(float temperatureC) => Local != null ? Snow(temperatureC) : 0f;

        public static string MetarDegrees(float celsius)
        {
            int whole = (int)System.Math.Round(celsius, System.MidpointRounding.AwayFromZero);
            return (whole < 0 ? "M" : "") + System.Math.Min(99, System.Math.Abs(whole)).ToString("00");
        }
    }
}
