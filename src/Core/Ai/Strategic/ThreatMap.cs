using System;
using UnityEngine;

namespace BoscaliSummer.Core.Ai.Strategic;

/// <summary>
/// The enemy's ground strength around every point of the map, as far as one side has seen it. The map paints it over the zones of
/// control. The marks are filled on the main thread, the picture is made on a worker.
/// </summary>
internal sealed class ThreatMap
{
    /// <summary>A vehicle is felt in full where it stands and no more this far away.</summary>
    public const float ReachM = 6000f;
    private const float CellM = 500f;
    private const float LineHalfPx = 1.1f;

    // Strength at which a band begins (a tank is 1.2): a patrol, a company, a battle group, a garrison.
    private static readonly float[] BandAt = { 2f, 7f, 16f, 32f };
    private static readonly Color32[] Enemy =
        { new Color32(236, 176, 72, 255), new Color32(240, 132, 52, 255), new Color32(236, 84, 48, 255), new Color32(222, 38, 44, 255) };
    private static readonly Color32[] SatelliteEnemy =
        { new Color32(226, 170, 74, 255), new Color32(232, 128, 56, 255), new Color32(230, 82, 52, 255), new Color32(214, 38, 44, 255) };

    private struct Mark { public float X, Z, Power; }

    private Mark[] marks = new Mark[512];
    private float[] field = Array.Empty<float>();
    private int[] column = Array.Empty<int>();
    private float[] across = Array.Empty<float>();
    private bool[] busy = Array.Empty<bool>();
    private int count;

    /// <summary>The same for the same strengths in the same places, in whatever order they came in.</summary>
    public ulong Hash { get; private set; }

    public void Clear()
    {
        count = 0;
        Hash = 0UL;
    }

    public void Add(float x, float z, float power)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z) || !(power > 0f)) return;
        if (count == marks.Length) Array.Resize(ref marks, count * 2);
        marks[count++] = new Mark { X = x, Z = z, Power = power };
        unchecked
        {
            ulong h = 14695981039346656037UL;
            h = (h ^ (uint)(int)MathF.Round(x / CellM)) * 1099511628211UL;
            h = (h ^ (uint)(int)MathF.Round(z / CellM)) * 1099511628211UL;
            h = (h ^ (uint)(int)MathF.Round(power * 4f)) * 1099511628211UL;
            Hash += h;
        }
    }

    /// <summary>How much of a sighting still counts. What stands still stays; what can drive off fades until it is forgotten.</summary>
    public static float Memory(bool stands, float ageSeconds) => stands ? 1f : System.Math.Clamp(
        (AreaIntelReader.MobileMemorySeconds - ageSeconds) / (AreaIntelReader.MobileMemorySeconds - AreaIntelReader.ContactMemorySeconds), 0f, 1f);

    /// <summary>Paints over a picture of the whole map, south row first.</summary>
    public void Paint(Color32[] pixels, int width, int height, float worldX, float worldZ, float opacity, bool satellite)
    {
        if (count == 0) return;
        int nodesX = (int)MathF.Ceiling(worldX / CellM) + 1, nodesZ = (int)MathF.Ceiling(worldZ / CellM) + 1;
        Spread(worldX, worldZ, nodesX, nodesZ);
        if (column.Length < width) { column = new int[width]; across = new float[width]; }
        if (busy.Length < nodesX) busy = new bool[nodesX];
        float cellPxX = CellM / worldX * width, cellPxZ = CellM / worldZ * height;
        for (int x = 0; x < width; x++)
        {
            float at = (x + 0.5f) / cellPxX;
            column[x] = System.Math.Min((int)at, nodesX - 2);
            across[x] = at - column[x];
        }

        Color32[] warm = satellite ? SatelliteEnemy : Enemy;
        float fill = satellite ? opacity * 1.1f : System.Math.Clamp(opacity * 0.32f, 0.05f, 0.16f);
        float ink = satellite ? opacity * 0.9f : fill * 3.4f;
        int row = -1;
        for (int y = 0; y < height; y++)
        {
            float at = (y + 0.5f) / cellPxZ;
            int z = System.Math.Min((int)at, nodesZ - 2);
            float down = at - z;
            int low = z * nodesX, high = low + nodesX, line = y * width;
            if (z != row)
            {
                row = z;
                for (int x = 0; x + 1 < nodesX; x++)
                    busy[x] = field[low + x] > 1f || field[low + x + 1] > 1f || field[high + x] > 1f || field[high + x + 1] > 1f;
            }
            for (int x = 0; x < width; x++)
            {
                int c = column[x];
                if (!busy[c]) continue;
                float level = Level(low + c, high + c, across[x], down, cellPxX, cellPxZ, out float edge);
                float a = System.Math.Min(1f, fill * (level <= 1f ? 0.6f * level : 0.6f + 0.42f * (level - 1f)) + ink * edge);
                if (a <= 0.002f) continue;
                Color32 over = warm[System.Math.Clamp((int)MathF.Ceiling(level) - 1, 0, BandAt.Length - 1)], under = pixels[line + x];
                float b = under.a / 255f * (1f - a);
                pixels[line + x] = new Color32(Mix(over.r, under.r, a, b), Mix(over.g, under.g, a, b), Mix(over.b, under.b, a, b),
                    (byte)System.Math.Min(255f, (a + b) * 255f));
            }
        }
    }

    private void Spread(float worldX, float worldZ, int nodesX, int nodesZ)
    {
        int nodes = nodesX * nodesZ;
        if (field.Length < nodes) field = new float[nodes];
        Array.Clear(field, 0, nodes);
        for (int i = 0; i < count; i++)
        {
            Mark mark = marks[i];
            float x = mark.X + worldX * 0.5f, z = mark.Z + worldZ * 0.5f;
            int x0 = (int)MathF.Ceiling(MathF.Max(0f, x - ReachM) / CellM), x1 = (int)MathF.Min(nodesX - 1, (x + ReachM) / CellM);
            int z0 = (int)MathF.Ceiling(MathF.Max(0f, z - ReachM) / CellM), z1 = (int)MathF.Min(nodesZ - 1, (z + ReachM) / CellM);
            for (int nz = z0; nz <= z1; nz++)
            {
                for (int nx = x0; nx <= x1; nx++)
                {
                    float dx = nx * CellM - x, dz = nz * CellM - z, near = 1f - (dx * dx + dz * dz) / (ReachM * ReachM);
                    if (near > 0f) field[nz * nodesX + nx] += mark.Power * near * near;
                }
            }
        }
    }

    /// <summary>How many bands the strength here has passed, with a soft step a pixel wide, and how near the last step is.</summary>
    private float Level(int low, int high, float tx, float tz, float cellPxX, float cellPxZ, out float edge)
    {
        float a = field[low], b = field[low + 1], c = field[high], d = field[high + 1];
        float top = a + (b - a) * tx, bottom = c + (d - c) * tx, value = top + (bottom - top) * tz;
        edge = 0f;
        if (value < 1f) return 0f;
        float gx = ((b - a) + ((d - c) - (b - a)) * tz) / cellPxX, gz = (bottom - top) / cellPxZ;
        float slope = MathF.Max(1e-4f, MathF.Sqrt(gx * gx + gz * gz)), level = 0f;
        for (int i = 0; i < BandAt.Length; i++)
        {
            float past = (value - BandAt[i]) / slope;
            if (past < -LineHalfPx) break;
            level += System.Math.Clamp(past + 0.5f, 0f, 1f);
            edge = MathF.Max(edge, 1f - MathF.Abs(past) / LineHalfPx);
        }
        return level;
    }

    private static byte Mix(byte over, byte under, float a, float b) => (byte)((over * a + under * b) / (a + b));
}
