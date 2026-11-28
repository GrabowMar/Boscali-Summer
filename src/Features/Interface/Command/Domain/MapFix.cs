using System;

namespace BoscaliSummer.Features.Command.Domain
{
    internal static class MapFix
    {
        internal enum Hold { Unknown, Unclaimed, Friendly, Contested, Hostile }

        private const float HeldAbove = .35f;

        private const float NoClaim = .01f;

        internal static int Bearing(float ax, float az, float bx, float bz)
        {
            int degrees = (int)Math.Round(Math.Atan2(bx - ax, bz - az) * 180.0 / Math.PI);
            return (degrees % 360 + 360) % 360;
        }

        internal static float Range(float ax, float az, float bx, float bz)
        {
            double dx = bx - ax, dz = bz - az;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        internal static int EtaSeconds(float metres, float speed)
        {
            if (!(speed >= 30f) || !(metres >= 0f)) return -1;
            float seconds = metres / speed;
            return seconds < 6000f ? (int)seconds : -1;
        }

        internal static Hold Classify(bool known, float hold) =>
            !known || float.IsNaN(hold) ? Hold.Unknown :
            hold > HeldAbove ? Hold.Friendly :
            hold < -HeldAbove ? Hold.Hostile :
            Math.Abs(hold) <= NoClaim ? Hold.Unclaimed : Hold.Contested;
    }
}
