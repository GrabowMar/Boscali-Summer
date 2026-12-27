using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

/// <summary>
/// Windowless Armored XVS-4K Panoramic Virtual Cockpit for RH-68 «Sparrowhawk» (AAA Remake):
///  - Exterior (`exteriorRenderers`): 100% OPAQUE solid FSS-RAM armor shell + all 6 interlocking `CanopyPlate_*`
///    and `Canopy_LockStrip` (ZERO screens/interior visible outside, ZERO 1st-person hull/VLS leakage!).
///  - Interior (`cockpitRenderers`, cockpitLayer ONLY, shadows OFF): full-dome 220° XVS-4K optical iris (`Canopy_Int`,
///    hairline `XVS_GlowRim`), pristine live native `Tacscreen` (fixed via runtime `Rh68LiveTacScreenBinder` — never
///    pre-cloned under inactive `prefabHolder` and immune to vanilla `BootHandler` blackout!), plus 3 opaque `#04080E`
///    `AircraftCockpitUiKit` MFDs (`CenterSysDisplay`, `XVS_SidePanel_L`, `XVS_SidePanel_R`) and cloned `fixedSeat_armor`.
/// </summary>
internal static class Rh68Cockpit
{
    private const float StickPivotDrop = 0.045f;
    private const float ThrottleTravel = 0.12f;

    // Exact 1st-person zero-leak exterior hide list (#40 + #66 6-plate canopy).
    private static readonly string[] ExteriorHideNodes =
    {
        "Canopy",
        "Canopy_Frame",
        "BS_RH68_Radome",
        "Int_RadarDish",
        "BS_RH68_Fuselage_Nose",
        "BS_RH68_Fuselage_Cockpit",
        "BS_RH68_ChineLEDs",
        "BS_RH68_DAS_Ports",
        "NoseVlsDoor",
        "NoseVlsCells",
        "GearWell_F",
        "EoIrGimbal",
        "EoIrPitch",
        "ChinGunDoor_L",
        "ChinGunDoor_R",
        "ChinGunYoke",
        "ChinGunPitch",
        "ChinGunBarrels",
    };

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = AircraftCockpitUiKit.ResolvePart(nodes, "BS_RH68_Fuselage_Cockpit", "BS_RH68_Fuselage_Center");
        if (cockpit == null || cockpitPart == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("RH-68 Sparrowhawk requires native cockpit, damage part, and pilot.");

        aircraft.cockpit = cockpitPart;
        Renderer[] pilotSkin = SeatPilot(aircraft, cockpitPart, nodes);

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
            throw new InvalidOperationException("RH-68 Sparrowhawk Tacscreen is missing native material binding.");

        int cockpitLayer = oldScreen.gameObject.layer;
        screen.sharedMaterial = oldScreen.sharedMaterial;
        cockpit.tacScreenRender = screen;
        cockpit.aircraft = aircraft;

        // Keep cockpit.tacScreenUIPrefab pristine (matches CB-43 & Nightjar so native TacScreen Canvas/Camera
        // renders live edge-to-edge without pre-clone scale collapse), and bind stores/nozzle/BootHandler at runtime!
        Rh68LiveTacScreenBinder.Install(aircraft, cockpit);
        Rh68StatusDisplay.RefitMapAndStatus(aircraft, parameters);

        BindControls(aircraft, cockpit, nodes);
        if (nodes.TryGetValue("MissileWarning_Lamp", out Transform warnTf) && warnTf != null)
            AircraftCockpitUiKit.BindWarning(aircraft, warnTf.GetComponent<Renderer>(), cockpitLayer);

        BindCanopy(aircraft, cockpitPart, nodes);
        BindLighting(aircraft, cockpit, cockpitPart, nodes, cockpitLayer);
        Rh68XvsBootSequence bootSeq = Rh68XvsBootSequence.Install(aircraft, cockpitPart, nodes, cockpitLayer, pilotSkin);
        Rh68Synoptics.Install(aircraft, cockpitPart, nodes, cockpitLayer, bootSeq);

        ConfigureWindowlessXvsVisibility(aircraft, cockpitPart, nodes, cockpitLayer);
    }

    /// <returns>The pilot's renderers, hidden while the canopy is sealed.</returns>
    private static Renderer[] SeatPilot(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        if (!nodes.TryGetValue("pilot", out Transform seatAnchor) || seatAnchor == null)
            throw new InvalidOperationException("RH-68 Sparrowhawk missing pilot anchor.");

        TryInstallBasegameHeloSeat(nodes);

        Pilot pilot = aircraft.pilots[0];
        for (int i = 1; i < aircraft.pilots.Length; i++)
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { pilot };

        var hidden = new List<Renderer>();
        if (pilot != null)
        {
            pilot.transform.SetParent(seatAnchor, false);
            pilot.transform.localScale = Vector3.one * 0.94f;
            pilot.transform.SetPositionAndRotation(seatAnchor.position - aircraft.transform.up * 0.04f, aircraft.transform.rotation);
            pilot.aircraft = aircraft;
            pilot.unitPart = cockpitPart;
            if (pilot.pilotCollider != null) pilot.pilotCollider.enabled = true;
            // Under solid opaque FSS-RAM canopy, pilot body stays strictly hidden from outside until ejected!
            foreach (Renderer r in pilot.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled) continue;
                r.enabled = false;
                hidden.Add(r);
            }
        }
        return hidden.ToArray();
    }

    private static void TryInstallBasegameHeloSeat(Dictionary<string, Transform> nodes)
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

        if (!nodes.TryGetValue("EjectionSeat", out Transform seatTf) || seatTf == null) return;
        if (seatTf.TryGetComponent(out Renderer placeholder) && placeholder != null)
            placeholder.enabled = false;

        Bounds b = srcFilter.sharedMesh.bounds;
        const float seatScale = 0.90f;
        Vector3 seatOffset = new Vector3(-b.center.x * seatScale, -b.min.y * seatScale, -b.center.z * seatScale - 0.03f);

        var host = new GameObject("EjectionSeat_BasegameHeloSeat");
        host.transform.SetParent(seatTf, false);
        host.transform.localPosition = seatOffset;
        host.transform.localRotation = Quaternion.identity;
        host.transform.localScale = Vector3.one * seatScale;
        host.AddComponent<MeshFilter>().sharedMesh = srcFilter.sharedMesh;
        MeshRenderer mr = host.AddComponent<MeshRenderer>();
        mr.sharedMaterials = srcRenderer.sharedMaterials;
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        Transform stickNode = nodes.TryGetValue("Stick", out Transform st) ? st : null;
        Transform throttleNode = nodes.TryGetValue("Throttle", out Transform th) ? th : null;

        if (stickNode != null)
        {
            Transform stickMotion = AircraftCockpitUiKit.MotionPivot(stickNode, aircraft, "Rh68StickMotion", -aircraft.transform.up * StickPivotDrop);
            cockpit.joysticks = new[] { new Cockpit.Joystick { transform = stickMotion, range = 10f } };
        }
        if (throttleNode != null)
        {
            Transform throttleMotion = AircraftCockpitUiKit.MotionPivot(throttleNode, aircraft, "Rh68ThrottleMotion", Vector3.zero);
            if (throttleMotion.parent != null)
                throttleMotion.parent.position -= aircraft.transform.forward * (ThrottleTravel * 0.5f);
            cockpit.throttles = new[] { new Cockpit.Throttle { transform = throttleMotion, rotation = false, motion = true, range = ThrottleTravel } };
        }

        if (stickNode != null && throttleNode != null &&
            aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null &&
            nodes.TryGetValue("CamPoint", out Transform eye) && eye != null)
        {
            var controls = eye.gameObject.AddComponent<CockpitSeatControls>();
            controls.occupant = aircraft.pilots[0];
            controls.stick = stickNode;
            controls.throttle = throttleNode;
            controls.stickOnRight = true;
            controls.shadedSuit = true;
        }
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
            throw new InvalidOperationException("RH-68 Sparrowhawk requires native canopy ejection system.");

        for (int i = 0; i < donors.Length; i++)
            if (donors[i] != null && donors[i] != canopy) Object.DestroyImmediate(donors[i]);

        if (!nodes.TryGetValue("Canopy", out Transform fssShell) || fssShell == null)
            throw new InvalidOperationException("RH-68 Sparrowhawk missing Canopy node.");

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

        var shellList = new List<Renderer>(10);
        foreach (Renderer r in fssShell.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !r.enabled) continue;
            string n = r.name;
            if (n.EndsWith("_LOD", StringComparison.Ordinal) || n == "Canopy_Int" || n == "Canopy_Frame_Int")
                continue;
            shellList.Add(r);
        }
        Bounds bounds = Rh68Template.ComputeLocalBounds(fssShell, shellList.ToArray());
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
        foreach (BuildingLights bl in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            if (bl == null) continue;
            bl.renderers = Array.Empty<Renderer>();
            if (bl.lights == null) continue;
            foreach (Light old in bl.lights)
                if (old != null) old.enabled = false;
            bl.lights = Array.Empty<Light>();
        }

        Light consoleLight = null;
        if (nodes.TryGetValue("CamPoint", out Transform eye) && eye != null)
        {
            var go = new GameObject("Rh68ConsoleLight") { layer = cockpitLayer };
            go.transform.SetParent(cockpitPart.transform, false);
            go.transform.position = eye.position + aircraft.transform.TransformDirection(new Vector3(0f, 0.08f, 0.22f));
            Light light = go.AddComponent<Light>();
            light.enabled = false;
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.cullingMask = 1 << cockpitLayer;
            light.range = 1.65f;
            light.color = new Color(0.84f, 0.94f, 0.98f);
            light.intensity = 0.62f;
            consoleLight = light;
        }

        var controller = cockpit.gameObject.AddComponent<WindowlessCockpitNightLights>();
        controller.Bind(aircraft, cockpitPart, cockpit.tacScreenRender, consoleLight != null ? new[] { consoleLight } : Array.Empty<Light>());
    }

    private static void ConfigureWindowlessXvsVisibility(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        var insideList = new List<Renderer>(36);
        var insideSet = new HashSet<Renderer>();
        void AddInside(Renderer r) { if (r != null && insideSet.Add(r)) insideList.Add(r); }

        if (nodes.TryGetValue("Cockpit", out Transform cockpitNode) && cockpitNode != null)
        {
            foreach (Renderer r in cockpitNode.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string n = r.name;
                if (n.EndsWith("_LOD", StringComparison.Ordinal) || n == "Cockpit_Ext" || n == "MissileWarning_Lamp" ||
                    n == "pilot" || n.StartsWith("pilot_", StringComparison.Ordinal))
                    continue;
                if (n == "EjectionSeat" && !r.enabled && r.transform.Find("EjectionSeat_BasegameHeloSeat") != null)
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

        if (nodes.TryGetValue("Canopy_Int", out Transform canInt) && canInt != null) AddInside(canInt.GetComponent<Renderer>());
        if (nodes.TryGetValue("Canopy_Frame_Int", out Transform cfInt) && cfInt != null)
            foreach (Renderer r in cfInt.GetComponentsInChildren<Renderer>(true))
                if (r != null && !r.name.EndsWith("_LOD", StringComparison.Ordinal)) AddInside(r);

        var exteriorList = new List<Renderer>(ExteriorHideNodes.Length + 8);
        var exteriorSet = new HashSet<Renderer>();
        for (int i = 0; i < ExteriorHideNodes.Length; i++)
        {
            string nodeKey = ExteriorHideNodes[i];
            if (!nodes.TryGetValue(nodeKey, out Transform tf) || tf == null) continue;
            if (nodeKey == "Canopy" || nodeKey == "Canopy_Frame")
            {
                foreach (Renderer r in tf.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || !r.enabled || insideSet.Contains(r)) continue;
                    if (r.name.EndsWith("_LOD", StringComparison.Ordinal)) continue;
                    if (exteriorSet.Add(r)) exteriorList.Add(r);
                }
            }
            else
            {
                Renderer r = tf.GetComponent<Renderer>();
                if (r != null && !insideSet.Contains(r) && exteriorSet.Add(r))
                    exteriorList.Add(r);
            }
        }

        int extLayer = cockpitPart.gameObject.layer;
        for (int i = 0; i < insideList.Count; i++)
        {
            insideList[i].gameObject.layer = cockpitLayer;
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
}

/// <summary>
/// Runtime live `TacScreen` binder attached on `Cockpit` (runs synchronously right after `Cockpit_OnAircraftInitialize`,
/// BEFORE `BootHandler.Start()` and `PylonIndicator.Start()`).
/// </summary>
internal sealed class Rh68LiveTacScreenBinder : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Cockpit cockpit;
    private TacScreen boundScreen;
    private Rh68TacticalVector vectorCaption;

    internal static void Install(Aircraft aircraft, Cockpit cockpit)
    {
        if (GameManager.IsHeadless || aircraft == null || cockpit == null) return;
        Rh68LiveTacScreenBinder binder = cockpit.gameObject.AddComponent<Rh68LiveTacScreenBinder>();
        binder.aircraft = aircraft;
        binder.cockpit = cockpit;

        GameObject page = cockpit.tacScreenUIPrefab;
        PylonIndicator donor = page != null ? page.GetComponentInChildren<PylonIndicator>(true) : null;
        HardpointSet[] stations = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
        if (donor != null && donor.pylonElementSets != null && stations != null)
            AircraftCockpitUiKit.NumberStations(stations, stations.Length);
    }

    private void Awake()
    {
        if (cockpit == null) cockpit = GetComponent<Cockpit>();
        if (aircraft == null) aircraft = GetComponentInParent<Aircraft>();
        if (aircraft != null) aircraft.onInitialize += TryBindLiveTacScreen;
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onInitialize -= TryBindLiveTacScreen;
    }

    private void LateUpdate()
    {
        if (boundScreen == null && cockpit != null)
            TryBindLiveTacScreen();
        if (vectorCaption != null)
            vectorCaption.RefreshCaption();
    }

    private void TryBindLiveTacScreen()
    {
        if (cockpit == null || aircraft == null) return;
        TacScreen live = cockpit.GetComponentInChildren<TacScreen>(true);
        if (live == null || live == boundScreen) return;
        boundScreen = live;

        foreach (BootHandler bh in live.GetComponentsInChildren<BootHandler>(true))
            if (bh != null) bh.enabled = false;
        foreach (CanvasGroup cg in live.GetComponentsInChildren<CanvasGroup>(true))
            if (cg != null && cg.alpha < 0.99f) cg.alpha = 1f;

        XvsDomeBootDriver.CloseHudLoadingPanel();

        PylonIndicator indicator = live.GetComponentInChildren<PylonIndicator>(true);
        if (indicator != null)
        {
            Sprite profileSprite = Rh68StatusDisplay.LoadStoresProfile();
            Image profile = indicator.GetComponent<Image>();
            if (profile != null && profileSprite != null)
            {
                profile.sprite = profileSprite;
                profile.color = Color.white;
                profile.preserveAspect = true;
            }
            if (indicator.pylonElementSets != null)
                Rh68StatusDisplay.RefitPylonSets(aircraft, indicator, profile);
        }

        NozzleGauge gauge = live.GetComponentInChildren<NozzleGauge>(true);
        if (gauge != null && gauge.label != null)
        {
            if (aircraft.TryGetComponent(out Rh68Propulsion prop) && prop != null)
            {
                gauge.sourceName = aircraft.gameObject.name;
                gauge.inputRange = -Rh68Propulsion.CruiseSwivelLimit;
                gauge.system = prop;
            }
            vectorCaption = gauge.GetComponent<Rh68TacticalVector>();
            if (vectorCaption == null) vectorCaption = Rh68TacticalVector.Attach(gauge);
            if (vectorCaption != null) vectorCaption.Bind(aircraft);
        }
    }
}

internal sealed class Rh68XvsBootSequence : XvsDomeBootDriver
{
    private const float LampsNominalEmission = 1.35f;

    [SerializeField] private Renderer glowRimRenderer;
    [SerializeField] private Renderer sidePanelL;
    [SerializeField] private Renderer sidePanelR;
    [SerializeField] private Renderer lampsRenderer;
    [SerializeField] private Transform evSwitch;
    [SerializeField] private Renderer[] pilotRenderers;

    private Quaternion evRest;
    private float evDetent;
    private MaterialPropertyBlock rimBlock;
    private Color rimGlowColor;

    private Rh68Propulsion drive;
    private Rh68Damage damage;
    private Rh68StealthSystems stealth;
    private Rh68WeaponBays bays;
    private bool pilotShown;
    private float lastHealthSum = -1f;
    private bool lastLasing;

    protected override AircraftId BootAircraftId => AircraftId.Rh68;
    protected override string BootObjectPrefix => "Rh68";
    protected override Transform BootCanvasAnchor => centerDisplayRenderer != null ? centerDisplayRenderer.transform : null;
    protected override bool ReleaseTacscreenBlockManually => true;
    protected override string Stage1Text => "XVS-4K BUS INIT...\nHYBRID-EV BUS ONLINE";
    protected override string Stage2Text => "6x DAS OPTICS SYNC\nOSTR / SHURIKEN BIT OK";
    protected override string Stage3Text => "OPTICAL PASS-THROUGH\nCCA MESH READY";

    internal static Rh68XvsBootSequence Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer, Renderer[] pilotRenderers)
    {
        if (aircraft == null) return null;
        Rh68XvsBootSequence seq = aircraft.gameObject.AddComponent<Rh68XvsBootSequence>();
        seq.aircraft = aircraft;
        seq.cockpitPart = cockpitPart;
        seq.canopyIntRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Canopy_Int");
        seq.glowRimRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "XVS_GlowRim");
        seq.tacscreenRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Tacscreen");
        seq.centerDisplayRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "CenterSysDisplay");
        seq.sidePanelL = AircraftCockpitUiKit.FindRenderer(nodes, "XVS_SidePanel_L");
        seq.sidePanelR = AircraftCockpitUiKit.FindRenderer(nodes, "XVS_SidePanel_R");
        seq.gaugesRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Cockpit_Emit_Gauges");
        seq.lampsRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Cockpit_Emit_Lamps");
        nodes.TryGetValue("Cockpit_GearLever", out seq.gearLever);
        nodes.TryGetValue("Cockpit_EvSwitch", out seq.evSwitch);
        seq.cockpitLayer = cockpitLayer;
        seq.pilotRenderers = pilotRenderers;
        return seq;
    }

    protected override CockpitThemePalette ResolveUiPalette() =>
        CockpitThemePalette.Resolve(CockpitThemePreset.Rh68Sparrowhawk);

    protected override void OnPaletteReady()
    {
        rimGlowColor = Color.Lerp(palette.Primary, palette.Ink, 0.50f);
        rimGlowColor.a = 1.0f;
    }

    protected override void OnEnsureCustomBlocks()
    {
        if (rimBlock == null) rimBlock = new MaterialPropertyBlock();
    }

    protected override void OnStartCustom()
    {
        drive = aircraft.GetComponent<Rh68Propulsion>();
        damage = aircraft.GetComponent<Rh68Damage>();
        stealth = aircraft.GetComponent<Rh68StealthSystems>();
        bays = aircraft.GetComponent<Rh68WeaponBays>();
        if (evSwitch != null) evRest = evSwitch.localRotation;
        if (cockpitPart != null)
            lastHealthSum = cockpitPart.hitPoints + (damage != null ? damage.NacelleHealth(0) + damage.NacelleHealth(1) : 2f);
    }

    protected override void OnInsideControls(float dt, bool wasInside)
    {
        if (evSwitch == null || drive == null) return;
        float targetEv = drive.BoostActive ? 1f : (drive.EvActive ? -1f : 0f);
        evDetent = wasInside ? Mathf.MoveTowards(evDetent, targetEv, dt * 8f) : targetEv;
        evSwitch.localRotation = evRest * Quaternion.AngleAxis(18f * evDetent, Vector3.right);
    }

    protected override void OnPostVisibility(bool inside)
    {
        bool showPilot = !inside && bays != null && bays.CockpitHatch01 > 0.05f;
        Pilot seated = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
        if (showPilot != pilotShown && pilotRenderers != null && seated != null && !seated.ejected)
        {
            pilotShown = showPilot;
            foreach (Renderer r in pilotRenderers)
                if (r != null) r.enabled = showPilot;
        }
    }

    protected override void PollFaultsAndLasing(bool inside, bool powered)
    {
        float healthNow = (cockpitPart != null ? cockpitPart.hitPoints : 100f) +
                          (damage != null ? damage.NacelleHealth(0) + damage.NacelleHealth(1) : 2f);
        if (lastHealthSum >= 0f && healthNow < lastHealthSum - 0.01f)
            TriggerHitGlitch(0.72f, 0.36f);
        lastHealthSum = healthNow;

        bool lasing = stealth != null && stealth.DircmLasing;
        if (lasing && !lastLasing)
            TriggerHitGlitch(0.30f, 0.20f);
        lastLasing = lasing;
    }

    protected override AlertSeverity EvaluateAlertSeverity()
    {
        bool lasing = stealth != null && stealth.DircmLasing;
        if (lasing || (stealth != null && stealth.DircmOverheated) || (drive != null && drive.LimpHomeActive))
            return AlertSeverity.Danger;
        if ((drive != null && (drive.Phase == Rh68TiltPhase.TiltTransition || drive.BoostActive)) ||
            aircraft.gearState == LandingGear.GearState.Extending || aircraft.gearState == LandingGear.GearState.Retracting)
            return AlertSeverity.Caution;
        return AlertSeverity.Nominal;
    }

    protected override void ApplyCustomBootEmissives(float t, in BootFrameState frame)
    {
        if (glowRimRenderer != null)
        {
            float pulse = t < 0.04f ? 0f
                : t < 0.24f ? Mathf.SmoothStep(0f, 2.4f, Mathf.InverseLerp(0.04f, 0.24f, t))
                : t < 0.78f ? Mathf.Lerp(2.4f, 1.15f, Mathf.InverseLerp(0.24f, 0.78f, t))
                : Mathf.Lerp(1.15f, 0.90f, Mathf.InverseLerp(0.78f, 1.00f, t));
            rimBlock.SetColor(ShaderIds.EmissionColor, ScaleRgb(rimGlowColor, pulse * PanelGain, 1f));
            glowRimRenderer.SetPropertyBlock(rimBlock);
        }

        SetEmissiveBrightness(centerDisplayRenderer, dispBlock, Mathf.InverseLerp(0.22f, 0.56f, t), DisplayNominalEmission);
        SetEmissiveBrightness(sidePanelL, dispBlock, Mathf.InverseLerp(0.30f, 0.64f, t), DisplayNominalEmission);
        SetEmissiveBrightness(sidePanelR, dispBlock, Mathf.InverseLerp(0.38f, 0.72f, t), DisplayNominalEmission);
        SetEmissiveBrightness(gaugesRenderer, dispBlock, Mathf.InverseLerp(0.28f, 0.70f, t), DisplayNominalEmission);
        SetEmissiveBrightness(lampsRenderer, lampBlock, Mathf.InverseLerp(0.10f, 0.52f, t), LampsNominalEmission);
    }
}

/// <summary>
/// AAA `AircraftCockpitUiKit` remake of RH-68's 3 live inside-only `XVS-4K` MFDs (zero LayoutGroup, zero LINQ,
/// zero Find*, ultra-dark `#04080E` anti-glare OLED glass, Shuriken cyan + warm champagne-gold/amber accents):
///  - `CenterSysDisplay` (`640×384`): OSTR Flight & Tilt (live `AnimatedArcGauge` tilt dial + OSTR RPM bar + 2×2 flight cards)
///  - `XVS_SidePanel_L` (`480×320`): Hybrid-EV Power Bus (drive pill + SoC% bar + TG kW bar + IR/Acoustic cards)
///  - `XVS_SidePanel_R` (`480×320`): Shuriken Arsenal & Stealth (RCS bar + DIRCM/CCA + 5-zone bay/stub matrix + ammo strip)
/// </summary>
internal sealed class Rh68Synoptics : MonoBehaviour
{
    private const float CenterW = 640f;
    private const float CenterH = 384f;
    private const float SideW = 480f;
    private const float SideH = 320f;

    private static readonly Color OledGlass = new Color(0.016f, 0.031f, 0.055f, 0.99f); // #04080E anti-glare OLED black
    private static readonly Color ShurikenGold = new Color(1.0f, 0.75f, 0.30f, 1.0f);
    private static readonly Color HeroInk = new Color(0.95f, 0.99f, 1.0f, 1.0f);
    private static readonly string[] CenterKeys = { "AUTO", "HOVR", "TILT", "FOLD" };
    private static readonly string[] PortKeys = { "AUTO", "EV", "HYB", "BST" };
    private static readonly string[] StbdKeys = { "LO", "AESA", "SIL", "BAYS" };

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer visibilityProbe;
    [SerializeField] private Rh68XvsBootSequence bootSequence;
    [SerializeField] private Transform centerAnchor;
    [SerializeField] private Transform portAnchor;
    [SerializeField] private Transform stbdAnchor;
    [SerializeField] private int cockpitLayer;

    private Rh68Propulsion propulsion;
    private Rh68WeaponBays bays;
    private Rh68StealthSystems stealth;

    private CockpitThemePalette palette;
    private bool uiBuilt;

    // Screen 1: CenterSysDisplay (OSTR Flight & Tilt)
    private Canvas centerCanvas;
    private CockpitShellView centerShell;
    private Image modePillBg;
    private TextMeshProUGUI modePillText;
    private AnimatedArcGauge tiltArc;
    private TextMeshProUGUI tiltValueText;
    private AnimatedBarGauge rpmBar;
    private TextMeshProUGUI rpmPctText;
    private TextMeshProUGUI iasValText;
    private TextMeshProUGUI aglValText;
    private TextMeshProUGUI gLoadValText;
    private TextMeshProUGUI ostrRpmTileText;
    private TextMeshProUGUI driveModeTileText;
    private TextMeshProUGUI phaseTileText;
    private TextMeshProUGUI gearValText;
    private TextMeshProUGUI noeStatusText;
    private TextMeshProUGUI canopyStatusText;

    // Screen 2: XVS_SidePanel_L (Hybrid-EV Power Bus)
    private Canvas portCanvas;
    private CockpitShellView portShell;
    private Image drivePillBg;
    private TextMeshProUGUI drivePillText;
    private AnimatedBarGauge socBar;
    private TextMeshProUGUI socValText;
    private AnimatedBarGauge tgBar;
    private TextMeshProUGUI tgValText;
    private TextMeshProUGUI louverValText;
    private TextMeshProUGUI irValText;
    private TextMeshProUGUI audValText;
    private TextMeshProUGUI batFlowValText;

    // Screen 3: XVS_SidePanel_R (Shuriken Arsenal & Stealth)
    private Canvas stbdCanvas;
    private CockpitShellView stbdShell;
    private TextMeshProUGUI rcsValText;
    private TextMeshProUGUI emconTagText;
    private AnimatedBarGauge rcsBar;
    private TextMeshProUGUI dircmValText;
    private TextMeshProUGUI ccaValText;
    private readonly Image[] zoneBars = new Image[5];
    private readonly TextMeshProUGUI[] zoneStates = new TextMeshProUGUI[5];
    private TextMeshProUGUI gunAmmoText;
    private TextMeshProUGUI totalOrdText;

    private float nextTextUpdate;
    private bool wasPowered;

    internal static void ResetStatic() { }

    internal static void Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer, Rh68XvsBootSequence bootSeq)
    {
        Transform center = nodes.TryGetValue("CenterSysDisplay", out Transform c) ? c : null;
        Transform port = nodes.TryGetValue("XVS_SidePanel_L", out Transform pl) ? pl : null;
        Transform stbd = nodes.TryGetValue("XVS_SidePanel_R", out Transform pr) ? pr : null;
        if (center == null && port == null && stbd == null) return;

        Transform hostParent = center != null ? center : (port != null ? port : stbd);
        var host = new GameObject("Rh68SynopticsHost") { layer = cockpitLayer };
        host.transform.SetParent(hostParent, false);

        Rh68Synoptics syn = host.AddComponent<Rh68Synoptics>();
        syn.aircraft = aircraft;
        syn.cockpitPart = cockpitPart;
        syn.visibilityProbe = hostParent.GetComponent<Renderer>();
        syn.bootSequence = bootSeq;
        syn.centerAnchor = center;
        syn.portAnchor = port;
        syn.stbdAnchor = stbd;
        syn.cockpitLayer = cockpitLayer;
    }

    private void Start()
    {
        if (aircraft == null) return;
        propulsion = aircraft.GetComponent<Rh68Propulsion>();
        bays = aircraft.GetComponent<Rh68WeaponBays>();
        stealth = aircraft.GetComponent<Rh68StealthSystems>();
        if (!Application.isBatchMode && !GameManager.IsHeadless && GameManager.IsLocalAircraft(aircraft))
            BuildAllDisplays();
    }

    private void BuildAllDisplays()
    {
        CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.Rh68Sparrowhawk);
        CockpitThemePalette basePal = CockpitThemePalette.Resolve(in spec);
        palette = new CockpitThemePalette(
            OledGlass,
            new Color(0.032f, 0.058f, 0.092f, 0.96f),
            new Color(0.055f, 0.095f, 0.145f, 0.96f),
            new Color(0.025f, 0.044f, 0.072f, 0.96f),
            basePal.Hairline,
            basePal.Primary.WithAlpha(0.55f),
            basePal.Ink,
            basePal.Dim,
            basePal.Muted,
            ShurikenGold,
            basePal.Primary,
            basePal.Ready,
            ShurikenGold,
            basePal.Danger,
            basePal.Info,
            basePal.Friendly,
            basePal.Hostile);

        if (centerAnchor != null) BuildCenterDisplay(in spec);
        if (portAnchor != null) BuildPortEvDisplay(in spec);
        if (stbdAnchor != null) BuildStbdArsenalDisplay(in spec);
        uiBuilt = true;
    }

    private void BuildCenterDisplay(in CockpitThemeSpec spec)
    {
        centerCanvas = AircraftCockpitUiKit.CreatePanelCanvas(centerAnchor, "Rh68CenterSynCanvas", CenterW, CenterH, 0.0040f, cockpitLayer, sortingOrder: 0);
        if (centerCanvas == null) return;
        var rootRt = (RectTransform)centerCanvas.transform;

        centerShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "Rh68CenterShell", CenterW, CenterH, in spec,
            pageTitle: "OSTR FLIGHT & TILT", callsign: "RH-68", softkeys: CenterKeys, railFraction: 0f);
        centerShell.Ground.Paint(OledGlass, palette.Frame);
        centerShell.SetHeaderStatus("XVS LIVE", AlertSeverity.Nominal);
        centerShell.SetSoftkey(0, CenterKeys[0], active: true);

        RectTransform content = centerShell.Content;
        float cw = centerShell.Layout.Content.W;
        float ch = centerShell.Layout.Content.H;
        float gap = 10f;
        float leftW = Mathf.Floor(cw * 0.44f);
        float rightW = cw - leftW - gap;

        // Left Card: Mode Pill + AnimatedArcGauge Tilt Dial + OSTR RPM Ribbon
        AvFrame leftCard = MakeCard(content, "OstrCard", 0f, 0f, leftW, ch);
        modePillBg = AircraftCockpitUiKit.MakePill(leftCard.rectTransform, "ModePill", 10f, 8f, leftW - 20f, 32f, palette.Primary, out modePillText, "AUTO · HOVER", OledGlass, textPad: 4f);

        float arcSize = Mathf.Min(leftW - 36f, ch - 118f);
        float arcX = (leftW - arcSize) * 0.5f;
        float arcY = 46f;
        tiltArc = AnimatedArcGauge.Create(leftCard.rectTransform, "TiltArc", in palette);
        tiltArc.StartAngleDeg = 210f;
        tiltArc.SweepAngleDeg = -240f;
        tiltArc.Thickness = 11f;
        tiltArc.WarningStart01 = 0.78f;
        tiltArc.DangerStart01 = 1.01f;
        tiltArc.FillColor = palette.Primary;
        AvLay.Place(tiltArc.rectTransform, arcX, arcY, arcSize, arcSize);
        tiltArc.Snap(1f);

        tiltValueText = AircraftCockpitUiKit.MakeLabel(leftCard.rectTransform, "TiltDegVal", AvTextRole.Display, "90°", HeroInk, TextAlignmentOptions.Center);
        AvText.Size(tiltValueText, 28f);
        AvText.Fit(tiltValueText, false);
        AvLay.Place(tiltValueText.rectTransform, arcX + 10f, arcY + arcSize * 0.26f, arcSize - 20f, 48f);
        TextMeshProUGUI tiltCap = AircraftCockpitUiKit.MakeLabel(leftCard.rectTransform, "TiltCap", AvTextRole.Micro, "NACELLE TILT", palette.Primary, TextAlignmentOptions.Center);
        AvLay.Place(tiltCap.rectTransform, 10f, arcY + arcSize - 20f, leftW - 20f, 16f);

        float rpmY = ch - 52f;
        TextMeshProUGUI rpmLbl = AircraftCockpitUiKit.MakeLabel(leftCard.rectTransform, "RpmLbl", AvTextRole.Micro, "OSTR RPM", palette.Dim);
        AvLay.Place(rpmLbl.rectTransform, 10f, rpmY, 96f, 16f);
        rpmPctText = AircraftCockpitUiKit.MakeLabel(leftCard.rectTransform, "RpmPct", AvTextRole.DataStrong, "100%", HeroInk, TextAlignmentOptions.MidlineRight);
        AvLay.Place(rpmPctText.rectTransform, leftW - 76f, rpmY, 66f, 16f);
        rpmBar = AnimatedBarGauge.Create(leftCard.rectTransform, "RpmBar", in palette, thrustRibbon: false);
        rpmBar.Segments = 10;
        rpmBar.SegmentGap = 2f;
        rpmBar.FillColor = palette.Primary;
        rpmBar.WarningStart01 = 0.92f;
        rpmBar.DangerStart01 = 1.05f;
        AvLay.Place(rpmBar.rectTransform, 10f, rpmY + 20f, leftW - 20f, 20f);
        rpmBar.Snap(1f);

        // Right Card: Bold 2x3 High-Contrast Aviation Telemetry Matrix + Compact 3-Chip Status Footer
        AvFrame rightCard = MakeCard(content, "FltCard", leftW + gap, 0f, rightW, ch);
        float pad = 8f;
        float colGap = 8f;
        float rowGap = 7f;
        float chipH = 30f;
        float chipY = ch - pad - chipH;
        float cellW = (rightW - pad * 2f - colGap) * 0.5f;
        float gridH = chipY - pad - rowGap;
        float cellH = (gridH - rowGap * 2f) / 3f;
        float col1X = pad + cellW + colGap;
        float row1Y = pad + cellH + rowGap;
        float row2Y = pad + (cellH + rowGap) * 2f;

        iasValText = MakeHeroTelemetryTile(rightCard.rectTransform, "IasCell", pad, pad, cellW, cellH, "IAS KT", "0", palette.Primary, 30f, HeroInk);
        aglValText = MakeHeroTelemetryTile(rightCard.rectTransform, "AglCell", col1X, pad, cellW, cellH, "AGL M", "0", palette.Primary, 30f, HeroInk);
        gLoadValText = MakeHeroTelemetryTile(rightCard.rectTransform, "GLoadCell", pad, row1Y, cellW, cellH, "G-LOAD", "1.0G", ShurikenGold, 28f, HeroInk);
        ostrRpmTileText = MakeHeroTelemetryTile(rightCard.rectTransform, "RpmTileCell", col1X, row1Y, cellW, cellH, "OSTR RPM%", "100%", palette.Primary, 28f, palette.Primary);
        driveModeTileText = MakeHeroTelemetryTile(rightCard.rectTransform, "DriveCell", pad, row2Y, cellW, cellH, "DRIVE MODE", "AUTO EV", ShurikenGold, 21f, palette.Primary);
        phaseTileText = MakeHeroTelemetryTile(rightCard.rectTransform, "PhaseCell", col1X, row2Y, cellW, cellH, "PHASE", "HOVER", palette.Primary, 21f, ShurikenGold);

        float chipGap = 6f;
        float chipW = (rightW - pad * 2f - chipGap * 2f) / 3f;
        gearValText = MakeStatusChip(rightCard.rectTransform, "GearChip", pad, chipY, chipW, chipH, "GEAR DOWN", HeroInk);
        noeStatusText = MakeStatusChip(rightCard.rectTransform, "NoeChip", pad + chipW + chipGap, chipY, chipW, chipH, "NOE OFF", palette.Dim);
        canopyStatusText = MakeStatusChip(rightCard.rectTransform, "CanopyChip", pad + (chipW + chipGap) * 2f, chipY, chipW, chipH, "CANOPY SEAL", palette.Ready);

        AircraftCockpitUiKit.SetLayerRecursive(centerCanvas.gameObject, cockpitLayer);
        centerCanvas.enabled = false;
    }

    private void BuildPortEvDisplay(in CockpitThemeSpec spec)
    {
        portCanvas = AircraftCockpitUiKit.CreatePanelCanvas(portAnchor, "Rh68PortEvCanvas", SideW, SideH, 0.0042f, cockpitLayer, sortingOrder: 0);
        if (portCanvas == null) return;
        var rootRt = (RectTransform)portCanvas.transform;

        portShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "Rh68PortShell", SideW, SideH, in spec,
            pageTitle: "HYBRID-EV POWER", callsign: "PWR", softkeys: PortKeys, railFraction: 0f);
        portShell.Ground.Paint(OledGlass, palette.Frame);
        portShell.SetHeaderStatus("205 KWH", AlertSeverity.Nominal);
        portShell.SetSoftkey(0, PortKeys[0], active: true);

        RectTransform content = portShell.Content;
        float cw = portShell.Layout.Content.W;
        float ch = portShell.Layout.Content.H;
        float pad = 10f;

        AvFrame mainCard = MakeCard(content, "EvMainCard", 0f, 0f, cw, ch - 78f);
        float innerW = cw - pad * 2f;

        drivePillBg = AircraftCockpitUiKit.MakePill(mainCard.rectTransform, "DrivePill", pad, 8f, innerW, 30f, palette.Ready, out drivePillText, "HYBRID GEN", OledGlass, textPad: 4f);

        TextMeshProUGUI socLbl = AircraftCockpitUiKit.MakeLabel(mainCard.rectTransform, "SocLbl", AvTextRole.Micro, "HV BATTERY SOC / EV ENDURANCE", palette.Dim);
        AvLay.Place(socLbl.rectTransform, pad, 44f, innerW * 0.62f, 16f);
        socValText = AircraftCockpitUiKit.MakeLabel(mainCard.rectTransform, "SocVal", AvTextRole.DataStrong, "100% · 16.5M", palette.Ready, TextAlignmentOptions.MidlineRight);
        AvLay.Place(socValText.rectTransform, pad + innerW * 0.56f, 44f, innerW * 0.44f, 16f);

        socBar = AnimatedBarGauge.Create(mainCard.rectTransform, "SocBar", in palette, thrustRibbon: false);
        socBar.Segments = 12;
        socBar.SegmentGap = 2f;
        socBar.FillColor = palette.Ready;
        socBar.WarningStart01 = 1.05f;
        socBar.DangerStart01 = 1.05f;
        AvLay.Place(socBar.rectTransform, pad, 64f, innerW, 22f);
        socBar.Snap(1f);

        TextMeshProUGUI tgLbl = AircraftCockpitUiKit.MakeLabel(mainCard.rectTransform, "TgLbl", AvTextRole.Micro, "TURBOGENERATOR (2200 KW)", palette.Dim);
        AvLay.Place(tgLbl.rectTransform, pad, 94f, innerW * 0.62f, 16f);
        tgValText = AircraftCockpitUiKit.MakeLabel(mainCard.rectTransform, "TgVal", AvTextRole.DataStrong, "0 KW", palette.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Place(tgValText.rectTransform, pad + innerW * 0.60f, 94f, innerW * 0.40f, 16f);

        tgBar = AnimatedBarGauge.Create(mainCard.rectTransform, "TgBar", in palette, thrustRibbon: true);
        tgBar.WarningStart01 = 0.78f;
        tgBar.DangerStart01 = 0.94f;
        AvLay.Place(tgBar.rectTransform, pad, 114f, innerW, 18f);
        tgBar.Snap(0f);

        // Bottom 4-cell Thermal / Acoustic / Louver / Bus Flow Strip
        float botY = ch - 70f;
        float gap = 6f;
        float qW = (cw - gap * 3f) * 0.25f;
        louverValText = MakeStatCell(content, "LouverCell", 0f, botY, qW, 70f, "LOUVERS", "SHUT");
        irValText = MakeStatCell(content, "IrCell", (qW + gap), botY, qW, 70f, "IR SIG", "18%");
        audValText = MakeStatCell(content, "AudCell", (qW + gap) * 2f, botY, qW, 70f, "ACOUSTIC", "38%");
        batFlowValText = MakeStatCell(content, "FlowCell", (qW + gap) * 3f, botY, qW, 70f, "BAT BUS", "0 KW");

        AircraftCockpitUiKit.SetLayerRecursive(portCanvas.gameObject, cockpitLayer);
        portCanvas.enabled = false;
    }

    private void BuildStbdArsenalDisplay(in CockpitThemeSpec spec)
    {
        stbdCanvas = AircraftCockpitUiKit.CreatePanelCanvas(stbdAnchor, "Rh68StbdArsenalCanvas", SideW, SideH, 0.0042f, cockpitLayer, sortingOrder: 0);
        if (stbdCanvas == null) return;
        var rootRt = (RectTransform)stbdCanvas.transform;

        stbdShell = AircraftCockpitUiKit.BuildScreenShell(
            rootRt, "Rh68StbdShell", SideW, SideH, in spec,
            pageTitle: "SHURIKEN ARSENAL", callsign: "TAC", softkeys: StbdKeys, railFraction: 0f);
        stbdShell.Ground.Paint(OledGlass, palette.Frame);
        stbdShell.SetHeaderStatus("0.0055 M²", AlertSeverity.Nominal);
        stbdShell.SetSoftkey(0, StbdKeys[0], active: true);

        RectTransform content = stbdShell.Content;
        float cw = stbdShell.Layout.Content.W;
        float ch = stbdShell.Layout.Content.H;
        float safeW = Mathf.Floor(cw * 0.675f);
        RectTransform hdr = stbdShell.Header;
        if (hdr != null)
        {
            float hdrH = stbdShell.Layout.Header.H;
            Transform tagTf = hdr.Find("Tag");
            if (tagTf != null) AvLay.Place((RectTransform)tagTf, 8f, 0f, 36f, hdrH);
            Transform titleTf = hdr.Find("Title");
            if (titleTf != null) AvLay.Place((RectTransform)titleTf, 46f, 0f, 158f, hdrH);
            Transform dotTf = hdr.Find("StatusDot");
            if (dotTf != null) AvLay.Place((RectTransform)dotTf, 208f, (hdrH - 8f) * 0.5f, 8f, 8f);
            Transform busTf = hdr.Find("BusStatus");
            if (busTf != null) AvLay.Place((RectTransform)busTf, 218f, 0f, safeW - 220f, hdrH);
        }

        float gap = 6f;
        float rcsW = Mathf.Floor(safeW * 0.51f);
        float ewW = safeW - rcsW - gap;

        float topH = 72f;
        AvFrame rcsCard = MakeCard(content, "RcsCard", 0f, 0f, rcsW, topH);
        TextMeshProUGUI rcsLbl = AircraftCockpitUiKit.MakeLabel(rcsCard.rectTransform, "RcsLbl", AvTextRole.Micro, "LIVE RCS (M²)", palette.Primary);
        AvText.Fit(rcsLbl, false);
        AvLay.Place(rcsLbl.rectTransform, 7f, 4f, rcsW - 14f, 14f);
        rcsValText = AircraftCockpitUiKit.MakeLabel(rcsCard.rectTransform, "RcsVal", AvTextRole.Display, "0.0055", HeroInk);
        AvText.Size(rcsValText, 19f);
        AvText.Fit(rcsValText, false);
        AvLay.Place(rcsValText.rectTransform, 7f, 19f, 72f, 24f);
        emconTagText = AircraftCockpitUiKit.MakeLabel(rcsCard.rectTransform, "EmconTag", AvTextRole.Micro, "PASSIVE LO", ShurikenGold, TextAlignmentOptions.MidlineRight);
        AvText.Fit(emconTagText, false);
        AvLay.Place(emconTagText.rectTransform, 80f, 22f, rcsW - 86f, 18f);
        rcsBar = AnimatedBarGauge.Create(rcsCard.rectTransform, "RcsBar", in palette, thrustRibbon: false);
        rcsBar.Segments = 8;
        rcsBar.SegmentGap = 2f;
        rcsBar.WarningStart01 = 0.25f;
        rcsBar.DangerStart01 = 0.65f;
        AvLay.Place(rcsBar.rectTransform, 7f, 48f, rcsW - 14f, 16f);
        rcsBar.Snap(0.08f);

        AvFrame ewCard = MakeCard(content, "EwCard", rcsW + gap, 0f, ewW, topH);
        TextMeshProUGUI dircmLbl = AircraftCockpitUiKit.MakeLabel(ewCard.rectTransform, "DircmLbl", AvTextRole.Micro, "QCL DIRCM // CCA", ShurikenGold);
        AvText.Fit(dircmLbl, false);
        AvLay.Place(dircmLbl.rectTransform, 7f, 4f, ewW - 14f, 14f);
        dircmValText = AircraftCockpitUiKit.MakeLabel(ewCard.rectTransform, "DircmVal", AvTextRole.DataStrong, "ARM 100% (0)", palette.Ready);
        AvText.Size(dircmValText, 15f);
        AvText.Fit(dircmValText, false);
        AvLay.Place(dircmValText.rectTransform, 7f, 21f, ewW - 14f, 22f);
        ccaValText = AircraftCockpitUiKit.MakeLabel(ewCard.rectTransform, "CcaVal", AvTextRole.DataSmall, "CCA STANDBY", palette.Dim);
        AvText.Fit(ccaValText, false);
        AvLay.Place(ccaValText.rectTransform, 7f, 46f, ewW - 14f, 20f);

        float midY = topH + gap;
        float midH = 72f;
        AvFrame bayCard = MakeCard(content, "ZoneCard", 0f, midY, safeW, midH);
        TextMeshProUGUI bayHdr = AircraftCockpitUiKit.MakeLabel(bayCard.rectTransform, "ZoneHdr", AvTextRole.Micro, "5-ZONE SHURIKEN ARSENAL & STUB WINGS", palette.Primary);
        AvText.Fit(bayHdr, false);
        AvLay.Place(bayHdr.rectTransform, 7f, 4f, safeW - 14f, 14f);

        string[] zoneTags = { "FLK", "BLY", "VLS", "GUN", "STB" };
        float zPad = 6f;
        float zGap = 4f;
        float zW = (safeW - zPad * 2f - zGap * 4f) / 5f;
        for (int i = 0; i < 5; i++)
        {
            float zx = zPad + i * (zW + zGap);
            AvFrame cell = AvFrame.Add(bayCard.rectTransform, "Zone_" + zoneTags[i], default);
            cell.TacticalCut = 3f;
            cell.Stroke = 1.1f;
            cell.Paint(OledGlass, palette.Hairline);
            AvLay.Place(cell.rectTransform, zx, 20f, zW, 46f);

            TextMeshProUGUI zt = AircraftCockpitUiKit.MakeLabel(cell.rectTransform, "Tag", AvTextRole.Micro, zoneTags[i], HeroInk, TextAlignmentOptions.Center);
            AvText.Fit(zt, false);
            AvLay.Place(zt.rectTransform, 2f, 3f, zW - 4f, 14f);

            zoneStates[i] = AircraftCockpitUiKit.MakeLabel(cell.rectTransform, "State", AvTextRole.DataStrong, i == 4 ? "CLN" : "SEAL", palette.Ready, TextAlignmentOptions.Center);
            AvText.Size(zoneStates[i], 13.5f);
            AvText.Fit(zoneStates[i], false);
            AvLay.Place(zoneStates[i].rectTransform, 2f, 18f, zW - 4f, 18f);

            Image bar = AvLay.Solid(cell.rectTransform, "Bar", palette.Ready);
            AvLay.Place(bar.rectTransform, 4f, 38f, zW - 8f, 4f);
            zoneBars[i] = bar;
        }

        float botY = midY + midH + gap;
        float botH = Mathf.Min(56f, Mathf.Max(42f, ch - botY - 18f));
        float gunW = Mathf.Floor(safeW * 0.56f);
        float ordW = safeW - gunW - gap;
        gunAmmoText = MakeStatCell(content, "GunCell", 0f, botY, gunW, botH, "CHIN CANNON", "30MM · 360");
        AvText.Size(gunAmmoText, 16f);
        AvText.Fit(gunAmmoText, false);
        totalOrdText = MakeStatCell(content, "OrdCell", gunW + gap, botY, ordW, botH, "ORDNANCE", "0 RDS");
        AvText.Size(totalOrdText, 16f);
        AvText.Fit(totalOrdText, false);

        AircraftCockpitUiKit.SetLayerRecursive(stbdCanvas.gameObject, cockpitLayer);
        stbdCanvas.enabled = false;
    }

    private AvFrame MakeCard(RectTransform parent, string name, float x, float y, float w, float h)
    {
        AvFrame card = AvFrame.Add(parent, name, default);
        card.TacticalCut = 5f;
        card.Stroke = 1.2f;
        card.Paint(palette.Surface, palette.Hairline.WithAlpha(0.75f));
        AvLay.Place(card.rectTransform, x, y, w, h);
        return card;
    }

    private TextMeshProUGUI MakeHeroTelemetryTile(
        RectTransform parent, string name, float x, float y, float w, float h,
        string title, string initial, Color accent, float valueFontSize, Color initialValueColor)
    {
        AvFrame tile = AvFrame.Add(parent, name, default);
        tile.TacticalCut = 5f;
        tile.Stroke = 1.4f;
        tile.SetLeftBar(3.5f, accent);
        tile.SetTopSpecular(accent.WithAlpha(0.32f));
        tile.Paint(OledGlass, accent.WithAlpha(0.45f));
        AvLay.Place(tile.rectTransform, x, y, w, h);

        TextMeshProUGUI lbl = AircraftCockpitUiKit.MakeLabel(tile.rectTransform, "Lbl", AvTextRole.Label, title, accent);
        AvText.Size(lbl, 13.5f);
        AvText.Fit(lbl, false);
        AvLay.Place(lbl.rectTransform, 10f, 5f, w - 16f, 18f);

        TextMeshProUGUI val = AircraftCockpitUiKit.MakeLabel(tile.rectTransform, "Val", AvTextRole.Display, initial, initialValueColor, TextAlignmentOptions.MidlineLeft);
        AvText.Size(val, valueFontSize);
        AvText.Fit(val, false);
        AvLay.Place(val.rectTransform, 10f, 24f, w - 16f, Mathf.Max(26f, h - 28f));
        return val;
    }

    private TextMeshProUGUI MakeStatusChip(RectTransform parent, string name, float x, float y, float w, float h, string initial, Color color)
    {
        AvFrame chip = AvFrame.Add(parent, name, default);
        chip.TacticalCut = 3f;
        chip.Stroke = 1f;
        chip.Paint(OledGlass, palette.Hairline.WithAlpha(0.70f));
        AvLay.Place(chip.rectTransform, x, y, w, h);

        TextMeshProUGUI val = AircraftCockpitUiKit.MakeLabel(chip.rectTransform, "Val", AvTextRole.DataStrong, initial, color, TextAlignmentOptions.Center);
        AvText.Size(val, 13.5f);
        AvText.Fit(val, false);
        AvLay.Place(val.rectTransform, 4f, 2f, w - 8f, h - 4f);
        return val;
    }

    private TextMeshProUGUI MakeStatCell(RectTransform parent, string name, float x, float y, float w, float h, string title, string initial) =>
        AircraftCockpitUiKit.MakeStatCell(
            parent, name, x, y, w, h, title, initial,
            OledGlass, palette.Hairline.WithAlpha(0.65f), palette.Dim, palette.Ink,
            padX: 6f, stretchValue: true);

    private void SetCanvasesVisible(bool showCenter, bool showSides)
    {
        if (centerCanvas != null && centerCanvas.enabled != showCenter) centerCanvas.enabled = showCenter;
        if (portCanvas != null && portCanvas.enabled != showSides) portCanvas.enabled = showSides;
        if (stbdCanvas != null && stbdCanvas.enabled != showSides) stbdCanvas.enabled = showSides;
    }

    private void LateUpdate()
    {
        if (aircraft == null || !GameManager.IsLocalAircraft(aircraft))
        {
            if (uiBuilt) SetCanvasesVisible(false, false);
            wasPowered = false;
            return;
        }
        if (!uiBuilt)
        {
            if (Application.isBatchMode || GameManager.IsHeadless) return;
            BuildAllDisplays();
        }
        bool visible = visibilityProbe != null && visibilityProbe.enabled && visibilityProbe.gameObject.activeInHierarchy;
        bool powered = aircraft != null && cockpitPart != null && !aircraft.disabled && aircraft.Ignition && !cockpitPart.IsDetached();
        if (!visible || !powered)
        {
            SetCanvasesVisible(false, false);
            wasPowered = false;
            return;
        }

        bool booting = bootSequence != null && bootSequence.IsBooting;
        SetCanvasesVisible(!booting, true);

        float dt = Time.deltaTime;
        centerShell?.StepAmbient(dt);
        portShell?.StepAmbient(dt);
        stbdShell?.StepAmbient(dt);

        if (propulsion != null)
        {
            if (tiltArc != null) tiltArc.Step(Mathf.Clamp01(propulsion.TiltDeg / 90f), dt);
            if (rpmBar != null) rpmBar.Step(Mathf.Clamp01(propulsion.RotorRpmRatio), dt);
            if (socBar != null) socBar.Step(Mathf.Clamp01(propulsion.BatterySoc), dt);
            if (tgBar != null) tgBar.Step(Mathf.Clamp01(propulsion.CurrentTgPowerKw / Rh68HybridPowertrainState.TgMaxKw), dt);
        }
        if (stealth != null && rcsBar != null)
            rcsBar.Step(Mathf.Clamp01((stealth.LiveRcs - Rh68StealthSuiteState.RcsCleanCruise) / 0.060f), dt);

        if (wasPowered && Time.unscaledTime < nextTextUpdate) return;
        nextTextUpdate = Time.unscaledTime + 0.10f;
        wasPowered = true;

        RefreshCenterText(booting);
        RefreshPortText(booting);
        RefreshStbdText(booting);
    }

    private void RefreshCenterText(bool booting)
    {
        if (centerShell == null || booting) return;
        int foldPct = 0;
        if (propulsion != null)
        {
            bool trans = propulsion.Phase == Rh68TiltPhase.TiltTransition;
            bool fold = propulsion.Phase == Rh68TiltPhase.DeckFolded || propulsion.FoldDeg > 1f;
            Color pillCol = fold ? ShurikenGold : (trans ? ShurikenGold : palette.Primary);
            if (modePillBg != null) modePillBg.color = pillCol;
            string phaseTxt = Rh68Propulsion.PhaseLabel(propulsion.Phase);
            AvBind.Text(modePillText, Rh68Propulsion.FlightModeLabel(propulsion.RequestMode) + " · " + phaseTxt);

            int tiltDeg = Mathf.RoundToInt(propulsion.TiltDeg);
            int rpmPct = Mathf.RoundToInt(propulsion.RotorRpmRatio * 100f);
            foldPct = Mathf.RoundToInt(propulsion.FoldDeg * (100f / 90f));
            AvBind.Text(tiltValueText, tiltDeg + "°");
            AvBind.Text(rpmPctText, rpmPct + "%");
            AvBind.Text(ostrRpmTileText, rpmPct + "%");
            if (ostrRpmTileText != null)
                ostrRpmTileText.color = rpmPct >= 95 ? ShurikenGold : (propulsion.EvActive ? palette.Primary : HeroInk);

            string driveTxt;
            Color driveCol;
            if (propulsion.LimpHomeActive) { driveTxt = "LIMP EV"; driveCol = palette.Danger; }
            else if (propulsion.BoostActive) { driveTxt = "BOOST"; driveCol = ShurikenGold; }
            else if (propulsion.EvActive) { driveTxt = propulsion.RequestDriveMode == Rh68DriveMode.Auto ? "AUTO EV" : "EV SIL"; driveCol = palette.Primary; }
            else if (propulsion.CurrentBatteryPowerKw < -25f) { driveTxt = "CHARGE"; driveCol = palette.Ready; }
            else { driveTxt = propulsion.RequestDriveMode == Rh68DriveMode.Auto ? "AUTO HYB" : "HYBRID"; driveCol = palette.Ready; }
            AvBind.Text(driveModeTileText, driveTxt);
            if (driveModeTileText != null) driveModeTileText.color = driveCol;

            AvBind.Text(phaseTileText, phaseTxt);
            if (phaseTileText != null)
                phaseTileText.color = fold || trans ? ShurikenGold : (propulsion.Phase == Rh68TiltPhase.VtolHover ? palette.Primary : palette.Ready);

            centerShell.SetSoftkey(0, CenterKeys[0], propulsion.RequestMode == Rh68FlightRequestMode.Auto);
            centerShell.SetSoftkey(1, CenterKeys[1], propulsion.RequestMode == Rh68FlightRequestMode.Hover);
            centerShell.SetSoftkey(2, CenterKeys[2], propulsion.RequestMode == Rh68FlightRequestMode.Tilt || propulsion.RequestMode == Rh68FlightRequestMode.Airplane);
            centerShell.SetSoftkey(3, CenterKeys[3], propulsion.RequestMode == Rh68FlightRequestMode.DeckFold);
        }

        if (aircraft != null)
        {
            int iasKt = Mathf.RoundToInt(aircraft.speed * 1.94384f);
            int aglM = Mathf.Max(0, Mathf.RoundToInt(aircraft.radarAlt));
            float gLoad = aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null
                ? Vector3.Dot(aircraft.pilots[0].GetAccel() + Vector3.up, aircraft.transform.up)
                : aircraft.gForce;
            AvBind.Text(iasValText, iasKt.ToString(CultureInfo.InvariantCulture));
            AvBind.Text(aglValText, aglM.ToString(CultureInfo.InvariantCulture));
            if (aglValText != null)
                aglValText.color = aglM > 2 && aglM <= 35 ? ShurikenGold : HeroInk;
            AvBind.Text(gLoadValText, gLoad.ToString("0.0", CultureInfo.InvariantCulture) + "G");
            if (gLoadValText != null)
                gLoadValText.color = Mathf.Abs(gLoad) >= 4.2f ? palette.Danger : (Mathf.Abs(gLoad) >= 3.0f ? ShurikenGold : HeroInk);

            string gearTxt = aircraft.gearState switch
            {
                LandingGear.GearState.LockedExtended => "GEAR DN",
                LandingGear.GearState.LockedRetracted => "GEAR UP",
                LandingGear.GearState.Extending => "GEAR EXT",
                LandingGear.GearState.Retracting => "GEAR RET",
                _ => "GEAR ---"
            };
            bool gearMoving = aircraft.gearState == LandingGear.GearState.Extending || aircraft.gearState == LandingGear.GearState.Retracting;
            AvBind.Text(gearValText, gearTxt);
            if (gearValText != null) gearValText.color = gearMoving ? ShurikenGold : (aircraft.gearState == LandingGear.GearState.LockedRetracted ? palette.Primary : HeroInk);

            bool noe = stealth != null && stealth.TfrNoe;
            AvBind.Text(noeStatusText, noe ? "NOE 30M" : "NOE OFF");
            if (noeStatusText != null) noeStatusText.color = noe ? palette.Ready : palette.Dim;

            bool hatchOpen = bays != null && bays.CockpitHatch01 > 0.05f;
            if (foldPct > 0)
            {
                AvBind.Text(canopyStatusText, "FOLD " + foldPct + "%");
                if (canopyStatusText != null) canopyStatusText.color = ShurikenGold;
            }
            else
            {
                AvBind.Text(canopyStatusText, hatchOpen ? "HATCH OPEN" : "SEALED");
                if (canopyStatusText != null) canopyStatusText.color = hatchOpen ? ShurikenGold : palette.Ready;
            }

            centerShell.SetAnnunciators(gearMoving || hatchOpen, stealth != null && stealth.DircmLasing, false);
        }
    }

    private void RefreshPortText(bool booting)
    {
        if (portShell == null || propulsion == null) return;
        if (booting)
        {
            int pct = bootSequence != null ? Mathf.RoundToInt(bootSequence.BootProgress * 100f) : 0;
            AvBind.Text(drivePillText, "HYBRID BUS INIT " + pct + "%");
            return;
        }

        int soc = Mathf.Clamp(Mathf.RoundToInt(propulsion.BatterySoc * 100f), 0, 100);
        int evTenths = Mathf.RoundToInt(propulsion.EstimatedEvMinutes * 10f);
        int batKw = Mathf.RoundToInt(propulsion.CurrentBatteryPowerKw);
        int tgKw = Mathf.RoundToInt(propulsion.CurrentTgPowerKw);
        int irPct = Mathf.RoundToInt(propulsion.LiveIrScale * 100f);
        int audPct = Mathf.RoundToInt(propulsion.LiveAudioScale * 100f);

        Color pillCol;
        string modeTag;
        if (propulsion.LimpHomeActive) { pillCol = palette.Danger; modeTag = "EV LIMP HOME"; }
        else if (propulsion.BoostActive) { pillCol = ShurikenGold; modeTag = "BOOST +600 KW"; }
        else if (propulsion.EvActive) { pillCol = palette.Primary; modeTag = "EV SILENT SPRINT"; }
        else if (batKw < -25) { pillCol = palette.Ready; modeTag = "HYBRID RECHARGE"; }
        else { pillCol = palette.Ready; modeTag = "HYBRID TURBOGEN"; }

        if (drivePillBg != null) drivePillBg.color = pillCol;
        AvBind.Text(drivePillText, modeTag);
        AvBind.Text(socValText, soc + "% · " + (evTenths / 10) + "." + (evTenths % 10) + "M");
        if (socValText != null) socValText.color = soc < 18 ? palette.Danger : (soc < 35 ? ShurikenGold : palette.Ready);
        if (socBar != null) socBar.FillColor = soc < 18 ? palette.Danger : (soc < 35 ? ShurikenGold : palette.Ready);

        AvBind.Text(tgValText, tgKw + " KW");
        AvBind.Text(louverValText, propulsion.DorsalLouversOpen ? "OPEN" : "SHUT");
        if (louverValText != null) louverValText.color = propulsion.DorsalLouversOpen ? ShurikenGold : palette.Primary;

        AvBind.Text(irValText, irPct + "%");
        if (irValText != null) irValText.color = irPct <= 25 ? palette.Primary : (irPct >= 80 ? ShurikenGold : palette.Ink);

        AvBind.Text(audValText, audPct + "%");
        AvBind.Text(batFlowValText, batKw >= 0 ? "+" + batKw : batKw.ToString(CultureInfo.InvariantCulture));

        portShell.SetHeaderStatus(soc + "% SOC", propulsion.LimpHomeActive || soc < 18 ? AlertSeverity.Danger : (propulsion.BoostActive ? AlertSeverity.Caution : AlertSeverity.Nominal));
        portShell.SetSoftkey(0, PortKeys[0], propulsion.RequestDriveMode == Rh68DriveMode.Auto);
        portShell.SetSoftkey(1, PortKeys[1], propulsion.RequestDriveMode == Rh68DriveMode.Ev);
        portShell.SetSoftkey(2, PortKeys[2], propulsion.RequestDriveMode == Rh68DriveMode.Hybrid);
        portShell.SetSoftkey(3, PortKeys[3], propulsion.RequestDriveMode == Rh68DriveMode.Boost);
    }

    private void RefreshStbdText(bool booting)
    {
        if (stbdShell == null) return;
        if (booting)
        {
            int pct = bootSequence != null ? Mathf.RoundToInt(bootSequence.BootProgress * 100f) : 0;
            AvBind.Text(dircmValText, "BIT " + pct + "%");
            return;
        }

        float liveRcs = stealth != null ? stealth.LiveRcs : Rh68StealthSuiteState.RcsCleanCruise;
        Rh68EmconMode emc = stealth != null ? stealth.EmconMode : Rh68EmconMode.PassiveLo;
        AvBind.Text(rcsValText, liveRcs.ToString("0.0000", CultureInfo.InvariantCulture));
        if (rcsValText != null) rcsValText.color = liveRcs <= 0.008f ? palette.Primary : (liveRcs >= 0.030f ? ShurikenGold : palette.Ink);
        AvBind.Text(emconTagText, Rh68StealthSystems.EmconLabel(emc));
        stbdShell.SetHeaderStatus(liveRcs.ToString("0.0000", CultureInfo.InvariantCulture) + " M²",
            stealth != null && stealth.DircmLasing ? AlertSeverity.Danger : (liveRcs > 0.015f ? AlertSeverity.Caution : AlertSeverity.Nominal));

        if (stealth != null)
        {
            int pct = Mathf.RoundToInt(stealth.DircmCharge * 100f);
            string dTxt = stealth.DircmLasing ? "LASING! (" + stealth.IrMissilesDefeated + ")"
                : (stealth.DircmOverheated ? "COOLING" : "ARM " + pct + "% (" + stealth.IrMissilesDefeated + ")");
            AvBind.Text(dircmValText, dTxt);
            if (dircmValText != null) dircmValText.color = stealth.DircmLasing || stealth.DircmOverheated ? palette.Danger : palette.Ready;

            string cTxt = stealth.CcaLink
                ? "CCA " + stealth.CcaLinkedDrones + " LNK / " + stealth.CcaReadyDrones + " RDY"
                : "CCA MESH STBY";
            AvBind.Text(ccaValText, cTxt);
            if (ccaValText != null) ccaValText.color = stealth.CcaLink ? palette.Primary : palette.Dim;
        }

        bool flk = bays != null && bays.FlankOpen;
        bool bly = bays != null && bays.BellyOpen;
        bool vls = bays != null && bays.NoseVlsOpen;
        bool gun = bays != null && bays.ChinGunOut;
        int stubs = bays != null ? bays.ActiveStubStoreCount : 0;

        SetZoneCell(0, flk ? "OPEN" : "SEAL", flk ? ShurikenGold : palette.Ready);
        SetZoneCell(1, bly ? "OPEN" : "SEAL", bly ? ShurikenGold : palette.Ready);
        SetZoneCell(2, vls ? "OPEN" : "SEAL", vls ? ShurikenGold : palette.Ready);
        SetZoneCell(3, gun ? "OUT" : "STOW", gun ? ShurikenGold : palette.Ready);
        SetZoneCell(4, stubs > 0 ? stubs + " ARM" : "CLN", stubs > 0 ? ShurikenGold : palette.Primary);

        string gunTag = "NO GUN";
        int ordTotal = 0;
        if (aircraft != null && aircraft.weaponStations != null)
        {
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null) continue;
                if (ws.WeaponInfo != null && ws.WeaponInfo.gun)
                    gunTag = (ws.WeaponInfo.shortName ?? "GUN") + " · " + ws.Ammo;
                else
                    ordTotal += ws.Ammo;
            }
        }
        AvBind.Text(gunAmmoText, gunTag);
        AvBind.Text(totalOrdText, ordTotal.ToString(CultureInfo.InvariantCulture) + " RDS");

        stbdShell.SetSoftkey(0, StbdKeys[0], emc == Rh68EmconMode.PassiveLo);
        stbdShell.SetSoftkey(1, StbdKeys[1], emc == Rh68EmconMode.ActiveAesa);
        stbdShell.SetSoftkey(2, StbdKeys[2], emc == Rh68EmconMode.EmconSilent);
        stbdShell.SetSoftkey(3, StbdKeys[3], bays != null && bays.AnyBayOpen);
    }

    private void SetZoneCell(int idx, string stateTxt, Color col)
    {
        if (idx < 0 || idx >= 5) return;
        AvBind.Text(zoneStates[idx], stateTxt);
        if (zoneStates[idx] != null) zoneStates[idx].color = col;
        if (zoneBars[idx] != null) zoneBars[idx].color = col;
    }
}

internal static class Rh68StatusDisplay
{
    private const string MapIconAsset = "BoscaliSummer.RH68Sparrowhawk.MapIcon";
    private const string StoresProfileAsset = "BoscaliSummer.RH68Sparrowhawk.StoresProfile";
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;

    internal static void Release()
    {
        cachedMapIcon = null;
        cachedStoresProfile = null;
    }

    internal static void RefitPylonSets(Aircraft aircraft, PylonIndicator indicator, Image profile)
    {
        if (aircraft == null || indicator == null || indicator.pylonElementSets == null) return;
        int count = aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null
            ? aircraft.weaponManager.hardpointSets.Length : 0;
        if (count <= 0) return;

        Vector2[] positions = count >= 8
            ? new[]
            {
                new Vector2(0f, 52f),    // 0: Retractable 30/20 mm Chin Stealth Cannon
                new Vector2(-20f, 12f),  // 1: Port Flank Upper Rail
                new Vector2(20f, 12f),   // 2: Starboard Flank Upper Rail
                new Vector2(-24f, 0f),   // 3: Port Flank Lower Rail
                new Vector2(24f, 0f),    // 4: Starboard Flank Lower Rail
                new Vector2(-10f, -16f), // 5: Port Ventral Trapeze
                new Vector2(10f, -16f),  // 6: Starboard Ventral Trapeze
                new Vector2(0f, 34f),    // 7: Dorsal-Nose 12-Cell Micro-VLS
                new Vector2(-36f, -8f),  // 8: Port Shuriken Stub Inboard
                new Vector2(36f, -8f),   // 9: Starboard Shuriken Stub Inboard
                new Vector2(-48f, -14f), // 10: Port Shuriken Stub Outboard
                new Vector2(48f, -14f),  // 11: Starboard Shuriken Stub Outboard
            }
            : new[]
            {
                new Vector2(0f, 50f),
                new Vector2(-22f, 4f),
                new Vector2(22f, 4f),
                new Vector2(-10f, -14f),
                new Vector2(10f, -14f),
                new Vector2(0f, 30f),
            };

        AircraftCockpitUiKit.RefitPylonPositions(
            indicator, profile, count, positions,
            new Vector2(8.5f, 7.5f), new Vector2(0f, -26f), "Rh68Station");
    }

    internal static void RefitMapAndStatus(Aircraft aircraft, AircraftParameters parameters) =>
        AircraftCockpitUiKit.RefitMapAndStatusDisplay(
            aircraft, parameters, LoadMapIcon(), LoadStoresProfile(), "BS_RH68_StatusDisplay");

    internal static Sprite LoadMapIcon()
    {
        if (cachedMapIcon != null) return cachedMapIcon;
        cachedMapIcon = AssetStore.Sprite(MapIconAsset, 100f, 512 * 1024);
        if (cachedMapIcon != null) cachedMapIcon.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedMapIcon;
    }

    internal static Sprite LoadStoresProfile()
    {
        if (cachedStoresProfile != null) return cachedStoresProfile;
        cachedStoresProfile = AssetStore.Sprite(StoresProfileAsset, 100f, 1024 * 1024);
        if (cachedStoresProfile != null) cachedStoresProfile.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedStoresProfile;
    }
}

internal sealed class Rh68TacticalVector : AirframeTacticalVectorBase
{
    private Rh68Propulsion propulsion;
    private Rh68FlightRequestMode shownMode = (Rh68FlightRequestMode)255;
    private int shownTilt = -1;
    private bool shownEv;

    internal static Rh68TacticalVector Attach(NozzleGauge gauge)
    {
        if (gauge == null || gauge.label == null) return null;
        Rh68TacticalVector tv = gauge.gameObject.AddComponent<Rh68TacticalVector>();
        tv.label = gauge.label;
        return tv;
    }

    internal override void Bind(Aircraft aircraft) =>
        propulsion = aircraft != null ? aircraft.GetComponent<Rh68Propulsion>() : null;

    protected override bool TryBuildCaption(ref string cachedCaption)
    {
        if (propulsion == null) return false;
        Rh68FlightRequestMode mode = propulsion.RequestMode;
        int tilt = Mathf.RoundToInt(propulsion.TiltDeg);
        bool ev = propulsion.EvActive;
        if (shownMode != mode || shownTilt != tilt || shownEv != ev)
        {
            shownMode = mode;
            shownTilt = tilt;
            shownEv = ev;
            cachedCaption = (ev ? "EV " : Rh68Propulsion.FlightModeLabel(mode) + " ") + tilt + "°";
        }
        return true;
    }
}
