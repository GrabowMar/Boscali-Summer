using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Gives the Vanguard weapons their own recordings in place of the donor's. Clips are swapped on the prefabs' own sources and the game
/// keeps driving volume, pitch and distance; only what flies without a motor gets one more source. A missing clip leaves the donor's sound.
/// </summary>
internal static class VanguardSound
{
    private readonly struct Voice
    {
        internal readonly string Motor, Flight, Launch;
        internal Voice(string motor, string flight, string launch) { Motor = motor; Flight = flight; Launch = launch; }
    }

    private static readonly Dictionary<string, Voice> Voices = new Dictionary<string, Voice>(StringComparer.Ordinal)
    {
        [VanguardKeys.MaldX] = new Voice("vg-jet-loop", null, "vg-rack-release"),
        [VanguardKeys.Remora] = new Voice("vg-jet-loop", null, "vg-rack-release"),
        [VanguardKeys.Kestrel] = new Voice("vg-jet-loop", null, "vg-rack-release"),
        [VanguardKeys.Manta] = new Voice("vg-manta-loop", null, "vg-heavy-release"),
        [VanguardKeys.GlaiveMicro] = new Voice(null, "vg-swarm-loop", null),
        [VanguardKeys.Glaive2D] = new Voice("vg-jet-loop", null, "vg-heavy-release"),
        [VanguardKeys.HawcX] = new Voice("vg-booster-loop", "vg-hyper-loop", "vg-heavy-launch"),
        [VanguardKeys.Apogee] = new Voice("vg-booster-loop", null, "vg-heavy-launch"),
        [VanguardKeys.Crockett] = new Voice("vg-booster-loop", null, "vg-crockett-launch"),
        [VanguardKeys.AegisDart] = new Voice("vg-motor-loop", null, null), // its launch is played in Attach: no rail fires it
        [VanguardKeys.Wasp] = new Voice("vg-motor-loop", null, "vg-wasp-launch"),
        [VanguardKeys.WaspEr] = new Voice("vg-motor-loop", null, "vg-wasp-launch"),
        [VanguardKeys.Hornet] = new Voice("vg-motor-loop", null, "vg-hornet-launch"),
        [VanguardKeys.FenrirAt] = new Voice("vg-motor-loop", null, "vg-atgm-launch"),
        [VanguardKeys.Orca] = new Voice("vg-torpedo-loop", null, "vg-heavy-release"),
        [VanguardKeys.Hamilcar] = new Voice(null, "vg-glider-loop", "vg-heavy-release"),
        [VanguardKeys.Hadrian] = new Voice(null, "vg-glider-loop", "vg-heavy-release"),
        [VanguardKeys.Tecton] = new Voice(null, "vg-bomb-loop", "vg-heavy-release"),
        [VanguardKeys.Tempest] = new Voice(null, "vg-bomb-loop", "vg-heavy-release"),
        [VanguardKeys.Blackout] = new Voice("vg-jet-loop", null, "vg-rack-release"),
        [VanguardKeys.AleX] = new Voice("vg-jet-loop", null, "vg-rack-release"),
        [VanguardKeys.BaitChute] = new Voice(null, null, "vg-rack-release"),
        [VanguardKeys.Skyweb] = new Voice(null, null, "vg-rack-release"),
    };

    /// <summary>Safe to repeat: stores register in steps, and each step brings new prefabs.</summary>
    internal static void Apply(Encyclopedia encyclopedia)
    {
        if (GameManager.IsHeadless) return;
        foreach (MissileDefinition def in encyclopedia.missiles)
        {
            if (def == null || def.jsonKey == null || !Voices.TryGetValue(def.jsonKey, out Voice voice) ||
                def.unitPrefab == null || !def.unitPrefab.TryGetComponent(out Missile missile)) continue;
            Fly(missile, voice.Flight);
            if (missile.motors == null) continue;
            foreach (Missile.Motor motor in missile.motors)
                foreach (AudioSource source in motor.audioSources ?? Array.Empty<AudioSource>())
                {
                    if (source == null || voice.Motor == null || SfxClips.Get(voice.Motor) == null) continue;
                    Swap(source, voice.Motor);
                    source.loop = true; // some donors play one long launch; the game stops a loop at burnout
                }
        }

        foreach (WeaponMount mount in encyclopedia.weaponMounts)
        {
            if (mount == null || mount.prefab == null || mount.jsonKey == null || !mount.jsonKey.StartsWith("VG_", StringComparison.Ordinal)) continue;
            foreach (Weapon weapon in mount.prefab.GetComponentsInChildren<Weapon>(true)) Arm(weapon);
        }
        foreach (VehicleDefinition def in encyclopedia.vehicles)
            if (def != null && def.jsonKey == VanguardKeys.Fenrir && def.unitPrefab != null)
                foreach (Weapon weapon in def.unitPrefab.GetComponentsInChildren<Weapon>(true)) Arm(weapon);
    }

    /// <summary>What a store sounds like the moment it exists, on every machine.</summary>
    internal static void Attach(Missile missile, string key)
    {
        if (key != null && Voices.ContainsKey(key)) AudioKit.Route(missile.flightSound, AudioMixerKind.Effects); // the mixer is not up yet in Apply
        if (key == VanguardKeys.AegisDart) AudioKit.PlayAt("vg-dart-launch", missile.transform.position, 40f, 3000f);
        else if (key == VanguardKeys.Skyweb) AudioKit.PlayAt("vg-skyweb-deploy", missile.transform.position, 15f, 1200f);
    }

    private static void Arm(Weapon weapon)
    {
        WeaponInfo info = weapon.info;
        if (info == null) return;
        if (weapon is Gun gun)
        {
            if (info.name == VanguardKeys.LanceInfo) Shots(gun, "vg-lance-0", "vg-lance-1");
            else if (info.name == VanguardKeys.HailstormInfo) Shots(gun, "vg-hailstorm-0", "vg-hailstorm-1");
        }
        else if (weapon is Laser laser && info.name == SunspearProfile.Info)
        {
            laser.fireStart = Or("vg-laser-on", laser.fireStart);
            laser.fireSustained = Or("vg-laser-loop", laser.fireSustained);
            laser.fireEnd = Or("vg-laser-off", laser.fireEnd);
        }
        else if (info.weaponPrefab != null && info.weaponPrefab.TryGetComponent(out Missile missile) && missile.definition != null &&
                 missile.definition.jsonKey != null && Voices.TryGetValue(missile.definition.jsonKey, out Voice voice) && voice.Launch != null)
        {
            if (weapon is MountedMissile rail)
            {
                rail.deploySound = Or(voice.Launch, rail.deploySound);
                if (rail.deployVolume <= 0f) rail.deployVolume = .6f;
            }
            else if (weapon is MissileLauncher launcher) Swap(launcher.launchSound, voice.Launch);
        }
    }

    /// <summary>The air round a glider or a bomb. No donor has this source; the game sets its volume and pitch from the speed.</summary>
    private static void Fly(Missile missile, string id)
    {
        AudioClip clip = id != null ? SfxClips.Get(id) : null;
        if (clip == null) return;
        if (missile.flightSound == null)
        {
            AudioSource source = missile.gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 1f;
            source.minDistance = 15f;
            source.maxDistance = 1000f;
            missile.flightSound = source;
        }
        missile.flightSound.clip = clip;
    }

    private static void Shots(Gun gun, string first, string second)
    {
        AudioClip a = SfxClips.Get(first), b = SfxClips.Get(second);
        if (a == null || b == null) return;
        gun.fireSounds = new[] { a, b };
        gun.pitch = 1f; // the donor's is tuned to its own shot
    }

    private static void Swap(AudioSource source, string id)
    {
        if (source != null && id != null) source.clip = Or(id, source.clip);
    }

    private static AudioClip Or(string id, AudioClip donor)
    {
        AudioClip clip = SfxClips.Get(id);
        return clip != null ? clip : donor;
    }
}
