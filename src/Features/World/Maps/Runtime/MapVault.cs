using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Maps.Runtime
{
    internal static class MapVault
    {
        [Serializable] private class VaultFile { public VaultInfo[] vaults = new VaultInfo[0]; }
        [Serializable] private class VaultInfo { public string name = ""; public float width = 60f, height = 45f; public float[] line = new float[0]; }

        public static void Attach(Transform root)
        {
            Transform vault = root != null ? root.Find("Vault") : null;
            if (vault == null) return;
            foreach (Transform part in vault.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
            foreach (MeshCollider wall in vault.GetComponentsInChildren<MeshCollider>(true)) wall.sharedMaterial = null;
            foreach (Renderer drawn in vault.GetComponentsInChildren<Renderer>(true)) drawn.shadowCastingMode = ShadowCastingMode.Off;
            MapCatalog.Log?.LogInfo("[Maps] vault attached: " + vault.childCount + " parts");
        }

        /// <summary>
        /// For a sim (a solo game never runs the server's position check): walks every vault centreline of the loaded
        /// map at mid-height, a point every 20 m, and does there what the server does to a client's aircraft: a linecast
        /// down to -51 m on the statics mask must hit, or the point counts as under terrain. It also sweeps a 5 m
        /// sphere at both walls, the crown and the floor; a point is blocked when it starts inside a collider or
        /// meets one more than 4 m before the tube's own surface.
        /// </summary>
        public static string Probe()
        {
            MapEntry entry = MapCatalog.Loaded();
            TextAsset text = entry != null && entry.Bundle != null ? entry.Bundle.LoadAsset<TextAsset>("vault") : null;
            VaultFile file = text != null ? JsonUtility.FromJson<VaultFile>(text.text) : null;
            if (file == null || file.vaults == null || file.vaults.Length == 0) return "vault probe: no vault on this map";
            int points = 0, under = 0, blocked = 0, mask = PhysicsLayers.StaticsMask;
            foreach (VaultInfo v in file.vaults)
                for (int k = 0; k + 2 < v.line.Length; k += 3)
                {
                    int before = Mathf.Max(k - 3, 0), after = Mathf.Min(k + 3, v.line.Length - 3);
                    Vector3 right = new Vector3(v.line[after + 2] - v.line[before + 2], 0f, v.line[before] - v.line[after]).normalized;
                    Vector3 at = new GlobalPosition(v.line[k], v.line[k + 1] + v.height * .5f, v.line[k + 2]).ToLocalPosition();
                    points++;
                    if (!Physics.Linecast(at, new GlobalPosition(v.line[k], -51f, v.line[k + 2]).ToLocalPosition(), mask)) under++;
                    float side = v.width * .5f - 9f, rise = v.height * .5f - 9f;   // free flight of a 5 m sphere, less the 4 m allowance
                    if (Physics.CheckSphere(at, 5f, mask, QueryTriggerInteraction.Ignore) ||
                        Physics.SphereCast(at, 5f, right, out _, side, mask, QueryTriggerInteraction.Ignore) ||
                        Physics.SphereCast(at, 5f, -right, out _, side, mask, QueryTriggerInteraction.Ignore) ||
                        Physics.SphereCast(at, 5f, Vector3.up, out _, rise, mask, QueryTriggerInteraction.Ignore) ||
                        Physics.SphereCast(at, 5f, Vector3.down, out _, rise, mask, QueryTriggerInteraction.Ignore)) blocked++;
                }
            return "vault probe: " + points + " points, " + under + " under terrain, " + blocked + " blocked";
        }
    }

    /// <summary>The sim hook for <see cref="MapVault.Probe"/> (a scenario's "call" op): logs the probe line and fails
    /// the call when a point is under terrain or blocked, or the map has no vault.</summary>
    public static class MapVaultProbe
    {
        public static Dictionary<string, object> Run(Dictionary<string, object> args)
        {
            string said = MapVault.Probe();
            MapCatalog.Log?.LogInfo("[Maps] " + said);
            return new Dictionary<string, object> { ["ok"] = said.EndsWith(" 0 under terrain, 0 blocked", StringComparison.Ordinal), ["probe"] = said };
        }
    }
}
