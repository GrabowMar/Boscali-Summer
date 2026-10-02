using System;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal static class SurfacePick
    {
        public static float Closest(float graphY, float[] hits, int count, float maxOff)
        {
            float best = graphY, off = maxOff;
            for (int i = 0; i < count && hits != null && i < hits.Length; i++)
            {
                float d = Math.Abs(hits[i] - graphY);
                if (d >= off) continue;
                off = d;
                best = hits[i];
            }
            return best;
        }
    }
}
