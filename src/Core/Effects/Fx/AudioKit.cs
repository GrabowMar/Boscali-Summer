using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using BepInEx;
using Cysharp.Threading.Tasks;
using StbVorbisSharp;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Networking;
using BoscaliSummer.Core.Game;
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

    /// <summary>One effect at one place in the world, heard after the time its sound takes to arrive.</summary>
    public static void PlayAt(string id, Vector3 position, float minDistance, float maxDistance, float volume = 1f)
    {
        float distance = WorldEffectCamera.DistanceTo(position);
        if (GameManager.IsHeadless || Datum.origin == null || distance > maxDistance) return;
        AudioClip clip = SfxClips.Get(id);
        float delay = distance / 340f;
        if (clip == null || !FxVoiceBus.TryOneShot(delay + clip.length)) return;
        var host = new GameObject("Sfx " + id);
        host.transform.SetParent(Datum.origin, false);
        host.transform.position = position;
        AudioSource source = host.AddComponent<AudioSource>();
        Route(source, AudioMixerKind.Effects);
        source.clip = clip;
        source.volume = volume;
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;
        source.PlayDelayed(delay);
        UnityEngine.Object.Destroy(host, delay + clip.length + .5f);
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

    private readonly struct DecodedOgg
    {
        public readonly float[] Samples;
        public readonly int SampleRate;
        public readonly int Channels;

        public DecodedOgg(float[] samples, int sampleRate, int channels)
        {
            Samples = samples;
            SampleRate = sampleRate;
            Channels = channels;
        }
    }

    /// <summary>
    /// Reads an Ogg Vorbis asset directly from the mounted BSA, decodes PCM off the main thread via StbVorbisSharp,
    /// and uploads a full in-memory <see cref="AudioClip"/> with zero disk writes or <see cref="UnityWebRequestMultimedia"/> overhead.
    /// Falls back to <see cref="UnpackCachedAsset"/> + <see cref="LoadClipFromFileAsync"/> if in-memory decoding fails.
    /// </summary>
    public static async UniTask<AudioClip> LoadOggFromAssetAsync(
        string logicalName,
        string clipName = null,
        int maxBytes = 12 * 1024 * 1024,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(logicalName) || maxBytes <= 0) return null;

        byte[] raw = AssetStore.Bytes(logicalName, maxBytes);
        if (raw == null || raw.Length == 0) return null;

        DecodedOgg decoded = await UniTask.RunOnThreadPool(() =>
        {
            if (AssetStore.TryDecodeOgg(
                raw,
                out float[] samples,
                out int sampleRate,
                out int channels,
                AssetStore.MaxOggDecodedSamples,
                ct))
            {
                return new DecodedOgg(samples, sampleRate, channels);
            }
            return default;
        }, configureAwait: true, cancellationToken: ct);

        ct.ThrowIfCancellationRequested();

        string name = string.IsNullOrEmpty(clipName) ? logicalName : clipName;
        if (decoded.Samples != null && decoded.Channels > 0 && decoded.SampleRate > 0)
        {
            int frames = decoded.Samples.Length / decoded.Channels;
            if (frames > 0)
            {
                AudioClip clip = AudioClip.Create(name, frames, decoded.Channels, decoded.SampleRate, false);
                if (clip != null)
                {
                    if (clip.SetData(decoded.Samples, 0))
                    {
                        if (ct.IsCancellationRequested)
                        {
                            UnityEngine.Object.Destroy(clip);
                            throw new OperationCanceledException(ct);
                        }
                        return clip;
                    }
                    UnityEngine.Object.Destroy(clip);
                }
            }
        }

        ModLog.WarnOnce(
            "AudioKit.OggFallback:" + logicalName,
            new InvalidDataException("StbVorbisSharp failed to decode " + logicalName + "; falling back to disk cache."));
        string fallbackPath = UnpackCachedAsset(logicalName, "OggFallback/" + SafeOggFileName(logicalName), maxBytes);
        return fallbackPath != null ? await LoadClipFromFileAsync(fallbackPath, ct: ct) : null;
    }

    /// <summary>
    /// Creates a streaming <see cref="AudioClip"/> backed by an in-memory StbVorbisSharp decoder.
    /// Native decoder buffers and the pinned copy of <paramref name="oggBytes"/> are released safely once the clip is unloaded and GC'd.
    /// </summary>
    public static AudioClip CreateStreamingOggClip(string name, byte[] oggBytes)
    {
        if (!AssetStore.HasOggMagic(oggBytes)) return null;

        StreamingOggState state = null;
        try
        {
            state = StreamingOggState.TryOpen(oggBytes);
            if (state == null) return null;

            string clipName = string.IsNullOrEmpty(name) ? "OggStream" : name;
            AudioClip clip = AudioClip.Create(
                clipName,
                state.TotalFrames,
                state.Channels,
                state.SampleRate,
                true,
                state.Read,
                state.SetPosition);
            if (clip == null)
            {
                state.Dispose();
                return null;
            }
            return clip;
        }
        catch (Exception ex)
        {
            state?.Dispose();
            ModLog.WarnOnce("AudioKit.StreamOgg:" + (name ?? string.Empty), ex);
            return null;
        }
    }

    private static string SafeOggFileName(string logicalName)
    {
        char[] chars = logicalName.ToCharArray();
        char[] invalid = Path.GetInvalidFileNameChars();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (c == '/' || c == '\\' || Array.IndexOf(invalid, c) >= 0)
                chars[i] = '_';
        }
        string clean = new string(chars);
        return clean.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ? clean : clean + ".ogg";
    }

    private sealed unsafe class StreamingOggState : IDisposable
    {
        private readonly object sync = new object();
        private byte[] data;
        private GCHandle pin;
        private StbVorbis.stb_vorbis vorbis;
        private bool disposed;

        public int Channels { get; }
        public int SampleRate { get; }
        public int TotalFrames { get; }

        private StreamingOggState(byte[] data, GCHandle pin, StbVorbis.stb_vorbis vorbis, int channels, int sampleRate, int totalFrames)
        {
            this.data = data;
            this.pin = pin;
            this.vorbis = vorbis;
            Channels = channels;
            SampleRate = sampleRate;
            TotalFrames = totalFrames;
        }

        public static StreamingOggState TryOpen(byte[] oggBytes)
        {
            byte[] owned = (byte[])oggBytes.Clone();
            GCHandle handle = default;
            StbVorbis.stb_vorbis decoder = null;
            try
            {
                handle = GCHandle.Alloc(owned, GCHandleType.Pinned);
                byte* ptr = (byte*)handle.AddrOfPinnedObject();
                int err = 0;
                decoder = StbVorbis.stb_vorbis_open_memory(ptr, owned.Length, &err);
                if (decoder == null || err != 0)
                    return null;

                StbVorbis.stb_vorbis_info info = StbVorbis.stb_vorbis_get_info(decoder);
                if (info.channels < 1 || info.channels > AssetStore.MaxOggChannels ||
                    info.sample_rate < AssetStore.MinOggSampleRate || info.sample_rate > AssetStore.MaxOggSampleRate)
                    return null;

                uint length = StbVorbis.stb_vorbis_stream_length_in_samples(decoder);
                if (length == 0 || (ulong)length * (ulong)info.channels > (ulong)AssetStore.MaxOggDecodedSamples)
                    return null;

                var state = new StreamingOggState(owned, handle, decoder, info.channels, (int)info.sample_rate, (int)length);
                decoder = null;
                handle = default;
                return state;
            }
            finally
            {
                if (decoder != null) StbVorbis.stb_vorbis_close(decoder);
                if (handle.IsAllocated) handle.Free();
            }
        }

        public void Read(float[] buffer)
        {
            if (buffer == null || buffer.Length == 0) return;
            lock (sync)
            {
                if (disposed || vorbis == null)
                {
                    Array.Clear(buffer, 0, buffer.Length);
                    return;
                }

                int totalFloats = 0;
                fixed (float* dst = buffer)
                {
                    while (totalFloats + Channels <= buffer.Length)
                    {
                        int gotFrames = StbVorbis.stb_vorbis_get_samples_float_interleaved(
                            vorbis, Channels, dst + totalFloats, buffer.Length - totalFloats);
                        if (gotFrames <= 0) break;
                        totalFloats += gotFrames * Channels;
                    }
                }

                for (int i = 0; i < totalFloats; i++)
                {
                    float s = buffer[i];
                    if (float.IsNaN(s) || float.IsInfinity(s))
                        buffer[i] = 0f;
                }
                if (totalFloats < buffer.Length)
                    Array.Clear(buffer, totalFloats, buffer.Length - totalFloats);
            }
        }

        public void SetPosition(int framePosition)
        {
            lock (sync)
            {
                if (disposed || vorbis == null) return;
                int clamped = framePosition < 0 ? 0 : framePosition > TotalFrames ? TotalFrames : framePosition;
                if (clamped == 0) StbVorbis.stb_vorbis_seek_start(vorbis);
                else StbVorbis.stb_vorbis_seek(vorbis, (uint)clamped);
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        ~StreamingOggState()
        {
            Dispose(false);
        }

        private void Dispose(bool disposing)
        {
            bool acquired = false;
            try
            {
                if (disposing)
                    Monitor.Enter(sync, ref acquired);
                if (disposed) return;
                disposed = true;
                if (vorbis != null)
                {
                    StbVorbis.stb_vorbis_close(vorbis);
                    vorbis = null;
                }
                if (pin.IsAllocated)
                    pin.Free();
                data = null;
            }
            finally
            {
                if (acquired)
                    Monitor.Exit(sync);
            }
        }
    }
}
