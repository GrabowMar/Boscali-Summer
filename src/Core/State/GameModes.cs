using System;

namespace BoscaliSummer.Core.State;

/// <summary>
/// The game modes on the mod's maps that players are offered. The others keep their recipes, code and texts: add a name here
/// to bring one back. Off now: "Heavyweight", "Naval War", "King of the Hill", "Slippery Slope".
/// </summary>
internal static class GameModes
{
    private static readonly string[] Offered = { "WarBox", "Fuzzball" };

    internal static bool Offers(string name) => Array.Exists(Offered, mode => string.Equals(mode, name, StringComparison.OrdinalIgnoreCase));
}
