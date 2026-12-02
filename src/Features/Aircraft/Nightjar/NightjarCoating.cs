using System.IO;
using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    internal static class NightjarCoating
    {
        internal static Texture2D Load()
        {
            using Stream bytes = typeof(NightjarCoating).Assembly.GetManifestResourceStream("BoscaliSummer.Nightjar.Coating");
            if (bytes == null) throw new InvalidDataException("Missing Nightjar coating.");
            using var png = new MemoryStream();
            bytes.CopyTo(png);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, false)
            {
                name = "Nightjar satin coating",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            if (texture.LoadImage(png.ToArray(), true)) return texture;
            Object.Destroy(texture);
            throw new InvalidDataException("Unreadable Nightjar coating.");
        }

        internal static Vector2 Project(Vector3 point) =>
            new Vector2(.30f * point.x + .22f * point.y, .054f * point.x + .30f * point.z + .11f * point.y);

        internal static void Apply(Material material, string name, Texture2D texture, float gloss)
        {
            if (name != "Blue titanium" && name != "Graphite" && name != "Ceramic") return;
            material.mainTexture = texture;
            material.SetFloat("_SmoothnessTextureChannel", 1f);
            material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", gloss);
        }
    }
}
