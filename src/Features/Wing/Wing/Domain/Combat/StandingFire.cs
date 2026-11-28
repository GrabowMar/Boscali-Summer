using BoscaliSummer.Features.Wing.Domain.Ai;
namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal enum StandingMode : byte { None, Cover, Opportunity }

    internal static class StandingFire
    {
        public static float CheckSeconds = 0.5f, FireSeconds = 4f;

        public static StandingMode Decide(TargetPolicy targets, out DoctrineAllow allow)
        {
            allow = WingDoctrineRules.StandingAllow(targets);
            if (targets == TargetPolicy.Cover) return StandingMode.Cover;
            return allow == DoctrineAllow.None ? StandingMode.None : StandingMode.Opportunity;
        }

        public static bool Saturated(int committed, int inFlight, float attacksNeeded) =>
            committed + inFlight >= System.Math.Max(1f, attacksNeeded);

        public static bool Allows(DoctrineAllow allow, bool air) =>
            allow == DoctrineAllow.AirAndGround || (air ? allow == DoctrineAllow.AirOnly : allow == DoctrineAllow.GroundOnly);

        public static bool InEnvelope(float range, float minRange, float maxRange, float targetAlt, float minAlt, float maxAlt,
            float offBoresightDeg, float maxOffBoresightDeg, float ownSpeed, float minOwnSpeed)
        {
            if (maxRange > 0f && range > maxRange) return false;
            if (range < minRange) return false;
            float floor = maxRange > 0f ? minAlt * range / maxRange : minAlt;
            if (targetAlt < floor || targetAlt > maxAlt || ownSpeed < minOwnSpeed) return false;
            return offBoresightDeg < maxOffBoresightDeg;
        }
    }

    internal sealed class FireCadence
    {
        private float check, sinceShot = float.MaxValue;

        public bool Due(float dt, float intervalScale = 1f)
        {
            check += dt;
            if (sinceShot < float.MaxValue) sinceShot += dt;
            if (check < StandingFire.CheckSeconds - 1e-4f) return false;
            check = 0f;
            return sinceShot >= StandingFire.FireSeconds * intervalScale - 1e-4f;
        }

        public void Fired() => sinceShot = 0f;
    }
}
