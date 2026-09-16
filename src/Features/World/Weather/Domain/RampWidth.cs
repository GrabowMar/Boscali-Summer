using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class RampWidth
    {
        public const float MinMetres = 12000f;

        public static float Metres(in SkyParams a, in SkyParams b, float markerPeakRain = 0f)
        {
            SkyParams.LerpEnds(a, b, out SkyParams ea, out SkyParams eb);
            SkyParams x = SkyParams.LerpBetween(ea, eb, 0f), y = SkyParams.LerpBetween(ea, eb, 1f);
            float dC = Max(Math.Abs(x.SheetCover - y.SheetCover), Math.Abs(x.CumulusCover - y.CumulusCover), Math.Abs(x.Mid.Cover - y.Mid.Cover),
                Math.Abs(x.High.Cover - y.High.Cover), Math.Abs(x.Convective - y.Convective));
            float dR = Math.Abs(x.StratRain - y.StratRain), rHi = Math.Max(x.StratRain, y.StratRain);
            float rcA = SkyMath.RainCover(x), rcB = SkyMath.RainCover(y);

            float dG = Math.Min(rcA, rcB) < 0.6f && Math.Max(rcA, rcB) > 0.3f ? Math.Abs(rcA - rcB) : 0f;
            float dB = Max(Math.Abs(x.CloudBase - y.CloudBase), Math.Abs(SkyArchetypes.DeckTop(x) - SkyArchetypes.DeckTop(y)), Math.Abs(x.DeckDepth - y.DeckDepth),
                Math.Abs(x.Mid.Base - y.Mid.Base), Math.Abs(x.Mid.Top - y.Mid.Top), Math.Abs(x.High.Base - y.High.Base), Math.Abs(x.High.Top - y.High.Top)) * 0.001f;
            float km = Max(12f, 16.9f * dC, 1.35f * (dR + 5f * rHi * dG), 2.25f * dB, 1.125f * markerPeakRain * dG);
            return km * 1000f;
        }

        private static float Max(float a, float b, float c, float d, float e)
        {
            float m = a;
            if (b > m) m = b;
            if (c > m) m = c;
            if (d > m) m = d;
            if (e > m) m = e;
            return m;
        }

        private static float Max(float a, float b, float c, float d, float e, float f, float g)
        {
            float m = Max(a, b, c, d, e);
            if (f > m) m = f;
            if (g > m) m = g;
            return m;
        }
    }
}
