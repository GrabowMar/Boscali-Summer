using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Objectives;
using RoadPathfinding;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Turns the loaded map into the war's zones and the links between them: airbases, factories, ports and mission objectives
/// become zones, joined along roads, sea lanes or by air.
/// </summary>
internal static class WarGraphBuilder
{
    private const int MaximumZones = 96, MaximumLinkWaypoints = 96;
    private const float AirbaseDedupeRadiusM = 800f, AirbaseBuildingExcludeRadiusM = 2200f;
    private const float ClusterRadiusM = 1800f, ObjectiveDistinctRadiusM = 2500f;
    private const float WaypointSimplifyDistanceM = 350f, RoadDetourFactor = 3.5f, RoadDetourSlackM = 4000f;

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
        public float X, Z, RadiusM;
        public byte Owner;
        public Airbase Airbase;
        public List<Building> Buildings;
    }

    private struct BuildingCluster
    {
        public float SumX, SumZ;
        public int Count;
        public byte Owner;
        public bool HasPortCue, HasFactory;
        public string PrimaryName;
        public List<Building> Buildings;
    }

    internal static bool TryBuild(WarSideMap sideMap, out BuiltGraph graph)
    {
        graph = null;
        if (!MissionManager.IsRunning) return false;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null || level.LoadedMapSettings == null || FactionRegistry.airbaseLookup == null || FactionRegistry.airbaseLookup.Count == 0)
            return false;

        sideMap.Refresh();
        var candidates = new List<CandidateSite>(32);
        CollectAirbaseSites(sideMap, candidates);
        CollectBuildingClusters(sideMap, candidates);
        CollectObjectiveSites(sideMap, candidates);
        CollectFortressGapSites(level, candidates);
        if (candidates.Count == 0) return false;
        SeedNeutralNonAirbaseOwners(candidates);

        graph = new BuiltGraph();
        for (int i = 0; i < candidates.Count && graph.Zones.Count < MaximumZones; i++)
        {
            CandidateSite c = candidates[i]; int zoneId = i + 1;
            graph.Zones.Add(new Zone(zoneId, c.Name, c.Kind, c.X, c.Z, c.Owner, c.Owner != 0 ? 0.45f : 0.25f, 1f, c.RadiusM));
            if (c.Airbase != null) graph.ZoneAirbases[zoneId] = c.Airbase;
            if (c.Buildings != null && c.Buildings.Count > 0) graph.ZoneBuildings[zoneId] = c.Buildings;
        }
        Zone.TellApart(graph.Zones);
        BuildLinks(level, graph.Zones, graph.Links);
        return graph.Zones.Count > 0;
    }

    private static void CollectAirbaseSites(WarSideMap sideMap, List<CandidateSite> candidates)
    {
        var keys = new List<string>(FactionRegistry.airbaseLookup.Count);
        foreach (string key in FactionRegistry.airbaseLookup.Keys) if (!string.IsNullOrEmpty(key)) keys.Add(key);
        keys.Sort(StringComparer.Ordinal);
        float dedupeSq = AirbaseDedupeRadiusM * AirbaseDedupeRadiusM;
        for (int i = 0; i < keys.Count && candidates.Count < MaximumZones; i++)
        {
            if (!FactionRegistry.airbaseLookup.TryGetValue(keys[i], out Airbase airbase) || airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed() || airbase.disabled) continue;
            if (airbase.GetComponentInParent<Ship>() != null) continue;
            Transform anchor = airbase.center != null ? airbase.center : airbase.transform;
            if (anchor == null) continue;
            GlobalPosition pos = anchor.GlobalPosition();
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z)) continue;
            if (pos.y <= 0.5f || (Datum.origin != null && anchor.position.y <= Datum.LocalSeaY + 0.5f)) continue;
            if (HasNearbyCandidate(candidates, pos.x, pos.z, dedupeSq)) continue;
            float radius = airbase.SavedAirbase != null && airbase.SavedAirbase.CaptureRange > 100f
                ? airbase.SavedAirbase.CaptureRange : Math.Max(airbase.GetRadius(), WarRules.DefaultZoneRadiusM);
            candidates.Add(new CandidateSite
            {
                Name = ClipZoneName(MfdAirbaseFormatter.Format(airbase), "Airbase"), Kind = WarZoneKind.Airbase,
                X = pos.x, Z = pos.z, RadiusM = Math.Clamp(radius, 1000f, 3500f), Owner = sideMap.SideOf(airbase.CurrentHQ), Airbase = airbase,
            });
        }
    }

    private static void CollectBuildingClusters(WarSideMap sideMap, List<CandidateSite> candidates)
    {
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null || all.Count == 0) return;
        float airbaseExclSq = AirbaseBuildingExcludeRadiusM * AirbaseBuildingExcludeRadiusM, clusterSq = ClusterRadiusM * ClusterRadiusM;
        var clusters = new List<BuildingCluster>(16);
        for (int i = 0; i < all.Count; i++)
        {
            Unit unit = all[i];
            if (unit == null || unit.disabled || !(unit is Building building) || !(unit.definition is BuildingDefinition def)) continue;
            if (def.buildingType != BuildingType.FAC && def.buildingType != BuildingType.DEP && def.buildingType != BuildingType.AMMO && !building.capturable) continue;
            Airbase attachedBase = building.GetAirbase();
            if (attachedBase != null && !attachedBase.AttachedAirbase) continue;
            GlobalPosition pos = building.GlobalPosition();
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z) || HasNearbyCandidate(candidates, pos.x, pos.z, airbaseExclSq)) continue;
            byte owner = sideMap.SideOf(building.NetworkHQ); bool isPort = LooksLikePort(building, def), isFac = def.buildingType == BuildingType.FAC;
            string label = BuildingLabel(building, def); int joined = -1;
            for (int c = 0; c < clusters.Count; c++)
                if (clusters[c].Owner == owner && DistSq(clusters[c].SumX / clusters[c].Count, clusters[c].SumZ / clusters[c].Count, pos.x, pos.z) <= clusterSq) { joined = c; break; }
            if (joined >= 0)
            {
                BuildingCluster cl = clusters[joined];
                cl.SumX += pos.x; cl.SumZ += pos.z; cl.Count++; cl.HasPortCue |= isPort;
                if (isFac && !cl.HasFactory) { cl.HasFactory = true; if (!string.IsNullOrEmpty(label)) cl.PrimaryName = label; }
                cl.Buildings.Add(building); clusters[joined] = cl;
            }
            else clusters.Add(new BuildingCluster { SumX = pos.x, SumZ = pos.z, Count = 1, Owner = owner, HasPortCue = isPort, HasFactory = isFac, PrimaryName = label, Buildings = new List<Building>(4) { building } });
        }
        int portIndex = 1, facIndex = 1;
        for (int i = 0; i < clusters.Count && candidates.Count < MaximumZones; i++)
        {
            BuildingCluster cl = clusters[i];
            WarZoneKind kind = cl.HasPortCue ? WarZoneKind.Port : WarZoneKind.Factory;
            candidates.Add(new CandidateSite
            {
                Name = ClipZoneName(cl.PrimaryName, kind == WarZoneKind.Port ? "Port " + portIndex++ : "Industrial " + facIndex++),
                Kind = kind, X = cl.SumX / cl.Count, Z = cl.SumZ / cl.Count, RadiusM = 1600f, Owner = cl.Owner, Buildings = cl.Buildings,
            });
        }
    }

    private static void CollectObjectiveSites(WarSideMap sideMap, List<CandidateSite> candidates)
    {
        if (MissionManager.CurrentMission == null || MissionManager.Objectives == null || MissionManager.Objectives.AllObjectives == null) return;
        float distinctSq = ObjectiveDistinctRadiusM * ObjectiveDistinctRadiusM;
        var all = MissionManager.Objectives.AllObjectives;
        for (int i = 0; i < all.Count && candidates.Count < MaximumZones; i++)
        {
            Objective obj = all[i];
            if (obj == null || obj.SavedObjective == null || obj.SavedObjective.Hidden) continue;
            ObjectiveType type = obj.SavedObjective.ObjectiveTypeEnum;
            if ((type != ObjectiveType.DestroyUnits && type != ObjectiveType.ReachUnits) || !(obj is IObjectiveWithPosition withPos) || withPos.Positions == null || withPos.Positions.Count == 0) continue;
            ObjectivePosition op = withPos.Positions[0]; GlobalPosition pos = op.Position;
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z) || Math.Abs(pos.y) > 400f || HasNearbyCandidate(candidates, pos.x, pos.z, distinctSq)) continue;
            string rawName = !string.IsNullOrWhiteSpace(obj.SavedObjective.DisplayName) ? obj.SavedObjective.DisplayName : obj.SavedObjective.UniqueName;
            candidates.Add(new CandidateSite
            {
                Name = ClipZoneName(rawName, "Sector " + (candidates.Count + 1)), Kind = WarZoneKind.Town, X = pos.x, Z = pos.z,
                RadiusM = op.Range.HasValue && op.Range.Value > 200f ? Math.Clamp(op.Range.Value, 1000f, 3000f) : WarRules.DefaultZoneRadiusM,
                Owner = sideMap.SideOf(obj.FactionHQ),
            });
        }
    }

    private static void CollectFortressGapSites(LevelInfo level, List<CandidateSite> candidates)
    {
        if (candidates.Count >= 12 || Datum.origin == null || level == null || !HasUsableNetwork(level.roadNetwork))
            return;

        const float minExistingSq = 4500f * 4500f;
        const float minGapSq = 4000f * 4000f;
        const int targetMaxCandidates = 20;

        var nodes = new List<Node>(level.roadNetwork.nodes.Count);
        for (int i = 0; i < level.roadNetwork.nodes.Count; i++)
        {
            Node n = level.roadNetwork.nodes[i];
            if (n == null || !float.IsFinite(n.position.x) || !float.IsFinite(n.position.z)) continue;
            nodes.Add(n);
        }
        nodes.Sort((a, b) =>
        {
            int cx = ((int)MathF.Round(a.position.x)).CompareTo((int)MathF.Round(b.position.x));
            return cx != 0 ? cx : ((int)MathF.Round(a.position.z)).CompareTo((int)MathF.Round(b.position.z));
        });

        var added = new List<CandidateSite>(12);
        int serial = 1;
        for (int i = 0; i < nodes.Count && candidates.Count + added.Count < targetMaxCandidates; i++)
        {
            GlobalPosition gp = nodes[i].position;
            if (HasNearbyCandidate(candidates, gp.x, gp.z, minExistingSq)) continue;
            if (HasNearbyCandidate(added, gp.x, gp.z, minGapSq)) continue;
            if (!PathfindingAgent.RaycastTerrain(gp, out RaycastHit hit)) continue;
            if (!GroundPlacement.DryGround(hit.point, out Vector3 dry) || GroundPlacement.ObstructsAirfield(dry, 95f))
                continue;
            added.Add(new CandidateSite
            {
                Name = "Strongpoint " + (serial++),
                Kind = WarZoneKind.Town,
                X = dry.ToGlobalPosition().x,
                Z = dry.ToGlobalPosition().z,
                RadiusM = WarRules.DefaultZoneRadiusM,
                Owner = 0,
            });
        }
        candidates.AddRange(added);
    }

    private static void SeedNeutralNonAirbaseOwners(List<CandidateSite> candidates)
    {
        for (int i = 0; i < candidates.Count; i++)
        {
            CandidateSite c = candidates[i];
            if (c.Kind == WarZoneKind.Airbase || c.Owner != 0) continue;
            byte nearestOwner = 0; float bestD2 = float.MaxValue;
            for (int j = 0; j < candidates.Count; j++)
            {
                CandidateSite ab = candidates[j];
                if (ab.Kind != WarZoneKind.Airbase || ab.Owner == 0) continue;
                float d2 = DistSq(c.X, c.Z, ab.X, ab.Z);
                if (d2 < bestD2) { bestD2 = d2; nearestOwner = ab.Owner; }
            }
            if (nearestOwner != 0) { c.Owner = nearestOwner; candidates[i] = c; }
        }
    }

    private static void BuildLinks(LevelInfo level, List<Zone> zones, List<Link> links)
    {
        int n = zones.Count;
        if (n < 2) return;
        var edges = new List<(int A, int B)>(n * 2); var edgeSet = new HashSet<long>(); var uf = new int[n];
        for (int i = 0; i < n; i++) uf[i] = i;
        for (int i = 0; i < n; i++) for (int j = i + 1; j < n; j++) if (IsGabrielEdge(zones, i, j, zones[i], zones[j])) AddEdge(i, j, edges, edgeSet, uf);
        while (CountComponents(uf) > 1)
        {
            int bestI = -1, bestJ = -1; float bestD2 = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                int ri = FindRoot(uf, i);
                for (int j = i + 1; j < n; j++)
                {
                    if (FindRoot(uf, j) == ri) continue;
                    float d2 = DistSq(zones[i].X, zones[i].Z, zones[j].X, zones[j].Z);
                    if (d2 < bestD2) { bestD2 = d2; bestI = i; bestJ = j; }
                }
            }
            if (bestI < 0) break;
            AddEdge(bestI, bestJ, edges, edgeSet, uf);
        }
        RoadNetwork roads = level.roadNetwork, seaLanes = level.seaLanes;
        var nodeBuffer = new List<Node>(128); var pathBuffer = new List<(float X, float Z)>(128);
        var betweenBuffer = new List<GlobalPosition>(64); var reducedBuffer = new List<(float X, float Z)>(MaximumLinkWaypoints);
        int neighbours = edges.Count;
        var paths = new List<(float X, float Z)[]>(n * 2); var roadM = new List<float>(n * 2); var via = new List<int>(n * 2);
        for (int e = 0; e < edges.Count; e++)
        {
            Zone za = zones[edges[e].A], zb = zones[edges[e].B];
            paths.Add(ResolveLinkPath(roads, seaLanes, za, zb, nodeBuffer, pathBuffer, betweenBuffer, reducedBuffer, out bool fallback));
            roadM.Add(fallback ? float.PositiveInfinity : RoadGeometry.ComputePathLength(paths[e], za.X, za.Z, zb.X, zb.Z));
            via.Add(fallback ? -1 : RoadGeometry.TownOnTheWay(zones, paths[e], za, zb));
            if (via[e] < 0) continue;
            AddEdge(edges[e].A, via[e], edges, edgeSet, uf);
            AddEdge(via[e], edges[e].B, edges, edgeSet, uf);
        }
        for (int e = 0; e < edges.Count; e++)
        {
            Zone za = zones[edges[e].A], zb = zones[edges[e].B];
            bool fallback = float.IsPositiveInfinity(roadM[e]);
            if (RoadGeometry.IsThroughRoad(edges, roadM, via, e))
            {
                // Nobody drives past a third town: it is the neighbour of both, and these two only meet by air.
                (paths[e], fallback) = (new[] { (za.X, za.Z), (zb.X, zb.Z) }, true);
            }
            if (fallback && e >= neighbours) continue; // added for its road only
            links.Add(new Link(e + 1, za.Id, zb.Id, paths[e], RoadGeometry.ComputePathLength(paths[e], za.X, za.Z, zb.X, zb.Z), 1f, fallback));
        }
    }

    private static (float X, float Z)[] ResolveLinkPath(RoadNetwork roads, RoadNetwork seaLanes, Zone za, Zone zb,
        List<Node> nodeBuffer, List<(float X, float Z)> pathBuffer, List<GlobalPosition> betweenBuffer,
        List<(float X, float Z)> reducedBuffer, out bool isSeaOrAirFallback)
    {
        var posA = new GlobalPosition(za.X, 0f, za.Z); var posB = new GlobalPosition(zb.X, 0f, zb.Z);
        float straight = MathF.Sqrt(DistSq(za.X, za.Z, zb.X, zb.Z));
        if (HasUsableNetwork(roads))
        {
            nodeBuffer.Clear(); RoadPathfinder.TryPathfind(roads, posA, posB, nodeBuffer, out RoadPathfinder.PathfindResult roadResult);
            if (roadResult == RoadPathfinder.PathfindResult.Success && nodeBuffer.Count >= 1)
            {
                BuildPolylineFromNodes(za, zb, nodeBuffer, pathBuffer, betweenBuffer, reducedBuffer);
                if (RoadGeometry.ComputePathLength(pathBuffer, za.X, za.Z, zb.X, zb.Z) <= straight * RoadDetourFactor + RoadDetourSlackM)
                { isSeaOrAirFallback = false; return pathBuffer.ToArray(); }
            }
        }
        if (HasUsableNetwork(seaLanes))
        {
            nodeBuffer.Clear(); RoadPathfinder.TryPathfind(seaLanes, posA, posB, nodeBuffer, out RoadPathfinder.PathfindResult seaResult);
            if (seaResult == RoadPathfinder.PathfindResult.Success && nodeBuffer.Count >= 1)
            { BuildPolylineFromNodes(za, zb, nodeBuffer, pathBuffer, betweenBuffer, reducedBuffer); isSeaOrAirFallback = true; return pathBuffer.ToArray(); }
        }
        // shortcut: disconnected road/sea components use Gabriel direct air/sea corridor links; upgrade when naval/air corridor routing uses terrain water/icecap masks.
        isSeaOrAirFallback = true;
        return new[] { (za.X, za.Z), (zb.X, zb.Z) };
    }

    private static bool HasUsableNetwork(RoadNetwork network) =>
        network != null && network.roads != null && network.roads.Count > 0 && network.nodes != null && network.nodes.Count > 0;

    private static void BuildPolylineFromNodes(Zone za, Zone zb, List<Node> nodes, List<(float X, float Z)> output,
        List<GlobalPosition> betweenBuffer, List<(float X, float Z)> reducedBuffer)
    {
        output.Clear(); output.Add((za.X, za.Z));
        // The same way the vehicles drive: a town is seldom at a junction, so it starts and ends somewhere along a road.
        RoadPoint from = RoadPathfinder.GetStartingRoadPoint(new GlobalPosition(za.X, 0f, za.Z), nodes);
        RoadPoint to = RoadPathfinder.GetNearestRoadPoint(new GlobalPosition(zb.X, 0f, zb.Z), nodes[nodes.Count - 1]);
        if (from.road == to.road)
        {
            betweenBuffer.Clear();
            RoadPathfinder.GetRoadFragment(betweenBuffer, from.road, from.index, to.index, out _);
            AppendSimplified(output, betweenBuffer);
        }
        else
        {
            AppendSimplified(output, RoadPathfinder.GetWaypointsToStartNode(from, nodes, false, out _));
            for (int i = 0; i + 2 < nodes.Count; i++)
                AppendSimplified(output, RoadPathfinder.GetWaypointsBetweenNodes(nodes[i], nodes[i + 1], out _));
            AppendSimplified(output, RoadPathfinder.GetWaypointsFromEndNode(to, nodes));
        }
        AppendPoint(output, zb.X, zb.Z);
        DownsampleInPlace(output, MaximumLinkWaypoints, reducedBuffer);
    }

    private static void AppendSimplified(List<(float X, float Z)> list, List<GlobalPosition> way)
    {
        for (int i = 0; i < way.Count; i++) AppendSimplified(list, way[i].x, way[i].z);
    }

    private static void AppendSimplified(List<(float X, float Z)> list, float x, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z)) return;
        if (list.Count > 0) { (float px, float pz) = list[list.Count - 1]; if (DistSq(px, pz, x, z) < WaypointSimplifyDistanceM * WaypointSimplifyDistanceM) return; }
        list.Add((x, z));
    }

    private static void AppendPoint(List<(float X, float Z)> list, float x, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z)) return;
        if (list.Count > 0) { (float px, float pz) = list[list.Count - 1]; if (DistSq(px, pz, x, z) <= 1f) { list[list.Count - 1] = (x, z); return; } }
        list.Add((x, z));
    }

    private static void DownsampleInPlace(List<(float X, float Z)> list, int maxPoints, List<(float X, float Z)> reduced)
    {
        if (list.Count <= maxPoints || maxPoints < 2) return;
        reduced.Clear();
        reduced.Add(list[0]);
        float step = (list.Count - 1f) / (maxPoints - 1f);
        for (int i = 1; i < maxPoints - 1; i++) reduced.Add(list[Math.Clamp((int)Math.Round(i * step), 1, list.Count - 2)]);
        reduced.Add(list[list.Count - 1]); list.Clear(); list.AddRange(reduced);
    }

    private static bool IsGabrielEdge(List<Zone> zones, int i, int j, Zone zi, Zone zj)
    {
        for (int k = 0; k < zones.Count; k++)
            if (k != i && k != j && (zi.X - zones[k].X) * (zj.X - zones[k].X) + (zi.Z - zones[k].Z) * (zj.Z - zones[k].Z) <= 0f) return false;
        return true;
    }

    private static void AddEdge(int i, int j, List<(int A, int B)> edges, HashSet<long> edgeSet, int[] uf)
    {
        int a = Math.Min(i, j), b = Math.Max(i, j);
        if (!edgeSet.Add(((long)a << 32) | (uint)b)) return;
        edges.Add((a, b));
        int ra = FindRoot(uf, a), rb = FindRoot(uf, b);
        if (ra != rb) uf[rb] = ra;
    }

    private static int FindRoot(int[] uf, int x) { while (uf[x] != x) { uf[x] = uf[uf[x]]; x = uf[x]; } return x; }
    private static int CountComponents(int[] uf) { int r = 0; for (int i = 0; i < uf.Length; i++) if (FindRoot(uf, i) == i) r++; return r; }
    private static bool HasNearbyCandidate(List<CandidateSite> c, float x, float z, float rSq) { for (int i = 0; i < c.Count; i++) if (DistSq(c[i].X, c[i].Z, x, z) <= rSq) return true; return false; }
    private static bool LooksLikePort(Building b, BuildingDefinition d) => ContainsPortCue(d.unitName) || ContainsPortCue(d.jsonKey) || ContainsPortCue(b.UniqueName);
    private static bool ContainsPortCue(string t) => !string.IsNullOrEmpty(t) && (t.IndexOf("port", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("harbor", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("harbour", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("dock", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("pier", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("shipyard", StringComparison.OrdinalIgnoreCase) >= 0);
    private static string BuildingLabel(Building b, BuildingDefinition d) => !string.IsNullOrWhiteSpace(d.unitName) ? MfdAirbaseFormatter.FormatRaw(d.unitName) : !string.IsNullOrWhiteSpace(b.UniqueName) ? MfdAirbaseFormatter.FormatRaw(b.UniqueName) : string.Empty;
    private static string ClipZoneName(string name, string fallback) { string v = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim(); return v.Length > 48 ? v.Substring(0, 48).Trim() : v; }
    private static float DistSq(float x0, float z0, float x1, float z1) { float dx = x1 - x0, dz = z1 - z0; return dx * dx + dz * dz; }
}
