using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.ThreatPicture;
using BoscaliSummer.Features.Autopilot.Configuration;
using BoscaliSummer.Features.Chatter.Configuration;
using BoscaliSummer.Features.CockpitControls.Configuration;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Features.Comms.Configuration;
using BoscaliSummer.Features.DynamicOperations.Configuration;
using BoscaliSummer.Features.Events.Configuration;
using BoscaliSummer.Features.FireAndDestruction.Configuration;
using BoscaliSummer.Features.HighCommand.Configuration;
using BoscaliSummer.Features.Hud.Configuration;
using BoscaliSummer.Features.Immersion.Configuration;
using BoscaliSummer.Features.Performance.Configuration;
using BoscaliSummer.Features.Progression.Configuration;
using BoscaliSummer.Features.QoL.Configuration;
using BoscaliSummer.Features.Radio.Configuration;
using BoscaliSummer.Features.Spooktober.Kaiju.Configuration;
using BoscaliSummer.Features.Squad.Configuration;
using BoscaliSummer.Features.Strategic.Nation.Configuration;
using BoscaliSummer.Features.Support.Configuration;
using BoscaliSummer.Features.TheaterOps.Configuration;
using BoscaliSummer.Features.Trenches.Configuration;
using BoscaliSummer.Features.UrbanCombat.Configuration;
using BoscaliSummer.Features.Vanguard.Configuration;
using BoscaliSummer.Features.Weather.Configuration;
using BoscaliSummer.Features.Wing.Configuration;

namespace BoscaliSummer.Core.Config
{
    internal sealed class ModConfiguration
    {
        public ConfigEntry<bool> MissionAskAtStart { get; }
        public ConfigEntry<string> MissionDisabledModules { get; }
        public ConfigEntry<string> MissionRemembered { get; }
        public FireAndDestructionSettings FireAndDestruction { get; }
        public UrbanCombatSettings UrbanCombat { get; }
        public RadioSettings Radio { get; }
        public WingConfig Wing { get; }
        public ProgressionSettings Progression { get; }
        public SquadSettings Squad { get; }
        public SupportSettings Support { get; }
        public CommandSettings Command { get; }
        public HighCommandSettings HighCommand { get; }
        public NationSettings Nation { get; }
        public IntelSettings Intel { get; }
        public TheaterOpsSettings TheaterOps { get; }
        public DynamicOperationsSettings DynamicOperations { get; }
        public TrenchesSettings Trenches { get; }
        public KaijuSettings Kaiju { get; }
        public BoscaliSummer.Features.Spooktober.Configuration.SpooktoberSettings Spooktober { get; }
        public BoscaliSummer.Features.Ares.Configuration.AresSettings Ares { get; }
        public EventsSettings Events { get; }
        public CommsSettings Comms { get; }
        public QoLSettings QoL { get; }
        public AutopilotSettings Autopilot { get; }
        public CockpitControlsSettings CockpitControls { get; }
        public ImmersionSettings Immersion { get; }
        public HudSettings TacBoard { get; }
        public DiagnosticSettings Diagnostics { get; }
        public WeatherSettings Weather { get; }
        public PerformanceSettings Performance { get; }
        public BoscaliSummer.Features.Scenario.Configuration.ScenarioSettings Scenario { get; }
        public BoscaliSummer.Features.Pmc.Configuration.PmcSettings Pmc { get; }
        public BoscaliSummer.Features.Effects.Configuration.EffectsSettings Effects { get; }
        public BoscaliSummer.Features.CombatAdjust.Configuration.CombatAdjustSettings CombatAdjust { get; }
        public BoscaliSummer.Features.Compatibility.Configuration.CompatibilitySettings Compatibility { get; }
        public BoscaliSummer.Features.SeaStructures.Configuration.SeaStructureSettings SeaStructures { get; }
        public BoscaliSummer.Features.Megaplane.MegaplaneSettings Megaplane { get; }
        public ChatterSettings Chatter { get; }
        public ConfigEntry<KeyCode> MiscMenuKey { get; }
        public DroneControlSettings DroneControls { get; }

        public ModConfiguration(ConfigFile config)
        {
            bool saveOnSet = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try
            {
                MissionAskAtStart = config.Bind("Mission", "AskAtStart", true,
                    "Ask at the start of each mission which Boscali Summer systems run in it. " +
                    "The prompt switches this off when you choose never to be asked.");
                MissionDisabledModules = config.Bind("Mission", "DisabledModules", "",
                    "Module ids switched off by the last mission-start answer, comma separated. Empty runs everything.");
                MissionRemembered = config.Bind("Mission", "RememberedMissions", "{}",
                    "Answers remembered per mission name (JSON: mission name to switched-off module ids). " +
                    "Set to {} to be asked on those missions again.");
                FireAndDestruction = new FireAndDestructionSettings(config);
                UrbanCombat = new UrbanCombatSettings(config);
                Radio = new RadioSettings(config);
                Wing = new WingConfig(config);
                Progression = new ProgressionSettings(config);
                Squad = new SquadSettings(config);
                Support = new SupportSettings(config);
                Command = new CommandSettings(config);
                HighCommand = new HighCommandSettings(config);
                Nation = new NationSettings(config);
                Intel = new IntelSettings(config);
                TheaterOps = new TheaterOpsSettings(config);
                DynamicOperations = new DynamicOperationsSettings(config);
                Trenches = new TrenchesSettings(config);
                Kaiju = new KaijuSettings(config);
                Spooktober = new BoscaliSummer.Features.Spooktober.Configuration.SpooktoberSettings(config);
                Ares = new BoscaliSummer.Features.Ares.Configuration.AresSettings(config);
                Events = new EventsSettings(config);
                Comms = new CommsSettings(config);
                QoL = new QoLSettings(config);
                Autopilot = new AutopilotSettings(config);
                CockpitControls = new CockpitControlsSettings(config);
                Autopilot.HoldKeys = new[] { Wing.KeyApLevel, Wing.KeyApHeading, Wing.KeyApAltitude, Wing.KeyApVerticalSpeed, Wing.KeyApSpeed, Wing.KeyApOff };
                Immersion = new ImmersionSettings(config);
                TacBoard = new HudSettings(config);
                Diagnostics = new DiagnosticSettings(config);
                Weather = new WeatherSettings(config);
                Performance = new PerformanceSettings(config);
                Scenario = new BoscaliSummer.Features.Scenario.Configuration.ScenarioSettings(config);
                Pmc = new BoscaliSummer.Features.Pmc.Configuration.PmcSettings(config);
                Effects = new BoscaliSummer.Features.Effects.Configuration.EffectsSettings(config);
                CombatAdjust = new BoscaliSummer.Features.CombatAdjust.Configuration.CombatAdjustSettings(config);
                Compatibility = new BoscaliSummer.Features.Compatibility.Configuration.CompatibilitySettings(config);
                SeaStructures = new BoscaliSummer.Features.SeaStructures.Configuration.SeaStructureSettings(config);
                Megaplane = new BoscaliSummer.Features.Megaplane.MegaplaneSettings(config);
                Chatter = new ChatterSettings(config);
                MiscMenuKey = config.Bind("Keys", "MiscMenuKey", KeyCode.F7,
                    "Toggle the standalone MISC (ARES / EXTRAS) window directly, including when the tactical map extension (AVIONICS) is turned off. None disables the shortcut.");
                DroneControls = new DroneControlSettings(config);
                LegacyConfigMigration.RemoveEntries(config);
                if (LegacyConfigMigration.RetireModuleId(this, "effects"))
                {
                    Effects.Enabled.Value = false;
                    Effects.Cinematic.Enabled.Value = false;
                    Effects.Dithering.Value = false;
                    Effects.EdgeSmoothing.Value = BoscaliSummer.Features.Effects.Domain.EdgeSmoothing.Game;
                }
                if (LegacyConfigMigration.RetireModuleId(this, "nation")) Nation.Enabled.Value = false;

                ConfigMenu.Apply(config);
            }
            finally
            {
                config.SaveOnConfigSet = saveOnSet;
            }
            config.Save();
        }
    }
}
