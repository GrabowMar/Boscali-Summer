using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Mission.Domain;

internal enum HellTheme : byte { Scouts, Iron, Skyfire, Horde }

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
/// Numbers and pure rules of the Hell's Army event: wave size and make-up, delays, gate growth, when a pilot has flown into
/// the rift, and the turn-back at the caldera's edge.
/// </summary>
internal static class HellRules
{
    public const float FirstWaveSeconds = 3f;
    public const float WaveSeconds = 35f;
    public const float BreatherSeconds = 25f;
    public const float FalterSeconds = 15f;
    public const float StreamSeconds = 0.5f;
    public const int MaxAlive = 32;
    public const int MaxAir = 8;
    public const int MaxWave = 18;
    public const float PortalRadius = 145f;
    public const float MaxGateScale = 2.2f;
    public const int Wardens = 4;
    public const float WardenRing = 360f;
    public const int Anchors = 3;
    public const float EntryHeight = 180f;
    public const float EntryFloor = -40f;
    public const float EntryRadiusFactor = 1.15f;
    public const float DimensionRadius = 8250f;
    public const float DimensionFloor = -30f; // Lower than the lava channels at the bottom of the basin.
    public const float DimensionCeiling = 8000f;
    public const float SouthShelfZ = -DimensionRadius * .62f;

    private static readonly int[] BaseSize = { 6, 8, 6, 12 };
    private static readonly int[] BaseAir = { 0, 1, 2, 3 };

    private static readonly string[][] Keys =
    {
        new[] { "Linebreaker_IFV", "AFV8_IFV", "LightTruck1_AT", "AFV8_APC" },
        new[] { "MBT1", "MBT1", "MBT1", "6x6_1_AT", "AFV8_IFV" },
        new[] { "SPAAG1", "Truck2-MLRS", "LightTruck1_AA", "AFV8_SAM", "Truck2-MLRS" },
        new[] { "MBT1", "MBT1", "Linebreaker_IFV", "SPAAG1", "Truck2-MLRS", "6x6_1_AT", "AFV8_IFV" },
    };

    private static readonly string[][] AirNames =
    {
        Array.Empty<string>(),
        new[] { "Tarantula" },
        new[] { "Tarantula" },
        new[] { "Revoker", "Vortex", "Tarantula" },
    };

    public static readonly string[] WardenKeys = { "SPAAG1", "AFV8_SAM", "SPAAG1", "LightTruck1_AA" };

    public static HellTheme Theme(int index) => (HellTheme)(System.Math.Max(index, 0) % 4);

    private static int Lap(int index) => System.Math.Max(index, 0) / 4;

    public static int Size(int index) => System.Math.Min(MaxWave, BaseSize[(int)Theme(index)] + 2 * Lap(index));

    public static int AirSize(int index) => Theme(index) == HellTheme.Scouts ? 0 : BaseAir[(int)Theme(index)] + Lap(index) / 2;

    public static int AirToSpawn(int index, int airborne) => System.Math.Max(0, System.Math.Min(AirSize(index), MaxAir - airborne));

    public static float Delay(int index) => WaveSeconds + (Theme(index) == HellTheme.Horde ? BreatherSeconds : 0f);

    public static float InvasionDelay(int index, int heldBases, int brokenAnchors) =>
        System.Math.Max(18f, Delay(index) - System.Math.Min(heldBases, 4) * 4f + System.Math.Max(0, brokenAnchors) * 10f);

    public static int InvasionToSpawn(int index, int alive, int heldBases, int brokenAnchors) =>
        System.Math.Max(0, System.Math.Min(MaxAlive - alive, System.Math.Min(MaxWave, Size(index) + System.Math.Min(4, System.Math.Max(0, heldBases)) * 2) - System.Math.Max(0, brokenAnchors) * 2));

    public static bool EnteredRift(float height, float across, float radius) =>
        float.IsFinite(height) && float.IsFinite(across) && float.IsFinite(radius) && radius > 0f &&
        across >= 0f && across <= radius * EntryRadiusFactor &&
        height >= EntryFloor && height <= EntryHeight;

    // Crossing the rim leads to the opposite slope. A vertical breach drops the pilot
    // back above the basin, clear of the peaks and well below the ceiling.
    public static bool TryFold(float x, float y, float z, out Vec3 destination)
    {
        destination = default;
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return false;
        float distanceSq = x * x + z * z;
        bool rim = distanceSq >= DimensionRadius * DimensionRadius;
        bool vertical = y >= DimensionCeiling || y < DimensionFloor;
        if (!rim && !vertical) return false;

        float inset = DimensionRadius * .63f;
        float scale = distanceSq > inset * inset ? inset / MathF.Sqrt(distanceSq) : 1f;
        if (rim) scale = -scale;
        float height = vertical ? 2150f : System.Math.Clamp(y, 1650f, DimensionCeiling - 800f);
        destination = new Vec3(x * scale, height, z * scale);
        return true;
    }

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
        return (1f - Scalar.SmoothStep(0f, 1f, (System.Math.Max(0f, distance) / radius - .55f) / .85f)) * (1f - Scalar.SmoothStep(0f, 1f, (System.Math.Abs(height) - 250f) / 1350f));
    }

    public static float GateScale(int waves) => System.Math.Min(MaxGateScale, 1f + 0.12f * System.Math.Max(waves, 0));

    public static string[] Roster(HellTheme theme) => Keys[(int)theme];

    public static string[] AirRoster(HellTheme theme) => AirNames[(int)theme];

    public static string Banner(int index) => "WAVE " + (index + 1) + " · " + Theme(index).ToString().ToUpperInvariant();
}
