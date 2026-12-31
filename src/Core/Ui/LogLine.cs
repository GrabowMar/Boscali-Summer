using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Picks the colour of a line in the map's event log from words in its English text: destroyed is danger, captured is good,
/// damaged or launched is caution.
/// </summary>
internal static class LogLine
{

    private static readonly string[] DangerWords =
        { "destroyed", "demolished", "shot down", "downed", "sunk", "sank", "crashed", "killed", "levelled", "leveled", "wrecked", "nuclear", "mia", "defend," };
    private static readonly string[] ReadyWords =
        { "captured", "secured", "recaptured", "landed", "repaired", "resupplied", "defended", "escaped", "recovered", "rescued", "deployed", "complete" };
    private static readonly string[] CautionWords =
        { "intercepted", "engaged", "damaged", "launched", "fired", "jammed", "detected", "spotted", "incoming", "hit ", " hit", "strafed", "breach" };

    public static AvState Tone(string text)
    {
        if (string.IsNullOrEmpty(text)) return AvState.Inert;
        if (Has(text, DangerWords)) return AvState.Danger;
        if (Has(text, ReadyWords)) return AvState.Ready;
        return Has(text, CautionWords) ? AvState.Caution : AvState.Inert;
    }

    /// <summary>A wingman's or the AWACS's call that something is shooting at the player.</summary>
    public static bool Threat(string text) => !string.IsNullOrEmpty(text) && text.IndexOf("defend,", StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool Has(string line, string[] words)
    {
        foreach (string word in words)
        {
            int at = line.IndexOf(word, StringComparison.OrdinalIgnoreCase);
            if (at >= 0 && (word.Length > 3 || Edge(line, at - 1) && Edge(line, at + word.Length))) return true;
        }
        return false;
    }

    private static bool Edge(string line, int i) => i < 0 || i >= line.Length || !char.IsLetter(line[i]);
}
