using System;

namespace BoscaliSummer.Features.Command.Domain
{
    internal static class GhostCockpitMath
    {
        internal const int PreferredLayer = 3;

        internal const float FarthestMetres = 15000f;

        internal const float TargetDepth = 4f;

        internal const float FarShare = .8f;

        internal static int Layer(int cullingMask)
        {
            if ((cullingMask & (1 << PreferredLayer)) != 0) return PreferredLayer;
            for (int layer = 0; layer < 32; layer++)
                if ((cullingMask & (1 << layer)) != 0) return layer;
            return -1;
        }

        internal static void Scales(float cockpitFov, float mainFov, float cockpitFar, out float lateral, out float depth)
        {
            float target = cockpitFar > 0f ? Math.Min(TargetDepth, cockpitFar * FarShare) : TargetDepth;
            depth = target / FarthestMetres;
            lateral = depth * LensRatio(cockpitFov, mainFov);
        }

        internal static float LensRatio(float cockpitFov, float mainFov)
        {
            if (!Usable(cockpitFov) || !Usable(mainFov)) return 1f;
            return MathF.Tan(cockpitFov * .5f * (MathF.PI / 180f)) / MathF.Tan(mainFov * .5f * (MathF.PI / 180f));
        }

        private static bool Usable(float fov) => fov > 1f && fov < 170f;
    }
}
