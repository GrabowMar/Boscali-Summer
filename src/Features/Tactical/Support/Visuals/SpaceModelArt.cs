using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Visuals
{
    /// <summary>Loads, caches, and instantiates baked 3D launchpad, satellite, rocket, ASAT, and rod prefabs from space-models.bundle.</summary>
    internal static class SpaceModelArt
    {
        private const string BundleName = "BoscaliSummer.Support.space-models.bundle";
        private const int MaxBundleBytes = 32 << 20;

        private static readonly string[] AssetNames =
        {
            "Pad_Tier1", "Pad_Tier2", "Pad_Tier3",
            "Sat_Optical", "Sat_Radar", "Sat_Kinetic",
            "Asat_Ground", "Slv_Orbital", "Asat_Air",
            "Rod_Penetrator", "Rod_CraterSpike"
        };

        private static readonly Dictionary<string, GameObject> prefabs = new(StringComparer.Ordinal);
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static bool loaded;
        private static bool bundleLogged;

        internal static string SatPrefab(BirdKind kind) => kind switch
        {
            BirdKind.Optical => "Sat_Optical",
            BirdKind.Radar => "Sat_Radar",
            _ => "Sat_Kinetic"
        };

        internal static string PadPrefab(int tier) => Mathf.Clamp(tier, 1, SpaceProgression.MaxPadTier) switch
        {
            1 => "Pad_Tier1",
            2 => "Pad_Tier2",
            _ => "Pad_Tier3"
        };

        internal static GameObject Prefab(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (prefabs.TryGetValue(name, out GameObject cached)) return cached;
            if (!loaded)
            {
                loaded = true;
                AssetBundle bundle = ModAssets.Bundle(BundleName, MaxBundleBytes);
                if (bundle != null)
                {
                    foreach (string assetName in AssetNames)
                    {
                        GameObject loadedGo = bundle.LoadAsset<GameObject>(assetName);
                        if (loadedGo != null)
                        {
                            ModAssets.UseGameShaders(loadedGo);
                            ApplyEmissiveMaterials(loadedGo);
                            prefabs[assetName] = loadedGo;
                        }
                    }
                    if (!bundleLogged)
                    {
                        bundleLogged = true;
                        Debug.Log("[SpaceModelArt] Loaded " + prefabs.Count + " prefabs from " + BundleName);
                    }
                }
            }
            prefabs.TryGetValue(name, out GameObject found);
            return found;
        }

        internal static GameObject Spawn(string prefabName, Transform parent, string instanceName = null, bool stripColliders = true)
        {
            GameObject src = Prefab(prefabName);
            if (src == null) return null;
            GameObject go = parent != null
                ? UnityEngine.Object.Instantiate(src, parent, false)
                : UnityEngine.Object.Instantiate(src);
            go.name = string.IsNullOrEmpty(instanceName) ? prefabName : instanceName;
            if (stripColliders)
                foreach (Collider col in go.GetComponentsInChildren<Collider>(true))
                    UnityEngine.Object.Destroy(col);
            ModAssets.UseGameShaders(go);
            ApplyEmissiveMaterials(go);
            return go;
        }

        private static void ApplyEmissiveMaterials(GameObject root)
        {
            if (root == null) return;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || !m.name.StartsWith("Space_PlasmaCore", StringComparison.Ordinal)) continue;
                    m.EnableKeyword("_EMISSION");
                    if (m.HasProperty(EmissionColorId)) m.SetColor(EmissionColorId, new Color(2.8f, 1.35f, 0.38f, 1f));
                }
            }
        }
    }
}
