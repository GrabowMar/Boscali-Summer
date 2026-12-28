using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Keeps the game's HUD and small map switched on while you look at your own aircraft or missile from outside, and tells
/// whether you are viewing your own aircraft that way.
/// </summary>
internal sealed class ExternalHudEnabler
{

    private GameObject forcedHud, forcedMap;
    private CameraStateManager cameraOwner;
    private CameraBaseState cameraState;
    private Unit followingUnit;

    public static bool IsOwnAircraftExternalView(out Aircraft aircraft)
    {
        aircraft = null;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        Aircraft candidate = hud != null ? hud.aircraft : null;
        if (cam == null || candidate == null || candidate.disabled || candidate.HasEjected() ||
            candidate.Player == null || !candidate.Player.IsLocalPlayer ||
            cam.followingUnit != candidate || candidate.cockpit == null || candidate.cockpit.IsDetached() ||
            (cam.currentState != cam.orbitState && cam.currentState != cam.chaseState && !(cam.currentState is CameraViews)))
            return false;
        aircraft = candidate;
        return true;
    }

    public static bool CanShowExternalHud(bool viewingOwnExternally) =>
        viewingOwnExternally && CockpitOverlayGate.NotSuppressed() && !UnitControlState.ShouldSuppressWingviewAndRadial;

    public void Tick(bool viewingOwnExternally)
    {
        if (!CanShowExternalHud(viewingOwnExternally))
        {
            Release();
            return;
        }

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cameraOwner != cam || cameraState != cam.currentState || followingUnit != cam.followingUnit)
        {
            Release();
            cameraOwner = cam;
            cameraState = cam.currentState;
            followingUnit = cam.followingUnit;
        }

        FlightHud flightHud = SceneSingleton<FlightHud>.i;
        Canvas canvas = flightHud != null ? flightHud.canvas : null;
        if (canvas != null)
        {
            GameObject hudObject = canvas.gameObject;
            if (!hudObject.activeSelf)
            {
                forcedHud = hudObject;
                FlightHud.EnableCanvas(true);
            }
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null)
        {
            GameObject mapObject = map.gameObject;
            if (!mapObject.activeSelf)
            {
                forcedMap = mapObject;
                DynamicMap.EnableCanvas(true);
            }
        }
    }

    public void Release()
    {
        bool sameNativeView = cameraOwner == null ||
            (cameraOwner == SceneSingleton<CameraStateManager>.i &&
             cameraOwner.currentState == cameraState && cameraOwner.followingUnit == followingUnit);
        if (sameNativeView)
        {
            if (forcedHud != null) forcedHud.SetActive(false);
            if (forcedMap != null && !DynamicMap.mapMaximized) forcedMap.SetActive(false);
        }
        forcedHud = forcedMap = null;
        cameraOwner = null;
        cameraState = null;
        followingUnit = null;
    }
}

/// <summary>Hides the game's top-right weapon, countermeasure and capacitor boxes while the mod's stores strip shows the same information.</summary>
internal sealed class NativeCorner
{

    private CanvasGroup plate, weapon, countermeasures, capacitor;
    private Transform panel, board;
    private int boxes;

    public void Find(CombatHUD hud, Transform topRightPanel, Transform board)
    {
        Dispose();
        panel = topRightPanel;
        WeaponStatus status = hud != null ? hud.weaponStatus : null;
        weapon = Own(status != null ? status.weaponPanel : null, true);
        countermeasures = Own(hud != null ? hud.countermeasureBackground : null, true);
        ChargeIndicator charge = topRightPanel != null ? topRightPanel.GetComponentInChildren<ChargeIndicator>(true) : null;
        capacitor = Own(charge != null ? charge.gameObject : null, true);
        boxes = (weapon != null ? 1 : 0) + (countermeasures != null ? 1 : 0) + (capacitor != null ? 1 : 0);
        plate = Own(topRightPanel != null ? topRightPanel.gameObject : null, false);
        this.board = board;
    }

    private static CanvasGroup Own(GameObject target, bool ignoreParent)
    {
        if (target == null) return null;
        CanvasGroup group = target.AddComponent<CanvasGroup>();
        if (group == null) return null;
        group.alpha = 1f;
        group.ignoreParentGroups = ignoreParent;
        return group;
    }

    public void Apply(bool hideWeapon, bool hideCountermeasures, bool hideCapacitor)
    {
        Set(weapon, hideWeapon);
        Set(countermeasures, hideCountermeasures);
        Set(capacitor, hideCapacitor);

        // Drop the game's plate only while it backs nothing but its three boxes and the board.
        bool alone = panel != null && board != null && panel.childCount == boxes + 1;
        Set(plate, alone && (hideWeapon || hideCountermeasures || hideCapacitor));
    }

    private static void Set(CanvasGroup group, bool hide)
    {
        if (group == null) return;
        float alpha = hide ? 0f : 1f;
        if (group.alpha != alpha) group.alpha = alpha;
    }

    public bool Uncovered(bool weaponDrawn, bool capacitorDrawn) => (!weaponDrawn && Up(weapon)) || (!capacitorDrawn && Up(capacitor));

    private static bool Up(CanvasGroup group) => group != null && group.gameObject.activeInHierarchy;

    public void Release() => Apply(false, false, false);

    public void Dispose()
    {
        Release();
        Drop(ref weapon);
        Drop(ref countermeasures);
        Drop(ref capacitor);
        Drop(ref plate);
        panel = null;
        board = null;
        boxes = 0;
    }

    private static void Drop(ref CanvasGroup group)
    {
        if (group != null) UnityEngine.Object.Destroy(group);
        group = null;
    }
}

/// <summary>Finds the game's action, reserve, funds and score message boxes and hides each one while the HUD board's cue log shows it instead.</summary>
internal sealed class NativeCues
{

    private sealed class Box
    {
        public TMP_Text Text;
        public GameObject Root;
        public CanvasGroup[] Groups = System.Array.Empty<CanvasGroup>();
        public bool[] Owned = System.Array.Empty<bool>();
        public float[] Alpha = System.Array.Empty<float>();
    }

    private readonly Box[] boxes = new Box[4];

    public bool Complete
    {
        get
        {
            for (int i = 0; i < boxes.Length; i++) if (!Held((CueSource)i)) return false;
            return true;
        }
    }

    public bool Held(CueSource source)
    {
        Box box = boxes[(int)source];
        if (box == null || box.Groups.Length == 0 || (box.Text == null && box.Root == null)) return false;
        for (int i = 0; i < box.Groups.Length; i++) if (box.Groups[i] == null) return false;
        return true;
    }

    public bool Showing(CueSource source)
    {
        Box box = boxes[(int)source];
        if (box == null) return false;
        if (box.Text != null) return box.Text.isActiveAndEnabled && box.Text.text.Length > 0;
        return box.Root != null && box.Root.activeInHierarchy;
    }

    public void Find()
    {
        if (!Held(CueSource.Action))
        {
            AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
            TextMeshProUGUI text = report != null ? report.actionsText : null;
            Image background = report != null ? report.background : null;
            if (text != null) Adopt(CueSource.Action, text, null, background != null ? background.gameObject : null, text.gameObject);
        }
        if (!Held(CueSource.Reserve))
        {
            ReserveReport reserve = SceneSingleton<ReserveReport>.i;
            if (reserve != null) Adopt(CueSource.Reserve, null, reserve.gameObject, reserve.gameObject);
        }
        if (!Held(CueSource.Allocation))
        {
            AllocationDisplay allocation = SceneSingleton<AllocationDisplay>.i;
            if (allocation != null) Adopt(CueSource.Allocation, null, allocation.gameObject, allocation.gameObject);
        }
        if (!Held(CueSource.Score))
        {
            KillDisplay kills = SceneSingleton<KillDisplay>.i;
            TextMeshProUGUI score = kills != null ? kills.killText : null;
            if (score != null) Adopt(CueSource.Score, score, null, score.gameObject);
        }
    }

    public void Adopt(CueSource source, TMP_Text text, GameObject root, params GameObject[] hide)
    {
        Release(source);
        var box = new Box { Text = text, Root = root };
        int n = 0;
        for (int i = 0; i < hide.Length; i++) if (hide[i] != null && System.Array.IndexOf(hide, hide[i]) == i) n++;
        box.Groups = new CanvasGroup[n];
        box.Owned = new bool[n];
        box.Alpha = new float[n];
        int at = 0;
        for (int i = 0; i < hide.Length; i++)
        {
            if (hide[i] == null || System.Array.IndexOf(hide, hide[i]) != i) continue;
            CanvasGroup group = hide[i].GetComponent<CanvasGroup>();
            bool owned = group == null;
            if (owned) group = hide[i].AddComponent<CanvasGroup>();
            box.Groups[at] = group;
            box.Owned[at] = owned;
            box.Alpha[at] = owned || group == null ? 1f : group.alpha;
            at++;
        }
        boxes[(int)source] = box;
    }

    public void Hide(CueSource source, bool hide)
    {
        Box box = boxes[(int)source];
        if (box == null) return;
        for (int i = 0; i < box.Groups.Length; i++)
        {
            CanvasGroup group = box.Groups[i];
            if (group == null) continue;
            float alpha = hide ? 0f : box.Alpha[i];
            if (group.alpha != alpha) group.alpha = alpha;
        }
    }

    private void Release(CueSource source)
    {
        Box box = boxes[(int)source];
        boxes[(int)source] = null;
        if (box == null) return;
        for (int i = 0; i < box.Groups.Length; i++)
        {
            if (box.Groups[i] == null) continue;
            box.Groups[i].alpha = box.Alpha[i];
            if (box.Owned[i]) UnityEngine.Object.Destroy(box.Groups[i]);
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < boxes.Length; i++) Release((CueSource)i);
    }
}

/// <summary>
/// Measures the game's curved fuel and throttle gauges so the mod can draw its own arcs in the same place, and hides the
/// originals meanwhile.
/// </summary>
internal sealed class NativeFlightArcs
{

    internal struct Arc
    {
        public float X, Y, Radius, AxisDeg;
    }

    // Keep the game refreshing its own labels. Taking over a whole gauge also covers new
    // TMP submeshes and bars rebuilt after a theme change.
    private sealed class Gauge<T> where T : Component
    {
        private readonly List<T> candidates = new List<T>(2);
        private FlightHud owner;
        private T app;
        private CanvasGroup group;
        private bool added;
        private float originalAlpha, retryAt;
        public bool Hidden { get; private set; }

        public T Find(FlightHud hud)
        {
            if (owner == hud && app != null && app.gameObject.activeInHierarchy) return app;
            if (owner != hud || app != null) Dispose();
            if (hud == null || Time.unscaledTime < retryAt) return null;
            owner = hud;
            retryAt = Time.unscaledTime + 0.25f;
            hud.GetComponentsInChildren(false, candidates);
            if (candidates.Count > 0) app = candidates[0];
            candidates.Clear();
            return app;
        }

        public void Hide(bool hide)
        {
            if (!hide || app == null)
            {
                if (Hidden && group != null && group.alpha == 0f) group.alpha = originalAlpha;
                Hidden = false;
                return;
            }
            if (group == null)
            {
                group = app.GetComponent<CanvasGroup>();
                added = group == null;
                if (added) group = app.gameObject.AddComponent<CanvasGroup>();
                Hidden = false;
            }
            if (!Hidden || group.alpha != 0f)
            {
                originalAlpha = group.alpha;
                group.alpha = 0f;
            }
            Hidden = true;
        }

        public void Dispose()
        {
            Hide(false);
            if (added && group != null) UnityEngine.Object.Destroy(group);
            group = null;
            app = null;
            owner = null;
            retryAt = 0f;
            added = false;
        }
    }

    private readonly Gauge<FuelGauge> fuelGauge = new Gauge<FuelGauge>();
    private readonly Gauge<ThrottleGauge> throttleGauge = new Gauge<ThrottleGauge>();
    public bool FuelHidden => fuelGauge.Hidden;
    public bool ThrottleHidden => throttleGauge.Hidden;

    public bool MeasureFuel(RectTransform canvasRoot, out Arc arc)
    {
        arc = default;
        FuelGauge fuel = fuelGauge.Find(SceneSingleton<FlightHud>.i);
        return fuel != null && fuel.fuelReadingPivot != null && Up(fuel.fuelArc) &&
            Circle(canvasRoot, fuel.fuelReadingPivot, fuel.fuelArc, FlightArcs.FuelNativeHalfDeg, out arc);
    }

    public bool MeasureThrottle(RectTransform canvasRoot, out Arc arc, out float detent, out string throttleText)
    {
        arc = default;
        detent = float.NaN;
        throttleText = null;
        ThrottleGauge throttle = throttleGauge.Find(SceneSingleton<FlightHud>.i);
        if (throttle == null || throttle.throttleReadingPivot == null || !Up(throttle.throttleArc) ||
            !Circle(canvasRoot, throttle.throttleReadingPivot, throttle.throttleArc, FlightArcs.ThrottleNativeHalfDeg, out arc)) return false;
        Transform boundary = throttle.throttleBoundaryPivot;
        if (boundary != null && throttle.afterburner) detent = FlightArcs.DetentFraction(boundary.localEulerAngles.z);
        TextMeshProUGUI reading = throttle.throttleReading;
        throttleText = reading != null ? reading.text : null;
        return true;
    }

    private static bool Up(Image image) =>
        image != null && image.isActiveAndEnabled && image.canvas != null && image.canvas.isActiveAndEnabled;

    private static bool Circle(RectTransform canvasRoot, Transform pivot, Image arc, float nativeHalfDeg, out Arc circle)
    {
        circle = default;
        RectTransform rect = arc.rectTransform;
        Vector3 centre = canvasRoot.InverseTransformPoint(pivot.position);
        Vector3 middle = canvasRoot.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
        float dx = middle.x - centre.x, dy = middle.y - centre.y, distance = Mathf.Sqrt(dx * dx + dy * dy);
        if (!(distance > 60f && distance < 1500f)) return false;
        circle = new Arc { X = centre.x, Y = centre.y, Radius = FlightArcs.RadiusFromRect(distance, nativeHalfDeg), AxisDeg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg };
        return true;
    }

    public void TakeOver(bool fuel, bool throttle)
    {
        fuelGauge.Hide(fuel);
        throttleGauge.Hide(throttle);
    }

    public void Dispose()
    {
        fuelGauge.Dispose();
        throttleGauge.Dispose();
    }
}

/// <summary>
/// Hides the game's speed, altitude, heading, G, Mach, fuel and throttle readouts while you watch your aircraft (where the
/// mod draws its own) or your missile from outside.
/// </summary>
internal sealed class NativeFlightNumberHider
{
    private const int Capacity = 96;

    private struct Hidden
    {
        public CanvasGroup Group;
        public float OriginalAlpha;
        public bool Added;
    }

    private readonly List<Hidden> hidden = new List<Hidden>(Capacity);
    private readonly List<HUDApp> flightApps = new List<HUDApp>(24);

    private bool active;
    private bool capacityWarned;
    private DiscoveryGate gate;

    public void Tick(bool wantActive, Aircraft aircraft)
    {
        if (!wantActive || aircraft == null)
        {
            if (active) Restore();
            active = false;
            return;
        }

        HUDAppManager appManager = SceneSingleton<HUDAppManager>.i;
        if (gate.Needs(aircraft.GetInstanceID(), appManager != null ? appManager.GetInstanceID() : 0)) Discover();

        active = true;
        for (int i = 0; i < hidden.Count; i++)
        {
            CanvasGroup group = hidden[i].Group;
            if (group != null && group.alpha != 0f) group.alpha = 0f;
        }
    }

    private void Discover()
    {
        hidden.RemoveAll(h => h.Group == null);
        FlightHud hud = SceneSingleton<FlightHud>.i;
        if (hud != null)
        {
            Hide(hud.compass);
            Hide(hud.pitchCompassCenter);

            hud.GetComponentsInChildren(true, flightApps);
            foreach (HUDApp app in flightApps)
            {
                if (app is SpeedGauge speed)
                {
                    Hide(speed.airspeedDisplay);
                    Hide(speed.border);
                }
                else if (app is AoADisplay aoa)
                {
                    Hide(aoa.AoAText);
                }
                else if (app is Altitude || app is Climbrate || app is Bearing ||
                    app is MachIndicator || app is GIndicators || app is FuelGauge || app is ThrottleGauge)
                {
                    Hide(app.gameObject);
                }
            }
            flightApps.Clear();
        }

        HeadMountedDisplay hmd = SceneSingleton<HeadMountedDisplay>.i;
        if (hmd != null)
        {
            Hide(hmd.speed);
            Hide(hmd.altitude);
            Hide(hmd.bearing);
            Hide(hmd.horizon);
        }
    }

    private void Hide(Component part)
    {
        if (part != null) Hide(part.gameObject);
    }

    private void Hide(GameObject target)
    {
        if (target == null) return;
        if (hidden.Count >= Capacity)
        {
            if (!capacityWarned) Plugin.Logger?.LogWarning("[Hud] NativeFlightNumberHider is full (" + Capacity + "); some native numbers will stay visible in third person.");
            capacityWarned = true;
            return;
        }
        for (int i = 0; i < hidden.Count; i++)
            if (hidden[i].Group != null && hidden[i].Group.gameObject == target) return;

        CanvasGroup group = target.GetComponent<CanvasGroup>();
        bool added = group == null;
        if (added) group = target.AddComponent<CanvasGroup>();
        hidden.Add(new Hidden { Group = group, OriginalAlpha = group.alpha, Added = added });
        group.alpha = 0f;
    }

    public void Restore()
    {
        for (int i = 0; i < hidden.Count; i++)
            if (hidden[i].Group != null) hidden[i].Group.alpha = hidden[i].OriginalAlpha;
    }

    public void Dispose()
    {
        Restore();
        for (int i = 0; i < hidden.Count; i++)
            if (hidden[i].Added && hidden[i].Group != null) UnityEngine.Object.Destroy(hidden[i].Group);
        hidden.Clear();
        flightApps.Clear();
        gate.Reset();
        capacityWarned = false;
        active = false;
    }
}

// Game 0.35 draws its own helmet actions text and AR overlays (objectives, airbases, inbound missiles) on the glass.
// While the board's cue log and the AR layer's beacons and missile cues are on, only the mod's draw, so nothing shows twice.
internal static class PhysicalHudEdges
{
    private static PhysicalHUDRoot root;
    private static GameObject objectives, threats;

    // Read by the airbase overlay's postfix: its LateUpdate also sends the taxi and landing clearances, so only its drawing goes.
    public static bool HideAirbase { get; private set; }

    public static void Tick(bool cues, bool beacons, bool missiles, bool booting = false)
    {
        HideAirbase = beacons;
        PhysicalHUDRoot now = SceneSingleton<PhysicalHUDRoot>.i;
        if (now == null) return;
        if (!ReferenceEquals(now, root)) Find(now);
        if (now.aircraftActions != null) Show(now.aircraftActions.gameObject, !cues);
        // The game's start-up keeps its overlays off until its unfold ends: hiding is fine then, switching them back on is not.
        if (objectives != null && !(booting && !beacons)) Show(objectives, !beacons);
        if (threats != null && !(booting && !missiles)) Show(threats, !missiles);
    }

    public static void Restore() => Tick(false, false, false);

    private static void Find(PhysicalHUDRoot hud)
    {
        root = hud;
        objectives = threats = null;
        if (hud.overlays == null) return;
        foreach (GameObject overlay in hud.overlays)
        {
            if (overlay == null) continue;
            if (overlay.GetComponentInChildren<PhysicalObjectiveOverlay>(true) != null) objectives = overlay;
            else if (overlay.GetComponentInChildren<PhysicalThreatDisplayOverlay>(true) != null) threats = overlay;
        }
    }

    private static void Show(GameObject go, bool on)
    {
        if (go.activeSelf != on) go.SetActive(on);
    }
}

internal static class NativeRefs
{
    private static Transform cachedIconLayer;
    private static Canvas cachedCanvas;

    public static void Reset()
    {
        cachedIconLayer = null;
        cachedCanvas = null;
    }

    public static bool HudCanvas(out CombatHUD hud, out Canvas canvas)
    {
        canvas = null;
        hud = SceneSingleton<CombatHUD>.i;
        if (hud == null || hud.iconLayer == null || !hud.iconLayer.gameObject.activeInHierarchy) return false;
        Transform layer = hud.iconLayer;
        if (cachedCanvas == null || cachedIconLayer != layer || !layer.IsChildOf(cachedCanvas.transform))
        {
            cachedIconLayer = layer;
            cachedCanvas = layer.GetComponentInParent<Canvas>();
        }
        canvas = cachedCanvas;
        return canvas != null;
    }
}

/// <summary>
/// Finds the game's kill feed and chat box and the small map, and hides their backgrounds or text while the mod's event log
/// and map frame are drawn there.
/// </summary>
internal sealed class NativeScreenCorners
{

    private Image darkener, boxPlate;
    private RectTransform feedBox, mapPlate;
    private Transform mapImage;
    private CanvasGroup plate;
    private GameObject chat;
    private TMP_Text[] texts = System.Array.Empty<TMP_Text>();
    private CanvasGroup[] textGroups = System.Array.Empty<CanvasGroup>();
    private bool[] groupOwned = System.Array.Empty<bool>();
    private float[] groupAlpha = System.Array.Empty<float>();

    public bool Complete => HasFeed && mapPlate != null;

    public bool HasFeed => darkener != null && feedBox != null && (plate != null || boxPlate != null);

    public bool FeedUp => HasFeed && darkener.gameObject.activeInHierarchy;

    public bool Typing => chat != null && chat.activeSelf;

    public bool FeedHasText
    {
        get
        {
            for (int i = 0; i < texts.Length; i++)
                if (texts[i] != null && texts[i].textInfo != null && texts[i].textInfo.characterCount > 0) return true;
            return false;
        }
    }

    public bool MapUp => mapPlate != null && mapPlate.gameObject.activeInHierarchy;

    /// <summary>The game's message bar and its map, in pixels at 1080p from the top left corner of the view; empty while they are not up.</summary>
    public ZoneRect Feed => FeedUp ? Box(feedBox, darkener.canvas) : default;
    public ZoneRect Map => MapUp ? Box(mapPlate, mapPlate.GetComponentInParent<Canvas>()) : default;

    private readonly Vector3[] worldCorners = new Vector3[4];

    private ZoneRect Box(RectTransform rect, Canvas canvas)
    {
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
        rect.GetWorldCorners(worldCorners);
        Vector2 low = new Vector2(float.PositiveInfinity, float.PositiveInfinity), high = -low;
        for (int i = 0; i < 4; i++)
        {
            Vector2 at = RectTransformUtility.WorldToScreenPoint(cam, worldCorners[i]);
            low = Vector2.Min(low, at);
            high = Vector2.Max(high, at);
        }
        float k = HudZones.RefHeight / Mathf.Max(1, Screen.height);
        return new ZoneRect(low.x * k, (Screen.height - high.y) * k, (high.x - low.x) * k, (high.y - low.y) * k);
    }

    public float MapTurnDeg => mapImage != null ? mapImage.eulerAngles.z : float.NaN;

    public void Find()
    {
        MessageUI ui = SceneSingleton<MessageUI>.i;
        GameObject background = ui != null ? ui.messageBackground : null;
        Image dark = null;
        if (background != null)
            foreach (Image image in background.GetComponentsInChildren<Image>(true))
                if (image.name == "Darkener") { dark = image; break; }
        if (dark == null && background != null) dark = background.GetComponent<Image>();
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        ChatBox input = ui != null ? ui.chat : null;
        Adopt(dark, map != null && map.mapBackground != null ? map.mapBackground.rectTransform : null, map != null && map.mapImage != null ? map.mapImage.transform : null,
            new TMP_Text[] { ui != null ? ui.messageText : null, ui != null ? ui.killFeedText : null }, input != null ? input.gameObject : null);
    }

    public void Adopt(Image darkener, RectTransform mapPlate, Transform mapImage = null, TMP_Text[] feedTexts = null, GameObject chat = null)
    {
        if (!(darkener != null && darkener == this.darkener && (plate != null || boxPlate == darkener)))
        {
            Dispose();
            this.darkener = darkener;
            if (darkener != null && darkener.name != "Darkener")
            {
                feedBox = darkener.rectTransform;
                boxPlate = darkener;
            }
            else
                feedBox = darkener != null ? darkener.rectTransform.parent as RectTransform : null;
            if (feedBox != null && boxPlate == null)
            {
                plate = darkener.gameObject.AddComponent<CanvasGroup>();
                if (plate == null) feedBox = null;
                else
                {
                    plate.alpha = 1f;
                    boxPlate = feedBox.GetComponent<Image>();
                }
            }
        }
        this.mapPlate = mapPlate;
        this.mapImage = mapImage;
        this.chat = chat;
        if (feedBox != null && !SameTexts(feedTexts)) HoldTexts(feedTexts);
    }

    private bool SameTexts(TMP_Text[] list)
    {
        int n = 0;
        if (list != null) foreach (TMP_Text t in list) if (t != null) n++;
        if (n != texts.Length) return false;
        int at = 0;
        if (list != null)
            foreach (TMP_Text t in list)
                if (t != null && texts[at++] != t) return false;
        return true;
    }

    private void HoldTexts(TMP_Text[] list)
    {
        ReleaseTexts();
        if (list == null) return;
        int n = 0;
        foreach (TMP_Text t in list) if (t != null) n++;
        texts = new TMP_Text[n];
        textGroups = new CanvasGroup[n];
        groupOwned = new bool[n];
        groupAlpha = new float[n];
        int at = 0;
        foreach (TMP_Text t in list)
        {
            if (t == null) continue;
            CanvasGroup group = t.GetComponent<CanvasGroup>();
            bool owned = group == null;
            if (owned) group = t.gameObject.AddComponent<CanvasGroup>();
            texts[at] = t;
            textGroups[at] = group;
            groupOwned[at] = owned;
            groupAlpha[at] = owned || group == null ? 1f : group.alpha;
            at++;
        }
    }

    private void ReleaseTexts()
    {
        for (int i = 0; i < textGroups.Length; i++)
        {
            if (textGroups[i] == null) continue;
            textGroups[i].alpha = groupAlpha[i];
            if (groupOwned[i]) UnityEngine.Object.Destroy(textGroups[i]);
        }
        texts = System.Array.Empty<TMP_Text>();
        textGroups = System.Array.Empty<CanvasGroup>();
        groupOwned = System.Array.Empty<bool>();
        groupAlpha = System.Array.Empty<float>();
    }

    public void HidePlate(bool hide)
    {
        if (plate == null && boxPlate == null) return;
        float alpha = hide ? 0f : 1f;
        if (plate != null && plate.alpha != alpha) plate.alpha = alpha;
        if (boxPlate != null && boxPlate.canvasRenderer.GetAlpha() != alpha) boxPlate.canvasRenderer.SetAlpha(alpha);
    }

    public void HideText(bool hide)
    {
        for (int i = 0; i < textGroups.Length; i++)
        {
            CanvasGroup group = textGroups[i];
            if (group == null) continue;
            float alpha = hide ? 0f : groupAlpha[i];
            if (group.alpha != alpha) group.alpha = alpha;
        }
    }

    private Image mapPanel;
    private float mapPanelAlpha = 1f;
    private bool mapHidden;

    public void HideMapPlate(bool hide)
    {
        if (!hide)
        {
            if (!mapHidden || mapPanel == null) return;
            mapHidden = false;
            mapPanel.canvasRenderer.SetAlpha(mapPanelAlpha);
            return;
        }
        if (mapPanel == null)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            Transform panel = map != null && map.hudMapAnchor != null ? map.hudMapAnchor.parent : null;
            mapPanel = panel != null ? panel.GetComponent<Image>() : null;
            if (mapPanel == null) return;
            float found = mapPanel.canvasRenderer.GetAlpha();
            mapPanelAlpha = found > 0.01f ? found : 1f;
        }
        if (mapPanel.canvasRenderer.GetAlpha() != 0f) mapPanel.canvasRenderer.SetAlpha(0f);
        mapHidden = true;
    }

    public void Dispose()
    {
        ReleaseTexts();
        HideMapPlate(false);
        mapPanel = null;
        if (plate != null) { plate.alpha = 1f; UnityEngine.Object.Destroy(plate); }
        if (boxPlate != null) boxPlate.canvasRenderer.SetAlpha(1f);
        plate = null;
        darkener = boxPlate = null;
        feedBox = mapPlate = null;
        mapImage = null;
        chat = null;
    }
}

/// <summary>
/// Moves the game's aircraft damage schematic into the HUD board, scales and recolours it, hides its failure flags, and
/// puts it all back afterwards.
/// </summary>
internal sealed class NativeStatusDisplay : IDisposable
{
    private struct FailureEntry
    {
        public GameObject Go;
        public CanvasGroup Group;
        public bool Owned;
        public float PrevAlpha;
        public bool PrevBlocksRaycasts;
    }

    private readonly List<FailureEntry> failures = new List<FailureEntry>(8);
    private readonly HashSet<PartStatusDisplay> detachedParts = new HashSet<PartStatusDisplay>();

    private StatusDisplay display;
    private RectTransform rect;
    private Transform origParent;
    private int origSibling;
    private Vector2 origAnchorMin, origAnchorMax, origPivot, origSizeDelta, origAnchoredPosition;
    private Vector3 origLocalScale, origLocalPosition;
    private Quaternion origLocalRotation;
    private Color origBgColor;
    private bool hasOrigBgColor;
    private bool savedTransform;
    private Transform lastAnchor;
    private int lastAnchorChildCount;
    private RectTransform cachedSlot, cachedBg;
    private float cachedFitW, cachedFitH, cachedBgW, cachedBgH;
    private Bounds cachedBounds;
    private bool hasBounds;

    public bool Sync(RectTransform slot, in ScopePalette pal, bool damaged)
    {
        if (slot == null)
        {
            Release();
            return false;
        }
        if (!Acquire()) return false;
        if (rect == null) return false;

        Image bg = display.aircraftBackground;
        if (bg == null && !HasAnyPartImage(display)) return false;

        bool reparented = false;
        if (rect.parent != slot)
        {
            rect.SetParent(slot, false);
            if (lastAnchor != null) lastAnchorChildCount = lastAnchor.childCount;
            reparented = true;
        }
        Vector2 half = new Vector2(0.5f, 0.5f);
        if (rect.anchorMin != half) rect.anchorMin = half;
        if (rect.anchorMax != half) rect.anchorMax = half;
        if (rect.pivot != half) rect.pivot = half;
        if (rect.localRotation != Quaternion.identity) rect.localRotation = Quaternion.identity;

        Rect slotRect = slot.rect;
        float fitW = Mathf.Max(16f, slotRect.width - 2f);
        float fitH = Mathf.Max(16f, slotRect.height - 2f);
        RectTransform bgRect = bg != null ? bg.rectTransform : null;
        Rect background = bgRect != null ? bgRect.rect : rect.rect;
        float curBgW = background.width, curBgH = background.height;
        if (reparented || !hasBounds || cachedSlot != slot || cachedBg != bgRect
            || !Mathf.Approximately(cachedFitW, fitW) || !Mathf.Approximately(cachedFitH, fitH)
            || !Mathf.Approximately(cachedBgW, curBgW) || !Mathf.Approximately(cachedBgH, curBgH))
        {
            cachedBounds = ComputeSchematicBounds(rect, bg);
            cachedSlot = slot;
            cachedBg = bgRect;
            cachedFitW = fitW;
            cachedFitH = fitH;
            cachedBgW = curBgW;
            cachedBgH = curBgH;
            hasBounds = cachedBounds.size.x >= 1f && cachedBounds.size.y >= 1f;
        }
        float bw = Mathf.Max(1f, cachedBounds.size.x);
        float bh = Mathf.Max(1f, cachedBounds.size.y);
        float scale = Mathf.Clamp(Mathf.Min(fitW / bw, fitH / bh), 0.1f, 2f);
        Vector3 targetScale = new Vector3(scale, scale, 1f);
        if (rect.localScale != targetScale) rect.localScale = targetScale;
        Vector2 targetPos = new Vector2(-cachedBounds.center.x * scale, -cachedBounds.center.y * scale);
        if (rect.anchoredPosition != targetPos) rect.anchoredPosition = targetPos;

        // Only Default hosts the schematic in the board, and its pane flags the failures itself.
        SyncFailures();
        TintSchematic(bg, pal, damaged);
        return true;
    }

    public void Release()
    {
        RestoreFailures();
        if (display != null && rect != null)
        {
            if (hasOrigBgColor && display.aircraftBackground != null)
            {
                display.aircraftBackground.color = origBgColor;
            }
            if (savedTransform && origParent != null && rect.parent != origParent)
            {
                rect.SetParent(origParent, false);
                rect.SetSiblingIndex(origSibling);
                rect.anchorMin = origAnchorMin;
                rect.anchorMax = origAnchorMax;
                rect.pivot = origPivot;
                rect.sizeDelta = origSizeDelta;
                rect.anchoredPosition = origAnchoredPosition;
                rect.localScale = origLocalScale;
                rect.localRotation = origLocalRotation;
                rect.localPosition = origLocalPosition;
            }
        }
        detachedParts.Clear();
        display = null;
        rect = null;
        origParent = null;
        hasOrigBgColor = false;
        savedTransform = false;
        lastAnchor = null;
        lastAnchorChildCount = 0;
        cachedSlot = null;
        cachedBg = null;
        cachedFitW = cachedFitH = cachedBgW = cachedBgH = 0f;
        cachedBounds = default;
        hasBounds = false;
    }

    public void Dispose() => Release();

    private bool Acquire()
    {
        FlightHud fh = SceneSingleton<FlightHud>.i;
        Transform anchor = fh != null ? fh.statusAnchor : null;
        if (display != null && rect != null && anchor == lastAnchor && (anchor == null || anchor.childCount == lastAnchorChildCount))
            return true;
        StatusDisplay found = null;
        if (anchor != null) found = anchor.GetComponentInChildren<StatusDisplay>(true);
        if (found == null && display != null) found = display;
        if (found == null) return false;
        bool retained = found == display && rect != null;
        if (!retained) Release();
        lastAnchor = anchor;
        lastAnchorChildCount = anchor != null ? anchor.childCount : 0;
        if (retained) return true;

        display = found;
        rect = found.transform as RectTransform;
        if (rect == null)
        {
            display = null;
            return false;
        }

        origParent = rect.parent;
        origSibling = rect.GetSiblingIndex();
        origAnchorMin = rect.anchorMin;
        origAnchorMax = rect.anchorMax;
        origPivot = rect.pivot;
        origSizeDelta = rect.sizeDelta;
        origAnchoredPosition = rect.anchoredPosition;
        origLocalScale = rect.localScale;
        origLocalRotation = rect.localRotation;
        origLocalPosition = rect.localPosition;
        savedTransform = true;

        Image foundBg = found.aircraftBackground;
        if (foundBg != null)
        {
            origBgColor = foundBg.color;
            hasOrigBgColor = true;
        }
        return true;
    }

    private static bool HasAnyPartImage(StatusDisplay sd)
    {
        List<PartStatusDisplay> list = sd.statusDisplays;
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++)
        {
            PartStatusDisplay p = list[i];
            if (p != null && p.partImage != null) return true;
        }
        return false;
    }

    private static Bounds ComputeSchematicBounds(RectTransform root, Image bg)
    {
        if (bg != null && bg.rectTransform != null)
        {
            Bounds b = RectTransformUtility.CalculateRelativeRectTransformBounds(root, bg.rectTransform);
            if (b.size.x >= 1f && b.size.y >= 1f) return b;
        }
        Rect r = root.rect;
        return new Bounds(r.center, new Vector3(r.width, r.height, 0f));
    }

    private void SyncFailures()
    {
        List<GameObject> indicators = display.failureIndicators;
        if (indicators == null) return;
        for (int i = 0; i < indicators.Count; i++)
        {
            GameObject go = indicators[i];
            if (go == null) continue;
            // The native list is usually stable. Fall back to identity matching if entries move or disappear.
            int idx = i < failures.Count && failures[i].Go == go ? i : FindFailureIndex(go);
            if (idx < 0)
            {
                CanvasGroup cg = go.GetComponent<CanvasGroup>();
                bool owned = cg == null;
                if (owned) cg = go.AddComponent<CanvasGroup>();
                failures.Add(new FailureEntry
                {
                    Go = go,
                    Group = cg,
                    Owned = owned,
                    PrevAlpha = cg.alpha,
                    PrevBlocksRaycasts = cg.blocksRaycasts
                });
                idx = failures.Count - 1;
            }
            CanvasGroup group = failures[idx].Group;
            if (group != null)
            {
                if (group.alpha != 0f) group.alpha = 0f;
                if (group.blocksRaycasts) group.blocksRaycasts = false;
            }
        }
    }

    private int FindFailureIndex(GameObject go)
    {
        for (int i = 0; i < failures.Count; i++)
        {
            if (failures[i].Go == go) return i;
        }
        return -1;
    }

    private void RestoreFailures()
    {
        for (int i = 0; i < failures.Count; i++)
        {
            FailureEntry e = failures[i];
            if (e.Group == null) continue;
            if (e.Owned)
            {
                UnityEngine.Object.Destroy(e.Group);
            }
            else
            {
                e.Group.alpha = e.PrevAlpha;
                e.Group.blocksRaycasts = e.PrevBlocksRaycasts;
            }
        }
        failures.Clear();
    }

    private void TintSchematic(Image bg, in ScopePalette pal, bool damaged)
    {
        if (bg != null)
        {
            Color tint = Color.white;
            if (damaged || HudLooks.Default)
            {
                Rgba bgInk = pal.Of(ScopeTone.Ink, damaged ? 1f : 0.85f);
                tint = new Color(bgInk.R, bgInk.G, bgInk.B, bgInk.A);
            }
            AvBind.Color(bg, tint);
        }

        List<PartStatusDisplay> parts = display.statusDisplays;
        if (parts == null) return;
        Rgba red = pal.Of(ScopeTone.Red, 1f);
        Rgba amber = pal.Of(ScopeTone.Amber, 1f);
        for (int i = 0; i < parts.Count; i++)
        {
            PartStatusDisplay p = parts[i];
            if (p == null || p.partImage == null) continue;
            float cond = Mathf.Clamp01(p.displayCondition);
            if (cond >= 0.999f)
            {
                Color c = p.partImage.color;
                if (detachedParts.Contains(p) || (c.a > 0.5f && c.g < 0.05f))
                {
                    detachedParts.Add(p);
                    AvBind.Color(p.partImage, new Color(red.R * 0.8f, red.G * 0.8f, red.B * 0.8f, 0.9f));
                    continue;
                }
                if (c.a != 0f) AvBind.Color(p.partImage, new Color(c.r, c.g, c.b, 0f));
                continue;
            }
            float a = Mathf.Clamp01(1f - cond);
            if (cond <= 0.001f)
            {
                AvBind.Color(p.partImage, new Color(red.R, red.G, red.B, a));
            }
            else
            {
                AvBind.Color(p.partImage, new Color(
                    Mathf.Lerp(red.R, amber.R, cond),
                    Mathf.Lerp(red.G, amber.G, cond),
                    Mathf.Lerp(red.B, amber.B, cond),
                    a));
            }
        }
    }
}

/// <summary>V3: where the game's damage schematic stands in its native corner, so the mod's cam cards keep off it.</summary>
internal static class NativeSchematic
{
    private static StatusDisplay seen;
    private static Transform seenAnchor;
    private static float nextScanAt;
    private static readonly Vector3[] corners = new Vector3[4];

    public static void Reset()
    {
        seen = null;
        seenAnchor = null;
        nextScanAt = 0f;
    }

    /// <summary>The silhouette plus any lit failure flag, in <paramref name="space"/> units (centre origin, y up); default when absent or hosted by the Default board.</summary>
    public static RectF Box(RectTransform space)
    {
        FlightHud fh = SceneSingleton<FlightHud>.i;
        Transform anchor = fh != null ? fh.statusAnchor : null;
        if (anchor == null || space == null) return default;
        if (seen == null || !seen.transform.IsChildOf(anchor))
        {
            float now = Time.unscaledTime;
            if (seenAnchor != anchor || now >= nextScanAt)
            {
                seenAnchor = anchor;
                nextScanAt = now + 0.25f;
                seen = anchor.GetComponentInChildren<StatusDisplay>(false);
            }
        }
        if (seen == null || !seen.isActiveAndEnabled) return default;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        Image bg = seen.aircraftBackground;
        Grow(space, bg != null ? bg.rectTransform : seen.transform as RectTransform, ref x0, ref y0, ref x1, ref y1);
        List<GameObject> flags = seen.failureIndicators;
        if (flags != null)
            for (int i = 0; i < flags.Count; i++)
                if (flags[i] != null && flags[i].activeInHierarchy) Grow(space, flags[i].transform as RectTransform, ref x0, ref y0, ref x1, ref y1);
        if (!(x1 > x0) || !(y1 > y0)) return default;
        Vector2 c = space.rect.center;
        return new RectF((x0 + x1) * 0.5f - c.x, (y0 + y1) * 0.5f - c.y, x1 - x0, y1 - y0);
    }

    private static void Grow(RectTransform space, RectTransform part, ref float x0, ref float y0, ref float x1, ref float y1)
    {
        if (part == null) return;
        part.GetWorldCorners(corners);
        for (int k = 0; k < 4; k++)
        {
            Vector3 p = space.InverseTransformPoint(corners[k]);
            x0 = Math.Min(x0, p.x); x1 = Math.Max(x1, p.x);
            y0 = Math.Min(y0, p.y); y1 = Math.Max(y1, p.y);
        }
    }
}

internal static class TargetCamLook
{
    public static void SetOverlay(TargetCam cam, bool shown)
    {
        if (cam == null) return;
        TargetScreenUI ui = cam.targetScreenUI;
        Canvas canvas = ui != null ? ui.displayCanvas : null;
        if (canvas != null && canvas.enabled != shown) canvas.enabled = shown;
    }
}
