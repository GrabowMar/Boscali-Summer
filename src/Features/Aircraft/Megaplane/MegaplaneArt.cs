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
            ModAssets.UseGameShaders(art);
            return art;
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

        private static Material Material(string name)
        {
            Material material = Bundle == null ? null : Bundle.LoadAsset<Material>(name);
            if (material == null) throw new InvalidDataException("Missing aircraft material " + name);
            ModAssets.UseGameShader(material);
            return material;
        }
    }
}
