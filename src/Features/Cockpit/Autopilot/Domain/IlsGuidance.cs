using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Autopilot.Domain
{
    internal static class IlsGuidance
    {
        public const float DefaultSlope = 5f;
        public const float MinSlope = 3f;
        public const float MaxSlope = 8f;
        public const float LocFullScaleDeg = 2.5f;

        public static float ClampSlope(float degrees)
        {
            if (float.IsNaN(degrees) || float.IsInfinity(degrees)) return DefaultSlope;
            return degrees < MinSlope ? MinSlope : degrees > MaxSlope ? MaxSlope : degrees;
        }

        public static float LocalizerDegrees(float crossTrack, float alongTrack)
        {
            float along = alongTrack < 30f ? 30f : alongTrack;
            return (float)(Math.Atan2(crossTrack, along) * (180.0 / Math.PI));
        }

        public static float GlideslopeErrorDegrees(float height, float alongTrack, float slopeDegrees)
        {
            float along = alongTrack < 30f ? 30f : alongTrack;
            float actual = (float)(Math.Atan2(height, along) * (180.0 / Math.PI));
            return actual - slopeDegrees;
        }

        public const float AutolandSlope = 0.06f;
        public static readonly float AutolandSlopeDegrees = (float)(Math.Atan(AutolandSlope) * (180.0 / Math.PI));

        public const float FlareSeconds = 5f;

        public static float ManualTarget(float approachMps, float landingMps, float radarAlt) =>
            radarAlt >= 150f ? approachMps : radarAlt <= 20f ? landingMps : landingMps + (approachMps - landingMps) * (radarAlt - 20f) / 130f;

        public static ApproachStage ManualStage(bool onGround, float locDegrees, float distanceM, float touchdownSeconds)
        {
            if (onGround) return ApproachStage.Rollout;
            if (touchdownSeconds < FlareSeconds && distanceM < 1500f) return ApproachStage.Flare;
            return Math.Abs(locDegrees) > LocFullScaleDeg || distanceM > 10000f ? ApproachStage.Intercept : ApproachStage.Glide;
        }
    }
}
