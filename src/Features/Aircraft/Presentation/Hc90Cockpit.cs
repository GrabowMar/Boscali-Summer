using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

/// <summary>
/// Panoramic Command Bridge &amp; Cockpit setup for HC-90 Albatross:
/// seats 2 pilots, pins the pilot eye at the port helm behind the instrument panel,
/// installs live CockpitGlass on all 10 individual displays, adds day/night bridge lighting,
/// and provides multi-station bridge camera views (Command Helm, Air Boss, Tactical Bridge, Ventral Bay).
/// </summary>
internal static class Hc90Cockpit
{
    private const string MapIconAsset = "BoscaliSummer.HC90Albatross.MapIcon";
    private const string StoresProfileAsset = "BoscaliSummer.HC90Albatross.StoresProfile";
    private const float StickPivotDrop = 0.04f;

    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart islandPart = AircraftCockpitUiKit.ResolvePart(nodes, "Island_Port", "Hull_Mid_L");
        if (cockpit == null || islandPart == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("HC-90 Albatross requires native cockpit, Island_Port damage part, and pilot.");

        aircraft.cockpit = islandPart;
        if (!cockpit.transform.IsChildOf(islandPart.transform))
            cockpit.transform.SetParent(islandPart.transform, true);
        SeatCrew(aircraft, islandPart, nodes);

        Transform pilotEye = nodes.TryGetValue("CamPoint_Pilot", out Transform cp) && cp != null
            ? cp
            : (nodes.TryGetValue("pilot", out Transform pp) ? pp : null);
        if (pilotEye != null)
        {
            pilotEye.rotation = aircraft.transform.rotation;
            aircraft.cockpitViewPoint = pilotEye;
        }

        Renderer oldScreen = cockpit.tacScreenRender;
        Renderer tacScreen = nodes.TryGetValue("TacticalScreen", out Transform tacNode) && tacNode != null
            ? tacNode.GetComponent<Renderer>()
            : null;
        int cockpitLayer = oldScreen != null ? oldScreen.gameObject.layer : 21;
        if (oldScreen != null && tacScreen != null && oldScreen.sharedMaterial != null)
        {
            tacScreen.sharedMaterial = oldScreen.sharedMaterial;
            cockpit.tacScreenRender = tacScreen;
        }
        cockpit.aircraft = aircraft;

        Sprite mapIcon = LoadSprite(ref cachedMapIcon, MapIconAsset, 512 * 1024);
        Sprite storesProfile = LoadSprite(ref cachedStoresProfile, StoresProfileAsset, 1024 * 1024);
        AircraftCockpitUiKit.RefitMapAndStatusDisplay(aircraft, parameters, mapIcon, storesProfile, "BS_HC90_StatusDisplay");

        BindControls(aircraft, cockpit, nodes);
        BindVisibility(aircraft, nodes, cockpitLayer);

        Hc90BridgeLights.Install(aircraft, islandPart, nodes, cockpitLayer);
        Hc90BridgeViews.Install(aircraft, nodes);
        Hc90BridgeCrew.Install(aircraft, islandPart, nodes, cockpitLayer);
        Hc90MapTable.Install(aircraft, islandPart, nodes, cockpitLayer);
        var glassNodes = new Dictionary<string, Transform>(nodes, StringComparer.Ordinal);
        foreach (CockpitGlassScreen s in Hc90Glass.Spec.Screens)
        {
            if (s.Tactical) continue;
            if (!nodes.TryGetValue(s.Node, out Transform screenMesh) || screenMesh == null) continue;
            var anchor = new GameObject(s.Node) { layer = cockpitLayer };
            anchor.transform.SetParent(screenMesh, false);
            anchor.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            anchor.transform.localRotation = Quaternion.identity;
            anchor.transform.localScale = Vector3.one;
            glassNodes[s.Node] = anchor.transform;
        }
        CockpitGlass.Install(aircraft, islandPart, glassNodes, Hc90Glass.Spec.Key);
        aircraft.gameObject.AddComponent<Hc90GlassFeed>().Configure(aircraft);
    }

    private static Sprite LoadSprite(ref Sprite cache, string key, int maxBytes)
    {
        if (cache != null) return cache;
        cache = AssetStore.Sprite(key, 100f, maxBytes);
        if (cache != null) cache.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cache;
    }

    private static void SeatCrew(Aircraft aircraft, UnitPart islandPart, Dictionary<string, Transform> nodes)
    {
        Transform seatP = nodes.TryGetValue("HelmChair_Fwd_P", out Transform sp) ? sp : null;
        Transform seatS = nodes.TryGetValue("HelmChair_Fwd_S", out Transform ss) ? ss : null;
        Pilot pilotL = aircraft.pilots[0];
        Pilot pilotR = aircraft.pilots.Length >= 2 && aircraft.pilots[1] != null ? aircraft.pilots[1] : null;
        if (pilotR == null && seatS != null && pilotL != null)
        {
            pilotR = Object.Instantiate(pilotL, pilotL.transform.parent, false);
            pilotR.name = "pilot_Copilot";
        }
        Pilot[] crew = pilotR != null ? new[] { pilotL, pilotR } : new[] { pilotL };
        for (int i = 2; i < aircraft.pilots.Length; i++)
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = crew;

        for (int s = 0; s < crew.Length; s++)
        {
            Pilot p = crew[s];
            if (p == null) continue;
            Transform anchor = s == 0 ? seatP : seatS;
            if (anchor != null)
            {
                p.transform.SetParent(anchor, false);
                p.transform.SetPositionAndRotation(anchor.position + aircraft.transform.up * 0.62f, aircraft.transform.rotation);
            }
            p.transform.localScale = Vector3.one * 0.94f;
            p.aircraft = aircraft;
            p.unitPart = islandPart;
            if (p.pilotCollider != null) p.pilotCollider.enabled = true;
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = false;
        }
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        var sticks = new List<Cockpit.Joystick>(2);
        if (nodes.TryGetValue("Stick_Helm_P", out Transform stickP) && stickP != null)
            sticks.Add(new Cockpit.Joystick { transform = AircraftCockpitUiKit.MotionPivot(stickP, aircraft, "Hc90StickMotion_P", -aircraft.transform.up * StickPivotDrop), range = 10f });
        if (nodes.TryGetValue("Stick_Helm_S", out Transform stickS) && stickS != null)
            sticks.Add(new Cockpit.Joystick { transform = AircraftCockpitUiKit.MotionPivot(stickS, aircraft, "Hc90StickMotion_S", -aircraft.transform.up * StickPivotDrop), range = 10f });
        if (sticks.Count > 0) cockpit.joysticks = sticks.ToArray();

        var throttles = new List<Cockpit.Throttle>(2);
        if (nodes.TryGetValue("Throttle_Helm_P", out Transform thrP) && thrP != null)
            throttles.Add(new Cockpit.Throttle { transform = AircraftCockpitUiKit.MotionPivot(thrP, aircraft, "Hc90ThrMotion_P", Vector3.zero), rotation = true, motion = false, range = 22f });
        if (nodes.TryGetValue("Throttle_Helm_S", out Transform thrS) && thrS != null)
            throttles.Add(new Cockpit.Throttle { transform = AircraftCockpitUiKit.MotionPivot(thrS, aircraft, "Hc90ThrMotion_S", Vector3.zero), rotation = true, motion = false, range = 22f });
        if (throttles.Count > 0) cockpit.throttles = throttles.ToArray();
    }

    private static void BindVisibility(Aircraft aircraft, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        var inside = new List<Renderer>(64);
        var insideSet = new HashSet<Renderer>();
        void AddInside(Renderer r) { if (r != null && insideSet.Add(r)) inside.Add(r); }

        if (nodes.TryGetValue("Bridge_Interior", out Transform br) && br != null)
        {
            foreach (Renderer r in br.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                bool inCrew = false;
                if (aircraft.pilots != null)
                    for (int i = 0; i < aircraft.pilots.Length; i++)
                        if (aircraft.pilots[i] != null && r.transform.IsChildOf(aircraft.pilots[i].transform)) { inCrew = true; break; }
                if (!inCrew) AddInside(r);
            }
        }
        if (nodes.TryGetValue("Glass_Bridge_InternalView", out Transform giv) && giv != null && giv.TryGetComponent(out Renderer givr))
            AddInside(givr);
        // Disable redundant doubled Glass_Bridge_Int shell so interior glazing renders once (no double overdraw/glare).
        if (nodes.TryGetValue("Glass_Bridge_Int", out Transform gi) && gi != null && gi.TryGetComponent(out Renderer gir))
        {
            gir.enabled = false;
            gir.forceRenderingOff = true;
        }

        for (int i = 0; i < inside.Count; i++)
        {
            inside[i].gameObject.layer = cockpitLayer;
            inside[i].shadowCastingMode = ShadowCastingMode.Off;
            inside[i].receiveShadows = false;
            inside[i].enabled = false;
        }

        // Only hide exterior outer tinted bridge glass when sitting inside, keeping all hulls/decks/rotors visible!
        var exterior = new List<Renderer>(2);
        if (nodes.TryGetValue("Glass_Bridge", out Transform eg) && eg != null && eg.TryGetComponent(out Renderer egr))
            exterior.Add(egr);

        aircraft.cockpitRenderers = inside.ToArray();
        aircraft.exteriorRenderers = exterior.ToArray();
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }
}

/// <summary>Multi-zone Groza-grade bridge illumination on cockpitLayer: cool ceiling fill, warm console task lights, map key, red alert.</summary>
internal sealed class Hc90BridgeLights : MonoBehaviour
{
    private static readonly Color CeilTint = new Color(0.92f, 0.96f, 1.0f);
    private static readonly Color PanelTint = new Color(1.0f, 0.95f, 0.88f);
    private static readonly Color MapKeyTint = new Color(0.86f, 0.95f, 1.0f);
    private static readonly Color AlarmTint = new Color(1.0f, 0.16f, 0.10f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Light[] ceilLights = Array.Empty<Light>();
    [SerializeField] private Light[] panelLights = Array.Empty<Light>();
    [SerializeField] private Light mapKeyLight;
    private bool lit;

    internal static void Install(Aircraft aircraft, UnitPart islandPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        var comp = aircraft.gameObject.AddComponent<Hc90BridgeLights>();
        comp.aircraft = aircraft;

        Light MakeAt(string name, Vector3 worldPos, Color col, float range, float intensity)
        {
            var go = new GameObject(name) { layer = cockpitLayer };
            go.transform.SetParent(islandPart.transform, false);
            go.transform.position = worldPos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = col;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << cockpitLayer;
            l.enabled = false;
            return l;
        }

        Vector3 up = aircraft.transform.up;
        Vector3 fwd = aircraft.transform.forward;
        bool hasP = nodes.TryGetValue("CamPoint_Pilot", out Transform cp) && cp != null;
        bool hasS = nodes.TryGetValue("CamPoint_Copilot", out Transform cs) && cs != null;
        bool hasO = nodes.TryGetValue("CamPoint_Ops", out Transform co) && co != null;
        Transform mapNode = nodes.TryGetValue("Screen_TacMap", out Transform sm) && sm != null
            ? sm
            : (nodes.TryGetValue("MapTable_Center", out Transform mc) ? mc : null);

        var cList = new List<Light>(3);
        var pList = new List<Light>(2);

        if (hasP || hasS)
        {
            Vector3 helmMid = hasP && hasS ? (cp.position + cs.position) * 0.5f : (hasP ? cp.position : cs.position);
            cList.Add(MakeAt("Hc90Ceil_Fwd", helmMid + up * 1.35f - fwd * 2.4f, CeilTint, 12.0f, 3.2f)); // behind the crew, clear of the overhead panel
        }
        if (hasP) pList.Add(MakeAt("Hc90Panel_P", cp.position + up * 0.15f - fwd * 0.45f, PanelTint, 3.8f, 0.45f));
        if (hasS) pList.Add(MakeAt("Hc90Panel_S", cs.position + up * 0.15f - fwd * 0.45f, PanelTint, 3.8f, 0.45f));

        if (mapNode != null)
        {
            Vector3 mapBase = mapNode.position;
            Vector3 helmRef = hasP && hasS ? (cp.position + cs.position) * 0.5f : (hasP ? cp.position : mapBase + fwd * 8.0f);
            Vector3 midPos = Vector3.Lerp(helmRef, mapBase, 0.45f) + up * 2.15f;
            cList.Add(MakeAt("Hc90Ceil_Mid", midPos, CeilTint, 14.0f, 3.2f));
            Vector3 aftPos = (hasO ? Vector3.Lerp(mapBase, co.position, 0.35f) : mapBase - fwd * 1.2f) + up * 2.25f;
            cList.Add(MakeAt("Hc90Ceil_Aft", aftPos, CeilTint, 16.0f, 3.2f));
            comp.mapKeyLight = MakeAt("Hc90Map_Key", mapBase + up * 1.85f, MapKeyTint, 8.0f, 2.8f);
        }
        else if (hasO)
        {
            cList.Add(MakeAt("Hc90Ceil_Mid", co.position + up * 1.85f + fwd * 3.0f, CeilTint, 14.0f, 3.2f));
            cList.Add(MakeAt("Hc90Ceil_Aft", co.position + up * 1.85f - fwd * 1.2f, CeilTint, 16.0f, 3.2f));
        }

        comp.ceilLights = cList.ToArray();
        comp.panelLights = pList.ToArray();
    }

    private void LateUpdate()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool inside = cam != null && cam.followingUnit == aircraft && CameraStateManager.cameraMode == CameraMode.cockpit;
        if (inside != lit)
        {
            lit = inside;
            for (int i = 0; i < ceilLights.Length; i++) if (ceilLights[i] != null) ceilLights[i].enabled = lit;
            for (int i = 0; i < panelLights.Length; i++) if (panelLights[i] != null) panelLights[i].enabled = lit;
            if (mapKeyLight != null) mapKeyLight.enabled = lit;
        }
        if (!lit) return;

        float day = AircraftCockpitUiKit.Daylight();
        MissileWarning warn = aircraft.GetMissileWarningSystem();
        bool alert = warn != null && warn.knownMissiles != null && warn.knownMissiles.Count > 0;
        float pulse = alert ? 0.55f + 0.45f * Mathf.Sin(Time.time * 12f) : 1f;

        Color cCol = alert ? Color.Lerp(CeilTint, AlarmTint, 0.78f * pulse) : CeilTint;
        for (int i = 0; i < ceilLights.Length; i++)
            if (ceilLights[i] != null)
            {
                float cInt = i == 0 ? Mathf.Lerp(1.85f, 4.0f, day) : Mathf.Lerp(1.4f, 4.2f, day);
                ceilLights[i].color = cCol;
                ceilLights[i].intensity = cInt;
            }

        float pInt = Mathf.Lerp(0.28f, 1.5f, day);
        for (int i = 0; i < panelLights.Length; i++)
            if (panelLights[i] != null) { panelLights[i].color = PanelTint; panelLights[i].intensity = pInt; }

        if (mapKeyLight != null)
        {
            mapKeyLight.color = alert ? Color.Lerp(MapKeyTint, AlarmTint, 0.42f * pulse) : MapKeyTint;
            mapKeyLight.intensity = Mathf.Lerp(0.95f, 3.4f, day);
        }

        Hc90Materials.SetCabinGlow(day);
    }
}

/// <summary>Multi-station camera views aboard HC-90: Command Helm, Air Boss, Tactical Bridge, Ventral Bay.</summary>
internal sealed class Hc90BridgeViews : MonoBehaviour
{
    private const float Tap = 0.3f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform[] views = Array.Empty<Transform>();
    [SerializeField] private string[] labels = Array.Empty<string>();
    private Quaternion[] facing = Array.Empty<Quaternion>();
    private int current;
    private float pressed;
    private bool aboard;

    internal int CurrentIndex => current;
    internal int ViewCount => views.Length;
    internal string CurrentLabel => current >= 0 && current < labels.Length ? labels[current] : "";

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (views == null || views.Length == 0)
        {
            var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != null && !nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
            BindViews(nodes);
        }
        else if (facing == null || facing.Length != views.Length)
        {
            facing = Array.ConvertAll(views, v => v != null ? v.localRotation : Quaternion.identity);
        }
    }

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var comp = aircraft.gameObject.AddComponent<Hc90BridgeViews>();
        comp.aircraft = aircraft;
        comp.BindViews(nodes);
    }

    private void BindViews(Dictionary<string, Transform> nodes)
    {
        var vList = new List<Transform>(4);
        var lList = new List<string>(4);
        Transform mapFocus = nodes.TryGetValue("MapTable_Center", out Transform mc) && mc != null
            ? mc
            : (nodes.TryGetValue("Screen_TacMap", out Transform sm) ? sm : null);

        void Add(string node, string label, bool extraStation, Transform lookTarget = null)
        {
            if (nodes.TryGetValue(node, out Transform t) && t != null)
            {
                Quaternion rot = aircraft.transform.rotation;
                if (lookTarget != null)
                {
                    Vector3 flat = Vector3.ProjectOnPlane(lookTarget.position - t.position, aircraft.transform.up);
                    if (flat.sqrMagnitude > 0.04f)
                        rot = Quaternion.LookRotation(flat.normalized, aircraft.transform.up);
                }
                t.rotation = rot;
                if (extraStation && t.GetComponent<CockpitSeatControls>() == null)
                    t.gameObject.AddComponent<CockpitSeatControls>().hasAuthoredBody = true;
                vList.Add(t);
                lList.Add(label);
            }
        }
        Add("CamPoint_Pilot", "COMMAND HELM", false);
        Add("CamPoint_Copilot", "AIR BOSS", true);
        Add("CamPoint_Ops", "TACTICAL BRIDGE", true, mapFocus);
        Add("CamPoint_Bay", "VENTRAL BAY", true);
        views = vList.ToArray();
        labels = lList.ToArray();
        facing = Array.ConvertAll(views, v => v != null ? v.localRotation : Quaternion.identity);
    }

    private void Update()
    {
        if (aircraft == null || views.Length <= 1) return;
        KeyCode key = MegaplaneSettings.Current != null ? MegaplaneSettings.Current.BridgeViewKey.Value : KeyCode.O;
        if (Input.GetKeyDown(key)) pressed = Free() ? Time.unscaledTime : 0f;
        else if (Input.GetKeyUp(key) && pressed > 0f && Time.unscaledTime - pressed < Tap && Free())
        {
            pressed = 0f;
            if (Take((current + 1) % views.Length) && SceneSingleton<AircraftActionsReport>.i != null)
                SceneSingleton<AircraftActionsReport>.i.ReportText("HC-90 STATION: " + labels[current], 2.5f);
        }
    }

    private void LateUpdate()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool riding = cam != null && cam.followingUnit == aircraft && CameraStateManager.cameraMode == CameraMode.cockpit;
        if (riding && !aboard)
        {
            if (current != 0) Settle();
            else SyncPilotVisibility();
        }
        aboard = riding;
    }

    private bool Free() =>
        GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled && GameManager.flightControlsEnabled &&
        !InputFieldChecker.InsideInputField && !MapTool.QuickMapActive &&
        CameraStateManager.cameraMode == CameraMode.cockpit;

    internal bool Take(int index)
    {
        if (aircraft == null || views.Length == 0) return false;
        current = Mathf.Clamp(index, 0, views.Length - 1);
        aircraft.cockpitViewPoint = views[current];
        Settle();
        return true;
    }

    // Mirrors MegaplaneBridge.Settle: keep eye pinned on active station and reveal seated pilots from aft stations.
    private void Settle()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.followingUnit != aircraft || CameraStateManager.cameraMode != CameraMode.cockpit || cam.cameraPivot == null) return;
        if (facing != null && current < facing.Length)
            views[current].localRotation = facing[current];
        cam.cameraPivot.transform.SetParent(views[current], false);
        cam.cameraPivot.transform.localPosition = Vector3.zero;
        cam.cameraPivot.transform.localRotation = Quaternion.identity;
        SyncPilotVisibility();
    }

    private void SyncPilotVisibility()
    {
        if (aircraft == null || aircraft.pilots == null) return;
        for (int i = 0; i < aircraft.pilots.Length; i++)
        {
            Pilot pilot = aircraft.pilots[i];
            if (pilot != null && !pilot.ejected)
                pilot.TogglePilotVisibility(current != 0 || i != 0);
        }
    }
}

/// <summary>Baked seated watch crew and standing map-table officers inside the HC-90 command bridge.</summary>
[DefaultExecutionOrder(1001)]
internal sealed class Hc90BridgeCrew : MonoBehaviour
{
    private const float SeenRange = 60f;
    private const float CushionY = 0.56f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart islandPart;
    [SerializeField] private Transform[] watchSeats = Array.Empty<Transform>();
    [SerializeField] private Transform standLeft;
    [SerializeField] private Transform standRight;
    [SerializeField] private Transform mapTableRef;
    [SerializeField] private int cockpitLayer;

    private readonly List<GameObject> crew = new List<GameObject>();
    private Mesh sitting;
    private Mesh standing;
    private Material yellow;
    private float sinceSpawn;

    internal int CrewCount => crew.Count;

    internal static void Install(Aircraft aircraft, UnitPart islandPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        if (GameManager.IsHeadless) return;
        var seats = new List<Transform>(6);
        for (int i = 1; i <= 6; i++)
            if (nodes.TryGetValue("BridgeCrew_Watch_" + i, out Transform ws) && ws != null)
                seats.Add(ws);
        if (seats.Count == 0)
        {
            foreach (string name in new[] { "HelmChair_P1", "HelmChair_P2", "HelmChair_P3", "HelmChair_S1", "HelmChair_S2", "HelmChair_S3" })
                if (nodes.TryGetValue(name, out Transform ch) && ch != null)
                    seats.Add(ch);
        }
        nodes.TryGetValue("BridgeCrew_Map_L", out Transform mapL);
        nodes.TryGetValue("BridgeCrew_Map_R", out Transform mapR);
        Transform mapRef = nodes.TryGetValue("MapTable_Center", out Transform mc) && mc != null
            ? mc
            : (nodes.TryGetValue("Screen_TacMap", out Transform sm) ? sm : null);
        if (seats.Count == 0 && mapL == null && mapR == null && mapRef == null) return;

        var comp = aircraft.gameObject.AddComponent<Hc90BridgeCrew>();
        comp.aircraft = aircraft;
        comp.islandPart = islandPart;
        comp.watchSeats = seats.ToArray();
        comp.standLeft = mapL;
        comp.standRight = mapR;
        comp.mapTableRef = mapRef;
        comp.cockpitLayer = cockpitLayer;
    }

    private void OnDestroy()
    {
        if (sitting != null) Destroy(sitting);
        if (standing != null) Destroy(standing);
        if (yellow != null) Destroy(yellow);
    }

    private void LateUpdate()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.mainCamera == null || aircraft == null) return;
        sinceSpawn += Time.deltaTime;
        bool whole = islandPart != null && !islandPart.IsDetached() && !aircraft.disabled;
        Vector3 anchor = mapTableRef != null ? mapTableRef.position : islandPart != null ? islandPart.transform.position : transform.position;
        bool near = whole && (cam.mainCamera.transform.position - anchor).sqrMagnitude < SeenRange * SeenRange;
        if (near && crew.Count == 0 && sinceSpawn > 1.5f) Man();
        for (int i = 0; i < crew.Count; i++)
            if (crew[i] != null && crew[i].activeSelf != near)
                crew[i].SetActive(near);
    }

    private void Man()
    {
        Pilot sitter = null;
        if (aircraft.pilots != null)
            for (int i = 0; i < aircraft.pilots.Length; i++)
                if (aircraft.pilots[i] != null && !aircraft.pilots[i].ejected && !aircraft.pilots[i].dead)
                {
                    sitter = aircraft.pilots[i];
                    break;
                }
        SkinnedMeshRenderer body = null;
        Transform hips = null;
        if (sitter != null)
        {
            foreach (SkinnedMeshRenderer worn in sitter.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (worn == null || worn.sharedMesh == null) continue;
                Transform found = Array.Find(worn.bones, b => b != null && b.name == "pelvis");
                if (found != null) { body = worn; hips = found; break; }
            }
        }
        if (body == null) { sinceSpawn = -10f; return; }

        sitting = new Mesh { name = "Hc90CrewSeated" };
        body.BakeMesh(sitting);
        Quaternion level = Quaternion.Inverse(sitter.transform.rotation);
        Quaternion turn = level * body.transform.rotation;
        Vector3 offset = level * (body.transform.position - hips.position);

        Stand(body);

        for (int i = 0; i < watchSeats.Length; i++)
        {
            Transform seat = watchSeats[i];
            if (seat == null) continue;
            Join(sitting, body.sharedMaterials, seat, new Vector3(0f, CushionY, -0.05f) + offset, turn);
        }
    }

    private void Stand(SkinnedMeshRenderer worn)
    {
        if (worn.sharedMesh == null || worn.sharedMesh.bindposes == null || worn.sharedMesh.bindposes.Length != 16) return;
        if (worn.sharedMaterial == null) return;
        if (standLeft == null && standRight == null && mapTableRef == null) return;

        try
        {
            Transform host = islandPart != null ? islandPart.transform : transform;
            SkinnedMeshRenderer body = PalagliderVisuals.Dress(host, worn.sharedMaterial, worn.sharedMesh);
            if (body == null) return;
            var bones = new PilotSkeleton(body);
            for (int i = 0; i < bones.Rest.Length; i++) bones.Bone(i, Quaternion.identity, bones.Rest[i]);
            for (int arm = PilotSkeleton.UpperArm; arm < PilotSkeleton.Thigh; arm += 3)
            {
                float side = Mathf.Sign(bones.Rest[arm].x);
                bones.Limb(arm, Quaternion.identity, bones.Rest[arm], new Vector3(side * 0.23f, 0.02f, 0.36f), new Vector3(side * 0.5f, -0.3f, -1f), Quaternion.identity, false);
                bones.Bone(arm + 2, Quaternion.FromToRotation(bones.Rest[arm + 2] - bones.Rest[arm + 1], bones.At(arm + 2) - bones.At(arm + 1)), bones.At(arm + 2));
            }
            standing = new Mesh { name = "Hc90CrewStanding" };
            body.BakeMesh(standing);
            body.gameObject.SetActive(false);
            Destroy(body.gameObject);

            yellow = new Material(worn.sharedMaterial) { name = "Hc90CrewYellow" };
            if (yellow.HasProperty(ShaderIds.BaseColor))
                yellow.SetColor(ShaderIds.BaseColor, yellow.GetColor(ShaderIds.BaseColor) * new Color(1.6f, 1.15f, 0.35f, 1f));
            else
                yellow.color *= new Color(1.6f, 1.15f, 0.35f);

            var feet = new Vector3(0f, -standing.bounds.min.y, 0f);
            if (standLeft != null)
            {
                Join(standing, worn.sharedMaterials, standLeft, feet, Quaternion.identity);
            }
            else if (mapTableRef != null)
            {
                Vector3 pos = mapTableRef.position - aircraft.transform.right * 1.22f + aircraft.transform.forward * 0.35f + aircraft.transform.up * feet.y;
                JoinWorld(standing, worn.sharedMaterials, host, pos, Quaternion.LookRotation(aircraft.transform.right, aircraft.transform.up));
            }

            if (standRight != null)
            {
                Join(standing, new[] { yellow }, standRight, feet, Quaternion.identity);
            }
            else if (mapTableRef != null)
            {
                Vector3 pos = mapTableRef.position + aircraft.transform.right * 1.22f - aircraft.transform.forward * 0.35f + aircraft.transform.up * feet.y;
                JoinWorld(standing, new[] { yellow }, host, pos, Quaternion.LookRotation(-aircraft.transform.right, aircraft.transform.up));
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[HC90] Standing bridge crew skipped: " + ex.Message);
        }
    }

    private void Join(Mesh shape, Material[] worn, Transform at, Vector3 place, Quaternion turn)
    {
        var member = new GameObject("Hc90Crew_" + crew.Count, typeof(MeshFilter), typeof(MeshRenderer)) { layer = cockpitLayer };
        member.transform.SetParent(at, false);
        member.transform.SetLocalPositionAndRotation(place, turn);
        member.GetComponent<MeshFilter>().sharedMesh = shape;
        var skin = member.GetComponent<MeshRenderer>();
        skin.sharedMaterials = worn;
        skin.shadowCastingMode = ShadowCastingMode.Off;
        skin.receiveShadows = false;
        member.SetActive(false);
        crew.Add(member);
    }

    private void JoinWorld(Mesh shape, Material[] worn, Transform parent, Vector3 worldPos, Quaternion worldRot)
    {
        var member = new GameObject("Hc90Crew_" + crew.Count, typeof(MeshFilter), typeof(MeshRenderer)) { layer = cockpitLayer };
        member.transform.SetParent(parent, false);
        member.transform.SetPositionAndRotation(worldPos, worldRot);
        member.GetComponent<MeshFilter>().sharedMesh = shape;
        var skin = member.GetComponent<MeshRenderer>();
        skin.sharedMaterials = worn;
        skin.shadowCastingMode = ShadowCastingMode.Off;
        skin.receiveShadows = false;
        member.SetActive(false);
        crew.Add(member);
    }
}

/// <summary>Live 1 Hz AvVector theatre tactical chart mounted 3 mm above Screen_TacMap's CockpitGlass anchor.</summary>
[DefaultExecutionOrder(1002)]
internal sealed class Hc90MapTable : MonoBehaviour
{
    private const float SeenRange = 60f;
    private const float MaxPx = 1024f;
    private const float OffsetZ = -0.005f;
    private const float DayShine = 1.35f;
    private const float NightShine = 0.38f;

    private static readonly Color32 Sea = new Color32(30, 138, 176, 255);
    private static readonly Color32 Land = new Color32(74, 180, 208, 255);
    private static readonly Color32 Pale = new Color32(240, 250, 252, 255);
    private static readonly Color32 Hostile = new Color32(255, 88, 66, 255);
    private static readonly Color32 Other = new Color32(255, 186, 76, 255);
    private static readonly Color32 Grid = new Color32(255, 255, 255, 90);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart islandPart;
    [SerializeField] private Transform tablePane;
    [SerializeField] private int cockpitLayer;

    private Canvas chart;
    private RawImage picture;
    private Texture2D land;
    private AvVector marks;
    private Material glass;
    private float canvasW = 592f;
    private float canvasH = 1024f;
    private float nextDraw;

    internal bool IsActive => chart != null && chart.enabled;

    internal static void Install(Aircraft aircraft, UnitPart islandPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        if (GameManager.IsHeadless || !nodes.TryGetValue("Screen_TacMap", out Transform pane) || pane == null) return;
        var comp = aircraft.gameObject.AddComponent<Hc90MapTable>();
        comp.aircraft = aircraft;
        comp.islandPart = islandPart;
        comp.tablePane = pane;
        comp.cockpitLayer = cockpitLayer;
    }

    private void Start()
    {
        if (GameManager.IsHeadless || tablePane == null || Graphic.defaultGraphicMaterial == null) return;
        ResolvePaneFrame(tablePane, out float panelW, out float panelH, out Vector3 localPos);
        if (panelW >= panelH)
        {
            canvasW = MaxPx;
            canvasH = Mathf.Max(64f, Mathf.Round(MaxPx * panelH / panelW));
        }
        else
        {
            canvasH = MaxPx;
            canvasW = Mathf.Max(64f, Mathf.Round(MaxPx * panelW / panelH));
        }

        var go = new GameObject("Hc90MapTable", typeof(RectTransform), typeof(Canvas)) { layer = cockpitLayer };
        var sheet = (RectTransform)go.transform;
        sheet.SetParent(tablePane, false);
        sheet.SetLocalPositionAndRotation(localPos, Quaternion.identity);
        sheet.sizeDelta = new Vector2(canvasW, canvasH);
        sheet.localScale = new Vector3(panelW / canvasW, panelH / canvasH, 1f);

        chart = go.GetComponent<Canvas>();
        chart.renderMode = RenderMode.WorldSpace;
        chart.pixelPerfect = false;
        chart.sortingOrder = 10;
        chart.enabled = false;

        AvLay.Fill(AvLay.Solid(sheet, "Plate", Sea).rectTransform);
        picture = new GameObject("Map", typeof(RectTransform), typeof(CanvasRenderer)).AddComponent<RawImage>();
        picture.transform.SetParent(sheet, false);
        picture.raycastTarget = false;
        AvLay.Fill(picture.rectTransform);
        marks = AvVector.Create(sheet, "Marks", 1800);

        glass = new Material(Graphic.defaultGraphicMaterial) { name = "Hc90MapGlass" };
        foreach (Graphic part in sheet.GetComponentsInChildren<Graphic>(true))
        {
            part.gameObject.layer = cockpitLayer;
            part.material = glass;
        }
    }

    // Read front (-Z) quad only so closed-slab front+back normals never cancel to zero.
    private static void ResolvePaneFrame(Transform pane, out float width, out float height, out Vector3 localPos)
    {
        width = 1.62f;
        height = 2.80f;
        localPos = new Vector3(0f, 0f, OffsetZ);
        if (!pane.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) return;
        Mesh mesh = mf.sharedMesh;
        if (mesh.isReadable)
        {
            Vector3[] verts = mesh.vertices;
            Vector3[] norms = mesh.normals;
            if (verts != null && norms != null && verts.Length == norms.Length)
            {
                float minX = float.MaxValue, maxX = float.MinValue;
                float minY = float.MaxValue, maxY = float.MinValue;
                float minZ = float.MaxValue;
                int hits = 0;
                for (int i = 0; i < verts.Length; i++)
                {
                    if (norms[i].z >= -0.6f) continue;
                    Vector3 v = verts[i];
                    if (v.x < minX) minX = v.x;
                    if (v.x > maxX) maxX = v.x;
                    if (v.y < minY) minY = v.y;
                    if (v.y > maxY) maxY = v.y;
                    if (v.z < minZ) minZ = v.z;
                    hits++;
                }
                if (hits >= 3 && maxX - minX > 0.1f && maxY - minY > 0.1f)
                {
                    width = maxX - minX;
                    height = maxY - minY;
                    localPos = new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, minZ + OffsetZ);
                    return;
                }
            }
        }
        Vector3 sz = mesh.bounds.size;
        if (sz.x > 0.1f && sz.y > 0.1f)
        {
            width = sz.x;
            height = sz.y;
        }
    }

    private void OnDestroy()
    {
        if (glass != null) Destroy(glass);
        if (land != null) Destroy(land);
    }

    private void LateUpdate()
    {
        if (chart == null || aircraft == null || tablePane == null) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool whole = islandPart != null && !islandPart.IsDetached() && !aircraft.disabled;
        bool near = whole && cam != null && cam.mainCamera != null &&
                    (cam.mainCamera.transform.position - tablePane.position).sqrMagnitude < SeenRange * SeenRange;
        if (chart.enabled != near) chart.enabled = near;
        if (!near) return;

        float day = AircraftCockpitUiKit.Daylight();
        float shine = Mathf.LinearToGammaSpace(Mathf.Lerp(NightShine, DayShine, day));
        glass.color = new Color(shine, shine, shine, 1f);
        if (Time.unscaledTime < nextDraw) return;
        nextDraw = Time.unscaledTime + 1f;
        Draw();
    }

    private void Draw()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        DynamicMap game = SceneSingleton<DynamicMap>.i;
        AvQuadBuffer q = marks.Buffer;
        q.Clear();
        Rgba grid = ((Color)Grid).ToRgba();
        float step = Mathf.Min(canvasW, canvasH) / 6f;
        for (float x = step; x < canvasW; x += step) AvStrokes.Fill(q, x - 1f, 0f, 2f, canvasH, grid);
        for (float y = step; y < canvasH; y += step) AvStrokes.Fill(q, 0f, y - 1f, canvasW, 2f, grid);

        picture.enabled = map != null && map.MapImage != null;
        if (picture.enabled)
        {
            Vector2 size = map.MapSize;
            float aspectRatio = canvasH / canvasW * size.x / size.y;
            Vector3 at = aircraft.GlobalPosition().AsVector3();
            float uvX = 0f, uvY = 0f, uvW = 1f, uvH = 1f;
            if (aspectRatio <= 1f)
            {
                uvH = Mathf.Min(1f, aspectRatio);
                HangarMap.Window(0.5f + at.z / size.y, uvH, out uvY, out _);
            }
            else
            {
                uvW = Mathf.Min(1f, 1f / aspectRatio);
                HangarMap.Window(0.5f + at.x / size.x, uvW, out uvX, out _);
            }

            if (land == null) land = Survey(size);
            picture.texture = land != null ? land : map.MapImage.texture;
            picture.uvRect = new Rect(uvX, uvY, uvW, uvH);

            FactionHQ side = aircraft.NetworkHQ;
            foreach (Airbase field in FactionRegistry.airbaseLookup.Values)
            {
                if (field == null || field.disabled || field.AttachedAirbase || field.center == null ||
                    !OnTable(field.center.position.ToGlobalPosition().AsVector3(), out float x, out float y)) continue;
                AvStrokes.Ring(q, x, y, 16f, 24, 3f, Ink(field.CurrentHQ));
                AvStrokes.Ring(q, x, y, 2.5f, 10, 5f, Ink(field.CurrentHQ));
            }
            if (game != null && side != null)
            {
                foreach (MapIcon icon in game.mapIcons)
                {
                    if (icon is not UnitMapIcon known || known.unit == null || known.unit.disabled || known.unit == aircraft || known.unit is Missile ||
                        !side.TryGetKnownPosition(known.unit, out GlobalPosition where)) continue;
                    if (!OnTable(where.AsVector3(), out float x, out float y)) continue;
                    Rgba ink = Ink(known.unit.NetworkHQ);
                    if (known.unit is Aircraft) AvStrokes.Chevron(q, x, y, 26f, 90f - known.unit.transform.eulerAngles.y, 5f, ink);
                    else if (known.unit is Ship) AvStrokes.Diamond(q, x, y, 12f, 4f, ink);
                    else AvStrokes.Fill(q, x - 4f, y - 4f, 8f, 8f, ink);
                }
            }
            if (OnTable(at, out float ownX, out float ownY))
            {
                AvStrokes.Chevron(q, ownX, ownY, 44f, 90f - transform.eulerAngles.y, 7f, Color.white.ToRgba());
                AvStrokes.Ring(q, ownX, ownY, 48f, 36, 3f, Color.white.ToRgba());
            }

            Rgba Ink(FactionHQ of) => ((Color)(of == null ? Other : of == side ? Pale : Hostile)).ToRgba();

            bool OnTable(Vector3 place, out float x, out float y)
            {
                x = ((0.5f + place.x / size.x) - uvX) / uvW * canvasW;
                y = ((0.5f + place.z / size.y) - uvY) / uvH * canvasH;
                return x > 4f && x < canvasW - 4f && y > 4f && y < canvasH - 4f;
            }
        }
        marks.Commit();
    }

    private static Texture2D Survey(Vector2 size)
    {
        if (!CommandOverlayState.MapProjection.TryGetIsLand(out Func<float, float, bool> isLand)) return null;
        const int side = 512;
        var dry = new bool[side * side];
        var ink = new Color32[dry.Length];
        for (int i = 0; i < dry.Length; i++)
            dry[i] = isLand(((i % side + 0.5f) / side - 0.5f) * size.x, ((i / side + 0.5f) / side - 0.5f) * size.y);
        for (int i = 0; i < ink.Length; i++)
        {
            int x = i % side, y = i / side;
            bool shore = x > 0 && y > 0 && x < side - 1 && y < side - 1 && !(dry[i - 1] && dry[i + 1] && dry[i - side] && dry[i + side]);
            ink[i] = !dry[i] ? Sea : shore ? Pale : Land;
        }
        var tex = new Texture2D(side, side, TextureFormat.RGBA32, true) { name = "Hc90MapTable", wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
        tex.SetPixels32(ink);
        tex.Apply(true, true);
        return tex;
    }
}

/// <summary>Feeds live 12 Hz flight, 8-pod bus, tilt-rotor, bay, and defense part telemetry to HC-90 CockpitGlass displays.</summary>
internal sealed class Hc90GlassFeed : MonoBehaviour, ICockpitGlassFeed
{
    [SerializeField] private Aircraft aircraft;
    private Hc90Flight flight;
    private MegaplaneBatteryMount ciws, laser, sam, cells;

    internal void Configure(Aircraft owner) => aircraft = owner;

    private void Start()
    {
        if (aircraft == null) return;
        flight = aircraft.GetComponent<Hc90Flight>();
        foreach (MegaplaneBatteryMount mount in aircraft.GetComponentsInChildren<MegaplaneBatteryMount>(true))
        {
            string part = mount.PartName;
            if (part == Hc90Domain.Ciws.Part) ciws = mount;
            else if (part == Hc90Domain.Laser.Part) laser = mount;
            else if (part == Hc90Domain.SamMount.Part) sam = mount;
            else if (part == Hc90Domain.Cells.Part) cells = mount;
        }
    }

    private static int Rounds(MegaplaneBatteryMount mount) =>
        mount != null && mount.Available ? mount.Turret.GetWeapon().GetAmmoLoaded() : 0;

    private static bool Engaging(MegaplaneBatteryMount mount) => mount != null && mount.Available && mount.Turret.GetTarget() != null;

    public void Feed(GlassData data)
    {
        if (aircraft == null || flight == null) return;
        Hc90PodsPage pods = data.Page<Hc90PodsPage>();
        if (pods != null)
        {
            for (int i = 0; i < Hc90PodsPage.Pods; i++) pods.Pod[i] = flight.PodHealth(i);
            pods.TiltDeg = flight.TiltDeg;
            pods.BusMw = flight.BusMw;
            pods.Rpm = flight.RotorRpmRatio;
            pods.HoverLocked = flight.HoverLocked;
            pods.Afloat = flight.Afloat;
        }
        Hc90BayPage bay = data.Page<Hc90BayPage>();
        if (bay != null)
        {
            bay.BayOpen = flight.BayOpen;
            bay.Trapeze = flight.TrapezeExtended;
            bay.Ramps = flight.RampsOpen;
            bay.Afloat = flight.Afloat;
            bay.OnLegs = flight.OnLegs;
            bay.Inbound = data.ThreatCount;
        }
        Hc90NavPage nav = data.Page<Hc90NavPage>();
        if (nav != null)
        {
            Vector3 v = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
            float flatSq = v.x * v.x + v.z * v.z;
            nav.Track = flatSq > 4f ? Mathf.Repeat(Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, 360f) : float.NaN;
            nav.GroundSpeed = Mathf.Sqrt(flatSq);
            nav.TiltDeg = flight.TiltDeg;
            nav.HoverLocked = flight.HoverLocked;
        }
        Hc90DefPage def = data.Page<Hc90DefPage>();
        if (def != null)
        {
            def.CiwsReady = Rounds(ciws) > 0;
            def.HelReady = Rounds(laser) > 0;
            def.RamReady = Rounds(sam) > 0;
            def.VlsCells = Rounds(cells);
            bool any = def.CiwsReady || def.HelReady || def.RamReady || def.VlsCells > 0;
            def.Fire = !any ? "OFFLINE" : Engaging(ciws) || Engaging(laser) || Engaging(sam) || Engaging(cells) ? "ENGAGING" : "AUTO DEF";
        }
        data.Row("BUS POWER", flight.BusMw, "MW", 0, flight.BusFraction < 0.5f ? GlassLevel.Warning : flight.BusFraction < 0.9f ? GlassLevel.Caution : GlassLevel.None, flight.BusFraction);
        data.Row("NACELLES", flight.TiltDeg, "\u00B0", 0);
        data.Row("UCAV BAY", flight.BayOpen >= 0.99f ? "OPEN" : flight.BayOpen > 0.01f ? "MOVING" : "SHUT", flight.BayOpen > 0.01f ? GlassLevel.Caution : GlassLevel.None);
        data.Row("HULL", flight.Kneeling ? "KNEELING" : flight.OnLegs ? "ON LEGS" : flight.Afloat ? "AFLOAT" : flight.LegsDown ? "LEGS DOWN" : "AIRBORNE",
            flight.OnLegs || flight.Afloat ? GlassLevel.Normal : flight.LegsDown ? GlassLevel.Caution : GlassLevel.None);
    }
}
