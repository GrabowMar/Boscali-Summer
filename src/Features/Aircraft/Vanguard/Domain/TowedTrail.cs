using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class TowedTrail
    {
        public const float IdleLine = 60f;
        public const float FarLine = 150f;
        public const float NearLine = 250f;
        public const float FarRange = 10000f;
        public const float NearRange = 4000f;
        public const float ReelSpeed = 40f;
        public const float DropPerMetre = 0.08f;
        public const float Lag = 0.1f;
        public const float MinAgl = 50f;
        public const float NoThreat = float.MaxValue;
        internal static float SnapG = 7f;

        public static float LineFor(float threatRange) =>
            threatRange <= NearRange ? NearLine : threatRange <= FarRange ? FarLine : IdleLine;

        public static float Reel(float current, float wanted, float dt) => Mathf.MoveTowards(current, wanted, ReelSpeed * dt);

        public static float Drop(float line) => line * DropPerMetre;

        public static Vector3 Offset(Vector3 forward, Vector3 up, float line) => -forward * line - up * Drop(line);

        public static Vector3 Follow(Vector3 current, Vector3 wanted, float dt) =>
            Vector3.Lerp(current, wanted, 1f - Mathf.Exp(-dt / Lag));

        public static bool Snaps(float gForce, float agl) => gForce > SnapG || agl < MinAgl;

        public static float GLoad(Vector3 previousVelocity, Vector3 velocity, float dt) =>
            dt > 0f ? (velocity - previousVelocity).magnitude / (dt * 9.81f) : 0f;
    }
}
