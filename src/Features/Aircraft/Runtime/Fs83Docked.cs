using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What the drone's engine shows: a glow in the duct, and in reheat the fighter's own flame in small.</summary>
internal sealed class Fs83dJet : MonoBehaviour
{
    [SerializeField] private Renderer glow, flame;
    [SerializeField] private float brightness, temperature;
    private Material glowMaterial, flameMaterial;
    private Color colour;

    internal Fs83dJet Bind(Renderer duct, Transform mouth, JetNozzle.Afterburner stage)
    {
        glow = duct;
        if (stage?.flameRenderer == null) return this;
        flame = Instantiate(stage.flameRenderer, mouth, false);
        flame.enabled = false;
        brightness = stage.flameBrightness;
        temperature = stage.temperature;
        Jf45Template.SeatFlame(flame.transform, mouth, new Vector3(Fs83dDomain.NozzleM, Fs83dDomain.NozzleM, Fs83dDomain.NozzleM));
        return this;
    }

    internal void Show(float heat, float reheat)
    {
        if (glowMaterial == null)
        {
            glowMaterial = glow.material;
            colour = glowMaterial.GetColor(ShaderIds.EmissionColor);
            if (flame != null) flameMaterial = flame.material;
        }
        glowMaterial.SetColor(ShaderIds.EmissionColor, colour * (heat * heat * .6f + reheat));
        if (flame == null) return;
        flame.enabled = reheat > .01f;
        if (!flame.enabled) return;
        flameMaterial.SetFloat(ShaderIds.Brightness, brightness * reheat);
        flameMaterial.SetFloat(ShaderIds.Temperature, temperature * reheat);
        flame.transform.localScale = new Vector3(1f, 1f, Mathf.Max(1f, reheat) + Mathf.PerlinNoise1D(Time.timeSinceLevelLoad * 15f) * .05f);
    }

    private void OnDestroy()
    {
        if (glowMaterial != null) Destroy(glowMaterial);
        if (flameMaterial != null) Destroy(flameMaterial);
    }
}

/// <summary>A drone as the fighter carries it, one aircraft with it: the outer wings stand folded while the wheels are down, the flaps follow the
/// stick and the engine follows the throttle. Its missiles are the game's own, on the fighter's trigger.</summary>
internal sealed class Fs83Docked : MonoBehaviour
{
    // Left and right; poses as modelled, wings flat and blades out.
    [SerializeField] private Transform[] wings, blades, flaps;
    [SerializeField] private Quaternion[] wingFlat, flapRest;
    [SerializeField] private Vector3[] bladeOut, bladeIn;
    [SerializeField] private Fs83dJet jet;
    [SerializeField] private Transform mouth;

    private float fold = -1f, blade;
    private AudioSource roar, works;

    internal bool Folded => fold >= 1f;
    internal bool Spread => fold == 0f;

    internal void Bind(Dictionary<string, Transform> nodes, JetNozzle.Afterburner stage)
    {
        Transform[] Pair(string name) => new[] { nodes[name + "_L"], nodes[name + "_R"] };
        (wings, blades, flaps) = (Pair("DockWing"), Pair("DockBlade"), Pair("DockFlap"));
        wingFlat = Array.ConvertAll(wings, t => t.localRotation);
        flapRest = Array.ConvertAll(flaps, t => t.localRotation);
        bladeOut = Array.ConvertAll(blades, t => t.localPosition);
        bladeIn = Fs83Systems.Slid(transform, blades, Fs83dDomain.BladeSlide);
        mouth = nodes["DockJet"];
        jet = gameObject.AddComponent<Fs83dJet>().Bind(nodes["DockGlow"].GetComponent<Renderer>(), mouth, stage);
    }

    /// <summary>One frame. A drone on top keeps its blades in: beside it stands a fin.</summary>
    internal void Move(bool folded, bool top, ControlInputs stick, float heat, float reheat)
    {
        if (fold < 0f)
        {
            (fold, blade) = (folded ? 1f : 0f, folded || top ? 1f : 0f); // hung just now
            Fs83LiverySwapper side = GetComponentInParent<Fs83LiverySwapper>();
            if (side != null) Fs83dVisuals.DressDocked(gameObject, side.Current);
            if (!folded) Once("hull-thud", 1f, .8f); // it came home in the air: the hooks shut
        }
        float was = fold;
        // The panel swings out and locks before the blade slides out of it, and the other way round.
        if (!folded && fold > 0f) fold = Mathf.MoveTowards(fold, 0f, Time.deltaTime / Fs83dDomain.FoldSeconds);
        else blade = Mathf.MoveTowards(blade, folded || top ? 1f : 0f, Time.deltaTime);
        if (folded && blade >= 1f) fold = Mathf.MoveTowards(fold, 1f, Time.deltaTime / Fs83dDomain.FoldSeconds);

        if (was != fold && was is 0f or 1f) Once("clause-motor", .7f, 2f / Fs83dDomain.FoldSeconds);
        if (was != fold && fold is 0f or 1f) Once("canopy-close", .9f, .8f);

        for (int i = 0; i < 2; i++)
        {
            wings[i].localRotation = wingFlat[i] * Quaternion.AngleAxis(Mathf.SmoothStep(0f, -Fs83dDomain.FoldDeg, fold), Vector3.right);
            blades[i].localPosition = Vector3.Lerp(bladeOut[i], bladeIn[i], Mathf.SmoothStep(0f, 1f, blade));
            float turn = (top ? -stick.pitch : -stick.yaw) * Fs83dDomain.ElevonPitch + stick.roll * Fs83dDomain.ElevonRoll * (i == 0 ? -1f : 1f);
            flaps[i].localRotation = flapRest[i] * Quaternion.AngleAxis(turn * Fs83Domain.HingeGain, Vector3.right);
        }
        jet.Show(heat, reheat);
    }

    /// <summary>One frame of its engine, heard with the fighter's. <paramref name="tune"/> sets each drone a little off the next, so that four
    /// sound like four; in the cockpit it comes through the hull.</summary>
    internal void Hear(float tune, float heat, float reheat, bool inside)
    {
        if (roar == null)
        {
            roar = Voice(mouth, true, 14f);
            roar.clip = SfxClips.Get("hx42-roar");
        }
        PalagliderAudio.Loop(roar, (heat * .3f + reheat * .5f) * (inside ? .35f : 1f), tune * (.75f + heat * .3f + reheat * .1f));
    }

    private void Once(string name, float volume, float pitch)
    {
        AudioClip clip = GameManager.IsHeadless ? null : SfxClips.Get(name);
        if (clip == null) return;
        if (works == null) works = Voice(transform, false, 6f);
        works.pitch = pitch;
        works.PlayOneShot(clip, volume);
    }

    private static AudioSource Voice(Transform at, bool loop, float near)
    {
        AudioSource source = PalagliderAudio.Source(at, loop, near);
        source.maxDistance = 3000f;
        AudioKit.Route(source, AudioMixerKind.Effects);
        return source;
    }
}

/// <summary>Holds the drones' weapon station open while no drone is aboard: the game asks every station for its first weapon.</summary>
internal sealed class Fs83BareRail : Weapon
{
    public override int GetAmmoLoaded() => 0;
    public override int GetAmmoTotal() => 0;
    public override int GetFullAmmo() => 0;
}
