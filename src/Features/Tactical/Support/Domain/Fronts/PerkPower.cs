using System;

namespace BoscaliSummer.Features.Support.Domain.Fronts
{
    internal static class PerkPower
    {
        public static int Count(int baseCount, float power, int cap = int.MaxValue) =>
            Math.Max(1, Math.Min(cap, (int)Math.Round(baseCount * Sane(power), MidpointRounding.AwayFromZero)));

        public static float Damage(float power) => Sane(power);

        public static float Cooldown(float seconds, float power)
        {
            power = Sane(power);
            return power > 1f ? seconds / power : seconds;
        }

        public static float JamFactor(float baseFactor, float power)
        {
            if (!(baseFactor < 1f)) return baseFactor;
            return Math.Clamp(1f - (1f - baseFactor) * Sane(power), 0.1f, 1f);
        }

        public static float SatCameraRadius(float radius, int birdsCovering) => radius * (1f + 0.15f * Math.Max(0, birdsCovering - 1));

        public static float SamNetDuration(float seconds, int heldEnemyNodes) => seconds * Math.Min(1.6f, 1f + 0.15f * Math.Max(0, heldEnemyNodes));

        public static float ClampOdds(float odds) => float.IsNaN(odds) ? 0.2f : Math.Clamp(odds, 0.2f, 0.95f);

        public static float SabotageOdds(float power, int liveCamps) => ClampOdds(0.7f * Sane(power) + Math.Min(0.15f, 0.05f * Math.Max(0, liveCamps)));

        public static float OverwatchRadius(float power) => 3000f * Sane(power);

        public static int OverwatchUnits(float power) => Count(4, power);

        public static float OverwatchSeconds(float power) => 60f * Sane(power);

        internal static float Sane(float power) => Math.Clamp(FrontRules.Sane(power), 0.6f, 1.5f);
    }
}
