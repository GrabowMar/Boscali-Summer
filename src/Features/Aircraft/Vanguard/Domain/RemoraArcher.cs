using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum RemoraPhase : byte { Escort, Engage, Ram }

    internal enum AirCue : byte { Missile, Locker, Designated, Nearest }

    internal static class RemoraArcher
    {
        public const int Rounds = 2;
        public const float FireRange = 12000f;
        public const float FireCone = 60f;
        public const float DefenceCone = 120f;
        public const float FireInterval = 1.5f;
        public const float LookSeconds = 6f;
        public const float DefendRange = 9000f;
        public const float GuardRange = 12000f;
        public const float AreaRange = 8000f;
        public const float LockerRange = 25000f;
        public const float AiLeash = 20000f;
        public const float SensorRange = 15000f;
        public const float SensorInterval = 2f;
        public const float ScanInterval = 0.5f;
        public const float RamFuseMin = 6f;
        public const float RamFuseMax = 12f;
        public const float RamHoming = 2500f;
        public const float HitRadius = 40f;
        public const float ElevonLimit = 35f;
        public const float LaunchTurn = 30f;
        public const int FlareBursts = 6;
        public const float FlareRange = 3000f;
        public const float FlareClosing = 80f;
        public const float FlareChance = 0.65f;
        public const float FlareInterval = 1f;

        public const int JamBursts = 3;
        public const float JamRange = 5000f;
        public const float JamChance = 0.5f;
        public const float JamInterval = 2.5f;

        public const float Boost = 2f;

        public const float RecoverSpeed = 110f, RecoveredSpeed = 200f;

        public static int Left(int firedMask) => DroneRounds.Left(firedMask, Rounds);

        public static RemoraPhase Decide(bool hasTarget, int left, bool designated, bool cueSpent, bool ramMode = false, bool gunReady = false)
        {
            if (!hasTarget) return RemoraPhase.Escort;
            if (ramMode) return RemoraPhase.Ram;
            if (left > 0 || gunReady) return RemoraPhase.Engage;
            return designated && !cueSpent ? RemoraPhase.Ram : RemoraPhase.Escort;
        }

        public static float FuseRadius(float closingSpeed, float step) =>
            Mathf.Clamp(Mathf.Max(closingSpeed, 0f) * step * 0.6f, RamFuseMin, RamFuseMax);

        public static bool HoldsForTrack(float range, float offNoseDeg, int left, bool tracked) =>
            !tracked && left > 0 && range <= FireRange && offNoseDeg <= FireCone;

        public static bool CanFire(float range, float offNoseDeg, float sinceShot, int left, bool tracked, float coneDeg) =>
            tracked && left > 0 && range <= FireRange && offNoseDeg <= coneDeg && sinceShot >= FireInterval;

        public static bool ShouldFlare(float range, float closing, int burstsLeft, float sincePop) =>
            burstsLeft > 0 && range <= FlareRange && closing >= FlareClosing && sincePop >= FlareInterval;

        public const int GunRounds = 150;
        public const float GunRange = 1500f;
        public const float GunCone = 4f;
        public const float GunInterval = 0.05f;
        public const int GunBurst = 12;
        public const float GunPause = 0.7f;
        public const float GunSpread = 0.35f;

        public static bool CanGun(bool aircraft, float range, float offDeg, int ammo, float sinceShot, int burstShots) =>
            aircraft && ammo > 0 && range <= GunRange && offDeg <= GunCone &&
            sinceShot >= (burstShots > 0 && burstShots % GunBurst == 0 ? GunPause : GunInterval);

        public static bool ShouldJam(bool radarSeeker, float range, float closing, int burstsLeft, float sinceJam) =>
            radarSeeker && burstsLeft > 0 && range <= JamRange && closing >= FlareClosing && sinceJam >= JamInterval;

        public static string Status(int ready, int capacity, RemoraPhase worst)
        {
            switch (worst)
            {
                case RemoraPhase.Ram: return "REMORA RAMMING — INBOUND";
                case RemoraPhase.Engage: return "ARCHER ENGAGING " + ready + "/" + capacity;
                default: return ready > 0 ? "ARCHER " + ready + "/" + capacity + " READY" : "REMORA WINCHESTER";
            }
        }

        public static void Elevons(float bankDeg, float rollRateDeg, out float left, out float right)
        {
            float pull = Mathf.Min(Mathf.Abs(bankDeg) * 0.22f, 14f);
            float roll = Mathf.Clamp(rollRateDeg * 0.35f, -21f, 21f);
            left = Mathf.Clamp(pull - roll, -ElevonLimit, ElevonLimit);
            right = Mathf.Clamp(pull + roll, -ElevonLimit, ElevonLimit);
        }
    }

    internal static class DroneRounds
    {
        public static int Left(int firedMask, int rounds) => rounds - BitCount(firedMask & ((1 << rounds) - 1));

        public static int Next(int firedMask, int rounds)
        {
            for (int i = 0; i < rounds; i++) if ((firedMask & (1 << i)) == 0) return i;
            return -1;
        }

        public static int PylonOf(int round) => round & 1;

        public static bool RailSpent(int firedMask, int pylon, int rounds)
        {
            for (int round = pylon; round < rounds; round += 2) if ((firedMask & (1 << round)) == 0) return false;
            return true;
        }

        public static bool HoldForResult(bool roundInFlight, float sinceRound, float lookSeconds) => roundInFlight && sinceRound < lookSeconds;

        private static int BitCount(int value)
        {
            int n = 0;
            for (; value != 0; value &= value - 1) n++;
            return n;
        }
    }
}
