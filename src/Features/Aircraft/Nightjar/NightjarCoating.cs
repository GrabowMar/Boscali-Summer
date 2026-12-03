using System.IO;
using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    internal static class NightjarCoating
    {
        internal const string FinPaintMaterial = "Flight fin paint";
        // The baked atlas replaces the old multiplicative coat with actual
        // albedo at the primary airframe paint's linear reflectance.
        internal const float BakedBaseReflectance = .032f;

        internal static Texture2D Load(out bool exteriorAtlas, out bool bakedAlbedo)
        {
            Texture2D texture = Load("Coating", "Nightjar satin coating", TextureWrapMode.Repeat);
            bakedAlbedo = (texture.width == 4096 && texture.height == 2048)
                || (texture.width == 2048 && texture.height == 1024);
            exteriorAtlas = bakedAlbedo || (texture.width == 1536 && texture.height == 768);
            if (exteriorAtlas) texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }

        internal static Texture2D LoadFinPaint() => Load("FinPaint", "Nightjar fin paint", TextureWrapMode.Clamp);

        internal static Texture2D LoadFinNormal(Texture2D finPaint)
        {
            if (finPaint == null) return null;
            Texture2D texture = Load("FinNormal", "Nightjar fin normal", TextureWrapMode.Clamp, linear: true, required: false);
            if (texture == null || (texture.width == finPaint.width && texture.height == finPaint.height)) return texture;
            Object.Destroy(texture);
            return null;
        }

        internal static Texture2D LoadNormal(Texture2D coating)
        {
            Texture2D texture = Load("CoatingNormal", "Nightjar coating normal", TextureWrapMode.Clamp, linear: true, required: false);
            if (texture == null || (texture.width == coating.width && texture.height == coating.height)) return texture;
            Object.Destroy(texture);
            return null;
        }

        internal static Texture2D LoadHeatMask()
        {
            Texture2D texture = Load("HeatMask", "Nightjar heat mask", TextureWrapMode.Clamp, linear: true, required: false);
            if (texture == null || (texture.width == 768 && texture.height == 384)) return texture;
            Object.Destroy(texture);
            return null;
        }

        private static Texture2D Load(string resource, string name, TextureWrapMode wrapMode, bool linear = false, bool required = true)
        {
            using Stream bytes = typeof(NightjarCoating).Assembly.GetManifestResourceStream("BoscaliSummer.Nightjar." + resource);
            if (bytes == null)
            {
                if (!required) return null;
                throw new InvalidDataException("Missing texture resource " + resource + ".");
            }
            using var png = new MemoryStream();
            bytes.CopyTo(png);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear)
            {
                name = name,
                wrapMode = wrapMode,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            if (texture.LoadImage(png.ToArray(), true)) return texture;
            Object.Destroy(texture);
            if (!required) return null;
            throw new InvalidDataException("Unreadable texture resource " + resource + ".");
        }

        internal static Vector2 Project(Vector3 point, bool finPaint, bool exteriorAtlas)
        {
            if (finPaint) return new Vector2((point.z + 10.6f) / 5.2f, point.y / 2.1f);
            if (exteriorAtlas) return new Vector2((point.z + 10.8f) / 21.6f, (point.x + 6.5f) / 13f);
            return new Vector2(.30f * point.x + .22f * point.y, .054f * point.x + .30f * point.z + .11f * point.y);
        }

        internal static bool UsesCoating(string name) => name is "Blue titanium" or "Graphite" or "Ceramic"
            or "Nozzle cheeks" or "Warm nozzle liner" or "Burnished ramp" or "Oxide ramp strips" or "Nozzle trailing edge";

        internal static bool UsesHeat(string name) => UsesCoating(name) || name == "Thermal RCC";

        internal static void Apply(Material material, Texture2D texture, float gloss)
        {
            material.mainTexture = texture;
            material.SetFloat("_SmoothnessTextureChannel", 1f);
            material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", gloss);
        }

        internal static bool ApplyNormal(Material material, string name, Texture2D texture)
        {
            if (texture == null || name is not ("Blue titanium" or "Graphite" or "Ceramic") || !material.HasProperty("_BumpMap")) return false;
            material.SetTexture("_BumpMap", texture);
            if (material.HasProperty("_BumpScale")) material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
            return true;
        }

        internal static bool ApplyFinNormal(Material material, Texture2D texture)
        {
            if (texture == null || !material.HasProperty("_BumpMap")) return false;
            material.SetTexture("_BumpMap", texture);
            if (material.HasProperty("_BumpScale")) material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
            return true;
        }
    }
}
