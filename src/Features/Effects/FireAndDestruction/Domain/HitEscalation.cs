using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Modules.FireAndDestruction.Domain
{
    internal static class HitEscalation
    {
        internal const float DebounceSeconds = 0.25f;

        internal const float MinBlastPower = 0.5f;

        internal const float MinBreachSize = 3f;

        internal const float MaxBreachSize = 14f;

        internal const float GunBreachSize = 0.8f;

        internal const float GroundScarGrowth = 1.3f;

        internal const float MinGroundScar = 6f;
        internal const float MaxGroundScar = 60f;

        internal const float MinTreeRowAsh = 30f;
        internal const float MaxTreeRowAsh = 120f;

        internal static bool ShouldCount(float lastHitAt, float now) =>
            now - lastHitAt >= DebounceSeconds;

        internal static float BreachSize(float blastPower)
        {
            float size = MinBreachSize + Math.Max(0f, blastPower) * 1.2f;
            return Scalar.Clamp(size, MinBreachSize, MaxBreachSize);
        }

        internal static float GroundScarDiameter(float footprintX, float footprintZ) =>
            Scalar.Clamp(Math.Max(footprintX, footprintZ) * GroundScarGrowth, MinGroundScar, MaxGroundScar);

        internal static float TreeRowAshDiameter(float footprintX, float footprintZ) =>
            Scalar.Clamp(Math.Max(footprintX, footprintZ) * 0.9f, MinTreeRowAsh, MaxTreeRowAsh);
    }
}
