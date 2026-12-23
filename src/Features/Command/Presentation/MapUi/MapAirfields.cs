using UnityEngine;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

/// <summary>Which airfield the player means on a map (the one picked in MAP > Airfields while that page is up, else
/// the home airbase while choosing where to spawn), and the circles of the flat big map.</summary>
internal static class MapAirfields
{
    private static readonly AirfieldMapLayer flat = new AirfieldMapLayer();
    private static Airbase listed;
    private static float listedAt = -10f;

    private static Airbase Listed => Time.unscaledTime - listedAt < 1.5f ? listed : null;

    /// <summary>The Fields page says which row is selected, on every refresh while it is shown.</summary>
    internal static void List(Airbase field)
    {
        listed = field;
        listedAt = Time.unscaledTime;
    }

    /// <summary>Whether a field gets the gold ring: the row picked in MAP > Airfields while that page is up, else the field
    /// selected on the map or <paramref name="chosen"/> to spawn at. <paramref name="home"/>: the home field has no ring
    /// because another row is picked, so it shows a filled centre.</summary>
    internal static bool Ringed(Airbase field, bool selected, Airbase chosen, out bool home)
    {
        Airbase row = Listed;
        if (row == null)
        {
            home = false;
            return selected || field == chosen;
        }
        GameplayUI ui = SceneSingleton<GameplayUI>.i;
        home = field != row && ui != null && ui.homeAirbase == field;
        return field == row;
    }

    /// <summary>Every frame the big map is open. The 3D chart draws its own airfields.</summary>
    internal static void TickFlat(DynamicMap map)
    {
        if (MfdTerrainRelief.IsDrawing || GameManager.gameState == GameState.Editor)
        {
            flat.Hide();
            return;
        }
        RectTransform frame = map.mapBackground.rectTransform;
        Vector2 mouse = default;
        bool pointed = !MapUiPointer.OverControls() && RectTransformUtility.ScreenPointToLocalPointInRectangle(
            frame, Input.mousePosition, MapUiPointer.UiCamera(map.maximizedMapCanvas), out mouse);
        GameplayUI ui = AirfieldState.Picking(map) ? SceneSingleton<GameplayUI>.i : null;
        flat.Show(map, frame, ui != null ? ui.homeAirbase : null, false,
            pointed ? mouse - frame.rect.center : (Vector2?)null); // the layer's origin is the middle of the frame
    }

    /// <summary>The flat map's airfield circle or name under a screen point; null on the 3D chart.</summary>
    internal static AirbaseMapIcon FlatAt(DynamicMap map, Vector2 screen) =>
        MfdTerrainRelief.IsDrawing ? null : flat.At(screen, MapUiPointer.UiCamera(map.maximizedMapCanvas));

    internal static void HideFlat() => flat.Hide();

    internal static void DestroyFlat() => flat.Destroy();
}
