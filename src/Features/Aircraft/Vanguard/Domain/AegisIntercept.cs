using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal struct AegisThreat
    {
        public Vector3 RelativePosition;
        public Vector3 RelativeVelocity;
        public Vector3 MissileVelocity;
        public bool TrackingHost;
        public bool EnemyFaction;
        public bool AlreadyEngaged;
    }

    internal static class AegisIntercept
    {
        public const string DisplayName = "AEGIS";
        public const float MaxRange = 6000f;
        public const float FireCooldown = 0.5f;
        public const float HeldGap = 0.15f;
        public const float NoticeCooldown = 1.5f;
        public const float MinUnguidedClosing = 50f;
        public const float MaxUnguidedAngle = 15f;
        public const float MinKillDamage = 500f;
        public const float DefenceLifetime = 8f;

        public static bool IsHeadingAtHost(in AegisThreat threat, out float distance)
        {
            distance = threat.RelativePosition.magnitude;
            if (distance < 1f || distance > MaxRange) return false;
            Vector3 dirToMissile = threat.RelativePosition / distance;
            float closing = -Vector3.Dot(dirToMissile, threat.RelativeVelocity);
            if (threat.TrackingHost) return closing > 0f;
            if (!threat.EnemyFaction || closing < MinUnguidedClosing) return false;
            float speedSq = threat.MissileVelocity.sqrMagnitude;
            if (speedSq < 1f) return false;
            float angle = Vector3.Angle(threat.MissileVelocity, -dirToMissile);
            return angle <= MaxUnguidedAngle;
        }

        public static int PickClosest(AegisThreat[] candidates, int count, bool allowEngagedFallback)
        {
            int bestFree = -1;
            float bestFreeDist = float.MaxValue;
            int bestEngaged = -1;
            float bestEngagedDist = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                if (!IsHeadingAtHost(in candidates[i], out float dist)) continue;
                if (!candidates[i].AlreadyEngaged)
                {
                    if (dist < bestFreeDist) { bestFreeDist = dist; bestFree = i; }
                }
                else if (allowEngagedFallback && dist < bestEngagedDist)
                {
                    bestEngagedDist = dist;
                    bestEngaged = i;
                }
            }
            return bestFree >= 0 ? bestFree : bestEngaged;
        }

        public static bool IsHeld(float now, float lastSeen) => lastSeen >= 0f && now - lastSeen < HeldGap;
    }
}
