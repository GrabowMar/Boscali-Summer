using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Services;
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

/// <summary>
/// Windowless Armored COFFIN 360° Synthetic-Vision Cockpit for HX-42 «Lingfeng»:
///  - Exterior (`exteriorRenderers`): OPAQUE livery-matched `Canopy` hatch &amp; satin-obsidian `EODAS_Apertures` ONLY
///    (zero screens or pilot visible from outside!). Hidden in 1P along with forward radome/cockpit shells so the 360° dome is unobstructed.
///  - Interior (`cockpitRenderers`, `cockpitLayer` ONLY): `Canopy_Int` 360° geodesic-hex micro-OLED dome (`Boscali/HX42/CoffinDome`),
///    engraved `Cockpit_Interior`, 48° reclined `EjectionSeat`, large `Tacscreen`, 3 live world-space `AircraftCockpitUiKit` MFDs
///    (`CenterSysDisplay`, `LeftSysDisplay`, `RightSysDisplay`) with `AircraftBootSequence` &amp; `EmiGlitchOverlay`,
///    live `Cockpit_Clock`, backlit `Cockpit_Emit_Gauges`, 3 live green `Cockpit_GearLock_F/L/R` LEDs, `Stick`, and `Throttle`.
/// </summary>
internal static class Hx42Cockpit
{
    private const float StickPivotDrop = 0.042f;
    private const float ThrottleTravel = 0.11f;

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = ResolvePart(nodes, "BS_HX42_Fuselage_Cockpit", aircraft);
        if (cockpit == null || cockpitPart == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("HX-42 Lingfeng requires native cockpit, damage part, and pilot.");

        aircraft.cockpit = cockpitPart;
        SeatPilot(aircraft, cockpitPart, nodes);

        if (nodes.TryGetValue("CamPoint", out Transform camPoint) && camPoint != null)
        {
            camPoint.rotation = aircraft.transform.rotation;
            aircraft.cockpitViewPoint = camPoint;
        }

        Renderer oldScreen = cockpit.tacScreenRender;
        Renderer screen = nodes.TryGetValue("Tacscreen", out Transform tacNode) && tacNode != null
            ? tacNode.GetComponent<Renderer>()
            : null;
        if (oldScreen == null || screen == null || oldScreen.sharedMaterial == null)
            throw new InvalidOperationException("HX-42 Lingfeng Tacscreen is missing native material binding.");

        int cockpitLayer = oldScreen.gameObject.layer;
        screen.sharedMaterial = oldScreen.sharedMaterial;
        cockpit.tacScreenRender = screen;
        cockpit.aircraft = aircraft;

        Hx42StatusDisplay.RefitStores(aircraft, cockpit);
        Hx42StatusDisplay.RefitMapAndStatus(aircraft, parameters);

        BindControls(aircraft, cockpit, nodes);
        if (nodes.TryGetValue("MissileWarning_Lamp", out Transform warnTf) && warnTf != null)
            BindWarning(aircraft, warnTf.GetComponent<Renderer>(), cockpitLayer);

        BindCanopy(aircraft, cockpitPart, nodes);
        BindLighting(aircraft, cockpit, cockpitPart, nodes, cockpitLayer, out Hx42CockpitNightLights nightCtrl);

        int extLayer = cockpitPart.gameObject.layer;
        GameObject openCanopyProxyRoot = BuildOpenCanopyExteriorProxy(cockpitPart, nodes, extLayer);
        Hx42CoffinController coffinCtrl = Hx42CoffinController.Install(aircraft, cockpitPart, nodes, cockpitLayer, openCanopyProxyRoot);
        Hx42AvionicsDisplay.Install(aircraft, cockpitPart, nodes, screen, nightCtrl, coffinCtrl, cockpitLayer);
        // before the visibility pass: it hides the link's hairlines and cuff templates, which the pass then leaves alone
        Hx42NeuralLink.Install(aircraft, cockpitPart, nodes, coffinCtrl, cockpitLayer);

        ConfigureWindowlessCoffinVisibility(aircraft, cockpitPart, nodes, cockpitLayer, openCanopyProxyRoot, coffinCtrl);
    }

    private static void SeatPilot(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        if (!nodes.TryGetValue("pilot", out Transform anchor) || anchor == null)
            throw new InvalidOperationException("HX-42 Lingfeng missing pilot anchor.");

        Pilot lead = aircraft.pilots[0];
        for (int i = 1; i < aircraft.pilots.Length; i++)
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { lead };

        if (lead != null)
        {
            lead.transform.SetParent(anchor, false);
            lead.transform.localScale = Vector3.one * 0.94f;
            lead.transform.SetPositionAndRotation(
                anchor.position - aircraft.transform.up * 0.03f,
                aircraft.transform.rotation);
            lead.aircraft = aircraft;
            lead.unitPart = cockpitPart;
            if (lead.pilotCollider != null) lead.pilotCollider.enabled = true;
            Hx42Couch.Install(lead, nodes.TryGetValue("CamPoint", out Transform eye) ? eye : null,
                nodes.TryGetValue("Stick", out Transform stick) ? stick : null, nodes.TryGetValue("Throttle", out Transform throttle) ? throttle : null);
            // Hidden under the shut hatch; Hx42CoffinController shows the body lying in its couch while the hatch stands open.
            foreach (Renderer r in lead.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null)
                {
                    r.enabled = false;
                    r.forceRenderingOff = true;
                }
            }
        }
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        Transform stickNode = nodes.TryGetValue("Stick", out Transform st) ? st : null, stickMotion = null;
        if (stickNode != null)
        {
            stickMotion = MotionPivot(stickNode, aircraft, "Hx42StickMotion", -aircraft.transform.up * StickPivotDrop);
            cockpit.joysticks = new[] { new Cockpit.Joystick { transform = stickMotion, range = 11f } };
        }

        Transform throttleNode = nodes.TryGetValue("Throttle", out Transform th) ? th : null, throttleMotion = null;
        if (throttleNode != null)
        {
            throttleMotion = MotionPivot(throttleNode, aircraft, "Hx42ThrottleMotion", Vector3.zero);
            if (throttleMotion.parent != null)
                throttleMotion.parent.position -= aircraft.transform.forward * (ThrottleTravel * 0.5f);
            cockpit.throttles = new[] { new Cockpit.Throttle { transform = throttleMotion, rotation = false, motion = true, range = ThrottleTravel } };
        }

        if (nodes.TryGetValue("CamPoint", out Transform eye) && eye != null)
        {
            if (!eye.TryGetComponent(out CockpitSeatControls seat) || seat == null)
                seat = eye.gameObject.AddComponent<CockpitSeatControls>();
            // The grips' own nodes keep the FBX's axis turn, so the hands bind to the aircraft-square motion pivots: palm targets
            // in the aircraft's axes from each handle's origin (tools/coffin_cockpit.py), the stick's pivot sitting StickPivotDrop under it.
            seat.occupant = aircraft.pilots[0];
            seat.stick = stickMotion;
            seat.throttle = throttleMotion;
            seat.stickOnRight = true;
            // the marks Hx42Couch poses the stock body to: the close-up body must hold the same pose
            seat.stickPalm = Hx42Couch.StickPalm + Vector3.up * StickPivotDrop;
            seat.throttlePalm = Hx42Couch.ThrottlePalm;
            seat.stickElbow = Hx42Couch.Elbow;
            seat.kneeRest = Hx42Couch.KneeRest;
            seat.ankleRest = Hx42Couch.AnkleRest;
            seat.bodySetback = 0f;
            seat.shadedSuit = true;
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
        var terrainSink = new GameObject("HX42_TerrainWarnSink") { layer = cockpitLayer };
        terrainSink.transform.SetParent(lamp.transform, false);
        MeshRenderer sinkRen = terrainSink.AddComponent<MeshRenderer>();
        sinkRen.shadowCastingMode = ShadowCastingMode.Off;
        sinkRen.receiveShadows = false;
        sinkRen.enabled = false;
        warning.terrainWarningRenderer = sinkRen;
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
                if (aircraft.canopies[i] != null) { canopy = aircraft.canopies[i]; break; }
        }
        if (canopy == null && donors.Length > 0) canopy = donors[0];
        if (canopy == null || !(cockpitPart is AeroPart aeroPart))
            throw new InvalidOperationException("HX-42 Lingfeng requires native canopy ejection system.");

        for (int i = 0; i < donors.Length; i++)
            if (donors[i] != null && donors[i] != canopy) Object.DestroyImmediate(donors[i]);

        if (!nodes.TryGetValue("Canopy", out Transform hatchShell) || hatchShell == null)
            throw new InvalidOperationException("HX-42 Lingfeng missing Canopy node.");

        if (nodes.TryGetValue("Canopy_Int", out Transform domeInt) && domeInt != null)
            domeInt.SetParent(cockpitPart.transform, true);

        hatchShell.gameObject.layer = canopy.gameObject.layer;
        canopy.transform.SetParent(hatchShell, false);
        canopy.transform.localPosition = Vector3.zero;
        canopy.transform.rotation = aircraft.transform.rotation;
        foreach (Renderer hidden in canopy.GetComponentsInChildren<Renderer>(true))
            if (hidden != null) hidden.enabled = false;

        canopy.ejectionTransform = hatchShell;
        canopy.ejectionForce = hatchShell.InverseTransformDirection(aircraft.transform.TransformDirection(canopy.ejectionForce));
        canopy.attachedPart = aeroPart;

        var shellList = new List<Renderer>(5);
        AddRenderer(nodes, "Canopy", shellList);
        AddRenderer(nodes, "Canopy_L", shellList);
        AddRenderer(nodes, "Canopy_R", shellList);
        AddRenderer(nodes, "Canopy_Brow", shellList);
        Bounds bounds = Hx42AirframeMath.ComputeLocalBounds(hatchShell, shellList.ToArray());
        BoxCollider box = hatchShell.GetComponent<BoxCollider>();
        if (box == null) box = hatchShell.gameObject.AddComponent<BoxCollider>();
        box.center = bounds.center;
        box.size = bounds.size;
        box.enabled = false;
        canopy.ejectionCollider = box;
        canopy.canopyHinges = Array.Empty<Canopy.CanopyHinge>();
        canopy.glassRenderers = Array.Empty<Renderer>();
        aircraft.canopies = new[] { canopy };
    }

    private static void BindLighting(
        Aircraft aircraft,
        Cockpit cockpit,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        int cockpitLayer,
        out Hx42CockpitNightLights nightCtrl)
    {
        foreach (BuildingLights bl in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            if (bl == null) continue;
            bl.renderers = Array.Empty<Renderer>();
            if (bl.lights == null) continue;
            for (int i = 0; i < bl.lights.Length; i++)
                if (bl.lights[i] != null) bl.lights[i].enabled = false;
            bl.lights = Array.Empty<Light>();
        }

        var lightList = new List<Light>(2);
        if (nodes.TryGetValue("CamPoint", out Transform eye) && eye != null)
        {
            // 1) Overhead pilot-brow dome fill (clean neutral key lighting for forged carbon, CNC ribs, consoles & HOTAS).
            var go = new GameObject("Hx42CockpitFlood_0") { layer = cockpitLayer };
            go.transform.SetParent(cockpitPart.transform, false);
            go.transform.position = eye.position + aircraft.transform.TransformDirection(new Vector3(0.0f, 0.24f, -0.06f));
            Light l = go.AddComponent<Light>();
            l.enabled = false;
            l.type = LightType.Point;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << cockpitLayer;
            l.range = 2.45f;
            lightList.Add(l);

            // 2) Subtle lower holo-pedestal & footwell cyan bounce rim light illuminating spinal seat cradle, cryo-braids & pedals.
            var rimGo = new GameObject("Hx42CockpitHoloBounce_1") { layer = cockpitLayer };
            rimGo.transform.SetParent(cockpitPart.transform, false);
            rimGo.transform.position = eye.position + aircraft.transform.TransformDirection(new Vector3(0.0f, -0.34f, 0.48f));
            Light rim = rimGo.AddComponent<Light>();
            rim.enabled = false;
            rim.type = LightType.Point;
            rim.shadows = LightShadows.None;
            rim.cullingMask = 1 << cockpitLayer;
            rim.range = 1.65f;
            lightList.Add(rim);
        }

        nightCtrl = cockpit.gameObject.AddComponent<Hx42CockpitNightLights>();
        nightCtrl.Bind(aircraft, cockpitPart, cockpit.tacScreenRender, lightList.ToArray(), nodes);
    }

    private static GameObject BuildOpenCanopyExteriorProxy(
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        int exteriorLayer)
    {
        if (cockpitPart == null || nodes == null) return null;

        var proxyRoot = new GameObject("Hx42OpenCanopyExteriorProxy") { layer = exteriorLayer };
        proxyRoot.transform.SetParent(cockpitPart.transform, false);
        proxyRoot.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        proxyRoot.transform.localScale = Vector3.one;

        Vector3 rootLossy = proxyRoot.transform.lossyScale;
        var cloned = new HashSet<Renderer>();
        // the capsule's lid swings on its own hinge under the petals: its copy hangs on a copy of the hinge that follows it
        Transform hinge = nodes.TryGetValue(LidHinge, out Transform h) ? h : null, hingeCopy = null;
        if (hinge != null)
        {
            hingeCopy = new GameObject(LidHinge + "_Proxy") { layer = exteriorLayer }.transform;
            hingeCopy.SetParent(proxyRoot.transform, false);
            hingeCopy.SetPositionAndRotation(hinge.position, hinge.rotation);
        }
        string[] proxyKeys =
        {
            "EjectionSeat",
            "Cockpit_Interior",
            "Canopy_Frame_Int",
            "Coffin_Lid_L",
            "Coffin_Lid_R",
            "Stick",
            "Throttle",
            "HoloProjector",
        };

        for (int k = 0; k < proxyKeys.Length; k++)
        {
            if (!nodes.TryGetValue(proxyKeys[k], out Transform srcRoot) || srcRoot == null) continue;
            MeshRenderer[] renderers = srcRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer srcMr = renderers[i];
                if (srcMr == null || !cloned.Add(srcMr)) continue;
                if (srcMr.name.EndsWith("_LOD", StringComparison.Ordinal) ||
                    srcMr.name == "MissileWarning_Lamp")
                    continue;

                MeshFilter srcMf = srcMr.GetComponent<MeshFilter>();
                if (srcMf == null || srcMf.sharedMesh == null) continue;

                var cloneGo = new GameObject(srcMr.name + "_Proxy") { layer = exteriorLayer };
                cloneGo.transform.SetParent(hingeCopy != null && srcMr.transform.IsChildOf(hinge) ? hingeCopy : proxyRoot.transform, false);
                cloneGo.transform.SetPositionAndRotation(srcMr.transform.position, srcMr.transform.rotation);
                Vector3 srcLossy = srcMr.transform.lossyScale;
                cloneGo.transform.localScale = new Vector3(
                    Mathf.Abs(rootLossy.x) > 1e-5f ? srcLossy.x / rootLossy.x : 1f,
                    Mathf.Abs(rootLossy.y) > 1e-5f ? srcLossy.y / rootLossy.y : 1f,
                    Mathf.Abs(rootLossy.z) > 1e-5f ? srcLossy.z / rootLossy.z : 1f);

                MeshFilter dstMf = cloneGo.AddComponent<MeshFilter>();
                dstMf.sharedMesh = srcMf.sharedMesh;
                MeshRenderer dstMr = cloneGo.AddComponent<MeshRenderer>();
                dstMr.sharedMaterials = Unlinked(srcMr.sharedMaterials);
                dstMr.shadowCastingMode = ShadowCastingMode.Off;
                dstMr.receiveShadows = true;
                dstMr.enabled = true;
            }
        }

        proxyRoot.SetActive(false);
        return proxyRoot;
    }

    internal const string LidHinge = "Coffin_LidHinge";
    private static readonly int LinkedId = Shader.PropertyToID("_Linked");
    // One unlinked copy per bundle material, shared by every HX-42: the link's globals belong to whoever sits in a cockpit,
    // and a parked aircraft seen from outside must keep its armour whatever that pilot's link is doing.
    private static readonly Dictionary<Material, Material> UnlinkedCopies = new Dictionary<Material, Material>();

    private static Material[] Unlinked(Material[] mats)
    {
        var outMats = (Material[])mats.Clone();
        for (int i = 0; i < outMats.Length; i++)
        {
            Material m = outMats[i];
            if (m == null || !m.HasProperty(LinkedId)) continue;
            if (!UnlinkedCopies.TryGetValue(m, out Material copy) || copy == null)
            {
                copy = new Material(m) { name = m.name + "_Unlinked" };
                copy.SetFloat(LinkedId, 0f);
                UnlinkedCopies[m] = copy;
            }
            outMats[i] = copy;
        }
        return outMats;
    }

    private static void ConfigureWindowlessCoffinVisibility(
        Aircraft aircraft,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        int cockpitLayer,
        GameObject openCanopyProxyRoot,
        Hx42CoffinController coffinCtrl)
    {
        var insideList = new List<Renderer>(32);
        var insideSet = new HashSet<Renderer>();
        Transform proxyTf = openCanopyProxyRoot != null ? openCanopyProxyRoot.transform : null;

        bool IsPilotChild(Transform tf)
        {
            if (tf == null || aircraft.pilots == null) return false;
            for (int p = 0; p < aircraft.pilots.Length; p++)
            {
                if (aircraft.pilots[p] != null && tf.IsChildOf(aircraft.pilots[p].transform))
                    return true;
            }
            return false;
        }

        void AddInside(Renderer r)
        {
            if (r == null) return;
            if (r.name.EndsWith("_LOD", StringComparison.Ordinal) ||
                r.name == "MissileWarning_Lamp")
                return;
            if (proxyTf != null && r.transform.IsChildOf(proxyTf)) return;
            if (IsPilotChild(r.transform)) return;
            if (insideSet.Add(r)) insideList.Add(r);
        }

        void AddInsideHierarchy(string key)
        {
            if (!nodes.TryGetValue(key, out Transform tf) || tf == null) return;
            foreach (Renderer r in tf.GetComponentsInChildren<Renderer>(true))
                AddInside(r);
        }

        AddInsideHierarchy("Canopy_Int");
        AddInsideHierarchy("Canopy_Frame_Int");
        AddInsideHierarchy("Cockpit_Interior");
        AddInsideHierarchy("Cockpit_AmbientRibs");
        AddInsideHierarchy("Link_Seams");
        foreach (string side in new[] { "L", "R" })
        {
            AddInsideHierarchy("Coffin_Lid_" + side);
            AddInsideHierarchy("Coffin_LidStrips_" + side);
        }
        AddInsideHierarchy("HoloProjector");
        AddInsideHierarchy("EjectionSeat");
        AddInsideHierarchy("Tacscreen");
        AddInsideHierarchy("CenterSysDisplay");
        AddInsideHierarchy("LeftSysDisplay");
        AddInsideHierarchy("RightSysDisplay");
        AddInsideHierarchy("Cockpit_Clock");
        AddInsideHierarchy("Cockpit_GearLock_F");
        AddInsideHierarchy("Cockpit_GearLock_L");
        AddInsideHierarchy("Cockpit_GearLock_R");
        AddInsideHierarchy("Stick");
        AddInsideHierarchy("Throttle");

        int extLayer = cockpitPart.gameObject.layer;
        for (int i = 0; i < insideList.Count; i++)
        {
            insideList[i].gameObject.layer = cockpitLayer;
            insideList[i].shadowCastingMode = ShadowCastingMode.Off;
            insideList[i].receiveShadows = false;
            insideList[i].enabled = false;
        }

        var exteriorList = new List<Renderer>(64);
        var exteriorSet = new HashSet<Renderer>();
        var retractableGearList = new List<Renderer>(16);

        void TryAddExterior(Renderer r, bool isGearStrutOrWheel)
        {
            if (r == null || !r.enabled || r.forceRenderingOff) return;
            if (insideSet.Contains(r) || r.gameObject.layer == cockpitLayer || r.name == "MissileWarning_Lamp")
                return;
            if (proxyTf != null && r.transform.IsChildOf(proxyTf)) return;
            if (IsPilotChild(r.transform)) return;
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) return;
            if (r.name.EndsWith("_LOD", StringComparison.Ordinal) ||
                r.name.EndsWith(AirframeInternals.Structure, StringComparison.Ordinal) ||      // AirframeSkin.Wire lists it with its skin
                r.name.StartsWith("BS_HX42_ExtPylon_", StringComparison.Ordinal) ||
                r.name.StartsWith("BS_HX42_Afterburner_", StringComparison.Ordinal) ||
                r.name.StartsWith("Hx42Strobe_", StringComparison.Ordinal))
                return;
            if (IsUnderKeptPeripheralWingOrTail(r.transform, aircraft.transform))
                return;

            if (exteriorSet.Add(r))
            {
                exteriorList.Add(r);
                if (isGearStrutOrWheel) retractableGearList.Add(r);
            }
        }

        foreach (KeyValuePair<string, Transform> kv in nodes)
        {
            string key = kv.Key;
            Transform tf = kv.Value;
            if (tf == null || !ShouldHideInCockpit1P(key)) continue;
            bool gearLegArt = key.StartsWith("Gear_", StringComparison.Ordinal) ||
                              key.StartsWith("Wheel_", StringComparison.Ordinal) ||
                              key.StartsWith("GearArm_", StringComparison.Ordinal);
            Renderer[] subtree = tf.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < subtree.Length; i++)
                TryAddExterior(subtree[i], gearLegArt);
        }

        // Also include near-field fuselage fracture stumps so 360° × 270° floor look-down stays 100% pure.
        Renderer[] allRenderers = aircraft.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < allRenderers.Length; i++)
        {
            Renderer r = allRenderers[i];
            if (r == null) continue;
            if (r.name.StartsWith("Break_", StringComparison.Ordinal) && ShouldHideFractureIn1P(r.name))
                TryAddExterior(r, isGearStrutOrWheel: false);
        }

        for (int i = 0; i < exteriorList.Count; i++)
        {
            exteriorList[i].gameObject.layer = extLayer;
            exteriorList[i].enabled = true;
        }

        aircraft.cockpitRenderers = insideList.ToArray();
        aircraft.exteriorRenderers = exteriorList.ToArray();
        aircraft.groundEquipment = Array.Empty<GameObject>();

        if (coffinCtrl != null)
            coffinCtrl.BindGearVisibilityGuard(retractableGearList.ToArray());
    }

    private static bool ShouldHideInCockpit1P(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name == "Canopy" || name == "Canopy_L" || name == "Canopy_R" || name == "Canopy_Brow" ||
            name == "EODAS_Apertures" || name == "Int_RadarDish" || name == "NavLight_Tail")
            return true;

        return name.StartsWith("BS_HX42_Fuselage_Radome", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_Fuselage_Cockpit", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_Fuselage_Mid", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_Fuselage_Aft", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_Strake_L", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_Strake_R", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_Intake_L", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_Intake_R", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_VortexVane_", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_PlasmaAFC_", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_Coilgun", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_ShieldTurret", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_BayDoor_", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_Trapeze_", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_WingSaddle_L", StringComparison.Ordinal) ||
               name.StartsWith("BS_HX42_WingSaddle_R", StringComparison.Ordinal) ||
               name.StartsWith("Gear_", StringComparison.Ordinal) ||
               name.StartsWith("Wheel_", StringComparison.Ordinal) ||
               name.StartsWith("GearArm_", StringComparison.Ordinal) ||
               name.StartsWith("GearDoor_", StringComparison.Ordinal);
    }

    private static bool IsUnderKeptPeripheralWingOrTail(Transform tf, Transform stopRoot)
    {
        Transform cur = tf;
        while (cur != null && cur != stopRoot)
        {
            string n = cur.name;
            if (n.StartsWith("BS_HX42_WingOuter_", StringComparison.Ordinal) ||
                n.StartsWith("BS_HX42_LEFlap_", StringComparison.Ordinal) ||
                n.StartsWith("BS_HX42_Flaperon_", StringComparison.Ordinal) ||
                n.StartsWith("BS_HX42_DragRudder_", StringComparison.Ordinal) ||
                n.StartsWith("BS_HX42_DorsalPod_", StringComparison.Ordinal) ||
                n.StartsWith("BS_HX42_Rudder_", StringComparison.Ordinal) ||
                n.StartsWith("BS_HX42_Taileron_", StringComparison.Ordinal) ||
                n.StartsWith("NavLight_Port", StringComparison.Ordinal) ||
                n.StartsWith("NavLight_Stbd", StringComparison.Ordinal))
            {
                return true;
            }
            cur = cur.parent;
        }
        return false;
    }

    private static bool ShouldHideFractureIn1P(string breakName)
    {
        return !breakName.StartsWith("Break_WingOuter_", StringComparison.Ordinal) &&
               !breakName.StartsWith("Break_Flaperon_", StringComparison.Ordinal) &&
               !breakName.StartsWith("Break_DragRudder_", StringComparison.Ordinal) &&
               !breakName.StartsWith("Break_DorsalPod_", StringComparison.Ordinal) &&
               !breakName.StartsWith("Break_Rudder_", StringComparison.Ordinal) &&
               !breakName.StartsWith("Break_Taileron_", StringComparison.Ordinal);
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

    private static void AddRenderer(Dictionary<string, Transform> nodes, string key, List<Renderer> dest)
    {
        if (!nodes.TryGetValue(key, out Transform tf) || tf == null) return;
        Renderer r = tf.GetComponent<Renderer>();
        if (r != null) dest.Add(r);
    }

    private static UnitPart ResolvePart(Dictionary<string, Transform> nodes, string primary, Aircraft aircraft)
    {
        if (nodes.TryGetValue(primary, out Transform p) && p != null)
        {
            UnitPart part = p.GetComponentInParent<UnitPart>(true);
            if (part != null) return part;
        }
        return aircraft.GetComponent<UnitPart>();
    }
}

/// <summary>
/// The couch (nomodkit aircraft/hx42/art/COFFIN.md): poses the stock pilot's body as the couch holds it, the back laid 62°
/// from upright, the head brought forward to look ahead, the legs out into the nose tunnel and the hands on the side grips,
/// and puts its eye on the cockpit's. Only the model under the Pilot turns: the game reads the pilot's g along
/// Pilot.transform.up, and the couch must not change the g the pilot feels. Runs after the animator and before Core's
/// close-up body copies the pose; BindControls fits that body to the same marks.
/// </summary>
[DefaultExecutionOrder(-10)]
internal sealed class Hx42Couch : MonoBehaviour
{
    internal const float ReclineDegrees = 48f;   // the stock pose leans 14° back already: the back ends 62° from upright
    // eye frame (x right, y up, z forward), the left side mirrored; the palms from each handle's origin (tools/coffin_cockpit.py)
    internal static readonly Vector3 KneeRest = new Vector3(.130f, -.428f, .860f), AnkleRest = new Vector3(.120f, -.565f, 1.245f),
        StickPalm = new Vector3(0f, .118f, .012f), ThrottlePalm = new Vector3(0f, .100f, 0f), Elbow = new Vector3(.50f, -.80f, -.25f);
    // neck (base to skull) and head (skull to crown) brought forward off the laid back, so that the eyes look ahead
    private static readonly Vector3 NeckAxis = new Vector3(0f, .799f, -.602f), HeadAxis = new Vector3(0f, .978f, -.208f);
    // the stock hand bone is the wrist: a hand's breadth behind the palm and a little above it
    private static readonly Vector3 WristFromPalm = new Vector3(0f, .008f, -.106f);
    // the toes rest 50° above the line of sight, the ankle relaxed: low boots under a low leg tunnel
    private static readonly Vector3 ToeAxis = new Vector3(0f, .766f, .643f);
    private static readonly string[] BoneNames = { "helmetCamPoint", "neck", "head", "head_end", "thigh_L", "shin_L", "foot_L",
        "thigh_R", "shin_R", "foot_R", "upperarm_L", "forearm_L", "hand_L", "upperarm_R", "forearm_R", "hand_R" };

    [SerializeField] private Transform model, eye, stick, throttle;
    [SerializeField] private Renderer body;
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform[] bone;   // BoneNames
    private Vector3 laidPosition;
    private Quaternion laidRotation;
    private bool laid;

    internal static void Install(Pilot pilot, Transform eye, Transform stick, Transform throttle)
    {
        if (pilot == null || eye == null) return;
        Transform top = null;
        SkinnedMeshRenderer body = null;
        foreach (SkinnedMeshRenderer skin in pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (skin == null || skin.bones == null || skin.bones.Length != 16 || skin.bones[0] == null) continue;
            Transform t = skin.rootBone != null ? skin.rootBone : skin.bones[0];
            while (t.parent != null && t.parent != pilot.transform) t = t.parent;
            if (t.parent == pilot.transform) { top = t; body = skin; }
            break;
        }
        if (top == null)
        {
            Plugin.Logger?.LogWarning("[HX-42] no body model under the pilot: the couch stays upright");
            return;
        }
        Hx42Couch couch = pilot.gameObject.AddComponent<Hx42Couch>();
        couch.model = top;
        couch.body = body;
        couch.eye = eye;
        couch.stick = stick;
        couch.throttle = throttle;
        couch.aircraft = pilot.aircraft;
        couch.bone = new Transform[BoneNames.Length];
        foreach (Transform t in top.GetComponentsInChildren<Transform>(true))
        {
            int i = Array.IndexOf(BoneNames, t.name);
            if (i >= 0 && couch.bone[i] == null) couch.bone[i] = t;
        }
    }

    private void LateUpdate()
    {
        if (model == null || eye == null) return;
        // an animated model is laid again each frame; a still one stays where it was put
        bool reset = !laid || model.localPosition != laidPosition || model.localRotation != laidRotation;
        // the stock body is only seen through the open hatch, or copied into the pilot's own close-up body
        if (!reset && (body == null || !body.enabled) && !(GameManager.GetLocalAircraft(out Aircraft local) && local == aircraft)) return;
        if (reset) model.rotation = Quaternion.AngleAxis(-ReclineDegrees, eye.right) * model.rotation;
        Pose();
        if (!reset) return;
        if (bone[0] != null) model.position += eye.position - bone[0].position;
        laidPosition = model.localPosition;
        laidRotation = model.localRotation;
        laid = true;
    }

    // every target is absolute, so posing a pose the animator left alone changes nothing
    private void Pose()
    {
        Quaternion e = eye.rotation;
        Aim(bone[1], bone[2], e * NeckAxis);
        Aim(bone[2], bone[3], e * HeadAxis);
        for (int s = 0; s < 2; s++)
        {
            float side = s == 0 ? -1f : 1f;
            Vector3 knee = KneeRest, ankle = AnkleRest, elbow = Elbow;
            knee.x *= side; ankle.x *= side; elbow.x *= side;
            Aim(bone[4 + 3 * s], bone[5 + 3 * s], eye.position + e * knee - bone[4 + 3 * s].position);
            Aim(bone[5 + 3 * s], bone[6 + 3 * s], eye.position + e * ankle - bone[5 + 3 * s].position);
            Transform foot = bone[6 + 3 * s];   // the stock foot's +y runs to the toes
            if (foot != null) foot.rotation = Quaternion.FromToRotation(foot.up, e * ToeAxis) * foot.rotation;
            Transform grip = s == 0 ? throttle : stick;   // stick in the right hand
            if (grip != null) Reach(bone[10 + 3 * s], bone[11 + 3 * s], bone[12 + 3 * s], grip.position + e * ((s == 0 ? ThrottlePalm : StickPalm) + WristFromPalm), e * elbow);
        }
    }

    // turns `a` so that its child `b` lies along `dir`
    private static void Aim(Transform a, Transform b, Vector3 dir)
    {
        if (a != null && b != null) a.rotation = Quaternion.FromToRotation(b.position - a.position, dir) * a.rotation;
    }

    // two-bone reach: the hand onto the target, the elbow bent toward the pole
    private static void Reach(Transform upper, Transform lower, Transform hand, Vector3 target, Vector3 pole)
    {
        if (upper == null || lower == null || hand == null) return;
        Vector3 root = upper.position;
        Vector3 elbow = Hx42CouchMath.Elbow(root, target, Vector3.Distance(root, lower.position), Vector3.Distance(lower.position, hand.position), pole, out Vector3 wrist);
        Aim(upper, lower, elbow - root);
        Aim(lower, hand, wrist - lower.position);
    }
}

/// <summary>
/// Cockpit-layer dual flood lights (neutral aerospace day / crisp cyan-teal night) plus 3 live green
/// `Cockpit_GearLock_F/L/R` LEDs with power-on boot cascade override.
/// </summary>
internal sealed class Hx42CockpitNightLights : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Light[] floodLights;
    [SerializeField] private Renderer visiblePanel;
    [SerializeField] private LandingGear[] legs;
    [SerializeField] private Renderer[] gearLamps;

    private bool currentOn;
    private bool standbyMode;
    private bool nightMode;
    private bool bootLedOverride;
    private int bootLedLit;
    private float bootLedWave;

    internal static float Daylight()
    {
        LevelInfo level = LevelInfo.i;
        if (level == null || level.sun == null) return 1f;
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.06f, 0.22f, -level.sun.transform.forward.y));
    }

    internal void SetBootLedOverride(bool active, int litCount, float wavePhase)
    {
        bootLedOverride = active;
        bootLedLit = litCount;
        bootLedWave = wavePhase;
    }

    internal void Bind(Aircraft ac, UnitPart part, Renderer panel, Light[] lights, Dictionary<string, Transform> nodes)
    {
        aircraft = ac;
        cockpitPart = part;
        visiblePanel = panel;
        floodLights = lights;
        legs = new LandingGear[3];
        gearLamps = new Renderer[3];

        LandingGear[] allGears = ac != null ? ac.GetComponentsInChildren<LandingGear>(true) : Array.Empty<LandingGear>();
        for (int i = 0; i < allGears.Length; i++)
        {
            LandingGear lg = allGears[i];
            if (lg == null) continue;
            if (lg.steering || lg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0) legs[0] = lg;
            else if (lg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0) legs[1] = lg;
            else if (lg.name.IndexOf("_R", StringComparison.OrdinalIgnoreCase) >= 0) legs[2] = lg;
        }

        BindLamp(0, "Cockpit_GearLock_F");
        BindLamp(1, "Cockpit_GearLock_L");
        BindLamp(2, "Cockpit_GearLock_R");
        Apply(false);

        void BindLamp(int index, string lampKey)
        {
            if (nodes == null || !nodes.TryGetValue(lampKey, out Transform lamp) || lamp == null) return;
            gearLamps[index] = lamp.GetComponent<Renderer>();
            if (gearLamps[index] != null) gearLamps[index].forceRenderingOff = true;
        }
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        bool insideVisible = visiblePanel != null && visiblePanel.enabled && visiblePanel.gameObject.activeInHierarchy;
        bool intact = !aircraft.disabled && (cockpitPart == null || !cockpitPart.IsDetached());
        bool powered = intact && aircraft.Ignition;
        bool standby = insideVisible && intact && !powered;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        bool night = level != null && WeatherViewSample.IsNightHour(Mathf.Repeat(level.timeOfDay, 24f));

        bool wantOn = insideVisible && intact;
        if (wantOn != currentOn || (wantOn && (night != nightMode || standby != standbyMode)))
            Apply(wantOn, night, standby);

        if (!insideVisible || gearLamps == null) return;

        if (bootLedOverride)
        {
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

        bool down = powered && aircraft.gearState == LandingGear.GearState.LockedExtended;
        for (int i = 0; i < gearLamps.Length; i++)
        {
            Renderer lamp = gearLamps[i];
            if (lamp == null) continue;
            LandingGear leg = legs != null && i < legs.Length ? legs[i] : null;
            bool lit = down && leg != null && leg.isActiveAndEnabled && leg.foldAmount <= 0.01f;
            if (lamp.forceRenderingOff == lit) lamp.forceRenderingOff = !lit;
        }
    }

    private void Apply(bool on, bool night = false, bool standby = false)
    {
        currentOn = on;
        standbyMode = standby;
        nightMode = night;
        if (floodLights == null || floodLights.Length == 0) return;
        Color tint = night ? new Color(0.56f, 0.88f, 0.98f) : new Color(0.94f, 0.97f, 1.00f);
        float mainIntensity = standby ? (night ? 0.16f : 0.20f) : (night ? 0.34f : 0.48f);
        float rimIntensity = standby ? 0.06f : (night ? 0.16f : 0.12f);
        for (int i = 0; i < floodLights.Length; i++)
        {
            Light l = floodLights[i];
            if (l == null) continue;
            if (i == 0)
            {
                l.color = tint;
                l.intensity = mainIntensity;
            }
            else
            {
                l.color = new Color(0.18f, 0.88f, 1.00f);
                l.intensity = rimIntensity;
            }
            l.enabled = on;
        }
    }
}

/// <summary>
/// Per-aircraft coffin controller: owns the dome's material (jamming, alarm colour, colour of its marks), shows the open-lid
/// exterior proxy in third person, keeps the stock pilot hidden and the gear legs out of the first-person view, and fades the
/// tactical screen with the boot. The link itself (armour dissolving, light, cuffs, hologram) is <see cref="Hx42NeuralLink"/>.
/// </summary>
[DefaultExecutionOrder(200)]
internal sealed class Hx42CoffinController : MonoBehaviour
{
    private const float BootDurationSeconds = 1.10f;
    private const float ShutdownDurationSeconds = 0.45f;

    private static readonly int TintColorId = Shader.PropertyToID("_TintColor");
    private static readonly int AlertColorId = Shader.PropertyToID("_AlertColor");
    private static readonly int JammingId = Shader.PropertyToID("_Jamming");

    private static readonly Color StandbyMarks = new Color(0.30f, 0.46f, 0.52f, 1f);
    private static readonly Color LinkedMarks = new Color(0.62f, 0.95f, 1.05f, 1f);
    private static readonly Color PlasmaMarks = new Color(0.74f, 0.64f, 1.05f, 1f);
    private static readonly Color CombatMarks = new Color(1.05f, 0.50f, 0.46f, 1f);
    private static readonly Color AmberAlertTint = new Color(1.00f, 0.52f, 0.10f, 1.0f);
    private static readonly Color RubyAlertTint = new Color(1.00f, 0.18f, 0.22f, 1.0f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer canopyIntRenderer;
    [SerializeField] private Renderer tacscreenRenderer;
    [SerializeField] private Renderer[] panelBackplates;
    [SerializeField] private GameObject openCanopyProxyRoot;
    [SerializeField] private Transform lidHinge, lidHingeCopy;
    [SerializeField] private Renderer[] retractableGearRenderers;
    [SerializeField] private int cockpitLayerIndex;
    [SerializeField] private int exteriorLayerIndex;

    private Hx42Systems systems;
    private Hx42Propulsion propulsion;
    private LandingGear[] landingGears;
    private Renderer[] cachedPilotRenderers;
    private int pilotRecacheFrames;
    private bool pilotRestoredOnEject;
    private Material ownedDomeMaterial;
    private MaterialPropertyBlock tacBlock;
    private Color marks = LinkedMarks;
    private bool openPeekActive;
    private float bootProgress;
    private float manualJamOverride = -1f;
    private float appliedJam = -1f;
    private bool lastPowered;
    private bool wasInside;
    private bool tacBlockActive;

    public float JammingIntensity
    {
        get
        {
            if (manualJamOverride >= 0f) return manualJamOverride;
            return systems != null ? systems.Jam01 : 0f;
        }
    }

    public bool OpenCanopyProxyActive => openCanopyProxyRoot != null && openCanopyProxyRoot.activeSelf;
    public GameObject OpenCanopyProxyRoot => openCanopyProxyRoot;
    internal int CockpitLayer => cockpitLayerIndex;
    internal int ExteriorLayer => exteriorLayerIndex;

    internal bool IsInsideView => canopyIntRenderer != null && canopyIntRenderer.enabled;

    // Public method matched by SimHooks / Hx42Automation.Command.
    public void SetJammingOverride(float intensity)
    {
        manualJamOverride = intensity < 0f ? -1f : Mathf.Clamp01(intensity);
        if (systems == null) systems = GetComponent<Hx42Systems>();
        if (systems != null) systems.SetJammingOverride(manualJamOverride);
        ApplyDomeShader(JammingIntensity, force: true);
    }

    internal void BindGearVisibilityGuard(Renderer[] gearRenderers)
    {
        retractableGearRenderers = gearRenderers;
    }

    internal static Hx42CoffinController Install(
        Aircraft aircraft,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        int cockpitLayer,
        GameObject proxyRoot)
    {
        if (aircraft == null) return null;
        Hx42CoffinController ctrl = aircraft.gameObject.AddComponent<Hx42CoffinController>();
        ctrl.aircraft = aircraft;
        ctrl.cockpitPart = cockpitPart;
        ctrl.canopyIntRenderer = FindRenderer(nodes, "Canopy_Int");
        ctrl.tacscreenRenderer = FindRenderer(nodes, "Tacscreen");
        var backs = new List<Renderer>(3);
        AddIfNotNull(backs, FindRenderer(nodes, "CenterSysDisplay"));
        AddIfNotNull(backs, FindRenderer(nodes, "LeftSysDisplay"));
        AddIfNotNull(backs, FindRenderer(nodes, "RightSysDisplay"));
        ctrl.panelBackplates = backs.ToArray();
        ctrl.openCanopyProxyRoot = proxyRoot;
        ctrl.lidHinge = nodes != null && nodes.TryGetValue(Hx42Cockpit.LidHinge, out Transform hinge) ? hinge : null;
        ctrl.lidHingeCopy = proxyRoot != null ? proxyRoot.transform.Find(Hx42Cockpit.LidHinge + "_Proxy") : null;
        ctrl.exteriorLayerIndex = cockpitPart != null ? cockpitPart.gameObject.layer : 0;
        ctrl.cockpitLayerIndex = cockpitLayer;
        return ctrl;
    }

    private static void AddIfNotNull(List<Renderer> list, Renderer r)
    {
        if (r != null) list.Add(r);
    }

    private static Renderer FindRenderer(Dictionary<string, Transform> nodes, string key) =>
        nodes != null && nodes.TryGetValue(key, out Transform t) && t != null ? t.GetComponent<Renderer>() : null;

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        landingGears = aircraft != null ? aircraft.GetComponentsInChildren<LandingGear>(true) : Array.Empty<LandingGear>();
        tacBlock = new MaterialPropertyBlock();

        if (canopyIntRenderer != null && canopyIntRenderer.sharedMaterial != null)
        {
            ownedDomeMaterial = new Material(canopyIntRenderer.sharedMaterial)
            {
                name = "HX42_CoffinDome_Live",
            };
            canopyIntRenderer.sharedMaterial = ownedDomeMaterial;
        }

        bool initialPowered = aircraft != null && aircraft.Ignition && !aircraft.disabled;
        lastPowered = initialPowered;
        bootProgress = initialPowered ? 1f : 0f;
        ApplyDomeShader(0f, force: true);
        ApplyDisplayFade(bootProgress);
    }

    private void Start()
    {
        systems = GetComponent<Hx42Systems>();
        CachePilotRenderers();
        SyncPilotBodyConcealment(refreshCache: false);
        bool powered = aircraft != null && aircraft.Ignition && !aircraft.disabled && (cockpitPart == null || !cockpitPart.IsDetached());
        lastPowered = powered;
        bootProgress = powered ? 1f : 0f;
        ApplyDomeShader(JammingIntensity, force: true);
        ApplyDisplayFade(bootProgress);
        // The screens are dark glass; the live pages are drawn over them. Blocks are lost when a template is cloned, so here.
        var dark = new MaterialPropertyBlock();
        dark.SetColor(ShaderIds.EmissionColor, Color.black);
        for (int i = 0; i < panelBackplates.Length; i++)
            if (panelBackplates[i] != null) panelBackplates[i].SetPropertyBlock(dark);
    }

    private void OnDestroy()
    {
        if (ownedDomeMaterial != null)
        {
            Object.Destroy(ownedDomeMaterial);
            ownedDomeMaterial = null;
        }
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        if (systems == null) systems = GetComponent<Hx42Systems>();
        if (propulsion == null) propulsion = GetComponent<Hx42Propulsion>();

        bool inside = IsInsideView;
        bool viewSwitched = inside != wasInside;
        SyncPilotBodyConcealment(viewSwitched);

        if (inside)
        {
            // Keep extending gear legs strictly hidden in 1P even if Hx42GearLeg toggles art during transition.
            if (retractableGearRenderers != null)
            {
                for (int i = 0; i < retractableGearRenderers.Length; i++)
                {
                    Renderer gr = retractableGearRenderers[i];
                    if (gr != null && gr.enabled) gr.enabled = false;
                }
            }
        }
        else if (wasInside)
        {
            if (AreAllGearsStowed() && retractableGearRenderers != null)
            {
                for (int i = 0; i < retractableGearRenderers.Length; i++)
                {
                    Renderer gr = retractableGearRenderers[i];
                    if (gr != null && gr.enabled) gr.enabled = false;
                }
            }
        }
        wasInside = inside;

        bool intact = !aircraft.disabled && (cockpitPart == null || !cockpitPart.IsDetached());
        bool powered = intact && aircraft.Ignition;
        bool powerToggled = powered != lastPowered;
        lastPowered = powered;

        float dt = Time.deltaTime;
        float prevBoot = bootProgress;
        bootProgress = powered
            ? Mathf.MoveTowards(bootProgress, 1f, dt / BootDurationSeconds)
            : Mathf.MoveTowards(bootProgress, 0f, dt / ShutdownDurationSeconds);

        float jam = JammingIntensity;
        bool bootChanged = Mathf.Abs(bootProgress - prevBoot) > 1e-4f || powerToggled;

        // Toggle cloned exterior-layer open-canopy proxy in 3P without EVER touching cockpitRenderers!
        bool wantPeek = !inside && intact && propulsion != null && propulsion.CanopyOpen01 > 0.05f;
        if (wantPeek != openPeekActive || (openCanopyProxyRoot != null && openCanopyProxyRoot.activeSelf != wantPeek))
        {
            openPeekActive = wantPeek;
            if (openCanopyProxyRoot != null && openCanopyProxyRoot.activeSelf != wantPeek)
                openCanopyProxyRoot.SetActive(wantPeek);
        }
        if (wantPeek && lidHinge != null && lidHingeCopy != null)
            lidHingeCopy.SetPositionAndRotation(lidHinge.position, lidHinge.rotation);

        UpdateMarks(powered, jam);
        ApplyDomeShader(jam, force: bootChanged);
        if (bootChanged) ApplyDisplayFade(bootProgress);
    }

    private void CachePilotRenderers()
    {
        if (aircraft == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
        {
            cachedPilotRenderers = Array.Empty<Renderer>();
            return;
        }
        var list = new List<Renderer>(16);
        for (int i = 0; i < aircraft.pilots.Length; i++)
        {
            Pilot p = aircraft.pilots[i];
            if (p == null) continue;
            Renderer[] found = p.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < found.Length; r++)
                if (found[r] != null && !IsFirstPersonBody(found[r].transform, p.transform)) list.Add(found[r]);
        }
        cachedPilotRenderers = list.ToArray();
    }

    // Core's close-up body lives inside the stock pilot it copies and shows itself to the cockpit camera only.
    private static bool IsFirstPersonBody(Transform node, Transform pilot)
    {
        for (; node != null && node != pilot; node = node.parent)
            if (node.name == "Boscali.CockpitPilot") return true;
        return false;
    }

    private void SyncPilotBodyConcealment(bool refreshCache)
    {
        if (aircraft == null || aircraft.pilots == null || aircraft.pilots.Length == 0) return;

        bool anySeated = false;
        bool anyEjected = false;
        for (int i = 0; i < aircraft.pilots.Length; i++)
        {
            Pilot p = aircraft.pilots[i];
            if (p == null) continue;
            if (!p.ejected && AircraftParts.OwnerOf(p) == aircraft) anySeated = true;
            else if (p.ejected) anyEjected = true;
        }

        if (anySeated)
        {
            pilotRestoredOnEject = false;
            if (refreshCache || cachedPilotRenderers == null || pilotRecacheFrames < 3)
            {
                if (pilotRecacheFrames < 3) pilotRecacheFrames++;
                CachePilotRenderers();
            }
            // seen from outside through the open hatch the pilot lies in the couch; inside, Core's close-up body stands in
            bool show = openPeekActive;
            for (int i = 0; i < cachedPilotRenderers.Length; i++)
            {
                Renderer r = cachedPilotRenderers[i];
                if (r == null) continue;
                if (r.forceRenderingOff == show) r.forceRenderingOff = !show;
                if (r.enabled != show) r.enabled = show;
            }
        }
        else if (anyEjected && !pilotRestoredOnEject)
        {
            pilotRestoredOnEject = true;
            CachePilotRenderers();
            for (int i = 0; i < cachedPilotRenderers.Length; i++)
            {
                Renderer r = cachedPilotRenderers[i];
                if (r == null) continue;
                r.forceRenderingOff = false;
                r.enabled = true;
            }
        }
    }

    private bool AreAllGearsStowed()
    {
        if (landingGears == null || landingGears.Length == 0)
            return aircraft.gearState == LandingGear.GearState.LockedRetracted;
        for (int i = 0; i < landingGears.Length; i++)
        {
            LandingGear lg = landingGears[i];
            if (lg != null && lg.foldAmount < 0.98f) return false;
        }
        return true;
    }

    private void UpdateMarks(bool powered, float jam)
    {
        Hx42CockpitMood mood = Hx42Domain.EvaluateCockpitMood(jam, systems != null && systems.ShieldFiring,
            propulsion != null && propulsion.HerbstActive, propulsion != null ? propulsion.PlasmaAfc01 : 0f);
        marks = !powered && bootProgress <= 0.02f ? StandbyMarks
            : mood == Hx42CockpitMood.CombatRuby ? CombatMarks
            : mood == Hx42CockpitMood.PlasmaViolet ? PlasmaMarks : LinkedMarks;
    }

    private void ApplyDomeShader(float jam, bool force)
    {
        if (ownedDomeMaterial == null) return;
        ownedDomeMaterial.SetColor(TintColorId, marks);
        if (!force && Mathf.Abs(jam - appliedJam) < 1e-4f) return;
        appliedJam = jam;
        ownedDomeMaterial.SetColor(AlertColorId, Color.Lerp(AmberAlertTint, RubyAlertTint, Mathf.InverseLerp(0.25f, 0.75f, jam)));
        ownedDomeMaterial.SetFloat(JammingId, jam);
    }

    private void ApplyDisplayFade(float t)
    {
        if (tacscreenRenderer == null) return;
        // Dim standby display level (0.20f) when cold/unpowered -> crisp 1.0f operational level.
        float tacLvl = Mathf.Lerp(0.20f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 0.34f, t)));
        if (tacLvl >= 0.999f)
        {
            if (tacBlockActive)
            {
                tacscreenRenderer.SetPropertyBlock(null);
                tacBlockActive = false;
            }
        }
        else if (tacBlock != null)
        {
            Color c = new Color(tacLvl, tacLvl, tacLvl, 1f);
            tacscreenRenderer.GetPropertyBlock(tacBlock);
            tacBlock.SetColor(ShaderIds.BaseColor, c);
            tacBlock.SetColor(ShaderIds.Color, c);
            tacBlock.SetColor(ShaderIds.EmissionColor, c);
            tacscreenRenderer.SetPropertyBlock(tacBlock);
            tacBlockActive = true;
        }
    }
}

/// <summary>
/// The three glass screens of the HX-42 capsule, built to be read at a glance (at 1280x720 the centre glass is about
/// 340 px wide and a side glass 120 px), so each carries a few large items. The top of every screen stays dark glass:
/// the game's fuel and throttle captions and the low pitch ladder lie over it.
///  - centre: one banner (missile, jamming, post-stall turn, engine out, damage, or clear with the clock), then flares,
///    laser shield and stealth
///  - left: engine mode, both engines, fuel
///  - right: weapons by type with the selected one lit, and gun rounds
/// </summary>
internal sealed class Hx42AvionicsDisplay : MonoBehaviour
{
    private const float CenterCanvasW = 768f;
    private const float CenterCanvasH = 328f;
    private const float CenterWorldW = 0.380f;   // fills the 0.400 m glass to its titanium lip, same aspect
    private const float CenterClear = 74f;       // dark glass above the centre screen's content

    private const float SideCanvasW = 384f;
    private const float SideCanvasH = 344f;
    private const float SideWorldW = 0.146f;
    private const float SideClear = 86f;
    private const float ColdStandbyAlpha = 0.32f;
    private const int MaxRows = 5;               // four missile types and the gun

    private enum Banner { Standby, Clear, Missile, Jammed, PostStall, EngineOut, Damaged }

    private static readonly string[] PercentCache = BuildPercentCache();

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer visibilityProbe;
    [SerializeField] private Hx42CockpitNightLights nightLights;
    [SerializeField] private Hx42CoffinController coffinController;
    [SerializeField] private Transform centerHost;
    [SerializeField] private Transform leftHost;
    [SerializeField] private Transform rightHost;
    [SerializeField] private int cockpitLayer;

    private Hx42Propulsion propulsion;
    private Hx42Systems systems;
    private Hx42WeaponState weaponState;
    private MissileWarning missileWarning;
    private CockpitThemePalette palette;

    // centre
    private Canvas centerCanvas;
    private CanvasGroup centerLiveGroup;
    private AvFrame banner;
    private TextMeshProUGUI bannerWord;
    private TextMeshProUGUI bannerBig;
    private TextMeshProUGUI bannerSmall;
    private TextMeshProUGUI flareVal;
    private TextMeshProUGUI shieldVal;
    private TextMeshProUGUI stealthVal;
    private AlertPulseDriver centerAlert;
    private EmiGlitchOverlay centerGlitch;
    private AircraftBootSequence centerBoot;

    // left
    private Canvas leftCanvas;
    private CanvasGroup leftLiveGroup;
    private TextMeshProUGUI modeText;
    private TextMeshProUGUI fuelVal;
    private readonly AnimatedBarGauge[] engineBars = new AnimatedBarGauge[2];
    private readonly TextMeshProUGUI[] engineVals = new TextMeshProUGUI[2];
    private readonly float[] engineHealth = { 1f, 1f };
    private AlertPulseDriver leftAlert;
    private EmiGlitchOverlay leftGlitch;
    private AircraftBootSequence leftBoot;

    // right
    private Canvas rightCanvas;
    private CanvasGroup rightLiveGroup;
    private readonly RectTransform[] rows = new RectTransform[MaxRows];
    private readonly Image[] rowFills = new Image[MaxRows];
    private readonly TextMeshProUGUI[] rowNames = new TextMeshProUGUI[MaxRows];
    private readonly TextMeshProUGUI[] rowCounts = new TextMeshProUGUI[MaxRows];
    private readonly string[] storeName = new string[MaxRows];
    private readonly int[] storeAmmo = new int[MaxRows];
    private readonly bool[] storeChosen = new bool[MaxRows];
    private readonly int[] shownAmmo = new int[MaxRows];
    private int shownRows = -1;
    private AlertPulseDriver rightAlert;
    private EmiGlitchOverlay rightGlitch;
    private AircraftBootSequence rightBoot;

    private bool uiBuilt;
    private bool lastPowered;
    private bool lastVisible;
    private float nextRefresh;
    private float faultClearTimer;
    private float nextJamGlitchTime;
    private Banner shownBanner = Banner.Standby;
    private bool bannerLit = true;
    private int prevEngL = int.MinValue;
    private int prevEngR = int.MinValue;
    private int prevFuel = -1;
    private int prevFlares = -1;
    private int prevShield = int.MinValue;
    private string prevBig;
    private string prevSmall;
    private string prevStealth;

    private static string[] BuildPercentCache()
    {
        var arr = new string[101];
        for (int i = 0; i <= 100; i++) arr[i] = i + "%";
        return arr;
    }

    internal static void Install(
        Aircraft aircraft,
        UnitPart cockpitPart,
        Dictionary<string, Transform> nodes,
        Renderer tacScreenRenderer,
        Hx42CockpitNightLights nightCtrl,
        Hx42CoffinController coffinCtrl,
        int layer)
    {
        Transform centerPanel = nodes.TryGetValue("CenterSysDisplay", out Transform c) && c != null ? c : null;
        Transform leftPanel = nodes.TryGetValue("LeftSysDisplay", out Transform l) && l != null ? l : null;
        Transform rightPanel = nodes.TryGetValue("RightSysDisplay", out Transform r) && r != null ? r : null;
        if (centerPanel == null && leftPanel == null && rightPanel == null) return;

        Renderer probe = centerPanel != null ? centerPanel.GetComponent<Renderer>()
            : leftPanel != null ? leftPanel.GetComponent<Renderer>()
            : rightPanel.GetComponent<Renderer>();

        Hx42AvionicsDisplay ctrl = aircraft.gameObject.AddComponent<Hx42AvionicsDisplay>();
        ctrl.aircraft = aircraft;
        ctrl.cockpitPart = cockpitPart;
        ctrl.visibilityProbe = probe;
        _ = tacScreenRenderer;
        ctrl.nightLights = nightCtrl;
        ctrl.coffinController = coffinCtrl;
        ctrl.cockpitLayer = layer;

        if (centerPanel != null)
            ctrl.centerHost = CreatePanelHost("HX42CenterSyn", centerPanel, aircraft.transform, layer, 0.0022f);
        if (leftPanel != null)
            ctrl.leftHost = CreatePanelHost("HX42LeftSyn", leftPanel, aircraft.transform, layer, 0.0022f);
        if (rightPanel != null)
            ctrl.rightHost = CreatePanelHost("HX42RightSyn", rightPanel, aircraft.transform, layer, 0.0022f);

        // The model's baked clock face goes: the time is on the centre screen.
        if (nodes.TryGetValue("Cockpit_Clock", out Transform clock) && clock != null
            && clock.TryGetComponent(out MeshFilter cmf) && cmf != null)
            cmf.sharedMesh = null;
    }

    private static Transform CreatePanelHost(string name, Transform panel, Transform aircraftRoot, int layer,
        float normalOffset)
    {
        var host = new GameObject(name) { layer = layer };
        host.transform.SetParent(panel, false);
        MeshFilter mf = panel.GetComponent<MeshFilter>();
        Mesh mesh = mf != null ? mf.sharedMesh : null;
        Vector3[] normals = mesh != null && mesh.isReadable ? mesh.normals : null;
        Vector3 dirToPilot = normals != null && normals.Length > 0 ? panel.TransformDirection(normals[0]) : -panel.forward;
        if (Vector3.Dot(dirToPilot, aircraftRoot.forward) > 0f) dirToPilot = -dirToPilot;
        host.transform.rotation = Quaternion.LookRotation(-dirToPilot, GlassUp(panel, mesh, aircraftRoot.up));
        Vector3 center = mesh != null ? panel.TransformPoint(mesh.bounds.center) : panel.position;
        host.transform.position = center + dirToPilot.normalized * normalOffset;
        return host.transform;
    }

    // The glass's own up, bottom edge (uv.y 0) to top (uv.y 1): a folded wing screen is not square to the aircraft's up.
    private static Vector3 GlassUp(Transform panel, Mesh mesh, Vector3 fallback)
    {
        if (mesh == null || !mesh.isReadable) return fallback;
        Vector3[] v = mesh.vertices;
        Vector2[] uv = mesh.uv;
        if (v.Length == 0 || uv.Length != v.Length) return fallback;
        Vector3 top = Vector3.zero, bottom = Vector3.zero;
        float wt = 0f, wb = 0f;
        for (int i = 0; i < v.Length; i++)
        {
            top += v[i] * uv[i].y;
            bottom += v[i] * (1f - uv[i].y);
            wt += uv[i].y;
            wb += 1f - uv[i].y;
        }
        if (wt < 1e-4f || wb < 1e-4f) return fallback;
        Vector3 up = panel.TransformDirection(top / wt - bottom / wb);
        return up.sqrMagnitude > 1e-10f ? up : fallback;
    }

    private void Start()
    {
        if (aircraft == null) return;
        propulsion = aircraft.GetComponent<Hx42Propulsion>();
        systems = aircraft.GetComponent<Hx42Systems>();
        weaponState = aircraft.GetComponent<Hx42WeaponState>();
        missileWarning = aircraft.GetComponent<MissileWarning>();

        if (cockpitPart != null)
            cockpitPart.onApplyDamage += OnCockpitDamage;

        if (Application.isBatchMode || GameManager.IsHeadless) return;

        palette = CockpitThemePalette.Resolve(CockpitThemePreset.NightjarStealth);
        if (GameManager.IsLocalAircraft(aircraft))
            EnsureUiBuilt();
    }

    private void EnsureUiBuilt()
    {
        if (uiBuilt || aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        if (palette.Primary.a <= 0f)
            palette = CockpitThemePalette.Resolve(CockpitThemePreset.NightjarStealth);
        BuildLiveUi();
        uiBuilt = true;

        bool hotStart = aircraft.Ignition && aircraft.speed > 20f;
        lastPowered = aircraft.Ignition && !aircraft.disabled && (cockpitPart == null || !cockpitPart.IsDetached());
        if (hotStart)
        {
            if (centerBoot != null) centerBoot.SkipToOperational();
            if (leftBoot != null) leftBoot.SkipToOperational();
            if (rightBoot != null) rightBoot.SkipToOperational();
        }
        else if (lastPowered)
        {
            if (centerBoot != null) centerBoot.TriggerBoot();
            if (leftBoot != null) leftBoot.TriggerBoot();
            if (rightBoot != null) rightBoot.TriggerBoot();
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
        if (!uiBuilt || aircraft == null || !GameManager.IsLocalAircraft(aircraft)) return;
        float severity = hit.detached ? 1f : Mathf.Clamp01(0.35f + (100f - hit.hitPoints) * 0.008f);
        TriggerHitFault(severity);
    }

    private void TriggerHitFault(float severity)
    {
        faultClearTimer = Mathf.Lerp(0.40f, 0.85f, severity);
        uint seed = (uint)(Time.frameCount * 73856093);
        if (centerGlitch != null) centerGlitch.TriggerGlitch(severity, faultClearTimer, seed);
        if (leftGlitch != null) leftGlitch.TriggerGlitch(severity, faultClearTimer, seed ^ 0x55AA3311u);
        if (rightGlitch != null) rightGlitch.TriggerGlitch(severity, faultClearTimer, seed ^ 0x99CC7733u);
        // the fault page covers the screens: only a part torn off or a gutted cockpit earns it, any hit tears the picture
        if (!lastPowered || severity < 0.9f) return;
        if (centerBoot != null) centerBoot.TriggerFault(severity);
        if (leftBoot != null) leftBoot.TriggerFault(severity);
        if (rightBoot != null) rightBoot.TriggerFault(severity);
    }

    // ------------------------------------------------------------------ building

    private void BuildLiveUi()
    {
        if (centerHost != null) BuildCenterDisplay();
        if (leftHost != null) BuildLeftDisplay();
        if (rightHost != null) BuildRightDisplay();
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

    /// <summary>Dark glass with a frame; what is on it lives under its own group, which the boot veil fades in.</summary>
    private RectTransform BuildGlass(RectTransform root, float w, float h, out AvFrame ground, out CanvasGroup group)
    {
        ground = AvFrame.Add(root, "Ground", default);
        ground.TacticalCut = 10f;
        ground.Stroke = 2f;
        ground.Paint(palette.Ground, palette.Frame.WithAlpha(0.75f));
        AvLay.Fill(ground.rectTransform);
        RectTransform live = AvLay.Child(root, "Live");
        AvLay.Place(live, 0f, 0f, w, h);
        group = live.gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        return live;
    }

    private TextMeshProUGUI Label(RectTransform parent, string name, AvTextRole role, float x, float y, float w, float h,
        float size, TextAlignmentOptions align, Color color, string text = "")
    {
        TextMeshProUGUI t = AircraftCockpitUiKit.MakeLabel(parent, name, role, text, color, align);
        t.fontSize = size;
        AvText.Fit(t, false);   // never wider than its box
        AvLay.Place(t.rectTransform, x, y, w, h);
        return t;
    }

    /// <summary>Words are condensed capitals, numbers monospaced.</summary>
    private TextMeshProUGUI Words(RectTransform p, string name, float x, float y, float w, float h, float size,
        TextAlignmentOptions align, Color color, string text = "") => Label(p, name, AvTextRole.Head, x, y, w, h, size, align, color, text);

    private TextMeshProUGUI Digits(RectTransform p, string name, float x, float y, float w, float h, float size,
        TextAlignmentOptions align, Color color, string text = "") => Label(p, name, AvTextRole.DataStrong, x, y, w, h, size, align, color, text);

    private AvFrame Box(RectTransform parent, string name, float x, float y, float w, float h)
    {
        AvFrame box = AvFrame.Add(parent, name, default);
        box.TacticalCut = 12f;
        box.Stroke = 2.5f;
        box.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(box.rectTransform, x, y, w, h);
        return box;
    }

    private void BuildCenterDisplay()
    {
        centerCanvas = CreateWorldCanvas("HX42CenterCanvas", centerHost, CenterCanvasW, CenterCanvasH, CenterWorldW, out RectTransform rootRt);
        RectTransform live = BuildGlass(rootRt, CenterCanvasW, CenterCanvasH, out AvFrame ground, out centerLiveGroup);

        banner = Box(live, "Banner", 12f, CenterClear, 744f, 118f);
        bannerWord = Words(banner.rectTransform, "Word", 22f, -6f, 468f, 130f, 92f, TextAlignmentOptions.MidlineLeft, palette.Ink, "STANDBY");
        bannerBig = Digits(banner.rectTransform, "Big", 496f, 0f, 232f, 82f, 58f, TextAlignmentOptions.MidlineRight, palette.Ink);
        bannerSmall = Words(banner.rectTransform, "Small", 496f, 66f, 232f, 50f, 36f, TextAlignmentOptions.MidlineRight, palette.Ink);

        string[] titles = { "FLARES", "LASER SHIELD", "STEALTH" };
        var values = new TextMeshProUGUI[titles.Length];
        for (int i = 0; i < titles.Length; i++)
        {
            AvFrame box = Box(live, "Field" + i, 12f + i * 251f, CenterClear + 124f, 242f, 122f);
            Words(box.rectTransform, "Title", 14f, 0f, 216f, 48f, 34f, TextAlignmentOptions.MidlineLeft, palette.Dim, titles[i]);
            values[i] = Digits(box.rectTransform, "Value", 14f, 30f, 216f, 98f, 70f, TextAlignmentOptions.MidlineLeft, palette.Ink, "-");
        }
        flareVal = values[0];
        shieldVal = values[1];
        stealthVal = values[2];

        PaintBanner();
        centerAlert = new AlertPulseDriver(ground, null, in palette);
        centerGlitch = EmiGlitchOverlay.Create(rootRt, "CenterGlitch", in palette);
        centerBoot = AircraftBootSequence.AttachToCanvas(rootRt, AircraftId.Hx42);
        if (centerBoot != null)
        {
            centerBoot.ReleaseDisplayBlocksOnOperational = false;
            centerBoot.BindVeil(null, centerLiveGroup);
            centerBoot.BindEmissiveRenderers(null, null, null);
        }

        ApplyLayerRecursive(centerCanvas.transform);
    }

    private void BuildLeftDisplay()
    {
        leftCanvas = CreateWorldCanvas("HX42LeftCanvas", leftHost, SideCanvasW, SideCanvasH, SideWorldW, out RectTransform rootRt);
        RectTransform live = BuildGlass(rootRt, SideCanvasW, SideCanvasH, out AvFrame ground, out leftLiveGroup);

        modeText = Words(live, "Mode", 10f, SideClear - 10f, 364f, 80f, 58f, TextAlignmentOptions.Center, palette.Primary, "ENGINES OFF");
        for (int i = 0; i < 2; i++)
        {
            float y = SideClear + 66f + i * 56f;
            Digits(live, "Side" + i, 14f, y - 7f, 40f, 64f, 46f, TextAlignmentOptions.MidlineLeft, palette.Dim, i == 0 ? "L" : "R");
            AnimatedBarGauge bar = AnimatedBarGauge.Create(live, "Engine" + i, in palette, thrustRibbon: true);
            bar.WarningStart01 = 0.86f;   // reheat
            bar.DangerStart01 = 1.01f;
            AvLay.Place(bar.rectTransform, 62f, y + 8f, 196f, 34f);
            engineBars[i] = bar;
            engineVals[i] = Digits(live, "Pct" + i, 262f, y - 9f, 112f, 68f, 48f, TextAlignmentOptions.MidlineRight, palette.Ink, "0%");
        }
        Words(live, "FuelTitle", 14f, SideClear + 182f, 120f, 70f, 50f, TextAlignmentOptions.MidlineLeft, palette.Dim, "FUEL");
        fuelVal = Digits(live, "Fuel", 132f, SideClear + 164f, 242f, 106f, 76f, TextAlignmentOptions.MidlineRight, palette.Ink, "-");

        leftAlert = new AlertPulseDriver(ground, null, in palette);
        leftGlitch = EmiGlitchOverlay.Create(rootRt, "LeftGlitch", in palette);
        leftBoot = AircraftBootSequence.AttachToCanvas(rootRt, AircraftId.Hx42);
        if (leftBoot != null)
        {
            leftBoot.UseDefaultAvUiSound = false;
            leftBoot.ReleaseDisplayBlocksOnOperational = false;
            leftBoot.BindVeil(null, leftLiveGroup);
        }

        ApplyLayerRecursive(leftCanvas.transform);
    }

    private void BuildRightDisplay()
    {
        rightCanvas = CreateWorldCanvas("HX42RightCanvas", rightHost, SideCanvasW, SideCanvasH, SideWorldW, out RectTransform rootRt);
        RectTransform live = BuildGlass(rootRt, SideCanvasW, SideCanvasH, out AvFrame ground, out rightLiveGroup);

        for (int i = 0; i < MaxRows; i++)
        {
            rows[i] = AvLay.Child(live, "Row" + i);
            Image fill = AvLay.Solid(rows[i], "Selected", palette.Primary);
            AvLay.Fill(fill.rectTransform);
            fill.enabled = false;
            rowFills[i] = fill;
            rowNames[i] = Words(rows[i], "Name", 10f, 0f, 244f, 50f, 42f, TextAlignmentOptions.MidlineLeft, palette.Ink);
            rowCounts[i] = Digits(rows[i], "Count", 258f, 0f, 108f, 50f, 46f, TextAlignmentOptions.MidlineRight, palette.Ink);
            rows[i].gameObject.SetActive(false);
        }

        rightAlert = new AlertPulseDriver(ground, null, in palette);
        rightGlitch = EmiGlitchOverlay.Create(rootRt, "RightGlitch", in palette);
        rightBoot = AircraftBootSequence.AttachToCanvas(rootRt, AircraftId.Hx42);
        if (rightBoot != null)
        {
            rightBoot.UseDefaultAvUiSound = false;
            rightBoot.ReleaseDisplayBlocksOnOperational = false;
            rightBoot.BindVeil(null, rightLiveGroup);
        }

        ApplyLayerRecursive(rightCanvas.transform);
    }

    // Three stores (the clean default) fill the screen; more are packed tighter.
    private void LayoutRows(int count)
    {
        shownRows = count;
        float height = count <= 3 ? 80f : 50f;
        float size = count <= 3 ? 56f : 40f;
        for (int i = 0; i < MaxRows; i++)
        {
            bool on = i < count;
            rows[i].gameObject.SetActive(on);
            if (!on) continue;
            AvLay.Place(rows[i], 8f, SideClear + 4f + i * height, 368f, height - 4f);
            AvLay.Place(rowNames[i].rectTransform, 10f, -8f, 244f, height + 12f);
            AvLay.Place(rowCounts[i].rectTransform, 258f, -8f, 102f, height + 12f);
            AvText.Size(rowNames[i], size);
            AvText.Size(rowCounts[i], size + 6f);
            shownAmmo[i] = int.MinValue;
        }
    }

    private void SetCanvasesVisible(bool visible)
    {
        if (centerCanvas != null && centerCanvas.enabled != visible) centerCanvas.enabled = visible;
        if (leftCanvas != null && leftCanvas.enabled != visible) leftCanvas.enabled = visible;
        if (rightCanvas != null && rightCanvas.enabled != visible) rightCanvas.enabled = visible;
    }

    // ------------------------------------------------------------------ frame

    private void LateUpdate()
    {
        if (aircraft == null) return;
        if (!GameManager.IsLocalAircraft(aircraft))
        {
            if (uiBuilt && lastVisible)
            {
                lastVisible = false;
                SetCanvasesVisible(false);
            }
            return;
        }
        if (!uiBuilt && !Application.isBatchMode && !GameManager.IsHeadless)
            EnsureUiBuilt();
        if (!uiBuilt) return;

        bool visible = visibilityProbe != null && visibilityProbe.enabled && visibilityProbe.gameObject.activeInHierarchy;
        bool intact = cockpitPart != null && !aircraft.disabled && !cockpitPart.IsDetached();
        bool powered = intact && aircraft.Ignition;
        float dt = Time.unscaledDeltaTime;

        if (powered != lastPowered)
        {
            lastPowered = powered;
            if (powered)
            {
                if (centerBoot != null) centerBoot.TriggerBoot();
                if (leftBoot != null) leftBoot.TriggerBoot();
                if (rightBoot != null) rightBoot.TriggerBoot();
            }
            else
            {
                if (centerBoot != null) centerBoot.TriggerShutdown();
                if (leftBoot != null) leftBoot.TriggerShutdown();
                if (rightBoot != null) rightBoot.TriggerShutdown();
            }
        }

        if (faultClearTimer > 0f)
        {
            faultClearTimer -= dt;
            if (faultClearTimer <= 0f)
            {
                faultClearTimer = 0f;
                if (centerBoot != null) centerBoot.ClearFault();
                if (leftBoot != null) leftBoot.ClearFault();
                if (rightBoot != null) rightBoot.ClearFault();
            }
        }

        float jam = Jam();
        if (visible && powered && jam >= Hx42Domain.EwDegradedThreshold && Time.unscaledTime >= nextJamGlitchTime)
        {
            nextJamGlitchTime = Time.unscaledTime + Mathf.Lerp(1.10f, 0.32f, jam);
            float dur = Mathf.Lerp(0.14f, 0.34f, jam);
            uint seed = (uint)(Time.frameCount * 2654435761u);
            if (centerGlitch != null) centerGlitch.TriggerGlitch(jam, dur, seed);
            if (leftGlitch != null) leftGlitch.TriggerGlitch(jam * 0.85f, dur, seed ^ 0xA5A5u);
            if (rightGlitch != null) rightGlitch.TriggerGlitch(jam * 0.85f, dur, seed ^ 0x5A5Au);
        }

        float health01 = cockpitPart != null ? Mathf.Clamp01(cockpitPart.hitPoints / 100f) : 1f;
        var tel = new BootTelemetry(
            powered: powered,
            damaged: cockpitPart != null && cockpitPart.IsDetached(),
            health01: health01,
            faultSeverity01: 0f,
            reducedMotion: AvMotion.ReducedMotion);
        if (centerBoot != null) centerBoot.Tick(dt, in tel);
        if (leftBoot != null) leftBoot.Tick(dt, in tel);
        if (rightBoot != null) rightBoot.Tick(dt, in tel);

        BootFrameState bootState = centerBoot != null ? centerBoot.CurrentState : default;
        if (nightLights != null && centerBoot != null)
        {
            bool bootingLeds = powered && !bootState.IsOperational && !bootState.IsDark;
            if (bootingLeds)
            {
                int mapped = Mathf.Clamp(Mathf.RoundToInt((bootState.LedLitCount / 10f) * 3f), 0, 3);
                nightLights.SetBootLedOverride(true, mapped, bootState.LedWavePhase);
            }
            else
            {
                nightLights.SetBootLedOverride(false, 0, 0f);
            }
        }

        // Keep floating glass displays readable in dim battery-standby mode when parked cold (!powered).
        bool coldStandby = visible && intact && !powered && (centerBoot == null || bootState.IsDark);
        if (coldStandby)
        {
            if (centerLiveGroup != null && Mathf.Abs(centerLiveGroup.alpha - ColdStandbyAlpha) > 0.005f)
                centerLiveGroup.alpha = ColdStandbyAlpha;
            if (leftLiveGroup != null && Mathf.Abs(leftLiveGroup.alpha - ColdStandbyAlpha) > 0.005f)
                leftLiveGroup.alpha = ColdStandbyAlpha;
            if (rightLiveGroup != null && Mathf.Abs(rightLiveGroup.alpha - ColdStandbyAlpha) > 0.005f)
                rightLiveGroup.alpha = ColdStandbyAlpha;
        }

        bool showCanvas = visible && intact;
        if (showCanvas != lastVisible)
        {
            lastVisible = showCanvas;
            SetCanvasesVisible(showCanvas);
        }
        if (!showCanvas) return;

        if (centerGlitch != null) centerGlitch.Step(dt);
        if (leftGlitch != null) leftGlitch.Step(dt);
        if (rightGlitch != null) rightGlitch.Step(dt);
        if (centerAlert != null) centerAlert.Step(dt);
        if (leftAlert != null) leftAlert.Step(dt);
        if (rightAlert != null) rightAlert.Step(dt);

        float thr = Throttle(powered);
        for (int i = 0; i < 2; i++)
            if (engineBars[i] != null) engineBars[i].Step(engineHealth[i] > 0f ? thr : 0f, dt);

        // An inbound missile makes the banner blink.
        bool lit = shownBanner != Banner.Missile || AvMotion.ReducedMotion || Mathf.Repeat(Time.unscaledTime * 2.4f, 1f) < 0.65f;
        if (lit != bannerLit)
        {
            bannerLit = lit;
            PaintBanner();
        }

        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + 0.08f;

        RefreshBanner(powered);
        RefreshFields();
        RefreshEngines(powered);
        RefreshStores();
    }

    internal static string EngineWord(Hx42StreamMode mode) =>
        mode == Hx42StreamMode.ReheatAfterburner ? "AFTERBURNER" : mode == Hx42StreamMode.DrySupercruise ? "SUPERCRUISE" : "CRUISE";

    private float Jam() => coffinController != null ? coffinController.JammingIntensity : (systems != null ? systems.Jam01 : 0f);

    private float Throttle(bool powered)
    {
        ControlInputs inp = aircraft.GetInputs();
        return powered && inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
    }

    private Missile NearestInbound(out float range)
    {
        range = float.MaxValue;
        Missile nearest = null;
        List<Missile> known = missileWarning != null ? missileWarning.knownMissiles : null;
        if (known == null) return null;
        for (int i = 0; i < known.Count; i++)
        {
            Missile m = known[i];
            if (m == null || m.disabled) continue;
            float d = Vector3.Distance(m.transform.position, aircraft.transform.position);
            if (d < range) { range = d; nearest = m; }
        }
        return nearest;
    }

    private static string Clock()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        int minutes = Mathf.FloorToInt(Mathf.Repeat(level != null ? level.timeOfDay : Time.time / 3600f, 24f) * 60f);
        return (minutes / 60).ToString("00") + ":" + (minutes % 60).ToString("00");
    }

    private void RefreshBanner(bool powered)
    {
        Missile missile = NearestInbound(out float range);
        float jam = Jam();
        bool outL = propulsion != null && propulsion.EngineHealth01(0) <= 0f;
        bool outR = propulsion != null && propulsion.EngineHealth01(1) <= 0f;
        bool strakes = systems != null && systems.StrakeClamp.Severe;
        bool hurt = strakes || (cockpitPart != null && cockpitPart.hitPoints < 60f);

        Banner state = !powered ? Banner.Standby
            : missile != null ? Banner.Missile
            : jam >= Hx42Domain.EwDegradedThreshold ? Banner.Jammed
            : propulsion != null && propulsion.HerbstActive ? Banner.PostStall
            : outL || outR ? Banner.EngineOut
            : hurt ? Banner.Damaged
            : Banner.Clear;

        string word, big, small;
        switch (state)
        {
            case Banner.Missile:
                Vector3 at = aircraft.transform.InverseTransformPoint(missile.transform.position);
                word = "MISSILE";
                big = UnitConverter.DistanceReading(range);
                small = Hx42LinkDomain.ClockHour(at.x, at.z) + " O'CLOCK";
                break;
            case Banner.Jammed:
                word = "JAMMED";
                big = Mathf.RoundToInt(jam * 100f) + "%";
                small = "SENSOR NOISE";
                break;
            case Banner.PostStall:
                word = "POST-STALL";
                big = Mathf.RoundToInt(propulsion.AoADeg) + "\u00B0";
                small = "ANGLE OF ATTACK";
                break;
            case Banner.EngineOut:
                word = "ENGINE OUT";
                big = outL && outR ? "BOTH" : outL ? "LEFT" : "RIGHT";
                small = "";
                break;
            case Banner.Damaged:
                word = "DAMAGE";
                big = cockpitPart != null ? Mathf.RoundToInt(cockpitPart.hitPoints) + "%" : "";
                small = strakes ? "STRAKES" : "COCKPIT";
                break;
            case Banner.Clear:
                word = "CLEAR";
                big = Clock();
                small = "NO MISSILES";
                break;
            default:
                word = "STANDBY";
                big = Clock();
                small = "";
                break;
        }

        if (state != shownBanner)
        {
            shownBanner = state;
            bannerWord.text = word;
            PaintBanner();
        }
        SetCached(bannerBig, ref prevBig, big);
        SetCached(bannerSmall, ref prevSmall, small);

        centerAlert?.SetSeverity(state == Banner.Missile || state == Banner.EngineOut || strakes ? AlertSeverity.Danger
            : state == Banner.Jammed || state == Banner.PostStall || state == Banner.Damaged ? AlertSeverity.Caution
            : AlertSeverity.Nominal);
    }

    private void PaintBanner()
    {
        if (banner == null) return;
        bool red = shownBanner == Banner.Missile || shownBanner == Banner.EngineOut || shownBanner == Banner.Damaged;
        bool amber = shownBanner == Banner.Jammed || shownBanner == Banner.PostStall;
        Color fill = red ? (bannerLit ? palette.Danger : Color.Lerp(palette.Danger, palette.Ground, 0.65f))
            : amber ? palette.Caution : palette.Surface;
        Color stroke = red ? palette.Danger : amber ? palette.Caution
            : shownBanner == Banner.Clear ? palette.Primary : palette.Hairline;
        banner.Paint(fill, stroke);
        Color ink = amber ? palette.Ground : palette.Ink;
        bannerWord.color = shownBanner == Banner.Clear ? palette.Ready : shownBanner == Banner.Standby ? palette.Muted : ink;
        bannerBig.color = ink;
        bannerSmall.color = shownBanner == Banner.Clear || shownBanner == Banner.Standby ? palette.Dim : ink;
    }

    private void RefreshFields()
    {
        int flares = 0;
        if (aircraft.countermeasureManager != null && aircraft.countermeasureManager.countermeasureStations != null)
        {
            var cms = aircraft.countermeasureManager.countermeasureStations;
            for (int i = 0; i < cms.Count; i++)
                if (cms[i] != null) flares += cms[i].ammo;
        }
        if (flares != prevFlares && flareVal != null)
        {
            prevFlares = flares;
            flareVal.text = flares.ToString();
            flareVal.color = flares == 0 ? palette.Danger : flares < 16 ? palette.Caution : palette.Ink;
        }

        if (systems != null && shieldVal != null)
        {
            int shield = systems.ShieldFiring ? -1 : Mathf.Clamp(Mathf.RoundToInt(systems.ShieldCharge01 * 100f), 0, 100);
            if (shield != prevShield)
            {
                prevShield = shield;
                shieldVal.text = shield < 0 ? "FIRING" : PercentCache[shield];
                shieldVal.color = shield < 0 ? palette.Caution : shield < 30 ? palette.Muted : palette.Ready;
            }
        }

        string stealth = weaponState != null && weaponState.ExternalPylonsLoaded ? "EXPOSED"
            : weaponState != null && weaponState.AnyBayOpen ? "BAYS OPEN" : "HIDDEN";
        if (stealthVal != null && !string.Equals(prevStealth, stealth, StringComparison.Ordinal))
        {
            prevStealth = stealth;
            stealthVal.text = stealth;
            stealthVal.color = stealth == "HIDDEN" ? palette.Ready : palette.Caution;
        }
    }

    private void RefreshEngines(bool powered)
    {
        if (modeText == null) return;
        Hx42StreamMode mode = propulsion != null ? propulsion.StreamState.Mode : Hx42StreamMode.EcoThreeStream;
        string label = !powered ? "ENGINES OFF" : EngineWord(mode);
        if (!string.Equals(modeText.text, label, StringComparison.Ordinal))
        {
            modeText.text = label;
            modeText.color = !powered ? palette.Muted : mode == Hx42StreamMode.ReheatAfterburner ? palette.Caution : palette.Primary;
        }

        int pct = Mathf.Clamp(Mathf.RoundToInt(Throttle(powered) * 100f), 0, 100);
        for (int i = 0; i < 2; i++)
        {
            engineHealth[i] = propulsion != null ? propulsion.EngineHealth01(i) : 1f;
            // -1 reads OUT, and a damaged engine shows its figure in amber (offset by 1000 so a change repaints it).
            int shown = engineHealth[i] <= 0f ? -1 : engineHealth[i] < 0.6f ? pct + 1000 : pct;
            if (shown == (i == 0 ? prevEngL : prevEngR)) continue;
            if (i == 0) prevEngL = shown; else prevEngR = shown;
            engineVals[i].text = shown < 0 ? "OUT" : PercentCache[pct];
            engineVals[i].color = shown < 0 ? palette.Danger : shown >= 1000 ? palette.Caution : palette.Ink;
        }

        int fuel = Mathf.Clamp(Mathf.RoundToInt(aircraft.NetworkfuelLevel * 100f), 0, 100);
        if (fuel != prevFuel && fuelVal != null)
        {
            prevFuel = fuel;
            fuelVal.text = PercentCache[fuel];
            fuelVal.color = fuel < 10 ? palette.Danger : fuel < 25 ? palette.Caution : palette.Ink;
        }

        bool engineGone = engineHealth[0] <= 0f || engineHealth[1] <= 0f;
        leftAlert?.SetSeverity(!powered ? AlertSeverity.Nominal
            : engineGone || fuel < 10 ? AlertSeverity.Danger
            : fuel < 25 ? AlertSeverity.Caution : AlertSeverity.Nominal);
    }

    // One row per kind of store, in hardpoint order, the gun last; the selected one is lit.
    private void RefreshStores()
    {
        if (rows[0] == null) return;
        int count = 0, rounds = 0;
        bool gun = false, gunChosen = false;
        WeaponStation chosen = aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
        var stations = aircraft.weaponStations;
        for (int i = 0; stations != null && i < stations.Count; i++)
        {
            WeaponStation ws = stations[i];
            if (ws == null || ws.WeaponInfo == null) continue;
            WeaponInfo info = ws.WeaponInfo;
            if (info.gun)
            {
                gun = true;
                rounds += ws.Ammo;
                gunChosen |= ws == chosen;
                continue;
            }
            string name = string.IsNullOrEmpty(info.shortName) ? info.weaponName : info.shortName;
            int at = 0;
            while (at < count && storeName[at] != name) at++;
            if (at == count)
            {
                if (count == MaxRows - 1) continue;
                storeName[count] = name;
                storeAmmo[count] = 0;
                storeChosen[count] = false;
                count++;
            }
            storeAmmo[at] += ws.Ammo;
            storeChosen[at] |= ws == chosen;
        }
        if (gun)
        {
            storeName[count] = "GUN";
            storeAmmo[count] = rounds;
            storeChosen[count] = gunChosen;
            count++;
        }

        if (count != shownRows) LayoutRows(count);
        int total = 0;
        for (int i = 0; i < count; i++)
        {
            total += storeAmmo[i];
            bool lit = storeChosen[i];
            if (!string.Equals(rowNames[i].text, storeName[i], StringComparison.Ordinal))
            {
                rowNames[i].text = storeName[i];
                shownAmmo[i] = int.MinValue;
            }
            // Lit rows carry dark lettering, so the selection is part of what is cached.
            int shown = lit ? storeAmmo[i] + 100000 : storeAmmo[i];
            if (shown == shownAmmo[i]) continue;
            shownAmmo[i] = shown;
            rowCounts[i].text = storeAmmo[i].ToString();
            rowFills[i].enabled = lit;
            Color ink = lit ? palette.Ground : storeAmmo[i] == 0 ? palette.Muted : palette.Ink;
            rowNames[i].color = ink;
            rowCounts[i].color = ink;
        }
        rightAlert?.SetSeverity(count > 0 && total == 0 ? AlertSeverity.Caution : AlertSeverity.Nominal);
    }

    private static void SetCached(TextMeshProUGUI label, ref string cache, string value)
    {
        if (label == null || string.Equals(cache, value, StringComparison.Ordinal)) return;
        cache = value;
        label.text = value;
    }
}

internal static class Hx42StatusDisplay
{
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;
    private static Sprite cachedAirframeDiagram;
    private static Sprite[] cachedPartSprites;

    // 16-part order matching `HX42_StatusMask.png` 4x4 grid (row 0 = top in PIL, col 0..3 left-to-right).
    // Index 2 is the root fuselage AeroPart whose live GameObject name is `aircraft.GetComponent<AeroPart>().name` ("BS_HX42Lingfeng").
    private static readonly string[] StatusPartNames =
    {
        "BS_HX42_Fuselage_Radome_Aero",
        "BS_HX42_Fuselage_Cockpit_Aero",
        null, // Root AeroPart resolved dynamically
        "BS_HX42_Fuselage_Aft_Aero",
        "BS_HX42_Strake_L_Aero",
        "BS_HX42_Strake_R_Aero",
        "BS_HX42_WingSaddle_L_Aero",
        "BS_HX42_WingSaddle_R_Aero",
        "BS_HX42_WingOuter_L_Aero",
        "BS_HX42_WingOuter_R_Aero",
        "BS_HX42_DorsalPod_L_Aero",
        "BS_HX42_DorsalPod_R_Aero",
        "BS_HX42_Engine_L_Aero",
        "BS_HX42_Engine_R_Aero",
        "BS_HX42_Taileron_L_Aero",
        "BS_HX42_Taileron_R_Aero",
    };

    internal static void Release()
    {
        cachedMapIcon = null;
        cachedStoresProfile = null;
        cachedAirframeDiagram = null;
        if (cachedPartSprites != null)
        {
            for (int i = 0; i < cachedPartSprites.Length; i++)
                if (cachedPartSprites[i] != null) Object.Destroy(cachedPartSprites[i]);
            cachedPartSprites = null;
        }
    }

    internal static void RefitStores(Aircraft aircraft, Cockpit cockpit)
    {
        if (GameManager.IsHeadless || aircraft == null || cockpit == null) return;
        GameObject source = cockpit.tacScreenUIPrefab;
        if (source == null || source.GetComponentInChildren<PylonIndicator>(true) == null) return;

        GameObject display = Object.Instantiate(source, aircraft.transform.parent);
        display.name = "BS_HX42_TacScreen";
        Sprite profileSprite = LoadStoresProfile();
        PylonIndicator indicator = display.GetComponentInChildren<PylonIndicator>(true);
        Image profile = indicator != null ? indicator.GetComponent<Image>() : null;
        if (profile != null && profileSprite != null)
        {
            profile.sprite = profileSprite;
            profile.color = Color.white;
            profile.preserveAspect = true;
        }
        if (indicator != null && indicator.pylonElementSets != null)
        {
            int count = aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null
                ? aircraft.weaponManager.hardpointSets.Length
                : 0;
            Vector2[] positions =
            {
                new Vector2(0f, 44f),    // 0: Twin EM-42 35mm Guided Coilguns
                new Vector2(0f, 12f),    // 1: Main Bay Inner
                new Vector2(0f, -2f),    // 2: Main Bay Mid
                new Vector2(0f, -16f),   // 3: Main Bay Center
                new Vector2(-22f, 4f),   // 4: Port Lateral IR Bay
                new Vector2(22f, 4f),    // 5: Stbd Lateral IR Bay
                new Vector2(-42f, -6f),  // 6: Port Inner Wing Pylon
                new Vector2(42f, -6f),   // 7: Stbd Inner Wing Pylon
                new Vector2(-60f, 8f),   // 8: Port Outer Wing Pylon (FSW swept forward)
                new Vector2(60f, 8f),    // 9: Stbd Outer Wing Pylon (FSW swept forward)
            };

            PylonIndicator.PylonElementSet[] oldSets = indicator.pylonElementSets;
            Image style = null;
            for (int i = 0; i < oldSets.Length && style == null; i++)
            {
                Image[] imgs = oldSets[i] != null ? oldSets[i].pylonImages : null;
                if (imgs == null) continue;
                for (int m = 0; m < imgs.Length; m++)
                    if (imgs[m] != null) { style = imgs[m]; break; }
            }

            var kept = new PylonIndicator.PylonElementSet[count];
            for (int i = 0; i < oldSets.Length; i++)
            {
                PylonIndicator.PylonElementSet existing = oldSets[i];
                Image[] imgs = existing != null ? existing.pylonImages : null;
                TextMeshProUGUI[] txts = existing != null ? existing.pylonTexts : null;
                if (i >= count)
                {
                    if (imgs != null)
                    {
                        for (int m = 0; m < imgs.Length; m++)
                            if (imgs[m] != null) imgs[m].gameObject.SetActive(false);
                    }
                    if (txts != null)
                    {
                        for (int m = 0; m < txts.Length; m++)
                            if (txts[m] != null) txts[m].gameObject.SetActive(false);
                    }
                }
                else
                {
                    Vector2 pos = i < positions.Length ? positions[i] : new Vector2(0f, -28f);
                    if (existing == null || imgs == null || imgs.Length == 0)
                    {
                        kept[i] = NewStationMarker(profile, style, i, pos);
                    }
                    else
                    {
                        if (existing.pylonTexts == null) existing.pylonTexts = Array.Empty<TextMeshProUGUI>();
                        kept[i] = existing;
                        for (int m = 0; m < imgs.Length; m++)
                        {
                            if (imgs[m] == null) continue;
                            imgs[m].rectTransform.anchoredPosition = pos;
                            imgs[m].rectTransform.sizeDelta = new Vector2(9f, 8f);
                        }
                        for (int m = 0; m < existing.pylonTexts.Length; m++)
                            if (existing.pylonTexts[m] != null) existing.pylonTexts[m].rectTransform.anchoredPosition = pos;
                    }
                }
            }
            for (int i = oldSets.Length; i < count; i++)
            {
                Vector2 pos = i < positions.Length ? positions[i] : new Vector2(0f, -28f);
                kept[i] = NewStationMarker(profile, style, i, pos);
            }
            indicator.pylonElementSets = kept;
        }
        cockpit.tacScreenUIPrefab = display;
    }

    private static PylonIndicator.PylonElementSet NewStationMarker(Image profile, Image style, int index, Vector2 pos)
    {
        var go = new GameObject("Hx42Station" + (index + 1), typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        Image marker = go.GetComponent<Image>();
        Transform parent = style != null ? style.transform.parent : (profile != null ? profile.rectTransform : null);
        if (style != null) go.layer = style.gameObject.layer;
        else if (profile != null) go.layer = profile.gameObject.layer;
        if (parent != null) marker.rectTransform.SetParent(parent, false);
        if (style != null)
        {
            marker.rectTransform.anchorMin = style.rectTransform.anchorMin;
            marker.rectTransform.anchorMax = style.rectTransform.anchorMax;
            marker.rectTransform.pivot = style.rectTransform.pivot;
            marker.sprite = style.sprite;
            marker.type = style.type;
            marker.color = style.color;
            marker.material = style.material;
        }
        marker.rectTransform.anchoredPosition = pos;
        marker.rectTransform.sizeDelta = new Vector2(9f, 8f);
        marker.raycastTarget = false;
        return new PylonIndicator.PylonElementSet { pylonImages = new[] { marker }, pylonTexts = Array.Empty<TextMeshProUGUI>() };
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
        if (parameters != null && parameters.StatusDisplay != null && parameters.StatusDisplay.name != "BS_HX42_StatusDisplay")
        {
            GameObject prefab = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
            prefab.name = "BS_HX42_StatusDisplay";
            StatusDisplay status = prefab.GetComponent<StatusDisplay>();
            if (status != null)
            {
                Sprite diagram = LoadAirframeDiagram();
                if (diagram == null) diagram = LoadStoresProfile();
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
                    var seen = new HashSet<Image>();
                    for (int i = 0; i < oldParts.Count; i++)
                    {
                        Image img = oldParts[i] != null ? oldParts[i].partImage : null;
                        if (img == null || img == background || !seen.Add(img)) continue;
                        Object.DestroyImmediate(img.gameObject);
                    }
                }

                // Wire all 16 per-part damage overlay sprites from `HX42_StatusMask` so native `StatusDisplay`
                // illuminates damaged parts yellow->red and detached parts crimson identically to basegame jets!
                var newDisplays = new List<PartStatusDisplay>(StatusPartNames.Length);
                Sprite[] masks = LoadPartMaskSprites();
                AeroPart rootPart = aircraft.GetComponent<AeroPart>();
                string rootPartName = rootPart != null ? rootPart.gameObject.name : Hx42Domain.JsonKey;
                if (background != null && masks != null)
                {
                    for (int i = 0; i < StatusPartNames.Length && i < masks.Length; i++)
                    {
                        Sprite maskSprite = masks[i];
                        if (maskSprite == null) continue;
                        string partName = StatusPartNames[i] ?? rootPartName;
                        var partGo = new GameObject(partName, typeof(RectTransform), typeof(Image));
                        RectTransform rt = partGo.GetComponent<RectTransform>();
                        rt.SetParent(background.rectTransform, false);
                        rt.anchorMin = Vector2.zero;
                        rt.anchorMax = Vector2.one;
                        rt.offsetMin = Vector2.zero;
                        rt.offsetMax = Vector2.zero;
                        Image img = partGo.GetComponent<Image>();
                        img.sprite = maskSprite;
                        img.type = Image.Type.Simple;
                        img.preserveAspect = true;
                        img.raycastTarget = false;
                        img.color = new Color(1f, 1f, 0f, 0f);
                        newDisplays.Add(new PartStatusDisplay { partImage = img });
                    }
                }
                status.statusDisplays = newDisplays;
            }
            parameters.StatusDisplay = prefab;
        }
    }

    private static Sprite[] LoadPartMaskSprites()
    {
        if (cachedPartSprites != null) return cachedPartSprites;
        Texture2D sheet = Hx42Visuals.FindBundleTexture("HX42_StatusMask");
        if (sheet == null || sheet.width < 256 || sheet.height < 256) return null;

        int cellW = sheet.width / 4;
        int cellH = sheet.height / 4;
        var sprites = new Sprite[16];
        for (int idx = 0; idx < 16; idx++)
        {
            int row = idx / 4;
            int col = idx % 4;
            // PIL row 0 is at the top -> Unity texture y=0 is at the bottom!
            int ux = col * cellW;
            int uy = (3 - row) * cellH;
            sprites[idx] = Sprite.Create(sheet, new Rect(ux, uy, cellW, cellH), new Vector2(0.5f, 0.5f), 100f);
        }
        cachedPartSprites = sprites;
        return cachedPartSprites;
    }

    private static Sprite LoadMapIcon()
    {
        if (cachedMapIcon != null) return cachedMapIcon;
        cachedMapIcon = AssetStore.Sprite(Hx42Domain.MapIconAsset, 100f, 512 * 1024);
        return cachedMapIcon;
    }

    private static Sprite LoadStoresProfile()
    {
        if (cachedStoresProfile != null) return cachedStoresProfile;
        cachedStoresProfile = AssetStore.Sprite(Hx42Domain.StoresProfileAsset, 100f, 1024 * 1024);
        return cachedStoresProfile;
    }

    private static Sprite LoadAirframeDiagram()
    {
        if (cachedAirframeDiagram != null) return cachedAirframeDiagram;
        cachedAirframeDiagram = AssetStore.Sprite(Hx42Domain.AirframeDiagramAsset, 100f, 1024 * 1024);
        return cachedAirframeDiagram;
    }
}

/// <summary>
/// Sleek zero-alloc 360° × 270° COFFIN spatial synthetic-vision HUD &amp; EODAS dome overlay (`!Application.isBatchMode` only):
///  - One status line at the bottom in plain words: engine mode, gun, laser shield, stealth, post-stall turn, damage, jamming
///  - 360° Synthetic-Vision Pitch/Horizon &amp; Nadir (`-90°`) Look-Down Indicator projecting world-locked elevation rungs and floor gaze telemetry
///  - Pooled 360° EODAS 3D spatial target lock boxes (on-screen across all 360° × 270° sightlines) + off-screen peripheral threat chevrons
///  - EW jamming scanline interference &amp; OPTICAL FALLBACK alert banner when hit by EW-25 / CBU-94 Blackout
///  - Strictly zero LayoutGroup, zero ContentSizeFitter, zero Find*, zero LINQ, zero hot-loop canvas rebuilds.
/// </summary>
internal sealed class Hx42CoffinHudOverlay : MonoBehaviour, ISceneService
{
    private const int ThreatPoolSize = 12;
    private const int ThreatBoxBarsPerSlot = 8;
    private const int JamBarCount = 6;
    private const int PitchRungCount = 8;
    private const float EodasRangeM = 36000f;

    private static readonly int[] PitchRungDegrees = { 60, 30, 0, -15, -30, -45, -60, -75 };
    private static readonly string[] PitchRungTexts = { "+60", "+30", "0°", "-15", "-30", "-45", "-60", "-75" };

    private static readonly Color CyanAccent = new Color(0.18f, 0.90f, 1.00f, 0.88f);
    private static readonly Color HorizonCyan = new Color(0.18f, 0.90f, 1.00f, 0.44f);
    private static readonly Color NadirCyan = new Color(0.22f, 0.94f, 1.00f, 0.56f);
    private static readonly Color RimSubtle = new Color(0.14f, 0.78f, 0.92f, 0.28f);
    private static readonly Color StripBg = new Color(0.01f, 0.03f, 0.05f, 0.76f);
    private static readonly Color RubyThreat = new Color(1.00f, 0.18f, 0.24f, 0.94f);
    private static readonly Color AmberThreat = new Color(1.00f, 0.62f, 0.14f, 0.86f);
    private static readonly Color JamBannerBg = new Color(0.16f, 0.02f, 0.03f, 0.84f);

    private readonly List<TrackingInfo> targetBuffer = new List<TrackingInfo>(64);
    private readonly Unit[] trackedUnits = new Unit[ThreatPoolSize];
    private readonly bool[] trackedIsMissile = new bool[ThreatPoolSize];
    private int trackedCount;

    private Canvas rootCanvas;
    private GameObject hudRoot;
    private RectTransform hudRootRt;
    private TextMeshProUGUI telemetryLabel;
    private GameObject jamBannerGo;
    private TextMeshProUGUI jamBannerText;
    private Image[] jamBars;

    // 360° Synthetic-Vision Pitch/Horizon & Nadir Look-Down Indicator pool
    private RectTransform[] pitchRungRoots;
    private Image[] pitchRungLeftBars;
    private Image[] pitchRungRightBars;
    private Image[] pitchRungLeftTips;
    private Image[] pitchRungRightTips;
    private TextMeshProUGUI[] pitchRungLabels;
    private RectTransform nadirRoot;
    private Image[] nadirBars;
    private TextMeshProUGUI nadirLabel;
    private RectTransform gazeReticleRoot;
    private Image[] gazeCornerBars;
    private TextMeshProUGUI gazeTelemetryLabel;

    // 360° EODAS Spatial Target Boxes & Off-Screen Edge Chevrons pool
    private RectTransform[] threatRoots;
    private Image[] threatMarkers;
    private GameObject[] threatBoxRoots;
    private Image[] threatBoxBars;
    private TextMeshProUGUI[] threatLabels;
    private readonly bool[] lastThreatMissile = new bool[ThreatPoolSize];
    private readonly int[] lastThreatKm = new int[ThreatPoolSize];

    private CombatHUD cachedHud;
    private Canvas cachedHudCanvas;
    private CanvasGroup cachedHudGroup;

    private Aircraft boundAircraft;
    private Hx42Propulsion boundProp;
    private Hx42Systems boundSystems;
    private Hx42CoffinController boundCoffin;
    private Hx42WeaponState boundWeapons;
    private Hx42CoilgunController boundCoilgun;

    private bool built;
    private bool shown;
    private float nextThreatRefresh;
    private float nextTelemetryRefresh;
    private string lastTelemetryText;
    private string lastJamText;
    private int lastGazeEl = int.MinValue;
    private int lastGazeHdg = int.MinValue;
    private int lastGazeAgl = int.MinValue;
    private bool lastGazeFloor;

    public void ResetForScene()
    {
        boundAircraft = null;
        boundProp = null;
        boundSystems = null;
        boundCoffin = null;
        boundWeapons = null;
        boundCoilgun = null;
        cachedHud = null;
        cachedHudCanvas = null;
        cachedHudGroup = null;
        trackedCount = 0;
        for (int i = 0; i < ThreatPoolSize; i++)
        {
            trackedUnits[i] = null;
            lastThreatKm[i] = -1;
        }
        lastGazeEl = int.MinValue;
        targetBuffer.Clear();
        SetVisible(false);
    }

    private void OnDestroy()
    {
        if (rootCanvas != null)
        {
            Object.Destroy(rootCanvas.gameObject);
            rootCanvas = null;
        }
        hudRoot = null;
        hudRootRt = null;
        built = false;
    }

    private void LateUpdate()
    {
        if (Application.isBatchMode || !MissionProfile.AllowsModule(Hx42Template.Subsystem))
        {
            SetVisible(false);
            return;
        }

        Hx42Settings cfg = Hx42Settings.Current;
        if (cfg != null && cfg.CoffinHudOverlay != null && !cfg.CoffinHudOverlay.Value)
        {
            SetVisible(false);
            return;
        }

        if (!GameManager.GetLocalAircraft(out Aircraft local) || local == null || local.disabled || !Hx42Template.Is(local))
        {
            SetVisible(false);
            return;
        }

        CameraStateManager camMgr = CameraStateManager.i;
        bool inCockpit = camMgr != null && camMgr.currentState == camMgr.cockpitState;
        if (!inCockpit || !local.Ignition || DynamicMap.mapMaximized || GameplayUI.GameIsPaused || !IsHudVisible())
        {
            SetVisible(false);
            return;
        }

        if (boundAircraft != local)
        {
            boundAircraft = local;
            boundProp = local.GetComponent<Hx42Propulsion>();
            boundSystems = local.GetComponent<Hx42Systems>();
            boundCoffin = local.GetComponent<Hx42CoffinController>();
            boundWeapons = local.GetComponent<Hx42WeaponState>();
            boundCoilgun = local.GetComponent<Hx42CoilgunController>();
            lastTelemetryText = null;
            lastJamText = null;
            lastGazeEl = int.MinValue;
            trackedCount = 0;
            for (int i = 0; i < ThreatPoolSize; i++)
            {
                trackedUnits[i] = null;
                lastThreatKm[i] = -1;
            }
        }
        else if (boundCoilgun == null)
        {
            boundCoilgun = local.GetComponent<Hx42CoilgunController>();
        }

        if (!built) BuildUi();
        if (!built) return;
        SetVisible(true);

        float now = Time.unscaledTime;
        float jam = boundCoffin != null ? boundCoffin.JammingIntensity : (boundSystems != null ? boundSystems.Jam01 : 0f);
        Camera renderCam = camMgr.mainCamera != null ? camMgr.mainCamera : Camera.main;
        Transform camTf = renderCam != null ? renderCam.transform : camMgr.transform;

        UpdateJammingVisuals(jam, now);
        UpdateSpatialHorizonAndNadir(local, renderCam, camTf, jam);

        if (now >= nextTelemetryRefresh)
        {
            nextTelemetryRefresh = now + 0.10f;
            UpdateTelemetryStrip(jam);
        }

        if (now >= nextThreatRefresh)
        {
            nextThreatRefresh = now + 0.05f;
            AcquireEodasTargets(local, camTf, jam);
        }
        ProjectEodasTargets(local, renderCam, camTf, jam);
    }

    private void SetVisible(bool visible)
    {
        if (shown == visible) return;
        shown = visible;
        if (hudRoot != null) hudRoot.SetActive(visible);
    }

    private void BuildUi()
    {
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (font == null) return;

        var canvasGo = new GameObject("Hx42CoffinHudCanvas");
        Object.DontDestroyOnLoad(canvasGo);
        rootCanvas = canvasGo.AddComponent<Canvas>();
        rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        rootCanvas.sortingOrder = 18;

        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        hudRoot = new GameObject("Hx42CoffinHudRoot", typeof(RectTransform));
        hudRootRt = hudRoot.GetComponent<RectTransform>();
        hudRootRt.SetParent(canvasGo.transform, false);
        hudRootRt.anchorMin = Vector2.zero;
        hudRootRt.anchorMax = Vector2.one;
        hudRootRt.offsetMin = Vector2.zero;
        hudRootRt.offsetMax = Vector2.zero;

        AddBar(hudRootRt, "Arc_TL_H", new Vector2(0.03f, 0.95f), new Vector2(0.03f, 0.95f), new Vector2(56f, 0f), new Vector2(112f, 2f), RimSubtle);
        AddBar(hudRootRt, "Arc_TL_V", new Vector2(0.03f, 0.95f), new Vector2(0.03f, 0.95f), new Vector2(0f, -34f), new Vector2(2f, 68f), RimSubtle);
        AddBar(hudRootRt, "Arc_TR_H", new Vector2(0.97f, 0.95f), new Vector2(0.97f, 0.95f), new Vector2(-56f, 0f), new Vector2(112f, 2f), RimSubtle);
        AddBar(hudRootRt, "Arc_TR_V", new Vector2(0.97f, 0.95f), new Vector2(0.97f, 0.95f), new Vector2(0f, -34f), new Vector2(2f, 68f), RimSubtle);
        AddBar(hudRootRt, "Arc_BL_H", new Vector2(0.03f, 0.05f), new Vector2(0.03f, 0.05f), new Vector2(56f, 0f), new Vector2(112f, 2f), RimSubtle);
        AddBar(hudRootRt, "Arc_BL_V", new Vector2(0.03f, 0.05f), new Vector2(0.03f, 0.05f), new Vector2(0f, 34f), new Vector2(2f, 68f), RimSubtle);
        AddBar(hudRootRt, "Arc_BR_H", new Vector2(0.97f, 0.05f), new Vector2(0.97f, 0.05f), new Vector2(-56f, 0f), new Vector2(112f, 2f), RimSubtle);
        AddBar(hudRootRt, "Arc_BR_V", new Vector2(0.97f, 0.05f), new Vector2(0.97f, 0.05f), new Vector2(0f, 34f), new Vector2(2f, 68f), RimSubtle);

        // 360° Synthetic-Vision Pitch / Horizon & Depression Rungs
        pitchRungRoots = new RectTransform[PitchRungCount];
        pitchRungLeftBars = new Image[PitchRungCount];
        pitchRungRightBars = new Image[PitchRungCount];
        pitchRungLeftTips = new Image[PitchRungCount];
        pitchRungRightTips = new Image[PitchRungCount];
        pitchRungLabels = new TextMeshProUGUI[PitchRungCount];
        for (int i = 0; i < PitchRungCount; i++)
        {
            int deg = PitchRungDegrees[i];
            bool isHorizon = deg == 0;
            var rungGo = new GameObject("XvsPitchRung_" + i, typeof(RectTransform));
            RectTransform rrt = rungGo.GetComponent<RectTransform>();
            rrt.SetParent(hudRootRt, false);
            rrt.anchorMin = new Vector2(0.5f, 0.5f);
            rrt.anchorMax = new Vector2(0.5f, 0.5f);
            rrt.sizeDelta = new Vector2(360f, 20f);

            float gapHalf = isHorizon ? 54f : 42f;
            float barW = isHorizon ? 116f : 52f;
            float barH = isHorizon ? 1.8f : 1.4f;
            float tipDir = deg > 0 ? -1f : 1f;
            float tipH = isHorizon ? 6f : 7f;

            pitchRungLeftBars[i] = AddBar(rrt, "L", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-(gapHalf + barW * 0.5f), 0f), new Vector2(barW, barH), HorizonCyan);
            pitchRungRightBars[i] = AddBar(rrt, "R", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(gapHalf + barW * 0.5f, 0f), new Vector2(barW, barH), HorizonCyan);
            pitchRungLeftTips[i] = AddBar(rrt, "LT", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-gapHalf, tipDir * tipH * 0.5f), new Vector2(barH, tipH), HorizonCyan);
            pitchRungRightTips[i] = AddBar(rrt, "RT", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(gapHalf, tipDir * tipH * 0.5f), new Vector2(barH, tipH), HorizonCyan);

            TextMeshProUGUI lbl = CreateLabel(font, "Deg", rrt, new Vector2(gapHalf + barW + 24f, 0f), new Vector2(44f, 16f), 11.5f, HorizonCyan, TextAlignmentOptions.MidlineLeft);
            lbl.text = PitchRungTexts[i];
            pitchRungLabels[i] = lbl;
            pitchRungRoots[i] = rrt;
            rungGo.SetActive(false);
        }

        // World Nadir (-90°) Look-Down Belly Marker
        var nadirGo = new GameObject("XvsNadirMarker", typeof(RectTransform));
        nadirRoot = nadirGo.GetComponent<RectTransform>();
        nadirRoot.SetParent(hudRootRt, false);
        nadirRoot.anchorMin = new Vector2(0.5f, 0.5f);
        nadirRoot.anchorMax = new Vector2(0.5f, 0.5f);
        nadirRoot.sizeDelta = new Vector2(64f, 64f);
        nadirBars = new Image[4];
        nadirBars[0] = AddBar(nadirRoot, "N_T", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 14f), new Vector2(1.6f, 12f), NadirCyan);
        nadirBars[1] = AddBar(nadirRoot, "N_B", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -14f), new Vector2(1.6f, 12f), NadirCyan);
        nadirBars[2] = AddBar(nadirRoot, "N_L", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-14f, 0f), new Vector2(12f, 1.6f), NadirCyan);
        nadirBars[3] = AddBar(nadirRoot, "N_R", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(14f, 0f), new Vector2(12f, 1.6f), NadirCyan);
        nadirLabel = CreateLabel(font, "NadirLbl", nadirRoot, new Vector2(0f, -29f), new Vector2(110f, 16f), 11.5f, NadirCyan, TextAlignmentOptions.Center);
        nadirLabel.text = "NADIR -90°";
        nadirGo.SetActive(false);

        // Off-Boresight / Look-Through-Floor Spatial Gaze Micro-Reticle
        var gazeGo = new GameObject("XvsGazeReticle", typeof(RectTransform));
        gazeReticleRoot = gazeGo.GetComponent<RectTransform>();
        gazeReticleRoot.SetParent(hudRootRt, false);
        gazeReticleRoot.anchorMin = new Vector2(0.5f, 0.5f);
        gazeReticleRoot.anchorMax = new Vector2(0.5f, 0.5f);
        gazeReticleRoot.anchoredPosition = Vector2.zero;
        gazeReticleRoot.sizeDelta = new Vector2(44f, 44f);
        gazeCornerBars = new Image[8];
        BuildOpenCornerBox(gazeReticleRoot, "GazeCorner", 19f, 8f, 1.5f, HorizonCyan, gazeCornerBars, 0);
        gazeTelemetryLabel = CreateLabel(font, "GazeText", gazeReticleRoot, new Vector2(0f, -32f), new Vector2(340f, 16f), 11.5f, HorizonCyan, TextAlignmentOptions.Center);
        gazeGo.SetActive(false);

        // At the bottom edge: the top left belongs to the message and kill feed, which runs into a centred strip.
        Image strip = AddBar(hudRootRt, "TelemetryStrip", new Vector2(0.5f, 0.045f), new Vector2(0.5f, 0.045f), Vector2.zero, new Vector2(1120f, 34f), StripBg);
        AddBar(strip.rectTransform, "TelemetryBotRule", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(1120f, 1.5f), CyanAccent);
        TMP_FontAsset condensed = AvType.Face(AvFace.CondStrong);
        telemetryLabel = CreateLabel(condensed != null ? condensed : font, "TelemetryText", strip.rectTransform, Vector2.zero, new Vector2(1090f, 30f), 19f, CyanAccent, TextAlignmentOptions.Center);

        jamBars = new Image[JamBarCount];
        for (int i = 0; i < JamBarCount; i++)
        {
            float y = 0.14f + i * 0.14f;
            Image bar = AddBar(hudRootRt, "JamBar_" + i, new Vector2(0.5f, y), new Vector2(0.5f, y), Vector2.zero, new Vector2(1920f, 5f), Color.clear);
            bar.gameObject.SetActive(false);
            jamBars[i] = bar;
        }

        Image banner = AddBar(hudRootRt, "JamBanner", new Vector2(0.5f, 0.875f), new Vector2(0.5f, 0.875f), Vector2.zero, new Vector2(540f, 34f), JamBannerBg);
        AddBar(banner.rectTransform, "JamBannerTop", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(540f, 2f), RubyThreat);
        AddBar(banner.rectTransform, "JamBannerBot", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(540f, 2f), RubyThreat);
        jamBannerText = CreateLabel(font, "JamBannerText", banner.rectTransform, Vector2.zero, new Vector2(520f, 30f), 16f, RubyThreat, TextAlignmentOptions.Center);
        jamBannerGo = banner.gameObject;
        jamBannerGo.SetActive(false);

        threatRoots = new RectTransform[ThreatPoolSize];
        threatMarkers = new Image[ThreatPoolSize];
        threatBoxRoots = new GameObject[ThreatPoolSize];
        threatBoxBars = new Image[ThreatPoolSize * ThreatBoxBarsPerSlot];
        threatLabels = new TextMeshProUGUI[ThreatPoolSize];
        for (int i = 0; i < ThreatPoolSize; i++)
        {
            var slot = new GameObject("EodasThreat_" + i, typeof(RectTransform));
            RectTransform srt = slot.GetComponent<RectTransform>();
            srt.SetParent(hudRootRt, false);
            srt.anchorMin = new Vector2(0.5f, 0.5f);
            srt.anchorMax = new Vector2(0.5f, 0.5f);
            srt.sizeDelta = new Vector2(46f, 46f);

            Image diamond = AddBar(srt, "Marker", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(9f, 9f), AmberThreat);
            diamond.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);

            var boxGo = new GameObject("LockBox", typeof(RectTransform));
            RectTransform brt = boxGo.GetComponent<RectTransform>();
            brt.SetParent(srt, false);
            brt.anchorMin = new Vector2(0.5f, 0.5f);
            brt.anchorMax = new Vector2(0.5f, 0.5f);
            brt.anchoredPosition = Vector2.zero;
            brt.sizeDelta = new Vector2(30f, 30f);
            BuildOpenCornerBox(brt, "C", 14f, 6.5f, 1.8f, AmberThreat, threatBoxBars, i * ThreatBoxBarsPerSlot);
            boxGo.SetActive(false);

            TextMeshProUGUI lbl = CreateLabel(font, "Label", srt, new Vector2(0f, -22f), new Vector2(76f, 15f), 11.5f, AmberThreat, TextAlignmentOptions.Center);

            slot.SetActive(false);
            threatRoots[i] = srt;
            threatMarkers[i] = diamond;
            threatBoxRoots[i] = boxGo;
            threatLabels[i] = lbl;
        }

        hudRoot.SetActive(false);
        shown = false;
        built = true;
    }

    private static void BuildOpenCornerBox(
        RectTransform parent,
        string prefix,
        float halfExtent,
        float armLen,
        float stroke,
        Color col,
        Image[] outBars,
        int baseIdx)
    {
        float armCenter = halfExtent - armLen * 0.5f;
        outBars[baseIdx + 0] = AddBar(parent, prefix + "_TLH", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-armCenter, halfExtent), new Vector2(armLen, stroke), col);
        outBars[baseIdx + 1] = AddBar(parent, prefix + "_TLV", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-halfExtent, armCenter), new Vector2(stroke, armLen), col);
        outBars[baseIdx + 2] = AddBar(parent, prefix + "_TRH", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(armCenter, halfExtent), new Vector2(armLen, stroke), col);
        outBars[baseIdx + 3] = AddBar(parent, prefix + "_TRV", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(halfExtent, armCenter), new Vector2(stroke, armLen), col);
        outBars[baseIdx + 4] = AddBar(parent, prefix + "_BLH", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-armCenter, -halfExtent), new Vector2(armLen, stroke), col);
        outBars[baseIdx + 5] = AddBar(parent, prefix + "_BLV", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-halfExtent, -armCenter), new Vector2(stroke, armLen), col);
        outBars[baseIdx + 6] = AddBar(parent, prefix + "_BRH", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(armCenter, -halfExtent), new Vector2(armLen, stroke), col);
        outBars[baseIdx + 7] = AddBar(parent, prefix + "_BRV", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(halfExtent, -armCenter), new Vector2(stroke, armLen), col);
    }

    private void UpdateSpatialHorizonAndNadir(Aircraft local, Camera cam, Transform camTf, float jam)
    {
        if (hudRootRt == null || camTf == null || pitchRungRoots == null) return;

        bool synthLive = jam < Hx42Domain.EwOpticalFallbackThreshold;
        Transform boreTf = local.cockpitViewPoint != null ? local.cockpitViewPoint : local.transform;
        float offBoresightDeg = Vector3.Angle(boreTf.forward, camTf.forward);
        float offFade = synthLive ? Mathf.SmoothStep(28f, 40f, offBoresightDeg) : 0f;

        if (offFade <= 0.01f)
        {
            for (int i = 0; i < PitchRungCount; i++)
                if (pitchRungRoots[i] != null && pitchRungRoots[i].gameObject.activeSelf)
                    pitchRungRoots[i].gameObject.SetActive(false);
            if (nadirRoot != null && nadirRoot.gameObject.activeSelf) nadirRoot.gameObject.SetActive(false);
            if (gazeReticleRoot != null && gazeReticleRoot.gameObject.activeSelf) gazeReticleRoot.gameObject.SetActive(false);
            return;
        }

        Rect canvasRect = hudRootRt.rect;
        float halfW = canvasRect.width > 10f ? canvasRect.width * 0.5f : 960f;
        float halfH = canvasRect.height > 10f ? canvasRect.height * 0.5f : 540f;
        float vFovDeg = cam != null ? cam.fieldOfView : 72f;
        float aspect = cam != null && cam.aspect > 0.1f ? cam.aspect : (halfW / halfH);
        float tanHalfV = Mathf.Max(0.15f, Mathf.Tan(0.5f * vFovDeg * Mathf.Deg2Rad));
        float tanHalfH = tanHalfV * aspect;

        Vector3 horizFwd = Vector3.ProjectOnPlane(camTf.forward, Vector3.up);
        if (horizFwd.sqrMagnitude < 1e-4f)
            horizFwd = Vector3.ProjectOnPlane(camTf.up, Vector3.up);
        if (horizFwd.sqrMagnitude < 1e-4f)
            horizFwd = Vector3.forward;
        horizFwd.Normalize();

        Vector3 localUp = camTf.InverseTransformDirection(Vector3.up);
        float horizonRollDeg = -Mathf.Atan2(localUp.x, localUp.y) * Mathf.Rad2Deg;
        Quaternion rungRot = Quaternion.Euler(0f, 0f, horizonRollDeg);

        Color rungCol = HorizonCyan;
        rungCol.a *= offFade;

        for (int i = 0; i < PitchRungCount; i++)
        {
            RectTransform rrt = pitchRungRoots[i];
            if (rrt == null) continue;
            float rad = PitchRungDegrees[i] * Mathf.Deg2Rad;
            Vector3 worldDir = horizFwd * Mathf.Cos(rad) + Vector3.up * Mathf.Sin(rad);
            Vector3 localDir = camTf.InverseTransformDirection(worldDir);
            if (localDir.z <= 0.18f)
            {
                if (rrt.gameObject.activeSelf) rrt.gameObject.SetActive(false);
                continue;
            }

            float nx = (localDir.x / localDir.z) / tanHalfH;
            float ny = (localDir.y / localDir.z) / tanHalfV;
            if (Mathf.Abs(nx) > 0.72f || Mathf.Abs(ny) > 0.74f)
            {
                if (rrt.gameObject.activeSelf) rrt.gameObject.SetActive(false);
                continue;
            }

            rrt.anchoredPosition = new Vector2(nx * halfW, ny * halfH);
            rrt.localRotation = rungRot;
            pitchRungLeftBars[i].color = rungCol;
            pitchRungRightBars[i].color = rungCol;
            pitchRungLeftTips[i].color = rungCol;
            pitchRungRightTips[i].color = rungCol;
            pitchRungLabels[i].color = rungCol;
            if (!rrt.gameObject.activeSelf) rrt.gameObject.SetActive(true);
        }

        // World Nadir (-90°) Look-Down Marker
        if (nadirRoot != null)
        {
            Vector3 localDown = camTf.InverseTransformDirection(Vector3.down);
            bool showNadir = false;
            if (localDown.z > 0.15f)
            {
                float nx = (localDown.x / localDown.z) / tanHalfH;
                float ny = (localDown.y / localDown.z) / tanHalfV;
                if (Mathf.Abs(nx) <= 0.86f && Mathf.Abs(ny) <= 0.84f)
                {
                    showNadir = true;
                    nadirRoot.anchoredPosition = new Vector2(nx * halfW, ny * halfH);
                    Color nc = NadirCyan;
                    nc.a *= offFade;
                    for (int b = 0; b < nadirBars.Length; b++)
                        if (nadirBars[b] != null) nadirBars[b].color = nc;
                    if (nadirLabel != null) nadirLabel.color = nc;
                }
            }
            if (nadirRoot.gameObject.activeSelf != showNadir)
                nadirRoot.gameObject.SetActive(showNadir);
        }

        // Off-Boresight / Floor-Lookdown Gaze Micro-Reticle & Az/El/AGL Tag
        if (gazeReticleRoot != null)
        {
            bool showGaze = offBoresightDeg >= 30f;
            if (gazeReticleRoot.gameObject.activeSelf != showGaze)
                gazeReticleRoot.gameObject.SetActive(showGaze);

            if (showGaze)
            {
                float gazeFade = Mathf.SmoothStep(30f, 40f, offBoresightDeg);
                Color gc = HorizonCyan;
                gc.a = 0.38f * gazeFade;
                for (int b = 0; b < gazeCornerBars.Length; b++)
                    if (gazeCornerBars[b] != null) gazeCornerBars[b].color = gc;

                if (gazeTelemetryLabel != null)
                {
                    Color tc = CyanAccent;
                    tc.a = 0.68f * gazeFade;
                    gazeTelemetryLabel.color = tc;

                    int elDeg = Mathf.RoundToInt(Mathf.Asin(Mathf.Clamp(camTf.forward.y, -1f, 1f)) * Mathf.Rad2Deg);
                    int hdgDeg = Mathf.RoundToInt(Mathf.Repeat(Mathf.Atan2(horizFwd.x, horizFwd.z) * Mathf.Rad2Deg, 360f)) % 360;
                    int aglM = Mathf.Max(0, Mathf.RoundToInt(local.radarAlt));
                    bool floorLook = elDeg <= -24;

                    if (elDeg != lastGazeEl || hdgDeg != lastGazeHdg || aglM != lastGazeAgl || floorLook != lastGazeFloor)
                    {
                        lastGazeEl = elDeg;
                        lastGazeHdg = hdgDeg;
                        lastGazeAgl = aglM;
                        lastGazeFloor = floorLook;
                        gazeTelemetryLabel.text = (floorLook ? "XVS FLOOR  EL " : "XVS GAZE  EL ") +
                                                  elDeg.ToString("+0;-0;0") + "°  HDG " + hdgDeg.ToString("000") +
                                                  "°  //  AGL " + aglM + "M";
                    }
                }
            }
        }
    }

    /// <summary>The gun and what its shells will do: burst in the air, punch armour, or ride the beam.</summary>
    private static string GunName(Hx42CoilgunController coil)
    {
        switch (coil != null ? coil.ActiveModeLabel : null)
        {
            case "FLAK-PN": return "GUN AIRBURST";
            case "AP-EM": return "GUN ARMOUR";
            case "BEAM-PN": return "GUN GUIDED";
            default: return "GUN";
        }
    }

    /// <summary>The one line the mod writes on the HUD: what matters while looking outside, in words a player knows.</summary>
    private void UpdateTelemetryStrip(float jam)
    {
        if (telemetryLabel == null || boundProp == null) return;

        int rounds = 0;
        if (boundAircraft != null && boundAircraft.weaponStations != null)
        {
            for (int i = 0; i < boundAircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = boundAircraft.weaponStations[i];
                if (ws != null && ws.WeaponInfo != null && ws.WeaponInfo.gun)
                    rounds += ws.Ammo;
            }
        }

        string shield = boundSystems != null && boundSystems.ShieldFiring
            ? "FIRING"
            : Mathf.RoundToInt((boundSystems != null ? boundSystems.ShieldCharge01 : 1f) * 100f) + "%";
        string stealth = boundWeapons != null && boundWeapons.ExternalPylonsLoaded ? "EXPOSED"
            : boundWeapons != null && boundWeapons.AnyBayOpen ? "BAYS OPEN" : "HIDDEN";
        bool strakes = boundSystems != null && boundSystems.StrakeClamp.Severe;

        string text = Hx42AvionicsDisplay.EngineWord(boundProp.StreamState.Mode) +
                      "   |   " + GunName(boundCoilgun) + " " + rounds +
                      "   |   LASER SHIELD " + shield +
                      "   |   STEALTH " + stealth +
                      (boundProp.HerbstActive ? "   |   POST-STALL TURN" : "") +
                      (strakes ? "   |   STRAKE DAMAGE" : "") +
                      (jam >= Hx42Domain.EwOpticalFallbackThreshold ? "   |   SCREENS ON BACKUP OPTICS"
                          : jam >= Hx42Domain.EwDegradedThreshold ? "   |   SCREENS JAMMED" : "");

        if (!string.Equals(lastTelemetryText, text, StringComparison.Ordinal))
        {
            lastTelemetryText = text;
            telemetryLabel.text = text;
        }
        telemetryLabel.color = strakes
            ? RubyThreat
            : boundProp.HerbstActive || jam >= Hx42Domain.EwDegradedThreshold
                ? AmberThreat
                : CyanAccent;
    }

    private void UpdateJammingVisuals(float jam, float now)
    {
        bool active = jam >= Hx42Domain.EwDegradedThreshold;
        if (jamBannerGo != null)
        {
            if (jamBannerGo.activeSelf != active) jamBannerGo.SetActive(active);
            if (active && jamBannerText != null)
            {
                bool fallback = jam >= Hx42Domain.EwOpticalFallbackThreshold;
                string txt = fallback
                    ? "SCREENS SATURATED: BACKUP OPTICS (" + Mathf.RoundToInt(jam * 100f) + "%)"
                    : "SCREENS JAMMED (" + Mathf.RoundToInt(jam * 100f) + "%)";
                if (!string.Equals(lastJamText, txt, StringComparison.Ordinal))
                {
                    lastJamText = txt;
                    jamBannerText.text = txt;
                }
                float pulse = 0.72f + 0.28f * Mathf.Sin(now * 14f);
                Color col = fallback ? RubyThreat : AmberThreat;
                col.a *= pulse;
                jamBannerText.color = col;
            }
        }

        if (jamBars == null) return;
        for (int i = 0; i < jamBars.Length; i++)
        {
            Image bar = jamBars[i];
            if (bar == null) continue;
            if (!active)
            {
                if (bar.gameObject.activeSelf) bar.gameObject.SetActive(false);
                continue;
            }
            float phase = Mathf.Repeat(now * (2.6f + i * 0.9f) + i * 0.37f, 1f);
            bool flash = phase < jam * 0.45f;
            if (bar.gameObject.activeSelf != flash) bar.gameObject.SetActive(flash);
            if (flash)
            {
                float yOffset = Mathf.Sin(now * 17f + i * 3.1f) * 260f;
                bar.rectTransform.anchoredPosition = new Vector2(0f, yOffset);
                Color c = (i % 2 == 0) ? RubyThreat : CyanAccent;
                c.a = Mathf.Clamp01(jam * 0.34f);
                bar.color = c;
            }
        }
    }

    private void AcquireEodasTargets(Aircraft local, Transform camTf, float jam)
    {
        trackedCount = 0;
        if (camTf == null || jam >= Hx42Domain.EwOpticalFallbackThreshold) return;

        FactionHQ hq = local.NetworkHQ;
        if (hq == null) return;

        targetBuffer.Clear();
        hq.GetTargetsWithinRange(targetBuffer, local.transform, EodasRangeM, false);

        Vector3 camPos = camTf.position;
        for (int i = 0; i < targetBuffer.Count && trackedCount < ThreatPoolSize; i++)
        {
            TrackingInfo info = targetBuffer[i];
            if (info == null || !info.TryGetUnit(out Unit unit) || unit == null || unit == local || unit.disabled)
                continue;
            if (unit.NetworkHQ == hq) continue;

            bool isMissile = unit is Missile;
            bool isAir = unit is Aircraft;
            if (!isMissile && !isAir) continue;

            float distSq = (unit.transform.position - camPos).sqrMagnitude;
            if (distSq < 225f || distSq > EodasRangeM * EodasRangeM) continue;

            trackedUnits[trackedCount] = unit;
            trackedIsMissile[trackedCount] = isMissile;
            trackedCount++;
        }
    }

    private void ProjectEodasTargets(Aircraft local, Camera cam, Transform camTf, float jam)
    {
        if (threatRoots == null || camTf == null || hudRootRt == null) return;
        int used = 0;

        if (jam < Hx42Domain.EwOpticalFallbackThreshold && trackedCount > 0)
        {
            Rect canvasRect = hudRootRt.rect;
            float halfW = canvasRect.width > 10f ? canvasRect.width * 0.5f : 960f;
            float halfH = canvasRect.height > 10f ? canvasRect.height * 0.5f : 540f;
            float vFovDeg = cam != null ? cam.fieldOfView : 72f;
            float aspect = cam != null && cam.aspect > 0.1f ? cam.aspect : (halfW / halfH);
            float tanHalfV = Mathf.Max(0.15f, Mathf.Tan(0.5f * vFovDeg * Mathf.Deg2Rad));
            float tanHalfH = tanHalfV * aspect;

            Vector3 camPos = camTf.position;
            Vector3 noseFwd = local.transform.forward;

            for (int i = 0; i < trackedCount && used < ThreatPoolSize; i++)
            {
                Unit unit = trackedUnits[i];
                if (unit == null || unit.disabled) continue;

                Vector3 toTarget = unit.transform.position - camPos;
                float distM = toTarget.magnitude;
                if (distM < 15f || distM > EodasRangeM) continue;

                Vector3 worldDir = toTarget / distM;
                // Avoid double-boxing right inside the forward boresight cone where native CombatHUD draws its own target diamond.
                if (Vector3.Dot(worldDir, noseFwd) > 0.995f && Vector3.Dot(camTf.forward, noseFwd) > 0.985f)
                    continue;

                Vector3 localDir = camTf.InverseTransformDirection(worldDir);
                bool inFrustum = false;
                Vector2 screenPos;
                if (localDir.z > 0.12f)
                {
                    float nx = (localDir.x / localDir.z) / tanHalfH;
                    float ny = (localDir.y / localDir.z) / tanHalfV;
                    if (Mathf.Abs(nx) <= 0.88f && Mathf.Abs(ny) <= 0.82f)
                    {
                        inFrustum = true;
                        screenPos = new Vector2(nx * halfW, ny * halfH);
                    }
                    else
                    {
                        Vector2 radial = new Vector2(localDir.x, localDir.y);
                        if (radial.sqrMagnitude < 1e-4f) radial = new Vector2(0f, -1f);
                        radial.Normalize();
                        screenPos = new Vector2(radial.x * (halfW * 0.78f), radial.y * (halfH * 0.75f));
                    }
                }
                else
                {
                    Vector2 radial = new Vector2(localDir.x, localDir.y);
                    if (radial.sqrMagnitude < 1e-4f) radial = new Vector2(0f, -1f);
                    radial.Normalize();
                    screenPos = new Vector2(radial.x * (halfW * 0.78f), radial.y * (halfH * 0.75f));
                }

                threatRoots[used].anchoredPosition = screenPos;

                bool isMissile = trackedIsMissile[i];
                Color c = (isMissile || distM < 5500f) ? RubyThreat : AmberThreat;
                if (threatMarkers[used] != null)
                {
                    if (threatMarkers[used].gameObject.activeSelf == inFrustum)
                        threatMarkers[used].gameObject.SetActive(!inFrustum);
                    if (!inFrustum) threatMarkers[used].color = c;
                }
                if (threatBoxRoots[used] != null)
                {
                    if (threatBoxRoots[used].activeSelf != inFrustum)
                        threatBoxRoots[used].SetActive(inFrustum);
                    if (inFrustum)
                    {
                        int baseIdx = used * ThreatBoxBarsPerSlot;
                        for (int b = 0; b < ThreatBoxBarsPerSlot; b++)
                            if (threatBoxBars[baseIdx + b] != null) threatBoxBars[baseIdx + b].color = c;
                    }
                }

                threatLabels[used].color = c;
                int distKm = Mathf.Max(1, Mathf.RoundToInt(distM * 0.001f));
                if (lastThreatKm[used] != distKm || lastThreatMissile[used] != isMissile)
                {
                    lastThreatKm[used] = distKm;
                    lastThreatMissile[used] = isMissile;
                    threatLabels[used].text = isMissile ? "MSL " + distKm + "K" : "AIR " + distKm + "K";
                }

                if (!threatRoots[used].gameObject.activeSelf) threatRoots[used].gameObject.SetActive(true);
                used++;
            }
        }

        for (int i = used; i < ThreatPoolSize; i++)
        {
            if (threatRoots[i] != null && threatRoots[i].gameObject.activeSelf)
                threatRoots[i].gameObject.SetActive(false);
        }
    }

    private bool IsHudVisible()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud != cachedHud)
        {
            cachedHud = hud;
            cachedHudCanvas = hud != null ? hud.GetComponentInParent<Canvas>(true) : null;
            cachedHudGroup = hud != null ? hud.GetComponent<CanvasGroup>() : null;
        }
        if (hud == null || !hud.gameObject.activeInHierarchy || !hud.enabled) return false;
        if (cachedHudCanvas != null && !cachedHudCanvas.enabled) return false;
        if (cachedHudGroup != null && cachedHudGroup.alpha <= 0.05f) return false;
        return true;
    }

    private static Image AddBar(
        RectTransform parent,
        string name,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 anchoredPos,
        Vector2 sizeDelta,
        Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = sizeDelta;
        Image img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static TextMeshProUGUI CreateLabel(
        TMP_FontAsset font,
        string name,
        RectTransform parent,
        Vector2 anchoredPos,
        Vector2 sizeDelta,
        float fontSize,
        Color color,
        TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = sizeDelta;
        TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.raycastTarget = false;
        tmp.text = string.Empty;
        return tmp;
    }
}
