using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace BoscaliSummer.Features.CockpitControls.Domain.Menu
{
    internal readonly struct IconPoly
    {
        public IconPoly(bool closed, bool filled, float[] points) { Closed = closed; Filled = filled; Points = points; }
        public bool Closed { get; }

        public bool Filled { get; }
        public float[] Points { get; }
    }

    internal static class MenuIcons
    {
        public const float Stroke = 2f;

        public static readonly Dictionary<string, IconPoly[]> Table = Load();

        // One polyline per line: "<id> <o|c|f> x y x y ..." (open, closed, closed+filled), 24x24 box.
        private static Dictionary<string, IconPoly[]> Load()
        {
            var lists = new Dictionary<string, List<IconPoly>>(89);
            using (Stream s = typeof(MenuIcons).Assembly.GetManifestResourceStream("BoscaliSummer.CockpitControls.menu-icons.txt"))
            {
                if (s == null) return new Dictionary<string, IconPoly[]>();
                using (var reader = new StreamReader(s))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string[] f = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (f.Length < 2) continue;
                        var points = new float[f.Length - 2];
                        for (int i = 0; i < points.Length; i++) points[i] = float.Parse(f[i + 2], CultureInfo.InvariantCulture);
                        if (!lists.TryGetValue(f[0], out List<IconPoly> polys)) lists[f[0]] = polys = new List<IconPoly>();
                        polys.Add(new IconPoly(f[1] != "o", f[1] == "f", points));
                    }
                }
            }
            var table = new Dictionary<string, IconPoly[]>(lists.Count);
            foreach (KeyValuePair<string, List<IconPoly>> e in lists) table[e.Key] = e.Value.ToArray();
            return table;
        }
    }
}
