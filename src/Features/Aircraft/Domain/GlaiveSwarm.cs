using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Timing rules for the Glaive missile that opens over a mark and releases mini-drones: when it may open, how many drones
/// are due this frame, and which contact each one gets.
/// </summary>
internal static class GlaiveSwarm
{
    internal const string Name = "Glaive";
    internal const string Description =
        "Launch at a surface contact or a marked landing zone; with neither, the mark is 3 km ahead. The Glaive opens over " +
        "the mark and releases 32 mini-drones. They split up among nearby hostile surface units and switch targets if a lock " +
        "is lost. Each drone is fragile and deals light damage.";

    internal const float FallbackRange = 3000f;
    internal const int Count = 32;
    internal const float OpenSeconds = .45f, Interval = .06f, Lifetime = 20f;
    internal const float SearchRadius = 850f, ReleaseRadius = 240f;
    internal const float Blast = .08f, Pierce = 35f;

    internal static bool CanOpen(float age, float distanceSquared, float heightAboveMark) =>
        age >= 1.5f && distanceSquared <= ReleaseRadius * ReleaseRadius && heightAboveMark >= 50f && heightAboveMark <= 1100f;

    // Schedule by elapsed game time. Limit catch-up to keep a slow frame from spawning an entire flight.
    internal static int Due(float elapsed, int sent)
    {
        if (elapsed < OpenSeconds || sent >= Count) return 0;
        int scheduled = Math.Min(Count, 1 + (int)((elapsed - OpenSeconds) / Interval));
        return Math.Clamp(scheduled - sent, 0, 2);
    }

    internal static int Assignment(int ordinal, int contacts) => contacts > 0 ? ordinal % contacts : -1;
}
