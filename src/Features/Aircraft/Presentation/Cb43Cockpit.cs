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
        UnitPart cockpitPart = AircraftCockpitUiKit.ResolvePart(nodes, "Fuselage_Fwd", "Fuselage_Mid");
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

        Renderer oldScreen = cockpit.tacScreenRender;
        Renderer tacRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Tacscreen");
        if (tacRenderer == null) tacRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "PfdDisplay_L");
        int cockpitLayer = oldScreen != null ? oldScreen.gameObject.layer : cockpit.gameObject.layer;

        if (oldScreen != null && tacRenderer != null && oldScreen.sharedMaterial != null)
        {
            tacRenderer.sharedMaterial = oldScreen.sharedMaterial;
            cockpit.tacScreenRender = tacRenderer;
        }
        cockpit.aircraft = aircraft;

        AircraftCockpitUiKit.RefitMapAndStatusDisplay(
            aircraft, parameters, Cb43Visuals.LoadMapIcon(), Cb43Visuals.LoadAirframeDiagram(),
            "BS_CB43_StatusDisplay", setFriendlyHostile: true);
        BindControls(aircraft, cockpit, nodes);
        AircraftCockpitUiKit.BindWarning(aircraft, AircraftCockpitUiKit.FindRenderer(nodes, "WarningLights"), cockpitLayer, "CB43_TerrainWarnSink");
        BindCanopyAndGlass(aircraft, cockpitPart, nodes);
        TextMeshPro clockReadout = CreateClockReadout(aircraft, nodes, cockpitLayer);
        BindLightingAndInstruments(aircraft, cockpit, cockpitPart, nodes, cockpitLayer, clockReadout);
        Cb43AvionicsDisplay.Install(aircraft, cockpitPart, nodes);
        ConfigureRenderVisibility(aircraft, cockpitPart, nodes, cockpitLayer, clockReadout);
    }

    private static void SeatCrew(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        Transform seat1 = AircraftCockpitUiKit.ResolveNode(nodes, "PilotSeat_1", "pilot");
        Transform seat2 = AircraftCockpitUiKit.ResolveNode(nodes, "PilotSeat_2", "pilot_R");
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

            // Strip any duplicated donor ejection-seat shell renderers so only our own seat renders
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
        Transform stickL = AircraftCockpitUiKit.ResolveNode(nodes, "Stick_L", "Stick");
        Transform stickR = AircraftCockpitUiKit.ResolveNode(nodes, "Stick_R", "Stick_WSO");
        if (stickL != null)
            sticks.Add(new Cockpit.Joystick { transform = AircraftCockpitUiKit.MotionPivot(stickL, aircraft, "CB43StickMotion_L", -aircraft.transform.up * StickPivotDrop), range = 12f });
        if (stickR != null)
            sticks.Add(new Cockpit.Joystick { transform = AircraftCockpitUiKit.MotionPivot(stickR, aircraft, "CB43StickMotion_R", -aircraft.transform.up * StickPivotDrop), range = 12f });
        if (sticks.Count > 0) cockpit.joysticks = sticks.ToArray();

        Transform throttleNode = AircraftCockpitUiKit.ResolveNode(nodes, "Throttle_Quad", "Throttle");
        if (throttleNode != null)
        {
            Transform throttle = AircraftCockpitUiKit.MotionPivot(throttleNode, aircraft, "CB43ThrottleMotion", Vector3.zero);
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
                seat.centreStick = true;
                seat.stickPalm = new Vector3(0f, 0.262f, -0.012f);
                seat.throttlePalm = new Vector3(index == 0 ? -0.050f : 0.050f, 0.118f, -0.004f);
                seat.stickElbow = new Vector3(index == 0 ? -0.36f : 0.36f, -0.66f, 0.02f);
                seat.kneeRest = new Vector3(0.20f, -0.92f, 0.38f);
                seat.ankleRest = new Vector3(0.135f, -1.38f, 0.66f);
            }
            BindSeatIk("CamPoint", 0, stickL);
            if (nodes.ContainsKey("CopilotCamPoint")) BindSeatIk("CopilotCamPoint", 1, stickR);
        }
    }

    private static void BindCanopyAndGlass(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        Canopy[] donors = aircraft.GetComponentsInChildren<Canopy>(true);
        Canopy primary = donors.Length > 0 ? donors[0] : null;
        if (primary == null || !(cockpitPart is AeroPart aeroPart)) return;

        for (int i = 1; i < donors.Length; i++)
            if (donors[i] != null) Object.DestroyImmediate(donors[i]);

        Transform glass = AircraftCockpitUiKit.ResolveNode(nodes, "Windscreen_Glass", "Canopy");
        if (glass == null) return;

        var hatchProxy = new GameObject("CB43_EjectionHatch") { layer = primary.gameObject.layer };
        hatchProxy.transform.SetParent(cockpitPart.transform, false);
        hatchProxy.transform.SetPositionAndRotation(glass.position + aircraft.transform.up * 0.35f, aircraft.transform.rotation);
        BoxCollider hatchBox = hatchProxy.AddComponent<BoxCollider>();
        hatchBox.center = Vector3.zero;
        hatchBox.size = new Vector3(2.40f, 0.25f, 1.60f);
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
        AircraftCockpitUiKit.AddRenderer(nodes, "Windscreen_Glass", glassRenderers);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy_InternalView", glassRenderers);
        primary.glassRenderers = glassRenderers.ToArray();
        aircraft.canopies = new[] { primary };
    }

    private static TextMeshPro CreateClockReadout(Aircraft aircraft, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        if (!nodes.TryGetValue("Cockpit_Clock", out Transform clock) || clock == null) return null;
        if (!clock.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) return null;

        Vector3 dirToPilot = aircraft.transform.TransformDirection(new Vector3(0f, 0.30f, -0.954f));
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
            Transform fallback = AircraftCockpitUiKit.ResolveNode(nodes, "Cockpit_Interior");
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

        var displayRenderers = new List<Renderer>(1);
        // The screens belong to CockpitGlass; only the round standby dials are turned from here.
        AircraftCockpitUiKit.AddRenderer(nodes, "Cockpit_Emit_Gauges", displayRenderers);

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

        foreach (string key in new[]
        {
            "Canopy_InternalView", "Canopy_Frame_Int",
            "Cockpit_Emit_Gauges", "Cockpit_Emit_Lamps",
            "Cockpit_GearLock_F", "Cockpit_GearLock_L", "Cockpit_GearLock_R",
            "Tacscreen", "PfdDisplay_L", "PfdDisplay_R", "SalvoDisplay", "WsoDisplay",
            "MFD_3", "MFD_4", "Crew_1", "Crew_2", "Crew_3",
            "Stick_L", "Stick_R", "Throttle_Quad",
        })
            AddInside(AircraftCockpitUiKit.FindRenderer(nodes, key));
        if (clockReadout != null && clockReadout.renderer != null)
            AddInside(clockReadout.renderer);

        var exteriorList = new List<Renderer>(4);
        AircraftCockpitUiKit.AddRenderer(nodes, "Windscreen_Glass", exteriorList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Cockpit_Ext", exteriorList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Fuselage_Fwd_Struct", exteriorList);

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
        AircraftCockpitUiKit.BindGearLampsFromMounts(nodes, out legs, out gearLamps);
        ApplyLights(false, false);
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponentInParent<Aircraft>();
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

        AircraftCockpitUiKit.UpdateGearLockLamps(aircraft, powered, legs, gearLamps);

        // 2. Live overhead Zulu UTC clock (HH:MM:SS).
        if (clockReadout != null)
        {
            if (!powered)
            {
                if (shownSecond != -2)
                {
                    shownSecond = -2;
                    clockReadout.SetText(string.Empty);
                }
            }
            else
            {
                int second = level != null ? Mathf.FloorToInt(Mathf.Repeat(level.NetworktimeOfDay, 24f) * 3600f) % 86400 : -1;
                if (second != shownSecond)
                {
                    shownSecond = second;
                    if (second < 0) clockReadout.SetText(string.Empty);
                    else clockReadout.SetText("{0:00}:{1:00}:{2:00}", second / 3600, second / 60 % 60, second % 60);
                }
            }
        }

        // 3. Standby instruments, drawn by CB43Instruments.shader: attitude, speed, height, compass, clock.
        if (displays == null || displays.Length == 0) return;
        Vector3 localUp = aircraft.transform.InverseTransformDirection(Vector3.up);
        float height = Datum.origin != null ? aircraft.transform.position.y - Datum.origin.position.y : aircraft.GlobalPosition().y;
        float hours = level != null ? Mathf.Repeat(level.NetworktimeOfDay, 24f) : 0f;
        mpb.SetVector(FlightId, new Vector4(aircraft.speed * 3.6f, Mathf.Max(0f, height), aircraft.transform.eulerAngles.y, powered ? 1f : 0f));
        mpb.SetVector(AttitudeId, new Vector4(localUp.x, localUp.y, localUp.z, hours));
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

/// <summary>Feeds the CB-43's displays: roles, bays, hold, tanker, engine regime, laser defence.</summary>
internal sealed class Cb43AvionicsDisplay : MonoBehaviour, ICockpitGlassFeed
{
    [SerializeField] private Aircraft aircraft;

    private Cb43Systems systems;

    internal static void Install(Aircraft owner, UnitPart part, Dictionary<string, Transform> nodes)
    {
        if (owner == null || nodes == null) return;
        owner.gameObject.AddComponent<Cb43AvionicsDisplay>().aircraft = owner;
        CockpitGlass.Install(owner, part, nodes, Cb43Domain.JsonKey);
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        systems = GetComponent<Cb43Systems>();
    }

    public void Feed(GlassData data)
    {
        if (systems == null || aircraft == null) return;
        Cb43Role role = systems.Role;

        Cb43BayPage bay = data.Page<Cb43BayPage>();
        bay.Role = role;
        bay.Open1 = systems.Bay1Open;
        bay.Open2 = systems.Bay2Open;
        bay.Open3 = systems.Bay3Open;
        bay.Ramp = systems.RampOpen;
        bay.Held = systems.PreOpenBays;
        bay.Echo = systems.LiveRcs;
        if (Load(Cb43Domain.CombinedBay12Slot, out bay.Name1, out bay.Count1))
        {
            bay.Name2 = bay.Name1;
            bay.Count2 = bay.Count1;
            bay.Joined = true;
        }
        else
        {
            bay.Joined = false;
            Load(Cb43Domain.Bay1Slot, out bay.Name1, out bay.Count1);
            Load(Cb43Domain.Bay2Slot, out bay.Name2, out bay.Count2);
        }
        if (role == Cb43Role.Tanker) { bay.Name3 = "SKYWELL"; bay.Count3 = 1; }
        else if (!Load(Cb43Domain.Bay3CargoSlot, out bay.Name3, out bay.Count3)) Load(Cb43Domain.Bay3WeaponsSlot, out bay.Name3, out bay.Count3);

        Cb43TankerPage tanker = data.Page<Cb43TankerPage>();
        tanker.Aboard = role == Cb43Role.Tanker;
        tanker.Ramp = systems.RampOpen;
        bool known = SkywellBoard.Views.TryGetValue(aircraft.persistentID.Id, out SkywellView view);
        tanker.GiveKg = !tanker.Aboard ? 0f : known ? view.FuelKg : SkywellService.StockKg(aircraft);
        tanker.Rounds = !tanker.Aboard ? 0 : known ? view.Rounds : SkywellMagazine.Rounds;
        tanker.TenderOut = known && view.State != TenderState.Stowed;
        tanker.Receiver = known && view.Receiver != 0;

        data.Row("ROLE", Cb43Domain.RoleLabel(role));
        data.Row("REGIME", systems.PropulsionRegime, systems.PropulsionRegime == "WATER INJ" ? GlassLevel.Caution : GlassLevel.None);
        data.Row("BAYS", systems.AnyBayOpen ? "OPEN" : "SHUT", systems.AnyBayOpen ? GlassLevel.Caution : GlassLevel.Normal);
        data.Row("RAMP", systems.RampOpen ? "DOWN" : "UP", systems.RampOpen ? GlassLevel.Caution : GlassLevel.Normal);
        data.Row("LASER", !systems.DircmEnabled ? "OFF" : systems.DircmLasing ? "FIRING" : systems.DircmOverheated ? "COOLING" : "READY",
            systems.DircmOverheated ? GlassLevel.Caution : systems.DircmEnabled ? GlassLevel.Normal : GlassLevel.None);
        data.Row("LASER CHARGE", systems.DircmCharge01 * 100f, "%", bar: systems.DircmCharge01);
        if (systems.RampOpen && !tanker.TenderOut && aircraft.speed > Cb43Domain.SkywellAutoReelSpeedMs) data.Alert(GlassLevel.Caution, "RAMP DOWN, TOO FAST");
    }

    /// <summary>What hangs on a station and how much of it is left; the game makes one weapon station per type, so only this station's racks count.</summary>
    private bool Load(int slot, out string label, out int left)
    {
        label = null;
        left = 0;
        if (aircraft.loadout == null || aircraft.loadout.mounts == null || slot >= aircraft.loadout.mounts.Count) return false;
        WeaponMount mount = aircraft.loadout.mounts[slot].WeaponMount;
        if (mount == null) return false;
        WeaponInfo info = mount.info;
        label = info != null && !string.IsNullOrEmpty(info.shortName) ? info.shortName : "LOAD";
        HardpointSet[] sets = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
        if (aircraft.weaponStations == null || info == null || sets == null || slot >= sets.Length || sets[slot] == null) return true;
        for (int i = 0; i < aircraft.weaponStations.Count; i++)
        {
            WeaponStation station = aircraft.weaponStations[i];
            if (station == null || station.WeaponInfo != info) continue;
            for (int w = 0; w < station.Weapons.Count; w++)
            {
                Weapon weapon = station.Weapons[w];
                if (weapon != null && sets[slot].hardpoints.Contains(weapon.hardpoint)) left += Mathf.Max(0, weapon.GetAmmoTotal());
            }
        }
        return true;
    }
}
