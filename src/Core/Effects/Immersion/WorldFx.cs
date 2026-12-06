using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

[DefaultExecutionOrder(25)]
internal sealed class WorldFx : MonoBehaviour, ISceneService, IClientEffect
{
    private ImmersionSettings settings;
    private NearMissCrack crack;
    private readonly Contrails contrails = new Contrails();
    private readonly DustWake dust = new DustWake();
    private readonly AirfieldLights airfield = new AirfieldLights();
    private readonly CityLights city = new CityLights();
    private readonly VegetationDressing vegetation = new VegetationDressing();
    private readonly WorldDetailDressing worldDetail = new WorldDetailDressing();
    private readonly Vapour vapour = new Vapour();
    private readonly SkyOptics optics = new SkyOptics();
    private readonly MissileBoom boom = new MissileBoom();
    private readonly ArApproach approach = new ArApproach();
    private bool active, muffle, crackOn, parked;

    internal static WorldFx Live { get; private set; }
    internal static bool CrackArmed => Live != null && Live.active && Live.crackOn;
    internal static bool MuffleArmed => Live != null && Live.active && Live.muffle;
    internal static bool ParkedArmed => Live != null && Live.active && Live.parked;

    internal NearMissCrack Crack => crack ??= new NearMissCrack(gameObject);
    public string EffectId => "world-fx";

    internal void Configure(ImmersionSettings value) => settings = value;

    internal void RecordDetailBlast(GlobalPosition position, float radius)
    {
        if (settings != null && settings.Enabled.Value) worldDetail.RecordBlast(position, radius);
    }

    private void Awake() => Live = this;

    public void ResetForScene()
    {
        contrails.Reset();
        dust.Reset();
        airfield.Reset();
        city.Reset();
        vegetation.Reset();
        worldDetail.Reset();
        vapour.Reset();
        optics.Reset();
        boom.Reset();
        approach.Reset();
        if (crack != null) crack.Reset();
        LightPoints.Release();
        muffle = crackOn = parked = false;
    }

    public void ReleaseFx()
    {
        ResetForScene();
        approach.Release();
        if (crack != null) { crack.Release(); crack = null; }
        active = false;
    }

    private void OnDestroy()
    {
        ReleaseFx();
        if (Live == this) Live = null;
    }

    private void Update()
    {
        if (GameManager.IsHeadless) return;
        active = settings != null && settings.Enabled.Value;
        if (!active) { ResetForScene(); return; }

        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        Camera eye = cams != null ? cams.mainCamera : null;
        if (eye == null || Datum.origin == null)
        {
            muffle = crackOn = parked = false;
            return;
        }
        Vector3 eyeLocal = eye.transform.position;
        Vector3 eyeGlobal = eyeLocal.ToGlobalPosition().AsVector3();
        muffle = settings.CockpitMuffleEnabled.Value;
        crackOn = settings.NearMissCrackEnabled.Value;
        parked = settings.ParkedAircraftEnabled.Value;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float ambient = level != null ? level.GetAmbientLight() : 1f;
        float light = Mathf.Clamp(ambient, .14f, 1f);
        float night = LightPoints.NightLevel();
        if (RadioAftermath.Active) night = 0f;
        LightPoints.Night(night);

        contrails.Tick(eyeLocal, settings.ContrailsEnabled.Value, light);
        dust.Tick(eyeLocal, settings.DustWakeEnabled.Value, light, Mathf.Min(Time.deltaTime, .05f));
        airfield.Tick(eyeGlobal, settings.AirfieldLightsEnabled.Value, night, Time.time);
        city.Tick(eyeGlobal, settings.CityLightsEnabled.Value, night);
        vegetation.Tick(eye, settings.ForestVariationEnabled.Value, settings.UnderbrushEnabled.Value);
        worldDetail.Tick(eye, settings.UnderbrushEnabled.Value);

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

        vapour.Tick(eyeLocal, settings.VapourEnabled.Value, humidity, light);
        optics.Tick(eye, settings.SkyOpticsEnabled.Value, haveSky, sky, rainAhead, at.y, Mathf.Min(Time.deltaTime, .05f));
        boom.Tick(eyeLocal, settings.MissileBoomEnabled.Value, transform);
        approach.Tick(eyeGlobal, CockpitImmersionService.IsCockpitActive && settings.AirfieldLightsEnabled.Value && settings.ArTunnelEnabled.Value,
            airfield, eye);
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fxCracks"] = crack != null ? crack.Played : 0;
        state["fxContrails"] = contrails.Emitters;
        state["fxDust"] = dust.Particles;
        state["fxAirfields"] = airfield.Fields;
        state["fxCityLights"] = city.Lights;
        state["fxForests"] = vegetation.StyledForests;
        state["fxGrass"] = vegetation.StyledGrass;
        state["fxDetailVisible"] = worldDetail.Visible;
        state["fxDetailDraws"] = worldDetail.DrawCalls;
        state["fxDetailCells"] = worldDetail.CachedCells;
        state["fxDetailDamage"] = worldDetail.DamageRecords;
        state["fxVapour"] = vapour.Tracked;
        state["fxVapourCone"] = vapour.PeakCone;
        state["fxVapourTip"] = vapour.PeakTip;
        state["fxOptics"] = optics.Showing;
        state["fxMissileBooms"] = boom.Played;
        state["fxArApproach"] = approach.Visible;
    }
}
