using System.Collections.Generic;

namespace BoscaliSummer.Core.Ui.Pure;

/// <summary>
/// Map counters that would cover each other become one. A counter joins the first shown one of its side within the
/// gap. Only the order of the calls decides, so the drawing and the click areas stack the same way.
/// </summary>
internal sealed class CounterStack
{
    public const float GapPx = 13f;

    public readonly struct Counter
    {
        public readonly int Item, Head;
        public readonly byte Side;
        public readonly float X, Y;

        public Counter(int item, int head, byte side, float x, float y)
        {
            Item = item;
            Head = head;
            Side = side;
            X = x;
            Y = y;
        }
    }

    private readonly List<Counter> counters = new List<Counter>(96);
    private float gapSq;

    public int Count => counters.Count;

    /// <summary>A counter is shown when it is its own <see cref="Counter.Head"/>.</summary>
    public Counter this[int index] => counters[index];

    public void Begin(float gap)
    {
        counters.Clear();
        gapSq = gap * gap;
    }

    public void Add(int item, byte side, float x, float y)
    {
        int head = 0;
        for (; head < counters.Count; head++)
        {
            Counter c = counters[head];
            float dx = c.X - x, dy = c.Y - y;
            if (c.Head == head && c.Side == side && dx * dx + dy * dy <= gapSq) break;
        }
        counters.Add(new Counter(item, head, side, x, y));
    }
}
