using System;
using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

internal static class EnvironmentAudioMath
{
    internal static (float gain, float cutoff) Rain(float rain, bool cockpit, float speedMps,
        float heightAboveGroundM, float exposure, float time, float cloudMoisture = 0f)
    {
        WeatherAmbienceMix mix = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
        {
            Rain01 = rain,
            CloudMoisture01 = cloudMoisture,
            Cockpit = cockpit,
            AirspeedMps = speedMps,
            HeightAboveGroundM = heightAboveGroundM,
            Exposure01 = exposure,
            TimeSeconds = time,
        });
        return cockpit ? (mix.PatterGain, mix.PatterCutoffHz) : (mix.RushGain, mix.RushCutoffHz);
    }

    internal static float ThunderCutoff(float distanceM, bool cockpit) =>
        WeatherAudioModel.EvaluateThunder(distanceM, cockpit, 0u).BodyCutoffHz;
}

/// <summary>
/// Plays the looping weather sounds for the local player: rain rush, drops on the canopy, wind and ocean surf, faded and
/// muffled by place, speed and shelter.
/// </summary>
internal sealed class RainSoundscape : MonoBehaviour
{
    private const string RainVoiceId = "weather-rain";
    private const string WindVoiceId = "weather-wind";
    private const string OceanVoiceId = "weather-ocean";
    private const float PlayRetryCooldownSeconds = 1f;
    // The recordings' peaks leave them quieter than the levels in WeatherAudioModel are set for.
    private const float WindLevel = 1.35f, OceanLevel = 1.2f, RushLevel = 1.2f;

    private AudioSource rush;
    private AudioSource patter;
    private AudioSource wind;
    private AudioSource ocean;

    private AudioLowPassFilter rushFilter;
    private AudioLowPassFilter patterFilter;
    private AudioLowPassFilter windFilter;
    private AudioLowPassFilter oceanFilter;

    private AudioClip rushClip;
    private AudioClip patterClip;
    private AudioClip windClip;
    private AudioClip oceanClip;
    private bool clipsLoaded;
    private bool rainSlotHeld;
    private bool windSlotHeld;
    private bool oceanSlotHeld;
    private float rushRetryAt;
    private float patterRetryAt;
    private float windRetryAt;
    private float oceanRetryAt;

    internal bool ClipsReady => rushClip != null && patterClip != null;
    internal bool IsPlaying =>
        (rush != null && rush.isPlaying) ||
        (patter != null && patter.isPlaying) ||
        (wind != null && wind.isPlaying) ||
        (ocean != null && ocean.isPlaying);
    internal bool EffectsRouted =>
        rush != null && patter != null && wind != null && ocean != null &&
        SoundManager.i != null && SoundManager.i.EffectsMixer != null &&
        rush.outputAudioMixerGroup == SoundManager.i.EffectsMixer &&
        patter.outputAudioMixerGroup == SoundManager.i.EffectsMixer &&
        wind.outputAudioMixerGroup == SoundManager.i.EffectsMixer &&
        ocean.outputAudioMixerGroup == SoundManager.i.EffectsMixer;

    internal float RushVolume => rush != null ? rush.volume : 0f;
    internal float PatterVolume => patter != null ? patter.volume : 0f;
    internal float WindVolume => wind != null ? wind.volume : 0f;
    internal float OceanVolume => ocean != null ? ocean.volume : 0f;

    internal void Initialize()
    {
        rush = gameObject.AddComponent<AudioSource>();
        Configure(rush);
        rushFilter = gameObject.AddComponent<AudioLowPassFilter>();
        rushFilter.cutoffFrequency = 7500f;

        patter = CreateChildVoice("CanopyPatter", 4200f, out patterFilter);
        wind = CreateChildVoice("EnvironmentWind", 2200f, out windFilter);
        ocean = CreateChildVoice("OceanSurf", 1800f, out oceanFilter);
    }

    internal void UpdateAudio(in WeatherAmbienceInput input, bool enabled)
    {
        if (rush == null || patter == null || wind == null || ocean == null) return;
        if (!ClipsReady && !LoadClips()) return;

        bool routed = AudioKit.Route(rush, AudioMixerKind.Effects);
        if (routed)
        {
            AudioKit.Route(patter, AudioMixerKind.Effects);
            AudioKit.Route(wind, AudioMixerKind.Effects);
            AudioKit.Route(ocean, AudioMixerKind.Effects);
        }
        if (!enabled || !routed)
        {
            Stop();
            return;
        }

        WeatherAmbienceMix mix = WeatherAudioModel.Evaluate(input);
        float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.05f);

        bool wantRainSlot = mix.RushGain > 0.004f || mix.PatterGain > 0.004f;
        if (!rainSlotHeld && wantRainSlot && FxVoiceBus.TryStartLoop(RainVoiceId))
            rainSlotHeld = true;

        if (rainSlotHeld)
        {
            StepVoice(rush, rushFilter, ref rushRetryAt, mix.RushGain * RushLevel, mix.RushCutoffHz, mix.RushPitch, 0f, dt, 0.55f);
            StepVoice(patter, patterFilter, ref patterRetryAt, mix.PatterGain, mix.PatterCutoffHz, mix.PatterPitch, 0f, dt, 0.65f);
            if (!wantRainSlot && !rush.isPlaying && !patter.isPlaying)
            {
                FxVoiceBus.EndLoop(RainVoiceId);
                rainSlotHeld = false;
            }
        }

        DriveBedVoice(wind, windFilter, ref windSlotHeld, ref windRetryAt, WindVoiceId,
            mix.WindGain * WindLevel, mix.WindCutoffHz, mix.WindPitch, mix.WindPan, dt, 0.45f);
        DriveBedVoice(ocean, oceanFilter, ref oceanSlotHeld, ref oceanRetryAt, OceanVoiceId,
            mix.OceanGain * OceanLevel, mix.OceanCutoffHz, mix.OceanPitch, 0f, dt, 0.35f);
    }

    private AudioSource CreateChildVoice(string childName, float initialCutoffHz, out AudioLowPassFilter filter)
    {
        var child = new GameObject(childName);
        child.transform.SetParent(transform, false);
        AudioSource src = child.AddComponent<AudioSource>();
        Configure(src);
        filter = child.AddComponent<AudioLowPassFilter>();
        filter.cutoffFrequency = initialCutoffHz;
        return src;
    }

    private static void DriveBedVoice(AudioSource src, AudioLowPassFilter filter, ref bool slotHeld, ref float retryAt, string voiceId,
        float targetGain, float targetCutoff, float targetPitch, float targetPan, float dt, float slewPerSec)
    {
        bool want = src.clip != null && targetGain > 0.004f;
        if (!slotHeld && want && FxVoiceBus.TryStartLoop(voiceId))
            slotHeld = true;
        if (!slotHeld) return;

        StepVoice(src, filter, ref retryAt, targetGain, targetCutoff, targetPitch, targetPan, dt, slewPerSec);
        if (!want && !src.isPlaying)
        {
            FxVoiceBus.EndLoop(voiceId);
            slotHeld = false;
            retryAt = 0f;
        }
    }

    private static void StepVoice(AudioSource src, AudioLowPassFilter filter, ref float retryAt,
        float targetGain, float targetCutoff, float targetPitch, float targetPan, float dt, float gainSlew)
    {
        filter.cutoffFrequency = Mathf.MoveTowards(filter.cutoffFrequency, targetCutoff, dt * 6000f);
        src.pitch = Mathf.MoveTowards(src.pitch, targetPitch, dt * 0.8f);
        src.panStereo = Mathf.MoveTowards(src.panStereo, targetPan, dt * 0.7f);

        if (targetGain > 0.004f && !src.isPlaying)
        {
            if (Time.unscaledTime >= retryAt)
            {
                src.Play();
                retryAt = src.isPlaying ? 0f : Time.unscaledTime + PlayRetryCooldownSeconds;
            }
        }
        else if (src.isPlaying && retryAt != 0f)
            retryAt = 0f;

        if (!src.isPlaying) return;
        float rate = targetGain < src.volume ? gainSlew * 1.35f : gainSlew;
        src.volume = Mathf.MoveTowards(src.volume, targetGain, dt * rate);
        if (targetGain <= 0.003f && src.volume <= 0.001f)
        {
            src.Stop();
            src.volume = 0f;
        }
    }

    private bool LoadClips()
    {
        if (!clipsLoaded)
        {
            clipsLoaded = true;
            rushClip = SfxClips.Get("weather-rain-exterior");
            patterClip = SfxClips.Get("weather-rain-canopy");
            windClip = SfxClips.Get("weather-wind");
            oceanClip = SfxClips.Get("weather-ocean");
        }
        if (rush != null && rush.clip == null) rush.clip = rushClip;
        if (patter != null && patter.clip == null) patter.clip = patterClip;
        if (wind != null && wind.clip == null) wind.clip = windClip;
        if (ocean != null && ocean.clip == null) ocean.clip = oceanClip;
        return ClipsReady;
    }

    private static void Configure(AudioSource source)
    {
        AvAudioSynth.Configure2D(source, loop: true, priority: 80);
        source.volume = 0f;
    }

    private void Stop()
    {
        StopSource(rush);
        StopSource(patter);
        StopSource(wind);
        StopSource(ocean);
        rushRetryAt = patterRetryAt = windRetryAt = oceanRetryAt = 0f;
        if (rainSlotHeld) { FxVoiceBus.EndLoop(RainVoiceId); rainSlotHeld = false; }
        if (windSlotHeld) { FxVoiceBus.EndLoop(WindVoiceId); windSlotHeld = false; }
        if (oceanSlotHeld) { FxVoiceBus.EndLoop(OceanVoiceId); oceanSlotHeld = false; }
    }

    private static void StopSource(AudioSource src)
    {
        if (src == null) return;
        if (src.isPlaying) src.Stop();
        src.volume = 0f;
    }

    internal void Release() => Stop();
    private void OnDestroy() => Stop();
}

/// <summary>Queues each lightning strike's thunder until its sound arrives, then plays the rumble, a sharp crack when close, and shakes the cockpit.</summary>
internal sealed class ThunderSoundscape
{
    private struct Arrival { internal float Due, Distance, Pan; internal uint Seed; }

    internal const float MaxDistance = 25000f;
    private const int Voices = 3;
    private const int CrackVoices = 2;
    private const int CrackSampleRate = 22050;

    private static AudioClip sharedCrackClip;

    private readonly Arrival[] queue = new Arrival[12];
    private readonly AudioSource[] sources = new AudioSource[Voices];
    private readonly AudioLowPassFilter[] filters = new AudioLowPassFilter[Voices];
    private readonly float[] distances = new float[Voices];
    private readonly uint[] seeds = new uint[Voices];
    private readonly AudioSource[] crackSources = new AudioSource[CrackVoices];
    private readonly AudioLowPassFilter[] crackFilters = new AudioLowPassFilter[CrackVoices];
    private readonly AudioClip[] clips = new AudioClip[2];
    private GameObject root;
    private int count;

    internal int Queued => count;
    internal int Playing
    {
        get
        {
            int playing = 0;
            for (int i = 0; i < sources.Length; i++)
                if (sources[i] != null && sources[i].isPlaying) playing++;
            for (int i = 0; i < crackSources.Length; i++)
                if (crackSources[i] != null && crackSources[i].isPlaying) playing++;
            return playing;
        }
    }

    internal void Enqueue(float due, float distance, uint seed, float pan)
    {
        if (distance < 0f || distance > MaxDistance || float.IsNaN(distance) || float.IsInfinity(distance) ||
            float.IsNaN(due) || float.IsInfinity(due) || count >= queue.Length) return;
        queue[count++] = new Arrival { Due = due, Distance = distance, Seed = seed, Pan = Mathf.Clamp(pan, -0.75f, 0.75f) };
    }

    internal void Tick(float missionTime, bool enabled, bool cockpit)
    {
        if (!enabled) { Clear(); return; }
        float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.05f);
        for (int i = 0; i < sources.Length; i++)
        {
            if (sources[i] == null || !sources[i].isPlaying) continue;
            ThunderStageProfile stage = WeatherAudioModel.EvaluateThunder(distances[i], cockpit, seeds[i]);
            sources[i].volume = Mathf.MoveTowards(sources[i].volume, stage.BodyGain, dt * 1.5f);
            filters[i].cutoffFrequency = Mathf.MoveTowards(filters[i].cutoffFrequency, stage.BodyCutoffHz, dt * 9000f);
        }

        for (int i = count - 1; i >= 0; i--)
        {
            Arrival arrival = queue[i];
            if (arrival.Due > missionTime) continue;
            queue[i] = queue[--count];
            if (missionTime - arrival.Due > 1f) continue;

            if (SoundManager.i == null || SoundManager.i.EffectsMixer == null) continue;

            EnsureSources();
            int free = -1;
            for (int v = 0; v < Voices && free < 0; v++)
                if (sources[v] != null && !sources[v].isPlaying) free = v;
            if (free < 0) continue;

            ThunderStageProfile stage = WeatherAudioModel.EvaluateThunder(arrival.Distance, cockpit, arrival.Seed);
            AudioSource source = sources[free];
            source.pitch = stage.BodyPitch;
            source.clip = clips[(int)(arrival.Seed & 1)];
            if (source.clip == null || !FxVoiceBus.TryOneShot(source.clip.length / source.pitch)) continue;

            AudioKit.Route(source, AudioMixerKind.Effects);
            distances[free] = arrival.Distance;
            seeds[free] = arrival.Seed;
            filters[free].cutoffFrequency = stage.BodyCutoffHz;
            source.volume = stage.BodyGain;
            source.panStereo = arrival.Pan;
            source.Play();

            if (stage.CrackGain > 0.02f && sharedCrackClip != null)
            {
                int freeCrack = -1;
                for (int c = 0; c < CrackVoices && freeCrack < 0; c++)
                    if (crackSources[c] != null && !crackSources[c].isPlaying) freeCrack = c;
                if (freeCrack >= 0 && FxVoiceBus.TryOneShot(sharedCrackClip.length / stage.CrackPitch))
                {
                    AudioSource crack = crackSources[freeCrack];
                    AudioKit.Route(crack, AudioMixerKind.Effects);
                    crack.clip = sharedCrackClip;
                    crack.pitch = stage.CrackPitch;
                    crack.volume = stage.CrackGain;
                    crack.panStereo = arrival.Pan;
                    crackFilters[freeCrack].cutoffFrequency = stage.CrackCutoffHz;
                    crack.Play();
                }
            }

            if (stage.CockpitShake > 0f)
            {
                CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
                if (cams != null && cams.cockpitState != null)
                    cams.cockpitState.AddShake(stage.CockpitShake * 0.34f, stage.CockpitShake * 0.12f);
            }
        }
    }

    private void EnsureSources()
    {
        if (root != null) return;
        root = new GameObject("BoscaliThunder");
        clips[0] = SfxClips.Get("weather-thunder-0");
        clips[1] = SfxClips.Get("weather-thunder-1");
        if (sharedCrackClip == null)
        {
            float[] crackData = WeatherAmbienceSynth.GenerateThunderCrack(CrackSampleRate, 0.72f, 0xB017C2ACu);
            sharedCrackClip = AvAudioSynth.CreateMono("BoscaliWeather.ThunderCrack", CrackSampleRate, crackData, hideAndDontSave: false);
        }

        for (int i = 0; i < Voices; i++)
        {
            var voiceRoot = new GameObject("ThunderVoice" + i);
            voiceRoot.transform.SetParent(root.transform, false);
            sources[i] = voiceRoot.AddComponent<AudioSource>();
            AvAudioSynth.Configure2D(sources[i], loop: false, priority: 128);
            filters[i] = voiceRoot.AddComponent<AudioLowPassFilter>();
        }

        for (int i = 0; i < CrackVoices; i++)
        {
            var crackRoot = new GameObject("ThunderCrackVoice" + i);
            crackRoot.transform.SetParent(root.transform, false);
            crackSources[i] = crackRoot.AddComponent<AudioSource>();
            AvAudioSynth.Configure2D(crackSources[i], loop: false, priority: 128);
            crackFilters[i] = crackRoot.AddComponent<AudioLowPassFilter>();
        }
    }

    internal void Clear()
    {
        count = 0;
        for (int i = 0; i < sources.Length; i++)
            if (sources[i] != null) sources[i].Stop();
        for (int i = 0; i < crackSources.Length; i++)
            if (crackSources[i] != null) crackSources[i].Stop();
    }

    internal void Dispose()
    {
        Clear();
        if (root != null) UnityEngine.Object.Destroy(root);
        root = null;
        for (int i = 0; i < Voices; i++) { sources[i] = null; filters[i] = null; }
        for (int i = 0; i < CrackVoices; i++) { crackSources[i] = null; crackFilters[i] = null; }
        for (int i = 0; i < clips.Length; i++) clips[i] = null;
    }
}
