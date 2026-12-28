using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.World.Domain;

// A way round what stands about, for something small that drives on a flat deck: A* over square cells, then straight lines wherever
// nothing is between.
internal static class DeckPath
{
    private const float Diagonal = 1.41421f, Sample = .5f;

    // The corners to drive to, `to` as the last; null when there is no way. free says whether it fits there; both ends count as free,
    // because it stands on the one and has been asked to come to the other.
    internal static List<(float X, float Z)> Find((float X, float Z) from, (float X, float Z) to, float cell, Func<float, float, bool> free, int budget = 6000)
    {
        if (Clear(from, to, cell, free)) return new List<(float, float)> { to };
        (int, int) goal = ((int)MathF.Round((to.X - from.X) / cell), (int)MathF.Round((to.Z - from.Z) / cell));
        var cost = new Dictionary<(int, int), float> { [(0, 0)] = 0f };
        var back = new Dictionary<(int, int), (int, int)>();
        var open = new SortedSet<(float Total, int A, int B)> { (0f, 0, 0) };
        var known = new Dictionary<(int, int), bool> { [(0, 0)] = true, [goal] = true };
        bool Free((int A, int B) c)
        {
            if (!known.TryGetValue(c, out bool ok)) known[c] = ok = free(from.X + c.A * cell, from.Z + c.B * cell);
            return ok;
        }
        while (open.Count > 0 && budget-- > 0)
        {
            var next = open.Min;
            open.Remove(next);
            (int A, int B) at = (next.A, next.B);
            if (at == goal) return Straighten(at, back, from, to, cell, free);
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                {
                    (int A, int B) step = (at.A + a, at.B + b);
                    if ((a == 0 && b == 0) || !Free(step) || (a != 0 && b != 0 && (!Free((at.A + a, at.B)) || !Free((at.A, at.B + b))))) continue;
                    float so = cost[at] + (a != 0 && b != 0 ? Diagonal : 1f);
                    if (cost.TryGetValue(step, out float before))
                    {
                        if (before <= so) continue;
                        open.Remove((before + Left(step, goal), step.A, step.B));
                    }
                    cost[step] = so;
                    back[step] = at;
                    open.Add((so + Left(step, goal), step.A, step.B));
                }
        }
        return null;
    }

    private static float Left((int A, int B) at, (int A, int B) goal)
    {
        int a = Math.Abs(at.A - goal.A), b = Math.Abs(at.B - goal.B);
        return Math.Max(a, b) + (Diagonal - 1f) * Math.Min(a, b);
    }

    private static List<(float X, float Z)> Straighten((int A, int B) at, Dictionary<(int, int), (int, int)> back, (float X, float Z) from, (float X, float Z) to, float cell, Func<float, float, bool> free)
    {
        var way = new List<(float X, float Z)> { to };
        while (back.TryGetValue(at, out (int A, int B) before))
        {
            at = before;
            way.Add((from.X + at.A * cell, from.Z + at.B * cell));
        }
        way.Reverse();
        var corners = new List<(float X, float Z)>();
        for (int i = 0; i < way.Count - 1;)
        {
            int j = way.Count - 1;
            while (j > i + 1 && !Clear(way[i], way[j], cell, free)) j--;
            corners.Add(way[j]);
            i = j;
        }
        return corners;
    }

    // Does a straight line from one to the other keep clear? Its ends do not count.
    private static bool Clear((float X, float Z) from, (float X, float Z) to, float cell, Func<float, float, bool> free)
    {
        float x = to.X - from.X, z = to.Z - from.Z, length = MathF.Sqrt(x * x + z * z), step = cell * Sample;
        for (float s = step; s < length - step * .5f; s += step)
            if (!free(from.X + x * s / length, from.Z + z * s / length)) return false;
        return true;
    }
}
