using System;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>Binary min-heap of items by a float key; the lowest key pops first. Clear keeps the storage for reuse.</summary>
internal sealed class MinHeap<T>
{
    private (float Key, T Item)[] entries = new (float, T)[64];

    public int Count { get; private set; }

    public void Clear()
    {
        Array.Clear(entries, 0, Count);
        Count = 0;
    }

    public void Push(T item, float key)
    {
        if (Count == entries.Length) Array.Resize(ref entries, Count * 2);
        int at = Count++;
        while (at > 0)
        {
            int parent = (at - 1) >> 1;
            if (entries[parent].Key <= key) break;
            entries[at] = entries[parent];
            at = parent;
        }
        entries[at] = (key, item);
    }

    public T Pop(out float key)
    {
        if (Count == 0) throw new InvalidOperationException("the heap is empty");
        (float Key, T Item) top = entries[0], last = entries[--Count];
        entries[Count] = default;
        int at = 0;
        for (int child = 1; child < Count; child = 2 * at + 1)
        {
            if (child + 1 < Count && entries[child + 1].Key < entries[child].Key) child++;
            if (last.Key <= entries[child].Key) break;
            entries[at] = entries[child];
            at = child;
        }
        if (Count > 0) entries[at] = last;
        key = top.Key;
        return top.Item;
    }
}
