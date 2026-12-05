using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Command.Domain;

internal sealed class TerrainHeightField
{
    private readonly float[] heights;
    private readonly bool[] dry;
    private readonly float half, halfZ;

    internal TerrainHeightField(float[] heights, bool[] dryLand, int side, float metresPerSample, float seaLevel, float metresPerSampleZ = 0f)
    {
        if (metresPerSampleZ == 0f) metresPerSampleZ = metresPerSample;
        if (heights == null || dryLand == null || side < 2 || heights.Length != side * side ||
            dryLand.Length != heights.Length || !(metresPerSample > 0f) || !(metresPerSampleZ > 0f))
            throw new ArgumentException("A height field needs a square sheet of samples and a mask of the same size.");
        this.heights = heights;
        dry = dryLand;
        Side = side;
        MetresPerSample = metresPerSample;
        MetresPerSampleZ = metresPerSampleZ;
        SeaLevel = seaLevel;
        half = (side - 1) * metresPerSample * .5f;
        halfZ = (side - 1) * metresPerSampleZ * .5f;
    }

    internal int Side { get; }
    internal float MetresPerSample { get; }
    internal float MetresPerSampleZ { get; }
    internal float SeaLevel { get; }

    internal float Sample(float globalX, float globalZ)
    {
        float sx = (globalX + half) / MetresPerSample, sz = (globalZ + halfZ) / MetresPerSampleZ;
        if (!(sx >= 0f && sx <= Side - 1 && sz >= 0f && sz <= Side - 1)) return SeaLevel;
        int x = Math.Min(Side - 2, (int)sx), z = Math.Min(Side - 2, (int)sz);
        float fx = sx - x, fz = sz - z;
        int at = z * Side + x;
        float a = Ground(at), b = Ground(at + 1), c = Ground(at + Side), d = Ground(at + Side + 1);
        float south = a + (b - a) * fx, north = c + (d - c) * fx;
        return south + (north - south) * fz;
    }

    internal bool IsLand(float globalX, float globalZ)
    {
        float sx = (globalX + half) / MetresPerSample, sz = (globalZ + halfZ) / MetresPerSampleZ;
        if (!(sx >= -.5f && sx < Side - .5f && sz >= -.5f && sz < Side - .5f)) return false;
        return dry[Math.Min(Side - 1, (int)(sz + .5f)) * Side + Math.Min(Side - 1, (int)(sx + .5f))];
    }

    private float Ground(int index) => dry[index] ? Math.Max(heights[index], SeaLevel) : SeaLevel;
}

internal sealed class LandCoverMasks
{
    public int Size;
    public byte[] Forest, Fields, Grass, Rock;

    public bool Valid =>
        Size > 0 && Fits(Forest) && Fits(Fields) && Fits(Grass) && Fits(Rock);

    private bool Fits(byte[] mask) => mask != null && mask.Length == Size * Size;
}

internal static class LandCover
{
    internal static readonly byte[] ForestColour = { 38, 96, 54 };
    internal static readonly byte[] FieldsColour = { 132, 120, 62 };
    internal static readonly byte[] GrassColour = { 72, 104, 80 };
    internal static readonly byte[] RockColour = { 112, 104, 98 };
    internal static readonly byte[] AridColour = { 176, 142, 88 };

    internal const float Strength = 0.6f;

    public static void Tint(byte[] rgb, int width, int height, int stride, LandCoverMasks masks, bool[] land, int samples)
    {
        if (rgb == null || width < 2 || height < 2 || stride < 3 || rgb.Length < width * height * stride) return;
        if (masks == null || !masks.Valid || land == null || samples < 2 || land.Length != samples * samples) return;

        int size = masks.Size;

        for (int y = 0; y < height; y++)
        {
            int row = y * size / height * size;
            int gz = (int)((long)y * (samples - 1) / (height - 1));
            for (int x = 0; x < width; x++)
            {
                int gx = (int)((long)x * (samples - 1) / (width - 1));
                if (!land[gz * samples + gx]) continue;

                int m = row + x * size / width;
                int covered = masks.Forest[m] + masks.Fields[m] + masks.Grass[m] + masks.Rock[m];
                float forest = masks.Forest[m] * (1.4f / 255f);
                float fields = masks.Fields[m] * (1.2f / 255f);
                float grass = masks.Grass[m] * (0.5f / 255f);
                float rock = masks.Rock[m] * (1f / 255f);
                float arid = Math.Max(0f, 1f - covered * (1.5f / 255f)) * 1.2f;
                float total = forest + fields + grass + rock + arid;
                if (total < 0.05f) continue;

                int p = (y * width + x) * stride;

                float light = 0.45f + 1.1f * (rgb[p] * 0.3f + rgb[p + 1] * 0.59f + rgb[p + 2] * 0.11f) / 255f;
                float weight = Strength * Math.Min(1f, total);
                for (int c = 0; c < 3; c++)
                {
                    float cover = (forest * ForestColour[c] + fields * FieldsColour[c] + grass * GrassColour[c] +
                                   rock * RockColour[c] + arid * AridColour[c]) / total;
                    float source = rgb[p + c];
                    rgb[p + c] = (byte)Math.Clamp(source + (cover * light - source) * weight, 0f, 255f);
                }
            }
        }
    }
}

internal static class ReliefHoles
{
    private const int Relaxations = 256;

    internal static int FillRaised(float[] heights, bool[] land, int side, float seaLevel,
        float minimumRimRise)
    {
        if (heights == null || land == null || side < 3 ||
            heights.Length != side * side || land.Length != heights.Length) return 0;
        var visited = new bool[heights.Length];
        var region = new List<int>(1024);
        var pending = new Stack<int>(1024);
        var rim = new List<float>(1024);
        int filled = 0;
        for (int start = 0; start < heights.Length; start++)
        {
            if (land[start] || visited[start]) continue;
            region.Clear();
            rim.Clear();
            bool open = false;
            visited[start] = true;
            pending.Push(start);
            while (pending.Count > 0)
            {
                int at = pending.Pop();
                region.Add(at);
                int x = at % side, z = at / side;
                if (x == 0 || z == 0 || x == side - 1 || z == side - 1) open = true;
                Visit(x > 0 ? at - 1 : -1);
                Visit(x < side - 1 ? at + 1 : -1);
                Visit(z > 0 ? at - side : -1);
                Visit(z < side - 1 ? at + side : -1);
            }
            if (open || rim.Count == 0) continue;
            rim.Sort();
            float shore = rim[rim.Count / 2];
            if (shore - seaLevel < minimumRimRise) continue;
            foreach (int at in region)
            {
                heights[at] = shore;
                land[at] = true;
            }

            for (int pass = 0; pass < Relaxations; pass++)
            foreach (int at in region)
                heights[at] = (heights[at - 1] + heights[at + 1] +
                    heights[at - side] + heights[at + side]) * .25f;
            filled += region.Count;
        }
        return filled;

        void Visit(int next)
        {
            if (next < 0) return;
            if (land[next])
            {
                rim.Add(heights[next]);
                return;
            }
            if (visited[next]) return;
            visited[next] = true;
            pending.Push(next);
        }
    }
}

internal static class ReliefLight
{
    internal const int CoastReach = 6;
    private const float Base = 158f;
    private const float Gain = 84f;
    private const float Minimum = 96f;
    private const float Maximum = 246f;
    private const float PeakLift = 16f;

    internal static byte[] CoastDistance(bool[] land, int side)
    {
        if (land == null || side < 3 || land.Length != side * side)
            return Array.Empty<byte>();
        var distance = new byte[land.Length];
        for (int i = 0; i < distance.Length; i++) distance[i] = CoastReach;
        var queue = new int[land.Length];
        int head = 0, tail = 0;
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            int at = z * side + x;
            bool medium = land[at];
            if ((x > 0 && land[at - 1] != medium) ||
                (x < side - 1 && land[at + 1] != medium) ||
                (z > 0 && land[at - side] != medium) ||
                (z < side - 1 && land[at + side] != medium))
            {
                distance[at] = 0;
                queue[tail++] = at;
            }
        }
        while (head < tail)
        {
            int at = queue[head++];
            int next = distance[at] + 1;
            if (next >= CoastReach) continue;
            int x = at % side, z = at / side;
            Relax(x > 0 ? at - 1 : -1);
            Relax(x < side - 1 ? at + 1 : -1);
            Relax(z > 0 ? at - side : -1);
            Relax(z < side - 1 ? at + side : -1);

            void Relax(int cell)
            {
                if (cell < 0 || distance[cell] != CoastReach) return;
                distance[cell] = (byte)next;
                queue[tail++] = cell;
            }
        }
        return distance;
    }

    internal static byte Shade(float facing, float slopeDrop, float heightAboveSea,
        float peakHeight, int coast, bool land)
    {
        if (float.IsNaN(facing)) facing = 0f;
        if (float.IsNaN(slopeDrop)) slopeDrop = 0f;
        if (float.IsNaN(heightAboveSea)) heightAboveSea = 0f;
        if (float.IsNaN(peakHeight)) peakHeight = 1f;
        float light = Base + Gain * Scalar.Clamp(facing, -1f, 1f);
        if (land)
        {
            light *= 1f - Math.Min(Math.Max(slopeDrop, 0f) / 40f, 1f) * .16f;
            light += PeakLift * Math.Min(Math.Max(heightAboveSea, 0f) /
                Math.Max(peakHeight, 1f), 1f);
            if (coast <= 0) light += 14f;
        }
        if (light < Minimum) return (byte)Minimum;
        if (light > Maximum) return (byte)Maximum;
        return (byte)Math.Round(light);
    }

    internal static float Ridge(float center, float west, float east, float south, float north,
        float cellXMetres, float cellZMetres, int coast, bool dryLand)
    {
        if (!dryLand || coast <= 1 || cellXMetres <= 0f || cellZMetres <= 0f ||
            !float.IsFinite(center) || !float.IsFinite(west) || !float.IsFinite(east) ||
            !float.IsFinite(south) || !float.IsFinite(north) ||
            !float.IsFinite(cellXMetres) || !float.IsFinite(cellZMetres)) return 0f;

        double sx = 160.0 / cellXMetres, sz = 160.0 / cellZMetres;
        double crest = .25 * ((2.0 * center - west - east) * sx * sx +
                              (2.0 * center - south - north) * sz * sz);
        double t = Math.Clamp((crest - 1.5) / 10.5, 0.0, 1.0);
        return (float)(t * t * (3.0 - 2.0 * t)) * Math.Min(1f, (coast - 1) * .5f);
    }
}
