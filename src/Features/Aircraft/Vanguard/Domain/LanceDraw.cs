using UnityEngine;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class LanceDraw
    {
        public const float MaxSag = 0.30f, ChargeOnset = 0.20f, TailDraw = 0.45f, AiScale = 0.5f;
        public const float SpeedLo = 70f, SpeedHi = 130f, LowAgl = 80f;

        public static float ChargeDraw(float charge01) => Scalar.SmoothStep(ChargeOnset, 1f, charge01);

        public static float RechargeDraw(float lastPower01, float elapsed01) => TailDraw * lastPower01 * (1f - Mathf.Clamp01(elapsed01));

        public static float EnergyGate(float speedMps, float aglMeters) =>
            Mathf.Clamp01((speedMps - SpeedLo) / (SpeedHi - SpeedLo)) * (aglMeters < LowAgl ? 0.5f : 1f);

        public static float Sag(float draw01, float gate01, bool ai) => MaxSag * draw01 * gate01 * (ai ? AiScale : 1f);

        public static float JetLossNewtons(float dryThrustN, float sag) => sag * dryThrustN;

        public static float TurbineThrottleFactor(float sag) => 1f - sag;

        public static float FlickerLevel(float charge01) => Scalar.SmoothStep(0.35f, 1f, charge01);
    }
}
