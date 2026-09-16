using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal sealed class NoiseXform
    {
        public const int Low = 0, Mid = 1, High = 2, MidAligned = 4, HighAligned = 5, Layers = 6;

        public const float MaxOffset = 100000f;

        public static readonly NoiseXform Identity = new NoiseXform();

        private readonly float[] m = new float[Layers * 4];

        private NoiseXform()
        {
            for (int layer = 0; layer < Layers; layer++) m[layer * 4] = 1f;
            StreetSpacing = 3000f;
        }

        public NoiseXform(uint layoutSeed)
        {
            LayoutSeed = layoutSeed;
            for (int layer = 0; layer < Layers; layer++)
            {
                float angle = layer >= MidAligned ? 0f : WeatherMath.Hash01(layoutSeed, 0x70, layer) * 2f * (float)Math.PI;
                m[layer * 4] = (float)Math.Cos(angle);
                m[layer * 4 + 1] = (float)Math.Sin(angle);
                m[layer * 4 + 2] = WeatherMath.HashRange(layoutSeed, 0x71, layer, 0, 0f, MaxOffset);
                m[layer * 4 + 3] = WeatherMath.HashRange(layoutSeed, 0x72, layer, 0, 0f, MaxOffset);
            }
            StreetSpacing = WeatherMath.HashRange(layoutSeed, 0x73, 0, 0, 2500f, 4000f);
            StreetPhase = WeatherMath.Hash01(layoutSeed, 0x74) * 2f * (float)Math.PI;
        }

        public uint LayoutSeed { get; }

        public float StreetSpacing { get; }
        public float StreetPhase { get; }

        public float Cos(int layer) => m[layer * 4];
        public float Sin(int layer) => m[layer * 4 + 1];
        public float OffsetX(int layer) => m[layer * 4 + 2];
        public float OffsetZ(int layer) => m[layer * 4 + 3];

        public void Apply(float x, float z, int layer, out float nx, out float nz)
        {
            int i = layer * 4;
            nx = m[i] * x - m[i + 1] * z + m[i + 2];
            nz = m[i + 1] * x + m[i] * z + m[i + 3];
        }
    }
}
