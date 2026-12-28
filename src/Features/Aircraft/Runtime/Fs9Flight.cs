using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What is special about flying the FS-9B: thrust and drag that follow the Mach number, blown flaps that come with the wheels,
/// a brake chute, and the model's joints that copy what the game moves.</summary>
internal sealed class Fs9Flight : MonoBehaviour
{
    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Fs9Rig rig;
    [SerializeField] private List<AeroPart> hulls = new();
    [SerializeField] private List<Vector3> hullExtents = new();
    [SerializeField] private List<ControlSurface> surfaces = new();
    [SerializeField] private List<int> surfaceDrive = new();
    [SerializeField] private List<float> surfaceTravel = new();
    [SerializeField] private List<LandingGear> legs = new();
    [SerializeField] private List<Renderer> legArt = new();
    [SerializeField] private List<Renderer> chuteArt = new();
    [SerializeField] private Turbojet jet;
    [SerializeField] private JetNozzle nozzle;
    [SerializeField] private AeroPart engine, tail;
    [SerializeField] private AeroPart[] flaps;
    [SerializeField] private Transform chute;

    private readonly float[] drives = new float[(int)Fs9Domain.Drive.Count];
    private ControlInputs inputs;
    private bool legsHidden, landed, chuteOut, chuteUsed;
    private float flown;

    internal float Mach { get; private set; }
    internal float Flap { get; private set; }
    internal float Brakes { get; private set; }
    /// <summary>0 packed, 1 full.</summary>
    internal float Chute { get; private set; }

    // ---- template time ----

    internal void AddHull(AeroPart part, Vector3 extents) { hulls.Add(part); hullExtents.Add(extents); }

    internal void AddSurface(ControlSurface surface, Fs9Domain.Drive drive, float travel)
    {
        surfaces.Add(surface);
        surfaceDrive.Add((int)drive);
        surfaceTravel.Add(travel);
    }

    internal void AddLeg(LandingGear leg)
    {
        legs.Add(leg);
        foreach (Renderer r in leg.gearHinge.GetComponentsInChildren<Renderer>(true))
            if (r.enabled && !(r is ParticleSystemRenderer)) legArt.Add(r);
    }

    internal void AddEngine(Turbojet turbojet, JetNozzle outlet) { jet = turbojet; nozzle = outlet; }

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        engine = parts["Fuselage_Engine"];
        tail = parts["Fuselage_Tail"];
        flaps = new[] { parts["Flap_L"], parts["Flap_R"] };
        chute = nodes["BrakeChute"];
        foreach (Renderer r in chute.GetComponentsInChildren<Renderer>(true))
        {
            r.enabled = false;
            chuteArt.Add(r);
        }
        rig = gameObject.AddComponent<Fs9Rig>();
        rig.Configure(Fs9Visuals.RigTable, nodes);
    }

    // ---- live ----

    private void Awake()
    {
        // The game does not save this and only fills it in from a collider on the part itself; these hulls sit one level down.
        // Left at zero, the lift job divides by it and drops every force on the part.
        for (int i = 0; i < hulls.Count; i++) hulls[i].collisionExtents = hullExtents[i];
        inputs = aircraft.GetInputs();
        aircraft.onSetPhysicsLod += OnPhysicsMode;
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onSetPhysicsLod -= OnPhysicsMode;
    }

    // The game lets the hull meshes place the body's centre of mass whenever it takes the aircraft apart for full physics.
    private void OnPhysicsMode()
    {
        if (!aircraft.simplePhysics)
            aircraft.rb.centerOfMass = aircraft.transform.InverseTransformPoint(aircraft.GetComponent<AeroPart>().CenterOfMass.position);
    }

    private bool GearDown => aircraft.gearState != LandingGear.GearState.LockedRetracted && aircraft.gearState != LandingGear.GearState.Retracting;

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime, speed = aircraft.speed, height = aircraft.GlobalPosition().y;
        Mach = speed / LevelInfo.GetSpeedOfSound(height);
        Flap = Mathf.MoveTowards(Flap, Fs9Domain.FlapsWanted(GearDown, speed), dt / 4f);
        bool grounded = aircraft.radarAlt < .8f;
        PackChute(grounded, dt);
        // Shutting the throttle in the air opens the brakes, as on the game's own jets; on approach they stay in.
        Brakes = Mathf.MoveTowards(Brakes, inputs.throttle <= 0f && aircraft.networked && !(GearDown && !grounded) ? 1f : 0f, dt);

        Push(height);
        foreach (LandingGear leg in legs)
            if (leg != null && leg.steering)
                leg.steeringLock = leg.compressionDistance > 0f && leg.foldAmount <= 0f ? Fs9Domain.NoseSteerLock(leg.groundSpeed) : 0f;
        if (!aircraft.LocalSim || speed < 5f) return;

        float pressure = .5f * aircraft.airDensity * speed * speed;
        Drag(engine, pressure * (Fs9Domain.WaveDragArea(Mach) + Brakes * Fs9Domain.AirbrakeArea), engine);
        Drag(tail, pressure * Chute * Fs9Domain.ChuteArea, tail);
        // Air blown over the flaps: a third more lift from the wing behind which they hang, and some drag.
        foreach (AeroPart flap in flaps)
        {
            if (flap == null || flap.IsDetached() || Flap <= 0f) continue;
            Rigidbody body = flap.rb != null ? flap.rb : aircraft.rb;
            body.AddForceAtPosition(pressure * Flap * (aircraft.transform.up * Fs9Domain.FlapLiftArea - body.linearVelocity.normalized * Fs9Domain.FlapDragArea),
                Fs9Domain.FlapLiftAhead * aircraft.transform.forward + flap.transform.position);
        }
    }

    private void Drag(AeroPart part, float newtons, AeroPart at)
    {
        if (newtons <= 0f || part == null || part.IsDetached()) return;
        Rigidbody body = part.rb != null ? part.rb : aircraft.rb;
        body.AddForceAtPosition(-newtons * body.linearVelocity.normalized, at.CenterOfMass != null ? at.CenterOfMass.position : at.transform.position);
    }

    // The game multiplies the thrust by a curve of height alone, which is flat here: the lapse of the real engine goes in as its full thrust.
    private void Push(float height)
    {
        if (jet == null || nozzle == null) return;
        float dry = Fs9Domain.DryThrust(Mach, height);
        jet.maxThrust = dry;
        float thin = dry / Fs9Domain.DryN;
        jet.fuelConsumptionMax = Fs9Domain.FuelDry * thin;
        jet.fuelConsumptionMin = Fs9Domain.FuelIdle * thin;
        JetNozzle.Afterburner burner = nozzle.afterburners[0];
        float gain = Fs9Domain.FullThrust(Mach, height) - dry;
        burner.thrust = gain / Mathf.Clamp(aircraft.airDensity, .4f, 1f); // the game thins it out again by itself
        burner.fuelConsumption = Fs9Domain.FuelReheat * gain / (Fs9Domain.ReheatN - Fs9Domain.DryN);
    }

    // One chute for each landing; it is packed again once the aircraft has been in the air for a while.
    private void PackChute(bool grounded, float dt)
    {
        flown = grounded ? 0f : flown + dt;
        if (flown > 5f) { landed = true; chuteUsed = false; }
        bool wanted = !chuteUsed && Fs9Domain.ChuteWanted(chuteOut, landed, grounded, inputs.throttle, aircraft.speed);
        if (chuteOut && !wanted) { chuteUsed = true; landed = false; }
        chuteOut = wanted;
        Chute = chuteOut ? Mathf.MoveTowards(Chute, 1f, dt / 1.2f) : 0f;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        bool gearDown = GearDown;
        Toward(Fs9Domain.Drive.PeriscopeUp, gearDown ? 1f : 0f, dt);
        Set(Fs9Domain.Drive.Throttle, inputs.throttle);
        Toward(Fs9Domain.Drive.Ramp, Fs9Domain.Ramp(Mach), dt * .5f);
        Toward(Fs9Domain.Drive.Aux, jet != null ? Fs9Domain.AuxDoor(aircraft.speed, jet.rpm / jet.maxRPM) : 0f, dt * 2f);
        Set(Fs9Domain.Drive.Flaps, Flap);
        Set(Fs9Domain.Drive.Airbrake, Brakes);
        Toward(Fs9Domain.Drive.Chute, chuteOut ? 1f : 0f, dt * 3f);
        Toward(Fs9Domain.Drive.Nozzle, jet != null ? Mathf.Clamp01((inputs.throttle - Fs9Domain.ReheatFrom) / (1f - Fs9Domain.ReheatFrom)) * jet.GetThrustRatio() : 0f, dt * 1.5f);
        for (int i = 0; i < surfaces.Count; i++)
        {
            ControlSurface surface = surfaces[i];
            if (surface == null || !surface.JobFields.IsCreated) continue;
            ref NuclearOption.Jobs.ControlSurfaceFields now = ref surface.JobFields.Ref();
            // The model's table counts turns the other way round.
            drives[surfaceDrive[i]] = Mathf.Clamp(-(now.currentPitch + now.currentRoll + now.currentYaw) / surfaceTravel[i], -1f, 1f);
        }
        rig.Apply(drives);
        ShowChute();

        bool stowed = aircraft.gearState == LandingGear.GearState.LockedRetracted && legs.TrueForAll(l => l == null || l.foldAmount > .98f);
        if (stowed == legsHidden) return;
        legsHidden = stowed;
        foreach (Renderer r in legArt)
            if (r != null) r.enabled = !stowed;
    }

    // The canopy trails downwind of the fin's foot and grows as it fills.
    private void ShowChute()
    {
        bool show = Chute > .02f;
        if (chute == null) return;
        if (chuteArt.Count > 0 && chuteArt[0].enabled != show)
            foreach (Renderer r in chuteArt) r.enabled = show;
        if (!show) return;
        float fill = Mathf.Lerp(.15f, 1f, Chute), sway = Mathf.Sin(Time.time * 3.1f) * 2.5f;
        chute.localScale = new Vector3(fill, fill, Mathf.Lerp(.5f, 1f, Chute));
        chute.rotation = aircraft.transform.rotation * Quaternion.Euler(sway * .6f, sway, 0f);
    }

    private void Set(Fs9Domain.Drive drive, float value) => drives[(int)drive] = value;

    private void Toward(Fs9Domain.Drive drive, float target, float step) =>
        drives[(int)drive] = Mathf.MoveTowards(drives[(int)drive], target, step);
}
