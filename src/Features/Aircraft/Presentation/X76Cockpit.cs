using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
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

internal static class X76Cockpit
{
    private const float StickPivotDrop = 0.055f;
    private const float ThrottleTravel = 0.14f;

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = ResolvePart(nodes, "BS_X76_Fuselage_Cockpit", "BS_X76_Fuselage_Center");
        if (cockpit == null || cockpitPart == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("X-76 Sprint requires the native cockpit, damage part, and at least one pilot.");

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
        Renderer screen = nodes.TryGetValue("Tacscreen", out Transform tacNode) && tacNode != null
            ? tacNode.GetComponent<Renderer>()
            : null;
        if (oldScreen == null || screen == null || oldScreen.sharedMaterial == null)
            throw new InvalidOperationException("X-76 Sprint Tacscreen is missing its native material binding.");

        int cockpitLayer = oldScreen.gameObject.layer;
        screen.sharedMaterial = oldScreen.sharedMaterial;
        cockpit.tacScreenRender = screen;
        cockpit.aircraft = aircraft;

        X76StatusDisplay.RefitStores(aircraft, cockpit);
        X76StatusDisplay.RefitMapAndStatus(aircraft, parameters);

        BindControls(aircraft, cockpit, nodes);

        if (nodes.TryGetValue("MissileWarning_Lamp", out Transform warnTf) && warnTf != null)
            BindWarning(aircraft, warnTf.GetComponent<Renderer>(), cockpitLayer);

        BindCanopy(aircraft, cockpitPart, nodes);
        BindLighting(aircraft, cockpit, cockpitPart, nodes, cockpitLayer);
        X76StopFoldSynoptic.Install(aircraft, cockpitPart, nodes, cockpitLayer);

        ConfigureRenderVisibility(aircraft, cockpitPart, nodes, cockpitLayer);
    }

    private static void SeatCrew(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        if (!nodes.TryGetValue("pilot", out Transform leftAnchor) || leftAnchor == null)
            throw new InvalidOperationException("X-76 Sprint missing pilot seat anchor.");

        bool hasRight = nodes.TryGetValue("pilot_R", out Transform rightAnchor) && rightAnchor != null && aircraft.pilots.Length >= 2;
        Pilot[] crew = hasRight ? new[] { aircraft.pilots[0], aircraft.pilots[1] } : new[] { aircraft.pilots[0] };

        for (int i = crew.Length; i < aircraft.pilots.Length; i++)
        {
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        }
        aircraft.pilots = crew;

        for (int seat = 0; seat < crew.Length; seat++)
        {
            Pilot member = crew[seat];
            if (member == null) continue;
            Transform anchor = seat == 0 ? leftAnchor : rightAnchor;
            DisableStaticPilotMesh(anchor);
            member.transform.SetParent(anchor, false);
            member.transform.localScale = Vector3.one * 0.90f;
            member.transform.SetPositionAndRotation(anchor.position - aircraft.transform.up * 0.04f, aircraft.transform.rotation);
            member.aircraft = aircraft;
            member.unitPart = cockpitPart;
            if (member.pilotCollider != null) member.pilotCollider.enabled = true;
            foreach (Renderer r in member.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null) r.enabled = true;
            }
        }
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        var sticks = new List<Cockpit.Joystick>(2);
        if (nodes.TryGetValue("Stick", out Transform leftStick) && leftStick != null)
        {
            Transform motion = MotionPivot(leftStick, aircraft, "X76StickMotion_L", -aircraft.transform.up * StickPivotDrop);
            sticks.Add(new Cockpit.Joystick { transform = motion, range = 12f });
        }
        if (nodes.TryGetValue("Stick_Copilot", out Transform rightStick) && rightStick != null)
        {
            Transform motion = MotionPivot(rightStick, aircraft, "X76StickMotion_R", -aircraft.transform.up * StickPivotDrop);
            sticks.Add(new Cockpit.Joystick { transform = motion, range = 12f });
        }
        if (sticks.Count > 0) cockpit.joysticks = sticks.ToArray();

        if (nodes.TryGetValue("Throttle", out Transform throttleNode) && throttleNode != null)
        {
            Transform throttle = MotionPivot(throttleNode, aircraft, "X76ThrottleMotion", Vector3.zero);
            if (throttle.parent != null)
                throttle.parent.position -= aircraft.transform.forward * (ThrottleTravel * 0.5f);
            cockpit.throttles = new[]
            {
                new Cockpit.Throttle { transform = throttle, rotation = false, motion = true, range = ThrottleTravel }
            };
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
            throw new InvalidOperationException("X-76 Sprint requires the native canopy ejection system.");

        for (int i = 0; i < donors.Length; i++)
        {
            if (donors[i] != null && donors[i] != canopy) Object.DestroyImmediate(donors[i]);
        }

        if (!nodes.TryGetValue("Canopy", out Transform glass) || glass == null)
            throw new InvalidOperationException("X-76 Sprint missing Canopy node.");

        if (!nodes.TryGetValue("CanopyMount", out Transform mount) || mount == null)
        {
            var created = new GameObject("CanopyMount").transform;
            created.SetParent(glass.parent, false);
            created.SetPositionAndRotation(glass.position, aircraft.transform.rotation);
            glass.SetParent(created, true);
            mount = created;
        }

        glass.gameObject.layer = canopy.gameObject.layer;
        Transform hinge = MotionPivot(mount, aircraft, "X76CanopyHinge", Vector3.zero);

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

        var shellList = new List<Renderer>(4);
        AddRenderer(nodes, "Canopy", shellList);
        AddRenderer(nodes, "Canopy_Frame", shellList);
        AddRenderer(nodes, "Canopy_Int", shellList);
        AddRenderer(nodes, "Canopy_Frame_Int", shellList);
        Renderer[] shell = shellList.ToArray();

        Bounds bounds = X76Template.ComputeLocalBounds(glass, shell);
        BoxCollider box = glass.GetComponent<BoxCollider>();
        if (box == null) box = glass.gameObject.AddComponent<BoxCollider>();
        box.center = bounds.center;
        box.size = bounds.size;
        box.enabled = false;
        canopy.ejectionCollider = box;
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = hinge, hingeAngle = 52f } };

        var glassRenderers = new List<Renderer>(shell.Length);
        for (int i = 0; i < shell.Length; i++)
        {
            Material mat = shell[i].sharedMaterial;
            if (mat != null && mat.HasProperty("_Cracked_Amount"))
                glassRenderers.Add(shell[i]);
        }
        canopy.glassRenderers = glassRenderers.ToArray();
        aircraft.canopies = new[] { canopy };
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
        if (nodes.TryGetValue("CopilotCamPoint", out Transform camR) && camR != null) anchors.Add(camR);
        if (anchors.Count == 0) anchors.Add(center);

        int idx = 0;
        var lightList = new List<Light>(4);
        foreach (BuildingLights bl in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            if (bl == null) continue;
            bl.renderers = Array.Empty<Renderer>();
            bl.dependentParts = new[] { cockpitPart };
            Light[] lights = bl.lights;
            if (lights == null) continue;
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l == null) continue;
                Transform anchor = anchors[idx++ % anchors.Count];
                l.transform.SetParent(anchor, false);
                l.transform.localPosition = new Vector3(0f, 0.24f, 0.08f);
                l.type = LightType.Point;
                l.range = 1.25f;
                l.color = new Color(0.72f, 0.88f, 0.96f);
                l.intensity = Mathf.Clamp(l.intensity * 0.55f, 0.20f, 0.70f);
                l.cullingMask = 1 << cockpitLayer;
                lightList.Add(l);
            }
        }

        if (lightList.Count == 0)
        {
            for (int i = 0; i < anchors.Count; i++)
            {
                var go = new GameObject("X76CockpitFlood_" + i) { layer = cockpitLayer };
                go.transform.SetParent(anchors[i], false);
                go.transform.localPosition = new Vector3(0f, 0.24f, 0.08f);
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.range = 1.6f;
                l.color = new Color(0.72f, 0.88f, 0.96f);
                l.intensity = 0.65f;
                l.cullingMask = 1 << cockpitLayer;
                lightList.Add(l);
            }
        }

        if (lightList.Count > 0)
        {
            X76CockpitNightLights nightCtrl = cockpit.gameObject.AddComponent<X76CockpitNightLights>();
            nightCtrl.Bind(aircraft, cockpitPart, lightList.ToArray());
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
                if (rName.EndsWith("_LOD") || rName == "Cockpit_Ext" || rName == "MissileWarning_Lamp" ||
                    rName == "pilot" || rName == "pilot_R" || rName.StartsWith("pilot_LOD", StringComparison.Ordinal))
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

        if (nodes.TryGetValue("Canopy_Int", out Transform canInt) && canInt != null) AddInside(canInt.GetComponent<Renderer>());
        if (nodes.TryGetValue("Canopy_InternalView", out Transform canIv) && canIv != null) AddInside(canIv.GetComponent<Renderer>());
        if (nodes.TryGetValue("Canopy_Frame_Int", out Transform cfInt) && cfInt != null)
        {
            foreach (Renderer r in cfInt.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null && !r.name.EndsWith("_LOD")) AddInside(r);
            }
        }

        var exteriorList = new List<Renderer>(4);
        AddRenderer(nodes, "Canopy", exteriorList);
        AddRenderer(nodes, "Canopy_Frame", exteriorList);
        AddRenderer(nodes, "Cockpit_Ext", exteriorList);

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

    private static void DisableStaticPilotMesh(Transform anchor)
    {
        if (anchor == null) return;
        Renderer r = anchor.GetComponent<Renderer>();
        if (r != null)
        {
            r.enabled = false;
            r.forceRenderingOff = true;
            UnityEngine.Object.DestroyImmediate(r);
        }
        MeshFilter mf = anchor.GetComponent<MeshFilter>();
        if (mf != null) UnityEngine.Object.DestroyImmediate(mf);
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

internal sealed class X76CockpitNightLights : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Light[] lights;
    private bool currentOn;

    internal void Bind(Aircraft ac, UnitPart part, Light[] floodLights)
    {
        aircraft = ac;
        cockpitPart = part;
        lights = floodLights;
        Apply(false);
    }

    private void LateUpdate()
    {
        if (aircraft == null || lights == null || lights.Length == 0) return;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        bool night = level != null && WeatherViewSample.IsNightHour(Mathf.Repeat(level.timeOfDay, 24f));
        bool insideVisible = aircraft.cockpitRenderers != null && aircraft.cockpitRenderers.Length > 0
            && aircraft.cockpitRenderers[0] != null && aircraft.cockpitRenderers[0].enabled;
        bool powered = !aircraft.disabled && aircraft.Ignition && cockpitPart != null && !cockpitPart.IsDetached();
        bool want = night && insideVisible && powered;
        if (want != currentOn) Apply(want);
    }

    private void Apply(bool on)
    {
        currentOn = on;
        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i] != null && lights[i].enabled != on) lights[i].enabled = on;
        }
    }
}

internal sealed class X76StopFoldSynoptic : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer visibilityProbe;
    [SerializeField] private TextMeshPro primaryReadout;
    [SerializeField] private TextMeshPro secondaryReadout;
    private X76Propulsion propulsion;
    private X76RescueAndRampOps ops;
    private float nextUpdate;
    private bool dark;

    private static readonly Color CyanColor = new Color(0.32f, 0.90f, 0.96f);
    private static readonly Color AmberColor = new Color(0.96f, 0.72f, 0.22f);
    private static readonly Color GreenColor = new Color(0.35f, 0.92f, 0.56f);

    internal static void Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        Transform anchor = nodes.TryGetValue("CenterSysDisplay", out Transform center) && center != null
            ? center
            : nodes.TryGetValue("Tacscreen", out Transform tac) ? tac : null;
        if (anchor == null) return;

        Renderer probe = anchor.GetComponent<Renderer>();
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (font == null) return;

        var host = new GameObject("X76StopFoldSynoptic");
        host.layer = cockpitLayer;
        host.transform.SetParent(anchor, false);
        host.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, -0.008f), Quaternion.identity);

        X76StopFoldSynoptic syn = host.AddComponent<X76StopFoldSynoptic>();
        syn.aircraft = aircraft;
        syn.cockpitPart = cockpitPart;
        syn.visibilityProbe = probe;
        syn.primaryReadout = CreateSynopticText(font, "X76PrimarySyn", host.transform, new Vector3(0f, 0.028f, 0f), 0.0010f, CyanColor, cockpitLayer, 11.0f, 44f);
        syn.secondaryReadout = CreateSynopticText(font, "X76OpsSyn", host.transform, new Vector3(0f, -0.014f, 0f), 0.00095f, GreenColor, cockpitLayer, 10.5f, 34f);
    }

    private void Start()
    {
        if (aircraft == null) return;
        propulsion = aircraft.GetComponent<X76Propulsion>();
        ops = aircraft.GetComponent<X76RescueAndRampOps>();
    }

    private void LateUpdate()
    {
        if (primaryReadout == null || Time.unscaledTime < nextUpdate) return;
        nextUpdate = Time.unscaledTime + 0.12f;

        bool visible = visibilityProbe != null && visibilityProbe.enabled && visibilityProbe.gameObject.activeInHierarchy;
        bool powered = aircraft != null && cockpitPart != null && !aircraft.disabled && aircraft.Ignition && !cockpitPart.IsDetached();
        if (!visible || !powered)
        {
            if (!dark)
            {
                primaryReadout.text = string.Empty;
                if (secondaryReadout != null) secondaryReadout.text = string.Empty;
                dark = true;
            }
            return;
        }

        dark = false;
        if (propulsion != null)
        {
            string mode = X76Propulsion.ModeLabel(propulsion.RequestMode);
            string phase = X76Propulsion.PhaseLabel(propulsion.Phase);
            int tilt = Mathf.RoundToInt(propulsion.TiltDeg);
            int rpmPct = Mathf.RoundToInt(propulsion.RotorRpmRatio * 100f);
            int foldPct = Mathf.RoundToInt((propulsion.FoldDeg / 90f) * 100f);
            bool transitioning = propulsion.Phase == X76StopFoldPhase.TiltTransition || propulsion.Phase == X76StopFoldPhase.FeatherAndIndexStop;
            primaryReadout.color = transitioning ? AmberColor : CyanColor;
            primaryReadout.text = "MODE " + mode + " | " + phase + "\nTLT " + tilt + "°  RPM " + rpmPct + "%  FLD " + foldPct + "%";
        }

        if (secondaryReadout != null)
        {
            int kts = Mathf.RoundToInt(aircraft.speed * 1.943844f);
            string hoist = ops != null ? (ops.HoistDeployed ? "DPL" : (ops.HoistBlockedReason != null ? "LCK" : "STW")) : "---";
            string ramp = ops != null ? (ops.RampOpen ? "OPN" : (ops.RampBlockedReason != null ? "LCK" : "CLS")) : "---";
            secondaryReadout.color = (ops != null && (ops.HoistDeployed || ops.RampOpen)) ? AmberColor : GreenColor;
            secondaryReadout.text = "IAS " + kts + " KT\nHST " + hoist + " | RMP " + ramp;
        }
    }

    private static TextMeshPro CreateSynopticText(
        TMP_FontAsset font,
        string name,
        Transform parent,
        Vector3 localPos,
        float scale,
        Color color,
        int layer,
        float fontSize,
        float height)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro));
        go.layer = layer;
        TextMeshPro tmp = go.GetComponent<TextMeshPro>();
        tmp.rectTransform.SetParent(parent, false);
        tmp.rectTransform.SetLocalPositionAndRotation(localPos, Quaternion.identity);
        tmp.rectTransform.localScale = Vector3.one * scale;
        tmp.rectTransform.sizeDelta = new Vector2(190f, height);
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.isOrthographic = true;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableWordWrapping = false;
        tmp.color = color;
        tmp.text = string.Empty;
        tmp.renderer.shadowCastingMode = ShadowCastingMode.Off;
        return tmp;
    }
}

internal static class X76StatusDisplay
{
    private const string MapIconAsset = "BoscaliSummer.X76Sprint.MapIcon";
    private const string StoresProfileAsset = "BoscaliSummer.X76Sprint.StoresProfile";
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;

    internal static void RefitStores(Aircraft aircraft, Cockpit cockpit)
    {
        if (GameManager.IsHeadless || aircraft == null || cockpit == null) return;
        GameObject source = cockpit.tacScreenUIPrefab;
        if (source == null || source.GetComponentInChildren<PylonIndicator>(true) == null) return;

        Sprite profileSprite = LoadStoresProfile();
        if (profileSprite == null)
        {
            GameObject gaugeOnly = Object.Instantiate(source, aircraft.transform.parent);
            gaugeOnly.name = "BS_X76_TacScreen";
            X76TacticalVector.Install(gaugeOnly);
            cockpit.tacScreenUIPrefab = gaugeOnly;
            return;
        }

        GameObject display = Object.Instantiate(source, aircraft.transform.parent);
        display.name = "BS_X76_TacScreen";
        PylonIndicator indicator = display.GetComponentInChildren<PylonIndicator>(true);
        Image profile = indicator.GetComponent<Image>();
        PylonIndicator.PylonElementSet[] oldSets = indicator.pylonElementSets;
        HardpointSet[] stations = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
        if (profile == null || oldSets == null || stations == null || oldSets.Length < stations.Length)
        {
            Object.DestroyImmediate(display);
            return;
        }

        profile.sprite = profileSprite;
        profile.color = Color.white;
        profile.preserveAspect = true;

        var sets = new PylonIndicator.PylonElementSet[stations.Length];
        for (int i = 0; i < oldSets.Length; i++)
        {
            PylonIndicator.PylonElementSet set = oldSets[i];
            Image[] markers = set.pylonImages;
            if (i >= stations.Length)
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
        X76TacticalVector.Install(display);
        cockpit.tacScreenUIPrefab = display;
    }

    internal static void RefitMapAndStatus(Aircraft aircraft, AircraftParameters parameters)
    {
        if (aircraft == null) return;
        Sprite mapIcon = LoadMapIcon();
        if (mapIcon != null && ((Unit)aircraft).definition != null)
        {
            ((Unit)aircraft).definition.mapIcon = mapIcon;
            ((Unit)aircraft).definition.mapOrient = true;
        }
        if (parameters != null && parameters.StatusDisplay != null && parameters.StatusDisplay.name != "BS_X76_StatusDisplay")
        {
            GameObject prefab = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
            prefab.name = "BS_X76_StatusDisplay";
            parameters.StatusDisplay = prefab;
        }
    }

    private static Sprite LoadMapIcon()
    {
        if (cachedMapIcon != null) return cachedMapIcon;
        cachedMapIcon = AssetStore.Sprite(MapIconAsset, 100f, 512 * 1024);
        if (cachedMapIcon != null) cachedMapIcon.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedMapIcon;
    }

    private static Sprite LoadStoresProfile()
    {
        if (cachedStoresProfile != null) return cachedStoresProfile;
        cachedStoresProfile = AssetStore.Sprite(StoresProfileAsset, 100f, 1024 * 1024);
        if (cachedStoresProfile == null)
            cachedStoresProfile = AssetStore.Sprite(StoresProfileAsset + ".png", 100f, 1024 * 1024);
        if (cachedStoresProfile != null) cachedStoresProfile.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedStoresProfile;
    }
}

internal sealed class X76TacticalVector : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI label;
    private X76Propulsion propulsion;
    private X76StopFoldPhase shownPhase = (X76StopFoldPhase)255;
    private X76FlightRequestMode shownMode = (X76FlightRequestMode)255;
    private int shownTilt = -1;
    private string caption;

    internal static void Install(GameObject display)
    {
        NozzleGauge gauge = display.GetComponentInChildren<NozzleGauge>(true);
        if (gauge == null || gauge.label == null) return;
        X76TacticalVector tv = gauge.gameObject.AddComponent<X76TacticalVector>();
        tv.label = gauge.label;
    }

    internal void Bind(Aircraft aircraft)
    {
        propulsion = aircraft != null ? aircraft.GetComponent<X76Propulsion>() : null;
    }

    internal void RefreshCaption()
    {
        if (propulsion == null || label == null || !label.isActiveAndEnabled) return;
        X76FlightRequestMode mode = propulsion.RequestMode;
        X76StopFoldPhase phase = propulsion.Phase;
        int tilt = Mathf.RoundToInt(propulsion.TiltDeg);
        if (shownMode != mode || shownPhase != phase || shownTilt != tilt)
        {
            shownMode = mode;
            shownPhase = phase;
            shownTilt = tilt;
            caption = X76Propulsion.ModeLabel(mode) + " " + tilt + "°";
        }
        if (label.text != caption) label.text = caption;
    }
}
