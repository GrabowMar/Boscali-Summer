using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplanePrimaryFlightFaces
    {
        private const float GlassOffset = .0012f;

        // The returned mesh belongs to the caller. The child renderer shares the supplied material.
        internal static Renderer Install(Dictionary<string, Transform> nodes, Material material, int layer, out Mesh geometry)
        {
            geometry = null;
            if (GameManager.IsHeadless || material == null || !nodes.TryGetValue("FlightDeck_Displays", out Transform source) ||
                !source.TryGetComponent(out MeshFilter filter) || !source.TryGetComponent(out MeshRenderer original)) return null;
            Mesh baked = filter.sharedMesh;
            if (baked == null || !baked.isReadable) return null;

            Vector3[] sourcePoints = baked.vertices;
            Vector3[] sourceNormals = baked.normals;
            Vector2[] sourceUv = baked.uv;
            if (sourceUv.Length != sourcePoints.Length || sourceNormals.Length != sourcePoints.Length) return null;

            List<int> pilot = new List<int>(6), copilot = new List<int>(6);
            FindFaces(baked, original.sharedMaterials, sourcePoints, sourceUv, pilot, copilot);
            if (pilot.Count != 6 || copilot.Count != 6) return null;

            pilot.AddRange(copilot);
            Vector2 min = sourceUv[pilot[0]], max = min;
            foreach (int i in pilot)
            {
                min = Vector2.Min(min, sourceUv[i]);
                max = Vector2.Max(max, sourceUv[i]);
            }
            Vector2 span = max - min;
            if (span.x < .1f || span.y < .1f) return null;

            var vertices = new Vector3[pilot.Count];
            var normals = new Vector3[pilot.Count];
            var uv = new Vector2[pilot.Count];
            var triangles = new int[pilot.Count];
            for (int i = 0; i < pilot.Count; ++i)
            {
                int sourceIndex = pilot[i];
                Vector2 corner = sourceUv[sourceIndex] - min;
                normals[i] = sourceNormals[sourceIndex];
                vertices[i] = sourcePoints[sourceIndex] + normals[i] * GlassOffset;
                uv[i] = new Vector2(corner.x / span.x, corner.y / span.y);
                triangles[i] = i;
            }

            geometry = new Mesh { name = "GrozaPrimaryFlightDisplay", vertices = vertices, normals = normals, uv = uv, triangles = triangles };
            geometry.RecalculateBounds();
            var glass = new GameObject("GrozaPrimaryFlightDisplay", typeof(MeshFilter), typeof(MeshRenderer)) { layer = layer };
            glass.transform.SetParent(source, false);
            glass.GetComponent<MeshFilter>().sharedMesh = geometry;
            MeshRenderer renderer = glass.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            return renderer;
        }

        private static void FindFaces(Mesh baked, Material[] materials, Vector3[] points, Vector2[] uv,
            List<int> pilot, List<int> copilot)
        {
            for (int slot = 0; slot < baked.subMeshCount && slot < materials.Length; ++slot)
            {
                Material original = materials[slot];
                if (original == null || !original.name.EndsWith("Display_Emit", StringComparison.Ordinal)) continue;
                int[] triangles = baked.GetTriangles(slot);
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    if (!IsPrimaryCell(uv[a]) || !IsPrimaryCell(uv[b]) || !IsPrimaryCell(uv[c])) continue;
                    List<int> face = points[a].x + points[b].x + points[c].x < 0f ? pilot : copilot;
                    face.Add(a);
                    face.Add(b);
                    face.Add(c);
                }
            }
        }

        // Both baked PFDs use the lower-left display atlas cell.
        private static bool IsPrimaryCell(Vector2 uv) => uv.x >= 0f && uv.x < .25f && uv.y >= 0f && uv.y < .5f;
    }
}
