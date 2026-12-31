using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What moves on the SD-83 beyond the game's own parts: swept hinges, legs, nozzle, glow and flame, and the wing blades that slide out as
/// it leaves the fighter's back.</summary>
internal sealed class Fs83dSystems : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart body;
    [SerializeField] private Fs83Legs legs;
    [SerializeField] private Turbofan engine;
    [SerializeField] private JetNozzle nozzle;
    [SerializeField] private Transform petals;
    [SerializeField] private Transform[] lifts, hinges, blades;
    [SerializeField] private Vector3[] bladeOut, bladeIn;
    [SerializeField] private Quaternion petalRest;
    [SerializeField] private Fs83dJet jet;

    private float blade, burn;

    /// <summary>Whether it leaves in a burst of reheat, which it has fuel for only as long as that.</summary>
    internal bool Boost { get; set; }

    /// <summary>The first frame off the fighter: already in reheat, and from its back with the blades still in.</summary>
    internal void BreakOff(bool top)
    {
        burn = 1f;
        if (top) blade = 1f;
    }

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, LandingGear[] gear, JetNozzle exit, Turbofan fan,
        JetNozzle.Afterburner stage)
    {
        aircraft = owner;
        body = parts["Fuselage_M"];
        engine = fan;
        nozzle = exit;
        petals = nodes["Nozzle"];
        petalRest = petals.localRotation;
        jet = gameObject.AddComponent<Fs83dJet>().Bind(nodes["ExhaustGlow"].GetComponent<Renderer>(), exit.thrustTransform, stage);
        legs = gameObject.AddComponent<Fs83Legs>().Bind(gear, nodes, Fs83dDomain.NoseBraceDeg, Fs83dDomain.MainBraceDeg, 0f, 90f);
        (lifts, hinges) = Fs83Systems.Hinges(parts, nodes);
        blades = new[] { nodes["Blade_L"], nodes["Blade_R"] };
        bladeOut = Array.ConvertAll(blades, t => t.localPosition);
        bladeIn = Fs83Systems.Slid(owner.transform, blades, Fs83dDomain.BladeSlide);
    }

    private void Awake() => aircraft.onSetPhysicsLod += OnPhysicsMode;

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onSetPhysicsLod -= OnPhysicsMode;
    }

    // As on the FS-83: the game would let the hull meshes place the centre of mass.
    private void OnPhysicsMode()
    {
        if (!aircraft.simplePhysics)
            aircraft.rb.centerOfMass = aircraft.transform.InverseTransformPoint(body.CenterOfMass.position);
    }

    private void FixedUpdate() => legs.Steer(Fs83dDomain.Wheelbase);

    private void LateUpdate()
    {
        Fs83Systems.CopyHinges(lifts, hinges);
        if (nozzle != null && petals != null) petals.localRotation = nozzle.thrustTransform.parent.localRotation * petalRest;
        burn = Mathf.MoveTowards(burn, Boost ? 1f : 0f, Time.deltaTime * 4f);
        jet.Show(engine != null ? engine.GetRPMRatio() : 0f, burn * 1.8f); // all it has, for the seconds it takes to clear the fighter
        blade = Mathf.MoveTowards(blade, 0f, Time.deltaTime);
        for (int i = 0; i < 2; i++)
            if (blades[i] != null) blades[i].localPosition = Vector3.Lerp(bladeOut[i], bladeIn[i], Mathf.SmoothStep(0f, 1f, blade));
        legs.Move(aircraft.gearState == LandingGear.GearState.LockedRetracted);
    }
}
