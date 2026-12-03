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

        [SerializeField] private Panel[] panels;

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

        internal static void Install(Aircraft aircraft, List<Panel> panels)
        {
            if (panels.Count > 0) aircraft.gameObject.AddComponent<NightjarDamage>().panels = panels.ToArray();
        }

        // Stock repair resets health without dispatching a damage event. Read
        // the replicated part state so repairs work on both owning and viewing clients.
        private void OnEnable() => InvokeRepeating(nameof(Refresh), 0f, .15f);
        private void OnDisable() => CancelInvoke();

        private void Refresh()
        {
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
