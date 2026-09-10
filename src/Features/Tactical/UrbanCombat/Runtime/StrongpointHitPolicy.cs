using System;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal static class StrongpointHitPolicy
    {
        internal const float BombPower = 4.64f;

        internal const float LightWarheadPower = 3.7f;

        internal const float MinBlastPower = 0.5f;

        internal const float OverkillPower = 20f;

        internal const float BaseHitPoints = 100f;

        internal const float AreaPerStructure = 250f;
        internal const float MinStructure = 3f;
        internal const float MaxStructure = 8f;

        internal const float CarrierFloor = 5f;

        internal enum Verdict
        {
            Ignore,
            Count,
            Final,
            Overkill
        }

        internal static float HitWeight(float blastPower)
        {
            if (blastPower < MinBlastPower) return 0f;
            float ratio = blastPower / BombPower;
            float weight = ratio * ratio;
            return blastPower < LightWarheadPower ? weight * 0.5f : weight;
        }

        internal static float Structure(float roofArea)
        {
            float units = roofArea / AreaPerStructure;
            if (units < MinStructure) return MinStructure;
            if (units > MaxStructure) return MaxStructure;
            return (float)System.Math.Round(units);
        }

        internal static Verdict Decide(float damage, float structure, float blastPower)
        {
            if (blastPower >= OverkillPower) return Verdict.Overkill;
            float weight = HitWeight(blastPower);
            if (weight <= 0f) return Verdict.Ignore;
            return damage + weight >= structure ? Verdict.Final : Verdict.Count;
        }

        internal static float Fraction(float damage, float structure) =>
            structure <= 0f ? 1f : Math.Clamp(damage / structure, 0f, 1f);

        internal static float SteppedHitPoints(float fraction, float maxHp = BaseHitPoints) =>
            Math.Max(0f, maxHp * (1f - Math.Clamp(fraction, 0f, 1f)));

        internal static float CarrierHitPoints(float fraction) =>
            Math.Max(CarrierFloor, BaseHitPoints * (1f - Math.Clamp(fraction, 0f, 1f)));

        internal static int DugoutStage(float hitPoints) =>
            hitPoints > 75f ? 0 : hitPoints > 50f ? 1 : hitPoints > 25f ? 2 : 3;
    }
}
