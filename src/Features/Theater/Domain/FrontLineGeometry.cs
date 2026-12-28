using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Pure geometry of the front line on the map: where it crosses each contested road, smoothing so it does not jitter,
/// joining crossings into lines, and road path lengths.
/// </summary>
internal static class FrontLineGeometry
{
    public const float MaxWireRoadStepM = 50000f;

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

    /// <summary>
    /// Updates EMA-smoothed strength ratios on contested links and only commits a new frontline ratio
    /// when the smoothed value crosses <see cref="WarRules.FrontRatioDeadband"/> AND moves by at least
    /// <see cref="WarRules.FrontAnchorMinShiftM"/> meters (eliminating jitter and hold-position breaks).
    /// </summary>
    public static bool UpdateSmoothedFrontRatios(
        IReadOnlyDictionary<int, Zone> zones,
        IReadOnlyList<Link> links,
        bool snapInitial = false) =>
        UpdateSmoothedFrontRatios(zones, links, snapInitial, out _);

    public static bool UpdateSmoothedFrontRatios(
        IReadOnlyDictionary<int, Zone> zones,
        IReadOnlyList<Link> links,
        bool snapInitial,
        out bool stillConverging)
    {
        stillConverging = false;
        if (zones == null || links == null || links.Count == 0) return false;
        bool committedAny = false;
        for (int i = 0; i < links.Count; i++)
        {
            Link link = links[i];
            if (link == null) continue;
            if (!zones.TryGetValue(link.ZoneA, out Zone za) || !zones.TryGetValue(link.ZoneB, out Zone zb)) continue;
            if (za.Owner == zb.Owner)
            {
                link.SmoothedFrontRatio = 0.5f;
                link.CommittedFrontRatio = 0.5f;
                continue;
            }

            float raw = float.IsFinite(link.HeldRatio)
                ? Math.Clamp(link.HeldRatio, WarRules.MinFrontRatioOneZero, WarRules.MaxFrontRatioOneZero)
                : ComputeStrengthRatio(za.Strength, zb.Strength);
            if (snapInitial || !float.IsFinite(link.SmoothedFrontRatio) || !float.IsFinite(link.CommittedFrontRatio))
            {
                if (MathF.Abs(link.CommittedFrontRatio - raw) > 1e-4f)
                    committedAny = true;
                link.SmoothedFrontRatio = raw;
                link.CommittedFrontRatio = raw;
                continue;
            }

            float smoothed = link.SmoothedFrontRatio + (raw - link.SmoothedFrontRatio) * WarRules.FrontRatioEmaAlpha;
            link.SmoothedFrontRatio = smoothed;
            if (MathF.Abs(raw - smoothed) > 0.005f)
                stillConverging = true;

            float deltaRatio = MathF.Abs(smoothed - link.CommittedFrontRatio);
            if (deltaRatio >= WarRules.FrontRatioDeadband)
            {
                float shiftM = link.LengthM > 0f ? deltaRatio * link.LengthM : WarRules.FrontAnchorMinShiftM;
                if (shiftM >= WarRules.FrontAnchorMinShiftM)
                {
                    link.CommittedFrontRatio = smoothed;
                    committedAny = true;
                }
            }
        }
        return committedAny;
    }

    /// <summary>
    /// Where the troops on a contested road put the front. Their strength in the towns decides it inside
    /// no-man's-land, a stand-off ahead of the foremost group of each side; groups closer than that share the gap.
    /// The foremost places are NaN for a side without troops there.
    /// </summary>
    public static float HeldRatio(float foremostA, float foremostB, float strengthRatio, float lengthM)
    {
        float standoff = lengthM > 1f ? WarRules.FrontStandoffM / lengthM : 0f;
        float low = float.IsNaN(foremostA) ? 0f : foremostA + standoff;
        float high = float.IsNaN(foremostB) ? 1f : foremostB - standoff;
        return low <= high ? Math.Clamp(strengthRatio, low, high) : 0.5f * (low + high);
    }

    /// <summary>
    /// Computes a canonical unit facing normal pointing from friendly positions toward the enemy centroid,
    /// independent of polyline draw direction so front formations and support trucks never invert.
    /// </summary>
    public static void ComputeFacingNormal(
        IReadOnlyDictionary<int, Zone> zones,
        IReadOnlyDictionary<int, Link> links,
        byte side,
        WarPoint[] controlPoints,
        int[] linkIds,
        out float fx,
        out float fz)
    {
        fx = 0f;
        fz = 1f;
        if (zones == null || side == 0) return;

        float friendX = 0f, friendZ = 0f;
        int friendN = 0;
        float enemyX = 0f, enemyZ = 0f;
        int enemyN = 0;

        if (linkIds != null && links != null)
        {
            for (int i = 0; i < linkIds.Length; i++)
            {
                if (!links.TryGetValue(linkIds[i], out Link l)) continue;
                if (!zones.TryGetValue(l.ZoneA, out Zone za) || !zones.TryGetValue(l.ZoneB, out Zone zb)) continue;
                if (za.Owner == side && zb.Owner != side)
                {
                    friendX += za.X; friendZ += za.Z; friendN++;
                    enemyX += zb.X; enemyZ += zb.Z; enemyN++;
                }
                else if (zb.Owner == side && za.Owner != side)
                {
                    friendX += zb.X; friendZ += zb.Z; friendN++;
                    enemyX += za.X; enemyZ += za.Z; enemyN++;
                }
            }
        }

        if (controlPoints != null && controlPoints.Length >= 2)
        {
            float cx = 0f, cz = 0f;
            for (int i = 0; i < controlPoints.Length; i++)
            {
                cx += controlPoints[i].X;
                cz += controlPoints[i].Z;
            }
            cx /= controlPoints.Length;
            cz /= controlPoints.Length;

            if (enemyN == 0)
            {
                float bestSq = float.MaxValue;
                foreach (Zone z in zones.Values)
                {
                    if (z.Owner == 0 || z.Owner == side) continue;
                    float dx = z.X - cx;
                    float dz = z.Z - cz;
                    float sq = dx * dx + dz * dz;
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        enemyX = z.X;
                        enemyZ = z.Z;
                        enemyN = 1;
                    }
                }
            }
            else
            {
                enemyX /= enemyN;
                enemyZ /= enemyN;
            }

            float tanX = controlPoints[controlPoints.Length - 1].X - controlPoints[0].X;
            float tanZ = controlPoints[controlPoints.Length - 1].Z - controlPoints[0].Z;
            float tanLen = MathF.Sqrt(tanX * tanX + tanZ * tanZ);
            if (tanLen > 1e-3f)
            {
                float nx = -tanZ / tanLen;
                float nz = tanX / tanLen;
                if (enemyN > 0)
                {
                    float toEx = enemyX - cx;
                    float toEz = enemyZ - cz;
                    if (nx * toEx + nz * toEz < 0f)
                    {
                        nx = -nx;
                        nz = -nz;
                    }
                }
                fx = nx;
                fz = nz;
                return;
            }
        }

        if (friendN > 0 && enemyN > 0)
        {
            float dx = (enemyX / enemyN) - (friendX / friendN);
            float dz = (enemyZ / enemyN) - (friendZ / friendN);
            float len = MathF.Sqrt(dx * dx + dz * dz);
            if (len > 1e-3f)
            {
                fx = dx / len;
                fz = dz / len;
            }
        }
    }

    public static (float Fx, float Fz) ComputeFacingNormal(
        WarModel model,
        byte side,
        WarPoint[] controlPoints,
        int[] linkIds = null)
    {
        if (model == null || side == 0) return (0f, 1f);
        var zoneDict = new Dictionary<int, Zone>(model.Zones.Count);
        for (int i = 0; i < model.Zones.Count; i++) zoneDict[model.Zones[i].Id] = model.Zones[i];
        Dictionary<int, Link> linkDict = null;
        if (linkIds != null && linkIds.Length > 0)
        {
            linkDict = new Dictionary<int, Link>(model.Links.Count);
            for (int i = 0; i < model.Links.Count; i++) linkDict[model.Links[i].Id] = model.Links[i];
        }
        ComputeFacingNormal(zoneDict, linkDict, side, controlPoints, linkIds, out float fx, out float fz);
        return (fx, fz);
    }

    /// <summary>
    /// Ensures consecutive points in a road path are within <paramref name="maxStepM"/> so 2m short delta-coding
    /// on WarNet v10 never overflows on long straight-line sea/air fallback links.
    /// </summary>
    public static WarPoint[] SubdivideRoadPathForWire(WarPoint[] points, float maxStepM = MaxWireRoadStepM)
    {
        if (points == null || points.Length <= 1) return points ?? Array.Empty<WarPoint>();
        float stepLimit = maxStepM > 1000f ? maxStepM : MaxWireRoadStepM;
        float limitSq = stepLimit * stepLimit;

        bool needsSplit = false;
        for (int i = 1; i < points.Length; i++)
        {
            float dx = points[i].X - points[i - 1].X;
            float dz = points[i].Z - points[i - 1].Z;
            if (dx * dx + dz * dz > limitSq) { needsSplit = true; break; }
        }
        if (!needsSplit) return points;

        var result = new List<WarPoint>(points.Length + 4) { points[0] };
        for (int i = 1; i < points.Length; i++)
        {
            WarPoint a = points[i - 1];
            WarPoint b = points[i];
            float dx = b.X - a.X;
            float dz = b.Z - a.Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist > stepLimit)
            {
                int segs = (int)MathF.Ceiling(dist / stepLimit);
                for (int s = 1; s < segs; s++)
                {
                    float t = s / (float)segs;
                    result.Add(new WarPoint(a.X + dx * t, a.Z + dz * t));
                }
            }
            result.Add(b);
        }
        return result.ToArray();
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

    /// <summary>
    /// The first other town a road leads through, as an index into the list; -1 = none. A town that is nearer to one of
    /// the two ends than to the road is beside it, not on the way.
    /// </summary>
    public static int TownOnTheWay(IReadOnlyList<Zone> towns, IReadOnlyList<(float X, float Z)> roadPath, Zone a, Zone b)
    {
        float length = ComputePathLength(roadPath, a.X, a.Z, b.X, b.Z);
        float nearestM = float.PositiveInfinity;
        int first = -1;
        for (int i = 0; i < towns.Count; i++)
        {
            Zone town = towns[i];
            if (town.Id == a.Id || town.Id == b.Id) continue;
            float along = length * ProjectOnRoad(roadPath, a.X, a.Z, b.X, b.Z, town.X, town.Z, out float off);
            if (off <= town.RadiusM && off < MathF.Min(along, length - along) && along < nearestM) (first, nearestM) = (i, along);
        }
        return first;
    }

    /// <summary>
    /// True when a road through a third town only joins two others that end there. Both must be shorter, so of a few
    /// towns close together none loses its way to the rest. Lengths are infinite where there is no road, and
    /// <paramref name="via"/> is the town on the way, -1 = none.
    /// </summary>
    public static bool IsThroughRoad(
        IReadOnlyList<(int A, int B)> edges, IReadOnlyList<float> roadM, IReadOnlyList<int> via, int edge)
    {
        int town = via[edge];
        if (town < 0) return false;
        int shorter = 0;
        for (int i = 0; i < edges.Count; i++)
        {
            if (roadM[i] >= roadM[edge] || (edges[i].A != town && edges[i].B != town)) continue;
            int other = edges[i].A == town ? edges[i].B : edges[i].A;
            if (other == edges[edge].A || other == edges[edge].B) shorter++;
        }
        return shorter == 2;
    }

    /// <summary>Nearest place on a road: its share of the length from the start, and how far off the road the point is.</summary>
    public static float ProjectOnRoad(
        IReadOnlyList<(float X, float Z)> roadPath,
        float fallbackAx,
        float fallbackAz,
        float fallbackBx,
        float fallbackBz,
        float x,
        float z,
        out float offM)
    {
        bool hasPath = roadPath != null && roadPath.Count >= 2;
        int count = hasPath ? roadPath.Count : 2;
        float walked = 0f;
        float along = 0f;
        float bestSq = float.PositiveInfinity;
        for (int i = 1; i < count; i++)
        {
            (float x0, float z0) = hasPath ? roadPath[i - 1] : (fallbackAx, fallbackAz);
            (float x1, float z1) = hasPath ? roadPath[i] : (fallbackBx, fallbackBz);
            float dx = x1 - x0;
            float dz = z1 - z0;
            float segLen = MathF.Sqrt(dx * dx + dz * dz);
            float t = segLen > 1e-3f ? Math.Clamp(((x - x0) * dx + (z - z0) * dz) / (segLen * segLen), 0f, 1f) : 0f;
            float ox = x0 + dx * t - x;
            float oz = z0 + dz * t - z;
            float sq = ox * ox + oz * oz;
            if (sq < bestSq)
            {
                bestSq = sq;
                along = walked + segLen * t;
            }
            walked += segLen;
        }
        offM = MathF.Sqrt(bestSq);
        return walked > 1e-3f ? along / walked : 0f;
    }

    public static void BuildFrontComponents(
        IReadOnlyDictionary<int, Zone> zones,
        IReadOnlyList<Link> links,
        List<FrontLineComponent> output,
        bool useCommittedRatio = false,
        IReadOnlyList<FrontLineComponent> previousComponents = null)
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
        contested.Sort(CompareLinksCanonical);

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

            compLinks.Sort(CompareLinksCanonical);
            anchors.Clear();
            var linkIds = new int[compLinks.Count];
            for (int k = 0; k < compLinks.Count; k++)
            {
                Link link = compLinks[k];
                linkIds[k] = link.Id;
                Zone za = zones[link.ZoneA];
                Zone zb = zones[link.ZoneB];
                float ratio = useCommittedRatio ? CommittedRatio(link, za, zb) : ComputeStrengthRatio(za.Strength, zb.Strength);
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
                AlignOrientationWithPrevious(ordered, pairLo, pairHi, previousComponents);
                polyline = SmoothPolylineChaikin(ordered, iterations: 2);
            }

            byte sideA = pairLo != 0 ? pairLo : pairHi;
            byte sideB = pairLo != 0 ? pairHi : (byte)0;
            output.Add(new FrontLineComponent(nextComponentId++, sideA, sideB, linkIds, polyline));
        }
    }

    private static float CommittedRatio(Link link, Zone a, Zone b) => float.IsFinite(link.CommittedFrontRatio)
        ? Math.Clamp(link.CommittedFrontRatio, WarRules.MinFrontRatioOneZero, WarRules.MaxFrontRatioOneZero)
        : ComputeStrengthRatio(a.Strength, b.Strength);

    /// <summary>Two points on a contested road, one on each owner's side and equally far from its front line.</summary>
    public static (WarPoint A, WarPoint B) HoldPoints(Link link, Zone a, Zone b)
    {
        float ratio = CommittedRatio(link, a, b);
        float length = MathF.Max(1f, ComputePathLength(link.RoadPath, a.X, a.Z, b.X, b.Z));
        float off = MathF.Min(1500f / length, MathF.Min(ratio, 1f - ratio));
        (float ax, float az) = SampleRoadPath(link.RoadPath, a.X, a.Z, b.X, b.Z, ratio - off, out _, out _);
        (float bx, float bz) = SampleRoadPath(link.RoadPath, a.X, a.Z, b.X, b.Z, ratio + off, out _, out _);
        return (new WarPoint(ax, az), new WarPoint(bx, bz));
    }

    private static int CompareLinksCanonical(Link a, Link b)
    {
        int aLo = Math.Min(a.ZoneA, a.ZoneB);
        int bLo = Math.Min(b.ZoneA, b.ZoneB);
        int c = aLo.CompareTo(bLo);
        if (c != 0) return c;
        int aHi = Math.Max(a.ZoneA, a.ZoneB);
        int bHi = Math.Max(b.ZoneA, b.ZoneB);
        c = aHi.CompareTo(bHi);
        return c != 0 ? c : a.Id.CompareTo(b.Id);
    }

    private static void AlignOrientationWithPrevious(
        List<(float X, float Z)> ordered,
        byte pairLo,
        byte pairHi,
        IReadOnlyList<FrontLineComponent> previous)
    {
        if (ordered == null || ordered.Count < 2 || previous == null || previous.Count == 0) return;
        byte sideA = pairLo != 0 ? pairLo : pairHi;
        byte sideB = pairLo != 0 ? pairHi : (byte)0;

        (float sX, float sZ) = ordered[0];
        (float eX, float eZ) = ordered[ordered.Count - 1];
        FrontLineComponent best = null;
        float bestDistSq = float.MaxValue;

        for (int i = 0; i < previous.Count; i++)
        {
            FrontLineComponent c = previous[i];
            if (c == null || c.Points.Length < 2) continue;
            bool samePair = (c.SideA == sideA && c.SideB == sideB) || (c.SideA == sideB && c.SideB == sideA);
            if (!samePair) continue;
            (float psX, float psZ) = c.Points[0];
            (float peX, float peZ) = c.Points[c.Points.Length - 1];
            float dSame = DistSq(sX, sZ, psX, psZ) + DistSq(eX, eZ, peX, peZ);
            float dFlip = DistSq(sX, sZ, peX, peZ) + DistSq(eX, eZ, psX, psZ);
            float minD = MathF.Min(dSame, dFlip);
            if (minD < bestDistSq)
            {
                bestDistSq = minD;
                best = c;
            }
        }

        if (best == null) return;
        (float bsX, float bsZ) = best.Points[0];
        (float beX, float beZ) = best.Points[best.Points.Length - 1];
        float sameScore = DistSq(sX, sZ, bsX, bsZ) + DistSq(eX, eZ, beX, beZ);
        float flipScore = DistSq(sX, sZ, beX, beZ) + DistSq(eX, eZ, bsX, bsZ);
        if (flipScore + 1f < sameScore)
            ordered.Reverse();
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
