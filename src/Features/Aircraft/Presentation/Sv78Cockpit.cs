using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

/// <summary>
/// Next-Gen Windowless XVS Panoramic Virtual Cockpit for SV-78 «Shearwater»:
///  - Exterior (`exteriorRenderers`): OPAQUE solid FSS-RAM stealth armor shell ONLY (ZERO visible screens/interior outside!)
///  - Interior (`cockpitRenderers`, cockpitLayer ONLY): the baked flight deck (`Boscali/SV78/Deck`, lit by
///    `Sv78XvsBootSequence.UpdateDeckLights`), the screens in its frame (`Canopy_Int`) and the three displays
///    (`Tacscreen`, `CenterSysDisplay`, `CopilotDisplay`), drawn by `CockpitGlass` from `Sv78Glass` and `Sv78GlassFeed`.
/// </summary>
internal static class Sv78Cockpit
{
    private const float StickPivotDrop = 0.045f;
    private const float ThrottleTravel = 0.12f;

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = AircraftCockpitUiKit.ResolvePart(nodes, "BS_SV78_Fuselage_Cockpit", "BS_SV78_Fuselage_Center");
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
            AircraftCockpitUiKit.BindWarning(aircraft, warnTf.GetComponent<Renderer>(), cockpitLayer);

        BindCanopy(aircraft, cockpitPart, nodes);
        BindLighting(aircraft, cockpit, cockpitPart, nodes, cockpitLayer);
        Sv78XvsBootSequence.Install(aircraft, cockpitPart, nodes, cockpitLayer);
        CockpitGlass.Install(aircraft, cockpitPart, nodes, Sv78Glass.Spec.Key);
        aircraft.gameObject.AddComponent<Sv78GlassFeed>().Configure(aircraft);

        ConfigureWindowlessXvsVisibility(aircraft, cockpitPart, nodes, cockpitLayer);
    }

    private static void SeatCrew(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        if (!nodes.TryGetValue("pilot", out Transform leftAnchor) || leftAnchor == null)
            throw new InvalidOperationException("SV-78 Shearwater missing pilot anchor.");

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
            foreach (Renderer r in member.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = false;
        }
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        var sticks = new List<Cockpit.Joystick>(2);
        if (nodes.TryGetValue("Stick", out Transform leftStick) && leftStick != null)
            sticks.Add(new Cockpit.Joystick { transform = AircraftCockpitUiKit.MotionPivot(leftStick, aircraft, "Sv78StickMotion_L", -aircraft.transform.up * StickPivotDrop), range = 10f });
        if (nodes.TryGetValue("Stick_Copilot", out Transform rightStick) && rightStick != null)
            sticks.Add(new Cockpit.Joystick { transform = AircraftCockpitUiKit.MotionPivot(rightStick, aircraft, "Sv78StickMotion_R", -aircraft.transform.up * StickPivotDrop), range = 10f });
        if (sticks.Count > 0) cockpit.joysticks = sticks.ToArray();

        if (nodes.TryGetValue("Throttle", out Transform throttleNode) && throttleNode != null)
        {
            Transform throttle = AircraftCockpitUiKit.MotionPivot(throttleNode, aircraft, "Sv78ThrottleMotion", Vector3.zero);
            if (throttle.parent != null) throttle.parent.position -= aircraft.transform.forward * (ThrottleTravel * 0.5f);
            cockpit.throttles = new[] { new Cockpit.Throttle { transform = throttle, rotation = false, motion = true, range = ThrottleTravel } };
            void BindSeat(string view, int index, Transform stick)
            {
                if (stick == null || index >= aircraft.pilots.Length ||
                    !nodes.TryGetValue(view, out Transform eye) || eye == null) return;
                var controls = eye.gameObject.AddComponent<CockpitSeatControls>();
                controls.occupant = aircraft.pilots[index];
                controls.stick = stick;
                controls.throttle = throttleNode;
                controls.stickOnRight = index == 1;
                controls.seatOffset = index == 0 ? -.028f : .028f;
                controls.kneeRest = new Vector3(.075f, -.557f, .371f);
                controls.ankleRest = new Vector3(.075f, -.960f, .438f);
                controls.stickGripYaw = index == 0 ? 11f : -11f;
                controls.stickElbow = new Vector3(index == 0 ? .4f : -.4f, -1f, -.15f);
                controls.shadedSuit = true;
                controls.stickPalm = new Vector3(0f, .198f, .032f);
                controls.throttlePalm = new Vector3(index == 0 ? -.046f : .046f, .138f, .046f);
            }
            BindSeat("CamPoint", 0, leftStick);
            BindSeat("CopilotCamPoint", 1, rightStick);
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
            throw new InvalidOperationException("SV-78 Shearwater requires native canopy ejection system.");

        for (int i = 0; i < donors.Length; i++)
            if (donors[i] != null && donors[i] != canopy) Object.DestroyImmediate(donors[i]);

        if (!nodes.TryGetValue("Canopy", out Transform fssShell) || fssShell == null)
            throw new InvalidOperationException("SV-78 Shearwater missing Canopy node.");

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
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy", shellList);
        AircraftCockpitUiKit.AddRenderer(nodes, "Canopy_Frame", shellList);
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

        var controller = cockpit.gameObject.AddComponent<WindowlessCockpitNightLights>();
        controller.Bind(aircraft, cockpitPart, cockpit.tacScreenRender, new[]
        {
            ConsoleLight("Sv78ConsoleLight_L", "CamPoint"),
            ConsoleLight("Sv78ConsoleLight_R", "CopilotCamPoint"),
        });
    }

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
                if (n == "Cockpit_Ext" || n == "MissileWarning_Lamp" ||
                    n == "pilot" || n == "pilot_R" || n.StartsWith("pilot_", StringComparison.Ordinal))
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

        if (nodes.TryGetValue("Cockpit_Ext", out Transform ckExt) && ckExt != null && ckExt.TryGetComponent(out Renderer ckExtR))
            ckExtR.enabled = false;

        if (nodes.TryGetValue("Canopy_Int", out Transform canInt) && canInt != null) AddInside(canInt.GetComponent<Renderer>());
        if (nodes.TryGetValue("Canopy_InternalView", out Transform canIv) && canIv != null && canIv.TryGetComponent(out Renderer ivR))
            ivR.enabled = false;
        if (nodes.TryGetValue("Canopy_Frame_Int", out Transform cfInt) && cfInt != null)
            foreach (Renderer r in cfInt.GetComponentsInChildren<Renderer>(true))
                AddInside(r);

        var exteriorList = new List<Renderer>(16);
        foreach (string key in new[]
        {
            "Canopy", "Canopy_Frame",
            "BS_SV78_Fuselage_Radome", "Int_RadarDish", "BS_SV78_Fuselage_Nose",
            "GearWell_F", "BS_SV78_Fuselage_Cockpit", "BS_SV78_StealthAccents",
            "BS_SV78_DAS_Ports", "BS_SV78_EOIR_Yaw", "BS_SV78_EOIR_Pitch",
        })
            AircraftCockpitUiKit.AddRenderer(nodes, key, exteriorList);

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

internal sealed class Sv78XvsBootSequence : XvsDomeBootDriver
{
    private static readonly int FlightId = Shader.PropertyToID("_Flight");
    private static readonly int AttitudeId = Shader.PropertyToID("_Attitude");
    private static readonly int DriveId = Shader.PropertyToID("_Drive");
    private static readonly int SystemsId = Shader.PropertyToID("_Systems");
    private static readonly int BarPortId = Shader.PropertyToID("_SV78_BarPort");
    private static readonly int BarStbdId = Shader.PropertyToID("_SV78_BarStbd");
    private static readonly int OutsideId = Shader.PropertyToID("_SV78_Outside");
    private static readonly int LampsId = Shader.PropertyToID("_SV78_Lamps");
    private static readonly int LegendId = Shader.PropertyToID("_SV78_Legend");
    private static readonly int ToCockpitId = Shader.PropertyToID("_SV78_ToCockpit");
    private static readonly Color FloodLight = new Color(1f, .87f, .70f);
    private static readonly Color RimCyanColor = new Color(0.28f, 0.82f, 1.0f, 1.0f);

    [SerializeField] private Transform deckProbe;
    [SerializeField] private Transform foldSelector;
    [SerializeField] private Renderer selectorHub;
    [SerializeField] private Renderer browRenderer;

    private Quaternion foldRest;
    private readonly Vector3[] skyDir = { Vector3.up };
    private readonly Color[] skyColor = new Color[1];
    private MissileWarning warning;
    private Sv78Propulsion drive;
    private Sv78DoorAndHoistOps doors;
    private Sv78Damage damage;
    private float lastCockpitHp = -1f;
    private float lastNacelleHealth = -1f;
    private CockpitGlass glass;

    protected override AircraftId BootAircraftId => AircraftId.Sv78;
    protected override string BootObjectPrefix => "Sv78";
    protected override Transform BootCanvasAnchor => null; // the displays boot by themselves (CockpitGlass); this one clears the dome
    protected override float GearLeverAngleDeg => 34f;
    protected override bool RequireLocalAircraft => false;
    protected override bool ManageAudioBySeat => true;
    protected override string Stage1Text => "XVS-4K BUS INIT...\nOPTICAL ARRAY POWER UP";
    protected override string Stage2Text => "6x EODAS CALIBRATING\nOPTICAL IRIS SYNC";
    protected override string Stage3Text => "EXTERNAL OPTICS LIVE\n0.4ms PASS-THROUGH OK";

    internal static Sv78XvsBootSequence Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        if (aircraft == null) return null;
        Sv78XvsBootSequence seq = aircraft.gameObject.AddComponent<Sv78XvsBootSequence>();
        seq.aircraft = aircraft;
        seq.cockpitPart = cockpitPart;
        seq.canopyIntRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Canopy_Int");
        seq.gaugesRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "Cockpit_Emit_Gauges");
        nodes.TryGetValue("Sv78DeckProbe", out seq.deckProbe);
        nodes.TryGetValue("Cockpit_GearLever", out seq.gearLever);
        nodes.TryGetValue("Cockpit_FoldSwitch", out seq.foldSelector);
        seq.selectorHub = AircraftCockpitUiKit.FindRenderer(nodes, "Cockpit_GearHub");
        seq.browRenderer = AircraftCockpitUiKit.FindRenderer(nodes, "MissileWarning");
        seq.cockpitLayer = cockpitLayer;
        return seq;
    }

    protected override CockpitThemePalette ResolveUiPalette()
    {
        CockpitThemePalette p = CockpitThemePalette.Resolve(CockpitThemePreset.Sv78Tiltrotor);
        return new CockpitThemePalette(
            p.Ground, p.Surface, p.Raised, p.Inert,
            p.Hairline, p.Frame, p.Ink, p.Dim, p.Muted,
            p.Info, p.Primary, p.Ready, p.Caution, p.Danger,
            p.Info, p.Friendly, p.Hostile);
    }

    protected override void OnStartCustom()
    {
        drive = aircraft.GetComponent<Sv78Propulsion>();
        doors = aircraft.GetComponent<Sv78DoorAndHoistOps>();
        damage = aircraft.GetComponent<Sv78Damage>();
        warning = aircraft.GetComponent<MissileWarning>();
        glass = aircraft.GetComponent<CockpitGlass>();
        if (foldSelector != null) foldRest = foldSelector.localRotation;
        if (cockpitPart != null)
        {
            lastCockpitHp = cockpitPart.hitPoints;
            lastNacelleHealth = damage != null ? damage.NacelleHealth(0) + damage.NacelleHealth(1) : 2f;
        }
    }

    protected override void OnInsideControls(float dt, bool wasInside)
    {
        if (foldSelector != null && drive != null)
            foldSelector.localRotation = foldRest * Quaternion.AngleAxis(40f * Mathf.Clamp01(drive.FoldDeg / 90f), Vector3.right);
    }

    protected override void OnPostVisibility(bool inside)
    {
        if (inside && GameManager.IsLocalAircraft(aircraft))
            CloseHudLoadingPanel();
    }

    protected override void PollFaultsAndLasing(bool inside, bool powered)
    {
        // The displays see hits on the cockpit themselves; a nacelle shakes them as well.
        float cockpitHp = cockpitPart != null ? cockpitPart.hitPoints : 100f;
        float nacelleHealth = damage != null ? damage.NacelleHealth(0) + damage.NacelleHealth(1) : 2f;
        bool nacelleHit = nacelleHealth < lastNacelleHealth - 0.05f;
        if (lastCockpitHp >= 0f && (cockpitHp < lastCockpitHp - 1.5f || nacelleHit))
            TriggerHitGlitch(0.70f, 0.36f);
        if (nacelleHit && glass != null) glass.Disturb(0.36f);
        lastCockpitHp = cockpitHp;
        lastNacelleHealth = nacelleHealth;
    }

    protected override void OnInsidePoweredFrame() => UpdateInstruments();

    protected override void OnInsidePostStep() => UpdateDeckLights();

    protected override void ApplyCustomBootEmissives(float t, in BootFrameState frame)
    {
        SetEmissiveBrightness(gaugesRenderer, dispBlock, Mathf.InverseLerp(0.30f, 0.74f, t), DisplayNominalEmission, preserveBlock: true);
        SetEmissiveBrightness(browRenderer, lampBlock, Mathf.InverseLerp(0.30f, 0.74f, t), DisplayNominalEmission, preserveBlock: false);
        SetEmissiveBrightness(selectorHub, lampBlock, Mathf.InverseLerp(.10f, .52f, t), .92f, preserveBlock: false);
    }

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
        Write(gaugesRenderer);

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

    private void UpdateDeckLights()
    {
        if (deckProbe == null) return;
        float t = BootProgress;
        float day = AircraftCockpitUiKit.Daylight();
        RenderSettings.ambientProbe.Evaluate(skyDir, skyColor);
        float lampsOn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.24f, .70f, t));
        float flood = 1f - lampsOn;
        Color currentDome = DomeTint;
        Color outside = Color.Lerp(currentDome.linear, skyColor[0], 1f - currentDome.a)
                      + FloodLight * ((.35f * skyColor[0].grayscale + .3f) * flood);
        float pulse = t < .04f ? 0f
            : t < .24f ? Mathf.SmoothStep(0f, 2.8f, Mathf.InverseLerp(.04f, .24f, t))
            : t < .78f ? Mathf.Lerp(2.8f, 1.25f, Mathf.InverseLerp(.24f, .78f, t))
            : Mathf.Lerp(1.25f, 1f, Mathf.InverseLerp(.78f, 1f, t));
        Color barPort = RimCyanColor.linear * (pulse * PanelGain), barStbd = barPort;
        List<Missile> known = warning != null && Powered ? warning.knownMissiles : null;
        if (known != null && known.Count > 0)
        {
            Color alarm = uiPalette.Danger.linear * (1.6f * (.55f + .45f * Mathf.Sin(Time.time * Mathf.PI * 4f)));
            for (int i = 0; i < known.Count; i++)
            {
                if (known[i] == null) continue;
                if (aircraft.transform.InverseTransformPoint(known[i].transform.position).x < 0f) barPort = alarm;
                else barStbd = alarm;
            }
        }
        float lamps = lampsOn * PanelGain;
        float domes = 1.4f * (lampsOn * (1f - day) + .3f * flood);
        float legend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.08f, .38f, t)) * .9f * PanelGain;
        Shader.SetGlobalVector(BarPortId, barPort);
        Shader.SetGlobalVector(BarStbdId, barStbd);
        Shader.SetGlobalVector(OutsideId, outside);
        Shader.SetGlobalVector(LampsId, new Vector4(lamps, lamps, lamps, domes));
        Shader.SetGlobalVector(LegendId, new Vector4(legend, legend, legend, 1f));
        Shader.SetGlobalMatrix(ToCockpitId, deckProbe.worldToLocalMatrix);
    }
}

/// <summary>Feeds the SV-78's displays: rotors, cabin, landing zone, stealth suite.</summary>
internal sealed class Sv78GlassFeed : MonoBehaviour, ICockpitGlassFeed
{
    [SerializeField] private Aircraft aircraft;
    private Sv78Propulsion drive;
    private Sv78DoorAndHoistOps ops;
    private Sv78StealthSystems stealth;
    private Sv78Damage damage;

    internal void Configure(Aircraft owner) => aircraft = owner;

    private void Start()
    {
        if (aircraft == null) return;
        drive = aircraft.GetComponent<Sv78Propulsion>();
        ops = aircraft.GetComponent<Sv78DoorAndHoistOps>();
        stealth = aircraft.GetComponent<Sv78StealthSystems>();
        damage = aircraft.GetComponent<Sv78Damage>();
    }

    public void Feed(GlassData data)
    {
        if (aircraft == null) return;
        Rotors(data);
        Cabin(data);
        Suite(data);
        if (damage == null) return;
        Nacelle(data, "NACELLE L", damage.NacelleHealth(0));
        Nacelle(data, "NACELLE R", damage.NacelleHealth(1));
    }

    private void Rotors(GlassData data)
    {
        if (drive == null) return;
        Sv78RotorPage page = data.Page<Sv78RotorPage>();
        page.Phase = drive.Phase;
        page.Mode = drive.RequestMode;
        page.Tilt = Mathf.Clamp(drive.TiltDeg, 0f, Sv78Propulsion.BrakeSwivelLimit);
        page.Rpm = Mathf.Clamp01(drive.RotorRpmRatio);
        page.Fold = Mathf.Clamp01(drive.FoldDeg / 90f);
        data.Row("BLADES", Sv78RotorPage.FoldWord(page.Fold), page.Fold > 0.01f && page.Fold < 0.99f ? GlassLevel.Caution : GlassLevel.None);
    }

    private void Cabin(GlassData data)
    {
        Sv78CabinPage page = data.Page<Sv78CabinPage>();
        if (aircraft.rb != null)
        {
            // Over the ground along the heading, not the tilted body: a vertical descent with the nose up shows no drift.
            Vector3 velocity = aircraft.rb.linearVelocity;
            Vector3 forward = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < .0001f) forward = Vector3.Cross(aircraft.transform.right, Vector3.up);
            forward.Normalize();
            page.Forward = Vector3.Dot(velocity, forward);
            page.Right = Vector3.Dot(velocity, Vector3.Cross(Vector3.up, forward));
        }
        page.Zone = Sv78CabinPage.ZoneWord(stealth != null ? stealth.LzStatusText : null, out page.ZoneLevel);
        // A missing surface sample is not a measured slope of zero.
        page.Slope = stealth != null && page.Zone != "STANDBY" && page.Zone != "NO GROUND" && page.Zone != "TOO HIGH" && page.Zone != "WATER, NO ROPE"
            ? stealth.LzSlopeDeg : float.NaN;
        // In cruise the ground below is no landing zone: no alarm about it.
        if (drive != null && drive.Phase == Sv78StopFoldPhase.StopFoldJetCruise) { page.Zone = "CRUISE"; page.ZoneLevel = GlassLevel.None; page.Slope = float.NaN; }
        if (ops == null) return;
        float travel = page.DoorTravel = Mathf.Clamp01(ops.DoorAmount);
        bool locked = ops.DoorsBlockedReason != null;
        page.Doors = travel >= .99f ? "OPEN" : travel > .01f ? "MOVING" : locked ? "LOCKED" : "SHUT";
        page.DoorsLevel = travel > .01f ? GlassLevel.Caution : GlassLevel.None;
        page.Hoist = ops.HoistAmount >= .99f ? "OUT" : ops.HoistAmount > .01f ? "MOVING" : "STOWED";
        page.HoistLevel = ops.HoistAmount > .01f ? GlassLevel.Caution : GlassLevel.None;
        data.Row("DOORS", page.Doors, page.DoorsLevel);
    }

    private void Suite(GlassData data)
    {
        if (stealth == null) return;
        data.Row("RADAR SIZE", stealth.LiveRcs, "M2", 3);
        data.Row("JAMMER", stealth.DrfmOverheated ? "COOLING" : EmissionWord(stealth.EffectiveEmcon), stealth.DrfmOverheated ? GlassLevel.Caution : GlassLevel.None);
        if (stealth.DaircmLasing) data.Row("IR LASERS", "FIRING", GlassLevel.Caution);
        else if (stealth.DaircmOverheated) data.Row("IR LASERS", "COOLING", GlassLevel.Caution);
        else data.Row("IR LASERS", stealth.DaircmCharge * 100f, "%", 0, GlassLevel.None, Mathf.Clamp01(stealth.DaircmCharge));
        data.Row("QUIET ROTOR", stealth.QuietRotor ? "ON" : "OFF");
        data.Row("LOW FLIGHT", stealth.TfrNoe ? "ON" : "OFF");
        if (stealth.DaircmLasing) data.Alert(GlassLevel.Caution, "IR LASER FIRING");
    }

    private static string EmissionWord(Sv78EmconMode mode) =>
        mode == Sv78EmconMode.PassiveLo ? "SILENT" : mode == Sv78EmconMode.DrfmCancel ? "CANCEL" : "GHOST";

    private static void Nacelle(GlassData data, string name, float health)
    {
        // Only a hurt one takes a line.
        if (health < 0.98f) data.Row(name, health * 100f, "%", 0, health < 0.35f ? GlassLevel.Warning : GlassLevel.Caution);
    }
}

internal static class Sv78StatusDisplay
{
    private const string MapIconAsset = "BoscaliSummer.SV78Shearwater.MapIcon";
    private const string StoresProfileAsset = "BoscaliSummer.SV78Shearwater.StoresProfile";
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;

    private static readonly Vector2[] PylonPositions =
    {
        new Vector2(0f, 52f),    // 0: Chin 30mm Stealth Turret
        new Vector2(-26f, -6f),  // 1: Left Inboard Wing
        new Vector2(26f, -6f),   // 2: Right Inboard Wing
        new Vector2(-48f, -12f), // 3: Left Mid-Wing
        new Vector2(48f, -12f),  // 4: Right Mid-Wing
        new Vector2(0f, -24f),   // 5: Pressurised Cabin
    };

    internal static void RefitStores(Aircraft aircraft, Cockpit cockpit)
    {
        if (GameManager.IsHeadless || aircraft == null || cockpit == null) return;
        GameObject source = cockpit.tacScreenUIPrefab;
        if (source == null || source.GetComponentInChildren<PylonIndicator>(true) == null) return;

        GameObject display = Object.Instantiate(source, aircraft.transform.parent);
        display.name = "BS_SV78_TacScreen";
        foreach (BootHandler boot in display.GetComponentsInChildren<BootHandler>(true))
            Object.DestroyImmediate(boot);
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
            AircraftCockpitUiKit.RefitPylonPositions(
                indicator, profile, count, PylonPositions,
                new Vector2(10f, 9f), new Vector2(0f, -34f), "Sv78Station", capToDonorCount: true);
            AircraftCockpitUiKit.NumberStations(
                aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null,
                indicator.pylonElementSets.Length);
        }

        Sv78TacticalVector.Install(display);
        cockpit.tacScreenUIPrefab = display;
    }

    internal static void RefitMapAndStatus(Aircraft aircraft, AircraftParameters parameters) =>
        AircraftCockpitUiKit.RefitMapAndStatusDisplay(
            aircraft, parameters, LoadMapIcon(), LoadStoresProfile(), "BS_SV78_StatusDisplay");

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

internal sealed class Sv78TacticalVector : AirframeTacticalVectorBase
{
    private Sv78Propulsion propulsion;
    private Sv78FlightRequestMode shownMode = (Sv78FlightRequestMode)255;
    private int shownTilt = -1;

    internal static void Install(GameObject display)
    {
        NozzleGauge gauge = display.GetComponentInChildren<NozzleGauge>(true);
        if (gauge == null || gauge.label == null) return;
        Sv78TacticalVector tv = gauge.gameObject.AddComponent<Sv78TacticalVector>();
        tv.label = gauge.label;
    }

    internal override void Bind(Aircraft aircraft) =>
        propulsion = aircraft != null ? aircraft.GetComponent<Sv78Propulsion>() : null;

    protected override bool TryBuildCaption(ref string cachedCaption)
    {
        if (propulsion == null) return false;
        Sv78FlightRequestMode mode = propulsion.RequestMode;
        int tilt = Mathf.RoundToInt(propulsion.TiltDeg);
        if (shownMode != mode || shownTilt != tilt)
        {
            shownMode = mode;
            shownTilt = tilt;
            cachedCaption = Sv78Propulsion.ModeLabel(mode) + " " + tilt + "°";
        }
        return true;
    }
}
