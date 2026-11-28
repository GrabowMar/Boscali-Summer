using System;
using UnityEngine;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Chatter.Runtime
{
    internal static class ChatterAudio
    {
        private const float MinimumGap = 0.35f;
        private static readonly string[] Keys = { "radio-keyup-0", "radio-keyup-1", "radio-keyup-2", "radio-keyup-3" };
        private static readonly string[] Tails = { "radio-tail-0", "radio-tail-1", "radio-tail-2", "radio-tail-3" };
        private static int keyTurn, tailTurn;
        private static AudioSource keySource, tailSource;
        private static float volume = 1f;
        private static float lastClick = float.NegativeInfinity;
        private static bool unavailable;
        internal static bool Sounding => keySource != null && keySource.isPlaying || tailSource != null && tailSource.isPlaying;

        public static void Reset()
        {
            unavailable = false;
            lastClick = float.NegativeInfinity;
            keyTurn = tailTurn = 0;
            if (tailSource != null) tailSource.Stop();
            if (keySource != null) keySource.Stop();
        }

        public static void Volume(float value)
        {
            volume = Mathf.Clamp01(value);
            if (keySource != null) keySource.volume = volume * 0.35f;
            if (tailSource != null) tailSource.volume = volume * 0.3f;
        }

        private static void Prepare(SoundManager sound)
        {
            if (tailSource == null)
            {
                var go = new GameObject("BoscaliMilitaryRadioFx") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(go);
                keySource = go.AddComponent<AudioSource>();
                tailSource = go.AddComponent<AudioSource>();
                keySource.spatialBlend = tailSource.spatialBlend = 0f;
                keySource.playOnAwake = tailSource.playOnAwake = false;
                Volume(volume);
            }
            keySource.outputAudioMixerGroup = tailSource.outputAudioMixerGroup = sound.InterfaceMixer;
        }

        public static void Transmit(float seconds)
        {
            if (unavailable || Application.isBatchMode || !ChatterHost.Receiving || volume <= 0f) return;
            try
            {
                SoundManager sound = SoundManager.i;
                if (sound == null) return;
                Prepare(sound);
                AudioClip key = SfxClips.Get(Keys[keyTurn++ % Keys.Length]);
                if (key == null && GameAssets.i != null) key = GameAssets.i.radioStatic;
                if (key != null && Time.unscaledTime - lastClick >= MinimumGap)
                {
                    keySource.PlayOneShot(key);
                    lastClick = Time.unscaledTime;
                }
                AudioClip tail = SfxClips.Get(Tails[tailTurn++ % Tails.Length]);
                if (tail == null) return;
                tailSource.Stop();
                tailSource.clip = tail;
                tailSource.PlayDelayed(Mathf.Clamp(seconds, 0.3f, 30f));
            }
            catch (Exception)
            {
                unavailable = true;
            }
        }

        public static void Chime()
        {
            if (unavailable || Application.isBatchMode || !ChatterHost.Receiving || volume <= 0f) return;
            try
            {
                if (SoundManager.i == null) return;
                AudioClip chime = SfxClips.Get("ui-confirm");
                if (chime == null) return;
                Prepare(SoundManager.i);
                keySource.PlayOneShot(chime);
            }
            catch (Exception)
            {
                unavailable = true;
            }
        }
    }
}
