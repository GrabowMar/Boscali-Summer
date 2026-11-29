using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Maps.Domain
{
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
            for (int r = 0; r < rows; r++)
            {
                int j = Math.Min(row0 + r, Res - 1) * Res;
                for (int i = 0; i < side; i++) band[r, i] = Samples[j + Math.Min(i, Res - 1)] / 65535f;
            }
            return band;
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
}
