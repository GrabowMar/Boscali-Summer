using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum GroundCue : byte { Designated, Shooter, Area }

    internal static class MantaRules
    {
        public const float Scale = 2.3f;
        public const float Mass = 1500f;
        public const float Thrust = 22200f;
        public const float BurnTime = 900f;
        public const float FuelFraction = 0.4f;
        public const float RadarSize = 0.2f;
        public const float GLimit = 9f;
        public const float TurnRate = 24f;
        public const float BlastYield = 150f;
        public const float PierceDamage = 750f;
        public const float Lifetime = 900f;
        public const int PrefabHash = 0x56474D54;

        public const int Rounds = 4;
        public const float FireRange = 9000f;
        public const float FireCone = 60f;
        public const float FireInterval = 1.5f;
        public const float LookSeconds = 10f;
        public const float ShooterRange = 20000f;
        public const float AreaRange = 4000f;
        public const float AiLeash = 25000f;
        public const int FlareBursts = 12;

        public const float SeductionRange = 9000f;
        public const float SeductionChance = 0.5f;

        public const float SensorRange = 10000f;
        public const float SensorInterval = 2f;
        public const float ScanInterval = 0.5f;

        public const float CentreX = 0.6f;
        public const float MaxGap = 14f;

        public static int Left(int firedMask) => DroneRounds.Left(firedMask, Rounds);

        public static RemoraPhase Decide(bool hasTarget, int left, bool designated)
        {
            if (!hasTarget) return RemoraPhase.Escort;
            if (left > 0) return RemoraPhase.Engage;
            return designated ? RemoraPhase.Ram : RemoraPhase.Escort;
        }

        public static bool CanFire(float range, float offNoseDeg, float sinceShot, int left, bool tracked) =>
            tracked && left > 0 && range <= FireRange && offNoseDeg <= FireCone && sinceShot >= FireInterval;

        public static bool HoldsForTrack(float range, float offNoseDeg, int left, bool tracked) =>
            !tracked && left > 0 && range <= FireRange && offNoseDeg <= FireCone;

        public static bool Seduces(string seekerType, float decoyRange, float roll) =>
            SeductionRule.IsRadarSeeker(seekerType) && decoyRange <= SeductionRange && roll < SeductionChance;

        public static string Status(int ready, int capacity, RemoraPhase worst)
        {
            switch (worst)
            {
                case RemoraPhase.Ram: return "MANTA GUIDED BOMB — INBOUND";
                case RemoraPhase.Engage: return "MANTA STRIKING " + ready + "/" + capacity;
                default: return ready > 0 ? "MANTA " + ready + "/" + capacity + " READY" : "MANTA WINCHESTER";
            }
        }

        public static int Partner(int lead, Vector3[][] sets, ICollection<int> taken)
        {
            if (lead < 0 || lead >= sets.Length || sets[lead].Length == 0 || OnCentreline(sets[lead])) return -1;
            int best = -1;
            float bestCost = float.MaxValue;
            for (int i = 0; i < sets.Length; i++)
            {
                if (i == lead || (taken != null && taken.Contains(i)) || sets[i].Length == 0 || OnCentreline(sets[i])) continue;
                float cost = 0f;
                bool reach = true;
                foreach (Vector3 point in sets[lead])
                {
                    float near = Nearest(point, sets[i]);
                    if (near > MaxGap) { reach = false; break; }
                    cost += near;
                }
                if (reach && cost < bestCost) { best = i; bestCost = cost; }
            }
            return best;
        }

        public static bool OnCentreline(Vector3[] points)
        {
            foreach (Vector3 point in points) if (Mathf.Abs(point.x) < CentreX) return true;
            return false;
        }

        private static float Nearest(Vector3 from, Vector3[] others)
        {
            float best = float.MaxValue;
            foreach (Vector3 other in others)
                if (other.x * from.x > 0f) best = Mathf.Min(best, Vector3.Distance(from, other));
            return best;
        }
    }
}
