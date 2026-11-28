using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class WaterRun
    {
        public const float Speed = 90f;
        public const float Accel = 30f;

        public const float Depth = -14f;
        public const float EntryRange = 5000f;
        public const float StopLeadRange = 300f;
        public const float LostLimit = 3f;
        public const float SearchTime = 10f;
        public const float SnakeAmplitude = 30f;
        public const float SnakePeriod = 4f;

        public static float RunDepth(float seabedY) => Mathf.Min(-2f, Mathf.Max(Depth, seabedY + 3f));

        public static float VerticalAccel(float globalY, float vy, float depth = Depth) => (depth - globalY) * 4f - vy * 3f;

        public static float RunSpeed(float flatSpeed, float dt) => Mathf.Min(Speed, flatSpeed + Accel * dt);

        public static bool Accepts(bool isShip) => isShip;

        public static bool UnderKeel(float flatDistance, float shipRadius) => flatDistance < Mathf.Max(12f, shipRadius * 0.5f);

        public static float SnakeYaw(float t, float seed = 0f) =>
            (seed > 0.5f ? -1f : 1f) * SnakeAmplitude * Mathf.Sin(2f * Mathf.PI * t / SnakePeriod + seed * 6.283185f);
    }
}
