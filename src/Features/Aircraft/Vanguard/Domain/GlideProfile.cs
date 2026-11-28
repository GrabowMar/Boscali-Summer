using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum GlidePhase { Boost, Glide, Terminal }

    internal readonly struct GlidePlan
    {
        public readonly GlidePhase Phase;
        public readonly float Altitude;
        public readonly float Lateral;

        public GlidePlan(GlidePhase phase, float altitude, float lateral)
        {
            Phase = phase;
            Altitude = altitude;
            Lateral = lateral;
        }
    }

    internal static class GlideProfile
    {
        public const float Ceiling = 24000f;
        public const float SkipAmplitude = 3000f;
        public const float SkipPeriod = 30f;
        public const int Skips = 3;
        public const float WeaveAmplitude = 2500f;
        public const float WeavePeriod = 23f;
        public const float BoostTime = 22f;
        public const float ApexWindow = 6f;

        public const float PlasmaSpeed = 2000f;
        public const float PlasmaOffSpeed = 1900f;
        public const float PlasmaAltitude = 20000f;
        public const float NudgeReach = 30000f;

        public static float TerminalRange(float altitude) => Mathf.Max(15000f, altitude * 1.2f);

        public static GlidePlan Plan(float time, float groundRange, float altitude, float seed = 0f, bool terminal = false)
        {
            if (terminal || groundRange < TerminalRange(altitude)) return new GlidePlan(GlidePhase.Terminal, 0f, 0f);
            if (time < BoostTime) return new GlidePlan(GlidePhase.Boost, Ceiling, 0f);
            float t = time - BoostTime;

            float skip = t < Skips * SkipPeriod ? SkipAmplitude * Mathf.Sin(2f * Mathf.PI * t / SkipPeriod) : 0f;
            float w = t + seed * 17.3f;

            float fade = Mathf.Clamp01((groundRange - TerminalRange(altitude)) / 30000f);
            return new GlidePlan(GlidePhase.Glide, Ceiling + skip,
                WeaveAmplitude * fade * Mathf.Sin(2f * Mathf.PI * w / WeavePeriod));
        }

        public static float ApexAge(int skip) => BoostTime + (skip - 0.75f) * SkipPeriod;

        public static int SkipAt(float age)
        {
            for (int k = 1; k <= Skips; k++)
                if (Mathf.Abs(age - ApexAge(k)) <= ApexWindow) return k;
            return 0;
        }

        public static bool Glow(GlidePhase phase, float age, float speed, float altitude, bool glowing = false) =>
            (phase == GlidePhase.Glide && SkipAt(age) > 0) ||
            (glowing ? speed > PlasmaOffSpeed && altitude > PlasmaAltitude - 500f : speed > PlasmaSpeed && altitude > PlasmaAltitude);

        public static float SheathGlow(float speed) => Mathf.Clamp01((speed - 1500f) / 1200f);

        public static bool CanNudge(float metersFromAim) => metersFromAim <= NudgeReach;

        public static float FlapAngle(GlidePhase phase, float age)
        {
            if (phase == GlidePhase.Terminal) return 18f;
            float t = age - BoostTime;
            if (phase == GlidePhase.Boost || t >= Skips * SkipPeriod) return 0f;
            return -10f * Mathf.Sin(2f * Mathf.PI * t / SkipPeriod);
        }

        public static string ShiftText(float meters) =>
            "SHIFTED +" + (meters / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km";
    }
}
