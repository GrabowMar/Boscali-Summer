using System.Collections.Generic;

namespace BoscaliSummer.Core.Ui.Pure;

internal enum KeyHintMode : byte { Auto, On, Off }

internal readonly struct KeyHint
{
    public readonly string Key, Text;
    public KeyHint(string key, string text) { Key = key; Text = text; }
}

/// <summary>
/// Rules for the key list on the flight HUD: when it shows for new pilots and fades out, what the dismiss key does, and
/// which bound keys fit in it; no game types.
/// </summary>
internal static class KeyHintRules
{
    public const float AutoSeconds = 600f, FadeSeconds = 10f;
    public const int MaxRows = 8;

    /// <summary>Auto shows the hints for the first ten minutes of flying, fading out over the last seconds.</summary>
    public static float Alpha(KeyHintMode mode, float flown) =>
        mode == KeyHintMode.On ? 1f :
        mode == KeyHintMode.Off ? 0f :
        System.Math.Max(0f, System.Math.Min(1f, (AutoSeconds - flown) / FadeSeconds));

    public static KeyHintMode Toggle(KeyHintMode mode, float flown) =>
        Alpha(mode, flown) > 0f ? KeyHintMode.Off : KeyHintMode.On;

    /// <summary>Candidates come most useful first; a row without a bound key is left out.</summary>
    public static void Select(List<KeyHint> candidates, List<KeyHint> into)
    {
        into.Clear();
        for (int i = 0; i < candidates.Count && into.Count < MaxRows; i++)
            if (!string.IsNullOrEmpty(candidates[i].Key)) into.Add(candidates[i]);
    }
}
