using System;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>Binary min-heap of items by a float key; the lowest key pops first. Clear keeps the storage for reuse.</summary>
internal sealed class MinHeap<T>
{
    private readonly BoscaliSummer.Core.Ai.Flight.Ground.MinHeap<T> heap =
        new BoscaliSummer.Core.Ai.Flight.Ground.MinHeap<T>();

    public int Count => heap.Count;

    public void Clear() => heap.Clear();

    public void Push(T item, float key) => heap.Push(item, key);

    public T Peek(out float key) => heap.Peek(out key);

    public T Pop(out float key) => heap.Pop(out key);
}
