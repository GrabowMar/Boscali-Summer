using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Presentation.War;

[DefaultExecutionOrder(1002)]
internal sealed class WarFrontMapLayer : MonoBehaviour, ISceneService
{
    private const int QuadCapacity = 12288;
    private const int AnimQuadCapacity = 1024;
    private const int MaxPolylinePoints = 2048;
    private const int MaxFrontLinks = 64;
    private const int MaxClusterAnchors = 96;
    private const int ArrowCurvePoints = 13;
    private const int MaxCallouts = 10;
    private const float CalloutPadX = 56f;
    private const float CalloutPadY = 54f;
    private const float CalloutTopPad = 88f;
    private const float CalloutHeightPrimary = 21f;
    private const float CalloutHeightSecondary = 19f;
    private const float CausalDisplaySeconds = 8f;
    private const float AnimIntervalSeconds = 0.15f;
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
    private static readonly Rgba CyberCyanColor = new Rgba(0.18f, 0.92f, 1.00f, 0.92f);
    private static readonly Rgba SofGreenColor = new Rgba(0.32f, 0.96f, 0.58f, 0.92f);
    private static readonly Rgba TrenchColor = new Rgba(0.88f, 0.80f, 0.56f, 0.88f);

    private readonly Dictionary<int, int> zoneIndexById = new Dictionary<int, int>(64);
    private readonly Dictionary<int, int> linkIndexById = new Dictionary<int, int>(128);
    private readonly Dictionary<int, int> regCountByZone = new Dictionary<int, int>(64);
    private readonly Dictionary<int, int> regCursorByZone = new Dictionary<int, int>(64);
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
    private readonly FrontlineTracePoint[] traceRaw = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
    private readonly int[] traceLengths = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly float[] tracePressures = new float[FrontlineTraceLimits.MaximumTraces];
    private readonly Vector2[] traceWorkA = new Vector2[FrontlineTraceLimits.MaximumPoints * 2];
    private readonly Vector2[] traceWorkB = new Vector2[FrontlineTraceLimits.MaximumPoints * 4];
    private readonly float[] traceSampleX = new float[12];
    private readonly float[] traceSampleZ = new float[12];
    private readonly float[] cachedWorldX = new float[FrontlineTraceLimits.MaximumPoints * 4];
    private readonly float[] cachedWorldZ = new float[FrontlineTraceLimits.MaximumPoints * 4];
    private readonly float[] cachedWorldArc = new float[FrontlineTraceLimits.MaximumPoints * 4];
    private readonly int[] cachedSmoothStart = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly int[] cachedSmoothLen = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly int[] cachedRawStart = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly int[] cachedRawLen = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly float[] legacyWorldX = new float[MaxPolylinePoints];
    private readonly float[] legacyWorldZ = new float[MaxPolylinePoints];
    private readonly float[] legacyWorldArc = new float[MaxPolylinePoints];
    private int cachedTraceCount;
    private ulong cachedWorldTraceHash;
    private int cachedWorldTraceHqId;

    private readonly Dictionary<int, byte> seenZoneOwners = new Dictionary<int, byte>(64);
    private readonly Dictionary<int, bool> seenFrontHqAlive = new Dictionary<int, bool>(16);
    private readonly Dictionary<int, WarOffensivePhase> seenOffPhases = new Dictionary<int, WarOffensivePhase>(8);
    private readonly HashSet<int> seenEffectIds = new HashSet<int>();
    private readonly Dictionary<int, string> seenSiteActions = new Dictionary<int, string>(16);
    private bool feedbackSeeded;
    private float nextFeedbackAt, nextSoundAt;
    private HudLineHandle zoneChipHandle;

    private readonly WarPlanStrip planStrip = new WarPlanStrip();
    private readonly WarMapPins planPins = new WarMapPins();
    private readonly CalloutBadge[] calloutPool = new CalloutBadge[MaxCallouts];
    private readonly Rect[] placedCalloutRects = new Rect[MaxCallouts];
    private RectTransform mapRoot;
    private RectTransform calloutRoot;
    private AvVector vector;
    private AvVector animVector;
    private bool wasVisible, lastProjected, animWasNonEmpty;
    private bool lastLayerEnabled = true, lastShowFronts = true, lastShowOperation = true, lastShowSorties = true;
    private bool lastPickerBusy, lastHideCallouts;
    private static bool HideStaffLabels => CommandOverlayState.IsCommanderActive || CommandOverlayState.ProductionVisible;
    private int lastWarRevision = -1, lastPreviewRevision = -1, lastProjectionRevision = -1, lastHostsRevision = -1, lastSelectedFrontId;
    private int selectionDirtyCount, lastSelectionDirtyCount;
    private bool useSurface;
    private Matrix4x4 imageToSurface = Matrix4x4.identity;
    private int activeCalloutCount;
    private ulong lastFrontTraceHash;
    private float lastScreenScale = -1f, lastFactor = -1f, nextAnimRebuildAt;
    private FactionHQ lastHq;
    private string lastCausalShown = string.Empty;
    private int lastPoolBalance = int.MinValue, lastPoolIncome = int.MinValue;
    private WarDoctrine lastDoctrine;

    private void OnEnable()
    {
        CommandOverlayState.StrSelectionChanged += HandleSelectionChanged;
        CommandOverlayState.CommanderModeChanged += HandleSelectionChanged;
        CommandOverlayState.OrderPingRequested += HandleOrderPing;
    }

    private void OnDisable()
    {
        CommandOverlayState.StrSelectionChanged -= HandleSelectionChanged;
        CommandOverlayState.CommanderModeChanged -= HandleSelectionChanged;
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
        planStrip.Dispose();
        planPins.Dispose();
        DisposeCallouts();
        if (mapRoot != null) Destroy(mapRoot.gameObject);
        mapRoot = null; vector = null; animVector = null;
        wasVisible = lastProjected = animWasNonEmpty = useSurface = false;
        imageToSurface = Matrix4x4.identity;
        lastLayerEnabled = lastShowFronts = lastShowOperation = lastShowSorties = true;
        lastWarRevision = lastPreviewRevision = lastProjectionRevision = lastHostsRevision = -1;
        lastSelectedFrontId = 0;
        selectionDirtyCount = lastSelectionDirtyCount = 0;
        activePings.Clear();
        lastFrontTraceHash = 0UL;
        cachedTraceCount = 0; cachedWorldTraceHash = 0UL; cachedWorldTraceHqId = 0;
        lastScreenScale = lastFactor = -1f; nextAnimRebuildAt = 0f;
        lastHq = null; lastCausalShown = string.Empty;
        lastPoolBalance = lastPoolIncome = int.MinValue; lastDoctrine = WarDoctrine.None;
        zoneIndexById.Clear(); linkIndexById.Clear(); regCountByZone.Clear(); regCursorByZone.Clear();
        calledOutZoneIds.Clear();
        seenZoneOwners.Clear(); seenFrontHqAlive.Clear(); seenOffPhases.Clear();
        seenEffectIds.Clear(); seenSiteActions.Clear();
        feedbackSeeded = false; nextFeedbackAt = nextSoundAt = 0f;
        ReleaseZoneChip();
    }

    private void OnDestroy() => ResetForScene();

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        if (!WarState.Available) { ReleaseZoneChip(); HideLayer(); return; }

        float now = Time.unscaledTime;
        if (now >= nextFeedbackAt) { nextFeedbackAt = now + FeedbackIntervalSeconds; TickWarFeedbackAndChip(now); }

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
        float factor = map.mapDisplayFactor, screenScale = Mathf.Abs(mapRoot.lossyScale.x);
        if (!float.IsFinite(screenScale) || screenScale < 0.001f || (!projected && (!float.IsFinite(factor) || factor <= 1e-6f))) { HideLayer(); return; }

        int warGeoRev = WarSpineService.ActiveGeometryRevision, previewRev = WarState.PreviewRevision;
        int selectedFrontId = CommandOverlayState.SelectedFrontId;
        string causal = IsCausalFresh(WarState.GameTime) ? WarState.LastCausalSentence : string.Empty;
        FactionHQ hq = map.HQ;
        FactionHQ traceHq = hq;
        if (traceHq == null && GameAccess.TryGetLocalFaction(out FactionHQ localFallback))
            traceHq = localFallback;
        bool layerEnabled = CommandOverlayState.WarLayerEnabled;
        bool showFronts = layerEnabled && CommandOverlayState.WarLayerFronts;
        bool showOperation = layerEnabled && CommandOverlayState.WarLayerOperation;
        bool showSorties = layerEnabled && CommandOverlayState.WarLayerSorties;
        TacticalSectorGrid traceGrid = showFronts && traceHq != null ? TheaterState.TerritoryRead(traceHq) : null;
        ulong frontTraceHash = traceGrid != null ? traceGrid.FrontlineHash : 0UL;
        byte localSide = ResolveLocalSide(hq), poolSide = localSide != 0 ? localSide : (byte)1;
        bool hasPool = WarState.TryGetPool(poolSide, out WarPoolView pool);
        int poolBal = hasPool ? Mathf.RoundToInt(pool.Balance) : int.MinValue;
        int poolInc = hasPool ? Mathf.RoundToInt(pool.IncomePerMin) : int.MinValue;
        WarDoctrine doctrine = WarState.GetDoctrine(poolSide);

        bool zoomDirty = lastScreenScale < 0f || lastFactor < 0f ||
                         Mathf.Abs(screenScale - lastScreenScale) > 1e-4f ||
                         Mathf.Abs(factor - lastFactor) > 1e-6f;

        bool meshDirty = !wasVisible || warGeoRev != lastWarRevision || previewRev != lastPreviewRevision ||
                         hostChanged || projected != lastProjected || projRev != lastProjectionRevision || hq != lastHq ||
                         frontTraceHash != lastFrontTraceHash || selectedFrontId != lastSelectedFrontId ||
                         selectionDirtyCount != lastSelectionDirtyCount ||
                         HideStaffLabels != lastHideCallouts ||
                         layerEnabled != lastLayerEnabled || showFronts != lastShowFronts ||
                         showOperation != lastShowOperation || showSorties != lastShowSorties;
        bool stripDirty = meshDirty || lastPickerBusy != MapPicker.IsBusy ||
                          poolBal != lastPoolBalance || poolInc != lastPoolIncome || doctrine != lastDoctrine ||
                          !string.Equals(causal, lastCausalShown, StringComparison.Ordinal);

        bool staticMeshDirty = meshDirty || zoomDirty;
        bool animDirty = !staticMeshDirty && now >= nextAnimRebuildAt;
        RectTransform viewport = map.mapBackground != null ? map.mapBackground.rectTransform : null;
        WarSnapshotView snapshot = staticMeshDirty || stripDirty || animDirty ? WarState.Snapshot : default;
        if (staticMeshDirty || stripDirty)
        {
            wasVisible = true;
            lastWarRevision = warGeoRev; lastPreviewRevision = previewRev;
            lastProjected = projected; lastProjectionRevision = projRev;
            lastHq = hq;
            lastFrontTraceHash = frontTraceHash;
            lastSelectedFrontId = selectedFrontId;
            lastSelectionDirtyCount = selectionDirtyCount;
            lastLayerEnabled = layerEnabled; lastShowFronts = showFronts;
            lastPickerBusy = MapPicker.IsBusy;
            lastHideCallouts = HideStaffLabels;
            lastShowOperation = showOperation; lastShowSorties = showSorties;
            lastCausalShown = causal; lastPoolBalance = poolBal; lastPoolIncome = poolInc; lastDoctrine = doctrine;
            if (staticMeshDirty) { lastScreenScale = screenScale; lastFactor = factor; }

            if (staticMeshDirty)
                RebuildStatic(snapshot, WarState.ActivePreview, causal, hasPool, poolBal, poolInc, doctrine, viewport, hq, traceHq, traceGrid, layerEnabled, showFronts, showOperation, showSorties, projected, factor, 1f / screenScale);
            else
                UpdatePlanStrip(snapshot, causal, hasPool, poolBal, poolInc, doctrine, viewport, localSide);
        }

        if (staticMeshDirty) planPins.SetCallouts(placedCalloutRects, activeCalloutCount);
        planPins.Refresh(map, viewport, projected, localSide, CommandOverlayState.IndustryVisible);
        if (staticMeshDirty || animDirty || activePings.Count > 0 && now >= nextAnimRebuildAt)
        {
            nextAnimRebuildAt = now + (activePings.Count > 0 ? PingAnimIntervalSeconds : AnimIntervalSeconds);
            RebuildAnim(snapshot, hq, layerEnabled, showOperation, showSorties, projected, lastFactor, 1f / lastScreenScale, now);
        }
    }

    private void HideLayer()
    {
        wasVisible = false;
        planStrip.Hide();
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
        group.blocksRaycasts = false; group.interactable = false;
        RectTransform staticLayer = CreateCanvasSubLayer(mapRoot, "WarFrontStaticCanvas");
        vector = AvVector.Create(staticLayer, "WarFrontInk", QuadCapacity);
        vector.raycastTarget = false;
        vector.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        RectTransform animLayer = CreateCanvasSubLayer(mapRoot, "WarFrontAnimCanvas");
        animVector = AvVector.Create(animLayer, "WarFrontAnimInk", AnimQuadCapacity);
        animVector.raycastTarget = false;
        animVector.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        animWasNonEmpty = false;
        return true;
    }

    private static RectTransform CreateCanvasSubLayer(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, worldPositionStays: false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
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
        WarSnapshotView snapshot, WarOrderPreview preview, string causalSentence,
        bool hasPool, int poolBalance, int poolIncomePerMin, WarDoctrine doctrine,
        RectTransform viewport, FactionHQ hq, FactionHQ traceHq, TacticalSectorGrid traceGrid,
        bool layerEnabled, bool showFronts, bool showOperation, bool showSorties,
        bool projected, float factor, float px)
    {
        if (vector == null) return;
        AvQuadBuffer buf = vector.Buffer;
        buf.Clear();

        IReadOnlyList<WarZoneView> zones = snapshot.Zones;
        IReadOnlyList<WarLinkView> links = snapshot.Links;
        byte localSide = ResolveLocalSide(hq);

        if (layerEnabled)
        {
            zoneIndexById.Clear(); for (int i = 0; i < zones.Count; i++) zoneIndexById[zones[i].Id] = i;
            linkIndexById.Clear(); for (int i = 0; i < links.Count; i++) linkIndexById[links[i].Id] = i;

            if (showOperation) DrawLinks(buf, zones, links, projected, factor, px, localSide);
            if (showFronts)
            {
                DrawFrontLines(buf, snapshot.Fronts, zones, links, snapshot.FrontLines, preview, traceHq, traceGrid, projected, factor, px, localSide);
                DrawPlayerDrawnFronts(buf, snapshot.Fronts, projected, factor, px, localSide);
                DrawTrenches(buf, zones, links, projected, factor, px);
            }
            if (showOperation)
            {
                DrawOffensives(buf, snapshot, projected, factor, px, localSide);
                DrawOrderPreview(buf, snapshot, zones, preview, projected, factor, px, localSide);
            }
            if (showFronts)
            {
                DrawZones(buf, zones, projected, factor, px, localSide);
                DrawFrontHqStars(buf, snapshot.Fronts, zones, snapshot.GameTime, projected, factor, px, localSide);
            }
            if (showOperation)
            {
                if (snapshot.Brigades != null && snapshot.Brigades.Length > 0)
                    DrawBrigades(buf, snapshot.Brigades, zones, projected, factor, px, localSide);
                else
                    DrawRegiments(buf, snapshot.Regiments, zones, projected, factor, px, localSide);
                DrawGenerals(buf, snapshot.Generals, snapshot.SpottedGenerals, zones, projected, factor, px, localSide);
            }
            if (projected || HideStaffLabels) HideCallouts();
            else UpdateCallouts(buf, snapshot, viewport, true, showFronts, showOperation, false, factor, px, localSide, lastSelectedFrontId);
        }
        else
        {
            HideCallouts();
        }
        vector.Commit();
        UpdatePlanStrip(snapshot, causalSentence, hasPool, poolBalance, poolIncomePerMin, doctrine, viewport, localSide);
    }

    private void UpdatePlanStrip(
        WarSnapshotView snapshot, string causalSentence,
        bool hasPool, int poolBalance, int poolIncomePerMin, WarDoctrine doctrine,
        RectTransform viewport, byte localSide)
    {
        // StrMapToolbar supersedes the read-only top WarPlanStrip across both 2D and 3D charts.
        planStrip.Hide();
    }

    private void RebuildAnim(
        WarSnapshotView snapshot, FactionHQ hq,
        bool layerEnabled, bool showOperation, bool showSorties,
        bool projected, float factor, float px, float now)
    {
        if (animVector == null) return;
        AvQuadBuffer buf = animVector.Buffer;
        buf.Clear();

        if (layerEnabled)
        {
            byte localSide = ResolveLocalSide(hq);
            IReadOnlyList<WarZoneView> zones = snapshot.Zones;
            if (showOperation) DrawLinkPulses(buf, zones, snapshot.Links, projected, factor, px, localSide, now);
            if (showSorties)
            {
                DrawActiveEffects(buf, snapshot.Effects, zones, snapshot.GameTime, projected, factor, px, now);
                DrawBattleFlares(buf, snapshot.BattleFlares, snapshot.GameTime, projected, factor, px, localSide, now);
            }
            DrawOrderPings(buf, projected, factor, px, now);
        }
        else if (activePings.Count > 0)
        {
            DrawOrderPings(buf, projected, factor, px, now);
        }

        bool hasQuads = buf.Count > 0;
        if (hasQuads || animWasNonEmpty)
        {
            animVector.Commit();
            animWasNonEmpty = hasQuads;
        }
    }

    private static float ComputeMomentumShare(IReadOnlyList<WarZoneView> zones, byte friendlySide)
    {
        float friendly = 0f, hostile = 0f;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            if (z.Owner == 0) continue;
            float w = (z.Kind == WarZoneKind.Airbase ? 1.8f : 1.0f) * (0.45f + 0.55f * Mathf.Clamp01(z.Strength));
            if (z.Owner == friendlySide) friendly += w; else hostile += w;
        }
        float sum = friendly + hostile;
        return sum > 0.01f ? Mathf.Clamp(friendly / sum, 0.05f, 0.95f) : 0.5f;
    }

    private void DrawLinks(AvQuadBuffer buf, IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links, bool projected, float factor, float px, byte localSide)
    {
        float minStepSq = (3.5f * px) * (3.5f * px);
        for (int i = 0; i < links.Count && !buf.Overflowed; i++)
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
            int count = BuildLinkPolyline(link, hasA, hasB, zones, idxA, idxB, projected, factor, minStepSq);
            if (count < 2) continue;

            if (interdicted || link.IsSeaOrAirFallback)
            {
                float dash = (interdicted ? 4.2f : 6f) * px, gap = (interdicted ? 5.8f : 5f) * px;
                for (int p = 0; p + 1 < count; p++) DrawCappedDash(buf, polyX[p], polyY[p], polyX[p + 1], polyY[p + 1], dash, gap, width, color);
                continue;
            }
            for (int p = 0; p + 1 < count; p++) AvStrokes.Line(buf, polyX[p], polyY[p], polyX[p + 1], polyY[p + 1], width, color);
        }
    }

    private void DrawLinkPulses(AvQuadBuffer buf, IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links, bool projected, float factor, float px, byte localSide, float now)
    {
        float minStepSq = (3.5f * px) * (3.5f * px), pulsePhase = Mathf.Repeat(now * 0.42f, 1f);
        for (int i = 0; i < links.Count && !buf.Overflowed; i++)
        {
            WarLinkView link = links[i];
            float flow = Mathf.Clamp01(link.SupplyFlow);
            if (flow < 0.45f || link.IsSeaOrAirFallback || link.IsContested) continue;
            if (!zoneIndexById.TryGetValue(link.ZoneA, out int idxA) || !zoneIndexById.TryGetValue(link.ZoneB, out int idxB)) continue;

            int count = BuildLinkPolyline(link, true, true, zones, idxA, idxB, projected, factor, minStepSq);
            if (count < 2) continue;

            Rgba color = zones[idxA].Owner != 0 && zones[idxA].Owner == zones[idxB].Owner
                ? MixRgb(NeutralLinkColor, SideColor(zones[idxA].Owner, localSide), 0.58f).WithAlpha(0.22f + 0.28f * flow)
                : NeutralLinkColor.WithAlpha(0.16f + 0.16f * flow);
            float width = (1.05f + 2.35f * flow) * px;
            float tPulse = zones[idxB].Supply > zones[idxA].Supply + 0.05f ? 1f - pulsePhase : pulsePhase;
            SamplePolyline(count, tPulse, out float sx, out float sy, out float tx, out float ty);
            AvStrokes.Line(buf, sx - tx * (2.6f * px), sy - ty * (2.6f * px), sx + tx * (2.6f * px), sy + ty * (2.6f * px), width * 1.15f, MixRgb(color, FrontCoreColor, 0.55f).WithAlpha(0.65f * flow));
        }
    }

    private int BuildLinkPolyline(in WarLinkView link, bool hasA, bool hasB, IReadOnlyList<WarZoneView> zones, int idxA, int idxB, bool projected, float factor, float minStepSq)
    {
        if (link.RoadPath != null && link.RoadPath.Length >= 2) return ProjectPolyline(link.RoadPath, projected, factor, minStepSq);
        if (!hasA || !hasB) return 0;
        if (!TryProject(projected, factor, zones[idxA].X, zones[idxA].Z, out float ax, out float ay) ||
            !TryProject(projected, factor, zones[idxB].X, zones[idxB].Z, out float bx, out float by)) return 0;
        polyX[0] = ax; polyY[0] = ay; polyX[1] = bx; polyY[1] = by;
        return 2;
    }

    private void DrawFrontLines(
        AvQuadBuffer buf, IReadOnlyList<WarFrontView> sideFronts, IReadOnlyList<WarZoneView> zones,
        IReadOnlyList<WarLinkView> links, IReadOnlyList<WarFrontLineView> fronts,
        in WarOrderPreview preview, FactionHQ traceHq, TacticalSectorGrid traceGrid,
        bool projected, float factor, float px, byte localSide)
    {
        int localHqId = traceHq != null ? traceHq.GetInstanceID() : 0;
        ulong traceHash = traceGrid != null ? traceGrid.FrontlineHash : 0UL;
        if (localHqId != 0 && (localHqId != cachedWorldTraceHqId || traceHash != cachedWorldTraceHash || cachedTraceCount == 0))
        {
            cachedWorldTraceHqId = localHqId;
            cachedWorldTraceHash = traceHash;
            cachedTraceCount = TheaterState.CopyFrontlineTraces(localHqId, traceRaw, traceLengths, tracePressures);
            BuildCachedWorldTraces();
        }
        if (localHqId != 0 && cachedTraceCount > 0)
        {
            DrawUnifiedFrontTraces(buf, cachedTraceCount, sideFronts, zones, links, fronts, preview, traceGrid, projected, factor, px, localSide);
            return;
        }

        DrawLegacyFrontChords(buf, sideFronts, zones, links, fronts, preview, projected, factor, px, localSide);
    }

    private void BuildCachedWorldTraces()
    {
        int rawAt = 0;
        int worldAt = 0;
        for (int t = 0; t < cachedTraceCount; t++)
        {
            int rawLen = traceLengths[t];
            cachedRawStart[t] = rawAt;
            cachedRawLen[t] = rawLen;
            cachedSmoothStart[t] = worldAt;
            cachedSmoothLen[t] = 0;
            if (rawAt + rawLen > traceRaw.Length) break;
            if (rawLen >= 2)
            {
                int copyLen = Math.Min(rawLen, traceWorkB.Length);
                for (int p = 0; p < copyLen; p++)
                    traceWorkB[p] = new Vector2(traceRaw[rawAt + p].X, traceRaw[rawAt + p].Z);

                float dx0 = traceWorkB[0].x - traceWorkB[copyLen - 1].x;
                float dz0 = traceWorkB[0].y - traceWorkB[copyLen - 1].y;
                bool closed = copyLen > 3 && dx0 * dx0 + dz0 * dz0 < 1f;

                int pass1 = CornerCut(traceWorkB, 0, copyLen, traceWorkA, 0, closed, traceWorkA.Length);
                int pass2 = CornerCut(traceWorkA, 0, pass1, traceWorkB, 0, closed, traceWorkB.Length);
                int maxWrite = Math.Min(pass2, cachedWorldX.Length - worldAt);
                float arc = 0f;
                for (int i = 0; i < maxWrite; i++)
                {
                    cachedWorldX[worldAt + i] = traceWorkB[i].x;
                    cachedWorldZ[worldAt + i] = traceWorkB[i].y;
                    if (i > 0)
                    {
                        float dx = cachedWorldX[worldAt + i] - cachedWorldX[worldAt + i - 1];
                        float dz = cachedWorldZ[worldAt + i] - cachedWorldZ[worldAt + i - 1];
                        arc += Mathf.Sqrt(dx * dx + dz * dz);
                    }
                    cachedWorldArc[worldAt + i] = arc;
                }
                cachedSmoothLen[t] = maxWrite;
                worldAt += maxWrite;
            }
            rawAt += rawLen;
        }
    }

    private void DrawUnifiedFrontTraces(
        AvQuadBuffer buf, int traceCount, IReadOnlyList<WarFrontView> sideFronts, IReadOnlyList<WarZoneView> zones,
        IReadOnlyList<WarLinkView> links, IReadOnlyList<WarFrontLineView> fronts,
        in WarOrderPreview preview, TacticalSectorGrid traceGrid,
        bool projected, float factor, float px, byte localSide)
    {
        float minStepSq = (0.35f * px) * (0.35f * px);
        float flankOffset = 2.6f * px, flankHalfW = 1.15f * px;
        byte viewerSide = localSide != 0 ? localSide : (byte)1;

        for (int t = 0; t < traceCount && !buf.Overflowed; t++)
        {
            int rawAt = cachedRawStart[t], rawLen = cachedRawLen[t];
            int wStart = cachedSmoothStart[t], wLen = cachedSmoothLen[t];
            if (wLen < 2) continue;

            int count = ProjectWorldArrays(cachedWorldX, cachedWorldZ, wStart, wLen, projected, factor, minStepSq);
            if (count >= 2)
            {
                ResolveTraceStyle(rawAt, rawLen, sideFronts, fronts, zones, links, viewerSide, preview,
                    out int matchedFrontId, out WarPosture posture, out float entrench, out bool previewPosture, out bool previewAggr);
                ComputeJointNormals(count, 0);
                float enemySign = ResolveTraceEnemySign(rawAt, rawLen, traceGrid, count, zones, links, viewerSide, projected, factor);

                if (lastSelectedFrontId != 0 && matchedFrontId == lastSelectedFrontId)
                    EmitRibbon(buf, count, 0f, 4.6f * px, AvTheme.Picked.ToRgba().WithAlpha(0.30f));

                if (previewPosture || previewAggr)
                    EmitRibbon(buf, count, 0f, 4.4f * px, (previewAggr && preview.Aggressiveness == WarAggressiveness.Rush ? PreviewWarnColor : PreviewColor).WithAlpha(0.38f));

                Rgba friendlyCol = FriendlyColor.WithAlpha(posture == WarPosture.FallBack ? 0.52f : 0.88f);
                Rgba hostileCol = HostileColor.WithAlpha(0.88f);
                float casingHalfW = entrench >= 0.35f ? 1.65f * px : 1.45f * px;
                Rgba casingCol = entrench >= 0.35f ? MixRgb(CasingColor, TrenchColor, 0.25f * Mathf.Clamp01(entrench)) : CasingColor;

                if (projected)
                {
                    DrawReliefBoundary(buf, count, cachedWorldX, cachedWorldZ, cachedWorldArc, wStart, wLen, -enemySign, friendlyCol, hostileCol, posture, enemySign, projected, factor, px);
                }
                else
                {
                    EmitRibbon(buf, count, -enemySign * flankOffset, flankHalfW, friendlyCol);
                    EmitRibbon(buf, count, enemySign * flankOffset, flankHalfW, hostileCol);
                    EmitRibbon(buf, count, 0f, casingHalfW, casingCol);

                    if (posture == WarPosture.FallBack)
                    {
                        Rgba dashCol = NeutralFrontCoreColor;
                        for (int i = 0; i + 1 < count; i++)
                            DrawCappedDash(buf, polyX[i], polyY[i], polyX[i + 1], polyY[i + 1], 6f * px, 5f * px, 1.3f * px, dashCol);
                        DrawPostureMarks(buf, cachedWorldX, cachedWorldZ, cachedWorldArc, wStart, wLen, WarPosture.FallBack, -enemySign, projected, factor, px, dashCol);
                    }
                    else if (posture == WarPosture.Attack)
                    {
                        EmitRibbon(buf, count, 0f, 0.90f * px, AttackCoreColor);
                        DrawPostureMarks(buf, cachedWorldX, cachedWorldZ, cachedWorldArc, wStart, wLen, WarPosture.Attack, enemySign, projected, factor, px, AttackCoreColor);
                    }
                    else
                    {
                        Rgba coreCol = entrench >= 0.35f ? MixRgb(FrontCoreColor, TrenchColor, 0.45f * Mathf.Clamp01(entrench)) : FrontCoreColor;
                        EmitRibbon(buf, count, 0f, (entrench >= 0.35f ? 0.80f : 0.65f) * px, coreCol);
                        DrawPostureMarks(buf, cachedWorldX, cachedWorldZ, cachedWorldArc, wStart, wLen, WarPosture.Hold, enemySign, projected, factor, px, coreCol.WithAlpha(0.90f));
                    }
                }
            }
        }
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
            polyX[count] = x; polyY[count++] = y;
        }
        return count;
    }

    private void DrawReliefBoundary(
        AvQuadBuffer buf, int count, float[] wx, float[] wz, float[] wArc, int wStart, int wLen,
        float firstSide, Rgba first, Rgba second, WarPosture posture, float enemySign, bool projected, float factor, float px)
    {
        // A two-sided boundary leaves the terrain readable. Spaced marks carry the posture.
        EmitRibbon(buf, count, firstSide * .95f * px, .95f * px, first);
        EmitRibbon(buf, count, -firstSide * .95f * px, .95f * px, second);
        float direction = posture == WarPosture.FallBack ? -enemySign : enemySign;
        Rgba marks = posture == WarPosture.Attack ? AttackCoreColor : NeutralFrontCoreColor;
        DrawPostureMarks(buf, wx, wz, wArc, wStart, wLen, posture, direction, projected, factor, px, marks);
    }

    private static int CornerCut(Vector2[] src, int from, int n, Vector2[] dst, int to, bool loop, int maxDst)
    {
        int avail = maxDst - to;
        if (avail <= 0) return 0;
        if (n < 3)
        {
            int copy = Math.Min(n, avail);
            Array.Copy(src, from, dst, to, copy);
            return copy;
        }
        int w = to;
        if (!loop && w < maxDst) dst[w++] = src[from];
        for (int p = from; p + 1 < from + n && w + 2 <= maxDst; p++)
        {
            Vector2 a = src[p], b = src[p + 1];
            dst[w++] = a * 0.75f + b * 0.25f;
            dst[w++] = a * 0.25f + b * 0.75f;
        }
        if (w < maxDst) dst[w++] = loop ? dst[to] : src[from + n - 1];
        return w - to;
    }

    private int ProjectTracePoints(Vector2[] pts, int srcCount, bool projected, float factor, float minStepSq)
    {
        int count = 0;
        for (int i = 0; i < srcCount && count < MaxPolylinePoints; i++)
        {
            if (!TryProject(projected, factor, pts[i].x, pts[i].y, out float x, out float y)) continue;
            if (count > 0 && i < srcCount - 1)
            {
                float dx = x - polyX[count - 1], dy = y - polyY[count - 1];
                if (dx * dx + dy * dy < minStepSq) continue;
            }
            polyX[count] = x; polyY[count++] = y;
        }
        return count;
    }

    private void ResolveTraceStyle(
        int rawAt, int rawLen, IReadOnlyList<WarFrontView> sideFronts, IReadOnlyList<WarFrontLineView> fronts,
        IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links, byte viewerSide, in WarOrderPreview preview,
        out int matchedFrontId, out WarPosture posture, out float entrench, out bool previewPosture, out bool previewAggr)
    {
        matchedFrontId = 0;
        posture = WarPosture.Hold;
        entrench = 0f;
        previewPosture = false;
        previewAggr = false;

        int samples = Math.Min(traceSampleX.Length, rawLen);
        int stride = Math.Max(1, rawLen / samples);
        int sampleCount = 0;
        for (int i = 0; i < rawLen && sampleCount < traceSampleX.Length; i += stride)
        {
            traceSampleX[sampleCount] = traceRaw[rawAt + i].X;
            traceSampleZ[sampleCount++] = traceRaw[rawAt + i].Z;
        }
        if (sampleCount == 0) return;

        int bestComponentId = 0;
        float bestFrontDistSq = float.MaxValue;
        int bestLineIdx = -1;
        for (int fl = 0; fl < fronts.Count; fl++)
        {
            WarFrontLineView line = fronts[fl];
            float d2 = MinDistanceSqToFrontLine(line, zones, links, sampleCount);
            if (d2 < bestFrontDistSq)
            {
                bestFrontDistSq = d2;
                bestComponentId = line.ComponentId;
                bestLineIdx = fl;
            }
        }

        bool foundFront = false;
        WarFrontView matchedFront = default;
        if (bestComponentId != 0)
            foundFront = TryFindFrontForComponent(sideFronts, bestComponentId, viewerSide, out matchedFront);

        if (!foundFront && sideFronts.Count > 0)
        {
            float bestHqDistSq = float.MaxValue;
            for (int f = 0; f < sideFronts.Count; f++)
            {
                WarFrontView cand = sideFronts[f];
                if (cand.Side != viewerSide && foundFront) continue;
                if (!zoneIndexById.TryGetValue(cand.HqZoneId, out int zi)) continue;
                float d2 = MinDistanceSqToPoint(zones[zi].X, zones[zi].Z, sampleCount);
                if (cand.Side == viewerSide && (!foundFront || matchedFront.Side != viewerSide || d2 < bestHqDistSq))
                {
                    bestHqDistSq = d2;
                    matchedFront = cand;
                    foundFront = true;
                }
                else if (!foundFront && d2 < bestHqDistSq)
                {
                    bestHqDistSq = d2;
                    matchedFront = cand;
                    foundFront = true;
                }
            }
        }

        if (foundFront)
        {
            matchedFrontId = matchedFront.Id;
            posture = matchedFront.Posture;
            if (preview.Valid && preview.FrontId == matchedFront.Id)
            {
                previewPosture = preview.Verb is WarVerbKind.Posture or WarVerbKind.Directive;
                previewAggr = preview.Verb is WarVerbKind.Aggressiveness or WarVerbKind.Directive;
                if (previewPosture) posture = preview.Posture;
            }
        }

        if (bestLineIdx >= 0 && fronts[bestLineIdx].LinkIds != null)
        {
            int[] ids = fronts[bestLineIdx].LinkIds;
            for (int i = 0; i < ids.Length; i++)
            {
                if (linkIndexById.TryGetValue(ids[i], out int li) && links[li].EntrenchProgress > entrench)
                    entrench = links[li].EntrenchProgress;
            }
        }
        if (entrench <= 0.01f)
        {
            const float maxLinkRangeSq = 35000f * 35000f;
            for (int l = 0; l < links.Count; l++)
            {
                WarLinkView link = links[l];
                if (!link.IsContested || link.IsSeaOrAirFallback || link.EntrenchProgress <= entrench) continue;
                if (!zoneIndexById.TryGetValue(link.ZoneA, out int ia) || !zoneIndexById.TryGetValue(link.ZoneB, out int ib)) continue;
                float mx = (zones[ia].X + zones[ib].X) * 0.5f, mz = (zones[ia].Z + zones[ib].Z) * 0.5f;
                if (MinDistanceSqToPoint(mx, mz, sampleCount) <= maxLinkRangeSq)
                    entrench = link.EntrenchProgress;
            }
        }
    }

    private float MinDistanceSqToFrontLine(in WarFrontLineView line, IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links, int sampleCount)
    {
        float best = float.MaxValue;
        if (line.Points != null && line.Points.Length > 0)
        {
            for (int p = 0; p < line.Points.Length; p++)
            {
                float d2 = MinDistanceSqToPoint(line.Points[p].X, line.Points[p].Z, sampleCount);
                if (d2 < best) best = d2;
            }
            return best;
        }
        if (line.LinkIds != null)
        {
            for (int i = 0; i < line.LinkIds.Length; i++)
            {
                if (!linkIndexById.TryGetValue(line.LinkIds[i], out int li)) continue;
                WarLinkView l = links[li];
                if (!zoneIndexById.TryGetValue(l.ZoneA, out int ia) || !zoneIndexById.TryGetValue(l.ZoneB, out int ib)) continue;
                float d2 = MinDistanceSqToPoint((zones[ia].X + zones[ib].X) * 0.5f, (zones[ia].Z + zones[ib].Z) * 0.5f, sampleCount);
                if (d2 < best) best = d2;
            }
        }
        return best;
    }

    private float MinDistanceSqToPoint(float wx, float wz, int sampleCount)
    {
        float best = float.MaxValue;
        for (int i = 0; i < sampleCount; i++)
        {
            float dx = wx - traceSampleX[i], dz = wz - traceSampleZ[i], d2 = dx * dx + dz * dz;
            if (d2 < best) best = d2;
        }
        return best;
    }

    private float ResolveTraceEnemySign(
        int rawAt, int rawLen, TacticalSectorGrid traceGrid, int projCount,
        IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links, byte viewerSide,
        bool projected, float factor)
    {
        if (traceGrid != null && rawLen >= 2)
        {
            float reach = Mathf.Max(250f, traceGrid.CellSize * 1.2f);
            int stride = Math.Max(1, (rawLen - 1) / 8);
            int vote = 0;
            float votedMx = 0f, votedMz = 0f, votedLx = 0f, votedLz = 0f;
            bool hasVotedSeg = false;
            for (int p = rawAt; p + 1 < rawAt + rawLen; p += stride)
            {
                float dx = traceRaw[p + 1].X - traceRaw[p].X, dz = traceRaw[p + 1].Z - traceRaw[p].Z;
                float len = Mathf.Sqrt(dx * dx + dz * dz);
                if (len < 1f) continue;
                float mx = (traceRaw[p].X + traceRaw[p + 1].X) * 0.5f;
                float mz = (traceRaw[p].Z + traceRaw[p + 1].Z) * 0.5f;
                float lx = -dz / len * reach, lz = dx / len * reach;
                int segVote = SampleGridSide(traceGrid, mx + lx, mz + lz) - SampleGridSide(traceGrid, mx - lx, mz - lz);
                vote += segVote;
                if (!hasVotedSeg && segVote != 0)
                {
                    votedMx = mx; votedMz = mz; votedLx = lx; votedLz = lz;
                    hasVotedSeg = true;
                }
            }
            if (vote != 0 && hasVotedSeg)
            {
                float hostileDir = vote > 0 ? -1f : 1f;
                if (TryProject(projected, factor, votedMx, votedMz, out float px0, out float py0) &&
                    TryProject(projected, factor, votedMx + hostileDir * votedLx, votedMz + hostileDir * votedLz, out float hx, out float hy))
                {
                    int nearest = 0;
                    float bestD2 = float.MaxValue;
                    for (int k = 0; k < projCount; k++)
                    {
                        float ddx = polyX[k] - px0, ddy = polyY[k] - py0, d2 = ddx * ddx + ddy * ddy;
                        if (d2 < bestD2) { bestD2 = d2; nearest = k; }
                    }
                    float dot = (hx - px0) * normX[nearest] + (hy - py0) * normY[nearest];
                    return dot >= 0f ? 1f : -1f;
                }
            }
        }

        float linkVote = 0f;
        for (int i = 0; i < links.Count; i++)
        {
            WarLinkView link = links[i];
            if (!link.IsContested) continue;
            if (!zoneIndexById.TryGetValue(link.ZoneA, out int ia) || !zoneIndexById.TryGetValue(link.ZoneB, out int ib)) continue;
            WarZoneView za = zones[ia], zb = zones[ib];
            if (za.Owner == 0 || zb.Owner == 0 || za.Owner == zb.Owner) continue;
            WarZoneView friendlyZ = za.Owner == viewerSide ? za : zb;
            WarZoneView enemyZ = za.Owner == viewerSide ? zb : za;
            if (!TryProject(projected, factor, friendlyZ.X, friendlyZ.Z, out float fx, out float fy) ||
                !TryProject(projected, factor, enemyZ.X, enemyZ.Z, out float ex, out float ey)) continue;
            float dx = ex - fx, dy = ey - fy, len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f) continue;
            float mx = (fx + ex) * 0.5f, my = (fy + ey) * 0.5f;
            int nearest = 0; float bestD2 = float.MaxValue;
            for (int k = 0; k < projCount; k++)
            {
                float ddx = polyX[k] - mx, ddy = polyY[k] - my, d2 = ddx * ddx + ddy * ddy;
                if (d2 < bestD2) { bestD2 = d2; nearest = k; }
            }
            linkVote += (dx / len) * normX[nearest] + (dy / len) * normY[nearest];
        }
        return linkVote >= 0f ? 1f : -1f;
    }

    private static int SampleGridSide(TacticalSectorGrid grid, float x, float z)
    {
        if (!grid.WorldToCell(x, z, out int col, out int row)) return 0;
        SectorControl s = grid.GetSectorControl(col, row);
        return s == SectorControl.Friendly ? 1 : s == SectorControl.Hostile ? -1 : 0;
    }

    private void DrawLegacyFrontChords(
        AvQuadBuffer buf, IReadOnlyList<WarFrontView> sideFronts, IReadOnlyList<WarZoneView> zones,
        IReadOnlyList<WarLinkView> links, IReadOnlyList<WarFrontLineView> fronts,
        in WarOrderPreview preview, bool projected, float factor, float px, byte localSide)
    {
        if (fronts.Count == 0) return;
        float minStepSq = (0.35f * px) * (0.35f * px), flankOffset = 2.6f * px, flankHalfW = 1.15f * px, casingHalfW = 1.45f * px;
        byte viewerSide = localSide != 0 ? localSide : (byte)1;

        int frontCount = Math.Min(fronts.Count, MaxFrontLinks);
        for (int i = 0; i < frontCount; i++) clusterVisited[i] = false;

        for (int seed = 0; seed < frontCount && !buf.Overflowed; seed++)
        {
            if (clusterVisited[seed]) continue;
            clusterVisited[seed] = true; clusterIndices.Clear(); clusterQueue.Clear(); clusterQueue.Enqueue(seed);
            WarFrontLineView baseFl = fronts[seed];
            while (clusterQueue.Count > 0)
            {
                int cur = clusterQueue.Dequeue(); clusterIndices.Add(cur);
                for (int cand = 0; cand < frontCount; cand++)
                {
                    if (!clusterVisited[cand] && SameSidePair(fronts[cur], fronts[cand]) && AreComponentsAdjacent(fronts[cur], fronts[cand], zones, links))
                    { clusterVisited[cand] = true; clusterQueue.Enqueue(cand); }
                }
            }

            int legacyCount;
            int count = clusterIndices.Count == 1
                ? ProjectSingleLegacyWorld(baseFl.Points, projected, factor, minStepSq, out legacyCount)
                : BuildMergedFrontPolyline(fronts, projected, factor, minStepSq, out legacyCount);
            if (count < 2) continue;

            clusterLinkIds.Clear();
            for (int c = 0; c < clusterIndices.Count; c++)
            {
                int[] ids = fronts[clusterIndices[c]].LinkIds;
                if (ids != null) for (int k = 0; k < ids.Length && clusterLinkIds.Count < MaxFrontLinks; k++) clusterLinkIds.Add(ids[k]);
            }

            int refCount = CollectFrontLinkDirs(baseFl.SideA, baseFl.SideB, clusterLinkIds, zones, links, projected, factor);
            ComputeJointNormals(count, refCount);

            bool hasFront = TryFindFrontForCluster(sideFronts, fronts, viewerSide, preview, out WarFrontView fv, out bool previewPosture, out bool previewAggr);
            WarPosture posture = previewPosture ? preview.Posture : hasFront ? fv.Posture : WarPosture.Hold;

            if (hasFront && lastSelectedFrontId != 0 && fv.Id == lastSelectedFrontId)
                EmitRibbon(buf, count, 0f, 4.6f * px, AvTheme.Picked.ToRgba().WithAlpha(0.30f));

            if (previewPosture || previewAggr)
                EmitRibbon(buf, count, 0f, 4.4f * px, (previewAggr && preview.Aggressiveness == WarAggressiveness.Rush ? PreviewWarnColor : PreviewColor).WithAlpha(0.38f));

            Rgba sideAColor = SideColor(baseFl.SideA, localSide).WithAlpha(0.88f);
            Rgba sideBColor = baseFl.SideB != 0 ? SideColor(baseFl.SideB, localSide).WithAlpha(0.88f) : NeutralColor.WithAlpha(0.55f);
            if (posture == WarPosture.FallBack) { if (baseFl.SideA == viewerSide) sideAColor = sideAColor.WithAlpha(0.52f); else if (baseFl.SideB == viewerSide) sideBColor = sideBColor.WithAlpha(0.52f); }

            float enemySign = baseFl.SideB == viewerSide ? -1f : 1f;
            if (projected)
            {
                DrawReliefBoundary(buf, count, legacyWorldX, legacyWorldZ, legacyWorldArc, 0, legacyCount, -1f, sideAColor, sideBColor, posture, enemySign, projected, factor, px);
                continue;
            }

            EmitRibbon(buf, count, -flankOffset, flankHalfW, sideAColor);
            EmitRibbon(buf, count, flankOffset, flankHalfW, sideBColor);
            EmitRibbon(buf, count, 0f, casingHalfW, CasingColor);

            if (baseFl.SideB == 0 || posture == WarPosture.FallBack)
            {
                Rgba dashCol = posture == WarPosture.FallBack ? NeutralFrontCoreColor : FrontCoreColor.WithAlpha(0.82f);
                for (int i = 0; i + 1 < count; i++) DrawCappedDash(buf, polyX[i], polyY[i], polyX[i + 1], polyY[i + 1], 6f * px, 5f * px, 1.3f * px, dashCol);
                if (posture == WarPosture.FallBack) DrawPostureMarks(buf, legacyWorldX, legacyWorldZ, legacyWorldArc, 0, legacyCount, WarPosture.FallBack, -enemySign, projected, factor, px, dashCol);
            }
            else if (posture == WarPosture.Attack) { EmitRibbon(buf, count, 0f, 0.90f * px, AttackCoreColor); DrawPostureMarks(buf, legacyWorldX, legacyWorldZ, legacyWorldArc, 0, legacyCount, WarPosture.Attack, enemySign, projected, factor, px, AttackCoreColor); }
            else { EmitRibbon(buf, count, 0f, 0.65f * px, FrontCoreColor); DrawPostureMarks(buf, legacyWorldX, legacyWorldZ, legacyWorldArc, 0, legacyCount, WarPosture.Hold, enemySign, projected, factor, px, FrontCoreColor.WithAlpha(0.88f)); }
        }
    }

    private int ProjectSingleLegacyWorld(WarPoint[] points, bool projected, float factor, float minStepSq, out int legacyCount)
    {
        legacyCount = 0;
        if (points == null || points.Length == 0) return 0;
        int n = Math.Min(points.Length, MaxPolylinePoints);
        float arc = 0f;
        for (int i = 0; i < n; i++)
        {
            legacyWorldX[i] = points[i].X;
            legacyWorldZ[i] = points[i].Z;
            if (i > 0)
            {
                float dx = legacyWorldX[i] - legacyWorldX[i - 1], dz = legacyWorldZ[i] - legacyWorldZ[i - 1];
                arc += Mathf.Sqrt(dx * dx + dz * dz);
            }
            legacyWorldArc[i] = arc;
        }
        legacyCount = n;
        return ProjectWorldArrays(legacyWorldX, legacyWorldZ, 0, n, projected, factor, minStepSq);
    }

    private static bool SameSidePair(in WarFrontLineView a, in WarFrontLineView b) =>
        Math.Min(a.SideA, a.SideB) == Math.Min(b.SideA, b.SideB) && Math.Max(a.SideA, a.SideB) == Math.Max(b.SideA, b.SideB);

    private bool AreComponentsAdjacent(in WarFrontLineView a, in WarFrontLineView b, IReadOnlyList<WarZoneView> zones, IReadOnlyList<WarLinkView> links)
    {
        zoneVisitedA.Clear(); zoneVisitedB.Clear();
        CollectComponentZones(a, links, zoneVisitedA); CollectComponentZones(b, links, zoneVisitedB);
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
                { float dx = a.Points[i].X - b.Points[j].X, dz = a.Points[i].Z - b.Points[j].Z; if (dx * dx + dz * dz <= FrontMergeDistSqM) return true; }
        return false;
    }

    private void CollectComponentZones(in WarFrontLineView fl, IReadOnlyList<WarLinkView> links, HashSet<int> into)
    {
        if (fl.LinkIds == null) return;
        for (int i = 0; i < fl.LinkIds.Length; i++)
            if (linkIndexById.TryGetValue(fl.LinkIds[i], out int li)) { into.Add(links[li].ZoneA); into.Add(links[li].ZoneB); }
    }

    private int BuildMergedFrontPolyline(IReadOnlyList<WarFrontLineView> fronts, bool projected, float factor, float minStepSq, out int legacyCount)
    {
        legacyCount = 0;
        int n = 0;
        for (int c = 0; c < clusterIndices.Count && n < MaxClusterAnchors; c++)
        {
            WarFrontLineView fl = fronts[clusterIndices[c]]; WarPoint[] pts = fl.Points;
            if (pts == null || pts.Length == 0) continue;
            if (pts.Length == 3 && fl.LinkIds != null && fl.LinkIds.Length == 1) { worldAnchorX[n] = pts[1].X; worldAnchorZ[n] = pts[1].Z; n++; }
            else { int step = pts.Length > 8 ? Math.Max(1, pts.Length / 6) : 1; for (int p = 0; p < pts.Length && n < MaxClusterAnchors; p += step) { worldAnchorX[n] = pts[p].X; worldAnchorZ[n] = pts[p].Z; n++; } }
        }
        if (n < 2) return 0;

        int start = 0; float bestD2 = -1f;
        for (int i = 0; i < n; i++) for (int j = i + 1; j < n; j++)
        {
            float dx = worldAnchorX[i] - worldAnchorX[j], dz = worldAnchorZ[i] - worldAnchorZ[j], d2 = dx * dx + dz * dz;
            if (d2 > bestD2) { bestD2 = d2; start = worldAnchorX[i] <= worldAnchorX[j] ? i : j; }
        }
        for (int i = 0; i < n; i++) chainUsed[i] = false;
        chainOrder[0] = start; chainUsed[start] = true;
        for (int s = 1; s < n; s++)
        {
            int prev = chainOrder[s - 1], pick = -1; float minD2 = float.MaxValue;
            for (int j = 0; j < n; j++) if (!chainUsed[j])
            { float dx = worldAnchorX[prev] - worldAnchorX[j], dz = worldAnchorZ[prev] - worldAnchorZ[j], d2 = dx * dx + dz * dz; if (d2 < minD2) { minD2 = d2; pick = j; } }
            chainOrder[s] = pick; chainUsed[pick] = true;
        }
        if (n >= 4)
        {
            bool improved = true; int guard = 0;
            while (improved && guard++ < 16)
            {
                improved = false;
                for (int i = 0; i < n - 3; i++)
                {
                    int a = chainOrder[i], b = chainOrder[i + 1]; float ab = WorldDist(a, b);
                    for (int j = i + 2; j < n - 1; j++)
                        if (WorldDist(a, chainOrder[j]) + WorldDist(b, chainOrder[j + 1]) + 1f < ab + WorldDist(chainOrder[j], chainOrder[j + 1]))
                        { Array.Reverse(chainOrder, i + 1, j - i); b = chainOrder[i + 1]; ab = WorldDist(a, b); improved = true; }
                }
            }
        }

        int sCount = n;
        for (int i = 0; i < n; i++) { smoothX[i] = worldAnchorX[chainOrder[i]]; smoothZ[i] = worldAnchorZ[chainOrder[i]]; }
        if (sCount == 2)
        {
            float dx = smoothX[1] - smoothX[0], dz = smoothZ[1] - smoothZ[0], len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len > 1f) { float ext = Mathf.Min(2500f, len * 0.15f) / len; smoothX[2] = smoothX[1] + dx * ext; smoothZ[2] = smoothZ[1] + dz * ext; smoothX[1] = (smoothX[0] + smoothX[1]) * 0.5f; smoothZ[1] = (smoothZ[0] + smoothZ[1]) * 0.5f; sCount = 3; }
        }
        for (int pass = 0; pass < 2 && sCount >= 3 && sCount * 2 < MaxPolylinePoints; pass++)
        {
            int next = 0; polyX[next] = smoothX[0]; polyY[next++] = smoothZ[0];
            for (int i = 0; i < sCount - 1 && next + 2 < MaxPolylinePoints; i++)
            {
                float x0 = smoothX[i], z0 = smoothZ[i], x1 = smoothX[i + 1], z1 = smoothZ[i + 1];
                if (i > 0) { polyX[next] = 0.75f * x0 + 0.25f * x1; polyY[next++] = 0.75f * z0 + 0.25f * z1; }
                if (i + 1 < sCount - 1) { polyX[next] = 0.25f * x0 + 0.75f * x1; polyY[next++] = 0.25f * z0 + 0.75f * z1; }
            }
            polyX[next] = smoothX[sCount - 1]; polyY[next++] = smoothZ[sCount - 1]; sCount = next;
            for (int i = 0; i < sCount; i++) { smoothX[i] = polyX[i]; smoothZ[i] = polyY[i]; }
        }

        int outCount = 0;
        float arc = 0f;
        legacyCount = Math.Min(sCount, MaxPolylinePoints);
        for (int i = 0; i < legacyCount; i++)
        {
            legacyWorldX[i] = smoothX[i];
            legacyWorldZ[i] = smoothZ[i];
            if (i > 0)
            {
                float dx = legacyWorldX[i] - legacyWorldX[i - 1], dz = legacyWorldZ[i] - legacyWorldZ[i - 1];
                arc += Mathf.Sqrt(dx * dx + dz * dz);
            }
            legacyWorldArc[i] = arc;
        }
        for (int i = 0; i < sCount && outCount < MaxPolylinePoints; i++)
        {
            if (!TryProject(projected, factor, smoothX[i], smoothZ[i], out float x, out float y)) continue;
            if (outCount > 0 && i < sCount - 1) { float dx = x - polyX[outCount - 1], dy = y - polyY[outCount - 1]; if (dx * dx + dy * dy < minStepSq) continue; }
            polyX[outCount] = x; polyY[outCount++] = y;
        }
        return outCount;
    }

    private float WorldDist(int a, int b) { float dx = worldAnchorX[a] - worldAnchorX[b], dz = worldAnchorZ[a] - worldAnchorZ[b]; return Mathf.Sqrt(dx * dx + dz * dz); }

    private bool TryFindFrontForCluster(IReadOnlyList<WarFrontView> fronts, IReadOnlyList<WarFrontLineView> lines, byte preferredSide, in WarOrderPreview preview, out WarFrontView match, out bool previewPosture, out bool previewAggr)
    {
        match = default; previewPosture = previewAggr = false; bool found = false;
        for (int c = 0; c < clusterIndices.Count; c++)
        {
            if (!TryFindFrontForComponent(fronts, lines[clusterIndices[c]].ComponentId, preferredSide, out WarFrontView cand)) continue;
            if (!found || (cand.Posture == WarPosture.Attack && match.Posture != WarPosture.Attack)) { match = cand; found = true; }
            if (preview.Valid && preview.FrontId == cand.Id)
            {
                previewPosture = preview.Verb is WarVerbKind.Posture or WarVerbKind.Directive;
                previewAggr = preview.Verb is WarVerbKind.Aggressiveness or WarVerbKind.Directive;
                match = cand;
                return true;
            }
        }
        return found;
    }

    private static bool TryFindFrontForComponent(IReadOnlyList<WarFrontView> fronts, int componentId, byte preferredSide, out WarFrontView match)
    {
        bool foundAny = false; match = default;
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
            int ptCount = BuildLinkPolyline(link, true, true, zones, ia, ib, projected, factor, 0f);
            if (ptCount < 2) continue;

            float ratio = zones[ia].Strength + zones[ib].Strength > 0.01f ? Mathf.Clamp(zones[ia].Strength / (zones[ia].Strength + zones[ib].Strength), 0.15f, 0.85f) : 0.5f;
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
        float desiredScreenPx = posture == WarPosture.Attack ? 28f : posture == WarPosture.FallBack ? 30f : 24f;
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
            if (posture == WarPosture.Attack)
            {
                float cx = mx + nx * (2.6f * px), cy = my + ny * (2.6f * px);
                float deg = Mathf.Atan2(ny, nx) * Mathf.Rad2Deg;
                AvStrokes.Chevron(buf, cx, cy, 5.6f * px, deg, 2.35f * px, casing);
                AvStrokes.Chevron(buf, cx, cy, 5.2f * px, deg, 1.35f * px, ink);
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
            if (count > 0 && i < points.Length - 1) { float dx = x - polyX[count - 1], dy = y - polyY[count - 1]; if (dx * dx + dy * dy < minStepSq) continue; }
            polyX[count] = x; polyY[count++] = y;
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
            linkMidX[refCount] = (fx + tx) * 0.5f; linkMidY[refCount] = (fy + ty) * 0.5f;
            linkDirX[refCount] = dx / len; linkDirY[refCount++] = dy / len;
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
            normX[i] = nx * miter; normY[i] = ny * miter;
        }
        if (refCount <= 0) return;

        float vote = 0f;
        for (int i = 0; i < count; i++)
        {
            int best = 0; float bestD2 = float.MaxValue;
            for (int r = 0; r < refCount; r++) { float dx = polyX[i] - linkMidX[r], dy = polyY[i] - linkMidY[r], d2 = dx * dx + dy * dy; if (d2 < bestD2) { bestD2 = d2; best = r; } }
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
            if (!alive) { AvStrokes.Line(buf, sx - 4.5f * px, sy - 4.5f * px, sx + 4.5f * px, sy + 4.5f * px, 1.3f * px, HostileColor); AvStrokes.Line(buf, sx - 4.5f * px, sy + 4.5f * px, sx + 4.5f * px, sy - 4.5f * px, 1.3f * px, HostileColor); }
        }
    }

    private void DrawActiveEffects(AvQuadBuffer buf, IReadOnlyList<WarEffectView> effects, IReadOnlyList<WarZoneView> zones, float gameTime, bool projected, float factor, float px, float now)
    {
        jammedZoneIds.Clear();
        float pulse = 0.5f + 0.5f * Mathf.Sin(now * 4.5f);
        for (int i = 0; i < effects.Count && !buf.Overflowed; i++)
        {
            WarEffectView eff = effects[i];
            if (eff.TargetKind != WarEffectTargetKind.Zone || eff.UntilGameTime <= gameTime) continue;
            if (!zoneIndexById.TryGetValue(eff.TargetId, out int zi) || !TryProject(projected, factor, zones[zi].X, zones[zi].Z, out float cx, out float cy)) continue;
            string lbl = eff.Label ?? string.Empty;
            if (lbl == "radar_jam" || lbl == "ad_net_down" || lbl == "comms_blackout" || eff.Stat == "air_defense")
            {
                if (!jammedZoneIds.Add(eff.TargetId)) continue;
                AvStrokes.DashedRing(buf, cx, cy, (16.5f + 2.5f * pulse) * px, 12, 0.54f, 1.9f * px, CyberCyanColor.WithAlpha(0.55f + 0.38f * pulse));
                AvStrokes.DashedRing(buf, cx, cy, 13.0f * px, 8, 0.45f, 1.2f * px, CyberCyanColor.WithAlpha(0.65f));
            }
            else if (lbl == "sof_watch")
            {
                AvStrokes.DashedRing(buf, cx, cy, 15.0f * px, 10, 0.45f, 1.4f * px, SofGreenColor.WithAlpha(0.70f + 0.25f * pulse));
                float a = now * 1.8f; AvStrokes.Line(buf, cx, cy, cx + Mathf.Cos(a) * 12f * px, cy + Mathf.Sin(a) * 12f * px, 1.1f * px, SofGreenColor.WithAlpha(0.65f));
            }
            else if (lbl == "sof_lase") { AvStrokes.Cross(buf, cx, cy, (6.5f + 1.5f * pulse) * px, 1.5f * px, SofGreenColor); AvStrokes.Diamond(buf, cx, cy, 4.0f * px, 1.2f * px, AttackCoreColor); }
            else if (lbl == "sof_sabotage") AvStrokes.DashedRing(buf, cx, cy, 13.5f * px, 6, 0.5f, 1.5f * px, PreviewWarnColor);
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

    private void DrawOffensives(AvQuadBuffer buf, WarSnapshotView snapshot, bool projected, float factor, float px, byte localSide)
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
        // A secure order may be waiting for funds or a free slot. Keep its endpoint visible.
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

    private void DrawOrderPreview(AvQuadBuffer buf, WarSnapshotView snapshot, IReadOnlyList<WarZoneView> zones, in WarOrderPreview preview, bool projected, float factor, float px, byte localSide)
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
        else if (preview.Verb == WarVerbKind.Reassign)
        {
            int fromZoneId = 0, toZoneId = 0;
            for (int r = 0; r < snapshot.Regiments.Count; r++) if (snapshot.Regiments[r].Id == preview.RegimentId) { fromZoneId = snapshot.Regiments[r].ZoneId; break; }
            for (int f = 0; f < snapshot.Fronts.Count; f++) if (snapshot.Fronts[f].Id == preview.TargetFrontId) { toZoneId = snapshot.Fronts[f].HqZoneId; break; }
            if (!zoneIndexById.TryGetValue(fromZoneId, out int fIdx) || !zoneIndexById.TryGetValue(toZoneId, out int tIdx)) return;
            if (!TryProject(projected, factor, zones[fIdx].X, zones[fIdx].Z, out float sx, out float sy) ||
                !TryProject(projected, factor, zones[tIdx].X, zones[tIdx].Z, out float ex, out float ey) ||
                !TryBuildCurvedArrow(sx, sy, ex, ey, -0.12f, px, out float bx, out float by, out float tipDx, out float tipDy)) return;
            DrawDashedCurveArrow(buf, bx, by, tipDx, tipDy, ghost, px);
            AvStrokes.Ring(buf, sx, sy, 14f * px, 12, 1.6f * px, ghost);
            AvStrokes.DashedRing(buf, ex, ey, 16f * px, 10, 0.55f, 1.8f * px, ghost);
        }
    }

    private void TickWarFeedbackAndChip(float now)
    {
        WarSnapshotView snap = WarState.Snapshot;
        IReadOnlyList<WarZoneView> zones = snap.Zones; IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        IReadOnlyList<WarOffensiveView> offs = snap.Offensives; IReadOnlyList<WarEffectView> effects = snap.Effects;
        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;

        byte localSide = WarState.LocalSide;
        if (localSide == 0) { ReleaseZoneChip(); feedbackSeeded = false; return; }

        if (!feedbackSeeded)
        {
            feedbackSeeded = true;
            for (int i = 0; i < zones.Count; i++) seenZoneOwners[zones[i].Id] = zones[i].Owner;
            for (int i = 0; i < fronts.Count; i++) seenFrontHqAlive[fronts[i].Id] = fronts[i].HqAlive;
            for (int i = 0; i < offs.Count; i++) seenOffPhases[offs[i].Id] = offs[i].Phase;
            for (int i = 0; i < effects.Count; i++) seenEffectIds.Add(effects[i].Id);
            for (int i = 0; i < sites.Count; i++) seenSiteActions[sites[i].Id] = sites[i].ActiveActionLabel ?? string.Empty;
        }
        else
        {
            for (int i = 0; i < zones.Count; i++)
            {
                WarZoneView z = zones[i];
                if (seenZoneOwners.TryGetValue(z.Id, out byte prev) && prev != z.Owner)
                {
                    bool ours = z.Owner == localSide; string zn = string.IsNullOrEmpty(z.Name) ? "Sector " + z.Id : z.Name;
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
                    bool ours = f.Side == localSide; string who = string.IsNullOrEmpty(f.CommanderName) ? "Front " + f.Id : f.CommanderName;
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
                    string tgt = ZoneName(target);
                    string kind = o.IsAirAssault ? "AIR ASSAULT" : o.Phase == WarOffensivePhase.Attack ? "OFFENSIVE" : "BUILDUP";
                    bool ours = o.Side == localSide;
                    EmitJuice(now, "war:off:" + o.Id + ":" + o.Phase, "theater", ours ? HudTone.Ready : HudTone.Caution,
                        (ours ? "OUR " : "HOSTILE ") + kind + ": " + tgt, (ours ? "Friendly " : "Enemy ") + kind.ToLowerInvariant() + " targeting " + tgt + ".", AvUiCue.Engage);
                }
                seenOffPhases[o.Id] = o.Phase;
            }
            for (int i = 0; i < effects.Count; i++)
            {
                WarEffectView e = effects[i];
                if (seenEffectIds.Add(e.Id) && e.UntilGameTime > snap.GameTime && TryOpsChatter(e.Label ?? string.Empty, out string t, out string l))
                    EmitJuice(now, "war:eff:" + e.Id, "ops", HudTone.Info, t, l, AvUiCue.Engage);
            }
            for (int i = 0; i < sites.Count; i++)
            {
                WarOpsSiteView s = sites[i]; string act = s.ActiveActionLabel ?? string.Empty;
                if (seenSiteActions.TryGetValue(s.Id, out string prevAct) && !string.IsNullOrEmpty(act) && !string.Equals(act, prevAct, StringComparison.Ordinal))
                    EmitJuice(now, "war:site:" + s.Id + ":" + act, "ops", HudTone.Info, "OPS ACTIVE: " + act.ToUpperInvariant(), s.Family.ToString().ToUpperInvariant() + " executing " + act + ".", AvUiCue.Engage);
                seenSiteActions[s.Id] = act;
            }
        }
        UpdatePilotZoneChip(in snap, localSide);
    }

    private void EmitJuice(float now, string key, string channel, HudTone tone, string notice, string radioLine, AvUiCue cue)
    {
        if (HudBus.Bound) HudBus.Notice(channel, tone, notice, null);
        if (ChatterBus.Active) { ChatterSpeaker spk = ChatterBus.Station(ChatterNet.Command, "COMMAND"); if (spk != null) ChatterBus.Say(spk, key, radioLine, ChatterPriority.Tactical); }
        if (now >= nextSoundAt) { nextSoundAt = now + 2.0f; AvUiSound.Play(cue); }
    }

    private static bool TryOpsChatter(string tag, out string title, out string line)
    {
        (title, line) = tag switch
        {
            "barrage" => ("ARTILLERY BARRAGE", "Steel rain inbound on target grid."),
            "precision_strike" => ("ORBITAL ROD STRIKE", "Kinetic penetrator inbound."),
            "smoke_emp" => ("SMOKE / EMP BURST", "EMP screen deployed over grid."),
            "asat_launch" => ("ASAT INTERCEPT LAUNCH", "Anti-satellite interceptor away."),
            "radar_jam" => ("CYBER RADAR JAMMING", "Hostile search radars degraded."),
            "ad_net_down" => ("AD NET COMPROMISED", "Enemy SAM datalink disrupted."),
            "comms_blackout" => ("COMMS BLACKOUT", "Enemy C2 frequencies jammed."),
            "sof_lase" => ("SOF LASER MARK", "Ground team lasing target."),
            "sof_sabotage" => ("SOF SABOTAGE", "Special forces hit enemy logistics."),
            "sof_watch" => ("SOF WATCH POST", "Forward recon team on station."),
            _ => (string.Empty, string.Empty),
        };
        return title.Length > 0;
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
        int bestIdx = -1; float bestDistSq = float.MaxValue;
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
        string zName = ZoneName(zv).ToUpperInvariant();
        string text = zName + " · " + ownerTag + " " + Mathf.RoundToInt(Mathf.Clamp01(zv.Strength) * 100f).ToString(CultureInfo.InvariantCulture) + "%";
        string detail = zv.CandidateOwner != zv.Owner && zv.CaptureHoldSeconds > 0f ? "CONTESTED"
            : zv.Owner != 0 && zv.Supply <= 0.10f ? "CUT OFF!"
            : "SUP " + Mathf.RoundToInt(Mathf.Clamp01(zv.Supply) * 100f).ToString(CultureInfo.InvariantCulture) + "%";
        if (IsMainEffortZone(in snapshot, localSide, zv.Id)) detail = "MAIN · " + detail;
        HudTone tone = zv.Owner == localSide ? (zv.Supply <= 0.10f ? HudTone.Caution : HudTone.Ready) : (zv.CandidateOwner == localSide ? HudTone.Info : HudTone.Warning);
        zoneChipHandle.Set(tone, text, detail, Mathf.Clamp01(zv.Strength));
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
            if (walked + len >= target || i + 2 >= count) { float lt = Mathf.Clamp01((target - walked) / len); x = polyX[i] + dx * lt; y = polyY[i] + dy * lt; tx = dx / len; ty = dy / len; return; }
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
        for (int k = 0; k < ArrowCurvePoints; k++) { float t = k / (ArrowCurvePoints - 1f), u = 1f - t; polyX[k] = u * u * ax + 2f * u * t * cx + t * t * bx; polyY[k] = u * u * ay + 2f * u * t * cy + t * t * by; }
        tipDx = polyX[ArrowCurvePoints - 1] - polyX[ArrowCurvePoints - 2]; tipDy = polyY[ArrowCurvePoints - 1] - polyY[ArrowCurvePoints - 2];
        float tipLen = Mathf.Sqrt(tipDx * tipDx + tipDy * tipDy);
        if (tipLen < 1e-4f) return false;
        tipDx /= tipLen; tipDy /= tipLen; return true;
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
                AvStrokes.Chevron(buf, fx0 + dx * .6f, fy0 + dy * .6f, 8f * px, Mathf.Atan2(dy, dx) * Mathf.Rad2Deg, 1.8f * px, color);
            fx0 = fx1; fy0 = fy1;
        }
    }

    private static bool IsCausalFresh(float nowGame) =>
        !string.IsNullOrWhiteSpace(WarState.LastCausalSentence) && WarState.LastCausalTime >= 0f &&
        (nowGame - WarState.LastCausalTime) >= -0.5f && (nowGame - WarState.LastCausalTime) <= CausalDisplaySeconds;

    private void DrawRegiments(AvQuadBuffer buf, IReadOnlyList<WarRegimentView> regiments, IReadOnlyList<WarZoneView> zones, bool projected, float factor, float px, byte localSide)
    {
        if (regiments.Count == 0) return;
        regCountByZone.Clear(); regCursorByZone.Clear();
        for (int i = 0; i < regiments.Count; i++) regCountByZone[regiments[i].ZoneId] = regCountByZone.TryGetValue(regiments[i].ZoneId, out int c) ? c + 1 : 1;
        float halfW = 5.0f * px, halfH = 3.2f * px, barH = 2.0f * px;
        for (int i = 0; i < regiments.Count && !buf.Overflowed; i++)
        {
            WarRegimentView reg = regiments[i];
            if (!zoneIndexById.TryGetValue(reg.ZoneId, out int zi) || !TryProject(projected, factor, zones[zi].X, zones[zi].Z, out float zx, out float zy)) continue;
            int total = regCountByZone[reg.ZoneId], slot = regCursorByZone.TryGetValue(reg.ZoneId, out int cur) ? cur : 0;
            regCursorByZone[reg.ZoneId] = slot + 1;
            int row = slot / 4, col = slot % 4, rowCount = total > 4 && row == 0 ? 4 : (total - row * 4);
            float cx = zx + (col - (rowCount - 1) * 0.5f) * 14f * px, cy = zy - (zones[zi].Kind == WarZoneKind.Airbase ? 17.5f : 14f) * px - row * 12.5f * px;

            Rgba sideColor = SideColor(reg.Side, localSide);
            AvStrokes.Fill(buf, cx - halfW - px, cy - halfH - px, (halfW + px) * 2f, (halfH + px) * 2f, CasingColor);
            AvStrokes.Fill(buf, cx - halfW, cy - halfH, halfW * 2f, halfH * 2f, sideColor.WithAlpha(0.32f));
            DrawRectOutline(buf, cx, cy, halfW, halfH, 1.1f * px, sideColor);

            if (reg.Role == WarRegimentRole.Line) { AvStrokes.Line(buf, cx - 3.3f * px, cy - 1.9f * px, cx + 3.3f * px, cy + 1.9f * px, 1.0f * px, FrontCoreColor); AvStrokes.Line(buf, cx - 3.3f * px, cy + 1.9f * px, cx + 3.3f * px, cy - 1.9f * px, 1.0f * px, FrontCoreColor); }
            else if (reg.Role == WarRegimentRole.Strike) AvStrokes.Chevron(buf, cx, cy, 4.8f * px, 90f, 1.25f * px, FrontCoreColor);
            else AvStrokes.Line(buf, cx - 3.2f * px, cy - 1.9f * px, cx + 3.2f * px, cy + 1.9f * px, 1.1f * px, FrontCoreColor);
            DrawProgressBar(buf, cx, cy - halfH - 2.8f * px, halfW * 2f, barH, reg.Readiness, reg.Readiness >= 0.55f ? ReadyGoodColor : reg.Readiness >= 0.25f ? BuildUpBarColor : ReadyLowColor, px);
        }
    }

    private static string PickPlanSentence(WarSnapshotView snapshot, byte localSide, out byte planSide)
    {
        planSide = localSide != 0 ? localSide : (byte)1;
        IReadOnlyList<WarFrontView> fronts = snapshot.Fronts;
        if (fronts.Count == 0) return string.Empty;
        int activeFrontId = 0;
        for (int o = 0; o < snapshot.Offensives.Count; o++) if (snapshot.Offensives[o].Side == planSide && snapshot.Offensives[o].Phase != WarOffensivePhase.Cooldown) { activeFrontId = snapshot.Offensives[o].FrontId; break; }
        string best = string.Empty; int bestWeight = -1;
        string active = null;
        for (int f = 0; f < fronts.Count; f++)
        {
            WarFrontView front = fronts[f];
            if (front.Side != planSide || string.IsNullOrWhiteSpace(front.PlanSentence)) continue;
            if (front.Directive.Priority == WarPriority.Main) return "MAIN · " + front.PlanSentence;
            if (front.Id == activeFrontId) active = front.PlanSentence;
            int w = front.RegimentCount * 16 + front.LinkCount;
            if (w > bestWeight) { bestWeight = w; best = front.PlanSentence; }
        }
        return active ?? best;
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
        AvStrokes.Line(buf, cx - r, cy, cx + r, cy, w, color); AvStrokes.Line(buf, cx, cy - r, cx, cy + r, w, color);
        float d = r * 0.62f;
        AvStrokes.Line(buf, cx - d, cy - d, cx + d, cy + d, w * 0.85f, color); AvStrokes.Line(buf, cx - d, cy + d, cx + d, cy - d, w * 0.85f, color);
    }

    private static void DrawRectOutline(AvQuadBuffer buf, float cx, float cy, float halfW, float halfH, float width, Rgba color)
    {
        float x0 = cx - halfW, x1 = cx + halfW, y0 = cy - halfH, y1 = cy + halfH;
        AvStrokes.Line(buf, x0, y0, x1, y0, width, color); AvStrokes.Line(buf, x1, y0, x1, y1, width, color);
        AvStrokes.Line(buf, x1, y1, x0, y1, width, color); AvStrokes.Line(buf, x0, y1, x0, y0, width, color);
    }

    private static void DrawCappedDash(AvQuadBuffer buf, float ax, float ay, float bx, float by, float dash, float gap, float width, Rgba color)
    {
        float dx = bx - ax, dy = by - ay, len = Mathf.Sqrt(dx * dx + dy * dy);
        if (len < 1e-4f) return;
        float step = dash + gap;
        if (len / step > 48f) { float s = (len / 48f) / step; dash *= s; gap *= s; }
        AvStrokes.DashedLine(buf, ax, ay, bx, by, dash, gap, width, color);
    }

    private void DrawPlayerDrawnFronts(AvQuadBuffer buf, IReadOnlyList<WarFrontView> fronts, bool projected, float factor, float px, byte localSide)
    {
        if (fronts == null || fronts.Count == 0) return;
        float minStepSq = (1.5f * px) * (1.5f * px);
        for (int i = 0; i < fronts.Count && !buf.Overflowed; i++)
        {
            WarFrontView f = fronts[i];
            if (!f.IsPlayerDrawn || f.ControlPoints == null || f.ControlPoints.Length < 2) continue;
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

    private void DrawBrigades(
        AvQuadBuffer buf, IReadOnlyList<WarBrigadeView> brigades, IReadOnlyList<WarZoneView> zones,
        bool projected, float factor, float px, byte localSide)
    {
        if (brigades == null || brigades.Count == 0) return;
        float halfW = 7.0f * px, halfH = 4.6f * px, barH = 2.0f * px;
        for (int i = 0; i < brigades.Count && !buf.Overflowed; i++)
        {
            WarBrigadeView b = brigades[i];
            float wx = b.X, wz = b.Z;
            if (Mathf.Abs(wx) < 0.01f && Mathf.Abs(wz) < 0.01f)
            {
                if (!zoneIndexById.TryGetValue(b.TargetZoneId, out int zi)) continue;
                wx = zones[zi].X;
                wz = zones[zi].Z;
            }
            if (!TryProject(projected, factor, wx, wz, out float cx, out float cy)) continue;

            bool selected = CommandOverlayState.IsBrigadeSelected(b.Id);
            Rgba sideColor = SideColor(b.Side, localSide);
            Rgba borderColor = selected ? AvTheme.Picked.ToRgba() : sideColor;

            // Micro-override order vector line from brigade to its direct target.
            if (b.HasMicroOrder && TryProject(projected, factor, b.MicroTargetX, b.MicroTargetZ, out float tx, out float ty))
            {
                Rgba orderCol = b.FocusUnitId != 0 ? HostileColor : BuildUpBarColor;
                DrawCappedDash(buf, cx, cy, tx, ty, 6f * px, 4f * px, 1.5f * px, orderCol.WithAlpha(selected ? 0.96f : 0.72f));
                AvStrokes.Ring(buf, tx, ty, 4.2f * px, 10, 1.25f * px, orderCol);
            }

            if (selected)
                DrawRectOutline(buf, cx, cy, halfW + 2.6f * px, halfH + 2.6f * px, 1.4f * px, AvTheme.Picked.ToRgba());

            AvStrokes.Fill(buf, cx - halfW - px, cy - halfH - px, (halfW + px) * 2f, (halfH + px) * 2f, CasingColor);
            AvStrokes.Fill(buf, cx - halfW, cy - halfH, halfW * 2f, halfH * 2f, sideColor.WithAlpha(selected ? 0.46f : 0.30f));
            DrawRectOutline(buf, cx, cy, halfW, halfH, (selected ? 1.5f : 1.15f) * px, borderColor);

            DrawBrigadeTemplateGlyph(buf, b.Template, cx, cy, halfW, halfH, px, FrontCoreColor);

            // Mission corner pip (top-right)
            if (b.Mission == WarBrigadeMission.MicroOverride || b.Mission == WarBrigadeMission.Garrison ||
                b.Mission == WarBrigadeMission.Patrol || b.Mission == WarBrigadeMission.FireSupport)
            {
                Rgba pipCol = b.Mission == WarBrigadeMission.MicroOverride ? BuildUpBarColor
                    : b.Mission == WarBrigadeMission.Garrison ? ReadyGoodColor
                    : b.Mission == WarBrigadeMission.Patrol ? CyberCyanColor : AttackCoreColor;
                AvStrokes.Fill(buf, cx + halfW - 2.6f * px, cy + halfH - 2.6f * px, 2.6f * px, 2.6f * px, pipCol);
            }

            float ratio = b.MaxCount > 0 ? Mathf.Clamp01((float)b.AliveCount / b.MaxCount) : Mathf.Clamp01(b.Readiness);
            Rgba barCol = ratio >= 0.55f ? ReadyGoodColor : ratio >= 0.25f ? BuildUpBarColor : ReadyLowColor;
            DrawProgressBar(buf, cx, cy - halfH - 2.8f * px, halfW * 2f, barH, ratio, barCol, px);
        }
    }

    private static void DrawBrigadeTemplateGlyph(AvQuadBuffer buf, WarBrigadeTemplate template, float cx, float cy, float halfW, float halfH, float px, Rgba ink)
    {
        float gx = halfW * 0.62f, gy = halfH * 0.56f, w = 1.05f * px;
        switch (template)
        {
            case WarBrigadeTemplate.Armored:
                AvStrokes.Ring(buf, cx, cy, gy * 0.85f, 10, w, ink);
                break;
            case WarBrigadeTemplate.Mech:
                AvStrokes.Line(buf, cx - gx, cy - gy, cx + gx, cy + gy, w, ink);
                AvStrokes.Line(buf, cx - gx, cy + gy, cx + gx, cy - gy, w, ink);
                AvStrokes.Ring(buf, cx, cy, gy * 0.65f, 8, w * 0.9f, ink);
                break;
            case WarBrigadeTemplate.Recon:
                AvStrokes.Line(buf, cx - gx, cy - gy, cx + gx, cy + gy, w * 1.1f, ink);
                break;
            case WarBrigadeTemplate.ShoradSam:
                AvStrokes.Chevron(buf, cx, cy - gy * 0.1f, 4.6f * px, 90f, w, ink);
                AvStrokes.Line(buf, cx, cy - gy, cx, cy + gy * 0.5f, w, ink);
                break;
            case WarBrigadeTemplate.Artillery:
                AvStrokes.Fill(buf, cx - 1.7f * px, cy - 1.7f * px, 3.4f * px, 3.4f * px, ink);
                break;
            case WarBrigadeTemplate.Engineer:
                AvStrokes.Line(buf, cx - gx * 0.7f, cy - gy * 0.7f, cx - gx * 0.7f, cy + gy * 0.7f, w, ink);
                AvStrokes.Line(buf, cx - gx * 0.7f, cy + gy * 0.7f, cx + gx * 0.7f, cy + gy * 0.7f, w, ink);
                AvStrokes.Line(buf, cx, cy - gy * 0.7f, cx, cy + gy * 0.7f, w, ink);
                AvStrokes.Line(buf, cx + gx * 0.7f, cy - gy * 0.7f, cx + gx * 0.7f, cy + gy * 0.7f, w, ink);
                break;
            case WarBrigadeTemplate.UrbanAssault:
                AvStrokes.Chevron(buf, cx - 1.8f * px, cy, 3.8f * px, 90f, w, ink);
                AvStrokes.Chevron(buf, cx + 1.8f * px, cy, 3.8f * px, 90f, w, ink);
                break;
            case WarBrigadeTemplate.ConvoyEscort:
                AvStrokes.Line(buf, cx - gx, cy + gy * 0.45f, cx + gx, cy + gy * 0.45f, w, ink);
                AvStrokes.Line(buf, cx - gx, cy - gy * 0.45f, cx + gx, cy - gy * 0.45f, w, ink);
                break;
            default:
                AvStrokes.Line(buf, cx - gx, cy - gy * 0.5f, cx + gx, cy - gy * 0.5f, w * 1.1f, ink);
                break;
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
                    AvStrokes.DashedRing(buf, cx, cy, 8.2f * px, 12, 1.3f * px, 0.55f, accent);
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
        int[] probes = { mid, start, end };
        for (int i = 0; i < probes.Length; i++)
        {
            int idx = probes[i];
            if (TryProject(true, factor, wx[idx], wz[idx], out float x0, out float y0) &&
                TryProject(true, factor, wx[idx] + 500f, wz[idx], out float x1, out float y1))
            {
                float d = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                if (d > 1e-4f) return (500f / d) * px;
            }
        }
        return px / Mathf.Max(1e-6f, factor);
    }

    private static byte ResolveLocalSide(FactionHQ hq) =>
        hq != null && GameAccess.TryGetLocalFaction(out FactionHQ own) && hq == own ? WarState.LocalSide : (byte)0;

    private static Rgba SideColor(byte side, byte localSide)
    {
        if (side == 0) return NeutralColor;
        if (localSide != 0) return side == localSide ? FriendlyColor : side <= 2 ? HostileColor : side == 3 ? ExtraFactionColor : ExtraFactionAltColor;
        return side switch { 1 => FriendlyColor, 2 => HostileColor, 3 => ExtraFactionColor, _ => ExtraFactionAltColor };
    }

    private static Rgba MixRgb(Rgba a, Rgba b, float t) => new Rgba(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);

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

            // Mixed case: tracked micro caps made every callout wide enough to hit the ellipsis.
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

    private void UpdateCallouts(
        AvQuadBuffer buf, WarSnapshotView snapshot, RectTransform viewport,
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

        // Priority 1: Selected Front HQ / Primary Contested Objective Pill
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
                    string text = "#" + f.Id.ToString(CultureInfo.InvariantCulture) + "  " + DirectiveLabel(in f) +
                                  " · " + zName + " · " + TempoShort(f.Aggressiveness);
                    Color accent = AvTheme.Picked;
                    if (TryPlaceCallout(buf, viewport, z.X, z.Z, text, accent, accent.ToRgba(), true, projected, factor, px))
                        calledOutZoneIds.Add(z.Id);
                }
                break;
            }
        }

        // Priority 2: Other Active Fronts & Active Offensives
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
                    string phase = off.Phase == WarOffensivePhase.BuildUp ? "Staging" : off.Phase == WarOffensivePhase.Attack ? "Attack" : "Exhausted";
                    if (isLocal && off.PathZoneIds.Length > 1) phase += " " + (step + 1) + "/" + off.PathZoneIds.Length;
                    string text = "#" + off.FrontId.ToString(CultureInfo.InvariantCulture) + "  " + ZoneName(z) + " · " + phase;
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

        // Priority 3: Contested Sectors & Major Airbases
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
                // "Sandrift Airbase · Airbase" said the same word twice.
                string text = zName.IndexOf("airbase", StringComparison.OrdinalIgnoreCase) >= 0 ? zName : zName + " · Airbase";
                Rgba sideRgba = SideColor(z.Owner, localSide);
                if (TryPlaceCallout(buf, viewport, z.X, z.Z, text, AvTheme.Unity(sideRgba), sideRgba, false, projected, factor, px))
                    calledOutZoneIds.Add(z.Id);
            }
        }

        for (int i = activeCalloutCount; i < MaxCallouts; i++)
        {
            if (calloutPool[i] != null) AvBind.Active(calloutPool[i].Root, false);
        }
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
        WarPosture.Attack => "Attack",
        WarPosture.FallBack => "Fall back",
        _ => "Hold",
    };

    private static string TempoShort(WarAggressiveness tempo) => tempo switch
    {
        WarAggressiveness.Careful => "Careful",
        WarAggressiveness.Rush => "Rush",
        _ => "Balanced",
    };
}
