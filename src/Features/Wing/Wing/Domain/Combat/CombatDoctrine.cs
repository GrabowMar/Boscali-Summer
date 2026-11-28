using System;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Tasks;

namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal enum WinchesterAction : byte { Rejoin, Rtb, Refit }

    internal enum BingoAction : byte { Rtb, Refit }

    internal static class CombatDoctrine
    {
        public static bool FollowOn(TransitionReason reason, WinchesterAction winchester, BingoAction bingo, out RecoveryIntent intent)
        {
            intent = RecoveryIntent.Rtb;
            if (reason == TransitionReason.Fuel)
            {
                intent = bingo == BingoAction.Refit ? RecoveryIntent.Refit : RecoveryIntent.Rtb;
                return true;
            }
            if (reason != TransitionReason.Winchester || winchester == WinchesterAction.Rejoin) return false;
            intent = winchester == WinchesterAction.Refit ? RecoveryIntent.Refit : RecoveryIntent.Rtb;
            return true;
        }
    }

    internal sealed class OutnumberedJudge
    {
        public static float DwellSeconds = 5f, ConfirmSeconds = 10f, RadiusMetres = 15000f;

        private float clock, refusedAt = float.NegativeInfinity;

        public bool Overridden { get; private set; }

        public static bool Outnumbered(int hostiles, int members, float ratio) =>
            ratio > 0f && members > 0 && hostiles >= ratio * members;

        public static float ThreatMinRadarAlt = 10f, ThreatMinAntiAir = 0.2f;

        public static bool IsAirThreat(bool accurate, float radarAlt, float antiAir) =>
            accurate && radarAlt > ThreatMinRadarAlt && antiAir >= ThreatMinAntiAir;

        public bool Update(int hostiles, int members, float ratio, float dt)
        {
            if (Overridden || !Outnumbered(hostiles, members, ratio))
            {
                clock = 0f;
                return false;
            }
            clock += dt;
            if (clock < DwellSeconds) return false;
            clock = 0f;
            return true;
        }

        public bool Holds(int hostiles, int members, float ratio) => !Overridden && Outnumbered(hostiles, members, ratio);

        public bool AllowEngage(int hostiles, int members, float ratio, float now)
        {
            if (!Outnumbered(hostiles, members, ratio)) return true;

            if (now >= refusedAt && now - refusedAt <= ConfirmSeconds)
            {
                Overridden = true;
                return true;
            }
            refusedAt = now;
            return false;
        }

        public void Reset()
        {
            clock = 0f;
            refusedAt = float.NegativeInfinity;
            Overridden = false;
        }

        public void Idle() => clock = 0f;
    }

    internal static class TargetSpread
    {
        public static float SaturationPenalty = 1.5f, PlayerTargetWeight = 2f, MinRange = 500f;

        public static int Capacity(float attacksNeeded) => Math.Max(1, Math.Min(4, (int)Math.Ceiling(attacksNeeded)));

        public static float Score(float opportunity, float threat, float range, float maxRange, int committed, bool playerTarget, int capacity)
        {
            float score = opportunity * (1f + threat) / Math.Max(range, MinRange);
            if (range > maxRange * 1.2f) score *= 0.5f;
            float load = committed + (playerTarget ? PlayerTargetWeight : 0f);
            return score / (1f + Math.Max(load - capacity + 1f, 0f) * SaturationPenalty);
        }
    }
}
