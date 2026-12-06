using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace BoscaliSummer.Core.Effects;

internal static class AssetStore
{
    private const int MaxImageDimension = 8192;
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };

    private static readonly Dictionary<string, AssetBundle> bundles = new Dictionary<string, AssetBundle>(StringComparer.Ordinal);
    private static readonly Dictionary<string, Shader> shaders = new Dictionary<string, Shader>(StringComparer.Ordinal);
    private static readonly Dictionary<(string Name, bool Mips, bool Linear), Texture2D> textures = new Dictionary<(string, bool, bool), Texture2D>();
    private static readonly Dictionary<(string Name, float Ppu), Sprite> sprites = new Dictionary<(string, float), Sprite>();
    private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
    private static bool pruned;

    public static byte[] Bytes(string logicalName, int maxBytes = 16 * 1024 * 1024, Assembly from = null)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0) return null;
        Assembly assembly = from ?? typeof(AssetStore).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(logicalName);
        return ReadStream(stream, maxBytes);
    }

    internal static byte[] ReadStream(Stream stream, int maxBytes)
    {
        if (stream == null || stream.Length <= 0 || stream.Length > maxBytes) return null;
        var data = new byte[(int)stream.Length];
        int read = 0;
        while (read < data.Length)
        {
            int count = stream.Read(data, read, data.Length - read);
            if (count <= 0) return null;
            read += count;
        }
        return data;
    }

    internal static long StreamBytes(string logicalName, Assembly from = null)
    {
        if (string.IsNullOrEmpty(logicalName)) return 0;
        Assembly assembly = from ?? typeof(AssetStore).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(logicalName);
        return stream != null ? stream.Length : 0;
    }

    public static string Text(string logicalName, int maxBytes = 2 * 1024 * 1024, Assembly from = null)
    {
        byte[] data = Bytes(logicalName, maxBytes, from);
        if (data == null) return null;
        int offset = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
        return Encoding.UTF8.GetString(data, offset, data.Length - offset);
    }

    // Cached, failures included. Never LoadFromStream: Unity async texture upload threads share one stream position and crash D3D12.
    public static AssetBundle Bundle(string logicalName, int maxBytes = 64 * 1024 * 1024, Assembly from = null)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0) return null;
        if (bundles.TryGetValue(logicalName, out AssetBundle cached) &&
            (cached != null || ReferenceEquals(cached, null)))
            return cached;

        AssetBundle bundle = null;
        try
        {
            bundle = LoadBundle(from ?? typeof(AssetStore).Assembly, logicalName, maxBytes);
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

    public static Texture2D Texture(string logicalName, bool mipChain = false, bool linear = false, int maxBytes = 8 * 1024 * 1024)
    {
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0) return null;
        var key = (logicalName, mipChain, linear);
        if (textures.TryGetValue(key, out Texture2D cached) && (cached != null || ReferenceEquals(cached, null)))
            return cached;

        Texture2D texture = null;
        byte[] data = Bytes(logicalName, maxBytes);
        if (data != null && TryReadImageDimensions(data, MaxImageDimension, out int width, out int height))
        {
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain, linear)
            {
                name = logicalName,
                filterMode = mipChain ? FilterMode.Trilinear : FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (ImageConversion.LoadImage(decoded, data, true) && decoded.width == width && decoded.height == height)
                texture = decoded;
            else
                UnityEngine.Object.Destroy(decoded);
        }
        textures[key] = texture;
        return texture;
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

    public static bool TryDecodeSprite(byte[] data, int maxDimension, string name, out Texture2D texture, out Sprite sprite)
    {
        texture = null;
        sprite = null;
        if (data == null || maxDimension <= 0 || !TryReadImageDimensions(data, maxDimension, out int width, out int height))
            return false;

        var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        if (!ImageConversion.LoadImage(decoded, data, true) || decoded.width != width || decoded.height != height)
        {
            UnityEngine.Object.Destroy(decoded);
            return false;
        }
        Sprite created = UnityEngine.Sprite.Create(decoded, new Rect(0f, 0f, decoded.width, decoded.height),
            new Vector2(0.5f, 0.5f), 100f);
        if (created == null)
        {
            UnityEngine.Object.Destroy(decoded);
            return false;
        }
        created.name = name + "Sprite";
        created.hideFlags = HideFlags.HideAndDontSave;
        texture = decoded;
        sprite = created;
        return true;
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
            foreach (Material m in r.sharedMaterials) UseGameShader(m);
    }

    public static void UseGameShader(Material material)
    {
        if (material == null) return;
        Shader shader = material.shader;
        Shader native = shader != null ? UnityEngine.Shader.Find(shader.name) : null;
        if (native == null) return;
        int queue = material.renderQueue;
        material.shader = native;
        material.renderQueue = queue;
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

    private static AssetBundle LoadBundle(Assembly assembly, string logicalName, int maxBytes)
    {
        try
        {
            string file = ExtractBundle(assembly, logicalName, maxBytes);
            AssetBundle fromFile = file != null ? AssetBundle.LoadFromFile(file) : null;
            if (fromFile != null) return fromFile;
        }
        catch (Exception error)
        {
            Debug.LogWarning("[AssetStore] " + logicalName + " cache: " + error.Message);
        }
        byte[] bytes = Bytes(logicalName, maxBytes, assembly);
        return bytes != null ? AssetBundle.LoadFromMemory(bytes) : null;
    }

    private static string ExtractBundle(Assembly assembly, string logicalName, int maxBytes)
    {
        using Stream resource = assembly.GetManifestResourceStream(logicalName);
        if (resource == null || resource.Length <= 0 || resource.Length > maxBytes) return null;
        string home = Path.Combine(BepInEx.Paths.CachePath, "BoscaliSummer", "Bundles");
        string folder = Path.Combine(home, assembly.ManifestModule.ModuleVersionId.ToString("N"));
        string file = Path.Combine(folder, logicalName);
        if (File.Exists(file) && new FileInfo(file).Length == resource.Length) return file;
        Directory.CreateDirectory(folder);
        if (!pruned)
        {
            pruned = true;
            foreach (string other in Directory.GetDirectories(home))
                if (!string.Equals(other, folder, StringComparison.OrdinalIgnoreCase))
                    try { Directory.Delete(other, true); } catch (Exception ex) { ModLog.WarnOnce("AssetStore.PruneBundleCache", ex); }
        }
        string partial = file + ".tmp";
        using (FileStream output = File.Create(partial)) resource.CopyTo(output);
        if (File.Exists(file)) File.Delete(file);
        File.Move(partial, file);
        return file;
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
