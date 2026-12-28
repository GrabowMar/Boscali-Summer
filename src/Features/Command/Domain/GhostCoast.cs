using System;
using BoscaliSummer.Core.Math;
using static BoscaliSummer.Features.Command.Domain.TerrainGhostGrid;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>
/// Pure maths that traces the shoreline as line segments for the terrain ghost in the cockpit view and fades them by
/// distance; the land grid itself is built elsewhere.
/// </summary>
internal static class GhostCoast
{
    // At most two line segments per cell. The grid occupies the front of the same mesh.
    internal const int MaxVertices = Cells * Cells * 4;

    internal static int Build(TerrainHeightField field, int cellX, int cellZ, GhostVertex[] vertices)
    {
        Span<bool> land = stackalloc bool[Nodes];
        for (int j = 0; j < Side; j++)
        for (int i = 0; i < Side; i++)
            land[j * Side + i] = field.IsLand(Anchor(cellX + i - Cells / 2), Anchor(cellZ + j - Cells / 2));

        int next = VertexCount;
        const float half = CellMetres * .5f;
        for (int j = 0; j < Cells; j++)
        for (int i = 0; i < Cells; i++)
        {
            int k = j * Side + i;
            int mask = (land[k] ? 1 : 0) | (land[k + 1] ? 2 : 0) |
                       (land[k + Side + 1] ? 4 : 0) | (land[k + Side] ? 8 : 0);
            if (mask == 0 || mask == 15) continue;
            float x = Anchor(i - Cells / 2) + half, z = Anchor(j - Cells / 2) + half;
            // March clockwise from the south-west corner. For diagonal islands
            // connect the two edges around each land corner, never across water.
            switch (mask)
            {
                case 1: case 14: Line(-half, 0, 0, -half); break;
                case 2: case 13: Line(0, -half, half, 0); break;
                case 4: case 11: Line(half, 0, 0, half); break;
                case 8: case 7: Line(0, half, -half, 0); break;
                case 3: case 12: Line(-half, 0, half, 0); break;
                case 6: case 9: Line(0, -half, 0, half); break;
                case 5: Line(-half, 0, 0, -half); Line(half, 0, 0, half); break;
                case 10: Line(0, -half, half, 0); Line(0, half, -half, 0); break;
            }

            void Line(float ax, float az, float bx, float bz)
            {
                vertices[next++] = new GhostVertex { X = x + ax, Y = field.SeaLevel, Z = z + az };
                vertices[next++] = new GhostVertex { X = x + bx, Y = field.SeaLevel, Z = z + bz };
            }
        }
        return next - VertexCount;
    }

    internal static int Colour(GhostVertex[] vertices, int count, float eyeX, float eyeY, float eyeZ, float strength, GhostTint ink)
    {
        int visible = 0;
        float level = Scalar.Clamp01(strength) * BaseAlpha * 1.4f;
        for (int i = VertexCount; i < VertexCount + count; i++)
        {
            ref GhostVertex v = ref vertices[i];
            float dx = v.X - eyeX, dz = v.Z - eyeZ, dy = eyeY - v.Y, flat = dx * dx + dz * dz;
            float away = MathF.Sqrt(flat);
            float edge = 1f - Scalar.SmoothStep(FadeStart * Radius, Radius, away);
            float near = Scalar.SmoothStep(0f, NearMetres, MathF.Sqrt(flat + dy * dy));
            v.R = ink.R;
            v.G = ink.G;
            v.B = ink.B;
            v.A = (byte)(255f * level * edge * near * HorizonFactor(dy, away) + .5f);
            if (((i - VertexCount) & 1) != 0 && (v.A != 0 || vertices[i - 1].A != 0)) visible++;
        }
        return visible;
    }
}
