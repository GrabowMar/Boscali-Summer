namespace BoscaliSummer.Core.Math;

/// <summary>
/// Pure maths for sun glare and sky tint: sunlight colour through the air by elevation and altitude, and how much terrain,
/// cockpit or objects hide the disc.
/// </summary>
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

    public const float SkyDepthThreshold = 0.9995f;

    public static float ScreenFade(float u, float v)
    {
        if (!Scalar.IsFinite(u) || !Scalar.IsFinite(v)) return 0f;
        float outside = System.Math.Max(System.Math.Abs(u - 0.5f), System.Math.Abs(v - 0.5f)) - 0.5f;
        return 1f - Scalar.SmoothStep(0f, 0.5f, outside);
    }

    public static float Linear01Depth(float rawDepth, float near, float far, bool reversedZ)
    {
        if (!Scalar.IsFinite(rawDepth) || !Scalar.IsFinite(near) || !Scalar.IsFinite(far) || near <= 0f || far <= near)
            return 1f;
        float d = Scalar.Clamp01(rawDepth);
        float r = far / near;
        float denom = reversedZ ? (r - 1f) * d + 1f : (1f - r) * d + r;
        return denom > 1e-6f ? Scalar.Clamp01(1f / denom) : 1f;
    }

    public static float OpenFraction(float[] rawDepths, int count, float near, float far, bool reversedZ,
        float skyThreshold = SkyDepthThreshold)
    {
        if (rawDepths == null || count <= 0) return 1f;
        int n = System.Math.Min(count, rawDepths.Length);
        if (n <= 0) return 1f;
        int open = 0;
        for (int i = 0; i < n; i++)
            if (Linear01Depth(rawDepths[i], near, far, reversedZ) >= skyThreshold) open++;
        return open / (float)n;
    }

    public static void PatchScaleBias(float u, float v, float halfU, float halfV, float rtScaleX, float rtScaleY,
        bool topLeftOrigin, out float sx, out float sy, out float bx, out float by)
    {
        float hu = Scalar.IsFinite(halfU) ? Scalar.Clamp(halfU, 0.0005f, 0.25f) : 0.005f;
        float hv = Scalar.IsFinite(halfV) ? Scalar.Clamp(halfV, 0.0005f, 0.25f) : 0.005f;
        float cu = Scalar.IsFinite(u) ? Scalar.Clamp(u, hu, 1f - hu) : 0.5f;
        float cv = Scalar.IsFinite(v) ? Scalar.Clamp(v, hv, 1f - hv) : 0.5f;
        float rx = Scalar.IsFinite(rtScaleX) && rtScaleX > 0f ? rtScaleX : 1f;
        float ry = Scalar.IsFinite(rtScaleY) && rtScaleY > 0f ? rtScaleY : 1f;
        float u0 = cu - hu;
        float v0 = topLeftOrigin ? 1f - cv - hv : cv - hv;
        sx = 2f * hu * rx;
        sy = 2f * hv * ry;
        bx = u0 * rx;
        by = v0 * ry;
    }

    public static float CombineOcclusion(bool terrainBlocked, bool bodyBlocked, bool onScreen,
        bool worldFresh, float worldOpen, bool cockpitExpected, bool cockpitFresh, float cockpitOpen)
    {
        if (terrainBlocked) return 0f;
        float gpu = 1f;
        bool haveGpu = false;
        if (worldFresh)
        {
            gpu = System.Math.Min(gpu, Scalar.Clamp01(worldOpen));
            haveGpu = true;
        }
        if (cockpitExpected && cockpitFresh)
        {
            gpu = System.Math.Min(gpu, Scalar.Clamp01(cockpitOpen));
            haveGpu = true;
        }
        if (haveGpu)
        {
            if (!onScreen && bodyBlocked) return 0f;
            if (cockpitExpected && !cockpitFresh && bodyBlocked) return 0f;
            return gpu;
        }
        return bodyBlocked ? 0f : 1f;
    }
}
