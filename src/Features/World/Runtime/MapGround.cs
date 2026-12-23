using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NuclearOption.Effects;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

internal static class MapGround
{
    /// <summary>The game's ground tiles, the same set on every shipped map: our shader's name, the game's property without its _b (colour,
    /// cover in alpha) and _n (normal), and the map skin that stands in when the game lacks one.</summary>
    private static readonly (string name, string property, string skin)[] Tiles =
    {
        ("Dunes", "_layer0_macro", "dunes"), ("Sand", "_layer0_micro", "sand"), ("Grass", "_grass_macro", "grass"),
        ("GrassDetail", "_grass_micro", "grassDetail"), ("Lush", "_layer1_macro", "lush"), ("LushDetail", "_layer1_micro", "lush"),
        ("Rock", "_rocky_macro", "rock"), ("RockDetail", "_rocky_micro", "rock"), ("Cliff", "_cliff_macro", "rock"),
    };
    private const string EdgeNoise = "_SampleTexture2D_3bd9a1d970ff4fbc9888fa54a498dd5f_Texture_1_Texture2D",
        SnowTile = "_SampleTexture2D_2078a60cd77b4fe5ac255f456ca2afc8_Texture_1_Texture2D";

    /// <summary>The textures of the game's farmland material, which it drapes over its terrain as separate meshes.</summary>
    private const string FarmMaterial = "fields1";
    private static readonly (string name, string property)[] Farm =
    {
        ("Parcels", "_Macro_basecolor"), ("ParcelsN", "_Macro_normal"), ("Crops", "_Crops_basecolor"), ("CropsN", "_Crops_normal"),
        ("CropRows", "_Crops_mask"), ("Dirt", "_Dirt_basecolor"), ("DirtN", "_Dirt_normal"),
    };

    // The map's own layers: the bundle's texture, our shader's name, the game's property (the fallback ground mesh wears it).
    private static readonly (string texture, string name, string property)[] Layers =
    {
        ("macro_normal", "MacroNormal", "_tile_normal"), ("macro_ao", "MacroAO", "_tile_ao"), ("splat_grass", "SplatGrass", "_grass_splat"),
        ("splat_rock", "SplatRock", "_rocky_splat"), ("splat_lush", "SplatLush", "_layer1_splat"), ("splat_extra", "SplatFields", null),
    };

    private static bool listed;

    public static bool Dress(Transform terrain, MapEntry entry, MapSettings[] vanilla)
    {
        MapManifest manifest = entry.Manifest;
        Material donor = DonorMaterial(vanilla);
        var colour = entry.Bundle.LoadAsset<Texture2D>("macro");
        Shader lit = donor == null ? Shader.Find("Universal Render Pipeline/Lit") : null;
        if ((donor == null && lit == null) || colour == null)
        {
            Plugin.Logger?.LogWarning("[Maps] " + manifest.displayName + " keeps its plain ground: " +
                (colour != null ? "no vanilla terrain material was found." : "the bundle has no whole-map colour."));
            return false;
        }
        // Without a donor the GPU terrain still gets every layer through entry.GroundTextures; only the mesh fallback looks plain.
        if (donor == null) Plugin.Logger?.LogWarning("[Maps] No vanilla terrain material was found; " + manifest.displayName + "'s fallback ground mesh stays plain.");
        var material = (donor != null ? new Material(donor) : new Material(lit));
        material.name = "BoscaliMapTerrain";
        material.hideFlags = HideFlags.DontUnloadUnusedAsset;
        entry.GroundTextures.Clear();
        entry.Owned.Add(material);
        entry.GroundMaterial = material;
        if (!listed && donor != null)
        {
            listed = true;
            Plugin.Logger?.LogInfo("[Maps] Ground uses the game's " + donor.shader.name + ": textures " + string.Join(", ", donor.GetTexturePropertyNames()) + ".");
        }

        void Put(string name, string property, Texture texture)
        {
            entry.GroundTextures["_BS_" + name] = texture;
            if (property != null && material.HasProperty(property)) material.SetTexture(property, texture);
        }
        Put("Macro", "_tile_basecolor", colour);
        if (material.HasProperty("_veg_color")) material.SetTexture("_veg_color", colour);
        if (material.HasProperty("_snowmask")) material.SetTexture("_snowmask", Texture2D.blackTexture);
        foreach ((string texture, string name, string property) in Layers)
        {
            var layer = entry.Bundle.LoadAsset<Texture2D>(texture);
            Put(name, property, layer != null ? layer : name == "MacroNormal" ? Texture2D.normalTexture : name == "MacroAO" ? Texture2D.whiteTexture : Texture2D.blackTexture);
        }

        // All of the game's tiles or none: their alpha weighs the covers, which a map skin's does not.
        string missing = Tiles.SelectMany(t => new[] { t.property + "_b", t.property + "_n" }).Concat(new[] { EdgeNoise, SnowTile })
            .FirstOrDefault(p => Tile(donor, p) == null);
        entry.GroundNative = missing == null;
        foreach ((string name, string property, string skin) in Tiles)
        {
            Texture albedo = Tile(donor, property + "_b"), normal = Tile(donor, property + "_n");
            if (missing != null)
            {
                string worn = manifest.skins != null && manifest.skins.TryGetValue(skin, out string own) ? own : skin.ToLowerInvariant();
                Skin(entry, worn, out Texture2D skinAlbedo, out Texture2D skinNormal);
                albedo = skinAlbedo;
                normal = skinNormal;
            }
            Put(name, property + "_b", albedo != null ? albedo : Texture2D.grayTexture);
            Put(name + "N", property + "_n", normal != null ? normal : Texture2D.normalTexture);
        }
        Put("Noise", null, missing == null ? Tile(donor, EdgeNoise) : Texture2D.blackTexture);
        Put("Snow", null, missing == null ? Tile(donor, SnowTile) : Texture2D.whiteTexture);
        if (missing != null) Plugin.Logger?.LogWarning("[Maps] The game's terrain has no " + missing + "; " + manifest.displayName + " wears its own ground skins.");

        Material farm = Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(m => m != null && m.name == FarmMaterial && Farm.All(f => Tile(m, f.property) != null));
        if (farm != null) foreach ((string name, string property) in Farm) Put(name, null, farm.GetTexture(property));
        else
        {
            Put("SplatFields", null, Texture2D.blackTexture);
            Plugin.Logger?.LogWarning("[Maps] The game's " + FarmMaterial + " farmland was not found; " + manifest.displayName + " only paints its fields.");
        }
        Plugin.Logger?.LogInfo("[Maps] " + manifest.displayName + " wears " + (missing == null ? "the game's ground tiles" : "its own ground skins") +
            (farm != null ? " and farmland." : "."));
        if (terrain != null)
            foreach (MeshRenderer renderer in terrain.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.name == "ice" || renderer.name == "ice_lod") continue;
                renderer.sharedMaterial = material;
                renderer.renderingLayerMask |= 3;
            }
        return true;
    }

    private static Texture Tile(Material material, string property) =>
        material != null && material.HasProperty(property) && material.GetTexture(property) is Texture2D tile && tile.width > 4 ? tile : null;

    /// <summary>A generated ground skin: the map's own, else the shared one of that name.</summary>
    internal static bool Skin(MapEntry entry, string name, out Texture2D albedo, out Texture2D normal)
    {
        albedo = entry.Bundle.LoadAsset<Texture2D>("skin_" + name + "_b");
        normal = entry.Bundle.LoadAsset<Texture2D>("skin_" + name + "_n");
        if (albedo == null && MapSharedTextures.LoadSkin(entry.Manifest.biome, name, out Texture2D sharedAlbedo, out Texture2D sharedNormal))
        {
            albedo = sharedAlbedo;
            if (normal == null) normal = sharedNormal;
        }
        return albedo != null;
    }

    private static Material DonorMaterial(MapSettings[] vanilla)
    {
        PhysicsMaterial ground = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
        foreach (MapSettings map in vanilla)
        {
            foreach (MeshCollider collider in map.GetComponentsInChildren<MeshCollider>(true))
            {
                if (collider.sharedMaterial != ground || !collider.TryGetComponent(out MeshRenderer renderer) || renderer.sharedMaterial == null) continue;
                if (!listed) Plugin.Logger?.LogInfo("[Maps] The ground is borrowed from the game's " + map.name + ".");
                return renderer.sharedMaterial;
            }
        }
        return null;
    }

    internal static bool IsOurs(MapSettings map) => MapCatalog.All.Any(e => e.Template == map || e.Live == map);

    // Game 0.35 keeps no map prefabs: this finds only a vanilla map loaded right now. Our maps carry their systems from the
    // build's donor (CarrySystems), so Attach needs it only for a map built without them.
    internal static MapSettings[] VanillaMaps() => Resources.FindObjectsOfTypeAll<MapSettings>().Where(m => !IsOurs(m)).ToArray();

    internal const string SystemsName = "BoscaliMapSystems";

    /// <summary>Copies the donor's height map, grass, tree and blast systems under an inactive holder in the template; Attach
    /// wires the live map's copy.</summary>
    internal static void CarrySystems(Transform root, MapSettings[] vanilla)
    {
        MapSettings donor = vanilla.FirstOrDefault(p => p.GetComponentInChildren<DetailRenderer>(true) != null);
        if (donor != null) Carry(root, donor);
    }

    private static GameObject Carry(Transform root, MapSettings donor)
    {
        var hosts = new List<GameObject>();
        foreach (Component part in donor.GetComponentsInChildren<TerrainHeightMap>(true).Cast<Component>()
            .Concat(donor.GetComponentsInChildren<DetailRenderer>(true)).Concat(donor.GetComponentsInChildren<BlastManager>(true))
            .Concat(donor.GetComponentsInChildren<ShaderGlobalManager>(true)))
            if (!hosts.Contains(part.gameObject)) hosts.Add(part.gameObject);
        hosts.RemoveAll(h => hosts.Any(other => other != h && h.transform.IsChildOf(other.transform)));
        if (hosts.Remove(donor.gameObject))
            Plugin.Logger?.LogWarning("[Maps] " + donor.name + " keeps a grass or tree system on its root; that one is not copied.");

        var holder = new GameObject(SystemsName);
        holder.SetActive(false);
        holder.transform.SetParent(root, false);
        foreach (GameObject host in hosts) Object.Instantiate(host, holder.transform).name = host.name;
        return holder;
    }

    public static void Attach(MapSettings instance)
    {
        if (instance == null) return;
        MapEntry entry = MapCatalog.All.FirstOrDefault(e => instance.name == e.Manifest.prefabName ||
            instance.name.StartsWith(e.Manifest.prefabName + "(", StringComparison.Ordinal));
        if (entry == null)
        {
            MapCatalog.CloseOthers(null);
            return;
        }
        entry.Live = instance;
        MapCatalog.CloseOthers(entry);
        MapScenery.AttachInstances(entry, instance.transform);
        if (entry.Field != null) MapTerrain.AttachLive(entry, instance.transform);
        Transform carried = instance.transform.Find(SystemsName);
        if (carried == null && instance.GetComponentInChildren<TerrainHeightMap>(true) != null) return;
        MapManifest manifest = entry.Manifest;
        GameObject holder;
        if (carried != null) holder = carried.gameObject;
        else
        {
            MapSettings donor = VanillaMaps().FirstOrDefault(p => p.GetComponentInChildren<DetailRenderer>(true) != null);
            if (donor == null)
            {
                Plugin.Logger?.LogWarning("[Maps] No shipped map to copy grass and trees from; " + manifest.displayName + " stays bare.");
                return;
            }
            holder = Carry(instance.transform, donor);
        }
        List<GameObject> copies = holder.transform.Cast<Transform>().Select(t => t.gameObject).ToList();

        var heights = holder.GetComponentInChildren<TerrainHeightMap>(true);
        var detail = holder.GetComponentInChildren<DetailRenderer>(true);
        var blast = holder.GetComponentInChildren<BlastManager>(true);
        if (heights == null || detail == null || blast == null)
        {
            Object.Destroy(holder);
            Plugin.Logger?.LogWarning("[Maps] The shipped map's grass and tree objects were not all found; " + manifest.displayName + " stays bare.");
            return;
        }
        heights.mapSettings = instance;
        heights.AutoSearchRoot = instance.transform.Find("Terrain");
        heights.AutoFindTerrain = true;
        heights.AutoFindBlockers = false;
        heights.detailRenderer = detail;
        blast.mapSettings = instance;
        foreach (ShaderGlobalManager globals in holder.GetComponentsInChildren<ShaderGlobalManager>(true)) globals.mapSettings = instance;
        foreach (TerrainScatter scatter in holder.GetComponentsInChildren<TerrainScatter>(true)) scatter.mapSettings = instance;
        detail.blastManager = blast;
        detail.terrainHeight = heights;
        if (entry.Field != null) MapTerrainHeightBake.Attach(heights, instance.transform, entry.Field, detail.windowSize);

        var mask = entry.Bundle.LoadAsset<Texture2D>("grass_mask");
        MapManifest.Grass cover = manifest.grass ?? new MapManifest.Grass();
        bool tropical = manifest.biome == "tropical";
        float density = Mathf.Max(0f, cover.density) * (tropical ? .72f : 1f);
        foreach (GrassRenderer grass in holder.GetComponentsInChildren<GrassRenderer>(true))
        {
            grass.detailRenderer = detail;
            grass.terrainHeightMap = heights;
            if (density <= 0f) grass.EnabledSetting = DetailEnabled.Disable;   // a city: the game looks for blades to draw even where none can grow
            if (mask != null && grass.lushMaps != null) grass.lushMaps = grass.lushMaps.Select(_ => mask).ToArray();
            GrassRenderer.GrassConfig[] blades = grass.config ?? Array.Empty<GrassRenderer.GrassConfig>();
            for (int i = 0; i < blades.Length; i++)
            {
                blades[i].LushMultiplier *= density;
                if (cover.tints != null && i < cover.tints.Length) blades[i].BaseColor = MapCatalog.Rgb(cover.tints[i], blades[i].BaseColor);
                if (tropical)
                {
                    blades[i].BaseColor *= new Color(.65f, .84f, .83f, 1f);
                    blades[i].Y_Scale *= .72f;
                }
            }
        }
        int planted = Forests(entry, detail, out int batches, out int visibleSlots, out int allSlots);

        foreach (GameObject copy in copies) copy.transform.SetParent(instance.transform, false);
        Object.Destroy(holder);
        Plugin.Logger?.LogInfo($"[Maps] {manifest.displayName} has the game's grass and {planted} forest clumps in {batches} native batches.");
        if (batches > 0) Plugin.Logger?.LogInfo($"[Maps] {manifest.displayName} forest visible buffer slots: {visibleSlots:N0} of {allSlots:N0} at maximum tree range.");
    }

    private static int Forests(MapEntry entry, DetailRenderer detail, out int batches, out int visibleSlots, out int allSlots)
    {
        TreeRenderer[] donors = detail.treeRenderers ?? Array.Empty<TreeRenderer>();
        TreeRenderer first = donors.FirstOrDefault(t => t != null && t.mesh != null && t.material != null);
        var kept = new List<TreeRenderer>();
        int planted = 0, visible = 0, source = 0;
        // What each loaded renderer draws now, taken before the first one is re-dressed below.
        var looks = new List<(Mesh mesh, Material material)>();
        foreach (TreeRenderer t in donors.Concat(Resources.FindObjectsOfTypeAll<TreeRenderer>()))
            if (t != null && t.mesh != null && t.material != null) looks.Add((t.mesh, t.material));
        Mesh baseMesh = first != null ? first.mesh : null;
        Material baseMaterial = first != null ? first.material : null;
        float baseView = first != null ? first.viewRadius : 0f, baseMeshRadius = first != null ? first.meshRadius : 0f,
            baseAlt = first != null ? first.AltIntensity : 0f, baseLush = first != null ? first.LushIntensity : 0f;
        if (first != null)
        {
            var lush = entry.Bundle.LoadAsset<Texture2D>("splat_lush");
            MapManifest.Forest[] forests = entry.Manifest.forests ?? Array.Empty<MapManifest.Forest>();
            AddForest(entry.Bundle.LoadAsset<TextAsset>("forest_native"), first.AltitudeRange, lush, forests.Length > 0 ? forests[0]?.mesh : null);
            if (kept.Count == 0)
            {
                for (int i = 0; i < forests.Length; i++)
                {
                    MapManifest.Forest forest = forests[i];
                    if (forest == null) continue;
                    AddForest(entry.Bundle.LoadAsset<TextAsset>("forest_" + i), new MinMax(forest.altitudeMin, forest.altitudeMax), lush, forest.mesh);
                }
            }
            // What grows on the fallen rock under the windows of a map's caves: with heights of its own, since the ground lies far above.
            AssetBundle caves = MapCaves.Rock(entry.Manifest.id);
            if (caves != null) AddForest(caves.LoadAsset<TextAsset>("trees"), first.AltitudeRange, lush, NativePrefix + "TreeClump1");
        }
        foreach (TreeRenderer spare in donors)
            if (spare != null && !kept.Contains(spare)) Object.Destroy(spare);
        detail.treeRenderers = kept.ToArray();
        batches = kept.Count;
        visibleSlots = visible;
        allSlots = source;
        return planted;

        void AddForest(TextAsset positions, MinMax altitude, Texture2D lush, string meshName)
        {
            if (positions == null) return;
            byte[] data = positions.bytes;
            bool compressed = MapForestCodec.IsCompressed(data);
            int count = compressed ? MapForestCodec.Count(data) : data.Length / ForestVisibilityBudget.PositionBytes;
            if (count == 0 || (!compressed && data.Length % ForestVisibilityBudget.PositionBytes != 0)) return;
            TreeRenderer tree = kept.Count == 0 ? first : Copy(first);
            (Mesh mesh, Material material)? native = NativeClump(meshName, looks);
            if (native.HasValue)
            {
                // The base game's way: its own clump mesh and material, drawn 4 km out, tinted by altitude and the lush map.
                tree.mesh = native.Value.mesh;
                tree.material = native.Value.material;
                tree.viewRadius = NativeViewRadius;
                tree.meshRadius = NativeMeshRadius;
                altitude = new MinMax(NativeAltitudeLow, NativeAltitudeHigh);
                tree.AltIntensity = NativeAltIntensity;
                tree.LushIntensity = NativeLushIntensity;
            }
            else
            {
                if (!string.IsNullOrEmpty(meshName) && meshName.StartsWith(NativePrefix, StringComparison.Ordinal))
                    Plugin.Logger?.LogWarning("[Maps] " + entry.Manifest.displayName + ": the game has no " + meshName + " loaded; its trees use the kit clump.");
                tree.mesh = baseMesh;
                tree.material = baseMaterial;
                tree.viewRadius = baseView;
                tree.meshRadius = baseMeshRadius;
                tree.AltIntensity = baseAlt;
                tree.LushIntensity = baseLush;
                DressCanopy(entry, tree);
            }
            tree.PositionData = positions;
            tree.AltitudeRange = altitude;
            if (lush != null) tree.LushMap = lush;

            float reach = tree.viewRadius > 0f ? tree.viewRadius * DetailSettings.TreeRangeMultiplierMax + tree.meshRadius + 1f : 0f;
            int capacity;
            if (compressed)
            {
                MapForestCache.Bind(positions, entry.Bundle, entry.Field);
                float[] xz = MapForestCodec.DecodeXZ(data, out int decodedCount, out _);
                capacity = ForestVisibilityBudget.VisibleCapacityXZ(xz, decodedCount, entry.Manifest.sizeX, entry.Manifest.sizeY, reach);
            }
            else
            {
                capacity = ForestVisibilityBudget.VisibleCapacity(data, entry.Manifest.sizeX, entry.Manifest.sizeY, reach);
            }
            int sourceSlots = Mathf.Max(1024, count);
            tree.VisibleBufferSizePercent = Mathf.Min(1f, (capacity + 1f) / sourceSlots);
            visible += Mathf.Max(1024, Mathf.CeilToInt(sourceSlots * tree.VisibleBufferSizePercent));
            source += sourceSlots;
            planted += count;
            kept.Add(tree);
        }
    }

    private const string NativePrefix = "native:";
    private const float NativeViewRadius = 4000f, NativeMeshRadius = 100f, NativeAltitudeLow = 200f, NativeAltitudeHigh = 1200f,
        NativeAltIntensity = .3f, NativeLushIntensity = .8f;

    /// <summary>The mesh and material the game draws for a forest's "native:Name" mesh, if one is loaded.</summary>
    private static (Mesh mesh, Material material)? NativeClump(string meshName, List<(Mesh mesh, Material material)> looks)
    {
        if (string.IsNullOrEmpty(meshName) || !meshName.StartsWith(NativePrefix, StringComparison.Ordinal)) return null;
        string name = meshName.Substring(NativePrefix.Length);
        foreach (var look in looks)
            if (look.mesh.name == name) return look;
        return null;
    }

    private static void DressCanopy(MapEntry entry, TreeRenderer tree)
    {
        // The native renderer draws a whole clump per position. Its shader varies the canopy
        // within these ranges, leaving the game's culling, tree range and shadow passes intact.
        Material source = tree.material;
        if (!source.HasProperty("_ScaleMinMax") || !source.HasProperty("_ValueVariation") ||
            !source.HasProperty("_ColorLush") || !source.HasProperty("_ColorAltitude")) return;
        bool tropical = entry.Manifest.biome == "tropical";
        if (!tropical && entry.Manifest.biome != "desert") return;
        var canopy = new Material(source) { name = "BoscaliMapCanopy", hideFlags = HideFlags.DontUnloadUnusedAsset };
        entry.Owned.Add(canopy);
        canopy.SetVector("_ScaleMinMax", new Vector4(.80f, tropical ? 1.36f : 1.30f, 0f, 0f));
        canopy.SetVector("_ValueVariation", new Vector4(.54f, 1.09f, 0f, 0f));
        // The native lush mask also drives the ground. Keep grove interiors cool on the
        // islands and let the dry foothills shade from olive in the valleys to dusty sage.
        canopy.SetColor("_ColorLush", tropical ? new Color(.21f, .68f, .37f) : new Color(.46f, .61f, .27f));
        canopy.SetColor("_ColorAltitude", tropical ? new Color(.30f, .51f, .36f) : new Color(.50f, .53f, .35f));
        tree.material = canopy;
    }

    private static TreeRenderer Copy(TreeRenderer first)
    {
        TreeRenderer copy = first.gameObject.AddComponent<TreeRenderer>();
        foreach (FieldInfo field in GameRefs.TheaterAndAiRefs.TreeRendererFields)
            field.SetValue(copy, field.GetValue(first));
        return copy;
    }
}
