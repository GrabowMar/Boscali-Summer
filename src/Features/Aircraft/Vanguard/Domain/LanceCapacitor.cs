using System;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum LanceTier : byte { Snap, Punch, Through, Full }

    internal static class LanceCapacitor
    {
        public const float FullChargeSeconds = 2.5f;

        public const float ReleaseGap = 0.15f;
        public const float MuzzleVelocity = 3000f;

        public const float AssetPierce = 3007f;
        public const float AssetBlast = 0.6f;

        public const float ThroughMinPower = 0.78f;
        public const float AiReleaseCharge = 0.85f;
        public const float CyclingSeconds = 0.25f;

        public const float ServerSlack = 0.35f;

        public const float UnmatchedPower = 0.05f;
        public const float PendingTtl = 4f;

        public static float Charge(float holdSeconds) => Mathf.Clamp01(holdSeconds / FullChargeSeconds);

        public static float Power01(float charge01)
        {
            float c = Mathf.Clamp01(charge01);
            return c * c * (3f - 2f * c);
        }

        public static LanceTier TierOf(float charge01) =>
            charge01 < 0.25f ? LanceTier.Snap : charge01 < 0.70f ? LanceTier.Punch : charge01 < 0.995f ? LanceTier.Through : LanceTier.Full;

        public static float Pierce(float power01) => 180f + 2827f * power01;
        public static float Blast(float power01) => 0.05f + 0.55f * power01 * power01;
        public static float Tracer(float power01) => 0.6f + 0.5f * power01;

        public static float RechargeSeconds(float power01) => 1f + 2.5f * power01;

        public static float ServerChargeBound(float secondsSinceReady) => Charge(secondsSinceReady + ServerSlack);

        public static void Kick(float power01, out float backSpeed, out float noseUp)
        {
            backSpeed = 0.10f + 0.55f * power01;
            noseUp = 0.04f + 0.22f * power01;
        }

        public static void Shake(float power01, out float low, out float high)
        {
            low = 0.25f + 0.9f * power01;
            high = 0.40f + 1.4f * power01;
        }

        public static bool IsSignature(float pierce, float muzzleVelocity, float blast) =>
            Math.Abs(pierce - AssetPierce) < 0.01f && Math.Abs(muzzleVelocity - MuzzleVelocity) < 0.01f && Math.Abs(blast - AssetBlast) < 0.001f;

        public static float Smooth(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }
    }
}
