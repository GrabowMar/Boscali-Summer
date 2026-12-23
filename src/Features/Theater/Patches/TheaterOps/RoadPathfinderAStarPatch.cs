using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using RoadPathfinding;
using UnityEngine;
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
    private const float GapM = 3000f;

    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    private sealed class NetworkGraph
    {
        public double RoadLength;
        public Node[] Nodes;
        public RoadGraphCsr Csr;
        public Dictionary<Node, int> NodeToIndex;
        public Dictionary<long, List<int>> SpatialGrid;
    }

    // The roads, the sea lanes and the taxiways of every airbase take turns, so each network keeps its graph.
    private static readonly Dictionary<RoadNetwork, NetworkGraph> graphs = new Dictionary<RoadNetwork, NetworkGraph>();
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
        graphs.Clear();
        pathIndices.Clear();
    }

    // First, so that the map module's own search (RoadPathfindPatch) only runs for what this one leaves to the game.
    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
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
                NetworkGraph graph = GraphOf(network);
                if (graph == null)
                    return true;

                Node startNode = null;
                if (network.TryGetRoadOn(startPos, out Road startRoad) && startRoad != null &&
                    startRoad.startNode != null && startRoad.endNode != null)
                {
                    float dStart = FastMath.SquareDistance(startPos, startRoad.startNode.position);
                    float dEnd = FastMath.SquareDistance(startPos, startRoad.endNode.position);
                    startNode = dStart < dEnd ? startRoad.startNode : startRoad.endNode;
                }
                else if (!TryFindNearestNodeFast(graph, startPos, out startNode))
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
                else if (TryFindNearestNodeFast(graph, targetPos, out goalNode) && goalNode != null)
                {
                    range = FastMath.Distance(goalNode.position, targetPos);
                }

                if (FastMath.InRange(startPos, targetPos, range))
                {
                    result = RoadPathfinder.PathfindResult.NoRoadNearTarget;
                    return false;
                }

                if (startNode == null || goalNode == null ||
                    !graph.NodeToIndex.TryGetValue(startNode, out int startIdx) ||
                    !graph.NodeToIndex.TryGetValue(goalNode, out int goalIdx))
                {
                    return true;
                }

                // Roads that never meet: the search would only walk the whole island to say so.
                bool apart = graph.Csr.Island != null && graph.Csr.Island[startIdx] != graph.Csr.Island[goalIdx];
                if ((apart || !solver.FindPath(graph.Csr, startIdx, goalIdx, pathIndices)) &&
                    !(IsRoads(network) && TryBridgeGap(graph.Csr, startIdx, goalIdx)))
                {
                    results.Clear();
                    result = RoadPathfinder.PathfindResult.NoConnection;
                    return false;
                }

                results.Clear();
                for (int i = 0; i < pathIndices.Count; i++)
                    results.Add(graph.Nodes[pathIndices[i]]);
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

    /// <summary>Sea lanes and taxiways are road networks too.</summary>
    private static bool IsRoads(RoadNetwork network)
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        return level != null && network == level.roadNetwork;
    }

    /// <summary>
    /// Start and goal are on roads that do not meet, as in some towns. The route leaves the roads of the one as near to the
    /// other as they lead, if the open country between them is short and dry; without a route nobody would move at all.
    /// </summary>
    private static bool TryBridgeGap(RoadGraphCsr csr, int start, int goal)
    {
        int near = NearestByRoad(csr, start, goal);
        if (IsShortAndDry(csr, near, goal)) return solver.FindPath(csr, start, near, pathIndices);
        near = NearestByRoad(csr, goal, start);
        if (!IsShortAndDry(csr, near, start) || !solver.FindPath(csr, goal, near, pathIndices)) return false;
        pathIndices.Reverse();
        return true;
    }

    /// <summary>The node nearest to <paramref name="to"/> that the roads lead to from <paramref name="from"/>, when they do
    /// not lead all the way.</summary>
    private static int NearestByRoad(RoadGraphCsr csr, int from, int to)
    {
        if (csr.Island != null) return RoadPathfinderAStar.Nearest(csr, csr.IslandNodes[csr.Island[from]], to);
        // Only a search knows how far one-way roads lead.
        solver.FindPath(csr, from, to, pathIndices);
        return solver.NearestReached(csr, to);
    }

    private static bool IsShortAndDry(RoadGraphCsr csr, int a, int b)
    {
        if (a < 0) return false;
        float dx = csr.X[b] - csr.X[a], dz = csr.Z[b] - csr.Z[a], metres = MathF.Sqrt(dx * dx + dz * dz);
        if (metres > GapM) return false;
        for (float at = 0f; at < metres; at += 100f)
            if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(csr.X[a] + dx * at / metres, 0f, csr.Z[a] + dz * at / metres), out RaycastHit hit) ||
                hit.point.y <= Datum.LocalSeaY) return false;
        return true;
    }

    /// <summary>The network's flat graph, built again when the network has changed; null hands the call back.</summary>
    private static NetworkGraph GraphOf(RoadNetwork network)
    {
        int nodeCount = network.nodes.Count;
        // The game takes a destroyed bridge out by making its road 1000 km long: nothing else about the network changes.
        double roadLength = 0;
        List<Road> roads = network.roads;
        for (int i = 0; i < roads.Count; i++) roadLength += roads[i].length;
        if (graphs.TryGetValue(network, out NetworkGraph graph) &&
            graph.Nodes.Length == nodeCount &&
            graph.RoadLength == roadLength &&
            ReferenceEquals(graph.Nodes[0], network.nodes[0]))
        {
            return graph;
        }

        var nodeToIndex = new Dictionary<Node, int>(nodeCount);
        var spatialGrid = new Dictionary<long, List<int>>();
        var nodes = new Node[nodeCount];
        float[] xs = new float[nodeCount];
        float[] ys = new float[nodeCount];
        float[] zs = new float[nodeCount];

        for (int i = 0; i < nodeCount; i++)
        {
            Node n = network.nodes[i];
            if (n == null) return null;
            nodes[i] = n;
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
            Dictionary<Road, Node> conn = nodes[i].connectionsLookup;
            if (conn != null) totalEdges += conn.Count;
        }
        offsets[nodeCount] = totalEdges;

        int[] edgeTo = new int[totalEdges];
        float[] edgeLen = new float[totalEdges];
        int cursor = 0;
        for (int i = 0; i < nodeCount; i++)
        {
            offsets[i] = cursor;
            Dictionary<Road, Node> conn = nodes[i].connectionsLookup;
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
        solver.EnsureCapacity(nodeCount);
        return graphs[network] = new NetworkGraph
        {
            RoadLength = roadLength,
            Nodes = nodes,
            Csr = new RoadGraphCsr(nodeCount, xs, ys, zs, offsets, edgeTo, edgeLen, admissible),
            NodeToIndex = nodeToIndex,
            SpatialGrid = spatialGrid,
        };
    }

    private static int CellCoord(float v) => (int)MathF.Floor(v * SpatialGridInvCell);

    private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;

    private static bool TryFindNearestNodeFast(NetworkGraph graph, GlobalPosition pos, out Node closest)
    {
        closest = null;
        float bestSq = float.MaxValue;
        float px = pos.x;
        float py = pos.y;
        float pz = pos.z;
        float[] xs = graph.Csr.X;
        float[] ys = graph.Csr.Y;
        float[] zs = graph.Csr.Z;
        int bestIdx = -1;

        // Probe the 3x3 coarse spatial grid neighborhood (~5-20 nodes) before falling back to full scan.
        if (graph.SpatialGrid.Count > 0)
        {
            int cx0 = CellCoord(px);
            int cz0 = CellCoord(pz);
            for (int dzCell = -1; dzCell <= 1; dzCell++)
            {
                for (int dxCell = -1; dxCell <= 1; dxCell++)
                {
                    if (!graph.SpatialGrid.TryGetValue(PackCell(cx0 + dxCell, cz0 + dzCell), out List<int> bucket))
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
                closest = graph.Nodes[bestIdx];
                return true;
            }
        }

        int n = graph.Csr.NodeCount;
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
        closest = graph.Nodes[bestIdx];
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
