using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.World.Domain;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>What hangs over a map with its own sky (map.json <c>aloft</c>): a bundle of its own beside the map's. The prefab "Aloft" stands in its
/// place already; what flies into its children "Gas" and "Veils" goes through. Its plants are drawn as the game draws trees (MapGround.Forests).</summary>
internal static class MapAloft
{
    /// <summary>The map's aloft bundle, or null for a map without one.</summary>
    public static AssetBundle Bundle(string mapId) => AssetStore.Bundle(MapCatalog.Prefix + mapId + ".aloft.bundle", 192 * 1024 * 1024);

    public static void Attach(Transform root, MapManifest manifest)
    {
        if (manifest.aloft == null) return;
        AssetBundle bundle = Bundle(manifest.id);
        GameObject prefab = bundle != null ? bundle.LoadAsset<GameObject>("Aloft") : null;
        if (prefab == null)
        {
            MapCatalog.Log?.LogWarning("[Maps] " + manifest.id + ": no loadable 'Aloft' in its aloft bundle; nothing hangs over the map on this peer.");
            return;
        }
        GameObject aloft = Object.Instantiate(prefab, root, false);
        aloft.name = "Aloft";
        foreach (Transform part in aloft.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
        foreach (Transform child in aloft.transform)
        {
            if (child.name != "Gas" && child.name != "Veils") continue;
            foreach (Transform part in child.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = 0;
            foreach (Collider collider in child.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (Renderer renderer in child.GetComponentsInChildren<Renderer>(true)) renderer.shadowCastingMode = ShadowCastingMode.Off;
        }
        MapCatalog.Log?.LogInfo("[Maps] aloft attached: " + aloft.transform.childCount + " parts");
    }
}
