using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Plays the pilot's oxygen mask breathing, straining grunts under G, G-suit hiss, gasps and heartbeat in the cockpit view,
/// on cues from the body model.
/// </summary>
internal sealed class PilotBreathingAudio
{
    private const int SoundCount = (int)BreathSound.Heart + 1;
    private readonly AudioClip[] clips = new AudioClip[SoundCount];
    private readonly System.Random rng = new System.Random(4041);
    private AudioSource breath, effort, body;
    private static readonly string[] ClipIds =
    {
        "pilot-inhale-0", "pilot-inhale-1", "pilot-inhale-2",
        "pilot-exhale-0", "pilot-exhale-1", "pilot-exhale-2",
        "pilot-pressure-inhale", "pilot-suit-inflate", "pilot-suit-vent",
        "pilot-keh-0", "pilot-keh-1", "pilot-keh-2", "pilot-keh-3", "pilot-keh-4",
        "pilot-gasp-0", "pilot-gasp-1", "pilot-recovery", "pilot-heart"
    };
    private bool ready, routed, silent = true;

    internal int Played { get; private set; }
    internal int RecordedVoices { get; private set; }
    internal bool EffectsRouted => breath != null && SoundManager.i != null && SoundManager.i.EffectsMixer != null &&
        breath.outputAudioMixerGroup == SoundManager.i.EffectsMixer &&
        effort.outputAudioMixerGroup == SoundManager.i.EffectsMixer && body.outputAudioMixerGroup == SoundManager.i.EffectsMixer;
    internal bool IsPlaying => (breath != null && breath.isPlaying) || (effort != null && effort.isPlaying) || (body != null && body.isPlaying);

    public void Initialize(GameObject host)
    {
        if (host == null) return;
        breath = Voice(host); effort = Voice(host); body = Voice(host);
    }

    public void Tick(PilotCue cues, PilotPhysiology p, bool enabled)
    {
        if (!enabled || p == null) { Silence(); return; }
        if (!ready) LoadClips();
        if (!routed || cues == PilotCue.None) return;
        if ((cues & PilotCue.LostConsciousness) != 0) { breath.Stop(); effort.Stop(); }
        float e = p.Exertion01;
        float breathVolume = Mathf.Lerp(.07f, .45f, e);
        if ((cues & PilotCue.Inhale) != 0)
            Play(breath, p.Straining ? BreathSound.PressureInhale : Pick(BreathSound.Inhale0, 3), breathVolume, p.SegmentSeconds);
        if ((cues & PilotCue.Exhale) != 0) Play(breath, Pick(BreathSound.Exhale0, 3), breathVolume * .9f, p.SegmentSeconds);
        if ((cues & PilotCue.Grunt) != 0)
            Play(effort, p.Ragged ? Pick(BreathSound.Gasp0, 2) : Pick(BreathSound.Keh0, 5), Mathf.Lerp(.35f, .6f, e), 0f, p.Ragged ? 1.08f : 1f);
        if ((cues & PilotCue.RegainedConsciousness) != 0) Play(effort, BreathSound.Recovery, .55f, 0f);
        if ((cues & PilotCue.GSuitInflate) != 0) Play(body, BreathSound.SuitInflate, .18f, 0f);
        if ((cues & PilotCue.GSuitVent) != 0) Play(body, BreathSound.SuitVent, .15f, 0f);
        if ((cues & PilotCue.Heartbeat) != 0) Play(body, BreathSound.Heart, .45f * p.Pulse01, 0f);
    }

    public void TryRoute()
    {
        if (routed || breath == null) return;
        SoundManager sound = SoundManager.i;
        AudioMixerGroup group = sound != null ? sound.EffectsMixer : null;
        if (group == null) return;
        breath.outputAudioMixerGroup = effort.outputAudioMixerGroup = body.outputAudioMixerGroup = group;
        routed = true;
    }

    public void Silence(bool unroute = false)
    {
        if (unroute) routed = false;
        if (silent) return;
        silent = true;
        if (breath != null && breath.isPlaying) breath.Stop();
        if (effort != null && effort.isPlaying) effort.Stop();
        if (body != null && body.isPlaying) body.Stop();
    }

    public void Release()
    {
        silent = false;
        Silence(true);
        if (breath != null) Object.Destroy(breath);
        if (effort != null) Object.Destroy(effort);
        if (body != null) Object.Destroy(body);
        breath = effort = body = null;
        for (int i = 0; i < clips.Length; i++) clips[i] = null;
        ready = false;
    }

    private void Play(AudioSource source, BreathSound sound, float volume, float fitSeconds, float pitch = 1f)
    {
        AudioClip clip = clips[(int)sound];
        if (clip == null || volume <= .001f) return;

        float fitted = fitSeconds > 0f ? Mathf.Clamp(clip.length / fitSeconds, .85f, 1.3f) : pitch;

        if (!FxVoiceBus.TryOneShot(clip.length / fitted)) return;
        source.pitch = fitted;
        source.PlayOneShot(clip, volume);
        silent = false;
        Played++;
    }

    private BreathSound Pick(BreathSound first, int count) => (BreathSound)((int)first + rng.Next(count));

    private static AudioSource Voice(GameObject host)
    {
        AudioSource source = host.AddComponent<AudioSource>();
        source.loop = false;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 1f;
        return source;
    }

    private void LoadClips()
    {
        RecordedVoices = 0;
        for (int i = 0; i < SoundCount; i++)
        {
            clips[i] = SfxClips.Get(ClipIds[i]);
            if (clips[i] != null) RecordedVoices++;
        }
        ready = true;
    }
}

/// <summary>
/// Speaks PULL UP, TERRAIN, OVER G and BINGO FUEL for the local player's own aircraft in every view, and plays the canopy
/// and gear lever sounds in the cockpit.
/// </summary>
internal sealed class CockpitWarnings
{
    private const float EpisodeGap = 3f, CanopyDelay = 1.2f;

    private readonly WarningMath rules = new WarningMath();
    private AudioSource tone, voice;
    private Aircraft bound;
    private LandingGear.GearState gear;
    private Warning speaking;
    private float lastPullUp = -10f, canopyAt = -1f;
    private bool openAir;

    internal int Said { get; private set; }
    internal int Foley { get; private set; }

    internal void Initialize(GameObject host)
    {
        tone = Make(host);
        voice = Make(host);
        VisorSound.AddVoiceProbe(Sounding);
    }

    private bool Sounding() => (voice != null && voice.isPlaying) || (tone != null && tone.isPlaying);

    internal void Release()
    {
        VisorSound.RemoveVoiceProbe(Sounding);
        if (tone != null) Object.Destroy(tone);
        if (voice != null) Object.Destroy(voice);
        tone = voice = null;
        bound = null;
    }

    internal void Tick(Aircraft aircraft, bool warnings, bool foley, bool cockpit)
    {
        if (tone == null || aircraft == null || aircraft.disabled || aircraft.rb == null)
        {
            bound = null;
            return;
        }
        float now = Time.time;
        if (aircraft != bound)
        {
            bound = aircraft;
            rules.Reset();
            gear = aircraft.gearState;
            openAir = aircraft.cockpitViewPoint != null && aircraft.cockpitViewPoint.TryGetComponent(out CockpitSeatControls seat) && seat.openAir;
            canopyAt = !openAir && aircraft.radarAlt < 3f && aircraft.speed < 5f ? now + CanopyDelay : -1f;
        }

        if (canopyAt > 0f && aircraft.speed > 15f) canopyAt = -1f;
        if (canopyAt > 0f && now >= canopyAt && cockpit)
        {
            canopyAt = -1f;
            if (foley && Play(tone, "canopy-close", .7f)) Foley++;
        }
        if (aircraft.gearState != gear)
        {
            gear = aircraft.gearState;
            if (foley && cockpit && !openAir && (gear == LandingGear.GearState.Extending || gear == LandingGear.GearState.Retracting))
                if (Play(tone, "gear-lever", .8f)) Foley++;
        }
        if (!warnings || openAir) return;

        Pilot pilot = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
        var input = new WarningInput
        {
            RadarAltM = aircraft.radarAlt,
            ClimbMps = aircraft.rb.linearVelocity.y,
            G = pilot != null ? pilot.gForce : 1f,
            Fuel01 = aircraft.GetFuelLevel(),
            GearDown = aircraft.gearDeployed,
            Airborne = aircraft.radarAlt > 2f,
        };
        switch (rules.Step(input, now))
        {
            case Warning.PullUp:
                if (now - lastPullUp > EpisodeGap && Play(tone, "gpws-whoop", .8f)) Say(Warning.PullUp, "vo-pull-up", SfxClips.Get("gpws-whoop").length);
                else Say(Warning.PullUp, "vo-pull-up", 0f);
                lastPullUp = now;
                break;
            case Warning.Terrain: Say(Warning.Terrain, "vo-terrain", 0f); break;
            case Warning.OverG: Say(Warning.OverG, "vo-over-g", 0f); break;
            case Warning.Bingo:
                Play(tone, "master-caution", .8f);
                Say(Warning.Bingo, "vo-bingo", .35f);
                break;
        }
    }

    private void Say(Warning warning, string name, float delay)
    {
        AudioClip clip = SfxClips.Get(name);
        if (clip == null || !Route(voice)) return;
        if (voice.isPlaying && warning <= speaking) return;
        voice.Stop();
        speaking = warning;
        voice.clip = clip;
        voice.PlayDelayed(delay);
        Said++;
    }

    private static bool Play(AudioSource source, string name, float volume)
    {
        AudioClip clip = SfxClips.Get(name);
        if (clip == null || !Route(source)) return false;
        source.PlayOneShot(clip, volume);
        return true;
    }

    private static bool Route(AudioSource source)
    {
        if (source.outputAudioMixerGroup != null) return true;
        AudioMixerGroup group = SoundManager.i != null ? SoundManager.i.InterfaceMixer : null;
        source.outputAudioMixerGroup = group;
        return group != null;
    }

    private static AudioSource Make(GameObject host)
    {
        AudioSource source = host.AddComponent<AudioSource>();
        source.loop = false;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.bypassEffects = true;
        return source;
    }
}
