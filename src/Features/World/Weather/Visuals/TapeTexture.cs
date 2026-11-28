using UnityEngine;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal sealed class TapeTexture
    {
        public const int Rows = 11;

        private Texture2D texture;
        private Color[] pixels;
        private BakedTape source;
        private int builtRevision = -1;

        public static bool Supported => SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat);

        public Texture2D Texture => texture;

        public bool Update(BakedTape tape)
        {
            if (!Supported) return false;
            if (texture != null && ReferenceEquals(tape, source) && tape.Revision == builtRevision) return true;
            int n = tape.Texels;
            if (texture == null || texture.width != n)
            {
                if (texture != null) Object.Destroy(texture);
                texture = new Texture2D(n, Rows, TextureFormat.RGBAFloat, false, true)
                { name = "Boscali Weather Tape", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                pixels = new Color[n * Rows];
            }
            float[] data = tape.Data;
            int stride = SkyColumns.Count;
            for (int x = 0; x < n; x++)
                for (int c = 0; c < stride; c++)
                {
                    int row = SkyColumns.GpuRow[c];
                    if (row < 0) continue;
                    float v = data[x * stride + c];
                    int index = row * n + x;
                    Color p = pixels[index];
                    switch (SkyColumns.GpuChannel[c])
                    {
                        case 0: p.r = v; break;
                        case 1: p.g = v; break;
                        case 2: p.b = v; break;
                        default: p.a = v; break;
                    }
                    pixels[index] = p;
                }
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            source = tape;
            builtRevision = tape.Revision;
            return true;
        }

        public void Dispose()
        {
            if (texture != null) Object.Destroy(texture);
            texture = null;
            pixels = null;
            source = null;
            builtRevision = -1;
        }
    }
}
