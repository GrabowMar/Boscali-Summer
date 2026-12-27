using System;

namespace BoscaliSummer.Features.World.Domain;

internal struct WeatherAmbienceInput
{
    public float Rain01;
    public float CloudMoisture01;
    public float Snow01;
    public float WindSpeedMps;
    public float GustMps;
    public float Turbulence01;
    public float WindRightDot;
    public bool Cockpit;
    public float AirspeedMps;
    public float HeightAboveGroundM;
    public float SeaAltitudeM;
    public bool OverWater;
    public float Exposure01;
    public float TimeSeconds;
}

internal struct WeatherAmbienceMix
{
    public float RushGain;
    public float RushCutoffHz;
    public float RushPitch;

    public float PatterGain;
    public float PatterCutoffHz;
    public float PatterPitch;

    public float WindGain;
    public float WindCutoffHz;
    public float WindPitch;
    public float WindPan;

    public float OceanGain;
    public float OceanCutoffHz;
    public float OceanPitch;
}

internal struct ThunderStageProfile
{
    public float BodyGain;
    public float BodyCutoffHz;
    public float BodyPitch;
    public float CrackGain;
    public float CrackCutoffHz;
    public float CrackPitch;
    public float CockpitShake;
}

internal static class WeatherAudioModel
{
    private const float MaxOceanAltitudeM = 480f;
    private const float CloseCrackMaxDistanceM = 2600f;

    public static WeatherAmbienceMix Evaluate(in WeatherAmbienceInput input)
    {
        float rain = Unit(input.Rain01);
        float cloud = Unit(input.CloudMoisture01);
        float snow = Unit(input.Snow01);
        float exposure = Unit(input.Exposure01);
        float turbulence = Unit(input.Turbulence01);
        float windSpeed = Positive(input.WindSpeedMps);
        float gust = Positive(input.GustMps);
        float airspeed = Positive(input.AirspeedMps);
        float clock = Finite(input.TimeSeconds, 0f);

        float rainSwell = 1f
            + 0.055f * (float)Math.Sin(clock * 0.37f)
            + 0.025f * (float)Math.Sin(clock * 1.13f + 2.1f);

        float liquidRain = rain * (1f - 0.82f * snow);
        float icePrecip = rain * snow;

        float rushGain, rushCutoff, rushPitch;
        float patterGain, patterCutoff, patterPitch;

        if (input.Cockpit)
        {
            float speed01 = Unit(airspeed / 250f);
            float liquidPatter = (float)Math.Pow(liquidRain, 0.7f) * (0.40f + speed01 * 0.14f);
            float sleetPatter = (float)Math.Pow(icePrecip, 0.75f) * (0.14f + speed01 * 0.12f);
            float cloudPatter = (float)Math.Pow(cloud, 0.7f) * speed01 * 0.38f;
            float canopyWater = Math.Max(liquidPatter + sleetPatter, cloudPatter);

            patterGain = canopyWater * exposure * rainSwell;
            patterCutoff = (4200f + speed01 * 1100f) * (1f - 0.22f * snow);
            patterPitch = 0.98f + speed01 * 0.08f + snow * 0.10f;

            // Layer a muffled low-passed exterior downpour bed underneath canopy droplets in heavy rain
            // so severe storms carry exterior weight through the airframe instead of isolated dry ticks.
            float heavyStorm = Smooth01((rain - 0.18f) / 0.72f);
            float snowMuffle = 1f - 0.55f * snow;
            rushGain = heavyStorm * 0.115f * snowMuffle * (0.35f + 0.65f * exposure) * rainSwell;
            rushCutoff = 740f + heavyStorm * 360f * exposure;
            rushPitch = 0.92f;
        }
        else
        {
            patterGain = 0f;
            patterCutoff = 4200f;
            patterPitch = 1f;

            float height = Positive(input.HeightAboveGroundM, 1000f);
            float proximity = 1f / (1f + height / 48f);
            proximity *= proximity;
            float shelter = 0.22f + exposure * 0.78f;

            // Liquid rain roars on nearby ground/surfaces; blizzard snowfall retains a soft sleet/crystal hush.
            float precipEnergy = (float)Math.Pow(liquidRain, 0.7f) + (float)Math.Pow(icePrecip, 0.8f) * 0.32f;
            rushGain = precipEnergy * (0.042f + proximity * 0.255f) * shelter * rainSwell;
            float openCutoff = (2400f + proximity * 5100f) * (1f - 0.42f * snow);
            rushCutoff = 850f + Math.Max(0f, openCutoff - 850f) * exposure;
            rushPitch = 1f - 0.06f * snow;
        }

        // Environmental & storm/blizzard wind bed: fills ramp, hover, carrier deck, exterior orbit, and blizzards.
        float stormWindBoost = rain * (2.5f + 3.5f * snow) + cloud * 1.5f;
        float effectiveWind = windSpeed + gust * 0.65f + stormWindBoost;
        float windGain = 0f;
        float windCutoff = 1400f;
        float windPitch = 1f;
        float windPan = 0f;

        if (effectiveWind > 3.0f)
        {
            float wind01 = Smooth01((effectiveWind - 3.0f) / 26.0f);
            float gustWave = 0.84f
                + 0.11f * (float)Math.Sin(clock * 0.43f + 0.7f)
                + 0.07f * (float)Math.Sin(clock * 1.19f + 1.9f)
                + turbulence * 0.09f * (float)Math.Sin(clock * 2.71f);
            float shelter = 0.26f + 0.74f * exposure;

            if (input.Cockpit)
            {
                // Smoothly hand over to CanopyWindAudio as airspeed climbs past 25..75 m/s.
                float airspeedDuck = 1f - Smooth01((airspeed - 25f) / 50f);
                windGain = Math.Min(0.16f, wind01 * 0.145f * shelter * gustWave * airspeedDuck);
                windCutoff = 520f + wind01 * 560f * exposure + turbulence * 140f;
                windPitch = 0.88f + wind01 * 0.20f;
                windPan = Clamp(Finite(input.WindRightDot, 0f) * 0.14f, -0.18f, 0.18f);
            }
            else
            {
                windGain = Math.Min(0.32f, (0.025f + wind01 * 0.265f) * shelter * gustWave);
                windCutoff = 1050f + wind01 * 2350f * shelter + turbulence * 320f;
                windPitch = 0.86f + wind01 * 0.30f + (gustWave - 0.84f) * 0.18f;
                windPan = Clamp(Finite(input.WindRightDot, 0f) * 0.28f, -0.32f, 0.32f);
            }
        }

        // Ocean / coastal / carrier surf & wave swell ambience.
        float oceanGain = 0f;
        float oceanCutoff = 1600f;
        float oceanPitch = 1f;
        float seaAlt = Finite(input.SeaAltitudeM, 1000f);

        if (input.OverWater && seaAlt >= -1.5f && seaAlt < MaxOceanAltitudeM)
        {
            float clampedAlt = Math.Max(0f, seaAlt);
            float altFade = 1f - Smooth01(clampedAlt / MaxOceanAltitudeM);
            float deckProximity = 1f / (1f + clampedAlt / 55f);
            float seaState01 = Unit((windSpeed + gust * 0.4f) / 22f * 0.8f + rain * 0.25f);
            float waveSwell = 0.88f
                + 0.10f * (float)Math.Sin(clock * 0.82f)
                + 0.05f * (float)Math.Sin(clock * 0.31f + 1.3f);

            float baseSurf = (0.045f + seaState01 * 0.21f) * (0.30f + 0.70f * deckProximity) * altFade * waveSwell;
            if (input.Cockpit)
            {
                float cockpitSeaDuck = 1f - Smooth01((airspeed - 18f) / 38f);
                oceanGain = baseSurf * 0.28f * (0.35f + 0.65f * exposure) * cockpitSeaDuck;
                oceanCutoff = 480f + seaState01 * 340f;
                oceanPitch = 0.90f + seaState01 * 0.12f;
            }
            else
            {
                oceanGain = Math.Min(0.28f, baseSurf * (0.45f + 0.55f * exposure));
                oceanCutoff = 1150f + deckProximity * (900f + seaState01 * 1750f);
                oceanPitch = 0.90f + seaState01 * 0.16f;
            }
        }

        return new WeatherAmbienceMix
        {
            RushGain = rushGain,
            RushCutoffHz = Clamp(rushCutoff, 350f, 12000f),
            RushPitch = Clamp(rushPitch, 0.75f, 1.25f),
            PatterGain = patterGain,
            PatterCutoffHz = Clamp(patterCutoff, 800f, 12000f),
            PatterPitch = Clamp(patterPitch, 0.80f, 1.30f),
            WindGain = windGain,
            WindCutoffHz = Clamp(windCutoff, 380f, 9000f),
            WindPitch = Clamp(windPitch, 0.75f, 1.35f),
            WindPan = windPan,
            OceanGain = oceanGain,
            OceanCutoffHz = Clamp(oceanCutoff, 380f, 8000f),
            OceanPitch = Clamp(oceanPitch, 0.78f, 1.25f),
        };
    }

    public static ThunderStageProfile EvaluateThunder(float distanceM, bool cockpit, uint seed)
    {
        float dist = Positive(distanceM, 10000f);
        float jitter = WeatherMath.Hash01(seed, 20);

        float bodyGain = LightningMath.ThunderGain(dist, cockpit ? 0.58f : 0.74f);
        float openBodyCutoff = 420f + 9100f / (1f + dist / 900f);
        float bodyCutoff = cockpit ? Math.Min(2500f, openBodyCutoff * 0.60f) : openBodyCutoff;

        // Distance-staged pitch: close bolts snap punchy and fast, distant horizon thunder stretches into deep rumble.
        float far01 = Smooth01((dist - 1800f) / 13500f);
        float bodyPitch = (1.03f - 0.27f * far01) + (jitter - 0.5f) * 0.10f;

        float crackGain = 0f;
        float crackCutoff = cockpit ? 2800f : 9500f;
        float crackPitch = 0.96f + WeatherMath.Hash01(seed, 21) * 0.20f;
        if (dist < CloseCrackMaxDistanceM)
        {
            float closeness = 1f - Smooth01(dist / CloseCrackMaxDistanceM);
            crackGain = closeness * closeness * (cockpit ? 0.46f : 0.72f);
            float openCrackCutoff = 4800f + closeness * 6200f;
            crackCutoff = cockpit ? Math.Min(2950f, openCrackCutoff * 0.45f) : openCrackCutoff;
        }

        float shake = cockpit ? 1f - Unit(dist / 3600f) : 0f;

        return new ThunderStageProfile
        {
            BodyGain = bodyGain,
            BodyCutoffHz = Clamp(bodyCutoff, 320f, 14000f),
            BodyPitch = Clamp(bodyPitch, 0.70f, 1.20f),
            CrackGain = crackGain,
            CrackCutoffHz = Clamp(crackCutoff, 800f, 14000f),
            CrackPitch = Clamp(crackPitch, 0.85f, 1.25f),
            CockpitShake = shake,
        };
    }

    private static float Finite(float v, float fallback) => float.IsFinite(v) ? v : fallback;
    private static float Positive(float v, float fallback = 0f) => float.IsFinite(v) ? Math.Max(0f, v) : fallback;
    private static float Unit(float v) => float.IsFinite(v) ? Math.Max(0f, Math.Min(1f, v)) : 0f;
    private static float Clamp(float v, float lo, float hi) => Math.Max(lo, Math.Min(hi, float.IsFinite(v) ? v : lo));
    private static float Smooth01(float x)
    {
        float u = Unit(x);
        return u * u * (3f - 2f * u);
    }
}

internal static class WeatherAmbienceSynth
{
    private const double Tau = Math.PI * 2.0;

    public static float[] GenerateWindLoop(int sampleRate, float seconds, uint seed)
    {
        int rate = Math.Max(8000, sampleRate);
        int count = Math.Max(256, (int)Math.Round(rate * Math.Max(0.5f, seconds)));
        int fade = Math.Min(count / 4, Math.Max(64, (int)(rate * 0.15f)));
        int warmup = Math.Max(64, (int)(rate * 0.20f));
        int total = count + fade;

        var raw = new float[total];
        uint rng = seed == 0u ? 0xA11CE55u : seed;

        // Warm low-airmass roar + mid gust airflow bands using two cascade 1-pole filters + bandpass difference.
        float subLp = 0f;
        float midLpA = 0f, midLpB = 0f;
        float airLp = 0f;

        int gusts = Math.Max(1, (int)Math.Round(seconds / 8f));
        float alphaSub = OnePoleAlpha(rate, 185f);
        float alphaAir = OnePoleAlpha(rate, 1650f);

        for (int s = -warmup; s < total; s++)
        {
            float white = NextSigned(ref rng);
            double phase = (double)(s >= 0 ? s : s + count) / count;

            // Gusts: whole numbers of breaths to a loop, so it closes, and no common beat between them in a long one.
            float swell = 0.74f
                + 0.16f * (float)Math.Sin(Tau * gusts * phase + 0.4)
                + 0.08f * (float)Math.Sin(Tau * (2 * gusts + (gusts > 1 ? 1 : 0)) * phase + 1.9)
                + 0.05f * (float)Math.Sin(Tau * (3 * gusts + (gusts > 1 ? 2 : 0)) * phase + 3.1);

            float midHz = 360f
                + 140f * (float)Math.Sin(Tau * gusts * phase + 0.9)
                + 70f * (float)Math.Sin(Tau * (3 * gusts + (gusts > 1 ? 2 : 0)) * phase + 2.2);
            float alphaMid = OnePoleAlpha(rate, midHz);

            subLp += alphaSub * (white - subLp);
            midLpA += alphaMid * (white - midLpA);
            midLpB += alphaMid * (midLpA - midLpB);
            float midBand = midLpA - subLp;
            airLp += alphaAir * (white - airLp);
            float hissBand = airLp - midLpB;

            float sample = (subLp * 0.62f + midBand * 0.48f + hissBand * 0.18f) * swell;
            if (s >= 0) raw[s] = sample;
        }

        return FinalizeSeamlessLoop(raw, count, fade, 0.86f);
    }

    public static float[] GenerateOceanLoop(int sampleRate, float seconds, uint seed)
    {
        int rate = Math.Max(8000, sampleRate);
        int count = Math.Max(256, (int)Math.Round(rate * Math.Max(0.5f, seconds)));
        int fade = Math.Min(count / 4, Math.Max(64, (int)(rate * 0.18f)));
        int warmup = Math.Max(64, (int)(rate * 0.25f));
        int total = count + fade;

        var raw = new float[total];
        uint rng = seed == 0u ? 0x5EA0CEAu : seed;

        float deepLp1 = 0f, deepLp2 = 0f;
        float washLp = 0f, foamLp = 0f;
        // A wave about every four and a half seconds; the first two stand where the short loop had them.
        int waves = Math.Max(2, (int)Math.Round(seconds / 4.5f));
        var centres = new float[waves];
        var heights = new float[waves];
        for (int w = 0; w < waves; w++)
        {
            centres[w] = (w + 0.36f + (w % 2 == 0 ? 0f : -0.04f) + (w < 2 ? 0f : 0.3f * (WeatherMath.Hash01(seed, w, 1) - 0.5f))) / waves;
            heights[w] = w == 0 ? 1f : w == 1 ? 0.82f : 0.55f + 0.5f * WeatherMath.Hash01(seed, w, 2);
        }
        float alphaDeep = OnePoleAlpha(rate, 130f);
        float alphaFoam = OnePoleAlpha(rate, 2400f);

        for (int s = -warmup; s < total; s++)
        {
            float white = NextSigned(ref rng);
            double u = (double)(s >= 0 ? s : s + count) / count;
            u -= Math.Floor(u);

            // Rolling wave crests, no two alike (swell in -> whitecap crest -> receding wash).
            float crest = 0f;
            for (int w = 0; w < waves; w++) crest += WaveEnvelope((float)u, centres[w], 2f / waves) * heights[w];
            crest = Math.Min(1.25f, crest);

            float washHz = 340f + crest * 1250f;
            float alphaWash = OnePoleAlpha(rate, washHz);

            deepLp1 += alphaDeep * (white - deepLp1);
            deepLp2 += alphaDeep * (deepLp1 - deepLp2);
            washLp += alphaWash * (white - washLp);
            foamLp += alphaFoam * (white - foamLp);

            float foamBand = (foamLp - washLp) * (crest * crest);
            float sample = deepLp2 * (0.48f + 0.30f * crest) + washLp * (0.16f + 0.46f * crest) + foamBand * 0.30f;
            if (s >= 0) raw[s] = sample;
        }

        return FinalizeSeamlessLoop(raw, count, fade, 0.86f);
    }

    public static float[] GenerateThunderCrack(int sampleRate, float seconds, uint seed)
    {
        int rate = Math.Max(8000, sampleRate);
        int count = Math.Max(128, (int)Math.Round(rate * Math.Max(0.2f, seconds)));
        var buf = new float[count];
        uint rng = seed == 0u ? 0xB017C2ACu : seed;

        // Primary return-stroke snap at 8 ms + secondary branch crack at 54 ms + close air-tear & shock thump.
        AddArcBurst(buf, rate, startSec: 0.008f, durationSec: 0.065f, decaySec: 0.014f, gain: 1.0f, ref rng);
        AddArcBurst(buf, rate, startSec: 0.052f, durationSec: 0.085f, decaySec: 0.022f, gain: 0.62f, ref rng);
        AddArcBurst(buf, rate, startSec: 0.115f, durationSec: 0.140f, decaySec: 0.038f, gain: 0.34f, ref rng);

        float bodyLp = 0f;
        float alphaBody = OnePoleAlpha(rate, 420f);
        double phase = 0.0;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / rate;
            if (t >= 0.008f)
            {
                float dtStrike = t - 0.008f;
                float shockEnv = (float)Math.Exp(-dtStrike / 0.155f);
                float freq = 62f + 150f * (float)Math.Exp(-dtStrike / 0.032f);
                phase += Tau * freq / rate;
                bodyLp += alphaBody * (NextSigned(ref rng) - bodyLp);
                buf[i] += ((float)Math.Sin(phase) * 0.48f + bodyLp * 0.65f) * shockEnv;
            }
        }

        // Smooth 35 ms cosine fade-out at tail so clip terminates cleanly at 0.
        int tail = Math.Min(count / 3, Math.Max(32, (int)(rate * 0.035f)));
        for (int i = 0; i < tail; i++)
        {
            float fade = 0.5f * (1f - (float)Math.Cos(Math.PI * i / tail));
            buf[count - 1 - i] *= fade;
        }

        NormalizePeak(buf, 0.90f);
        return buf;
    }

    private static void AddArcBurst(float[] buf, int rate, float startSec, float durationSec, float decaySec, float gain, ref uint rng)
    {
        int start = Math.Max(0, (int)(startSec * rate));
        int len = Math.Max(16, (int)(durationSec * rate));
        float attack = Math.Max(1f, rate * 0.00045f);
        float invDecay = 1f / Math.Max(1f, rate * decaySec);
        float tearLp = 0f;
        float alphaTear = OnePoleAlpha(rate, 3800f);

        for (int i = 0; i < len; i++)
        {
            int idx = start + i;
            if (idx >= buf.Length) break;
            float env = i < attack ? i / attack : (float)Math.Exp(-(i - attack) * invDecay);
            float n = NextSigned(ref rng);
            tearLp += alphaTear * (n - tearLp);
            // Crackle spikes emulate close stepped-leader ionization tearing.
            float spike = Next01(ref rng) > 0.92f ? n * 1.45f : tearLp;
            buf[idx] += spike * env * gain;
        }
    }

    private static float WaveEnvelope(float u, float center, float scale)
    {
        float d = u - center;
        if (d > 0.5f) d -= 1f;
        if (d < -0.5f) d += 1f;
        // Fast swelling approach (d < 0, width 0.13) -> long foaming receding wash (d >= 0, width 0.27).
        float width = (d < 0f ? 0.13f : 0.27f) * scale;
        float x = d / width;
        return (float)Math.Exp(-x * x * 2.2f);
    }

    private static float[] FinalizeSeamlessLoop(float[] raw, int count, int fade, float targetPeak)
    {
        var outBuf = new float[count];
        for (int i = 0; i < fade; i++)
        {
            float u = (float)i / fade;
            outBuf[i] = raw[i] * u + raw[count + i] * (1f - u);
        }
        for (int i = fade; i < count; i++)
            outBuf[i] = raw[i];

        RemoveDc(outBuf);
        NormalizePeak(outBuf, targetPeak);
        return outBuf;
    }

    private static void RemoveDc(float[] buf)
    {
        if (buf.Length == 0) return;
        double sum = 0.0;
        for (int i = 0; i < buf.Length; i++) sum += buf[i];
        float mean = (float)(sum / buf.Length);
        for (int i = 0; i < buf.Length; i++) buf[i] -= mean;
    }

    private static void NormalizePeak(float[] buf, float targetPeak)
    {
        float peak = 0f;
        for (int i = 0; i < buf.Length; i++)
        {
            float a = Math.Abs(buf[i]);
            if (a > peak) peak = a;
        }
        if (peak <= 1e-6f) return;
        float scale = targetPeak / peak;
        for (int i = 0; i < buf.Length; i++)
            buf[i] *= scale;
    }

    private static float OnePoleAlpha(int sampleRate, float cutoffHz)
    {
        float clamped = Math.Max(20f, Math.Min(sampleRate * 0.45f, cutoffHz));
        return 1f - (float)Math.Exp(-Tau * clamped / sampleRate);
    }

    private static float Next01(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0x00FFFFFFu) / 16777216f;
    }

    private static float NextSigned(ref uint state) => Next01(ref state) * 2f - 1f;
}
