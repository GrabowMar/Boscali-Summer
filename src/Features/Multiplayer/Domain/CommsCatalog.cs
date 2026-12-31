using System;
using System.Globalization;
using System.Text;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Multiplayer.Domain;

internal enum CommsTone : byte
{
    Info = 0,
    Friendly = 1,
    Caution = 2,
    Danger = 3,
    Fun = 4,
}

internal enum CommsChannel : byte
{
    Team = 0,
    All = 1,
}

internal readonly struct PingKind
{
    public PingKind(string code, string phrase, string glyph, CommsTone tone, bool ring)
    {
        Code = code;
        Phrase = phrase;
        Glyph = glyph;
        Tone = tone;
        Ring = ring;
    }

    public readonly string Code;
    public readonly string Phrase;
    public readonly string Glyph;
    public readonly CommsTone Tone;
    public readonly bool Ring;
}

internal readonly struct PenInk
{
    public PenInk(string name, byte r, byte g, byte b)
    {
        Name = name;
        R = r;
        G = g;
        B = b;
    }

    public readonly string Name;
    public readonly byte R;
    public readonly byte G;
    public readonly byte B;
}

internal readonly struct BrevityCall
{
    public BrevityCall(string code, string meaning, CommsTone tone, int pingAtSelf = -1)
    {
        Code = code;
        Meaning = meaning;
        Tone = tone;
        PingAtSelf = pingAtSelf;
    }

    public readonly string Code;
    public readonly string Meaning;
    public readonly CommsTone Tone;
    public readonly int PingAtSelf;

    public bool MarksPosition => PingAtSelf >= 0;
}

/// <summary>
/// The fixed choices of the Comms screen: ping kinds such as SAM and RALLY, pen colours and widths, and quick calls such as
/// BINGO FUEL; the index is what is sent.
/// </summary>
internal static class CommsCatalog
{
    public const int PingAttack = 3;
    public const int PingRally = 5;
    public const int PingHelp = 6;
    public const int PingSpike = 7;

    public static readonly PingKind[] Pings =
    {
        new PingKind("MARK", "LOOK HERE", "mark", CommsTone.Info, false),
        new PingKind("ENEMY", "ENEMY SPOTTED", "enemy", CommsTone.Danger, false),
        new PingKind("SAM", "SAM THREAT", "sam", CommsTone.Danger, true),
        new PingKind("ATTACK", "ATTACK HERE", "attack", CommsTone.Caution, false),
        new PingKind("DEFEND", "DEFEND HERE", "defend", CommsTone.Friendly, true),
        new PingKind("RALLY", "RALLY HERE", "rally", CommsTone.Friendly, false),
        new PingKind("HELP", "NEEDS SUPPORT", "help", CommsTone.Caution, true),
        new PingKind("SPIKE", "SPIKED", "spike", CommsTone.Danger, false),
    };

    public const int PalettePings = 6;

    public static readonly PenInk[] Pens =
    {
        new PenInk("WHITE", 240, 244, 246),
        new PenInk("CYAN", 70, 214, 255),
        new PenInk("YELLOW", 255, 214, 64),
        new PenInk("RED", 255, 84, 72),
        new PenInk("GREEN", 96, 236, 128),
        new PenInk("PINK", 255, 110, 214),
    };

    public static readonly float[] PenWidths = { 1.1f, 1.9f, 3.2f };

    public static readonly string[] PenWidthNames = { "THIN", "MED", "THICK" };

    public static readonly BrevityCall[] Calls =
    {
        new BrevityCall("ON MY WAY", "Moving to support.", CommsTone.Friendly, PingRally),
        new BrevityCall("NEED SUPPORT", "Requesting help at my position.", CommsTone.Caution, PingHelp),
        new BrevityCall("ENGAGING", "Engaging targets near my position.", CommsTone.Caution, PingAttack),
        new BrevityCall("SPIKE", "Being tracked by enemy radar.", CommsTone.Danger, PingSpike),
        new BrevityCall("WINCHESTER", "Out of weapons.", CommsTone.Info),
        new BrevityCall("BINGO FUEL", "Fuel low, heading home soon.", CommsTone.Caution),
        new BrevityCall("RTB", "Returning to base.", CommsTone.Info),
        new BrevityCall("SPLASH ONE", "Target destroyed.", CommsTone.Friendly),
        new BrevityCall("COPY", "Understood.", CommsTone.Info),
        new BrevityCall("NEGATIVE", "No / unable.", CommsTone.Info),
        new BrevityCall("THANKS", "Thanks for the help.", CommsTone.Fun),
        new BrevityCall("GG", "Good game.", CommsTone.Fun),
    };

    public static bool ValidPing(int index) => index >= 0 && index < Pings.Length;
    public static bool ValidPen(int index) => index >= 0 && index < Pens.Length;
    public static bool ValidWidth(int index) => index >= 0 && index < PenWidths.Length;
    public static bool ValidCall(int index) => index >= 0 && index < Calls.Length;
}

/// <summary>
/// Cleans player-typed labels and names of markup and excess length, and formats bearing, range and grid position for pings
/// and the map ruler.
/// </summary>
internal static class CommsText
{
    public const int MaxLabel = 18;
    public const int MaxName = 20;

    public static string Clean(string text, int max, bool upper = true)
    {
        if (string.IsNullOrEmpty(text) || max <= 0) return "";

        var builder = new StringBuilder(Math.Min(text.Length, max));
        bool pendingSpace = false;
        for (int i = 0; i < text.Length && builder.Length < max; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }
            if (c == '<' || c == '>' || char.IsControl(c) || char.IsSurrogate(c)) continue;

            if (pendingSpace)
            {
                pendingSpace = false;
                builder.Append(' ');
                if (builder.Length >= max) break;
            }
            builder.Append(upper ? char.ToUpperInvariant(c) : c);
        }
        return builder.ToString().TrimEnd(' ');
    }

    public static string Name(string name)
    {
        string clean = Clean(name, MaxName);
        return clean.Length > 0 ? clean : "PILOT";
    }

    public static string Grid(float x, float z) => Km(x) + " / " + Km(z);

    public static string BearingRange(float fromX, float fromZ, float toX, float toZ, bool metric)
    {
        return "BRG " + Bearing(fromX, fromZ, toX, toZ).ToString("000", CultureInfo.InvariantCulture) + " · " +
               Distance(Scalar.Distance2D(toX, toZ, fromX, fromZ), metric);
    }

    public static string Distance(float metres, bool metric)
    {
        if (float.IsNaN(metres) || float.IsInfinity(metres)) return "—";
        if (metric)
        {
            return metres < 1000f
                ? Math.Round(metres).ToString("0", CultureInfo.InvariantCulture) + " M"
                : (metres / 1000f).ToString(metres < 100000f ? "0.0" : "0", CultureInfo.InvariantCulture) + " KM";
        }
        float nm = metres / 1852f;
        return nm.ToString(nm < 100f ? "0.0" : "0", CultureInfo.InvariantCulture) + " NM";
    }

    public static int Bearing(float fromX, float fromZ, float toX, float toZ)
    {
        if (!float.IsFinite(fromX) || !float.IsFinite(fromZ) || !float.IsFinite(toX) || !float.IsFinite(toZ)) return 0;
        double degrees = Math.Atan2(toX - fromX, toZ - fromZ) * 180.0 / Math.PI;
        if (double.IsNaN(degrees) || double.IsInfinity(degrees)) return 0;
        int rounded = (int)Math.Round(degrees);
        return ((rounded % 360) + 360) % 360;
    }

    private static string Km(float metres)
    {
        if (float.IsNaN(metres) || float.IsInfinity(metres)) return "—";
        return (metres / 1000f).ToString("0.0", CultureInfo.InvariantCulture);
    }
}
