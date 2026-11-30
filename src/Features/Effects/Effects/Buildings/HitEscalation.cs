using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Effects.Buildings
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

        internal const float SmokingWear = 1.5f, BurningWear = 4f, CriticalWear = 7f;
        internal const float GunWearPerRound = 0.02f, GunWearCap = 2f;
        internal const float NearMetres = 800f, MidMetres = 2500f, FarMetres = 8000f;
        internal const float HotRuinSeconds = 120f, WarmRuinSeconds = 600f, ColdRuinSeconds = 1200f, ReplayRuinAge = 600f;

        // Distance tier of the camera to an event: 0 near, 1 mid, 2 far, 3 beyond effects.
        internal static int Tier(float distance) =>
            distance < NearMetres ? 0 : distance < MidMetres ? 1 : distance < FarMetres ? 2 : 3;

        internal static float TierCount(int tier) => tier <= 0 ? 1f : tier == 1 ? 0.6f : tier == 2 ? 0.3f : 0f;

        internal static float TierSize(int tier) => tier <= 0 ? 1f : tier == 1 ? 1.6f : tier == 2 ? 2.5f : 0f;

        // The game's own falloff: TakeShockwave's scale is 25000 / max(distance / power, 1)^3.
        internal static float ShockDamage(float blastEffectScale, float blastPower) =>
            Math.Max(0f, blastPower) * (float)Math.Cbrt(Scalar.Clamp(blastEffectScale / 25000f, 0f, 1f));

        internal static float BlastRadius(float yield) => Math.Min(20f * (float)Math.Cbrt(Math.Max(0f, yield)), 150f);

        internal static float BlastDamage(float yield, float distance)
        {
            float power = (float)Math.Cbrt(Math.Max(0f, yield));
            return power <= 0f ? 0f : power / Math.Max(Math.Max(0f, distance) / power, 1f);
        }

        internal static float GunWear(int rounds, float soFar) =>
            Scalar.Clamp(rounds * GunWearPerRound, 0f, Math.Max(0f, GunWearCap - soFar));

        internal static int Stage(float wear) =>
            wear >= CriticalWear ? 4 : wear >= BurningWear ? 3 : wear >= SmokingWear ? 2 : wear > 0f ? 1 : 0;

        internal static float RuinPuffsPerTick(float age) =>
            age < HotRuinSeconds ? 2f : age < WarmRuinSeconds ? 1f : age < ColdRuinSeconds ? 0.5f : 0f;

        internal static float DecalDrawDistance(float size) => Scalar.Clamp(size * 300f, 300f, 4000f);

        internal static float CollapseHold(float height) => Scalar.Clamp(0.3f + 0.01f * height, 0.35f, 0.8f);

        internal static float CollapseFall(float height) => Scalar.Clamp(1.6f + 0.035f * height, 1.8f, 4.5f);

        internal static float SoundDelay(float distance) => Math.Max(0f, distance) / 343f;
    }
}
