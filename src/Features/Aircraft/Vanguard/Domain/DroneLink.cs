using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class DroneLink
    {
        public const float FullRangeM = 12000f, MaxRangeM = 40000f;

        public const float ForwardDeg = 8f, StareDeg = 25f;

        public static float Quality(float rangeM, float scale = 1f) => Mathf.Clamp01((MaxRangeM * scale - rangeM) / ((MaxRangeM - FullRangeM) * scale));

        public static bool InRange(float rangeM, float scale = 1f) => rangeM < MaxRangeM * scale;

        public static int Bars(float quality) => quality <= 0f ? 0 : Mathf.Clamp(Mathf.CeilToInt(quality * 5f), 1, 5);

        public static string Type(VanguardRole role)
        {
            switch (role)
            {
                case VanguardRole.Decoy: return "MALD-X";
                case VanguardRole.Jammer: return "MALD-J";
                case VanguardRole.Drone: return "REMORA";
                case VanguardRole.Glider: return "HAWC-X";
                case VanguardRole.Sentinel: return "GLAIVE-2A";
                case VanguardRole.Gunship: return "GLAIVE-2S";
                case VanguardRole.Scout: return "KESTREL";
                case VanguardRole.Lander: return "HAMILCAR";
                default: return "VANGUARD";
            }
        }

        public static string Job(VanguardRole role)
        {
            switch (role)
            {
                case VanguardRole.Decoy: return "BAIT";
                case VanguardRole.Jammer: return "SHADOW";
                case VanguardRole.Drone: return "ARCHER";
                case VanguardRole.Glider: return "SKIP";
                case VanguardRole.Sentinel: return "SENTINEL";
                case VanguardRole.Gunship: return "SPECTRE";
                case VanguardRole.Scout: return "SPOTTER";
                case VanguardRole.Lander: return "FREIGHT";
                default: return "";
            }
        }

        public static string Callsign(VanguardRole role, int ordinal) => Type(role) + " " + Mathf.Max(1, ordinal);

        public static string Callsign(string jsonKey, VanguardRole role, int ordinal) =>
            jsonKey == VanguardKeys.Manta ? "MANTA " + Mathf.Max(1, ordinal) : Callsign(role, ordinal);

        public static float Bearing(Vector3 from, Vector3 to)
        {
            float deg = Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;
            return deg < 0f ? deg + 360f : deg;
        }

        public static float HorizonLift(float elevationDeg, float fovDeg) =>
            Mathf.Tan(-elevationDeg * Mathf.Deg2Rad) / Mathf.Tan(Mathf.Max(fovDeg, 0.1f) * 0.5f * Mathf.Deg2Rad);

        public static string Grid(float x, float z) => Digits(x) + " " + Digits(z);

        private static string Digits(float metres) => (((int)Mathf.Floor(metres / 10f) % 10000 + 10000) % 10000).ToString("0000");

        public static int LatencyMs(float quality) => Mathf.RoundToInt(40f + (1f - Mathf.Clamp01(quality)) * 560f);

        public static string Clock(float seconds)
        {
            int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        }
    }
}
