using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Radio.Runtime;

// The radio buses, one per channel, created on first use under one persistent root that Teardown destroys.
internal static class ChatterAudio
{
    internal const string HissId = "radio-hiss";
    private const int Channels = 8;
    private static readonly ChatterAudioBus[] buses = new ChatterAudioBus[Channels];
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
            ChatterAudioBus bus = buses[i];
            if (bus == null) continue;
            try
            {
                bus.Apply(VolumeOf(i), fx);
                if (busy[i]) busy[i] = bus.Tick(Time.unscaledDeltaTime);
            }
            catch (Exception ex) { unavailable = true; ModLog.WarnOnce("ChatterAudio.Tick", ex); }
        }
    }

    private static ChatterAudioBus Bus(ChatterChannel channel)
    {
        int i = (int)channel;
        if (i >= Channels || SoundManager.i == null) return null;
        if (buses[i] == null)
        {
            buses[i] = new ChatterAudioBus(channel, Root(), SoundManager.i.InterfaceMixer);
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
            ChatterAudioBus bus = Bus(channel);
            if (bus == null) return 0f;
            busy[(int)channel] = true;
            return bus.Transmit(clips, pan, cut, lineSeconds);
        }
        catch (Exception ex)
        {
            unavailable = true;
            ModLog.WarnOnce("ChatterAudio.Transmit", ex);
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
        if (unavailable || Application.isBatchMode || !ChatterService.Receiving || master <= 0f) return;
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
        catch (Exception ex)
        {
            unavailable = true;
            ModLog.WarnOnce("ChatterAudio.Chime", ex);
        }
    }
}

// One radio channel: two filtered voice sources played ping-pong for gapless segments, a key-up/squelch source and a
// hiss/bed loop that only runs while the channel is keyed. Lives under ChatterAudio's root; never written per frame at rest.
internal sealed class ChatterAudioBus
{
    private const float KeyScale = 0.35f, Fade = 0.08f, Lead = 0.1f, MinTail = 0.3f;
    private static readonly string[] OldKeys = { "radio-keyup-0", "radio-keyup-1", "radio-keyup-2", "radio-keyup-3" };
    private static readonly string[] OldTails = { "radio-tail-0", "radio-tail-1", "radio-tail-2", "radio-tail-3" };

    private readonly ChatterBusProfile profile;
    private readonly AudioSource[] voices = new AudioSource[2];
    private readonly Behaviour[] filters = new Behaviour[6];
    private readonly AudioSource key, bed;
    private readonly string[] keys, tails;
    private readonly AudioClip loop;
    private readonly Queue<AudioClip> queue = new Queue<AudioClip>();
    private readonly double[] busyUntil = new double[2];
    private int turn, keyTurn, tailTurn;
    private double nextStart, keyedUntil;
    private float volume = -1f;
    private bool effects = true;

    public ChatterAudioBus(ChatterChannel channel, Transform root, AudioMixerGroup mixer)
    {
        profile = ChatterBusProfile.For(channel);
        for (int i = 0; i < voices.Length; i++)
        {
            var go = new GameObject("Voice" + i) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(root, false);
            voices[i] = Source(go, mixer, 16);
            var high = go.AddComponent<AudioHighPassFilter>();
            high.cutoffFrequency = profile.HighPassHz;
            var low = go.AddComponent<AudioLowPassFilter>();
            low.cutoffFrequency = profile.LowPassHz;
            var dist = go.AddComponent<AudioDistortionFilter>();
            dist.distortionLevel = profile.Distortion;
            filters[i * 3] = high; filters[i * 3 + 1] = low; filters[i * 3 + 2] = dist;
        }
        var fx = new GameObject("Fx " + channel) { hideFlags = HideFlags.HideAndDontSave };
        fx.transform.SetParent(root, false);
        key = Source(fx, mixer, 32);
        bed = Source(fx, mixer, 64);
        bed.loop = true;
        keys = Family(profile.KeyId, OldKeys);
        tails = Family(profile.TailId, OldTails);
        if (!string.IsNullOrEmpty(profile.BedId)) loop = SfxClips.Get(profile.BedId);
        if (loop == null) loop = SfxClips.Get(ChatterAudio.HissId);
        if (loop != null) bed.clip = loop;
    }

    private static AudioSource Source(GameObject go, AudioMixerGroup mixer, int priority)
    {
        var source = go.AddComponent<AudioSource>();
        source.spatialBlend = 0f;
        source.playOnAwake = false;
        source.priority = priority;
        source.outputAudioMixerGroup = mixer;
        return source;
    }

    // Family clips "<prefix>-0", "<prefix>-1"; the original radio-keyup/tail set when the family was never shipped.
    private static string[] Family(string prefix, string[] old)
    {
        if (string.IsNullOrEmpty(prefix) || SfxClips.Get(prefix + "-0") == null) return old;
        return SfxClips.Get(prefix + "-1") != null ? new[] { prefix + "-0", prefix + "-1" } : new[] { prefix + "-0" };
    }

    public bool Speaking => voices[0].isPlaying || voices[1].isPlaying || queue.Count > 0;
    public bool Keyed => AudioSettings.dspTime < keyedUntil;

    public void Apply(float value, bool effectsOn)
    {
        if (effectsOn != effects)
        {
            effects = effectsOn;
            foreach (Behaviour filter in filters) filter.enabled = effectsOn;
            if (!effectsOn) bed.Stop();
        }
        if (Mathf.Abs(value - volume) < 0.001f) return;
        volume = value;
        voices[0].volume = voices[1].volume = value;
        key.volume = value * KeyScale;
        if (bed.isPlaying) bed.volume = value * profile.HissLevel;
    }

    // Plays the clips back to back after the key-up; returns the airtime in seconds (0 when nothing was voiced).
    public float Transmit(List<AudioClip> clips, float pan, bool cut, float silentSeconds)
    {
        if (cut || Speaking) Stop();
        double now = AudioSettings.dspTime;
        AudioClip up = SfxClips.Get(keys[keyTurn++ % keys.Length]);
        GameAssets assets = GameAccess.GameAssetsOrNull;
        if (up == null && assets != null) up = assets.radioStatic;
        if (up != null) key.PlayOneShot(up);

        float seconds = 0f;
        foreach (AudioClip clip in clips)
        {
            if (clip == null) continue;
            seconds += clip.length;
            queue.Enqueue(clip);
        }
        voices[0].panStereo = voices[1].panStereo = pan;
        nextStart = now + Lead;
        Feed(now);

        double end = now + Lead + (seconds > 0f ? seconds : Mathf.Max(MinTail, silentSeconds));
        AudioClip tail = SfxClips.Get(tails[tailTurn++ % tails.Length]);
        if (tail != null)
        {
            key.clip = tail;
            key.PlayScheduled(end);
        }
        keyedUntil = end + (tail != null ? tail.length : 0f);
        Key();
        return seconds > 0f ? seconds + Lead : 0f;
    }

    private void Key()
    {
        if (!effects || loop == null || profile.HissLevel <= 0f || bed.isPlaying) return;
        bed.volume = 0f;
        bed.Play();
    }

    // Runs every frame only while the bus is busy (ChatterAudio skips idle buses).
    public bool Tick(float dt)
    {
        Feed(AudioSettings.dspTime);
        if (bed.isPlaying)
        {
            float level = volume * profile.HissLevel, target = Keyed ? level : 0f;
            bed.volume = Mathf.MoveTowards(bed.volume, target, Mathf.Max(0.0001f, level) * dt / Fade);
            if (target <= 0f && bed.volume <= 0f) bed.Stop();
        }
        return queue.Count > 0 || bed.isPlaying || Keyed;
    }

    // Ping-pong: a source takes the next segment once its own scheduled clip has ended.
    private void Feed(double now)
    {
        while (queue.Count > 0)
        {
            int i = turn & 1;
            if (busyUntil[i] > now) return;
            AudioClip clip = queue.Dequeue();
            // The voice pack can be unloaded while a segment is waiting for its turn.
            if (clip == null) continue;
            if (nextStart < now + 0.02) nextStart = now + 0.02;
            voices[i].clip = clip;
            voices[i].PlayScheduled(nextStart);
            nextStart += clip.length;
            busyUntil[i] = nextStart;
            turn++;
        }
    }

    public void Stop()
    {
        queue.Clear();
        voices[0].Stop(); voices[1].Stop();
        busyUntil[0] = busyUntil[1] = 0;
        key.Stop();
        bed.Stop();
        keyedUntil = 0;
    }
}
