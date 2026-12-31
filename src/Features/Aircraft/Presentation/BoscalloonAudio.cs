using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// A balloon is silent but for the burner overhead, the fan, the basket's wicker and, once it is shot, air hissing out of the cloth.
// The clips are made by the kit's aircraft/boscalloon/tools/sounds.py.
internal sealed class BoscalloonAudio : MonoBehaviour
{
    private const float Audible = 2500f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private BoscalloonFlight flight;
    [SerializeField] private AudioSource burner, fan, creak, cloth, wind;
    private bool settled, down;
    private float sway;

    internal static void Install(BoscalloonFlight flight, PalagliderVisuals.Model model)
    {
        BoscalloonAudio audio = flight.gameObject.AddComponent<BoscalloonAudio>();
        audio.aircraft = flight.GetComponent<Aircraft>();
        audio.flight = flight;
        AudioSource At(string name, Vector3 at, float near) => PalagliderAudio.Source(PalagliderVisuals.Child("Boscalloon_" + name + "_sound", flight.transform, at), true, near);
        audio.burner = At("burner", new Vector3(0f, model.Points["burner"].y, 0f), 18f);
        audio.fan = At("fan", model.Nodes["fan"].localPosition, 7f);
        audio.creak = At("basket", Vector3.zero, 1.5f);
        audio.cloth = At("cloth", new Vector3(0f, 8f, 0f), 9f);
        audio.wind = At("wind", Vector3.zero, 1f);
        BoscalloonRip rip = flight.GetComponentInChildren<BoscalloonCloth>(true).gameObject.AddComponent<BoscalloonRip>();
        rip.Source = PalagliderAudio.Source(rip.transform, false, 25f);
    }

    private void Start()
    {
        burner.clip = SfxClips.Get("boscalloon-burner");
        fan.clip = SfxClips.Get("boscalloon-fan");
        creak.clip = SfxClips.Get("boscalloon-creak");
        cloth.clip = SfxClips.Get("palaglider-cloth");
        wind.clip = SfxClips.Get("palaglider-wind");
        foreach (AudioSource source in new[] { burner, fan, creak, cloth, wind }) AudioKit.Route(source, AudioMixerKind.Effects);
        wind.spatialBlend = 0f;
    }

    private void LateUpdate()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || aircraft.rb == null) return;
        bool near = (cam.transform.position - transform.position).sqrMagnitude < Audible * Audible;
        bool own = cam.followingUnit == aircraft && cam.currentState == cam.cockpitState;
        float dt = Time.deltaTime, air = (aircraft.rb.linearVelocity - flight.Wind).magnitude, power = Mathf.Abs(flight.Fan);
        burner.volume = Mathf.MoveTowards(burner.volume, near && flight.Fire ? own ? .6f : .9f : 0f, dt * 9f);
        PalagliderAudio.Loop(burner, burner.volume, flight.Fire ? 1f : .85f);
        PalagliderAudio.Loop(fan, near ? power * (own ? .35f : .6f) : 0f, .55f + power * .5f);
        sway = Mathf.Lerp(sway, aircraft.rb.angularVelocity.magnitude * 5f + power * .3f, dt * 2f);
        PalagliderAudio.Loop(creak, near ? Mathf.Clamp(sway, .08f, .6f) * (own ? 1f : .4f) : 0f, 1f);
        float leaking = Mathf.Clamp01(flight.Holes.Area / 6f) * flight.Fill, filling = 4f * flight.Fill * (1f - flight.Fill);
        PalagliderAudio.Loop(cloth, near ? Mathf.Max(filling * .7f, leaking * .8f, flight.Vent * .45f) : 0f, .8f + leaking * .3f);
        PalagliderAudio.Loop(wind, own ? Mathf.Min(air * air / 120f, .5f) : 0f, .75f + air * .03f);

        bool landed = flight.Grounded;
        if (settled && landed && !down && near) creak.PlayOneShot(SfxClips.Get("hull-thud"), .3f);
        down = landed;
        settled = true;
    }
}

// Cloth being shot through.
internal sealed class BoscalloonRip : MonoBehaviour
{
    public AudioSource Source;
    private float again;

    private void Start() => AudioKit.Route(Source, AudioMixerKind.Effects);

    internal void Play(float half)
    {
        if (Time.time < again) return;
        again = Time.time + .06f;
        AudioClip clip = SfxClips.Get("palaglider-cloth");
        if (clip == null) return;
        Source.Stop();
        Source.clip = clip;
        Source.pitch = Mathf.Lerp(2.1f, .9f, half);
        Source.volume = Mathf.Lerp(.25f, 1f, half);
        Source.time = Random.value * clip.length * .5f;
        Source.Play();
        Source.SetScheduledEndTime(AudioSettings.dspTime + Mathf.Lerp(.12f, .9f, half));
    }
}
