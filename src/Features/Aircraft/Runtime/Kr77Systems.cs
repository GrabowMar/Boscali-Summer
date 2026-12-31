using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Live kinematics and 6th-gen systems of the KR-77 Krechet:
///  - 3-position compression-lift folding wingtips (+90 deg shelter stow / 0 deg flat / -60 deg supersonic droop) with WOW interlocks;
///  - CFC-3 Coanda fluidic trim &amp; high-lift bleed, dynamic 3-tier RCS, and G-limit scheduling;
///  - 3D-TVC ceramic-matrix nozzle &amp; afterburner glow;
///  - Vektor-R clamshell thrust reversers, LEVCON landing airbrake dump &amp; high-AoA forebody vortex strakes;
///  - Peresvet-K door-first elevating dorsal laser &amp; twin DIRCM active IR-missile blinding + dorsal thermal radiator gills;
///  - Shtit-K 12-cell dorsal VLS doors &amp; tailboom stinger caps;
///  - Tuman-K Veil dispenser doors, 180 deg flip-flush IRST, gun shutter, aux blow-in doors, boarding ladder, IFR probe;
///  - Forward-retracting tricycle gear with 90 deg flat main wheel twist, sequence-closed transit doors, and all 17 LookAtConstraint actuators.
/// </summary>
internal sealed class Kr77Systems : MonoBehaviour, ICockpitGlassFeed
{
    private static readonly string[] ActuatorNames =
    {
        "levcon_act_L", "levcon_act_R",
        "bay_ventral_act_L", "bay_ventral_act_R",
        "side_bay_act_L", "side_bay_act_R",
        "ng_brace_act",
        "mg_act_L", "mg_act_R",
        "canopy_act",
        "tvc_pitch_act",
        "tip_fold_act_f_L", "tip_fold_act_f_R",
        "tip_fold_act_a_L", "tip_fold_act_a_R",
        "vtail_act_L", "vtail_act_R",
    };

    // Plain Unity fields survive prefab cloning cleanly.
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart body, cockpitPart, enginePart;
    [SerializeField] private LandingGear nose, mainL, mainR;
    [SerializeField] private Turbojet engine;
    [SerializeField] private JetNozzle nozzle;
    [SerializeField] private Transform thrustAim;

    // Wingtip fold pivots (art + lift normal copies) and control surface copies
    [SerializeField] private Transform[] tipFoldPivotsL, tipFoldPivotsR;
    [SerializeField] private Transform[] lifts, hinges;
    [SerializeField] private Transform[] levcons;
    [SerializeField] private Quaternion[] levconRest;

    // Propulsion, reverser & strakes
    [SerializeField] private Transform nozzlePetals, reverserTop, reverserBot, strakeL, strakeR;
    [SerializeField] private Renderer afterburnerGlow;
    [SerializeField] private GameObject landingLight;
    [SerializeField] private Quaternion nozzleRest, revTopRest, revBotRest, strakeLRest, strakeRRest;

    // Bays, 6th-gen defense & thermal louvers
    [SerializeField] private BayDoor[] ventralDoors, sideDoors;
    [SerializeField] private Transform sideTrapL, sideTrapR, irstTurret, gunShutter, veilDoorL, veilDoorR;
    [SerializeField] private Transform vlsDoorL, vlsDoorR, stingerCapL, stingerCapR;
    [SerializeField] private Transform peresvetDoorL, peresvetDoorR, peresvetTurret, dircmL, dircmR;
    [SerializeField] private Transform[] radGills;
    [SerializeField] private Transform auxDoorL, auxDoorR, ladder, ifrProbe;
    [SerializeField] private Transform throttle, pedalL, pedalR;
    [SerializeField] private Renderer[] pylons, legArt;

    // Gear transit doors & wheels
    [SerializeField] private Transform ngWheel, mgWheelL, mgWheelR;
    [SerializeField] private Transform[] transitDoors;
    [SerializeField] private float[] transitDoorDeg;
    [SerializeField] private Quaternion ngWheelRest, mgWheelLRest, mgWheelRRest;
    [SerializeField] private Vector3 ngWheelPosRest, mgWheelLPosRest, mgWheelRPosRest;
    [SerializeField] private Vector3 noseAxleRest, mainLAxleRest, mainRAxleRest;

    // 17 LookAtConstraint actuator pairs
    [SerializeField] private Transform[] actPivots, actTargets;
    [SerializeField] private Vector3[] actUp;

    // Rest poses captured at template time
    [SerializeField] private Vector3 sideTrapLRest, sideTrapRRest, gunShutterRest, veilLRest, veilRRest, peresvetRest, ifrRest;
    [SerializeField] private Quaternion irstRest, vlsLRest, vlsRRest, stingerLRest, stingerRRest;
    [SerializeField] private Quaternion peresvetDoorLRest, peresvetDoorRRest, auxLRest, auxRRest, ladderRest;
    [SerializeField] private Quaternion throttleRest, pedalLRest, pedalRRest;
    [SerializeField] private Quaternion[] radGillRest;

    // Live runtime state
    private ControlInputs inputs;
    private ControlsFilter.FlyByWire fbw;
    private FlareEjector flareEjector;
    private Material abMaterial;
    private Color abBaseEmission;
    private LineRenderer laserBeam;
    private Material laserMaterial;
    private readonly HashSet<int> blinded = new();
    private readonly Dictionary<int, float> laseTimers = new(8);

    private Kr77Domain.WingtipMode? manualWingtip;
    private Kr77Domain.WingtipMode targetWingtip = Kr77Domain.WingtipMode.Flat;
    private Kr77Domain.LaserState laserState = new(1f, false, false, "READY");
    private float tipFold;           // -1 stow, 0 flat, +1 droop
    private float coanda01;
    private float reverser01;
    private float levconDump01;
    private float strakes01;
    private float peresvet01;
    private float radGills01;
    private float vls01;
    private float irstFlush01;
    private float auxDoors01;
    private float ladderStow01 = 1f;
    private float gunShutter01;
    private float veilDoor01;
    private float ifr01;
    private float transitDoor01;
    private float radarChange;
    private float liveRcs = Kr77Domain.RcsFlat;
    private float veilTimer;
    private float gunTimer;
    private int lastFlareAmmo = -1;
    private int defeatedCount;
    private bool peresvetEnabled = true;
    private bool forcePeresvetOpen;
    private bool forceVlsOpen;
    private bool forceReverser;
    private bool forceIfrOpen;
    private bool legsHidden;

    // ---- public inspection properties (SimHooks / CockpitGlass) ----

    internal float TipFold => tipFold;
    internal float TipFoldDeg => Kr77Domain.TipFoldAngleDeg(tipFold);
    internal float Coanda01 => coanda01;
    internal float Reverser01 => reverser01;
    internal float Peresvet01 => peresvet01;
    internal float RadGills01 => radGills01;
    internal float Vls01 => vls01;
    internal float LiveRcs => liveRcs;
    internal float LaserCharge01 => laserState.Charge01;
    internal int DefeatedCount => defeatedCount;
    internal bool ManualWingtip => manualWingtip.HasValue;

    internal void ToggleWingtipMode()
    {
        if (Rolling)
        {
            manualWingtip = manualWingtip == Kr77Domain.WingtipMode.Stow
                ? Kr77Domain.WingtipMode.Flat
                : Kr77Domain.WingtipMode.Stow;
        }
        else
        {
            manualWingtip = targetWingtip == Kr77Domain.WingtipMode.Droop
                ? Kr77Domain.WingtipMode.Flat
                : Kr77Domain.WingtipMode.Droop;
        }
    }

    internal void SetWingtipOverride(Kr77Domain.WingtipMode? mode) => manualWingtip = mode;
    internal void SetPeresvetForced(bool open) => forcePeresvetOpen = open;
    internal void SetVlsForced(bool open) => forceVlsOpen = open;
    internal void SetReverserForced(bool open) => forceReverser = open;
    internal void SetIfrForced(bool open) => forceIfrOpen = open;
    internal void TriggerGunShutter() => gunTimer = 0.25f;

    // ---- template-time binding ----

    internal void BindFoldPivots(List<Transform> leftPivots, List<Transform> rightPivots)
    {
        tipFoldPivotsL = leftPivots.ToArray();
        tipFoldPivotsR = rightPivots.ToArray();
    }

    internal void BindGear(Transform root, LandingGear noseLeg, LandingGear left, LandingGear right,
        Transform noseWheelPivot, Transform mainLWheelPivot, Transform mainRWheelPivot, Dictionary<string, Transform> nodes)
    {
        nose = noseLeg;
        mainL = left;
        mainR = right;
        ngWheel = noseWheelPivot;
        mgWheelL = mainLWheelPivot;
        mgWheelR = mainRWheelPivot;

        // Transit-only doors (parked_closed in rig.json): stay flush when parked AND when retracted; open during gear cycle.
        var doorSpec = new (string name, float zDeg)[]
        {
            ("NG_DoorFwd_L", -Kr77Domain.NoseDoorDeg),
            ("NG_DoorFwd_R", Kr77Domain.NoseDoorDeg),
            ("MG_Door_Out_L", -Kr77Domain.MainDoorOutDeg),
            ("MG_Door_Out_R", Kr77Domain.MainDoorOutDeg),
            ("MG_DoorFwd_In_L", Kr77Domain.MainDoorInDeg),
            ("MG_DoorFwd_In_R", -Kr77Domain.MainDoorInDeg),
            ("MG_DoorFwd_Out_L", -Kr77Domain.MainDoorFwdOutDeg),
            ("MG_DoorFwd_Out_R", Kr77Domain.MainDoorFwdOutDeg),
        };
        var td = new List<Transform>(doorSpec.Length);
        var ta = new List<float>(doorSpec.Length);
        for (int i = 0; i < doorSpec.Length; i++)
        {
            if (!nodes.TryGetValue(doorSpec[i].name, out Transform d) || d == null) continue;
            td.Add(SeatRootAligned(d, root));
            ta.Add(doorSpec[i].zDeg);
        }
        transitDoors = td.ToArray();
        transitDoorDeg = ta.ToArray();

        var art = new List<Renderer>(16);
        foreach (LandingGear leg in new[] { noseLeg, left, right })
            foreach (Renderer r in leg.gearHinge.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.enabled && !(r is ParticleSystemRenderer)) art.Add(r);
        foreach (string extra in new[] { "NG_DragBrace_AFrame", "MG_SideStay_L", "MG_SideStay_R" })
            if (nodes.TryGetValue(extra, out Transform et) && et != null && et.TryGetComponent(out Renderer er)) art.Add(er);
        legArt = art.ToArray();
    }

    internal void BindLandingLight(GameObject lamp) => landingLight = lamp;

    internal void BindEngine(Transform root, Turbojet jet, JetNozzle exit, Transform aim, Dictionary<string, Transform> nodes)
    {
        engine = jet;
        nozzle = exit;
        thrustAim = aim;
        if (nodes.TryGetValue("Nozzle_CeramicPetals", out Transform np) && np != null)
            nozzlePetals = SeatRootAligned(np, root);
        if (nodes.TryGetValue("Afterburner_Glow", out Transform ab) && ab != null)
            afterburnerGlow = ab.GetComponent<Renderer>();
    }

    internal void BindStores(BayDoor[] ventral, BayDoor[] side, Renderer[] pylonArt)
    {
        ventralDoors = ventral;
        sideDoors = side;
        pylons = pylonArt;
    }

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        Transform root = owner.transform;
        body = parts["Fuselage_Centerbody"];
        cockpitPart = parts["Fuselage_Cockpit"];
        enginePart = parts[Kr77Domain.EnginePart];

        // Control surface copies
        var turned = new List<Transform>();
        var copies = new List<Transform>();
        foreach (AeroPart part in parts.Values)
        {
            if (!part.TryGetComponent(out ControlSurface surface)) continue;
            if (!nodes.TryGetValue(part.name, out Transform art) || art == null) continue;
            turned.Add(surface.visibleMesh.transform);
            copies.Add(art.parent);
        }
        lifts = turned.ToArray();
        hinges = copies.ToArray();

        levcons = new[]
        {
            nodes.TryGetValue("LEVCON_L", out Transform ll) ? ll : null,
            nodes.TryGetValue("LEVCON_R", out Transform lr) ? lr : null,
        };

        // Wrap root-aligned articulation pivots so every rest rotation starts cleanly at Quaternion.identity.
        Transform Seat(string key) => nodes.TryGetValue(key, out Transform t) && t != null ? SeatRootAligned(t, root) : null;
        Transform Raw(string key) => nodes.TryGetValue(key, out Transform t) ? t : null;

        reverserTop = Seat("Reverser_Top");
        reverserBot = Seat("Reverser_Bot");
        strakeL = Seat("ForebodyStrake_L");
        strakeR = Seat("ForebodyStrake_R");
        irstTurret = Seat("IRST_FlipTurret");
        vlsDoorL = Seat("VLS_Door_L");
        vlsDoorR = Seat("VLS_Door_R");
        stingerCapL = Seat("Stinger_Cap_L");
        stingerCapR = Seat("Stinger_Cap_R");
        peresvetDoorL = Seat("Peresvet_Door_L");
        peresvetDoorR = Seat("Peresvet_Door_R");
        auxDoorL = Seat("AuxBlowInDoor_L");
        auxDoorR = Seat("AuxBlowInDoor_R");
        ladder = Seat("BoardingLadder_L");

        var gills = new List<Transform>(6);
        foreach (string suf in new[] { "_L", "_R" })
            for (int i = 1; i <= 3; i++)
            {
                Transform g = Seat("RadGill_" + i + suf);
                if (g != null) gills.Add(g);
            }
        radGills = gills.ToArray();

        sideTrapL = Raw("SideBay_Trapeze_L");
        sideTrapR = Raw("SideBay_Trapeze_R");
        gunShutter = Raw("Gun_Shutter");
        veilDoorL = Raw("TumanK_VeilDoor_L");
        veilDoorR = Raw("TumanK_VeilDoor_R");
        peresvetTurret = Raw("Peresvet_Turret");
        dircmL = Raw("DIRCM_Mount_L");
        dircmR = Raw("DIRCM_Mount_R");
        ifrProbe = Raw("IFR_Probe_L");
        throttle = Raw("HOTAS_Throttle");
        pedalL = Raw("Pedal_L");
        pedalR = Raw("Pedal_R");

        BindActuators(root, nodes);
        CaptureRestPoses();
    }

    private static Transform SeatRootAligned(Transform node, Transform root)
    {
        Transform frame = Fs76Template.Pivot(node.name + "_Frame", node.parent, node.position, root.rotation);
        Transform pivot = Fs76Template.Pivot(node.name + "_Pivot", frame, node.position, frame.rotation);
        node.SetParent(pivot, true);
        return pivot;
    }

    // Wrap each of the 17 cylinder/rod meshes in a LookAt pivot aimed at its *_Target at rest pose (FBX-axis-agnostic).
    private void BindActuators(Transform root, Dictionary<string, Transform> nodes)
    {
        var pivots = new List<Transform>(ActuatorNames.Length * 2);
        var targets = new List<Transform>(ActuatorNames.Length * 2);
        var ups = new List<Vector3>(ActuatorNames.Length * 2);

        void BindOne(string meshName, string targetName)
        {
            if (!nodes.TryGetValue(meshName, out Transform mesh) || mesh == null) return;
            if (!nodes.TryGetValue(targetName, out Transform target) || target == null) return;
            Vector3 dir = target.position - mesh.position;
            if (dir.sqrMagnitude < 1e-8f) return;
            Vector3 refUp = Math.Abs(Vector3.Dot(dir.normalized, root.right)) < 0.92f ? root.right : root.up;
            Transform pivot = Fs76Template.Pivot(meshName + "_Aim", mesh.parent, mesh.position, Quaternion.LookRotation(dir, refUp));
            mesh.SetParent(pivot, true);
            pivots.Add(pivot);
            targets.Add(target);
            ups.Add(pivot.parent.InverseTransformDirection(refUp));
        }

        for (int i = 0; i < ActuatorNames.Length; i++)
        {
            string nm = ActuatorNames[i];
            BindOne(nm + "_cyl", nm + "_cyl_Target");
            BindOne(nm + "_rod", nm + "_rod_Target");
        }
        actPivots = pivots.ToArray();
        actTargets = targets.ToArray();
        actUp = ups.ToArray();
    }

    private void CaptureRestPoses()
    {
        levconRest = new Quaternion[levcons.Length];
        for (int i = 0; i < levcons.Length; i++) levconRest[i] = levcons[i] != null ? levcons[i].localRotation : Quaternion.identity;

        nozzleRest = nozzlePetals != null ? nozzlePetals.localRotation : Quaternion.identity;
        revTopRest = reverserTop != null ? reverserTop.localRotation : Quaternion.identity;
        revBotRest = reverserBot != null ? reverserBot.localRotation : Quaternion.identity;
        strakeLRest = strakeL != null ? strakeL.localRotation : Quaternion.identity;
        strakeRRest = strakeR != null ? strakeR.localRotation : Quaternion.identity;

        sideTrapLRest = sideTrapL != null ? sideTrapL.localPosition : Vector3.zero;
        sideTrapRRest = sideTrapR != null ? sideTrapR.localPosition : Vector3.zero;
        gunShutterRest = gunShutter != null ? gunShutter.localPosition : Vector3.zero;
        veilLRest = veilDoorL != null ? veilDoorL.localPosition : Vector3.zero;
        veilRRest = veilDoorR != null ? veilDoorR.localPosition : Vector3.zero;
        peresvetRest = peresvetTurret != null ? peresvetTurret.localPosition : Vector3.zero;
        ifrRest = ifrProbe != null ? ifrProbe.localPosition : Vector3.zero;

        irstRest = irstTurret != null ? irstTurret.localRotation : Quaternion.identity;
        vlsLRest = vlsDoorL != null ? vlsDoorL.localRotation : Quaternion.identity;
        vlsRRest = vlsDoorR != null ? vlsDoorR.localRotation : Quaternion.identity;
        stingerLRest = stingerCapL != null ? stingerCapL.localRotation : Quaternion.identity;
        stingerRRest = stingerCapR != null ? stingerCapR.localRotation : Quaternion.identity;
        peresvetDoorLRest = peresvetDoorL != null ? peresvetDoorL.localRotation : Quaternion.identity;
        peresvetDoorRRest = peresvetDoorR != null ? peresvetDoorR.localRotation : Quaternion.identity;
        auxLRest = auxDoorL != null ? auxDoorL.localRotation : Quaternion.identity;
        auxRRest = auxDoorR != null ? auxDoorR.localRotation : Quaternion.identity;
        ladderRest = ladder != null ? ladder.localRotation : Quaternion.identity;
        throttleRest = throttle != null ? throttle.localRotation : Quaternion.identity;
        pedalLRest = pedalL != null ? pedalL.localRotation : Quaternion.identity;
        pedalRRest = pedalR != null ? pedalR.localRotation : Quaternion.identity;

        radGillRest = new Quaternion[radGills.Length];
        for (int i = 0; i < radGills.Length; i++) radGillRest[i] = radGills[i] != null ? radGills[i].localRotation : Quaternion.identity;

        if (ngWheel != null) { ngWheelPosRest = ngWheel.localPosition; ngWheelRest = ngWheel.localRotation; }
        if (mgWheelL != null) { mgWheelLPosRest = mgWheelL.localPosition; mgWheelLRest = mgWheelL.localRotation; }
        if (mgWheelR != null) { mgWheelRPosRest = mgWheelR.localPosition; mgWheelRRest = mgWheelR.localRotation; }
        if (nose != null && nose.axle != null) noseAxleRest = nose.axle.localPosition;
        if (mainL != null && mainL.axle != null) mainLAxleRest = mainL.axle.localPosition;
        if (mainR != null && mainR.axle != null) mainRAxleRest = mainR.axle.localPosition;
    }

    // ---- live runtime ----

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        inputs = aircraft.GetInputs();
        ControlsFilter cf = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (cf != null) fbw = cf.flyByWire;
        flareEjector = aircraft.GetComponentInChildren<FlareEjector>(true);
        if (flareEjector != null) lastFlareAmmo = flareEjector.ammo;
        aircraft.onSetPhysicsLod += OnPhysicsMode;

        if (afterburnerGlow != null && afterburnerGlow.sharedMaterial != null)
        {
            abMaterial = afterburnerGlow.material;
            abBaseEmission = abMaterial.HasProperty(ShaderIds.EmissionColor)
                ? abMaterial.GetColor(ShaderIds.EmissionColor)
                : new Color(0.35f, 0.72f, 1.8f);
        }
        BuildLaserBeam();
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onSetPhysicsLod -= OnPhysicsMode;
        if (abMaterial != null) Destroy(abMaterial);
        if (laserMaterial != null) Destroy(laserMaterial);
        if (laserBeam != null) Destroy(laserBeam.gameObject);
    }

    private void OnDisable()
    {
        if (aircraft != null && radarChange != 0f) aircraft.ModifyRCS(-radarChange);
        radarChange = 0f;
        if (laserBeam != null) laserBeam.enabled = false;
        blinded.Clear();
        laseTimers.Clear();
    }

    private void OnPhysicsMode()
    {
        if (!aircraft.simplePhysics && body != null && body.CenterOfMass != null)
            aircraft.rb.centerOfMass = aircraft.transform.InverseTransformPoint(body.CenterOfMass.position);
    }

    private static bool Lost(AeroPart part) => part == null || part.IsDetached();

    private bool Rolling =>
        mainL != null && mainR != null && nose != null &&
        aircraft.gearState == LandingGear.GearState.LockedExtended &&
        (mainL.compressionDistance > 0f || mainR.compressionDistance > 0f);

    private int LoadedExternalPylons()
    {
        int count = 0;
        if (pylons != null)
        {
            for (int i = 0; i < pylons.Length; i++)
                if (pylons[i] != null && pylons[i].enabled) count++;
        }
        if (count > 0) return count;
        // Fallback: inspect Beast hardpoint sets directly even if pylon art nodes were absent.
        if (aircraft.loadout != null && aircraft.loadout.mounts != null)
        {
            if (aircraft.loadout.mounts.Count > Kr77Domain.InnerPylonSet && aircraft.loadout.mounts[Kr77Domain.InnerPylonSet].WeaponMount != null) count += 2;
            if (aircraft.loadout.mounts.Count > Kr77Domain.OuterPylonSet && aircraft.loadout.mounts[Kr77Domain.OuterPylonSet].WeaponMount != null) count += 2;
        }
        return count;
    }

    private static float MaxOpen(BayDoor[] doors)
    {
        float open = 0f;
        if (doors == null) return 0f;
        for (int i = 0; i < doors.Length; i++)
            if (doors[i] != null) open = Mathf.Max(open, doors[i].openAmount);
        return open;
    }

    private void FixedUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.fixedDeltaTime;
        float speed = aircraft.speed;
        bool rolling = Rolling;
        bool gearDown = aircraft.gearDeployed || aircraft.gearState != LandingGear.GearState.LockedRetracted;
        bool powered = !aircraft.disabled && aircraft.Ignition;
        float throttleCmd = inputs != null ? Mathf.Clamp01(inputs.throttle) : 0f;
        float brakeCmd = inputs != null ? Mathf.Clamp01(inputs.brake) : 0f;

        if (nose != null)
            nose.steeringLock = nose.compressionDistance > 0f && nose.foldAmount <= 0f ? Kr77Domain.NoseSteerLock(nose.groundSpeed) : 0f;

        float sound = LevelInfo.GetSpeedOfSound(aircraft.GlobalPosition().y);
        float mach = sound > 1f ? speed / sound : 0f;
        int extPylons = LoadedExternalPylons();

        // 1. 3-position folding wingtips (+90 stow / 0 flat / -60 droop)
        targetWingtip = Kr77Domain.ResolveWingtipTarget(
            targetWingtip, manualWingtip, rolling, gearDown, aircraft.Ignition, speed, mach, throttleCmd, extPylons);
        if (!rolling && manualWingtip == Kr77Domain.WingtipMode.Stow) manualWingtip = null;
        tipFold = Mathf.MoveTowards(tipFold, (float)targetWingtip, dt / Kr77Domain.TipFoldSeconds);

        // 2. Coanda fluidic trim & G-limit
        float loadG = AircraftReadout.LoadFactor(aircraft);
        float targetCoanda = Kr77Domain.ComputeCoandaBlend(tipFold, loadG, gearDown, speed, powered);
        coanda01 = Mathf.MoveTowards(coanda01, targetCoanda, 2.5f * dt);
        if (fbw != null) fbw.gLimitPositive = Kr77Domain.EffectiveGLimit(extPylons);

        // 3. Vektor-R thrust reverser & LEVCON airbrake dump
        bool revOn = (forceReverser || Kr77Domain.ReverserActive(rolling, speed, throttleCmd, brakeCmd)) && !Lost(enginePart);
        bool levBrake = Kr77Domain.LevconBrakeActive(rolling, speed, throttleCmd, brakeCmd);
        reverser01 = Mathf.MoveTowards(reverser01, revOn ? 1f : 0f, 3.2f * dt);
        levconDump01 = Mathf.MoveTowards(levconDump01, levBrake ? 1f : 0f, 2.5f * dt);

        // 4. Forebody vortex strakes (high-AoA subsonic dogfight)
        float alpha = AircraftReadout.AngleOfAttack(aircraft);
        strakes01 = Mathf.MoveTowards(strakes01, Kr77Domain.ForebodyStrakeTarget(rolling, mach, alpha, tipFold), 3.0f * dt);

        // 5. Peresvet-K dorsal laser + DIRCM active IR threat blinding
        float threatDist = Kr77Domain.PeresvetRangeM;
        Missile irThreat = powered && peresvetEnabled
            ? IrThreats.Nearest(aircraft, transform.position, Kr77Domain.PeresvetRangeM, blinded, out threatDist)
            : null;
        laserState = Kr77Domain.StepPeresvet(laserState.Charge01, laserState.Overheated, peresvetEnabled, irThreat != null, powered, dt);
        bool wantPeresvet = forcePeresvetOpen || laserState.Lasing || (irThreat != null && !laserState.Overheated);
        peresvet01 = Mathf.MoveTowards(peresvet01, wantPeresvet ? 1f : 0f, 2.2f * dt);
        UpdatePeresvetEngagement(irThreat, threatDist, dt);

        // 6. Shtit-K dorsal VLS doors & stinger caps (auto-arm on close-in missile warning or manual test)
        bool closeThreat = forceVlsOpen;
        if (!closeThreat && powered)
        {
            MissileWarning mw = aircraft.GetMissileWarningSystem();
            List<Missile> known = mw != null ? mw.knownMissiles : null;
            for (int i = 0; known != null && i < known.Count; i++)
                if (known[i] != null && !known[i].disabled && Vector3.Distance(known[i].transform.position, transform.position) < 3500f)
                { closeThreat = true; break; }
        }
        vls01 = Mathf.MoveTowards(vls01, closeThreat ? 1f : 0f, 2.4f * dt);

        // 7. Dorsal thermal radiator gills
        float ab01 = AfterburnerAmount();
        radGills01 = Mathf.MoveTowards(radGills01, Kr77Domain.ComputeRadGillTarget(laserState.Charge01, laserState.Lasing, ab01, speed), 1.6f * dt);

        // 8. 3-tier dynamic RCS (cancels closed internal-bay Hardpoint emptyRCS leak while preserving bay/gear/Beast bloom)
        bool anyBay = MaxOpen(ventralDoors) > 0.05f || MaxOpen(sideDoors) > 0.05f || vls01 > 0.05f || peresvet01 > 0.05f;
        liveRcs = Kr77Domain.ComputeRcs(tipFold, extPylons, anyBay, gearDown);
        float nativeRcs = aircraft.RCS - radarChange;
        float delta = liveRcs - nativeRcs;
        if (Mathf.Abs(delta - radarChange) > 1e-5f)
        {
            aircraft.ModifyRCS(delta - radarChange);
            radarChange = delta;
        }

        // 9. Tuman-K Veil dispenser door pulse on flare release
        if (flareEjector != null)
        {
            if (lastFlareAmmo >= 0 && flareEjector.ammo < lastFlareAmmo) veilTimer = 1.2f;
            lastFlareAmmo = flareEjector.ammo;
        }
        if (veilTimer > 0f) veilTimer = Mathf.Max(0f, veilTimer - dt);
        if (gunTimer > 0f) gunTimer = Mathf.Max(0f, gunTimer - dt);

        // 10. Aerodynamic & reverse-thrust forces (LocalSim only)
        if (!aircraft.LocalSim || aircraft.rb == null) return;
        Vector3 wind = -aircraft.rb.linearVelocity;
        float airspeed = wind.magnitude;
        if (reverser01 > 0.05f && rolling && !Lost(enginePart))
        {
            float revMag = Kr77Domain.ReverserForceN * reverser01 * Mathf.Clamp01(airspeed / 35f);
            aircraft.rb.AddForce(wind.normalized * revMag, ForceMode.Force);
        }
        if (levconDump01 > 0.05f && !Lost(cockpitPart) && airspeed > 5f)
        {
            float drag = 0.6125f * airspeed * Kr77Domain.LevconBrakeDragArea * levconDump01;
            aircraft.rb.AddForce(wind * drag, ForceMode.Force);
        }
        // Coanda high-lift circulation boost on approach (gentle extra lift at low landing speeds)
        if (coanda01 > 0.1f && gearDown && airspeed > 35f && airspeed < 110f && !rolling)
        {
            float q = 0.5f * 1.225f * airspeed * airspeed;
            aircraft.rb.AddForce(aircraft.transform.up * (q * 11.5f * coanda01 * 0.18f), ForceMode.Force);
        }
    }

    private float AfterburnerAmount()
    {
        float ab = 0f;
        if (nozzle != null && nozzle.afterburners != null)
            for (int i = 0; i < nozzle.afterburners.Length; i++)
                ab = Mathf.Max(ab, nozzle.afterburners[i].afterburnerAmount);
        return Mathf.Clamp01(ab);
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.deltaTime;

        // 1. Control surface copies (damped flush when Coanda stealth trim holds mechanical surfaces flat in -60 deg droop)
        float mechScale = tipFold > 0.70f ? (1f - coanda01 * 0.85f) : 1f;
        for (int i = 0; i < hinges.Length; i++)
        {
            if (hinges[i] == null || lifts[i] == null) continue;
            hinges[i].localRotation = Quaternion.Slerp(Quaternion.identity, lifts[i].localRotation, mechScale);
        }

        // LEVCON landing dump (-48 deg) blended smoothly over rest rotation
        for (int i = 0; i < levcons.Length; i++)
        {
            if (levcons[i] == null) continue;
            float side = i == 0 ? -1f : 1f;
            float dump = Kr77Domain.LevconBrakeDeg * levconDump01;
            if (Mathf.Abs(dump) > 0.05f)
            {
                float dih = Kr77Domain.LevconDihedralDeg * Mathf.Deg2Rad;
                Vector3 axis = new Vector3(Mathf.Cos(dih), side * Mathf.Sin(dih), 0f);
                levcons[i].localRotation = levconRest[i] * Quaternion.AngleAxis(-dump, axis);
            }
            else levcons[i].localRotation = levconRest[i];
        }

        // 2. 3-position wingtip fold (+90 stow / 0 flat / -60 droop)
        float foldDeg = Kr77Domain.TipFoldAngleDeg(tipFold);
        // Theorem: generator (side, 0, 0) +foldDeg -> Unity AngleAxis(side * foldDeg, +Z)
        Quaternion rotL = Quaternion.AngleAxis(-foldDeg, Vector3.forward);
        Quaternion rotR = Quaternion.AngleAxis(foldDeg, Vector3.forward);
        for (int i = 0; tipFoldPivotsL != null && i < tipFoldPivotsL.Length; i++)
            if (tipFoldPivotsL[i] != null) tipFoldPivotsL[i].localRotation = rotL;
        for (int i = 0; tipFoldPivotsR != null && i < tipFoldPivotsR.Length; i++)
            if (tipFoldPivotsR[i] != null) tipFoldPivotsR[i].localRotation = rotR;

        // 3. 3D-TVC ceramic nozzle & afterburner glow
        MovePropulsion();

        // 4. Vektor-R reverser buckets & forebody vortex strakes
        // Reverser: gen (0,1,0) +62 top / -62 bot -> Unity AngleAxis(-62 top / +62 bot, +X)
        if (reverserTop != null) reverserTop.localRotation = revTopRest * Quaternion.AngleAxis(-Kr77Domain.ReverserOpenDeg * reverser01, Vector3.right);
        if (reverserBot != null) reverserBot.localRotation = revBotRest * Quaternion.AngleAxis(Kr77Domain.ReverserOpenDeg * reverser01, Vector3.right);
        // Vortex strakes: gen (1,0,0) side * 72 -> Unity AngleAxis(side * 72, +Z)
        if (strakeL != null) strakeL.localRotation = strakeLRest * Quaternion.AngleAxis(-Kr77Domain.ForebodyStrakeDeg * strakes01, Vector3.forward);
        if (strakeR != null) strakeR.localRotation = strakeRRest * Quaternion.AngleAxis(Kr77Domain.ForebodyStrakeDeg * strakes01, Vector3.forward);

        // 5. Side bay 4-bar trapezes swing outboard 0.48 m with side bay door openAmount
        if (sideDoors != null && sideDoors.Length >= 2)
        {
            if (sideTrapL != null && sideDoors[0] != null)
                sideTrapL.localPosition = sideTrapLRest + sideTrapL.parent.InverseTransformVector(aircraft.transform.right * (-Kr77Domain.SideBaySwingM * sideDoors[0].openAmount));
            if (sideTrapR != null && sideDoors[1] != null)
                sideTrapR.localPosition = sideTrapRRest + sideTrapR.parent.InverseTransformVector(aircraft.transform.right * (Kr77Domain.SideBaySwingM * sideDoors[1].openAmount));
        }

        // 6. Peresvet-K door-first turret & Shtit-K VLS / stingers & thermal radiator gills
        (float pDoors, float pTurret) = Kr77Domain.PeresvetKinematics(peresvet01);
        // Peresvet & VLS dorsal doors: gen (1,0,0) -side * deg -> Unity AngleAxis(-side * deg, +Z)
        if (peresvetDoorL != null) peresvetDoorL.localRotation = peresvetDoorLRest * Quaternion.AngleAxis(Kr77Domain.PeresvetDoorDeg * pDoors, Vector3.forward);
        if (peresvetDoorR != null) peresvetDoorR.localRotation = peresvetDoorRRest * Quaternion.AngleAxis(-Kr77Domain.PeresvetDoorDeg * pDoors, Vector3.forward);
        if (peresvetTurret != null)
            peresvetTurret.localPosition = peresvetRest + peresvetTurret.parent.InverseTransformVector(aircraft.transform.up * (Kr77Domain.PeresvetStrokeM * pTurret));

        if (vlsDoorL != null) vlsDoorL.localRotation = vlsLRest * Quaternion.AngleAxis(Kr77Domain.VlsDoorOpenDeg * vls01, Vector3.forward);
        if (vlsDoorR != null) vlsDoorR.localRotation = vlsRRest * Quaternion.AngleAxis(-Kr77Domain.VlsDoorOpenDeg * vls01, Vector3.forward);
        // Stinger caps: gen (0,1,0) -95 deg -> Unity AngleAxis(+95 deg, +X)
        Quaternion stingerRot = Quaternion.AngleAxis(Kr77Domain.StingerCapOpenDeg * vls01, Vector3.right);
        if (stingerCapL != null) stingerCapL.localRotation = stingerLRest * stingerRot;
        if (stingerCapR != null) stingerCapR.localRotation = stingerRRest * stingerRot;

        // RadGills: gen (0,1,0) -36 deg -> Unity AngleAxis(+36 deg, +X)
        Quaternion gillRot = Quaternion.AngleAxis(Kr77Domain.RadGillOpenDeg * radGills01, Vector3.right);
        for (int i = 0; radGills != null && i < radGills.Length; i++)
            if (radGills[i] != null) radGills[i].localRotation = radGillRest[i] * gillRot;

        // 7. IRST 180 deg flip (flush RAM in drooped stealth supercruise, dome exposed otherwise), aux doors, gun shutter, Veil doors, ladder, cockpit HOTAS
        bool wantIrstFlush = tipFold > 0.70f;
        irstFlush01 = Mathf.MoveTowards(irstFlush01, wantIrstFlush ? 1f : 0f, dt / 0.6f);
        if (irstTurret != null) irstTurret.localRotation = irstRest * Quaternion.AngleAxis(-180f * irstFlush01, Vector3.right);

        float throttleCmd = inputs != null ? Mathf.Clamp01(inputs.throttle) : 0f;
        bool wantAux = aircraft.Ignition && aircraft.speed < 110f && (Rolling || throttleCmd > 0.6f);
        auxDoors01 = Mathf.MoveTowards(auxDoors01, wantAux ? 1f : 0f, 2.0f * dt);
        // Aux doors: gen (0,1,0) -34 deg -> Unity AngleAxis(+34 deg, +X)
        Quaternion auxRot = Quaternion.AngleAxis(Kr77Domain.AuxBlowInDoorDeg * auxDoors01, Vector3.right);
        if (auxDoorL != null) auxDoorL.localRotation = auxLRest * auxRot;
        if (auxDoorR != null) auxDoorR.localRotation = auxRRest * auxRot;

        gunShutter01 = Mathf.MoveTowards(gunShutter01, gunTimer > 0f ? 1f : 0f, 8.0f * dt);
        if (gunShutter != null)
            gunShutter.localPosition = gunShutterRest + gunShutter.parent.InverseTransformVector(aircraft.transform.right * (Kr77Domain.GunShutterSlideM * gunShutter01));

        veilDoor01 = Mathf.MoveTowards(veilDoor01, veilTimer > 0f ? 1f : 0f, 6.0f * dt);
        Vector3 veilShift = aircraft.transform.up * (Kr77Domain.VeilDoorDropM * veilDoor01);
        if (veilDoorL != null) veilDoorL.localPosition = veilLRest + veilDoorL.parent.InverseTransformVector(veilShift);
        if (veilDoorR != null) veilDoorR.localPosition = veilRRest + veilDoorR.parent.InverseTransformVector(veilShift);

        bool boarding = !aircraft.Ignition && aircraft.speed < 0.5f && (!aircraft.networked || Rolling);
        ladderStow01 = Mathf.MoveTowards(ladderStow01, boarding ? 0f : 1f, dt / 2.2f);
        // BoardingLadder_L: gen (1,0,0) -95 deg stow -> Unity AngleAxis(-95 deg, +Z)
        if (ladder != null) ladder.localRotation = ladderRest * Quaternion.AngleAxis(Kr77Domain.LadderStowDeg * ladderStow01, Vector3.forward);

        bool wantIfr = forceIfrOpen || WantSkywellRefuel();
        ifr01 = Mathf.MoveTowards(ifr01, wantIfr ? 1f : 0f, dt / 1.1f);
        if (ifrProbe != null)
            ifrProbe.localPosition = ifrRest + ifrProbe.parent.InverseTransformVector(aircraft.transform.forward * (Kr77Domain.IfrProbeExtendM * ifr01));

        if (throttle != null && inputs != null)
            throttle.localRotation = throttleRest * Quaternion.Euler(Mathf.Lerp(-12f, 16f, inputs.throttle), 0f, 0f);
        if (inputs != null)
        {
            float yawDeg = inputs.yaw * 10f;
            if (pedalL != null) pedalL.localRotation = pedalLRest * Quaternion.Euler(yawDeg, 0f, 0f);
            if (pedalR != null) pedalR.localRotation = pedalRRest * Quaternion.Euler(-yawDeg, 0f, 0f);
        }

        // 8. Landing gear wheels, flat twist, and sequence-closed transit doors
        MoveGear(dt);

        // 9. Update all 17 LookAtConstraint telescoping hydraulic actuators
        for (int i = 0; actPivots != null && i < actPivots.Length; i++)
        {
            if (actPivots[i] == null || actTargets[i] == null) continue;
            actPivots[i].LookAt(actTargets[i], actPivots[i].parent.TransformDirection(actUp[i]));
        }
    }

    private bool WantSkywellRefuel()
    {
        if (aircraft == null || !aircraft.Ignition || Rolling || tipFold > 0.5f || SkywellBoard.Views.Count == 0) return false;
        uint myId = aircraft.persistentID.Id;
        Vector3 myPos = aircraft.transform.position;
        foreach (SkywellView v in SkywellBoard.Views.Values)
        {
            if (v.State == TenderState.Stowed) continue;
            if (myId != 0u && v.Receiver == myId) return true;
            Aircraft tanker = SkywellBoard.Resolve(v.Tanker);
            if (tanker != null && tanker != aircraft && !tanker.disabled
                && (tanker.transform.position - myPos).sqrMagnitude < 250f * 250f)
                return true;
        }
        return false;
    }

    private void MovePropulsion()
    {
        if (nozzlePetals != null && thrustAim != null)
        {
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, thrustAim.localEulerAngles.x), -Kr77Domain.TvcPitchDeg, Kr77Domain.TvcPitchDeg);
            float yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, thrustAim.localEulerAngles.y), -Kr77Domain.TvcYawDeg, Kr77Domain.TvcYawDeg);
            nozzlePetals.localRotation = nozzleRest * Quaternion.Euler(pitch, yaw, 0f);
        }
        if (afterburnerGlow != null && engine != null)
        {
            float heat = Mathf.Clamp01(engine.GetThrustRatio());
            float ab = AfterburnerAmount();
            bool visible = aircraft.Ignition && (heat > 0.15f || ab > 0.02f);
            if (afterburnerGlow.enabled != visible) afterburnerGlow.enabled = visible;
            if (visible && abMaterial != null && abMaterial.HasProperty(ShaderIds.EmissionColor))
                abMaterial.SetColor(ShaderIds.EmissionColor, abBaseEmission * (heat * heat * 0.45f + ab * 1.4f));
        }
    }

    private void MoveGear(float dt)
    {
        LandingGear.GearState state = aircraft.gearState;
        bool moving = state == LandingGear.GearState.Extending || state == LandingGear.GearState.Retracting;
        transitDoor01 = Mathf.MoveTowards(transitDoor01, moving ? 1f : 0f, dt / (moving ? 0.45f : 0.85f));

        for (int i = 0; transitDoors != null && i < transitDoors.Length; i++)
            if (transitDoors[i] != null)
                transitDoors[i].localRotation = Quaternion.AngleAxis(transitDoorDeg[i] * transitDoor01, Vector3.forward);

        // Nose wheel follows suspension travel + steering yaw (smoothly returns to rest while folding)
        if (nose != null && ngWheel != null && nose.axle != null)
        {
            float free = 1f - Mathf.Clamp01(nose.foldAmount * 0.08f);
            Vector3 travel = nose.axle.parent.TransformVector(nose.axle.localPosition - noseAxleRest) * free;
            ngWheel.localPosition = ngWheelPosRest + ngWheel.parent.InverseTransformVector(travel);
            Quaternion steer = Quaternion.Euler(0f, nose.axle.localEulerAngles.y * free, 0f);
            ngWheel.localRotation = steer * ngWheelRest;
        }

        // Main wheels twist 90 deg flat about vertical oleo during forward retraction so they stow flush in MG_WELL.
        void UpdateMainWheel(LandingGear leg, Transform wheel, Vector3 restPos, Quaternion restRot, Vector3 axleRest, float side)
        {
            if (leg == null || wheel == null || leg.axle == null) return;
            float foldFrac = leg.foldDegrees > 1f ? Mathf.Clamp01(leg.foldAmount / leg.foldDegrees) : 0f;
            float free = 1f - Mathf.Clamp01(foldFrac * 6f);
            Vector3 travel = leg.axle.parent.TransformVector(leg.axle.localPosition - axleRest) * free;
            wheel.localPosition = restPos + wheel.parent.InverseTransformVector(travel);
            // Generator twist: (0,0,1) -side*90 -> Unity AngleAxis(side*90, +Y)
            wheel.localRotation = Quaternion.AngleAxis(side * Kr77Domain.MainWheelTwistDeg * foldFrac, Vector3.up) * restRot;
        }
        UpdateMainWheel(mainL, mgWheelL, mgWheelLPosRest, mgWheelLRest, mainLAxleRest, -1f);
        UpdateMainWheel(mainR, mgWheelR, mgWheelRPosRest, mgWheelRRest, mainRAxleRest, 1f);

        if (landingLight != null)
        {
            bool showLamp = state == LandingGear.GearState.LockedExtended;
            if (landingLight.activeSelf != showLamp) landingLight.SetActive(showLamp);
        }

        bool stowed = state == LandingGear.GearState.LockedRetracted && transitDoor01 < 0.01f;
        if (stowed == legsHidden) return;
        legsHidden = stowed;
        for (int i = 0; legArt != null && i < legArt.Length; i++)
            if (legArt[i] != null) legArt[i].enabled = !stowed;
    }

    private void UpdatePeresvetEngagement(Missile threat, float dist, float dt)
    {
        if (!laserState.Lasing || threat == null)
        {
            if (laserBeam != null && laserBeam.enabled) laserBeam.enabled = false;
            return;
        }

        Vector3 localThreat = transform.InverseTransformPoint(threat.transform.position);
        Transform emitter = localThreat.y >= -0.2f
            ? (peresvetTurret != null ? peresvetTurret : transform)
            : (localThreat.x < 0f && dircmL != null ? dircmL : dircmR != null ? dircmR : transform);

        if (laserBeam != null && !Application.isBatchMode && !GameManager.IsHeadless)
        {
            laserBeam.enabled = true;
            laserBeam.SetPosition(0, emitter.position);
            laserBeam.SetPosition(1, threat.transform.position);
            float pulse = 0.018f + 0.012f * Mathf.Abs(Mathf.Sin(Time.time * 58f));
            laserBeam.startWidth = pulse;
            laserBeam.endWidth = pulse * 1.4f;
        }

        int id = threat.GetInstanceID();
        laseTimers.TryGetValue(id, out float elapsed);
        elapsed += dt;
        laseTimers[id] = elapsed;

        bool simulatesMissile = threat.LocalSim || GameAccess.IsServer();
        try
        {
            if (IrThreats.IsIrSeeker(threat, out IRSeeker ir) && ir != null)
            {
                if (simulatesMissile && GameRefs.NativeCore.IrSeekerDazzleAmountRef != null)
                {
                    float added = Mathf.Lerp(145f, 40f, Mathf.InverseLerp(300f, Kr77Domain.PeresvetRangeM, dist)) * dt;
                    GameRefs.NativeCore.IrSeekerDazzleAmountRef(ir) += added;
                }
                if (elapsed >= Kr77Domain.PeresvetLaseBreakSeconds)
                {
                    if (simulatesMissile)
                    {
                        if (GameRefs.NativeCore.IrSeekerIRTargetRef != null) GameRefs.NativeCore.IrSeekerIRTargetRef(ir) = null;
                        if (GameRefs.NativeCore.IrSeekerLoseLockFn != null) GameRefs.NativeCore.IrSeekerLoseLockFn(ir);
                        else threat.SetTarget(null);
                    }
                    blinded.Add(id);
                    laseTimers.Remove(id);
                    defeatedCount++;
                }
            }
            else if (elapsed >= Kr77Domain.PeresvetLaseBreakSeconds)
            {
                if (simulatesMissile) threat.SetTarget(null);
                blinded.Add(id);
                laseTimers.Remove(id);
                defeatedCount++;
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Kr77.PeresvetLase", ex);
        }
    }

    private void BuildLaserBeam()
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) return;
        var go = new GameObject("KR77_PeresvetBeam");
        go.transform.SetParent(transform, false);
        laserBeam = go.AddComponent<LineRenderer>();
        laserBeam.positionCount = 2;
        laserBeam.useWorldSpace = true;
        laserBeam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        laserBeam.receiveShadows = false;
        laserMaterial = new Material(shader) { name = "KR77_PeresvetBeamMat" };
        Color col = new Color(0.38f, 0.92f, 1.0f, 0.90f);
        if (laserMaterial.HasProperty(ShaderIds.BaseColor)) laserMaterial.SetColor(ShaderIds.BaseColor, col);
        if (laserMaterial.HasProperty(ShaderIds.Color)) laserMaterial.SetColor(ShaderIds.Color, col);
        laserBeam.sharedMaterial = laserMaterial;
        laserBeam.startColor = col;
        laserBeam.endColor = new Color(0.85f, 0.98f, 1.0f, 0.55f);
        laserBeam.enabled = false;
    }

    /// <summary>Populates KR-77 CockpitGlass SYS rows and custom TIP &amp; DEF pages.</summary>
    public void Feed(GlassData data)
    {
        Kr77TipPage tip = data.Page<Kr77TipPage>();
        if (tip != null)
        {
            tip.TipFold = tipFold;
            tip.Coanda01 = coanda01;
            tip.LiveRcs = liveRcs;
            tip.LoadLimit = Kr77Domain.EffectiveGLimit(LoadedExternalPylons());
            tip.Reverser01 = reverser01;
            tip.Manual = manualWingtip.HasValue;
        }
        Kr77DefPage def = data.Page<Kr77DefPage>();
        if (def != null)
        {
            def.LaserCharge01 = laserState.Charge01;
            def.RadGills01 = radGills01;
            def.LaserActive = laserState.Lasing;
            def.LaserOverheated = laserState.Overheated;
            def.VlsOpen = vls01 > 0.1f;
            def.IrstUp = irstFlush01 < 0.5f;
            def.Defeated = defeatedCount;
        }

        string tipLabel = tipFold > 0.9f ? "DROOP -60" : tipFold < -0.9f ? "STOW +90" : Mathf.Abs(tipFold) < 0.08f ? "FLAT 0" : "MOVING";
        data.Row("WINGTIPS", tipLabel, tipFold > 0.9f ? GlassLevel.Normal : GlassLevel.None);
        data.Row("RCS", liveRcs, "M2", 4, liveRcs <= Kr77Domain.RcsFlat * 1.2f ? GlassLevel.Normal : GlassLevel.Caution);
        data.Row("COANDA", coanda01 * 100f, "%", 0, coanda01 > 0.1f ? GlassLevel.Normal : GlassLevel.None, coanda01);
        data.Row("PERESVET", laserState.StatusLabel, laserState.Lasing ? GlassLevel.Warning : laserState.Overheated ? GlassLevel.Caution : GlassLevel.Normal);
        data.Row("REVERSER", reverser01 > 0.1f ? "DEPLOYED" : "STOWED", reverser01 > 0.1f ? GlassLevel.Caution : GlassLevel.Normal);
        data.Row("BAY", MaxOpen(ventralDoors) > 0.05f || MaxOpen(sideDoors) > 0.05f ? "OPEN" : "SHUT",
            MaxOpen(ventralDoors) > 0.05f || MaxOpen(sideDoors) > 0.05f ? GlassLevel.Caution : GlassLevel.Normal);
    }
}
