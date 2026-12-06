using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static class ReliefLandCover
{
    private const int MaskSize = 1024;

    private static readonly Dictionary<string, string[]> Splatmaps = new Dictionary<string, string[]>
    {
        ["terrain2_map"] = new[] { "splatmap_lush", "splatmap_fields", "splatmap_grassy", "splatmap_rocky" },
        ["terrain_naval_map"] = new[] { "terrain_naval_splat_lush", "terrain_naval_splat_fields",
            "terrain_naval_splat_grass", "terrain_naval_splat_rock" },
    };

    private static readonly Dictionary<string, Texture2D[]> cachedTextures = new Dictionary<string, Texture2D[]>();

    public static bool Paint(Texture2D style, string mapAssetName, bool[] land, int samples)
    {
        if (style == null || (style.format != TextureFormat.RGB24 && style.format != TextureFormat.RGBA32) || mapAssetName == null ||
            !Splatmaps.TryGetValue(mapAssetName, out string[] names)) return false;

        Texture2D[] found = FindSplatmaps(mapAssetName, names);
        for (int i = 0; i < found.Length; i++)
            if (found[i] == null)
            {
                Plugin.Logger.LogInfo("[MAP] Land cover off: splatmap " + names[i] + " is not loaded.");
                return false;
            }

        var masks = new LandCoverMasks
        {
            Size = MaskSize,
            Forest = ReadMask(found[0]),
            Fields = ReadMask(found[1]),
            Grass = ReadMask(found[2]),
            Rock = ReadMask(found[3]),
        };
        if (!masks.Valid) return false;

        byte[] rgb = style.GetRawTextureData();
        LandCover.Tint(rgb, style.width, style.height, style.format == TextureFormat.RGB24 ? 3 : 4, masks, land, samples);
        style.LoadRawTextureData(rgb);
        return true;
    }

    private static readonly string[] SplatProperties = { "_splat_lush", "_splat_fields", "_splat_grass", "_splat_rock" };

    private static Texture2D[] FindSplatmaps(string mapAssetName, string[] names)
    {
        if (cachedTextures.TryGetValue(mapAssetName, out Texture2D[] cached) && AllValid(cached))
            return cached;

        var found = new Texture2D[names.Length];
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings settings = level != null ? level.LoadedMapSettings : null;
        if (settings != null)
        {
            foreach (MeshRenderer renderer in settings.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer == null) continue;
                foreach (Material mat in renderer.sharedMaterials)
                {
                    if (mat == null) continue;
                    for (int p = 0; p < SplatProperties.Length; p++)
                    {
                        string prop = SplatProperties[p];
                        if (mat.HasProperty(prop) && mat.GetTexture(prop) is Texture2D tex) Match(tex, names, found);
                    }
                }
            }
        }
        if (!AllValid(found))
        {
            foreach (Texture2D texture in Resources.FindObjectsOfTypeAll<Texture2D>())
                Match(texture, names, found);
        }
        if (AllValid(found)) cachedTextures[mapAssetName] = found;
        return found;
    }

    private static void Match(Texture2D texture, string[] names, Texture2D[] found)
    {
        if (texture == null) return;
        for (int i = 0; i < names.Length; i++)
            if (found[i] == null && texture.name == names[i]) found[i] = texture;
    }

    private static bool AllValid(Texture2D[] textures)
    {
        if (textures == null) return false;
        for (int i = 0; i < textures.Length; i++)
            if (textures[i] == null) return false;
        return true;
    }

    private static byte[] ReadMask(Texture2D source)
    {
        RenderTexture previous = RenderTexture.active;
        RenderTexture target = RenderTexture.GetTemporary(MaskSize, MaskSize, 0, RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.Linear);
        var read = new Texture2D(MaskSize, MaskSize, TextureFormat.RGBA32, false, true);
        try
        {
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            read.ReadPixels(new Rect(0, 0, MaskSize, MaskSize), 0, 0, false);
            Color32[] pixels = read.GetPixels32();
            var mask = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i++) mask[i] = pixels[i].r;
            return mask;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.Destroy(read);
        }
    }
}
