using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Decides on the host where trenches are dug along the front, when they grow, get cut off, are relieved or vanish; on
/// clients it keeps the received trenches for drawing.
/// </summary>
internal sealed class TrenchManager : MonoBehaviour, ISceneService
{
    public const int MaximumActiveLines = 8;
    private const float TraceRefreshSeconds = 5f;
    private const float BuildAttemptSeconds = 2f;
    private const float SimulationSeconds = 0.75f;
    private const float RetireSeconds = 300f;

    private const int MaximumFactions = 8;
    private const int RefusalReportAttempts = 15;

    private const float RescanSeconds = 90f;
    private const float RefusalReportSeconds = 60f;

    private TrenchesSettings settings;
    private TrenchInstancedRenderer visuals;
    private TerritoryControlView territory;

    private readonly List<TrenchLine> lines = new List<TrenchLine>(MaximumActiveLines);
    private readonly Dictionary<int, TrenchGarrison> garrisons = new Dictionary<int, TrenchGarrison>(MaximumActiveLines);
    private readonly Dictionary<int, TrenchLine> clientLines = new Dictionary<int, TrenchLine>(MaximumActiveLines);
    private readonly List<TrenchLine> clientLineList = new List<TrenchLine>(MaximumActiveLines);

    private readonly FrontlineTracePoint[] tracePoints = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
    private readonly int[] traceLengths = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly float[] tracePressure = new float[FrontlineTraceLimits.MaximumTraces];
    private readonly int[] traceOrder = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly int[] traceOffset = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly int[] traceFrontIds = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly int[] traceLinkIds = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly bool[] traceIsFallback = new bool[FrontlineTraceLimits.MaximumTraces];
    private readonly FrontlineTracePoint[] territoryPointsScratch = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
    private readonly int[] territoryLengthsScratch = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly float[] territoryPressureScratch = new float[FrontlineTraceLimits.MaximumTraces];
    private readonly FactionHQ[] factions = new FactionHQ[MaximumFactions];
    private int factionCount;
    private int factionIndex;
    private int traceCount;
    private int traceIndex;
    private int windowStart;

    private struct LineWarLink
    {
        public int FrontId;
        public int LinkId;
        public bool IsFallbackLine;
    }

    private readonly Dictionary<int, LineWarLink> lineWarLinks = new Dictionary<int, LineWarLink>(MaximumActiveLines);
    private int lastDirectiveRevision = -1;

    private readonly int[] factionTrace = new int[MaximumFactions];
    private readonly int[] factionWindow = new int[MaximumFactions];
    private readonly int[] factionLastOrdered = new int[MaximumFactions];
    private readonly float[] factionExhaustedAt = new float[MaximumFactions];
    private float nextOverlapLog;
    private readonly int[] factionIds = new int[MaximumFactions];
    private readonly float[] airfieldX = new float[TrenchTraceMath.MaximumAirfields];
    private readonly float[] airfieldZ = new float[TrenchTraceMath.MaximumAirfields];
    private int airfieldCount;

    private int nextLineId = 1;
    private float nextTraceRefresh;
    private float nextBuildAttempt;

    private const double PlanBudgetMs = 0.35;
    private const int PlanFrameStride = 3;
    private const float ConfigRefreshSeconds = 0.5f;
    private bool cachedEnabled = true;
    private int cachedMaxPositions = MaximumActiveLines;
    private bool cachedModuleAllowed = true;
    private float nextConfigRefresh;
    private TrenchPlanner.PlanJob planJob;
    private int planMaximum;
    private int planFrontId;
    private int planLinkId;
    private bool planIsFallback;

    private TrenchPlanner.PlanJob growJob;
    private TrenchStage growBefore;
    private TrenchLine reinforceLine;
    private bool reinforceBegun;

    private const int ReinforceSpawnsPerFrame = 1;

    private const int CommitStages = 2;
    private sealed class CommitJob
    {
        public TrenchLine Line;
        public int Maximum, Stage;
        public int FrontId, LinkId;
        public bool IsFallbackLine;
        public TrenchGarrison Garrison;
    }
    private CommitJob commitJob;
    private float nextSimulationTick;
    private float nextSeedDelay;
    private float nextGrowthWarning;
    private float nextGarrisonWarning;
    private float nextRefusalWarning;
    private int planRefusals;
    private readonly int[] lastTraceReport = new int[MaximumFactions];

    public event Action OnLinesChanged;

    public IReadOnlyList<TrenchLine> Lines => lines;

    internal IReadOnlyList<TrenchLine> DisplayLines => GameAccess.IsServer() ? Lines : clientLineList;

    internal void ReceiveGeometry(int id, int ownerHash, TrenchStage stage,
        Vector3[] curve, Vector3[] threat, Vector3[] support, Vector3[] redoubt,
        Vector3[][] links, Vector3[][] spurs)
    {
        if (GameAccess.IsServer() || !BoscaliMission.FortificationsAllowed) return;
        if (clientLines.TryGetValue(id, out TrenchLine held) && SameGeometry(held, stage, curve, support, redoubt, links, spurs))
            return;

        SnapHeights(curve);
        SnapHeights(support);
        SnapHeights(redoubt);
        SnapHeights(links);
        SnapHeights(spurs);
        var line = TrenchLine.FromNetwork(id, ownerHash, stage, curve, threat, support, redoubt, links, spurs);
        if (clientLines.ContainsKey(id))
        {
            clientLines[id] = line;
            for (int i = 0; i < clientLineList.Count; i++)
                if (clientLineList[i].Id == id) { clientLineList[i] = line; break; }
        }
        else
        {
            if (clientLines.Count >= MaximumActiveLines) return;
            clientLines.Add(id, line);
            clientLineList.Add(line);
        }
        if (visuals != null) visuals.SetLine(line, EarthTintFor(line));
        OnLinesChanged?.Invoke();
    }

    private static bool SameGeometry(TrenchLine held, TrenchStage stage, Vector3[] curve, Vector3[] support,
        Vector3[] redoubt, Vector3[][] links, Vector3[][] spurs)
    {
        static int Len<T>(T[] a) => a?.Length ?? 0;
        static bool SameXZ(Vector3[] a, Vector3[] b)
        {
            if (Len(a) != Len(b)) return false;
            if (a == null || a.Length == 0) return true;
            Vector3 a0 = a[0], b0 = b[0], a1 = a[a.Length - 1], b1 = b[b.Length - 1];
            return Mathf.Abs(a0.x - b0.x) < 0.01f && Mathf.Abs(a0.z - b0.z) < 0.01f &&
                Mathf.Abs(a1.x - b1.x) < 0.01f && Mathf.Abs(a1.z - b1.z) < 0.01f;
        }
        return held.Stage == stage && SameXZ(held.Curve, curve) && SameXZ(held.Support, support) &&
            SameXZ(held.Redoubt, redoubt) && Len(held.Links) == Len(links) && Len(held.Spurs) == Len(spurs);
    }

    internal void ReceiveState(int id, TrenchStage stage, int defenders, bool suppressed, bool overrun)
    {
        if (GameAccess.IsServer()) return;
        if (!clientLines.TryGetValue(id, out TrenchLine line)) return;
        bool stageChanged = line.Stage != stage;
        bool overrunChanged = line.Overrun != overrun;
        line.Stage = stage;
        line.DefenderCount = defenders;
        line.Suppressed = suppressed;
        line.Overrun = overrun;
        if (visuals != null)
        {
            if (stageChanged) visuals.SetLine(line, EarthTintFor(line));
            else if (overrunChanged) visuals.SyncLineState(line);
        }
        OnLinesChanged?.Invoke();
    }

    internal void ReceiveRemoved(int lineId)
    {
        if (GameAccess.IsServer()) return;
        if (!clientLines.Remove(lineId)) return;
        for (int i = 0; i < clientLineList.Count; i++)
            if (clientLineList[i].Id == lineId) { clientLineList.RemoveAt(i); break; }
        if (visuals != null) visuals.RemoveLine(lineId);
        OnLinesChanged?.Invoke();
    }

    private static void SnapHeights(Vector3[] trace)
    {
        if (trace == null) return;
        int last = -1;
        for (int i = 0; i < trace.Length; i++)
        {
            if (!TrenchTerrain.TryTerrain(trace[i].x, trace[i].z, out Vector3 ground)) continue;
            trace[i].y = ground.y;
            for (int gap = last + 1; gap < i; gap++)
                trace[gap].y = last < 0 ? ground.y : Mathf.Lerp(trace[last].y, ground.y, (gap - last) / (float)(i - last));
            last = i;
        }
        if (last >= 0)
            for (int gap = last + 1; gap < trace.Length; gap++) trace[gap].y = trace[last].y;
    }

    private static void SnapHeights(Vector3[][] traces)
    {
        if (traces == null) return;
        for (int i = 0; i < traces.Length; i++) SnapHeights(traces[i]);
    }

    public void Configure(TrenchesSettings config, TrenchInstancedRenderer renderer = null)
    {
        settings = config;
        visuals = renderer;
        RefreshCachedConfig();
    }

    private void RefreshCachedConfig()
    {
        cachedEnabled = settings != null && settings.Enabled != null && settings.Enabled.Value;
        cachedMaxPositions = settings != null && settings.MaxTrenchPositions != null
            ? Math.Min(MaximumActiveLines, settings.MaxTrenchPositions.Value)
            : MaximumActiveLines;
        cachedModuleAllowed = MissionProfile.AllowsModule("trenches");
    }

    public void ResetForScene()
    {
        planJob = null;
        growJob = null;
        territory = null;
        reinforceLine = null;
        reinforceBegun = false;
        if (commitJob != null)
        {
            commitJob.Garrison?.Remove();
            commitJob = null;
        }
        foreach (var garrison in garrisons.Values) garrison.Remove();
        garrisons.Clear();
        if (visuals != null) visuals.ResetForScene();
        clientLines.Clear();
        clientLineList.Clear();
        lines.Clear();
        lineWarLinks.Clear();
        GroundControlBridge.TrenchDirectives.ClearLiveLines();

        TrenchRoadIndex.ResetForScene();
        airfieldCount = 0;

        nextLineId = 1;
        factionCount = 0;
        factionIndex = 0;
        traceCount = traceIndex = windowStart = 0;
        planFrontId = planLinkId = 0;
        planIsFallback = false;
        lastDirectiveRevision = -1;
        Array.Clear(traceFrontIds, 0, traceFrontIds.Length);
        Array.Clear(traceLinkIds, 0, traceLinkIds.Length);
        Array.Clear(traceIsFallback, 0, traceIsFallback.Length);
        Array.Clear(factionTrace, 0, factionTrace.Length);
        Array.Clear(factionWindow, 0, factionWindow.Length);
        Array.Clear(factionIds, 0, factionIds.Length);
        Array.Fill(factionLastOrdered, -1);
        Array.Fill(factionExhaustedAt, -1f);
        nextTraceRefresh = 0f;
        nextBuildAttempt = 0f;
        nextSimulationTick = 0f;
        nextConfigRefresh = 0f;
        nextGrowthWarning = 0f;
        nextGarrisonWarning = 0f;
        nextRefusalWarning = 0f;
        planRefusals = 0;
        Array.Clear(lastTraceReport, 0, lastTraceReport.Length);
        nextSeedDelay = Time.unscaledTime + 2.5f;
    }

    private void OnDestroy()
    {
        ResetForScene();
    }

    private void Update()
    {
        if (settings == null) return;
        bool isServer = UnitLobotomyRuntime.Active != null
            ? UnitLobotomyRuntime.IsServerCached
            : GameAccess.IsServer();
        if (!isServer) return;

        float now = Time.time, unscaledNow = Time.unscaledTime;
        if (unscaledNow >= nextConfigRefresh)
        {
            nextConfigRefresh = unscaledNow + ConfigRefreshSeconds;
            RefreshCachedConfig();
        }

        if (!cachedEnabled || !BoscaliMission.FortificationsAllowed || !cachedModuleAllowed)
        {
            if (lines.Count > 0 || commitJob != null || planJob != null || growJob != null)
            {
                for (int i = 0; i < lines.Count; i++) TrenchNet.BroadcastRemoved(lines[i].Id);
                ResetForScene();
            }
            return;
        }
        if (Datum.origin == null) return;
        if (unscaledNow < nextSeedDelay) return;
        territory = TerritoryControlView.Active;
        if (territory == null) return;

        if (reinforceLine != null) FinishReinforce();
        if (commitJob != null)
        {
            StepCommit();
        }
        else if (planJob != null)
        {
            if ((Time.frameCount % PlanFrameStride) == 0 && TrenchPlanner.StepPlan(planJob, PlanBudgetMs))
                FinishBuild();
        }
        else if (growJob != null)
        {
            if ((Time.frameCount % PlanFrameStride) == 0 && TrenchPlanner.StepPlan(growJob, PlanBudgetMs))
                FinishGrowth();
        }
        else
        {
            int dirRev = GroundControlBridge.TrenchDirectives.DirectiveRevision;
            if (dirRev != lastDirectiveRevision)
            {
                lastDirectiveRevision = dirRev;
                nextTraceRefresh = 0f;
                Array.Fill(factionExhaustedAt, -1f);
                Array.Clear(factionTrace, 0, factionTrace.Length);
                Array.Clear(factionWindow, 0, factionWindow.Length);
                Array.Fill(factionLastOrdered, -1);
            }
            if (unscaledNow >= nextTraceRefresh)
            {
                nextTraceRefresh = unscaledNow + TraceRefreshSeconds;
                RebuildFactionList();
                RefreshTraces();
                RefreshAirfields();
            }
            int maximum = cachedMaxPositions;
            if (HasFreeSlot(maximum) && now >= nextBuildAttempt)
            {
                nextBuildAttempt = now + BuildAttemptSeconds;
                TryBuildOne(maximum);
            }
        }

        if (now >= nextSimulationTick)
        {
            nextSimulationTick = now + SimulationSeconds;
            TickSimulation(now);
        }
    }

    private void RebuildFactionList()
    {
        int previousIndex = factionIndex;
        factionCount = 0;
        foreach (FactionHQ owner in FactionRegistry.GetAllHQs())
        {
            if (owner == null) continue;
            if (factionCount >= MaximumFactions) break;
            int slot = factionCount;
            factions[slot] = owner;
            int id = owner.GetInstanceID();
            if (factionIds[slot] != id)
            {
                factionIds[slot] = id;
                factionTrace[slot] = 0;
                factionWindow[slot] = 0;
                factionLastOrdered[slot] = -1;
                factionExhaustedAt[slot] = -1f;
            }
            factionCount++;
        }
        factionIndex = factionCount > 0 ? previousIndex % factionCount : 0;
    }

    private void RotateFaction()
    {
        if (factionCount <= 0)
        {
            traceCount = traceIndex = windowStart = 0;
            return;
        }
        SaveCursor();
        for (int step = 0; step < factionCount; step++)
        {
            factionIndex = TrenchTraceMath.RotateFaction(factionIndex, factionCount);
            CopyTraces();
            if (traceCount > 0)
            {
                RestoreCursor();
                return;
            }
        }
        traceIndex = windowStart = 0;
    }

    private void SaveCursor()
    {
        if (factionIndex < 0 || factionIndex >= factionCount) return;
        factionTrace[factionIndex] = traceIndex;
        factionWindow[factionIndex] = windowStart;
    }

    private void RestoreCursor()
    {
        if (factionIndex < 0 || factionIndex >= factionCount || traceCount <= 0)
        {
            traceIndex = windowStart = 0;
            return;
        }
        int savedTrace = factionTrace[factionIndex];
        if (savedTrace >= traceCount)
        {
            float since = factionExhaustedAt[factionIndex];
            if (since < 0f) factionExhaustedAt[factionIndex] = since = Time.unscaledTime;
            if (Time.unscaledTime - since < RescanSeconds)
            {
                traceIndex = traceCount;
                windowStart = 0;
                return;
            }

            Plugin.Logger?.LogInfo($"[TRENCHES] Front for {(factions[factionIndex] != null ? factions[factionIndex].name : null)} walked to its end " +
                $"{RescanSeconds:0}s ago: rescanning from its hottest trace ({lines.Count} positions standing).");
            savedTrace = 0;
            factionWindow[factionIndex] = 0;
            factionLastOrdered[factionIndex] = -1;
        }
        factionExhaustedAt[factionIndex] = -1f;
        traceIndex = Math.Max(0, savedTrace);

        int ordered = traceOrder[traceIndex];
        windowStart = ordered == factionLastOrdered[factionIndex] ? Math.Max(0, factionWindow[factionIndex]) : 0;
        factionLastOrdered[factionIndex] = ordered;
    }

    private void RefreshTraces()
    {
        if (factionCount <= 0)
        {
            traceCount = traceIndex = windowStart = 0;
            return;
        }
        SaveCursor();
        CopyTraces();
        if (traceCount <= 0)
        {
            RotateFaction();
            return;
        }
        RestoreCursor();
    }

    private void CopyTraces()
    {
        traceCount = 0;
        if (factionIndex < 0 || factionIndex >= factionCount) return;
        FactionHQ faction = factions[factionIndex];
        if (faction == null) return;

        int factionId = faction.GetInstanceID();
        int pointCursor = 0;
        int directiveCount = 0;

        // Prioritize active STR Hold/Fallback/Player-Drawn front directives before arbitrary territory traces.
        IReadOnlyList<TrenchFrontDirective> directives = GroundControlBridge.TrenchDirectives.Fronts;
        for (int i = 0; i < directives.Count && traceCount < FrontlineTraceLimits.MaximumTraces; i++)
        {
            TrenchFrontDirective d = directives[i];
            if (d == null || d.Points == null || d.Points.Length < 2) continue;
            if (d.FactionHqId != factionId && d.OwnerHq != faction) continue;

            int remainingPoints = tracePoints.Length - pointCursor;
            if (remainingPoints < 2) break;
            int copyLen = Math.Min(d.Points.Length, remainingPoints);
            for (int p = 0; p < copyLen; p++)
                tracePoints[pointCursor + p] = new FrontlineTracePoint(d.Points[p].X, d.Points[p].Z);

            float prio = Mathf.Clamp(d.Priority, 0.25f, 0.90f);
            if (d.IsFallbackLine || d.IsPlayerDrawn) prio = Mathf.Max(prio, 0.85f);
            if (d.HasEngineerSupport) prio = Mathf.Min(1f, prio + 0.12f);

            traceOffset[traceCount] = pointCursor;
            traceLengths[traceCount] = copyLen;
            tracePressure[traceCount] = Mathf.Clamp(prio, 0.55f, 1.0f);
            traceFrontIds[traceCount] = d.FrontId;
            traceLinkIds[traceCount] = d.LinkId;
            traceIsFallback[traceCount] = d.IsFallbackLine;
            pointCursor += copyLen;
            traceCount++;
            directiveCount++;
        }

        // Append TerritoryControlView traces: full priority when directives are empty, fallback otherwise.
        if (traceCount < FrontlineTraceLimits.MaximumTraces && pointCursor + 2 <= tracePoints.Length)
        {
            int rawCount = territory.CopyFrontlineTraces(factionId,
                territoryPointsScratch, territoryLengthsScratch, territoryPressureScratch);
            int rawOffset = 0;
            for (int t = 0; t < rawCount; t++)
            {
                int len = territoryLengthsScratch[t];
                if (len >= 2 && traceCount < FrontlineTraceLimits.MaximumTraces &&
                    pointCursor + len <= tracePoints.Length)
                {
                    Array.Copy(territoryPointsScratch, rawOffset, tracePoints, pointCursor, len);
                    traceOffset[traceCount] = pointCursor;
                    traceLengths[traceCount] = len;
                    float rawP = territoryPressureScratch[t];
                    tracePressure[traceCount] = directiveCount > 0 ? Mathf.Min(rawP * 0.45f, 0.45f) : rawP;
                    traceFrontIds[traceCount] = 0;
                    traceLinkIds[traceCount] = 0;
                    traceIsFallback[traceCount] = false;
                    pointCursor += len;
                    traceCount++;
                }
                rawOffset += len;
            }
        }

        TrenchTraceMath.OrderByPressure(tracePressure, traceCount, traceOrder);

        int slot = factionIndex;
        if (slot < 0 || slot >= lastTraceReport.Length || lastTraceReport[slot] == traceCount) return;
        lastTraceReport[slot] = traceCount;
        int stations = 0;
        for (int t = 0; t < traceCount; t++) stations += traceLengths[t];
        Plugin.Logger?.LogInfo($"[TRENCHES] Front traces for {factions[factionIndex].name}: " +
            $"{traceCount} trace(s) ({directiveCount} STR directive), {stations} stations.");
    }

    private void TryBuildOne(int maximum)
    {
        if (traceCount <= 0 || traceIndex >= traceCount)
        {
            RotateFaction();
            if (traceCount <= 0 || traceIndex >= traceCount) return;
        }
        FactionHQ owner = factions[factionIndex];
        int trace = traceOrder[traceIndex];
        int offset = traceOffset[trace];
        int length = traceLengths[trace];
        if (length < 2 || owner == null || !HasFreeSlot(maximum))
        {
            NextTrace();
            RotateFaction();
            return;
        }

        Func<float, float, bool> foliageAt = null;
        if (WorldFireService.ForestReady)
            foliageAt = WorldFireService.IsForestAt;
        Func<float, float, float> roadAt = null;
        if (TrenchRoadIndex.EnsureBuilt())
            roadAt = (x, z) => TrenchRoadIndex.TryDistance(x, z, TrenchTraceMath.RoadClearDistance,
                out float ditch) ? ditch : float.NaN;
        planFrontId = traceFrontIds[trace];
        planLinkId = traceLinkIds[trace];
        planIsFallback = traceIsFallback[trace];
        string label = owner.name + (planIsFallback ? "_Fallback_" : "_Front_") + nextLineId;
        planJob = TrenchPlanner.BeginPlanWindow(nextLineId, label, owner,
            tracePressure[trace], tracePoints, offset, length, windowStart, territory,
            foliageAt, roadAt, airfieldX, airfieldZ, airfieldCount);
        planMaximum = maximum;
    }

    private void FinishBuild()
    {
        TrenchPlanner.PlanJob job = planJob;
        planJob = null;
        int maximum = planMaximum;
        int frontId = planFrontId;
        int linkId = planLinkId;
        bool isFallback = planIsFallback;
        bool planned = job.Planned;
        TrenchLine line = job.Line;
        int next = job.NextStation;
        TrenchRefusal refusal = job.Refusal;
        if (!planned)
        {
            NotePlanRefusal(refusal);
            AdvanceWindow(next);
            RotateFaction();
            return;
        }
        nextLineId++;
        if (!SpacingOk(line))
        {
            NotePlanRefusal(TrenchRefusal.TooClose);
            AdvanceWindow(next);
            RotateFaction();
            return;
        }
        planRefusals = 0;
        commitJob = new CommitJob
        {
            Line = line,
            Maximum = maximum,
            FrontId = frontId,
            LinkId = linkId,
            IsFallbackLine = isFallback,
        };
        AdvanceWindow(next);
        RotateFaction();
    }

    /// <summary>A cut-off or silenced line no longer counts against the setting, but still against the wire limit.</summary>
    private bool HasFreeSlot(int maximum)
    {
        int held = 0;
        for (int i = 0; i < lines.Count; i++)
            if (!lines[i].Overrun) held++;
        return held < maximum && lines.Count < MaximumActiveLines;
    }

    private void NotePlanRefusal(TrenchRefusal refusal)
    {
        planRefusals++;
        if (lines.Count > 0 || planRefusals < RefusalReportAttempts ||
            Time.unscaledTime < nextRefusalWarning) return;
        nextRefusalWarning = Time.unscaledTime + RefusalReportSeconds;
        planRefusals = 0;
        Plugin.Logger?.LogWarning($"[TRENCHES] No position accepted yet: the front was refused ({refusal}) " +
            "on every attempt. Check the control field and terrain probe.");
    }

    private void AdvanceWindow(int next)
    {
        if (next <= 0 || next <= windowStart) NextTrace();
        else windowStart = next;
        SaveCursor();
    }

    private void NextTrace()
    {
        traceIndex++;
        windowStart = 0;
        SaveCursor();
    }

    private bool SpacingOk(TrenchLine candidate)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            TrenchLine existing = lines[i];
            float spacing = TrenchTraceMath.SpacingFor(existing.OwnerHq == candidate.OwnerHq);
            float dx = existing.Center.x - candidate.Center.x;
            float dz = existing.Center.z - candidate.Center.z;
            if (dx * dx + dz * dz < spacing * spacing) return false;
            if (existing.OwnerHq == candidate.OwnerHq && OverlapsAlong(candidate, existing))
            {
                if (Time.unscaledTime >= nextOverlapLog)
                {
                    nextOverlapLog = Time.unscaledTime + 30f;
                    Plugin.Logger?.LogInfo($"[TRENCHES] '{candidate.Name}' refused: it lies along '{existing.Name}'.");
                }
                return false;
            }
        }
        return true;
    }

    private static bool OverlapsAlong(TrenchLine candidate, TrenchLine existing)
    {
        Vector3[] anchors = candidate.Anchors;
        Vector3[] curve = existing.Curve;
        if (anchors == null || curve == null || anchors.Length == 0) return false;
        float radiusSq = TrenchTraceMath.OverlapRadius * TrenchTraceMath.OverlapRadius;
        float reach = existing.Radius + TrenchTraceMath.OverlapRadius;
        int near = 0;
        for (int a = 0; a < anchors.Length; a++)
        {
            Vector3 p = anchors[a];
            float cx = p.x - existing.Center.x, cz = p.z - existing.Center.z;
            if (cx * cx + cz * cz > reach * reach) continue;
            for (int s = 0; s < curve.Length; s++)
            {
                float dx = curve[s].x - p.x, dz = curve[s].z - p.z;
                if (dx * dx + dz * dz <= radiusSq) { near++; break; }
            }
        }
        return TrenchTraceMath.OverlapsExisting(near, anchors.Length);
    }

    private void StepCommit()
    {
        CommitJob job = commitJob;
        try
        {
            if (!BuildStage(job)) { commitJob = null; return; }
        }
        catch (Exception ex)
        {
            if (visuals != null && job.Line != null) visuals.RemoveLine(job.Line.Id);
            job.Garrison?.Remove();
            commitJob = null;
            Plugin.Logger?.LogWarning("[TRENCHES] Position creation rolled back: " + ex.Message);
            return;
        }
        if (++job.Stage < CommitStages) return;
        commitJob = null;
        Commit(job);
    }

    private bool BuildStage(CommitJob job)
    {
        TrenchLine line = job.Line;
        if (job.Stage == 0)
        {
            if (!HasFreeSlot(job.Maximum)) return false;
            TrenchGarrison garrison = job.Garrison = new TrenchGarrison(line);
            if (TrenchRoadIndex.EnsureBuilt())
                garrison.RoadDistanceAt = (x, z) => TrenchRoadIndex.TryDistance(x, z,
                    TrenchTraceMath.RoadWatchDistance, out float watch) ? watch : float.NaN;
            if (garrison.Establish()) return true;
            if (Time.unscaledTime >= nextGarrisonWarning)
            {
                nextGarrisonWarning = Time.unscaledTime + 30f;
                Plugin.Logger?.LogWarning("[TRENCHES] Position rejected: " + garrison.LastFailure +
                    ". No empty cosmetic position was created.");
            }
            return false;
        }
        if (visuals != null) visuals.SetLine(line, EarthTintFor(line));
        return true;
    }

    private void Commit(CommitJob job)
    {
        TrenchLine line = job.Line;
        TrenchGarrison garrison = job.Garrison;
        lines.Add(line);
        garrisons.Add(line.Id, garrison);
        if (job.FrontId > 0 || job.LinkId > 0 || job.IsFallbackLine)
        {
            lineWarLinks[line.Id] = new LineWarLink
            {
                FrontId = job.FrontId,
                LinkId = job.LinkId,
                IsFallbackLine = job.IsFallbackLine,
            };
        }
        line.OwnerHash = TrenchWire.OwnerHashFor(line.OwnerHq != null ? line.OwnerHq.name : null);
        line.DefenderCount = garrison.Alive;
        line.DugAt = Time.time;
        line.HostileSince = -1f;
        line.NextGrowthAt = Time.time + ComputeGrowthInterval(line);
        Plugin.Logger?.LogInfo($"[TRENCHES] '{line.Name}' dug at global {line.Center}: {line.Curve.Length} curve stations, {line.Anchors.Length} anchors, pressure {line.Pressure:0.00}.");
        TrenchNet.BroadcastGeometry(line);
        TrenchNet.BroadcastState(line);
        PublishLiveTrenchStatus();
        OnLinesChanged?.Invoke();
    }

    private static Color EarthTintFor(TrenchLine line)
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null || line?.Curve == null || line.Curve.Length == 0) return Color.white;
        Vector3[] curve = line.Curve;
        Color sum = Color.clear;
        int count = 0;
        for (int i = 0; i < 5; i++)
        {
            Vector3 p = curve[i * (curve.Length - 1) / 4];
            if (!level.TryGetTerrainColorAtCoordinate(new GlobalPosition(p.x, p.y, p.z), out Color c)) continue;
            sum += c;
            count++;
        }
        if (count == 0) return Color.white;
        Color ground = sum / count;
        var paletteMean = new Color(0.50f, 0.40f, 0.26f);
        Color tint = new Color(
            Mathf.Clamp(ground.r / paletteMean.r, 0.65f, 1.35f),
            Mathf.Clamp(ground.g / paletteMean.g, 0.65f, 1.35f),
            Mathf.Clamp(ground.b / paletteMean.b, 0.65f, 1.35f), 1f);
        return Color.Lerp(Color.white, tint, 0.5f);
    }

    private void TickSimulation(float now)
    {
        bool anyChanged = false;
        bool advancedOne = false;
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            TrenchLine line = lines[i];
            TrenchGarrison garrison = garrisons[line.Id];
            bool changed = garrison.Poll(now);

            int previousDefenders = line.DefenderCount;
            line.DefenderCount = garrison.Alive;

            bool suppressed = now < garrison.SuppressedUntil;
            changed |= line.Suppressed != suppressed;
            line.Suppressed = suppressed;

            if (StillOwned(line))
            {
                line.HostileSince = -1f;
                if (line.OwnedSince < 0f) line.OwnedSince = now;
            }
            else
            {
                line.OwnedSince = -1f;
                if (line.HostileSince < 0f) line.HostileSince = now;
            }

            if (!line.Overrun && garrison.Overrun)
            {
                line.Overrun = true;
                line.RetireAt = now + RetireSeconds;
                line.DefenderCount = 0;
                changed = true;
                Plugin.Logger?.LogInfo($"[TRENCHES] '{line.Name}' neutralized: no defenders remain; growth stopped, no respawns.");
            }
            else if (!line.Overrun && TrenchTraceMath.FieldAbandons(now, line.DugAt, line.HostileSince))
            {
                line.Overrun = true;
                line.RetireAt = now + RetireSeconds;
                changed = true;
                Plugin.Logger?.LogInfo($"[TRENCHES] '{line.Name}' cut off: the front moved past it; growth stopped, {line.DefenderCount} defenders fight on without relief.");
            }
            else if (line.Overrun && !garrison.Overrun && garrison.Alive > 0 && line.OwnedSince >= 0f &&
                now - line.OwnedSince >= TrenchTraceMath.AbandonSeconds)
            {
                line.Overrun = false;
                changed = true;
                Plugin.Logger?.LogInfo($"[TRENCHES] '{line.Name}' relieved: the front is back over it; {line.DefenderCount} defenders resume.");
            }
            if (line.Overrun && previousDefenders > 0 && line.DefenderCount == 0)
                line.RetireAt = now + RetireSeconds;
            if (line.Overrun || suppressed || !LeftBehind(line)) line.RearSince = -1f;
            else if (line.RearSince < 0f) line.RearSince = now;
            bool rear = line.RearSince >= 0f && now - line.RearSince >= RetireSeconds;
            if (rear)
                Plugin.Logger?.LogInfo($"[TRENCHES] '{line.Name}' stood down: the front has moved on.");
            if (rear || (line.Overrun && now >= line.RetireAt && garrison.Alive == 0))
            {
                if (visuals != null) visuals.RemoveLine(line.Id);
                garrison.Remove();
                garrisons.Remove(line.Id);
                lineWarLinks.Remove(line.Id);
                TrenchNet.BroadcastRemoved(line.Id);
                lines.RemoveAt(i);
                anyChanged = true;
                continue;
            }

            if (changed && visuals != null) visuals.SyncLineState(line);

            if (suppressed) line.NextGrowthAt = Math.Max(line.NextGrowthAt, garrison.SuppressedUntil);
            if (!advancedOne && planJob == null && growJob == null && reinforceLine == null && commitJob == null &&
                TrenchTraceMath.CanAdvance(line.Overrun, now, garrison.SuppressedUntil, line.NextGrowthAt))
            {
                advancedOne = true;
                line.NextGrowthAt = now + ComputeGrowthInterval(line);
                growBefore = line.Stage;
                growJob = TrenchPlanner.BeginGrowBelt(line, territory, airfieldX, airfieldZ, airfieldCount);
            }

            if (changed)
            {
                anyChanged = true;
                Plugin.Logger?.LogInfo($"[TRENCHES] '{line.Name}': {line.Stage}, {line.DefenderCount} defenders, {line.Curve.Length} curve stations/{line.Anchors.Length} anchors, suppressed={line.Suppressed}, overrun={line.Overrun}.");
                TrenchNet.BroadcastState(line);
            }
        }

        PublishLiveTrenchStatus();
        if (anyChanged) OnLinesChanged?.Invoke();
    }

    private void FinishGrowth()
    {
        TrenchLine line = growJob.Line;
        bool grown = growJob.Planned;
        growJob = null;
        if (!lines.Contains(line)) return;
        if (!grown)
        {
            if (line.Stage != TrenchStage.Saps && Time.unscaledTime >= nextGrowthWarning)
            {
                nextGrowthWarning = Time.unscaledTime + 60f;
                Plugin.Logger?.LogWarning($"[TRENCHES] '{line.Name}' growth held at {line.Stage}: the ground refused the next belt trace.");
            }
            return;
        }
        string missing = MissingBeltTrace(line, growBefore);
        if (missing != null)
            Plugin.Logger?.LogInfo($"[TRENCHES] '{line.Name}' advanced to {line.Stage} without its {missing}: the ground refused it {TrenchTraceMath.BeltRefusalLimit} times.");
        if (visuals != null) visuals.SetLine(line, EarthTintFor(line));
        TrenchNet.BroadcastGeometry(line);
        PublishLiveTrenchStatus();
        reinforceLine = line;
    }

    private void FinishReinforce()
    {
        TrenchLine line = reinforceLine;
        if (!lines.Contains(line) || !garrisons.TryGetValue(line.Id, out TrenchGarrison garrison))
        {
            reinforceLine = null;
            reinforceBegun = false;
            return;
        }
        if (!reinforceBegun)
        {
            reinforceBegun = true;
            garrison.ResetAttempts();
        }
        if (!garrison.Reinforce(ReinforceSpawnsPerFrame)) return;
        reinforceLine = null;
        reinforceBegun = false;
        garrison.Poll(Time.time);
        line.DefenderCount = garrison.Alive;
        int desired = Math.Min(TrenchTraceMath.DefenderBudget(line.Stage), TrenchTraceMath.MaxDefendersForPressure(line.Pressure));
        string shortfall = line.DefenderCount < desired ? $" (of {desired}; last refusal: {garrison.LastFailure})" : "";
        Plugin.Logger?.LogInfo($"[TRENCHES] '{line.Name}': {line.Stage}, {line.DefenderCount} defenders{shortfall}, {line.Curve.Length} curve stations/{line.Anchors.Length} anchors, suppressed={line.Suppressed}, overrun={line.Overrun}.");
        TrenchNet.BroadcastState(line);
        PublishLiveTrenchStatus();
        OnLinesChanged?.Invoke();
    }

    private float ComputeGrowthInterval(TrenchLine line)
    {
        float baseInterval = TrenchTraceMath.GrowthInterval(settings.GrowthIntervalSeconds.Value, line.Pressure);
        int hqId = line.OwnerHq != null ? line.OwnerHq.GetInstanceID() : 0;
        int frontId = lineWarLinks.TryGetValue(line.Id, out LineWarLink wl) ? wl.FrontId : 0;
        float speedMult = GroundControlBridge.TrenchDirectives.GetTrenchSpeedMult(hqId, frontId, line.Center.x, line.Center.z);
        if (speedMult <= 0.01f) speedMult = 1f;
        return Mathf.Max(10f, baseInterval / speedMult);
    }

    private void PublishLiveTrenchStatus()
    {
        TrenchWarDirectiveFeed feed = GroundControlBridge.TrenchDirectives;
        feed.BeginLivePublish();
        for (int i = 0; i < lines.Count; i++)
        {
            TrenchLine line = lines[i];
            int ownerHqId = line.OwnerHq != null ? line.OwnerHq.GetInstanceID() : 0;
            int frontId = 0;
            int linkId = 0;
            if (lineWarLinks.TryGetValue(line.Id, out LineWarLink wl))
            {
                frontId = wl.FrontId;
                linkId = wl.LinkId;
            }
            if (frontId == 0 && ownerHqId != 0)
                feed.TryMatchNearestDirective(ownerHqId, line.Center.x, line.Center.z, 1800f, out frontId, out linkId);

            feed.PublishLiveLine(new TrenchLiveStatus(
                line.Id,
                frontId,
                linkId,
                ownerHqId,
                (byte)line.Stage,
                StageProgress01(line.Stage, line.Overrun),
                line.DefenderCount,
                line.Suppressed,
                line.Overrun,
                line.Center.x,
                line.Center.z));
        }
        feed.EndLivePublish();
    }

    private static float StageProgress01(TrenchStage stage, bool overrun)
    {
        if (overrun) return 0f;
        return stage switch
        {
            TrenchStage.Scrape => 0.20f,
            TrenchStage.FireTrench => 0.40f,
            TrenchStage.Support => 0.65f,
            TrenchStage.Redoubt => 0.85f,
            TrenchStage.Saps => 1.00f,
            _ => 0f,
        };
    }

    private static string MissingBeltTrace(TrenchLine line, TrenchStage before)
    {
        if (line.Stage == before) return null;
        if (line.Stage == TrenchStage.Support && line.Support == null) return "support trace";
        if (line.Stage == TrenchStage.Redoubt && line.Redoubt == null) return "redoubt trace";
        if (line.Stage == TrenchStage.Saps && line.Spurs == null) return "saps";
        return null;
    }

    private void RefreshAirfields()
    {
        airfieldCount = 0;
        if (FactionRegistry.airbaseLookup == null) return;
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airfieldCount >= airfieldX.Length) break;
            if (airbase == null || airbase.AttachedAirbase) continue;
            Vector3 centre = airbase.center != null ? airbase.center.position : airbase.transform.position;
            GlobalPosition at = centre.ToGlobalPosition();
            airfieldX[airfieldCount] = at.x;
            airfieldZ[airfieldCount] = at.z;
            airfieldCount++;
        }
    }

    /// <summary>Its owner holds the ground well ahead of it, and no standing order runs along it.</summary>
    private bool LeftBehind(TrenchLine line)
    {
        if (line.OwnerHq == null) return false;
        int id = line.OwnerHq.GetInstanceID();
        Vector3 threat = line.ThreatAt(line.Center);
        threat.y = 0f;
        Vector3 ahead = line.Center + threat.normalized * TrenchTraceMath.RearProbeDistance;
        return territory.TryGetHoldStrength(id, ahead.x, ahead.z, out float hold) &&
            hold >= TrenchTraceMath.RearHoldFloor &&
            !GroundControlBridge.TrenchDirectives.TryMatchNearestDirective(
                id, line.Center.x, line.Center.z, TrenchTraceMath.RearDirectiveReach, out _, out _);
    }

    private bool StillOwned(TrenchLine line)
    {
        if (line.OwnerHq == null) return false;
        Vector3[] curve = line.Curve;
        if (curve == null || curve.Length == 0)
            return territory.TryGetHoldStrength(line.OwnerHq.GetInstanceID(), line.Center.x, line.Center.z,
                out float centre) && TrenchTraceMath.HoldsOwnSide(centre);
        int id = line.OwnerHq.GetInstanceID();
        int own = 0;
        for (int i = 0; i < 5; i++)
        {
            Vector3 p = curve[i * (curve.Length - 1) / 4];
            if (territory.TryGetHoldStrength(id, p.x, p.z, out float hold) && TrenchTraceMath.HoldsOwnSide(hold)) own++;
        }
        return own >= 3;
    }
}
