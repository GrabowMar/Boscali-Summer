using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Mission.Domain;

/// <summary>
/// Capture, reclaim, and abandonment math for overworld Reality Bleed zones claimed by the Aperture incursion.
/// </summary>
internal static class HellControl
{
    internal const float CaptureSeconds = 18f, AbandonSeconds = 60f, ReclaimSeconds = 12f;

    internal static float Advance(float progress, int attackers, int defenders, float seconds)
    {
        if (!float.IsFinite(seconds) || seconds <= 0f || attackers == defenders) return progress;
        float rate = attackers > defenders ? 1f / CaptureSeconds : -1f / ReclaimSeconds;
        return System.Math.Max(0f, System.Math.Min(1f, progress + rate * System.Math.Min(seconds, 2f)));
    }

    internal static bool Lost(bool controlled, int attackers, int defenders, float abandonedFor, float progress) =>
        controlled && ((defenders > attackers && progress <= 0f) || (attackers == 0 && abandonedFor >= AbandonSeconds));
}

/// <summary>
/// Pure domain rules for the Aperture / Fold cosmic-horror incursion (85% monumental geometric cosmic horror + 15%
/// void-horror spice): 2-unit roster (Null Strider + Rift Shard), 3 Outer Resonance Pylons setting
/// Resonance Tiers 1..3, suspended aerial Aperture entry cylinder, non-Euclidean boundary distortion and antipodal fold,
/// and off-map far-pocket placement.
/// </summary>
internal static class HellRules
{
    // Streamlined 2-unit extradimensional roster (1 ground + 1 air).
    public const string GroundUnitName = "NULL STRIDER";
    public const string AirUnitName = "RIFT SHARD";
    public const string GroundUnitKey = "AFV8_IFV";
    public const string AirUnitHint = "Vortex";

    public static readonly string[] GroundDonorKeys = { "AFV8_IFV", "Linebreaker_IFV", "MBT1", "SPAAG1" };
    public static readonly string[] AirDonorHints = { "Vortex", "Revoker", "Ifrit" };
    public static readonly string[] AnchorDonorKeys = { "SPAAG1", "AFV8_SAM", "MBT1" };
    public static readonly string[] PylonDonorKeys = { "SPAAG1", "AFV8_SAM", "LightTruck1_AA", "MBT1" };

    // Overworld Breach Pulse cadence and entity budgets.
    public const float FirstWaveSeconds = 4f;
    public const float WaveSeconds = 38f;
    public const float BreatherSeconds = 20f;
    public const float FalterSeconds = 15f;
    public const float StreamSeconds = 0.6f;
    public const int MaxAlive = 20;
    public const int MaxAir = 6;
    public const int MaxWave = 10;

    // Suspended aerial Aperture (140 m AGL, 110 m radius) and 3 Outer Resonance Pylons.
    public const float ApertureAltitudeAgl = 140f;
    public const float PortalRadius = 110f;
    public const float MaxGateScale = 1.65f;
    public const int OuterPylons = 3;
    public const float OuterPylonRing = 420f;
    public const int Anchors = 3;
    public const float EntryHeight = 110f;
    public const float EntryFloor = -100f;
    public const float EntryRadiusFactor = 1.15f;

    // The Fold pocket geometry, non-Euclidean boundary distortion onset, and safe antipodal return.
    public const float DimensionRadius = 8250f;
    public const float DimensionFloor = -120f; // Local Y; with PocketBaseY = 384 m -> GlobalY = +264 m above global sea level.
    public const float DimensionCeiling = 5200f;
    public const float BoundaryOnsetRatio = 0.82f;
    public const float BoundaryFoldInsetRatio = 0.63f;
    public const float VerticalWarnFloorMargin = 180f;
    public const float VerticalWarnCeilingMargin = 600f;
    public const float FoldReturnAltitude = 1500f;
    public const float FoldReturnMinAltitude = 1250f;
    public const float FoldReturnMaxAltitude = DimensionCeiling - 900f;

    // Far-pocket off-map placement (exact multiples of FloatingOrigin.originShiftStep = 64 m).
    public const float OriginGridStep = 64f;
    public const float FarPocketMargin = 163_840f; // 2560 * 64 m beyond map edge on each axis (>= 231.7 km diagonal clearance).
    public const float PocketBaseY = 384f;         // 6 * 64 m; keeps entire Fold above infinite ocean plane (GlobalY = 0).

    // Resonance Link (Tiers 1..3) and interior escalation beats.
    public const float AnomalyPulseTier1Seconds = 32f;
    public const float AnomalyPulseTier2Seconds = 24f;
    public const float AnomalyPulseTier3Seconds = 18f;
    public const float AnomalyPulseTelegraphSeconds = 3.5f;
    public const float AnomalyPulseDurationSeconds = 2.5f;
    public const float AnomalyPulseShownAltitude = 2250f; // what the pilot's altimeter reads
    public const float AnomalyPulseSafeAltitude = AnomalyPulseShownAltitude - PocketBaseY;
    public const float AnomalyPulseCoverRadius = 260f;
    public const float ThresholdDreadSeconds = 10f;
    public const float RealityUnravelSeconds = 4f;

    /// <summary>Computes Resonance Tier (1..3) from surviving Outer Resonance Pylons (0..3) and bled airbases.</summary>
    public static int ResonanceTier(int outerPylonsAlive, int heldBases)
    {
        int pylons = System.Math.Clamp(outerPylonsAlive, 0, OuterPylons);
        int bases = System.Math.Max(0, heldBases);
        int pressure = pylons + bases;
        if (pressure >= 3) return 3;
        return pressure >= 1 ? 2 : 1;
    }

    public static float ResonanceNormalized(int tier) => ClampTier(tier) switch
    {
        1 => 0.33f,
        2 => 0.66f,
        _ => 1f,
    };

    /// <summary>Seconds between telegraphed radial Anomaly Pulses inside The Fold (32 s / 24 s / 18 s).</summary>
    public static float AnomalyPulseInterval(int tier) => ClampTier(tier) switch
    {
        1 => AnomalyPulseTier1Seconds,
        2 => AnomalyPulseTier2Seconds,
        _ => AnomalyPulseTier3Seconds,
    };

    /// <summary>Whether a rock shields a pilot from a pulse: close to it, and on the side away from where the pulse comes from.</summary>
    public static bool Covered(Vec3 pilot, Vec3 pulse, Vec3 rock, float reach)
    {
        Vec3 behind = pilot - rock;
        return behind.Length <= reach && Vec3.Dot(behind, rock - pulse) >= 0f;
    }

    /// <summary>Ambient Rift Shard patrols spawned on Fold entry for the active Resonance Tier (0 / 1 / 2).</summary>
    public static int InteriorPatrolShards(int tier) => ClampTier(tier) - 1;

    /// <summary>Null Strider defenders stationed around each Resonant Anchor plinth (1 / 2 / 3).</summary>
    public static int InteriorGuardStriders(int tier) => ClampTier(tier);

    /// <summary>Rift Shards scrambled when a Resonant Anchor shatters (1 after Anchor 1, 2 after Anchor 2).</summary>
    public static int AnchorEscalationShards(int brokenAnchors) => brokenAnchors switch
    {
        1 => 1,
        2 => 2,
        _ => 0,
    };

    public static int PulseGroundSize(int pulseIndex, int tier)
    {
        int idx = System.Math.Max(0, pulseIndex);
        int t = ClampTier(tier);
        return System.Math.Min(MaxWave, 4 + System.Math.Min(3, idx / 2) + (t - 1));
    }

    public static int PulseAirSize(int pulseIndex, int tier)
    {
        int idx = System.Math.Max(0, pulseIndex);
        int t = ClampTier(tier);
        int size = 1 + (idx >= 2 ? 1 : 0) + (t >= 3 && idx >= 4 ? 1 : 0);
        return System.Math.Min(3, size);
    }

    public static int PulseGroundToSpawn(int pulseIndex, int alive, int outerPylonsAlive, int heldBases, int brokenAnchors)
    {
        int tier = ResonanceTier(outerPylonsAlive, heldBases);
        int want = PulseGroundSize(pulseIndex, tier) - System.Math.Max(0, brokenAnchors) * 2;
        return System.Math.Max(0, System.Math.Min(MaxAlive - System.Math.Max(0, alive), want));
    }

    public static int PulseAirToSpawn(int pulseIndex, int airborne, int outerPylonsAlive, int heldBases, int brokenAnchors)
    {
        int tier = ResonanceTier(outerPylonsAlive, heldBases);
        int want = System.Math.Max(1, PulseAirSize(pulseIndex, tier) - (brokenAnchors >= 2 ? 1 : 0));
        return System.Math.Max(0, System.Math.Min(MaxAir - System.Math.Max(0, airborne), want));
    }

    public static float PulseDelay(int pulseIndex, int outerPylonsAlive, int heldBases, int brokenAnchors)
    {
        int idx = System.Math.Max(0, pulseIndex);
        int pylons = System.Math.Clamp(outerPylonsAlive, 0, OuterPylons);
        int bases = System.Math.Min(4, System.Math.Max(0, heldBases));
        int broken = System.Math.Max(0, brokenAnchors);
        float baseDelay = WaveSeconds + ((idx + 1) % 3 == 0 ? BreatherSeconds : 0f);
        float pylonSlow = (OuterPylons - pylons) * 4f;
        return System.Math.Max(20f, baseDelay - bases * 3.5f + pylonSlow + broken * 10f);
    }

    public static float InvasionDelay(int index, int heldBases, int brokenAnchors) =>
        PulseDelay(index, OuterPylons, heldBases, brokenAnchors);

    public static int InvasionToSpawn(int index, int alive, int heldBases, int brokenAnchors) =>
        PulseGroundToSpawn(index, alive, OuterPylons, heldBases, brokenAnchors);

    public static int AirToSpawn(int index, int airborne) =>
        PulseAirToSpawn(index, airborne, OuterPylons, 0, 0);

    /// <summary>Tests whether a pilot's offset relative to the Aperture center lies inside the suspended entry cylinder.</summary>
    public static bool EnteredRift(float height, float across, float radius) =>
        float.IsFinite(height) && float.IsFinite(across) && float.IsFinite(radius) && radius > 0f &&
        across >= 0f && across <= radius * EntryRadiusFactor &&
        height >= EntryFloor && height <= EntryHeight;

    /// <summary>Tests entry using world AGL altitudes for the aircraft and the suspended aerial Aperture.</summary>
    public static bool EnteredAperture(float aircraftAgl, float apertureAgl, float horizontalDistance, float radius) =>
        float.IsFinite(aircraftAgl) && float.IsFinite(apertureAgl) &&
        EnteredRift(aircraftAgl - apertureAgl, horizontalDistance, radius);

    /// <summary>Smooth 0..1 non-Euclidean boundary lensing distortion onset for r &gt; 0.82 * R or vertical rim approach.</summary>
    public static float BoundaryDistortion(float x, float y, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return 0f;
        float rNorm = MathF.Sqrt(x * x + z * z) / DimensionRadius;
        float horizontal = Scalar.SmoothStep(BoundaryOnsetRatio, 1f, rNorm);
        float low = Scalar.SmoothStep(DimensionFloor + VerticalWarnFloorMargin, DimensionFloor, y);
        float high = Scalar.SmoothStep(DimensionCeiling - VerticalWarnCeilingMargin, DimensionCeiling, y);
        return System.Math.Max(horizontal, System.Math.Max(low, high));
    }

    /// <summary>Antipodal non-Euclidean fold across The Fold's rim or vertical limits into clear mid-altitude airspace.</summary>
    public static bool TryFold(float x, float y, float z, out Vec3 destination)
    {
        destination = default;
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return false;
        float distanceSq = x * x + z * z;
        bool rim = distanceSq >= DimensionRadius * DimensionRadius;
        bool vertical = y >= DimensionCeiling || y < DimensionFloor;
        if (!rim && !vertical) return false;

        float inset = DimensionRadius * BoundaryFoldInsetRatio;
        float scale = distanceSq > inset * inset ? inset / MathF.Sqrt(distanceSq) : 1f;
        if (rim) scale = -scale;
        float height = vertical
            ? FoldReturnAltitude
            : System.Math.Clamp(y, FoldReturnMinAltitude, FoldReturnMaxAltitude);
        destination = new Vec3(x * scale, height, z * scale);
        return true;
    }

    /// <summary>
    /// Places The Fold pocket far outside playable map bounds in the opposite quadrant from the overworld Aperture,
    /// snapped to FloatingOrigin's 64 m shift step and elevated above global sea level (GlobalY = 384 m).
    /// </summary>
    public static void PickFarPocket(float mapW, float mapH, float gateX, float gateZ, float radius,
        out float cx, out float cy, out float cz)
    {
        float halfX = float.IsFinite(mapW) && mapW > 200f ? mapW * 0.5f : 40_960f;
        float halfZ = float.IsFinite(mapH) && mapH > 200f ? mapH * 0.5f : 40_960f;
        float r = float.IsFinite(radius) && radius > 0f ? radius : DimensionRadius;
        float margin = System.Math.Max(FarPocketMargin, r * 4f);
        float gx = float.IsFinite(gateX) ? gateX : 0f;
        float gz = float.IsFinite(gateZ) ? gateZ : 0f;

        float sx = gx >= 0f ? -1f : 1f;
        float sz = gz >= 0f ? -1f : 1f;
        cx = sx * SnapUp64(halfX + margin);
        cz = sz * SnapUp64(halfZ + margin);
        cy = PocketBaseY;
    }

    public static Vec3 PickFarPocket(float mapW, float mapH, float gateX, float gateZ, float radius = DimensionRadius)
    {
        PickFarPocket(mapW, mapH, gateX, gateZ, radius, out float cx, out float cy, out float cz);
        return new Vec3(cx, cy, cz);
    }

    /// <summary>Returns true when the entire pocket disc of the given radius sits strictly outside the playable map rectangle.</summary>
    public static bool IsOutsideMapBounds(float cx, float cz, float radius, float mapW, float mapH)
    {
        if (!float.IsFinite(cx) || !float.IsFinite(cz) || !float.IsFinite(radius) || radius < 0f) return false;
        if (!float.IsFinite(mapW) || !float.IsFinite(mapH) || mapW <= 0f || mapH <= 0f) return false;
        float halfX = mapW * 0.5f;
        float halfZ = mapH * 0.5f;
        return MathF.Abs(cx) - radius > halfX && MathF.Abs(cz) - radius > halfZ;
    }

    public static float SnapUp64(float value) => MathF.Ceiling(value / OriginGridStep) * OriginGridStep;

    // Legacy in-bounds corner selector retained for existing AnomalyDomainTests compatibility; Fold runtime uses PickFarPocket.
    public static void PickFarCorner(float mapW, float mapH, float gateX, float gateZ,
        IReadOnlyList<(float x, float z)> airbases, float radius, out float cx, out float cz)
    {
        float halfX = float.IsFinite(mapW) && mapW > 200f ? mapW * 0.5f : 40000f;
        float halfZ = float.IsFinite(mapH) && mapH > 200f ? mapH * 0.5f : 40000f;
        float minHalf = System.Math.Min(halfX, halfZ);
        float r = float.IsFinite(radius) && radius > 0f ? radius : DimensionRadius;
        float inset = System.Math.Clamp(r * 1.08f, minHalf * 0.2f, minHalf * 0.48f);
        float gx = float.IsFinite(gateX) ? gateX : 0f;
        float gz = float.IsFinite(gateZ) ? gateZ : 0f;

        float bestScore = float.NegativeInfinity;
        cx = halfX - inset;
        cz = halfZ - inset;

        for (int i = 0; i < 4; i++)
        {
            float sx = (i & 1) == 0 ? -1f : 1f;
            float sz = (i & 2) == 0 ? -1f : 1f;
            float x = sx * (halfX - inset);
            float z = sz * (halfZ - inset);
            float distFromGate = MathF.Sqrt((x - gx) * (x - gx) + (z - gz) * (z - gz));
            float minAirbase = float.PositiveInfinity;
            if (airbases != null)
            {
                for (int j = 0; j < airbases.Count; j++)
                {
                    (float ax, float az) = airbases[j];
                    if (!float.IsFinite(ax) || !float.IsFinite(az)) continue;
                    float d = MathF.Sqrt((x - ax) * (x - ax) + (z - az) * (z - az));
                    if (d < minAirbase) minAirbase = d;
                }
            }
            if (!float.IsFinite(minAirbase)) minAirbase = 0f;
            float score = minAirbase * 1.5f + distFromGate;
            if (score > bestScore)
            {
                bestScore = score;
                cx = x;
                cz = z;
            }
        }
    }

    public static bool DimensionWon(int brokenAnchors) => brokenAnchors >= Anchors;

    public static float CorruptionWeight(float distance, float height, float radius)
    {
        if (!float.IsFinite(distance) || !float.IsFinite(height) || !float.IsFinite(radius) || radius <= 0f) return 0f;
        return (1f - Scalar.SmoothStep(0f, 1f, (System.Math.Max(0f, distance) / radius - .55f) / .85f)) *
               (1f - Scalar.SmoothStep(0f, 1f, (System.Math.Abs(height) - 250f) / 1350f));
    }

    public static float GateScale(int pulses) => System.Math.Min(MaxGateScale, 1f + 0.08f * System.Math.Max(pulses, 0));

    public static string Banner(int pulseIndex, int resonanceTier) =>
        "BREACH PULSE " + (System.Math.Max(0, pulseIndex) + 1) + " · RESONANCE TIER " + ClampTier(resonanceTier);

    public static string Banner(int pulseIndex) => Banner(pulseIndex, 3);

    private static int ClampTier(int tier) => System.Math.Clamp(tier, 1, 3);
}
