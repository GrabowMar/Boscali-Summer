using BepInEx.Configuration;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Configuration
{
    internal sealed class SupportSettings
    {
        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<bool> ReconEnabled { get; }
        public ConfigEntry<bool> FortifyEnabled { get; }
        public ConfigEntry<bool> ArtilleryEnabled { get; }
        public ConfigEntry<bool> PrsmEnabled { get; }
        public ConfigEntry<bool> CruiseEnabled { get; }
        public ConfigEntry<bool> EmpEnabled { get; }
        public ConfigEntry<bool> SatCameraEnabled { get; }
        public ConfigEntry<bool> ElintEnabled { get; }
        public ConfigEntry<bool> FlareBarrageEnabled { get; }
        public ConfigEntry<bool> WatchOfficerEnabled { get; }
        public ConfigEntry<bool> CyberEnabled { get; }
        public ConfigEntry<bool> SofEnabled { get; }
        public ConfigEntry<bool> OpsEnabled { get; }
        public ConfigEntry<bool> AiFactionsEnabled { get; }
        public ConfigEntry<bool> QuietNotices { get; }

        public ConfigEntry<float> SarSceneRadius { get; }
        public ConfigEntry<float> OpticalSceneRadius { get; }
        public ConfigEntry<float> ElintRadius { get; }

        public ConfigEntry<int> CruiseSalvo { get; }
        public ConfigEntry<int> CruiseLiveCap { get; }
        public ConfigEntry<float> EmpRadius { get; }
        public ConfigEntry<float> FlareBarrageRadius { get; }
        public ConfigEntry<int> FlareBarrageCount { get; }
        public ConfigEntry<float> FlareBarrageDuration { get; }
        public ConfigEntry<float> JtacMarkDuration { get; }

        public ConfigEntry<float> MaximumRange { get; }

        public ConfigEntry<KeyboardShortcut> CallKey1 { get; }
        public ConfigEntry<KeyboardShortcut> CallKey2 { get; }
        public ConfigEntry<KeyboardShortcut> CallKey3 { get; }
        public ConfigEntry<KeyboardShortcut> CallKey4 { get; }

        public ConfigEntry<float> PerkPriceScale { get; }

        public ConfigEntry<float> FrontShare { get; }
        public ConfigEntry<float> FrontShareCap { get; }

        public ConfigEntry<float> FrontSeed { get; }

        public ConfigEntry<float> ProgrammeCostScale { get; }

        public ConfigEntry<int> SpacePadCap { get; }
        public ConfigEntry<int> SpaceSatsPerPad { get; }
        public ConfigEntry<int> SpaceKineticCap { get; }

        public ConfigEntry<string> ArtilleryDefinitionKey { get; }
        public ConfigEntry<string> PrsmDefinitionKey { get; }
        public ConfigEntry<string> CruiseDefinitionKey { get; }

        public SupportSettings(ConfigFile config)
        {
            Enabled = config.Bind("Support", "Enabled", true,
                "Enable the Boscali support board. Turning this off skips the whole feature, " +
                "including its network handlers and the SUPPORT page. " +
                "Host-authoritative: on a server, only the host's value applies.");

            ReconEnabled = config.Bind("Support", "ReconSweep", true,
                "RECON PASS (radar scan + MTI sweep): images a scene and the host " +
                "reveals static and moving ground contacts in it. Spawns nothing.");
            FortifyEnabled = config.Bind("Support", "Fortification", true,
                "Reinforce a friendly controlled zone. Requires the Garrisons feature; the " +
                "request is refused, and nothing is charged, when it cannot place defenders.");
            ArtilleryEnabled = config.Bind("Support", "RodFromGod", true,
                "Orbital kinetic strike: one high-velocity projectile onto " +
                "the mark. Uses the FireMissionDefinitionKey missile.");
            PrsmEnabled = config.Bind("Support", "PrsmStrike", true,
                "PRSM strike: one offboard ballistic missile onto the mark. Uses the PrsmDefinitionKey missile.");
            CruiseEnabled = config.Bind("Support", "CruiseStrike", true,
                "Cruise strike: a bounded salvo of offboard cruise missiles onto the mark, separated " +
                "by the seeker's native formation spacing. Uses the CruiseDefinitionKey missile.");
            EmpEnabled = config.Bind("Support", "EmpShock", true,
                "EMP shock: a high-altitude airburst. The prompt pulse upsets electronics; the " +
                "geomagnetic disturbance jams hostile radars across a wide area while friendly " +
                "units keep theirs. Uses the " +
                "FireMissionDefinitionKey missile as a delivery visual.");
            ElintEnabled = config.Bind("Support", "ElintSweep", true,
                "ELINT sweep: locates enemy ground and ship " +
                "radars that are emitting near the mark. Spawns nothing.");
            SatCameraEnabled = config.Bind("Support", "SatCamera", true,
                "SAT CAMERA: the OPTICAL bird looks at the mark in daylight; ground units inside its window are revealed to the " +
                "faction. Refuses at night and with no sky state. Spawns nothing.");
            FlareBarrageEnabled = config.Bind("Support", "FlareBarrage", true,
                "DECOY BARRAGE (the former flare barrage): launches an airburst countermeasure missile that disperses a cluster of " +
                "intense pyrotechnic flares, seducing and misguiding hostile IR-seeking missiles in the area. " +
                "Friendly missiles fly through.");

            WatchOfficerEnabled = config.Bind("Support", "WatchOfficer", true,
                "WATCH OFFICER OVERLORD: when no human is working SPACE it scans for contacts and posts TASKED calls from the contacts " +
                "the faction has revealed (never an unrevealed one); in CYBER it hops, burns and drops intrusions and in SOF it raises one team and sends it on missions, on revealed targets only. " +
                "Host-authoritative: on a server, only the host's value applies.");
            CyberEnabled = config.Bind("Support", "Cyber", true,
                "CYBER / EW: EW trucks and data centers spawn at rear airbases, and operators intrude into revealed enemy nodes (hold, burn, drop). " +
                "Host-authoritative: on a server, only the host's value applies.");
            SofEnabled = config.Bind("Support", "Sof", true,
                "SOF / JTAC: a camp spawns near a rear airbase, and operators raise abstract teams that recon, lase, sabotage, seize and tap on revealed enemy targets. " +
                "Host-authoritative: on a server, only the host's value applies.");
            OpsEnabled = config.Bind("Support", "Operations", true,
                "OPERATIONS: the ASAT strike, ZERO-DAY (SAM NET FAIL) and FORWARD OPERATING BASE effects that front programmes start, and the faction OPERATIONS view. " +
                "Needs CYBER or SOF. Host-authoritative: on a server, only the host's value applies.");
            AiFactionsEnabled = config.Bind("Support", "AiFactions", true,
                "AI-controlled factions (no humans) work CYBER and SOF through the same host paths as an operator (one domain action every 30 s, no recon). " +
                "They never target what they have not revealed. Host-authoritative: on a server, only the host's value applies.");
            QuietNotices = config.Bind("Support", "QuietNotices", false,
                "Client: silence the TASKED call and ENEMY INTENT notices (their chime and toast). Inbound warnings (a rod warning, " +
                "RWR, missile, terrain) are never silenced.");

            SarSceneRadius = config.Bind("Support", "SarSceneRadiusMeters", 1000f,
                new ConfigDescription(
                    "Half-width of a RECON PASS scene. " +
                    "Ground contacts inside it, static and moving, are revealed.",
                    new AcceptableValueRange<float>(400f, 4000f)));
            OpticalSceneRadius = config.Bind("Support", "OpticalSceneRadiusMeters", 1000f,
                new ConfigDescription(
                    "Half-width of a clear-day optical camera window. Cloud and rain shrink it (full cover halves it) and " +
                    "the optical bird refuses at night; ground units inside it are revealed to the faction.",
                    new AcceptableValueRange<float>(400f, 4000f)));
            ElintRadius = config.Bind("Support", "ElintSweepRadiusMeters", 8000f,
                new ConfigDescription(
                    "Radius around the mark searched for emitting enemy radars.",
                    new AcceptableValueRange<float>(1000f, 40000f)));
            CruiseSalvo = config.Bind("Support", "CruiseSalvoSize", 4,
                new ConfigDescription(
                    "Missiles per cruise salvo. Host-authoritative.",
                    new AcceptableValueRange<int>(1, 8)));
            CruiseLiveCap = config.Bind("Support", "CruiseLiveCapPerFaction", 8,
                new ConfigDescription(
                    "Most cruise missiles of one faction alive at once, counted on the HQ registry. " +
                    "A salvo that would pass it is refused. Host-authoritative.",
                    new AcceptableValueRange<int>(1, 32)));
            EmpRadius = config.Bind("Support", "EmpShockRadiusMeters", 12000f,
                new ConfigDescription(
                    "Radius around the mark whose hostile radars are jammed by the geomagnetic phase of " +
                    "an EMP shock. Friendly units are unaffected.",
                    new AcceptableValueRange<float>(1000f, 60000f)));
            FlareBarrageRadius = config.Bind("Support", "FlareBarrageRadiusMeters", 4000f,
                new ConfigDescription(
                    "Radius around the mark in which hostile IR missiles are seduced and misguided.",
                    new AcceptableValueRange<float>(500f, 15000f)));
            FlareBarrageCount = config.Bind("Support", "FlareBarrageCount", 36,
                new ConfigDescription(
                    "Number of authentic pyrotechnic flares dispersed in the initial airburst wave.",
                    new AcceptableValueRange<int>(12, 64)));
            FlareBarrageDuration = config.Bind("Support", "FlareBarrageDurationSeconds", 15f,
                new ConfigDescription(
                    "Total duration in seconds of the continuous flare countermeasure barrage.",
                    new AcceptableValueRange<float>(5f, 45f)));
            JtacMarkDuration = config.Bind("Support", "JtacMarkDurationSeconds", 120f,
                new ConfigDescription(
                    "Seconds a JTAC lase lives before the host clears it. Host-authoritative.",
                    new AcceptableValueRange<float>(30f, 300f)));

            MaximumRange = config.Bind("Support", "MaximumRangeMeters", 30000f,
                new ConfigDescription(
                    "Furthest a designated grid may be from your aircraft for an action that " +
                    "delivers something physical - strikes. You must be in an aircraft to request one.",
                    new AcceptableValueRange<float>(1000f, 200000f)));
            ArtilleryDefinitionKey = config.Bind("Support", "FireMissionDefinitionKey", string.Empty,
                "Exact jsonKey of the missile used by Rod from God and EMP shock. Empty auto-picks " +
                "a non-nuclear vanilla missile. Only non-nuclear missiles with a yield of 200 or " +
                "less and a ballistic aimpoint seeker are accepted. Check the startup log for the definitions this game build loaded.");
            PrsmDefinitionKey = config.Bind("Support", "PrsmDefinitionKey", string.Empty,
                "Exact jsonKey of the missile used by the PRSM strike. Empty auto-picks " +
                "a non-nuclear vanilla missile. Only non-nuclear missiles with a yield of 200 or " +
                "less and a ballistic aimpoint seeker are accepted. Check the startup log for the definitions this game build loaded.");
            CruiseDefinitionKey = config.Bind("Support", "CruiseDefinitionKey", string.Empty,
                "Exact jsonKey of the missile used by the cruise strike. Empty auto-picks " +
                "a non-nuclear vanilla missile. Only non-nuclear missiles (yield 10000 or " +
                "less) with a cruise seeker are accepted. The trajectory (dive vs skim) is fixed by the " +
                "chosen definition and read live off the missile; pick a top-attack definition for dive. Check the startup log for the definitions this game build loaded.");

            CallKey1 = BindCallKey(config, 1);
            CallKey2 = BindCallKey(config, 2);
            CallKey3 = BindCallKey(config, 3);
            CallKey4 = BindCallKey(config, 4);
            PerkPriceScale = config.Bind("Support", "PerkPriceScale", 1f,
                new ConfigDescription("Host: scales every perk price in allocation (1 = the rung table).", new AcceptableValueRange<float>(0.25f, 4f)));
            FrontShare = config.Bind("Support", "FrontShare", 0.03f,
                new ConfigDescription("Host: the share of a faction's funds that flows into its SPACE, CYBER and SOF fronts every 60 s (0 = fronts live on donations only).", new AcceptableValueRange<float>(0f, 0.10f)));
            FrontShareCap = config.Bind("Support", "FrontShareCap", FrontRules.DefaultShareCap,
                new ConfigDescription("Host: the most funds one faction's fronts take per 60 s tick, however rich the treasury (default 250: a satellite relaunch in about 8 minutes).", new AcceptableValueRange<float>(0f, FrontRules.MaxShareCap)));
            FrontSeed = config.Bind("Support", "FrontSeed", FrontRules.SeedFunds,
                new ConfigDescription("Host: the funds each SPACE, CYBER and SOF front starts a mission with (default 500: a first pad and satellite). Read when a faction's fronts open.", new AcceptableValueRange<float>(0f, FrontRules.MaxSeed)));
            ProgrammeCostScale = config.Bind("Support", "ProgrammeCostScale", 1f,
                new ConfigDescription("Host: scales every front programme's cost (1 = the table: LAUNCH SATELLITE 300, ASAT 900 ...).", new AcceptableValueRange<float>(0.25f, 4f)));
            SpacePadCap = config.Bind("Support", "SpacePadCap", 3,
                new ConfigDescription("Host: most SPACE launch pads per faction. Lowering it mid-mission deletes nothing; it only stops new pads.", new AcceptableValueRange<int>(1, 3)));
            SpaceSatsPerPad = config.Bind("Support", "SpaceSatsPerPad", 3,
                new ConfigDescription("Host: satellites each live pad carries (in orbit, launching and queued). Lowering it mid-mission deletes nothing.", new AcceptableValueRange<int>(1, 3)));
            SpaceKineticCap = config.Bind("Support", "SpaceKineticCap", 2,
                new ConfigDescription("Host: most KINETIC satellites per faction, also limited to one per live pad (0 = no orbital strike). KINETIC needs room for a sensor too, so a 1-slot game has no rod.", new AcceptableValueRange<int>(0, 2)));
        }

        private static ConfigEntry<KeyboardShortcut> BindCallKey(ConfigFile config, int slot) =>
            config.Bind("Support Keys", "CallSlot" + slot, KeyboardShortcut.Empty,
                "Press once to arm favourite CALL " + slot + ", again within 8 s to fire.");
    }
}
