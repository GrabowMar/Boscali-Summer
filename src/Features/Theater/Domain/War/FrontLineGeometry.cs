using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Theater.Domain.War;

internal static class FrontLineGeometry
{
    private readonly struct LinkAnchor
    {
        public readonly Link Link;
        public readonly float X;
        public readonly float Z;
        public readonly float TangentX;
        public readonly float TangentZ;

        public LinkAnchor(Link link, float x, float z, float tangentX, float tangentZ)
        {
            Link = link;
            X = x;
            Z = z;
            TangentX = tangentX;
            TangentZ = tangentZ;
        }
    }

    public static float ComputeStrengthRatio(float strengthA, float strengthB)
    {
        float a = float.IsFinite(strengthA) && strengthA > 0f ? strengthA : 0f;
        float b = float.IsFinite(strengthB) && strengthB > 0f ? strengthB : 0f;
        float sum = a + b;
        if (sum <= 0f) return 0.5f;

        float raw = a / sum;
        if (a > 0f && b > 0f)
            return Math.Clamp(raw, WarRules.MinFrontRatioBothPositive, WarRules.MaxFrontRatioBothPositive);

        return Math.Clamp(raw, WarRules.MinFrontRatioOneZero, WarRules.MaxFrontRatioOneZero);
    }

    public static float ComputePathLength(
        IReadOnlyList<(float X, float Z)> roadPath,
        float fallbackAx,
        float fallbackAz,
        float fallbackBx,
        float fallbackBz)
    {
        if (roadPath == null || roadPath.Count < 2)
            return MathF.Sqrt((fallbackBx - fallbackAx) * (fallbackBx - fallbackAx) + (fallbackBz - fallbackAz) * (fallbackBz - fallbackAz));

        float total = 0f;
        for (int i = 1; i < roadPath.Count; i++)
        {
            float dx = roadPath[i].X - roadPath[i - 1].X;
            float dz = roadPath[i].Z - roadPath[i - 1].Z;
            total += MathF.Sqrt(dx * dx + dz * dz);
        }
        return total;
    }

    public static (float X, float Z) SampleRoadPath(
        IReadOnlyList<(float X, float Z)> roadPath,
        float fallbackAx,
        float fallbackAz,
        float fallbackBx,
        float fallbackBz,
        float ratio,
        out float tangentX,
        out float tangentZ)
    {
        float t = float.IsFinite(ratio) ? Math.Clamp(ratio, 0f, 1f) : 0.5f;
        bool hasPath = roadPath != null && roadPath.Count >= 2;
        int count = hasPath ? roadPath.Count : 2;

        float totalLen = 0f;
        for (int i = 1; i < count; i++)
        {
            (float x0, float z0) = hasPath ? roadPath[i - 1] : (fallbackAx, fallbackAz);
            (float x1, float z1) = hasPath ? roadPath[i] : (fallbackBx, fallbackBz);
            float dx = x1 - x0;
            float dz = z1 - z0;
            totalLen += MathF.Sqrt(dx * dx + dz * dz);
        }

        if (totalLen <= 1e-4f)
        {
            (float x0, float z0) = hasPath ? roadPath[0] : (fallbackAx, fallbackAz);
            (float x1, float z1) = hasPath ? roadPath[count - 1] : (fallbackBx, fallbackBz);
            tangentX = 1f;
            tangentZ = 0f;
            return ((x0 + x1) * 0.5f, (z0 + z1) * 0.5f);
        }

        float targetDist = t * totalLen;
        float walked = 0f;
        for (int i = 1; i < count; i++)
        {
            (float x0, float z0) = hasPath ? roadPath[i - 1] : (fallbackAx, fallbackAz);
            (float x1, float z1) = hasPath ? roadPath[i] : (fallbackBx, fallbackBz);
            float dx = x1 - x0;
            float dz = z1 - z0;
            float segLen = MathF.Sqrt(dx * dx + dz * dz);
            if (segLen <= 1e-5f) continue;

            if (walked + segLen >= targetDist || i == count - 1)
            {
                float localT = Math.Clamp((targetDist - walked) / segLen, 0f, 1f);
                tangentX = dx / segLen;
                tangentZ = dz / segLen;
                return (x0 + dx * localT, z0 + dz * localT);
            }
            walked += segLen;
        }

        (float fx, float fz) = hasPath ? roadPath[count - 1] : (fallbackBx, fallbackBz);
        tangentX = 1f;
        tangentZ = 0f;
        return (fx, fz);
    }

    public static void BuildFrontComponents(
        IReadOnlyDictionary<int, Zone> zones,
        IReadOnlyList<Link> links,
        List<FrontLineComponent> output)
    {
        if (output == null) return;
        output.Clear();
        if (zones == null || links == null || links.Count == 0) return;

        var contested = new List<Link>(links.Count);
        for (int i = 0; i < links.Count; i++)
        {
            Link link = links[i];
            if (link == null) continue;
            if (!zones.TryGetValue(link.ZoneA, out Zone za) || !zones.TryGetValue(link.ZoneB, out Zone zb)) continue;
            if (za.Owner == zb.Owner) continue;
            contested.Add(link);
        }

        if (contested.Count == 0) return;
        contested.Sort((a, b) => a.Id.CompareTo(b.Id));

        var visited = new bool[contested.Count];
        var queue = new Queue<int>(16);
        var compLinks = new List<Link>(16);
        var anchors = new List<LinkAnchor>(16);
        var ordered = new List<(float X, float Z)>(16);
        int nextComponentId = 1;

        for (int i = 0; i < contested.Count; i++)
        {
            if (visited[i]) continue;
            visited[i] = true;
            compLinks.Clear();
            queue.Clear();
            queue.Enqueue(i);

            (byte pairLo, byte pairHi) = OwnerPair(zones, contested[i]);

            while (queue.Count > 0)
            {
                int curIdx = queue.Dequeue();
                Link cur = contested[curIdx];
                compLinks.Add(cur);

                for (int j = 0; j < contested.Count; j++)
                {
                    if (visited[j]) continue;
                    Link cand = contested[j];
                    if (OwnerPair(zones, cand) != (pairLo, pairHi)) continue;
                    if (!SharesZone(cur, cand)) continue;
                    visited[j] = true;
                    queue.Enqueue(j);
                }
            }

            compLinks.Sort((a, b) => a.Id.CompareTo(b.Id));
            anchors.Clear();
            var linkIds = new int[compLinks.Count];
            for (int k = 0; k < compLinks.Count; k++)
            {
                Link link = compLinks[k];
                linkIds[k] = link.Id;
                Zone za = zones[link.ZoneA];
                Zone zb = zones[link.ZoneB];
                float ratio = ComputeStrengthRatio(za.Strength, zb.Strength);
                (float px, float pz) = SampleRoadPath(link.RoadPath, za.X, za.Z, zb.X, zb.Z, ratio, out float tx, out float tz);
                anchors.Add(new LinkAnchor(link, px, pz, tx, tz));
            }

            (float X, float Z)[] polyline;
            if (anchors.Count == 1)
            {
                LinkAnchor a = anchors[0];
                float len = a.Link.LengthM > 0f
                    ? a.Link.LengthM
                    : ComputePathLength(a.Link.RoadPath, zones[a.Link.ZoneA].X, zones[a.Link.ZoneA].Z, zones[a.Link.ZoneB].X, zones[a.Link.ZoneB].Z);
                float wing = Math.Clamp(len * WarRules.LinkWingLengthFraction, WarRules.MinLinkWingHalfSpanM, WarRules.MaxLinkWingHalfSpanM);
                float nx = -a.TangentZ;
                float nz = a.TangentX;
                polyline = new[]
                {
                    (a.X - nx * wing, a.Z - nz * wing),
                    (a.X, a.Z),
                    (a.X + nx * wing, a.Z + nz * wing),
                };
            }
            else
            {
                OrderAnchors(anchors, ordered);
                polyline = SmoothPolylineChaikin(ordered, iterations: 2);
            }

            byte sideA = pairLo != 0 ? pairLo : pairHi;
            byte sideB = pairLo != 0 ? pairHi : (byte)0;
            output.Add(new FrontLineComponent(nextComponentId++, sideA, sideB, linkIds, polyline));
        }
    }

    public static (float X, float Z)[] SmoothPolylineChaikin(IReadOnlyList<(float X, float Z)> input, int iterations = 2)
    {
        if (input == null || input.Count == 0) return Array.Empty<(float X, float Z)>();

        var deduped = new List<(float X, float Z)>(input.Count);
        for (int i = 0; i < input.Count; i++)
        {
            if (deduped.Count == 0)
            {
                deduped.Add(input[i]);
                continue;
            }
            (float px, float pz) = deduped[deduped.Count - 1];
            float dx = input[i].X - px;
            float dz = input[i].Z - pz;
            if (dx * dx + dz * dz > 1e-4f)
                deduped.Add(input[i]);
        }

        if (deduped.Count <= 2 || iterations <= 0)
            return deduped.ToArray();

        List<(float X, float Z)> cur = deduped;
        for (int iter = 0; iter < iterations; iter++)
        {
            var next = new List<(float X, float Z)>(cur.Count * 2);
            next.Add(cur[0]);
            for (int i = 0; i < cur.Count - 1; i++)
            {
                (float x0, float z0) = cur[i];
                (float x1, float z1) = cur[i + 1];
                if (i > 0)
                    next.Add((0.75f * x0 + 0.25f * x1, 0.75f * z0 + 0.25f * z1));
                if (i + 1 < cur.Count - 1)
                    next.Add((0.25f * x0 + 0.75f * x1, 0.25f * z0 + 0.75f * z1));
            }
            next.Add(cur[cur.Count - 1]);
            cur = next;
        }
        return cur.ToArray();
    }

    private static (byte Lo, byte Hi) OwnerPair(IReadOnlyDictionary<int, Zone> zones, Link link)
    {
        byte a = zones[link.ZoneA].Owner;
        byte b = zones[link.ZoneB].Owner;
        return a <= b ? (a, b) : (b, a);
    }

    private static bool SharesZone(Link a, Link b) =>
        a.ZoneA == b.ZoneA || a.ZoneA == b.ZoneB || a.ZoneB == b.ZoneA || a.ZoneB == b.ZoneB;

    private static void OrderAnchors(List<LinkAnchor> anchors, List<(float X, float Z)> ordered)
    {
        ordered.Clear();
        int n = anchors.Count;
        if (n == 0) return;
        if (n == 1)
        {
            ordered.Add((anchors[0].X, anchors[0].Z));
            return;
        }

        // Find farthest pair to pick a deterministic extreme start anchor.
        int bestA = 0;
        float bestDistSq = -1f;
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                float d2 = DistSq(anchors[i].X, anchors[i].Z, anchors[j].X, anchors[j].Z);
                if (d2 > bestDistSq)
                {
                    bestDistSq = d2;
                    bestA = IsEarlierPoint(anchors[i], anchors[j]) ? i : j;
                }
            }
        }

        var used = new bool[n];
        var order = new int[n];
        order[0] = bestA;
        used[bestA] = true;

        for (int step = 1; step < n; step++)
        {
            int prev = order[step - 1];
            int pick = -1;
            float minD2 = float.MaxValue;
            for (int j = 0; j < n; j++)
            {
                if (used[j]) continue;
                float d2 = DistSq(anchors[prev].X, anchors[prev].Z, anchors[j].X, anchors[j].Z);
                if (d2 < minD2 || (MathF.Abs(d2 - minD2) <= 1e-3f && pick >= 0 && anchors[j].Link.Id < anchors[pick].Link.Id))
                {
                    minD2 = d2;
                    pick = j;
                }
            }
            order[step] = pick;
            used[pick] = true;
        }

        // 2-opt uncrossing pass for clean non-intersecting polyline order.
        if (n >= 4 && n <= 64)
        {
            bool improved = true;
            int guard = 0;
            while (improved && guard++ < 32)
            {
                improved = false;
                for (int i = 0; i < n - 3; i++)
                {
                    LinkAnchor a = anchors[order[i]];
                    LinkAnchor b = anchors[order[i + 1]];
                    float ab = Dist(a.X, a.Z, b.X, b.Z);
                    for (int j = i + 2; j < n - 1; j++)
                    {
                        LinkAnchor c = anchors[order[j]];
                        LinkAnchor d = anchors[order[j + 1]];
                        float cd = Dist(c.X, c.Z, d.X, d.Z);
                        float ac = Dist(a.X, a.Z, c.X, c.Z);
                        float bd = Dist(b.X, b.Z, d.X, d.Z);
                        if (ac + bd + 1e-2f < ab + cd)
                        {
                            Array.Reverse(order, i + 1, j - i);
                            b = anchors[order[i + 1]];
                            ab = Dist(a.X, a.Z, b.X, b.Z);
                            improved = true;
                        }
                    }
                }
            }
        }

        for (int i = 0; i < n; i++)
            ordered.Add((anchors[order[i]].X, anchors[order[i]].Z));
    }

    private static bool IsEarlierPoint(in LinkAnchor a, in LinkAnchor b)
    {
        if (MathF.Abs(a.X - b.X) > 1e-2f) return a.X < b.X;
        if (MathF.Abs(a.Z - b.Z) > 1e-2f) return a.Z < b.Z;
        return a.Link.Id < b.Link.Id;
    }

    private static float DistSq(float x0, float z0, float x1, float z1)
    {
        float dx = x1 - x0;
        float dz = z1 - z0;
        return dx * dx + dz * dz;
    }

    private static float Dist(float x0, float z0, float x1, float z1) =>
        MathF.Sqrt(DistSq(x0, z0, x1, z1));
}
