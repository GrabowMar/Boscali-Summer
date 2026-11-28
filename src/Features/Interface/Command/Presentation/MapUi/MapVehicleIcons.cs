using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static partial class MapVehicleIcons
    {
        private const string Resource = "BoscaliSummer.Command.vehicle-map-icons.png";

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
            byte[] bytes = EmbeddedResources.ReadAll(typeof(MapVehicleIcons).Assembly, Resource, 4 * 1024 * 1024);
            if (bytes == null) return;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true)
            {
                name = "NOAvionics.VehicleIcons",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,

                mipMapBias = -.6f,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (texture.LoadImage(bytes, true) && texture.width >= Columns * Cell) sheet = texture;
            else UnityEngine.Object.Destroy(texture);
        }
    }
}
