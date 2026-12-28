using System;
using System.Threading;
using BepInEx.Logging;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Radio.Domain;

namespace BoscaliSummer.Features.Radio.Runtime;

// Heat Radio's player: a track's five loops run in step and only one is heard. Levels change on bar lines.
internal sealed class HeatRadio : IDisposable
{
    private const string Prefix = "BoscaliSummer.RadioAssets.Heat.";
    private const float SwitchSeconds = 0.06f;
    // The loops step from -26 to -12 LUFS; this puts the top one near the other stations' loudness.
    private const float Gain = 0.7f;

    private readonly GameObject host;
    private readonly ManualLogSource log;
    private readonly AudioSource[] loops = new AudioSource[HeatMusic.Levels];
    private readonly float[] faders = new float[HeatMusic.Levels];
    private AudioSource end;
    private CancellationTokenSource load;
    private HeatMusic.Track track;
    private int bar;
    private float fadeSeconds;
    private bool ready, ending;

    public HeatRadio(GameObject host, ManualLogSource log)
    {
        this.host = host;
        this.log = log;
    }

    public bool Tuned { get; private set; }
    public bool Paused { get; private set; }
    public bool Failed { get; private set; }
    public int Level { get; private set; }
    public bool Playing => Tuned && !Paused && (Level > 0 || ending);

    public void Tune(int index, bool paused)
    {
        Stop();
        Tuned = true;
        Paused = paused;
        track = HeatMusic.Tracks[index];
        load = new CancellationTokenSource();
        LoadAsync(load.Token).Forget();
    }

    public void SetPaused(bool paused)
    {
        if (!Tuned || Paused == paused) return;
        Paused = paused;
        if (!ready) return;
        for (int i = 0; i < loops.Length; i++)
            if (paused) loops[i].Pause(); else loops[i].UnPause();
        if (paused) end.Pause(); else end.UnPause();
    }

    public void Stop()
    {
        load?.Cancel();
        load?.Dispose();
        load = null;
        Tuned = Paused = Failed = ready = ending = false;
        Level = 0;
        for (int i = 0; i < loops.Length; i++) Unload(loops[i]);
        Unload(end);
    }

    // True once a chase is over and its end hit has rung out.
    public bool Tick(float heat, bool hunted, float volume)
    {
        if (!ready || Paused) return false;
        if (ending && !end.isPlaying)
        {
            ending = false;
            StopLoops();
            return true;
        }
        int want = HeatMusic.LevelFor(heat, hunted, Level);
        if (Level == 0)
        {
            if (want > 0 && !ending) StartLoops(want);
        }
        else
        {
            AudioSource lead = loops[Level - 1];
            int frequency = lead.clip.frequency, samples = lead.timeSamples;
            int now = track.BarAt(samples, (int)(SwitchSeconds * frequency), frequency);
            if (now != bar)
            {
                bar = now;
                if (want == 0) StartEnd(samples, frequency);
                else if (want != Level) fadeSeconds = want > Level ? SwitchSeconds : 0.5f * track.SamplesPerBar(frequency) / frequency;
                Level = want;
            }
        }
        for (int i = 0; i < loops.Length; i++)
        {
            faders[i] = Mathf.MoveTowards(faders[i], i == Level - 1 ? 1f : 0f, fadeSeconds > 0f ? Time.unscaledDeltaTime / fadeSeconds : 1f);
            loops[i].volume = faders[i] * volume * Gain;
        }
        end.volume = volume * Gain;
        return false;
    }

    public void Dispose()
    {
        Stop();
        for (int i = 0; i < loops.Length; i++)
            if (loops[i] != null) UnityEngine.Object.Destroy(loops[i]);
        if (end != null) UnityEngine.Object.Destroy(end);
    }

    private void StartLoops(int level)
    {
        double at = AudioSettings.dspTime + 0.1;
        for (int i = 0; i < loops.Length; i++)
        {
            faders[i] = 0f;
            loops[i].timeSamples = 0;
            loops[i].PlayScheduled(at);
        }
        Level = level;
        bar = 0;
        fadeSeconds = SwitchSeconds;
    }

    private void StartEnd(int samples, int frequency)
    {
        int perBar = track.SamplesPerBar(frequency);
        float wait = (perBar - samples % perBar) / (float)frequency;
        // A slow frame can find the bar line already behind it: then hit at once.
        end.PlayScheduled(AudioSettings.dspTime + (wait <= SwitchSeconds ? wait : 0f));
        ending = true;
        fadeSeconds = SwitchSeconds;
    }

    private void StopLoops()
    {
        for (int i = 0; i < loops.Length; i++) loops[i].Stop();
    }

    private async UniTaskVoid LoadAsync(CancellationToken ct)
    {
        try
        {
            for (int i = 0; i < loops.Length; i++) await LoadAsync(loops[i] = Source(loops[i], loop: true), "heat" + (i + 1), ct);
            await LoadAsync(end = Source(end, loop: false), "end", ct);
            ready = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (System.IO.InvalidDataException e)
        {
            log?.LogWarning("Heat Radio: " + e.Message);
            Failed = true;
        }
    }

    private async UniTask LoadAsync(AudioSource source, string part, CancellationToken ct)
    {
        string file = track.Id + "." + part + ".ogg";
        string path = AudioKit.UnpackCachedAsset(Prefix + file, "Radio/Heat/" + file);
        AudioClip clip = await AudioKit.LoadClipFromFileAsync(path, ct: ct);
        if (clip == null) throw new System.IO.InvalidDataException("could not load " + file);
        if (ct.IsCancellationRequested)
        {
            UnityEngine.Object.Destroy(clip);
            throw new OperationCanceledException(ct);
        }
        source.clip = clip;
    }

    private AudioSource Source(AudioSource source, bool loop)
    {
        if (source != null) return source;
        source = host.AddComponent<AudioSource>();
        AvAudioSynth.Configure2D(source, loop, priority: 0);
        source.ignoreListenerPause = true;
        source.volume = 0f;
        return source;
    }

    private static void Unload(AudioSource source)
    {
        if (source == null) return;
        source.Stop();
        AudioClip clip = source.clip;
        source.clip = null;
        if (clip != null) UnityEngine.Object.Destroy(clip);
    }
}
