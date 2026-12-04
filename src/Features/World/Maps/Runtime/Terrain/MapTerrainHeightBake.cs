using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Maps.Domain;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Maps.Runtime.Terrain
{
    /// <summary>
    /// Grass and trees stand on the game's TerrainHeightMap: a 1 px/m window around the camera that it bakes by drawing every
    /// registered height provider with its own bake material. A GPU-terrain map has no ground meshes to register (the fallback
    /// chunks carry no terrain material), so one invisible provider is registered instead: a grid mesh of B at 5 m, rebuilt
    /// for each window just before the game bakes it (R8.1.7). The game's material draws it, so the window's height and
    /// normal encoding stays the game's own, and the blockers drawn after it still see the heights.
    /// </summary>
    internal static class MapTerrainHeightBake
    {
        private static readonly Dictionary<TerrainHeightMap, Proxy> proxies = new Dictionary<TerrainHeightMap, Proxy>();

        private sealed class Proxy
        {
            public TerrainField Field;
            public Mesh Mesh;
            public int Side;
            public float Step;
            public Vector3[] Vertices, Normals;
            public Vector2Int Window = new Vector2Int(int.MinValue, int.MinValue);
        }

        /// <summary>The window centre (map metres) of the last bake, for the grass gate.</summary>
        internal static Vector2 LastCentre;

        internal static int Bakes;
        internal static double BakeMs;

        /// <summary>Registers the field's provider with <paramref name="heights"/> (before it starts) under the live map.</summary>
        public static void Attach(TerrainHeightMap heights, Transform map, TerrainField field, int windowSize)
        {
            float step = Mathf.Max(10f, field.Cell);
            int side = (int)Math.Ceiling((windowSize + 4 * field.Cell) / step) + 1;   // the window plus two cells each way
            int vertexCount = side * side;
            var go = new GameObject("TerrainHeightProxy");
            go.transform.SetParent(map, false);   // map space: the floating origin moves it with the map
            // Coarser maps have wider window margins and may exceed the 16-bit index range.
            var mesh = new Mesh { name = "TerrainHeightProxy", indexFormat = vertexCount > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.MarkDynamic();
            var vertices = new Vector3[vertexCount];
            var indices = new int[(side - 1) * (side - 1) * 6];
            for (int z = 0, k = 0; z < side - 1; z++)
                for (int x = 0; x < side - 1; x++, k += 6)
                {
                    int a = z * side + x, b = a + 1, c = a + side, d = c + 1;
                    indices[k] = a; indices[k + 1] = c; indices[k + 2] = d;
                    indices[k + 3] = a; indices[k + 4] = d; indices[k + 5] = b;
                }
            mesh.vertices = vertices;
            mesh.triangles = indices;
            Covering(mesh, field);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.forceRenderingOff = true;   // never drawn by a camera; only the bake draws it, by its own material
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            heights.RegisterObject(new TerrainHeightMap.RenderFilter(renderer, TerrainHeightMap.SubmeshFilter.All, TerrainHeightMap.EntryType.HeightProvider));
            proxies[heights] = new Proxy { Field = field, Mesh = mesh, Side = side, Step = step, Vertices = vertices, Normals = new Vector3[vertices.Length] };
            Forget forget = go.AddComponent<Forget>();
            forget.Heights = heights;
            forget.Mesh = mesh;
        }

        // The bounds stand for the whole map square, so the game's spatial grid offers the provider to every window.
        private static void Covering(Mesh mesh, TerrainField field)
        {
            float half = field.Res * field.Cell * .5f - 1f;
            mesh.bounds = new Bounds(new Vector3(0f, field.Floor + field.Span * .5f, 0f), new Vector3(2f * half, field.Span, 2f * half));
        }

        internal sealed class Forget : MonoBehaviour
        {
            public TerrainHeightMap Heights;
            public Mesh Mesh;

            private void OnDestroy()
            {
                proxies.Remove(Heights);
                Object.Destroy(Mesh);
            }
        }

        /// <summary>Lays the grid over the window about to be baked: map metres, B at each vertex, normals from the grid.</summary>
        private static void Fill(Proxy proxy, Vector2Int index, int windowSize, int snapping)
        {
            if (index == proxy.Window) return;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            TerrainField field = proxy.Field;
            float step = proxy.Step;
            float cx = index.x * snapping, cz = index.y * snapping;
            float x0 = (float)Math.Floor((cx - windowSize * .5f - 2f * field.Cell) / step) * step, z0 = (float)Math.Floor((cz - windowSize * .5f - 2f * field.Cell) / step) * step;
            int side = proxy.Side;
            Vector3[] v = proxy.Vertices, n = proxy.Normals;
            System.Threading.Tasks.Parallel.For(0, side, z =>
            {
                for (int x = 0, k = z * side; x < side; x++, k++) v[k] = new Vector3(x0 + x * step, field.Height(x0 + x * step, z0 + z * step), z0 + z * step);
            });
            System.Threading.Tasks.Parallel.For(0, side, z =>   // central differences on the grid, one-sided at its rim
            {
                for (int x = 0, k = z * side; x < side; x++, k++)
                {
                    float dx = v[x < side - 1 ? k + 1 : k].y - v[x > 0 ? k - 1 : k].y, dz = v[z < side - 1 ? k + side : k].y - v[z > 0 ? k - side : k].y;
                    n[k] = new Vector3(-dx * (x > 0 && x < side - 1 ? .5f : 1f), step, -dz * (z > 0 && z < side - 1 ? .5f : 1f)).normalized;
                }
            });
            proxy.Mesh.vertices = v;
            proxy.Mesh.normals = n;
            Covering(proxy.Mesh, field);
            proxy.Window = index;
            LastCentre = new Vector2(cx, cz);
            Bakes++;
            BakeMs += clock.Elapsed.TotalMilliseconds;
        }

        [HarmonyPatch(typeof(TerrainHeightMap), nameof(TerrainHeightMap.BakeWindow))]
        internal static class BakePatch
        {
            private static void Prefix(TerrainHeightMap __instance, Vector2Int windowIndex)
            {
                try
                {
                    if (__instance == null || !proxies.TryGetValue(__instance, out Proxy proxy) || __instance.detailRenderer == null) return;
                    Fill(proxy, windowIndex, __instance.detailRenderer.windowSize, __instance.detailRenderer.windowSnapping);
                }
                catch (Exception e) { PatchGuard.Report("Maps.TerrainHeight", e); }
            }
        }
    }
}
