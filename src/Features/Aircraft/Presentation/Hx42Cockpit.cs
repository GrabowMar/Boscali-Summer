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
                    srcMr.name.EndsWith("_Collider", StringComparison.Ordinal) ||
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
                r.name.EndsWith("_Collider", StringComparison.Ordinal) ||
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
                r.name.EndsWith("_Collider", StringComparison.Ordinal) ||
                r.name.EndsWith("_Hitbox", StringComparison.Ordinal) ||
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

        // Also include procedural nose-gear landing lamp & near-field fuselage fracture stumps so 360° × 270° floor look-down stays 100% pure.
        Renderer[] allRenderers = aircraft.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < allRenderers.Length; i++)
        {
            Renderer r = allRenderers[i];
            if (r == null) continue;
            if (r.name == "Hx42Lamp_Landing")
                TryAddExterior(r, isGearStrutOrWheel: false);
            else if (r.name.StartsWith("Break_", StringComparison.Ordinal) && ShouldHideFractureIn1P(r.name))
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
    // the stock hand bone is the wrist: a hand's breadth behind the palm and a little above it (CockpitPilotRig.PalmOffset)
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
            if (!p.ejected && p.transform.IsChildOf(aircraft.transform)) anySeated = true;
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
/// Full AAA 3-screen world-space `AircraftCockpitUiKit` floating low-profile glass avionics suite for HX-42 «Lingfeng» Block IV:
///  - `CenterSysDisplay`: Panoramic COFFIN XVS-8K synoptic (`HERBST 95°` / `FBW 44° // 12.5G` pill, Mach/AoA, VLO RCS, Strake health, EW link) + `AircraftBootSequence` wireframe scan
///  - `LeftSysDisplay`: WS-24C 3-Stream propulsion ribbons, 3D TVC pitch/yaw arc gauge, fuel, gear &amp; active strake louvers
///  - `RightSysDisplay`: 10+4 internal/external bay status matrix, twin `EM-42 35MM` guided coilgun ammo/mode/flak readout (`360`), live `AnimatedRadarSweep` EODAS 360° &amp; flares
///  - `Cockpit_Clock`: Live digital `HH:MM:SS` chronometer (with dim battery-standby readout when cold)
///  - `EmiGlitchOverlay` across all 3 screens triggered on cockpit combat hit AND EW-25 / CBU-94 jamming bursts!
/// </summary>
internal sealed class Hx42AvionicsDisplay : MonoBehaviour
{
    private const float CenterCanvasW = 768f;
    private const float CenterCanvasH = 328f;
    private const float CenterWorldW = 0.380f;   // fills the 0.400 m glass to its titanium lip, same aspect

    private const float SideCanvasW = 384f;
    private const float SideCanvasH = 344f;
    private const float SideWorldW = 0.146f;
    private const float ColdStandbyAlpha = 0.32f;

    private static readonly string[] CenterSoftkeys = { "XVS", "STEALTH", "HERBST", "EW" };
    private static readonly string[] LeftSoftkeys = { "3-STRM", "TVC", "FUEL", "GEAR" };
    private static readonly string[] RightSoftkeys = { "BAYS", "EM42", "EODAS", "CMDS" };
    private static readonly string[] PercentCache = BuildPercentCache();

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer visibilityProbe;
    [SerializeField] private Hx42CockpitNightLights nightLights;
    [SerializeField] private Hx42CoffinController coffinController;
    [SerializeField] private Transform centerHost;
    [SerializeField] private Transform leftHost;
    [SerializeField] private Transform rightHost;
    [SerializeField] private TextMeshPro clockReadout;
    [SerializeField] private int cockpitLayer;

    private Hx42Propulsion propulsion;
    private Hx42Systems systems;
    private Hx42WeaponState weaponState;
    private Hx42CoilgunController coilgun;
    private CockpitThemePalette palette;

    // Center Panoramic XVS-8K Synoptic Canvas
    private Canvas centerCanvas;
    private CanvasGroup centerLiveGroup;
    private CockpitShellView centerShell;
    private Image herbstPillBg;
    private TextMeshProUGUI herbstPillText;
    private TextMeshProUGUI machVal;
    private TextMeshProUGUI aoaVal;
    private TextMeshProUGUI finVal;
    private AnimatedBarGauge louverBar;
    private TextMeshProUGUI rcsVal;
    private Image bayPillBg;
    private TextMeshProUGUI bayPillText;
    private TextMeshProUGUI strakeVal;
    private TextMeshProUGUI aglVal;
    private TextMeshProUGUI ewLinkVal;
    private AnimatedBarGauge ewJamBar;
    private AlertPulseDriver centerAlert;
    private EmiGlitchOverlay centerGlitch;
    private AircraftBootSequence centerBoot;

    // Left WS-24C Propulsion & 3D TVC Canvas
    private Canvas leftCanvas;
    private CanvasGroup leftLiveGroup;
    private CockpitShellView leftShell;
    private AnimatedBarGauge engBarL;
    private AnimatedBarGauge engBarR;
    private TextMeshProUGUI engPctL;
    private TextMeshProUGUI engPctR;
    private Image streamPillBg;
    private TextMeshProUGUI streamPillText;
    private AnimatedArcGauge tvcArc;
    private TextMeshProUGUI tvcVal;
    private TextMeshProUGUI fuelVal;
    private TextMeshProUGUI gearVal;
    private AlertPulseDriver leftAlert;
    private EmiGlitchOverlay leftGlitch;
    private AircraftBootSequence leftBoot;

    // Right SMS Bays, EM-42 35MM Coilgun & EODAS 360° Canvas
    private Canvas rightCanvas;
    private CanvasGroup rightLiveGroup;
    private CockpitShellView rightShell;
    private readonly Image[] bayCellFills = new Image[10];
    private TextMeshProUGUI gunHdrLabel;
    private AnimatedBarGauge cannonBar;
    private TextMeshProUGUI cannonVal;
    private TextMeshProUGUI coilModeVal;
    private AnimatedRadarSweep eodasSweep;
    private TextMeshProUGUI flareVal;
    private Image smsPillBg;
    private TextMeshProUGUI smsPillText;
    private AlertPulseDriver rightAlert;
    private EmiGlitchOverlay rightGlitch;
    private AircraftBootSequence rightBoot;

    private bool uiBuilt;
    private bool lastPowered;
    private bool lastVisible;
    private bool lastCoilShutterActive;
    private float nextRefresh;
    private float faultClearTimer;
    private float nextJamGlitchTime;
    private int shownSecond = -1;
    private int prevEngL = -1;
    private int prevEngR = -1;
    private int prevFuel = -1;
    private int prevAgl = -1;
    private int prevCannon = -1;
    private int prevFlares = -1;
    private string prevHerbstTag;
    private string prevStreamTag;
    private string prevBayTag;
    private string prevFinTag;
    private string prevGearTag;
    private string prevEwTag;
    private string prevStrakeTag;
    private string prevMachTag;
    private string prevAoaTag;
    private string prevRcsTag;
    private string prevTvcTag;
    private string prevGunHdrTag;
    private string prevCoilModeTag;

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

        if (nodes.TryGetValue("Cockpit_Clock", out Transform clock) && clock != null)
        {
            Transform host = CreatePanelHost("HX42Clock", clock, aircraft.transform, layer, 0.0048f, ctrl.centerHost);
            ctrl.clockReadout = CreateClockText("HX42ClockText", host, 0.00135f, layer);
            if (clock.TryGetComponent(out MeshFilter cmf) && cmf != null) cmf.sharedMesh = null;
        }
    }

    private static Transform CreatePanelHost(string name, Transform panel, Transform aircraftRoot, int layer,
        float normalOffset, Transform parallel = null)
    {
        var host = new GameObject(name) { layer = layer };
        host.transform.SetParent(panel, false);
        MeshFilter mf = panel.GetComponent<MeshFilter>();
        Mesh mesh = mf != null ? mf.sharedMesh : null;
        Vector3[] normals = mesh != null && mesh.isReadable ? mesh.normals : null;
        Vector3 dirToPilot = normals != null && normals.Length > 0 ? panel.TransformDirection(normals[0]) :
            parallel != null ? -parallel.forward : -panel.forward;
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

    private static TextMeshPro CreateClockText(string name, Transform host, float scale, int layer)
    {
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (font == null) font = TMP_Settings.defaultFontAsset;
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro)) { layer = layer };
        TextMeshPro tmp = go.GetComponent<TextMeshPro>();
        tmp.rectTransform.SetParent(host, false);
        tmp.rectTransform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        tmp.rectTransform.localScale = Vector3.one * scale;
        tmp.rectTransform.sizeDelta = new Vector2(56f, 16f);
        if (font != null) tmp.font = font;
        tmp.fontSize = 12.5f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.isOrthographic = true;
        tmp.richText = false;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = new Color(0.24f, 0.92f, 1.0f);
        tmp.text = "00:00:00";
        tmp.renderer.shadowCastingMode = ShadowCastingMode.Off;
        return tmp;
    }

    private void Start()
    {
        if (aircraft == null) return;
        propulsion = aircraft.GetComponent<Hx42Propulsion>();
        systems = aircraft.GetComponent<Hx42Systems>();
        weaponState = aircraft.GetComponent<Hx42WeaponState>();
        coilgun = aircraft.GetComponent<Hx42CoilgunController>();

        if (cockpitPart != null)
            cockpitPart.onApplyDamage += OnCockpitDamage;

        if (Application.isBatchMode || GameManager.IsHeadless) return;

        palette = CockpitThemePalette.Resolve(CockpitThemePreset.NightjarStealth);
        if (clockReadout != null) clockReadout.color = palette.Primary;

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
        if (centerBoot != null && lastPowered) centerBoot.TriggerFault(severity);
        if (leftBoot != null && lastPowered) leftBoot.TriggerFault(severity);
        if (rightBoot != null && lastPowered) rightBoot.TriggerFault(severity);
    }

    private void BuildLiveUi()
    {
        CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.NightjarStealth);
        if (centerHost != null) BuildCenterDisplay(in spec);
        if (leftHost != null) BuildLeftDisplay(in spec);
        if (rightHost != null) BuildRightDisplay(in spec);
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
        centerCanvas = CreateWorldCanvas("HX42CenterCanvas", centerHost, CenterCanvasW, CenterCanvasH, CenterWorldW, out RectTransform rootRt);
        centerShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "HX42CenterShell", CenterCanvasW, CenterCanvasH, in spec,
            pageTitle: "COFFIN XVS-8K // NEURAL", callsign: "HX-42", softkeys: CenterSoftkeys, railFraction: 0f);
        centerShell.SetSoftkey(0, CenterSoftkeys[0], active: true);
        centerShell.SetHeaderStatus("XVS LIVE", AlertSeverity.Nominal);

        RectTransform content = centerShell.Content;
        centerLiveGroup = content.gameObject.AddComponent<CanvasGroup>();
        centerLiveGroup.interactable = false;
        centerLiveGroup.blocksRaycasts = false;
        float cw = centerShell.Layout.Content.W;
        float ch = centerShell.Layout.Content.H;
        float gap = 10f;
        float colW = (cw - gap * 2f) / 3f;

        // Card 1 (Left): Flight Envelope, HERBST 95° / FBW 44° // 12.5G Pill, Mach/AoA & Active Strake Louvers
        AvFrame fcsCard = MakeCard(content, "FcsCard", 0f, 0f, colW, ch);
        TextMeshProUGUI fcsHdr = AircraftCockpitUiKit.MakeLabel(fcsCard.rectTransform, "FcsHdr", AvTextRole.Micro, "FLIGHT / HERBST FBW", palette.Dim);
        AvLay.Place(fcsHdr.rectTransform, 10f, 6f, colW - 20f, 16f);
        herbstPillBg = MakePill(fcsCard.rectTransform, "HerbstPill", 10f, 28f, colW - 20f, 34f, palette.Primary, out herbstPillText, "FBW 44° // 12.5G", palette.Ground);

        float half1 = (colW - 28f) * 0.5f;
        machVal = MakeStatCell(fcsCard.rectTransform, "MachCell", 10f, 70f, half1, 56f, "MACH", "0.00");
        aoaVal = MakeStatCell(fcsCard.rectTransform, "AoaCell", 18f + half1, 70f, half1, 56f, "AOA", "0°");
        finVal = MakeStatCell(fcsCard.rectTransform, "FinCell", 10f, 134f, half1, 54f, "V-FIN", "FOLD");

        TextMeshProUGUI lvrLbl = AircraftCockpitUiKit.MakeLabel(fcsCard.rectTransform, "LvrLbl", AvTextRole.Micro, "LOUVERS", palette.Dim);
        AvLay.Place(lvrLbl.rectTransform, 18f + half1, 136f, half1, 16f);
        louverBar = AnimatedBarGauge.Create(fcsCard.rectTransform, "LouverBar", in palette, thrustRibbon: false);
        louverBar.Segments = 8;
        louverBar.WarningStart01 = 0.70f;
        louverBar.DangerStart01 = 1.01f;
        AvLay.Place(louverBar.rectTransform, 18f + half1, 158f, half1, 22f);

        // Card 2 (Center): VLO Stealth RCS, Internal/Beast Mode & Strake Aeroelastic Integrity
        AvFrame vloCard = MakeCard(content, "VloCard", colW + gap, 0f, colW, ch);
        TextMeshProUGUI vloHdr = AircraftCockpitUiKit.MakeLabel(vloCard.rectTransform, "VloHdr", AvTextRole.Micro, "SIGNATURE / VLO RCS", palette.Dim);
        AvLay.Place(vloHdr.rectTransform, 10f, 6f, colW - 20f, 16f);
        bayPillBg = MakePill(vloCard.rectTransform, "BayPill", 10f, 28f, colW - 20f, 34f, palette.Ready, out bayPillText, "VLO CLEAN", palette.Ground);

        rcsVal = MakeStatCell(vloCard.rectTransform, "RcsCell", 10f, 70f, colW - 20f, 56f, "LIVE RCS (M²)", "0.0008");
        strakeVal = MakeStatCell(vloCard.rectTransform, "StrakeCell", 10f, 134f, half1, 54f, "STRAKE", "NOMINAL");
        aglVal = MakeStatCell(vloCard.rectTransform, "AglCell", 18f + half1, 134f, half1, 54f, "AGL M", "0");

        // Card 3 (Right): COFFIN XVS-8K Optical Bus & EW-25 Interference Monitor
        AvFrame ewCard = MakeCard(content, "EwCard", (colW + gap) * 2f, 0f, colW, ch);
        TextMeshProUGUI ewHdr = AircraftCockpitUiKit.MakeLabel(ewCard.rectTransform, "EwHdr", AvTextRole.Micro, "COFFIN XVS-8K // EW", palette.Dim);
        AvLay.Place(ewHdr.rectTransform, 10f, 6f, colW - 20f, 16f);
        ewLinkVal = MakeStatCell(ewCard.rectTransform, "EwLinkCell", 10f, 28f, colW - 20f, 66f, "DOME FEED", "LINK NOMINAL");

        TextMeshProUGUI jamLbl = AircraftCockpitUiKit.MakeLabel(ewCard.rectTransform, "JamLbl", AvTextRole.Micro, "EW JAMMING FLOOR", palette.Dim);
        AvLay.Place(jamLbl.rectTransform, 10f, 106f, colW - 20f, 16f);
        ewJamBar = AnimatedBarGauge.Create(ewCard.rectTransform, "EwJamBar", in palette, thrustRibbon: false);
        ewJamBar.Segments = 10;
        ewJamBar.WarningStart01 = 0.28f;
        ewJamBar.DangerStart01 = 0.65f;
        AvLay.Place(ewJamBar.rectTransform, 10f, 128f, colW - 20f, 24f);

        TextMeshProUGUI latLbl = AircraftCockpitUiKit.MakeLabel(ewCard.rectTransform, "LatLbl", AvTextRole.Micro, "EODAS 6-APERT // 0.3MS", palette.Primary, TextAlignmentOptions.Center);
        AvLay.Place(latLbl.rectTransform, 10f, 164f, colW - 20f, 20f);

        centerAlert = new AlertPulseDriver(centerShell.Ground, null, in palette);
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

    private void BuildLeftDisplay(in CockpitThemeSpec spec)
    {
        leftCanvas = CreateWorldCanvas("HX42LeftCanvas", leftHost, SideCanvasW, SideCanvasH, SideWorldW, out RectTransform rootRt);
        leftShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "HX42LeftShell", SideCanvasW, SideCanvasH, in spec,
            pageTitle: "WS-24C // TVC", callsign: "PROP", softkeys: LeftSoftkeys, railFraction: 0f);
        leftShell.SetSoftkey(0, LeftSoftkeys[0], active: true);
        leftShell.SetHeaderStatus("3-STRM", AlertSeverity.Nominal);

        RectTransform content = leftShell.Content;
        leftLiveGroup = content.gameObject.AddComponent<CanvasGroup>();
        leftLiveGroup.interactable = false;
        leftLiveGroup.blocksRaycasts = false;
        float cw = leftShell.Layout.Content.W;
        float ch = leftShell.Layout.Content.H;

        AvFrame topCard = MakeCard(content, "PropTopCard", 0f, 0f, cw, 132f);
        float pad = 10f;
        float innerW = cw - pad * 2f;

        TextMeshProUGUI lLbl = AircraftCockpitUiKit.MakeLabel(topCard.rectTransform, "EngLblL", AvTextRole.Micro, "WS-24C L", palette.Dim);
        AvLay.Place(lLbl.rectTransform, pad, 6f, 80f, 16f);
        engPctL = AircraftCockpitUiKit.MakeLabel(topCard.rectTransform, "EngPctL", AvTextRole.DataStrong, "0%", palette.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Place(engPctL.rectTransform, cw - pad - 56f, 6f, 56f, 16f);
        engBarL = AnimatedBarGauge.Create(topCard.rectTransform, "EngBarL", in palette, thrustRibbon: true);
        engBarL.WarningStart01 = 0.80f;
        engBarL.DangerStart01 = 0.92f;
        AvLay.Place(engBarL.rectTransform, pad, 24f, innerW, 20f);

        TextMeshProUGUI rLbl = AircraftCockpitUiKit.MakeLabel(topCard.rectTransform, "EngLblR", AvTextRole.Micro, "WS-24C R", palette.Dim);
        AvLay.Place(rLbl.rectTransform, pad, 50f, 80f, 16f);
        engPctR = AircraftCockpitUiKit.MakeLabel(topCard.rectTransform, "EngPctR", AvTextRole.DataStrong, "0%", palette.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Place(engPctR.rectTransform, cw - pad - 56f, 50f, 56f, 16f);
        engBarR = AnimatedBarGauge.Create(topCard.rectTransform, "EngBarR", in palette, thrustRibbon: true);
        engBarR.WarningStart01 = 0.80f;
        engBarR.DangerStart01 = 0.92f;
        AvLay.Place(engBarR.rectTransform, pad, 68f, innerW, 20f);

        streamPillBg = MakePill(topCard.rectTransform, "StreamPill", pad, 96f, innerW, 28f, palette.Primary, out streamPillText, "3-STRM ECO", palette.Ground);

        float botY = 140f;
        float botH = ch - botY;
        float leftW = 176f;
        AvFrame tvcCard = MakeCard(content, "TvcCard", 0f, botY, leftW, botH);
        TextMeshProUGUI tvcHdr = AircraftCockpitUiKit.MakeLabel(tvcCard.rectTransform, "TvcHdr", AvTextRole.Micro, "3D TVC VECT", palette.Dim, TextAlignmentOptions.Center);
        AvLay.Place(tvcHdr.rectTransform, 6f, 6f, leftW - 12f, 16f);
        tvcArc = AnimatedArcGauge.Create(tvcCard.rectTransform, "TvcArc", in palette);
        tvcArc.StartAngleDeg = 215f;
        tvcArc.SweepAngleDeg = 110f;
        tvcArc.Thickness = 9f;
        tvcArc.WarningStart01 = 0.65f;
        tvcArc.DangerStart01 = 0.88f;
        float arcSz = Mathf.Min(leftW - 28f, botH - 46f);
        AvLay.Place(tvcArc.rectTransform, (leftW - arcSz) * 0.5f, 24f, arcSz, arcSz);
        tvcVal = AircraftCockpitUiKit.MakeLabel(tvcCard.rectTransform, "TvcVal", AvTextRole.DataStrong, "0/0°", palette.Ink, TextAlignmentOptions.Center);
        AvLay.Place(tvcVal.rectTransform, 6f, botH - 28f, leftW - 12f, 22f);

        float rx = leftW + 8f;
        float rw = cw - rx;
        AvFrame utilCard = MakeCard(content, "UtilCard", rx, botY, rw, botH);
        float cellH = (botH - 22f) * 0.5f;
        fuelVal = MakeStatCell(utilCard.rectTransform, "FuelCell", 8f, 8f, rw - 16f, cellH, "INT FUEL", "100%");
        gearVal = MakeStatCell(utilCard.rectTransform, "GearCell", 8f, 14f + cellH, rw - 16f, cellH, "LDG GEAR", "DOWN");

        leftAlert = new AlertPulseDriver(leftShell.Ground, null, in palette);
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

    private void BuildRightDisplay(in CockpitThemeSpec spec)
    {
        rightCanvas = CreateWorldCanvas("HX42RightCanvas", rightHost, SideCanvasW, SideCanvasH, SideWorldW, out RectTransform rootRt);
        rightShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "HX42RightShell", SideCanvasW, SideCanvasH, in spec,
            pageTitle: "SMS // EODAS", callsign: "STORES", softkeys: RightSoftkeys, railFraction: 0f);
        rightShell.SetSoftkey(0, RightSoftkeys[0], active: true);
        rightShell.SetHeaderStatus("ARMED", AlertSeverity.Nominal);

        RectTransform content = rightShell.Content;
        rightLiveGroup = content.gameObject.AddComponent<CanvasGroup>();
        rightLiveGroup.interactable = false;
        rightLiveGroup.blocksRaycasts = false;
        float cw = rightShell.Layout.Content.W;
        float ch = rightShell.Layout.Content.H;

        // Top card: 10 internal bay cells (6 BVR main + 4 lateral IR) + 30mm ETC bar
        AvFrame smsCard = MakeCard(content, "SmsCard", 0f, 0f, cw, 134f);
        TextMeshProUGUI smsHdr = AircraftCockpitUiKit.MakeLabel(smsCard.rectTransform, "SmsHdr", AvTextRole.Micro, "INTERNAL BAYS // 6+4", palette.Dim);
        AvLay.Place(smsHdr.rectTransform, 10f, 6f, cw - 20f, 16f);

        const int cols = 5;
        float gap = 5f;
        float cellW = (cw - 20f - gap * (cols - 1)) / cols;
        float cellH = 24f;
        string[] tags = { "M1", "M2", "M3", "M4", "M5", "M6", "L1", "L2", "R1", "R2" };
        for (int i = 0; i < 10; i++)
        {
            int col = i % cols;
            int row = i / cols;
            float cx = 10f + col * (cellW + gap);
            float cy = 26f + row * (cellH + gap);
            AvFrame cell = AvFrame.Add(smsCard.rectTransform, "BayCell_" + tags[i], default);
            cell.TacticalCut = 3f;
            cell.Stroke = 1f;
            cell.Paint(palette.Ground, palette.Hairline);
            AvLay.Place(cell.rectTransform, cx, cy, cellW, cellH);

            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            fillGo.transform.SetParent(cell.rectTransform, false);
            Image fill = fillGo.GetComponent<Image>();
            fill.color = palette.Ready;
            fill.raycastTarget = false;
            AvLay.Place(fill.rectTransform, 3f, cellH - 7f, cellW - 6f, 4f);
            bayCellFills[i] = fill;

            TextMeshProUGUI tag = AircraftCockpitUiKit.MakeLabel(cell.rectTransform, "Tag", AvTextRole.Micro, tags[i], palette.Ink, TextAlignmentOptions.Center);
            AvLay.Place(tag.rectTransform, 2f, 2f, cellW - 4f, 14f);
        }

        gunHdrLabel = AircraftCockpitUiKit.MakeLabel(smsCard.rectTransform, "GunHdr", AvTextRole.Micro, "EM-42 35MM", palette.Dim);
        AvLay.Place(gunHdrLabel.rectTransform, 10f, 88f, 172f, 16f);
        cannonVal = AircraftCockpitUiKit.MakeLabel(smsCard.rectTransform, "GunVal", AvTextRole.DataStrong, "360", palette.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Place(cannonVal.rectTransform, cw - 76f, 88f, 66f, 16f);
        cannonBar = AnimatedBarGauge.Create(smsCard.rectTransform, "CannonBar", in palette, thrustRibbon: false);
        cannonBar.Segments = 10;
        cannonBar.WarningStart01 = 0.99f;
        cannonBar.DangerStart01 = 1.01f;
        cannonBar.FillColor = palette.Primary;
        AvLay.Place(cannonBar.rectTransform, 10f, 106f, cw - 20f, 18f);

        // Bottom card: EODAS 360° live radar sweep + EM-42 guidance/flak telemetry + CMDS flares + SMS status pill
        float botY = 142f;
        float botH = ch - botY;
        AvFrame eodasCard = MakeCard(content, "EodasCard", 0f, botY, cw, botH);
        float sweepSz = Mathf.Min(138f, botH - 18f);
        eodasSweep = AnimatedRadarSweep.Create(eodasCard.rectTransform, "EodasSweep", in palette, 0.55f);
        AvLay.Place(eodasSweep.rectTransform, 10f, (botH - sweepSz) * 0.5f, sweepSz, sweepSz);

        float rx = sweepSz + 18f;
        float rw = cw - rx - 10f;
        coilModeVal = MakeStatCell(eodasCard.rectTransform, "CoilModeCell", rx, 6f, rw, 44f, "EM-42 TEMPEST", "FLAK-PN");
        flareVal = MakeStatCell(eodasCard.rectTransform, "FlareCell", rx, 54f, rw, 44f, "CMDS FLARES", "96");
        smsPillBg = MakePill(eodasCard.rectTransform, "SmsPill", rx, botH - 34f, rw, 26f, palette.Ready, out smsPillText, "SYS READY", palette.Ground);

        rightAlert = new AlertPulseDriver(rightShell.Ground, null, in palette);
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

    private AvFrame MakeCard(RectTransform parent, string name, float x, float y, float w, float h)
    {
        AvFrame card = AvFrame.Add(parent, name, default);
        card.TacticalCut = 6f;
        card.Stroke = 1f;
        card.Paint(palette.Surface, palette.Hairline);
        AvLay.Place(card.rectTransform, x, y, w, h);
        return card;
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
        label.fontStyle = FontStyles.Bold;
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
        AvLay.Place(val.rectTransform, 8f, h - 24f, w - 16f, 20f);
        return val;
    }

    private void SetCanvasesVisible(bool visible)
    {
        if (centerCanvas != null && centerCanvas.enabled != visible) centerCanvas.enabled = visible;
        if (leftCanvas != null && leftCanvas.enabled != visible) leftCanvas.enabled = visible;
        if (rightCanvas != null && rightCanvas.enabled != visible) rightCanvas.enabled = visible;
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        if (!GameManager.IsLocalAircraft(aircraft))
        {
            if (clockReadout != null && clockReadout.enabled) clockReadout.enabled = false;
            if (uiBuilt && lastVisible)
            {
                lastVisible = false;
                SetCanvasesVisible(false);
            }
            return;
        }
        if (!uiBuilt && !Application.isBatchMode && !GameManager.IsHeadless)
            EnsureUiBuilt();

        bool visible = visibilityProbe != null && visibilityProbe.enabled && visibilityProbe.gameObject.activeInHierarchy;
        bool intact = cockpitPart != null && !aircraft.disabled && !cockpitPart.IsDetached();
        bool powered = intact && aircraft.Ignition;
        float dt = Time.unscaledDeltaTime;

        if (clockReadout != null)
        {
            bool showClock = visible && intact;
            if (clockReadout.enabled != showClock) clockReadout.enabled = showClock;
            if (showClock)
            {
                Color cc = palette.Primary.a > 0f ? palette.Primary : new Color(0.24f, 0.92f, 1.0f, 1f);
                cc.a = powered ? 1f : 0.38f;
                clockReadout.color = cc;
                UpdateClock();
            }
        }

        if (!uiBuilt) return;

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

        float jam = coffinController != null ? coffinController.JammingIntensity : (systems != null ? systems.Jam01 : 0f);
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

        if (centerShell != null) centerShell.StepAmbient(dt);
        if (leftShell != null) leftShell.StepAmbient(dt);
        if (rightShell != null) rightShell.StepAmbient(dt);
        if (centerGlitch != null) centerGlitch.Step(dt);
        if (leftGlitch != null) leftGlitch.Step(dt);
        if (rightGlitch != null) rightGlitch.Step(dt);
        if (centerAlert != null) centerAlert.Step(dt);
        if (leftAlert != null) leftAlert.Step(dt);
        if (rightAlert != null) rightAlert.Step(dt);
        if (eodasSweep != null && powered) eodasSweep.Step(dt);

        // Step spring-damped gauges every rendered frame for crisp 60+ fps needle/ribbon motion.
        ControlInputs frameInp = aircraft.GetInputs();
        float thrNow = powered && frameInp != null ? Mathf.Clamp01(frameInp.throttle) : 0f;
        if (engBarL != null) engBarL.Step(thrNow, dt);
        if (engBarR != null) engBarR.Step(thrNow, dt);
        if (ewJamBar != null) ewJamBar.Step(jam, dt);
        if (propulsion != null)
        {
            if (louverBar != null) louverBar.Step(propulsion.VaneOpen01, dt);
            if (tvcArc != null)
            {
                float mag01 = Mathf.Clamp01(Mathf.Max(
                    Mathf.Abs(propulsion.TvcPitchDeg) / Hx42Domain.TvcMaxPitchDeg,
                    Mathf.Abs(propulsion.TvcYawDeg) / Hx42Domain.TvcMaxYawDeg));
                tvcArc.Step(mag01, dt);
            }
        }
        if (cannonBar != null && prevCannon >= 0)
            cannonBar.Step(Mathf.Clamp01(prevCannon / (float)Hx42Domain.CannonAmmoRounds), dt);

        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + 0.08f;

        RefreshTelemetry(powered);
    }

    private void UpdateClock()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float hours = level != null ? Mathf.Repeat(level.timeOfDay, 24f) : Mathf.Repeat(Time.time / 3600f, 24f);
        int totalSec = Mathf.FloorToInt(hours * 3600f);
        if (totalSec == shownSecond) return;
        shownSecond = totalSec;
        int hh = (totalSec / 3600) % 24;
        int mm = (totalSec / 60) % 60;
        int ss = totalSec % 60;
        clockReadout.text = hh.ToString("00") + ":" + mm.ToString("00") + ":" + ss.ToString("00");
    }

    private void RefreshTelemetry(bool powered)
    {
        if (coilgun == null) coilgun = aircraft.GetComponent<Hx42CoilgunController>();

        // 1) Center Synoptic: HERBST 95° / DBD-AFC // 12.5G / FBW 44° // 12.5G, Mach, AoA, Ventral Fin, Louvers, RCS, Strake, EW & SHiELD 150KW
        if (propulsion != null)
        {
            string hTag = propulsion.HerbstActive
                ? "HERBST 95°"
                : propulsion.PlasmaAfc01 >= 0.45f
                    ? "DBD-AFC // 12.5G"
                    : "FBW 44° // 12.5G";
            if (!string.Equals(prevHerbstTag, hTag, StringComparison.Ordinal))
            {
                prevHerbstTag = hTag;
                if (herbstPillText != null) herbstPillText.text = hTag;
                if (herbstPillBg != null) herbstPillBg.color = propulsion.HerbstActive ? palette.Caution : palette.Primary;
            }
            SetCached(machVal, ref prevMachTag, propulsion.Mach.ToString("0.00"));
            SetCached(aoaVal, ref prevAoaTag, Mathf.RoundToInt(propulsion.AoADeg) + "°");
            string fTag = propulsion.VentralFinDeployed01 > 0.85f ? "VERT" : "FOLD";
            SetCached(finVal, ref prevFinTag, fTag);
        }

        if (systems != null)
        {
            string bTag = weaponState != null && weaponState.ExternalPylonsLoaded
                ? "BEAST EXT"
                : weaponState != null && weaponState.AnyBayOpen
                    ? "BAYS OPEN"
                    : "VLO CLEAN";
            if (!string.Equals(prevBayTag, bTag, StringComparison.Ordinal))
            {
                prevBayTag = bTag;
                if (bayPillText != null) bayPillText.text = bTag;
                if (bayPillBg != null) bayPillBg.color = bTag == "VLO CLEAN" ? palette.Ready : palette.Caution;
            }
            SetCached(rcsVal, ref prevRcsTag, systems.LiveRcs.ToString("0.0000"));
            string stTag = systems.StrakeClamp.Severe ? "SEVERE" : systems.StrakeClamp.Clamped ? "CLAMPED" : "NOMINAL";
            SetCached(strakeVal, ref prevStrakeTag, stTag);
            if (strakeVal != null) strakeVal.color = systems.StrakeClamp.Severe ? palette.Danger : systems.StrakeClamp.Clamped ? palette.Caution : palette.Ready;

            int shPct = Mathf.Clamp(Mathf.RoundToInt(systems.ShieldCharge01 * 100f), 0, 100);
            string ewTag = !powered
                ? "PASSIVE EO"
                : systems.FeedState == Hx42CoffinFeedState.OpticalFallback
                    ? "OPT FALLBACK"
                    : systems.FeedState == Hx42CoffinFeedState.Degraded
                        ? "EW NOISE"
                        : systems.ShieldFiring
                            ? "HEL 150KW FIRE"
                            : "SHIELD " + PercentCache[shPct];
            SetCached(ewLinkVal, ref prevEwTag, ewTag);
            if (ewLinkVal != null) ewLinkVal.color = !powered ? palette.Ink
                : systems.FeedState == Hx42CoffinFeedState.OpticalFallback ? palette.Danger
                : (systems.FeedState == Hx42CoffinFeedState.Degraded || systems.ShieldFiring) ? palette.Caution : palette.Ready;

            AlertSeverity sev = !powered
                ? AlertSeverity.Nominal
                : systems.StrakeClamp.Severe || systems.FeedState == Hx42CoffinFeedState.OpticalFallback
                    ? AlertSeverity.Danger
                    : systems.FeedState == Hx42CoffinFeedState.Degraded || (propulsion != null && propulsion.HerbstActive)
                        ? AlertSeverity.Caution
                        : AlertSeverity.Nominal;
            if (centerAlert != null) centerAlert.SetSeverity(sev);
            if (centerShell != null)
            {
                string hdr = !powered ? "STBY // BATT" : (sev == AlertSeverity.Danger ? "WARN" : sev == AlertSeverity.Caution ? "CAUT" : "XVS LIVE");
                centerShell.SetHeaderStatus(hdr, sev);
            }
        }

        int agl = Mathf.Max(0, Mathf.RoundToInt(aircraft.radarAlt));
        if (agl != prevAgl)
        {
            prevAgl = agl;
            if (aglVal != null) aglVal.text = agl.ToString();
        }

        // 2) Left Propulsion & TVC Display
        ControlInputs inp = aircraft.GetInputs();
        float thr = inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
        int pctL = Mathf.Clamp(Mathf.RoundToInt(thr * 100f), 0, 100);
        int pctR = pctL;
        if (pctL != prevEngL) { prevEngL = pctL; if (engPctL != null) engPctL.text = PercentCache[pctL]; }
        if (pctR != prevEngR) { prevEngR = pctR; if (engPctR != null) engPctR.text = PercentCache[pctR]; }

        if (propulsion != null)
        {
            string sTag = propulsion.StreamState.ModeLabel;
            if (!string.Equals(prevStreamTag, sTag, StringComparison.Ordinal))
            {
                prevStreamTag = sTag;
                if (streamPillText != null) streamPillText.text = sTag;
                if (streamPillBg != null) streamPillBg.color = propulsion.AfterburnerActive ? palette.Caution : palette.Primary;
            }
            int tp = Mathf.RoundToInt(propulsion.TvcPitchDeg);
            int ty = Mathf.RoundToInt(propulsion.TvcYawDeg);
            SetCached(tvcVal, ref prevTvcTag, tp.ToString("+0;-0;0") + "/" + ty.ToString("+0;-0;0") + "°");
        }

        int fuelPct = Mathf.Clamp(Mathf.RoundToInt(aircraft.NetworkfuelLevel * 100f), 0, 100);
        if (fuelPct != prevFuel)
        {
            prevFuel = fuelPct;
            if (fuelVal != null) fuelVal.text = PercentCache[fuelPct];
        }
        string gTag = aircraft.gearState == LandingGear.GearState.LockedExtended ? "DOWN"
            : aircraft.gearState == LandingGear.GearState.LockedRetracted ? "UP" : "TRANS";
        SetCached(gearVal, ref prevGearTag, gTag);
        if (gearVal != null) gearVal.color = gTag == "DOWN" ? palette.Ready : gTag == "UP" ? palette.Ink : palette.Caution;

        // 3) Right SMS, Twin EM-42 35MM Guided Coilgun & EODAS 360° Display
        int gunAmmo = 0;
        int loadedInternal = 0;
        if (aircraft.weaponStations != null)
        {
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null) continue;
                if (ws.WeaponInfo != null && ws.WeaponInfo.gun)
                    gunAmmo += ws.Ammo;
                else if (ws.Ammo > 0)
                    loadedInternal += ws.Ammo;
            }
        }
        if (gunAmmo != prevCannon)
        {
            prevCannon = gunAmmo;
            if (cannonVal != null) cannonVal.text = gunAmmo.ToString();
        }

        string coilMode = coilgun != null && !string.IsNullOrEmpty(coilgun.ActiveModeLabel)
            ? coilgun.ActiveModeLabel
            : "FLAK-PN";
        int flakBursts = coilgun != null ? coilgun.FlakBursts : 0;
        bool shutterOpen = coilgun != null && coilgun.ShutterOpen01 > 0.25f;
        SetCached(gunHdrLabel, ref prevGunHdrTag, "EM-42 35MM // " + coilMode);
        string coilCellText = flakBursts > 0 ? coilMode + " · " + flakBursts + "B" : coilMode;
        SetCached(coilModeVal, ref prevCoilModeTag, coilCellText);
        if (coilModeVal != null)
            coilModeVal.color = coilMode == "STOWED" ? palette.Ink : palette.Primary;
        if (rightShell != null && shutterOpen != lastCoilShutterActive)
        {
            lastCoilShutterActive = shutterOpen;
            rightShell.SetSoftkey(1, RightSoftkeys[1], active: shutterOpen);
        }

        for (int i = 0; i < bayCellFills.Length; i++)
        {
            if (bayCellFills[i] == null) continue;
            bayCellFills[i].color = i < loadedInternal ? palette.Ready : palette.Dim;
        }
        if (smsPillText != null && smsPillBg != null)
        {
            bool open = weaponState != null && weaponState.AnyBayOpen;
            smsPillText.text = !powered ? "STANDBY" : open ? "BAY OPEN" : shutterOpen ? "EM-42 HOT" : (loadedInternal > 0 || gunAmmo > 0) ? "ARMED" : "WINCHESTER";
            smsPillBg.color = !powered ? palette.Dim : (open || shutterOpen) ? palette.Caution : (loadedInternal > 0 || gunAmmo > 0) ? palette.Ready : palette.Danger;
        }

        int flares = 0;
        if (aircraft.countermeasureManager != null && aircraft.countermeasureManager.countermeasureStations != null)
        {
            var cms = aircraft.countermeasureManager.countermeasureStations;
            for (int i = 0; i < cms.Count; i++)
                if (cms[i] != null) flares += cms[i].ammo;
        }
        if (flares != prevFlares)
        {
            prevFlares = flares;
            if (flareVal != null) flareVal.text = flares.ToString();
        }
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
///  - Faceted cyan-obsidian dome frame &amp; Block IV telemetry strip (WS-24C, TVC, `HERBST 95°` / `FBW 44° // 12.5G`, `EM-42`, SHiELD, VLO RCS, XVS-8K)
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

        Image strip = AddBar(hudRootRt, "TelemetryStrip", new Vector2(0.5f, 0.955f), new Vector2(0.5f, 0.955f), Vector2.zero, new Vector2(1120f, 28f), StripBg);
        AddBar(strip.rectTransform, "TelemetryBotRule", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(1120f, 1.5f), CyanAccent);
        telemetryLabel = CreateLabel(font, "TelemetryText", strip.rectTransform, Vector2.zero, new Vector2(1090f, 24f), 13.0f, CyanAccent, TextAlignmentOptions.Center);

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

    private void UpdateTelemetryStrip(float jam)
    {
        if (telemetryLabel == null || boundProp == null) return;
        string mode = boundProp.StreamState.ModeLabel;
        int tp = Mathf.RoundToInt(boundProp.TvcPitchDeg);
        int ty = Mathf.RoundToInt(boundProp.TvcYawDeg);
        string herbst = boundProp.HerbstActive ? "HERBST 95°" : "FBW 44° // 12.5G";

        int gunAmmo = 0;
        if (boundAircraft != null && boundAircraft.weaponStations != null)
        {
            for (int i = 0; i < boundAircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = boundAircraft.weaponStations[i];
                if (ws != null && ws.WeaponInfo != null && ws.WeaponInfo.gun)
                    gunAmmo += ws.Ammo;
            }
        }
        string coilMode = boundCoilgun != null && !string.IsNullOrEmpty(boundCoilgun.ActiveModeLabel)
            ? boundCoilgun.ActiveModeLabel
            : "FLAK-PN";
        int flakBursts = boundCoilgun != null ? boundCoilgun.FlakBursts : 0;
        string gunTag = flakBursts > 0
            ? "EM-42 " + coilMode + " " + gunAmmo + " [" + flakBursts + "B]"
            : "EM-42 " + coilMode + " " + gunAmmo;

        string shieldTag = boundSystems != null && boundSystems.ShieldFiring
            ? "SHiELD FIRE"
            : "SHiELD " + Mathf.RoundToInt((boundSystems != null ? boundSystems.ShieldCharge01 : 1f) * 100f) + "%";
        float rcs = boundSystems != null ? boundSystems.LiveRcs : Hx42Domain.RcsClean;
        string bay = boundWeapons != null && boundWeapons.ExternalPylonsLoaded
            ? "EXT"
            : boundWeapons != null && boundWeapons.AnyBayOpen
                ? "OPEN"
                : "CLN";
        string ew = jam >= Hx42Domain.EwOpticalFallbackThreshold
            ? "OPT-FALLBACK"
            : jam >= Hx42Domain.EwDegradedThreshold
                ? "EW-NOISE"
                : "XVS-8K OK";

        string text = "COFFIN XVS-8K  |  WS-24C " + mode +
                      "  |  TVC " + tp.ToString("+0;-0;0") + "/" + ty.ToString("+0;-0;0") + "°" +
                      "  |  " + herbst +
                      "  |  " + gunTag +
                      "  |  " + shieldTag +
                      "  |  RCS " + rcs.ToString("0.0000") + " " + bay +
                      "  |  " + ew;

        if (!string.Equals(lastTelemetryText, text, StringComparison.Ordinal))
        {
            lastTelemetryText = text;
            telemetryLabel.text = text;
        }
        telemetryLabel.color = boundSystems != null && boundSystems.StrakeClamp.Severe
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
                    ? "XVS-8K EW SATURATION — OPTICAL FALLBACK (" + Mathf.RoundToInt(jam * 100f) + "%)"
                    : "XVS-8K EW INTERFERENCE DETECTED (" + Mathf.RoundToInt(jam * 100f) + "%)";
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
