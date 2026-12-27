using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Ai.Flight.Ground;

/// <summary>
/// Reusable binary min-heap keyed by float priority; the lowest key pops first and Clear retains backing storage.
/// Pure C# (no Unity/Mirage types) so offline suites exercise it directly.
/// </summary>
internal sealed class MinHeap<T>
{
    private (float Key, T Item)[] entries = new (float, T)[64];

    public int Count { get; private set; }

    public void Clear()
    {
        if (Count > 0)
        {
            Array.Clear(entries, 0, Count);
            Count = 0;
        }
    }

    public void Push(T item, float key)
    {
        if (Count == entries.Length) Array.Resize(ref entries, Count * 2);
        int at = Count++;
        while (at > 0)
        {
            int parent = (at - 1) >> 1;
            if (entries[parent].Key <= key) break;
            entries[at] = entries[parent];
            at = parent;
        }
        entries[at] = (key, item);
    }

    public T Peek(out float key)
    {
        if (Count == 0) throw new InvalidOperationException("the heap is empty");
        key = entries[0].Key;
        return entries[0].Item;
    }

    public T Pop(out float key)
    {
        if (Count == 0) throw new InvalidOperationException("the heap is empty");
        (float Key, T Item) top = entries[0];
        (float Key, T Item) last = entries[--Count];
        entries[Count] = default;
        int at = 0;
        for (int child = 1; child < Count; child = 2 * at + 1)
        {
            if (child + 1 < Count && entries[child + 1].Key < entries[child].Key) child++;
            if (last.Key <= entries[child].Key) break;
            entries[at] = entries[child];
            at = child;
        }
        if (Count > 0) entries[at] = last;
        key = top.Key;
        return top.Item;
    }
}

/// <summary>
/// Immutable flat Compressed Sparse Row (CSR) road graph + flat spatial-grid index built once per RoadNetwork.
/// Pure C# (no Unity/Mirage types) so offline unit tests execute directly against shipping logic.
/// </summary>
internal sealed class RoadGraphCsr
{
    public const float SpatialGridCellSizeM = 2000f;
    private const float SpatialGridInvCell = 1f / SpatialGridCellSizeM;

    public readonly int NodeCount;
    public readonly int EdgeCount;
    public readonly float[] X;
    public readonly float[] Y;
    public readonly float[] Z;
    public readonly int[] EdgeOffset;
    public readonly int[] EdgeTo;
    public readonly float[] EdgeLength;
    public readonly bool AdmissibleHeuristic;
    /// <summary>Connected component index of each node when all usable edges are symmetric; null when one-way roads exist.</summary>
    public readonly int[] Island;
    /// <summary>Each island's node indices in ascending order.</summary>
    public readonly int[][] IslandNodes;

    private readonly Dictionary<long, (int Start, int Count)> cellRanges;
    private readonly int[] cellNodes;

    public RoadGraphCsr(
        int nodeCount,
        float[] x,
        float[] y,
        float[] z,
        int[] edgeOffset,
        int[] edgeTo,
        float[] edgeLength,
        bool admissibleHeuristic)
    {
        NodeCount = System.Math.Max(0, nodeCount);
        X = x ?? Array.Empty<float>();
        Y = y ?? Array.Empty<float>();
        Z = z ?? Array.Empty<float>();
        EdgeOffset = edgeOffset ?? Array.Empty<int>();
        EdgeTo = edgeTo ?? Array.Empty<int>();
        EdgeLength = edgeLength ?? Array.Empty<float>();
        EdgeCount = EdgeTo.Length;
        AdmissibleHeuristic = admissibleHeuristic;
        Island = FindIslands(out IslandNodes);
        BuildSpatialGrid(out cellRanges, out cellNodes);
    }

    /// <summary>
    /// Exact nearest node index in 3D Euclidean distance using a 3x3 coarse 2 km spatial grid probe
    /// with guaranteed exactness fallback; returns -1 when empty.
    /// </summary>
    public int FindNearestNode(float px, float py, float pz)
    {
        if (NodeCount <= 0) return -1;

        float bestSq = float.MaxValue;
        int bestIdx = -1;

        if (cellRanges != null && cellRanges.Count > 0)
        {
            int cx0 = CellCoord(px);
            int cz0 = CellCoord(pz);
            for (int dzCell = -1; dzCell <= 1; dzCell++)
            {
                for (int dxCell = -1; dxCell <= 1; dxCell++)
                {
                    if (!cellRanges.TryGetValue(PackCell(cx0 + dxCell, cz0 + dzCell), out (int Start, int Count) range))
                        continue;
                    int end = range.Start + range.Count;
                    for (int b = range.Start; b < end; b++)
                    {
                        int idx = cellNodes[b];
                        float dx = X[idx] - px;
                        float dy = Y[idx] - py;
                        float dz = Z[idx] - pz;
                        float sq = dx * dx + dy * dy + dz * dz;
                        if (sq < bestSq)
                        {
                            bestSq = sq;
                            bestIdx = idx;
                        }
                    }
                }
            }

            // If best node is within 1 cell width, no node outside the 3x3 ring can beat it in 3D distance.
            if (bestIdx >= 0 && bestSq <= SpatialGridCellSizeM * SpatialGridCellSizeM)
                return bestIdx;
        }

        for (int i = 0; i < NodeCount; i++)
        {
            float dx = X[i] - px;
            float dy = Y[i] - py;
            float dz = Z[i] - pz;
            float sq = dx * dx + dy * dy + dz * dz;
            if (sq < bestSq)
            {
                bestSq = sq;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    private void BuildSpatialGrid(out Dictionary<long, (int Start, int Count)> ranges, out int[] flatNodes)
    {
        if (NodeCount <= 0 || X.Length < NodeCount || Z.Length < NodeCount)
        {
            ranges = null;
            flatNodes = Array.Empty<int>();
            return;
        }

        var counts = new Dictionary<long, int>();
        var keys = new long[NodeCount];
        for (int i = 0; i < NodeCount; i++)
        {
            long key = PackCell(CellCoord(X[i]), CellCoord(Z[i]));
            keys[i] = key;
            counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
        }

        ranges = new Dictionary<long, (int Start, int Count)>(counts.Count);
        var cursors = new Dictionary<long, int>(counts.Count);
        int offset = 0;
        foreach (KeyValuePair<long, int> kv in counts)
        {
            ranges[kv.Key] = (offset, kv.Value);
            cursors[kv.Key] = offset;
            offset += kv.Value;
        }

        flatNodes = new int[NodeCount];
        for (int i = 0; i < NodeCount; i++)
        {
            long key = keys[i];
            int pos = cursors[key];
            flatNodes[pos] = i;
            cursors[key] = pos + 1;
        }
    }

    private static int CellCoord(float v) => (int)MathF.Floor(v * SpatialGridInvCell);

    private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;

    private bool Usable(int edge) =>
        (uint)EdgeTo[edge] < (uint)NodeCount && EdgeLength[edge] >= 0f && float.IsFinite(EdgeLength[edge]);

    private bool Leads(int from, int to)
    {
        for (int e = EdgeOffset[from]; e < EdgeOffset[from + 1]; e++)
            if (EdgeTo[e] == to && Usable(e)) return true;
        return false;
    }

    private int[] FindIslands(out int[][] nodes)
    {
        nodes = null;
        if (EdgeOffset.Length <= NodeCount) return null;
        for (int u = 0; u < NodeCount; u++)
            for (int e = EdgeOffset[u]; e < EdgeOffset[u + 1]; e++)
                if (Usable(e) && !Leads(EdgeTo[e], u)) return null;

        var island = new int[NodeCount];
        for (int i = 0; i < NodeCount; i++) island[i] = -1;
        var open = new Stack<int>();
        var sizes = new List<int>();
        for (int first = 0; first < NodeCount; first++)
        {
            if (island[first] >= 0) continue;
            int size = 0;
            island[first] = sizes.Count;
            open.Push(first);
            while (open.Count > 0)
            {
                int u = open.Pop();
                size++;
                for (int e = EdgeOffset[u]; e < EdgeOffset[u + 1]; e++)
                {
                    if (!Usable(e) || island[EdgeTo[e]] >= 0) continue;
                    island[EdgeTo[e]] = sizes.Count;
                    open.Push(EdgeTo[e]);
                }
            }
            sizes.Add(size);
        }

        nodes = new int[sizes.Count][];
        for (int i = 0; i < nodes.Length; i++) nodes[i] = new int[sizes[i]];
        var filled = new int[sizes.Count];
        for (int u = 0; u < NodeCount; u++) nodes[island[u]][filled[island[u]]++] = u;
        return island;
    }

    public static bool ComputeAdmissible(
        int nodeCount,
        float[] x,
        float[] y,
        float[] z,
        int[] edgeOffset,
        int[] edgeTo,
        float[] edgeLength)
    {
        if (nodeCount <= 0 || edgeOffset == null || edgeOffset.Length < nodeCount + 1)
            return false;

        for (int u = 0; u < nodeCount; u++)
        {
            int start = edgeOffset[u];
            int end = edgeOffset[u + 1];
            float ux = x[u];
            float uy = y[u];
            float uz = z[u];
            for (int e = start; e < end; e++)
            {
                int v = edgeTo[e];
                if (v < 0 || v >= nodeCount) continue;
                float len = edgeLength[e];
                if (!float.IsFinite(len) || len < 0f) return false;
                float dx = x[v] - ux;
                float dy = y[v] - uy;
                float dz = z[v] - uz;
                float straightSq = dx * dx + dy * dy + dz * dz;
                // Allow tiny floating-point tolerance (0.5%) so valid straight roads use Euclidean A*
                if (len * len * 1.01f + 0.01f < straightSq)
                    return false;
            }
        }
        return true;
    }
}

/// <summary>
/// Zero-allocation indexed binary-heap A* road solver with generation-stamped scratch arrays.
/// Falls back automatically to exact binary-heap Dijkstra when a graph contains non-Euclidean shortcut edges.
/// </summary>
internal sealed class RoadGraphPathfinder
{
    private int capacity;
    private int generation;
    private int[] seenGen = Array.Empty<int>();
    private int[] closedGen = Array.Empty<int>();
    private float[] gScore = Array.Empty<float>();
    private int[] parent = Array.Empty<int>();
    private int[] heapPos = Array.Empty<int>();
    private int[] heapNode = Array.Empty<int>();
    private float[] heapF = Array.Empty<float>();
    private int heapCount;

    public int Capacity => capacity;
    public int Generation => generation;

    public void EnsureCapacity(int nodeCount)
    {
        if (nodeCount <= capacity) return;
        int next = capacity > 0 ? capacity : 64;
        while (next < nodeCount) next *= 2;
        capacity = next;
        seenGen = new int[capacity];
        closedGen = new int[capacity];
        gScore = new float[capacity];
        parent = new int[capacity];
        heapPos = new int[capacity];
        heapNode = new int[capacity];
        heapF = new float[capacity];
        generation = 0;
    }

    internal void SetGenerationForTest(int value) => generation = value;

    public bool FindPath(RoadGraphCsr graph, int startIdx, int goalIdx, List<int> pathIndices)
    {
        if (pathIndices == null) return false;
        pathIndices.Clear();
        if (graph == null || graph.NodeCount <= 0) return false;
        if ((uint)startIdx >= (uint)graph.NodeCount || (uint)goalIdx >= (uint)graph.NodeCount)
            return false;

        if (startIdx == goalIdx)
        {
            pathIndices.Add(startIdx);
            return true;
        }

        EnsureCapacity(graph.NodeCount);
        if (generation == int.MaxValue)
        {
            Array.Clear(seenGen, 0, capacity);
            Array.Clear(closedGen, 0, capacity);
            generation = 0;
        }
        int gen = ++generation;
        heapCount = 0;

        float[] gx = graph.X;
        float[] gy = graph.Y;
        float[] gz = graph.Z;
        int[] offsets = graph.EdgeOffset;
        int[] edgesTo = graph.EdgeTo;
        float[] edgeLens = graph.EdgeLength;
        bool useHeuristic = graph.AdmissibleHeuristic;
        float goalX = gx[goalIdx];
        float goalY = gy[goalIdx];
        float goalZ = gz[goalIdx];

        seenGen[startIdx] = gen;
        gScore[startIdx] = 0f;
        parent[startIdx] = -1;
        heapPos[startIdx] = -1;
        float startH = useHeuristic ? Heuristic(gx[startIdx], gy[startIdx], gz[startIdx], goalX, goalY, goalZ) : 0f;
        HeapPush(startIdx, startH);

        bool found = false;
        while (heapCount > 0)
        {
            int current = HeapPopMin();
            if (current == goalIdx)
            {
                found = true;
                break;
            }

            closedGen[current] = gen;
            float currentG = gScore[current];
            int eStart = offsets[current];
            int eEnd = offsets[current + 1];

            for (int e = eStart; e < eEnd; e++)
            {
                int neighbor = edgesTo[e];
                if ((uint)neighbor >= (uint)graph.NodeCount) continue;
                if (closedGen[neighbor] == gen) continue;

                float edgeLen = edgeLens[e];
                if (edgeLen < 0f || !float.IsFinite(edgeLen)) continue;
                float tentativeG = currentG + edgeLen;

                if (seenGen[neighbor] != gen)
                {
                    seenGen[neighbor] = gen;
                    gScore[neighbor] = tentativeG;
                    parent[neighbor] = current;
                    heapPos[neighbor] = -1;
                    float h = useHeuristic
                        ? Heuristic(gx[neighbor], gy[neighbor], gz[neighbor], goalX, goalY, goalZ)
                        : 0f;
                    HeapPush(neighbor, tentativeG + h);
                }
                else if (tentativeG < gScore[neighbor])
                {
                    gScore[neighbor] = tentativeG;
                    parent[neighbor] = current;
                    float h = useHeuristic
                        ? Heuristic(gx[neighbor], gy[neighbor], gz[neighbor], goalX, goalY, goalZ)
                        : 0f;
                    int pos = heapPos[neighbor];
                    if (pos >= 0)
                        HeapDecreaseKey(pos, tentativeG + h);
                    else
                        HeapPush(neighbor, tentativeG + h);
                }
            }
        }

        if (!found) return false;

        int walk = goalIdx;
        int guard = graph.NodeCount + 1;
        while (walk >= 0 && guard-- > 0)
        {
            pathIndices.Add(walk);
            walk = parent[walk];
        }
        if (walk >= 0)
        {
            pathIndices.Clear();
            return false;
        }
        pathIndices.Reverse();
        return true;
    }

    /// <summary>After a failed search: nearest reached node to <paramref name="toIdx"/>.</summary>
    public int NearestReached(RoadGraphCsr graph, int toIdx)
    {
        int nearest = -1;
        float best = float.MaxValue;
        for (int i = 0; i < graph.NodeCount; i++)
        {
            if (closedGen[i] != generation) continue;
            float d = Heuristic(graph.X[i], graph.Y[i], graph.Z[i], graph.X[toIdx], graph.Y[toIdx], graph.Z[toIdx]);
            if (d >= best) continue;
            best = d;
            nearest = i;
        }
        return nearest;
    }

    /// <summary>Nearest node in <paramref name="nodes"/> to <paramref name="toIdx"/> without running a search.</summary>
    public static int Nearest(RoadGraphCsr graph, int[] nodes, int toIdx)
    {
        int nearest = -1;
        float best = float.MaxValue;
        for (int k = 0; k < nodes.Length; k++)
        {
            int i = nodes[k];
            float d = Heuristic(graph.X[i], graph.Y[i], graph.Z[i], graph.X[toIdx], graph.Y[toIdx], graph.Z[toIdx]);
            if (d >= best) continue;
            best = d;
            nearest = i;
        }
        return nearest;
    }

    private static float Heuristic(float x, float y, float z, float gx, float gy, float gz)
    {
        float dx = gx - x;
        float dy = gy - y;
        float dz = gz - z;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private void HeapPush(int node, float f)
    {
        int i = heapCount++;
        heapNode[i] = node;
        heapF[i] = f;
        heapPos[node] = i;
        SiftUp(i);
    }

    private void HeapDecreaseKey(int index, float newF)
    {
        heapF[index] = newF;
        SiftUp(index);
    }

    private int HeapPopMin()
    {
        int topNode = heapNode[0];
        heapPos[topNode] = -1;
        heapCount--;
        if (heapCount > 0)
        {
            int lastNode = heapNode[heapCount];
            float lastF = heapF[heapCount];
            heapNode[0] = lastNode;
            heapF[0] = lastF;
            heapPos[lastNode] = 0;
            SiftDown(0);
        }
        return topNode;
    }

    private void SiftUp(int i)
    {
        int node = heapNode[i];
        float f = heapF[i];
        while (i > 0)
        {
            int p = (i - 1) >> 1;
            if (heapF[p] <= f) break;
            int pNode = heapNode[p];
            heapNode[i] = pNode;
            heapF[i] = heapF[p];
            heapPos[pNode] = i;
            i = p;
        }
        heapNode[i] = node;
        heapF[i] = f;
        heapPos[node] = i;
    }

    private void SiftDown(int i)
    {
        int node = heapNode[i];
        float f = heapF[i];
        int half = heapCount >> 1;
        while (i < half)
        {
            int left = (i << 1) + 1;
            int right = left + 1;
            int smallest = left;
            float smallestF = heapF[left];
            if (right < heapCount && heapF[right] < smallestF)
            {
                smallest = right;
                smallestF = heapF[right];
            }
            if (f <= smallestF) break;
            int sNode = heapNode[smallest];
            heapNode[i] = sNode;
            heapF[i] = smallestF;
            heapPos[sNode] = i;
            i = smallest;
        }
        heapNode[i] = node;
        heapF[i] = f;
        heapPos[node] = i;
    }
}
