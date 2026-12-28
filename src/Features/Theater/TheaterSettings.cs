using BoscaliSummer.Core.Ui;
using System;
using System.Globalization;
using BepInEx.Configuration;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater;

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
            "Run the rotating world-event director: one curated event at a time with its real gameplay modifier, shown on FAC, then Politics. On the host this stops rotation; on a client it hides the panel and alert only, because the host's events still price support for that player.");
        SuperEventsEnabled = s.HostToggle(1, "SuperEventsEnabled", true,
            "Let the director start scripted superevents. These are rare, faction-targeted interventions that change a faction's funds, supply and support prices. Host-authoritative. Off leaves minor and medium events only.",
            MfdStrings.Settings.Superevents,
            "Allow scripted, faction-targeted superevents.",
            tableSection: "WORLD EVENTS");
        EffectStrength = s.HostNumber(2, "EffectStrength", 1f, 0f, 2f, 0.05f,
            "Scales every event modifier without editing the catalog. 1.0 is the shipped balance, 0.5 halves each effect, 0 makes events flavor only, 2.0 doubles each effect. Host-authoritative. On a server, only the host's value applies.",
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
            "How many finished events the theater keeps this mission.",
            new AcceptableValueRange<int>(0, 16));
        AlertsEnabled = s.Toggle("AlertsEnabled", true,
            "Show the superevent alert banner when one begins. Client-local, so each player sets it for themselves.");
        PicturesEnabled = s.ClientToggle("PicturesEnabled", true,
            "Show event artwork. OFF replaces pictures in event cards, archive dossiers and superevent alerts with a generic event symbol. Client-local; applies now without changing event effects.",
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
            "Grow trench networks and fortify the battlefield automatically.");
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
            "Distance in meters before trench geometry is culled from the flight camera. The mid LODs keep real earthwork silhouettes, so a front stays visible from cruise altitude.",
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

    private static ConfigEntry<float> armySize;
    internal static float ArmySize => armySize != null ? armySize.Value : 1f;

    public TheaterOpsSettings(ModuleContext ctx, Func<bool> rtsOwnsOrders)
    {
        SettingsSection s = ctx.Settings("TheaterOps");
        Enabled = s.Switch("Enabled", true,
            "Run the naval front: AI fleets patrol the sea lanes, screen the coast and support the fight ashore. Needs the NAVAL FRONT mission switch.");
        FrontlineTacticsEnabled = s.HostToggle(1, "FrontlineTacticsEnabled", true,
            "Let the staff steer AI ground vehicles: group them, stage them behind the line and advance them on the pilot's operation. When off, they keep the game's own orders. Vanilla supply and player orders remain authoritative.",
            MfdStrings.Settings.FrontlineTactics,
            "AI ground groups follow the staff's operation. They form up behind the line, then advance. When off, vehicles keep the game's own orders and the staff still plans.",
            unavailable: () => rtsOwnsOrders() ? "GROUND CONTROL RTS OWNS GROUND ORDERS" :
                MissionProfile.AllowsModule("living-war") ? null : "LIVING WAR IS OFF IN THIS MISSION",
            tableSection: "THEATER OPS");
        armySize = s.HostNumber(2, "ArmySize", 1f, 0.5f, 3f, 0.25f,
            "Size of both armies in WarBox: scales the ground vehicles each side has in stock when a mission starts, and how many it keeps in the field. Bigger armies need a faster computer.",
            "ARMY SIZE",
            "Ground vehicles in stock at the start of a WarBox mission, and how many each side keeps in the field. Bigger armies cost performance.",
            v => "X" + v.ToString("0.00", CultureInfo.InvariantCulture),
            tableSection: "THEATER OPS");
    }
}

/// <summary>
/// Settings for combat realism: who shares sightings, drifting old contacts, missile failures, stronger flares and chaff,
/// armour smoke, ship decoys and SAM radars going dark.
/// </summary>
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

/// <summary>
/// Settings for city fighting: occupied buildings and air defence camps per base, siege strength, armour bonus, nest
/// suppression, paratroopers per drop, battle effects and sound.
/// </summary>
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
            "Turn a few civilian buildings near owned airbases into defensive positions. Also required by the Zone Fortification support action. Host-authoritative. On a server, only the host's value applies.",
            MfdStrings.Settings.Garrisons,
            "Turn civilian buildings near owned airbases into defensive positions. Also required by Zone Fortification.",
            tableSection: "URBAN COMBAT");
        GarrisonsPerZone = g.HostNumber(2, "BuildingsPerZone", 2, 0, 6, 1,
            "Occupied civilian buildings per controlled zone. Urban zones add up to three above this while siege is on; a successful Zone Fortification request adds one above the zone's current count. 0 leaves zones undefended without disabling the feature. Host-authoritative. On a server, only the host's value applies.",
            MfdStrings.Settings.BuildingsPerZone,
            "Occupied civilian buildings per controlled zone (0 turns them off).",
            tableSection: "URBAN COMBAT");
        AirDefenseCampsPerZone = ad.HostNumber(3, "CampsPerZone", 3, 0, 6, 1,
            "Infantry air defence camps (two MANPADS, 23mm, MG) dug in around every held airbase at mission start, 2-3 km out and facing the nearest enemy base, so enemy territory is dangerous to overfly. 0 turns them off. Capped at 64 camps per map. Host-authoritative. On a server, only the host's value applies.",
            MfdStrings.Settings.AdCampsPerZone,
            "Infantry air-defence camps dug in 2-3 km out around each held airbase at mission start.",
            tableSection: "URBAN COMBAT");
        SiegeEnabled = g.HostToggle(4, "UrbanSiege", true,
            "Cities resist capture. Urban zones gain capture defense from their size and intact rooftop nests, and control cannot drain past the strongpoint floor until the nests fall. Requires zone garrisons. Host-authoritative. On a server, only the host's value applies.",
            MfdStrings.Settings.UrbanSiege,
            "Cities resist capture while their rooftop strongpoints stay intact.",
            tableSection: "URBAN COMBAT");
        SiegeDefenseScale = g.HostNumber(5, "UrbanDefenseScale", 1f, 0f, 3f, 0.25f,
            "Overall urban siege strength. 0 is vanilla capture pacing everywhere; higher values slow city captures further and raise the strongpoint floor. Requires urban siege. Host-authoritative. On a server, only the host's value applies.",
            MfdStrings.Settings.DefenseScale,
            "Overall urban siege strength and strongpoint floor.",
            v => v.ToString("0.00", CultureInfo.InvariantCulture) + "x",
            tableSection: "URBAN COMBAT");
        SiegeArmorBonus = g.HostToggle(6, "UrbanArmorBonus", true,
            "Ground vehicles lead urban assaults. Their capture strength rises inside towns, cities and metros, so infantry alone takes a city only slowly. Requires urban siege. Host-authoritative. On a server, only the host's value applies.",
            MfdStrings.Settings.ArmorAssaultBonus,
            "Ground vehicles raise capture strength in towns, cities and metros.",
            tableSection: "URBAN COMBAT");
        StrikeSuppression = g.HostToggle(7, "StrikeSuppression", true,
            "Bombs, rockets and cannon near an enemy rooftop nest pin it. Pinned guns stop firing, breaches finish faster and the siege floor drops while it recovers. Host-authoritative. On a server, only the host's value applies.",
            MfdStrings.Settings.StrikeSuppression,
            "Bombs, rockets and cannon near an enemy rooftop nest pin it. Pinned guns stop firing, breaches finish faster and the siege floor drops while it recovers.",
            tableSection: "URBAN COMBAT");
        TroopsPerDeploy = aa.HostNumber(8, "InfantryPerInsertion", 8, 2, 16, 2,
            "HALO paratroopers per release, in one stick out the ramp; every four form a wingsuit fireteam. Combat uses vanilla defense emplacements.",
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

internal sealed class UnitLobotomySettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> AStarRoadPathfinder { get; }
    public ConfigEntry<bool> GroundFollowerLobotomy { get; }
    public ConfigEntry<bool> GroundSettledSleep { get; }
    public ConfigEntry<bool> GroundFarGlide { get; }
    public ConfigEntry<float> GroundFarLodMeters { get; }
    public ConfigEntry<int> TurretThrottleMinUnits { get; }
    public ConfigEntry<bool> AirWingmanLobotomy { get; }
    public ConfigEntry<float> AirComplexPhysicsEnterM { get; }
    public ConfigEntry<float> AirComplexPhysicsExitM { get; }

    public UnitLobotomySettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("UnitLobotomy");
        Enabled = s.Switch("Enabled", true,
            "Enable macro Battle Group & Air Formation unit lobotomy optimizations so large theaters run smoothly with far more units.");
        AStarRoadPathfinder = s.HostOnly("AStarRoadPathfinder", true,
            "Replace vanilla O(V^2 log V) RoadPathfinder Dijkstra sort with a zero-alloc binary-heap A* search.");
        GroundFollowerLobotomy = s.HostOnly("GroundFollowerLobotomy", true,
            "Route only one Battle Group leader along roads; followers steer directly to formation slots and share leader/radar sensors.");
        GroundSettledSleep = s.HostOnly("GroundSettledSleep", true,
            "Put settled, holding ground vehicles into low-cost Burst job sleep (monoBehaviourEnabled=false) while keeping turrets, damage and Mirage sync live.");
        GroundFarGlide = s.HostOnly("GroundFarGlide", true,
            "Drive ground vehicles far from every player along the ground without suspension physics or ground contacts, so the map can hold many more of them.");
        GroundFarLodMeters = s.HostOnly("GroundFarLodMeters", 3500f,
            "Distance from players/camera (meters) beyond which ground followers stagger pathfinder ticks and server transform updates.",
            new AcceptableValueRange<float>(1500f, 15000f));
        TurretThrottleMinUnits = s.HostOnly("TurretThrottleMinUnits", 80,
            "Total unit count threshold above which engaged turrets and cone scans throttle redundant target rescans.",
            new AcceptableValueRange<int>(40, 400));
        AirWingmanLobotomy = s.HostOnly("AirWingmanLobotomy", true,
            "Lobotomize AI air package wingmen during transit/CAP/rejoin so they fly FormationCatalog slots and wake full combat on engagement or missile alert.");
        AirComplexPhysicsEnterM = s.HostOnly("AirComplexPhysicsEnterM", 1500f,
            "Distance from players/camera (meters) inside which non-player AI aircraft switch from simplePhysics to multi-part complex physics (0 = keep simplePhysics).",
            new AcceptableValueRange<float>(0f, 15000f));
        AirComplexPhysicsExitM = s.HostOnly("AirComplexPhysicsExitM", 3000f,
            "Distance from players/camera (meters) beyond which non-player AI aircraft revert from complex physics back to simplePhysics.",
            new AcceptableValueRange<float>(500f, 22000f));
    }
}

internal sealed class AirFormationSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<int> MaxAiAircraftPerSide { get; }
    public ConfigEntry<int> MaxActivePackagesPerSide { get; }
    public ConfigEntry<float> AutoSortieIntervalSeconds { get; }
    public ConfigEntry<bool> AllowAirborneIngressSpawn { get; }

    public AirFormationSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("AirFormations");
        Enabled = s.Switch("Enabled", true,
            "Enable TheaterAirDirector to launch and task cohesive 2/4/6-ship fixed-wing and helicopter formations automatically and from STR AIR & OPS.");
        MaxAiAircraftPerSide = s.HostOnly("MaxAiAircraftPerSide", 16,
            "Maximum simultaneous AI aircraft per faction managed in Theater air packages.",
            new AcceptableValueRange<int>(4, 32));
        MaxActivePackagesPerSide = s.HostOnly("MaxActivePackagesPerSide", 5,
            "Maximum concurrent multi-ship air/helicopter packages per faction.",
            new AcceptableValueRange<int>(1, 10));
        AutoSortieIntervalSeconds = s.HostOnly("AutoSortieIntervalSeconds", 22f,
            "Seconds between automatic Theater AI air/helicopter formation package launches per faction.",
            new AcceptableValueRange<float>(15f, 180f));
        AllowAirborneIngressSpawn = s.HostOnly("AllowAirborneIngressSpawn", true,
            "Allow airborne formation ingress spawns via AirStart when airbase hangars or runways are full or damaged.");
    }
}
