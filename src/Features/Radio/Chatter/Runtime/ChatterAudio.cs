using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Chatter;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Chatter.Runtime
{
    // The radio buses, one per channel, created on first use under one persistent root that Teardown destroys.
    internal static class ChatterAudio
    {
        internal const string HissId = "radio-hiss";
        private const int Channels = 8;
        private static readonly ChatterBus[] buses = new ChatterBus[Channels];
        private static readonly bool[] busy = new bool[Channels];
        private static GameObject root;
        private static AudioSource chime;
        private static float master = 1f;
        private static Func<ChatterChannel, float> channelVolume;
        private static Func<bool> effects;
        private static bool unavailable;

        internal static bool Sounding
        {
            get
            {
                if (root == null) return false;
                for (int i = 0; i < Channels; i++) if (buses[i] != null && buses[i].Speaking) return true;
                return false;
            }
        }

        public static void Configure(Func<ChatterChannel, float> volume, Func<bool> effectsOn)
        {
            channelVolume = volume;
            effects = effectsOn;
        }

        public static void Reset()
        {
            unavailable = false;
            Array.Clear(busy, 0, Channels);
            Stop();
        }

        public static void Teardown()
        {
            Reset();
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
            chime = null;
            Array.Clear(buses, 0, Channels);
            channelVolume = null;
            effects = null;
        }

        private static float VolumeOf(int channel) => master * Mathf.Clamp01(channelVolume?.Invoke((ChatterChannel)channel) ?? 1f);
        private static bool Effects => effects == null || effects();

        // Pushes volume and the effects switch to live buses (they write only on change) and runs fades of keyed buses.
        public static void Tick(float masterVolume)
        {
            master = Mathf.Clamp01(masterVolume);
            if (root == null) return;
            bool fx = Effects;
            for (int i = 0; i < Channels; i++)
            {
                ChatterBus bus = buses[i];
                if (bus == null) continue;
                try
                {
                    bus.Apply(VolumeOf(i), fx);
                    if (busy[i]) busy[i] = bus.Tick(Time.unscaledDeltaTime);
                }
                catch (Exception) { unavailable = true; }
            }
        }

        private static ChatterBus Bus(ChatterChannel channel)
        {
            int i = (int)channel;
            if (i >= Channels || SoundManager.i == null) return null;
            if (buses[i] == null)
            {
                buses[i] = new ChatterBus(channel, Root(), SoundManager.i.InterfaceMixer);
                buses[i].Apply(VolumeOf(i), Effects);
            }
            return buses[i];
        }

        private static Transform Root()
        {
            if (root == null)
            {
                root = new GameObject("BoscaliMilitaryRadio") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(root);
            }
            return root.transform;
        }

        // Keys the channel and plays the clips in order; with no clips the line airs subtitle-only but still clicks.
        public static float Transmit(ChatterChannel channel, List<AudioClip> clips, float pan, bool cut, float lineSeconds)
        {
            if (unavailable || Application.isBatchMode || master <= 0f) return 0f;
            try
            {
                for (int i = 0; i < Channels; i++) if (i != (int)channel && buses[i] != null && buses[i].Speaking) buses[i].Stop();
                ChatterBus bus = Bus(channel);
                if (bus == null) return 0f;
                busy[(int)channel] = true;
                return bus.Transmit(clips, pan, cut, lineSeconds);
            }
            catch (Exception)
            {
                unavailable = true;
                return 0f;
            }
        }

        public static void Stop()
        {
            if (root == null) return;
            for (int i = 0; i < Channels; i++) buses[i]?.Stop();
        }

        public static void Chime()
        {
            if (unavailable || Application.isBatchMode || !ChatterHost.Receiving || master <= 0f) return;
            try
            {
                if (SoundManager.i == null) return;
                AudioClip clip = SfxClips.Get("ui-confirm");
                if (clip == null) return;
                if (chime == null)
                {
                    chime = Root().gameObject.AddComponent<AudioSource>();
                    chime.spatialBlend = 0f;
                    chime.playOnAwake = false;
                    chime.outputAudioMixerGroup = SoundManager.i.InterfaceMixer;
                }
                chime.PlayOneShot(clip, master * 0.35f);
            }
            catch (Exception)
            {
                unavailable = true;
            }
        }
    }
}
