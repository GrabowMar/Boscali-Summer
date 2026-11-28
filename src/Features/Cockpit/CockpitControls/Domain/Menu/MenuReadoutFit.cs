using System.Collections.Generic;

namespace BoscaliSummer.Features.CockpitControls.Domain.Menu
{
    internal static class MenuReadoutFit
    {
        public static List<string> Wrap(string text, float width, IMenuMetrics m, MenuFont font, float t)
        {
            var lines = new List<string>(3);
            if (string.IsNullOrEmpty(text)) return lines;
            string line = "";
            float used = 0f, space = m.Width(" ", font) * t;
            foreach (string word in text.Split(' '))
            {
                float ww = m.Width(word, font) * t;
                if (line.Length == 0) { line = word; used = ww; }
                else if (used + space + ww <= width) { line += " " + word; used += space + ww; }
                else { lines.Add(line); line = word; used = ww; }
            }
            lines.Add(line);
            return lines;
        }
    }
}
