using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Ground;

internal struct WingPose
{
    public Vec3 Pos, Fwd;

    public WingPose(Vec3 pos, Vec3 fwd)
    {
        Pos = pos;
        Fwd = fwd;
    }
}

internal sealed class RunwaySample
{
    public int Index;
    public Vec3 Start, End;
    public float Width, Length;
    public bool Reversable, Takeoff, Landing, Arrestor, SkiJump;
    public WingPose[] Entries = Array.Empty<WingPose>(), Exits = Array.Empty<WingPose>();

    public Vec3 Direction(bool reverse) => ((reverse ? Start - End : End - Start).Horizontal).Normalized;

    public bool Contains(Vec3 p, float margin)
    {
        Vec3 dir = Direction(false), d = (p - Start).Horizontal;
        float along = Vec3.Dot(d, dir);
        return along >= -margin && along <= Length + margin && (d - dir * along).Length < 0.5f * Width + margin;
    }
}

internal sealed class HangarSample
{
    public int Index;
    public WingPose Spawn;
    public bool Available, CarrierDoors;
    public string[] Types = Array.Empty<string>();
}

internal sealed class AirbaseSample
{
    public string Name;
    public Vec3 Center;
    public float Radius;
    public bool Attached;
    public RunwaySample[] Runways = Array.Empty<RunwaySample>();
    public Vec3[][] Roads = Array.Empty<Vec3[]>();
    public HangarSample[] Hangars = Array.Empty<HangarSample>();
    public WingPose[] ServicePoints = Array.Empty<WingPose>(), Pads = Array.Empty<WingPose>();
}

/// <summary>
/// Drops hangars, service points and pads that lie too far from an airbase's runways and taxi roads, and maps a game hangar
/// index to its place in the pruned list.
/// </summary>
internal static class FieldBounds
{
    public static float Margin = 3000f;

    public static bool Near(AirbaseSample field, Vec3 p)
    {
        float minX = field.Center.X, maxX = minX, minZ = field.Center.Z, maxZ = minZ;
        void Add(Vec3 v)
        {
            if (v.X < minX) minX = v.X;
            if (v.X > maxX) maxX = v.X;
            if (v.Z < minZ) minZ = v.Z;
            if (v.Z > maxZ) maxZ = v.Z;
        }
        foreach (RunwaySample r in field.Runways)
        {
            Add(r.Start);
            Add(r.End);
        }
        foreach (Vec3[] road in field.Roads)
            if (road != null)
                foreach (Vec3 v in road) Add(v);
        float dx = p.X < minX ? minX - p.X : p.X > maxX ? p.X - maxX : 0f;
        float dz = p.Z < minZ ? minZ - p.Z : p.Z > maxZ ? p.Z - maxZ : 0f;
        return dx * dx + dz * dz <= Margin * Margin;
    }

    public static string Prune(AirbaseSample field)
    {
        string dropped = null;
        var hangars = new List<HangarSample>(field.Hangars.Length);
        foreach (HangarSample h in field.Hangars)
        {
            if (Near(field, h.Spawn.Pos)) hangars.Add(h);
            else dropped = Say(dropped, "hangar " + h.Index.ToString(CultureInfo.InvariantCulture), field, h.Spawn.Pos);
        }
        if (hangars.Count != field.Hangars.Length) field.Hangars = hangars.ToArray();
        field.ServicePoints = Keep(field, field.ServicePoints, "service point", ref dropped);
        field.Pads = Keep(field, field.Pads, "pad", ref dropped);
        return dropped;
    }

    public static int SampleOf(AirbaseSample field, int airbaseIndex)
    {
        for (int j = 0; j < field.Hangars.Length; j++)
            if (field.Hangars[j].Index == airbaseIndex) return j;
        return -1;
    }

    private static WingPose[] Keep(AirbaseSample field, WingPose[] poses, string what, ref string dropped)
    {
        var kept = new List<WingPose>(poses.Length);
        for (int i = 0; i < poses.Length; i++)
        {
            if (Near(field, poses[i].Pos)) kept.Add(poses[i]);
            else dropped = Say(dropped, what + " " + i.ToString(CultureInfo.InvariantCulture), field, poses[i].Pos);
        }
        return kept.Count == poses.Length ? poses : kept.ToArray();
    }

    private static string Say(string dropped, string what, AirbaseSample field, Vec3 at)
    {
        float km = (at - field.Center).Horizontal.Length / 1000f;
        string line = what + " " + km.ToString("0.0", CultureInfo.InvariantCulture) + " km from the centre";
        return dropped == null ? line : dropped + ", " + line;
    }
}

internal enum NodeKind : byte { Road, HangarExit, HoldShort, Threshold, RunwayExit, Service }

/// <summary>
/// Taxiway map of an airfield as nodes and edges, built from its roads, with hangar exits, service points, runway exits,
/// hold-short points and thresholds joined on; static, no claims.
/// </summary>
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
    private int[] hangarExits = Array.Empty<int>(), serviceNodes = Array.Empty<int>();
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
    public IReadOnlyList<int> RunwayExits => runwayExits;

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
    public int ServiceNode(int i) => i >= 0 && i < serviceNodes.Length ? serviceNodes[i] : -1;

    public int NearestNode(Vec3 p)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int n = 0; n < positions.Count; n++)
        {
            float d = (positions[n] - p).SqrLength;
            if (d < bestD) { bestD = d; best = n; }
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
            if (d < best) { best = d; found = entry.Pos; have = true; }
        }
        if (have) return found;
        foreach (Vec3[] road in field.Roads)
            foreach (Vec3 p in road)
            {
                if (runway.Contains(p, HoldShortClear)) continue;
                float d = (p - threshold).Horizontal.Length;
                if (d < best) { best = d; found = p; have = true; }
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
            if ((positions[n] - p).Length <= mergeRadius) { kinds[n] = kind; return n; }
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
                if (d < bestD) { bestD = d; bestEdge = e; bestSegment = k; bestPoint = q; }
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
        for (int i = 0; i < n; i++) { cost[i] = float.MaxValue; viaEdge[i] = -1; }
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
                if (f < bestF) { bestF = f; current = i; }
            }
            if (current < 0) return false;
            if (current == goal) break;
            closed[current] = true;
            foreach (int e in g.EdgesOf(current))
            {
                int next = g.OtherEnd(e, current);
                if (closed[next]) continue;
                float c = cost[current] + g.EdgeLength(e) + (extraCost != null ? extraCost(e, current) : 0f);
                if (c < cost[next]) { cost[next] = c; viaEdge[next] = e; }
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

internal enum TaxiPriority : byte { TaxiIn = 0, Departing = 1, Landing = 2 }

/// <summary>
/// Who holds which taxiway junction and stretch, so aircraft do not meet head-on: grants claims ahead, records who waits
/// for whom, and finds the one to move out of a deadlock.
/// </summary>
internal sealed class TaxiReservations
{
    private readonly TaxiGraph graph;
    private readonly IReadOnlyDictionary<int, Vec3> positions;
    private readonly int[] nodeOwner;
    private readonly List<int>[] edgeUsers;
    private readonly int[] edgeDirection;
    private readonly bool[] blocked;
    private readonly Dictionary<int, int> waitingFor = new Dictionary<int, int>();
    private readonly Dictionary<int, int> memberWaits = new Dictionary<int, int>();
    private readonly Dictionary<int, TaxiPriority> priorities = new Dictionary<int, TaxiPriority>();
    private readonly HashSet<int> waitingOnEdge = new HashSet<int>(), noDetour = new HashSet<int>();
    private readonly List<int> seen = new List<int>();
    private readonly List<int> starts = new List<int>();

    public TaxiReservations(TaxiGraph g, IReadOnlyDictionary<int, Vec3> positions = null)
    {
        graph = g;
        this.positions = positions;
        nodeOwner = new int[g.NodeCount];
        for (int i = 0; i < nodeOwner.Length; i++) nodeOwner[i] = -1;
        edgeUsers = new List<int>[g.EdgeCount];
        for (int i = 0; i < edgeUsers.Length; i++) edgeUsers[i] = new List<int>(4);
        edgeDirection = new int[g.EdgeCount];
        blocked = new bool[g.EdgeCount];
    }

    public int OwnerOfNode(int node) => nodeOwner[node];
    public bool Blocked(int edge) => blocked[edge];
    public int WaitingFor(int owner) => waitingFor.TryGetValue(owner, out int holder) ? holder : -1;

    public int WaitingForAny(int owner) =>
        waitingFor.TryGetValue(owner, out int holder) ? holder : memberWaits.TryGetValue(owner, out int other) ? other : -1;

    public void WaitForMember(int owner, int other)
    {
        if (other < 0) memberWaits.Remove(owner);
        else memberWaits[owner] = other;
    }

    public void Block(int edge, bool isBlocked) => blocked[edge] = isBlocked;

    public bool Against(int edge, int fromNode) =>
        edgeUsers[edge].Count > 0 && edgeDirection[edge] != (graph.EdgeFrom(edge) == fromNode ? 1 : -1);

    public bool SoleUser(int owner, int edge) =>
        edgeUsers[edge].Count == 0 || (edgeUsers[edge].Count == 1 && edgeUsers[edge][0] == owner);

    public bool TryClaimEdge(int owner, int edge, int fromNode) =>
        ClaimEdge(owner, edge, graph.EdgeFrom(edge) == fromNode ? 1 : -1);

    public void NoDetour(int owner) => noDetour.Add(owner);

    public int TryAdvance(int owner, TaxiPriority priority, IReadOnlyList<int> nodes, IReadOnlyList<int> edges, int from, int steps,
        bool claimStart = true, bool lastNode = true)
    {
        priorities[owner] = priority;
        waitingFor.Remove(owner);
        waitingOnEdge.Remove(owner);
        if (claimStart && from == 0 && nodes.Count > 0 && !ClaimNode(owner, nodes[0])) return 0;
        int granted = 0;
        for (int k = from; k < from + steps && k < edges.Count; k++)
        {
            int e = edges[k];
            int direction = graph.EdgeFrom(e) == nodes[k] ? 1 : -1;
            if (!ClaimEdge(owner, e, direction)) return granted;
            granted++;
            if (!lastNode && k == from + steps - 1) break;
            int head = ConvoyHead(e);
            if (head != owner)
            {
                waitingFor[owner] = head;
                waitingOnEdge.Remove(owner);
                return granted;
            }
            if (!ClaimNode(owner, nodes[k + 1])) return granted;
            granted++;
        }
        noDetour.Remove(owner);
        return granted;
    }

    public void ReleaseNode(int owner, int node)
    {
        if (nodeOwner[node] == owner) nodeOwner[node] = -1;
    }

    public void ReleaseEdge(int owner, int edge)
    {
        if (edgeUsers[edge].Remove(owner) && edgeUsers[edge].Count == 0) edgeDirection[edge] = 0;
    }

    public void ReleaseAll(int owner)
    {
        for (int n = 0; n < nodeOwner.Length; n++)
            if (nodeOwner[n] == owner) nodeOwner[n] = -1;
        for (int e = 0; e < edgeUsers.Length; e++) ReleaseEdge(owner, e);
        waitingFor.Remove(owner);
        memberWaits.Remove(owner);
        waitingOnEdge.Remove(owner);
        noDetour.Remove(owner);
        priorities.Remove(owner);
    }

    public bool FindDeadlock(out int victim)
    {
        victim = -1;
        starts.Clear();
        starts.AddRange(waitingFor.Keys);
        starts.AddRange(memberWaits.Keys);
        foreach (int start in starts)
        {
            int at = start;
            seen.Clear();
            while (Next(at, out int next))
            {
                seen.Add(at);
                if (next == start) { victim = Victim(seen); return true; }
                if (seen.Contains(next)) break;
                at = next;
            }
        }
        return false;
    }

    private int Victim(List<int> cycle)
    {
        bool anyDetour = false;
        foreach (int o in cycle)
            if (!noDetour.Contains(o)) anyDetour = true;
        int victim = -1;
        foreach (int o in cycle)
        {
            if (anyDetour && noDetour.Contains(o)) continue;
            if (victim < 0 || Before(o, victim)) victim = o;
        }
        return victim;
    }

    private bool Before(int a, int b)
    {
        bool edgeA = waitingOnEdge.Contains(a), edgeB = waitingOnEdge.Contains(b);
        if (edgeA != edgeB) return edgeA;
        TaxiPriority pa = Priority(a), pb = Priority(b);
        return pa != pb ? pa < pb : a > b;
    }

    private int ConvoyHead(int edge)
    {
        List<int> users = edgeUsers[edge];
        int first = users[0], head = first;
        if (positions == null || users.Count < 2) return first;
        float best = float.NegativeInfinity;
        foreach (int user in users)
        {
            if (!positions.TryGetValue(user, out Vec3 at)) return first;
            float progress = graph.ProgressOnEdge(edge, at) * edgeDirection[edge];
            if (progress > best + 0.01f) { best = progress; head = user; }
        }
        return head;
    }

    private bool Next(int owner, out int next) =>
        (waitingFor.TryGetValue(owner, out next) && Holds(next)) || memberWaits.TryGetValue(owner, out next);

    private TaxiPriority Priority(int owner) => priorities.TryGetValue(owner, out TaxiPriority p) ? p : TaxiPriority.TaxiIn;

    private bool Holds(int owner)
    {
        for (int n = 0; n < nodeOwner.Length; n++)
            if (nodeOwner[n] == owner) return true;
        for (int e = 0; e < edgeUsers.Length; e++)
            if (edgeUsers[e].Contains(owner)) return true;
        return false;
    }

    private bool ClaimNode(int owner, int node)
    {
        if (nodeOwner[node] == -1 || nodeOwner[node] == owner) { nodeOwner[node] = owner; return true; }
        waitingFor[owner] = nodeOwner[node];
        waitingOnEdge.Remove(owner);
        return false;
    }

    private bool ClaimEdge(int owner, int edge, int direction)
    {
        if (edgeUsers[edge].Contains(owner))
        {
            if (edgeDirection[edge] == direction) return true;
            if (edgeUsers[edge].Count == 1) { edgeDirection[edge] = direction; return true; }
        }
        else if (blocked[edge]) return false;
        if (edgeUsers[edge].Count > 0 && edgeDirection[edge] != direction)
        {
            int other = edgeUsers[edge][edgeUsers[edge].Count - 1];
            waitingFor[owner] = other != owner ? other : edgeUsers[edge][0];
            waitingOnEdge.Add(owner);
            return false;
        }
        edgeUsers[edge].Add(owner);
        edgeDirection[edge] = direction;
        return true;
    }
}

internal struct ServiceSpot
{
    public int Point;
    public WingPose WingPose;
    public int StartNode;
    public Vec3[] TaxiPrefix;
}

/// <summary>
/// Finds a free parking spot at an airfield to spawn a wingman outside the hangars: the service point with the shortest
/// taxi to the runway, or a place further along its taxi route.
/// </summary>
internal static class ServiceSpots
{
    public static float Spread = 30f, ClearRadius = 15f;
    public static int MaxLanes = 4;

    public static bool Pick(FieldTraffic field, Func<Vec3, bool> occupied, out ServiceSpot spot, bool taxiRequired = true)
    {
        var nodes = new List<int>();
        var edges = new List<int>();
        int[] order = ByRoute(field, nodes, edges);
        for (int lane = 0; lane < MaxLanes; lane++)
            foreach (int j in order)
                if (TrySpot(field, j, lane, nodes, edges, taxiRequired, out spot) && !occupied(spot.WingPose.Pos)) return true;
        spot = default;
        return false;
    }

    private static int[] ByRoute(FieldTraffic field, List<int> nodes, List<int> edges)
    {
        TaxiGraph g = field.Graph;
        int n = field.Field.ServicePoints.Length, goal = g.HoldShort(field.RunwayIndex, field.Reverse);
        var order = new int[n];
        var keys = new double[n];
        for (int j = 0; j < n; j++)
        {
            order[j] = j;
            double length = 1e9;
            if (goal >= 0 && TaxiRouter.Route(g, g.ServiceNode(j), goal, null, nodes, edges))
            {
                length = 0;
                foreach (int e in edges) length += g.EdgeLength(e);
            }
            keys[j] = length + j * 1e-3;
        }
        Array.Sort(keys, order);
        return order;
    }

    private static bool TrySpot(FieldTraffic field, int j, int lane, List<int> nodes, List<int> edges, bool taxiRequired, out ServiceSpot spot)
    {
        TaxiGraph g = field.Graph;
        int node = g.ServiceNode(j), goal = g.HoldShort(field.RunwayIndex, field.Reverse);
        spot = new ServiceSpot { Point = j, WingPose = field.Field.ServicePoints[j], StartNode = node };

        if (taxiRequired && !NearTaxiRoad(field.Field, spot.WingPose.Pos)) return false;
        if (lane == 0 && !taxiRequired) return true;
        if (node < 0 || goal < 0 || !TaxiRouter.Route(g, node, goal, null, nodes, edges)) return false;
        if (lane == 0) return true;
        float want = lane * Spread, walked = 0f;
        for (int k = 0; k < edges.Count; k++)
        {
            float length = g.EdgeLength(edges[k]);
            if (walked + length < want) { walked += length; continue; }
            if (k == edges.Count - 1 && walked + length - want < Spread) return false;
            Vec3[] pts = g.EdgePoints(edges[k]);
            bool forward = g.EdgeFrom(edges[k]) == nodes[k];
            float left = want - walked;
            for (int i = 1; i < pts.Length; i++)
            {
                Vec3 a = forward ? pts[i - 1] : pts[pts.Length - i], b = forward ? pts[i] : pts[pts.Length - 1 - i];
                float segment = (b - a).Horizontal.Length;
                if (segment < left && i < pts.Length - 1) { left -= segment; continue; }
                Vec3 dir = (b - a).Horizontal.Normalized;
                Vec3 at = a + (b - a) * System.Math.Min(1f, segment > 1e-4f ? left / segment : 0f);
                foreach (RunwaySample r in field.Field.Runways)
                    if (r.Contains(at, ClearRadius)) return false;
                var prefix = new Vec3[pts.Length - i];
                prefix[0] = at;
                for (int q = i; q < pts.Length - 1; q++) prefix[q - i + 1] = forward ? pts[q] : pts[pts.Length - 1 - q];
                spot = new ServiceSpot { Point = j, WingPose = new WingPose(at, dir), StartNode = nodes[k + 1], TaxiPrefix = prefix };
                return true;
            }
        }
        return false;
    }

    private static bool NearTaxiRoad(AirbaseSample field, Vec3 pos)
    {
        bool roads = false;
        foreach (Vec3[] road in field.Roads)
        {
            if (road == null || road.Length < 2) continue;
            roads = true;
            for (int k = 1; k < road.Length; k++)
            {
                Vec3 a = road[k - 1].Horizontal, ab = road[k].Horizontal - a;
                float t = ab.SqrLength < 1e-6f ? 0f : Scalar.Clamp(Vec3.Dot(pos.Horizontal - a, ab) / ab.SqrLength, 0f, 1f);
                if ((a + ab * t - pos.Horizontal).Length <= TaxiGraph.EntrySearchRadius) return true;
            }
        }
        return !roads;
    }
}

internal static class SurfacePick
{
    public static float Closest(float graphY, float[] hits, int count, float maxOff)
    {
        float best = graphY, off = maxOff;
        for (int i = 0; i < count && hits != null && i < hits.Length; i++)
        {
            float d = System.Math.Abs(hits[i] - graphY);
            if (d >= off) continue;
            off = d;
            best = hits[i];
        }
        return best;
    }
}
