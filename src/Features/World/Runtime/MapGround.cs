using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

internal static class MapGround
{
    internal const string Sample = "_SampleTexture2D_", SampleEnd = "_Texture_1_Texture2D";
    private const string FieldCover = "_splat_fields";
    private const string BreakupTerrain = "Vector1_8215e5f818784b058d0f93c84222a604", BreakupNormal = "_normalBreakup",
        BreakupSplat = "Vector1_1d51f5d8cc7b4687b932a5b404890ae6";
    internal const string FieldsAngle = "3bd9a1d970ff4fbc9888fa54a498dd5f";

    private static readonly (string texture, string property, int fallback)[] Layers =
    {
        ("macro_normal", "_macro_normal", 2), ("macro_ao", "_macro_ao", 1), ("splat_grass", "_splat_grass", 0),
        ("splat_rock", "_splat_rock", 0), ("splat_lush", "_splat_lush", 0), ("splat_extra", FieldCover, 0),
    };

    internal static readonly Dictionary<string, (string[] albedo, string[] normal)> SkinSlots = new Dictionary<string, (string[], string[])>
    {
        ["sand"] = (new[] { "8fd7ac9820c240c383887165ff5b5476" }, new[] { "aea52007ac564f6fbe5b78277e135f0b" }),
        ["dunes"] = (new[] { "dacba2ee34424733acff4f8c92baea27" }, new[] { "a4670c2df1194ad9a22c4dbe817ab097" }),
        ["grass"] = (new[] { "674f68b33e3644b4acf5cea7b75e681f" }, new[] { "838acaebc3fd4aa599cb97870fc87e14" }),
        ["grassDetail"] = (new[] { "92633bd0becc4b749d681a31beaffbaa" }, new[] { "0c6460df7d7a4405aff8c488bbffc050" }),
        ["rock"] = (new[] { "5a49beebfe604041acd648420add582f" }, new[] { "3f967dd12e9c49af9fa80c834d7c5a19", "959d2f3a5ff8423b93bfc1fd0a56dd49" }),
        ["lush"] = (new[] { "f43950d91c9a4f2ea1cfb2f7a9ed314b" }, new[] { "5ed7e9e7492147fe9dbd547a9ad528c1" }),
        ["fields"] = (new[] { "1a4f7e08675c47d2a231a6bf2eacea9b" }, new[] { "a867fd84b3f5415caa454567fa1e5506" }),
    };

    private static readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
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
        if (!listed)
        {
            listed = true;
            Plugin.Logger?.LogInfo("[Maps] Ground uses the game's " + donor.shader.name + ": textures " + string.Join(", ", donor.GetTexturePropertyNames()) +
                "; breakup terrain " + Float(donor, BreakupTerrain) + ", normal " + Float(donor, BreakupNormal) + ", splat " + Float(donor, BreakupSplat) + ".");
            var scalars = new List<string>();
            for (int i = 0; i < donor.shader.GetPropertyCount(); i++)
            {
                ShaderPropertyType type = donor.shader.GetPropertyType(i);
                string one = donor.shader.GetPropertyName(i);
                if (type == ShaderPropertyType.Float || type == ShaderPropertyType.Range)
                    scalars.Add(one + "=" + donor.GetFloat(one).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture));
                else if (type == ShaderPropertyType.Vector)
                    scalars.Add(one + "=" + donor.GetVector(one).ToString("F3"));
            }
            Plugin.Logger?.LogInfo("[Maps] Terrain material scalars: " + string.Join(", ", scalars) + "; keywords: " + string.Join(",", donor.shaderKeywords) + ".");
        }
        Put(material, entry, "_macro_basecolor", colour);
        // The stock pairs are calibrated for the terrain graph's linear Overlay blend.
        // Keep them on the clone and load a bundled pair only when the game lacks one.
        int nativePairs = 0;
        bool hasFieldSkin = false;
        foreach (var slot in SkinSlots)
        {
            bool ready = slot.Value.albedo.All(HasTile) && slot.Value.normal.All(HasTile);
            if (ready)
            {
                nativePairs++;
                foreach (string id in slot.Value.albedo.Concat(slot.Value.normal)) entry.GroundTextures[Sample + id + SampleEnd] = material.GetTexture(Sample + id + SampleEnd);
            }
            else if (manifest.skins != null && manifest.skins.TryGetValue(slot.Key, out string name))
                ready = Skin(material, entry, slot.Key, name);
            // Game 0.35's terrain shader has none of 0.34's tiles: a slot the map does not skin takes the shared skin of its name.
            else if (donor == null || !material.HasProperty(Sample + slot.Value.albedo[0] + SampleEnd))
                ready = Skin(material, entry, slot.Key, slot.Key.ToLowerInvariant());
            if (slot.Key == "fields") hasFieldSkin = ready;
        }
        bool HasTile(string id)
        {
            string property = Sample + id + SampleEnd;
            return material.HasProperty(property) && material.GetTexture(property) is Texture2D tile && tile.width > 2 && tile.height > 2;
        }
        // The donor's field direction map is specific to its own landscape.
        if (hasFieldSkin && Has(material, Sample + FieldsAngle + SampleEnd))
            material.SetTexture(Sample + FieldsAngle + SampleEnd, Texture2D.grayTexture);
        Plugin.Logger?.LogInfo($"[Maps] {manifest.displayName} uses {nativePairs}/{SkinSlots.Count} native terrain texture pairs.");

        foreach ((string texture, string property, int fallback) in Layers)
        {
            var layer = property != FieldCover || hasFieldSkin ? entry.Bundle.LoadAsset<Texture2D>(texture) : null;
            Put(material, entry, property, layer != null ? layer : fallback == 2 ? Texture2D.normalTexture : fallback == 1 ? Texture2D.whiteTexture : Texture2D.blackTexture);
        }
        entry.GroundDetailScale = manifest.detailScale > 0f ? manifest.detailScale : material.HasProperty("_detail_scale") ? material.GetVector("_detail_scale").x : 0f;
        if (manifest.detailScale > 0f && material.HasProperty("_detail_scale"))
        {
            Vector4 scale = material.GetVector("_detail_scale");
            scale.x = scale.y = manifest.detailScale;
            material.SetVector("_detail_scale", scale);
        }
        MapManifest.Breakup breakup = manifest.breakup ?? new MapManifest.Breakup();
        SetBreakup(material, BreakupTerrain, breakup.terrain);
        SetBreakup(material, BreakupNormal, breakup.normal);
        SetBreakup(material, BreakupSplat, breakup.splat);
        if (SkinSlots.TryGetValue("sand", out (string[] albedo, string[] normal) sandIds) && reported.Add("readback"))
            foreach (string id in sandIds.albedo)
            {
                string property = Sample + id + SampleEnd;
                if (Has(material, property) && material.GetTexture(property) is Texture dressed)
                    Plugin.Logger?.LogInfo("[Maps] The sand ground detail is " + dressed.name + " (" + dressed.width + "x" + dressed.height + ").");
            }
        if (terrain != null)
            foreach (MeshRenderer renderer in terrain.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.name == "ice" || renderer.name == "ice_lod") continue;
                renderer.sharedMaterial = material;
                renderer.renderingLayerMask |= 3;
            }
        return true;
    }

    private static bool Skin(Material material, MapEntry entry, string slot, string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        var ids = SkinSlots[slot];
        var albedo = entry.Bundle.LoadAsset<Texture2D>("skin_" + name + "_b");
        var normal = entry.Bundle.LoadAsset<Texture2D>("skin_" + name + "_n");
        if (albedo == null && MapSharedTextures.LoadSkin(entry.Manifest.biome, name, out Texture2D sharedAlbedo, out Texture2D sharedNormal))
        {
            albedo = sharedAlbedo;
            if (normal == null) normal = sharedNormal;
        }
        if (albedo == null)
        {
            Plugin.Logger?.LogWarning("[Maps] " + entry.Manifest.displayName + " has no skin_" + name + "_b for the " + slot + " ground slot.");
            return false;
        }
        foreach (string id in ids.albedo) Put(material, entry, Sample + id + SampleEnd, albedo);
        foreach (string id in ids.normal) Put(material, entry, Sample + id + SampleEnd, normal != null ? normal : Texture2D.normalTexture);

        return true;
    }

    // Every ground layer goes into entry.GroundTextures, which the GPU terrain reads; the donor's material gets the ones its shader has.
    private static void Put(Material material, MapEntry entry, string property, Texture texture)
    {
        entry.GroundTextures[property] = texture;
        if (material.HasProperty(property)) material.SetTexture(property, texture);
    }

    internal static Texture GroundTexture(MapEntry entry, Material ground, string property) =>
        entry != null && entry.GroundTextures.TryGetValue(property, out Texture texture) ? texture
        : ground != null && ground.HasProperty(property) ? ground.GetTexture(property) : null;

    private static void SetBreakup(Material material, string property, float value)
    {
        if (value >= 0f && Has(material, property)) material.SetFloat(property, value);
    }

    private static string Float(Material material, string property) =>
        material.HasProperty(property) ? material.GetFloat(property).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) : "none";

    private static bool Has(Material material, string property)
    {
        if (material.HasProperty(property)) return true;
        if (reported.Add(material.shader.name + "." + property))
            Plugin.Logger?.LogWarning("[Maps] The game's " + material.shader.name + " has no " + property + "; that part of the map's look is skipped.");
        return false;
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
            AddForest(entry.Bundle.LoadAsset<TextAsset>("forest_native"), first.AltitudeRange, lush, null);
            if (kept.Count == 0)
            {
                for (int i = 0; i < forests.Length; i++)
                {
                    MapManifest.Forest forest = forests[i];
                    if (forest == null) continue;
                    AddForest(entry.Bundle.LoadAsset<TextAsset>("forest_" + i), new MinMax(forest.altitudeMin, forest.altitudeMax), lush, forest.mesh);
                }
            }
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
