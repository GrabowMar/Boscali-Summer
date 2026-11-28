using System;

namespace BoscaliSummer.Core.Flight.Control
{
    internal static class LiftStall
    {
        public const float SeaLevelDensity = 1.225f, Gravity = 9.81f;

        public static float Speed(float massKg, float clsMax) =>
            massKg > 0f && clsMax > 0f ? (float)System.Math.Sqrt(2f * massKg * Gravity / (SeaLevelDensity * clsMax)) : 0f;
    }
}
