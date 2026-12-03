using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class MaldjShadow
    {
        public const float Lifetime = 160f;
        public const float ArmDelay = 0.75f;
        public const float CruiseSpeed = 360f;
        public const float TerminalRange = 3000f;
        public const float JamRange = 4000f;
        public const float JamInterval = 0.3f;
        public const float JamAmount = 1.5f;
        public const float BurstRange = 50f;
        public const float BurstSeconds = 3f;

        public static float Throttle(float speed) => Mathf.Clamp01(0.65f + (CruiseSpeed - speed) / 80f);

        public static bool Jamming(float age, float rangeSquared) =>
            age >= ArmDelay && rangeSquared <= JamRange * JamRange;

        public static float Glow(bool jamming, float time) =>
            jamming ? 1.15f + 0.65f * Mathf.Sin(time * 10f) : 0.25f;

        public static bool TryBurst(Vector3 relative, Vector3 step, out float fraction)
        {
            fraction = 0f;
            float outside = relative.sqrMagnitude - BurstRange * BurstRange;
            if (outside <= 0f) return true;
            float advance = Vector3.Dot(relative, step);
            float lengthSquared = step.sqrMagnitude;
            if (advance <= 0f || lengthSquared <= 1e-6f) return false;
            float discriminant = advance * advance - lengthSquared * outside;
            if (discriminant < 0f) return false;
            fraction = outside / (advance + Mathf.Sqrt(discriminant));
            return fraction <= 1f;
        }
    }
}
