using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Maps.Runtime
{
    internal static class MapVault
    {
        public static void Attach(Transform root)
        {
            Transform vault = root != null ? root.Find("Vault") : null;
            if (vault == null) return;
            foreach (Transform part in vault.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
            foreach (MeshCollider wall in vault.GetComponentsInChildren<MeshCollider>(true)) wall.sharedMaterial = null;
            foreach (Renderer drawn in vault.GetComponentsInChildren<Renderer>(true)) drawn.shadowCastingMode = ShadowCastingMode.Off;
            MapCatalog.Log?.LogInfo("[Maps] vault attached: " + vault.childCount + " parts");
        }
    }
}
