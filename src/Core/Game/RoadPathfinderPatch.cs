using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Diagnostics;
using HarmonyLib;
using RoadPathfinding;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// Unified Core replacement for vanilla RoadPathfinder.TryPathfind's O(V^2 log V) sort-inside-while Dijkstra loop.
/// Serves both custom high-node maps and tactical ground operations with a cached flat CSR graph + indexed binary-heap A*,
/// optional <= 3 km dry-gap island bridging on the primary road network, and explicit scene-reset cache eviction.
/// </summary>
[HarmonyPatch]
internal static class RoadPathfinderPatch
{
    private const float GapM = 3000f;
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    private sealed class NetworkGraph
    {
        public double RoadLength;
        public Node[] Nodes;
        public RoadGraphCsr Csr;
        public Dictionary<Node, int> NodeToIndex;
    }

    private static readonly Dictionary<RoadNetwork, NetworkGraph> graphs = new Dictionary<RoadNetwork, NetworkGraph>();
    private static readonly RoadGraphPathfinder solver = new RoadGraphPathfinder();
    private static readonly List<int> pathIndices = new List<int>(128);
    private static bool ilSupported;

    [ThreadStatic]
    private static bool inSearch;

    /// <summary>Master switch for the Core CSR A* / binary-heap road search.</summary>
    internal static bool Enabled { get; set; } = true;

    /// <summary>Controls <= 3 km dry-terrain gap bridging between disconnected road islands on LevelInfo.roadNetwork.</summary>
    internal static bool DryGapBridgingEnabled { get; set; } = true;

    /// <summary>Optional telemetry sink receiving elapsed milliseconds per completed search.</summary>
    internal static Action<float> OnSearchTimed { get; set; }

    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.RoadPathfinderTryPathfind;

    [HarmonyPrepare]
    private static bool Prepare()
    {
        MethodBase target = TargetMethod();
        if (target == null) return false;
        ilSupported = VerifyVanillaBody(target);
        return ilSupported;
    }

    /// <summary>Evicts cached per-scene RoadNetwork CSR graphs so unloaded scene RoadNetwork/Node objects never leak.</summary>
    internal static void ResetCache()
    {
        graphs.Clear();
        pathIndices.Clear();
    }

    [HarmonyPrefix]
    private static bool Prefix(
        RoadNetwork network,
        GlobalPosition startPos,
        GlobalPosition targetPos,
        List<Node> results,
        ref RoadPathfinder.PathfindResult result,
        bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!ilSupported || !Enabled || inSearch) return true;

        try
        {
            result = RoadPathfinder.PathfindResult.NoNetwork;
            if (network == null || network.roads == null || network.roads.Count == 0 ||
                network.nodes == null || network.nodes.Count == 0 || results == null)
            {
                return false;
            }

            inSearch = true;
            long startTicks = OnSearchTimed != null ? Stopwatch.GetTimestamp() : 0L;
            try
            {
                NetworkGraph graph = GraphOf(network);
                if (graph == null) return true;

                Node startNode = null;
                if (network.TryGetRoadOn(startPos, out Road startRoad) && startRoad != null &&
                    startRoad.startNode != null && startRoad.endNode != null)
                {
                    float dStart = FastMath.SquareDistance(startPos, startRoad.startNode.position);
                    float dEnd = FastMath.SquareDistance(startPos, startRoad.endNode.position);
                    startNode = dStart < dEnd ? startRoad.startNode : startRoad.endNode;
                }
                else
                {
                    int startNearest = graph.Csr.FindNearestNode(startPos.x, startPos.y, startPos.z);
                    if (startNearest < 0) return true;
                    startNode = graph.Nodes[startNearest];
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
                else
                {
                    int goalNearest = graph.Csr.FindNearestNode(targetPos.x, targetPos.y, targetPos.z);
                    if (goalNearest >= 0)
                    {
                        goalNode = graph.Nodes[goalNearest];
                        if (goalNode != null)
                            range = FastMath.Distance(goalNode.position, targetPos);
                    }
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

                bool apart = graph.Csr.Island != null && graph.Csr.Island[startIdx] != graph.Csr.Island[goalIdx];
                if ((apart || !solver.FindPath(graph.Csr, startIdx, goalIdx, pathIndices)) &&
                    !(DryGapBridgingEnabled && IsMainRoadNetwork(network) && TryBridgeGap(graph.Csr, startIdx, goalIdx)))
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
                Action<float> sink = OnSearchTimed;
                if (sink != null && startTicks != 0L)
                {
                    float elapsedMs = (float)((Stopwatch.GetTimestamp() - startTicks) * TicksToMs);
                    sink(elapsedMs);
                }
            }
        }
        catch (Exception ex)
        {
            inSearch = false;
            PatchGuard.Report("Core.RoadPathfinderPatch", ex);
            return true;
        }
    }

    private static bool IsMainRoadNetwork(RoadNetwork network)
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        return level != null && network == level.roadNetwork;
    }

    private static bool TryBridgeGap(RoadGraphCsr csr, int start, int goal)
    {
        int near = NearestByRoad(csr, start, goal);
        if (IsShortAndDry(csr, near, goal)) return solver.FindPath(csr, start, near, pathIndices);
        near = NearestByRoad(csr, goal, start);
        if (!IsShortAndDry(csr, near, start) || !solver.FindPath(csr, goal, near, pathIndices)) return false;
        pathIndices.Reverse();
        return true;
    }

    private static int NearestByRoad(RoadGraphCsr csr, int from, int to)
    {
        if (csr.Island != null) return RoadGraphPathfinder.Nearest(csr, csr.IslandNodes[csr.Island[from]], to);
        solver.FindPath(csr, from, to, pathIndices);
        return solver.NearestReached(csr, to);
    }

    private static bool IsShortAndDry(RoadGraphCsr csr, int a, int b)
    {
        if (a < 0) return false;
        float dx = csr.X[b] - csr.X[a], dz = csr.Z[b] - csr.Z[a], metres = MathF.Sqrt(dx * dx + dz * dz);
        if (metres > GapM) return false;
        for (float at = 0f; at < metres; at += 100f)
        {
            if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(csr.X[a] + dx * at / metres, 0f, csr.Z[a] + dz * at / metres), out RaycastHit hit) ||
                hit.point.y <= Datum.LocalSeaY)
            {
                return false;
            }
        }
        return true;
    }

    private static NetworkGraph GraphOf(RoadNetwork network)
    {
        int nodeCount = network.nodes.Count;
        // Destroyed bridges increase road length to 1000 km without altering node count; sum road lengths to detect topology changes.
        double roadLength = 0;
        List<Road> roads = network.roads;
        for (int i = 0; i < roads.Count; i++)
        {
            Road road = roads[i];
            if (road != null) roadLength += road.length;
        }
        if (graphs.TryGetValue(network, out NetworkGraph graph) &&
            graph.Nodes.Length == nodeCount &&
            graph.RoadLength == roadLength &&
            ReferenceEquals(graph.Nodes[0], network.nodes[0]))
        {
            return graph;
        }

        var nodeToIndex = new Dictionary<Node, int>(nodeCount);
        var nodes = new Node[nodeCount];
        var xs = new float[nodeCount];
        var ys = new float[nodeCount];
        var zs = new float[nodeCount];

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
        }

        var offsets = new int[nodeCount + 1];
        int totalEdges = 0;
        for (int i = 0; i < nodeCount; i++)
        {
            offsets[i] = totalEdges;
            Dictionary<Road, Node> conn = nodes[i].connectionsLookup;
            if (conn != null) totalEdges += conn.Count;
        }
        offsets[nodeCount] = totalEdges;

        var edgeTo = new int[totalEdges];
        var edgeLen = new float[totalEdges];
        int cursor = 0;
        for (int i = 0; i < nodeCount; i++)
        {
            offsets[i] = cursor;
            Dictionary<Road, Node> conn = nodes[i].connectionsLookup;
            if (conn == null) continue;
            foreach (KeyValuePair<Road, Node> kv in conn)
            {
                if (kv.Key == null || kv.Value == null) continue;
                if (!nodeToIndex.TryGetValue(kv.Value, out int targetIdx)) continue;
                edgeTo[cursor] = targetIdx;
                edgeLen[cursor] = kv.Key.length;
                cursor++;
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
        };
    }

    private static bool VerifyVanillaBody(MethodBase method)
    {
        try
        {
            MethodBody body = method.GetMethodBody();
            byte[] il = body != null ? body.GetILAsByteArray() : null;
            if (il == null || il.Length < 100 || il.Length > 4096)
            {
                ModLog.WarnOnce("Core.RoadPathfinderPatch.IlMismatch",
                    "RoadPathfinder.TryPathfind IL length out of expected range (" +
                    (il != null ? il.Length : 0) + " bytes); keeping vanilla pathfinder.");
                return false;
            }
            ParameterInfo[] parms = method.GetParameters();
            if (parms == null || parms.Length != 5 ||
                parms[0].ParameterType != typeof(RoadNetwork) ||
                parms[3].ParameterType != typeof(List<Node>))
            {
                ModLog.WarnOnce("Core.RoadPathfinderPatch.SigMismatch",
                    "RoadPathfinder.TryPathfind parameter signature changed; keeping vanilla pathfinder.");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Core.RoadPathfinderPatch.Verify", ex);
            return false;
        }
    }
}
