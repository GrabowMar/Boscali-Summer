using System;
using UnityEngine;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Features.Trenches.Domain;

namespace BoscaliSummer.Features.Trenches.Visuals
{
    internal static class TrenchKitAssets
    {
        public const int LodCount = 3;
        private const string BundleName = "BoscaliSummer.Trenches.trenches.bundle";
        private const int MaxBundleBytes = 32 << 20;

        private static readonly Mesh[,] meshes = new Mesh[TrenchCurveSegmenter.KindCount, LodCount];
        private static readonly Material[,][] materials = new Material[TrenchCurveSegmenter.KindCount, LodCount][];
        private static readonly bool[,][] isEarth = new bool[TrenchCurveSegmenter.KindCount, LodCount][];

        private static bool loadAttempted;
        private static bool loaded;

        public static bool Ready => loaded;

        public static void ResetForScene()
        {
            Array.Clear(meshes, 0, meshes.Length);
            Array.Clear(materials, 0, materials.Length);
            Array.Clear(isEarth, 0, isEarth.Length);
            loadAttempted = false;
            loaded = false;
        }

        public static bool EnsureLoaded()
        {
            if (loaded) return true;
            if (loadAttempted) return false;
            loadAttempted = true;

            AssetBundle bundle = ModAssets.Bundle(BundleName, MaxBundleBytes);
            if (bundle == null)
            {
                Debug.LogWarning("[Trenches] Asset bundle '" + BundleName + "' missing; trench visuals inactive.");
                return false;
            }

            int loadedPrefabs = 0;
            for (int k = 0; k < TrenchCurveSegmenter.KindCount; k++)
            {
                string kindName = TrenchCurveSegmenter.AssetNameFor((TrenchSegmentKind)k);
                for (int lod = 0; lod < LodCount; lod++)
                {
                    string assetName = "TrenchSeg_" + kindName + "_LOD" + lod;
                    GameObject prefab = bundle.LoadAsset<GameObject>(assetName);
                    if (prefab == null)
                    {
                        Debug.LogWarning("[Trenches] Missing bundle prefab: " + assetName);
                        continue;
                    }

                    ModAssets.UseGameShaders(prefab);
                    MeshFilter filter = prefab.GetComponent<MeshFilter>();
                    MeshRenderer renderer = prefab.GetComponent<MeshRenderer>();
                    if (filter == null || renderer == null || filter.sharedMesh == null) continue;

                    Material[] mats = renderer.sharedMaterials;
                    if (mats == null || mats.Length == 0) continue;

                    var earthFlags = new bool[mats.Length];
                    for (int m = 0; m < mats.Length; m++)
                    {
                        Material mat = mats[m];
                        if (mat == null) continue;
                        mat.enableInstancing = true;
                        earthFlags[m] = mat.name != null && mat.name.StartsWith("TrenchEarth", StringComparison.Ordinal);
                    }

                    meshes[k, lod] = filter.sharedMesh;
                    materials[k, lod] = mats;
                    isEarth[k, lod] = earthFlags;
                    loadedPrefabs++;
                }
            }

            loaded = loadedPrefabs == TrenchCurveSegmenter.KindCount * LodCount;
            if (!loaded)
                Debug.LogWarning($"[Trenches] Loaded {loadedPrefabs}/{TrenchCurveSegmenter.KindCount * LodCount} trench segment prefabs.");
            return loaded;
        }

        public static bool TryGet(TrenchSegmentKind kind, int lod, out Mesh mesh, out Material[] mats, out bool[] earthSubmeshes)
        {
            int k = (int)kind;
            if (!loaded || k < 0 || k >= TrenchCurveSegmenter.KindCount || lod < 0 || lod >= LodCount)
            {
                mesh = null;
                mats = null;
                earthSubmeshes = null;
                return false;
            }
            mesh = meshes[k, lod];
            mats = materials[k, lod];
            earthSubmeshes = isEarth[k, lod];
            return mesh != null && mats != null && earthSubmeshes != null;
        }
    }
}
