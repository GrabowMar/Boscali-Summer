using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Visuals;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// The part of the weather manager that runs each late frame on the local machine: clouds, rain, haze, canopy drops,
/// lightning, shelter from rain and shake in cloud.
/// </summary>
internal sealed partial class WeatherManager
{
    private static readonly int CloudHazeId = Shader.PropertyToID("_CloudHaze");

#if !PUBLIC_RELEASE
    // Let the performance scenario measure an identical frame without the cloud pass.
    internal bool SuppressCloudsForProbe { get; set; }
#endif

    private void LateUpdate()
    {
        // The mod's clouds are the only clouds: 0.35's volumetric clouds and morning fog stay off while the mod's weather runs,
        // and the player's own graphics setting comes back when it doesn't. Local only, and a no-op when unchanged.
        if (LevelInfo.i != null) LevelInfo.i.SetCloudRenderingMode(VanillaCloudsWanted());
        bool hasMissionClock = MissionTimeSource.TryNow(out float weatherTime);
        bool liveWeather = !Application.isBatchMode && LevelInfo.i != null && Running && hasMissionClock;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera view = cameras != null ? cameras.mainCamera : null;
        Camera renderView = WorldEffectCamera.Main;
        if (liveWeather && view != null && Field != null)
        {
            GlobalPosition position = view.transform.GlobalPosition();
            fieldPosition = new Vector2(position.x, position.z);

            if (Time.unscaledTime >= nextLocalSample)
            {
                nextLocalSample = Time.unscaledTime + 1f / 15f;
                localWeather = Field.Sample(position.x, position.z);
                localRainIntensity = Mathf.Clamp01(localWeather.RainRate / 20f);
            }
        }
        float atmosHaze = liveWeather ? settings.AtmosphericHaze.Value : 0f;
        Shader.SetGlobalFloat(CloudHazeId, atmosHaze);

        if (liveWeather) { UpdateRainSystems(weatherTime); sunDisc.Tick(LevelInfo.i, renderView, viewTransmission); }
        else { environmentSnapshot = default; WeatherState.StormFlash = Vector4.zero; TeardownRainSystems(); atmosphere.Restore(); HighAltitudeSky.Clear(); sunDisc.Release(); }
        if (!Application.isBatchMode && IsEnabled) heatHaze.Update(Time.unscaledTime);
        else heatHaze.Restore();
        sunShafts.Tick(LevelInfo.i, renderView, liveWeather && settings.SunShaftsEnabled.Value, viewTransmission, atmosHaze);
        bool wantClouds = liveWeather;
#if !PUBLIC_RELEASE
        wantClouds &= !SuppressCloudsForProbe;
#endif
        if (wantClouds)
        {
            float cloudFlash = lightning.FlashNow;
            Vector4 cloudFlashA = lightning.FlashA, cloudFlashB = lightning.FlashB;
            if (!settings.ReducedFlashes.Value && WeatherState.TryGetNuclearFlash(Time.time, out Vector4 nukeFlash))
            {
                if (nukeFlash.w > cloudFlashA.w) { cloudFlashB = cloudFlashA; cloudFlashA = nukeFlash; }
                else if (nukeFlash.w > cloudFlashB.w) cloudFlashB = nukeFlash;
                cloudFlash = Mathf.Max(cloudFlash, nukeFlash.w);
            }
            flightClouds ??= new WeatherVolumeDressing(logger);
            flightClouds.Update(LevelInfo.i, Field, renderView,
                weatherTime, settings.CloudHalfResolution.Value,
                settings.CloudTemporalUpdate.Value, settings.CloudSteps.Value, settings.CloudFarSteps.Value,
                cloudFlash, cloudFlashA, cloudFlashB,
                RainVisualsEnabled && (!forcedRainIntensity.HasValue || forcedRainIntensity.Value > .001f), settings.CloudFuzz.Value);
            if (flightClouds.Active)
            {
                if (clouds.Applied) clouds.Restore();
                clouds.SetNativeHidden(LevelInfo.i, true);
            }
            else
            {
                clouds.SetNativeHidden(null, false);
                clouds.Apply(LevelInfo.i, localWeather.CoreDepth);
            }
        }
        else
        {
            flightClouds?.Restore();
            clouds.Restore();
            HighAltitudeSky.Clear();
        }
        float skyHeight = renderView != null ? renderView.transform.position.GlobalY() : 0f;
        float skyHaze = OvercastLook.SkyHaze(localWeather.VisibilityKm, atmosHaze, skyHeight);
        skyAtmosphere.Tick(LevelInfo.i, renderView, WeatherState.Airless || (wantClouds && flightClouds != null && flightClouds.Active),
            skyHaze, atmosphere.LastNightLight, cloudShade, Mathf.Max(cloudShade, localRainIntensity), flightClouds != null && flightClouds.HalfResolution);

        LevelInfo terrainLevel = LevelInfo.i;
        float groundRain = EffectiveRainIntensity();
        if (liveWeather && settings.TerrainSnowEnabled.Value && Field != null)
            terrainRain.Update(terrainLevel.LoadedMapSettings != null ? terrainLevel.LoadedMapSettings.transform : null,
                groundRain, localWeather.Temperature, seaAltitudeM - heightAboveGround, Time.deltaTime);
        else terrainRain.Reset();
        bool mapped = Field != null && flightClouds != null;
        rainScreen.TickGround(renderView, liveWeather && settings.TerrainRainEnabled.Value && skyHeight > 0f, new RainScreen.GroundInput
        {
            Rain = groundRain,
            Forced = forcedRainIntensity,
            MissionTime = weatherTime,
            // As before, a map without a climate of its own never freezes.
            FreezingLevel = WeatherClimate.Local != null && Field != null ? AtmosphericSurfaceMath.SnowLine(localWeather.Temperature) : 20000f,
            Exposure = rainExposure,
            Sunlight = viewTransmission,
            Profiles = mapped ? flightClouds.NearWeatherProfiles : null,
            MapSpan = mapped ? flightClouds.NearMapSpan : 0f,
            SunDirection = sunDirection,
            SunColor = terrainSunColor,
            Horizon = RenderSettings.fogColor * Mathf.Clamp(lightLevel, 0.15f, 1f),
            Followed = cameras != null ? cameras.followingUnit as Aircraft : null,
        });
        if (!liveWeather) atmosphere.Restore();
        PublishEnvironment(cameras, view, weatherTime, liveWeather);
    }

    private void PublishEnvironment(CameraStateManager cameras, Camera camera, float missionTime, bool active)
    {
        if (!active || camera == null || cameras == null || Field == null)
        {
            environmentSnapshot = default;
            publishedMissionTime = -1f;
            return;
        }

        if (publishedMissionTime >= 0f && (missionTime < publishedMissionTime ||
            missionTime - publishedMissionTime > 2.5f))
            environmentGeneration = environmentGeneration == int.MaxValue ? 1 : environmentGeneration + 1;
        publishedMissionTime = missionTime;
        Aircraft followed = cameras.followingUnit as Aircraft;
        environmentSnapshot = new FlightEnvironmentSnapshot(Time.frameCount, environmentGeneration,
            followed != null ? followed.GetInstanceID() : 0, camera.GetInstanceID(), missionTime,
            cameras.currentState == cameras.cockpitState, true, viewPrecipitation, viewDensity,
            viewCondensation, rainExposure, viewTemperature, viewDewpoint,
            currentWind,
            Mathf.Max(0f, localWeather.Gust), Mathf.Clamp01(localWeather.Turbulence),
            viewTransmission, cloudShade, viewSnow);
    }

    private void UpdateRainSystems(float missionTime)
    {
        float rainIntensity;

        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera currentCam = cameras != null ? cameras.mainCamera : null;
        if (currentCam == null) { TeardownRainSystems(); return; }
        bool isCockpit = cameras.currentState == cameras.cockpitState;
        GlobalPosition cloudPosition = currentCam.transform.GlobalPosition();
        viewDensity = flightClouds != null && flightClouds.Active
            ? flightClouds.ViewDensity
            : clouds.InCloud(LevelInfo.i) ? 0.5f : 0f;
        viewTransmission = flightClouds != null && flightClouds.Active
            ? flightClouds.ViewSunlight
            : Mathf.Clamp01(1f - LevelInfo.i.GetCloudOcclusion(currentCam.transform.position));
        WeatherPoint airPoint = localWeather;
        if (Field == null)
        {
            airPoint.RainRate = WeatherForecast.RainIntensityFromConditions(currentConditions) * 20f;
            airPoint.CloudBase = currentCloudHeight;
            airPoint.CloudTop = currentCloudHeight + 1500f;
            airPoint.RainBase = airPoint.CloudBase;
            airPoint.RainTop = airPoint.CloudTop;
            airPoint.Temperature = 15f;
            airPoint.Dewpoint = 6f;
        }

        float shadeTarget = Field != null ? OvercastLook.Shade(localWeather.SkyCover, cloudPosition.y, localWeather.NativeDeckTop) : 0f;
        cloudShade = Mathf.MoveTowards(cloudShade, shadeTarget, Time.deltaTime * 0.1f);
        bool underwaterView = currentCam.transform.position.y < Datum.LocalSeaY;
        bool hazeEnabled = settings == null || settings.RainAtmosphereEnabled.Value;
        FlightWeatherAirMass airMass = FlightWeatherAirMass.Evaluate(airPoint,
            cloudPosition.y, viewDensity, forcedRainIntensity);
        viewTemperature = airPoint.Temperature - Mathf.Max(0f, cloudPosition.y) * 0.0065f;
        viewDewpoint = Mathf.Min(viewTemperature, airPoint.Dewpoint - Mathf.Max(0f, cloudPosition.y) * 0.002f);

        float snow = WeatherClimate.SnowNow(viewTemperature);
        viewSnow = snow;
        rainIntensity = airMass.Rain;
        if (!forcedRainIntensity.HasValue && rainIntensity > 0.001f)
        {
            CloudClearanceSphere[] blasts = CloudClearance.Current;
            if (blasts.Length > 0)
                rainIntensity *= CloudClearance.Keep(blasts, cloudPosition.x, Mathf.Max(cloudPosition.y, airPoint.CloudBase + 200f), cloudPosition.z);
        }
        rainIntensity = Mathf.Clamp01(rainIntensity * RainVisualMath.GustFactor(missionTime, missionSeed));
        float incomingRain = rainIntensity;
        cloudMoisture = Mathf.MoveTowards(cloudMoisture, airMass.CloudMoisture, Time.deltaTime * 0.65f);
        float visualIntensity = RainVisualsEnabled ? rainIntensity : 0f;

        Aircraft localAircraft = cameras.followingUnit as Aircraft;
        if (localAircraft == null && (!GameManager.GetLocalAircraft(out localAircraft) || localAircraft == null))
        {
            if (GameManager.GetLocalPlayer<NuclearOption.Networking.Player>(out var localPlayer) && localPlayer != null)
                localAircraft = localPlayer.Aircraft;
        }

        if (localAircraft == null && isCockpit && cameras.followingUnit is Aircraft followed && !followed.disabled)
            localAircraft = followed;

        Transform cockpitRoot = localAircraft != null && localAircraft.cockpit != null
            ? localAircraft.cockpit.transform : null;
        Camera glassCamera = cameras.cockpitCamRender != null && cameras.cockpitCamRender.enabled
            ? cameras.cockpitCamRender : currentCam;

        Vector3 airVel = localAircraft != null && localAircraft.rb != null ? localAircraft.rb.linearVelocity : Vector3.zero;
        float ias = localAircraft != null ? localAircraft.speed : airVel.magnitude;

        if (Time.unscaledTime >= nextShelterCheck)
        {
            nextShelterCheck = Time.unscaledTime + 0.25f;
            int hits = Physics.RaycastNonAlloc(currentCam.transform.position, Vector3.up, shelterHits,
                130f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            sheltered = HasShelter(shelterHits, hits, localAircraft != null ? localAircraft.transform : null, cockpitRoot);
            seaAltitudeM = currentCam.transform.position.y - Datum.LocalSeaY;
            heightAboveGround = Mathf.Max(0f, seaAltitudeM);
            bool hasGround = Physics.Raycast(currentCam.transform.position, Vector3.down, out RaycastHit groundHit,
                8000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            if (hasGround)
                heightAboveGround = Mathf.Min(heightAboveGround, groundHit.distance);

            LevelInfo currentLevel = LevelInfo.i;
            bool mapHasOcean = currentLevel != null && currentLevel.ocean != null && currentLevel.ocean.gameObject.activeInHierarchy;
            overWater = mapHasOcean && (!hasGround || groundHit.point.y <= Datum.LocalSeaY + 1.5f || cameras.followingUnit is Ship);
        }
        rainExposure = Mathf.MoveTowards(rainExposure, sheltered ? 0f : 1f, Time.deltaTime * 2f);

        bool inCloud = wasInCloud ? viewDensity > 0.03f : viewDensity > 0.06f;
        if (inCloud != wasInCloud && isCockpit && localAircraft != null && ias > 60f)
        {
            cloudPunch = Mathf.Clamp01(ias / 200f) * (inCloud ? 1f : 0.75f);
            cameras.cockpitState.AddShake(cloudPunch * 0.44f, cloudPunch * 0.31f);
        }
        wasInCloud = inCloud;
        cloudPunch = Mathf.MoveTowards(cloudPunch, 0f, Time.deltaTime * 1.2f);
        if (isCockpit && localAircraft != null && Time.deltaTime > 0f)
        {
            float jolt = Mathf.PerlinNoise(missionTime * 1.6f, 0.37f);
            float bump = 0.4f + 1.9f * jolt * jolt;
            float buffet = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.5f, viewDensity)) *
                Mathf.Clamp01(ias / 200f) * 0.8f * RainVisualMath.CloudRoughness(
                    Mathf.Max(localWeather.ClusterCover, localWeather.CellCover), localWeather.CoreDepth,
                    localWeather.Turbulence) * bump;
            if (buffet > 0.005f)
                cameras.cockpitState.AddShake(buffet * 5f * Time.deltaTime, buffet * 0.8f * 4f * Time.deltaTime);
        }
        rainIntensity *= rainExposure;
        visualIntensity *= rainExposure;
        viewPrecipitation = rainIntensity;
        viewCondensation = cloudMoisture * rainExposure;

        float liquidRain = rainIntensity * (1f - snow);
        float glassMoisture = Mathf.Max(liquidRain, viewCondensation);

        float viewHeight = currentCam.transform.position.GlobalY();
        float atmosHaze = settings != null ? settings.AtmosphericHaze.Value : 0f;
        if (hazeEnabled)
            atmosphere.Apply(RainVisualsEnabled
                ? rainIntensity : 0f, underwaterView, cloudShade, LevelInfo.i != null ? LevelInfo.i.sun : null,
                LevelInfo.i != null && LevelInfo.i.moon != null ? LevelInfo.i.moon.intensity : 0f,
                DarkNightsEnabled, viewHeight, WeatherClimate.Local != null ? WeatherClimate.Local.hazeScale : 1f, atmosHaze, snow);
        else atmosphere.Restore();

        HighAltitudeSky.Publish(viewHeight);
        UpdateLighting();

        bool nuclear = NuclearAftermath.Active;
        bool skyPhenomena = settings.SkyPhenomenaEnabled.Value && !nuclear;
        lightning.Phenomena = skyPhenomena ? phenomena : null;
        if (skyPhenomena)
        {
            uint skySeed = unchecked((uint)missionSeed);
            float auroraNight = WeatherMath.Hash01(skySeed, 77, 1) < 0.2f ? 0.4f + 0.45f * WeatherMath.Hash01(skySeed, 78, 1) : 0f;
            float sunUp = LevelInfo.i != null && LevelInfo.i.sun != null ? -LevelInfo.i.sun.transform.forward.y : 1f;
            Light nightMoon = LevelInfo.i != null ? LevelInfo.i.moon : null;
            float moonlight = nightMoon != null && nightMoon.isActiveAndEnabled && -nightMoon.transform.forward.y > 0f ? nightMoon.intensity : 0f;
            phenomena.Tick(currentCam, sunUp, Mathf.Clamp01(1f - localWeather.SkyCover), auroraNight, skySeed, missionTime, moonlight);
        }
        else phenomena.Reset();

        bool bolts = settings.LightningEnabled.Value && !nuclear;
        bool thunder = settings.RainAudioEnabled.Value && !nuclear;

        if (nuclear)
        {
            if (!lightningSuspended)
            {
                lightning.Suspend();
                lightningSuspended = true;
            }
        }
        else if ((bolts || thunder) && WeatherClimate.Storms(WeatherClimate.Id(WeatherClimate.Local)))
        {
            lightningSuspended = false;
            lightning.Tick(Field, missionTime, cloudPosition, currentCam,
                settings.ReducedFlashes.Value || !bolts, thunder, isCockpit);
        }
        else
        {
            lightningSuspended = false;
            lightning.Reset();
        }
        WeatherState.StormFlash = !settings.ReducedFlashes.Value && bolts ? lightning.FlashA : Vector4.zero;

        float cloudMist = RainVisualsEnabled ? cloudMoisture * rainExposure : 0f;
        float horizontalWindSpeed = new Vector2(currentWind.x, currentWind.z).magnitude;
        float gustSpeed = Mathf.Max(0f, localWeather.Gust);
        bool wantWeatherAudio = settings.RainAudioEnabled.Value && !underwaterView &&
            (incomingRain > 0.015f || (isCockpit && cloudMoisture > 0.02f) ||
             horizontalWindSpeed + gustSpeed * 0.65f > 3.2f ||
             (overWater && seaAltitudeM >= -1.5f && seaAltitudeM < 480f));
        bool wantSystems = visualIntensity > 0.02f || canopyWetness > 0.001f || cloudMist > 0.02f ||
            (RainVisualsEnabled && settings.CanopyRainEnabled.Value && glassMoisture > 0.001f) ||
            wantWeatherAudio;
        if (rainRoot == null && !wantSystems) return;
        if (rainRoot == null) EnsureRainSystems();

        int aircraftId = localAircraft != null ? localAircraft.gameObject.GetInstanceID() : 0;
        if (aircraftId != canopyAircraftId)
        {
            canopyAircraftId = aircraftId;
            canopySurfaces = null;
            canopyWetness = 0f;
            CanopyGlassResolver.ResetForScene();
            canopyShader.Detach();
            canopyShaderLogged = false;
        }

        if (isCockpit && localAircraft != null)
            canopySurfaces = CanopyGlassResolver.Resolve(cockpitRoot, glassCamera.transform.position, glassCamera.cullingMask);
        bool hasGlass = canopySurfaces != null && canopySurfaces.Count > 0;
        bool canopyEnabled = settings != null && RainVisualsEnabled && settings.CanopyRainEnabled.Value;
        bool shaderRequested = canopyEnabled && settings.CanopyShaderEnabled.Value && hasGlass;
        canopyWetness = canopyEnabled && hasGlass
            ? CanopyShaderParams.Wetness(canopyWetness, glassMoisture, ias / 250f, Time.deltaTime) : 0f;

        if (rainEmitter != null)
        {
            rainEmitter.SetTint(RenderSettings.fogColor);
            rainEmitter.UpdateRain(isCockpit ? airVel : Vector3.zero, currentWind, visualIntensity, currentCam,
                settings != null ? settings.RainDensity.Value : 1f, 1f, lightLevel, cloudMist, snow, rainScreen.VeilOn);
            Color fog = RenderSettings.fogColor;
            RainSkyMath.StreakColor(fog.r, fog.g, fog.b, lightLevel, out float r, out float g, out float b);
            rainScreen.TickVeil(WorldEffectCamera.Main, Mathf.Clamp01(visualIntensity * (1f - snow) * settings.RainDensity.Value), rainEmitter.Apparent, new Color(r, g, b));
        }

        if (rainSound != null)
        {
            float windRightDot = horizontalWindSpeed > 0.5f
                ? Vector3.Dot(new Vector3(currentWind.x, 0f, currentWind.z) / horizontalWindSpeed, currentCam.transform.right)
                : 0f;
            var ambienceInput = new WeatherAmbienceInput
            {
                Rain01 = incomingRain,
                CloudMoisture01 = Mathf.Max(cloudMoisture, cloudPunch),
                Snow01 = snow,
                WindSpeedMps = horizontalWindSpeed,
                GustMps = gustSpeed,
                Turbulence01 = Mathf.Clamp01(localWeather.Turbulence),
                WindRightDot = windRightDot,
                Cockpit = isCockpit,
                AirspeedMps = cameras.followingUnit is Aircraft ? ias : 0f,
                HeightAboveGroundM = heightAboveGround,
                SeaAltitudeM = seaAltitudeM,
                OverWater = overWater,
                Exposure01 = rainExposure,
                TimeSeconds = Time.unscaledTime,
            };
            rainSound.UpdateAudio(in ambienceInput, settings.RainAudioEnabled.Value && !underwaterView);
        }

        Vector3 glassAirflow = currentWind - airVel;
        float speedNorm = Mathf.Clamp01(glassAirflow.magnitude / 250f);
        bool canopyDry = canopyWetness <= 0.001f && canopyShader.SnowCover <= 0.001f;
        canopyDryTime = canopyDry ? canopyDryTime + Time.deltaTime : 0f;
        bool cockpitShader = isCockpit && shaderRequested;
        if (!shaderRequested || canopyDryTime > 5f) canopyShader.ClearWater();
        else if (cockpitShader)
            canopyShader.UpdateSim(canopySurfaces, liquidRain, speedNorm,
                glassAirflow, -(localAircraft.accel + Vector3.up), localAircraft.transform.up, Time.deltaTime, viewCondensation,
                CanopyShaderParams.Evaporation(viewTemperature, viewDewpoint));
        bool shaderDrawn = false;
        if (!shaderRequested) canopyShader.Detach();
        else if (cockpitShader)
            canopyShader.SetColdMoisture(viewTemperature, glassMoisture, Time.deltaTime, rainIntensity * snow);
        if (cockpitShader)
        {
            canopyShader.SetLighting(sunDirection, sunColor, RenderSettings.fogColor, sceneRefraction);
            canopyScene.Arm(glassCamera);
            canopyShader.SetScene(canopyScene.Ready(glassCamera) ? canopyScene.Texture : null);

            shaderDrawn = canopyShader.Draw(canopySurfaces, glassCamera,
                canopyDryTime <= 5f ? Mathf.Max(canopyWetness, 0.0011f) : canopyWetness, lightLevel);

            if (shaderDrawn && !canopyShaderLogged) LogCanopyShaderOnce("Canopy rain active on " + canopySurfaces.Count + " glass submeshes; native materials preserved.");
        }
        if (!shaderDrawn) canopyScene.Park();
        if (shaderDrawn && canopyDrawnFrames < int.MaxValue) canopyDrawnFrames++;
        if (canopyDrops != null)
            canopyDrops.UpdateDrops(hasGlass ? canopySurfaces[0] : default,
                isCockpit && !shaderDrawn ? canopyWetness : 0f);
    }

    internal static bool HasShelter(RaycastHit[] hits, int count, Transform aircraftRoot, Transform cockpitRoot)
    {
        for (int i = 0; i < count; i++)
        {
            Collider collider = hits[i].collider;
            if (collider == null || cockpitRoot != null && collider.transform.IsChildOf(cockpitRoot)) continue;
            Unit owner = AircraftParts.OwnerOf(collider);
            if (aircraftRoot == null || owner == null || owner.transform != aircraftRoot) return true;
        }
        return false;
    }
}
