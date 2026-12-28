using System;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Pure rules for how hard a garrisoned city is to capture: tier from building count, defence and armour multipliers, extra
/// nests, and the floor below which capture cannot drop.
/// </summary>
internal static class SiegeMath
{
    public const int MaxTier = 3;

    private static readonly float[] TierDefense = { 1f, 2.5f, 4f, 6.5f };
    private static readonly float[] TierFloors = { 0f, 0.25f, 0.45f, 0.6f };
    private static readonly int[] TierNests = { 0, 1, 2, 3 };

    public const float DefensePerNest = 0.75f;

    public const float ArmorPerTier = 0.5f;

    public static int ComputeTier(int shellCount)
    {
        if (shellCount >= 60) return 3;
        if (shellCount >= 30) return 2;
        if (shellCount >= 10) return 1;
        return 0;
    }

    public static int GarrisonBonus(int tier) => TierNests[ClampTier(tier)];

    public static float DefenseMultiplier(int tier, int intactNests, float scale)
    {
        if (scale <= 0f) return 1f;
        float bonus = (TierDefense[ClampTier(tier)] - 1f) + Math.Max(0, intactNests) * DefensePerNest;
        return 1f + bonus * scale;
    }

    public static float ApplyDefense(float vanilla, int tier, int intactNests, float scale)
    {
        if (vanilla <= 0f) return vanilla;
        return vanilla * DefenseMultiplier(tier, intactNests, scale);
    }

    public static float SiegeFloor(int tier, int intactNests, float scale)
    {
        if (scale <= 0f || intactNests < 1) return 0f;
        return Math.Min(0.9f, TierFloors[ClampTier(tier)] * scale);
    }

    public static float SiegeFloor(int tier, int intactNests, int initialNests, float scale)
    {
        if (scale <= 0f || intactNests < 1) return 0f;
        float maxFloor = Math.Min(0.9f, TierFloors[ClampTier(tier)] * scale);
        int denom = Math.Max(1, Math.Max(initialNests, intactNests));
        return maxFloor * ((float)intactNests / denom);
    }

    public static float ArmorMultiplier(int tier, float scale)
    {
        if (scale <= 0f) return 1f;
        return 1f + ClampTier(tier) * ArmorPerTier * scale;
    }

    public static int EffectiveGarrisons(int configured, int tier, int max)
    {
        if (configured <= 0) return 0;
        return Math.Clamp(configured + GarrisonBonus(tier), 0, Math.Max(0, max));
    }

    private static int ClampTier(int tier) => Math.Clamp(tier, 0, MaxTier);
}
