using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Game
{
    /// <summary>
    /// Remembers ground height and slope per 24 metre square, so fires and burn scars do not cast a ray to the terrain every
    /// time they need the surface.
    /// </summary>
    internal static class TerrainProbeCache
    {
        private const float CellSize = 24f;
        private const int MaximumEntries = 4096;
        private const float ProbeHeight = 120f;
        private const float ProbeRange = 400f;

        private struct Probe
        {
            public bool Ok;
            public GlobalPosition Point;
            public Vector3 Normal;
        }

        private static readonly Dictionary<long, Probe> probes = new Dictionary<long, Probe>(256);

        public static void Clear() => probes.Clear();

        public static bool TryProbe(GlobalPosition position, out GlobalPosition point, out Vector3 normal)
        {
            long key = Deterministic.CellKey(position.x, position.z, CellSize);
            if (probes.TryGetValue(key, out Probe cached))
            {
                float y = cached.Point.y;
                if (cached.Ok && cached.Normal.y > 0.25f)
                    y -= ((position.x - cached.Point.x) * cached.Normal.x +
                          (position.z - cached.Point.z) * cached.Normal.z) / cached.Normal.y;
                point = new GlobalPosition(position.x, y, position.z);
                normal = cached.Normal;
                return cached.Ok;
            }

            Vector3 local = position.ToLocalPosition();
            Probe probe = default;
            if (Physics.Raycast(local + Vector3.up * ProbeHeight, Vector3.down, out RaycastHit hit,
                    ProbeRange, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            {
                probe.Ok = true;
                probe.Point = hit.point.ToGlobalPosition();
                probe.Normal = hit.normal;
            }

            if (probes.Count >= MaximumEntries) probes.Clear();
            probes[key] = probe;
            point = probe.Point;
            normal = probe.Normal;
            return probe.Ok;
        }
    }
}
