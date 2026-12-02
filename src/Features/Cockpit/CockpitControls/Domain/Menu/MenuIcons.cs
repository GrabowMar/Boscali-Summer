using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace BoscaliSummer.Features.CockpitControls.Domain.Menu
{
    internal enum IconOp : byte { Open, Closed, Filled, Ring, Disc, Arc }

    internal readonly struct IconPoly
    {
        public IconPoly(IconOp op, float[] points)
        {
            Op = op;
            Points = points;
        }

        public IconOp Op { get; }
        public bool Closed => Op == IconOp.Closed || Op == IconOp.Filled;
        public bool Filled => Op == IconOp.Filled;
        public float[] Points { get; }
    }

    internal static class MenuIcons
    {
        public const float Stroke = 1.75f;

        public static readonly Dictionary<string, IconPoly[]> Table = Load();

        // Line format: "<id> <o|c|f|r|d|a> <coords...>", 24x24 box, '#' comments allowed.
        private static Dictionary<string, IconPoly[]> Load()
        {
            var lists = new Dictionary<string, List<IconPoly>>(128);
            using (Stream s = typeof(MenuIcons).Assembly.GetManifestResourceStream("BoscaliSummer.CockpitControls.menu-icons.txt"))
            {
                if (s == null) return new Dictionary<string, IconPoly[]>();
                using (var reader = new StreamReader(s))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string trimmed = line.Trim();
                        if (trimmed.Length == 0 || trimmed[0] == '#') continue;
                        string[] f = trimmed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (f.Length < 3) continue;
                        IconOp op;
                        switch (f[1])
                        {
                            case "o": op = IconOp.Open; break;
                            case "c": op = IconOp.Closed; break;
                            case "f": op = IconOp.Filled; break;
                            case "r": op = IconOp.Ring; break;
                            case "d": op = IconOp.Disc; break;
                            case "a": op = IconOp.Arc; break;
                            default: continue;
                        }
                        var points = new float[f.Length - 2];
                        for (int i = 0; i < points.Length; i++)
                            points[i] = float.Parse(f[i + 2], CultureInfo.InvariantCulture);
                        if (!lists.TryGetValue(f[0], out List<IconPoly> polys))
                            lists[f[0]] = polys = new List<IconPoly>(4);
                        polys.Add(new IconPoly(op, points));
                    }
                }
            }
            var table = new Dictionary<string, IconPoly[]>(lists.Count);
            foreach (KeyValuePair<string, List<IconPoly>> e in lists)
                table[e.Key] = e.Value.ToArray();
            return table;
        }
    }
}
