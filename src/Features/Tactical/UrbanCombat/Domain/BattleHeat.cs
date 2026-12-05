using System;

namespace BoscaliSummer.Features.UrbanCombat.Domain
{
    internal enum BattleStage : byte
    {
        Quiet = 0,
        Alert = 1,
        Firefight = 2,
        Assault = 3
    }

    internal readonly struct HeatInputs
    {
        public readonly bool Contested;
        public readonly float ControlBalance;
        public readonly int EnemyArmor;
        public readonly int DamagedNests;
        public readonly int IntactNests;
        public readonly bool RecentLoss;
        public readonly bool RecentBlast;

        public HeatInputs(
            bool contested,
            float controlBalance,
            int enemyArmor,
            int damagedNests,
            int intactNests,
            bool recentLoss,
            bool recentBlast)
        {
            Contested = contested;
            ControlBalance = controlBalance;
            EnemyArmor = enemyArmor;
            DamagedNests = damagedNests;
            IntactNests = intactNests;
            RecentLoss = recentLoss;
            RecentBlast = recentBlast;
        }
    }

    internal static class BattleHeat
    {
        public const float RiseRate = 0.5f;
        public const float FallRate = 0.04f;

        public static float Target(in HeatInputs i)
        {
            if (i.IntactNests <= 0 && !i.Contested && i.EnemyArmor == 0)
                return 0f;

            float t = i.IntactNests > 0 ? 0.08f : 0f;
            if (i.EnemyArmor > 0)
                t += 0.25f + 0.1f * Math.Min(i.EnemyArmor, 3);
            if (i.Contested)
                t += 0.3f + 0.3f * Math.Clamp(1f - i.ControlBalance, 0f, 1f);
            t += 0.08f * Math.Min(Math.Max(0, i.DamagedNests), 3);
            if (i.RecentLoss) t += 0.2f;
            if (i.RecentBlast) t += 0.15f;
            return Math.Clamp(t, 0f, 1f);
        }

        public static float Step(float current, float target, float dt)
        {
            if (dt <= 0f) return current;
            if (target > current)
                return Math.Min(target, current + RiseRate * dt);
            if (target < current)
                return Math.Max(target, current - FallRate * dt);
            return current;
        }

        public static BattleStage StageFor(float heat)
        {
            if (heat < 0.15f) return BattleStage.Quiet;
            if (heat < 0.40f) return BattleStage.Alert;
            if (heat < 0.75f) return BattleStage.Firefight;
            return BattleStage.Assault;
        }

        public static void SquadMix(BattleStage stage, int tier, bool enemyPresent, out int defenders, out int attackers)
        {
            int t = Math.Clamp(tier, 0, 3);
            switch (stage)
            {
                case BattleStage.Quiet:
                    defenders = 1;
                    attackers = 0;
                    break;
                case BattleStage.Alert:
                    defenders = 2;
                    attackers = 0;
                    break;
                case BattleStage.Firefight:
                    defenders = Math.Min(4, 2 + t / 2);
                    attackers = Math.Min(5, enemyPresent ? 2 + t / 2 : 1);
                    break;
                default:
                    defenders = Math.Min(4, 2 + t / 2);
                    attackers = Math.Min(5, enemyPresent ? 3 + t : 2);
                    break;
            }
        }

        public static float ShotsPerSecond(BattleStage stage)
        {
            switch (stage)
            {
                case BattleStage.Quiet: return 0f;
                case BattleStage.Alert: return 0.08f;
                case BattleStage.Firefight: return 0.6f;
                default: return 1.1f;
            }
        }
    }
}
