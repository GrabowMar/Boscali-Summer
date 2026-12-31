using System;
using System.Collections;
using System.Threading;
using BepInEx.Logging;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Radio.Runtime;

/// <summary>
/// A music player for one clip at a time: loads a file in the background, evens out its loudness, crossfades from the
/// previous clip, pauses and stops; it does not pick the tracks.
/// </summary>
internal sealed class RadioProgram : IDisposable
{
    public enum Transport
    {
        Stopped,
        Loading,
        Playing,
        Paused
    }

    private readonly MonoBehaviour runner;
    private readonly GameObject host;
    private readonly string name;
    private readonly ManualLogSource logger;

    private AudioSource currentSource;
    private AudioSource incomingSource;
    private AudioClip currentClip;
    private AudioClip incomingClip;
    private bool currentClipOwned;
    private bool incomingClipOwned;
    private CancellationTokenSource pendingLoadCts;
    private Coroutine pendingCoroutine;
    private int loadGeneration;
    private float volume = 1f;
    private bool muted;
    private float crossfadeSeconds = 1.5f;
    private float currentGain = 1f, incomingGain = 1f;

    public RadioProgram(MonoBehaviour runner, GameObject host, string name, ManualLogSource logger)
    {
        if (runner == null) throw new ArgumentNullException(nameof(runner));
        if (host == null) throw new ArgumentNullException(nameof(host));
        this.runner = runner;
        this.host = host;
        this.name = name ?? "Program";
        this.logger = logger;
    }

    public Transport State { get; private set; }
    public bool Engaged => State != Transport.Stopped;
    public bool IsPlaying => State == Transport.Playing;
    public bool IsPaused => State == Transport.Paused;
    public string LastError { get; private set; }
    public int ClipGeneration { get; private set; }
    public int ErrorRevision { get; private set; }

    public float Duration =>
        currentClip != null ? currentClip.length : 0f;

    public float Elapsed =>
        currentSource != null && currentSource.clip != null ? currentSource.time : 0f;

    public float Progress
    {
        get
        {
            float duration = Duration;
            return duration > 0.01f ? Mathf.Clamp01(Elapsed / duration) : 0f;
        }
    }

    public bool Finished =>
        State == Transport.Playing && currentClip != null && pendingLoadCts == null && pendingCoroutine == null &&
        currentSource != null && !currentSource.isPlaying;

    public void SetVolume(float value)
    {
        volume = Mathf.Clamp01(value);
        if (State != Transport.Stopped && pendingCoroutine == null && currentSource != null)
            currentSource.volume = Level(currentGain);
    }

    public void SetMuted(bool value)
    {
        muted = value;
        if (value)
        {
            if (currentSource != null) currentSource.volume = 0f;
            if (incomingSource != null) incomingSource.volume = 0f;
        }
    }

    private float Level(float gain) =>
        muted ? 0f : volume * gain * AudioMixerVolume.GetPref(AudioMixerVolume.Master) * AudioMixerVolume.GetPref(AudioMixerVolume.Music);

    public void SetCrossfade(float seconds) => crossfadeSeconds = Mathf.Max(0f, seconds);

    public bool Prepare()
    {
        if (currentSource == null) currentSource = CreateSource();
        if (incomingSource == null) incomingSource = CreateSource();
        try
        {
            currentSource.volume = Level(currentGain);
            return SoundManager.i != null;
        }
        catch (Exception e)
        {
            logger?.LogDebug(name + " mixer not ready: " + e.Message);
            return false;
        }
    }

    public bool PlayClip(AudioClip clip, bool owned, float startTime, bool paused, bool loop = false)
    {
        if (clip == null || !Prepare())
        {
            LastError = clip == null ? "No clip" : "Mixer unavailable";
            ErrorRevision++;
            return false;
        }

        CancelPendingLoad();
        State = Transport.Loading;
        StartIncomingClip(clip, owned, startTime, paused, loop);
        return true;
    }

    public bool PlayFile(string path, string extension, string title, float startTime, bool paused)
    {
        if (string.IsNullOrEmpty(path) || !Prepare())
        {
            LastError = "No file";
            ErrorRevision++;
            return false;
        }

        CancelPendingLoad();
        State = Transport.Loading;
        var cts = new CancellationTokenSource();
        pendingLoadCts = cts;
        LoadTrackAsync(path, title, startTime, paused, loadGeneration, cts).Forget();
        return true;
    }

    public void Pause()
    {
        if (State != Transport.Playing || currentSource == null) return;
        currentSource.Pause();
        State = Transport.Paused;
    }

    public void Resume()
    {
        if (State != Transport.Paused || currentSource == null) return;
        currentSource.UnPause();
        State = Transport.Playing;
    }

    public void Stop()
    {
        CancelPendingLoad();
        if (currentSource != null)
        {
            currentSource.Stop();
            currentSource.clip = null;
        }
        DestroyClip(currentClip, currentClipOwned);
        currentClip = null;
        currentClipOwned = false;
        State = Transport.Stopped;
    }

    public void Dispose()
    {
        Stop();
        if (currentSource != null) UnityEngine.Object.Destroy(currentSource);
        if (incomingSource != null) UnityEngine.Object.Destroy(incomingSource);
        currentSource = null;
        incomingSource = null;
    }

    private async UniTaskVoid LoadTrackAsync(
        string path, string title, float startTime, bool paused, int generation, CancellationTokenSource cts)
    {
        AudioClip clip = null;
        try
        {
            clip = await AudioKit.LoadClipFromFileAsync(path, compressed: false, streamAudio: false, cts.Token);
            if (generation != loadGeneration || cts != pendingLoadCts)
            {
                DestroyClip(clip, true);
                return;
            }
            pendingLoadCts = null;

            if (clip == null)
            {
                State = currentClip != null ? Transport.Playing : Transport.Stopped;
                LastError = "Skipped unreadable track";
                ErrorRevision++;
                logger?.LogWarning(name + " could not decode a local track: " + path);
                return;
            }

            clip.name = title;
            StartIncomingClip(clip, true, startTime, paused);
            clip = null;
        }
        catch (OperationCanceledException)
        {
            DestroyClip(clip, true);
        }
        catch (Exception e)
        {
            DestroyClip(clip, true);
            if (generation != loadGeneration) return;
            State = currentClip != null ? Transport.Playing : Transport.Stopped;
            LastError = "Skipped unreadable track";
            ErrorRevision++;
            logger?.LogWarning(name + " track load failed: " + e.Message);
        }
        finally
        {
            if (cts == pendingLoadCts) pendingLoadCts = null;
            cts.Dispose();
        }
    }

    private void StartIncomingClip(AudioClip clip, bool owned, float startTime, bool paused, bool loop = false)
    {
        incomingClip = clip;
        incomingClipOwned = owned;
        incomingGain = Loudness.Gain(Loudness.Rms(clip));
        incomingSource.clip = clip;
        incomingSource.time = startTime <= 0f ? 0f :
            Mathf.Clamp(startTime, 0f, Math.Max(0f, clip.length - 0.05f));
        incomingSource.loop = loop;
        incomingSource.volume = 0f;
        incomingSource.Play();
        if (paused) incomingSource.Pause();
        // A zero-length fade completes before StartCoroutine returns.
        Coroutine fade = runner.StartCoroutine(CrossFadeToIncoming(paused));
        if (State == Transport.Loading) pendingCoroutine = fade;
    }

    private IEnumerator CrossFadeToIncoming(bool paused)
    {
        float duration = crossfadeSeconds;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float amount = duration <= 0f ? 1f : Mathf.Clamp01(elapsed / duration);
            incomingSource.volume = Level(incomingGain) * amount;
            if (currentSource != null) currentSource.volume = Level(currentGain) * (1f - amount);
            yield return null;
        }

        if (currentSource != null) currentSource.Stop();
        DestroyClip(currentClip, currentClipOwned);

        AudioSource oldSource = currentSource;
        currentSource = incomingSource;
        incomingSource = oldSource;
        currentClip = incomingClip;
        currentClipOwned = incomingClipOwned;
        incomingClip = null;
        incomingClipOwned = false;
        if (incomingSource != null)
        {
            incomingSource.clip = null;
            incomingSource.volume = 0f;
        }
        currentGain = incomingGain;
        currentSource.volume = Level(currentGain);
        pendingCoroutine = null;
        ClipGeneration++;
        State = paused ? Transport.Paused : Transport.Playing;
    }

    private void CancelPendingLoad()
    {
        loadGeneration++;
        if (pendingLoadCts != null)
        {
            CancellationTokenSource cts = pendingLoadCts;
            pendingLoadCts = null;
            cts.Cancel();
        }
        if (pendingCoroutine != null)
        {
            runner.StopCoroutine(pendingCoroutine);
            pendingCoroutine = null;
        }
        if (incomingSource != null)
        {
            incomingSource.Stop();
            incomingSource.clip = null;
        }
        DestroyClip(incomingClip, incomingClipOwned);
        incomingClip = null;
        incomingClipOwned = false;
    }

    private AudioSource CreateSource()
    {
        // Component.name would rename the shared mod root that hosts both players.
        AudioSource source = host.AddComponent<AudioSource>();
        AvAudioSynth.Configure2D(source, loop: false, priority: 0);
        source.ignoreListenerPause = true;
        source.volume = volume;
        return source;
    }

    private static void DestroyClip(AudioClip clip, bool owned)
    {
        if (owned && clip != null) UnityEngine.Object.Destroy(clip);
    }
}

internal static class Loudness
{
    internal const float Target = 0.12f;
    private const int Windows = 48, Frames = 2048;
    private static float[] buffer = Array.Empty<float>();

    internal static float Gain(float rms) => rms > 1e-4f ? Mathf.Clamp(Target / rms, 0.2f, 1f) : 1f;

    internal static float Rms(AudioClip clip)
    {
        if (clip == null || clip.loadType != AudioClipLoadType.DecompressOnLoad ||
            clip.loadState != AudioDataLoadState.Loaded || clip.samples <= Frames) return -1f;
        int length = Frames * System.Math.Max(1, clip.channels);
        if (buffer.Length < length) buffer = new float[length];
        double sum = 0d;
        long count = 0;
        for (int w = 0; w < Windows; w++)
        {
            int offset = (int)((long)(clip.samples - Frames) * (2 * w + 1) / (2 * Windows));
            if (!clip.GetData(buffer, offset)) return -1f;
            for (int i = 0; i < length; i++) sum += buffer[i] * buffer[i];
            count += length;
        }
        return count == 0 ? -1f : (float)System.Math.Sqrt(sum / count);
    }
}
