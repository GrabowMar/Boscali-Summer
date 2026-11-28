using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Fx
{
    internal static class VisorSound
    {
        private const int Pool = 6;
        private static readonly VisorSoundGate gate = new VisorSoundGate();
        private static readonly AudioClip[][] clips = new AudioClip[Enum.GetValues(typeof(VisorClip)).Length][];
        private static readonly int[] lastVariant = new int[clips.Length];
        private static readonly List<Func<bool>> voiceProbes = new List<Func<bool>>();
        private static AudioSource[] sources;
        private static int next;
        private static uint serial = 12345u;

        public static float Level { get; set; } = 0.6f;

        public static bool Banner { get; set; }

        public static bool Enabled => Level > 0.001f && AvUiSound.Volume > 0.001f;

        public static void AddVoiceProbe(Func<bool> probe) { if (probe != null && !voiceProbes.Contains(probe)) voiceProbes.Add(probe); }
        public static void RemoveVoiceProbe(Func<bool> probe) => voiceProbes.Remove(probe);

        public static bool Busy()
        {
            if (Banner) return true;
            for (int i = 0; i < voiceProbes.Count; i++)
            {
                try { if (voiceProbes[i]()) return true; }
                catch (Exception) {  }
            }
            return false;
        }

        public static void Play(VisorClip clip)
        {
            if (!Enabled) return;
            float now = Time.unscaledTime;
            bool busy = Busy();
            if (!gate.TryPass(clip, now, busy, out float duck))
            {
#if !PUBLIC_RELEASE
                Log(now, clip, -1, 0f, busy ? (Banner ? "skip (limit or duck: banner)" : "skip (limit or duck: voice)") : "skip (limit)");
#endif
                return;
            }
            serial = serial * 1664525u + 1013904223u;
            int count = VisorSoundRules.Variants(clip);
            int v = VisorSoundRules.NextVariant(lastVariant[(int)clip] - 1, count, serial);
            lastVariant[(int)clip] = v + 1;
            float gain = Mathf.Clamp01(Level) * Mathf.Clamp01(AvUiSound.Volume / 0.7f) * duck;
#if !PUBLIC_RELEASE
            Log(now, clip, v, gain, duck < 1f ? (Banner ? "play (ducked: banner)" : "play (ducked: voice)") : "play");
#endif
            try { Emit(clip, v, gain, VisorSoundRules.Pitch(serial >> 3)); }
            catch (Exception) {  }
        }

        public static void PlayMenu(AvUiCue cue)
        {
            if (cue == AvUiCue.Hover) return;
            if (!Enabled) { AvUiSound.Play(cue); return; }
            switch (cue)
            {
                case AvUiCue.Engage: case AvUiCue.Open: Play(VisorClip.MenuOpen); break;
                case AvUiCue.Navigate: Play(VisorClip.MenuMove); break;
                case AvUiCue.Confirm: Play(VisorClip.MenuSelect); break;
                case AvUiCue.Release: Play(VisorClip.MenuBack); break;
                case AvUiCue.Caution: Play(VisorClip.MenuDeny); break;
                default: AvUiSound.Play(cue); break;
            }
        }

        private static void Emit(VisorClip clip, int variant, float gain, float pitch)
        {
            if (Application.isBatchMode) return;
            AudioClip c = Clip(clip, variant);
            if (c == null || !Ensure()) return;
            AudioSource s = null;
            for (int i = 0; i < Pool && s == null; i++) { AudioSource q = sources[(next + i) % Pool]; if (!q.isPlaying) s = q; }
            if (s == null) s = sources[next];
            next = (next + 1) % Pool;
            if (s.outputAudioMixerGroup == null && SoundManager.i != null) s.outputAudioMixerGroup = SoundManager.i.InterfaceMixer;
            s.Stop();
            s.pitch = pitch;
            s.volume = gain;
            s.clip = c;
            s.Play();
        }

        private static AudioClip Clip(VisorClip clip, int variant)
        {
            AudioClip[] set = clips[(int)clip];
            if (set == null)
            {
                int n = VisorSoundRules.Variants(clip);
                set = new AudioClip[n];
                clips[(int)clip] = set;
            }
            if (set[variant] == null) set[variant] = SfxClips.Get(VisorSoundRules.Name(clip) + "-" + variant);
            return set[variant];
        }

        private static bool Ensure()
        {
            if (sources != null && sources[0] != null) return true;
            var go = new GameObject("BoscaliVisorSound") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            sources = new AudioSource[Pool];
            for (int i = 0; i < Pool; i++)
            {
                AudioSource s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.loop = false;
                s.spatialBlend = 0f;
                s.bypassEffects = true;
                s.priority = 40;
                sources[i] = s;
            }
            return true;
        }

        public static void Reset()
        {
            gate.Reset();
            Banner = false;
            if (sources != null) foreach (AudioSource source in sources) if (source != null) source.Stop();
        }

        internal static void Shutdown()
        {
            Reset();
            if (sources != null && sources[0] != null) UnityEngine.Object.Destroy(sources[0].gameObject);
            sources = null;
            for (int i = 0; i < clips.Length; i++) { clips[i] = null; lastVariant[i] = 0; }
            voiceProbes.Clear();
        }

#if !PUBLIC_RELEASE

        internal static readonly List<string> Journal = new List<string>();

        private static void Log(float now, VisorClip clip, int variant, float gain, string what)
        {
            string line = "[VisorSound] t=" + now.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " " + VisorSoundRules.Name(clip) +
                (variant >= 0 ? "-" + variant : "") + " g=" + gain.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " " + what;
            if (Journal.Count < 400) Journal.Add(line);
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"))) Plugin.Logger?.LogInfo(line);
        }
#endif
    }
}
