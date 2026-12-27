using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using BoscaliSummer.Core.Assets;
using UnityEngine;

namespace BoscaliSummer.Features.World.Domain;
internal sealed class HitPoint
{
    internal HitPoint(string name, float capacity, int parent, bool required)
    {
        Name = name ?? string.Empty;
        Capacity = capacity > 0f ? capacity : 100f;
        Parent = parent;
        Required = required;
        Health = Capacity;
    }

    public string Name { get; }
    public float Capacity { get; }
    public int Parent { get; }
    public bool Required { get; }
    public float Health { get; internal set; }
    public bool Broken { get; internal set; }

    public float Fraction => Capacity > 0f ? Math.Clamp(Health / Capacity, 0f, 1f) : 0f;
}

internal sealed class HitPointModel
{
    private readonly List<HitPoint> points = new List<HitPoint>(64);

    public IReadOnlyList<HitPoint> Points => points;
    public int Count => points.Count;

    public int Add(string name, float capacity = 100f, int parent = -1, bool required = true)
    {
        if (parent < -1 || parent >= points.Count)
            throw new ArgumentOutOfRangeException(nameof(parent), "a point's parent must precede it");
        points.Add(new HitPoint(name, capacity, parent, required));
        return points.Count - 1;
    }

    public bool Observe(int index, float health)
    {
        if (index < 0 || index >= points.Count) return false;
        HitPoint point = points[index];
        point.Health = health;
        if (point.Broken || health > 0f) return false;
        point.Broken = true;
        return true;
    }

    public bool Break(int index)
    {
        if (index < 0 || index >= points.Count) return false;
        HitPoint point = points[index];
        if (point.Broken) return false;
        point.Health = 0f;
        point.Broken = true;
        return true;
    }

    public void Restore(int index, float health)
    {
        if (index < 0 || index >= points.Count) return;
        HitPoint point = points[index];
        point.Health = Math.Clamp(health, 0f, point.Capacity);
        point.Broken = point.Health <= 0f;
    }

    public int BrokenCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < points.Count; i++) if (points[i].Broken) n++;
            return n;
        }
    }

    public bool AllBroken
    {
        get
        {
            bool any = false;
            for (int i = 0; i < points.Count; i++)
            {
                if (!points[i].Required) continue;
                any = true;
                if (!points[i].Broken) return false;
            }
            return any;
        }
    }

    public float WeakestRequired
    {
        get
        {
            float worst = 1f;
            for (int i = 0; i < points.Count; i++)
                if (points[i].Required && !points[i].Broken) worst = Math.Min(worst, points[i].Fraction);
            return worst;
        }
    }
}

internal enum SeaKind { OilRig = 0, SeaFort = 1 }
internal enum MountKind { Gun = 0, Missile = 1, Store = 2 }

internal sealed class SeaPiece
{
    public bool Core;
    public Vector3 Centre, Size;
    public Vector3[] Vertices, Normals;
    public Vector2[] Uv;
    public int[] Triangles;
}

internal readonly struct SeaBox
{
    public readonly Vector3 Centre, Size;
    public SeaBox(Vector3 centre, Vector3 size) { Centre = centre; Size = size; }
}

internal sealed class SeaSection
{
    public string Name;
    public int Parent = -1;
    public Vector3 At;
    public bool Critical;
    public bool Sensor;
    public bool Pad;
    public SeaBox[] Boxes;
    public SeaPiece[] Pieces;
}

internal readonly struct SeaMount
{
    public readonly int Section;
    public readonly Vector3 At;
    public readonly float Yaw;
    public readonly MountKind Kind;

    public SeaMount(int section, Vector3 at, float yaw, MountKind kind)
    {
        Section = section; At = at; Yaw = yaw; Kind = kind;
    }
}

internal sealed class SeaLayout
{
    public SeaKind Kind;
    public string Key, UnitName;
    public byte[] Palette;
    public SeaSection[] Sections;
    public SeaMount[] Mounts;

    public int Paints => Palette.Length / 3;

    public Vector2 PaintUv(int paint, float shade) => new Vector2((paint + 0.5f) / Paints,
        0.004f + 0.012f * Mathf.Clamp01(shade));

    public static SeaLayout Read(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 5 || bytes[0] != 'B' || bytes[1] != 'S' || bytes[2] != 'S' || bytes[3] != 'M')
            throw new InvalidDataException("not a .seamodel");
        byte version = bytes[4];
        if (version != 2 && version != 3) throw new InvalidDataException("unsupported .seamodel version " + version);
        using Stream body = version == 3
            ? (Stream)new GZipStream(new MemoryStream(bytes, 5, bytes.Length - 5, false), CompressionMode.Decompress)
            : new MemoryStream(bytes, 5, bytes.Length - 5, false);
        using var r = new BinaryReader(body);
        var layout = new SeaLayout { Kind = (SeaKind)r.ReadByte(), Key = Text(r), UnitName = Text(r) };
        layout.Palette = r.ReadBytes(r.ReadByte() * 3);
        layout.Sections = new SeaSection[r.ReadByte()];
        for (int s = 0; s < layout.Sections.Length; s++)
        {
            var section = new SeaSection { Name = Text(r), Parent = r.ReadSByte(), At = Vec(r) };
            byte flags = r.ReadByte();
            section.Critical = (flags & 1) != 0;
            section.Sensor = (flags & 2) != 0;
            section.Pad = (flags & 4) != 0;
            section.Boxes = new SeaBox[r.ReadByte()];
            for (int b = 0; b < section.Boxes.Length; b++) section.Boxes[b] = new SeaBox(Vec(r), Vec(r));
            section.Pieces = new SeaPiece[r.ReadUInt16()];
            for (int p = 0; p < section.Pieces.Length; p++)
            {
                var piece = new SeaPiece { Core = r.ReadByte() != 0, Centre = Vec(r), Size = Vec(r) };
                int count = (int)r.ReadUInt32();
                piece.Vertices = new Vector3[count];
                piece.Normals = new Vector3[count];
                piece.Uv = new Vector2[count];
                if (version == 3)
                {
                    float minX = piece.Centre.x - 0.5f * piece.Size.x;
                    float minY = piece.Centre.y - 0.5f * piece.Size.y;
                    float minZ = piece.Centre.z - 0.5f * piece.Size.z;
                    CompactMeshCodec.ReadQuantizedPositions(r, count, minX, minY, minZ, piece.Size.x, piece.Size.y, piece.Size.z,
                        out float[] px, out float[] py, out float[] pz);
                    CompactMeshCodec.ReadOctNormals(r, count, out float[] nx, out float[] ny, out float[] nz);
                    CompactMeshCodec.ReadHalfUvs(r, count, out float[] u, out float[] v);
                    for (int i = 0; i < count; i++)
                    {
                        piece.Vertices[i] = new Vector3(px[i], py[i], pz[i]);
                        piece.Normals[i] = new Vector3(nx[i], ny[i], nz[i]);
                        piece.Uv[i] = new Vector2(u[i], v[i]);
                    }
                    int icount = (int)r.ReadUInt32();
                    piece.Triangles = CompactMeshCodec.ReadDeltaIndices(r, icount);
                }
                else
                {
                    for (int v = 0; v < count; v++)
                    {
                        piece.Vertices[v] = Vec(r);
                        piece.Normals[v] = new Vector3(r.ReadSByte() / 127f, r.ReadSByte() / 127f, r.ReadSByte() / 127f);
                        r.ReadByte(); r.ReadByte(); // reserved paint, shade bytes
                        piece.Uv[v] = new Vector2(r.ReadSingle(), r.ReadSingle());
                    }
                    piece.Triangles = new int[r.ReadUInt32()];
                    for (int t = 0; t < piece.Triangles.Length; t++) piece.Triangles[t] = count < 65536 ? r.ReadUInt16() : (int)r.ReadUInt32();
                }
                section.Pieces[p] = piece;
            }
            layout.Sections[s] = section;
        }
        layout.Mounts = new SeaMount[r.ReadByte()];
        for (int m = 0; m < layout.Mounts.Length; m++)
            layout.Mounts[m] = new SeaMount(r.ReadByte(), Vec(r), r.ReadSingle(), (MountKind)r.ReadByte());
        return layout;
    }

    private static string Text(BinaryReader r) => Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
    private static Vector3 Vec(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
}

internal static class SeaLayouts
{
    public const string RigFile = "BS_OilRig.seamodel", FortFile = "BS_SeaFort.seamodel";

    public static Func<string, byte[]> Source;

    private static readonly SeaLayout[] Loaded = new SeaLayout[2];

    public static SeaLayout Of(SeaKind kind)
    {
        if (Loaded[(int)kind] != null) return Loaded[(int)kind];
        byte[] bytes = Source?.Invoke(kind == SeaKind.OilRig ? RigFile : FortFile);
        return bytes == null ? null : Loaded[(int)kind] = SeaLayout.Read(bytes);
    }
}
