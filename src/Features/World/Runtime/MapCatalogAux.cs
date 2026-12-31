using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using BepInEx.Bootstrap;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

using Mission = NuclearOption.SavedMission.Mission;
using BoscaliSummer.Core.Effects;

/// <summary>
/// Opens the bundle of scenery models shared by all custom maps, dresses them in the game's textures, and supplies the
/// shaders for instanced scenery and far trees.
/// </summary>
internal static class MapKitCatalog
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private static readonly KitManifest none = new KitManifest();
    private static AssetBundle bundle;
    private static AssetBundle instanceBundle;
    private static Shader instanceShader;
    private static ComputeShader instanceCullShader;
    private static ComputeShader treeBands;
    private static Shader treeMesh, treeImpostor, treeImpostorBake;
    private static GameObject root;
    private static KitManifest manifest;
    private static bool tried, dressed;
    private static bool triedInstanceShader;

    private static void LoadInstanceBundle()
    {
        if (triedInstanceShader) return;
        triedInstanceShader = true;
        instanceBundle = AssetStore.OpenBundle(MapCatalog.Prefix + "scenery-instancing.bundle", MaxBytes);
        if (instanceBundle == null) return;
        Shader shader = instanceBundle.LoadAsset<Shader>("Assets/Map/SceneryInstancing/MapSceneryInstanced.shader");
        instanceShader = shader != null && shader.isSupported ? shader : null;
        ComputeShader cull = instanceBundle.LoadAsset<ComputeShader>("Assets/Map/SceneryInstancing/SceneryCull.compute");
        if (cull != null && SystemInfo.supportsComputeShaders
            && cull.HasKernel("CSCullSingle") && cull.HasKernel("CSCullSplit") && cull.HasKernel("CSCullLod3"))
            instanceCullShader = cull;
        ComputeShader bands = instanceBundle.LoadAsset<ComputeShader>("Assets/Map/TreeLod/TreeBands.compute");
        if (bands != null && SystemInfo.supportsComputeShaders && bands.HasKernel("Split")) treeBands = bands;
        Shader nearMesh = instanceBundle.LoadAsset<Shader>("Assets/Map/TreeLod/TreeMesh.shader");
        treeMesh = nearMesh != null && nearMesh.isSupported ? nearMesh : null;
        Shader card = instanceBundle.LoadAsset<Shader>("Assets/Map/TreeLod/TreeImpostor.shader");
        treeImpostor = card != null && card.isSupported ? card : null;
        Shader bake = instanceBundle.LoadAsset<Shader>("Assets/Map/TreeLod/TreeImpostorBake.shader");
        treeImpostorBake = bake != null && bake.isSupported ? bake : null;
    }

    /// <summary>The far forest's shaders (TreeLod); false when this graphics card or bundle cannot run them.</summary>
    public static bool TreeShaders(out ComputeShader bands, out Shader card, out Shader bake)
    {
        LoadInstanceBundle();
        bands = treeBands;
        card = treeImpostor;
        bake = treeImpostorBake;
        return bands != null && card != null && bake != null;
    }

    /// <summary>GPU wind-swaying near tree clump shader (Boscali/TreeMesh); null if unavailable.</summary>
    public static Shader TreeMeshShader
    {
        get
        {
            LoadInstanceBundle();
            return treeMesh;
        }
    }

    public static Shader InstanceShader
    {
        get
        {
            LoadInstanceBundle();
            return instanceShader;
        }
    }

    public static ComputeShader InstanceCullShader
    {
        get
        {
            LoadInstanceBundle();
            return instanceCullShader;
        }
    }

    public static KitManifest Manifest
    {
        get
        {
            Open();
            return manifest ?? none;
        }
    }

    public static GameObject Prototype(string kind, int variant)
    {
        Open();
        Transform found = root != null ? root.transform.Find("kit_" + kind + "_" + variant) : null;
        return found != null ? found.gameObject : null;
    }

    private static Material FindKitMaterial(GameObject target)
    {
        if (target == null) return null;
        foreach (MeshRenderer r in target.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material m = r != null ? r.sharedMaterial : null;
            if (m != null && m.name == "KitModel") return m;
        }
        return null;
    }

    private static readonly int DetailTexId = Shader.PropertyToID("_DetailTex");
    private static readonly int DetailNormalId = Shader.PropertyToID("_DetailNormal");
    private static readonly int DecalTexId = Shader.PropertyToID("_DecalTex");
    private static readonly int[] SlotIds =
    {
        Shader.PropertyToID("_TexA"), Shader.PropertyToID("_TexB"),
        Shader.PropertyToID("_TexC"), Shader.PropertyToID("_TexD"),
    };
    private static readonly int[] NormalSlotIds =
    {
        Shader.PropertyToID("_TexAN"), Shader.PropertyToID("_TexBN"),
        Shader.PropertyToID("_TexCN"), Shader.PropertyToID("_TexDN"),
    };
    private static readonly int TexGainId = Shader.PropertyToID("_TexGain");
    private static readonly int AtlasId = Shader.PropertyToID("_Atlas");

    private static readonly Dictionary<string, int> WantedAlbedoSlots = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        { "concrete_paving_b", 0 }, { "hangar_b", 1 }, { "gabion_b", 2 }, { "rocky_b", 3 },
    };
    private static readonly Dictionary<string, int> WantedNormalSlots = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        { "concrete_paving_n", 0 }, { "hangar_n", 1 }, { "gabion_n", 2 }, { "rocky_n", 3 },
    };
    private static readonly string[] WantedAlbedoNames = { "concrete_paving_b", "hangar_b", "gabion_b", "rocky_b" };
    private static readonly string[] WantedNormalNames = { "concrete_paving_n", "hangar_n", "gabion_n", "rocky_n" };
    private static readonly float[] WantedAlbedoGains = { 2.45f, 2.1f, 2.3f, 2.2f };

    public static void Dress()
    {
        if (dressed) return;
        Open();
        Material material = FindKitMaterial(root);
        if (material == null) return;
        Plugin.Logger?.LogInfo("[Maps] Scenery kit surfaces: detail " +
            (material.GetTexture(DetailTexId) != null ? "on" : "off") +
            ", normal " + (material.GetTexture(DetailNormalId) != null ? "on" : "off") +
            ", decals " + (material.GetTexture(DecalTexId) != null ? "on" : "off") +
            ", textured " + (material.IsKeywordEnabled("_TEXTURED") ? "on" : "off") +
            ", detailKw " + (material.IsKeywordEnabled("_DETAIL") ? "on" : "off") + ".");
        var found = new Texture2D[4];
        var foundNormals = new Texture2D[4];
        int remaining = 8;
        foreach (Texture2D texture in Resources.FindObjectsOfTypeAll<Texture2D>())
        {
            if (texture == null) continue;
            string texName = texture.name;
            if (WantedAlbedoSlots.TryGetValue(texName, out int at) && found[at] == null)
            {
                found[at] = texture;
                if (--remaining == 0) break;
            }
            if (WantedNormalSlots.TryGetValue(texName, out int nat) && foundNormals[nat] == null)
            {
                foundNormals[nat] = texture;
                if (--remaining == 0) break;
            }
        }
        if (found[0] == null && found[1] == null && found[2] == null && found[3] == null)
        {
            Plugin.Logger?.LogInfo("[Maps] Scenery kit keeps its plain colours for now: the game has not loaded base textures yet.");
            return;
        }
        Vector4 gains = Vector4.one;
        for (int i = 0; i < 4; i++)
        {
            Texture2D tex = found[i];
            if (i == 3 && tex == null) tex = found[0];
            if (tex != null && material.HasProperty(SlotIds[i]))
            {
                material.SetTexture(SlotIds[i], tex);
                gains[i] = WantedAlbedoGains[i];
            }
            else gains[i] = 1f;
            Texture2D nrm = foundNormals[i];
            if (nrm != null && material.HasProperty(NormalSlotIds[i])) material.SetTexture(NormalSlotIds[i], nrm);
        }
        material.SetVector(TexGainId, gains);
        dressed = found[0] != null && found[1] != null && found[2] != null;
        var foundAlbedoNames = new List<string>(4);
        var foundNormalNames = new List<string>(4);
        for (int i = 0; i < 4; i++)
        {
            if (found[i] != null) foundAlbedoNames.Add(WantedAlbedoNames[i]);
            if (foundNormals[i] != null) foundNormalNames.Add(WantedNormalNames[i]);
        }
        Plugin.Logger?.LogInfo("[Maps] Scenery kit dressed: albedo [" +
            string.Join(", ", foundAlbedoNames) + "], normals [" +
            string.Join(", ", foundNormalNames) + "].");
    }

    public static void Close()
    {
        if (bundle != null) AssetStore.UnloadBundle(bundle, MapCatalog.Prefix + "mapkit.bskit", true);
        if (instanceBundle != null) AssetStore.UnloadBundle(instanceBundle, MapCatalog.Prefix + "scenery-instancing.bundle", true);
        bundle = null;
        instanceBundle = null;
        instanceShader = null;
        instanceCullShader = null;
        treeBands = null;
        treeMesh = treeImpostor = treeImpostorBake = null;
        triedInstanceShader = false;
        root = null;
        manifest = null;
        tried = dressed = false;
        MapSharedTextures.Close();
    }

    private static int AtlasFlag(string kind, bool instanced)
    {
        Transform found = root.transform.Find("kit_" + kind + "_0");
        MeshRenderer renderer = found != null ? found.GetComponentInChildren<MeshRenderer>(true) : null;
        Material material = renderer != null ? renderer.sharedMaterial : null;
        if (material == null || !material.HasProperty(AtlasId) || material.GetFloat(AtlasId) < .5f) return 0;
        return !instanced || (InstanceShader != null && InstanceShader.FindPropertyIndex("_Atlas") >= 0) ? 1 : 0;
    }

    private static void Open()
    {
        if (tried) return;
        tried = true;
        try
        {
            bool shipped = AssetStore.Has(MapCatalog.Prefix + "mapkit.bskit");
            bundle = AssetStore.OpenBundle(MapCatalog.Prefix + "mapkit.bskit", MaxBytes);
            root = bundle != null ? bundle.LoadAsset<GameObject>("MapKit") : null;
            var text = bundle != null ? bundle.LoadAsset<TextAsset>("kit") : null;
            manifest = text != null ? KitManifest.Parse(text.text) : null;
            if (root == null || manifest == null || manifest.kinds == null)
            {
                Plugin.Logger?.LogWarning("[Maps] No scenery kit: " + (!shipped ? "mapkit.bskit is not in this build (run nomod map kit)."
                    : bundle == null ? "Unity could not open mapkit.bskit."
                    : "mapkit.bskit has no MapKit prefab or kit list."));
                Close();
                tried = true;
                return;
            }
            var validKinds = new List<KitManifest.Kind>(manifest.kinds.Length);
            int totalVariants = 0;
            for (int i = 0; i < manifest.kinds.Length; i++)
            {
                KitManifest.Kind k = manifest.kinds[i];
                if (k == null || string.IsNullOrEmpty(k.name)) continue;
                validKinds.Add(k);
                totalVariants += k.variants;
            }
            manifest.kinds = validKinds.ToArray();
            Plugin.Logger?.LogInfo("[Maps] Scenery kit opened: " + manifest.kinds.Length + " kinds, " + totalVariants + " shapes." +
                " Atlas: mirror_field (instanced) _Atlas = " + AtlasFlag("mirror_field", true) + ", cargo_ship (solid) _Atlas = " + AtlasFlag("cargo_ship", false) + ".");
        }
        catch (Exception error)
        {
            Plugin.Logger?.LogError("[Maps] The scenery kit could not be opened: " + error.Message);
            Close();
            tried = true;
        }
    }
}

/// <summary>Shared map texture bundle (map-shared-tex.bundle in maps-shared.bsa): holds deduplicated city plot/district
/// textures and procedural biome ground skins so individual .bsmap bundles don't embed 4x duplicate copies.</summary>
internal static class MapSharedTextures
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private static AssetBundle bundle;
    private static bool tried;

    private static AssetBundle Bundle
    {
        get
        {
            if (tried) return bundle;
            tried = true;
            bundle = AssetStore.OpenBundle(MapCatalog.Prefix + "map-shared-tex.bundle", MaxBytes);
            if (bundle != null)
                Plugin.Logger?.LogInfo("[Maps] Shared map textures opened (map-shared-tex.bundle).");
            return bundle;
        }
    }

    internal static Texture2D Load(string assetName)
    {
        AssetBundle b = Bundle;
        return b != null && !string.IsNullOrEmpty(assetName) ? b.LoadAsset<Texture2D>(assetName) : null;
    }

    internal static bool LoadSkin(string biome, string name, out Texture2D albedo, out Texture2D normal)
    {
        albedo = null;
        normal = null;
        AssetBundle b = Bundle;
        if (b == null || string.IsNullOrEmpty(name)) return false;
        string canonical = CanonicalSkinName(biome, name);
        albedo = b.LoadAsset<Texture2D>("skin_" + canonical + "_b");
        normal = b.LoadAsset<Texture2D>("skin_" + canonical + "_n");
        if (albedo == null && !string.Equals(canonical, name, StringComparison.Ordinal))
        {
            albedo = b.LoadAsset<Texture2D>("skin_" + name + "_b");
            normal = b.LoadAsset<Texture2D>("skin_" + name + "_n");
        }
        return albedo != null;
    }

    internal static string CanonicalSkinName(string biome, string name)
    {
        if (string.Equals(name, "sand", StringComparison.Ordinal))
            return string.Equals(biome, "tropical", StringComparison.OrdinalIgnoreCase) ? "tropical_sand" : "sand";
        if (string.Equals(name, "dunes", StringComparison.Ordinal))
            return string.Equals(biome, "tropical", StringComparison.OrdinalIgnoreCase) ? "tropical_dunes"
                : string.Equals(biome, "arctic", StringComparison.OrdinalIgnoreCase) ? "arctic_dunes" : "dunes";
        if (string.Equals(name, "rock", StringComparison.Ordinal))
            return string.Equals(biome, "arctic", StringComparison.OrdinalIgnoreCase) ? "arctic_rock" : "rock";
        return name;
    }

    private static readonly int DetailTexId = Shader.PropertyToID("_DetailTex");
    private static readonly int AtlasTexId = Shader.PropertyToID("_AtlasTex");
    private static readonly int AtlasNormalId = Shader.PropertyToID("_AtlasNormal");

    internal static void BindPlotMaterials(Transform root, MapEntry entry)
    {
        if (root == null || entry == null) return;
        var clones = new Dictionary<Material, Material>();
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer == null) continue;
            Material src = renderer.sharedMaterial;
            if (src == null) continue;
            string name = src.name;
            bool isTunnelRock = string.Equals(name, "MapTunnelRock", StringComparison.Ordinal);
            bool isStreet = string.Equals(name, "MapStreet", StringComparison.Ordinal);
            string kind = name.StartsWith("MapPlot_", StringComparison.Ordinal) ? name.Substring("MapPlot_".Length) : null;
            string cityMat = name.StartsWith("CityMat_", StringComparison.Ordinal) ? name.Substring("CityMat_".Length) : null;
            if (!isTunnelRock && !isStreet && string.IsNullOrEmpty(kind) && string.IsNullOrEmpty(cityMat)) continue;
            if (!isTunnelRock && Bundle == null) continue;
            if (!string.IsNullOrEmpty(cityMat) && src.HasProperty(AtlasTexId) && src.GetTexture(AtlasTexId) != null) continue;

            if (!clones.TryGetValue(src, out Material bound))
            {
                bound = new Material(src) { name = src.name, hideFlags = HideFlags.DontUnloadUnusedAsset };
                if (isTunnelRock)
                {
                    Texture rockAlbedo = entry.GroundTextures.TryGetValue("_BS_Rock", out Texture rt) ? rt : null;
                    Texture rockNormal = entry.GroundTextures.TryGetValue("_BS_RockN", out Texture rn) ? rn : null;
                    if (rockAlbedo == null || rockNormal == null)
                    {
                        MapGround.Skin(entry, "rock", out Texture2D sb, out Texture2D sn);
                        if (rockAlbedo == null) rockAlbedo = sb;
                        if (rockNormal == null) rockNormal = sn;
                    }
                    if (rockAlbedo != null && bound.HasProperty(AtlasTexId)) bound.SetTexture(AtlasTexId, rockAlbedo);
                    if (rockNormal != null && bound.HasProperty(AtlasNormalId)) bound.SetTexture(AtlasNormalId, rockNormal);
                }
                else if (isStreet)
                {
                    if (bound.HasProperty(DetailTexId) && bound.GetTexture(DetailTexId) == null)
                    {
                        Texture2D street = Load("district_street");
                        if (street != null) bound.SetTexture(DetailTexId, street);
                    }
                }
                else if (!string.IsNullOrEmpty(cityMat))
                {
                    if (bound.HasProperty(AtlasTexId) && bound.GetTexture(AtlasTexId) == null)
                    {
                        Texture2D albedo = Load("city_" + cityMat + "_b");
                        if (albedo != null)
                        {
                            albedo.mipMapBias = -0.25f;
                            bound.SetTexture(AtlasTexId, albedo);
                        }
                    }
                    if (bound.HasProperty(AtlasNormalId) && bound.GetTexture(AtlasNormalId) == null)
                    {
                        Texture2D nrm = Load("city_" + cityMat + "_n");
                        if (nrm != null)
                        {
                            nrm.mipMapBias = -0.25f;
                            bound.SetTexture(AtlasNormalId, nrm);
                        }
                    }
                }
                else
                {
                    if (bound.HasProperty(AtlasTexId) && bound.GetTexture(AtlasTexId) == null)
                    {
                        Texture2D albedo = Load("plot_" + kind + "_b");
                        if (albedo != null) bound.SetTexture(AtlasTexId, albedo);
                    }
                    if (bound.HasProperty(AtlasNormalId) && bound.GetTexture(AtlasNormalId) == null)
                    {
                        Texture2D nrm = Load("plot_" + kind + "_n");
                        if (nrm != null) bound.SetTexture(AtlasNormalId, nrm);
                    }
                    if (bound.HasProperty(DetailTexId) && bound.GetTexture(DetailTexId) == null)
                    {
                        Texture2D dist = Load("district_" + kind);
                        if (dist != null) bound.SetTexture(DetailTexId, dist);
                    }
                }
                clones[src] = bound;
                entry.Owned.Add(bound);
            }
            renderer.sharedMaterial = bound;
        }
    }

    internal static void Close()
    {
        if (bundle != null) AssetStore.UnloadBundle(bundle, MapCatalog.Prefix + "map-shared-tex.bundle", true);
        bundle = null;
        tried = false;
    }
}

/// <summary>Associates compressed forest_native TextAssets with their map's TerrainField so ScatterLoad can reconstruct
/// Y on the fly without retaining decoded Vector3[] arrays in RAM.</summary>
internal static class MapForestCache
{
    private sealed class Entry
    {
        internal AssetBundle Owner;
        internal TerrainField Field;
    }

    private static readonly Dictionary<TextAsset, Entry> Entries = new Dictionary<TextAsset, Entry>();

    internal static void Bind(TextAsset asset, AssetBundle owner, TerrainField field)
    {
        if (asset == null) return;
        Entries[asset] = new Entry { Owner = owner, Field = field };
    }

    internal static TerrainField FieldFor(TextAsset asset)
    {
        if (asset != null && Entries.TryGetValue(asset, out Entry e)) return e.Field;
        return MapCatalog.Loaded()?.Field;
    }

    internal static void Remove(AssetBundle owner)
    {
        if (owner == null || Entries.Count == 0) return;
        var stale = new List<TextAsset>();
        foreach (KeyValuePair<TextAsset, Entry> kv in Entries)
            if (kv.Key == null || kv.Value.Owner == owner) stale.Add(kv.Key);
        for (int i = 0; i < stale.Count; i++) Entries.Remove(stale[i]);
    }

    internal static void Clear() => Entries.Clear();
}

/// <summary>
/// The Boscali Summer Maps group in the mission menu: makes a free flight and the game modes for every custom map by
/// writing its airbases and buildings into the game's free flight.
/// </summary>
internal sealed class MapMissions
{
    private readonly Group group;
    private readonly MissionGroup[] groups;

    internal MapMissions()
    {
        group = new Group();
        groups = new MissionGroup[] { group };
    }

    internal IReadOnlyList<MissionGroup> Groups() => MapCatalog.All.Count > 0 ? groups : Array.Empty<MissionGroup>();

    internal Mission Launch(string name)
    {
        if (!Find(name, out _, out _)) return null;
        MissionGroup.Init();
        if (MissionSaveLoad.TryLoad(new MissionKey(name, group), out Mission mission, out string error)) return mission;
        Plugin.Logger?.LogWarning("[Maps] Could not load the " + name + " mission: " + error);
        return null;
    }

    internal string Label(MissionKey key) =>
        ReferenceEquals(key.Group, group) && Find(key.Key, out MapEntry entry, out MapMode mode)
            ? (mode != null ? mode.name.ToUpperInvariant() : "FREE FLIGHT") + " / " + entry.Manifest.MenuName : null;

    private static string Title(MapEntry entry, MapMode mode) => entry.Manifest.displayName + " - " + mode.name;

    private static bool Find(string name, out MapEntry entry, out MapMode mode)
    {
        entry = null;
        mode = null;
        foreach (MapEntry e in MapCatalog.All)
        {
            MapMode m = null;
            for (int i = 0; i < e.Modes.Length; i++)
            {
                if (string.Equals(Title(e, e.Modes[i]), name, StringComparison.OrdinalIgnoreCase))
                {
                    m = e.Modes[i];
                    break;
                }
            }
            if (m == null && !string.Equals(e.Manifest.displayName, name, StringComparison.OrdinalIgnoreCase)) continue;
            entry = e;
            mode = m;
            return true;
        }
        return false;
    }

    private sealed class Group : MissionGroup
    {
        internal Group() : base("Boscali Summer Maps") { }

        public override IEnumerable<MissionKey> GetMissions()
        {
            var keys = new List<MissionKey>();
            foreach (MapEntry e in MapCatalog.All)
            {
                keys.Add(new MissionKey(e.Manifest.displayName, this));
                for (int i = 0; i < e.Modes.Length; i++)
                    keys.Add(new MissionKey(Title(e, e.Modes[i]), this));
            }
            return keys;
        }

        public override bool TryGetJson(MissionKey key, out string json)
        {
            json = null;
            if (!ReferenceEquals(key.Group, this) || !Find(key.Key, out MapEntry entry, out MapMode mode)) return false;
            try
            {
                JObject root;
                using (var reader = new JsonTextReader(new StringReader(MissionGroup.Default.ReadFirst() ?? "")) { DateParseHandling = DateParseHandling.None })
                    root = JObject.Load(reader);
                if (!(root["MapKey"] is JObject map)) root["MapKey"] = map = new JObject();
                map["Type"] = 1;
                map["Path"] = entry.Manifest.prefabName;
                if (root["missionSettings"] is JObject settings)
                    settings["description"] = string.IsNullOrEmpty(entry.Manifest.description)
                        ? entry.Manifest.displayName + ". An empty mission; build your own in the mission editor." : entry.Manifest.description;

                MapManifest.MissionWeather weather = entry.Manifest.mission;
                if (weather != null)
                {
                    if (!(root["environment"] is JObject environment)) root["environment"] = environment = new JObject();
                    environment["weatherIntensity"] = Mathf.Clamp01(weather.conditions);
                    environment["cloudAltitude"] = weather.cloudBaseM;
                    if (weather.windSpeed > 0f)
                    {
                        environment["windSpeed"] = weather.windSpeed;
                        environment["windHeading"] = weather.windHeading;
                    }
                    else environment["windSpeed"] = ((float?)environment["windSpeed"] ?? 0f) * weather.windScale;
                }

                if (entry.Manifest.stats != null && entry.Manifest.stats.landPercent >= 99.9f) root["ships"] = new JArray();
                if (entry.Manifest.stats != null && entry.Manifest.stats.landPercent < 1f) root["vehicles"] = new JArray();   // the base mission's trucks would stand in the sea
                if (entry.Manifest.OpenSea) OpenSea(root);
                if (mode != null)
                {
                    if (mode.mission != null) root.Merge(mode.mission, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
                    if (mode.bote != null && Chainloader.PluginInfos.ContainsKey("com.minec.bote"))
                        root.Merge(mode.bote, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Concat });
                }
                Own(root, entry.Manifest, mode);
                Stand(root, entry.Manifest, mode?.sides);
                if (mode != null && root["airbases"] is JArray bases)
                {
                    var airbaseLog = new List<string>(bases.Count);
                    for (int i = 0; i < bases.Count; i++)
                        if (bases[i] is JObject a)
                            airbaseLog.Add((string)a["UniqueName"] + "=" + ((bool?)a["Disabled"] == true ? "off" : (string)a["faction"]));
                    Plugin.Logger?.LogInfo("[Maps] " + key.Key + " airbases: " + string.Join(", ", airbaseLog));
                }
                json = root.ToString(Formatting.None);
                return true;
            }
            catch (Exception error) when (error is JsonException || error is InvalidOperationException)
            {
                Plugin.Logger?.LogWarning("[Maps] Could not make the " + key.Key + " mission: " + error.Message);
                return false;
            }
        }

        // The game's free flight stands on its own map's land, so none of its units fit open sea. Meridian gets a side there:
        // the ship on that sea is theirs.
        private static void OpenSea(JObject root)
        {
            foreach (string list in new[] { "aircraft", "vehicles", "ships", "buildings", "airbases" }) root[list] = new JArray();
            if (root["factions"] is JArray sides && sides.Count > 0 && sides[0] is JObject first)
            {
                var meridian = (JObject)first.DeepClone();
                meridian["factionName"] = SideNames.Pmc;
                sides.Add(meridian);
            }
            foreach (JToken camera in new List<JToken>(root.SelectTokens("$..cameraStartPosition")))
                if (camera is JObject start) start["IsOverride"] = false;
            // At anchor she swings into the wind: over the bow, and as strong as she can sail (15 knots). Planes need it to stop on her deck.
            if (!(root["environment"] is JObject environment)) root["environment"] = environment = new JObject();
            environment["windHeading"] = 180f;
            environment["windSpeed"] = 7.7f;
            environment["windRandom"] = 0f;
        }

        private static void Own(JObject root, MapManifest manifest, MapMode mode)
        {
            if (!(root["airbases"] is JArray airbases)) root["airbases"] = airbases = new JArray();
            for (int n = 0; n < manifest.strips.Length; n++)
            {
                MapManifest.Strip strip = manifest.strips[n];
                string name = manifest.displayName + " Strip " + (n + 1);
                JObject airbase = null;
                for (int i = 0; i < airbases.Count; i++)
                    if (airbases[i] is JObject cand && (string)cand["UniqueName"] == name) { airbase = cand; break; }
                if (airbase == null)
                {
                    string side = strip?.side == "red" ? "Primeva" : strip?.side == "blue" ? "Boscali" : "Neutral";
                    airbases.Add(airbase = mode != null
                        ? new JObject { ["UniqueName"] = name, ["faction"] = "None", ["Disabled"] = true, ["Capturable"] = false }
                        : new JObject { ["UniqueName"] = name, ["faction"] = side, ["Capturable"] = true });
                }
                if (strip == null) continue;
                airbase["DisplayName"] = string.IsNullOrEmpty(strip.name) ? name : strip.name;
                airbase["Center"] = new JObject { ["x"] = strip.x, ["y"] = strip.y, ["z"] = strip.z };
                airbase["SelectionPosition"] = new JObject { ["x"] = strip.x, ["y"] = strip.y, ["z"] = strip.z };
                if (strip.HasAirfieldPlan) airbase["Tower"] = MapAirfields.TowerName(manifest, n) ?? "";
            }
        }

        private static void Stand(JObject root, MapManifest manifest, Dictionary<string, string> sides)
        {
            if (manifest.structures == null || manifest.structures.Length == 0) return;
            if (!(root["buildings"] is JArray buildings)) root["buildings"] = buildings = new JArray();
            if (!(root["scenery"] is JArray scenery)) root["scenery"] = scenery = new JArray();
            for (int n = 0; n < manifest.structures.Length; n++)
            {
                MapManifest.Structure s = manifest.structures[n];
                if (s == null || string.IsNullOrEmpty(s.type)) continue;
                if (s.airbase >= 0 && (!s.scenery || s.airbase >= manifest.strips.Length ||
                    manifest.strips[s.airbase]?.HasAirfieldPlan != true)) continue;
                Quaternion turn = Quaternion.Euler(0f, s.yaw, 0f);
                var position = new Vector3(s.x, s.y, s.z);

                string owner = sides != null && sides.TryGetValue("loose", out string free) ? free :
                    sides != null && sides.TryGetValue(s.side ?? "", out string named) ? named : s.side == "red" ? "Primeva" : s.side == "blue" ? "Boscali" : "";
                var unit = new JObject
                {
                    ["type"] = s.type,
                    ["faction"] = !string.IsNullOrEmpty(owner) ? owner : s.scenery ? "" : "Neutral",
                    ["UniqueName"] = "bs_" + s.type + "_" + n,
                    ["globalPosition"] = new JObject { ["x"] = position.x, ["y"] = position.y, ["z"] = position.z },
                    ["rotation"] = new JObject { ["x"] = turn.x, ["y"] = turn.y, ["z"] = turn.z, ["w"] = turn.w },
                    ["CaptureStrength"] = new JObject { ["IsOverride"] = false, ["Value"] = 0f },
                    ["CaptureDefense"] = new JObject { ["IsOverride"] = false, ["Value"] = 25f },
                };
                if (s.scenery)
                {
                    unit["indestructible"] = false;
                    scenery.Add(unit);
                    continue;
                }
                unit["capturable"] = false;
                unit["Airbase"] = "";
                unit["factoryOptions"] = new JObject { ["productionType"] = "", ["productionTime"] = 900f };
                buildings.Add(unit);
            }
        }

        public override UniTask<Sprite> GetPreview(string key, CancellationToken token = default) =>
            UniTask.FromResult(Find(key, out MapEntry entry, out _) ? entry.Details.MapImage : null);
    }
}

internal static class MapHorizon
{
    internal static void Attach(Transform root)
    {
        Transform horizon = root != null ? root.Find("Horizon") : null;
        if (horizon == null) return;
        horizon.gameObject.layer = 0;
        foreach (Collider solid in horizon.GetComponentsInChildren<Collider>(true)) solid.enabled = false;
        foreach (Renderer drawn in horizon.GetComponentsInChildren<Renderer>(true))
        {
            drawn.shadowCastingMode = ShadowCastingMode.Off;
            drawn.receiveShadows = false;
            drawn.lightProbeUsage = LightProbeUsage.Off;
        }
        MapCatalog.Log?.LogInfo("[Maps] horizon attached: " + horizon.childCount + " sectors");
    }
}

internal static class MapVault
{
    /// <summary>The vault comes in a bundle of its own beside the map's: the prefab "Vault", already in its place on the map.</summary>
    public static void Attach(Transform root, string mapId)
    {
        AssetBundle bundle = AssetStore.Bundle(MapCatalog.Prefix + mapId + ".vault.bundle");
        GameObject prefab = bundle != null ? bundle.LoadAsset<GameObject>("Vault") : null;
        if (prefab == null) return;
        GameObject vault = UnityEngine.Object.Instantiate(prefab, root, false);
        vault.name = "Vault";
        foreach (Transform part in vault.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
        vault.AddComponent<VaultView>();
        MapCatalog.Log?.LogInfo("[Maps] vault attached: " + vault.transform.childCount + " parts");
    }

    /// <summary>Walks the bore's axis: a floor over the game's -50 m limit under every point, and no wall nearer than the bore's own.</summary>
    public static string Probe()
    {
        VaultView vault = UnityEngine.Object.FindFirstObjectByType<VaultView>();
        if (vault == null) return "vault probe: no vault on this map";
        string where = "";
        int points = 0, under = 0, blocked = 0, mask = PhysicsLayers.StaticsMask;
        for (float z = 20f; z < vault.Length; z += 20f)
        {
            Vector3 at = vault.transform.TransformPoint(0f, 45f, z), right = vault.transform.right;
            points++;
            if (!Physics.Linecast(at, new Vector3(at.x, Datum.LocalSeaY - 51f, at.z), mask)) under++;
            RaycastHit hit = default;
            bool Hits(Vector3 way, float reach) => Physics.SphereCast(at, 5f, way, out hit, reach, mask, QueryTriggerInteraction.Ignore);
            if (!Physics.CheckSphere(at, 25f, mask, QueryTriggerInteraction.Ignore) &&
                !Hits(right, 100f) && !Hits(-right, 100f) && !Hits(Vector3.up, 55f) && !Hits(Vector3.down, 35f)) continue;
            blocked++;
            where += " | " + (hit.collider == null ? "sphere at " + z : hit.collider.name + " " + vault.transform.InverseTransformPoint(hit.point));
        }
        return "vault probe: " + points + " points, " + under + " under terrain, " + blocked + " blocked" + where;
    }
}

/// <summary>What a vault costs and how it looks to each camera: nothing is drawn from far outside, close detail only close up,
/// and while a camera renders from deep inside, the sun, the sky's light and the fog are out. This client only.</summary>
internal sealed class VaultView : MonoBehaviour
{
    private const float HalfWidth = 270f, Height = 122f, Seen = 9000f, MouthSeen = 25000f, Near = 1100f;   // the bore, its deepest hangar
    private static readonly int From = Shader.PropertyToID("_BS_VaultFrom"), Along = Shader.PropertyToID("_BS_VaultAlong");
    private Renderer[] far, near;
    private bool[] mouth;
    private float length;
    internal float Length => length;
    private readonly CameraDark camera = new CameraDark();

    private void OnEnable()
    {
        int n = transform.childCount;
        far = new Renderer[n];
        near = new Renderer[n];
        mouth = new bool[n];
        for (int i = 0; i < n; i++)
        {
            Transform part = transform.GetChild(i), detail = part.Find("near");
            far[i] = part.GetComponent<Renderer>();
            near[i] = detail != null ? detail.GetComponent<Renderer>() : null;
            mouth[i] = part.name == "north" || part.name == "south";
            length = Mathf.Max(length, part.localPosition.z);
        }
        RenderPipelineManager.beginCameraRendering += Begin;
        RenderPipelineManager.endCameraRendering += End;
        WeatherState.AddCameraExclusion(Sheltered);
    }

    private void OnDisable()
    {
        WeatherState.RemoveCameraExclusion(Sheltered);
        RenderPipelineManager.beginCameraRendering -= Begin;
        RenderPipelineManager.endCameraRendering -= End;
        camera.Restore();
    }

    private void LateUpdate()
    {
        Camera view = WorldEffectCamera.Main;
        if (view == null) return;
        Vector3 at = transform.InverseTransformPoint(view.transform.position);
        bool inside = Deep(at) > 0f;
        // From outside the bore shows only through a mouth, so only to a camera out in front of one.
        float north = at.magnitude, south = new Vector3(at.x, at.y, at.z - length).magnitude;
        bool bore = inside || (at.z < 0f && north < Seen) || (at.z > length && south < Seen);
        for (int i = 0; i < far.Length; i++)
        {
            float gap = Mathf.Abs(at.z - far[i].transform.localPosition.z - (mouth[i] ? 0f : 120f));
            if (mouth[i]) gap = far[i].transform.localPosition.z > 0f ? south : north;
            bool shown = mouth[i] ? gap < MouthSeen : bore;
            if (far[i].enabled != shown) far[i].enabled = shown;
            if (near[i] == null) continue;
            shown &= gap < Near;
            if (near[i].enabled != shown) near[i].enabled = shown;
        }
    }

    /// <summary>Metres in from the nearer mouth of a point in the vault's own space; 0 outside.</summary>
    private float Deep(Vector3 at) =>
        Mathf.Abs(at.x) < HalfWidth && at.y > -5f && at.y < Height ? Mathf.Max(0f, Mathf.Min(at.z, length - at.z)) : 0f;

    // Far enough in that cloud would only be drawn over the walls.
    private bool Sheltered(Camera view) => Deep(transform.InverseTransformPoint(view.transform.position)) > 200f;

    // Around one camera's rendering, not per frame: the game and the weather keep writing these, each from what it last read.
    private void Begin(ScriptableRenderContext context, Camera view)
    {
        camera.Restore();
        float dark = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 650f, Deep(transform.InverseTransformPoint(view.transform.position))));
        Vector3 from = transform.position, way = transform.forward;
        Shader.SetGlobalVector(From, new Vector4(from.x, from.y, from.z, length));
        Shader.SetGlobalVector(Along, new Vector4(way.x, way.y, way.z, dark));
        LevelInfo level = LevelInfo.i;
        if (dark <= 0f || level == null) return;
        camera.Apply(level, dark, dark, Sheltered(view), new Color(.95f, .86f, .72f), new Color(.62f, .57f, .49f), new Color(.42f, .39f, .35f), .15f, 3e-5f, new Color(.42f, .4f, .37f));
    }

    private void End(ScriptableRenderContext context, Camera view) => camera.Restore();
}
