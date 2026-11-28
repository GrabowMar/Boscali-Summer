using System.Globalization;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Ground;

namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal static class WmcWords
    {
        public static string ScopeText(string label, int members)
        {
            string n = members.ToString(CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(label) || label == "WING") return "WING · " + n;
            if (label.StartsWith("ELEMENT", System.StringComparison.Ordinal)) return label + " · " + n;
            int numbers = 0;
            foreach (char ch in label)
                if (ch == '#') numbers++;
            return numbers > 3 ? n + " AIRCRAFT" : label;
        }

        public static string Cue(MapMode mode)
        {
            switch (mode)
            {
                case MapMode.Off: return null;
                case MapMode.Attack: return "RIGHT-CLICK AN ENEMY · SHIFT ADDS";
                case MapMode.Route: return "RIGHT-CLICK TO ADD POINTS";
                default: return "RIGHT-CLICK A POINT";
            }
        }

        public static string Banner(MapMode mode) => mode == MapMode.Off ? null : "ARMED " + MapOrders.Label(mode) + " · " + Cue(mode);

        private static readonly System.Collections.Generic.Dictionary<string, string> shapeCodes =
            new System.Collections.Generic.Dictionary<string, string>
            {
                { "echelon-right", "ECH R" }, { "echelon-left", "ECH L" }, { "line-abreast", "ABREAST" }, { "trail", "TRAIL" },
                { "vic", "VIC" }, { "finger-four-right", "FNGR R" }, { "finger-four-left", "FNGR L" }, { "diamond", "DIAMOND" },
                { "box", "BOX" }, { "ladder", "LADDER" }, { "combat-spread", "SPREAD" }, { "fluid-four", "FLUID 4" },
                { "wall", "WALL" }, { "offset-box", "OFF BOX" }, { "card", "CARD" }, { "staggered-trail", "STG TRL" },
                { "echelon-staggered", "ECH STG" }, { "heavy-stream", "STREAM" }, { "high-cover", "HI COVER" },
                { "low-cover", "LO COVER" }, { "sweep-ahead", "SWEEP" }, { "close-escort", "CLOSE" },
            };

        public static string Shape(string id, string name)
        {
            if (id != null && shapeCodes.TryGetValue(id, out string code)) return code;
            if (string.IsNullOrEmpty(name)) return WmcText.Unknown;
            int bracket = name.IndexOf('(');
            string plain = (bracket > 0 ? name.Substring(0, bracket) : name).Trim().ToUpperInvariant();
            return plain.Length <= 8 ? plain : plain.Substring(0, 8).TrimEnd();
        }

        public static string Altitude(float metres) =>
            float.IsNaN(metres) || float.IsInfinity(metres) ? WmcText.Unknown
                : System.Math.Round(metres).ToString("#,##0", CultureInfo.InvariantCulture) + " m";

        public static string Speed(float metresPerSecond) =>
            float.IsNaN(metresPerSecond) || float.IsInfinity(metresPerSecond) ? WmcText.Unknown
                : System.Math.Round(metresPerSecond * 3.6f).ToString("0", CultureInfo.InvariantCulture) + " km/h";
    }
}
