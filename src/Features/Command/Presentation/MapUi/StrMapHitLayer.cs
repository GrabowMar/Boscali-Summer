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

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Isolated child-Canvas MaskableGraphic over the map viewport (2D Flat & 3D Relief):
// 1. Zoom-invariant hit-testing for Battle Groups, Air Packages, Generals, Frontlines, and Zones via Raycast().
// 2. Per-frame PickLocal caching so RefreshFrame and EventSystem Raycast never scan twice.
// 3. Hover brackets, target snap halos, and live rubber-band offensive arrow / fallback line drawing.
// 4. Immediately yields when UnitControl FireControl or MapPicker is active.
internal sealed class StrMapHitLayer : MaskableGraphic, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    private const string LayerName = "NOAvionics.StrMapHitLayer";
    private const float CounterHitRadiusPx = 15f;
    private const float FrontHitRadiusPx = 11f;
    private const float ZoneHitRadiusPx = 18f;
    private const int MaxFrontPolyPts = 32;

    private struct HitTarget
    {
        public StrMapHitKind Kind;
        public int Id;
        public Vector2 Local;
        public float Radius;
        public bool Friendly;
    }

    private struct FrontSegment
    {
        public int FrontId;
        public Vector2 A;
        public Vector2 B;
    }

    private static StrMapHitLayer instance;
    private static int consumedClickFrame = -1;

    private readonly List<HitTarget> targets = new List<HitTarget>(160);
    private readonly List<FrontSegment> frontSegments = new List<FrontSegment>(256);
    private readonly List<Vector2> polyScratch = new List<Vector2>(MaxFrontPolyPts);

    private DynamicMap boundMap;
    private Transform cachedTerrain;
    private bool activeUi;
    private bool pointerInside;
    private Vector2 hoverLocal;
    private StrMapHitKind hoveredKind;
    private int hoveredId;
    private Vector2 hoveredCenter;
    private float hoveredRadius;
    private int lastTopoRev = -1;
    private int lastCountersRev = -1;
    private int lastProjRev = -1;
    private bool lastProjected;
    private float lastZoom = -1f;
    private Vector2 lastMapPos;
    private Vector2 lastVpSize;
    private byte lastSide;
    private int lastStyleGen = -1;
    private bool meshDirty = true;

    // Single-frame PickLocal cache.
    private int cachedPickFrame = -1;
    private Vector2 cachedPickLocal;
    private bool cachedPickIncludeZones;
    private bool cachedPickHit;
    private StrMapHitKind cachedPickKind;
    private int cachedPickId;
    private HitTarget cachedPickTarget;

    // Pooled non-blocking hover readout pill (2D Flat & 3D Relief).
    private RectTransform hoverTipRoot;
    private AvFrame hoverTipPlate;
    private Image hoverTipRail;
    private TMP_Text hoverTipText;
    private StrMapHitKind lastTipKind;
    private int lastTipId;
    private int lastTipTopoRev = -1;
    private int lastTipCountersRev = -1;
    private int lastTipStyleGen = -1;

    internal static bool ConsumedClickThisFrame => consumedClickFrame == Time.frameCount;
    internal static StrMapHitKind HoveredKind => instance != null ? instance.hoveredKind : StrMapHitKind.None;
    internal static int HoveredId => instance != null ? instance.hoveredId : 0;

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

        instance.boundMap = map;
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
        kind = StrMapHitKind.None;
        id = 0;
        if (instance == null || !instance.activeUi || !instance.isActiveAndEnabled) return false;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy) return false;
        Camera cam = MapUiPointer.UiCamera(instance.canvas);
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(instance.rectTransform, screenPoint, cam, out Vector2 local))
            return false;
        return instance.PickLocalCached(local, includeZones: true, out kind, out id, out _);
    }

    internal static float EstimateMetersPerPixel(DynamicMap map)
    {
        if (map == null || map.mapImage == null) return 60f;
        if (MfdTerrainRelief.IsDrawing)
        {
            float mpp = MfdTerrainRelief.MetresPerViewportPixel();
            if (mpp > 0.01f && float.IsFinite(mpp)) return mpp;

            // Fallback: project a 1 km baseline at the actual viewport focus point (never world 0,0).
            float cx = 0f;
            float cz = 0f;
            if (MfdTerrainRelief.TryFocusPosition(out GlobalPosition focus))
            {
                cx = focus.x;
                cz = focus.z;
            }
            if (CommandOverlayState.MapProjection.TryProject(cx, cz, out float x0, out float y0) &&
                CommandOverlayState.MapProjection.TryProject(cx + 1000f, cz, out float x1, out float y1))
            {
                float d = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                if (d > 0.05f) return 1000f / d;
            }
            return 60f;
        }
        float scale = Mathf.Abs(map.mapImage.transform.localScale.x);
        float factor = map.mapDisplayFactor * Mathf.Max(0.01f, scale);
        return factor > 1e-5f ? 1f / factor : 60f;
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
        // Isolate 60fps hover/rubber-band SetVerticesDirty() from the parent maximizedMapCanvas (overrideSorting=false preserves sibling order).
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

        bool layoutChanged =
            topoRev != lastTopoRev ||
            countersRev != lastCountersRev ||
            projRev != lastProjRev ||
            projected != lastProjected ||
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
            lastSide = side;
            lastStyleGen = styleGen;
            lastZoom = zoom;
            lastMapPos = mapPos;
            lastVpSize = vpSize;
            cachedPickFrame = -1;
            RebuildHitCache(map, side, projected);
            meshDirty = true;
        }

        StrMapHitKind prevKind = hoveredKind;
        int prevId = hoveredId;
        Vector2 prevHover = hoverLocal;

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
                bool wantZones = CommandOverlayState.ActiveStrTool != StrMapTool.None;
                if (PickLocalCached(local, includeZones: wantZones, out StrMapHitKind k, out int id, out HitTarget target))
                {
                    hoveredKind = k;
                    hoveredId = id;
                    hoveredCenter = target.Local;
                    hoveredRadius = target.Radius;
                }
                else
                {
                    hoveredKind = StrMapHitKind.None;
                    hoveredId = 0;
                }
            }
            else
            {
                hoveredKind = StrMapHitKind.None;
                hoveredId = 0;
            }
        }

        bool liveGesture = !UnitControlState.IsFireControlMapActive &&
                           !MapPicker.IsBusy &&
                           (StrCommanderController.IsDragging || CommandOverlayState.ActiveStrTool != StrMapTool.None);
        if (hoveredKind != prevKind || hoveredId != prevId ||
            (liveGesture && (hoverLocal - prevHover).sqrMagnitude > 0.25f) ||
            StrCommanderController.IsDragging)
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
        bool show = hoveredKind != StrMapHitKind.None &&
                    hoveredId > 0 &&
                    !StrCommanderController.IsDragging &&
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
            topoRev != lastTipTopoRev ||
            countersRev != lastTipCountersRev ||
            !hoverTipRoot.gameObject.activeSelf;

        if (textDirty)
        {
            lastTipKind = hoveredKind;
            lastTipId = hoveredId;
            lastTipTopoRev = topoRev;
            lastTipCountersRev = countersRev;

            string text = FormatHoverReadout(side, hoveredKind, hoveredId, out Color accent);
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
        float tx = hoveredCenter.x + 12f;
        float ty = hoveredCenter.y + hoveredRadius + 6f;
        if (tx + size.x > vp.xMax - 8f) tx = hoveredCenter.x - size.x - 12f;
        if (ty + size.y > vp.yMax - 8f) ty = hoveredCenter.y - hoveredRadius - size.y - 6f;
        tx = Mathf.Clamp(tx, vp.xMin + 8f, Mathf.Max(vp.xMin + 8f, vp.xMax - size.x - 8f));
        ty = Mathf.Clamp(ty, vp.yMin + 8f, Mathf.Max(vp.yMin + 8f, vp.yMax - size.y - 8f));
        hoverTipRoot.anchoredPosition = new Vector2(tx, ty);
    }

    private static string FormatHoverReadout(byte side, StrMapHitKind kind, int id, out Color accent)
    {
        accent = AvStyleHost.FuiColor("picked", AvTheme.Picked);
        if (!WarState.Available || id <= 0) return string.Empty;
        WarSnapshotView snap = WarState.ViewerSnapshot;

        switch (kind)
        {
            case StrMapHitKind.Front:
                if (snap.Fronts != null)
                {
                    for (int i = 0; i < snap.Fronts.Count; i++)
                    {
                        WarFrontView f = snap.Fronts[i];
                        if (f.Id != id) continue;
                        accent = f.Posture == WarPosture.Breakthrough ? AvInk.Hostile
                            : f.Posture == WarPosture.Advance ? AvInk.State(AvState.Caution)
                            : AvInk.Friendly;
                        return StrGeneralSeatModel.FrontLabel(in snap, f) + " · " +
                               StrGeneralSeatModel.PostureShort(f.Posture) + " · " +
                               f.GroupCount.ToString(CultureInfo.InvariantCulture) + " GRP";
                    }
                }
                return string.Empty;

            case StrMapHitKind.Group:
                if (snap.Groups != null)
                {
                    for (int i = 0; i < snap.Groups.Length; i++)
                    {
                        WarGroupView g = snap.Groups[i];
                        if (g.Id != id) continue;
                        accent = AvInk.Friendly;
                        string loc = g.FrontId > 0
                            ? "FRONT #" + g.FrontId.ToString(CultureInfo.InvariantCulture)
                            : StrGeneralSeatModel.GroupMissionLabel(g.Mission).ToUpperInvariant();
                        int rdy = Mathf.RoundToInt(Mathf.Clamp01(g.Readiness) * 100f);
                        return g.Name.ToUpperInvariant() + " · " +
                               g.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + g.MaxCount.ToString(CultureInfo.InvariantCulture) +
                               " · " + loc + " · RDY " + rdy.ToString(CultureInfo.InvariantCulture) + "%";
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
                if (snap.Zones != null)
                {
                    for (int i = 0; i < snap.Zones.Count; i++)
                    {
                        WarZoneView z = snap.Zones[i];
                        if (z.Id != id) continue;
                        accent = z.Owner == side ? AvInk.Friendly : z.Owner == 0 ? AvInk.Dim : AvInk.Hostile;
                        string ownerWord = z.Owner == side ? "FRIENDLY" : z.Owner == 0 ? "NEUTRAL" : "HOSTILE";
                        int str = Mathf.RoundToInt(Mathf.Clamp01(z.Strength) * 100f);
                        return z.Name.ToUpperInvariant() + " · " + ownerWord + " " + str.ToString(CultureInfo.InvariantCulture) + "%";
                    }
                }
                return string.Empty;

            default:
                return string.Empty;
        }
    }

    private void RebuildHitCache(DynamicMap map, byte localSide, bool projected)
    {
        targets.Clear();
        frontSegments.Clear();
        if (!WarState.Available || localSide == 0 || map == null || map.mapImage == null) return;

        Matrix4x4 toSurface = rectTransform.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix;
        float factor = map.mapDisplayFactor;
        WarSnapshotView snap = WarState.ViewerSnapshot;

        // 1. Friendly Battle Groups (highest pick priority).
        WarGroupView[] groups = snap.Groups;
        if (groups != null)
        {
            for (int i = 0; i < groups.Length; i++)
            {
                WarGroupView g = groups[i];
                if (g.Side != localSide || g.AliveCount <= 0) continue;
                if (!TryProjectToLocal(g.X, g.Z, projected, factor, in toSurface, out Vector2 pt)) continue;
                targets.Add(new HitTarget
                {
                    Kind = StrMapHitKind.Group,
                    Id = g.Id,
                    Local = pt,
                    Radius = CounterHitRadiusPx,
                    Friendly = true,
                });
            }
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

        // 4. Friendly Frontlines (both anchor pin and polyline segments).
        IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        for (int i = 0; i < fronts.Count; i++)
        {
            WarFrontView f = fronts[i];
            if (f.Side != localSide) continue;
            if (StrCommanderController.TryFrontAnchor(in snap, in f, out float fx, out float fz) &&
                TryProjectToLocal(fx, fz, projected, factor, in toSurface, out Vector2 anchor))
            {
                targets.Add(new HitTarget
                {
                    Kind = StrMapHitKind.Front,
                    Id = f.Id,
                    Local = anchor,
                    Radius = CounterHitRadiusPx,
                    Friendly = true,
                });
            }

            if (f.IsPlayerDrawn && f.ControlPoints != null && f.ControlPoints.Length >= 2)
            {
                AppendFrontSegments(f.Id, f.ControlPoints, projected, factor, in toSurface);
            }
            else
            {
                IReadOnlyList<WarFrontLineView> lines = snap.FrontLines;
                for (int j = 0; j < lines.Count; j++)
                {
                    if (lines[j].ComponentId == f.ComponentId && lines[j].Points != null && lines[j].Points.Length >= 2)
                    {
                        AppendFrontSegments(f.Id, lines[j].Points, projected, factor, in toSurface);
                        break;
                    }
                }
            }
        }

        // 5. Zones (used for Defend/Garrison, AirPackage, DeployGroup, AssignGeneral, Context menu).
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
            });
        }
    }

    private void AppendFrontSegments(
        int frontId,
        WarPoint[] pts,
        bool projected,
        float factor,
        in Matrix4x4 toSurface)
    {
        int stride = pts.Length > MaxFrontPolyPts ? Mathf.Max(1, pts.Length / MaxFrontPolyPts) : 1;
        bool hasPrev = false;
        Vector2 prev = default;
        for (int i = 0; i < pts.Length; i += stride)
        {
            if (!TryProjectToLocal(pts[i].X, pts[i].Z, projected, factor, in toSurface, out Vector2 cur))
            {
                hasPrev = false;
                continue;
            }
            if (hasPrev && (cur - prev).sqrMagnitude >= 4f)
                frontSegments.Add(new FrontSegment { FrontId = frontId, A = prev, B = cur });
            prev = cur;
            hasPrev = true;
        }
        if (stride > 1 && hasPrev &&
            TryProjectToLocal(pts[pts.Length - 1].X, pts[pts.Length - 1].Z, projected, factor, in toSurface, out Vector2 last) &&
            (last - prev).sqrMagnitude >= 4f)
        {
            frontSegments.Add(new FrontSegment { FrontId = frontId, A = prev, B = last });
        }
    }

    private bool PickLocalCached(Vector2 local, bool includeZones, out StrMapHitKind kind, out int id, out HitTarget best)
    {
        int frame = Time.frameCount;
        if (cachedPickFrame == frame &&
            cachedPickIncludeZones == includeZones &&
            (local - cachedPickLocal).sqrMagnitude <= 0.25f)
        {
            kind = cachedPickKind;
            id = cachedPickId;
            best = cachedPickTarget;
            return cachedPickHit;
        }

        bool hit = PickLocal(local, includeZones, out kind, out id, out best);
        cachedPickFrame = frame;
        cachedPickLocal = local;
        cachedPickIncludeZones = includeZones;
        cachedPickHit = hit;
        cachedPickKind = kind;
        cachedPickId = id;
        cachedPickTarget = best;
        return hit;
    }

    private bool PickLocal(Vector2 local, bool includeZones, out StrMapHitKind kind, out int id, out HitTarget best)
    {
        kind = StrMapHitKind.None;
        id = 0;
        best = default;

        // Priority order: Group > AirPackage > General > Front (anchor or segment) > Zone.
        if (PickByKind(local, StrMapHitKind.Group, out best))
        {
            kind = best.Kind;
            id = best.Id;
            return true;
        }
        if (PickByKind(local, StrMapHitKind.AirPackage, out best))
        {
            kind = best.Kind;
            id = best.Id;
            return true;
        }
        if (PickByKind(local, StrMapHitKind.General, out best))
        {
            kind = best.Kind;
            id = best.Id;
            return true;
        }
        if (PickByKind(local, StrMapHitKind.Front, out best))
        {
            kind = best.Kind;
            id = best.Id;
            return true;
        }

        float bestSegSq = FrontHitRadiusPx * FrontHitRadiusPx;
        int hitFrontId = 0;
        Vector2 hitSegPt = default;
        for (int i = 0; i < frontSegments.Count; i++)
        {
            FrontSegment seg = frontSegments[i];
            float dSq = DistPointToSegmentSq(local, seg.A, seg.B, out Vector2 closest);
            if (dSq < bestSegSq)
            {
                bestSegSq = dSq;
                hitFrontId = seg.FrontId;
                hitSegPt = closest;
            }
        }
        if (hitFrontId > 0)
        {
            kind = StrMapHitKind.Front;
            id = hitFrontId;
            best = new HitTarget
            {
                Kind = StrMapHitKind.Front,
                Id = hitFrontId,
                Local = hitSegPt,
                Radius = CounterHitRadiusPx,
                Friendly = true,
            };
            return true;
        }

        if (includeZones && PickByKind(local, StrMapHitKind.Zone, out best))
        {
            kind = best.Kind;
            id = best.Id;
            return true;
        }

        return false;
    }

    private bool PickByKind(Vector2 local, StrMapHitKind wantKind, out HitTarget match)
    {
        match = default;
        float bestSq = float.MaxValue;
        bool found = false;
        for (int i = 0; i < targets.Count; i++)
        {
            HitTarget t = targets[i];
            if (t.Kind != wantKind) continue;
            float dSq = (t.Local - local).sqrMagnitude;
            if (dSq <= t.Radius * t.Radius && dSq < bestSq)
            {
                bestSq = dSq;
                match = t;
                found = true;
            }
        }
        return found;
    }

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

        StrMapTool armed = CommandOverlayState.ActiveStrTool;
        if (armed != StrMapTool.None && StrCommanderController.LocalCanCommand)
            return !StrCommanderController.IsDragTool(armed);

        return PickLocalCached(local, includeZones: false, out _, out _, out _);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;
        if (!activeUi || boundMap == null) return;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy) return;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, eventData.position, eventData.pressEventCamera, out Vector2 local))
            return;

        bool includeZones = CommandOverlayState.ActiveStrTool != StrMapTool.None;
        PickLocalCached(local, includeZones, out StrMapHitKind kind, out int id, out _);

        float wx = 0f;
        float wz = 0f;
        if (StrCommanderController.TryGetWorldAtCursor(boundMap, out GlobalPosition world))
        {
            wx = world.x;
            wz = world.z;
        }

        consumedClickFrame = Time.frameCount;
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        StrCommanderController.HandleMapClick(kind, id, wx, wz, shift);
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
        if (!activeUi || boundMap == null || boundMap.mapImage == null) return;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy) return;

        bool projected = CommandOverlayState.MapProjection.IsActive;
        Matrix4x4 toSurface = rectTransform.worldToLocalMatrix * boundMap.mapImage.transform.localToWorldMatrix;
        float factor = boundMap.mapDisplayFactor;

        // 1. Hover bracket around hovered Battle Group / Air Package / General / Front / Zone.
        if (hoveredKind != StrMapHitKind.None)
        {
            Color32 bracketInk = hoveredKind == StrMapHitKind.Zone
                ? AvInk.State(AvState.Caution).WithAlpha(0.95f)
                : hoveredKind == StrMapHitKind.AirPackage
                    ? AvInk.Select.WithAlpha(0.95f)
                    : AvStyleHost.FuiColor("picked", AvTheme.Picked).WithAlpha(0.95f);
            DrawCornerBrackets(vh, hoveredCenter, hoveredRadius + 2f, 5f, 2f, bracketInk);
        }

        // 2. Live rubber-band drawing for Drag tools (Attack Arrow, Defend Fallback Line / Garrison Snap).
        if (StrCommanderController.IsDragging)
        {
            StrMapTool dragTool = StrCommanderController.DragTool;
            if (dragTool == StrMapTool.Attack)
                DrawRubberBandOffensive(vh, projected, factor, in toSurface);
            else if (dragTool == StrMapTool.Defend)
                DrawRubberBandDefend(vh, projected, factor, in toSurface);
            return;
        }

        // 3. Live cursor reticle when any STR tool is armed over the map.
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

    private void DrawRubberBandDefend(
        VertexHelper vh,
        bool projected,
        float factor,
        in Matrix4x4 toSurface)
    {
        if (!StrCommanderController.IsDefendDragLine)
        {
            int snapZoneId = StrCommanderController.HoverSnapZoneId;
            if (snapZoneId > 0 && WarState.TryGetZone(snapZoneId, out WarZoneView z) &&
                TryProjectToLocal(z.X, z.Z, projected, factor, in toSurface, out Vector2 zp))
            {
                DrawRing(vh, zp, 20f, 2.4f, 20, AvInk.State(AvState.Caution).WithAlpha(0.95f));
                DrawDiamond(vh, zp, 7f, 2f, AvInk.Friendly.WithAlpha(0.95f));
            }
            return;
        }

        IReadOnlyList<WarPoint> pts = StrCommanderController.DragPoints;
        polyScratch.Clear();
        for (int i = 0; i < pts.Count; i++)
        {
            if (TryProjectToLocal(pts[i].X, pts[i].Z, projected, factor, in toSurface, out Vector2 lp))
                polyScratch.Add(lp);
        }
        WarPoint curW = StrCommanderController.DragCurrentWorld;
        if (TryProjectToLocal(curW.X, curW.Z, projected, factor, in toSurface, out Vector2 curP))
        {
            if (polyScratch.Count == 0 || (curP - polyScratch[polyScratch.Count - 1]).sqrMagnitude >= 4f)
                polyScratch.Add(curP);
        }
        if (polyScratch.Count < 2) return;

        Color32 shadow = AvInk.Ground.WithAlpha(0.85f);
        Color32 mainInk = AvInk.State(AvState.Caution).WithAlpha(0.96f);
        Color32 nodeInk = AvStyleHost.FuiColor("picked", AvTheme.Picked).WithAlpha(0.98f);

        for (int i = 0; i < polyScratch.Count - 1; i++)
        {
            Vector2 a = polyScratch[i];
            Vector2 b = polyScratch[i + 1];
            DrawDashedLine(vh, a, b, 10f, 6f, 4.6f, shadow);
            DrawDashedLine(vh, a, b, 10f, 6f, 2.8f, mainInk);
        }

        DrawDiamond(vh, polyScratch[0], 5.5f, 2f, nodeInk);
        DrawDiamond(vh, polyScratch[polyScratch.Count - 1], 5.5f, 2f, nodeInk);
    }

    private void DrawRubberBandOffensive(
        VertexHelper vh,
        bool projected,
        float factor,
        in Matrix4x4 toSurface)
    {
        WarPoint startW = StrCommanderController.DragStartWorld;
        WarPoint endW = StrCommanderController.DragCurrentWorld;

        int snapZoneId = StrCommanderController.HoverSnapZoneId;
        bool snapped = false;
        if (snapZoneId > 0 && WarState.TryGetZone(snapZoneId, out WarZoneView z))
        {
            endW = new WarPoint(z.X, z.Z);
            snapped = true;
        }

        if (!TryProjectToLocal(startW.X, startW.Z, projected, factor, in toSurface, out Vector2 a) ||
            !TryProjectToLocal(endW.X, endW.Z, projected, factor, in toSurface, out Vector2 b))
            return;

        Vector2 delta = b - a;
        float dist = delta.magnitude;
        if (dist < 10f)
        {
            if (snapped) DrawRing(vh, b, 19f, 2.4f, 20, AvInk.Hostile.WithAlpha(0.95f));
            return;
        }

        Vector2 dir = delta / dist;
        Vector2 perp = new Vector2(-dir.y, dir.x);
        float curveLift = Mathf.Clamp(dist * 0.16f, 12f, 52f);
        Vector2 ctrl = (a + b) * 0.5f + perp * curveLift;

        Color32 shadow = AvInk.Ground.WithAlpha(0.85f);
        Color32 fill = snapped ? AvInk.Hostile.WithAlpha(0.95f) : AvInk.State(AvState.Caution).WithAlpha(0.92f);

        const int steps = 14;
        Vector2 prev = a;
        Vector2 lastDir = dir;
        for (int s = 1; s <= steps; s++)
        {
            float t = s / (float)steps;
            float inv = 1f - t;
            Vector2 pt = inv * inv * a + 2f * inv * t * ctrl + t * t * b;
            float shaftW = Mathf.Lerp(5.5f, 8.5f, t);
            DrawLine(vh, prev, pt, shaftW + 2.6f, shadow);
            DrawLine(vh, prev, pt, shaftW, fill);
            Vector2 stepDelta = pt - prev;
            if (stepDelta.sqrMagnitude > 1e-3f) lastDir = stepDelta.normalized;
            prev = pt;
        }

        Vector2 headPerp = new Vector2(-lastDir.y, lastDir.x);
        Vector2 tip = b + lastDir * 4f;
        Vector2 leftWing = b - lastDir * 15f + headPerp * 11f;
        Vector2 rightWing = b - lastDir * 15f - headPerp * 11f;
        AddTri(vh, tip + lastDir * 2f, leftWing + headPerp * 2f - lastDir * 1.5f, rightWing - headPerp * 2f - lastDir * 1.5f, shadow);
        AddTri(vh, tip, leftWing, rightWing, fill);

        if (snapped)
            DrawRing(vh, b, 19f, 2.4f, 20, AvInk.Hostile.WithAlpha(0.95f));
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

    private static float DistPointToSegmentSq(Vector2 p, Vector2 a, Vector2 b, out Vector2 closest)
    {
        Vector2 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        if (lenSq < 1e-4f)
        {
            closest = a;
            return (p - a).sqrMagnitude;
        }
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
        closest = a + ab * t;
        return (p - closest).sqrMagnitude;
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

    private static void DrawDiamond(VertexHelper vh, Vector2 c, float r, float width, Color32 color)
    {
        Vector2 n = c + new Vector2(0f, r);
        Vector2 e = c + new Vector2(r, 0f);
        Vector2 s = c + new Vector2(0f, -r);
        Vector2 w = c + new Vector2(-r, 0f);
        DrawLine(vh, n, e, width, color);
        DrawLine(vh, e, s, width, color);
        DrawLine(vh, s, w, width, color);
        DrawLine(vh, w, n, width, color);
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

    private static void DrawDashedLine(VertexHelper vh, Vector2 a, Vector2 b, float dashLen, float gapLen, float width, Color32 color)
    {
        Vector2 d = b - a;
        float len = d.magnitude;
        if (len < 1f) return;
        Vector2 dir = d / len;
        float pos = 0f;
        while (pos < len)
        {
            float end = Mathf.Min(len, pos + dashLen);
            DrawLine(vh, a + dir * pos, a + dir * end, width, color);
            pos = end + gapLen;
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

    private static void AddTri(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Color32 color)
    {
        int idx = vh.currentVertCount;
        UIVertex v = UIVertex.simpleVert;
        v.color = color;
        v.position = a; vh.AddVert(v);
        v.position = b; vh.AddVert(v);
        v.position = c; vh.AddVert(v);
        vh.AddTriangle(idx, idx + 1, idx + 2);
    }
}
