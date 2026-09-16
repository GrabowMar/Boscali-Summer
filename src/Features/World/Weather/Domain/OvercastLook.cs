using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class OvercastLook
    {
        public const float CoverFloor = 0.1f;

        public const float DeckBlend = 450f;

        public const float SunFloor = 0.15f;

        public const float TintGrey = 0.8f, TintDark = 0.35f;

        public static float Shade(float skyCover, float cameraY, float deckTop)
        {
            if (!Scalar.IsFinite(skyCover) || !Scalar.IsFinite(cameraY) || !Scalar.IsFinite(deckTop)) return 0f;
            float cover = Scalar.Clamp01((skyCover - CoverFloor) / (1f - CoverFloor));
            float below = 1f - WeatherMath.Smoothstep(deckTop - DeckBlend, deckTop + DeckBlend, cameraY);
            return cover * below;
        }

        public static void NightHaze(float sunHeight, float shade, ref float r, ref float g, ref float b)
        {
            if (!Scalar.IsFinite(sunHeight) || !Scalar.IsFinite(shade)) return;
            float night = 1f - WeatherMath.Smoothstep(-0.12f, 0f, sunHeight);
            if (night <= 0f) return;
            float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            float dark = 1f - TintDark * night * (1f - Scalar.Clamp01(shade));
            r = (r + (lum - r) * night) * dark;
            g = (g + (lum - g) * night) * dark;
            b = (b + (lum - b) * night) * dark;
        }

        public const float NightLightNew = 0.35f, NightLightFull = 0.4f;

        public const float NightBlue = 0.6f;

        public static float Night(float sunHeight) =>
            Scalar.IsFinite(sunHeight) ? 1f - WeatherMath.Smoothstep(-0.12f, 0f, sunHeight) : 0f;

        public static float NightLight(float sunHeight, float moon)
        {
            float night = Night(sunHeight);
            if (night <= 0f) return 1f;
            float full = Scalar.IsFinite(moon) ? Scalar.Clamp01(moon / 0.5f) : 0f;
            float floor = NightLightNew + (NightLightFull - NightLightNew) * full;
            return 1f + (floor - 1f) * night;
        }

        public static void NightAmbient(float sunHeight, float moon, ref float r, ref float g, ref float b)
        {
            float night = Night(sunHeight);
            if (night <= 0f) return;
            float k = NightLight(sunHeight, moon), pull = NightBlue * night;
            float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;

            r = (r + (lum * 0.78f - r) * pull) * k;
            g = (g + (lum * 1.02f - g) * pull) * k;
            b = (b + (lum * 1.5f - b) * pull) * k;
        }

        public static float SunScale(float shade) => 1f - (1f - SunFloor) * Scalar.Clamp01(shade);

        public static void Tint(float shade, ref float r, ref float g, ref float b)
        {
            float k = Scalar.Clamp01(shade);
            if (k <= 0f) return;
            float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            float grey = TintGrey * k, dark = 1f - TintDark * k;
            r = Scalar.Clamp01((r + (lum - r) * grey) * dark);
            g = Scalar.Clamp01((g + (lum - g) * grey) * dark);
            b = Scalar.Clamp01((b + (lum - b) * grey) * dark);
        }

        public static float GoldenHour(float sunHeight) =>
            Scalar.IsFinite(sunHeight)
                ? WeatherMath.Smoothstep(-0.05f, 0.08f, sunHeight) * (1f - WeatherMath.Smoothstep(0.14f, 0.34f, sunHeight))
                : 0f;

        public static float AtmosphericHazeFloor(float amount, float altitude, float sunHeight)
        {
            if (!Scalar.IsFinite(amount) || !Scalar.IsFinite(altitude) || !Scalar.IsFinite(sunHeight) || amount <= 0f) return 0f;
            float k = Scalar.Clamp01(amount);
            float alt = (float)System.Math.Exp(-System.Math.Max(0f, altitude) / 1400f);
            float golden = 1f + 0.35f * GoldenHour(sunHeight);
            return 0.00014f * k * alt * golden;
        }

        public static void GoldenHazeTint(float amount, float sunHeight, float shade, float altitude, ref float r, ref float g, ref float b)
        {
            if (!Scalar.IsFinite(amount) || !Scalar.IsFinite(sunHeight) || !Scalar.IsFinite(shade) || !Scalar.IsFinite(altitude) || amount <= 0f) return;
            float golden = GoldenHour(sunHeight);
            if (golden <= 0f) return;
            float alt = (float)System.Math.Exp(-System.Math.Max(0f, altitude) / 2200f);
            float k = Scalar.Clamp01(amount) * golden * (1f - Scalar.Clamp01(shade) * 0.7f) * alt * 0.42f;
            if (k <= 0f) return;
            float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            r += (lum * 1.20f - r) * k;
            g += (lum * 0.99f - g) * k;
            b += (lum * 0.81f - b) * k;
        }
    }
}
