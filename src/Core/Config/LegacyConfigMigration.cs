using System.Collections.Generic;
using BepInEx.Configuration;
using Newtonsoft.Json;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Config
{
    internal static class LegacyConfigMigration
    {
        public static void RemoveEntries(ConfigFile config)
        {
            BindAndRemove(config, "AI", "Mode", string.Empty);
            BindAndRemove(config, "Maps", "CustomTreeMeshes", true);
            BindAndRemove(config, "Performance", "FrameRateCap", false);
            BindAndRemove(config, "Smoke", "Enabled", true);
            BindAndRemove(config, "Smoke", "Strength", 1f);
            BindAndRemove(config, "Smoke", "Ammo", 8);
            BindAndRemove(config, "Smoke", "CooldownSeconds", 1.25f);
            BindAndRemove(config, "Smoke", "PuffsPerSide", 5);
            BindAndRemove(config, "Smoke", "LifetimeSeconds", 16f);
            BindAndRemove(config, "Smoke", "MaximumRadius", 38f);
            BindAndRemove(config, "Smoke", "LogicalPuffLimit", 96);

            BindAndRemove(config, "Fires", "BulletChance", 0.00075f);
            BindAndRemove(config, "Fires", "ExplosiveChance", 0.025f);
            BindAndRemove(config, "Fires", "MaximumActiveSites", 24);
            BindAndRemove(config, "Fires", "LifetimeSeconds", 90f);
            BindAndRemove(config, "Fires", "MergeRadius", 72f);
            BindAndRemove(config, "Fires", "CellCooldownSeconds", 8f);
            BindAndRemove(config, "Fires", "ScorchRadius", 45f);
            BindAndRemove(config, "Fires", "ScorchRadiusScale", 0.72f);
            BindAndRemove(config, "Fires", "ForestIndexCellSize", 32f);
            BindAndRemove(config, "Fires", "SpreadEnabled", true);
            BindAndRemove(config, "Fires", "SpreadIntervalSeconds", 11f);
            BindAndRemove(config, "Fires", "SpreadDistance", 62f);
            BindAndRemove(config, "Fires", "SpreadGenerations", 2);

            BindAndRemove(config, "Visuals", "BloomIntensity", 0.4f);

            BindAndRemove(config, "Visuals", "AmbientOcclusionEnabled", false);

            BindAndRemove(config, "Visuals", "MotionBlurEnabled", true);

            BindAndRemove(config, "Immersion", "CockpitFloodLightEnabled", true);

            BindAndRemove(config, "Destruction", "MaximumPersistentRuins", 256);
            BindAndRemove(config, "Destruction", "MaximumRuinSmokeVisuals", 24);
            BindAndRemove(config, "Destruction", "MaximumCollapseBursts", 4);
            BindAndRemove(config, "Destruction", "HotRuinSeconds", 120f);
            BindAndRemove(config, "Buildings", "DamagedBelowHitPoints", 58f);
            BindAndRemove(config, "Garrisons", "MinimumPerZone", 2);
            BindAndRemove(config, "Garrisons", "MaximumPerZone", 4);
            BindAndRemove(config, "Garrisons", "DefenseDefinitionKey", string.Empty);
            BindAndRemove(config, "Garrisons", "DamageShaderEnabled", true);
            BindAndRemove(config, "Garrisons", "DamageHeatGlowEnabled", true);
            BindAndRemove(config, "Garrisons", "StrongholdHitPoints", 2500f);
            BindAndRemove(config, "Garrisons", "StrongholdPierceArmor", 25f);
            BindAndRemove(config, "Garrisons", "StrongholdBlastArmor", 50f);
            BindAndRemove(config, "Garrisons", "StrongholdDefenseType", "auto");
            BindAndRemove(config, "Air Assault", "InfantryPerFastRope", 8);

            BindAndRemove(config, "Command", "GridResolution", 32);

            BindAndRemove(config, "Command", "CheckerboardOpacity", 0.08f);

            BindAndRemove(config, "TheaterOps", "OperationSetupCost", 60f);
            BindAndRemove(config, "TheaterOps", "OperationCommitCost", 40f);

            BindAndRemove(config, "TheaterOps", "DirectorFactions", "PlayerFactions");
            BindAndRemove(config, "TheaterOps", "OperationOverheadCost", 25f);
            BindAndRemove(config, "TheaterOps", "OperationWaveBudget", 45f);
            BindAndRemove(config, "TheaterOps", "OperationMusterSeconds", 75f);
            BindAndRemove(config, "TheaterOps", "OperationPlanSeconds", 45f);
            BindAndRemove(config, "TheaterOps", "OperationLaunchDelaySeconds", 15f);
            BindAndRemove(config, "TheaterOps", "OperationWaveSeconds", 35f);
            BindAndRemove(config, "TheaterOps", "OperationWaveRetrySeconds", 8f);
            BindAndRemove(config, "TheaterOps", "OperationHoldSeconds", 90f);
            BindAndRemove(config, "TheaterOps", "OperationAssaultSeconds", 600f);

            BindAndRemove(config, "Support", "FortificationCost", 10f);
            BindAndRemove(config, "Support", "ArtilleryCost", 8f);
            BindAndRemove(config, "Support", "VehicleAirdrops", true);
            BindAndRemove(config, "Support", "VehicleAirdropCost", 12f);
            BindAndRemove(config, "Support", "ArtilleryDefinitionKey", string.Empty);

            BindAndRemove(config, "Support", "OrbitGapScale", 1f);

            BindAndRemove(config, "Weather", "RainEffects", true);
            BindAndRemove(config, "Weather", "RainEffectDensity", 1f);
            BindAndRemove(config, "Weather", "RainAudio", true);

            BindAndRemove(config, "Visuals", "Enabled", true);
            BindAndRemove(config, "Visuals", "CinematicPostFxEnabled", true);
            BindAndRemove(config, "Visuals", "BloomBoost", 1.35f);
            BindAndRemove(config, "Visuals", "SharpenEnabled", true);
            BindAndRemove(config, "Visuals", "SharpenStrength", 0.5f);
            BindAndRemove(config, "Visuals", "GForceEffectsEnabled", true);
            BindAndRemove(config, "Visuals", "FoliageDynamicsEnabled", true);
            BindAndRemove(config, "Visuals", "FoliageSwayStrength", 1f);
            BindAndRemove(config, "Visuals", "FxSpikeEnabled", true);
            BindAndRemove(config, "Visuals", "NvgGogglesEnabled", true);
            BindAndRemove(config, "Visuals", "NvgGain", 1f);
            BindAndRemove(config, "Visuals", "NvgTubes", 1);
            BindAndRemove(config, "Weather", "RainVolume", 0.75f);
            BindAndRemove(config, "Garrisons", "UrbanAmbience", true);
            BindAndRemove(config, "Garrisons", "UrbanAmbienceVolume", 0.7f);
            BindAndRemove(config, "Weather", "RainQuality", "High");
            BindAndRemove(config, "Weather", "RainOnCanopy", true);
            BindAndRemove(config, "Weather", "Hud", true);
            BindAndRemove(config, "Weather", "ForecastSteps", 8);
            BindAndRemove(config, "Weather", "ForecastStepMinutes", 5);
            BindAndRemove(config, "Weather", "DynamicWeather", true);
            BindAndRemove(config, "Weather", "StartRegime", 0);
            BindAndRemove(config, "Weather", "StormTurbulence", true);
            BindAndRemove(config, "Weather", "SensorEffects", true);
            BindAndRemove(config, "Weather", "LightningHazard", true);
            BindAndRemove(config, "Weather", "DebugControls", false);
            BindAndRemove(config, "Weather", "DebugRainPreview", -1f);
            BindAndRemove(config, "Weather", "Supercells", true);
            BindAndRemove(config, "Weather", "SupercellDetail", 0.6f);
            BindAndRemove(config, "Weather", "ReplaceVanillaClouds", false);
            BindAndRemove(config, "Weather", "CloudSortFudge", -100f);

            BindAndRemove(config, "Weather", "TransitionIntervalMinutes", 4f);
            BindAndRemove(config, "Weather", "TransitionDurationMinutes", 2f);
            BindAndRemove(config, "Weather", "RadarRangeKm", 40f);

            BindAndRemove(config, "Weather", "DebugControlsEnabled", true);
            BindAndRemove(config, "Weather", "DebugKey", "F11");
            BindAndRemove(config, "Weather", "DebugKeyRequiresCtrl", false);

            BindAndRemove(config, "Weather", "DynamicWeatherEnabled", true);
            BindAndRemove(config, "Weather", "StateIntervalMinutes", 5.0f);
            BindAndRemove(config, "Weather", "StateFadeSeconds", 60.0f);

            BindAndRemove(config, "WeatherFronts", "Enabled", true);
            BindAndRemove(config, "WeatherFronts", "LocalRendering", true);
            BindAndRemove(config, "WeatherFronts", "Seed", 13u);
            BindAndRemove(config, "WeatherFronts", "Heading", 90f);
            BindAndRemove(config, "WeatherFronts", "Speed", 25f);
            BindAndRemove(config, "WeatherFronts", "Width", 12000f);
            BindAndRemove(config, "WeatherFronts", "Base", 2000f);
            BindAndRemove(config, "WeatherFronts", "Top", 6000f);
            BindAndRemove(config, "WeatherFronts", "Intensity", 1f);
            BindAndRemove(config, "WeatherFronts", "Quality", "standard");
            BindAndRemove(config, "WeatherFronts", "DebugActions", false);

            BindAndRemove(config, "Campaign", "Enabled", true);
        }

        public static bool RetireModuleId(ModConfiguration settings, string id)
        {
            bool found = false;
            if (TryStrip(settings.MissionDisabledModules.Value, id, out string disabled))
            {
                settings.MissionDisabledModules.Value = disabled;
                found = true;
            }

            Dictionary<string, string> remembered;
            try { remembered = JsonConvert.DeserializeObject<Dictionary<string, string>>(settings.MissionRemembered.Value); }
            catch (JsonException) { remembered = null; }
            if (remembered == null) return found;
            bool rememberedChanged = false;
            foreach (string mission in new List<string>(remembered.Keys))
            {
                if (!TryStrip(remembered[mission], id, out string kept)) continue;
                remembered[mission] = kept;
                rememberedChanged = true;
            }
            if (rememberedChanged) settings.MissionRemembered.Value = JsonConvert.SerializeObject(remembered);
            return found || rememberedChanged;
        }

        private static bool TryStrip(string list, string id, out string stripped)
        {
            var ids = new List<string>(MissionProfile.Parse(list));
            stripped = list;
            if (ids.RemoveAll(each => each == id) == 0) return false;
            stripped = MissionProfile.Format(ids);
            return true;
        }

        // Retires a key like BindAndRemove but hands back the player's last value, for a setting that moved elsewhere.
        public static T TakeRetired<T>(ConfigFile config, string section, string key, T defaultValue)
        {
            T value = config.Bind(section, key, defaultValue).Value;
            config.Remove(new ConfigDefinition(section, key));
            return value;
        }

        private static void BindAndRemove<T>(ConfigFile config, string section, string key, T defaultValue)
        {
            config.Bind(section, key, defaultValue);
            config.Remove(new ConfigDefinition(section, key));
        }
    }
}
