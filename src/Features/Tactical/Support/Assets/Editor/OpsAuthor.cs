using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEngine;

// The OPSC reader and palette moved out of OpsCompoundVisuals: saves prefab OpsCompound_<kind> per compound.
public static class OpsAuthor
{
    private static readonly Dictionary<string, Material> palette = new Dictionary<string, Material>();
    private static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();

    public static void Author(string sourceDir, string outDir)
    {
        foreach (string kind in new[] { "uplink", "center", "truck", "camp", "launcher" })
        {
            Mesh mesh = Build(sourceDir, outDir, Path.Combine(sourceDir, kind + ".opsc"), kind, out Material[] materials);
            var model = new GameObject("OpsCompound_" + kind);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            model.AddComponent<MeshRenderer>().sharedMaterials = materials;
            PrefabUtility.SaveAsPrefabAsset(model, outDir + "/OpsCompound_" + kind + ".prefab");
            Object.DestroyImmediate(model);
        }
    }

    private static Mesh Build(string sourceDir, string outDir, string path, string kind, out Material[] materials)
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        using var read = new BinaryReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
        if (new string(read.ReadChars(4)) != "OPSC") throw new InvalidDataException("not an OPSC blob");
        int version = read.ReadInt32();
        int subs = read.ReadInt32();
        var indices = new List<int>[subs];
        materials = new Material[subs];
        for (int s = 0; s < subs; s++)
        {
            string name = ReadName(read);
            var linear = new Color(read.ReadSingle(), read.ReadSingle(), read.ReadSingle());
            float smoothness = read.ReadSingle(), metallic = read.ReadSingle();
            string baseMap = null, normalMap = null, maskMap = null;
            if (version == 2)
            {
                baseMap = ReadName(read);
                normalMap = ReadName(read);
                maskMap = ReadName(read);
            }
            materials[s] = Palette(sourceDir, outDir, name, linear, smoothness, metallic, baseMap, normalMap, maskMap);
            int vertices = read.ReadInt32(), count = read.ReadInt32();
            int baseVertex = positions.Count;
            for (int v = 0; v < vertices; v++)
            {
                positions.Add(new Vector3(read.ReadSingle(), read.ReadSingle(), read.ReadSingle()));
                normals.Add(new Vector3(read.ReadSingle(), read.ReadSingle(), read.ReadSingle()));
                if (version == 2) uvs.Add(new Vector2(read.ReadSingle(), read.ReadSingle()));
            }
            var list = new List<int>(count);
            for (int t = 0; t < count; t++) list.Add(baseVertex + read.ReadInt32());
            indices[s] = list;
        }
        var mesh = new Mesh { name = "OpsCompound_" + kind, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(positions);
        mesh.SetNormals(normals);
        if (uvs.Count != 0) mesh.SetUVs(0, uvs);
        mesh.subMeshCount = subs;
        for (int s = 0; s < subs; s++) mesh.SetTriangles(indices[s], s, false);
        if (uvs.Count != 0) mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return BundleKit.SaveMesh(mesh, outDir + "/OpsCompound_" + kind + ".asset", false);
    }

    private static string ReadName(BinaryReader read) => System.Text.Encoding.UTF8.GetString(read.ReadBytes(read.ReadInt32()));

    private static Texture2D Texture(string sourceDir, string name, BundleKit.Kind kind)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (!textures.TryGetValue(name, out Texture2D texture))
            textures[name] = texture = BundleKit.ImportTexture(sourceDir + "/" + name, kind, TextureWrapMode.Repeat, 4, filter: FilterMode.Bilinear);
        return texture;
    }

    private static Material Palette(string sourceDir, string outDir, string name, Color linear, float smoothness, float metallic, string baseMap, string normalMap, string maskMap)
    {
        if (palette.TryGetValue(name, out Material known)) return known;
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
        Color color = linear.gamma;
        material.color = color;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        Texture2D albedo = Texture(sourceDir, baseMap, BundleKit.Kind.Color), normal = Texture(sourceDir, normalMap, BundleKit.Kind.Normal),
            mask = Texture(sourceDir, maskMap, BundleKit.Kind.Linear);
        if (albedo != null)
        {
            material.mainTexture = albedo;
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", albedo);
        }
        if (normal != null)
        {
            material.SetTexture("_BumpMap", normal);
            material.EnableKeyword("_NORMALMAP");
        }
        if (mask != null)
        {
            material.SetTexture("_MetallicGlossMap", mask);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_METALLICGLOSSMAP");
            material.SetFloat("_Smoothness", 1f);
            if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", 1f);
            material.SetTexture("_OcclusionMap", mask);
            material.EnableKeyword("_OCCLUSIONMAP");
        }
        AssetDatabase.CreateAsset(material, outDir + "/" + name + ".mat");
        palette[name] = material;
        return material;
    }
}
