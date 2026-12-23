using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Util;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Draws a map's town as one mesh per material and square of the map. The game's own buildings stand in the same places unseen: they
/// take the hits, and one that falls is cut out of the mesh and shows itself again, for its ruin and the collapse. A city of 5,900
/// buildings cost 28,000 draw calls and 5 ms of the main thread when each drew itself.
/// </summary>
internal sealed class MapTownMerge : MonoBehaviour
{
    private const float Square = 3000f;

    private struct Piece
    {
        public MapBuilding Building;
        public CombineInstance Part;
    }

    private struct Cut
    {
        public Mesh Mesh;
        public int Start, Count;
    }

    private sealed class Stand   // one building: the renderers it hides, and its places in the merged meshes
    {
        public readonly List<MeshRenderer> Own = new List<MeshRenderer>();
        public readonly List<Cut> Cuts = new List<Cut>();

        public void Show(bool shown)
        {
            foreach (MeshRenderer part in Own)
                if (part != null) part.enabled = shown;
        }
    }

    private sealed class Look
    {
        public MeshRenderer Model;   // whose layer, shadows and light settings the merged mesh takes over
        public readonly List<Piece> Pieces = new List<Piece>();
    }

    private static MapTownMerge active;
    private readonly Dictionary<MapBuilding, Stand> stands = new Dictionary<MapBuilding, Stand>();
    private readonly List<Mesh> meshes = new List<Mesh>();

    public static void Build(Transform town)
    {
        if (town == null || GameManager.IsHeadless) return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var holder = new GameObject("Town, merged");
        holder.transform.SetParent(town.parent, false);
        var merge = holder.AddComponent<MapTownMerge>();
        var parts = new Dictionary<(Mesh, int), Mesh>();
        var readable = new Dictionary<Mesh, Mesh>();
        try
        {
            long vertices = merge.Fill(town, parts, readable);
            active = merge;
            Plugin.Logger?.LogInfo("[Maps] Town merged: " + merge.stands.Count + " buildings in " + merge.meshes.Count + " meshes, " + vertices +
                " vertices, " + clock.ElapsedMilliseconds + " ms.");
        }
        catch (Exception error)   // the buildings still draw themselves: slower, but there
        {
            foreach (Stand stand in merge.stands.Values) stand.Show(true);
            Object.Destroy(holder);
            Plugin.Logger?.LogWarning("[Maps] The town was not merged and draws building by building. " + error);
        }
        finally
        {
            foreach (Mesh mesh in parts.Values) Object.Destroy(mesh);
            foreach (Mesh mesh in readable.Values) Object.Destroy(mesh);
        }
    }

    /// <summary>A building is about to fall: out of the merged mesh, and visible itself again.</summary>
    public static void Release(MapBuilding building)
    {
        if (active == null || building == null || !active.stands.TryGetValue(building, out Stand stand)) return;
        active.stands.Remove(building);
        foreach (Cut cut in stand.Cuts)
            using (GraphicsBuffer indices = cut.Mesh.GetIndexBuffer())
                indices.SetData(new uint[cut.Count], 0, cut.Start, cut.Count);
        stand.Show(true);
    }

    private long Fill(Transform town, Dictionary<(Mesh, int), Mesh> parts, Dictionary<Mesh, Mesh> readable)
    {
        var looks = new Dictionary<(int, int, Material, ShadowCastingMode, int), Look>();
        var renderers = new List<MeshRenderer>();
        var materials = new List<Material>();
        Matrix4x4 toTown = town.worldToLocalMatrix;
        foreach (MapBuilding building in town.GetComponentsInChildren<MapBuilding>())
        {
            building.GetComponentsInChildren(false, renderers);
            if (!Takes(building, renderers, parts, readable)) continue;
            Vector3 at = toTown.MultiplyPoint3x4(building.transform.position);
            int column = Mathf.FloorToInt(at.x / Square), row = Mathf.FloorToInt(at.z / Square);
            Matrix4x4 toSquare = Matrix4x4.Translate(-Middle(column, row)) * toTown;
            var stand = new Stand();
            foreach (MeshRenderer part in renderers)
            {
                if (!part.enabled) continue;
                stand.Own.Add(part);
                Mesh mesh = part.GetComponent<MeshFilter>().sharedMesh;
                part.GetSharedMaterials(materials);
                for (int i = 0; i < materials.Count; i++)
                {
                    var key = (column, row, materials[i], part.shadowCastingMode, part.gameObject.layer);
                    if (!looks.TryGetValue(key, out Look look)) looks[key] = look = new Look { Model = part };
                    look.Pieces.Add(new Piece
                    {
                        Building = building,
                        Part = new CombineInstance { mesh = parts[(mesh, i)], transform = toSquare * part.transform.localToWorldMatrix },
                    });
                }
            }
            stands[building] = stand;
        }

        long vertices = 0;
        foreach (KeyValuePair<(int Column, int Row, Material Material, ShadowCastingMode, int), Look> entry in looks)
            vertices += Draw(entry.Value, Middle(entry.Key.Column, entry.Key.Row), entry.Key.Material);
        foreach (Stand stand in stands.Values) stand.Show(false);
        return vertices;
    }

    private static Vector3 Middle(int column, int row) => new Vector3((column + 0.5f) * Square, 0f, (row + 0.5f) * Square);

    // Left to draw themselves: what moves, has distance levels or lamps (their shader blinks each by its own place), or cannot be read.
    private static bool Takes(MapBuilding building, List<MeshRenderer> renderers, Dictionary<(Mesh, int), Mesh> parts, Dictionary<Mesh, Mesh> readable)
    {
        if (renderers.Count == 0 || building.movingParts.Length > 0 || building.GetComponentInChildren<LODGroup>() != null) return false;
        foreach (MeshRenderer part in renderers)
        {
            if (!part.enabled) continue;
            Mesh mesh = part.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            Material[] materials = part.sharedMaterials;
            if (mesh == null || materials.Length != mesh.subMeshCount) return false;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] == null || materials[i].shader.name.Contains("MeshLight") || mesh.GetTopology(i) != MeshTopology.Triangles) return false;
                if (parts.ContainsKey((mesh, i))) continue;
                if (!readable.TryGetValue(mesh, out Mesh source)) readable[mesh] = source = MeshReadback.ReadableCopy(mesh, "town");
                if (source == null) { readable.Remove(mesh); return false; }
                parts[(mesh, i)] = Extract(source, i);
            }
        }
        return true;
    }

    /// <summary>One material's share of a mesh with its own vertices alone: merging takes every vertex of what it is given.</summary>
    private static Mesh Extract(Mesh source, int part)
    {
        int[] indices = source.GetIndices(part);
        var place = new Dictionary<int, int>();
        var from = new List<int>();
        for (int i = 0; i < indices.Length; i++)
        {
            if (!place.TryGetValue(indices[i], out int own)) { place[indices[i]] = own = from.Count; from.Add(indices[i]); }
            indices[i] = own;
        }
        T[] Pick<T>(T[] all) => all.Length == 0 ? all : from.ConvertAll(i => all[i]).ToArray();
        return new Mesh
        {
            vertices = Pick(source.vertices), normals = Pick(source.normals), tangents = Pick(source.tangents),
            uv = Pick(source.uv), uv2 = Pick(source.uv2), colors32 = Pick(source.colors32), triangles = indices,
        };
    }

    // shortcut: whole squares at full detail, some 110 MB for Kaizen; the game's buildings average 200 triangles. Pack the vertices if a map needs far more of them.
    private int Draw(Look look, Vector3 middle, Material material)
    {
        var mesh = new Mesh { name = "Town " + material.name, indexFormat = IndexFormat.UInt32 };
        meshes.Add(mesh);
        mesh.CombineMeshes(look.Pieces.ConvertAll(p => p.Part).ToArray(), true, true);
        int start = 0;
        foreach (Piece piece in look.Pieces)
        {
            int count = (int)piece.Part.mesh.GetIndexCount(0);
            stands[piece.Building].Cuts.Add(new Cut { Mesh = mesh, Start = start, Count = count });
            start += count;
        }
        if (start != mesh.GetIndexCount(0)) throw new InvalidOperationException("merged " + mesh.GetIndexCount(0) + " indices of " + start);
        int vertices = mesh.vertexCount;
        mesh.UploadMeshData(true);

        var square = new GameObject(mesh.name) { layer = look.Model.gameObject.layer };
        square.transform.SetParent(transform, false);
        square.transform.localPosition = middle;
        square.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = square.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = look.Model.shadowCastingMode;
        renderer.receiveShadows = look.Model.receiveShadows;
        renderer.renderingLayerMask = look.Model.renderingLayerMask;
        renderer.lightProbeUsage = look.Model.lightProbeUsage;
        renderer.reflectionProbeUsage = look.Model.reflectionProbeUsage;
        return vertices;
    }

    private void OnDestroy()
    {
        if (active == this) active = null;
        foreach (Mesh mesh in meshes) Destroy(mesh);
    }
}
