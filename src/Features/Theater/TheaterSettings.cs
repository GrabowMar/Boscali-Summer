using BoscaliSummer.Core.Ui;
using System;
using System.Globalization;
using BepInEx.Configuration;
using BoscaliSummer.Features.Theater.Domain.UrbanCombat;

namespace BoscaliSummer.Features.Theater;

internal sealed class NationSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<float> StartingStock { get; }
    public ConfigEntry<int> FactoryCost { get; }

    public NationSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("Nation");
        Enabled = s.HostToggle(1, "Enabled", true,
            "Run the nation layer in Escalation, Terminal Control and Domination: factories produce the stock, and war support, a doctrine and the cabinet move the war.",
            MfdStrings.Settings.FactoriesAndPolitics,
            "Run the nation layer in Escalation, Terminal Control and Domination. Factories produce the stock; war support, one doctrine and the cabinet move the war. The staff runs it when nobody does.",
            tableSection: "NATION");
        StartingStock = s.HostNumber(2, "StartingStock", 0.5f, 0.25f, 1f, 0.05f,
            "Share of the mission's own aircraft and vehicle stock each faction starts with. The rest has to be produced.",
            MfdStrings.Settings.StartingStock,
            "Share of the mission's own aircraft and vehicle stock a faction starts with; the rest is produced. Read at mission start.",
            value => Math.Round(value * 100f) + " %",
            tableSection: "NATION");
        FactoryCost = s.HostNumber(3, "FactoryCost", 2500, 1000, 20000, 500,
            "Faction funds a new factory costs.",
            MfdStrings.Settings.FactoryCost,
            "Faction funds a new factory costs.",
            tableSection: "NATION");
    }
}

internal sealed class HighCommandSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> EconomyEnabled { get; }
    public ConfigEntry<int> StipendIntervalSeconds { get; }
    public ConfigEntry<int> StipendBaseAmount { get; }
    public ConfigEntry<int> MaximumStipends { get; }
    public ConfigEntry<int> BountyBaseFunds { get; }
    public ConfigEntry<int> BountyComponentFunds { get; }
    public ConfigEntry<int> BountyTheaterFunds { get; }
    public ConfigEntry<bool> TransfersEnabled { get; }
    public ConfigEntry<int> TransferMinSeconds { get; }
    public ConfigEntry<int> TransferMaxSeconds { get; }
    public ConfigEntry<int> DisruptionSeconds { get; }
    public ConfigEntry<int> PostRespawnSeconds { get; }

    public HighCommandSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("HighCommand");
        Enabled = s.Switch("Enabled", true,
            "Run the chain-of-command layer: generated staff, command posts, VIP convoys, bounties and stipends.");
        EconomyEnabled = s.HostToggle(1, "EconomyEnabled", true,
            "Pay survival stipends and kill bounties through the vanilla faction account. Off keeps the page informational.",
            MfdStrings.Settings.StipendsAndKillPay,
            "Pay the staff's survival income and the cash for killing an enemy commander through the vanilla faction account. Off keeps the page informational.",
            tableSection: "HIGH COMMAND");
        TransfersEnabled = s.HostToggle(2, "TransfersEnabled", true,
            "Commanders occasionally travel between friendly bases in ground convoys. Intercepting the lead vehicle kills them.",
            MfdStrings.Settings.VipConvoys,
            "Commanders occasionally travel between friendly bases in ground convoys. Intercepting the lead vehicle kills them.",
            tableSection: "HIGH COMMAND");
        StipendIntervalSeconds = s.HostOnly("StipendIntervalSeconds", 120,
            "Seconds between survival stipend payments. 0 disables the stipend.",
            new AcceptableValueRange<int>(0, 600));
        StipendBaseAmount = s.HostOnly("StipendBaseAmount", 200,
            "Funds paid per live command weight unit per stipend, scaled by cohesion.",
            new AcceptableValueRange<int>(0, 2000));
        MaximumStipends = s.HostOnly("MaximumStipends", 10,
            "Stipends one faction can collect in a single mission.",
            new AcceptableValueRange<int>(0, 40));
        BountyBaseFunds = s.HostOnly("BountyBaseFunds", 1500,
            "Funds for killing an enemy base commander.",
            new AcceptableValueRange<int>(0, 20000));
        BountyComponentFunds = s.HostOnly("BountyComponentFunds", 3000,
            "Funds for killing an enemy component commander.",
            new AcceptableValueRange<int>(0, 30000));
        BountyTheaterFunds = s.HostOnly("BountyTheaterFunds", 6000,
            "Funds for killing an enemy theater commander.",
            new AcceptableValueRange<int>(0, 60000));
        TransferMinSeconds = s.HostOnly("TransferMinSeconds", 180,
            "Minimum seconds between automatic VIP transfers for one faction.",
            new AcceptableValueRange<int>(30, 1800));
        TransferMaxSeconds = s.HostOnly("TransferMaxSeconds", 420,
            "Maximum seconds between automatic VIP transfers for one faction.",
            new AcceptableValueRange<int>(60, 3600));
        DisruptionSeconds = s.HostOnly("DisruptionSeconds", 120,
            "How long a successor runs the post at reduced cohesion after a commander dies.",
            new AcceptableValueRange<int>(0, 600));
        PostRespawnSeconds = s.HostOnly("PostRespawnSeconds", 60,
            "Delay before a killed commander's post is re-established.",
            new AcceptableValueRange<int>(10, 600));
    }
}

internal sealed class DynamicOperationsSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<float> RewardMultiplier { get; }
    public ConfigEntry<float> ContractTeamShare { get; }

    public DynamicOperationsSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("DynamicOperations");
        Enabled = s.Switch("Enabled", true,
            "Pool of 17 contracts: combat, patrol, jamming, insertion, rescue/return, reconnaissance, strike assessment, supply escort/interdiction, repair cover, jammer hunts, intelligence return and aftermath surveys. Accept through MIS > JOBS; server-owned rewards. Restart after changing. MIS > JOBS requires Command.ExpandedMapUi.");
        RewardMultiplier = s.HostNumber(1, "RewardMultiplier", 1f, 0.25f, 4f, 0.25f,
            "Scale mission money and XP. Money uses the normal faction tax; XP is vanilla mission score.",
            MfdStrings.Settings.RewardScale,
            "Scale mission money and XP for accepted contracts. Money uses the normal faction tax; XP is vanilla mission score.",
            v => v.ToString("0.00", CultureInfo.InvariantCulture) + "x",
            tableSection: "DYNAMIC OPERATIONS");
        ContractTeamShare = s.Entry("ContractTeamShare", 0.25f,
            "Fraction of a contract's money and XP each faction pilot earns when a teammate completes it. The completing pilot always earns the full reward, and so does a lone pilot.",
            new AcceptableValueRange<float>(0f, 1f));
    }
}

internal sealed class EventsSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<int> RotationGapMinSeconds { get; }
    public ConfigEntry<int> RotationGapMaxSeconds { get; }
    public ConfigEntry<float> EffectStrength { get; }
    public ConfigEntry<int> HistoryLength { get; }
    public ConfigEntry<bool> SuperEventsEnabled { get; }
    public ConfigEntry<bool> AlertsEnabled { get; }
    public ConfigEntry<bool> PicturesEnabled { get; }
    public ConfigEntry<int> AlertSeconds { get; }

    public EventsSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("Events");
        Enabled = s.Switch("Enabled", true,
            "Run the rotating world-event director: one curated event at a time with its real gameplay modifier, shown on the EVN bezel screen. On the host this stops rotation; on a client it hides the panel and alert only, because the host's events still price support for that player.");
        SuperEventsEnabled = s.HostToggle(1, "SuperEventsEnabled", true,
            "Let the director escalate to scripted superevents: rare, faction-targeted interventions that fund, supply and price the theater toward a story. Host-authoritative; off leaves minor and medium events only.",
            MfdStrings.Settings.Superevents,
            "Allow scripted, faction-targeted superevents when the theater leans.",
            tableSection: "WORLD EVENTS");
        EffectStrength = s.HostNumber(2, "EffectStrength", 1f, 0f, 2f, 0.05f,
            "Scales every event modifier without editing the catalog. 1.0 is the shipped balance, 0.5 halves each effect, 0 makes events flavor only, 2.0 doubles each effect. Host-authoritative: on a server, only the host's value applies.",
            MfdStrings.Settings.EffectStrength,
            "Scales every event modifier without editing the catalog. 0 makes events flavour only.",
            v => UnityEngine.Mathf.RoundToInt(v * 100f) + "%",
            tableSection: "WORLD EVENTS");
        RotationGapMinSeconds = s.HostOnly("RotationGapMinSeconds", 90,
            "Shortest calm period between events.",
            new AcceptableValueRange<int>(10, 900));
        RotationGapMaxSeconds = s.HostOnly("RotationGapMaxSeconds", 240,
            "Longest calm period between events.",
            new AcceptableValueRange<int>(10, 1800));
        HistoryLength = s.Entry("HistoryLength", 16,
            "How many finished events the EVN screen keeps and shows this mission.",
            new AcceptableValueRange<int>(0, 16));
        AlertsEnabled = s.Toggle("AlertsEnabled", true,
            "Show the superevent alert banner when one begins. Client-local: every player chooses for themselves.");
        PicturesEnabled = s.ClientToggle("PicturesEnabled", true,
            "Show event artwork. OFF replaces pictures in EVN cards, archive dossiers and superevent alerts with a generic event symbol. Client-local; applies now without changing event effects.",
            MfdStrings.Settings.EventPictures,
            "Show event artwork. OFF uses a generic event symbol in event cards, archive dossiers and alerts. Applies now.",
            SettingsTab.Visuals, "MISSIONS");
        AlertSeconds = s.Entry("AlertSeconds", 24,
            "How long a superevent alert stays on screen before it dismisses itself.",
            new AcceptableValueRange<int>(8, 60));
    }
}

internal sealed class TrenchesSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<float> GrowthIntervalSeconds { get; }
    public ConfigEntry<int> MaxTrenchPositions { get; }
    public ConfigEntry<float> LODDistanceNear { get; }
    public ConfigEntry<float> LODDistanceFar { get; }
    public ConfigEntry<bool> ShowOnTacticalMap { get; }

    public TrenchesSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("Trenches");
        Enabled = s.Switch("Enabled", true,
            "Enable autonomous, dynamic modular trench network growth and battlefield fortification.");
        MaxTrenchPositions = s.HostNumber(1, "MaxNetworks", 6, 1, 8, 1,
            "Maximum concurrent trench positions per theater.",
            MfdStrings.Settings.MaxNetworks,
            "Maximum concurrent trench positions per theater. Lower values limit future positions; existing lines remain.",
            tableSection: "TRENCHES");
        GrowthIntervalSeconds = s.HostNumber(2, "GrowthIntervalSeconds", 60f, 15f, 180f, 15f,
            "Interval in seconds between autonomous trench growth and fortification ticks.",
            MfdStrings.Settings.GrowthInterval,
            "Seconds between trench growth passes. Higher values reduce host work and slow fortification.",
            v => v.ToString("0", CultureInfo.InvariantCulture) + "s",
            tableSection: "TRENCHES");
        LODDistanceNear = s.Entry("LODNearDistance", 600f,
            "Distance in meters for full-detail trench geometry: carved profile, wire belt and colliders (LOD0).",
            new AcceptableValueRange<float>(100f, 2000f));
        LODDistanceFar = s.Entry("LODFarDistance", 12000f,
            "Distance in meters before trench geometry is culled from the flight camera. The mid LODs keep real earthwork silhouettes, so a front still reads from cruise altitude.",
            new AcceptableValueRange<float>(3000f, 24000f));
        if (UnityEngine.Mathf.Approximately(LODDistanceNear.Value, 250f)) LODDistanceNear.Value = 600f;
        if (UnityEngine.Mathf.Approximately(LODDistanceFar.Value, 3500f)) LODDistanceFar.Value = 12000f;
        ShowOnTacticalMap = s.Toggle("ShowOnTacticalMap", true,
            "Display NATO APP-6 crenellated entrenchment marks and strongpoints on the theater map.");
    }
}

internal sealed class TheaterOpsSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> FrontlineTacticsEnabled { get; }
    public ConfigEntry<bool> AiStaffConvoys { get; }

    public TheaterOpsSettings(ModuleContext ctx, Func<bool> rtsOwnsOrders)
    {
        SettingsSection s = ctx.Settings("TheaterOps");
        Enabled = s.Switch("Enabled", true,
            "Run Living Front: one host-owned staff per faction offers bounded operations and directs nearby autonomous forces. Native production, combat and player orders remain authoritative.");
        FrontlineTacticsEnabled = s.HostToggle(1, "FrontlineTacticsEnabled", true,
            "Let the staff steer AI ground vehicles: group them, stage them behind the line and advance them on the pilot's operation. Off: they keep the game's own orders. Vanilla supply and player orders remain authoritative.",
            MfdStrings.Settings.FrontlineTactics,
            "AI ground groups follow the staff's operation: they form up behind the line, then advance. Off: vehicles keep the game's own orders; the staff still plans.",
            unavailable: () => rtsOwnsOrders() ? "GROUND CONTROL RTS OWNS GROUND ORDERS" : null,
            tableSection: "THEATER OPS");
        AiStaffConvoys = s.HostToggle(2, "AiStaffConvoys", false,
            "Host only. AI-only factions buy one combat convoy from their own pool every 2 minutes while their operation runs, and only when the pool holds at least twice the price. Off (default): AI factions stay at vanilla strength. Factions with a pilot buy waves by finished sorties and ignore this.",
            MfdStrings.Settings.AiStaffConvoys,
            "AI-only factions buy one combat convoy from their own pool every 2 minutes while their operation runs, and only when the pool holds at least twice the price. Off (default): AI factions stay at vanilla strength.",
            tableSection: "THEATER OPS");
    }
}

internal sealed class CombatAdjustSettings
{
    internal const string ExternalOwns = "ANOTHER MOD OWNS THIS";

    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> LinkDiscipline { get; }
    public ConfigEntry<float> LinkChance { get; }
    public ConfigEntry<float> LinkCloseRangeKm { get; }
    public ConfigEntry<bool> TrackFog { get; }
    public ConfigEntry<float> FogScale { get; }
    public ConfigEntry<float> TrackExpirySeconds { get; }
    public ConfigEntry<float> MissileFailChance { get; }
    public ConfigEntry<float> CountermeasureScale { get; }
    public ConfigEntry<bool> ArmourSmoke { get; }
    public ConfigEntry<bool> ShipDecoys { get; }
    public ConfigEntry<bool> SamEmcon { get; }

    public CombatAdjustSettings(ModuleContext ctx, Func<bool> external)
    {
        SettingsSection s = ctx.Settings("CombatAdjust");
        Func<string> owned = () => external() ? ExternalOwns : null;
        Enabled = s.Switch("Enabled", true,
            "Install combat adjustments at startup: fewer sightings on the shared picture, drifting old contacts, missiles that can fail, smoke, ship decoys and SAM radars that go dark.");
        LinkDiscipline = s.HostToggle(1, "LinkDiscipline", true,
            "Only radars and aircraft put what they see on the shared picture straight away. Ground and ship lookouts report distant contacts only now and then; close contacts always.",
            MfdStrings.Settings.LinkDiscipline,
            "Radars and aircraft share what they see at once; ground and ship lookouts report distant contacts only now and then.",
            unavailable: owned, tableSection: "COMBAT");
        TrackFog = s.HostToggle(2, "TrackFog", true,
            "A contact nobody is reporting drifts on the map and in the AI's picture, further the longer it goes unseen. Contacts being reported stay exact.",
            MfdStrings.Settings.TrackFog,
            "Contacts nobody is reporting drift, further the longer they go unseen. Contacts being reported stay exact.",
            unavailable: owned, tableSection: "COMBAT");
        ArmourSmoke = s.HostToggle(3, "ArmourSmoke", true,
            "Armoured vehicles pop smoke at laser, TV and IR guided weapons coming for them (2 charges). Smoke breaks those locks and hides the vehicle from lookouts.",
            MfdStrings.Settings.ArmourSmoke,
            "Armoured vehicles pop smoke at laser, TV and IR guided weapons; the smoke breaks those locks.",
            tableSection: "COMBAT");
        ShipDecoys = s.HostToggle(4, "ShipDecoys", true,
            "Ships fire chaff and decoy salvos at guided missiles coming for them (6 salvos).",
            MfdStrings.Settings.ShipDecoys,
            "Ships fire chaff and decoy salvos at guided missiles coming for them.",
            tableSection: "COMBAT");
        SamEmcon = s.HostToggle(5, "SamEmcon", true,
            "Ground radars switch off when an anti-radiation missile comes for them, then back on once it is gone. The site is blind while it hides.",
            MfdStrings.Settings.SamEmcon,
            "Ground radars switch off when an anti-radiation missile comes for them.",
            tableSection: "COMBAT");
        LinkChance = s.HostNumber(10, "LinkChance", 0.25f, 0f, 1f, 0.05f,
            "Chance that a lookout's sighting of a distant contact reaches the shared picture on each scan.",
            MfdStrings.Settings.LinkChance,
            "Chance a lookout's distant sighting reaches the picture on each scan.",
            Percent, unavailable: owned, tableSection: "COMBAT");
        LinkCloseRangeKm = s.HostNumber(11, "LinkCloseRangeKm", 3f, 0f, 10f, 0.5f,
            "A lookout always reports a contact closer than this (km).",
            MfdStrings.Settings.CloseRange,
            "Lookouts always report contacts closer than this.",
            v => v.ToString("0.0", CultureInfo.InvariantCulture) + " KM",
            unavailable: owned, tableSection: "COMBAT");
        FogScale = s.HostNumber(12, "FogScale", 1f, 0f, 3f, 0.25f,
            "How far unreported contacts drift (1 = ground 3 m/s up to 600 m, ships 5 m/s, aircraft 30 m/s up to 1000 m).",
            MfdStrings.Settings.FogScale,
            "How far unreported contacts drift.",
            Times, unavailable: owned, tableSection: "COMBAT");
        TrackExpirySeconds = s.HostNumber(13, "TrackExpirySeconds", 180f, 0f, 600f, 30f,
            "A moving ground or sea contact nobody has seen for this long leaves the picture; aircraft after a third of it. 0 keeps contacts forever (vanilla).",
            MfdStrings.Settings.TrackMemory,
            "Unseen ground and sea contacts leave the picture after this; aircraft after a third.",
            v => v <= 0f ? "OFF" : v.ToString("0", CultureInfo.InvariantCulture) + " S",
            unavailable: owned, tableSection: "COMBAT");
        MissileFailChance = s.HostNumber(14, "MissileFailChance", 0.08f, 0f, 0.3f, 0.01f,
            "Share of guided missiles that fail on their own: half with a dud proximity fuse (direct hits only), half with a seeker that wanders off.",
            MfdStrings.Settings.MissileFailures,
            "Share of guided missiles that fail on their own.",
            Percent, unavailable: owned, tableSection: "COMBAT");
        CountermeasureScale = s.HostNumber(15, "CountermeasureScale", 1.5f, 1f, 3f, 0.25f,
            "How much stronger flares, chaff and jamming are against missiles (1 = vanilla).",
            MfdStrings.Settings.Countermeasures,
            "How much stronger flares, chaff and jamming are.",
            Times, unavailable: owned, tableSection: "COMBAT");
    }

    private static string Percent(float v) => (v * 100f).ToString("0", CultureInfo.InvariantCulture) + " %";
    private static string Times(float v) => "X" + v.ToString("0.00", CultureInfo.InvariantCulture);
}

internal sealed class UrbanCombatSettings
{
    public ConfigEntry<bool> GarrisonsEnabled { get; }
    public ConfigEntry<int> GarrisonsPerZone { get; }
    public ConfigEntry<int> TroopsPerDeploy { get; }
    public ConfigEntry<int> AirDefenseCampsPerZone { get; }
    public ConfigEntry<bool> SiegeEnabled { get; }
    public ConfigEntry<float> SiegeDefenseScale { get; }
    public ConfigEntry<bool> SiegeArmorBonus { get; }
    public ConfigEntry<UrbanWarzoneLevel> WarzoneVisuals { get; }
    public ConfigEntry<bool> WarzoneAudio { get; }
    public ConfigEntry<bool> StrikeSuppression { get; }

    public UrbanCombatSettings(ModuleContext ctx)
    {
        SettingsSection g = ctx.Settings("Garrisons");
        SettingsSection ad = ctx.Settings("Air Defense");
        SettingsSection aa = ctx.Settings("Air Assault");
        SettingsSection wz = ctx.Settings("Urban Warzone");

        GarrisonsEnabled = g.HostToggle(1, "Enabled", true,
            "Turn a few civilian buildings near owned airbases into defensive positions. Also required by the Zone Fortification support action. Host-authoritative: on a server, only the host's value applies.",
            MfdStrings.Settings.Garrisons,
            "Turn civilian buildings near owned airbases into defensive positions. Also required by Zone Fortification.",
            tableSection: "URBAN COMBAT");
        GarrisonsPerZone = g.HostNumber(2, "BuildingsPerZone", 2, 0, 6, 1,
            "Occupied civilian buildings per controlled zone. Urban zones add up to three above this while siege is on; a successful Zone Fortification request adds one above the zone's current count. 0 leaves zones undefended without disabling the feature. Host-authoritative: on a server, only the host's value applies.",
            MfdStrings.Settings.BuildingsPerZone,
            "Occupied civilian buildings per controlled zone (0 turns them off).",
            tableSection: "URBAN COMBAT");
        AirDefenseCampsPerZone = ad.HostNumber(3, "CampsPerZone", 3, 0, 6, 1,
            "Infantry air defence camps (two MANPADS, 23mm, MG) dug in around every held airbase at mission start, 2-3 km out and facing the nearest enemy base, so enemy territory is dangerous to overfly. 0 turns them off. Capped at 64 camps per map. Host-authoritative: on a server, only the host's value applies.",
            MfdStrings.Settings.AdCampsPerZone,
            "Infantry air-defence camps dug in 2-3 km out around each held airbase at mission start.",
            tableSection: "URBAN COMBAT");
        SiegeEnabled = g.HostToggle(4, "UrbanSiege", true,
            "Cities resist capture: urban zones gain capture defense from their size and intact rooftop nests, and control cannot drain past the strongpoint floor until the nests fall. Requires zone garrisons. Host-authoritative: on a server, only the host's value applies.",
            MfdStrings.Settings.UrbanSiege,
            "Cities resist capture while their rooftop strongpoints stay intact.",
            tableSection: "URBAN COMBAT");
        SiegeDefenseScale = g.HostNumber(5, "UrbanDefenseScale", 1f, 0f, 3f, 0.25f,
            "Overall urban siege strength. 0 is vanilla capture pacing everywhere; higher values slow city captures further and raise the strongpoint floor. Requires urban siege. Host-authoritative: on a server, only the host's value applies.",
            MfdStrings.Settings.DefenseScale,
            "Overall urban siege strength and strongpoint floor.",
            v => v.ToString("0.00", CultureInfo.InvariantCulture) + "x",
            tableSection: "URBAN COMBAT");
        SiegeArmorBonus = g.HostToggle(6, "UrbanArmorBonus", true,
            "Ground vehicles lead urban assaults: their capture strength rises inside towns, cities and metros, so infantry alone takes a city only slowly. Requires urban siege. Host-authoritative: on a server, only the host's value applies.",
            MfdStrings.Settings.ArmorAssaultBonus,
            "Ground vehicles lead city assaults and push past infantry alone.",
            tableSection: "URBAN COMBAT");
        StrikeSuppression = g.HostToggle(7, "StrikeSuppression", true,
            "Bombs, rockets and cannon near an enemy rooftop nest pin it: pinned guns stop firing, breaches finish faster and the siege floor drops while it recovers. Host-authoritative: on a server, only the host's value applies.",
            MfdStrings.Settings.StrikeSuppression,
            "Bombs, rockets and cannon near an enemy rooftop nest pin it: pinned guns stop firing, breaches finish faster and the siege floor drops while it recovers.",
            tableSection: "URBAN COMBAT");
        TroopsPerDeploy = aa.HostNumber(8, "InfantryPerInsertion", 8, 2, 16, 2,
            "HALO paratroopers per release, in one stick out the ramp; every four form a wingsuit fireteam. Vanilla defense emplacements provide the authoritative combat behavior.",
            MfdStrings.Settings.InfantryPerDrop,
            "HALO paratroopers per release; every four form a wingsuit fireteam.",
            tableSection: "URBAN COMBAT");

        WarzoneVisuals = wz.ClientChoice("Visuals", UrbanWarzoneLevel.High,
            "Tracers, muzzle flashes, ground impacts, smoke columns and flares around contested cities. Capped by overall FX quality.",
            MfdStrings.Settings.UrbanBattles,
            "Tracers, muzzle flashes, ground impacts and smoke around contested cities. Capped by overall FX quality.",
            new[] { MfdStrings.Settings.Off, MfdStrings.Settings.Low, MfdStrings.Settings.Medium, MfdStrings.Settings.High },
            SettingsTab.Visuals, "WORLD FX",
            values: new[] { UrbanWarzoneLevel.Off, UrbanWarzoneLevel.Low, UrbanWarzoneLevel.Medium, UrbanWarzoneLevel.High });
        WarzoneAudio = wz.ClientToggle("Audio", true,
            "Distant small-arms crackle and firefight ambience for the nearest hot urban zones.",
            MfdStrings.Settings.BattleAudio,
            "Distant small-arms crackle and firefight ambience for the two nearest hot urban zones.",
            SettingsTab.Visuals, "AUDIO");
    }
}
