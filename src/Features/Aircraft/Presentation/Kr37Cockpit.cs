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
        UnitPart cockpitPart = ResolvePart(nodes, "BS_KR37_Fuselage_Cockpit", "BS_KR37_Fuselage_Center");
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
            BindWarning(aircraft, warnTf.GetComponent<Renderer>(), cockpitLayer);

        BindCanopy(aircraft, cockpitPart, nodes);
        TintHudCombinerGlass(nodes);
        BindLighting(aircraft, cockpit, cockpitPart, nodes, cockpitLayer);
        Kr37AvionicsDisplay.Install(aircraft, cockpitPart, nodes, cockpitLayer);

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
            Transform motion = MotionPivot(leftStick, aircraft, "KR37StickMotion_L", -aircraft.transform.up * StickPivotDrop);
            sticks.Add(new Cockpit.Joystick { transform = motion, range = 12f });
        }
        if (nodes.TryGetValue("Stick_WSO", out Transform rightStick) && rightStick != null)
        {
            Transform motion = MotionPivot(rightStick, aircraft, "KR37StickMotion_R", -aircraft.transform.up * StickPivotDrop);
            sticks.Add(new Cockpit.Joystick { transform = motion, range = 12f });
        }
        if (sticks.Count > 0) cockpit.joysticks = sticks.ToArray();

        if (nodes.TryGetValue("Throttle", out Transform throttleNode) && throttleNode != null)
        {
            Transform throttle = MotionPivot(throttleNode, aircraft, "KR37ThrottleMotion", Vector3.zero);
            if (throttle.parent != null)
                throttle.parent.position -= aircraft.transform.forward * (ThrottleTravel * 0.5f);
            cockpit.throttles = new[]
            {
                new Cockpit.Throttle { transform = throttle, rotation = false, motion = true, range = ThrottleTravel }
            };

            // These are grip centres in the authored moving meshes. The two
            // palms belong on opposite handles of the shared throttle.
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
                // Clear the central stick at full roll, then turn the boots
                // back toward the two pedal lanes, 216 mm apart after scaling.
                seat.kneeRest = new Vector3(.214f, -1.072f, .465f);
                seat.ankleRest = new Vector3(.108f, -1.486f, .60f);
            }
            BindSeat("CamPoint", 0, leftStick);
            BindSeat("WsoCamPoint", 1, rightStick);
        }
    }

    private static void BindWarning(Aircraft aircraft, Renderer lamp, int cockpitLayer)
    {
        if (lamp == null) return;
        CockpitWarningLights[] warnings = aircraft.GetComponentsInChildren<CockpitWarningLights>(true);
        CockpitWarningLights warning = warnings.Length > 0 ? warnings[0] : lamp.gameObject.AddComponent<CockpitWarningLights>();
        for (int i = 1; i < warnings.Length; i++)
        {
            if (warnings[i] != null) Object.DestroyImmediate(warnings[i]);
        }
        warning.aircraft = aircraft;
        warning.lightRenderers = new[] { lamp };
        lamp.gameObject.layer = cockpitLayer;
        lamp.enabled = false;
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
        Transform hinge = MotionPivot(mount, aircraft, "KR37CanopyHinge", Vector3.zero);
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
        AddRenderer(nodes, "Canopy", shellList);
        AddRenderer(nodes, "Canopy_Frame", shellList);
        AddRenderer(nodes, "Canopy_Int", shellList);
        AddRenderer(nodes, "Canopy_InternalView", shellList);
        AddRenderer(nodes, "Canopy_Frame_Int", shellList);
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
            if (mat != null && (mat.HasProperty("_Cracked_Amount") || shell[i].name == "Canopy" || shell[i].name == "Canopy_Int" || shell[i].name == "Canopy_InternalView"))
                glassRenderers.Add(shell[i]);
        }
        canopy.glassRenderers = glassRenderers.ToArray();
        aircraft.canopies = new[] { canopy };
    }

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
        int cockpitLayer)
    {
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
            Kr37CockpitNightLights nightCtrl = cockpit.gameObject.AddComponent<Kr37CockpitNightLights>();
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
                if (rName.EndsWith("_LOD", StringComparison.Ordinal) ||
                    rName.EndsWith("_Collider", StringComparison.Ordinal) ||
                    rName == "Int_RadarDish" ||
                    rName.StartsWith("Int_RadarDish", StringComparison.Ordinal) ||
                    rName == "Cockpit_Ext" || rName == "MissileWarning_Lamp" ||
                    rName == "pilot" || rName == "pilot_R" || rName == "EjectionSeat" || rName == "EjectionSeat_R" ||
                    rName.StartsWith("pilot_LOD", StringComparison.Ordinal))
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
                if (r != null && !r.name.EndsWith("_LOD")) AddInside(r);
            }
        }

        var exteriorList = new List<Renderer>(5);
        AddRenderer(nodes, "Canopy", exteriorList);
        AddRenderer(nodes, "Canopy_Frame", exteriorList);
        AddRenderer(nodes, "Cockpit_Ext", exteriorList);
        AddRenderer(nodes, "Int_RadarDish", exteriorList);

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

    internal static Transform MotionPivot(Transform visual, Aircraft aircraft, string name, Vector3 pivotOffset)
    {
        Transform offset = new GameObject(name + "_Offset").transform;
        offset.SetParent(visual.parent, false);
        offset.SetPositionAndRotation(visual.position + pivotOffset, aircraft.transform.rotation);
        Transform motion = new GameObject(name).transform;
        motion.SetParent(offset, false);
        visual.SetParent(motion, true);
        return motion;
    }

    private static void AddRenderer(Dictionary<string, Transform> nodes, string key, List<Renderer> dest)
    {
        if (!nodes.TryGetValue(key, out Transform tf) || tf == null) return;
        Renderer r = tf.GetComponent<Renderer>();
        if (r != null) dest.Add(r);
    }

    private static UnitPart ResolvePart(Dictionary<string, Transform> nodes, string primary, string fallback)
    {
        if (nodes.TryGetValue(primary, out Transform p) && p != null)
        {
            UnitPart part = p.GetComponentInParent<UnitPart>(true);
            if (part != null) return part;
        }
        if (nodes.TryGetValue(fallback, out Transform f) && f != null)
            return f.GetComponentInParent<UnitPart>(true);
        return null;
    }
}

internal sealed class Kr37CockpitNightLights : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Light[] lights;
    [SerializeField] private LandingGear[] legs;
    [SerializeField] private Renderer[] gearLamps;
    private bool currentOn, nightMode;

    internal void Bind(Aircraft ac, UnitPart part, Light[] floodLights, Dictionary<string, Transform> nodes)
    {
        aircraft = ac;
        cockpitPart = part;
        lights = floodLights;
        legs = new LandingGear[3];
        gearLamps = new Renderer[3];
        BindLamp(0, "LG_Front_Mount", "Cockpit_GearLock_F");
        BindLamp(1, "LG_Main_Mount_L", "Cockpit_GearLock_L");
        BindLamp(2, "LG_Main_Mount_R", "Cockpit_GearLock_R");
        Apply(false);

        void BindLamp(int index, string mountKey, string lampKey)
        {
            if (nodes.TryGetValue(mountKey, out Transform mount) && mount != null)
                legs[index] = mount.GetComponentInChildren<LandingGear>(true);
            if (!nodes.TryGetValue(lampKey, out Transform lamp) || lamp == null) return;
            gearLamps[index] = lamp.GetComponent<Renderer>();
            if (gearLamps[index] != null) gearLamps[index].forceRenderingOff = true;
        }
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

        // The native camera owns Renderer.enabled. A green lock needs both the
        // aircraft's lock indication and an intact, physically extended leg.
        bool down = powered && aircraft.gearState == LandingGear.GearState.LockedExtended;
        for (int i = 0; i < gearLamps.Length; i++)
        {
            Renderer lamp = gearLamps[i];
            if (lamp == null) continue;
            LandingGear leg = legs[i];
            bool lit = down && leg != null && leg.isActiveAndEnabled && leg.foldAmount <= 0.01f;
            if (lamp.forceRenderingOff == lit) lamp.forceRenderingOff = !lit;
        }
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

internal sealed class Kr37AvionicsDisplay : MonoBehaviour
{
    private static readonly int FlightId = Shader.PropertyToID("_Flight");
    private static readonly int AttitudeId = Shader.PropertyToID("_Attitude");
    private static readonly Color CyanColor = new Color(0.24f, 0.92f, 0.85f, 1f);
    private static readonly Color AmberColor = new Color(1.00f, 0.72f, 0.18f, 1f);
    private static readonly Color GreenColor = new Color(0.32f, 0.95f, 0.45f, 1f);
    private static readonly Color RedColor = new Color(1.00f, 0.30f, 0.25f, 1f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer visibilityProbe;
    [SerializeField] private Renderer standby;
    [SerializeField] private Renderer rightPanel;
    [SerializeField] private TextMeshPro centerReadout;
    [SerializeField] private TextMeshPro wsoReadout;
    [SerializeField] private TextMeshPro clockReadout;

    private Kr37Propulsion propulsion;
    private MaterialPropertyBlock displayBlock;
    private Kr37ArmamentState armament;
    private float nextUpdate;
    private float backlight = -1f;
    private bool dark;
    private int shownSecond = -1;

    internal static void Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        TMP_FontAsset font = TMP_Settings.defaultFontAsset;
        if (font == null) return;

        Transform centerPanel = nodes.TryGetValue("CenterSysDisplay", out Transform c) && c != null ? c : null;
        Transform wsoPanel = nodes.TryGetValue("WsoDisplay", out Transform w) && w != null ? w : null;
        if (centerPanel == null && wsoPanel == null) return;

        Renderer probe = centerPanel != null ? centerPanel.GetComponent<Renderer>() : wsoPanel.GetComponent<Renderer>();
        Kr37AvionicsDisplay ctrl = aircraft.gameObject.AddComponent<Kr37AvionicsDisplay>();
        ctrl.aircraft = aircraft;
        ctrl.cockpitPart = cockpitPart;
        ctrl.visibilityProbe = probe;
        if (nodes.TryGetValue("Cockpit_Emit_Gauges", out Transform gauges) && gauges != null)
            ctrl.standby = gauges.GetComponent<Renderer>();

        TMP_FontAsset mono = AvType.Face(AvFace.MonoStrong);
        if (mono == null) mono = font;
        if (centerPanel != null)
        {
            Transform host = CreatePanelHost("KR37CenterSyn", centerPanel, aircraft.transform, cockpitLayer);
            ctrl.centerReadout = CreateSynopticText(mono, "KR37CenterText", host, 0.0010f, CyanColor, cockpitLayer);
            ctrl.centerReadout.fontSize = 14.25f;
            ctrl.centerReadout.lineSpacing = 7f;
            ctrl.centerReadout.rectTransform.sizeDelta = new Vector2(194f, 90f);
        }
        if (wsoPanel != null)
        {
            Transform host = CreatePanelHost("KR37WsoSyn", wsoPanel, aircraft.transform, cockpitLayer);
            ctrl.rightPanel = wsoPanel.GetComponent<Renderer>();
            ctrl.wsoReadout = CreateSynopticText(font, "KR37WsoText", host, 0.0010f, GreenColor, cockpitLayer);
        }
        if (nodes.TryGetValue("Cockpit_Clock", out Transform clock) && clock != null)
        {
            // The authored quad positions the digits over the recessed clock window.
            // The clock mesh is GPU-only. Its face shares the centre display's
            // rake, baked into the FBX vertices rather than the transform.
            Transform parallel = ctrl.centerReadout != null ? ctrl.centerReadout.transform : null;
            Transform host = CreatePanelHost("KR37Clock", clock, aircraft.transform, cockpitLayer, parallel);
            ctrl.clockReadout = CreateSynopticText(mono, "KR37ClockText", host, 0.001f, AmberColor, cockpitLayer);
            ctrl.clockReadout.alignment = TextAlignmentOptions.Center;
            ctrl.clockReadout.fontSize = 20f;
            ctrl.clockReadout.rectTransform.sizeDelta = new Vector2(108f, 41f);
            // Drop only the preview face on this prefab. Unity resets forceRenderingOff
            // when it clones an aircraft, which would layer the sample digits over the time.
            clock.GetComponent<MeshFilter>().sharedMesh = null;
        }
    }

    private static Transform CreatePanelHost(string name, Transform panel, Transform aircraftRoot, int layer,
        Transform parallel = null)
    {
        var host = new GameObject(name) { layer = layer };
        host.transform.SetParent(panel, false);
        Mesh mesh = panel.GetComponent<MeshFilter>().sharedMesh;
        Vector3[] normals = mesh.isReadable ? mesh.normals : null;
        Vector3 dirToPilot = normals != null && normals.Length > 0 ? panel.TransformDirection(normals[0]) :
            parallel != null ? -parallel.forward : -panel.forward;
        if (Vector3.Dot(dirToPilot, aircraftRoot.forward) > 0f) dirToPilot = -dirToPilot;
        host.transform.rotation = Quaternion.LookRotation(-dirToPilot, aircraftRoot.up);
        host.transform.position = panel.TransformPoint(mesh.bounds.center) + dirToPilot * 0.0015f;
        return host.transform;
    }

    private void Start()
    {
        if (aircraft == null) return;
        displayBlock = new MaterialPropertyBlock();
        propulsion = aircraft.GetComponent<Kr37Propulsion>();
        armament = aircraft.GetComponent<Kr37ArmamentState>();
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
        bool visible = visibilityProbe != null && visibilityProbe.enabled && visibilityProbe.gameObject.activeInHierarchy;
        bool powered = cockpitPart != null && !aircraft.disabled && aircraft.Ignition && !cockpitPart.IsDetached();
        if (!visible || !powered)
        {
            if (!dark)
            {
                SetBacklight(standby, 0f);
                SetBacklight(visibilityProbe, 0f);
                SetBacklight(rightPanel, 0f);
                if (centerReadout != null) centerReadout.text = string.Empty;
                if (wsoReadout != null) wsoReadout.text = string.Empty;
                if (clockReadout != null) clockReadout.text = string.Empty;
                shownSecond = -1;
                dark = true;
            }
            return;
        }

        // The ball and pointers must follow every rendered frame. Only the
        // small numerical readouts run at the slower panel refresh rate.
        if (standby != null)
        {
            Vector3 up = aircraft.transform.InverseTransformDirection(Vector3.up);
            standby.GetPropertyBlock(displayBlock);
            displayBlock.SetVector(AttitudeId, new Vector4(up.x, up.y, up.z, 1f));
            displayBlock.SetVector(FlightId, new Vector4(aircraft.speed * 3.6f, Mathf.Max(0f, aircraft.radarAlt),
                propulsion != null ? propulsion.NozzleAngleDeg : 0f, 1f));
            standby.SetPropertyBlock(displayBlock);
        }
        if (!dark && Time.unscaledTime < nextUpdate) return;
        nextUpdate = Time.unscaledTime + .12f;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        // Reduce bloom on the standby dial ticks and keypad legends at night.
        // Follow solar elevation through twilight, including time-of-day jumps.
        float day = level != null && level.sun != null
            ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-.06f, .22f, -level.sun.transform.forward.y)) : 1f;
        float gain = Mathf.Lerp(.85f, 1.8f, day);
        if (dark || Mathf.Abs(backlight - gain) > .005f)
        {
            backlight = gain;
            SetBacklight(standby, gain);
            SetBacklight(visibilityProbe, gain);
            SetBacklight(rightPanel, gain);
        }
        dark = false;
        if (clockReadout != null)
        {
            int second = level != null ? Mathf.FloorToInt(Mathf.Repeat(level.NetworktimeOfDay, 24f) * 3600f) % 86400 : -1;
            if (second != shownSecond)
            {
                shownSecond = second;
                clockReadout.text = second < 0 ? string.Empty : $"{second / 3600:00}:{second / 60 % 60:00}:{second % 60:00}";
            }
        }
        if (centerReadout != null && propulsion != null)
        {
            int noz = Mathf.RoundToInt(propulsion.NozzleAngleDeg);
            string abState = propulsion.AfterburnerLocked ? "<color=#FFB82E>AB LOCK</color>" : "AB READY";
            string lift = Travel(propulsion.LiftDoorPosition, "SHUT", "OPEN");
            string wing = Travel(propulsion.WingFoldFraction, "OUT", "FOLD");
            string gear = aircraft.gearState switch
            {
                LandingGear.GearState.LockedExtended => "DOWN",
                LandingGear.GearState.LockedRetracted => "UP",
                LandingGear.GearState.Extending => "<color=#FFB82E>EXT</color>",
                LandingGear.GearState.Retracting => "<color=#FFB82E>RET</color>",
                _ => "---"
            };
            int height = Mathf.Max(0, Mathf.RoundToInt(aircraft.radarAlt));
            int fuel = Mathf.RoundToInt(Mathf.Clamp01(aircraft.GetFuelLevel()) * 100f);
            // Keep the units and percent signs stationary as values change.
            // At triple-digit vertical speeds the tenths would cross into FUEL.
            float rate = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
            string climb = aircraft.rb == null ? "---" : rate.ToString(
                Mathf.Abs(rate) < 99.95f ? "+0.0;-0.0;0.0" : "+0;-0;0", System.Globalization.CultureInfo.InvariantCulture);
            centerReadout.text = $"NOZZLE {noz,2}°<pos=57%>{abState}\nLIFT <pos=31%>{lift}<pos=57%>WING {wing}" +
                $"\n<color=#DCEFF1>AGL {height,5}<size=80%> M</size><pos=57%>GEAR {gear}" +
                $"\nV/S {climb,5}<size=80%> M/S</size><pos=57%>FUEL {fuel,3}%</color>";
        }

        if (wsoReadout != null && armament != null)
        {
            string blk = armament.LastDorsalBlockReason;
            wsoReadout.color = string.IsNullOrEmpty(blk) ? GreenColor : RedColor;
            wsoReadout.text = "DORSAL<pos=62%>" + armament.DorsalLoadedCount + "/" + Kr37Domain.DorsalCellCount +
                              "\nCANNON<pos=62%>" + armament.GunAmmoRemaining +
                              "\n" + (string.IsNullOrEmpty(blk) ? "SYSTEM READY" : blk);
        }
    }

    private static string Travel(float fraction, string home, string end) =>
        fraction <= .001f ? home : fraction >= .999f ? end :
            $"<color=#FFB82E>{Mathf.Clamp(Mathf.RoundToInt(fraction * 100f), 1, 99)}%</color>";

    private static TextMeshPro CreateSynopticText(
        TMP_FontAsset font,
        string name,
        Transform parent,
        float scale,
        Color color,
        int layer)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro));
        go.layer = layer;
        TextMeshPro tmp = go.GetComponent<TextMeshPro>();
        tmp.rectTransform.SetParent(parent, false);
        tmp.rectTransform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        tmp.rectTransform.localScale = Vector3.one * scale;
        tmp.rectTransform.sizeDelta = new Vector2(194f, 72f);
        tmp.font = font;
        tmp.fontSize = 14f;
        tmp.lineSpacing = 8f;
        tmp.isOrthographic = true;
        tmp.alignment = TextAlignmentOptions.Left;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = color;
        tmp.text = string.Empty;
        tmp.renderer.shadowCastingMode = ShadowCastingMode.Off;
        return tmp;
    }
}

internal static class Kr37StatusDisplay
{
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
            Image profile = indicator != null ? indicator.GetComponent<Image>() : null;
            PylonIndicator.PylonElementSet[] oldSets = indicator != null ? indicator.pylonElementSets : null;
            HardpointSet[] stations = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
            if (profile != null && oldSets != null && stations != null)
            {
                profile.sprite = profileSprite;
                profile.color = Color.white;
                profile.preserveAspect = true;

                int mappedCount = Math.Min(oldSets.Length, stations.Length);
                var sets = new PylonIndicator.PylonElementSet[mappedCount];
                for (int i = 0; i < oldSets.Length; i++)
                {
                    PylonIndicator.PylonElementSet set = oldSets[i];
                    Image[] markers = set.pylonImages;
                    if (i >= mappedCount)
                    {
                        if (markers != null)
                        {
                            for (int m = 0; m < markers.Length; m++)
                                if (markers[m] != null) markers[m].gameObject.SetActive(false);
                        }
                        continue;
                    }
                    sets[i] = set;
                    if (stations[i].hardpoints == null || stations[i].hardpoints.Count == 0 || stations[i].hardpoints[0] == null) continue;
                    Vector3 localPos = aircraft.transform.InverseTransformPoint(stations[i].hardpoints[0].transform.position);
                    float x = -localPos.x * 16f;
                    float y = -46f;
                    if (Mathf.Abs(x) < 6f)
                    {
                        x = localPos.x >= 0f ? 8f : -8f;
                        y = -38f;
                    }
                    if (markers == null) continue;
                    for (int m = 0; m < markers.Length; m++)
                    {
                        if (markers[m] == null) continue;
                        markers[m].rectTransform.anchoredPosition = new Vector2(x, y);
                        markers[m].rectTransform.sizeDelta = new Vector2(10f, 8f);
                    }
                }
                indicator.pylonElementSets = sets;
            }
        }
        cockpit.tacScreenUIPrefab = display;
    }

    internal static void RefitMapAndStatus(Aircraft aircraft, AircraftParameters parameters)
    {
        if (aircraft == null) return;
        Sprite mapIcon = Kr37Visuals.LoadMapIcon();
        if (mapIcon != null && ((Unit)aircraft).definition != null)
        {
            ((Unit)aircraft).definition.mapIcon = mapIcon;
            ((Unit)aircraft).definition.mapOrient = true;
        }
        if (parameters != null && parameters.StatusDisplay != null && parameters.StatusDisplay.name != "BS_KR37_StatusDisplay")
        {
            GameObject prefab = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
            prefab.name = "BS_KR37_StatusDisplay";
            StatusDisplay status = prefab.GetComponent<StatusDisplay>();
            if (status != null)
            {
                Sprite diagram = Kr37Visuals.LoadAirframeDiagram();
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
}
