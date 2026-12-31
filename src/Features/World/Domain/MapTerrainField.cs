using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using BoscaliSummer.Core.Assets;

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

    /// <summary>Texels per collider cell. Unity heightmaps stop at 4097 vertices, so a bake finer than 4096 texels a side
    /// collides on every second (or fourth) texel centre.</summary>
    // shortcut: one TerrainCollider at a texel stride (20 m cells under the 8192 x 10 m bakes); tile 2x2 colliders if ground units visibly float or sink.
    public int ColliderStep => Math.Max(1, (Res + 4095) / 4096);

    /// <summary>The collider's cell size in metres.</summary>
    public float ColliderCell => Cell * ColliderStep;

    /// <summary>The TerrainCollider's heightmap side: one vertex per collided texel centre plus a replicated last row and column.</summary>
    public int ColliderSide => (Res + ColliderStep - 1) / ColliderStep + 1;

    /// <summary>Rows <paramref name="row0"/> .. +<paramref name="rows"/> of the collider's normalised heights ([z, x], 0..1 over
    /// floor .. floor + span): sample (min(i·step, res-1), min(j·step, res-1)), so the pad repeats the edge.</summary>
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
        int side = ColliderSide, step = ColliderStep;
        rows = Math.Min(rows, side - row0);
        for (int r = 0; r < rows; r++)
        {
            int j = Math.Min((row0 + r) * step, Res - 1) * Res;
            for (int i = 0; i < side; i++) band[r, i] = Samples[j + Math.Min(i * step, Res - 1)] / 65535f;
        }
    }

    /// <summary>
    /// The collider's hole cells of map.json's <c>terrain.holes</c> (5 floats each: centre x, z, half x, z, yaw degrees; a negative half x is an ellipse):
    /// cell (i, j) lies between vertices i, i + 1 and j, j + 1 and is a hole when its centre is inside a box. One rectangle
    /// of cells per box, <c>true</c> = surface, as TerrainData.SetHoles takes it.
    /// </summary>
    public List<(int i0, int j0, bool[,] surface)> HoleCells(float[] holes)
    {
        var found = new List<(int, int, bool[,])>();
        float cell = ColliderCell;
        int last = ColliderSide - 2;
        for (int h = 0; holes != null && h + 4 < holes.Length; h += 5)
        {
            float cx = holes[h], cz = holes[h + 1], hx = holes[h + 2], hz = holes[h + 3], yaw = holes[h + 4] * (float)Math.PI / 180f;
            float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw), reach = (float)Math.Sqrt(hx * hx + hz * hz);
            int i0 = Math.Max(0, (int)Math.Floor((cx - reach - Origin) / cell) - 1), i1 = Math.Min(last, (int)Math.Ceiling((cx + reach - Origin) / cell) + 1);
            int j0 = Math.Max(0, (int)Math.Floor((cz - reach - Origin) / cell) - 1), j1 = Math.Min(last, (int)Math.Ceiling((cz + reach - Origin) / cell) + 1);
            if (i1 < i0 || j1 < j0) continue;
            var surface = new bool[j1 - j0 + 1, i1 - i0 + 1];
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    float dx = Origin + (i + .5f) * cell - cx, dz = Origin + (j + .5f) * cell - cz;
                    float u = dx * cos + dz * sin, v = dz * cos - dx * sin;   // into the box's frame, turned as TerrainLook.hlsl BS_ClipHoles turns it (yaw counter-clockwise)
                    surface[j - j0, i - i0] = !(hx < 0f ? u * u / (hx * hx) + v * v / (hz * hz) <= 1f : Math.Abs(u) <= hx && Math.Abs(v) <= hz);
                }
            found.Add((i0, j0, surface));
        }
        return found;
    }

    /// <summary>Derives the 513x513 MFD relief heightfield directly from the map's base height field: max ground in each
    /// Res/512 block, edge-padded to 513, encoded as 0 for sea/below-zero else clamp(round(h / 0.25) + 1, 1, 65535).
    /// The field is square over <paramref name="mapX"/>; on a wider-than-tall map the grid spans mapX x mapY, so only the
    /// middle mapY of the field's rows is read (the rows beyond are deep sea).</summary>
    public ushort[] BuildRelief513(float mapX = 0f, float mapY = 0f)
    {
        const int blocks = 512;
        const int side = 513;
        var encoded = new ushort[side * side];
        double stepX = (double)Res / blocks;
        double rows = mapX > 0f && mapY > 0f && mapY < mapX ? Res * (double)mapY / mapX : Res;
        double stepZ = rows / blocks, rowBase = (Res - rows) / 2;
        float invScale = Span / 65535f;
        for (int bz = 0; bz < blocks; bz++)
        {
            int z0 = Math.Min((int)Math.Floor(rowBase + bz * stepZ), Res - 1);
            int z1 = Math.Min(Math.Max(z0 + 1, (int)Math.Floor(rowBase + (bz + 1) * stepZ)), Res);
            int rowOff = bz * side;
            for (int bx = 0; bx < blocks; bx++)
            {
                int x0 = Math.Min((int)Math.Floor(bx * stepX), Res - 1);
                int x1 = Math.Min(Math.Max(x0 + 1, (int)Math.Floor((bx + 1) * stepX)), Res);
                ushort bestRaw = 0;
                for (int z = z0; z < z1; z++)
                {
                    int srcRow = z * Res;
                    for (int x = x0; x < x1; x++)
                    {
                        ushort v = Samples[srcRow + x];
                        if (v > bestRaw) bestRaw = v;
                    }
                }
                float top = bestRaw * invScale + Floor;
                if (top > 0f)
                {
                    int q = (int)Math.Round(top / 0.25f) + 1;
                    encoded[rowOff + bx] = (ushort)(q < 1 ? 1 : q > 65535 ? 65535 : q);
                }
            }
            encoded[rowOff + blocks] = encoded[rowOff + blocks - 1];
        }
        Array.Copy(encoded, (blocks - 1) * side, encoded, blocks * side, side);
        return encoded;
    }
}

/// <summary>Lossless codec for the GPU terrain's R16 heightfield (magic BSHG v1/v2):
/// v1 uses 2D-average predictor; v2 uses clamped 2D planar predictor (L + U - UL).
/// Both apply zigzag + hi/lo byte split + raw Deflate (or LZ4).</summary>
public static class MapHeightCodec
{
    public const uint Magic = 0x47485342u; // "BSHG"
    public const ushort Version = 1;
    public const ushort VersionPlanar = 2;
    public const int HeaderBytes = 16;

    public static bool IsCompressed(byte[] bytes) =>
        bytes != null && bytes.Length >= HeaderBytes && ReadUInt32(bytes, 0) == Magic;

    private static int Predict(ushort[] samples, int res, int x, int y, int idx, ushort version)
    {
        if (x == 0) return y == 0 ? 0 : samples[idx - res];
        if (y == 0) return samples[idx - 1];
        int left = samples[idx - 1];
        int up = samples[idx - res];
        if (version == VersionPlanar)
        {
            int p = left + up - samples[idx - res - 1];
            return p < 0 ? 0 : p > 65535 ? 65535 : p;
        }
        return (left + up) >> 1;
    }

    public static byte[] EncodeR16(ushort[] samples, int res) => EncodeR16WithVersion(samples, res, Version);

    public static byte[] EncodeR16Planar(ushort[] samples, int res) => EncodeR16WithVersion(samples, res, VersionPlanar);

    private static byte[] EncodeR16WithVersion(ushort[] samples, int res, ushort version)
    {
        if (samples == null || res < 2 || samples.Length != res * res)
            throw new ArgumentException("samples must be res x res");
        int n = res * res;
        var raw = new byte[n * 2];
        for (int y = 0; y < res; y++)
        {
            int row = y * res;
            for (int x = 0; x < res; x++)
            {
                int i = row + x;
                int pred = Predict(samples, res, x, y, i, version);
                int diff = unchecked((short)(samples[i] - pred));
                ushort zz = (ushort)((diff << 1) ^ (diff >> 15));
                raw[i] = (byte)(zz >> 8);
                raw[n + i] = (byte)(zz & 0xFF);
            }
        }
        byte[] compressed = FastCodec.EncodeLz4(raw);
        var output = new byte[HeaderBytes + compressed.Length];
        WriteUInt32(output, 0, Magic);
        WriteUInt16(output, 4, version);
        WriteUInt16(output, 6, 0);
        WriteInt32(output, 8, res);
        WriteInt32(output, 12, compressed.Length);
        Buffer.BlockCopy(compressed, 0, output, HeaderBytes, compressed.Length);
        return output;
    }

    public static ushort[] DecodeR16(byte[] bytes, out int res)
    {
        if (!IsCompressed(bytes)) throw new InvalidDataException("not a BSHG height asset");
        ushort version = ReadUInt16(bytes, 4);
        res = ReadInt32(bytes, 8);
        int payload = ReadInt32(bytes, 12);
        if ((version != Version && version != VersionPlanar) || res < 2 || res > 16384 || payload <= 0 || HeaderBytes + payload > bytes.Length)
            throw new InvalidDataException("invalid BSHG height header");
        int n = res * res;
        var samples = new ushort[n];
        ReadOnlySpan<byte> payloadSpan = bytes.AsSpan(HeaderBytes, payload);
        if (FastCodec.IsLz4(payloadSpan))
        {
            int expected = n * 2;
            if (!FastCodec.TryDecodeLz4(payloadSpan, expected, out byte[] raw) || raw.Length != expected)
                throw new InvalidDataException("invalid BSHG LZ4 payload");
            for (int y = 0, idx = 0; y < res; y++)
            {
                for (int x = 0; x < res; x++, idx++)
                {
                    int pred = Predict(samples, res, x, y, idx, version);
                    uint zz = ((uint)raw[idx] << 8) | raw[n + idx];
                    short diff = unchecked((short)((zz >> 1) ^ (uint)-(int)(zz & 1u)));
                    samples[idx] = unchecked((ushort)(pred + diff));
                }
            }
            return samples;
        }
        var hi = new byte[n];
        using (var ms = new MemoryStream(bytes, HeaderBytes, payload, false))
        using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
        {
            ReadExact(ds, hi, 0, n);
            var loChunk = new byte[65536];
            int idx = 0;
            while (idx < n)
            {
                int want = Math.Min(loChunk.Length, n - idx);
                ReadExact(ds, loChunk, 0, want);
                for (int k = 0; k < want; k++, idx++)
                {
                    int x = idx % res;
                    int y = idx / res;
                    int pred = Predict(samples, res, x, y, idx, version);
                    uint zz = ((uint)hi[idx] << 8) | loChunk[k];
                    short diff = unchecked((short)((zz >> 1) ^ (uint)-(int)(zz & 1u)));
                    samples[idx] = unchecked((ushort)(pred + diff));
                }
            }
        }
        return samples;
    }

    internal static void ReadExact(Stream stream, byte[] buffer, int offset, int count)
    {
        int read = 0;
        while (read < count)
        {
            int n = stream.Read(buffer, offset + read, count - read);
            if (n <= 0) throw new EndOfStreamException("unexpected end of compressed stream");
            read += n;
        }
    }

    internal static uint ReadUInt32(byte[] b, int o) =>
        (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));

    internal static ushort ReadUInt16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));

    internal static int ReadInt32(byte[] b, int o) => unchecked((int)ReadUInt32(b, o));

    internal static float ReadSingle(byte[] b, int o) => BitConverter.ToSingle(b, o);

    internal static void WriteUInt32(byte[] b, int o, uint v)
    {
        b[o] = (byte)v;
        b[o + 1] = (byte)(v >> 8);
        b[o + 2] = (byte)(v >> 16);
        b[o + 3] = (byte)(v >> 24);
    }

    internal static void WriteUInt16(byte[] b, int o, ushort v)
    {
        b[o] = (byte)v;
        b[o + 1] = (byte)(v >> 8);
    }

    internal static void WriteInt32(byte[] b, int o, int v) => WriteUInt32(b, o, unchecked((uint)v));

    internal static void WriteSingle(byte[] b, int o, float v) =>
        WriteUInt32(b, o, unchecked((uint)BitConverter.SingleToInt32Bits(v)));
}

/// <summary>Compact forest/plant position codec (magic BSF1 v1/v2):
/// v1 omits Y (reconstructed from TerrainField.Height - sink), quantizes XZ to 12.5 cm, sorts in 16 m strip bands,
/// delta + zigzag + 4-lane byte split + raw Deflate (or LZ4).
/// v2 stores full 3D XYZ quantized to `scale` (default 12.5 cm), 12 byte-split delta+zigzag planes (dx0..3, dy0..3, dz0..3).</summary>
public static class MapForestCodec
{
    public const uint Magic = 0x31465342u; // "BSF1"
    public const ushort Version = 1;
    public const ushort Version3D = 2;
    public const int HeaderBytes = 20;
    public const float DefaultScale = 0.125f;

    public static bool IsCompressed(byte[] bytes) =>
        bytes != null && bytes.Length >= HeaderBytes && MapHeightCodec.ReadUInt32(bytes, 0) == Magic;

    public static int Count(byte[] bytes)
    {
        if (bytes == null) return 0;
        if (IsCompressed(bytes))
        {
            ushort ver = MapHeightCodec.ReadUInt16(bytes, 4);
            if (ver != Version && ver != Version3D) return 0;
            int n = MapHeightCodec.ReadInt32(bytes, 8);
            return n >= 0 ? n : 0;
        }
        return bytes.Length % 12 == 0 ? bytes.Length / 12 : 0;
    }

    public static byte[] EncodePositions(float[] xz, int count, float sink, float scale = DefaultScale)
    {
        if (count < 0 || (count > 0 && (xz == null || xz.Length < count * 2)) || !(scale > 0f))
            throw new ArgumentException("invalid forest positions");
        var pts = new (int qx, int qz)[count];
        double inv = 1.0 / scale;
        for (int i = 0; i < count; i++)
            pts[i] = ((int)Math.Round(xz[i * 2] * inv), (int)Math.Round(xz[i * 2 + 1] * inv));
        Array.Sort(pts, (a, b) =>
        {
            int bandA = a.qz >> 7, bandB = b.qz >> 7;
            if (bandA != bandB) return bandA.CompareTo(bandB);
            if (a.qx != b.qx) return a.qx.CompareTo(b.qx);
            return a.qz.CompareTo(b.qz);
        });
        var planes = new byte[count * 8];
        int prevX = 0, prevZ = 0;
        for (int i = 0; i < count; i++)
        {
            int dx = pts[i].qx - prevX;
            int dz = pts[i].qz - prevZ;
            prevX = pts[i].qx;
            prevZ = pts[i].qz;
            uint ux = unchecked((uint)((dx << 1) ^ (dx >> 31)));
            uint uz = unchecked((uint)((dz << 1) ^ (dz >> 31)));
            planes[i] = (byte)ux;
            planes[count + i] = (byte)(ux >> 8);
            planes[count * 2 + i] = (byte)(ux >> 16);
            planes[count * 3 + i] = (byte)(ux >> 24);
            planes[count * 4 + i] = (byte)uz;
            planes[count * 5 + i] = (byte)(uz >> 8);
            planes[count * 6 + i] = (byte)(uz >> 16);
            planes[count * 7 + i] = (byte)(uz >> 24);
        }
        byte[] compressed = FastCodec.EncodeLz4(planes);
        var output = new byte[HeaderBytes + compressed.Length];
        MapHeightCodec.WriteUInt32(output, 0, Magic);
        MapHeightCodec.WriteUInt16(output, 4, Version);
        MapHeightCodec.WriteUInt16(output, 6, 0);
        MapHeightCodec.WriteInt32(output, 8, count);
        MapHeightCodec.WriteSingle(output, 12, sink);
        MapHeightCodec.WriteSingle(output, 16, scale);
        Buffer.BlockCopy(compressed, 0, output, HeaderBytes, compressed.Length);
        return output;
    }

    public static byte[] EncodePositions3D(float[] xyz, int count, float scale = DefaultScale)
    {
        if (count < 0 || (count > 0 && (xyz == null || xyz.Length < count * 3)) || !(scale > 0f))
            throw new ArgumentException("invalid 3D plant positions");
        var pts = new (int qx, int qy, int qz)[count];
        double inv = 1.0 / scale;
        for (int i = 0; i < count; i++)
            pts[i] = (
                (int)Math.Round(xyz[i * 3] * inv),
                (int)Math.Round(xyz[i * 3 + 1] * inv),
                (int)Math.Round(xyz[i * 3 + 2] * inv));
        Array.Sort(pts, (a, b) =>
        {
            int bandA = a.qz >> 7, bandB = b.qz >> 7;
            if (bandA != bandB) return bandA.CompareTo(bandB);
            if (a.qx != b.qx) return a.qx.CompareTo(b.qx);
            int cz = a.qz.CompareTo(b.qz);
            return cz != 0 ? cz : a.qy.CompareTo(b.qy);
        });
        var planes = new byte[count * 12];
        int prevX = 0, prevY = 0, prevZ = 0;
        for (int i = 0; i < count; i++)
        {
            int dx = pts[i].qx - prevX;
            int dy = pts[i].qy - prevY;
            int dz = pts[i].qz - prevZ;
            prevX = pts[i].qx;
            prevY = pts[i].qy;
            prevZ = pts[i].qz;
            uint ux = unchecked((uint)((dx << 1) ^ (dx >> 31)));
            uint uy = unchecked((uint)((dy << 1) ^ (dy >> 31)));
            uint uz = unchecked((uint)((dz << 1) ^ (dz >> 31)));
            planes[i] = (byte)ux;
            planes[count + i] = (byte)(ux >> 8);
            planes[count * 2 + i] = (byte)(ux >> 16);
            planes[count * 3 + i] = (byte)(ux >> 24);
            planes[count * 4 + i] = (byte)uy;
            planes[count * 5 + i] = (byte)(uy >> 8);
            planes[count * 6 + i] = (byte)(uy >> 16);
            planes[count * 7 + i] = (byte)(uy >> 24);
            planes[count * 8 + i] = (byte)uz;
            planes[count * 9 + i] = (byte)(uz >> 8);
            planes[count * 10 + i] = (byte)(uz >> 16);
            planes[count * 11 + i] = (byte)(uz >> 24);
        }
        byte[] compressed = FastCodec.EncodeLz4(planes);
        var output = new byte[HeaderBytes + compressed.Length];
        MapHeightCodec.WriteUInt32(output, 0, Magic);
        MapHeightCodec.WriteUInt16(output, 4, Version3D);
        MapHeightCodec.WriteUInt16(output, 6, 0);
        MapHeightCodec.WriteInt32(output, 8, count);
        MapHeightCodec.WriteSingle(output, 12, 0f);
        MapHeightCodec.WriteSingle(output, 16, scale);
        Buffer.BlockCopy(compressed, 0, output, HeaderBytes, compressed.Length);
        return output;
    }

    private static byte[] DecodePlanes(byte[] bytes, out ushort version, out int count, out float sink, out float scale)
    {
        if (!IsCompressed(bytes)) throw new InvalidDataException("not a BSF1 forest asset");
        version = MapHeightCodec.ReadUInt16(bytes, 4);
        count = MapHeightCodec.ReadInt32(bytes, 8);
        sink = MapHeightCodec.ReadSingle(bytes, 12);
        scale = MapHeightCodec.ReadSingle(bytes, 16);
        if ((version != Version && version != Version3D) || count < 0 || count > 16_000_000 || !(scale > 0f))
            throw new InvalidDataException("invalid BSF1 forest header");
        if (count == 0) return Array.Empty<byte>();
        int expected = checked(count * (version == Version3D ? 12 : 8));
        byte[] planes;
        ReadOnlySpan<byte> payloadSpan = bytes.AsSpan(HeaderBytes, bytes.Length - HeaderBytes);
        if (FastCodec.IsLz4(payloadSpan))
        {
            if (!FastCodec.TryDecodeLz4(payloadSpan, expected, out planes) || planes.Length != expected)
                throw new InvalidDataException("invalid BSF1 LZ4 payload");
        }
        else
        {
            planes = new byte[expected];
            using var ms = new MemoryStream(bytes, HeaderBytes, bytes.Length - HeaderBytes, false);
            using var ds = new DeflateStream(ms, CompressionMode.Decompress);
            MapHeightCodec.ReadExact(ds, planes, 0, planes.Length);
        }
        return planes;
    }

    public static float[] DecodeXZ(byte[] bytes, out int count, out float sink)
    {
        byte[] planes = DecodePlanes(bytes, out ushort version, out count, out sink, out float scale);
        if (count == 0) return Array.Empty<float>();
        int zOff = version == Version3D ? count * 8 : count * 4;
        if (version == Version3D) sink = 0f;
        var xz = new float[count * 2];
        int qx = 0, qz = 0;
        for (int i = 0; i < count; i++)
        {
            uint ux = (uint)(planes[i] | (planes[count + i] << 8) | (planes[count * 2 + i] << 16) | (planes[count * 3 + i] << 24));
            uint uz = (uint)(planes[zOff + i] | (planes[zOff + count + i] << 8) | (planes[zOff + count * 2 + i] << 16) | (planes[zOff + count * 3 + i] << 24));
            qx += unchecked((int)((ux >> 1) ^ (uint)-(int)(ux & 1u)));
            qz += unchecked((int)((uz >> 1) ^ (uint)-(int)(uz & 1u)));
            xz[i * 2] = qx * scale;
            xz[i * 2 + 1] = qz * scale;
        }
        return xz;
    }

    public static float[] DecodeXYZ(byte[] bytes, TerrainField field, out int count)
    {
        byte[] planes = DecodePlanes(bytes, out ushort version, out count, out float sink, out float scale);
        if (count == 0) return Array.Empty<float>();
        var xyz = new float[count * 3];
        if (version == Version3D)
        {
            int qx = 0, qy = 0, qz = 0;
            for (int i = 0; i < count; i++)
            {
                uint ux = (uint)(planes[i] | (planes[count + i] << 8) | (planes[count * 2 + i] << 16) | (planes[count * 3 + i] << 24));
                uint uy = (uint)(planes[count * 4 + i] | (planes[count * 5 + i] << 8) | (planes[count * 6 + i] << 16) | (planes[count * 7 + i] << 24));
                uint uz = (uint)(planes[count * 8 + i] | (planes[count * 9 + i] << 8) | (planes[count * 10 + i] << 16) | (planes[count * 11 + i] << 24));
                qx += unchecked((int)((ux >> 1) ^ (uint)-(int)(ux & 1u)));
                qy += unchecked((int)((uy >> 1) ^ (uint)-(int)(uy & 1u)));
                qz += unchecked((int)((uz >> 1) ^ (uint)-(int)(uz & 1u)));
                xyz[i * 3] = qx * scale;
                xyz[i * 3 + 1] = qy * scale;
                xyz[i * 3 + 2] = qz * scale;
            }
            return xyz;
        }
        int qx1 = 0, qz1 = 0;
        for (int i = 0; i < count; i++)
        {
            uint ux = (uint)(planes[i] | (planes[count + i] << 8) | (planes[count * 2 + i] << 16) | (planes[count * 3 + i] << 24));
            uint uz = (uint)(planes[count * 4 + i] | (planes[count * 5 + i] << 8) | (planes[count * 6 + i] << 16) | (planes[count * 7 + i] << 24));
            qx1 += unchecked((int)((ux >> 1) ^ (uint)-(int)(ux & 1u)));
            qz1 += unchecked((int)((uz >> 1) ^ (uint)-(int)(uz & 1u)));
            float x = qx1 * scale, z = qz1 * scale;
            xyz[i * 3] = x;
            xyz[i * 3 + 1] = (field != null ? field.Height(x, z) : 0f) - sink;
            xyz[i * 3 + 2] = z;
        }
        return xyz;
    }
}

/// <summary>Order-preserving compact scenery placement codec (magic BSS1 v1): 6.25 cm delta-XZ, u16 scale (x1000),
/// seated-on-terrain Y bitmask + exact float32 Y only for unseated props, byte-split + raw Deflate.</summary>
public static class MapSceneryCodec
{
    public const uint Magic = 0x31535342u; // "BSS1"
    public const ushort Version = 1;
    public const int HeaderBytes = 16;
    public const float DefaultStep = 0.0625f;

    public static bool IsCompressed(byte[] bytes) =>
        bytes != null && bytes.Length >= HeaderBytes && MapHeightCodec.ReadUInt32(bytes, 0) == Magic;

    public static int Count(byte[] bytes)
    {
        if (bytes == null) return 0;
        if (IsCompressed(bytes))
        {
            if (MapHeightCodec.ReadUInt16(bytes, 4) != Version) return 0;
            int n = MapHeightCodec.ReadInt32(bytes, 8);
            return n >= 0 ? n : 0;
        }
        return bytes.Length / 20;
    }

    public static byte[] EncodeFromRaw20(byte[] raw20, TerrainField field, float xzStep = DefaultStep)
    {
        if (raw20 == null || raw20.Length % 20 != 0 || !(xzStep > 0f))
            throw new ArgumentException("invalid raw scenery buffer");
        int count = raw20.Length / 20;
        var kind = new byte[count];
        var variant = new byte[count];
        var yawLo = new byte[count];
        var yawHi = new byte[count];
        var scaleLo = new byte[count];
        var scaleHi = new byte[count];
        var seatedMask = new byte[(count + 7) / 8];
        var unseatedY = new List<float>(count / 4);
        var dxPlanes = new byte[count * 4];
        var dzPlanes = new byte[count * 4];
        double inv = 1.0 / xzStep;
        float seatTol = field != null ? Math.Max(0.06f, field.Span / 65535f * 1.5f) : 0f;
        int prevX = 0, prevZ = 0;
        for (int i = 0; i < count; i++)
        {
            int at = i * 20;
            float x = BitConverter.ToSingle(raw20, at);
            float y = BitConverter.ToSingle(raw20, at + 4);
            float z = BitConverter.ToSingle(raw20, at + 8);
            float sc = BitConverter.ToSingle(raw20, at + 12);
            kind[i] = raw20[at + 16];
            variant[i] = raw20[at + 17];
            yawLo[i] = raw20[at + 18];
            yawHi[i] = raw20[at + 19];
            int qScale = (int)Math.Round(sc * 1000f);
            if (qScale < 0) qScale = 0;
            else if (qScale > 65535) qScale = 65535;
            scaleLo[i] = (byte)qScale;
            scaleHi[i] = (byte)(qScale >> 8);
            int qx = (int)Math.Round(x * inv);
            int qz = (int)Math.Round(z * inv);
            int dx = qx - prevX, dz = qz - prevZ;
            prevX = qx; prevZ = qz;
            uint ux = unchecked((uint)((dx << 1) ^ (dx >> 31)));
            uint uz = unchecked((uint)((dz << 1) ^ (dz >> 31)));
            dxPlanes[i] = (byte)ux;
            dxPlanes[count + i] = (byte)(ux >> 8);
            dxPlanes[count * 2 + i] = (byte)(ux >> 16);
            dxPlanes[count * 3 + i] = (byte)(ux >> 24);
            dzPlanes[i] = (byte)uz;
            dzPlanes[count + i] = (byte)(uz >> 8);
            dzPlanes[count * 2 + i] = (byte)(uz >> 16);
            dzPlanes[count * 3 + i] = (byte)(uz >> 24);
            // Match TerrainField.Seat using the exact decoded (qx*step, qz*step) cell check so decode is deterministic.
            if (field != null && Math.Abs(y - field.Nearest(x, z)) <= seatTol)
                seatedMask[i >> 3] |= (byte)(1 << (i & 7));
            else
                unseatedY.Add(y);
        }
        int uCount = unseatedY.Count;
        var yPlanes = new byte[uCount * 4];
        for (int i = 0; i < uCount; i++)
        {
            byte[] fb = BitConverter.GetBytes(unseatedY[i]);
            yPlanes[i] = fb[0];
            yPlanes[uCount + i] = fb[1];
            yPlanes[uCount * 2 + i] = fb[2];
            yPlanes[uCount * 3 + i] = fb[3];
        }
        var uHeader = new byte[4];
        MapHeightCodec.WriteInt32(uHeader, 0, uCount);
        int rawLength = 4 + count * 14 + seatedMask.Length + yPlanes.Length;
        var raw = new byte[rawLength];
        int pos = 0;
        Buffer.BlockCopy(uHeader, 0, raw, pos, 4); pos += 4;
        Buffer.BlockCopy(kind, 0, raw, pos, count); pos += count;
        Buffer.BlockCopy(variant, 0, raw, pos, count); pos += count;
        Buffer.BlockCopy(yawLo, 0, raw, pos, count); pos += count;
        Buffer.BlockCopy(yawHi, 0, raw, pos, count); pos += count;
        Buffer.BlockCopy(scaleLo, 0, raw, pos, count); pos += count;
        Buffer.BlockCopy(scaleHi, 0, raw, pos, count); pos += count;
        Buffer.BlockCopy(seatedMask, 0, raw, pos, seatedMask.Length); pos += seatedMask.Length;
        Buffer.BlockCopy(yPlanes, 0, raw, pos, yPlanes.Length); pos += yPlanes.Length;
        Buffer.BlockCopy(dxPlanes, 0, raw, pos, dxPlanes.Length); pos += dxPlanes.Length;
        Buffer.BlockCopy(dzPlanes, 0, raw, pos, dzPlanes.Length);
        byte[] compressed = FastCodec.EncodeLz4(raw);
        var output = new byte[HeaderBytes + compressed.Length];
        MapHeightCodec.WriteUInt32(output, 0, Magic);
        MapHeightCodec.WriteUInt16(output, 4, Version);
        MapHeightCodec.WriteUInt16(output, 6, 0);
        MapHeightCodec.WriteInt32(output, 8, count);
        MapHeightCodec.WriteSingle(output, 12, xzStep);
        Buffer.BlockCopy(compressed, 0, output, HeaderBytes, compressed.Length);
        return output;
    }

    public static void DecodeToArrays(byte[] bytes, TerrainField field, out float[] x, out float[] y, out float[] z,
        out float[] scale, out byte[] kind, out byte[] variant, out ushort[] yaw, out int seated)
    {
        if (!IsCompressed(bytes)) throw new InvalidDataException("not a BSS1 scenery asset");
        ushort version = MapHeightCodec.ReadUInt16(bytes, 4);
        int count = MapHeightCodec.ReadInt32(bytes, 8);
        float step = MapHeightCodec.ReadSingle(bytes, 12);
        if (version != Version || count < 0 || count > 4_000_000 || !(step > 0f))
            throw new InvalidDataException("invalid BSS1 scenery header");
        x = new float[count];
        y = new float[count];
        z = new float[count];
        scale = new float[count];
        kind = new byte[count];
        variant = new byte[count];
        yaw = new ushort[count];
        seated = 0;
        if (count == 0) return;

        var uHeader = new byte[4];
        var yawLo = new byte[count];
        var yawHi = new byte[count];
        var scaleLo = new byte[count];
        var scaleHi = new byte[count];
        var seatedMask = new byte[(count + 7) / 8];
        byte[] yPlanes;
        var dxPlanes = new byte[count * 4];
        var dzPlanes = new byte[count * 4];
        int uCount;
        ReadOnlySpan<byte> payloadSpan = bytes.AsSpan(HeaderBytes, bytes.Length - HeaderBytes);
        if (FastCodec.IsLz4(payloadSpan))
        {
            int maxRaw = 4 + checked(count * 14) + seatedMask.Length + checked(count * 4);
            if (!FastCodec.TryDecodeLz4(payloadSpan, maxRaw, out byte[] raw) || raw.Length < 4)
                throw new InvalidDataException("invalid BSS1 LZ4 payload");
            uCount = MapHeightCodec.ReadInt32(raw, 0);
            if (uCount < 0 || uCount > count) throw new InvalidDataException("invalid BSS1 unseated count");
            int exactRaw = 4 + count * 14 + seatedMask.Length + uCount * 4;
            if (raw.Length != exactRaw) throw new InvalidDataException("invalid BSS1 LZ4 payload length");
            int pos = 4;
            Buffer.BlockCopy(raw, pos, kind, 0, count); pos += count;
            Buffer.BlockCopy(raw, pos, variant, 0, count); pos += count;
            Buffer.BlockCopy(raw, pos, yawLo, 0, count); pos += count;
            Buffer.BlockCopy(raw, pos, yawHi, 0, count); pos += count;
            Buffer.BlockCopy(raw, pos, scaleLo, 0, count); pos += count;
            Buffer.BlockCopy(raw, pos, scaleHi, 0, count); pos += count;
            Buffer.BlockCopy(raw, pos, seatedMask, 0, seatedMask.Length); pos += seatedMask.Length;
            yPlanes = new byte[uCount * 4];
            Buffer.BlockCopy(raw, pos, yPlanes, 0, yPlanes.Length); pos += yPlanes.Length;
            Buffer.BlockCopy(raw, pos, dxPlanes, 0, dxPlanes.Length); pos += dxPlanes.Length;
            Buffer.BlockCopy(raw, pos, dzPlanes, 0, dzPlanes.Length);
        }
        else
        {
            using var ms = new MemoryStream(bytes, HeaderBytes, bytes.Length - HeaderBytes, false);
            using var ds = new DeflateStream(ms, CompressionMode.Decompress);
            MapHeightCodec.ReadExact(ds, uHeader, 0, 4);
            uCount = MapHeightCodec.ReadInt32(uHeader, 0);
            if (uCount < 0 || uCount > count) throw new InvalidDataException("invalid BSS1 unseated count");
            MapHeightCodec.ReadExact(ds, kind, 0, count);
            MapHeightCodec.ReadExact(ds, variant, 0, count);
            MapHeightCodec.ReadExact(ds, yawLo, 0, count);
            MapHeightCodec.ReadExact(ds, yawHi, 0, count);
            MapHeightCodec.ReadExact(ds, scaleLo, 0, count);
            MapHeightCodec.ReadExact(ds, scaleHi, 0, count);
            MapHeightCodec.ReadExact(ds, seatedMask, 0, seatedMask.Length);
            yPlanes = new byte[uCount * 4];
            MapHeightCodec.ReadExact(ds, yPlanes, 0, yPlanes.Length);
            MapHeightCodec.ReadExact(ds, dxPlanes, 0, dxPlanes.Length);
            MapHeightCodec.ReadExact(ds, dzPlanes, 0, dzPlanes.Length);
        }

        int qx = 0, qz = 0, uIdx = 0;
        var fb = new byte[4];
        for (int i = 0; i < count; i++)
        {
            uint ux = (uint)(dxPlanes[i] | (dxPlanes[count + i] << 8) | (dxPlanes[count * 2 + i] << 16) | (dxPlanes[count * 3 + i] << 24));
            uint uz = (uint)(dzPlanes[i] | (dzPlanes[count + i] << 8) | (dzPlanes[count * 2 + i] << 16) | (dzPlanes[count * 3 + i] << 24));
            qx += unchecked((int)((ux >> 1) ^ (uint)-(int)(ux & 1u)));
            qz += unchecked((int)((uz >> 1) ^ (uint)-(int)(uz & 1u)));
            float px = qx * step, pz = qz * step;
            x[i] = px;
            z[i] = pz;
            yaw[i] = (ushort)(yawLo[i] | (yawHi[i] << 8));
            scale[i] = (scaleLo[i] | (scaleHi[i] << 8)) * 0.001f;
            if ((seatedMask[i >> 3] & (1 << (i & 7))) != 0)
            {
                y[i] = field != null ? field.Height(px, pz) : 0f;
                seated++;
            }
            else
            {
                if (uIdx >= uCount) throw new InvalidDataException("BSS1 unseated stream underflow");
                fb[0] = yPlanes[uIdx];
                fb[1] = yPlanes[uCount + uIdx];
                fb[2] = yPlanes[uCount * 2 + uIdx];
                fb[3] = yPlanes[uCount * 3 + uIdx];
                y[i] = BitConverter.ToSingle(fb, 0);
                uIdx++;
            }
        }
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
    /// as dense as texels. It is measured square to that surface, from the slope of the cell above or below the texel: a cliff drawn
    /// half a cell off its place is wrong by half a cell, not by its height. A parent's error is at least its children's. The map bake writes this as nodes.bytes (R8.1.9);
    /// tests/map/test_terrain_nodes.py holds the Python reference it must match.
    /// <paramref name="residual"/> (optional, residualRes x residualRes, row 0 south) is the GPU residual's 40 m amplitude
    /// in metres, mask applied (detail.rgba8 R / 127.5 x B / 255). Its bound <see cref="ResidualShare"/> x the most over
    /// a node (one texel past its edge: the shader filters it) widens the finest nodes' height range and is added to the
    /// error of every coarser node, which draws no residual (R8.1.1, R8.1.2).
    /// </summary>
    public static float[] BuildNodes(float[] h, int res, int maxDepth, float cell, float[] residual = null, int residualRes = 0)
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
            float perMetre = 1f / (stride * cell);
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
                            float south = a + (b - a) * fi, north = c + (e - c) * fi;
                            float slopeX = ((b - a) + ((e - c) - (b - a)) * fj) * perMetre, slopeZ = (north - south) * perMetre;
                            float miss = h[j * res + i] - (south + (north - south) * fj);
                            miss = miss * miss / (1f + slopeX * slopeX + slopeZ * slopeZ);
                            if (miss > worst) worst = miss;
                        }
                    }
                    nodes[Index(level, x, y) * 3 + 2] = (float)Math.Sqrt(worst) + bound[Index(level, x, y)];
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

/// <summary>
/// Works out the most tree clumps that can be within view range at once, so a map's forest buffers are sized for that and
/// not for every tree on the map.
/// </summary>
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

    /// <summary>Upper bound for all the clumps the native radius cull can append at once, from interleaved (x, z) floats.</summary>
    internal static int VisibleCapacityXZ(float[] xz, int total, float width, float length, float reach)
    {
        if (xz == null || total <= 0 || xz.Length < total * 2 || !float.IsFinite(width) || !float.IsFinite(length) ||
            width <= 0 || length <= 0 || width > MapManifest.LargeSize || length > MapManifest.LargeSize ||
            !float.IsFinite(reach) || reach <= 0 || 2d * reach >= Math.Max(width, length)) return Math.Max(0, total);

        int columns = (int)Math.Ceiling(width / Cell), rows = (int)Math.Ceiling(length / Cell);
        int stride = columns + 1;
        var sums = new int[stride * (rows + 1)];
        for (int i = 0; i < total; i++)
        {
            float x = xz[i * 2], z = xz[i * 2 + 1];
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

    /// <summary>How much farther each distance level reaches in a camera that is zoomed in: the levels go by size on the screen. Never below 1.</summary>
    public static float Zoom(float fieldOfView) => (float)Math.Max(1.0, Math.Tan(Math.PI / 6.0) / Math.Tan(Math.Max(1f, fieldOfView) * Math.PI / 360.0));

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
