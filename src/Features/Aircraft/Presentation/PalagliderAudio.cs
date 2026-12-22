using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// What a paramotor sounds like: the engine behind the seat, the wind, the lines and the cloth, wheels on the ground, and with the
// engine off the vario's beeps. The clips are made by the kit's aircraft/palaglider/tools/sounds.py.
internal sealed class PalagliderAudio : MonoBehaviour
{
    private const float Audible = 1500f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private PalagliderFlight flight;
    [SerializeField] private PalagliderRig rig;
    [SerializeField] private AudioSource idle, power, once, wind, lines, cloth, wheels, vario;
    private bool cranked, ran, settled, down, unbuckled;
    private float beepAt;

    internal static void Install(PalagliderFlight flight, PalagliderRig rig, Transform rotor)
    {
        PalagliderAudio audio = flight.gameObject.AddComponent<PalagliderAudio>();
        audio.aircraft = flight.GetComponent<Aircraft>();
        audio.flight = flight;
        audio.rig = rig;
        Transform engine = PalagliderVisuals.Child("Palaglider_engine_sound", rotor.parent, rotor.localPosition);
        Transform self = PalagliderVisuals.Child("Palaglider_sound", rotor.parent, Vector3.zero);
        audio.idle = Source(engine, true, 6f);
        audio.power = Source(engine, true, 14f);
        audio.once = Source(engine, false, 8f);
        audio.wind = Source(self, true, 1f);
        audio.lines = Source(self, true, 1f);
        audio.cloth = Source(self, true, 5f);
        audio.wheels = Source(self, true, 4f);
        audio.vario = Source(self, false, 1f);
    }

    internal static AudioSource Source(Transform at, bool loop, float near)
    {
        AudioSource source = at.gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = loop;
        source.dopplerLevel = 0f;
        source.minDistance = near;
        source.maxDistance = Audible;
        source.spatialBlend = 1f;
        source.spread = 40f;
        return source;
    }

    private void Start()
    {
        idle.clip = SfxClips.Get("palaglider-idle");
        power.clip = SfxClips.Get("palaglider-power");
        wind.clip = SfxClips.Get("palaglider-wind");
        lines.clip = SfxClips.Get("palaglider-lines");
        cloth.clip = SfxClips.Get("palaglider-cloth");
        vario.clip = SfxClips.Get("palaglider-vario");
        foreach (AudioSource source in new[] { idle, power, once, wind, lines, cloth, wheels, vario })
            source.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        wind.spatialBlend = lines.spatialBlend = vario.spatialBlend = 0f;
    }

    private void LateUpdate()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null) return;
        bool near = (cam.transform.position - transform.position).sqrMagnitude < Audible * Audible;
        bool own = cam.followingUnit == aircraft && cam.currentState == cam.cockpitState;

        // Engine: its two loops swap as it comes off idle. Under the ear cups it is quieter, and comes from behind.
        float turning = rig.Rpm / PalagliderMotion.FullRpm, load = Mathf.InverseLerp(.25f, .5f, turning), loud = !near ? 0f : own ? .55f : 1f;
        idle.spatialBlend = power.spatialBlend = once.spatialBlend = own ? .6f : 1f;
        Loop(idle, flight.Engine.Running ? (1f - load) * .55f * loud : 0f, 1f + turning * 2f);
        Loop(power, load * Mathf.Lerp(.35f, .95f, flight.Power) * loud, Mathf.Max(turning, .3f));
        if (flight.Engine.Cranking && !cranked) Once("palaglider-start", .7f * loud);
        if (ran && !flight.Engine.Running) Once("palaglider-stop", .6f * loud);
        if (aircraft.HasEjected() && !unbuckled) Once("palaglider-buckle", .9f);
        cranked = flight.Engine.Cranking;
        ran = flight.Engine.Running;
        unbuckled = aircraft.HasEjected();

        // Air: round the pilot's own helmet and through the lines above, both louder the faster it goes.
        float air = (aircraft.rb.linearVelocity - aircraft.GetWindVelocity()).magnitude, brakes = flight.Left + flight.Right;
        Loop(wind, own ? Mathf.Min(air * air / 260f, .8f) : 0f, .8f + air * .02f);
        Loop(lines, own ? flight.Wing * Mathf.InverseLerp(6f, 16f, air) * .16f : 0f, .55f + air * .04f);
        float rising = flight.Wing * (1f - flight.Wing) * 4f;
        Loop(cloth, near ? Mathf.Min(rising * .8f + flight.Wing * brakes * .05f, .8f) : 0f, .85f + rising * .15f);

        Roll(near);
        Beep(own);
    }

    // The game's own tyre sounds.
    private void Roll(bool near)
    {
        float speed = aircraft.speed;
        AudioClip surface = flight.OnTarmac ? GameAssets.i.wheelRollingRoad : GameAssets.i.wheelRollingDirt;
        if (wheels.clip != surface) { wheels.Stop(); wheels.clip = surface; }
        Loop(wheels, near ? flight.OnWheels * Mathf.Clamp01(speed / 9f) * .45f : 0f, .8f + speed * .03f);
        bool landed = flight.OnWheels > 0f;
        if (settled && landed && !down && near) Once("hull-thud", .25f);
        down = landed;
        settled = true;
    }

    // A vario beeps faster and higher the better it climbs. With the engine running it would never stop, so pilots mute it then.
    private void Beep(bool own)
    {
        float climb = aircraft.rb.linearVelocity.y;
        if (!own || flight.Engine.Running || flight.OnWheels > 0f || climb < .25f || Time.time < beepAt) return;
        beepAt = Time.time + Mathf.Lerp(.65f, .22f, climb / 4f);
        vario.pitch = 1f + Mathf.Min(climb, 5f) * .12f;
        vario.PlayOneShot(vario.clip, .3f);
    }

    private void Once(string clip, float volume)
    {
        AudioClip sound = SfxClips.Get(clip);
        if (sound != null && volume > 0f) once.PlayOneShot(sound, volume);
    }

    internal static void Loop(AudioSource source, float volume, float pitch)
    {
        if (volume < .004f || source.clip == null)
        {
            if (source.isPlaying) source.Stop();
            return;
        }
        source.volume = volume;
        source.pitch = pitch;
        if (source.isPlaying) return;
        source.time = Random.value * source.clip.length * .9f;
        source.Play();
    }
}
