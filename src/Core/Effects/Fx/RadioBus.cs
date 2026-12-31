using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// The one radio every spoken line goes through: a voice through the RadioVoiceChain, a
/// key-up/squelch source and a hiss/bed loop. It takes on the sound of the channel that is keyed.
/// </summary>
internal sealed class RadioBus
{
    private const string HissId = "radio-hiss";
    private const float KeyScale = 0.35f, Fade = 0.08f, Lead = 0.1f, MinTail = 0.3f;

    private readonly AudioSource voice, key, bed;
    private readonly RadioBusFilter voiceFx;
    private ChatterBusProfile profile;
    private int keyTurn;
    private double keyedUntil;
    private float volume = 1f;
    private bool effects = true;

    public RadioBus(Transform root)
    {
        AudioMixerGroup mixer = SoundManager.i != null ? SoundManager.i.InterfaceMixer : null;
        voice = Source(root, "Voice", mixer, 16, false);
        voiceFx = voice.gameObject.AddComponent<RadioBusFilter>();
        key = Source(root, "Key", mixer, 32, false);
        bed = Source(root, "Bed", mixer, 64, true);
    }

    // One source per object: a filter script hears everything on its own object.
    private static AudioSource Source(Transform root, string name, AudioMixerGroup mixer, int priority, bool loop)
    {
        var go = new GameObject("Radio" + name) { hideFlags = HideFlags.HideAndDontSave };
        go.transform.SetParent(root, false);
        var source = go.AddComponent<AudioSource>();
        AvAudioSynth.Configure2D(source, loop: loop, priority: priority);
        source.outputAudioMixerGroup = mixer;
        return source;
    }

    public bool Speaking => voice.isPlaying;
    private bool Keyed => AudioSettings.dspTime < keyedUntil;

    public void Apply(float value, bool effectsOn)
    {
        volume = value;
        effects = effectsOn;
        voiceFx.Gain = value;
        voiceFx.Dry = !effectsOn;
        key.volume = value * KeyScale;
        if (!effectsOn) bed.Stop();
    }

    // Keys the channel and plays the recording; with no clip the line airs subtitle-only but still clicks.
    // Returns the airtime in seconds (0 when nothing was voiced).
    public float Transmit(ChatterChannel channel, AudioClip clip, float pan, bool cut, float silentSeconds, float strain)
    {
        if (cut || Speaking) Stop();
        profile = ChatterBusProfile.For(channel);
        voiceFx.Tune(profile, strain, AudioSettings.outputSampleRate);
        voiceFx.Pan = pan;

        double now = AudioSettings.dspTime;
        int take = keyTurn++ & 1;
        AudioClip up = SfxClips.Get(profile.KeyId + "-" + take);
        GameAssets assets = GameAccess.GameAssetsOrNull;
        if (up == null && assets != null) up = assets.radioStatic;
        if (up != null) key.PlayOneShot(up);

        float seconds = clip != null ? clip.length : 0f;
        voice.clip = clip;
        if (clip != null) voice.PlayScheduled(now + Lead);

        double end = now + Lead + (seconds > 0f ? seconds : Mathf.Max(MinTail, silentSeconds));
        AudioClip tail = SfxClips.Get(profile.TailId + "-" + take);
        if (tail != null)
        {
            key.clip = tail;
            key.PlayScheduled(end);
        }
        keyedUntil = end + (tail != null ? tail.length : 0f);

        AudioClip loop = profile.BedId != null ? SfxClips.Get(profile.BedId) : null;
        if (loop == null) loop = SfxClips.Get(HissId);
        if (bed.clip != loop) { bed.Stop(); bed.clip = loop; }
        if (effects && loop != null && !bed.isPlaying)
        {
            bed.volume = 0f;
            bed.Play();
        }
        return seconds > 0f ? seconds + Lead : 0f;
    }

    // Runs every frame only while the bus is busy: false once there is nothing left to play or fade.
    public bool Tick(float dt)
    {
        if (bed.isPlaying)
        {
            float level = volume * profile.HissLevel, target = Keyed ? level : 0f;
            bed.volume = Mathf.MoveTowards(bed.volume, target, Mathf.Max(0.0001f, level) * dt / Fade);
            if (target <= 0f && bed.volume <= 0f) bed.Stop();
        }
        return bed.isPlaying || Keyed;
    }

    public void Stop()
    {
        voice.Stop();
        key.Stop();
        bed.Stop();
        keyedUntil = 0;
    }
}

// Runs the chain on the audio thread. Gain and pan come after it: Unity applies the source's own before the filter,
// where they would change how hard the voice drives the radio.
internal sealed class RadioBusFilter : MonoBehaviour
{
    private readonly RadioVoiceChain chain = new RadioVoiceChain();
    private readonly object gate = new object();
    private float left, right;

    public volatile float Gain = 1f, Pan;
    public volatile bool Dry;

    public void Tune(in ChatterBusProfile profile, float strain, float rate)
    {
        lock (gate)
        {
            chain.Set(profile, strain, rate);
            chain.Clear();
        }
    }

    private void OnAudioFilterRead(float[] data, int channels)
    {
        float gain = Gain, pan = Pan;
        float toLeft = gain * (pan > 0f ? 1f - pan : 1f), toRight = gain * (pan < 0f ? 1f + pan : 1f);
        // Ramp over the block so a volume change does not click.
        float stepLeft = (toLeft - left) * channels / data.Length, stepRight = (toRight - right) * channels / data.Length;
        bool dry = Dry;
        lock (gate)
        {
            for (int i = 0; i + channels <= data.Length; i += channels)
            {
                float x = 0f;
                for (int c = 0; c < channels; c++) x += data[i + c];
                x /= channels;
                if (!dry) x = chain.Next(x);
                left += stepLeft;
                right += stepRight;
                for (int c = 0; c < channels; c++) data[i + c] = x * ((c & 1) == 0 ? left : right);
            }
        }
    }
}
