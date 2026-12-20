using System;
using UnityEngine;
using BoscaliSummer.Features.Wing.Domain.UnitControl;

namespace BoscaliSummer.Features.Wing.Presentation.UnitControl
{
    /// <summary>
    /// Procedural in-memory tactical audio cues for the GTA VI-inspired stepped aerial unit-switch camera.
    /// Generates subtle low-frequency sub-thumps and crisp optical shutter transients with zero external assets.
    /// </summary>
    internal sealed class UnitSwitchAudio
    {
        private const int SampleRate = 44100;

        private AudioSource source;
        private AudioClip ascentClip;
        private AudioClip descentClip;
        private AudioClip touchdownClip;

        public void PlayBeat(
            Transform host,
            SwitchTransitionPhase phase,
            int beatIndex,
            int totalBeats,
            bool fromTacticalMap)
        {
            if (host == null) return;
            EnsureInitialized(host);
            if (source == null) return;

            bool isAscent = phase == SwitchTransitionPhase.Ascent;
            AudioClip clip = isAscent ? ascentClip : descentClip;
            if (clip == null) return;

            float pitch;
            float volume;
            if (isAscent)
            {
                pitch = Mathf.Clamp(0.92f + beatIndex * 0.08f, 0.85f, 1.20f);
                volume = 0.28f;
            }
            else
            {
                int safeTotal = Math.Max(totalBeats, 1);
                float descentStep = fromTacticalMap
                    ? Mathf.Clamp01(beatIndex / (float)Math.Max(safeTotal - 1, 1))
                    : Mathf.Clamp01((beatIndex - Math.Max(safeTotal - 3, 0)) / 2f);
                pitch = Mathf.Lerp(1.10f, 0.90f, descentStep);
                volume = fromTacticalMap ? 0.30f : 0.32f;
            }

            RefreshMixerRouting();
            source.pitch = pitch;
            source.PlayOneShot(clip, volume);
        }

        public void PlayTouchdown(Transform host)
        {
            if (host == null) return;
            EnsureInitialized(host);
            if (source == null || touchdownClip == null) return;

            RefreshMixerRouting();
            source.pitch = 1.0f;
            source.PlayOneShot(touchdownClip, 0.24f);
        }

        public void ResetForScene()
        {
            if (source != null)
            {
                source.Stop();
                UnityEngine.Object.Destroy(source);
                source = null;
            }
        }

        public void Dispose()
        {
            ResetForScene();
            DestroyClip(ref ascentClip);
            DestroyClip(ref descentClip);
            DestroyClip(ref touchdownClip);
        }

        private void EnsureInitialized(Transform host)
        {
            if (ascentClip == null)
                ascentClip = SynthesizeBeatClip("BoscaliUnitSwitchAscent", 0.17f, 108f, 46f, 0.18f, 1750f, 0x1A2B3C4Du);
            if (descentClip == null)
                descentClip = SynthesizeBeatClip("BoscaliUnitSwitchDescent", 0.19f, 138f, 50f, 0.24f, 1450f, 0x5E6F7A8Bu);
            if (touchdownClip == null)
                touchdownClip = SynthesizeTouchdownClip("BoscaliUnitSwitchTouchdown", 0.13f, 0x9C0D1E2Fu);

            if (source == null && host != null)
            {
                source = host.gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.loop = false;
                source.spatialBlend = 0f;
                source.bypassEffects = true;
                source.bypassListenerEffects = true;
                source.bypassReverbZones = true;
                source.priority = 96;
                source.volume = 1f;
                RefreshMixerRouting();
            }
        }

        private void RefreshMixerRouting()
        {
            if (source == null) return;
            SoundManager sm = SoundManager.i;
            if (sm == null) return;
            if (sm.InterfaceMixer != null)
                source.outputAudioMixerGroup = sm.InterfaceMixer;
            else if (sm.EffectsMixer != null)
                source.outputAudioMixerGroup = sm.EffectsMixer;
        }

        private static AudioClip SynthesizeBeatClip(
            string clipName,
            float durationSeconds,
            float startFreqHz,
            float endFreqHz,
            float whooshGain,
            float clickFreqHz,
            uint seed)
        {
            int sampleCount = Math.Max(64, (int)(SampleRate * durationSeconds));
            float[] data = new float[sampleCount];

            double phase = 0.0;
            double clickPhase = 0.0;
            float lp1 = 0f;
            float lp2 = 0f;
            uint rng = seed;

            for (int i = 0; i < sampleCount; i++)
            {
                float t = i / (float)SampleRate;
                float u = i / (float)(sampleCount - 1);

                // Exponential frequency drop for a tight military-tactical sub-thump
                float freq = endFreqHz + (startFreqHz - endFreqHz) * Mathf.Exp(-t * 24f);
                phase += 2.0 * Math.PI * freq / SampleRate;

                float attack = Mathf.Clamp01(t / 0.0045f);
                float subEnv = attack * Mathf.Exp(-t * 17.5f);
                float sub = (float)Math.Sin(phase) * subEnv * 0.72f;

                // Subtle harmonic warmth (2nd harmonic, decays quickly)
                float body = (float)Math.Sin(phase * 2.0) * attack * Mathf.Exp(-t * 34f) * 0.14f;

                // Crisp micro optical shutter click on first 18ms
                clickPhase += 2.0 * Math.PI * clickFreqHz / SampleRate;
                float clickEnv = Mathf.Clamp01(t / 0.0012f) * Mathf.Exp(-t * 185f);
                float click = (float)Math.Sin(clickPhase) * clickEnv * 0.16f;

                // Band-shaped soft air whoosh tail
                rng = rng * 1664525u + 1013904223u;
                float white = ((rng >> 8) * (1f / 8388608f)) - 1f;
                lp1 += 0.18f * (white - lp1);
                lp2 += 0.045f * (lp1 - lp2);
                float bandNoise = lp1 - lp2;
                float whooshEnv = Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI) * Mathf.Exp(-t * 10f);
                float whoosh = bandNoise * whooshEnv * whooshGain;

                // Soft-clip gently to keep clean headroom
                float mixed = sub + body + click + whoosh;
                data[i] = (float)Math.Tanh(mixed * 1.15f) * 0.85f;
            }

            AudioClip clip = AudioClip.Create(clipName, sampleCount, 1, SampleRate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip SynthesizeTouchdownClip(string clipName, float durationSeconds, uint seed)
        {
            int sampleCount = Math.Max(64, (int)(SampleRate * durationSeconds));
            float[] data = new float[sampleCount];

            double phase = 0.0;
            double tickPhase = 0.0;
            float lp = 0f;
            uint rng = seed;

            for (int i = 0; i < sampleCount; i++)
            {
                float t = i / (float)SampleRate;
                float freq = 44f + 42f * Mathf.Exp(-t * 30f);
                phase += 2.0 * Math.PI * freq / SampleRate;
                tickPhase += 2.0 * Math.PI * 1120.0 / SampleRate;

                float attack = Mathf.Clamp01(t / 0.003f);
                float thump = (float)Math.Sin(phase) * attack * Mathf.Exp(-t * 24f) * 0.62f;
                float tick = (float)Math.Sin(tickPhase) * Mathf.Clamp01(t / 0.001f) * Mathf.Exp(-t * 140f) * 0.14f;

                rng = rng * 1664525u + 1013904223u;
                float white = ((rng >> 8) * (1f / 8388608f)) - 1f;
                lp += 0.12f * (white - lp);
                float air = lp * attack * Mathf.Exp(-t * 32f) * 0.08f;

                data[i] = (float)Math.Tanh((thump + tick + air) * 1.1f) * 0.82f;
            }

            AudioClip clip = AudioClip.Create(clipName, sampleCount, 1, SampleRate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(data, 0);
            return clip;
        }

        private static void DestroyClip(ref AudioClip clip)
        {
            if (clip != null)
            {
                UnityEngine.Object.Destroy(clip);
                clip = null;
            }
        }
    }
}
