using UnityEngine;

namespace BoscaliSummer.Core.Ui;

public enum AvUiCue { Hover, Navigate, Press, Engage, Release, Confirm, Caution, Open }

/// <summary>
/// Plays the interface sounds of our pages and menus, such as click, tab change, confirm and caution, from recorded clips,
/// and a generated tick on hover, at the set volume without rapid repeats.
/// </summary>
public static class AvUiSound
{
    private const int Cues = 8;
    private const int SampleRate = 44100;
    private const float Gate = .018f;
    private static readonly AudioClip[] clips = new AudioClip[Cues];
    private static readonly bool[] owned = new bool[Cues];
    private static readonly string[] recorded = { null, "ui-tab", "ui-click-0", "ui-engage", "ui-release", "ui-confirm", "ui-caution", "ui-open" };
    private static readonly float[] gains = { .28f, .30f, .34f, .18f, .16f, .14f, .16f, .15f };
    private static readonly float[] last = { -1f, -1f, -1f, -1f, -1f, -1f, -1f, -1f };
    private static AudioSource source;
    private static System.Func<string, AudioClip> resolver;

    public static System.Func<string, AudioClip> Recorded
    {
        get => resolver;
        set { if (!ReferenceEquals(resolver, value)) { Reset(); resolver = value; } }
    }

    public static System.Action<AudioSource> Route { get; set; }

    public static float Volume { get; set; } = .7f;

    public static void Play(AvUiCue cue)
    {
        int i = (int)cue;
        if (Volume <= 0f || i < 0 || i >= Cues) return;
        AudioClip clip = clips[i];
        if (clip == null)
        {
            if (recorded[i] != null)
            {
                clip = Recorded?.Invoke(recorded[i]);
                owned[i] = false;
            }
            else
            {
                clip = Build(cue);
                owned[i] = clip != null;
            }
            clips[i] = clip;
        }
        if (clip == null || !Ensure()) return;
        float now = Time.unscaledTime;
        if (last[i] >= 0f && now - last[i] < Gate) return;
        last[i] = now;
        Route?.Invoke(source);
        source.PlayOneShot(clip, gains[i] * Mathf.Clamp01(Volume));
    }

    public static void Reset()
    {
        if (source != null) Object.Destroy(source.gameObject);
        source = null;
        for (int i = 0; i < clips.Length; i++)
        {
            if (owned[i] && clips[i] != null) Object.Destroy(clips[i]);
            clips[i] = null;
            owned[i] = false;
            last[i] = -1f;
        }
    }

    private static AudioClip Build(AvUiCue cue)
    {
        float seconds;
        float f0, f1, amp, decay;
        switch (cue)
        {
            case AvUiCue.Hover:    seconds = .006f; f0 = 1950f; f1 = 3300f; amp = .44f; decay = 3.5f; break;
            case AvUiCue.Navigate: seconds = .018f; f0 = 1100f; f1 = 1500f; amp = .50f; decay = 3.2f; break;
            case AvUiCue.Press:    seconds = .022f; f0 = 860f;  f1 = 1620f; amp = .55f; decay = 3.4f; break;
            case AvUiCue.Engage:   seconds = .045f; f0 = 660f;  f1 = 990f;  amp = .50f; decay = 2.6f; break;
            case AvUiCue.Release:  seconds = .040f; f0 = 880f;  f1 = 560f;  amp = .48f; decay = 2.8f; break;
            case AvUiCue.Confirm:  seconds = .065f; f0 = 880f;  f1 = 1320f; amp = .52f; decay = 2.4f; break;
            case AvUiCue.Caution:  seconds = .085f; f0 = 520f;  f1 = 780f;  amp = .52f; decay = 2.2f; break;
            default:               seconds = .075f; f0 = 540f;  f1 = 1080f; amp = .50f; decay = 2.5f; break;
        }

        int n = Mathf.Max(8, Mathf.RoundToInt(SampleRate * seconds));
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float u = i / (float)(n - 1);
            float t = i / (float)SampleRate;
            float env = Mathf.Sin(Mathf.PI * u) * Mathf.Exp(-u * decay);
            float freq = Mathf.Lerp(f0, f1, u);
            float wave = cue == AvUiCue.Hover
                ? .72f * Mathf.Sin(2f * Mathf.PI * f0 * t) + .28f * Mathf.Sin(2f * Mathf.PI * f1 * t)
                : Mathf.Sin(2f * Mathf.PI * freq * t);
            data[i] = amp * env * wave;
        }

        var clip = AudioClip.Create("NOA.UiCue." + cue, n, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static bool Ensure()
    {
        if (source != null) return true;
        var host = new GameObject("NOAvionics.UiSound", typeof(AudioSource));
        source = host.GetComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.volume = 1f;
        source.priority = 40;
        return source != null;
    }
}
