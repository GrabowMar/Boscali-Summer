using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum OrcaCall : byte { Running, Set, Awake, Hit, Expired }

    internal static class OrcaSleeper
    {
        public const float AttackRadius = 2000f;
        public const float DiveRange = 1500f;
        public const float SleepDepth = -35f;
        public const float SleepSeconds = 900f;
        public const float WakeRange = 1600f;
        public const float ScanInterval = 1f;
        public const float SettleRate = 1.5f;

        public static float DropRange(float launchAltitude) => Mathf.Clamp(launchAltitude * 2.5f, 3000f, 12000f);

        public static float RestDepth(float seabedY) => Mathf.Min(-8f, Mathf.Max(SleepDepth, seabedY + 4f));

        public static bool Expired(float slept) => slept >= SleepSeconds;

        public static Vector3 Settle(Vector3 flatVelocity, float dt) => flatVelocity * Mathf.Exp(-SettleRate * dt);

        public static float RotorDegPerSec(float speed) => speed < 2f ? 0f : Mathf.Clamp(speed * 16f, 180f, 1440f);

        public static bool Bubbles(float globalY, float speed) => globalY < 0f && speed > 20f;

        public static string Line(OrcaCall call, float km)
        {
            switch (call)
            {
                case OrcaCall.Set: return "SLEEPER SET " + km.ToString("F1", CultureInfo.InvariantCulture) + " KM";
                case OrcaCall.Awake: return "SLEEPER AWAKE — RUN";
                case OrcaCall.Hit: return "ORCA HIT";
                case OrcaCall.Expired: return "SLEEPER SCUTTLED";
                default: return "ORCA IN WATER — RUN";
            }
        }
    }
}
