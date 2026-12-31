using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What moves on the KR-41 beyond the game's own parts: the model's hinges copy the surfaces and legs the game moves, the
/// launchers drop out of the bay, the rams follow, the jet pipe glows, and the radar size follows the pylons and the bays.</summary>
internal sealed class Kr41Systems : MonoBehaviour, ICockpitGlassFeed
{
    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart body;
    [SerializeField] private LandingGear nose, mainL, mainR;
    [SerializeField] private Turbojet jet;
    [SerializeField] private JetNozzle nozzle;
    [SerializeField] private Transform[] lifts, hinges;        // the frames the game turns, and the model's that copy them
    [SerializeField] private Transform[] links;                // pairs that look at each other
    [SerializeField] private Transform[] arms, axles, wheels;  // of the main legs
    [SerializeField] private Transform piston, wheelDoorL, wheelDoorR, launcherL, launcherR, throttle;
    [SerializeField] private Renderer glow;
    [SerializeField] private Renderer[] legArt, pylons;        // pylons in pairs: inner, outer
    [SerializeField] private BayDoor[] mainBay, sideBays;

    // Poses as modelled, taken before any of the game's own parts wakes up and moves them.
    [SerializeField] private Vector3[] linkUp;                 // side of each link that stays put, in its parent's frame
    [SerializeField] private Quaternion[] armRest;
    [SerializeField] private Vector3[] armReach, armAxis;      // in the frame of the leg's art
    [SerializeField] private Vector3 pistonRest, noseAxleRest, launcherRestL, launcherRestR, throttleRest;
    [SerializeField] private Quaternion pistonTurn;

    private Material glowMaterial;
    private Color glowColour;
    private ControlInputs inputs;
    private float wheelDoors, radarChange;
    private bool legsHidden;

    // ---- template time ----

    internal void BindGear(LandingGear noseLeg, LandingGear left, LandingGear right, Dictionary<string, Transform> nodes)
    {
        nose = noseLeg;
        mainL = left;
        mainR = right;
        piston = nodes["NosePiston"];
        arms = new[] { nodes["MainArm_L"], nodes["MainArm_R"] };
        axles = new[] { left.axle, right.axle };
        wheels = new[] { nodes["MainWheel_L"], nodes["MainWheel_R"] };
        var art = new List<Renderer>();
        foreach (LandingGear leg in new[] { noseLeg, left, right })
            foreach (Renderer r in leg.gearHinge.GetComponentsInChildren<Renderer>(true))
                if (r.enabled && !(r is ParticleSystemRenderer)) art.Add(r);
        foreach (string jack in new[] { "NoseJack", "MainJack_L", "MainJack_R" }) art.Add(nodes[jack].GetComponent<Renderer>());
        legArt = art.ToArray();
    }

    internal void BindEngine(Turbojet engine, JetNozzle exit, Dictionary<string, Transform> nodes)
    {
        jet = engine;
        nozzle = exit;
        glow = nodes["ExhaustGlow"].GetComponent<Renderer>();
    }

    internal void BindStores(BayDoor[] belly, BayDoor[] sides, Renderer[] pylonArt)
    {
        mainBay = belly;
        sideBays = sides;
        pylons = pylonArt;
    }

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        body = parts["Fuselage_M"];
        var turned = new List<Transform>();
        var copies = new List<Transform>();
        foreach (AeroPart part in parts.Values)
        {
            if (!part.TryGetComponent(out ControlSurface surface)) continue;
            turned.Add(surface.visibleMesh.transform);
            copies.Add(nodes[part.name].parent);
        }
        lifts = turned.ToArray();
        hinges = copies.ToArray();
        wheelDoorL = Kr41Template.Seat(nodes["MainDoorIn_L"]);
        wheelDoorR = Kr41Template.Seat(nodes["MainDoorIn_R"]);
        launcherL = nodes["Launcher_L"];
        launcherR = nodes["Launcher_R"];
        throttle = nodes["Throttle"];

        var pairs = new List<Transform>(32);
        var sides = new List<Vector3>(32);
        Vector3 right = owner.transform.right; // every ram's pins lie across the aircraft, or nearly so
        void Half(Transform art, Vector3 at)
        {
            Transform pivot = Fs76Template.Pivot(art.name + "_Aim", art.parent, art.position, Quaternion.LookRotation(at - art.position, right));
            art.SetParent(pivot, true);
            pairs.Add(pivot);
            sides.Add(pivot.parent.InverseTransformDirection(right));
        }
        void Link(string barrel, string rod)
        {
            Vector3 at = nodes[barrel].position, to = nodes[rod].position;
            Half(nodes[barrel], to);
            Half(nodes[rod], at);
        }
        Link("NoseJack", "NoseJackRod");
        Link("CanopyStrut", "CanopyStrutRod");
        Link("BrakeRam", "BrakeRamRod");
        foreach (string side in new[] { "_L", "_R" })
            foreach (string ram in new[] { "MainJack", "MainDamper", "BayRamF", "BayRamA" })
                Link(ram + side, ram + "Rod" + side);
        links = pairs.ToArray();
        linkUp = sides.ToArray();
        TakeRest();
    }

    private void TakeRest()
    {
        armRest = Array.ConvertAll(arms, t => t.localRotation);
        armReach = new Vector3[2];
        armAxis = new Vector3[2];
        for (int i = 0; i < 2; i++)
        {
            armReach[i] = arms[i].parent.InverseTransformVector(wheels[i].position - arms[i].position);
            armAxis[i] = armRest[i] * Vector3.right;
        }
        pistonRest = piston.localPosition;
        pistonTurn = piston.localRotation;
        noseAxleRest = nose.axle.localPosition;
        launcherRestL = launcherL.localPosition;
        launcherRestR = launcherR.localPosition;
        throttleRest = throttle.localPosition;
    }

    // ---- live ----

    private void Awake()
    {
        inputs = aircraft.GetInputs();
        aircraft.onSetPhysicsLod += OnPhysicsMode;
        glowMaterial = glow.material;
        glowColour = glowMaterial.GetColor(ShaderIds.EmissionColor);
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onSetPhysicsLod -= OnPhysicsMode;
        if (glowMaterial != null) Destroy(glowMaterial);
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

    private static float Open(BayDoor[] doors)
    {
        float open = 0f;
        foreach (BayDoor door in doors)
            if (door != null) open = Mathf.Max(open, door.openAmount);
        return open;
    }

    private bool BayOpen => Mathf.Max(Open(mainBay), Open(sideBays)) > .05f;

    private void FixedUpdate()
    {
        if (nose != null)
            nose.steeringLock = nose.compressionDistance > 0f && nose.foldAmount <= 0f ? Kr41Domain.NoseSteerLock(nose.groundSpeed) : 0f;

        float seen = Kr41Domain.RadarSize(PylonPairs(), BayOpen) - Kr41Domain.RadarClean;
        if (Mathf.Abs(seen - radarChange) <= 1e-5f) return;
        aircraft.ModifyRCS(seen - radarChange);
        radarChange = seen;
    }

    /// <summary>What only this aircraft has, for its displays.</summary>
    public void Feed(GlassData data)
    {
        Bay(data, "MAIN BAY", Open(mainBay));
        Bay(data, "SIDE BAYS", Open(sideBays));
        int pairs = PylonPairs();
        if (pairs == 0 && !BayOpen) data.Row("RADAR SIGHT", "LOW", GlassLevel.Normal);
        else data.Row("RADAR SIGHT", pairs == 0 ? "BAY OPEN" : "PYLONS ON", GlassLevel.Caution);
    }

    private static void Bay(GlassData data, string name, float open)
    {
        if (open <= .01f) data.Row(name, "SHUT", GlassLevel.Normal);
        else data.Row(name, open >= .99f ? "OPEN" : "MOVING", GlassLevel.Caution);
    }

    // A pair counts once its two pylons hang there; the game shows a pylon when something is loaded on it.
    private int PylonPairs()
    {
        int count = 0;
        for (int i = 0; i + 1 < pylons.Length; i += 2)
            if ((pylons[i] != null && pylons[i].enabled) || (pylons[i + 1] != null && pylons[i + 1].enabled)) count++;
        return count;
    }

    private void Toward(ref float value, float target, float seconds) =>
        value = Mathf.MoveTowards(value, target, Time.deltaTime / seconds);

    private void LateUpdate()
    {
        for (int i = 0; i < hinges.Length; i++)
            if (hinges[i] != null && lifts[i] != null) hinges[i].localRotation = lifts[i].localRotation;

        Glow();
        MoveLegs();

        float drop = Kr41Domain.LauncherDrop * Open(mainBay);
        launcherL.localPosition = launcherRestL + Vector3.down * drop;
        launcherR.localPosition = launcherRestR + Vector3.down * drop;
        if (throttle != null) throttle.localPosition = throttleRest + Vector3.forward * Mathf.Lerp(-.065f, .065f, inputs.throttle); // the scale beside it is as long

        for (int i = 0; i < links.Length; i += 2)
        {
            if (links[i] == null || links[i + 1] == null) continue; // a part of it went with the tail or a wing
            links[i].LookAt(links[i + 1], links[i].parent.TransformDirection(linkUp[i]));
            links[i + 1].LookAt(links[i], links[i + 1].parent.TransformDirection(linkUp[i + 1]));
        }
    }

    private void Glow()
    {
        if (jet == null || nozzle == null) return;
        float heat = jet.GetThrustRatio(), reheat = nozzle.afterburners[0].afterburnerAmount;
        glowMaterial.SetColor(ShaderIds.EmissionColor, glowColour * (heat * heat * .5f + reheat));
    }

    private void MoveLegs()
    {
        LandingGear.GearState state = aircraft.gearState;
        bool moving = state == LandingGear.GearState.Extending || state == LandingGear.GearState.Retracting;
        Toward(ref wheelDoors, moving ? 1f : 0f, moving ? .4f : 1f);
        Quaternion wheelDoor = Quaternion.AngleAxis(-Kr41Domain.SlotDoorDeg * wheelDoors, Vector3.right);
        wheelDoorL.localRotation = wheelDoor;
        wheelDoorR.localRotation = wheelDoor;

        // The game moves an axle up and down a straight line. The nose piston slides with it and turns to steer; a main wheel swings on its
        // arm instead. Folded, a leg goes back to the length it has in its well.
        if (nose != null)
        {
            float free = 1f - Mathf.Clamp01(nose.foldAmount * 6f);
            Vector3 travel = nose.axle.parent.TransformVector(nose.axle.localPosition - noseAxleRest) * free;
            piston.localPosition = pistonRest + piston.parent.InverseTransformVector(travel);
            Quaternion steer = nose.axle.parent.rotation * Quaternion.Euler(0f, nose.axle.localEulerAngles.y, 0f) * Quaternion.Inverse(nose.axle.parent.rotation);
            piston.localRotation = Quaternion.Inverse(piston.parent.rotation) * steer * piston.parent.rotation * pistonTurn;
        }
        for (int i = 0; i < 2; i++)
        {
            LandingGear leg = i == 0 ? mainL : mainR;
            if (leg == null) continue;
            Transform frame = arms[i].parent;
            Vector3 axis = armAxis[i], reach = Vector3.ProjectOnPlane(armReach[i], axis);
            Vector3 now = Vector3.ProjectOnPlane(frame.InverseTransformVector(axles[i].position - arms[i].position), axis);
            float swing = Vector3.SignedAngle(reach, now, axis) * (1f - Mathf.Clamp01(leg.foldAmount * 6f));
            arms[i].localRotation = Quaternion.AngleAxis(Mathf.Clamp(swing, -35f, 35f), axis) * armRest[i];
        }

        bool stowed = state == LandingGear.GearState.LockedRetracted && wheelDoors < .01f;
        if (stowed == legsHidden) return;
        legsHidden = stowed;
        foreach (Renderer r in legArt)
            if (r != null) r.enabled = !stowed;
    }
}
