using System;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal sealed class CloudMaps
    {
        internal const int NearSize = 256;
        internal const int FarSize = 128;
        // Moving tape: rebuild maps and shadows after this much drift (m), not every tick; the shader reads the live offset itself.
        internal const float DriftRebuild = 150f;

        internal const int EnvelopeSize = 128;
        internal const float VolumeTop = 16000f;

        internal const float BaseRange = 4096f;

        internal readonly byte[] Near = new byte[NearSize * NearSize * 4];
        internal readonly byte[] NearProfiles = new byte[NearSize * NearSize * 4];
        internal readonly byte[] Far = new byte[FarSize * FarSize * 4];
        internal readonly byte[] FarProfiles = new byte[FarSize * FarSize * 4];

        internal readonly byte[] Envelope = new byte[EnvelopeSize * EnvelopeSize * 4];

        internal float RainMaximum;
        internal int Revision;

        internal static CloudMaps Build(WeatherKey key, float time, float halfX, float halfZ, float hour,
            float nearHalf, float farHalf, TapeFixture fixture = null)
        {
            var snapshot = new WeatherField();
            snapshot.Build(key, time, halfX, halfZ, hour, moving: key.Dynamic);
            if (fixture != null) snapshot.UseFixtureTape(fixture.Sampler, fixture.Frame);
            var result = new CloudMaps();
            Fill(snapshot, nearHalf, NearSize, result.Near, result.NearProfiles, ref result.RainMaximum);
            Fill(snapshot, farHalf, FarSize, result.Far, result.FarProfiles, ref result.RainMaximum, areaMean: true);
            BuildEnvelope(result.Near, result.NearProfiles, result.Envelope);
            return result;
        }

        private static void Fill(WeatherField snapshot, float half, int size, byte[] pixels, byte[] profiles,
            ref float rainMaximum, bool areaMean = false)
        {
            float third = 2f * half / size / 3f;
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                float worldX = ((x + 0.5f) / size * 2f - 1f) * half;
                float worldZ = ((z + 0.5f) / size * 2f - 1f) * half;
                WeatherPoint p = snapshot.Sample(worldX, worldZ);
                float snow = SnowAt(p);
                if (areaMean) p = AreaMean(snapshot, worldX, worldZ, third, p, ref snow);

                float visualTop = Math.Max(p.LowTop, p.DeckTop) + p.BaseVariation;
                int i = (z * size + x) * 4;

                Word(visualTop / VolumeTop, out pixels[i + 3], out pixels[i + 1]);
                pixels[i] = Byte(p.BackgroundCover);
                pixels[i + 2] = Byte(p.CellShape);
                profiles[i] = Byte(snow);
                Word(p.CloudBase / BaseRange, out profiles[i + 2], out profiles[i + 1]);
                profiles[i + 3] = Byte(p.RainRate / 100f);
                rainMaximum = Math.Max(rainMaximum, profiles[i + 3] / 255f);
            }
        }

        private static WeatherPoint AreaMean(WeatherField snapshot, float x, float z, float third, WeatherPoint centre, ref float snow)
        {
            WeatherPoint mean = centre;
            float background = centre.BackgroundCover, shape = centre.CellShape;
            for (int k = 0; k < 9; k++)
            {
                if (k == 4) continue;
                WeatherPoint s = snapshot.Sample(x + (k % 3 - 1) * third, z + (k / 3 - 1) * third);
                background += s.BackgroundCover; shape += s.CellShape;
                mean.LowTop = Math.Max(mean.LowTop, s.LowTop);
                mean.DeckTop = Math.Max(mean.DeckTop, s.DeckTop);
                mean.RainRate = Math.Max(mean.RainRate, s.RainRate);
                mean.LowCover = Math.Max(mean.LowCover, s.LowCover);
                snow = Math.Max(snow, SnowAt(s));
            }
            mean.BackgroundCover = background / 9f;
            mean.CellShape = shape / 9f;
            return mean;
        }

        private static void BuildEnvelope(byte[] near, byte[] profiles, byte[] envelope)
        {
            const int reach = 3;
            int scale = NearSize / EnvelopeSize;
            for (int z = 0; z < EnvelopeSize; z++)
            for (int x = 0; x < EnvelopeSize; x++)
            {
                byte cover = 0, top = 0, bottom = 255;
                int x0 = Math.Max(0, x * scale - reach), x1 = Math.Min(NearSize - 1, x * scale + scale - 1 + reach);
                int z0 = Math.Max(0, z * scale - reach), z1 = Math.Min(NearSize - 1, z * scale + scale - 1 + reach);
                for (int zz = z0; zz <= z1; zz++)
                for (int xx = x0; xx <= x1; xx++)
                {
                    int i = (zz * NearSize + xx) * 4;
                    byte c = Math.Max(near[i], near[i + 2]);
                    if (c > cover) cover = c;

                    int crown = near[i + 3] + 6;
                    top = (byte)Math.Max(top, Math.Min(255, crown));
                    bottom = Math.Min(bottom, BaseToMapUnits(profiles[i + 2]));
                }
                int o = (z * EnvelopeSize + x) * 4;
                envelope[o] = cover;
                envelope[o + 1] = cover > 0 ? top : (byte)0;
                envelope[o + 2] = cover > 0 ? bottom : (byte)255;
                envelope[o + 3] = 255;
            }
        }

        // Surface precipitation phase: curtains whiten only when snow reaches the ground, matching the particles and METAR.
        private static float SnowAt(in WeatherPoint p) => WeatherClimate.Snow(p.Temperature);

        private static byte BaseToMapUnits(byte b) => (byte)(b * BaseRange / VolumeTop);

        private static byte Byte(float v) => (byte)(Math.Max(0f, Math.Min(1f, v)) * 255f + 0.5f);

        private static void Word(float v, out byte high, out byte low)
        {
            int word = (int)(Math.Max(0f, Math.Min(1f, v)) * 65535f + 0.5f);
            high = (byte)(word >> 8);
            low = (byte)(word & 255);
        }
    }
}
