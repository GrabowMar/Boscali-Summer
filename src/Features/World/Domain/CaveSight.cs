using System;
using System.IO;
using System.IO.Compression;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>What can be seen from anywhere in a map's caves, baked by the map's bake.py: their air in cubes, and to each cube the parts of the caves a line of
/// sight reaches, how deep in it lies, how much daylight it gets and what of the outside shows. The openings come after the cubes: what a camera outside sees through each.</summary>
public sealed class CaveSight
{
    public const int Daylight = 1, Sea = 2, Trees = 4;
    public const uint CompressedMagic = 0x5A435342u; // "BSCZ"
    private const int MaxRawBytes = 64 * 1024 * 1024;
    private readonly int nx, ny, nz, cubes, wide;
    private readonly float x0, y0, z0, size;
    private readonly ushort[] index;
    private readonly byte[] flags, deep, day, bits;
    private readonly float[] ways;                                  // an opening: its middle, and the way out of it
    public readonly int Parts, Openings;

    public static byte[] EncodeCompressed(byte[] raw)
    {
        if (raw == null) throw new ArgumentNullException(nameof(raw));
        using var outMs = new MemoryStream();
        var header = new byte[8];
        MapHeightCodec.WriteUInt32(header, 0, CompressedMagic);
        MapHeightCodec.WriteInt32(header, 4, raw.Length);
        outMs.Write(header, 0, header.Length);
        using (var ds = new DeflateStream(outMs, CompressionLevel.Optimal, leaveOpen: true))
            ds.Write(raw, 0, raw.Length);
        return outMs.ToArray();
    }

    private static byte[] MaybeDecompress(byte[] data)
    {
        if (data == null || data.Length < 8 || MapHeightCodec.ReadUInt32(data, 0) != CompressedMagic)
            return data;
        int rawLen = MapHeightCodec.ReadInt32(data, 4);
        if (rawLen <= 0 || rawLen > MaxRawBytes)
            throw new InvalidDataException("Invalid BSCZ cave sight length.");
        var raw = new byte[rawLen];
        using var ms = new MemoryStream(data, 8, data.Length - 8, false);
        using var ds = new DeflateStream(ms, CompressionMode.Decompress);
        MapHeightCodec.ReadExact(ds, raw, 0, rawLen);
        return raw;
    }

    public CaveSight(byte[] data)
    {
        data = MaybeDecompress(data);
        using var read = new BinaryReader(new MemoryStream(data));
        nx = read.ReadInt32(); ny = read.ReadInt32(); nz = read.ReadInt32();
        cubes = read.ReadInt32(); Openings = read.ReadInt32(); Parts = read.ReadInt32();
        x0 = read.ReadSingle(); y0 = read.ReadSingle(); z0 = read.ReadSingle(); size = read.ReadSingle();
        wide = (Parts + 7) / 8;
        index = new ushort[nx * ny * nz];
        for (int i = 0; i < index.Length; i++) index[i] = read.ReadUInt16();
        flags = read.ReadBytes(cubes); deep = read.ReadBytes(cubes); day = read.ReadBytes(cubes);
        ways = new float[Openings * 6];
        for (int i = 0; i < ways.Length; i++) ways[i] = read.ReadSingle();
        bits = read.ReadBytes((cubes + Openings) * wide);
        if (bits.Length != (cubes + Openings) * wide || read.BaseStream.Position != data.Length) throw new InvalidDataException("The caves' table of sight is cut short or too long.");
    }

    /// <summary>The cube of a place in the caves, or the nearest beside it; -1 away from them. Depth (0 at an opening, 1 half a kilometre in) and daylight run smoothly from cube to cube.</summary>
    public int At(float x, float y, float z, out float depth, out float light)
    {
        float u = (x - x0) / size - .5f, v = (y - y0) / size - .5f, w = (z - z0) / size - .5f, sum = 0f, most = 0f;
        int i = (int)Math.Floor(u), j = (int)Math.Floor(v), k = (int)Math.Floor(w), found = -1;
        depth = light = 0f;
        for (int c = 0; c < 8; c++)
        {
            int a = i + (c & 1), b = j + (c >> 1 & 1), d = k + (c >> 2);
            if (a < 0 || b < 0 || d < 0 || a >= nx || b >= ny || d >= nz) continue;
            int n = index[(a * ny + b) * nz + d] - 1;
            if (n < 0) continue;
            float share = (1f - Math.Abs(u - a)) * (1f - Math.Abs(v - b)) * (1f - Math.Abs(w - d));
            sum += share;
            depth += share * deep[n];
            light += share * day[n];
            if (share > most) { most = share; found = n; }
        }
        if (found < 0) return -1;
        depth /= sum * 255f;
        light /= sum * 255f;
        return found;
    }

    public bool Has(int cube, int what) => (flags[cube] & what) != 0;

    public bool Sees(int cube, int part) => (bits[cube * wide + (part >> 3)] >> (part & 7) & 1) != 0;

    /// <summary>Whether a camera outside is on the open side of an opening, near enough to look in, measured over the ground like the hole in it (TerrainLook.hlsl).</summary>
    public bool Faces(int opening, float x, float y, float z, float range)
    {
        int o = opening * 6;
        float dx = x - ways[o], dy = y - ways[o + 1], dz = z - ways[o + 2];
        return dx * ways[o + 3] + dy * ways[o + 4] + dz * ways[o + 5] > -60f && dx * dx + dz * dz < range * range;
    }

    /// <summary>The middle of an opening, in metres from the map's.</summary>
    public (float x, float y, float z) Opening(int opening) => (ways[opening * 6], ways[opening * 6 + 1], ways[opening * 6 + 2]);

    public bool SeenThrough(int opening, int part) => Sees(cubes + opening, part);
}
