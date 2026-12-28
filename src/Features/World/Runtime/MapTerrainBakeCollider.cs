using System;
using System.Collections.Generic;
using System.Diagnostics;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

internal static class MapTerrainCollider
{
    internal const string Name = "TerrainCollider";
    private const int Band = 256;

    public static TerrainData Build(Transform root, TerrainField field, float[] holes, PhysicsMaterial ground, out double ms)
    {
        Stopwatch clock = Stopwatch.StartNew();
        var data = new TerrainData { name = "BoscaliTerrainCollider", heightmapResolution = field.ColliderSide };
        data.size = new Vector3((field.ColliderSide - 1) * field.ColliderCell, field.Span, (field.ColliderSide - 1) * field.ColliderCell);
        bool hasHoles = holes != null && holes.Length >= 5;
        if (hasHoles) data.enableHolesTextureCompression = false;
        var band = new float[Math.Min(Band, field.ColliderSide), field.ColliderSide];
        for (int row = 0; row < field.ColliderSide; row += Band)
        {
            int rows = Math.Min(Band, field.ColliderSide - row);
            if (rows == band.GetLength(0))
            {
                field.FillColliderRows(row, rows, band);
                data.SetHeightsDelayLOD(0, row, band);
            }
            else
            {
                data.SetHeightsDelayLOD(0, row, field.ColliderRows(row, rows));
            }
        }
        foreach ((int i0, int j0, bool[,] surface) in field.HoleCells(holes)) data.SetHolesDelayLOD(i0, j0, surface);
        data.SyncHeightmap();
        if (hasHoles) data.SyncTexture(TerrainData.HolesTextureName);

        var go = new GameObject(Name) { layer = PhysicsLayers.Statics };
        go.transform.SetParent(root, false);
        go.transform.localPosition = new Vector3(field.Origin, field.Floor, field.Origin);
        var collider = go.AddComponent<TerrainCollider>();
        collider.terrainData = data;
        collider.sharedMaterial = ground;
        ms = clock.Elapsed.TotalMilliseconds;
        return data;
    }
}

/// <summary>
/// Gives the game's grass and detail renderer the ground height on the mod's maps, from an unseen mesh that is refilled
/// before a height bake when the detail window has moved.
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

    internal static Vector2 LastCentre;
    internal static int Bakes;
    internal static double BakeMs;

    public static void Attach(TerrainHeightMap heights, Transform map, TerrainField field, int windowSize)
    {
        float step = Mathf.Max(10f, field.Cell);
        int side = (int)Math.Ceiling((windowSize + 4 * field.Cell) / step) + 1;
        int vertexCount = side * side;
        var go = new GameObject("TerrainHeightProxy");
        go.transform.SetParent(map, false);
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
        renderer.forceRenderingOff = true;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        heights.RegisterObject(new TerrainHeightMap.RenderFilter(renderer, TerrainHeightMap.SubmeshFilter.All, TerrainHeightMap.EntryType.HeightProvider));
        proxies[heights] = new Proxy { Field = field, Mesh = mesh, Side = side, Step = step, Vertices = vertices, Normals = new Vector3[vertices.Length] };
        Forget forget = go.AddComponent<Forget>();
        forget.Heights = heights;
        forget.Mesh = mesh;
    }

    internal static void Bake(TerrainHeightMap heights, Vector2Int windowIndex)
    {
        if (heights == null || !proxies.TryGetValue(heights, out Proxy proxy) || heights.detailRenderer == null) return;
        Fill(proxy, windowIndex, heights.detailRenderer.windowSize, heights.detailRenderer.windowSnapping);
    }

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

    private static void Fill(Proxy proxy, Vector2Int index, int windowSize, int snapping)
    {
        if (index == proxy.Window) return;
        var clock = Stopwatch.StartNew();
        TerrainField field = proxy.Field;
        float step = proxy.Step;
        float cx = index.x * snapping, cz = index.y * snapping;
        float x0 = (float)Math.Floor((cx - windowSize * .5f - 2f * field.Cell) / step) * step, z0 = (float)Math.Floor((cz - windowSize * .5f - 2f * field.Cell) / step) * step;
        int side = proxy.Side;
        Vector3[] v = proxy.Vertices, n = proxy.Normals;
        for (int z = 0; z < side; z++)
        {
            float wz = z0 + z * step;
            for (int x = 0, k = z * side; x < side; x++, k++)
            {
                float wx = x0 + x * step;
                v[k] = new Vector3(wx, field.Height(wx, wz), wz);
            }
        }
        for (int z = 0; z < side; z++)
        {
            float scaleZ = z > 0 && z < side - 1 ? .5f : 1f;
            for (int x = 0, k = z * side; x < side; x++, k++)
            {
                float dx = v[x < side - 1 ? k + 1 : k].y - v[x > 0 ? k - 1 : k].y;
                float dz = v[z < side - 1 ? k + side : k].y - v[z > 0 ? k - side : k].y;
                n[k] = new Vector3(-dx * (x > 0 && x < side - 1 ? .5f : 1f), step, -dz * scaleZ).normalized;
            }
        }
        proxy.Mesh.vertices = v;
        proxy.Mesh.normals = n;
        proxy.Window = index;
        LastCentre = new Vector2(cx, cz);
        Bakes++;
        BakeMs += clock.Elapsed.TotalMilliseconds;
    }
}
