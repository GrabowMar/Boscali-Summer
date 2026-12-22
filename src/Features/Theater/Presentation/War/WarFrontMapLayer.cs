using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Presentation.War;

// Layered 3-Canvas War Map Renderer:
//   Canvas 1 (StaticTheaterCanvas):   Zones, links, ONE canonical frontline, drawn fallback lines, trenches, offensives, HQ stars, callouts
//                                     -> rebuilds ONLY on TopologyRevision / PreviewRevision / SelectedFront / host / proj / debounced zoom.
//   Canvas 2 (DynamicCountersCanvas): NATO Battle Groups, Air Formation Packages + flight vectors, Officers
//                                     -> rebuilds ONLY on CountersRevision / selection / proj / zoom (capped at 4 Hz for position ticks).
//   Canvas 3 (AnimCanvas):            Order pings, battle flares, timed OPS zone effects ONLY (NO road pulse churn)
//                                     -> disables GameObject when idle (0.00 ms idle cost).
[DefaultExecutionOrder(1002)]
internal sealed class WarFrontMapLayer : MonoBehaviour, ISceneService
{
    private const int StaticQuadCapacity = 14336; // 16-bit mesh indices end at 16,383 quads
    private const int LinkQuadCapacity = 9216; // the rest stays free for what is drawn over the roads
    private const int CountersQuadCapacity = 9216;
    private const int AnimQuadCapacity = 512;
    private const int MaxPolylinePoints = 2048;
    private const int MaxFrontLinks = 64;
    private const int MaxClusterAnchors = 96;
    private const int ArrowCurvePoints = 13;
    private const int MaxCallouts = 10;
    private const float MaxLinkDashes = 96f;
    private const float CalloutPadX = 56f;
    private const float CalloutPadY = 54f;
    private const float CalloutTopPad = 88f;
    private const float CalloutHeightPrimary = 21f;
    private const float CalloutHeightSecondary = 19f;
    private const float CountersMinIntervalSeconds = 0.25f;
    private const float ZoomDebounceSeconds = 0.08f;
    private const float AnimEffectIntervalSeconds = 0.10f;
    private const float PingAnimIntervalSeconds = 0.016f;
    private const float PingDurationSeconds = 0.85f;
    private const float FeedbackIntervalSeconds = 0.50f;
    private const float FrontMergeDistSqM = 26000f * 26000f;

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
    private static readonly Rgba FrontCoreColor = new Rgba(0.96f, 0.98f, 1.00f, 0.94f);
    private static readonly Rgba AttackCoreColor = new Rgba(1.00f, 0.95f, 0.78f, 0.98f);
    private static readonly Rgba BreakthroughCoreColor = new Rgba(1.00f, 0.62f, 0.22f, 0.98f);
    private static readonly Rgba NeutralFrontCoreColor = new Rgba(0.84f, 0.89f, 0.94f, 0.82f);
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
    private readonly Dictionary<int, int> linkIndexById = new Dictionary<int, int>(128);
    private readonly HashSet<int> jammedZoneIds = new HashSet<int>();
    private readonly HashSet<int> calledOutZoneIds = new HashSet<int>(32);
    private readonly HashSet<int> zoneVisitedA = new HashSet<int>();
    private readonly HashSet<int> zoneVisitedB = new HashSet<int>();

    private readonly float[] polyX = new float[MaxPolylinePoints], polyY = new float[MaxPolylinePoints];
    private readonly float[] normX = new float[MaxPolylinePoints], normY = new float[MaxPolylinePoints];
    private readonly float[] linkMidX = new float[MaxFrontLinks], linkMidY = new float[MaxFrontLinks];
    private readonly float[] linkDirX = new float[MaxFrontLinks], linkDirY = new float[MaxFrontLinks];

    private readonly bool[] clusterVisited = new bool[MaxFrontLinks];
    private readonly List<int> clusterIndices = new List<int>(16);
    private readonly List<int> clusterLinkIds = new List<int>(MaxFrontLinks);
    private readonly Queue<int> clusterQueue = new Queue<int>(16);
    private readonly float[] worldAnchorX = new float[MaxClusterAnchors], worldAnchorZ = new float[MaxClusterAnchors];
    private readonly float[] smoothX = new float[MaxPolylinePoints], smoothZ = new float[MaxPolylinePoints];
    private readonly int[] chainOrder = new int[MaxClusterAnchors];
    private readonly bool[] chainUsed = new bool[MaxClusterAnchors];
    private readonly float[] canonicalWorldX = new float[MaxPolylinePoints];
    private readonly float[] canonicalWorldZ = new float[MaxPolylinePoints];
    private readonly float[] canonicalWorldArc = new float[MaxPolylinePoints];

    private readonly Dictionary<int, byte> seenZoneOwners = new Dictionary<int, byte>(64);
    private readonly Dictionary<int, bool> seenFrontHqAlive = new Dictionary<int, bool>(16);
    private readonly Dictionary<int, WarOffensivePhase> seenOffPhases = new Dictionary<int, WarOffensivePhase>(8);
    private readonly Dictionary<int, WarAirPhase> seenAirPhases = new Dictionary<int, WarAirPhase>(16);
    private readonly HashSet<int> seenEffectIds = new HashSet<int>();
    private readonly Dictionary<int, string> seenSiteActions = new Dictionary<int, string>(16);
    private bool feedbackSeeded;
    private float nextFeedbackAt, nextSoundAt;
    private HudLineHandle zoneChipHandle;

    private readonly CounterStack counters = new CounterStack();
    private readonly GroupReports reports = new GroupReports();
    private byte reportSide;

    private readonly WarMapPins planPins = new WarMapPins();
    private readonly CalloutBadge[] calloutPool = new CalloutBadge[MaxCallouts];
    private readonly Rect[] placedCalloutRects = new Rect[MaxCallouts];

    private RectTransform mapRoot;
    private RectTransform staticLayer;
    private RectTransform countersLayer;
    private RectTransform animLayer;
    private RectTransform calloutRoot;
    private AvVector staticVector;
    private AvVector countersVector;
    private AvVector animVector;

    private bool wasVisible, lastProjected, animWasNonEmpty;
    private bool lastLayerEnabled = true, lastShowFronts = true, lastShowOperation = true, lastShowSorties = true;
    private bool lastHideCallouts;
    private byte lastReliefMode;
    private static bool HideStaffLabels => CommandOverlayState.IsCommanderActive || CommandOverlayState.ProductionVisible;

    private int lastTopoRev = -1;
    private int lastCountersRev = -1;
    private int lastPreviewRevision = -1;
    private int lastProjectionRevision = -1;
    private int lastHostsRevision = -1;
    private int lastSelectedFrontId;
    private int selectionDirtyCount, lastSelectionDirtyCount;

    private bool useSurface;
    private Matrix4x4 imageToSurface = Matrix4x4.identity;
    private int activeCalloutCount;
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
        DisposeCallouts();
        if (mapRoot != null) Destroy(mapRoot.gameObject);
        mapRoot = null;
        staticLayer = countersLayer = animLayer = null;
        staticVector = countersVector = animVector = null;
        wasVisible = lastProjected = animWasNonEmpty = useSurface = false;
        imageToSurface = Matrix4x4.identity;
        lastLayerEnabled = lastShowFronts = lastShowOperation = lastShowSorties = true;
        lastReliefMode = 0;
        lastTopoRev = lastCountersRev = lastPreviewRevision = lastProjectionRevision = lastHostsRevision = -1;
        lastSelectedFrontId = 0;
        selectionDirtyCount = lastSelectionDirtyCount = 0;
        activePings.Clear();
        lastScreenScale = lastFactor = -1f;
        zoomPendingAt = -1f;
        nextCountersRebuildAt = nextAnimRebuildAt = 0f;
        lastHq = null;
        zoneIndexById.Clear();
        linkIndexById.Clear();
        calledOutZoneIds.Clear();
        seenZoneOwners.Clear();
        seenFrontHqAlive.Clear();
        seenOffPhases.Clear();
        seenAirPhases.Clear();
        seenEffectIds.Clear();
        seenSiteActions.Clear();
        feedbackSeeded = false;
        reports.Reset();
        nextFeedbackAt = nextSoundAt = 0f;
        ReleaseZoneChip();
    }

    private void OnDestroy() => ResetForScene();

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        if (!WarState.Available) { ReleaseZoneChip(); HideLayer(); return; }

        float now = Time.unscaledTime;
        if (now >= nextFeedbackAt)
        {
            nextFeedbackAt = now + FeedbackIntervalSeconds;
            TickWarFeedbackAndChip(now);
        }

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
        AvBind.SiblingFirst(mapRoot);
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
        int selectedFrontId = CommandOverlayState.SelectedFrontId;
        FactionHQ hq = map.HQ;
        byte localSide = ResolveLocalSide(hq);

        bool layerEnabled = CommandOverlayState.WarLayerEnabled;
        bool showFronts = layerEnabled && CommandOverlayState.WarLayerFronts;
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
                               layerEnabled != lastLayerEnabled || showFronts != lastShowFronts ||
                               showOperation != lastShowOperation || showSorties != lastShowSorties;

        bool staticDirty = sharedViewDirty ||
                           topoRev != lastTopoRev ||
                           previewRev != lastPreviewRevision ||
                           selectedFrontId != lastSelectedFrontId ||
                           HideStaffLabels != lastHideCallouts;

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
            RebuildZoneLinkLookup(in snapshot);

            wasVisible = true;
            lastProjected = projected;
            lastProjectionRevision = projRev;
            lastHq = hq;
            lastReliefMode = reliefMode;
            lastLayerEnabled = layerEnabled;
            lastShowFronts = showFronts;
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

        // Canvas 1: Static theater topology, canonical frontlines, offensives, trenches, callouts.
        if (staticDirty)
        {
            lastTopoRev = topoRev;
            lastPreviewRevision = previewRev;
            lastSelectedFrontId = selectedFrontId;
            lastHideCallouts = HideStaffLabels;
            RebuildStatic(in snapshot, WarState.ActivePreview, viewport, localSide, layerEnabled && !opsLensQuiet, showFronts, showOperation, projected, effectiveFactor, px);
            planPins.SetCallouts(placedCalloutRects, activeCalloutCount);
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
                    if (!snapshotLoaded) RebuildZoneLinkLookup(in snapshot);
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

    private void RebuildZoneLinkLookup(in WarSnapshotView snapshot)
    {
        zoneIndexById.Clear();
        IReadOnlyList<WarZoneView> zones = snapshot.Zones;
        if (zones != null)
        {
            for (int i = 0; i < zones.Count; i++)
                zoneIndexById[zones[i].Id] = i;
        }
        linkIndexById.Clear();
        IReadOnlyList<WarLinkView> links = snapshot.Links;
        if (links != null)
        {
            for (int i = 0; i < links.Count; i++)
                linkIndexById[links[i].Id] = i;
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
        HideCallouts();
        AvBind.Active(mapRoot, false);
    }

    private bool EnsureLayer(DynamicMap map)
    {
        if (map == null || map.mapImage == null) return false;
        var rootGo = new GameObject("Boscali War Front Map Layer", typeof(RectTransform));
        mapRoot = (RectTransform)rootGo.transform;
        RectTransform host = CommandOverlayState.MapProjection.TheaterVectorHost;
        if (host == null) host = map.mapImage.transform as RectTransform;
        AttachToHost(host, host == (map.mapImage.transform as RectTransform));
        lastHostsRevision = CommandOverlayState.MapProjection.HostsRevision;
        CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        staticLayer = CreateCanvasSubLayer(mapRoot, "WarFrontStaticCanvas");
        staticVector = AvVector.Create(staticLayer, "WarFrontStaticInk", StaticQuadCapacity);
        staticVector.raycastTarget = false;
        staticVector.rectTransform.pivot = new Vector2(0.5f, 0.5f);

        countersLayer = CreateCanvasSubLayer(mapRoot, "WarFrontCountersCanvas");
        countersVector = AvVector.Create(countersLayer, "WarFrontCountersInk", CountersQuadCapacity);
        countersVector.raycastTarget = false;
        countersVector.rectTransform.pivot = new Vector2(0.5f, 0.5f);

        animLayer = CreateCanvasSubLayer(mapRoot, "WarFrontAnimCanvas");
        animVector = AvVector.Create(animLayer, "WarFrontAnimInk", AnimQuadCapacity);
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
        in WarSnapshotView snapshot, WarOrderPreview preview,
        RectTransform viewport, byte localSide,
        bool layerEnabled, bool showFronts, bool showOperation,
        bool projected, float factor, float px)
    {
        if (staticVector == null) return;
        AvQuadBuffer buf = staticVector.Buffer;
        buf.Clear();

        if (layerEnabled)
        {
            IReadOnlyList<WarZoneView> zones = snapshot.Zones;
            IReadOnlyList<WarLinkView> links = snapshot.Links;

            if (showOperation) DrawLinks(buf, zones, links, projected, factor, px, localSide);
            if (showFronts)
            {
                DrawCanonicalFrontLines(buf, snapshot.Fronts, zones, links, snapshot.FrontLines, in preview, projected, factor, px, localSide);
                DrawPlayerDrawnFronts(buf, snapshot.Fronts, projected, factor, px, localSide);
                DrawTrenches(buf, zones, links, projected, factor, px);
            }
            if (showOperation)
            {
                DrawOffensives(buf, in snapshot, projected, factor, px, localSide);
                DrawOrderPreview(buf, in snapshot, zones, in preview, projected, factor, px, localSide);
            }
            if (showFronts)
            {
                DrawZones(buf, zones, projected, factor, px, localSide);
                DrawFrontHqStars(buf, snapshot.Fronts, zones, snapshot.GameTime, projected, factor, px, localSide);
            }
            if (projected || HideStaffLabels)
            {
                if (showFronts) UpdateCompactFrontTags(buf, in snapshot, viewport, projected, factor, px, localSide, lastSelectedFrontId);
                else HideCallouts();
            }
            else
            {
                UpdateCallouts(buf, in snapshot, viewport, true, showFronts, showOperation, false, factor, px, localSide, lastSelectedFrontId);
            }
        }
        else
        {
            HideCallouts();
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

    // ONE canonical frontline renderer driven exclusively by WarState.ViewerSnapshot.FrontLines (no TacticalSectorGrid trace duplication).
    private void DrawCanonicalFrontLines(
        AvQuadBuffer buf, IReadOnlyList<WarFrontView> sideFronts, IReadOnlyList<WarZoneView> zones,
        IReadOnlyList<WarLinkView> links, IReadOnlyList<WarFrontLineView> fronts,
        in WarOrderPreview preview, bool projected, float factor, float px, byte localSide)
    {
        if (fronts == null || fronts.Count == 0) return;
        float minStepSq = (0.35f * px) * (0.35f * px);
        float flankOffset = 2.6f * px, flankHalfW = 1.15f * px, casingHalfW = 1.45f * px;
        byte viewerSide = localSide != 0 ? localSide : (byte)1;

        int frontCount = Math.Min(fronts.Count, MaxFrontLinks);
        for (int i = 0; i < frontCount; i++) clusterVisited[i] = false;

        for (int seed = 0; seed < frontCount && !buf.Overflowed; seed++)
        {
            if (clusterVisited[seed]) continue;
            clusterVisited[seed] = true;
            clusterIndices.Clear();
            clusterQueue.Clear();
            clusterQueue.Enqueue(seed);
            WarFrontLineView baseFl = fronts[seed];
            while (clusterQueue.Count > 0)
            {
                int cur = clusterQueue.Dequeue();
                clusterIndices.Add(cur);
                for (int cand = 0; cand < frontCount; cand++)
                {
                    if (!clusterVisited[cand] && SameSidePair(fronts[cur], fronts[cand]) && AreComponentsAdjacent(fronts[cur], fronts[cand], zones, links))
                    {
                        clusterVisited[cand] = true;
                        clusterQueue.Enqueue(cand);
                    }
                }
            }

            int worldCount;
            int count = clusterIndices.Count == 1
                ? ProjectSingleCanonicalWorld(baseFl.Points, projected, factor, minStepSq, out worldCount)
                : BuildMergedFrontPolyline(fronts, projected, factor, minStepSq, out worldCount);
            if (count < 2) continue;

            clusterLinkIds.Clear();
            for (int c = 0; c < clusterIndices.Count; c++)
            {
                int[] ids = fronts[clusterIndices[c]].LinkIds;
                if (ids != null)
                    for (int k = 0; k < ids.Length && clusterLinkIds.Count < MaxFrontLinks; k++)
                        clusterLinkIds.Add(ids[k]);
            }

            int refCount = CollectFrontLinkDirs(baseFl.SideA, baseFl.SideB, clusterLinkIds, zones, links, projected, factor);
            ComputeJointNormals(count, refCount);

            bool hasFront = TryFindFrontForCluster(sideFronts, fronts, viewerSide, in preview, out WarFrontView fv, out bool previewPosture);
            WarPosture posture = previewPosture ? preview.Posture : hasFront ? fv.Posture : WarPosture.Hold;

            if (hasFront && lastSelectedFrontId != 0 && fv.Id == lastSelectedFrontId)
                EmitRibbon(buf, count, 0f, 4.6f * px, AvTheme.Picked.ToRgba().WithAlpha(0.30f));

            if (previewPosture)
                EmitRibbon(buf, count, 0f, 4.4f * px, PreviewColor.WithAlpha(0.38f));

            Rgba sideAColor = SideColor(baseFl.SideA, localSide).WithAlpha(0.88f);
            Rgba sideBColor = baseFl.SideB != 0 ? SideColor(baseFl.SideB, localSide).WithAlpha(0.88f) : NeutralColor.WithAlpha(0.55f);
            if (posture == WarPosture.FallBack)
            {
                if (baseFl.SideA == viewerSide) sideAColor = sideAColor.WithAlpha(0.52f);
                else if (baseFl.SideB == viewerSide) sideBColor = sideBColor.WithAlpha(0.52f);
            }

            float enemySign = baseFl.SideB == viewerSide ? -1f : 1f;
            if (projected)
            {
                DrawReliefBoundary(buf, count, canonicalWorldX, canonicalWorldZ, canonicalWorldArc, 0, worldCount, -1f, sideAColor, sideBColor, posture, enemySign, projected, factor, px);
                continue;
            }

            EmitRibbon(buf, count, -flankOffset, flankHalfW, sideAColor);
            EmitRibbon(buf, count, flankOffset, flankHalfW, sideBColor);
            EmitRibbon(buf, count, 0f, casingHalfW, CasingColor);

            if (baseFl.SideB == 0 || posture == WarPosture.FallBack)
            {
                Rgba dashCol = posture == WarPosture.FallBack ? NeutralFrontCoreColor : FrontCoreColor.WithAlpha(0.82f);
                for (int i = 0; i + 1 < count; i++) DrawCappedDash(buf, polyX[i], polyY[i], polyX[i + 1], polyY[i + 1], 6f * px, 5f * px, 1.3f * px, dashCol);
                if (posture == WarPosture.FallBack)
                    DrawPostureMarks(buf, canonicalWorldX, canonicalWorldZ, canonicalWorldArc, 0, worldCount, WarPosture.FallBack, -enemySign, projected, factor, px, dashCol);
            }
            else if (posture == WarPosture.Breakthrough)
            {
                EmitRibbon(buf, count, 0f, 1.05f * px, BreakthroughCoreColor);
                DrawPostureMarks(buf, canonicalWorldX, canonicalWorldZ, canonicalWorldArc, 0, worldCount, WarPosture.Breakthrough, enemySign, projected, factor, px, BreakthroughCoreColor);
            }
            else if (posture == WarPosture.Advance)
            {
                EmitRibbon(buf, count, 0f, 0.90f * px, AttackCoreColor);
                DrawPostureMarks(buf, canonicalWorldX, canonicalWorldZ, canonicalWorldArc, 0, worldCount, WarPosture.Advance, enemySign, projected, factor, px, AttackCoreColor);
            }
            else
            {
                float entrench = hasFront ? Mathf.Clamp01(fv.EntrenchAvg01) : 0f;
                Rgba coreCol = entrench >= 0.35f ? MixRgb(FrontCoreColor, TrenchColor, 0.45f * entrench) : FrontCoreColor;
                EmitRibbon(buf, count, 0f, (entrench >= 0.35f ? 0.80f : 0.65f) * px, coreCol);
                DrawPostureMarks(buf, canonicalWorldX, canonicalWorldZ, canonicalWorldArc, 0, worldCount, WarPosture.Hold, enemySign, projected, factor, px, coreCol.WithAlpha(0.88f));
            }
        }
    }

    private int ProjectSingleCanonicalWorld(WarPoint[] points, bool projected, float factor, float minStepSq, out int worldCount)
    {
        worldCount = 0;
        if (points == null || points.Length == 0) return 0;
        int n = Math.Min(points.Length, MaxPolylinePoints);
        float arc = 0f;
        for (int i = 0; i < n; i++)
        {
            canonicalWorldX[i] = points[i].X;
            canonicalWorldZ[i] = points[i].Z;
            if (i > 0)
            {
                float dx = canonicalWorldX[i] - canonicalWorldX[i - 1];
                float dz = canonicalWorldZ[i] - canonicalWorldZ[i - 1];
                arc += Mathf.Sqrt(dx * dx + dz * dz);
            }
            canonicalWorldArc[i] = arc;
        }
        worldCount = n;
        return ProjectWorldArrays(canonicalWorldX, canonicalWorldZ, 0, n, projected, factor, minStepSq);
    }

    private int ProjectWorldArrays(float[] wx, float[] wz, int start, int len, bool projected, float factor, float minStepSq)
    {
        int count = 0;
        for (int i = 0; i < len && count < MaxPolylinePoints; i++)
        {
            if (!TryProject(projected, factor, wx[start + i], wz[start + i], out float x, out float y)) continue;
            if (count > 0 && i < len - 1)
            {
                float dx = x - polyX[count - 1], dy = y - polyY[count - 1];
                if (dx * dx + dy * dy < minStepSq) continue;
            }
            polyX[count] = x;
            polyY[count++] = y;
        }
        return count;
    }

    private void DrawReliefBoundary(
        AvQuadBuffer buf, int count, float[] wx, float[] wz, float[] wArc, int wStart, int wLen,
        float firstSide, Rgba first, Rgba second, WarPosture posture, float enemySign, bool projected, float factor, float px)
    {
        EmitRibbon(buf, count, firstSide * 0.95f * px, 0.95f * px, first);
        EmitRibbon(buf, count, -firstSide * 0.95f * px, 0.95f * px, second);
        float direction = posture == WarPosture.FallBack ? -enemySign : enemySign;
        Rgba marks = posture == WarPosture.Breakthrough ? BreakthroughCoreColor
            : posture == WarPosture.Advance ? AttackCoreColor : NeutralFrontCoreColor;
        DrawPostureMarks(buf, wx, wz, wArc, wStart, wLen, posture, direction, projected, factor, px, marks);
    }

    private static bool SameSidePair(in WarFrontLineView a, in WarFrontLineView b) =>
        Math.Min(a.SideA, a.SideB) == Math.Min(b.SideA, b.SideB) && Math.Max(a.SideA, a.SideB) == Math.Max(b.SideA, b.SideB);

    private bool AreComponentsAdjacent(in WarFrontLineView a, in WarFrontLineView b, IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links)
    {
        zoneVisitedA.Clear();
        zoneVisitedB.Clear();
        CollectComponentZones(in a, links, zoneVisitedA);
        CollectComponentZones(in b, links, zoneVisitedB);
        for (int i = 0; i < links.Count; i++)
        {
            WarLinkView l = links[i];
            if (!zoneIndexById.TryGetValue(l.ZoneA, out int ia) || !zoneIndexById.TryGetValue(l.ZoneB, out int ib)) continue;
            if (zones[ia].Owner != 0 && zones[ia].Owner == zones[ib].Owner &&
                ((zoneVisitedA.Contains(l.ZoneA) && zoneVisitedB.Contains(l.ZoneB)) || (zoneVisitedA.Contains(l.ZoneB) && zoneVisitedB.Contains(l.ZoneA))))
                return true;
        }
        if (a.Points != null && b.Points != null)
            for (int i = 0; i < a.Points.Length; i++)
                for (int j = 0; j < b.Points.Length; j++)
                {
                    float dx = a.Points[i].X - b.Points[j].X, dz = a.Points[i].Z - b.Points[j].Z;
                    if (dx * dx + dz * dz <= FrontMergeDistSqM) return true;
                }
        return false;
    }

    private void CollectComponentZones(in WarFrontLineView fl, IReadOnlyList<WarLinkView> links, HashSet<int> into)
    {
        if (fl.LinkIds == null) return;
        for (int i = 0; i < fl.LinkIds.Length; i++)
            if (linkIndexById.TryGetValue(fl.LinkIds[i], out int li))
            {
                into.Add(links[li].ZoneA);
                into.Add(links[li].ZoneB);
            }
    }

    private int BuildMergedFrontPolyline(IReadOnlyList<WarFrontLineView> fronts, bool projected, float factor, float minStepSq, out int worldCount)
    {
        worldCount = 0;
        int n = 0;
        for (int c = 0; c < clusterIndices.Count && n < MaxClusterAnchors; c++)
        {
            WarFrontLineView fl = fronts[clusterIndices[c]];
            WarPoint[] pts = fl.Points;
            if (pts == null || pts.Length == 0) continue;
            if (pts.Length == 3 && fl.LinkIds != null && fl.LinkIds.Length == 1)
            {
                worldAnchorX[n] = pts[1].X;
                worldAnchorZ[n] = pts[1].Z;
                n++;
            }
            else
            {
                int step = pts.Length > 8 ? Math.Max(1, pts.Length / 6) : 1;
                for (int p = 0; p < pts.Length && n < MaxClusterAnchors; p += step)
                {
                    worldAnchorX[n] = pts[p].X;
                    worldAnchorZ[n] = pts[p].Z;
                    n++;
                }
            }
        }
        if (n < 2) return 0;

        int start = 0;
        float bestD2 = -1f;
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                float dx = worldAnchorX[i] - worldAnchorX[j], dz = worldAnchorZ[i] - worldAnchorZ[j], d2 = dx * dx + dz * dz;
                if (d2 > bestD2) { bestD2 = d2; start = worldAnchorX[i] <= worldAnchorX[j] ? i : j; }
            }

        for (int i = 0; i < n; i++) chainUsed[i] = false;
        chainOrder[0] = start;
        chainUsed[start] = true;
        for (int s = 1; s < n; s++)
        {
            int prev = chainOrder[s - 1], pick = -1;
            float minD2 = float.MaxValue;
            for (int j = 0; j < n; j++)
            {
                if (chainUsed[j]) continue;
                float dx = worldAnchorX[prev] - worldAnchorX[j], dz = worldAnchorZ[prev] - worldAnchorZ[j], d2 = dx * dx + dz * dz;
                if (d2 < minD2) { minD2 = d2; pick = j; }
            }
            chainOrder[s] = pick;
            chainUsed[pick] = true;
        }
        if (n >= 4)
        {
            bool improved = true;
            int guard = 0;
            while (improved && guard++ < 16)
            {
                improved = false;
                for (int i = 0; i < n - 3; i++)
                {
                    int a = chainOrder[i], b = chainOrder[i + 1];
                    float ab = WorldDist(a, b);
                    for (int j = i + 2; j < n - 1; j++)
                    {
                        if (WorldDist(a, chainOrder[j]) + WorldDist(b, chainOrder[j + 1]) + 1f < ab + WorldDist(chainOrder[j], chainOrder[j + 1]))
                        {
                            Array.Reverse(chainOrder, i + 1, j - i);
                            b = chainOrder[i + 1];
                            ab = WorldDist(a, b);
                            improved = true;
                        }
                    }
                }
            }
        }

        int sCount = n;
        for (int i = 0; i < n; i++) { smoothX[i] = worldAnchorX[chainOrder[i]]; smoothZ[i] = worldAnchorZ[chainOrder[i]]; }
        if (sCount == 2)
        {
            float dx = smoothX[1] - smoothX[0], dz = smoothZ[1] - smoothZ[0], len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len > 1f)
            {
                float ext = Mathf.Min(2500f, len * 0.15f) / len;
                smoothX[2] = smoothX[1] + dx * ext;
                smoothZ[2] = smoothZ[1] + dz * ext;
                smoothX[1] = (smoothX[0] + smoothX[1]) * 0.5f;
                smoothZ[1] = (smoothZ[0] + smoothZ[1]) * 0.5f;
                sCount = 3;
            }
        }
        for (int pass = 0; pass < 2 && sCount >= 3 && sCount * 2 < MaxPolylinePoints; pass++)
        {
            int next = 0;
            polyX[next] = smoothX[0];
            polyY[next++] = smoothZ[0];
            for (int i = 0; i < sCount - 1 && next + 2 < MaxPolylinePoints; i++)
            {
                float x0 = smoothX[i], z0 = smoothZ[i], x1 = smoothX[i + 1], z1 = smoothZ[i + 1];
                if (i > 0) { polyX[next] = 0.75f * x0 + 0.25f * x1; polyY[next++] = 0.75f * z0 + 0.25f * z1; }
                if (i + 1 < sCount - 1) { polyX[next] = 0.25f * x0 + 0.75f * x1; polyY[next++] = 0.25f * z0 + 0.75f * z1; }
            }
            polyX[next] = smoothX[sCount - 1];
            polyY[next++] = smoothZ[sCount - 1];
            sCount = next;
            for (int i = 0; i < sCount; i++) { smoothX[i] = polyX[i]; smoothZ[i] = polyY[i]; }
        }

        int outCount = 0;
        float arc = 0f;
        worldCount = Math.Min(sCount, MaxPolylinePoints);
        for (int i = 0; i < worldCount; i++)
        {
            canonicalWorldX[i] = smoothX[i];
            canonicalWorldZ[i] = smoothZ[i];
            if (i > 0)
            {
                float dx = canonicalWorldX[i] - canonicalWorldX[i - 1], dz = canonicalWorldZ[i] - canonicalWorldZ[i - 1];
                arc += Mathf.Sqrt(dx * dx + dz * dz);
            }
            canonicalWorldArc[i] = arc;
        }
        for (int i = 0; i < sCount && outCount < MaxPolylinePoints; i++)
        {
            if (!TryProject(projected, factor, smoothX[i], smoothZ[i], out float x, out float y)) continue;
            if (outCount > 0 && i < sCount - 1)
            {
                float dx = x - polyX[outCount - 1], dy = y - polyY[outCount - 1];
                if (dx * dx + dy * dy < minStepSq) continue;
            }
            polyX[outCount] = x;
            polyY[outCount++] = y;
        }
        return outCount;
    }

    private float WorldDist(int a, int b)
    {
        float dx = worldAnchorX[a] - worldAnchorX[b], dz = worldAnchorZ[a] - worldAnchorZ[b];
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private bool TryFindFrontForCluster(
        IReadOnlyList<WarFrontView> fronts, IReadOnlyList<WarFrontLineView> lines,
        byte preferredSide, in WarOrderPreview preview,
        out WarFrontView match, out bool previewPosture)
    {
        match = default;
        previewPosture = false;
        bool found = false;
        for (int c = 0; c < clusterIndices.Count; c++)
        {
            if (!TryFindFrontForComponent(fronts, lines[clusterIndices[c]].ComponentId, preferredSide, out WarFrontView cand)) continue;
            if (!found || ((cand.Posture == WarPosture.Advance || cand.Posture == WarPosture.Breakthrough) &&
                           match.Posture != WarPosture.Advance && match.Posture != WarPosture.Breakthrough))
            {
                match = cand;
                found = true;
            }
            if (preview.Valid && preview.FrontId == cand.Id)
            {
                previewPosture = preview.Verb is WarVerbKind.Posture or WarVerbKind.Directive;
                match = cand;
                return true;
            }
        }
        return found;
    }

    private static bool TryFindFrontForComponent(IReadOnlyList<WarFrontView> fronts, int componentId, byte preferredSide, out WarFrontView match)
    {
        bool foundAny = false;
        match = default;
        for (int i = 0; i < fronts.Count; i++)
        {
            if (fronts[i].ComponentId != componentId) continue;
            if (fronts[i].Side == preferredSide) { match = fronts[i]; return true; }
            if (!foundAny) { match = fronts[i]; foundAny = true; }
        }
        return foundAny;
    }

    private void DrawTrenches(AvQuadBuffer buf, IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links, bool projected, float factor, float px)
    {
        for (int i = 0; i < links.Count && !buf.Overflowed; i++)
        {
            WarLinkView link = links[i];
            if (link.IsSeaOrAirFallback || link.EntrenchProgress <= 0.10f) continue;
            if (!zoneIndexById.TryGetValue(link.ZoneA, out int ia) || !zoneIndexById.TryGetValue(link.ZoneB, out int ib)) continue;
            int ptCount = BuildLinkPolyline(in link, true, true, zones, ia, ib, projected, factor, 0f);
            if (ptCount < 2) continue;

            float ratio = zones[ia].Strength + zones[ib].Strength > 0.01f
                ? Mathf.Clamp(zones[ia].Strength / (zones[ia].Strength + zones[ib].Strength), 0.15f, 0.85f)
                : 0.5f;
            SamplePolyline(ptCount, ratio, out float cx, out float cy, out float tx, out float ty);
            float nx = -ty, ny = tx, span = 6.5f * px;
            int teeth = link.EntrenchProgress >= 0.70f ? 5 : link.EntrenchProgress >= 0.40f ? 4 : 3;
            for (int t = 0; t < teeth; t++)
            {
                float off = (t - (teeth - 1) * 0.5f) * span, bx = cx + nx * off, by = cy + ny * off;
                float ax = bx - tx * (2.8f * px), ay = by - ty * (2.8f * px);
                float dx = bx + tx * (2.8f * px), dy = by + ty * (2.8f * px);
                AvStrokes.Line(buf, ax, ay, dx, dy, 2.5f * px, CasingColor);
                AvStrokes.Line(buf, dx - nx * (1.8f * px), dy - ny * (1.8f * px), dx + nx * (1.8f * px), dy + ny * (1.8f * px), 2.3f * px, CasingColor);
            }
            for (int t = 0; t < teeth; t++)
            {
                float off = (t - (teeth - 1) * 0.5f) * span, bx = cx + nx * off, by = cy + ny * off;
                float ax = bx - tx * (2.8f * px), ay = by - ty * (2.8f * px);
                float dx = bx + tx * (2.8f * px), dy = by + ty * (2.8f * px);
                AvStrokes.Line(buf, ax, ay, dx, dy, 1.4f * px, TrenchColor);
                AvStrokes.Line(buf, dx - nx * (1.8f * px), dy - ny * (1.8f * px), dx + nx * (1.8f * px), dy + ny * (1.8f * px), 1.2f * px, TrenchColor);
            }
        }
    }

    private void DrawPostureMarks(
        AvQuadBuffer buf, float[] wx, float[] wz, float[] wArc, int wStart, int wLen,
        WarPosture posture, float dirSign, bool projected, float factor, float px, Rgba color)
    {
        if (wLen < 2) return;
        float totalMeters = wArc[wStart + wLen - 1];
        if (totalMeters < 50f) return;

        float metersPerPx = projected
            ? EstimateProjectedMetersPerPx(wx, wz, wStart, wLen, factor, px)
            : px / Mathf.Max(1e-6f, factor);
        if (metersPerPx <= 0f || !float.IsFinite(metersPerPx)) return;

        const float baseMeters = 250f;
        float desiredScreenPx = posture == WarPosture.Breakthrough ? 24f
            : posture == WarPosture.Advance ? 28f
            : posture == WarPosture.FallBack ? 30f : 24f;
        float targetMeters = desiredScreenPx * metersPerPx;
        float logVal = Mathf.Log(Mathf.Max(1f, targetMeters / baseMeters), 2f);
        int octave = Mathf.FloorToInt(logVal);
        float frac = logVal - octave;
        float stepMeters = baseMeters * Mathf.Pow(2f, octave);
        float oddAlpha = 1f - Mathf.SmoothStep(0.35f, 0.95f, frac);

        int seg = 0;
        for (int n = 1; !buf.Overflowed; n++)
        {
            float s = n * stepMeters;
            if (s >= totalMeters - stepMeters * 0.2f) break;

            float alpha = (n & 1) != 0 ? oddAlpha : 1f;
            if (alpha < 0.02f) continue;

            while (seg + 1 < wLen - 1 && wArc[wStart + seg + 1] < s) seg++;
            float s0 = wArc[wStart + seg], s1 = wArc[wStart + seg + 1];
            float segLen = Mathf.Max(0.01f, s1 - s0);
            float t = Mathf.Clamp01((s - s0) / segLen);

            float mxW = Mathf.Lerp(wx[wStart + seg], wx[wStart + seg + 1], t);
            float mzW = Mathf.Lerp(wz[wStart + seg], wz[wStart + seg + 1], t);
            float txW = (wx[wStart + seg + 1] - wx[wStart + seg]) / segLen;
            float tzW = (wz[wStart + seg + 1] - wz[wStart + seg]) / segLen;

            if (!TryProject(projected, factor, mxW, mzW, out float mx, out float my) ||
                !TryProject(projected, factor, mxW + txW * 100f, mzW + tzW * 100f, out float ax, out float ay))
                continue;

            float dx = ax - mx, dy = ay - my, len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f) continue;
            float nx = (-dy / len) * dirSign, ny = (dx / len) * dirSign;

            Rgba casing = CasingColor.WithAlpha(CasingColor.A * alpha);
            Rgba ink = color.WithAlpha(color.A * alpha);
            if (posture == WarPosture.Advance || posture == WarPosture.Breakthrough)
            {
                float cx = mx + nx * (2.6f * px), cy = my + ny * (2.6f * px);
                float deg = Mathf.Atan2(ny, nx) * Mathf.Rad2Deg;
                AvStrokes.Chevron(buf, cx, cy, 5.6f * px, deg, 2.35f * px, casing);
                AvStrokes.Chevron(buf, cx, cy, 5.2f * px, deg, 1.35f * px, ink);
                if (posture == WarPosture.Breakthrough)
                {
                    float cx2 = cx + nx * (3.4f * px), cy2 = cy + ny * (3.4f * px);
                    AvStrokes.Chevron(buf, cx2, cy2, 4.8f * px, deg, 1.3f * px, ink);
                }
            }
            else
            {
                float barbLen = posture == WarPosture.FallBack ? 2.6f * px : 3.2f * px;
                float x0 = mx + nx * (1.1f * px), y0 = my + ny * (1.1f * px);
                float x1 = mx + nx * (1.1f * px + barbLen), y1 = my + ny * (1.1f * px + barbLen);
                AvStrokes.Line(buf, x0, y0, x1, y1, 2.25f * px, casing);
                AvStrokes.Line(buf, x0, y0, x1, y1, 1.25f * px, ink);
            }
        }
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

    private int CollectFrontLinkDirs(byte sideA, byte sideB, List<int> linkIds, IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links, bool projected, float factor)
    {
        int refCount = 0;
        for (int i = 0; i < linkIds.Count && refCount < MaxFrontLinks; i++)
        {
            if (!linkIndexById.TryGetValue(linkIds[i], out int li)) continue;
            WarLinkView link = links[li];
            if (!zoneIndexById.TryGetValue(link.ZoneA, out int ia) || !zoneIndexById.TryGetValue(link.ZoneB, out int ib)) continue;
            WarZoneView za = zones[ia], zb = zones[ib], fromZone, toZone;
            if (za.Owner == sideA && zb.Owner == sideB) { fromZone = za; toZone = zb; }
            else if (zb.Owner == sideA && za.Owner == sideB) { fromZone = zb; toZone = za; }
            else continue;
            if (!TryProject(projected, factor, fromZone.X, fromZone.Z, out float fx, out float fy) ||
                !TryProject(projected, factor, toZone.X, toZone.Z, out float tx, out float ty)) continue;
            float dx = tx - fx, dy = ty - fy, len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f) continue;
            linkMidX[refCount] = (fx + tx) * 0.5f;
            linkMidY[refCount] = (fy + ty) * 0.5f;
            linkDirX[refCount] = dx / len;
            linkDirY[refCount++] = dy / len;
        }
        return refCount;
    }

    private void ComputeJointNormals(int count, int refCount)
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
        if (refCount <= 0) return;

        float vote = 0f;
        for (int i = 0; i < count; i++)
        {
            int best = 0;
            float bestD2 = float.MaxValue;
            for (int r = 0; r < refCount; r++)
            {
                float dx = polyX[i] - linkMidX[r], dy = polyY[i] - linkMidY[r], d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; best = r; }
            }
            vote += normX[i] * linkDirX[best] + normY[i] * linkDirY[best];
        }
        if (vote < 0f) for (int i = 0; i < count; i++) { normX[i] = -normX[i]; normY[i] = -normY[i]; }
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

    private void DrawFrontHqStars(AvQuadBuffer buf, IReadOnlyList<WarFrontView> fronts, IReadOnlyList<WarZoneView> zones, float gameTime, bool projected, float factor, float px, byte localSide)
    {
        for (int i = 0; i < fronts.Count && !buf.Overflowed; i++)
        {
            WarFrontView f = fronts[i];
            if (f.HqZoneId == 0 || !zoneIndexById.TryGetValue(f.HqZoneId, out int zi) || !TryProject(projected, factor, zones[zi].X, zones[zi].Z, out float zx, out float zy)) continue;
            float sx = zx + 11.5f * px, sy = zy + 10.5f * px;
            bool alive = f.HqAlive && gameTime >= f.FrozenUntilGameTime;
            if (f.Side == localSide && f.Directive.Priority == WarPriority.Main)
                AvStrokes.Ring(buf, sx, sy, 7f * px, 14, 1.4f * px, AttackCoreColor);
            DrawStar(buf, sx, sy, 5.2f * px, 1.8f * px, CasingColor);
            DrawStar(buf, sx, sy, 4.4f * px, 1.15f * px, alive ? SideColor(f.Side, localSide) : HostileColor.WithAlpha(0.82f));
            if (!alive)
            {
                AvStrokes.Line(buf, sx - 4.5f * px, sy - 4.5f * px, sx + 4.5f * px, sy + 4.5f * px, 1.3f * px, HostileColor);
                AvStrokes.Line(buf, sx - 4.5f * px, sy + 4.5f * px, sx + 4.5f * px, sy - 4.5f * px, 1.3f * px, HostileColor);
            }
        }
    }

    private void DrawPlayerDrawnFronts(AvQuadBuffer buf, IReadOnlyList<WarFrontView> fronts, bool projected, float factor, float px, byte localSide)
    {
        if (fronts == null || fronts.Count == 0) return;
        float minStepSq = (1.5f * px) * (1.5f * px);
        for (int i = 0; i < fronts.Count && !buf.Overflowed; i++)
        {
            WarFrontView f = fronts[i];
            if (!f.IsPlayerDrawn || f.ControlPoints == null || f.ControlPoints.Length < 2) continue;
            if (localSide != 0 && f.Side != localSide) continue;
            int count = ProjectPolyline(f.ControlPoints, projected, factor, minStepSq);
            if (count < 2) continue;

            bool selected = lastSelectedFrontId != 0 && f.Id == lastSelectedFrontId;
            Rgba sideCol = SideColor(f.Side, localSide);
            Rgba lineCol = f.IsFallbackLine ? MixRgb(sideCol, BuildUpBarColor, 0.45f).WithAlpha(0.92f) : sideCol.WithAlpha(0.95f);

            ComputeJointNormals(count, 0);
            if (selected) EmitRibbon(buf, count, 0f, 5.0f * px, AvTheme.Picked.ToRgba().WithAlpha(0.32f));
            EmitRibbon(buf, count, 0f, (f.IsFallbackLine ? 2.2f : 2.8f) * px, CasingColor.WithAlpha(0.86f));

            if (f.IsFallbackLine)
            {
                for (int k = 0; k + 1 < count; k++)
                    DrawCappedDash(buf, polyX[k], polyY[k], polyX[k + 1], polyY[k + 1], 7f * px, 4.5f * px, 2.0f * px, lineCol);
            }
            else
            {
                EmitRibbon(buf, count, 0f, 1.55f * px, lineCol);
                if (f.ExecutePlan)
                {
                    int step = Math.Max(1, count / 5);
                    for (int k = step; k + 1 < count; k += step)
                        DrawShaftChevron(buf, k, 4.5f * px, 1.15f * px, AttackCoreColor.WithAlpha(0.92f));
                }
            }

            if (f.EntrenchAvg01 >= 0.25f)
            {
                Rgba trenchInk = MixRgb(lineCol, TrenchColor, 0.65f);
                for (int k = 1; k < count - 1; k += Math.Max(1, count / 6))
                {
                    float tx = polyX[k], ty = polyY[k];
                    AvStrokes.Line(buf, tx - normX[k] * (3.2f * px), ty - normY[k] * (3.2f * px),
                        tx + normX[k] * (3.2f * px), ty + normY[k] * (3.2f * px), 1.3f * px, trenchInk);
                }
            }

            float nodeR = (selected ? 3.4f : 2.4f) * px;
            Rgba nodeCol = selected ? AvTheme.Picked.ToRgba() : FrontCoreColor;
            AvStrokes.Diamond(buf, polyX[0], polyY[0], nodeR, 1.2f * px, nodeCol);
            AvStrokes.Diamond(buf, polyX[count - 1], polyY[count - 1], nodeR, 1.2f * px, nodeCol);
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

        if (size > 1) DrawNumber(buf, size, cx, cy, px, FrontCoreColor);
        else
        {
            DrawGroupTemplateGlyph(buf, g.Template, cx, cy, halfW, halfH, px, FrontCoreColor);

            // Mission / settled-hold corner pip (top-right).
            if (g.Mission == WarGroupMission.Garrison || g.Mission == WarGroupMission.Fallback || g.IsSettledHold)
            {
                Rgba pipCol = g.Mission == WarGroupMission.Garrison ? ReadyGoodColor
                    : g.Mission == WarGroupMission.Fallback ? BuildUpBarColor : TrenchColor;
                AvStrokes.Fill(buf, cx + halfW - 2.6f * px, cy + halfH - 2.6f * px, 2.6f * px, 2.6f * px, pipCol);
            }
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
        else if (activity == WarGroupActivity.Assault) AvStrokes.Chevron(buf, cx, cy, 2f * r, 90f, w, BreakthroughCoreColor);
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
                AvStrokes.Cross(buf, cx, cy, 4.6f * px, 1.35f * px, FrontCoreColor);
            }
            else
            {
                AvStrokes.Chevron(buf, cx, cy, 8.2f * px, deg, 2.6f * px, CasingColor);
                AvStrokes.Chevron(buf, cx, cy, 7.6f * px, deg, 1.5f * px, accent);
                AvStrokes.Chevron(buf, cx, cy, 4.4f * px, deg, 1.1f * px, FrontCoreColor);
            }

            // Formation count pips underneath (up to 6).
            int pips = Math.Clamp(p.AliveCount, 1, 6);
            float pipSpan = (pips - 1) * 2.6f * px;
            float py = cy - 8.6f * px;
            for (int k = 0; k < pips; k++)
            {
                float pxAt = cx - pipSpan * 0.5f + k * 2.6f * px;
                AvStrokes.Fill(buf, pxAt - 0.9f * px, py - 0.9f * px, 1.8f * px, 1.8f * px, FrontCoreColor);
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
                    g.AttachmentKind is WarGeneralAttachmentKind.Factory or WarGeneralAttachmentKind.City &&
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
                    AvStrokes.Chevron(buf, cx, cy, 5.2f * px, g.Status == WarGeneralStatus.InTransitAir ? 90f : 0f, 1.4f * px, FrontCoreColor);
                }
                else
                {
                    AvStrokes.Diamond(buf, cx, cy, 7.6f * px, 2.2f * px, CasingColor);
                    AvStrokes.Diamond(buf, cx, cy, 7.2f * px, 1.35f * px, accent);
                    DrawStar(buf, cx, cy, 4.2f * px, 1.2f * px, accent);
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
                DrawStar(buf, cx, cy, 4.5f * px, 1.3f * px, AttackCoreColor);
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
                TryParseOpsSourceSide(eff.SourceId, out byte actorSide) && actorSide != localSide)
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
                !WarMapRoute.TryResolve(in snapshot, off.FrontId, off.Side, off.PathZoneIds, out WarMapRoute route)) continue;
            if (!TryProject(projected, factor, route.Source.X, route.Source.Z, out float sx, out float sy) ||
                !TryProject(projected, factor, route.Target.X, route.Target.Z, out float ex, out float ey) ||
                !TryBuildCurvedArrow(sx, sy, ex, ey, off.Side == 1 ? 0.11f : -0.11f, px, out float bx, out float by, out float tipDx, out float tipDy)) continue;

            Rgba sideColor = SideColor(off.Side, localSide);
            if (off.Phase == WarOffensivePhase.Attack || off.Phase == WarOffensivePhase.BuildUp)
                DrawStaffMapArrow(buf, off.Phase == WarOffensivePhase.Attack, bx, by, tipDx, tipDy, sideColor, px);
            else DrawDashedCurveArrow(buf, bx, by, tipDx, tipDy, MixRgb(sideColor, BuildUpBarColor, 0.35f).WithAlpha(0.48f), px);

            if (off.Phase == WarOffensivePhase.BuildUp || off.Phase == WarOffensivePhase.Attack)
                DrawProgressBar(buf, polyX[4], polyY[4] - 8f * px, 20f * px, 3.0f * px, off.Progress, off.Phase == WarOffensivePhase.BuildUp ? BuildUpBarColor : sideColor, px);
            DrawFollowOnAxis(buf, snapshot.Zones, off.PathZoneIds, route.Step, ex, ey, projected, factor, sideColor.WithAlpha(0.45f), px);
        }

        for (int i = 0; i < snapshot.Fronts.Count && !buf.Overflowed; i++)
        {
            WarFrontView f = snapshot.Fronts[i];
            if (f.Side != localSide || f.Directive.Intent != WarIntent.Secure ||
                !zoneIndexById.TryGetValue(f.Directive.ObjectiveId, out int zi)) continue;
            WarZoneView objective = snapshot.Zones[zi];
            if (objective.Owner == localSide || !TryProject(projected, factor, objective.X, objective.Z, out float cx, out float cy)) continue;
            Rgba mark = f.Directive.Priority == WarPriority.Main ? AttackCoreColor : FriendlyColor;
            AvStrokes.Ring(buf, cx, cy, 15f * px, 20, 1.4f * px, mark);
        }
    }

    private void DrawOrderPreview(AvQuadBuffer buf, in WarSnapshotView snapshot, IReadOnlyList<WarZoneView> zones, in WarOrderPreview preview, bool projected, float factor, float px, byte localSide)
    {
        if (!preview.Valid || buf.Overflowed || localSide == 0) return;
        Rgba ghost = preview.HasGapWarning ? PreviewWarnColor : PreviewColor;

        if (preview.Verb is WarVerbKind.Offensive or WarVerbKind.Directive)
        {
            if (zoneIndexById.TryGetValue(preview.TargetZoneId, out int finalIdx) &&
                TryProject(projected, factor, zones[finalIdx].X, zones[finalIdx].Z, out float cx, out float cy))
                AvStrokes.DashedRing(buf, cx, cy, 18f * px, 12, 0.55f, 1.8f * px, ghost);
            if (!WarMapRoute.TryResolve(in snapshot, preview.FrontId, localSide, preview.PathZoneIds, out WarMapRoute route) ||
                !TryProject(projected, factor, route.Source.X, route.Source.Z, out float sx, out float sy) ||
                !TryProject(projected, factor, route.Target.X, route.Target.Z, out float ex, out float ey) ||
                !TryBuildCurvedArrow(sx, sy, ex, ey, 0.14f, px, out float bx, out float by, out float tipDx, out float tipDy)) return;
            DrawDashedCurveArrow(buf, bx, by, tipDx, tipDy, ghost, px);
            DrawFollowOnAxis(buf, zones, preview.PathZoneIds, route.Step, ex, ey, projected, factor, ghost.WithAlpha(0.70f), px);
        }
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
                AvStrokes.Cross(buf, cx, cy, 4.2f * px, 1.25f * px, FrontCoreColor.WithAlpha(alpha));
        }
    }

    private void TickWarFeedbackAndChip(float now)
    {
        WarSnapshotView snap = WarState.ViewerSnapshot;
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        IReadOnlyList<WarOffensiveView> offs = snap.Offensives;
        IReadOnlyList<WarEffectView> effects = snap.Effects;
        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;

        WarAirPackageView[] airPackages = snap.AirPackages;

        byte localSide = WarState.LocalSide;
        if (localSide != reportSide) { reports.Reset(); reportSide = localSide; }
        if (localSide == 0) { ReleaseZoneChip(); feedbackSeeded = false; return; }

        if (!feedbackSeeded)
        {
            feedbackSeeded = true;
            for (int i = 0; i < zones.Count; i++) seenZoneOwners[zones[i].Id] = zones[i].Owner;
            for (int i = 0; i < fronts.Count; i++) seenFrontHqAlive[fronts[i].Id] = fronts[i].HqAlive;
            for (int i = 0; i < offs.Count; i++) seenOffPhases[offs[i].Id] = offs[i].Phase;
            if (airPackages != null)
                for (int i = 0; i < airPackages.Length; i++)
                    if (airPackages[i].Side == localSide) seenAirPhases[airPackages[i].Id] = airPackages[i].Phase;
            for (int i = 0; i < effects.Count; i++) seenEffectIds.Add(effects[i].Id);
            for (int i = 0; i < sites.Count; i++)
            {
                if (sites[i].Side != localSide) continue;
                seenSiteActions[sites[i].Id] = OpsAtWork(sites[i]);
            }
        }
        else
        {
            for (int i = 0; i < zones.Count; i++)
            {
                WarZoneView z = zones[i];
                if (seenZoneOwners.TryGetValue(z.Id, out byte prev) && prev != z.Owner)
                {
                    bool ours = z.Owner == localSide;
                    string zn = string.IsNullOrEmpty(z.Name) ? "Sector " + z.Id : z.Name;
                    EmitJuice(now, "war:cap:" + z.Id + ":" + z.Owner, "theater", ours ? HudTone.Ready : HudTone.Warning, ours ? zn + " SECURED!" : zn + " LOST!",
                        ours ? zn + " captured by our ground forces." : "Hostile forces captured " + zn + ".", ours ? AvUiCue.Confirm : AvUiCue.Caution);
                }
                seenZoneOwners[z.Id] = z.Owner;
            }
            for (int i = 0; i < fronts.Count; i++)
            {
                WarFrontView f = fronts[i];
                if (seenFrontHqAlive.TryGetValue(f.Id, out bool wasAlive) && wasAlive && !f.HqAlive)
                {
                    bool ours = f.Side == localSide;
                    string who = string.IsNullOrEmpty(f.CommanderName) ? "Front " + f.Id : f.CommanderName;
                    EmitJuice(now, "war:hq:" + f.Id, "theater", ours ? HudTone.Warning : HudTone.Ready, ours ? "FRIENDLY HQ DESTROYED!" : "ENEMY HQ DESTROYED!",
                        (ours ? "Command lost contact with " : "Confirmed kill on ") + who + " HQ.", ours ? AvUiCue.Caution : AvUiCue.Confirm);
                }
                seenFrontHqAlive[f.Id] = f.HqAlive;
            }
            for (int i = 0; i < offs.Count; i++)
            {
                WarOffensiveView o = offs[i];
                bool had = seenOffPhases.TryGetValue(o.Id, out WarOffensivePhase prevPhase);
                if ((o.Phase == WarOffensivePhase.BuildUp || o.Phase == WarOffensivePhase.Attack) && (!had || prevPhase != o.Phase) &&
                    WarMapRoute.TryNext(in snap, o.Side, o.PathZoneIds, out _, out WarZoneView target))
                {
                    string tgt = ZoneName(in target);
                    string kind = o.IsAirAssault ? "AIR ASSAULT" : o.Phase == WarOffensivePhase.Attack ? "OFFENSIVE" : "BUILDUP";
                    bool ours = o.Side == localSide;
                    EmitJuice(now, "war:off:" + o.Id + ":" + o.Phase, "theater", ours ? HudTone.Ready : HudTone.Caution,
                        (ours ? "OUR " : "HOSTILE ") + kind + ": " + tgt, (ours ? "Friendly " : "Enemy ") + kind.ToLowerInvariant() + " targeting " + tgt + ".", AvUiCue.Engage);
                }
                seenOffPhases[o.Id] = o.Phase;
            }
            if (airPackages != null)
            {
                for (int i = 0; i < airPackages.Length; i++)
                {
                    WarAirPackageView p = airPackages[i];
                    if (p.Side != localSide || p.AliveCount <= 0) continue;
                    bool had = seenAirPhases.TryGetValue(p.Id, out WarAirPhase prevAir);
                    if ((!had || prevAir != p.Phase) && (p.Phase == WarAirPhase.Launching || p.Phase == WarAirPhase.OnStation))
                    {
                        if (ChatterBus.Active)
                        {
                            string cs = string.IsNullOrEmpty(p.Callsign) ? "AIR OPS" : p.Callsign.ToUpperInvariant();
                            ChatterSpeaker spk = ChatterBus.Station(ChatterNet.Command, cs);
                            if (spk != null)
                            {
                                string verb = p.Phase == WarAirPhase.Launching ? "launching" : "on station";
                                string line = cs + ", " + p.AliveCount.ToString(CultureInfo.InvariantCulture) + "x " + AirPackageShort(p.Kind) + " " + verb + ".";
                                ChatterBus.Say(spk, "war:air:" + p.Id + ":" + (int)p.Phase, line, ChatterPriority.Tactical);
                            }
                        }
                    }
                    seenAirPhases[p.Id] = p.Phase;
                }
            }
            for (int i = 0; i < effects.Count; i++)
            {
                WarEffectView e = effects[i];
                if (!seenEffectIds.Add(e.Id) || e.UntilGameTime <= snap.GameTime) continue;
                if (!ShouldReportEffectToSide(in e, zones, localSide, out bool ours)) continue;
                if (TryOpsChatter(e.Label ?? string.Empty, ours, out string t, out string l))
                    EmitJuice(now, "war:eff:" + e.Id, "ops", HudTone.Caution, t, l, ours ? AvUiCue.Engage : AvUiCue.Caution);
            }
            for (int i = 0; i < sites.Count; i++)
            {
                WarOpsSiteView s = sites[i];
                // FOW guard: never leak hostile OPS site activations onto friendly radio or HUD.
                if (s.Side != localSide) continue;
                string act = OpsAtWork(s);
                // The pilot who called it hears from the FOB itself.
                if (seenSiteActions.TryGetValue(s.Id, out string prevAct) && act.Length > 0 && !string.Equals(act, prevAct, StringComparison.Ordinal) && !WarState.OwnOpsSite(s.Id))
                    EmitJuice(now, "war:site:" + s.Id + ":" + act, "ops", HudTone.Info, "OPS ACTIVE: " + act.ToUpperInvariant(), null, AvUiCue.Engage);
                seenSiteActions[s.Id] = act;
            }
        }
        ReportGroups(snap.Groups, zones, localSide, now);
        UpdatePilotZoneChip(in snap, localSide);
    }

    /// <summary>The mission a site is carrying out; empty while its truck or team is still on the way.</summary>
    private static string OpsAtWork(in WarOpsSiteView s) => s.Stage == 1 ? string.Empty : s.ActiveActionLabel;

    private static bool TryParseOpsSourceSide(string sourceId, out byte side)
    {
        side = 0;
        if (string.IsNullOrEmpty(sourceId) || !sourceId.StartsWith("ops:", StringComparison.Ordinal)) return false;
        int end = sourceId.IndexOf(':', 4);
        if (end <= 4) return false;
        if (byte.TryParse(sourceId.Substring(4, end - 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte parsed) && parsed != 0)
        {
            side = parsed;
            return true;
        }
        return false;
    }

    private static bool ShouldReportEffectToSide(in WarEffectView e, IReadOnlyList<WarZoneView> zones, byte localSide, out bool ours)
    {
        ours = false;
        if (localSide == 0) return false;
        if (TryParseOpsSourceSide(e.SourceId, out byte actorSide))
        {
            ours = actorSide == localSide;
            if (ours) return true;
            // Enemy op: only report overt effects hitting our own zone or side (never covert SOF recon/lase).
            string lbl = e.Label ?? string.Empty;
            if (lbl == "sof_watch" || lbl == "sof_lase" || lbl == "recon_odds" || lbl == "mover_strike")
                return false;
            if (e.TargetKind == WarEffectTargetKind.Side) return e.TargetId == localSide;
            if (e.TargetKind == WarEffectTargetKind.Zone && zones != null)
            {
                for (int i = 0; i < zones.Count; i++)
                    if (zones[i].Id == e.TargetId) return zones[i].Owner == localSide;
            }
            return false;
        }
        return true;
    }

    private static string AirPackageShort(WarAirPackageKind kind) => kind switch
    {
        WarAirPackageKind.CapSweep => "CAP",
        WarAirPackageKind.CasStrike => "CAS",
        WarAirPackageKind.Sead => "SEAD",
        WarAirPackageKind.EscortedStrike => "STRIKE",
        WarAirPackageKind.HeloAttack => "HELO",
        WarAirPackageKind.HeloGunshipEscort => "ESCORT",
        WarAirPackageKind.HeloAirAssault => "AIR ASSAULT",
        _ => "AIR",
    };

    private void EmitJuice(float now, string key, string channel, HudTone tone, string notice, string radioLine, AvUiCue cue)
    {
        if (notice != null && HudBus.Bound) HudBus.Notice(channel, tone, notice, null);
        if (radioLine != null && ChatterBus.Active)
        {
            ChatterSpeaker spk = ChatterBus.Station(ChatterNet.Command, "COMMAND");
            if (spk != null) ChatterBus.Say(spk, key, radioLine, ChatterPriority.Tactical);
        }
        if (now >= nextSoundAt) { nextSoundAt = now + 2.0f; AvUiSound.Play(cue); }
    }

    /// <summary>What COMMAND says of an ability: a radio line for the side that called it, a warning as well for the side under it.</summary>
    private static bool TryOpsChatter(string tag, bool ours, out string notice, out string line)
    {
        (notice, line) = tag switch
        {
            "barrage" => ours ? (null, "Steel rain inbound on target grid.") : ("INCOMING ARTILLERY", "Shells inbound on our line. Heads down."),
            "precision_strike" => ours ? (null, "Guided strike inbound on target grid.") : ("INCOMING GUIDED ROUND", "Guided round inbound on our line."),
            "orbital_rod" => ours ? (null, "Rod impact on target grid.") : ("ORBITAL ROD IMPACT", "Orbital strike on our line."),
            "smoke_emp" => ours ? (null, "EMP screen going up over grid.") : ("INCOMING SMOKE / EMP", "EMP round inbound. Sensors are going out."),
            "asat_launch" => (null, ours ? "Hostile satellite is down." : "We lost the satellite."),
            "radar_jam" => ours ? (null, "Music on. Hostile radars degraded.") : ("RADARS JAMMED", "Our radars are jammed. Fly on eyes."),
            "ad_net_down" => ours ? (null, "Enemy SAM net is down.") : ("AIR DEFENSE NET DOWN", "Our SAM net is down. No launches."),
            "comms_blackout" => ours ? (null, "Enemy C2 is off the air.") : ("COMMS BLACKOUT", "Datalink is out in that sector."),
            "sof_lase" => (null, "Ground team lasing target."),
            "sof_sabotage" => ours ? (null, "Special forces hit enemy logistics.") : ("SABOTAGE", "Saboteurs hit our supply."),
            "sof_watch" => (null, "Forward recon team on station."),
            _ => ((string)null, (string)null),
        };
        return line != null;
    }

    private void ReportGroups(WarGroupView[] groups, IReadOnlyList<WarZoneView> zones, byte localSide, float now)
    {
        for (int i = 0; i < groups.Length; i++)
            if (groups[i].Side == localSide) reports.Group(in groups[i]);
        for (int i = 0; i < zones.Count; i++)
            if (zones[i].Owner == localSide) reports.Town(zones[i]);
        if (!reports.TryTake(now, out GroupReport report) || zones.Count == 0) return;

        int near = 0;
        float best = float.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            float dx = zones[i].X - report.X, dz = zones[i].Z - report.Z, d2 = dx * dx + dz * dz;
            if (d2 < best) { best = d2; near = i; }
        }
        CommandOverlayState.TacticalLog.Radio(report.Line(ZoneName(zones[near])));
        CommandOverlayState.EmitOrderPing(report.X, report.Z, 2);
    }

    private void ReleaseZoneChip()
    {
        zoneChipHandle?.Release();
        zoneChipHandle = null;
    }

    private void UpdatePilotZoneChip(in WarSnapshotView snapshot, byte localSide)
    {
        if (!HudBus.Bound || !GameManager.GetLocalAircraft(out Aircraft ac) || ac == null || ac.disabled || ac.HasEjected())
        { ReleaseZoneChip(); return; }

        IReadOnlyList<WarZoneView> zones = snapshot.Zones;
        GlobalPosition pos = ac.GlobalPosition();
        int bestIdx = -1;
        float bestDistSq = float.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            float dx = z.X - pos.x, dz = z.Z - pos.z, d2 = dx * dx + dz * dz, maxR = Mathf.Max(z.RadiusM * 2.2f, 9000f);
            if (d2 <= maxR * maxR && d2 < bestDistSq) { bestDistSq = d2; bestIdx = i; }
        }
        if (bestIdx < 0) { ReleaseZoneChip(); return; }

        WarZoneView zv = zones[bestIdx];
        zoneChipHandle ??= HudBus.Acquire(this, "theater", "zone_strength");
        if (zoneChipHandle == null) return;

        string ownerTag = zv.Owner == 0 ? "NEUTRAL" : zv.Owner == localSide ? "FRIENDLY" : "HOSTILE";
        string zName = ZoneName(in zv).ToUpperInvariant();
        string text = zName + " · " + ownerTag + " " + Mathf.RoundToInt(Mathf.Clamp01(zv.Strength) * 100f).ToString(CultureInfo.InvariantCulture) + "%";
        string detail = zv.CandidateOwner != zv.Owner && zv.CaptureHoldSeconds > 0f ? "CONTESTED"
            : zv.Owner != 0 && zv.Supply <= 0.10f ? "CUT OFF!"
            : "SUP " + Mathf.RoundToInt(Mathf.Clamp01(zv.Supply) * 100f).ToString(CultureInfo.InvariantCulture) + "%";
        if (IsMainEffortZone(in snapshot, localSide, zv.Id)) detail = "MAIN · " + detail;
        string airSupport = FindNearbyFriendlyAirTag(in snapshot, localSide, zv.Id, zv.X, zv.Z);
        if (!string.IsNullOrEmpty(airSupport)) detail += " · " + airSupport;
        HudTone tone = zv.Owner == localSide ? (zv.Supply <= 0.10f ? HudTone.Caution : HudTone.Ready) : (zv.CandidateOwner == localSide ? HudTone.Info : HudTone.Warning);
        zoneChipHandle.Set(tone, text, detail, Mathf.Clamp01(zv.Strength));
    }

    private static string FindNearbyFriendlyAirTag(in WarSnapshotView snapshot, byte side, int zoneId, float zx, float zz)
    {
        WarAirPackageView[] pkgs = snapshot.AirPackages;
        if (pkgs == null || side == 0) return string.Empty;
        const float maxRangeSq = 15000f * 15000f;
        for (int i = 0; i < pkgs.Length; i++)
        {
            WarAirPackageView p = pkgs[i];
            if (p.Side != side || p.AliveCount <= 0) continue;
            if (p.Phase != WarAirPhase.OnStation && p.Phase != WarAirPhase.Engaging) continue;
            float dx = p.X - zx;
            float dz = p.Z - zz;
            if (p.TargetZoneId == zoneId || dx * dx + dz * dz <= maxRangeSq)
                return AirPackageShort(p.Kind) + " ON STA";
        }
        return string.Empty;
    }

    private static string ZoneName(in WarZoneView zone) =>
        string.IsNullOrEmpty(zone.Name) ? "Sector " + zone.Id.ToString(CultureInfo.InvariantCulture) : zone.Name;

    private static bool IsMainEffortZone(in WarSnapshotView snapshot, byte side, int zoneId)
    {
        for (int f = 0; f < snapshot.Fronts.Count; f++)
        {
            WarFrontView front = snapshot.Fronts[f];
            if (front.Side != side || front.Directive.Priority != WarPriority.Main) continue;
            if (front.HqZoneId == zoneId || front.Directive.ObjectiveId == zoneId) return true;
            for (int i = 0; i < snapshot.Offensives.Count; i++)
            {
                WarOffensiveView off = snapshot.Offensives[i];
                if (off.Side != side || off.FrontId != front.Id || off.Phase == WarOffensivePhase.Cooldown) continue;
                return WarMapRoute.TryNext(in snapshot, side, off.PathZoneIds, out _, out WarZoneView target) && target.Id == zoneId;
            }
            return false;
        }
        return false;
    }

    private void SamplePolyline(int count, float t01, out float x, out float y, out float tx, out float ty)
    {
        float t = Mathf.Clamp01(t01), total = 0f;
        for (int i = 0; i + 1 < count; i++) { float dx = polyX[i + 1] - polyX[i], dy = polyY[i + 1] - polyY[i]; total += Mathf.Sqrt(dx * dx + dy * dy); }
        if (total < 1e-4f) { x = polyX[0]; y = polyY[0]; tx = 1f; ty = 0f; return; }
        float target = t * total, walked = 0f;
        for (int i = 0; i + 1 < count; i++)
        {
            float dx = polyX[i + 1] - polyX[i], dy = polyY[i + 1] - polyY[i], len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-5f) continue;
            if (walked + len >= target || i + 2 >= count)
            {
                float lt = Mathf.Clamp01((target - walked) / len);
                x = polyX[i] + dx * lt;
                y = polyY[i] + dy * lt;
                tx = dx / len;
                ty = dy / len;
                return;
            }
            walked += len;
        }
        x = polyX[count - 1]; y = polyY[count - 1]; tx = 1f; ty = 0f;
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
        tipDx = polyX[ArrowCurvePoints - 1] - polyX[ArrowCurvePoints - 2];
        tipDy = polyY[ArrowCurvePoints - 1] - polyY[ArrowCurvePoints - 2];
        float tipLen = Mathf.Sqrt(tipDx * tipDx + tipDy * tipDy);
        if (tipLen < 1e-4f) return false;
        tipDx /= tipLen; tipDy /= tipLen;
        return true;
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

    private static void DrawStar(AvQuadBuffer buf, float cx, float cy, float r, float w, Rgba color)
    {
        AvStrokes.Line(buf, cx - r, cy, cx + r, cy, w, color);
        AvStrokes.Line(buf, cx, cy - r, cx, cy + r, w, color);
        float d = r * 0.62f;
        AvStrokes.Line(buf, cx - d, cy - d, cx + d, cy + d, w * 0.85f, color);
        AvStrokes.Line(buf, cx - d, cy + d, cx + d, cy - d, w * 0.85f, color);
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

    private float EstimateProjectedMetersPerPx(float[] wx, float[] wz, int start, int len, float factor, float px)
    {
        int mid = start + (len >> 1);
        int end = start + len - 1;
        if (TryProbeMetersPerPx(wx, wz, mid, factor, px, out float mpp)) return mpp;
        if (start != mid && TryProbeMetersPerPx(wx, wz, start, factor, px, out mpp)) return mpp;
        if (end != mid && end != start && TryProbeMetersPerPx(wx, wz, end, factor, px, out mpp)) return mpp;
        return px / Mathf.Max(1e-6f, factor);
    }

    private bool TryProbeMetersPerPx(float[] wx, float[] wz, int idx, float factor, float px, out float mpp)
    {
        if (TryProject(true, factor, wx[idx], wz[idx], out float x0, out float y0) &&
            TryProject(true, factor, wx[idx] + 500f, wz[idx], out float x1, out float y1))
        {
            float d = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            if (d > 1e-4f)
            {
                mpp = (500f / d) * px;
                return true;
            }
        }
        mpp = 0f;
        return false;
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
        ComputeJointNormals(ArrowCurvePoints, 0);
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

    private sealed class CalloutBadge
    {
        public RectTransform Root;
        public AvFrame Frame;
        public TMP_Text Label;
    }

    private void EnsureCallouts(RectTransform viewport)
    {
        if (viewport == null) return;
        if (calloutRoot != null && calloutRoot.parent == viewport) return;
        DisposeCallouts();

        calloutRoot = AvLay.Child(viewport, "Boscali War Callouts");
        AvLay.Fill(calloutRoot);
        AvLay.Nest(calloutRoot, interactive: false);
        CanvasGroup group = calloutRoot.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        for (int i = 0; i < MaxCallouts; i++)
        {
            RectTransform rt = AvLay.Child(calloutRoot, "WarCallout" + i.ToString(CultureInfo.InvariantCulture));
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localScale = Vector3.one;

            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.TacticalCut = 0f;
            frame.Radius = 0f;
            frame.Stroke = 1f;
            AvLay.Fill(frame.rectTransform);

            TMP_Text label = AvText.Make(rt, "Label", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.MidlineLeft, false);
            label.raycastTarget = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            RectTransform lr = label.rectTransform;
            lr.anchorMin = Vector2.zero;
            lr.anchorMax = Vector2.one;
            lr.pivot = new Vector2(0f, 0.5f);
            lr.offsetMin = new Vector2(8f, 0f);
            lr.offsetMax = new Vector2(-7f, 0f);

            AvBind.Active(rt, false);
            calloutPool[i] = new CalloutBadge { Root = rt, Frame = frame, Label = label };
        }
    }

    private void HideCallouts()
    {
        activeCalloutCount = 0;
        if (calloutRoot != null) AvBind.Active(calloutRoot, false);
    }

    private void DisposeCallouts()
    {
        if (calloutRoot != null) Destroy(calloutRoot.gameObject);
        calloutRoot = null;
        for (int i = 0; i < MaxCallouts; i++) calloutPool[i] = null;
        activeCalloutCount = 0;
    }

    // Compact #N front sector tags shown in Commander Mode & 3D Relief so fronts match STR card IDs without clutter.
    private void UpdateCompactFrontTags(
        AvQuadBuffer buf, in WarSnapshotView snapshot, RectTransform viewport,
        bool projected, float factor, float px, byte localSide, int selectedFrontId)
    {
        if (viewport == null || mapRoot == null || snapshot.Fronts == null || snapshot.Fronts.Count == 0)
        {
            HideCallouts();
            return;
        }
        EnsureCallouts(viewport);
        if (calloutRoot == null) return;

        activeCalloutCount = 0;
        const int maxTags = 8;
        IReadOnlyList<WarFrontView> fronts = snapshot.Fronts;
        byte wantSide = localSide != 0 ? localSide : (byte)1;

        for (int pass = 0; pass < 2 && activeCalloutCount < maxTags; pass++)
        {
            for (int i = 0; i < fronts.Count && activeCalloutCount < maxTags; i++)
            {
                WarFrontView f = fronts[i];
                if (f.Side != wantSide) continue;
                bool isSel = selectedFrontId != 0 && f.Id == selectedFrontId;
                if ((pass == 0) != isSel) continue;
                if (!TryResolveFrontTagWorld(in snapshot, in f, out float wx, out float wz)) continue;
                string tag = "#" + f.Id.ToString(CultureInfo.InvariantCulture);
                Color accent = isSel ? AvTheme.Picked : AvTheme.Unity(SideColor(f.Side, localSide));
                TryPlaceCompactTag(viewport, wx, wz, tag, accent, isSel, projected, factor);
            }
        }

        for (int i = activeCalloutCount; i < MaxCallouts; i++)
            if (calloutPool[i] != null) AvBind.Active(calloutPool[i].Root, false);
        AvBind.Active(calloutRoot, activeCalloutCount > 0);
        _ = buf;
        _ = px;
    }

    private bool TryResolveFrontTagWorld(in WarSnapshotView snapshot, in WarFrontView f, out float wx, out float wz)
    {
        if (f.IsPlayerDrawn && f.ControlPoints != null && f.ControlPoints.Length > 0)
        {
            WarPoint mid = f.ControlPoints[f.ControlPoints.Length / 2];
            wx = mid.X; wz = mid.Z;
            return true;
        }
        IReadOnlyList<WarFrontLineView> lines = snapshot.FrontLines;
        if (lines != null)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].ComponentId == f.ComponentId && lines[i].Points != null && lines[i].Points.Length > 0)
                {
                    WarPoint mid = lines[i].Points[lines[i].Points.Length / 2];
                    wx = mid.X; wz = mid.Z;
                    return true;
                }
            }
        }
        if (f.HqZoneId != 0 && zoneIndexById.TryGetValue(f.HqZoneId, out int zi))
        {
            wx = snapshot.Zones[zi].X;
            wz = snapshot.Zones[zi].Z;
            return true;
        }
        wx = wz = 0f;
        return false;
    }

    private bool TryPlaceCompactTag(
        RectTransform viewport, float worldX, float worldZ,
        string text, Color accentColor, bool isSelected,
        bool projected, float factor)
    {
        if (activeCalloutCount >= MaxCallouts) return false;
        if (!TryProject(projected, factor, worldX, worldZ, out float mapX, out float mapY)) return false;

        Vector3 uiWorld = mapRoot.TransformPoint(new Vector3(mapX, mapY, 0f));
        Vector3 vpPos = viewport.InverseTransformPoint(uiWorld);
        Rect vpRect = viewport.rect;
        if (vpPos.x < vpRect.xMin + 16f || vpPos.x > vpRect.xMax - 16f ||
            vpPos.y < vpRect.yMin + 16f || vpPos.y > vpRect.yMax - 48f)
            return false;

        CalloutBadge badge = calloutPool[activeCalloutCount];
        if (badge == null || badge.Root == null || badge.Frame == null || badge.Label == null) return false;

        AvText.Set(badge.Label, text);
        float badgeH = isSelected ? 19f : 17f;
        float badgeW = Mathf.Clamp(AvText.Width(badge.Label) + 15f, 30f, 56f);
        float halfW = badgeW * 0.5f;
        float halfH = badgeH * 0.5f;

        float cx = Mathf.Clamp(vpPos.x, vpRect.xMin + halfW + 10f, vpRect.xMax - halfW - 10f);
        float cy = Mathf.Clamp(vpPos.y + 14f, vpRect.yMin + halfH + 10f, vpRect.yMax - halfH - 56f);
        Rect cand = new Rect(cx - halfW - 3f, cy - halfH - 3f, badgeW + 6f, badgeH + 6f);
        for (int k = 0; k < activeCalloutCount; k++)
        {
            if (cand.Overlaps(placedCalloutRects[k]))
            {
                cy = Mathf.Clamp(vpPos.y - 16f, vpRect.yMin + halfH + 10f, vpRect.yMax - halfH - 56f);
                cand = new Rect(cx - halfW - 3f, cy - halfH - 3f, badgeW + 6f, badgeH + 6f);
                for (int m = 0; m < activeCalloutCount; m++)
                    if (cand.Overlaps(placedCalloutRects[m])) return false;
                break;
            }
        }

        placedCalloutRects[activeCalloutCount++] = cand;
        AvBind.Active(badge.Root, true);
        badge.Root.anchoredPosition = new Vector2(cx - vpRect.center.x, cy - vpRect.center.y);
        badge.Root.sizeDelta = new Vector2(badgeW, badgeH);

        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(0.90f);
        Color rim = isSelected ? AvTheme.Picked.WithAlpha(0.86f) : accentColor.WithAlpha(0.45f);
        badge.Frame.Paint(ground, rim);
        badge.Frame.SetLeftBar(2.5f, accentColor);
        badge.Label.color = isSelected ? AvTheme.Picked : AvInk.Ink;
        return true;
    }

    private void UpdateCallouts(
        AvQuadBuffer buf, in WarSnapshotView snapshot, RectTransform viewport,
        bool layerEnabled, bool showFronts, bool showOperation,
        bool projected, float factor, float px, byte localSide, int selectedFrontId)
    {
        if (!layerEnabled || viewport == null || mapRoot == null)
        {
            HideCallouts();
            return;
        }
        EnsureCallouts(viewport);
        if (calloutRoot == null) return;

        calledOutZoneIds.Clear();
        activeCalloutCount = 0;

        IReadOnlyList<WarFrontView> fronts = snapshot.Fronts;
        IReadOnlyList<WarOffensiveView> offs = snapshot.Offensives;
        IReadOnlyList<WarZoneView> zones = snapshot.Zones;

        if (showFronts && selectedFrontId != 0)
        {
            for (int i = 0; i < fronts.Count; i++)
            {
                WarFrontView f = fronts[i];
                if (f.Id != selectedFrontId || f.Side != localSide) continue;
                if (f.HqZoneId != 0 && zoneIndexById.TryGetValue(f.HqZoneId, out int zi))
                {
                    WarZoneView z = zones[zi];
                    string zName = string.IsNullOrEmpty(z.Name) ? "Front " + f.Id.ToString(CultureInfo.InvariantCulture) : z.Name;
                    string text = "#" + f.Id.ToString(CultureInfo.InvariantCulture) + "  " + DirectiveLabel(in f) + " · " + zName;
                    Color accent = AvTheme.Picked;
                    if (TryPlaceCallout(buf, viewport, z.X, z.Z, text, accent, accent.ToRgba(), true, projected, factor, px))
                        calledOutZoneIds.Add(z.Id);
                }
                break;
            }
        }

        if (showOperation && activeCalloutCount < MaxCallouts)
        {
            for (int pass = 0; pass < 2 && activeCalloutCount < MaxCallouts; pass++)
            {
                bool wantLocal = pass == 0;
                for (int i = 0; i < offs.Count && activeCalloutCount < MaxCallouts; i++)
                {
                    WarOffensiveView off = offs[i];
                    if (off.Phase == WarOffensivePhase.Cooldown || off.PathZoneIds == null || off.PathZoneIds.Length == 0) continue;
                    bool isLocal = localSide != 0 ? off.Side == localSide : off.Side == 1;
                    if (isLocal != wantLocal) continue;
                    if (!WarMapRoute.TryNext(in snapshot, off.Side, off.PathZoneIds, out int step, out WarZoneView z) || calledOutZoneIds.Contains(z.Id)) continue;
                    string phase = isLocal ? WarAttackText.Describe(off.Phase, off.Wait, off.Assembled)
                        : off.Phase == WarOffensivePhase.BuildUp ? "Staging" : off.Phase == WarOffensivePhase.Attack ? "Attack" : "Exhausted";
                    if (isLocal && off.PathZoneIds.Length > 1) phase += " " + (step + 1) + "/" + off.PathZoneIds.Length;
                    string text = "#" + off.FrontId.ToString(CultureInfo.InvariantCulture) + "  " + ZoneName(in z) + " · " + phase;
                    Rgba sideRgba = SideColor(off.Side, localSide);
                    if (TryPlaceCallout(buf, viewport, z.X, z.Z, text, AvTheme.Unity(sideRgba), sideRgba, false, projected, factor, px))
                        calledOutZoneIds.Add(z.Id);
                }
            }
        }

        if (showFronts && activeCalloutCount < MaxCallouts)
        {
            for (int pass = 0; pass < 2 && activeCalloutCount < MaxCallouts; pass++)
            {
                bool wantLocal = pass == 0;
                for (int i = 0; i < fronts.Count && activeCalloutCount < MaxCallouts; i++)
                {
                    WarFrontView f = fronts[i];
                    if (f.Id == selectedFrontId || f.HqZoneId == 0) continue;
                    bool isLocal = localSide != 0 ? f.Side == localSide : f.Side == 1;
                    if (isLocal != wantLocal) continue;
                    if (calledOutZoneIds.Contains(f.HqZoneId) || !zoneIndexById.TryGetValue(f.HqZoneId, out int zi)) continue;
                    WarZoneView z = zones[zi];
                    string zName = string.IsNullOrEmpty(z.Name) ? "Front " + f.Id.ToString(CultureInfo.InvariantCulture) : z.Name;
                    string status = f.Side == localSide ? DirectiveLabel(in f) : PostureShort(f.Posture);
                    string text = "#" + f.Id.ToString(CultureInfo.InvariantCulture) + "  " + status + " · " + zName;
                    Rgba sideRgba = SideColor(f.Side, localSide);
                    if (TryPlaceCallout(buf, viewport, z.X, z.Z, text, AvTheme.Unity(sideRgba), sideRgba, false, projected, factor, px))
                        calledOutZoneIds.Add(z.Id);
                }
            }
        }

        if (activeCalloutCount < MaxCallouts)
        {
            for (int i = 0; i < zones.Count && activeCalloutCount < MaxCallouts; i++)
            {
                WarZoneView z = zones[i];
                if (calledOutZoneIds.Contains(z.Id)) continue;
                bool contested = z.CandidateOwner != z.Owner && z.CaptureHoldSeconds > 0f;
                if (!contested) continue;
                string zName = string.IsNullOrEmpty(z.Name) ? "Sector " + z.Id.ToString(CultureInfo.InvariantCulture) : z.Name;
                string text = zName + " · Contested";
                Rgba sideRgba = z.CandidateOwner != 0 ? SideColor(z.CandidateOwner, localSide) : SideColor(z.Owner, localSide);
                if (TryPlaceCallout(buf, viewport, z.X, z.Z, text, AvTheme.Unity(sideRgba), sideRgba, false, projected, factor, px))
                    calledOutZoneIds.Add(z.Id);
            }
            for (int i = 0; i < zones.Count && activeCalloutCount < MaxCallouts; i++)
            {
                WarZoneView z = zones[i];
                if (z.Kind != WarZoneKind.Airbase || calledOutZoneIds.Contains(z.Id)) continue;
                string zName = string.IsNullOrEmpty(z.Name) ? "Airbase " + z.Id.ToString(CultureInfo.InvariantCulture) : z.Name;
                string text = zName.IndexOf("airbase", StringComparison.OrdinalIgnoreCase) >= 0 ? zName : zName + " · Airbase";
                Rgba sideRgba = SideColor(z.Owner, localSide);
                if (TryPlaceCallout(buf, viewport, z.X, z.Z, text, AvTheme.Unity(sideRgba), sideRgba, false, projected, factor, px))
                    calledOutZoneIds.Add(z.Id);
            }
        }

        for (int i = activeCalloutCount; i < MaxCallouts; i++)
            if (calloutPool[i] != null) AvBind.Active(calloutPool[i].Root, false);
        AvBind.Active(calloutRoot, activeCalloutCount > 0);
    }

    private bool TryPlaceCallout(
        AvQuadBuffer buf, RectTransform viewport, float worldX, float worldZ,
        string text, Color accentColor, Rgba accentRgba, bool isPrimary,
        bool projected, float factor, float px)
    {
        if (activeCalloutCount >= MaxCallouts || buf.Overflowed) return false;
        if (!TryProject(projected, factor, worldX, worldZ, out float mapX, out float mapY)) return false;

        Vector3 uiWorld = mapRoot.TransformPoint(new Vector3(mapX, mapY, 0f));
        Vector3 vpPos = viewport.InverseTransformPoint(uiWorld);
        Rect vpRect = viewport.rect;
        if (vpPos.x < vpRect.xMin + 12f || vpPos.x > vpRect.xMax - 12f ||
            vpPos.y < vpRect.yMin + 12f || vpPos.y > vpRect.yMax - 12f)
            return false;

        CalloutBadge badge = calloutPool[activeCalloutCount];
        if (badge == null || badge.Root == null || badge.Frame == null || badge.Label == null) return false;

        AvText.Set(badge.Label, text);
        float badgeH = isPrimary ? CalloutHeightPrimary : CalloutHeightSecondary;
        float maxW = isPrimary ? 300f : 280f;
        float minW = isPrimary ? 96f : 76f;
        float badgeW = Mathf.Clamp(AvText.Width(badge.Label) + 16f, minW, maxW);

        float safeMinX = vpRect.xMin + CalloutPadX;
        float safeMaxX = vpRect.xMax - CalloutPadX;
        float safeMinY = vpRect.yMin + CalloutPadY;
        float safeMaxY = vpRect.yMax - CalloutTopPad;
        if (safeMaxX - safeMinX < badgeW || safeMaxY - safeMinY < badgeH) return false;

        float halfW = badgeW * 0.5f;
        float halfH = badgeH * 0.5f;
        float clampMinX = safeMinX + halfW;
        float clampMaxX = safeMaxX - halfW;
        float clampMinY = safeMinY + halfH;
        float clampMaxY = safeMaxY - halfH;

        float chosenX = 0f, chosenY = 0f;
        Rect chosenRect = default;
        bool placed = false;

        for (int c = 0; c < 8; c++)
        {
            float ox = c switch
            {
                0 or 1 => 14f + halfW,
                2 or 3 => -(14f + halfW),
                4 or 5 => 0f,
                6 => 18f + halfW,
                _ => -(18f + halfW),
            };
            float oy = c switch
            {
                0 or 2 => 14f + halfH,
                1 or 3 => -(14f + halfH),
                4 => 20f + halfH,
                5 => -(20f + halfH),
                _ => 0f,
            };

            float cx = Mathf.Clamp(vpPos.x + ox, clampMinX, clampMaxX);
            float cy = Mathf.Clamp(vpPos.y + oy, clampMinY, clampMaxY);

            if (Mathf.Abs(vpPos.x - cx) < halfW + 5f && Mathf.Abs(vpPos.y - cy) < halfH + 5f)
                continue;

            float edgeX = Mathf.Clamp(vpPos.x, cx - halfW, cx + halfW);
            float edgeY = Mathf.Clamp(vpPos.y, cy - halfH, cy + halfH);
            float edx = edgeX - vpPos.x, edy = edgeY - vpPos.y;
            if (edx * edx + edy * edy > 96f * 96f)
                continue;

            Rect cand = new Rect(cx - halfW - 4f, cy - halfH - 4f, badgeW + 8f, badgeH + 8f);
            bool overlaps = false;
            for (int k = 0; k < activeCalloutCount; k++)
            {
                if (cand.Overlaps(placedCalloutRects[k])) { overlaps = true; break; }
            }
            if (!overlaps)
            {
                chosenX = cx;
                chosenY = cy;
                chosenRect = cand;
                placed = true;
                break;
            }
        }

        if (!placed) return false;

        placedCalloutRects[activeCalloutCount++] = chosenRect;
        AvBind.Active(badge.Root, true);
        badge.Root.anchoredPosition = new Vector2(chosenX - vpRect.center.x, chosenY - vpRect.center.y);
        badge.Root.sizeDelta = new Vector2(badgeW, badgeH);

        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(0.92f);
        Color rim = isPrimary ? AvTheme.Picked.WithAlpha(0.76f) : AvStyleHost.FuiColor("ink", AvTheme.TextPrimary).WithAlpha(0.16f);
        badge.Frame.Paint(ground, rim);
        badge.Frame.SetLeftBar(2.5f, accentColor);
        badge.Label.color = AvInk.Ink;

        float anchorEdgeVpX = Mathf.Clamp(vpPos.x, chosenX - halfW, chosenX + halfW);
        float anchorEdgeVpY = Mathf.Clamp(vpPos.y, chosenY - halfH, chosenY + halfH);
        Vector3 edgeWorld = viewport.TransformPoint(new Vector3(anchorEdgeVpX, anchorEdgeVpY, 0f));
        Vector3 edgeMap = mapRoot.InverseTransformPoint(edgeWorld);

        float ringR = (isPrimary ? 5.4f : 4.4f) * px;
        AvStrokes.Ring(buf, mapX, mapY, ringR, 12, 2.0f * px, CasingColor);
        AvStrokes.Ring(buf, mapX, mapY, ringR, 12, 1.15f * px, accentRgba);

        float ldx = edgeMap.x - mapX, ldy = edgeMap.y - mapY;
        float dist = Mathf.Sqrt(ldx * ldx + ldy * ldy);
        if (dist > ringR + 0.5f * px)
        {
            float ux = ldx / dist, uy = ldy / dist;
            float rx = mapX + ux * ringR, ry = mapY + uy * ringR;
            AvStrokes.Line(buf, rx, ry, edgeMap.x, edgeMap.y, 2.0f * px, CasingColor);
            AvStrokes.Line(buf, rx, ry, edgeMap.x, edgeMap.y, 1.05f * px, accentRgba.WithAlpha(0.90f));
        }

        return true;
    }

    private static string DirectiveLabel(in WarFrontView front)
    {
        string intent = front.Directive.Intent switch
        {
            WarIntent.Auto => "Auto " + PostureShort(front.Posture),
            WarIntent.Withdraw => "Withdraw",
            WarIntent.Advance => "Advance",
            WarIntent.Secure => "Secure",
            _ => "Hold",
        };
        return front.Directive.Priority switch
        {
            WarPriority.Main => "Main · " + intent,
            WarPriority.Economy => "Economy · " + intent,
            _ => intent,
        };
    }

    private static string PostureShort(WarPosture posture) => posture switch
    {
        WarPosture.Breakthrough => "Breakthrough",
        WarPosture.Advance => "Advance",
        WarPosture.FallBack => "Fall back",
        _ => "Hold",
    };
}
