using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class SkyDerived
    {
        public const float HorizonStack = 5.3f;

        public static void Apply(ref SkyParams sky)
        {
            sky.Mid.Strength = 0.6f * sky.OpacityMid;
            sky.High.Strength = 0.8f * sky.OpacityHigh;
            sky.HorizonDepth = Math.Max(300f, Math.Max(sky.DeckDepth, 0.5f * sky.PuffDepth));
            sky.HorizonCover = Math.Max(0.9f * sky.SheetCover,
                Math.Min(1f, HorizonStack * sky.CumulusCover + 0.2f * sky.Convective));
            sky.CumulusLevel = CumulusLevels.For(sky.CumulusCover, sky.CapacityCover);
        }
    }

    internal static class CumulusLevels
    {
        public static float MeanStrength(float level)
        {
            if (level <= 0f) return 0f;
            if (level <= 0.35f)
            {
                float y = level / 0.35f;
                return 0.5f * (y * y * y - y * y * y * y / 2f);
            }
            if (level <= 0.70f) return (level - 0.35f) / 0.7f + 0.25f;
            float z = Math.Min(1f, (level - 0.70f) / 0.35f);
            return (level - 0.35f) / 0.7f + 0.5f * (0.5f - z * z * z + z * z * z * z / 2f);
        }

        public static float Inverse(float mu)
        {
            if (mu <= 0f) return 0f;
            if (mu >= MeanStrength(1f)) return 1f;
            float lo = 0f, hi = 1f;
            for (int i = 0; i < 40; i++)
            {
                float mid = 0.5f * (lo + hi);

                if (MeanStrength(mid) < mu) { if (mid == lo) break; lo = mid; }
                else { if (mid == hi) break; hi = mid; }
            }
            return 0.5f * (lo + hi);
        }

        public static float Mu(float cumulusCover, float capacity)
        {
            if (cumulusCover <= 0f || capacity <= 0f) return 0f;
            double mu = Math.Log(1.0 - Math.Min(cumulusCover, 0.95f)) / Math.Log(1.0 - Math.Min(capacity, 0.95f));
            return Scalar.Clamp01((float)mu);
        }

        public static float For(float cumulusCover, float capacity) => Inverse(Mu(cumulusCover, capacity));
    }

    internal static class SkyMath
    {
        public static float Gate(float cover) => WeatherMath.Smoothstep(0.3f, 0.6f, cover);

        public static float LowCover(in SkyParams s) => 1f - (1f - s.SheetCover) * (1f - s.CumulusCover);

        public static float RainCover(in SkyParams s) => Math.Max(LowCover(s), s.Mid.Cover * s.OpacityMid);

        public static float SkyCover(float low, float mid, float opacityMid, float high, float opacityHigh) =>
            1f - (1f - low) * (1f - mid * opacityMid) * (1f - high * opacityHigh);

        private static readonly float[] CoverKnots = { 0f, 0.125f, 0.28f, 0.45f, 0.75f, 1f };
        private static readonly float[] ConditionKnots = { 0.02f, 0.12f, 0.28f, 0.45f, 0.60f, 0.733f };

        public static float G(float cover)
        {
            cover = Scalar.Clamp01(cover);
            for (int i = 1; i < CoverKnots.Length; i++)
                if (cover <= CoverKnots[i])
                    return Scalar.Lerp(ConditionKnots[i - 1], ConditionKnots[i],
                        (cover - CoverKnots[i - 1]) / (CoverKnots[i] - CoverKnots[i - 1]));
            return ConditionKnots[ConditionKnots.Length - 1];
        }

        public static float ClassConditions(in SkyParams s)
        {
            float m = SkyCover(LowCover(s), s.Mid.Cover, s.OpacityMid, s.High.Cover, s.OpacityHigh);
            return ClassConditions(m, s.StratRain * Gate(RainCover(s)), s.Convective, s.Severity);
        }

        public static float ClassConditions(float skyCover, float gatedRain, float convective, float severity)
        {
            float conditions = G(skyCover) + 0.12f * (1f - (float)Math.Exp(-gatedRain / 1.5f)) +
                Scalar.Clamp01(convective) * (0.30f + 0.25f * Scalar.Clamp01(severity));
            return Math.Min(1f, conditions);
        }

        public static WeatherRegimeType ClassOf(in SkyParams s) => RegimeSnapshot.FromConditions(ClassConditions(s)).Type;
    }
}
