using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// What an aircraft sounds like besides its engines: the powered cockpit, hydraulics, taxiing, brakes, the auxiliary power unit, gear and
/// bay doors. Only the aircraft on camera has voices of its own; every other one costs a comparison a frame.
/// </summary>
internal sealed class AirframeFoley : MonoBehaviour
{
    private static readonly string[] Joints = { "foley-joint-0", "foley-joint-1", "foley-joint-2" };

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private string cockpit, heft;
    [SerializeField] private AudioSource[] fitted;
    [SerializeField] private LandingGear[] gear;

    private AudioSource bed, servo, taxi, brakes, apu, inside, outside;
    private SlabJoints joints;
    private float power, moved, airborneFor, sink;
    private Vector3 stick;
    private bool live, on, grounded;

    /// <summary>Template time, once doors and gear are in place: spawned copies inherit the result.</summary>
    internal static void Install(Aircraft aircraft, string id)
    {
        AirframeFoley foley = aircraft.gameObject.AddComponent<AirframeFoley>();
        foley.aircraft = aircraft;
        foley.cockpit = FoleyDomain.Cockpit(id) ?? "";
        foley.heft = FoleyDomain.Heft(id);
        foley.gear = aircraft.GetComponentsInChildren<LandingGear>(true);
        AudioClip fold = Clip("gear", foley.heft), latch = Clip("latch", foley.heft);
        foreach (LandingGear leg in foley.gear)
        {
            if (fold != null) leg.foldSound = fold;
            if (latch != null) leg.latchSound = latch;
        }
        var sources = new List<AudioSource>();
        FitDoors(aircraft, foley.heft, sources);
        FitAirbrake(aircraft, sources);
        foley.fitted = sources.ToArray();
    }

    // Doors that came without a sound. Those of one hardpoint move together and share one voice.
    private static void FitDoors(Aircraft aircraft, string heft, List<AudioSource> sources)
    {
        AudioClip open = Clip("open", heft), close = Clip("close", heft);
        if (open == null || close == null) return;
        var owner = new Dictionary<BayDoor, Hardpoint>();
        if (aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null)
            foreach (HardpointSet set in aircraft.weaponManager.hardpointSets)
                foreach (Hardpoint point in set.hardpoints)
                    if (point != null && point.bayDoors != null)
                        foreach (BayDoor door in point.bayDoors)
                            if (door != null && !owner.ContainsKey(door)) owner[door] = point;
        var voices = new Dictionary<Hardpoint, AudioSource>();
        foreach (BayDoor door in aircraft.GetComponentsInChildren<BayDoor>(true))
        {
            if (door.doorAudioSource != null || door is Rh68BayDoorRelay or Tr59BayRelay or Ch56CargoRampBayDoor) continue; // those call Door()
            owner.TryGetValue(door, out Hardpoint point);
            if (point == null || !voices.TryGetValue(point, out AudioSource voice))
            {
                voice = PalagliderAudio.Source(door.transform, false, 5f);
                voice.maxDistance = 120f;
                voice.volume = .8f;
                sources.Add(voice);
                if (point != null) voices[point] = voice;
            }
            door.doorAudioSource = voice;
            door.openStartSound = open;
            door.closeStartSound = close;
        }
    }

    // One panel speaks for all: they open together.
    private static void FitAirbrake(Aircraft aircraft, List<AudioSource> sources)
    {
        Airbrake[] panels = aircraft.GetComponentsInChildren<Airbrake>(true);
        AudioClip rush = SfxClips.Get("cockpit-wind");
        if (panels.Length == 0 || rush == null || Array.Exists(panels, p => p.airbrakeSound != null)) return;
        AudioSource voice = PalagliderAudio.Source(panels[0].transform, true, 8f);
        voice.maxDistance = 400f;
        voice.clip = rush;
        panels[0].airbrakeSound = voice;
        panels[0].volumeMultiplier = .8f;
        sources.Add(voice);
    }

    /// <summary>For doors that turn themselves instead of leaving it to the game.</summary>
    internal static void Door(Aircraft aircraft, int cue)
    {
        if (cue == 0 || aircraft == null || !aircraft.TryGetComponent(out AirframeFoley foley) || foley.outside == null || !foley.live) return;
        foley.Once(foley.outside, cue > 0 ? "open" : "close", .8f);
    }

    private static AudioClip Clip(string what, string whose) => SfxClips.Get("foley-" + what + "-" + whose);

    private void Start()
    {
        if (GameManager.IsHeadless) { enabled = false; return; }
        foreach (AudioSource source in fitted)
            if (source != null) AudioKit.Route(source, AudioMixerKind.Effects);
    }

    private void OnDisable() => Sleep();

    private void LateUpdate()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.followingUnit != aircraft) { Sleep(); return; }
        bool own = cockpit.Length > 0 && cam.currentState == cam.cockpitState;
        float dt = Time.deltaTime, speed = aircraft.speed, spool = Spool();
        if (dt <= 0f) return;
        ControlInputs inputs = aircraft.GetInputs();
        Vector3 held = new Vector3(inputs.pitch, inputs.roll, inputs.yaw);
        bool powered = aircraft.Ignition && !aircraft.disabled, down = OnWheels();
        if (!live) Wake(powered, down, held, spool);

        // Power: the switches, then the fans and pumps that stay on.
        if (powered != on && own) Once(inside, powered ? "start" : "stop", .5f, cockpit);
        on = powered;
        power = Mathf.MoveTowards(power, on ? 1f : 0f, dt / (on ? 5f : 2.5f));
        PalagliderAudio.Loop(bed, own ? power * .28f : 0f, .8f + .2f * power);

        // Machinery: a helicopter's gearbox turns with the rotor, hydraulics work while the stick moves.
        moved = cockpit == "rotor" ? spool : FoleyDomain.Servo(moved, (held - stick).magnitude / dt, dt);
        stick = held;
        bool spare = FxBus.Scales.Voices >= .5f;
        PalagliderAudio.Loop(servo, own && spare ? moved * power * .2f : 0f, cockpit == "rotor" ? .5f + .5f * spool : .85f + .25f * moved);
        PalagliderAudio.Loop(apu, on && down ? Mathf.Clamp01(1f - spool / .6f) * (own ? .15f : .5f) : 0f, .9f + .1f * power);

        Wheels(own, down, speed, inputs.brake, spare, dt);
    }

    private void Wheels(bool own, bool down, float speed, float brake, bool spare, float dt)
    {
        PalagliderAudio.Loop(taxi, own && down ? FoleyDomain.Rumble(speed) * .38f : 0f, .75f + Mathf.Min(speed, 70f) / 110f);
        PalagliderAudio.Loop(brakes, down ? FoleyDomain.Squeal(speed, brake) * (own ? .16f : .4f) : 0f, .85f + speed * .03f);
        if (down && own && spare && joints.Step(speed, dt))
            Play(inside, SfxClips.Get(Joints[UnityEngine.Random.Range(0, Joints.Length)]), UnityEngine.Random.Range(.25f, .4f));
        if (down && !grounded && airborneFor > FoleyDomain.SettledSeconds) Once(own ? inside : outside, "land", FoleyDomain.Touchdown(sink) * .8f);
        grounded = down;
        airborneFor = down ? 0f : airborneFor + dt;
        if (!down && aircraft.rb != null) sink = -aircraft.rb.linearVelocity.y;
    }

    private void Wake(bool powered, bool down, Vector3 held, float spool)
    {
        if (bed == null)
        {
            Transform at = PalagliderVisuals.Child("Airframe_foley", transform, Vector3.zero);
            bed = Voice(at, true, cockpit.Length > 0 ? Clip("bed", cockpit) : null, 0f);
            servo = Voice(at, true, cockpit.Length > 0 ? Clip("servo", cockpit) : null, 0f);
            taxi = Voice(at, true, Clip("taxi", heft), 0f);
            brakes = Voice(at, true, Clip("brake", heft), 1f);
            apu = Voice(at, true, Clip("apu", heft), 1f);
            inside = Voice(at, false, null, 0f);
            outside = Voice(at, false, null, 1f);
        }
        live = true;
        grounded = down;
        stick = held;
        airborneFor = moved = 0f;
        on = powered && !(down && spool < .1f); // still standing cold: the pilot has just thrown the switch
        power = on ? 1f : 0f;
    }

    private void Sleep()
    {
        if (!live) return;
        live = false;
        foreach (AudioSource source in new[] { bed, servo, taxi, brakes, apu, inside, outside })
            if (source != null) source.Stop();
    }

    private static AudioSource Voice(Transform at, bool loop, AudioClip clip, float blend)
    {
        AudioSource source = PalagliderAudio.Source(at, loop, 6f);
        source.maxDistance = 300f;
        source.spatialBlend = blend;
        source.clip = clip;
        AudioKit.Route(source, AudioMixerKind.Effects);
        return source;
    }

    private void Once(AudioSource source, string what, float volume, string whose = null) => Play(source, Clip(what, whose ?? heft), volume);

    private static void Play(AudioSource source, AudioClip clip, float volume)
    {
        if (clip != null && FxVoiceBus.TryOneShot(clip.length)) source.PlayOneShot(clip, volume);
    }

    private bool OnWheels()
    {
        foreach (LandingGear leg in gear)
            if (leg != null && leg.WeightOnWheel(.02f)) return true;
        return false;
    }

    private float Spool()
    {
        float sum = 0f;
        foreach (IEngine engine in aircraft.engines) sum += engine.GetRPMRatio();
        return aircraft.engines.Count == 0 ? 0f : Mathf.Clamp01(sum / aircraft.engines.Count);
    }
}
