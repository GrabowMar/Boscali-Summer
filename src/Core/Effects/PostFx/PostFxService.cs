using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.PostFx;

namespace BoscaliSummer.Core.Effects;

/// <summary>
/// Applies the player's own contrast, saturation and warmth to the screen, hidden under night vision, and feeds sun and
/// weather to the cinematic colour grade.
/// </summary>
internal sealed class PostFxService : ITickRunner, ISceneService, IClientEffect, IDisposable
{
    private const float Priority = 0.75f;
    private const float ApplySeconds = 0.25f;
    private const float LumaR = 0.2126f, LumaG = 0.7152f, LumaB = 0.0722f;

    private readonly CinematicPost cinematic = new CinematicPost();
    private EffectsSettings settings;
    private Transform hostParent;
    private GameObject holder;
    private VolumeProfile profile;
    private ColorAdjustments adjustments;
    private WhiteBalance balance;
    private ChannelMixer mixer;
    private float nextApply;

    internal static PostFxService Live { get; private set; }
    public string EffectId => "display-grade";

    internal void Configure(EffectsSettings value, Transform parent = null)
    {
        settings = value;
        hostParent = parent;
        Live = this;
    }

    public void ResetForScene()
    {
        cinematic.Release();
        Teardown();
    }

    public void ReleaseFx()
    {
        cinematic.Release();
        Teardown();
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["grade"] = holder != null;
        cinematic.Describe(state);
    }

    public void Dispose()
    {
        ReleaseFx();
        if (ReferenceEquals(Live, this)) Live = null;
    }

    public void Tick(float dt)
    {
        bool nightVision = GameAccess.TryGetNightVisionState(out _, out bool active) && active;
        if (holder != null) holder.SetActive(!nightVision);
        if (settings == null || Time.unscaledTime < nextApply) return;
        nextApply = Time.unscaledTime + ApplySeconds;

        bool on = settings.Enabled.Value;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera world = cameras != null ? cameras.mainCamera : null;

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
            cinematic.Apply(cinema, level, hostParent, new CinematicAtmosphere(sunHeight, shade, rain, altitude));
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
        if (hostParent != null) holder.transform.SetParent(hostParent, false);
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
        if (holder != null) UnityEngine.Object.Destroy(holder);
        if (profile != null) UnityEngine.Object.Destroy(profile);
        holder = null;
        profile = null;
    }
}
