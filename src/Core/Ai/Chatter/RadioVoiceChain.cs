using System;

namespace BoscaliSummer.Core.Ai.Chatter;

/// <summary>
/// The sound of a voice over a military radio, sample by sample: band limit, presence, levelling with a noise floor that
/// swells in the pauses, clipped transmitter, coarse digital vocoder, signal flutter, helmet reflections. Mono, no allocation.
/// </summary>
internal sealed class RadioVoiceChain
{
    private const int Block = 16, MaxEcho = 1024;
    private const float Threshold = 0.05f, Level = 0.8f;

    private struct Biquad
    {
        private float b0, b1, b2, a1, a2, z1, z2;

        // RBJ cookbook: 0 low pass, 1 high pass, 2 peak of gainDb.
        public void Set(int kind, float hz, float q, float gainDb, float rate)
        {
            double w = 2.0 * System.Math.PI * System.Math.Min(hz, rate * 0.45f) / rate, cos = System.Math.Cos(w), alpha = System.Math.Sin(w) / (2.0 * q);
            double a = System.Math.Pow(10.0, gainDb / 40.0), n0, n1, n2, d0 = 1.0 + alpha, d1 = -2.0 * cos, d2 = 1.0 - alpha;
            if (kind == 0) { n0 = n2 = (1.0 - cos) / 2.0; n1 = 1.0 - cos; }
            else if (kind == 1) { n0 = n2 = (1.0 + cos) / 2.0; n1 = -(1.0 + cos); }
            else { n0 = 1.0 + alpha * a; n1 = -2.0 * cos; n2 = 1.0 - alpha * a; d0 = 1.0 + alpha / a; d2 = 1.0 - alpha / a; }
            b0 = (float)(n0 / d0); b1 = (float)(n1 / d0); b2 = (float)(n2 / d0); a1 = (float)(d1 / d0); a2 = (float)(d2 / d0);
        }

        public float Run(float x)
        {
            float y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return y;
        }

        public void Clear() => z1 = z2 = 0f;
    }

    private Biquad high, presence, lowA, lowB, block;
    private readonly float[] echo = new float[MaxEcho];
    private int echoAt, nearTap, farTap, holdLength, holdLeft, flutterLeft, flutterLength, quiet, quietAfter;
    private float grit, noise, strain, bias, attack, release, envelope, gain = 1f, gainStep, held, flutter = 1f, flutterStep, flutterMin;
    private uint seed = 0x9E3779B9;

    // strain 0 = clean link, 1 = a transmitter that is falling apart.
    public void Set(in ChatterBusProfile profile, float strainLevel, float rate)
    {
        strain = Clamp01(strainLevel);
        grit = Clamp01(profile.Distortion + 0.25f * strain);
        noise = profile.HissLevel * 0.06f * (1f + 2f * strain);
        high.Set(1, profile.HighPassHz, 0.8f, 0f, rate);
        presence.Set(2, 1900f, 0.8f, 5f, rate);
        // 0.54 and 1.31 make the two sections one steep 24 dB/octave edge.
        lowA.Set(0, profile.LowPassHz, 0.54f, 0f, rate);
        lowB.Set(0, profile.LowPassHz, 1.31f, 0f, rate);
        block.Set(1, 120f, 0.7f, 0f, rate);
        attack = 1f - (float)System.Math.Exp(-1.0 / (0.002 * rate));
        release = 1f - (float)System.Math.Exp(-1.0 / (0.12 * rate));
        bias = 0.12f * grit;
        nearTap = System.Math.Min(MaxEcho - 1, (int)(0.007f * rate));
        farTap = System.Math.Min(MaxEcho - 1, (int)(0.011f * rate));
        holdLength = System.Math.Max(1, (int)(rate / (11000f - 4000f * grit)));
        flutterLength = System.Math.Max(Block, (int)(0.07f * rate));
        flutterMin = 1f - 0.45f * grit;
        quietAfter = (int)(0.05f * rate);
    }

    public void Clear()
    {
        high.Clear(); presence.Clear(); lowA.Clear(); lowB.Clear(); block.Clear();
        Array.Clear(echo, 0, MaxEcho);
        envelope = held = flutterStep = gainStep = 0f;
        gain = flutter = 1f;
        holdLeft = flutterLeft = 0;
        quiet = quietAfter;
    }

    public float Next(float x)
    {
        // Digital silence is an unkeyed radio: no noise floor, and the state runs dry.
        quiet = x > 1e-6f || x < -1e-6f ? 0 : System.Math.Min(quiet + 1, quietAfter);
        x = presence.Run(high.Run(x));
        if (quiet < quietAfter) x += noise * Random();

        float level = x < 0f ? -x : x;
        envelope += (level - envelope) * (level > envelope ? attack : release);
        if ((echoAt & (Block - 1)) == 0)
        {
            // 5:1 above the threshold, made up so that every caller lands at the same loudness.
            float target = envelope > Threshold ? (float)System.Math.Pow(envelope / Threshold, -0.8) : 1f;
            gainStep = (target - gain) / Block;
        }
        gain += gainStep;
        x *= gain * (6f + 10f * grit);

        // Soft and lopsided, like a small transmitter driven too hard.
        x += bias;
        x = x / (1f + (x < 0f ? -x : x)) - bias / (1f + bias);
        x = block.Run(x);

        if (--holdLeft < 0) { held = x; holdLeft = holdLength - 1; }
        x += (held - x) * grit;
        x = lowB.Run(lowA.Run(x));

        if (--flutterLeft < 0)
        {
            flutterLeft = flutterLength;
            float r = 0.5f + 0.5f * Random(), next = flutterMin + (1f - flutterMin) * r;
            if (strain > 0f && 0.5f + 0.5f * Random() < 0.22f * strain) next = 0.04f;
            flutterStep = (next - flutter) / (flutterLength * 0.25f);
        }
        else if (flutterLeft == flutterLength - flutterLength / 4) flutterStep = 0f;
        flutter += flutterStep;
        x *= flutter;

        echo[echoAt] = x;
        float y = x + 0.2f * echo[(echoAt - nearTap) & (MaxEcho - 1)] - 0.14f * echo[(echoAt - farTap) & (MaxEcho - 1)];
        echoAt = (echoAt + 1) & (MaxEcho - 1);
        y *= Level;
        return y > 1f ? 1f : y < -1f ? -1f : y;
    }

    private float Random()
    {
        seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
        return (int)seed * (1f / 2147483648f);
    }

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
}
