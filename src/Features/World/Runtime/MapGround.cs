using System;
using System.Collections.Generic;
using System.Reflection;
using NuclearOption.Effects;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Gives a custom map's ground the game's sand, grass, rock and farmland textures, and wires copied grass, tree and blast
/// systems to the map once it is loaded.
/// </summary>
internal static class MapGround
{
    /// <summary>The game's ground tiles, the same set on every shipped map: our shader's name, the game's property without its _b (colour,
    /// cover in alpha) and _n (normal), and the map skin that stands in when the game lacks one.</summary>
    private static readonly (string name, string property, int albedoId, int normalId, string skin)[] Tiles =
    {
        ("Dunes", "_layer0_macro", Shader.PropertyToID("_layer0_macro_b"), Shader.PropertyToID("_layer0_macro_n"), "dunes"),
        ("Sand", "_layer0_micro", Shader.PropertyToID("_layer0_micro_b"), Shader.PropertyToID("_layer0_micro_n"), "sand"),
        ("Grass", "_grass_macro", Shader.PropertyToID("_grass_macro_b"), Shader.PropertyToID("_grass_macro_n"), "grass"),
        ("GrassDetail", "_grass_micro", Shader.PropertyToID("_grass_micro_b"), Shader.PropertyToID("_grass_micro_n"), "grassDetail"),
        ("Lush", "_layer1_macro", Shader.PropertyToID("_layer1_macro_b"), Shader.PropertyToID("_layer1_macro_n"), "lush"),
        ("LushDetail", "_layer1_micro", Shader.PropertyToID("_layer1_micro_b"), Shader.PropertyToID("_layer1_micro_n"), "lush"),
        ("Rock", "_rocky_macro", Shader.PropertyToID("_rocky_macro_b"), Shader.PropertyToID("_rocky_macro_n"), "rock"),
        ("RockDetail", "_rocky_micro", Shader.PropertyToID("_rocky_micro_b"), Shader.PropertyToID("_rocky_micro_n"), "rock"),
        ("Cliff", "_cliff_macro", Shader.PropertyToID("_cliff_macro_b"), Shader.PropertyToID("_cliff_macro_n"), "rock"),
    };
    private const string EdgeNoise = "_SampleTexture2D_3bd9a1d970ff4fbc9888fa54a498dd5f_Texture_1_Texture2D",
        SnowTile = "_SampleTexture2D_2078a60cd77b4fe5ac255f456ca2afc8_Texture_1_Texture2D";
    private static readonly int EdgeNoiseId = Shader.PropertyToID(EdgeNoise);
    private static readonly int SnowTileId = Shader.PropertyToID(SnowTile);
    private static readonly int TileBasecolorId = Shader.PropertyToID("_tile_basecolor");

    /// <summary>The textures of the game's farmland material, which it drapes over its terrain as separate meshes.</summary>
    private const string FarmMaterial = "fields1";
    private const string WaterLakeMaterial = "Water_lake";
    private static readonly (string name, int propertyId)[] Farm =
    {
        ("Parcels", Shader.PropertyToID("_Macro_basecolor")),
        ("ParcelsN", Shader.PropertyToID("_Macro_normal")),
        ("Crops", Shader.PropertyToID("_Crops_basecolor")),
        ("CropsN", Shader.PropertyToID("_Crops_normal")),
        ("CropRows", Shader.PropertyToID("_Crops_mask")),
        ("Dirt", Shader.PropertyToID("_Dirt_basecolor")),
        ("DirtN", Shader.PropertyToID("_Dirt_normal")),
    };

    // The map's own layers: the bundle's texture, our shader's name, the game's property ID (the fallback ground mesh wears it).
    private static readonly (string texture, string name, int propertyId, bool hasProperty)[] Layers =
    {
        ("macro_normal", "MacroNormal", Shader.PropertyToID("_tile_normal"), true),
        ("macro_ao", "MacroAO", Shader.PropertyToID("_tile_ao"), true),
        ("splat_grass", "SplatGrass", Shader.PropertyToID("_grass_splat"), true),
        ("splat_rock", "SplatRock", Shader.PropertyToID("_rocky_splat"), true),
        ("splat_lush", "SplatLush", Shader.PropertyToID("_layer1_splat"), true),
        ("splat_extra", "SplatFields", 0, false),
    };

    private static readonly int VegColorId = Shader.PropertyToID("_veg_color");
    private static readonly int SnowMaskId = Shader.PropertyToID("_snowmask");
    private static readonly int ScaleMinMaxId = Shader.PropertyToID("_ScaleMinMax");
    private static readonly int ValueVariationId = Shader.PropertyToID("_ValueVariation");
    private static readonly int ColorLushId = Shader.PropertyToID("_ColorLush");
    private static readonly int ColorAltitudeId = Shader.PropertyToID("_ColorAltitude");
    private static Material cachedWaterLake;
    private static bool listed;

    internal static void ClearCachedStockMaterials() => cachedWaterLake = null;

    internal static Material ConsumeWaterLakeMaterial()
    {
        Material found = cachedWaterLake;
        cachedWaterLake = null;
        if (found != null) return found;
        foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
            if (m != null && m.name == WaterLakeMaterial) return m;
        return null;
    }

    private static void FindStockMaterials(out Material farm, out Material waterLake)
    {
        farm = null;
        waterLake = null;
        foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (m == null) continue;
            if (waterLake == null && m.name == WaterLakeMaterial)
            {
                waterLake = m;
                if (farm != null) break;
            }
            else if (farm == null && m.name == FarmMaterial && HasAllFarmTiles(m))
            {
                farm = m;
                if (waterLake != null) break;
            }
        }
    }

    private static bool HasAllFarmTiles(Material m)
    {
        for (int i = 0; i < Farm.Length; i++)
            if (Tile(m, Farm[i].propertyId) == null) return false;
        return true;
    }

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

        void Put(string name, int propertyId, bool hasProp, Texture texture)
        {
            entry.GroundTextures["_BS_" + name] = texture;
            if (hasProp && material.HasProperty(propertyId)) material.SetTexture(propertyId, texture);
        }
        Put("Macro", TileBasecolorId, true, colour);
        if (material.HasProperty(VegColorId)) material.SetTexture(VegColorId, colour);
        if (material.HasProperty(SnowMaskId)) material.SetTexture(SnowMaskId, Texture2D.blackTexture);
        foreach ((string texture, string name, int propertyId, bool hasProperty) in Layers)
        {
            var layer = entry.Bundle.LoadAsset<Texture2D>(texture);
            Put(name, propertyId, hasProperty, layer != null ? layer : name == "MacroNormal" ? Texture2D.normalTexture : name == "MacroAO" ? Texture2D.whiteTexture : Texture2D.blackTexture);
        }

        // All of the game's tiles or none: their alpha weighs the covers, which a map skin's does not.
        string missing = manifest.aloft != null ? "soil of another world" : FindMissingDonorTile(donor);   // no green Earth grass there
        entry.GroundNative = missing == null;
        foreach ((string name, _, int albedoId, int normalId, string skin) in Tiles)
        {
            Texture albedo = Tile(donor, albedoId), normal = Tile(donor, normalId);
            if (missing != null)
            {
                string worn = manifest.skins != null && manifest.skins.TryGetValue(skin, out string own) ? own : skin.ToLowerInvariant();
                Skin(entry, worn, out Texture2D skinAlbedo, out Texture2D skinNormal);
                albedo = skinAlbedo;
                normal = skinNormal;
            }
            Put(name, albedoId, true, albedo != null ? albedo : Texture2D.grayTexture);
            Put(name + "N", normalId, true, normal != null ? normal : Texture2D.normalTexture);
        }
        Put("Noise", 0, false, missing == null ? Tile(donor, EdgeNoiseId) : Texture2D.blackTexture);
        Put("Snow", 0, false, missing == null ? Tile(donor, SnowTileId) : Texture2D.whiteTexture);
        if (missing != null) Plugin.Logger?.LogWarning("[Maps] The game's terrain has no " + missing + "; " + manifest.displayName + " wears its own ground skins.");

        FindStockMaterials(out Material farm, out cachedWaterLake);
        if (farm != null)
        {
            for (int i = 0; i < Farm.Length; i++)
                Put(Farm[i].name, 0, false, farm.GetTexture(Farm[i].propertyId));
        }
        else
        {
            Put("SplatFields", 0, false, Texture2D.blackTexture);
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

    private static string FindMissingDonorTile(Material donor)
    {
        for (int i = 0; i < Tiles.Length; i++)
        {
            if (Tile(donor, Tiles[i].albedoId) == null) return Tiles[i].property + "_b";
            if (Tile(donor, Tiles[i].normalId) == null) return Tiles[i].property + "_n";
        }
        if (Tile(donor, EdgeNoiseId) == null) return EdgeNoise;
        if (Tile(donor, SnowTileId) == null) return SnowTile;
        return null;
    }

    private static Texture Tile(Material material, int propertyId) =>
        material != null && material.HasProperty(propertyId) && material.GetTexture(propertyId) is Texture2D tile && tile.width > 4 ? tile : null;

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

    internal static bool IsOurs(MapSettings map)
    {
        var all = MapCatalog.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i].Template == map || all[i].Live == map) return true;
        return false;
    }

    // Game 0.35 keeps no map prefabs: this finds only a vanilla map loaded right now. Our maps carry their systems from the
    // build's donor (CarrySystems), so Attach needs it only for a map built without them.
    internal static MapSettings[] VanillaMaps() =>
        Array.FindAll(Resources.FindObjectsOfTypeAll<MapSettings>(), m => m != null && !IsOurs(m));

    internal const string SystemsName = "BoscaliMapSystems";

    /// <summary>Copies the donor's height map, grass, tree and blast systems under an inactive holder in the template; Attach
    /// wires the live map's copy.</summary>
    internal static void CarrySystems(Transform root, MapSettings[] vanilla)
    {
        MapSettings donor = vanilla != null ? Array.Find(vanilla, p => p != null && p.GetComponentInChildren<DetailRenderer>(true) != null) : null;
        if (donor != null) Carry(root, donor);
    }

    private static GameObject Carry(Transform root, MapSettings donor)
    {
        var hosts = new List<GameObject>();
        void AddHosts<T>(T[] parts) where T : Component
        {
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null && !hosts.Contains(parts[i].gameObject)) hosts.Add(parts[i].gameObject);
        }
        AddHosts(donor.GetComponentsInChildren<TerrainHeightMap>(true));
        AddHosts(donor.GetComponentsInChildren<DetailRenderer>(true));
        AddHosts(donor.GetComponentsInChildren<BlastManager>(true));
        AddHosts(donor.GetComponentsInChildren<ShaderGlobalManager>(true));
        hosts.RemoveAll(h => hosts.Exists(other => other != h && h.transform.IsChildOf(other.transform)));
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
        MapEntry entry = null;
        var all = MapCatalog.All;
        for (int i = 0; i < all.Count; i++)
            if (instance.name == all[i].Manifest.prefabName || instance.name.StartsWith(all[i].Manifest.prefabName + "(", StringComparison.Ordinal))
            { entry = all[i]; break; }
        if (entry == null) { MapCatalog.CloseOthers(null); return; }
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
            MapSettings donor = Array.Find(VanillaMaps(), p => p.GetComponentInChildren<DetailRenderer>(true) != null);
            if (donor == null)
            {
                Plugin.Logger?.LogWarning("[Maps] No shipped map to copy grass and trees from; " + manifest.displayName + " stays bare.");
                return;
            }
            holder = Carry(instance.transform, donor);
        }
        var copies = new List<GameObject>(holder.transform.childCount);
        foreach (Transform child in holder.transform) copies.Add(child.gameObject);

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
            if (mask != null && grass.lushMaps != null)
            {
                var lush = new Texture2D[grass.lushMaps.Length];
                for (int i = 0; i < lush.Length; i++) lush[i] = mask;
                grass.lushMaps = lush;
            }
            GrassRenderer.GrassConfig[] blades = grass.config ?? Array.Empty<GrassRenderer.GrassConfig>();
            for (int i = 0; i < blades.Length; i++)
            {
                // Every shipped map draws its bushes from the second picture.
                blades[i].LushMultiplier *= blades[i].MainTextureIndex > 0 ? density * Mathf.Max(0f, cover.bushes) : density;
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
        TreeRenderer first = null;
        for (int i = 0; i < donors.Length; i++)
            if (donors[i] != null && donors[i].mesh != null && donors[i].material != null) { first = donors[i]; break; }
        var kept = new List<TreeRenderer>();
        int planted = 0, visible = 0, source = 0;
        // What each loaded renderer draws now, taken before the first one is re-dressed below.
        var looks = new List<(Mesh mesh, Material material)>();
        for (int i = 0; i < donors.Length; i++)
            if (donors[i] != null && donors[i].mesh != null && donors[i].material != null) looks.Add((donors[i].mesh, donors[i].material));
        foreach (TreeRenderer t in Resources.FindObjectsOfTypeAll<TreeRenderer>())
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
            // What grows on the floating islands: clumps of the map's own, each kind twice, a full mesh close by and a plain one further out.
            AssetBundle aloft = entry.Manifest.aloft != null ? MapAloft.Bundle(entry.Manifest.id) : null;
            if (aloft != null)
                foreach (TextAsset places in aloft.LoadAllAssets<TextAsset>())
                    for (int level = 0; level < 2; level++)
                        AddPlants(places, aloft.LoadAsset<Mesh>(places.name + "_" + level), aloft.LoadAsset<Material>(level == 1 && places.name.EndsWith("fern", StringComparison.Ordinal) ? "PlantsLow" : "Plants" + level), lush);
        }
        foreach (TreeRenderer spare in donors)
            if (spare != null && !kept.Contains(spare)) Object.Destroy(spare);
        detail.treeRenderers = kept.ToArray();
        batches = kept.Count;
        visibleSlots = visible;
        allSlots = source;
        return planted;

        void AddPlants(TextAsset places, Mesh mesh, Material material, Texture2D lush)
        {
            byte[] data = places.bytes;
            bool compressed = MapForestCodec.IsCompressed(data);
            int count = compressed ? MapForestCodec.Count(data) : data.Length / ForestVisibilityBudget.PositionBytes;
            if (count == 0 || (!compressed && data.Length % ForestVisibilityBudget.PositionBytes != 0) || mesh == null || material == null || !material.shader.isSupported)
            {
                Plugin.Logger?.LogWarning("[Maps] " + entry.Manifest.displayName + ": the plants " + places.name + " cannot be drawn.");
                return;
            }
            float share = material.GetFloat(PlainShare), range = share > 0f ? PlantsFar * share : PlantsNear;
            TreeRenderer tree = kept.Count == 0 ? first : Copy(first);
            tree.mesh = mesh;
            tree.material = material;
            tree.viewRadius = range;
            tree.meshRadius = PlantsRadius;
            tree.PositionData = places;
            if (lush != null) tree.LushMap = lush;
            float reach = range * DetailSettings.TreeRangeMultiplierMax + PlantsRadius + 1f;
            int capacity;
            if (compressed)
            {
                float[] xz = MapForestCodec.DecodeXZ(data, out int decodedCount, out _);
                capacity = ForestVisibilityBudget.VisibleCapacityXZ(xz, decodedCount, entry.Manifest.sizeX, entry.Manifest.sizeY, reach);
            }
            else
            {
                capacity = ForestVisibilityBudget.VisibleCapacity(data, entry.Manifest.sizeX, entry.Manifest.sizeY, reach);
            }
            Keep(tree, count, capacity);
        }

        void Keep(TreeRenderer tree, int count, int capacity)
        {
            int slots = Mathf.Max(1024, count);
            tree.VisibleBufferSizePercent = Mathf.Min(1f, (capacity + 1f) / slots);
            visible += Mathf.Max(1024, Mathf.CeilToInt(slots * tree.VisibleBufferSizePercent));
            source += slots;
            planted += count;
            kept.Add(tree);
        }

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
            Keep(tree, count, capacity);
        }
    }

    // As flora.py of the kit: a clump of the islands takes its plain mesh at the first distance and ends at the second.
    private static readonly int PlainShare = Shader.PropertyToID("_Far");   // of a plant material: 0 the full mesh, else how far the plain one goes
    internal const float PlantsNear = 900f, PlantsFar = 8000f;
    private const float PlantsRadius = 150f;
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
        if (!source.HasProperty(ScaleMinMaxId) || !source.HasProperty(ValueVariationId) ||
            !source.HasProperty(ColorLushId) || !source.HasProperty(ColorAltitudeId)) return;
        bool tropical = entry.Manifest.biome == "tropical";
        if (!tropical && entry.Manifest.biome != "desert") return;
        var canopy = new Material(source) { name = "BoscaliMapCanopy", hideFlags = HideFlags.DontUnloadUnusedAsset };
        entry.Owned.Add(canopy);
        canopy.SetVector(ScaleMinMaxId, new Vector4(.80f, tropical ? 1.36f : 1.30f, 0f, 0f));
        canopy.SetVector(ValueVariationId, new Vector4(.54f, 1.09f, 0f, 0f));
        // The native lush mask also drives the ground. Keep grove interiors cool on the
        // islands and let the dry foothills shade from olive in the valleys to dusty sage.
        canopy.SetColor(ColorLushId, tropical ? new Color(.21f, .68f, .37f) : new Color(.46f, .61f, .27f));
        canopy.SetColor(ColorAltitudeId, tropical ? new Color(.30f, .51f, .36f) : new Color(.50f, .53f, .35f));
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
