using UnityEngine;

namespace BoscaliSummer.Features.CombatAdjust.Domain
{
    internal enum Fault { None, DudFuse, SeekerFail }

    internal static class MissileFaults
    {
        private const uint Salt = 0xFA17u;

        public static Fault Roll(uint missileId, float failChance, bool fusable = true)
        {
            float r = Seeded.Roll01(missileId, Salt, 1);
            if (r >= failChance) return Fault.None;
            return fusable && r < failChance * 0.5f ? Fault.DudFuse : Fault.SeekerFail;
        }

        public static float FailDelay(uint missileId) => Seeded.Range(missileId, Salt, 2, 1f, 4f);

        public static float FailRadius(float secondsSinceFail) => Mathf.Clamp(15f * secondsSinceFail, 0f, 400f);
    }
}
