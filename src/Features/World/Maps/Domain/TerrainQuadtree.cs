using System;
using System.Threading.Tasks;

namespace BoscaliSummer.Features.Maps.Domain
{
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
}
