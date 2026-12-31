using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

/// <summary>
/// Three-seat flight deck and belly arm-operator gondola setup for the SB-91 Needletail:
/// seats Captain, Co-Pilot, and elevated Deck Chief; wires tactical map on Screen_Map and
/// CockpitGlass on all flight-deck, chief, and gondola displays; animates the physical
/// 1:110 Ouija Deck_Board, glare-shield status lamps, Standby_Ball attitude sphere,
/// throttles, sweep/flap/gear levers, pedals, and sticks; provides 4 camera stations
/// and day/night cockpit lighting.
/// </summary>
internal static class Sb91Cockpit
{
    private const float StickPivotDrop = 0.03f;

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = AircraftCockpitUiKit.ResolvePart(nodes, "Fuselage_Fwd", "Fuselage_Box");
        if (cockpit == null || cockpitPart == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("SB-91 Needletail requires donor cockpit, Fuselage_Fwd AeroPart, and Pilot.");

        aircraft.cockpit = cockpitPart;
        if (!cockpit.transform.IsChildOf(cockpitPart.transform))
            cockpit.transform.SetParent(cockpitPart.transform, true);

        SeatCrew(aircraft, cockpitPart, nodes);

        if (nodes.TryGetValue("CamPoint", out Transform camPoint) && camPoint != null)
        {
            camPoint.rotation = aircraft.transform.rotation;
            aircraft.cockpitViewPoint = camPoint;
        }

        Renderer oldScreen = cockpit.tacScreenRender;
        Renderer tacRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Screen_Map");
        int cockpitLayer = oldScreen != null ? oldScreen.gameObject.layer : 21;
        if (oldScreen != null && tacRenderer != null && oldScreen.sharedMaterial != null)
        {
            tacRenderer.sharedMaterial = oldScreen.sharedMaterial;
            cockpit.tacScreenRender = tacRenderer;
        }
        cockpit.aircraft = aircraft;

        Sprite mapIcon = Sb91Visuals.LoadMapIcon();
        Sprite diagram = Sb91Visuals.LoadAirframeDiagram();
        if (diagram == null) diagram = Sb91Visuals.LoadStoresProfile();
        AircraftCockpitUiKit.RefitMapAndStatusDisplay(
            aircraft, parameters, mapIcon, diagram, "BS_SB91_StatusDisplay", setFriendlyHostile: true);

        BindControls(aircraft, cockpit, nodes);
        BindCanopy(aircraft, cockpitPart, nodes);
        ConfigureVisibility(aircraft, nodes, cockpitLayer);

        Sb91CockpitLights.Install(aircraft, cockpitPart, nodes, cockpitLayer);
        Sb91Views.Install(aircraft, nodes);
        aircraft.gameObject.AddComponent<Sb91FlightDeckAnimator>().Bind(aircraft, nodes);

        CockpitGlass.Install(aircraft, cockpitPart, nodes, Sb91Domain.JsonKey);
        aircraft.gameObject.AddComponent<Sb91GlassFeed>().Bind(aircraft);
    }

    private static void SeatCrew(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        Transform seat1 = AircraftCockpitUiKit.ResolveNode(nodes, "PilotSeat_1", "pilot");
        Transform seat2 = AircraftCockpitUiKit.ResolveNode(nodes, "PilotSeat_2", "pilot_R");
        Transform seat3 = AircraftCockpitUiKit.ResolveNode(nodes, "PilotSeat_3");
        if (seat1 == null) return;

        Pilot pilot1 = aircraft.pilots[0];
        if (pilot1 == null) return;

        Pilot EnsurePilot(int index, Transform seat, string name)
        {
            if (seat == null) return null;
            if (index < aircraft.pilots.Length && aircraft.pilots[index] != null) return aircraft.pilots[index];
            Pilot clone = Object.Instantiate(pilot1, pilot1.transform.parent, false);
            clone.name = name;
            return clone;
        }

        var crew = new List<Pilot>(3) { pilot1 };
        Pilot p2 = EnsurePilot(1, seat2, "pilot_Copilot");
        if (p2 != null) crew.Add(p2);
        Pilot p3 = EnsurePilot(2, seat3, "pilot_DeckChief");
        if (p3 != null) crew.Add(p3);

        for (int i = crew.Count; i < aircraft.pilots.Length; i++)
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = crew.ToArray();

        Transform[] anchors = { seat1, seat2, seat3 };
        for (int i = 0; i < crew.Count; i++)
        {
            Pilot member = crew[i];
            Transform anchor = i < anchors.Length ? anchors[i] : null;
            if (member == null || anchor == null) continue;

            foreach (Renderer r in member.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                bool isSeatShell = r.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isSeatShell) { r.enabled = false; r.forceRenderingOff = true; }
                else r.enabled = true;
            }
            member.transform.SetParent(anchor, false);
            member.transform.SetPositionAndRotation(anchor.position, aircraft.transform.rotation);
            member.aircraft = aircraft;
            member.unitPart = cockpitPart;
            if (member.pilotCollider != null) member.pilotCollider.enabled = true;
        }
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        var sticks = new List<Cockpit.Joystick>(3);
        if (nodes.TryGetValue("Stick_L", out Transform stickL) && stickL != null)
            sticks.Add(new Cockpit.Joystick { transform = AircraftCockpitUiKit.MotionPivot(stickL, aircraft, "SB91StickMotion_L", -aircraft.transform.up * StickPivotDrop), range = 12f });
        if (nodes.TryGetValue("Stick_R", out Transform stickR) && stickR != null)
            sticks.Add(new Cockpit.Joystick { transform = AircraftCockpitUiKit.MotionPivot(stickR, aircraft, "SB91StickMotion_R", -aircraft.transform.up * StickPivotDrop), range = 12f });
        if (sticks.Count > 0) cockpit.joysticks = sticks.ToArray();

        var throttles = new List<Cockpit.Throttle>(4);
        for (int i = 1; i <= 4; i++)
        {
            if (nodes.TryGetValue("Throttle_" + i, out Transform thr) && thr != null)
                throttles.Add(new Cockpit.Throttle { transform = AircraftCockpitUiKit.MotionPivot(thr, aircraft, "SB91ThrottleMotion_" + i, Vector3.zero), rotation = true, motion = false, range = 42f });
        }
        if (throttles.Count > 0) cockpit.throttles = throttles.ToArray();
    }

    private static void BindCanopy(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        Canopy[] donors = aircraft.GetComponentsInChildren<Canopy>(true);
        Canopy primary = donors.Length > 0 ? donors[0] : null;
        if (primary == null || !(cockpitPart is AeroPart aeroPart)) return;

        for (int i = 1; i < donors.Length; i++)
            if (donors[i] != null) Object.DestroyImmediate(donors[i]);

        Transform glass = AircraftCockpitUiKit.ResolveNode(nodes, "Canopy");
        if (glass == null) return;

        var hatchProxy = new GameObject("SB91_EjectionHatch") { layer = primary.gameObject.layer };
        hatchProxy.transform.SetParent(cockpitPart.transform, false);
        hatchProxy.transform.SetPositionAndRotation(glass.position + aircraft.transform.up * 0.40f, aircraft.transform.rotation);
        BoxCollider hatchBox = hatchProxy.AddComponent<BoxCollider>();
        hatchBox.center = Vector3.zero;
        hatchBox.size = new Vector3(2.80f, 0.30f, 2.20f);
        hatchBox.enabled = false;

        primary.transform.SetParent(hatchProxy.transform, false);
        primary.transform.localPosition = Vector3.zero;
        primary.transform.rotation = aircraft.transform.rotation;
        foreach (Renderer hidden in primary.GetComponentsInChildren<Renderer>(true))
            if (hidden != null) hidden.enabled = false;

        primary.ejectionTransform = hatchProxy.transform;
        primary.ejectionCollider = hatchBox;
        primary.attachedPart = aeroPart;
        primary.canopyHinges = Array.Empty<Canopy.CanopyHinge>();

        var glassRenderers = new List<Renderer>(2);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy", glassRenderers);
        primary.glassRenderers = glassRenderers.ToArray();
        aircraft.canopies = new[] { primary };
    }

    private static void ConfigureVisibility(Aircraft aircraft, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        var inside = new List<Renderer>(128);
        var insideSet = new HashSet<Renderer>();
        void AddTree(string rootName)
        {
            if (!nodes.TryGetValue(rootName, out Transform root) || root == null) return;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                bool isPilot = false;
                if (aircraft.pilots != null)
                    for (int i = 0; i < aircraft.pilots.Length; i++)
                        if (aircraft.pilots[i] != null && r.transform.IsChildOf(aircraft.pilots[i].transform)) { isPilot = true; break; }
                if (!isPilot && insideSet.Add(r)) inside.Add(r);
            }
        }

        AddTree("Cockpit_Shell");
        AddTree("Cockpit_Panel");
        AddTree("Cockpit_Desk");
        AddTree("Cockpit_Seats");
        AddTree("Cockpit_Overhead");
        AddTree("Deck_Board");
        AddTree("Gondola_In");

        for (int i = 0; i < inside.Count; i++)
        {
            inside[i].gameObject.layer = cockpitLayer;
            inside[i].shadowCastingMode = ShadowCastingMode.Off;
            inside[i].receiveShadows = false;
            inside[i].enabled = false;
        }

        // Hide outer gold canopy glass in cockpit view so displays & runway view stay crystal clear.
        var exterior = new List<Renderer>(2);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy", exterior);
        AircraftCockpitUiKit.AddRenderer(nodes, "Gondola_Glass", exterior);

        aircraft.cockpitRenderers = inside.ToArray();
        aircraft.exteriorRenderers = exterior.ToArray();
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }
}

/// <summary>Day/night flight deck and gondola lighting on the cockpit layer, pulsing red on missile warning.</summary>
internal sealed class Sb91CockpitLights : MonoBehaviour
{
    private static readonly Color PanelTint = new Color(0.96f, 0.72f, 0.44f);
    private static readonly Color DomeTint = new Color(0.86f, 0.92f, 1.0f);
    private static readonly Color AlarmTint = new Color(1.0f, 0.16f, 0.10f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Light[] domeLights = Array.Empty<Light>();
    [SerializeField] private Light[] deskLights = Array.Empty<Light>();
    private bool lit;

    internal static void Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        var comp = aircraft.gameObject.AddComponent<Sb91CockpitLights>();
        comp.aircraft = aircraft;

        Light Make(string name, Transform anchor, Vector3 offset, Color col, float range, float intensity)
        {
            var go = new GameObject(name) { layer = cockpitLayer };
            go.transform.SetParent(cockpitPart.transform, false);
            go.transform.position = anchor.position + aircraft.transform.TransformDirection(offset);
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = col;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << cockpitLayer;
            l.enabled = false;
            return l;
        }

        var domes = new List<Light>(3);
        var desks = new List<Light>(3);
        if (nodes.TryGetValue("CamPoint", out Transform cp) && cp != null)
        {
            desks.Add(Make("SB91Desk_L", cp, new Vector3(0.08f, -0.32f, 0.35f), PanelTint, 1.8f, 0.24f));
            domes.Add(Make("SB91Dome_Fwd", cp, new Vector3(0.58f, 0.65f, -0.10f), DomeTint, 5.2f, 0.75f));
        }
        if (nodes.TryGetValue("CamPoint_2", out Transform c2) && c2 != null)
            desks.Add(Make("SB91Desk_R", c2, new Vector3(-0.08f, -0.32f, 0.35f), PanelTint, 1.8f, 0.24f));
        if (nodes.TryGetValue("CamPoint_Chief", out Transform cc) && cc != null)
            domes.Add(Make("SB91Dome_Chief", cc, new Vector3(0f, 0.70f, 0.15f), DomeTint, 4.5f, 0.65f));
        if (nodes.TryGetValue("OperatorEye", out Transform oe) && oe != null)
            desks.Add(Make("SB91Dome_Gondola", oe, new Vector3(0f, 0.35f, -0.30f), PanelTint, 2.8f, 0.38f));

        comp.domeLights = domes.ToArray();
        comp.deskLights = desks.ToArray();
    }

    private void LateUpdate()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool inside = cam != null && cam.followingUnit == aircraft && CameraStateManager.cameraMode == CameraMode.cockpit;
        if (inside != lit)
        {
            lit = inside;
            for (int i = 0; i < domeLights.Length; i++) if (domeLights[i] != null) domeLights[i].enabled = lit;
            for (int i = 0; i < deskLights.Length; i++) if (deskLights[i] != null) deskLights[i].enabled = lit;
        }
        if (!lit) return;

        float day = AircraftCockpitUiKit.Daylight();
        MissileWarning warn = aircraft.GetMissileWarningSystem();
        bool alert = warn != null && warn.knownMissiles != null && warn.knownMissiles.Count > 0;
        float pulse = alert ? 0.55f + 0.45f * Mathf.Sin(Time.time * 12f) : 1f;

        Color domeCol = alert ? Color.Lerp(DomeTint, AlarmTint, 0.60f * pulse) : DomeTint;
        float domeInt = Mathf.Lerp(0.45f, 0.85f, day);
        for (int i = 0; i < domeLights.Length; i++)
            if (domeLights[i] != null) { domeLights[i].color = domeCol; domeLights[i].intensity = domeInt; }

        Color deskCol = alert ? AlarmTint : PanelTint;
        float deskInt = Mathf.Lerp(0.42f, 0.16f, day) * pulse;
        for (int i = 0; i < deskLights.Length; i++)
            if (deskLights[i] != null) { deskLights[i].color = deskCol; deskLights[i].intensity = deskInt; }
    }
}

/// <summary>Multi-station views aboard SB-91: Captain, Co-Pilot, Deck Chief, and aft-looking Arm Operator Gondola.</summary>
internal sealed class Sb91Views : MonoBehaviour
{
    private const float Tap = 0.3f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform[] views = Array.Empty<Transform>();
    [SerializeField] private string[] labels = Array.Empty<string>();
    private int current;
    private float pressed;

    internal int CurrentIndex => current;
    internal int ViewCount => views.Length;
    internal string CurrentLabel => current >= 0 && current < labels.Length ? labels[current] : "";

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (views == null || views.Length == 0)
        {
            var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != null && !nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
            BindViews(nodes);
        }
    }

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var comp = aircraft.gameObject.AddComponent<Sb91Views>();
        comp.aircraft = aircraft;
        comp.BindViews(nodes);
    }

    private void BindViews(Dictionary<string, Transform> nodes)
    {
        var vList = new List<Transform>(4);
        var lList = new List<string>(4);
        void Add(string node, string label, bool extraStation, float yawOffsetDeg = 0f)
        {
            if (nodes.TryGetValue(node, out Transform t) && t != null)
            {
                t.rotation = aircraft.transform.rotation * Quaternion.Euler(0f, yawOffsetDeg, 0f);
                if (extraStation && t.GetComponent<CockpitSeatControls>() == null)
                    t.gameObject.AddComponent<CockpitSeatControls>().hasAuthoredBody = true;
                vList.Add(t);
                lList.Add(label);
            }
        }
        Add("CamPoint", "CAPTAIN", false);
        Add("CamPoint_2", "CO-PILOT", true);
        Add("CamPoint_Chief", "DECK CHIEF", true);
        Add("OperatorEye", "ARM GONDOLA", true, 180f);
        views = vList.ToArray();
        labels = lList.ToArray();
    }

    private void Update()
    {
        if (aircraft == null || views.Length <= 1) return;
        KeyCode key = MegaplaneSettings.Current != null ? MegaplaneSettings.Current.BridgeViewKey.Value : KeyCode.O;
        if (Input.GetKeyDown(key)) pressed = Free() ? Time.unscaledTime : 0f;
        else if (Input.GetKeyUp(key) && pressed > 0f && Time.unscaledTime - pressed < Tap && Free())
        {
            pressed = 0f;
            if (Take((current + 1) % views.Length) && SceneSingleton<AircraftActionsReport>.i != null)
                SceneSingleton<AircraftActionsReport>.i.ReportText("SB-91 STATION: " + labels[current], 2.5f);
        }
    }

    private bool Free() =>
        GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled && GameManager.flightControlsEnabled &&
        !InputFieldChecker.InsideInputField && !MapTool.QuickMapActive &&
        CameraStateManager.cameraMode == CameraMode.cockpit;

    internal bool Take(int index)
    {
        if (aircraft == null || views == null || index < 0 || index >= views.Length || views[index] == null) return false;
        current = index;
        aircraft.cockpitViewPoint = views[index];
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null && cam.cockpitState != null && CameraStateManager.cameraMode == CameraMode.cockpit)
        {
            cam.SwitchState(cam.cockpitState);
            return true;
        }
        return true;
    }
}

/// <summary>
/// Animates the physical 1:110 Ouija Deck_Board (Board_Wing_L/R, Board_Front/Rear/Drone_L/R slides,
/// berth & fuel lamps), glare-shield State_* lamps, Standby_Ball attitude sphere, Lever_Sweep,
/// Lever_Flap, Lever_Gear, Pedal_L/R, and Chief_Stick.
/// </summary>
internal sealed class Sb91FlightDeckAnimator : MonoBehaviour
{
    private static readonly Color LampGreen = new Color(0.14f, 0.96f, 0.34f);
    private static readonly Color LampAmber = new Color(1.00f, 0.62f, 0.08f);
    private static readonly Color LampRed = new Color(1.00f, 0.14f, 0.10f);
    private static readonly Color LampOff = new Color(0.06f, 0.07f, 0.07f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform standbyBall;
    [SerializeField] private Transform leverSweep;
    [SerializeField] private Transform leverFlap;
    [SerializeField] private Transform leverGear;
    [SerializeField] private Transform pedalL;
    [SerializeField] private Transform pedalR;
    [SerializeField] private Transform chiefStick;
    [SerializeField] private Transform boardWingL;
    [SerializeField] private Transform boardWingR;
    [SerializeField] private Transform[] boardModels = new Transform[Sb91Domain.TotalBerthCount];
    [SerializeField] private Renderer[] boardLamps = new Renderer[Sb91Domain.TotalBerthCount];
    [SerializeField] private Renderer[] stateLamps = new Renderer[6]; // Front, Rear, Drone_L, Drone_R, Arm_F, Arm_R
    [SerializeField] private Renderer[] fuelLampsF = new Renderer[5];
    [SerializeField] private Renderer[] fuelLampsR = new Renderer[5];

    private Sb91Systems systems;
    private Quaternion restBall, restSweep, restFlap, restGear, restPedalL, restPedalR, restChiefStick;
    private Quaternion restBoardWingL, restBoardWingR;
    private readonly Vector3[] restBoardPos = new Vector3[Sb91Domain.TotalBerthCount];
    private readonly float[] boardSlide01 = new float[Sb91Domain.TotalBerthCount];
    private MaterialPropertyBlock mpb;
    private float gearLeverPos;

    internal void Bind(Aircraft owner, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        Transform Get(string name) => nodes != null && nodes.TryGetValue(name, out Transform t) ? t : null;
        Renderer GetR(string name) => Get(name) is Transform t && t != null ? t.GetComponent<Renderer>() : null;

        standbyBall = Get("Standby_Ball");
        leverSweep = Get("Lever_Sweep");
        leverFlap = Get("Lever_Flap");
        leverGear = Get("Lever_Gear");
        pedalL = Get("Pedal_L");
        pedalR = Get("Pedal_R");
        chiefStick = Get("Chief_Stick");
        boardWingL = Get("Board_Wing_L");
        boardWingR = Get("Board_Wing_R");

        boardModels[0] = Get("Board_Front");
        boardModels[1] = Get("Board_Rear");
        boardModels[2] = Get("Board_Drone_L");
        boardModels[3] = Get("Board_Drone_R");

        boardLamps[0] = GetR("Board_Lamp_Front");
        boardLamps[1] = GetR("Board_Lamp_Rear");
        boardLamps[2] = GetR("Board_Lamp_Drone_L");
        boardLamps[3] = GetR("Board_Lamp_Drone_R");

        stateLamps[0] = GetR("State_Front");
        stateLamps[1] = GetR("State_Rear");
        stateLamps[2] = GetR("State_Drone_L");
        stateLamps[3] = GetR("State_Drone_R");
        stateLamps[4] = GetR("State_Arm_F");
        stateLamps[5] = GetR("State_Arm_R");

        for (int i = 0; i < 5; i++)
        {
            fuelLampsF[i] = GetR("Board_Fuel_F" + (i + 1));
            fuelLampsR[i] = GetR("Board_Fuel_R" + (i + 1));
        }
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        systems = GetComponent<Sb91Systems>();
        mpb = new MaterialPropertyBlock();

        if (standbyBall != null) restBall = standbyBall.localRotation;
        if (leverSweep != null) restSweep = leverSweep.localRotation;
        if (leverFlap != null) restFlap = leverFlap.localRotation;
        if (leverGear != null) restGear = leverGear.localRotation;
        if (pedalL != null) restPedalL = pedalL.localRotation;
        if (pedalR != null) restPedalR = pedalR.localRotation;
        if (chiefStick != null) restChiefStick = chiefStick.localRotation;
        if (boardWingL != null) restBoardWingL = boardWingL.localRotation;
        if (boardWingR != null) restBoardWingR = boardWingR.localRotation;
        for (int i = 0; i < boardModels.Length; i++)
            if (boardModels[i] != null) restBoardPos[i] = boardModels[i].localPosition;
    }

    private void LateUpdate()
    {
        if (aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.followingUnit != aircraft || CameraStateManager.cameraMode != CameraMode.cockpit) return;

        float dt = Time.deltaTime;
        ControlInputs inp = aircraft.GetInputs();
        float yaw = inp != null ? inp.yaw : 0f;

        // Real attitude sphere (Standby_Ball) stays level with the world horizon even if screens go dark.
        if (standbyBall != null)
        {
            Vector3 fwd = aircraft.transform.forward;
            float pitchDeg = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
            float rollDeg = Mathf.DeltaAngle(0f, aircraft.transform.eulerAngles.z);
            standbyBall.localRotation = restBall * Quaternion.Euler(pitchDeg, 0f, -rollDeg);
        }

        float sweepFrac = systems != null ? systems.SweepFrac : 0f;
        if (leverSweep != null)
            leverSweep.localRotation = restSweep * Quaternion.Euler(sweepFrac * 56f, 0f, 0f);

        float slats01 = systems != null ? systems.Slats01 : 0f;
        if (leverFlap != null)
            leverFlap.localRotation = restFlap * Quaternion.Euler(slats01 * 50f, 0f, 0f);

        float wantGear = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended ? 1f : 0f;
        gearLeverPos = Mathf.MoveTowards(gearLeverPos, wantGear, dt * 4f);
        if (leverGear != null)
            leverGear.localRotation = restGear * Quaternion.Euler(-gearLeverPos * 42f, 0f, 0f);

        if (pedalL != null) pedalL.localRotation = restPedalL * Quaternion.Euler(yaw * 14f, 0f, 0f);
        if (pedalR != null) pedalR.localRotation = restPedalR * Quaternion.Euler(-yaw * 14f, 0f, 0f);

        if (chiefStick != null && systems != null)
        {
            float armTilt = Mathf.Max(systems.Arm01(0), systems.Arm01(1)) * 10f;
            chiefStick.localRotation = restChiefStick * Quaternion.Euler(armTilt, 0f, 0f);
        }

        // Physical Deck_Board wings rotate in the board's plane matching real wing sweep.
        float wingDeg = sweepFrac * Sb91Domain.WingSweepDeltaDeg;
        if (boardWingL != null) boardWingL.localRotation = restBoardWingL * Quaternion.AngleAxis(-wingDeg, Vector3.up);
        if (boardWingR != null) boardWingR.localRotation = restBoardWingR * Quaternion.AngleAxis(+wingDeg, Vector3.up);

        // Slide the 4 little brass models along their board tracks between bay and outboard rail.
        if (systems != null)
        {
            for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
            {
                Sb91BerthState st = systems.BerthState(i);
                float target = st == Sb91BerthState.Airborne || st == Sb91BerthState.Empty ? 1f
                    : st == Sb91BerthState.Launching || st == Sb91BerthState.Recovering ? 0.55f : 0f;
                boardSlide01[i] = Mathf.MoveTowards(boardSlide01[i], target, dt * 1.4f);
                if (boardModels[i] != null)
                {
                    float dyWorld = (Sb91Domain.BoardSlotOutY[i] - Sb91Domain.BoardSlotInY[i]) * Sb91Domain.BoardScale * boardSlide01[i];
                    boardModels[i].localPosition = restBoardPos[i] + new Vector3(dyWorld, 0f, 0f);
                }

                Color lampCol = LampForBerth(st);
                SetLamp(boardLamps[i], lampCol);
                SetLamp(stateLamps[i], lampCol);
            }

            SetLamp(stateLamps[4], systems.Arm01(0) > 0.02f ? LampAmber : LampGreen);
            SetLamp(stateLamps[5], systems.Arm01(1) > 0.02f ? LampAmber : LampGreen);

            float fuelF = systems.BerthFuel01(0);
            float fuelR = systems.BerthFuel01(1);
            for (int k = 0; k < 5; k++)
            {
                float thresh = (k + 0.5f) / 5f;
                SetLamp(fuelLampsF[k], fuelF >= thresh ? (fuelF < 0.25f ? LampAmber : LampGreen) : LampOff);
                SetLamp(fuelLampsR[k], fuelR >= thresh ? (fuelR < 0.25f ? LampAmber : LampGreen) : LampOff);
            }
        }
    }

    private static Color LampForBerth(Sb91BerthState state) => state switch
    {
        Sb91BerthState.Ready => LampGreen,
        Sb91BerthState.Servicing or Sb91BerthState.Launching or Sb91BerthState.Recovering or Sb91BerthState.Stowing or Sb91BerthState.Boarding => LampAmber,
        Sb91BerthState.Airborne => LampRed,
        _ => LampOff,
    };

    private void SetLamp(Renderer r, Color col)
    {
        if (r == null) return;
        bool lit = col != LampOff;
        mpb.SetColor(ShaderIds.BaseColor, col);
        mpb.SetColor(ShaderIds.EmissionColor, lit ? col * 2.1f : Color.black);
        r.SetPropertyBlock(mpb);
    }
}

/// <summary>Feeds live Needletail carrier & airframe telemetry into CockpitGlass and auto-shows DECK when an arm deploys.</summary>
internal sealed class Sb91GlassFeed : MonoBehaviour, ICockpitGlassFeed
{
    [SerializeField] private Aircraft aircraft;
    private Sb91Systems systems;
    private CockpitGlass glass;
    private bool armWasOut;
    private string previousFlightPage;

    internal void Bind(Aircraft owner) => aircraft = owner;

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        systems = GetComponent<Sb91Systems>();
        glass = GetComponent<CockpitGlass>();
    }

    public void Feed(GlassData data)
    {
        if (aircraft == null || data == null) return;
        if (systems == null) systems = GetComponent<Sb91Systems>();
        if (glass == null) glass = GetComponent<CockpitGlass>();
        if (systems == null) return;

        bool armOut = systems.AnyArmOrLineOut;
        if (armOut && !armWasOut && glass != null)
        {
            string before = glass.Show("Screen_Flight", "DECK");
            if (before != null && before != "DECK") previousFlightPage = before;
        }
        else if (!armOut && armWasOut && glass != null && !string.IsNullOrEmpty(previousFlightPage))
        {
            glass.Show("Screen_Flight", previousFlightPage);
            previousFlightPage = null;
        }
        armWasOut = armOut;

        float sweepDeg = systems.SweepDeg;
        data.Row("SWEEP", sweepDeg, "\u00B0", 1, armOut && sweepDeg > 24.5f ? GlassLevel.Caution : GlassLevel.None, systems.SweepFrac);
        data.Row("INNER ENG", systems.InnerEnginesSleeping ? "ASLEEP" : "ACTIVE", systems.InnerEnginesSleeping ? GlassLevel.Normal : GlassLevel.None);
        data.Row("LASERS", systems.LaserStatusLabel, systems.LaserOverheated ? GlassLevel.Caution : systems.LaserLasing ? GlassLevel.Warning : GlassLevel.Normal);
        data.Row("RCS", systems.LiveRcs, "M2", 1);
        data.Row("BAY FWD", Sb91Systems.ShortLabel(systems.BerthState(0)), LevelFor(systems.BerthState(0)));
        data.Row("BAY AFT", Sb91Systems.ShortLabel(systems.BerthState(1)), LevelFor(systems.BerthState(1)));
        data.Row("DRONES", systems.DroneSummaryLabel, GlassLevel.None);

        if (systems.LaserLasing) data.Alert(GlassLevel.Warning, "LASER ENGAGED");
        if (systems.LaserOverheated) data.Alert(GlassLevel.Caution, "LASER COOLING");
        if (armOut && aircraft.speed < Sb91Domain.CatchSpeedNominalMinMs)
            data.Alert(GlassLevel.Caution, "CATCH SPD LOW");
        else if (armOut && aircraft.speed > Sb91Domain.CatchSpeedNominalMaxMs)
            data.Alert(GlassLevel.Caution, "CATCH SPD HIGH");

        Sb91DeckPage deck = data.Page<Sb91DeckPage>();
        if (deck != null)
        {
            deck.SweepDeg = sweepDeg;
            deck.CatchSpeedOk = Sb91Domain.IsCatchSpeedSafe(aircraft.speed);
            deck.SpeedMs = aircraft.speed;
            deck.ArmF = systems.Arm01(0);
            deck.ArmA = systems.Arm01(1);
            deck.ReelL = systems.Reel01(0);
            deck.ReelR = systems.Reel01(1);
            deck.HoodF = systems.Hood01(0);
            deck.HoodA = systems.Hood01(1);
            deck.Sleeping = systems.InnerEnginesSleeping;
            deck.LaserLabel = systems.LaserStatusLabel;
            deck.LaserCharge = systems.LaserCharge01;
            for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
            {
                deck.BerthStates[i] = systems.BerthState(i);
                deck.BerthFuel[i] = systems.BerthFuel01(i);
                deck.BerthReadyS[i] = systems.BerthRearmRemainingS(i);
            }
            deck.HasIncoming = systems.TryGetCatchOffset(out deck.IncomingX, out deck.IncomingY, out deck.IncomingZ);
        }
    }

    private static GlassLevel LevelFor(Sb91BerthState st) => st switch
    {
        Sb91BerthState.Ready => GlassLevel.Normal,
        Sb91BerthState.Servicing or Sb91BerthState.Launching or Sb91BerthState.Recovering or Sb91BerthState.Stowing or Sb91BerthState.Boarding => GlassLevel.Caution,
        _ => GlassLevel.None,
    };
}
