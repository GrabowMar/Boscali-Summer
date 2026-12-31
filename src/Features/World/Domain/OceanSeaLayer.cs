using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>
/// Pure wave physics that turns wind speed, fetch and depth into the height of each ocean wave band, with a swell floor and
/// a cap on total sea height.
/// </summary>
internal static class OceanSpectrum
{
    internal const int WaveCount = 16;
    internal const float DefaultFetchMetres = 120000f;
    internal const float SwellFloor = 0.7f;

    private const double Gravity = 9.81;
    private const double MinWind = 0.5;
    private const double MaxWind = 35.0;
    private const double WaveRatio = 0.76;
    // JONSWAP's canonical fetch-limited coefficient leaves 10 m/s close to the lower bound of the
    // Boscali sea-height range once the swell floor is mixed in; a modest energy calibration keeps it centred.
    private const double JonswapCalibration = 1.12;
    private const int IntegrationSteps = 8;
    private const double TwoPi = Math.PI * 2.0;
    private const float TwoPiF = 6.2831855f;

    internal static float InitialPhase(int wave, uint seed = 0x5EA5u)
    {
        uint h = seed ^ unchecked((uint)wave * 0x9E3779B9u);
        h ^= h >> 16;
        h *= 0x7FEB352Du;
        h ^= h >> 15;
        h *= 0x846CA68Bu;
        h ^= h >> 16;
        float phase = (float)(h * (TwoPi / 4294967296.0));
        return phase >= 0f && phase < TwoPiF ? phase : 0f;
    }

    internal static float TmaFactor(double omega, double depth)
    {
        if (!double.IsFinite(omega) || !double.IsFinite(depth)) return 1f;
        if (omega <= 0.0 || depth <= 0.0) return 0f;
        if (depth > 1e6) return 1f;
        double omegaH = omega * Math.Sqrt(depth / Gravity);
        if (!double.IsFinite(omegaH)) return 1f;
        double factor;
        if (omegaH <= 1.0)
        {
            factor = 0.5 * omegaH * omegaH;
        }
        else if (omegaH <= 2.0)
        {
            double d = 2.0 - omegaH;
            factor = 1.0 - 0.5 * d * d;
        }
        else
        {
            factor = 1.0;
        }
        if (!double.IsFinite(factor)) return 1f;
        return (float)Clamp(factor, 0.0, 1.0);
    }

    internal static double OmegaForWavelength(double wavelength, double depth = double.PositiveInfinity)
    {
        if (!double.IsFinite(wavelength) || wavelength <= 0.0) return 0.0;
        double k = TwoPi / wavelength;
        if (!double.IsFinite(k) || k <= 0.0) return 0.0;
        double omega;
        if (!double.IsFinite(depth) || depth <= 0.0 || depth > 1e7)
        {
            omega = Math.Sqrt(Gravity * k);
        }
        else
        {
            double kd = k * depth;
            omega = !double.IsFinite(kd) || kd >= 20.0
                ? Math.Sqrt(Gravity * k)
                : Math.Sqrt(Gravity * k * Math.Tanh(kd));
        }
        return double.IsFinite(omega) ? omega : 0.0;
    }

    internal static double DonelanBannerSpreading(double omega, double peakOmega, double thetaRadians)
    {
        if (!double.IsFinite(omega) || !double.IsFinite(peakOmega) || omega <= 0.0 || peakOmega <= 0.0) return 0.0;
        double r = omega / peakOmega;
        if (!double.IsFinite(r)) return 0.0;
        r = Clamp(r, 1e-4, 1e12);
        double beta;
        if (r < 0.95) beta = 2.61 * Math.Pow(r, 1.3);
        else if (r < 1.6) beta = 2.28 * Math.Pow(r, -1.3);
        else beta = Math.Pow(10.0, -0.4 + 0.8393 * Math.Exp(-0.567 * Math.Log(r * r)));
        if (!double.IsFinite(beta) || beta <= 0.0) beta = 1e-4;
        if (double.IsNaN(thetaRadians)) return 0.0;
        double z = Clamp(beta * thetaRadians, -15.0, 15.0);
        double ch = Math.Cosh(z);
        double denom = 2.0 * Math.Tanh(beta * Math.PI) * ch * ch;
        double spread = denom > 0.0 && double.IsFinite(denom) ? beta / denom : 0.0;
        return double.IsFinite(spread) && spread > 0.0 ? spread : 0.0;
    }

    internal static void Fill(float wind, float[] amplitudes, float depth = float.PositiveInfinity, float fetchMetres = DefaultFetchMetres)
    {
        if (amplitudes == null) return;
        int count = amplitudes.Length < WaveCount ? amplitudes.Length : WaveCount;
        if (count <= 0) return;

        double u = WindValue(wind);
        double fetch = FetchValue(fetchMetres);
        double d = DepthValue(depth);
        double omegaAge = FetchInverseWaveAge(u, fetch);
        double peakOmega = Gravity * omegaAge / u;
        double gamma = omegaAge < 1.0 ? 1.7 : Clamp(1.7 + 6.0 * Math.Log10(omegaAge), 1.7, 5.0);
        double alpha = 0.076 * JonswapCalibration * Math.Pow(u * u / (fetch * Gravity), 0.22);
        double storminess = SeaState.Storminess((float)u), stormScale = 1.0 + 0.65 * storminess;
        // The steep faces that make a storm look rough belong to the wind's own shorter waves; the spectrum alone leaves them lost on the swell.
        double stormChop = stormScale * (1.0 + 0.6 * storminess);
        double sqrtRatio = Math.Sqrt(WaveRatio);

        for (int i = 0; i < count; i++)
        {
            double wavelength = SeaState.Wavelength(i);
            double lowOmega = OmegaForWavelength(wavelength / sqrtRatio, d);
            double highOmega = OmegaForWavelength(wavelength * sqrtRatio, d);
            double m0 = 0.0;
            if (lowOmega > 0.0 && highOmega > lowOmega)
            {
                double logLow = Math.Log(lowOmega);
                double logHigh = Math.Log(highOmega);
                double logStep = (logHigh - logLow) / IntegrationSteps;
                for (int s = 0; s < IntegrationSteps; s++)
                {
                    double omega = Math.Exp(logLow + (s + 0.5) * logStep);
                    double density = SpectrumDensity(omega, peakOmega, alpha, gamma) * TmaFactor(omega, d);
                    m0 += density * omega * logStep;
                }
            }
            double amp = m0 > 0.0 && double.IsFinite(m0) ? Math.Sqrt(2.0 * m0) * (i < SeaState.SwellCount ? stormScale : stormChop) : 0.0;
            amplitudes[i] = double.IsFinite(amp) && amp > 0.0 ? (float)amp : 0f;
        }

        double swellEnergy = 0.0;
        for (int i = 0; i < SeaState.SwellCount; i++) swellEnergy += Math.Exp(-0.6 * i);
        int swellBands = count < SeaState.SwellCount ? count : SeaState.SwellCount;
        if (swellBands > 0 && swellEnergy > 0.0)
        {
            double swellBase = SwellFloor / Math.Sqrt(8.0 * swellEnergy);
            for (int i = 0; i < swellBands; i++)
            {
                double floor = swellBase * Math.Exp(-0.3 * i);
                if (!(amplitudes[i] >= floor)) amplitudes[i] = (float)floor;
            }
        }

        double energy = 0.0, swell = 0.0;
        for (int i = 0; i < count; i++)
        {
            double a = amplitudes[i];
            if (!double.IsFinite(a) || a < 0.0)
            {
                a = 0.0;
                amplitudes[i] = 0f;
            }
            energy += 0.5 * a * a;
            if (i < SeaState.SwellCount) swell += 0.5 * a * a;
        }
        double most = SeaState.HeightCap * SeaState.HeightCap / 16.0;
        if (double.IsFinite(energy) && energy > most)
        {
            // Over the cap the swell gives way before the wind's own waves: scaled all alike, a hurricane's sea came out smoother than a gale's.
            double chopScale = Math.Pow(most / energy, 0.25), left = most - (energy - swell) * chopScale * chopScale, swellScale;
            if (left > 0.0 && swell > 0.0) swellScale = Math.Sqrt(left / swell);
            else swellScale = chopScale = Math.Sqrt(most / energy);
            for (int i = 0; i < count; i++) amplitudes[i] = (float)(amplitudes[i] * (i < SeaState.SwellCount ? swellScale : chopScale));
        }
    }

    // Returns the Donelan-Banner spread at the wave's angular offset from the wind, divided by the
    // aligned peak spread: 1 along the wind, decaying smoothly toward 0 in the opposite direction.
    internal static float DirectionalWeight(float waveDirectionDeg, float windDirectionDeg, float wind, double wavelength)
    {
        if (!Scalar.IsFinite(waveDirectionDeg) || !Scalar.IsFinite(windDirectionDeg) ||
            !Scalar.IsFinite(wind) || !double.IsFinite(wavelength) || wavelength <= 0.0)
            return 1f;
        double u = wind < (float)MinWind ? MinWind : wind;
        double omegaAge = FetchInverseWaveAge(u, DefaultFetchMetres);
        double peakOmega = Gravity * omegaAge / u;
        double omega = OmegaForWavelength(wavelength);
        if (!(omega > 0.0)) return 1f;
        double theta = Scalar.Wrap180(waveDirectionDeg - windDirectionDeg) * (Math.PI / 180.0);
        double peakSpread = DonelanBannerSpreading(omega, peakOmega, 0.0);
        double spread = DonelanBannerSpreading(omega, peakOmega, theta);
        if (!(peakSpread > 0.0) || !double.IsFinite(spread)) return 1f;
        double weight = spread / peakSpread;
        if (!double.IsFinite(weight)) return 1f;
        if (weight < 1e-4) weight = 1e-4;
        else if (weight > 1.0) weight = 1.0;
        return (float)weight;
    }

    private static double FetchInverseWaveAge(double wind, double fetchMetres)
    {
        double x = Gravity * fetchMetres / (wind * wind);
        double arg = Math.Pow(x / 22000.0, 0.4);
        double t = Math.Tanh(arg);
        if (!(t > 1e-6) || !double.IsFinite(t)) return 5.0;
        double omegaAge = 0.84 * Math.Pow(t, -0.75);
        if (!double.IsFinite(omegaAge)) return 5.0;
        return Clamp(omegaAge, 0.84, 5.0);
    }

    private static double SpectrumDensity(double omega, double peakOmega, double alpha, double gamma)
    {
        if (!(omega > 0.0) || !double.IsFinite(omega)) return 0.0;
        double ratio = peakOmega / omega;
        double ratio2 = ratio * ratio;
        double peak = Math.Exp(-1.25 * ratio2 * ratio2);
        double sigma = omega <= peakOmega ? 0.07 : 0.09;
        double delta = (omega - peakOmega) / (sigma * peakOmega);
        double exponent = Math.Exp(-0.5 * delta * delta);
        double value = alpha * Gravity * Gravity / Math.Pow(omega, 5.0) * peak * Math.Pow(gamma, exponent);
        return double.IsFinite(value) && value > 0.0 ? value : 0.0;
    }

    private static double WindValue(float wind)
    {
        if (float.IsNaN(wind)) return MinWind;
        if (wind <= (float)MinWind) return MinWind;
        if (wind >= (float)MaxWind) return MaxWind;
        return wind;
    }

    private static double FetchValue(float fetchMetres)
    {
        if (!Scalar.IsFinite(fetchMetres) || fetchMetres <= 0f) return DefaultFetchMetres;
        return fetchMetres > 1f ? fetchMetres : 1.0;
    }

    private static double DepthValue(float depth) =>
        Scalar.IsFinite(depth) && depth > 0f ? depth : double.PositiveInfinity;

    private static double Clamp(double value, double min, double max) =>
        value < min ? min : value > max ? max : value;
}

/// <summary>
/// Lets waves grow, die down and turn slowly after the wind changes, so swell outlasts the storm that raised it; each wave
/// band has its own delay.
/// </summary>
internal sealed class OceanSwellMemory
{
    internal const int WaveCount = 16;
    internal readonly float[] Amplitudes = new float[WaveCount];
    internal readonly float[] DirectionsDeg = new float[WaveCount];

    internal float WaveAge { get; private set; }
    internal bool Initialized { get; private set; }

    internal void Reset()
    {
        for (int i = 0; i < WaveCount; i++)
        {
            Amplitudes[i] = 0f;
            DirectionsDeg[i] = 0f;
        }
        WaveAge = 0f;
        Initialized = false;
    }

    internal void Snap(float[] targetAmplitudes, float[] targetDirectionsDeg, float targetWind = 0f)
    {
        for (int i = 0; i < WaveCount; i++)
        {
            float amp = targetAmplitudes != null && i < targetAmplitudes.Length ? targetAmplitudes[i] : 0f;
            float dir = targetDirectionsDeg != null && i < targetDirectionsDeg.Length ? targetDirectionsDeg[i] : 0f;
            Amplitudes[i] = Scalar.IsFinite(amp) && amp > 0f ? amp : 0f;
            DirectionsDeg[i] = Scalar.IsFinite(dir) ? dir : 0f;
        }
        WaveAge = TargetWaveAge(targetWind);
        Initialized = true;
    }

    internal void Advance(float[] targetAmplitudes, float[] targetDirectionsDeg, float targetWind, float dt)
    {
        if (!Initialized || !Scalar.IsFinite(dt))
        {
            Snap(targetAmplitudes, targetDirectionsDeg, targetWind);
            return;
        }
        if (dt < 0f) dt = 0f;
        else if (dt > 0.25f) dt = 0.25f;
        if (dt <= 0f) return;

        for (int i = 0; i < WaveCount; i++)
        {
            float current = Amplitudes[i];
            if (!Scalar.IsFinite(current) || current < 0f) current = 0f;
            float target = targetAmplitudes != null && i < targetAmplitudes.Length ? targetAmplitudes[i] : 0f;
            if (!Scalar.IsFinite(target) || target < 0f) target = 0f;
            float tau = BandTau(i, target > current);
            float blend = 1f - (float)Math.Exp(-dt / tau);
            float next = current + (target - current) * blend;
            Amplitudes[i] = Scalar.IsFinite(next) && next > 0f ? next : 0f;

            float currentDir = DirectionsDeg[i];
            if (!Scalar.IsFinite(currentDir)) currentDir = 0f;
            float targetDir = targetDirectionsDeg != null && i < targetDirectionsDeg.Length
                ? targetDirectionsDeg[i]
                : currentDir;
            if (!Scalar.IsFinite(targetDir)) targetDir = currentDir;
            float diff = Scalar.Wrap180(targetDir - currentDir);
            float maxStep = DirectionRateDegPerSecond(i) * dt;
            float step = Scalar.Clamp(diff, -maxStep, maxStep);
            float nextDir = Scalar.Wrap180(currentDir + step);
            DirectionsDeg[i] = Scalar.IsFinite(nextDir) ? nextDir : currentDir;
        }

        float targetAge = TargetWaveAge(targetWind);
        float age = Scalar.IsFinite(WaveAge) ? Scalar.Clamp01(WaveAge) : 0f;
        float ageBlend = 1f - (float)Math.Exp(-dt / 120f);
        float nextAge = age + (targetAge - age) * ageBlend;
        WaveAge = Scalar.IsFinite(nextAge) ? Scalar.Clamp01(nextAge) : targetAge;
    }

    private static float TargetWaveAge(float wind)
    {
        if (!Scalar.IsFinite(wind) || wind <= 0f) return 0f;
        return Scalar.Clamp01(wind / 28f);
    }

    private static float BandTau(int band, bool building)
    {
        if (band < SeaState.SwellCount) return 360f - 60f * band;
        double wavelength = SeaState.Wavelength(band);
        double period = Math.Sqrt(2.0 * Math.PI * wavelength / 9.81);
        double scale = period / 6.0;
        if (scale < 0.45) scale = 0.45;
        else if (scale > 1.6) scale = 1.6;
        return (float)((building ? 45.0 : 90.0) * scale);
    }

    private static float DirectionRateDegPerSecond(int band) =>
        band < SeaState.SwellCount ? 0.05f + 0.05f * band : 0.5f;
}

internal sealed class OceanClock
{
    internal double Now { get; private set; }
    internal bool Started { get; private set; }

    internal void Reset(double now)
    {
        Now = double.IsFinite(now) ? now : 0.0;
        Started = false;
    }

    internal float Advance(double now, float maxDelta = 0.1f)
    {
        if (!double.IsFinite(now)) return 0f;
        float max = Scalar.IsFinite(maxDelta) && maxDelta > 0f ? maxDelta : 0.1f;
        if (!Started)
        {
            Now = now;
            Started = true;
            return 0f;
        }
        if (now <= Now)
        {
            Now = now;
            return 0f;
        }
        double delta = now - Now;
        Now = now;
        return delta > max ? max : (float)delta;
    }
}

/// <summary>
/// The CPU copy of the waves the ocean shader draws; answers height, slope and normal of the sea surface at a world
/// position, for foam and anything that asks for wave height.
/// </summary>
internal sealed class OceanWaveField
{
    internal const int MaxWaves = 16;

    private readonly float[] _dirX = new float[MaxWaves];
    private readonly float[] _dirZ = new float[MaxWaves];
    private readonly double[] _k = new double[MaxWaves];
    private readonly double[] _wavelength = new double[MaxWaves];
    private readonly double[] _phase = new double[MaxWaves];
    private readonly float[] _baseAmp = new float[MaxWaves];
    private readonly float[] _stormAmp = new float[MaxWaves];
    private readonly float[] _qBase = new float[MaxWaves];
    private readonly float[] _qStorm = new float[MaxWaves];
    private int _active;
    private double _anchorX;
    private double _anchorZ;

    internal void SetActiveWaves(int count)
    {
        if (count < 0) count = 0;
        else if (count > MaxWaves) count = MaxWaves;
        _active = count;
    }

    internal void SetWave(int index, float dirX, float dirZ, double k, double wavelength, double phase,
        float baseAmplitude, float stormAmplitude, float qBase, float qStorm)
    {
        if (index < 0 || index >= MaxWaves) return;
        _dirX[index] = Scalar.IsFinite(dirX) ? dirX : 0f;
        _dirZ[index] = Scalar.IsFinite(dirZ) ? dirZ : 0f;
        double safeLength = double.IsFinite(wavelength) && wavelength > 0.0 ? wavelength : 0.0;
        double safeK = double.IsFinite(k) && k > 0.0 ? k : 0.0;
        if (safeK <= 0.0 && safeLength > 0.0) safeK = 2.0 * Math.PI / safeLength;
        _k[index] = safeK;
        _wavelength[index] = safeLength;
        _phase[index] = double.IsFinite(phase) ? phase : 0.0;
        _baseAmp[index] = NonNegative(baseAmplitude);
        _stormAmp[index] = NonNegative(stormAmplitude);
        _qBase[index] = NonNegative(qBase);
        _qStorm[index] = NonNegative(qStorm);
    }

    internal void SetAnchor(double anchorX, double anchorZ)
    {
        _anchorX = double.IsFinite(anchorX) ? anchorX : 0.0;
        _anchorZ = double.IsFinite(anchorZ) ? anchorZ : 0.0;
    }

    // Shifts a wave's local phase when the world anchor jumps by (dx, dz) so crests stay pinned in world space.
    internal static double ShiftPhaseForAnchor(double phase, double k, float dirX, float dirZ, double dx, double dz)
    {
        if (!double.IsFinite(phase) || !double.IsFinite(k) || !Scalar.IsFinite(dirX) || !Scalar.IsFinite(dirZ) ||
            !double.IsFinite(dx) || !double.IsFinite(dz))
            return 0.0;
        const double Tau = Math.PI * 2.0;
        double shifted = Math.IEEERemainder(phase + k * (dirX * dx + dirZ * dz), Tau);
        return double.IsFinite(shifted) ? shifted : 0.0;
    }

    internal void Clear()
    {
        Array.Clear(_dirX, 0, _dirX.Length);
        Array.Clear(_dirZ, 0, _dirZ.Length);
        Array.Clear(_k, 0, _k.Length);
        Array.Clear(_wavelength, 0, _wavelength.Length);
        Array.Clear(_phase, 0, _phase.Length);
        Array.Clear(_baseAmp, 0, _baseAmp.Length);
        Array.Clear(_stormAmp, 0, _stormAmp.Length);
        Array.Clear(_qBase, 0, _qBase.Length);
        Array.Clear(_qStorm, 0, _qStorm.Length);
        _active = 0;
        _anchorX = 0.0;
        _anchorZ = 0.0;
    }

    internal void SampleDisplacement(float worldX, float worldZ, float stormBlend, out float dx, out float dy, out float dz)
    {
        dx = 0f;
        dy = 0f;
        dz = 0f;
        if (!Scalar.IsFinite(worldX) || !Scalar.IsFinite(worldZ)) return;
        float t = NormalizeBlend(stormBlend);
        double relX = (double)worldX - _anchorX;
        double relZ = (double)worldZ - _anchorZ;
        double sumX = 0.0, sumY = 0.0, sumZ = 0.0;
        int count = ActiveCount();
        for (int i = 0; i < count; i++)
        {
            float amp = _baseAmp[i] + (_stormAmp[i] - _baseAmp[i]) * t;
            double qaBase = (double)_qBase[i] * _baseAmp[i];
            double qaStorm = (double)_qStorm[i] * _stormAmp[i];
            double qa = qaBase + (qaStorm - qaBase) * t;
            if (amp == 0f && qa == 0.0) continue;
            double theta = _k[i] * (_dirX[i] * relX + _dirZ[i] * relZ) + _phase[i];
            double c = Math.Cos(theta);
            double s = Math.Sin(theta);
            double horizontal = qa * c;
            sumX += horizontal * _dirX[i];
            sumZ += horizontal * _dirZ[i];
            sumY += (double)amp * s;
        }
        dx = ToFloat(sumX);
        dy = ToFloat(sumY);
        dz = ToFloat(sumZ);
    }

    internal float SampleHeight(float worldX, float worldZ, float stormBlend)
    {
        SampleDisplacement(worldX, worldZ, stormBlend, out _, out float height, out _);
        return height;
    }

    internal void SampleSurface(float worldX, float worldZ, float stormBlend,
        out float height, out float slopeX, out float slopeZ,
        out float normalX, out float normalY, out float normalZ)
    {
        height = 0f;
        slopeX = 0f;
        slopeZ = 0f;
        normalX = 0f;
        normalY = 1f;
        normalZ = 0f;
        if (!Scalar.IsFinite(worldX) || !Scalar.IsFinite(worldZ)) return;
        float t = NormalizeBlend(stormBlend);
        double relX = (double)worldX - _anchorX;
        double relZ = (double)worldZ - _anchorZ;
        double sumH = 0.0, sx = 0.0, sz = 0.0;
        double jxx = 1.0, jxz = 0.0, jzz = 1.0;
        int count = ActiveCount();
        for (int i = 0; i < count; i++)
        {
            float amp = _baseAmp[i] + (_stormAmp[i] - _baseAmp[i]) * t;
            double qaBase = (double)_qBase[i] * _baseAmp[i];
            double qaStorm = (double)_qStorm[i] * _stormAmp[i];
            double qa = qaBase + (qaStorm - qaBase) * t;
            if (amp == 0f && qa == 0.0) continue;
            double dirX = _dirX[i];
            double dirZ = _dirZ[i];
            double k = _k[i];
            double theta = k * (dirX * relX + dirZ * relZ) + _phase[i];
            double c = Math.Cos(theta);
            double s = Math.Sin(theta);
            sumH += amp * s;
            double kaCos = k * amp * c;
            sx += dirX * kaCos;
            sz += dirZ * kaCos;
            double kqaSin = k * qa * s;
            jxx -= kqaSin * dirX * dirX;
            jxz -= kqaSin * dirX * dirZ;
            jzz -= kqaSin * dirZ * dirZ;
        }
        double det = jxx * jzz - jxz * jxz;
        double denom = det > 0.05 ? det : 0.05;
        double slx = (jzz * sx - jxz * sz) / denom;
        double slz = (jxx * sz - jxz * sx) / denom;
        if (!double.IsFinite(slx) || !double.IsFinite(slz))
        {
            slx = 0.0;
            slz = 0.0;
        }
        double nx = -slx, ny = 1.0, nz = -slz;
        double length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (!double.IsFinite(length) || length < 1e-9)
        {
            nx = 0.0;
            ny = 1.0;
            nz = 0.0;
        }
        else
        {
            nx /= length;
            ny /= length;
            nz /= length;
        }
        height = ToFloat(sumH);
        slopeX = ToFloat(slx);
        slopeZ = ToFloat(slz);
        normalX = ToFloat(nx);
        normalY = ToFloat(ny);
        normalZ = ToFloat(nz);
    }

    internal bool ResolvePosition(float worldX, float worldZ, float stormBlend,
        out float paramX, out float paramZ, out float height,
        int iterations = 8, float damping = 0.78f)
    {
        paramX = 0f;
        paramZ = 0f;
        height = 0f;
        if (!Scalar.IsFinite(worldX) || !Scalar.IsFinite(worldZ)) return false;
        float t = NormalizeBlend(stormBlend);
        int iter = iterations < 1 ? 1 : iterations > 20 ? 20 : iterations;
        float damp = Scalar.IsFinite(damping) ? Scalar.Clamp(damping, 0.1f, 1f) : 0.78f;
        double targetX = (double)worldX - _anchorX;
        double targetZ = (double)worldZ - _anchorZ;
        double qx = targetX;
        double qz = targetZ;
        for (int it = 0; it < iter; it++)
        {
            DisplacementAtRelative(qx, qz, t, out double dx, out double dz);
            if (!double.IsFinite(dx) || !double.IsFinite(dz)) return false;
            double errorX = targetX - qx - dx;
            double errorZ = targetZ - qz - dz;
            if (!double.IsFinite(errorX) || !double.IsFinite(errorZ)) return false;
            qx += errorX * damp;
            qz += errorZ * damp;
            if (!double.IsFinite(qx) || !double.IsFinite(qz)) return false;
            if (Math.Abs(errorX) < 1e-5 && Math.Abs(errorZ) < 1e-5) break;
        }
        double h = HeightAtRelative(qx, qz, t);
        if (!double.IsFinite(h)) return false;
        float px = ToFloat(_anchorX + qx);
        float pz = ToFloat(_anchorZ + qz);
        float ph = ToFloat(h);
        if (!Scalar.IsFinite(px) || !Scalar.IsFinite(pz) || !Scalar.IsFinite(ph)) return false;
        paramX = px;
        paramZ = pz;
        height = ph;
        return true;
    }

    private void DisplacementAtRelative(double relX, double relZ, float t, out double dx, out double dz)
    {
        dx = 0.0;
        dz = 0.0;
        int count = ActiveCount();
        for (int i = 0; i < count; i++)
        {
            double qaBase = (double)_qBase[i] * _baseAmp[i];
            double qaStorm = (double)_qStorm[i] * _stormAmp[i];
            double qa = qaBase + (qaStorm - qaBase) * t;
            if (qa == 0.0) continue;
            double theta = _k[i] * (_dirX[i] * relX + _dirZ[i] * relZ) + _phase[i];
            double horizontal = qa * Math.Cos(theta);
            dx += horizontal * _dirX[i];
            dz += horizontal * _dirZ[i];
        }
    }

    private double HeightAtRelative(double relX, double relZ, float t)
    {
        double sum = 0.0;
        int count = ActiveCount();
        for (int i = 0; i < count; i++)
        {
            float amp = _baseAmp[i] + (_stormAmp[i] - _baseAmp[i]) * t;
            if (amp == 0f) continue;
            double theta = _k[i] * (_dirX[i] * relX + _dirZ[i] * relZ) + _phase[i];
            sum += amp * Math.Sin(theta);
        }
        return sum;
    }

    private int ActiveCount() => _active < 0 ? 0 : _active > MaxWaves ? MaxWaves : _active;

    private static float NormalizeBlend(float stormBlend)
    {
        if (float.IsNaN(stormBlend)) return 0f;
        if (stormBlend <= 0f) return 0f;
        if (stormBlend >= 1f) return 1f;
        return stormBlend;
    }

    private static float NonNegative(float value) =>
        Scalar.IsFinite(value) && value > 0f ? value : 0f;

    private static float ToFloat(double value)
    {
        if (!double.IsFinite(value)) return 0f;
        float result = (float)value;
        return float.IsFinite(result) ? result : 0f;
    }
}

// Fixed-size curved ship wake trail ring buffer (4 ships x 4 segments = 16 GPU segments, zero per-frame allocs).
internal sealed class OceanWakeTrail
{
    internal const int MaxShips = 4;
    internal const int SegsPerShip = 4;
    internal const int MaxSegments = MaxShips * SegsPerShip;

    private struct Node
    {
        public double X, Z;
        public float HalfWidth;
        public float Age;
        public float MaxAge;
        public float Strength;
        public bool Valid;
    }

    private struct ShipTrack
    {
        public int Id;
        public bool Seen;
        public float LastRadius;
        public float LastSpeed;
        public int Count;
        public int Head; // index of newest node
        public Node[] Nodes;
    }

    internal struct Segment
    {
        public double X0, Z0, X1, Z1;
        public float HalfWidth0, HalfWidth1;
        public float Age01;
        public float Strength;
    }

    private readonly ShipTrack[] _tracks = new ShipTrack[MaxShips];
    private readonly Segment[] _segments = new Segment[MaxSegments];
    internal int SegmentCount { get; private set; }

    internal OceanWakeTrail()
    {
        for (int i = 0; i < MaxShips; i++)
            _tracks[i].Nodes = new Node[SegsPerShip + 1];
    }

    internal void Clear()
    {
        for (int i = 0; i < MaxShips; i++)
        {
            _tracks[i].Id = 0;
            _tracks[i].Seen = false;
            _tracks[i].Count = 0;
            _tracks[i].Head = 0;
            Array.Clear(_tracks[i].Nodes, 0, _tracks[i].Nodes.Length);
        }
        SegmentCount = 0;
    }

    internal void BeginTick(float dt)
    {
        float step = Scalar.IsFinite(dt) && dt > 0f ? Math.Min(dt, 0.25f) : 0f;
        for (int i = 0; i < MaxShips; i++)
        {
            _tracks[i].Seen = false;
            if (_tracks[i].Id == 0) continue;
            for (int n = 0; n < _tracks[i].Nodes.Length; n++)
            {
                if (!_tracks[i].Nodes[n].Valid) continue;
                _tracks[i].Nodes[n].Age += step;
                if (_tracks[i].Nodes[n].Age >= _tracks[i].Nodes[n].MaxAge)
                    _tracks[i].Nodes[n].Valid = false;
            }
            CompactTrack(ref _tracks[i]);
        }
    }

    internal void RecordShip(int shipId, double globalX, double globalZ, float headingX, float headingZ,
        float radius, float speed, float strength)
    {
        if (shipId == 0 || !double.IsFinite(globalX) || !double.IsFinite(globalZ) ||
            !Scalar.IsFinite(headingX) || !Scalar.IsFinite(headingZ) ||
            !Scalar.IsFinite(radius) || !Scalar.IsFinite(speed) || !Scalar.IsFinite(strength) || strength <= 0f)
            return;

        int slot = FindOrClaimSlot(shipId);
        ref ShipTrack track = ref _tracks[slot];
        track.Seen = true;
        float r = Math.Max(radius, 4f);
        track.LastRadius = r;
        track.LastSpeed = Math.Max(speed, 1f);
        double sternX = globalX - headingX * r * 0.9;
        double sternZ = globalZ - headingZ * r * 0.9;
        float halfW = Scalar.Clamp(r * 0.14f, 3f, 22f);
        float trailLen = Math.Max(r * 6f, track.LastSpeed * 22f);
        float maxAge = Scalar.Clamp(trailLen / Math.Max(track.LastSpeed, 2f), 12f, 45f);
        float spacing = Scalar.Clamp(r * 1.6f, 18f, 65f);
        float maxJump = Math.Max(spacing * 12f, 600f);

        if (track.Count == 0)
        {
            PushHead(ref track, sternX, sternZ, halfW, maxAge, strength);
            return;
        }

        ref Node head = ref track.Nodes[track.Head];
        double dx = sternX - head.X;
        double dz = sternZ - head.Z;
        double dist2 = dx * dx + dz * dz;
        if (dist2 > maxJump * maxJump)
        {
            Array.Clear(track.Nodes, 0, track.Nodes.Length);
            track.Count = 0;
            track.Head = 0;
            PushHead(ref track, sternX, sternZ, halfW, maxAge, strength);
            return;
        }
        if (dist2 >= spacing * spacing)
        {
            PushHead(ref track, sternX, sternZ, halfW, maxAge, strength);
        }
        else
        {
            // Continuously slide newest anchor node with the stern so there is no gap behind the ship.
            head.X = sternX;
            head.Z = sternZ;
            head.HalfWidth = halfW;
            head.Age = 0f;
            head.MaxAge = maxAge;
            head.Strength = strength;
            head.Valid = true;
        }
    }

    internal int BuildSegments()
    {
        int outCount = 0;
        for (int i = 0; i < MaxShips; i++)
        {
            ref ShipTrack track = ref _tracks[i];
            if (track.Id == 0) continue;
            if (!track.Seen && track.Count < 2)
            {
                track.Id = 0;
                track.Count = 0;
                continue;
            }
            if (track.Count < 2) continue;
            int len = track.Nodes.Length;
            for (int s = 0; s < track.Count - 1 && outCount < MaxSegments; s++)
            {
                int i0 = (track.Head - s + len) % len;
                int i1 = (track.Head - s - 1 + len) % len;
                Node n0 = track.Nodes[i0];
                Node n1 = track.Nodes[i1];
                if (!n0.Valid || !n1.Valid) break;
                float age0 = Scalar.Clamp01(n0.Age / Math.Max(n0.MaxAge, 1f));
                float age1 = Scalar.Clamp01(n1.Age / Math.Max(n1.MaxAge, 1f));
                float strength = Math.Min(n0.Strength, n1.Strength) * (1f - 0.5f * (age0 + age1));
                if (strength <= 0.01f) continue;
                _segments[outCount++] = new Segment
                {
                    X0 = n0.X,
                    Z0 = n0.Z,
                    X1 = n1.X,
                    Z1 = n1.Z,
                    HalfWidth0 = n0.HalfWidth + age0 * n0.HalfWidth * 2.8f,
                    HalfWidth1 = n1.HalfWidth + age1 * n1.HalfWidth * 2.8f,
                    Age01 = 0.5f * (age0 + age1),
                    Strength = strength,
                };
            }
        }
        SegmentCount = outCount;
        return outCount;
    }

    internal Segment GetSegment(int index) => _segments[index];

    private int FindOrClaimSlot(int shipId)
    {
        int free = -1;
        int oldestUnseen = -1;
        float oldestAge = -1f;
        for (int i = 0; i < MaxShips; i++)
        {
            if (_tracks[i].Id == shipId) return i;
            if (_tracks[i].Id == 0 && free < 0) free = i;
            if (!_tracks[i].Seen && _tracks[i].Id != 0)
            {
                float age = _tracks[i].Count > 0 ? _tracks[i].Nodes[_tracks[i].Head].Age : float.MaxValue;
                if (age > oldestAge) { oldestAge = age; oldestUnseen = i; }
            }
        }
        int chosen = free >= 0 ? free : (oldestUnseen >= 0 ? oldestUnseen : 0);
        _tracks[chosen].Id = shipId;
        _tracks[chosen].Count = 0;
        _tracks[chosen].Head = 0;
        Array.Clear(_tracks[chosen].Nodes, 0, _tracks[chosen].Nodes.Length);
        return chosen;
    }

    private static void PushHead(ref ShipTrack track, double x, double z, float halfWidth, float maxAge, float strength)
    {
        int len = track.Nodes.Length;
        track.Head = (track.Head + 1) % len;
        track.Nodes[track.Head] = new Node
        {
            X = x,
            Z = z,
            HalfWidth = halfWidth,
            Age = 0f,
            MaxAge = maxAge,
            Strength = strength,
            Valid = true,
        };
        if (track.Count < len) track.Count++;
    }

    private static void CompactTrack(ref ShipTrack track)
    {
        int len = track.Nodes.Length;
        int validCount = 0;
        for (int s = 0; s < track.Count; s++)
        {
            int idx = (track.Head - s + len) % len;
            if (!track.Nodes[idx].Valid) break;
            validCount++;
        }
        track.Count = validCount;
        if (validCount == 0 && !track.Seen) track.Id = 0;
    }
}

/// <summary>Gates ocean replacement off non-playable states (MainMenu, Encyclopedia, loading/waiting) to avoid double-attach.</summary>
internal static class OceanAttachPolicy
{
    internal static bool CanAttach(bool isEncyclopedia, bool isMenu, bool isUninitialized, bool isServerWaiting) =>
        !isEncyclopedia && !isMenu && !isUninitialized && !isServerWaiting;
}
