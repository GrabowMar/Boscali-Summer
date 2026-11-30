using System;
using BoscaliSummer.Core.Util;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Skylark
{
    // The pack's upper-wing panels carry rivet rows, seams and patchy per-panel tones. The pack has no authoring source to rebake,
    // so the two wing islands (bottom-left corner of the skin atlas) are pasted over a copy of each map once, when the template is
    // built. The patch images come from Assets/wing_patch.py.
    internal static class SkylarkWingSkin
    {
        private const float RegionU = 800f / 4096f, RegionV = 836f / 4096f;

        internal static Texture Patch(Texture source, string map, bool linear)
        {
            if (GameManager.IsHeadless || source == null) return source;
            Texture2D patch = Load("BoscaliSummer.Skylark.Wing" + map + ".png", linear);
            Texture2D mask = Load("BoscaliSummer.Skylark.WingMask.png", true);
            RenderTexture previous = RenderTexture.active;
            RenderTexture copy = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32,
                linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            Texture2D result = null;
            try
            {
                if (patch == null || mask == null) return source;
                Graphics.Blit(source, copy);
                RenderTexture.active = copy;
                result = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true, linear)
                {
                    name = source.name + "_Wing", hideFlags = HideFlags.DontUnloadUnusedAsset,
                    wrapMode = source.wrapMode, filterMode = FilterMode.Trilinear, anisoLevel = Mathf.Max(1, source.anisoLevel)
                };
                result.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
                int width = Mathf.CeilToInt(source.width * RegionU), height = Mathf.CeilToInt(source.height * RegionV);
                Color32[] pixels = result.GetPixels32();
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        float u = (x + .5f) / width, v = (y + .5f) / height;
                        float amount = mask.GetPixelBilinear(u, v).r;
                        if (amount <= 0f) continue;
                        int i = y * source.width + x;
                        pixels[i] = Color32.Lerp(pixels[i], patch.GetPixelBilinear(u, v), amount);
                    }
                result.SetPixels32(pixels);
                result.Apply(true);
                result.Compress(true);
                result.Apply(false, true);
                return result;
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Skylark] wing skin patch for " + map + " skipped: " + error.Message);
                if (result != null) Object.Destroy(result);
                return source;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(copy);
                if (patch != null) Object.Destroy(patch);
                if (mask != null) Object.Destroy(mask);
            }
        }

        private static Texture2D Load(string resource, bool linear)
        {
            byte[] png = EmbeddedResources.ReadAll(typeof(SkylarkWingSkin).Assembly, resource, 1024 * 1024);
            if (png == null) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear) { wrapMode = TextureWrapMode.Clamp };
            if (texture.LoadImage(png, false)) return texture;
            Object.Destroy(texture);
            return null;
        }
    }
}
