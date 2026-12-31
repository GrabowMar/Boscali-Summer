using System;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Progressive visual fidelity tier controlled by Slider 1 ([Effects] VisualQuality, 0..5).
/// Strictly ordered by visual complexity and GPU/CPU cost; default is Balanced (2).
/// </summary>
public enum VisualTier : byte
{
    Performance = 0,
    Low = 1,
    Balanced = 2,
    High = 3,
    Ultra = 4,
    Cinematic = 5,
}

/// <summary>
/// Progressive game &amp; CPU optimization tier controlled by Slider 2 ([Performance] OptimizationLevel, 0..4).
/// Zero-tradeoff bug/leak fixes stay active even at Off (0); default is Balanced (2).
/// </summary>
public enum OptimizationTier : byte
{
    Off = 0,
    Light = 1,
    Balanced = 2,
    Aggressive = 3,
    MaxFps = 4,
}

/// <summary>
/// Immutable, game-free capability and budget snapshot produced by <see cref="For"/> from the two progressive sliders
/// (<see cref="VisualTier"/> and <see cref="OptimizationTier"/>) plus photosensitivity safety (<see cref="ReducedFlashes"/>).
/// Exposed as an O(1) zero-allocation <c>ref readonly</c> snapshot on <c>FxBus.Profile</c>.
/// </summary>
public readonly struct VisualProfile
{
    public const VisualTier DefaultVisual = VisualTier.Balanced;
    public const OptimizationTier DefaultOptimization = OptimizationTier.Balanced;
    public const int VisualTierCount = 6;
    public const int OptimizationTierCount = 5;

    // Active tiers
    public readonly VisualTier Visual;
    public readonly OptimizationTier Optimization;
    public readonly bool ReducedFlashes;

    // Global performance & vanilla CPU optimization budgets (Slider 2 + visual ceilings)
    public readonly float ParticleScale;
    public readonly float RenderTargetScale;
    public readonly float VoiceScale;
    public readonly float VanillaParticleCullM;
    public readonly float VanillaParticleLodM;
    public readonly float HeatHazeCullM;
    public readonly float FxLightCullM;
    public readonly int MaxFxPointLights;
    public readonly float UnitSleepMeters;
    public readonly float TracerThinStartM;
    public readonly float DisplayDetailScale;
    public readonly float HudMarkerReducedHz;
    public readonly float HudMarkerFarHz;
    public readonly float HudMarkerStrategicHz;
    public readonly float HudMarkerHysteresisPx;
    public readonly int MinimapIconSkipFrames;
    public readonly float ShipWakeCullM;
    public readonly float ShadowDistanceCapM;
    public readonly float LodBiasCap;
    public readonly float TreeRangeCap;
    public readonly bool DisableGrass;
    public readonly bool SkipRemoteTurretSearch;

    // Air, combat & minor VFX (air-vfx)
    public readonly byte FlareTier;
    public readonly int FlareLightCap;
    public readonly float FlareLightRangeM;
    public readonly float FlareSparkScale;
    public readonly byte EnginePlumeTier;
    public readonly float EnginePlumeRangeM;
    public readonly int EngineBounceLights;
    public readonly float EngineBounceRangeM;
    public readonly byte ContrailTier;
    public readonly int ContrailSlots;
    public readonly float ContrailReachM;
    public readonly byte VapourTier;
    public readonly int VapourMaxCraft;
    public readonly int VapourMaxNodes;
    public readonly float VapourRateHz;
    public readonly int SurfaceWakeCap;
    public readonly bool RotorHoverDustEnabled;
    public readonly float ImpactCullM;
    public readonly float ArmorSparkRangeM;
    public readonly bool MuzzleGlintEnabled;
    public readonly int ChaffStripCap;
    public readonly bool ChaffGlintsEnabled;
    public readonly int CityLightCap;
    public readonly float CityLightReachM;
    public readonly byte LightHaloTier;
    public readonly int FireSiteCap;
    public readonly int FireLightCap;
    public readonly int FireScarCap;
    public readonly bool FireEmbersEnabled;
    public readonly byte VisorTier;
    public readonly bool ImpactScorchEnabled;
    public readonly bool AirfieldLightsEnabled;
    public readonly bool CityLightsEnabled;
    public readonly byte UrbanWarzoneTier;

    // Sky, lightning & cinematic post-FX (sky-cinema)
    public readonly byte CinematicTier;
    public readonly int BloomMaxIterations;
    public readonly bool BloomHighQuality;
    public readonly bool UseColorCurves;
    public readonly bool UseFilmGrain;
    public readonly bool DynamicFlightCues;
    public readonly float CinematicStrength;
    public readonly float CinematicBloom;
    public readonly float CinematicVignette;
    public readonly float CinematicGrain;
    public readonly byte LightningTier;
    public readonly int CloudDynLightCap;
    public readonly byte SunGlareTier;
    public readonly byte SunShaftsTier;
    public readonly float SkyAirMaxHz;
    public readonly float SkyAirAltHysteresisM;
    public readonly byte SkyOpticsTier;
    public readonly int SkyPhenomenaMax;
    public readonly bool DarkNightsEnabled;
    public readonly float AtmosphericHaze;
    public readonly float CloudNearSteps;
    public readonly float CloudFarSteps;
    public readonly bool CloudHalfRes;
    public readonly bool CloudTemporal;

    // World environment: canopy water droplets, GPU tree sway, terrain shading & ocean (world-env)
    public readonly byte CanopyTier;
    public readonly byte SeaSprayTier;
    public readonly int SeaSprayMaxParticles;
    public readonly float SeaSprayCullM;
    public readonly byte TreeSwayTier;
    public readonly float TreeMeshPixels;
    public readonly float TreeFarFactor;
    public readonly float TreeFarKept;
    public readonly byte TerrainLookTier;
    public readonly float TerrainPixelError;
    public readonly byte CloudShadowTier;
    public readonly byte OceanTier;
    public readonly bool TerrainSnowEnabled;
    public readonly bool RainVisualsEnabled;
    public readonly int RainStreakMax;

    // Cockpit look
    public readonly bool MfdGlowEnabled;
    public readonly bool SurfaceImmersionEnabled;
    public readonly bool PilotBodyEnabled;
    public readonly bool PilotReflectionEnabled;
    public readonly bool DustWakeEnabled;

    // Convenience gates
    public bool TerrainWetEnabled => TerrainLookTier >= 1;
    public bool OceanWavesEnabled => OceanTier >= 1;
    public bool OceanInteractionsEnabled => OceanTier >= 2;
    public bool SeaSprayEnabled => SeaSprayTier >= 1;
    public bool CanopyRainEnabled => CanopyTier >= 1;
    public bool SunShaftsEnabled => SunShaftsTier >= 1;
    public bool SkyOpticsEnabled => SkyOpticsTier >= 1;
    public bool SkyPhenomenaEnabled => SkyPhenomenaMax > 0;
    public bool LightningEnabled => LightningTier >= 1 && !ReducedFlashes;
    public bool HelmetVisorEnabled => VisorTier >= 1;
    public bool ContrailsEnabled => ContrailTier >= 1;
    public bool VapourEnabled => VapourTier >= 1;
    public bool CinematicEnabled => CinematicTier >= 1;

    private VisualProfile(
        VisualTier visual,
        OptimizationTier optimization,
        bool reducedFlashes,
        float particleScale,
        float renderTargetScale,
        float voiceScale,
        float vanillaParticleCullM,
        float vanillaParticleLodM,
        float heatHazeCullM,
        float fxLightCullM,
        int maxFxPointLights,
        float unitSleepMeters,
        float tracerThinStartM,
        float displayDetailScale,
        float hudMarkerReducedHz,
        float hudMarkerFarHz,
        float hudMarkerStrategicHz,
        float hudMarkerHysteresisPx,
        int minimapIconSkipFrames,
        float shipWakeCullM,
        float shadowDistanceCapM,
        float lodBiasCap,
        float treeRangeCap,
        bool disableGrass,
        bool skipRemoteTurretSearch,
        byte flareTier,
        int flareLightCap,
        float flareLightRangeM,
        float flareSparkScale,
        byte enginePlumeTier,
        float enginePlumeRangeM,
        int engineBounceLights,
        float engineBounceRangeM,
        byte contrailTier,
        int contrailSlots,
        float contrailReachM,
        byte vapourTier,
        int vapourMaxCraft,
        int vapourMaxNodes,
        float vapourRateHz,
        int surfaceWakeCap,
        bool rotorHoverDustEnabled,
        float impactCullM,
        float armorSparkRangeM,
        bool muzzleGlintEnabled,
        int chaffStripCap,
        bool chaffGlintsEnabled,
        int cityLightCap,
        float cityLightReachM,
        byte lightHaloTier,
        int fireSiteCap,
        int fireLightCap,
        int fireScarCap,
        bool fireEmbersEnabled,
        byte visorTier,
        bool impactScorchEnabled,
        bool airfieldLightsEnabled,
        bool cityLightsEnabled,
        byte urbanWarzoneTier,
        byte cinematicTier,
        int bloomMaxIterations,
        bool bloomHighQuality,
        bool useColorCurves,
        bool useFilmGrain,
        bool dynamicFlightCues,
        float cinematicStrength,
        float cinematicBloom,
        float cinematicVignette,
        float cinematicGrain,
        byte lightningTier,
        int cloudDynLightCap,
        byte sunGlareTier,
        byte sunShaftsTier,
        float skyAirMaxHz,
        float skyAirAltHysteresisM,
        byte skyOpticsTier,
        int skyPhenomenaMax,
        bool darkNightsEnabled,
        float atmosphericHaze,
        float cloudNearSteps,
        float cloudFarSteps,
        bool cloudHalfRes,
        bool cloudTemporal,
        byte canopyTier,
        byte seaSprayTier,
        int seaSprayMaxParticles,
        float seaSprayCullM,
        byte treeSwayTier,
        float treeMeshPixels,
        float treeFarFactor,
        float treeFarKept,
        byte terrainLookTier,
        float terrainPixelError,
        byte cloudShadowTier,
        byte oceanTier,
        bool terrainSnowEnabled,
        bool rainVisualsEnabled,
        int rainStreakMax,
        bool mfdGlowEnabled,
        bool surfaceImmersionEnabled,
        bool pilotBodyEnabled,
        bool pilotReflectionEnabled,
        bool dustWakeEnabled)
    {
        Visual = visual;
        Optimization = optimization;
        ReducedFlashes = reducedFlashes;
        ParticleScale = particleScale;
        RenderTargetScale = renderTargetScale;
        VoiceScale = voiceScale;
        VanillaParticleCullM = vanillaParticleCullM;
        VanillaParticleLodM = vanillaParticleLodM;
        HeatHazeCullM = heatHazeCullM;
        FxLightCullM = fxLightCullM;
        MaxFxPointLights = maxFxPointLights;
        UnitSleepMeters = unitSleepMeters;
        TracerThinStartM = tracerThinStartM;
        DisplayDetailScale = displayDetailScale;
        HudMarkerReducedHz = hudMarkerReducedHz;
        HudMarkerFarHz = hudMarkerFarHz;
        HudMarkerStrategicHz = hudMarkerStrategicHz;
        HudMarkerHysteresisPx = hudMarkerHysteresisPx;
        MinimapIconSkipFrames = minimapIconSkipFrames;
        ShipWakeCullM = shipWakeCullM;
        ShadowDistanceCapM = shadowDistanceCapM;
        LodBiasCap = lodBiasCap;
        TreeRangeCap = treeRangeCap;
        DisableGrass = disableGrass;
        SkipRemoteTurretSearch = skipRemoteTurretSearch;
        FlareTier = flareTier;
        FlareLightCap = flareLightCap;
        FlareLightRangeM = flareLightRangeM;
        FlareSparkScale = flareSparkScale;
        EnginePlumeTier = enginePlumeTier;
        EnginePlumeRangeM = enginePlumeRangeM;
        EngineBounceLights = engineBounceLights;
        EngineBounceRangeM = engineBounceRangeM;
        ContrailTier = contrailTier;
        ContrailSlots = contrailSlots;
        ContrailReachM = contrailReachM;
        VapourTier = vapourTier;
        VapourMaxCraft = vapourMaxCraft;
        VapourMaxNodes = vapourMaxNodes;
        VapourRateHz = vapourRateHz;
        SurfaceWakeCap = surfaceWakeCap;
        RotorHoverDustEnabled = rotorHoverDustEnabled;
        ImpactCullM = impactCullM;
        ArmorSparkRangeM = armorSparkRangeM;
        MuzzleGlintEnabled = muzzleGlintEnabled;
        ChaffStripCap = chaffStripCap;
        ChaffGlintsEnabled = chaffGlintsEnabled;
        CityLightCap = cityLightCap;
        CityLightReachM = cityLightReachM;
        LightHaloTier = lightHaloTier;
        FireSiteCap = fireSiteCap;
        FireLightCap = fireLightCap;
        FireScarCap = fireScarCap;
        FireEmbersEnabled = fireEmbersEnabled;
        VisorTier = visorTier;
        ImpactScorchEnabled = impactScorchEnabled;
        AirfieldLightsEnabled = airfieldLightsEnabled;
        CityLightsEnabled = cityLightsEnabled;
        UrbanWarzoneTier = urbanWarzoneTier;
        CinematicTier = cinematicTier;
        BloomMaxIterations = bloomMaxIterations;
        BloomHighQuality = bloomHighQuality;
        UseColorCurves = useColorCurves;
        UseFilmGrain = useFilmGrain;
        DynamicFlightCues = dynamicFlightCues;
        CinematicStrength = cinematicStrength;
        CinematicBloom = cinematicBloom;
        CinematicVignette = cinematicVignette;
        CinematicGrain = cinematicGrain;
        LightningTier = lightningTier;
        CloudDynLightCap = cloudDynLightCap;
        SunGlareTier = sunGlareTier;
        SunShaftsTier = sunShaftsTier;
        SkyAirMaxHz = skyAirMaxHz;
        SkyAirAltHysteresisM = skyAirAltHysteresisM;
        SkyOpticsTier = skyOpticsTier;
        SkyPhenomenaMax = skyPhenomenaMax;
        DarkNightsEnabled = darkNightsEnabled;
        AtmosphericHaze = atmosphericHaze;
        CloudNearSteps = cloudNearSteps;
        CloudFarSteps = cloudFarSteps;
        CloudHalfRes = cloudHalfRes;
        CloudTemporal = cloudTemporal;
        CanopyTier = canopyTier;
        SeaSprayTier = seaSprayTier;
        SeaSprayMaxParticles = seaSprayMaxParticles;
        SeaSprayCullM = seaSprayCullM;
        TreeSwayTier = treeSwayTier;
        TreeMeshPixels = treeMeshPixels;
        TreeFarFactor = treeFarFactor;
        TreeFarKept = treeFarKept;
        TerrainLookTier = terrainLookTier;
        TerrainPixelError = terrainPixelError;
        CloudShadowTier = cloudShadowTier;
        OceanTier = oceanTier;
        TerrainSnowEnabled = terrainSnowEnabled;
        RainVisualsEnabled = rainVisualsEnabled;
        RainStreakMax = rainStreakMax;
        MfdGlowEnabled = mfdGlowEnabled;
        SurfaceImmersionEnabled = surfaceImmersionEnabled;
        PilotBodyEnabled = pilotBodyEnabled;
        PilotReflectionEnabled = pilotReflectionEnabled;
        DustWakeEnabled = dustWakeEnabled;
    }

    public static VisualTier ClampVisual(int value) =>
        value <= 0 ? VisualTier.Performance : value >= 5 ? VisualTier.Cinematic : (VisualTier)value;

    public static OptimizationTier ClampOptimization(int value) =>
        value <= 0 ? OptimizationTier.Off : value >= 4 ? OptimizationTier.MaxFps : (OptimizationTier)value;

    /// <summary>
    /// Steps visual tier down by <paramref name="stepDown"/> (for adaptive frame-budget relief) without going below Performance.
    /// </summary>
    public static VisualTier StepDownVisual(VisualTier tier, int stepDown) =>
        ClampVisual((int)tier - System.Math.Max(0, stepDown));

    /// <summary>
    /// Steps optimization tier up by <paramref name="stepUp"/> (for adaptive frame-budget relief) without exceeding MaxFps.
    /// </summary>
    public static OptimizationTier StepUpOptimization(OptimizationTier tier, int stepUp) =>
        ClampOptimization((int)tier + System.Math.Max(0, stepUp));

    /// <summary>Maps an effective visual + optimization profile into the legacy 3-step FxQuality bucket (0..2).</summary>
    public int LegacyFxQualityBucket()
    {
        if (Visual <= VisualTier.Low || Optimization >= OptimizationTier.MaxFps) return 0;
        if (Visual == VisualTier.Balanced || Optimization >= OptimizationTier.Aggressive) return 1;
        return 2;
    }

    /// <summary>Computes the complete visual + CPU optimization profile from the two sliders.</summary>
    public static VisualProfile For(VisualTier visual, OptimizationTier opt, bool reducedFlashes = false)
    {
        visual = ClampVisual((int)visual);
        opt = ClampOptimization((int)opt);
        int v = (int)visual;
        int o = (int)opt;

        // --- Slider 2: Game / CPU optimization baselines (index 0..4 = Off..MaxFps) ---
        float optParticleScale = o == 0 ? 1.00f : o == 1 ? 0.95f : o == 2 ? 0.88f : o == 3 ? 0.72f : 0.50f;
        float optRtScale = o <= 2 ? 1.00f : o == 3 ? 0.75f : 0.50f;
        float optVoiceScale = o <= 2 ? 1.00f : o == 3 ? 0.80f : 0.60f;
        float vanillaParticleCullM = o == 0 ? 0f : o == 1 ? 22000f : o == 2 ? 14000f : o == 3 ? 9000f : 5000f;
        float vanillaParticleLodM = o == 0 ? 0f : o == 1 ? 6000f : o == 2 ? 3500f : o == 3 ? 2200f : 1200f;
        float optHeatScale = o == 0 ? 1.00f : o == 1 ? 1.00f : o == 2 ? 0.75f : o == 3 ? 0.45f : 0f;
        float fxLightCullM = o == 0 ? 0f : o == 1 ? 3500f : o == 2 ? 2200f : o == 3 ? 1400f : 700f;
        int maxFxLights = o == 0 ? 24 : o == 1 ? 14 : o == 2 ? 8 : o == 3 ? 5 : 2;
        float unitSleepM = o == 0 ? 0f : o == 1 ? 16000f : o == 2 ? 11000f : o == 3 ? 8000f : 6000f;
        float tracerThinStartM = o <= 1 ? 0f : o == 2 ? 4000f : o == 3 ? 2500f : 1800f;
        float displayDetailScale = o == 0 ? 1.00f : o == 1 ? 0.95f : o == 2 ? 0.85f : o == 3 ? 0.65f : 0.45f;
        float hudReducedHz = o <= 1 ? 0f : o == 2 ? 30f : o == 3 ? 20f : 15f;
        float hudFarHz = o <= 1 ? 0f : o == 2 ? 15f : o == 3 ? 10f : 8f;
        float hudStratHz = o == 0 ? 0f : o == 1 ? 30f : o == 2 ? 10f : o == 3 ? 6f : 4f;
        float hudHysteresisPx = o == 0 ? 0f : 0.35f;
        int minimapSkip = o; // 0, 1, 2, 3, 4 frames skipped while minimized
        float shipWakeCullM = o == 0 ? 0f : o == 1 ? 6000f : o == 2 ? 4000f : o == 3 ? 2500f : 1500f;
        float shadowCapM = o <= 2 ? 0f : o == 3 ? 1400f : 1000f;
        float lodBiasCap = o >= 4 ? 1.0f : 0f;
        float treeRangeCap = o <= 2 ? 0f : o == 3 ? 0.85f : 0.65f;
        bool disableGrass = o >= 4;
        bool skipRemoteTurret = o >= 1;

        // --- Slider 1: Visual quality tables (index 0..5 = Performance..Cinematic) ---
        float visParticleScale = v == 0 ? 0.50f : v == 1 ? 0.70f : v == 2 ? 0.90f : v == 3 ? 1.00f : v == 4 ? 1.10f : 1.25f;
        float visRtScale = v == 0 ? 0.50f : v == 1 ? 0.75f : 1.00f;
        float particleScale = System.Math.Min(visParticleScale, o == 0 ? visParticleScale : visParticleScale * optParticleScale / 0.88f);
        if (v == 0 && optParticleScale < particleScale) particleScale = optParticleScale;
        if (o >= 3) particleScale = System.Math.Min(particleScale, optParticleScale);
        particleScale = ClampF(particleScale, 0.35f, 1.25f);
        float rtScale = System.Math.Min(visRtScale, optRtScale);

        // Flares (air-vfx)
        byte flareTier = (byte)v;
        int flareLights = v <= 1 ? 0 : v == 2 ? 1 : v == 3 ? 2 : 3;
        flareLights = System.Math.Min(flareLights, maxFxLights);
        float flareLightRange = v <= 1 ? 0f : v == 2 ? 150f : v == 3 ? 250f : v == 4 ? 350f : 450f;
        if (fxLightCullM > 0f && flareLightRange > fxLightCullM) flareLightRange = fxLightCullM;
        float flareSparkScale = v <= 1 ? 0f : v == 2 ? 0.55f : v == 3 ? 1.00f : v == 4 ? 1.35f : 1.50f;

        // Engines & afterburners (air-vfx + AircraftThrustFx)
        byte engineTier = (byte)v;
        float enginePlumeRange = v == 0 ? 0f : v == 1 ? 800f : v == 2 ? 1200f : v == 3 ? 2200f : v == 4 ? 3500f : 5000f;
        float baseHeatHaze = v <= 1 ? 0f : v == 2 ? 250f : v == 3 ? 500f : v == 4 ? 800f : 1100f;
        float heatHazeCullM = baseHeatHaze * optHeatScale;
        int engineBounceLights = v <= 3 ? 0 : v == 4 ? 1 : 2;
        if (o >= 4) engineBounceLights = 0;
        float engineBounceRange = v <= 3 ? 0f : v == 4 ? 100f : 150f;

        // Contrails (air-vfx)
        byte contrailTier = (byte)v;
        int contrailSlots = v == 0 ? 0 : v == 1 ? 12 : v == 2 ? 20 : v == 3 ? 26 : 32;
        float contrailReach = v == 0 ? 0f : v == 1 ? 24000f : v == 2 ? 32000f : v == 3 ? 38000f : v == 4 ? 42000f : 45000f;

        // Vapour (air-vfx)
        byte vapourTier = (byte)v;
        int vapourMaxCraft = v == 0 ? 0 : v == 1 ? 4 : v == 2 ? 6 : v == 3 ? 9 : 12;
        int vapourMaxNodes = v == 0 ? 0 : v == 1 ? 48 : v == 2 ? 64 : v == 3 ? 80 : 96;
        float vapourRateHz = v == 0 ? 0f : v == 1 ? 30f : v == 2 ? 45f : 60f;

        // Surface wakes, combat & minor FX (air-vfx)
        int surfaceWakeCap = v == 0 ? 120 : v == 1 ? 250 : v == 2 ? 450 : v == 3 ? 700 : v == 4 ? 950 : 1100;
        bool rotorHoverDust = v >= 2;
        float baseImpactCull = v == 0 ? 6000f : v == 1 ? 9000f : v == 2 ? 14000f : v == 3 ? 18000f : v == 4 ? 22000f : 28000f;
        float impactCullM = vanillaParticleCullM > 0f ? System.Math.Min(baseImpactCull, vanillaParticleCullM) : baseImpactCull;
        float armorSparkRange = v <= 1 ? 0f : v == 2 ? 200f : v == 3 ? 350f : v == 4 ? 450f : 550f;
        bool muzzleGlint = v >= 3;
        int chaffStripCap = v == 0 ? 32 : v == 1 ? 48 : v == 2 ? 64 : 96;
        bool chaffGlints = v >= 2;

        // Airfield, city & fire lights (air-vfx)
        int cityLightCap = v == 0 ? 4000 : v == 1 ? 8000 : v == 2 ? 14000 : v == 3 ? 18000 : 24000;
        float cityLightReach = v == 0 ? 14000f : v == 1 ? 18000f : v == 2 ? 24000f : v == 3 ? 28000f : v == 4 ? 32000f : 34000f;
        byte lightHaloTier = v <= 1 ? (byte)0 : v == 2 ? (byte)1 : v <= 4 ? (byte)2 : (byte)3;
        int fireSiteCap = v == 0 ? 12 : v == 1 ? 16 : v == 2 ? 20 : v == 3 ? 24 : 32;
        int fireLightCap = v <= 1 ? 0 : v == 2 ? 1 : v == 3 ? 2 : 3;
        fireLightCap = System.Math.Min(fireLightCap, maxFxLights);
        int fireScarCap = v == 0 ? 32 : v == 1 ? 48 : v == 2 ? 72 : v == 3 ? 96 : 128;
        bool fireEmbers = v >= 3;
        byte visorTier = v == 0 ? (byte)0 : v == 1 ? (byte)1 : (byte)2;
        bool impactScorch = v >= 1;
        bool airfieldLights = true;
        bool cityLights = v >= 1;
        byte warzoneTier = v == 0 ? (byte)0 : v == 1 ? (byte)1 : v == 2 ? (byte)2 : (byte)3;

        // Sky, lightning & cinematic post-FX (sky-cinema)
        byte cinematicTier = (byte)v;
        int bloomMaxIter = v <= 1 ? 4 : v == 2 ? 5 : 6;
        if (o >= 4 && bloomMaxIter > 4) bloomMaxIter = 4;
        else if (o == 3 && bloomMaxIter > 5) bloomMaxIter = 5;
        bool bloomHq = v >= 3 && o < 4;
        bool useColorCurves = v >= 3;
        bool useFilmGrain = v >= 5;
        bool dynamicFlightCues = v >= 3;
        float cinemaStrength = v == 0 ? 0f : v == 1 ? 0.25f : v == 2 ? 0.55f : v == 3 ? 0.72f : v == 4 ? 0.85f : 0.95f;
        float cinemaBloom = v == 0 ? 0f : v == 1 ? 0.12f : v == 2 ? 0.28f : v == 3 ? 0.38f : v == 4 ? 0.46f : 0.54f;
        float cinemaVignette = v <= 1 ? 0f : v == 2 ? 0.14f : v == 3 ? 0.20f : v == 4 ? 0.24f : 0.28f;
        float cinemaGrain = v >= 5 ? 0.06f : 0f;
        byte lightningTier = reducedFlashes ? (byte)0 : (byte)v;
        int cloudDynLights = v <= 1 ? 0 : v == 2 ? 2 : 4;
        if (o >= 4) cloudDynLights = System.Math.Min(cloudDynLights, 2);
        byte sunGlareTier = v == 0 ? (byte)0 : v == 1 ? (byte)1 : v == 2 ? (byte)2 : v == 3 ? (byte)3 : (byte)4;
        byte sunShaftsTier = v <= 1 ? (byte)0 : v == 2 ? (byte)1 : (byte)2;
        float skyAirMaxHz = v <= 1 ? 4f : v == 2 ? 8f : v == 3 ? 12f : v == 4 ? 15f : 20f;
        if (o >= 3 && skyAirMaxHz > 8f) skyAirMaxHz = 8f;
        float skyAirHystM = v == 0 ? 60f : v == 1 ? 50f : v == 2 ? 30f : v == 3 ? 25f : v == 4 ? 20f : 15f;
        byte skyOpticsTier = v <= 1 ? (byte)0 : v == 2 ? (byte)1 : (byte)2;
        int skyPhenomenaMax = v <= 1 ? 0 : v == 2 ? 60 : v == 3 ? 100 : v == 4 ? 140 : 160;
        bool darkNights = v >= 1;
        float atmosHaze = v == 0 ? 0f : v == 1 ? 0.25f : v == 2 ? 0.45f : v == 3 ? 0.55f : v == 4 ? 0.65f : 0.72f;
        float cloudNearSteps = v == 0 ? 40f : v == 1 ? 48f : v == 2 ? 64f : v == 3 ? 80f : 96f;
        float cloudFarSteps = v == 0 ? 14f : v == 1 ? 16f : v == 2 ? 20f : v == 3 ? 28f : v == 4 ? 36f : 48f;
        bool cloudHalfRes = true;
        bool cloudTemporal = true;

        // World environment: canopy water droplets, GPU tree sway, terrain shading & ocean (world-env)
        byte canopyTier = (byte)v;
        byte seaSprayTier = (byte)v;
        int seaSprayMax = v == 0 ? 0 : v == 1 ? 350 : v == 2 ? 750 : v == 3 ? 1100 : v == 4 ? 1400 : 1600;
        float seaSprayCull = v == 0 ? 0f : v == 1 ? 2200f : v == 2 ? 3200f : v == 3 ? 4200f : v == 4 ? 5000f : 5500f;
        byte treeSwayTier = (byte)v;

        // TreeLod bands combine Visual fidelity and Optimization aggressiveness (higher pixels / smaller far factor = cheaper).
        float visTreePx = v == 0 ? 68f : v == 1 ? 55f : v <= 3 ? 45f : v == 4 ? 42f : 40f;
        float optTreePx = o == 0 ? 40f : o == 1 ? 44f : o == 2 ? 48f : o == 3 ? 56f : 68f;
        float treeMeshPixels = System.Math.Max(visTreePx, optTreePx);

        float visTreeFar = v == 0 ? 1.6f : v == 1 ? 2.2f : v <= 3 ? 3.0f : v == 4 ? 3.2f : 3.5f;
        float optTreeFar = o == 0 ? 3.5f : o == 1 ? 3.2f : o == 2 ? 2.8f : o == 3 ? 2.2f : 1.6f;
        float treeFarFactor = System.Math.Min(visTreeFar, optTreeFar);

        float visTreeKept = v == 0 ? 0.25f : v == 1 ? 0.30f : v == 2 ? 0.35f : v == 3 ? 0.38f : v == 4 ? 0.40f : 0.45f;
        float optTreeKept = o == 0 ? 0.45f : o == 1 ? 0.40f : o == 2 ? 0.35f : o == 3 ? 0.30f : 0.25f;
        float treeFarKept = System.Math.Min(visTreeKept, optTreeKept);

        byte terrainLookTier = (byte)v;
        float visPixelErr = v == 0 ? 3.5f : v == 1 ? 2.5f : v == 2 ? 1.8f : v == 3 ? 1.4f : v == 4 ? 1.2f : 1.0f;
        float optPixelErr = o == 0 ? 1.0f : o == 1 ? 1.4f : o == 2 ? 1.8f : o == 3 ? 2.5f : 3.5f;
        float terrainPixelError = System.Math.Max(visPixelErr, optPixelErr);

        byte cloudShadowTier = v == 0 ? (byte)0 : v == 1 ? (byte)1 : v == 2 ? (byte)2 : (byte)3;
        byte oceanTier = (byte)v;
        bool terrainSnow = v >= 2;
        bool rainVisuals = true;
        int rainStreakMax = v == 0 ? 350 : v == 1 ? 500 : v == 2 ? 800 : v == 3 ? 1400 : v == 4 ? 2000 : 2500;

        // Cockpit look
        bool mfdGlow = true;
        bool surfaceImmersion = v >= 1;
        bool pilotBody = v >= 1;
        bool pilotReflection = v >= 4 && o < 4;
        bool dustWake = v >= 1;

        return new VisualProfile(
            visual, opt, reducedFlashes,
            particleScale, rtScale, optVoiceScale,
            vanillaParticleCullM, vanillaParticleLodM, heatHazeCullM, fxLightCullM, maxFxLights,
            unitSleepM, tracerThinStartM, displayDetailScale,
            hudReducedHz, hudFarHz, hudStratHz, hudHysteresisPx, minimapSkip, shipWakeCullM,
            shadowCapM, lodBiasCap, treeRangeCap, disableGrass, skipRemoteTurret,
            flareTier, flareLights, flareLightRange, flareSparkScale,
            engineTier, enginePlumeRange, engineBounceLights, engineBounceRange,
            contrailTier, contrailSlots, contrailReach,
            vapourTier, vapourMaxCraft, vapourMaxNodes, vapourRateHz,
            surfaceWakeCap, rotorHoverDust, impactCullM, armorSparkRange, muzzleGlint, chaffStripCap, chaffGlints,
            cityLightCap, cityLightReach, lightHaloTier, fireSiteCap, fireLightCap, fireScarCap, fireEmbers,
            visorTier, impactScorch, airfieldLights, cityLights, warzoneTier,
            cinematicTier, bloomMaxIter, bloomHq, useColorCurves, useFilmGrain, dynamicFlightCues,
            cinemaStrength, cinemaBloom, cinemaVignette, cinemaGrain,
            lightningTier, cloudDynLights, sunGlareTier, sunShaftsTier, skyAirMaxHz, skyAirHystM,
            skyOpticsTier, skyPhenomenaMax, darkNights, atmosHaze,
            cloudNearSteps, cloudFarSteps, cloudHalfRes, cloudTemporal,
            canopyTier, seaSprayTier, seaSprayMax, seaSprayCull,
            treeSwayTier, treeMeshPixels, treeFarFactor, treeFarKept,
            terrainLookTier, terrainPixelError, cloudShadowTier, oceanTier,
            terrainSnow, rainVisuals, rainStreakMax,
            mfdGlow, surfaceImmersion, pilotBody, pilotReflection, dustWake);
    }

    private static float ClampF(float value, float min, float max) =>
        value < min ? min : value > max ? max : value;
}
