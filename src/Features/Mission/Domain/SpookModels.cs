using System;
using System.Globalization;
using System.Text;

namespace BoscaliSummer.Features.Mission.Domain;

internal enum SpookBoss : byte { Kaiju, FallenAce, HellsArmy, Gigafly }

/// <summary>
/// Remembers which Spooktober bosses this player has beaten and converts the record to and from the config text, including
/// records written by older builds.
/// </summary>
internal sealed class SpookProgress
{
    private const int AllBosses = 0b1111;
    // Older builds reject a v3 mask above 7 and then overwrite the record, so later bosses are saved outside it.
    private const int SharedBosses = 0b111;

    private int beaten;

    public int ChainLevel => Count(beaten);

    public bool Beaten(SpookBoss b) => SpookMenu.Known(b) && (beaten & (1 << (int)b)) != 0;

    public bool RecordDefeat(SpookBoss b)
    {
        if (!SpookMenu.Known(b) || Beaten(b)) return false;
        beaten |= 1 << (int)b;
        return true;
    }

    public void Reset() => beaten = 0;

    public string Save() => "v3;b=" + (beaten & SharedBosses);

    public static SpookProgress Load(string text, bool gigafly = false)
    {
        SpookProgress progress = Parse(text);
        if (gigafly) progress.RecordDefeat(SpookBoss.Gigafly);
        return progress;
    }

    private static SpookProgress Parse(string text)
    {
        var fresh = new SpookProgress();
        if (string.IsNullOrEmpty(text)) return fresh;
        string[] part = text.Split(';');
        if (part.Length == 2 && part[0] == "v3")
            return Field(part[1], "b=", AllBosses, out int mask) ? new SpookProgress { beaten = mask } : fresh;
        if (part.Length != 4 || part[0] != "v1" && part[0] != "v2") return fresh;
        bool v1 = part[0] == "v1";
        if (!Field(part[2], v1 ? "d=" : "b=", v1 ? 3 : AllBosses, out int d)) return fresh;
        return new SpookProgress { beaten = v1 ? (1 << d) - 1 : d };
    }

    private static int Count(int mask)
    {
        int n = 0;
        for (int m = mask; m != 0; m &= m - 1) n++;
        return n;
    }

    private static bool Field(string part, string key, int max, out int value)
    {
        value = 0;
        return part.StartsWith(key, StringComparison.Ordinal)
            && int.TryParse(part.AsSpan(key.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value <= max;
    }
}

internal static class SpookMenu
{
    public const string HellTitle = "THE APERTURE";

    public static bool Known(SpookBoss boss) => (byte)boss <= (byte)SpookBoss.Gigafly;

    public static bool SpawnBlocked(bool isHost) => !isHost;
}

internal static class SpookText
{
    private const string Blocks = "#%/:";

    // Corrupts only alphabetic letters so digits, counts, distances and percentages stay crisp and legible (>=4.5:1).
    public static string Glitch(string text, int seed, float amount)
    {
        if (string.IsNullOrEmpty(text) || amount <= 0.001f) return text ?? "";
        float clamped = amount > 0.45f ? 0.45f : amount;
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            uint h = Hash(seed, i);
            bool swap = char.IsLetter(c) && (h % 1000u) / 1000f < clamped;
            sb.Append(swap ? Blocks[(int)((h / 1000u) % (uint)Blocks.Length)] : c);
        }
        return sb.ToString();
    }

    private static uint Hash(int seed, int index)
    {
        unchecked
        {
            uint h = (uint)seed * 747796405u + (uint)index * 2891336453u + 12345u;
            h ^= h >> 15; h *= 2246822519u;
            h ^= h >> 13; h *= 3266489917u;
            h ^= h >> 16;
            return h;
        }
    }
}
