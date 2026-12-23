using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static class MapUiAccess
{
    public static bool MfdAvailable => GameAccess.MfdAvailable;
    public static List<Button> GetLeftButtons(VirtualMFD mfd) => GameAccess.GetLeftMfdButtons(mfd);
    public static List<Button> GetRightButtons(VirtualMFD mfd) => GameAccess.GetRightMfdButtons(mfd);
    public static List<MFDScreen> GetLeftScreens(VirtualMFD mfd) => GameAccess.GetLeftMfdScreens(mfd);
    public static List<MFDScreen> GetRightScreens(VirtualMFD mfd) => GameAccess.GetRightMfdScreens(mfd);
    public static RectTransform GetMfdTopInstruments(VirtualMFD mfd) =>
        mfd.speed != null ? mfd.speed.transform.parent as RectTransform : null;

    // The map and the network seat can switch factions in separate callbacks.
    public static byte StrategicSide(DynamicMap map) =>
        map != null && map.HQ != null && GameAccess.TryGetLocalFaction(out FactionHQ own) && own == map.HQ ? WarState.LocalSide : (byte)0;

    public static bool TryPosition(Unit unit, FactionHQ hq, out Vector3 position, FactionHQ owner = null)
    {
        GlobalPosition? at = hq == null || (owner != null ? owner : unit.NetworkHQ) == hq ? unit.GlobalPosition() : hq.GetKnownPosition(unit);
        position = at.HasValue ? at.Value.AsVector3() : default;
        return at.HasValue && float.IsFinite(position.x) && float.IsFinite(position.z);
    }

    public static void AttachInk(RectTransform rect, DynamicMap map, Transform host)
    {
        Transform image = map.mapImage.transform;
        rect.SetParent(host, false);
        AvLay.Fill(rect);
        rect.localPosition = Vector3.zero;
        if (host == image) rect.SetSiblingIndex(image.childCount > 1 ? 1 : 0); // under the unit symbols; on the chart, over the fronts
    }

    public static GameObject GetSelectAirbasePanel(GameplayUI ui) => ui == null ? null : ui.selectAirbasePanel;
    public static GameObject GetSpectatorPanel(GameplayUI ui) => ui == null ? null : ui.spectatorPanel;

    private struct HudMaskSlot
    {
        public GameObject Target;
        public CanvasGroup Group;
        public float PrevAlpha;
        public bool Saved;
    }

    private static TextMeshProUGUI feedMessage, feedKill;
    private static bool feedHidden, messageWas, killWas;
    private static readonly HudMaskSlot[] hudMaskSlots = new HudMaskSlot[4];

    public static void HideNativeFeed()
    {
        MessageUI ui = SceneSingleton<MessageUI>.i;
        TextMeshProUGUI message = ui == null ? null : ui.messageText;
        TextMeshProUGUI kill = ui == null ? null : ui.killFeedText;
        if (feedHidden && (message != feedMessage || kill != feedKill)) RestoreNativeFeed();
        if (!feedHidden)
        {
            feedMessage = message; feedKill = kill;
            messageWas = message != null && message.enabled;
            killWas = kill != null && kill.enabled;
            feedHidden = true;
        }
        if (message != null) message.enabled = false;
        if (kill != null) kill.enabled = false;

        // Suppress native top-of-screen GameplayUI readouts (AllocationDisplay, ReserveReport, KillDisplay,
        // AircraftActionsReport) so they cannot bleed above THEATER WIRE while the map is maximized.
        AllocationDisplay allocation = SceneSingleton<AllocationDisplay>.i;
        MaskHudSlot(0, allocation != null ? allocation.gameObject : null);

        ReserveReport reserve = SceneSingleton<ReserveReport>.i;
        MaskHudSlot(1, reserve != null ? reserve.gameObject : null);

        KillDisplay kills = SceneSingleton<KillDisplay>.i;
        GameObject killGo = kills != null ? (kills.killText != null ? kills.killText.gameObject : kills.gameObject) : null;
        MaskHudSlot(2, killGo);

        AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
        MaskHudSlot(3, report != null ? report.gameObject : null);
    }

    public static void RestoreNativeFeed()
    {
        if (feedHidden)
        {
            if (feedMessage != null) feedMessage.enabled = messageWas;
            if (feedKill != null) feedKill.enabled = killWas;
            feedMessage = feedKill = null;
            feedHidden = false;
        }

        for (int i = 0; i < hudMaskSlots.Length; i++)
        {
            if (!hudMaskSlots[i].Saved) continue;
            if (hudMaskSlots[i].Group != null) hudMaskSlots[i].Group.alpha = hudMaskSlots[i].PrevAlpha;
            hudMaskSlots[i] = default;
        }
    }

    private static void MaskHudSlot(int index, GameObject go)
    {
        ref HudMaskSlot slot = ref hudMaskSlots[index];
        if (slot.Saved && slot.Target != go)
        {
            if (slot.Group != null) slot.Group.alpha = slot.PrevAlpha;
            slot = default;
        }
        if (go == null) return;
        if (!slot.Saved)
        {
            CanvasGroup cg = go.GetComponent<CanvasGroup>();
            if (cg == null) cg = go.AddComponent<CanvasGroup>();
            slot.Target = go;
            slot.Group = cg;
            slot.PrevAlpha = cg != null ? cg.alpha : 1f;
            slot.Saved = true;
        }
        if (slot.Group != null && slot.Group.alpha != 0f)
            slot.Group.alpha = 0f;
    }
}

internal static class MapUiPointer
{
    public static bool OverControls() => OverControls(Input.mousePosition);

    private static int fixedFrame = -1;
    private static Vector2 fixedPoint;
    private static bool overFixed;

    // The menu is asked every time: the click that opens it must not reach the map in the same frame.
    public static bool OverControls(Vector2 screenPoint) =>
        WindowHoldsMouse() || MfdMapInteractions.ContainsMenu(screenPoint) || OverFixed(screenPoint);

    // A score of callers ask about the same spot in one frame.
    private static bool OverFixed(Vector2 screenPoint)
    {
        if (fixedFrame == Time.frameCount && fixedPoint == screenPoint) return overFixed;
        fixedFrame = Time.frameCount;
        fixedPoint = screenPoint;
        return overFixed = MfdPanelDock.ContainsScreenPoint(screenPoint) || MapControlRects.Contains(screenPoint) ||
                           MapSelectionDeck.Contains(screenPoint) || MfdMapOrbitControls.Contains(screenPoint) ||
                           (MfdRail.TryGetRail(out RectTransform rail) && Contains(rail, screenPoint));
    }

    internal static void Register(RectTransform rect) => MapControlRects.Register(rect);

    internal static void Unregister(RectTransform rect) => MapControlRects.Unregister(rect);

    internal static void ResetFloating() => MapControlRects.Reset();

    internal static bool WindowHoldsMouse()
    {
        if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return false;
        Rewired.Mouse mouse = Rewired.ReInput.controllers.Mouse;
        return mouse != null && !mouse.enabled;
    }

    public static Camera UiCamera(Canvas canvas) =>
        canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;

    public static bool Contains(RectTransform rect, Vector2 screenPoint)
    {
        if (rect == null) return false;

        Canvas canvas = CanvasFor(rect);
        Camera camera = UiCamera(canvas);
        return RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, camera);
    }

    private static readonly Dictionary<int, Canvas> canvasCache = new Dictionary<int, Canvas>(32);

    private static Canvas CanvasFor(RectTransform rect)
    {
        int id = rect.GetInstanceID();
        if (canvasCache.TryGetValue(id, out Canvas canvas) && canvas != null) return canvas;
        if (canvasCache.Count >= 64) canvasCache.Clear();
        canvas = rect.GetComponentInParent<Canvas>();
        if (canvas != null) canvasCache[id] = canvas;
        return canvas;
    }
}

internal static class MapFocus
{
    private static bool warned;

    internal static bool To(float worldX, float worldZ, bool zoomIn)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || !float.IsFinite(worldX) || !float.IsFinite(worldZ)) return false;
        if (MfdTerrainRelief.IsDrawing)
        {
            ReliefNavigator.Focus(new GlobalPosition(worldX, 0f, worldZ), zoomIn);
            return true;
        }
        return Flat(map, worldX, worldZ, zoomIn);
    }

    internal static bool ToAirTrack(Unit track, bool zoomIn)
    {
        if (!DynamicMap.mapMaximized || track == null || track.disabled) return false;
        GlobalPosition point = track.GlobalPosition();
        if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z)) return false;
        return MfdTerrainRelief.IsDrawing
            ? ReliefNavigator.FocusAirTrack(point, zoomIn)
            : To(point.x, point.z, zoomIn);
    }

    internal static float CentreOffset(float worldX, float worldZ)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null || map.mapBackground == null || !float.IsFinite(worldX) || !float.IsFinite(worldZ)) return -1f;
        Vector2 local;
        if (MfdTerrainRelief.IsDrawing)
        {
            RectTransform image = MfdTerrainRelief.MapImageRect(map.mapImage);
            if (image == null || !MfdTerrainRelief.TryProject(worldX, worldZ, image.rect, out local)) return -1f;
        }
        else local = new Vector2(worldX, worldZ) * map.mapDisplayFactor;
        RectTransform viewport = map.mapBackground.rectTransform;
        Rect bounds = viewport.rect;
        if (!(bounds.height > 0f)) return -1f;
        Vector3 at = viewport.InverseTransformPoint(map.mapImage.transform.TransformPoint(local));
        return Vector2.Distance(at, bounds.center) / bounds.height;
    }

    private static bool Flat(DynamicMap map, float worldX, float worldZ, bool zoomIn)
    {
        try
        {
            float current = map.GetZoomLevel();
            float zoom = FlatFocus.Zoom(current, zoomIn);
            if (zoom != current) map.SetZoomLevel(zoom);
            Vector2 stationary = map.stationaryOffset;
            FlatFocus.Offset(worldX, worldZ, map.mapDisplayFactor, stationary.x, stationary.y, out float x, out float z);
            map.positionOffset = new Vector2(x, z);
            return true;
        }
        catch (Exception error)
        {
            Warn("could not move the flat map (" + error.Message + ")");
            return false;
        }
    }

    private static void Warn(string message)
    {
        if (warned) return;
        warned = true;
        Plugin.Logger?.LogWarning("[STR] " + message + ".");
    }
}
