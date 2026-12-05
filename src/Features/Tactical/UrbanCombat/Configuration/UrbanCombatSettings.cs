using BepInEx.Configuration;
using BoscaliSummer.Features.UrbanCombat.Domain;

namespace BoscaliSummer.Features.UrbanCombat.Configuration
{
    internal sealed class UrbanCombatSettings
    {
        public readonly ConfigEntry<bool> GarrisonsEnabled;
        public readonly ConfigEntry<int> GarrisonsPerZone;
        public readonly ConfigEntry<int> TroopsPerDeploy;
        public readonly ConfigEntry<int> AirDefenseCampsPerZone;
        public readonly ConfigEntry<bool> SiegeEnabled;
        public readonly ConfigEntry<float> SiegeDefenseScale;
        public readonly ConfigEntry<bool> SiegeArmorBonus;
        public readonly ConfigEntry<UrbanWarzoneLevel> WarzoneVisuals;
        public readonly ConfigEntry<bool> WarzoneAudio;
        public readonly ConfigEntry<bool> WarzoneCasualties;
        public readonly ConfigEntry<bool> StrikeSuppression;

        public UrbanCombatSettings(ConfigFile config)
        {
            GarrisonsEnabled = config.Bind("Garrisons", "Enabled", true,
                "Turn a few civilian buildings near owned airbases into defensive positions. " +
                "Also required by the Zone Fortification support action. " +
                "Host-authoritative: on a server, only the host's value applies.");
            GarrisonsPerZone = config.Bind("Garrisons", "BuildingsPerZone", 2,
                new ConfigDescription(
                    "Occupied civilian buildings per controlled zone. Urban zones add up to three " +
                    "above this while siege is on; a successful Zone Fortification request adds one " +
                    "above the zone's current count. 0 leaves zones undefended without disabling " +
                    "the feature. " +
                    "Host-authoritative: on a server, only the host's value applies.",
                    new AcceptableValueRange<int>(0, 6)));
            AirDefenseCampsPerZone = config.Bind("Air Defense", "CampsPerZone", 3,
                new ConfigDescription(
                    "Infantry air defence camps (two MANPADS, 23mm, MG) dug in around every held airbase at mission " +
                    "start, 2-3 km out and facing the nearest enemy base, so enemy territory is dangerous to overfly. " +
                    "0 turns them off. Capped at 64 camps per map. " +
                    "Host-authoritative: on a server, only the host's value applies.",
                    new AcceptableValueRange<int>(0, 6)));
            TroopsPerDeploy = config.Bind("Air Assault", "InfantryPerInsertion", 8,
                new ConfigDescription(
                    "HALO paratroopers per release, in one stick out the ramp; every four form a wingsuit fireteam. " +
                    "Vanilla defense emplacements provide the authoritative combat behavior.",
                    new AcceptableValueRange<int>(2, 16)));
            SiegeEnabled = config.Bind("Garrisons", "UrbanSiege", true,
                "Cities resist capture: urban zones gain capture defense from their size and intact rooftop nests, " +
                "and control cannot drain past the strongpoint floor until the nests fall. Requires zone garrisons. " +
                "Host-authoritative: on a server, only the host's value applies.");
            SiegeDefenseScale = config.Bind("Garrisons", "UrbanDefenseScale", 1f,
                new ConfigDescription(
                    "Overall urban siege strength. 0 is vanilla capture pacing everywhere; higher values slow city " +
                    "captures further and raise the strongpoint floor. Requires urban siege. " +
                    "Host-authoritative: on a server, only the host's value applies.",
                    new AcceptableValueRange<float>(0f, 3f)));
            SiegeArmorBonus = config.Bind("Garrisons", "UrbanArmorBonus", true,
                "Ground vehicles lead urban assaults: their capture strength rises inside towns, cities and metros, " +
                "so infantry alone takes a city only slowly. Requires urban siege. " +
                "Host-authoritative: on a server, only the host's value applies.");
            WarzoneVisuals = config.Bind("Urban Warzone", "Visuals", UrbanWarzoneLevel.High,
                "GPU-instanced infantry squads, street firefights, tracers and rubble around garrisoned cities. " +
                "Capped by overall FX quality.");
            WarzoneAudio = config.Bind("Urban Warzone", "Audio", true,
                "Distant small-arms crackle and firefight ambience for the nearest hot urban zones.");
            WarzoneCasualties = config.Bind("Urban Warzone", "DownedSoldiers", true,
                "Soldiers caught in blasts are thrown and stay down briefly before fading out; off removes hit figures in dust.");
            StrikeSuppression = config.Bind("Garrisons", "StrikeSuppression", true,
                "Bombs, rockets and cannon near an enemy rooftop nest pin it: pinned guns stop firing, breaches finish faster " +
                "and the siege floor drops while it recovers. Host-authoritative: on a server, only the host's value applies.");
        }
    }
}
