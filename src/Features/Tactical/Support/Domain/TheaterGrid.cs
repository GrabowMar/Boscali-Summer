using System;
using System.Globalization;

namespace BoscaliSummer.Features.Support.Domain
{
    internal static class TheaterGrid
    {
        public static string Kilometres(double x, double z) => Km(x) + " / " + Km(z) + " KM";

        public static string Km(double metres)
        {
            if (!double.IsFinite(metres)) return "—";
            double km = metres / 1000.0;
            return Math.Abs(km) >= 100.0
                ? Math.Round(km).ToString("0", CultureInfo.InvariantCulture)
                : km.ToString("0.0", CultureInfo.InvariantCulture);
        }
    }
}
