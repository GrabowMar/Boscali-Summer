using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fx;

internal static class SfxClips
{
    private const int SampleRate = 22050;
    private const string Prefix = "BoscaliSummer.Sfx.";
    internal const int MaxFileBytes = 2 * 1024 * 1024, MaxCachedClips = 256;
    internal const long MaxDecodedBytes = 64L * 1024 * 1024;
    internal const int MaxClipSeconds = 30;

    private readonly struct Cached
    {
        internal readonly AudioClip Clip;
        internal readonly long Bytes;
        internal readonly string Resource;
        internal Cached(AudioClip clip, long bytes, string resource) { Clip = clip; Bytes = bytes; Resource = resource; }
    }

    private static readonly Dictionary<string, Cached> clips = new Dictionary<string, Cached>(StringComparer.Ordinal);
    private static Dictionary<string, string> resources;
    private static long decodedBytes;
    private static int decodes, failed, rejected;

    internal static int KnownCount => Resources.Count;
    internal static IEnumerable<string> KnownIds => Resources.Keys;
    internal static int CachedCount => clips.Count;
    internal static long DecodedBytes => decodedBytes;
    internal static int DecodeCount => decodes;
    internal static int FailedCount => failed;
    internal static int RejectedCount => rejected;

    private static Dictionary<string, string> Resources
    {
        get
        {
            if (resources != null) return resources;
            resources = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string resource in typeof(SfxClips).Assembly.GetManifestResourceNames())
            {
                if (!resource.StartsWith(Prefix, StringComparison.Ordinal) || !resource.EndsWith(".wav", StringComparison.Ordinal)) continue;
                string id = resource.Substring(Prefix.Length, resource.Length - Prefix.Length - 4);
                if (ValidId(id)) resources[id] = resource;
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
        if (clip == null) Increment(ref failed); else Increment(ref decodes);
        decodedBytes += retained;
        clips[name] = new Cached(clip, retained, resource);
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
            if (cached.Resource != null) AssetStore.ReleaseWav(cached.Resource);
        clips.Clear();
        decodedBytes = 0;
        decodes = failed = rejected = 0;
    }

    private static bool ValidId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 80) return false;
        foreach (char c in id)
            if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-' && c != '_') return false;
        return true;
    }

    private static void Increment(ref int value) { if (value < int.MaxValue) value++; }
}
