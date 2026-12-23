using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>Files boxes on the ground into square cells, so a search looks only at what can be under its position. A cell
/// keeps its items in the order they were added: walking its list finds what walking every item would find.</summary>
internal sealed class CellIndex
{
    // shortcut: a box over this many cells is refused (a 40 km square at 500 m cells); no road is that large
    private const int MaxCells = 6400;

    private readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
    private readonly float size;

    public CellIndex(float size) => this.size = size;

    public int CellOf(float v) => (int)Math.Floor(v / size);

    /// <summary>False, and nothing filed, when the box is not finite or far larger than any road.</summary>
    public bool Add(int item, float minX, float minZ, float maxX, float maxZ)
    {
        if (!float.IsFinite(minX + minZ + maxX + maxZ)) return false;
        int x0 = CellOf(minX), x1 = CellOf(maxX), z0 = CellOf(minZ), z1 = CellOf(maxZ);
        if ((long)(x1 - x0 + 1) * (z1 - z0 + 1) > MaxCells) return false;
        for (int x = x0; x <= x1; x++)
        {
            for (int z = z0; z <= z1; z++)
            {
                long key = Key(x, z);
                if (!cells.TryGetValue(key, out List<int> list)) cells[key] = list = new List<int>(4);
                list.Add(item);
            }
        }
        return true;
    }

    /// <summary>The items filed in one cell, or null.</summary>
    public List<int> At(int x, int z) => cells.TryGetValue(Key(x, z), out List<int> list) ? list : null;

    private static long Key(int x, int z) => ((long)x << 32) | (uint)z;
}
