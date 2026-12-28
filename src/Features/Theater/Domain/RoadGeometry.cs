using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>Lengths and places on the roads between towns, and where on them troops stand.</summary>
internal static class RoadGeometry
{
    public const float MaxWireRoadStepM = 50000f;

    /// <summary>Defenders keep at least this far apart from those of the next town, half of it each.</summary>
    private const float NoMansHalfM = 900f;
    private const float HoldNearestM = 300f;
    private const float HoldFarthestM = 2200f;
    private const float FormUpShortM = 7000f;

    /// <summary>
    /// Metres from a town to where its defenders stand on a road of this length: in front of it, yet near enough to
    /// count for it (<see cref="WarRules.MinTownReachM"/>).
    /// </summary>
    public static float HoldM(float roadM) => Math.Clamp(0.5f * roadM - NoMansHalfM, HoldNearestM, HoldFarthestM);

    /// <summary>Metres from our town to where an attack along the road forms up, out of reach of the defenders at the other end.</summary>
    public static float FormUpM(float roadM) => MathF.Max(HoldM(roadM), roadM - FormUpShortM);

    /// <summary>A place on a road, in metres from one of its towns.</summary>
    public static (float X, float Z) At(Link road, Zone a, Zone b, bool fromA, float metres)
    {
        float share = Math.Clamp(metres / MathF.Max(1f, road.LengthM), 0.02f, 0.98f);
        return SampleRoadPath(road.RoadPath, a.X, a.Z, b.X, b.Z, fromA ? share : 1f - share, out _, out _);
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

    /// <summary>Where the two owners of a contested road hold it.</summary>
    public static (WarPoint A, WarPoint B) HoldPoints(Link road, Zone a, Zone b)
    {
        float metres = HoldM(road.LengthM);
        (float ax, float az) = At(road, a, b, fromA: true, metres);
        (float bx, float bz) = At(road, a, b, fromA: false, metres);
        return (new WarPoint(ax, az), new WarPoint(bx, bz));
    }
}
