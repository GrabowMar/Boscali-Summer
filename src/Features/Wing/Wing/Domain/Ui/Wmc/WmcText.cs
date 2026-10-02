using System;
using System.Globalization;

namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal static class WmcText
    {
        public const string Unknown = "—";

        public static string Clock(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds)) return Unknown;
            int s = Math.Max(0, (int)seconds);
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", s / 60, s % 60);
        }

        public static string N(int v) => v.ToString(CultureInfo.InvariantCulture);

        public static string Km(float metres) =>
            (metres / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km";

        public static string Percent(float fraction) =>
            float.IsNaN(fraction) ? Unknown : ((int)Math.Round(fraction * 100f)).ToString(CultureInfo.InvariantCulture) + "%";

        public static string Cut(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || max <= 0) return "";
            if (s.Length <= max) return s;
            int cut = s.LastIndexOf(' ', max);
            string t = cut > 0 ? s.Substring(0, cut) : s.Substring(0, max);
            int open = t.LastIndexOf('(');
            if (open > 0 && t.IndexOf(')', open) < 0) t = t.Substring(0, open);
            return t.TrimEnd(' ', '·');
        }
    }
}
