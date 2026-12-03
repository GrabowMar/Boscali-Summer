namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class AlexScreenProfile
    {
        public const string DisplayName = "ALE-X FLARE/ECM";
        public const string MountKey = "VG_AleX_Pod";
        public const float Lifetime = 10f;
        public const float TriggerGap = 0.18f;
        public const float EffectInterval = 0.25f;
        public const float HeatReach = 3200f;
        public const float RadarReach = 5200f;

        public static bool Covers(string seeker, float distance, float age) =>
            age >= 0f && age < Lifetime && distance >= 0f &&
            (seeker == "IR" ? distance <= HeatReach : SeductionRule.IsRadarSeeker(seeker) && distance <= RadarReach);
    }
}
