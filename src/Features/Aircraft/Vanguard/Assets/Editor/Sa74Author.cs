using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// The SA-74N reader and material code moved out of Sa74Model: saves prefab SA74N_Art.
public static class Sa74Author
{
    public static void Author(string sourceDir, string outDir)
    {
        var root = new GameObject("SA74N_Art");
        using (var input = new BinaryReader(new GZipStream(File.OpenRead(Path.Combine(sourceDir, "sa74n.mesh.gz")), CompressionMode.Decompress)))
        {
            if (input.ReadInt32() != 0x34374153 || input.ReadInt32() != 1) throw new InvalidDataException("Invalid SA-74N mesh.");
            int count = input.ReadInt32();
            for (int part = 0; part < count; part++)
            {
                string name = input.ReadString();
                var color = new Color(input.ReadSingle(), input.ReadSingle(), input.ReadSingle(), 1f);
                float metallic = input.ReadSingle(), smoothness = input.ReadSingle();
                bool skin = input.ReadBoolean();
                int vertices = input.ReadInt32(), indices = input.ReadInt32();
                var points = new Vector3[vertices];
                var normals = new Vector3[vertices];
                var uv = new Vector2[vertices];
                var triangles = new int[indices];
                for (int i = 0; i < vertices; i++)
                {
                    points[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    normals[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    uv[i] = new Vector2(input.ReadSingle(), input.ReadSingle());
                }
                for (int i = 0; i < indices; i++) triangles[i] = input.ReadInt32();
                var mesh = new Mesh { name = "SA74N_" + name, indexFormat = vertices > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.vertices = points;
                mesh.normals = normals;
                mesh.uv = uv;
                mesh.triangles = triangles;
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                BundleKit.SaveMesh(mesh, outDir + "/" + mesh.name + ".asset", false);
                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                Material material = Material(sourceDir, name, color, metallic, smoothness, skin);
                AssetDatabase.CreateAsset(material, outDir + "/" + material.name + ".mat");
                go.AddComponent<MeshRenderer>().sharedMaterial = material;
            }
        }
        PrefabUtility.SaveAsPrefabAsset(root, outDir + "/SA74N_Art.prefab");
        Object.DestroyImmediate(root);
    }

    private static Material Material(string sourceDir, string name, Color color, float metallic, float smoothness, bool skin)
    {
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "SA74N_" + name };
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
        if (skin)
        {
            Texture2D albedo = Texture(sourceDir, "albedo", BundleKit.Kind.Color), surface = Texture(sourceDir, "surface", BundleKit.Kind.Linear);
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", albedo);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", albedo);
            if (material.HasProperty("_MetallicGlossMap")) material.SetTexture("_MetallicGlossMap", surface);
            if (File.Exists(Path.Combine(sourceDir, "SA74N_normal.png")))
            {
                Texture2D normal = Texture(sourceDir, "normal", BundleKit.Kind.Normal);
                if (material.HasProperty("_BumpMap")) material.SetTexture("_BumpMap", normal);
                if (material.HasProperty("_BumpScale")) material.SetFloat("_BumpScale", 1f);
                material.EnableKeyword("_NORMALMAP");
            }
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 1f);
            if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", 1f);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_METALLICGLOSSMAP");
        }
        return material;
    }

    private static Texture2D Texture(string sourceDir, string map, BundleKit.Kind kind) =>
        BundleKit.ImportTexture(sourceDir + "/SA74N_" + map + ".png", kind, TextureWrapMode.Repeat, 4);
}
