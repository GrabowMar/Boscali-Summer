using System;

namespace BoscaliSummer.Features.UrbanCombat.Domain
{
    internal static class FirefightAudioSynth
    {
        public static float[] Generate(int sampleRate, float seconds, uint seed)
        {
            int count = Math.Max(1, (int)Math.Round(sampleRate * seconds));
            var samples = new float[count];
            uint rng = seed == 0u ? 0x6D2B79F5u : seed;

            float t = 0.2f;
            while (t < seconds - 0.1f)
            {
                int shots = 3 + (int)(Next01(ref rng) * 7f);
                if (shots > 9) shots = 9;
                float rattleGain = 0.3f + 0.7f * Next01(ref rng);
                float shotTime = t;
                for (int s = 0; s < shots && shotTime < seconds; s++)
                {
                    float amp = (0.5f + 0.5f * Next01(ref rng)) * rattleGain;
                    AddShot(samples, sampleRate, shotTime, amp, ref rng);
                    shotTime += 0.07f + 0.06f * Next01(ref rng);
                }
                t += 0.4f + 1.2f * Next01(ref rng);
            }

            float thumpTime = 1.2f + 1.5f * Next01(ref rng);
            while (thumpTime < seconds - 0.2f)
            {
                AddThump(samples, sampleRate, thumpTime, ref rng);
                thumpTime += 2.5f + 2.5f * Next01(ref rng);
            }

            // One-pole low-pass filter (alpha = 0.35).
            float lp = 0f;
            for (int i = 0; i < count; i++)
            {
                lp += 0.35f * (samples[i] - lp);
                samples[i] = lp;
            }

            // Peak normalize to 0.9.
            float peak = 0f;
            for (int i = 0; i < count; i++)
            {
                float a = Math.Abs(samples[i]);
                if (a > peak) peak = a;
            }
            if (peak > 1e-6f)
            {
                float scale = 0.9f / peak;
                for (int i = 0; i < count; i++)
                    samples[i] *= scale;
            }

            // Crossfade last 50 ms into start for seamless loop.
            int fadeSamples = Math.Min(count / 4, (int)(sampleRate * 0.05f));
            for (int i = 0; i < fadeSamples; i++)
            {
                float u = (float)i / fadeSamples;
                int tail = count - fadeSamples + i;
                samples[i] = samples[i] * u + samples[tail] * (1f - u);
                samples[tail] *= u;
            }

            return samples;
        }

        private static void AddShot(float[] samples, int sampleRate, float startSec, float amp, ref uint rng)
        {
            int start = (int)(startSec * sampleRate);
            int len = (int)(sampleRate * 0.04f);
            float attackSamples = Math.Max(1f, sampleRate * 0.0005f);
            float decayRate = 1f / Math.Max(1f, sampleRate * 0.005f);
            for (int i = 0; i < len; i++)
            {
                int idx = start + i;
                if (idx < 0 || idx >= samples.Length) continue;
                float env = i < attackSamples
                    ? i / attackSamples
                    : (float)Math.Exp(-(i - attackSamples) * decayRate);
                float noise = Next01(ref rng) * 2f - 1f;
                samples[idx] += noise * env * amp;
            }
        }

        private static void AddThump(float[] samples, int sampleRate, float startSec, ref uint rng)
        {
            int start = (int)(startSec * sampleRate);
            int len = (int)(sampleRate * 0.45f);
            float decayRate = 1f / Math.Max(1f, sampleRate * 0.12f);
            float noiseLp = 0f;
            for (int i = 0; i < len; i++)
            {
                int idx = start + i;
                if (idx < 0 || idx >= samples.Length) continue;
                float time = (float)i / sampleRate;
                float env = (float)Math.Exp(-i * decayRate);
                float tone = (float)Math.Sin(time * 70.0 * 2.0 * Math.PI);
                noiseLp += 0.12f * ((Next01(ref rng) * 2f - 1f) - noiseLp);
                samples[idx] += (tone * 0.65f + noiseLp * 0.55f) * env * 0.9f;
            }
        }

        private static float Next01(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) / 16777216f;
        }
    }
}
