using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
    internal static class HellMeshes
    {
        private const string Bundle = "BoscaliSummer.Spooktober.hell-meshes.bundle";
        private static readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>(StringComparer.Ordinal);

        internal static Mesh Mesh(string key)
        {
            if (key == null) return null;
            if (!meshes.TryGetValue(key, out Mesh mesh))
            {
                AssetBundle bundle = ModAssets.Bundle(Bundle, 24 * 1024 * 1024);
                meshes[key] = mesh = bundle == null ? null : bundle.LoadAsset<Mesh>(key);
            }
            return mesh;
        }

        internal static void Release()
        {
            meshes.Clear();
            ModAssets.Release(Bundle, true);
        }
    }
}
