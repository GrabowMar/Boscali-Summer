using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Orchestrates all external client-side effects in one zero-config-read pass driven by <see cref="FxBus.Profile"/>:
/// flares, vanilla jet/afterburner plumes, contrails, aerodynamic vapour, unified land surface wakes, minor combat
/// impacts/sparks, airfield &amp; city lights, sky optics, near-miss cracks, missile booms and nuclear cloud holes.
/// </summary>
internal sealed class WorldFx : ITickRunner, ISceneService, IClientEffect, IDisposable
{
    private readonly GameObject hostObject;
    private ImmersionSettings settings;
    private NearMissCrack crack;
    private readonly Contrails contrails = new Contrails();
    private readonly SurfaceWakeField surfaceWake = new SurfaceWakeField();
    private readonly FlareField flares = new FlareField();
    private readonly EngineVfxField engines = new EngineVfxField();
    private readonly CombatMinorFx combatMinor = new CombatMinorFx();
    private readonly AirfieldLights airfield = new AirfieldLights();
    private readonly CityLights city = new CityLights();
    private readonly Vapour vapour = new Vapour();
    private readonly SkyOptics optics = new SkyOptics();
    private readonly MissileBoom boom = new MissileBoom();
    private readonly NuclearCloudBlasts nuclearBlasts = new NuclearCloudBlasts();

    private bool active, wasActive;
    private bool enabledCached, muffleCached, crackCached, parkedCached, missileBoomCached;
    private bool contrailsOwning, vapourOwning;
    private float cachedLight = 1f;
    private float cloudHumidityCarry;

    internal static WorldFx Live { get; private set; }
    internal static bool CrackArmed => Live != null && Live.active && Live.crackCached;
    internal static bool MuffleArmed => Live != null && Live.active && Live.muffleCached;
    internal static bool ParkedArmed => Live != null && Live.active && Live.parkedCached;
    internal static bool ContrailsOwning => Live != null && Live.active && Live.contrailsOwning;
    internal static bool VapourOwning => Live != null && Live.active && Live.vapourOwning;

    internal NearMissCrack Crack => crack ??= new NearMissCrack(hostObject);
    public string EffectId => "world-fx";

    public WorldFx(GameObject hostObject)
    {
        this.hostObject = hostObject;
        Live = this;
    }

    internal void Configure(ImmersionSettings value)
    {
        Live = this;
        BindSettings(settings, subscribe: false);
        settings = value;
        BindSettings(settings, subscribe: true);
        SyncSettingsCache();
    }

    private void BindSettings(ImmersionSettings value, bool subscribe)
    {
        if (value == null) return;
        if (subscribe)
        {
            value.Enabled.SettingChanged += OnSettingChanged;
            value.CockpitMuffleEnabled.SettingChanged += OnSettingChanged;
            value.NearMissCrackEnabled.SettingChanged += OnSettingChanged;
            value.ParkedAircraftEnabled.SettingChanged += OnSettingChanged;
            value.MissileBoomEnabled.SettingChanged += OnSettingChanged;
        }
        else
        {
            value.Enabled.SettingChanged -= OnSettingChanged;
            value.CockpitMuffleEnabled.SettingChanged -= OnSettingChanged;
            value.NearMissCrackEnabled.SettingChanged -= OnSettingChanged;
            value.ParkedAircraftEnabled.SettingChanged -= OnSettingChanged;
            value.MissileBoomEnabled.SettingChanged -= OnSettingChanged;
        }
    }

    private void OnSettingChanged(object sender, EventArgs e) => SyncSettingsCache();

    private void SyncSettingsCache()
    {
        if (settings == null)
        {
            enabledCached = muffleCached = crackCached = parkedCached = missileBoomCached = false;
            return;
        }
        enabledCached = settings.Enabled.Value;
        muffleCached = settings.CockpitMuffleEnabled.Value;
        crackCached = settings.NearMissCrackEnabled.Value;
        parkedCached = settings.ParkedAircraftEnabled.Value;
        missileBoomCached = settings.MissileBoomEnabled.Value;
    }

    internal static void OnNuclearBlast(Vector3 globalPos, float yieldKt)
    {
        if (Live != null) Live.nuclearBlasts.Add(globalPos, yieldKt, Time.time);
    }

    internal static void OnTouchdown(Aircraft aircraft, float sinkMps)
    {
        if (Live != null && Live.active && FxBus.Profile.DustWakeEnabled)
            Live.surfaceWake.Touchdown(aircraft, sinkMps, Live.cachedLight);
    }

    public void ResetForScene()
    {
        contrails.Reset();
        surfaceWake.Reset();
        flares.Reset();
        engines.Reset();
        combatMinor.Reset();
        airfield.Reset();
        city.Reset();
        vapour.Reset();
        optics.Reset();
        boom.Reset();
        nuclearBlasts.Reset();
        if (crack != null) crack.Reset();
        LightPoints.Release();
        wasActive = false;
        contrailsOwning = false;
        vapourOwning = false;
        cloudHumidityCarry = 0f;
    }

    public void ReleaseFx()
    {
        ResetForScene();
        contrails.ReleaseResources();
        flares.ReleaseResources();
        engines.ReleaseResources();
        combatMinor.ReleaseResources();
        vapour.ReleaseResources();
        boom.Release();
        ChaffVisuals.ReleaseShared();
        if (crack != null) { crack.Release(); crack = null; }
        active = false;
    }

    public void Dispose()
    {
        BindSettings(settings, subscribe: false);
        settings = null;
        SyncSettingsCache();
        ReleaseFx();
        if (ReferenceEquals(Live, this)) Live = null;
    }

    public void Tick(float dtFrame)
    {
        if (GameManager.IsHeadless) return;
        nuclearBlasts.Tick(Time.time);
        active = settings != null && enabledCached;
        if (!active)
        {
            if (wasActive) ResetForScene();
            return;
        }
        wasActive = true;

        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        Camera eye = cams != null ? cams.mainCamera : null;
        if (eye == null || Datum.origin == null)
        {
            contrailsOwning = false;
            vapourOwning = false;
            return;
        }

        ref readonly VisualProfile vp = ref FxBus.Profile;
        Vector3 eyeLocal = eye.transform.position;
        GlobalPosition at = eyeLocal.ToGlobalPosition();
        Vector3 eyeGlobal = at.AsVector3();

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float ambient = level != null ? level.GetAmbientLight() : 1f;
        float light = Mathf.Clamp(ambient, .14f, 1f);
        cachedLight = light;

        float dt = Mathf.Min(Time.deltaTime, .05f);
        float now = Time.time;

        float rainAhead = 0f, humidity = .15f, snowAhead = 0f, lightThrough = 1f;
        float snapCondensation = 0f, snapCloudDensity = 0f;
        WeatherViewSample sky = default;
        bool haveSky = false, haveEnv = false;
        if (WeatherState.TrySample(at.x, at.z, out sky))
        {
            haveSky = true;
            humidity = Mathf.Clamp01(sky.Cover * .9f + sky.Rain01);
        }
        if (WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot snap) && snap.ValidWeather)
        {
            haveEnv = true;
            snapCondensation = snap.Condensation01;
            snapCloudDensity = snap.CloudDensity01;
            humidity = Mathf.Max(humidity, snapCondensation);
            snowAhead = Mathf.Clamp01(snap.Snow01);
            rainAhead = snap.Precipitation01 * (1f - snowAhead);
            lightThrough = Mathf.Clamp01(snap.DirectLightTransmission01) * Mathf.Clamp01(1f - snap.CloudShade01 * .85f);
        }
        else if (level != null)
        {
            lightThrough = Mathf.Clamp01(1f - level.GetCloudOcclusion(eyeLocal));
        }
        // sky.Rain01 is total precipitation, so mask it by the same snow fraction when the environment sample is valid.
        if (haveSky) rainAhead = Mathf.Max(rainAhead, sky.Rain01 * (1f - snowAhead));

        cloudHumidityCarry = CockpitAtmosphereMath.StepCloudHumidityCarry(cloudHumidityCarry, snapCloudDensity, dt);
        float vapourHumidity = CockpitAtmosphereMath.InCloudVapourHumidity(humidity, snapCondensation, snapCloudDensity, cloudHumidityCarry);

        float night = LightPoints.NightLevel();
        float imc = haveSky ? LightPoints.ImcGlow(sky.Cover, rainAhead) : 0f;
        float fieldLight = Mathf.Max(night, imc);
        if (RadioAftermath.Active) night = fieldLight = 0f;
        float dim = haveSky ? LightPoints.CloudDim(at.y, sky.CloudTop, sky.Cover) : 1f;
        LightPoints.Night(fieldLight * dim, imc);

        bool air = !WeatherState.Airless;

        contrailsOwning = vp.ContrailsEnabled && air;
        vapourOwning = vp.VapourEnabled && air;

        flares.Tick(light, dt, now, level);
        engines.Tick(dt, now);
        contrails.Tick(eye, contrailsOwning, humidity, now, level);
        surfaceWake.Tick(eyeLocal, vp.DustWakeEnabled, rainAhead, snowAhead, haveSky || haveEnv, light, dt);
        airfield.Tick(eyeGlobal, vp.AirfieldLightsEnabled, fieldLight, now);
        city.Tick(eyeGlobal, vp.CityLightsEnabled, night);

        vapour.Tick(eye, vapourOwning, vapourHumidity, light, dt, now, level);
        optics.Tick(eye, vp.SkyOpticsEnabled && air, haveSky, sky, rainAhead, at.y, lightThrough, dt, level);
        boom.Tick(eyeLocal, missileBoomCached, hostObject != null ? hostObject.transform : null);
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fxCracks"] = crack != null ? crack.Played : 0;
        state["fxFlares"] = flares.ActiveFlares;
        state["fxFlareLights"] = flares.ActiveLights;
        state["fxFlareSmoke"] = flares.SmokeParticles;
        state["fxFlareSparks"] = flares.SparkParticles;
        state["fxEnginePlumes"] = engines.ActivePlumes;
        state["fxEngineBounceLights"] = engines.ActiveBounceLights;
        state["fxCombatSparks"] = combatMinor.SparkParticles;
        state["fxCulledImpacts"] = combatMinor.CulledImpacts;
        state["fxContrails"] = contrails.Emitters;
        state["fxContrailNodes"] = contrails.Nodes;
        state["fxContrailVertices"] = contrails.Vertices;
        state["fxDust"] = surfaceWake.Particles;
        state["fxRunwaySurface"] = surfaceWake.Particles;
        state["fxAirfields"] = airfield.Fields;
        state["fxCityLights"] = city.Lights;
        state["fxVapour"] = vapour.Tracked;
        state["fxVapourCone"] = vapour.PeakCone;
        state["fxVapourTip"] = vapour.PeakTip;
        state["fxVapourVertices"] = vapour.Vertices;
        state["fxOptics"] = optics.Showing;
        state["fxMissileBooms"] = boom.Played;
        state["fxNuclearCloudHoles"] = nuclearBlasts.ActiveCount;
    }
}

/// <summary>
/// Blows a growing, then closing hole into the clouds round each of the game's nuclear explosions, by publishing clearance
/// spheres that the weather's sky reads.
/// </summary>
internal sealed class NuclearCloudBlasts
{
    private struct Entry
    {
        public int Id;
        public Vector3 Global;
        public float YieldKt;
        public float Started;
    }

    private readonly List<Entry> blasts = new List<Entry>(CloudClearance.MaxSpheres);
    private readonly List<CloudClearanceSphere> activeScratch = new List<CloudClearanceSphere>(CloudClearance.MaxSpheres);
    private int nextId = 1, lastCount, lastStamp = int.MinValue;
    private float nextPublish;

    internal int ActiveCount => blasts.Count;

    internal void Add(Vector3 globalPos, float yieldKt, float now)
    {
        if (yieldKt < NuclearBlastMath.MinYieldKt) return;
        for (int i = 0; i < blasts.Count; i++)
            if ((blasts[i].Global - globalPos).sqrMagnitude < 250f * 250f && Mathf.Abs(now - blasts[i].Started) < 2f)
                return;
        if (blasts.Count >= CloudClearance.MaxSpheres) blasts.RemoveAt(0);
        blasts.Add(new Entry { Id = nextId++, Global = globalPos, YieldKt = yieldKt, Started = now });
        nextPublish = 0f;
    }

    internal void Tick(float now)
    {
        if (blasts.Count == 0 && lastCount == 0) return;
        if (now < nextPublish) return;
        nextPublish = now + 0.1f;

        activeScratch.Clear();
        int gpuStamp = 29, cacheStamp = 29;
        for (int i = blasts.Count - 1; i >= 0; i--)
        {
            Entry e = blasts[i];
            float age = now - e.Started;
            if (!NuclearBlastMath.Evaluate(e.YieldKt, age, out float radius, out float strength, out float edge))
            {
                blasts.RemoveAt(i);
                continue;
            }
            activeScratch.Add(new CloudClearanceSphere(e.Global.x, e.Global.y, e.Global.z, radius, strength, edge));
            unchecked
            {
                gpuStamp = gpuStamp * 31 + e.Id;
                gpuStamp = gpuStamp * 31 + (int)(radius / 10f);
                gpuStamp = gpuStamp * 31 + (int)(strength * 100f);
                cacheStamp = cacheStamp * 31 + e.Id;
                cacheStamp = cacheStamp * 31 + (int)(radius / 500f);
                cacheStamp = cacheStamp * 31 + (int)(strength * 16f);
            }
        }
        int count = activeScratch.Count;
        if (count == 0) gpuStamp = cacheStamp = 0;
        if (count == lastCount && gpuStamp == lastStamp) return;
        CloudClearance.PublishChannel(CloudClearance.VanillaChannel, activeScratch, cacheStamp, gpuStamp);
        lastCount = count;
        lastStamp = gpuStamp;
    }

    internal void Reset()
    {
        blasts.Clear();
        lastCount = 0;
        lastStamp = int.MinValue;
        nextPublish = 0f;
        CloudClearance.PublishChannel(CloudClearance.VanillaChannel, Array.Empty<CloudClearanceSphere>(), 0, 0);
    }
}
