using BepInEx.Configuration;
using BoscaliSummer.Core.Chatter;
using UnityEngine;

namespace BoscaliSummer.Features.Chatter.Configuration
{
    internal sealed class ChatterSettings
    {
        public ConfigEntry<bool> AwacsEnabled { get; }
        public ConfigEntry<bool> GroundForcesEnabled { get; }
        public ConfigEntry<bool> NavalEnabled { get; }
        public ConfigEntry<bool> CommandEnabled { get; }
        public ConfigEntry<bool> TowerEnabled { get; }
        public ConfigEntry<bool> WingmenEnabled { get; }
        public ConfigEntry<bool> AlliedFlightsEnabled { get; }
        public ConfigEntry<bool> EnemySigintEnabled { get; }
        public ConfigEntry<float> AwacsVolume { get; }
        public ConfigEntry<float> GroundForcesVolume { get; }
        public ConfigEntry<float> NavalVolume { get; }
        public ConfigEntry<float> CommandVolume { get; }
        public ConfigEntry<float> TowerVolume { get; }
        public ConfigEntry<float> WingmenVolume { get; }
        public ConfigEntry<float> AlliedFlightsVolume { get; }
        public ConfigEntry<float> EnemySigintVolume { get; }
        public ConfigEntry<ChatterDensity> TrafficDensity { get; }
        public ConfigEntry<bool> RadioEffects { get; }

        // Indexed by (int)ChatterChannel.
        private readonly ConfigEntry<bool>[] toggles;
        private readonly ConfigEntry<float>[] volumes;

        public ChatterSettings(ConfigFile config)
        {
            const string section = "Chatter";

            AwacsEnabled = config.Bind(section, "AwacsEnabled", true,
                "Play AWACS (SKYWATCH) traffic: radar contact, bandits, missiles, SAM launches, kills and fuel/gear reminders.");
            GroundForcesEnabled = config.Bind(section, "GroundForcesEnabled", true,
                "Play ground forces and paratrooper traffic: base captures, withdrawals and air assault insertions.");
            NavalEnabled = config.Bind(section, "NavalEnabled", true,
                "Play naval traffic: carrier evacuation orders and friendly ship loss reports.");
            CommandEnabled = config.Bind(section, "CommandEnabled", true,
                "Play theater command traffic: world events, operations, OPS perks, contracts, drones and support control.");
            TowerEnabled = config.Bind(section, "TowerEnabled", true,
                "Play airfield tower traffic: startup, taxi, landing clearances, takeoff calls and airfield attack alarms.");
            WingmenEnabled = config.Bind(section, "WingmenEnabled", true,
                "Play wingman traffic: order acknowledgements, weapon calls, kills, damage and fuel calls.");
            AlliedFlightsEnabled = config.Bind(section, "AlliedFlightsEnabled", true,
                "Play allied AI flight traffic: nearby friendly kills, ejections and thanks.");
            EnemySigintEnabled = config.Bind(section, "EnemySigintEnabled", false,
                "Play rare intercepted enemy pilot transmissions (SIGINT) from aircraft you are fighting.");
            AwacsVolume = BindVolume(config, "AwacsVolume", 1f, "AWACS");
            GroundForcesVolume = BindVolume(config, "GroundForcesVolume", 1f, "ground forces");
            NavalVolume = BindVolume(config, "NavalVolume", 1f, "naval");
            CommandVolume = BindVolume(config, "CommandVolume", 1f, "theater command");
            TowerVolume = BindVolume(config, "TowerVolume", 1f, "airfield tower");
            WingmenVolume = BindVolume(config, "WingmenVolume", 1f, "wingman");
            AlliedFlightsVolume = BindVolume(config, "AlliedFlightsVolume", 1f, "allied flight");
            EnemySigintVolume = BindVolume(config, "EnemySigintVolume", 0.8f, "enemy SIGINT");
            TrafficDensity = config.Bind(section, "TrafficDensity", ChatterDensity.Standard,
                "How much routine radio traffic airs. Minimal: no ambient chatter, long gaps between status calls. " +
                "Standard: routine calls with breathing room. Full: everything, short gaps. Combat and emergency calls are not thinned.");
            RadioEffects = config.Bind(section, "RadioEffects", true,
                "Process voices like real radios (band-pass, distortion, static and battlefield beds per channel). " +
                "Off plays clean, dry voices; key-up clicks and squelch tails stay.");

            toggles = new[] { AwacsEnabled, GroundForcesEnabled, NavalEnabled, CommandEnabled, TowerEnabled, WingmenEnabled, AlliedFlightsEnabled, EnemySigintEnabled };
            volumes = new[] { AwacsVolume, GroundForcesVolume, NavalVolume, CommandVolume, TowerVolume, WingmenVolume, AlliedFlightsVolume, EnemySigintVolume };
        }

        private static ConfigEntry<float> BindVolume(ConfigFile config, string key, float value, string what) =>
            config.Bind("Chatter", key, value, new ConfigDescription("Volume of " + what + " traffic, on top of the military receiver volume.",
                new AcceptableValueRange<float>(0f, 1f)));

        public ChatterDensity Density { get => TrafficDensity.Value; set => TrafficDensity.Value = value; }
        public bool Effects => RadioEffects.Value;

        public bool Allows(ChatterChannel channel) => (int)channel >= toggles.Length || toggles[(int)channel].Value;
        public float Volume(ChatterChannel channel) => (int)channel < volumes.Length ? volumes[(int)channel].Value : 1f;

        public void SetEnabled(ChatterChannel channel, bool on)
        {
            if ((int)channel < toggles.Length) toggles[(int)channel].Value = on;
        }

        public void SetVolume(ChatterChannel channel, float volume)
        {
            if ((int)channel < volumes.Length) volumes[(int)channel].Value = Mathf.Round(Mathf.Clamp01(volume) * 100f) / 100f;
        }
    }
}
