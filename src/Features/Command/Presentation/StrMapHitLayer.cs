using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

// Isolated child-Canvas MaskableGraphic over the map viewport (2D Flat & 3D Relief):
// 1. Zoom-invariant hit-testing for Battle Groups, Air Packages, Generals and towns via Raycast().
// 2. Per-frame pick caching so RefreshFrame and EventSystem Raycast never scan twice.
// 3. Hover brackets, the armed tool's reticle and the pointer readout.
// 4. Immediately yields when UnitControl FireControl or MapPicker is active.
internal sealed class StrMapHitLayer : MaskableGraphic, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    private const string LayerName = "NOAvionics.StrMapHitLayer";
    private const float CounterHitRadiusPx = 15f;
    private const float ZoneHitRadiusPx = 18f;
    private const float ToolSnapPx = 60f;

    /// <summary>What a pick is for: a click takes counters and listed towns, a tool the towns it can use, the card anything.</summary>
    private enum PickFor : byte { Click, Tool, Card }

    private struct HitTarget
    {
        public StrMapHitKind Kind;
        public int Id;
        public Vector2 Local;
        public float Radius;
        public bool Friendly;
        /// <summary>A town on our list of objectives.</summary>
        public bool Listed;
        // Battle groups only: the first group of the drawn stack, where that stack stands, and the kind of this one.
        public int Stack;
        public float WorldX, WorldZ;
        public WarGroupTemplate Template;
    }

    private static StrMapHitLayer instance;
    private static int consumedClickFrame = -1;

    private readonly List<HitTarget> targets = new List<HitTarget>(160);
    private readonly CounterStack counters = new CounterStack();
    private static readonly List<int> stackScratch = new List<int>(16);

    private Transform cachedTerrain;
    private bool activeUi;
    private bool pointerInside;
    private Vector2 hoverLocal;
    private StrMapHitKind hoveredKind;
    private int hoveredId;
    private Vector2 hoveredCenter;
    private float hoveredRadius;
    private HitTarget orderTarget;
    private string orderHint;
    private (StrMapHitKind Kind, int Id) lastClick;
    private int pressedTown;
    private Vector2 pressedAt;
    private int lastTopoRev = -1;
    private int lastCountersRev = -1;
    private int lastProjRev = -1;
    private bool lastProjected;
    private bool lastCountersShown;
    private float lastZoom = -1f;
    private Vector2 lastMapPos;
    private Vector2 lastVpSize;
    private byte lastSide;
    private int lastStyleGen = -1;
    private bool meshDirty = true;

    // Single-frame pick cache.
    private int cachedPickFrame = -1;
    private Vector2 cachedPickLocal;
    private PickFor cachedPickUse;
    private bool cachedPickHit;
    private HitTarget cachedPickTarget;

    // Pooled non-blocking hover readout pill (2D Flat & 3D Relief).
    private RectTransform hoverTipRoot;
    private AvFrame hoverTipPlate;
    private Image hoverTipRail;
    private TMP_Text hoverTipText;
    private StrMapHitKind lastTipKind;
    private int lastTipId;
    private string lastTipHint;
    private int lastTipTopoRev = -1;
    private int lastTipCountersRev = -1;
    private int lastTipStyleGen = -1;

    internal static bool ConsumedClickThisFrame => consumedClickFrame == Time.frameCount;
    internal static StrMapHitKind HoveredKind => instance != null ? instance.hoveredKind : StrMapHitKind.None;
    internal static int HoveredId => instance != null ? instance.hoveredId : 0;
    /// <summary>Over something of ours that keeps the click for itself; a town does not.</summary>
    internal static bool OverCounter => HoveredKind is not (StrMapHitKind.None or StrMapHitKind.Zone);

    internal static void Sync(DynamicMap map, bool active)
    {
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null || !active)
        {
            Hide();
            return;
        }

        RectTransform viewport = map.mapBackground.rectTransform;
        if (instance == null || instance.transform.parent != viewport)
            Ensure(viewport);
        if (instance == null) return;

        instance.activeUi = true;
        if (!instance.gameObject.activeSelf) instance.gameObject.SetActive(true);

        instance.EnsureSiblingOrder(map, viewport);
        instance.RefreshFrame(map);
    }

    internal static void Hide()
    {
        if (instance == null) return;
        instance.activeUi = false;
        instance.pointerInside = false;
        instance.hoveredKind = StrMapHitKind.None;
        instance.hoveredId = 0;
        instance.orderHint = null;
        instance.cachedPickFrame = -1;
        AvBind.Active(instance.hoverTipRoot, false);
        if (instance.gameObject.activeSelf) instance.gameObject.SetActive(false);
    }

    internal static void Reset()
    {
        consumedClickFrame = -1;
        if (instance != null)
        {
            instance.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(instance.gameObject);
            instance = null;
        }
    }

    internal static bool TryPickAt(Vector2 screenPoint, out StrMapHitKind kind, out int id)
    {
        HitTarget target = default;
        bool hit = TryLocal(screenPoint, out Vector2 local) && instance.PickCached(local, PickFor.Card, out target);
        kind = target.Kind;
        id = target.Id;
        return hit;
    }

    /// <summary>The town under the pointer, even below the counter of its garrison.</summary>
    internal static bool TryPickOrderTown(Vector2 screenPoint, out int townId)
    {
        HitTarget target = default;
        bool hit = TryLocal(screenPoint, out Vector2 local) && instance.PickByKind(local, StrMapHitKind.Zone, out target);
        townId = target.Id;
        return hit;
    }

    private static bool TryLocal(Vector2 screenPoint, out Vector2 local)
    {
        local = default;
        return instance != null && instance.activeUi && instance.isActiveAndEnabled &&
               !UnitControlState.IsFireControlMapActive && !MapPicker.IsBusy &&
               RectTransformUtility.ScreenPointToLocalPointInRectangle(
                   instance.rectTransform, screenPoint, MapUiPointer.UiCamera(instance.canvas), out local);
    }

    /// <summary>Own groups by their counter: one stack, or those in view, narrowed to a screen box, a map circle or a kind.</summary>
    internal static void CollectGroups(
        List<int> into, Rect? box = null, SelectionGesture? area = null, WarGroupTemplate? kind = null, int stack = 0)
    {
        into.Clear();
        if (instance == null || !instance.activeUi) return;
        RectTransform rt = instance.rectTransform;
        Camera cam = MapUiPointer.UiCamera(instance.canvas);
        for (int i = 0; i < instance.targets.Count; i++)
        {
            HitTarget t = instance.targets[i];
            if (t.Kind != StrMapHitKind.Group || !t.Friendly) continue;
            if (stack != 0 ? t.Stack != stack : !rt.rect.Contains(t.Local)) continue;
            if (kind.HasValue && t.Template != kind.Value) continue;
            if (area.HasValue && !area.Value.Contains(t.WorldX, t.WorldZ)) continue;
            if (box.HasValue && !box.Value.Contains(RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(t.Local)))) continue;
            into.Add(t.Id);
        }
    }

    private static void Ensure(RectTransform viewport)
    {
        if (instance != null)
        {
            UnityEngine.Object.Destroy(instance.gameObject);
            instance = null;
        }
        Transform stale = viewport.Find(LayerName);
        if (stale != null) UnityEngine.Object.Destroy(stale.gameObject);

        var go = new GameObject(LayerName, typeof(RectTransform), typeof(CanvasRenderer), typeof(StrMapHitLayer));
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.SetParent(viewport, worldPositionStays: false);
        AvLay.Fill(rt);
        // Isolate 60fps hover SetVerticesDirty() from the parent maximizedMapCanvas (overrideSorting=false preserves sibling order).
        AvLay.Nest(rt, interactive: true);
        instance = go.GetComponent<StrMapHitLayer>();
        instance.raycastTarget = true;
    }

    private void EnsureSiblingOrder(DynamicMap map, RectTransform viewport)
    {
        int targetIndex = 1;
        if (MfdTerrainRelief.IsDrawing)
        {
            if (cachedTerrain == null || cachedTerrain.parent != viewport)
            {
                for (int i = 0; i < viewport.childCount; i++)
                {
                    Transform child = viewport.GetChild(i);
                    if (child.name == "NOAvionics.IntelligenceTerrain")
                    {
                        cachedTerrain = child;
                        break;
                    }
                }
            }
            if (cachedTerrain != null && cachedTerrain.parent == viewport)
                targetIndex = cachedTerrain.GetSiblingIndex() + 1;
        }
        else if (map.mapImage != null && map.mapImage.transform.parent == viewport)
        {
            targetIndex = map.mapImage.transform.GetSiblingIndex() + 1;
        }
        int maxIndex = Mathf.Max(0, viewport.childCount - 1);
        int clamped = Mathf.Clamp(targetIndex, 0, maxIndex);
        if (transform.GetSiblingIndex() != clamped)
            transform.SetSiblingIndex(clamped);
    }

    private void RefreshFrame(DynamicMap map)
    {
        bool projected = CommandOverlayState.MapProjection.IsActive;
        int topoRev = WarState.Available ? WarState.TopologyRevision : -1;
        int countersRev = WarState.Available ? WarState.CountersRevision : -1;
        int projRev = projected ? CommandOverlayState.MapProjection.Revision : 0;
        byte side = StrCommanderController.LocalSide;
        float zoom = map.mapImage != null ? map.mapImage.transform.localScale.x : 1f;
        Vector2 mapPos = map.mapImage != null ? (Vector2)map.mapImage.transform.localPosition : Vector2.zero;
        Vector2 vpSize = rectTransform.rect.size;
        int styleGen = AvStyleHost.FuiGeneration;
        bool countersShown = CommandOverlayState.WarLayerEnabled && CommandOverlayState.WarLayerOperation &&
            !(projected && CommandOverlayState.MapProjection.ReliefMode == (byte)SatelliteMode.Ops);

        bool layoutChanged =
            topoRev != lastTopoRev ||
            countersRev != lastCountersRev ||
            projRev != lastProjRev ||
            projected != lastProjected ||
            countersShown != lastCountersShown ||
            side != lastSide ||
            styleGen != lastStyleGen ||
            Mathf.Abs(zoom - lastZoom) > 1e-3f ||
            (mapPos - lastMapPos).sqrMagnitude > 0.25f ||
            (vpSize - lastVpSize).sqrMagnitude > 0.25f;

        if (layoutChanged)
        {
            lastTopoRev = topoRev;
            lastCountersRev = countersRev;
            lastProjRev = projRev;
            lastProjected = projected;
            lastCountersShown = countersShown;
            lastSide = side;
            lastStyleGen = styleGen;
            lastZoom = zoom;
            lastMapPos = mapPos;
            lastVpSize = vpSize;
            cachedPickFrame = -1;
            RebuildHitCache(map, side, projected, countersShown);
            meshDirty = true;
        }

        StrMapHitKind prevKind = hoveredKind;
        int prevId = hoveredId;
        Vector2 prevHover = hoverLocal;
        orderHint = null;

        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
        {
            hoveredKind = StrMapHitKind.None;
            hoveredId = 0;
        }
        else
        {
            Vector2 mouse = Input.mousePosition;
            Camera cam = MapUiPointer.UiCamera(canvas);
            Vector2 local = default;
            bool inViewport = !StrCommanderController.IsOverUiChrome(mouse) &&
                              RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, mouse, cam, out local) &&
                              rectTransform.rect.Contains(local);

            if (inViewport)
            {
                hoverLocal = local;
                PickCached(local, CurrentUse, out HitTarget target);
                hoveredKind = target.Kind;
                hoveredId = target.Id;
                hoveredCenter = target.Local;
                hoveredRadius = target.Radius;
                if (StrCommanderController.CanOrderGroups && PickByKind(local, StrMapHitKind.Zone, out orderTarget))
                    orderHint = StrCommanderController.Active.OrderHint(orderTarget.Id);
            }
            else
            {
                hoveredKind = StrMapHitKind.None;
                hoveredId = 0;
            }
        }

        // A town is picked here, so its click also reaches the airbase or unit that stands there.
        if (Input.GetMouseButtonDown(0))
        {
            pressedTown = hoveredKind == StrMapHitKind.Zone && CurrentUse == PickFor.Click ? hoveredId : 0;
            pressedAt = Input.mousePosition;
        }
        else if (Input.GetMouseButtonUp(0) && pressedTown != 0)
        {
            if (hoveredKind == StrMapHitKind.Zone && hoveredId == pressedTown && !MfdMapInteractions.EndsRegion() &&
                MapTool.IsClick(pressedAt, Input.mousePosition))
                StrCommanderController.HandleMapClick(StrMapHitKind.Zone, pressedTown, shiftHeld: false, doubleClick: false);
            pressedTown = 0;
        }

        bool toolArmed = !UnitControlState.IsFireControlMapActive && !MapPicker.IsBusy && CurrentUse == PickFor.Tool;
        if (hoveredKind != prevKind || hoveredId != prevId ||
            (toolArmed && (hoverLocal - prevHover).sqrMagnitude > 0.25f))
        {
            meshDirty = true;
        }

        if (meshDirty)
        {
            meshDirty = false;
            SetVerticesDirty();
        }

        UpdateHoverTooltip(side, topoRev, countersRev, styleGen);
    }

    private void EnsureHoverTip()
    {
        if (hoverTipRoot != null) return;
        hoverTipRoot = AvLay.Child(rectTransform, "HoverReadout");
        hoverTipRoot.anchorMin = hoverTipRoot.anchorMax = new Vector2(0.5f, 0.5f);
        hoverTipRoot.pivot = new Vector2(0f, 0f);
        CanvasGroup cg = hoverTipRoot.gameObject.AddComponent<CanvasGroup>();
        cg.blocksRaycasts = false;
        cg.interactable = false;

        hoverTipPlate = MfdChromeLay.SmokedGlass(hoverTipRoot, "Plate");
        AvLay.Fill(hoverTipPlate.rectTransform);
        hoverTipPlate.raycastTarget = false;

        hoverTipRail = AvLay.Solid(hoverTipRoot, "Rail", AvInk.Select);
        hoverTipRail.raycastTarget = false;

        hoverTipText = AvText.Make(hoverTipRoot, "Text", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(hoverTipText, false);
        hoverTipText.overflowMode = TextOverflowModes.Ellipsis;
        hoverTipText.raycastTarget = false;

        hoverTipRoot.gameObject.SetActive(false);
    }

    private void UpdateHoverTooltip(byte side, int topoRev, int countersRev, int styleGen)
    {
        bool show = ((hoveredKind != StrMapHitKind.None && hoveredId > 0) || orderHint != null) &&
                    !UnitControlState.IsFireControlMapActive &&
                    !MapPicker.IsBusy &&
                    !MapContextCard.Visible;

        if (!show)
        {
            AvBind.Active(hoverTipRoot, false);
            return;
        }

        EnsureHoverTip();
        if (styleGen != lastTipStyleGen)
        {
            lastTipStyleGen = styleGen;
            MfdChromeLay.PaintSmoked(hoverTipPlate, solid: true);
            hoverTipText.color = AvInk.Ink;
        }

        bool textDirty =
            hoveredKind != lastTipKind ||
            hoveredId != lastTipId ||
            !ReferenceEquals(orderHint, lastTipHint) ||
            topoRev != lastTipTopoRev ||
            countersRev != lastTipCountersRev ||
            !hoverTipRoot.gameObject.activeSelf;

        if (textDirty)
        {
            lastTipKind = hoveredKind;
            lastTipId = hoveredId;
            lastTipHint = orderHint;
            lastTipTopoRev = topoRev;
            lastTipCountersRev = countersRev;

            // The order already names the town.
            string text = FormatHoverReadout(side, hoveredKind, hoveredId, named: orderHint == null, out Color accent);
            if (orderHint != null)
            {
                text = string.IsNullOrEmpty(text) ? orderHint : orderHint + " · " + text;
                accent = orderTarget.Friendly ? AvInk.Friendly : AvInk.Hostile;
            }
            if (string.IsNullOrEmpty(text))
            {
                AvBind.Active(hoverTipRoot, false);
                return;
            }

            AvBind.Active(hoverTipRoot, true);
            hoverTipRail.color = accent;
            AvText.Set(hoverTipText, text);

            const float h = 20f;
            float w = Mathf.Clamp(AvText.Width(hoverTipText) + 18f, 96f, 340f);
            hoverTipRoot.sizeDelta = new Vector2(w, h);
            MfdChromeLay.Place(hoverTipRail.rectTransform, new Rect(2f, -3f, 3f, h - 6f));
            MfdChromeLay.Place(hoverTipText.rectTransform, new Rect(9f, 0f, w - 13f, h));
        }

        Rect vp = rectTransform.rect;
        Vector2 size = hoverTipRoot.sizeDelta;
        bool hovering = hoveredKind != StrMapHitKind.None;
        Vector2 at = hovering ? hoveredCenter : orderTarget.Local;
        float reach = hovering ? hoveredRadius : orderTarget.Radius;
        float tx = at.x + 12f;
        float ty = at.y + reach + 6f;
        if (tx + size.x > vp.xMax - 8f) tx = at.x - size.x - 12f;
        if (ty + size.y > vp.yMax - 8f) ty = at.y - reach - size.y - 6f;
        tx = Mathf.Clamp(tx, vp.xMin + 8f, Mathf.Max(vp.xMin + 8f, vp.xMax - size.x - 8f));
        ty = Mathf.Clamp(ty, vp.yMin + 8f, Mathf.Max(vp.yMin + 8f, vp.yMax - size.y - 8f));
        hoverTipRoot.anchoredPosition = new Vector2(tx, ty);
    }

    private static string FormatHoverReadout(byte side, StrMapHitKind kind, int id, bool named, out Color accent)
    {
        accent = AvStyleHost.FuiColor("picked", AvTheme.Picked);
        if (!WarState.Available || id <= 0) return string.Empty;
        WarSnapshotView snap = WarState.ViewerSnapshot;

        switch (kind)
        {
            case StrMapHitKind.Group:
                CollectGroups(stackScratch, stack: id);
                if (stackScratch.Count > 1)
                {
                    int alive = 0, max = 0;
                    for (int i = 0; i < snap.Groups.Length; i++)
                    {
                        if (!stackScratch.Contains(snap.Groups[i].Id)) continue;
                        alive += snap.Groups[i].AliveCount;
                        max += snap.Groups[i].MaxCount;
                    }
                    accent = AvInk.Friendly;
                    return stackScratch.Count.ToString(CultureInfo.InvariantCulture) + " GROUPS · " +
                           alive.ToString(CultureInfo.InvariantCulture) + "/" + max.ToString(CultureInfo.InvariantCulture);
                }
                if (snap.Groups != null)
                {
                    for (int i = 0; i < snap.Groups.Length; i++)
                    {
                        WarGroupView g = snap.Groups[i];
                        if (g.Id != id) continue;
                        accent = AvInk.Friendly;
                        int rdy = Mathf.RoundToInt(Mathf.Clamp01(g.Readiness) * 100f);
                        return g.Name.ToUpperInvariant() + " · " +
                               g.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + g.MaxCount.ToString(CultureInfo.InvariantCulture) +
                               " · " + StrGeneralSeatModel.GroupLine(in snap, in g, StrGeneralSeatModel.KmToGo(in g)) + " · RDY " + rdy.ToString(CultureInfo.InvariantCulture) + "%";
                    }
                }
                return string.Empty;

            case StrMapHitKind.AirPackage:
                if (snap.AirPackages != null)
                {
                    for (int i = 0; i < snap.AirPackages.Length; i++)
                    {
                        WarAirPackageView p = snap.AirPackages[i];
                        if (p.Id != id) continue;
                        accent = AvInk.Select;
                        return p.Callsign.ToUpperInvariant() + " · " +
                               p.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + p.PlannedCount.ToString(CultureInfo.InvariantCulture) + " " +
                               StrGeneralSeatModel.AirPackageKindShort(p.Kind) + " · " +
                               StrGeneralSeatModel.AirPhaseLabel(p.Phase);
                    }
                }
                return string.Empty;

            case StrMapHitKind.General:
                if (snap.Generals != null)
                {
                    for (int i = 0; i < snap.Generals.Length; i++)
                    {
                        WarGeneralView g = snap.Generals[i];
                        if (g.Id != id) continue;
                        accent = AvStyleHost.FuiColor("picked", AvTheme.Picked);
                        return g.Name.ToUpperInvariant() + " · " +
                               StrGeneralSeatModel.GeneralStatusLabel(in g) + " · " +
                               StrGeneralSeatModel.GeneralAttachmentLabel(in snap, in g).ToUpperInvariant();
                    }
                }
                return string.Empty;

            case StrMapHitKind.Zone:
                if (!WarMapRoute.TryZone(in snap, id, out WarZoneView z)) return string.Empty;
                string head = named ? z.Name.ToUpperInvariant() + " · " : string.Empty;
                if (snap.TryGetObjective(side, id, out WarObjectiveView o))
                {
                    accent = StrUiKit.ObjectiveColor(WarObjectiveStatus.Read(in snap, in o, out string state));
                    return head + state + " · " + StrGeneralSeatModel.Forces(in o);
                }
                accent = z.Owner == side ? AvInk.Friendly : z.Owner == 0 ? AvInk.Dim : AvInk.Hostile;
                return head + (z.Owner == side ? "FRIENDLY " : z.Owner == 0 ? "NEUTRAL " : "HOSTILE ") +
                       Mathf.RoundToInt(Mathf.Clamp01(z.Strength) * 100f).ToString(CultureInfo.InvariantCulture) + "%";

            default:
                return string.Empty;
        }
    }

    private void RebuildHitCache(DynamicMap map, byte localSide, bool projected, bool countersShown)
    {
        targets.Clear();
        if (!WarState.Available || localSide == 0 || map == null || map.mapImage == null) return;

        Matrix4x4 toSurface = rectTransform.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix;
        float factor = map.mapDisplayFactor;
        WarSnapshotView snap = WarState.ViewerSnapshot;

        // 1. Friendly Battle Groups (highest pick priority), stacked the way the war layer draws them.
        WarGroupView[] groups = snap.Groups;
        counters.Begin(CounterStack.GapPx / Mathf.Max(0.01f, Mathf.Abs(rectTransform.lossyScale.x)));
        for (int i = 0; countersShown && i < groups.Length; i++)
        {
            WarGroupView g = groups[i];
            if (g.Side != localSide || g.AliveCount <= 0 || !TryStand(in g, out float gx, out float gz)) continue;
            if (TryProjectToLocal(gx, gz, projected, factor, in toSurface, out Vector2 pt)) counters.Add(i, g.Side, pt.x, pt.y);
        }
        for (int i = 0; i < counters.Count; i++)
        {
            CounterStack.Counter shown = counters[counters[i].Head];
            WarGroupView g = groups[counters[i].Item], first = groups[shown.Item];
            TryStand(in first, out float worldX, out float worldZ);
            targets.Add(new HitTarget
            {
                Kind = StrMapHitKind.Group,
                Id = g.Id,
                Local = new Vector2(shown.X, shown.Y),
                Radius = CounterHitRadiusPx,
                Friendly = true,
                Stack = first.Id,
                WorldX = worldX,
                WorldZ = worldZ,
                Template = g.Template,
            });
        }

        // 2. Friendly Air Packages.
        WarAirPackageView[] airPackages = snap.AirPackages;
        if (airPackages != null)
        {
            for (int i = 0; i < airPackages.Length; i++)
            {
                WarAirPackageView p = airPackages[i];
                if (p.Side != localSide || p.AliveCount <= 0) continue;
                if (!TryProjectToLocal(p.X, p.Z, projected, factor, in toSurface, out Vector2 pt)) continue;
                targets.Add(new HitTarget
                {
                    Kind = StrMapHitKind.AirPackage,
                    Id = p.Id,
                    Local = pt,
                    Radius = CounterHitRadiusPx,
                    Friendly = true,
                });
            }
        }

        // 3. Friendly Generals.
        WarGeneralView[] generals = snap.Generals;
        if (generals != null)
        {
            for (int i = 0; i < generals.Length; i++)
            {
                WarGeneralView g = generals[i];
                if (g.Side != localSide || !g.IsAlive) continue;
                if (!TryProjectToLocal(g.X, g.Z, projected, factor, in toSurface, out Vector2 pt)) continue;
                targets.Add(new HitTarget
                {
                    Kind = StrMapHitKind.General,
                    Id = g.Id,
                    Local = pt,
                    Radius = CounterHitRadiusPx,
                    Friendly = true,
                });
            }
        }

        // 4. Towns.
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            if (!TryProjectToLocal(z.X, z.Z, projected, factor, in toSurface, out Vector2 pt)) continue;
            targets.Add(new HitTarget
            {
                Kind = StrMapHitKind.Zone,
                Id = z.Id,
                Local = pt,
                Radius = ZoneHitRadiusPx,
                Friendly = z.Owner == localSide,
                Listed = snap.TryGetObjective(localSide, z.Id, out _),
            });
        }
    }

    // A group without a position yet is shown at its town.
    private static bool TryStand(in WarGroupView g, out float x, out float z)
    {
        x = g.X;
        z = g.Z;
        if (x != 0f || z != 0f) return true;
        if (!WarState.TryGetZone(g.TargetZoneId, out WarZoneView town)) return false;
        x = town.X;
        z = town.Z;
        return true;
    }

    private static PickFor CurrentUse => CommandOverlayState.ActiveStrTool != StrMapTool.None ? PickFor.Tool : PickFor.Click;

    private bool PickCached(Vector2 local, PickFor use, out HitTarget best)
    {
        int frame = Time.frameCount;
        if (cachedPickFrame != frame || cachedPickUse != use || (local - cachedPickLocal).sqrMagnitude > 0.25f)
        {
            cachedPickHit = Pick(local, use, out cachedPickTarget);
            cachedPickFrame = frame;
            cachedPickLocal = local;
            cachedPickUse = use;
        }
        best = cachedPickTarget;
        return cachedPickHit;
    }

    // Counters lie over the towns, but a tool asks for a town.
    private bool Pick(Vector2 local, PickFor use, out HitTarget best)
    {
        if (use != PickFor.Tool &&
            (PickByKind(local, StrMapHitKind.Group, out best) ||
             PickByKind(local, StrMapHitKind.AirPackage, out best) ||
             PickByKind(local, StrMapHitKind.General, out best))) return true;
        return PickByKind(local, StrMapHitKind.Zone, out best, use);
    }

    private bool PickByKind(Vector2 local, StrMapHitKind wantKind, out HitTarget match, PickFor use = PickFor.Card)
    {
        match = default;
        float bestSq = float.MaxValue;
        bool found = false;
        for (int i = 0; i < targets.Count; i++)
        {
            HitTarget t = targets[i];
            if (t.Kind != wantKind || (use != PickFor.Card && !Fits(in t))) continue;
            float dSq = (t.Local - local).sqrMagnitude, reach = use == PickFor.Tool ? ToolSnapPx : t.Radius;
            if (dSq <= reach * reach && dSq < bestSq)
            {
                bestSq = dSq;
                match = t;
                found = true;
            }
        }
        return found;
    }

    // Which towns the armed tool can use; without a tool, the listed ones.
    private static bool Fits(in HitTarget town) => CommandOverlayState.ActiveStrTool switch
    {
        StrMapTool.None => town.Listed,
        StrMapTool.Attack => !town.Friendly,
        StrMapTool.Defend or StrMapTool.DeployGroup => town.Friendly,
        StrMapTool.AssignGeneral => town.Friendly || town.Listed,
        _ => true,
    };

    public override bool Raycast(Vector2 sp, Camera eventCamera)
    {
        if (!isActiveAndEnabled || !activeUi || !DynamicMap.mapMaximized)
            return false;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
            return false;
        if (StrCommanderController.IsOverUiChrome(sp))
            return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, sp, eventCamera, out Vector2 local))
            return false;
        if (!rectTransform.rect.Contains(local))
            return false;

        if (CurrentUse == PickFor.Tool && StrCommanderController.LocalCanCommand) return true;

        // A town leaves its click to the airbase or unit that stands there; RefreshFrame picks it besides.
        return PickCached(local, PickFor.Click, out HitTarget hit) && hit.Kind != StrMapHitKind.Zone;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;
        if (!activeUi) return;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy) return;
        // The end of a box or of a dragged map is no click on what lies there.
        if (MfdMapInteractions.EndsRegion() || !MapTool.IsClick(eventData.pressPosition, eventData.position)) return;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, eventData.position, eventData.pressEventCamera, out Vector2 local))
            return;

        PickCached(local, CurrentUse, out HitTarget hit);
        consumedClickFrame = Time.frameCount;
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool again = eventData.clickCount > 1 && lastClick == (hit.Kind, hit.Id);
        lastClick = (hit.Kind, hit.Id);
        StrCommanderController.HandleMapClick(hit.Kind, hit.Id, shift, doubleClick: again);
        meshDirty = true;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        pointerInside = true;
        meshDirty = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        pointerInside = false;
        meshDirty = true;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (!activeUi) return;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy) return;

        // 1. Hover bracket around the hovered Battle Group / Air Package / General / town.
        if (hoveredKind != StrMapHitKind.None)
        {
            Color32 bracketInk = hoveredKind == StrMapHitKind.Zone
                ? AvInk.State(AvState.Caution).WithAlpha(0.95f)
                : hoveredKind == StrMapHitKind.AirPackage
                    ? AvInk.Select.WithAlpha(0.95f)
                    : AvStyleHost.FuiColor("picked", AvTheme.Picked).WithAlpha(0.95f);
            DrawCornerBrackets(vh, hoveredCenter, hoveredRadius + 2f, 5f, 2f, bracketInk);
        }

        // 2. Live cursor reticle when any STR tool is armed over the map.
        StrMapTool armed = CommandOverlayState.ActiveStrTool;
        if (armed != StrMapTool.None && StrCommanderController.LocalCanCommand && !StrCommanderController.IsOverUiChrome(Input.mousePosition))
        {
            if (rectTransform.rect.Contains(hoverLocal))
            {
                Color32 reticleInk = armed switch
                {
                    StrMapTool.Attack => AvInk.Hostile.WithAlpha(0.92f),
                    StrMapTool.Defend => AvInk.State(AvState.Caution).WithAlpha(0.92f),
                    StrMapTool.AirPackage => AvInk.Select.WithAlpha(0.94f),
                    StrMapTool.DeployGroup => AvInk.Friendly.WithAlpha(0.94f),
                    _ => AvStyleHost.FuiColor("picked", AvTheme.Picked).WithAlpha(0.92f),
                };
                DrawRing(vh, hoverLocal, 12f, 1.8f, 16, reticleInk);
                DrawLine(vh, hoverLocal + new Vector2(-17f, 0f), hoverLocal + new Vector2(-8f, 0f), 1.6f, reticleInk);
                DrawLine(vh, hoverLocal + new Vector2(8f, 0f), hoverLocal + new Vector2(17f, 0f), 1.6f, reticleInk);
                DrawLine(vh, hoverLocal + new Vector2(0f, -17f), hoverLocal + new Vector2(0f, -8f), 1.6f, reticleInk);
                DrawLine(vh, hoverLocal + new Vector2(0f, 8f), hoverLocal + new Vector2(0f, 17f), 1.6f, reticleInk);
            }
        }
        _ = pointerInside;
    }

    private static bool TryProjectToLocal(
        float wx,
        float wz,
        bool projected,
        float displayFactor,
        in Matrix4x4 toSurface,
        out Vector2 local)
    {
        float u;
        float v;
        if (projected)
        {
            if (!CommandOverlayState.MapProjection.TryProject(wx, wz, out u, out v))
            {
                local = default;
                return false;
            }
        }
        else
        {
            u = wx * displayFactor;
            v = wz * displayFactor;
        }
        Vector3 p = toSurface.MultiplyPoint3x4(new Vector3(u, v, 0f));
        if (!float.IsFinite(p.x) || !float.IsFinite(p.y))
        {
            local = default;
            return false;
        }
        local = new Vector2(p.x, p.y);
        return true;
    }

    private static void DrawCornerBrackets(VertexHelper vh, Vector2 c, float r, float leg, float width, Color32 color)
    {
        Vector2 tl = c + new Vector2(-r, r);
        Vector2 tr = c + new Vector2(r, r);
        Vector2 br = c + new Vector2(r, -r);
        Vector2 bl = c + new Vector2(-r, -r);
        DrawLine(vh, tl, tl + Vector2.right * leg, width, color);
        DrawLine(vh, tl, tl + Vector2.down * leg, width, color);
        DrawLine(vh, tr, tr + Vector2.left * leg, width, color);
        DrawLine(vh, tr, tr + Vector2.down * leg, width, color);
        DrawLine(vh, br, br + Vector2.left * leg, width, color);
        DrawLine(vh, br, br + Vector2.up * leg, width, color);
        DrawLine(vh, bl, bl + Vector2.right * leg, width, color);
        DrawLine(vh, bl, bl + Vector2.up * leg, width, color);
    }

    private static void DrawRing(VertexHelper vh, Vector2 c, float r, float width, int segs, Color32 color)
    {
        float step = Mathf.PI * 2f / segs;
        Vector2 prev = c + new Vector2(r, 0f);
        for (int i = 1; i <= segs; i++)
        {
            float ang = i * step;
            Vector2 next = c + new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r);
            DrawLine(vh, prev, next, width, color);
            prev = next;
        }
    }

    private static void DrawLine(VertexHelper vh, Vector2 a, Vector2 b, float width, Color32 color)
    {
        Vector2 d = b - a;
        float lenSq = d.sqrMagnitude;
        if (lenSq < 1e-4f) return;
        Vector2 n = new Vector2(-d.y, d.x) * (width * 0.5f / Mathf.Sqrt(lenSq));
        int idx = vh.currentVertCount;
        UIVertex v = UIVertex.simpleVert;
        v.color = color;
        v.position = a - n; vh.AddVert(v);
        v.position = a + n; vh.AddVert(v);
        v.position = b + n; vh.AddVert(v);
        v.position = b - n; vh.AddVert(v);
        vh.AddTriangle(idx, idx + 1, idx + 2);
        vh.AddTriangle(idx, idx + 2, idx + 3);
    }
}
