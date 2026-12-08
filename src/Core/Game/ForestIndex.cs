using System;
using System.Collections;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
#if !NET8_0_OR_GREATER
using NuclearOption.Effects;
using UnityEngine;
#endif

namespace BoscaliSummer.Core.Game
{
#if NET8_0_OR_GREATER
    internal struct Vector2
    {
        public float x;
        public float y;
        public Vector2(float x, float y)
        {
            this.x = x;
            this.y = y;
        }
    }
#endif

    internal sealed class ForestIndex
    {
        internal struct CellSpan
        {
            public int Offset;
            public int Count;
        }

        private readonly Dictionary<long, CellSpan> occupied = new Dictionary<long, CellSpan>();
        private Vector2[] points = Array.Empty<Vector2>();

        private float[] heights = Array.Empty<float>();
        private float cellSize;

        public bool Ready { get; private set; }
        public int PositionCount { get; private set; }

#if !NET8_0_OR_GREATER
        private static ForestIndex shared;
        private static bool sharedBuilding;
        private static int sharedScene = -1;

        internal static ForestIndex Shared => shared ?? (shared = new ForestIndex());

        /// <summary>The shared index holds the loaded scene's trees; Ready alone still describes the previous
        /// scene for the frames before this scene's rebuild starts.</summary>
        internal static bool SharedCurrent => shared != null && shared.Ready && !sharedBuilding && sharedScene == SceneKey();

        private static int SceneKey() => Datum.origin != null ? Datum.origin.GetInstanceID()
            : UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;

        internal static void ResetShared()
        {
            sharedBuilding = false;
            sharedScene = -1;
            if (shared != null)
            {
                shared.Ready = false;
                shared.PositionCount = 0;
                shared.occupied.Clear();
                shared.points = Array.Empty<Vector2>();
                shared.heights = Array.Empty<float>();
            }
        }

        internal static IEnumerator EnsureShared(float requestedCellSize)
        {
            ForestIndex idx = Shared;
            int sceneKey = SceneKey();
            if (sharedScene == sceneKey && (idx.Ready || sharedBuilding))
            {
                while (sharedBuilding && sharedScene == sceneKey) yield return null;
                yield break;
            }
            sharedScene = sceneKey;
            sharedBuilding = true;
            try
            {
                yield return idx.Rebuild(requestedCellSize);
            }
            finally
            {
                sharedBuilding = false;
            }
        }

        public IEnumerator Rebuild(float requestedCellSize)
        {
            Ready = false;
            PositionCount = 0;
            occupied.Clear();
            points = Array.Empty<Vector2>();
            cellSize = System.Math.Max(8f, requestedCellSize);

            var seen = new HashSet<TreeRenderer>();
            var renderers = new List<TreeRenderer>(4);
            DetailRenderer detail = SceneSingleton<DetailRenderer>.i;
            if (detail != null && detail.treeRenderers != null)
            {
                for (int r = 0; r < detail.treeRenderers.Length; r++)
                {
                    TreeRenderer tr = detail.treeRenderers[r];
                    if (tr != null && seen.Add(tr)) renderers.Add(tr);
                }
            }
            MapSettings loaded = LevelInfo.i != null ? LevelInfo.i.LoadedMapSettings : null;
            if (loaded != null)
            {
                var mapTrees = new List<TreeRenderer>(4);
                loaded.GetComponentsInChildren(true, mapTrees);
                for (int r = 0; r < mapTrees.Count; r++)
                {
                    TreeRenderer tr = mapTrees[r];
                    if (tr != null && seen.Add(tr)) renderers.Add(tr);
                }
            }

            var validData = new List<byte[]>();
            int totalCount = 0;
            for (int r = 0; r < renderers.Count; r++)
            {
                TreeRenderer renderer = renderers[r];
                if (renderer == null || renderer.PositionData == null || !renderer.gameObject.scene.IsValid()) continue;
                byte[] data = renderer.PositionData.bytes;
                if (data == null || data.Length < 12) continue;
                validData.Add(data);
                totalCount += data.Length / 12;
            }

            if (totalCount == 0)
            {
                Ready = true;
                yield break;
            }

            points = new Vector2[totalCount];
            heights = new float[totalCount];
            long[] keys = new long[totalCount];
            int writeIdx = 0;
            int sinceYield = 0;

            for (int d = 0; d < validData.Count; d++)
            {
                byte[] data = validData[d];
                for (int offset = 0; offset + 11 < data.Length; offset += 12)
                {
                    float x = BitConverter.ToSingle(data, offset);
                    float z = BitConverter.ToSingle(data, offset + 8);
                    long key = Deterministic.CellKey(x, z, cellSize);
                    keys[writeIdx] = key;
                    points[writeIdx] = new Vector2(x, z);
                    heights[writeIdx] = BitConverter.ToSingle(data, offset + 4);
                    writeIdx++;

                    if (++sinceYield >= 200000)
                    {
                        sinceYield = 0;
                        yield return null;
                    }
                }
            }

            validData = null;
            yield return null;

            IndexSortedKeys(keys, writeIdx);
            keys = null;
            Plugin.Logger.LogInfo($"Forest index ready: {PositionCount} procedural tree positions in {occupied.Count} cells.");
        }
#endif

#if NET8_0_OR_GREATER
        internal void BuildFromPoints(IReadOnlyList<Vector2> pointList, float requestedCellSize)
        {
            Ready = false;
            PositionCount = 0;
            occupied.Clear();
            points = Array.Empty<Vector2>();
            cellSize = System.Math.Max(8f, requestedCellSize);

            if (pointList == null || pointList.Count == 0)
            {
                Ready = true;
                return;
            }

            int totalCount = pointList.Count;
            points = new Vector2[totalCount];
            heights = new float[totalCount];
            long[] keys = new long[totalCount];

            for (int i = 0; i < totalCount; i++)
            {
                Vector2 pt = pointList[i];
                keys[i] = Deterministic.CellKey(pt.x, pt.y, cellSize);
                points[i] = pt;
            }

            IndexSortedKeys(keys, totalCount);
        }
#endif

        private void IndexSortedKeys(long[] keys, int count)
        {
            occupied.Clear();
            if (count == 0)
            {
                PositionCount = 0;
                Ready = true;
                return;
            }

            long[] heightKeys = (long[])keys.Clone();
            Array.Sort(keys, points, 0, count);
            Array.Sort(heightKeys, heights, 0, count);

            int spanStart = 0;
            while (spanStart < count)
            {
                long currentKey = keys[spanStart];
                int spanEnd = spanStart + 1;
                while (spanEnd < count && keys[spanEnd] == currentKey)
                {
                    spanEnd++;
                }
                occupied[currentKey] = new CellSpan { Offset = spanStart, Count = spanEnd - spanStart };
                spanStart = spanEnd;
            }

            PositionCount = count;
            Ready = true;
        }

        public bool Contains(float px, float pz)
            => ContainsWithin(px, pz, 18f);

        public bool ContainsWithin(float px, float pz, float hitRadius)
        {
            if (!Ready) return false;
            float hitRadiusSq = hitRadius * hitRadius;
            int cx = (int)System.Math.Floor(px / cellSize);
            int cz = (int)System.Math.Floor(pz / cellSize);
            int reach = (int)System.Math.Ceiling(hitRadius / cellSize);
            for (int x = cx - reach; x <= cx + reach; x++)
            for (int z = cz - reach; z <= cz + reach; z++)
            {
                long key = ((long)x << 32) ^ (uint)z;
                if (!occupied.TryGetValue(key, out CellSpan span)) continue;
                int end = span.Offset + span.Count;
                for (int i = span.Offset; i < end; i++)
                {
                    float dx = points[i].x - px;
                    float dz = points[i].y - pz;
                    if (dx * dx + dz * dz <= hitRadiusSq) return true;
                }
            }
            return false;
        }

        public int CopyNear(float px, float pz, float radius, float[] xyz)
        {
            if (!Ready || xyz == null) return 0;
            float radiusSq = radius * radius;
            int cx = (int)System.Math.Floor(px / cellSize), cz = (int)System.Math.Floor(pz / cellSize);
            int reach = (int)System.Math.Ceiling(radius / cellSize), written = 0, max = xyz.Length / 3;
            for (int x = cx - reach; x <= cx + reach; x++)
            for (int z = cz - reach; z <= cz + reach; z++)
            {
                if (!occupied.TryGetValue(((long)x << 32) ^ (uint)z, out CellSpan span)) continue;
                for (int i = span.Offset, end = span.Offset + span.Count; i < end; i++)
                {
                    float dx = points[i].x - px, dz = points[i].y - pz;
                    if (dx * dx + dz * dz > radiusSq) continue;
                    if (written >= max) return written;
                    xyz[written * 3] = points[i].x; xyz[written * 3 + 1] = heights[i]; xyz[written * 3 + 2] = points[i].y;
                    written++;
                }
            }
            return written;
        }

#if !NET8_0_OR_GREATER
        public bool Contains(GlobalPosition position) => Contains(position.x, position.z);
#endif
    }
}
