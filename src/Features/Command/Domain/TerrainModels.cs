using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using BoscaliSummer.Core.Assets;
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

/// <summary>
/// Fills holes in the relief map's height grid: closed patches read as water but ringed by ground well above sea level
/// become smooth land instead of pits.
/// </summary>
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

/// <summary>
/// Pure shading for the 3D relief map: brightness of a ground cell from sun angle, slope, height and nearness to the coast,
/// plus how far each cell lies from the shoreline.
/// </summary>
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

/// <summary>Lossless codecs for MFD relief heightfields (.bmap: raw BMAP, delta-gzip BMZ1, or delta-LZ4 BMZ2) and
/// baked relief chart textures (.bdxt: raw BDXT, split-endpoint/index gzip BDX2, or LZ4 BDX3).</summary>
internal static class ReliefCodec
{
    internal const uint BmapMagic = 0x50414D42u; // "BMAP"
    internal const uint Bmz1Magic = 0x315A4D42u; // "BMZ1"
    internal const uint Bmz2Magic = 0x325A4D42u; // "BMZ2"
    internal const uint BdxtMagic = 0x54584442u; // "BDXT"
    internal const uint Bdx2Magic = 0x32584442u; // "BDX2"
    internal const uint Bdx3Magic = 0x33584442u; // "BDX3"

    internal static long Dxt1Bytes(int width, int height, int mips)
    {
        long total = 0;
        for (int level = 0; level < mips; level++)
            total += (long)((Math.Max(1, width >> level) + 3) / 4) * ((Math.Max(1, height >> level) + 3) / 4) * 8;
        return total;
    }

    internal static bool DecodeBmap(Stream stream, int expectedSide, float defaultSeaLevel,
        out float width, out float height, out float seaLevel, out ushort[] encoded)
    {
        width = height = 0f;
        seaLevel = defaultSeaLevel;
        encoded = null;
        if (stream == null || stream.Length < 16 || expectedSide < 2 || expectedSide > 16384) return false;
        using var input = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
        uint magic = input.ReadUInt32();
        if (magic != BmapMagic && magic != Bmz1Magic && magic != Bmz2Magic) return false;
        ushort version = input.ReadUInt16(), side = input.ReadUInt16();
        width = input.ReadSingle();
        height = input.ReadSingle();
        if (side != expectedSide || !float.IsFinite(width) || !float.IsFinite(height)) return false;

        int n = side * side;
        if (magic == BmapMagic)
        {
            if (version != 1 && version != 2) return false;
            seaLevel = version == 2 ? input.ReadSingle() : defaultSeaLevel;
            int header = version == 2 ? 20 : 16;
            if (!float.IsFinite(seaLevel) || stream.Length != header + n * 2L) return false;
            encoded = new ushort[n];
            for (int i = 0; i < n; i++) encoded[i] = input.ReadUInt16();
            return true;
        }

        // BMZ1 (gzip) / BMZ2 (BSL4 LZ4): version 2 (20-byte header) + hi/lo split zigzag 2D-avg deltas
        if (version != 2 || stream.Length <= 20) return false;
        seaLevel = input.ReadSingle();
        if (!float.IsFinite(seaLevel)) return false;
        if (magic == Bmz2Magic)
        {
            long remaining = stream.Length - stream.Position;
            if (remaining <= 0 || remaining > int.MaxValue) return false;
            int payloadLen = (int)remaining;
            int expectedRaw = n * 2;
            byte[] packed = ArrayPool<byte>.Shared.Rent(payloadLen);
            try
            {
                ReadExact(stream, packed, 0, payloadLen);
                if (!FastCodec.TryDecodeLz4(packed.AsSpan(0, payloadLen), expectedRaw, out byte[] raw) || raw.Length != expectedRaw)
                    return false;
                encoded = DecodeBmapDeltas(raw, 0, raw, n, side);
                return true;
            }
            catch (EndOfStreamException) { return false; }
            finally { ArrayPool<byte>.Shared.Return(packed); }
        }

        var hi = new byte[n];
        var lo = new byte[n];
        try
        {
            using var gz = new GZipStream(stream, CompressionMode.Decompress, true);
            ReadExact(gz, hi, 0, n);
            ReadExact(gz, lo, 0, n);
        }
        catch (InvalidDataException) { return false; }
        catch (EndOfStreamException) { return false; }

        encoded = DecodeBmapDeltas(hi, 0, lo, 0, side);
        return true;
    }

    internal static byte[] EncodeBmz1(int side, float width, float height, float seaLevel, ushort[] encoded)
    {
        if (encoded == null || side < 2 || encoded.Length != side * side)
            throw new ArgumentException("encoded must be side x side");
        int n = side * side;
        var raw = EncodeBmapDeltas(side, encoded);
        using var ms = new MemoryStream(n / 2);
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
        {
            w.Write(Bmz1Magic);
            w.Write((ushort)2);
            w.Write((ushort)side);
            w.Write(width);
            w.Write(height);
            w.Write(seaLevel);
        }
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true))
            gz.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    internal static byte[] EncodeBmz2(int side, float width, float height, float seaLevel, ushort[] encoded)
    {
        if (encoded == null || side < 2 || encoded.Length != side * side)
            throw new ArgumentException("encoded must be side x side");
        byte[] raw = EncodeBmapDeltas(side, encoded);
        byte[] packed = FastCodec.EncodeLz4(raw);
        using var ms = new MemoryStream(20 + packed.Length);
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
        {
            w.Write(Bmz2Magic);
            w.Write((ushort)2);
            w.Write((ushort)side);
            w.Write(width);
            w.Write(height);
            w.Write(seaLevel);
        }
        ms.Write(packed, 0, packed.Length);
        return ms.ToArray();
    }

    private static byte[] EncodeBmapDeltas(int side, ushort[] encoded)
    {
        int n = side * side;
        var raw = new byte[n * 2];
        for (int y = 0; y < side; y++)
        {
            int row = y * side;
            for (int x = 0; x < side; x++)
            {
                int i = row + x;
                int pred = x == 0
                    ? (y == 0 ? 0 : encoded[i - side])
                    : (y == 0 ? encoded[i - 1] : (encoded[i - 1] + encoded[i - side]) >> 1);
                int diff = unchecked((short)(encoded[i] - pred));
                ushort zz = (ushort)((diff << 1) ^ (diff >> 15));
                raw[i] = (byte)(zz >> 8);
                raw[n + i] = (byte)(zz & 0xFF);
            }
        }
        return raw;
    }

    private static ushort[] DecodeBmapDeltas(byte[] hi, int hiOffset, byte[] lo, int loOffset, int side)
    {
        int n = side * side;
        var encoded = new ushort[n];
        for (int y = 0; y < side; y++)
        {
            int row = y * side;
            for (int x = 0; x < side; x++)
            {
                int i = row + x;
                int pred = x == 0
                    ? (y == 0 ? 0 : encoded[i - side])
                    : (y == 0 ? encoded[i - 1] : (encoded[i - 1] + encoded[i - side]) >> 1);
                uint zz = ((uint)hi[hiOffset + i] << 8) | lo[loOffset + i];
                short diff = unchecked((short)((zz >> 1) ^ (uint)-(int)(zz & 1u)));
                encoded[i] = unchecked((ushort)(pred + diff));
            }
        }
        return encoded;
    }

    internal static bool DecodeBdxt(Stream stream, int expectedFormat, out int version, out int mips,
        out int width, out int height, out byte[] rangeBytes, out byte[] rawDxt1)
    {
        version = mips = width = height = 0;
        rangeBytes = null;
        rawDxt1 = null;
        if (stream == null || stream.Length < 20) return false;
        using var input = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
        uint magic = input.ReadUInt32();
        if (magic != BdxtMagic && magic != Bdx2Magic && magic != Bdx3Magic) return false;
        version = input.ReadUInt16();
        if (version != 1 && version != 2) return false;
        mips = input.ReadUInt16();
        width = input.ReadInt32();
        height = input.ReadInt32();
        int format = input.ReadInt32();
        if (format != expectedFormat || width < 4 || height < 4 || width > 4096 || height > 4096 || mips < 1 || mips > 13)
            return false;
        long expectedBytes = Dxt1Bytes(width, height, mips);
        int header = version == 2 ? 26 : 20;
        if (stream.Length < header) return false;
        if (version == 2) rangeBytes = input.ReadBytes(6);

        if (magic == BdxtMagic)
        {
            if (stream.Length - header != expectedBytes) return false;
            rawDxt1 = input.ReadBytes((int)expectedBytes);
            return rawDxt1.Length == expectedBytes;
        }

        // BDX2 (gzip) / BDX3 (BSL4 LZ4): split 4-byte endpoints + 4-byte indices across all DXT1 blocks
        if (expectedBytes % 8 != 0) return false;
        byte[] split;
        if (magic == Bdx3Magic)
        {
            long remaining = stream.Length - stream.Position;
            if (remaining <= 0 || remaining > int.MaxValue) return false;
            int payloadLen = (int)remaining;
            byte[] packed = ArrayPool<byte>.Shared.Rent(payloadLen);
            try
            {
                ReadExact(stream, packed, 0, payloadLen);
                if (!FastCodec.TryDecodeLz4(packed.AsSpan(0, payloadLen), (int)expectedBytes, out split)
                    || split.Length != expectedBytes)
                    return false;
            }
            catch (EndOfStreamException) { return false; }
            finally { ArrayPool<byte>.Shared.Return(packed); }
        }
        else
        {
            split = new byte[expectedBytes];
            try
            {
                using var gz = new GZipStream(stream, CompressionMode.Decompress, true);
                ReadExact(gz, split, 0, (int)expectedBytes);
            }
            catch (InvalidDataException) { return false; }
            catch (EndOfStreamException) { return false; }
        }

        rawDxt1 = new byte[expectedBytes];
        int blocks = (int)(expectedBytes / 8);
        int idxBase = blocks * 4;
        for (int b = 0; b < blocks; b++)
        {
            int s = b * 4, d = b * 8;
            rawDxt1[d] = split[s];
            rawDxt1[d + 1] = split[s + 1];
            rawDxt1[d + 2] = split[s + 2];
            rawDxt1[d + 3] = split[s + 3];
            rawDxt1[d + 4] = split[idxBase + s];
            rawDxt1[d + 5] = split[idxBase + s + 1];
            rawDxt1[d + 6] = split[idxBase + s + 2];
            rawDxt1[d + 7] = split[idxBase + s + 3];
        }
        return true;
    }

    internal static byte[] EncodeBdx2(int version, int mips, int width, int height, int format,
        byte[] rangeBytes, byte[] rawDxt1)
    {
        if (rawDxt1 == null || rawDxt1.Length % 8 != 0 || (version == 2 && (rangeBytes == null || rangeBytes.Length != 6)))
            throw new ArgumentException("invalid DXT1 payload or range header");
        byte[] split = SplitDxt1(rawDxt1);
        using var ms = new MemoryStream(rawDxt1.Length / 2);
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
        {
            w.Write(Bdx2Magic);
            w.Write((ushort)version);
            w.Write((ushort)mips);
            w.Write(width);
            w.Write(height);
            w.Write(format);
            if (version == 2) w.Write(rangeBytes, 0, 6);
        }
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true))
            gz.Write(split, 0, split.Length);
        return ms.ToArray();
    }

    internal static byte[] EncodeBdx3(int version, int mips, int width, int height, int format,
        byte[] rangeBytes, byte[] rawDxt1)
    {
        if (rawDxt1 == null || rawDxt1.Length % 8 != 0 || (version == 2 && (rangeBytes == null || rangeBytes.Length != 6)))
            throw new ArgumentException("invalid DXT1 payload or range header");
        byte[] split = SplitDxt1(rawDxt1);
        byte[] packed = FastCodec.EncodeLz4(split);
        using var ms = new MemoryStream(26 + packed.Length);
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
        {
            w.Write(Bdx3Magic);
            w.Write((ushort)version);
            w.Write((ushort)mips);
            w.Write(width);
            w.Write(height);
            w.Write(format);
            if (version == 2) w.Write(rangeBytes, 0, 6);
        }
        ms.Write(packed, 0, packed.Length);
        return ms.ToArray();
    }

    private static byte[] SplitDxt1(byte[] rawDxt1)
    {
        int blocks = rawDxt1.Length / 8;
        var split = new byte[rawDxt1.Length];
        int idxBase = blocks * 4;
        for (int b = 0; b < blocks; b++)
        {
            int s = b * 8, d = b * 4;
            split[d] = rawDxt1[s];
            split[d + 1] = rawDxt1[s + 1];
            split[d + 2] = rawDxt1[s + 2];
            split[d + 3] = rawDxt1[s + 3];
            split[idxBase + d] = rawDxt1[s + 4];
            split[idxBase + d + 1] = rawDxt1[s + 5];
            split[idxBase + d + 2] = rawDxt1[s + 6];
            split[idxBase + d + 3] = rawDxt1[s + 7];
        }
        return split;
    }

    private static void ReadExact(Stream stream, byte[] buffer, int offset, int count)
    {
        int read = 0;
        while (read < count)
        {
            int n = stream.Read(buffer, offset + read, count - read);
            if (n <= 0) throw new EndOfStreamException("unexpected end of compressed stream");
            read += n;
        }
    }
}
