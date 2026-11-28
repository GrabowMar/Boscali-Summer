using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// The BSMP, LOD and skin readers and the palette moved out of MegaplaneArt, MegaplaneLod and MegaplaneSkinDamage.
// Saves prefabs BS_Megaplane, BS_Megaplane_Wreck and GrozaLOD (one child per LOD node), meshes GrozaDamageMesh_<key>_<level>
// and the materials by name. Meshes stay readable: MegaplaneDeckMesh and MegaplaneFx read vertices.
public static class MegaplaneAuthor
{
    private static string source, output;
    private static readonly Dictionary<string, Material> palette = new Dictionary<string, Material>();
    private static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();

    public static void Author(string sourceDir, string outDir)
    {
        source = sourceDir;
        output = outDir;
        Hierarchy("megaplane.mesh.gz", "BS_Megaplane");
        Hierarchy("megaplane.wreck.gz", "BS_Megaplane_Wreck");
        Lod();
        Skin(DamageMarks());
        DisplayMaterial("BS_Megaplane_Systems", "BS_Megaplane_Systems");
    }

    private static BinaryReader Open(string file)
    {
        var memory = new MemoryStream();
        using (var zipped = new GZipStream(File.OpenRead(Path.Combine(source, file)), CompressionMode.Decompress)) zipped.CopyTo(memory);
        memory.Position = 0;
        return new BinaryReader(memory);
    }

    private static void Hierarchy(string file, string prefab)
    {
        string geometry = output + "/" + prefab + "_Geometry.asset";
        AssetDatabase.CreateAsset(new Mesh(), geometry);
        using (BinaryReader input = Open(file))
        {
            if (input.ReadInt32() != 0x504D5342 || input.ReadInt32() != 2) throw new InvalidDataException("Invalid Megaplane mesh.");
            var materials = new Material[input.ReadInt32()];
            for (int i = 0; i < materials.Length; i++)
                materials[i] = Material(input.ReadString(), new Color(input.ReadSingle(), input.ReadSingle(), input.ReadSingle()).gamma,
                    input.ReadSingle(), input.ReadSingle(), input.ReadSingle(), input.ReadBoolean());
            var nodes = new List<Transform>();
            Transform root = null;
            int count = input.ReadInt32();
            for (int n = 0; n < count; n++)
            {
                var go = new GameObject(input.ReadString());
                int parentIndex = input.ReadInt32();
                if (parentIndex < 0 && root != null) throw new InvalidDataException("Megaplane mesh has more than one root.");
                go.transform.SetParent(parentIndex < 0 ? null : nodes[parentIndex], false);
                go.transform.localPosition = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                if (parentIndex < 0) root = go.transform;
                nodes.Add(go.transform);
                int vertices = input.ReadInt32();
                if (vertices == 0) continue;
                var points = new Vector3[vertices];
                var normals = new Vector3[vertices];
                var uv = new Vector2[vertices];
                for (int i = 0; i < vertices; i++)
                {
                    points[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    normals[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    uv[i] = new Vector2(input.ReadSingle(), input.ReadSingle());
                }
                var mesh = new Mesh
                {
                    name = "BS_Megaplane_" + go.name,
                    indexFormat = vertices <= ushort.MaxValue ? IndexFormat.UInt16 : IndexFormat.UInt32,
                    vertices = points, normals = normals, uv = uv
                };
                int subs = input.ReadInt32();
                mesh.subMeshCount = subs;
                var used = new Material[subs];
                for (int s = 0; s < subs; s++)
                {
                    used[s] = materials[input.ReadInt32()];
                    var tris = new int[input.ReadInt32()];
                    for (int i = 0; i < tris.Length; i++) tris[i] = input.ReadInt32();
                    mesh.SetTriangles(tris, s, calculateBounds: false);
                }
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                AssetDatabase.AddObjectToAsset(mesh, geometry);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = used;
            }
            PrefabUtility.SaveAsPrefabAsset(root.gameObject, output + "/" + prefab + ".prefab");
            Object.DestroyImmediate(root.gameObject);
        }
    }

    private static void Lod()
    {
        string geometry = output + "/GrozaLOD_Geometry.asset";
        AssetDatabase.CreateAsset(new Mesh(), geometry);
        var root = new GameObject("GrozaLOD");
        using (BinaryReader input = Open("megaplane.lod.gz"))
        {
            if (input.ReadUInt32() != 0x314c5a47) throw new InvalidDataException("Invalid Groza distant mesh.");
            int count = input.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string name = input.ReadString();
                var go = new GameObject("GrozaLOD_" + name);
                go.transform.SetParent(root.transform, false);
                Mesh mesh = ReadMesh(input, name, out Material[] used);
                AssetDatabase.AddObjectToAsset(mesh, geometry);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = used;
            }
        }
        PrefabUtility.SaveAsPrefabAsset(root, output + "/GrozaLOD.prefab");
        Object.DestroyImmediate(root);
    }

    private static void Skin(Material marks)
    {
        using BinaryReader input = Open("megaplane.skin.gz");
        if (input.ReadUInt32() != 0x31445347) throw new InvalidDataException("Invalid Groza surface damage artwork.");
        int count = input.ReadInt32();
        palette[marks.name] = marks;
        for (int i = 0; i < count; i++)
        {
            string key = input.ReadString();
            input.ReadBytes(12);
            long end = input.ReadInt32() + input.BaseStream.Position;
            Mesh mesh = ReadMesh(input, key, out _);
            if (input.BaseStream.Position != end) throw new InvalidDataException("Invalid Groza damage patch " + key);
            mesh.name = "GrozaDamageMesh_" + key;
            BundleKit.SaveMesh(mesh, output + "/" + mesh.name + ".asset", true);
        }
    }

    private static Mesh ReadMesh(BinaryReader input, string name, out Material[] used)
    {
        int vertices = input.ReadInt32();
        var points = new Vector3[vertices];
        var normals = new Vector3[vertices];
        var uv = new Vector2[vertices];
        for (int i = 0; i < vertices; i++)
        {
            points[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            normals[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            uv[i] = new Vector2(input.ReadSingle(), input.ReadSingle());
        }
        var mesh = new Mesh { name = "GrozaLOD_" + name, vertices = points, normals = normals, uv = uv };
        mesh.subMeshCount = input.ReadInt32();
        used = new Material[mesh.subMeshCount];
        for (int i = 0; i < used.Length; i++)
        {
            used[i] = palette[input.ReadString()];
            int[] indices = new int[input.ReadInt32()];
            for (int j = 0; j < indices.Length; j++) indices[j] = input.ReadUInt16();
            mesh.SetTriangles(indices, i, false);
        }
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }

    private static Material Save(Material material)
    {
        AssetDatabase.CreateAsset(material, output + "/" + material.name + ".mat");
        palette[material.name] = material;
        return material;
    }

    private static Material Material(string name, Color color, float metallic, float smoothness, float alpha, bool textured)
    {
        if (palette.TryGetValue(name, out Material existing)) return existing;
        if (name == "BS_Megaplane_CrewCRT_Emit") return DisplayMaterial(name, name + "_Tex");
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
        if (textured)
        {
            Texture2D albedo = Texture("BS_Megaplane_Panels", BundleKit.Kind.Color), normal = Texture("BS_Megaplane_Panels_N", BundleKit.Kind.Normal);
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", albedo);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", albedo);
            if (material.HasProperty("_BumpMap")) { material.SetTexture("_BumpMap", normal); material.EnableKeyword("_NORMALMAP"); }
            Texture2D mask = Texture("BS_Megaplane_Panels_M", BundleKit.Kind.Linear, true);
            if (mask != null && material.HasProperty("_MetallicGlossMap"))
            {
                material.SetTexture("_MetallicGlossMap", mask); material.EnableKeyword("_METALLICSPECGLOSSMAP");
                material.SetTexture("_OcclusionMap", mask); material.EnableKeyword("_OCCLUSIONMAP");
            }
        }
        else if (Texture(name + "_Tex", BundleKit.Kind.Color, true) is Texture2D own)
        {
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", own);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", own);
            if (name.EndsWith("_Emit") && material.HasProperty("_EmissionMap"))
                material.SetTexture("_EmissionMap", own);
            color = new Color(1f, 1f, 1f, color.a);
        }
        else if (material.HasProperty("_Cull")) material.SetFloat("_Cull", 0f);
        if (alpha < 1f && material.HasProperty("_Surface"))
        {
            material.SetFloat("_Surface", 1f); material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)RenderQueue.Transparent;
            color.a = alpha;
        }
        if (name.EndsWith("_Emit") || name.EndsWith("_Lights") || name.EndsWith("_NavRed") || name.EndsWith("_NavGreen"))
        {
            material.SetColor("_EmissionColor", color * 2f);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        return Save(material);
    }

    private static Material DamageMarks()
    {
        const string name = "BS_Megaplane_DamageMarks";
        Material mat = Material(name, Color.white, .10f, .28f, .999f, false);
        Texture2D atlas = Texture(name, BundleKit.Kind.Color);
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", atlas);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", atlas);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", (float)CullMode.Back);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Material DisplayMaterial(string name, string textureName)
    {
        if (palette.TryGetValue(name, out Material cached)) return cached;
        var screen = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = name };
        Texture2D atlas = BundleKit.ImportTexture(source + "/" + textureName + ".png", BundleKit.Kind.Raw, TextureWrapMode.Clamp, 8);
        if (screen.HasProperty("_BaseMap")) screen.SetTexture("_BaseMap", atlas);
        if (screen.HasProperty("_MainTex")) screen.SetTexture("_MainTex", atlas);
        if (screen.HasProperty("_EmissionMap"))
        {
            screen.SetTexture("_EmissionMap", atlas);
            screen.SetColor("_EmissionColor", Color.white);
            screen.EnableKeyword("_EMISSION");
        }
        return Save(screen);
    }

    private static Texture2D Texture(string name, BundleKit.Kind kind, bool optional = false)
    {
        if (textures.TryGetValue(name, out Texture2D known)) return known;
        string path = source + "/" + name + ".png";
        if (!File.Exists(path))
        {
            if (optional) return null;
            throw new InvalidDataException("Megaplane texture " + name + " is missing.");
        }
        return textures[name] = BundleKit.ImportTexture(path, kind, TextureWrapMode.Repeat, 8);
    }
}
