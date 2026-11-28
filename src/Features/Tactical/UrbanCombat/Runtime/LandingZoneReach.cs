using UnityEngine;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal static class LandingZoneReach
    {
        public const float GliderRatio = 15f;
        public const float GliderMax = 45000f;

        public static float Halo(float heightAboveZone) =>
            heightAboveZone < HaloGlidePlan.LowDropHeight
                ? HaloGlidePlan.CanopyRun * 2f
                : HaloGlidePlan.GlideRatio * Mathf.Max(0f, heightAboveZone - HaloGlidePlan.PullHeight) + HaloGlidePlan.CanopyRun;

        public static float Glider(float heightAboveZone) =>
            Mathf.Clamp(GliderRatio * Mathf.Max(0f, heightAboveZone), 0f, GliderMax);

        public static bool InWindow(float flatDistance, float reach) => flatDistance <= reach;
    }
}
