using UnityEngine;

namespace BoscaliSummer.Features.CombatAdjust.Domain
{
    internal enum MoverClass { Static, Ground, Ship, Air }

    internal static class TrackFog
    {
        public const float LiveSeconds = 4f;

        public static float StaleAge(float secondsSinceReport) => Mathf.Max(0f, secondsSinceReport - LiveSeconds);

        public static float Radius(MoverClass c, float ageSeconds, float scale)
        {
            if (c == MoverClass.Static || ageSeconds <= 0f || scale <= 0f) return 0f;
            float rate = c == MoverClass.Air ? 30f : c == MoverClass.Ship ? 5f : 3f;
            float cap = c == MoverClass.Air ? 1000f : 600f;
            return Mathf.Min(cap, rate * ageSeconds * scale);
        }

        public static Vector3 Drift(uint id, float reportTime, float now, float radius, bool surface)
        {
            if (radius <= 0f) return Vector3.zero;
            uint seed = Seeded.Hash(id, (uint)Mathf.RoundToInt(reportTime * 10f), 0xF06u);
            float t = now - reportTime;
            float w1 = Omega(seed, 1), w2 = Omega(seed, 2), w3 = Omega(seed, 3);
            float angle = Seeded.Roll01(seed, 0, 4) * 2f * Mathf.PI
                + 0.8f * Mathf.Sin(w1 * t + Phase(seed, 5))
                + 0.4f * Mathf.Sin(w2 * t + Phase(seed, 6));
            float length = radius * (0.6f + 0.4f * Mathf.Sin(w3 * t + Phase(seed, 7)));
            if (surface) return new Vector3(Mathf.Cos(angle) * length, 0f, Mathf.Sin(angle) * length);
            float h = length * 0.95f;
            return new Vector3(Mathf.Cos(angle) * h, length * 0.3f * Mathf.Sin(w2 * t + Phase(seed, 8)), Mathf.Sin(angle) * h);
        }

        public static bool Expired(MoverClass c, float ageSeconds, float expirySeconds, bool engaged)
        {
            if (c == MoverClass.Static || expirySeconds <= 0f || engaged) return false;
            return ageSeconds > (c == MoverClass.Air ? expirySeconds / 3f : expirySeconds);
        }

        private static float Omega(uint seed, uint salt) => 2f * Mathf.PI / Seeded.Range(seed, salt, 1, 90f, 150f);
        private static float Phase(uint seed, uint salt) => Seeded.Roll01(seed, salt, 2) * 2f * Mathf.PI;
    }
}
