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
        CockpitGlass glass = Rh68Synoptics.Install(aircraft, cockpitPart, nodes);
        Rh68XvsBootSequence.Install(aircraft, cockpitPart, nodes, cockpitLayer, pilotSkin, glass);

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
    protected override Transform BootCanvasAnchor => null; // the displays boot by themselves
    protected override bool ReleaseTacscreenBlockManually => true;
    protected override string Stage1Text => "XVS-4K BUS INIT...\nHYBRID-EV BUS ONLINE";
    protected override string Stage2Text => "6x DAS OPTICS SYNC\nOSTR / SHURIKEN BIT OK";
    protected override string Stage3Text => "OPTICAL PASS-THROUGH\nCCA MESH READY";

    internal static Rh68XvsBootSequence Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer, Renderer[] pilotRenderers, CockpitGlass glass)
    {
        if (aircraft == null) return null;
        Rh68XvsBootSequence seq = aircraft.gameObject.AddComponent<Rh68XvsBootSequence>();
        seq.aircraft = aircraft;
        seq.cockpitPart = cockpitPart;
        seq.canopyIntRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Canopy_Int");
        seq.glowRimRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "XVS_GlowRim");
        seq.tacscreenRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Tacscreen");
        seq.glass = glass;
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

        SetEmissiveBrightness(gaugesRenderer, dispBlock, Mathf.InverseLerp(0.28f, 0.70f, t), DisplayNominalEmission);
        SetEmissiveBrightness(lampsRenderer, lampBlock, Mathf.InverseLerp(0.10f, 0.52f, t), LampsNominalEmission);
    }
}

/// <summary>Hands the RH-68's own values to its displays (<see cref="CockpitGlass"/>, pages in Domain/Rh68Glass.cs).</summary>
internal sealed class Rh68Synoptics : MonoBehaviour, ICockpitGlassFeed
{
    [SerializeField] private Aircraft aircraft;
    private Rh68Propulsion propulsion;
    private Rh68WeaponBays bays;
    private Rh68StealthSystems stealth;

    internal static CockpitGlass Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        aircraft.gameObject.AddComponent<Rh68Synoptics>().aircraft = aircraft;
        return CockpitGlass.Install(aircraft, cockpitPart, nodes, Rh68Glass.Spec.Key);
    }

    private void Start()
    {
        propulsion = GetComponent<Rh68Propulsion>();
        bays = GetComponent<Rh68WeaponBays>();
        stealth = GetComponent<Rh68StealthSystems>();
    }

    public void Feed(GlassData d)
    {
        if (propulsion != null) Drive(d);
        Arsenal(d, d.Page<Rh68ArsenalPage>());
    }

    private void Drive(GlassData d)
    {
        Rh68TiltPage tilt = d.Page<Rh68TiltPage>();
        tilt.Tilt = propulsion.TiltDeg;
        tilt.Rpm = propulsion.RotorRpmRatio;
        tilt.Fold = propulsion.FoldDeg * (100f / 90f);
        tilt.Mode = GlassNames.Kept(Rh68Propulsion.FlightModeLabel(propulsion.RequestMode));
        tilt.Phase = GlassNames.Kept(Rh68Propulsion.PhaseLabel(propulsion.Phase));
        tilt.Changing = propulsion.Phase == Rh68TiltPhase.TiltTransition || propulsion.Phase == Rh68TiltPhase.DeckFolded || propulsion.FoldDeg > 1f;
        tilt.Nap = stealth != null && stealth.TfrNoe;
        tilt.Hatch = bays != null && bays.CockpitHatch01 > 0.05f;

        Rh68PowerPage power = d.Page<Rh68PowerPage>();
        power.Charge = Mathf.Clamp01(propulsion.BatterySoc);
        power.Minutes = propulsion.EstimatedEvMinutes;
        power.Generator = propulsion.CurrentTgPowerKw;
        power.GeneratorMax = Rh68HybridPowertrainState.TgMaxKw;
        power.Battery = propulsion.CurrentBatteryPowerKw;
        power.Heat = propulsion.LiveIrScale;
        power.Noise = propulsion.LiveAudioScale;
        power.Louvers = propulsion.DorsalLouversOpen;
        if (propulsion.LimpHomeActive) { power.Mode = "LIMP HOME"; power.ModeLevel = GlassLevel.Warning; }
        else if (propulsion.BoostActive) { power.Mode = "BOOST"; power.ModeLevel = GlassLevel.Caution; }
        else if (propulsion.EvActive) { power.Mode = "ELECTRIC"; power.ModeLevel = GlassLevel.Normal; }
        else { power.Mode = power.Battery < -25f ? "CHARGING" : "HYBRID"; power.ModeLevel = GlassLevel.Normal; }

        if (propulsion.LimpHomeActive) d.Alert(GlassLevel.Warning, "GENERATOR OUT");
        if (power.Charge < 0.18f) d.Alert(GlassLevel.Warning, "BATTERY");
        else if (power.Charge < 0.35f) d.Alert(GlassLevel.Caution, "BATTERY LOW");
        if (propulsion.FoldDeg > 1f) d.Alert(GlassLevel.Caution, "ROTORS FOLDED");
        if (tilt.Hatch) d.Alert(GlassLevel.Caution, "HATCH OPEN");
        d.Row("BATTERY", power.Charge * 100f, "%", 0, power.Charge < 0.18f ? GlassLevel.Warning : power.Charge < 0.35f ? GlassLevel.Caution : GlassLevel.None, power.Charge);
        d.Row("GENERATOR", power.Generator, "KW");
        d.Row("ROTOR TILT", tilt.Tilt, "DEG");
    }

    private void Arsenal(GlassData d, Rh68ArsenalPage page)
    {
        if (stealth != null)
        {
            page.RadarSize = stealth.LiveRcs;
            page.Emission = GlassNames.Kept(Rh68StealthSystems.EmconLabel(stealth.EmconMode));
            page.Jammer = stealth.DircmCharge;
            page.JammerState = stealth.DircmLasing ? "FIRING" : stealth.DircmOverheated ? "COOLING" : "READY";
            page.JammerLevel = stealth.DircmLasing || stealth.DircmOverheated ? GlassLevel.Caution : GlassLevel.Normal;
            page.Broken = stealth.IrMissilesDefeated;
            page.Drones = stealth.CcaLink ? stealth.CcaLinkedDrones : -1;
            page.DronesReady = stealth.CcaReadyDrones;
        }
        if (bays != null)
        {
            page.Open[0] = bays.FlankOpen;
            page.Open[1] = bays.BellyOpen;
            page.Open[2] = bays.NoseVlsOpen;
            page.Open[3] = bays.ChinGunOut;
            page.Stubs = bays.ActiveStubStoreCount;
        }
        page.Rounds = -1;
        for (int i = 0; aircraft.weaponStations != null && i < aircraft.weaponStations.Count; i++)
        {
            WeaponStation station = aircraft.weaponStations[i];
            if (station != null && station.WeaponInfo != null && station.WeaponInfo.gun) page.Rounds = station.Ammo;
        }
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
