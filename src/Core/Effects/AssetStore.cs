using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BoscaliSummer.Core.Assets;
using StbVorbisSharp;
using UnityEngine;

namespace BoscaliSummer.Core.Effects;

/// <summary>
/// Loads and caches the mod's packed art and sounds from the .bsa containers by logical name: bundles, shaders, textures,
/// sprites, WAV clips and text.
/// </summary>
internal static class AssetStore
{
    private const int Bsc3HeaderBytes = 16;
    private const int MaxImageDimension = 8192;
    internal const int MinOggSampleRate = 4000;
    internal const int MaxOggSampleRate = 96000;
    internal const int MaxOggChannels = 8;
    internal const int MaxOggDecodedSamples = 48_000 * 2 * 300;
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };

    private static readonly Dictionary<string, AssetBundle> bundles = new Dictionary<string, AssetBundle>(StringComparer.Ordinal);
    private static readonly Dictionary<string, Shader> shaders = new Dictionary<string, Shader>(StringComparer.Ordinal);
    private static readonly Dictionary<(string Name, bool Mips, bool Linear, bool Compress), Texture2D> textures = new Dictionary<(string, bool, bool, bool), Texture2D>();
    private static readonly Dictionary<(string Name, float Ppu), Sprite> sprites = new Dictionary<(string, float), Sprite>();
    private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> cachedBundlePaths = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
#if !NET8_0_OR_GREATER
    private sealed class PendingUnload
    {
        internal readonly AssetBundleUnloadOperation Op;
        internal readonly string CachedPath;
        internal readonly TaskCompletionSource<bool> Tcs = new TaskCompletionSource<bool>();
        internal int Completed;

        internal PendingUnload(AssetBundleUnloadOperation op, string cachedPath)
        {
            Op = op;
            CachedPath = cachedPath;
        }
    }

    private static readonly Dictionary<string, PendingUnload> pendingUnloads = new Dictionary<string, PendingUnload>(StringComparer.Ordinal);
#endif

    // Empty until Mount: every read then answers "not there", exactly like a missing entry.
    // Field name `index` is reflected on directly by nomodkit's PatchProbe.
    private static BsaIndex index = new BsaIndex();
    private static string bundleCacheDir;

    internal static int MountRevision { get; private set; }

    internal static void SetBundleCacheDirectory(string path) => bundleCacheDir = path;

    private static string ResolveBundleCacheDir() =>
        !string.IsNullOrEmpty(bundleCacheDir)
            ? bundleCacheDir
            : Path.Combine(Path.GetTempPath(), "BoscaliSummer", "bsa-bundles");

    // Swaps the active BsaIndex without calling Unity APIs (headless/CoreCLR safe).
    internal static int MountIndex(BsaIndex mounted)
    {
        BsaIndex next = mounted ?? new BsaIndex();
        BsaIndex previous = index;
        index = next;
        MountRevision++;
        if (!ReferenceEquals(previous, next)) previous?.Dispose();
        return next.Containers;
    }

    // Headless-safe directory mount without persistent file locks (safe for temporary test folders).
    internal static int MountDirectory(string directory, Action<string> warning = null)
    {
        var mounted = new BsaIndex(keepStreamsOpen: false);
        mounted.Mount(directory, warning);
        return MountIndex(mounted);
    }

    // Mounts the PE-overlaid asset container inside the mod DLL (plus any sibling overlay DLLs in its folder)
    // when present, otherwise loose .bsa containers beside it. Out-of-game checks pass their own folder.
    internal static int Mount(string directory = null)
    {
        Action<string> log = message => Debug.LogWarning("[AssetStore] " + message);
        if (directory != null) return MountDirectory(directory, log);

        var mounted = new BsaIndex(keepStreamsOpen: true);
        string assemblyPath = typeof(AssetStore).Assembly.Location;
        string assemblyDir = Path.GetDirectoryName(assemblyPath);
        if (mounted.MountOverlay(assemblyPath, log))
            MountSiblingOverlays(mounted, assemblyDir, assemblyPath, log);
        else
            mounted.Mount(assemblyDir, log);
        return MountIndex(mounted);
    }

    // Incrementally mounts a satellite plugin's BSAPACK1 PE overlay into the active BsaIndex.
    // Evicts cached negative (null) lookups and bumps MountRevision when a new container is mounted.
    internal static bool MountOverlay(string assemblyPath, Action<string> warning = null)
    {
        if (string.IsNullOrEmpty(assemblyPath)) return false;
        Action<string> log = warning ?? (message => Debug.LogWarning("[AssetStore] " + message));
        int before = index.Containers;
        bool mounted = index.MountOverlay(assemblyPath, log);
        if (mounted && index.Containers > before)
        {
            EvictNegativeCaches();
            MountRevision++;
        }
        return mounted;
    }

    private static void MountSiblingOverlays(BsaIndex mounted, string directory, string selfPath, Action<string> log)
    {
        if (string.IsNullOrEmpty(directory)) return;
        string[] dlls;
        try { dlls = Directory.GetFiles(directory, "*.dll", SearchOption.TopDirectoryOnly); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is DirectoryNotFoundException)
        {
            log?.Invoke(directory + " sibling overlay scan skipped: " + e.Message);
            return;
        }
        Array.Sort(dlls, StringComparer.Ordinal);
        string selfFull = TryFullPath(selfPath);
        for (int i = 0; i < dlls.Length; i++)
        {
            string candidate = dlls[i];
            if (string.Equals(TryFullPath(candidate), selfFull, StringComparison.OrdinalIgnoreCase)) continue;
            mounted.MountOverlay(candidate, log);
        }
    }

    private static string TryFullPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;
        try { return Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException || e is IOException || e is NotSupportedException || e is UnauthorizedAccessException)
        {
            return path;
        }
    }

    private static void EvictNegativeCaches()
    {
        EvictNulls(bundles);
        EvictNulls(shaders);
        EvictNulls(textures);
        EvictNulls(sprites);
        EvictNulls(clips);
    }

    private static void EvictNulls<TKey, TVal>(Dictionary<TKey, TVal> cache) where TVal : class
    {
        if (cache.Count == 0) return;
        List<TKey> remove = null;
        foreach (KeyValuePair<TKey, TVal> pair in cache)
        {
            if (!ReferenceEquals(pair.Value, null)) continue;
            if (remove == null) remove = new List<TKey>();
            remove.Add(pair.Key);
        }
        if (remove == null) return;
        for (int i = 0; i < remove.Count; i++) cache.Remove(remove[i]);
    }

    // Every logical name in the mounted containers, in ordinal order.
    internal static IEnumerable<string> Names => index.Names;

    // Zero-allocation ordinal binary-search slice of mounted logical names starting with prefix.
    internal static ArraySegment<string> WithPrefix(string prefix) => index.WithPrefix(prefix);

    // Changes whenever the shipped containers do; keys caches extracted from them.
    internal static string Stamp => index.Stamp;

    internal static bool Has(string logicalName) => index.TryGet(logicalName, out _);

    internal static Stream Open(string logicalName) => index.Open(logicalName);

    public static byte[] Bytes(string logicalName, int maxBytes = 16 * 1024 * 1024) =>
        maxBytes > 0 ? index.ReadBytes(logicalName, maxBytes) : null;

    internal static long StreamBytes(string logicalName) => index.TryGet(logicalName, out BsaIndex.Entry entry) ? entry.Length : 0;

    internal static bool TryGetSha256(string logicalName, out byte[] sha256)
    {
        if (index.TryGet(logicalName, out BsaIndex.Entry entry) && entry.Sha256 != null && entry.Sha256.Length == 32)
        {
            sha256 = entry.Sha256;
            return true;
        }
        sha256 = null;
        return false;
    }

    // Streams a mounted entry straight to destPath with constant memory and optional SHA-256 verification.
    internal static bool ExtractToFile(string logicalName, string destPath, bool verifySha256 = true)
    {
        if (!index.TryGet(logicalName, out BsaIndex.Entry entry) || entry.OutputLength <= 0)
            return false;
        return index.ExtractEntryToFile(entry, destPath, verifySha256);
    }

    public static string Text(string logicalName, int maxBytes = 2 * 1024 * 1024)
    {
        byte[] data = Bytes(logicalName, maxBytes);
        if (data == null) return null;
        int offset = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
        return Encoding.UTF8.GetString(data, offset, data.Length - offset);
    }

    // Opens a bundle via LoadFromFile (zero-copy in place for Store entries; bounded LRU disk cache for v2 compressed entries).
    // Never LoadFromStream: Unity async texture upload threads share one stream position and crash D3D12.
    internal static AssetBundle OpenBundle(string logicalName, long maxBytes)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0)
            return null;
        if (!index.TryGet(logicalName, out BsaIndex.Entry entry) || entry.Length <= 0 || entry.Length > maxBytes)
            return null;
        if (entry.Codec == BsaIndex.CodecStore)
            return AssetBundle.LoadFromFile(entry.File, 0, (ulong)entry.Offset);
        string cached = BsaBundleCache.Materialize(
            index,
            entry,
            ResolveBundleCacheDir(),
            warn: message => Debug.LogWarning("[AssetStore] " + message));
        if (string.IsNullOrEmpty(cached))
            return null;
        RecordCachedBundlePath(logicalName, cached);
        AssetBundle loaded = AssetBundle.LoadFromFile(cached, 0, 0);
        if (loaded == null)
            MarkCachedPathInactive(logicalName);
        return loaded;
    }

    // Resolves a bundle to (filePath, byteOffset) for AssetBundle.LoadFromFileAsync.
    // CodecStore entries return synchronously with zero copy and zero SSD writes; compressed v2 entries
    // materialize on a worker thread against a snapshot of the active BsaIndex.
    internal static Task<(string Path, ulong Offset)> MaterializeBundleAsync(string logicalName, long maxBytes)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0)
            return Task.FromResult<(string Path, ulong Offset)>((null, 0UL));

        BsaIndex snap = index;
        if (!snap.TryGet(logicalName, out BsaIndex.Entry entry) || entry.Length <= 0 || entry.Length > maxBytes)
            return Task.FromResult<(string Path, ulong Offset)>((null, 0UL));

        if (entry.Codec == BsaIndex.CodecStore)
            return Task.FromResult((entry.File, (ulong)entry.Offset));

        string cacheDir = ResolveBundleCacheDir();
        return Task.Run<(string Path, ulong Offset)>(() =>
        {
            string cached = BsaBundleCache.Materialize(
                snap,
                entry,
                cacheDir,
                warn: message => Debug.LogWarning("[AssetStore] " + message));
            if (string.IsNullOrEmpty(cached))
                return (null, 0UL);
            RecordCachedBundlePath(logicalName, cached);
            return (cached, 0UL);
        });
    }

    // Cached, failures included.
    public static AssetBundle Bundle(string logicalName, int maxBytes = 64 * 1024 * 1024)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0) return null;
        if (bundles.TryGetValue(logicalName, out AssetBundle cached) &&
            (cached != null || ReferenceEquals(cached, null)))
            return cached;

        AssetBundle bundle = null;
        try
        {
            bundle = OpenBundle(logicalName, maxBytes);
        }
        catch (Exception error)
        {
            Debug.LogError("[AssetStore] " + logicalName + ": " + error.Message);
        }
        bundles[logicalName] = bundle;
        return bundle;
    }

    public static void ReleaseBundle(string logicalName, bool unloadAllLoadedObjects = true)
    {
        if (string.IsNullOrEmpty(logicalName)) return;
        if (bundles.TryGetValue(logicalName, out AssetBundle bundle))
        {
            bundles.Remove(logicalName);
            if (bundle != null) bundle.Unload(unloadAllLoadedObjects);
        }

        DropCachedShaders(logicalName);
        MarkCachedPathInactive(logicalName);
    }

    // Fast synchronous unload for menu-return bundles (both cached and OpenBundle handles) with immediate cache-eviction handoff.
    internal static void UnloadBundle(AssetBundle bundle, string logicalName, bool unloadAllLoadedObjects = true)
    {
        bool hasName = !string.IsNullOrEmpty(logicalName);
        AssetBundle tracked = DetachTrackedBundle(bundle, logicalName, hasName);
        AssetBundle target = bundle != null ? bundle : tracked;
        if (target != null)
            target.Unload(unloadAllLoadedObjects);
        if (hasName)
            MarkCachedPathInactive(logicalName);
    }

#if !NET8_0_OR_GREATER
    // Asynchronous unload for async callers (e.g. MapCatalog). Marks any materialized disk cache entry inactive
    // strictly inside op.completed so Prune never deletes an active .unityfs mid-unload.
    internal static AssetBundleUnloadOperation UnloadBundleAsync(
        AssetBundle bundle,
        string logicalName,
        bool unloadAllLoadedObjects = true)
    {
        bool hasName = !string.IsNullOrEmpty(logicalName);
        AssetBundle tracked = DetachTrackedBundle(bundle, logicalName, hasName);
        AssetBundle target = bundle != null ? bundle : tracked;
        string cachedPath = hasName && cachedBundlePaths.TryRemove(logicalName, out string removed) ? removed : null;

        if (target == null)
        {
            MarkPathInactiveIfUnused(cachedPath);
            return null;
        }

        AssetBundleUnloadOperation op = target.UnloadAsync(unloadAllLoadedObjects);
        if (op == null || op.isDone)
        {
            MarkPathInactiveIfUnused(cachedPath);
            return op;
        }

        var pending = new PendingUnload(op, cachedPath);
        if (hasName)
        {
            lock (pendingUnloads) pendingUnloads[logicalName] = pending;
        }
        op.completed += _ => CompletePendingUnload(logicalName, pending);
        if (op.isDone) CompletePendingUnload(logicalName, pending);
        return op;
    }

    internal static Task WaitPendingUnloadAsync(string logicalName)
    {
        if (string.IsNullOrEmpty(logicalName))
            return Task.CompletedTask;
        PendingUnload pending;
        lock (pendingUnloads)
        {
            if (!pendingUnloads.TryGetValue(logicalName, out pending))
                return Task.CompletedTask;
        }
        if (pending.Op == null || pending.Op.isDone)
        {
            CompletePendingUnload(logicalName, pending);
            return Task.CompletedTask;
        }
        return pending.Tcs.Task;
    }

    private static void CompletePendingUnload(string logicalName, PendingUnload pending)
    {
        if (Interlocked.Exchange(ref pending.Completed, 1) != 0)
            return;
        if (!string.IsNullOrEmpty(logicalName))
        {
            lock (pendingUnloads)
            {
                if (pendingUnloads.TryGetValue(logicalName, out PendingUnload current) && ReferenceEquals(current, pending))
                    pendingUnloads.Remove(logicalName);
            }
        }
        MarkPathInactiveIfUnused(pending.CachedPath);
        pending.Tcs.TrySetResult(true);
    }
#else
    internal static Task WaitPendingUnloadAsync(string logicalName) => Task.CompletedTask;
#endif

    private static AssetBundle DetachTrackedBundle(AssetBundle bundle, string logicalName, bool hasName)
    {
        if (!hasName) return null;
        AssetBundle tracked = null;
        if (bundles.TryGetValue(logicalName, out tracked))
        {
            if (bundle == null || ReferenceEquals(tracked, bundle))
            {
                bundles.Remove(logicalName);
                DropCachedShaders(logicalName);
            }
            else
            {
                tracked = null;
            }
        }
        else
        {
            DropCachedShaders(logicalName);
        }
        return tracked;
    }

    private static void DropCachedShaders(string logicalName)
    {
        string prefix = logicalName + "\0";
        List<string> drop = null;
        foreach (string key in shaders.Keys)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (drop == null) drop = new List<string>();
            drop.Add(key);
        }
        if (drop == null) return;
        for (int i = 0; i < drop.Count; i++) shaders.Remove(drop[i]);
    }

    private static void RecordCachedBundlePath(string logicalName, string path)
    {
        if (string.IsNullOrEmpty(logicalName) || string.IsNullOrEmpty(path)) return;
        cachedBundlePaths[logicalName] = path;
    }

    private static void MarkCachedPathInactive(string logicalName)
    {
        if (string.IsNullOrEmpty(logicalName)) return;
        if (cachedBundlePaths.TryRemove(logicalName, out string path))
            MarkPathInactiveIfUnused(path);
    }

    private static void MarkPathInactiveIfUnused(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        foreach (KeyValuePair<string, string> pair in cachedBundlePaths)
        {
            if (string.Equals(pair.Value, path, StringComparison.OrdinalIgnoreCase))
                return;
        }
#if !NET8_0_OR_GREATER
        lock (pendingUnloads)
        {
            foreach (PendingUnload pending in pendingUnloads.Values)
            {
                if (string.Equals(pending.CachedPath, path, StringComparison.OrdinalIgnoreCase))
                    return;
            }
        }
#endif
        BsaBundleCache.MarkInactive(path);
    }

    public static Shader Shader(string bundleLogicalName, string shaderName, int maxBytes = 8 * 1024 * 1024)
    {
        if (string.IsNullOrEmpty(bundleLogicalName) || string.IsNullOrEmpty(shaderName)) return null;
        string key = bundleLogicalName + "\0" + shaderName;
        if (shaders.TryGetValue(key, out Shader cached) && (cached != null || ReferenceEquals(cached, null)))
            return cached;

        Shader found = null;
        try
        {
            AssetBundle bundle = Bundle(bundleLogicalName, maxBytes);
            if (bundle != null)
            {
                found = bundle.LoadAsset<Shader>(shaderName);
                if (found == null)
                {
                    foreach (Shader candidate in bundle.LoadAllAssets<Shader>())
                    {
                        if (candidate != null && string.Equals(candidate.name, shaderName, StringComparison.Ordinal))
                        {
                            found = candidate;
                            break;
                        }
                    }
                }
                if (found != null && !found.isSupported) found = null;
            }
        }
        catch (Exception error)
        {
            Debug.LogWarning("[AssetStore] Shader " + shaderName + " from " + bundleLogicalName + ": " + error.Message);
            found = null;
        }
        shaders[key] = found;
        return found;
    }

    // compress: block-compress on the CPU after decoding (DXT1/DXT5, a quarter of RGBA32), for big pictures kept for a session.
    // Assets packed with nomodkit `optimize = "bc3"` ("BSC3" header + DXT5 mip chain) upload directly without PNG decode or CPU compression.
    public static Texture2D Texture(string logicalName, bool mipChain = false, bool linear = false, int maxBytes = 8 * 1024 * 1024, bool compress = false)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0) return null;
        var key = (logicalName, mipChain, linear, compress);
        if (textures.TryGetValue(key, out Texture2D cached) && (cached != null || ReferenceEquals(cached, null)))
            return cached;

        Texture2D texture = null;
        byte[] data = Bytes(logicalName, maxBytes);
        if (data != null && TryLoadBsc3(data, logicalName, linear, out Texture2D bsc3))
        {
            texture = bsc3;
        }
        else if (data != null && TryReadImageDimensions(data, MaxImageDimension, out int width, out int height))
        {
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain, linear)
            {
                name = logicalName,
                filterMode = mipChain ? FilterMode.Trilinear : FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (ImageConversion.LoadImage(decoded, data, !compress) && decoded.width == width && decoded.height == height)
            {
                texture = decoded;
                if (compress)
                {
                    if ((width & 3) == 0 && (height & 3) == 0 && SystemInfo.SupportsTextureFormat(TextureFormat.DXT5)) decoded.Compress(false);
                    decoded.Apply(false, true);
                }
            }
            else
                UnityEngine.Object.Destroy(decoded);
        }
        textures[key] = texture;
        return texture;
    }

    // Uploads a nomodkit `optimize = "bc3"` pre-baked DXT5 mip chain ("BSC3", int32 width, height, mips, bottom-row-first blocks).
    public static bool TryLoadBsc3(
        byte[] raw,
        string name,
        bool linear,
        out Texture2D tex,
        TextureWrapMode wrapMode = TextureWrapMode.Clamp,
        FilterMode filterMode = FilterMode.Trilinear,
        int anisoLevel = 1)
    {
        tex = null;
        if (!TryReadBsc3Header(raw, MaxImageDimension, out int width, out int height, out int mips))
            return false;
        if (!SystemInfo.SupportsTextureFormat(TextureFormat.DXT5))
            return false;

        Texture2D created = null;
        try
        {
#if !NET8_0_OR_GREATER
            created = new Texture2D(width, height, TextureFormat.DXT5, mips, linear)
            {
                name = name ?? string.Empty,
                wrapMode = wrapMode,
                filterMode = mips > 1 ? filterMode : FilterMode.Bilinear,
                anisoLevel = anisoLevel,
                hideFlags = HideFlags.HideAndDontSave
            };
            for (int mip = 0, at = Bsc3HeaderBytes; mip < mips; mip++)
            {
                created.SetPixelData(raw, mip, at);
                at += System.Math.Max(1, (width >> mip) / 4) * System.Math.Max(1, (height >> mip) / 4) * 16;
            }
#else
            _ = anisoLevel;
            created = new Texture2D(width, height, TextureFormat.DXT5, mips > 1, linear)
            {
                name = name ?? string.Empty,
                wrapMode = wrapMode,
                filterMode = mips > 1 ? filterMode : FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
#endif
            created.Apply(false, true);
            tex = created;
            return true;
        }
        catch (Exception error)
        {
            if (created != null) UnityEngine.Object.Destroy(created);
            Debug.LogWarning("[AssetStore] BSC3 " + name + ": " + error.Message);
            return false;
        }
    }

    internal static bool TryReadBsc3Header(byte[] raw, int maxDimension, out int width, out int height, out int mips)
    {
        width = 0;
        height = 0;
        mips = 0;
        if (raw == null || raw.Length <= Bsc3HeaderBytes || maxDimension <= 0) return false;
        if (raw[0] != (byte)'B' || raw[1] != (byte)'S' || raw[2] != (byte)'C' || raw[3] != (byte)'3') return false;

        int w = BitConverter.ToInt32(raw, 4);
        int h = BitConverter.ToInt32(raw, 8);
        int m = BitConverter.ToInt32(raw, 12);
        if (w < 4 || h < 4 || w > maxDimension || h > maxDimension) return false;
        if ((w & (w - 1)) != 0 || (h & (h - 1)) != 0 || m < 1 || m > 16) return false;

        long expected = Bsc3HeaderBytes;
        for (int level = 0; level < m; level++)
        {
            int bw = System.Math.Max(1, (w >> level) / 4);
            int bh = System.Math.Max(1, (h >> level) / 4);
            expected += (long)bw * bh * 16L;
            if (expected > raw.Length) return false;
        }
        if (expected != raw.Length) return false;

        width = w;
        height = h;
        mips = m;
        return true;
    }

    public static Sprite Sprite(string logicalName, float pixelsPerUnit = 100f, int maxBytes = 4 * 1024 * 1024)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0 || pixelsPerUnit <= 0f) return null;
        var key = (logicalName, pixelsPerUnit);
        if (sprites.TryGetValue(key, out Sprite cached) && (cached != null || ReferenceEquals(cached, null)))
            return cached;

        Sprite created = null;
        Texture2D texture = Texture(logicalName, false, false, maxBytes);
        if (texture != null)
        {
            created = UnityEngine.Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), pixelsPerUnit);
            if (created != null)
            {
                created.name = logicalName + "Sprite";
                created.hideFlags = HideFlags.HideAndDontSave;
            }
        }
        sprites[key] = created;
        return created;
    }

    public static AudioClip Wav(string logicalName, string clipName = null, int maxBytes = 2 * 1024 * 1024)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0) return null;
        string name = string.IsNullOrEmpty(clipName) ? logicalName : clipName;
        string cacheKey = logicalName + "\0" + name;
        if (clips.TryGetValue(cacheKey, out AudioClip cached) && (cached != null || ReferenceEquals(cached, null)))
            return cached;

        AudioClip clip = null;
        try
        {
            byte[] bytes = Bytes(logicalName, maxBytes);
            if (bytes != null &&
                ((HasOggMagic(bytes) && TryDecodeOgg(bytes, out float[] samples, out int sampleRate, out int channels)) ||
                 TryDecodePcm16(bytes, out samples, out sampleRate, out channels)))
            {
                clip = CreateClip(name, samples, sampleRate, channels);
            }
        }
        catch (Exception error)
        {
            if (clip != null) UnityEngine.Object.Destroy(clip);
            clip = null;
            Debug.LogWarning("[AssetStore] WAV " + logicalName + ": " + error.Message);
        }
        clips[cacheKey] = clip;
        return clip;
    }

    public static AudioClip Ogg(string logicalName, string clipName = null, int maxBytes = 8 * 1024 * 1024)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0) return null;
        string name = string.IsNullOrEmpty(clipName) ? logicalName : clipName;
        string cacheKey = logicalName + "\0" + name;
        if (clips.TryGetValue(cacheKey, out AudioClip cached) && (cached != null || ReferenceEquals(cached, null)))
            return cached;

        AudioClip clip = null;
        try
        {
            byte[] bytes = Bytes(logicalName, maxBytes);
            if (bytes != null && TryDecodeOgg(bytes, out float[] samples, out int sampleRate, out int channels))
                clip = CreateClip(name, samples, sampleRate, channels);
        }
        catch (Exception error)
        {
            if (clip != null) UnityEngine.Object.Destroy(clip);
            clip = null;
            Debug.LogWarning("[AssetStore] OGG " + logicalName + ": " + error.Message);
        }
        clips[cacheKey] = clip;
        return clip;
    }

    private static AudioClip CreateClip(string name, float[] samples, int sampleRate, int channels)
    {
        if (samples == null || channels <= 0 || sampleRate <= 0) return null;
        int frames = samples.Length / channels;
        if (frames <= 0) return null;
        AudioClip clip = AudioClip.Create(name, frames, channels, sampleRate, false);
        if (clip != null && !clip.SetData(samples, 0))
        {
            UnityEngine.Object.Destroy(clip);
            return null;
        }
        return clip;
    }

    internal static bool HasOggMagic(byte[] raw) =>
        raw != null && raw.Length >= 28 &&
        raw[0] == 0x4F && raw[1] == 0x67 && raw[2] == 0x67 && raw[3] == 0x53;

    internal static bool TryDecodeOgg(byte[] raw, out float[] samples, out int sampleRate, out int channels) =>
        TryDecodeOgg(raw, out samples, out sampleRate, out channels, MaxOggDecodedSamples, CancellationToken.None);

    internal static unsafe bool TryDecodeOgg(
        byte[] raw,
        out float[] samples,
        out int sampleRate,
        out int channels,
        int maxDecodedSamples,
        CancellationToken ct = default)
    {
        samples = null;
        sampleRate = 0;
        channels = 0;
        if (ct.IsCancellationRequested || maxDecodedSamples <= 0 || !HasOggMagic(raw))
            return false;

        StbVorbis.stb_vorbis vorbis = null;
        try
        {
            fixed (byte* src = raw)
            {
                int err = 0;
                vorbis = StbVorbis.stb_vorbis_open_memory(src, raw.Length, &err);
                if (vorbis == null || err != 0)
                    return false;

                StbVorbis.stb_vorbis_info info = StbVorbis.stb_vorbis_get_info(vorbis);
                int ch = info.channels;
                uint rawRate = info.sample_rate;
                if (ch < 1 || ch > MaxOggChannels || rawRate < MinOggSampleRate || rawRate > MaxOggSampleRate)
                    return false;

                int rate = (int)rawRate;
                uint estFrames = StbVorbis.stb_vorbis_stream_length_in_samples(vorbis);
                if (estFrames > 0 && (ulong)estFrames * (ulong)ch > (ulong)maxDecodedSamples)
                    return false;

                const int minChunkFrames = 4096;
                int minChunkSamples = ch * minChunkFrames;
                long maxInitialByInput = System.Math.Max((long)ch * 8192L, (long)raw.Length * 128L);
                long initialCap = estFrames > 0 ? (long)estFrames * ch : (long)ch * rate * 2L;
                if (initialCap > maxInitialByInput) initialCap = maxInitialByInput;
                if (initialCap > maxDecodedSamples) initialCap = maxDecodedSamples;
                if (initialCap < minChunkSamples) initialCap = System.Math.Min(minChunkSamples, maxDecodedSamples);

                float[] pcm = new float[(int)initialCap];
                int totalSamples = 0;
                float* probe = stackalloc float[MaxOggChannels];

                while (true)
                {
                    if (ct.IsCancellationRequested)
                        return false;

                    int remaining = pcm.Length - totalSamples;
                    if (remaining < ch)
                    {
                        // Probe one frame so exact-length streams do not reallocate just to observe EOF.
                        int extra = StbVorbis.stb_vorbis_get_samples_float_interleaved(vorbis, ch, probe, ch);
                        if (extra <= 0)
                            break;
                        if (totalSamples > maxDecodedSamples - ch)
                            return false;

                        long nextCap = System.Math.Min(
                            (long)maxDecodedSamples,
                            System.Math.Max((long)pcm.Length * 2L, (long)totalSamples + minChunkSamples));
                        Array.Resize(ref pcm, (int)nextCap);
                        for (int i = 0; i < ch; i++)
                        {
                            float s = probe[i];
                            pcm[totalSamples + i] = float.IsNaN(s) || float.IsInfinity(s) ? 0f : s;
                        }
                        totalSamples += ch;
                        continue;
                    }

                    int gotFrames;
                    fixed (float* dst = pcm)
                    {
                        gotFrames = StbVorbis.stb_vorbis_get_samples_float_interleaved(
                            vorbis, ch, dst + totalSamples, remaining);
                    }
                    if (gotFrames <= 0)
                        break;

                    int gotSamples = gotFrames * ch;
                    for (int i = 0; i < gotSamples; i++)
                    {
                        float s = pcm[totalSamples + i];
                        if (float.IsNaN(s) || float.IsInfinity(s))
                            pcm[totalSamples + i] = 0f;
                    }
                    totalSamples += gotSamples;
                }

                if (totalSamples <= 0 || totalSamples % ch != 0)
                    return false;

                if (totalSamples != pcm.Length)
                    Array.Resize(ref pcm, totalSamples);

                samples = pcm;
                sampleRate = rate;
                channels = ch;
                return true;
            }
        }
        catch (Exception error)
        {
            Debug.LogWarning("[AssetStore] OGG decode: " + error.Message);
            return false;
        }
        finally
        {
            if (vorbis != null)
                StbVorbis.stb_vorbis_close(vorbis);
        }
    }

    internal static void ReleaseWav(string logicalName)
    {
        if (string.IsNullOrEmpty(logicalName)) return;
        string prefix = logicalName + "\0";
        var drop = new List<string>();
        foreach (string key in clips.Keys)
            if (key.StartsWith(prefix, StringComparison.Ordinal)) drop.Add(key);
        for (int i = 0; i < drop.Count; i++)
        {
            AudioClip clip = clips[drop[i]];
            if (clip != null) UnityEngine.Object.Destroy(clip);
            clips.Remove(drop[i]);
        }
    }

    public static void UseGameShaders(GameObject root)
    {
        if (root == null) return;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null)
                foreach (Material m in r.sharedMaterials) UseGameShader(m);
    }

    // Swaps a bundle's own shader copy for the game's instance of the same name; the material keeps its own state.
    public static void UseGameShader(Material material)
    {
        if (material == null) return;
        Shader shader = material.shader;
        Shader native = shader != null ? UnityEngine.Shader.Find(shader.name) : null;
        if (native == null || native == shader) return;
        string[] keywords = material.shaderKeywords;
        int queue = material.renderQueue;
        MaterialGlobalIlluminationFlags gi = material.globalIlluminationFlags;
        bool instancing = material.enableInstancing, doubleSidedGi = material.doubleSidedGI;
        material.shader = native;
        material.shaderKeywords = keywords;
        material.renderQueue = queue;
        material.globalIlluminationFlags = gi;
        material.enableInstancing = instancing;
        material.doubleSidedGI = doubleSidedGi;
    }

    public static void ReleaseAll()
    {
        foreach (Sprite sprite in sprites.Values)
            if (sprite != null) UnityEngine.Object.Destroy(sprite);
        sprites.Clear();

        foreach (Texture2D texture in textures.Values)
            if (texture != null) UnityEngine.Object.Destroy(texture);
        textures.Clear();

        foreach (AudioClip clip in clips.Values)
            if (clip != null) UnityEngine.Object.Destroy(clip);
        clips.Clear();

        shaders.Clear();

        foreach (AssetBundle bundle in bundles.Values)
            if (bundle != null) bundle.Unload(true);
        bundles.Clear();

        var inactivePaths = new List<string>(cachedBundlePaths.Count);
        foreach (string path in cachedBundlePaths.Values)
            inactivePaths.Add(path);
        cachedBundlePaths.Clear();
#if !NET8_0_OR_GREATER
        PendingUnload[] pendingSnapshot;
        lock (pendingUnloads)
        {
            pendingSnapshot = pendingUnloads.Count > 0 ? new List<PendingUnload>(pendingUnloads.Values).ToArray() : Array.Empty<PendingUnload>();
            pendingUnloads.Clear();
        }
        for (int i = 0; i < pendingSnapshot.Length; i++)
        {
            if (!string.IsNullOrEmpty(pendingSnapshot[i].CachedPath))
                inactivePaths.Add(pendingSnapshot[i].CachedPath);
            pendingSnapshot[i].Tcs.TrySetResult(true);
        }
#endif
        for (int i = 0; i < inactivePaths.Count; i++)
            BsaBundleCache.MarkInactive(inactivePaths[i]);

        index?.Dispose();
        index = new BsaIndex();
        MountRevision++;
    }

    internal static bool TryDecodePcm16(byte[] wav, out float[] samples, out int sampleRate, out int channels)
    {
        samples = null;
        sampleRate = 0;
        channels = 0;
        if (wav == null || wav.Length < 12 || !Tag(wav, 0, "RIFF") || !Tag(wav, 8, "WAVE") || U32(wav, 4) + 8 != wav.Length)
            return false;

        bool format = false;
        for (long at = 12; at + 8 <= wav.Length;)
        {
            long size = U32(wav, at + 4), body = at + 8;
            if (body + size > wav.Length) return false;
            if (Tag(wav, at, "fmt "))
            {
                if (size < 16) return false;
                int audioFormat = U16(wav, body);
                int ch = U16(wav, body + 2);
                long rate = U32(wav, body + 4);
                long byteRate = U32(wav, body + 8);
                int blockAlign = U16(wav, body + 12);
                int bitsPerSample = U16(wav, body + 14);
                format = audioFormat == 1 && (ch == 1 || ch == 2) && rate > 0 && rate <= 192000 &&
                    bitsPerSample == 16 && blockAlign == ch * 2 && byteRate == rate * blockAlign;
                if (format)
                {
                    sampleRate = (int)rate;
                    channels = ch;
                }
            }
            else if (Tag(wav, at, "data"))
            {
                if (!format || size == 0 || (size & 1) != 0) return false;
                int sampleCount = (int)(size / 2);
                if (sampleCount % channels != 0) return false;
                samples = new float[sampleCount];
                for (int i = 0; i < samples.Length; i++) samples[i] = (short)U16(wav, body + i * 2L) / 32768f;
                return true;
            }
            at = body + size + (size & 1);
        }
        return false;
    }

    internal static bool TryReadImageDimensions(byte[] data, int maxDimension, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (data == null || data.Length < 24 || maxDimension <= 0) return false;
        if (data[0] == 0xFF && data[1] == 0xD8) return JpegSize(data, maxDimension, out width, out height);
        for (int i = 0; i < PngSignature.Length; i++)
            if (data[i] != PngSignature[i]) return false;
        if (data[12] != (byte)'I' || data[13] != (byte)'H' || data[14] != (byte)'D' || data[15] != (byte)'R')
            return false;

        uint rawWidth = BigEndian(data, 16), rawHeight = BigEndian(data, 20);
        if (rawWidth == 0 || rawHeight == 0 || rawWidth > maxDimension || rawHeight > maxDimension) return false;
        width = (int)rawWidth;
        height = (int)rawHeight;
        return true;
    }

    private static bool JpegSize(byte[] data, int maxDimension, out int width, out int height)
    {
        width = height = 0;
        for (int i = 2; i + 9 < data.Length;)
        {
            if (data[i] != 0xFF) return false;
            byte marker = data[i + 1];
            if (marker == 0xFF) { i++; continue; }
            int length = (data[i + 2] << 8) | data[i + 3];
            if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
            {
                int h = (data[i + 5] << 8) | data[i + 6], w = (data[i + 7] << 8) | data[i + 8];
                if (w == 0 || h == 0 || w > maxDimension || h > maxDimension) return false;
                width = w; height = h;
                return true;
            }
            if (length < 2) return false;
            i += 2 + length;
        }
        return false;
    }

    private static uint BigEndian(byte[] data, int offset) =>
        ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];
    private static bool Tag(byte[] b, long at, string tag) =>
        b[at] == tag[0] && b[at + 1] == tag[1] && b[at + 2] == tag[2] && b[at + 3] == tag[3];
    private static int U16(byte[] b, long at) => b[at] | b[at + 1] << 8;
    private static long U32(byte[] b, long at) => b[at] | (long)b[at + 1] << 8 | (long)b[at + 2] << 16 | (long)b[at + 3] << 24;
}
