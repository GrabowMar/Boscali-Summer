using System;
using System.Collections.Generic;
using BepInEx.Logging;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Weather.Audio;
using BoscaliSummer.Features.Weather.Configuration;
using BoscaliSummer.Features.Weather.Domain;
using BoscaliSummer.Features.Weather.Networking;
using BoscaliSummer.Features.Weather.Presentation;
using BoscaliSummer.Features.Weather.Presentation.MetOffice;
using BoscaliSummer.Features.Weather.Visuals;

namespace BoscaliSummer.Features.Weather.Runtime
{
    [DefaultExecutionOrder(100)]
    internal sealed partial class WeatherManager : MonoBehaviour, ISceneService, IFlightEnvironmentView, IWeatherView
    {
        private WeatherSettings settings;
        private bool? captureRainVisuals;

        private bool RainVisualsEnabled => captureRainVisuals ??
            (settings != null && settings.RainVisualsEnabled.Value && !BoscaliSummer.Core.Game.ForeignMods.RainYielded);

        private static bool SkyYielded => BoscaliSummer.Core.Game.ForeignMods.SkyYielded;
        internal void SetCaptureRainVisuals(bool? enabled) => captureRainVisuals = enabled;
        private bool? captureDarkNights;
        private bool DarkNightsEnabled => captureDarkNights ?? (settings == null || settings.DarkNightsEnabled.Value);
        internal void SetCaptureDarkNights(bool? enabled) => captureDarkNights = enabled;
        private WeatherNet network;
        private ManualLogSource logger;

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

        private int syncSeen, syncAdopted, syncIgnored, syncBuffered;
        private int sunActiveSeen = -1, sunFlips;

        private bool targetsReady;
        private bool settled;
        private float lastBroadcastTime;
        private float lastSkyboxUpdateTime;
        private int missionSeed = 1337;
        private readonly WeatherField field = new WeatherField();
        private readonly WeatherField forecastField = new WeatherField();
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
        private IReadOnlyList<CanopySurface> canopySurfaces;
        private float canopyWetness;
        private float cloudMoisture;
        private float cloudShade;
        private int canopyAircraftId;
        private readonly TerrainRainDressing terrainRain = new TerrainRainDressing();
        private readonly RainAtmosphere atmosphere = new RainAtmosphere();
        private readonly AtmosphereSky skyAtmosphere = new AtmosphereSky();
        private readonly SunDisc sunDisc = new SunDisc();
        private readonly SunShaftsPass sunShafts = new SunShaftsPass();
        private readonly CloudDressing clouds = new CloudDressing();
        private WeatherVolumeDressing flightClouds;
        private readonly HeatDistortionSorting heatHaze = new HeatDistortionSorting();
        private readonly LightningDirector lightning = new LightningDirector();
        private bool lightningSuspended;
        private int strikesAtSuspension;
        internal bool LightningSuppressed => lightningSuspended || NuclearAftermath.Active;
        private readonly SkyPhenomena phenomena = new SkyPhenomena();
        private bool prewarmAttempted;
        private bool canopyShaderActive;
        private int canopyDrawnFrames;
        private readonly CanopyShaderDressing canopyShader = new CanopyShaderDressing();
        private readonly CanopySceneCopy canopyScene = new CanopySceneCopy();
        private bool canopyShaderLogged;
        private readonly RaycastHit[] shelterHits = new RaycastHit[8];
        private float nextShelterCheck;
        private float rainExposure = 1f;
        private float cloudBuffet, cloudPunch;
        private bool wasInCloud;
        private bool lastAudioCockpit;
        private float lastAudioSpeed;
        private float heightAboveGround;
        private float lastVisualIntensity;
        private bool sheltered;
        private FlightEnvironmentSnapshot environmentSnapshot;
        private int environmentGeneration = 1;
        private float viewDensity, viewPrecipitation, viewCondensation;
        private float viewTemperature = 15f, viewDewpoint = 6f, viewSnow;
        private float viewTransmission = 1f;
        private float publishedMissionTime = -1f;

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

        private bool isManualOverride;
        private bool consoleAuto;
        private MetOfficeWindow console;
        private float? forcedRainIntensity;

        internal static WeatherManager Live { get; private set; }

        public float CurrentConditions => currentConditions;
        public float CurrentCloudHeight => currentCloudHeight;
        public Vector3 CurrentWindVelocity => currentWind;
        public float CurrentTurbulence => currentTurbulence;
        public RegimeSnapshot CurrentRegime => Field != null
            ? RegimeSnapshot.FromType(SkyMath.ClassOf(Field.RowAt(fieldPosition.x, fieldPosition.y)))
            : RegimeSnapshot.FromConditions(currentConditions);
        public bool IsManualOverride => isManualOverride;
        public float? ForcedRainIntensity => forcedRainIntensity;
        internal WeatherField Field => fieldReady && field.IsBuilt ? field : null;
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

        public bool IsEnabled => settings != null && settings.Enabled.Value;

        bool IWeatherView.TrySample(float globalX, float globalZ, out WeatherViewSample sample)
        {
            sample = default;
            WeatherField built = Field;
            LevelInfo level = LevelInfo.i;
            if (!IsEnabled || built == null || level == null ||
                float.IsNaN(globalX) || float.IsInfinity(globalX) || float.IsNaN(globalZ) || float.IsInfinity(globalZ)) return false;
            WeatherPoint point = built.Sample(globalX, globalZ);
            sample = SkySummary.View(point, WeatherViewSample.IsNightHour(level.timeOfDay));
            return true;
        }

        internal bool InCloudAt(GlobalPosition at)
        {
            if (flightClouds != null && flightClouds.Active)
                return flightClouds.InCloud(at.x, at.y, at.z);
            return ((IWeatherView)this).TrySample(at.x, at.z, out WeatherViewSample sky) &&
                sky.Cover >= 0.3f && at.y >= sky.CloudBase && at.y <= sky.CloudTop;
        }

        public void Configure(WeatherSettings weatherSettings, WeatherNet weatherNet,
            ManualLogSource log)
        {
            settings = weatherSettings;
            network = weatherNet;
            logger = log;
            network?.Configure(this);
            Live = this;
        }

        internal void RegisterClientEffects(ModuleContext context)
        {
            flightClouds = new WeatherVolumeDressing(logger);
            context.AddClientEffect(flightClouds);
            context.AddClientEffect(terrainRain);
            context.AddClientEffect(atmosphere);
            context.AddClientEffect(skyAtmosphere);
            context.AddClientEffect(lightning);
            context.AddClientEffect(canopyShader);
        }

        public void ResetForScene()
        {
            WeatherAutomation.RestoreCaptureProfile();
            environmentSnapshot = default;
            publishedMissionTime = -1f;
            environmentGeneration = environmentGeneration == int.MaxValue ? 1 : environmentGeneration + 1;
            CloseConsole();
            network?.ResetScene();
            MissionTimeSource.Reset();
            RestoreNativeWeather();
            TeardownRainSystems();
            terrainRain.Reset();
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
            consoleAuto = false;
            forcedRainIntensity = null;
            CanopyGlassResolver.ResetForScene();
            canopySurfaces = null;
            canopyWetness = 0f;
            cloudMoisture = 0f;
            canopyAircraftId = 0;
            canopyShader.Detach();
            canopyScene.Dispose();
            canopyShaderLogged = false;
            canopyDrawnFrames = 0;
            nextShelterCheck = 0f;
            rainExposure = 1f;
            heightAboveGround = 0f;
            sheltered = false;
            lastForecastSampleTime = -999f;
            fieldKey = null;
            fieldReady = false;
            fieldUpdated = false;
            localRainIntensity = 0f;
            localWeather = default;
            nextLocalSample = nextTraceLook = 0f;
            fieldPosition = Vector2.zero;
            nextFieldUpdate = 0f;
            traceState = null;
            traceLines = 0;
            capturedMap = null;
            captureWaitSince = -1f;
            captureWaitLogged = false;
            pendingSync.Clear();
            lastTapeTime = -1f;
            warned.Clear();
        }

        private void OnDestroy()
        {
            WeatherAutomation.RestoreCaptureProfile();
            environmentSnapshot = default;
            CloseConsole();
            if (Live == this) Live = null;
            RestoreNativeWeather();
            TeardownRainSystems();
            terrainRain.Reset();
            atmosphere.Restore();
            skyAtmosphere.Restore();
            clouds.Restore();
            HighAltitudeSky.Clear();
            flightClouds?.Restore();
            heatHaze.Restore();
            sunShafts.Dispose();
            sunDisc.Release();
            flightClouds = null;
        }

        private void EnsureRainSystems()
        {
            if (rainRoot != null) return;

            rainRoot = new GameObject("BoscaliRainSystems");
            rainRoot.transform.SetParent(transform, false);

            Camera cam = SceneSingleton<CameraStateManager>.i?.mainCamera ?? Camera.main;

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
            canopyShader.Detach();
            canopyScene.Dispose();
            canopyWetness = 0f;
            cloudMoisture = 0f;
            canopyShaderActive = false;
            lastVisualIntensity = 0f;
            viewDensity = viewPrecipitation = viewCondensation = 0f;
            viewTransmission = 1f;
            lightning.Reset();
            lightningSuspended = false;
            phenomena.Reset();
            if (rainRoot != null)
            {
                rainSound?.Release();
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
                WeatherKey fresh = NewFieldKey(missionTime, settings.TapeMoves.Value,
                    WeatherClimate.RemapClass(climate, (byte)StateTable.FromConditions(baselineConditions), seed), seed, climate);
                if (climate != WeatherClimate.None) fresh = fresh.WithSets((byte)(fresh.Sets | WeatherClimate.Sets(climate, seed)));
                fieldKey = PlaceOpening(fresh);
                fieldReady = true;
                lastBroadcastTime = -999f;
                network?.ArmResends();
                string map = MissionManager.CurrentMission?.MapKey.Path ?? "?";
                logger?.LogInfo("[Weather] captured: seed " + seed + " (" + settings.SeedMode.Value + "), class " +
                    (WeatherRegimeType)fieldKey.MissionClass + ", base " + baselineCloudHeight.ToString("0") + " m (key " +
                    fieldKey.OpeningBase.ToString("0") + "), wind " + baselineWindSpeed.ToString("0.0") + " m/s from " +
                    fieldKey.HeadingDeg.ToString("0") + " deg, theater " + fieldSpan.x.ToString("0") + " x " +
                    fieldSpan.y.ToString("0") + " m, offset " + fieldKey.Offset.ToString("0") +
                    " m, T1 n/a, Tm n/a (slice 5), dynamic " + fieldKey.Dynamic + ", speed " +
                    fieldKey.SystemSpeed.ToString("0.0") + " m/s, map " + map +
                    (climate != WeatherClimate.None ? ", climate " + climate + " (" + WeatherClimate.Local.profile + "), sea level " +
                        WeatherClimate.Local.seaLevelTempC.ToString("0") + " C, sets " + fieldKey.Sets : ""));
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
            return WeatherSeed.Resolve(settings.SeedMode.Value, settings.FixedSeed.Value, RollEntropy(), inputs);
        }

        private static ulong RollEntropy() => unchecked((ulong)DateTime.UtcNow.Ticks * 0x9E3779B97F4A7C15UL ^
            (ulong)System.Diagnostics.Stopwatch.GetTimestamp() ^ ((ulong)Environment.TickCount << 40));

        private void RestoreNativeWeather()
        {
            if (!baselineCaptured) return;
            LevelInfo level = LevelInfo.i;
            if (level != null)
            {
                level.conditions = baselineConditions;
                level.cloudHeight = baselineCloudHeight;
                level.windVelocity = baselineWindVelocity;
                level.windTurbulence = baselineWindTurbulence;
                level.windSpeed = baselineWindSpeed;
                try
                {
                    level.UpdateSkybox(true);
                }
                catch (Exception ex)
                {
                    logger?.LogDebug("Exception restoring skybox: " + ex.Message);
                }
            }
            baselineCaptured = false;
        }

        private void Update()
        {
            LevelInfo level = LevelInfo.i;

            WeatherClimate.Local = level != null ? MapClimate.Current() : null;
            TryPrewarmShaders();
            if (level == null) { environmentSnapshot = default; TeardownRainSystems(); return; }

            if (settings != null && !settings.Enabled.Value)
            {
                environmentSnapshot = default;
                RestoreNativeWeather();
                TeardownRainSystems();
                atmosphere.Restore();
                clouds.Restore();
                HighAltitudeSky.Clear();
                flightClouds?.Restore();
                return;
            }

            if (!ReferenceEquals(capturedMap, null) && !ReferenceEquals(level.LoadedMapSettings, capturedMap))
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

            if (settings != null && !InputFieldChecker.InsideInputField && ConsoleKeyPressed())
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

            if (level != null && level.sun != null)
            {
                int active = level.sun.gameObject.activeSelf ? 1 : 0;
                if (sunActiveSeen >= 0 && active != sunActiveSeen) sunFlips++;
                sunActiveSeen = active;
            }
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
            if (prewarmAttempted || Application.isBatchMode || settings == null ||
                !(settings.Enabled.Value || settings.TerrainDetailEnabled.Value))
                return;
            if (settings.Enabled.Value && settings.CinematicCloudsEnabled.Value)
                WeatherVolumeDressing.WarmNoise();
            if (!settings.TerrainDetailEnabled.Value && !settings.OceanWavesEnabled.Value && !settings.TerrainRainEnabled.Value &&
                !(settings.CanopyRainEnabled.Value && settings.CanopyShaderEnabled.Value))
                return;
            prewarmAttempted = true;
            try
            {
                long ms = CanopyShaderBundle.Prewarm();
                logger?.LogInfo("[Weather] Shader prewarm: targeted blits took " + ms + " ms.");
            }
            catch (Exception e)
            {
                logger?.LogWarning("[Weather] Shader prewarm failed: " + e.Message);
            }
        }

        private void LogCanopyShaderOnce(string message)
        {
            if (canopyShaderLogged) return;
            canopyShaderLogged = true;
            logger?.LogInfo("[Weather] " + message);
        }

        private float EffectiveRainIntensity()
        {
            if (forcedRainIntensity.HasValue) return Mathf.Clamp01(forcedRainIntensity.Value);
            return Field != null ? localRainIntensity : WeatherForecast.RainIntensityFromConditions(currentConditions);
        }

        private static WeatherKey PlaceOpening(WeatherKey key) =>
            TapeCuts.Place(key);

        private WeatherKey NewFieldKey(float epoch, bool dynamic, byte missionClass, uint seed, byte climate)
        {
            return new WeatherKey(seed, epoch, dynamic, missionClass,
                sets: fieldKey?.Sets ?? 0, layoutSalt: fieldKey?.LayoutSalt ?? 0,
                hasAnchor: fieldKey != null && fieldKey.HasAnchor,
                anchorX: fieldKey?.AnchorX ?? 0f, anchorZ: fieldKey?.AnchorZ ?? 0f,
                openingBase: WeatherKey.QuantiseOpeningBase(baselineCloudHeight),
                headingDeg: WeatherKey.HeadingFromWind(baselineWindVelocity.x, baselineWindVelocity.z, baselineWindSpeed, seed),
                systemSpeed: TapePace.Speed(settings.Pace.Value, baselineWindSpeed), climate: climate);
        }

        private void UpdateField(float missionTime)
        {
            fieldUpdated = false;
            if (!fieldReady || fieldKey == null || Time.unscaledTime < nextFieldUpdate) return;
            if (GameplayUI.GameIsPaused && field.IsBuilt) return;
            nextFieldUpdate = Time.unscaledTime + 1f;

            bool wantDynamic = consoleAuto || settings.TapeMoves.Value;
            float wantSpeed = TapePace.Speed(settings.Pace.Value, baselineWindSpeed);
            if (GameAccess.IsServer() && !isManualOverride && TapeReconcile.Needed(fieldKey, wantDynamic, wantSpeed))
            {
                fieldKey = TapeSwitch.Held(fieldKey, fieldKey.Rebased(missionTime, wantDynamic, wantSpeed));
                lastForecastSampleTime = -999f;
                BroadcastSync(missionTime);
            }

            LevelInfo level = LevelInfo.i;
            field.Build(fieldKey, missionTime, fieldSpan.x * 0.5f, fieldSpan.y * 0.5f,
                level != null ? level.timeOfDay : 12f);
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
            network.Broadcast(message);
        }

        public void ApplyNetworkSync(WeatherSyncMessage message)
        {
            if (GameAccess.IsServer()) return;
            syncSeen++;
            WeatherKey key = WeatherKeyWire.ToKey(WeatherSyncKey.Read(message), WarnOnce);
            bool haveClock = MissionTimeSource.TryNow(out float localTime);
            switch (SyncGate.Decide(false, baselineCaptured, key.Dynamic, haveClock, localTime, message.MissionTimeSeconds))
            {
                case SyncDecision.Buffer:
                    pendingSync.Hold(message);
                    syncBuffered++;
                    return;
                case SyncDecision.Ignore:
                    syncIgnored++;
                    WarnOnce("a moving weather key from a host whose mission clock is more than 10 s away was ignored");
                    return;
            }
            syncAdopted++;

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
            forcedRainIntensity = message.ForcedRain >= 0f ? message.ForcedRain : (float?)null;
        }

        private readonly HashSet<string> warned = new HashSet<string>();

        private void WarnOnce(string text)
        {
            if (warned.Add(text)) logger?.LogWarning("[Weather] " + text);
        }

        private void UpdateNativeTargets()
        {
            if (!fieldUpdated || !field.IsBuilt) return;
            var baseline = new NativeBaseline(baselineWindVelocity.x, baselineWindVelocity.y, baselineWindVelocity.z, baselineWindTurbulence,
                settings.MinConditions.Value, settings.MaxConditions.Value, settings.WindVariability.Value, settings.TurbulenceMultiplier.Value);
            NativeValues values;
            if (GameAccess.IsServer()) values = NativeWeather.Server(field, baseline);
            else
            {
                if (!ownNatives && targetsReady)
                {
                    baseline = NativeWeather.MissionFromTargets(field.Regional(), baseline, targetWind.x, targetWind.z, targetTurbulence);
                    baselineWindVelocity = new Vector3(baseline.WindX, baseline.WindY, baseline.WindZ);
                    baselineWindTurbulence = baseline.Turbulence;
                }
                Vector2 aircraft = AircraftPosition();
                values = NativeWeather.Client(field, fieldPosition.x, fieldPosition.y, aircraft.x, aircraft.y, baseline);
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
            WriteNative(level, force, skybox);
            if (ModuleServices.TryGet(out NativeWeatherOverride apply)) apply(level);
        }

        private void WriteNative(LevelInfo level, bool force, bool skybox)
        {
            if (!baselineCaptured) return;
            level.conditions = Mathf.Min(NativeWeather.ConditionsCap, currentConditions);
            level.cloudHeight = currentCloudHeight;
            level.windVelocity = currentWind;
            level.windSpeed = new Vector3(currentWind.x, 0f, currentWind.z).magnitude;
            level.windTurbulence = currentTurbulence;
            if (!skybox) return;
            lastSkyboxUpdateTime = Time.unscaledTime;
            try
            {
                level.UpdateSkybox(force);
            }
            catch (Exception ex)
            {
                logger?.LogDebug("UpdateSkybox exception: " + ex.Message);
            }
        }

        private bool RequireClock(string what, out float time)
        {
            if (MissionTimeSource.TryNow(out time)) return true;
            logger?.LogWarning("[Weather] " + what + " refused: no valid mission clock yet.");
            return false;
        }

        internal void ResendSync()
        {
            if (!GameAccess.IsServer() || fieldKey == null || !MissionTimeSource.TryNow(out float missionTime)) return;
            BroadcastSync(missionTime);
        }

        public bool SetManualOverride(float conditions, float cloudHeight, float? forcedRain = null, bool snapImmediate = true)
        {
            if (!IsCaptured || !RequireClock("manual override", out float missionTime)) return false;
            isManualOverride = true;
            forcedRainIntensity = forcedRain;

            fieldKey = PlaceOpening(ForceWeatherMap.Key(fieldKey, missionTime, null, conditions, cloudHeight, null, null));
            fieldReady = true;
            nextFieldUpdate = 0f;
            lastForecastSampleTime = -999f;
            if (snapImmediate) SnapNatives(missionTime);
            BroadcastSync(missionTime);

            RegimeSnapshot reg = RegimeSnapshot.FromConditions(Mathf.Clamp01(conditions));
            NotifyPlayer(reg.Name, forcedRain);
            return true;
        }

        private void SnapNatives(float missionTime)
        {
            LevelInfo level = LevelInfo.i;
            if (level == null) return;
            UpdateField(missionTime);
            UpdateNativeTargets();
            if (targetsReady) SnapToTargets(level);
        }

        public void ClearManualOverride()
        {
            if (fieldKey == null || !RequireClock("resume", out float missionTime)) return;
            isManualOverride = false;
            forcedRainIntensity = null;

            bool wasPinned = fieldKey.SkyPin < SkyLibrary.Count;
            WeatherKey resumed = TapeSwitch.Held(fieldKey, fieldKey.Rebased(missionTime, consoleAuto || settings.TapeMoves.Value,
                TapePace.Speed(settings.Pace.Value, baselineWindSpeed)));
            fieldKey = wasPinned ? PlaceOpening(resumed.WithSkyPin(WeatherKey.None)) : resumed;
            nextFieldUpdate = 0f;
            lastForecastSampleTime = -999f;
            BroadcastSync(missionTime);

            NotifyPlayer("CHANGING WEATHER RESUMED", null);
        }

        private float NextMarkerKm()
        {
            WeatherField f = Field;
            if (f == null || f.TapeSource == null || f.TapeSource.Markers.Count == 0) return -1f;
            float s = f.Frame.S(0f, 0f), best = float.MaxValue;
            foreach (TapeMarker m in f.TapeSource.Markers.Items) best = Mathf.Min(best, Mathf.Abs(m.S - s));
            return best * 0.001f;
        }

        private int LocalMarkerKind()
        {
            WeatherField f = Field;
            if (f == null || f.TapeSource == null) return -1;
            float s = f.Frame.S(fieldPosition.x, fieldPosition.y);
            foreach (TapeMarker m in f.TapeSource.Markers.Items) if (Mathf.Abs(m.S - s) < 40000f) return (int)m.Kind;
            return -1;
        }

        internal bool CanCommand => GameAccess.IsServer();

        internal bool PinSky(byte sky)
        {
            if (!CanCommand || fieldKey == null || !MissionTimeSource.TryNow(out float now)) return false;
            if (sky != WeatherKey.None && sky >= SkyLibrary.Count) return false;
            if (sky == WeatherKey.None) { ResumeChanging(); return true; }
            isManualOverride = true;
            fieldKey = PlaceOpening(fieldKey.Rebased(now, false).WithSkyPin(sky));
            RekeyAndSync(now);
            NotifyPlayer("SKY " + (sky + 1) + " " + SkyLibrary.Get(sky).Name.ToUpperInvariant(), forcedRainIntensity);
            return true;
        }

        internal void ResumeChanging()
        {
            if (!CanCommand) return;
            consoleAuto = true;
            ClearManualOverride();
        }

        internal bool ApplyScenario(WeatherScenario scenario)
        {
            if (!CanCommand || fieldKey == null || !MissionTimeSource.TryNow(out float now)) return false;
            consoleAuto = scenario == WeatherScenario.ResetAll;
            isManualOverride = !consoleAuto;
            forcedRainIntensity = null;
            Camera camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
            float x = 0f, z = 0f;
            Vector3 forward = Vector3.forward;
            if (camera != null)
            {
                GlobalPosition here = camera.transform.GlobalPosition();
                x = here.x; z = here.z;
                forward = camera.transform.forward;
            }

            fieldKey = PlaceOpening(WeatherScenarios.Apply(scenario, fieldKey.Rebased(now, false),
                camera != null, x, z, forward.x, forward.z));
            RekeyAndSync(now);
            NotifyPlayer(consoleAuto ? "MISSION WEATHER" : "SCENARIO " + scenario.ToString().ToUpperInvariant(), forcedRainIntensity);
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
            KeyCode key = settings.ConsoleKey.Value;
            if (key == KeyCode.None || !Input.GetKeyDown(key)) return false;
            return !settings.ConsoleKeyRequiresCtrl.Value ||
                   Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        }

        private void ToggleConsole()
        {
            if (console != null && console.IsOpen) { console.Close(); return; }
            if (LevelInfo.i == null) return;
            if (console == null)
            {
                var adapter = new MetOfficeAdapter(this);
                console = MetOfficeWindow.Create(transform, adapter, adapter);
            }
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
                : (isManualOverride ? "HELD BY WEATHER CONSOLE" : "CHANGING WEATHER");

            logger?.LogInfo($"[WeatherConsole] {title} ({detail})");

            if (ModuleServices.TryGet(out IHudBoard hud) && hud != null)
            {
                hud.Notice("weather", HudTone.Info, $"ENV: {title.ToUpper()}", detail);
            }
        }
    }
}
