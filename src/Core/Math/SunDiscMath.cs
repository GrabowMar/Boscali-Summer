namespace BoscaliSummer.Core.Math
{
    internal static class SunDiscMath
    {
        public const float AngularRadiusDeg = 0.27f;

        public static float AirDensity(float altitudeM) => Scalar.IsFinite(altitudeM)
            ? (float)System.Math.Exp(-System.Math.Max(0.0, altitudeM) / 8400.0) : 1f;

        public static float AirMass(float elevationDeg, float altitudeM)
        {
            if (!Scalar.IsFinite(elevationDeg) || !Scalar.IsFinite(altitudeM)) return 1f;
            double h = Scalar.Clamp(elevationDeg, 0f, 90f);
            double mass = 1.0 / (System.Math.Sin(h * Scalar.Deg2Rad) + 0.50572 * System.Math.Pow(h + 6.07995, -1.6364));
            return (float)mass * AirDensity(altitudeM);
        }

        public static void Transmission(float elevationDeg, float altitudeM, out float r, out float g, out float b)
        {
            float mass = AirMass(elevationDeg, altitudeM);

            float haze = mass * (float)System.Math.Exp(-System.Math.Max(0.0, Scalar.IsFinite(altitudeM) ? altitudeM : 0f) * (1.0 / 1200.0 - 1.0 / 8400.0));
            r = (float)System.Math.Exp(-0.045 * mass - 0.045 * haze);
            g = (float)System.Math.Exp(-0.09 * mass - 0.06 * haze);
            b = (float)System.Math.Exp(-0.21 * mass - 0.07 * haze);
        }

        public static float AboveHorizon(float elevationDeg) =>
            Scalar.IsFinite(elevationDeg) ? Scalar.SmoothStep(-AngularRadiusDeg, AngularRadiusDeg, elevationDeg) : 0f;

        public static float ScreenFade(float u, float v)
        {
            if (!Scalar.IsFinite(u) || !Scalar.IsFinite(v)) return 0f;
            float outside = System.Math.Max(System.Math.Abs(u - 0.5f), System.Math.Abs(v - 0.5f)) - 0.5f;
            return 1f - Scalar.SmoothStep(0f, 0.5f, outside);
        }
    }
}
