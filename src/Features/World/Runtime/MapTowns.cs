using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Features.World.Domain;
using Mirage;
using NuclearOption.SceneLoading;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Builds the towns of the mod's maps from copies of the game's own city buildings, and gives roads and town plots the
/// game's asphalt, dirt and block materials.
/// </summary>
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
    // Designs of the town kit that only another of the game's map scenes holds: cloned, inactive, while it was loaded.
    private static readonly Dictionary<string, GameObject> harvested = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    private static GameObject[] kit = Array.Empty<GameObject>();
    private static Transform set;
    private static int lastPick = -1;
    private static Vector3 lastAt;

    public static NetworkIdentity Begin(Transform root, MapSettings[] vanilla, string[] townKit = null)
    {
        set = null;
        low.Clear();
        mid.Clear();
        lastPick = -1;
        MapBuildingSet[] donors = vanilla.SelectMany(m => m.GetComponentsInChildren<MapBuildingSet>(true)).ToArray();
        var seen = new HashSet<string>();
        int all = 0;
        var wanted = new HashSet<string>(townKit ?? Array.Empty<string>(), StringComparer.Ordinal);
        var found = new Dictionary<string, GameObject>(harvested, StringComparer.Ordinal);
        foreach (MapBuilding building in donors.SelectMany(d => d.GetComponentsInChildren<MapBuilding>(true)).OrderBy(b => b.name, StringComparer.Ordinal))
        {
            string name = building.name.Split('(')[0].Trim();
            if (wanted.Contains(name) && !found.ContainsKey(name)) found[name] = building.gameObject;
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
        kit = (townKit ?? Array.Empty<string>()).Select(n => found.TryGetValue(n, out GameObject t) ? t : null).ToArray();
        if (kit.Length > 0)
            Plugin.Logger?.LogInfo("[Maps] Town kit: " + kit.Count(t => t != null) + " of " + kit.Length + " designs found" +
                (kit.Any(t => t == null) ? " (missing " + string.Join(", ", townKit.Where((n, i) => kit[i] == null)) + ")" : "") + ".");
        if (donor == null || low.Count + mid.Count + kit.Count(t => t != null) == 0) return null;
        if (low.Count + mid.Count > 0) LogLook((mid.Count > 0 ? mid : low)[0].Template);   // a map can take the kit alone

        GameObject copy = Object.Instantiate(donor.gameObject, root);
        copy.name = "Towns";
        copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        copy.transform.localScale = Vector3.one;
        for (int i = copy.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(copy.transform.GetChild(i).gameObject);
        copy.GetComponent<MapBuildingSet>().powerlines = false;
        set = copy.transform;
        return copy.GetComponent<NetworkIdentity>();
    }


    // Night windows are the donor material's own emission; this logs what one donor building carries, to tell a missing texture from a missing glow.
    private static void LogLook(GameObject building)
    {
        foreach (Renderer part in building.GetComponentsInChildren<Renderer>(true).Take(2))
            foreach (Material material in part.sharedMaterials.Where(m => m != null))
            {
                var textures = material.GetTexturePropertyNames().Select(n => n + "=" + (material.GetTexture(n) != null ? "set" : "none"));
                Plugin.Logger?.LogInfo("[Maps] Town look: " + building.name + "/" + part.name + " " + material.name + " (" + material.shader.name + "), textures " +
                    string.Join(" ", textures) + ", emission " + (material.HasProperty(ShaderIds.EmissionColor) ? material.GetColor(ShaderIds.EmissionColor).ToString() : "n/a") +
                    ", keywords " + string.Join(",", material.shaderKeywords) + ".");
            }
    }

    public static bool Handles(string kind) => kind == "block" || kind == "suburb" || kind == "townkit";

    // The game's map scenes beside the default one that hold designs a map's town kit names (map.json townDonors).
    public static IEnumerable<string> ExtraScenes(MapManifest manifest, MapLoader loader, string defaultScene)
    {
        if (loader == null || loader.Maps == null) return Array.Empty<string>();
        return (manifest.townDonors ?? Array.Empty<string>())
            .Select(donor => loader.Maps.Select(m => m != null ? m.AdditiveScene : null)
                .FirstOrDefault(p => !string.IsNullOrEmpty(p) && System.IO.Path.GetFileNameWithoutExtension(p) == donor + "_additive"))
            .Where(p => p != null && p != defaultScene).Distinct();
    }

    // Clones (inactive, under holder) one building of each design the kit wants from a loaded map scene, before it unloads.
    public static int Harvest(UnityEngine.SceneManagement.Scene scene, string[] townKit, Transform holder)
    {
        var wanted = new HashSet<string>(townKit ?? Array.Empty<string>(), StringComparer.Ordinal);
        int got = 0;
        if (!scene.IsValid()) return 0;
        foreach (MapBuilding building in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MapBuilding>(true)))
        {
            string name = building.name.Split('(')[0].Trim();
            if (!wanted.Contains(name) || harvested.ContainsKey(name)) continue;
            GameObject copy = Object.Instantiate(building.gameObject, holder);
            copy.name = name;
            harvested[name] = copy;
            got++;
        }
        return got;
    }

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

    public static int DressRoads(Transform roads, MapSettings[] vanilla, string space) =>
        Dress(roads, vanilla, new Dictionary<string, string>
        {
            { "paved", string.IsNullOrEmpty(space) ? "road_2lane" : "asphalt" }, { "street", "asphalt" }, { "service", "asphalt" }, { "junction", "asphalt" }, { "dirt", "road_dirt" },
        }, false);

    public static int DressPlots(Transform plots, MapSettings[] vanilla) =>
        Dress(plots, vanilla, new Dictionary<string, string> { { "plotsuburb", "blocks_suburbs" }, { "plotblock", "blocks_city1" } }, true);

    internal static Dictionary<string, Material> BorrowMaterials(MapSettings[] vanilla, IEnumerable<string> names)
    {
        var wanted = new HashSet<string>(names, StringComparer.Ordinal);
        var found = new Dictionary<string, Material>(StringComparer.Ordinal);
        if (vanilla == null) return found;
        var slots = new List<Material>();
        foreach (Renderer part in vanilla.SelectMany(m => m.GetComponentsInChildren<MeshRenderer>(true)))
        {
            // Native airfields can share one mesh between the runway and the adjoining asphalt.
            part.GetSharedMaterials(slots);
            foreach (Material material in slots)
            {
                if (material == null || !wanted.Remove(material.name)) continue;
                found.Add(material.name, material);
                if (wanted.Count == 0) return found;
            }
        }
        return found;
    }

    private static int Dress(Transform roads, MapSettings[] vanilla, Dictionary<string, string> looks, bool hideOthers)
    {
        if (roads == null) return 0;
        Dictionary<string, Material> found = BorrowMaterials(vanilla, looks.Values);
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

    public static bool Place(string kind, Vector3 position, float yaw, int pick, int variant = 0)
    {
        if (!Handles(kind)) return false;
        if (kind == "townkit")   // the game's own design, unscaled, its origin where the generator put it
        {
            if (set == null || variant >= kit.Length || kit[variant] == null) return true;
            GameObject piece = Object.Instantiate(kit[variant], set);
            piece.transform.SetLocalPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            piece.transform.localScale = Vector3.one;
            piece.SetActive(true);
            return true;
        }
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

    public static int End()
    {
        int count = set != null ? set.childCount : 0;
        set = null;
        low.Clear();
        mid.Clear();
        kit = Array.Empty<GameObject>();
        harvested.Clear();
        return count;
    }
}
