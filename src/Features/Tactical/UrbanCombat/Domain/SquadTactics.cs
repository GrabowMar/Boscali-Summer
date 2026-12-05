using System;

namespace BoscaliSummer.Features.UrbanCombat.Domain
{
    internal enum BlastReaction : byte
    {
        None = 0,
        Prone = 1,
        Thrown = 2
    }

    internal enum BattleSide : byte
    {
        Defender = 0,
        Attacker = 1
    }

    internal static class SquadTactics
    {
        public const float AssaultLine = 60f;
        public const float RunSpeed = 3.6f;
        public const float SinkAfter = 50f;
        public const float DownSeconds = 60f;

        public static int SquadSize(BattleStage stage, bool attacker)
        {
            switch (stage)
            {
                case BattleStage.Quiet: return 2;
                case BattleStage.Alert: return 4;
                case BattleStage.Firefight: return 6;
                default: return attacker ? 8 : 6;
            }
        }

        public static int MovingTeam(float time, int seed, BattleStage stage)
        {
            if (stage < BattleStage.Firefight) return -1;
            float bound = stage == BattleStage.Assault ? 5f : 8f;
            return (int)Math.Floor((time + (seed & 7)) / bound) & 1;
        }

        public static float KillRadius(float radius) => Math.Clamp(radius, 6f, 30f);

        public static float SuppressRadius(float radius) => Math.Max(25f, 3f * radius);

        public static BlastReaction React(float distance, float killRadius, float suppressRadius)
        {
            if (distance < killRadius) return BlastReaction.Thrown;
            if (distance < suppressRadius) return BlastReaction.Prone;
            return BlastReaction.None;
        }

        public static BattleSide LosingSide(float defSuppression, bool contested, float balance, int intactNests)
        {
            if (intactNests == 0 || defSuppression >= 0.5f || (contested && balance < 0.5f))
                return BattleSide.Defender;
            return BattleSide.Attacker;
        }

        public static float AttritionInterval(BattleStage stage)
        {
            switch (stage)
            {
                case BattleStage.Firefight: return 10f;
                case BattleStage.Assault: return 6f;
                default: return 0f;
            }
        }
    }
}
