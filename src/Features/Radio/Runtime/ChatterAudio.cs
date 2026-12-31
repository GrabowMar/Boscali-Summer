using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Radio.Runtime;

// The military radio's bus, created on first use under one persistent root that Teardown destroys.
internal static class ChatterAudio
{
    private static GameObject root;
    private static RadioBus bus;
    private static bool busy;
    private static ChatterChannel keyed;
    private static AudioSource chime;
    private static float master = 1f;
    private static Func<ChatterChannel, float> channelVolume;
    private static Func<bool> effects;
    private static bool unavailable;

    internal static bool Sounding => root != null && bus != null && bus.Speaking;

    public static void Configure(Func<ChatterChannel, float> volume, Func<bool> effectsOn)
    {
        channelVolume = volume;
        effects = effectsOn;
    }

    public static void Reset()
    {
        unavailable = false;
        Stop();
    }

    public static void Teardown()
    {
        Reset();
        if (root != null) UnityEngine.Object.Destroy(root);
        root = null;
        chime = null;
        bus = null;
        channelVolume = null;
        effects = null;
    }

    private static void Apply() =>
        bus.Apply(master * Mathf.Clamp01(channelVolume?.Invoke(keyed) ?? 1f), effects == null || effects());

    // Follows the volume and the effects switch and runs the fades while the bus is keyed.
    public static void Tick(float masterVolume)
    {
        master = Mathf.Clamp01(masterVolume);
        if (!busy || root == null || bus == null) return;
        try
        {
            Apply();
            busy = bus.Tick(Time.unscaledDeltaTime);
        }
        catch (Exception ex) { unavailable = true; busy = false; ModLog.WarnOnce("ChatterAudio.Tick", ex); }
    }

    private static Transform Root()
    {
        if (root == null)
        {
            root = new GameObject("BoscaliMilitaryRadio") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(root);
            bus = null;
        }
        return root.transform;
    }

    public static float Transmit(ChatterChannel channel, AudioClip clip, float pan, bool cut, float lineSeconds, float strain)
    {
        if (unavailable || Application.isBatchMode || master <= 0f || SoundManager.i == null) return 0f;
        try
        {
            Transform parent = Root();
            bus ??= new RadioBus(parent);
            keyed = channel;
            Apply();
            busy = true;
            return bus.Transmit(channel, clip, pan, cut, lineSeconds, strain);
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
        busy = false;
        if (root != null) bus?.Stop();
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
                BoscaliSummer.Core.Ui.AvAudioSynth.Configure2D(chime, loop: false, priority: 128);
            }
            AudioKit.Route(chime, AudioMixerKind.Interface);
            chime.PlayOneShot(clip, master * 0.35f);
        }
        catch (Exception ex)
        {
            unavailable = true;
            ModLog.WarnOnce("ChatterAudio.Chime", ex);
        }
    }
}
