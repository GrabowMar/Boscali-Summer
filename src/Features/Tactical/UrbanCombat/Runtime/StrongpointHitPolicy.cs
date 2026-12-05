using System;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal static class StrongpointHitPolicy
    {
        internal const float BaseHitPoints = 100f;

        internal const float MinHealthMultiplier = 2.5f;
        internal const float MaxHealthMultiplier = 4.5f;
        internal const float AreaScale = 1500f;

        internal const float CarrierFloor = 5f;

        internal static float HealthMultiplier(float roofArea)
        {
            if (roofArea <= 0f) return MinHealthMultiplier;
            float t = Math.Clamp(roofArea / AreaScale, 0f, 1f);
            return MinHealthMultiplier + (MaxHealthMultiplier - MinHealthMultiplier) * t;
        }

        internal static float StrongpointHitPoints(float baseHp, float roofArea)
        {
            float hp = baseHp > 0f ? baseHp : BaseHitPoints;
            return Math.Max(hp, hp * HealthMultiplier(roofArea));
        }

        internal static float RestoreHitPoints(float currentHp, float maxStrongpointHp, float baseHp)
        {
            float targetMax = baseHp > 0f ? baseHp : BaseHitPoints;
            if (maxStrongpointHp <= 0f) return Math.Clamp(currentHp, 1f, targetMax);
            float scaled = currentHp * (targetMax / maxStrongpointHp);
            return Math.Clamp(scaled, 1f, targetMax);
        }

        internal static float DamageFraction(float currentHp, float maxHp) =>
            maxHp <= 0f ? 1f : Math.Clamp(1f - currentHp / maxHp, 0f, 1f);

        internal static float Fraction(float damage, float structure) =>
            structure <= 0f ? 1f : Math.Clamp(damage / structure, 0f, 1f);

        internal static float CarrierHitPoints(float fraction) =>
            Math.Max(CarrierFloor, BaseHitPoints * (1f - Math.Clamp(fraction, 0f, 1f)));

        internal static int DugoutStage(float hitPoints) =>
            hitPoints > 75f ? 0 : hitPoints > 50f ? 1 : hitPoints > 25f ? 2 : 3;
    }
}
