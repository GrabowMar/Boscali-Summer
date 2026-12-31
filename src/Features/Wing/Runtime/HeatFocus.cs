using System.Collections.Generic;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>Host only: the players' aircraft hot enough that every enemy pilot, gunner and SAM prefers them as a target.</summary>
internal static class HeatFocus
{
    private static readonly Dictionary<PersistentID, float> scales = new Dictionary<PersistentID, float>();

    public static void Clear() => scales.Clear();
    public static void Set(PersistentID aircraft, float scale) { if (scale > 1f) scales[aircraft] = scale; }

    // Runs for every target every enemy weighs up: nothing but a count check while nobody is hot.
    public static float ScaleFor(TrackingInfo track) =>
        scales.Count != 0 && track != null && scales.TryGetValue(track.id, out float scale) ? scale : 1f;
}
