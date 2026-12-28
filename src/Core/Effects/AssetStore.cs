using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BoscaliSummer.Core.Assets;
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
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };

    private static readonly Dictionary<string, AssetBundle> bundles = new Dictionary<string, AssetBundle>(StringComparer.Ordinal);
    private static readonly Dictionary<string, Shader> shaders = new Dictionary<string, Shader>(StringComparer.Ordinal);
    private static readonly Dictionary<(string Name, bool Mips, bool Linear, bool Compress), Texture2D> textures = new Dictionary<(string, bool, bool, bool), Texture2D>();
    private static readonly Dictionary<(string Name, float Ppu), Sprite> sprites = new Dictionary<(string, float), Sprite>();
    private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);

    // Empty until Mount: every read then answers "not there", exactly like a missing entry.
    // Field name `index` is reflected on directly by nomodkit's PatchProbe.
    private static BsaIndex index = new BsaIndex();

    // Swaps the active BsaIndex without calling Unity APIs (headless/CoreCLR safe).
    internal static int MountIndex(BsaIndex mounted)
    {
        BsaIndex next = mounted ?? new BsaIndex();
        BsaIndex previous = index;
        index = next;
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

    // Mounts the PE-overlaid asset container inside the mod DLL when present, otherwise loose .bsa containers beside it.
    // Out-of-game checks pass their own folder.
    internal static int Mount(string directory = null)
    {
        Action<string> log = message => Debug.LogWarning("[AssetStore] " + message);
        if (directory != null) return MountDirectory(directory, log);

        var mounted = new BsaIndex(keepStreamsOpen: true);
        string assemblyPath = typeof(AssetStore).Assembly.Location;
        if (!mounted.MountOverlay(assemblyPath, log))
            mounted.Mount(Path.GetDirectoryName(assemblyPath), log);
        return MountIndex(mounted);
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

    public static string Text(string logicalName, int maxBytes = 2 * 1024 * 1024)
    {
        byte[] data = Bytes(logicalName, maxBytes);
        if (data == null) return null;
        int offset = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
        return Encoding.UTF8.GetString(data, offset, data.Length - offset);
    }

    // Opens a bundle in place inside its container, by path and offset: no copy, no extraction. The caller owns the result.
    // Never LoadFromStream: Unity async texture upload threads share one stream position and crash D3D12.
    internal static AssetBundle OpenBundle(string logicalName, long maxBytes) =>
        index.TryGet(logicalName, out BsaIndex.Entry entry) && entry.Length > 0 && entry.Length <= maxBytes
            ? AssetBundle.LoadFromFile(entry.File, 0, (ulong)entry.Offset) : null;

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

        string prefix = logicalName + "\0";
        var drop = new List<string>();
        foreach (string key in shaders.Keys)
            if (key.StartsWith(prefix, StringComparison.Ordinal)) drop.Add(key);
        for (int i = 0; i < drop.Count; i++) shaders.Remove(drop[i]);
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
            if (bytes != null && TryDecodePcm16(bytes, out float[] samples, out int sampleRate, out int channels))
            {
                int frames = samples.Length / channels;
                if (frames > 0)
                {
                    clip = AudioClip.Create(name, frames, channels, sampleRate, false);
                    if (clip != null && !clip.SetData(samples, 0))
                    {
                        UnityEngine.Object.Destroy(clip);
                        clip = null;
                    }
                }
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

        index?.Dispose();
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
