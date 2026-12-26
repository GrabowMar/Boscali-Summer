using UnityEngine;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Engine-agnostic procedural mono <see cref="AudioClip"/> factory, LCG noise, soft-knee RMS/tanh limiters,
/// and 2D/3D <see cref="AudioSource"/> setup helpers shared across UI, cockpit, and world audio cues.
/// </summary>
public static class AvAudioSynth
{
    public static AudioClip CreateMono(
        string name,
        int sampleRate,
        float[] samples,
        bool hideAndDontSave = true)
    {
        if (samples == null || samples.Length == 0 || sampleRate <= 0) return null;
        AudioClip clip = AudioClip.Create(name ?? string.Empty, samples.Length, 1, sampleRate, false);
        if (clip == null) return null;
        if (hideAndDontSave) clip.hideFlags = HideFlags.HideAndDontSave;
        if (!clip.SetData(samples, 0))
        {
            Object.Destroy(clip);
            return null;
        }
        return clip;
    }

    public static float NextWhiteNoise(ref uint lcgState)
    {
        lcgState = unchecked(lcgState * 1664525u + 1013904223u);
        return ((lcgState >> 8) * (1f / 8388608f)) - 1f;
    }

    public static float SoftClipTanh(float sample, float drive = 1f) =>
        (float)System.Math.Tanh(sample * drive);

    public static void NormalizeRmsSoftKnee(float[] samples, float targetRms, float knee = 0.8f)
    {
        if (samples == null || samples.Length == 0 || targetRms <= 0f) return;
        double sum = 0.0;
        for (int i = 0; i < samples.Length; i++)
        {
            float s = samples[i];
            sum += (double)s * s;
        }

        float rms = (float)System.Math.Sqrt(sum / samples.Length);
        if (rms < 1e-4f) return;

        float gain = Mathf.Clamp(targetRms / rms, 0.1f, 8f);
        float clampedKnee = Mathf.Clamp(knee, 0.1f, 0.99f);
        float invHeadroom = 1f / (1f - clampedKnee);
        for (int i = 0; i < samples.Length; i++)
        {
            float x = samples[i] * gain;
            float a = System.Math.Abs(x);
            if (a > clampedKnee)
            {
                float compressed = clampedKnee + (1f - clampedKnee) *
                    (float)System.Math.Tanh((a - clampedKnee) * invHeadroom);
                x = x < 0f ? -compressed : compressed;
            }
            samples[i] = x;
        }
    }

    public static void Configure2D(AudioSource source, bool loop = false, int priority = 40)
    {
        if (source == null) return;
        source.playOnAwake = false;
        source.loop = loop;
        source.spatialBlend = 0f;
        source.dopplerLevel = 0f;
        source.reverbZoneMix = 0f;
        source.priority = priority;
    }

    public static void Configure3D(
        AudioSource source,
        float minDistance,
        float maxDistance,
        bool loop = false,
        int priority = 128)
    {
        if (source == null) return;
        source.playOnAwake = false;
        source.loop = loop;
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;
        source.priority = priority;
    }
}
