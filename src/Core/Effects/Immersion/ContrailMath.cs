using System;

namespace BoscaliSummer.Core.Effects.Immersion;

// Pure curves and budgets behind the contrail ribbon field. No Unity types so the test runner can cover them.
internal static class ContrailMath
{
    internal const float FloorAlt = 7500f;
    internal const float FullAlt = 9000f;
    internal const float CeilingAlt = 16000f;
    internal const float CeilingFadeStart = 15000f;
    internal const float Reach = 40000f;
    internal const float FarFadeStart = 30000f;
    internal const float NearFadeStart = 3f;
    internal const float NearFadeEnd = 25f;
    internal const float MinScreenPixels = 1.35f;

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

    internal static float Ramp(float edge0, float edge1, float value)
    {
        if (!(edge1 > edge0)) return value >= edge1 ? 1f : 0f;
        return Smooth01((value - edge0) / (edge1 - edge0));
    }

    internal static float AltitudeStrength(float altitude)
    {
        if (!(altitude > FloorAlt) || altitude >= CeilingAlt) return 0f;
        float rise = Clamp01((altitude - FloorAlt) / (FullAlt - FloorAlt));
        float top = 1f - Ramp(CeilingFadeStart, CeilingAlt, altitude);
        return rise * top;
    }

    // Aircraft width is the preferred wingspan; fall back to the unit radius when a modded airframe leaves it unset.
    internal static float NormalizeSpan(float width, float maxRadius)
    {
        float span = width > 2f && width < 200f ? width : maxRadius * 2f;
        if (float.IsNaN(span) || float.IsInfinity(span) || span <= 0f) return 14f;
        return Clamp(span, 6f, 75f);
    }

    internal static float Lifetime(float humidity01)
    {
        float wet = Clamp01((humidity01 - 0.15f) / 0.85f);
        return 72f + 36f * wet;
    }

    internal static float DensityCore(float age01)
    {
        if (!(age01 > 0f) || age01 >= 1f) return 0f;
        return Smooth01(age01 / 0.012f) * (float)System.Math.Pow(1f - age01, 1.8f);
    }

    internal static float DensityVeil(float age01)
    {
        if (!(age01 > 0f) || age01 >= 1f) return 0f;
        return Smooth01(age01 / 0.05f) * (float)System.Math.Pow(1f - age01, 1.25f);
    }

    internal static float Width(float span, bool veil, float age01)
    {
        span = NormalizeSpan(span, span * 0.5f);
        float u = Clamp01(age01);
        if (veil)
        {
            float start = Clamp(span * 0.095f, 1.4f, 5.8f);
            float end = Clamp(span * 0.46f, 6.5f, 28f);
            return start + (end - start) * (float)System.Math.Pow(u, 0.45f);
        }
        float coreStart = Clamp(span * 0.060f, 0.9f, 3.8f);
        float coreEnd = Clamp(span * 0.16f, 2.4f, 9.5f);
        return coreStart + (coreEnd - coreStart) * (float)System.Math.Pow(u, 0.55f);
    }

    internal static float Spacing(float span, float distance, float qualityScale)
    {
        span = NormalizeSpan(span, span * 0.5f);
        float q = Clamp(qualityScale, 0.5f, 1f);
        float qualityFactor = 1.5f - 0.5f * q;
        float baseSpacing = Clamp(span * 1.1f, 40f, 72f);
        float d = float.IsNaN(distance) || distance < 0f ? 0f : distance;
        float distanceFactor = 1f + 0.8f * Clamp01((d - 1200f) / 30000f);
        return baseSpacing * distanceFactor * qualityFactor;
    }

    internal static int EmitterBudget(float qualityScale)
    {
        float q = Clamp(qualityScale, 0.5f, 1f);
        return 12 + (int)(12f * Clamp01((q - 0.5f) * 2f) + 0.5f);
    }

    internal static int NodeCapacity(float qualityScale)
    {
        float q = Clamp(qualityScale, 0.5f, 1f);
        return 128 + (int)(128f * Clamp01((q - 0.5f) * 2f) + 0.5f);
    }

    internal static float TailKeep(float distance)
    {
        if (!(distance > 10000f)) return 1f;
        return 1f - 0.38f * Clamp01((distance - 10000f) / 30000f);
    }

    internal static float HeadFade(bool emitting, float stoppedFor)
    {
        if (emitting || !(stoppedFor > 0.5f)) return 1f;
        return 1f - Smooth01((stoppedFor - 0.5f) / 1.5f);
    }

    internal static float NearFade(float distance)
    {
        if (!(distance > NearFadeStart)) return 0f;
        return Smooth01((distance - NearFadeStart) / (NearFadeEnd - NearFadeStart));
    }

    internal static float FarFade(float distance)
    {
        if (!(distance > FarFadeStart)) return 1f;
        return 1f - Smooth01((distance - FarFadeStart) / (Reach - FarFadeStart));
    }

    internal static float MinWidth(float naturalWidth, float pixelWorld, float minPixels, out float alphaScale)
    {
        if (!(naturalWidth > 0.0001f))
        {
            alphaScale = 0f;
            return 0f;
        }
        if (!(pixelWorld > 0.000001f) || !(minPixels > 0f))
        {
            alphaScale = 1f;
            return naturalWidth;
        }
        float floor = pixelWorld * minPixels;
        if (naturalWidth >= floor)
        {
            alphaScale = 1f;
            return naturalWidth;
        }
        alphaScale = Clamp((float)System.Math.Sqrt(naturalWidth / floor), 0.15f, 1f);
        return floor;
    }

    internal static float SelectionScore(float strength, float distance, bool active)
    {
        float s = Clamp01(strength);
        if (s <= 0f) return 0f;
        float d = float.IsNaN(distance) || distance < 0f ? 0f : distance;
        return s * (active ? 1.12f : 1f) / (1f + d / 1500f);
    }

    internal static float Sink(float ageSeconds, float span)
    {
        if (!(ageSeconds > 0f)) return 0f;
        span = NormalizeSpan(span, span * 0.5f);
        float factor = Clamp(span / 40f, 0.35f, 1.6f);
        return System.Math.Min(130f, ageSeconds * 0.9f * factor);
    }

    // Smooth birth-time noise so neighbouring nodes curve together as the plume ages.
    internal static void Turbulence(float birthTime, float age, float phase, float span,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;
        if (!(age > 0f) || float.IsNaN(age) || float.IsInfinity(age)) return;
        if (float.IsNaN(birthTime) || float.IsInfinity(birthTime)) birthTime = 0f;
        if (float.IsNaN(phase) || float.IsInfinity(phase)) phase = 0f;
        span = NormalizeSpan(span, span * 0.5f);
        float amp = (0.010f * span + 0.18f) * (float)System.Math.Pow(age, 0.9);
        float first = birthTime * 0.17f + phase + age * 0.035f;
        float second = birthTime * 0.41f + phase * 2.3f + 1.7f;
        x = amp * ((float)System.Math.Sin(first) + 0.42f * (float)System.Math.Sin(second));
        z = amp * ((float)System.Math.Cos(birthTime * 0.14f + phase * 0.6f + age * 0.03f) +
                   0.35f * (float)System.Math.Sin(birthTime * 0.33f + phase * 1.7f + 2.1f));
        y = amp * 0.42f * (float)System.Math.Sin(birthTime * 0.11f + phase * 1.1f + 1.1f);
    }

    internal static float TailFade(int indexFromOldest, int nodeCount)
    {
        if (nodeCount <= 3 || indexFromOldest >= 3) return 1f;
        if (indexFromOldest <= 0) return 0f;
        return indexFromOldest / 3f;
    }
}
