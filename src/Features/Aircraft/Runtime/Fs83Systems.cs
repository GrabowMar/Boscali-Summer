using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What moves on the FS-83 beyond the game's own parts: the model's swept hinges copy the surfaces, the petal nozzles follow the
/// thrust, the legs slide, turn and fold into their wells, and the radar size follows the bay.</summary>
internal sealed class Fs83Systems : MonoBehaviour, ICockpitGlassFeed
{
    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart body;
    [SerializeField] private Fs83Legs legs;
    [SerializeField] private Fs83Drones drones;
    [SerializeField] private Turbojet[] jets;
    [SerializeField] private JetNozzle[] nozzles;
    [SerializeField] private Transform[] aims, petals;         // of the thrust and of the model, left and right
    [SerializeField] private Transform[] lifts, hinges;        // the frames the game turns, and the model's that copy them
    [SerializeField] private Transform throttle;
    [SerializeField] private Renderer[] glow, backMounts, dockLights;
    [SerializeField] private Transform[] blades, probes;       // left and right
    [SerializeField] private BayDoor[] bay;

    // Poses as modelled, taken before any of the game's own parts wakes up and moves them.
    [SerializeField] private Vector3[] bladeOut, bladeIn, probeIn, probeOut;
    [SerializeField] private Quaternion[] petalRest;
    [SerializeField] private Quaternion throttleRest;

    private Material[] glowMaterials;
    private Color glowColour;
    private ControlInputs inputs;
    private float radarChange;
    private float probe;
    private readonly float[] blade = new float[2];

    // ---- template time ----

    internal void BindGear(LandingGear noseLeg, LandingGear left, LandingGear right, Dictionary<string, Transform> nodes) =>
        legs = gameObject.AddComponent<Fs83Legs>().Bind(new[] { noseLeg, left, right }, nodes, Fs83Domain.NoseBraceDeg, Fs83Domain.MainBraceDeg, Fs83Domain.MainShrink);

    internal void BindEngines(Turbojet[] engines, JetNozzle[] exits, Transform[] thrust, Dictionary<string, Transform> nodes)
    {
        jets = engines;
        nozzles = exits;
        aims = thrust;
        petals = new[] { nodes["Nozzle_L"], nodes["Nozzle_R"] };
        glow = new[] { nodes["ExhaustGlow_L"].GetComponent<Renderer>(), nodes["ExhaustGlow_R"].GetComponent<Renderer>() };
    }

    internal void BindStores(BayDoor[] doors) => bay = doors;

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        body = parts["Fuselage_M"];
        throttle = nodes["Throttle"];
        drones = owner.GetComponent<Fs83Drones>();
        var mounts = new List<Renderer>();
        foreach (string mount in new[] { "BackMount_L", "BackMount_R" })
            foreach (Renderer art in nodes[mount].GetComponentsInChildren<Renderer>(true))
                if (!(art is ParticleSystemRenderer)) mounts.Add(art);
        backMounts = mounts.ToArray();
        dockLights = new Renderer[Fs83Drones.Docks];
        for (int i = 0; i < dockLights.Length; i++) dockLights[i] = nodes["DroneLight_" + i].GetComponent<Renderer>();
        blades = new[] { nodes["Blade_L"], nodes["Blade_R"] };
        probes = new[] { nodes["Probe_L"], nodes["Probe_R"] };
        bladeOut = Array.ConvertAll(blades, t => t.localPosition);
        probeIn = Array.ConvertAll(probes, t => t.localPosition);
        bladeIn = Slid(owner.transform, blades, Fs83Domain.BladeSlide);
        probeOut = Slid(owner.transform, probes, Fs83Domain.ProbeSlide);
        (lifts, hinges) = Hinges(parts, nodes);
        petalRest = Array.ConvertAll(petals, t => t.localRotation);
        throttleRest = throttle.localRotation;
    }

    /// <summary>The lift frames the game turns, and the model's hinges that copy them. Both stand canted: they turn from their rest, not from zero.</summary>
    internal static (Transform[] lifts, Transform[] hinges) Hinges(Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        var turned = new List<Transform>();
        var copies = new List<Transform>();
        foreach (AeroPart part in parts.Values)
        {
            if (!part.TryGetComponent(out ControlSurface surface)) continue;
            turned.Add(Jf45Template.Seat(surface.visibleMesh.transform));
            copies.Add(Jf45Template.Seat(nodes[part.name].parent));
        }
        return (turned.ToArray(), copies.ToArray());
    }

    internal static void CopyHinges(Transform[] lifts, Transform[] hinges)
    {
        for (int i = 0; i < hinges.Length; i++)
        {
            if (hinges[i] == null || lifts[i] == null) continue;
            float turn = Mathf.DeltaAngle(0f, lifts[i].localEulerAngles.x) * Fs83Domain.HingeGain;
            hinges[i].localRotation = Quaternion.AngleAxis(turn, Vector3.right);
        }
    }

    /// <summary>Where a left and a right piece stand after sliding by <paramref name="way"/>, which is that of the right one.</summary>
    internal static Vector3[] Slid(Transform root, Transform[] pair, (float x, float y, float z) way)
    {
        var to = new Vector3[2];
        for (int i = 0; i < 2; i++)
            to[i] = pair[i].parent.InverseTransformPoint(pair[i].position + root.TransformVector(new Vector3(i == 0 ? -way.x : way.x, way.y, way.z)));
        return to;
    }

    // ---- live ----

    private void Awake()
    {
        inputs = aircraft.GetInputs();
        aircraft.onSetPhysicsLod += OnPhysicsMode;
        glowMaterials = Array.ConvertAll(glow, r => r.material);
        glowColour = glowMaterials[0].GetColor(ShaderIds.EmissionColor);
        ShowBackMounts();
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onSetPhysicsLod -= OnPhysicsMode;
        if (glowMaterials == null) return;
        foreach (Material m in glowMaterials) Destroy(m);
    }

    private void OnDisable()
    {
        if (aircraft != null && radarChange != 0f) aircraft.ModifyRCS(-radarChange);
        radarChange = 0f;
    }

    // The game lets the hull meshes place the body's centre of mass whenever it takes the aircraft apart for full physics.
    private void OnPhysicsMode()
    {
        if (!aircraft.simplePhysics)
            aircraft.rb.centerOfMass = aircraft.transform.InverseTransformPoint(body.CenterOfMass.position);
    }

    private float BayOpen()
    {
        float open = 0f;
        foreach (BayDoor door in bay)
            if (door != null) open = Mathf.Max(open, door.openAmount);
        return open;
    }

    private void FixedUpdate()
    {
        legs.Steer(Fs83Domain.Wheelbase);

        float seen = BayOpen() > .05f ? Fs83Domain.RadarBay : 0f;
        if (Mathf.Abs(seen - radarChange) <= 1e-5f) return;
        aircraft.ModifyRCS(seen - radarChange);
        radarChange = seen;
    }

    /// <summary>What both engines do together: heat and reheat from none to full, newtons, and kilograms of fuel a second.</summary>
    internal (float heat, float reheat, float thrust, float fuel) Running()
    {
        float heat = 0f, reheat = 0f, thrust = 0f, fuel = 0f;
        for (int i = 0; i < 2; i++)
        {
            if (jets[i] == null || nozzles[i] == null) continue;
            float ratio = jets[i].GetThrustRatio();
            heat += ratio * .5f;
            reheat += nozzles[i].afterburners[0].afterburnerAmount * .5f;
            thrust += nozzles[i].totalThrust;
            fuel += Mathf.Lerp(jets[i].fuelConsumptionMin, jets[i].fuelConsumptionMax, ratio) + nozzles[i].GetFuelConsumption();
        }
        return (heat, reheat, thrust, fuel);
    }

    /// <summary>What only this aircraft has, for its displays.</summary>
    public void Feed(GlassData data)
    {
        float open = BayOpen();
        if (open <= .01f) data.Row("BAY", "SHUT", GlassLevel.Normal);
        else if (open >= .99f) data.Row("BAY", "OPEN", GlassLevel.Caution);
        else data.Row("BAY", "MOVING", GlassLevel.Caution);
        if (aims[0] != null) data.Row("NOZZLES", Mathf.DeltaAngle(0f, aims[0].localEulerAngles.x), "°");
        (string said, bool busy) = drones.Report();
        data.Row("DRONES", said, busy ? GlassLevel.Caution : GlassLevel.Normal);
        if (open <= .05f) data.Row("RADAR SIGHT", "LOW", GlassLevel.Normal);
        else data.Row("RADAR SIGHT", "BAY OPEN", GlassLevel.Caution);
    }

    private void LateUpdate()
    {
        CopyHinges(lifts, hinges);
        for (int i = 0; i < 2; i++)
        {
            if (jets[i] == null || nozzles[i] == null || aims[i] == null || petals[i] == null) continue;
            petals[i].localRotation = aims[i].localRotation * petalRest[i];
            float reheat = 0f, heat = jets[i].GetThrustRatio();
            foreach (JetNozzle.Afterburner stage in nozzles[i].afterburners) reheat = Mathf.Max(reheat, stage.afterburnerAmount);
            glowMaterials[i].SetColor(ShaderIds.EmissionColor, glowColour * (heat * heat * .5f + reheat));
        }
        if (throttle != null) throttle.localRotation = throttleRest * Quaternion.Euler(Mathf.Lerp(-12f, 16f, inputs.throttle), 0f, 0f);
        legs.Move(aircraft.gearState == LandingGear.GearState.LockedRetracted);
        MoveDockGear();
        for (int i = 0; i < dockLights.Length; i++)
            if (dockLights[i] != null) dockLights[i].forceRenderingOff = !(aircraft.Ignition && drones.Lit(i));
    }

    /// <summary>The struts for the drones on top stand only where such a pair was loaded.</summary>
    internal void ShowBackMounts()
    {
        foreach (Renderer r in backMounts)
            if (r != null) r.enabled = drones.BackFitted;
    }

    // A wing blade is in while a drone stands against that tip, and both probes reach out for the last metres of a docking.
    private void MoveDockGear()
    {
        probe = Mathf.MoveTowards(probe, drones.Docking ? 1f : 0f, Time.deltaTime);
        for (int i = 0; i < 2; i++)
        {
            blade[i] = Mathf.MoveTowards(blade[i], drones.TipTaken(i) ? 1f : 0f, Time.deltaTime);
            if (blades[i] != null) blades[i].localPosition = Vector3.Lerp(bladeOut[i], bladeIn[i], Mathf.SmoothStep(0f, 1f, blade[i]));
            if (probes[i] != null) probes[i].localPosition = Vector3.Lerp(probeIn[i], probeOut[i], Mathf.SmoothStep(0f, 1f, probe));
        }
    }
}
