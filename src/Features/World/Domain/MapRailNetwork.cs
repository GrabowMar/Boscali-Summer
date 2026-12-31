using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>
/// Spatial hash index over a map's permanent baked railway polylines for zero-allocation rail sampling, switch selection
/// and railhead elevation lookup by armoured trains.
/// </summary>
internal sealed class MapRailNetwork : IMapRailPort
{
    public const float CellSizeM = 250f;
    public const float DefaultRailheadOffsetM = 0.45f;
    public const float MaxVerticalDistM = 6.0f;

    private const float MinSegmentHorizM = 0.05f;
    private const float HeadingWeightM = 25f;
    private const float VerticalPenaltyWeight = 0.5f;
    private const float MaxCurvature = 1f / 16f;

    internal static readonly MapRailNetwork Empty = new MapRailNetwork(Array.Empty<RailSegment>(), new CellIndex(CellSizeM), 0, 0f);

    /// <summary>Active live map's permanent railway index, or null on vanilla maps and maps without rails.</summary>
    internal static MapRailNetwork Active { get; set; }

    private readonly struct RailSegment
    {
        public readonly Vec3 A, B, Tangent;
        public readonly float Length, HorizDx, HorizDz, InvHorizLenSq;
        public readonly float CurvatureA, CurvatureB;
        public readonly int LineIndex;
        public readonly bool Elevated, Loop;

        public RailSegment(
            Vec3 a,
            Vec3 b,
            Vec3 tangent,
            float length,
            float horizDx,
            float horizDz,
            float invHorizLenSq,
            float curvatureA,
            float curvatureB,
            int lineIndex,
            bool elevated,
            bool loop)
        {
            A = a;
            B = b;
            Tangent = tangent;
            Length = length;
            HorizDx = horizDx;
            HorizDz = horizDz;
            InvHorizLenSq = invHorizLenSq;
            CurvatureA = curvatureA;
            CurvatureB = curvatureB;
            LineIndex = lineIndex;
            Elevated = elevated;
            Loop = loop;
        }
    }

    private readonly RailSegment[] segments;
    private readonly CellIndex cells;
    private readonly int lineCount;
    private readonly float totalKm;

    private MapRailNetwork(RailSegment[] segments, CellIndex cells, int lineCount, float totalKm)
    {
        this.segments = segments;
        this.cells = cells;
        this.lineCount = lineCount;
        this.totalKm = totalKm;
    }

    public bool HasRails => segments.Length > 0;
    public int LineCount => lineCount;
    public int SegmentCount => segments.Length;
    public float TotalKm => totalKm;

    /// <summary>Builds a spatial rail index from a parsed map manifest; returns <see cref="Empty"/> when no valid rails exist.</summary>
    public static MapRailNetwork FromManifest(MapManifest manifest, float railheadOffsetM = DefaultRailheadOffsetM) =>
        manifest != null ? FromRails(manifest.rails, railheadOffsetM) : Empty;

    /// <summary>Builds a spatial rail index from manifest rail definitions, lifting each bed point by <paramref name="railheadOffsetM"/>.</summary>
    public static MapRailNetwork FromRails(MapManifest.Rail[] rails, float railheadOffsetM = DefaultRailheadOffsetM)
    {
        if (rails == null || rails.Length == 0) return Empty;

        var built = new List<RailSegment>(256);
        var cells = new CellIndex(CellSizeM);
        var vertices = new List<Vec3>(64);
        int validLines = 0;
        double totalMetres = 0.0;

        for (int lineIndex = 0; lineIndex < rails.Length; lineIndex++)
        {
            MapManifest.Rail rail = rails[lineIndex];
            if (rail == null || rail.points == null || rail.points.Length < 6) continue;

            vertices.Clear();
            int rawCount = rail.points.Length / 3;
            for (int i = 0; i < rawCount; i++)
            {
                float x = rail.points[i * 3];
                float y = rail.points[i * 3 + 1];
                float z = rail.points[i * 3 + 2];
                if (!float.IsFinite(x + y + z)) continue;
                var v = new Vec3(x, y + railheadOffsetM, z);
                if (vertices.Count > 0)
                {
                    Vec3 prev = vertices[vertices.Count - 1];
                    float hdx = v.X - prev.X, hdz = v.Z - prev.Z;
                    if (hdx * hdx + hdz * hdz < MinSegmentHorizM * MinSegmentHorizM) continue;
                }
                vertices.Add(v);
            }

            if (vertices.Count < 2) continue;

            bool closeLoop = rail.loop;
            if (closeLoop && vertices.Count >= 2)
            {
                Vec3 first = vertices[0], last = vertices[vertices.Count - 1];
                float hdx = first.X - last.X, hdz = first.Z - last.Z;
                if (hdx * hdx + hdz * hdz < MinSegmentHorizM * MinSegmentHorizM)
                {
                    // Last vertex already duplicates the loop origin; drop it and close cleanly from vertex[n-2] -> vertex[0].
                    vertices.RemoveAt(vertices.Count - 1);
                }
                if (vertices.Count < 2) continue;
            }

            int segCount = closeLoop ? vertices.Count : vertices.Count - 1;
            var segHeadings = new float[segCount];
            var segLengths = new float[segCount];
            var segTangents = new Vec3[segCount];
            var segHorizDx = new float[segCount];
            var segHorizDz = new float[segCount];
            var segInvHorizSq = new float[segCount];

            for (int s = 0; s < segCount; s++)
            {
                Vec3 a = vertices[s];
                Vec3 b = vertices[(s + 1) % vertices.Count];
                Vec3 delta = b - a;
                float len = delta.Length;
                float hdx = delta.X, hdz = delta.Z;
                float hSq = hdx * hdx + hdz * hdz;
                segLengths[s] = len;
                segTangents[s] = len > 1e-6f ? delta / len : Vec3.Forward;
                segHeadings[s] = MathF.Atan2(hdx, hdz);
                segHorizDx[s] = hdx;
                segHorizDz[s] = hdz;
                segInvHorizSq[s] = hSq > 1e-8f ? 1f / hSq : 0f;
                totalMetres += len;
            }

            int vertCount = vertices.Count;
            var vertexCurvature = new float[vertCount];
            if (segCount >= 2)
            {
                for (int v = 0; v < vertCount; v++)
                {
                    if (!closeLoop && (v == 0 || v == vertCount - 1)) continue;
                    int prevSeg = (v - 1 + segCount) % segCount;
                    int nextSeg = v % segCount;
                    float dHeading = WrapRad(segHeadings[nextSeg] - segHeadings[prevSeg]);
                    float span = MathF.Max(0.5f * (segLengths[prevSeg] + segLengths[nextSeg]), 1f);
                    vertexCurvature[v] = Math.Clamp(dHeading / span, -MaxCurvature, MaxCurvature);
                }
                if (!closeLoop)
                {
                    vertexCurvature[0] = vertexCurvature[1];
                    vertexCurvature[vertCount - 1] = vertexCurvature[vertCount - 2];
                }
            }

            for (int s = 0; s < segCount; s++)
            {
                if (segInvHorizSq[s] <= 0f) continue;
                int vA = s;
                int vB = (s + 1) % vertCount;
                Vec3 a = vertices[vA], b = vertices[vB];
                int segId = built.Count;
                built.Add(new RailSegment(
                    a, b, segTangents[s], segLengths[s],
                    segHorizDx[s], segHorizDz[s], segInvHorizSq[s],
                    vertexCurvature[vA], vertexCurvature[vB],
                    lineIndex, rail.elevated, closeLoop));
                cells.Add(
                    segId,
                    MathF.Min(a.X, b.X), MathF.Min(a.Z, b.Z),
                    MathF.Max(a.X, b.X), MathF.Max(a.Z, b.Z));
            }

            validLines++;
        }

        return built.Count == 0
            ? Empty
            : new MapRailNetwork(built.ToArray(), cells, validLines, (float)(totalMetres * 0.001));
    }

    /// <summary>
    /// Finds the best permanent rail segment within <paramref name="maxDistM"/> horizontally (and <see cref="MaxVerticalDistM"/>
    /// vertically), preferring branches aligned with <paramref name="forward"/> at switches and crossings.
    /// </summary>
    public bool TrySample(Vec3 pos, Vec3 forward, float maxDistM, out MapRailSample sample)
    {
        sample = default;
        if (segments.Length == 0 || !(maxDistM >= 0f) || !float.IsFinite(pos.X + pos.Y + pos.Z)) return false;

        Vec3 fwdH = forward.Horizontal;
        float fwdLen = fwdH.Length;
        bool hasForward = fwdLen > 1e-4f && float.IsFinite(fwdLen);
        float fx = hasForward ? fwdH.X / fwdLen : 0f;
        float fz = hasForward ? fwdH.Z / fwdLen : 1f;

        float maxDistSq = maxDistM * maxDistM;
        int x0 = cells.CellOf(pos.X - maxDistM);
        int x1 = cells.CellOf(pos.X + maxDistM);
        int z0 = cells.CellOf(pos.Z - maxDistM);
        int z1 = cells.CellOf(pos.Z + maxDistM);

        bool found = false;
        float bestScore = float.PositiveInfinity;

        for (int cx = x0; cx <= x1; cx++)
        {
            for (int cz = z0; cz <= z1; cz++)
            {
                List<int> bucket = cells.At(cx, cz);
                if (bucket == null) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    ref readonly RailSegment seg = ref segments[bucket[i]];
                    float rx = pos.X - seg.A.X;
                    float rz = pos.Z - seg.A.Z;
                    float t = Math.Clamp((rx * seg.HorizDx + rz * seg.HorizDz) * seg.InvHorizLenSq, 0f, 1f);

                    float px = seg.A.X + seg.HorizDx * t;
                    float py = seg.A.Y + (seg.B.Y - seg.A.Y) * t;
                    float pz = seg.A.Z + seg.HorizDz * t;

                    float dy = MathF.Abs(pos.Y - py);
                    if (dy > MaxVerticalDistM) continue;

                    float ox = pos.X - px;
                    float oz = pos.Z - pz;
                    float distSq = ox * ox + oz * oz;
                    if (distSq > maxDistSq) continue;

                    float dist = MathF.Sqrt(distSq);
                    Vec3 tanH = seg.Tangent.Horizontal;
                    float tanLen = tanH.Length;
                    float tx = tanLen > 1e-6f ? tanH.X / tanLen : 0f;
                    float tz = tanLen > 1e-6f ? tanH.Z / tanLen : 1f;

                    bool reversed = false;
                    float headingPenalty = 0f;
                    if (hasForward)
                    {
                        float dot = fx * tx + fz * tz;
                        reversed = dot < 0f;
                        headingPenalty = (1f - MathF.Abs(dot)) * HeadingWeightM;
                    }

                    float score = dist + headingPenalty + dy * VerticalPenaltyWeight;
                    if (score >= bestScore) continue;

                    bestScore = score;
                    found = true;

                    Vec3 alignedTangent = reversed ? -seg.Tangent : seg.Tangent;
                    float atx = reversed ? -tx : tx;
                    float atz = reversed ? -tz : tz;
                    // Positive lateral offset means pos lies to the right of alignedTangent (Unity left-handed: Right = (tz, 0, -tx)).
                    float lateral = ox * atz - oz * atx;
                    float curvature = seg.CurvatureA + (seg.CurvatureB - seg.CurvatureA) * t;
                    if (reversed) curvature = -curvature;

                    sample = new MapRailSample(
                        new Vec3(px, py, pz),
                        alignedTangent,
                        py,
                        lateral,
                        dist,
                        curvature,
                        seg.LineIndex,
                        seg.Elevated,
                        seg.Loop);
                }
            }
        }

        return found;
    }

    /// <summary>Fast railhead elevation lookup near <paramref name="pos"/> without heading preference.</summary>
    public bool TryHeight(Vec3 pos, float maxDistM, out float railheadY)
    {
        if (TrySample(pos, Vec3.Zero, maxDistM, out MapRailSample sample))
        {
            railheadY = sample.RailheadY;
            return true;
        }
        railheadY = 0f;
        return false;
    }

    private static float WrapRad(float rad)
    {
        while (rad > MathF.PI) rad -= 2f * MathF.PI;
        while (rad < -MathF.PI) rad += 2f * MathF.PI;
        return rad;
    }
}
