using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Presentation;

// The war on the map, on three canvases that rebuild on their own:
//   static:   roads, towns, what each side does at a town, attack arrows, the order preview
//             -> on TopologyRevision / PreviewRevision / the picked town / host / projection / debounced zoom.
//   counters: battle groups, air packages, officers
//             -> on CountersRevision (capped at 4 Hz) / selection / projection / zoom.
//   anim:     order pings, battle flares, timed support effects; its object is off while there is nothing to show.
// Who is strong where is the threat map under it (ComMapOverlay). No front line is drawn.
[DefaultExecutionOrder(1002)]
internal sealed class WarMapLayer : MonoBehaviour, ISceneService
{
    private const int StaticQuadCapacity = 14336; // 16-bit mesh indices end at 16,383 quads
    private const int LinkQuadCapacity = 9216; // the rest stays free for what is drawn over the roads
    private const int CountersQuadCapacity = 9216;
    private const int AnimQuadCapacity = 512;
    private const int MaxPolylinePoints = 2048;
    private const int ArrowCurvePoints = 13;
    private const float MaxLinkDashes = 96f;
    private const float CountersMinIntervalSeconds = 0.25f;
    private const float ZoomDebounceSeconds = 0.08f;
    private const float AnimEffectIntervalSeconds = 0.10f;
    private const float PingAnimIntervalSeconds = 0.016f;
    private const float PingDurationSeconds = 0.85f;

    private struct OrderPing
    {
        public float X;
        public float Z;
        public float StartedAt;
        public byte Kind;
    }

    private readonly List<OrderPing> activePings = new List<OrderPing>(16);

    private static readonly Rgba NeutralColor = new Rgba(0.64f, 0.70f, 0.76f, 0.90f);
    private static readonly Rgba FriendlyColor = new Rgba(0.20f, 0.62f, 0.98f, 0.96f);
    private static readonly Rgba HostileColor = new Rgba(0.94f, 0.27f, 0.24f, 0.96f);
    private static readonly Rgba ExtraFactionColor = new Rgba(0.96f, 0.72f, 0.22f, 0.96f);
    private static readonly Rgba ExtraFactionAltColor = new Rgba(0.76f, 0.44f, 0.96f, 0.96f);
    private static readonly Rgba CasingColor = new Rgba(0.03f, 0.05f, 0.08f, 0.90f);
    private static readonly Rgba CoreColor = new Rgba(0.96f, 0.98f, 1.00f, 0.94f);
    private static readonly Rgba AttackCoreColor = new Rgba(1.00f, 0.95f, 0.78f, 0.98f);
    private static readonly Rgba AssaultColor = new Rgba(1.00f, 0.62f, 0.22f, 0.98f);
    private static readonly Rgba ContestedLinkColor = new Rgba(0.92f, 0.80f, 0.52f, 0.34f);
    private static readonly Rgba NeutralLinkColor = new Rgba(0.62f, 0.70f, 0.78f, 0.22f);
    private static readonly Rgba InterdictedLinkColor = new Rgba(0.94f, 0.66f, 0.22f, 0.58f);
    private static readonly Rgba CutLinkColor = new Rgba(0.96f, 0.30f, 0.20f, 0.72f);
    private static readonly Rgba CutOffZoneColor = new Rgba(1.00f, 0.38f, 0.20f, 0.94f);
    private static readonly Rgba BuildUpBarColor = new Rgba(0.96f, 0.78f, 0.28f, 0.96f);
    private static readonly Rgba ReadyGoodColor = new Rgba(0.30f, 0.90f, 0.52f, 0.96f);
    private static readonly Rgba ReadyLowColor = new Rgba(0.95f, 0.30f, 0.25f, 0.96f);
    private static readonly Rgba PreviewColor = new Rgba(0.55f, 0.94f, 1.00f, 0.92f);
    private static readonly Rgba PreviewWarnColor = new Rgba(1.00f, 0.74f, 0.26f, 0.94f);
    private static readonly Rgba AirVectorColor = new Rgba(0.42f, 0.88f, 1.00f, 0.78f);
    private static readonly Rgba CyberCyanColor = new Rgba(0.18f, 0.92f, 1.00f, 0.92f);
    private static readonly Rgba SofGreenColor = new Rgba(0.32f, 0.96f, 0.58f, 0.92f);
    private static readonly Rgba TrenchColor = new Rgba(0.88f, 0.80f, 0.56f, 0.88f);

    private readonly Dictionary<int, int> zoneIndexById = new Dictionary<int, int>(64);
    private readonly HashSet<int> jammedZoneIds = new HashSet<int>();

    private readonly float[] polyX = new float[MaxPolylinePoints], polyY = new float[MaxPolylinePoints];
    private readonly float[] normX = new float[MaxPolylinePoints], normY = new float[MaxPolylinePoints];
    private readonly float[] arrowX = new float[ArrowCurvePoints], arrowY = new float[ArrowCurvePoints];

    private readonly CounterStack counters = new CounterStack();
    private readonly WarMapPins planPins = new WarMapPins();

    private RectTransform mapRoot;
    private RectTransform staticLayer;
    private RectTransform countersLayer;
    private RectTransform animLayer;
    private AvVector staticVector;
    private AvVector countersVector;
    private AvVector animVector;

    private bool wasVisible, lastProjected, animWasNonEmpty;
    private bool lastLayerEnabled = true, lastShowOperation = true, lastShowSorties = true;
    private byte lastReliefMode;

    private int lastTopoRev = -1;
    private int lastCountersRev = -1;
    private int lastPreviewRevision = -1;
    private int lastProjectionRevision = -1;
    private int lastHostsRevision = -1;
    private int lastSelectedZoneId;
    private int selectionDirtyCount, lastSelectionDirtyCount;

    private bool useSurface;
    private Matrix4x4 imageToSurface = Matrix4x4.identity;
    private float lastScreenScale = -1f, lastFactor = -1f;
    private float zoomPendingAt = -1f;
    private float nextCountersRebuildAt;
    private float nextAnimRebuildAt;
    private FactionHQ lastHq;

    private void OnEnable()
    {
        CommandOverlayState.StrSelectionChanged += HandleSelectionChanged;
        CommandOverlayState.CommanderModeChanged += HandleSelectionChanged;
        CommandOverlayState.WarLayersChanged += HandleSelectionChanged;
        CommandOverlayState.OrderPingRequested += HandleOrderPing;
    }

    private void OnDisable()
    {
        CommandOverlayState.StrSelectionChanged -= HandleSelectionChanged;
        CommandOverlayState.CommanderModeChanged -= HandleSelectionChanged;
        CommandOverlayState.WarLayersChanged -= HandleSelectionChanged;
        CommandOverlayState.OrderPingRequested -= HandleOrderPing;
    }

    private void HandleSelectionChanged() => selectionDirtyCount++;

    private void HandleOrderPing(float worldX, float worldZ, byte kind)
    {
        if (!float.IsFinite(worldX) || !float.IsFinite(worldZ)) return;
        if (activePings.Count >= 16) activePings.RemoveAt(0);
        activePings.Add(new OrderPing { X = worldX, Z = worldZ, StartedAt = Time.unscaledTime, Kind = kind });
        nextAnimRebuildAt = 0f;
    }

    public void ResetForScene()
    {
        planPins.Dispose();
        if (mapRoot != null) Destroy(mapRoot.gameObject);
        mapRoot = null;
        staticLayer = countersLayer = animLayer = null;
        staticVector = countersVector = animVector = null;
        wasVisible = lastProjected = animWasNonEmpty = useSurface = false;
        imageToSurface = Matrix4x4.identity;
        lastLayerEnabled = lastShowOperation = lastShowSorties = true;
        lastReliefMode = 0;
        lastTopoRev = lastCountersRev = lastPreviewRevision = lastProjectionRevision = lastHostsRevision = -1;
        lastSelectedZoneId = 0;
        selectionDirtyCount = lastSelectionDirtyCount = 0;
        activePings.Clear();
        lastScreenScale = lastFactor = -1f;
        zoomPendingAt = -1f;
        nextCountersRebuildAt = nextAnimRebuildAt = 0f;
        lastHq = null;
        zoneIndexById.Clear();
    }

    private void OnDestroy() => ResetForScene();

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        if (!WarState.Available) { HideLayer(); return; }

        float now = Time.unscaledTime;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null || !DynamicMap.mapMaximized) { HideLayer(); return; }
        if (mapRoot == null && !EnsureLayer(map)) return;
        AvBind.Active(mapRoot, true);

        bool projected = CommandOverlayState.MapProjection.IsActive;
        RectTransform targetHost = CommandOverlayState.MapProjection.TheaterVectorHost;
        if (targetHost == null) targetHost = map.mapImage.transform as RectTransform;
        bool onMapImage = targetHost == (map.mapImage.transform as RectTransform);
        int hostsRev = CommandOverlayState.MapProjection.HostsRevision;
        bool hostChanged = mapRoot.parent != targetHost || hostsRev != lastHostsRevision;
        if (hostChanged && targetHost != null)
        {
            AttachToHost(targetHost, onMapImage);
            lastHostsRevision = hostsRev;
        }
        // On the flat map only the threat map lies under it.
        AvBind.SiblingAtMost(mapRoot, onMapImage ? 1 : 0);
        useSurface = !onMapImage;
        imageToSurface = useSurface
            ? mapRoot.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix
            : Matrix4x4.identity;

        int projRev = projected ? CommandOverlayState.MapProjection.Revision : 0;
        float factor = map.mapDisplayFactor;
        float screenScale = Mathf.Abs(mapRoot.lossyScale.x);
        if (!float.IsFinite(screenScale) || screenScale < 0.001f || (!projected && (!float.IsFinite(factor) || factor <= 1e-6f)))
        {
            HideLayer();
            return;
        }

        int topoRev = WarState.TopologyRevision;
        int countersRev = WarState.CountersRevision;
        int previewRev = WarState.PreviewRevision;
        int selectedZoneId = CommandOverlayState.SelectedZoneId;
        FactionHQ hq = map.HQ;
        byte localSide = ResolveLocalSide(hq);

        bool layerEnabled = CommandOverlayState.WarLayerEnabled;
        bool showOperation = layerEnabled && CommandOverlayState.WarLayerOperation;
        bool showSorties = layerEnabled && CommandOverlayState.WarLayerSorties;
        byte reliefMode = projected ? CommandOverlayState.MapProjection.ReliefMode : (byte)0;
        bool opsLensQuiet = projected && reliefMode == 2;

        // Debounced zoom detection (> 3% scale delta after 80ms) prevents 2D flat-map continuous wheel rebuild storms.
        bool zoomDirty = false;
        if (lastScreenScale < 0f || lastFactor < 0f || Mathf.Abs(factor - lastFactor) > 1e-6f)
        {
            zoomDirty = true;
            zoomPendingAt = -1f;
        }
        else if (!projected)
        {
            float relDelta = Mathf.Abs(screenScale - lastScreenScale) / Mathf.Max(0.001f, lastScreenScale);
            if (relDelta > 0.03f)
            {
                if (zoomPendingAt < 0f) zoomPendingAt = now + ZoomDebounceSeconds;
                if (now >= zoomPendingAt || relDelta > 0.18f)
                {
                    zoomDirty = true;
                    zoomPendingAt = -1f;
                }
            }
            else
            {
                zoomPendingAt = -1f;
            }
        }
        else if (Mathf.Abs(screenScale - lastScreenScale) > 1e-3f)
        {
            zoomDirty = true;
        }

        bool sharedViewDirty = !wasVisible || hostChanged || projected != lastProjected ||
                               projRev != lastProjectionRevision || hq != lastHq || zoomDirty ||
                               reliefMode != lastReliefMode ||
                               layerEnabled != lastLayerEnabled || showOperation != lastShowOperation || showSorties != lastShowSorties;

        bool staticDirty = sharedViewDirty ||
                           topoRev != lastTopoRev ||
                           previewRev != lastPreviewRevision ||
                           selectedZoneId != lastSelectedZoneId;

        bool selectionDirty = selectionDirtyCount != lastSelectionDirtyCount;
        bool countersRevDirty = countersRev != lastCountersRev;
        bool countersDirty = sharedViewDirty || selectionDirty ||
                             (countersRevDirty && now >= nextCountersRebuildAt);

        RectTransform viewport = map.mapBackground != null ? map.mapBackground.rectTransform : null;

        bool snapshotLoaded = false;
        WarSnapshotView snapshot = default;

        if (staticDirty || countersDirty)
        {
            snapshot = WarState.ViewerSnapshot;
            snapshotLoaded = true;
            RebuildZoneLookup(in snapshot);

            wasVisible = true;
            lastProjected = projected;
            lastProjectionRevision = projRev;
            lastHq = hq;
            lastReliefMode = reliefMode;
            lastLayerEnabled = layerEnabled;
            lastShowOperation = showOperation;
            lastShowSorties = showSorties;
            if (zoomDirty || lastScreenScale < 0f)
            {
                lastScreenScale = screenScale;
                lastFactor = factor;
            }
        }

        float effectiveScale = lastScreenScale > 0f ? lastScreenScale : screenScale;
        float effectiveFactor = lastFactor > 0f ? lastFactor : factor;
        float px = 1f / effectiveScale;

        // Canvas 1: roads, towns, objectives and attacks.
        if (staticDirty)
        {
            lastTopoRev = topoRev;
            lastPreviewRevision = previewRev;
            lastSelectedZoneId = selectedZoneId;
            RebuildStatic(in snapshot, WarState.ActivePreview, localSide, layerEnabled && !opsLensQuiet && showOperation, projected, effectiveFactor, px);
        }

        // Canvas 2: Dynamic counters (Battle Groups, Air Formations, Generals) — updates on CountersRevision (4 Hz cap) or immediate on selection/camera.
        if (countersDirty)
        {
            lastCountersRev = countersRev;
            lastSelectionDirtyCount = selectionDirtyCount;
            if (countersRevDirty) nextCountersRebuildAt = now + CountersMinIntervalSeconds;
            RebuildCounters(in snapshot, localSide, layerEnabled && !opsLensQuiet, showOperation, showSorties, projected, effectiveFactor, px);
        }

        // Resource markers refresh (TopologyRevision-gated internally in WarMapPins).
        planPins.Refresh(map, viewport, projected, localSide, CommandOverlayState.IndustryVisible);

        // Canvas 3: Ephemeral animations ONLY (pings, flares, active timed OPS effects). Disables when idle -> 0.00 ms!
        bool needAnimCheck = activePings.Count > 0 || staticDirty || now >= nextAnimRebuildAt;
        if (needAnimCheck)
        {
            if (!snapshotLoaded) snapshot = WarState.ViewerSnapshot;
            bool anyAnim = HasActiveAnims(in snapshot, layerEnabled, showSorties);
            if (anyAnim)
            {
                AvBind.Active(animLayer, true);
                if (now >= nextAnimRebuildAt || staticDirty)
                {
                    nextAnimRebuildAt = now + (activePings.Count > 0 ? PingAnimIntervalSeconds : AnimEffectIntervalSeconds);
                    if (!snapshotLoaded) RebuildZoneLookup(in snapshot);
                    RebuildAnim(in snapshot, localSide, layerEnabled, showSorties, projected, effectiveFactor, px, now);
                }
            }
            else
            {
                if (animWasNonEmpty && animVector != null)
                {
                    animVector.Buffer.Clear();
                    animVector.Commit();
                    animWasNonEmpty = false;
                }
                AvBind.Active(animLayer, false);
                nextAnimRebuildAt = now + 0.50f;
            }
        }
    }

    private void RebuildZoneLookup(in WarSnapshotView snapshot)
    {
        zoneIndexById.Clear();
        IReadOnlyList<WarZoneView> zones = snapshot.Zones;
        if (zones != null)
        {
            for (int i = 0; i < zones.Count; i++)
                zoneIndexById[zones[i].Id] = i;
        }
    }

    private bool HasActiveAnims(in WarSnapshotView snapshot, bool layerEnabled, bool showSorties)
    {
        if (activePings.Count > 0) return true;
        if (!layerEnabled || !showSorties) return false;
        float gt = snapshot.GameTime;
        if (snapshot.BattleFlares != null)
        {
            for (int i = 0; i < snapshot.BattleFlares.Count; i++)
                if (snapshot.BattleFlares[i].UntilGameTime > gt) return true;
        }
        if (snapshot.Effects != null)
        {
            for (int i = 0; i < snapshot.Effects.Count; i++)
                if (snapshot.Effects[i].TargetKind == WarEffectTargetKind.Zone && snapshot.Effects[i].UntilGameTime > gt)
                    return true;
        }
        return false;
    }

    private void HideLayer()
    {
        wasVisible = false;
        planPins.Hide();
        AvBind.Active(mapRoot, false);
    }

    private bool EnsureLayer(DynamicMap map)
    {
        if (map == null || map.mapImage == null) return false;
        var rootGo = new GameObject("Boscali War Map Layer", typeof(RectTransform));
        mapRoot = (RectTransform)rootGo.transform;
        RectTransform host = CommandOverlayState.MapProjection.TheaterVectorHost;
        if (host == null) host = map.mapImage.transform as RectTransform;
        AttachToHost(host, host == (map.mapImage.transform as RectTransform));
        lastHostsRevision = CommandOverlayState.MapProjection.HostsRevision;
        CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        staticLayer = CreateCanvasSubLayer(mapRoot, "WarStaticCanvas");
        staticVector = AvVector.Create(staticLayer, "WarStaticInk", StaticQuadCapacity);
        staticVector.raycastTarget = false;
        staticVector.rectTransform.pivot = new Vector2(0.5f, 0.5f);

        countersLayer = CreateCanvasSubLayer(mapRoot, "WarCountersCanvas");
        countersVector = AvVector.Create(countersLayer, "WarCountersInk", CountersQuadCapacity);
        countersVector.raycastTarget = false;
        countersVector.rectTransform.pivot = new Vector2(0.5f, 0.5f);

        animLayer = CreateCanvasSubLayer(mapRoot, "WarAnimCanvas");
        animVector = AvVector.Create(animLayer, "WarAnimInk", AnimQuadCapacity);
        animVector.raycastTarget = false;
        animVector.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        animWasNonEmpty = false;
        AvBind.Active(animLayer, false);
        return true;
    }

    private static RectTransform CreateCanvasSubLayer(RectTransform parent, string name)
    {
        RectTransform rt = AvLay.Child(parent, name);
        AvLay.Fill(rt);
        rt.pivot = new Vector2(0.5f, 0.5f);
        AvLay.Nest(rt, interactive: false);
        return rt;
    }

    private void AttachToHost(Transform hostTransform, bool onMapImage)
    {
        mapRoot.SetParent(hostTransform, false);
        if (onMapImage)
        {
            mapRoot.anchorMin = mapRoot.anchorMax = mapRoot.pivot = new Vector2(0.5f, 0.5f);
            mapRoot.sizeDelta = mapRoot.anchoredPosition = Vector2.zero;
        }
        else
        {
            AvLay.Fill(mapRoot);
            mapRoot.pivot = new Vector2(0.5f, 0.5f);
        }
        mapRoot.localScale = Vector3.one;
        mapRoot.localPosition = Vector3.zero;
    }

    private void RebuildStatic(
        in WarSnapshotView snapshot, WarOrderPreview preview, byte localSide,
        bool shown, bool projected, float factor, float px)
    {
        if (staticVector == null) return;
        AvQuadBuffer buf = staticVector.Buffer;
        buf.Clear();
        if (shown)
        {
            IReadOnlyList<WarZoneView> zones = snapshot.Zones;
            DrawLinks(buf, zones, snapshot.Links, projected, factor, px, localSide);
            DrawOffensives(buf, in snapshot, projected, factor, px, localSide);
            DrawZones(buf, zones, projected, factor, px, localSide);
            DrawObjectives(buf, in snapshot, projected, factor, px, localSide);
            DrawOrderPreview(buf, in snapshot, zones, in preview, projected, factor, px, localSide);
        }
        staticVector.Commit();
    }

    private void RebuildCounters(
        in WarSnapshotView snapshot, byte localSide,
        bool layerEnabled, bool showOperation, bool showSorties,
        bool projected, float factor, float px)
    {
        if (countersVector == null) return;
        AvQuadBuffer buf = countersVector.Buffer;
        buf.Clear();

        if (layerEnabled)
        {
            if (showOperation)
            {
                DrawGroups(buf, snapshot.Groups, snapshot.Zones, projected, factor, px, localSide);
                DrawGenerals(buf, snapshot.Generals, snapshot.SpottedGenerals, snapshot.Zones, projected, factor, px, localSide);
            }
            if (showSorties)
            {
                DrawAirPackages(buf, snapshot.AirPackages, projected, factor, px, localSide);
            }
        }
        countersVector.Commit();
    }

    private void RebuildAnim(
        in WarSnapshotView snapshot, byte localSide,
        bool layerEnabled, bool showSorties,
        bool projected, float factor, float px, float now)
    {
        if (animVector == null) return;
        AvQuadBuffer buf = animVector.Buffer;
        buf.Clear();

        if (layerEnabled && showSorties)
        {
            DrawActiveEffects(buf, snapshot.Effects, snapshot.Zones, snapshot.GameTime, localSide, projected, factor, px, now);
            DrawBattleFlares(buf, snapshot.BattleFlares, snapshot.GameTime, projected, factor, px, localSide, now);
        }
        DrawOrderPings(buf, projected, factor, px, now);

        bool hasQuads = buf.Count > 0;
        if (hasQuads || animWasNonEmpty)
        {
            animVector.Commit();
            animWasNonEmpty = hasQuads;
        }
    }

    private void DrawLinks(AvQuadBuffer buf, IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links, bool projected, float factor, float px, byte localSide)
    {
        float minStepSq = (3.5f * px) * (3.5f * px);
        for (int i = 0; i < links.Count && buf.Count < LinkQuadCapacity; i++)
        {
            WarLinkView link = links[i];
            // Sea routes show on the Logistics tab (1) only: on the tactical map their dashes read as stray lines.
            if (link.IsSeaOrAirFallback && lastReliefMode != 1) continue;
            bool hasA = zoneIndexById.TryGetValue(link.ZoneA, out int idxA), hasB = zoneIndexById.TryGetValue(link.ZoneB, out int idxB);
            float flow = Mathf.Clamp01(link.SupplyFlow);
            bool interdicted = flow <= 0.30f;

            Rgba color = interdicted ? (flow <= 0.05f ? CutLinkColor : InterdictedLinkColor)
                : link.IsContested ? ContestedLinkColor
                : (hasA && hasB && zones[idxA].Owner != 0 && zones[idxA].Owner == zones[idxB].Owner)
                    ? MixRgb(NeutralLinkColor, SideColor(zones[idxA].Owner, localSide), 0.58f).WithAlpha(0.22f + 0.28f * flow)
                    : NeutralLinkColor.WithAlpha(0.16f + 0.16f * flow);
            if (link.IsSeaOrAirFallback) color = color.WithAlpha(color.A * 0.85f);

            float width = interdicted ? 1.1f * px : (link.IsSeaOrAirFallback ? 0.90f + 1.6f * flow : 1.05f + 2.35f * flow) * px;
            int count = BuildLinkPolyline(in link, hasA, hasB, zones, idxA, idxB, projected, factor, minStepSq);
            if (count < 2) continue;

            if (interdicted || link.IsSeaOrAirFallback)
            {
                DrawDashedPolyline(buf, count, (interdicted ? 4.2f : 6f) * px, (interdicted ? 5.8f : 5f) * px, width, color);
                continue;
            }
            for (int p = 0; p + 1 < count; p++) AvStrokes.Line(buf, polyX[p], polyY[p], polyX[p + 1], polyY[p + 1], width, color);
        }
    }

    private void DrawDashedPolyline(AvQuadBuffer buf, int count, float dash, float gap, float width, Rgba color)
    {
        float length = 0f;
        for (int p = 0; p + 1 < count; p++) length += SegmentLength(p);
        float stretch = Mathf.Max(1f, length / (MaxLinkDashes * (dash + gap))), along = 0f;
        for (int p = 0; p + 1 < count; p++)
        {
            AvStrokes.DashedLine(buf, polyX[p], polyY[p], polyX[p + 1], polyY[p + 1], dash * stretch, gap * stretch, width, color, along);
            along += SegmentLength(p);
        }
    }

    private float SegmentLength(int p) =>
        Vector2.Distance(new Vector2(polyX[p], polyY[p]), new Vector2(polyX[p + 1], polyY[p + 1]));

    private int BuildLinkPolyline(in WarLinkView link, bool hasA, bool hasB, IReadOnlyList<WarZoneView> zones, int idxA, int idxB, bool projected, float factor, float minStepSq)
    {
        if (link.RoadPath != null && link.RoadPath.Length >= 2) return ProjectPolyline(link.RoadPath, projected, factor, minStepSq);
        if (!hasA || !hasB) return 0;
        if (!TryProject(projected, factor, zones[idxA].X, zones[idxA].Z, out float ax, out float ay) ||
            !TryProject(projected, factor, zones[idxB].X, zones[idxB].Z, out float bx, out float by)) return 0;
        polyX[0] = ax; polyY[0] = ay; polyX[1] = bx; polyY[1] = by;
        return 2;
    }

    private int ProjectPolyline(WarPoint[] points, bool projected, float factor, float minStepSq)
    {
        if (points == null) return 0;
        int count = 0;
        for (int i = 0; i < points.Length && count < MaxPolylinePoints; i++)
        {
            if (!TryProject(projected, factor, points[i].X, points[i].Z, out float x, out float y)) continue;
            if (count > 0 && i < points.Length - 1)
            {
                float dx = x - polyX[count - 1], dy = y - polyY[count - 1];
                if (dx * dx + dy * dy < minStepSq) continue;
            }
            polyX[count] = x;
            polyY[count++] = y;
        }
        return count;
    }

    private void ComputeJointNormals(int count)
    {
        for (int i = 0; i < count; i++)
        {
            float inX = 0f, inY = 0f, outX = 0f, outY = 0f;
            if (i > 0) { float dx = polyX[i] - polyX[i - 1], dy = polyY[i] - polyY[i - 1], len = Mathf.Sqrt(dx * dx + dy * dy); if (len > 1e-5f) { inX = dx / len; inY = dy / len; } }
            if (i + 1 < count) { float dx = polyX[i + 1] - polyX[i], dy = polyY[i + 1] - polyY[i], len = Mathf.Sqrt(dx * dx + dy * dy); if (len > 1e-5f) { outX = dx / len; outY = dy / len; } }
            float tx = inX + outX, ty = inY + outY, tLen = Mathf.Sqrt(tx * tx + ty * ty);
            if (tLen < 1e-5f) { tx = outX != 0f || outY != 0f ? outX : inX; ty = outX != 0f || outY != 0f ? outY : inY; tLen = Mathf.Sqrt(tx * tx + ty * ty); }
            float nx = tLen > 1e-5f ? -ty / tLen : 0f, ny = tLen > 1e-5f ? tx / tLen : 1f;
            float legX = outX != 0f || outY != 0f ? outX : inX, legY = outX != 0f || outY != 0f ? outY : inY;
            float miter = 1f / Mathf.Max(0.55f, Mathf.Abs(nx * -legY + ny * legX));
            normX[i] = nx * miter;
            normY[i] = ny * miter;
        }
    }

    private void EmitRibbon(AvQuadBuffer buf, int count, float centerOffset, float halfWidth, Rgba color)
    {
        float r0 = centerOffset - halfWidth, r1 = centerOffset + halfWidth;
        for (int i = 0; i + 1 < count; i++)
            if (!buf.Add(polyX[i] + normX[i] * r0, polyY[i] + normY[i] * r0, polyX[i + 1] + normX[i + 1] * r0, polyY[i + 1] + normY[i + 1] * r0,
                    polyX[i + 1] + normX[i + 1] * r1, polyY[i + 1] + normY[i + 1] * r1, polyX[i] + normX[i] * r1, polyY[i] + normY[i] * r1, color, color, color, color))
                return;
    }

    private void DrawZones(AvQuadBuffer buf, IReadOnlyList<WarZoneView> zones, bool projected, float factor, float px, byte localSide)
    {
        Rgba halo = CasingColor.WithAlpha(0.82f);
        for (int i = 0; i < zones.Count && !buf.Overflowed; i++)
        {
            WarZoneView zone = zones[i];
            if (!TryProject(projected, factor, zone.X, zone.Z, out float cx, out float cy)) continue;
            Rgba color = SideColor(zone.Owner, localSide);
            float w = 1.75f * px, hw = w + 1.1f * px;
            switch (zone.Kind)
            {
                case WarZoneKind.Airbase: AvStrokes.Ring(buf, cx, cy, 11f * px, 16, hw, halo); AvStrokes.Ring(buf, cx, cy, 11f * px, 16, w, color); break;
                case WarZoneKind.Town: DrawRectOutline(buf, cx, cy, 6.5f * px, 6.5f * px, hw, halo); DrawRectOutline(buf, cx, cy, 6.5f * px, 6.5f * px, w, color); break;
                case WarZoneKind.Factory: AvStrokes.Ring(buf, cx, cy, 7.5f * px, 6, hw, halo); AvStrokes.Ring(buf, cx, cy, 7.5f * px, 6, w, color); break;
                case WarZoneKind.Port:
                    AvStrokes.Diamond(buf, cx, cy, 8f * px, hw, halo); AvStrokes.Line(buf, cx - 5f * px, cy - 9.5f * px, cx + 5f * px, cy - 9.5f * px, hw, halo);
                    AvStrokes.Diamond(buf, cx, cy, 8f * px, w, color); AvStrokes.Line(buf, cx - 5f * px, cy - 9.5f * px, cx + 5f * px, cy - 9.5f * px, w, color);
                    break;
                default: AvStrokes.DashedRing(buf, cx, cy, 8.5f * px, 8, 0.6f, hw, halo); AvStrokes.DashedRing(buf, cx, cy, 8.5f * px, 8, 0.6f, w, color); break;
            }
            bool contested = zone.CandidateOwner != zone.Owner && zone.CaptureHoldSeconds > 0f;
            if (contested) AvStrokes.DashedRing(buf, cx, cy, (zone.Kind == WarZoneKind.Airbase ? 14.5f : 11.5f) * px, 10, 0.55f, 1.5f * px, SideColor(zone.CandidateOwner, localSide).WithAlpha(0.92f));
            if (zone.Owner != 0 && zone.Supply <= 0.05f) AvStrokes.DashedRing(buf, cx, cy, ((zone.Kind == WarZoneKind.Airbase ? 14.5f : 11.5f) + (contested ? 2.6f : 0f)) * px, 10, 0.50f, 1.7f * px, CutOffZoneColor);
        }
    }

    // The shape says what our side does at a town (shield: hold it, crosshair: take it), the colour or stroke how it stands.
    // A quiet town gets nothing.
    private void DrawObjectives(AvQuadBuffer buf, in WarSnapshotView snapshot, bool projected, float factor, float px, byte localSide)
    {
        if (localSide == 0) return;
        for (int i = 0; i < snapshot.Objectives.Count && !buf.Overflowed; i++)
        {
            WarObjectiveView o = snapshot.Objectives[i];
            if (o.Side != localSide || !zoneIndexById.TryGetValue(o.ZoneId, out int zi) ||
                !TryProject(projected, factor, snapshot.Zones[zi].X, snapshot.Zones[zi].Z, out float cx, out float cy)) continue;
            switch (WarObjectiveStatus.Read(in snapshot, in o, out _))
            {
                case WarObjectiveState.UnderAttack: DrawShield(buf, cx, cy, px, 3.0f, ReadyLowColor); break;
                case WarObjectiveState.Threatened: DrawShield(buf, cx, cy, px, 2.2f, BuildUpBarColor); break;
                case WarObjectiveState.Holding when o.Directive.Intent == WarIntent.Hold: DrawShield(buf, cx, cy, px, 1.5f, FriendlyColor); break;
                case WarObjectiveState.Withdrawing:
                    for (int k = 0; k < 2; k++)
                    {
                        AvStrokes.Chevron(buf, cx, cy - (17f + 6f * k) * px, 13f * px, -90f, 4.2f * px, CasingColor);
                        AvStrokes.Chevron(buf, cx, cy - (17f + 6f * k) * px, 13f * px, -90f, 2.2f * px, BuildUpBarColor);
                    }
                    break;
                case WarObjectiveState.Attacking: DrawReticle(buf, cx, cy, px, 2.6f, AttackCoreColor, dashed: false); break;
                case WarObjectiveState.Preparing: DrawReticle(buf, cx, cy, px, 1.6f, AttackCoreColor, dashed: false); break;
                case WarObjectiveState.Planned: DrawReticle(buf, cx, cy, px, 1.6f, AttackCoreColor.WithAlpha(0.80f), dashed: true); break;
            }
            if (o.Directive.Priority != WarPriority.Main) continue;
            DrawStar(buf, cx + 20f * px, cy + 18f * px, 9f * px, CasingColor);
            DrawStar(buf, cx + 20f * px, cy + 18f * px, 7f * px, BuildUpBarColor);
        }
        if (lastSelectedZoneId != 0 && zoneIndexById.TryGetValue(lastSelectedZoneId, out int picked) &&
            TryProject(projected, factor, snapshot.Zones[picked].X, snapshot.Zones[picked].Z, out float px0, out float py0))
            AvStrokes.Ring(buf, px0, py0, 27f * px, 28, 1.5f * px, AvTheme.Picked.ToRgba());
    }

    private static void DrawShield(AvQuadBuffer buf, float cx, float cy, float px, float width, Rgba ink)
    {
        Trace(width + 2.2f, CasingColor);
        Trace(width, ink);
        void Trace(float w, Rgba color)
        {
            float s = 16f * px, top = cy + 0.92f * s, low = cy - 0.25f * s, tip = cy - 1.3f * s;
            AvStrokes.Line(buf, cx - s, top, cx + s, top, w * px, color);
            AvStrokes.Line(buf, cx + s, top, cx + s, low, w * px, color);
            AvStrokes.Line(buf, cx + s, low, cx, tip, w * px, color);
            AvStrokes.Line(buf, cx, tip, cx - s, low, w * px, color);
            AvStrokes.Line(buf, cx - s, low, cx - s, top, w * px, color);
        }
    }

    private static void DrawReticle(AvQuadBuffer buf, float cx, float cy, float px, float width, Rgba ink, bool dashed)
    {
        Trace(width + 2.2f, CasingColor.WithAlpha(CasingColor.A * ink.A));
        Trace(width, ink);
        void Trace(float w, Rgba color)
        {
            float r = 16f * px, near = 11.5f * px, far = 22f * px;
            if (dashed) AvStrokes.DashedRing(buf, cx, cy, r, 12, 0.6f, w * px, color);
            else AvStrokes.Ring(buf, cx, cy, r, 28, w * px, color);
            AvStrokes.Line(buf, cx, cy + near, cx, cy + far, w * px, color);
            AvStrokes.Line(buf, cx, cy - near, cx, cy - far, w * px, color);
            AvStrokes.Line(buf, cx + near, cy, cx + far, cy, w * px, color);
            AvStrokes.Line(buf, cx - near, cy, cx - far, cy, w * px, color);
        }
    }

    // Canvas 2: NATO APP-6 Battle Group counters (FOW-safe via ViewerSnapshot + IsSpottedBy double-check).
    // Counters that would cover each other are drawn as one with the number of groups on it.
    private void DrawGroups(
        AvQuadBuffer buf, IReadOnlyList<WarGroupView> groups, IReadOnlyList<WarZoneView> zones,
        bool projected, float factor, float px, byte localSide)
    {
        if (groups == null || groups.Count == 0) return;
        counters.Begin(CounterStack.GapPx * px);
        for (int i = 0; i < groups.Count; i++)
        {
            WarGroupView g = groups[i];
            if (g.AliveCount <= 0) continue;
            if (localSide != 0 && g.Side != localSide && !g.IsSpottedBy(localSide)) continue;

            float wx = g.X, wz = g.Z;
            if (Mathf.Abs(wx) < 0.01f && Mathf.Abs(wz) < 0.01f)
            {
                if (!zoneIndexById.TryGetValue(g.TargetZoneId, out int zi)) continue;
                wx = zones[zi].X;
                wz = zones[zi].Z;
            }
            if (TryProject(projected, factor, wx, wz, out float cx, out float cy)) counters.Add(i, g.Side, cx, cy);
        }

        for (int i = 0; i < counters.Count && !buf.Overflowed; i++)
        {
            WarGroupView g = groups[counters[i].Item];
            if (g.Side != localSide || !g.HasDestination || !CommandOverlayState.IsGroupSelected(g.Id) ||
                !TryProject(projected, factor, g.DestX, g.DestZ, out float tx, out float ty)) continue;
            CounterStack.Counter shown = counters[counters[i].Head];
            DrawCappedDash(buf, shown.X, shown.Y, tx, ty, 5f * px, 4f * px, 1.1f * px, AvTheme.Picked.ToRgba().WithAlpha(0.80f));
            AvStrokes.Ring(buf, tx, ty, 4.5f * px, 12, 1.2f * px, AvTheme.Picked.ToRgba());
        }
        for (int i = 0; i < counters.Count && !buf.Overflowed; i++)
            if (counters[i].Head == i) DrawCounter(buf, groups, i, projected, factor, px, localSide);
    }

    private void DrawCounter(
        AvQuadBuffer buf, IReadOnlyList<WarGroupView> groups, int head,
        bool projected, float factor, float px, byte localSide)
    {
        WarGroupView g = groups[counters[head].Item];
        float cx = counters[head].X, cy = counters[head].Y, halfW = 7.2f * px, halfH = 4.8f * px, barH = 2.0f * px;
        bool own = g.Side == localSide, selected = false;
        int size = 0, alive = 0, max = 0;
        WarGroupActivity activity = WarGroupActivity.Hold;
        for (int i = head; i < counters.Count; i++)
        {
            if (counters[i].Head != head) continue;
            WarGroupView member = groups[counters[i].Item];
            size++;
            alive += member.AliveCount;
            max += member.MaxCount;
            selected |= own && CommandOverlayState.IsGroupSelected(member.Id);
            if (member.Activity > activity) activity = member.Activity;
        }
        Rgba sideColor = SideColor(g.Side, localSide);
        Rgba borderColor = selected ? AvTheme.Picked.ToRgba() : sideColor;

        if (selected)
            DrawRectOutline(buf, cx, cy, halfW + 2.6f * px, halfH + 2.6f * px, 1.4f * px, AvTheme.Picked.ToRgba());
        if (size > 1)
        {
            float right = cx + halfW + 2.4f * px, top = cy + halfH + 2.4f * px;
            AvStrokes.Line(buf, right - halfW * 2f, top, right, top, 1.15f * px, sideColor);
            AvStrokes.Line(buf, right, top, right, top - halfH * 2f, 1.15f * px, sideColor);
        }

        AvStrokes.Fill(buf, cx - halfW - px, cy - halfH - px, (halfW + px) * 2f, (halfH + px) * 2f, CasingColor);
        AvStrokes.Fill(buf, cx - halfW, cy - halfH, halfW * 2f, halfH * 2f, sideColor.WithAlpha(selected ? 0.46f : 0.30f));
        DrawRectOutline(buf, cx, cy, halfW, halfH, (selected ? 1.5f : 1.15f) * px, borderColor);

        if (size > 1) DrawNumber(buf, size, cx, cy, px, CoreColor);
        else
        {
            DrawGroupTemplateGlyph(buf, g.Template, cx, cy, halfW, halfH, px, CoreColor);

            // Mission / settled-hold corner pip (top-right).
            if (g.Mission == WarGroupMission.Garrison || g.IsSettledHold)
                AvStrokes.Fill(buf, cx + halfW - 2.6f * px, cy + halfH - 2.6f * px, 2.6f * px, 2.6f * px,
                    g.Mission == WarGroupMission.Garrison ? ReadyGoodColor : TrenchColor);
        }

        float ratio = max > 0 ? Mathf.Clamp01((float)alive / max) : Mathf.Clamp01(g.Readiness);
        Rgba barCol = ratio >= 0.55f ? ReadyGoodColor : ratio >= 0.25f ? BuildUpBarColor : ReadyLowColor;
        DrawProgressBar(buf, cx, cy - halfH - 2.8f * px, halfW * 2f, barH, ratio, barCol, px);

        if (!own) return;
        if (size == 1) DrawHeadingTick(buf, in g, cx, cy, halfW, halfH, projected, factor, px, borderColor);
        if (activity >= WarGroupActivity.Fight) DrawActivityMark(buf, activity, cx - halfW + 2.2f * px, cy + halfH + 3.6f * px, px);
    }

    // Long towards the destination of a group on the move, short where a standing one faces.
    private void DrawHeadingTick(
        AvQuadBuffer buf, in WarGroupView g, float cx, float cy, float halfW, float halfH,
        bool projected, float factor, float px, Rgba ink)
    {
        float wx = g.DestX, wz = g.DestZ, length = 6f * px;
        if (!g.HasDestination)
        {
            if (g.X == 0f && g.Z == 0f) return;
            float heading = g.HeadingDeg * Mathf.Deg2Rad;
            wx = g.X + Mathf.Sin(heading) * 500f;
            wz = g.Z + Mathf.Cos(heading) * 500f;
            length = 2.6f * px;
        }
        if (!TryProject(projected, factor, wx, wz, out float tx, out float ty)) return;
        float dx = tx - cx, dy = ty - cy, d = Mathf.Sqrt(dx * dx + dy * dy);
        if (d < 1e-4f) return;
        dx /= d; dy /= d;
        // From the edge of the box; the strength bar lies below it.
        float edgeX = halfW + 1.2f * px, edgeY = halfH + (dy < 0f ? 4.8f : 1.2f) * px;
        float edge = Mathf.Min(edgeX / Mathf.Max(1e-4f, Mathf.Abs(dx)), edgeY / Mathf.Max(1e-4f, Mathf.Abs(dy)));
        float ax = cx + dx * edge, ay = cy + dy * edge, bx = ax + dx * length, by = ay + dy * length;
        AvStrokes.Line(buf, ax, ay, bx + dx * px, by + dy * px, 3.4f * px, CasingColor);
        AvStrokes.Line(buf, ax, ay, bx, by, 1.6f * px, ink);
    }

    private static void DrawActivityMark(AvQuadBuffer buf, WarGroupActivity activity, float cx, float cy, float px)
    {
        float r = 1.9f * px, w = 1.25f * px;
        AvStrokes.Fill(buf, cx - 3.2f * px, cy - 3.2f * px, 6.4f * px, 6.4f * px, CasingColor);
        if (activity == WarGroupActivity.Withdraw) AvStrokes.Chevron(buf, cx, cy, 2f * r, -90f, w, ReadyLowColor);
        else if (activity == WarGroupActivity.Assault) AvStrokes.Chevron(buf, cx, cy, 2f * r, 90f, w, AssaultColor);
        else
        {
            AvStrokes.Line(buf, cx - r, cy - r, cx + r, cy + r, w, AttackCoreColor);
            AvStrokes.Line(buf, cx - r, cy + r, cx + r, cy - r, w, AttackCoreColor);
        }
    }

    // Bits: top, upper right, lower right, bottom, lower left, upper left, middle.
    private static readonly byte[] DigitStrokes = { 0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F };

    private static void DrawNumber(AvQuadBuffer buf, int value, float cx, float cy, float px, Rgba ink)
    {
        if (value > 9)
        {
            DrawDigit(buf, value / 10 % 10, cx - 2.9f * px, cy, px, ink);
            cx += 2.9f * px;
        }
        DrawDigit(buf, value % 10, cx, cy, px, ink);
    }

    private static void DrawDigit(AvQuadBuffer buf, int digit, float cx, float cy, float px, Rgba ink)
    {
        float w = 1.9f * px, h = 3.2f * px, t = 1.2f * px;
        int on = DigitStrokes[digit];
        if ((on & 1) != 0) AvStrokes.Line(buf, cx - w, cy + h, cx + w, cy + h, t, ink);
        if ((on & 2) != 0) AvStrokes.Line(buf, cx + w, cy + h, cx + w, cy, t, ink);
        if ((on & 4) != 0) AvStrokes.Line(buf, cx + w, cy, cx + w, cy - h, t, ink);
        if ((on & 8) != 0) AvStrokes.Line(buf, cx - w, cy - h, cx + w, cy - h, t, ink);
        if ((on & 16) != 0) AvStrokes.Line(buf, cx - w, cy, cx - w, cy - h, t, ink);
        if ((on & 32) != 0) AvStrokes.Line(buf, cx - w, cy + h, cx - w, cy, t, ink);
        if ((on & 64) != 0) AvStrokes.Line(buf, cx - w, cy, cx + w, cy, t, ink);
    }

    private static void DrawGroupTemplateGlyph(AvQuadBuffer buf, WarGroupTemplate template, float cx, float cy, float halfW, float halfH, float px, Rgba ink)
    {
        float gx = halfW * 0.62f, gy = halfH * 0.56f, w = 1.05f * px;
        switch (template)
        {
            case WarGroupTemplate.Armor:
                AvStrokes.Ring(buf, cx, cy, gy * 0.85f, 10, w, ink);
                break;
            case WarGroupTemplate.Mechanized:
                AvStrokes.Line(buf, cx - gx, cy - gy, cx + gx, cy + gy, w, ink);
                AvStrokes.Line(buf, cx - gx, cy + gy, cx + gx, cy - gy, w, ink);
                AvStrokes.Ring(buf, cx, cy, gy * 0.62f, 8, w * 0.9f, ink);
                break;
            case WarGroupTemplate.AirDefense:
                AvStrokes.Chevron(buf, cx, cy - gy * 0.1f, 4.6f * px, 90f, w, ink);
                AvStrokes.Line(buf, cx, cy - gy, cx, cy + gy * 0.5f, w, ink);
                break;
            case WarGroupTemplate.FireSupport:
                AvStrokes.Fill(buf, cx - 1.8f * px, cy - 1.8f * px, 3.6f * px, 3.6f * px, ink);
                break;
            case WarGroupTemplate.AssaultRecon:
                AvStrokes.Line(buf, cx - gx, cy - gy, cx + gx, cy + gy, w * 1.1f, ink);
                AvStrokes.Chevron(buf, cx, cy, 4.2f * px, 90f, w * 0.95f, ink);
                break;
            default: // Logistics
                AvStrokes.Line(buf, cx - gx, cy + gy * 0.35f, cx + gx, cy + gy * 0.35f, w, ink);
                AvStrokes.Line(buf, cx - gx, cy - gy * 0.35f, cx + gx, cy - gy * 0.35f, w, ink);
                break;
        }
    }

    // Canvas 2: Air Formation Package counters + formation count pips + dashed flight vector.
    private void DrawAirPackages(
        AvQuadBuffer buf, IReadOnlyList<WarAirPackageView> packages,
        bool projected, float factor, float px, byte localSide)
    {
        if (packages == null || packages.Count == 0) return;
        int selectedAirId = CommandOverlayState.SelectedAirPackageId;
        for (int i = 0; i < packages.Count && !buf.Overflowed; i++)
        {
            WarAirPackageView p = packages[i];
            if (p.AliveCount <= 0) continue;
            if (localSide != 0 && p.Side != localSide && !p.IsSpottedBy(localSide)) continue;
            if (!TryProject(projected, factor, p.X, p.Z, out float cx, out float cy)) continue;

            bool friendly = p.Side == localSide;
            bool selected = friendly && p.Id == selectedAirId;
            Rgba sideColor = SideColor(p.Side, localSide);
            Rgba accent = selected ? AvTheme.Picked.ToRgba() : sideColor;

            // Flight vector line to target for friendly packages (bright when selected).
            if (friendly && (Mathf.Abs(p.TargetX) > 1f || Mathf.Abs(p.TargetZ) > 1f) &&
                TryProject(projected, factor, p.TargetX, p.TargetZ, out float tx, out float ty))
            {
                Rgba vecCol = selected ? AvTheme.Picked.ToRgba().WithAlpha(0.92f)
                    : p.Phase == WarAirPhase.Engaging ? AttackCoreColor.WithAlpha(0.70f)
                    : AirVectorColor.WithAlpha(0.50f);
                DrawCappedDash(buf, cx, cy, tx, ty, 6f * px, 5f * px, (selected ? 1.5f : 1.05f) * px, vecCol);
                if (selected)
                    AvStrokes.Ring(buf, tx, ty, 5.5f * px, 12, 1.3f * px, AvTheme.Picked.ToRgba());
            }

            if (selected)
                AvStrokes.Ring(buf, cx, cy, 10.2f * px, 16, 1.5f * px, AvTheme.Picked.ToRgba());

            float deg = 90f - p.HeadingDeg;
            if (p.IsRotary)
            {
                AvStrokes.Ring(buf, cx, cy, 6.2f * px, 12, 2.0f * px, CasingColor);
                AvStrokes.Ring(buf, cx, cy, 6.0f * px, 12, 1.15f * px, accent);
                AvStrokes.Cross(buf, cx, cy, 4.6f * px, 1.35f * px, CoreColor);
            }
            else
            {
                AvStrokes.Chevron(buf, cx, cy, 8.2f * px, deg, 2.6f * px, CasingColor);
                AvStrokes.Chevron(buf, cx, cy, 7.6f * px, deg, 1.5f * px, accent);
                AvStrokes.Chevron(buf, cx, cy, 4.4f * px, deg, 1.1f * px, CoreColor);
            }

            // Formation count pips underneath (up to 6).
            int pips = Math.Clamp(p.AliveCount, 1, 6);
            float pipSpan = (pips - 1) * 2.6f * px;
            float py = cy - 8.6f * px;
            for (int k = 0; k < pips; k++)
            {
                float pxAt = cx - pipSpan * 0.5f + k * 2.6f * px;
                AvStrokes.Fill(buf, pxAt - 0.9f * px, py - 0.9f * px, 1.8f * px, 1.8f * px, CoreColor);
            }
        }
    }

    private void DrawGenerals(
        AvQuadBuffer buf,
        IReadOnlyList<WarGeneralView> generals,
        IReadOnlyList<WarSpottedGeneralView> spottedEnemy,
        IReadOnlyList<WarZoneView> zones,
        bool projected, float factor, float px, byte localSide)
    {
        if (generals != null)
        {
            for (int i = 0; i < generals.Count && !buf.Overflowed; i++)
            {
                WarGeneralView g = generals[i];
                if (!g.IsAlive || (localSide != 0 && g.Side != localSide)) continue;
                float gx = g.X, gz = g.Z;
                if (Mathf.Abs(gx) < 0.01f && Mathf.Abs(gz) < 0.01f &&
                    g.AttachmentKind is WarGeneralAttachmentKind.Objective or WarGeneralAttachmentKind.Factory or WarGeneralAttachmentKind.City &&
                    zoneIndexById.TryGetValue(g.AttachmentTargetId, out int zi))
                {
                    gx = zones[zi].X;
                    gz = zones[zi].Z;
                }
                if (Mathf.Abs(gx) < 0.01f && Mathf.Abs(gz) < 0.01f) continue;
                if (!TryProject(projected, factor, gx, gz, out float cx, out float cy)) continue;

                Rgba accent = g.IsInTransit ? BuildUpBarColor : AvTheme.Picked.ToRgba();
                if (g.IsInTransit)
                {
                    // Bug #7a fix: DashedRing signature is (buf, cx, cy, radius, dashes, dutyCycle, width, color).
                    AvStrokes.DashedRing(buf, cx, cy, 8.2f * px, 12, 0.55f, 1.3f * px, accent);
                    AvStrokes.Chevron(buf, cx, cy, 5.2f * px, g.Status == WarGeneralStatus.InTransitAir ? 90f : 0f, 1.4f * px, CoreColor);
                }
                else
                {
                    AvStrokes.Diamond(buf, cx, cy, 7.6f * px, 2.2f * px, CasingColor);
                    AvStrokes.Diamond(buf, cx, cy, 7.2f * px, 1.35f * px, accent);
                    DrawStar(buf, cx, cy, 4.6f * px, accent);
                }
            }
        }

        if (spottedEnemy != null)
        {
            for (int i = 0; i < spottedEnemy.Count && !buf.Overflowed; i++)
            {
                WarSpottedGeneralView sg = spottedEnemy[i];
                if (!TryProject(projected, factor, sg.X, sg.Z, out float cx, out float cy)) continue;
                AvStrokes.Diamond(buf, cx, cy, 8.8f * px, 2.4f * px, CasingColor);
                AvStrokes.Diamond(buf, cx, cy, 8.2f * px, 1.5f * px, HostileColor);
                DrawStar(buf, cx, cy, 4.9f * px, AttackCoreColor);
            }
        }
    }

    private void DrawActiveEffects(AvQuadBuffer buf, IReadOnlyList<WarEffectView> effects, IReadOnlyList<WarZoneView> zones, float gameTime, byte localSide, bool projected, float factor, float px, float now)
    {
        if (effects == null) return;
        jammedZoneIds.Clear();
        float pulse = 0.5f + 0.5f * Mathf.Sin(now * 4.5f);
        for (int i = 0; i < effects.Count && !buf.Overflowed; i++)
        {
            WarEffectView eff = effects[i];
            if (eff.TargetKind != WarEffectTargetKind.Zone || eff.UntilGameTime <= gameTime) continue;
            string lbl = eff.Label ?? string.Empty;
            // FOW guard: never draw covert enemy SOF recon/lase markers on the friendly map.
            if ((lbl == "sof_watch" || lbl == "sof_lase") && localSide != 0 &&
                WarModel.TryParseOpsSourceSide(eff.SourceId, out byte actorSide) && actorSide != localSide)
                continue;
            if (!zoneIndexById.TryGetValue(eff.TargetId, out int zi) || !TryProject(projected, factor, zones[zi].X, zones[zi].Z, out float cx, out float cy)) continue;
            if (lbl == "radar_jam" || lbl == "ad_net_down" || lbl == "comms_blackout" || eff.Stat == "air_defense")
            {
                if (!jammedZoneIds.Add(eff.TargetId)) continue;
                AvStrokes.DashedRing(buf, cx, cy, (16.5f + 2.5f * pulse) * px, 12, 0.54f, 1.9f * px, CyberCyanColor.WithAlpha(0.55f + 0.38f * pulse));
                AvStrokes.DashedRing(buf, cx, cy, 13.0f * px, 8, 0.45f, 1.2f * px, CyberCyanColor.WithAlpha(0.65f));
            }
            else if (lbl == "sof_watch")
            {
                AvStrokes.DashedRing(buf, cx, cy, 15.0f * px, 10, 0.45f, 1.4f * px, SofGreenColor.WithAlpha(0.70f + 0.25f * pulse));
                float a = now * 1.8f;
                AvStrokes.Line(buf, cx, cy, cx + Mathf.Cos(a) * 12f * px, cy + Mathf.Sin(a) * 12f * px, 1.1f * px, SofGreenColor.WithAlpha(0.65f));
            }
            else if (lbl == "sof_lase")
            {
                AvStrokes.Cross(buf, cx, cy, (6.5f + 1.5f * pulse) * px, 1.5f * px, SofGreenColor);
                AvStrokes.Diamond(buf, cx, cy, 4.0f * px, 1.2f * px, AttackCoreColor);
            }
            else if (lbl == "sof_sabotage")
            {
                AvStrokes.DashedRing(buf, cx, cy, 13.5f * px, 6, 0.5f, 1.5f * px, PreviewWarnColor);
            }
        }
    }

    private void DrawBattleFlares(AvQuadBuffer buf, IReadOnlyList<WarBattleFlareView> flares, float gameTime, bool projected, float factor, float px, byte localSide, float now)
    {
        if (flares == null) return;
        for (int i = 0; i < flares.Count && !buf.Overflowed; i++)
        {
            WarBattleFlareView fl = flares[i];
            if (fl.UntilGameTime <= gameTime || !TryProject(projected, factor, fl.X, fl.Z, out float cx, out float cy)) continue;
            float wave = Mathf.Repeat(now * 1.4f + i * 0.31f, 1f);
            AvStrokes.Ring(buf, cx, cy, (5f + wave * 15f) * px, 12, 1.5f * px, SideColor(fl.Side, localSide).WithAlpha((1f - wave) * 0.92f));
            AvStrokes.Cross(buf, cx, cy, 4.5f * px, 1.3f * px, AttackCoreColor.WithAlpha(0.88f));
        }
    }

    private void DrawOffensives(AvQuadBuffer buf, in WarSnapshotView snapshot, bool projected, float factor, float px, byte localSide)
    {
        IReadOnlyList<WarOffensiveView> offs = snapshot.Offensives;
        for (int i = 0; i < offs.Count && !buf.Overflowed; i++)
        {
            WarOffensiveView off = offs[i];
            if (off.Phase == WarOffensivePhase.Cooldown ||
                !WarMapRoute.TryResolve(in snapshot, off.Side, off.PathZoneIds, out WarMapRoute route) ||
                !TryBuildArrow(in snapshot, in route, off.IsAirAssault, off.Side == 1 ? 0.11f : -0.11f, projected, factor, px,
                    out float ex, out float ey, out float bx, out float by, out float tipDx, out float tipDy)) continue;

            Rgba sideColor = SideColor(off.Side, localSide);
            if (off.Phase == WarOffensivePhase.Attack || off.Phase == WarOffensivePhase.BuildUp)
                DrawStaffMapArrow(buf, off.Phase == WarOffensivePhase.Attack, bx, by, tipDx, tipDy, sideColor, px);
            else DrawDashedCurveArrow(buf, bx, by, tipDx, tipDy, MixRgb(sideColor, BuildUpBarColor, 0.35f).WithAlpha(0.48f), px);

            if (off.Phase == WarOffensivePhase.BuildUp || off.Phase == WarOffensivePhase.Attack)
                DrawProgressBar(buf, polyX[4], polyY[4] - 8f * px, 20f * px, 3.0f * px, off.Progress, off.Phase == WarOffensivePhase.BuildUp ? BuildUpBarColor : sideColor, px);
            DrawFollowOnAxis(buf, snapshot.Zones, off.PathZoneIds, route.Step, ex, ey, projected, factor, sideColor.WithAlpha(0.45f), px);
        }
    }

    private void DrawOrderPreview(AvQuadBuffer buf, in WarSnapshotView snapshot, IReadOnlyList<WarZoneView> zones, in WarOrderPreview preview, bool projected, float factor, float px, byte localSide)
    {
        if (!preview.Valid || buf.Overflowed || localSide == 0) return;
        Rgba ghost = preview.OddsRatio > 0f && preview.OddsRatio < 1f ? PreviewWarnColor : PreviewColor;

        if (zoneIndexById.TryGetValue(preview.ZoneId, out int goal) &&
            TryProject(projected, factor, zones[goal].X, zones[goal].Z, out float cx, out float cy))
        {
            if (zones[goal].Owner == localSide) DrawShield(buf, cx, cy, px, 1.8f, ghost);
            else DrawReticle(buf, cx, cy, px, 1.8f, ghost, dashed: true);
        }
        if (!WarMapRoute.TryResolve(in snapshot, localSide, preview.PathZoneIds, out WarMapRoute route) ||
            !TryBuildArrow(in snapshot, in route, preview.Directive.AirAssault, 0.14f, projected, factor, px,
                out float ex, out float ey, out float bx, out float by, out float tipDx, out float tipDy)) return;
        DrawDashedCurveArrow(buf, bx, by, tipDx, tipDy, ghost, px);
        DrawFollowOnAxis(buf, zones, preview.PathZoneIds, route.Step, ex, ey, projected, factor, ghost.WithAlpha(0.70f), px);
    }

    private void DrawOrderPings(AvQuadBuffer buf, bool projected, float factor, float px, float now)
    {
        for (int i = activePings.Count - 1; i >= 0; i--)
        {
            OrderPing p = activePings[i];
            float age = now - p.StartedAt;
            if (age < 0f || age > PingDurationSeconds)
            {
                activePings.RemoveAt(i);
                continue;
            }
            if (!TryProject(projected, factor, p.X, p.Z, out float cx, out float cy)) continue;
            float t = age / PingDurationSeconds;
            float ease = 1f - (1f - t) * (1f - t);
            float radius = Mathf.Lerp(26f, 4.5f, ease) * px;
            float alpha = (1f - t) * 0.95f;
            Rgba ringCol = p.Kind == 2 ? HostileColor : p.Kind == 1 ? AvTheme.Picked.ToRgba() : PreviewColor;
            AvStrokes.Ring(buf, cx, cy, radius, 20, 2.0f * px, CasingColor.WithAlpha(alpha * 0.65f));
            AvStrokes.Ring(buf, cx, cy, radius, 20, 1.35f * px, ringCol.WithAlpha(alpha));
            if (t < 0.55f)
                AvStrokes.Cross(buf, cx, cy, 4.2f * px, 1.25f * px, CoreColor.WithAlpha(alpha));
        }
    }

    // Along the road the attack takes; from the air, or where no road is known, a curve.
    private bool TryBuildArrow(in WarSnapshotView snapshot, in WarMapRoute route, bool byAir, float bow, bool projected, float factor, float px,
        out float ex, out float ey, out float bx, out float by, out float tipDx, out float tipDy)
    {
        bx = by = tipDx = tipDy = 0f;
        if (!TryProject(projected, factor, route.Target.X, route.Target.Z, out ex, out ey)) return false;
        for (int i = 0; i < snapshot.Links.Count && !byAir; i++)
        {
            WarLinkView link = snapshot.Links[i];
            bool forward = link.ZoneA == route.Source.Id && link.ZoneB == route.Target.Id;
            if (link.IsSeaOrAirFallback || !(forward || (link.ZoneB == route.Source.Id && link.ZoneA == route.Target.Id))) continue;
            if (TryFitArrow(ProjectPolyline(link.RoadPath, projected, factor, 0f), forward, px, out bx, out by, out tipDx, out tipDy)) return true;
            break;
        }
        return TryProject(projected, factor, route.Source.X, route.Source.Z, out float sx, out float sy) &&
               TryBuildCurvedArrow(sx, sy, ex, ey, bow, px, out bx, out by, out tipDx, out tipDy);
    }

    // The projected road becomes the arrow's evenly spaced points, clear of the symbols at both ends.
    private bool TryFitArrow(int count, bool forward, float px, out float bx, out float by, out float tipDx, out float tipDy)
    {
        bx = by = tipDx = tipDy = 0f;
        float length = 0f;
        for (int p = 0; p + 1 < count; p++) length += SegmentLength(p);
        if (length < 24f * px) return false;
        float start = Mathf.Min(17f * px, 0.22f * length), end = length - Mathf.Min(24f * px, 0.28f * length), passed = 0f;
        for (int k = 0, seg = 0; k < ArrowCurvePoints; k++)
        {
            // The road is walked from its own start, so a backward arrow is filled from its tip.
            float t = k / (ArrowCurvePoints - 1f), at = forward ? Mathf.Lerp(start, end, t) : Mathf.Lerp(length - end, length - start, t);
            float leg = SegmentLength(seg);
            while (seg + 2 < count && passed + leg < at)
            {
                passed += leg;
                leg = SegmentLength(++seg);
            }
            float part = leg > 1e-5f ? Mathf.Clamp01((at - passed) / leg) : 0f;
            int slot = forward ? k : ArrowCurvePoints - 1 - k;
            arrowX[slot] = Mathf.Lerp(polyX[seg], polyX[seg + 1], part);
            arrowY[slot] = Mathf.Lerp(polyY[seg], polyY[seg + 1], part);
        }
        Array.Copy(arrowX, polyX, ArrowCurvePoints);
        Array.Copy(arrowY, polyY, ArrowCurvePoints);
        return TryAimTip(out bx, out by, out tipDx, out tipDy);
    }

    private bool TryAimTip(out float bx, out float by, out float tipDx, out float tipDy)
    {
        bx = polyX[ArrowCurvePoints - 1];
        by = polyY[ArrowCurvePoints - 1];
        tipDx = bx - polyX[ArrowCurvePoints - 2];
        tipDy = by - polyY[ArrowCurvePoints - 2];
        float length = Mathf.Sqrt(tipDx * tipDx + tipDy * tipDy);
        if (length < 1e-4f) return false;
        tipDx /= length;
        tipDy /= length;
        return true;
    }

    private bool TryBuildCurvedArrow(float sx, float sy, float ex, float ey, float bowFactor, float px, out float bx, out float by, out float tipDx, out float tipDy)
    {
        bx = by = tipDx = tipDy = 0f;
        float dx = ex - sx, dy = ey - sy, len = Mathf.Sqrt(dx * dx + dy * dy);
        if (len < 6f * px) return false;
        float ux = dx / len, uy = dy / len, trim = Mathf.Min(15f * px, len * 0.22f), ax = sx + ux * trim, ay = sy + uy * trim;
        bx = ex - ux * trim; by = ey - uy * trim;
        float bow = bowFactor * len, cx = (ax + bx) * 0.5f - uy * bow, cy = (ay + by) * 0.5f + ux * bow;
        for (int k = 0; k < ArrowCurvePoints; k++)
        {
            float t = k / (ArrowCurvePoints - 1f), u = 1f - t;
            polyX[k] = u * u * ax + 2f * u * t * cx + t * t * bx;
            polyY[k] = u * u * ay + 2f * u * t * cy + t * t * by;
        }
        return TryAimTip(out bx, out by, out tipDx, out tipDy);
    }

    private void DrawDashedCurveArrow(AvQuadBuffer buf, float bx, float by, float tipDx, float tipDy, Rgba color, float px)
    {
        for (int k = 0; k + 1 < ArrowCurvePoints; k++) DrawCappedDash(buf, polyX[k], polyY[k], polyX[k + 1], polyY[k + 1], 6.5f * px, 4.5f * px, 2.1f * px, color);
        float nx = -tipDy, ny = tipDx, baseX = bx - tipDx * (10f * px), baseY = by - tipDy * (10f * px), hw = 5.5f * px;
        AvStrokes.Line(buf, baseX + nx * hw, baseY + ny * hw, bx, by, 2.0f * px, color);
        AvStrokes.Line(buf, baseX - nx * hw, baseY - ny * hw, bx, by, 2.0f * px, color);
    }

    private void DrawFollowOnAxis(AvQuadBuffer buf, IReadOnlyList<WarZoneView> zones, int[] pathZoneIds, int currentStep, float startX, float startY, bool projected, float factor, Rgba color, float px)
    {
        if (pathZoneIds == null || pathZoneIds.Length <= 1) return;
        float fx0 = startX, fy0 = startY;
        for (int h = currentStep + 1; h < pathZoneIds.Length; h++)
        {
            if (!zoneIndexById.TryGetValue(pathZoneIds[h], out int nextIdx) || !TryProject(projected, factor, zones[nextIdx].X, zones[nextIdx].Z, out float fx1, out float fy1)) break;
            DrawCappedDash(buf, fx0, fy0, fx1, fy1, 5f * px, 5f * px, 1.3f * px, color);
            float dx = fx1 - fx0, dy = fy1 - fy0;
            if (dx * dx + dy * dy > 32f * 32f * px * px)
                AvStrokes.Chevron(buf, fx0 + dx * 0.6f, fy0 + dy * 0.6f, 8f * px, Mathf.Atan2(dy, dx) * Mathf.Rad2Deg, 1.8f * px, color);
            fx0 = fx1; fy0 = fy1;
        }
    }

    private static void DrawFilledArrowHead(AvQuadBuffer buf, float tipX, float tipY, float dirX, float dirY, float headLen, float headHalfW, Rgba fill, Rgba casing, float px)
    {
        float nx = -dirY, ny = dirX, cTipX = tipX + dirX * (1.5f * px), cTipY = tipY + dirY * (1.5f * px);
        float cBaseX = cTipX - dirX * (headLen + 2.8f * px), cBaseY = cTipY - dirY * (headLen + 2.8f * px), chW = headHalfW + 1.8f * px;
        buf.Add(cTipX, cTipY, cBaseX + nx * chW, cBaseY + ny * chW, cBaseX - nx * chW, cBaseY - ny * chW, cTipX, cTipY, casing, casing, casing, casing);
        float baseX = tipX - dirX * headLen, baseY = tipY - dirY * headLen;
        buf.Add(tipX, tipY, baseX + nx * headHalfW, baseY + ny * headHalfW, baseX - nx * headHalfW, baseY - ny * headHalfW, tipX, tipY, fill, fill, fill, fill);
    }

    private static void DrawProgressBar(AvQuadBuffer buf, float cx, float cy, float width, float height, float value01, Rgba fill, float px)
    {
        float x0 = cx - width * 0.5f, y0 = cy - height * 0.5f, pad = 0.8f * px, v = Mathf.Clamp01(value01);
        AvStrokes.Fill(buf, x0 - pad, y0 - pad, width + pad * 2f, height + pad * 2f, CasingColor);
        if (v > 0.01f) AvStrokes.Fill(buf, x0, y0, width * v, height, fill);
    }

    private static void DrawStar(AvQuadBuffer buf, float cx, float cy, float r, Rgba color)
    {
        for (int k = 0; k < 5; k++)
        {
            float up = Mathf.PI * (0.5f + 0.4f * k), left = up + 0.2f * Mathf.PI, right = up - 0.2f * Mathf.PI, inner = 0.42f * r;
            buf.Add(cx, cy, cx + Mathf.Cos(right) * inner, cy + Mathf.Sin(right) * inner, cx + Mathf.Cos(up) * r, cy + Mathf.Sin(up) * r,
                cx + Mathf.Cos(left) * inner, cy + Mathf.Sin(left) * inner, color, color, color, color);
        }
    }

    private static void DrawRectOutline(AvQuadBuffer buf, float cx, float cy, float halfW, float halfH, float width, Rgba color)
    {
        float x0 = cx - halfW, x1 = cx + halfW, y0 = cy - halfH, y1 = cy + halfH;
        AvStrokes.Line(buf, x0, y0, x1, y0, width, color);
        AvStrokes.Line(buf, x1, y0, x1, y1, width, color);
        AvStrokes.Line(buf, x1, y1, x0, y1, width, color);
        AvStrokes.Line(buf, x0, y1, x0, y0, width, color);
    }

    private static void DrawCappedDash(AvQuadBuffer buf, float ax, float ay, float bx, float by, float dash, float gap, float width, Rgba color)
    {
        float dx = bx - ax, dy = by - ay, len = Mathf.Sqrt(dx * dx + dy * dy);
        if (len < 1e-4f) return;
        float step = dash + gap;
        if (len / step > 48f) { float s = (len / 48f) / step; dash *= s; gap *= s; }
        AvStrokes.DashedLine(buf, ax, ay, bx, by, dash, gap, width, color);
    }

    private bool TryProject(bool projected, float factor, float wx, float wz, out float lx, out float ly)
    {
        if (projected)
        {
            if (!CommandOverlayState.MapProjection.TryProject(wx, wz, out lx, out ly)) return false;
        }
        else
        {
            lx = wx * factor;
            ly = wz * factor;
        }
        if (useSurface)
        {
            Vector3 mapped = imageToSurface.MultiplyPoint3x4(new Vector3(lx, ly, 0f));
            lx = mapped.x;
            ly = mapped.y;
        }
        return float.IsFinite(lx) && float.IsFinite(ly);
    }

    private static byte ResolveLocalSide(FactionHQ hq) =>
        hq != null && GameAccess.TryGetLocalFaction(out FactionHQ own) && hq == own ? WarState.LocalSide : (byte)0;

    private static Rgba SideColor(byte side, byte localSide)
    {
        if (side == 0) return NeutralColor;
        if (localSide != 0) return side == localSide ? FriendlyColor : side <= 2 ? HostileColor : side == 3 ? ExtraFactionColor : ExtraFactionAltColor;
        return side switch { 1 => FriendlyColor, 2 => HostileColor, 3 => ExtraFactionColor, _ => ExtraFactionAltColor };
    }

    private static Rgba MixRgb(Rgba a, Rgba b, float t) =>
        new Rgba(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);

    private void DrawStaffMapArrow(AvQuadBuffer buf, bool isAttack, float bx, float by, float tipDx, float tipDy, Rgba sideColor, float px)
    {
        ComputeJointNormals(ArrowCurvePoints);
        if (isAttack)
        {
            EmitRibbon(buf, ArrowCurvePoints, 0f, 3.6f * px, CasingColor.WithAlpha(0.88f));
            EmitRibbon(buf, ArrowCurvePoints, 0f, 1.4f * px, sideColor.WithAlpha(0.18f));
            EmitRibbon(buf, ArrowCurvePoints, -2.2f * px, 0.72f * px, sideColor.WithAlpha(0.96f));
            EmitRibbon(buf, ArrowCurvePoints, 2.2f * px, 0.72f * px, sideColor.WithAlpha(0.96f));
            for (int k = 2; k <= 10; k += 2)
                DrawShaftChevron(buf, k, 4.2f * px, 1.0f * px, AttackCoreColor.WithAlpha(0.92f));
            DrawFilledArrowHead(buf, bx, by, tipDx, tipDy, 12.5f * px, 7.0f * px, sideColor, CasingColor, px);
            return;
        }

        Rgba buildRail = MixRgb(sideColor, BuildUpBarColor, 0.28f).WithAlpha(0.84f);
        EmitRibbon(buf, ArrowCurvePoints, 0f, 3.2f * px, CasingColor.WithAlpha(0.74f));
        EmitRibbon(buf, ArrowCurvePoints, -2.0f * px, 0.62f * px, buildRail);
        EmitRibbon(buf, ArrowCurvePoints, 2.0f * px, 0.62f * px, buildRail);
        for (int k = 2; k <= 8; k += 3)
            DrawShaftChevron(buf, k, 3.8f * px, 0.95f * px, BuildUpBarColor.WithAlpha(0.88f));

        float nx = -tipDy, ny = tipDx, baseX = bx - tipDx * (10.5f * px), baseY = by - tipDy * (10.5f * px), hw = 6.0f * px;
        AvStrokes.Line(buf, baseX + nx * hw, baseY + ny * hw, bx, by, 3.2f * px, CasingColor);
        AvStrokes.Line(buf, baseX - nx * hw, baseY - ny * hw, bx, by, 3.2f * px, CasingColor);
        AvStrokes.Line(buf, baseX + nx * hw, baseY + ny * hw, bx, by, 1.8f * px, buildRail);
        AvStrokes.Line(buf, baseX - nx * hw, baseY - ny * hw, bx, by, 1.8f * px, buildRail);
    }

    private void DrawShaftChevron(AvQuadBuffer buf, int idx, float size, float width, Rgba color)
    {
        float dx = polyX[idx + 1] - polyX[idx - 1], dy = polyY[idx + 1] - polyY[idx - 1];
        if (dx * dx + dy * dy < 1e-6f) return;
        AvStrokes.Chevron(buf, polyX[idx], polyY[idx], size, Mathf.Atan2(dy, dx) * Mathf.Rad2Deg, width, color);
    }
}
