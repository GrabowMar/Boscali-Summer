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

internal sealed class NativeCorner
{

    private CanvasGroup plate, weapon, countermeasures, capacitor;
    private Transform panel;
    private int boxes;

    public void Find(CombatHUD hud, Transform topRightPanel)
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

        // Drop the game's plate only while it backs nothing but its three boxes.
        bool alone = panel != null && panel.childCount == boxes;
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
        boxes = 0;
    }

    private static void Drop(ref CanvasGroup group)
    {
        // At once: a panel takes a new group in the same frame when the pilot changes to a drone, and it can hold only one.
        if (group != null) UnityEngine.Object.DestroyImmediate(group);
        group = null;
    }
}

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

/// <summary>What the game's own overlays on the glass show right now, so the mod's world marks add to them and repeat nothing.</summary>
internal static class GameOverlays
{
    private static readonly Vector3[] corners = new Vector3[4];
    private static PhysicalHUDRoot root;
    private static PhysicalObjectiveOverlay objectives;
    private static PhysicalAirbaseOverlay airbase;

    private static bool Find()
    {
        PhysicalHUDRoot now = SceneSingleton<PhysicalHUDRoot>.i;
        if (now == null) return false;
        if (ReferenceEquals(now, root)) return true;
        root = now;
        objectives = null;
        airbase = null;
        if (now.overlays == null) return true;
        foreach (GameObject overlay in now.overlays)
        {
            if (overlay == null) continue;
            if (objectives == null) objectives = overlay.GetComponentInChildren<PhysicalObjectiveOverlay>(true);
            if (airbase == null) airbase = overlay.GetComponentInChildren<PhysicalAirbaseOverlay>(true);
        }
        return true;
    }

    /// <summary>The game already marks a mission goal at this place.</summary>
    public static bool MarksObjective(float x, float z)
    {
        if (!Find() || objectives == null || !objectives.isActiveAndEnabled) return false;
        for (int i = 0; i < objectives.resultCache.Count; i++)
        {
            GlobalPosition at = objectives.resultCache[i].Position;
            if (ArHmdDomain.IsWithinDedupDistance(x, z, at.x, at.z)) return true;
        }
        return false;
    }

    /// <summary>The game writes this base's name on it.</summary>
    public static bool Names(Airbase field) =>
        Find() && airbase != null && airbase.isActiveAndEnabled && airbase.nearestAirbase == field && airbase.runwayLabel != null && airbase.runwayLabel.gameObject.activeSelf;

    /// <summary>The tower has cleared a landing, so the game outlines the runway.</summary>
    public static bool DrawsRunway => Find() && airbase != null && airbase.isActiveAndEnabled && airbase.landing && airbase.runwayUsage.HasValue;

    /// <summary>The rank popup over the compass, in pixels from the middle of the view with y down, or empty.</summary>
    public static ZoneRect RankBox(in HudView view)
    {
        KillDisplay kills = SceneSingleton<KillDisplay>.i;
        Image box = kills != null ? kills.rankBackground : null;
        if (box == null || !box.isActiveAndEnabled) return default;
        box.rectTransform.GetWorldCorners(corners);
        Canvas canvas = box.canvas;
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
        Vector2 low = view.FromScreen(RectTransformUtility.WorldToScreenPoint(cam, corners[0])), high = view.FromScreen(RectTransformUtility.WorldToScreenPoint(cam, corners[2]));
        return new ZoneRect(low.x, -high.y, high.x - low.x, high.y - low.y);
    }

    public static void Reset()
    {
        root = null;
        objectives = null;
        airbase = null;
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

    private DynamicMap widened;

    /// <summary>Gives the game's small map the lower left corner, wider than high and without a margin. The large map keeps its own size.</summary>
    public void WidenMap(bool want, float left, float width, float height)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (widened != null && widened != map) widened = null;
        if (map == null || DynamicMap.mapMaximized || map.mapRectTransform == null || map.backgroundRectTransform == null) return;
        if (!want)
        {
            if (widened == null) return;
            widened = null;
            map.mapRectTransform.sizeDelta = Vector2.one * map.mapScaleMinimized;
            map.backgroundRectTransform.sizeDelta = map.mapRectTransform.sizeDelta + new Vector2(20f, 20f);
            map.transform.localPosition = Vector3.zero;
            return;
        }
        Canvas canvas = map.GetComponentInParent<Canvas>();
        // Measured, not taken from the canvas: the game may hang its flat panels at any scale.
        RectTransform back = map.backgroundRectTransform;
        ZoneRect now = Box(back, canvas);
        float own = back.rect.width, unit = own > 0f ? now.W / own : 0f;
        // The game parks its panels far off the screen until the start-up is over; a map moved there would be lost afterwards.
        if (!(unit > 0.0001f) || Mathf.Abs(now.X) > 2f * HudGlass.Plan.Width) return;
        Vector2 size = new Vector2(width, height) / unit;
        if ((back.sizeDelta - size).sqrMagnitude > 0.01f || (map.mapRectTransform.sizeDelta - size).sqrMagnitude > 0.01f)
        {
            map.mapRectTransform.sizeDelta = back.sizeDelta = size;
            now = Box(back, canvas);
        }
        Vector3 off = new Vector3(left - now.X, now.Bottom - HudZones.RefHeight, 0f);
        if (off.sqrMagnitude > 0.25f) map.transform.localPosition += off / unit;
        widened = map;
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
        WidenMap(false, 0f, 0f, 0f);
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
    private ScopePalette tint;
    private bool tintDamaged;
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
        tint = pal;
        tintDamaged = damaged;
        Retint();
        return true;
    }

    /// <summary>A part of the picture is marked as hit.</summary>
    public bool Marked
    {
        get
        {
            if (display == null || display.statusDisplays == null) return false;
            foreach (PartStatusDisplay part in display.statusDisplays) if (part != null && part.displayCondition < 0.95f) return true;
            return false;
        }
    }

    /// <summary>The game fades and whitens its picture every frame after a spawn or a hit, so ours goes on after it.</summary>
    public void Retint()
    {
        if (display != null && rect != null) TintSchematic(display.aircraftBackground, tint, tintDamaged);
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

internal static class TargetCamLook
{
    public static void SetOverlay(TargetCam cam, bool shown)
    {
        if (cam == null) return;
        TargetScreenUI ui = cam.targetScreenUI;
        Canvas canvas = ui != null ? ui.displayCanvas : null;
        if (canvas != null && canvas.enabled != shown) canvas.enabled = shown;
    }

    private static PhysicalHUDAppManager manager;
    private static PhysicalTargetScreen screen;

    /// <summary>The game's own target picture on the glass. It gives way to the card, and without a picture its crossed empty frame stays away.</summary>
    public static void SetScreen(bool shown)
    {
        PhysicalHUDAppManager now = SceneSingleton<PhysicalHUDAppManager>.i;
        if (now != manager)
        {
            manager = now;
            screen = now != null ? now.GetComponentInChildren<PhysicalTargetScreen>(true) : null;
            if (screen != null)
            {
                foreach (MeshRenderer line in screen.placeholderLines)
                    if (line != null) line.enabled = false;
                screen.placeholderLines = Array.Empty<MeshRenderer>();
            }
        }
        if (screen != null && screen.gameObject.activeSelf != shown) screen.gameObject.SetActive(shown);
    }
}
