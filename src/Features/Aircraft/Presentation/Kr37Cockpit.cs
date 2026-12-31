using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

internal static class Kr37Cockpit
{
    private const float StickPivotDrop = 0.055f;
    private const float ThrottleTravel = 0.14f;
    // The aft hinge lifts the nose of the canopy about Unity's negative X axis.
    private const float CanopyOpenDeg = -42f;

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = AircraftCockpitUiKit.ResolvePart(nodes, "BS_KR37_Fuselage_Cockpit", "BS_KR37_Fuselage_Center");
        if (cockpit == null || cockpitPart == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("KR-37 Rosomakha requires the native cockpit, cockpit part, and pilot.");

        aircraft.cockpit = cockpitPart;
        SeatCrew(aircraft, cockpitPart, nodes);

        if (nodes.TryGetValue("CamPoint", out Transform camPoint) && camPoint != null)
        {
            camPoint.rotation = aircraft.transform.rotation;
            aircraft.cockpitViewPoint = camPoint;
        }
        if (nodes.TryGetValue("WsoCamPoint", out Transform wsoCam) && wsoCam != null)
            wsoCam.rotation = aircraft.transform.rotation;

        Renderer oldScreen = cockpit.tacScreenRender;
        Renderer tacRenderer = nodes.TryGetValue("Tacscreen", out Transform tacNode) && tacNode != null
            ? tacNode.GetComponent<Renderer>()
            : null;
        if (oldScreen == null || tacRenderer == null || oldScreen.sharedMaterial == null)
            throw new InvalidOperationException("KR-37 Rosomakha Tacscreen is missing native material binding.");

        int cockpitLayer = oldScreen.gameObject.layer;
        tacRenderer.sharedMaterial = oldScreen.sharedMaterial;
        cockpit.tacScreenRender = tacRenderer;
        cockpit.aircraft = aircraft;

        Kr37StatusDisplay.RefitStores(aircraft, cockpit);
        Kr37StatusDisplay.RefitMapAndStatus(aircraft, parameters);

        BindControls(aircraft, cockpit, nodes);

        if (nodes.TryGetValue("MissileWarning_Lamp", out Transform warnTf) && warnTf != null)
            AircraftCockpitUiKit.BindWarning(aircraft, warnTf.GetComponent<Renderer>(), cockpitLayer);

        BindCanopy(aircraft, cockpitPart, nodes);
        TintHudCombinerGlass(nodes);
        BindLighting(aircraft, cockpit, cockpitPart, nodes, cockpitLayer, out Kr37CockpitNightLights nightCtrl);
        Kr37AvionicsDisplay.Install(aircraft, cockpitPart, nodes, nightCtrl, cockpitLayer);

        ConfigureRenderVisibility(aircraft, cockpitPart, nodes, cockpitLayer);
    }

    private static void SeatCrew(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        if (!nodes.TryGetValue("pilot", out Transform leftAnchor) || leftAnchor == null)
            throw new InvalidOperationException("KR-37 Rosomakha missing port pilot anchor.");

        Pilot pilotL = aircraft.pilots[0];
        if (pilotL == null) throw new InvalidOperationException("KR-37 donor missing primary Pilot component.");

        Pilot pilotR = null;
        bool hasRightAnchor = nodes.TryGetValue("pilot_R", out Transform rightAnchor) && rightAnchor != null;
        if (aircraft.pilots.Length >= 2 && aircraft.pilots[1] != null)
        {
            pilotR = aircraft.pilots[1];
        }
        else if (hasRightAnchor)
        {
            pilotR = Object.Instantiate(pilotL, pilotL.transform.parent, false);
            pilotR.name = "pilot_WSO";
            EjectionSeat clonedSeat = pilotR.GetComponentInChildren<EjectionSeat>(true);
            if (clonedSeat != null && clonedSeat.transform != pilotR.transform)
                clonedSeat.gameObject.name = "EjectionSeat_WSO";
        }

        Pilot[] crew = pilotR != null ? new[] { pilotL, pilotR } : new[] { pilotL };
        for (int i = 2; i < aircraft.pilots.Length; i++)
        {
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        }
        aircraft.pilots = crew;

        for (int seat = 0; seat < crew.Length; seat++)
        {
            Pilot member = crew[seat];
            if (member == null) continue;
            Transform anchor = seat == 0 ? leftAnchor : rightAnchor;
            DisableStaticPlaceholders(anchor, seat == 0 ? "EjectionSeat" : "EjectionSeat_R", nodes);
            // The seats and anchors grow with the model. Keep the native crew and their ejection rigs full-size.
            member.transform.SetParent(anchor, true);
            member.transform.SetPositionAndRotation(anchor.position, aircraft.transform.rotation);
            member.aircraft = aircraft;
            member.unitPart = cockpitPart;
            if (member.pilotCollider != null) member.pilotCollider.enabled = true;
            foreach (Renderer r in member.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null) r.enabled = true;
            }
        }
    }

    private static void DisableStaticPlaceholders(Transform pilotAnchor, string seatNodeName, Dictionary<string, Transform> nodes)
    {
        StripPlaceholderVisual(pilotAnchor);
        if (nodes != null && !string.IsNullOrEmpty(seatNodeName) &&
            nodes.TryGetValue(seatNodeName, out Transform seatTf) && seatTf != null)
            StripPlaceholderVisual(seatTf);
    }

    private static void StripPlaceholderVisual(Transform node)
    {
        if (node == null) return;
        foreach (Renderer r in node.GetComponents<Renderer>())
        {
            if (r == null) continue;
            r.enabled = false;
            r.forceRenderingOff = true;
            if (r is SkinnedMeshRenderer smr) smr.sharedMesh = null;
            Object.DestroyImmediate(r);
        }
        foreach (MeshFilter mf in node.GetComponents<MeshFilter>())
        {
            if (mf == null) continue;
            mf.sharedMesh = null;
            Object.DestroyImmediate(mf);
        }
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        var sticks = new List<Cockpit.Joystick>(2);
        if (nodes.TryGetValue("Stick", out Transform leftStick) && leftStick != null)
        {
            Transform motion = AircraftCockpitUiKit.MotionPivot(leftStick, aircraft, "KR37StickMotion_L", -aircraft.transform.up * StickPivotDrop);
            sticks.Add(new Cockpit.Joystick { transform = motion, range = 12f });
        }
        if (nodes.TryGetValue("Stick_WSO", out Transform rightStick) && rightStick != null)
        {
            Transform motion = AircraftCockpitUiKit.MotionPivot(rightStick, aircraft, "KR37StickMotion_R", -aircraft.transform.up * StickPivotDrop);
            sticks.Add(new Cockpit.Joystick { transform = motion, range = 12f });
        }
        if (sticks.Count > 0) cockpit.joysticks = sticks.ToArray();

        if (nodes.TryGetValue("Throttle", out Transform throttleNode) && throttleNode != null)
        {
            Transform throttle = AircraftCockpitUiKit.MotionPivot(throttleNode, aircraft, "KR37ThrottleMotion", Vector3.zero);
            if (throttle.parent != null)
                throttle.parent.position -= aircraft.transform.forward * (ThrottleTravel * 0.5f);
            cockpit.throttles = new[]
            {
                new Cockpit.Throttle { transform = throttle, rotation = false, motion = true, range = ThrottleTravel }
            };

            void BindSeat(string view, int index, Transform stick)
            {
                if (stick == null || index >= aircraft.pilots.Length ||
                    !nodes.TryGetValue(view, out Transform eye) || eye == null) return;
                var seat = eye.gameObject.AddComponent<CockpitSeatControls>();
                seat.occupant = aircraft.pilots[index];
                seat.stick = stick;
                seat.throttle = throttleNode;
                seat.stickOnRight = index == 1;
                seat.stickPalm = new Vector3(0f, .344f, -.026f);
                seat.throttlePalm = new Vector3(index == 0 ? -.048f : .022f, .155f, .034f);
                seat.stickElbow = new Vector3(index == 0 ? -.64f : .64f, -.72f, -.25f);
                seat.kneeRest = new Vector3(.214f, -1.072f, .465f);
                seat.ankleRest = new Vector3(.108f, -1.486f, .60f);
            }
            BindSeat("CamPoint", 0, leftStick);
            BindSeat("WsoCamPoint", 1, rightStick);
        }
    }

    private static void BindCanopy(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        Canopy[] donors = aircraft.GetComponentsInChildren<Canopy>(true);
        Canopy canopy = null;
        if (aircraft.canopies != null)
        {
            for (int i = 0; i < aircraft.canopies.Length; i++)
            {
                if (aircraft.canopies[i] != null) { canopy = aircraft.canopies[i]; break; }
            }
        }
        if (canopy == null && donors.Length > 0) canopy = donors[0];
        if (canopy == null || !(cockpitPart is AeroPart aeroPart))
            throw new InvalidOperationException("KR-37 Rosomakha requires the native canopy ejection system.");

        for (int i = 0; i < donors.Length; i++)
        {
            if (donors[i] != null && donors[i] != canopy) Object.DestroyImmediate(donors[i]);
        }

        if (!nodes.TryGetValue("Canopy", out Transform glass) || glass == null)
            throw new InvalidOperationException("KR-37 Rosomakha missing Canopy node.");

        if (!nodes.TryGetValue("CanopyMount", out Transform mount) || mount == null)
        {
            var created = new GameObject("CanopyMount").transform;
            created.SetParent(glass.parent, false);
            created.SetPositionAndRotation(glass.position, aircraft.transform.rotation);
            glass.SetParent(created, true);
            mount = created;
        }

        glass.gameObject.layer = canopy.gameObject.layer;
        Transform hinge = AircraftCockpitUiKit.MotionPivot(mount, aircraft, "KR37CanopyHinge", Vector3.zero);
        if (nodes.TryGetValue("Canopy_InternalView", out Transform ivNode) && ivNode != null)
            ivNode.SetParent(glass, true);

        canopy.transform.SetParent(glass, false);
        canopy.transform.localPosition = Vector3.zero;
        canopy.transform.rotation = aircraft.transform.rotation;
        foreach (Renderer hidden in canopy.GetComponentsInChildren<Renderer>(true))
        {
            if (hidden != null) hidden.enabled = false;
        }

        canopy.ejectionTransform = glass;
        Vector3 launchForce = canopy.ejectionForce;
        canopy.ejectionForce = glass.InverseTransformDirection(aircraft.transform.TransformDirection(launchForce));
        canopy.attachedPart = aeroPart;

        var shellList = new List<Renderer>(6);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy", shellList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy_Frame", shellList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy_Int", shellList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy_InternalView", shellList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy_Frame_Int", shellList);
        Renderer[] shell = shellList.ToArray();

        Bounds bounds = Kr37AirframeMath.ComputeLocalBounds(glass, shell);
        BoxCollider box = glass.GetComponent<BoxCollider>();
        if (box == null) box = glass.gameObject.AddComponent<BoxCollider>();
        box.center = bounds.center;
        box.size = bounds.size;
        box.enabled = false;
        canopy.ejectionCollider = box;
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = hinge, hingeAngle = CanopyOpenDeg } };

        var glassRenderers = new List<Renderer>(shell.Length);
        for (int i = 0; i < shell.Length; i++)
        {
            Material mat = shell[i].sharedMaterial;
            if (mat != null && (mat.HasProperty(CrackedAmountId) || shell[i].name == "Canopy" || shell[i].name == "Canopy_Int" || shell[i].name == "Canopy_InternalView"))
                glassRenderers.Add(shell[i]);
        }
        canopy.glassRenderers = glassRenderers.ToArray();
        aircraft.canopies = new[] { canopy };
    }

    private static readonly int CrackedAmountId = Shader.PropertyToID("_Cracked_Amount");
    private static Material hudCombinerMaterial;

    private static void TintHudCombinerGlass(Dictionary<string, Transform> nodes)
    {
        if (!nodes.TryGetValue("Cockpit_HUD_Glass", out Transform hudTf) || hudTf == null) return;
        Renderer r = hudTf.GetComponent<Renderer>();
        if (r == null || r.sharedMaterial == null) return;
        if (hudCombinerMaterial == null)
        {
            hudCombinerMaterial = new Material(r.sharedMaterial)
            {
                name = "KR37_HUD_CombinerGlass",
                hideFlags = HideFlags.DontUnloadUnusedAsset,
            };
            Color tint = new Color(0.22f, 0.64f, 0.53f, 0.16f);
            if (hudCombinerMaterial.HasProperty(ShaderIds.BaseColor)) hudCombinerMaterial.SetColor(ShaderIds.BaseColor, tint);
            if (hudCombinerMaterial.HasProperty(ShaderIds.Color)) hudCombinerMaterial.SetColor(ShaderIds.Color, tint);
            if (hudCombinerMaterial.HasProperty(ShaderIds.Metallic)) hudCombinerMaterial.SetFloat(ShaderIds.Metallic, 0.08f);
            if (hudCombinerMaterial.HasProperty(ShaderIds.Smoothness)) hudCombinerMaterial.SetFloat(ShaderIds.Smoothness, 0.96f);
        }
        r.sharedMaterial = hudCombinerMaterial;
    }

    private static void BindLighting(
        Aircraft aircraft,
        Cockpit cockpit,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        int cockpitLayer,
        out Kr37CockpitNightLights nightCtrl)
    {
        nightCtrl = null;
        Transform center = nodes.TryGetValue("CenterSysDisplay", out Transform c) && c != null
            ? c
            : aircraft.cockpitViewPoint != null ? aircraft.cockpitViewPoint : cockpit.transform;

        var anchors = new List<Transform>(3);
        if (nodes.TryGetValue("CamPoint", out Transform camL) && camL != null) anchors.Add(camL);
        if (nodes.TryGetValue("WsoCamPoint", out Transform camR) && camR != null) anchors.Add(camR);
        if (anchors.Count == 0) anchors.Add(center);

        int idx = 0;
        var lightList = new List<Light>(4);
        foreach (BuildingLights bl in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            if (bl == null) continue;
            // The cockpit controller owns light levels across dawn and dusk.
            bl.daylightToggle = false;
            bl.renderers = Array.Empty<Renderer>();
            bl.dependentParts = new[] { cockpitPart };
            Light[] lights = bl.lights;
            if (lights == null) continue;
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l == null) continue;
                Transform anchor = anchors[idx++ % anchors.Count];
                float inboard = anchor.name == "WsoCamPoint" ? -0.12f : 0.12f;
                l.transform.SetParent(anchor, false);
                l.transform.localPosition = new Vector3(inboard, -0.10f, 0.26f);
                l.type = LightType.Point;
                l.range = 1.35f;
                l.shadows = LightShadows.None;
                l.cullingMask = 1 << cockpitLayer;
                lightList.Add(l);
            }
        }

        if (lightList.Count == 0)
        {
            for (int i = 0; i < anchors.Count; i++)
            {
                float inboard = anchors[i].name == "WsoCamPoint" ? -0.12f : 0.12f;
                var go = new GameObject("KR37CockpitFlood_" + i) { layer = cockpitLayer };
                go.transform.SetParent(anchors[i], false);
                go.transform.localPosition = new Vector3(inboard, -0.10f, 0.26f);
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.range = 1.35f;
                l.shadows = LightShadows.None;
                l.cullingMask = 1 << cockpitLayer;
                lightList.Add(l);
            }
        }

        if (lightList.Count > 0)
        {
            nightCtrl = cockpit.gameObject.AddComponent<Kr37CockpitNightLights>();
            nightCtrl.Bind(aircraft, cockpitPart, lightList.ToArray(), nodes);
        }
    }

    private static void ConfigureRenderVisibility(
        Aircraft aircraft,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        int cockpitLayer)
    {
        var insideList = new List<Renderer>(32);
        var insideSet = new HashSet<Renderer>();
        void AddInside(Renderer r)
        {
            if (r != null && insideSet.Add(r)) insideList.Add(r);
        }

        if (nodes.TryGetValue("Cockpit", out Transform cockpitNode) && cockpitNode != null)
        {
            foreach (Renderer r in cockpitNode.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string rName = r.name;
                if (rName == "Int_RadarDish" ||
                    rName.StartsWith("Int_RadarDish", StringComparison.Ordinal) ||
                    rName == "Cockpit_Ext" || rName == "MissileWarning_Lamp" ||
                    rName == "pilot" || rName == "pilot_R" || rName == "EjectionSeat" || rName == "EjectionSeat_R")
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

        // Doubled canopy: internal glass + frame only on cockpit layer, external on exterior layer.
        if (nodes.TryGetValue("Canopy_Int", out Transform canInt) && canInt != null) AddInside(canInt.GetComponent<Renderer>());
        if (nodes.TryGetValue("Canopy_InternalView", out Transform canIv) && canIv != null) AddInside(canIv.GetComponent<Renderer>());
        if (nodes.TryGetValue("Canopy_Frame_Int", out Transform cfInt) && cfInt != null)
        {
            foreach (Renderer r in cfInt.GetComponentsInChildren<Renderer>(true))
            {
                AddInside(r);
            }
        }

        var exteriorList = new List<Renderer>(5);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy", exteriorList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy_Frame", exteriorList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Cockpit_Ext", exteriorList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Int_RadarDish", exteriorList);

        int extLayer = cockpitPart.gameObject.layer;
        if (nodes.TryGetValue("Int_RadarDish", out Transform radarDish) && radarDish != null)
        {
            foreach (Renderer r in radarDish.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null) r.gameObject.layer = extLayer;
            }
        }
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

internal sealed class Kr37CockpitNightLights : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Light[] lights;
    [SerializeField] private LandingGear[] legs;
    [SerializeField] private Renderer[] gearLamps;
    [SerializeField] private Renderer legends;
    private bool currentOn, nightMode;
    private bool bootLedOverride;
    private int bootLedLit;
    private float bootLedWave;

    internal void SetBootLedOverride(bool active, int litCount, float wavePhase)
    {
        bootLedOverride = active;
        bootLedLit = litCount;
        bootLedWave = wavePhase;
    }

    internal void Bind(Aircraft ac, UnitPart part, Light[] floodLights, Dictionary<string, Transform> nodes)
    {
        aircraft = ac;
        cockpitPart = part;
        lights = floodLights;
        AircraftCockpitUiKit.BindGearLampsFromMounts(nodes, out legs, out gearLamps);
        legends = AircraftCockpitUiKit.FindRenderer(nodes, "Cockpit_Legends");
        Apply(false);
    }

    private void LateUpdate()
    {
        if (aircraft == null || lights == null || lights.Length == 0) return;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        bool night = level != null && WeatherViewSample.IsNightHour(Mathf.Repeat(level.timeOfDay, 24f));
        bool insideVisible = aircraft.cockpitRenderers != null && aircraft.cockpitRenderers.Length > 0 &&
                             aircraft.cockpitRenderers[0] != null && aircraft.cockpitRenderers[0].enabled;
        bool powered = !aircraft.disabled && aircraft.Ignition && (cockpitPart == null || !cockpitPart.IsDetached());
        bool wantOn = insideVisible && powered;
        if (wantOn != currentOn || (wantOn && night != nightMode)) Apply(wantOn, night);
        if (!insideVisible) return;

        if (legends != null) legends.forceRenderingOff = !(powered && night);
        AircraftCockpitUiKit.UpdateGearLockLamps(aircraft, powered, legs, gearLamps, bootLedOverride, bootLedLit, bootLedWave);
    }

    private void Apply(bool on, bool night = false)
    {
        currentOn = on;
        nightMode = night;
        // Simulate skylight bouncing off the sidewalls under the deep hoods.
        // Use the existing cockpit-only lights and dim them for night flight.
        Color tint = night ? new Color(0.50f, 0.85f, 0.86f) : new Color(0.91f, 0.96f, 1.0f);
        float intensity = (night ? 0.74f : 1.12f) / lights.Length;
        for (int i = 0; i < lights.Length; i++)
        {
            Light light = lights[i];
            if (light == null) continue;
            light.color = tint;
            light.intensity = intensity;
            light.enabled = on;
        }
    }
}

/// <summary>Feeds the KR-37's displays and drives what is not a display: the standby instruments and the clock.</summary>
internal sealed class Kr37AvionicsDisplay : MonoBehaviour, ICockpitGlassFeed
{
    private static readonly int FlightId = Shader.PropertyToID("_Flight");
    private static readonly int AttitudeId = Shader.PropertyToID("_Attitude");

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer visibilityProbe;
    [SerializeField] private Renderer standby;
    [SerializeField] private Kr37CockpitNightLights nightLights;
    [SerializeField] private TextMeshPro clockReadout;

    private Kr37Propulsion propulsion;
    private Kr37ArmamentState armament;
    private WeaponStation dorsalStation;
    private CockpitGlass glass;
    private MaterialPropertyBlock displayBlock;
    private Color clockInk;
    private float nextClock;
    private float backlight = -1f;
    private bool dark = true;
    private int shownSecond = -1;
    private ulong clockHash;

    internal static void Install(
        Aircraft aircraft,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        Kr37CockpitNightLights nightCtrl,
        int layer)
    {
        CockpitGlass.Install(aircraft, cockpitPart, nodes, Kr37Domain.JsonKey);

        Kr37AvionicsDisplay ctrl = aircraft.gameObject.AddComponent<Kr37AvionicsDisplay>();
        ctrl.aircraft = aircraft;
        ctrl.cockpitPart = cockpitPart;
        ctrl.nightLights = nightCtrl;
        ctrl.standby = AircraftCockpitUiKit.FindRenderer(nodes, "Cockpit_Emit_Gauges");
        ctrl.visibilityProbe = AircraftCockpitUiKit.FindRenderer(nodes, "CenterSysDisplay");
        if (nodes.TryGetValue("Cockpit_Clock", out Transform clock) && clock != null)
        {
            Transform parallel = nodes.TryGetValue("CenterSysDisplay", out Transform centre) ? centre : null;
            Transform host = AircraftCockpitUiKit.CreatePanelHost("KR37Clock", clock, aircraft.transform, layer, 0.0025f, parallel);
            ctrl.clockReadout = CreateClockText("KR37ClockText", host, 0.001f, layer);
            clock.GetComponent<MeshFilter>().sharedMesh = null;
        }
    }

    private void Start()
    {
        if (aircraft == null) return;
        displayBlock = new MaterialPropertyBlock();
        propulsion = aircraft.GetComponent<Kr37Propulsion>();
        armament = aircraft.GetComponent<Kr37ArmamentState>();
        glass = aircraft.GetComponent<CockpitGlass>();
        if (clockReadout != null) clockInk = clockReadout.color;
    }

    private void OnDestroy()
    {
        if (nightLights != null) nightLights.SetBootLedOverride(false, 0, 0f);
    }

    public void Feed(GlassData data)
    {
        if (propulsion != null)
        {
            Kr37LiftPage lift = data.Page<Kr37LiftPage>();
            lift.Nozzle = Mathf.Clamp(propulsion.NozzleAngleDeg, 0f, 90f);
            lift.Lift = Mathf.Clamp01(propulsion.LiftDoorPosition);
            lift.Fold = Mathf.Clamp01(propulsion.WingFoldFraction);
            lift.Left = Mathf.Clamp01(propulsion.GetEngineThrustRatio(0));
            lift.Right = Mathf.Clamp01(propulsion.GetEngineThrustRatio(1));
            lift.ReheatLocked = propulsion.AfterburnerLocked;

            data.Row("NOZZLES", lift.Nozzle, "DEG");
            data.Row("LIFT DOORS", lift.Lift <= 0.01f ? "SHUT" : lift.Lift >= 0.99f ? "OPEN" : "MOVING", lift.Lift > 0.01f && lift.Lift < 0.99f ? GlassLevel.Caution : GlassLevel.None);
            data.Row("WINGS", lift.Fold <= 0.01f ? "OUT" : lift.Fold >= 0.99f ? "FOLDED" : "MOVING", lift.Fold <= 0.01f ? GlassLevel.None : GlassLevel.Caution);
            data.Row("REHEAT", lift.ReheatLocked ? "LOCKED" : "READY", lift.ReheatLocked ? GlassLevel.Caution : GlassLevel.Normal);
            if (lift.Fold > 0.01f && aircraft.GetInputs().throttle > 0.3f) data.Alert(GlassLevel.Warning, "WINGS FOLDED");
        }

        if (armament == null) return;
        ResolveDorsalStation();
        Kr37BayPage bay = data.Page<Kr37BayPage>();
        bay.Loaded = Mathf.Clamp(dorsalStation != null ? dorsalStation.GetAmmoTotal() : armament.DorsalLoadedCount, 0, Kr37Domain.DorsalCellCount);
        bay.Rounds = Mathf.Max(0, armament.GunAmmoRemaining);
        bay.Blocked = armament.LastDorsalBlockReason;
    }

    private void ResolveDorsalStation()
    {
        if (dorsalStation != null || aircraft == null || aircraft.weaponStations == null) return;
        for (int i = 0; i < aircraft.weaponStations.Count; i++)
        {
            WeaponStation st = aircraft.weaponStations[i];
            if (st != null && st.WeaponInfo != null && st.WeaponInfo.shortName == "KRD-9")
            {
                dorsalStation = st;
                break;
            }
        }
    }

    private void SetBacklight(Renderer face, float gain)
    {
        if (face == null) return;
        face.GetPropertyBlock(displayBlock);
        displayBlock.SetColor(ShaderIds.EmissionColor, new Color(gain, gain, gain, 1f));
        face.SetPropertyBlock(displayBlock);
    }

    private void LateUpdate()
    {
        if (aircraft == null || displayBlock == null) return;
        if (visibilityProbe == null || !visibilityProbe.enabled || !visibilityProbe.gameObject.activeInHierarchy) return;
        bool powered = cockpitPart != null && !aircraft.disabled && aircraft.Ignition && !cockpitPart.IsDetached();
        BootFrameState boot = glass != null ? glass.Boot : default;
        bool on = glass != null && GameManager.IsLocalAircraft(aircraft) ? !boot.IsDark : powered;
        if (nightLights != null) nightLights.SetBootLedOverride(on && !boot.IsOperational && !boot.IsDark && powered, boot.LedLitCount, boot.LedWavePhase);

        if (!on)
        {
            if (dark) return;
            SetBacklight(standby, 0f);
            if (clockReadout != null)
            {
                clockReadout.SetCharArray(Array.Empty<char>(), 0, 0);
                clockHash = 0UL;
            }
            shownSecond = -1;
            dark = true;
            return;
        }

        // The ball and pointers must follow every rendered frame.
        if (standby != null)
        {
            Vector3 up = aircraft.transform.InverseTransformDirection(Vector3.up);
            standby.GetPropertyBlock(displayBlock);
            displayBlock.SetVector(AttitudeId, new Vector4(up.x, up.y, up.z, 1f));
            displayBlock.SetVector(FlightId, new Vector4(aircraft.speed * 3.6f, Mathf.Max(0f, aircraft.radarAlt),
                propulsion != null ? propulsion.NozzleAngleDeg : 0f, 1f));
            standby.SetPropertyBlock(displayBlock);
        }
        float gain = Mathf.Lerp(.85f, 1.8f, AircraftCockpitUiKit.Daylight());
        if (dark || Mathf.Abs(backlight - gain) > .008f)
        {
            backlight = gain;
            SetBacklight(standby, gain);
        }
        dark = false;

        if (clockReadout == null || Time.unscaledTime < nextClock) return;
        nextClock = Time.unscaledTime + .12f;
        AvBind.Color(clockReadout, clockInk);
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        int second = level != null ? Mathf.FloorToInt(Mathf.Repeat(level.NetworktimeOfDay, 24f) * 3600f) % 86400 : -1;
        if (second == shownSecond) return;
        shownSecond = second;
        if (second < 0)
        {
            clockReadout.SetCharArray(Array.Empty<char>(), 0, 0);
            clockHash = 0UL;
        }
        else
        {
            using (var sb = ZString.CreateStringBuilder())
            {
                sb.Append(second / 3600, "00");
                sb.Append(':');
                sb.Append(second / 60 % 60, "00");
                sb.Append(':');
                sb.Append(second % 60, "00");
                AvZString.Set(clockReadout, sb.AsArraySegment(), ref clockHash);
            }
        }
    }

    private static TextMeshPro CreateClockText(string name, Transform parent, float scale, int layer)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro));
        go.layer = layer;
        TextMeshPro tmp = go.GetComponent<TextMeshPro>();
        tmp.rectTransform.SetParent(parent, false);
        tmp.rectTransform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        tmp.rectTransform.localScale = Vector3.one * scale;
        tmp.rectTransform.sizeDelta = new Vector2(108f, 41f);
        // Set MonoStrong directly without passing through Headline (24pt CondStrong overflows the 108 mm bezel window).
        TMP_FontAsset mono = AvType.Face(AvFace.MonoStrong);
        if (mono != null) tmp.font = mono;
        tmp.fontSize = 18.5f;
        tmp.characterSpacing = 0f;
        tmp.enableAutoSizing = false;
        tmp.color = CockpitThemePalette.Resolve(CockpitThemePreset.Kr37Stovl).Caution;
        tmp.isOrthographic = true;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.text = string.Empty;
        tmp.renderer.shadowCastingMode = ShadowCastingMode.Off;
        return tmp;
    }
}

internal static class Kr37StatusDisplay
{
    // The mounts the donor page's seven boxes now stand for, in its own order (R. TIP, R.PYLON, R.BAY, GUN, L.BAY,
    // L.PYLON, L.TIP). The other stations have a mark on the aircraft picture only.
    private static readonly string[] BoxMounts =
    {
        "Hardpoint_ST10", "Hardpoint_ST9", "Hardpoint_ST8", "GunPosition", "Hardpoint_ST3", "Hardpoint_ST2", "Hardpoint_ST1",
    };

    internal static void RefitStores(Aircraft aircraft, Cockpit cockpit)
    {
        if (GameManager.IsHeadless || aircraft == null || cockpit == null) return;
        GameObject source = cockpit.tacScreenUIPrefab;
        if (source == null || source.GetComponentInChildren<PylonIndicator>(true) == null) return;

        Sprite profileSprite = Kr37Visuals.LoadStoresProfile();
        GameObject display = Object.Instantiate(source, aircraft.transform.parent);
        display.name = "BS_KR37_TacScreen";

        if (profileSprite != null)
        {
            PylonIndicator indicator = display.GetComponentInChildren<PylonIndicator>(true);
            // The donor's outline is a child picture; the page's own image is the panel behind it.
            Transform outline = indicator != null ? indicator.transform.Find("frontProfile") : null;
            Image profile = outline != null ? outline.GetComponent<Image>() : null;
            PylonIndicator.PylonElementSet[] oldSets = indicator != null ? indicator.pylonElementSets : null;
            HardpointSet[] stations = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
            if (profile != null && oldSets != null && oldSets.Length > 0 && stations != null)
            {
                profile.sprite = profileSprite;
                profile.color = Color.white;
                profile.preserveAspect = true;
                // The marks below sit at 16 units a metre, which is the KR-37 drawn as wide as the panel.
                profile.rectTransform.sizeDelta = new Vector2(440f, profile.rectTransform.sizeDelta.y);

                Image style = Array.Find(oldSets[0].pylonImages, image => image.transform.parent == profile.transform);
                var sets = new PylonIndicator.PylonElementSet[stations.Length];
                for (int i = 0; i < stations.Length; i++)
                {
                    Hardpoint point = stations[i].hardpoints != null && stations[i].hardpoints.Count > 0 ? stations[i].hardpoints[0] : null;
                    Transform mount = point != null ? point.transform : null;
                    int box = mount != null ? Array.IndexOf(BoxMounts, mount.name) : -1;
                    PylonIndicator.PylonElementSet set = box >= 0 && box < oldSets.Length
                        ? oldSets[box]
                        : AircraftCockpitUiKit.NewStationMarker(profile, style, "BS_KR37_Station" + i);
                    sets[i] = set;
                    if (mount == null) continue;
                    Vector3 localPos = aircraft.transform.InverseTransformPoint(mount.position);
                    // The dorsal bay sits on the spine; its first cell's own place would cover ST5.
                    bool bay = stations[i].hardpoints.Count > 1;
                    var place = new Vector2(bay ? 0f : -localPos.x * 16f, bay ? 9f : -46f);
                    foreach (Image image in set.pylonImages)
                    {
                        // Only the station's mark moves; its box and frame stay where the page lays them out.
                        if (image.transform.parent != profile.transform) continue;
                        image.rectTransform.anchoredPosition = place;
                        image.rectTransform.sizeDelta = new Vector2(10f, 8f);
                    }
                    if (box < 0 || mount.name == "GunPosition") continue;
                    foreach (TextMeshProUGUI label in set.pylonTexts)
                        if (label.name == "Title") label.text = mount.name.Substring("Hardpoint_".Length);
                }
                // A box whose mount this airframe lacks would keep the donor's claim.
                foreach (PylonIndicator.PylonElementSet set in oldSets)
                    if (Array.IndexOf(sets, set) < 0)
                        foreach (Image image in set.pylonImages)
                            image.gameObject.SetActive(false);
                indicator.pylonElementSets = sets;
                AircraftCockpitUiKit.NumberStations(stations, sets.Length);
            }
        }
        cockpit.tacScreenUIPrefab = display;
    }

    internal static void RefitMapAndStatus(Aircraft aircraft, AircraftParameters parameters) =>
        AircraftCockpitUiKit.RefitMapAndStatusDisplay(
            aircraft, parameters, Kr37Visuals.LoadMapIcon(), Kr37Visuals.LoadAirframeDiagram(), "BS_KR37_StatusDisplay");
}
