using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using RoadPathfinding;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;

namespace BoscaliSummer.Features.Theater.Patches.TheaterOps;

/// <summary>
/// Replaces vanilla RoadPathfinder.TryPathfind's O(V^2 log V) sort-inside-while Dijkstra loop
/// with a zero-alloc indexed binary-heap A* search backed by a cached flat CSR graph per RoadNetwork.
/// Preserves exact vanilla PathfindResult semantics and falls back safely if IL fingerprint or graph is invalid.
/// </summary>
[HarmonyPatch]
internal static class RoadPathfinderAStarPatch
{
    private const float SpatialGridCellSizeM = 2000f;
    private const float SpatialGridInvCell = 1f / SpatialGridCellSizeM;

    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    private static RoadNetwork cachedNetwork;
    private static int cachedNodeCount;
    private static int cachedRoadCount;
    private static RoadGraphCsr cachedGraph;
    private static Node[] cachedNodes = Array.Empty<Node>();
    private static readonly Dictionary<Node, int> nodeToIndex = new Dictionary<Node, int>(512);
    private static readonly Dictionary<long, List<int>> spatialGrid = new Dictionary<long, List<int>>(256);
    private static readonly RoadPathfinderAStar solver = new RoadPathfinderAStar();
    private static readonly List<int> pathIndices = new List<int>(128);
    private static bool ilSupported;

    [ThreadStatic]
    private static bool inSearch;

    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.RoadPathfinderTryPathfind;

    private static bool Prepare()
    {
        MethodBase target = TargetMethod();
        if (target == null) return false;
        ilSupported = VerifyVanillaBody(target);
        return ilSupported;
    }

    internal static void Reset()
    {
        cachedNetwork = null;
        cachedNodeCount = 0;
        cachedRoadCount = 0;
        cachedGraph = null;
        cachedNodes = Array.Empty<Node>();
        nodeToIndex.Clear();
        spatialGrid.Clear();
        pathIndices.Clear();
    }

    [HarmonyPrefix]
    private static bool Prefix(
        RoadNetwork network,
        GlobalPosition startPos,
        GlobalPosition targetPos,
        List<Node> results,
        ref RoadPathfinder.PathfindResult result)
    {
        if (!ilSupported || !UnitLobotomyRuntime.AStarEnabled || inSearch)
            return true;

        try
        {
            result = RoadPathfinder.PathfindResult.NoNetwork;
            if (network == null || network.roads == null || network.roads.Count == 0 ||
                network.nodes == null || network.nodes.Count == 0 || results == null)
            {
                return false;
            }

            inSearch = true;
            long startTicks = Stopwatch.GetTimestamp();
            try
            {
                if (!EnsureGraph(network))
                    return true;

                Node startNode = null;
                if (network.TryGetRoadOn(startPos, out Road startRoad) && startRoad != null &&
                    startRoad.startNode != null && startRoad.endNode != null)
                {
                    float dStart = FastMath.SquareDistance(startPos, startRoad.startNode.position);
                    float dEnd = FastMath.SquareDistance(startPos, startRoad.endNode.position);
                    startNode = dStart < dEnd ? startRoad.startNode : startRoad.endNode;
                }
                else if (!TryFindNearestNodeFast(startPos, out startNode))
                {
                    return true;
                }

                Node goalNode = null;
                float range = float.MaxValue;
                if (network.TryGetRoadOn(targetPos, out Road goalRoad) && goalRoad != null &&
                    goalRoad.startNode != null && goalRoad.endNode != null)
                {
                    float dStart = FastMath.SquareDistance(targetPos, goalRoad.startNode.position);
                    float dEnd = FastMath.SquareDistance(targetPos, goalRoad.endNode.position);
                    goalNode = dStart < dEnd ? goalRoad.startNode : goalRoad.endNode;
                    List<GlobalPosition> pts = goalRoad.points;
                    if (pts != null)
                    {
                        for (int i = 0; i < pts.Count; i++)
                        {
                            GlobalPosition pt = pts[i];
                            if (FastMath.InRange(pt, targetPos, range))
                                range = FastMath.Distance(pt, targetPos);
                        }
                    }
                }
                else if (TryFindNearestNodeFast(targetPos, out goalNode) && goalNode != null)
                {
                    range = FastMath.Distance(goalNode.position, targetPos);
                }

                if (FastMath.InRange(startPos, targetPos, range))
                {
                    result = RoadPathfinder.PathfindResult.NoRoadNearTarget;
                    return false;
                }

                if (startNode == null || goalNode == null ||
                    !nodeToIndex.TryGetValue(startNode, out int startIdx) ||
                    !nodeToIndex.TryGetValue(goalNode, out int goalIdx))
                {
                    return true;
                }

                if (!solver.FindPath(cachedGraph, startIdx, goalIdx, pathIndices))
                {
                    results.Clear();
                    result = RoadPathfinder.PathfindResult.NoConnection;
                    return false;
                }

                results.Clear();
                for (int i = 0; i < pathIndices.Count; i++)
                    results.Add(cachedNodes[pathIndices[i]]);
                result = RoadPathfinder.PathfindResult.Success;
                return false;
            }
            finally
            {
                inSearch = false;
                float elapsedMs = (float)((Stopwatch.GetTimestamp() - startTicks) * TicksToMs);
                UnitLobotomyRuntime.RecordAStarCall(elapsedMs);
            }
        }
        catch (Exception ex)
        {
            inSearch = false;
            PatchGuard.Report("TheaterOps.RoadPathfinderAStar", ex);
            return true;
        }
    }

    private static bool EnsureGraph(RoadNetwork network)
    {
        int nodeCount = network.nodes.Count;
        int roadCount = network.roads.Count;
        if (ReferenceEquals(cachedNetwork, network) &&
            cachedGraph != null &&
            cachedNodeCount == nodeCount &&
            cachedRoadCount == roadCount &&
            (nodeCount == 0 || (cachedNodes.Length > 0 && ReferenceEquals(cachedNodes[0], network.nodes[0]))))
        {
            return true;
        }

        nodeToIndex.Clear();
        spatialGrid.Clear();
        cachedNodes = new Node[nodeCount];
        float[] xs = new float[nodeCount];
        float[] ys = new float[nodeCount];
        float[] zs = new float[nodeCount];

        for (int i = 0; i < nodeCount; i++)
        {
            Node n = network.nodes[i];
            if (n == null) return false;
            cachedNodes[i] = n;
            nodeToIndex[n] = i;
            GlobalPosition p = n.position;
            xs[i] = p.x;
            ys[i] = p.y;
            zs[i] = p.z;

            long cellKey = PackCell(CellCoord(p.x), CellCoord(p.z));
            if (!spatialGrid.TryGetValue(cellKey, out List<int> bucket))
            {
                bucket = new List<int>(8);
                spatialGrid[cellKey] = bucket;
            }
            bucket.Add(i);
        }

        int[] offsets = new int[nodeCount + 1];
        int totalEdges = 0;
        for (int i = 0; i < nodeCount; i++)
        {
            offsets[i] = totalEdges;
            Dictionary<Road, Node> conn = cachedNodes[i].connectionsLookup;
            if (conn != null) totalEdges += conn.Count;
        }
        offsets[nodeCount] = totalEdges;

        int[] edgeTo = new int[totalEdges];
        float[] edgeLen = new float[totalEdges];
        int cursor = 0;
        for (int i = 0; i < nodeCount; i++)
        {
            offsets[i] = cursor;
            Dictionary<Road, Node> conn = cachedNodes[i].connectionsLookup;
            if (conn != null)
            {
                foreach (KeyValuePair<Road, Node> kv in conn)
                {
                    if (kv.Key == null || kv.Value == null) continue;
                    if (!nodeToIndex.TryGetValue(kv.Value, out int targetIdx)) continue;
                    edgeTo[cursor] = targetIdx;
                    edgeLen[cursor] = kv.Key.length;
                    cursor++;
                }
            }
        }
        offsets[nodeCount] = cursor;

        if (cursor < totalEdges)
        {
            Array.Resize(ref edgeTo, cursor);
            Array.Resize(ref edgeLen, cursor);
        }

        bool admissible = RoadGraphCsr.ComputeAdmissible(nodeCount, xs, ys, zs, offsets, edgeTo, edgeLen);
        cachedGraph = new RoadGraphCsr(nodeCount, xs, ys, zs, offsets, edgeTo, edgeLen, admissible);
        cachedNetwork = network;
        cachedNodeCount = nodeCount;
        cachedRoadCount = roadCount;
        solver.EnsureCapacity(nodeCount);
        return true;
    }

    private static int CellCoord(float v) => (int)MathF.Floor(v * SpatialGridInvCell);

    private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;

    private static bool TryFindNearestNodeFast(GlobalPosition pos, out Node closest)
    {
        closest = null;
        float bestSq = float.MaxValue;
        float px = pos.x;
        float py = pos.y;
        float pz = pos.z;
        float[] xs = cachedGraph.X;
        float[] ys = cachedGraph.Y;
        float[] zs = cachedGraph.Z;
        int bestIdx = -1;

        // Probe the 3x3 coarse spatial grid neighborhood (~5-20 nodes) before falling back to full scan.
        if (spatialGrid.Count > 0)
        {
            int cx0 = CellCoord(px);
            int cz0 = CellCoord(pz);
            for (int dzCell = -1; dzCell <= 1; dzCell++)
            {
                for (int dxCell = -1; dxCell <= 1; dxCell++)
                {
                    if (!spatialGrid.TryGetValue(PackCell(cx0 + dxCell, cz0 + dzCell), out List<int> bucket))
                        continue;
                    int bCount = bucket.Count;
                    for (int b = 0; b < bCount; b++)
                    {
                        int idx = bucket[b];
                        float dx = xs[idx] - px;
                        float dy = ys[idx] - py;
                        float dz = zs[idx] - pz;
                        float sq = dx * dx + dy * dy + dz * dz;
                        if (sq < bestSq)
                        {
                            bestSq = sq;
                            bestIdx = idx;
                        }
                    }
                }
            }

            // Guarantee exactness: if best node is closer than 1 cell width, no node outside the 3x3 ring can beat it.
            if (bestIdx >= 0 && bestSq <= SpatialGridCellSizeM * SpatialGridCellSizeM)
            {
                closest = cachedNodes[bestIdx];
                return true;
            }
        }

        int n = cachedGraph.NodeCount;
        for (int i = 0; i < n; i++)
        {
            float dx = xs[i] - px;
            float dy = ys[i] - py;
            float dz = zs[i] - pz;
            float sq = dx * dx + dy * dy + dz * dz;
            if (sq < bestSq)
            {
                bestSq = sq;
                bestIdx = i;
            }
        }
        if (bestIdx < 0) return false;
        closest = cachedNodes[bestIdx];
        return true;
    }

    private static bool VerifyVanillaBody(MethodBase method)
    {
        try
        {
            MethodBody body = method.GetMethodBody();
            byte[] il = body != null ? body.GetILAsByteArray() : null;
            if (il == null || il.Length < 100 || il.Length > 4096)
            {
                ModLog.WarnOnce("RoadPathfinderAStar.IlMismatch",
                    "RoadPathfinder.TryPathfind IL length out of expected range (" +
                    (il != null ? il.Length : 0) + " bytes); keeping vanilla pathfinder.");
                return false;
            }
            ParameterInfo[] parms = method.GetParameters();
            if (parms == null || parms.Length != 5 ||
                parms[0].ParameterType != typeof(RoadNetwork) ||
                parms[3].ParameterType != typeof(List<Node>))
            {
                ModLog.WarnOnce("RoadPathfinderAStar.SigMismatch",
                    "RoadPathfinder.TryPathfind parameter signature changed; keeping vanilla pathfinder.");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("RoadPathfinderAStar.Verify", ex);
            return false;
        }
    }
}
