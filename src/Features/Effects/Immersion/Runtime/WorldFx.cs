using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Immersion.Audio;
using BoscaliSummer.Features.Immersion.Configuration;
using BoscaliSummer.Features.Immersion.Visuals;

namespace BoscaliSummer.Features.Immersion.Runtime
{
    [DefaultExecutionOrder(9)]
    internal sealed class WorldFx : MonoBehaviour, ISceneService, IClientEffect
    {
        internal static WorldFx Live { get; private set; }
        internal static bool CrackArmed { get; private set; }
        internal static bool MuffleArmed { get; private set; }
        internal static bool ParkedArmed { get; private set; }

        private ImmersionSettings settings;
        private readonly Contrails contrails = new Contrails();
        private readonly DustWake dust = new DustWake();
        private readonly AirfieldLights airfield = new AirfieldLights();
        private readonly CityLights city = new CityLights();
        private readonly VegetationDressing vegetation = new VegetationDressing();
        private readonly WorldDetailDressing worldDetail = new WorldDetailDressing();
        private readonly Vapour vapour = new Vapour();
        private readonly MissileBoom boom = new MissileBoom();
        private readonly ArApproach tunnel = new ArApproach();
        private readonly SkyOptics optics = new SkyOptics();
        private NearMissCrack crack;
        private const float OpticsPeriod = .25f;
        private float opticsAge = OpticsPeriod, opticsRainAhead;
        private bool opticsSky;
        private WeatherViewSample opticsHere;

        internal NearMissCrack Crack => crack ??= new NearMissCrack(gameObject);

        internal void RecordDetailBlast(GlobalPosition position, float radius) => worldDetail.RecordBlast(position, radius);

        public void Configure(ImmersionSettings immersionSettings)
        {
            settings = immersionSettings;
            Live = this;
        }

        public string EffectId => "world-fx";

        private void Update()
        {
            bool on = settings != null && settings.Enabled.Value && !Application.isBatchMode;

            bool own = on && !ForeignMods.WorldFxYielded;
            CrackArmed = own && settings.NearMissCrackEnabled.Value;
            MuffleArmed = on && !ForeignMods.MuffleYielded && settings.CockpitMuffleEnabled.Value;
            ParkedArmed = on && settings.ParkedAircraftEnabled.Value;
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam == null) return;
            vegetation.Tick(cam.mainCamera, on && settings.ForestVariationEnabled.Value, on && settings.UnderbrushEnabled.Value);
            Vector3 eye = cam.transform.position;
            float dt = Time.deltaTime, light = Daylight();
            contrails.Tick(eye, own && settings.ContrailsEnabled.Value, light);
            dust.Tick(eye, own && settings.DustWakeEnabled.Value, light, dt);

            float night = LightPoints.NightLevel();
            LightPoints.Night(night);
            Vector3 global = eye.ToGlobalPosition().AsVector3();

            bool grid = !BoscaliSummer.Core.Contracts.RadioAftermath.Active;
            airfield.Tick(global, on && grid && settings.AirfieldLightsEnabled.Value && !ForeignMods.AirfieldYielded, night, Time.time);
            city.Tick(global, on && grid && settings.CityLightsEnabled.Value, night);
            tunnel.Tick(global, on && settings.ArTunnelEnabled.Value && ImmersionManager.IsCockpitActive, airfield, cam.mainCamera);
            vapour.Tick(eye, on && settings.VapourEnabled.Value, Humidity(), light);
            Optics(cam.mainCamera, global, on && settings.SkyOpticsEnabled.Value, dt);
            boom.Tick(eye, on && settings.MissileBoomEnabled.Value && !ForeignMods.MissileBoomYielded, transform);
        }

        private void LateUpdate()
        {
            bool on = settings != null && settings.Enabled.Value && !Application.isBatchMode;
            CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
            worldDetail.Tick(cameraState != null ? cameraState.mainCamera : null, on && settings.UnderbrushEnabled.Value);
        }

        private void Optics(Camera camera, Vector3 global, bool enabled, float dt)
        {
            opticsAge += dt;
            if (!enabled) { opticsSky = false; opticsAge = OpticsPeriod; }
            else if (opticsAge >= OpticsPeriod)
            {
                // Each TrySample is a full live-field sample; 4 Hz is plenty for slowly easing glyphs.
                opticsAge = 0f;
                opticsRainAhead = 0f;
                opticsSky = ModuleServices.TryGet(out IWeatherView view) && !(view is Object lost && lost == null) &&
                            view.TrySample(global.x, global.z, out opticsHere);
                if (opticsSky && RenderSettings.sun != null)
                {
                    Vector3 away = RenderSettings.sun.transform.forward;
                    away.y = 0f;
                    Vector3 at = global + away.normalized * 4000f;
                    // No rainbow in snowfall: only the liquid share counts.
                    if (view.TrySample(at.x, at.z, out WeatherViewSample far)) opticsRainAhead = far.Rain01 * (1f - Snow());
                }
            }
            optics.Tick(camera, enabled, opticsSky, opticsHere, opticsRainAhead, global.y, dt);
        }

        private static float Snow() =>
            ModuleServices.TryGet(out IFlightEnvironmentView view) && view.TryGet(out FlightEnvironmentSnapshot s) && s.ValidWeather
                ? Mathf.Clamp01(s.Snow01) : 0f;

        private static float Humidity()
        {
            if (!ModuleServices.TryGet(out IFlightEnvironmentView view) || !view.TryGet(out FlightEnvironmentSnapshot s) || !s.ValidWeather)
                return .4f;

            return Mathf.Max(Mathf.Clamp01(1f - (s.TemperatureC - s.DewpointC) / 15f), s.Condensation01);
        }

        internal static float Daylight()
        {
            Light sun = RenderSettings.sun;
            if (sun == null) return 1f;
            float elevation = Vector3.Dot(-sun.transform.forward, Vector3.up);
            return Mathf.Lerp(.25f, 1f, Mathf.Clamp01(elevation * 5f + .3f));
        }

        public void ResetForScene()
        {
            contrails.Reset();
            dust.Reset();
            crack?.Reset();
            airfield.Reset();
            city.Reset();
            vegetation.Reset();
            worldDetail.Reset();
            vapour.Reset();
            boom.Reset();
            tunnel.Reset();
            optics.Reset();
            opticsSky = false;
            opticsAge = OpticsPeriod;
        }

        public void ReleaseFx()
        {
            ResetForScene();
            crack?.Release();
            crack = null;
            LightPoints.Release();
            tunnel.Release();
        }

        public void DescribeFx(IDictionary<string, object> state)
        {
            state["contrailEmitters"] = contrails.Emitters;
            state["dustParticles"] = dust.Particles;
            state["cracks"] = crack != null ? crack.Played : 0;
            state["airfields"] = airfield.Fields;
            state["cityLights"] = city.Lights;
            state["styledForests"] = vegetation.StyledForests;
            state["styledGrass"] = vegetation.StyledGrass;
            state["worldDetailInstances"] = worldDetail.Visible;
            state["worldDetailDraws"] = worldDetail.DrawCalls;
            state["vapourTracked"] = vapour.Tracked;
            state["vapourCone"] = vapour.PeakCone;
            state["vapourTip"] = vapour.PeakTip;
            state["missileBooms"] = boom.Played;
            state["arTunnel"] = tunnel.Visible;
            state["skyOptics"] = optics.Showing;
            state["night"] = LightPoints.NightLevel();
            state["humidity"] = Humidity();
            CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
            Camera cam = cameraState != null ? cameraState.mainCamera : null;
            if (cam != null) state["cameraAltitude"] = cam.transform.position.GlobalY();
            if (GameManager.GetLocalAircraft(out Aircraft own) && own != null)
            {
                float sound = LevelInfo.GetSpeedOfSound(own.transform.position.GlobalY());
                state["ownMach"] = sound > 1f ? own.speed / sound : 0f;
                state["ownAltitude"] = own.transform.position.GlobalY();
                Pilot pilot = own.pilots != null && own.pilots.Length > 0 ? own.pilots[0] : null;
                state["ownG"] = pilot != null ? pilot.gForce + own.transform.up.y : 1f;
            }
        }

        private void OnDestroy()
        {
            ReleaseFx();
            if (Live == this) Live = null;
            CrackArmed = MuffleArmed = ParkedArmed = false;
        }
    }
}
