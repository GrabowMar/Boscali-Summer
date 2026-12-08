using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BoscaliSummer.Features.World.Domain;
/// <summary>
/// The GPU terrain's base field B on the CPU (kit docs/map-overhaul/R8-GPU-TERRAIN-DEM.md R8.1.1): res x res R16 samples,
/// row 0 south, texel centres at <c>-res·cell/2 + cell/2 + cell·i</c>, heights <c>floor + v/65535 · span</c>. Its bilinear is
/// the shader's BS_Height (Terrain/Hollow/TerrainHeight.hlsl) term for term; the TerrainCollider, the grass height proxy and
/// the scenery seating read it. No Unity here: tests/MapsPure.Tests compiles it.
/// </summary>
public sealed class TerrainField
{
    public readonly ushort[] Samples;
    public readonly int Res;
    public readonly float Cell, Floor, Span;

    public TerrainField(ushort[] samples, int res, float cell, float floor, float span)
    {
        if (samples == null || res < 2 || samples.Length < res * res) throw new ArgumentException("the height field is not res x res R16");
        Samples = samples;
        Res = res;
        Cell = cell;
        Floor = floor;
        Span = span;
    }

    /// <summary>Map x (and z) of texel 0's centre.</summary>
    public float Origin => -Res * Cell * .5f + Cell * .5f;

    public float Texel(int i, int j)
    {
        i = Math.Min(Math.Max(i, 0), Res - 1);
        j = Math.Min(Math.Max(j, 0), Res - 1);
        return Samples[j * Res + i] / 65535f * Span + Floor;
    }

    /// <summary>B at map (x, z): the shader's bilinear from four texels, clamped at the edge.</summary>
    public float Height(float x, float z)
    {
        float tx = Math.Min(Math.Max((x - Origin) / Cell, 0f), Res - 1), tz = Math.Min(Math.Max((z - Origin) / Cell, 0f), Res - 1);
        int i = Math.Min((int)Math.Floor(tx), Res - 2), j = Math.Min((int)Math.Floor(tz), Res - 2);
        float fx = tx - i, fz = tz - j;
        float a = Texel(i, j), b = Texel(i + 1, j), c = Texel(i, j + 1), d = Texel(i + 1, j + 1);
        return a + (b - a) * fx + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fz;
    }

    /// <summary>The height of a triangulated 20 m grid at (x, z), its quads split along the south-west to north-east diagonal
    /// (the GPU patches' index order) or the other one: what a mesh through the texel centres holds between them.</summary>
    public float Triangle(float x, float z, bool southWestNorthEast)
    {
        float tx = Math.Min(Math.Max((x - Origin) / Cell, 0f), Res - 1), tz = Math.Min(Math.Max((z - Origin) / Cell, 0f), Res - 1);
        int i = Math.Min((int)Math.Floor(tx), Res - 2), j = Math.Min((int)Math.Floor(tz), Res - 2);
        float fx = tx - i, fz = tz - j;
        float a = Texel(i, j), b = Texel(i + 1, j), c = Texel(i, j + 1), d = Texel(i + 1, j + 1);
        if (southWestNorthEast) return fx >= fz ? a + (b - a) * fx + (d - b) * fz : a + (c - a) * fz + (d - c) * fx;
        return fx + fz <= 1f ? a + (b - a) * fx + (c - a) * fz : d + (c - d) * (1f - fx) + (b - d) * (1f - fz);
    }

    /// <summary>The generator's own height at (x, z): the cell it falls in (mapgen terrain.index), not interpolated.</summary>
    public float Nearest(float x, float z) =>
        Texel((int)Math.Floor((x + Res * Cell * .5f) / Cell), (int)Math.Floor((z + Res * Cell * .5f) / Cell));

    /// <summary>A scenery record's height on B: a record the generator stood on its cell's height (within the R16 step)
    /// moves to the bilinear surface the GPU draws and the collider holds; one with a height of its own (afloat, awash,
    /// sunk) keeps it.</summary>
    public float Seat(float x, float y, float z) => Math.Abs(y - Nearest(x, z)) <= Math.Max(.06f, Span / 65535f * 1.5f) ? Height(x, z) : y;

    /// <summary>The TerrainCollider's heightmap side: one vertex per texel centre plus a replicated last row and column.</summary>
    public int ColliderSide => Res + 1;

    /// <summary>Rows <paramref name="row0"/> .. +<paramref name="rows"/> of the collider's normalised heights ([z, x], 0..1 over
    /// floor .. floor + span): sample (min(i, res-1), min(j, res-1)), so the pad repeats the edge.</summary>
    public float[,] ColliderRows(int row0, int rows)
    {
        int side = ColliderSide;
        rows = Math.Min(rows, side - row0);
        var band = new float[rows, side];
        FillColliderRows(row0, rows, band);
        return band;
    }

    /// <summary>Fills a caller-owned <paramref name="band"/> buffer with collider rows to avoid per-band allocations.</summary>
    public void FillColliderRows(int row0, int rows, float[,] band)
    {
        int side = ColliderSide;
        rows = Math.Min(rows, side - row0);
        for (int r = 0; r < rows; r++)
        {
            int j = Math.Min(row0 + r, Res - 1) * Res;
            for (int i = 0; i < side; i++) band[r, i] = Samples[j + Math.Min(i, Res - 1)] / 65535f;
        }
    }

    /// <summary>
    /// The collider's hole cells of map.json's <c>terrain.holes</c> (5 floats each: centre x, z, half x, z, yaw degrees):
    /// cell (i, j) lies between vertices i, i + 1 and j, j + 1 and is a hole when its centre is inside a box. One rectangle
    /// of cells per box, <c>true</c> = surface, as TerrainData.SetHoles takes it.
    /// </summary>
    public List<(int i0, int j0, bool[,] surface)> HoleCells(float[] holes)
    {
        var found = new List<(int, int, bool[,])>();
        for (int h = 0; holes != null && h + 4 < holes.Length; h += 5)
        {
            float cx = holes[h], cz = holes[h + 1], hx = holes[h + 2], hz = holes[h + 3], yaw = holes[h + 4] * (float)Math.PI / 180f;
            float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw), reach = (float)Math.Sqrt(hx * hx + hz * hz);
            int i0 = Math.Max(0, (int)Math.Floor((cx - reach - Origin) / Cell) - 1), i1 = Math.Min(Res - 1, (int)Math.Ceiling((cx + reach - Origin) / Cell) + 1);
            int j0 = Math.Max(0, (int)Math.Floor((cz - reach - Origin) / Cell) - 1), j1 = Math.Min(Res - 1, (int)Math.Ceiling((cz + reach - Origin) / Cell) + 1);
            if (i1 < i0 || j1 < j0) continue;
            var surface = new bool[j1 - j0 + 1, i1 - i0 + 1];
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    float dx = Origin + (i + .5f) * Cell - cx, dz = Origin + (j + .5f) * Cell - cz;
                    float u = dx * cos - dz * sin, v = dx * sin + dz * cos;   // into the box's frame (yaw clockwise from north)
                    surface[j - j0, i - i0] = !(Math.Abs(u) <= hx && Math.Abs(v) <= hz);
                }
            found.Add((i0, j0, surface));
        }
        return found;
    }
}

/// <summary>The GPU terrain's quadtree (kit docs/map-overhaul/R8-GPU-TERRAIN-DEM.md R8.1.2): node index = (4^d - 1)/3 + the Morton
/// code of (x, y) at level d, 16x16-quad patches, and per node (min height, max height, world-space error). Same maths as
/// the kit's Terrain/Hollow/TerrainInstance.hlsl. No Unity here: tests/MapsPure.Tests compiles it.</summary>
public static class TerrainQuadtree
{
    public const int PatchQuads = 16;

    /// <summary>The residual's geometric amplitude per metre of A40: 0.5^H at H 0.8 (R8.1.1: at most 1.15 m at A40 2 m).</summary>
    public static readonly float ResidualShare = (float)Math.Pow(.5, .8);

    /// <summary>One OMPV splat texel (Hollow's EncodeOMPVSplatSample, OMPVCommon.hlsl): background layer in bits 0-4,
    /// foreground in 5-9, the foreground's share in 10-15 (0..63, rounded here where Hollow truncates).</summary>
    public static ushort EncodeSplat(int background, int foreground, float blend) =>
        (ushort)((background & 0x1F) | (foreground & 0x1F) << 5 | ((int)(Math.Min(1f, Math.Max(0f, blend)) * 63f + .5f) & 0x3F) << 10);

    public static (int background, int foreground, float blend) DecodeSplat(ushort v) => (v & 0x1F, (v >> 5) & 0x1F, ((v >> 10) & 0x3F) / 63f);

    /// <summary>The splat texel of per-layer weights: the two strongest layers, the lower id as background and the
    /// higher as foreground (so neighbours agree on order and the shader's all-equal fast path holds more often),
    /// blend = the foreground's share of the pair. One layer, or none: that layer (0) on its own.</summary>
    public static ushort SplatOf(float[] weights)
    {
        int a = 0, b = -1;
        for (int i = 1; i < weights.Length; i++)
            if (weights[i] > weights[a]) { b = a; a = i; }
            else if (b < 0 || weights[i] > weights[b]) b = i;
        if (b < 0 || weights[b] <= 0f) return EncodeSplat(a, a, 0f);
        int lo = Math.Min(a, b), hi = Math.Max(a, b);
        return EncodeSplat(lo, hi, weights[hi] / (weights[a] + weights[b]));
    }

    public static uint LevelBase(int d) => (uint)(((1L << (2 * d)) - 1) / 3);

    public static int NodeCount(int maxDepth) => (int)LevelBase(maxDepth + 1);

    public static uint Spread(uint x)
    {
        x &= 0x0000ffff;
        x = (x | (x << 8)) & 0x00ff00ff;
        x = (x | (x << 4)) & 0x0f0f0f0f;
        x = (x | (x << 2)) & 0x33333333;
        return (x | (x << 1)) & 0x55555555;
    }

    public static uint Compact(uint m)
    {
        m &= 0x55555555;
        m = (m | (m >> 1)) & 0x33333333;
        m = (m | (m >> 2)) & 0x0f0f0f0f;
        m = (m | (m >> 4)) & 0x00ff00ff;
        return (m | (m >> 8)) & 0x0000ffff;
    }

    public static uint Index(int d, int x, int y) => LevelBase(d) + (Spread((uint)x) | (Spread((uint)y) << 1));

    public static (int d, int x, int y) Decode(uint n)
    {
        int d = 0;
        while (d < 15 && n >= LevelBase(d + 1)) d++;
        uint m = n - LevelBase(d);
        return (d, (int)Compact(m), (int)Compact(m >> 1));
    }

    /// <summary>Levels below the root so a LOD0 patch is <paramref name="lod0Metres"/> wide (160 m: 10 m vertices).</summary>
    public static int MaxDepth(float treeMetres, float lod0Metres = 160f) => (int)Math.Round(Math.Log(treeMetres / lod0Metres, 2));

    /// <summary>A node splits when its distance is under error x this: H_px / (2 eps tan(fov_y / 2)) (tan, not Hollow's sin).</summary>
    public static float SplitFactor(float screenHeightPx, float fovYDegrees, float pixelError) =>
        (float)(screenHeightPx / (2.0 * pixelError * Math.Tan(fovYDegrees * Math.PI / 360.0)));

    /// <summary>
    /// (min, max, error) per node, 3 floats each, from the base field <paramref name="h"/> (res x res, row 0 south, metres).
    /// Vertices of a level-d patch lie every res / (16 * 2^d) texels from texel 0's centre and sample the field
    /// bilinearly, so the error is the most the field leaves that grid's bilinear, and 0 where vertices are at least
    /// as dense as texels. A parent's error is at least its children's. The map bake writes this as nodes.bytes (R8.1.9);
    /// tests/map/test_terrain_nodes.py holds the Python reference it must match.
    /// <paramref name="residual"/> (optional, residualRes x residualRes, row 0 south) is the GPU residual's 40 m amplitude
    /// in metres, mask applied (detail.rgba8 R / 127.5 x B / 255). Its bound <see cref="ResidualShare"/> x the most over
    /// a node (one texel past its edge: the shader filters it) widens the finest nodes' height range and is added to the
    /// error of every coarser node, which draws no residual (R8.1.1, R8.1.2).
    /// </summary>
    public static float[] BuildNodes(float[] h, int res, int maxDepth, float[] residual = null, int residualRes = 0)
    {
        if (h == null || res < 2 || h.Length != res * res) throw new ArgumentException("the height field is not res x res");
        if (residual != null && (residualRes < 1 || residual.Length != residualRes * residualRes)) throw new ArgumentException("the residual is not residualRes x residualRes");
        var nodes = new float[NodeCount(maxDepth) * 3];
        var bound = new float[NodeCount(maxDepth)];   // residual bound per node, metres
        int side = 1 << maxDepth;
        if (residual != null)
        {
            double rs = (double)residualRes / side;
            Parallel.For(0, side, y =>
            {
                int r0 = Math.Max(0, (int)Math.Floor(y * rs) - 1), r1 = Math.Min(residualRes - 1, (int)Math.Ceiling((y + 1) * rs));
                for (int x = 0; x < side; x++)
                {
                    int c0 = Math.Max(0, (int)Math.Floor(x * rs) - 1), c1 = Math.Min(residualRes - 1, (int)Math.Ceiling((x + 1) * rs));
                    float most = 0f;
                    for (int j = r0; j <= r1; j++)
                        for (int i = c0; i <= c1; i++) most = Math.Max(most, residual[j * residualRes + i]);
                    bound[Index(maxDepth, x, y)] = most * ResidualShare;
                }
            });
            for (int d = maxDepth - 1; d >= 0; d--)
                for (int y = 0, s = 1 << d; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        uint n = Index(d, x, y), c = Index(d + 1, 2 * x, 2 * y);
                        bound[n] = Math.Max(Math.Max(bound[c], bound[c + 1]), Math.Max(bound[c + 2], bound[c + 3]));
                    }
        }
        // The deepest level reads texels: every texel its 17 x 17 vertices interpolate between.
        double span = (double)res / side;
        Parallel.For(0, side, y =>
        {
            int z0 = (int)Math.Floor(y * span), z1 = Math.Min(res - 1, (int)Math.Ceiling((y + 1) * span));
            for (int x = 0; x < side; x++)
            {
                int x0 = (int)Math.Floor(x * span), x1 = Math.Min(res - 1, (int)Math.Ceiling((x + 1) * span));
                float lo = float.MaxValue, hi = float.MinValue;
                for (int j = z0; j <= z1; j++)
                    for (int i = x0; i <= x1; i++)
                    {
                        float v = h[j * res + i];
                        if (v < lo) lo = v;
                        if (v > hi) hi = v;
                    }
                uint n = Index(maxDepth, x, y);
                nodes[n * 3] = lo - bound[n];
                nodes[n * 3 + 1] = hi + bound[n];
            }
        });
        for (int d = maxDepth - 1; d >= 0; d--)
            for (int y = 0, s = 1 << d; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    uint n = Index(d, x, y), c = Index(d + 1, 2 * x, 2 * y);   // the 4 children are c .. c + 3
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (uint k = 0; k < 4; k++)
                    {
                        lo = Math.Min(lo, nodes[(c + k) * 3]);
                        hi = Math.Max(hi, nodes[(c + k) * 3 + 1]);
                    }
                    nodes[n * 3] = lo;
                    nodes[n * 3 + 1] = hi;
                }

        for (int d = 0; d < maxDepth; d++)
            for (uint n = LevelBase(d); n < LevelBase(d + 1); n++) nodes[n * 3 + 2] = bound[n];
        for (int d = 0; d <= maxDepth; d++)
        {
            int stride = res / (PatchQuads << d);   // texels between this level's vertices
            if (stride < 2) continue;
            int s = 1 << d, nodeTexels = stride * PatchQuads;
            int level = d;
            Parallel.For(0, s, y =>
            {
                for (int x = 0; x < s; x++)
                {
                    float worst = 0f;
                    int i1 = Math.Min(res, (x + 1) * nodeTexels), j1 = Math.Min(res, (y + 1) * nodeTexels);
                    for (int j = y * nodeTexels; j < j1; j++)
                    {
                        int ja = j - j % stride, jb = Math.Min(res - 1, ja + stride);
                        float fj = (j - ja) / (float)stride;
                        for (int i = x * nodeTexels; i < i1; i++)
                        {
                            int ia = i - i % stride, ib = Math.Min(res - 1, ia + stride);
                            float fi = (i - ia) / (float)stride;
                            float a = h[ja * res + ia], b = h[ja * res + ib], c = h[jb * res + ia], e = h[jb * res + ib];
                            float drawn = (a + (b - a) * fi) + ((c + (e - c) * fi) - (a + (b - a) * fi)) * fj;
                            float miss = Math.Abs(h[j * res + i] - drawn);
                            if (miss > worst) worst = miss;
                        }
                    }
                    nodes[Index(level, x, y) * 3 + 2] = worst + bound[Index(level, x, y)];
                }
            });
        }
        for (int d = maxDepth - 1; d >= 0; d--)
            for (int y = 0, s = 1 << d; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    uint n = Index(d, x, y), c = Index(d + 1, 2 * x, 2 * y);
                    for (uint k = 0; k < 4; k++) nodes[n * 3 + 2] = Math.Max(nodes[n * 3 + 2], nodes[(c + k) * 3 + 2]);
                }
        return nodes;
    }
}

internal static class ForestVisibilityBudget
{
    private const int Cell = 2048;
    internal const int PositionBytes = 12;

    /// <summary>Upper bound for all the clumps the native radius cull can append at once.</summary>
    internal static int VisibleCapacity(ReadOnlySpan<byte> positions, float width, float length, float reach)
    {
        int total = positions.Length / PositionBytes;
        if (positions.Length % PositionBytes != 0 || !float.IsFinite(width) || !float.IsFinite(length) ||
            width <= 0 || length <= 0 || width > MapManifest.LargeSize || length > MapManifest.LargeSize ||
            !float.IsFinite(reach) || reach <= 0 || 2d * reach >= Math.Max(width, length)) return total;

        int columns = (int)Math.Ceiling(width / Cell), rows = (int)Math.Ceiling(length / Cell);
        int stride = columns + 1;
        var sums = new int[stride * (rows + 1)];
        for (int i = 0; i < positions.Length; i += PositionBytes)
        {
            float x = ReadFloat(positions.Slice(i, 4)), z = ReadFloat(positions.Slice(i + 8, 4));
            if (!float.IsFinite(x) || !float.IsFinite(z)) return total;
            int column = Index(x, width, columns), row = Index(z, length, rows);
            sums[(row + 1) * stride + column + 1]++;
        }

        for (int row = 1; row <= rows; row++)
        for (int column = 1; column <= columns; column++)
        {
            int i = row * stride + column;
            sums[i] += sums[i - 1] + sums[i - stride] - sums[i - stride - 1];
        }

        // A diameter can straddle cell edges. Clamping outlying points only compresses the grid.
        int span = (int)Math.Ceiling(2d * reach / Cell) + 1;
        int spanX = Math.Min(span, columns), spanZ = Math.Min(span, rows);
        int peak = 0;
        for (int bottom = spanZ; bottom <= rows; bottom++)
        for (int right = spanX; right <= columns; right++)
        {
            int high = bottom * stride, low = (bottom - spanZ) * stride;
            int left = right - spanX;
            peak = Math.Max(peak, sums[high + right] - sums[high + left] - sums[low + right] + sums[low + left]);
        }
        return peak;
    }

    private static int Index(float point, float size, int cells) =>
        (int)Math.Clamp(Math.Floor(((double)point + size * .5) / Cell), 0, cells - 1);

    private static float ReadFloat(ReadOnlySpan<byte> bytes) => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));
}

/// <summary>The far LOD band of instanced scenery: a big shape is split into coarse cells, and each cell draws its
/// lod1 mesh when the camera is near the cell box and its lod2 mesh beyond, never both.</summary>
internal static class SceneryCells
{
    public const float Size = 2560f, NearBand = 950f;
    public const int MinInstances = 64;

    /// <summary>Instance indices grouped by cell, in first-seen order; every index lands in exactly one group.</summary>
    public static List<List<int>> Split(int count, Func<int, float> x, Func<int, float> z)
    {
        var groups = new List<List<int>>();
        var index = new Dictionary<(int, int), int>();
        for (int i = 0; i < count; i++)
        {
            var key = ((int)Math.Floor(x(i) / Size), (int)Math.Floor(z(i) / Size));
            if (!index.TryGetValue(key, out int g))
            {
                index.Add(key, g = groups.Count);
                groups.Add(new List<int>());
            }
            groups[g].Add(i);
        }
        return groups;
    }

    /// <summary>Whether a batch drawn in (min, max] of camera distance to its box is in its band; min 0 includes 0.</summary>
    public static bool InBand(float sqrDistance, float min, float max) =>
        (min <= 0f || sqrDistance > min * min) && sqrDistance <= max * max;
}
