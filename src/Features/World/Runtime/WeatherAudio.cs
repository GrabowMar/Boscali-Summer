using System;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

internal static class EnvironmentAudioMath
{
    internal static (float gain, float cutoff) Rain(float rain, bool cockpit, float speedMps,
        float heightAboveGroundM, float exposure, float time, float cloudMoisture = 0f)
    {
        rain = Unit(rain); exposure = Unit(exposure); cloudMoisture = Unit(cloudMoisture);
        float variation = 1f + 0.055f * (float)Math.Sin((float.IsFinite(time) ? time : 0f) * 0.37f)
            + 0.025f * (float)Math.Sin((float.IsFinite(time) ? time : 0f) * 1.13f + 2.1f);
        if (cockpit)
        {
            float speed = Unit((float.IsFinite(speedMps) ? speedMps : 0f) / 250f);
            float rainGain = (float)Math.Pow(rain, 0.7f) * (0.40f + speed * 0.14f);
            float cloudGain = (float)Math.Pow(cloudMoisture, 0.7f) * speed * 0.38f;
            float water = Math.Max(rainGain, cloudGain);
            return (water * exposure * variation, 4200f + speed * 1100f);
        }

        float height = float.IsNaN(heightAboveGroundM) || float.IsInfinity(heightAboveGroundM)
            ? 1000f : Math.Max(0f, heightAboveGroundM);
        float proximity = 1f / (1f + height / 45f);
        proximity *= proximity;
        float shelter = 0.22f + exposure * 0.78f;
        float gain = (float)Math.Pow(rain, 0.7f) * (0.035f + proximity * 0.245f) * shelter * variation;
        float openCutoff = 2400f + proximity * 5100f;
        return (gain, 900f + (openCutoff - 900f) * exposure);
    }

    internal static float ThunderCutoff(float distanceM, bool cockpit)
    {
        float distance = Math.Max(0f, float.IsFinite(distanceM) ? distanceM : 0f);
        float cutoff = 1000f + 8500f / (1f + distance / 850f);
        return cockpit ? Math.Min(2600f, cutoff * 0.62f) : cutoff;
    }

    private static float Unit(float value) => Math.Max(0f, Math.Min(1f, float.IsFinite(value) ? value : 0f));
}

internal sealed class RainSoundscape : MonoBehaviour
{
    private const string VoiceId = "weather-rain";

    private AudioSource rush;
    private AudioSource patter;
    private AudioSource active;
    private AudioLowPassFilter rushFilter;
    private AudioLowPassFilter patterFilter;
    private AudioClip rushClip;
    private AudioClip patterClip;
    private bool clipsLoaded;
    private bool playing;

    internal bool ClipsReady => rushClip != null && patterClip != null;
    internal bool IsPlaying => playing && ((rush != null && rush.isPlaying) || (patter != null && patter.isPlaying));
    internal bool EffectsRouted => rush != null && patter != null && SoundManager.i != null && SoundManager.i.EffectsMixer != null &&
        rush.outputAudioMixerGroup == SoundManager.i.EffectsMixer && patter.outputAudioMixerGroup == SoundManager.i.EffectsMixer;
    internal float RushVolume => rush != null ? rush.volume : 0f;
    internal float PatterVolume => patter != null ? patter.volume : 0f;

    internal void Initialize()
    {
        rush = gameObject.AddComponent<AudioSource>();
        Configure(rush);
        rushFilter = gameObject.AddComponent<AudioLowPassFilter>();
        rushFilter.cutoffFrequency = 7500f;
        var patterRoot = new GameObject("CanopyPatter");
        patterRoot.transform.SetParent(transform, false);
        patter = patterRoot.AddComponent<AudioSource>();
        Configure(patter);
        patterFilter = patterRoot.AddComponent<AudioLowPassFilter>();
        patterFilter.cutoffFrequency = 4200f;
    }

    internal void UpdateAudio(float rain, float cloud, float glassMoisture, bool cockpit, bool enabled,
        float airspeedMps = 0f, float heightAboveGroundM = 0f, float exposure01 = 1f, float snow = 0f)
    {
        if (rush == null || patter == null) return;
        if (!ClipsReady && !LoadClips()) return;

        var mixer = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
        if (mixer != null && rush.outputAudioMixerGroup != mixer)
        {
            rush.outputAudioMixerGroup = mixer;
            patter.outputAudioMixerGroup = mixer;
        }
        if (!enabled || mixer == null) { Stop(); return; }

        _ = glassMoisture;
        var target = EnvironmentAudioMath.Rain(rain, cockpit, airspeedMps,
            heightAboveGroundM, exposure01, Time.unscaledTime, cloud);
        // Snow muffles the rush and barely ticks on the canopy.
        snow = Mathf.Clamp01(snow);
        target.cutoff *= 1f - 0.55f * snow;
        if (cockpit) target.gain *= 1f - 0.6f * snow;
        float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.05f);
        AudioSource selected = cockpit ? patter : rush;
        AudioLowPassFilter selectedFilter = cockpit ? patterFilter : rushFilter;
        selectedFilter.cutoffFrequency = Mathf.MoveTowards(selectedFilter.cutoffFrequency, target.cutoff, dt * 6000f);

        if (playing && active != null && active != selected)
        {
            active.volume = Mathf.MoveTowards(active.volume, 0f, dt * 0.8f);
            if (active.volume > 0.001f) return;
            active.Stop(); active.volume = 0f; active = null;
        }
        if (!playing && target.gain > 0.005f && FxVoiceBus.TryStartLoop(VoiceId)) playing = true;
        if (!playing) return;
        if (active == null && target.gain > 0.005f) { active = selected; active.Play(); }
        if (active == null) { Stop(); return; }
        active.volume = Mathf.MoveTowards(active.volume, target.gain, dt * 0.5f);
        if (target.gain <= 0.005f && active.volume <= 0.001f) Stop();
    }

    private bool LoadClips()
    {
        if (clipsLoaded) return ClipsReady;
        clipsLoaded = true;
        rushClip = SfxClips.Get("weather-rain-exterior");
        patterClip = SfxClips.Get("weather-rain-canopy");
        rush.clip = rushClip;
        patter.clip = patterClip;
        return ClipsReady;
    }

    private static void Configure(AudioSource source)
    {
        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 0f;
        source.dopplerLevel = 0f;
        source.reverbZoneMix = 0f;
        source.volume = 0f;
    }

    private void Stop()
    {
        if (rush != null) { rush.Stop(); rush.volume = 0f; }
        if (patter != null) { patter.Stop(); patter.volume = 0f; }
        FxVoiceBus.EndLoop(VoiceId);
        playing = false;
        active = null;
    }

    internal void Release() => Stop();
    private void OnDestroy() => Stop();
}

internal sealed class ThunderSoundscape
{
    private struct Arrival { internal float Due, Distance, Pan; internal uint Seed; }

    internal const float MaxDistance = 25000f;
    private const int Voices = 3;
    private readonly Arrival[] queue = new Arrival[12];
    private readonly AudioSource[] sources = new AudioSource[Voices];
    private readonly AudioLowPassFilter[] filters = new AudioLowPassFilter[Voices];
    private readonly float[] distances = new float[Voices];
    private readonly AudioClip[] clips = new AudioClip[2];
    private GameObject root;
    private int count;
    internal int Queued => count;
    internal int Playing
    {
        get
        {
            int playing = 0;
            foreach (AudioSource source in sources) if (source != null && source.isPlaying) playing++;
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
            sources[i].volume = Mathf.MoveTowards(sources[i].volume,
                LightningMath.ThunderGain(distances[i], cockpit ? 0.55f : 0.7f), dt * 1.5f);
            filters[i].cutoffFrequency = Mathf.MoveTowards(filters[i].cutoffFrequency,
                EnvironmentAudioMath.ThunderCutoff(distances[i], cockpit), dt * 9000f);
        }
        for (int i = count - 1; i >= 0; i--)
        {
            Arrival arrival = queue[i]; if (arrival.Due > missionTime) continue;
            queue[i] = queue[--count]; if (missionTime - arrival.Due > 1f) continue;
            var mixer = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
            if (mixer == null) continue;
            int free = -1;
            for (int v = 0; v < Voices && free < 0; v++)
                if (sources[v] == null || !sources[v].isPlaying) free = v;
            if (free < 0) continue;
            EnsureSources(); if (sources[free] == null) continue;
            AudioSource source = sources[free]; source.pitch = 0.9f + WeatherMath.Hash01(arrival.Seed, 20) * 0.15f;
            source.clip = clips[(int)(arrival.Seed & 1)];
            if (source.clip == null || !FxVoiceBus.TryOneShot(source.clip.length / source.pitch)) continue;
            source.outputAudioMixerGroup = mixer;
            distances[free] = arrival.Distance;
            filters[free].cutoffFrequency = EnvironmentAudioMath.ThunderCutoff(arrival.Distance, cockpit);
            source.volume = LightningMath.ThunderGain(arrival.Distance, cockpit ? 0.55f : 0.7f);
            source.panStereo = arrival.Pan; source.Play();

            float rumble = cockpit ? 1f - Mathf.Clamp01(arrival.Distance / 3000f) : 0f;
            if (rumble > 0f && SceneSingleton<CameraStateManager>.i != null) SceneSingleton<CameraStateManager>.i.cockpitState?.AddShake(rumble * 0.3f, rumble * 0.1f);
        }
    }

    private void EnsureSources()
    {
        if (root != null) return;
        root = new GameObject("BoscaliThunder");
        clips[0] = SfxClips.Get("weather-thunder-0");
        clips[1] = SfxClips.Get("weather-thunder-1");
        for (int i = 0; i < Voices; i++)
        {
            var voiceRoot = new GameObject("ThunderVoice" + i);
            voiceRoot.transform.SetParent(root.transform, false);
            sources[i] = voiceRoot.AddComponent<AudioSource>();
            sources[i].playOnAwake = false; sources[i].spatialBlend = 0f;
            sources[i].dopplerLevel = 0f; sources[i].reverbZoneMix = 0f;
            filters[i] = voiceRoot.AddComponent<AudioLowPassFilter>();
        }
    }

    internal void Clear() { count = 0; foreach (AudioSource source in sources) if (source != null) source.Stop(); }

    internal void Dispose()
    {
        Clear(); if (root != null) UnityEngine.Object.Destroy(root); root = null;
        for (int i = 0; i < Voices; i++) { sources[i] = null; filters[i] = null; }
        for (int i = 0; i < clips.Length; i++) clips[i] = null;
    }
}
