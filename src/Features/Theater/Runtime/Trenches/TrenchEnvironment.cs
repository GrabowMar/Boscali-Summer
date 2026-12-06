using UnityEngine;
using BoscaliSummer.Features.Theater.Domain.Trenches;
using System;
using System.Collections.Generic;
using RoadPathfinding;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Theater.Runtime.Trenches;

internal static class TrenchWorks
{
    internal const string Prefix = "BoscaliSummer:TrenchWork:";
}

internal static class TrenchTerrain
{
    public static bool TryGround(Vector3 global, out Vector3 ground)
        => TryTerrain(global, out ground, out float normalY) && TrenchTraceMath.IsBuildableGround(ground.y, normalY);

    public static bool TryGround(float x, float z, out Vector3 ground)
        => TryGround(new Vector3(x, 0f, z), out ground);

    public static bool TryTerrain(Vector3 global, out Vector3 ground, out float normalY)
    {
        bool hit = TryTerrainWithNormal(global.x, global.z, out ground, out Vector3 normal);
        normalY = hit ? normal.y : 0f;
        return hit;
    }

    public static bool TryTerrainWithNormal(float x, float z, out Vector3 ground, out Vector3 normal)
    {
        ground = default;
        normal = Vector3.up;
        Vector3 local = new GlobalPosition(x, 5000f, z).ToLocalPosition();
        if (GameAssets.i == null || GameAssets.i.terrainMaterial == null ||
            !Physics.Raycast(local, Vector3.down, out RaycastHit hit, 6000f,
                (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
            hit.collider == null || hit.collider.sharedMaterial != GameAssets.i.terrainMaterial)
            return false;
        ground = hit.point.ToGlobalPosition().AsVector3();
        normal = hit.normal;
        return true;
    }

    public static bool TryTerrain(float x, float z, out Vector3 ground)
        => TryTerrain(new Vector3(x, 0f, z), out ground, out _);

    public static Vector3 SnapToGround(Vector3 position)
        => TryTerrain(position, out Vector3 ground, out _) ? ground : position;
}

internal static class TrenchRoadIndex
{
    private const float CellSize = 32f;
    private const float SampleStep = 16f;
    private const int MaximumRoads = 2048;
    private const int MaximumSamples = 8192;
    private const int MaximumRings = 10;

    private struct CellSpan
    {
        public int Offset;
        public int Count;
    }

    private static readonly Dictionary<long, CellSpan> occupied = new Dictionary<long, CellSpan>();
    private static readonly List<Vector2> roadPointScratch = new List<Vector2>(1024);
    private static Vector2[] samples = Array.Empty<Vector2>();
    private static RoadNetwork source;
    private static int sourceRoads;
    private static int sourcePoints;

    public static bool Ready { get; private set; }

    public static void ResetForScene()
    {
        occupied.Clear();
        roadPointScratch.Clear();
        samples = Array.Empty<Vector2>();
        source = null;
        sourceRoads = sourcePoints = 0;
        Ready = false;
    }

    public static bool EnsureBuilt()
    {
        RoadNetwork network = NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.roadNetwork : null;
        if (network?.roads == null || network.roads.Count == 0 ||
            network.roads.Count > MaximumRoads) return false;
        int points = 0;
        for (int r = 0; r < network.roads.Count && points <= MaximumSamples; r++)
            points += network.roads[r]?.points?.Count ?? 0;
        if (Ready && ReferenceEquals(source, network) && sourceRoads == network.roads.Count &&
            sourcePoints == points) return true;
        Rebuild(network);
        return Ready;
    }

    public static bool TryDistance(float x, float z, float maxDistance, out float distance)
    {
        distance = float.NaN;
        if (!Ready || !(maxDistance > 0f)) return false;
        int rings = Math.Min(MaximumRings, (int)Math.Ceiling(maxDistance / CellSize));
        int cx = (int)Math.Floor(x / CellSize), cz = (int)Math.Floor(z / CellSize);
        float bestSq = maxDistance * maxDistance;
        bool found = false;
        for (int gx = cx - rings; gx <= cx + rings; gx++)
        for (int gz = cz - rings; gz <= cz + rings; gz++)
        {
            long key = ((long)gx << 32) ^ (uint)gz;
            if (!occupied.TryGetValue(key, out CellSpan span)) continue;
            int end = span.Offset + span.Count;
            for (int i = span.Offset; i < end; i++)
            {
                float dx = samples[i].x - x, dz = samples[i].y - z;
                float sq = dx * dx + dz * dz;
                if (sq >= bestSq) continue;
                bestSq = sq;
                found = true;
            }
        }
        if (!found) return false;
        distance = (float)Math.Sqrt(bestSq);
        return true;
    }

    private static void Rebuild(RoadNetwork network)
    {
        occupied.Clear();
        roadPointScratch.Clear();
        int roads = Math.Min(network.roads.Count, MaximumRoads);
        for (int r = 0; r < roads && roadPointScratch.Count < MaximumSamples; r++)
        {
            Road road = network.roads[r];
            if (road?.points == null || road.points.Count < 2) continue;
            for (int i = 1; i < road.points.Count && roadPointScratch.Count < MaximumSamples; i++)
            {
                GlobalPosition a = road.points[i - 1], b = road.points[i];
                float dx = b.x - a.x, dz = b.z - a.z;
                float length = (float)Math.Sqrt(dx * dx + dz * dz);
                if (!(length > 0.01f)) continue;
                int steps = Math.Min((int)Math.Ceiling(length / SampleStep),
                    MaximumSamples - roadPointScratch.Count);
                for (int s = 0; s < steps && roadPointScratch.Count < MaximumSamples; s++)
                {
                    float k = (float)s / steps;
                    roadPointScratch.Add(new Vector2(a.x + dx * k, a.z + dz * k));
                }
            }
        }
        samples = roadPointScratch.ToArray();
        roadPointScratch.Clear();
        long[] keys = new long[samples.Length];
        for (int i = 0; i < samples.Length; i++)
            keys[i] = Deterministic.CellKey(samples[i].x, samples[i].y, CellSize);
        Array.Sort(keys, samples, 0, samples.Length);
        int spanStart = 0;
        while (spanStart < samples.Length)
        {
            long current = keys[spanStart];
            int spanEnd = spanStart + 1;
            while (spanEnd < samples.Length && keys[spanEnd] == current) spanEnd++;
            occupied[current] = new CellSpan { Offset = spanStart, Count = spanEnd - spanStart };
            spanStart = spanEnd;
        }
        source = network;
        sourceRoads = network.roads.Count;
        sourcePoints = 0;
        for (int r = 0; r < network.roads.Count && sourcePoints <= MaximumSamples; r++)
            sourcePoints += network.roads[r]?.points?.Count ?? 0;
        Ready = samples.Length > 0;
    }
}
