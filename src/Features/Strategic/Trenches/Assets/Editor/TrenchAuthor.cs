using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class TrenchAuthor
{
    private static readonly string[] SegmentKinds =
    {
        "straight_timber",
        "zigzag_traverse",
        "curve_left",
        "curve_right",
        "firing_bay",
        "anti_drone_net",
        "dugout_bunker",
        "junction_t",
        "scrape_shallow",
        "end_cap",
        "wire_obstacle",
    };

    public static void Author(string sourceDir, string outDir)
    {
        Material earthMat = CreateLitMaterial(sourceDir, outDir, "TrenchEarth", "Trench_Earth",
            TextureWrapMode.Repeat, alphaClip: false);
        Material structMat = CreateLitMaterial(sourceDir, outDir, "TrenchStructure", "Trench_StructAtlas",
            TextureWrapMode.Clamp, alphaClip: false);
        Material netMat = CreateLitMaterial(sourceDir, outDir, "TrenchNet", "Trench_Net",
            TextureWrapMode.Repeat, alphaClip: true);

        Material[] palette = { earthMat, structMat, netMat };

        foreach (string kind in SegmentKinds)
        {
            for (int lod = 0; lod < 3; lod++)
            {
                string assetName = "TrenchSeg_" + kind + "_LOD" + lod;
                string tsegPath = Path.Combine(sourceDir, kind + "_lod" + lod + ".tseg");
                Mesh mesh = BuildMesh(tsegPath, outDir, assetName, palette, out Material[] subMaterials);

                var go = new GameObject(assetName);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = subMaterials;
                PrefabUtility.SaveAsPrefabAsset(go, outDir + "/" + assetName + ".prefab");
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }

    private static Material CreateLitMaterial(string sourceDir, string outDir, string name, string prefix,
        TextureWrapMode wrap, bool alphaClip)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit")
            ?? throw new InvalidOperationException("Universal Render Pipeline/Lit shader not found");
        var mat = new Material(shader) { name = name, enableInstancing = true };
        mat.color = Color.white;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 1f);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 1f);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 1f);
        if (mat.HasProperty("_GlossMapScale")) mat.SetFloat("_GlossMapScale", 1f);

        Texture2D albedo = BundleKit.ImportTexture(sourceDir + "/" + prefix + "_BaseColor.png",
            BundleKit.Kind.Color, wrap, 4, mips: true, filter: FilterMode.Trilinear);
        Texture2D normal = BundleKit.ImportTexture(sourceDir + "/" + prefix + "_Normal.png",
            BundleKit.Kind.Normal, wrap, 4, mips: true, filter: FilterMode.Trilinear);
        Texture2D mask = BundleKit.ImportTexture(sourceDir + "/" + prefix + "_MetalGloss.png",
            BundleKit.Kind.Linear, wrap, 4, mips: true, filter: FilterMode.Trilinear);

        mat.mainTexture = albedo;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo);
        mat.SetTexture("_BumpMap", normal);
        mat.EnableKeyword("_NORMALMAP");
        mat.SetTexture("_MetallicGlossMap", mask);
        mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        mat.EnableKeyword("_METALLICGLOSSMAP");
        mat.SetTexture("_OcclusionMap", mask);
        mat.EnableKeyword("_OCCLUSIONMAP");

        if (alphaClip)
        {
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
            if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.42f);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.SetOverrideTag("RenderType", "TransparentCutout");
            mat.renderQueue = (int)RenderQueue.AlphaTest;
        }

        AssetDatabase.CreateAsset(mat, outDir + "/" + name + ".mat");
        return mat;
    }

    private static Mesh BuildMesh(string tsegPath, string outDir, string assetName,
        Material[] palette, out Material[] subMaterials)
    {
        if (!File.Exists(tsegPath)) throw new FileNotFoundException("Missing segment mesh: " + tsegPath);

        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();

        using var read = new BinaryReader(new GZipStream(File.OpenRead(tsegPath), CompressionMode.Decompress));
        if (new string(read.ReadChars(4)) != "TSEG") throw new InvalidDataException("Not a TSEG file: " + tsegPath);
        int version = read.ReadInt32();
        if (version != 1) throw new InvalidDataException("Unsupported TSEG version " + version);
        int subCount = read.ReadInt32();

        var indices = new int[subCount][];
        subMaterials = new Material[subCount];

        for (int s = 0; s < subCount; s++)
        {
            int matId = read.ReadInt32();
            int vertCount = read.ReadInt32();
            int indexCount = read.ReadInt32();
            if (matId < 0 || matId >= palette.Length)
                throw new InvalidDataException("Invalid material id " + matId + " in " + tsegPath);

            subMaterials[s] = palette[matId];
            int baseVert = positions.Count;
            for (int v = 0; v < vertCount; v++)
            {
                positions.Add(new Vector3(read.ReadSingle(), read.ReadSingle(), read.ReadSingle()));
                normals.Add(new Vector3(read.ReadSingle(), read.ReadSingle(), read.ReadSingle()));
                uvs.Add(new Vector2(read.ReadSingle(), read.ReadSingle()));
            }
            var subIdx = new int[indexCount];
            for (int t = 0; t < indexCount; t++) subIdx[t] = baseVert + read.ReadInt32();
            indices[s] = subIdx;
        }

        var mesh = new Mesh { name = assetName, indexFormat = IndexFormat.UInt16 };
        mesh.SetVertices(positions);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = subCount;
        for (int s = 0; s < subCount; s++) mesh.SetTriangles(indices[s], s, false);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return BundleKit.SaveMesh(mesh, outDir + "/" + assetName + ".asset", readable: false);
    }
}
