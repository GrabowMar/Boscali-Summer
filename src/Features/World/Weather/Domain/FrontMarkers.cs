using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal enum MarkerKind : byte { Warm = 0, Cold = 1, Squall = 2, Occluded = 3 }

    internal struct LineEffect
    {
        public float Rain;

        public float Gust, VeerDegrees, QnhDip;
    }

    internal readonly struct TapeMarker
    {
        public TapeMarker(MarkerKind kind, float s, float strength, int boundary)
        { Kind = kind; S = s; Strength = strength; Boundary = boundary; }

        public readonly MarkerKind Kind;
        public readonly float S, Strength;

        public readonly int Boundary;
    }

    internal static class FrontLine
    {
        public const float Reach = 60000f;

        private static readonly float[] RainTable = { 4f, 18f, 30f, 6f }, WidthTable = { 3000f, 2400f, 3900f, 3000f },
            GustTable = { 2f, 8f, 14f, 4f }, VeerTable = { 20f, 40f, 50f, 25f }, BiasTable = { 0f, 0.6f, 0.9f, 0.4f };

        public static float PeakRain(MarkerKind kind) => RainTable[(int)kind];

        public static float Sigma(MarkerKind kind) => WidthTable[(int)kind];

        public static float PeakGust(MarkerKind kind) => GustTable[(int)kind];

        public static float PeakVeer(MarkerKind kind) => VeerTable[(int)kind];

        public const float QnhDipHpa = 3f;

        public static float ConvectiveBias(MarkerKind kind) => BiasTable[(int)kind];

        public static float MinSegmentMetres(MarkerKind kind) => kind == MarkerKind.Cold || kind == MarkerKind.Squall ? 20000f : 12000f;

        public static LineEffect Line(MarkerKind kind, float d)
        {
            var e = new LineEffect();
            float sigma = Sigma(kind);
            if (!(Math.Abs(d) < Reach)) return e;
            e.Rain = PeakRain(kind) * WeatherMath.Gauss(d, sigma);
            e.Gust = PeakGust(kind) * WeatherMath.Gauss(d, 2f * sigma);
            e.VeerDegrees = PeakVeer(kind) * WeatherMath.Gauss(d, 3f * sigma);
            e.QnhDip = QnhDipHpa * WeatherMath.Gauss(d, 15000f);
            return e;
        }

        public static float BeadShape(float dKm) =>
            WeatherMath.Smoothstep(-10f, 0f, dKm) * (1f - WeatherMath.Smoothstep(15f, 30f, dKm));

        public static float Bias(MarkerKind kind, float dMetres) => ConvectiveBias(kind) * BeadShape(dMetres * 0.001f);
    }

    internal sealed class MarkerSet
    {
        public static readonly MarkerSet Empty = new MarkerSet(Array.Empty<TapeMarker>());

        public MarkerSet(TapeMarker[] markers) { Items = markers ?? Array.Empty<TapeMarker>(); }

        public TapeMarker[] Items { get; }
        public int Count => Items.Length;

        public float Distance(int index, float s, float slope) => (s - Items[index].S) / (float)Math.Sqrt(1f + slope * slope);

        public float BiasAt(float s, in TapeFrame frame, float x, float z)
        {
            float bias = 0f, slope = 0f;
            bool haveSlope = false;
            for (int i = 0; i < Items.Length; i++)
            {
                if (Math.Abs(s - Items[i].S) > 80000f) continue;
                if (!haveSlope) { slope = frame.MeanderSlope(frame.Across(x, z)); haveSlope = true; }
                bias += FrontLine.Bias(Items[i].Kind, Distance(i, s, slope)) * Items[i].Strength;
            }
            return bias;
        }
    }
}
