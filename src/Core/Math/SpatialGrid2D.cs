using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Math;

/// <summary>Callback receiving an item ID and a caller-owned state struct by reference without allocating a closure.</summary>
public delegate void ActionRef<in TItem, TState>(TItem item, ref TState state);

/// <summary>
/// Pure Unity-free flat CSR uniform 2D spatial hash grid with open-addressed cell lookup and preallocated scratch
/// arrays (zero heap allocations per rebuild after warmup). Queries return every item in cells overlapping the
/// axis-aligned query square [x - radius, x + radius] x [z - radius, z + radius]; callers apply exact distance checks.
/// </summary>
public sealed class SpatialGrid2D
{
    private const int DefaultItemCapacity = 64;
    private const int DefaultHashCapacity = 128;

    private int[] pendingIds;
    private int[] pendingCellX;
    private int[] pendingCellZ;
    private int[] pendingCellIndex;
    private int pendingCount;

    private int[] slotStamp;
    private int[] slotKeyX;
    private int[] slotKeyZ;
    private int[] slotCellIndex;
    private int hashMask;
    private int stamp = 1;

    private int[] cellKeyX;
    private int[] cellKeyZ;
    private int[] cellStart;
    private int[] cellCount;
    private int[] cellCursor;
    private int usedCellCount;

    private int[] itemIds;

    private float cellSize;
    private bool validCellSize;
    private bool built;

    public SpatialGrid2D(int initialCapacity = DefaultItemCapacity)
    {
        int cap = initialCapacity < DefaultItemCapacity ? DefaultItemCapacity : initialCapacity;
        pendingIds = new int[cap];
        pendingCellX = new int[cap];
        pendingCellZ = new int[cap];
        pendingCellIndex = new int[cap];
        itemIds = new int[cap];

        cellKeyX = new int[cap];
        cellKeyZ = new int[cap];
        cellStart = new int[cap];
        cellCount = new int[cap];
        cellCursor = new int[cap];

        int hashCap = NextPowerOfTwo(cap * 2);
        if (hashCap < DefaultHashCapacity) hashCap = DefaultHashCapacity;
        slotStamp = new int[hashCap];
        slotKeyX = new int[hashCap];
        slotKeyZ = new int[hashCap];
        slotCellIndex = new int[hashCap];
        hashMask = hashCap - 1;
    }

    public float CellSize => cellSize;
    public int Count => pendingCount;
    public int CellCount => usedCellCount;

    /// <summary>Resets the grid for a new cell size. Non-finite or non-positive sizes leave the grid empty and inert.</summary>
    public void Clear(float cellSize)
    {
        pendingCount = 0;
        usedCellCount = 0;
        built = false;

        if (!float.IsFinite(cellSize) || cellSize <= 0f)
        {
            this.cellSize = 0f;
            validCellSize = false;
            return;
        }

        this.cellSize = cellSize;
        validCellSize = true;
        AdvanceStamp();
    }

    /// <summary>Queues an item at (x, z). Ignored when the grid has an invalid cell size or non-finite coordinates.</summary>
    public void Add(int itemId, float x, float z)
    {
        if (!validCellSize || !float.IsFinite(x) || !float.IsFinite(z)) return;

        EnsureItemCapacity(pendingCount + 1);
        pendingIds[pendingCount] = itemId;
        pendingCellX[pendingCount] = CellOf(x);
        pendingCellZ[pendingCount] = CellOf(z);
        pendingCount++;
        built = false;
    }

    /// <summary>Builds the CSR cell ranges and flat item ID buffer from all queued items.</summary>
    public void Build()
    {
        if (built) return;
        if (!validCellSize || pendingCount == 0)
        {
            usedCellCount = 0;
            built = true;
            return;
        }

        EnsureHashCapacity(pendingCount * 2);
        EnsureCellCapacity(pendingCount);
        if (itemIds.Length < pendingCount)
            itemIds = new int[NextPowerOfTwo(pendingCount)];

        usedCellCount = 0;
        for (int i = 0; i < pendingCount; i++)
        {
            int cx = pendingCellX[i];
            int cz = pendingCellZ[i];
            int slot = Hash(cx, cz) & hashMask;
            while (true)
            {
                if (slotStamp[slot] != stamp)
                {
                    int cell = usedCellCount++;
                    slotStamp[slot] = stamp;
                    slotKeyX[slot] = cx;
                    slotKeyZ[slot] = cz;
                    slotCellIndex[slot] = cell;
                    cellKeyX[cell] = cx;
                    cellKeyZ[cell] = cz;
                    cellCount[cell] = 1;
                    pendingCellIndex[i] = cell;
                    break;
                }
                if (slotKeyX[slot] == cx && slotKeyZ[slot] == cz)
                {
                    int cell = slotCellIndex[slot];
                    cellCount[cell]++;
                    pendingCellIndex[i] = cell;
                    break;
                }
                slot = (slot + 1) & hashMask;
            }
        }

        int offset = 0;
        for (int c = 0; c < usedCellCount; c++)
        {
            cellStart[c] = offset;
            cellCursor[c] = offset;
            offset += cellCount[c];
        }

        for (int i = 0; i < pendingCount; i++)
        {
            int cell = pendingCellIndex[i];
            itemIds[cellCursor[cell]++] = pendingIds[i];
        }

        built = true;
    }

    /// <summary>Clears <paramref name="dest"/> and fills it with every item ID in cells overlapping the query square.</summary>
    public void QueryRadius(float x, float z, float radius, List<int> dest)
    {
        if (dest == null) return;
        dest.Clear();
        if (!TryGetCellBounds(x, z, radius, out int minX, out int maxX, out int minZ, out int maxZ, out bool scanCells))
            return;

        if (scanCells)
        {
            for (int c = 0; c < usedCellCount; c++)
            {
                int cx = cellKeyX[c];
                int cz = cellKeyZ[c];
                if (cx < minX || cx > maxX || cz < minZ || cz > maxZ) continue;
                int end = cellStart[c] + cellCount[c];
                for (int i = cellStart[c]; i < end; i++) dest.Add(itemIds[i]);
            }
            return;
        }

        for (int cx = minX; cx <= maxX; cx++)
        {
            for (int cz = minZ; cz <= maxZ; cz++)
            {
                if (!TryFindCell(cx, cz, out int cell)) continue;
                int end = cellStart[cell] + cellCount[cell];
                for (int i = cellStart[cell]; i < end; i++) dest.Add(itemIds[i]);
            }
        }
    }

    /// <summary>Writes up to <paramref name="dest"/>.Length item IDs from cells overlapping the query square and returns the count written.</summary>
    public int QueryCellSpan(float x, float z, float radius, Span<int> dest)
    {
        if (dest.Length == 0 || !TryGetCellBounds(x, z, radius, out int minX, out int maxX, out int minZ, out int maxZ, out bool scanCells))
            return 0;

        int written = 0;
        if (scanCells)
        {
            for (int c = 0; c < usedCellCount && written < dest.Length; c++)
            {
                int cx = cellKeyX[c];
                int cz = cellKeyZ[c];
                if (cx < minX || cx > maxX || cz < minZ || cz > maxZ) continue;
                int end = cellStart[c] + cellCount[c];
                for (int i = cellStart[c]; i < end && written < dest.Length; i++)
                    dest[written++] = itemIds[i];
            }
            return written;
        }

        for (int cx = minX; cx <= maxX && written < dest.Length; cx++)
        {
            for (int cz = minZ; cz <= maxZ && written < dest.Length; cz++)
            {
                if (!TryFindCell(cx, cz, out int cell)) continue;
                int end = cellStart[cell] + cellCount[cell];
                for (int i = cellStart[cell]; i < end && written < dest.Length; i++)
                    dest[written++] = itemIds[i];
            }
        }
        return written;
    }

    /// <summary>Visits every item ID in cells overlapping the query square without allocating.</summary>
    public void ForEachInRadius<TState>(float x, float z, float radius, ref TState state, ActionRef<int, TState> visitor)
    {
        if (visitor == null || !TryGetCellBounds(x, z, radius, out int minX, out int maxX, out int minZ, out int maxZ, out bool scanCells))
            return;

        if (scanCells)
        {
            for (int c = 0; c < usedCellCount; c++)
            {
                int cx = cellKeyX[c];
                int cz = cellKeyZ[c];
                if (cx < minX || cx > maxX || cz < minZ || cz > maxZ) continue;
                int end = cellStart[c] + cellCount[c];
                for (int i = cellStart[c]; i < end; i++) visitor(itemIds[i], ref state);
            }
            return;
        }

        for (int cx = minX; cx <= maxX; cx++)
        {
            for (int cz = minZ; cz <= maxZ; cz++)
            {
                if (!TryFindCell(cx, cz, out int cell)) continue;
                int end = cellStart[cell] + cellCount[cell];
                for (int i = cellStart[cell]; i < end; i++) visitor(itemIds[i], ref state);
            }
        }
    }

    private bool TryGetCellBounds(
        float x, float z, float radius,
        out int minX, out int maxX, out int minZ, out int maxZ,
        out bool scanCells)
    {
        if (!built || usedCellCount == 0 || !validCellSize ||
            !float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(radius) || radius < 0f)
        {
            minX = maxX = minZ = maxZ = 0;
            scanCells = false;
            return false;
        }

        minX = CellOf(x - radius);
        maxX = CellOf(x + radius);
        minZ = CellOf(z - radius);
        maxZ = CellOf(z + radius);

        long spanX = (long)maxX - minX + 1L;
        long spanZ = (long)maxZ - minZ + 1L;
        if (spanX <= 0L || spanZ <= 0L)
        {
            scanCells = false;
            return false;
        }

        // Fall back to iterating populated cells when a large radius spans far more empty cells than exist.
        scanCells = spanX > 64L || spanZ > 64L || spanX * spanZ > (long)usedCellCount * 2L;
        return true;
    }

    private bool TryFindCell(int cx, int cz, out int cellIndex)
    {
        int slot = Hash(cx, cz) & hashMask;
        while (slotStamp[slot] == stamp)
        {
            if (slotKeyX[slot] == cx && slotKeyZ[slot] == cz)
            {
                cellIndex = slotCellIndex[slot];
                return true;
            }
            slot = (slot + 1) & hashMask;
        }
        cellIndex = -1;
        return false;
    }

    private int CellOf(float metres)
    {
        double scaled = (double)metres / cellSize;
        if (scaled >= int.MaxValue - 1) return int.MaxValue - 1;
        if (scaled <= int.MinValue + 1) return int.MinValue + 1;
        return (int)System.Math.Floor(scaled);
    }

    private void AdvanceStamp()
    {
        if (stamp == int.MaxValue)
        {
            stamp = 1;
            Array.Clear(slotStamp, 0, slotStamp.Length);
        }
        else
        {
            stamp++;
        }
    }

    private void EnsureItemCapacity(int needed)
    {
        if (needed <= pendingIds.Length) return;
        int next = NextPowerOfTwo(needed);
        Array.Resize(ref pendingIds, next);
        Array.Resize(ref pendingCellX, next);
        Array.Resize(ref pendingCellZ, next);
        Array.Resize(ref pendingCellIndex, next);
    }

    private void EnsureCellCapacity(int needed)
    {
        if (needed <= cellKeyX.Length) return;
        int next = NextPowerOfTwo(needed);
        Array.Resize(ref cellKeyX, next);
        Array.Resize(ref cellKeyZ, next);
        Array.Resize(ref cellStart, next);
        Array.Resize(ref cellCount, next);
        Array.Resize(ref cellCursor, next);
    }

    private void EnsureHashCapacity(int neededSlots)
    {
        if (neededSlots <= slotStamp.Length) return;
        int next = NextPowerOfTwo(neededSlots);
        slotStamp = new int[next];
        slotKeyX = new int[next];
        slotKeyZ = new int[next];
        slotCellIndex = new int[next];
        hashMask = next - 1;
        stamp = 1;
    }

    private static int NextPowerOfTwo(int value)
    {
        int n = 1;
        int target = value < 1 ? 1 : value;
        while (n < target && n < (1 << 30)) n <<= 1;
        return n;
    }

    private static int Hash(int x, int z)
    {
        unchecked
        {
            uint h = (uint)x * 0x9E3779B1u ^ (uint)z * 0x85EBCA77u;
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            return (int)h;
        }
    }
}
