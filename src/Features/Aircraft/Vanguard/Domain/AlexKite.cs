using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum KiteState : byte { Deploy = 0, Towed = 1, Free = 2, Gone = 3 }

    internal enum KiteCut : byte { None = 0, Pilot = 1, Snap = 2, Low = 3, Replaced = 4, Auto = 5 }

    internal enum PodPress { Launch, Cut, Swallow }

    internal static class AlexKite
    {
        public const string InfoName = "WI_VG_AleX";
        public const string MountKey = "VG_AleX_Pod";
        public const float FreeSeconds = 20f;
        public const float FreeFloor = 0.3f;
        public const float DeflectRange = 8000f;
        public const float DeflectPull = 0.4f;
        public const float SuppressSlow = 1.5f;
        public const float AiCutDelay = 1f;
        public const float AiDeployRange = 14000f;
        public const byte PipSup = 1, PipDef = 2, PipSed = 4;

        public static bool Deflects(string seekerType, float range) =>
            SeductionRule.IsRadarSeeker(seekerType) && range <= DeflectRange;

        public static Vector3 DeflectShift(Vector3 toDecoy) => toDecoy * DeflectPull;

        public static float SuppressRefund(float dt) => dt * (1f - 1f / SuppressSlow);

        public static byte PipMask(bool suppress, bool deflect, bool seduce) =>
            (byte)((suppress ? PipSup : 0) | (deflect ? PipDef : 0) | (seduce ? PipSed : 0));

        public static float FreeSpeedFactor(float secondsFree) => Mathf.Lerp(1f, FreeFloor, Mathf.Clamp01(secondsFree / FreeSeconds));

        public static bool AiCuts(int captured, float sinceFirstCapture) => captured > 0 && sinceFirstCapture >= AiCutDelay;

        public static bool AiDeploys(float threatRange) => threatRange <= AiDeployRange;

        public const float PressGap = 0.25f;

        public static bool FreshPress(float sinceLastCall, float frameSeconds) => sinceLastCall > Mathf.Max(PressGap, 2f * frameSeconds);

        public static PodPress Press(bool fresh, bool towing) => !fresh ? PodPress.Swallow : towing ? PodPress.Cut : PodPress.Launch;

        public static string PipText(byte mask) =>
            ((mask & PipSup) != 0 ? "SUP" : "---") + " " + ((mask & PipDef) != 0 ? "DEF" : "---") + " " + ((mask & PipSed) != 0 ? "SED" : "---");

        public static string StatusText(byte mask) => "KITE  " + PipText(mask);

        public static string LineDetail(float line, int captured, bool canCut)
        {
            string text = "LINE " + Mathf.RoundToInt(line) + " m";
            if (captured > 0) text += "  ·  " + captured + " ON KITE" + (canCut ? "  ·  FIRE TO CUT" : "");
            return text;
        }

        public static int Severity(byte mask, int captured) =>
            (mask & PipSed) != 0 && captured == 0 ? 2 : mask != 0 || captured > 0 ? 1 : 0;

        public static string CutText(KiteCut reason, int dragged)
        {
            string head = reason == KiteCut.Snap ? "KITE SNAPPED — OVERLOAD" : reason == KiteCut.Low ? "KITE SNAPPED — TOO LOW" : "KITE CUT";
            return dragged > 0 ? head + " — " + dragged + (dragged == 1 ? " MISSILE" : " MISSILES") + " DRAGGED" : head;
        }

        public const float ConeOpenAngle = 70f;
        public const float ConeSeconds = 0.25f;
        public const float FinPopAngle = 85f;
        public const float FinPopStart = 0.05f, FinPopEnd = 0.35f;
        public const float ReelDegPerMps = 12f;

        public static float FinPop(float age) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FinPopStart, FinPopEnd, age));

        public static float ReelSpin(float lineRate) =>
            Mathf.Abs(lineRate) < 1f ? 0f : Mathf.Clamp(lineRate, -TowedTrail.ReelSpeed * 1.5f, TowedTrail.ReelSpeed * 1.5f) * ReelDegPerMps;

        public static float Strobe(float time, bool free)
        {
            float period = free ? 0.35f : 1f;
            return time % period < 0.09f ? 1f : 0.06f;
        }

        public static float PopSign(Vector3 pivotToCentroid, Vector3 axis, Vector3 outward)
        {
            if (pivotToCentroid.sqrMagnitude < 1e-6f) return 1f;
            float plus = Vector3.Dot(Rotate(pivotToCentroid, axis, FinPopAngle), outward);
            float minus = Vector3.Dot(Rotate(pivotToCentroid, axis, -FinPopAngle), outward);
            return plus >= minus ? 1f : -1f;
        }

        internal static Vector3 Rotate(Vector3 v, Vector3 axis, float degrees)
        {
            Vector3 k = axis.normalized;
            float rad = degrees * Mathf.Deg2Rad;
            return v * Mathf.Cos(rad) + Vector3.Cross(k, v) * Mathf.Sin(rad) + k * (Vector3.Dot(k, v) * (1f - Mathf.Cos(rad)));
        }
    }
}
