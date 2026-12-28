using System;

namespace BoscaliSummer.Features.World.Domain;

// The two small tiling pictures the rain passes read instead of computing noise for every pixel (TerrainRain.shader).
internal static class RainTextures
{
    internal const int Size = 256;
    private const int StreakTexels = 34;
    // A tile is this many streaks long.
    internal const float StreaksToTile = (float)Size / StreakTexels;

    // RGBA: hollows of the ground, its slope along x and z around one half, and an uneven tone.
    internal static byte[] Ground(int seed)
    {
        float[] hollows = Fractal(seed, 4, 5), folds = Fractal(seed + 11, 6, 5), tone = Fractal(seed + 23, 3, 6);
        var pixels = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int i = y * Size + x;
                pixels[4 * i] = Byte(hollows[i]);
                pixels[4 * i + 1] = Byte(0.5f + 3f * (folds[y * Size + (x + Size - 1) % Size] - folds[y * Size + (x + 1) % Size]));
                pixels[4 * i + 2] = Byte(0.5f + 3f * (folds[(y + Size - 1) % Size * Size + x] - folds[(y + 1) % Size * Size + x]));
                pixels[4 * i + 3] = Byte(tone[i]);
            }
        return pixels;
    }

    // RG: thin streaks along y, each with a rank of its own.
    internal static byte[] Streaks(int seed)
    {
        const int count = 150;
        var pixels = new byte[Size * Size * 2];
        for (int i = 1; i < pixels.Length; i += 2) pixels[i] = 255;
        for (int k = 0; k < count; k++)
        {
            float atX = Hash(k, 1, seed) * Size, wide = 0.7f + 0.6f * Hash(k, 3, seed);
            int atY = (int)(Hash(k, 2, seed) * Size), tall = (int)(StreakTexels * (0.6f + 0.8f * Hash(k, 4, seed)));
            for (int j = 0; j < tall; j++)
            {
                float fade = (float)Math.Sin(Math.PI * (j + 0.5) / tall);
                for (int dx = -3; dx <= 3; dx++)
                {
                    float off = (float)Math.Floor(atX) + dx - atX;
                    byte shape = Byte(fade * (float)Math.Exp(-off * off / (wide * wide)));
                    int i = 2 * ((atY + j) % Size * Size + ((int)Math.Floor(atX) + dx + Size) % Size);
                    if (shape <= pixels[i]) continue;
                    pixels[i] = shape;
                    pixels[i + 1] = Byte((k + 0.5f) / count);
                }
            }
        }
        return pixels;
    }

    // Tiling value noise spread over the whole range.
    private static float[] Fractal(int seed, int cells, int octaves)
    {
        var field = new float[Size * Size];
        float low = float.MaxValue, high = float.MinValue;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float sum = 0f, weight = 0.5f;
                for (int o = 0, n = cells; o < octaves; o++, n *= 2, weight *= 0.5f)
                    sum += weight * Value(x * (float)n / Size, y * (float)n / Size, n, seed + o);
                field[y * Size + x] = sum;
                low = Math.Min(low, sum);
                high = Math.Max(high, sum);
            }
        for (int i = 0; i < field.Length; i++) field[i] = (field[i] - low) / (high - low);
        return field;
    }

    private static float Value(float x, float y, int wrap, int seed)
    {
        int ix = (int)x, iy = (int)y;
        float fx = WeatherMath.Smoothstep(0f, 1f, x - ix), fy = WeatherMath.Smoothstep(0f, 1f, y - iy);
        int jx = (ix + 1) % wrap, jy = (iy + 1) % wrap;
        float a = Hash(ix, iy, seed), b = Hash(jx, iy, seed), c = Hash(ix, jy, seed), d = Hash(jx, jy, seed);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    private static float Hash(int x, int y, int seed) => WeatherMath.Hash01(unchecked((uint)(x * 73856093 ^ seed * 19349663)), y);

    private static byte Byte(float value) => (byte)(255f * Math.Max(0f, Math.Min(1f, value)) + 0.5f);
}
