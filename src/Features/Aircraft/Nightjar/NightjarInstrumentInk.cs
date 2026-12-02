using UnityEngine;
using static BoscaliSummer.Features.Nightjar.NightjarCockpitDisplays;

namespace BoscaliSummer.Features.Nightjar
{
    // The cockpit plates use a 256-pixel wide pilot-facing coordinate system.
    // Keep fine strokes and figure baselines consistent between all four instruments.
    internal static class NightjarInstrumentInk
    {
        internal static readonly Color32 White = new Color32(227, 229, 217, 255);
        internal static readonly Color32 Green = new Color32(156, 222, 121, 255);
        internal static readonly Color32 Dim = new Color32(140, 154, 153, 255);
        internal static readonly Color32 Amber = new Color32(235, 172, 88, 255);
        internal static readonly Color32 Black = new Color32(8, 13, 16, 255);

        internal static void Line(Color32[] page, int x0, int y0, int x1, int y1, Color32 ink, int weight = 1)
        {
            int height = page.Length / 256, dx = Mathf.Abs(x1 - x0), dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx - dy;
            while (true)
            {
                for (int j = 0; j < weight; j++)
                    if ((uint)x0 < 256 && (uint)(y0 + j) < height) page[(height-1-y0-j)*256+x0] = ink;
                if (x0 == x1 && y0 == y1) break;
                int step = 2 * err;
                if (step > -dy) { err -= dy; x0 += sx; }
                if (step < dx) { err += dx; y0 += sy; }
            }
        }

        internal static void Needle(Color32[] page, int cx, int cy, int radius, float degrees, Color32 ink)
        {
            float angle = degrees * Mathf.Deg2Rad;
            Line(page, cx, cy, cx + Mathf.RoundToInt(radius * Mathf.Sin(angle)),
                cy - Mathf.RoundToInt(radius * Mathf.Cos(angle)), ink, 2);
            Line(page, cx-2, cy, cx+2, cy, White, 2);
        }

        internal static void Number(Color32[] page, Color32[] glyphs, int x, int top, string value, int width, Color32 ink)
        {
            int atlasWidth = Digits.Length * DigitWidth, height = DigitHeight * width / DigitWidth;
            int pageHeight = page.Length / 256;
            foreach (char character in value)
            {
                int cell = Digits.IndexOf(character);
                if (cell >= 0)
                    for (int row = 0; row < height; row++)
                    {
                        if ((uint)(top+row) >= pageHeight) continue;
                        int dest = (pageHeight-1-top-row)*256;
                        int src = (DigitHeight-1-row*DigitHeight/height)*atlasWidth+cell*DigitWidth;
                        for (int col = 0; col < width; col++)
                        {
                            if ((uint)(x+col) >= 256) continue;
                            int i = src+col*DigitWidth/width;
                            int span = Mathf.Max(0, DigitWidth/width-1);
                            byte alpha = glyphs[i].a;
                            if (span > 0) alpha = (byte)((alpha + glyphs[i+span].a +
                                glyphs[i+atlasWidth*(row == 0 ? 0 : span)].a) / 3);
                            if (alpha > 0) page[dest+x+col] = Color32.Lerp(page[dest+x+col], ink, alpha/255f);
                        }
                    }
                x += width;
            }
        }
    }
}
