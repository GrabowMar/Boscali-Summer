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
        Sv78XvsBootSequence bootSeq = Sv78XvsBootSequence.Install(aircraft, cockpitPart, nodes, cockpitLayer);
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
            // Both pilots fly with their outboard hand and share the centre levers.
            void BindSeat(string view, int index, Transform stick)
            {
                if (stick == null || index >= aircraft.pilots.Length ||
                    !nodes.TryGetValue(view, out Transform eye) || eye == null) return;
                var controls = eye.gameObject.AddComponent<CockpitSeatControls>();
                controls.occupant = aircraft.pilots[index];
                controls.stick = stick;
                controls.throttle = throttleNode;
                controls.stickOnRight = index == 1;
                // Clear the nose wheel housing between the seats. These are
                // offsets in metres from the fixed eye to the right leg at rest.
                controls.seatOffset = index == 0 ? -.028f : .028f;
                controls.kneeRest = new Vector3(.075f, -.557f, .371f);
                controls.ankleRest = new Vector3(.075f, -.960f, .438f);
                // Turn the palm around the grip and draw the elbow in slightly.
                // This keeps the glove and sleeve aligned at full cyclic throw.
                controls.stickGripYaw = index == 0 ? 11f : -11f;
                controls.stickElbow = new Vector3(index == 0 ? .4f : -.4f, -1f, -.15f);
                controls.shadedSuit = true;
                // Grip centres in each moving mesh's local frame. The trim
                // switches on top of the stick would bias a bounds-based fit.
                controls.stickPalm = new Vector3(0f, .198f, .032f);
                controls.throttlePalm = new Vector3(index == 0 ? -.046f : .046f, .138f, .046f);
            }
            BindSeat("CamPoint", 0, leftStick);
            BindSeat("CopilotCamPoint", 1, rightStick);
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

        // The shell and trim detach only on ejection. The flight deck stays fixed.
        if (nodes.TryGetValue("Canopy_Frame", out Transform frame) && frame != null)
            frame.SetParent(fssShell, true);
        if (nodes.TryGetValue("Cockpit", out Transform deck) && deck != null)
        {
            if (nodes.TryGetValue("Canopy_Int", out Transform display) && display != null)
                display.SetParent(deck, true);
            if (nodes.TryGetValue("Canopy_Frame_Int", out Transform inner) && inner != null)
                inner.SetParent(deck, true);
        }
        fssShell.gameObject.layer = canopy.gameObject.layer;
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
        Bounds bounds = Sv78Template.ComputeLocalBounds(fssShell, shellList.ToArray());
        BoxCollider box = fssShell.GetComponent<BoxCollider>();
        if (box == null) box = fssShell.gameObject.AddComponent<BoxCollider>();
        box.center = bounds.center;
        box.size = bounds.size;
        box.enabled = false;
        canopy.ejectionCollider = box;
        canopy.canopyHinges = Array.Empty<Canopy.CanopyHinge>();
        canopy.glassRenderers = Array.Empty<Renderer>();
        aircraft.canopies = new[] { canopy };
    }

    private static void BindLighting(Aircraft aircraft, Cockpit cockpit, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        // Donor lamps can be absent, or be switched by the airfield day/night
        // controller. Give the panel its own pair of shielded reading lights.
        foreach (BuildingLights bl in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            if (bl == null) continue;
            bl.renderers = Array.Empty<Renderer>();
            if (bl.lights == null) continue;
            foreach (Light old in bl.lights)
                if (old != null) old.enabled = false;
            bl.lights = Array.Empty<Light>();
        }

        Light ConsoleLight(string name, string mount)
        {
            if (!nodes.TryGetValue(mount, out Transform eye) || eye == null) return null;
            var go = new GameObject(name) { layer = cockpitLayer };
            // Work from the authored eye at install time. Head tracking must
            // never move the illumination across the instrument faces.
            go.transform.SetParent(cockpitPart.transform, false);
            go.transform.position = eye.position + aircraft.transform.TransformDirection(new Vector3(0f, .09f, .23f));
            Light light = go.AddComponent<Light>();
            light.enabled = false;
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.cullingMask = 1 << cockpitLayer;
            light.range = 1.65f;
            light.color = new Color(.84f, .94f, 1f);
            light.intensity = .62f;
            return light;
        }

        var controller = cockpit.gameObject.AddComponent<Sv78CockpitNightLights>();
        controller.Bind(aircraft, cockpitPart, cockpit.tacScreenRender, new[] {
            ConsoleLight("Sv78ConsoleLight_L", "CamPoint"),
            ConsoleLight("Sv78ConsoleLight_R", "CopilotCamPoint")
        });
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

        var exteriorList = new List<Renderer>(16);
        AddRenderer(nodes, "Canopy", exteriorList);
        AddRenderer(nodes, "Canopy_Frame", exteriorList);
        // Hide forward windowless stealth hull shells in 1st-person XVS virtual cockpit view so the 220 deg
        // synthetic-vision dome has zero nose-cone hump or cockpit cutout beam obstructing the outside view!
        AddRenderer(nodes, "BS_SV78_Fuselage_Radome", exteriorList);
        AddRenderer(nodes, "Int_RadarDish", exteriorList);
        AddRenderer(nodes, "BS_SV78_Fuselage_Nose", exteriorList);
        AddRenderer(nodes, "GearWell_F", exteriorList);
        AddRenderer(nodes, "BS_SV78_Fuselage_Cockpit", exteriorList);
        // The three registered forward LOD pairs must switch as a unit with
        // the pilot view, even when changing FOV or orbiting into the cockpit.
        AddRenderer(nodes, "BS_SV78_Fuselage_Radome_LOD", exteriorList);
        AddRenderer(nodes, "BS_SV78_Fuselage_Nose_LOD", exteriorList);
        AddRenderer(nodes, "BS_SV78_Fuselage_Cockpit_LOD", exteriorList);
        AddRenderer(nodes, "BS_SV78_StealthAccents", exteriorList);
        AddRenderer(nodes, "BS_SV78_DAS_Ports", exteriorList);
        AddRenderer(nodes, "BS_SV78_EOIR_Yaw", exteriorList);
        AddRenderer(nodes, "BS_SV78_EOIR_Pitch", exteriorList);

        int extLayer = cockpitPart.gameObject.layer;
        for (int i = 0; i < insideList.Count; i++)
        {
            insideList[i].gameObject.layer = cockpitLayer;
            // First-person trim should never cast onto the exterior or receive
            // moving shadows from the hidden nose, rotors or helmet.
            insideList[i].shadowCastingMode = ShadowCastingMode.Off;
            insideList[i].receiveShadows = false;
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
    // Follow the environment through twilight, including changes made while
    // seated. The native camera increases exposure markedly after sunset.
    internal static float Daylight()
    {
        var level = LevelInfo.i;
        if (level == null || level.sun == null) return 1f;
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-.06f, .22f, -level.sun.transform.forward.y));
    }

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Light[] lights;
    [SerializeField] private Renderer visiblePanel;

    internal void Bind(Aircraft ac, UnitPart part, Renderer panel, Light[] floodLights)
    {
        aircraft = ac;
        cockpitPart = part;
        visiblePanel = panel;
        lights = floodLights;
        Apply(false);
    }

    private void LateUpdate()
    {
        if (aircraft == null || lights == null || lights.Length == 0) return;
        bool insideVisible = visiblePanel != null && visiblePanel.enabled && visiblePanel.gameObject.activeInHierarchy;
        bool powered = !aircraft.disabled && aircraft.Ignition && cockpitPart != null && !cockpitPart.IsDetached();
        Apply(insideVisible && powered);
    }

    private void Apply(bool on)
    {
        float target = on ? Mathf.Lerp(.20f, .62f, Daylight()) : 0f;
        foreach (Light light in lights)
        {
            if (light == null) continue;
            if (on && Mathf.Abs(light.intensity - target) > .002f) light.intensity = target;
            if (light.enabled != on) light.enabled = on;
        }
    }
}

/// <summary>
/// Upgraded Mercator-grade XVS-4K Optical Screen Boot Sequence (`Sv78XvsBootSequence`):
///  - Delegates choreography, SV-78 stop-fold tiltrotor wireframe scanline sweep, 6-subsystem cascading POST,
///    10-LED wave, reverse shutdown collapse, EMI fault buzz, and Tacscreen MPB release to `AircraftBootSequence`.
///  - Preserves SV-78's iconic inside-only 220° XVS optical dome iris reveal (`Canopy_Int` obsidian -> cyan bus wake
///    -> optical iris 0.42 -> clear pass-through 0.06), `XVS_GlowRim` micro-LED pulse, and daylight emissive gain.
///  - Zero extra cameras, zero RenderTextures, zero per-frame allocations.
/// </summary>
internal sealed class Sv78XvsBootSequence : MonoBehaviour
{
    private const float IrisMidAlpha = 0.42f;
    private const float ClearOutsideAlpha = 0.06f;
    private const float DisplayNominalEmission = 1.20f;
    private const float LampsNominalEmission = 1.35f;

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
    [SerializeField] private Renderer keyLegends;
    [SerializeField] private Renderer lampsRenderer;
    [SerializeField] private Transform gearSelector;
    [SerializeField] private Transform foldSelector;
    [SerializeField] private Renderer selectorHub;
    private Quaternion gearRest, foldRest;
    private float gearTravel;
    [SerializeField] private Renderer browRenderer;
    [SerializeField] private int cockpitLayer;

    private BootVisualPalette palette;
    private CockpitThemePalette uiPalette;
    private AircraftBootSequence bootEngine;
    private Canvas bootCanvas;
    private EmiGlitchOverlay copilotGlitch;
    private CornerBracketsGraphic copilotBrackets;
    private AlertPulseDriver copilotAlert;
    private AvFrame copilotAlertFrame;

    private MaterialPropertyBlock domeBlock;
    private MaterialPropertyBlock rimBlock;
    private MaterialPropertyBlock dispBlock;
    private MaterialPropertyBlock lampBlock;
    private static readonly int FlightId = Shader.PropertyToID("_Flight");
    private static readonly int AttitudeId = Shader.PropertyToID("_Attitude");
    private static readonly int DriveId = Shader.PropertyToID("_Drive");
    private static readonly int SystemsId = Shader.PropertyToID("_Systems");

    private Sv78Propulsion drive;
    private Sv78DoorAndHoistOps doors;
    private Sv78Damage damage;
    private Sv78StealthSystems stealth;
    private BootTimeline fallbackTimeline;

    private Color obsidianDarkTint;
    private Color busWakeTint;
    private Color opticalIrisTint;
    private Color clearPassThroughTint;
    private Color rimCyanColor;

    private float bootProgress;
    private float panelGain = 1f;
    private float faultClearTimer;
    private float lastCockpitHp = -1f;
    private float lastNacelleHealth = -1f;
    private bool lastLasing;
    private bool lastPowered;
    private bool settled;
    private bool wasInside;
    private bool paletteReady;

    internal bool IsBooting => lastPowered && bootProgress < 0.999f;
    internal float BootProgress => bootProgress;
    internal float LabelGain => Mathf.Sqrt(panelGain) * Mathf.InverseLerp(.36f, .70f, bootProgress);
    internal float PanelGain => panelGain;
    internal bool Powered => lastPowered;
    internal CockpitThemePalette UiPalette { get { EnsurePalette(); return uiPalette; } }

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

    internal static Sv78XvsBootSequence Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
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
        seq.keyLegends = GetR("Cockpit_Legends");
        seq.lampsRenderer = GetR("Cockpit_Emit_Lamps");
        nodes.TryGetValue("Cockpit_GearLever", out seq.gearSelector);
        nodes.TryGetValue("Cockpit_FoldSwitch", out seq.foldSelector);
        seq.selectorHub = GetR("Cockpit_GearHub");
        seq.browRenderer = GetR("MissileWarning");
        seq.cockpitLayer = cockpitLayer;
        return seq;
    }

    private void EnsurePalette()
    {
        if (paletteReady) return;
        paletteReady = true;
        uiPalette = CockpitThemePalette.Resolve(CockpitThemePreset.Sv78Tiltrotor);
        // Replace avionics.phosphor.avss select:#FF4FD8 magenta with phosphor mint Info (#9FE8B4).
        uiPalette = new CockpitThemePalette(
            uiPalette.Ground, uiPalette.Surface, uiPalette.Raised, uiPalette.Inert,
            uiPalette.Hairline, uiPalette.Frame, uiPalette.Ink, uiPalette.Dim, uiPalette.Muted,
            uiPalette.Info, uiPalette.Primary, uiPalette.Ready, uiPalette.Caution, uiPalette.Danger,
            uiPalette.Info, uiPalette.Friendly, uiPalette.Hostile);
        palette = BootVisualPalette.For(AircraftId.Sv78);

        obsidianDarkTint = ScaleRgb(palette.Backdrop, 0.35f, 1.0f);
        busWakeTint = Color.Lerp(palette.Backdrop, palette.Primary, 0.24f);
        busWakeTint.a = 1.0f;
        opticalIrisTint = Color.Lerp(palette.Backdrop, palette.Secondary, 0.42f);
        opticalIrisTint.a = IrisMidAlpha;
        clearPassThroughTint = Color.Lerp(palette.Backdrop, palette.Secondary, 0.16f);
        clearPassThroughTint.a = ClearOutsideAlpha;
        rimCyanColor = Color.Lerp(palette.Primary, palette.Ink, 0.55f);
        rimCyanColor.a = 1.0f;
    }

    private void MountBootCanvas()
    {
        Transform copilotTf = copilotDisplayRenderer != null ? copilotDisplayRenderer.transform : null;
        if (copilotTf == null) return;
        // Mount as a sibling of Sv78StopFoldSynoptic on CopilotDisplay so Sv78InstrumentProbe's
        // GetComponentsInChildren<TextMeshPro>(true).Length == 3 assertion remains untouched.
        Canvas canvas = Sv78PanelCanvas.Create(copilotTf, "Sv78BootCanvas", 512f, 512f, 0.0055f, cockpitLayer, sortingOrder: 1);
        if (canvas == null) return;
        bootCanvas = canvas;
        var rootRt = (RectTransform)canvas.transform;

        bootEngine = AircraftBootSequence.AttachToCanvas(rootRt, AircraftId.Sv78, palette, soundCallback: null);
        if (bootEngine != null)
        {
            bootEngine.UseDefaultAvUiSound = false;
            bootEngine.BindEmissiveRenderers(
                displays: tacscreenRenderer != null ? new[] { tacscreenRenderer } : null,
                lamps: null,
                domeVeil: null);
            bootEngine.ReleaseDisplayBlocksOnOperational = true;
            if (aircraft != null && aircraft.speed > 20f && aircraft.Ignition)
            {
                bootEngine.SkipToOperational();
                lastPowered = true;
                bootProgress = 1f;
                settled = false;
            }
        }

        // Subtle live frame + alert glow + EMI glitch shimmer (center stays transparent for shader dials & 3 TMP strips)
        copilotAlertFrame = AvFrame.Add(rootRt, "Sv78AlertFrame", default);
        copilotAlertFrame.Stroke = 2.0f;
        copilotAlertFrame.TacticalCut = 6f;
        copilotAlertFrame.Paint(Color.clear, uiPalette.Hairline.WithAlpha(0.28f));
        AvLay.Fill(copilotAlertFrame.rectTransform, 2f);
        copilotAlert = new AlertPulseDriver(copilotAlertFrame, null, in uiPalette);

        copilotBrackets = CornerBracketsGraphic.Create(rootRt, "Sv78Brackets", 14f, 1.8f, uiPalette.Accent.WithAlpha(0.55f));
        AvLay.Fill(copilotBrackets.rectTransform, 4f);

        copilotGlitch = EmiGlitchOverlay.Create(rootRt, "Sv78BootGlitch", in uiPalette);
        Sv78PanelCanvas.SetLayerRecursive(canvas.gameObject, cockpitLayer);
        canvas.enabled = false;
    }

    internal void TriggerHitGlitch(float intensity = 0.72f, float duration = 0.36f)
    {
        if (lastPowered && bootEngine != null)
        {
            bootEngine.TriggerFault(Mathf.Clamp01(intensity));
            faultClearTimer = Mathf.Max(faultClearTimer, Mathf.Max(0.05f, duration));
            settled = false;
        }
        if (copilotGlitch != null) copilotGlitch.TriggerGlitch(intensity, duration, (uint)(Time.frameCount * 2654435761u));
    }

    private void Awake()
    {
        EnsurePalette();
        EnsureBlocks();
        fallbackTimeline = new BootTimeline(AircraftId.Sv78);
    }

    private void Start()
    {
        if (aircraft == null) return;
        drive = aircraft.GetComponent<Sv78Propulsion>();
        doors = aircraft.GetComponent<Sv78DoorAndHoistOps>();
        damage = aircraft.GetComponent<Sv78Damage>();
        stealth = aircraft.GetComponent<Sv78StealthSystems>();
        if (gearSelector != null) gearRest = gearSelector.localRotation;
        if (foldSelector != null) foldRest = foldSelector.localRotation;
        if (cockpitPart != null)
        {
            lastCockpitHp = cockpitPart.hitPoints;
            lastNacelleHealth = damage != null ? damage.NacelleHealth(0) + damage.NacelleHealth(1) : 2f;
        }
        if (!Application.isBatchMode && !GameManager.IsHeadless)
            MountBootCanvas();
    }

    // Sample one pose for all three faces. Keep the donor's live RenderTexture
    // and the independent power fades intact across seat and camera changes.
    private void UpdateInstruments()
    {
        Transform body = aircraft.transform;
        Vector3 up = body.InverseTransformDirection(Vector3.up);
        Vector3 forward = body.forward;
        float heading = Mathf.Repeat(Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg, 360f);
        var flight = new Vector4(aircraft.speed * 3.6f, Mathf.Max(0f, aircraft.radarAlt),
            aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f, heading);
        var attitude = new Vector4(up.x, up.y, up.z, 1f);
        var conversion = drive == null ? Vector4.zero :
            new Vector4(drive.TiltDeg, drive.RotorRpmRatio * 100f, drive.FoldDeg * (100f / 90f),
                        doors != null ? doors.DoorAmount : 0f);
        float gear = aircraft.gearState == LandingGear.GearState.LockedExtended ? 1f :
                     aircraft.gearState == LandingGear.GearState.LockedRetracted ? 0f : .5f;
        var systems = new Vector4(gear, drive != null ? drive.PilotLevers.z : 0f, 0f, 0f);
        Write(centerDisplayRenderer);
        Write(gaugesRenderer);
        Write(copilotDisplayRenderer);

        void Write(Renderer face)
        {
            if (face == null) return;
            face.GetPropertyBlock(dispBlock);
            dispBlock.SetVector(FlightId, flight);
            dispBlock.SetVector(AttitudeId, attitude);
            dispBlock.SetVector(DriveId, conversion);
            dispBlock.SetVector(SystemsId, systems);
            face.SetPropertyBlock(dispBlock);
        }
    }

    private void EnsureBlocks()
    {
        if (domeBlock == null) domeBlock = new MaterialPropertyBlock();
        if (rimBlock == null) rimBlock = new MaterialPropertyBlock();
        if (dispBlock == null) dispBlock = new MaterialPropertyBlock();
        if (lampBlock == null) lampBlock = new MaterialPropertyBlock();
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.deltaTime;
        bool inside = canopyIntRenderer != null && canopyIntRenderer.enabled;
        if (inside)
        {
            // The gear selector moves to the requested detent immediately.
            // The three annunciators stay amber until the gear actually locks.
            float requested = aircraft.gearState == LandingGear.GearState.LockedRetracted ||
                              aircraft.gearState == LandingGear.GearState.Retracting ? 1f : 0f;
            gearTravel = wasInside ? Mathf.MoveTowards(gearTravel, requested, dt * 6f) : requested;
            if (gearSelector != null)
                gearSelector.localRotation = gearRest * Quaternion.AngleAxis(10f * gearTravel, Vector3.right);
            if (foldSelector != null && drive != null)
                foldSelector.localRotation = foldRest * Quaternion.AngleAxis(-24f * Mathf.Clamp01(drive.FoldDeg / 90f), Vector3.right);
        }
        if (wasInside && !inside && aircraft.pilots != null)
        {
            // CameraCockpitState restores every donor pilot on view exit.
            // Keep the crew under the opaque shell hidden until they leave it.
            foreach (Pilot member in aircraft.pilots)
                if (member != null && !member.ejected && member.transform.IsChildOf(aircraft.transform))
                    member.TogglePilotVisibility(false);
        }
        wasInside = inside;

        if (bootEngine != null)
            bootEngine.UseDefaultAvUiSound = inside && GameManager.IsLocalAircraft(aircraft);

        bool detached = cockpitPart != null && cockpitPart.IsDetached();
        bool powered = !aircraft.disabled && aircraft.Ignition && !detached;
        if (powered != lastPowered)
        {
            lastPowered = powered;
            settled = false;
            if (!powered) faultClearTimer = 0f;
            if (bootEngine != null)
            {
                if (powered) bootEngine.TriggerBoot(fromCurrentProgress: true);
                else bootEngine.TriggerShutdown();
            }
            else if (fallbackTimeline != null)
            {
                if (powered) fallbackTimeline.TriggerBoot(fromCurrentProgress: true);
                else fallbackTimeline.TriggerShutdown();
            }
        }

        if (faultClearTimer > 0f)
        {
            faultClearTimer -= dt;
            if (faultClearTimer <= 0f)
            {
                faultClearTimer = 0f;
                if (bootEngine != null) bootEngine.ClearFault();
                settled = false;
            }
        }

        // Detect combat hits / damage to fire brief EMI glitch shimmer (ignore tiny scratches).
        float cockpitHp = cockpitPart != null ? cockpitPart.hitPoints : 100f;
        float nacelleHealth = damage != null ? damage.NacelleHealth(0) + damage.NacelleHealth(1) : 2f;
        if (lastCockpitHp >= 0f && (cockpitHp < lastCockpitHp - 1.5f || nacelleHealth < lastNacelleHealth - 0.05f))
            TriggerHitGlitch(0.70f, 0.36f);
        lastCockpitHp = cockpitHp;
        lastNacelleHealth = nacelleHealth;

        // Friendly DAIRCM lasing must never fault the XVS boot machine, pop BUS FAULT, or cloud Canopy_Int;
        // limit its feedback to the Danger alert border plus a subtle cosmetic copilot-display shimmer when inside.
        bool lasing = stealth != null && stealth.DaircmLasing;
        if (lasing && !lastLasing && inside && powered && copilotGlitch != null)
            copilotGlitch.TriggerGlitch(0.24f, 0.18f, (uint)(Time.frameCount * 2654435761u));
        lastLasing = lasing;

        if (bootCanvas != null)
        {
            bool showBootCanvas = inside && (powered || bootProgress > 0.002f);
            if (bootCanvas.enabled != showBootCanvas) bootCanvas.enabled = showBootCanvas;
        }

        if (inside && powered)
        {
            UpdateInstruments();
            if (copilotAlert != null)
            {
                AlertSeverity sev = lasing || (stealth != null && (stealth.DaircmOverheated || stealth.DrfmOverheated))
                    ? AlertSeverity.Danger
                    : ((drive != null && (drive.Phase == Sv78StopFoldPhase.TiltTransition || drive.Phase == Sv78StopFoldPhase.FeatherAndIndexStop)) ||
                       (aircraft.gearState == LandingGear.GearState.Extending || aircraft.gearState == LandingGear.GearState.Retracting)
                       ? AlertSeverity.Caution : AlertSeverity.Nominal);
                copilotAlert.SetSeverity(sev);
                copilotAlert.Step(dt);
            }
            if (copilotGlitch != null) copilotGlitch.Step(dt);
        }

        // Step unified boot state machine (zero-alloc early-out once settled Operational!)
        float health01 = cockpitPart != null ? Mathf.Clamp01(cockpitPart.hitPoints / 100f) : 1f;
        var telemetry = new BootTelemetry(powered: powered, damaged: detached, health01: health01, reducedMotion: AvMotion.ReducedMotion);
        BootFrameState frame;
        if (bootEngine != null)
        {
            bootEngine.Tick(dt, in telemetry);
            frame = bootEngine.CurrentState;
        }
        else
        {
            fallbackTimeline.Step(dt, telemetry);
            frame = fallbackTimeline.Current;
        }

        float prevProgress = bootProgress;
        // BootPhase.Faulted reports NormalizedProgress = 0.62f; never drop an already-clear XVS dome back into
        // the semi-opaque cyan iris range on a transient fault (ApplyBootState still applies ScreenFlicker).
        bool faulted = frame.Phase == BootPhase.Faulted;
        bootProgress = frame.IsDark ? 0f : (frame.IsOperational ? 1f : (faulted ? Mathf.Max(prevProgress, frame.NormalizedProgress) : frame.NormalizedProgress));
        bool progressMoved = Mathf.Abs(bootProgress - prevProgress) > 0.0005f;

        if (settled && !progressMoved && (!powered || !inside)) return;
        float gain = Mathf.Lerp(.44f, 1f, Sv78CockpitNightLights.Daylight());
        if (settled && !progressMoved && Mathf.Abs(gain - panelGain) < .005f) return;
        panelGain = gain;
        settled = (powered && frame.IsOperational) || (!powered && frame.IsDark);

        ApplyBootState(bootProgress, in frame);
    }

    private void ApplyBootState(float t, in BootFrameState frame)
    {
        EnsureBlocks();

        // 1) Inside-only virtual window dome (`Canopy_Int`):
        //    t = 0.00..0.28: opaque obsidian matte black (alpha = 1.0) energizing to cyan bus backlight
        //    t = 0.28..0.72: smooth cyan optical iris fade (alpha 1.0 -> 0.42)
        //    t = 0.72..1.00: pass-through reveal (alpha 0.42 -> 0.06)
        if (canopyIntRenderer != null)
        {
            Color tint;
            if (t <= 0.28f)
            {
                float wake = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.04f, 0.28f, t));
                tint = Color.Lerp(obsidianDarkTint, busWakeTint, wake);
                tint.a = 1.0f;
            }
            else if (t <= 0.72f)
            {
                float iris = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.72f, t));
                tint = Color.Lerp(busWakeTint, opticalIrisTint, iris);
                tint.a = Mathf.Lerp(1.0f, IrisMidAlpha, iris);
            }
            else
            {
                float clear = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.72f, 1.00f, t));
                tint = Color.Lerp(opticalIrisTint, clearPassThroughTint, clear);
                tint.a = Mathf.Lerp(IrisMidAlpha, ClearOutsideAlpha, clear);
            }
            float flick = frame.Phase == BootPhase.Faulted ? frame.ScreenFlicker : 1f;
            domeBlock.SetColor(ShaderIds.BaseColor, ScaleRgb(tint, flick, tint.a));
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

            rimBlock.SetColor(ShaderIds.EmissionColor, ScaleRgb(rimCyanColor, pulse * panelGain, 1f));
            glowRimRenderer.SetPropertyBlock(rimBlock);
        }

        // 3) Staged sequential power-up of Center LAD, Cheek OLEDs, Copilot LAD, Auxiliary Gauges & Console Lamps
        //    (Tacscreen MPB wakeup and automatic release on Operational are driven directly by AircraftBootSequence.)
        SetEmissiveBrightness(centerDisplayRenderer, dispBlock, Mathf.InverseLerp(0.24f, 0.56f, t), DisplayNominalEmission, preserveBlock: true);
        SetEmissiveBrightness(sidePanelL, dispBlock, Mathf.InverseLerp(0.32f, 0.64f, t), DisplayNominalEmission, preserveBlock: true);
        SetEmissiveBrightness(copilotDisplayRenderer, dispBlock, Mathf.InverseLerp(0.38f, 0.70f, t), DisplayNominalEmission, preserveBlock: true);
        SetEmissiveBrightness(sidePanelR, dispBlock, Mathf.InverseLerp(0.44f, 0.76f, t), DisplayNominalEmission, preserveBlock: true);
        SetEmissiveBrightness(gaugesRenderer, dispBlock, Mathf.InverseLerp(0.30f, 0.74f, t), DisplayNominalEmission, preserveBlock: true);
        SetEmissiveBrightness(keyLegends, lampBlock, Mathf.InverseLerp(.08f, .38f, t), .90f, preserveBlock: false);
        SetEmissiveBrightness(browRenderer, lampBlock, Mathf.InverseLerp(0.30f, 0.74f, t), DisplayNominalEmission, preserveBlock: false);
        SetEmissiveBrightness(lampsRenderer, lampBlock, Mathf.InverseLerp(0.10f, 0.52f, t), LampsNominalEmission, preserveBlock: false);
        SetEmissiveBrightness(selectorHub, lampBlock, Mathf.InverseLerp(.10f, .52f, t), .92f, preserveBlock: false);
    }

    private void SetEmissiveBrightness(Renderer r, MaterialPropertyBlock block, float level, float nominalIntensity, bool preserveBlock)
    {
        if (r == null || block == null) return;
        float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(level)) * nominalIntensity * panelGain;
        if (preserveBlock) r.GetPropertyBlock(block);
        block.SetColor(ShaderIds.EmissionColor, ScaleRgb(Color.white, e, 1f));
        r.SetPropertyBlock(block);
    }

    private static Color ScaleRgb(Color c, float mul, float alpha)
    {
        c.r *= mul;
        c.g *= mul;
        c.b *= mul;
        c.a = Mathf.Clamp01(alpha);
        return c;
    }
}

/// <summary>
/// Utility for placing zero-alloc world-space UI canvases flush against inclined cockpit panel meshes.
/// </summary>
internal static class Sv78PanelCanvas
{
    internal static Canvas Create(Transform anchor, string name, float canvasW, float canvasH, float standOffM, int layer, int sortingOrder)
    {
        if (anchor == null) return null;
        Quaternion orientation = Quaternion.identity;
        Vector3 localCenter = Vector3.zero;
        float panelW = 0.28f;
        float panelH = 0.28f;

        if (anchor.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null && filter.sharedMesh.isReadable)
        {
            Vector3[] normals = filter.sharedMesh.normals;
            Vector3[] verts = filter.sharedMesh.vertices;
            if (normals != null && normals.Length > 0 && verts != null && verts.Length > 0)
            {
                orientation = Quaternion.LookRotation(-normals[0], Vector3.up);
                Quaternion inv = Quaternion.Inverse(orientation);
                Vector3 first = inv * verts[0];
                float minX = first.x, maxX = first.x, minY = first.y, maxY = first.y, avgZ = 0f;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 p = inv * verts[i];
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                    avgZ += p.z;
                }
                avgZ /= verts.Length;
                localCenter = orientation * new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, avgZ - standOffM);
                panelW = Mathf.Max(0.06f, maxX - minX);
                panelH = Mathf.Max(0.06f, maxY - minY);
            }
        }
        else
        {
            localCenter = orientation * (Vector3.back * standOffM);
        }

        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        go.layer = layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(anchor, false);
        rt.SetLocalPositionAndRotation(localCenter, orientation);
        rt.sizeDelta = new Vector2(canvasW, canvasH);
        rt.localScale = new Vector3(panelW / canvasW, panelH / canvasH, 1f);

        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = sortingOrder;
        return canvas;
    }

    internal static void SetLayerRecursive(GameObject root, int layer)
    {
        if (root == null) return;
        root.layer = layer;
        Transform t = root.transform;
        for (int i = 0; i < t.childCount; i++)
            SetLayerRecursive(t.GetChild(i).gameObject, layer);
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
    private (Sv78FlightRequestMode Mode, Sv78StopFoldPhase Phase, int Tilt, int Rpm, int Fold, int Power)? shownDrive;
    private float nextUpdate;
    private bool dark;

    private static Color CyanColor;
    private static Color InstrumentWhite;
    private static Color AmberColor;
    private static Color GreenColor;
    private static bool colorsReady;

    private static void EnsureColors()
    {
        if (colorsReady) return;
        colorsReady = true;
        CockpitThemePalette p = CockpitThemePalette.Resolve(CockpitThemePreset.Sv78Tiltrotor);
        CyanColor = p.Primary;
        InstrumentWhite = p.Ink;
        AmberColor = p.Caution;
        GreenColor = p.Ready;
    }

    internal static void Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer, Sv78XvsBootSequence bootSeq = null)
    {
        if (!nodes.TryGetValue("CopilotDisplay", out Transform anchor) || anchor == null) return;

        Renderer probe = anchor.GetComponent<Renderer>();
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (font == null) return;

        EnsureColors();
        var host = new GameObject("Sv78StopFoldSynoptic") { layer = cockpitLayer };
        host.transform.SetParent(anchor, false);
        // FBX bakes the display inclination into its vertices. Follow the actual
        // surface so the upper and lower lines stay above it from either seat.
        Quaternion orientation = Quaternion.identity;
        if (anchor.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null && filter.sharedMesh.isReadable)
        {
            Vector3[] normals = filter.sharedMesh.normals;
            if (normals.Length > 0) orientation = Quaternion.LookRotation(-normals[0], Vector3.up);
        }
        host.transform.SetLocalPositionAndRotation(orientation * (Vector3.back * 0.0045f), orientation);

        Sv78StopFoldSynoptic syn = host.AddComponent<Sv78StopFoldSynoptic>();
        syn.aircraft = aircraft;
        syn.cockpitPart = cockpitPart;
        syn.visibilityProbe = probe;
        syn.bootSequence = bootSeq;
        // Centre each pair of lines above its own 206 px strip and travel bar.
        syn.primaryReadout = CreateText(font, "Sv78PropSyn", host.transform, new Vector3(0f, .081f, 0f), .00125f, CyanColor, cockpitLayer, 15f, 42f);
        syn.stealthReadout = CreateText(font, "Sv78StealthSyn", host.transform, new Vector3(0f, .003f, 0f), .00125f, InstrumentWhite, cockpitLayer, 15f, 42f);
        syn.dvepsReadout = CreateText(font, "Sv78DvepsSyn", host.transform, new Vector3(0f, -.075f, 0f), .00125f, GreenColor, cockpitLayer, 15f, 42f);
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
        if (primaryReadout == null) return;
        bool visible = visibilityProbe != null && visibilityProbe.enabled && visibilityProbe.gameObject.activeInHierarchy;
        bool powered = aircraft != null && cockpitPart != null && !aircraft.disabled && aircraft.Ignition && !cockpitPart.IsDetached();
        if (!visible || !powered)
        {
            if (!dark)
            {
                primaryReadout.text = string.Empty;
                shownDrive = null;
                if (stealthReadout != null) stealthReadout.text = string.Empty;
                if (dvepsReadout != null) dvepsReadout.text = string.Empty;
                dark = true;
            }
            return;
        }

        float gain = bootSequence != null ? bootSequence.LabelGain : 1f;
        Color Lit(Color ink)
        {
            ink.r *= gain;
            ink.g *= gain;
            ink.b *= gain;
            ink.a = 1f;
            return ink;
        }
        bool booting = bootSequence != null && bootSequence.IsBooting;
        if (!booting && propulsion != null)
        {
            bool trans = propulsion.Phase == Sv78StopFoldPhase.TiltTransition || propulsion.Phase == Sv78StopFoldPhase.FeatherAndIndexStop;
            primaryReadout.color = Lit(trans ? AmberColor : CyanColor);
            RefreshDrive();
        }

        // The remaining text is independent of the pilot's live drive strip.
        if (!dark && Time.unscaledTime < nextUpdate) return;
        nextUpdate = Time.unscaledTime + 0.10f;
        dark = false;
        if (booting)
        {
            shownDrive = null;
            int pct = Mathf.RoundToInt(bootSequence.BootProgress * 100f);
            primaryReadout.color = Lit(CyanColor);
            primaryReadout.text = bootSequence.BootStageText;
            if (stealthReadout != null)
            {
                stealthReadout.color = Lit(AmberColor);
                stealthReadout.text = "BOOT PROGRESS: " + pct + "%";
            }
            if (dvepsReadout != null)
            {
                dvepsReadout.color = Lit(GreenColor);
                dvepsReadout.text = "SYSTEM SELF-TEST";
            }
            return;
        }

        // Keep ground drift in view even with the wheels up during a hover.
        bool approach = aircraft.gearState != LandingGear.GearState.LockedRetracted ||
                        (propulsion != null && propulsion.Phase == Sv78StopFoldPhase.VtolHover) ||
                        (ops != null && (ops.DoorAmount > .001f || ops.HoistDeployed));
        if (stealthReadout != null && (approach || stealth == null))
        {
            stealthReadout.color = Lit(InstrumentWhite);
            stealthReadout.text = ApproachReadout();
        }
        else if (stealthReadout != null)
        {
            string qcl = stealth.DaircmLasing ? "LASING!" : (stealth.DaircmOverheated ? "COOL" : "ARM " + Mathf.RoundToInt(stealth.DaircmCharge * 100f) + "%");
            string emc = stealth.DrfmOverheated ? "COOL" : Sv78StealthSystems.EmconLabel(stealth.EffectiveEmcon);
            stealthReadout.color = Lit(stealth.DaircmLasing ? AmberColor : InstrumentWhite);
            stealthReadout.text = "RCS " + stealth.LiveRcs.ToString("0.000") + " [" + emc + "]\nDAIRCM " + qcl + " | Q-ROT " + (stealth.QuietRotor ? "ON" : "OFF");
        }

        if (dvepsReadout != null)
        {
            float travel = ops != null ? ops.DoorAmount : 0f;
            string dr = ops == null ? "---" : travel >= .999f ? "OPEN" :
                travel > .001f ? Mathf.Clamp(Mathf.RoundToInt(travel * 100f), 1, 99) + "%" :
                ops.DoorsBlockedReason != null ? "LOCK" : "SHUT";
            string gear = aircraft.gearState switch
            {
                LandingGear.GearState.LockedExtended => "DOWN",
                LandingGear.GearState.LockedRetracted => "UP",
                LandingGear.GearState.Extending => "EXT",
                LandingGear.GearState.Retracting => "RET",
                _ => "---"
            };
            // A missing surface sample is not a measured zero-degree slope.
            string lz = LandingReadout();
            bool moving = aircraft.gearState == LandingGear.GearState.Extending || aircraft.gearState == LandingGear.GearState.Retracting;
            dvepsReadout.color = Lit(moving || travel > .001f || (ops != null && ops.HoistDeployed) ? AmberColor : GreenColor);
            string hoist = ops == null ? "---" : ops.HoistDeployed ? "OUT" : "STOW";
            dvepsReadout.text = "GEAR   " + gear + "<pos=50%>DOOR " + dr + "\nHOIST  " + hoist + "<pos=50%>" + lz;
        }
    }

    private void RefreshDrive()
    {
        // Match the shader's integer drums on this frame. During steady
        // flight no strings or TMP geometry need to be rebuilt.
        static int Drum(float value) => Mathf.FloorToInt(Mathf.Abs(value) + .5f);
        var state = (Mode: propulsion.RequestMode, propulsion.Phase, Tilt: Drum(propulsion.TiltDeg),
            Rpm: Drum(propulsion.RotorRpmRatio * 100f), Fold: Drum(propulsion.FoldDeg * (100f / 90f)),
            Power: Drum(propulsion.PilotLevers.z * 100f));
        if (shownDrive.HasValue && shownDrive.Value == state) return;
        shownDrive = state;
        string mode = Sv78Propulsion.ModeLabel(state.Mode);
        string phase = Sv78Propulsion.PhaseLabel(state.Phase);
        // Reserve the hundreds digit so changing power never shifts the unit.
        primaryReadout.text = $"MODE {mode}<pos=37%>{phase}<pos=68%>PWR  {state.Power,3}%" +
            $"\nTILT {state.Tilt,2}°<pos=37%>RPM {state.Rpm,3}%<pos=68%>FOLD {state.Fold,3}%";
    }

    private string ApproachReadout()
    {
        int height = Mathf.Max(0, Mathf.RoundToInt(aircraft.radarAlt));
        if (aircraft.rb == null) return $"AGL {height,5}<size=82%> M</size><pos=50%>V/S     ---\nDRIFT ---";

        // Resolve speed over ground along the heading, not the tilted body.
        // A vertical descent while pitched or banked must show zero drift.
        Vector3 velocity = aircraft.rb.linearVelocity;
        Vector3 forward = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);
        if (forward.sqrMagnitude < .0001f)
            forward = Vector3.Cross(aircraft.transform.right, Vector3.up);
        forward.Normalize();
        float fore = Vector3.Dot(velocity, forward);
        float side = Vector3.Dot(velocity, Vector3.Cross(Vector3.up, forward));
        // Reserve five cells for speed and keep both decimal points in each
        // column aligned. Smaller units leave a gap even for "RIGHT 100.0".
        string climb = velocity.y.ToString(Mathf.Abs(velocity.y) < 99.95f ? "+0.0;-0.0;0.0" : "+0;-0;0",
            System.Globalization.CultureInfo.InvariantCulture);
        return $"AGL {height,5}<size=82%> M</size><pos=50%>V/S   {climb,5}<size=82%> M/S</size>\n" +
               Drift(fore, "FWD", "AFT", "F/A", 3) + "<pos=50%>" + Drift(side, "RIGHT", "LEFT", "L/R", 5);
    }

    private static string Drift(float speed, string positive, string negative, string still, int labelWidth)
    {
        int tenths = Mathf.RoundToInt(Mathf.Abs(speed) * 10f);
        string direction = tenths == 0 ? still : speed > 0f ? positive : negative;
        return $"{direction.PadRight(labelWidth)} {tenths / 10,3}.{tenths % 10}<size=82%> M/S</size>";
    }

    private string LandingReadout()
    {
        if (stealth == null) return "---";
        int slope = Mathf.RoundToInt(stealth.LzSlopeDeg);
        return stealth.LzStatusText switch
        {
            "STANDBY" or "NO RETURN" or "HIGH AGL" => "<color=#BDD4DB>" + stealth.LzStatusText + "</color>",
            "WATER - NO ROPE" => "<color=#FFC153>WATER NO ROPE</color>",
            "SLOPE CAUTION" => $"<color=#FFC153>CAUTION {slope}°</color>",
            "UNSAFE SLOPE" => $"<color=#FF6956>UNSAFE {slope}°</color>",
            "FAST-ROPE / LAND" => $"ROPE/LAND {slope}°",
            "FAST-ROPE OK" => $"ROPE OK {slope}°",
            _ => stealth.LzStatusText + " " + slope + "°"
        };
    }

    private static TextMeshPro CreateText(TMP_FontAsset font, string name, Transform parent, Vector3 localPos, float scale, Color color, int layer, float fontSize, float height)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro)) { layer = layer };
        TextMeshPro tmp = go.GetComponent<TextMeshPro>();
        tmp.rectTransform.SetParent(parent, false);
        tmp.rectTransform.SetLocalPositionAndRotation(localPos, Quaternion.identity);
        tmp.rectTransform.localScale = Vector3.one * scale;
        tmp.rectTransform.sizeDelta = new Vector2(266f, height);
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 11f;
        tmp.fontSizeMax = fontSize;
        tmp.isOrthographic = true;
        tmp.richText = true;
        tmp.alignment = TextAlignmentOptions.Left;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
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
            Vector2[] positions =
            {
                new Vector2(0f, 52f),    // 0: Chin 30mm Stealth Turret
                new Vector2(-26f, -6f),  // 1: Left Inboard Wing
                new Vector2(26f, -6f),   // 2: Right Inboard Wing
                new Vector2(-48f, -12f), // 3: Left Mid-Wing
                new Vector2(48f, -12f),  // 4: Right Mid-Wing
                new Vector2(0f, -24f),   // 5: Pressurised Cabin
            };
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
                    Vector2 pos = i < positions.Length ? positions[i] : new Vector2(0f, -34f);
                    if (imgs != null)
                        for (int m = 0; m < imgs.Length; m++)
                            if (imgs[m] != null)
                            {
                                imgs[m].rectTransform.anchoredPosition = pos;
                                imgs[m].rectTransform.sizeDelta = new Vector2(10f, 9f);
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
            StatusDisplay status = prefab.GetComponent<StatusDisplay>();
            if (status != null)
            {
                Sprite diagram = LoadStoresProfile();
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
                    status.statusDisplays = new List<PartStatusDisplay>();
                }
            }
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
