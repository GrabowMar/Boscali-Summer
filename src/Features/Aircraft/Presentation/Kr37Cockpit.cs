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
        BindLighting(aircraft, cockpit, cockpitPart, nodes, cockpitLayer, out Kr37CockpitNightLights nightCtrl);
        Kr37AvionicsDisplay.Install(aircraft, cockpitPart, nodes, tacRenderer, nightCtrl, cockpitLayer);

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
        legs = new LandingGear[3];
        gearLamps = new Renderer[3];
        BindLamp(0, "LG_Front_Mount", "Cockpit_GearLock_F");
        BindLamp(1, "LG_Main_Mount_L", "Cockpit_GearLock_L");
        BindLamp(2, "LG_Main_Mount_R", "Cockpit_GearLock_R");
        if (nodes.TryGetValue("Cockpit_Legends", out Transform print) && print != null) legends = print.GetComponent<Renderer>();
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

        // The print of the switch panels lights up at night.
        if (legends != null) legends.forceRenderingOff = !(powered && night);

        if (bootLedOverride)
        {
            // During power-on POST, cascade the 3 green gear-lock LEDs before handing back to real lock state.
            int activeWave = Mathf.FloorToInt(Mathf.Repeat(bootLedWave, 1f) * 3f);
            for (int i = 0; i < gearLamps.Length; i++)
            {
                Renderer lamp = gearLamps[i];
                if (lamp == null) continue;
                bool lit = powered && (i < bootLedLit || i == activeWave);
                if (lamp.forceRenderingOff == lit) lamp.forceRenderingOff = !lit;
            }
            return;
        }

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
    private const float CenterCanvasW = 512f;
    private const float CenterCanvasH = 372f;
    private const float CenterPanelWorldW = 0.247f;
    private const float WsoCanvasW = 512f;
    private const float WsoCanvasH = 354f;
    private const float WsoPanelWorldW = 0.30f;

    private static readonly int FlightId = Shader.PropertyToID("_Flight");
    private static readonly int AttitudeId = Shader.PropertyToID("_Attitude");
    private static readonly string[] CenterSoftkeys = { "ENG", "FUEL", "GEAR", "FOLD" };
    private static readonly string[] WsoSoftkeys = { "VLS", "GUN", "RDR", "BIT" };
    private static readonly string[] PercentCache = BuildPercentCache();
    private static readonly string[] DegreeCache = BuildDegreeCache();
    private static readonly string[] DorsalCountCache = BuildDorsalCountCache();
    private static readonly string[] CellTagCache = BuildCellTagCache();

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer visibilityProbe;
    [SerializeField] private Renderer standby;
    [SerializeField] private Renderer rightPanel;
    [SerializeField] private Renderer tacRenderer;
    [SerializeField] private Kr37CockpitNightLights nightLights;
    [SerializeField] private Transform centerHost;
    [SerializeField] private Transform wsoHost;
    [SerializeField] private TextMeshPro clockReadout;
    [SerializeField] private int cockpitLayer;

    private Kr37Propulsion propulsion;
    private Kr37ArmamentState armament;
    private WeaponStation dorsalStation;
    private MaterialPropertyBlock displayBlock;
    private CockpitThemePalette palette;

    // World-space Canvas UI + boot sequence controllers (created on live spawned aircraft in Start)
    private Canvas centerCanvas;
    private CanvasGroup centerLiveGroup;
    private CockpitShellView centerShell;
    private AnimatedArcGauge nozzleArc;
    private TextMeshProUGUI nozzleValueText;
    private Image abPillBg;
    private TextMeshProUGUI abPillText;
    private AnimatedBarGauge engBarL;
    private AnimatedBarGauge engBarR;
    private TextMeshProUGUI engPctL;
    private TextMeshProUGUI engPctR;
    private AnimatedBarGauge liftDoorBar;
    private AnimatedBarGauge wingFoldBar;
    private TextMeshProUGUI liftDoorVal;
    private TextMeshProUGUI wingFoldVal;
    private TextMeshProUGUI aglVal;
    private TextMeshProUGUI gearVal;
    private TextMeshProUGUI vsVal;
    private TextMeshProUGUI fuelVal;
    private AlertPulseDriver centerAlert;
    private EmiGlitchOverlay centerGlitch;
    private AircraftBootSequence centerBoot;

    private Canvas wsoCanvas;
    private CanvasGroup wsoLiveGroup;
    private CockpitShellView wsoShell;
    private TextMeshProUGUI dorsalCountBadge;
    private readonly Image[] dorsalCellFills = new Image[Kr37Domain.DorsalCellCount];
    private readonly float[] dorsalCellFlash = new float[Kr37Domain.DorsalCellCount];
    private AnimatedBarGauge cannonBar;
    private TextMeshProUGUI cannonCountText;
    private AnimatedRadarSweep radarSweep;
    private Image wsoStatusPillBg;
    private TextMeshProUGUI wsoStatusPillText;
    private AlertPulseDriver wsoAlert;
    private EmiGlitchOverlay wsoGlitch;
    private AircraftBootSequence wsoBoot;

    private float nextTextRefresh;
    private float backlight = -1f;
    private bool dark = true;
    private bool uiBuilt;
    private bool lastPowered;
    private bool lastVisible;
    private float faultClearTimer;
    private float abPulsePhase;
    private int shownSecond = -1;
    private int prevNozDeg = -1;
    private int prevEngLPct = -1;
    private int prevEngRPct = -1;
    private int prevLiftPct = -1;
    private int prevFoldPct = -1;
    private int prevAgl = -1;
    private int prevFuel = -1;
    private int prevVsTenths = int.MinValue;
    private LandingGear.GearState prevGear = (LandingGear.GearState)(-1);
    private bool prevAbLocked;
    private bool hasPrevAb;
    private int prevDorsalLoaded = -1;
    private int prevCannonAmmo = -1;
    private string prevBlockReason;
    private bool hasPrevBlock;

    private static string[] BuildPercentCache()
    {
        var arr = new string[101];
        for (int i = 0; i <= 100; i++) arr[i] = i + "%";
        return arr;
    }

    private static string[] BuildDegreeCache()
    {
        var arr = new string[91];
        for (int i = 0; i <= 90; i++) arr[i] = i + "\u00B0";
        return arr;
    }

    private static string[] BuildDorsalCountCache()
    {
        var arr = new string[Kr37Domain.DorsalCellCount + 1];
        for (int i = 0; i <= Kr37Domain.DorsalCellCount; i++) arr[i] = i + "/" + Kr37Domain.DorsalCellCount;
        return arr;
    }

    private static string[] BuildCellTagCache()
    {
        var arr = new string[Kr37Domain.DorsalCellCount];
        for (int i = 0; i < Kr37Domain.DorsalCellCount; i++) arr[i] = "D" + (i + 1);
        return arr;
    }

    internal static void Install(
        Aircraft aircraft,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        Renderer tacScreenRenderer,
        Kr37CockpitNightLights nightCtrl,
        int layer)
    {
        Transform centerPanel = nodes.TryGetValue("CenterSysDisplay", out Transform c) && c != null ? c : null;
        Transform wsoPanel = nodes.TryGetValue("WsoDisplay", out Transform w) && w != null ? w : null;
        if (centerPanel == null && wsoPanel == null) return;

        Renderer probe = centerPanel != null ? centerPanel.GetComponent<Renderer>() : wsoPanel.GetComponent<Renderer>();
        Kr37AvionicsDisplay ctrl = aircraft.gameObject.AddComponent<Kr37AvionicsDisplay>();
        ctrl.aircraft = aircraft;
        ctrl.cockpitPart = cockpitPart;
        ctrl.visibilityProbe = probe;
        ctrl.tacRenderer = tacScreenRenderer;
        ctrl.nightLights = nightCtrl;
        ctrl.cockpitLayer = layer;
        if (nodes.TryGetValue("Cockpit_Emit_Gauges", out Transform gauges) && gauges != null)
            ctrl.standby = gauges.GetComponent<Renderer>();

        if (centerPanel != null)
            ctrl.centerHost = CreatePanelHost("KR37CenterSyn", centerPanel, aircraft.transform, layer, 0.0018f);
        if (wsoPanel != null)
        {
            ctrl.wsoHost = CreatePanelHost("KR37WsoSyn", wsoPanel, aircraft.transform, layer, 0.0018f);
            ctrl.rightPanel = wsoPanel.GetComponent<Renderer>();
        }
        if (nodes.TryGetValue("Cockpit_Clock", out Transform clock) && clock != null)
        {
            // The authored quad positions the digits over the recessed clock window.
            // The clock mesh is GPU-only. Its face shares the centre display's
            // rake, baked into the FBX vertices rather than the transform.
            Transform parallel = ctrl.centerHost != null ? ctrl.centerHost : null;
            Transform host = CreatePanelHost("KR37Clock", clock, aircraft.transform, layer, 0.0025f, parallel);
            ctrl.clockReadout = CreateClockText("KR37ClockText", host, 0.001f, layer);
            // Drop only the preview face on this prefab. Unity resets forceRenderingOff
            // when it clones an aircraft, which would layer the sample digits over the time.
            clock.GetComponent<MeshFilter>().sharedMesh = null;
        }
    }

    private static Transform CreatePanelHost(string name, Transform panel, Transform aircraftRoot, int layer,
        float normalOffset, Transform parallel = null)
    {
        var host = new GameObject(name) { layer = layer };
        host.transform.SetParent(panel, false);
        Mesh mesh = panel.GetComponent<MeshFilter>().sharedMesh;
        Vector3[] normals = mesh.isReadable ? mesh.normals : null;
        Vector3 dirToPilot = normals != null && normals.Length > 0 ? panel.TransformDirection(normals[0]) :
            parallel != null ? -parallel.forward : -panel.forward;
        if (Vector3.Dot(dirToPilot, aircraftRoot.forward) > 0f) dirToPilot = -dirToPilot;
        host.transform.rotation = Quaternion.LookRotation(-dirToPilot, aircraftRoot.up);
        host.transform.position = panel.TransformPoint(mesh.bounds.center) + dirToPilot * normalOffset;
        return host.transform;
    }

    private void Start()
    {
        if (aircraft == null) return;
        displayBlock = new MaterialPropertyBlock();
        propulsion = aircraft.GetComponent<Kr37Propulsion>();
        armament = aircraft.GetComponent<Kr37ArmamentState>();
        ResolveDorsalStation();

        if (cockpitPart != null)
            cockpitPart.onApplyDamage += OnCockpitDamage;

        if (Application.isBatchMode || GameManager.IsHeadless) return;

        palette = CockpitThemePalette.Resolve(CockpitThemePreset.Kr37Stovl);
        if (clockReadout != null) clockReadout.color = palette.Caution;

        BuildLiveUi();
        uiBuilt = true;

        bool hotStart = aircraft.Ignition && aircraft.speed > 20f;
        lastPowered = aircraft.Ignition && !aircraft.disabled && (cockpitPart == null || !cockpitPart.IsDetached());
        if (hotStart)
        {
            if (centerBoot != null) centerBoot.SkipToOperational();
            if (wsoBoot != null) wsoBoot.SkipToOperational();
        }
        else if (lastPowered)
        {
            if (centerBoot != null) centerBoot.TriggerBoot();
            if (wsoBoot != null) wsoBoot.TriggerBoot();
        }
    }

    private void OnDestroy()
    {
        if (cockpitPart != null)
            cockpitPart.onApplyDamage -= OnCockpitDamage;
        if (nightLights != null)
            nightLights.SetBootLedOverride(false, 0, 0f);
    }

    private void OnCockpitDamage(UnitPart.OnApplyDamage hit)
    {
        if (!uiBuilt) return;
        float severity = hit.detached ? 1f : Mathf.Clamp01(0.35f + (100f - hit.hitPoints) * 0.008f);
        TriggerHitFault(severity);
    }

    private void TriggerHitFault(float severity)
    {
        faultClearTimer = Mathf.Lerp(0.42f, 0.85f, severity);
        if (centerGlitch != null) centerGlitch.TriggerGlitch(severity, faultClearTimer, (uint)(Time.frameCount * 73856093));
        if (wsoGlitch != null) wsoGlitch.TriggerGlitch(severity, faultClearTimer, (uint)(Time.frameCount * 19349663));
        if (centerBoot != null && lastPowered) centerBoot.TriggerFault(severity);
        if (wsoBoot != null && lastPowered) wsoBoot.TriggerFault(severity);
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

    private void BuildLiveUi()
    {
        CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.Kr37Stovl);
        if (centerHost != null) BuildCenterDisplay(in spec);
        if (wsoHost != null) BuildWsoDisplay(in spec);
    }

    private Canvas CreateWorldCanvas(string name, Transform host, float widthPx, float heightPx, float worldWidthM, out RectTransform rt)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        go.layer = cockpitLayer;
        rt = (RectTransform)go.transform;
        rt.SetParent(host, false);
        rt.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        rt.sizeDelta = new Vector2(widthPx, heightPx);
        rt.localScale = Vector3.one * (worldWidthM / widthPx);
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

    private void BuildCenterDisplay(in CockpitThemeSpec spec)
    {
        centerCanvas = CreateWorldCanvas("KR37CenterCanvas", centerHost, CenterCanvasW, CenterCanvasH, CenterPanelWorldW, out RectTransform rootRt);
        centerShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "KR37CenterShell", CenterCanvasW, CenterCanvasH, in spec,
            pageTitle: "STOVL / PROP", callsign: "KR-37", softkeys: CenterSoftkeys, railFraction: 0f);
        centerShell.SetSoftkey(0, CenterSoftkeys[0], active: true);
        centerShell.SetHeaderStatus("BUS OK", AlertSeverity.Nominal);

        RectTransform content = centerShell.Content;
        centerLiveGroup = content.gameObject.AddComponent<CanvasGroup>();
        centerLiveGroup.interactable = false;
        centerLiveGroup.blocksRaycasts = false;
        float cw = centerShell.Layout.Content.W;
        float ch = centerShell.Layout.Content.H;

        // Left zone: 3BSM vectoring arc dial + AB LOCK / AB READY pill.
        float leftW = 204f;
        AvFrame arcCard = AvFrame.Add(content, "ArcCard", default);
        arcCard.TacticalCut = 6f;
        arcCard.Stroke = 1f;
        arcCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(arcCard.rectTransform, 0f, 0f, leftW, ch);

        TextMeshProUGUI arcTitle = AircraftCockpitUiKit.MakeLabel(arcCard.rectTransform, "ArcTitle", AvTextRole.Micro, "3BSM VECTOR", palette.Dim, TextAlignmentOptions.MidlineLeft);
        AvLay.Place(arcTitle.rectTransform, 10f, 6f, leftW - 20f, 16f);

        nozzleArc = AnimatedArcGauge.Create(arcCard.rectTransform, "NozzleArc", in palette);
        nozzleArc.StartAngleDeg = 180f;
        nozzleArc.SweepAngleDeg = 90f;
        nozzleArc.Thickness = 11f;
        nozzleArc.WarningStart01 = 0.50f;
        nozzleArc.DangerStart01 = 0.85f;
        AvLay.Place(nozzleArc.rectTransform, 18f, 26f, 168f, 168f);

        nozzleValueText = AircraftCockpitUiKit.MakeLabel(arcCard.rectTransform, "NozzleValue", AvTextRole.Headline, "0\u00B0", palette.Ink, TextAlignmentOptions.Center);
        AvLay.Place(nozzleValueText.rectTransform, 92f, 82f, 84f, 36f);

        TextMeshProUGUI zeroMark = AircraftCockpitUiKit.MakeLabel(arcCard.rectTransform, "ZeroMark", AvTextRole.Micro, "0", palette.Dim, TextAlignmentOptions.MidlineLeft);
        AvLay.Place(zeroMark.rectTransform, 6f, 102f, 18f, 16f);
        TextMeshProUGUI ninetyMark = AircraftCockpitUiKit.MakeLabel(arcCard.rectTransform, "NinetyMark", AvTextRole.Micro, "90", palette.Dim, TextAlignmentOptions.Center);
        AvLay.Place(ninetyMark.rectTransform, 88f, 192f, 28f, 16f);

        abPillBg = MakePill(arcCard.rectTransform, "AbPill", 10f, ch - 42f, leftW - 20f, 30f, palette.Ready, out abPillText, "AB READY", palette.Ground);

        // Right zone: twin thrust ribbons + lift/wing travel bars + 2x2 live data grid.
        float rx = leftW + 10f;
        float rw = cw - rx;

        AvFrame engCard = AvFrame.Add(content, "EngCard", default);
        engCard.TacticalCut = 6f;
        engCard.Stroke = 1f;
        engCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(engCard.rectTransform, rx, 0f, rw, ch);

        float pad = 10f;
        float innerW = rw - pad * 2f;

        TextMeshProUGUI engLblL = AircraftCockpitUiKit.MakeLabel(engCard.rectTransform, "EngLblL", AvTextRole.Micro, "ENG L", palette.Dim);
        AvLay.Place(engLblL.rectTransform, pad, 6f, 62f, 16f);
        engPctL = AircraftCockpitUiKit.MakeLabel(engCard.rectTransform, "EngPctL", AvTextRole.DataStrong, "0%", palette.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Place(engPctL.rectTransform, rw - pad - 54f, 6f, 54f, 16f);
        engBarL = AnimatedBarGauge.Create(engCard.rectTransform, "EngBarL", in palette, thrustRibbon: true);
        engBarL.WarningStart01 = 0.80f;
        engBarL.DangerStart01 = 0.94f;
        AvLay.Place(engBarL.rectTransform, pad, 24f, innerW, 20f);

        TextMeshProUGUI engLblR = AircraftCockpitUiKit.MakeLabel(engCard.rectTransform, "EngLblR", AvTextRole.Micro, "ENG R", palette.Dim);
        AvLay.Place(engLblR.rectTransform, pad, 50f, 62f, 16f);
        engPctR = AircraftCockpitUiKit.MakeLabel(engCard.rectTransform, "EngPctR", AvTextRole.DataStrong, "0%", palette.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Place(engPctR.rectTransform, rw - pad - 54f, 50f, 54f, 16f);
        engBarR = AnimatedBarGauge.Create(engCard.rectTransform, "EngBarR", in palette, thrustRibbon: true);
        engBarR.WarningStart01 = 0.80f;
        engBarR.DangerStart01 = 0.94f;
        AvLay.Place(engBarR.rectTransform, pad, 68f, innerW, 20f);

        float halfW = (innerW - 8f) * 0.5f;
        TextMeshProUGUI liftLbl = AircraftCockpitUiKit.MakeLabel(engCard.rectTransform, "LiftLbl", AvTextRole.Micro, "LIFT", palette.Dim);
        AvLay.Place(liftLbl.rectTransform, pad, 96f, 44f, 16f);
        liftDoorVal = AircraftCockpitUiKit.MakeLabel(engCard.rectTransform, "LiftVal", AvTextRole.DataStrong, "SHUT", palette.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Place(liftDoorVal.rectTransform, pad + halfW - 50f, 96f, 50f, 16f);
        liftDoorBar = AnimatedBarGauge.Create(engCard.rectTransform, "LiftBar", in palette, thrustRibbon: false);
        liftDoorBar.Segments = 8;
        liftDoorBar.WarningStart01 = 0.99f;
        liftDoorBar.DangerStart01 = 1.01f;
        AvLay.Place(liftDoorBar.rectTransform, pad, 114f, halfW, 14f);

        float wfX = pad + halfW + 8f;
        TextMeshProUGUI foldLbl = AircraftCockpitUiKit.MakeLabel(engCard.rectTransform, "FoldLbl", AvTextRole.Micro, "WING", palette.Dim);
        AvLay.Place(foldLbl.rectTransform, wfX, 96f, 44f, 16f);
        wingFoldVal = AircraftCockpitUiKit.MakeLabel(engCard.rectTransform, "FoldVal", AvTextRole.DataStrong, "OUT", palette.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Place(wingFoldVal.rectTransform, wfX + halfW - 50f, 96f, 50f, 16f);
        wingFoldBar = AnimatedBarGauge.Create(engCard.rectTransform, "FoldBar", in palette, thrustRibbon: false);
        wingFoldBar.Segments = 8;
        wingFoldBar.WarningStart01 = 0.50f;
        wingFoldBar.DangerStart01 = 1.01f;
        AvLay.Place(wingFoldBar.rectTransform, wfX, 114f, halfW, 14f);

        // 2x2 live telemetry grid (AGL, GEAR, V/S, FUEL)
        float cellH = Mathf.Max(42f, (ch - 144f - 8f) * 0.5f);
        aglVal = MakeStatCell(engCard.rectTransform, "AglCell", pad, 138f, halfW, cellH, "AGL M", "0");
        gearVal = MakeStatCell(engCard.rectTransform, "GearCell", wfX, 138f, halfW, cellH, "GEAR", "DOWN");
        vsVal = MakeStatCell(engCard.rectTransform, "VsCell", pad, 146f + cellH, halfW, cellH, "V/S M/S", "0.0");
        fuelVal = MakeStatCell(engCard.rectTransform, "FuelCell", wfX, 146f + cellH, halfW, cellH, "FUEL", "100%");

        centerAlert = new AlertPulseDriver(centerShell.Ground, null, in palette);
        centerGlitch = EmiGlitchOverlay.Create(rootRt, "CenterGlitch", in palette);

        Renderer[] displays = tacRenderer != null ? new[] { tacRenderer } : null;
        centerBoot = AircraftBootSequence.AttachToCanvas(rootRt, AircraftId.Kr37);
        if (centerBoot != null)
        {
            centerBoot.ReleaseDisplayBlocksOnOperational = true;
            centerBoot.BindVeil(null, centerLiveGroup);
            centerBoot.BindEmissiveRenderers(displays, null, null);
        }

        ApplyLayerRecursive(centerCanvas.transform);
    }

    private void BuildWsoDisplay(in CockpitThemeSpec spec)
    {
        wsoCanvas = CreateWorldCanvas("KR37WsoCanvas", wsoHost, WsoCanvasW, WsoCanvasH, WsoPanelWorldW, out RectTransform rootRt);
        wsoShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "KR37WsoShell", WsoCanvasW, WsoCanvasH, in spec,
            pageTitle: "ARMAMENT / WSO", callsign: "KR-37", softkeys: WsoSoftkeys, railFraction: 0f);
        wsoShell.SetSoftkey(0, WsoSoftkeys[0], active: true);
        wsoShell.SetHeaderStatus("SMS OK", AlertSeverity.Nominal);

        RectTransform content = wsoShell.Content;
        wsoLiveGroup = content.gameObject.AddComponent<CanvasGroup>();
        wsoLiveGroup.interactable = false;
        wsoLiveGroup.blocksRaycasts = false;
        float cw = wsoShell.Layout.Content.W;
        float ch = wsoShell.Layout.Content.H;

        // Left zone: 12-cell KRD-9 dorsal bay matrix + 30mm cannon ammo bar.
        float leftW = 278f;
        AvFrame bayCard = AvFrame.Add(content, "BayCard", default);
        bayCard.TacticalCut = 6f;
        bayCard.Stroke = 1f;
        bayCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(bayCard.rectTransform, 0f, 0f, leftW, ch);

        TextMeshProUGUI bayHdr = AircraftCockpitUiKit.MakeLabel(bayCard.rectTransform, "BayHdr", AvTextRole.Micro, "DORSAL BAY // KRD-9", palette.Dim);
        AvLay.Place(bayHdr.rectTransform, 10f, 6f, 180f, 16f);
        dorsalCountBadge = AircraftCockpitUiKit.MakeLabel(bayCard.rectTransform, "DorsalCount", AvTextRole.DataStrong, "12/12", palette.Ready, TextAlignmentOptions.MidlineRight);
        AvLay.Place(dorsalCountBadge.rectTransform, leftW - 76f, 6f, 66f, 16f);

        const int cols = 4;
        const int rows = 3;
        float gap = 6f;
        float gridX = 10f;
        float gridY = 28f;
        float cellW = (leftW - 20f - gap * (cols - 1)) / cols;
        float cellH = 44f;

        for (int i = 0; i < Kr37Domain.DorsalCellCount; i++)
        {
            int col = i % cols;
            int row = i / cols;
            float x = gridX + col * (cellW + gap);
            float y = gridY + row * (cellH + gap);

            AvFrame cell = AvFrame.Add(bayCard.rectTransform, "Cell_" + (i + 1), default);
            cell.TacticalCut = 4f;
            cell.Stroke = 1f;
            cell.Paint(palette.Ground, palette.Hairline);
            AvLay.Place(cell.rectTransform, x, y, cellW, cellH);

            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            fillGo.transform.SetParent(cell.rectTransform, false);
            Image fill = fillGo.GetComponent<Image>();
            fill.color = palette.Ready;
            fill.raycastTarget = false;
            AvLay.Place(fill.rectTransform, 4f, cellH - 12f, cellW - 8f, 8f);
            dorsalCellFills[i] = fill;

            TextMeshProUGUI tag = AircraftCockpitUiKit.MakeLabel(cell.rectTransform, "Tag", AvTextRole.Micro, CellTagCache[i], palette.Ink, TextAlignmentOptions.Center);
            AvLay.Place(tag.rectTransform, 2f, 4f, cellW - 4f, 22f);
        }

        float gunY = gridY + rows * (cellH + gap) + 12f;
        TextMeshProUGUI gunHdr = AircraftCockpitUiKit.MakeLabel(bayCard.rectTransform, "GunHdr", AvTextRole.Micro, "30MM GSH-6-30", palette.Dim);
        AvLay.Place(gunHdr.rectTransform, 10f, gunY, 140f, 16f);
        cannonCountText = AircraftCockpitUiKit.MakeLabel(bayCard.rectTransform, "GunCount", AvTextRole.DataStrong, "500", palette.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Place(cannonCountText.rectTransform, leftW - 76f, gunY, 66f, 16f);

        cannonBar = AnimatedBarGauge.Create(bayCard.rectTransform, "CannonBar", in palette, thrustRibbon: false);
        cannonBar.Segments = 12;
        cannonBar.WarningStart01 = 0.99f;
        cannonBar.DangerStart01 = 1.01f;
        cannonBar.FillColor = palette.Primary;
        AvLay.Place(cannonBar.rectTransform, 10f, gunY + 20f, leftW - 20f, 20f);

        // Right zone: animated radar/threat sweep ring + reactive SYSTEM READY / block alert pill.
        float rx = leftW + 10f;
        float rw = cw - rx;

        AvFrame rdrCard = AvFrame.Add(content, "RdrCard", default);
        rdrCard.TacticalCut = 6f;
        rdrCard.Stroke = 1f;
        rdrCard.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(rdrCard.rectTransform, rx, 0f, rw, ch);

        TextMeshProUGUI rdrHdr = AircraftCockpitUiKit.MakeLabel(rdrCard.rectTransform, "RdrHdr", AvTextRole.Micro, "THREAT / RDR", palette.Dim, TextAlignmentOptions.Center);
        AvLay.Place(rdrHdr.rectTransform, 6f, 6f, rw - 12f, 16f);

        float sz = Mathf.Min(rw - 16f, ch - 76f);
        radarSweep = AnimatedRadarSweep.Create(rdrCard.rectTransform, "RadarSweep", in palette, 0.55f);
        AvLay.Place(radarSweep.rectTransform, (rw - sz) * 0.5f, 26f, sz, sz);

        wsoStatusPillBg = MakePill(rdrCard.rectTransform, "WsoStatusPill", 10f, ch - 42f, rw - 20f, 30f, palette.Ready, out wsoStatusPillText, "SYSTEM READY", palette.Ground);

        wsoAlert = new AlertPulseDriver(wsoShell.Ground, null, in palette);
        wsoGlitch = EmiGlitchOverlay.Create(rootRt, "WsoGlitch", in palette);

        wsoBoot = AircraftBootSequence.AttachToCanvas(rootRt, AircraftId.Kr37);
        if (wsoBoot != null)
        {
            wsoBoot.UseDefaultAvUiSound = false;
            wsoBoot.ReleaseDisplayBlocksOnOperational = false;
            wsoBoot.BindVeil(null, wsoLiveGroup);
        }

        ApplyLayerRecursive(wsoCanvas.transform);
    }

    private Image MakePill(RectTransform parent, string name, float x, float y, float w, float h, Color bg, out TextMeshProUGUI label, string text, Color textColor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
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

    private void SetBacklight(Renderer face, float gain)
    {
        if (face == null) return;
        face.GetPropertyBlock(displayBlock);
        displayBlock.SetColor(ShaderIds.EmissionColor, new Color(gain, gain, gain, 1f));
        face.SetPropertyBlock(displayBlock);
    }

    private void SetCanvasesVisible(bool visible)
    {
        if (centerCanvas != null && centerCanvas.enabled != visible) centerCanvas.enabled = visible;
        if (wsoCanvas != null && wsoCanvas.enabled != visible) wsoCanvas.enabled = visible;
    }

    private void LateUpdate()
    {
        if (aircraft == null || displayBlock == null) return;
        bool visible = visibilityProbe != null && visibilityProbe.enabled && visibilityProbe.gameObject.activeInHierarchy;
        bool powered = cockpitPart != null && !aircraft.disabled && aircraft.Ignition && !cockpitPart.IsDetached();
        float dt = Time.unscaledDeltaTime;

        if (uiBuilt)
        {
            if (powered != lastPowered)
            {
                lastPowered = powered;
                if (powered)
                {
                    if (centerBoot != null) centerBoot.TriggerBoot();
                    if (wsoBoot != null) wsoBoot.TriggerBoot();
                }
                else
                {
                    if (centerBoot != null) centerBoot.TriggerShutdown();
                    if (wsoBoot != null) wsoBoot.TriggerShutdown();
                }
            }

            if (faultClearTimer > 0f)
            {
                faultClearTimer -= dt;
                if (faultClearTimer <= 0f)
                {
                    faultClearTimer = 0f;
                    if (centerBoot != null) centerBoot.ClearFault();
                    if (wsoBoot != null) wsoBoot.ClearFault();
                }
            }

            float health01 = cockpitPart != null ? Mathf.Clamp01(cockpitPart.hitPoints / 100f) : 1f;
            var tel = new BootTelemetry(
                powered: powered,
                damaged: cockpitPart != null && cockpitPart.IsDetached(),
                health01: health01,
                faultSeverity01: 0f,
                reducedMotion: AvMotion.ReducedMotion);
            if (centerBoot != null) centerBoot.Tick(dt, in tel);
            if (wsoBoot != null) wsoBoot.Tick(dt, in tel);

            if (nightLights != null)
            {
                BootFrameState bs = centerBoot != null ? centerBoot.CurrentState : default;
                bool overrideLeds = powered && !bs.IsOperational && !bs.IsDark;
                nightLights.SetBootLedOverride(overrideLeds, bs.LedLitCount, bs.LedWavePhase);
            }
        }

        if (!visible)
        {
            if (lastVisible)
            {
                SetCanvasesVisible(false);
                lastVisible = false;
            }
            return;
        }
        lastVisible = true;

        BootFrameState bootState = centerBoot != null ? centerBoot.CurrentState : default;
        bool bootDark = uiBuilt ? bootState.IsDark : !powered;
        float bootGain = uiBuilt ? bootState.EmissionGain : (powered ? 1f : 0f);
        SetCanvasesVisible(!bootDark);

        if (bootDark)
        {
            if (!dark)
            {
                SetBacklight(standby, 0f);
                SetBacklight(visibilityProbe, 0f);
                SetBacklight(rightPanel, 0f);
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

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float day = level != null && level.sun != null
            ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-.06f, .22f, -level.sun.transform.forward.y)) : 1f;
        float gain = Mathf.Lerp(.85f, 1.8f, day) * bootGain;
        if (dark || Mathf.Abs(backlight - gain) > .008f)
        {
            backlight = gain;
            SetBacklight(standby, gain);
            SetBacklight(visibilityProbe, gain);
            SetBacklight(rightPanel, gain);
        }
        dark = false;

        if (clockReadout != null)
        {
            Color cCol = palette.Caution;
            cCol.a = uiBuilt ? bootState.DisplayAlpha : 1f;
            clockReadout.color = cCol;
        }

        // Smooth animated gauges & sweeps update every rendered cockpit frame (zero GC allocs).
        if (uiBuilt)
        {
            if (centerShell != null) centerShell.StepAmbient(dt);
            if (wsoShell != null) wsoShell.StepAmbient(dt);
            if (centerGlitch != null) centerGlitch.Step(dt);
            if (wsoGlitch != null) wsoGlitch.Step(dt);
            if (radarSweep != null) radarSweep.Step(dt);

            if (propulsion != null)
            {
                if (nozzleArc != null) nozzleArc.Step(Mathf.Clamp01(propulsion.NozzleAngleDeg / 90f), dt);
                if (engBarL != null) engBarL.Step(Mathf.Clamp01(propulsion.GetEngineThrustRatio(0)), dt);
                if (engBarR != null) engBarR.Step(Mathf.Clamp01(propulsion.GetEngineThrustRatio(1)), dt);
                if (liftDoorBar != null) liftDoorBar.Step(Mathf.Clamp01(propulsion.LiftDoorPosition), dt);
                if (wingFoldBar != null) wingFoldBar.Step(Mathf.Clamp01(propulsion.WingFoldFraction), dt);

                abPulsePhase += dt * 4.5f;
                if (abPulsePhase > Mathf.PI * 2f) abPulsePhase -= Mathf.PI * 2f;
                if (abPillBg != null && propulsion.AfterburnerLocked && !AvMotion.ReducedMotion)
                {
                    float pulse = 0.65f + 0.35f * Mathf.Sin(abPulsePhase);
                    abPillBg.color = palette.Caution.WithAlpha(pulse);
                }
            }

            if (cannonBar != null && armament != null)
                cannonBar.Step(Mathf.Clamp01(armament.GunAmmoRemaining / (float)Kr37Domain.CannonAmmoRounds), dt);

            for (int i = 0; i < Kr37Domain.DorsalCellCount; i++)
            {
                if (dorsalCellFlash[i] > 0f && dorsalCellFills[i] != null)
                {
                    dorsalCellFlash[i] = Mathf.Max(0f, dorsalCellFlash[i] - dt);
                    float f = dorsalCellFlash[i] / 0.9f;
                    dorsalCellFills[i].color = Color.Lerp(palette.Inert, palette.Caution, f);
                }
            }

            if (centerAlert != null) centerAlert.Step(dt);
            if (wsoAlert != null) wsoAlert.Step(dt);
        }

        if (Time.unscaledTime < nextTextRefresh) return;
        nextTextRefresh = Time.unscaledTime + .12f;

        if (clockReadout != null)
        {
            int second = level != null ? Mathf.FloorToInt(Mathf.Repeat(level.NetworktimeOfDay, 24f) * 3600f) % 86400 : -1;
            if (second != shownSecond)
            {
                shownSecond = second;
                clockReadout.text = second < 0 ? string.Empty : $"{second / 3600:00}:{second / 60 % 60:00}:{second % 60:00}";
            }
        }

        if (!uiBuilt) return;
        RefreshCenterLabels();
        RefreshWsoLabels();
    }

    private void RefreshCenterLabels()
    {
        if (propulsion == null) return;

        int noz = Mathf.Clamp(Mathf.RoundToInt(propulsion.NozzleAngleDeg), 0, 90);
        if (noz != prevNozDeg)
        {
            prevNozDeg = noz;
            AvText.Set(nozzleValueText, DegreeCache[noz]);
        }

        bool abLocked = propulsion.AfterburnerLocked;
        if (!hasPrevAb || abLocked != prevAbLocked)
        {
            hasPrevAb = true;
            prevAbLocked = abLocked;
            if (abPillBg != null) abPillBg.color = abLocked ? palette.Caution : palette.Ready;
            if (abPillText != null)
            {
                abPillText.color = palette.Ground;
                AvText.Set(abPillText, abLocked ? "AB LOCK" : "AB READY");
            }
        }

        int eL = Mathf.Clamp(Mathf.RoundToInt(propulsion.GetEngineThrustRatio(0) * 100f), 0, 100);
        if (eL != prevEngLPct)
        {
            prevEngLPct = eL;
            AvText.Set(engPctL, PercentCache[eL]);
        }

        int eR = Mathf.Clamp(Mathf.RoundToInt(propulsion.GetEngineThrustRatio(1) * 100f), 0, 100);
        if (eR != prevEngRPct)
        {
            prevEngRPct = eR;
            AvText.Set(engPctR, PercentCache[eR]);
        }

        int liftPct = Mathf.Clamp(Mathf.RoundToInt(propulsion.LiftDoorPosition * 100f), 0, 100);
        if (liftPct != prevLiftPct)
        {
            prevLiftPct = liftPct;
            AvText.Set(liftDoorVal, liftPct <= 0 ? "SHUT" : (liftPct >= 100 ? "OPEN" : PercentCache[liftPct]));
            liftDoorVal.color = liftPct > 0 && liftPct < 100 ? palette.Caution : palette.Ink;
        }

        int foldPct = Mathf.Clamp(Mathf.RoundToInt(propulsion.WingFoldFraction * 100f), 0, 100);
        if (foldPct != prevFoldPct)
        {
            prevFoldPct = foldPct;
            AvText.Set(wingFoldVal, foldPct <= 0 ? "OUT" : (foldPct >= 100 ? "FOLD" : PercentCache[foldPct]));
            wingFoldVal.color = foldPct > 0 && foldPct < 100 ? palette.Caution : palette.Ink;
        }

        int height = Mathf.Max(0, Mathf.RoundToInt(aircraft.radarAlt));
        if (height != prevAgl)
        {
            prevAgl = height;
            AvText.Set(aglVal, height.ToString());
        }

        LandingGear.GearState gs = aircraft.gearState;
        if (gs != prevGear)
        {
            prevGear = gs;
            switch (gs)
            {
                case LandingGear.GearState.LockedExtended:
                    AvText.Set(gearVal, "DOWN"); gearVal.color = palette.Ready; break;
                case LandingGear.GearState.LockedRetracted:
                    AvText.Set(gearVal, "UP"); gearVal.color = palette.Ink; break;
                case LandingGear.GearState.Extending:
                    AvText.Set(gearVal, "EXT"); gearVal.color = palette.Caution; break;
                case LandingGear.GearState.Retracting:
                    AvText.Set(gearVal, "RET"); gearVal.color = palette.Caution; break;
                default:
                    AvText.Set(gearVal, "---"); gearVal.color = palette.Dim; break;
            }
        }

        float rate = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
        int vsTenths = Mathf.RoundToInt(rate * 10f);
        if (vsTenths != prevVsTenths)
        {
            prevVsTenths = vsTenths;
            if (aircraft.rb == null)
                AvText.Set(vsVal, "---");
            else
                AvText.Set(vsVal, rate.ToString(Mathf.Abs(rate) < 99.95f ? "+0.0;-0.0;0.0" : "+0;-0;0", System.Globalization.CultureInfo.InvariantCulture));
        }

        int fuel = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(aircraft.GetFuelLevel()) * 100f), 0, 100);
        if (fuel != prevFuel)
        {
            prevFuel = fuel;
            AvText.Set(fuelVal, PercentCache[fuel]);
            fuelVal.color = fuel < 15 ? palette.Danger : (fuel < 25 ? palette.Caution : palette.Ink);
        }

        bool danger = fuel < 15;
        bool caution = !danger && (abLocked || fuel < 25 || (foldPct > 0 && foldPct < 100) || (liftPct > 0 && liftPct < 100));
        if (centerAlert != null)
            centerAlert.SetSeverity(danger ? AlertSeverity.Danger : (caution ? AlertSeverity.Caution : AlertSeverity.Nominal));
        if (centerShell != null)
            centerShell.SetAnnunciators(caution, danger, acknowledged: false);
    }

    private void RefreshWsoLabels()
    {
        if (armament == null) return;
        ResolveDorsalStation();
        int loaded = Mathf.Clamp(dorsalStation != null ? dorsalStation.GetAmmoTotal() : armament.DorsalLoadedCount, 0, Kr37Domain.DorsalCellCount);
        if (loaded != prevDorsalLoaded)
        {
            if (prevDorsalLoaded > loaded)
            {
                for (int i = loaded; i < prevDorsalLoaded && i < Kr37Domain.DorsalCellCount; i++)
                    dorsalCellFlash[i] = 0.9f;
            }
            prevDorsalLoaded = loaded;
            if (dorsalCountBadge != null)
            {
                AvText.Set(dorsalCountBadge, DorsalCountCache[loaded]);
                dorsalCountBadge.color = loaded == 0 ? palette.Danger : (loaded <= 3 ? palette.Caution : palette.Ready);
            }
            for (int i = 0; i < Kr37Domain.DorsalCellCount; i++)
            {
                if (dorsalCellFills[i] == null) continue;
                if (dorsalCellFlash[i] > 0f) continue;
                dorsalCellFills[i].color = i < loaded ? palette.Ready : palette.Inert;
            }
        }

        int ammo = Mathf.Max(0, armament.GunAmmoRemaining);
        if (ammo != prevCannonAmmo)
        {
            prevCannonAmmo = ammo;
            if (cannonCountText != null)
            {
                AvText.Set(cannonCountText, ammo.ToString());
                cannonCountText.color = ammo < 50 ? palette.Danger : (ammo < 120 ? palette.Caution : palette.Ink);
            }
        }

        string blk = armament.LastDorsalBlockReason;
        if (!hasPrevBlock || !string.Equals(blk, prevBlockReason, StringComparison.Ordinal))
        {
            hasPrevBlock = true;
            prevBlockReason = blk;
            bool blocked = !string.IsNullOrEmpty(blk);
            if (wsoStatusPillBg != null) wsoStatusPillBg.color = blocked ? palette.Danger : palette.Ready;
            if (wsoStatusPillText != null)
            {
                wsoStatusPillText.color = palette.Ground;
                AvText.Set(wsoStatusPillText, blocked ? blk : "SYSTEM READY");
            }
            if (wsoAlert != null)
                wsoAlert.SetSeverity(blocked ? AlertSeverity.Danger : AlertSeverity.Nominal);
            if (wsoShell != null)
                wsoShell.SetAnnunciators(caution: false, danger: blocked, acknowledged: false);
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
