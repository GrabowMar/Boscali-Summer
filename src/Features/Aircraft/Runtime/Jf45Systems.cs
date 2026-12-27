using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What moves on the JF-45 beyond the game's own parts: the model's hinges copy the surfaces, legs and jets the game moves, the
/// flat nozzles open and turn, the foreplanes and the chute brake the landing run, the ladder folds away, and the radar size follows the
/// pylons and the bay.</summary>
internal sealed class Jf45Systems : MonoBehaviour, ICockpitGlassFeed
{
    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart front, tail, body;
    [SerializeField] private LandingGear nose, mainL, mainR;
    [SerializeField] private Turbojet[] jets;
    [SerializeField] private JetNozzle[] nozzles;
    [SerializeField] private Transform[] aims;                 // of the thrust, left and right
    [SerializeField] private Transform[] flaps;                // upper left, lower left, upper right, lower right
    [SerializeField] private Transform[] lifts, hinges;        // the frames the game turns, and the model's that copy them
    [SerializeField] private Transform[] canards;
    [SerializeField] private Transform[] links;                // pairs that look at each other
    [SerializeField] private Transform[] arms, axles, wheels;  // of the main legs
    [SerializeField] private Transform piston, wheelDoorL, wheelDoorR, launcherL, launcherR, ladder, ladderLow, chuteDoor, chuteCloth, throttle;
    [SerializeField] private Vector3 ladderUp;                 // way the lower half slides, in the ladder's own frame
    [SerializeField] private Renderer[] glow, legArt, pylons;  // pylons in pairs: inner, middle, outer
    [SerializeField] private Renderer pod;
    [SerializeField] private BayDoor[] bay;

    // Poses as modelled, taken before any of the game's own parts wakes up and moves them.
    [SerializeField] private Vector3[] linkUp;                 // side of each link that stays put, in its parent's frame
    [SerializeField] private Quaternion[] flapRest, canardRest, armRest;
    [SerializeField] private Vector3[] armReach, armAxis;      // in the frame of the leg's art
    [SerializeField] private Vector3 pistonRest, noseAxleRest, launcherRestL, launcherRestR, ladderLowRest;
    [SerializeField] private Quaternion pistonTurn, ladderRest, throttleRest;

    private Material[] glowMaterials;
    private Color glowColour;
    private ControlInputs inputs;
    private Jf45Domain.Chute chute;
    private float chuteOpen, doorOpen, canardDown, wheelDoors, ladderUpShare, radarChange, nextSlow;
    private bool legsHidden;

    internal bool ChuteOut => chute == Jf45Domain.Chute.Out;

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

    internal void BindEngines(Turbojet[] engines, JetNozzle[] exits, Transform[] thrust, Dictionary<string, Transform> nodes)
    {
        jets = engines;
        nozzles = exits;
        aims = thrust;
        flaps = new[] { nodes["FlapUp_L"], nodes["FlapLo_L"], nodes["FlapUp_R"], nodes["FlapLo_R"] };
        glow = new[] { nodes["ExhaustGlow_L"].GetComponent<Renderer>(), nodes["ExhaustGlow_R"].GetComponent<Renderer>() };
    }

    internal void BindStores(BayDoor[] doors, Renderer[] pylonArt)
    {
        bay = doors;
        pylons = pylonArt;
    }

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        front = parts["Fuselage_F"];
        tail = parts["Fuselage_A"];
        body = parts["Fuselage_M"];
        pod = nodes["ChinPod"].GetComponent<Renderer>();
        pod.enabled = false;
        canards = new[] { nodes["Canard_L"], nodes["Canard_R"] };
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
        wheelDoorL = Jf45Template.Seat(nodes["MainDoorIn_L"]);
        wheelDoorR = Jf45Template.Seat(nodes["MainDoorIn_R"]);
        chuteDoor = Jf45Template.Seat(nodes["ChuteDoor"]);
        launcherL = nodes["Launcher_L"];
        launcherR = nodes["Launcher_R"];
        throttle = nodes["Throttle"];
        ladder = nodes["Ladder"];
        ladderLow = nodes["LadderLow"];
        ladderUp = ladder.InverseTransformDirection(owner.transform.TransformDirection(new Vector3(.175f, .985f, 0f).normalized)) * Jf45Domain.LadderSlide;

        // The cloth is modelled where it streams; it opens out of the end of the tail boom.
        Transform streaming = nodes["BrakeChute"];
        chuteCloth = Fs76Template.Pivot("BrakeChute_Riser", tail.transform, owner.transform.TransformPoint(new Vector3(0f, .05f, -7.0f)), owner.transform.rotation);
        streaming.SetParent(chuteCloth, true);
        chuteCloth.gameObject.SetActive(false);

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
        Link("ChuteRam", "ChuteRamRod");
        foreach (string side in new[] { "_L", "_R" })
            foreach (string ram in new[] { "MainJack", "MainDamper", "BayRamF", "BayRamA", "VectorRamUp", "VectorRamLo" })
                Link(ram + side, ram + "Rod" + side);
        links = pairs.ToArray();
        linkUp = sides.ToArray();
        TakeRest();
    }

    private void TakeRest()
    {
        flapRest = Array.ConvertAll(flaps, t => t.localRotation);
        canardRest = Array.ConvertAll(canards, t => t.localRotation);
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
        ladderRest = ladder.localRotation;
        ladderLowRest = ladderLow.localPosition;
        throttleRest = throttle.localRotation;
    }

    // ---- live ----

    private void Awake()
    {
        inputs = aircraft.GetInputs();
        aircraft.onSetPhysicsLod += OnPhysicsMode;
        glowMaterials = Array.ConvertAll(glow, r => r.material);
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
            aircraft.rb.centerOfMass = aircraft.transform.InverseTransformPoint(body.CenterOfMass.position);
    }

    private static bool Lost(AeroPart part) => part == null || part.IsDetached();

    private bool Rolling => mainL != null && mainR != null && nose != null && aircraft.gearState == LandingGear.GearState.LockedExtended &&
        (mainL.compressionDistance > 0f || mainR.compressionDistance > 0f);

    private float BayOpen()
    {
        float open = 0f;
        foreach (BayDoor door in bay)
            if (door != null) open = Mathf.Max(open, door.openAmount);
        return open;
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime, speed = aircraft.speed;
        bool rolling = Rolling;
        if (nose != null)
            nose.steeringLock = nose.compressionDistance > 0f && nose.foldAmount <= 0f ? Jf45Domain.NoseSteerLock(nose.groundSpeed) : 0f;

        if (aircraft.networked && !Lost(tail))
            chute = Jf45Domain.NextChute(chute, rolling, aircraft.radarAlt, speed, inputs.throttle, inputs.brake);
        else chute = Jf45Domain.Chute.Packed;
        doorOpen = Mathf.MoveTowards(doorOpen, chute == Jf45Domain.Chute.Packed ? 0f : 1f, 4f * dt);
        chuteOpen = chute == Jf45Domain.Chute.Out ? Mathf.MoveTowards(chuteOpen, doorOpen, 1.2f * dt) : 0f;
        canardDown = Mathf.MoveTowards(canardDown, Jf45Domain.CanardsBrake(rolling, speed, inputs.throttle, inputs.brake) ? 1f : 0f, dt);

        float seen = Jf45Domain.RadarSize(PylonPairs(), BayOpen() > .05f) - Jf45Domain.RadarClean;
        if (Mathf.Abs(seen - radarChange) > 1e-5f)
        {
            aircraft.ModifyRCS(seen - radarChange);
            radarChange = seen;
        }

        if (!aircraft.LocalSim || (chuteOpen <= 0f && canardDown <= 0f)) return;
        Vector3 wind = -aircraft.rb.linearVelocity;
        float push = .6125f * wind.magnitude; // half the air's density at sea level, where it lands
        if (chuteOpen > 0f) tail.rb.AddForceAtPosition(wind * (push * Jf45Domain.ChuteDragArea * chuteOpen * chuteOpen), chuteCloth.position);
        if (canardDown > 0f && !Lost(front) && canards[0] != null && canards[1] != null)
            front.rb.AddForceAtPosition(wind * (push * Jf45Domain.CanardDragArea * canardDown), (canards[0].position + canards[1].position) * .5f);
    }

    /// <summary>What only this aircraft has, for its displays.</summary>
    public void Feed(GlassData data)
    {
        float open = BayOpen();
        if (open <= .01f) data.Row("BAY", "SHUT", GlassLevel.Normal);
        else if (open >= .99f) data.Row("BAY", "OPEN", GlassLevel.Caution);
        else data.Row("BAY", "MOVING", GlassLevel.Caution);

        if (Lost(tail)) data.Row("CHUTE", "LOST", GlassLevel.Warning);
        else if (chute == Jf45Domain.Chute.Out) data.Row("CHUTE", "OUT", GlassLevel.Caution);
        else if (chute == Jf45Domain.Chute.Cut) data.Row("CHUTE", "CUT OFF", GlassLevel.None);
        else data.Row("CHUTE", "PACKED", GlassLevel.Normal);

        data.Row("FOREPLANES", canardDown > .01f ? "BRAKING" : "FLYING", canardDown > .01f ? GlassLevel.Caution : GlassLevel.Normal);
        if (aims[0] != null) data.Row("NOZZLES", Mathf.DeltaAngle(0f, aims[0].localEulerAngles.x), "°");
        int pairs = PylonPairs();
        if (pairs == 0 && open <= .05f) data.Row("RADAR SIGHT", "LOW", GlassLevel.Normal);
        else data.Row("RADAR SIGHT", pairs == 0 ? "BAY OPEN" : "PYLONS ON", GlassLevel.Caution);
        data.Row("LADDER", ladderUpShare > .99f ? "STOWED" : "DOWN", ladderUpShare > .99f ? GlassLevel.Normal : GlassLevel.Caution);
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
        for (int i = 0; i < 2; i++)
            if (canards[i] != null) canards[i].localRotation = canardRest[i] * Quaternion.AngleAxis(Jf45Domain.CanardBrake * canardDown, Vector3.right);

        MoveJets();
        MoveLegs();

        float drop = Jf45Domain.LauncherDrop * BayOpen();
        launcherL.localPosition = launcherRestL + Vector3.down * drop;
        launcherR.localPosition = launcherRestR + Vector3.down * drop;
        if (chuteDoor != null) MoveChute();
        if (ladder != null) MoveLadder();

        for (int i = 0; i < links.Length; i += 2)
        {
            if (links[i] == null || links[i + 1] == null) continue; // a part of it went with the tail or a wing
            links[i].LookAt(links[i + 1], links[i].parent.TransformDirection(linkUp[i]));
            links[i + 1].LookAt(links[i], links[i + 1].parent.TransformDirection(linkUp[i + 1]));
        }
        if (Time.time < nextSlow) return;
        nextSlow = Time.time + .5f;
        if (pod != null) pod.enabled = PylonPairs() > 0;
    }

    private void MoveChute()
    {
        chuteDoor.localRotation = Quaternion.AngleAxis(-Jf45Domain.ChuteDoorDeg * doorOpen, Vector3.right);
        bool streaming = chuteOpen > .02f;
        if (chuteCloth.gameObject.activeSelf != streaming) chuteCloth.gameObject.SetActive(streaming);
        if (!streaming) return;
        float width = Mathf.Lerp(.12f, 1f, chuteOpen * chuteOpen), sway = Mathf.Sin(Time.time * 7f) * .012f;
        chuteCloth.localScale = new Vector3(width * (1f + sway), width * (1f - sway), Mathf.Lerp(.35f, 1f, chuteOpen));
        chuteCloth.localRotation = Quaternion.Euler(Mathf.Sin(Time.time * 3.1f) * 1.6f, Mathf.Sin(Time.time * 2.3f) * 2.2f, 0f);
    }

    // The boarding ladder is out while the aircraft stands with its engines off.
    private void MoveLadder()
    {
        bool boarding = !aircraft.Ignition && aircraft.speed < .5f && (!aircraft.networked || Rolling);
        Toward(ref ladderUpShare, boarding ? 0f : 1f, 2.5f);
        (float fold, float slide) = Jf45Domain.Ladder(ladderUpShare);
        ladder.localRotation = ladderRest * Quaternion.AngleAxis(-Jf45Domain.LadderFoldDeg * fold, Vector3.right);
        ladderLow.localPosition = ladderLowRest + ladderUp * slide;
        if (throttle != null) throttle.localRotation = throttleRest * Quaternion.Euler(Mathf.Lerp(-12f, 16f, inputs.throttle), 0f, 0f);
    }

    // The flaps follow the way the game turns the thrust, and open for the reheat.
    private void MoveJets()
    {
        for (int i = 0; i < 2; i++)
        {
            if (jets[i] == null || nozzles[i] == null || aims[i] == null || flaps[2 * i] == null) continue;
            float turn = Mathf.DeltaAngle(0f, aims[i].localEulerAngles.x), reheat = 0f;
            foreach (JetNozzle.Afterburner stage in nozzles[i].afterburners) reheat = Mathf.Max(reheat, stage.afterburnerAmount);
            float open = Jf45Domain.FlapOpenDeg * Mathf.Clamp01(reheat);
            flaps[2 * i].localRotation = flapRest[2 * i] * Quaternion.AngleAxis(turn + open, Vector3.right);
            flaps[2 * i + 1].localRotation = flapRest[2 * i + 1] * Quaternion.AngleAxis(turn - open, Vector3.right);
            float heat = jets[i].GetThrustRatio();
            glowMaterials[i].SetColor(ShaderIds.EmissionColor, glowColour * (heat * heat * .5f + reheat));
        }
    }

    private void MoveLegs()
    {
        LandingGear.GearState state = aircraft.gearState;
        bool moving = state == LandingGear.GearState.Extending || state == LandingGear.GearState.Retracting;
        Toward(ref wheelDoors, moving ? 1f : 0f, moving ? .4f : 1f);
        Quaternion wheelDoor = Quaternion.AngleAxis(-Jf45Domain.SlotDoorDeg * wheelDoors, Vector3.right);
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
