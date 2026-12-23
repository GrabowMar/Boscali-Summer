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
