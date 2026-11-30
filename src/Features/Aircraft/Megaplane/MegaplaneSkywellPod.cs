using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Megaplane
{
    // The Skywell tender stows in a faired ventral keel (Artwork/skywell_pod.py) instead of the kit's open deck frame.
    // Only the tender drone and its tether are drawn. The kit slides the drone straight aft before dropping it, so the
    // keel's aft ramp door folds down while the drone is off its stow point and it rolls out over it.
    internal sealed class MegaplaneSkywellPod : MonoBehaviour
    {
        internal const string Resource = "BoscaliSummer.Megaplane.megaplane.skywell.gz";
        // The drone's tail reaches the door ~0.6 s after it starts to slide, so the door opens faster than it closes.
        private const float RampOpen = -95f, OpenSeconds = .45f, CloseSeconds = 1.2f, OutDistance = .12f, Rescan = 1f;

        internal static string Probe { get; private set; } = "none";

        private Transform ramp, tender;
        private Quaternion rampRest;
        private Vector3 tenderRest;
        private float open, nextScan;

        internal static void Build(Transform anchor, int layer, Renderer[] palette)
        {
            Load(anchor, layer, palette);
            anchor.gameObject.AddComponent<MegaplaneSkywellPod>();
        }

        // Found here, not at build: private fields set on the template are not copied to spawned aircraft.
        private void Awake()
        {
            ramp = transform.Find("SkywellPod/SkywellRamp");
            if (ramp != null) rampRest = ramp.localRotation;
        }

        private void LateUpdate()
        {
            if (Time.time >= nextScan) Scan();
            // The kit slides its deck, with the drone on it, before the drone leaves it: measured in the anchor frame.
            bool outside = tender != null && (transform.InverseTransformPoint(tender.position) - tenderRest).magnitude > OutDistance;
            open = Mathf.MoveTowards(open, outside ? 1f : 0f, Time.deltaTime / (outside ? OpenSeconds : CloseSeconds));
            if (ramp != null) ramp.localRotation = rampRest * Quaternion.AngleAxis(RampOpen * Mathf.SmoothStep(0f, 1f, open), Vector3.right);
        }

        // The kit is fitted after spawn and swapped on rearm, so it is looked for again every second.
        private void Scan()
        {
            nextScan = Time.time + Rescan;
            Transform found = null;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t.name == "Tender") { found = t; break; }
            if (found == null) { tender = null; return; }
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                if (r.enabled && !r.transform.IsChildOf(found) && !r.name.StartsWith("Skywell")) r.enabled = false;
            if (found == tender) return;
            tender = found;
            tenderRest = transform.InverseTransformPoint(tender.position);
            Bounds b = LocalBounds(tender);
            Probe = $"tender rest {tenderRest.x:F2},{tenderRest.y:F2},{tenderRest.z:F2} bounds {b.min.x:F2}..{b.max.x:F2} / {b.min.y:F2}..{b.max.y:F2} / {b.min.z:F2}..{b.max.z:F2}";
            Debug.Log("[Megaplane] skywell pod: " + Probe);
        }

        private Bounds LocalBounds(Transform root)
        {
            var b = new Bounds(transform.InverseTransformPoint(root.position), Vector3.zero);
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                Bounds w = r.bounds;
                for (int i = 0; i < 8; i++)
                    b.Encapsulate(transform.InverseTransformPoint(new Vector3((i & 1) == 0 ? w.min.x : w.max.x, (i & 2) == 0 ? w.min.y : w.max.y, (i & 4) == 0 ? w.min.z : w.max.z)));
            }
            return b;
        }

        // BSMP v2, the stream export_bsmp.write_model writes; node positions are relative to the parent, the root sits on the anchor.
        private static void Load(Transform anchor, int layer, Renderer[] palette)
        {
            using Stream stream = typeof(MegaplaneSkywellPod).Assembly.GetManifestResourceStream(Resource);
            if (stream == null) { Debug.LogWarning("[Megaplane] skywell pod art missing: " + Resource); return; }
            var memory = new MemoryStream();
            using (var zipped = new GZipStream(stream, CompressionMode.Decompress)) zipped.CopyTo(memory);
            memory.Position = 0;
            using var input = new BinaryReader(memory);
            if (input.ReadInt32() != 0x504D5342 || input.ReadInt32() != 2) throw new InvalidDataException("Invalid Skywell pod mesh.");
            Dictionary<string, Material> known = palette.SelectMany(r => r.sharedMaterials).Where(m => m != null)
                .GroupBy(m => m.name.Replace(" (Instance)", "")).ToDictionary(g => g.Key, g => g.First());
            var materials = new Material[input.ReadInt32()];
            for (int i = 0; i < materials.Length; i++)
            {
                string name = input.ReadString();
                var color = new Color(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                float metallic = input.ReadSingle(), smoothness = input.ReadSingle();
                input.ReadSingle();
                input.ReadBoolean();
                materials[i] = known.TryGetValue(name, out Material m) ? m : Fallback(name, color.gamma, metallic, smoothness);
            }
            var nodes = new List<Transform>();
            int count = input.ReadInt32();
            for (int n = 0; n < count; n++)
            {
                var go = new GameObject(input.ReadString()) { layer = layer };
                int parent = input.ReadInt32();
                go.transform.SetParent(parent < 0 ? anchor : nodes[parent], false);
                go.transform.localPosition = parent < 0 ? Vector3.zero : new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                if (parent < 0) input.ReadBytes(12);
                nodes.Add(go.transform);
                int vertices = input.ReadInt32();
                if (vertices == 0) continue;
                var points = new Vector3[vertices];
                var normals = new Vector3[vertices];
                var uv = new Vector2[vertices];
                for (int i = 0; i < vertices; i++)
                {
                    points[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    normals[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    uv[i] = new Vector2(input.ReadSingle(), input.ReadSingle());
                }
                var mesh = new Mesh
                {
                    name = "BS_Megaplane_" + go.name,
                    indexFormat = vertices <= ushort.MaxValue ? IndexFormat.UInt16 : IndexFormat.UInt32,
                    vertices = points, normals = normals, uv = uv,
                };
                int subs = input.ReadInt32();
                mesh.subMeshCount = subs;
                var used = new Material[subs];
                for (int s = 0; s < subs; s++)
                {
                    used[s] = materials[input.ReadInt32()];
                    var tris = new int[input.ReadInt32()];
                    for (int i = 0; i < tris.Length; i++) tris[i] = input.ReadInt32();
                    mesh.SetTriangles(tris, s, false);
                }
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = used;
            }
        }

        private static Material Fallback(string name, Color color, float metallic, float smoothness)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name, color = color };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
            return material;
        }
    }
}
