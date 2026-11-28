using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplaneLod
    {
        private sealed class Levels
        {
            internal readonly List<Renderer> Near = new List<Renderer>();
            internal readonly List<Renderer> Far = new List<Renderer>();
        }

        internal static void Install(Dictionary<string, Transform> nodes)
        {
            var islands = new Dictionary<AeroPart, Levels>();
            var originals = new Dictionary<string, Levels>();
            foreach (KeyValuePair<string, Transform> node in nodes)
            {
                if (!node.Value.TryGetComponent(out MeshRenderer renderer)) continue;
                if (MegaplaneLights.IsFixture(node.Key) || node.Key.StartsWith("LiftGlow_")) continue;
                AeroPart owner = node.Value.GetComponentInParent<AeroPart>(true);
                if (owner == null) continue;
                if (!islands.TryGetValue(owner, out Levels levels)) islands.Add(owner, levels = new Levels());
                levels.Near.Add(renderer);
                originals.Add(node.Key, levels);
            }
            foreach (Transform lod in MegaplaneArt.Prefab("GrozaLOD").transform)
            {
                string name = lod.name.Substring("GrozaLOD_".Length);
                if (!originals.TryGetValue(name, out Levels levels)) throw new InvalidDataException("Unowned Groza distant mesh " + name);
                Transform pivot = nodes[name];
                GameObject go = Object.Instantiate(lod.gameObject, pivot, false);
                go.name = lod.name;
                go.layer = pivot.gameObject.layer;
                levels.Far.Add(go.GetComponent<MeshRenderer>());
            }
            if (originals.TryGetValue("Fuselage_Cockpit", out Levels cockpit)) MegaplaneDeckMesh.Batch(nodes, cockpit.Near);
            foreach (KeyValuePair<AeroPart, Levels> island in islands)
            {
                Transform pivot = island.Key.transform;
                var group = pivot.gameObject.AddComponent<LODGroup>();
                var levels = island.Value;
                group.SetLODs(new[] { new LOD(.30f, levels.Near.ToArray()), new LOD(.0001f, levels.Far.ToArray()) });
                group.RecalculateBounds();
                group.size = 342f;
            }
        }
    }
}
