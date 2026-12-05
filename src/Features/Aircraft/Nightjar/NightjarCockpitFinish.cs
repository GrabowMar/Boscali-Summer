using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Nightjar
{
    // One library belongs to the inactive template. Aircraft instances share the meshes,
    // mip chains and materials until the aircraft catalogue releases that template.
    internal sealed class NightjarCockpitFinish
    {
        private readonly Dictionary<string, Texture2D> maps = new Dictionary<string, Texture2D>();

        internal void Apply(Material material, string label, float smoothness)
        {
            if (label == "Engraved faceplate")
            {
                material.color = Color.white;
                material.mainTexture = Map("faceplates");
                material.SetFloat("_Metallic", .08f);
                // This atlas contains the original face colors; its alpha stores the
                // absolute smoothness of powder coat, screen-printed infill and alloy.
                material.SetFloat("_SmoothnessTextureChannel", 1f);
                material.SetFloat(material.HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", .45f);
                if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", .45f);
                material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
                Texture2D emit = Map("faceplates-emit", optional: true);
                if (emit != null)
                {
                    material.SetTexture("_EmissionMap", emit);
                    material.SetColor("_EmissionColor", Color.white * .18f);
                    material.EnableKeyword("_EMISSION");
                }
                return;
            }
            if (label == "Pressure glazing")
            {
                material.SetOverrideTag("RenderType", "Transparent");
                material.renderQueue = (int)RenderQueue.Transparent;
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Mode", 2f);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.SetFloat("_Cull", (float)CullMode.Off);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.EnableKeyword("_ALPHABLEND_ON");
                material.SetShaderPassEnabled("ShadowCaster", false);
                material.SetShaderPassEnabled("DepthOnly", false);
                material.SetShaderPassEnabled("DepthNormals", false);
                material.color = Color.white;
                material.mainTexture = Map("glazing");
                material.SetFloat(material.HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", .58f);
                return;
            }
            string family = label switch
            {
                "Pressure blue" or "Canopy liner" or "Satin graphite" or "Cap carbon" or "Milled graphite" or "BDF blue" or "Hazard yellow" or "O2 olive" => "coat",
                "Dark alloy" or "Titanium" or "Sill titanium" or "Lined edge" or "Muted brass" => "metal",
                "Glare felt" or "Seal rubber" => "rubber",
                "Seat fabric" or "Harness weave" or "Seat olive webbing" => "weave",
                "Seat hide" => "hide",
                _ => null
            };
            if (family == null) return;
            // These are pigmented or machined surfaces. Keep them on the same
            // opaque, depth-writing shader path in both the cockpit and world camera.
            material.SetOverrideTag("RenderType", "Opaque");
            material.renderQueue = (int)RenderQueue.Geometry;
            material.SetFloat("_Surface", 0f);
            material.SetFloat("_ZWrite", 1f);
            material.SetFloat("_SrcBlend", (float)BlendMode.One);
            material.SetFloat("_DstBlend", (float)BlendMode.Zero);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.DisableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.black);
            material.mainTexture = Map(family);
            material.SetFloat("_SmoothnessTextureChannel", 1f);
            material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            material.SetFloat(material.HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", smoothness);
            if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", smoothness);
            material.SetTexture("_BumpMap", Map(family + "-normal"));
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
        }

        private Texture2D Map(string name, bool optional = false)
        {
            if (maps.TryGetValue(name, out Texture2D existing)) return existing;
            string file = "BoscaliSummer.Nightjar.nightjar-deck-" + name + ".png";
            using Stream bytes = typeof(NightjarCockpitFinish).Assembly.GetManifestResourceStream(file);
            if (bytes == null)
            {
                if (optional) return null;
                throw new InvalidDataException("Missing Nightjar cockpit map " + name);
            }
            using var png = new MemoryStream();
            bytes.CopyTo(png);
            bool normal = name.EndsWith("-normal", StringComparison.Ordinal);
            var map = new Texture2D(2, 2, TextureFormat.RGBA32, true, normal)
            {
                name = "Nightjar deck " + name,
                wrapMode = name == "glazing" || name.StartsWith("faceplates", StringComparison.Ordinal) ? TextureWrapMode.Clamp : TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            if (!map.LoadImage(png.ToArray(), true))
            {
                Object.Destroy(map);
                throw new InvalidDataException("Unreadable Nightjar cockpit map " + name);
            }
            maps.Add(name, map);
            return map;
        }

        internal void Release()
        {
            foreach (Texture2D texture in maps.Values) Object.Destroy(texture);
            maps.Clear();
        }
    }
}
