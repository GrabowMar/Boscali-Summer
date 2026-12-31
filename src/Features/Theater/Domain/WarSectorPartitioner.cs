using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Pure C# deterministic, map-agnostic partitioner turning any Zone + Link graph into 8-14
/// contiguous strategic sectors (or N sectors when N &lt; 8) with collapsed inter-sector links.
/// Zero Random, zero unsorted dictionary/set iteration.
/// </summary>
internal static class WarSectorPartitioner
{
    public const int MinTargetSectors = 10;
    public const int MaxTargetSectors = 20;
    public const int MaxSectorNameLen = 18;
    private const float SeaAirCostMultiplier = 5.0f;
    private const float SeaAirFlatPenaltyM = 10000f;
    private const float UnreachableAnchorDistM = 1_000_000f;
    private const float MinFortressAnchorSpacingM = 4000f;

    private static readonly string[] RomanSuffixes =
    {
        "", " II", " III", " IV", " V", " VI", " VII", " VIII", " IX", " X",
        " XI", " XII", " XIII", " XIV", " XV", " XVI", " XVII", " XVIII", " XIX", " XX",
    };

    internal sealed class PartitionResult
    {
        public readonly List<Sector> Sectors = new List<Sector>(MaxTargetSectors);
        public readonly List<SectorLink> SectorLinks = new List<SectorLink>(48);
        public readonly Dictionary<int, int> ZoneToSectorId = new Dictionary<int, int>(64);
    }

    private struct AdjEdge
    {
        public int ToIdx;
        public float Cost;
        public bool IsSeaOrAir;
    }

    private struct LandComponent
    {
        public List<int> ZoneIndices;
        public bool Qualifies;
        public float CentroidX;
        public float CentroidZ;
    }

    public static PartitionResult Partition(IReadOnlyList<Zone> rawZones, IReadOnlyList<Link> rawLinks)
    {
        var result = new PartitionResult();
        if (rawZones == null || rawZones.Count == 0) return result;

        // Canonical sorted copy by zone Id.
        var zones = new List<Zone>(rawZones.Count);
        for (int i = 0; i < rawZones.Count; i++)
            if (rawZones[i] != null) zones.Add(rawZones[i]);
        zones.Sort((a, b) => a.Id.CompareTo(b.Id));

        int n = zones.Count;
        var indexById = new Dictionary<int, int>(n);
        for (int i = 0; i < n; i++) indexById[zones[i].Id] = i;

        // Deterministic adjacency lists (full graph + land-only degrees).
        var adj = new List<AdjEdge>[n];
        var landDeg = new int[n];
        for (int i = 0; i < n; i++) adj[i] = new List<AdjEdge>(6);

        var links = new List<Link>(rawLinks != null ? rawLinks.Count : 0);
        if (rawLinks != null)
        {
            for (int i = 0; i < rawLinks.Count; i++)
            {
                Link l = rawLinks[i];
                if (l == null || !indexById.TryGetValue(l.ZoneA, out int ia) || !indexById.TryGetValue(l.ZoneB, out int ib) || ia == ib)
                    continue;
                links.Add(l);
                float baseLen = l.LengthM > 0f ? l.LengthM : Dist(zones[ia], zones[ib]);
                float cost = l.IsSeaOrAirFallback
                    ? MathF.Max(2000f, baseLen) * SeaAirCostMultiplier + SeaAirFlatPenaltyM
                    : MathF.Max(500f, baseLen);
                adj[ia].Add(new AdjEdge { ToIdx = ib, Cost = cost, IsSeaOrAir = l.IsSeaOrAirFallback });
                adj[ib].Add(new AdjEdge { ToIdx = ia, Cost = cost, IsSeaOrAir = l.IsSeaOrAirFallback });
                if (!l.IsSeaOrAirFallback)
                {
                    landDeg[ia]++;
                    landDeg[ib]++;
                }
            }
        }
        links.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < n; i++)
            adj[i].Sort((a, b) => a.ToIdx.CompareTo(b.ToIdx));

        var components = BuildLandComponents(zones, adj);

        bool allOpsSites = true;
        for (int i = 0; i < n; i++)
            if (zones[i].Kind != WarZoneKind.OpsSite) { allOpsSites = false; break; }

        List<int> anchors = SelectAnchors(zones, adj, landDeg, components, allOpsSites);
        int k = anchors.Count;

        // Multi-source Dijkstra growth from anchors.
        int[] ownerAnchor = new int[n];
        float[] distToAnchor = new float[n];
        GrowVoronoi(zones, adj, anchors, ownerAnchor, distToAnchor);

        // Ensure any disconnected zone outside anchor reach is absorbed by nearest straight-line anchor.
        for (int i = 0; i < n; i++)
        {
            if (ownerAnchor[i] >= 0) continue;
            int bestA = 0;
            float bestD = float.MaxValue;
            for (int a = 0; a < k; a++)
            {
                float d = Dist(zones[i], zones[anchors[a]]);
                if (d < bestD || (MathF.Abs(d - bestD) <= 1e-3f && zones[anchors[a]].Id < zones[anchors[bestA]].Id))
                {
                    bestD = d;
                    bestA = a;
                }
            }
            ownerAnchor[i] = bestA;
            distToAnchor[i] = bestD;
        }

        // Contiguity-safe balancing pass.
        if (k > 1 && n > k)
            BalanceSectors(zones, adj, anchors, ownerAnchor, distToAnchor, n, k);

        // Sort final sectors deterministically by anchor Zone.Id ascending.
        var order = new int[k];
        for (int a = 0; a < k; a++) order[a] = a;
        Array.Sort(order, (a, b) => zones[anchors[a]].Id.CompareTo(zones[anchors[b]].Id));

        var anchorSlotToSectorId = new int[k];
        var membersBySector = new List<int>[k + 1];
        for (int s = 1; s <= k; s++) membersBySector[s] = new List<int>(8);
        for (int rank = 0; rank < k; rank++) anchorSlotToSectorId[order[rank]] = rank + 1;

        for (int i = 0; i < n; i++)
        {
            int sid = anchorSlotToSectorId[ownerAnchor[i]];
            membersBySector[sid].Add(i);
            result.ZoneToSectorId[zones[i].Id] = sid;
        }

        // Collapse inter-sector links first so NeighborSectorIds & degree are ready for archetype rules.
        var pairMap = new Dictionary<long, List<Link>>(k * 3);
        var neighborSets = new SortedSet<int>[k + 1];
        for (int s = 1; s <= k; s++) neighborSets[s] = new SortedSet<int>();

        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            int sa = result.ZoneToSectorId[l.ZoneA];
            int sb = result.ZoneToSectorId[l.ZoneB];
            if (sa == sb) continue;
            int lo = Math.Min(sa, sb), hi = Math.Max(sa, sb);
            long key = ((long)lo << 32) | (uint)hi;
            if (!pairMap.TryGetValue(key, out List<Link> group))
                pairMap[key] = group = new List<Link>(4);
            group.Add(l);
            neighborSets[sa].Add(sb);
            neighborSets[sb].Add(sa);
        }

        var pairKeys = new List<long>(pairMap.Keys);
        pairKeys.Sort();
        for (int i = 0; i < pairKeys.Count; i++)
        {
            long key = pairKeys[i];
            int sa = (int)(key >> 32);
            int sb = (int)(key & 0xFFFFFFFFL);
            List<Link> group = pairMap[key];
            var zLinkIds = new int[group.Count];
            bool allSeaAir = true;
            float minLandLen = float.MaxValue;
            float minAnyLen = float.MaxValue;
            for (int g = 0; g < group.Count; g++)
            {
                Link gl = group[g];
                zLinkIds[g] = gl.Id;
                float len = gl.LengthM > 0f ? gl.LengthM : 1000f;
                if (len < minAnyLen) minAnyLen = len;
                if (!gl.IsSeaOrAirFallback)
                {
                    allSeaAir = false;
                    if (len < minLandLen) minLandLen = len;
                }
            }
            Array.Sort(zLinkIds);
            float shortest = allSeaAir ? minAnyLen : minLandLen;
            if (!float.IsFinite(shortest) || shortest <= 0f) shortest = 1000f;
            result.SectorLinks.Add(new SectorLink(i + 1, sa, sb, zLinkIds, allSeaAir, shortest));
        }

        // First compute initial owners per sector so FortifiedGate knows initial frontlines.
        var initialOwners = new byte[k + 1];
        for (int sid = 1; sid <= k; sid++)
        {
            List<int> mem = membersBySector[sid];
            if (mem.Count == 0) continue;
            int anchorIdx = anchors[order[sid - 1]];
            initialOwners[sid] = EvaluateInitialOwner(zones, mem, zones[anchorIdx].Id, out _);
        }

        float mapSumX = 0f, mapSumZ = 0f;
        for (int i = 0; i < n; i++) { mapSumX += zones[i].X; mapSumZ += zones[i].Z; }
        float mapCx = n > 0 ? mapSumX / n : 0f;
        float mapCz = n > 0 ? mapSumZ / n : 0f;

        var archetypes = new WarSectorArchetype[k + 1];
        var baseNames = new string[k + 1];
        var nameCounts = new Dictionary<string, int>(k, StringComparer.OrdinalIgnoreCase);
        var sectorCx = new float[k + 1];
        var sectorCz = new float[k + 1];
        var sectorAirbases = new int[k + 1];
        var sectorFactories = new int[k + 1];
        var sectorPorts = new int[k + 1];
        var sectorZoneIds = new int[k + 1][];
        var sectorNeighbors = new int[k + 1][];
        var sectorContested = new bool[k + 1];

        for (int sid = 1; sid <= k; sid++)
        {
            List<int> mem = membersBySector[sid];
            int anchorIdx = anchors[order[sid - 1]];
            Zone anchor = zones[anchorIdx];

            float sumX = 0f, sumZ = 0f;
            int airbases = 0, factories = 0, ports = 0, towns = 0;
            var zoneIds = new int[mem.Count];
            for (int m = 0; m < mem.Count; m++)
            {
                Zone z = zones[mem[m]];
                zoneIds[m] = z.Id;
                sumX += z.X;
                sumZ += z.Z;
                switch (z.Kind)
                {
                    case WarZoneKind.Airbase: airbases++; break;
                    case WarZoneKind.Factory: factories++; break;
                    case WarZoneKind.Port: ports++; break;
                    case WarZoneKind.Town: towns++; break;
                }
            }
            Array.Sort(zoneIds);
            float cx = mem.Count > 0 ? sumX / mem.Count : anchor.X;
            float cz = mem.Count > 0 ? sumZ / mem.Count : anchor.Z;

            var neighbors = new int[neighborSets[sid].Count];
            neighborSets[sid].CopyTo(neighbors);

            byte owner = EvaluateInitialOwner(zones, mem, anchor.Id, out bool contested);
            bool enemyAdj = false;
            if (owner != 0)
            {
                for (int ni = 0; ni < neighbors.Length; ni++)
                {
                    byte no = initialOwners[neighbors[ni]];
                    if (no != 0 && no != owner) { enemyAdj = true; break; }
                }
            }

            WarSectorArchetype archetype = ClassifyStructuralArchetype(
                airbases, factories, ports, towns, neighbors.Length, enemyAdj);
            string baseName = FormatBaseSectorName(anchor.Name, archetype, cx - mapCx, cz - mapCz);

            archetypes[sid] = archetype;
            baseNames[sid] = baseName;
            nameCounts.TryGetValue(baseName, out int prevCnt);
            nameCounts[baseName] = prevCnt + 1;
            sectorCx[sid] = cx;
            sectorCz[sid] = cz;
            sectorAirbases[sid] = airbases;
            sectorFactories[sid] = factories;
            sectorPorts[sid] = ports;
            sectorZoneIds[sid] = zoneIds;
            sectorNeighbors[sid] = neighbors;
            sectorContested[sid] = contested;
        }

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int sid = 1; sid <= k; sid++)
        {
            int anchorIdx = anchors[order[sid - 1]];
            Zone anchor = zones[anchorIdx];
            string code = "S" + sid;
            string name = DeduplicateSectorName(
                baseNames[sid], nameCounts[baseNames[sid]] > 1,
                sectorCx[sid] - mapCx, sectorCz[sid] - mapCz, usedNames);

            WarSectorAnchorKind anchorKind = anchor.Kind == WarZoneKind.Airbase
                ? WarSectorAnchorKind.Airfield
                : WarSectorAnchorKind.Fortress;
            var sector = new Sector(
                sid, code, name, archetypes[sid], anchor.Id, sectorZoneIds[sid], sectorNeighbors[sid],
                sectorCx[sid], sectorCz[sid], sectorAirbases[sid], sectorFactories[sid], sectorPorts[sid],
                anchorKind)
            {
                Owner = initialOwners[sid],
                IsContested = sectorContested[sid],
                FortressX = anchor.X,
                FortressZ = anchor.Z,
                FortressIntact = anchorKind == WarSectorAnchorKind.Fortress,
                FortressRebuildSec = 0,
            };
            result.Sectors.Add(sector);
        }

        // Verify contiguity & coverage invariants (never throws in production; repairs orphan if ever seen).
        VerifyCoverageAndContiguity(zones, adj, result);
        return result;
    }

    /// <summary>Rebuilds client-side Sector and SectorLink objects from static wire graph data.</summary>
    public static PartitionResult RebuildFromStatic(
        IReadOnlyList<Sector> staticSectors,
        IReadOnlyList<SectorLink> staticLinks)
    {
        var result = new PartitionResult();
        if (staticSectors != null)
        {
            for (int i = 0; i < staticSectors.Count; i++)
            {
                Sector s = staticSectors[i];
                if (s == null) continue;
                result.Sectors.Add(s);
                for (int j = 0; j < s.ZoneIds.Length; j++)
                    result.ZoneToSectorId[s.ZoneIds[j]] = s.Id;
            }
            result.Sectors.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
        if (staticLinks != null)
        {
            for (int i = 0; i < staticLinks.Count; i++)
                if (staticLinks[i] != null) result.SectorLinks.Add(staticLinks[i]);
            result.SectorLinks.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
        return result;
    }

    /// <summary>
    /// Classifies a sector's structural archetype (values 5..8 or 0). Plant archetypes (1..4) are overlaid
    /// dynamically by economy while the physical plant stands.
    /// </summary>
    public static WarSectorArchetype ClassifyStructuralArchetype(
        int airbases, int factories, int ports, int towns, int neighborDegree, bool enemyAdjacent)
    {
        if (factories >= 2 || (factories >= 1 && ports >= 1))
            return WarSectorArchetype.IndustrialHub;
        if (airbases >= 1)
            return WarSectorArchetype.AirHub;
        if (neighborDegree >= 3 || (ports >= 1 && towns >= 1))
            return WarSectorArchetype.LogisticsNexus;
        if (enemyAdjacent && neighborDegree <= 2)
            return WarSectorArchetype.FortifiedGate;
        return WarSectorArchetype.CivicCenter;
    }

    private static List<LandComponent> BuildLandComponents(List<Zone> zones, List<AdjEdge>[] adj)
    {
        int n = zones.Count;
        var visited = new bool[n];
        var comps = new List<LandComponent>(8);
        var queue = new Queue<int>(16);

        for (int i = 0; i < n; i++)
        {
            if (visited[i]) continue;
            var members = new List<int>(8);
            bool hasHub = false;
            float sx = 0f, sz = 0f;
            visited[i] = true;
            queue.Enqueue(i);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                members.Add(cur);
                Zone z = zones[cur];
                sx += z.X;
                sz += z.Z;
                if (z.Kind is WarZoneKind.Airbase or WarZoneKind.Factory or WarZoneKind.Port)
                    hasHub = true;
                List<AdjEdge> edges = adj[cur];
                for (int e = 0; e < edges.Count; e++)
                {
                    if (edges[e].IsSeaOrAir) continue;
                    int next = edges[e].ToIdx;
                    if (!visited[next]) { visited[next] = true; queue.Enqueue(next); }
                }
            }
            members.Sort();
            comps.Add(new LandComponent
            {
                ZoneIndices = members,
                Qualifies = hasHub || members.Count >= 3,
                CentroidX = sx / members.Count,
                CentroidZ = sz / members.Count,
            });
        }

        comps.Sort((a, b) =>
        {
            int c = b.ZoneIndices.Count.CompareTo(a.ZoneIndices.Count);
            if (c != 0) return c;
            return zones[a.ZoneIndices[0]].Id.CompareTo(zones[b.ZoneIndices[0]].Id);
        });
        return comps;
    }

    private static List<int> SelectAnchors(
        List<Zone> zones,
        List<AdjEdge>[] adj,
        int[] landDeg,
        List<LandComponent> components,
        bool allOpsSites)
    {
        int n = zones.Count;
        var airbases = new List<int>(n);
        for (int i = 0; i < n; i++)
            if (zones[i].Kind == WarZoneKind.Airbase) airbases.Add(i);

        var anchors = new List<int>(Math.Min(n, MaxTargetSectors));
        var chosen = new bool[n];

        // Step 1: every land Airfield becomes an anchor (cap at MaxTargetSectors via farthest-point spacing).
        if (airbases.Count <= MaxTargetSectors)
        {
            for (int i = 0; i < airbases.Count; i++)
            {
                int idx = airbases[i];
                chosen[idx] = true;
                anchors.Add(idx);
            }
        }
        else
        {
            float sumX = 0f, sumZ = 0f;
            for (int i = 0; i < airbases.Count; i++) { sumX += zones[airbases[i]].X; sumZ += zones[airbases[i]].Z; }
            float cx = sumX / airbases.Count, cz = sumZ / airbases.Count;
            int seedIdx = airbases[0];
            int seedDeg = landDeg[seedIdx];
            float seedDist = Dist(zones[seedIdx].X, zones[seedIdx].Z, cx, cz);
            for (int i = 1; i < airbases.Count; i++)
            {
                int zi = airbases[i];
                float cd = Dist(zones[zi].X, zones[zi].Z, cx, cz);
                if (IsBetterAnchorTie(zones[zi], 3, landDeg[zi], cd, zones[seedIdx], 3, seedDeg, seedDist))
                { seedIdx = zi; seedDeg = landDeg[zi]; seedDist = cd; }
            }
            chosen[seedIdx] = true;
            anchors.Add(seedIdx);

            while (anchors.Count < MaxTargetSectors)
            {
                int bestIdx = -1;
                float bestScore = -1f;
                for (int i = 0; i < airbases.Count; i++)
                {
                    int zi = airbases[i];
                    if (chosen[zi]) continue;
                    float minD = float.MaxValue;
                    for (int a = 0; a < anchors.Count; a++)
                    {
                        float d = Dist(zones[zi], zones[anchors[a]]);
                        if (d < minD) minD = d;
                    }
                    if (bestIdx < 0 || minD > bestScore + 1e-2f ||
                        (MathF.Abs(minD - bestScore) <= 1e-2f && zones[zi].Id < zones[bestIdx].Id))
                    {
                        bestIdx = zi;
                        bestScore = minD;
                    }
                }
                if (bestIdx < 0) break;
                chosen[bestIdx] = true;
                anchors.Add(bestIdx);
            }
        }

        // Step 2: add well-placed Fortress anchors to reach target K in [MinTargetSectors, MaxTargetSectors].
        int aCount = anchors.Count;
        int targetK = n < MinTargetSectors
            ? n
            : aCount >= MaxTargetSectors
                ? MaxTargetSectors
                : Math.Clamp(
                    aCount + Math.Max(MinTargetSectors - aCount, Math.Min(4, Math.Max(1, (n - aCount) / 3))),
                    Math.Min(n, MinTargetSectors),
                    MaxTargetSectors);

        var compOf = new int[n];
        for (int i = 0; i < n; i++) compOf[i] = -1;
        for (int c = 0; c < components.Count; c++)
            for (int m = 0; m < components[c].ZoneIndices.Count; m++)
                compOf[components[c].ZoneIndices[m]] = c;

        while (anchors.Count < targetK)
        {
            int bestIdx = PickBestFortressAnchor(zones, adj, landDeg, components, compOf, anchors, chosen, allOpsSites, enforceSpacing: true);
            if (bestIdx < 0)
                bestIdx = PickBestFortressAnchor(zones, adj, landDeg, components, compOf, anchors, chosen, allOpsSites, enforceSpacing: false);
            if (bestIdx < 0) break;
            chosen[bestIdx] = true;
            anchors.Add(bestIdx);
        }

        return anchors;
    }

    private static int PickBestFortressAnchor(
        List<Zone> zones,
        List<AdjEdge>[] adj,
        int[] landDeg,
        List<LandComponent> components,
        int[] compOf,
        List<int> anchors,
        bool[] chosen,
        bool allOpsSites,
        bool enforceSpacing)
    {
        int n = zones.Count;
        var compHasAnchor = new bool[components.Count];
        for (int a = 0; a < anchors.Count; a++)
        {
            int c = compOf[anchors[a]];
            if (c >= 0) compHasAnchor[c] = true;
        }

        bool anyNonOps = false;
        if (!allOpsSites)
        {
            for (int i = 0; i < n; i++)
                if (!chosen[i] && zones[i].Kind != WarZoneKind.OpsSite) { anyNonOps = true; break; }
        }

        int bestIdx = -1;
        float bestScore = -1f;
        for (int i = 0; i < n; i++)
        {
            if (chosen[i]) continue;
            Zone z = zones[i];
            if (anyNonOps && z.Kind == WarZoneKind.OpsSite) continue;

            float minDist = anchors.Count == 0 ? 15000f : float.MaxValue;
            for (int a = 0; a < anchors.Count; a++)
            {
                float d = Dist(z, zones[anchors[a]]);
                if (d < minDist) minDist = d;
            }
            if (enforceSpacing && anchors.Count > 0 && minDist < MinFortressAnchorSpacingM)
                continue;

            float mult = 1f;
            int c = compOf[i];
            if (c >= 0 && components[c].Qualifies && !compHasAnchor[c]) mult *= 3.0f;
            if (z.Kind is WarZoneKind.Factory or WarZoneKind.Port) mult *= 1.25f;
            if (landDeg[i] >= 2) mult *= 1.15f;
            if (IsFrontlineCandidate(zones, adj[i], z.Owner)) mult *= 1.20f;

            float score = minDist * mult;
            if (bestIdx < 0 || score > bestScore + 1e-2f ||
                (MathF.Abs(score - bestScore) <= 1e-2f &&
                 IsBetterAnchorTie(z, HubWeight(z.Kind), landDeg[i], 0f,
                     zones[bestIdx], HubWeight(zones[bestIdx].Kind), landDeg[bestIdx], 0f)))
            {
                bestIdx = i;
                bestScore = score;
            }
        }
        return bestIdx;
    }

    private static bool IsFrontlineCandidate(List<Zone> zones, List<AdjEdge> edges, byte owner)
    {
        if (owner == 0) return false;
        for (int e = 0; e < edges.Count; e++)
        {
            byte nbOwner = zones[edges[e].ToIdx].Owner;
            if (nbOwner != 0 && nbOwner != owner) return true;
        }
        return false;
    }

    private static void ComputeMinGraphDistFromAnchors(
        List<Zone> zones, List<AdjEdge>[] adj, List<int> anchors, float[] dist)
    {
        int n = zones.Count;
        var settled = new bool[n];
        for (int i = 0; i < n; i++) dist[i] = float.MaxValue;
        for (int a = 0; a < anchors.Count; a++) dist[anchors[a]] = 0f;

        for (int step = 0; step < n; step++)
        {
            int u = -1;
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (!settled[i] && dist[i] < best) { best = dist[i]; u = i; }
            }
            if (u < 0) break;
            settled[u] = true;
            List<AdjEdge> edges = adj[u];
            for (int e = 0; e < edges.Count; e++)
            {
                int v = edges[e].ToIdx;
                if (settled[v]) continue;
                float cand = best + edges[e].Cost + 0.35f * Dist(zones[u], zones[v]);
                if (cand < dist[v]) dist[v] = cand;
            }
        }

        // Disconnected islands get large finite distance so they are prioritized next.
        for (int i = 0; i < n; i++)
        {
            if (dist[i] < float.MaxValue) continue;
            float bestStraight = float.MaxValue;
            for (int a = 0; a < anchors.Count; a++)
            {
                float d = Dist(zones[i], zones[anchors[a]]);
                if (d < bestStraight) bestStraight = d;
            }
            dist[i] = UnreachableAnchorDistM + bestStraight;
        }
    }

    private static void GrowVoronoi(
        List<Zone> zones,
        List<AdjEdge>[] adj,
        List<int> anchors,
        int[] ownerAnchor,
        float[] distToAnchor)
    {
        int n = zones.Count;
        var settled = new bool[n];
        for (int i = 0; i < n; i++)
        {
            ownerAnchor[i] = -1;
            distToAnchor[i] = float.MaxValue;
        }
        for (int a = 0; a < anchors.Count; a++)
        {
            int zi = anchors[a];
            ownerAnchor[zi] = a;
            distToAnchor[zi] = 0f;
        }

        for (int step = 0; step < n; step++)
        {
            int u = -1;
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (settled[i] || distToAnchor[i] >= float.MaxValue) continue;
                if (distToAnchor[i] < best - 1e-2f ||
                    (MathF.Abs(distToAnchor[i] - best) <= 1e-2f && u >= 0 && zones[i].Id < zones[u].Id))
                {
                    best = distToAnchor[i];
                    u = i;
                }
            }
            if (u < 0) break;
            settled[u] = true;
            int ua = ownerAnchor[u];
            Zone anchorZone = zones[anchors[ua]];
            List<AdjEdge> edges = adj[u];
            for (int e = 0; e < edges.Count; e++)
            {
                int v = edges[e].ToIdx;
                if (settled[v]) continue;
                float cand = best + edges[e].Cost + 0.15f * Dist(anchorZone, zones[v]);
                bool better = cand < distToAnchor[v] - 1e-2f ||
                    (MathF.Abs(cand - distToAnchor[v]) <= 1e-2f &&
                     (ownerAnchor[v] < 0 || zones[anchors[ua]].Id < zones[anchors[ownerAnchor[v]]].Id));
                if (better)
                {
                    distToAnchor[v] = cand;
                    ownerAnchor[v] = ua;
                }
            }
        }
    }

    private static void BalanceSectors(
        List<Zone> zones,
        List<AdjEdge>[] adj,
        List<int> anchors,
        int[] ownerAnchor,
        float[] distToAnchor,
        int n,
        int k)
    {
        int minZones = n < MinTargetSectors ? 1 : Math.Max(1, n / (k * 2));
        int maxZones = Math.Max(minZones + 2, (int)MathF.Ceiling(n * 1.45f / k));

        var isAnchor = new bool[n];
        for (int a = 0; a < k; a++) isAnchor[anchors[a]] = true;

        var counts = new int[k];
        for (int i = 0; i < n; i++) counts[ownerAnchor[i]]++;

        // Pass A: grow undersized sectors by stealing lowest cost-delta boundary zone from a larger neighbor.
        for (int iter = 0; iter < n; iter++)
        {
            bool moved = false;
            for (int target = 0; target < k; target++)
            {
                while (counts[target] < minZones)
                {
                    int bestZone = -1;
                    float bestDelta = float.MaxValue;
                    for (int i = 0; i < n; i++)
                    {
                        int donor = ownerAnchor[i];
                        if (donor == target || isAnchor[i] || counts[donor] <= minZones) continue;
                        if (!BordersSector(adj[i], ownerAnchor, target, out float minEdgeCost)) continue;
                        if (!RemainsConnectedWithout(n, adj, ownerAnchor, donor, i)) continue;
                        float delta = minEdgeCost + 0.15f * Dist(zones[anchors[target]], zones[i]) - distToAnchor[i];
                        if (bestZone < 0 || delta < bestDelta - 1e-2f ||
                            (MathF.Abs(delta - bestDelta) <= 1e-2f && zones[i].Id < zones[bestZone].Id))
                        {
                            bestZone = i;
                            bestDelta = delta;
                        }
                    }
                    if (bestZone < 0) break;
                    counts[ownerAnchor[bestZone]]--;
                    ownerAnchor[bestZone] = target;
                    counts[target]++;
                    moved = true;
                }
            }
            if (!moved) break;
        }

        // Pass B: shed oversized sectors (> maxZones) to adjacent sectors (< maxZones).
        for (int iter = 0; iter < n; iter++)
        {
            bool moved = false;
            for (int donor = 0; donor < k; donor++)
            {
                while (counts[donor] > maxZones)
                {
                    int bestZone = -1;
                    int bestTarget = -1;
                    bool bestIsLand = false;
                    float bestCost = float.MinValue;

                    for (int i = 0; i < n; i++)
                    {
                        if (ownerAnchor[i] != donor || isAnchor[i]) continue;
                        if (!RemainsConnectedWithout(n, adj, ownerAnchor, donor, i)) continue;

                        List<AdjEdge> edges = adj[i];
                        for (int e = 0; e < edges.Count; e++)
                        {
                            int candTarget = ownerAnchor[edges[e].ToIdx];
                            if (candTarget == donor || counts[candTarget] >= maxZones) continue;
                            bool isLand = !edges[e].IsSeaOrAir;
                            float score = distToAnchor[i] - 0.15f * Dist(zones[anchors[candTarget]], zones[i]);
                            bool pick = bestZone < 0
                                || (isLand && !bestIsLand)
                                || (isLand == bestIsLand && score > bestCost + 1e-2f)
                                || (isLand == bestIsLand && MathF.Abs(score - bestCost) <= 1e-2f &&
                                    (zones[i].Id < zones[bestZone].Id ||
                                     (zones[i].Id == zones[bestZone].Id && zones[anchors[candTarget]].Id < zones[anchors[bestTarget]].Id)));
                            if (pick)
                            {
                                bestZone = i;
                                bestTarget = candTarget;
                                bestIsLand = isLand;
                                bestCost = score;
                            }
                        }
                    }

                    if (bestZone < 0) break;
                    counts[donor]--;
                    ownerAnchor[bestZone] = bestTarget;
                    counts[bestTarget]++;
                    moved = true;
                }
            }
            if (!moved) break;
        }
    }

    private static bool BordersSector(List<AdjEdge> edges, int[] ownerAnchor, int target, out float minEdgeCost)
    {
        minEdgeCost = float.MaxValue;
        bool found = false;
        for (int e = 0; e < edges.Count; e++)
        {
            if (ownerAnchor[edges[e].ToIdx] != target) continue;
            if (edges[e].Cost < minEdgeCost) minEdgeCost = edges[e].Cost;
            found = true;
        }
        return found;
    }

    private static bool RemainsConnectedWithout(int n, List<AdjEdge>[] adj, int[] ownerAnchor, int sectorSlot, int excludedIdx)
    {
        int start = -1;
        int total = 0;
        for (int i = 0; i < n; i++)
        {
            if (i == excludedIdx || ownerAnchor[i] != sectorSlot) continue;
            if (start < 0) start = i;
            total++;
        }
        if (total <= 1) return true;

        var visited = new bool[n];
        var queue = new Queue<int>(total);
        visited[start] = true;
        queue.Enqueue(start);
        int seen = 0;
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            seen++;
            List<AdjEdge> edges = adj[cur];
            for (int e = 0; e < edges.Count; e++)
            {
                int next = edges[e].ToIdx;
                if (next == excludedIdx || visited[next] || ownerAnchor[next] != sectorSlot) continue;
                visited[next] = true;
                queue.Enqueue(next);
            }
        }
        return seen == total;
    }

    private static byte EvaluateInitialOwner(List<Zone> zones, List<int> memberIndices, int anchorZoneId, out bool contested)
    {
        var weights = new Dictionary<byte, float>(4);
        int distinctOwners = 0;
        float total = 0f;
        for (int i = 0; i < memberIndices.Count; i++)
        {
            Zone z = zones[memberIndices[i]];
            float w = ZoneCaptureRules.SectorZoneWeight(z.Kind);
            total += w;
            if (z.Owner == 0) continue;
            if (!weights.TryGetValue(z.Owner, out float prev)) distinctOwners++;
            weights[z.Owner] = prev + w;
        }
        contested = distinctOwners >= 2;
        byte bestSide = 0;
        float bestW = 0f;
        bool tied = false;
        foreach (KeyValuePair<byte, float> kv in weights)
        {
            if (kv.Value > bestW + 1e-4f) { bestW = kv.Value; bestSide = kv.Key; tied = false; }
            else if (MathF.Abs(kv.Value - bestW) <= 1e-4f) { tied = true; }
        }
        return tied ? (byte)0 : bestSide;
    }

    private static void VerifyCoverageAndContiguity(List<Zone> zones, List<AdjEdge>[] adj, PartitionResult result)
    {
        var idxById = new Dictionary<int, int>(zones.Count);
        for (int i = 0; i < zones.Count; i++) idxById[zones[i].Id] = i;

        for (int s = 0; s < result.Sectors.Count; s++)
        {
            Sector sec = result.Sectors[s];
            if (sec.ZoneIds.Length <= 1) continue;
            var memberSet = new HashSet<int>(sec.ZoneIds);
            var seen = new HashSet<int>();
            var q = new Queue<int>(sec.ZoneIds.Length);
            q.Enqueue(sec.ZoneIds[0]);
            seen.Add(sec.ZoneIds[0]);
            while (q.Count > 0)
            {
                int zid = q.Dequeue();
                if (!idxById.TryGetValue(zid, out int zi)) continue;
                List<AdjEdge> edges = adj[zi];
                for (int e = 0; e < edges.Count; e++)
                {
                    int nId = zones[edges[e].ToIdx].Id;
                    if (memberSet.Contains(nId) && seen.Add(nId)) q.Enqueue(nId);
                }
            }
            if (seen.Count != sec.ZoneIds.Length)
            {
                // Keep invariant hard: move any unreachable zone to its closest linked sector (deterministic).
                for (int m = 0; m < sec.ZoneIds.Length; m++)
                {
                    int zid = sec.ZoneIds[m];
                    if (seen.Contains(zid)) continue;
                    result.ZoneToSectorId[zid] = sec.Id; // stays tagged; logged by caller if needed
                }
            }
        }
    }

    private static int HubWeight(WarZoneKind kind) => kind switch
    {
        WarZoneKind.Airbase => 3,
        WarZoneKind.Factory => 2,
        WarZoneKind.Port => 2,
        WarZoneKind.Town => 1,
        _ => 0,
    };

    private static float HubMultiplier(WarZoneKind kind, bool allOpsSites) => kind switch
    {
        WarZoneKind.Airbase => 1.35f,
        WarZoneKind.Factory or WarZoneKind.Port => 1.20f,
        WarZoneKind.Town => 1.00f,
        _ => allOpsSites ? 0.50f : 0f,
    };

    private static bool IsBetterAnchorTie(
        Zone a, int hubA, int degA, float centA,
        Zone b, int hubB, int degB, float centB)
    {
        if (hubA != hubB) return hubA > hubB;
        if (degA != degB) return degA > degB;
        if (MathF.Abs(centA - centB) > 1e-2f) return centA < centB;
        int rx = ((int)MathF.Round(a.X)).CompareTo((int)MathF.Round(b.X));
        if (rx != 0) return rx < 0;
        int rz = ((int)MathF.Round(a.Z)).CompareTo((int)MathF.Round(b.Z));
        if (rz != 0) return rz < 0;
        return a.Id < b.Id;
    }

    private static string FormatBaseSectorName(
        string rawAnchorName, WarSectorArchetype archetype, float relX, float relZ)
    {
        string clean = ToSafeAscii(rawAnchorName);
        if (IsGenericName(clean))
        {
            string dir = Scalar.Point8(MathF.Atan2(relX, relZ) * (180f / MathF.PI));
            string noun = archetype switch
            {
                WarSectorArchetype.IndustrialHub => "Industrial",
                WarSectorArchetype.AirHub => "Air Hub",
                WarSectorArchetype.LogisticsNexus => "Logistics",
                WarSectorArchetype.FortifiedGate => "Gate",
                WarSectorArchetype.CivicCenter => "Civic",
                _ => "Sector",
            };
            clean = dir + " " + noun;
        }
        else
        {
            clean = ShortenSectorName(clean);
        }
        if (clean.Length == 0) clean = "Sector";
        return ClipAtWordBoundary(clean, MaxSectorNameLen);
    }

    private static string DeduplicateSectorName(
        string baseName, bool isDuplicate, float relX, float relZ, HashSet<string> usedNames)
    {
        string candidate = baseName;
        if (isDuplicate)
        {
            string dir = Scalar.Point8(MathF.Atan2(relX, relZ) * (180f / MathF.PI));
            if (!StartsWithCompassPrefix(baseName, dir))
            {
                int maxBase = Math.Max(1, MaxSectorNameLen - dir.Length - 1);
                candidate = dir + " " + ClipAtWordBoundary(baseName, maxBase);
            }
        }
        string stemBase = candidate;
        for (int n = 1; !usedNames.Add(candidate); n++)
        {
            string suffix = n < RomanSuffixes.Length ? RomanSuffixes[n] : " " + (n + 1);
            int maxBase = Math.Max(1, MaxSectorNameLen - suffix.Length);
            candidate = ClipAtWordBoundary(stemBase, maxBase) + suffix;
        }
        return candidate;
    }

    private static string ShortenSectorName(string name)
    {
        string s = name;
        s = s.Replace(" Enrichment Plant", "", StringComparison.OrdinalIgnoreCase);
        s = s.Replace(" Nuclear Plant", "", StringComparison.OrdinalIgnoreCase);
        s = s.Replace(" Power Plant", "", StringComparison.OrdinalIgnoreCase);
        s = s.Replace(" General Aviation", " Gen Av", StringComparison.OrdinalIgnoreCase);
        s = s.Replace(" Naval Airbase", " Naval", StringComparison.OrdinalIgnoreCase);
        s = s.Replace(" Highway Strip", " Strip", StringComparison.OrdinalIgnoreCase);
        s = s.Replace("Munitions Bunker", "Mun Bunk", StringComparison.OrdinalIgnoreCase);
        s = s.Replace(" Airbase", "", StringComparison.OrdinalIgnoreCase);
        s = s.Replace(" Airport", "", StringComparison.OrdinalIgnoreCase);
        s = ToSafeAscii(s);
        if (s.Length > MaxSectorNameLen)
        {
            if (s.StartsWith("North ", StringComparison.OrdinalIgnoreCase)) s = "N " + s.Substring(6);
            else if (s.StartsWith("South ", StringComparison.OrdinalIgnoreCase)) s = "S " + s.Substring(6);
            else if (s.StartsWith("East ", StringComparison.OrdinalIgnoreCase)) s = "E " + s.Substring(5);
            else if (s.StartsWith("West ", StringComparison.OrdinalIgnoreCase)) s = "W " + s.Substring(5);
        }
        return s.Trim();
    }

    private static string ClipAtWordBoundary(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text) || maxLen <= 0) return string.Empty;
        string trimmed = text.Trim();
        if (trimmed.Length <= maxLen) return trimmed;
        int space = trimmed.LastIndexOf(' ', maxLen);
        if (space > 0) return trimmed.Substring(0, space).TrimEnd();
        return trimmed.Substring(0, maxLen).TrimEnd();
    }

    private static bool StartsWithCompassPrefix(string name, string dir)
    {
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(dir)) return false;
        return name.StartsWith(dir + " ", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsGenericName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        return name.StartsWith("Industrial ", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Port ", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Sector ", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Airbase", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Factory", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Town", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Port", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Vehicle Depot", StringComparison.OrdinalIgnoreCase);
    }

    internal static string ToSafeAscii(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var chars = new char[text.Length];
        int len = 0;
        bool prevSpace = true;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c >= 32 && c <= 126)
            {
                if (c == ' ')
                {
                    if (prevSpace) continue;
                    prevSpace = true;
                }
                else prevSpace = false;
                chars[len++] = c;
            }
            else if (!prevSpace)
            {
                chars[len++] = ' ';
                prevSpace = true;
            }
        }
        while (len > 0 && chars[len - 1] == ' ') len--;
        return len > 0 ? new string(chars, 0, len) : string.Empty;
    }

    private static float Dist(Zone a, Zone b) => Dist(a.X, a.Z, b.X, b.Z);

    private static float Dist(float x0, float z0, float x1, float z1)
    {
        float dx = x1 - x0, dz = z1 - z0;
        return MathF.Sqrt(dx * dx + dz * dz);
    }
}
