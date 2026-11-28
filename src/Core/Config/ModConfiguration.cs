using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Modules.Autopilot.Configuration;
using BoscaliSummer.Modules.CockpitControls.Configuration;
using BoscaliSummer.Modules.Chatter.Configuration;
using BoscaliSummer.Modules.Command.Configuration;
using BoscaliSummer.Modules.Comms.Configuration;
using BoscaliSummer.Modules.DynamicOperations.Configuration;
using BoscaliSummer.Modules.Events.Configuration;
using BoscaliSummer.Modules.FireAndDestruction.Configuration;
using BoscaliSummer.Modules.HighCommand.Configuration;
using BoscaliSummer.Modules.Strategic.Nation.Configuration;
using BoscaliSummer.Modules.Hud.Configuration;
using BoscaliSummer.Modules.Immersion.Configuration;
using BoscaliSummer.Core.ThreatPicture;
using BoscaliSummer.Modules.Progression.Configuration;
using BoscaliSummer.Modules.Performance.Configuration;
using BoscaliSummer.Modules.QoL.Configuration;
using BoscaliSummer.Modules.Radio.Configuration;
using BoscaliSummer.Modules.Support.Configuration;
using BoscaliSummer.Modules.Squad.Configuration;
using BoscaliSummer.Modules.TheaterOps.Configuration;
using BoscaliSummer.Modules.Trenches.Configuration;
using BoscaliSummer.Modules.Spooktober.Kaiju.Configuration;
using BoscaliSummer.Modules.UrbanCombat.Configuration;
using BoscaliSummer.Modules.Vanguard.Configuration;
using BoscaliSummer.Modules.Weather.Configuration;
using BoscaliSummer.Modules.Wing.Configuration;
using BoscaliSummer.Core.Diagnostics;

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
        public BoscaliSummer.Modules.Spooktober.Configuration.SpooktoberSettings Spooktober { get; }
        public BoscaliSummer.Modules.Ares.Configuration.AresSettings Ares { get; }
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
        public BoscaliSummer.Modules.Scenario.Configuration.ScenarioSettings Scenario { get; }
        public BoscaliSummer.Modules.Pmc.Configuration.PmcSettings Pmc { get; }
        public BoscaliSummer.Modules.Effects.Configuration.EffectsSettings Effects { get; }
        public BoscaliSummer.Modules.CombatAdjust.Configuration.CombatAdjustSettings CombatAdjust { get; }
        public BoscaliSummer.Modules.Compatibility.Configuration.CompatibilitySettings Compatibility { get; }
        public BoscaliSummer.Modules.SeaStructures.Configuration.SeaStructureSettings SeaStructures { get; }
        public BoscaliSummer.Modules.Megaplane.MegaplaneSettings Megaplane { get; }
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
                Spooktober = new BoscaliSummer.Modules.Spooktober.Configuration.SpooktoberSettings(config);
                Ares = new BoscaliSummer.Modules.Ares.Configuration.AresSettings(config);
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
                Scenario = new BoscaliSummer.Modules.Scenario.Configuration.ScenarioSettings(config);
                Pmc = new BoscaliSummer.Modules.Pmc.Configuration.PmcSettings(config);
                Effects = new BoscaliSummer.Modules.Effects.Configuration.EffectsSettings(config);
                CombatAdjust = new BoscaliSummer.Modules.CombatAdjust.Configuration.CombatAdjustSettings(config);
                Compatibility = new BoscaliSummer.Modules.Compatibility.Configuration.CompatibilitySettings(config);
                SeaStructures = new BoscaliSummer.Modules.SeaStructures.Configuration.SeaStructureSettings(config);
                Megaplane = new BoscaliSummer.Modules.Megaplane.MegaplaneSettings(config);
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
                    Effects.EdgeSmoothing.Value = BoscaliSummer.Modules.Effects.Domain.EdgeSmoothing.Game;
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
