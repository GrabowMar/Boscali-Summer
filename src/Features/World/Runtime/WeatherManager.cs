using System;
using System.Collections.Generic;
using BepInEx.Logging;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Patches;
using BoscaliSummer.Features.World.Presentation;
using BoscaliSummer.Features.World.Visuals;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// The part of the weather manager that decides the weather: the host picks seed and sky and sends them, clients apply
/// them, and wind and cloud are written into the game.
/// </summary>
[DefaultExecutionOrder(100)]
internal sealed partial class WeatherManager : MonoBehaviour, ISceneService
{
    private WeatherSettings settings;
    private BepInEx.Configuration.ConfigFile subscribedConfig;
    private bool cachedEnabled, cachedWeatherModuleAllowed = true;
    private bool cachedRainVisuals, cachedDarkNights = true;
    private bool cachedOceanWaves, cachedTerrainRain, cachedTerrainSnow, cachedCanopyRain, cachedCanopyShader;
    private bool cachedSunShafts, cachedReducedFlashes, cachedCloudHalfRes, cachedCloudTemporal;
    private bool cachedRainAtmosphere = true, cachedSkyPhenomena, cachedLightning, cachedRainAudio;
    private float cachedAtmosHaze, cachedCloudSteps, cachedCloudFarSteps, cachedCloudFuzz, cachedRainDensity = 1f;
    private float cachedMinConditions = 0.05f, cachedMaxConditions = 0.88f, cachedWindVariability = 0.5f, cachedTurbulenceMultiplier = 1f;
    private KeyCode cachedConsoleKey = KeyCode.None;
    private bool cachedConsoleKeyRequiresCtrl;
    private bool RainVisualsEnabled => FxBus.Profile.RainVisualsEnabled;
    private float nextLocalSample;
    private bool DarkNightsEnabled => FxBus.Profile.DarkNightsEnabled;
    private ClimateProfile lastFieldClimate, lastNativeClimate;
    private WeatherNet network;
    private ManualLogSource logger;

    private LevelInfo capturedLevel;
    private UnityEngine.Object capturedMap;
    private float captureWaitSince = -1f;
    private bool captureWaitLogged;
    private readonly PendingSync<WeatherSyncMessage> pendingSync = new PendingSync<WeatherSyncMessage>();
    private float lastTapeTime = -1f;
    internal bool IsCaptured => baselineCaptured && fieldKey != null;

    private bool baselineCaptured;
    private float baselineConditions;
    private float baselineCloudHeight;
    private Vector3 baselineWindVelocity;
    private float baselineWindTurbulence;
    private float baselineWindSpeed;

    private float currentConditions;
    private float targetConditions;
    private float currentCloudHeight;
    private float targetCloudHeight;
    private Vector3 currentWind;
    private Vector3 targetWind;
    private float currentTurbulence;
    private float targetTurbulence;

    private bool ownNatives;
    private bool targetsReady;
    private bool settled;
    private float lastBroadcastTime;
    private float lastSkyboxUpdateTime;
    private int missionSeed = 1337;
    private readonly WeatherField field = new WeatherField(1024, 512);
    private readonly WeatherField forecastField = new WeatherField(256, 128);
    // Native targets sample up to 14 km from the camera; on the live field that would evict its storm/cumulus neighbourhoods each second.
    private readonly WeatherField nativeField = new WeatherField(128, 128);
    private const float NearSampleMetres = 5f;
    private const int PrewarmOcean = 1;
    private const int PrewarmTerrain = 2;
    private const int PrewarmCanopy = 4;
    private WeatherKey fieldKey;
    private float nextFieldUpdate;
    private bool fieldReady;
    private bool fieldUpdated;
    private float localRainIntensity;
    private WeatherPoint localWeather;
    private Vector2 fieldPosition;
    private Vector2 fieldSpan;

    private ForecastStep[] cachedForecast;
    private float lastForecastSampleTime = -999f;

    private GameObject rainRoot;
    private ProceduralRainEmitter rainEmitter;
    private RainSoundscape rainSound;
    private CanopyDropletEmitter canopyDrops;
    private readonly CanopyWaterController canopy = new CanopyWaterController();
    // Compat mirror fields kept in sync with CanopyWaterController for RenderGraphProbe.Canopy SimHook lock.
    private CanopyShaderDressing canopyShader;
    private IReadOnlyList<CanopySurface> canopySurfaces;
    private float canopyWetness;
    private int canopyDrawnFrames;
    private float cloudMoisture;
    private float cloudShade;
    private readonly TerrainRainDressing terrainRain = new TerrainRainDressing();
    private readonly RainScreen rainScreen = new RainScreen();
    private readonly RainAtmosphere atmosphere = new RainAtmosphere();
    private readonly AtmosphereSky skyAtmosphere = new AtmosphereSky();
    private readonly SunDisc sunDisc = new SunDisc();
    private readonly SunShaftsPass sunShafts = new SunShaftsPass();
    private readonly CloudDressing clouds = new CloudDressing();
    private WeatherVolumeDressing flightClouds;
    private readonly HeatDistortionSorting heatHaze = new HeatDistortionSorting();
    private readonly LightningDirector lightning = new LightningDirector();
    private readonly float[] oceanCoreX = new float[4], oceanCoreZ = new float[4], oceanCoreRing = new float[4], oceanCoreStrength = new float[4];
    private bool lightningSuspended;
    private readonly SkyPhenomena phenomena = new SkyPhenomena();
    private readonly TornadoVisuals tornado = new TornadoVisuals();
    private bool prewarmAttempted;
    private int prewarmMask;
    private readonly RaycastHit[] shelterHits = new RaycastHit[8];
    private float nextShelterCheck;
    private float rainExposure = 1f;
    private float cloudPunch;
    private bool wasInCloud;
    private float heightAboveGround;
    private float seaAltitudeM;
    private bool overWater;
    private bool sheltered;
    private LevelInfo lastCloudModeLevel;
    private int lastVanillaClouds = -1;
    private float lastCloudHaze = float.NaN;
    private FlightEnvironmentSnapshot environmentSnapshot;
    private int environmentGeneration = 1;
    private float viewDensity, viewPrecipitation, viewCondensation;
    private float viewTemperature = 15f, viewDewpoint = 6f, viewSnow;
    private float viewTransmission = 1f;
    private float publishedMissionTime = -1f;

    private bool isManualOverride;
    private MetOfficeWindow console;
    private float? forcedRainIntensity;
    private readonly HashSet<string> warned = new HashSet<string>();

    internal static WeatherManager Live { get; private set; }

    public bool TryGet(out FlightEnvironmentSnapshot snapshot)
    {
        snapshot = environmentSnapshot;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Aircraft followed = cameras != null ? cameras.followingUnit as Aircraft : null;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        return IsEnabled && !Application.isBatchMode && camera != null &&
            snapshot.MatchesView(Time.frameCount, followed != null ? followed.GetInstanceID() : 0,
                camera.GetInstanceID());
    }

    public float CurrentConditions => currentConditions;
    public float CurrentCloudHeight => currentCloudHeight;
    public Vector3 CurrentWindVelocity => currentWind;
    public float CurrentTurbulence => currentTurbulence;
    public RegimeSnapshot CurrentRegime => Field != null
        ? RegimeSnapshot.FromType(SkyMath.ClassOf(Field.RowAt(fieldPosition.x, fieldPosition.y)))
        : RegimeSnapshot.FromConditions(currentConditions);
    public bool IsManualOverride => isManualOverride;
    public float? ForcedRainIntensity => forcedRainIntensity;
    // The field object survives reloads. A paused scene can reuse only a sample built for its own key.
    internal WeatherField Field => fieldReady && field.IsBuilt && ReferenceEquals(field.Key, fieldKey) ? field : null;
    internal float LocalRainIntensity => EffectiveRainIntensity();
    internal WeatherPoint LocalWeather => localWeather;
    internal Vector2 FieldPosition => fieldPosition;
    internal float CloudShade => cloudShade;
    internal float ViewSnow => viewSnow;
    internal Vector4 LightningFlashA => lightning.FlashA;
    internal Vector4 LightningFlashB => lightning.FlashB;
    internal Texture2D OceanWeatherMap => flightClouds != null ? flightClouds.NearWeatherMap : null;
    internal Texture2D OceanWeatherProfiles => flightClouds != null ? flightClouds.NearWeatherProfiles : null;
    internal float OceanWeatherSpan => flightClouds != null ? flightClouds.NearMapSpan : 0f;
    internal bool IsClearSkyForShadows =>
        Field != null && !forcedRainIntensity.HasValue &&
        Field.SuperstructureCount == 0 && Field.SetStormCount == 0 &&
        localWeather.SkyCover < 0.02f && localWeather.BackgroundCover < 0.02f &&
        localWeather.ClusterCover < 0.02f && localWeather.CellCover < 0.02f &&
        currentConditions < 0.06f && (flightClouds == null || !flightClouds.RainCurtainsEnabled);

    internal int FillOceanStormCores(float globalX, float globalZ, float range, Vector4[] destGlobal, out float maxStrength)
    {
        maxStrength = 0f;
        WeatherField built = Field;
        if (!IsEnabled || built == null || destGlobal == null || destGlobal.Length == 0) return 0;
        int cap = Mathf.Min(destGlobal.Length, oceanCoreX.Length);
        int count = built.FillNearestStormCores(globalX, globalZ, range, oceanCoreX, oceanCoreZ, oceanCoreRing, oceanCoreStrength, cap);
        for (int i = 0; i < count; i++)
        {
            float s = oceanCoreStrength[i];
            if (s > maxStrength) maxStrength = s;
            destGlobal[i] = new Vector4(oceanCoreX[i], oceanCoreZ[i], oceanCoreRing[i], s);
        }
        return count;
    }

    public bool IsEnabled => settings != null && cachedEnabled && !WeatherState.Airless && !MapSky.Owns && cachedWeatherModuleAllowed;

    internal bool TrySampleView(float globalX, float globalZ, out WeatherViewSample sample)
    {
        sample = default;
        WeatherField built = Field;
        LevelInfo level = LevelInfo.i;
        if (!IsEnabled || built == null || level == null ||
            float.IsNaN(globalX) || float.IsInfinity(globalX) || float.IsNaN(globalZ) || float.IsInfinity(globalZ)) return false;
        float dx = globalX - fieldPosition.x, dz = globalZ - fieldPosition.y;
        bool near = dx * dx + dz * dz < NearSampleMetres * NearSampleMetres && Time.unscaledTime < nextLocalSample + 0.2f;
        WeatherPoint point = near ? localWeather : built.Sample(globalX, globalZ);
        sample = SkySummary.View(point, WeatherViewSample.IsNightHour(level.timeOfDay));
        return true;
    }

    internal bool InCloudAt(GlobalPosition at)
    {
        if (flightClouds != null && flightClouds.Active)
            return flightClouds.InCloud(at.x, at.y, at.z);
        return TrySampleView(at.x, at.z, out WeatherViewSample sky) &&
            sky.Cover >= 0.3f && at.y >= sky.CloudBase && at.y <= sky.CloudTop;
    }

    public void Configure(WeatherSettings weatherSettings, WeatherNet weatherNet, ManualLogSource log, NetHub netHub = null)
    {
        UnsubscribeSettings();
        settings = weatherSettings;
        network = weatherNet;
        logger = log;
        if (settings != null && settings.Enabled != null)
        {
            subscribedConfig = settings.Enabled.ConfigFile;
            if (subscribedConfig != null) subscribedConfig.SettingChanged += OnWeatherSettingChanged;
        }
        MissionProfile.Changed += OnProfileChanged;
        RefreshCachedSettings();
        OnProfileChanged();
        if (network != null) network.Configure(this, netHub);
        Live = this;
    }

    private void OnProfileChanged() => cachedWeatherModuleAllowed = MissionProfile.AllowsModule("weather");

    private void OnWeatherSettingChanged(object sender, BepInEx.Configuration.SettingChangedEventArgs args)
    {
        string section = args?.ChangedSetting?.Definition?.Section;
        if (section == "Weather") RefreshCachedSettings();
    }

    private void UnsubscribeSettings()
    {
        if (subscribedConfig != null)
        {
            subscribedConfig.SettingChanged -= OnWeatherSettingChanged;
            subscribedConfig = null;
        }
        MissionProfile.Changed -= OnProfileChanged;
    }

    private void RefreshCachedSettings()
    {
        if (settings == null)
        {
            cachedEnabled = cachedRainVisuals = false;
            cachedDarkNights = cachedRainAtmosphere = true;
            cachedOceanWaves = cachedTerrainRain = cachedTerrainSnow = cachedCanopyRain = cachedCanopyShader = false;
            cachedSunShafts = cachedReducedFlashes = cachedCloudHalfRes = cachedCloudTemporal = false;
            cachedSkyPhenomena = cachedLightning = cachedRainAudio = false;
            cachedAtmosHaze = cachedCloudSteps = cachedCloudFarSteps = cachedCloudFuzz = 0f;
            cachedRainDensity = 1f;
            cachedMinConditions = 0.05f;
            cachedMaxConditions = 0.88f;
            cachedWindVariability = 0.5f;
            cachedTurbulenceMultiplier = 1f;
            cachedConsoleKey = KeyCode.None;
            cachedConsoleKeyRequiresCtrl = false;
            return;
        }
        cachedEnabled = settings.Enabled.Value;
        cachedRainVisuals = settings.RainVisualsEnabled.Value;
        cachedDarkNights = settings.DarkNightsEnabled.Value;
        cachedOceanWaves = settings.OceanWavesEnabled.Value;
        cachedTerrainRain = settings.TerrainRainEnabled.Value;
        cachedTerrainSnow = settings.TerrainSnowEnabled.Value;
        cachedCanopyRain = settings.CanopyRainEnabled.Value;
        cachedCanopyShader = settings.CanopyShaderEnabled.Value;
        cachedAtmosHaze = settings.AtmosphericHaze.Value;
        cachedSunShafts = settings.SunShaftsEnabled.Value;
        cachedReducedFlashes = settings.ReducedFlashes.Value;
        cachedCloudHalfRes = settings.CloudHalfResolution.Value;
        cachedCloudTemporal = settings.CloudTemporalUpdate.Value;
        cachedCloudSteps = settings.CloudSteps.Value;
        cachedCloudFarSteps = settings.CloudFarSteps.Value;
        cachedCloudFuzz = settings.CloudFuzz.Value;
        cachedRainAtmosphere = settings.RainAtmosphereEnabled.Value;
        cachedSkyPhenomena = settings.SkyPhenomenaEnabled.Value;
        cachedLightning = settings.LightningEnabled.Value;
        cachedRainAudio = settings.RainAudioEnabled.Value;
        cachedRainDensity = settings.RainDensity.Value;
        cachedMinConditions = settings.MinConditions.Value;
        cachedMaxConditions = settings.MaxConditions.Value;
        cachedWindVariability = settings.WindVariability.Value;
        cachedTurbulenceMultiplier = settings.TurbulenceMultiplier.Value;
        cachedConsoleKey = settings.ConsoleKey.Value;
        cachedConsoleKeyRequiresCtrl = settings.ConsoleKeyRequiresCtrl.Value;
    }

    internal void RegisterClientEffects(ModuleContext context)
    {
        flightClouds = new WeatherVolumeDressing(logger);
        context.AddClientEffect(flightClouds);
        context.AddClientEffect(terrainRain);
        context.AddClientEffect(rainScreen);
        context.AddClientEffect(atmosphere);
        context.AddClientEffect(skyAtmosphere);
        context.AddClientEffect(lightning);
        canopyShader = canopy.ShaderDressing;
        context.AddClientEffect(canopyShader);
    }

    internal (int Glass, float Wetness, int DrawnFrames) CanopyProbeSnapshot =>
        (canopySurfaces != null ? canopySurfaces.Count : 0, canopyWetness, canopyDrawnFrames);

    private void SyncCanopyProbeFields()
    {
        canopyShader = canopy.ShaderDressing;
        canopySurfaces = canopy.Surfaces;
        canopyWetness = canopy.Wetness;
        canopyDrawnFrames = canopy.DrawnFrames;
    }

    public void ResetForScene()
    {
#if !PUBLIC_RELEASE
        SuppressCloudsForProbe = false;
#endif
        environmentSnapshot = default;
        publishedMissionTime = -1f;
        environmentGeneration = environmentGeneration == int.MaxValue ? 1 : environmentGeneration + 1;
        CloseConsole();
        if (network != null) network.ResetScene();
        MissionTimeSource.Reset();
        RestoreNativeWeather();
        TeardownRainSystems();
        terrainRain.Reset();
        rainScreen.Release();
        atmosphere.Restore();
        skyAtmosphere.Restore();
        clouds.Restore();
        HighAltitudeSky.Clear();
        flightClouds?.Restore();
        heatHaze.Restore();

        sunDisc.Release();
        sunShafts.Dispose();

        baselineCaptured = false;
        isManualOverride = false;
        forcedRainIntensity = null;
        canopy.ResetForScene();
        SyncCanopyProbeFields();
        WaterSplashRing.Clear();
        TreeWindField.Clear();
        cloudMoisture = 0f;
        prewarmAttempted = false;
        prewarmMask = 0;
        nextShelterCheck = 0f;
        rainExposure = 1f;
        heightAboveGround = 0f;
        seaAltitudeM = 0f;
        overWater = false;
        sheltered = false;
        cachedForecast = null;
        lastForecastSampleTime = -999f;
        fieldKey = null;
        fieldReady = false;
        fieldUpdated = false;
        field.ReleaseCache();
        forecastField.ReleaseCache();
        nativeField.ReleaseCache();
        CloudMaps.ReleasePool();
        lastFieldClimate = null;
        lastNativeClimate = null;
        radarRain.Clear();
        radarRainKey = null;
        localRainIntensity = 0f;
        localWeather = default;
        nextLocalSample = 0f;
        fieldPosition = Vector2.zero;
        nextFieldUpdate = 0f;
        capturedLevel = null;
        capturedMap = null;
        captureWaitSince = -1f;
        captureWaitLogged = false;
        pendingSync.Clear();
        lastTapeTime = -1f;
        warned.Clear();
        WeatherState.StormFlash = Vector4.zero;
        WeatherClimate.Local = null;
        Shader.SetGlobalFloat(CloudHazeId, 0f);
        lastCloudHaze = 0f;
        lastCloudModeLevel = null;
        lastVanillaClouds = -1;
    }

    internal void ReleaseMenuBundles()
    {
        skyAtmosphere.Restore();
        if (flightClouds != null) flightClouds.Restore();
        sunDisc.Release();
        sunShafts.Dispose();
        canopy.ResetForScene();
        terrainRain.Reset();
        rainScreen.Release();
        prewarmAttempted = false;
        prewarmMask = 0;
        AtmosphereSky.ReleaseBundles();
        HighAltitudeSky.Release();
        CanopyShaderBundle.ReleaseForMenu();
        SurfaceShaderBundle.Release();
    }

    // A joined player has mod weather only once the host sends it; until then the game keeps its own clouds.
    private bool Running => IsEnabled && (GameAccess.IsServer() || Field != null);

    private bool VanillaCloudsWanted() =>
        !Running && !WeatherState.NativeCloudsHeld && !WeatherState.Airless && !MapSky.Owns && PlayerSettings.graphics != null && PlayerSettings.graphics.VolumetricClouds;

    private void OnDestroy()
    {
        if (LevelInfo.i != null && PlayerSettings.graphics != null) LevelInfo.i.SetCloudRenderingMode(PlayerSettings.graphics.VolumetricClouds);
        lastCloudModeLevel = null;
        lastVanillaClouds = -1;
        environmentSnapshot = default;
        CloseConsole();
        if (ReferenceEquals(Live, this))
        {
            Live = null;
            Shader.SetGlobalFloat(CloudHazeId, 0f);
            lastCloudHaze = 0f;
        }
        RestoreNativeWeather();
        TeardownRainSystems();
        terrainRain.Reset();
        rainScreen.Release();
        atmosphere.Restore();
        skyAtmosphere.Restore();
        clouds.Restore();
        HighAltitudeSky.Clear();
        flightClouds?.Restore();
        heatHaze.Restore();
        sunShafts.Dispose();
        sunDisc.Release();
        canopy.ResetForScene();
        SyncCanopyProbeFields();
        WaterSplashRing.Clear();
        TreeWindField.Clear();
        WeatherState.StormFlash = Vector4.zero;
        WeatherClimate.Local = null;
        pendingSync.Clear();
        warned.Clear();
        UnsubscribeSettings();
        field.ReleaseCache();
        forecastField.ReleaseCache();
        nativeField.ReleaseCache();
        CloudMaps.ReleasePool();
        flightClouds = null;
        settings = null;
        network = null;
        logger = null;
    }

    private void EnsureRainSystems()
    {
        if (rainRoot != null) return;

        rainRoot = new GameObject("BoscaliRainSystems");
        rainRoot.transform.SetParent(transform, false);

        CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
        Camera cam = cameraState != null && cameraState.mainCamera != null ? cameraState.mainCamera : Camera.main;

        var streakRoot = new GameObject("FallingRain");
        streakRoot.transform.SetParent(rainRoot.transform, false);
        rainEmitter = streakRoot.AddComponent<ProceduralRainEmitter>();
        rainEmitter.Initialize(cam);

        var dropRoot = new GameObject("CanopyDrops");
        dropRoot.transform.SetParent(rainRoot.transform, false);
        canopyDrops = dropRoot.AddComponent<CanopyDropletEmitter>();
        canopyDrops.Initialize();

        var audioRoot = new GameObject("RainSoundscape");
        audioRoot.transform.SetParent(rainRoot.transform, false);
        rainSound = audioRoot.AddComponent<RainSoundscape>();
        rainSound.Initialize();
    }

    private void TeardownRainSystems()
    {
        rainScreen.StopVeil();
        canopy.TeardownActive();
        SyncCanopyProbeFields();
        cloudMoisture = cloudShade = cloudPunch = 0f;
        wasInCloud = false;
        viewDensity = viewPrecipitation = viewCondensation = viewSnow = 0f;
        viewTransmission = 1f;
        lightning.Reset();
        lightningSuspended = false;
        phenomena.Reset();
        tornado.ReleaseFx();
        if (rainRoot != null)
        {
            if (rainSound != null) rainSound.Release();
            if (rainEmitter != null) FxBus.Unregister(rainEmitter);
            Destroy(rainRoot);
            rainRoot = null;
            rainEmitter = null;
            canopyDrops = null;
            rainSound = null;
        }
    }

    private void TryCapture(LevelInfo level)
    {
        if (GameManager.gameState == GameState.Encyclopedia) return;
        if (level.LoadedMapSettings == null || !MissionTimeSource.TryNow(out float missionTime) ||
            (GameAccess.IsServer() && !MissionManager.IsRunning))
        {
            if (captureWaitSince < 0f) captureWaitSince = Time.unscaledTime;
            else if (!captureWaitLogged && Time.unscaledTime - captureWaitSince > 10f)
            {
                captureWaitLogged = true;
                logger?.LogInfo("[Weather] waiting for mission environment");
            }
            return;
        }
        CaptureBaseline(level, missionTime);
    }

    private void CaptureBaseline(LevelInfo level, float missionTime)
    {
        baselineConditions = level.conditions;
        baselineCloudHeight = level.cloudHeight;
        baselineWindVelocity = level.windVelocity;
        baselineWindTurbulence = level.windTurbulence;
        baselineWindSpeed = level.windSpeed;
        baselineCaptured = true;
        lastForecastSampleTime = -999f;
        capturedLevel = level;
        capturedMap = level.LoadedMapSettings;
        captureWaitSince = -1f;
        captureWaitLogged = false;
        settled = false;
        targetsReady = false;
        ownNatives = false;

        currentConditions = baselineConditions;
        targetConditions = baselineConditions;
        currentCloudHeight = baselineCloudHeight;
        targetCloudHeight = baselineCloudHeight;
        currentWind = baselineWindVelocity;
        targetWind = baselineWindVelocity;
        currentTurbulence = baselineWindTurbulence;
        targetTurbulence = baselineWindTurbulence;

        TheaterFrame.Invalidate();
        fieldSpan = TheaterFrame.Resolve();

        bool server = GameAccess.IsServer();
        if (server && fieldKey == null)
        {
            uint seed = ResolveSeed();
            missionSeed = unchecked((int)seed);

            byte climate = isManualOverride ? WeatherClimate.None : WeatherClimate.Id(WeatherClimate.Local);
            WeatherKey fresh = NewFieldKey(missionTime,
                WeatherClimate.RemapClass(climate, (byte)StateTable.FromConditions(baselineConditions), seed), seed, climate);
            if (!isManualOverride) fresh = fresh.WithSets((byte)(fresh.Sets | WeatherClimate.Sets(climate, seed, fresh.MissionClass)));
            if (!isManualOverride) fresh = fresh.WithStory(WeatherClimate.Story(WeatherClimate.Local));
            fieldKey = PlaceOpening(fresh);
            fieldReady = true;
            lastBroadcastTime = -999f;
            if (network != null) network.ArmResends();
            string map = MissionManager.CurrentMission?.MapKey.Path ?? "?";
            logger?.LogInfo("[Weather] captured: seed " + seed + " (" + settings.SeedMode.Value + "), class " +
                (WeatherRegimeType)fieldKey.MissionClass + ", clouds condense at " + fieldKey.CloudLevel.ToString("0") + " m (mission: " +
                baselineCloudHeight.ToString("0") + "), wind " + baselineWindSpeed.ToString("0.0") + " m/s from " +
                fieldKey.HeadingDeg.ToString("0") + " deg, theater " + fieldSpan.x.ToString("0") + " x " +
                fieldSpan.y.ToString("0") + " m, offset " + fieldKey.Offset.ToString("0") +
                " m, T1 n/a, Tm n/a (slice 5), dynamic " + fieldKey.Dynamic + ", speed " +
                fieldKey.SystemSpeed.ToString("0.0") + " m/s, map " + map +
                (climate != WeatherClimate.None ? ", climate " + climate + " (" + WeatherClimate.Local.profile + "), sea level " +
                    WeatherClimate.Local.seaLevelTempC.ToString("0") + " C, sets " + fieldKey.Sets : "") +
                (fieldKey.Story < WeatherStories.Count ? ", story " + WeatherStories.Name(fieldKey.Story) : ""));
        }
        else if (!server && pendingSync.TryTake(out WeatherSyncMessage held))
        {
            ApplyNetworkSync(held);
        }
    }

    private uint ResolveSeed()
    {
        NuclearOption.SavedMission.Mission mission = MissionManager.CurrentMission;
        MissionSeedInputs inputs = default;

        bool defaultMission = mission == null ||
            ReferenceEquals(mission, NuclearOption.SavedMission.Mission.NullMission) ||
            WeatherSeed.IsFreeFlightName(mission.Name) ||
            (mission.LoadKey.HasValue &&
             ReferenceEquals(mission.LoadKey.Value.Group, NuclearOption.SavedMission.MissionGroup.Default));
        if (!defaultMission)
        {
            NuclearOption.SavedMission.MissionEnvironment e = mission.environment;
            inputs = new MissionSeedInputs(mission.Name, mission.MapKey.Path,
                e != null ? e.timeOfDay : 0f, e != null ? e.weatherIntensity : 0f,
                e != null ? e.cloudAltitude : 0f, e != null ? e.windSpeed : 0f, e != null ? e.windHeading : 0f);
        }
        int own = WeatherClimate.Local?.seed ?? 0;
        if (own > 0 && settings.SeedMode.Value != WeatherSeedMode.Fixed) return WeatherSeed.Resolve(WeatherSeedMode.Fixed, own, RollEntropy(), inputs);
        return WeatherSeed.Resolve(settings.SeedMode.Value, settings.FixedSeed.Value, RollEntropy(), inputs);
    }

    private static ulong RollEntropy() => unchecked((ulong)DateTime.UtcNow.Ticks * 0x9E3779B97F4A7C15UL ^
        (ulong)System.Diagnostics.Stopwatch.GetTimestamp() ^ ((ulong)Environment.TickCount << 40));

    // On sceneLoaded the singleton can already be the next level, even when both scenes share the same map asset.
    private bool OwnsBaseline(LevelInfo level) =>
        level != null && ReferenceEquals(level, capturedLevel) && ReferenceEquals(level.LoadedMapSettings, capturedMap);

    private void RestoreNativeWeather()
    {
        if (!baselineCaptured) return;
        LevelInfo level = LevelInfo.i;
        if (OwnsBaseline(level))
        {
            level.conditions = baselineConditions;
            level.cloudHeight = baselineCloudHeight;
            level.windVelocity = baselineWindVelocity;
            level.windTurbulence = baselineWindTurbulence;
            level.windSpeed = baselineWindSpeed;
            try { level.UpdateSkybox(true); }
            catch (Exception ex) { logger?.LogDebug("Exception restoring skybox: " + ex.Message); }
        }
        baselineCaptured = false;
    }

    private void Update()
    {
        LevelInfo level = LevelInfo.i;

        WeatherClimate.Local = level != null ? MapClimate.Current() : null;
        TryPrewarmShaders();
        if (level == null) { environmentSnapshot = default; TeardownRainSystems(); return; }

        if (!IsEnabled)
        {
            environmentSnapshot = default;
            CloseConsole();
            RestoreNativeWeather();
            TeardownRainSystems();
            atmosphere.Restore();
            clouds.Restore();
            HighAltitudeSky.Clear();
            flightClouds?.Restore();
            return;
        }

        if (!ReferenceEquals(capturedMap, null) && !OwnsBaseline(level))
        {
            logger?.LogInfo("[Weather] map changed; capturing again.");
            baselineCaptured = false;
            ResetForScene();
        }
        if (!baselineCaptured)
        {
            TryCapture(level);
            if (!baselineCaptured) return;
        }

        if (!MissionTimeSource.TryNow(out float missionTime)) return;
        RekeyAfterClockReset(missionTime);
        UpdateField(missionTime);
        lastTapeTime = missionTime;

        if (!InputFieldChecker.InsideInputField && ConsoleKeyPressed())
            ToggleConsole();

        UpdateNativeTargets();
        if (targetsReady)
        {
            if (!settled) SnapToTargets(level);
            ApplySmoothModulation(level);
        }
        else
        {
            currentConditions = level.conditions;
            currentCloudHeight = level.cloudHeight;
            currentWind = level.windVelocity;
            currentTurbulence = level.windTurbulence;
        }

        if (WeatherHeartbeat.Due(GameAccess.IsServer(), fieldReady, fieldKey != null, Time.unscaledTime, lastBroadcastTime))
            BroadcastSync(missionTime);
    }

    private Vector3 sunDirection = Vector3.up;
    private Color sunColor = Color.black;
    private Color terrainSunColor = Color.black;
    private float lightLevel = 1f;
    private bool sceneRefraction;

    private void UpdateLighting()
    {
        LevelInfo level = LevelInfo.i;
        lightLevel = level != null ? Mathf.Sqrt(Mathf.Clamp01(level.GetAmbientLight())) : 1f;
        WeatherLight light = WeatherLighting.Resolve(level);
        sunDirection = light.Direction;
        terrainSunColor = light.Colour;
        Color c = light.Colour * viewTransmission;
        sunColor = new Color(c.r, c.g, c.b, 1f);

        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        sceneRefraction = pipeline != null && pipeline.supportsCameraOpaqueTexture;
    }

    private void TryPrewarmShaders()
    {
        if (Application.isBatchMode || settings == null || !IsEnabled)
            return;
        ref readonly VisualProfile profile = ref FxBus.Profile;
        int demand = (profile.OceanWavesEnabled ? PrewarmOcean : 0) |
            (profile.TerrainWetEnabled ? PrewarmTerrain : 0) |
            (profile.CanopyRainEnabled && cachedCanopyShader ? PrewarmCanopy : 0);
        if (demand == 0)
        {
            // Nothing requested yet; keep the latch clear so enabling ocean/terrain/canopy later can prewarm.
            WeatherVolumeDressing.WarmNoise();
            prewarmAttempted = false;
            prewarmMask = 0;
            return;
        }
        if (prewarmAttempted && demand == prewarmMask) return;
        WeatherVolumeDressing.WarmNoise();
        prewarmMask = demand;
        prewarmAttempted = true;
        // A changed feature set may enable a shader whose earlier load failed; only failed caches are cleared.
        CanopyShaderBundle.ResetFailed();
        SurfaceShaderBundle.ResetFailed();
        try
        {
            long ms = CanopyShaderBundle.Prewarm();
            if (ms < 0)
            {
                logger?.LogWarning("[Weather] Shader prewarm failed: no shader assets were warmed.");
            }
            else if (ms > 0)
            {
                logger?.LogInfo("[Weather] Shader prewarm: targeted blits took " + ms + " ms.");
            }
        }
        catch (Exception e)
        {
            logger?.LogWarning("[Weather] Shader prewarm failed: " + e.Message);
        }
    }

    private void LogCanopyInfo(string message) => logger?.LogInfo("[Weather] " + message);

    private float EffectiveRainIntensity()
    {
        if (forcedRainIntensity.HasValue) return Mathf.Clamp01(forcedRainIntensity.Value);
        return Field != null ? localRainIntensity : WeatherForecast.RainIntensityFromConditions(currentConditions);
    }

    private static WeatherKey PlaceOpening(WeatherKey key) => TapeCuts.Place(key);

    private WeatherKey NewFieldKey(float epoch, byte missionClass, uint seed, byte climate) =>
        new WeatherKey(seed, epoch, dynamic: false, missionClass,
            sets: fieldKey?.Sets ?? 0, layoutSalt: fieldKey?.LayoutSalt ?? 0,
            hasAnchor: fieldKey != null && fieldKey.HasAnchor,
            anchorX: fieldKey?.AnchorX ?? 0f, anchorZ: fieldKey?.AnchorZ ?? 0f,
            cloudLevel: WeatherKey.QuantiseCloudLevel(CloudHeights.Level(climate, seed, capturedLevel != null ? capturedLevel.timeOfDay : 12f)),
            headingDeg: WeatherKey.HeadingFromWind(baselineWindVelocity.x, baselineWindVelocity.z, baselineWindSpeed, seed),
            climate: climate);

    private void UpdateField(float missionTime)
    {
        fieldUpdated = false;
        if (!fieldReady || fieldKey == null || Time.unscaledTime < nextFieldUpdate) return;
        if (Time.timeScale == 0f && Field != null) return;
        nextFieldUpdate = Time.unscaledTime + 1f;

        LevelInfo level = LevelInfo.i;
        float halfX = fieldSpan.x * 0.5f;
        float halfZ = fieldSpan.y * 0.5f;
        float hour = level != null ? level.timeOfDay : 12f;
        ClimateProfile climate = WeatherClimate.Local;
        if (!field.IsBuilt || !ReferenceEquals(field.Key, fieldKey) || fieldKey.Dynamic || field.Moving ||
            field.HalfX != halfX || field.HalfZ != halfZ || field.HourOfDay != hour ||
            !ReferenceEquals(lastFieldClimate, climate))
        {
            field.Build(fieldKey, missionTime, halfX, halfZ, hour, moving: fieldKey.Dynamic);
            lastFieldClimate = climate;
        }
        CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
        if (camera != null)
        {
            GlobalPosition position = camera.transform.GlobalPosition();
            fieldPosition = new Vector2(position.x, position.z);
        }
        else fieldPosition = Vector2.zero;
        localWeather = field.Sample(fieldPosition.x, fieldPosition.y);
        localRainIntensity = Mathf.Clamp01(localWeather.RainRate / 20f);
        fieldUpdated = true;
    }

    private void RekeyAfterClockReset(float missionTime)
    {
        if (!GameAccess.IsServer() || fieldKey == null || lastTapeTime < 0f || missionTime >= lastTapeTime) return;
        fieldKey = TapeSwitch.Held(fieldKey, fieldKey.AfterClockReset(lastTapeTime, missionTime));
        nextFieldUpdate = 0f;
        lastForecastSampleTime = -999f;
        logger?.LogInfo("[Weather] mission clock stepped back " + lastTapeTime.ToString("0") + " -> " +
            missionTime.ToString("0") + " s; tape re-keyed.");
        BroadcastSync(missionTime);
    }

    private void BroadcastSync(float missionTime)
    {
        if (GameAccess.IsServer() && !ownNatives) return;
        lastBroadcastTime = Time.unscaledTime;
        if (network == null || fieldKey == null) return;
        network.Broadcast(Snapshot(missionTime));
    }

    internal bool TryGetSnapshot(out WeatherSyncMessage message)
    {
        message = default;
        if (!IsEnabled || !GameAccess.IsServer() || !baselineCaptured || !ownNatives || fieldKey == null ||
            !MissionTimeSource.TryNow(out float missionTime)) return false;
        message = Snapshot(missionTime);
        return true;
    }

    private WeatherSyncMessage Snapshot(float missionTime)
    {
        var message = new WeatherSyncMessage
        {
            Protocol = WeatherNet.ProtocolVersion,
            TargetConditions = targetConditions,
            TargetCloudHeight = targetCloudHeight,
            TargetWindX = targetWind.x,
            TargetWindZ = targetWind.z,
            TargetTurbulence = targetTurbulence,
            MissionTimeSeconds = (uint)Mathf.Max(0f, missionTime),
            ForcedRain = forcedRainIntensity ?? -1.0f,
            FieldManual = isManualOverride,
        };
        WeatherSyncKey.Write(ref message, WeatherKeyWire.FromKey(fieldKey));
        return message;
    }

    public void ApplyNetworkSync(WeatherSyncMessage message)
    {
        if (GameAccess.IsServer()) return;
        bool haveClock = MissionTimeSource.TryNow(out float localTime);
        switch (SyncGate.Decide(false, baselineCaptured, message.FieldDynamic, haveClock, localTime, message.MissionTimeSeconds))
        {
            case SyncDecision.Buffer:
                pendingSync.Hold(message);
                return;
            case SyncDecision.Ignore:
                WarnOnce("a moving weather key from a host whose mission clock is more than 10 s away was ignored");
                return;
        }

        WeatherKey key = WeatherKeyWire.ToKey(WeatherSyncKey.Read(message), WarnOnce);
        // After the initial native baseline, unchanged heartbeats must not force another field or forecast build.
        if (ownNatives && fieldReady && WeatherSyncKey.Repeats(message, fieldKey, key, isManualOverride, forcedRainIntensity)) return;
        if (!ownNatives)
        {
            targetConditions = message.TargetConditions;
            targetCloudHeight = message.TargetCloudHeight;
            targetWind = new Vector3(message.TargetWindX, baselineWindVelocity.y, message.TargetWindZ);
            targetTurbulence = message.TargetTurbulence;
            targetsReady = true;
        }
        missionSeed = unchecked((int)message.FieldSeed);

        fieldKey = WeatherKeyWire.Reuse(fieldKey, key);
        fieldReady = true;
        nextFieldUpdate = 0f;
        lastForecastSampleTime = -999f;
        isManualOverride = message.FieldManual;
        forcedRainIntensity = WeatherSyncKey.Rain(message);
    }

    private void WarnOnce(string text)
    {
        if (warned.Add(text)) logger?.LogWarning("[Weather] " + text);
    }

    private void UpdateNativeTargets()
    {
        if (!fieldUpdated || !field.IsBuilt) return;
        var baseline = new NativeBaseline(baselineWindVelocity.x, baselineWindVelocity.y, baselineWindVelocity.z, baselineWindTurbulence,
            cachedMinConditions, cachedMaxConditions, cachedWindVariability, cachedTurbulenceMultiplier);
        ClimateProfile climate = WeatherClimate.Local;
        if (!nativeField.IsBuilt || !ReferenceEquals(nativeField.Key, field.Key) || field.Moving ||
            nativeField.HalfX != field.HalfX || nativeField.HalfZ != field.HalfZ ||
            nativeField.HourOfDay != field.HourOfDay || nativeField.HazeScale != field.HazeScale ||
            !ReferenceEquals(lastNativeClimate, climate))
        {
            nativeField.Build(field.Key, field.Time, field.HalfX, field.HalfZ, field.HourOfDay, field.HazeScale, field.Moving);
            lastNativeClimate = climate;
        }
        NativeValues values;
        if (GameAccess.IsServer()) values = NativeWeather.Server(nativeField, baseline);
        else
        {
            if (!ownNatives && targetsReady)
            {
                baseline = NativeWeather.MissionFromTargets(nativeField.Regional(), baseline, targetWind.x, targetWind.z, targetTurbulence);
                baselineWindVelocity = new Vector3(baseline.WindX, baseline.WindY, baseline.WindZ);
                baselineWindTurbulence = baseline.Turbulence;
            }
            Vector2 aircraft = AircraftPosition();
            values = NativeWeather.Client(nativeField, fieldPosition.x, fieldPosition.y, aircraft.x, aircraft.y, baseline);
        }
        targetConditions = values.Conditions;
        targetCloudHeight = values.CloudHeight;
        targetWind = new Vector3(values.WindX, values.WindY, values.WindZ);
        targetTurbulence = values.Turbulence;
        ownNatives = true;
        targetsReady = true;
    }

    private Vector2 AircraftPosition()
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Aircraft aircraft = cameras != null ? cameras.followingUnit as Aircraft : null;
        if (aircraft == null && !(GameManager.GetLocalAircraft(out aircraft) && aircraft != null)) return fieldPosition;
        GlobalPosition at = aircraft.transform.GlobalPosition();
        return new Vector2(at.x, at.z);
    }

    private void ApplySmoothModulation(LevelInfo level)
    {
        NativeValues next = NativeWeather.Ease(
            new NativeValues { Conditions = currentConditions, CloudHeight = currentCloudHeight, WindX = currentWind.x, WindY = currentWind.y, WindZ = currentWind.z, Turbulence = currentTurbulence },
            new NativeValues { Conditions = targetConditions, CloudHeight = targetCloudHeight, WindX = targetWind.x, WindY = targetWind.y, WindZ = targetWind.z, Turbulence = targetTurbulence },
            Time.deltaTime);
        currentConditions = next.Conditions;
        currentCloudHeight = next.CloudHeight;
        currentWind = new Vector3(next.WindX, next.WindY, next.WindZ);
        currentTurbulence = next.Turbulence;

        bool skybox = Time.unscaledTime - lastSkyboxUpdateTime > 3.0f;
        ApplyNative(level, false, skybox);
    }

    private void SnapToTargets(LevelInfo level)
    {
        settled = true;
        currentConditions = targetConditions;
        currentCloudHeight = targetCloudHeight;
        currentWind = targetWind;
        currentTurbulence = targetTurbulence;
        ApplyNative(level, true);
        logger?.LogInfo("[Weather] Preloaded mission weather: conditions " + currentConditions.ToString("0.00") +
            ", cloud base " + Mathf.RoundToInt(currentCloudHeight) + " m.");
    }

    private void ApplyNative(LevelInfo level, bool force, bool skybox = true)
    {
        if (!baselineCaptured || !OwnsBaseline(level)) return;
        WriteNative(level, force, skybox);
        WeatherState.NativeOverride?.Invoke(level);
    }

    private void WriteNative(LevelInfo level, bool force, bool skybox)
    {
        level.conditions = Mathf.Min(NativeWeather.ConditionsCap, currentConditions);
        level.cloudHeight = currentCloudHeight;
        level.windVelocity = currentWind;
        level.windSpeed = new Vector3(currentWind.x, 0f, currentWind.z).magnitude;
        level.windTurbulence = currentTurbulence;
        if (!skybox) return;
        lastSkyboxUpdateTime = Time.unscaledTime;
        try { level.UpdateSkybox(force); }
        catch (Exception ex) { logger?.LogDebug("UpdateSkybox exception: " + ex.Message); }
    }

    private bool RequireClock(string what, out float time)
    {
        if (MissionTimeSource.TryNow(out time)) return true;
        logger?.LogWarning("[Weather] " + what + " refused: no valid mission clock yet.");
        return false;
    }

    internal void ResendSync()
    {
        if (network == null || !TryGetSnapshot(out WeatherSyncMessage message)) return;
        lastBroadcastTime = Time.unscaledTime;
        network.Broadcast(message);
    }

    public void ClearManualOverride()
    {
        if (fieldKey == null || !RequireClock("resume", out float missionTime)) return;
        isManualOverride = false;
        forcedRainIntensity = null;

        bool wasPinned = fieldKey.SkyPin < SkyLibrary.Count;
        WeatherKey resumed = TapeSwitch.Held(fieldKey, fieldKey.Rebased(missionTime, false));
        fieldKey = wasPinned ? PlaceOpening(resumed.WithSkyPin(WeatherKey.None)) : resumed;
        nextFieldUpdate = 0f;
        lastForecastSampleTime = -999f;
        BroadcastSync(missionTime);

        NotifyPlayer("MISSION WEATHER", null);
    }

    internal bool CanCommand => GameAccess.IsServer();

    internal bool PinSky(byte sky)
    {
        if (!CanCommand || fieldKey == null || !MissionTimeSource.TryNow(out float now)) return false;
        if (sky != WeatherKey.None && sky >= SkyLibrary.Count) return false;
        if (sky == WeatherKey.None) { ClearManualOverride(); return true; }
        isManualOverride = true;
        bool hasCamera = CameraFlat(out float x, out float z, out Vector3 forward);
        fieldKey = PlaceOpening(WeatherScenarios.PinTemplate(sky, fieldKey.Rebased(now, false), hasCamera, x, z, forward.x, forward.z));
        RekeyAndSync(now);
        NotifyPlayer("SKY " + (sky + 1) + " " + SkyLibrary.Get(sky).Name.ToUpperInvariant(), forcedRainIntensity);
        return true;
    }

    internal bool ApplyScenario(WeatherScenario scenario)
    {
        if (!CanCommand || fieldKey == null || !MissionTimeSource.TryNow(out float now)) return false;
        bool reset = scenario == WeatherScenario.ResetAll;
        isManualOverride = !reset;
        forcedRainIntensity = null;
        bool hasCamera = CameraFlat(out float x, out float z, out Vector3 forward);
        fieldKey = PlaceOpening(WeatherScenarios.Apply(scenario, fieldKey.Rebased(now, false),
            hasCamera, x, z, forward.x, forward.z));
        RekeyAndSync(now);
        NotifyPlayer(reset ? "MISSION WEATHER" : "SCENARIO " + scenario.ToString().ToUpperInvariant(), forcedRainIntensity);
        return true;
    }

    internal bool SetLocalStorms(bool on)
    {
        if (!CanCommand || fieldKey == null || !MissionTimeSource.TryNow(out float now)) return false;
        fieldKey = fieldKey.WithSets((byte)(on ? fieldKey.Sets | Superstructures.LocalStormSet : fieldKey.Sets & ~Superstructures.LocalStormSet));
        RekeyAndSync(now);
        NotifyPlayer(on ? "LOCAL STORMS ON" : "LOCAL STORMS OFF", forcedRainIntensity);
        return true;
    }

    // Where the main camera stands and looks, for structures the console raises ahead of it.
    private static bool CameraFlat(out float x, out float z, out Vector3 forward)
    {
        CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameraState != null ? cameraState.mainCamera : null;
        x = z = 0f;
        forward = Vector3.forward;
        if (camera == null) return false;
        GlobalPosition here = camera.transform.GlobalPosition();
        x = here.x; z = here.z;
        forward = camera.transform.forward;
        return true;
    }

    internal void RerollLayout()
    {
        if (!CanCommand || fieldKey == null || !MissionTimeSource.TryNow(out float now)) return;
        fieldKey = TapeCuts.Reroll(fieldKey, now);
        RekeyAndSync(now);
        NotifyPlayer("NEW CLOUD LAYOUT", forcedRainIntensity);
    }

    private void RekeyAndSync(float now)
    {
        fieldReady = true;
        nextFieldUpdate = 0f;
        lastForecastSampleTime = -999f;
        BroadcastSync(now);
    }

    private bool ConsoleKeyPressed()
    {
        KeyCode key = cachedConsoleKey;
        if (key == KeyCode.None || !Input.GetKeyDown(key)) return false;
        return !cachedConsoleKeyRequiresCtrl ||
               Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
    }

    internal void ToggleConsole()
    {
        if (console != null && console.IsOpen) { console.Close(); return; }
        if (LevelInfo.i == null) return;
        if (console == null)
            console = MetOfficeWindow.Create(transform, new MetOfficeAdapter(this));
        console.Show();
    }

    private void CloseConsole()
    {
        if (console == null) return;
        console.Close();
        Destroy(console.gameObject);
        console = null;
    }

    private void NotifyPlayer(string title, float? forcedRain)
    {
        string detail = forcedRain.HasValue
            ? $"RAIN: {Mathf.RoundToInt(forcedRain.Value * 100f)}%"
            : (isManualOverride ? "HELD BY WEATHER CONSOLE" : "AUTO");

        logger?.LogInfo($"[WeatherConsole] {title} ({detail})");
        HudBus.Notice("weather", HudTone.Info, $"ENV: {title.ToUpperInvariant()}", detail);
    }
}
