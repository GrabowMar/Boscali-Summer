using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Client only: while the local player flies a live Gigafly the world goes black and white and Steel Mandible loops.
internal sealed class GigaflyAtmosphere : MonoBehaviour, ISceneService, IClientEffect
{
    private const string TrackOgg = "BoscaliSummer.Gigafly.steel-mandible.ogg";
    private const string TrackMp3 = "BoscaliSummer.Gigafly.steel-mandible.mp3";
    private const float MusicVolume = .5f;
    private readonly HashSet<AudioSource> quieted = new HashSet<AudioSource>();
    private GameObject holder;
    private Volume volume;
    private VolumeProfile profile;
    private AudioSource music;
    private float weight;
    private bool riding;
    private int asked;

    public string EffectId => "gigafly-atmosphere";

    public void ResetForScene() => Clear();
    public void ReleaseFx() => Clear();
    private void OnDestroy() => Clear();

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["weight"] = weight;
        state["riding"] = riding;
        state["music"] = music != null && music.isPlaying;
    }

    private void Update()
    {
        bool inside = GameManager.GetLocalAircraft(out Aircraft own) && own != null && !own.disabled && GigaflyTemplate.Is(own);
        Grade(inside);
        if (inside != riding)
        {
            riding = inside;
            if (inside) StartCoroutine(LoadMusic(++asked));
            else StopMusic();
        }
        // MusicManager swaps its two sources on every track change; keep both quiet while ours plays.
        if (music != null && music.isPlaying && MusicManager.i != null)
        {
            Quiet(GameAccess.GetCurrentMusicSource(MusicManager.i));
            Quiet(GameAccess.GetFadeMusicSource(MusicManager.i));
        }
    }

    private void Grade(bool inside)
    {
        weight = Mathf.MoveTowards(weight, inside ? 1f : 0f, Time.unscaledDeltaTime * .7f);
        if (weight <= .001f && holder == null) return;
        if (holder == null)
        {
            Volume native = LevelInfo.i != null ? LevelInfo.i.PostProcessing : null;
            if (native == null) return;
            holder = new GameObject("Gigafly Monochrome");
            if (Datum.origin != null) holder.transform.SetParent(Datum.origin, false);
            holder.layer = native.gameObject.layer;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;
            var grade = profile.Add<ColorAdjustments>();
            grade.saturation.Override(-100f);
            grade.contrast.Override(38f);

            // Red-amber B&W filter cuts atmospheric blue haze so sky, clouds, terrain, and HUD separate sharply.
            var mixer = profile.Add<ChannelMixer>();
            mixer.redOutRedIn.Override(64f);
            mixer.redOutGreenIn.Override(42f);
            mixer.redOutBlueIn.Override(-6f);
            mixer.greenOutRedIn.Override(64f);
            mixer.greenOutGreenIn.Override(42f);
            mixer.greenOutBlueIn.Override(-6f);
            mixer.blueOutRedIn.Override(64f);
            mixer.blueOutGreenIn.Override(42f);
            mixer.blueOutBlueIn.Override(-6f);

            // Keep shadow detail open (rider/chitin) while pulling blown-out cloud/haze highlights down so HUD & terrain pop.
            var ranges = profile.Add<ShadowsMidtonesHighlights>();
            ranges.shadowsStart.Override(0f);
            ranges.shadowsEnd.Override(0.28f);
            ranges.highlightsStart.Override(0.55f);
            ranges.highlightsEnd.Override(1f);
            ranges.shadows.Override(new Vector4(1f, 1f, 1f, 0.16f));
            ranges.midtones.Override(new Vector4(1f, 1f, 1f, -0.16f));
            ranges.highlights.Override(new Vector4(1f, 1f, 1f, -0.26f));

            var lgg = profile.Add<LiftGammaGain>();
            lgg.lift.Override(new Vector4(1f, 1f, 1f, 0.03f));
            lgg.gamma.Override(new Vector4(1f, 1f, 1f, -0.06f));
            lgg.gain.Override(new Vector4(1f, 1f, 1f, -0.12f));

            // Keep bloom strictly on HDR lasers/explosions so sunlit monochrome clouds don't wash out the view.
            var bloom = profile.Add<Bloom>();
            bloom.threshold.Override(1.40f);
            bloom.intensity.Override(0.28f);
            bloom.scatter.Override(0.55f);

            volume = holder.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1f;
            volume.sharedProfile = profile;
        }
        volume.weight = weight;
    }

    private IEnumerator LoadMusic(int ask)
    {
        string path = Unpack();
        if (path == null) yield break;
        AudioType audioType = path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ? AudioType.OGGVORBIS : AudioType.MPEG;
        using UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, audioType);
        // Keep the track compressed in memory rather than minutes of decoded PCM.
        ((DownloadHandlerAudioClip)request.downloadHandler).compressed = true;
        yield return request.SendWebRequest();
        AudioClip clip = request.result == UnityWebRequest.Result.Success ? DownloadHandlerAudioClip.GetContent(request) : null;
        if (clip == null)
        {
            Debug.LogWarning("[Gigafly] " + Path.GetFileName(path) + " could not be decoded: " + request.error);
            yield break;
        }
        if (ask != asked || !riding)
        {
            Destroy(clip);
            yield break;
        }
        if (music == null)
        {
            music = gameObject.AddComponent<AudioSource>();
            music.playOnAwake = false;
            music.spatialBlend = 0f;
            music.priority = 0;
            music.ignoreListenerPause = true;
            music.loop = true;
        }
        // The game's music slider applies through its mixer group.
        if (SoundManager.i != null) music.outputAudioMixerGroup = SoundManager.i.MusicMixer;
        music.clip = clip;
        music.volume = MusicVolume;
        music.Play();
    }

    private static string Unpack()
    {
        try
        {
            string fileName = "steel-mandible.ogg";
            byte[] bytes = AssetStore.Bytes(TrackOgg, 6 * 1024 * 1024);
            if (bytes == null)
            {
                fileName = "steel-mandible.mp3";
                bytes = AssetStore.Bytes(TrackMp3, 6 * 1024 * 1024);
            }
            if (bytes == null) return null;
            string folder = Path.Combine(BepInEx.Paths.CachePath, "BoscaliSummer", "Gigafly");
            string cached = Path.Combine(folder, fileName);
            if (File.Exists(cached) && new FileInfo(cached).Length == bytes.Length) return cached;
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(cached, bytes);
            return cached;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            Debug.LogWarning("[Gigafly] steel-mandible audio could not be unpacked: " + error.Message);
            return null;
        }
    }

    private void Quiet(AudioSource source)
    {
        if (source == null || source.mute) return;
        source.mute = true;
        quieted.Add(source);
    }

    private void StopMusic()
    {
        asked++;
        if (music != null)
        {
            AudioClip clip = music.clip;
            music.Stop();
            music.clip = null;
            if (clip != null) Destroy(clip);
        }
        foreach (AudioSource source in quieted)
            if (source != null) source.mute = false;
        quieted.Clear();
    }

    private void Clear()
    {
        StopMusic();
        riding = false;
        weight = 0f;
        if (holder != null) Object.Destroy(holder);
        if (profile != null)
        {
            foreach (VolumeComponent component in profile.components) if (component != null) Object.Destroy(component);
            Object.Destroy(profile);
        }
        holder = null;
        volume = null;
        profile = null;
    }
}
