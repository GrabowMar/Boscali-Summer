using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>One place per vehicle. The caller keeps the most recent destination in its dispatch state.</summary>
internal sealed class WarRouteQueue
{
    // Pathfinding runs synchronously. Finish the current request even if it alone exceeds the budget.
    internal const int MaxPerFrame = 4;
    internal static readonly long BudgetTicks = Math.Max(1L, Stopwatch.Frequency / 400);
    private readonly Queue<int> vehicles = new Queue<int>(128);
    private readonly HashSet<int> scheduled = new HashSet<int>();

    internal int Count => vehicles.Count;

    internal void Schedule(int id)
    {
        if (scheduled.Add(id)) vehicles.Enqueue(id);
    }

    internal bool TryTake(int issued, long elapsedTicks, out int id)
    {
        id = default;
        if (vehicles.Count == 0 || issued >= MaxPerFrame || (issued != 0 && elapsedTicks >= BudgetTicks))
            return false;
        id = vehicles.Dequeue();
        scheduled.Remove(id);
        return true;
    }

    internal void Clear()
    {
        vehicles.Clear();
        scheduled.Clear();
    }
}
