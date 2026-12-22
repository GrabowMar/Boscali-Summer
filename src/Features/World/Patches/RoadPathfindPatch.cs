using System;
using System.Collections.Generic;
using HarmonyLib;
using RoadPathfinding;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Patches;

/// <summary>
/// The game's road search re-sorts every unvisited node on each step and scans that list for every edge, O(N² log N).
/// Our maps make each two-point road leg its own road, so the atlas maps' 2,700-4,400-node networks stalled the main
/// thread for 0.4-0.9 s on every ground route. This is the same Dijkstra over road length with the same start and target
/// choice, results and node dist/parent writes, on a binary heap: O((N + E) log N).
/// The theater's search answers first; this one takes the routes it leaves, and all of them when that module is off.
/// </summary>
[HarmonyPatch(typeof(RoadPathfinder), nameof(RoadPathfinder.TryPathfind))]
internal static class RoadPathfindPatch
{
    private static readonly HashSet<Node> unvisited = new HashSet<Node>();
    private static readonly MinHeap<Node> open = new MinHeap<Node>();

    private static bool Prefix(RoadNetwork network, GlobalPosition startPos, GlobalPosition targetPos, List<Node> results,
        ref RoadPathfinder.PathfindResult result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try
        {
            return !Search(network, startPos, targetPos, results, ref result);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Maps.RoadPathfind", e);
            return true;
        }
        finally
        {
            unvisited.Clear();
            open.Clear();
        }
    }

    /// <summary>False hands the call to the game's own search, which fails as it always has on a network without nodes.</summary>
    private static bool Search(RoadNetwork network, GlobalPosition startPos, GlobalPosition targetPos, List<Node> results,
        ref RoadPathfinder.PathfindResult result)
    {
        result = RoadPathfinder.PathfindResult.NoNetwork;
        if (network == null || network.roads.Count == 0) return true;
        network.ClearPathfindingData();
        if (!Nearest(network, startPos, out Node start, out _) || !Nearest(network, targetPos, out Node target, out float range))
            return false;
        start.dist = 0f;
        if (FastMath.InRange(startPos, targetPos, range))
        {
            result = RoadPathfinder.PathfindResult.NoRoadNearTarget;
            return true;
        }

        unvisited.UnionWith(network.nodes);
        if (unvisited.Contains(start)) open.Push(start, 0f);
        Node last = start;
        bool reached = false;
        while (open.Count > 0)
        {
            Node node = open.Pop(out float key);
            if (key > node.dist || !unvisited.Remove(node)) continue;
            foreach (KeyValuePair<Road, Node> link in node.connectionsLookup)
            {
                Node next = link.Value;
                float dist = node.dist + link.Key.length;
                if (dist < next.dist && unvisited.Contains(next))
                {
                    next.dist = dist;
                    next.parent = node;
                    open.Push(next, dist);
                }
            }
            last = node;
            if (node == target)
            {
                reached = true;
                break;
            }
        }
        results.Clear();
        // Like the game: an unreachable node left over means no connection; a search that used up every node keeps its last.
        if (!reached && unvisited.Count > 0)
        {
            result = RoadPathfinder.PathfindResult.NoConnection;
            return true;
        }
        for (Node node = last; node != null; node = node.parent) results.Add(node);
        results.Reverse();
        result = RoadPathfinder.PathfindResult.Success;
        return true;
    }

    /// <summary>The game's node choice: the nearer end of the road under the position, else the nearest node; range is how close the road comes.</summary>
    private static bool Nearest(RoadNetwork network, GlobalPosition position, out Node node, out float range)
    {
        range = float.MaxValue;
        if (network.TryGetRoadOn(position, out Road road))  // game 0.35 swapped TryGetNearestRoad for TryGetRoadOn here
        {
            if (road.startNode == null || road.endNode == null)
            {
                node = null;
                return false;
            }
            node = FastMath.SquareDistance(position, road.startNode.position) < FastMath.SquareDistance(position, road.endNode.position)
                ? road.startNode : road.endNode;
            foreach (GlobalPosition point in road.points)
                if (FastMath.InRange(point, position, range)) range = FastMath.Distance(point, position);
            return true;
        }
        if (!RoadPathfinder.TryFindNearestNode(network, position, out node)) return false;
        range = FastMath.Distance(node.position, position);
        return true;
    }
}
