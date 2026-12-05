using BepInEx.Configuration;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed class SupportSettings
{
    private const string TableTitle = "SUPPORT CALL-INS";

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

    public SupportSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("Support");
        SettingsSection keys = ctx.Settings("Support Keys");

        Enabled = s.Switch("Enabled", true,
            "Enable the Boscali support board. Turning this off skips the whole feature, " +
            "including its network handlers and the SUPPORT page. " +
            "Host-authoritative: on a server, only the host's value applies.");

        ReconEnabled = s.HostToggle(1, "ReconSweep", true,
            "RECON PASS (radar scan + MTI sweep): images a scene and the host " +
            "reveals static and moving ground contacts in it. Spawns nothing.",
            "RECON PASS",
            "Radar scan and MTI sweep in one: reveals static and moving ground contacts in a scene. Spawns nothing.",
            tableSection: TableTitle);
        FortifyEnabled = s.HostToggle(2, "Fortification", true,
            "Reinforce a friendly controlled zone. Requires the Garrisons feature; the " +
            "request is refused, and nothing is charged, when it cannot place defenders.",
            "FORTIFY",
            "Reinforce a friendly controlled zone. Refused, and nothing charged, when defenders cannot be placed.",
            tableSection: TableTitle);
        ArtilleryEnabled = s.HostToggle(3, "RodFromGod", true,
            "Orbital kinetic strike with terminal laser guidance and a 40% hit chance without a laser. " +
            "Uses the FireMissionDefinitionKey missile.",
            "ORBITAL ROD",
            "Orbital kinetic strike with terminal laser guidance. 40% hit chance without a laser.",
            tableSection: TableTitle);
        PrsmEnabled = s.HostOnly("PrsmStrike", true,
            "PRSM strike: one offboard ballistic missile onto the mark. Uses the PrsmDefinitionKey missile.");
        CruiseEnabled = s.HostOnly("CruiseStrike", true,
            "Cruise strike: a bounded salvo of offboard cruise missiles onto the mark, separated " +
            "by the seeker's native formation spacing. Uses the CruiseDefinitionKey missile.");
        EmpEnabled = s.HostToggle(4, "EmpShock", true,
            "EMP shock: a high-altitude airburst. The prompt pulse upsets electronics; the " +
            "geomagnetic disturbance jams hostile radars across a wide area while friendly " +
            "units keep theirs. Uses the FireMissionDefinitionKey missile as a delivery visual.",
            "EMP SHOCK",
            "High-altitude airburst: the prompt pulse upsets electronics, the geomagnetic phase jams radars across a wide area.",
            tableSection: TableTitle);
        ElintEnabled = s.HostToggle(5, "ElintSweep", true,
            "ELINT sweep: locates enemy ground and ship radars that are emitting near the mark. Spawns nothing.",
            "ELINT SWEEP",
            "Locates emitting enemy ground and ship radars near the mark.",
            tableSection: TableTitle);
        SatCameraEnabled = s.HostToggle(16, "SatCamera", true,
            "SAT CAMERA: the OPTICAL bird looks at the mark in daylight; ground units inside its window are revealed to the " +
            "faction. Refuses at night and with no sky state. Spawns nothing.",
            "SAT CAMERA",
            "The OPTICAL bird images the mark by day and reveals ground units in its window. Refuses at night.",
            tableSection: TableTitle);
        FlareBarrageEnabled = s.HostToggle(6, "FlareBarrage", true,
            "DECOY BARRAGE (the former flare barrage): launches an airburst countermeasure missile that disperses a cluster of " +
            "intense pyrotechnic flares, seducing and misguiding hostile IR-seeking missiles in the area. " +
            "Friendly missiles fly through.",
            "DECOY BARRAGE",
            "An airburst countermeasure rocket that disperses intense flares, seducing and misguiding hostile IR missiles in the area.",
            tableSection: TableTitle);

        WatchOfficerEnabled = s.HostToggle(17, "WatchOfficer", true,
            "WATCH OFFICER OVERLORD: when no human is working SPACE it scans for contacts and posts TASKED calls from the contacts " +
            "the faction has revealed (never an unrevealed one); in CYBER it hops, burns and drops intrusions and in SOF it raises one team and sends it on missions, on revealed targets only. " +
            "Host-authoritative: on a server, only the host's value applies.",
            "WATCH OFFICER",
            "OVERLORD directs SPACE, CYBER and SOF for a faction with humans, always, following the front posture: scans and TASKED calls from revealed contacts, intrusions on revealed nodes, one SOF team on revealed targets. It spends nothing.",
            tableSection: TableTitle);
        CyberEnabled = s.HostToggle(18, "Cyber", true,
            "CYBER / EW: EW trucks and data centers spawn at rear airbases, and operators intrude into revealed enemy nodes (hold, burn, drop). " +
            "Host-authoritative: on a server, only the host's value applies.",
            "CYBER / EW",
            "EW trucks and data centers, node intrusion (hop, hold, burn, drop) and the CYBER BURN packages on the TASKED board.",
            tableSection: TableTitle);
        SofEnabled = s.HostToggle(19, "Sof", true,
            "SOF / JTAC: a camp spawns near a rear airbase, and operators raise abstract teams that recon, lase, sabotage, seize and tap on revealed enemy targets. " +
            "Host-authoritative: on a server, only the host's value applies.",
            "SOF / JTAC",
            "A camp, abstract teams (raise, route, push, hold, divert, exfil), the five odds-resolved missions, held buildings and the helicopter lift.",
            tableSection: TableTitle);
        OpsEnabled = s.HostToggle(20, "Operations", true,
            "OPERATIONS: the ASAT strike, ZERO-DAY (SAM NET FAIL) and FORWARD OPERATING BASE effects that front programmes start, and the faction OPERATIONS view. " +
            "Needs CYBER or SOF. Host-authoritative: on a server, only the host's value applies.",
            "OPERATIONS",
            "The effects behind the ASAT, ZERO-DAY and FORWARD OPERATING BASE programmes. The programmes themselves are paid from the fronts; needs CYBER or SOF.",
            tableSection: TableTitle);
        AiFactionsEnabled = s.HostToggle(21, "AiFactions", true,
            "AI-controlled factions (no humans) work CYBER and SOF through the same host paths as an operator (one domain action every 30 s, no recon). " +
            "They never target what they have not revealed. Host-authoritative: on a server, only the host's value applies.",
            "AI FACTIONS",
            "A faction with no humans works CYBER and SOF itself (one domain action every 30 s) and queues its own front programmes from its share of the treasury. Never targets what it has not revealed.",
            tableSection: TableTitle);
        QuietNotices = s.Toggle("QuietNotices", false,
            "Client: silence the TASKED call and ENEMY INTENT notices (their chime and toast). Inbound warnings (a rod warning, " +
            "RWR, missile, terrain) are never silenced.");

        SarSceneRadius = s.HostOnly("SarSceneRadiusMeters", 1000f,
            "Half-width of a RECON PASS scene. Ground contacts inside it, static and moving, are revealed.",
            new AcceptableValueRange<float>(400f, 4000f));
        OpticalSceneRadius = s.HostOnly("OpticalSceneRadiusMeters", 1000f,
            "Half-width of a clear-day optical camera window. Cloud and rain shrink it (full cover halves it) and " +
            "the optical bird refuses at night; ground units inside it are revealed to the faction.",
            new AcceptableValueRange<float>(400f, 4000f));
        ElintRadius = s.HostOnly("ElintSweepRadiusMeters", 8000f,
            "Radius around the mark searched for emitting enemy radars.",
            new AcceptableValueRange<float>(1000f, 40000f));
        CruiseSalvo = s.HostOnly("CruiseSalvoSize", 4,
            "Missiles per cruise salvo. Host-authoritative.",
            new AcceptableValueRange<int>(1, 8));
        CruiseLiveCap = s.HostOnly("CruiseLiveCapPerFaction", 8,
            "Most cruise missiles of one faction alive at once, counted on the HQ registry. A salvo that would pass it is refused. Host-authoritative.",
            new AcceptableValueRange<int>(1, 32));
        EmpRadius = s.HostOnly("EmpShockRadiusMeters", 12000f,
            "Radius around the mark whose hostile radars are jammed by the geomagnetic phase of an EMP shock. Friendly units are unaffected.",
            new AcceptableValueRange<float>(1000f, 60000f));
        FlareBarrageRadius = s.HostOnly("FlareBarrageRadiusMeters", 4000f,
            "Radius around the mark in which hostile IR missiles are seduced and misguided.",
            new AcceptableValueRange<float>(500f, 15000f));
        FlareBarrageCount = s.HostOnly("FlareBarrageCount", 36,
            "Number of authentic pyrotechnic flares dispersed in the initial airburst wave.",
            new AcceptableValueRange<int>(12, 64));
        FlareBarrageDuration = s.HostOnly("FlareBarrageDurationSeconds", 15f,
            "Total duration in seconds of the continuous flare countermeasure barrage.",
            new AcceptableValueRange<float>(5f, 45f));
        JtacMarkDuration = s.HostOnly("JtacMarkDurationSeconds", 120f,
            "Seconds a JTAC lase lives before the host clears it. Host-authoritative.",
            new AcceptableValueRange<float>(30f, 300f));

        MaximumRange = s.HostOnly("MaximumRangeMeters", 30000f,
            "Furthest a designated grid may be from your aircraft for an action that " +
            "delivers something physical - strikes. You must be in an aircraft to request one.",
            new AcceptableValueRange<float>(1000f, 200000f));
        ArtilleryDefinitionKey = s.HostOnly("FireMissionDefinitionKey", string.Empty,
            "Exact jsonKey of the missile used by Rod from God and EMP shock. Empty auto-picks " +
            "a non-nuclear vanilla missile. Only non-nuclear missiles with a yield of 200 or " +
            "less and a ballistic aimpoint seeker are accepted. Check the startup log for the definitions this game build loaded.");
        PrsmDefinitionKey = s.HostOnly("PrsmDefinitionKey", string.Empty,
            "Exact jsonKey of the missile used by the PRSM strike. Empty auto-picks " +
            "a non-nuclear vanilla missile. Only non-nuclear missiles with a yield of 200 or " +
            "less and a ballistic aimpoint seeker are accepted. Check the startup log for the definitions this game build loaded.");
        CruiseDefinitionKey = s.HostOnly("CruiseDefinitionKey", string.Empty,
            "Exact jsonKey of the missile used by the cruise strike. Empty auto-picks " +
            "a non-nuclear vanilla missile. Only non-nuclear missiles (yield 10000 or " +
            "less) with a cruise seeker are accepted. The trajectory (dive vs skim) is fixed by the " +
            "chosen definition and read live off the missile; pick a top-attack definition for dive. Check the startup log for the definitions this game build loaded.");

        CallKey1 = BindCallKey(keys, 1);
        CallKey2 = BindCallKey(keys, 2);
        CallKey3 = BindCallKey(keys, 3);
        CallKey4 = BindCallKey(keys, 4);

        PerkPriceScale = s.HostNumber(14, "PerkPriceScale", 1f, 0.25f, 4f, 0.05f,
            "Host: scales every perk price in allocation (1 = the rung table).",
            "PERK PRICES",
            "Scales every perk price in allocation. 1.0 charges the rung table (4 / 6 / 10 / 16 / 30).",
            v => v.ToString("0.00") + "x", tableSection: TableTitle);
        FrontShare = s.HostNumber(22, "FrontShare", 0.03f, 0f, 0.10f, 0.005f,
            "Host: the share of a faction's funds that flows into its SPACE, CYBER and SOF fronts every 60 s (0 = fronts live on donations only).",
            "FRONT SHARE",
            "The share of each faction's funds that flows into its three fronts every minute. 0 % leaves fronts to donations only.",
            v => AvNum.Percent(v, 1), tableSection: TableTitle);
        FrontShareCap = s.HostNumber(24, "FrontShareCap", FrontRules.DefaultShareCap, 0f, FrontRules.MaxShareCap, 25f,
            "Host: the most funds one faction's fronts take per 60 s tick, however rich the treasury (default 250).",
            "FRONT SHARE CAP",
            "The most funds per minute a faction's fronts take, however large its treasury.",
            v => v.ToString("0") + " / MIN", tableSection: TableTitle);
        FrontSeed = s.HostNumber(25, "FrontSeed", FrontRules.SeedFunds, 0f, FrontRules.MaxSeed, 50f,
            "Host: the funds each SPACE, CYBER and SOF front starts a mission with (default 500: a first pad and satellite). Read when a faction's fronts open.",
            "FRONT SEED",
            "Funds each front starts a mission with. 500 pays a first pad and satellite.",
            v => v.ToString("0") + " FUNDS", tableSection: TableTitle);
        ProgrammeCostScale = s.HostNumber(23, "ProgrammeCostScale", 1f, 0.25f, 4f, 0.05f,
            "Host: scales every front programme's cost (1 = the table: LAUNCH SATELLITE 300, ASAT 900 ...).",
            "PROGRAMME COSTS",
            "Scales every front programme's cost. 1.0 charges the table (LAUNCH SATELLITE 300, ASAT 900 ...).",
            v => v.ToString("0.00") + "x", tableSection: TableTitle);
        SpacePadCap = s.HostNumber(26, "SpacePadCap", 3, 1, 3, 1,
            "Host: most SPACE launch pads per faction. Lowering it mid-mission deletes nothing; it only stops new pads.",
            "SPACE PADS",
            "Most launch pads per faction. Each live pad carries satellites; lowering it mid-mission deletes nothing.",
            v => v + " PADS", tableSection: TableTitle);
        SpaceSatsPerPad = s.HostNumber(27, "SpaceSatsPerPad", 3, 1, 3, 1,
            "Host: satellites each live pad carries (in orbit, launching and queued). Lowering it mid-mission deletes nothing.",
            "SATS PER PAD",
            "Satellites each live pad carries. Pads x this is the orbit cap; a 1-slot game has no rod (KINETIC needs a sensor up).",
            v => v + " SATS", tableSection: TableTitle);
        SpaceKineticCap = s.HostNumber(28, "SpaceKineticCap", 2, 0, 2, 1,
            "Host: most KINETIC satellites per faction, also limited to one per live pad (0 = no orbital strike). KINETIC needs room for a sensor too, so a 1-slot game has no rod.",
            "KINETIC CAP",
            "Most KINETIC satellites per faction, never more than live pads. 0 turns the orbital strike off; a 1-slot game has no rod.",
            v => v == 0 ? "NO ROD" : v + " RODS", tableSection: TableTitle);
    }

    private static ConfigEntry<KeyboardShortcut> BindCallKey(SettingsSection keys, int slot) =>
        keys.Shortcut("CallSlot" + slot, KeyboardShortcut.Empty,
            "Press once to arm favourite CALL " + slot + ", again within 8 s to fire.");
}
