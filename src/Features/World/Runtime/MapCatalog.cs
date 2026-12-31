using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NuclearOption.Effects;
using NuclearOption.SavedMission;
using NuclearOption.SceneLoading;
using UnityEngine;
using UnityEngine.SceneManagement;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

internal sealed class MapMode
{
    public string name = "";
    public Dictionary<string, string> sides = null;
    public JObject mission = null, bote = null;
}

internal sealed class MapEntry
{
    public MapManifest Manifest;
    public MapMode[] Modes = Array.Empty<MapMode>();

    public string Hash;
    public MapDetails Details;

    public Sprite Card;
    public AssetBundle Bundle;

    public MapSettings Template;

    public MapSettings Live;
    public bool BuildFailed;

    public readonly List<Object> Owned = new List<Object>();
    public readonly List<MapScenery.PlacementBatch> SceneryInstances = new List<MapScenery.PlacementBatch>();

    /// <summary>A GPU-terrain bundle's base field on the CPU, its height texture and quadtree nodes; null on a mesh bundle.</summary>
    public TerrainField Field;
    public Texture2D HeightTexture;
    public float[] Nodes;
    public Material GroundMaterial;
    /// <summary>The dressed ground layers and tiles by the GPU terrain shader's name for them.</summary>
    public readonly Dictionary<string, Texture> GroundTextures = new Dictionary<string, Texture>(StringComparer.Ordinal);
    /// <summary>The tiles are the game's own (cover in alpha), not the map's skins.</summary>
    public bool GroundNative;
    public double ColliderMs;
    public long ColliderWorkingSetMiB;
}

/// <summary>
/// Finds the mod's custom maps in the asset packs, lists them in the game's map menu, and loads, builds and unloads each
/// one when the game asks for its scene.
/// </summary>
internal static class MapCatalog
{
    internal const string Prefix = "BoscaliSummer.Maps.";
    private const string Sidecar = ".map.json";
    private const long MaxBundleBytes = 1076L * 1024 * 1024;
    private const long CompanionMaxBytes = 192L * 1024 * 1024;
    private const int MaxSidecarBytes = 32 * 1024 * 1024;   // a map.json with city-block plot meshes runs past 4 MiB (ashkara 4.4)
    private static readonly string[] CompanionParts = { ".built.bundle", ".caves.bundle", ".vault.bundle", ".aloft.bundle" };
    private static List<MapEntry> entries;
    private static int entriesRevision = -1;
    internal static BepInEx.Logging.ManualLogSource Log;

    public static IReadOnlyList<MapEntry> All
    {
        get
        {
            int rev = AssetStore.MountRevision;
            if (entries == null || entriesRevision != rev)
            {
                entriesRevision = rev;
                entries = Scan();
            }
            return entries;
        }
    }

    // Mono's Process.WorkingSet64 reads 0 in the game: ask Windows.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemoryCounters
    {
        public uint cb, PageFaultCount;
        public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
    private static extern bool GetProcessMemoryInfo(IntPtr process, out MemoryCounters counters, uint size);

    /// <summary>Working set, its peak and the private commit, in MiB.</summary>
    internal static (long now, long peak, long commit) ProcessMemoryMiB()
    {
        var counters = new MemoryCounters { cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(MemoryCounters)) };
        if (!GetProcessMemoryInfo(GetCurrentProcess(), out counters, counters.cb)) return (0, 0, 0);
        const long MiB = 1024 * 1024;
        return ((long)counters.WorkingSetSize.ToUInt64() / MiB, (long)counters.PeakWorkingSetSize.ToUInt64() / MiB, (long)counters.PagefileUsage.ToUInt64() / MiB);
    }

    internal static long WorkingSetMiB() => ProcessMemoryMiB().now;

    public static MapEntry Find(string prefabName) =>
        All.FirstOrDefault(e => string.Equals(e.Manifest.prefabName, prefabName, StringComparison.OrdinalIgnoreCase));

    public static MapEntry Loaded()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings loaded = level != null ? level.LoadedMapSettings : null;
        if (loaded == null) return null;
        IReadOnlyList<MapEntry> all = All;
        for (int i = 0; i < all.Count; i++)
            if (ReferenceEquals(all[i].Live, loaded)) return all[i];
        return null;
    }

    // Game 0.35 loads a map as a root scene (GameWorld, the same for every map) plus an additive scene. Ours list with the
    // default map's root and a made-up additive path, which MapScenePatch hands to LoadScene instead of Unity.
    internal const string ScenePrefix = "BoscaliSummer/Maps/";
    private static int scenes;

    public static void EnsureListed(MapLoader loader)
    {
        if (loader == null || loader.Maps == null || loader.DefaultMap == null || string.IsNullOrEmpty(loader.DefaultMap.RootScene)) return;
        foreach (MapEntry entry in All)
        {
            entry.Details.RootScene = loader.DefaultMap.RootScene;
            entry.Details.AdditiveScene = ScenePrefix + entry.Manifest.prefabName;
            if (Array.IndexOf(loader.Maps, entry.Details) < 0)
                loader.Maps = loader.Maps.Concat(new[] { entry.Details }).ToArray();
        }
    }

    /// <summary>Our additive "scene": the map is built once into a template, then each load gets a live copy in a new scene,
    /// which MapLoader parents under the origin like the game's own additive maps.</summary>
    internal static async UniTask<(bool, Scene)> LoadScene(string scenePath, IProgress<float> progress)
    {
        MapEntry entry = Find(scenePath.Substring(ScenePrefix.Length));
        try
        {
            if (entry == null || entry.BuildFailed) throw new InvalidOperationException(entry == null ? "it is not listed" : "its build failed earlier");
            if (entry.Template == null)
            {
                CloseOthers(entry);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                if (await LoadAsync(entry)) entry.Template = await BuildWithDonor(entry, progress);
                Log?.LogInfo("[Maps] " + entry.Manifest.displayName + " opened and built in " + clock.Elapsed.TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                    " s; working set " + WorkingSetMiB() + " MiB.");
                if (entry.Template == null)
                {
                    entry.BuildFailed = true;
                    Unload(entry);
                    throw new InvalidOperationException("it could not be built");
                }
            }
            Scene scene = SceneManager.CreateScene("BoscaliSummer " + entry.Manifest.id + " " + ++scenes);
            GameObject live = Object.Instantiate(entry.Template.gameObject);
            live.name = entry.Manifest.prefabName;
            SceneManager.MoveGameObjectToScene(live, scene);
            live.SetActive(true);
            MapTownMerge.Build(live.transform.Find("Towns"));
            return (true, scene);
        }
        catch (Exception error)
        {
            Plugin.Logger?.LogError("[Maps] " + scenePath + " cannot be loaded: " + error.Message);
            return (false, default);
        }
    }

    // Game 0.35 keeps no map prefabs, so the airbases, buildings, road looks, grass and trees we copy come from the default
    // map's additive scene, loaded beside ours only while the template is built and then unloaded.
    private static async UniTask<MapSettings> BuildWithDonor(MapEntry entry, IProgress<float> progress)
    {
        MapLoader loader = MapLoader.i;
        string donorPath = loader != null && loader.DefaultMap != null ? loader.DefaultMap.AdditiveScene : null;
        if (string.IsNullOrEmpty(donorPath)) throw new InvalidOperationException("the game names no default map to borrow from");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // The map's town kit may name designs only other map scenes hold: load each briefly, clone what it needs, unload it.
        var kitHolder = new GameObject("BoscaliSummer town kit");
        kitHolder.SetActive(false);
        try
        {
            await HarvestTownKit(entry, loader, donorPath, kitHolder.transform, clock);
            return await BuildBesideDonor(entry, donorPath, progress, clock);
        }
        finally
        {
            Object.Destroy(kitHolder);
            MapTowns.End();   // the kit's clones die with kitHolder: a build that failed before MapBuilder's End must not keep them cached
            MapFieldCopy.End();
        }
    }

    private static async UniTask HarvestTownKit(MapEntry entry, MapLoader loader, string donorPath, Transform holder, System.Diagnostics.Stopwatch clock)
    {
        foreach (string extraPath in MapTowns.ExtraScenes(entry.Manifest, loader, donorPath).ToArray())
        {
            await SceneManager.LoadSceneAsync(extraPath, LoadSceneMode.Additive).ToUniTask();
            Scene extra = SceneManager.GetSceneByPath(extraPath);
            try
            {
                int designs = MapTowns.Harvest(extra, entry.Manifest.townKit, holder);
                MapFieldCopy.Harvest(extra, entry.Manifest, holder);
                Log?.LogInfo("[Maps] Town kit: " + designs + " designs from " + extraPath + " (" +
                    clock.Elapsed.TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s).");
            }
            finally
            {
                if (extra.IsValid())
                {
                    TerrainHeightMap.ClearBeforeMapUnload();
                    await SceneManager.UnloadSceneAsync(extra).ToUniTask();
                }
                UnitRegistry.Clear();
            }
        }
    }

    private static async UniTask<MapSettings> BuildBesideDonor(MapEntry entry, string donorPath, IProgress<float> progress, System.Diagnostics.Stopwatch clock)
    {
        await SceneManager.LoadSceneAsync(donorPath, LoadSceneMode.Additive).ToUniTask(progress);
        Scene donor = SceneManager.GetSceneByPath(donorPath);
        try
        {
            MapSettings[] vanilla = donor.IsValid() ? donor.GetRootGameObjects().Select(r => r.GetComponent<MapSettings>()).Where(m => m != null).ToArray() : Array.Empty<MapSettings>();
            Log?.LogInfo("[Maps] Borrowing from " + (vanilla.Length > 0 ? vanilla[0].name : "nothing") + " (" + donorPath + ", loaded in " +
                clock.Elapsed.TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s).");
            return MapBuilder.Build(entry, vanilla);
        }
        finally
        {
            if (donor.IsValid())
            {
                TerrainHeightMap.ClearBeforeMapUnload();
                await SceneManager.UnloadSceneAsync(donor).ToUniTask();
            }
            UnitRegistry.Clear();  // the donor's buildings registered their unique names on Awake
        }
    }

    public static void CloseOthers(MapEntry keep)
    {
        if (entries == null) return;
        foreach (MapEntry other in entries)
            if (other != keep && other.Live == null) Unload(other);
    }

    public static void CloseUnusedIfNotPlaying()
    {
        if (NetworkSceneSingleton<LevelInfo>.i != null) return;
        if (GameManager.gameState == GameState.SinglePlayer ||
            GameManager.gameState == GameState.Multiplayer ||
            GameManager.gameState == GameState.Editor) return;
        CloseUnused();
    }

    public static void CloseUnused() => CloseOthers(null);

    // The bundle is opened in place inside its .bsa container (path + offset): zero-copy for CodecStore, or off-thread
    // materialized for compressed legacy packs, and never LoadFromStream (which crashes D3D12 texture uploads).
    // bundleHash stays the multiplayer identity from the sidecar; it is not recomputed here.
    private static async UniTask<bool> LoadAsync(MapEntry entry)
    {
        if (entry.Bundle != null) return true;
        MapManifest manifest = entry.Manifest;
        string name = Prefix + manifest.id + ".bsmap";
        long size = AssetStore.StreamBytes(name);
        string problem = size <= 0 || size > MaxBundleBytes ? "the bundle is missing or too large"
            : manifest.bundleBytes > 0 && size != manifest.bundleBytes ? "the bundle is " + size + " bytes, the sidecar says " + manifest.bundleBytes
            : null;
        if (problem == null)
        {
            await AssetStore.WaitPendingUnloadAsync(name);
            (string path, ulong offset) = await AssetStore.MaterializeBundleAsync(name, MaxBundleBytes);
            if (string.IsNullOrEmpty(path))
            {
                problem = "Unity could not materialize the bundle";
            }
            else
            {
                AssetBundleCreateRequest request = AssetBundle.LoadFromFileAsync(path, 0, offset);
                if (request != null)
                {
                    await request.ToUniTask();
                    entry.Bundle = request.assetBundle;
                }
                if (entry.Bundle == null) problem = "Unity could not open the bundle";
            }
        }
        if (problem != null)
        {
            Plugin.Logger?.LogError("[Maps] " + manifest.displayName + " cannot be loaded: " + problem + ".");
            return false;
        }
        for (int i = 0; i < CompanionParts.Length; i++)
        {
            string partName = Prefix + manifest.id + CompanionParts[i];
            if (AssetStore.Has(partName))
                await AssetStore.MaterializeBundleAsync(partName, CompanionMaxBytes);
        }
        var chart = entry.Bundle.LoadAsset<Sprite>("bs_" + manifest.id + "_map");
        if (chart == null) chart = ChartSprite(entry);
        if (chart != null) entry.Details.MapImage = chart;
        Plugin.Logger?.LogInfo("[Maps] " + manifest.displayName + " build " + entry.Hash + " opened (" + size / (1024 * 1024) + " MiB).");
        return true;
    }

    private static void Unload(MapEntry entry)
    {
        if (entry.Bundle == null && entry.Template == null && entry.Owned.Count == 0 &&
            entry.SceneryInstances.Count == 0 && entry.Field == null && entry.HeightTexture == null && entry.Nodes == null) return;
        if (entry.Details != null) entry.Details.MapImage = entry.Card;
        if (entry.Template != null) Object.Destroy(entry.Template.gameObject);
        entry.Template = null;
        foreach (Object made in entry.Owned)
            if (made != null) Object.Destroy(made);
        entry.Owned.Clear();
        entry.SceneryInstances.Clear();
        entry.Field = null;
        entry.HeightTexture = null;
        entry.Nodes = null;
        entry.GroundMaterial = null;
        entry.GroundTextures.Clear();
        MapForestCache.Remove(entry.Bundle);
        if (entry.Bundle != null)
            AssetStore.UnloadBundleAsync(entry.Bundle, Prefix + entry.Manifest.id + ".bsmap", true);
        entry.Bundle = null;
        for (int i = 0; i < CompanionParts.Length; i++)
            AssetStore.ReleaseBundle(Prefix + entry.Manifest.id + CompanionParts[i]);
        Plugin.Logger?.LogInfo("[Maps] " + entry.Manifest.displayName + " closed.");
    }

    private static List<MapEntry> Scan()
    {
        var found = new List<MapEntry>();
        ArraySegment<string> names = AssetStore.WithPrefix(Prefix);
        for (int i = 0; i < names.Count; i++)
        {
            string name = names.Array[names.Offset + i];
            if (!name.EndsWith(Sidecar, StringComparison.Ordinal)) continue;
            try
            {
                MapEntry entry = Open(name);
                if (entry != null) found.Add(entry);
            }
            catch (Exception error)
            {
                Plugin.Logger?.LogError("[Maps] " + name + " could not be read: " + error.Message);
            }
        }
        return found;
    }

    private static MapEntry Open(string resource)
    {
        byte[] bytes = AssetStore.Bytes(resource, MaxSidecarBytes);
        MapManifest manifest = bytes != null ? MapManifest.Parse(Encoding.UTF8.GetString(bytes)) : null;
        string problem = manifest == null ? "it is empty or over " + MaxSidecarBytes / (1024 * 1024) + " MiB" : manifest.Problem() ??
            (string.IsNullOrEmpty(manifest.bundleHash) ? "it has no bundleHash (the bake did not write it)" : null);
        if (problem != null)
        {
            Plugin.Logger?.LogError("[Maps] " + resource + " is not listed: " + problem + ".");
            return null;
        }
        long have = AssetStore.StreamBytes(Prefix + manifest.id + ".bsmap");
        if (have <= 0 || (manifest.bundleBytes > 0 && have != manifest.bundleBytes))
        {
            Log?.LogWarning("[Maps] " + manifest.displayName + " is not listed: its " + manifest.id + ".bsmap " + (have <= 0 ? "is missing"
                : "is " + have + " bytes, its sidecar says " + manifest.bundleBytes) + ".");
            return null;
        }
        Color tag = Rgb(manifest.tagColor, new Color(.35f, .85f, .8f));
        var details = ScriptableObject.CreateInstance<MapDetails>();
        details.name = manifest.prefabName;
        details.hideFlags = HideFlags.DontUnloadUnusedAsset;
        details.JsonKey = MapKey.GameWorldPrefab(manifest.prefabName);  // missions name our maps by prefab
        details.WorkshopTag = manifest.workshopTag;
        details.MapName = manifest.MenuName;
        details.TagColor = tag;
        Sprite card = CardSprite(manifest.id, tag);
        details.MapImage = card;
        Plugin.Logger?.LogInfo("[Maps] " + manifest.displayName + " (" + manifest.prefabName + ", build " + manifest.bundleHash + ") is available.");
        var modes = Array.Empty<MapMode>();
        byte[] extra = AssetStore.Bytes(Prefix + manifest.id + ".modes.json", MaxSidecarBytes);
        if (extra != null)
            try
            {
                modes = JsonConvert.DeserializeObject<MapMode[]>(Encoding.UTF8.GetString(extra).TrimStart('\uFEFF'),
                    new JsonSerializerSettings { DateParseHandling = DateParseHandling.None }) ?? modes;
            }
            catch (JsonException error)
            {
                Plugin.Logger?.LogError("[Maps] The modes of " + manifest.displayName + " could not be read: " + error.Message);
            }
        return new MapEntry { Manifest = manifest, Hash = manifest.bundleHash, Details = details, Card = card, Modes = modes.Where(m => m != null && GameModes.Offers(m.name)).ToArray() };
    }

    private static Sprite ChartSprite(MapEntry entry)
    {
        byte[] png = AssetStore.Bytes(Prefix + entry.Manifest.id + ".chart.png");
        if (png == null) return null;
        var texture = new Texture2D(2, 2, TextureFormat.RGB24, true);
        if (!texture.LoadImage(png, true)) { Object.Destroy(texture); return null; }
        texture.name = "bs_" + entry.Manifest.id + "_map";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.anisoLevel = 4;
        var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f);
        sprite.name = texture.name;
        entry.Owned.Add(texture);
        entry.Owned.Add(sprite);
        return sprite;
    }

    private static Sprite CardSprite(string id, Color tag)
    {
        var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        byte[] png = AssetStore.Bytes(Prefix + id + ".card.png", MaxSidecarBytes);
        if (png == null || !texture.LoadImage(png, true))
        {
            Object.Destroy(texture);
            texture = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            texture.SetPixels(Enumerable.Repeat(tag, 16).ToArray());
            texture.Apply(false, true);
        }
        texture.name = "bs_" + id + "_card";
        texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
        var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f);
        sprite.name = texture.name;
        sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }

    internal static Color Rgb(float[] rgb, Color fallback) =>
        rgb != null && rgb.Length >= 3 ? new Color(rgb[0], rgb[1], rgb[2], fallback.a) : fallback;
}
