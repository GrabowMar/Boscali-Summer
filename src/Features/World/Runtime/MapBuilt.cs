using BoscaliSummer.Core.Effects;
using UnityEngine;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>A map's big structures (Kaizen's tower, gates, quays and wall): a bundle of their own beside the map's, the prefab "Built", already in its place. One
/// mesh a square of the map, all in one material; what is small stands in meshes of its own that are gone some way off.</summary>
internal static class MapBuilt
{
    public static void Attach(Transform root, string mapId)
    {
        AssetBundle bundle = AssetStore.Bundle(MapCatalog.Prefix + mapId + ".built.bundle", 96 * 1024 * 1024);
        GameObject prefab = bundle != null ? bundle.LoadAsset<GameObject>("Built") : null;
        if (prefab == null) return;
        GameObject built = Object.Instantiate(prefab, root, false);
        built.name = "Built";
        foreach (Transform part in built.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
        built.AddComponent<MapMoves>();
        MapCatalog.Log?.LogInfo("[Maps] structures attached: " + built.transform.childCount + " parts");
    }
}
