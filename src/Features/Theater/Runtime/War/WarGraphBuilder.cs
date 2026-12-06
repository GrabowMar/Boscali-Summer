using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Objectives;
using RoadPathfinding;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal static class WarGraphBuilder
{
    private const int MaximumZones = 96;
    private const int MaximumLinkWaypoints = 96;
    private const float AirbaseDedupeRadiusM = 800f;
    private const float AirbaseBuildingExcludeRadiusM = 2200f;
    private const float ClusterRadiusM = 1800f;
    private const float ObjectiveDistinctRadiusM = 2500f;
    private const float WaypointSimplifyDistanceM = 350f;
    private const float RoadDetourFactor = 3.5f;
    private const float RoadDetourSlackM = 4000f;

    internal sealed class BuiltGraph
    {
        public readonly List<Zone> Zones = new List<Zone>(32);
        public readonly List<Link> Links = new List<Link>(64);
        public readonly Dictionary<int, Airbase> ZoneAirbases = new Dictionary<int, Airbase>(16);
        public readonly Dictionary<int, List<Building>> ZoneBuildings = new Dictionary<int, List<Building>>(16);
    }

    private struct CandidateSite
    {
        public string Name;
        public WarZoneKind Kind;
        public float X;
        public float Z;
        public float RadiusM;
        public byte Owner;
        public Airbase Airbase;
        public List<Building> Buildings;
    }

    private struct BuildingCluster
    {
        public float SumX;
        public float SumZ;
        public int Count;
        public byte Owner;
        public bool HasPortCue;
        public bool HasFactory;
        public string PrimaryName;
        public List<Building> Buildings;
    }

    internal static bool TryBuild(WarSideMap sideMap, out BuiltGraph graph)
    {
        graph = null;
        if (!MissionManager.IsRunning) return false;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null || level.LoadedMapSettings == null) return false;
        if (FactionRegistry.airbaseLookup == null || FactionRegistry.airbaseLookup.Count == 0) return false;

        sideMap.Refresh();
        var candidates = new List<CandidateSite>(32);

        CollectAirbaseSites(sideMap, candidates);
        if (candidates.Count == 0) return false;

        CollectBuildingClusters(sideMap, candidates);
        CollectObjectiveSites(sideMap, candidates);

        graph = new BuiltGraph();
        for (int i = 0; i < candidates.Count && graph.Zones.Count < MaximumZones; i++)
        {
            CandidateSite c = candidates[i];
            int zoneId = i + 1;
            float baseStrength = c.Owner != 0 ? 0.45f : 0.25f;
            var zone = new Zone(zoneId, c.Name, c.Kind, c.X, c.Z, c.Owner, baseStrength, 1f, c.RadiusM);
            graph.Zones.Add(zone);
            if (c.Airbase != null)
                graph.ZoneAirbases[zoneId] = c.Airbase;
            if (c.Buildings != null && c.Buildings.Count > 0)
                graph.ZoneBuildings[zoneId] = c.Buildings;
        }

        BuildLinks(level, graph.Zones, graph.Links);
        return graph.Zones.Count > 0;
    }

    private static void CollectAirbaseSites(WarSideMap sideMap, List<CandidateSite> candidates)
    {
        var keys = new List<string>(FactionRegistry.airbaseLookup.Count);
        foreach (string key in FactionRegistry.airbaseLookup.Keys)
            if (!string.IsNullOrEmpty(key)) keys.Add(key);
        keys.Sort(StringComparer.Ordinal);

        float dedupeSq = AirbaseDedupeRadiusM * AirbaseDedupeRadiusM;
        for (int i = 0; i < keys.Count && candidates.Count < MaximumZones; i++)
        {
            if (!FactionRegistry.airbaseLookup.TryGetValue(keys[i], out Airbase airbase)) continue;
            if (airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed() || airbase.disabled) continue;

            Transform anchor = airbase.center != null ? airbase.center : airbase.transform;
            if (anchor == null) continue;
            GlobalPosition pos = anchor.GlobalPosition();
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;

            if (HasNearbyCandidate(candidates, pos.x, pos.z, dedupeSq)) continue;

            float radius = airbase.SavedAirbase != null && airbase.SavedAirbase.CaptureRange > 100f
                ? airbase.SavedAirbase.CaptureRange
                : Math.Max(airbase.GetRadius(), WarRules.DefaultZoneRadiusM);
            radius = Math.Clamp(radius, 1000f, 3500f);

            string displayName = ClipZoneName(MfdAirbaseFormatter.Format(airbase), "Airbase");
            candidates.Add(new CandidateSite
            {
                Name = displayName,
                Kind = WarZoneKind.Airbase,
                X = pos.x,
                Z = pos.z,
                RadiusM = radius,
                Owner = sideMap.SideOf(airbase.CurrentHQ),
                Airbase = airbase,
            });
        }
    }

    private static void CollectBuildingClusters(WarSideMap sideMap, List<CandidateSite> candidates)
    {
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null || all.Count == 0) return;

        float airbaseExclSq = AirbaseBuildingExcludeRadiusM * AirbaseBuildingExcludeRadiusM;
        float clusterSq = ClusterRadiusM * ClusterRadiusM;
        var clusters = new List<BuildingCluster>(16);

        for (int i = 0; i < all.Count; i++)
        {
            Unit unit = all[i];
            if (unit == null || unit.disabled) continue;
            if (!(unit is Building building) || !(unit.definition is BuildingDefinition def)) continue;

            bool strategic = def.buildingType == BuildingType.FAC ||
                             def.buildingType == BuildingType.DEP ||
                             def.buildingType == BuildingType.AMMO ||
                             building.capturable;
            if (!strategic) continue;

            Airbase attachedBase = building.GetAirbase();
            if (attachedBase != null && !attachedBase.AttachedAirbase) continue;

            GlobalPosition pos = building.GlobalPosition();
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;
            if (HasNearbyCandidate(candidates, pos.x, pos.z, airbaseExclSq)) continue;

            byte owner = sideMap.SideOf(building.NetworkHQ);
            bool isPort = LooksLikePort(building, def);
            bool isFac = def.buildingType == BuildingType.FAC;
            string label = BuildingLabel(building, def);

            int joined = -1;
            for (int c = 0; c < clusters.Count; c++)
            {
                if (clusters[c].Owner != owner) continue;
                float cx = clusters[c].SumX / clusters[c].Count;
                float cz = clusters[c].SumZ / clusters[c].Count;
                if (DistSq(cx, cz, pos.x, pos.z) <= clusterSq)
                {
                    joined = c;
                    break;
                }
            }

            if (joined >= 0)
            {
                BuildingCluster cl = clusters[joined];
                cl.SumX += pos.x;
                cl.SumZ += pos.z;
                cl.Count++;
                cl.HasPortCue |= isPort;
                if (isFac && !cl.HasFactory)
                {
                    cl.HasFactory = true;
                    if (!string.IsNullOrEmpty(label)) cl.PrimaryName = label;
                }
                cl.Buildings.Add(building);
                clusters[joined] = cl;
            }
            else
            {
                clusters.Add(new BuildingCluster
                {
                    SumX = pos.x,
                    SumZ = pos.z,
                    Count = 1,
                    Owner = owner,
                    HasPortCue = isPort,
                    HasFactory = isFac,
                    PrimaryName = label,
                    Buildings = new List<Building>(4) { building },
                });
            }
        }

        int portIndex = 1;
        int facIndex = 1;
        for (int i = 0; i < clusters.Count && candidates.Count < MaximumZones; i++)
        {
            BuildingCluster cl = clusters[i];
            WarZoneKind kind = cl.HasPortCue ? WarZoneKind.Port : WarZoneKind.Factory;
            string fallback = kind == WarZoneKind.Port ? "Port " + portIndex++ : "Industrial " + facIndex++;
            string name = ClipZoneName(cl.PrimaryName, fallback);
            candidates.Add(new CandidateSite
            {
                Name = name,
                Kind = kind,
                X = cl.SumX / cl.Count,
                Z = cl.SumZ / cl.Count,
                RadiusM = 1600f,
                Owner = cl.Owner,
                Buildings = cl.Buildings,
            });
        }
    }

    private static void CollectObjectiveSites(WarSideMap sideMap, List<CandidateSite> candidates)
    {
        if (MissionManager.CurrentMission == null) return;
        MissionObjectives objectives = MissionManager.Objectives;
        if (objectives == null || objectives.AllObjectives == null) return;

        float distinctSq = ObjectiveDistinctRadiusM * ObjectiveDistinctRadiusM;
        var all = objectives.AllObjectives;
        for (int i = 0; i < all.Count && candidates.Count < MaximumZones; i++)
        {
            Objective obj = all[i];
            if (obj == null || obj.SavedObjective == null || obj.SavedObjective.Hidden) continue;
            ObjectiveType type = obj.SavedObjective.ObjectiveTypeEnum;
            if (type != ObjectiveType.DestroyUnits && type != ObjectiveType.ReachUnits) continue;
            if (!(obj is IObjectiveWithPosition withPos) || withPos.Positions == null || withPos.Positions.Count == 0) continue;

            ObjectivePosition op = withPos.Positions[0];
            GlobalPosition pos = op.Position;
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z) || Math.Abs(pos.y) > 400f) continue;
            if (HasNearbyCandidate(candidates, pos.x, pos.z, distinctSq)) continue;

            string rawName = !string.IsNullOrWhiteSpace(obj.SavedObjective.DisplayName)
                ? obj.SavedObjective.DisplayName
                : obj.SavedObjective.UniqueName;
            string name = ClipZoneName(rawName, "Sector " + (candidates.Count + 1));
            float radius = op.Range.HasValue && op.Range.Value > 200f
                ? Math.Clamp(op.Range.Value, 1000f, 3000f)
                : WarRules.DefaultZoneRadiusM;

            candidates.Add(new CandidateSite
            {
                Name = name,
                Kind = WarZoneKind.Town,
                X = pos.x,
                Z = pos.z,
                RadiusM = radius,
                Owner = sideMap.SideOf(obj.FactionHQ),
            });
        }
    }

    private static void BuildLinks(LevelInfo level, List<Zone> zones, List<Link> links)
    {
        int n = zones.Count;
        if (n < 2) return;

        var edges = new List<(int A, int B)>(n * 2);
        var edgeSet = new HashSet<long>();
        var uf = new int[n];
        for (int i = 0; i < n; i++) uf[i] = i;

        for (int i = 0; i < n; i++)
        {
            Zone zi = zones[i];
            for (int j = i + 1; j < n; j++)
            {
                Zone zj = zones[j];
                if (!IsGabrielEdge(zones, i, j, zi, zj)) continue;
                AddEdge(i, j, edges, edgeSet, uf);
            }
        }

        // Guarantee single connected graph component even if collinear floating-point ties dropped a Gabriel edge.
        while (CountComponents(uf) > 1)
        {
            int bestI = -1;
            int bestJ = -1;
            float bestD2 = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                int ri = FindRoot(uf, i);
                for (int j = i + 1; j < n; j++)
                {
                    if (FindRoot(uf, j) == ri) continue;
                    float d2 = DistSq(zones[i].X, zones[i].Z, zones[j].X, zones[j].Z);
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        bestI = i;
                        bestJ = j;
                    }
                }
            }
            if (bestI < 0) break;
            AddEdge(bestI, bestJ, edges, edgeSet, uf);
        }

        RoadNetwork roads = level.roadNetwork;
        RoadNetwork seaLanes = level.seaLanes;
        var nodeBuffer = new List<Node>(128);
        var pathBuffer = new List<(float X, float Z)>(128);

        for (int e = 0; e < edges.Count; e++)
        {
            Zone za = zones[edges[e].A];
            Zone zb = zones[edges[e].B];
            bool fallback;
            (float X, float Z)[] roadPath = ResolveLinkPath(roads, seaLanes, za, zb, nodeBuffer, pathBuffer, out fallback);
            float lengthM = FrontLineGeometry.ComputePathLength(roadPath, za.X, za.Z, zb.X, zb.Z);
            links.Add(new Link(e + 1, za.Id, zb.Id, roadPath, lengthM, 1f, fallback));
        }
    }

    private static (float X, float Z)[] ResolveLinkPath(
        RoadNetwork roads,
        RoadNetwork seaLanes,
        Zone za,
        Zone zb,
        List<Node> nodeBuffer,
        List<(float X, float Z)> pathBuffer,
        out bool isSeaOrAirFallback)
    {
        var posA = new GlobalPosition(za.X, 0f, za.Z);
        var posB = new GlobalPosition(zb.X, 0f, zb.Z);
        float straight = MathF.Sqrt(DistSq(za.X, za.Z, zb.X, zb.Z));

        if (HasUsableNetwork(roads))
        {
            nodeBuffer.Clear();
            RoadPathfinder.TryPathfind(roads, posA, posB, nodeBuffer, out RoadPathfinder.PathfindResult roadResult);
            if (roadResult == RoadPathfinder.PathfindResult.Success && nodeBuffer.Count >= 1)
            {
                BuildPolylineFromNodes(za, zb, nodeBuffer, pathBuffer);
                float roadLen = FrontLineGeometry.ComputePathLength(pathBuffer, za.X, za.Z, zb.X, zb.Z);
                if (roadLen <= straight * RoadDetourFactor + RoadDetourSlackM)
                {
                    isSeaOrAirFallback = false;
                    return pathBuffer.ToArray();
                }
            }
        }

        if (HasUsableNetwork(seaLanes))
        {
            nodeBuffer.Clear();
            RoadPathfinder.TryPathfind(seaLanes, posA, posB, nodeBuffer, out RoadPathfinder.PathfindResult seaResult);
            if (seaResult == RoadPathfinder.PathfindResult.Success && nodeBuffer.Count >= 1)
            {
                BuildPolylineFromNodes(za, zb, nodeBuffer, pathBuffer);
                isSeaOrAirFallback = true;
                return pathBuffer.ToArray();
            }
        }

        // shortcut: disconnected road/sea components use Gabriel direct air/sea corridor links; upgrade when naval/air corridor routing uses terrain water/icecap masks.
        isSeaOrAirFallback = true;
        return new[] { (za.X, za.Z), (zb.X, zb.Z) };
    }

    private static bool HasUsableNetwork(RoadNetwork network) =>
        network != null &&
        network.roads != null && network.roads.Count > 0 &&
        network.nodes != null && network.nodes.Count > 0;

    private static void BuildPolylineFromNodes(
        Zone za,
        Zone zb,
        List<Node> nodes,
        List<(float X, float Z)> output)
    {
        output.Clear();
        output.Add((za.X, za.Z));

        for (int i = 0; i < nodes.Count - 1; i++)
        {
            Node cur = nodes[i];
            Node nxt = nodes[i + 1];
            Road road = FindRoadBetween(cur, nxt);
            if (road != null && road.points != null && road.points.Count >= 2)
            {
                bool forward = road.startNode == cur && road.endNode == nxt;
                if (forward)
                {
                    for (int p = 0; p < road.points.Count; p++)
                        AppendSimplified(output, road.points[p].x, road.points[p].z);
                }
                else
                {
                    for (int p = road.points.Count - 1; p >= 0; p--)
                        AppendSimplified(output, road.points[p].x, road.points[p].z);
                }
            }
            else
            {
                AppendSimplified(output, cur.position.x, cur.position.z);
            }
        }

        if (nodes.Count > 0)
        {
            Node last = nodes[nodes.Count - 1];
            AppendSimplified(output, last.position.x, last.position.z);
        }

        AppendPoint(output, zb.X, zb.Z);
        DownsampleInPlace(output, MaximumLinkWaypoints);
    }

    private static Road FindRoadBetween(Node a, Node b)
    {
        if (a == null || b == null || a.connectionsLookup == null) return null;
        Road best = null;
        float bestLen = float.MaxValue;
        foreach (KeyValuePair<Road, Node> kvp in a.connectionsLookup)
        {
            if (kvp.Value != b || kvp.Key == null) continue;
            if (kvp.Key.length < bestLen)
            {
                bestLen = kvp.Key.length;
                best = kvp.Key;
            }
        }
        return best;
    }

    private static void AppendSimplified(List<(float X, float Z)> list, float x, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z)) return;
        if (list.Count > 0)
        {
            (float px, float pz) = list[list.Count - 1];
            if (DistSq(px, pz, x, z) < WaypointSimplifyDistanceM * WaypointSimplifyDistanceM)
                return;
        }
        list.Add((x, z));
    }

    private static void AppendPoint(List<(float X, float Z)> list, float x, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z)) return;
        if (list.Count > 0)
        {
            (float px, float pz) = list[list.Count - 1];
            if (DistSq(px, pz, x, z) <= 1f)
            {
                list[list.Count - 1] = (x, z);
                return;
            }
        }
        list.Add((x, z));
    }

    private static void DownsampleInPlace(List<(float X, float Z)> list, int maxPoints)
    {
        if (list.Count <= maxPoints || maxPoints < 2) return;
        var reduced = new List<(float X, float Z)>(maxPoints);
        reduced.Add(list[0]);
        float step = (list.Count - 1f) / (maxPoints - 1f);
        for (int i = 1; i < maxPoints - 1; i++)
        {
            int idx = Math.Clamp((int)Math.Round(i * step), 1, list.Count - 2);
            reduced.Add(list[idx]);
        }
        reduced.Add(list[list.Count - 1]);
        list.Clear();
        list.AddRange(reduced);
    }

    private static bool IsGabrielEdge(List<Zone> zones, int i, int j, Zone zi, Zone zj)
    {
        for (int k = 0; k < zones.Count; k++)
        {
            if (k == i || k == j) continue;
            Zone zk = zones[k];
            float dot = (zi.X - zk.X) * (zj.X - zk.X) + (zi.Z - zk.Z) * (zj.Z - zk.Z);
            if (dot <= 0f) return false;
        }
        return true;
    }

    private static void AddEdge(int i, int j, List<(int A, int B)> edges, HashSet<long> edgeSet, int[] uf)
    {
        int a = Math.Min(i, j);
        int b = Math.Max(i, j);
        long key = ((long)a << 32) | (uint)b;
        if (!edgeSet.Add(key)) return;
        edges.Add((a, b));
        int ra = FindRoot(uf, a);
        int rb = FindRoot(uf, b);
        if (ra != rb) uf[rb] = ra;
    }

    private static int FindRoot(int[] uf, int x)
    {
        while (uf[x] != x)
        {
            uf[x] = uf[uf[x]];
            x = uf[x];
        }
        return x;
    }

    private static int CountComponents(int[] uf)
    {
        int roots = 0;
        for (int i = 0; i < uf.Length; i++)
            if (FindRoot(uf, i) == i) roots++;
        return roots;
    }

    private static bool HasNearbyCandidate(List<CandidateSite> candidates, float x, float z, float radiusSq)
    {
        for (int i = 0; i < candidates.Count; i++)
            if (DistSq(candidates[i].X, candidates[i].Z, x, z) <= radiusSq)
                return true;
        return false;
    }

    private static bool LooksLikePort(Building building, BuildingDefinition def) =>
        ContainsPortCue(def.unitName) || ContainsPortCue(def.jsonKey) || ContainsPortCue(building.UniqueName);

    private static bool ContainsPortCue(string text) =>
        !string.IsNullOrEmpty(text) &&
        (text.IndexOf("port", StringComparison.OrdinalIgnoreCase) >= 0 ||
         text.IndexOf("harbor", StringComparison.OrdinalIgnoreCase) >= 0 ||
         text.IndexOf("harbour", StringComparison.OrdinalIgnoreCase) >= 0 ||
         text.IndexOf("dock", StringComparison.OrdinalIgnoreCase) >= 0 ||
         text.IndexOf("pier", StringComparison.OrdinalIgnoreCase) >= 0 ||
         text.IndexOf("shipyard", StringComparison.OrdinalIgnoreCase) >= 0);

    private static string BuildingLabel(Building building, BuildingDefinition def)
    {
        if (!string.IsNullOrWhiteSpace(def.unitName))
            return MfdAirbaseFormatter.FormatRaw(def.unitName);
        if (!string.IsNullOrWhiteSpace(building.UniqueName))
            return MfdAirbaseFormatter.FormatRaw(building.UniqueName);
        return string.Empty;
    }

    private static string ClipZoneName(string name, string fallback)
    {
        string value = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
        return value.Length > 48 ? value.Substring(0, 48).Trim() : value;
    }

    private static float DistSq(float x0, float z0, float x1, float z1)
    {
        float dx = x1 - x0;
        float dz = z1 - z0;
        return dx * dx + dz * dz;
    }
}
