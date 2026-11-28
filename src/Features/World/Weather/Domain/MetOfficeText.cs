using System;
using System.Globalization;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class MetOfficeText
    {
        public static string WindStrip(int fromDeg, float mps)
        {
            if (!(mps >= 0.3f) || float.IsInfinity(mps)) return "WIND CALM";
            return "WIND " + fromDeg.ToString("000", CultureInfo.InvariantCulture) + "° · " + AvNum.Fixed(mps, 0) + " M/S " + AvNum.Fixed(mps * 1.943844f, 0) + " KT";
        }

        public static string FrontWord(MetFrontKind kind) => kind switch
        {
            MetFrontKind.Warm => "WARM FRONT",
            MetFrontKind.Occluded => "OCCLUDED FRONT",
            MetFrontKind.Squall => "SQUALL LINE",
            _ => "COLD FRONT",
        };

        public static string Where(float km, float bearingDeg) => AvNum.Fixed(km, 0) + " KM " + WeatherWords.Cardinal(bearingDeg);

        public static string Cover(float cover01) => AvNum.PercentWhole(cover01);

        public static string LayerGroup(float cover, float baseMetres)
        {
            string oktas = WeatherMetar.Oktas(cover);
            return oktas.Length == 0 ? "" : oktas + WeatherMetar.Height(baseMetres);
        }

        public static string BaseKm(float metres) => AvNum.Fixed(metres / 1000f, 1) + " KM";

        public static string SkyHead(int skyNumber, string name) => skyNumber > 0 ? "#" + skyNumber + " " + name : name;

        public static string MissionClock(float seconds)
        {
            int s = seconds < 0f || float.IsNaN(seconds) ? 0 : (int)seconds;
            return "T+" + (s / 3600).ToString("00", CultureInfo.InvariantCulture) + ":" + (s / 60 % 60).ToString("00", CultureInfo.InvariantCulture) +
                ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        public static string Dtg(DateTime utc) =>
            utc.ToString("ddHHmm", CultureInfo.InvariantCulture) + "Z " + utc.ToString("MMM yy", CultureInfo.InvariantCulture).ToUpperInvariant();
    }
}
