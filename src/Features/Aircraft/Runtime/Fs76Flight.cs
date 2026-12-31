using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What is special about flying the FS-76: the fins fold flat or rise, the load limit and the radar size follow them, and the
/// model's joints copy the surfaces, legs and jets that the game moves.</summary>
internal sealed class Fs76Flight : MonoBehaviour
{
    private const float Report = 3f;

    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Fs76Rig rig;
    [SerializeField] private List<AeroPart> hulls = new();
    [SerializeField] private List<Vector3> hullExtents = new();
    [SerializeField] private List<Transform> folds = new();
    [SerializeField] private List<float> foldSides = new();
    [SerializeField] private List<ControlSurface> elevons = new(), tails = new(); // starboard, port
    [SerializeField] private List<LandingGear> legs = new();
    [SerializeField] private List<Renderer> legArt = new();
    [SerializeField] private Turbojet jetL, jetR;
    [SerializeField] private Renderer[] glow;
    [SerializeField] private BayDoor door;

    private readonly float[] drives = new float[(int)Fs76Domain.Drive.Count];
    private ControlInputs inputs;
    private ControlsFilter filter;
    private Rewired.Player player;
    private Material[] glowMaterials;
    private Color glowColour;
    private bool raised = true, legsHidden;
    private float sinceHardTurn = 1000f, axisBefore, lastToggle, radarChange;

    internal bool Manual { get; private set; }
    /// <summary>0 flat, 1 raised.</summary>
    internal float Fins { get; private set; } = 1f;
    internal float Door => door != null ? door.openAmount : 0f;
    internal bool Reflectors => drives[(int)Fs76Domain.Drive.Reflectors] > .5f;
    internal float RadarSize => Fs76Domain.RadarSize(Fins, Door, Reflectors);
    internal bool GearDown => aircraft.gearState != LandingGear.GearState.LockedRetracted;

    // ---- template time ----

    internal void AddHull(AeroPart part, Vector3 extents) { hulls.Add(part); hullExtents.Add(extents); }

    internal void AddFold(Transform frame, float side)
    {
        folds.Add(frame);
        foldSides.Add(side);
        frame.localRotation = Quaternion.AngleAxis(side * Fs76Domain.FinAngle(1f), Vector3.forward);
    }

    internal void AddSurface(ControlSurface surface, bool elevon, float side)
    {
        List<ControlSurface> list = elevon ? elevons : tails;
        if (side > 0f) list.Insert(0, surface); else list.Add(surface);
    }

    internal void AddLeg(LandingGear leg)
    {
        legs.Add(leg);
        foreach (Renderer r in leg.gearHinge.GetComponentsInChildren<Renderer>(true))
            if (r.enabled && !(r is ParticleSystemRenderer)) legArt.Add(r);
        foreach (GearPart jack in leg.movingParts)
            foreach (Renderer r in jack.transform.GetComponentsInChildren<Renderer>(true))
                if (r.enabled && !legArt.Contains(r)) legArt.Add(r);
    }

    internal void AddEngines(Turbojet left, Turbojet right, Renderer[] exhaust) { jetL = left; jetR = right; glow = exhaust; }

    internal void AddDoor(BayDoor value) => door = value;

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        rig = gameObject.AddComponent<Fs76Rig>();
        rig.Configure(Fs76Visuals.RigTable, nodes);
    }

    // ---- live ----

    private void Awake()
    {
        // The game does not save this and only fills it in from a collider on the part itself; these hulls sit one level down.
        // Left at zero, the lift job divides by it and drops every force on the part.
        for (int i = 0; i < hulls.Count; i++) hulls[i].collisionExtents = hullExtents[i];
        inputs = aircraft.GetInputs();
        filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        aircraft.onSetPhysicsLod += OnPhysicsMode;
        glowMaterials = new Material[glow.Length];
        for (int i = 0; i < glow.Length; i++) glowMaterials[i] = glow[i].material;
        glowColour = glowMaterials[0].GetColor(ShaderIds.EmissionColor);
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
            aircraft.rb.centerOfMass = aircraft.transform.InverseTransformPoint(aircraft.GetComponent<AeroPart>().CenterOfMass.position);
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        ChooseFins(dt);
        Fins = Mathf.MoveTowards(Fins, 1f - Mathf.Clamp01(inputs.customAxis1), dt / Fs76Domain.FoldSeconds);
        float angle = Fs76Domain.FinAngle(Fins);
        for (int i = 0; i < folds.Count; i++)
            if (folds[i] != null) folds[i].localRotation = Quaternion.AngleAxis(foldSides[i] * angle, Vector3.forward);
        // Flat fins cannot yaw: the same deflection would only roll.
        for (int i = 0; i < tails.Count; i++)
            if (tails[i] != null && tails[i].JobFields.IsCreated) tails[i].JobFields.Ref().yawRange = (i == 0 ? -15f : 15f) * Fins;
        if (aircraft.LocalSim && filter != null)
        {
            filter.flyByWire.SetGLimit(Fs76Domain.LoadLimit(Fins));
            // Flat fins leave nothing to hold the nose into the wind. On the ground this would swing the nose wheel at a standstill.
            filter.flyByWire.yawWeathervaning = aircraft.radarAlt > 1f ? Fs76Domain.Weathervane : 0f;
        }

        foreach (LandingGear leg in legs)
            if (leg != null && leg.steering)
                leg.steeringLock = leg.compressionDistance > 0f && leg.foldAmount <= 0f ? Fs76Domain.NoseSteerLock(leg.groundSpeed) : 0f;

        float change = RadarSize - Fs76Domain.RadarFlat;
        if (Mathf.Abs(change - radarChange) < 1e-6f) return;
        aircraft.ModifyRCS(change - radarChange);
        radarChange = change;
    }

    // Works like the game's swing wing: automatic until the pilot moves the axis, and automatic again once the pilot has set
    // what the automatic wants anyway. The axis itself is synced by the game: 0 fins up, 1 fins flat.
    private void ChooseFins(float dt)
    {
        if (!aircraft.networked) { inputs.customAxis1 = 0f; return; } // on show in the hangar
        if (!aircraft.LocalSim) return;
        float speed = aircraft.speed;
        Vector3 rates = aircraft.transform.InverseTransformDirection(aircraft.CockpitRB().angularVelocity);
        sinceHardTurn = Fs76Domain.HardTurn(rates.x, rates.z, speed) ? 0f : sinceHardTurn + dt;
        bool gearDown = aircraft.gearState != LandingGear.GearState.LockedRetracted && aircraft.gearState != LandingGear.GearState.Retracting;
        raised = Fs76Domain.FinsWanted(raised, aircraft.radarAlt < .5f, gearDown, speed, sinceHardTurn);

        if (aircraft.Player == null) Manual = false;
        else if (GameManager.IsLocalAircraft(aircraft)) ReadPilot();
        if (!Manual) inputs.customAxis1 = axisBefore = raised ? 0f : 1f;
    }

    private void ReadPilot()
    {
        player ??= Rewired.ReInput.players.GetPlayer(0);
        float now = Mathf.Clamp(player.GetAxisRaw("Custom Axis 1"), -1f, 1f);
        float step = Mathf.Abs(now - Mathf.Clamp(player.GetAxisRawPrev("Custom Axis 1"), -1f, 1f));
        bool moved = (step > 0f && step < .5f) || Mathf.Abs(now) > .5f ||
            (player.GetButton("Axis Modifier") && player.GetAxisRaw("Throttle") != 0f);
        bool changed = axisBefore != inputs.customAxis1;
        axisBefore = inputs.customAxis1;
        if (Time.timeSinceLevelLoad - lastToggle < 1f) return;
        if (!Manual && moved && changed) Switch(true, inputs.customAxis1 > .5f ? "Fins: held flat, 4 g limit" : "Fins: held up");
        else if (Manual && (raised ? inputs.customAxis1 < .02f : inputs.customAxis1 > .98f)) Switch(false, "Fins: automatic");
    }

    private void Switch(bool manual, string text)
    {
        Manual = manual;
        lastToggle = Time.timeSinceLevelLoad;
        SceneSingleton<AircraftActionsReport>.i.ReportText(text, Report);
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        bool gearDown = GearDown;
        Set(Fs76Domain.Drive.Fins, Fins);
        Toward(Fs76Domain.Drive.Needles, Fins > .5f ? 1f : 0f, dt);
        Toward(Fs76Domain.Drive.Reflectors, gearDown ? 1f : 0f, dt * .5f);
        Toward(Fs76Domain.Drive.GearLever, gearDown ? 1f : 0f, dt * 3f);
        Set(Fs76Domain.Drive.Throttle, inputs.throttle);
        Set(Fs76Domain.Drive.PedalR, inputs.yaw);
        Set(Fs76Domain.Drive.PedalL, -inputs.yaw);
        Pose(elevons, 0, Fs76Domain.Drive.ElevonR, Fs76Domain.Drive.SplitR);
        Pose(elevons, 1, Fs76Domain.Drive.ElevonL, Fs76Domain.Drive.SplitL);
        Pose(tails, 0, Fs76Domain.Drive.RuddervatorR, Fs76Domain.Drive.Count);
        Pose(tails, 1, Fs76Domain.Drive.RuddervatorL, Fs76Domain.Drive.Count);
        if (jetL != null && jetR != null)
        {
            Set(Fs76Domain.Drive.DeckL, -jetL.nozzleAngles.x / Fs76Domain.JetPitch);
            Set(Fs76Domain.Drive.DeckR, -jetR.nozzleAngles.x / Fs76Domain.JetPitch);
            Set(Fs76Domain.Drive.VanesL, -jetL.nozzleAngles.y / Fs76Domain.JetYaw);
            Set(Fs76Domain.Drive.VanesR, jetR.nozzleAngles.y / Fs76Domain.JetYaw);
        }
        rig.Apply(drives);

        for (int i = 0; i < glowMaterials.Length; i++)
        {
            Turbojet jet = i == 0 ? jetL : jetR;
            float heat = jet != null ? jet.GetThrustRatio() : 0f;
            glowMaterials[i].SetColor(ShaderIds.EmissionColor, glowColour * (heat * heat));
        }

        bool stowed = aircraft.gearState == LandingGear.GearState.LockedRetracted && legs.TrueForAll(l => l == null || l.foldAmount > .98f);
        if (stowed == legsHidden) return;
        legsHidden = stowed;
        foreach (Renderer r in legArt)
            if (r != null) r.enabled = !stowed;
    }

    private void Set(Fs76Domain.Drive drive, float value) => drives[(int)drive] = value;

    private void Toward(Fs76Domain.Drive drive, float target, float step) =>
        drives[(int)drive] = Mathf.MoveTowards(drives[(int)drive], target, step);

    // The game turns an invisible frame; the model's swept hinge copies the angle, which its table counts the other way round.
    private void Pose(List<ControlSurface> list, int index, Fs76Domain.Drive turn, Fs76Domain.Drive split)
    {
        ControlSurface surface = list[index];
        if (surface == null || !surface.JobFields.IsCreated) return;
        ref NuclearOption.Jobs.ControlSurfaceFields now = ref surface.JobFields.Ref();
        Set(turn, Mathf.Clamp(-(now.currentPitch + now.currentRoll + now.currentYaw) / Fs76Domain.SurfaceTravel, -1f, 1f));
        if (split != Fs76Domain.Drive.Count) Set(split, now.splitAmount / Fs76Domain.SplitTravel);
    }
}
