using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>A base under threat is news once, and again only after it had no threat for a while.</summary>
internal sealed class BaseAlarmMemory
{
    public const float QuietSeconds = 180f;
    private readonly Dictionary<string, float> threatenedAt = new Dictionary<string, float>(StringComparer.Ordinal);

    public void Reset() => threatenedAt.Clear();

    /// <summary>Call on every poll that finds a threat at the base; true when it is worth a warning.</summary>
    public bool Threatened(string baseName, float now)
    {
        bool news = !threatenedAt.TryGetValue(baseName, out float at) || now - at >= QuietSeconds;
        threatenedAt[baseName] = now;
        return news;
    }
}

/// <summary>
/// Limits and pure rules for occupied buildings and rooftop nests around a base: which buildings qualify, how many per
/// zone, respawn, breach time and surrender when surrounded.
/// </summary>
internal static class GarrisonMath
{
    public const int MaxNestSpawns = 2;
    public const int MaxCaptureJobs = 64;
    public const int MaxPendingCaptures = 128;
    public const int MaxCaptureAttempts = 3;
    public const int MaxDefCaptureAttempts = 4;
    public const int RoofTriesPerFrame = 2;
    public const int JobStepsPerFrame = 24;
    public const int MaxRoofTries = 48;
    public const int MaxCatalogue = 4096;
    public const int MaxCandidatesPerJob = 128;
    public const int MaxUrbanIndex = 64;
    public const int MaxInitialScanTries = 10;
    public const int MaxFortifySync = 2;
    public const int MaxFortifyScan = 128;
    public const int MaxFortifyTries = 8;

    public const float ShellGridCellSize = 250f;
    public const float BreachDurationSeconds = 16f;
    public const float SurrenderSecondsThreshold = 25f;
    public const float SurrenderStepSeconds = 2f;
    public const float LifecycleCheckInterval = 2f;
    public const float NearbyEnemyRadius = 250f;
    public const float FloorPinMargin = 0.02f;
    public const float BaseDefenseRadiusScale = 1.15f;
    public const float MinZoneSearchRadius = 420f;
    public const float FallbackZoneSearchRadius = 2500f;
    public const float MinOwnedAirbaseRadius = 450f;
    public const float ZoneSearchPadding = 128f;
    public const float ZoneOriginBuffer = 500f;
    public const float MinShellSpan = 6f;
    public const float MinShellHeight = 3f;
    public const float MinCaptureRange = 1f;
    public const float MinPocketRange = 10f;
    public const float PocketMinEnemyStrength = 2f;
    public const float PocketOverwhelmRatio = 2f;
    public const float RespawnMinSeconds = 35f;
    public const float RespawnMaxSeconds = 55f;
    public const float BarrenRetryCooldown = 30f;
    public const float CatalogueRefreshCooldown = 30f;
    public const float UrbanIndexCooldown = 30f;
    public const float InitialScanDelay = 3f;

    private static readonly string[] CriticalNameFragments =
        { "hangar", "radar", "factory", "depot", "ammo", "tower", "runway", "fuel" };

    public static bool IsCriticalName(string name)
    {
        string value = name ?? string.Empty;
        for (int i = 0; i < CriticalNameFragments.Length; i++)
            if (value.Contains(CriticalNameFragments[i], StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static float FlatDistanceSq(float dx, float dz) => dx * dx + dz * dz;

    public static float ZoneSearchRadius(float airbaseRadius) =>
        Math.Max(airbaseRadius * BaseDefenseRadiusScale, MinZoneSearchRadius);

    public static float OwnedAirbaseSearchRadius(float airbaseRadius) =>
        Math.Max(airbaseRadius * BaseDefenseRadiusScale, MinOwnedAirbaseRadius);

    public static int ComputeFortifyAllocation(
        int requestedShells,
        int currentZoneDefenses,
        int maxPerZone,
        out int syncMax,
        out int targetZoneCount)
    {
        int wanted = Math.Clamp(requestedShells, 1, Math.Max(1, maxPerZone));
        syncMax = Math.Min(wanted, MaxFortifySync);
        targetZoneCount = Math.Min(maxPerZone, currentZoneDefenses + wanted);
        return wanted;
    }

    public static int ComputeFortifyTargetCount(int currentZoneDefenses, int wanted, int placed, int maxPerZone) =>
        Math.Min(Math.Max(0, maxPerZone), currentZoneDefenses + Math.Max(0, wanted - placed));

    public static int ComputeCaptureAllocation(
        int effectiveGarrisons,
        int maxPerZone,
        int currentTotalDefenses,
        int maxTotalDefenses)
    {
        int remainingGlobal = Math.Max(0, maxTotalDefenses - currentTotalDefenses);
        int cap = Math.Min(Math.Max(0, maxPerZone), remainingGlobal);
        return Math.Clamp(effectiveGarrisons, 0, cap);
    }

    public static uint ComputeCaptureSeed(string zoneName, int ownerId, int generation) =>
        Deterministic.Hash((int)Deterministic.HashString(zoneName), ownerId, generation);

    public static void Shuffle<T>(IList<T> list, uint seed)
    {
        if (list == null || list.Count <= 1) return;
        uint state = seed == 0 ? 0x9e3779b9u : seed;
        for (int i = list.Count - 1; i > 0; i--)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            int j = (int)(state % (uint)(i + 1));
            T temp = list[i];
            list[i] = list[j];
            list[j] = temp;
        }
    }

    public static float PendingDelaySeconds(int pendingCount) =>
        0.25f + Math.Max(0, pendingCount) * 0.08f;

    public static float RetryDelaySeconds(int attempts) =>
        1.5f + Math.Max(0, attempts) * 1.25f;

    public static bool IsZonePinnedAtFloor(float floor, float controlBalance) =>
        floor > 0f && controlBalance <= floor + FloorPinMargin;

    public static bool IsPocketOverwhelmed(float friendlyStrength, float enemyStrength) =>
        enemyStrength >= PocketMinEnemyStrength && enemyStrength >= friendlyStrength * PocketOverwhelmRatio;

    public static float AdvanceSurrenderTimer(
        float currentSeconds,
        bool isolatedValid,
        bool overwhelmed,
        float stepSeconds,
        out bool surrendered)
    {
        if (!isolatedValid || !overwhelmed)
        {
            surrendered = false;
            return 0f;
        }
        float next = currentSeconds + Math.Max(0f, stepSeconds);
        surrendered = next >= SurrenderSecondsThreshold;
        return next;
    }

    public static float AdjustBreachCompletion(float currentCompleteAt, float suppression, float dt, float breachRate)
    {
        if (suppression <= 0f || dt <= 0f || breachRate <= 1f) return currentCompleteAt;
        return currentCompleteAt - dt * (breachRate - 1f);
    }

    public static bool CanHoldForRespawn(
        bool fortificationsAllowed,
        bool garrisonsEnabled,
        bool hasDefinition,
        int spawns,
        bool ownerMatches,
        bool breaching,
        bool enemyNear,
        bool pinnedAtFloor)
    {
        return fortificationsAllowed &&
               garrisonsEnabled &&
               hasDefinition &&
               spawns < MaxNestSpawns &&
               ownerMatches &&
               !breaching &&
               !enemyNear &&
               !pinnedAtFloor;
    }

    public static bool IsShellSizeEligible(float sizeX, float sizeY, float sizeZ, float minSpanX, float minSpanZ) =>
        sizeX >= minSpanX && sizeZ >= minSpanZ && sizeY >= MinShellHeight;

    public static bool IsCandidateInRange(
        float originDx,
        float originDz,
        float centerDx,
        float centerDz,
        float radius,
        float sizeX,
        float sizeY,
        float sizeZ)
    {
        float originReach = radius + ZoneOriginBuffer;
        if (FlatDistanceSq(originDx, originDz) > originReach * originReach) return false;
        if (FlatDistanceSq(centerDx, centerDz) > radius * radius) return false;
        return IsShellSizeEligible(sizeX, sizeY, sizeZ, MinShellSpan, MinShellSpan);
    }

    public static int BestTierInRange(int currentBestTier, int candidateTier, float dx, float dz, float radiusSq)
    {
        if (candidateTier <= currentBestTier) return currentBestTier;
        return FlatDistanceSq(dx, dz) <= radiusSq ? candidateTier : currentBestTier;
    }

    public static bool ShouldReoccupyAfterBreach(bool hasAirbase, bool ownedByAttacker, bool airbaseNeutral) =>
        !hasAirbase || ownedByAttacker || airbaseNeutral;

    public static void BuildDefenseNameParts(
        string roofPrefix,
        string sanitizedZone,
        bool hasAirbase,
        int shellId,
        int generation,
        int slot,
        int tier,
        string tag,
        out string nameHead,
        out string nameTail)
    {
        string prefix = roofPrefix ?? string.Empty;
        if (hasAirbase)
        {
            nameHead = $"{prefix}{sanitizedZone}:{generation}:{slot}";
            nameTail = $":t{tier}";
        }
        else
        {
            nameHead = $"{prefix}{tag}{shellId}:{generation}:{slot}";
            nameTail = string.Empty;
        }
    }

    public static string BuildRespawnName(string nameHead, int spawns, string nameTail) =>
        string.Concat(nameHead ?? string.Empty, "r", spawns, nameTail ?? string.Empty);

    public static string FormatRejectionSummary(int roofSkips, int occupiedSkips, int spawnSkips)
    {
        int rejected = roofSkips + occupiedSkips + spawnSkips;
        if (rejected <= 0) return string.Empty;
        string details = string.Empty;
        if (roofSkips > 0) details += roofSkips + " no roof fit";
        if (occupiedSkips > 0) details += (details.Length > 0 ? ", " : string.Empty) + occupiedSkips + " occupied";
        if (spawnSkips > 0) details += (details.Length > 0 ? ", " : string.Empty) + spawnSkips + " spawn null";
        return ", " + rejected + " rejected (" + details + ")";
    }

    public static void ShellGridBounds(
        float centerX,
        float centerZ,
        float reach,
        float cellSize,
        out int minCx,
        out int maxCx,
        out int minCz,
        out int maxCz)
    {
        minCx = (int)Math.Floor((centerX - reach) / cellSize);
        maxCx = (int)Math.Floor((centerX + reach) / cellSize);
        minCz = (int)Math.Floor((centerZ - reach) / cellSize);
        maxCz = (int)Math.Floor((centerZ + reach) / cellSize);
    }

    public static long ShellCellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
}
