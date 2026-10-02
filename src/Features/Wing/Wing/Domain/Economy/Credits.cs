using System;
using System.Globalization;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal static class Credits
    {
        public static string Text(float millions) => Number(millions) + " CR";

        public static string Price(float millions) => millions <= 0f ? "FREE" : Text(millions);

        public static string Number(float v) =>
            Math.Abs(v) < 100f && Math.Abs(v - (float)Math.Round(v)) > 0.001f
                ? v.ToString("0.#", CultureInfo.InvariantCulture)
                : v.ToString("N0", CultureInfo.InvariantCulture);
    }
}
