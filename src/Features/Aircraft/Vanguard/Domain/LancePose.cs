using UnityEngine;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class LancePose
    {
        public const int Strips = 7;
        public const float TravelMin = 0.10f, TravelMax = 0.25f, PeakSeconds = 0.07f, DecaySeconds = 0.35f;
        public const float PulseHz = 6f;

        public static float BarrelTravel(float power01) => TravelMin + (TravelMax - TravelMin) * Mathf.Clamp01(power01);

        public static float BarrelOffset(float secondsSinceShot, float power01)
        {
            if (secondsSinceShot <= 0f) return 0f;
            float travel = BarrelTravel(power01);
            return secondsSinceShot < PeakSeconds
                ? travel * secondsSinceShot / PeakSeconds
                : travel * Mathf.Exp(-(secondsSinceShot - PeakSeconds) / DecaySeconds);
        }

        public static float StripFill(int stage, float charge01) => Mathf.Clamp01(charge01 * Strips - stage);

        public static float StripIntensity(int stage, float charge01, bool charging, float t, float secondsSinceShot, float lastPower01, float recharge01)
        {
            float v = 0f;
            if (charging)
                v += StripFill(stage, charge01) * 3.2f * (charge01 >= 0.995f ? 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * PulseHz * t) : 1f);
            if (secondsSinceShot >= 0f) v += lastPower01 * 2f * Mathf.Exp(-secondsSinceShot / 0.9f);
            if (recharge01 >= 0f) v += 0.35f * Mathf.Clamp01(recharge01 * Strips - stage);
            return v;
        }

        public static float HeatBlend(float heat01) => Scalar.SmoothStep(0.5f, 1.1f, heat01);
    }
}
