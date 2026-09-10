using System;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal static class StarfallPlan
    {
        public const float Spacing = 300f, ReleaseGap = 0.4f, BlastScale = 0.35f;
        public const int MinRods = 3, MaxRods = 5;

        public static int Count(float power)
        {
            if (!float.IsFinite(power)) power = 1f;
            float t = Math.Clamp((power - 0.6f) / 0.9f, 0f, 1f);
            return (int)Math.Round(MinRods + (MaxRods - MinRods) * t, MidpointRounding.AwayFromZero);
        }

        public static void Points(float aimX, float aimZ, float fromX, float fromZ, bool hasFrom, int count, SpaceImpact[] into)
        {
            double dx = 0d, dz = 1d;
            if (hasFrom)
            {
                double ax = (double)aimX - fromX, az = (double)aimZ - fromZ, len = Math.Sqrt(ax * ax + az * az);
                if (len > 1d) { dx = ax / len; dz = az / len; }
            }
            count = Math.Clamp(count, 0, into.Length);
            for (int i = 0; i < count; i++)
            {
                double along = Spacing * (i - (count - 1) * 0.5d);
                into[i] = new SpaceImpact((float)(aimX + dx * along), (float)(aimZ + dz * along));
            }
        }
    }
}
