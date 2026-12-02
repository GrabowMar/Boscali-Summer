using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        private static readonly string[] InteriorPrefixes =
        {
            "FlightDeck_", "GrozaDeck", "Hold_", "Int_", "FighterBay_", "Detail_FighterBay_", "Detail_Bay_",
            "Detail_ForeBay_", "Detail_HullServiceBay_", "GearWell_", "Trapeze", "CoolantPack_", "ReactorHull_",
            "CruiseRack_", "Railgun_Power_", "Railgun_Magazine"
        };

        private static bool Inside(string name) => name == "ReactorCore" || name == "Detail_ReactorWell" ||
            InteriorPrefixes.Any(prefix => name.StartsWith(prefix, System.StringComparison.Ordinal));

        internal static void FitCargoBerth(Transform berth, GameObject mount)
        {
            berth.TryGetComponent(out LODGroup group);
            if (mount == null)
            {
                if (group != null) group.SetLODs(System.Array.Empty<LOD>());
                return;
            }
            AeroPart owner = berth.GetComponentInParent<AeroPart>(true);
            Transform room = owner != null ? owner.transform.Find("GrozaInteriorLOD") : null;
            if (room == null || !room.TryGetComponent(out LODGroup roomLod)) return;
            var models = new HashSet<Renderer>(mount.GetComponentsInChildren<Renderer>(true));
            if (group == null) group = berth.gameObject.AddComponent<LODGroup>();
            // Some stock cargo mounts include lower-detail duplicates. Only the
            // mounted instance is in this hierarchy; release spawns a fresh unit.
            foreach (LODGroup donor in mount.GetComponentsInChildren<LODGroup>(true))
            {
                LOD[] levels = donor.GetLODs();
                if (levels.Length == 0) continue;
                donor.enabled = false;
                foreach (Renderer low in levels.Skip(1).SelectMany(l => l.renderers).Except(levels[0].renderers))
                    if (low != null)
                    {
                        low.forceRenderingOff = true;
                        models.Remove(low);
                    }
            }
            float threshold = roomLod.GetLODs()[0].screenRelativeTransitionHeight;
            group.SetLODs(new[] { new LOD(threshold, models.ToArray()) });
            group.localReferencePoint = berth.InverseTransformPoint(room.TransformPoint(roomLod.localReferencePoint));
            group.size = roomLod.size * room.lossyScale.x / berth.lossyScale.x;
        }

        internal static void Install(Dictionary<string, Transform> nodes, List<Renderer> cockpitFittings)
        {
            var islands = new Dictionary<AeroPart, Levels>();
            var originals = new Dictionary<string, Levels>();
            foreach (KeyValuePair<string, Transform> node in nodes)
            {
                if (!node.Value.TryGetComponent(out MeshRenderer renderer)) continue;
                if (MegaplaneLights.IsFixture(node.Key) || node.Key.StartsWith("LiftGlow_", System.StringComparison.Ordinal)) continue;
                AeroPart owner = node.Value.GetComponentInParent<AeroPart>(true);
                if (owner == null) continue;
                if (!islands.TryGetValue(owner, out Levels levels)) islands.Add(owner, levels = new Levels());
                // Exclude Glass_Canopy from LOD0 so LODGroup does not overwrite Aircraft.SetCockpitRenderers in cockpit view,
                // while still keeping it in originals so GrozaLOD_Glass_Canopy mounts on LOD1.
                if (node.Key != "Glass_Canopy") levels.Near.Add(renderer);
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
            if (originals.TryGetValue("Fuselage_Cockpit", out Levels cockpit))
            {
                MegaplaneDeckMesh.Batch(nodes, cockpit.Near);
                cockpit.Near.AddRange(cockpitFittings);
            }
            foreach (KeyValuePair<AeroPart, Levels> island in islands)
            {
                Transform pivot = island.Key.transform;
                var group = pivot.gameObject.AddComponent<LODGroup>();
                var levels = island.Value;
                Renderer[] interior = levels.Near.Where(r => Inside(r.name) || cockpitFittings.Contains(r)).ToArray();
                group.SetLODs(new[] { new LOD(.065f, levels.Near.Except(interior).ToArray()), new LOD(.0001f, levels.Far.ToArray()) });
                group.RecalculateBounds();
                group.size = 342f;
                if (interior.Length == 0) continue;

                // Share the shell's reference point so a distant camera always culls the room first.
                var room = new GameObject("GrozaInteriorLOD").AddComponent<LODGroup>();
                room.transform.SetParent(pivot, false);
                room.SetLODs(new[] { new LOD(.25f, interior) });
                room.localReferencePoint = group.localReferencePoint;
                room.size = 130f;
            }
        }
    }
}
