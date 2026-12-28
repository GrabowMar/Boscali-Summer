using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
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
    private bool wasActive, enabledCached;

    public string EffectId => "immersion";

    private static readonly IKneeboardPort KneeboardPort = new KneeboardPortAdapter();

    internal static IKneeboardPort CreateKneeboardPort() => KneeboardPort;
    internal ILightingPort CreateLightingPort() => lights.CreatePort();

    public void Configure(ImmersionSettings value)
    {
        if (settings != null) settings.Enabled.SettingChanged -= OnEnabledChanged;
        settings = value;
        if (settings != null)
        {
            settings.Enabled.SettingChanged += OnEnabledChanged;
            enabledCached = settings.Enabled.Value;
        }
        else
        {
            enabledCached = false;
        }
        if (settings != null && KneeboardGallery == null)
        {
            KneeboardGallery = new KneeboardGallery(settings, OnKneeboardChanged);
        }
        if (CockpitPilot.Live != null) CockpitPilot.Live.Configure(settings, KneeboardGallery);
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

    private void OnEnabledChanged(object sender, EventArgs e) =>
        enabledCached = settings != null && settings.Enabled.Value;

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
        if (settings != null) settings.Enabled.SettingChanged -= OnEnabledChanged;
        if (KneeboardGallery != null) { KneeboardGallery.Release(); KneeboardGallery = null; }
        ReleaseFx();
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
        SunGlare.ReleaseData();
        mfdGlow.Release();
        surfaces.Reset();
        vitals.Reset();
        physiology.Reset();
        visor.Release();
        lights.Release();
        ExplosionFlash.Reset();
        airframeAudio.Silence();
        windAudio.Silence();
        breathingAudio.Silence(true);
        foley.Reset();
        IsCockpitActive = false;
        FollowingUnit = null;
        cachedMach = cachedTurbulence = cachedGust = 0f;
        lastAnglesDeg = Vector3.zero;
        wasActive = false;
    }

    internal static void OnGunShot(Gun gun)
    {
        if (Live == null) return;
        Live.shake.OnShot(gun);
        bool reduced = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();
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
        if (settings != null && settings.Enabled.Value) foley.Hit(pierce, blast);
    }

    internal void ApplyCameraOffset(CameraStateManager cam)
    {
        if (cam == null || cam.mainCamera == null || settings == null || !settings.Enabled.Value) return;
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        bool headOn = settings.HeadMotionEnabled.Value;
        bool extraOn = settings.ExtraShakeEnabled.Value;
        bool machOn = settings.MachBuffetEnabled.Value;

        if (!headOn)
        {
            headMotion.Reset();
            headMotion.Step(dt, 0f, false);
        }
        else
        {
            headMotion.Step(dt, settings.HeadMotionStrength.Value, true, physiology.Exertion01, physiology.ChestLift01,
                settings.ComfortMotionEnabled.Value);
        }

        shake.Tick(FollowingUnit as Aircraft, IsCockpitActive, extraOn, machOn,
            settings.ShakeStrength.Value, cachedMach, cachedTurbulence, cachedGust, dt);

        var (cp, cy, cr) = ImmersionMath.ComposeMotion(shake.AnglesDeg.x, shake.AnglesDeg.y, shake.AnglesDeg.z,
            settings.ShakeStrength.Value, settings.ComfortMotionEnabled.Value);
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

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float ambient = level != null ? level.GetAmbientLight() : 1f;
        float sunHeight = level != null && level.sun != null ? -level.sun.transform.forward.y : 1f;
        Camera eye = cam != null ? cam.mainCamera : null;
        bool reducedFlashes = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();
        Vector4 stormFlash = WeatherState.StormFlash;

        lights.Tick(aircraft, eye, sunHeight, cockpit, dt, stormFlash, reducedFlashes);

        bool weather = WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot snap) && snap.ValidWeather;
        float moisture = weather ? snap.Precipitation01 : 0f;
        cachedTurbulence = weather ? snap.Turbulence01 : 0f;
        cachedGust = weather ? snap.GustMps : 0f;
        float transmission = weather ? snap.DirectLightTransmission01 : 1f;
        float airspeed = aircraft != null ? aircraft.speed : 0f;
        float altitude = aircraft != null ? aircraft.GlobalPosition().y : 0f;
        float soundSpeed = ImmersionMath.SpeedOfSound(altitude);
        cachedMach = soundSpeed > 1f ? airspeed / soundSpeed : 0f;
        float slip01 = aircraft != null && aircraft.rb != null
            ? Mathf.Clamp(Vector3.Dot(aircraft.rb.linearVelocity, aircraft.transform.right) / Mathf.Max(airspeed, 15f) * 3f, -1f, 1f) : 0f;

        PilotVitalsSample sample = cockpit ? vitals.Read(aircraft) : default;
        PilotCue cues = cockpit ? physiology.Step(sample, dt) : PilotCue.None;
        if (cockpit) vitals.ConsumeHits();

        if (CockpitPilot.Live != null)
            CockpitPilot.Live.Tick(aircraft, eye, cockpit, headMotion.ForceG, physiology.ChestLift01, ambient);

        if (cockpit)
        {
            airframeAudio.TryRoute();
            windAudio.TryRoute();
            breathingAudio.TryRoute();
        }
        airframeAudio.Tick(headMotion.ForceG, dt, cockpit, 1f, settings.AirframeAudioEnabled.Value);
        windAudio.Tick(airspeed, cachedGust, cockpit, settings.WindAudioEnabled.Value, udt, moisture, altitude,
            slip01, cachedTurbulence);
        breathingAudio.Tick(cues, physiology, cockpit && settings.PilotBreathingEnabled.Value);
        foley.Tick(physiology.LoadG, dt, cockpit);

        Aircraft own = null;
        GameManager.GetLocalAircraft(out own);
        warnings.Tick(own, settings.VoiceWarningsEnabled.Value, settings.Enabled.Value, cockpit);

        Camera cockpitCam = cam != null && cam.cockpitCamRender != null && cam.cockpitCamRender.enabled ? cam.cockpitCamRender : null;
        sunGlare.Tick(level, eye, settings.SunGlareEnabled.Value, udt, transmission, cockpitCam);
        mfdGlow.Tick(aircraft, cockpit, ambient, settings.MfdGlowEnabled.Value);
        surfaces.Tick(aircraft, cockpit, settings.SurfaceImmersionEnabled.Value);

        Vector3 sunViewport = new Vector3(.5f, .5f, 0f);
        float sunFacing = 0f;
        if (eye != null && level != null && level.sun != null)
        {
            Vector3 toSun = -level.sun.transform.forward;
            sunFacing = Mathf.Clamp01(Vector3.Dot(eye.transform.forward, toSun));
            if (settings.SunGlareEnabled.Value) sunFacing *= sunGlare.DirectSun;
            sunViewport = eye.WorldToViewportPoint(eye.transform.position + toSun * 100f);
        }
        float temp = weather ? snap.TemperatureC : 15f - .0065f * Mathf.Max(0f, altitude);
        visor.Tick(cues, physiology, sunGlare.Visibility, ambient, temp, weather,
            cockpit && settings.HelmetVisorEnabled.Value, dt, sunViewport, sunFacing);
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
    }
}
