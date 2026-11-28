using System;
using UnityEngine;

namespace BoscaliSummer.Core.Fx
{
    internal static class TextureBake
    {
        internal static Texture2D Make(string name, int w, int h, Func<int, int, Color32> pixel, bool linear = false, bool mips = false)
        {
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, mips, linear)
                { name = name, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    pixels[y * w + x] = pixel(x, y);
            texture.SetPixels32(pixels);
            texture.Apply(mips, true);
            return texture;
        }
    }
}
