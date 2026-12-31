using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What moves on the Dagger beyond the game's own parts: the bells swing with the stick, the launch rails lift the missiles out of the
/// open shoulders, the radiators open to cruise, and the landing jets' intakes open while it is let down.</summary>
internal sealed class Sf92Systems : MonoBehaviour, ICockpitGlassFeed
{
    private const float BellDeg = 7f;

    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private SpaceFlight flight;
    [SerializeField] private LandingGear nose;
    [SerializeField] private BayDoor[] bay;              // left, right
    [SerializeField] private Transform[] rails, bells, radiators, intakes;
    [SerializeField] private Transform throttle;
    [SerializeField] private Renderer[] legArt;
    [SerializeField] private Vector3[] railRest;
    [SerializeField] private Quaternion[] bellRest;
    [SerializeField] private Quaternion throttleRest;

    private ControlInputs inputs;
    private float radiatorOpen, intakeOpen;
    private bool legsHidden;

    internal void Bind(Aircraft owner, SpaceFlight law, LandingGear noseLeg, BayDoor[] doors, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        flight = law;
        nose = noseLeg;
        bay = doors;
        rails = new[] { nodes["BayRail_L"], nodes["BayRail_R"] };
        bells = new[] { nodes["Nozzle_L"], nodes["Nozzle_R"] };
        radiators = new[] { Jf45Template.Seat(nodes["RadDoor_L"]), Jf45Template.Seat(nodes["RadDoor_R"]) };
        intakes = Array.ConvertAll(new[] { "IntakeDoorIn_L", "IntakeDoorOut_L", "IntakeDoorIn_R", "IntakeDoorOut_R" }, n => Jf45Template.Seat(nodes[n]));
        throttle = nodes["Throttle"];
        railRest = Array.ConvertAll(rails, t => t.localPosition);
        bellRest = Array.ConvertAll(bells, t => t.localRotation);
        throttleRest = throttle.localRotation;
        var art = new List<Renderer>();
        foreach (LandingGear leg in owner.GetComponentsInChildren<LandingGear>(true))
            foreach (Renderer r in leg.gearHinge.GetComponentsInChildren<Renderer>(true))
                if (r.enabled && !(r is ParticleSystemRenderer)) art.Add(r);
        legArt = art.ToArray();
    }

    private void Awake() => inputs = aircraft.GetInputs();

    private void FixedUpdate()
    {
        if (nose != null)
            nose.steeringLock = nose.compressionDistance > 0f && nose.foldAmount <= 0f ? Jf45Domain.NoseSteerLock(nose.groundSpeed) : 0f;
    }

    private bool LegsOut => aircraft.gearState != LandingGear.GearState.LockedRetracted;

    private float BayOpen(int side) => bay[side] != null ? bay[side].openAmount : 0f;

    internal static bool Threatened(Aircraft aircraft)
    {
        MissileWarning warning = aircraft.GetMissileWarningSystem();
        return warning != null && warning.knownMissiles.Count > 0;
    }

    internal static void Turn(Transform door, float degrees)
    {
        if (door != null) door.localRotation = Quaternion.AngleAxis(-degrees, Vector3.right);
    }

    private void LateUpdate()
    {
        bool flying = flight.Phase == SpacePhase.Flight, open = BayOpen(0) > .02f || BayOpen(1) > .02f;
        radiatorOpen = Mathf.MoveTowards(radiatorOpen, Sf92Domain.RadiatorsOpen(flying, LegsOut, open, Threatened(aircraft)) ? 1f : 0f, Time.deltaTime / 3f);
        intakeOpen = Mathf.MoveTowards(intakeOpen, aircraft.Ignition && LegsOut ? 1f : 0f, Time.deltaTime / 1.5f);
        foreach (Transform door in radiators) Turn(door, Sf92Domain.RadDoorDeg * Mathf.SmoothStep(0f, 1f, radiatorOpen));
        foreach (Transform door in intakes) Turn(door, Sf92Domain.IntakeDoorDeg * Mathf.SmoothStep(0f, 1f, intakeOpen));

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f, up = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.35f, .85f, BayOpen(i)));
            if (rails[i] != null) rails[i].localPosition = railRest[i] + new Vector3(side * Sf92Domain.RailOut, Sf92Domain.RailRise, 0f) * up;
            if (bells[i] != null)
                bells[i].localRotation = Quaternion.Euler(-BellDeg * Mathf.Clamp(flight.JetTurn.x, -1f, 1f), BellDeg * Mathf.Clamp(flight.JetTurn.y, -1f, 1f), 0f) * bellRest[i];
        }
        if (throttle != null) throttle.localRotation = throttleRest * Quaternion.Euler(Mathf.Lerp(-12f, 16f, inputs.throttle), 0f, 0f);

        if (LegsOut != legsHidden) return;
        legsHidden = !LegsOut;
        foreach (Renderer r in legArt)
            if (r != null) r.enabled = !legsHidden;
    }

    public void Feed(GlassData data)
    {
        float open = Mathf.Max(BayOpen(0), BayOpen(1));
        data.Row("SHOULDER BAYS", open <= .01f ? "SHUT" : open >= .99f ? "OPEN" : "MOVING", open <= .01f ? GlassLevel.Normal : GlassLevel.Caution);
        data.Row("RADIATORS", radiatorOpen > .5f ? "OPEN" : "SHUT", GlassLevel.Normal);
    }
}
