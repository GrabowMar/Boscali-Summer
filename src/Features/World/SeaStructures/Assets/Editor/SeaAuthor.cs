using System.IO;
using UnityEditor;
using UnityEngine;

// The sea atlas loader and material code moved out of SeaArt: saves BoscaliSummer.Sea.<key> materials.
public static class SeaAuthor
{
    public static void Author(string sourceDir, string outDir)
    {
        foreach (string key in new[] { "BS_OilRig", "BS_SeaFort" })
            AssetDatabase.CreateAsset(Material(sourceDir, key), outDir + "/BoscaliSummer.Sea." + key + ".mat");
    }

    private static Material Material(string sourceDir, string key)
    {
        Texture2D albedo = Atlas(sourceDir, key, "albedo", BundleKit.Kind.Color);
        Texture2D normal = Atlas(sourceDir, key, "normal", BundleKit.Kind.Normal);
        Texture2D surface = Atlas(sourceDir, key, "surface", BundleKit.Kind.Linear);
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "BoscaliSummer.Sea." + key };
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", albedo);
        if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", albedo);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
        if (normal != null && material.HasProperty("_BumpMap"))
        {
            material.SetTexture("_BumpMap", normal);
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
        }
        if (material.HasProperty("_MetallicGlossMap"))
        {
            material.SetTexture("_MetallicGlossMap", surface);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_METALLICGLOSSMAP");
        }
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 1f);
        if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", 1f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        material.SetTexture("_DetailMask", albedo);
        material.SetTexture("_DetailAlbedoMap", Atlas(sourceDir, "Sea", "detail_albedo", BundleKit.Kind.Linear, true));
        material.SetTexture("_DetailNormalMap", Atlas(sourceDir, "Sea", "detail_normal", BundleKit.Kind.Normal, true));
        material.SetTextureScale("_DetailAlbedoMap", new Vector2(32f, 32f));
        material.SetFloat("_DetailNormalMapScale", 0.45f);
        if (material.HasProperty("_DetailAlbedoMapScale"))
        {
            material.SetFloat("_DetailAlbedoMapScale", 0.30f);
            material.EnableKeyword("_DETAIL_SCALED");
        }
        else
        {
            material.SetFloat("_UVSec", 0f);
            material.EnableKeyword("_DETAIL_MULX2");
        }
        if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 0f);
        if (material.HasProperty("_AlphaClip")) material.SetFloat("_AlphaClip", 0f);
        return material;
    }

    private static Texture2D Atlas(string sourceDir, string key, string map, BundleKit.Kind kind, bool repeat = false)
    {
        Texture2D texture = BundleKit.ImportTexture(sourceDir + "/" + key + "_" + map + ".png", kind,
            repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, 8);
        int size = repeat ? 1024 : 2048;
        if (texture.width != size || texture.height != size) throw new InvalidDataException("invalid " + size + "px sea texture " + key + "_" + map);
        return texture;
    }
}
