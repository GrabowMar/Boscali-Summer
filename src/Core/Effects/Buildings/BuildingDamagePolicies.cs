using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Buildings;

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

    internal const float SmokingWear = 1.5f, BurningWear = 4f, CriticalWear = 7f;
    internal const float GunWearPerRound = 0.02f, GunWearCap = 2f;
    internal const float NearMetres = 800f, MidMetres = 2500f, FarMetres = 8000f;
    internal const float HotRuinSeconds = 120f, WarmRuinSeconds = 600f, ColdRuinSeconds = 1200f, ReplayRuinAge = 600f;

    internal static bool ShouldCount(float lastHitAt, float now) =>
        now - lastHitAt >= DebounceSeconds;

    internal static float BreachSize(float blastPower)
    {
        float size = MinBreachSize + System.Math.Max(0f, blastPower) * 1.2f;
        return Scalar.Clamp(size, MinBreachSize, MaxBreachSize);
    }

    internal static float GroundScarDiameter(float footprintX, float footprintZ) =>
        Scalar.Clamp(System.Math.Max(footprintX, footprintZ) * GroundScarGrowth, MinGroundScar, MaxGroundScar);

    internal static float TreeRowAshDiameter(float footprintX, float footprintZ) =>
        Scalar.Clamp(System.Math.Max(footprintX, footprintZ) * 0.9f, MinTreeRowAsh, MaxTreeRowAsh);

    internal static int Tier(float distance) =>
        distance < NearMetres ? 0 : distance < MidMetres ? 1 : distance < FarMetres ? 2 : 3;

    internal static float TierCount(int tier) => tier <= 0 ? 1f : tier == 1 ? 0.6f : tier == 2 ? 0.3f : 0f;

    internal static float TierSize(int tier) => tier <= 0 ? 1f : tier == 1 ? 1.6f : tier == 2 ? 2.5f : 0f;

    internal static float ShockDamage(float blastEffectScale, float blastPower) =>
        System.Math.Max(0f, blastPower) * (float)System.Math.Cbrt(Scalar.Clamp(blastEffectScale / 25000f, 0f, 1f));

    internal static float BlastRadius(float yield) => System.Math.Min(20f * (float)System.Math.Cbrt(System.Math.Max(0f, yield)), 150f);

    internal static float BlastDamage(float yield, float distance)
    {
        float power = (float)System.Math.Cbrt(System.Math.Max(0f, yield));
        return power <= 0f ? 0f : power / System.Math.Max(System.Math.Max(0f, distance) / power, 1f);
    }

    internal static float GunWear(int rounds, float soFar) =>
        Scalar.Clamp(rounds * GunWearPerRound, 0f, System.Math.Max(0f, GunWearCap - soFar));

    internal static int Stage(float wear) =>
        wear >= CriticalWear ? 4 : wear >= BurningWear ? 3 : wear >= SmokingWear ? 2 : wear > 0f ? 1 : 0;

    internal static float RuinPuffsPerTick(float age) =>
        age < HotRuinSeconds ? 2f : age < WarmRuinSeconds ? 1f : age < ColdRuinSeconds ? 0.5f : 0f;

    internal static float DecalDrawDistance(float size) => Scalar.Clamp(size * 300f, 300f, 4000f);

    internal static float CollapseHold(float height) => Scalar.Clamp(0.3f + 0.01f * height, 0.35f, 0.8f);

    internal static float CollapseFall(float height) => Scalar.Clamp(1.6f + 0.035f * height, 1.8f, 4.5f);

    internal static float SoundDelay(float distance) => System.Math.Max(0f, distance) / 343f;
}

internal static class ImpactScorchPolicy
{
    internal const float MinimumSize = 5f;
    internal const float MaximumSize = 22f;

    internal static float DecalSize(float blastYield)
    {
        float size = MinimumSize + System.Math.Max(0f, blastYield) * 0.85f;
        return Scalar.Clamp(size, MinimumSize, MaximumSize);
    }

    internal static int DecalCount(float blastYield) => blastYield >= 6f ? 3 : blastYield >= 0.75f ? 2 : 1;

    internal static float TangentJitter(uint seed) => UnitSigned(seed);

    internal static float BitangentJitter(uint seed) => UnitSigned(seed ^ 0x9e3779b9u);

    internal static float RollDegrees(uint seed) =>
        Deterministic.UnitFloat(seed ^ 0x85ebca6bu) * 360f;

    internal static float JitterOffset(float size, float unitSigned) => unitSigned * size * 0.25f;

    private static float UnitSigned(uint hash) => Deterministic.UnitFloat(hash) * 2f - 1f;
}
