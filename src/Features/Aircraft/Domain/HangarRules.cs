using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// The weapon stations along the bottom edge: even rows, as wide as the room between the panel and the sortie card allows.
internal readonly struct HangarTiles
{
    public const float Gap = 6f;
    private const float Narrowest = 132f, Widest = 260f;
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

// Adaptive bottom hardpoint dock: 0 hidden, 1-8 single wide row, 9-12 two compact rows,
// and >2 rows capped at two visible scrollable rows so arbitrary pylon counts never obstruct the preview.
internal readonly struct HangarDockLayout
{
    public const float Gap = 6f;
    public const float SingleRowTileHeight = 56f, MultiRowTileHeight = 50f;
    public const float ScrollbarGutter = 14f;
    public const int MaxVisibleRows = 2;
    private const float Narrowest = 132f, Widest = 260f;

    public readonly int Columns, TotalRows, VisibleRows;
    public readonly float TileWidth, TileHeight, BarWidth, ContentWidth;
    public readonly bool Scrollable;

    public HangarDockLayout(int count, float span)
    {
        if (count <= 0 || span < Narrowest)
        {
            Columns = TotalRows = VisibleRows = 0;
            TileWidth = TileHeight = BarWidth = ContentWidth = 0f;
            Scrollable = false;
            return;
        }
        int maxCols = span >= 1060f ? 8 : 6;
        int fit = Math.Max(1, Math.Min(maxCols, (int)((span + Gap) / (Narrowest + Gap))));
        int rows = Math.Max(1, (count + fit - 1) / fit);
        bool scroll = rows > MaxVisibleRows;
        float usableSpan = scroll ? Math.Max(Narrowest, span - ScrollbarGutter) : span;
        if (scroll)
        {
            fit = Math.Max(1, Math.Min(maxCols, (int)((usableSpan + Gap) / (Narrowest + Gap))));
            rows = Math.Max(1, (count + fit - 1) / fit);
            scroll = rows > MaxVisibleRows;
            if (!scroll) usableSpan = span;
        }
        TotalRows = rows;
        Scrollable = scroll;
        VisibleRows = Math.Min(MaxVisibleRows, rows);
        Columns = scroll ? fit : Math.Max(1, (count + rows - 1) / rows);
        TileWidth = Math.Min(Widest, (usableSpan - Gap * (Columns - 1)) / Columns);
        TileHeight = rows > 1 ? MultiRowTileHeight : SingleRowTileHeight;
        ContentWidth = Columns * (TileWidth + Gap) - Gap;
        BarWidth = Math.Min(span, ContentWidth + (scroll ? ScrollbarGutter : 0f));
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

internal static class HangarCardFormat
{
    public static string AircraftSubtitle(string unitName, string code)
    {
        if (string.IsNullOrWhiteSpace(unitName)) return "";
        string name = unitName.Trim();
        if (string.IsNullOrWhiteSpace(code)) return name;
        string prefix = code.Trim();
        if (string.Equals(name, prefix, StringComparison.OrdinalIgnoreCase)) return "";
        if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length && char.IsWhiteSpace(name[prefix.Length]))
            return name.Substring(prefix.Length).Trim();
        return name;
    }

    public static string SeekerBadge(string seeker, bool nuclear, bool jammer, bool gun, bool bomb, bool cargo)
    {
        if (nuclear) return "NUKE";
        if (cargo) return "CGO";
        if (!string.IsNullOrWhiteSpace(seeker))
        {
            string s = seeker.Trim().ToUpperInvariant();
            if (s.IndexOf("ARH", StringComparison.Ordinal) >= 0 || s.IndexOf("ACTIVE", StringComparison.Ordinal) >= 0) return "ARH";
            if (s.IndexOf("SARH", StringComparison.Ordinal) >= 0 || s.IndexOf("SEMI", StringComparison.Ordinal) >= 0) return "SARH";
            if (s.IndexOf("IR", StringComparison.Ordinal) >= 0 || s.IndexOf("HEAT", StringComparison.Ordinal) >= 0 || s.IndexOf("THERM", StringComparison.Ordinal) >= 0) return "IR";
            if (s.IndexOf("LAS", StringComparison.Ordinal) >= 0) return "LAS";
            if (s.IndexOf("OPT", StringComparison.Ordinal) >= 0 || s.IndexOf("TV", StringComparison.Ordinal) >= 0) return "OPT";
            if (s.IndexOf("GPS", StringComparison.Ordinal) >= 0 || s.IndexOf("SAT", StringComparison.Ordinal) >= 0 || s.IndexOf("INERT", StringComparison.Ordinal) >= 0) return "GPS";
            if (s.IndexOf("ANTI", StringComparison.Ordinal) >= 0 || s.IndexOf("ARM", StringComparison.Ordinal) >= 0 || s.IndexOf("RAD", StringComparison.Ordinal) >= 0) return "ARM";
            return s.Length <= 4 ? s : s.Substring(0, 4);
        }
        if (jammer) return "ECM";
        if (gun) return "GUN";
        if (bomb) return "BMB";
        return "";
    }
}
