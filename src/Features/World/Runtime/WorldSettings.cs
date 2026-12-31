using System;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// Auto: the clouds follow the Visual quality slider.
internal enum WeatherQuality { Low, Medium, High, Ultra, Custom, Auto }

internal sealed class SeaStructureSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<int> OilRigs { get; }
    public ConfigEntry<int> SeaForts { get; }

    public SeaStructureSettings(SettingsSection section)
    {
        Enabled = section.Switch("Enabled", true,
            "Install sea structures at startup: armed oil platforms and sea fortresses off the coast, built by the host when a mission starts.");
        OilRigs = section.Entry("OilRigs", 2,
            "Oil platforms the host builds at mission start, in open water 8-16 km off held airbases. 0 builds none.",
            new AcceptableValueRange<int>(0, 6));
        SeaForts = section.Entry("SeaForts", 2,
            "Sea fortresses the host builds at mission start, in open water 3.5-9 km off held airbases. 0 builds none.",
            new AcceptableValueRange<int>(0, 6));
    }
}

/// <summary>
/// The Weather section of the config: host climate rules, accessibility/audio switches, and legacy client visual keys
/// driven by the unified Visual Quality slider ([Effects] VisualQuality) while keeping SimHooks overrides working.
/// </summary>
internal sealed class WeatherSettings
{
    private static readonly (float Near, float Far, bool Half, bool Temporal)[] QualityTiers =
    {
        (48f, 16f, true, true),
        (72f, 20f, true, true),
        (96f, 32f, true, true),
        (96f, 64f, true, true),
    };

    private bool applyingQuality;

    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<WeatherSeedMode> SeedMode { get; }
    public ConfigEntry<int> FixedSeed { get; }
    public ConfigEntry<float> MinConditions { get; }
    public ConfigEntry<float> MaxConditions { get; }
    public ConfigEntry<float> WindVariability { get; }
    public ConfigEntry<float> TurbulenceMultiplier { get; }

    public ConfigEntry<bool> RainVisualsEnabled { get; }
    public ConfigEntry<bool> RainAudioEnabled { get; }
    public ConfigEntry<bool> SunShaftsEnabled { get; }
    public ConfigEntry<bool> SkyPhenomenaEnabled { get; }
    public ConfigEntry<bool> DarkNightsEnabled { get; }
    public ConfigEntry<bool> OceanWavesEnabled { get; }
    public ConfigEntry<bool> OceanInteractionsEnabled { get; }
    public ConfigEntry<bool> SeaSprayEnabled { get; }
    public ConfigEntry<bool> CloudHalfResolution { get; }
    public ConfigEntry<bool> CloudTemporalUpdate { get; }
    public ConfigEntry<WeatherQuality> Quality { get; }
    public ConfigEntry<float> CloudSteps { get; }
    public ConfigEntry<float> CloudFarSteps { get; }
    public ConfigEntry<float> RainDensity { get; }
    public ConfigEntry<bool> CanopyRainEnabled { get; }
    public ConfigEntry<bool> CanopyShaderEnabled { get; }
    public ConfigEntry<bool> TerrainRainEnabled { get; }
    public ConfigEntry<bool> RainAtmosphereEnabled { get; }
    public ConfigEntry<bool> LightningEnabled { get; }
    public ConfigEntry<bool> ReducedFlashes { get; }

    public ConfigEntry<KeyCode> ConsoleKey { get; }
    public ConfigEntry<bool> ConsoleKeyRequiresCtrl { get; }
    public ConfigEntry<float> AtmosphericHaze { get; }
    public ConfigEntry<bool> TerrainSnowEnabled { get; }
    public ConfigEntry<float> CloudFuzz { get; }

    public WeatherSettings(SettingsSection weather)
    {
        Enabled = weather.Switch("Enabled", true,
            "Enable the Weather module: the ENV bezel screen, native weather transitions and local rain.");

        SeedMode = weather.Entry("SeedMode", WeatherSeedMode.Random,
            "Where the weather comes from: Random (a fresh sky every launch), Mission (the same sky " +
            "for the same mission) or Fixed (FixedSeed). Host only.");

        FixedSeed = weather.Entry("FixedSeed", 0,
            "The seed used when SeedMode is Fixed, 1 to 16777215. 0 means Random.",
            new AcceptableValueRange<int>(0, WeatherSeed.MaxFixed));

        MinConditions = weather.HostNumber(4, "MinConditions", 0.05f, 0.0f, 0.40f, 0.05f,
            "Minimum weather condition index (0.0 = completely clear).",
            MfdStrings.Settings.ClearestSky,
            MfdStrings.Options.WorldMinConditionsTip,
            v => Mathf.RoundToInt(v * 100f) + "%", HostSettingsPage.Effects);

        MaxConditions = weather.HostNumber(5, "MaxConditions", 0.88f, 0.50f, 1.0f, 0.02f,
            "Maximum weather condition index (0.8+ enables rain and heavy overcast).",
            MfdStrings.Settings.StormiestSky,
            MfdStrings.Options.WorldMaxConditionsTip,
            v => Mathf.RoundToInt(v * 100f) + "%", HostSettingsPage.Effects);

        WindVariability = weather.HostNumber(6, "WindVariability", 0.5f, 0.0f, 1.0f, 0.1f,
            "Wind heading variation as weather changes (0 = static, 1 = 45 degrees). Mission wind speed is preserved.",
            MfdStrings.Settings.WindVariability,
            MfdStrings.Options.WorldWindVariabilityTip,
            v => Mathf.RoundToInt(v * 100f) + "%", HostSettingsPage.Effects);

        TurbulenceMultiplier = weather.HostNumber(7, "TurbulenceMultiplier", 1.0f, 0.1f, 3.0f, 0.1f,
            "Multiplier for the mission baseline turbulence; rain presets never amplify it automatically.",
            MfdStrings.Settings.Turbulence,
            MfdStrings.Options.WorldTurbulenceMultiplierTip,
            v => $"{v:F1}x", HostSettingsPage.Effects);

        // Visual quality keys collapsed into [Effects] VisualQuality slider; kept bound for SimHooks & ConfigKeyTripwireTests.
        RainVisualsEnabled = weather.Entry("RainVisualsEnabled", true,
            "Legacy rain FX switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        CanopyRainEnabled = weather.Entry("CanopyRainEnabled", true,
            "Legacy canopy droplets switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        CanopyShaderEnabled = weather.Entry("CanopyShaderEnabled", true,
            "Draw rain and airflow runoff on automatically discovered nearby glass submeshes, " +
            "preserving original glass materials. Requires CanopyRainEnabled. Residual drops dry with airspeed. " +
            "Fallback particles require readable glass geometry; otherwise canopy effects stay off.");

        TerrainRainEnabled = weather.Entry("WetGroundEnabled", true,
            "Legacy terrain wetness & relief switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        TerrainSnowEnabled = weather.Entry("TerrainSnowEnabled", true,
            "Legacy dynamic snow switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        RainDensity = weather.Entry("RainDensity", 1.0f,
            "Legacy rain density multiplier (driven by [Effects] VisualQuality; kept for config compatibility).",
            new AcceptableValueRange<float>(0.25f, 2.0f));

        RainAudioEnabled = weather.ClientToggle("RainAudioEnabled", true,
            "Client-local weather and environment ambience: rain rush, canopy patter, storm/ramp wind, ocean surf and distance-staged thunder through the game's effects mixer. Applies now.",
            MfdStrings.Settings.RainSound,
            MfdStrings.Options.WorldRainAudioEnabledTip,
            SettingsTab.Visuals, "AUDIO");

        RainAtmosphereEnabled = weather.Entry("RainAtmosphereEnabled", true,
            "Thicken and grey the haze and dim ambient light under local rain. Layered on the " +
            "game's own sky each frame and restored when the rain stops.");

        ReducedFlashes = weather.ClientToggle("ReducedFlashes", false,
            "Suppress visible storm bolts and cloud flashes while independently enabled storm audio remains available.",
            MfdStrings.Settings.ReducedFlashes,
            MfdStrings.Options.WorldReducedFlashesTip,
            SettingsTab.Visuals, "IMMERSION");

        Quality = weather.ClientChoice("Quality", WeatherQuality.Auto,
            "Cloud quality tier. Auto follows [Effects] VisualQuality, and moving that slider sets Auto again. The others set " +
            "CloudSteps, CloudFarSteps, CloudHalfResolution and CloudTemporalUpdate together; changing one of those by hand shows Custom. Applies now.",
            MfdStrings.Settings.CloudQuality,
            MfdStrings.Options.WorldQualityTip,
            new[] { MfdStrings.SettingsUi.Auto, MfdStrings.Settings.Low, MfdStrings.Settings.Medium, MfdStrings.Settings.High, MfdStrings.Settings.Ultra, MfdStrings.Settings.Custom },
            SettingsTab.Visuals, "CLOUDS",
            values: new[] { WeatherQuality.Auto, WeatherQuality.Low, WeatherQuality.Medium, WeatherQuality.High, WeatherQuality.Ultra, WeatherQuality.Custom });

        CloudHalfResolution = weather.ClientToggle("CloudHalfResolution", true,
            "March the volumetric clouds at half resolution and upsample them along scene depth " +
            "(about four times cheaper on the GPU). Off draws every pixel at full resolution. Applies now.",
            MfdStrings.Settings.HalfResClouds,
            MfdStrings.Options.WorldCloudHalfResolutionTip,
            out ClientSettingToggle halfRes, SettingsTab.Visuals, "CLOUDS");

        CloudTemporalUpdate = weather.ClientToggle("CloudTemporalUpdate", true,
            "With half-resolution clouds, blend every frame into the reprojected sky of the frames before it, " +
            "which smooths the march's grain away. Off smooths each frame on its own, which is a little softer. Applies now.",
            MfdStrings.Settings.TemporalClouds,
            MfdStrings.Options.WorldCloudTemporalUpdateTip,
            SettingsTab.Visuals, "CLOUDS", null, halfRes);

        // The defaults of the four rows are what the slider's default gives, so a page reset ends on Auto.
        CloudSteps = weather.ClientLevel("CloudSteps", 64f,
            "Ray-march detail. CloudSteps and CloudFarSteps together set how short the steps " +
            "through cloud are. More steps sharpen the cloud; fewer soften it and cost less. Applies now.",
            24f, 96f, 8f,
            MfdStrings.Settings.NearDetail,
            MfdStrings.Options.WorldCloudStepsTip,
            SettingsTab.Visuals, "CLOUDS", v => v.ToString("0"));

        CloudFarSteps = weather.ClientLevel("CloudFarSteps", 20f,
            "Ray-march detail, added to CloudSteps. Applies now.",
            8f, 64f, 4f,
            MfdStrings.Settings.FarDetail,
            MfdStrings.Options.WorldCloudFarStepsTip,
            SettingsTab.Visuals, "CLOUDS", v => v.ToString("0"));

        SunShaftsEnabled = weather.Entry("SunShaftsEnabled", true,
            "Legacy sun shafts switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        AtmosphericHaze = weather.Entry("AtmosphericHaze", 0.45f,
            "Legacy atmospheric haze strength (driven by [Effects] VisualQuality; kept for config compatibility).",
            new AcceptableValueRange<float>(0f, 1f));

        SkyPhenomenaEnabled = weather.Entry("SkyPhenomenaEnabled", true,
            "Legacy aurora & sprites switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        LightningEnabled = weather.Entry("LightningEnabled", true,
            "Legacy storm lightning switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        DarkNightsEnabled = weather.Entry("DarkNightsEnabled", true,
            "Legacy darker nights switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        OceanWavesEnabled = weather.Entry("OceanWavesEnabled", true,
            "Legacy ocean waves switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        SeaSprayEnabled = weather.Entry("SeaSprayEnabled", true,
            "Legacy sea spray switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        OceanInteractionsEnabled = weather.Entry("OceanInteractionsEnabled", true,
            "Legacy ocean wakes & downwash switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        ConsoleKey = weather.Entry("ConsoleKey", KeyCode.O,
            "Opens the weather console. The host can set and hold states, force storm set-pieces " +
            "and re-roll the cloud layout. Clients are read-only. Set to None to disable.");

        ConsoleKeyRequiresCtrl = weather.Entry("ConsoleKeyRequiresCtrl", true,
            "Require holding Ctrl with the weather console key (Ctrl+O by default).");

        CloudFuzz = weather.Entry("CloudFuzz", 0.5f,
            "How soft the edges of the volumetric clouds are. 0 gives firm, lumpy outlines. 1 gives " +
            "feathered edges and thin sunlit strands around every cloud. Costs next to nothing. Client-local; applies now.",
            new AcceptableValueRange<float>(0f, 1f));

        FxBus.SetReducedFlashes(ReducedFlashes.Value);
        EventHandler onReducedFlashes = (_, __) => FxBus.SetReducedFlashes(ReducedFlashes.Value);
        EventHandler onQuality = (_, __) => ApplyQuality();
        EventHandler onCloudParams = (_, __) => SyncQuality();

        ReducedFlashes.SettingChanged += onReducedFlashes;
        Quality.SettingChanged += onQuality;
        CloudSteps.SettingChanged += onCloudParams;
        CloudFarSteps.SettingChanged += onCloudParams;
        CloudHalfResolution.SettingChanged += onCloudParams;
        CloudTemporalUpdate.SettingChanged += onCloudParams;
        FxBus.ProfileChanged += FollowSlider;
        if (Quality.Value == WeatherQuality.Custom) SyncQuality();
        else ApplyQuality();

        weather.OnTeardown(() =>
        {
            ReducedFlashes.SettingChanged -= onReducedFlashes;
            Quality.SettingChanged -= onQuality;
            CloudSteps.SettingChanged -= onCloudParams;
            CloudFarSteps.SettingChanged -= onCloudParams;
            CloudHalfResolution.SettingChanged -= onCloudParams;
            CloudTemporalUpdate.SettingChanged -= onCloudParams;
            FxBus.ProfileChanged -= FollowSlider;
        });
    }

    private void ApplyQuality()
    {
        if (Quality.Value == WeatherQuality.Auto)
        {
            FxBus.SetLegacyCloudOverride(null, null, null, null);
            FollowSlider();
            return;
        }
        int i = (int)Quality.Value;
        if (i >= QualityTiers.Length) return;
        SetRows(QualityTiers[i].Near, QualityTiers[i].Far, QualityTiers[i].Half, QualityTiers[i].Temporal);
        FxBus.SetLegacyCloudOverride(CloudSteps.Value, CloudFarSteps.Value, CloudHalfResolution.Value, CloudTemporalUpdate.Value);
    }

    // Moving the Visual quality slider clears the override: the clouds are its again, and the rows show what it gives.
    private void FollowSlider()
    {
        if (applyingQuality || FxBus.LegacyOverrides.CloudNearSteps.HasValue) return;
        if (Quality.Value != WeatherQuality.Auto)
        {
            Quality.Value = WeatherQuality.Auto; // comes back here through ApplyQuality
            return;
        }
        // The chosen tier, not the live profile: that one steps down and up with the frame rate.
        VisualProfile chosen = VisualProfile.For(FxBus.SelectedVisualTier, VisualProfile.DefaultOptimization);
        SetRows(chosen.CloudNearSteps, chosen.CloudFarSteps, chosen.CloudHalfRes, chosen.CloudTemporal);
    }

    private void SetRows(float near, float far, bool half, bool temporal)
    {
        if (Mathf.Approximately(CloudSteps.Value, near) && Mathf.Approximately(CloudFarSteps.Value, far) &&
            CloudHalfResolution.Value == half && CloudTemporalUpdate.Value == temporal) return;
        applyingQuality = true;
        ConfigFile file = Quality.ConfigFile;
        bool save = file.SaveOnConfigSet;
        file.SaveOnConfigSet = false;
        try
        {
            CloudSteps.Value = near;
            CloudFarSteps.Value = far;
            CloudHalfResolution.Value = half;
            CloudTemporalUpdate.Value = temporal;
        }
        finally
        {
            file.SaveOnConfigSet = save;
            applyingQuality = false;
        }
        if (save) file.Save();
    }

    private void SyncQuality()
    {
        if (applyingQuality) return;
        int match = System.Array.FindIndex(QualityTiers, t => Mathf.Approximately(t.Near, CloudSteps.Value) &&
            Mathf.Approximately(t.Far, CloudFarSteps.Value) && t.Half == CloudHalfResolution.Value &&
            t.Temporal == CloudTemporalUpdate.Value);
        FxBus.SetLegacyCloudOverride(CloudSteps.Value, CloudFarSteps.Value, CloudHalfResolution.Value, CloudTemporalUpdate.Value);
        Quality.Value = match < 0 ? WeatherQuality.Custom : (WeatherQuality)match;
    }
}
