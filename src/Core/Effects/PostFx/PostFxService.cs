using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Effects.PostFx;

namespace BoscaliSummer.Core.Effects;

/// <summary>
/// Thin lifecycle runner driving the unified filmic URP Volume (<see cref="CinematicPost"/>) from
/// <see cref="FxBus.Profile"/>, live weather atmosphere, restrained dynamic flight cues, and optional user
/// display-grade offsets; suspends immediately under night vision without reallocating GPU curves.
/// </summary>
internal sealed class PostFxService : ITickRunner, ISceneService, IClientEffect, IDisposable
{
    private const float AtmosphericApplySeconds = 0.25f;

    private readonly CinematicPost cinematic = new CinematicPost();
    private EffectsSettings settings;
    private Transform hostParent;
    private float nextApply;
    private float nextParticleSweep;
    private bool dirty = true;
    private bool wasNightVision;
    private bool hadDynamicCue;
    private float smoothedAfterburner;
    private float smoothedG = 1f;
    private bool atmosphereInitialized;
    private float smoothedShade;
    private float smoothedRain;
    private float smoothedCloudDensity;
    private float inCloudSoak;
    private float breakoutPulse;
    private float lastAtmoUpdate;
    private bool hadCloudTransition;

    // Cached display-grade config entries (zero per-frame ConfigEntry.Value reads).
    private bool cachedDisplayEnabled;
    private float cachedContrast;
    private float cachedSaturation;
    private float cachedTemperature;

    internal static PostFxService Live { get; private set; }
    public string EffectId => "display-grade";

    internal void Configure(EffectsSettings value, Transform parent = null)
    {
        UnsubscribeDisplaySettings();
        settings = value;
        hostParent = parent;
        Live = this;
        FxBus.ProfileChanged -= OnProfileChanged;
        FxBus.ProfileChanged += OnProfileChanged;
        SubscribeDisplaySettings();
        RefreshCachedDisplaySettings();
        dirty = true;
    }

    private void SubscribeDisplaySettings()
    {
        if (settings == null) return;
        settings.Enabled.SettingChanged += OnDisplaySettingChanged;
        settings.Contrast.SettingChanged += OnDisplaySettingChanged;
        settings.Saturation.SettingChanged += OnDisplaySettingChanged;
        settings.Temperature.SettingChanged += OnDisplaySettingChanged;
    }

    private void UnsubscribeDisplaySettings()
    {
        if (settings == null) return;
        settings.Enabled.SettingChanged -= OnDisplaySettingChanged;
        settings.Contrast.SettingChanged -= OnDisplaySettingChanged;
        settings.Saturation.SettingChanged -= OnDisplaySettingChanged;
        settings.Temperature.SettingChanged -= OnDisplaySettingChanged;
    }

    private void OnDisplaySettingChanged(object sender, EventArgs args)
    {
        RefreshCachedDisplaySettings();
        dirty = true;
    }

    private void RefreshCachedDisplaySettings()
    {
        if (settings == null) return;
        cachedDisplayEnabled = settings.Enabled.Value;
        cachedContrast = settings.Contrast.Value;
        cachedSaturation = settings.Saturation.Value;
        cachedTemperature = settings.Temperature.Value;
    }

    private void OnProfileChanged() => dirty = true;

    public void ResetForScene()
    {
        FxBus.ResetForScene();
        cinematic.Release();
        nextApply = 0f;
        nextParticleSweep = 0f;
        dirty = true;
        wasNightVision = false;
        hadDynamicCue = false;
        smoothedAfterburner = 0f;
        smoothedG = 1f;
        atmosphereInitialized = false;
        smoothedShade = 0f;
        smoothedRain = 0f;
        smoothedCloudDensity = 0f;
        inCloudSoak = 0f;
        breakoutPulse = 0f;
        lastAtmoUpdate = 0f;
        hadCloudTransition = false;
    }

    public void ReleaseFx()
    {
        cinematic.Release();
        dirty = true;
        hadDynamicCue = false;
        atmosphereInitialized = false;
        smoothedCloudDensity = 0f;
        inCloudSoak = 0f;
        breakoutPulse = 0f;
        hadCloudTransition = false;
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["grade"] = cinematic.DisplayActive;
        cinematic.Describe(state);
    }

    public void Dispose()
    {
        FxBus.ProfileChanged -= OnProfileChanged;
        UnsubscribeDisplaySettings();
        ReleaseFx();
        if (ReferenceEquals(Live, this)) Live = null;
    }

    public void Tick(float dt)
    {
        float now = Time.unscaledTime;
        if (now >= nextParticleSweep)
        {
            nextParticleSweep = now + AtmosphericApplySeconds;
            ParticleFx.SweepExpired();
        }

        bool nightVision = GameAccess.TryGetNightVisionState(out _, out bool active) && active;
        if (nightVision)
        {
            cinematic.SetSuspended(true);
            wasNightVision = true;
            return;
        }
        if (wasNightVision)
        {
            wasNightVision = false;
            dirty = true;
        }
        if (settings == null) return;

        ref readonly VisualProfile profile = ref FxBus.Profile;
        bool wantFastCues = profile.DynamicFlightCues;
        CinematicFlightCues cues = default;
        bool liveImpulse = false;
        if (wantFastCues)
            liveImpulse = SampleFlightCues(dt, profile.ReducedFlashes, out cues);

        // Track in-cloud immersion & cloud-breakout eye adaptation smoothly at full framerate on Balanced+.
        bool hasSnap = WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot envSnap) && envSnap.ValidWeather;
        float rawCloudDensity = hasSnap ? envSnap.CloudDensity01 : 0f;
        float rawTransmission = hasSnap ? envSnap.DirectLightTransmission01 : 1f;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float liveSunHeight = level != null && level.sun != null ? -level.sun.transform.forward.y : 1f;
        float stormFlash = profile.ReducedFlashes ? 0f : Mathf.Clamp01(WeatherState.StormFlash.w);

        bool cloudReactive = profile.CinematicEnabled && (breakoutPulse > 0.003f ||
            Mathf.Abs(rawCloudDensity - smoothedCloudDensity) > 0.015f ||
            (rawCloudDensity > 0.04f && stormFlash > 0.02f));

        if (!dirty && !liveImpulse && !hadDynamicCue && !cloudReactive && !hadCloudTransition && now < nextApply) return;

        dirty = false;
        hadDynamicCue = liveImpulse;
        hadCloudTransition = cloudReactive;
        if (now >= nextApply) nextApply = now + AtmosphericApplySeconds;

        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera world = cameras != null ? cameras.mainCamera : null;

        CinematicAtmosphere atmosphere = default;
        if (level != null)
        {
            float altitude = world != null ? world.transform.GlobalPosition().y : 0f;
            float rawShade = hasSnap ? envSnap.CloudShade01 : 0f;
            float rawRain = hasSnap ? envSnap.Precipitation01 * (1f - envSnap.Snow01) : 0f;

            float atmoDt = atmosphereInitialized ? now - lastAtmoUpdate : 0f;
            lastAtmoUpdate = now;
            if (!atmosphereInitialized)
            {
                smoothedShade = rawShade;
                smoothedRain = rawRain;
                smoothedCloudDensity = rawCloudDensity;
                inCloudSoak = 0f;
                breakoutPulse = 0f;
                atmosphereInitialized = true;
            }
            else
            {
                // ~0.65 s exponential transition for storm/rain; responsive ~0.22 s transition for cloud walls.
                smoothedShade = CinematicGradeMath.SmoothAtmosphere(smoothedShade, rawShade, atmoDt);
                smoothedRain = CinematicGradeMath.SmoothAtmosphere(smoothedRain, rawRain, atmoDt);
                smoothedCloudDensity = CinematicGradeMath.SmoothAtmosphere(smoothedCloudDensity, rawCloudDensity, atmoDt, 0.22f);
                CinematicGradeMath.StepCloudBreakout(smoothedCloudDensity, rawTransmission, liveSunHeight, atmoDt,
                    profile.ReducedFlashes, ref inCloudSoak, ref breakoutPulse);
            }

            atmosphere = new CinematicAtmosphere(liveSunHeight, smoothedShade, smoothedRain, altitude, stormFlash,
                smoothedCloudDensity, rawTransmission, breakoutPulse);
        }

        var display = new CinematicDisplayOffsets(
            cachedDisplayEnabled,
            cachedContrast,
            cachedSaturation,
            cachedTemperature);

        cinematic.Apply(
            in profile,
            FxBus.LegacyOverrides.CinematicEnabled,
            level,
            hostParent,
            in atmosphere,
            in cues,
            in display,
            nightVision: false);
    }

    private bool SampleFlightCues(float dt, bool reducedFlashes, out CinematicFlightCues cues)
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        bool isCockpit = cameras != null && cameras.currentState == cameras.cockpitState;
        Aircraft aircraft = cameras != null ? cameras.followingUnit as Aircraft : null;

        float rawG = 1f;
        float rawAb = 0f;
        float mach = 0f;
        if (aircraft != null && !aircraft.disabled)
        {
            rawG = aircraft.gForce;
            ControlInputs inputs = aircraft.GetInputs();
            if (inputs != null)
                rawAb = Mathf.InverseLerp(0.84f, 0.98f, inputs.throttle);
            float alt = aircraft.GlobalPosition().y;
            float sos = ImmersionMath.SpeedOfSound(alt);
            mach = sos > 1f ? aircraft.speed / sos : 0f;
        }

        float step = Mathf.Clamp01(Mathf.Max(dt, 0.001f) * 8f);
        smoothedG = Mathf.Lerp(smoothedG, rawG, step);
        smoothedAfterburner = Mathf.Lerp(smoothedAfterburner, rawAb, Mathf.Clamp01(Mathf.Max(dt, 0.001f) * 5f));

        float blast = reducedFlashes ? 0f : ExplosionFlash.Level(Time.time);
        float storm = reducedFlashes ? 0f : Mathf.Clamp01(WeatherState.StormFlash.w);

        cues = new CinematicFlightCues(smoothedG, smoothedAfterburner, blast, storm, mach, isCockpit, reducedFlashes);

        return (isCockpit && Mathf.Abs(smoothedG) > 3.8f) ||
            smoothedAfterburner > 0.05f ||
            blast > 0.01f ||
            storm > 0.01f ||
            (mach > 0.90f && mach < 1.28f);
    }
}
