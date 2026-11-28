using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum KestrelPhase : byte { Transit, Station, Depart }

    internal static class KestrelProfile
    {
        public const float CruiseSpeed = 80f;
        public const float OrbitRadius = 800f;
        public const float OrbitHeight = 1000f;
        public const float MinAgl = 300f;
        public const float MaxDive = .2f, MaxClimb = .15f;
        public const float ClearSeconds = 2.5f;
        public const float StationSeconds = 420f;
        public const float HardCap = 900f;
        public const float DepartSeconds = 8f;
        public const float SpotRadius = 6500f;
        public const float SpotInterval = 2f;
        public const int SpotCap = 48;

        private const float Scale = GlaiveProfile.OrbitRadius / OrbitRadius;

        public static Vector3 OrbitOffset(Vector3 radial, Vector3 forward) => GlaiveProfile.OrbitOffset(radial * Scale, forward);

        public static bool Capture(float range, float agl, float age, float speed) => GlaiveProfile.Capture(range * Scale, agl, age, speed);

        public static float Throttle(float speed) => GlaiveProfile.Throttle(speed + GlaiveProfile.CruiseSpeed - CruiseSpeed);

        public static float AimHeight(float targetY, float groundY, float hereY) => Mathf.Clamp(
            Mathf.Max(targetY + OrbitHeight, groundY + MinAgl),
            hereY - GlaiveProfile.Lookahead * MaxDive, hereY + GlaiveProfile.Lookahead * MaxClimb);

        public static KestrelPhase Next(KestrelPhase phase, bool captured, float onStation, float age)
        {
            if (phase == KestrelPhase.Depart || age >= HardCap - DepartSeconds) return KestrelPhase.Depart;
            if (phase == KestrelPhase.Station) return onStation >= StationSeconds ? KestrelPhase.Depart : phase;
            return captured ? KestrelPhase.Station : phase;
        }

        public static float StationLeft(KestrelPhase phase, float onStation, float age) => phase == KestrelPhase.Depart ? 0f
            : Mathf.Max(0f, Mathf.Min(StationSeconds - (phase == KestrelPhase.Station ? onStation : 0f), HardCap - DepartSeconds - age));

        public static bool MaySpot(float flatRange, bool vehicle, bool ship) => (vehicle || ship) && flatRange <= SpotRadius;

        public static int LasePick(int current, List<float> ranges)
        {
            if (current >= 0 && current < ranges.Count) return current;
            int best = -1;
            for (int i = 0; i < ranges.Count; i++)
                if (best < 0 || ranges[i] < ranges[best]) best = i;
            return best;
        }

        private static readonly string[] OnStation = new string[(int)StationSeconds + 1];

        public static string HudText(KestrelPhase phase, float stationLeft)
        {
            if (phase == KestrelPhase.Transit) return "KESTREL INBOUND";
            if (phase == KestrelPhase.Depart) return "KESTREL OFF STATION";
            int seconds = Mathf.Clamp(Mathf.CeilToInt(stationLeft), 0, OnStation.Length - 1);
            return OnStation[seconds] ??= "KESTREL ON STATION " + seconds / 60 + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        public static string HudDetail(int spotted, string lased) =>
            "SPOT " + spotted.ToString(CultureInfo.InvariantCulture) + (lased != null ? "  LASE " + lased.ToUpperInvariant() : "");
    }
}
