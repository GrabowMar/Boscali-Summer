using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

internal static class ModularBaseLibrary
{
    private const int MaxAssetBytes = 64 * 1024 * 1024;
    private static ModularBaseSoGraph graph;
    private static readonly Dictionary<string, GameObject> TilePrefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    private static readonly HashSet<string> MissingTiles = new HashSet<string>(StringComparer.Ordinal);
    private static Material debrisFallbackMat;
    private static bool ownsDebrisMat;

    public static ModularBaseSoGraph Graph => graph ?? (graph = ModularBaseSoGraph.CreateDefault());
    public static ModularBaseRuntimeSetSO RuntimeSet => Graph.RuntimeSet;

    public static GameObject TilePrefabOf(string assetKey)
    {
        if (string.IsNullOrEmpty(assetKey)) return null;
        if (TilePrefabs.TryGetValue(assetKey, out GameObject cached) && cached != null)
            return cached;
        if (MissingTiles.Contains(assetKey)) return null;

        AssetBundle bundle = AssetStore.Bundle(ModularBaseCatalogDomain.BundleAsset, MaxAssetBytes);
        string prefabName = "MBTile_" + assetKey;
        GameObject loaded = bundle != null ? bundle.LoadAsset<GameObject>(prefabName) : null;
        if (loaded != null)
        {
            AssetStore.UseGameShaders(loaded);
            TilePrefabs[assetKey] = loaded;
            return loaded;
        }

        MissingTiles.Add(assetKey);
        ModLog.WarnOnce("ModularBase.MissingTile." + assetKey,
            "[ModularBases] Missing tile prefab " + prefabName + " in " + ModularBaseCatalogDomain.BundleAsset);
        return null;
    }

    public static Material DebrisMaterial()
    {
        if (debrisFallbackMat != null) return debrisFallbackMat;
        AssetBundle bundle = AssetStore.Bundle(ModularBaseCatalogDomain.BundleAsset, MaxAssetBytes);
        Material loaded = bundle != null ? bundle.LoadAsset<Material>("MB_CharredRuin") : null;
        if (loaded != null)
        {
            AssetStore.UseGameShader(loaded);
            debrisFallbackMat = loaded;
            ownsDebrisMat = false;
            return loaded;
        }
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) return null;
        var fallback = new Material(shader)
        {
            name = "MB_DebrisFallback",
            hideFlags = HideFlags.DontUnloadUnusedAsset,
        };
        fallback.SetColor(ShaderIds.BaseColor, new Color(0.24f, 0.22f, 0.20f, 1f));
        debrisFallbackMat = fallback;
        ownsDebrisMat = true;
        return fallback;
    }

    public static void ResetForScene()
    {
        if (graph != null && graph.RuntimeSet != null)
            graph.RuntimeSet.Clear();
    }

    public static void DisposeAll()
    {
        if (graph != null)
        {
            graph.Dispose();
            graph = null;
        }
        TilePrefabs.Clear();
        MissingTiles.Clear();
        if (ownsDebrisMat && debrisFallbackMat != null)
            UnityEngine.Object.Destroy(debrisFallbackMat);
        debrisFallbackMat = null;
        ownsDebrisMat = false;
    }
}
