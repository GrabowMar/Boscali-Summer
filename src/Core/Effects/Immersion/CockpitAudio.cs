using System;
using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>Plays airframe creaks and groans in the cockpit view when the G-load changes abruptly; the harness creak and hit sounds are elsewhere.</summary>
internal sealed class AirframeAudio
{
    private AudioSource creakSource;
    private AudioClip creakClip;
    private bool clipLoaded;
    private bool clipsReady;
    private bool routed;
    private bool silent = true;
    private Vector3 lastForce = Vector3.up;
    private bool primed;
    private float cooldown;
    private readonly System.Random rng = new System.Random(9182);

    public int Creaks { get; private set; }
    internal bool IsPlaying => creakSource != null && creakSource.isPlaying;

    public void Initialize(GameObject host)
    {
        if (host == null) return;
        creakSource = host.AddComponent<AudioSource>();
        creakSource.loop = false;
        creakSource.playOnAwake = false;
        creakSource.spatialBlend = 0f;
    }

    public void Tick(Vector3 forceG, float dt, bool cockpitView, float masterVolume, bool enabled)
    {
        cooldown -= dt;
        if (!primed)
        {
            lastForce = forceG;
            primed = true;
        }
        float jerk = dt > 0f ? (forceG - lastForce).magnitude / dt : 0f;
        lastForce = forceG;

        if (!enabled || !cockpitView) { Silence(); return; }
        silent = false;
        if (!routed) return;
        if (!clipsReady && !TryLoadClip()) return;
        if (cooldown > 0f || masterVolume <= 0.01f || creakSource.isPlaying) return;

        float volume = ImmersionMath.CreakVolume(jerk);
        if (volume <= 0f) return;

        creakSource.pitch = 0.75f + (float)rng.NextDouble() * 0.5f;
        if (!FxVoiceBus.TryOneShot(creakClip.length / creakSource.pitch)) return;
        creakSource.PlayOneShot(creakClip, volume * masterVolume);
        cooldown = 0.6f + (float)rng.NextDouble() * 1.2f;
        Creaks++;
    }

    public void TryRoute()
    {
        if (routed || creakSource == null) return;
        SoundManager sound = SoundManager.i;
        AudioMixerGroup group = sound != null ? sound.EffectsMixer : null;
        if (group == null) return;
        creakSource.outputAudioMixerGroup = group;
        routed = true;
    }

    public void Silence()
    {
        if (silent) return;
        silent = true;
        primed = false;
        cooldown = 0f;
        if (creakSource != null && creakSource.isPlaying) creakSource.Stop();
    }

    public void Release()
    {
        Silence();
        routed = false;
        if (creakSource != null) { UnityEngine.Object.Destroy(creakSource); creakSource = null; }
        creakClip = null;
        clipsReady = clipLoaded = false;
    }

    private bool TryLoadClip()
    {
        if (clipLoaded) return creakClip != null;
        clipLoaded = true;
        creakClip = SfxClips.Get("airframe-creak");
        if (creakClip == null) return false;
        clipsReady = true;
        return true;
    }
}

internal static class CanopyWindMath
{
    internal static (float volume, float pitch, float pan, float cutoff) Target(float speedMps, float gustMps,
        float densityRatio, float moisture, float time, float slip01 = 0f, float turbulence01 = 0f)
    {
        if (!float.IsFinite(speedMps) || !float.IsFinite(gustMps) || !float.IsFinite(densityRatio) || !float.IsFinite(moisture))
            return (0f, 1f, 0f, 3000f);

        float equivalent = System.Math.Max(0f, speedMps) * (float)System.Math.Sqrt(System.Math.Max(0f, System.Math.Min(1.1f, densityRatio)));
        var target = ImmersionMath.WindRush(equivalent, System.Math.Max(0f, gustMps) / 10f, 1f);
        float clock = float.IsFinite(time) ? time : 0f;
        float variation = 1f + 0.045f * (float)System.Math.Sin(clock * 0.41f)
            + 0.025f * (float)System.Math.Sin(clock * 1.07f + 1.8f);
        float rainHeadroom = 1f - System.Math.Max(0f, System.Math.Min(1f, moisture)) * 0.65f;
        float slip = float.IsFinite(slip01) ? System.Math.Max(-1f, System.Math.Min(1f, slip01)) : 0f;
        float turbulence = float.IsFinite(turbulence01) ? System.Math.Max(0f, System.Math.Min(1f, turbulence01)) : 0f;
        float roughness = turbulence > 0f
            ? turbulence * (0.65f + 0.35f * (float)System.Math.Sin(clock * 2.13f + 0.4f)) : 0f;
        float pitch = target.pitch + roughness * 0.025f;
        return (System.Math.Min(0.32f, target.volume * 0.35f * rainHeadroom * variation * (1f + roughness * 0.1f)),
            pitch, slip * 0.25f, 1800f + pitch * 1200f + roughness * 600f);
    }
}

/// <summary>
/// Loops the wind rush over the canopy in the cockpit view; airspeed, air density, gusts, sideslip and rain set its volume,
/// pitch and stereo side.
/// </summary>
internal sealed class CanopyWindAudio
{
    private const string VoiceId = "cockpit-wind";

    private AudioSource windSource;
    private GameObject windRoot;
    private AudioClip windClip;
    private AudioLowPassFilter windFilter;
    private bool clipLoaded;
    private bool clipsReady;
    private bool routed;
    private bool isLoopActive;
    private bool silent = true;
    internal bool IsPlaying => windSource != null && windSource.isPlaying;
    internal float Volume => windSource != null ? windSource.volume : 0f;
    internal float Pan => windSource != null ? windSource.panStereo : 0f;

    public void Initialize(GameObject host)
    {
        if (host == null) return;
        windRoot = new GameObject("CanopyWind");
        windRoot.transform.SetParent(host.transform, false);
        windSource = windRoot.AddComponent<AudioSource>();
        windSource.loop = true;
        windSource.playOnAwake = false;
        windSource.spatialBlend = 0f;
        windSource.dopplerLevel = 0f;
        windSource.reverbZoneMix = 0f;
        windSource.volume = 0f;
        windFilter = windRoot.AddComponent<AudioLowPassFilter>();
        windFilter.cutoffFrequency = 3200f;
    }

    public void Tick(float airspeedMps, float gustMps, bool cockpitView, bool enabled, float dt,
        float moisture = 0f, float altitudeM = 0f, float slip01 = 0f, float turbulence01 = 0f)
    {
        if (!enabled || !cockpitView || airspeedMps < 40f ||
            (moisture > 0.08f && FxBus.Scales.Voices < 0.75f))
        {
            Silence();
            return;
        }

        if (!clipsReady && !TryLoadClip()) return;
        if (!routed) return;

        var (targetVolume, targetPitch, targetPan, targetCutoff) = CanopyWindMath.Target(airspeedMps, gustMps,
            LevelInfo.GetAirDensity(altitudeM) / Isa.SeaLevelDensity, moisture, Time.unscaledTime, slip01, turbulence01);
        dt = Mathf.Clamp(dt, 0f, 0.05f);
        windFilter.cutoffFrequency = Mathf.MoveTowards(windFilter.cutoffFrequency, targetCutoff, dt * 3000f);
        windSource.panStereo = Mathf.MoveTowards(windSource.panStereo, targetPan, dt * 0.5f);

        if (targetVolume > 0.01f)
        {
            silent = false;
            if (!isLoopActive && FxVoiceBus.TryStartLoop(VoiceId))
            {
                isLoopActive = true;
                if (!windSource.isPlaying) windSource.Play();
            }

            if (isLoopActive)
            {
                windSource.volume = Mathf.MoveTowards(windSource.volume, targetVolume, 0.7f * dt);
                windSource.pitch = Mathf.MoveTowards(windSource.pitch, targetPitch, 1.5f * dt);
            }
        }
        else
        {
            Silence();
        }
    }

    public void TryRoute()
    {
        if (routed || windSource == null) return;
        SoundManager sound = SoundManager.i;
        AudioMixerGroup group = sound != null ? sound.EffectsMixer : null;
        if (group == null) return;
        windSource.outputAudioMixerGroup = group;
        routed = true;
    }

    public void Silence()
    {
        if (silent && !isLoopActive) return;
        silent = true;
        if (isLoopActive)
        {
            FxVoiceBus.EndLoop(VoiceId);
            isLoopActive = false;
        }
        if (windSource != null)
        {
            if (windSource.isPlaying) windSource.Stop();
            windSource.volume = 0f;
            windSource.panStereo = 0f;
        }
    }

    public void Release()
    {
        Silence();
        routed = false;
        if (windRoot != null) { UnityEngine.Object.Destroy(windRoot); windRoot = null; }
        windSource = null;
        windClip = null;
        windFilter = null;
        clipsReady = clipLoaded = false;
    }

    private bool TryLoadClip()
    {
        if (clipLoaded) return windClip != null;
        clipLoaded = true;
        windClip = SfxClips.Get("cockpit-wind");
        if (windClip == null) return false;
        windSource.clip = windClip;
        clipsReady = true;
        return true;
    }
}

/// <summary>
/// Plays the ping of a bullet hit and the hull thud of a warhead on your aircraft, plus the muffled creak of the seat
/// harness as G builds or eases.
/// </summary>
internal sealed class CockpitFoley
{
    private const float PingGap = .45f, ThudGap = .3f;
    internal const float HarnessCutoffHz = 1100f;
    private static readonly string[] Pings = { "hit-ping-0", "hit-ping-1", "hit-ping-2", "hit-ping-3" };
    private static readonly string[] Creaks = { "harness-creak-0", "harness-creak-1", "harness-creak-2" };
    private readonly System.Random rng = new System.Random(7331);
    private AudioSource source, harness;
    private StrainCreak strain;
    private float pingAt, thudAt;
    private bool routed;

    internal int Played { get; private set; }

    internal void Initialize(GameObject host)
    {
        source = host.AddComponent<AudioSource>();
        source.loop = false;
        source.playOnAwake = false;
        source.spatialBlend = 0f;

        // Broadband creak clips need an isolated low-pass voice so they read as dull webbing, not crackle.
        var strap = new GameObject("BoscaliHarnessCreak");
        strap.transform.SetParent(host.transform, false);
        harness = strap.AddComponent<AudioSource>();
        harness.loop = false;
        harness.playOnAwake = false;
        harness.spatialBlend = 0f;
        AudioLowPassFilter muffle = strap.AddComponent<AudioLowPassFilter>();
        muffle.cutoffFrequency = HarnessCutoffHz;
        muffle.lowpassResonanceQ = 1f;
    }

    internal void Hit(float pierce, float blast)
    {
        float now = Time.unscaledTime;
        switch (FoleyMath.Hit(pierce, blast))
        {
            case HitSound.Thud:
                if (now >= thudAt && Play("hull-thud", .8f, source)) thudAt = now + ThudGap;
                break;
            case HitSound.Ping:
                if (now >= pingAt && Play(Pings[rng.Next(Pings.Length)], FoleyMath.PingVolume(pierce), source)) pingAt = now + PingGap;
                break;
        }
    }

    internal void Tick(float loadG, float dt, bool enabled)
    {
        if (strain.Step(loadG, dt) && enabled)
            Play(Creaks[rng.Next(Creaks.Length)], Mathf.Lerp(.18f, .35f, (loadG - StrainCreak.MinLoadG) / 5f), harness);
    }

    internal void Reset()
    {
        strain = default;
        routed = false;
        if (source != null) source.Stop();
        if (harness != null) harness.Stop();
    }

    internal void Release()
    {
        if (source != null) UnityEngine.Object.Destroy(source);
        if (harness != null) UnityEngine.Object.Destroy(harness.gameObject);
        source = harness = null;
        routed = false;
    }

    private bool Play(string name, float volume, AudioSource voice)
    {
        if (voice == null) return false;
        if (!routed)
        {
            SoundManager sound = SoundManager.i;
            AudioMixerGroup group = sound != null ? sound.EffectsMixer : null;
            if (group == null) return false;
            if (source != null) source.outputAudioMixerGroup = group;
            if (harness != null) harness.outputAudioMixerGroup = group;
            routed = true;
        }
        AudioClip clip = SfxClips.Get(name);
        if (clip == null || !FxVoiceBus.TryOneShot(clip.length)) return false;
        voice.PlayOneShot(clip, volume);
        Played++;
        return true;
    }
}
