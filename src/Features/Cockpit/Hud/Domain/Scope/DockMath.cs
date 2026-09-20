using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal static class DockMath
    {
        public const float PxPerM = 3.2f, BullseyeR = 96f;

        public const float ConeRatio = 0.12f, ConeMinM = 6f, ConeMaxM = 90f, ConeMinPx = 19f;

        public const float OkM = 5f, BoldM = 10f;

        public const float FastShare = 25f / 30f, BarShare = 40f / 30f;

        public const float RibbonM = 240f, RibbonMarkM = 150f;

        public static float ConeM(float rangeM) => Scalar.Clamp(ConeRatio * rangeM, ConeMinM, ConeMaxM);

        public static float ConePx(float coneM) => Scalar.Clamp(coneM * PxPerM, ConeMinPx, BullseyeR);

        public static float ErrM(float x, float y) => (float)Math.Sqrt(x * x + y * y);

        public static bool Inside(float errM, float coneM) => errM <= coneM;

        public static bool NearEdge(float errM, float coneM, float rangeM) => errM > 0.75f * coneM && rangeM > 30f;

        public static float TtcS(float rangeM, float closureMps) => closureMps > 0.8f && rangeM > 0f ? rangeM / closureMps : 0f;

        public static bool TooFast(float closureMps, float maxClosingMps, float rangeM) => maxClosingMps > 0f && closureMps >= FastShare * maxClosingMps && rangeM > 0f;

        public static float ClosureFill(float closureMps, float maxClosingMps) => maxClosingMps > 0f ? Scalar.Clamp(closureMps / (BarShare * maxClosingMps), 0f, 1f) : 0f;

        public static float LimitTick => 1f / BarShare;

        public static float SilhouetteScale(float rangeM) => 8600f / Math.Max(rangeM, 40f);

        public static float SilhouetteFade(float scale) => Scalar.Clamp(1f - (scale - 110f) / 150f, 0f, 1f);

        public static float RibbonAt(float rangeM) => 1f - Scalar.Clamp(rangeM, 0f, RibbonM) / RibbonM;

        public static void Directors(float relX, float relY, out float up, out float down, out float left, out float right)
        {
            up = relY < 0f ? -relY : 0f;
            down = relY > 0f ? relY : 0f;
            left = relX > 0f ? relX : 0f;
            right = relX < 0f ? -relX : 0f;
        }
    }
}
