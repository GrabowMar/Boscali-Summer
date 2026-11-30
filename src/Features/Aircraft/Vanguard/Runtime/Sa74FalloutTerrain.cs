using System.Collections.Generic;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class Sa74FalloutTerrain
    {
        private sealed class Patch
        {
            internal TerrainData Data;
            internal int X, Z;
            internal float[,] Before, Written;
        }
        private readonly List<Patch> patches = new List<Patch>();
        private readonly List<GameObject> scars = new List<GameObject>();
        private sealed class MeshPatch
        {
            internal MeshFilter Filter;
            internal MeshCollider Collider;
            internal Mesh Before, Written;
        }
        private readonly List<MeshPatch> meshPatches = new List<MeshPatch>();
        private int strikes;

        internal static bool TryGroundBurst(Vector3 center, out Vector3 ground)
        {
            ground = center;
            if (center.y <= Datum.LocalSeaY + 1f) return false;
            TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
            RaycastHit[] hits = Physics.RaycastAll(center + Vector3.up * 150f, Vector3.down, 1000f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            foreach (RaycastHit hit in hits)
            {
                if (hit.point.y <= Datum.LocalSeaY + .2f || Mathf.Abs(center.y - hit.point.y) > 120f) continue;
                if (!IsGround(hit.collider, heightMap) || hit.distance >= nearest) continue;
                nearest = hit.distance; ground = hit.point;
            }
            return nearest != float.MaxValue;
        }

        internal static float GroundClearance(Vector3 center)
        {
            float surface = Datum.LocalSeaY;
            TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
            foreach (RaycastHit hit in Physics.RaycastAll(center + Vector3.up * 2f, Vector3.down, 20000f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                if (hit.point.y <= center.y + 1f && hit.point.y > surface && IsGround(hit.collider, heightMap)) surface = hit.point.y;
            return Mathf.Max(0f, center.y - surface);
        }

        private static bool IsGround(Collider collider, TerrainHeightMap heightMap)
        {
            if (collider is TerrainCollider || (GameAssets.i != null && GameAssets.i.terrainMaterial != null &&
                collider.sharedMaterial == GameAssets.i.terrainMaterial)) return true;
            if (heightMap != null && heightMap.terrainPhysicMaterials != null)
                foreach (PhysicMaterial material in heightMap.terrainPhysicMaterials)
                    if (material != null && material == collider.sharedMaterial) return true;
            return false;
        }

        internal void Scar(Vector3 center, float radius)
        {
            if (strikes >= Sa74Fallout.MaxSites) return;
            if (!TryGroundBurst(center, out Vector3 ground))
            {
                return;
            }
            strikes++;
            center = ground;

            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                TerrainData data = terrain.terrainData;
                if (data == null || data.heightmapResolution < 3 || data.size.y <= 0f) continue;
                Vector3 local = center - terrain.transform.position;
                if (local.x + radius < 0f || local.z + radius < 0f || local.x - radius > data.size.x || local.z - radius > data.size.z) continue;

                if (Mathf.Abs(terrain.SampleHeight(center) + terrain.transform.position.y - center.y) > 500f) continue;
                int resolution = data.heightmapResolution;
                int x = Mathf.Clamp(Mathf.FloorToInt((local.x - radius) / data.size.x * (resolution - 1)), 0, resolution - 1);
                int z = Mathf.Clamp(Mathf.FloorToInt((local.z - radius) / data.size.z * (resolution - 1)), 0, resolution - 1);
                int maxX = Mathf.Clamp(Mathf.CeilToInt((local.x + radius) / data.size.x * (resolution - 1)), 0, resolution - 1);
                int maxZ = Mathf.Clamp(Mathf.CeilToInt((local.z + radius) / data.size.z * (resolution - 1)), 0, resolution - 1);
                int width = maxX - x + 1, height = maxZ - z + 1;
                if (width <= 1 || height <= 1) continue;

                // 2049 samples a side is ~32 MB of before/after per strike; a higher-res tile stays untouched, loudly.
                if (width > 2049 || height > 2049)
                {
                    Plugin.Logger?.LogWarning("[Vanguard] SA-74N crater skipped on terrain " + terrain.name + ": " + width + "x" + height + " samples");
                    continue;
                }
                float[,] before = data.GetHeights(x, z, width, height);
                var after = (float[,])before.Clone();
                for (int row = 0; row < height; row++)
                    for (int col = 0; col < width; col++)
                    {
                        float dx = (x + col) * data.size.x / (resolution - 1) - local.x;
                        float dz = (z + row) * data.size.z / (resolution - 1) - local.z;
                        float distance = Mathf.Sqrt(dx * dx + dz * dz) / radius;
                        if (distance >= 1f) continue;
                        float original = terrain.transform.position.y + before[row, col] * data.size.y;
                        after[row, col] = Mathf.Clamp01((CraterSurface(original, center.y, distance) - terrain.transform.position.y) / data.size.y);
                    }
                patches.Add(new Patch { Data = data, X = x, Z = z, Before = before, Written = after });
                data.SetHeightsDelayLOD(x, z, after);
                data.SyncHeightmap();
            }
            ExcavateMeshes(center, radius);
            Physics.SyncTransforms();
            MakeScorch(center, radius * 2.2f, radius * 1.15f);
        }

        // Broad flat-floored basin: 80 m floor out to .45R, smoothstep walls to .82R, 20 m rim at .84R, ejecta skirt to R.
        private static float CraterSurface(float original, float ground, float distance)
        {
            float sea = Datum.LocalSeaY;
            if (original <= sea) return original; // never raise seabed or lake beds into land
            float wall = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, .82f, distance));
            float bowl = -80f * (1f - wall);
            float rim = 20f * Mathf.Exp(-Mathf.Pow((distance - .84f) / .08f, 2f));
            float blend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.84f, 1f, distance));
            // Floor stays above the sea plane, or the ocean surface shows through and the basin reads as flooded.
            // Min(original, ...): shoreline already below sea+6 is left alone instead of being raised into a step.
            float target = Mathf.Max(ground + bowl + rim, Mathf.Min(original, sea + 6f));
            return Mathf.Lerp(original, target, blend);
        }

        private void ExcavateMeshes(Vector3 center, float radius)
        {
            TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
            var physicMaterials = new HashSet<PhysicMaterial>();
            if (GameAssets.i != null && GameAssets.i.terrainMaterial != null) physicMaterials.Add(GameAssets.i.terrainMaterial);
            if (heightMap != null && heightMap.terrainPhysicMaterials != null)
                foreach (PhysicMaterial material in heightMap.terrainPhysicMaterials) if (material != null) physicMaterials.Add(material);
            var originals = new Dictionary<(Mesh, Matrix4x4), Mesh>();
            var terrainObjects = new HashSet<GameObject>();
            int vertexBudget = 1000000;
            // Spatial query instead of scanning every renderer/collider in the scene; tall box so hillsides are caught.
            Collider[] nearby = Physics.OverlapBox(center, new Vector3(radius, 20000f, radius), Quaternion.identity,
                Physics.AllLayers, QueryTriggerInteraction.Ignore);
            var renderers = new HashSet<MeshRenderer>();
            foreach (Collider found in nearby)
                if (found is MeshCollider && found.TryGetComponent(out MeshRenderer attached)) renderers.Add(attached);
            // shortcut: collider-less visual terrain is found through the height-map registry only; an unregistered one is missed.
            if (heightMap != null)
                foreach (TerrainHeightMap.Entry entry in heightMap.allEntries)
                    if (entry.type == TerrainHeightMap.EntryType.HeightProvider && entry.renderer is MeshRenderer registered && registered != null)
                        renderers.Add(registered);
            foreach (MeshRenderer renderer in renderers)
            {
                if (renderer == null || renderer.bounds.SqrDistance(center) > radius * radius) continue;
                MeshCollider collider = renderer.GetComponent<MeshCollider>();
                bool ground = collider != null && physicMaterials.Contains(collider.sharedMaterial);
                if (!ground && heightMap != null) ground = heightMap.IsTerrain(renderer);
                if (!ground) continue;
                terrainObjects.Add(renderer.gameObject);
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                Mesh before = filter.sharedMesh;
                Mesh written = Deform(before, renderer.transform);
                if (written == null) continue;
                filter.sharedMesh = written;
                RefreshHeightMap(renderer);
                meshPatches.Add(new MeshPatch { Filter = filter, Before = before, Written = written });
            }
            foreach (Collider found in nearby)
            {
                if (!(found is MeshCollider collider) || collider == null || collider.sharedMesh == null || collider.bounds.SqrDistance(center) > radius * radius ||
                    (!physicMaterials.Contains(collider.sharedMaterial) && !terrainObjects.Contains(collider.gameObject))) continue;
                Mesh before = collider.sharedMesh;
                Mesh written = Deform(before, collider.transform);
                if (written == null) continue;
                collider.sharedMesh = written;
                meshPatches.Add(new MeshPatch { Collider = collider, Before = before, Written = written });
            }
            if (heightMap != null && originals.Count != 0) heightMap.SetDirty();

            Mesh Deform(Mesh source, Transform transform)
            {
                var identity = (source, transform.localToWorldMatrix);
                if (originals.TryGetValue(identity, out Mesh existing)) return existing;
                if (source.vertexCount > vertexBudget || source.vertexCount > 500000) return null;
                Mesh copy = ReadableCopy(source);
                if (copy == null) return null;
                Vector3[] points = copy.vertices;
                Vector3[] normals = copy.normals;
                var untouched = new bool[points.Length];
                int changed = 0;
                // No height cut: CraterSurface is continuous in x/z, so the old |dy| > 600 cut only tore seams on hillsides.
                for (int i = 0; i < points.Length; i++)
                {
                    Vector3 world = transform.TransformPoint(points[i]);
                    float dx = world.x - center.x, dz = world.z - center.z;
                    float distance = Mathf.Sqrt(dx * dx + dz * dz) / radius;
                    if (distance >= 1f) { untouched[i] = true; continue; }
                    world.y = CraterSurface(world.y, center.y, distance);
                    points[i] = transform.InverseTransformPoint(world);
                    changed++;
                }
                if (changed == 0) { Object.Destroy(copy); return null; }
                copy.vertices = points;
                copy.RecalculateNormals(); copy.RecalculateBounds();
                // Whole-tile RecalculateNormals re-lit every untouched vertex too, showing tile seams far outside the crater.
                if (normals.Length == points.Length)
                {
                    Vector3[] written = copy.normals;
                    for (int i = 0; i < written.Length; i++) if (untouched[i]) written[i] = normals[i];
                    copy.normals = written;
                }
                originals.Add(identity, copy);
                vertexBudget -= source.vertexCount;
                return copy;
            }
        }

        private static void RefreshHeightMap(MeshRenderer renderer)
        {
            TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
            if (heightMap == null || renderer == null) return;
            TerrainHeightMap.Entry found = null;
            foreach (TerrainHeightMap.Entry entry in heightMap.allEntries)
                if (entry.renderer == renderer) { found = entry; break; }
            if (found == null) return;

            heightMap.UnregisterInternal(renderer);
            heightMap.RegisterInternal(new TerrainHeightMap.RenderFilter(renderer, found.submeshFilter, found.type));
            heightMap.SetDirty();
        }

        private static Mesh ReadableCopy(Mesh source)
        {
            if (source.isReadable) return Object.Instantiate(source);
            if (!SystemInfo.supportsAsyncGPUReadback || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
            Mesh copy = null;
            try
            {
                copy = new Mesh { name = source.name + " / SA-74N crater" };
                copy.SetVertexBufferParams(source.vertexCount, source.GetVertexAttributes());
                for (int stream = 0; stream < source.vertexBufferCount; stream++)
                {
                    using (GraphicsBuffer buffer = source.GetVertexBuffer(stream))
                    {
                        if ((long)buffer.count * buffer.stride > 64000000) { Object.Destroy(copy); return null; }
                        var request = AsyncGPUReadback.Request(buffer);
                        request.WaitForCompletion();
                        if (request.hasError) { Object.Destroy(copy); return null; }
                        byte[] bytes = request.GetData<byte>().ToArray();
                        copy.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                    }
                }
                using (GraphicsBuffer buffer = source.GetIndexBuffer())
                {
                    if ((long)buffer.count * buffer.stride > 24000000) { Object.Destroy(copy); return null; }
                    var request = AsyncGPUReadback.Request(buffer);
                    request.WaitForCompletion();
                    if (request.hasError) { Object.Destroy(copy); return null; }
                    byte[] bytes = request.GetData<byte>().ToArray();
                    copy.SetIndexBufferParams(buffer.count, source.indexFormat);
                    copy.SetIndexBufferData(bytes, 0, 0, bytes.Length, MeshUpdateFlags.DontRecalculateBounds);
                }
                copy.subMeshCount = source.subMeshCount;
                for (int i = 0; i < source.subMeshCount; i++) copy.SetSubMesh(i, source.GetSubMesh(i), MeshUpdateFlags.DontRecalculateBounds);
                copy.bounds = source.bounds;
                return copy;
            }
            catch (System.Exception e)
            {
                if (copy != null) Object.Destroy(copy);
                Plugin.Logger?.LogWarning("[Vanguard] SA-74N terrain tile readback: " + e.Message);
                return null;
            }
        }

        private void MakeScorch(Vector3 center, float radius, float coreRadius)
        {
            GameObject prefab = GameAssets.i != null ? GameAssets.i.scorchMarkDecal : null;
            if (prefab == null || Sa74NativeGround.SootMaterial == null) return;
            GameObject root = Object.Instantiate(prefab, Datum.origin, false);
            root.name = "SA-74N persistent native soot";
            root.transform.SetPositionAndRotation(center, Quaternion.LookRotation(Vector3.up));
            if (!root.TryGetComponent<DecalProjector>(out var projector)) { Object.Destroy(root); return; }
            Soot(projector, radius);
            // Second projector stacked over the basin (child, so it is destroyed with the root): reads near-black from altitude.
            GameObject core = Object.Instantiate(prefab, root.transform, false);
            core.name = "SA-74N soot core";
            core.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            if (core.TryGetComponent<DecalProjector>(out var coreProjector)) Soot(coreProjector, coreRadius);
            scars.Add(root);

            static void Soot(DecalProjector decal, float size)
            {
                decal.material = Sa74NativeGround.SootMaterial;
                decal.size = new Vector3(size * 2f, size * 2f, 3000f);
                decal.drawDistance = 90000f;
                decal.fadeScale = .1f;
                decal.fadeFactor = 1f;
            }
        }

        internal void Clear()
        {
            for (int i = meshPatches.Count - 1; i >= 0; i--)
            {
                MeshPatch patch = meshPatches[i];
                if (patch.Filter != null && patch.Filter.sharedMesh == patch.Written)
                {
                    patch.Filter.sharedMesh = patch.Before;
                    RefreshHeightMap(patch.Filter.GetComponent<MeshRenderer>());
                }
                if (patch.Collider != null && patch.Collider.sharedMesh == patch.Written) patch.Collider.sharedMesh = patch.Before;
            }
            var destroyed = new HashSet<Mesh>();
            foreach (MeshPatch patch in meshPatches)
                if (patch.Written != null && destroyed.Add(patch.Written)) Object.Destroy(patch.Written);
            meshPatches.Clear();
            for (int i = patches.Count - 1; i >= 0; i--)
            {
                Patch patch = patches[i];
                if (patch.Data == null) continue;
                try
                {
                    int height = patch.Before.GetLength(0), width = patch.Before.GetLength(1);
                    float[,] current = patch.Data.GetHeights(patch.X, patch.Z, width, height);
                    for (int row = 0; row < height; row++)
                        for (int col = 0; col < width; col++)
                        {
                            float external = current[row, col] - patch.Written[row, col];
                            current[row, col] = Mathf.Clamp01(patch.Before[row, col] + (Mathf.Abs(external) > .0001f ? external : 0f));
                        }
                    patch.Data.SetHeightsDelayLOD(patch.X, patch.Z, current);
                    patch.Data.SyncHeightmap();
                }
                catch (System.Exception e) { Plugin.Logger?.LogWarning("[Vanguard] SA-74N terrain restore: " + e.Message); }
            }
            patches.Clear();
            foreach (GameObject scar in scars) if (scar != null) Object.Destroy(scar);
            scars.Clear();
            strikes = 0;
        }
    }
}
