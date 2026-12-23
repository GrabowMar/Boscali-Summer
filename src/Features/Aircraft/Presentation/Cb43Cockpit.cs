using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

internal static class Cb43Cockpit
{
    private const float StickPivotDrop = 0.040f;
    private const float ThrottleTravel = 0.14f;

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = ResolvePart(nodes, "Fuselage_Fwd", "Fuselage_Mid");
        if (cockpit == null || cockpitPart == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("CB-43 Petrel requires donor cockpit, cockpit AeroPart, and Pilot.");

        aircraft.cockpit = cockpitPart;
        SeatCrew(aircraft, cockpitPart, nodes);

        if (nodes.TryGetValue("CamPoint", out Transform camPoint) && camPoint != null)
        {
            camPoint.rotation = aircraft.transform.rotation;
            aircraft.cockpitViewPoint = camPoint;
        }
        if (nodes.TryGetValue("CopilotCamPoint", out Transform copilotCam) && copilotCam != null)
            copilotCam.rotation = aircraft.transform.rotation;

        // Bind live native Tacscreen onto authored Tacscreen or MFD_2 display quad.
        Renderer oldScreen = cockpit.tacScreenRender;
        Renderer tacRenderer = FindRenderer(nodes, "Tacscreen");
        if (tacRenderer == null) tacRenderer = FindRenderer(nodes, "MFD_2");
        if (tacRenderer == null) tacRenderer = FindRenderer(nodes, "PfdDisplay_L");
        int cockpitLayer = oldScreen != null ? oldScreen.gameObject.layer : cockpit.gameObject.layer;

        if (oldScreen != null && tacRenderer != null && oldScreen.sharedMaterial != null)
        {
            tacRenderer.sharedMaterial = oldScreen.sharedMaterial;
            cockpit.tacScreenRender = tacRenderer;
        }
        cockpit.aircraft = aircraft;

        ApplyIcons(aircraft, parameters);
        BindControls(aircraft, cockpit, nodes);
        BindWarning(aircraft, FindRenderer(nodes, "WarningLights"), cockpitLayer);
        BindCanopyAndGlass(aircraft, cockpitPart, nodes);
        TextMeshPro clockReadout = CreateClockReadout(aircraft, nodes, cockpitLayer);
        BindLightingAndInstruments(aircraft, cockpit, cockpitPart, nodes, cockpitLayer, clockReadout);
        Cb43AvionicsDisplay.Install(aircraft, cockpitPart, nodes, cockpitLayer);
        ConfigureRenderVisibility(aircraft, cockpitPart, nodes, cockpitLayer, clockReadout);
    }

    private static void ApplyIcons(Aircraft aircraft, AircraftParameters parameters)
    {
        Sprite mapIcon = Cb43Visuals.LoadMapIcon();
        if (mapIcon != null && aircraft.definition != null)
        {
            aircraft.definition.friendlyIcon = mapIcon;
            aircraft.definition.hostileIcon = mapIcon;
            aircraft.definition.mapIcon = mapIcon;
            aircraft.definition.mapOrient = true;
        }
        if (parameters != null && parameters.StatusDisplay != null && parameters.StatusDisplay.name != "BS_CB43_StatusDisplay")
        {
            GameObject prefab = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
            prefab.name = "BS_CB43_StatusDisplay";
            StatusDisplay status = prefab.GetComponent<StatusDisplay>();
            if (status != null)
            {
                Sprite diagram = Cb43Visuals.LoadAirframeDiagram();
                Image background = status.aircraftBackground;
                if (background != null && diagram != null)
                {
                    background.sprite = diagram;
                    background.type = Image.Type.Simple;
                    background.preserveAspect = true;
                    background.raycastTarget = false;
                    background.color = Color.white;
                }
                List<PartStatusDisplay> oldParts = status.statusDisplays;
                if (oldParts != null)
                {
                    var seenImages = new HashSet<Image>();
                    for (int i = 0; i < oldParts.Count; i++)
                    {
                        Image image = oldParts[i] != null ? oldParts[i].partImage : null;
                        if (image == null || image == background || !seenImages.Add(image)) continue;
                        Object.DestroyImmediate(image.gameObject);
                    }
                    status.statusDisplays = new List<PartStatusDisplay>();
                }
            }
            parameters.StatusDisplay = prefab;
        }
    }

    private static void SeatCrew(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        Transform seat1 = ResolveNode(nodes, "PilotSeat_1", "pilot");
        Transform seat2 = ResolveNode(nodes, "PilotSeat_2", "pilot_R");
        if (seat1 == null) return;

        Pilot pilotL = aircraft.pilots[0];
        if (pilotL == null) return;

        Pilot pilotR = null;
        if (aircraft.pilots.Length >= 2 && aircraft.pilots[1] != null)
        {
            pilotR = aircraft.pilots[1];
        }
        else if (seat2 != null)
        {
            pilotR = Object.Instantiate(pilotL, pilotL.transform.parent, false);
            pilotR.name = "pilot_Copilot";
        }

        Pilot[] crew = pilotR != null ? new[] { pilotL, pilotR } : new[] { pilotL };
        for (int i = 2; i < aircraft.pilots.Length; i++)
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = crew;

        for (int i = 0; i < crew.Length; i++)
        {
            Pilot member = crew[i];
            if (member == null) continue;
            Transform anchor = i == 0 ? seat1 : seat2;
            if (anchor == null) continue;

            // Strip any duplicated donor ejection-seat shell renderers so only our single low-profile authored seat renders
            // (ensures donorSeatCount == 0 and >= +15 cm helmet clearance beneath the flush 4-pane windscreen).
            StripDonorSeatRenderers(member.transform);
            member.transform.SetParent(anchor, true);
            member.transform.SetPositionAndRotation(anchor.position, aircraft.transform.rotation);
            member.aircraft = aircraft;
            member.unitPart = cockpitPart;
            if (member.pilotCollider != null) member.pilotCollider.enabled = true;
            foreach (Renderer r in member.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) < 0) r.enabled = true;
        }
    }

    private static void StripDonorSeatRenderers(Transform pilotRoot)
    {
        if (pilotRoot == null) return;
        foreach (Renderer r in pilotRoot.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            if (r.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) < 0) continue;
            r.enabled = false;
            r.forceRenderingOff = true;
        }
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        var sticks = new List<Cockpit.Joystick>(2);
        Transform stickL = ResolveNode(nodes, "Stick_L", "Stick");
        Transform stickR = ResolveNode(nodes, "Stick_R", "Stick_WSO");
        if (stickL != null)
            sticks.Add(new Cockpit.Joystick { transform = MotionPivot(stickL, aircraft, "CB43StickMotion_L", -aircraft.transform.up * StickPivotDrop), range = 12f });
        if (stickR != null)
            sticks.Add(new Cockpit.Joystick { transform = MotionPivot(stickR, aircraft, "CB43StickMotion_R", -aircraft.transform.up * StickPivotDrop), range = 12f });
        if (sticks.Count > 0) cockpit.joysticks = sticks.ToArray();

        Transform throttleNode = ResolveNode(nodes, "Throttle_Quad", "Throttle");
        if (throttleNode != null)
        {
            Transform throttle = MotionPivot(throttleNode, aircraft, "CB43ThrottleMotion", Vector3.zero);
            if (throttle.parent != null)
                throttle.parent.position -= aircraft.transform.forward * (ThrottleTravel * 0.5f);
            cockpit.throttles = new[]
            {
                new Cockpit.Throttle { transform = throttle, rotation = false, motion = true, range = ThrottleTravel },
            };

            void BindSeatIk(string camKey, int index, Transform stick)
            {
                if (stick == null || index >= aircraft.pilots.Length ||
                    !nodes.TryGetValue(camKey, out Transform eye) || eye == null) return;
                CockpitSeatControls seat = eye.gameObject.AddComponent<CockpitSeatControls>();
                seat.occupant = aircraft.pilots[index];
                seat.stick = stick;
                seat.throttle = throttleNode;
                seat.stickOnRight = index == 1;
                // Exact palm targets in authored Stick_L/R (pivot z=3.86, grip z=4.155) & Throttle_Quad (pivot z=3.98, grips z=4.14).
                seat.stickPalm = new Vector3(0f, 0.295f, -0.016f);
                seat.throttlePalm = new Vector3(index == 0 ? -0.055f : 0.055f, 0.160f, 0.026f);
                seat.stickElbow = new Vector3(index == 0 ? -0.58f : 0.58f, -0.66f, -0.22f);
                seat.kneeRest = new Vector3(0.20f, -1.04f, 0.44f);
                seat.ankleRest = new Vector3(0.11f, -1.44f, 0.58f);
            }
            BindSeatIk("CamPoint", 0, stickL);
            if (nodes.ContainsKey("CopilotCamPoint")) BindSeatIk("CopilotCamPoint", 1, stickR);
        }
    }

    private static void BindWarning(Aircraft aircraft, Renderer lamp, int cockpitLayer)
    {
        if (lamp == null) return;
        CockpitWarningLights[] warnings = aircraft.GetComponentsInChildren<CockpitWarningLights>(true);
        CockpitWarningLights warning = warnings.Length > 0 ? warnings[0] : lamp.gameObject.AddComponent<CockpitWarningLights>();
        for (int i = 1; i < warnings.Length; i++)
            if (warnings[i] != null) Object.DestroyImmediate(warnings[i]);
        warning.aircraft = aircraft;
        warning.lightRenderers = new[] { lamp };
        // CockpitWarningLights.Update dereferences terrainWarningRenderer.enabled unconditionally;
        // bind a clean disabled meshless sink so it never NREs or flashes a ghost donor FastBomber1 quad.
        var terrainSink = new GameObject("CB43_TerrainWarnSink") { layer = cockpitLayer };
        terrainSink.transform.SetParent(lamp.transform, false);
        MeshRenderer sinkRen = terrainSink.AddComponent<MeshRenderer>();
        sinkRen.shadowCastingMode = ShadowCastingMode.Off;
        sinkRen.receiveShadows = false;
        sinkRen.enabled = false;
        warning.terrainWarningRenderer = sinkRen;
        lamp.gameObject.layer = cockpitLayer;
        lamp.enabled = false;
    }

    private static void BindCanopyAndGlass(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        // Flush bomber flight deck with 4 overhead zero-zero hatches; keep primary donor Canopy for ejection hooks.
        Canopy[] donors = aircraft.GetComponentsInChildren<Canopy>(true);
        Canopy primary = donors.Length > 0 ? donors[0] : null;
        if (primary == null || !(cockpitPart is AeroPart aeroPart)) return;

        for (int i = 1; i < donors.Length; i++)
            if (donors[i] != null) Object.DestroyImmediate(donors[i]);

        Transform glass = ResolveNode(nodes, "Windscreen_Glass", "Canopy");
        if (glass == null) return;

        // Keep fixed armored Windscreen_Glass AeroPart intact on the airframe; eject a dedicated overhead hatch
        // proxy with its own BoxCollider so Canopy.EjectionSequence never NREs or tears Windscreen_Glass apart.
        var hatchProxy = new GameObject("CB43_EjectionHatch") { layer = primary.gameObject.layer };
        hatchProxy.transform.SetParent(cockpitPart.transform, false);
        hatchProxy.transform.SetPositionAndRotation(glass.position + aircraft.transform.up * 0.35f, aircraft.transform.rotation);
        BoxCollider hatchBox = hatchProxy.AddComponent<BoxCollider>();
        hatchBox.center = Vector3.zero;
        hatchBox.size = new Vector3(1.60f, 0.25f, 1.40f);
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

        var glassRenderers = new List<Renderer>(4);
        AddRenderer(nodes, "Windscreen_Glass", glassRenderers);
        AddRenderer(nodes, "Canopy_InternalView", glassRenderers);
        primary.glassRenderers = glassRenderers.ToArray();
        aircraft.canopies = new[] { primary };
    }

    private static TextMeshPro CreateClockReadout(Aircraft aircraft, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        if (!nodes.TryGetValue("Cockpit_Clock", out Transform clock) || clock == null) return null;
        if (!clock.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) return null;

        // Overhead ZULU UTC face is raked 14 deg downward toward the flight crew (-Z aft, -Y down in aircraft space).
        Vector3 dirToPilot = aircraft.transform.TransformDirection(new Vector3(0f, -0.2419f, -0.9703f));
        var host = new GameObject("CB43ClockHost") { layer = cockpitLayer };
        host.transform.SetParent(clock, false);
        host.transform.position = clock.TransformPoint(mf.sharedMesh.bounds.center) + dirToPilot * 0.0025f;
        host.transform.rotation = Quaternion.LookRotation(-dirToPilot, aircraft.transform.up);

        var go = new GameObject("CB43ClockText", typeof(RectTransform), typeof(TextMeshPro)) { layer = cockpitLayer };
        TextMeshPro tmp = go.GetComponent<TextMeshPro>();
        tmp.rectTransform.SetParent(host.transform, false);
        tmp.rectTransform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        tmp.rectTransform.localScale = Vector3.one * 0.001f;
        tmp.rectTransform.sizeDelta = new Vector2(88f, 34f);
        TMP_FontAsset mono = AvType.Face(AvFace.MonoStrong);
        if (mono != null) tmp.font = mono;
        tmp.fontSize = 16.5f;
        tmp.characterSpacing = 0f;
        tmp.enableAutoSizing = false;
        tmp.color = new Color(1.0f, 0.68f, 0.18f, 1f);
        tmp.isOrthographic = true;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.text = string.Empty;
        tmp.renderer.shadowCastingMode = ShadowCastingMode.Off;

        // Drop the black preview quad mesh so only live amber Zulu digits render in the overhead clock recess.
        mf.sharedMesh = null;
        return tmp;
    }

    private static void BindLightingAndInstruments(
        Aircraft aircraft,
        Cockpit cockpit,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        int cockpitLayer,
        TextMeshPro clockReadout)
    {
        var anchors = new List<Transform>(2);
        if (nodes.TryGetValue("CamPoint", out Transform camL) && camL != null) anchors.Add(camL);
        if (nodes.TryGetValue("CopilotCamPoint", out Transform camR) && camR != null) anchors.Add(camR);
        if (anchors.Count == 0)
        {
            Transform fallback = ResolveNode(nodes, "Cockpit_Interior", null);
            anchors.Add(fallback != null ? fallback : cockpit.transform);
        }

        int idx = 0;
        var floodLights = new List<Light>(4);
        foreach (BuildingLights bl in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            if (bl == null) continue;
            bl.daylightToggle = false;
            bl.renderers = Array.Empty<Renderer>();
            bl.dependentParts = new[] { cockpitPart };
            if (bl.lights == null) continue;
            for (int i = 0; i < bl.lights.Length; i++)
            {
                Light l = bl.lights[i];
                if (l == null) continue;
                Transform anchor = anchors[idx++ % anchors.Count];
                float inboard = anchor.name == "CopilotCamPoint" ? -0.14f : 0.14f;
                l.transform.SetParent(anchor, false);
                l.transform.localPosition = new Vector3(inboard, -0.09f, 0.28f);
                l.type = LightType.Point;
                l.range = 1.65f;
                l.shadows = LightShadows.None;
                l.cullingMask = 1 << cockpitLayer;
                floodLights.Add(l);
            }
        }
        if (floodLights.Count == 0)
        {
            for (int i = 0; i < anchors.Count; i++)
            {
                float inboard = anchors[i].name == "CopilotCamPoint" ? -0.14f : 0.14f;
                var go = new GameObject("CB43CockpitFlood_" + i) { layer = cockpitLayer };
                go.transform.SetParent(anchors[i], false);
                go.transform.localPosition = new Vector3(inboard, -0.09f, 0.28f);
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.range = 1.65f;
                l.shadows = LightShadows.None;
                l.cullingMask = 1 << cockpitLayer;
                floodLights.Add(l);
            }
        }

        // Drive CB43Instruments shader (_Flight: km/h, AGL, wing sweep deg, live; _Attitude) on all 4 live circular
        // standby gauges (Cockpit_Emit_Gauges) + panoramic MFDs, plus live gear-lock jewels & overhead Zulu UTC clock.
        var displayRenderers = new List<Renderer>(8);
        foreach (string key in new[]
        {
            "Cockpit_Emit_Gauges", "PfdDisplay_L", "PfdDisplay_R", "SalvoDisplay", "WsoDisplay",
            "MFD_1", "MFD_3", "MFD_4",
        })
            AddRenderer(nodes, key, displayRenderers);

        Cb43CockpitController ctrl = cockpit.gameObject.AddComponent<Cb43CockpitController>();
        ctrl.Bind(aircraft, cockpitPart, floodLights.ToArray(), displayRenderers.ToArray(), nodes, clockReadout);
    }

    private static void ConfigureRenderVisibility(
        Aircraft aircraft,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        int cockpitLayer,
        TextMeshPro clockReadout)
    {
        var insideList = new List<Renderer>(40);
        var insideSet = new HashSet<Renderer>();
        void AddInside(Renderer r) { if (r != null && insideSet.Add(r)) insideList.Add(r); }

        // Put the full high-detail interior flight deck + stealth canopy frame + live displays/gauges/lamps/clock/controls
        // cleanly on cockpitLayer (visible in 1st-person only), matching KR-37's clean shadow & depth separation.
        if (nodes.TryGetValue("Cockpit_Interior", out Transform cockpitNode) && cockpitNode != null)
        {
            foreach (Renderer r in cockpitNode.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string rName = r.name;
                if (rName == "Cockpit_Ext" || rName == "WarningLights" ||
                    rName.StartsWith("EjectionSeat_", StringComparison.Ordinal) ||
                    rName.StartsWith("PilotSeat_", StringComparison.Ordinal))
                    continue;

                bool inCrew = false;
                if (aircraft.pilots != null)
                {
                    for (int p = 0; p < aircraft.pilots.Length; p++)
                    {
                        Pilot member = aircraft.pilots[p];
                        if (member != null && r.transform.IsChildOf(member.transform))
                        {
                            inCrew = true;
                            break;
                        }
                    }
                }
                if (!inCrew) AddInside(r);
            }
        }

        // Explicitly include cockpit meshes re-parented to Fuselage_Fwd (e.g., sticks, throttle, internal glass).
        foreach (string key in new[]
        {
            "Canopy_InternalView", "Canopy_Frame_Int",
            "Cockpit_Emit_Gauges", "Cockpit_Emit_Lamps",
            "Cockpit_GearLock_F", "Cockpit_GearLock_L", "Cockpit_GearLock_R",
            "Tacscreen", "PfdDisplay_L", "PfdDisplay_R", "SalvoDisplay", "WsoDisplay",
            "MFD_1", "MFD_2", "MFD_3", "MFD_4",
            "Stick_L", "Stick_R", "Throttle_Quad",
        })
            AddInside(FindRenderer(nodes, key));
        if (clockReadout != null && clockReadout.renderer != null)
            AddInside(clockReadout.renderer);

        // Exterior-only glass & lightweight Cockpit_Ext tub toggle OFF in 1st-person and ON in 3rd-person.
        // EjectionSeat_1..4 & live pilots stay always-visible on extLayer through the flush gold-smoke glass.
        var exteriorList = new List<Renderer>(4);
        AddRenderer(nodes, "Windscreen_Glass", exteriorList);
        AddRenderer(nodes, "Cockpit_Ext", exteriorList);
        AddRenderer(nodes, "Fuselage_Fwd_Struct", exteriorList); // a holed nose shows its frames, and they cross the flight deck

        int extLayer = cockpitPart.gameObject.layer;
        for (int i = 0; i < insideList.Count; i++)
        {
            insideList[i].gameObject.layer = cockpitLayer;
            insideList[i].enabled = false;
        }
        for (int i = 0; i < exteriorList.Count; i++)
        {
            exteriorList[i].gameObject.layer = extLayer;
            exteriorList[i].enabled = true;
        }

        aircraft.cockpitRenderers = insideList.ToArray();
        aircraft.exteriorRenderers = exteriorList.ToArray();
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    private static Transform MotionPivot(Transform visual, Aircraft aircraft, string name, Vector3 pivotOffset)
    {
        Transform offset = new GameObject(name + "_Offset").transform;
        offset.SetParent(visual.parent, false);
        offset.SetPositionAndRotation(visual.position + pivotOffset, aircraft.transform.rotation);
        Transform motion = new GameObject(name).transform;
        motion.SetParent(offset, false);
        visual.SetParent(motion, true);
        return motion;
    }

    private static Transform ResolveNode(Dictionary<string, Transform> nodes, string primary, string fallback)
    {
        if (nodes != null && nodes.TryGetValue(primary, out Transform a) && a != null) return a;
        if (nodes != null && !string.IsNullOrEmpty(fallback) && nodes.TryGetValue(fallback, out Transform b) && b != null) return b;
        return null;
    }

    private static Renderer FindRenderer(Dictionary<string, Transform> nodes, string key) =>
        nodes != null && nodes.TryGetValue(key, out Transform tf) && tf != null ? tf.GetComponent<Renderer>() : null;

    private static void AddRenderer(Dictionary<string, Transform> nodes, string key, List<Renderer> dest)
    {
        Renderer r = FindRenderer(nodes, key);
        if (r != null) dest.Add(r);
    }

    private static UnitPart ResolvePart(Dictionary<string, Transform> nodes, string primary, string fallback)
    {
        Transform tf = ResolveNode(nodes, primary, fallback);
        return tf != null ? tf.GetComponentInParent<UnitPart>(true) : null;
    }
}

internal sealed class Cb43CockpitController : MonoBehaviour
{
    private static readonly int FlightId = Shader.PropertyToID("_Flight");
    private static readonly int AttitudeId = Shader.PropertyToID("_Attitude");

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Light[] lights;
    [SerializeField] private Renderer[] displays;
    [SerializeField] private LandingGear[] legs;
    [SerializeField] private Renderer[] gearLamps;
    [SerializeField] private TextMeshPro clockReadout;

    private SwingWingController swingController;
    private MaterialPropertyBlock mpb;
    private bool currentOn;
    private bool nightMode;
    private int shownSecond = -1;

    internal void Bind(
        Aircraft ac,
        UnitPart part,
        Light[] floodLights,
        Renderer[] displayRenderers,
        Dictionary<string, Transform> nodes,
        TextMeshPro clock)
    {
        aircraft = ac;
        cockpitPart = part;
        lights = floodLights;
        displays = displayRenderers;
        clockReadout = clock;
        legs = new LandingGear[3];
        gearLamps = new Renderer[3];

        void BindGearLamp(int index, string mountKey, string lampKey)
        {
            if (nodes != null && nodes.TryGetValue(mountKey, out Transform mount) && mount != null)
                legs[index] = mount.GetComponentInChildren<LandingGear>(true);
            if (nodes == null || !nodes.TryGetValue(lampKey, out Transform lamp) || lamp == null) return;
            gearLamps[index] = lamp.GetComponent<Renderer>();
            if (gearLamps[index] != null) gearLamps[index].forceRenderingOff = true;
        }

        BindGearLamp(0, "LG_Front_Mount", "Cockpit_GearLock_F");
        BindGearLamp(1, "LG_Main_Mount_L", "Cockpit_GearLock_L");
        BindGearLamp(2, "LG_Main_Mount_R", "Cockpit_GearLock_R");
        ApplyLights(false, false);
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponentInParent<Aircraft>();
        if (aircraft != null) swingController = aircraft.GetComponentInChildren<SwingWingController>(true);
        mpb = new MaterialPropertyBlock();
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        bool insideVisible = aircraft.cockpitRenderers != null && aircraft.cockpitRenderers.Length > 0 &&
                             aircraft.cockpitRenderers[0] != null && aircraft.cockpitRenderers[0].enabled;
        bool powered = !aircraft.disabled && aircraft.Ignition && (cockpitPart == null || !cockpitPart.IsDetached());

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        bool night = level != null && WeatherViewSample.IsNightHour(Mathf.Repeat(level.timeOfDay, 24f));
        bool wantLight = insideVisible && powered;
        if (wantLight != currentOn || (wantLight && night != nightMode))
            ApplyLights(wantLight, night);

        if (!insideVisible) return;

        // 1. Live 3-green landing gear lock jewels (driven by locked-extended state + intact leg fold).
        if (gearLamps != null && legs != null)
        {
            bool down = powered && aircraft.gearState == LandingGear.GearState.LockedExtended;
            int count = Mathf.Min(gearLamps.Length, legs.Length);
            for (int i = 0; i < count; i++)
            {
                Renderer lamp = gearLamps[i];
                if (lamp == null) continue;
                LandingGear leg = legs[i];
                bool lit = down && leg != null && leg.isActiveAndEnabled && leg.foldAmount <= 0.01f;
                if (lamp.forceRenderingOff == lit) lamp.forceRenderingOff = !lit;
            }
        }

        // 2. Live overhead Zulu UTC clock (HH:MM:SS).
        if (clockReadout != null)
        {
            if (!powered)
            {
                if (shownSecond != -2)
                {
                    shownSecond = -2;
                    clockReadout.text = string.Empty;
                }
            }
            else
            {
                int second = level != null ? Mathf.FloorToInt(Mathf.Repeat(level.NetworktimeOfDay, 24f) * 3600f) % 86400 : -1;
                if (second != shownSecond)
                {
                    shownSecond = second;
                    clockReadout.text = second < 0 ? string.Empty : $"{second / 3600:00}:{second / 60 % 60:00}:{second % 60:00}";
                }
            }
        }

        // 3. Live CB43Instruments shader on Cockpit_Emit_Gauges (ADI ball + IAS + ALT + SWP) + panoramic MFDs.
        if (displays == null || displays.Length == 0) return;
        float sweepDeg = swingController != null ? swingController.GetWingAngle() : Cb43Domain.WingSweepMinDeg;
        Vector3 localUp = aircraft.transform.InverseTransformDirection(Vector3.up);
        mpb.SetVector(FlightId, new Vector4(aircraft.speed * 3.6f, Mathf.Max(0f, aircraft.radarAlt), sweepDeg, powered ? 1f : 0f));
        mpb.SetVector(AttitudeId, new Vector4(localUp.x, localUp.y, localUp.z, 0f));
        for (int i = 0; i < displays.Length; i++)
            if (displays[i] != null) displays[i].SetPropertyBlock(mpb);
    }

    private void ApplyLights(bool on, bool night)
    {
        currentOn = on;
        nightMode = night;
        if (lights == null || lights.Length == 0) return;
        Color tint = night ? new Color(0.46f, 0.86f, 0.90f) : new Color(0.94f, 0.97f, 1.0f);
        float intensity = (night ? 0.92f : 1.48f) / lights.Length;
        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i] == null) continue;
            lights[i].color = tint;
            lights[i].intensity = intensity;
            lights[i].enabled = on;
        }
    }
}

/// <summary>
/// Live zero-GC world-space Kit v2 avionics overlays mounted cleanly inside CB-43's panoramic MFD 1
/// (`PfdDisplay_L`: Live Artificial Horizon, IAS/Mach/ALT/AGL/VSI/HDG/G &amp; Flight Config), MFD 3
/// (`SalvoDisplay`: 3-Bay Stores, Door/Ramp States, SW-02 Skywell &amp; Dynamic LO RCS), and MFD 4
/// (`PfdDisplay_R`: 4x Adaptive 3-Stream Thrust Bars, Sweep, Fuel &amp; AN/AAQ-45 DIRCM Capacitor).
/// </summary>
internal sealed class Cb43AvionicsDisplay : MonoBehaviour
{
    private const float CanvasW = 504f;
    private const float CanvasH = 388f;
    private const float PanelWorldW = 0.244f;
    private const float NormalOffsetM = 0.0020f;
    private const float RefreshIntervalS = 0.10f;

    private static readonly string[] PfdSoftkeys = { "PFD", "ATT", "TFR", "NAV", "SWP" };
    private static readonly string[] SalvoSoftkeys = { "STORES", "BAYS", "SW-02", "RCS", "ARM" };
    private static readonly string[] EngSoftkeys = { "3-STRM", "FUEL", "SWEEP", "DIRCM", "EW" };
    private static readonly string[] PctCache = BuildPctCache();
    private static readonly string[] DegCache = BuildDegCache();
    private static readonly string[] HdgCache = BuildHdgCache();
    private static readonly string[] CountCache = BuildCountCache();
    private static readonly string[] RcsCache = BuildRcsCache();
    private static readonly string[] IasCache = BuildIasCache();
    private static readonly string[] MachCache = BuildMachCache();
    private static readonly string[] AltCache = BuildAltCache();
    private static readonly string[] VsiCache = BuildVsiCache();
    private static readonly string[] AoaCache = BuildAoaCache();

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Transform pfdHost;
    [SerializeField] private Transform salvoHost;
    [SerializeField] private Transform engHost;
    [SerializeField] private int cockpitLayer;

    private Cb43Systems systems;
    private CockpitThemePalette palette;
    private bool uiBuilt;
    private float nextRefresh;

    // MFD 1 — LIVE PRIMARY FLIGHT DISPLAY (PFD // ATT)
    private Canvas pfdCanvas;
    private CockpitShellView pfdShell;
    private AvVector pfdAttVector;
    private float pfdAttW;
    private float pfdAttH;
    private TextMeshProUGUI pfdIasText;
    private TextMeshProUGUI pfdMachText;
    private TextMeshProUGUI pfdAoaText;
    private TextMeshProUGUI pfdAltText;
    private TextMeshProUGUI pfdAglText;
    private TextMeshProUGUI pfdVsiText;
    private TextMeshProUGUI pfdHdgText;
    private Image pfdGearBg;
    private TextMeshProUGUI pfdGearText;
    private Image pfdSweepBg;
    private TextMeshProUGUI pfdSweepText;
    private int lastPfdSwpDeg = -1;

    // MFD 3 — STORES / BAYS / RCS
    private Canvas salvoCanvas;
    private CockpitShellView salvoShell;
    private readonly TextMeshProUGUI[] bayWpnText = new TextMeshProUGUI[3];
    private readonly TextMeshProUGUI[] bayAmmoText = new TextMeshProUGUI[3];
    private readonly Image[] bayDoorBadgeBg = new Image[3];
    private readonly TextMeshProUGUI[] bayDoorBadgeText = new TextMeshProUGUI[3];
    private TextMeshProUGUI rcsValueText;
    private Image rcsPillBg;
    private TextMeshProUGUI rcsPillText;
    private AnimatedBarGauge rcsBar;
    private TextMeshProUGUI bay3ModeVal;
    private TextMeshProUGUI preOpenVal;

    // MFD 4 — QUAD 3-STRM / EW
    private Canvas engCanvas;
    private CockpitShellView engShell;
    private readonly AnimatedBarGauge[] engBars = new AnimatedBarGauge[Cb43Domain.EngineCount];
    private readonly TextMeshProUGUI[] engPctTexts = new TextMeshProUGUI[Cb43Domain.EngineCount];
    private Image regimePillBg;
    private TextMeshProUGUI regimePillText;
    private TextMeshProUGUI regimeSubText;
    private TextMeshProUGUI sweepValText;
    private AnimatedBarGauge sweepBar;
    private TextMeshProUGUI fuelValText;
    private AnimatedBarGauge fuelBar;
    private TextMeshProUGUI dircmValText;
    private AnimatedBarGauge dircmBar;
    private Image dircmPillBg;
    private TextMeshProUGUI dircmPillText;

    private static string[] BuildPctCache()
    {
        var arr = new string[101];
        for (int i = 0; i <= 100; i++) arr[i] = i + "%";
        return arr;
    }

    private static string[] BuildDegCache()
    {
        var arr = new string[91];
        for (int i = 0; i <= 90; i++) arr[i] = i + "\u00B0";
        return arr;
    }

    private static string[] BuildCountCache()
    {
        var arr = new string[100];
        for (int i = 0; i < 100; i++) arr[i] = "x" + i;
        return arr;
    }

    private static string[] BuildRcsCache()
    {
        var arr = new string[301];
        for (int i = 0; i <= 300; i++)
            arr[i] = (i * 0.01f).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " M\u00B2";
        return arr;
    }

    private static string[] BuildHdgCache()
    {
        var arr = new string[360];
        for (int i = 0; i < 360; i++) arr[i] = i.ToString("000", System.Globalization.CultureInfo.InvariantCulture) + "\u00B0";
        return arr;
    }

    private static string[] BuildIasCache()
    {
        var arr = new string[2401];
        for (int i = 0; i <= 2400; i++) arr[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return arr;
    }

    private static string[] BuildMachCache()
    {
        var arr = new string[251];
        for (int i = 0; i <= 250; i++)
            arr[i] = "M " + (i * 0.01f).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        return arr;
    }

    private static string[] BuildAltCache()
    {
        var arr = new string[2001];
        for (int i = 0; i <= 2000; i++) arr[i] = (i * 10).ToString(System.Globalization.CultureInfo.InvariantCulture) + "M";
        return arr;
    }

    private static string[] BuildVsiCache()
    {
        var arr = new string[401];
        for (int i = 0; i <= 400; i++)
        {
            int v = i - 200;
            arr[i] = (v > 0 ? "+" : "") + v.ToString(System.Globalization.CultureInfo.InvariantCulture) + " M/S";
        }
        return arr;
    }

    private static string[] BuildAoaCache()
    {
        var arr = new string[76];
        for (int i = 0; i <= 75; i++)
        {
            int v = i - 30;
            arr[i] = (v > 0 ? "+" : "") + v.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\u00B0";
        }
        return arr;
    }

    internal static void Install(
        Aircraft owner,
        UnitPart part,
        Dictionary<string, Transform> nodes,
        int layer)
    {
        if (owner == null || nodes == null) return;
        nodes.TryGetValue("PfdDisplay_L", out Transform pfdPanel);
        nodes.TryGetValue("SalvoDisplay", out Transform salvoPanel);
        nodes.TryGetValue("PfdDisplay_R", out Transform engPanel);
        if (pfdPanel == null && salvoPanel == null && engPanel == null) return;

        Cb43AvionicsDisplay disp = owner.gameObject.AddComponent<Cb43AvionicsDisplay>();
        disp.aircraft = owner;
        disp.cockpitPart = part;
        disp.cockpitLayer = layer;

        // Exact panel tilts & yaws from cb43_cockpit.py: PfdDisplay_L (+11 deg), SalvoDisplay (-3 deg), PfdDisplay_R (-11 deg), all 16 deg tilt.
        if (pfdPanel != null)
            disp.pfdHost = CreatePanelHost("CB43PfdHost", pfdPanel, owner.transform, +11.0f, 16.0f, layer);
        if (salvoPanel != null)
            disp.salvoHost = CreatePanelHost("CB43SalvoHost", salvoPanel, owner.transform, -3.0f, 16.0f, layer);
        if (engPanel != null)
            disp.engHost = CreatePanelHost("CB43EngHost", engPanel, owner.transform, -11.0f, 16.0f, layer);
    }

    private static Transform CreatePanelHost(
        string name,
        Transform panel,
        Transform aircraftRoot,
        float yawDeg,
        float tiltDeg,
        int layer)
    {
        if (!panel.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) return null;
        float yaw = yawDeg * Mathf.Deg2Rad;
        float tilt = tiltDeg * Mathf.Deg2Rad;
        float ct = Mathf.Cos(tilt), st = Mathf.Sin(tilt);
        float cy = Mathf.Cos(yaw), sy = Mathf.Sin(yaw);

        // Exact Unity-frame outward normal facing pilot + panel-up vector (works cleanly on isReadable=false meshes).
        Vector3 dirToPilot = aircraftRoot.TransformDirection(new Vector3(sy * ct, st, -cy * ct)).normalized;
        Vector3 panelUp = aircraftRoot.TransformDirection(new Vector3(-sy * st, ct, cy * st)).normalized;

        var host = new GameObject(name) { layer = layer };
        host.transform.SetParent(panel, false);
        host.transform.position = panel.TransformPoint(mf.sharedMesh.bounds.center) + dirToPilot * NormalOffsetM;
        host.transform.rotation = Quaternion.LookRotation(-dirToPilot, panelUp);
        return host.transform;
    }

    private void Start()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (aircraft == null) return;
        systems = aircraft.GetComponent<Cb43Systems>();
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        if (GameManager.IsLocalAircraft(aircraft))
            BuildAllDisplays();
    }

    private void BuildAllDisplays()
    {
        if (uiBuilt || Application.isBatchMode || GameManager.IsHeadless) return;
        palette = CockpitThemePalette.Resolve(CockpitThemePreset.Kr37Stovl);
        CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.Kr37Stovl);
        if (pfdHost != null) BuildPfdDisplay(in spec);
        if (salvoHost != null) BuildSalvoDisplay(in spec);
        if (engHost != null) BuildEngDisplay(in spec);
        uiBuilt = true;
    }

    private void BuildPfdDisplay(in CockpitThemeSpec spec)
    {
        pfdCanvas = CreateWorldCanvas("CB43PfdCanvas", pfdHost, out RectTransform rootRt);
        pfdShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "CB43PfdShell", CanvasW, CanvasH, in spec,
            pageTitle: "PFD // FLIGHT", callsign: "CB-43", softkeys: PfdSoftkeys, railFraction: 0f);
        pfdShell.SetSoftkey(0, PfdSoftkeys[0], active: true);
        pfdShell.SetHeaderStatus("FBW NORM", AlertSeverity.Nominal);

        RectTransform content = pfdShell.Content;
        float cw = pfdShell.Layout.Content.W;
        float ch = pfdShell.Layout.Content.H;
        float gap = 6f;
        float sideW = 108f;
        float midW = cw - (sideW + gap) * 2f;
        float midX = sideW + gap;
        float rightX = midX + midW + gap;

        // Left Tape Card: IAS (km/h), MACH, AOA
        AvFrame spdCard = AvFrame.Add(content, "SpdCard", default);
        spdCard.TacticalCut = 6f;
        spdCard.Stroke = 1f;
        spdCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(spdCard.rectTransform, 0f, 0f, sideW, ch);

        TextMeshProUGUI iasHdr = AircraftCockpitUiKit.MakeLabel(spdCard.rectTransform, "IasHdr", AvTextRole.Micro, "IAS KM/H", palette.Dim, TextAlignmentOptions.Center);
        AvLay.Place(iasHdr.rectTransform, 4f, 8f, sideW - 8f, 16f);
        pfdIasText = AircraftCockpitUiKit.MakeLabel(spdCard.rectTransform, "IasVal", AvTextRole.Headline, "0", palette.Primary, TextAlignmentOptions.Center);
        AvLay.Place(pfdIasText.rectTransform, 4f, 30f, sideW - 8f, 36f);

        pfdMachText = MakeStatCell(spdCard.rectTransform, "MachCell", 6f, 82f, sideW - 12f, 54f, "MACH", "M 0.00");
        pfdAoaText = MakeStatCell(spdCard.rectTransform, "AoaCell", 6f, 146f, sideW - 12f, 54f, "ALPHA", "+0\u00B0");
        pfdGearBg = MakePill(spdCard.rectTransform, "GearPill", 8f, ch - 36f, sideW - 16f, 26f, palette.Ready, out pfdGearText, "GEAR UP", palette.Ground);

        // Center Live Artificial Horizon + HDG Tape + Sweep Status Pill
        AvFrame attCard = AvFrame.Add(content, "AttCard", default);
        attCard.TacticalCut = 6f;
        attCard.Stroke = 1f;
        attCard.Paint(palette.Ground, palette.Primary);
        AvLay.Place(attCard.rectTransform, midX, 0f, midW, ch);

        AvFrame hdgBox = AvFrame.Add(attCard.rectTransform, "HdgBox", default);
        hdgBox.Stroke = 1f;
        hdgBox.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(hdgBox.rectTransform, midW * 0.5f - 44f, 6f, 88f, 24f);
        pfdHdgText = AircraftCockpitUiKit.MakeLabel(hdgBox.rectTransform, "HdgVal", AvTextRole.DataStrong, "000\u00B0", palette.Ink, TextAlignmentOptions.Center);
        AvLay.Place(pfdHdgText.rectTransform, 2f, 2f, 84f, 20f);

        AvFrame attBox = AvFrame.Add(attCard.rectTransform, "AttBox", default);
        attBox.Stroke = 1f;
        attBox.Paint(palette.Ground, palette.Hairline);
        float attTop = 36f;
        float attBot = 40f;
        pfdAttW = midW - 16f;
        pfdAttH = ch - attTop - attBot;
        AvLay.Place(attBox.rectTransform, 8f, attTop, pfdAttW, pfdAttH);
        pfdAttVector = AvVector.Create(attBox.rectTransform, "PfdAttVector", 96, glow: 0f, glowAlpha: 0f);

        pfdSweepBg = MakePill(attCard.rectTransform, "SwpPill", 12f, ch - 32f, midW - 24f, 24f, palette.Primary, out pfdSweepText, "SWEEP 15\u00B0", palette.Ground);

        // Right Tape Card: BARO ALT, RADAR AGL, VSI
        AvFrame altCard = AvFrame.Add(content, "AltCard", default);
        altCard.TacticalCut = 6f;
        altCard.Stroke = 1f;
        altCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(altCard.rectTransform, rightX, 0f, sideW, ch);

        TextMeshProUGUI altHdr = AircraftCockpitUiKit.MakeLabel(altCard.rectTransform, "AltHdr", AvTextRole.Micro, "BARO ALT", palette.Dim, TextAlignmentOptions.Center);
        AvLay.Place(altHdr.rectTransform, 4f, 8f, sideW - 8f, 16f);
        pfdAltText = AircraftCockpitUiKit.MakeLabel(altCard.rectTransform, "AltVal", AvTextRole.Headline, "0M", palette.Primary, TextAlignmentOptions.Center);
        AvLay.Place(pfdAltText.rectTransform, 4f, 30f, sideW - 8f, 36f);

        pfdAglText = MakeStatCell(altCard.rectTransform, "AglCell", 6f, 82f, sideW - 12f, 54f, "RADAR AGL", "0M");
        pfdVsiText = MakeStatCell(altCard.rectTransform, "VsiCell", 6f, 146f, sideW - 12f, 54f, "VERT SPD", "0 M/S");

        ApplyLayerRecursive(pfdCanvas.transform);
    }

    private Canvas CreateWorldCanvas(string name, Transform host, out RectTransform rt)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas)) { layer = cockpitLayer };
        rt = (RectTransform)go.transform;
        rt.SetParent(host, false);
        rt.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        rt.sizeDelta = new Vector2(CanvasW, CanvasH);
        rt.localScale = Vector3.one * (PanelWorldW / CanvasW);
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.pixelPerfect = false;
        canvas.enabled = false;
        return canvas;
    }

    private void ApplyLayerRecursive(Transform root)
    {
        if (root == null) return;
        root.gameObject.layer = cockpitLayer;
        for (int i = 0; i < root.childCount; i++)
            ApplyLayerRecursive(root.GetChild(i));
    }

    private void BuildSalvoDisplay(in CockpitThemeSpec spec)
    {
        salvoCanvas = CreateWorldCanvas("CB43SalvoCanvas", salvoHost, out RectTransform rootRt);
        salvoShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "CB43SalvoShell", CanvasW, CanvasH, in spec,
            pageTitle: "STORES / BAYS", callsign: "CB-43", softkeys: SalvoSoftkeys, railFraction: 0f);
        salvoShell.SetSoftkey(0, SalvoSoftkeys[0], active: true);
        salvoShell.SetHeaderStatus("LO 0.42 M\u00B2", AlertSeverity.Nominal);

        RectTransform content = salvoShell.Content;
        float cw = salvoShell.Layout.Content.W;
        float ch = salvoShell.Layout.Content.H;

        // Top row: 3 tandem internal bay cards (BAY 1, BAY 2, BAY 3).
        float gap = 8f;
        float cardW = (cw - gap * 2f) / 3f;
        float topH = Mathf.Floor(ch * 0.54f);
        string[] titles = { "BAY 1 // FWD", "BAY 2 // MID", "BAY 3 // AFT" };

        for (int i = 0; i < 3; i++)
        {
            float x = i * (cardW + gap);
            AvFrame card = AvFrame.Add(content, "BayCard_" + (i + 1), default);
            card.TacticalCut = 6f;
            card.Stroke = 1f;
            card.Paint(palette.Surface, palette.Hairline);
            AvLay.Place(card.rectTransform, x, 0f, cardW, topH);

            TextMeshProUGUI hdr = AircraftCockpitUiKit.MakeLabel(card.rectTransform, "Hdr", AvTextRole.Micro, titles[i], palette.Dim, TextAlignmentOptions.Center);
            AvLay.Place(hdr.rectTransform, 6f, 6f, cardW - 12f, 16f);

            bayWpnText[i] = AircraftCockpitUiKit.MakeLabel(card.rectTransform, "Wpn", AvTextRole.DataStrong, "EMPTY", palette.Ink, TextAlignmentOptions.Center);
            AvLay.Place(bayWpnText[i].rectTransform, 6f, 30f, cardW - 12f, 28f);

            bayAmmoText[i] = AircraftCockpitUiKit.MakeLabel(card.rectTransform, "Ammo", AvTextRole.Headline, "x0", palette.Primary, TextAlignmentOptions.Center);
            AvLay.Place(bayAmmoText[i].rectTransform, 6f, 64f, cardW - 12f, 34f);

            bayDoorBadgeBg[i] = MakePill(card.rectTransform, "DoorPill", 10f, topH - 36f, cardW - 20f, 26f, palette.Ready, out bayDoorBadgeText[i], "SHUT", palette.Ground);
        }

        // Bottom row: Dynamic Low-Observable RCS Signature Card (left) + Bay 3 / Pre-Open Mode Card (right).
        float botY = topH + gap;
        float botH = ch - botY;
        float leftW = Mathf.Floor(cw * 0.56f);
        float rightX = leftW + gap;
        float rightW = cw - rightX;

        AvFrame rcsCard = AvFrame.Add(content, "RcsCard", default);
        rcsCard.TacticalCut = 6f;
        rcsCard.Stroke = 1f;
        rcsCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(rcsCard.rectTransform, 0f, botY, leftW, botH);

        TextMeshProUGUI rcsHdr = AircraftCockpitUiKit.MakeLabel(rcsCard.rectTransform, "RcsHdr", AvTextRole.Micro, "RADAR CROSS SECTION", palette.Dim);
        AvLay.Place(rcsHdr.rectTransform, 10f, 6f, leftW - 20f, 16f);

        rcsValueText = AircraftCockpitUiKit.MakeLabel(rcsCard.rectTransform, "RcsVal", AvTextRole.Headline, "0.42 M\u00B2", palette.Ready, TextAlignmentOptions.MidlineLeft);
        AvLay.Place(rcsValueText.rectTransform, 10f, 26f, 134f, 32f);

        rcsPillBg = MakePill(rcsCard.rectTransform, "RcsPill", leftW - 102f, 28f, 92f, 28f, palette.Ready, out rcsPillText, "LOW-OBS", palette.Ground);

        rcsBar = AnimatedBarGauge.Create(rcsCard.rectTransform, "RcsBar", in palette, thrustRibbon: false);
        rcsBar.Segments = 12;
        rcsBar.WarningStart01 = 0.36f;
        rcsBar.DangerStart01 = 0.65f;
        AvLay.Place(rcsBar.rectTransform, 10f, botH - 30f, leftW - 20f, 18f);

        AvFrame modeCard = AvFrame.Add(content, "ModeCard", default);
        modeCard.TacticalCut = 6f;
        modeCard.Stroke = 1f;
        modeCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(modeCard.rectTransform, rightX, botY, rightW, botH);

        float cellH = (botH - 18f) * 0.5f;
        bay3ModeVal = MakeStatCell(modeCard.rectTransform, "Bay3Mode", 8f, 6f, rightW - 16f, cellH, "BAY 3 / RAMP", "CLOSED");
        preOpenVal = MakeStatCell(modeCard.rectTransform, "PreOpen", 8f, 12f + cellH, rightW - 16f, cellH, "DOOR MODE", "AUTO LO");

        ApplyLayerRecursive(salvoCanvas.transform);
    }

    private void BuildEngDisplay(in CockpitThemeSpec spec)
    {
        engCanvas = CreateWorldCanvas("CB43EngCanvas", engHost, out RectTransform rootRt);
        engShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "CB43EngShell", CanvasW, CanvasH, in spec,
            pageTitle: "3-STRM / EW", callsign: "CB-43", softkeys: EngSoftkeys, railFraction: 0f);
        engShell.SetSoftkey(0, EngSoftkeys[0], active: true);
        engShell.SetHeaderStatus("3-STRM ECO", AlertSeverity.Nominal);

        RectTransform content = engShell.Content;
        float cw = engShell.Layout.Content.W;
        float ch = engShell.Layout.Content.H;
        float gap = 8f;
        float leftW = Mathf.Floor(cw * 0.54f);
        float rightX = leftW + gap;
        float rightW = cw - rightX;

        // Left card: 4x Adaptive-Cycle Engine Thrust Ribbons + Live 3-Stream Regime Pill.
        AvFrame propCard = AvFrame.Add(content, "PropCard", default);
        propCard.TacticalCut = 6f;
        propCard.Stroke = 1f;
        propCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(propCard.rectTransform, 0f, 0f, leftW, ch);

        TextMeshProUGUI propHdr = AircraftCockpitUiKit.MakeLabel(propCard.rectTransform, "PropHdr", AvTextRole.Micro, "QUAD 3-STREAM TURBOFANS", palette.Dim);
        AvLay.Place(propHdr.rectTransform, 10f, 6f, leftW - 20f, 16f);

        float pad = 10f;
        float innerW = leftW - pad * 2f;
        string[] engNames = { "E1 PORT OUT", "E2 PORT IN", "E3 STBD IN", "E4 STBD OUT" };
        for (int i = 0; i < Cb43Domain.EngineCount; i++)
        {
            float y = 28f + i * 44f;
            TextMeshProUGUI lbl = AircraftCockpitUiKit.MakeLabel(propCard.rectTransform, "ELbl" + i, AvTextRole.Micro, engNames[i], palette.Dim);
            AvLay.Place(lbl.rectTransform, pad, y, 120f, 16f);
            engPctTexts[i] = AircraftCockpitUiKit.MakeLabel(propCard.rectTransform, "EPct" + i, AvTextRole.DataStrong, "0%", palette.Ink, TextAlignmentOptions.MidlineRight);
            AvLay.Place(engPctTexts[i].rectTransform, leftW - pad - 56f, y, 56f, 16f);

            engBars[i] = AnimatedBarGauge.Create(propCard.rectTransform, "EBar" + i, in palette, thrustRibbon: true);
            engBars[i].WarningStart01 = 0.80f;
            engBars[i].DangerStart01 = 0.94f;
            AvLay.Place(engBars[i].rectTransform, pad, y + 18f, innerW, 18f);
        }

        regimePillBg = MakePill(propCard.rectTransform, "RegimePill", pad, ch - 58f, innerW, 28f, palette.Ready, out regimePillText, "3-STRM ECO", palette.Ground);
        regimeSubText = AircraftCockpitUiKit.MakeLabel(propCard.rectTransform, "RegimeSub", AvTextRole.Micro, "FUEL -28% // IR -35%", palette.Primary, TextAlignmentOptions.Center);
        AvLay.Place(regimeSubText.rectTransform, pad, ch - 24f, innerW, 18f);

        // Right card: Wing Sweep, Internal Fuel, and AN/AAQ-45 DIRCM Capacitor.
        AvFrame sysCard = AvFrame.Add(content, "SysCard", default);
        sysCard.TacticalCut = 6f;
        sysCard.Stroke = 1f;
        sysCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(sysCard.rectTransform, rightX, 0f, rightW, ch);

        float rInnerW = rightW - 20f;
        TextMeshProUGUI swHdr = AircraftCockpitUiKit.MakeLabel(sysCard.rectTransform, "SwHdr", AvTextRole.Micro, "WING SWEEP", palette.Dim);
        AvLay.Place(swHdr.rectTransform, 10f, 10f, 110f, 16f);
        sweepValText = AircraftCockpitUiKit.MakeLabel(sysCard.rectTransform, "SwVal", AvTextRole.DataStrong, "15\u00B0", palette.Primary, TextAlignmentOptions.MidlineRight);
        AvLay.Place(sweepValText.rectTransform, rightW - 72f, 10f, 62f, 16f);
        sweepBar = AnimatedBarGauge.Create(sysCard.rectTransform, "SwBar", in palette, thrustRibbon: false);
        sweepBar.Segments = 10;
        sweepBar.WarningStart01 = 0.99f;
        sweepBar.DangerStart01 = 1.01f;
        AvLay.Place(sweepBar.rectTransform, 10f, 30f, rInnerW, 18f);

        TextMeshProUGUI flHdr = AircraftCockpitUiKit.MakeLabel(sysCard.rectTransform, "FlHdr", AvTextRole.Micro, "INT FUEL 86T", palette.Dim);
        AvLay.Place(flHdr.rectTransform, 10f, 64f, 110f, 16f);
        fuelValText = AircraftCockpitUiKit.MakeLabel(sysCard.rectTransform, "FlVal", AvTextRole.DataStrong, "100%", palette.Ready, TextAlignmentOptions.MidlineRight);
        AvLay.Place(fuelValText.rectTransform, rightW - 72f, 64f, 62f, 16f);
        fuelBar = AnimatedBarGauge.Create(sysCard.rectTransform, "FlBar", in palette, thrustRibbon: false);
        fuelBar.Segments = 10;
        fuelBar.WarningStart01 = 0.99f;
        fuelBar.DangerStart01 = 1.01f;
        AvLay.Place(fuelBar.rectTransform, 10f, 84f, rInnerW, 18f);

        TextMeshProUGUI drHdr = AircraftCockpitUiKit.MakeLabel(sysCard.rectTransform, "DrHdr", AvTextRole.Micro, "AAQ-45 DIRCM", palette.Dim);
        AvLay.Place(drHdr.rectTransform, 10f, 124f, 120f, 16f);
        dircmValText = AircraftCockpitUiKit.MakeLabel(sysCard.rectTransform, "DrVal", AvTextRole.DataStrong, "100%", palette.Ready, TextAlignmentOptions.MidlineRight);
        AvLay.Place(dircmValText.rectTransform, rightW - 72f, 124f, 62f, 16f);
        dircmBar = AnimatedBarGauge.Create(sysCard.rectTransform, "DrBar", in palette, thrustRibbon: false);
        dircmBar.Segments = 10;
        dircmBar.WarningStart01 = 0.99f;
        dircmBar.DangerStart01 = 1.01f;
        AvLay.Place(dircmBar.rectTransform, 10f, 144f, rInnerW, 20f);

        dircmPillBg = MakePill(sysCard.rectTransform, "DircmPill", 10f, ch - 58f, rInnerW, 28f, palette.Ready, out dircmPillText, "DIRCM RDY", palette.Ground);
        TextMeshProUGUI ewFoot = AircraftCockpitUiKit.MakeLabel(sysCard.rectTransform, "EwFoot", AvTextRole.Micro, "IR QCL 1.6KM // ECM 500KJ", palette.Dim, TextAlignmentOptions.Center);
        AvLay.Place(ewFoot.rectTransform, 10f, ch - 24f, rInnerW, 18f);

        ApplyLayerRecursive(engCanvas.transform);
    }

    private Image MakePill(RectTransform parent, string name, float x, float y, float w, float h, Color bg, out TextMeshProUGUI label, string text, Color textColor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)) { layer = cockpitLayer };
        go.transform.SetParent(parent, false);
        Image img = go.GetComponent<Image>();
        img.color = bg;
        img.raycastTarget = false;
        AvLay.Place(img.rectTransform, x, y, w, h);

        label = AircraftCockpitUiKit.MakeLabel(img.rectTransform, "Text", AvTextRole.DataStrong, text, textColor, TextAlignmentOptions.Center);
        AvLay.Fill(label.rectTransform);
        return img;
    }

    private TextMeshProUGUI MakeStatCell(RectTransform parent, string name, float x, float y, float w, float h, string title, string initial)
    {
        AvFrame cell = AvFrame.Add(parent, name, default);
        cell.TacticalCut = 4f;
        cell.Stroke = 1f;
        cell.Paint(palette.Ground, palette.Hairline);
        AvLay.Place(cell.rectTransform, x, y, w, h);

        TextMeshProUGUI hdr = AircraftCockpitUiKit.MakeLabel(cell.rectTransform, "Hdr", AvTextRole.Micro, title, palette.Dim);
        AvLay.Place(hdr.rectTransform, 8f, 4f, w - 16f, 15f);

        TextMeshProUGUI val = AircraftCockpitUiKit.MakeLabel(cell.rectTransform, "Val", AvTextRole.DataStrong, initial, palette.Ink);
        AvLay.Place(val.rectTransform, 8f, h - 22f, w - 16f, 18f);
        return val;
    }

    private void LateUpdate()
    {
        if (aircraft == null || !GameManager.IsLocalAircraft(aircraft))
        {
            if (pfdCanvas != null && pfdCanvas.enabled) pfdCanvas.enabled = false;
            if (salvoCanvas != null && salvoCanvas.enabled) salvoCanvas.enabled = false;
            if (engCanvas != null && engCanvas.enabled) engCanvas.enabled = false;
            return;
        }
        if (!uiBuilt)
        {
            if (Application.isBatchMode || GameManager.IsHeadless) return;
            BuildAllDisplays();
        }
        bool insideVisible = aircraft.cockpitRenderers != null && aircraft.cockpitRenderers.Length > 0 &&
                             aircraft.cockpitRenderers[0] != null && aircraft.cockpitRenderers[0].enabled;
        bool powered = !aircraft.disabled && aircraft.Ignition && (cockpitPart == null || !cockpitPart.IsDetached());
        bool show = insideVisible && powered;

        if (pfdCanvas != null && pfdCanvas.enabled != show) pfdCanvas.enabled = show;
        if (salvoCanvas != null && salvoCanvas.enabled != show) salvoCanvas.enabled = show;
        if (engCanvas != null && engCanvas.enabled != show) engCanvas.enabled = show;
        if (!show) return;

        if (systems == null) systems = aircraft.GetComponent<Cb43Systems>();
        float dt = Time.unscaledDeltaTime;

        // Smooth frame-rate animation on live PFD artificial horizon + bar gauges
        if (pfdAttVector != null) DrawPfdAttitude();
        if (systems != null)
        {
            float[] thr = systems.EngineThrust01;
            for (int i = 0; i < engBars.Length && i < thr.Length; i++)
                if (engBars[i] != null) engBars[i].Step(thr[i], dt);
            if (sweepBar != null) sweepBar.Step(systems.SweepFraction, dt);
            if (dircmBar != null) dircmBar.Step(systems.DircmCharge01, dt);
            if (rcsBar != null) rcsBar.Step(Mathf.Clamp01(systems.LiveRcs / 1.80f), dt);
        }
        if (fuelBar != null) fuelBar.Step(Mathf.Clamp01(aircraft.GetFuelLevel()), dt);

        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + RefreshIntervalS;
        RefreshReadouts();
    }

    private void DrawPfdAttitude()
    {
        AvQuadBuffer b = pfdAttVector.Buffer;
        b.Clear();

        float w = pfdAttW;
        float h = pfdAttH;
        float cx = w * 0.5f;
        float cy = h * 0.5f;

        Vector3 fwd = aircraft.transform.forward;
        Vector3 right = aircraft.transform.right;
        float pitchDeg = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
        // Positive rollRad for right-wing-down bank (-right.y > 0) tilts the Y-up horizon line CCW (right-up/left-down)
        // matching the outside horizon and CB43Instruments.shader's standby ADI.
        float rollRad = Mathf.Atan2(-right.y, aircraft.transform.up.y);
        float c = Mathf.Cos(rollRad);
        float s = Mathf.Sin(rollRad);
        float pxPerDeg = h / 56f;

        Rgba skyCol = palette.Primary.ToRgba();
        Rgba gndCol = palette.Caution.ToRgba();
        Rgba inkCol = palette.Ink.ToRgba();
        Rgba dimCol = palette.Hairline.ToRgba();

        // Main horizon line (0 deg) + pitch ladder rungs (-20, -10, +10, +20 deg) strictly clipped inside attBox!
        for (int pDeg = -20; pDeg <= 20; pDeg += 10)
        {
            float dy = (pDeg - pitchDeg) * pxPerDeg;
            float halfLen = pDeg == 0 ? w * 0.44f : (Mathf.Abs(pDeg) == 10 ? 36f : 24f);
            float lw = pDeg == 0 ? 2.4f : 1.5f;
            Rgba col = pDeg < 0 ? gndCol : skyCol;
            if (pDeg == 0)
            {
                DrawClippedLine(b, cx + (-halfLen * c - dy * s), cy + (-halfLen * s + dy * c),
                                   cx + ( halfLen * c - dy * s), cy + ( halfLen * s + dy * c), lw, col, 6f, 6f, w - 6f, h - 6f);
            }
            else
            {
                float gap = 14f;
                DrawClippedLine(b, cx + (-halfLen * c - dy * s), cy + (-halfLen * s + dy * c),
                                   cx + (-gap * c - dy * s),     cy + (-gap * s + dy * c),     lw, col, 6f, 6f, w - 6f, h - 6f);
                DrawClippedLine(b, cx + ( gap * c - dy * s),     cy + ( gap * s + dy * c),
                                   cx + ( halfLen * c - dy * s), cy + ( halfLen * s + dy * c), lw, col, 6f, 6f, w - 6f, h - 6f);
            }
        }

        // Top bank scale ticks (-45, -30, -15, 0, +15, +30, +45) + rotating bank pointer
        float rArc = Mathf.Min(cx, cy) - 10f;
        for (int aDeg = -45; aDeg <= 45; aDeg += 15)
        {
            float a = aDeg * Mathf.Deg2Rad;
            float sa = Mathf.Sin(a), ca = Mathf.Cos(a);
            float rIn = aDeg == 0 ? rArc - 9f : rArc - 5f;
            AvStrokes.Line(b, cx + sa * rIn, cy + ca * rIn, cx + sa * rArc, cy + ca * rArc, aDeg == 0 ? 2f : 1.2f, dimCol);
        }
        float bankClamp = Mathf.Clamp(rollRad, -0.82f, 0.82f);
        float sb = Mathf.Sin(bankClamp), cb = Mathf.Cos(bankClamp);
        AvStrokes.Line(b, cx + sb * (rArc - 13f), cy + cb * (rArc - 13f), cx + sb * (rArc - 4f), cy + cb * (rArc - 4f), 2.4f, inkCol);

        // Fixed aircraft waterline boresight wings & center dot
        AvStrokes.Line(b, cx - 32f, cy, cx - 10f, cy, 2.6f, inkCol);
        AvStrokes.Line(b, cx - 10f, cy, cx - 10f, cy - 6f, 2.6f, inkCol);
        AvStrokes.Line(b, cx + 10f, cy, cx + 32f, cy, 2.6f, inkCol);
        AvStrokes.Line(b, cx + 10f, cy, cx + 10f, cy - 6f, 2.6f, inkCol);
        AvStrokes.Line(b, cx - 2.5f, cy, cx + 2.5f, cy, 3.0f, inkCol);

        pfdAttVector.Commit();
    }

    private static void DrawClippedLine(
        AvQuadBuffer b,
        float x0, float y0, float x1, float y1,
        float width, Rgba col,
        float xmin, float ymin, float xmax, float ymax)
    {
        float dx = x1 - x0;
        float dy = y1 - y0;
        float t0 = 0f, t1 = 1f;
        if (!ClipEdge(-dx, x0 - xmin, ref t0, ref t1)) return;
        if (!ClipEdge( dx, xmax - x0, ref t0, ref t1)) return;
        if (!ClipEdge(-dy, y0 - ymin, ref t0, ref t1)) return;
        if (!ClipEdge( dy, ymax - y0, ref t0, ref t1)) return;
        AvStrokes.Line(b, x0 + t0 * dx, y0 + t0 * dy, x0 + t1 * dx, y0 + t1 * dy, width, col);
    }

    private static bool ClipEdge(float p, float q, ref float t0, ref float t1)
    {
        if (Mathf.Abs(p) < 1e-6f) return q >= 0f;
        float r = q / p;
        if (p < 0f)
        {
            if (r > t1) return false;
            if (r > t0) t0 = r;
        }
        else
        {
            if (r < t0) return false;
            if (r < t1) t1 = r;
        }
        return true;
    }

    private void RefreshReadouts()
    {
        if (systems == null) return;

        // --- MFD 1: Live Primary Flight Display ---
        if (pfdShell != null)
        {
            int iasKmh = Mathf.Clamp(Mathf.RoundToInt(aircraft.speed * 3.6f), 0, IasCache.Length - 1);
            if (pfdIasText != null) pfdIasText.text = IasCache[iasKmh];
            int machIdx = Mathf.Clamp(Mathf.RoundToInt(aircraft.speed / LevelInfo.GetSpeedOfSound(aircraft.GlobalPosition().y) * 100f), 0, MachCache.Length - 1);
            if (pfdMachText != null) pfdMachText.text = MachCache[machIdx];

            Vector3 localVel = aircraft.rb != null ? aircraft.transform.InverseTransformDirection(aircraft.rb.linearVelocity) : Vector3.forward;
            float aoaDeg = localVel.z > 5f ? Mathf.Atan2(-localVel.y, localVel.z) * Mathf.Rad2Deg : 0f;
            int aoaIdx = Mathf.Clamp(Mathf.RoundToInt(aoaDeg) + 30, 0, AoaCache.Length - 1);
            if (pfdAoaText != null) pfdAoaText.text = AoaCache[aoaIdx];

            float mslAlt = Datum.origin != null ? aircraft.transform.position.y - Datum.origin.position.y : aircraft.GlobalPosition().y;
            int altIdx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(0f, mslAlt) * 0.1f), 0, AltCache.Length - 1);
            if (pfdAltText != null) pfdAltText.text = AltCache[altIdx];
            int aglIdx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(0f, aircraft.radarAlt) * 0.1f), 0, AltCache.Length - 1);
            if (pfdAglText != null) pfdAglText.text = AltCache[aglIdx];

            float vsiMs = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
            int vsiIdx = Mathf.Clamp(Mathf.RoundToInt(vsiMs) + 200, 0, VsiCache.Length - 1);
            if (pfdVsiText != null) pfdVsiText.text = VsiCache[vsiIdx];

            int hdg = Mathf.RoundToInt(Mathf.Repeat(aircraft.transform.eulerAngles.y, 360f)) % 360;
            if (pfdHdgText != null) pfdHdgText.text = HdgCache[hdg];

            bool gearDn = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;
            if (pfdGearBg != null && pfdGearText != null)
            {
                pfdGearBg.color = gearDn ? palette.Caution : palette.Ready;
                pfdGearText.text = gearDn ? "GEAR DN" : "GEAR UP";
            }
            if (pfdSweepBg != null && pfdSweepText != null)
            {
                int swpDeg = Mathf.Clamp(Mathf.RoundToInt(systems.SweepAngleDeg), 0, 90);
                if (swpDeg != lastPfdSwpDeg)
                {
                    lastPfdSwpDeg = swpDeg;
                    bool swept = swpDeg >= 55;
                    pfdSweepBg.color = swept ? palette.Ready : palette.Primary;
                    pfdSweepText.text = swept ? "SWEPT " + DegCache[swpDeg] : "WING " + DegCache[swpDeg];
                }
            }
            pfdShell.SetHeaderStatus(aircraft.radarAlt < 120f && !gearDn ? "LOW ALT" : "FBW NORM",
                aircraft.radarAlt < 120f && !gearDn ? AlertSeverity.Caution : AlertSeverity.Nominal);
        }

        // --- MFD 3: Stores / Bays / RCS ---
        if (salvoShell != null)
        {
            RefreshBaySlots();
            SetDoorBadge(0, systems.Bay1Open, false);
            SetDoorBadge(1, systems.Bay2Open, false);
            SetDoorBadge(2, systems.Bay3Open, systems.RampOpen);

            int rcsIdx = Mathf.Clamp(Mathf.RoundToInt(systems.LiveRcs * 100f), 0, RcsCache.Length - 1);
            string rcsStr = RcsCache[rcsIdx];
            if (rcsValueText != null) rcsValueText.text = rcsStr;

            bool bloom = systems.AnyBayOpen || systems.RampOpen;
            if (bloom)
            {
                salvoShell.SetHeaderStatus("BLOOM " + rcsStr, AlertSeverity.Caution);
                if (rcsValueText != null) rcsValueText.color = palette.Caution;
                if (rcsPillBg != null) rcsPillBg.color = palette.Caution;
                if (rcsPillText != null) rcsPillText.text = "RCS BLOOM";
            }
            else if (systems.LiveRcs <= 0.28f)
            {
                salvoShell.SetHeaderStatus("LO " + rcsStr, AlertSeverity.Nominal);
                if (rcsValueText != null) rcsValueText.color = palette.Ready;
                if (rcsPillBg != null) rcsPillBg.color = palette.Ready;
                if (rcsPillText != null) rcsPillText.text = "SWEPT LO";
            }
            else
            {
                salvoShell.SetHeaderStatus("CRZ " + rcsStr, AlertSeverity.Nominal);
                if (rcsValueText != null) rcsValueText.color = palette.Primary;
                if (rcsPillBg != null) rcsPillBg.color = palette.Primary;
                if (rcsPillText != null) rcsPillText.text = "CRUISE LO";
            }

            if (bay3ModeVal != null)
            {
                bool skyOut = SkywellBoard.Views.TryGetValue(aircraft.persistentID.Id, out SkywellView sv) && sv.State != TenderState.Stowed;
                bay3ModeVal.text = skyOut ? "SW-02 OUT" : (systems.RampOpen ? "RAMP OPEN" : "RAMP SHUT");
                bay3ModeVal.color = skyOut ? palette.Primary : (systems.RampOpen ? palette.Caution : palette.Ready);
            }
            if (preOpenVal != null)
            {
                preOpenVal.text = systems.PreOpenBays ? "HELD OPEN" : "AUTO LO";
                preOpenVal.color = systems.PreOpenBays ? palette.Caution : palette.Ready;
            }
        }

        // --- MFD 4: Quad 3-Stream Propulsion & EW / DIRCM ---
        if (engShell != null)
        {
            float[] thr = systems.EngineThrust01;
            for (int i = 0; i < engPctTexts.Length && i < thr.Length; i++)
            {
                if (engPctTexts[i] == null) continue;
                int pct = Mathf.Clamp(Mathf.RoundToInt(thr[i] * 100f), 0, 100);
                engPctTexts[i].text = PctCache[pct];
            }

            string regime = systems.PropulsionRegime;
            bool isAb = string.Equals(regime, "REHEAT AB", StringComparison.Ordinal);
            bool isEco = string.Equals(regime, "3-STRM ECO", StringComparison.Ordinal);
            engShell.SetHeaderStatus(regime, isAb ? AlertSeverity.Caution : AlertSeverity.Nominal);
            if (regimePillBg != null) regimePillBg.color = isAb ? palette.Caution : (isEco ? palette.Ready : palette.Primary);
            if (regimePillText != null) regimePillText.text = regime;
            if (regimeSubText != null)
                regimeSubText.text = isAb ? "MAX 1008 KN // HI IR" : (isEco ? "FUEL -28% // IR -35%" : "DRY SUPERCRUISE");

            if (sweepValText != null)
            {
                int deg = Mathf.Clamp(Mathf.RoundToInt(systems.SweepAngleDeg), 0, 90);
                sweepValText.text = DegCache[deg];
            }
            if (fuelValText != null)
            {
                int fuelPct = Mathf.Clamp(Mathf.RoundToInt(aircraft.GetFuelLevel() * 100f), 0, 100);
                fuelValText.text = PctCache[fuelPct];
                fuelValText.color = fuelPct <= 18 ? palette.Danger : (fuelPct <= 30 ? palette.Caution : palette.Ready);
            }
            if (dircmValText != null)
            {
                int drPct = Mathf.Clamp(Mathf.RoundToInt(systems.DircmCharge01 * 100f), 0, 100);
                dircmValText.text = PctCache[drPct];
            }
            if (dircmPillBg != null && dircmPillText != null)
            {
                dircmPillText.text = systems.DircmStatusLabel;
                dircmPillBg.color = systems.DircmLasing ? palette.Primary
                    : (systems.DircmOverheated ? palette.Caution
                    : (systems.DircmEnabled ? palette.Ready : palette.Dim));
            }
        }
    }

    private void SetDoorBadge(int bayIdx, bool doorOpen, bool rampIsOpen)
    {
        if (bayDoorBadgeBg[bayIdx] == null || bayDoorBadgeText[bayIdx] == null) return;
        if (rampIsOpen)
        {
            bayDoorBadgeBg[bayIdx].color = palette.Primary;
            bayDoorBadgeText[bayIdx].text = "RAMP OUT";
        }
        else if (doorOpen)
        {
            bayDoorBadgeBg[bayIdx].color = palette.Caution;
            bayDoorBadgeText[bayIdx].text = "OPEN";
        }
        else
        {
            bayDoorBadgeBg[bayIdx].color = palette.Ready;
            bayDoorBadgeText[bayIdx].text = "SHUT";
        }
    }

    private void RefreshBaySlots()
    {
        if (aircraft.loadout == null || aircraft.loadout.mounts == null || aircraft.loadout.mounts.Count < Cb43Domain.HardpointSetCount)
            return;

        bool combLoaded = HasLoadedMount(Cb43Domain.CombinedBay12Slot, out string combName, out int combAmmo);
        if (combLoaded)
        {
            SetBayText(0, combName, combAmmo);
            SetBayText(1, "COMBINED", combAmmo);
        }
        else
        {
            ReadSlotToBay(Cb43Domain.Bay1Slot, 0);
            ReadSlotToBay(Cb43Domain.Bay2Slot, 1);
        }

        if (HasLoadedMount(Cb43Domain.Bay3SkywellSlot, out _, out _))
        {
            if (bayWpnText[2] != null) bayWpnText[2].text = "SW-02";
            if (bayAmmoText[2] != null) bayAmmoText[2].text = "TANKER";
        }
        else if (HasLoadedMount(Cb43Domain.Bay3CargoSlot, out string cargoName, out int cargoAmmo))
        {
            SetBayText(2, cargoName, cargoAmmo);
        }
        else
        {
            ReadSlotToBay(Cb43Domain.Bay3WeaponsSlot, 2);
        }
    }

    private void ReadSlotToBay(int slotIdx, int bayIdx)
    {
        if (HasLoadedMount(slotIdx, out string name, out int ammo))
            SetBayText(bayIdx, name, ammo);
        else
            SetBayText(bayIdx, "EMPTY", 0);
    }

    private void SetBayText(int bayIdx, string name, int ammo)
    {
        if (bayWpnText[bayIdx] != null) bayWpnText[bayIdx].text = name;
        if (bayAmmoText[bayIdx] != null)
        {
            int clamped = Mathf.Clamp(ammo, 0, CountCache.Length - 1);
            bayAmmoText[bayIdx].text = CountCache[clamped];
            bayAmmoText[bayIdx].color = ammo > 0 ? palette.Primary : palette.Dim;
        }
    }

    private bool HasLoadedMount(int slotIdx, out string shortName, out int ammo)
    {
        shortName = "EMPTY";
        ammo = 0;
        if (aircraft.loadout == null || aircraft.loadout.mounts == null || slotIdx < 0 || slotIdx >= aircraft.loadout.mounts.Count)
            return false;
        WeaponMount mount = aircraft.loadout.mounts[slotIdx].WeaponMount;
        if (mount == null) return false;
        WeaponInfo info = mount.info;
        shortName = info != null && !string.IsNullOrEmpty(info.shortName)
            ? info.shortName
            : (string.IsNullOrEmpty(mount.mountName) ? "STORES" : mount.mountName);
        if (shortName.Length > 10) shortName = shortName.Substring(0, 10);

        HardpointSet[] sets = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
        if (aircraft.weaponStations != null && info != null && sets != null && slotIdx < sets.Length && sets[slotIdx] != null)
        {
            // The game makes one station per weapon type: count only the weapons hung in this bay.
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation st = aircraft.weaponStations[i];
                if (st == null || st.WeaponInfo != info) continue;
                for (int w = 0; w < st.Weapons.Count; w++)
                {
                    Weapon weapon = st.Weapons[w];
                    if (weapon != null && sets[slotIdx].hardpoints.Contains(weapon.hardpoint))
                        ammo += Mathf.Max(0, weapon.GetAmmoTotal());
                }
            }
        }
        return true;
    }
}
