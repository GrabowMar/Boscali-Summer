using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class LightningMath
    {
        public const float SoundSpeed = 343f;

        public static float FlashEnvelope(float t)
        {
            if (t < 0f) return 0f;
            float flash = (float)Math.Exp(-t / 0.09);
            if (t >= 0.12f) flash += 0.6f * (float)Math.Exp(-(t - 0.12f) / 0.12);

            if (t >= 0.38f) flash += 0.45f * (float)Math.Exp(-(t - 0.38f) / 0.10);
            return flash > 1f ? 1f : flash;
        }

        public static float ThunderDelay(float distanceM) =>
            Math.Max(0f, distanceM) / SoundSpeed;

        public static float ThunderGain(float distanceM, float master) =>
            Scalar.Clamp(2500f / (2500f + Math.Max(0f, distanceM)), 0f, 1f) * Math.Max(0f, master);
    }
}
