using System;
using System.IO;
using System.Threading;
using BepInEx;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Networking;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.Fx;

internal enum AudioMixerKind : byte
{
    Effects = 0,
    Interface = 1,
    Music = 2,
}

/// <summary>
/// Shared audio mixer routing, zero-allocation-on-hit BSA disk cache unpacking, and <see cref="UnityWebRequestMultimedia"/>
/// <see cref="AudioClip"/> decoding with cancellation/empty-sample cleanup.
/// </summary>
internal static class AudioKit
{
    public static AudioClip CreateMonoClip(
        string name,
        float[] samples,
        int sampleRate,
        bool hideAndDontSave = true) =>
        AvAudioSynth.CreateMono(name, sampleRate, samples, hideAndDontSave);

    public static bool Route(AudioSource source, AudioMixerKind kind, bool fallbackToEffects = false)
    {
        if (source == null) return false;
        SoundManager manager = SoundManager.i;
        if (manager == null) return false;

        AudioMixerGroup group = kind switch
        {
            AudioMixerKind.Interface => manager.InterfaceMixer,
            AudioMixerKind.Music => manager.MusicMixer,
            _ => manager.EffectsMixer,
        };
        if (group == null && fallbackToEffects)
            group = manager.EffectsMixer;
        if (group == null) return false;

        if (source.outputAudioMixerGroup != group)
            source.outputAudioMixerGroup = group;
        return true;
    }

    public static AudioType InferAudioType(string pathOrName)
    {
        if (string.IsNullOrEmpty(pathOrName)) return AudioType.MPEG;
        if (pathOrName.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)) return AudioType.OGGVORBIS;
        if (pathOrName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) return AudioType.WAV;
        return AudioType.MPEG;
    }

    /// <summary>
    /// Unpacks a mounted BSA entry into <c>BepInEx/cache/BoscaliSummer/&lt;relativeCachePath&gt;</c>,
    /// checking <see cref="AssetStore.StreamBytes"/> first so cache hits perform zero BSA byte allocations.
    /// </summary>
    public static string UnpackCachedAsset(
        string logicalName,
        string relativeCachePath,
        int maxBytes = 8 * 1024 * 1024)
    {
        if (string.IsNullOrEmpty(logicalName) || string.IsNullOrEmpty(relativeCachePath) || maxBytes <= 0)
            return null;

        try
        {
            long expectedBytes = AssetStore.StreamBytes(logicalName);
            if (expectedBytes <= 0 || expectedBytes > maxBytes) return null;

            string cached = Path.Combine(Paths.CachePath, "BoscaliSummer", relativeCachePath);
            if (File.Exists(cached) && new FileInfo(cached).Length == expectedBytes)
                return cached;

            byte[] bytes = AssetStore.Bytes(logicalName, maxBytes);
            if (bytes == null) return null;

            string dir = Path.GetDirectoryName(cached);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(cached, bytes);
            return cached;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ModLog.WarnOnce("AudioKit.Unpack:" + logicalName, ex);
            return null;
        }
    }

    public static async UniTask<AudioClip> LoadClipFromFileAsync(
        string filePath,
        bool compressed = false,
        bool streamAudio = false,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;

        AudioType audioType = InferAudioType(filePath);
        string uri = new Uri(Path.GetFullPath(filePath)).AbsoluteUri;
        using UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(uri, audioType);
        if (request.downloadHandler is DownloadHandlerAudioClip handler)
        {
            handler.compressed = compressed;
            handler.streamAudio = streamAudio;
        }

        try
        {
            await request.SendWebRequest().WithCancellation(ct);
            if (request.result != UnityWebRequest.Result.Success)
                return null;

            AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
            if (clip == null || clip.samples <= 0)
            {
                if (clip != null) UnityEngine.Object.Destroy(clip);
                return null;
            }
            return clip;
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            if (request.result == UnityWebRequest.Result.Success)
            {
                AudioClip discarded = DownloadHandlerAudioClip.GetContent(request);
                if (discarded != null) UnityEngine.Object.Destroy(discarded);
            }
            throw new OperationCanceledException(ct);
        }
        catch (UnityWebRequestException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
