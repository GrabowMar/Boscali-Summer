using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Loads and caches the mod's sound clips by id from the sound bundle or embedded wav files, with limits on length and
/// memory; an unknown or broken id gives null.
/// </summary>
internal static class SfxClips
{
    private const int SampleRate = 22050;
    private const string Prefix = "BoscaliSummer.Sfx.";
    private const string BundleName = "BoscaliSummer.Sfx.sfx.bundle";
    private const int MaxBundleBytes = 32 * 1024 * 1024;
    internal const int MaxFileBytes = 2 * 1024 * 1024, MaxCachedClips = 512;
    internal const long MaxDecodedBytes = 64L * 1024 * 1024;
    internal const int MaxClipSeconds = 30;

    private readonly struct Cached
    {
        internal readonly AudioClip Clip;
        internal readonly long Bytes;
        internal readonly string Resource;
        internal readonly bool FromBundle;
        internal Cached(AudioClip clip, long bytes, string resource, bool fromBundle)
        {
            Clip = clip;
            Bytes = bytes;
            Resource = resource;
            FromBundle = fromBundle;
        }
    }

    private static readonly Dictionary<string, Cached> clips = new Dictionary<string, Cached>(StringComparer.Ordinal);
    private static Dictionary<string, string> resources;
    private static Dictionary<string, string> bundleResources;
    private static int lastMountRevision = -1;
    private static long decodedBytes;
    private static int decodes, failed, rejected;

    internal static int KnownCount => Resources.Count;
    internal static int CachedCount => clips.Count;

    private static Dictionary<string, string> Resources
    {
        get
        {
            int mountRev = AssetStore.MountRevision;
            if (resources != null && lastMountRevision == mountRev) return resources;
            bool hadPrevious = resources != null;
            lastMountRevision = mountRev;
            if (hadPrevious) EvictFailedClips();
            resources = new Dictionary<string, string>(StringComparer.Ordinal);
            bundleResources = new Dictionary<string, string>(StringComparer.Ordinal);

            AssetBundle bundle = AssetStore.Bundle(BundleName, MaxBundleBytes);
            if (bundle != null)
            {
                foreach (string assetPath in bundle.GetAllAssetNames())
                {
                    string id = Path.GetFileNameWithoutExtension(assetPath);
                    if (ValidId(id))
                    {
                        bundleResources[id] = assetPath;
                        resources[id] = assetPath;
                    }
                }
            }

            ArraySegment<string> slice = AssetStore.WithPrefix(Prefix);
            for (int i = 0; i < slice.Count; i++)
            {
                string resource = slice.Array[slice.Offset + i];
                if (!resource.EndsWith(".wav", StringComparison.Ordinal)) continue;
                string id = resource.Substring(Prefix.Length, resource.Length - Prefix.Length - 4);
                if (ValidId(id) && !resources.ContainsKey(id))
                    resources[id] = resource;
            }
            return resources;
        }
    }

    public static AudioClip Get(string name)
    {
        if (!ValidId(name) || !Resources.TryGetValue(name, out string resource))
        {
            Increment(ref rejected);
            return null;
        }

        if (clips.TryGetValue(name, out Cached cached))
        {
            if (cached.Clip != null || ReferenceEquals(cached.Clip, null)) return cached.Clip;
            decodedBytes -= cached.Bytes;
            clips.Remove(name);
        }
        if (clips.Count >= MaxCachedClips) { Increment(ref rejected); return null; }

        AudioClip clip = null;
        long retained = 0;
        string bundleAsset = null;
        bool fromBundle = bundleResources != null && bundleResources.TryGetValue(name, out bundleAsset);
        if (fromBundle)
        {
            try
            {
                AssetBundle bundle = AssetStore.Bundle(BundleName, MaxBundleBytes);
                if (bundle != null)
                {
                    clip = bundle.LoadAsset<AudioClip>(bundleAsset);
                    if (clip != null)
                    {
                        if (clip.channels >= 1 && clip.frequency > 0 && clip.samples > 0 && clip.samples <= clip.frequency * MaxClipSeconds)
                        {
                            retained = clip.loadType == AudioClipLoadType.CompressedInMemory
                                ? System.Math.Max(1024L, (long)clip.samples * clip.channels / 4)
                                : (long)clip.samples * clip.channels * sizeof(float);
                            if (decodedBytes + retained > MaxDecodedBytes)
                            {
                                clip = null;
                                retained = 0;
                            }
                        }
                        else
                        {
                            clip = null;
                        }
                    }
                }
            }
            catch (Exception error)
            {
                clip = null;
                Plugin.Logger?.LogWarning("[Audio] Cannot load bundled SFX " + name + ": " + error.Message);
            }
        }
        else
        {
            try
            {
                long rawBytes = AssetStore.StreamBytes(resource);
                if (rawBytes > 0 && rawBytes <= MaxFileBytes && decodedBytes + rawBytes * 2 <= MaxDecodedBytes)
                {
                    clip = AssetStore.Wav(resource, "BoscaliSfx." + name, MaxFileBytes);
                    if (clip != null)
                    {
                        if (clip.frequency == SampleRate && clip.channels == 1 && clip.samples > 0 && clip.samples <= SampleRate * MaxClipSeconds)
                        {
                            retained = (long)clip.samples * sizeof(float);
                        }
                        else
                        {
                            AssetStore.ReleaseWav(resource);
                            clip = null;
                        }
                    }
                }
            }
            catch (Exception error)
            {
                AssetStore.ReleaseWav(resource);
                clip = null;
                Plugin.Logger?.LogWarning("[Audio] Cannot decode " + name + ": " + error.Message);
            }
        }
        if (clip == null) Increment(ref failed); else Increment(ref decodes);
        decodedBytes += retained;
        clips[name] = new Cached(clip, retained, resource, fromBundle);
        return clip;
    }

    internal static void Describe(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["audioKnownClips"] = KnownCount;
        state["audioCachedClips"] = CachedCount;
        state["audioDecodedBytes"] = decodedBytes;
        state["audioDecodedLimit"] = MaxDecodedBytes;
        state["audioDecodes"] = decodes;
        state["audioFailed"] = failed;
        state["audioRejected"] = rejected;
    }

    internal static void Clear()
    {
        foreach (Cached cached in clips.Values)
            if (!cached.FromBundle && cached.Resource != null) AssetStore.ReleaseWav(cached.Resource);
        clips.Clear();
        resources = null;
        bundleResources = null;
        lastMountRevision = -1;
        decodedBytes = 0;
        decodes = failed = rejected = 0;
    }

    private static void EvictFailedClips()
    {
        if (clips.Count == 0) return;
        List<string> remove = null;
        foreach (KeyValuePair<string, Cached> pair in clips)
        {
            if (!ReferenceEquals(pair.Value.Clip, null)) continue;
            if (remove == null) remove = new List<string>();
            remove.Add(pair.Key);
        }
        if (remove == null) return;
        for (int i = 0; i < remove.Count; i++) clips.Remove(remove[i]);
    }

    private static bool ValidId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 80) return false;
        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-' && c != '_') return false;
        }
        return true;
    }

    private static void Increment(ref int value) { if (value < int.MaxValue) value++; }
}
