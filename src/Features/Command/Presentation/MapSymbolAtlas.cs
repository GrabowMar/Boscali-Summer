using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Command.Presentation;

internal enum MapGlyph
{
    Armor,

    Light,

    Supply,

    Artillery,

    AntiAir,

    Sam,

    Radar,

    Helicopter,

    Aircraft,

    Contact,

    Hull
}

internal enum MapSide { Friendly, Hostile, Neutral }

/// <summary>
/// Picks the icon for a class of unit (armour, SAM, radar, ship and so on) for map symbols and the map legend, from the
/// mod's vehicle sheet or the game's own map icons.
/// </summary>
internal static class MapSymbolAtlas
{
    private static readonly Dictionary<string, Sprite> vanilla =
        new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
    private static bool vanillaScanned;

    internal static Sprite Glyph(MapGlyph glyph)
    {
        switch (glyph)
        {
            case MapGlyph.Armor: return MapVehicleIcons.For("MBT1");
            case MapGlyph.Light: return MapVehicleIcons.For("LCV45");
            case MapGlyph.Supply: return MapVehicleIcons.For("Truck2-L");
            case MapGlyph.Artillery: return MapVehicleIcons.For("HLT-MArt");
            case MapGlyph.AntiAir: return MapVehicleIcons.For("SPAAG1");
            case MapGlyph.Sam: return MapVehicleIcons.For("Linebreaker_SAM");
            case MapGlyph.Radar: return MapVehicleIcons.For("RadarSAM1");
            case MapGlyph.Helicopter: return Vanilla("mapIcon_attackHelo1");
            case MapGlyph.Aircraft: return Vanilla("mapIcon_multirole1");
            case MapGlyph.Hull: return Vanilla("frigate1_mapIcon");
            default: return Vanilla("mapIcon_emplacement1");
        }
    }

    private static Sprite Vanilla(string name)
    {
        if (vanilla.TryGetValue(name, out Sprite cached)) return cached;
        if (!vanillaScanned)
        {
            Encyclopedia encyclopedia = Encyclopedia.i;
            if (encyclopedia != null)
            {
                IndexDefinitions(encyclopedia.aircraft);
                IndexDefinitions(encyclopedia.ships);
                IndexDefinitions(encyclopedia.buildings);
                IndexDefinitions(encyclopedia.vehicles);
                IndexDefinitions(encyclopedia.missiles);
            }
            if (!vanilla.ContainsKey(name))
            {
                vanillaScanned = encyclopedia != null;
                foreach (Sprite sprite in Resources.FindObjectsOfTypeAll<Sprite>())
                    if (sprite != null && sprite.name.Contains("mapIcon", StringComparison.OrdinalIgnoreCase) &&
                        !vanilla.ContainsKey(sprite.name)) vanilla.Add(sprite.name, sprite);
            }
        }
        return vanilla.TryGetValue(name, out Sprite found) ? found : null;
    }

    private static void IndexDefinitions<T>(IReadOnlyList<T> definitions) where T : UnitDefinition
    {
        if (definitions == null) return;
        for (int i = 0; i < definitions.Count; i++)
        {
            Sprite icon = definitions[i] != null ? definitions[i].mapIcon : null;
            if (icon != null && !vanilla.ContainsKey(icon.name))
                vanilla.Add(icon.name, icon);
        }
    }
}
