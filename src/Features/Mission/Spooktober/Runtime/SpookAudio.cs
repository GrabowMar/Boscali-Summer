using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
    internal static class SpookAudio
    {
        public const string Stamp = "spook-stamp", File = "spook-file", Whisper = "spook-whisper",
            Wake = "spook-wake", Ace = "spook-ace", Gate = "spook-gate";

        private static AudioSource source;

        public static int Played { get; private set; }

        public static void Menu(string name, RectTransform page, float volume = .8f)
        {
            if (DynamicMap.mapMaximized && page != null && page.gameObject.activeInHierarchy) Play(name, volume);
        }

        public static void Play(string name, float volume = .8f)
        {
            try
            {
                if (source == null)
                {
                    var go = new GameObject("BoscaliSummer.SpookAudio");
                    Object.DontDestroyOnLoad(go);
                    source = go.AddComponent<AudioSource>();
                    source.playOnAwake = false;
                    source.spatialBlend = 0f;
                }
                AudioMixerGroup group = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
                if (group == null) return;
                if (source.outputAudioMixerGroup != group) source.outputAudioMixerGroup = group;
                AudioClip clip = SfxClips.Get(name);
                if (clip == null || !FxVoiceBus.TryOneShot(clip.length)) return;
                source.PlayOneShot(clip, volume);
                Played++;
            }
            catch (System.Exception e) { Plugin.Logger.LogWarning("[Spooktober] sound " + name + ": " + e.Message); }
        }
    }
}
