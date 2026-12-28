using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Cuts a ground vehicle's own top-down map icon from the mod's icon sheet by prefab name; returns nothing for unknown
/// vehicles, and the caller falls back to a class symbol.
/// </summary>
internal static class MapVehicleIcons
{
    private const string Resource = "BoscaliSummer.Command.vehicle-map-icons.png";
    private const int Cell = 64;
    private const int Columns = 8;

    private static readonly string[] Names =
    {
        "6x6_1_AA",
        "6x6_1_APC",
        "6x6_1_AT",
        "6x6_1_IFV",
        "AFV8_APC",
        "AFV8_IFV",
        "AFV8_SAM",
        "CRAMTrailer1",
        "HLT-FC",
        "HLT-FT",
        "HLT-L",
        "HLT-M",
        "HLT-MArt",
        "HLT-R",
        "HLT-T",
        "LaserTrailer1",
        "LCV45",
        "LightTruck1_AA",
        "LightTruck1_AT",
        "Linebreaker_APC",
        "Linebreaker_IFV",
        "Linebreaker_SAM",
        "MBT",
        "MBT1",
        "RadarContainer1",
        "RadarSAM1",
        "SAMTrailer1",
        "SAMTurret1",
        "SPAAG1",
        "SPAAG2",
        "Truck2-CRAM",
        "Truck2-FC",
        "Truck2-FT",
        "Truck2-L",
        "Truck2-LADS",
        "Truck2-M",
        "Truck2-MLRS",
        "Truck2-MRAP",
        "Truck2-R",
        "Truck2-RSAM",
        "Truck2-T",
        "Truck2-TBM",
        "Truck2-TBM-N",
        "UGV1_grenade",
        "UGV1_SAM",
        "UGVDozer1",
    };

    private static readonly Dictionary<string, Sprite> sprites =
        new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
    private static Texture2D sheet;
    private static bool loaded;

    internal static Sprite For(string prefab)
    {
        if (string.IsNullOrEmpty(prefab)) return null;
        if (!loaded) Load();
        if (sheet == null) return null;
        if (sprites.TryGetValue(prefab, out Sprite sprite)) return sprite;
        int index = Array.FindIndex(Names, name => string.Equals(name, prefab, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            var cell = new Rect(index % Columns * Cell, sheet.height - (index / Columns + 1) * Cell, Cell, Cell);
            sprite = Sprite.Create(sheet, cell, new Vector2(.5f, .5f), Cell, 0, SpriteMeshType.FullRect);
            sprite.name = "NOAvionics.VehicleIcon." + Names[index];
            sprite.hideFlags = HideFlags.HideAndDontSave;
        }
        sprites[prefab] = sprite;
        return sprite;
    }

    private static void Load()
    {
        loaded = true;
        byte[] bytes = AssetStore.Bytes(Resource, 4 * 1024 * 1024);
        if (bytes == null) return;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true)
        {
            name = "NOAvionics.VehicleIcons",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            mipMapBias = -.6f,
            hideFlags = HideFlags.HideAndDontSave,
        };
        if (texture.LoadImage(bytes, true) && texture.width >= Columns * Cell) sheet = texture;
        else UnityEngine.Object.Destroy(texture);
    }
}
