using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Core.Ui
{
    // The deploy page's sound: hovering a faction's poster fades in its anthem and its propaganda bed (BDF: a muffled
    // televised address, convoy, applause, cash, a jet pass; PALA: a muffled rally speech, the march, drones, the crowd, oil).
    // Both anthems share tempo, key and loop length and run in lockstep from one DSP tick, silent until heard, so moving
    // between the posters is a crossfade on the beat. A bed starts over once it has been quiet for a while.
    internal sealed class PosterSound : MonoBehaviour
    {
        private const string Prefix = "BoscaliSummer.PosterAudio.";
        private const float ThemeGain = .12f, BedGain = .4f, FadeIn = .8f, FadeOut = 1.2f, Rewind = 4f;   // under the game, about -8 dB
        private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        private static readonly HashSet<string> loading = new HashSet<string>(StringComparer.Ordinal);

        public PosterDirector Director;
        private readonly AudioSource[] themes = new AudioSource[2], beds = new AudioSource[2];
        private readonly float[] quietSince = new float[2];
        private bool started;

        internal static string Playing;   // for the sim probe: the clip names audible this frame, or ""

        internal static void ReleaseClips()
        {
            loading.Clear();
            Playing = "";
            foreach (AudioClip clip in clips.Values)
                if (clip != null) UnityEngine.Object.Destroy(clip);
            clips.Clear();
        }

        private void OnDisable()
        {
            loading.Clear();
            Playing = "";
            for (int i = 0; i < 2; i++)
            {
                if (themes[i] != null) themes[i].Stop();
                if (beds[i] != null) beds[i].Stop();
                quietSince[i] = -100f;
            }
            started = false;
        }

        private void Update()
        {
            if (Director == null || Director.Left == null || Director.Right == null) return;
            float now = Time.unscaledTime, dt = Time.unscaledDeltaTime, hovered = Director.Hovered;
            float level = Mathf.Clamp01(AvUiSound.Volume / .7f);
            string leftKey = Key(Director.Left.Scene), rightKey = Key(Director.Right.Scene);
            StartAnthems(leftKey, rightKey);
            bool leftUp = false, rightUp = false;
            for (int i = 0; i < 2; i++)
            {
                string key = i == 0 ? leftKey : rightKey;
                bool on = key != null && level > 0f && (i == 0 ? hovered < 0f : hovered > 0f);
                if (on && now - quietSince[i] > Rewind && beds[i] != null) beds[i].time = 0f;
                bool themeUp = Fade(themes[i], on, ThemeGain * level, dt) > .001f;
                bool bedUp = Drive(ref beds[i], key == null ? null : key + "-bed", on, BedGain * level, false, dt);
                if (themeUp || bedUp)
                {
                    quietSince[i] = now;
                    if (i == 0) leftUp = true;
                    else rightUp = true;
                }
            }
            Playing = leftUp && rightUp
                ? (leftKey == "bdf" && rightKey == "pala" ? "bdf pala " : leftKey == "pala" && rightKey == "bdf" ? "pala bdf " : leftKey + " " + rightKey + " ")
                : leftUp ? (leftKey == "bdf" ? "bdf " : leftKey == "pala" ? "pala " : leftKey + " ")
                : rightUp ? (rightKey == "bdf" ? "bdf " : rightKey == "pala" ? "pala " : rightKey + " ")
                : "";
        }

        // Starts both anthems together once both clips are loaded; they then never pause, so they stay on one grid.
        private void StartAnthems(string left, string right)
        {
            if (started || left == null || right == null) return;
            AudioClip a = Clip(left + "-theme"), b = Clip(right + "-theme");
            if (a == null || b == null) return;
            double at = AudioSettings.dspTime + .15;
            for (int i = 0; i < 2; i++)
            {
                if (themes[i] == null) themes[i] = Source(true);
                themes[i].clip = i == 0 ? a : b;
                themes[i].volume = 0f;
                themes[i].PlayScheduled(at);
            }
            started = true;
        }

        private static float Fade(AudioSource source, bool on, float gain, float dt)
        {
            if (source == null) return 0f;
            source.volume = Mathf.MoveTowards(source.volume, on ? gain : 0f, dt * Mathf.Max(gain, .01f) / (on ? FadeIn : FadeOut));
            return source.volume;
        }

        // Fades a bed toward its target and reports whether it is audible; pauses it once silent.
        private bool Drive(ref AudioSource source, string clipName, bool on, float gain, bool music, float dt)
        {
            if (clipName == null) return false;
            if (source == null || source.clip == null)
            {
                if (!on) return false;
                AudioClip clip = Clip(clipName);
                if (clip == null) return false;
                if (source == null) source = Source(music);
                source.clip = clip;
                source.volume = 0f;
            }
            if (Fade(source, on, gain, dt) > .001f)
            {
                if (!source.isPlaying) source.Play();
                return true;
            }
            if (source.isPlaying) source.Pause();
            return false;
        }

        private AudioSource Source(bool music)
        {
            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            source.priority = 30;
            BoscaliSummer.Core.Effects.Fx.AudioKit.Route(
                source,
                music ? BoscaliSummer.Core.Effects.Fx.AudioMixerKind.Music : BoscaliSummer.Core.Effects.Fx.AudioMixerKind.Interface);
            return source;
        }

        private static string Key(string faction) => faction switch
        {
            SideNames.Bdf => "bdf",
            SideNames.Pala => "pala",
            _ => null
        };

        private AudioClip Clip(string name)
        {
            if (clips.TryGetValue(name, out AudioClip clip) && clip != null) return clip;
            if (loading.Add(name)) StartCoroutine(Load(name));
            return null;
        }

        private static IEnumerator Load(string name)
        {
            string path = Unpack(name);
            if (path == null) yield break;
            using UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.MPEG);
            ((DownloadHandlerAudioClip)request.downloadHandler).compressed = true;
            yield return request.SendWebRequest();
            AudioClip clip = request.result == UnityWebRequest.Result.Success ? DownloadHandlerAudioClip.GetContent(request) : null;
            if (clip == null) { Debug.LogWarning("[MissionControl] " + name + ".mp3 could not be decoded: " + request.error); yield break; }
            clip.name = name;
            clips[name] = clip;
        }

        private static string Unpack(string name) =>
            BoscaliSummer.Core.Effects.Fx.AudioKit.UnpackCachedAsset(
                Prefix + name + ".mp3",
                Path.Combine("Poster", name + ".mp3"),
                4 * 1024 * 1024);
    }
}
