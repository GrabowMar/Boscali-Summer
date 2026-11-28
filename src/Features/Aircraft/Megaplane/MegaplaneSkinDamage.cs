using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplaneSkinDamage
    {
        private static readonly string[] Groups = {
            "Fuselage_Center","Fuselage_Forward","Fuselage_Cockpit","Fuselage_Aft","Fuselage_TailCone","Fuselage_Hump",
            "Wing_Root_L","Wing_Inner_L","Wing_Mid_L","Wing_Outer_L","Wing_Tip_L",
            "Wing_Root_R","Wing_Inner_R","Wing_Mid_R","Wing_Outer_R","Wing_Tip_R",
            "Boom_L","Boom_R","Fin_L","Fin_R","Tailplane",
            "Pod_L1","Pod_L2","Pod_L3","Pod_L4","Pod_R1","Pod_R2","Pod_R3","Pod_R4",
            "NoseAssist_L","NoseAssist_R","Flap_Inner_L","Flap_Inner_R","Flap_Outer_L","Flap_Outer_R",
            "Aileron_L","Aileron_R","Rudder_L","Rudder_R","Strongback_L","Strongback_R","HullPlate_L","HullPlate_R",
            "ForeCheek_L","ForeCheek_R","BridgeCrown","NoseChin"
        };

        internal static int Stage(float hp) => hp <= 55f ? 2 : hp < 99.99f ? 1 : 0;

        internal sealed class Live
        {
            private readonly Transform art;
            private readonly AeroPart owner;
            private readonly Renderer[] near = new Renderer[2], far = new Renderer[2];
            private LODGroup group;
            private int previous;

            internal Live(Transform art, AeroPart owner)
            {
                this.art = art;
                this.owner = owner;
                owner.onApplyDamage += e => Apply(Stage(e.hitPoints));
                Sync();
            }

            internal void Sync()
            {
                if (owner != null) Apply(Stage(owner.hitPoints));
            }

            private void Apply(int stage)
            {
                if (stage == previous || art == null) return;
                previous = stage;
                if (group == null)
                {
                    var holder = new GameObject("GrozaSurfaceDamage") { layer = art.gameObject.layer };
                    holder.transform.SetParent(art, false);
                    group = holder.AddComponent<LODGroup>();
                }
                if (stage == 0)
                {
                    group.gameObject.SetActive(false);
                    return;
                }
                group.gameObject.SetActive(true);
                var close = new List<Renderer>(2);
                var distant = new List<Renderer>(2);
                for (int i = 0; i < 2; i++)
                {
                    bool active = i < stage;
                    if (active && near[i] == null && far[i] == null)
                    {
                        string key = art.name + "_" + (i + 1);
                        near[i] = Attach(group.transform, key, key, "Near");
                        far[i] = Attach(group.transform, key, key, "Far");
                    }
                    if (near[i] != null)
                    {
                        near[i].gameObject.SetActive(active);
                        if (active) close.Add(near[i]);
                    }
                    if (far[i] != null)
                    {
                        far[i].gameObject.SetActive(active);
                        if (active) distant.Add(far[i]);
                    }
                }
                group.SetLODs(new[] { new LOD(.30f, close.ToArray()), new LOD(.0001f, distant.ToArray()) });
                var native = owner.GetComponent<LODGroup>();
                group.size = native == null ? 342f : native.size;
                group.localReferencePoint = native == null ? Vector3.zero :
                    group.transform.InverseTransformPoint(native.transform.TransformPoint(native.localReferencePoint));
            }
        }

        internal static List<Live> Bind(GameObject airframe)
        {
            var result = new List<Live>();
            foreach (MeshFilter skin in airframe.GetComponentsInChildren<MeshFilter>(true))
            {
                if (Array.IndexOf(Groups, skin.name) < 0) continue;
                var owner = skin.GetComponentInParent<AeroPart>(true);
                if (owner != null) result.Add(new Live(skin.transform, owner));
            }
            return result;
        }

        private static Renderer Attach(Transform parent, string key, string label, string level)
        {
            Mesh mesh = MegaplaneArt.Mesh("GrozaDamageMesh_" + key + "_" + level);
            if (mesh == null) return null;
            var go = new GameObject("GrozaSkinDamage_" + label + "_" + level) { layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = MegaplaneArt.DamageMarks();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return renderer;
        }
    }
}
