using UnityEngine;
using static BoscaliSummer.Features.Nightjar.NightjarCockpitDisplays;

namespace BoscaliSummer.Features.Nightjar
{
    // The cockpit plates use a pilot-facing coordinate system (256px for standby, 512px for main repeaters).
    // Keep fine strokes and figure baselines consistent across all four instruments.
    internal static class NightjarInstrumentInk
    {
        internal static readonly Color32 White = new Color32(230, 238, 242, 255);
        internal static readonly Color32 Green = new Color32(64, 240, 136, 255);
        internal static readonly Color32 Cyan = new Color32(74, 232, 230, 255);
        internal static readonly Color32 Dim = new Color32(111, 134, 145, 255);
        internal static readonly Color32 Amber = new Color32(255, 159, 56, 255);
        internal static readonly Color32 Black = new Color32(4, 7, 10, 255);

        internal static void Line(Color32[] page, int x0, int y0, int x1, int y1, Color32 ink, int weight = 1, int pageWidth = 256)
        {
            int height = page.Length / pageWidth, dx = Mathf.Abs(x1 - x0), dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx - dy;
            while (true)
            {
                for (int j = 0; j < weight; j++)
                    if ((uint)x0 < pageWidth && (uint)(y0 + j) < height) page[(height - 1 - y0 - j) * pageWidth + x0] = ink;
                if (x0 == x1 && y0 == y1) break;
                int step = 2 * err;
                if (step > -dy) { err -= dy; x0 += sx; }
                if (step < dx) { err += dx; y0 += sy; }
            }
        }

        internal static void FillRect(Color32[] page, int x0, int y0, int x1, int y1, Color32 ink, int pageWidth = 512)
        {
            int height = page.Length / pageWidth;
            int minX = Mathf.Clamp(x0, 0, pageWidth - 1), maxX = Mathf.Clamp(x1, 0, pageWidth - 1);
            int minY = Mathf.Clamp(y0, 0, height - 1), maxY = Mathf.Clamp(y1, 0, height - 1);
            for (int y = minY; y <= maxY; y++)
            {
                int row = (height - 1 - y) * pageWidth;
                for (int x = minX; x <= maxX; x++) page[row + x] = ink;
            }
        }

        internal static void Needle(Color32[] page, int cx, int cy, int radius, float degrees, Color32 ink, int pageWidth = 256, int weight = 2)
        {
            float angle = degrees * Mathf.Deg2Rad;
            Line(page, cx, cy, cx + Mathf.RoundToInt(radius * Mathf.Sin(angle)),
                cy - Mathf.RoundToInt(radius * Mathf.Cos(angle)), ink, weight, pageWidth);
            int hub = weight > 2 ? 3 : 2;
            Line(page, cx - hub, cy, cx + hub, cy, White, weight, pageWidth);
        }

        internal static void Number(Color32[] page, Color32[] glyphs, int x, int top, string value, int width, Color32 ink, int pageWidth = 256)
        {
            int atlasWidth = Digits.Length * DigitWidth, height = DigitHeight * width / DigitWidth;
            int pageHeight = page.Length / pageWidth;
            foreach (char character in value)
            {
                int cell = Digits.IndexOf(character);
                if (cell >= 0)
                {
                    int cellX = cell * DigitWidth;
                    for (int row = 0; row < height; row++)
                    {
                        if ((uint)(top + row) >= pageHeight) continue;
                        int dest = (pageHeight - 1 - top - row) * pageWidth;
                        int sy0 = row * DigitHeight / height;
                        int sy1 = Mathf.Max(sy0 + 1, (row + 1) * DigitHeight / height);
                        for (int col = 0; col < width; col++)
                        {
                            if ((uint)(x + col) >= pageWidth) continue;
                            int sx0 = col * DigitWidth / width;
                            int sx1 = Mathf.Max(sx0 + 1, (col + 1) * DigitWidth / width);
                            int sum = 0, samples = 0;
                            for (int sy = sy0; sy < sy1 && sy < DigitHeight; sy++)
                            {
                                int srcRow = (DigitHeight - 1 - sy) * atlasWidth + cellX;
                                for (int sx = sx0; sx < sx1 && sx < DigitWidth; sx++)
                                {
                                    sum += glyphs[srcRow + sx].a;
                                    samples++;
                                }
                            }
                            if (samples > 0 && sum > 0)
                                page[dest + x + col] = Color32.Lerp(page[dest + x + col], ink, (sum / (float)samples) / 255f);
                        }
                    }
                }
                x += width;
            }
        }
    }
}
