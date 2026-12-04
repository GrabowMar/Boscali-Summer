using System;

namespace BoscaliSummer.Features.Weather.Visuals
{
    /// <summary>
    /// Coupled Map Lattice (Miyazaki et al. 2001), Cellular Automaton (Dobashi et al. 2000),
    /// and thermodynamic vorticity-confinement fluid solver (Harris et al. 2003) generating a
    /// seamless periodic atmospheric steering field:
    /// R = Rayleigh-Benard thermal plume strength, G = Dobashi cloud lifecycle maturity
    /// (0 = fresh convective turret, 1 = wispy decaying fringe), B/A = divergence-free curl flow.
    /// </summary>
    internal static class AtmosphericSteeringField
    {
        private const int Iterations = 40;

        public static byte[] Generate(int size, int seed)
        {
            int count = size * size;
            int mask = (size & (size - 1)) == 0 ? size - 1 : -1;

            float[] heatForcing = new float[count];
            float[] temp = new float[count];
            float[] qv = new float[count];
            float[] ql = new float[count];
            float[] w = new float[count];
            float[] omega = new float[count];
            float[] psi = new float[count];
            float[] psiNext = new float[count];
            float[] u = new float[count];
            float[] v = new float[count];
            float[] age = new float[count];
            float[] tempNext = new float[count];
            float[] qvNext = new float[count];
            float[] qlNext = new float[count];
            float[] ageNext = new float[count];
            float[] curlConf = new float[count];
            bool[] actPrev = new bool[count];
            bool[] actCurr = new bool[count];

            float inv = 1f / size;
            for (int y = 0; y < size; y++)
            {
                float fy = y * inv;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float fx = x * inv;
                    int idx = row + x;

                    // Multi-scale Rayleigh-Benard surface heating with non-axis-aligned modes to avoid lattice regularity.
                    float n4 = PeriodicFbm(fx, fy, 4, 2, seed + 13);
                    float n8 = PeriodicFbm(fx, fy, 8, 2, seed + 97);
                    float angled = 0.5f + 0.25f * (float)Math.Sin((fx * 3f + fy * 5f) * 6.2831853f)
                        + 0.25f * (float)Math.Cos((fx * 5f - fy * 2f) * 6.2831853f);
                    float heat = (n4 * 0.50f + n8 * 0.30f + angled * 0.20f) - 0.5f;
                    heatForcing[idx] = heat * 2.2f;
                    temp[idx] = heat * 0.65f;
                    qv[idx] = 0.34f + 0.26f * PeriodicFbm(fx, fy, 6, 3, seed + 251);
                    ql[idx] = Math.Max(0f, heat) * 0.22f;
                    w[idx] = heat * 0.15f;
                    omega[idx] = (PeriodicFbm(fx, fy, 5, 2, seed + 401) - 0.5f) * 0.9f;
                    age[idx] = 0.5f;
                    actPrev[idx] = heat > 0.16f;
                }
            }

            const float dt = 1.6f;
            for (int iter = 0; iter < Iterations; iter++)
            {
                // 1. Miyazaki (2001) CML diffusion + Harris (2003) thermodynamic latent heat + buoyancy.
                for (int y = 0; y < size; y++)
                {
                    int ym = WrapIndex(y - 1, size, mask) * size;
                    int y0 = y * size;
                    int yp = WrapIndex(y + 1, size, mask) * size;
                    for (int x = 0; x < size; x++)
                    {
                        int xm = WrapIndex(x - 1, size, mask);
                        int xp = WrapIndex(x + 1, size, mask);
                        int idx = y0 + x;

                        float t0 = temp[idx];
                        float lapT = (temp[y0 + xm] + temp[y0 + xp] + temp[ym + x] + temp[yp + x]) * 0.25f - t0;
                        float lapQv = (qv[y0 + xm] + qv[y0 + xp] + qv[ym + x] + qv[yp + x]) * 0.25f - qv[idx];
                        float lapQl = (ql[y0 + xm] + ql[y0 + xp] + ql[ym + x] + ql[yp + x]) * 0.25f - ql[idx];
                        float lapW = (w[y0 + xm] + w[y0 + xp] + w[ym + x] + w[yp + x]) * 0.25f - w[idx];

                        float t = t0 + 0.14f * lapT + 0.035f * heatForcing[idx] - 0.045f * t0;
                        float vapor = qv[idx] + 0.12f * lapQv;
                        float liq = ql[idx] + 0.06f * lapQl;

                        float qSat = 0.42f + 0.18f * t;
                        if (vapor > qSat)
                        {
                            float dq = (vapor - qSat) * 0.45f;
                            liq += dq;
                            vapor -= dq;
                            t += 0.55f * dq;
                        }
                        else
                        {
                            float evap = Math.Min(liq, (qSat - vapor) * 0.22f);
                            liq -= evap;
                            vapor += evap;
                            t -= 0.35f * evap;
                        }

                        float wNext = 0.84f * w[idx] + 0.28f * t - 0.14f * liq + 0.06f * lapW;
                        if (wNext < -1.5f) wNext = -1.5f;
                        else if (wNext > 1.5f) wNext = 1.5f;

                        tempNext[idx] = t;
                        qvNext[idx] = Clamp01(vapor);
                        qlNext[idx] = Clamp01(liq);
                        w[idx] = wNext;
                    }
                }

                // 2. Harris (2003) baroclinic vorticity torque + vorticity confinement + Dobashi (2000) CA lifecycle.
                for (int y = 0; y < size; y++)
                {
                    int ym = WrapIndex(y - 1, size, mask) * size;
                    int y0 = y * size;
                    int yp = WrapIndex(y + 1, size, mask) * size;
                    for (int x = 0; x < size; x++)
                    {
                        int xm = WrapIndex(x - 1, size, mask);
                        int xp = WrapIndex(x + 1, size, mask);
                        int idx = y0 + x;

                        float dTdx = (tempNext[y0 + xp] - tempNext[y0 + xm]) * 0.5f;
                        float dTdy = (tempNext[yp + x] - tempNext[ym + x]) * 0.5f;
                        omega[idx] = 0.94f * omega[idx] + 0.24f * (dTdx - dTdy);

                        float etaX = (Math.Abs(omega[y0 + xp]) - Math.Abs(omega[y0 + xm])) * 0.5f;
                        float etaY = (Math.Abs(omega[yp + x]) - Math.Abs(omega[ym + x])) * 0.5f;
                        float mag = (float)Math.Sqrt(etaX * etaX + etaY * etaY) + 1e-5f;
                        curlConf[idx] = 0.18f * (etaX - etaY) / mag * omega[idx];

                        bool anyNeighborAct = actPrev[y0 + xm] || actPrev[y0 + xp] || actPrev[ym + x] || actPrev[yp + x];
                        float vapor = qvNext[idx];
                        float vert = w[idx];
                        bool act = (vert > 0.055f && vapor > 0.36f) || (vapor > 0.44f && anyNeighborAct && vert > -0.02f);
                        actCurr[idx] = act;

                        if (act)
                        {
                            ageNext[idx] = age[idx] * 0.45f;
                            if (qlNext[idx] < 0.32f) qlNext[idx] = 0.32f;
                        }
                        else if (qlNext[idx] > 0.08f)
                        {
                            ageNext[idx] = Math.Min(1f, age[idx] + 0.048f);
                            qlNext[idx] *= vert < -0.04f ? 0.88f : 0.965f;
                        }
                        else
                        {
                            qvNext[idx] = Math.Min(1f, vapor + 0.028f);
                            ageNext[idx] = Math.Min(1f, age[idx] + 0.07f);
                        }
                    }
                }

                for (int i = 0; i < count; i++)
                {
                    omega[i] += curlConf[i] * 0.25f;
                    actPrev[i] = actCurr[i];
                }

                // 3. Streamfunction Poisson solve (2 Jacobi sweeps) for exact divergence-free curl velocity (u, v).
                for (int sweep = 0; sweep < 2; sweep++)
                {
                    for (int y = 0; y < size; y++)
                    {
                        int ym = WrapIndex(y - 1, size, mask) * size;
                        int y0 = y * size;
                        int yp = WrapIndex(y + 1, size, mask) * size;
                        for (int x = 0; x < size; x++)
                        {
                            int xm = WrapIndex(x - 1, size, mask);
                            int xp = WrapIndex(x + 1, size, mask);
                            int idx = y0 + x;
                            psiNext[idx] = 0.25f * (psi[y0 + xm] + psi[y0 + xp] + psi[ym + x] + psi[yp + x] + omega[idx] * 0.22f);
                        }
                    }
                    float[] swap = psi;
                    psi = psiNext;
                    psiNext = swap;
                }

                for (int y = 0; y < size; y++)
                {
                    int ym = WrapIndex(y - 1, size, mask) * size;
                    int y0 = y * size;
                    int yp = WrapIndex(y + 1, size, mask) * size;
                    for (int x = 0; x < size; x++)
                    {
                        int xm = WrapIndex(x - 1, size, mask);
                        int xp = WrapIndex(x + 1, size, mask);
                        int idx = y0 + x;
                        u[idx] = (psi[yp + x] - psi[ym + x]) * 0.5f;
                        v[idx] = -(psi[y0 + xp] - psi[y0 + xm]) * 0.5f;
                    }
                }

                // 4. Semi-Lagrangian periodic bilinear advection of scalar state fields.
                for (int y = 0; y < size; y++)
                {
                    int row = y * size;
                    for (int x = 0; x < size; x++)
                    {
                        int idx = row + x;
                        float sx = x - u[idx] * dt;
                        float sy = y - v[idx] * dt;
                        temp[idx] = SampleBilinear(tempNext, size, mask, sx, sy);
                        qv[idx] = SampleBilinear(qvNext, size, mask, sx, sy);
                        ql[idx] = SampleBilinear(qlNext, size, mask, sx, sy);
                        age[idx] = SampleBilinear(ageNext, size, mask, sx, sy);
                    }
                }
            }

            // Light separable [1, 2, 1]/4 smoothing pass on lifecycle and plume to prevent bilinear faceting.
            SmoothSeparable(age, ageNext, size, mask);

            float[] plume = tempNext;
            float plumeMin = float.MaxValue, plumeMax = float.MinValue;
            float ageMin = float.MaxValue, ageMax = float.MinValue;
            double sumU = 0.0, sumV = 0.0;
            for (int i = 0; i < count; i++)
            {
                float p = 0.60f * ql[i] + 0.40f * Clamp01(w[i] * 2.2f + 0.5f);
                plume[i] = p;
                if (p < plumeMin) plumeMin = p;
                if (p > plumeMax) plumeMax = p;

                float a = age[i];
                if (a < ageMin) ageMin = a;
                if (a > ageMax) ageMax = a;

                sumU += u[i];
                sumV += v[i];
            }

            float meanU = (float)(sumU / count);
            float meanV = (float)(sumV / count);
            float maxAbsFlow = 1e-4f;
            for (int i = 0; i < count; i++)
            {
                u[i] -= meanU;
                v[i] -= meanV;
                float au = Math.Abs(u[i]);
                float av = Math.Abs(v[i]);
                if (au > maxAbsFlow) maxAbsFlow = au;
                if (av > maxAbsFlow) maxAbsFlow = av;
            }
            // Scale by 72% of peak so broad eddies fill dynamic range without clipping extreme cores excessively.
            float flowScale = Math.Max(1e-4f, maxAbsFlow * 0.72f);

            float plumeSpan = Math.Max(1e-4f, plumeMax - plumeMin);
            float ageSpan = Math.Max(1e-4f, ageMax - ageMin);
            byte[] rgba = new byte[count * 4];
            for (int i = 0; i < count; i++)
            {
                float rn = Clamp01((plume[i] - plumeMin) / plumeSpan);
                // Mild S-curve contrast enhances convective plumes vs clear subsidence rings.
                float r = rn * rn * (3f - 2f * rn);
                float g = Clamp01((age[i] - ageMin) / ageSpan);
                float b = Clamp01(0.5f + 0.5f * ClampSigned(u[i] / flowScale));
                float a = Clamp01(0.5f + 0.5f * ClampSigned(v[i] / flowScale));

                int o = i * 4;
                rgba[o + 0] = (byte)(r * 255f + 0.5f);
                rgba[o + 1] = (byte)(g * 255f + 0.5f);
                rgba[o + 2] = (byte)(b * 255f + 0.5f);
                rgba[o + 3] = (byte)(a * 255f + 0.5f);
            }
            return rgba;
        }

        private static void SmoothSeparable(float[] field, float[] scratch, int size, int mask)
        {
            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    int xm = WrapIndex(x - 1, size, mask);
                    int xp = WrapIndex(x + 1, size, mask);
                    scratch[row + x] = (field[row + xm] + 2f * field[row + x] + field[row + xp]) * 0.25f;
                }
            }
            for (int y = 0; y < size; y++)
            {
                int ym = WrapIndex(y - 1, size, mask) * size;
                int y0 = y * size;
                int yp = WrapIndex(y + 1, size, mask) * size;
                for (int x = 0; x < size; x++)
                    field[y0 + x] = (scratch[ym + x] + 2f * scratch[y0 + x] + scratch[yp + x]) * 0.25f;
            }
        }

        private static float SampleBilinear(float[] field, int size, int mask, float x, float y)
        {
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            float tx = x - x0;
            float ty = y - y0;
            int ix0 = WrapIndex(x0, size, mask);
            int ix1 = WrapIndex(x0 + 1, size, mask);
            int iy0 = WrapIndex(y0, size, mask) * size;
            int iy1 = WrapIndex(y0 + 1, size, mask) * size;
            float a = field[iy0 + ix0] + (field[iy0 + ix1] - field[iy0 + ix0]) * tx;
            float b = field[iy1 + ix0] + (field[iy1 + ix1] - field[iy1 + ix0]) * tx;
            return a + (b - a) * ty;
        }

        private static int WrapIndex(int i, int size, int mask)
        {
            if (mask >= 0) return i & mask;
            int r = i % size;
            return r < 0 ? r + size : r;
        }

        private static float PeriodicFbm(float x, float y, int basePeriod, int octaves, int seed)
        {
            float sum = 0f, amp = 1f, total = 0f;
            int period = basePeriod;
            for (int o = 0; o < octaves; o++)
            {
                sum += PeriodicValue(x * period, y * period, period, seed + o * 31) * amp;
                total += amp;
                amp *= 0.5f;
                period *= 2;
            }
            return sum / total;
        }

        private static float PeriodicValue(float x, float y, int period, int seed)
        {
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            float tx = x - x0;
            float ty = y - y0;
            tx = tx * tx * (3f - 2f * tx);
            ty = ty * ty * (3f - 2f * ty);
            int x1 = WrapPeriod(x0 + 1, period);
            int y1 = WrapPeriod(y0 + 1, period);
            x0 = WrapPeriod(x0, period);
            y0 = WrapPeriod(y0, period);
            float a = Hash01(x0, y0, seed) + (Hash01(x1, y0, seed) - Hash01(x0, y0, seed)) * tx;
            float b = Hash01(x0, y1, seed) + (Hash01(x1, y1, seed) - Hash01(x0, y1, seed)) * tx;
            return a + (b - a) * ty;
        }

        private static int WrapPeriod(int v, int period)
        {
            if (period > 0 && (period & (period - 1)) == 0) return v & (period - 1);
            int r = v % period;
            return r < 0 ? r + period : r;
        }

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                int n = x * 374761393 + y * 668265263 + seed * 1274126177;
                n = (n ^ (n >> 13)) * 1274126177;
                n = (n ^ (n >> 16)) & 0x7fffffff;
                return n / (float)0x7fffffff;
            }
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float ClampSigned(float v) => v < -1f ? -1f : (v > 1f ? 1f : v);
    }
}
