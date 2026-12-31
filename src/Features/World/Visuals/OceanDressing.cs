using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Patches;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Visuals;

/// <summary>
/// Replaces the game's sea with waves that follow wind and storms, with whitecaps, foam and ship wakes; local to each
/// player, gives wave height and restores the old water.
/// </summary>
internal sealed class OceanDressing : ILateTickRunner, ISceneService, IClientEffect, ISeaSurfaceSampler, IDisposable
{
    internal static float ForcedWind = -1f;
    internal static float ReflectionGain = 1.12f, ScatterGain = 0.72f, GustContrast = 0.50f;
    internal static float DisplaceStart = 900f, DisplaceEnd = 2200f;

    internal static Color CalmDeep = new Color(0.0045f, 0.052f, 0.130f), StormDeep = new Color(0.03f, 0.065f, 0.08f);
    internal static Color ScatterColour = new Color(0.1f, 0.55f, 0.48f), FoamTint = new Color(0.93f, 0.96f, 0.98f);

    private const int Waves = SeaState.WaveCount, CalmSlots = 8, StormCoreSlots = 4;
    private const double Anchor = 2048.0, Tau = Math.PI * 2.0;
    private const int FoamSize = 96, FoamSweepCells = 144;
    private const float FoamCellMetres = 36f, FoamUpdateInterval = 1f / 15f;

    private static readonly Color CalmGrazing = new Color(0.007f, 0.072f, 0.155f, 1f), StormGrazing = new Color(0.026f, 0.062f, 0.078f, 1f);
    private static readonly Color CalmShadow = new Color(0.002f, 0.024f, 0.068f, 1f), StormShadow = new Color(0.012f, 0.028f, 0.038f, 1f);
    private static readonly Color CalmShallow = new Color(0.04f, 0.34f, 0.36f, 1f), StormShallow = new Color(0.06f, 0.17f, 0.16f, 1f);

    private static readonly int WavesId = Shader.PropertyToID("_Waves"), PhaseId = Shader.PropertyToID("_WavePhase"),
        AnchorId = Shader.PropertyToID("_OceanAnchor"), DispId = Shader.PropertyToID("_OceanDisp"), WindId = Shader.PropertyToID("_OceanWind"),
        SeaId = Shader.PropertyToID("_OceanSea"), Sea2Id = Shader.PropertyToID("_OceanSea2"), ShoreId = Shader.PropertyToID("_OceanShore"),
        DeepId = Shader.PropertyToID("_OceanDeep"), DeepGrazingId = Shader.PropertyToID("_OceanDeepGrazing"),
        ShadowTintId = Shader.PropertyToID("_OceanShadowTint"), ShallowId = Shader.PropertyToID("_OceanShallow"),
        ScatterId = Shader.PropertyToID("_OceanScatter"), FoamTintId = Shader.PropertyToID("_OceanFoamTint"),
        AmbientId = Shader.PropertyToID("_OceanAmbient"), FogColourId = Shader.PropertyToID("_OceanFogColor"), FogId = Shader.PropertyToID("_OceanFog"),
        WeatherId = Shader.PropertyToID("_OceanWeather"), Weather2Id = Shader.PropertyToID("_OceanWeather2"),
        FlashAId = Shader.PropertyToID("_OceanFlashA"), FlashBId = Shader.PropertyToID("_OceanFlashB"),
        WeatherMapId = Shader.PropertyToID("_OceanWeatherMap"), WeatherProfileId = Shader.PropertyToID("_OceanWeatherProfile"),
        WeatherSpanId = Shader.PropertyToID("_OceanWeatherSpan"),
        CalmId = Shader.PropertyToID("_OceanCalm"), CalmDirId = Shader.PropertyToID("_OceanCalmDir"),
        WashId = Shader.PropertyToID("_OceanWash"), WashDirId = Shader.PropertyToID("_OceanWashDir"),
        WakeSegId = Shader.PropertyToID("_OceanWakeSeg"), WakeMetaId = Shader.PropertyToID("_OceanWakeMeta"), WakeCountId = Shader.PropertyToID("_OceanWakeCount"),
        StormMetaId = Shader.PropertyToID("_OceanStormMeta"), StormDeepId = Shader.PropertyToID("_OceanStormDeep"), StormCoreId = Shader.PropertyToID("_OceanStormCore"),
        FoamFieldId = Shader.PropertyToID("_OceanFoamField"), FoamFieldTexId = Shader.PropertyToID("_OceanFoamFieldTex"),
        SkyId = Shader.PropertyToID("_OceanSky"), PaintedId = Shader.PropertyToID("_OceanPainted"), MacroId = Shader.PropertyToID("_macro_basecolor"),
        RippleNormalId = Shader.PropertyToID("_RippleNormal"), FoamTexId = Shader.PropertyToID("_FoamTex"),
        GustTexId = Shader.PropertyToID("_GustTex");

    private static readonly int[] LayerIds =
    {
        Shader.PropertyToID("_RippleA"), Shader.PropertyToID("_RippleB"), Shader.PropertyToID("_FoamUV"),
        Shader.PropertyToID("_StreakUV"), Shader.PropertyToID("_GustUV"), Shader.PropertyToID("_RippleC"),
    };
    // Mutually prime scales and irrational angles break periodic diamond tiling across ripple layers; the streaks draw on Ocean.shader's FoamLace, whose tile is 2048 m.
    private static readonly float[] Tile = { 9.7f, 29.3f, 47.3f, 2048f, 2410f, 97.1f };
    private static readonly float[] Weight = { 0.68f, 0.78f, 1f, 1f, 1f, 0.46f };
    private static readonly float[] Drift = { 0.9f, 1.6f, 1.2f, 3f, -1f, 2.5f };
    private static readonly float[] Turn = { 0f, 1.00f, 0f, 0f, 0f, -0.648f };
    private static readonly bool[] WindAligned = { true, true, false, true, false, true };
    private const int StreakLayer = 3;
    private const double StreakStretch = 0.05;   // the foam threads' length against their width; Ocean.shader's row

    // Wide asymmetric cross-sea directional spreads prevent symmetric wind-wave beating (horizontal corduroy specular
    // bars when looking upwind/downwind) while preserving SeaState.Wavelength's calibrated JONSWAP spectrum energy.
    private static readonly float[] CrossAngleSpreads =
    {
        -34f, 19f, -14f, 41f, -46f, 37f, -24f, 58f,
        -53f, 16f, -38f, 49f, -61f, 29f, -17f, 43f,
    };

    private static double WaveLength(int i) => SeaState.Wavelength(i);

    private static float WaveSpread(int i) =>
        (uint)i < (uint)CrossAngleSpreads.Length ? CrossAngleSpreads[i] : SeaState.DirectionOffset(i);

    private WeatherSettings settings;
    private BepInEx.Configuration.ConfigFile subscribedConfig;
    private bool cachedEnabled, cachedWaves, cachedSpray, cachedInteractions, cachedWeatherAllowed = true;
    private WeatherManager weatherManager;
    private ManualLogSource logger;
    private readonly SeaSpray spray = new SeaSpray();

    private Material water;
    private Shader vanillaShader, attachedShader;
    private MapEntry cachedMapEntry;
    private Texture cachedMacroPicture;
    private int vanillaQueue;
    private MeshFilter plane;
    private Mesh vanillaMesh, disc;
    private Transform underlay;
    private Vector3 underlayHome;
    private bool attached, failed, loggedAttachFailure, sprayPrewarmed;
    private float nextAttachRetry;

    private readonly float[] amplitude = new float[Waves], stormAmplitude = new float[Waves];
    private readonly float[] targetBaseAmplitude = new float[Waves], targetStormAmplitude = new float[Waves];
    private int cachedBaseWindQ = int.MinValue, cachedStormWindQ = int.MinValue;
    private readonly float[] targetDirectionDeg = new float[Waves];
    private readonly float[] spread = new float[Waves];
    private readonly double[] phase = new double[Waves];
    private readonly Vector2[] direction = new Vector2[Waves];
    private readonly Vector4[] waves = new Vector4[Waves], wavePhase = new Vector4[Waves];
    private readonly OceanSwellMemory baseSwell = new OceanSwellMemory(), stormSwell = new OceanSwellMemory();
    private readonly OceanClock clock = new OceanClock();
    private readonly OceanWaveField waveField = new OceanWaveField();
    private readonly OceanFoamField foamField = new OceanFoamField(FoamSize, FoamCellMetres);
    private readonly OceanWakeTrail wakeTrail = new OceanWakeTrail();
    private readonly Vector4[] wakeSegs = new Vector4[OceanWakeTrail.MaxSegments];
    private readonly Vector4[] wakeMeta = new Vector4[OceanWakeTrail.MaxSegments];
    private int wakeSegCount;
    private float lastCloudShade;
    private Texture2D foamTexture;
    private byte[] foamBytes;
    private int foamCursor, foamTick, foamUploadedVersion = -1;
    private float foamTimer, foamDrift, sampleStormBlend, lastForcedWind = -1f;
    private readonly Vector4[] calm = new Vector4[CalmSlots], calmGlobal = new Vector4[CalmSlots], calmDir = new Vector4[CalmSlots];
    private readonly Ship[] calmShips = new Ship[CalmSlots];
    private readonly float[] calmDistance = new float[CalmSlots];
    private readonly Vector4[] stormCoresGlobal = new Vector4[StormCoreSlots], stormCores = new Vector4[StormCoreSlots];
    private readonly Vector4[] wash = new Vector4[4], washDir = new Vector4[4];
    private readonly Vector3[] splashFoamEvents = new Vector3[WaterSplashRing.Capacity];
    private byte activeOceanTier = 2;
    private readonly double[] offsetU = new double[6], offsetV = new double[6];
    private readonly Vector3[] up = { Vector3.up };
    private readonly Color[] skyIrradiance = new Color[1];
    private double anchorX, anchorZ, sprayLead;   // sprayLead: how far the flying spray has run ahead of the streaks, in their tiles
    private bool anchored, headed, mapSeaOpened, cookieOn;
    private float seaWind = -1f, ambientWind = -1f, stormPeakWind = -1f, maxStormCoreStrength;
    private float baseDeg, swellDeg, nextShips, nextLight, renderTime, probeMips, lastStormIntensity;
    private Vector2 lastWindVec;
    private Vector4 lastFlashA, lastFlashB;
    private int calmCount, shipWakeCount, stormCoreCount;

    internal float WaveHeight { get; private set; }
    internal bool EnhancedInteractions { get; set; } = true;
    private bool Interactions => EnhancedInteractions && activeOceanTier >= 2 &&
        attached && water != null && attachedShader != null && water.shader == attachedShader;

    public string EffectId => "ocean";

    internal void Configure(WeatherSettings weatherSettings, WeatherManager manager, ManualLogSource log)
    {
        UnsubscribeSettings();
        settings = weatherSettings;
        weatherManager = manager;
        logger = log;
        if (settings != null && settings.Enabled != null)
        {
            subscribedConfig = settings.Enabled.ConfigFile;
            if (subscribedConfig != null) subscribedConfig.SettingChanged += OnSettingChanged;
        }
        MissionProfile.Changed += OnProfileChanged;
        RefreshCachedSettings();
        OnProfileChanged();
    }

    private void OnProfileChanged() => cachedWeatherAllowed = MissionProfile.AllowsModule("weather");

    private void OnSettingChanged(object sender, BepInEx.Configuration.SettingChangedEventArgs args)
    {
        string section = args?.ChangedSetting?.Definition?.Section;
        if (section == "Weather") RefreshCachedSettings();
    }

    private void UnsubscribeSettings()
    {
        if (subscribedConfig != null)
        {
            subscribedConfig.SettingChanged -= OnSettingChanged;
            subscribedConfig = null;
        }
        MissionProfile.Changed -= OnProfileChanged;
    }

    private void RefreshCachedSettings()
    {
        if (settings == null)
        {
            cachedEnabled = cachedWaves = cachedSpray = cachedInteractions = false;
            return;
        }
        cachedEnabled = settings.Enabled.Value;
        cachedWaves = settings.OceanWavesEnabled.Value;
        cachedSpray = settings.SeaSprayEnabled.Value;
        cachedInteractions = settings.OceanInteractionsEnabled.Value;
    }

    public void ResetForScene()
    {
        ReleaseFx();
        failed = false;
        nextAttachRetry = 0f;
        loggedAttachFailure = false;
        SurfaceShaderBundle.ResetFailed();
        CanopyShaderBundle.ResetFailed();
        seaWind = ambientWind = stormPeakWind = -1f;
        maxStormCoreStrength = lastStormIntensity = 0f;
        lastWindVec = Vector2.zero;
        lastFlashA = lastFlashB = Vector4.zero;
        headed = anchored = mapSeaOpened = false;
        calmCount = stormCoreCount = shipWakeCount = 0;
        WaveHeight = 0f;
        baseSwell.Reset();
        stormSwell.Reset();
        clock.Reset(0.0);
        waveField.Clear();
        foamField.Clear();
        wakeTrail.Clear();
        wakeSegCount = 0;
        lastCloudShade = 0f;
        foamCursor = 0;
        foamTimer = foamDrift = 0f;
        foamUploadedVersion = -1;
        sampleStormBlend = 0f;
        lastForcedWind = -1f;
        cachedBaseWindQ = cachedStormWindQ = int.MinValue;
        Array.Clear(calmShips, 0, calmShips.Length);
        Array.Clear(stormCoresGlobal, 0, stormCoresGlobal.Length);
        Array.Clear(stormCores, 0, stormCores.Length);
        nextShips = nextLight = 0f;
        if (!Application.isBatchMode && settings != null && cachedEnabled && FxBus.Profile.SeaSprayEnabled && !sprayPrewarmed)
        {
            SeaSpray.Prewarm();
            sprayPrewarmed = true;
        }
    }

    public float WaveHeightAt(Vector3 localPosition)
    {
        if (!attached) return 0f;
        GlobalPosition at = localPosition.ToGlobalPosition();
        // shortcut: omits non-readable _macro_depth shore fade and vertex kept fade; add if CPU seabed depth map is exposed.
        float height = waveField.SampleHeight(at.x, at.z, sampleStormBlend);
        if (Interactions)
        {
            for (int i = 0; i < calmCount; i++)
            {
                Vector4 c = calmGlobal[i], d = calmDir[i];
                if (c.w <= 0.5f) continue;
                height *= SeaState.HullCalm(at.x - c.x, at.z - c.y, d.x, d.y, d.z, c.z, c.w);
            }
        }
        return Scalar.IsFinite(height) ? height : 0f;
    }

    public void Dispose()
    {
        UnsubscribeSettings();
        ReleaseFx();
        SeaSpray.ReleaseShared();
        if (foamTexture != null) UnityEngine.Object.Destroy(foamTexture);
        foamTexture = null;
        if (disc != null) UnityEngine.Object.Destroy(disc);
        disc = null;
        foamBytes = null;
        settings = null;
        weatherManager = null;
        logger = null;
    }

    public void ReleaseFx()
    {
        Release();
        spray.Reset();
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["oceanActive"] = attached;
        state["oceanSeaWind"] = seaWind;
        state["oceanWaveHeight"] = WaveHeight;
        state["oceanShips"] = calmCount;
        state["sprayParticles"] = spray.Particles;
        state["wakeParticles"] = spray.WakeParticles;
        state["spindriftParticles"] = spray.SpindriftParticles;
        state["sprayWashes"] = spray.WashCount;
        state["shipWakes"] = shipWakeCount;
        state["oceanStormCores"] = stormCoreCount;
        state["oceanFoamVersion"] = foamUploadedVersion;
        state["oceanFoamEnabled"] = EnhancedInteractions && foamTexture != null && foamUploadedVersion >= 0;
    }

    public void LateTick(float dtFrame)
    {
        if (Application.isBatchMode || settings == null) return;
        LevelInfo level = LevelInfo.i;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        GameState state = GameManager.gameState;
        if (!cachedEnabled || WeatherState.Airless || !cachedWeatherAllowed || level == null || camera == null ||
            !OceanAttachPolicy.CanAttach(
                state == GameState.Encyclopedia,
                state == GameState.Menu,
                state == GameState.Uninitialized,
                state == GameState.ServerWaiting))
        {
            ReleaseFx();
            return;
        }
        float dt = Time.deltaTime;
        ref readonly VisualProfile profile = ref FxBus.Profile;
        activeOceanTier = profile.OceanTier;
        bool wantSpray = profile.SeaSprayEnabled;
        if (!profile.OceanWavesEnabled)
        {
            spray.Tick(camera, Datum.LocalSeaY, WaveHeight, lastStormIntensity, lastWindVec, lastFlashA, lastFlashB,
                calmShips, calmCount, wantSpray, dt, this, lastCloudShade);
            if (attached) Release();
            failed = false;
            nextAttachRetry = 0f;
            loggedAttachFailure = false;
            return;
        }
        if (!Attach(level))
        {
            spray.Tick(camera, Datum.LocalSeaY, 0f, 0f, lastWindVec, Vector4.zero, Vector4.zero,
                calmShips, 0, wantSpray, dt, this, 0f);
            Release();
            return;
        }
        Drive(level, camera, dt);
        spray.Tick(camera, Datum.LocalSeaY, WaveHeight, lastStormIntensity, lastWindVec, lastFlashA, lastFlashB,
            calmShips, calmCount, wantSpray, dt, this, lastCloudShade);
    }

    private bool Attach(LevelInfo level)
    {
        if (attached) return water != null;
        if (failed && Time.unscaledTime < nextAttachRetry) return false;
        Shader shader = CanopyShaderBundle.GetOceanShader();
        if (shader == null)
        {
            SurfaceShaderBundle.ResetFailed();
            CanopyShaderBundle.ResetFailed();
            failed = true;
            nextAttachRetry = Time.unscaledTime + 5f;
            if (!loggedAttachFailure)
            {
                loggedAttachFailure = true;
                logger?.LogWarning("[Weather] Ocean shader unavailable; the game's own water stays.");
            }
            return false;
        }
        MeshRenderer renderer = level.ocean != null ? level.ocean.GetComponent<MeshRenderer>() : null;
        if (renderer == null || renderer.sharedMaterial == null) return false;
        water = renderer.sharedMaterial;

        Texture ripple = null, foam = null, gust = null;
        foreach (string name in water.GetTexturePropertyNames())
        {
            Texture t = water.GetTexture(Shader.PropertyToID(name));
            if (t == null) continue;
            if (t.name == "waves_n") ripple = t;
            else if (t.name == "whitecaps") foam = t;
            else if (t.name == "waves_displacement") gust = t;
        }
        vanillaShader = water.shader;
        attachedShader = shader;
        vanillaQueue = water.renderQueue;
        water.shader = shader;
        water.renderQueue = vanillaQueue;
        if (ripple != null) water.SetTexture(RippleNormalId, ripple);
        if (foam != null) water.SetTexture(FoamTexId, foam);
        if (gust != null) water.SetTexture(GustTexId, gust);
        if (foamTexture == null)
        {
            foamBytes = new byte[FoamSize * FoamSize];
            foamTexture = new Texture2D(FoamSize, FoamSize, TextureFormat.R8, false, true)
            {
                name = "BoscaliOceanFoam",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
        }
        water.SetTexture(FoamFieldTexId, foamTexture);
        cachedMapEntry = MapCatalog.Loaded();
        cachedMacroPicture = cachedMapEntry != null ? water.GetTexture(MacroId) : null;
        underlay = level.ocean.transform.Find("oceanUnderlay");
        if (underlay != null) underlayHome = MapTerrain.SheetHome(underlay);
        plane = level.ocean.GetComponent<MeshFilter>();
        if (plane != null)
        {
            vanillaMesh = plane.sharedMesh;
            if (disc == null) disc = BuildDisc();
            plane.sharedMesh = disc;
        }
        attached = true;
        failed = false;
        loggedAttachFailure = false;
        nextLight = 0f;
        RenderPipelineManager.beginContextRendering += UploadAir;
        logger?.LogInfo($"[Weather] Ocean attached (ripples {ripple != null}, foam {foam != null}, gusts {gust != null}).");
        return true;
    }

    private void Release()
    {
        WaveHeight = 0f;
        if (!attached) return;
        RenderPipelineManager.beginContextRendering -= UploadAir;
        calmCount = 0;
        shipWakeCount = 0;
        stormCoreCount = 0;
        maxStormCoreStrength = lastStormIntensity = 0f;
        seaWind = ambientWind = stormPeakWind = -1f;
        lastWindVec = Vector2.zero;
        lastFlashA = lastFlashB = Vector4.zero;
        nextShips = 0f;
        Array.Clear(calmShips, 0, calmShips.Length);
        Array.Clear(stormCoresGlobal, 0, stormCoresGlobal.Length);
        Array.Clear(stormCores, 0, stormCores.Length);
        foamField.Clear();
        wakeTrail.Clear();
        wakeSegCount = 0;
        lastCloudShade = 0f;
        foamCursor = 0;
        foamTimer = foamDrift = 0f;
        foamUploadedVersion = -1;
        if (water != null && vanillaShader != null)
        {
            water.SetFloat(WakeCountId, 0f);
            water.shader = vanillaShader;
            water.renderQueue = vanillaQueue;
        }
        if (underlay != null) underlay.localPosition = underlayHome;
        if (plane != null) plane.sharedMesh = vanillaMesh;
        attached = false;
        water = null;
        attachedShader = null;
        cachedMapEntry = null;
        cachedMacroPicture = null;
        underlay = null;
        plane = null;
        vanillaMesh = null;
    }

    private static Mesh BuildDisc()
    {
        SeaState.Disc(out float[] xz, out int[] triangles);
        var vertices = new Vector3[xz.Length / 2];
        for (int i = 0; i < vertices.Length; i++) vertices[i] = new Vector3(xz[2 * i], 0f, xz[2 * i + 1]);
        var mesh = new Mesh { name = "BoscaliOceanDisc", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32, vertices = vertices };
        mesh.SetTriangles(triangles, 0);
        mesh.UploadMeshData(true);
        return mesh;
    }

    private void Drive(LevelInfo level, Camera camera, float dt)
    {
        GlobalPosition eye = camera.transform.position.ToGlobalPosition();
        Vector3 wind = level.windVelocity;
        float windSpeed = new Vector2(wind.x, wind.z).magnitude;

        WeatherViewSample sky = default;
        bool hasSky = weatherManager != null && weatherManager.TrySampleView(eye.x, eye.z, out sky);
        float localGust = weatherManager != null ? weatherManager.LocalWeather.Gust : 0f;
        float stormCore = weatherManager != null ? weatherManager.LocalWeather.CoreDepth : 0f;
        // A map's own story can hold the sea up everywhere, under its breaks too. It has blown for days, so the first look at it is full grown.
        float mapSea = weatherManager != null && weatherManager.LiveKey != null ? weatherManager.LiveKey.StorySeaWind : 0f;
        bool openMapSea = mapSea > 0f && !mapSeaOpened;
        if (openMapSea)
        {
            mapSeaOpened = true;
            seaWind = ambientWind = stormPeakWind = -1f;
        }
        float target = ForcedWind >= 0f ? ForcedWind : Mathf.Max(mapSea,
            hasSky ? SeaState.SeaWind(windSpeed, sky.Cover, sky.Rain01, stormCore, localGust)
            : SeaState.SeaWindFromConditions(windSpeed, level.conditions));
        seaWind = ForcedWind >= 0f ? target : SeaState.Ease(seaWind, target, dt);

        double sceneTime = Time.timeSinceLevelLoadAsDouble;
        float waveDt = clock.Advance(sceneTime, 0.25f);
        renderTime = (float)clock.Now;

        float windDeg = windSpeed > 0.3f ? Mathf.Atan2(wind.x, wind.z) * Mathf.Rad2Deg : baseDeg;
        if (!headed)
        {
            baseDeg = windDeg;
            swellDeg = windDeg + 32f;
            for (int i = 0; i < Waves; i++)
            {
                spread[i] = WaveSpread(i);
                phase[i] = OceanSpectrum.InitialPhase(i);
            }
            headed = true;
        }
        else
        {
            baseDeg = Mathf.MoveTowardsAngle(baseDeg, windDeg, 0.2f * dt);
            swellDeg = Mathf.MoveTowardsAngle(swellDeg, windDeg + 32f, 0.05f * dt);
        }
        for (int i = 0; i < Waves; i++)
            targetDirectionDeg[i] = (i < SeaState.SwellCount ? swellDeg : baseDeg) + spread[i];

        if (Time.unscaledTime >= nextShips)
        {
            nextShips = Time.unscaledTime + 0.5f;
            FindShips(camera);
            if (weatherManager != null)
                stormCoreCount = weatherManager.FillOceanStormCores(eye.x, eye.z, 75000f, stormCoresGlobal, out maxStormCoreStrength);
            else
            {
                stormCoreCount = 0;
                maxStormCoreStrength = 0f;
            }
        }

        bool spatialWeather = weatherManager != null && weatherManager.OceanWeatherSpan > 1f && ForcedWind < 0f;
        float bgCover = weatherManager != null ? weatherManager.LocalWeather.BackgroundCover : (hasSky ? sky.Cover : level.conditions);
        float ambientTarget = ForcedWind >= 0f ? ForcedWind : Mathf.Max(mapSea, SeaState.AmbientSeaWind(windSpeed, bgCover));
        ambientWind = ForcedWind >= 0f ? ambientTarget : SeaState.Ease(ambientWind, ambientTarget, dt);
        float stormPeakTarget = ForcedWind >= 0f ? ForcedWind : SeaState.StormPeakWind(ambientWind, maxStormCoreStrength, target);
        stormPeakWind = ForcedWind >= 0f || stormPeakWind < 0f
            ? stormPeakTarget
            : Mathf.MoveTowards(stormPeakWind, stormPeakTarget, 4f * dt);

        float baseSpectrumWind = spatialWeather ? ambientWind : seaWind;
        float stormSpectrumWind = spatialWeather ? Mathf.Max(stormPeakWind, seaWind) : seaWind;
        bool hasDualSpectrum = spatialWeather && stormSpectrumWind > baseSpectrumWind + 0.05f;

        int baseWindQ = (int)Mathf.Round(baseSpectrumWind * 4f);
        int stormWindQ = (int)Mathf.Round(stormSpectrumWind * 4f);
        if (baseWindQ != cachedBaseWindQ)
        {
            OceanSpectrum.Fill(baseWindQ * 0.25f, targetBaseAmplitude, fetchMetres: SeaState.Fetch(baseWindQ * 0.25f));
            cachedBaseWindQ = baseWindQ;
        }
        if (hasDualSpectrum)
        {
            if (stormWindQ != cachedStormWindQ)
            {
                OceanSpectrum.Fill(stormWindQ * 0.25f, targetStormAmplitude, fetchMetres: SeaState.Fetch(stormWindQ * 0.25f));
                cachedStormWindQ = stormWindQ;
            }
        }
        else
        {
            Array.Copy(targetBaseAmplitude, targetStormAmplitude, Waves);
            cachedStormWindQ = int.MinValue;
        }

        bool forcedChanged = ForcedWind >= 0f && Mathf.Abs(ForcedWind - lastForcedWind) > 1e-4f;
        if (forcedChanged || openMapSea)
        {
            baseSwell.Snap(targetBaseAmplitude, targetDirectionDeg, baseSpectrumWind);
            stormSwell.Snap(targetStormAmplitude, targetDirectionDeg, stormSpectrumWind);
            lastForcedWind = ForcedWind;
        }
        if (!baseSwell.Initialized) baseSwell.Snap(targetBaseAmplitude, targetDirectionDeg, baseSpectrumWind);
        else baseSwell.Advance(targetBaseAmplitude, targetDirectionDeg, baseSpectrumWind, dt);
        if (!stormSwell.Initialized) stormSwell.Snap(targetStormAmplitude, targetDirectionDeg, stormSpectrumWind);
        else stormSwell.Advance(targetStormAmplitude, targetDirectionDeg, stormSpectrumWind, dt);
        for (int i = 0; i < Waves; i++)
        {
            amplitude[i] = baseSwell.Amplitudes[i];
            stormAmplitude[i] = stormSwell.Amplitudes[i];
            float deg = baseSwell.DirectionsDeg[i] * Mathf.Deg2Rad;
            direction[i] = new Vector2(Mathf.Sin(deg), Mathf.Cos(deg));
        }
        MoveAnchor(eye);

        float baseHs = SeaState.SignificantHeight(amplitude);
        float stormHs = SeaState.SignificantHeight(stormAmplitude);
        float qBase = SeaState.NormalizedSteepness(baseSpectrumWind, amplitude);
        float qStorm = SeaState.NormalizedSteepness(stormSpectrumWind, stormAmplitude);
        float camStormT = hasDualSpectrum
            ? Mathf.Clamp01((seaWind - baseSpectrumWind) / Mathf.Max(stormSpectrumWind - baseSpectrumWind, 0.05f))
            : 0f;
        sampleStormBlend = camStormT;
        WaveHeight = Mathf.Lerp(baseHs, stormHs, camStormT);

        float crest = 0f;
        waveField.Clear();
        waveField.SetActiveWaves(Waves);
        waveField.SetAnchor(anchorX, anchorZ);
        for (int i = 0; i < Waves; i++)
        {
            double length = WaveLength(i);
            double k = Tau / length;
            double omega = Math.Sqrt(9.81 * k);
            // Integrate locally around the anchor (shifted by MoveAnchor) so wind turns away from (0,0) never strobe phase.
            phase[i] = Math.IEEERemainder(phase[i] - omega * waveDt, Tau);
            crest += Mathf.Lerp(amplitude[i], stormAmplitude[i], camStormT);
            waves[i] = new Vector4(direction[i].x, direction[i].y, (float)k, amplitude[i]);
            wavePhase[i] = new Vector4((float)phase[i], qBase, (float)length, stormAmplitude[i]);
            waveField.SetWave(i, direction[i].x, direction[i].y, k, length, phase[i], amplitude[i], stormAmplitude[i], qBase, qStorm);
        }

        for (int i = 0; i < StormCoreSlots; i++)
        {
            if (i < stormCoreCount)
            {
                Vector4 c = stormCoresGlobal[i];
                stormCores[i] = new Vector4((float)(c.x - anchorX), (float)(c.y - anchorZ), c.z, c.w);
            }
            else stormCores[i] = Vector4.zero;
        }

        DriftTextures(dt);
        bool interactions = Interactions;
        for (int i = 0; i < CalmSlots; i++)
        {
            if (interactions && i < calmCount)
            {
                if (calmShips[i] != null) PlaceCalm(i, calmShips[i]);
                else calmGlobal[i] = Vector4.zero;
            }
            Vector4 c = calmGlobal[i];
            calm[i] = i < calmCount && c.w > 0f ? new Vector4((float)(c.x - anchorX), (float)(c.y - anchorZ), c.z, c.w) : Vector4.zero;
        }
        for (int i = 0; i < 4; i++)
        {
            if (i < spray.WashCount)
            {
                Vector4 w = spray.Wash[i];
                wash[i] = new Vector4((float)(w.x - anchorX), (float)(w.y - anchorZ), w.z, w.w);
                washDir[i] = spray.WashDir[i];
            }
            else { wash[i] = Vector4.zero; washDir[i] = new Vector4(0f, 1f, 1f, 0f); }
        }
        shipWakeCount = 0;
        wakeSegCount = 0;
        if (interactions) AddShipWakes(spray.WashCount, dt);
        else wakeTrail.Clear();

        if (camera.transform.position.y - Datum.LocalSeaY <= 4500f)
            UpdateFoam(dt);
        float cover = hasSky ? sky.Cover : Mathf.Clamp01(level.conditions);
        float rain = weatherManager != null ? weatherManager.LocalRainIntensity
            : hasSky ? sky.Rain01
            : WeatherForecast.RainIntensityFromConditions(level.conditions);
        float snow = weatherManager != null ? weatherManager.ViewSnow : 0f;
        float overcastShade = weatherManager != null ? weatherManager.CloudShade : 0f;
        lastCloudShade = overcastShade;
        float gustBoost = weatherManager != null
            ? Mathf.Clamp01(localGust / 15f + weatherManager.LocalWeather.Turbulence * 0.4f)
            : 0f;
        Upload(level, crest, cover, bgCover, rain, snow, overcastShade, gustBoost, stormCore,
            qStorm, hasDualSpectrum, baseSpectrumWind, stormSpectrumWind, wind);
    }

    private void MoveAnchor(GlobalPosition eye)
    {
        double ax = Math.Round(eye.x / Anchor) * Anchor, az = Math.Round(eye.z / Anchor) * Anchor;
        if (!anchored)
        {
            anchorX = ax; anchorZ = az; anchored = true;
            foamField.BindAnchor(anchorX, anchorZ);
            Array.Clear(offsetU, 0, offsetU.Length);
            Array.Clear(offsetV, 0, offsetV.Length);
            return;
        }
        double dx = ax - anchorX, dz = az - anchorZ;
        if (dx == 0 && dz == 0) return;
        for (int i = 0; i < Waves; i++)
            phase[i] = OceanWaveField.ShiftPhaseForAnchor(phase[i], Tau / WaveLength(i), direction[i].x, direction[i].y, dx, dz);
        Vector2 along = Along(StreakLayer);
        for (int t = 0; t < Tile.Length; t++)
        {
            if (WindAligned[t])
            {
                Vector2 basis = t == StreakLayer ? along : Along(t);
                offsetU[t] += (basis.x * dx + basis.y * dz) * (t == StreakLayer ? StreakStretch : 1.0) / Tile[t];
                offsetV[t] += (-basis.y * dx + basis.x * dz) / Tile[t];
            }
            else { offsetU[t] += dx / Tile[t]; offsetV[t] += dz / Tile[t]; }
            offsetU[t] -= Math.Floor(offsetU[t]);
            offsetV[t] -= Math.Floor(offsetV[t]);
        }
        anchorX = ax; anchorZ = az;
        foamField.BindAnchor(anchorX, anchorZ);
    }

    private Vector2 Along(int layer)
    {
        float rad = (baseDeg * Mathf.Deg2Rad) + Turn[layer];
        return new Vector2(Mathf.Sin(rad), Mathf.Cos(rad));
    }

    private void DriftTextures(float dt)
    {
        for (int t = 0; t < Tile.Length; t++)
        {
            float speed = Drift[t] >= 0f ? Drift[t] * Mathf.Lerp(0.5f, 1.5f, SeaState.Storminess(seaWind)) : Mathf.Max(seaWind, 2f) * 0.8f;
            Vector2 dir = Along(t);
            if (WindAligned[t]) offsetU[t] -= speed * dt * (t == StreakLayer ? StreakStretch : 1.0) / Tile[t];
            else { offsetU[t] -= dir.x * speed * dt / Tile[t]; offsetV[t] -= dir.y * speed * dt / Tile[t]; }
            offsetU[t] -= Math.Floor(offsetU[t]);
            offsetV[t] -= Math.Floor(offsetV[t]);
        }
        sprayLead -= 0.8 * seaWind * dt * StreakStretch / Tile[StreakLayer];
        sprayLead -= Math.Floor(sprayLead);
    }

    private void UpdateFoam(float dt)
    {
        if (!EnhancedInteractions || activeOceanTier < 2 || foamTexture == null) return;
        foamTimer += dt;
        if (foamTimer < FoamUpdateInterval) return;
        float step = Mathf.Min(foamTimer, 0.1f);
        foamTimer = 0f;
        Vector2 windDir = Along(0);
        float driftSpeed = Mathf.Max(seaWind, 2f);
        foamField.BindAnchor(anchorX, anchorZ);
        // Foam drifts under a metre a second over 36 m cells: five steps a second look the same as fifteen. The upload has a turn of its own.
        int turn = foamTick++ % 3;
        foamDrift += step;
        if (turn == 0)
        {
            foamField.Advance(foamDrift, windDir.x * driftSpeed, windDir.y * driftSpeed, OceanFoamMath.DecayForWind(seaWind));
            foamDrift = 0f;
        }

        int size = foamField.Size;
        int cellCount = foamField.CellCount;
        int sweepCells = activeOceanTier >= 3 ? FoamSweepCells : 96;
        int sweep = Mathf.Min(sweepCells, cellCount);
        float chop = SeaState.Steepness(seaWind);
        float revisit = step * ((float)cellCount / Mathf.Max(sweep, 1));
        // The whitecap level caps the breaker source: in a sea this light no cell can pass the 0.001 floor below,
        // so only the cursor moves on.
        if (OceanFoamMath.WhitecapLevel(seaWind) <= 0.001f)
        {
            foamCursor = (foamCursor + sweep) % cellCount;
            sweep = 0;
        }
        for (int n = 0; n < sweep; n++)
        {
            int index = foamCursor;
            foamCursor++;
            if (foamCursor >= cellCount) foamCursor = 0;
            int x = index % size, z = index / size;
            foamField.CellCenterWorld(x, z, out float wx, out float wz);
            float cellBlend = Mathf.Max(sampleStormBlend, StormBlendAt(wx, wz));
            waveField.SampleSurface(wx, wz, cellBlend, out _, out float sx, out float sz, out _, out _, out _);
            float source = OceanFoamMath.BreakerThreshold(sx * sx + sz * sz, chop, seaWind);
            if (source > 0.001f)
                foamField.InjectCell(x, z, Mathf.Clamp01(source * revisit * 0.65f));
        }

        for (int i = 0; i < stormCoreCount; i++)
        {
            Vector4 c = stormCoresGlobal[i];
            if (c.w <= 0.02f) continue;
            float radius = Mathf.Clamp(c.z * 0.35f, 18f, 220f);
            foamField.InjectAt(c.x, c.y, Mathf.Clamp01(0.22f * c.w), radius);
        }
        if (Interactions)
        {
            for (int i = 0; i < calmCount; i++)
            {
                Ship ship = calmShips[i];
                if (ship == null || ship.rb == null || ship.disabled) continue;
                Vector3 velocity = ship.rb.linearVelocity;
                float speed = new Vector2(velocity.x, velocity.z).magnitude;
                float intensity = SeaState.ShipWakeIntensity(speed);
                if (intensity <= 0.02f) continue;
                Vector4 c = calmGlobal[i];
                foamField.InjectAt(c.x, c.y, Mathf.Clamp01(0.20f * intensity), Mathf.Max(ship.maxRadius * 1.08f, 10f));
            }
            // Inject persistent aerated foam blooms where ordnance or aircraft splash into the sea.
            if (activeOceanTier >= 3)
            {
                int splashes = WaterSplashRing.ConsumeForFoam(splashFoamEvents, splashFoamEvents.Length);
                for (int i = 0; i < splashes; i++)
                {
                    Vector3 ev = splashFoamEvents[i];
                    float rad = Mathf.Clamp(14f + Mathf.Pow(Mathf.Max(ev.z, 1f), 0.3333f) * 6.5f, 16f, 110f);
                    foamField.InjectAt(ev.x, ev.y, 0.85f, rad);
                }
            }
        }

        if (turn != 1 || foamField.Version == foamUploadedVersion) return;
        foamField.CopyTo(foamBytes);
        foamTexture.LoadRawTextureData(foamBytes);
        foamTexture.Apply(false, false);
        foamUploadedVersion = foamField.Version;
    }

    private float StormBlendAt(float worldX, float worldZ)
    {
        float blend = 0f;
        for (int i = 0; i < stormCoreCount; i++)
        {
            Vector4 c = stormCoresGlobal[i];
            if (c.w <= 0.01f || c.z <= 100f) continue;
            double dx = worldX - c.x, dz = worldZ - c.y;
            float d2 = (float)(dx * dx + dz * dz);
            float ring = c.z;
            float core2 = 0.4225f * ring * ring;
            float coreFoot = Mathf.Exp(-d2 / Mathf.Max(core2, 1f)) * c.w;
            float ringWidth = Mathf.Max(0.28f * ring, 1f);
            float dr = (Mathf.Sqrt(d2) - ring) / ringWidth;
            float outflow = Mathf.Exp(-dr * dr) * c.w;
            float local = Mathf.Max(coreFoot, outflow);
            if (local > blend) blend = local;
        }
        return Mathf.Clamp01(blend);
    }

    private void FindShips(Camera camera)
    {
        calmCount = 0;
        Array.Clear(calmShips, 0, calmShips.Length);
        List<Unit> units = UnitRegistry.allUnits;
        if (units == null) return;
        Vector3 eye = camera.transform.position;
        for (int i = 0; i < units.Count; i++)
        {
            if (!(units[i] is Ship ship) || ship == null || WaterManager.IsUnderWaterBy(ship.transform.position, ship.definition.spawnOffset.y)) continue; // no wake from under water
            Vector3 at = ship.transform.position;
            float d2 = (at - eye).sqrMagnitude;
            if (d2 > 4000f * 4000f) continue;
            int slot = calmCount;
            if (calmCount < CalmSlots) calmCount++;
            else
            {
                slot = 0;
                for (int s = 1; s < CalmSlots; s++) if (calmDistance[s] > calmDistance[slot]) slot = s;
                if (calmDistance[slot] <= d2) continue;
            }
            PlaceCalm(slot, ship);
            calmShips[slot] = ship;
            calmDistance[slot] = d2;
        }
        for (int i = 1; i < calmCount; i++)
        {
            float dist = calmDistance[i];
            Ship s = calmShips[i];
            Vector4 cg = calmGlobal[i], cd = calmDir[i];
            int j = i - 1;
            while (j >= 0 && calmDistance[j] > dist)
            {
                calmDistance[j + 1] = calmDistance[j];
                calmShips[j + 1] = calmShips[j];
                calmGlobal[j + 1] = calmGlobal[j];
                calmDir[j + 1] = calmDir[j];
                j--;
            }
            calmDistance[j + 1] = dist;
            calmShips[j + 1] = s;
            calmGlobal[j + 1] = cg;
            calmDir[j + 1] = cd;
        }
    }

    // Ships ride level, so the sea lies down for them: along the hull and a wave's foot beyond, not in a round pond.
    private void PlaceCalm(int slot, Ship ship)
    {
        GlobalPosition g = ship.transform.position.ToGlobalPosition();
        Vector3 ahead = ship.transform.forward;
        float level = Mathf.Max(new Vector2(ahead.x, ahead.z).magnitude, 1e-3f);
        float half = ship.maxRadius, beam = Mathf.Min(ship.definition.width * 0.5f, half);
        calmGlobal[slot] = new Vector4(g.x, g.z, beam * 1.15f, beam * 1.15f + Mathf.Max(25f, half * 0.4f));
        calmDir[slot] = new Vector4(ahead.x / level, ahead.z / level, half - beam, 0f);
    }

    private void AddShipWakes(int firstSlot, float dt)
    {
        wakeTrail.BeginTick(dt);
        int tracked = 0;
        for (int i = 0; i < calmCount && tracked < OceanWakeTrail.MaxShips; i++)
        {
            Ship ship = calmShips[i];
            if (ship == null || ship.rb == null || ship.disabled) continue;
            Vector3 velocity = ship.rb.linearVelocity;
            Vector2 heading = new Vector2(velocity.x, velocity.z);
            float speed = heading.magnitude;
            float strength = SeaState.ShipWakeIntensity(speed);
            if (strength <= 0f) continue;
            heading /= speed;
            float radius = Mathf.Max(ship.maxRadius, 4f);
            GlobalPosition g = ship.transform.position.ToGlobalPosition();
            wakeTrail.RecordShip(ship.GetInstanceID(), g.x, g.z, heading.x, heading.y, radius, speed, strength);
            tracked++;
            shipWakeCount++;
        }

        wakeSegCount = wakeTrail.BuildSegments();
        for (int s = 0; s < wakeSegCount; s++)
        {
            OceanWakeTrail.Segment seg = wakeTrail.GetSegment(s);
            wakeSegs[s] = new Vector4((float)(seg.X0 - anchorX), (float)(seg.Z0 - anchorZ),
                (float)(seg.X1 - anchorX), (float)(seg.Z1 - anchorZ));
            wakeMeta[s] = new Vector4(seg.HalfWidth0, seg.HalfWidth1, seg.Age01, seg.Strength);
        }
        if (wakeSegCount > 0) return;

        // First-frame fallback before any ship travels one ring segment: keep straight stern wake slots active.
        for (int i = 0; i < calmCount && firstSlot < wash.Length; i++)
        {
            Ship ship = calmShips[i];
            if (ship == null || ship.rb == null || ship.disabled) continue;
            Vector3 velocity = ship.rb.linearVelocity;
            Vector2 heading = new Vector2(velocity.x, velocity.z);
            float speed = heading.magnitude;
            float strength = SeaState.ShipWakeIntensity(speed);
            if (strength <= 0f) continue;
            heading /= speed;
            float radius = Mathf.Max(ship.maxRadius, 4f);
            GlobalPosition g = ship.transform.position.ToGlobalPosition();

            wash[firstSlot] = new Vector4((float)(g.x - anchorX) - heading.x * radius * 0.9f,
                (float)(g.z - anchorZ) - heading.y * radius * 0.9f, Mathf.Clamp(radius * 0.14f, 3f, 22f), strength);
            washDir[firstSlot] = new Vector4(heading.x, heading.y, SeaState.ShipWakeLength(speed, radius), 1f);
            firstSlot++;
        }
    }

    private void ReadLighting()
    {
        RenderSettings.ambientProbe.Evaluate(up, skyIrradiance);
        Color irr = skyIrradiance[0];
        if (!Scalar.IsFinite(irr.r) || !Scalar.IsFinite(irr.g) || !Scalar.IsFinite(irr.b))
            irr = RenderSettings.ambientSkyColor.linear;
        skyIrradiance[0] = new Color(Mathf.Max(0f, irr.r), Mathf.Max(0f, irr.g), Mathf.Max(0f, irr.b), 1f);
        NuclearOption.ReflectionProbeManager probes = NuclearOption.ReflectionProbeManager.i;  // game 0.35+: the sky probe moved off LevelInfo
        ReflectionProbe probe = probes != null ? probes.probe : null;
        Texture sky = probe == null ? null : probe.realtimeTexture != null ? probe.realtimeTexture : probe.texture;
        if (sky == null) return;
        water.SetTexture(SkyId, sky);
        probeMips = Mathf.Log(Mathf.Max(sky.width, 1), 2f);
    }

    private void Upload(LevelInfo level, float crest, float cover, float bgCover, float rain, float snow,
        float overcastShade, float gustBoost, float stormCore,
        float qStorm, bool hasDualSpectrum, float baseSpectrumWind, float stormSpectrumWind, Vector3 windVelocity)
    {
        float localStorm = SeaState.Storminess(seaWind);
        float uploadWind = hasDualSpectrum ? baseSpectrumWind : seaWind;
        float uploadStorm = SeaState.Storminess(uploadWind);
        float coverage = SeaState.Whitecaps(uploadWind);
        Vector2 windDir = Along(0);
        Light main = WeatherLighting.Source(level);
        float sunElevation = main != null ? -main.transform.forward.y : (level.sun != null ? -level.sun.transform.forward.y : 0.3f);
        float liquidRain = SeaState.LiquidRain(rain, snow);
        float rainRipples = SeaState.RainRippleIntensity(liquidRain, seaWind);
        float uploadCover = hasDualSpectrum ? bgCover : cover;
        float uploadRain = hasDualSpectrum ? 0f : liquidRain;
        float turbidity = SeaState.Turbidity(uploadStorm, uploadRain, uploadCover);
        float scatterScale = SeaState.ScatterStrength(uploadStorm, uploadCover, sunElevation);

        lastStormIntensity = Mathf.Max(localStorm, liquidRain * 0.85f);
        // Spray flies with the wind that raised the sea, which can be more than the game's own.
        lastWindVec = new Vector2(windVelocity.x, windVelocity.z);
        lastWindVec = lastWindVec.sqrMagnitude < 0.25f ? windDir * Mathf.Max(seaWind, 4f)
            : lastWindVec * Mathf.Max(1f, 0.8f * seaWind / lastWindVec.magnitude);

        water.SetVectorArray(WavesId, waves);
        water.SetVectorArray(PhaseId, wavePhase);
        water.SetVectorArray(CalmId, calm);
        water.SetVectorArray(CalmDirId, calmDir);
        water.SetVectorArray(WashId, wash);
        water.SetVectorArray(WashDirId, washDir);
        water.SetFloat(WakeCountId, wakeSegCount);
        if (wakeSegCount > 0)
        {
            water.SetVectorArray(WakeSegId, wakeSegs);
            water.SetVectorArray(WakeMetaId, wakeMeta);
        }
        water.SetVectorArray(StormCoreId, stormCores);
        water.SetVector(StormMetaId, new Vector4(
            qStorm,
            stormCoreCount,
            hasDualSpectrum ? SeaState.Whitecaps(stormSpectrumWind) : 0f,
            hasDualSpectrum ? SeaState.Streaks(stormSpectrumWind) : 0f));
        water.SetColor(StormDeepId, StormDeep);
        // _OceanAnchor.w > 0.5 enables Ocean.shader's fast 8-wave LOD (skipping band 2..3 waves + 3rd ripple + bubbles) on Low tier.
        water.SetVector(AnchorId, new Vector4((float)anchorX, (float)anchorZ, uploadWind, activeOceanTier == 1 ? 1f : 0f));
        float foamOn = EnhancedInteractions && activeOceanTier >= 2 && foamTexture != null && foamUploadedVersion >= 0 ? 1f : 0f;
        float foamInvSpan = 1f / (foamField.Size * foamField.CellMetres);
        water.SetVector(FoamFieldId, new Vector4(
            (float)(foamField.OriginXDouble - anchorX), (float)(foamField.OriginZDouble - anchorZ), foamInvSpan, foamOn));
        float dispStart = Mathf.Lerp(DisplaceStart, 1350f, uploadStorm);
        float dispEnd = Mathf.Lerp(DisplaceEnd, 3400f, uploadStorm);
        water.SetVector(DispId, new Vector4(dispStart, dispEnd, renderTime, Interactions ? 1f : 0f));
        water.SetVector(WindId, new Vector4(windDir.x, windDir.y, SeaState.Ripples(uploadWind), GustContrast));
        water.SetVector(SeaId, new Vector4(SeaState.Roughness(uploadWind), SeaState.WhitecapSigma(coverage * 0.2f), SeaState.WhitecapSigma(coverage), coverage));
        water.SetVector(Sea2Id, new Vector4(SeaState.Streaks(uploadWind), Mathf.Lerp(0.25f, 1f, uploadStorm), probeMips, ReflectionGain));
        for (int t = 0; t < Tile.Length; t++)
            water.SetVector(LayerIds[t], new Vector4((float)offsetU[t], (float)offsetV[t], 1f / Tile[t], t == StreakLayer ? (float)sprayLead : Weight[t]));
        MapEntry own = cachedMapEntry;
        Texture picture = cachedMacroPicture;
        float shoal = SeaState.ShoalStart(WaveHeight);
        water.SetVector(ShoreId, picture != null ? new Vector4(shoal, 0.92f, 0.2f, 0.2f) : new Vector4(shoal, 0.92f, 0.6f, 0.35f));
        water.SetVector(PaintedId, picture != null && own != null && own.Manifest != null ? new Vector4(1f, picture.width / own.Manifest.sizeX, 0f, 0f) : Vector4.zero);
        water.SetColor(DeepId, Color.Lerp(CalmDeep, StormDeep, turbidity));
        water.SetColor(DeepGrazingId, Color.Lerp(CalmGrazing, StormGrazing, turbidity));
        water.SetColor(ShadowTintId, Color.Lerp(CalmShadow, StormShadow, turbidity));
        Color shallow = Color.Lerp(CalmShallow, StormShallow, turbidity);
        shallow.a = turbidity;
        water.SetColor(ShallowId, shallow);
        water.SetColor(ScatterId, new Color(ScatterColour.r, ScatterColour.g, ScatterColour.b, ScatterGain * scatterScale));
        water.SetColor(FoamTintId, FoamTint);
        cookieOn = main != null && main.cookie != null;
        water.SetVector(WeatherId, new Vector4(liquidRain, rainRipples, cover, 1f + Mathf.Clamp01(overcastShade)));
        water.SetVector(Weather2Id, new Vector4(turbidity, sunElevation, gustBoost, stormCore));

        Vector4 flashA = Vector4.zero, flashB = Vector4.zero;
        if (weatherManager != null)
        {
            Vector4 fa = weatherManager.LightningFlashA;
            if (fa.w > 0.001f) flashA = new Vector4((float)(fa.x - anchorX), fa.y, (float)(fa.z - anchorZ), fa.w);
            Vector4 fb = weatherManager.LightningFlashB;
            if (fb.w > 0.001f) flashB = new Vector4((float)(fb.x - anchorX), fb.y, (float)(fb.z - anchorZ), fb.w);
        }
        lastFlashA = flashA;
        lastFlashB = flashB;
        water.SetVector(FlashAId, flashA);
        water.SetVector(FlashBId, flashB);

        Texture2D weatherMap = weatherManager != null ? weatherManager.OceanWeatherMap : null;
        Texture2D weatherProfiles = weatherManager != null ? weatherManager.OceanWeatherProfiles : null;
        float weatherSpan = weatherManager != null ? weatherManager.OceanWeatherSpan : 0f;
        if (weatherMap != null && weatherProfiles != null && weatherSpan > 1f)
        {
            water.SetTexture(WeatherMapId, weatherMap);
            water.SetTexture(WeatherProfileId, weatherProfiles);
            water.SetFloat(WeatherSpanId, weatherSpan);
        }
        else water.SetFloat(WeatherSpanId, 0f);

        if (underlay != null && !MapTerrain.HoldsSheet) underlay.localPosition = underlayHome + Vector3.down * Mathf.Min(crest + 0.5f, 14f);
    }

    // The game repaints haze and ambient light ten times a second and the weather tints them after LateTick, so the water takes them as
    // the frame is drawn: read any earlier, the sea flashed the untinted blue under a grey sky.
    private void UploadAir(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (water == null) return;
        if (Time.unscaledTime >= nextLight) { nextLight = Time.unscaledTime + 0.5f; ReadLighting(); }
        water.SetVector(AmbientId, new Vector4(skyIrradiance[0].r, skyIrradiance[0].g, skyIrradiance[0].b, 1f));
        water.SetColor(FogColourId, RenderSettings.fogColor.linear);
        water.SetVector(FogId, new Vector4(RenderSettings.fogDensity, RenderSettings.fogMode == FogMode.ExponentialSquared ? 1f : 0f,
            RenderSettings.fog ? 1f : 0f, cookieOn ? 1f : 0f));
    }
}
