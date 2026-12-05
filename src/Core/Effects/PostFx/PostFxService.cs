using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.PostFx;

namespace BoscaliSummer.Core.Effects;

internal sealed class Sharpening
{
    private UniversalRenderPipelineAsset asset;
    private UpscalingFilterSelection savedFilter;
    private bool savedOverride;
    private float savedSharpness;

    private static UniversalRenderPipelineAsset Current => GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

    public void Apply(bool on, float strength)
    {
        UniversalRenderPipelineAsset current = Current;
        if (asset != null && asset != current) Restore();
        if (!on || current == null)
        {
            Restore();
            return;
        }
        if (asset == null)
        {
            asset = current;
            savedFilter = current.upscalingFilter;
            savedOverride = current.fsrOverrideSharpness;
            savedSharpness = current.fsrSharpness;
        }
        current.upscalingFilter = UpscalingFilterSelection.FSR;
        current.fsrOverrideSharpness = true;
        current.fsrSharpness = strength < 0f ? 0f : (strength > 1f ? 1f : strength);
    }

    public void Restore()
    {
        if (asset == null) return;
        asset.upscalingFilter = savedFilter;
        asset.fsrOverrideSharpness = savedOverride;
        asset.fsrSharpness = savedSharpness;
        asset = null;
    }

    public void Describe(IDictionary<string, object> state)
    {
        UniversalRenderPipelineAsset current = Current;
        state["sharpen"] = current != null && current.upscalingFilter == UpscalingFilterSelection.FSR && current.fsrOverrideSharpness
            ? current.fsrSharpness : -1f;
    }
}

internal sealed class PostFxService : MonoBehaviour, ISceneService, IClientEffect
{
    private const float Priority = 0.75f;
    private const float ApplySeconds = 0.25f;
    private const float LumaR = 0.2126f, LumaG = 0.7152f, LumaB = 0.0722f;

    private readonly Sharpening sharpening = new Sharpening();
    private readonly CinematicPost cinematic = new CinematicPost();
    private readonly CameraPostQuality postQuality = new CameraPostQuality();
    private EffectsSettings settings;
    private ManualLogSource logger;
    private GameObject holder;
    private VolumeProfile profile;
    private ColorAdjustments adjustments;
    private WhiteBalance balance;
    private ChannelMixer mixer;
    private float nextApply;

    internal static PostFxService Live { get; private set; }
    public string EffectId => "display-grade";

    internal void Configure(EffectsSettings value, ManualLogSource log = null)
    {
        settings = value;
        logger = log ?? Plugin.Logger;
        Live = this;
    }

    public void ResetForScene()
    {
        sharpening.Restore();
        postQuality.Restore();
        cinematic.Release();
        Teardown();
    }

    public void ReleaseFx()
    {
        postQuality.Dispose();
        sharpening.Restore();
        cinematic.Release();
        Teardown();
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["grade"] = holder != null;
        sharpening.Describe(state);
        cinematic.Describe(state);
        postQuality.Describe(state);
    }

    private void OnDestroy()
    {
        ReleaseFx();
        if (Live == this) Live = null;
    }

    private void OnDisable() => ReleaseFx();

    private void Update()
    {
        bool nightVision = GameAccess.TryGetNightVisionState(out _, out bool active) && active;
        if (holder != null) holder.SetActive(!nightVision);
        if (nightVision) sharpening.Restore();
        if (settings == null || Time.unscaledTime < nextApply) return;
        nextApply = Time.unscaledTime + ApplySeconds;

        bool on = settings.Enabled.Value;
        bool independentSharpen = CockpitState.RenderTuning.IndependentSharpening;
        sharpening.Apply(!nightVision && ((on && settings.SharpenEnabled.Value) || independentSharpen),
            independentSharpen ? CockpitState.RenderTuning.SharpenStrength : settings.SharpenStrength.Value);

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera world = cameras != null ? cameras.mainCamera : null;
        postQuality.Apply(level != null ? world : null, settings.Dithering.Value, settings.EdgeSmoothing.Value, logger);

        CinematicSettings cinema = settings.Cinematic;
        if (level != null && cinema.Enabled.Value && cinema.Strength.Value > 0f)
        {
            float sunHeight = level.sun != null ? -level.sun.transform.forward.y : 1f;
            float altitude = world != null ? world.transform.GlobalPosition().y : 0f;
            float shade = 0f, rain = 0f;
            if (WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot snap) && snap.ValidWeather)
            {
                shade = snap.CloudShade01;
                rain = snap.Precipitation01 * (1f - snap.Snow01);
            }
            cinematic.Apply(cinema, level, transform, new CinematicAtmosphere(sunHeight, shade, rain, altitude));
        }
        else cinematic.Release();

        if (!on || level == null || level.PostProcessing == null)
        {
            Teardown();
            return;
        }
        EnsureVolume(level);
        holder.SetActive(!nightVision);

        adjustments.contrast.Override(Mathf.Clamp(settings.Contrast.Value, -100f, 100f));
        balance.temperature.Override(Mathf.Clamp(settings.Temperature.Value, -100f, 100f));

        float s = 1f + Mathf.Clamp(settings.Saturation.Value, -100f, 100f) / 100f;
        float grey = (1f - s) * 100f, own = s * 100f;
        mixer.redOutRedIn.Override(LumaR * grey + own);
        mixer.redOutGreenIn.Override(LumaG * grey);
        mixer.redOutBlueIn.Override(LumaB * grey);
        mixer.greenOutRedIn.Override(LumaR * grey);
        mixer.greenOutGreenIn.Override(LumaG * grey + own);
        mixer.greenOutBlueIn.Override(LumaB * grey);
        mixer.blueOutRedIn.Override(LumaR * grey);
        mixer.blueOutGreenIn.Override(LumaG * grey);
        mixer.blueOutBlueIn.Override(LumaB * grey + own);
    }

    private void EnsureVolume(LevelInfo level)
    {
        if (holder != null) return;
        holder = new GameObject("BoscaliSummer.DisplayGrade");
        holder.transform.SetParent(transform, false);
        holder.layer = level.PostProcessing.gameObject.layer;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        adjustments = profile.Add<ColorAdjustments>();
        balance = profile.Add<WhiteBalance>();
        mixer = profile.Add<ChannelMixer>();

        Volume volume = holder.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = Priority;
        volume.sharedProfile = profile;
    }

    private void Teardown()
    {
        if (holder != null) Destroy(holder);
        if (profile != null) Destroy(profile);
        holder = null;
        profile = null;
    }
}
