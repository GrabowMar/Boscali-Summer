using UnityEngine;

namespace BoscaliSummer.Core.Util
{
    internal static partial class PngSprites
    {
        internal static bool TryLoad(byte[] data, int maxDimension, string name, out Texture2D texture, out Sprite sprite)
        {
            sprite = null;
            if (!TryLoadTexture(data, maxDimension, name, out texture)) return false;

            Sprite created = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 100f);
            if (created == null)
            {
                Object.Destroy(texture);
                texture = null;
                return false;
            }
            created.name = name + "Sprite";
            sprite = created;
            return true;
        }

        // RGBA32 sRGB, no mips, bilinear, clamp, non-readable.
        internal static bool TryLoadTexture(byte[] data, int maxDimension, string name, out Texture2D texture)
        {
            texture = null;
            if (!IsSupported(data, maxDimension, out int width, out int height)) return false;

            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false, false)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            if (!ImageConversion.LoadImage(decoded, data, true) || decoded.width != width || decoded.height != height)
            {
                Object.Destroy(decoded);
                return false;
            }
            texture = decoded;
            return true;
        }
    }
}
