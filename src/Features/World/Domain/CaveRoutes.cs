using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>map.json <c>caves</c>, flat: nodes x, y, z, half width, height (y is the floor; height 0: the flying height itself, in a shaft or the open);
/// links, pairs of nodes; gates, the nodes outside; lids, the windows from above: x, z, half length, half width, degrees, height of the rim.</summary>
[Serializable]
internal sealed class CaveInfo
{
    public float[] nodes = Array.Empty<float>(), lids = Array.Empty<float>();
    public int[] links = Array.Empty<int>(), gates = Array.Empty<int>();
}

/// <summary>What a helicopter on a map with caves does next: fly as the game does, fly to a way in, or follow the way.</summary>
internal enum CaveLeg { Free, ToGate, Follow }

/// <summary>The way through a map's caves for helicopters the computer flies. The game's autopilot looks for the ground from high above, so under a roof it
/// finds the top of the mountain, and over a window a pit; this gives it the next point on the caves' middle lines instead. Map metres.</summary>
internal sealed class CaveRoutes
{
    private const float Low = 24f, Over = 60f, Glide = .35f, SideAccel = 3.5f, MaxPace = 45f, MinPace = 12f, MaxTilt = .45f, Slow = 60f;

    private readonly Vec3[] at;
    private readonly float[] half, high, lids;
    private readonly int[] links, gates;
    private readonly float[,] far;   // metres of way between two nodes
    private readonly int[,] hop;     // the node after the first on that way

    private readonly struct Place
    {
        public readonly int A, B;
        public readonly float T;
        public Place(int a, int b, float t) { A = a; B = b; T = t; }
    }

    private CaveRoutes(CaveInfo c)
    {
        int n = c.nodes.Length / 5;
        at = new Vec3[n]; half = new float[n]; high = new float[n];
        for (int i = 0; i < n; i++)
        {
            at[i] = new Vec3(c.nodes[5 * i], c.nodes[5 * i + 1], c.nodes[5 * i + 2]);
            half[i] = c.nodes[5 * i + 3];
            high[i] = c.nodes[5 * i + 4];
        }
        links = c.links; gates = c.gates; lids = c.lids;
        far = new float[n, n]; hop = new int[n, n];
        var next = new List<int>[n];
        for (int i = 0; i < n; i++) next[i] = new List<int>();
        for (int k = 0; k < links.Length; k += 2) { next[links[k]].Add(links[k + 1]); next[links[k + 1]].Add(links[k]); }
        var open = new MinHeap<int>();
        for (int goal = 0; goal < n; goal++)   // outward from each goal, so hop[i, goal] is the neighbour the search reached i from
        {
            for (int i = 0; i < n; i++) { far[i, goal] = float.PositiveInfinity; hop[i, goal] = i; }
            far[goal, goal] = 0f;
            open.Push(goal, 0f);
            while (open.Count > 0)
            {
                int best = open.Pop(out float gone);
                if (gone > far[best, goal]) continue;
                foreach (int j in next[best])
                {
                    float d = gone + (at[j] - at[best]).Length;
                    if (d < far[j, goal]) { far[j, goal] = d; hop[j, goal] = best; open.Push(j, d); }
                }
            }
        }
    }

    /// <summary>Null for a map without caves, or when the table is malformed.</summary>
    internal static CaveRoutes From(CaveInfo c)
    {
        if (c?.nodes == null || c.links == null || c.gates == null || c.lids == null || c.nodes.Length == 0 || c.links.Length == 0 || c.gates.Length == 0) return null;
        int n = c.nodes.Length / 5;
        if (c.nodes.Length % 5 != 0 || c.links.Length % 2 != 0 || c.lids.Length % 6 != 0) return null;
        foreach (int k in c.links) if (k < 0 || k >= n) return null;
        foreach (int k in c.gates) if (k < 0 || k >= n) return null;
        foreach (float v in c.nodes) if (float.IsNaN(v) || float.IsInfinity(v)) return null;
        return new CaveRoutes(c);
    }

    /// <summary>Is (x, z) over a window of the caves, seen from above? Its rim's height with it.</summary>
    internal bool Lid(float x, float z, float margin, out float rim)
    {
        for (int k = 0; k + 5 < lids.Length; k += 6)
        {
            float a = lids[k + 4] * (float)Math.PI / 180f, cos = (float)Math.Cos(a), sin = (float)Math.Sin(a), dx = x - lids[k], dz = z - lids[k + 1];
            float u = (dx * cos + dz * sin) / (lids[k + 2] + margin), v = (dz * cos - dx * sin) / (lids[k + 3] + margin);
            if (u * u + v * v < 1f) { rim = lids[k + 5]; return true; }
        }
        rim = 0f;
        return false;
    }

    /// <summary>Under the land, or down a window. `ground` is the land's height there.</summary>
    internal bool Inside(Vec3 p, float ground) => p.Y < ground - 8f || Lid(p.X, p.Z, 0f, out float rim) && p.Y < rim - 10f;

    /// <summary>What to do next at p on the way to `goal`: the point to fly to and, on the way through the caves, the speed for the bend ahead.
    /// `altitude` is the height over the ground the pilot asked for, `reach` how far ahead the point lies.</summary>
    internal CaveLeg Next(Vec3 p, float ground, Vec3 goal, float goalGround, float altitude, float reach, out Vec3 aim, out float pace)
    {
        aim = goal; pace = MaxPace;
        bool inside = Inside(p, ground), goalInside = Inside(goal, goalGround);
        Place here = default;
        bool porch = !inside && Porch(p, out here);   // between a way in and the cliff
        if (!inside && !porch)
        {
            if (goalInside)
            {
                int gate = Gate(p, Nearest(goal), goal);
                if (gate < 0) return CaveLeg.Free;
                aim = Fly(gate, altitude);
                Vec3 off = aim - p;
                float level = off.Horizontal.Length;
                if (level > half[gate] || Math.Abs(off.Y) > 120f)
                {
                    float need = -off.Y / Glide;                       // too high to glide in: away from it first, losing height on the way
                    if (need > level + 150f)
                    {
                        Vec3 away = high[gate] > 0f ? (at[gate] - at[hop[gate, Nearest(goal).A]]).Horizontal : (p - at[gate]).Horizontal;
                        away = away.SqrLength > 1f ? away.Normalized : Vec3.Forward;
                        aim = p + away * reach - Vec3.Up * (.75f * Glide * reach);
                    }
                    return CaveLeg.ToGate;
                }
                int next = hop[gate, Nearest(goal).A];
                here = new Place(gate, next, Along(at[gate], at[next], p));   // on from where it is: a window's gate hangs above the rim
            }
            else
            {
                if (!Lid(p.X, p.Z, 60f, out float rim) || p.Y > rim + 400f) return CaveLeg.Free;
                Vec3 flat = (goal - p).Horizontal;                     // over a window: straight across, at the rim's height and not the floor's
                aim = p + flat.Normalized * Math.Min(reach, flat.Length);
                aim = new Vec3(aim.X, rim + Math.Max(altitude, Over), aim.Z);
                return CaveLeg.Follow;
            }
        }
        else if (inside) here = Nearest(p);

        Place there;
        if (goalInside) there = Nearest(goal);
        else
        {
            int gate = Gate(goal, here, p);
            if (gate < 0 || porch && (at[gate] - p).Horizontal.Length < 40f) return CaveLeg.Free;
            there = new Place(gate, gate, 0f);
            goal = at[gate];
        }

        Vec3 start = Fly(here, altitude), end = goalInside ? new Vec3(goal.X, Fly(there, altitude).Y, goal.Z) : Fly(there, altitude);
        Vec3 one = Walk(start, here, there, end, altitude, reach, out float total, out Vec3 ahead, out float wide);
        Vec3 two = Walk(start, here, there, end, altitude, 2f * reach, out _, out _, out _);
        aim = one + new Vec3(ahead.Z, 0f, -ahead.X) * (Math.Min(.22f * wide, 35f) * Math.Min(1f, Math.Max(0f, (total - reach) / 100f)));   // keep right, but come to the goal itself
        pace = Math.Min(Bend(start, one, two), goalInside ? 3f + 1.5f * (float)Math.Sqrt(total) : MaxPace);
        return CaveLeg.Follow;
    }

    /// <summary>Half the headroom at p in the caves, or a height too great to matter.</summary>
    internal float Middle(Vec3 p, float ground)
    {
        if (!Inside(p, ground)) return float.MaxValue;
        Place q = Nearest(p);
        float room = high[q.A] + (high[q.B] - high[q.A]) * q.T;
        return high[q.A] > 0f && high[q.B] > 0f ? Math.Max(Low, .5f * room) : float.MaxValue;
    }

    /// <summary>How far the hover law may lean the rotor at a speed, as a tangent. The game's autopilot hands over a helicopter that has dived down a cliff at 130 m/s;
    /// braked with a hover's lean it stands on its tail and falls.</summary>
    internal static float Tilt(float speed) => MaxTilt * Math.Min(1f, Slow / Math.Max(speed, 1f));

    /// <summary>The speed the circle through three points of the way allows.</summary>
    private static float Bend(Vec3 a, Vec3 b, Vec3 c)
    {
        Vec3 u = (b - a).Horizontal, v = (c - b).Horizontal, w = (c - a).Horizontal;
        float cross = Math.Abs(u.X * v.Z - u.Z * v.X);
        float pace = cross < 1f ? MaxPace : (float)Math.Sqrt(SideAccel * u.Length * v.Length * w.Length / (2f * cross));
        return Math.Min(MaxPace, Math.Max(MinPace, pace));
    }

    private float Height(int k, float altitude) => at[k].Y + (high[k] > 0f ? Math.Min(Math.Max(altitude, Low), Math.Max(Low, .5f * high[k])) : 0f);
    private Vec3 Fly(int k, float altitude) => new Vec3(at[k].X, Height(k, altitude), at[k].Z);
    private Vec3 Fly(Place q, float altitude) => Vec3.Lerp(Fly(q.A, altitude), Fly(q.B, altitude), q.T);

    /// <summary>The point `reach` metres along the way from `start` on one link to `end` on another; the length of the whole way, its direction and half width there.</summary>
    private Vec3 Walk(Vec3 start, Place here, Place there, Vec3 end, float altitude, float reach, out float total, out Vec3 ahead, out float wide)
    {
        Vec3 from = start, found = end;
        ahead = Vec3.Zero; total = 0f; wide = Math.Min(half[there.A], half[there.B]);
        bool same = here.A == there.A && here.B == there.B || here.A == there.B && here.B == there.A;
        int node = -1, last = -1;
        if (!same)
        {
            float best = float.PositiveInfinity;
            foreach (int e in new[] { here.A, here.B })
                foreach (int f in new[] { there.A, there.B })
                {
                    float d = (Fly(e, altitude) - start).Length + far[e, f] + (end - Fly(f, altitude)).Length;
                    if (d < best) { best = d; node = e; last = f; }
                }
        }
        bool open = true;
        for (int guard = 0; guard <= at.Length + 1; guard++)
        {
            Vec3 to = node >= 0 ? Fly(node, altitude) : end;
            float d = (to - from).Length;
            if (open && d > 0f && (total + d >= reach || node < 0))
            {
                found = total + d >= reach ? Vec3.Lerp(from, to, (reach - total) / d) : to;
                ahead = (to - from).Horizontal.Normalized;
                if (node >= 0) wide = half[node];
                open = false;
            }
            total += d;
            if (node < 0) break;
            from = to;
            node = node == last ? -1 : hop[node, last];
        }
        return found;
    }

    /// <summary>The way in that makes the shortest trip between a point outside and a place in the caves.</summary>
    private int Gate(Vec3 outside, Place place, Vec3 within)
    {
        int found = -1;
        float best = float.PositiveInfinity;
        foreach (int g in gates)
            foreach (int e in new[] { place.A, place.B })
            {
                float d = (at[g] - outside).Length + far[g, e] + (at[e] - within).Length;
                if (d < best) { best = d; found = g; }
            }
        return found;
    }

    /// <summary>How far along a to b the point nearest to p lies, 0 to 1.</summary>
    private static float Along(Vec3 a, Vec3 b, Vec3 p) => Math.Min(1f, Math.Max(0f, Vec3.Dot(p - a, b - a) / Math.Max((b - a).SqrLength, 1f)));

    private bool Porch(Vec3 p, out Place place)
    {
        place = default;
        foreach (int g in gates)
        {
            if (high[g] <= 0f || p.Y > at[g].Y + 150f || p.Y < at[g].Y - 60f) continue;
            for (int k = 0; k < links.Length; k += 2)
            {
                if (links[k] != g && links[k + 1] != g) continue;
                Vec3 a = at[links[k]].Horizontal, b = at[links[k + 1]].Horizontal, q = p.Horizontal;
                float t = Along(a, b, q);
                if (t <= 0f || t >= 1f || (Vec3.Lerp(a, b, t) - q).Length > half[g]) continue;
                place = new Place(links[k], links[k + 1], t);
                return true;
            }
        }
        return false;
    }

    private Place Nearest(Vec3 p)
    {
        var found = new Place(links[0], links[1], 0f);
        float best = float.PositiveInfinity;
        for (int k = 0; k < links.Length; k += 2)
        {
            int i = links[k], j = links[k + 1];
            Vec3 a = at[i] + Vec3.Up * (.5f * high[i]), b = at[j] + Vec3.Up * (.5f * high[j]);
            float t = Along(a, b, p), off = (Vec3.Lerp(a, b, t) - p).Length - (half[i] + (half[j] - half[i]) * t);
            if (off < best) { best = off; found = new Place(i, j, t); }
        }
        return found;
    }
}
