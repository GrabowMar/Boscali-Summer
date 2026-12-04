using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Configuration
{
    internal sealed class WeatherSettings
    {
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

        public WeatherSettings(ConfigFile config)
        {
            const string section = "Weather";

            Enabled = config.Bind(section, "Enabled", true,
                "Enable the Weather module: the ENV bezel screen, native weather transitions and local rain.");

            TapeMoves = config.Bind(section, "TapeMoves", false,
                "Let weather systems cross the map over mission time. Off (the default) holds the sky where it is " +
                "(the weather console can still change it).");

            Pace = config.Bind(section, "Pace", TapePace.DefaultPace,
                new ConfigDescription(
                    "How fast weather systems cross the map, 1 (slow) to 6 (fast). A stronger mission wind " +
                    "speeds them up.",
                    new AcceptableValueRange<int>(TapePace.MinPace, TapePace.MaxPace)));

            SeedMode = config.Bind(section, "SeedMode", WeatherSeedMode.Random,
                "Where the weather comes from: Random (a fresh sky every launch), Mission (the same sky " +
                "for the same mission) or Fixed (FixedSeed). Host only.");

            FixedSeed = config.Bind(section, "FixedSeed", 0,
                new ConfigDescription(
                    "The seed used when SeedMode is Fixed, 1 to 16777215. 0 means Random.",
                    new AcceptableValueRange<int>(0, WeatherSeed.MaxFixed)));

            MinConditions = config.Bind(section, "MinConditions", 0.05f,
                new ConfigDescription(
                    "Minimum weather condition index (0.0 = completely clear).",
                    new AcceptableValueRange<float>(0.0f, 0.40f)));

            MaxConditions = config.Bind(section, "MaxConditions", 0.88f,
                new ConfigDescription(
                    "Maximum weather condition index (0.8+ enables rain and heavy overcast).",
                    new AcceptableValueRange<float>(0.50f, 1.0f)));

            WindVariability = config.Bind(section, "WindVariability", 0.5f,
                new ConfigDescription(
                    "Wind heading variation as weather changes (0 = static, 1 = 45 degrees). Mission wind speed is preserved.",
                    new AcceptableValueRange<float>(0.0f, 1.0f)));

            TurbulenceMultiplier = config.Bind(section, "TurbulenceMultiplier", 1.0f,
                new ConfigDescription(
                    "Multiplier for the mission baseline turbulence; rain presets never amplify it automatically.",
                    new AcceptableValueRange<float>(0.1f, 3.0f)));

            RainVisualsEnabled = config.Bind(section, "RainVisualsEnabled", true,
                "Master for local rain-streak particles, canopy rain and rain haze. " +
                "Terrain wetness has a separate switch. Applies without restarting.");

            RainAudioEnabled = config.Bind(section, "RainAudioEnabled", true,
                "Client-local rain rush and canopy patter through the game's effects mixer. Applies now.");

            CinematicCloudsEnabled = config.Bind(section, "CinematicCloudsEnabled", true,
                "Render fly-through volumetric clouds and the atmospheric sky with sunset scattering and a natural night sky. " +
                "Falls back to the native sky when the shaders are unavailable; applies now.");

            SunShaftsEnabled = config.Bind(section, "SunShaftsEnabled", true,
                "Beams of light around the sun, cut by clouds, terrain and aircraft. " +
                "A quarter-resolution pass, drawn only while the sun is in or near the view; applies now.");

            SkyPhenomenaEnabled = config.Bind(section, "SkyPhenomenaEnabled", true,
                "Aurora curtains on clear nights, and red sprites and blue jets above distant night storms. " +
                "Two small particle systems, built only at night; applies now.");

            DarkNightsEnabled = config.Bind(section, "DarkNightsEnabled", true,
                "Darker nights: ambient light, haze and the sky dome dim to about a third under a new moon " +
                "(two fifths under a full one) and turn moonlit blue-grey, so stars and lights stand out. " +
                "Rides on RainAtmosphereEnabled; client-local; applies now.");

            OceanWavesEnabled = config.Bind(section, "OceanWavesEnabled", true,
                "Waves on the game's sea that follow the wind and build under storms: swell, whitecaps, gale streaks and surf. " +
                "Off restores the game's own water. Client-local; applies now.");

            SeaSprayEnabled = config.Bind(section, "SeaSprayEnabled", true,
                "Spray thrown up behind aircraft flying low and fast over water. Client-local; applies now.");

            OceanInteractionsEnabled = config.Bind(section, "OceanInteractionsEnabled", false,
                "Surface wakes behind moving ships and smoother aircraft downwash on the custom ocean. " +
                "Reuses four interaction slots; client-local and cosmetic. Requires OceanWavesEnabled; applies now.");

            CloudHalfResolution = config.Bind(section, "CloudHalfResolution", true,
                "March the volumetric clouds at half resolution and upsample them along scene depth " +
                "(about four times cheaper on the GPU). Off draws every pixel at full resolution. Applies now.");

            CloudTemporalUpdate = config.Bind(section, "CloudTemporalUpdate", true,
                "With half-resolution clouds: blend every frame into the reprojected sky of the frames before it, " +
                "which smooths the march's grain away. Off smooths each frame on its own (a little softer). Applies now.");

            CloudSteps = config.Bind(section, "CloudSteps", 72f,
                new ConfigDescription("Ray-march detail. CloudSteps and CloudFarSteps together set how short the steps " +
                    "through cloud are: more = sharper cloud, fewer = softer and cheaper. Applies now.", new AcceptableValueRange<float>(24f, 96f)));

            CloudFarSteps = config.Bind(section, "CloudFarSteps", 20f,
                new ConfigDescription("Ray-march detail, added to CloudSteps. Applies now.",
                    new AcceptableValueRange<float>(8f, 64f)));

            Quality = config.Bind(section, "Quality", WeatherQuality.Medium,
                "Cloud quality tier: sets CloudSteps, CloudFarSteps, CloudHalfResolution and CloudTemporalUpdate together. " +
                "Changing any of those by hand shows Custom. Applies now.");
            Quality.SettingChanged += (_, __) => ApplyQuality();
            CloudSteps.SettingChanged += (_, __) => SyncQuality();
            CloudFarSteps.SettingChanged += (_, __) => SyncQuality();
            CloudHalfResolution.SettingChanged += (_, __) => SyncQuality();
            CloudTemporalUpdate.SettingChanged += (_, __) => SyncQuality();

            RainDensity = config.Bind(section, "RainDensity", 1.0f,
                new ConfigDescription(
                    "Density multiplier for falling rain streaks. The 2500-particle budget stays fixed.",
                    new AcceptableValueRange<float>(0.25f, 2.0f)));

            CanopyRainEnabled = config.Bind(section, "CanopyRainEnabled", true,
                "Enable rain droplets on the local aircraft's canopy glass (falls back silently " +
                "when no canopy glass is found).");

            CanopyShaderEnabled = config.Bind(section, "CanopyShaderEnabled", true,
                "Draw rain and airflow runoff on automatically discovered nearby glass submeshes, " +
                "preserving original glass materials. Requires CanopyRainEnabled. Residual drops dry with airspeed. " +
                "Fallback particles require readable glass geometry; otherwise canopy effects stay off.");

            TerrainRainEnabled = config.Bind(section, "TerrainRainEnabled", false,
                "Wet darkening, puddles and sun glints on nearby native terrain, with gradual drying. " +
                "At most eight visible terrain submeshes receive an extra texture-free pass.");

            TerrainDetailEnabled = config.Bind(section, "TerrainDetailEnabled", false,
                "Subtle soil and rock relief on nearby terrain. At most four visible submeshes and 30,000 triangles " +
                "receive one extra detail pass, fading out within 1 km. Client-local; applies now.");

            LightningEnabled = config.Bind(section, "LightningEnabled", true,
                "Spatial storm lightning and delayed thunder. Client-local presentation; no aircraft physics changes.");
            ReducedFlashes = config.Bind(section, "ReducedFlashes", false,
                "Suppress visible storm bolts and cloud flashes while independently enabled storm audio remains available.");

            RainAtmosphereEnabled = config.Bind(section, "RainAtmosphereEnabled", true,
                "Thicken and grey the haze and dim ambient light under local rain. Layered on the " +
                "game's own sky each frame and restored when the rain stops.");

            ConsoleKey = config.Bind(section, "ConsoleKey", KeyCode.O,
                "Opens the weather console (host: set and hold states, force storm set-pieces, " +
                "re-roll the cloud layout; clients: read-only). Set to None to disable.");

            ConsoleKeyRequiresCtrl = config.Bind(section, "ConsoleKeyRequiresCtrl", true,
                "Require holding Ctrl with the weather console key (Ctrl+O by default).");

            AtmosphericHaze = config.Bind(section, "AtmosphericHaze", 0.45f,
                new ConfigDescription(
                    "Low-altitude aerial mist, depth haze and warm golden-hour horizon scatter (0 = native haze). " +
                    "Thins smoothly with altitude and boosts dawn/dusk sun shafts. Client-local; applies now.",
                    new AcceptableValueRange<float>(0.0f, 1.0f)));

            TerrainSnowEnabled = config.Bind(section, "TerrainSnowEnabled", true,
                "Snow cover on cold terrain across the whole map: builds up in snowfall, melts above freezing, and maps cold enough " +
                "start snow-covered. Driven by the terrain wet pass, so it requires TerrainRainEnabled. Client-local; applies now.");

            CloudFuzz = config.Bind(section, "CloudFuzz", 0.5f,
                new ConfigDescription("How soft the edges of the volumetric clouds are: 0 = firm cauliflower outlines, 1 = cotton candy, " +
                    "with feathered edges and thin sunlit strands around every cloud. Costs next to nothing. Client-local; applies now.",
                    new AcceptableValueRange<float>(0f, 1f)));
        }

        private static readonly (float Near, float Far, bool Half, bool Temporal)[] QualityTiers =
        {
            (48f, 16f, true, true),
            (72f, 20f, true, true),
            (96f, 32f, true, true),
            // Temporal was off here while it meant "redraw a quarter of the pixels a frame". It is the grain filter now: off is only softer.
            (96f, 64f, true, true),
        };
        private bool applyingQuality;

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

    internal enum WeatherQuality { Low, Medium, High, Ultra, Custom }
}
