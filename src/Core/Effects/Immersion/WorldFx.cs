using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Runs the effects outside the cockpit on each player's machine: contrails, dust, vapour, runway smoke, airfield and city
/// lights, sky optics, near misses and sonic booms.
/// </summary>
internal sealed class WorldFx : ITickRunner, ISceneService, IClientEffect, IDisposable
{
    private readonly GameObject hostObject;
    private ImmersionSettings settings;
    private NearMissCrack crack;
    private readonly Contrails contrails = new Contrails();
    private readonly DustWake dust = new DustWake();
    private readonly RunwaySurfaceFx runway = new RunwaySurfaceFx();
    private readonly AirfieldLights airfield = new AirfieldLights();
    private readonly CityLights city = new CityLights();
    private readonly Vapour vapour = new Vapour();
    private readonly SkyOptics optics = new SkyOptics();
    private readonly MissileBoom boom = new MissileBoom();
    private readonly NuclearCloudBlasts nuclearBlasts = new NuclearCloudBlasts();
    private bool active, wasActive, muffle, crackOn, parked;
    private bool enabledCached;
    private float cachedLight = 1f;

    internal static WorldFx Live { get; private set; }
    internal static bool CrackArmed => Live != null && Live.active && Live.crackOn;
    internal static bool MuffleArmed => Live != null && Live.active && Live.muffle;
    internal static bool ParkedArmed => Live != null && Live.active && Live.parked;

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
    }

    private void OnEnabledChanged(object sender, EventArgs e) =>
        enabledCached = settings != null && settings.Enabled.Value;

    internal static void OnNuclearBlast(Vector3 globalPos, float yieldKt)
    {
        if (Live != null) Live.nuclearBlasts.Add(globalPos, yieldKt, Time.time);
    }

    internal static void OnTouchdown(Aircraft aircraft, float sinkMps)
    {
        if (Live != null && Live.active && Live.settings != null &&
            Live.settings.DustWakeEnabled.Value && !ForeignMods.WorldFxYielded)
            Live.runway.Touchdown(aircraft, sinkMps, Live.cachedLight);
    }

    public void ResetForScene()
    {
        contrails.Reset();
        dust.Reset();
        runway.Reset();
        airfield.Reset();
        city.Reset();
        vapour.Reset();
        optics.Reset();
        boom.Reset();
        nuclearBlasts.Reset();
        if (crack != null) crack.Reset();
        LightPoints.Release();
        muffle = crackOn = parked = wasActive = false;
    }

    public void ReleaseFx()
    {
        ResetForScene();
        contrails.ReleaseResources();
        vapour.ReleaseResources();
        boom.Release();
        if (crack != null) { crack.Release(); crack = null; }
        active = false;
    }

    public void Dispose()
    {
        if (settings != null) settings.Enabled.SettingChanged -= OnEnabledChanged;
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
            muffle = crackOn = parked = false;
            return;
        }
        Vector3 eyeLocal = eye.transform.position;
        Vector3 eyeGlobal = eyeLocal.ToGlobalPosition().AsVector3();
        muffle = settings.CockpitMuffleEnabled.Value && !ForeignMods.MuffleYielded;
        crackOn = settings.NearMissCrackEnabled.Value && !ForeignMods.WorldFxYielded;
        parked = settings.ParkedAircraftEnabled.Value;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float ambient = level != null ? level.GetAmbientLight() : 1f;
        float light = Mathf.Clamp(ambient, .14f, 1f);
        cachedLight = light;

        float rainAhead = 0f, humidity = .15f, snowAhead = 0f, lightThrough = 1f;
        WeatherViewSample sky = default;
        bool haveSky = false, haveEnv = false;
        GlobalPosition at = eyeLocal.ToGlobalPosition();
        if (WeatherState.TrySample(at.x, at.z, out sky))
        {
            haveSky = true;
            humidity = Mathf.Clamp01(sky.Cover * .9f + sky.Rain01);
        }
        if (WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot snap) && snap.ValidWeather)
        {
            haveEnv = true;
            humidity = Mathf.Max(humidity, snap.Condensation01);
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

        float night = LightPoints.NightLevel();
        float imc = haveSky ? LightPoints.ImcGlow(sky.Cover, rainAhead) : 0f;
        float fieldLight = Mathf.Max(night, imc);
        if (RadioAftermath.Active) night = fieldLight = 0f;
        float dim = haveSky ? LightPoints.CloudDim(at.y, sky.CloudTop, sky.Cover) : 1f;
        LightPoints.Night(fieldLight * dim);

        float dt = Mathf.Min(Time.deltaTime, .05f);
        bool worldFxOwned = !ForeignMods.WorldFxYielded;
        contrails.Tick(eye, settings.ContrailsEnabled.Value && worldFxOwned, humidity, Time.time, level);
        dust.Tick(eyeLocal, settings.DustWakeEnabled.Value && worldFxOwned, light, snowAhead, dt);
        runway.Tick(eyeLocal, settings.DustWakeEnabled.Value && worldFxOwned, rainAhead, snowAhead, haveSky || haveEnv, light, dt);
        bool airfieldOn = settings.AirfieldLightsEnabled.Value && !ForeignMods.AirfieldYielded;
        airfield.Tick(eyeGlobal, airfieldOn, fieldLight, Time.time);
        city.Tick(eyeGlobal, settings.CityLightsEnabled.Value, night);

        vapour.Tick(eye, settings.VapourEnabled.Value, humidity, light, dt, Time.time, level);
        optics.Tick(eye, settings.SkyOpticsEnabled.Value, haveSky, sky, rainAhead, at.y, lightThrough, dt, level);
        boom.Tick(eyeLocal, settings.MissileBoomEnabled.Value && !ForeignMods.MissileBoomYielded, hostObject != null ? hostObject.transform : null);
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fxCracks"] = crack != null ? crack.Played : 0;
        state["fxContrails"] = contrails.Emitters;
        state["fxContrailNodes"] = contrails.Nodes;
        state["fxContrailVertices"] = contrails.Vertices;
        state["fxDust"] = dust.Particles;
        state["fxRunwaySurface"] = runway.Particles;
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
