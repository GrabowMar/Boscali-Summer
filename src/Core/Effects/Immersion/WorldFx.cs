using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

[DefaultExecutionOrder(25)]
internal sealed class WorldFx : MonoBehaviour, ISceneService, IClientEffect
{
    private ImmersionSettings settings;
    private NearMissCrack crack;
    private readonly Contrails contrails = new Contrails();
    private readonly DustWake dust = new DustWake();
    private readonly RunwaySurfaceFx runway = new RunwaySurfaceFx();
    private readonly AirfieldLights airfield = new AirfieldLights();
    private readonly CityLights city = new CityLights();
    private readonly VegetationDressing vegetation = new VegetationDressing();
    private readonly Vapour vapour = new Vapour();
    private readonly SkyOptics optics = new SkyOptics();
    private readonly MissileBoom boom = new MissileBoom();
    private readonly ArApproach approach = new ArApproach();
    private readonly NuclearCloudBlasts nuclearBlasts = new NuclearCloudBlasts();
    private bool active, wasActive, muffle, crackOn, parked;
    private bool enabledCached;
    private float cachedLight = 1f;

    internal static WorldFx Live { get; private set; }
    internal static bool CrackArmed => Live != null && Live.active && Live.crackOn;
    internal static bool MuffleArmed => Live != null && Live.active && Live.muffle;
    internal static bool ParkedArmed => Live != null && Live.active && Live.parked;

    internal NearMissCrack Crack => crack ??= new NearMissCrack(gameObject);
    public string EffectId => "world-fx";

    internal void Configure(ImmersionSettings value)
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

    private void Awake() => Live = this;

    public void ResetForScene()
    {
        contrails.Reset();
        dust.Reset();
        runway.Reset();
        airfield.Reset();
        city.Reset();
        vegetation.Reset();
        vapour.Reset();
        optics.Reset();
        boom.Reset();
        approach.Reset();
        nuclearBlasts.Reset();
        if (crack != null) crack.Reset();
        LightPoints.Release();
        muffle = crackOn = parked = wasActive = false;
    }

    public void ReleaseFx()
    {
        ResetForScene();
        approach.Release();
        boom.Release();
        if (crack != null) { crack.Release(); crack = null; }
        active = false;
    }

    private void OnDestroy()
    {
        if (settings != null) settings.Enabled.SettingChanged -= OnEnabledChanged;
        ReleaseFx();
        if (Live == this) Live = null;
    }

    private void Update()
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

        float rainAhead = 0f, humidity = .4f;
        WeatherViewSample sky = default;
        bool haveSky = false;
        GlobalPosition at = eyeLocal.ToGlobalPosition();
        if (WeatherState.TrySample(at.x, at.z, out sky))
        {
            haveSky = true;
            humidity = Mathf.Max(.2f, sky.Cover * .9f + sky.Rain01);
        }
        if (WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot snap) && snap.ValidWeather)
        {
            humidity = Mathf.Max(humidity, snap.Condensation01);
            rainAhead = snap.Precipitation01;
        }
        if (haveSky) rainAhead = Mathf.Max(rainAhead, sky.Rain01);

        float night = LightPoints.NightLevel();
        float imc = haveSky ? LightPoints.ImcGlow(sky.Cover, rainAhead) : 0f;
        float fieldLight = Mathf.Max(night, imc);
        if (RadioAftermath.Active) night = fieldLight = 0f;
        float dim = haveSky ? LightPoints.CloudDim(at.y, sky.CloudTop, sky.Cover) : 1f;
        LightPoints.Night(fieldLight * dim);

        float dt = Mathf.Min(Time.deltaTime, .05f);
        bool worldFxOwned = !ForeignMods.WorldFxYielded;
        contrails.Tick(eyeLocal, settings.ContrailsEnabled.Value && worldFxOwned, light);
        dust.Tick(eyeLocal, settings.DustWakeEnabled.Value && worldFxOwned, light, dt);
        runway.Tick(eyeLocal, settings.DustWakeEnabled.Value && worldFxOwned, rainAhead, light, dt);
        bool airfieldOn = settings.AirfieldLightsEnabled.Value && !ForeignMods.AirfieldYielded;
        airfield.Tick(eyeGlobal, airfieldOn, fieldLight, Time.time);
        city.Tick(eyeGlobal, settings.CityLightsEnabled.Value, night);
        vegetation.Tick(eye, settings.ForestVariationEnabled.Value, settings.UnderbrushEnabled.Value);

        vapour.Tick(eyeLocal, settings.VapourEnabled.Value, humidity, light);
        optics.Tick(eye, settings.SkyOpticsEnabled.Value, haveSky, sky, rainAhead, at.y, dt);
        boom.Tick(eyeLocal, settings.MissileBoomEnabled.Value && !ForeignMods.MissileBoomYielded, transform);
        approach.Tick(eyeGlobal, CockpitImmersionService.IsCockpitActive && airfieldOn && settings.ArTunnelEnabled.Value,
            airfield, eye);
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fxCracks"] = crack != null ? crack.Played : 0;
        state["fxContrails"] = contrails.Emitters;
        state["fxDust"] = dust.Particles;
        state["fxRunwaySurface"] = runway.Particles;
        state["fxAirfields"] = airfield.Fields;
        state["fxCityLights"] = city.Lights;
        state["fxForests"] = vegetation.StyledForests;
        state["fxGrass"] = vegetation.StyledGrass;
        state["fxVapour"] = vapour.Tracked;
        state["fxVapourCone"] = vapour.PeakCone;
        state["fxVapourTip"] = vapour.PeakTip;
        state["fxOptics"] = optics.Showing;
        state["fxMissileBooms"] = boom.Played;
        state["fxArApproach"] = approach.Visible;
        state["fxNuclearCloudHoles"] = nuclearBlasts.ActiveCount;
    }
}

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
        CloudClearance.PublishChannel(CloudClearance.VanillaChannel, count == 0 ? Array.Empty<CloudClearanceSphere>() : activeScratch.ToArray(), cacheStamp, gpuStamp);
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
