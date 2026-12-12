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

/// <summary>
/// Next-Gen Windowless XVS Panoramic Virtual Cockpit for SV-78 «Shearwater»:
///  - Exterior (`exteriorRenderers`): OPAQUE solid FSS-RAM stealth armor shell ONLY (ZERO visible screens/interior outside!)
///  - Interior (`cockpitRenderers`, cockpitLayer ONLY): 220° XVS optical screen dome (`Canopy_Int`, `XVS_GlowRim`),
///    monolithic edge-to-edge Panoramic LAD (`Tacscreen`, `CenterSysDisplay`, `CopilotDisplay`), side-wall holographic
///    displays (`XVS_SidePanel_L/R`), live `Sv78StopFoldSynoptic` (Stop-Fold + DAIRCM + DRFM-ACS + DVEPS LZ Scanner).
/// </summary>
internal static class Sv78Cockpit
{
    private const float StickPivotDrop = 0.045f;
    private const float ThrottleTravel = 0.12f;
    private static readonly string[] SeatNames = { "EjectionSeat", "EjectionSeat_R" };

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = ResolvePart(nodes, "BS_SV78_Fuselage_Cockpit", "BS_SV78_Fuselage_Center");
        if (cockpit == null || cockpitPart == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("SV-78 Shearwater requires native cockpit, damage part, and pilot.");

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
            throw new InvalidOperationException("SV-78 Shearwater Tacscreen is missing native material binding.");

        int cockpitLayer = oldScreen.gameObject.layer;
        screen.sharedMaterial = oldScreen.sharedMaterial;
        cockpit.tacScreenRender = screen;
        cockpit.aircraft = aircraft;

        Sv78StatusDisplay.RefitStores(aircraft, cockpit);
        Sv78StatusDisplay.RefitMapAndStatus(aircraft, parameters);

        BindControls(aircraft, cockpit, nodes);
        if (nodes.TryGetValue("MissileWarning_Lamp", out Transform warnTf) && warnTf != null)
            BindWarning(aircraft, warnTf.GetComponent<Renderer>(), cockpitLayer);

        BindCanopy(aircraft, cockpitPart, nodes);
        BindLighting(aircraft, cockpit, cockpitPart, nodes, cockpitLayer);
        Sv78XvsBootSequence bootSeq = Sv78XvsBootSequence.Install(aircraft, cockpitPart, nodes);
        Sv78StopFoldSynoptic.Install(aircraft, cockpitPart, nodes, cockpitLayer, bootSeq);

        ConfigureWindowlessXvsVisibility(aircraft, cockpitPart, nodes, cockpitLayer);
    }

    private static void SeatCrew(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        if (!nodes.TryGetValue("pilot", out Transform leftAnchor) || leftAnchor == null)
            throw new InvalidOperationException("SV-78 Shearwater missing pilot anchor.");

        // Clone REAL basegame helicopter armoured pilot seats (`fixedSeat_armor` from UH-90 Ibis `UtilityHelo1`)
        // onto both EjectionSeat & EjectionSeat_R so the SV-78 flies with genuine basegame helicopter crew seats!
        TryInstallBasegameHeloSeats(aircraft, nodes);

        Pilot pilotL = aircraft.pilots[0];
        Pilot pilotR = null;
        bool hasRight = nodes.TryGetValue("pilot_R", out Transform rightAnchor) && rightAnchor != null;
        if (aircraft.pilots.Length >= 2 && aircraft.pilots[1] != null)
            pilotR = aircraft.pilots[1];
        else if (hasRight && pilotL != null)
        {
            pilotR = Object.Instantiate(pilotL, pilotL.transform.parent, false);
            pilotR.name = "pilot_Copilot";
        }

        Pilot[] crew = pilotR != null ? new[] { pilotL, pilotR } : new[] { pilotL };
        for (int i = 2; i < aircraft.pilots.Length; i++)
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = crew;

        for (int seat = 0; seat < crew.Length; seat++)
        {
            Pilot member = crew[seat];
            if (member == null) continue;
            Transform anchor = seat == 0 ? leftAnchor : rightAnchor;
            member.transform.SetParent(anchor, false);
            member.transform.localScale = Vector3.one * 0.94f;
            member.transform.SetPositionAndRotation(anchor.position - aircraft.transform.up * 0.04f, aircraft.transform.rotation);
            member.aircraft = aircraft;
            member.unitPart = cockpitPart;
            if (member.pilotCollider != null) member.pilotCollider.enabled = true;
            // Under solid opaque FSS-RAM canopy, pilot bodies stay strictly hidden from outside until ejected!
            foreach (Renderer r in member.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = false;
        }
    }

    /// <summary>
    /// Clones the live basegame UH-90 Ibis (`UtilityHelo1`) armoured helicopter seat (`fixedSeat_armor`) mesh
    /// and materials onto both SV-78 crew seat mounts (scaled at 0.92x for the roomier 1.15x wider cockpit at
    /// `y = ±0.43 m`, with automatic clean fallback to our matching bundled helicopter seat mesh if `UtilityHelo1` is absent).
    /// </summary>
    private static void TryInstallBasegameHeloSeats(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (Encyclopedia.Lookup == null ||
            !Encyclopedia.Lookup.TryGetValue("UtilityHelo1", out UnitDefinition heloDef) ||
            heloDef == null || heloDef.unitPrefab == null)
            return;

        MeshFilter srcFilter = null;
        MeshRenderer srcRenderer = null;
        foreach (MeshFilter mf in heloDef.unitPrefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            if (mf.name.IndexOf("fixedSeat_armor", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                srcFilter = mf;
                srcRenderer = mf.GetComponent<MeshRenderer>();
                break;
            }
        }
        if (srcFilter == null || srcRenderer == null || srcFilter.sharedMesh == null ||
            srcRenderer.sharedMaterials == null || srcRenderer.sharedMaterials.Length == 0)
            return;

        Bounds b = srcFilter.sharedMesh.bounds;
        const float seatScale = 0.92f;
        Vector3 seatOffset = new Vector3(-b.center.x * seatScale, -b.min.y * seatScale, -b.center.z * seatScale - 0.04f);

        for (int i = 0; i < SeatNames.Length; i++)
        {
            string seatName = SeatNames[i];
            if (!nodes.TryGetValue(seatName, out Transform seatTf) || seatTf == null) continue;
            // Hide bundled fallback seat renderer and mount cloned real basegame helicopter seat cleanly!
            if (seatTf.TryGetComponent(out Renderer placeholder) && placeholder != null)
                placeholder.enabled = false;

            var host = new GameObject(seatName + "_BasegameHeloSeat");
            host.transform.SetParent(seatTf, false);
            host.transform.localPosition = seatOffset;
            host.transform.localRotation = Quaternion.identity;
            host.transform.localScale = Vector3.one * seatScale;
            host.AddComponent<MeshFilter>().sharedMesh = srcFilter.sharedMesh;
            MeshRenderer mr = host.AddComponent<MeshRenderer>();
            mr.sharedMaterials = srcRenderer.sharedMaterials;
        }
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        var sticks = new List<Cockpit.Joystick>(2);
        if (nodes.TryGetValue("Stick", out Transform leftStick) && leftStick != null)
            sticks.Add(new Cockpit.Joystick { transform = MotionPivot(leftStick, aircraft, "Sv78StickMotion_L", -aircraft.transform.up * StickPivotDrop), range = 10f });
        if (nodes.TryGetValue("Stick_Copilot", out Transform rightStick) && rightStick != null)
            sticks.Add(new Cockpit.Joystick { transform = MotionPivot(rightStick, aircraft, "Sv78StickMotion_R", -aircraft.transform.up * StickPivotDrop), range = 10f });
        if (sticks.Count > 0) cockpit.joysticks = sticks.ToArray();

        if (nodes.TryGetValue("Throttle", out Transform throttleNode) && throttleNode != null)
        {
            Transform throttle = MotionPivot(throttleNode, aircraft, "Sv78ThrottleMotion", Vector3.zero);
            if (throttle.parent != null) throttle.parent.position -= aircraft.transform.forward * (ThrottleTravel * 0.5f);
            cockpit.throttles = new[] { new Cockpit.Throttle { transform = throttle, rotation = false, motion = true, range = ThrottleTravel } };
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
            throw new InvalidOperationException("SV-78 Shearwater requires native canopy ejection system.");

        for (int i = 0; i < donors.Length; i++)
            if (donors[i] != null && donors[i] != canopy) Object.DestroyImmediate(donors[i]);

        if (!nodes.TryGetValue("Canopy", out Transform fssShell) || fssShell == null)
            throw new InvalidOperationException("SV-78 Shearwater missing Canopy node.");

        if (!nodes.TryGetValue("CanopyMount", out Transform mount) || mount == null)
        {
            var created = new GameObject("CanopyMount").transform;
            created.SetParent(fssShell.parent, false);
            created.SetPositionAndRotation(fssShell.position, aircraft.transform.rotation);
            fssShell.SetParent(created, true);
            mount = created;
        }

        fssShell.gameObject.layer = canopy.gameObject.layer;
        Transform hinge = MotionPivot(mount, aircraft, "Sv78CanopyHinge", Vector3.zero);
        canopy.transform.SetParent(fssShell, false);
        canopy.transform.localPosition = Vector3.zero;
        canopy.transform.rotation = aircraft.transform.rotation;
        foreach (Renderer hidden in canopy.GetComponentsInChildren<Renderer>(true))
            if (hidden != null) hidden.enabled = false;

        canopy.ejectionTransform = fssShell;
        canopy.ejectionForce = fssShell.InverseTransformDirection(aircraft.transform.TransformDirection(canopy.ejectionForce));
        canopy.attachedPart = aeroPart;

        var shellList = new List<Renderer>(4);
        AddRenderer(nodes, "Canopy", shellList);
        AddRenderer(nodes, "Canopy_Frame", shellList);
        AddRenderer(nodes, "Canopy_Int", shellList);
        AddRenderer(nodes, "Canopy_Frame_Int", shellList);
        Bounds bounds = Sv78Template.ComputeLocalBounds(fssShell, shellList.ToArray());
        BoxCollider box = fssShell.GetComponent<BoxCollider>();
        if (box == null) box = fssShell.gameObject.AddComponent<BoxCollider>();
        box.center = bounds.center;
        box.size = bounds.size;
        box.enabled = false;
        canopy.ejectionCollider = box;
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = hinge, hingeAngle = 48f } };
        canopy.glassRenderers = Array.Empty<Renderer>();
        aircraft.canopies = new[] { canopy };
    }

    private static void BindLighting(Aircraft aircraft, Cockpit cockpit, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        var anchors = new List<Transform>(2);
        if (nodes.TryGetValue("CamPoint", out Transform camL) && camL != null) anchors.Add(camL);
        if (nodes.TryGetValue("CopilotCamPoint", out Transform camR) && camR != null) anchors.Add(camR);
        if (anchors.Count == 0) anchors.Add(cockpit.transform);

        var lightList = new List<Light>(4);
        int idx = 0;
        foreach (BuildingLights bl in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            if (bl == null) continue;
            bl.renderers = Array.Empty<Renderer>();
            bl.dependentParts = new[] { cockpitPart };
            if (bl.lights == null) continue;
            for (int i = 0; i < bl.lights.Length; i++)
            {
                Light l = bl.lights[i];
                if (l == null) continue;
                l.transform.SetParent(anchors[idx++ % anchors.Count], false);
                l.transform.localPosition = new Vector3(0f, 0.22f, 0.08f);
                l.type = LightType.Point;
                l.range = 1.4f;
                l.color = new Color(0.42f, 0.86f, 0.96f); // Subtle cyan XVS ambient cockpit bounce
                l.intensity = Mathf.Clamp(l.intensity * 0.45f, 0.18f, 0.55f);
                l.cullingMask = 1 << cockpitLayer;
                lightList.Add(l);
            }
        }

        if (lightList.Count > 0)
        {
            Sv78CockpitNightLights nightCtrl = cockpit.gameObject.AddComponent<Sv78CockpitNightLights>();
            nightCtrl.Bind(aircraft, cockpitPart, lightList.ToArray());
        }
    }

    /// <summary>
    /// Enforces STRICT inside-only screen visibility:
    /// - Outside (`exteriorRenderers`): ONLY OPAQUE `Canopy` (FSS-RAM armor) & `Canopy_Frame`! ZERO screens visible from outside!
    /// - Inside (`cockpitRenderers`, cockpitLayer): ALL Panoramic LAD screens, side-wall XVS displays, glowing XVS optical dome!
    /// </summary>
    private static void ConfigureWindowlessXvsVisibility(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        var insideList = new List<Renderer>(32);
        var insideSet = new HashSet<Renderer>();
        void AddInside(Renderer r) { if (r != null && insideSet.Add(r)) insideList.Add(r); }

        if (nodes.TryGetValue("Cockpit", out Transform cockpitNode) && cockpitNode != null)
        {
            foreach (Renderer r in cockpitNode.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string n = r.name;
                if (n.EndsWith("_LOD") || n == "Cockpit_Ext" || n == "MissileWarning_Lamp" ||
                    n == "pilot" || n == "pilot_R" || n.StartsWith("pilot_", StringComparison.Ordinal))
                    continue;
                // If real basegame helicopter seat was cloned as child, skip the disabled placeholder mesh!
                if ((n == "EjectionSeat" || n == "EjectionSeat_R") && !r.enabled && r.transform.Find(n + "_BasegameHeloSeat") != null)
                    continue;
                bool inCrew = false;
                if (aircraft.pilots != null)
                {
                    for (int p = 0; p < aircraft.pilots.Length; p++)
                        if (aircraft.pilots[p] != null && r.transform.IsChildOf(aircraft.pilots[p].transform)) { inCrew = true; break; }
                }
                if (!inCrew) AddInside(r);
            }
        }

        // Disable Cockpit_Ext so ZERO interior geometry ever leaks outside
        if (nodes.TryGetValue("Cockpit_Ext", out Transform ckExt) && ckExt != null && ckExt.TryGetComponent(out Renderer ckExtR))
            ckExtR.enabled = false;

        if (nodes.TryGetValue("Canopy_Int", out Transform canInt) && canInt != null) AddInside(canInt.GetComponent<Renderer>());
        if (nodes.TryGetValue("Canopy_InternalView", out Transform canIv) && canIv != null && canIv.TryGetComponent(out Renderer ivR))
            ivR.enabled = false;
        if (nodes.TryGetValue("Canopy_Frame_Int", out Transform cfInt) && cfInt != null)
            foreach (Renderer r in cfInt.GetComponentsInChildren<Renderer>(true))
                if (r != null && !r.name.EndsWith("_LOD")) AddInside(r);

        var exteriorList = new List<Renderer>(2);
        AddRenderer(nodes, "Canopy", exteriorList);
        AddRenderer(nodes, "Canopy_Frame", exteriorList);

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

internal sealed class Sv78CockpitNightLights : MonoBehaviour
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
        bool insideVisible = aircraft.cockpitRenderers != null && aircraft.cockpitRenderers.Length > 0 &&
                             aircraft.cockpitRenderers[0] != null && aircraft.cockpitRenderers[0].enabled;
        bool powered = !aircraft.disabled && aircraft.Ignition && cockpitPart != null && !cockpitPart.IsDetached();
        bool want = insideVisible && powered;
        if (want != currentOn) Apply(want);
    }

    private void Apply(bool on)
    {
        currentOn = on;
        for (int i = 0; i < lights.Length; i++)
            if (lights[i] != null && lights[i].enabled != on) lights[i].enabled = on;
    }
}

/// <summary>
/// Performance-friendly zero-allocation XVS-4K Optical Screen Boot Animation (`Sv78XvsBootSequence`):
///  - Zero extra cameras, zero RenderTextures, zero allocations (pure MaterialPropertyBlock + single branch once settled!).
///  - Cold & Dark (`Ignition == false`): inside-only virtual window dome (`Canopy_Int`) is opaque obsidian matte black (`alpha = 1.0`),
///    showing that the hull has ZERO physical windows, while all screens & gauges stay dark.
///  - Engine Start (`Ignition == true`, 2.10 s staged boot):
///      0.00-0.59 s (0.00-0.28): XVS-4K BUS INIT       (brief cyan micro-LED edge pulse + Tacscreen wakes up)
///      0.59-1.51 s (0.28-0.72): 6x EODAS CALIBRATING  (smooth dark-cyan optical iris fade alpha 1.0 -> 0.42 + sequential boot
///                                                      of CenterSysDisplay, CopilotDisplay, XVS_SidePanel_L/R, Gauges & Lamps!)
///      1.51-2.10 s (0.72-1.00): EXTERNAL OPTICS LIVE  (smooth final dissolve alpha 0.42 -> 0.03 unobstructed outside view, ZERO HUD clutter!)
/// </summary>
internal sealed class Sv78XvsBootSequence : MonoBehaviour
{
    private const float BootDurationSeconds = 2.10f;
    private const float ShutdownDurationSeconds = 0.65f;
    private const float IrisMidAlpha = 0.42f;
    private const float ClearOutsideAlpha = 0.03f;
    private const float DisplayNominalEmission = 1.8f;
    private const float LampsNominalEmission = 2.8f;

    private static readonly Color ObsidianDarkTint = new Color(0.012f, 0.016f, 0.022f, 1.0f);
    private static readonly Color BusWakeTint = new Color(0.028f, 0.145f, 0.210f, 1.0f);
    private static readonly Color OpticalIrisTint = new Color(0.048f, 0.265f, 0.345f, IrisMidAlpha);
    private static readonly Color ClearPassThroughTint = new Color(0.040f, 0.100f, 0.140f, ClearOutsideAlpha);
    private static readonly Color RimCyanColor = new Color(0.75f, 0.95f, 1.0f, 1.0f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer canopyIntRenderer;
    [SerializeField] private Renderer glowRimRenderer;
    [SerializeField] private Renderer tacscreenRenderer;
    [SerializeField] private Renderer centerDisplayRenderer;
    [SerializeField] private Renderer copilotDisplayRenderer;
    [SerializeField] private Renderer sidePanelL;
    [SerializeField] private Renderer sidePanelR;
    [SerializeField] private Renderer gaugesRenderer;
    [SerializeField] private Renderer lampsRenderer;

    private MaterialPropertyBlock domeBlock;
    private MaterialPropertyBlock rimBlock;
    private MaterialPropertyBlock dispBlock;
    private MaterialPropertyBlock lampBlock;
    private MaterialPropertyBlock tacBlock;
    private float bootProgress;
    private bool lastPowered;
    private bool settled;
    private bool tacBlockActive;

    internal bool IsBooting => lastPowered && bootProgress < 0.999f;
    internal float BootProgress => bootProgress;
    internal string BootStageText
    {
        get
        {
            if (!lastPowered) return string.Empty;
            if (bootProgress < 0.28f) return "XVS-4K BUS INIT...\nOPTICAL ARRAY POWER UP";
            if (bootProgress < 0.72f) return "6x EODAS CALIBRATING\nOPTICAL IRIS SYNC";
            if (bootProgress < 0.99f) return "EXTERNAL OPTICS LIVE\n0.4ms PASS-THROUGH OK";
            return string.Empty;
        }
    }

    internal static Sv78XvsBootSequence Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return null;
        Sv78XvsBootSequence seq = aircraft.gameObject.AddComponent<Sv78XvsBootSequence>();
        seq.aircraft = aircraft;
        seq.cockpitPart = cockpitPart;
        Renderer GetR(string key) => nodes.TryGetValue(key, out Transform t) && t != null ? t.GetComponent<Renderer>() : null;
        seq.canopyIntRenderer = GetR("Canopy_Int");
        seq.glowRimRenderer = GetR("XVS_GlowRim");
        seq.tacscreenRenderer = GetR("Tacscreen");
        seq.centerDisplayRenderer = GetR("CenterSysDisplay");
        seq.copilotDisplayRenderer = GetR("CopilotDisplay");
        seq.sidePanelL = GetR("XVS_SidePanel_L");
        seq.sidePanelR = GetR("XVS_SidePanel_R");
        seq.gaugesRenderer = GetR("Cockpit_Emit_Gauges");
        seq.lampsRenderer = GetR("Cockpit_Emit_Lamps");
        return seq;
    }

    private void Awake()
    {
        EnsureBlocks();
    }

    private void EnsureBlocks()
    {
        if (domeBlock == null) domeBlock = new MaterialPropertyBlock();
        if (rimBlock == null) rimBlock = new MaterialPropertyBlock();
        if (dispBlock == null) dispBlock = new MaterialPropertyBlock();
        if (lampBlock == null) lampBlock = new MaterialPropertyBlock();
        if (tacBlock == null) tacBlock = new MaterialPropertyBlock();
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        bool powered = !aircraft.disabled && aircraft.Ignition && (cockpitPart == null || !cockpitPart.IsDetached());
        if (powered != lastPowered)
        {
            lastPowered = powered;
            settled = false;
        }
        if (settled) return;

        float dt = Time.deltaTime;
        if (powered)
        {
            bootProgress = Mathf.MoveTowards(bootProgress, 1f, dt / BootDurationSeconds);
            if (bootProgress >= 1f) settled = true;
        }
        else
        {
            bootProgress = Mathf.MoveTowards(bootProgress, 0f, dt / ShutdownDurationSeconds);
            if (bootProgress <= 0f) settled = true;
        }

        ApplyBootState(bootProgress);
    }

    private void ApplyBootState(float t)
    {
        EnsureBlocks();

        // 1) Inside-only virtual window dome (`Canopy_Int`):
        //    t = 0.00..0.28: opaque obsidian matte black (alpha = 1.0) energizing to dark-cyan bus backlight
        //    t = 0.28..0.72: smooth dark-cyan optical iris fade (alpha 1.0 -> 0.42)
        //    t = 0.72..1.00: final pass-through dissolve to crystal-clear unobstructed outside view (alpha 0.42 -> 0.03)
        if (canopyIntRenderer != null)
        {
            Color tint;
            if (t <= 0.28f)
            {
                float wake = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.04f, 0.28f, t));
                tint = Color.Lerp(ObsidianDarkTint, BusWakeTint, wake);
                tint.a = 1.0f;
            }
            else if (t <= 0.72f)
            {
                float iris = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.72f, t));
                tint = Color.Lerp(BusWakeTint, OpticalIrisTint, iris);
                tint.a = Mathf.Lerp(1.0f, IrisMidAlpha, iris);
            }
            else
            {
                float clear = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.72f, 1.00f, t));
                tint = Color.Lerp(OpticalIrisTint, ClearPassThroughTint, clear);
                tint.a = Mathf.Lerp(IrisMidAlpha, ClearOutsideAlpha, clear);
            }
            canopyIntRenderer.GetPropertyBlock(domeBlock);
            domeBlock.SetColor(ShaderIds.BaseColor, tint);
            domeBlock.SetColor(ShaderIds.Color, tint);
            canopyIntRenderer.SetPropertyBlock(domeBlock);
        }

        // 2) Brief sleek cyan micro-LED calibration pulse along bezel trim during BUS INIT, settling to subtle low-glare trim
        if (glowRimRenderer != null)
        {
            float pulse;
            if (t < 0.04f)
                pulse = 0f;
            else if (t < 0.24f)
                pulse = Mathf.SmoothStep(0f, 2.8f, Mathf.InverseLerp(0.04f, 0.24f, t));
            else if (t < 0.78f)
                pulse = Mathf.Lerp(2.8f, 1.25f, Mathf.InverseLerp(0.24f, 0.78f, t));
            else
                pulse = Mathf.Lerp(1.25f, 1.0f, Mathf.InverseLerp(0.78f, 1.00f, t));

            glowRimRenderer.GetPropertyBlock(rimBlock);
            rimBlock.SetColor(ShaderIds.EmissionColor, RimCyanColor * pulse);
            glowRimRenderer.SetPropertyBlock(rimBlock);
        }

        // 3) Tacscreen wakes first during Stage 1 (XVS-4K BUS INIT), then releases property block cleanly to basegame RT
        if (tacscreenRenderer != null)
        {
            float tacLvl = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.06f, 0.34f, t));
            if (tacLvl >= 0.999f)
            {
                if (tacBlockActive)
                {
                    tacscreenRenderer.SetPropertyBlock(null);
                    tacBlockActive = false;
                }
            }
            else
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

        // 4) Staged sequential power-up of Center LAD, Cheek OLEDs, Copilot LAD, Auxiliary Gauges & Console Lamps
        SetEmissiveBrightness(centerDisplayRenderer, dispBlock, Mathf.InverseLerp(0.24f, 0.56f, t), DisplayNominalEmission);
        SetEmissiveBrightness(sidePanelL, dispBlock, Mathf.InverseLerp(0.32f, 0.64f, t), DisplayNominalEmission);
        SetEmissiveBrightness(copilotDisplayRenderer, dispBlock, Mathf.InverseLerp(0.38f, 0.70f, t), DisplayNominalEmission);
        SetEmissiveBrightness(sidePanelR, dispBlock, Mathf.InverseLerp(0.44f, 0.76f, t), DisplayNominalEmission);
        SetEmissiveBrightness(gaugesRenderer, dispBlock, Mathf.InverseLerp(0.30f, 0.74f, t), DisplayNominalEmission);
        SetEmissiveBrightness(lampsRenderer, lampBlock, Mathf.InverseLerp(0.10f, 0.52f, t), LampsNominalEmission);
    }

    private static void SetEmissiveBrightness(Renderer r, MaterialPropertyBlock block, float level, float nominalIntensity)
    {
        if (r == null || block == null) return;
        float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(level)) * nominalIntensity;
        r.GetPropertyBlock(block);
        block.SetColor(ShaderIds.EmissionColor, new Color(e, e, e, 1f));
        r.SetPropertyBlock(block);
    }
}

/// <summary>
/// Live inside-only Panoramic LAD telemetry overlay showing XVS boot sequence, Stop-Fold, DRFM-ACS RCS,
/// DAIRCM QCL status, Q-Rotor quiet mode, DVEPS 94 GHz mmWave / LiDAR LZ slope & clearance, TFR NOE, and plug doors / hoists.
/// </summary>
internal sealed class Sv78StopFoldSynoptic : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer visibilityProbe;
    [SerializeField] private Sv78XvsBootSequence bootSequence;
    [SerializeField] private TextMeshPro primaryReadout;
    [SerializeField] private TextMeshPro stealthReadout;
    [SerializeField] private TextMeshPro dvepsReadout;
    private Sv78Propulsion propulsion;
    private Sv78DoorAndHoistOps ops;
    private Sv78StealthSystems stealth;
    private float nextUpdate;
    private bool dark;

    private static readonly Color CyanColor = new Color(0.28f, 0.94f, 0.98f);
    private static readonly Color MagentaColor = new Color(0.86f, 0.42f, 1.00f);
    private static readonly Color AmberColor = new Color(0.98f, 0.74f, 0.22f);
    private static readonly Color GreenColor = new Color(0.32f, 0.95f, 0.58f);

    internal static void Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer, Sv78XvsBootSequence bootSeq = null)
    {
        Transform anchor = nodes.TryGetValue("CenterSysDisplay", out Transform center) && center != null
            ? center
            : (nodes.TryGetValue("Tacscreen", out Transform tac) ? tac : null);
        if (anchor == null) return;

        Renderer probe = anchor.GetComponent<Renderer>();
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (font == null) return;

        var host = new GameObject("Sv78StopFoldSynoptic") { layer = cockpitLayer };
        host.transform.SetParent(anchor, false);
        host.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, -0.006f), Quaternion.identity);

        Sv78StopFoldSynoptic syn = host.AddComponent<Sv78StopFoldSynoptic>();
        syn.aircraft = aircraft;
        syn.cockpitPart = cockpitPart;
        syn.visibilityProbe = probe;
        syn.bootSequence = bootSeq;
        syn.primaryReadout = CreateText(font, "Sv78PropSyn", host.transform, new Vector3(0f, 0.048f, 0f), 0.00118f, CyanColor, cockpitLayer, 10.5f, 38f);
        syn.stealthReadout = CreateText(font, "Sv78StealthSyn", host.transform, new Vector3(0f, 0.002f, 0f), 0.00112f, MagentaColor, cockpitLayer, 10.0f, 36f);
        syn.dvepsReadout = CreateText(font, "Sv78DvepsSyn", host.transform, new Vector3(0f, -0.042f, 0f), 0.00108f, GreenColor, cockpitLayer, 9.8f, 34f);
    }

    private void Start()
    {
        if (aircraft == null) return;
        propulsion = aircraft.GetComponent<Sv78Propulsion>();
        ops = aircraft.GetComponent<Sv78DoorAndHoistOps>();
        stealth = aircraft.GetComponent<Sv78StealthSystems>();
    }

    private void LateUpdate()
    {
        if (primaryReadout == null || Time.unscaledTime < nextUpdate) return;
        nextUpdate = Time.unscaledTime + 0.10f;

        bool visible = visibilityProbe != null && visibilityProbe.enabled && visibilityProbe.gameObject.activeInHierarchy;
        bool powered = aircraft != null && cockpitPart != null && !aircraft.disabled && aircraft.Ignition && !cockpitPart.IsDetached();
        if (!visible || !powered)
        {
            if (!dark)
            {
                primaryReadout.text = string.Empty;
                if (stealthReadout != null) stealthReadout.text = string.Empty;
                if (dvepsReadout != null) dvepsReadout.text = string.Empty;
                dark = true;
            }
            return;
        }

        dark = false;
        if (bootSequence != null && bootSequence.IsBooting)
        {
            int pct = Mathf.RoundToInt(bootSequence.BootProgress * 100f);
            primaryReadout.color = CyanColor;
            primaryReadout.text = bootSequence.BootStageText;
            if (stealthReadout != null)
            {
                stealthReadout.color = AmberColor;
                stealthReadout.text = "BOOT PROGRESS: " + pct + "%";
            }
            if (dvepsReadout != null)
            {
                dvepsReadout.color = GreenColor;
                dvepsReadout.text = "DAIRCM / DRFM-ACS / DVEPS: SELF-TEST";
            }
            return;
        }
        if (propulsion != null)
        {
            string mode = Sv78Propulsion.ModeLabel(propulsion.RequestMode);
            string phase = Sv78Propulsion.PhaseLabel(propulsion.Phase);
            int tilt = Mathf.RoundToInt(propulsion.TiltDeg);
            int rpm = Mathf.RoundToInt(propulsion.RotorRpmRatio * 100f);
            int fld = Mathf.RoundToInt((propulsion.FoldDeg / 90f) * 100f);
            bool trans = propulsion.Phase == Sv78StopFoldPhase.TiltTransition || propulsion.Phase == Sv78StopFoldPhase.FeatherAndIndexStop;
            primaryReadout.color = trans ? AmberColor : CyanColor;
            primaryReadout.text = "MODE " + mode + " | " + phase + "\nTLT " + tilt + "°  RPM " + rpm + "%  FLD " + fld + "%";
        }

        if (stealthReadout != null && stealth != null)
        {
            string qcl = stealth.DaircmLasing ? "LASING!" : (stealth.DaircmOverheated ? "COOL" : "ARM " + Mathf.RoundToInt(stealth.DaircmCharge * 100f) + "%");
            string emc = stealth.DrfmOverheated ? "COOL" : Sv78StealthSystems.EmconLabel(stealth.EffectiveEmcon);
            stealthReadout.color = stealth.DaircmLasing ? AmberColor : MagentaColor;
            stealthReadout.text = "RCS " + stealth.LiveRcs.ToString("0.000") + " [" + emc + "]\nDAIRCM " + qcl + " | Q-ROT " + (stealth.QuietRotor ? "ON" : "OFF");
        }

        if (dvepsReadout != null)
        {
            int kts = Mathf.RoundToInt(aircraft.speed * 1.943844f);
            string dr = ops != null ? (ops.DoorsOpen ? "OPN" : (ops.DoorsBlockedReason != null ? "LCK" : "SHT")) : "---";
            string tfr = stealth != null && stealth.TfrNoe ? "TFR35" : "MAN";
            string lz = stealth != null ? (stealth.LzStatusText + " " + Mathf.RoundToInt(stealth.LzSlopeDeg) + "°") : "DVEPS";
            dvepsReadout.color = (ops != null && (ops.DoorsOpen || ops.HoistDeployed)) ? AmberColor : GreenColor;
            dvepsReadout.text = "IAS " + kts + "KT  " + tfr + "  DR:" + dr + "\nDVEPS: " + lz;
        }
    }

    private static TextMeshPro CreateText(TMP_FontAsset font, string name, Transform parent, Vector3 localPos, float scale, Color color, int layer, float fontSize, float height)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro)) { layer = layer };
        TextMeshPro tmp = go.GetComponent<TextMeshPro>();
        tmp.rectTransform.SetParent(parent, false);
        tmp.rectTransform.SetLocalPositionAndRotation(localPos, Quaternion.identity);
        tmp.rectTransform.localScale = Vector3.one * scale;
        tmp.rectTransform.sizeDelta = new Vector2(280f, height);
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

internal static class Sv78StatusDisplay
{
    private const string MapIconAsset = "BoscaliSummer.SV78Shearwater.MapIcon";
    private const string StoresProfileAsset = "BoscaliSummer.SV78Shearwater.StoresProfile";
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;

    internal static void RefitStores(Aircraft aircraft, Cockpit cockpit)
    {
        if (GameManager.IsHeadless || aircraft == null || cockpit == null) return;
        GameObject source = cockpit.tacScreenUIPrefab;
        if (source == null || source.GetComponentInChildren<PylonIndicator>(true) == null) return;

        GameObject display = Object.Instantiate(source, aircraft.transform.parent);
        display.name = "BS_SV78_TacScreen";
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
                ? aircraft.weaponManager.hardpointSets.Length : 0;
            var kept = new PylonIndicator.PylonElementSet[Mathf.Min(count, indicator.pylonElementSets.Length)];
            for (int i = 0; i < indicator.pylonElementSets.Length; i++)
            {
                Image[] imgs = indicator.pylonElementSets[i].pylonImages;
                if (i >= kept.Length)
                {
                    if (imgs != null)
                        for (int m = 0; m < imgs.Length; m++)
                            if (imgs[m] != null) imgs[m].gameObject.SetActive(false);
                }
                else
                {
                    kept[i] = indicator.pylonElementSets[i];
                    if (imgs != null)
                        for (int m = 0; m < imgs.Length; m++)
                            if (imgs[m] != null)
                            {
                                imgs[m].rectTransform.anchoredPosition = new Vector2(0f, -34f);
                                imgs[m].rectTransform.sizeDelta = new Vector2(12f, 10f);
                            }
                }
            }
            indicator.pylonElementSets = kept;
        }

        Sv78TacticalVector.Install(display);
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
        if (parameters != null && parameters.StatusDisplay != null && parameters.StatusDisplay.name != "BS_SV78_StatusDisplay")
        {
            GameObject prefab = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
            prefab.name = "BS_SV78_StatusDisplay";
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
        if (cachedStoresProfile != null) cachedStoresProfile.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedStoresProfile;
    }
}

internal sealed class Sv78TacticalVector : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI label;
    private Sv78Propulsion propulsion;
    private Sv78FlightRequestMode shownMode = (Sv78FlightRequestMode)255;
    private int shownTilt = -1;
    private string caption;

    internal static void Install(GameObject display)
    {
        NozzleGauge gauge = display.GetComponentInChildren<NozzleGauge>(true);
        if (gauge == null || gauge.label == null) return;
        Sv78TacticalVector tv = gauge.gameObject.AddComponent<Sv78TacticalVector>();
        tv.label = gauge.label;
    }

    internal void Bind(Aircraft aircraft) =>
        propulsion = aircraft != null ? aircraft.GetComponent<Sv78Propulsion>() : null;

    internal void RefreshCaption()
    {
        if (propulsion == null || label == null || !label.isActiveAndEnabled) return;
        Sv78FlightRequestMode mode = propulsion.RequestMode;
        int tilt = Mathf.RoundToInt(propulsion.TiltDeg);
        if (shownMode != mode || shownTilt != tilt)
        {
            shownMode = mode;
            shownTilt = tilt;
            caption = Sv78Propulsion.ModeLabel(mode) + " " + tilt + "°";
        }
        if (label.text != caption) label.text = caption;
    }
}
