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
