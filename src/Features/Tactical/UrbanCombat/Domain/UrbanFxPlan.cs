using System;

namespace BoscaliSummer.Features.UrbanCombat.Domain
{
    internal static class UrbanFxPlan
    {
        public static float TracerHalfWidth(float distanceMeters, bool heavy)
        {
            float baseW = heavy ? 0.30f : 0.18f;
            float slope = heavy ? 0.0036f : 0.0025f;
            float maxW = heavy ? 3.2f : 2.2f;
            return Math.Clamp(Math.Max(baseW, distanceMeters * slope), baseW, maxW);
        }

        public static float FlashSize(float baseSize, float distanceMeters)
        {
            float clampedBase = Math.Max(0.2f, baseSize);
            float ceiling = Math.Max(clampedBase, 6.5f);
            float scaled = Math.Max(clampedBase, distanceMeters * 0.0055f);
            return Math.Min(scaled, ceiling);
        }

        public static void TracerColor(
            float factionR, float factionG, float factionB, bool defender,
            out float r, out float g, out float b)
        {
            // High-contrast military tracer split readable from jet altitude:
            // Defenders lean warm golden-amber / cyan-green depending on faction;
            // Attackers lean vivid crimson-orange so opposing streams read clearly across streets.
            float baseR = defender ? 0.45f : 1.00f;
            float baseG = defender ? 0.95f : 0.34f;
            float baseB = defender ? 0.62f : 0.14f;

            r = baseR * 0.72f + Math.Clamp(factionR, 0f, 1f) * 0.28f;
            g = baseG * 0.72f + Math.Clamp(factionG, 0f, 1f) * 0.28f;
            b = baseB * 0.72f + Math.Clamp(factionB, 0f, 1f) * 0.28f;

            float peak = Math.Max(r, Math.Max(g, b));
            if (peak > 1e-4f)
            {
                float boost = 1f / peak;
                r = Math.Clamp(r * boost, 0f, 1f);
                g = Math.Clamp(g * boost, 0f, 1f);
                b = Math.Clamp(b * boost, 0f, 1f);
            }
        }

        public static float MortarInterval(BattleStage stage)
        {
            switch (stage)
            {
                case BattleStage.Firefight: return 4.8f;
                case BattleStage.Assault: return 2.2f;
                default: return 0f;
            }
        }

        public static float RpgInterval(BattleStage stage)
        {
            switch (stage)
            {
                case BattleStage.Firefight: return 7.5f;
                case BattleStage.Assault: return 3.6f;
                default: return 0f;
            }
        }

        public static int BattleSmokePlumes(BattleStage stage, int tier)
        {
            int t = Math.Clamp(tier, 0, 3);
            switch (stage)
            {
                case BattleStage.Alert: return t >= 2 ? 1 : 0;
                case BattleStage.Firefight: return Math.Min(8, 3 + t);
                case BattleStage.Assault: return Math.Min(8, 5 + t);
                default: return 0;
            }
        }

        public static float HeavyBurstChance(BattleStage stage)
        {
            switch (stage)
            {
                case BattleStage.Alert: return 0.10f;
                case BattleStage.Firefight: return 0.28f;
                case BattleStage.Assault: return 0.45f;
                default: return 0f;
            }
        }
    }
}
