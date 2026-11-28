using System;

namespace BoscaliSummer.Features.CockpitControls.Domain
{
    internal static class ChaffRules
    {
        public const int MinLoad = 24, MaxLoad = 96;

        public const float Interval = 0.2f;
        public const int Grouping = 2;

        public const float SalvoSeconds = 1f;

        public const float BundleSeconds = 5f;

        public static int Load(int flaresMax) => Math.Clamp(flaresMax, MinLoad, MaxLoad);

        public static bool IsRadarSeeker(string seeker) => seeker == "ARH" || seeker == "SARH";

        public const float SeduceBase = 0.15f, SeduceFullRange = 3000f, SeduceMaxRange = 8000f, SeduceTailFloor = 0.3f;

        public static float SeduceChance(float rangeM, float beam)
        {
            float near = Math.Clamp((SeduceMaxRange - rangeM) / (SeduceMaxRange - SeduceFullRange), 0f, 1f);
            float aspect = SeduceTailFloor + (1f - SeduceTailFloor) * Math.Clamp(beam, 0f, 1f);
            return SeduceBase * aspect * near;
        }

        public static bool ShouldRun(bool salvo, bool selectedAndPressed, int ammo) => ammo > 0 && (salvo || selectedAndPressed);

        public static bool NextIsChaff(int activeIndex, int stations) => stations > 0 && activeIndex == stations - 1;

        public static bool Refilled(bool rearmWasPending, bool rearmPending, int flaresBefore, int flaresNow) =>
            (rearmWasPending && !rearmPending) || flaresNow > flaresBefore;
    }
}
