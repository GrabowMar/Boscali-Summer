using System;
using System.Text;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class WeatherMetar
    {
        public const float FeetPerMetre = 3.28084f;

        public static string Oktas(float cover)
        {
            if (cover < 0.05f) return "";
            if (cover < 0.19f) return "FEW";
            if (cover < 0.44f) return "SCT";
            if (cover < 0.81f) return "BKN";
            return "OVC";
        }

        public static string Height(float metres)
        {
            int hundreds = (int)Math.Round(Math.Max(0f, metres) * FeetPerMetre / 100f);
            return Math.Min(999, hundreds).ToString("000");
        }

        public static string Rain(float mmPerHour)
        {
            if (mmPerHour < 0.1f) return "";
            return mmPerHour < 2.5f ? "-RA" : mmPerHour < 10f ? "RA" : "+RA";
        }

        public static string Line(in WeatherPoint p)
        {
            var text = new StringBuilder();
            void Group(float cover, float baseMetres)
            {
                string oktas = Oktas(cover);
                if (oktas.Length == 0) return;
                if (text.Length > 0) text.Append(' ');
                text.Append(oktas).Append(Height(baseMetres));
            }
            Group(p.LowCover, p.CloudBase);
            Group(p.MidCover, p.MidBase);
            Group(p.HighCover, p.HighBase);
            if (text.Length == 0) text.Append("SKC");
            bool climate = WeatherClimate.Local != null;
            string rain = Rain(p.RainRate);
            if (rain.Length > 0) text.Append(' ').Append(climate && WeatherClimate.Snow(p.Temperature) >= 0.5f ? rain.Replace("RA", "SN") : rain);
            if (p.LightningRate > 0.05f) text.Append(" TS");
            if (climate) text.Append(' ').Append(WeatherClimate.MetarDegrees(p.Temperature)).Append('/').Append(WeatherClimate.MetarDegrees(p.Dewpoint));
            return text.ToString();
        }
    }
}
