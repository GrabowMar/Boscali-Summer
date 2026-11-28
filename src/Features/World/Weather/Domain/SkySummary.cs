using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class SkySummary
    {
        public const float OpaqueEffective = 0.5f;

        public const float PresentCover = 0.05f;

        public const float MinDeck = 250f, MaxDeck = 9500f;

        public const float RainBearing = 0.1f;

        public static void NativeDeck(float lowCover, float lowBase, float lowTop,
            float midCover, float midOpacity, float midBase, float midTop,
            float highCover, float highOpacity, float highBase, float highTop, out float deckBase, out float deckTop)
        {
            if (lowCover >= OpaqueEffective) { Pick(lowBase, lowTop, out deckBase, out deckTop); return; }
            if (midCover * midOpacity >= OpaqueEffective) { Pick(midBase, midTop, out deckBase, out deckTop); return; }
            if (highCover * highOpacity >= OpaqueEffective) { Pick(highBase, highTop, out deckBase, out deckTop); return; }
            if (lowCover >= PresentCover) { Pick(lowBase, lowTop, out deckBase, out deckTop); return; }
            if (midCover >= PresentCover) { Pick(midBase, midTop, out deckBase, out deckTop); return; }
            if (highCover >= PresentCover) { Pick(highBase, highTop, out deckBase, out deckTop); return; }
            Pick(lowBase, lowTop, out deckBase, out deckTop);
        }

        public static void RainLayer(float cellRain, float stratiformRain, float lowCover, float midEffective,
            float lowBase, float lowTop, float midBase, float midTop, out float rainBase, out float rainTop)
        {
            bool stratiformFromMid = stratiformRain >= RainBearing && cellRain < RainBearing && midEffective > lowCover;
            if (stratiformFromMid) { rainBase = midBase; rainTop = Math.Max(midBase, midTop); return; }
            rainBase = lowBase;
            rainTop = Math.Max(lowBase, lowTop);
        }

        private static void Pick(float layerBase, float layerTop, out float deckBase, out float deckTop)
        {
            deckBase = Scalar.Clamp(layerBase, MinDeck, MaxDeck);
            deckTop = Math.Max(deckBase, layerTop);
        }

        public static WeatherViewSample View(in WeatherPoint p, bool night)
        {
            float deckBase = Scalar.IsFinite(p.NativeDeck) ? p.NativeDeck : MinDeck;
            float deckTop = Scalar.IsFinite(p.NativeDeckTop) ? Math.Max(deckBase, p.NativeDeckTop) : deckBase;
            return new WeatherViewSample(Scalar.Clamp01(p.SkyCover), deckBase, deckTop, Scalar.Clamp01(p.RainRate / 20f), night);
        }
    }
}
