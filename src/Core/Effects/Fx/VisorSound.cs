using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.Fx;

internal enum VisorClip : byte
{
    PowerUp, Resync, Tick, Ok, Fault, Align, Online, Glitch, Emp, Warn, Wipe, Caret,
    MenuOpen, MenuMove, MenuSelect, MenuBack, MenuDeny, Yes, No,
}

internal enum VisorSoundClass : byte { Chatter, Cue, Accent }

internal static class VisorSoundRules
{
    public const float PitchSpread = 0.02f, DuckedCueGain = 0.5f;
    public const float ChatterGap = 1f / 8f;
    public const float GlitchGap = 0.15f;

    private static readonly string[] Names =
    {
        "visor-powerup", "visor-resync", "visor-tick", "visor-ok", "visor-fault", "visor-align", "visor-online", "visor-glitch", "visor-emp", "visor-warn", "visor-wipe", "visor-caret",
        "visor-menu-open", "visor-menu-move", "visor-menu-select", "visor-menu-back", "visor-menu-deny", "visor-yes", "visor-no",
    };
    private static readonly byte[] Counts = { 2, 1, 3, 1, 1, 1, 1, 3, 1, 1, 2, 2, 1, 3, 1, 1, 1, 1, 1 };

    public static string Name(VisorClip c) => Names[(int)c];
    public static int Variants(VisorClip c) => Counts[(int)c];

    public static VisorSoundClass ClassOf(VisorClip c)
    {
        switch (c)
        {
            case VisorClip.Tick: case VisorClip.Wipe: case VisorClip.Caret: case VisorClip.MenuMove: return VisorSoundClass.Chatter;
            case VisorClip.Warn: return VisorSoundClass.Accent;
            default: return VisorSoundClass.Cue;
        }
    }

    public static float MinGap(VisorClip c) =>
        c == VisorClip.Glitch ? GlitchGap : c == VisorClip.Ok ? 0.12f : c == VisorClip.Emp ? 0.28f : c == VisorClip.Warn ? 0.45f : ClassOf(c) == VisorSoundClass.Chatter ? ChatterGap : 0.05f;

    public static int NextVariant(int last, int count, uint seed)
    {
        if (count <= 1) return 0;
        int step = 1 + (int)(Deterministic.Avalanche(seed) % (uint)(count - 1));
        return ((last < 0 ? -1 : last) + step + count) % count;
    }

    public static float Pitch(uint seed) => 1f + ((Deterministic.Avalanche(seed + 0x9e3779b9u) & 0xFFFF) / 32767.5f - 1f) * PitchSpread;
}

internal sealed class VisorSoundGate
{
    private readonly float[] last = new float[Enum.GetValues(typeof(VisorClip)).Length];
    private float lastChatter = float.NegativeInfinity;

    public VisorSoundGate() { Reset(); }

    public void Reset()
    {
        for (int i = 0; i < last.Length; i++) last[i] = float.NegativeInfinity;
        lastChatter = float.NegativeInfinity;
    }

    public bool TryPass(VisorClip clip, float now, bool busy, out float gain)
    {
        gain = 1f;
        VisorSoundClass c = VisorSoundRules.ClassOf(clip);
        if (now - last[(int)clip] < VisorSoundRules.MinGap(clip)) return false;
        if (c == VisorSoundClass.Chatter)
        {
            if (busy || now - lastChatter < VisorSoundRules.ChatterGap) return false;
            lastChatter = now;
        }
        else if (c == VisorSoundClass.Cue && busy) gain = VisorSoundRules.DuckedCueGain;
        last[(int)clip] = now;
        return true;
    }
}

/// <summary>
/// Plays the helmet visor and radial menu sounds (power-up, ticks, glitch, menu clicks), quieter or skipped while a voice
/// warning or radio chatter is speaking.
/// </summary>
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
            catch (Exception ex) { ModLog.WarnOnce("VisorSound.VoiceProbe", ex); }
        }
        return false;
    }

    public static void Play(VisorClip clip)
    {
        if (!Enabled) return;
        float now = Time.unscaledTime;
        bool busy = Busy();
        if (!gate.TryPass(clip, now, busy, out float duck)) return;
        serial = serial * 1664525u + 1013904223u;
        int count = VisorSoundRules.Variants(clip);
        int v = VisorSoundRules.NextVariant(lastVariant[(int)clip] - 1, count, serial);
        lastVariant[(int)clip] = v + 1;
        float gain = Mathf.Clamp01(Level) * Mathf.Clamp01(AvUiSound.Volume / 0.7f) * duck;
        try { Emit(clip, v, gain, VisorSoundRules.Pitch(serial >> 3)); }
        catch (Exception ex) { ModLog.WarnOnce("VisorSound.Emit", ex); }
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
}
