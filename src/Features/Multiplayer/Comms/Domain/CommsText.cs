using System;
using System.Globalization;
using System.Text;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Comms.Domain
{
    internal static class CommsText
    {
        public const int MaxLabel = 18;
        public const int MaxName = 20;

        public static string Clean(string text, int max, bool upper = true)
        {
            if (string.IsNullOrEmpty(text) || max <= 0) return "";

            var builder = new StringBuilder(Math.Min(text.Length, max));
            bool pendingSpace = false;
            for (int i = 0; i < text.Length && builder.Length < max; i++)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = builder.Length > 0;
                    continue;
                }
                if (c == '<' || c == '>' || char.IsControl(c) || char.IsSurrogate(c)) continue;

                if (pendingSpace)
                {
                    pendingSpace = false;
                    builder.Append(' ');
                    if (builder.Length >= max) break;
                }
                builder.Append(upper ? char.ToUpperInvariant(c) : c);
            }
            return builder.ToString().TrimEnd(' ');
        }

        public static string Name(string name)
        {
            string clean = Clean(name, MaxName);
            return clean.Length > 0 ? clean : "PILOT";
        }

        public static string Grid(float x, float z) => Km(x) + " / " + Km(z);

        public static string BearingRange(float fromX, float fromZ, float toX, float toZ, bool metric)
        {
            return "BRG " + Bearing(fromX, fromZ, toX, toZ).ToString("000", CultureInfo.InvariantCulture) + " · " +
                   Distance(Scalar.Distance2D(toX, toZ, fromX, fromZ), metric);
        }

        public static string Distance(float metres, bool metric)
        {
            if (float.IsNaN(metres) || float.IsInfinity(metres)) return "—";
            if (metric)
            {
                return metres < 1000f
                    ? Math.Round(metres).ToString("0", CultureInfo.InvariantCulture) + " M"
                    : (metres / 1000f).ToString(metres < 100000f ? "0.0" : "0", CultureInfo.InvariantCulture) + " KM";
            }
            float nm = metres / 1852f;
            return nm.ToString(nm < 100f ? "0.0" : "0", CultureInfo.InvariantCulture) + " NM";
        }

        public static int Bearing(float fromX, float fromZ, float toX, float toZ)
        {
            double degrees = Math.Atan2(toX - fromX, toZ - fromZ) * 180.0 / Math.PI;
            int rounded = (int)Math.Round(degrees);
            return ((rounded % 360) + 360) % 360;
        }

        private static string Km(float metres)
        {
            if (float.IsNaN(metres) || float.IsInfinity(metres)) return "—";
            return (metres / 1000f).ToString("0.0", CultureInfo.InvariantCulture);
        }
    }
}
