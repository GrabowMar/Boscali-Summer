namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class SeductionRule
    {
        public const float Range = 6000f;
        public const float ChancePerCheck = 0.3f;

        public static bool IsRadarSeeker(string seekerType) => seekerType == "ARH" || seekerType == "SARH";

        public static bool Seduces(string seekerType, float decoyRange, float roll) =>
            IsRadarSeeker(seekerType) && decoyRange <= Range && roll < ChancePerCheck;

        public const float TowedRange = 3000f;
        internal static float TowedRearChance = 0.35f;
        internal static float TowedFrontChance = 0.12f;

        public static bool SeducesTowed(string seekerType, float range, float aspect, float roll) =>
            IsRadarSeeker(seekerType) && range <= TowedRange && roll < (aspect < 0f ? TowedRearChance : TowedFrontChance);
    }
}
