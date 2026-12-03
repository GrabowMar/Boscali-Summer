using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    internal sealed class NightjarDamage : MonoBehaviour
    {
        private const string Prefix = "@damage:";

        [Serializable]
        internal sealed class Panel
        {
            public Renderer Render;
            public UnitPart Part;
            public UnitPart Neighbor;
            public int Stage;
            public Vector3 PartAnchor;
            public Vector3 NeighborAnchor;

            internal bool Exposed()
            {
                if (Part == null) return false;
                if (Stage == 1) return Part.hitPoints < 99.99f;
                if (Stage == 2) return Part.hitPoints <= 55f;
                if (Neighbor == null) return true;
                // A separated assembly can carry two adjacent panels away
                // together even though complex physics gives them individual rigidbodies.
                if (!Part.IsDetached() && !Neighbor.IsDetached()) return false;
                Vector3 a = Part.transform.TransformPoint(PartAnchor);
                Vector3 b = Neighbor.transform.TransformPoint(NeighborAnchor);
                return (a - b).sqrMagnitude > .025f * .025f;
            }
        }

        [SerializeField] private Renderer[] renders;
        [SerializeField] private UnitPart[] parts;
        [SerializeField] private UnitPart[] neighbors;
        [SerializeField] private int[] stages;
        [SerializeField] private Vector3[] partAnchors;
        [SerializeField] private Vector3[] neighborAnchors;
        private Panel[] panels;

        internal static bool Decode(string encoded, out string part, out string condition)
        {
            part = encoded;
            condition = null;
            if (!encoded.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            int cut = encoded.IndexOf(':', Prefix.Length);
            part = encoded.Substring(Prefix.Length, cut - Prefix.Length);
            condition = encoded.Substring(cut + 1);
            return true;
        }

        internal static Panel Prepare(Renderer render, Transform part, string condition, Dictionary<string, Transform> nodes)
        {
            int stage = int.TryParse(condition, out int number) ? number : 0;
            UnitPart owner = part.GetComponentInParent<UnitPart>(true);
            UnitPart neighbor = stage == 0 ? nodes[condition].GetComponentInParent<UnitPart>(true) : null;
            Vector3 center = render.transform.TransformPoint(render.GetComponent<MeshFilter>().sharedMesh.bounds.center);
            return new Panel
            {
                Render = render,
                Part = owner,
                Neighbor = neighbor,
                Stage = stage,
                PartAnchor = owner == null ? Vector3.zero : owner.transform.InverseTransformPoint(center),
                NeighborAnchor = neighbor == null ? Vector3.zero : neighbor.transform.InverseTransformPoint(center)
            };
        }

        internal static void Install(Aircraft aircraft, List<Panel> list)
        {
            if (list.Count == 0) return;
            NightjarDamage damage = aircraft.gameObject.AddComponent<NightjarDamage>();
            Panel[] arr = list.ToArray();
            damage.panels = arr;
            damage.renders = new Renderer[arr.Length];
            damage.parts = new UnitPart[arr.Length];
            damage.neighbors = new UnitPart[arr.Length];
            damage.stages = new int[arr.Length];
            damage.partAnchors = new Vector3[arr.Length];
            damage.neighborAnchors = new Vector3[arr.Length];
            for (int i = 0; i < arr.Length; i++)
            {
                damage.renders[i] = arr[i].Render;
                damage.parts[i] = arr[i].Part;
                damage.neighbors[i] = arr[i].Neighbor;
                damage.stages[i] = arr[i].Stage;
                damage.partAnchors[i] = arr[i].PartAnchor;
                damage.neighborAnchors[i] = arr[i].NeighborAnchor;
            }
        }

        private void Awake() => EnsurePanels();

        // Stock repair resets health without dispatching a damage event. Read
        // the replicated part state so repairs work on both owning and viewing clients.
        private void OnEnable()
        {
            EnsurePanels();
            InvokeRepeating(nameof(Refresh), 0f, .15f);
        }

        private void OnDisable() => CancelInvoke();

        private void EnsurePanels()
        {
            if (panels != null || renders == null) return;
            var built = new Panel[renders.Length];
            for (int i = 0; i < renders.Length; i++)
            {
                built[i] = new Panel
                {
                    Render = renders[i],
                    Part = parts[i],
                    Neighbor = neighbors[i],
                    Stage = stages[i],
                    PartAnchor = partAnchors[i],
                    NeighborAnchor = neighborAnchors[i]
                };
            }
            panels = built;
        }

        private void Refresh()
        {
            EnsurePanels();
            if (panels == null) return;
            foreach (Panel panel in panels)
            {
                if (panel.Render == null) continue;
                bool visible = panel.Exposed();
                if (panel.Render.gameObject.activeSelf != visible) panel.Render.gameObject.SetActive(visible);
            }
        }
    }
}
