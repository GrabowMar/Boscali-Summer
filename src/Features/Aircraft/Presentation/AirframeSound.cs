using BoscaliSummer.Core.Effects.Fx;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// An airframe's own engine recordings in place of the donor's. The game keeps driving pitch and volume from RPM, throttle, distance and
/// facing. Every clip is the engine at full power, as loud as the stock clip of the same role (nomodkit's Build-EngineLoops.py).
/// Template time only: the spawned copies inherit the result.
/// </summary>
internal static class AirframeSound
{
    /// <param name="id">The clips are "id-whine", "-roar", "-far", "-cabin" and "-spool".</param>
    /// <param name="rotors">Rotors or lift fans make most of the noise, so they and not the turbine are what is heard all round.</param>
    internal static void Give(Aircraft aircraft, string id, bool rotors = false)
    {
        AirframeFoley.Install(aircraft, id);
        AudioClip whine = SfxClips.Get(id + "-whine"), roar = SfxClips.Get(id + "-roar"), far = SfxClips.Get(id + "-far");
        AudioClip cabin = SfxClips.Get(id + "-cabin"), spool = SfxClips.Get(id + "-spool");
        if (whine == null || roar == null || far == null || cabin == null || spool == null) return; // the donor's set, whole

        if (aircraft.useDirectionalAudio)
        {
            aircraft.turbineAirInteriorSound = cabin;
            aircraft.turbineAirExteriorSound = rotors ? roar : whine;
            Play(aircraft.turbineAirAudio, aircraft.turbineAirExteriorSound);
            Play(aircraft.intakeAirAudio, whine);
            Play(aircraft.exhaustAirMaxAudio, roar);
            Play(aircraft.exhaustAirMinAudio, roar, .7f); // the exhaust at part throttle: duller, and never in step with the one above
            Play(aircraft.intakeAirDistantAudio, far);
            Play(aircraft.exhaustAirDistantAudio, far, .85f);
        }
        else Play(aircraft.distantAudio, far);

        foreach (Turbofan engine in aircraft.GetComponentsInChildren<Turbofan>(true))
        {
            engine.interiorSpoolSound = spool;
            engine.exteriorSpoolSound = whine;
            engine.turbineAudioBasePitch = engine.turbineAudioPitchRange = .5f;
            Play(engine.turbineSpoolAudio, whine);
            Play(engine.turbineIntakeAudio, whine);
        }
        foreach (Turbojet engine in aircraft.GetComponentsInChildren<Turbojet>(true))
        {
            engine.interiorSpoolSound = spool;
            engine.exteriorSpoolSound = whine;
            engine.turbineAudioBasePitch = engine.turbineAudioPitchRange = .5f;
            Play(engine.turbineSpoolAudio, whine);
            Play(engine.turbineIntakeAudio, whine);
        }
        foreach (TurbineEngine engine in aircraft.GetComponentsInChildren<TurbineEngine>(true))
            Play(engine.GetComponent<AudioSource>(), whine);
        foreach (ConstantSpeedProp prop in aircraft.GetComponentsInChildren<ConstantSpeedProp>(true))
        {
            prop.interiorSound = cabin;
            prop.exteriorSound = roar;
            Play(prop.propAudio, roar);
        }
        foreach (RotorShaft shaft in aircraft.GetComponentsInChildren<RotorShaft>(true))
        {
            shaft.interiorSound = cabin;
            shaft.exteriorSound = roar;
            Play(shaft.rotorSource, roar);
        }
    }

    private static void Play(AudioSource source, AudioClip clip, float pitch = 1f)
    {
        if (source == null) return;
        source.clip = clip;
        source.pitch = pitch; // several donors tune theirs to their own clips
    }
}
