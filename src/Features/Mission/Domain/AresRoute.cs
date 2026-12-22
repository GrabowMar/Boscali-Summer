using System.Collections.Generic;

namespace BoscaliSummer.Features.Mission.Domain;

// Waypoints of one unit. A finished route stays on its last leg, so an aircraft knows where to loiter.
internal sealed class AresRoute<T>
{
    private readonly List<T> legs = new List<T>();
    private bool cycle;

    public int Count => legs.Count;
    public int Index { get; private set; }
    public bool Done { get; private set; }
    public bool Cycles => cycle && legs.Count > 1;
    public T Current => legs[Index];
    public T this[int index] => legs[index];

    public void Add(T leg, bool queue, bool loop)
    {
        if (!queue)
        {
            legs.Clear();
            cycle = false;
            Index = 0;
            Done = false;
        }
        legs.Add(leg);
        cycle |= loop;
        if (!Done) return;
        Done = false;
        Index = legs.Count - 1;
    }

    // False when there is no next leg.
    public bool Advance()
    {
        if (Index + 1 < legs.Count) Index++;
        else if (Cycles) Index = 0;
        else Done = true;
        return !Done;
    }
}
