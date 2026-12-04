using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal readonly struct CloudGenus
    {
        public CloudGenus(float lobeRung, float puffDepth, float baseSharp, float baseWobble,
            float dome, float billow, float anvil, float sheetBlend)
        {
            LobeRung = lobeRung;
            PuffDepth = puffDepth;
            BaseSharp = baseSharp;
            BaseWobble = baseWobble;
            Dome = dome;
            Billow = billow;
            Anvil = anvil;
            SheetBlend = sheetBlend;
        }

        public float LobeRung { get; }
        public float PuffDepth { get; }

        public float BaseSharp { get; }

        public float BaseWobble { get; }

        public float Dome { get; }

        public float Billow { get; }

        public float Anvil { get; }

        public float SheetBlend { get; }
        public float TowerBlend => WeatherMath.Smoothstep(0.18f, 0.60f, Anvil);
        public bool Sheet => SheetBlend >= 0.999f;
    }

    internal static class CloudShape
    {
        public static float EyeCloudKeep(float x, float y, float z, float eyeX, float eyeZ, float radius, float strength)
        {
            if (radius <= 0f || strength <= 0f) return 1f;
            float r = Scalar.Distance2D(x, z, eyeX, eyeZ);
            return 1f - strength * (1f - WeatherMath.Smoothstep(radius * 0.65f, radius * 0.98f, r)) *
                WeatherMath.Smoothstep(1500f, 2300f, y);
        }

        public static CloudGenus Resolve(in SkyParams sky)
        {
            float smooth = Scalar.Clamp01(sky.DeckSmooth);

            float scale = sky.LobeRung;
            float depth = sky.PuffDepth >= 200f ? sky.PuffDepth : Math.Max(300f, sky.DeckDepth > 0f ? sky.DeckDepth : 900f);
            float sharp = sky.BaseSharp >= 10f ? sky.BaseSharp : Scalar.Lerp(50f, 180f, smooth);
            float wobble = sky.BaseWobble >= 1f ? sky.BaseWobble : Scalar.Lerp(140f, 40f, smooth);
            float dome = sky.Dome > 0f ? sky.Dome : Scalar.Lerp(0.9f, 0.2f, smooth);
            float billow = sky.Billow > 0f ? sky.Billow : Scalar.Lerp(0.8f, 0.22f, smooth);
            return new CloudGenus(scale, depth, sharp, wobble, dome, billow, sky.Anvil,
                WeatherMath.Smoothstep(0.45f, 0.85f, smooth));
        }

        public static float LocalAnvil(float depth, float anvil)
            => Scalar.Clamp01(anvil) * WeatherMath.Smoothstep(2400f, 6500f, depth);

        public static float LocalDome(float dome, float anvil)
            => Scalar.Lerp(Math.Min(1f, dome), dome, WeatherMath.Smoothstep(0.18f, 0.60f, anvil));

        public static float LightingHeight(float y, float bottom, float top)
            => top > bottom ? Scalar.Clamp01((y - bottom) / (top - bottom)) : 0f;

        public static float Profile(float h, float dome, float anvil)
        {
            if (h <= 0f || h >= 1f) return 0f;
            float anvilW = WeatherMath.Smoothstep(0.15f, 0.55f, anvil);
            float rise = WeatherMath.Smoothstep(0f, 0.16f, h);
            float round = WeatherMath.Smoothstep(0.20f, 1f, h);
            float domeCurve = (float)Math.Pow(Math.Max(0f, 1f - round), Scalar.Lerp(1.10f, 1.65f, Scalar.Clamp01(dome - 0.35f)));
            float body = Scalar.Lerp(1f - round * Scalar.Clamp01(dome), domeCurve, WeatherMath.Smoothstep(0.35f, 0.75f, dome) * (1f - anvilW * 0.65f));
            float pinch = Math.Max(0f, dome - 1f) * WeatherMath.Smoothstep(0.18f, 0.58f, h) * (1f - WeatherMath.Smoothstep(0.72f, 0.92f, h) * anvilW);
            float cap = WeatherMath.Smoothstep(0.62f, 0.82f, h) * (1f - WeatherMath.Smoothstep(0.88f, 1f, h));
            float topFade = Scalar.Lerp(1f - WeatherMath.Smoothstep(0.78f, 1f, h), 1f - WeatherMath.Smoothstep(0.90f, 1f, h),
                Math.Max(anvilW, 1f - WeatherMath.Smoothstep(0.35f, 0.75f, dome)));
            return Scalar.Clamp01((body - pinch) * Scalar.Lerp(0.85f, 1f, rise) + anvil * cap) * topFade;
        }

        public static float Mass(float mask, float profile)
        {
            return Scalar.Clamp01((mask - (1f - profile) * 0.8f) * 2.6f) *
                WeatherMath.Smoothstep(0f, 0.18f, profile);
        }

        public static float Footprint(float h, float anvil)
        {
            float cap = WeatherMath.Smoothstep(0.58f, 0.86f, Scalar.Clamp01(h));
            return 1f + anvil * cap * 1.7f;
        }

        public static float BaseGate(float y, float baseY, float sharp)
        {
            float s = Math.Max(20f, sharp);
            return WeatherMath.Smoothstep(baseY - s * 0.2f, baseY + s, y);
        }

        public static float TowerCap(float baseY, CloudGenus genus, float layerDepth)
        {
            return baseY + Math.Max(280f, Math.Max(genus.PuffDepth, layerDepth)) * 1.15f;
        }
    }
}
