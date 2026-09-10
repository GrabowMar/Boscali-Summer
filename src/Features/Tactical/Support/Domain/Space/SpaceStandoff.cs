using System;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal static class SpaceStandoff
    {
        public const float ReferenceDiagonal = 150000f, BaseMeters = 1500f, MinimumMeters = 800f, MaximumMeters = 3000f;

        public static float Scale(float mapDiagonal) =>
            !float.IsFinite(mapDiagonal) || mapDiagonal <= 0f ? 1f : Math.Clamp(mapDiagonal / ReferenceDiagonal, .4f, 2.5f);

        public static float Radius(float mapDiagonal) =>
            Math.Max(MinimumMeters, Math.Min(MaximumMeters, BaseMeters * Scale(mapDiagonal)));

        public static bool Violates(float impactX, float impactZ, float radius, float friendlyX, float friendlyZ)
        {
            if (!float.IsFinite(impactX) || !float.IsFinite(impactZ) || !float.IsFinite(radius) ||
                !float.IsFinite(friendlyX) || !float.IsFinite(friendlyZ)) return true;
            double dx = (double)friendlyX - impactX, dz = (double)friendlyZ - impactZ;
            return dx * dx + dz * dz <= (double)radius * radius;
        }
    }
}
