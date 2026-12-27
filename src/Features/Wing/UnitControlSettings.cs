using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;

namespace BoscaliSummer.Features.Wing;

public enum UnselectedTurretAiMode : byte
{
    Defense = 0,
    Engage = 1,
    Hold = 2
}

internal sealed class UnitControlSettings
{
    public const string SectionName = "UnitControl";
    private const string UiSection = "UNIT CONTROL";

    public static UnitControlSettings Instance { get; private set; }

    // Host-authoritative rules (synced via HostSettingsTable under [UnitControl])
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> AllowGroundVehicles { get; }
    public ConfigEntry<bool> AllowNavalShips { get; }
    public ConfigEntry<bool> AllowStaticEmplacements { get; }
    public ConfigEntry<bool> AllowFriendlyAircraftAndDrones { get; }
    public ConfigEntry<bool> AutonomousPointDefense { get; }

    // Client UX & assist settings
    public ConfigEntry<bool> HoldOwnAircraftOnPossess { get; }
    public ConfigEntry<UnselectedTurretAiMode> UnselectedTurretMode { get; }
    public ConfigEntry<bool> BallisticLeadAssist { get; }
    public ConfigEntry<bool> ShipStickyTelegraph { get; }
    public ConfigEntry<bool> ShipHeadingHold { get; }
    public ConfigEntry<bool> DimOccludedGroundMarkers { get; }
    public ConfigEntry<float> CameraSensitivity { get; }
    public ConfigEntry<bool> ShowControlHints { get; }
    public ConfigEntry<bool> SwitchTransitionAnimation { get; }
    public ConfigEntry<float> SwitchTransitionSpeed { get; }

    // Conflict-free keybinds (vanilla Rewired actions Switch View / Free Look / Fire /
    // Next+Previous Weapon / Select / Cancel / Countermeasures / Radar / Gear / Pan+Tilt+Zoom
    // are reused automatically alongside these direct shortcuts).
    public ConfigEntry<KeyCode> PossessSelectedKey { get; }
    public ConfigEntry<KeyCode> ReleaseControlKey { get; }
    public ConfigEntry<KeyCode> ToggleDeployKey { get; }
    public ConfigEntry<KeyCode> ToggleRadarKey { get; }
    public ConfigEntry<KeyCode> ToggleFireControlMapKey { get; }
    public ConfigEntry<KeyCode> CycleViewKey { get; }
    public ConfigEntry<KeyCode> BinocularsKey { get; }
    public ConfigEntry<KeyCode> OnFootUseKey { get; }

    private readonly SettingsRegistry registry;
    private ConfigEntry<KeyCode> menuKey;

    /// <summary>The cockpit radial's key: the unit radial opens on the same one. Looked up late, the cockpit may bind it after this module.</summary>
    public KeyCode MenuKey => menuKey != null || registry.TryGet("Autopilot", "AceRadialKey", out menuKey) ? menuKey.Value : KeyCode.C;

    public UnitControlSettings(ModuleContext ctx)
    {
        Instance = this;
        registry = ctx.Registry;
        SettingsSection s = ctx.Settings(SectionName);

        // Host rules
        Enabled = s.HostToggle(1, "Enabled", true,
            "Enable direct player control of map-selected friendly ground vehicles, ships, emplacements, and aircraft. Host authoritative.",
            "DIRECT UNIT CONTROL",
            "Allow taking direct control of friendly units from the tactical map.",
            HostSettingsPage.Settings, tableSection: UiSection);

        AllowGroundVehicles = s.HostToggle(2, "AllowGroundVehicles", true,
            "Allow players to drive and fire friendly ground vehicles (tanks, IFVs, SPAAGs, SAMs, artillery, radar trucks). Host authoritative.",
            "ALLOW GROUND VEHICLES",
            "Permit possessing friendly ground vehicles.",
            HostSettingsPage.Settings, tableSection: UiSection);

        AllowNavalShips = s.HostToggle(3, "AllowNavalShips", true,
            "Allow players to helm and fight friendly naval ships and carriers. Host authoritative.",
            "ALLOW NAVAL SHIPS",
            "Permit possessing friendly warships, patrol craft, and carriers.",
            HostSettingsPage.Settings, tableSection: UiSection);

        AllowStaticEmplacements = s.HostToggle(4, "AllowStaticEmplacements", true,
            "Allow players to man friendly static emplacements, SAM trailers, and armed structures. Host authoritative.",
            "ALLOW EMPLACEMENTS",
            "Permit possessing friendly static turrets and missile batteries.",
            HostSettingsPage.Settings, tableSection: UiSection);

        AllowFriendlyAircraftAndDrones = s.HostToggle(5, "AllowFriendlyAircraftAndDrones", true,
            "Allow players to take control of friendly AI aircraft and drones from the tactical map. Host authoritative.",
            "ALLOW AIRCRAFT / DRONES",
            "Permit taking over friendly AI aircraft and drones from the tactical map.",
            HostSettingsPage.Settings, tableSection: UiSection);

        AutonomousPointDefense = s.HostToggle(6, "AutonomousPointDefense", true,
            "Keep unselected CIWS and laser point-defense turrets engaging incoming missiles autonomously while possessing a surface unit.",
            "AUTONOMOUS POINT DEFENSE",
            "Leave unselected CIWS and laser PD turrets engaging incoming missiles automatically.",
            HostSettingsPage.Settings, tableSection: UiSection);

        // Client UX settings
        HoldOwnAircraftOnPossess = s.ClientToggle("HoldOwnAircraftOnPossess", true,
            "Hold your own aircraft in a steady orbit (or hover for helicopters) while controlling a ground or naval unit.",
            "HOLD OWN AIRCRAFT",
            "Keep your aircraft orbiting or hovering automatically while you control a surface unit.",
            SettingsTab.Hud, UiSection);

        UnselectedTurretMode = s.ClientChoice("UnselectedTurretMode", UnselectedTurretAiMode.Defense,
            "Default AI stance for unselected weapon stations on ships and multi-turret units: Defense (0), Engage (1), or Hold (2).",
            "UNSELECTED TURRETS",
            "How unselected turrets behave on ships and multi-turret vehicles (Defense, Engage, or Hold).",
            new[] { "DEFENSE", "ENGAGE", "HOLD" },
            SettingsTab.Hud, UiSection);

        BallisticLeadAssist = s.ClientToggle("BallisticLeadAssist", true,
            "Compute ballistic shell drop and moving-target lead solutions on possessed turrets.",
            "BALLISTIC LEAD ASSIST",
            "Show ballistic impact cues and lead assist for guns and artillery.",
            SettingsTab.Hud, UiSection);

        ShipStickyTelegraph = s.ClientToggle("ShipStickyTelegraph", true,
            "Step naval throttle through nautical telegraph detents with a 0% All-Stop detent pause.",
            "SHIP TELEGRAPH DETENTS",
            "Use stepped naval engine-order telegraph detents with an All-Stop pause.",
            SettingsTab.Hud, UiSection);

        ShipHeadingHold = s.ClientToggle("ShipHeadingHold", true,
            "Hold the current naval course with automatic rudder damping once manual steering settles.",
            "SHIP HEADING HOLD",
            "Automatically maintain current ship heading when steering keys are released.",
            SettingsTab.Hud, UiSection);

        DimOccludedGroundMarkers = s.ClientToggle("DimOccludedGroundMarkers", true,
            "Dim terrain-occluded ground unit HUD markers while keeping aircraft and missiles crisp.",
            "DIM OCCLUDED MARKERS",
            "Soften ground markers blocked by terrain to keep surface combat readable.",
            SettingsTab.Hud, UiSection);

        CameraSensitivity = s.ClientLevel("CameraSensitivity", 1.0f,
            "Look and optic sensitivity multiplier while controlling surface units (0.25 to 3.0).",
            0.25f, 3.0f, 0.05f,
            "UNIT CAMERA SENSITIVITY",
            "Scales look and gunner optic slew speed while controlling surface units.",
            SettingsTab.Visuals, UiSection,
            v => v.ToString("0.00", CultureInfo.InvariantCulture) + "x");

        ShowControlHints = s.ClientToggle("ShowControlHints", true,
            "Show concise helm, weapon, and exit hints on the surface unit HUD.",
            "UNIT CONTROL HINTS",
            "Display compact control prompts on the vehicle and ship HUD.",
            SettingsTab.Hud, UiSection);

        SwitchTransitionAnimation = s.ClientToggle("SwitchTransitionAnimation", true,
            "Play a seamless overhead zoom-out, glide, and drop-in camera animation when switching units.",
            "UNIT SWITCH ANIMATION",
            "Smooth stepped aerial transition when possessing or switching between units.",
            SettingsTab.Visuals, UiSection);

        SwitchTransitionSpeed = s.ClientLevel("SwitchTransitionSpeed", 1.0f,
            "Speed multiplier for the aerial unit-switch camera transition (0.5 to 2.5).",
            0.5f, 2.5f, 0.1f,
            "SWITCH ANIMATION SPEED",
            "Controls how fast the overhead unit-switch camera animation completes.",
            SettingsTab.Visuals, UiSection,
            v => v.ToString("0.0", CultureInfo.InvariantCulture) + "x");

        // Keybinds (conflict-free defaults; vanilla Rewired controls are reused automatically)
        PossessSelectedKey = s.Key("PossessSelectedKey", KeyCode.F5,
            "Take or release control of the currently selected friendly unit on the map or camera.",
            "UNIT CONTROL TOGGLE",
            "Take control of the selected friendly unit, or release control if already active.",
            onPrompt: false);

        ReleaseControlKey = s.Key("ReleaseControlKey", KeyCode.Backspace,
            "Release control of the current unit and return to your aircraft or tactical map.",
            "UNIT CONTROL RELEASE",
            "Exit direct unit control and hand the unit back to AI.",
            onPrompt: false);

        ToggleDeployKey = s.Key("ToggleDeployKey", KeyCode.K,
            "Deploy or stow vehicle outriggers/masts, or deploy assault-carrier cargo. Also responds to vanilla Gear.",
            "UNIT DEPLOY / CARGO",
            "Toggle deployable masts/outriggers or deploy assault-carrier cargo (vanilla Gear also works).",
            onPrompt: false);

        ToggleRadarKey = s.Key("ToggleRadarKey", KeyCode.J,
            "Toggle onboard or linked radar emissions (EMCON). Also responds to vanilla Radar.",
            "UNIT RADAR EMCON",
            "Toggle radar emissions on radar vehicles, SAMs, and ships (vanilla Radar also works).",
            onPrompt: false);

        // Renamed from ToggleFireControlMapKey, whose B was the game's brake, so saved files take the new default.
        ToggleFireControlMapKey = s.Key("FireControlMapKey", KeyCode.I,
            "Toggle map-linked Fire Control targeting mode for artillery, MLRS, SAMs, and naval guns.",
            "UNIT FIRE CONTROL MAP",
            "Open or close map-linked indirect fire and missile targeting.",
            onPrompt: false);

        CycleViewKey = s.Key("CycleViewKey", KeyCode.H,
            "Cycle surface unit camera stations (External / Cockpit / Gunner / Bridge / Flight Deck). Also responds to vanilla Switch View. The unit menu opens on the cockpit radial key (Autopilot > AceRadialKey).",
            "UNIT CYCLE CAMERA",
            "Cycle camera viewpoints on ground vehicles and ships (vanilla Switch View also works).",
            onPrompt: false);

        BinocularsKey = s.Key("BinocularsKey", KeyCode.Z,
            "Hold for zoomed commander binoculars in external view.",
            "UNIT BINOCULARS",
            "Hold in external camera to zoom commander binoculars.",
            onPrompt: false);

        OnFootUseKey = s.Key("OnFootUseKey", KeyCode.E,
            "On foot: board the vehicle, ship or emplacement you are facing.",
            "ON FOOT USE",
            "Board the vehicle, ship or emplacement you are facing while on foot.",
            onPrompt: false);
    }

    public void Release()
    {
        if (ReferenceEquals(Instance, this)) Instance = null;
    }
}
