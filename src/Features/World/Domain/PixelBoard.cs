using System;

namespace BoscaliSummer.Features.World.Domain;

// A small picture to draw on by hand: boxes, lines and letters of 5 by 7 dots. The live screens aboard Clause Nine are drawn on one.
// Places count from the upper left corner; a dot that is all zero lets the painted screen underneath show through.
internal sealed class PixelBoard
{
    internal const int Width = 320, Height = 180, Letter = 6, Line = 9;

    // Rows of five bits from the top down, for the characters from the space to Z.
    private static readonly ulong[] Font =
    {
        0x0, 0x108421004, 0x294A00000, 0x295F57D4A, 0x11F4717C4, 0x632222263, 0x32544564D, 0x108400000, 0x88842082, 0x208210888,
        0x9575480, 0x84F9080, 0x3088, 0xF8000, 0x18C, 0x2222200, 0x3A33AE62E, 0x11842108E, 0x3A213221F, 0x78217043E,
        0x8CA97C42, 0x7E1E0862E, 0x1910F462E, 0x7C2222108, 0x3A317462E, 0x3A317844C, 0x18C03180, 0x18C03088, 0x88882082, 0x1F07C00,
        0x208208888, 0x3A2111004, 0x3A37ADE0E, 0x3A31FC631, 0x7A31F463E, 0x3A308422E, 0x7A318C63E, 0x7E10F421F, 0x7E10F4210, 0x3A30BC62E,
        0x4631FC631, 0x38842108E, 0x1C4210A4C, 0x4654C5251, 0x42108421F, 0x4775AC631, 0x4735ACE31, 0x3A318C62E, 0x7A31F4210, 0x3A318D64D,
        0x7A31F5251, 0x3E107043E, 0x7C8421084, 0x46318C62E, 0x46318C544, 0x4631AD771, 0x462A22A31, 0x462A21084, 0x7C222221F,
    };

    // Red in the lowest byte, then green, blue and alpha; the lowest row first, as a texture wants it.
    internal readonly uint[] Dots = new uint[Width * Height];

    internal static uint Rgb(int rgb) => 0xFF000000u | (uint)((rgb & 0xFF) << 16 | (rgb & 0xFF00) | (rgb >> 16 & 0xFF));

    internal static uint Mix(uint a, uint b, float t)
    {
        t = t < 0f ? 0f : t > 1f ? 1f : t;
        uint mixed = 0;
        for (int shift = 0; shift < 32; shift += 8)
        {
            float x = a >> shift & 0xFF, y = b >> shift & 0xFF;
            mixed |= (uint)(x + (y - x) * t + .5f) << shift;
        }
        return mixed;
    }

    internal void Clear(uint colour = 0) => Array.Fill(Dots, colour);

    internal void Dot(int x, int y, uint colour)
    {
        if ((uint)x < Width && (uint)y < Height) Dots[(Height - 1 - y) * Width + x] = colour;
    }

    internal void Box(float x, float y, float width, float height, uint colour)
    {
        int x0 = Math.Max((int)x, 0), x1 = Math.Min((int)(x + width), Width), y0 = Math.Max((int)y, 0), y1 = Math.Min((int)(y + height), Height);
        if (x1 <= x0) return;
        for (int row = y0; row < y1; row++) Array.Fill(Dots, colour, (Height - 1 - row) * Width + x0, x1 - x0);
    }

    internal void Frame(float x, float y, float width, float height, uint colour)
    {
        Box(x, y, width, 1, colour);
        Box(x, y + height - 1, width, 1, colour);
        Box(x, y, 1, height, colour);
        Box(x + width - 1, y, 1, height, colour);
    }

    // From one colour at the top to another at the bottom.
    internal void Fade(float y, float height, uint top, uint bottom)
    {
        for (int row = 0; row < height; row++) Box(0, y + row, Width, 1, Mix(top, bottom, row / height));
    }

    internal void Stroke(float x0, float y0, float x1, float y1, uint colour)
    {
        float dx = x1 - x0, dy = y1 - y0;
        int steps = Math.Min(2 * (Width + Height), (int)MathF.Ceiling(MathF.Max(MathF.Abs(dx), MathF.Abs(dy))));
        for (int i = 0; i <= steps; i++)
            Dot((int)MathF.Round(x0 + dx * i / Math.Max(steps, 1)), (int)MathF.Round(y0 + dy * i / Math.Max(steps, 1)), colour);
    }

    internal void Disc(float x, float y, float r, uint colour)
    {
        for (int row = (int)MathF.Ceiling(y - r); row <= y + r; row++)
        {
            float half = MathF.Sqrt(MathF.Max(0f, r * r - (row - y) * (row - y)));
            Box(MathF.Round(x - half), row, MathF.Round(2f * half) + 1f, 1, colour);
        }
    }

    internal void Ring(float x, float y, float r, uint colour)
    {
        int steps = (int)(r * 6.3f) + 8;
        for (int i = 0; i < steps; i++)
        {
            float a = i * 2f * MathF.PI / steps;
            Dot((int)MathF.Round(x + r * MathF.Cos(a)), (int)MathF.Round(y + r * MathF.Sin(a)), colour);
        }
    }

    internal void Text(float x, float y, string text, uint colour, int scale = 1)
    {
        foreach (char c in text)
        {
            int n = (c is >= 'a' and <= 'z' ? c - 32 : c) - 32;
            ulong rows = n >= 0 && n < Font.Length ? Font[n] : Font['?' - 32];
            for (int bit = 34; rows != 0 && bit >= 0; bit--)
                if ((rows >> bit & 1) != 0) Box(x + (34 - bit) % 5 * scale, y + (34 - bit) / 5 * scale, scale, scale, colour);
            x += Letter * scale;
        }
    }

    internal void Middle(float y, string text, uint colour, int scale = 1) => Text((Width - text.Length * Letter * scale) / 2, y, text, colour, scale);

    internal void Right(float x, float y, string text, uint colour, int scale = 1) => Text(x - text.Length * Letter * scale, y, text, colour, scale);

    internal void Gauge(float x, float y, float width, float height, float value, uint colour, uint edge)
    {
        Frame(x, y, width, height, edge);
        Box(x + 2, y + 2, (width - 4) * MathF.Min(MathF.Max(value, 0f), 1f), height - 4, colour);
    }
}
