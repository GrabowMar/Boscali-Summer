using System.Collections.Generic;
using NuclearOption.Networking;

namespace BoscaliSummer.Core.Game;

internal static class SideNames
{
    public const string Bdf = "Boscali", Pala = "Primeva", Pmc = "PMC", Pirates = "Pirates";
}

internal static class FactionPeace
{
    private static string[] pairs = System.Array.Empty<string>();

    public static bool Any => pairs.Length > 0;

    public static void Set(IEnumerable<KeyValuePair<string, string>> peace)
    {
        var list = new List<string>();
        if (peace != null)
            foreach (KeyValuePair<string, string> pair in peace)
                if (!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrEmpty(pair.Value) && pair.Key != pair.Value)
                {
                    list.Add(pair.Key);
                    list.Add(pair.Value);
                }
        pairs = list.ToArray();
    }

    public static bool Between(string a, string b)
    {
        string[] p = pairs;
        for (int i = 0; i < p.Length; i += 2)
            if (p[i] == a && p[i + 1] == b || p[i] == b && p[i + 1] == a) return true;
        return false;
    }
}

internal static class TreasuryCredit
{
    public static void Add(FactionHQ hq, float amount)
    {
        if (hq == null || !(amount > 0f)) return;
        hq.excessFundsThreshold += amount;
        hq.AddFunds(amount);
    }
}

internal static class SideJoin
{
    // Puts the local player on a side without the join menu, which is closed if it is up.
    public static void Join(Player player, FactionHQ hq)
    {
        player.SetFaction(hq);
        if (SceneSingleton<DynamicMap>.i != null) SceneSingleton<DynamicMap>.i.SetFaction(hq);
        GameplayUI ui = SceneSingleton<GameplayUI>.i;
        NuclearOption.UI.LeaderboardMenu menu = ui != null && ui.menuCanvas != null
            ? ui.menuCanvas.GetComponentInChildren<NuclearOption.UI.LeaderboardMenu>(true) : null;
        if (menu == null && ui != null && ui.gameplayCanvas != null)
            menu = ui.gameplayCanvas.GetComponentInChildren<NuclearOption.UI.LeaderboardMenu>(true);
        if (menu != null) menu.Close();
        else if (ui != null) ui.CloseJoinMenu();
        GameManager.flightControlsEnabled = true;
    }
}

internal static class PlayerIdentity
{
    public const ulong None = 0UL;
    public const ulong Reserved = ulong.MaxValue;

    public static ulong Of(Player player) =>
        player == null ? None :
        player.SteamID != 0UL && player.SteamID != Reserved ? player.SteamID :
        0x8000000000000000UL | (uint)System.Math.Max(0, player.PlayerIndex);

    /// <summary>An id made from the seat number alone: that player can't be recognised again after they leave.</summary>
    public static bool SeatOnly(ulong id) => (id & 0x8000000000000000UL) != 0;
}

/// <summary>
/// Deterministic 1-indexed faction side mapping (<c>0</c> = neutral/none, <c>1</c> = Boscali, <c>2</c> = Primeva,
/// <c>3+</c> = extra active factions sorted case-insensitively) shared across Theater and Support.
/// </summary>
internal static class FactionSideMap
{
    private static readonly Dictionary<string, byte> sideByName =
        new Dictionary<string, byte>(System.StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<byte, string> nameBySide = new Dictionary<byte, string>(8);
    private static readonly List<string> extraNames = new List<string>(8);
    private static bool initialized;

    public static void Reset()
    {
        sideByName.Clear();
        nameBySide.Clear();
        extraNames.Clear();
        initialized = false;
    }

    public static void Refresh()
    {
        extraNames.Clear();
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
        {
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq.faction == null) continue;
                string name = hq.faction.factionName;
                if (FactionHelper.EmptyOrNoFactionOrNeutral(name)) continue;
                if (string.Equals(name, FactionHelper.Boscali, System.StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, FactionHelper.Primeva, System.StringComparison.OrdinalIgnoreCase)) continue;
                if (!ContainsIgnoreCase(extraNames, name))
                    extraNames.Add(name);
            }
        }

        extraNames.Sort(System.StringComparer.OrdinalIgnoreCase);
        ResetDefaults();
        byte nextSide = 3;
        for (int i = 0; i < extraNames.Count && nextSide < byte.MaxValue; i++)
        {
            string name = extraNames[i];
            sideByName[name] = nextSide;
            nameBySide[nextSide] = name;
            nextSide++;
        }
    }

    public static byte SideOf(FactionHQ hq) =>
        hq != null && hq.faction != null ? SideOf(hq.faction.factionName) : (byte)0;

    public static byte SideOf(Faction faction) =>
        faction != null ? SideOf(faction.factionName) : (byte)0;

    public static byte SideOf(Unit unit) =>
        unit != null && unit.NetworkHQ != null ? SideOf(unit.NetworkHQ) : (byte)0;

    public static byte SideOf(string factionName)
    {
        if (FactionHelper.EmptyOrNoFactionOrNeutral(factionName)) return 0;
        if (!initialized) ResetDefaults();
        if (sideByName.TryGetValue(factionName, out byte side)) return side;
        Refresh();
        return sideByName.TryGetValue(factionName, out side) ? side : (byte)0;
    }

    public static string NameOfSide(byte side)
    {
        if (!initialized) ResetDefaults();
        if (nameBySide.TryGetValue(side, out string name)) return name;
        if (side >= 3)
        {
            Refresh();
            if (nameBySide.TryGetValue(side, out name)) return name;
        }
        return FactionHelper.NEUTRAL_FACTION;
    }

    public static FactionHQ FindHqForSide(byte side)
    {
        if (side == 0) return null;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return null;
        foreach (FactionHQ hq in hqs)
            if (hq != null && SideOf(hq) == side) return hq;
        return null;
    }

    private static void ResetDefaults()
    {
        sideByName.Clear();
        nameBySide.Clear();
        sideByName[FactionHelper.NEUTRAL_FACTION] = 0;
        sideByName[FactionHelper.NO_FACTION] = 0;
        sideByName[FactionHelper.Boscali] = 1;
        sideByName[FactionHelper.Primeva] = 2;
        nameBySide[0] = FactionHelper.NEUTRAL_FACTION;
        nameBySide[1] = FactionHelper.Boscali;
        nameBySide[2] = FactionHelper.Primeva;
        initialized = true;
    }

    private static bool ContainsIgnoreCase(List<string> list, string value)
    {
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i], value, System.StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
