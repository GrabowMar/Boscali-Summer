using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal static class CloudNoise3D
    {
        private const int ValueOctaves = 4;
        private const int BaseWorleyOctaves = 3;
        private const int DetailWorleyOctaves = 2;
        private const int BasePeriod = 4;
        private const int DetailPeriod = 8;

        private const int FinePeriod = 12;
        private const int FineWorleyOctaves = 3;

        public static byte[] Generate(int size, int seed)
        {
            int count = size * size * size;
            float[] baseShape = new float[count];
            float[] detail = new float[count];
            float[] fine = new float[count];
            byte[] bytes = new byte[count * 4];

            float inv = 1f / size;
            int index = 0;

            for (int z = 0; z < size; z++)
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++, index++)
                    {
                        float fx = x * inv;
                        float fy = y * inv;
                        float fz = z * inv;

                        float value = ValueFbm(fx, fy, fz, seed);
                        float billow = WorleyFbm(fx, fy, fz, BasePeriod, BaseWorleyOctaves, seed + 101, out float lobe);
                        bytes[index * 4 + 2] = (byte)(lobe * 255f);

                        baseShape[index] = (value - (billow - 1f)) / (2f - billow);
                        detail[index] = WorleyFbm(fx, fy, fz, DetailPeriod, DetailWorleyOctaves, seed + 313, out _);
                        fine[index] = WorleyFbm(fx, fy, fz, FinePeriod, FineWorleyOctaves, seed + 577, out _);
                    }
                }
            }

            Normalise(baseShape);
            Normalise(detail);
            Normalise(fine);

            for (int i = 0; i < count; i++)
            {
                byte r = (byte)(baseShape[i] * 255f);
                byte g = (byte)(detail[i] * 255f);
                int o = i * 4;
                bytes[o + 0] = r;
                bytes[o + 1] = g;
                bytes[o + 3] = (byte)(fine[i] * 255f);
            }

            return bytes;
        }

        /// <summary>
        /// Generates a tileable 3D detail volume for cloud sculpting and wispy edges:
        /// R = primary Worley billows, G = Nubis alligator / ridged Worley crevices, B = fine Worley rim erosion, A = 3D divergence-free curl-warped wispy FBM.
        /// </summary>
        public static byte[] GenerateDetail(int size, int seed)
        {
            int count = size * size * size;
            float[] chR = new float[count];
            float[] chG = new float[count];
            float[] chB = new float[count];
            float[] chA = new float[count];
            byte[] bytes = new byte[count * 4];

            float inv = 1f / size;
            float eps = 0.5f * inv;
            float inv2Eps = 1f / (2f * eps);
            int index = 0;

            for (int z = 0; z < size; z++)
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++, index++)
                    {
                        float fx = x * inv;
                        float fy = y * inv;
                        float fz = z * inv;

                        chR[index] = WorleyFbm(fx, fy, fz, 4, 3, seed + 17, out _);
                        chG[index] = AlligatorWorleyFbm(fx, fy, fz, 8, 3, seed + 193);
                        chB[index] = WorleyWeightedFbm(fx, fy, fz, 14, 2, 0.68f, 0.32f, seed + 419);

                        // True 3D divergence-free curl from 3 smooth periodic scalar potential fields.
                        float dPzdy = (ValueFbmPeriod(fx, fy + eps, fz, 6, 2, seed + 757) - ValueFbmPeriod(fx, fy - eps, fz, 6, 2, seed + 757)) * inv2Eps;
                        float dPydz = (ValueFbmPeriod(fx, fy, fz + eps, 6, 2, seed + 743) - ValueFbmPeriod(fx, fy, fz - eps, 6, 2, seed + 743)) * inv2Eps;
                        float dPxdz = (ValueFbmPeriod(fx, fy, fz + eps, 6, 2, seed + 733) - ValueFbmPeriod(fx, fy, fz - eps, 6, 2, seed + 733)) * inv2Eps;
                        float dPzdx = (ValueFbmPeriod(fx + eps, fy, fz, 6, 2, seed + 757) - ValueFbmPeriod(fx - eps, fy, fz, 6, 2, seed + 757)) * inv2Eps;
                        float dPydx = (ValueFbmPeriod(fx + eps, fy, fz, 6, 2, seed + 743) - ValueFbmPeriod(fx - eps, fy, fz, 6, 2, seed + 743)) * inv2Eps;
                        float dPxdy = (ValueFbmPeriod(fx, fy + eps, fz, 6, 2, seed + 733) - ValueFbmPeriod(fx, fy - eps, fz, 6, 2, seed + 733)) * inv2Eps;

                        float curlX = (dPzdy - dPydz) * 0.018f;
                        float curlY = (dPxdz - dPzdx) * 0.018f;
                        float curlZ = (dPydx - dPxdy) * 0.018f;

                        float wx = fx + curlX;
                        float wy = fy + curlY;
                        float wz = fz + curlZ;
                        wx -= (float)Math.Floor(wx);
                        wy -= (float)Math.Floor(wy);
                        wz -= (float)Math.Floor(wz);

                        float val = ValueFbmPeriod(wx, wy, wz, 6, 3, seed + 821);
                        float wor = WorleyFbm(wx, wy, wz, 6, 3, seed + 887, out _);
                        chA[index] = val * 0.55f + wor * 0.45f;
                    }
                }
            }

            Normalise(chR);
            Normalise(chG);
            Normalise(chB);
            Normalise(chA);

            for (int i = 0; i < count; i++)
            {
                int o = i * 4;
                bytes[o + 0] = (byte)(chR[i] * 255f);
                bytes[o + 1] = (byte)(chG[i] * 255f);
                bytes[o + 2] = (byte)(chB[i] * 255f);
                bytes[o + 3] = (byte)(chA[i] * 255f);
            }

            return bytes;
        }

        private static float AlligatorWorleyFbm(float x, float y, float z, int basePeriod, int octaves, int seed)
        {
            float sum = 0f, amplitude = 1f, total = 0f;
            int period = basePeriod;
            for (int octave = 0; octave < octaves; octave++)
            {
                WorleyF1F2(x * period, y * period, z * period, period, seed + octave, out float f1, out float f2);
                float ridge = (f2 - f1) * 1.45f;
                if (ridge > 1f) ridge = 1f;
                else if (ridge < 0f) ridge = 0f;
                float cell = 0.52f * (1f - f1) + 0.48f * ridge;
                sum += cell * amplitude;
                total += amplitude;
                amplitude *= 0.5f;
                period *= 2;
            }
            float result = sum / total;
            return result < 0f ? 0f : (result > 1f ? 1f : result);
        }

        private static void WorleyF1F2(float x, float y, float z, int period, int seed, out float f1, out float f2)
        {
            int xi = (int)Math.Floor(x);
            int yi = (int)Math.Floor(y);
            int zi = (int)Math.Floor(z);
            var ax = new Axis(xi, x, period, 374761393);
            var ay = new Axis(yi, y, period, 668265263);
            var az = new Axis(zi, z, period, 1440662683);
            int seedShare = unchecked(seed * 1274126177);
            float best1 = float.MaxValue;
            float best2 = float.MaxValue;

            for (int rz = 0; rz < 3; rz++)
            {
                float lz = az.Low(rz);
                if (lz >= best2) break;
                int dz = az.Delta(rz);
                for (int ry = 0; ry < 3; ry++)
                {
                    float ly = ay.Low(ry);
                    if (ly + lz >= best2) break;
                    int dy = ay.Delta(ry);
                    for (int rx = 0; rx < 3; rx++)
                    {
                        if (ax.Low(rx) + ly + lz >= best2) break;
                        int dx = ax.Delta(rx);
                        int h = HashCell(ax.Share(rx) + ay.Share(ry) + az.Share(rz) + seedShare);
                        float ox = xi + dx + Fraction[h & 1023] - x;
                        float oy = yi + dy + Fraction[(h >> 10) & 1023] - y;
                        float oz = zi + dz + Fraction[(h >> 20) & 1023] - z;
                        float d = ox * ox + oy * oy + oz * oz;
                        if (d < best1)
                        {
                            best2 = best1;
                            best1 = d;
                        }
                        else if (d < best2)
                        {
                            best2 = d;
                        }
                    }
                }
            }

            f1 = (float)Math.Sqrt(best1);
            if (f1 > 1f) f1 = 1f;
            f2 = (float)Math.Sqrt(best2);
            if (f2 > 1f) f2 = 1f;
        }

        private static float WorleyWeightedFbm(float x, float y, float z, int basePeriod, int octaves, float w0, float w1, int seed)
        {
            float sum = 0f, amplitude = w0, total = 0f;
            int period = basePeriod;
            for (int octave = 0; octave < octaves; octave++)
            {
                float value = 1f - Worley(x * period, y * period, z * period, period, seed + octave);
                sum += value * amplitude;
                total += amplitude;
                amplitude = octave == 0 ? w1 : amplitude * 0.5f;
                period *= 2;
            }
            float result = sum / total;
            return result < 0f ? 0f : (result > 1f ? 1f : result);
        }

        private static float ValueFbmPeriod(float x, float y, float z, int basePeriod, int octaves, int seed)
        {
            float sum = 0f, amplitude = 1f, total = 0f;
            int period = basePeriod;
            for (int octave = 0; octave < octaves; octave++)
            {
                sum += ValueNoise(x * period, y * period, z * period, period, seed + octave) * amplitude;
                total += amplitude;
                amplitude *= 0.5f;
                period *= 2;
            }
            return sum / total;
        }

        private static float ValueFbm(float x, float y, float z, int seed)
        {
            float sum = 0f;
            float amplitude = 1f;
            float total = 0f;
            int period = BasePeriod;

            for (int octave = 0; octave < ValueOctaves; octave++)
            {
                sum += ValueNoise(x * period, y * period, z * period, period, seed + octave) * amplitude;
                total += amplitude;
                amplitude *= 0.5f;
                period *= 2;
            }

            return sum / total;
        }

        private static float WorleyFbm(float x, float y, float z, int basePeriod, int octaves, int seed, out float lobe)
        {
            lobe = 0f;
            float sum = 0f;
            float amplitude = 1f;
            float total = 0f;
            int period = basePeriod;

            for (int octave = 0; octave < octaves; octave++)
            {
                float value = 1f - Worley(x * period, y * period, z * period, period, seed + octave);
                if (octave == 0) lobe = value;
                sum += value * amplitude;
                total += amplitude;
                amplitude *= 0.5f;
                period *= 2;
            }

            float result = sum / total;
            return result < 0f ? 0f : (result > 1f ? 1f : result);
        }

        private static float Worley(float x, float y, float z, int period, int seed)
        {
            int xi = (int)Math.Floor(x);
            int yi = (int)Math.Floor(y);
            int zi = (int)Math.Floor(z);
            var ax = new Axis(xi, x, period, 374761393);
            var ay = new Axis(yi, y, period, 668265263);
            var az = new Axis(zi, z, period, 1440662683);
            int seedShare = unchecked(seed * 1274126177);
            float best = float.MaxValue;

            for (int rz = 0; rz < 3; rz++)
            {
                float lz = az.Low(rz);
                if (lz >= best) break;
                int dz = az.Delta(rz);
                for (int ry = 0; ry < 3; ry++)
                {
                    float ly = ay.Low(ry);
                    if (ly + lz >= best) break;
                    int dy = ay.Delta(ry);
                    for (int rx = 0; rx < 3; rx++)
                    {
                        if (ax.Low(rx) + ly + lz >= best) break;

                        int dx = ax.Delta(rx);

                        int h = HashCell(ax.Share(rx) + ay.Share(ry) + az.Share(rz) + seedShare);

                        float ox = xi + dx + Fraction[h & 1023] - x;
                        float oy = yi + dy + Fraction[(h >> 10) & 1023] - y;
                        float oz = zi + dz + Fraction[(h >> 20) & 1023] - z;

                        float d = ox * ox + oy * oy + oz * oz;
                        if (d < best)
                            best = d;
                    }
                }
            }

            float distance = (float)Math.Sqrt(best);
            return distance > 1f ? 1f : distance;
        }

        private static readonly float[] Fraction = MakeFraction();

        private static float[] MakeFraction()
        {
            var table = new float[1024];
            for (int i = 0; i < table.Length; i++) table[i] = i / 1023f;
            return table;
        }

        private readonly struct Axis
        {
            private readonly int share0, share1, share2, delta1;
            private readonly float low1, low2;

            public Axis(int cell, float v, int period, int multiplier)
            {
                float below = cell - v, above = cell + 1 - v;
                float lowBelow = below * below, lowAbove = above * above;
                bool belowIsNear = lowBelow <= lowAbove;
                delta1 = belowIsNear ? -1 : 1;
                low1 = belowIsNear ? lowBelow : lowAbove;
                low2 = belowIsNear ? lowAbove : lowBelow;
                unchecked
                {
                    share0 = Wrap(cell, period) * multiplier;
                    share1 = Wrap(cell + delta1, period) * multiplier;
                    share2 = Wrap(cell - delta1, period) * multiplier;
                }
            }

            public int Delta(int rank) => rank == 0 ? 0 : rank == 1 ? delta1 : -delta1;

            public int Share(int rank) => rank == 0 ? share0 : rank == 1 ? share1 : share2;

            public float Low(int rank) => rank == 0 ? 0f : rank == 1 ? low1 : low2;
        }

        private static float ValueNoise(float x, float y, float z, int period, int seed)
        {
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            int z0 = (int)Math.Floor(z);

            float fx = Smooth(x - x0);
            float fy = Smooth(y - y0);
            float fz = Smooth(z - z0);

            int x1 = Wrap(x0 + 1, period);
            int y1 = Wrap(y0 + 1, period);
            int z1 = Wrap(z0 + 1, period);
            x0 = Wrap(x0, period);
            y0 = Wrap(y0, period);
            z0 = Wrap(z0, period);

            float c00 = Scalar.Lerp(Hash01(x0, y0, z0, seed), Hash01(x1, y0, z0, seed), fx);
            float c10 = Scalar.Lerp(Hash01(x0, y1, z0, seed), Hash01(x1, y1, z0, seed), fx);
            float c01 = Scalar.Lerp(Hash01(x0, y0, z1, seed), Hash01(x1, y0, z1, seed), fx);
            float c11 = Scalar.Lerp(Hash01(x0, y1, z1, seed), Hash01(x1, y1, z1, seed), fx);

            return Scalar.Lerp(Scalar.Lerp(c00, c10, fy), Scalar.Lerp(c01, c11, fy), fz);
        }

        private static void Normalise(float[] data)
        {
            float min = float.MaxValue;
            float max = float.MinValue;

            for (int i = 0; i < data.Length; i++)
            {
                if (data[i] < min)
                    min = data[i];
                if (data[i] > max)
                    max = data[i];
            }

            float span = max - min;
            if (span < 1e-5f)
                return;

            for (int i = 0; i < data.Length; i++)
                data[i] = (data[i] - min) / span;
        }

        private static float Smooth(float t)
        {
            return t * t * (3f - 2f * t);
        }

        private static int Wrap(int v, int period)
        {
            if (period > 0 && (period & (period - 1)) == 0) return v & (period - 1);
            int r = v % period;
            return r < 0 ? r + period : r;
        }

        private static int HashInt(int x, int y, int z, int seed)
        {
            unchecked
            {
                return HashCell(x * 374761393 + y * 668265263 + z * 1440662683 + seed * 1274126177);
            }
        }

        private static int HashCell(int n)
        {
            unchecked
            {
                n = (n ^ (n >> 13)) * 1274126177;
                return (n ^ (n >> 16)) & 0x7fffffff;
            }
        }

        private static float Hash01(int x, int y, int z, int seed)
        {
            return HashInt(x, y, z, seed) / (float)0x7fffffff;
        }
    }
}
