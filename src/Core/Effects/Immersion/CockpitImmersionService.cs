using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Effects.PostFx;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects;

/// <summary>
/// Runs the local player's cockpit effects each frame: head motion, shake, sun glare, visor, breathing, voice warnings,
/// cabin light; also offers the kneeboard and lighting ports.
/// </summary>
internal sealed class CockpitImmersionService : ITickRunner, IFixedTickRunner, ISceneService, IClientEffect, IDisposable
{
    public static CockpitImmersionService Live { get; private set; }
    public static bool IsCockpitActive { get; private set; }
    public static Unit FollowingUnit { get; private set; }
    public static KneeboardGallery KneeboardGallery { get; private set; }

    private ImmersionSettings settings;
    private readonly HeadMotion headMotion = new HeadMotion();
    private readonly CockpitShake shake = new CockpitShake();
    private readonly CockpitCameraOffset cameraOffset = new CockpitCameraOffset();
    private readonly SunGlare sunGlare = new SunGlare();
    private readonly MfdGlow mfdGlow = new MfdGlow();
    private readonly SurfaceImmersion surfaces = new SurfaceImmersion();
    private readonly PilotVitals vitals = new PilotVitals();
    private readonly PilotPhysiology physiology = new PilotPhysiology();
    private readonly VisorOverlay visor = new VisorOverlay();
    private readonly CockpitWarnings warnings = new CockpitWarnings();
    private readonly CockpitFoley foley = new CockpitFoley();
    private readonly CockpitLights lights = new CockpitLights();
    private readonly AirframeAudio airframeAudio = new AirframeAudio();
    private readonly CanopyWindAudio windAudio = new CanopyWindAudio();
    private readonly PilotBreathingAudio breathingAudio = new PilotBreathingAudio();

    private Vector3 lastAnglesDeg;
    private float cachedMach, cachedTurbulence, cachedGust;
    private int cockpitFrames;
    private bool wasActive, cockpitCleared, enabledCached;
    private bool headOnCached, extraOnCached, machOnCached, comfortCached;
    private float headStrengthCached = 1f, shakeStrengthCached = 1f;
    private bool airframeAudioOnCached, windAudioOnCached, breathingOnCached, voiceWarningsOnCached;

    public string EffectId => "immersion";

    private static readonly IKneeboardPort KneeboardPort = new KneeboardPortAdapter();

    internal static IKneeboardPort CreateKneeboardPort() => KneeboardPort;
    internal ILightingPort CreateLightingPort() => lights.CreatePort();

    public void Configure(ImmersionSettings value)
    {
        BindSettings(settings, subscribe: false);
        settings = value;
        BindSettings(settings, subscribe: true);
        if (settings != null) PilotOutfit.Choose(settings.PilotModel.Value);
        SyncSettingsCache();
        if (settings != null && KneeboardGallery == null)
        {
            KneeboardGallery = new KneeboardGallery(settings, OnKneeboardChanged);
        }
        if (CockpitPilot.Live != null) CockpitPilot.Live.Configure(settings, KneeboardGallery);
    }

    private void BindSettings(ImmersionSettings value, bool subscribe)
    {
        if (value == null) return;
        if (subscribe)
        {
            value.Enabled.SettingChanged += OnSettingChanged;
            value.HeadMotionEnabled.SettingChanged += OnSettingChanged;
            value.ExtraShakeEnabled.SettingChanged += OnSettingChanged;
            value.MachBuffetEnabled.SettingChanged += OnSettingChanged;
            value.HeadMotionStrength.SettingChanged += OnSettingChanged;
            value.ComfortMotionEnabled.SettingChanged += OnSettingChanged;
            value.ShakeStrength.SettingChanged += OnSettingChanged;
            value.AirframeAudioEnabled.SettingChanged += OnSettingChanged;
            value.WindAudioEnabled.SettingChanged += OnSettingChanged;
            value.PilotBreathingEnabled.SettingChanged += OnSettingChanged;
            value.VoiceWarningsEnabled.SettingChanged += OnSettingChanged;
            value.PilotModel.SettingChanged += OnPilotModelChanged;
        }
        else
        {
            value.Enabled.SettingChanged -= OnSettingChanged;
            value.HeadMotionEnabled.SettingChanged -= OnSettingChanged;
            value.ExtraShakeEnabled.SettingChanged -= OnSettingChanged;
            value.MachBuffetEnabled.SettingChanged -= OnSettingChanged;
            value.HeadMotionStrength.SettingChanged -= OnSettingChanged;
            value.ComfortMotionEnabled.SettingChanged -= OnSettingChanged;
            value.ShakeStrength.SettingChanged -= OnSettingChanged;
            value.AirframeAudioEnabled.SettingChanged -= OnSettingChanged;
            value.WindAudioEnabled.SettingChanged -= OnSettingChanged;
            value.PilotBreathingEnabled.SettingChanged -= OnSettingChanged;
            value.VoiceWarningsEnabled.SettingChanged -= OnSettingChanged;
            value.PilotModel.SettingChanged -= OnPilotModelChanged;
        }
    }

    private void OnSettingChanged(object sender, EventArgs e) => SyncSettingsCache();

    private void SyncSettingsCache()
    {
        if (settings == null)
        {
            enabledCached = false;
            headOnCached = extraOnCached = machOnCached = comfortCached = false;
            headStrengthCached = shakeStrengthCached = 0f;
            airframeAudioOnCached = windAudioOnCached = breathingOnCached = voiceWarningsOnCached = false;
            return;
        }
        enabledCached = settings.Enabled.Value;
        headOnCached = settings.HeadMotionEnabled.Value;
        extraOnCached = settings.ExtraShakeEnabled.Value;
        machOnCached = settings.MachBuffetEnabled.Value;
        headStrengthCached = settings.HeadMotionStrength.Value;
        comfortCached = settings.ComfortMotionEnabled.Value;
        shakeStrengthCached = settings.ShakeStrength.Value;
        airframeAudioOnCached = settings.AirframeAudioEnabled.Value;
        windAudioOnCached = settings.WindAudioEnabled.Value;
        breathingOnCached = settings.PilotBreathingEnabled.Value;
        voiceWarningsOnCached = settings.VoiceWarningsEnabled.Value;
    }

    private sealed class KneeboardPortAdapter : IKneeboardPort
    {
        public int Count => KneeboardGallery != null ? KneeboardGallery.Count : 0;

        public int Selected
        {
            get => KneeboardGallery != null ? KneeboardGallery.Selected : 0;
            set { if (KneeboardGallery != null) KneeboardGallery.Selected = value; }
        }

        public string Name(int index) => KneeboardGallery != null ? KneeboardGallery.Name(index) : null;
        public Sprite Preview(int index) => KneeboardGallery != null ? KneeboardGallery.Preview(index) : null;
    }

    private void OnPilotModelChanged(object sender, EventArgs e)
    {
        if (settings == null) return;
        PilotOutfit.Choose(settings.PilotModel.Value);
        CockpitPilot.Live?.ResetForScene();    // binds again, in the new suit, on its next tick
    }

    private static void OnKneeboardChanged()
    {
        if (CockpitPilot.Live != null) CockpitPilot.Live.MarkKneeboardDirty();
    }

    public CockpitImmersionService(GameObject hostObject)
    {
        Live = this;
        if (hostObject != null)
        {
            airframeAudio.Initialize(hostObject);
            windAudio.Initialize(hostObject);
            breathingAudio.Initialize(hostObject);
            warnings.Initialize(hostObject);
            foley.Initialize(hostObject);
        }
    }

    public void Dispose()
    {
        BindSettings(settings, subscribe: false);
        settings = null;
        SyncSettingsCache();
        if (KneeboardGallery != null) { KneeboardGallery.Release(); KneeboardGallery = null; }
        ReleaseFx();
        SunGlare.ReleaseData();
        airframeAudio.Release();
        windAudio.Release();
        breathingAudio.Release();
        warnings.Release();
        foley.Release();
        if (ReferenceEquals(Live, this)) Live = null;
    }

    public void ResetForScene() => ReleaseFx();

    public void ReleaseFx()
    {
        cameraOffset.Remove();
        headMotion.Reset();
        shake.Release();
        sunGlare.Release();
        mfdGlow.Release();
        surfaces.Reset();
        vitals.Reset();
        physiology.Reset();
        visor.Release();
        lights.Release();
        ExplosionFlash.Reset();
        PilotEyes.Rest();
        airframeAudio.Silence();
        windAudio.Silence();
        breathingAudio.Silence(true);
        foley.Reset();
        IsCockpitActive = false;
        FollowingUnit = null;
        cachedMach = cachedTurbulence = cachedGust = 0f;
        lastAnglesDeg = Vector3.zero;
        wasActive = false;
        cockpitCleared = false;
    }

    /// <summary>The pilot's eyes show the wound, so the game's red picture is not needed.</summary>
    internal static bool ShowsWounds => Live != null && Live.enabledCached && PilotEyes.Ready;

    internal static void OnGunShot(Gun gun)
    {
        if (Live == null) return;
        Live.shake.OnShot(gun);
        bool reduced = FxBus.Profile.ReducedFlashes || (WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes());
        if (!reduced && gun != null && gun.info != null)
            ExplosionFlash.ReportGun(gun.transform.position, gun.info.massPerRound * gun.info.muzzleVelocity);
    }

    internal void OnPlayerHit(float pierce, float blast)
    {
        vitals.AddHit(blast);
        if (blast >= 10f)
        {
            lights.Kick(.6f);
        }
        if (enabledCached) foley.Hit(pierce, blast);
    }

    internal void ApplyCameraOffset(CameraStateManager cam)
    {
        if (cam == null || cam.mainCamera == null || !enabledCached) return;
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        bool headOn = headOnCached;
        bool extraOn = extraOnCached;
        bool machOn = machOnCached;

        if (!headOn)
        {
            headMotion.Reset();
            headMotion.Step(dt, 0f, false);
        }
        else
        {
            headMotion.Step(dt, headStrengthCached, true, physiology.Exertion01, physiology.ChestLift01,
                comfortCached);
        }

        shake.Tick(FollowingUnit as Aircraft, IsCockpitActive, extraOn, machOn,
            shakeStrengthCached, cachedMach, cachedTurbulence, cachedGust, dt);

        var (cp, cy, cr) = ImmersionMath.ComposeMotion(shake.AnglesDeg.x, shake.AnglesDeg.y, shake.AnglesDeg.z,
            shakeStrengthCached, comfortCached);
        Vector3 composedShake = new Vector3(cp, cy, cr);
        Quaternion composedOffset = headMotion.Offset * Quaternion.Euler(composedShake);
        lastAnglesDeg = headMotion.AnglesDeg + composedShake;

        Transform target = cam.mainCamera.transform;
        bool bodyOn = CockpitPilot.Live != null && CockpitPilot.Live.BodyActive;
        Vector3 positionOffset = bodyOn ? target.forward * CockpitCameraOffset.PlayerBodyEyeForwardMetres : default;
        if (headOn || extraOn || machOn || bodyOn)
            cameraOffset.Apply(target, composedOffset, positionOffset);
        else
            cameraOffset.Remove();
    }

    internal void RemoveCameraOffset()
    {
        cameraOffset.Remove();
    }

    public void FixedTick(float fixedDt)
    {
        if (GameManager.IsHeadless || settings == null || !enabledCached) return;
        if (IsCockpitActive && FollowingUnit is Aircraft aircraft)
            headMotion.Measure(aircraft, fixedDt);
    }

    public void Tick(float dtFrame)
    {
        if (GameManager.IsHeadless) return;
        if (settings == null || !enabledCached)
        {
            if (wasActive) ReleaseFx();
            return;
        }
        wasActive = true;

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        FollowingUnit = cam != null ? cam.followingUnit : null;
        IsCockpitActive = cam != null && cam.currentState == cam.cockpitState && FollowingUnit != null;
        Aircraft aircraft = FollowingUnit as Aircraft;
        bool cockpit = IsCockpitActive && aircraft != null;
        if (cockpit) cockpitFrames++;

        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        float udt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (headMotion.Discontinuity) shake.ResetMeasurements();

        if (!cockpit)
        {
            cameraOffset.Remove();
            headMotion.Reset();
            shake.Release();
            vitals.Reset();
            physiology.Reset();
            lastAnglesDeg = Vector3.zero;
        }

        ref readonly VisualProfile vp = ref FxBus.Profile;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float ambient = level != null ? level.GetAmbientLight() : 1f;
        bool hasSun = level != null && level.sun != null;
        Vector3 toSun = hasSun ? -level.sun.transform.forward : Vector3.up;
        float sunHeight = toSun.y;
        Camera eye = cam != null ? cam.mainCamera : null;
        bool reducedFlashes = vp.ReducedFlashes || (WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes());
        bool sunGlareOn = vp.SunGlareTier >= 1 && !reducedFlashes;
        Vector4 stormFlash = WeatherState.StormFlash;

        bool weather = WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot snap) && snap.ValidWeather;
        float transmission = weather ? snap.DirectLightTransmission01 : 1f;
        float altitude = aircraft != null ? aircraft.GlobalPosition().y : 0f;

        PilotVitalsSample sample = cockpit ? vitals.Read(aircraft) : default;
        PilotCue cues = cockpit ? physiology.Step(sample, dt) : PilotCue.None;
        if (cockpit) vitals.ConsumeHits();
        if (cockpit) PilotEyes.Set(physiology.Tunnel01, physiology.Daze01, physiology.Beat01, reducedFlashes || comfortCached);
        else PilotEyes.Rest();

        if (CockpitPilot.Live != null)
            CockpitPilot.Live.Tick(aircraft, eye, cockpit, headMotion.ForceG, physiology.ChestLift01, ambient);

        if (cockpit || !cockpitCleared)
        {
            if (cockpit)
            {
                cockpitCleared = false;
                float moisture = weather ? snap.Precipitation01 : 0f;
                float cloudDensity = weather ? snap.CloudDensity01 : 0f;
                float cloudShade = weather ? snap.CloudShade01 : (level != null && eye != null ? Mathf.Clamp01(level.GetCloudOcclusion(eye.transform.position)) : 0f);
                float overcastGloom = CockpitAtmosphereMath.OvercastGloom(cloudShade, moisture, cloudDensity);
                cachedTurbulence = weather ? snap.Turbulence01 : 0f;
                cachedGust = weather ? snap.GustMps : 0f;
                float airspeed = aircraft.speed;
                float soundSpeed = ImmersionMath.SpeedOfSound(altitude);
                cachedMach = soundSpeed > 1f ? airspeed / soundSpeed : 0f;
                float slip01 = aircraft.rb != null
                    ? Mathf.Clamp(Vector3.Dot(aircraft.rb.linearVelocity, aircraft.transform.right) / Mathf.Max(airspeed, 15f) * 3f, -1f, 1f) : 0f;

                float rawSunFacing = eye != null && hasSun ? Mathf.Clamp01(Vector3.Dot(eye.transform.forward, toSun)) : 0f;
                ControlInputs ctrl = aircraft.disabled ? null : aircraft.GetInputs();
                float afterburner01 = ctrl != null ? Mathf.Clamp01((ctrl.throttle - 0.85f) / 0.15f) : 0f;
                lights.Tick(aircraft, eye, sunHeight, true, dt, stormFlash, reducedFlashes,
                    ambient, cloudDensity, cloudShade, moisture, transmission, rawSunFacing, toSun, afterburner01);

                airframeAudio.TryRoute();
                windAudio.TryRoute();
                breathingAudio.TryRoute();
                airframeAudio.Tick(headMotion.ForceG, dt, true, 1f, airframeAudioOnCached);
                windAudio.Tick(airspeed, cachedGust, true, windAudioOnCached, udt, moisture, altitude,
                    slip01, cachedTurbulence);
                breathingAudio.Tick(cues, physiology, breathingOnCached);
                foley.Tick(physiology.LoadG, dt, true);

                mfdGlow.Tick(aircraft, true, ambient, vp.MfdGlowEnabled, overcastGloom, cloudDensity);
                surfaces.Tick(aircraft, true, vp.SurfaceImmersionEnabled);

                Vector3 sunViewport = new Vector3(.5f, .5f, 0f);
                float sunFacing = rawSunFacing;
                if (eye != null && hasSun)
                {
                    Transform eyeTransform = eye.transform;
                    if (sunGlareOn) sunFacing *= sunGlare.DirectSun;
                    sunViewport = eye.WorldToViewportPoint(eyeTransform.position + toSun * 100f);
                }
                float temp = weather ? snap.TemperatureC : 15f - .0065f * Mathf.Max(0f, altitude);
                visor.Tick(cues, physiology, sunGlare.Visibility, ambient, temp, weather,
                    vp.HelmetVisorEnabled, dt, sunViewport, sunFacing,
                    cloudDensity, moisture, cloudShade, transmission, altitude, airspeed);
            }
            else
            {
                cockpitCleared = true;
                lights.Tick(aircraft, eye, sunHeight, false, dt, stormFlash, reducedFlashes);
                if (CockpitPilot.Live != null)
                    CockpitPilot.Live.Tick(aircraft, eye, false, headMotion.ForceG, physiology.ChestLift01, ambient);
                airframeAudio.Tick(headMotion.ForceG, dt, false, 1f, airframeAudioOnCached);
                windAudio.Tick(0f, 0f, false, windAudioOnCached, udt, 0f, altitude, 0f, 0f);
                breathingAudio.Tick(PilotCue.None, physiology, false);
                mfdGlow.Tick(aircraft, false, ambient, vp.MfdGlowEnabled);
                surfaces.Tick(aircraft, false, vp.SurfaceImmersionEnabled);
                visor.Tick(PilotCue.None, physiology, 0f, ambient, 15f, false, false, dt, new Vector3(.5f, .5f, 0f), 0f);
            }
        }

        Aircraft own = null;
        GameManager.GetLocalAircraft(out own);
        warnings.Tick(own, voiceWarningsOnCached, enabledCached, cockpit);

        Camera cockpitCam = cam != null && cam.cockpitCamRender != null && cam.cockpitCamRender.enabled ? cam.cockpitCamRender : null;
        sunGlare.Tick(level, eye, sunGlareOn, udt, transmission, cockpitCam);
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["immersionCockpit"] = IsCockpitActive;
        state["immersionCockpitFrames"] = cockpitFrames;
        state["immersionAngles"] = lastAnglesDeg;
        state["immersionGlare"] = sunGlare.Intensity;
        state["immersionGlareDirect"] = sunGlare.DirectSun;
        state["immersionGlareWorldOpen"] = sunGlare.WorldOpen;
        state["immersionGlareCockpitOpen"] = sunGlare.CockpitOpen;
        state["immersionGlareWorldFresh"] = sunGlare.WorldDepthFresh;
        state["immersionGlareCockpitFresh"] = sunGlare.CockpitDepthFresh;
        state["immersionVisorSunLit"] = visor.SunLit;
        state["immersionVisorAtmosMist"] = visor.AtmosMist;
        state["immersionMfdPanels"] = mfdGlow.PanelCount;
        state["immersionMfdBoost"] = mfdGlow.Boost;
        state["immersionCreaks"] = airframeAudio.Creaks;
        state["immersionWindPlaying"] = windAudio.IsPlaying;
        state["immersionWindVolume"] = windAudio.Volume;
        state["immersionBreathingPlaying"] = breathingAudio.IsPlaying;
        state["immersionBreathingPlayed"] = breathingAudio.Played;
        state["immersionWarningsSaid"] = warnings.Said;
        state["immersionFoley"] = foley.Played + warnings.Foley;
        state["immersionShots"] = shake.Shots;
        state["immersionTouchdowns"] = shake.Touchdowns;
        state["immersionGearLocks"] = shake.GearLocks;
        state["immersionSurfaces"] = surfaces.SurfaceCount;
        state["immersionVisorVisible"] = visor.Visible;
        state["immersionCockpitLight"] = lights.Intensity;
        state["immersionCockpitScatter"] = lights.ScatterIntensity;
    }
}
