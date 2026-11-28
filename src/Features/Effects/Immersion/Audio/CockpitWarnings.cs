using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Features.Immersion.Domain;

namespace BoscaliSummer.Features.Immersion.Audio
{
    internal sealed class CockpitWarnings
    {
        private const float EpisodeGap = 3f, CanopyDelay = 1.2f;

        private readonly WarningMath rules = new WarningMath();
        private AudioSource tone, voice;
        private Aircraft bound;
        private LandingGear.GearState gear;
        private Warning speaking;
        private float lastPullUp = -10f, canopyAt = -1f;

        internal int Said { get; private set; }
        internal int Foley { get; private set; }
        internal bool Bound => bound != null;
        internal WarningInput Last { get; private set; }

        internal void Initialize(GameObject host)
        {
            tone = Make(host);
            voice = Make(host);
            BoscaliSummer.Core.Fx.VisorSound.AddVoiceProbe(Sounding);
        }

        private bool Sounding() => (voice != null && voice.isPlaying) || (tone != null && tone.isPlaying);

        internal void Release()
        {
            BoscaliSummer.Core.Fx.VisorSound.RemoveVoiceProbe(Sounding);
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
                canopyAt = aircraft.radarAlt < 3f && aircraft.speed < 5f ? now + CanopyDelay : -1f;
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
                if (foley && cockpit && (gear == LandingGear.GearState.Extending || gear == LandingGear.GearState.Retracting))
                    if (Play(tone, "gear-lever", .8f)) Foley++;
            }
            if (!warnings) return;

            Pilot pilot = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
            var input = new WarningInput
            {
                RadarAltM = aircraft.radarAlt,
                ClimbMps = aircraft.rb.velocity.y,
                G = pilot != null ? pilot.gForce : 1f,
                Fuel01 = aircraft.GetFuelLevel(),
                GearDown = aircraft.gearDeployed,
                Airborne = aircraft.radarAlt > 2f,
            };
            Last = input;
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
}
