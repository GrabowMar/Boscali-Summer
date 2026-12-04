using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NuclearOption.SceneLoading;
using UnityEngine;
using Object = UnityEngine.Object;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Maps.Domain;

namespace BoscaliSummer.Features.Maps.Runtime
{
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
        public double ColliderMs;
        public long ColliderWorkingSetMiB;
    }

    internal static class MapCatalog
    {
        private const string Prefix = "BoscaliSummer.Maps.", Sidecar = ".map.json";
        private const long MaxBundleBytes = 1076L * 1024 * 1024;
        private const int MaxSidecarBytes = 32 * 1024 * 1024;   // a map.json with city-block plot meshes runs past 4 MiB (ashkara 4.4)
        private static List<MapEntry> entries;
        internal static BepInEx.Logging.ManualLogSource Log;

        public static IReadOnlyList<MapEntry> All => entries ?? (entries = Scan(typeof(MapCatalog).Assembly));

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

        public static string HashFor(string prefabName) => Find(prefabName)?.Hash ?? "";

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

        public static void EnsureListed(MapLoader loader)
        {
            if (loader == null || loader.Maps == null) return;
            foreach (MapEntry entry in All)
                if (Array.IndexOf(loader.Maps, entry.Details) < 0)
                    loader.Maps = loader.Maps.Concat(new[] { entry.Details }).ToArray();
        }

        public static void EnsureEnabled(MapSettingsManager manager, string mapName)
        {
            MapEntry entry = Find(mapName);
            if (entry == null || manager == null || manager.Maps == null || entry.BuildFailed) return;
            if (manager.Maps.Any(m => m != null && m.Details == entry.Details && m.Prefab != null)) return;
            if (entry.Template == null)
            {
                CloseOthers(entry, manager);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                entry.Template = Load(entry) ? MapBuilder.Build(entry, manager) : null;
                Log?.LogInfo("[Maps] " + entry.Manifest.displayName + " opened and built in " + clock.Elapsed.TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                    " s; working set " + WorkingSetMiB() + " MiB.");
            }
            if (entry.Template == null)
            {
                entry.BuildFailed = true;
                Unload(entry, manager);
                return;
            }
            manager.Maps = manager.Maps.Where(m => m == null || m.Details != entry.Details)
                .Concat(new[] { new MapSettingsManager.Map { Details = entry.Details, Prefab = entry.Template } }).ToArray();
        }

        public static void CloseOthers(MapEntry keep, MapSettingsManager manager)
        {
            foreach (MapEntry other in All)
                if (other != keep && other.Live == null) Unload(other, manager);
        }

        public static Stream OpenAsset(string file, out string source)
        {
            Assembly assembly = typeof(MapCatalog).Assembly;
            try
            {
                string loose = Path.Combine(Path.GetDirectoryName(assembly.Location) ?? "", "Maps", file);
                if (File.Exists(loose)) { source = loose; return File.OpenRead(loose); }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is NotSupportedException)
            {
                Plugin.Logger?.LogWarning("[Maps] The loose " + file + " could not be read (" + error.Message + "); using the built-in copy.");
            }
            source = "the mod";
            return assembly.GetManifestResourceStream(Prefix + file);
        }

        public static byte[] ReadAsset(string file, int maxBytes, out string source)
        {
            Assembly assembly = typeof(MapCatalog).Assembly;
            try
            {
                string loose = Path.Combine(Path.GetDirectoryName(assembly.Location) ?? "", "Maps", file);
                if (File.Exists(loose))
                    using (FileStream stream = File.OpenRead(loose))
                    {
                        byte[] bytes = EmbeddedResources.ReadAll(stream, maxBytes);
                        source = loose;
                        if (bytes != null) return bytes;
                        Plugin.Logger?.LogWarning("[Maps] " + loose + " is empty or over " + maxBytes / (1024 * 1024) + " MiB; using the built-in copy.");
                    }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is NotSupportedException)
            {
                Plugin.Logger?.LogWarning("[Maps] The loose " + file + " could not be read (" + error.Message + "); using the built-in copy.");
            }
            source = "the mod";
            return EmbeddedResources.ReadAll(assembly, Prefix + file, maxBytes);
        }

        private static bool Load(MapEntry entry)
        {
            if (entry.Bundle != null) return true;
            MapManifest manifest = entry.Manifest;

            Stream stream = OpenBundle(manifest, out string source);
            string problem = Check(manifest, stream);
            if (problem != null && source != "the mod" && typeof(MapCatalog).Assembly.GetManifestResourceInfo(Prefix + manifest.id + ".bsmap") != null)
            {
                Plugin.Logger?.LogWarning("[Maps] " + source + " is unusable (" + problem + "); using the copy inside the mod.");
                stream?.Dispose();
                stream = typeof(MapCatalog).Assembly.GetManifestResourceStream(Prefix + manifest.id + ".bsmap");
                source = "the mod";
                problem = Check(manifest, stream);
            }
            long size = stream?.Length ?? 0;
            string path = problem == null ? BundleFile(manifest, stream, out problem) : null;
            stream?.Dispose();
            if (problem == null && (entry.Bundle = AssetBundle.LoadFromFile(path)) == null) problem = "Unity could not open the bundle";
            if (problem != null)
            {
                Plugin.Logger?.LogError("[Maps] " + manifest.displayName + " cannot be loaded from " + source + ": " + problem + ".");
                return false;
            }
            var chart = entry.Bundle.LoadAsset<Sprite>("bs_" + manifest.id + "_map");
            if (chart == null) chart = ChartSprite(entry);
            if (chart != null) entry.Details.MapImage = chart;
            Plugin.Logger?.LogInfo("[Maps] " + manifest.displayName + " build " + entry.Hash + " opened from " + source + " (" + size / (1024 * 1024) + " MiB).");
            return true;
        }

        // Unity opens map bundles by path, never via LoadFromStream: it reads a stream lazily from its native threads with one
        // shared position, which corrupted D3D12 texture uploads (2026-11-28/29 crash dumps). An embedded map is copied once
        // to the temp cache, named by its verified bundle hash.
        private static string BundleFile(MapManifest manifest, Stream stream, out string problem)
        {
            problem = null;
            if (stream is FileStream file) return file.Name;
            try
            {
                string dir = Path.Combine(Application.temporaryCachePath, "BoscaliSummer", "Maps");
                string path = Path.Combine(dir, manifest.id + "-" + manifest.bundleHash + ".bsmap");
                if (File.Exists(path) && new FileInfo(path).Length == stream.Length) return path;
                Directory.CreateDirectory(dir);
                string part = path + ".part";
                stream.Position = 0;
                using (FileStream copy = File.Create(part)) stream.CopyTo(copy);
                if (File.Exists(path)) File.Delete(path);
                File.Move(part, path);
                return path;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is NotSupportedException)
            {
                problem = "its cache copy could not be written (" + error.Message + ")";
                return null;
            }
        }

        private static string Check(MapManifest manifest, Stream stream) =>
            stream == null || stream.Length > MaxBundleBytes ? "the bundle is missing or too large" : manifest.BundleProblem(stream);

        // A loose Maps\<id>.bsmap wins only when it is this build's bake (its size matches the sidecar); a stale one left by
        // an older zip install falls back to the copy inside the DLL.
        private static Stream OpenBundle(MapManifest manifest, out string source)
        {
            Assembly assembly = typeof(MapCatalog).Assembly;
            string file = manifest.id + ".bsmap";
            if (LooseMatches(assembly, manifest) || assembly.GetManifestResourceInfo(Prefix + file) == null) return OpenAsset(file, out source);
            source = "the mod";
            return assembly.GetManifestResourceStream(Prefix + file);
        }

        private static bool LooseMatches(Assembly assembly, MapManifest manifest)
        {
            try
            {
                string loose = Path.Combine(Path.GetDirectoryName(assembly.Location) ?? "", "Maps", manifest.id + ".bsmap");
                return File.Exists(loose) && (manifest.bundleBytes <= 0 || new FileInfo(loose).Length == manifest.bundleBytes);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is NotSupportedException)
            {
                return false;
            }
        }

        private static void Unload(MapEntry entry, MapSettingsManager manager)
        {
            if (entry.Bundle == null && entry.Template == null && entry.Owned.Count == 0) return;
            entry.Details.MapImage = entry.Card;
            if (manager != null && manager.Maps != null && manager.Maps.Any(m => m != null && m.Details == entry.Details))
                manager.Maps = manager.Maps.Where(m => m == null || m.Details != entry.Details).ToArray();
            if (entry.Template != null) Object.Destroy(entry.Template.gameObject);
            entry.Template = null;
            foreach (Object made in entry.Owned)
                if (made != null) Object.Destroy(made);
            entry.Owned.Clear();
            entry.SceneryInstances.Clear();
            entry.Field = null;
            entry.HeightTexture = null;
            entry.Nodes = null;
            if (entry.Bundle != null) entry.Bundle.Unload(true);
            entry.Bundle = null;
            Plugin.Logger?.LogInfo("[Maps] " + entry.Manifest.displayName + " closed.");
        }

        private static List<MapEntry> Scan(Assembly assembly)
        {
            var found = new List<MapEntry>();
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(Sidecar, StringComparison.Ordinal)) continue;
                try
                {
                    MapEntry entry = Open(assembly, name);
                    if (entry != null) found.Add(entry);
                }
                catch (Exception error)
                {
                    Plugin.Logger?.LogError("[Maps] " + name + " could not be read: " + error.Message);
                }
            }
            return found;
        }

        private static MapEntry Open(Assembly assembly, string resource)
        {
            byte[] bytes = EmbeddedResources.ReadAll(assembly, resource, MaxSidecarBytes);
            MapManifest manifest = bytes != null ? MapManifest.Parse(Encoding.UTF8.GetString(bytes)) : null;
            string problem = manifest == null ? "it is empty or over " + MaxSidecarBytes / (1024 * 1024) + " MiB" : manifest.Problem() ??
                (string.IsNullOrEmpty(manifest.bundleHash) ? "it has no bundleHash (the bake did not write it)" : null);
            if (problem != null)
            {
                Plugin.Logger?.LogError("[Maps] " + resource + " is not listed: " + problem + ".");
                return null;
            }
            string loose = Path.Combine(Path.GetDirectoryName(assembly.Location) ?? "", "Maps", manifest.id + ".bsmap");
            long have = File.Exists(loose) ? new FileInfo(loose).Length : -1;
            bool embedded = assembly.GetManifestResourceInfo(Prefix + manifest.id + ".bsmap") != null;
            if (!embedded && (have < 0 || (manifest.bundleBytes > 0 && have != manifest.bundleBytes)))
            {
                Log?.LogWarning("[Maps] " + manifest.displayName + " is not listed: " + (have < 0 ? loose + " is missing"
                    : loose + " is " + have + " bytes, its sidecar says " + manifest.bundleBytes) + ".");
                return null;
            }
            Color tag = Rgb(manifest.tagColor, new Color(.35f, .85f, .8f));
            var details = ScriptableObject.CreateInstance<MapDetails>();
            details.name = manifest.prefabName;
            details.hideFlags = HideFlags.DontUnloadUnusedAsset;
            details.PrefabName = manifest.prefabName;
            details.WorkshopTag = manifest.workshopTag;
            details.MapName = manifest.displayName;
            details.TagColor = tag;
            Sprite card = CardSprite(assembly, manifest.id, tag);
            details.MapImage = card;
            Plugin.Logger?.LogInfo("[Maps] " + manifest.displayName + " (" + manifest.prefabName + ", build " + manifest.bundleHash + ") is available.");
            var modes = Array.Empty<MapMode>();
            byte[] extra = EmbeddedResources.ReadAll(assembly, Prefix + manifest.id + ".modes.json", MaxSidecarBytes);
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
            return new MapEntry { Manifest = manifest, Hash = manifest.bundleHash, Details = details, Card = card, Modes = modes.Where(m => m != null && !string.IsNullOrEmpty(m.name)).ToArray() };
        }

        private static Sprite ChartSprite(MapEntry entry)
        {
            byte[] png = ReadAsset(entry.Manifest.id + ".chart.png", 16 * 1024 * 1024, out _);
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

        private static Sprite CardSprite(Assembly assembly, string id, Color tag)
        {
            var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            byte[] png = EmbeddedResources.ReadAll(assembly, Prefix + id + ".card.png", MaxSidecarBytes);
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
}
