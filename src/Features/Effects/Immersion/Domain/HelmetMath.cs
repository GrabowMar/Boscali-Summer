using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Immersion.Domain
{
    internal static class HelmetMath
    {
        public const float DefaultCurvature = .55f;

        public const float DefaultReflection = 1f;

        public static float Sanitize(float value, float fallback) =>
            Scalar.IsFinite(value) ? Scalar.Clamp01(value) : fallback;

        public static float ElectroTint(float sunElevationDeg, float sunFacing01, float ambient01)
        {
            float elevation = VisorMath.SunVisor(sunElevationDeg);
            float facing = Scalar.Clamp01(sunFacing01);
            float ambient = Scalar.Clamp01(ambient01);
            return Scalar.Clamp01(elevation * (.45f + .55f * facing) * (.35f + .65f * ambient));
        }
    }
}
