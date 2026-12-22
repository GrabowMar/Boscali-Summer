using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// The weapon stations along the bottom edge: even rows, as wide as the room between the panel and the sortie card allows.
internal readonly struct HangarTiles
{
    public const float Gap = 6f;
    private const float Narrowest = 132f, Widest = 206f;
    private const int MostColumns = 6;

    public readonly int Columns, Rows;
    public readonly float Width;

    public HangarTiles(int count, float span)
    {
        int fit = Math.Max(1, Math.Min(MostColumns, (int)((span + Gap) / (Narrowest + Gap))));
        Rows = Math.Max(1, (count + fit - 1) / fit);
        Columns = Math.Max(1, (count + Rows - 1) / Rows);
        Width = Math.Min(Widest, (span - Gap * (Columns - 1)) / Columns);
    }
}

// What a store is for. The order is the order of the weapon list.
internal enum HangarStore : byte { Air, Ground, Bomb, Nuclear, Gun, Pod, Cargo }

internal static class HangarStoreRules
{
    public static readonly string[] Labels =
        { "Air to air", "Air to ground", "Bombs", "Nuclear", "Guns", "Pods, tanks and decoys", "Cargo and troops" };

    // A store that is no weapon against anything (a tank, a hook, a smoke pod) is a pod.
    public static HangarStore Of(bool cargo, bool weapon, bool nuclear, bool jammer, bool gun, bool bomb, float antiAir, float antiSurface) =>
        cargo ? HangarStore.Cargo
        : nuclear ? HangarStore.Nuclear
        : bomb ? HangarStore.Bomb
        : !weapon || jammer ? HangarStore.Pod
        : gun ? HangarStore.Gun
        : antiAir > antiSurface ? HangarStore.Air : HangarStore.Ground;
}

// Whether the player can have an aircraft, in the order the game checks it.
internal enum HangarAccess : byte { Owned, OnLoan, Buy, Request, Rank }

internal static class HangarAccessRules
{
    // The game lends an aircraft only to a player who cannot pay for it.
    public static HangarAccess Of(int owned, bool onLoan, float price, float funds, int rank, int rankNeeded) =>
        onLoan ? HangarAccess.OnLoan
        : owned > 0 ? HangarAccess.Owned
        : funds > price ? HangarAccess.Buy
        : rank >= rankNeeded ? HangarAccess.Request : HangarAccess.Rank;

    public static string Text(HangarAccess access, int owned, string price, int rankNeeded) => access switch
    {
        HangarAccess.Owned => owned > 1 ? "Owned x" + owned : "Owned",
        HangarAccess.OnLoan => "On loan",
        HangarAccess.Request => "Request",
        HangarAccess.Rank => "Rank " + rankNeeded,
        _ => price,
    };
}
