using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

internal enum WeatherQuality { Low, Medium, High, Ultra, Custom }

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

internal sealed class WeatherSettings
{
    private static readonly (float Near, float Far, bool Half, bool Temporal)[] QualityTiers =
    {
        (48f, 16f, true, true),
        (72f, 20f, true, true),
        (96f, 32f, true, true),
        // Temporal was off here while it meant "redraw a quarter of the pixels a frame". It is the grain filter now: off is only softer.
        (96f, 64f, true, true),
    };

    private bool applyingQuality;

    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> TapeMoves { get; }
    public ConfigEntry<int> Pace { get; }
    public ConfigEntry<WeatherSeedMode> SeedMode { get; }
    public ConfigEntry<int> FixedSeed { get; }
    public ConfigEntry<float> MinConditions { get; }
    public ConfigEntry<float> MaxConditions { get; }
    public ConfigEntry<float> WindVariability { get; }
    public ConfigEntry<float> TurbulenceMultiplier { get; }

    public ConfigEntry<bool> RainVisualsEnabled { get; }
    public ConfigEntry<bool> RainAudioEnabled { get; }
    public ConfigEntry<bool> CinematicCloudsEnabled { get; }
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
    public ConfigEntry<bool> TerrainDetailEnabled { get; }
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

        TapeMoves = weather.HostToggle(1, "TapeMoves", false,
            "Let weather systems cross the map over mission time. Off (the default) holds the sky where it is " +
            "(the weather console can still change it).",
            "CHANGING WEATHER",
            "Weather systems cross the map over mission time. Off holds the sky where it is.",
            HostSettingsPage.Effects);

        Pace = weather.HostNumber(2, "Pace", TapePace.DefaultPace, TapePace.MinPace, TapePace.MaxPace, 1,
            "How fast weather systems cross the map, 1 (slow) to 6 (fast). A stronger mission wind speeds them up.",
            "WEATHER PACE",
            "How fast weather systems cross the map, 1 slow to 6 fast. A stronger mission wind speeds them up.",
            v => "PACE " + v, HostSettingsPage.Effects);

        SeedMode = weather.Entry("SeedMode", WeatherSeedMode.Random,
            "Where the weather comes from: Random (a fresh sky every launch), Mission (the same sky " +
            "for the same mission) or Fixed (FixedSeed). Host only.");

        FixedSeed = weather.Entry("FixedSeed", 0,
            "The seed used when SeedMode is Fixed, 1 to 16777215. 0 means Random.",
            new AcceptableValueRange<int>(0, WeatherSeed.MaxFixed));

        MinConditions = weather.HostNumber(4, "MinConditions", 0.05f, 0.0f, 0.40f, 0.05f,
            "Minimum weather condition index (0.0 = completely clear).",
            "CLEAREST SKY",
            "Lowest cloud cover the game's own fog and light may fall to.",
            v => Mathf.RoundToInt(v * 100f) + "%", HostSettingsPage.Effects);

        MaxConditions = weather.HostNumber(5, "MaxConditions", 0.88f, 0.50f, 1.0f, 0.02f,
            "Maximum weather condition index (0.8+ enables rain and heavy overcast).",
            "STORMIEST SKY",
            "Highest cloud cover the game's own fog and light may reach. Lower it to keep storms flyable.",
            v => Mathf.RoundToInt(v * 100f) + "%", HostSettingsPage.Effects);

        WindVariability = weather.HostNumber(6, "WindVariability", 0.5f, 0.0f, 1.0f, 0.1f,
            "Wind heading variation as weather changes (0 = static, 1 = 45 degrees). Mission wind speed is preserved.",
            "WIND VARIABILITY",
            "How strongly each weather state freshens or calms the mission wind.",
            v => Mathf.RoundToInt(v * 100f) + "%", HostSettingsPage.Effects);

        TurbulenceMultiplier = weather.HostNumber(7, "TurbulenceMultiplier", 1.0f, 0.1f, 3.0f, 0.1f,
            "Multiplier for the mission baseline turbulence; rain presets never amplify it automatically.",
            "TURBULENCE",
            "Multiplier on each weather state's turbulence over the mission's own.",
            v => $"{v:F1}x", HostSettingsPage.Effects);

        RainVisualsEnabled = weather.ClientToggle("RainVisualsEnabled", true,
            "Master for local rain-streak particles, canopy rain and rain haze. " +
            "Terrain wetness has a separate switch. Applies without restarting.",
            "RAIN FX",
            "Falling rain, canopy effects and rain haze. Terrain wetness has its own switch. Applies now.",
            out ClientSettingToggle rain, SettingsTab.Visuals, "RAIN");

        CanopyRainEnabled = weather.ClientToggle("CanopyRainEnabled", true,
            "Enable rain droplets on the local aircraft's canopy glass (falls back silently when no canopy glass is found).",
            "CANOPY DROPLETS",
            "Droplets beading and running on the canopy glass. Applies now.",
            SettingsTab.Visuals, "RAIN", ClientPreset.Light, rain);

        CanopyShaderEnabled = weather.Entry("CanopyShaderEnabled", true,
            "Draw rain and airflow runoff on automatically discovered nearby glass submeshes, " +
            "preserving original glass materials. Requires CanopyRainEnabled. Residual drops dry with airspeed. " +
            "Fallback particles require readable glass geometry; otherwise canopy effects stay off.");

        TerrainRainEnabled = weather.ClientToggle("TerrainRainEnabled", false,
            "Wet darkening, puddles and sun glints on nearby native terrain, with gradual drying. " +
            "At most eight visible terrain submeshes receive an extra texture-free pass.",
            "TERRAIN WET PASS",
            "Wet, darker ground near you in rain: extra nearby-terrain draw passes. Applies now.",
            out ClientSettingToggle wetPass, SettingsTab.Visuals, "RAIN", ClientPreset.Heavy);

        TerrainSnowEnabled = weather.ClientToggle("TerrainSnowEnabled", true,
            "Snow cover on cold terrain across the whole map: builds up in snowfall, melts above freezing, and maps cold enough " +
            "start snow-covered. Driven by the terrain wet pass, so it requires TerrainRainEnabled. Client-local; applies now.",
            "TERRAIN SNOW",
            "Snow settling on cold nearby ground and melting above freezing. Drawn in the wet pass at no extra draw cost. Applies now.",
            SettingsTab.Visuals, "RAIN", null, wetPass);

        TerrainDetailEnabled = weather.ClientToggle("TerrainDetailEnabled", false,
            "Subtle soil and rock relief on nearby terrain. At most four visible submeshes and 30,000 triangles " +
            "receive one extra detail pass, fading out within 1 km. Client-local; applies now.",
            "TERRAIN DETAIL",
            "Fine soil and rock relief nearby, fading into the native terrain at distance. Applies now.",
            SettingsTab.Visuals, "GROUND", ClientPreset.Heavy);

        RainDensity = weather.ClientLevel("RainDensity", 1.0f,
            "Density multiplier for falling rain streaks. The 2500-particle budget stays fixed.",
            0.25f, 2.0f, 0.25f,
            "RAIN DENSITY",
            "How many falling-rain streaks you see. The particle budget stays fixed.",
            SettingsTab.Visuals, "RAIN", requires: rain);

        RainAudioEnabled = weather.ClientToggle("RainAudioEnabled", true,
            "Client-local rain rush and canopy patter through the game's effects mixer. Applies now.",
            "RAIN SOUND",
            "Rain, canopy impact and distance-delayed thunder through the game's effects volume. Applies now.",
            SettingsTab.Visuals, "RAIN");

        RainAtmosphereEnabled = weather.Entry("RainAtmosphereEnabled", true,
            "Thicken and grey the haze and dim ambient light under local rain. Layered on the " +
            "game's own sky each frame and restored when the rain stops.");

        ReducedFlashes = weather.ClientToggle("ReducedFlashes", false,
            "Suppress visible storm bolts and cloud flashes while independently enabled storm audio remains available.",
            "REDUCED FLASHES",
            "Suppress visible lightning and storm flashes; independently enabled storm audio remains available.",
            SettingsTab.Visuals, "SKY");

        CinematicCloudsEnabled = weather.ClientToggle("CinematicCloudsEnabled", true,
            "Render fly-through volumetric clouds and the atmospheric sky with sunset scattering and a natural night sky. " +
            "Falls back to the native sky when the shaders are unavailable; applies now.",
            "CINEMATIC CLOUDS",
            "Volumetric clouds, atmospheric sky, sunset scattering and a faint galactic night sky. " +
            "Falls back to the native sky if the shaders are unavailable. Client-local; applies now.",
            out ClientSettingToggle clouds, SettingsTab.Visuals, "SKY", ClientPreset.Light);

        Quality = weather.ClientChoice("Quality", WeatherQuality.Medium,
            "Cloud quality tier: sets CloudSteps, CloudFarSteps, CloudHalfResolution and CloudTemporalUpdate together. " +
            "Changing any of those by hand shows Custom. Applies now.",
            "CLOUD QUALITY",
            "LOW: soft clouds, cheapest. MEDIUM: balanced clouds (default). HIGH: sharper clouds. " +
            "ULTRA: crisper far cloud, about a quarter more GPU cost than HIGH. " +
            "CUSTOM: your own mix from CLOUD DETAIL below.",
            new[] { "LOW", "MEDIUM", "HIGH", "ULTRA", "CUSTOM" },
            SettingsTab.Visuals, "WEATHER QUALITY", clouds,
            new WeatherQuality?[] { WeatherQuality.High, WeatherQuality.Medium, WeatherQuality.Low });

        CloudHalfResolution = weather.ClientToggle("CloudHalfResolution", true,
            "March the volumetric clouds at half resolution and upsample them along scene depth " +
            "(about four times cheaper on the GPU). Off draws every pixel at full resolution. Applies now.",
            "HALF-RES CLOUDS",
            "Draw clouds at half resolution and upscale (about 4x cheaper). Off draws every pixel at full resolution: " +
            "sharpest edges, heaviest cost.",
            out ClientSettingToggle halfRes, SettingsTab.Visuals, "CLOUD DETAIL", null, clouds);

        CloudTemporalUpdate = weather.ClientToggle("CloudTemporalUpdate", true,
            "With half-resolution clouds: blend every frame into the reprojected sky of the frames before it, " +
            "which smooths the march's grain away. Off smooths each frame on its own (a little softer). Applies now.",
            "TEMPORAL CLOUDS",
            "Blend each frame into the frames before it, which smooths the cloud grain away at full sharpness. " +
            "Off smooths each frame on its own: a little softer.",
            SettingsTab.Visuals, "CLOUD DETAIL", null, halfRes);

        CloudSteps = weather.ClientLevel("CloudSteps", 72f,
            "Ray-march detail. CloudSteps and CloudFarSteps together set how short the steps " +
            "through cloud are: more = sharper cloud, fewer = softer and cheaper. Applies now.",
            24f, 96f, 8f,
            "NEAR DETAIL",
            "Ray-march steps through nearby cloud. More steps = sharper, more defined cloud; fewer = softer and cheaper. HIGH: 96.",
            SettingsTab.Visuals, "CLOUD DETAIL", v => v.ToString("0"), clouds);

        CloudFarSteps = weather.ClientLevel("CloudFarSteps", 20f,
            "Ray-march detail, added to CloudSteps. Applies now.",
            8f, 64f, 4f,
            "FAR DETAIL",
            "Ray-march steps through distant cloud and the horizon. More steps = crisper far cloud. HIGH: 32.",
            SettingsTab.Visuals, "CLOUD DETAIL", v => v.ToString("0"), clouds);

        SunShaftsEnabled = weather.ClientToggle("SunShaftsEnabled", true,
            "Beams of light around the sun, cut by clouds, terrain and aircraft. " +
            "A quarter-resolution pass, drawn only while the sun is in or near the view; applies now.",
            "SUN SHAFTS",
            "Beams of light around the sun, cut by clouds, terrain and aircraft. Client-local; applies now.",
            SettingsTab.Visuals, "SKY", ClientPreset.Light);

        AtmosphericHaze = weather.ClientLevel("AtmosphericHaze", 0.45f,
            "Low-altitude aerial mist, depth haze and warm golden-hour horizon scatter (0 = native haze). " +
            "Thins smoothly with altitude and boosts dawn/dusk sun shafts. Client-local; applies now.",
            0f, 1f, 0.1f,
            "ATMOS HAZE",
            "Low-altitude aerial mist, depth haze and warm dawn/dusk horizon glow. 0 keeps native haze.",
            SettingsTab.Visuals, "SKY");

        SkyPhenomenaEnabled = weather.ClientToggle("SkyPhenomenaEnabled", true,
            "Aurora curtains on clear nights, and red sprites and blue jets above distant night storms. " +
            "Two small particle systems, built only at night; applies now.",
            "AURORA & SPRITES",
            "Aurora on clear nights; red sprites and blue jets above distant night storms. Client-local; applies now.",
            SettingsTab.Visuals, "SKY", ClientPreset.Light);

        LightningEnabled = weather.ClientToggle("LightningEnabled", true,
            "Spatial storm lightning and delayed thunder. Client-local presentation; no aircraft physics changes.",
            "LIGHTNING",
            "Storm lightning bolts, cloud flashes and delayed thunder. Client-local; applies now.",
            SettingsTab.Visuals, "SKY", ClientPreset.Light);

        DarkNightsEnabled = weather.ClientToggle("DarkNightsEnabled", true,
            "Darker nights: ambient light, haze and the sky dome dim to about a third under a new moon " +
            "(two fifths under a full one) and turn moonlit blue-grey, so stars and lights stand out. " +
            "Rides on RainAtmosphereEnabled; client-local; applies now.",
            "DARK NIGHTS",
            "Darker, moonlit blue-grey nights: a new moon is truly dark, a full moon lights the ground. Client-local; applies now.",
            SettingsTab.Visuals, "SKY");

        OceanWavesEnabled = weather.ClientToggle("OceanWavesEnabled", true,
            "Waves on the game's sea that follow the wind and build under storms: swell, whitecaps, gale streaks and surf. " +
            "Off restores the game's own water. Client-local; applies now.",
            "OCEAN WAVES",
            "Waves that follow the wind and build under storms, with whitecaps, gale streaks and surf. " +
            "Off restores the game's own water. Client-local; applies now.",
            out ClientSettingToggle oceanWaves, SettingsTab.Visuals, "SEA", ClientPreset.Light);

        SeaSprayEnabled = weather.ClientToggle("SeaSprayEnabled", true,
            "Spray thrown up behind aircraft flying low and fast over water. Client-local; applies now.",
            "SEA SPRAY",
            "Spray behind aircraft flying low and fast over water. Client-local; applies now.",
            SettingsTab.Visuals, "SEA", ClientPreset.Light);

        OceanInteractionsEnabled = weather.ClientToggle("OceanInteractionsEnabled", false,
            "Surface wakes behind moving ships and smoother aircraft downwash on the custom ocean. " +
            "Reuses four interaction slots; client-local and cosmetic. Requires OceanWavesEnabled; applies now.",
            "SURFACE WAKES",
            "Moving ships leave stern wakes; aircraft downwash breaks up the custom ocean surface. Requires OCEAN WAVES.",
            SettingsTab.Visuals, "SEA", ClientPreset.Heavy, oceanWaves);

        ConsoleKey = weather.Entry("ConsoleKey", KeyCode.O,
            "Opens the weather console (host: set and hold states, force storm set-pieces, " +
            "re-roll the cloud layout; clients: read-only). Set to None to disable.");

        ConsoleKeyRequiresCtrl = weather.Entry("ConsoleKeyRequiresCtrl", true,
            "Require holding Ctrl with the weather console key (Ctrl+O by default).");

        CloudFuzz = weather.Entry("CloudFuzz", 0.5f,
            "How soft the edges of the volumetric clouds are: 0 = firm cauliflower outlines, 1 = cotton candy, " +
            "with feathered edges and thin sunlit strands around every cloud. Costs next to nothing. Client-local; applies now.",
            new AcceptableValueRange<float>(0f, 1f));

        Quality.SettingChanged += (_, __) => ApplyQuality();
        CloudSteps.SettingChanged += (_, __) => SyncQuality();
        CloudFarSteps.SettingChanged += (_, __) => SyncQuality();
        CloudHalfResolution.SettingChanged += (_, __) => SyncQuality();
        CloudTemporalUpdate.SettingChanged += (_, __) => SyncQuality();
    }

    private void ApplyQuality()
    {
        int i = (int)Quality.Value;
        if (i >= QualityTiers.Length) return;
        applyingQuality = true;
        ConfigFile file = Quality.ConfigFile;
        bool save = file.SaveOnConfigSet;
        file.SaveOnConfigSet = false;
        try
        {
            CloudSteps.Value = QualityTiers[i].Near;
            CloudFarSteps.Value = QualityTiers[i].Far;
            CloudHalfResolution.Value = QualityTiers[i].Half;
            CloudTemporalUpdate.Value = QualityTiers[i].Temporal;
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
        Quality.Value = match < 0 ? WeatherQuality.Custom : (WeatherQuality)match;
    }
}
