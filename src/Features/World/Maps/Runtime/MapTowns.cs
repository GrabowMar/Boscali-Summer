using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;
using BoscaliSummer.Core;

namespace BoscaliSummer.Features.Maps.Runtime
{
    internal static class MapTowns
    {
        private sealed class Shape
        {
            public GameObject Template;
            public Bounds Bounds;
            public Vector3 Scale;
            public bool Deep;
        }

        private static readonly List<Shape> low = new List<Shape>(), mid = new List<Shape>();
        private static Transform set;

        public static NetworkIdentity Begin(Transform root, MapSettingsManager manager)
        {
            set = null;
            low.Clear();
            mid.Clear();
            lastPick = -1;
            MapBuildingSet[] donors = manager.Maps.Where(m => m != null && m.Prefab != null && !MapGround.IsOurs(m.Prefab))
                .SelectMany(m => m.Prefab.GetComponentsInChildren<MapBuildingSet>(true)).ToArray();
            var seen = new HashSet<string>();
            int all = 0;
            foreach (MapBuilding building in donors.SelectMany(d => d.GetComponentsInChildren<MapBuilding>(true)).OrderBy(b => b.name, StringComparer.Ordinal))
            {
                string name = building.name.Split('(')[0].Trim();
                Renderer[] parts = building.GetComponentsInChildren<Renderer>(true);
                if (seen.Contains(name) || parts.Length == 0) continue;
                Bounds bounds = LocalBounds(building.transform, parts);
                Vector3 scale = building.transform.localScale;
                Vector3 size = Vector3.Scale(bounds.size, scale);
                float across = Mathf.Abs(size.x), deep = Mathf.Abs(size.z), footprint = Mathf.Max(across, deep);
                float height = Mathf.Abs(size.y);

                all++;
                if (footprint < 45f || footprint > 100f || height > 70f || name.Contains("unique", StringComparison.OrdinalIgnoreCase)) continue;
                seen.Add(name);
                (height <= 25f ? low : mid).Add(new Shape
                {
                    Template = building.gameObject, Bounds = bounds, Scale = scale, Deep = deep > across,
                });
            }
            MapBuildingSet donor = donors.Where(d => d.GetComponent<NetworkIdentity>() != null).OrderBy(d => d.transform.childCount).FirstOrDefault();
            Plugin.Logger?.LogInfo("[Maps] City blocks from the game: " + low.Count + " low, " + mid.Count + " taller, of " + all + " map buildings.");
            if (donor == null || low.Count + mid.Count == 0) return null;

            GameObject copy = Object.Instantiate(donor.gameObject, root);
            copy.name = "Towns";
            copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            copy.transform.localScale = Vector3.one;
            for (int i = copy.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(copy.transform.GetChild(i).gameObject);
            copy.GetComponent<MapBuildingSet>().powerlines = false;
            set = copy.transform;
            return copy.GetComponent<NetworkIdentity>();
        }

        public static bool Handles(string kind) => kind == "block" || kind == "suburb";

        private static Bounds LocalBounds(Transform building, Renderer[] parts)
        {
            Matrix4x4 toBuilding = building.worldToLocalMatrix;
            var combined = new Bounds();
            bool first = true;
            foreach (Renderer part in parts)
            {
                Bounds local = part.localBounds;
                Matrix4x4 toLocal = toBuilding * part.localToWorldMatrix;
                for (int corner = 0; corner < 8; corner++)
                {
                    var offset = new Vector3((corner & 1) == 0 ? -local.extents.x : local.extents.x,
                        (corner & 2) == 0 ? -local.extents.y : local.extents.y,
                        (corner & 4) == 0 ? -local.extents.z : local.extents.z);
                    Vector3 point = toLocal.MultiplyPoint3x4(local.center + offset);
                    if (first) combined = new Bounds(point, Vector3.zero);
                    else combined.Encapsulate(point);
                    first = false;
                }
            }
            return combined;
        }

        public static int DressRoads(Transform roads, MapSettingsManager manager) =>
            Dress(roads, manager, new Dictionary<string, string>
            {
                { "paved", "road_2lane" }, { "street", "asphalt" }, { "service", "asphalt" }, { "junction", "asphalt" }, { "dirt", "road_dirt" },
            }, false);

        public static int DressPlots(Transform plots, MapSettingsManager manager) =>
            Dress(plots, manager, new Dictionary<string, string> { { "plotsuburb", "blocks_suburbs" }, { "plotblock", "blocks_city1" } }, true);

        internal static Dictionary<string, Material> BorrowMaterials(MapSettingsManager manager, IEnumerable<string> names)
        {
            var wanted = new HashSet<string>(names, StringComparer.Ordinal);
            var found = new Dictionary<string, Material>(StringComparer.Ordinal);
            if (manager == null) return found;
            foreach (Renderer part in manager.Maps.Where(m => m != null && m.Prefab != null && !MapGround.IsOurs(m.Prefab)).SelectMany(m => m.Prefab.GetComponentsInChildren<MeshRenderer>(true)))
                if (part.sharedMaterial != null && wanted.Contains(part.sharedMaterial.name) && !found.ContainsKey(part.sharedMaterial.name))
                    found[part.sharedMaterial.name] = part.sharedMaterial;
            return found;
        }

        private static int Dress(Transform roads, MapSettingsManager manager, Dictionary<string, string> looks, bool hideOthers)
        {
            if (roads == null) return 0;
            Dictionary<string, Material> found = BorrowMaterials(manager, looks.Values);
            int dressed = 0;
            foreach (MeshRenderer road in roads.GetComponentsInChildren<MeshRenderer>(true))
                if (looks.TryGetValue(road.name.Split('_')[0], out string wanted) && found.TryGetValue(wanted, out Material material))
                {
                    road.sharedMaterial = material;
                    dressed++;
                }
                else if (hideOthers) road.enabled = false;
            return dressed;
        }

        public static bool Place(string kind, Vector3 position, float yaw, int pick)
        {
            if (!Handles(kind)) return false;
            bool suburb = kind == "suburb";
            List<Shape> shapes = (suburb && low.Count > 0) || mid.Count == 0 ? low : mid;
            if (set == null || shapes.Count == 0) return true;
            int index = (int)(unchecked((uint)(pick * 7919 + Mathf.RoundToInt(position.x))) % (uint)shapes.Count);
            if (shapes.Count > 1 && index == lastPick && (position - lastAt).sqrMagnitude < 160f * 160f)
                index = (index + 1 + Math.Abs(pick) % (shapes.Count - 1)) % shapes.Count;
            lastPick = index;
            lastAt = position;
            Shape shape = shapes[index];
            GameObject building = Object.Instantiate(shape.Template, set);
            Quaternion rotation = Quaternion.Euler(0f, yaw + (shape.Deep ? 90f : 0f), 0f);
            Vector3 size = Vector3.Scale(shape.Bounds.size, shape.Scale);
            // These are the reserved lot sizes in mapgen/settle.py, before the lot is rotated to the street.
            float width = Mathf.Max(Mathf.Abs(size.x), Mathf.Abs(size.z));
            float depth = Mathf.Min(Mathf.Abs(size.x), Mathf.Abs(size.z));
            float widthFit = (suburb ? 100f : 112f) / Mathf.Max(width, 1f);
            float depthFit = (suburb ? 56f : 76f) / Mathf.Max(depth, 1f);
            float horizontal = Mathf.Min(1.05f, Mathf.Min(widthFit, depthFit));
            Vector3 scale = Vector3.Scale(shape.Scale, new Vector3(horizontal, 1.12f, horizontal));
            Vector3 centre = Vector3.Scale(shape.Bounds.center, new Vector3(scale.x, 0f, scale.z));
            building.transform.SetLocalPositionAndRotation(position - rotation * centre, rotation);
            building.transform.localScale = scale;
            building.SetActive(true);
            return true;
        }

        private static int lastPick = -1;
        private static Vector3 lastAt;

        public static int End()
        {
            int count = set != null ? set.childCount : 0;
            set = null;
            low.Clear();
            mid.Clear();
            return count;
        }
    }
}
