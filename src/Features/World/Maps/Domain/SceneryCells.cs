using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Maps.Domain
{
    /// <summary>The far LOD band of instanced scenery: a big shape is split into coarse cells, and each cell draws its
    /// lod1 mesh when the camera is near the cell box and its lod2 mesh beyond, never both.</summary>
    internal static class SceneryCells
    {
        public const float Size = 5120f, NearBand = 1500f;
        public const int MinInstances = 256;

        /// <summary>Instance indices grouped by cell, in first-seen order; every index lands in exactly one group.</summary>
        public static List<List<int>> Split(int count, Func<int, float> x, Func<int, float> z)
        {
            var groups = new List<List<int>>();
            var index = new Dictionary<(int, int), int>();
            for (int i = 0; i < count; i++)
            {
                var key = ((int)Math.Floor(x(i) / Size), (int)Math.Floor(z(i) / Size));
                if (!index.TryGetValue(key, out int g))
                {
                    index.Add(key, g = groups.Count);
                    groups.Add(new List<int>());
                }
                groups[g].Add(i);
            }
            return groups;
        }

        /// <summary>Whether a batch drawn in (min, max] of camera distance to its box is in its band; min 0 includes 0.</summary>
        public static bool InBand(float sqrDistance, float min, float max) =>
            (min <= 0f || sqrDistance > min * min) && sqrDistance <= max * max;
    }
}
