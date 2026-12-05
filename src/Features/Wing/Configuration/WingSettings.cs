using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Settings;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Configuration;

internal enum HighlightMode { Off, Wing, WingAndTargets }

internal sealed class WingSettings
{
    internal const int SchemaVersion = 1;

    public static WingSettings Instance { get; private set; }

    internal static string DataRoot => AirframeProfiles.DataRoot;

    private static bool? simRun;
    internal static bool SimRun => simRun ?? (simRun = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"))).Value;
    internal static string RecordsRoot => SimRun ? Path.Combine(DataRoot, "sim") : DataRoot;

    public static readonly string[] HotasCommands =
    {
        "CallWingman", "FormUp", "NextShape", "NextSpacing", "Dismiss",
        "Engage", "Disengage", "AttackTarget", "Splash", "ClearMySix",
        "BogeyDope", "Rtb", "OrbitHere", "GoHigh", "GoLow", "Level",
        "ApOff",
    };

    // Wing
    public ConfigEntry<string> DefaultFormation { get; }
    public ConfigEntry<SpacingPreset> DefaultSpacing { get; }
    public ConfigEntry<int> MaxWingmen { get; }
    public ConfigEntry<string> CallAirframe { get; }

    // Squadron & Supply
    public ConfigEntry<bool> PilotProgression { get; }
    public ConfigEntry<float> RankEffect { get; }
    public ConfigEntry<bool> SandboxFreeCalls { get; }
    public ConfigEntry<OverLimitMode> OverLimit { get; }
    public ConfigEntry<bool> TakeoverOnDeath { get; }
    public ConfigEntry<float> RecruitmentCostRate { get; }

    // Combat & Radio
    public ConfigEntry<WinchesterAction> AfterWinchester { get; }
    public ConfigEntry<BingoAction> AfterBingo { get; }
    public ConfigEntry<float> FallBackRatio { get; }
    public ConfigEntry<string> Doctrine { get; }
    public ConfigEntry<ChatterLevel> Radio { get; }
    public ConfigEntry<bool> ContactCalls { get; }

    // Loadout
    public ConfigEntry<string> LoadoutTemplates { get; }
    public ConfigEntry<string> LoadoutLiveries { get; }

    // WMC
    public ConfigEntry<bool> ShowWmc { get; }
    public ConfigEntry<bool> ReduceMotion { get; }
    public ConfigEntry<HighlightMode> MapMarkers { get; }

    // Keys & HOTAS
    public ConfigEntry<KeyboardShortcut> KeyCallWingman { get; }
    public ConfigEntry<KeyboardShortcut> KeyFormUp { get; }
    public ConfigEntry<KeyboardShortcut> KeyNextShape { get; }
    public ConfigEntry<KeyboardShortcut> KeyNextSpacing { get; }
    public ConfigEntry<KeyboardShortcut> KeyBuddyAttack { get; }
    public ConfigEntry<KeyboardShortcut> KeyNextField { get; }
    public ConfigEntry<KeyboardShortcut> KeyMoveAhead { get; }
    public ConfigEntry<KeyboardShortcut> KeyDismiss { get; }
    public ConfigEntry<KeyboardShortcut> KeyWmc { get; }
    public ConfigEntry<KeyboardShortcut> KeyWing { get; }
    public ConfigEntry<KeyboardShortcut> KeyApLevel { get; }
    public ConfigEntry<KeyboardShortcut> KeyApHeading { get; }
    public ConfigEntry<KeyboardShortcut> KeyApAltitude { get; }
    public ConfigEntry<KeyboardShortcut> KeyApVerticalSpeed { get; }
    public ConfigEntry<KeyboardShortcut> KeyApSpeed { get; }
    public ConfigEntry<KeyboardShortcut> KeyApOff { get; }
    public ConfigEntry<string> HotasWingKey { get; }
    public ConfigEntry<bool> HotasLogButtons { get; }
    public KeyValuePair<string, ConfigEntry<string>>[] Hotas { get; }

    // Debug
    public ConfigEntry<bool> DevTools { get; }
    public ConfigEntry<bool> VerboseLogging { get; }

    // Squad & Aces
    public ConfigEntry<PilotLifeMode> PilotLives { get; }
    public ConfigEntry<bool> EnemyAceHunts { get; }
    public ConfigEntry<float> HeatThreshold { get; }
    public ConfigEntry<float> HuntCooldown { get; }
    public ConfigEntry<int> DebugWingTier { get; }

    // Progression & Squadron Cosmetics
    public ConfigEntry<bool> ProgressionEnabled { get; }
    public ConfigEntry<int> ScorePerPoint { get; }
    public ConfigEntry<int> MaximumPoints { get; }
    public ConfigEntry<float> PerkStrength { get; }
    public ConfigEntry<string> SquadronName { get; }
    public ConfigEntry<string> Emblem { get; }
    public ConfigEntry<string> EmblemFile { get; }
    public ConfigEntry<EmblemPaint> EmblemPaint { get; }
    public ConfigEntry<string> PilotProfile { get; }

    private string debugResult = "Host only. Fly an aircraft in a running mission.";

    public WingSettings(ModuleContext ctx)
    {
        Instance = this;
        ConfigFile c = ctx.Registry.File;
        SettingsSection wing = ctx.Settings("Wing");
        SettingsSection squadron = ctx.Settings("Squadron");
        SettingsSection supply = ctx.Settings("Supply");
        SettingsSection combat = ctx.Settings("Combat");
        SettingsSection radio = ctx.Settings("Radio");
        SettingsSection loadout = ctx.Settings("Loadout");
        SettingsSection wmc = ctx.Settings("Wmc");
        SettingsSection squad = ctx.Settings("Squad");
        SettingsSection prog = ctx.Settings("Progression");
        SettingsSection keys = ctx.Settings("Keys");

        ConfigMenu.HideLazy(c.Bind("Meta", "SchemaVersion", SchemaVersion, new ConfigDescription(
            "Settings schema written by Wing Command. Do not edit.", null,
            new ConfigurationManagerAttributes { Browsable = false })));

        DefaultFormation = wing.Entry("DefaultFormation", "finger-four-right",
            "Formation a new wing flies: an id from formations.json (for example finger-four-right, combat-spread).");
        DefaultSpacing = wing.Entry("DefaultSpacing", SpacingPreset.Standard,
            "Spacing a new wing flies: Close 40 m, Standard 80 m, Open 160 m, Spread 350 m (clamped to the shape).");
        MaxWingmen = wing.Entry("MaxWingmen", 3,
            "Most wingmen you can call (host only).",
            new AcceptableValueRange<int>(1, 3));
        CallAirframe = wing.Entry("CallAirframe", "",
            "Airframe to call, by unit name (for example FS-20). Empty calls your own type. Fixed-wing only in this build.");

        PilotProgression = squadron.Entry("PilotProgression", true,
            "Pilots earn XP, ranks and perks, and fly better with rank.");
        RankEffect = squadron.Entry("RankEffect", 1f,
            "How much rank changes how a pilot flies and fights (0 off, 1 normal, 2 double).",
            new AcceptableValueRange<float>(0f, 2f));
        SandboxFreeCalls = squadron.Entry("SandboxFreeCalls", false,
            "Calls cost nothing: no allocation is charged, no stock is checked, and the faction's stock never moves.");
        TakeoverOnDeath = squadron.Entry("TakeoverOnDeath", true,
            "When you are shot down or eject, offer to fly on in one of your wingmen's aircraft (host or single player).");
        RecruitmentCostRate = squadron.Entry("RecruitmentCostRate", 0.25f,
            "Taking command of a faction aircraft already flying costs this share of its value, once per aircraft.",
            new AcceptableValueRange<float>(0f, 1f));
        OverLimit = supply.Entry("OverLimit", OverLimitMode.Surcharge,
            "A requisition over the faction's AI aircraft limit: Surcharge costs 3x, MatchEnemy lets enemy field +1, RtbOne sends one non-wing AI home.");

        AfterWinchester = combat.Entry("AfterWinchester", WinchesterAction.Rejoin,
            "A wingman out of ammunition in a fight: Rejoin the formation, Rtb (land and return to reserve), or Refit (land, rearm and take off again).");
        AfterBingo = combat.Entry("AfterBingo", BingoAction.Rtb,
            "A wingman at bingo fuel: Rtb (land and return to reserve) or Refit (land, refuel and take off again).");
        FallBackRatio = combat.Entry("FallBackRatio", 2f,
            "An engaged wing facing this many enemy aircraft per fighting wingman falls back into formation; 0 turns it off.",
            new AcceptableValueRange<float>(0f, 10f));
        Doctrine = combat.Entry("Doctrine", "Reserve",
            "What wingmen shoot at while holding formation: Reserve, Escort, Sweep, or a custom line.");

        ctx.Registry.TryGet("Radio", "Level", out ConfigEntry<ChatterLevel> radioLevel);
        Radio = radioLevel ?? radio.Entry("Level", ChatterLevel.Full,
            "The radio (wingmen, AWACS, tower, command, intercepted enemy traffic): Off, Essential or Full.");

        ContactCalls = radio.Entry("ContactCalls", true,
            "Wingmen call new enemy aircraft within 40 km with bearing, range, altitude and aspect from you. Scout Ahead reports ground contacts either way.");

        LoadoutTemplates = loadout.Entry("SavedTemplates", "",
            "Saved per-pylon custom loadouts, one per airframe (airframe|id|name|store keys; records separated by semicolons).");
        LoadoutLiveries = loadout.Entry("Liveries", "",
            "The livery each airframe's wingmen wear (airframe|token; B = built in, A = app-data skin, W = workshop item).");

        ShowWmc = wmc.ClientToggle("Show", true,
            "Show the WMC panel on a map bezel button (maximized map).",
            "WING PANEL", "The WMC wing panel on a map bezel button.", SettingsTab.Panels, "SCREENS");
        ReduceMotion = wmc.ClientToggle("ReduceMotion", false,
            "No blinking, punches or flashes on the WMC panel: every cue shows steady.",
            "REDUCE WMC MOTION", "Keep cues steady on the WMC panel without blinking or flashes.", SettingsTab.Panels, "SCREENS");
        MapMarkers = wmc.ClientChoice("MapMarkers", HighlightMode.WingAndTargets,
            "Mark wingmen (element colour and badge) and, with WingAndTargets, the wing's targets on map and HUD icons.",
            "MAP MARKERS", "Which wing icons and targets are highlighted on the tactical map and HUD.",
            new[] { "OFF", "WING ONLY", "WING & TARGETS" }, SettingsTab.Map, "MAP");

        KeyCallWingman = Key(c, "CallWingman", "Call one wingman (Wing/CallAirframe, or your type).", 50);
        KeyFormUp = Key(c, "FormUp", "Every wingman rejoins now.", 49);
        KeyNextShape = Key(c, "NextShape", "Next formation shape in the family.", 48);
        KeyNextSpacing = Key(c, "NextSpacing", "Next spacing preset (Close, Standard, Open, Spread).", 47);
        KeyDismiss = Key(c, "Dismiss", "Release every wingman to the game's AI.", 46);
        KeyBuddyAttack = Key(c, "BuddyAttack", "The wing attacks your locked target with you.", 46);
        KeyNextField = Key(c, "NextField", "Next airfield for landings and launches.", 46);
        KeyMoveAhead = Key(c, "MoveAhead", "The wing moves 10 km ahead of you, then orbits.", 46);
        KeyWmc = Key(c, "Wmc", "Open the WMC on the map: maximizes the map and shows the WMC screen.", 45);
        KeyWing = Key(c, "WingKey", "Hold for the Call Ladder on the HUD strip: then 1-6 picks a stance, a command-card letter gives that order, Enter opens the ladder.", 51);

        ctx.Registry.TryGet("Keys", "AutopilotLevel", out ConfigEntry<KeyboardShortcut> apLevel);
        ctx.Registry.TryGet("Keys", "AutopilotHeading", out ConfigEntry<KeyboardShortcut> apHeading);
        ctx.Registry.TryGet("Keys", "AutopilotAltitude", out ConfigEntry<KeyboardShortcut> apAltitude);
        ctx.Registry.TryGet("Keys", "AutopilotVerticalSpeed", out ConfigEntry<KeyboardShortcut> apVs);
        ctx.Registry.TryGet("Keys", "AutopilotSpeed", out ConfigEntry<KeyboardShortcut> apSpeed);
        ctx.Registry.TryGet("Keys", "AutopilotOff", out ConfigEntry<KeyboardShortcut> apOff);
        KeyApLevel = apLevel ?? keys.Shortcut("AutopilotLevel", KeyboardShortcut.Empty, "Autopilot: wings level.");
        KeyApHeading = apHeading ?? keys.Shortcut("AutopilotHeading", KeyboardShortcut.Empty, "Autopilot: hold heading.");
        KeyApAltitude = apAltitude ?? keys.Shortcut("AutopilotAltitude", KeyboardShortcut.Empty, "Autopilot: hold altitude.");
        KeyApVerticalSpeed = apVs ?? keys.Shortcut("AutopilotVerticalSpeed", KeyboardShortcut.Empty, "Autopilot: hold vertical speed.");
        KeyApSpeed = apSpeed ?? keys.Shortcut("AutopilotSpeed", KeyboardShortcut.Empty, "Autopilot: toggle speed hold.");
        KeyApOff = apOff ?? keys.Shortcut("AutopilotOff", KeyboardShortcut.Empty, "Autopilot: all holds off.");

        HotasWingKey = c.Bind("Hotas", "WingKey", "", new ConfigDescription(
            "Joystick button for the wing key: device:button, e.g. \"T.16000M:6\" or \"any:6\". Empty: unbound.",
            null, new ConfigurationManagerAttributes { Order = 32 }));
        ConfigMenu.HideLazy(HotasWingKey);

        Hotas = new KeyValuePair<string, ConfigEntry<string>>[HotasCommands.Length];
        for (int i = 0; i < HotasCommands.Length; i++)
        {
            ConfigEntry<string> entry = c.Bind("Hotas", HotasCommands[i], "", new ConfigDescription(
                "Joystick button for " + HotasCommands[i] + ": <device>:<button>, e.g. \"T.16000M:5\" or \"any:5\".",
                null, new ConfigurationManagerAttributes { Order = 30 - i }));
            ConfigMenu.HideLazy(entry);
            Hotas[i] = new KeyValuePair<string, ConfigEntry<string>>(HotasCommands[i], entry);
        }

        HotasLogButtons = c.Bind("Hotas", "LogButtons", false, new ConfigDescription(
            "Write every joystick button press to the log as \"[Hotas] <joystick>: button <n>\".",
            null, new ConfigurationManagerAttributes { Order = 31 }));
        ConfigMenu.HideLazy(HotasLogButtons);

        DevTools = c.Bind("Debug", "DevTools", false, new ConfigDescription(
            "Log a landing and rotor trace of each wingman every 10 seconds.",
            null, new ConfigurationManagerAttributes { IsAdvanced = true, Order = 70 }));
        ConfigMenu.HideLazy(DevTools);
        ConfigMenu.HideLazy(c.Bind("Debug", "Overlay", false, new ConfigDescription("Retired: no effect.", null, new ConfigurationManagerAttributes { Browsable = false })));
        ConfigMenu.HideLazy(c.Bind("Debug", "ExportLogs", false, new ConfigDescription("Retired: no effect.", null, new ConfigurationManagerAttributes { Browsable = false })));
        VerboseLogging = c.Bind("Debug", "WingVerboseLogging", false, new ConfigDescription(
            "Log decisions, state transitions and flight diagnostics. Applies immediately.",
            null, new ConfigurationManagerAttributes { DispName = "Debug action logging", Order = 60 }));
        ConfigMenu.HideLazy(VerboseLogging);

        PilotLives = squad.HostChoice(1, "PilotLives", PilotLifeMode.Respawning,
            "Pilot career mode (host authoritative). Respawning retains generated pilot and perks; OneLife retires a confirmed dead pilot.",
            "PILOT LIVES", "Respawning keeps your career on death; One life retires the pilot and resets score progress.",
            HostSettingsPage.Settings, tableSection: "SQUAD AND ACES");
        EnemyAceHunts = squad.HostToggle(2, "EnemyAceHunts", true,
            "Enemy aces lead escalating wings that hunt a player once enemy heat is full. Host authoritative.",
            "ENEMY ACE HUNTS", "Enemy aces spawn and hunt pilots who build heat.",
            HostSettingsPage.Settings, tableSection: "SQUAD AND ACES");
        HeatThreshold = squad.HostOnly("HeatThreshold", 24f,
            "Enemy HEAT needed before an ace wing is sent after a player.",
            new AcceptableValueRange<float>(4f, 200f));
        HuntCooldown = squad.HostOnly("HuntCooldown", 180f,
            "Quiet period after a hunt ends.",
            new AcceptableValueRange<float>(60f, 600f));
        DebugWingTier = c.Bind("Debug", "HuntingWingTier", 1, new ConfigDescription(
            "Tier for the Spawn hunting wing action (1-5). Host only.",
            new AcceptableValueRange<int>(1, 5)));
        ConfigMenu.HideLazy(DebugWingTier);
        ConfigMenu.HideLazy(c.Bind("Debug", "SpawnHuntingWing", false, new ConfigDescription(
            "Spawn the selected ace tier against your current aircraft.",
            null, new ConfigurationManagerAttributes { CustomDrawer = DrawDebugActions })));

        ProgressionEnabled = prog.Switch("Enabled", true,
            "Enable the session-scoped Boscali perk board. Turning this off skips its Harmony patches, network handlers and the PILOT page.");
        ScorePerPoint = prog.HostNumber(1, "ScorePerPoint", 250, 50, 10000, 50,
            "Score for the first OPS skill pick. Pick n costs n x this.",
            "SCORE PER PICK", "Score required for the first OPS skill pick (each next pick scales up).",
            page: HostSettingsPage.Settings, tableSection: "PROGRESSION");
        MaximumPoints = prog.HostOnly("MaximumPoints", 7,
            "Most picks one player can earn in a mission.",
            new AcceptableValueRange<int>(1, 20));
        PerkStrength = prog.Entry("PerkStrength", 1f,
            "Retired with the flying passives; kept for config compatibility.",
            new AcceptableValueRange<float>(0f, 2f));

        SquadronName = squadron.Entry("Name", "BOSCALI SUMMER",
            "Local squadron name shown on the PILOT pilot dossier. Cosmetic and client-local.");
        Emblem = squadron.Entry("Emblem", EmblemDesign.DefaultText,
            "Local generated insignia, encoded as shape.division.charge.accent.field.second.ink.number. Design it in PILOT's STUDIO tab.");
        EmblemFile = squadron.Entry("EmblemFile", "",
            "Optional PNG path used instead of the procedural emblem inside BepInEx/config/BoscaliSummer/Emblems.");
        EmblemPaint = squadron.ClientChoice("EmblemPaint", Domain.EmblemPaint.Colour,
            "Paint insignia on tail fins: your own on your aircraft and your wingmen, and each enemy ace wing's crest on that wing.",
            "TAIL FIN PAINT", "Paint squadron and ace emblems on aircraft tail fins.",
            new[] { "OFF", "COLOUR", "LOW-VIS" }, SettingsTab.Visuals, "SQUADRON");
        PilotProfile = squadron.Entry("PilotProfile", "",
            "Callsign of a Wing Command custom pilot used as your local PILOT profile. Leave blank to show the host-generated squadron record.");

        Directory.CreateDirectory(DataRoot);
    }

    private static ConfigEntry<KeyboardShortcut> Key(ConfigFile c, string name, string what, int order)
    {
        ConfigEntry<KeyboardShortcut> entry = c.Bind("Keys", name, KeyboardShortcut.Empty, new ConfigDescription(
            what + " Unbound by default.", null, new ConfigurationManagerAttributes { Order = order }));
        ConfigMenu.HideLazy(entry);
        return entry;
    }

    private void DrawDebugActions(ConfigEntryBase _)
    {
        bool enabled = GUI.enabled;
        try
        {
            bool canDebug = WingRosterState.Available && WingRosterState.SpawnDebugWing != null && WingRosterState.ClearDebugWings != null;
            GUI.enabled = enabled && canDebug;
            if (GUILayout.Button("Spawn tier " + DebugWingTier.Value + " hunting wing"))
                debugResult = WingRosterState.SpawnDebugWing(DebugWingTier.Value);
            if (GUILayout.Button("Clear my debug wings"))
                debugResult = WingRosterState.ClearDebugWings();
        }
        finally { GUI.enabled = enabled; }
        GUILayout.Label(!WingRosterState.Available || WingRosterState.SpawnDebugWing == null ? "Enable Progression and enter a mission as host." : debugResult);
    }
}
