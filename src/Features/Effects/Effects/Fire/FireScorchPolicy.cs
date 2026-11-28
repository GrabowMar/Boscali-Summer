using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Effects.Fire
{
    internal static class FireScorchPolicy
    {
        internal const float TreeClearBlastBaseRadius = 0.72f;

        internal const float BurnMarkBaseRadius = 260f;

        internal const float ScarBaseDiameter = 45f;

        internal static float TreeClearBlastRadius(float clusterScale) =>
            TreeClearBlastBaseRadius * ClusterGrowth(clusterScale);

        internal static float BurnMarkRadius(float clusterScale) =>
            BurnMarkBaseRadius * ClusterGrowth(clusterScale);

        internal static float ScarDiameter(float clusterScale) =>
            ScarBaseDiameter * ClusterGrowth(clusterScale);

        private static float ClusterGrowth(float clusterScale) =>
            0.85f + 0.15f * Scalar.Clamp(clusterScale, 1f, 3f);
    }
}
