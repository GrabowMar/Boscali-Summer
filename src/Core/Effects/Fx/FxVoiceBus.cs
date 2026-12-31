using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Limits how many effect sounds play at once: loops and one-shots that ask here get a free voice or stay silent, fewer at
/// low effect quality; the weather's sea and wind beds are exempt.
/// </summary>
internal static class FxVoiceBus
{
    private const int MaxLoops = 4;
    private const int MaxOneShots = 6;
    private const int MaxShotSlots = 16;

    private static readonly HashSet<string> loops = new HashSet<string>();
    private static readonly HashSet<string> ambienceBeds = new HashSet<string>();
    private static readonly List<float> shotExpiry = new List<float>(MaxShotSlots);

    // Keep fixed weather and nuclear aftermath ambience beds outside the scaled loop cap so Low/Medium voice limits cannot starve them.
    private static bool IsAmbienceBed(string effectId) =>
        effectId == "weather-ocean" || effectId == "weather-wind"
        || effectId == "sa74-aftermath" || effectId == "sa74-firestorm" || effectId == "sa74-geiger-sat";

    public static bool TryStartLoop(string effectId)
    {
        if (string.IsNullOrEmpty(effectId)) return false;
        if (IsAmbienceBed(effectId))
        {
            ambienceBeds.Add(effectId);
            return true;
        }
        if (loops.Contains(effectId)) return true;
        if (loops.Count >= ScaledMax(MaxLoops)) return false;
        loops.Add(effectId);
        return true;
    }

    public static void EndLoop(string effectId)
    {
        if (string.IsNullOrEmpty(effectId)) return;
        loops.Remove(effectId);
        ambienceBeds.Remove(effectId);
    }

    public static bool TryOneShot(float durationSec)
    {
        Prune();
        if (shotExpiry.Count >= MaxShotSlots) return false;
        if (ActiveShots() >= ScaledMax(MaxOneShots)) return false;
        shotExpiry.Add(Time.unscaledTime + Mathf.Max(0.1f, durationSec));
        return true;
    }

    public static void Describe(IDictionary<string, object> state)
    {
        if (state == null) return;
        Prune();
        state["fxLoops"] = loops.Count + ambienceBeds.Count;
        state["fxShots"] = ActiveShots();
    }

    public static void Clear()
    {
        loops.Clear();
        ambienceBeds.Clear();
        shotExpiry.Clear();
    }

    private static int ActiveShots()
    {
        float now = Time.unscaledTime;
        int active = 0;
        for (int i = 0; i < shotExpiry.Count; i++)
            if (shotExpiry[i] > now) active++;
        return active;
    }

    private static void Prune()
    {
        float now = Time.unscaledTime;
        for (int i = shotExpiry.Count - 1; i >= 0; i--)
            if (shotExpiry[i] <= now) shotExpiry.RemoveAt(i);
    }

    private static int ScaledMax(int full)
    {
        int scaled = Mathf.RoundToInt(full * FxBus.Scales.Voices);
        return Mathf.Max(1, scaled);
    }
}
