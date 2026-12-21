using System;

namespace BoscaliSummer.Core.Effects.Immersion;

using Math = System.Math;

// Pure rules behind the GPU contrail field: when a jet forms a trail (Schmidt-Appleman), how long it lasts (ice
// saturation), the wake it rides (vortex spacing and sink rate) and the slot/segment layout. No Unity types, so the
// test runner covers it. The look itself (aging, spread, twin tubes, light) lives in the Boscali/Contrail shader.
internal static class ContrailMath
{
    // One slot per contrail; a slot is a ring of self-contained quads, one per segment, written once. After the rings
    // sit one live head quad per slot (newest point to the exhaust), rewritten every frame so the trail start never steps.
    internal const int MaxSlots = 32;
    internal const int SegmentsPerSlot = 480;
    internal const int VertsPerSegment = 4;
    internal const int HeadBase = MaxSlots * SegmentsPerSlot * VertsPerSegment;
    internal const int MaxVertices = HeadBase + MaxSlots * VertsPerSegment;
    internal const float FastestInterval = 0.25f;
    internal const float SlowestInterval = 0.4f;
    // A segment is overwritten after SegmentsPerSlot emissions, so no trail may outlive the ring at the fastest rate.
    internal const float MaxLifetime = 115f;
    internal const float Reach = 42000f;
    internal const float FarFadeStart = 30000f;

    // Shared with Vapour.
    internal const float NearFadeStart = 3f;
    internal const float NearFadeEnd = 25f;

    // Schmidt-Appleman inputs: kerosene water emission index, cp of air, water/air molar mass ratio, fuel heat, efficiency.
    private const float WaterIndex = 1.25f;
    private const float AirCp = 1004f;
    private const float Epsilon = 0.622f;
    private const float FuelHeat = 43.2e6f;
    private const float Efficiency = 0.3f;
    // A slightly cold standard day, so moist air forms trails from about 7.5 km and dry air from about 9 km.
    internal const float IsaOffsetK = -6f;
    // No air forms a trail below this with IsaOffsetK (saturated air starts at ~7.4 km), so lower jets are skipped.
    internal const float MinAltitude = 6500f;

    internal static float Clamp01(float value)
    {
        if (!(value > 0f)) return 0f;
        return value > 1f ? 1f : value;
    }

    internal static float Clamp(float value, float min, float max)
    {
        if (!(value > min)) return min;
        return value > max ? max : value;
    }

    internal static float Smooth01(float value)
    {
        float t = Clamp01(value);
        return t * t * (3f - 2f * t);
    }

    // Aircraft width is the preferred wingspan; fall back to the unit radius when a modded airframe leaves it unset.
    internal static float NormalizeSpan(float width, float maxRadius)
    {
        float span = width > 2f && width < 200f ? width : maxRadius * 2f;
        if (float.IsNaN(span) || float.IsInfinity(span) || span <= 0f) return 14f;
        return Clamp(span, 6f, 75f);
    }

    internal static float NearFade(float distance)
    {
        if (!(distance > NearFadeStart)) return 0f;
        return Smooth01((distance - NearFadeStart) / (NearFadeEnd - NearFadeStart));
    }

    internal static void RingPush(ref int start, ref int count, int maxCount, int capacity, out int writeIndex)
    {
        if (capacity <= 0 || maxCount <= 0) { writeIndex = 0; return; }
        int limit = maxCount < capacity ? maxCount : capacity;
        while (count >= limit)
        {
            start = (start + 1) % capacity;
            count--;
        }
        writeIndex = (start + count) % capacity;
        count++;
    }

    // ISA temperature (K) with the gameplay offset; isothermal above the tropopause.
    internal static float AirTemperature(float altitude)
    {
        float h = Clamp(Finite(altitude), 0f, 20000f);
        return (h < 11000f ? 288.15f - 0.0065f * h : 216.65f) + IsaOffsetK;
    }

    internal static float AirPressure(float altitude)
    {
        float h = Clamp(Finite(altitude), 0f, 20000f);
        if (h < 11000f) return 101325f * (float)Math.Pow(1f - h / 44330.8f, 5.25588f);
        return 22632f * (float)Math.Exp(-(h - 11000f) / 6341.6f);
    }

    // Saturation vapour pressure (Pa) over water and over ice (Alduchov-Eskridge Magnus fits).
    internal static float SaturationWater(float kelvin)
    {
        float c = Clamp(kelvin - 273.15f, -90f, 50f);
        return 610.94f * (float)Math.Exp(17.625f * c / (c + 243.04f));
    }

    internal static float SaturationIce(float kelvin)
    {
        float c = Clamp(kelvin - 273.15f, -90f, 10f);
        return 611.21f * (float)Math.Exp(22.587f * c / (c + 273.86f));
    }

    // Slope G (Pa/K) of the exhaust-air mixing line.
    internal static float MixingSlope(float pressure) =>
        WaterIndex * AirCp * Math.Max(0f, pressure) / (Epsilon * FuelHeat * (1f - Efficiency));

    // Temperature (K) where the mixing line touches the water saturation curve: de_w/dT = G (Newton on ln of the slope).
    internal static float TangentTemperature(float g)
    {
        if (!(g > 1e-4f)) return 150f;
        double lnG = Math.Log(g), c = -40.0;
        for (int i = 0; i < 8; i++)
        {
            double k = c + 243.04;
            double f = 14.7776 + 17.625 * c / k - 2.0 * Math.Log(k) - lnG;
            double df = 4283.6 / (k * k) - 2.0 / k;
            c = Math.Max(-120.0, Math.Min(40.0, c - f / df));
        }
        return (float)(c + 273.15);
    }

    // How far (K) the mixed plume overshoots water saturation; above zero the exhaust condenses into a contrail.
    // The mixing line runs from ambient towards the hot exhaust, so in air warmer than the tangent point its
    // closest approach to saturation is the ambient point itself.
    internal static float FormationMargin(float altitude, float rhWater)
    {
        float t = AirTemperature(altitude);
        float g = MixingSlope(AirPressure(altitude));
        if (!(g > 1e-4f)) return -100f;
        float touch = Math.Max(TangentTemperature(g), t);
        float excess = Clamp01(Finite(rhWater)) * SaturationWater(t) + g * (touch - t) - SaturationWater(touch);
        return excess / g;
    }

    internal static float Formation01(float marginK) => Smooth01(marginK / 2.5f);

    internal static float IceSaturation(float altitude, float rhWater)
    {
        float t = AirTemperature(altitude);
        return Clamp01(Finite(rhWater)) * SaturationWater(t) / SaturationIce(t);
    }

    // Seconds a trail stays visible: short in dry air, persistent and spreading once the air is saturated over ice.
    internal static float Lifetime(float rhIce)
    {
        float s = Clamp(Finite(rhIce), 0f, 2f);
        if (s < 1f) return 8f + 67f * s * s * s;
        return Math.Min(MaxLifetime, 75f + 40f * Clamp01((s - 1f) / 0.3f));
    }

    // Relative humidity over water at cruise level from the weather under it; the stratosphere dries out.
    internal static float CruiseHumidity(float cover01, float rain01, float altitude)
    {
        float rh = 0.22f + 0.58f * Clamp01(Finite(cover01)) + 0.25f * Clamp01(Finite(rain01));
        float dry = Smooth01((Finite(altitude) - 11500f) / 3500f);
        return Clamp(rh, 0.05f, 1f) * (1f - 0.75f * dry);
    }

    // Wingtip vortex spacing for elliptic loading.
    internal static float VortexSpacing(float span) => 0.7853982f * NormalizeSpan(span, span * 0.5f);

    // Initial descent speed (m/s) of the vortex pair: circulation W/(rho V b0) over 2 pi b0.
    internal static float SinkRate(float massKg, float density, float speed, float span)
    {
        float b0 = VortexSpacing(span);
        if (!(massKg > 0f) || !(density > 0.01f) || !(speed > 20f)) return 0.6f;
        float circulation = massKg * 9.81f / (density * speed * b0);
        return Clamp(circulation / (6.2831853f * b0), 0.15f, 4f);
    }

    internal static float EmitInterval(float quality)
    {
        float q = Clamp01((Finite(quality) - 0.5f) * 2f);
        return SlowestInterval + (FastestInterval - SlowestInterval) * q;
    }

    internal static int SlotBudget(float quality) =>
        20 + (int)(12f * Clamp01((Finite(quality) - 0.5f) * 2f) + 0.5f);

    // A gap in time or space between two trail points starts a new run instead of bridging it with one long quad.
    internal static bool IsBreak(float gapSeconds, float gapMeters, float speed, float interval)
    {
        if (!(gapSeconds >= 0f) || gapSeconds > 4f * Math.Max(interval, 0.05f) + 0.25f) return true;
        float expected = Math.Max(20f, Finite(speed)) * Math.Max(gapSeconds, interval);
        return !(gapMeters <= 3f * expected + 50f);
    }

    internal static float SlotScore(float strength, float distance, bool own)
    {
        float s = Clamp01(strength);
        if (s <= 0f) return 0f;
        float d = Math.Max(0f, Finite(distance));
        return s * (own ? 4f : 1f) / (1f + d / 2000f);
    }

    internal static float HorizonDipDeg(float altitudeMeters)
    {
        if (!(altitudeMeters > 0f) || float.IsNaN(altitudeMeters) || float.IsInfinity(altitudeMeters)) return 0f;
        return (float)(Math.Sqrt(2.0 * altitudeMeters / 6371000.0) * (180.0 / Math.PI));
    }

    // Sunset ramp keyed to sun elevation at contrail altitude (+15 white -> +5 cream -> +1.5 orange -> -0.75 rose -> -2.25 deep red -> -3.5 blue-grey).
    internal static void SunColorAtContrail(float sunElevationDeg, out float r, out float g, out float b)
    {
        if (float.IsNaN(sunElevationDeg)) sunElevationDeg = 15f;
        if (sunElevationDeg >= 15f) { r = 1f; g = 1f; b = 1f; return; }
        if (sunElevationDeg >= 5f) { LerpColor(sunElevationDeg, 5f, 15f, 1f, 0.91f, 0.72f, 1f, 1f, 1f, out r, out g, out b); return; }
        if (sunElevationDeg >= 1.5f) { LerpColor(sunElevationDeg, 1.5f, 5f, 1f, 0.58f, 0.25f, 1f, 0.91f, 0.72f, out r, out g, out b); return; }
        if (sunElevationDeg >= -0.75f) { LerpColor(sunElevationDeg, -0.75f, 1.5f, 0.95f, 0.43f, 0.48f, 1f, 0.58f, 0.25f, out r, out g, out b); return; }
        if (sunElevationDeg >= -2.25f) { LerpColor(sunElevationDeg, -2.25f, -0.75f, 0.76f, 0.23f, 0.14f, 0.95f, 0.43f, 0.48f, out r, out g, out b); return; }
        if (sunElevationDeg >= -3.5f) { LerpColor(sunElevationDeg, -3.5f, -2.25f, 0.22f, 0.27f, 0.36f, 0.76f, 0.23f, 0.14f, out r, out g, out b); return; }
        r = 0.22f; g = 0.27f; b = 0.36f;
    }

    // Floor on the sun's intensity at contrail height around sunset, when the game dims its sun for the ground.
    internal static float TwilightLift(float sunElevationDeg)
    {
        if (float.IsNaN(sunElevationDeg) || sunElevationDeg <= -3.5f || sunElevationDeg >= 10f) return 0f;
        float up = Smooth01((sunElevationDeg + 3.5f) / 2.0f);
        float down = 1f - Smooth01((sunElevationDeg - 4f) / 6f);
        return 0.9f * up * down;
    }

    // Cool silhouette during dusk only; fade back to zero below -5 deg so night/no-sun uses real dark ambient.
    internal static float SilhouetteMix(float sunElevationDeg)
    {
        if (float.IsNaN(sunElevationDeg)) return 0f;
        return Smooth01((-2.25f - sunElevationDeg) / 1.25f) * (1f - Smooth01((-5f - sunElevationDeg) / 4f));
    }

    private static void LerpColor(float x, float x0, float x1, float r0, float g0, float b0,
        float r1, float g1, float b1, out float r, out float g, out float b)
    {
        float t = Clamp01((x - x0) / (x1 - x0));
        r = r0 + (r1 - r0) * t;
        g = g0 + (g1 - g0) * t;
        b = b0 + (b1 - b0) * t;
    }

    private static float Finite(float value) => float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
}
