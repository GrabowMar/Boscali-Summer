using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RoadPathfinding;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Patches;

/// <summary>
/// The game looks for the road under a position by testing every road of the network, twice per route. The same test on
/// only the roads filed under the position's cell, in road order, finds the same road.
/// </summary>
[HarmonyPatch(typeof(RoadNetwork), nameof(RoadNetwork.TryGetRoadOn))]
internal static class RoadUnderPositionPatch
{
    private const int FewRoads = 128;
    private const float CellSize = 500f, Margin = 1f;

    private sealed class Filed
    {
        public CellIndex Cells;   // null: look at every road, as the game does
        public int Roads, Nodes;
        public Road First, Last;
        public Node Start;
    }

    private static readonly ConditionalWeakTable<RoadNetwork, Filed> filed = new ConditionalWeakTable<RoadNetwork, Filed>();

    private static bool Prefix(RoadNetwork __instance, GlobalPosition fromPosition, ref Road nearestRoad, ref bool __result,
        bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try
        {
            List<Road> roads = __instance.roads;
            // The road editor moves points without changing anything the index watches.
            if (roads.Count < FewRoads || GameManager.gameState == GameState.Editor) return true;
            CellIndex cells = Current(__instance).Cells;
            if (cells == null) return true;
            Road found = null;
            float best = float.MaxValue;
            List<int> near = cells.At(cells.CellOf(fromPosition.x), cells.CellOf(fromPosition.z));
            if (near != null)
            {
                foreach (int i in near)
                {
                    Road road = roads[i];
                    if (!road.InBounds(fromPosition)) continue;
                    foreach (GlobalPosition point in road.points)
                    {
                        float square = FastMath.SquareDistance(point, fromPosition);
                        if (square < best)
                        {
                            found = road;
                            best = square;
                        }
                    }
                }
            }
            nearestRoad = found;
            __result = found != null;
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Maps.RoadUnderPosition", e);
            return true;
        }
    }

    /// <summary>The network's index, filed again when roads were added or its nodes were made anew.</summary>
    private static Filed Current(RoadNetwork network)
    {
        List<Road> roads = network.roads;
        Node start = network.nodes.Count > 0 ? network.nodes[0] : null;
        if (filed.TryGetValue(network, out Filed index))
        {
            if (index.Roads == roads.Count && index.Nodes == network.nodes.Count && index.Start == start &&
                index.First == roads[0] && index.Last == roads[roads.Count - 1]) return index;
            filed.Remove(network);
        }
        index = new Filed
        {
            Cells = new CellIndex(CellSize),
            Roads = roads.Count,
            Nodes = network.nodes.Count,
            Start = start,
            First = roads[0],
            Last = roads[roads.Count - 1],
        };
        for (int i = 0; i < roads.Count; i++)
        {
            Vector3 min = roads[i].bounds.min, max = roads[i].bounds.max;
            if (index.Cells.Add(i, min.x - Margin, min.z - Margin, max.x + Margin, max.z + Margin)) continue;
            index.Cells = null;
            break;
        }
        filed.Add(network, index);
        return index;
    }
}

/// <summary>
/// The game snaps each road's ends to nodes by walking every node, then connects each node by walking every road: that grows
/// with the square of the atlas maps' thousands of roads, during map load. The same snapping on a cell index and one pass
/// over the roads give the same nodes, ids and connections.
/// </summary>
[HarmonyPatch(typeof(RoadNetwork), nameof(RoadNetwork.RegenerateNetwork))]
internal static class RoadNetworkBuildPatch
{
    private const float Snap = 10f, CellSize = 20f;

    private static bool Prefix(RoadNetwork __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try
        {
            Build(__instance);
            return false;
        }
        catch (Exception e)
        {
            // The game's build starts over from an empty node list.
            PatchGuard.Report("Maps.RoadNetworkBuild", e);
            return true;
        }
    }

    private static void Build(RoadNetwork network)
    {
        List<Node> nodes = network.nodes;
        nodes.Clear();
        var filed = new CellIndex(CellSize);
        foreach (Road road in network.roads)
        {
            road.startNode = null;
            road.endNode = null;
            GlobalPosition start = road.points[0], end = road.points[road.points.Count - 1];
            // Both ends are looked up before either gets a new node, as in the game.
            Node from = Snapped(filed, nodes, start), to = Snapped(filed, nodes, end);
            road.startNode = from ?? Add(filed, network, start);
            road.endNode = to ?? Add(filed, network, end);
        }
        foreach (Node node in nodes) node.connectionsLookup.Clear();
        foreach (Road road in network.roads)
        {
            road.startNode.connectionsLookup.Add(road, road.endNode);
            if (road.endNode != road.startNode) road.endNode.connectionsLookup.Add(road, road.startNode);
        }
    }

    /// <summary>The last node made that is within reach: what the game's walk over all of them ends up with.</summary>
    private static Node Snapped(CellIndex filed, List<Node> nodes, GlobalPosition point)
    {
        int x = filed.CellOf(point.x), z = filed.CellOf(point.z), found = -1;
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                List<int> near = filed.At(x + dx, z + dz);
                if (near == null) continue;
                foreach (int i in near)
                    if (i > found && FastMath.InRange(point, nodes[i].position, Snap)) found = i;
            }
        }
        return found >= 0 ? nodes[found] : null;
    }

    private static Node Add(CellIndex filed, RoadNetwork network, GlobalPosition at)
    {
        var node = new Node(network, at);
        filed.Add(network.nodes.Count - 1, at.x, at.z, at.x, at.z);
        return node;
    }
}
