using UnityEngine;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

/// <summary>Which airfield the player means on a map: the one picked in MAP > Fields while that page is up, else
/// the home airbase while choosing where to spawn.</summary>
internal static class MapAirfields
{
    private static Airbase listed;
    private static float listedAt = -10f;

    /// <summary>The Fields page says which row is selected, on every refresh while it is shown.</summary>
    internal static void List(Airbase field)
    {
        listed = field;
        listedAt = Time.unscaledTime;
    }

    internal static bool Chosen(Airbase field, bool choosing)
    {
        if (field == null) return false;
        if (listed == field && Time.unscaledTime - listedAt < 1.5f) return true;
        GameplayUI ui = choosing ? SceneSingleton<GameplayUI>.i : null;
        return ui != null && ui.homeAirbase == field;
    }
}
