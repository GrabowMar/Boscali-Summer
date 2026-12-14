using System;
using System.IO;

namespace BoscaliSummer.Core.Assets;

// Pure C# decoder for quantized mesh streams (BSSM v3, SKA2, NJR5, NJC2, VG2D v2):
// bbox u16 SoA positions, octahedral sbyte SoA normals, IEEE-754 binary16 SoA UVs, and zigzag LEB128 delta indices.
internal static class CompactMeshCodec
{
    internal static float HalfToSingle(ushort h)
    {
        int sign = (h >> 15) & 1;
        int exp = (h >> 10) & 0x1F;
        int frac = h & 0x3FF;
        uint bits;
        if (exp == 0)
        {
            if (frac == 0)
            {
                bits = (uint)(sign << 31);
            }
            else
            {
                exp = 127 - 14;
                while ((frac & 0x400) == 0)
                {
                    frac <<= 1;
                    exp--;
                }
                frac &= 0x3FF;
                bits = (uint)((sign << 31) | (exp << 23) | (frac << 13));
            }
        }
        else if (exp == 31)
        {
            bits = (uint)((sign << 31) | (0xFF << 23) | (frac << 13));
        }
        else
        {
            bits = (uint)((sign << 31) | ((exp + (127 - 15)) << 23) | (frac << 13));
        }
        return BitConverter.Int32BitsToSingle((int)bits);
    }

    internal static void ReadQuantizedPositions(
        BinaryReader reader, int count,
        float minX, float minY, float minZ,
        float spanX, float spanY, float spanZ,
        out float[] x, out float[] y, out float[] z)
    {
        x = new float[count];
        y = new float[count];
        z = new float[count];
        float sx = spanX / 65535f, sy = spanY / 65535f, sz = spanZ / 65535f;
        for (int i = 0; i < count; i++) x[i] = minX + reader.ReadUInt16() * sx;
        for (int i = 0; i < count; i++) y[i] = minY + reader.ReadUInt16() * sy;
        for (int i = 0; i < count; i++) z[i] = minZ + reader.ReadUInt16() * sz;
    }

    internal static void ReadOctNormals(BinaryReader reader, int count, out float[] nx, out float[] ny, out float[] nz)
    {
        nx = new float[count];
        ny = new float[count];
        nz = new float[count];
        var ox = new sbyte[count];
        for (int i = 0; i < count; i++) ox[i] = reader.ReadSByte();
        for (int i = 0; i < count; i++)
        {
            float fx = ox[i] / 127f;
            float fy = reader.ReadSByte() / 127f;
            float fz = 1f - System.Math.Abs(fx) - System.Math.Abs(fy);
            if (fz < 0f)
            {
                float ux = (1f - System.Math.Abs(fy)) * (fx >= 0f ? 1f : -1f);
                float uy = (1f - System.Math.Abs(fx)) * (fy >= 0f ? 1f : -1f);
                fx = ux;
                fy = uy;
            }
            float len = (float)System.Math.Sqrt(fx * fx + fy * fy + fz * fz);
            if (len > 1e-6f)
            {
                float inv = 1f / len;
                nx[i] = fx * inv;
                ny[i] = fy * inv;
                nz[i] = fz * inv;
            }
            else
            {
                nx[i] = 0f;
                ny[i] = 1f;
                nz[i] = 0f;
            }
        }
    }

    internal static void ReadHalfUvs(BinaryReader reader, int count, out float[] u, out float[] v)
    {
        u = new float[count];
        v = new float[count];
        for (int i = 0; i < count; i++) u[i] = HalfToSingle(reader.ReadUInt16());
        for (int i = 0; i < count; i++) v[i] = HalfToSingle(reader.ReadUInt16());
    }

    internal static int[] ReadDeltaIndices(BinaryReader reader, int count)
    {
        var indices = new int[count];
        int prev = 0;
        for (int i = 0; i < count; i++)
        {
            uint zz = 0;
            int shift = 0;
            while (true)
            {
                byte b = reader.ReadByte();
                zz |= (uint)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
                if (shift >= 35) throw new InvalidDataException("Corrupt index varint");
            }
            int delta = (int)((zz >> 1) ^ (uint)-(int)(zz & 1));
            prev += delta;
            indices[i] = prev;
        }
        return indices;
    }
}
