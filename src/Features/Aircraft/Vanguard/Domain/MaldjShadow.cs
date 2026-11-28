using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum ShadowState { None, BurnThrough, Shadowed }

    internal static class MaldjShadow
    {
        public const float LobeRange = 35000f;
        public const float LobeHalfAngle = 55f;
        public const float ShadowHalfAngle = 12f;
        public const float BurnThroughRange = 9000f;

        public const float NoiseRange = 4000f;
        public const float NoiseAmount = 1.5f;
        public const float CruiseSpeed = 200f;
        public const float MinAltitude = 300f;
        public const float MaxAltitude = 9000f;
        public const float Lifetime = 300f;
        public const float WingStart = 0.3f;
        public const float WingEnd = 0.8f;
        public const float WingSweepDegrees = 90f;
        public const float MastStart = 1.0f;
        public const float MastEnd = 1.6f;
        public const float MastDegrees = 60f;
        public const float PulseHz = 1.5f;

        public static float CruiseAltitude(float launchAltitude) => Mathf.Clamp(launchAltitude, MinAltitude, MaxAltitude);

        public static float Throttle(float speed) => Mathf.Clamp01(0.5f + (CruiseSpeed - speed) / 40f);

        public static float WingDeploy(float age) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(WingStart, WingEnd, age));

        public static float MastAngle(float age) =>
            MastDegrees * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(MastStart, MastEnd, age));

        public static bool Jamming(float age) => age >= MastEnd;

        public static float Glow(float age, float time) =>
            Jamming(age) ? 1.3f + 0.9f * Mathf.Sin(time * PulseHz * 2f * Mathf.PI) : 0.3f;

        public static bool InLobe(Vector3 jammerForward, Vector3 jammerToRadar)
        {
            if (jammerToRadar.sqrMagnitude > LobeRange * LobeRange) return false;
            var forward = new Vector3(jammerForward.x, 0f, jammerForward.z);
            var toRadar = new Vector3(jammerToRadar.x, 0f, jammerToRadar.z);
            return forward.sqrMagnitude > 1e-6f && toRadar.sqrMagnitude > 1f && Vector3.Angle(forward, toRadar) <= LobeHalfAngle;
        }

        public static bool Noises(Vector3 jammerForward, Vector3 jammerToRadar) =>
            jammerToRadar.sqrMagnitude <= NoiseRange * NoiseRange && InLobe(jammerForward, jammerToRadar);

        public static ShadowState Classify(Vector3 jammerForward, Vector3 jammerToRadar, Vector3 radarToAircraft)
        {
            if (!InLobe(jammerForward, jammerToRadar)) return ShadowState.None;
            if (Vector3.Angle(-jammerToRadar, radarToAircraft) > ShadowHalfAngle) return ShadowState.None;
            return radarToAircraft.sqrMagnitude > BurnThroughRange * BurnThroughRange ? ShadowState.Shadowed : ShadowState.BurnThrough;
        }
    }
}
