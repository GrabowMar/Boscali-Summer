using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Visuals;

/// <summary>
/// Plays the looping distant gunfire of street fighting around garrisoned airbases, one 3D sound for each of the nearest
/// battles, louder as the fighting heats up and silent when the camera is far.
/// </summary>
internal sealed class FirefightAudio
{
    public const int MaxSlots = 2;
    private const int SampleRate = 22050;
    private const float ClipSeconds = 8f;
    private const float MaxDistance = 5000f;

    private readonly AudioSource[] sources = new AudioSource[MaxSlots];
    private readonly GameObject[] roots = new GameObject[MaxSlots];
    private readonly bool[] loopActive = new bool[MaxSlots];
    private AudioClip clip;

    public void Sync(
        bool enabled,
        Vector3 camGlobal,
        Vector3 originShift,
        Vector3 zone0Pos, float zone0Heat, BattleStage zone0Stage, bool hasZone0,
        Vector3 zone1Pos, float zone1Heat, BattleStage zone1Stage, bool hasZone1)
    {
        if (!enabled || Datum.origin == null)
        {
            StopAll();
            return;
        }

        UpdateSlot(0, hasZone0, zone0Pos, zone0Heat, zone0Stage, camGlobal, originShift);
        UpdateSlot(1, hasZone1, zone1Pos, zone1Heat, zone1Stage, camGlobal, originShift);
    }

    public void StopAll()
    {
        for (int i = 0; i < MaxSlots; i++)
            StopSlot(i);
    }

    public void Release()
    {
        StopAll();
        for (int i = 0; i < MaxSlots; i++)
        {
            if (roots[i] != null) Object.Destroy(roots[i]);
            roots[i] = null;
            sources[i] = null;
        }
        if (clip != null)
        {
            Object.Destroy(clip);
            clip = null;
        }
    }

    private void UpdateSlot(
        int slot, bool hasZone, Vector3 zoneGlobal, float heat, BattleStage stage,
        Vector3 camGlobal, Vector3 originShift)
    {
        if (!hasZone || stage < BattleStage.Alert ||
            Scalar.Distance2DSquared(zoneGlobal.x, zoneGlobal.z, camGlobal.x, camGlobal.z) > MaxDistance * MaxDistance)
        {
            StopSlot(slot);
            return;
        }

        EnsureSlot(slot);
        AudioSource src = sources[slot];
        if (src == null || clip == null || !AudioKit.Route(src, AudioMixerKind.Effects))
        {
            StopSlot(slot);
            return;
        }

        roots[slot].transform.position = zoneGlobal + originShift;
        float vol = 0.35f * Mathf.Clamp01(heat) * (stage >= BattleStage.Firefight ? 1f : 0.4f);

        string voiceId = "urban.firefight." + slot;
        if (!loopActive[slot])
        {
            if (!FxVoiceBus.TryStartLoop(voiceId))
                return;
            loopActive[slot] = true;
        }

        src.volume = vol;
        if (!src.isPlaying) src.Play();
    }

    private void StopSlot(int slot)
    {
        if (sources[slot] != null && sources[slot].isPlaying)
            sources[slot].Stop();
        if (loopActive[slot])
        {
            FxVoiceBus.EndLoop("urban.firefight." + slot);
            loopActive[slot] = false;
        }
    }

    private void EnsureSlot(int slot)
    {
        if (clip == null)
        {
            float[] samples = FirefightAudioSynth.Generate(SampleRate, ClipSeconds, 0x55A10F3Bu);
            clip = AudioKit.CreateMonoClip("BoscaliSummer.FirefightLoop", samples, SampleRate, hideAndDontSave: false);
        }

        if (roots[slot] == null)
        {
            var go = new GameObject("BoscaliSummer.FirefightAudio." + slot);
            go.transform.SetParent(Datum.origin, false);
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            AvAudioSynth.Configure3D(src, minDistance: 250f, maxDistance: 6000f, loop: true);
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            AudioKit.Route(src, AudioMixerKind.Effects);
            roots[slot] = go;
            sources[slot] = src;
        }
        else if (roots[slot].transform.parent != Datum.origin)
        {
            roots[slot].transform.SetParent(Datum.origin, true);
        }
    }
}
