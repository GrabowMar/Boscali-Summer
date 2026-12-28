using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The two skins of the XF-72. Their hexagons are the same; tones, marks and numbers differ.</summary>
internal enum NightjarSkinKind : byte
{
    Bdf = 0,
    Pala = 1,
}

/// <summary>Which skin is worn, which pictures belong to it, and which pack this code can read.</summary>
internal static class NightjarSkins
{
    /// <summary>First four bytes of the flight mesh this code reads: "NJR6", the format that stores its UVs.</summary>
    public const uint MeshMagic = 0x36524A4E;

    public static readonly string[] LiveryNames = { "BDF", "PALA" };

    public static string HullSheet(NightjarSkinKind kind) => kind == NightjarSkinKind.Pala ? "nightjar-skin-pala" : "nightjar-skin-bdf";
    public static string FinSheet(NightjarSkinKind kind) => kind == NightjarSkinKind.Pala ? "nightjar-fin-pala" : "nightjar-fin-bdf";

    /// <summary>The livery's name decides; without a known one the pilot's side does; anything else is BDF.</summary>
    public static NightjarSkinKind Resolve(string factionName, string liveryName)
    {
        if (Holds(liveryName, "PALA")) return NightjarSkinKind.Pala;
        if (Holds(liveryName, "BDF")) return NightjarSkinKind.Bdf;
        if (Holds(factionName, "PALA") || Holds(factionName, "Primeva")) return NightjarSkinKind.Pala;
        return NightjarSkinKind.Bdf;
    }

    /// <summary>Empty when the mesh fits this code, else one line for the log.</summary>
    public static string MeshProblem(uint magic) => magic == MeshMagic
        ? string.Empty
        : "its mesh is " + Tag(magic) + ", this version of the mod reads " + Tag(MeshMagic) + "; the aircraft stays out until pack and mod match.";

    /// <summary>Whether a painted material changes with the skin; the others show the same sheet on both.</summary>
    public static bool WearsHullSheet(string material) => material is "Blue titanium" or "Graphite" or "Thermal RCC";

    public static bool WearsMetalSheet(string material) => material is "Painted metal" or "Bare metal" or "Hot metal";

    /// <summary>Anti-collision lights: two short flashes every 1.35 s.</summary>
    public static bool BeaconLit(float seconds)
    {
        float cycle = seconds - 1.35f * (float)Math.Floor(seconds / 1.35f);
        return cycle < 0.055f || (cycle >= 0.175f && cycle < 0.230f);
    }

    private static bool Holds(string text, string word) => !string.IsNullOrEmpty(text) && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

    private static string Tag(uint magic)
    {
        var letters = new char[4];
        for (int i = 0; i < 4; i++)
        {
            char c = (char)(magic >> (8 * i) & 0xFF);
            letters[i] = c >= ' ' && c <= '~' ? c : '?';
        }
        return new string(letters);
    }
}
