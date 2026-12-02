using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Imports the 6 Blender FBX space warfare models + PBR textures and saves Unity prefabs into Assets/Out/space-models.
public static class SpaceModelsAuthor
{
    private struct MatSpec
    {
        public string Name;
        public Color Color;
        public float Metallic, Smoothness;
        public string Kind;

        public MatSpec(string name, float r, float g, float b, float metallic, float smoothness, string kind)
        {
            Name = name;
            Color = new Color(r, g, b, 1f);
            Metallic = metallic;
            Smoothness = smoothness;
            Kind = kind;
        }
    }

    private static readonly MatSpec[] Specs =
    {
        new MatSpec("Space_GoldFoil",    0.95f, 0.72f, 0.22f, 0.82f, 0.58f, "foil"),
        new MatSpec("Space_SolarCells",  0.22f, 0.36f, 0.72f, 0.35f, 0.82f, "cells"),
        new MatSpec("Space_AeroWhite",   0.88f, 0.90f, 0.92f, 0.12f, 0.48f, "panel"),
        new MatSpec("Space_AeroGrey",    0.52f, 0.56f, 0.60f, 0.28f, 0.42f, "panel"),
        new MatSpec("Space_AeroDark",    0.14f, 0.16f, 0.19f, 0.45f, 0.50f, "panel"),
        new MatSpec("Space_Titanium",    0.68f, 0.70f, 0.74f, 0.90f, 0.62f, "metal"),
        new MatSpec("Space_Olive",       0.28f, 0.32f, 0.24f, 0.15f, 0.32f, "panel"),
        new MatSpec("Space_AccentRed",   0.76f, 0.12f, 0.10f, 0.18f, 0.45f, "panel"),
        new MatSpec("Space_AccentAmber", 0.92f, 0.62f, 0.12f, 0.20f, 0.48f, "panel"),
        new MatSpec("Space_OpticLens",   0.18f, 0.32f, 0.65f, 0.20f, 0.94f, "lens"),
    };

    private static readonly string[] Models =
    {
        "Sat_Optical", "Sat_Radar", "Sat_Kinetic",
        "Asat_Ground", "Slv_Orbital", "Asat_Air",
    };

    public static void Author(string sourceDir, string outDir)
    {
        var materials = BuildMaterials(sourceDir, outDir);
        foreach (string name in Models)
        {
            string fbxPath = Path.Combine(sourceDir, name + ".fbx").Replace('\\', '/');
            ConfigureFbxImporter(fbxPath);
            GameObject imported = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (imported == null) throw new FileNotFoundException("Missing FBX: " + fbxPath);

            GameObject instance = Object.Instantiate(imported);
            instance.name = name;
            int meshIndex = 0;
            foreach (MeshFilter mf in instance.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Mesh copy = Object.Instantiate(mf.sharedMesh);
                copy.name = name + "_" + mf.gameObject.name + "_" + (meshIndex++);
                mf.sharedMesh = BundleKit.SaveMesh(copy, outDir + "/" + copy.name + ".asset", false);

                if (mf.TryGetComponent(out MeshRenderer mr))
                {
                    Material[] src = mr.sharedMaterials;
                    var dst = new Material[src.Length];
                    for (int i = 0; i < src.Length; i++)
                    {
                        string key = src[i] != null ? CleanMatName(src[i].name) : "Space_AeroGrey";
                        dst[i] = materials.TryGetValue(key, out Material bound) ? bound : materials["Space_AeroGrey"];
                    }
                    mr.sharedMaterials = dst;
                }
            }

            PrefabUtility.SaveAsPrefabAsset(instance, outDir + "/" + name + ".prefab");
            Object.DestroyImmediate(instance);
        }
    }

    private static string CleanMatName(string raw)
    {
        foreach (MatSpec s in Specs)
            if (raw != null && raw.StartsWith(s.Name, System.StringComparison.Ordinal)) return s.Name;
        return raw ?? "";
    }

    private static void ConfigureFbxImporter(string fbxPath)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbxPath);
        if (importer == null) return;
        importer.globalScale = 1f;
        importer.useFileUnits = false;
        importer.bakeAxisConversion = true;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.isReadable = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.SaveAndReimport();
    }

    private static Dictionary<string, Material> BuildMaterials(string sourceDir, string outDir)
    {
        var texCache = new Dictionary<string, Texture2D>();
        Texture2D Tex(string kind, string suffix, BundleKit.Kind k)
        {
            string file = "Space_" + kind + "_" + suffix + ".png";
            if (!texCache.TryGetValue(file, out Texture2D t))
                texCache[file] = t = BundleKit.ImportTexture(sourceDir + "/" + file, k, TextureWrapMode.Repeat, 4);
            return t;
        }

        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        var mats = new Dictionary<string, Material>();
        foreach (MatSpec s in Specs)
        {
            var m = new Material(lit) { name = s.Name };
            m.color = s.Color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", s.Color);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", s.Metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", s.Smoothness);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", s.Smoothness);

            Texture2D albedo = Tex(s.Kind, "Albedo", BundleKit.Kind.Color);
            Texture2D normal = Tex(s.Kind, "Normal", BundleKit.Kind.Normal);
            Texture2D mg = Tex(s.Kind, "MetalGloss", BundleKit.Kind.Linear);

            if (albedo != null)
            {
                m.mainTexture = albedo;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", albedo);
            }
            if (normal != null)
            {
                m.SetTexture("_BumpMap", normal);
                m.EnableKeyword("_NORMALMAP");
            }
            if (mg != null)
            {
                m.SetTexture("_MetallicGlossMap", mg);
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                m.EnableKeyword("_METALLICGLOSSMAP");
                m.SetFloat("_Smoothness", 1f);
                if (m.HasProperty("_GlossMapScale")) m.SetFloat("_GlossMapScale", 1f);
            }

            AssetDatabase.CreateAsset(m, outDir + "/" + s.Name + ".mat");
            mats[s.Name] = m;
        }
        return mats;
    }
}
