using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.UrbanCombat.Visuals
{
    internal static class WarzoneDressingMath
    {
        public const int MaxClusters = 48;
        public const float MinRadius = 8f;
        public const float MaxRadius = 20f;
        public const int VariantBarricade = 0;
        public const int VariantChicane = 1;
        public const int VariantBurntCar = 2;
        public const int VariantHedgehogs = 3;
        public const int VariantRubble = 4;
        public const int VariantRoadblock = 5;
        public const int VariantCount = 6;

        public static int ClustersFor(int tier) => 1 + Math.Clamp(tier, 0, 2);

        public static void ClusterLayout(string identity, out float angle, out float radius, out int variant) =>
            ClusterLayout(identity, 0, out angle, out radius, out variant);

        public static void ClusterLayout(string identity, int index, out float angle, out float radius, out int variant)
        {
            uint h = Deterministic.HashString(identity ?? string.Empty);
            if (index != 0)
                h = Deterministic.Hash((int)h, index, 31);
            angle = Deterministic.UnitFloat(h) * (float)(Math.PI * 2.0);
            radius = MinRadius + Deterministic.UnitFloat(Deterministic.Hash((int)h, 7, 0)) * (MaxRadius - MinRadius);
            variant = (int)(Deterministic.UnitFloat(Deterministic.Hash((int)h, 13, 0)) * VariantCount) % VariantCount;
        }

        public static void RotateXZ(float lx, float lz, float cos, float sin, out float wx, out float wz)
        {
            wx = lx * cos - lz * sin;
            wz = lx * sin + lz * cos;
        }
    }
}
