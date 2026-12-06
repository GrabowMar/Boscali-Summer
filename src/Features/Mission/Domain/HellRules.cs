using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Mission.Domain;

internal enum HellTheme : byte { Scouts, Iron, Skyfire, Horde }

internal static class HellControl
{
    internal const float CaptureSeconds = 18f, AbandonSeconds = 60f, ReclaimSeconds = 12f;

    internal static float Advance(float progress, int attackers, int defenders, float seconds)
    {
        if (!float.IsFinite(seconds) || seconds <= 0f) return progress;
        float rate = attackers > defenders ? 1f / CaptureSeconds : -1f / ReclaimSeconds;
        return Math.Max(0f, Math.Min(1f, progress + rate * Math.Min(seconds, 2f)));
    }

    internal static bool Lost(bool controlled, int attackers, int defenders, float abandonedFor, float progress) =>
        controlled && ((defenders > attackers && progress <= 0f) || (attackers == 0 && abandonedFor >= AbandonSeconds));
}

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
    public const float EntryHeight = 45f;
    public const float DimensionRadius = 14000f;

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

    public static HellTheme Theme(int index) => (HellTheme)(Math.Max(index, 0) % 4);

    private static int Lap(int index) => Math.Max(index, 0) / 4;

    public static int Size(int index) => Math.Min(MaxWave, BaseSize[(int)Theme(index)] + 2 * Lap(index));

    public static int AirSize(int index) => Theme(index) == HellTheme.Scouts ? 0 : BaseAir[(int)Theme(index)] + Lap(index) / 2;

    public static int ToSpawn(int index, int alive) => Math.Max(0, Math.Min(Size(index), MaxAlive - alive));

    public static int AirToSpawn(int index, int airborne) => Math.Max(0, Math.Min(AirSize(index), MaxAir - airborne));

    public static float Delay(int index) => WaveSeconds + (Theme(index) == HellTheme.Horde ? BreatherSeconds : 0f);

    public static float InvasionDelay(int index, int heldBases, int brokenAnchors) =>
        Math.Max(18f, Delay(index) - Math.Min(heldBases, 4) * 4f + Math.Max(0, brokenAnchors) * 10f);

    public static int InvasionToSpawn(int index, int alive, int heldBases, int brokenAnchors) =>
        Math.Max(0, Math.Min(MaxAlive - alive, Math.Min(MaxWave, Size(index) + Math.Min(4, Math.Max(0, heldBases)) * 2) - Math.Max(0, brokenAnchors) * 2));

    public static bool EnteredRift(float previousHeight, float height, float across, float radius) =>
        previousHeight > EntryHeight && height <= EntryHeight && height >= -10f &&
        previousHeight - height < 500f && across < radius * 0.9f;

    public static bool DimensionWon(int brokenAnchors) => brokenAnchors >= Anchors;

    public static float CorruptionWeight(float distance, float height, float radius)
    {
        if (!float.IsFinite(distance) || !float.IsFinite(height) || !float.IsFinite(radius) || radius <= 0f) return 0f;
        return (1f - Scalar.SmoothStep(0f, 1f, (Math.Max(0f, distance) / radius - .55f) / .85f)) * (1f - Scalar.SmoothStep(0f, 1f, (Math.Abs(height) - 250f) / 1350f));
    }

    public static float GateScale(int waves) => Math.Min(MaxGateScale, 1f + 0.12f * Math.Max(waves, 0));

    public static string[] Roster(HellTheme theme) => Keys[(int)theme];

    public static string[] AirRoster(HellTheme theme) => AirNames[(int)theme];

    public static string Banner(int index) => "WAVE " + (index + 1) + " · " + Theme(index).ToString().ToUpperInvariant();

    public static bool Crossed(float wasAlong, float along, float across, float radius) =>
        across <= radius && (wasAlong > 0f) != (along > 0f) && Math.Abs(along - wasAlong) < 500f;
}
