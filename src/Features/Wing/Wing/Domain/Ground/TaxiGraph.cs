using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal enum NodeKind : byte { Road, HangarExit, HoldShort, Threshold, RunwayExit, Service }

    internal sealed class TaxiGraph
    {
        public static float HangarExitDistance = 40f, HoldShortBack = 60f, HoldShortSide = 40f, EntrySearchRadius = 400f;

        public static float HoldShortClear = 30f;

        public static float EntryClearance = 5f;

        private readonly List<Vec3> positions = new List<Vec3>();
        private readonly List<NodeKind> kinds = new List<NodeKind>();
        private readonly List<int> from = new List<int>(), to = new List<int>();
        private readonly List<Vec3[]> points = new List<Vec3[]>();
        private readonly List<float> lengths = new List<float>();
        private readonly List<List<int>> adjacency = new List<List<int>>();
        private int[] hangarExits = new int[0], serviceNodes = new int[0];
        private readonly List<int> runwayExits = new List<int>();
        private int[,] holdShorts = new int[0, 2], thresholds = new int[0, 2];
        private Vec3[,][] lineups = new Vec3[0, 2][];
        private float mergeRadius;

        public int NodeCount => positions.Count;
        public int EdgeCount => from.Count;
        public Vec3 NodePos(int n) => positions[n];
        public NodeKind Kind(int n) => kinds[n];
        public int EdgeFrom(int e) => from[e];
        public int EdgeTo(int e) => to[e];
        public float EdgeLength(int e) => lengths[e];

        public Vec3[] EdgePoints(int e) => points[e];
        public IReadOnlyList<int> EdgesOf(int node) => adjacency[node];
        public int OtherEnd(int e, int node) => from[e] == node ? to[e] : from[e];

        public float ProgressOnEdge(int edge, Vec3 pos)
        {
            Vec3[] path = points[edge];
            float nearest = float.MaxValue, progress = 0f, walked = 0f;
            for (int i = 1; i < path.Length; i++)
            {
                Vec3 a = path[i - 1].Horizontal, ab = path[i].Horizontal - a;
                float length = ab.Length;
                float t = length < 1e-4f ? 0f : Scalar.Clamp(Vec3.Dot(pos.Horizontal - a, ab) / (length * length), 0f, 1f);
                float distance = (a + ab * t - pos.Horizontal).SqrLength;
                if (distance < nearest) { nearest = distance; progress = walked + length * t; }
                walked += length;
            }
            return progress;
        }

        public int HangarExit(int hangarIndex) => hangarIndex >= 0 && hangarIndex < hangarExits.Length ? hangarExits[hangarIndex] : -1;

        public int HoldShort(int runway, bool reverse) => runway >= 0 && runway < holdShorts.GetLength(0) ? holdShorts[runway, reverse ? 1 : 0] : -1;

        public Vec3[] Lineup(int runway, bool reverse) => runway >= 0 && runway < lineups.GetLength(0) ? lineups[runway, reverse ? 1 : 0] : null;

        public IReadOnlyList<int> RunwayExits => runwayExits;

        public int ServiceNode(int i) => i >= 0 && i < serviceNodes.Length ? serviceNodes[i] : -1;

        public int NearestNode(Vec3 p)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int n = 0; n < positions.Count; n++)
            {
                float d = (positions[n] - p).SqrLength;
                if (d < bestD)
                {
                    bestD = d;
                    best = n;
                }
            }
            return best;
        }

        public Vec3[] PathPoints(IReadOnlyList<int> nodes, IReadOnlyList<int> edges)
        {
            var path = new List<Vec3> { positions[nodes[0]] };
            for (int i = 0; i < edges.Count; i++)
            {
                Vec3[] pts = points[edges[i]];
                bool forward = from[edges[i]] == nodes[i];
                for (int k = 1; k < pts.Length; k++) path.Add(forward ? pts[k] : pts[pts.Length - 1 - k]);
            }
            return path.ToArray();
        }

        public static TaxiGraph Build(AirbaseSample field, float mergeRadius = 10f)
        {
            var g = new TaxiGraph { mergeRadius = mergeRadius };
            foreach (Vec3[] road in field.Roads)
                if (road != null && road.Length >= 2) g.AddEdge(g.NodeAt(road[0]), g.NodeAt(road[road.Length - 1]), road);
            bool roads = g.EdgeCount > 0;

            g.hangarExits = new int[field.Hangars.Length];
            for (int i = 0; i < field.Hangars.Length; i++)
            {
                WingPose spawn = field.Hangars[i].Spawn;
                g.hangarExits[i] = g.Synthetic(spawn.Pos + spawn.Fwd.Horizontal.Normalized * HangarExitDistance, NodeKind.HangarExit);
            }
            g.serviceNodes = new int[field.ServicePoints.Length];
            for (int i = 0; i < field.ServicePoints.Length; i++) g.serviceNodes[i] = g.Synthetic(field.ServicePoints[i].Pos, NodeKind.Service);
            if (roads)
                foreach (RunwaySample runway in field.Runways)
                    foreach (WingPose exit in runway.Exits)
                    {
                        int node = g.Synthetic(exit.Pos, NodeKind.RunwayExit);
                        if (!g.runwayExits.Contains(node)) g.runwayExits.Add(node);
                    }

            g.holdShorts = new int[field.Runways.Length, 2];
            g.thresholds = new int[field.Runways.Length, 2];
            g.lineups = new Vec3[field.Runways.Length, 2][];
            for (int r = 0; r < field.Runways.Length; r++)
                for (int d = 0; d < 2; d++)
                {
                    g.holdShorts[r, d] = g.thresholds[r, d] = -1;
                    RunwaySample runway = field.Runways[r];
                    bool reverse = d == 1;
                    if (!runway.Takeoff || (reverse && !runway.Reversable)) continue;
                    Vec3 threshold = reverse ? runway.End : runway.Start;
                    Vec3 hold = HoldShortPosition(field, runway, reverse, threshold, g.mergeRadius, out List<Vec3> lineup);
                    int holdNode = g.Synthetic(hold, NodeKind.HoldShort);
                    int thresholdNode = g.AddNode(threshold, NodeKind.Threshold);
                    lineup.Insert(0, hold);
                    lineup.Add(threshold);
                    g.lineups[r, d] = lineup.ToArray();
                    g.AddEdge(holdNode, thresholdNode, g.lineups[r, d]);
                    g.holdShorts[r, d] = holdNode;
                    g.thresholds[r, d] = thresholdNode;
                }

            if (!roads)
                foreach (int exit in Concat(g.hangarExits, g.serviceNodes))
                    for (int r = 0; r < field.Runways.Length; r++)
                        for (int d = 0; d < 2; d++)
                            if (g.holdShorts[r, d] >= 0)
                                g.AddEdge(exit, g.holdShorts[r, d], new[] { g.positions[exit], g.positions[g.holdShorts[r, d]] });
            return g;
        }

        private static int[] Concat(int[] a, int[] b)
        {
            var all = new int[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return all;
        }

        private static Vec3 HoldShortPosition(AirbaseSample field, RunwaySample runway, bool reverse, Vec3 threshold, float merge, out List<Vec3> lineup)
        {
            lineup = new List<Vec3>();
            float best = EntrySearchRadius;
            Vec3 found = Vec3.Zero;
            bool have = false;
            foreach (WingPose entry in runway.Entries)
            {
                if (runway.Contains(entry.Pos, EntryClearance)) continue;
                float d = (entry.Pos - threshold).Horizontal.Length;
                if (d < best)
                {
                    best = d;
                    found = entry.Pos;
                    have = true;
                }
            }
            if (have) return found;
            foreach (Vec3[] road in field.Roads)
                foreach (Vec3 p in road)
                {
                    if (runway.Contains(p, HoldShortClear)) continue;
                    float d = (p - threshold).Horizontal.Length;
                    if (d < best)
                    {
                        best = d;
                        found = p;
                        have = true;
                    }
                }
            if (have)
            {
                foreach (Vec3[] road in field.Roads)
                    for (int k = 0; k < road.Length && lineup.Count == 0; k++)
                        if ((road[k] - found).Length <= merge) Onward(road, k, runway, threshold, lineup);
                return found;
            }
            Vec3 dir = runway.Direction(reverse);
            Vec3 side = Vec3.Cross(Vec3.Up, dir);
            if (Vec3.Dot(field.Center - threshold, side) < 0f) side = -side;
            return threshold - dir * HoldShortBack + side * (0.5f * runway.Width + HoldShortSide);
        }

        private static void Onward(Vec3[] road, int at, RunwaySample runway, Vec3 threshold, List<Vec3> into)
        {
            into.Clear();
            int step = (road[road.Length - 1] - threshold).Horizontal.Length < (road[0] - threshold).Horizontal.Length ? 1 : -1;
            for (int k = at + step; k >= 0 && k < road.Length && !runway.Contains(road[k], 0f); k += step) into.Add(road[k]);
            if (into.Count > 0 && (into[into.Count - 1] - threshold).Horizontal.Length > HoldShortClear) into.Clear();
        }

        private int NodeAt(Vec3 p)
        {
            for (int n = 0; n < positions.Count; n++)
                if ((positions[n] - p).Length <= mergeRadius) return n;
            return AddNode(p, NodeKind.Road);
        }

        private int Synthetic(Vec3 p, NodeKind kind)
        {
            for (int n = 0; n < positions.Count; n++)
                if ((positions[n] - p).Length <= mergeRadius)
                {
                    kinds[n] = kind;
                    return n;
                }
            int node = AddNode(p, kind);
            Snap(node);
            return node;
        }

        private int AddNode(Vec3 p, NodeKind kind)
        {
            positions.Add(p);
            kinds.Add(kind);
            adjacency.Add(new List<int>());
            return positions.Count - 1;
        }

        private void AddEdge(int a, int b, Vec3[] pts)
        {
            from.Add(a);
            to.Add(b);
            points.Add(pts);
            lengths.Add(Length(pts));
            adjacency[a].Add(from.Count - 1);
            if (b != a) adjacency[b].Add(from.Count - 1);
        }

        private void Snap(int node)
        {
            Vec3 p = positions[node];
            int bestEdge = -1, bestSegment = -1;
            float bestD = float.MaxValue;
            Vec3 bestPoint = Vec3.Zero;
            for (int e = 0; e < from.Count; e++)
            {
                Vec3[] pts = points[e];
                for (int k = 1; k < pts.Length; k++)
                {
                    Vec3 q = Closest(pts[k - 1], pts[k], p);
                    float d = (q - p).Length;
                    if (d < bestD)
                    {
                        bestD = d;
                        bestEdge = e;
                        bestSegment = k;
                        bestPoint = q;
                    }
                }
            }
            if (bestEdge < 0) return;
            int join = Split(bestEdge, bestSegment, bestPoint);
            if (join != node) AddEdge(node, join, new[] { p, positions[join] });
        }

        private int Split(int e, int segment, Vec3 at)
        {
            if ((positions[from[e]] - at).Length <= mergeRadius) return from[e];
            if ((positions[to[e]] - at).Length <= mergeRadius) return to[e];
            Vec3[] pts = points[e];
            int middle = AddNode(at, NodeKind.Road);
            var first = new List<Vec3>();
            for (int k = 0; k < segment; k++) first.Add(pts[k]);
            first.Add(at);
            var second = new List<Vec3> { at };
            for (int k = segment; k < pts.Length; k++) second.Add(pts[k]);
            int end = to[e];
            adjacency[end].Remove(e);
            to[e] = middle;
            points[e] = first.ToArray();
            lengths[e] = Length(points[e]);
            adjacency[middle].Add(e);
            AddEdge(middle, end, second.ToArray());
            return middle;
        }

        private static Vec3 Closest(Vec3 a, Vec3 b, Vec3 p)
        {
            Vec3 ab = b - a;
            float len2 = ab.SqrLength;
            if (len2 < 1e-6f) return a;
            float t = Scalar.Clamp(Vec3.Dot(p - a, ab) / len2, 0f, 1f);
            return a + ab * t;
        }

        private static float Length(Vec3[] pts)
        {
            float length = 0f;
            for (int k = 1; k < pts.Length; k++) length += (pts[k] - pts[k - 1]).Length;
            return length;
        }
    }

    internal static class TaxiRouter
    {
        public static bool Route(TaxiGraph g, int start, int goal, Func<int, int, float> extraCost, List<int> nodes, List<int> edges)
        {
            nodes.Clear();
            edges.Clear();
            if (start < 0 || goal < 0) return false;
            int n = g.NodeCount;
            var cost = new float[n];
            var viaEdge = new int[n];
            var closed = new bool[n];
            for (int i = 0; i < n; i++)
            {
                cost[i] = float.MaxValue;
                viaEdge[i] = -1;
            }
            cost[start] = 0f;
            Vec3 target = g.NodePos(goal);
            while (true)
            {
                int current = -1;
                float bestF = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    if (closed[i] || cost[i] == float.MaxValue) continue;
                    float f = cost[i] + (g.NodePos(i) - target).Length;
                    if (f < bestF)
                    {
                        bestF = f;
                        current = i;
                    }
                }
                if (current < 0) return false;
                if (current == goal) break;
                closed[current] = true;
                foreach (int e in g.EdgesOf(current))
                {
                    int next = g.OtherEnd(e, current);
                    if (closed[next]) continue;
                    float c = cost[current] + g.EdgeLength(e) + (extraCost != null ? extraCost(e, current) : 0f);
                    if (c < cost[next])
                    {
                        cost[next] = c;
                        viaEdge[next] = e;
                    }
                }
            }
            for (int at = goal; at != start; at = g.OtherEnd(viaEdge[at], at))
            {
                nodes.Add(at);
                edges.Add(viaEdge[at]);
            }
            nodes.Add(start);
            nodes.Reverse();
            edges.Reverse();
            return true;
        }
    }
}
