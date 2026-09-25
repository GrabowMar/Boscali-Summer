using System;
using UnityEngine;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Immersion.Visuals
{
    internal static class WorldDetailAssets
    {
        private static bool attempted;
        private const string Resource = "BoscaliSummer.WorldDetail.bundle";
        private static Shader shader;
        private static Texture2D atlas;

        internal static bool TryGet(out Shader detailShader, out Texture2D detailAtlas)
        {
            if (!attempted && !Application.isBatchMode)
            {
                attempted = true;
                try
                {
                    AssetBundle bundle = ModAssets.Bundle(Resource, 512 * 1024);
                    if (bundle != null)
                        foreach (Shader item in bundle.LoadAllAssets<Shader>())
                            if (item != null && item.name == "Boscali/WorldDetail" && item.isSupported) shader = item;
                    byte[] bytes = EmbeddedResources.ReadAll(typeof(WorldDetailAssets).Assembly, "BoscaliSummer.WorldDetail.png", 256 * 1024);
                    if (shader != null && bytes != null)
                    {
                        atlas = new Texture2D(2, 2, TextureFormat.RGBA32, true, false)
                        {
                            name = "Boscali World Detail Atlas", hideFlags = HideFlags.HideAndDontSave,
                            filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, anisoLevel = 1
                        };
                        if (!ImageConversion.LoadImage(atlas, bytes, true) || atlas.width != 256 || atlas.height != 256 ||
                            atlas.mipmapCount != 9 || atlas.isReadable)
                        { UnityEngine.Object.Destroy(atlas); atlas = null; }
                    }
                }
                catch (Exception error)
                {
                    if (atlas != null) UnityEngine.Object.Destroy(atlas);
                    atlas = null; shader = null;
                    Debug.LogWarning("[BoscaliSummer] World detail unavailable: " + error.Message);
                }
                if (shader == null || atlas == null)
                {
                    shader = null;
                    ModAssets.Release(Resource, true);
                }
            }
            detailShader = shader;
            detailAtlas = atlas;
            return shader != null && atlas != null;
        }
    }
}
