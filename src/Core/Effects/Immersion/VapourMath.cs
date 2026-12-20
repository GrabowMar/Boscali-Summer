using System;

namespace BoscaliSummer.Core.Effects.Immersion;

// Pure aerodynamic-condensation curves. No Unity types so the offline runner can cover them.
internal static class VapourMath
{
    internal const int NodeRingCapacity = 96;
    internal const int MaxPackedTrails = 48;
    internal const int VertsPerNode = 6;
    internal const int IndicesPerSegment = 24;
    internal const int ConeRings = 6;
    internal const int ConeSegments = 16;
    internal const int MaxConeCrafts = 16;
    internal const int ConeVerts = ConeRings * (ConeSegments + 1);
    internal const int ConeIndices = (ConeRings - 1) * ConeSegments * 6;
    internal const int RibbonMaxVertices = MaxPackedTrails * NodeRingCapacity * VertsPerNode;
    internal const int RibbonMaxIndices = MaxPackedTrails * (NodeRingCapacity - 1) * IndicesPerSegment;
    internal const int MaxVertices = RibbonMaxVertices + MaxConeCrafts * ConeVerts;
    internal const int MaxIndices = RibbonMaxIndices + MaxConeCrafts * ConeIndices;
    internal const int MaxDetachedTrails = 32;

    internal const float Reach = 4500f;
    internal const float SheetLifetime = 0.55f;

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

    // Shared humidity gate: moist air plus thicker low-altitude air condenses more readily.
    internal static float CondensationGate(float humidity01, float altitude)
    {
        float h = float.IsNaN(humidity01) ? 0f : humidity01;
        float moist = Clamp01((h - 0.15f) / 0.70f);
        float thin = 0.25f + 0.75f * Clamp01((12000f - altitude) / 9000f);
        return moist * thin;
    }

    // Expansion-fan cloud: onset above critical Mach, peak just below Mach 1, gone as supersonic flow settles.
    internal static float ConeStrength(float mach)
    {
        const float low = 0.84f, peak = 0.99f, high = 1.18f;
        if (!(mach > low) || mach >= high) return 0f;
        if (mach < peak) return Smooth01((mach - low) / (peak - low));
        return 1f - Smooth01((mach - peak) / (high - peak));
    }

    internal static float TipStrength(float loadFactor, float speed)
    {
        float load = float.IsNaN(loadFactor) ? 1f : loadFactor;
        return Smooth01((load - 1.4f) / 2.8f) * Smooth01((speed - 45f) / 55f);
    }

    internal static float SheetStrength(float loadFactor, float alphaDeg, float speed)
    {
        float load = float.IsNaN(loadFactor) ? 1f : loadFactor;
        float alpha = float.IsNaN(alphaDeg) ? 0f : System.Math.Abs(alphaDeg);
        float byLoad = Smooth01((load - 3.0f) / 3.2f);
        float byAlpha = 0.70f * Smooth01((alpha - 9f) / 14f);
        float lift = byLoad > byAlpha ? byLoad : byAlpha;
        return lift * Smooth01((speed - 65f) / 85f);
    }

    internal static float Onset(float current, float target, float dt, float attackSeconds, float releaseSeconds)
    {
        float from = float.IsNaN(current) ? 0f : Clamp01(current);
        float to = float.IsNaN(target) ? 0f : Clamp01(target);
        if (!(dt > 0f)) return from;
        float tau = to > from ? attackSeconds : releaseSeconds;
        if (!(tau > 0.0001f)) return to;
        float blend = 1f - (float)System.Math.Exp(-dt / tau);
        return from + (to - from) * blend;
    }

    // Damp load spikes from teleports or replication jitter without lagging sustained pulls.
    internal static float SmoothLoad(float current, float target, float dt)
    {
        float from = float.IsNaN(current) ? 0f : current;
        float to = float.IsNaN(target) ? from : target;
        if (!(dt > 0f)) return from;
        float blend = 1f - (float)System.Math.Exp(-dt / 0.10f);
        return from + (to - from) * blend;
    }

    internal static float TipLifetime(float span)
    {
        return Clamp(1.3f + span * 0.012f, 1.4f, 2.2f);
    }

    internal static float NodeSpacing(float span, float distance, float qualityScale)
    {
        float q = Clamp(qualityScale, 0.5f, 1f);
        float qualityFactor = 1.5f - 0.5f * q;
        float baseSpacing = Clamp(span * 0.16f, 5.5f, 13f);
        float d = float.IsNaN(distance) || distance < 0f ? 0f : distance;
        float distanceFactor = 1f + 0.9f * Clamp01((d - 800f) / 3500f);
        return baseSpacing * distanceFactor * qualityFactor;
    }

    internal static int TrackedBudget(float qualityScale)
    {
        float q = Clamp(qualityScale, 0.5f, 1f);
        return 6 + (int)(6f * Clamp01((q - 0.5f) * 2f) + 0.5f);
    }

    internal static int NodeCapacity(float qualityScale)
    {
        float q = Clamp(qualityScale, 0.5f, 1f);
        return 48 + (int)(48f * Clamp01((q - 0.5f) * 2f) + 0.5f);
    }

    internal static float SelectionScore(float strength, float distance, bool active)
    {
        float s = Clamp01(strength);
        if (s <= 0f) return 0f;
        float d = float.IsNaN(distance) || distance < 0f ? 0f : distance;
        return s * (active ? 1.15f : 1f) / (1f + d / 1400f);
    }

    internal static float TipCoreWidth(float span, float age01)
    {
        float u = Clamp01(age01);
        return 0.28f + (0.55f + span * 0.008f) * (float)System.Math.Pow(u, 0.55);
    }

    internal static float TipVeilWidth(float span, float age01)
    {
        float u = Clamp01(age01);
        return 0.55f + (1.4f + span * 0.014f) * (float)System.Math.Pow(u, 0.55);
    }

    internal static float SheetCoreWidth(float age01)
    {
        return 0.35f + 1.15f * (float)System.Math.Pow(Clamp01(age01), 0.5);
    }

    internal static float SheetVeilWidth(float age01)
    {
        return 0.80f + 2.6f * (float)System.Math.Pow(Clamp01(age01), 0.5);
    }

    internal static float TipDensity(float age01)
    {
        if (!(age01 > 0f) || age01 >= 1f) return 0f;
        return Smooth01(age01 / 0.025f) * (float)System.Math.Pow(1f - age01, 1.5f);
    }

    internal static float SheetDensity(float age01)
    {
        if (!(age01 > 0f) || age01 >= 1f) return 0f;
        return Smooth01(age01 / 0.10f) * (float)System.Math.Pow(1f - age01, 1.15f);
    }

    internal static float HeadFade(bool emitting, float stoppedFor)
    {
        if (emitting || !(stoppedFor > 0.20f)) return 1f;
        return 1f - Smooth01((stoppedFor - 0.20f) / 0.70f);
    }

    // Taper only the detached head tip when emission stops so older nodes finish fading naturally over their lifetime.
    internal static float HeadTipFade(int indexFromOldest, int nodeCount, float headFade)
    {
        if (nodeCount <= 1 || headFade >= 1f) return 1f;
        int fromHead = (nodeCount - 1) - indexFromOldest;
        if (fromHead >= 2) return 1f;
        float h = Clamp01(headFade);
        return fromHead <= 0 ? h : 0.5f + 0.5f * h;
    }

    internal static float TailFade(int indexFromOldest, int nodeCount)
    {
        if (nodeCount <= 3 || indexFromOldest >= 3) return 1f;
        if (indexFromOldest <= 0) return 0f;
        return indexFromOldest / 3f;
    }

    internal static float FarFade(float distance)
    {
        if (!(distance > Reach - 1200f)) return 1f;
        return 1f - Smooth01((distance - (Reach - 1200f)) / 1200f);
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

    internal static float ConeBaseRadius(float span, float length)
    {
        float radius = Clamp(span * 0.30f, 2.2f, System.Math.Max(2.2f, length * 0.55f));
        return float.IsNaN(radius) || float.IsInfinity(radius) ? 2.2f : radius;
    }

    internal static float VortexSink(float age, float span)
    {
        if (!(age > 0f)) return 0f;
        return System.Math.Min(4f, age * 0.15f * Clamp(span / 30f, 0.5f, 1.5f));
    }

    internal static bool FitsBuffer(int usedVerts, int addVerts, int usedIndices, int addIndices) =>
        usedVerts >= 0 && addVerts >= 0 && usedIndices >= 0 && addIndices >= 0 &&
        (long)usedVerts + addVerts <= MaxVertices &&
        (long)usedIndices + addIndices <= MaxIndices;

    // Coherent wingtip wriggle: neighbouring emissions move together, older parts drift further.
    internal static void Wobble(float birthTime, float age, float phase, float span,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;
        if (!(age > 0f) || float.IsNaN(age) || float.IsInfinity(age)) return;
        if (float.IsNaN(birthTime) || float.IsInfinity(birthTime)) birthTime = 0f;
        if (float.IsNaN(phase) || float.IsInfinity(phase)) phase = 0f;
        if (float.IsNaN(span) || float.IsInfinity(span) || span <= 0f) span = 14f;
        float amp = (0.004f * span + 0.16f) * (float)System.Math.Pow(age, 1.25);
        float first = birthTime * 0.9f + phase + age * 0.45f;
        float second = birthTime * 2.1f + phase * 2.3f + 1.7f;
        x = amp * ((float)System.Math.Sin(first) + 0.30f * (float)System.Math.Sin(second));
        z = amp * ((float)System.Math.Cos(birthTime * 0.75f + phase * 0.6f + age * 0.38f) +
                   0.24f * (float)System.Math.Sin(birthTime * 1.7f + phase * 1.9f + 2.1f));
        y = amp * 0.30f * (float)System.Math.Sin(birthTime * 0.55f + phase * 1.1f + 1.1f);
    }
}
