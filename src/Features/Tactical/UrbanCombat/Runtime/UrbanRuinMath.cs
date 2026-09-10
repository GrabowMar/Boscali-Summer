using System;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal static class UrbanRuinMath
    {
        public const int StageIntact = 0;
        public const int StageScarred = 1;
        public const int StageRavaged = 2;

        public const float ScarredAt = 0.35f;
        public const float RavagedAt = 0.75f;

        public static int DamageStage(float damageFraction)
        {
            if (damageFraction >= RavagedAt) return StageRavaged;
            if (damageFraction >= ScarredAt) return StageScarred;
            return StageIntact;
        }

        public static float DamageFraction(float maxHp, float currentHp)
        {
            if (maxHp <= 0f) return 0f;
            return Math.Clamp(1f - currentHp / maxHp, 0f, 1f);
        }
    }
}
