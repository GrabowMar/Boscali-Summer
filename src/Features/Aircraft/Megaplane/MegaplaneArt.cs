using System.IO;
using UnityEngine;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplaneArt
    {
        internal static Transform Build(Transform parent) => Instance(parent, "BS_Megaplane");
        internal static Transform BuildWreck(Transform parent) => Instance(parent, "BS_Megaplane_Wreck");

        private static AssetBundle Bundle => ModAssets.Bundle("BoscaliSummer.Megaplane.megaplane.bundle", 128 * 1024 * 1024);

        internal static GameObject Prefab(string name)
        {
            GameObject art = Bundle == null ? null : Bundle.LoadAsset<GameObject>(name);
            if (art == null) throw new InvalidDataException("Missing aircraft artwork " + name);
            foreach (Renderer r in art.GetComponentsInChildren<Renderer>(true))
                foreach (Material m in r.sharedMaterials) Rebind(m);
            return art;
        }

        // The game ships no URP/Unlit and the bundled copy has no variants: screens fall back like the runtime palette did.
        private static void Rebind(Material m)
        {
            if (m != null && m.shader != null && m.shader.name == "Universal Render Pipeline/Unlit")
            {
                Shader native = Shader.Find(m.shader.name);
                if (native == null || native == m.shader) native = Shader.Find("Unlit/Texture");
                if (native == null)
                {   // the game ships neither: an emissive URP/Lit screen with no albedo, specular or sky reflection
                    native = Shader.Find("Universal Render Pipeline/Lit");
                    if (native == null) return;
                    Texture screen = m.GetTexture("_BaseMap");
                    m.shader = native;
                    m.SetColor("_BaseColor", Color.black);
                    m.SetFloat("_Smoothness", 0f);
                    m.SetFloat("_Metallic", 0f);
                    m.SetFloat("_SpecularHighlights", 0f);
                    m.SetFloat("_EnvironmentReflections", 0f);
                    m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                    m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    m.SetTexture("_EmissionMap", screen);
                    m.SetColor("_EmissionColor", Color.white);
                    m.EnableKeyword("_EMISSION");
                    return;
                }
                m.shader = native;
                return;
            }
            ModAssets.UseGameShader(m);
            if (m != null && m.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON"))
            {   // the editor's URP setup made glass premultiplied; the runtime palette blended plain SrcAlpha
                m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            }
        }

        internal static Mesh Mesh(string name) => Bundle == null ? null : Bundle.LoadAsset<Mesh>(name);

        private static Transform Instance(Transform parent, string name)
        {
            GameObject copy = Object.Instantiate(Prefab(name), parent, false);
            copy.name = name;
            return copy.transform;
        }

        internal static Material DamageMarks() => Material("BS_Megaplane_DamageMarks");
        internal static Material SystemsDisplay() => Material("BS_Megaplane_Systems");

        internal static Material TryMaterial(string name)
        {
            Material material = Bundle == null ? null : Bundle.LoadAsset<Material>(name);
            if (material == null) return null;
            Rebind(material);
            return material;
        }

        private static Material Material(string name)
        {
            Material material = Bundle == null ? null : Bundle.LoadAsset<Material>(name);
            if (material == null) throw new InvalidDataException("Missing aircraft material " + name);
            Rebind(material);
            return material;
        }
    }
}
