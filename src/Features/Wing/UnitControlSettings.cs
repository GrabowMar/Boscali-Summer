using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ui;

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
            MfdStrings.Options.UnitControlEnabled,
            MfdStrings.Options.UnitControlEnabledTip,
            HostSettingsPage.Settings, tableSection: UiSection);

        AllowGroundVehicles = s.HostToggle(2, "AllowGroundVehicles", true,
            "Allow players to drive and fire friendly ground vehicles (tanks, IFVs, SPAAGs, SAMs, artillery, radar trucks). Host authoritative.",
            MfdStrings.Options.UnitControlAllowGroundVehicles,
            MfdStrings.Options.UnitControlAllowGroundVehiclesTip,
            HostSettingsPage.Settings, tableSection: UiSection);

        AllowNavalShips = s.HostToggle(3, "AllowNavalShips", true,
            "Allow players to helm and fight friendly naval ships and carriers. Host authoritative.",
            MfdStrings.Options.UnitControlAllowNavalShips,
            MfdStrings.Options.UnitControlAllowNavalShipsTip,
            HostSettingsPage.Settings, tableSection: UiSection);

        AllowStaticEmplacements = s.HostToggle(4, "AllowStaticEmplacements", true,
            "Allow players to man friendly static emplacements, SAM trailers, and armed structures. Host authoritative.",
            MfdStrings.Options.UnitControlAllowStaticEmplacements,
            MfdStrings.Options.UnitControlAllowStaticEmplacementsTip,
            HostSettingsPage.Settings, tableSection: UiSection);

        AllowFriendlyAircraftAndDrones = s.HostToggle(5, "AllowFriendlyAircraftAndDrones", true,
            "Allow players to take control of friendly AI aircraft and drones from the tactical map. Host authoritative.",
            MfdStrings.Options.UnitControlAllowFriendlyAircraftAndDrones,
            MfdStrings.Options.UnitControlAllowFriendlyAircraftAndDronesTip,
            HostSettingsPage.Settings, tableSection: UiSection);

        AutonomousPointDefense = s.HostToggle(6, "AutonomousPointDefense", true,
            "Keep unselected CIWS and laser point-defense turrets engaging incoming missiles autonomously while possessing a surface unit.",
            MfdStrings.Options.UnitControlAutonomousPointDefense,
            MfdStrings.Options.UnitControlAutonomousPointDefenseTip,
            HostSettingsPage.Settings, tableSection: UiSection);

        // Client UX settings
        HoldOwnAircraftOnPossess = s.ClientToggle("HoldOwnAircraftOnPossess", true,
            "Hold your own aircraft in a steady orbit (or hover for helicopters) while controlling a ground or naval unit.",
            MfdStrings.Options.UnitControlHoldOwnAircraftOnPossess,
            MfdStrings.Options.UnitControlHoldOwnAircraftOnPossessTip,
            SettingsTab.Hud, UiSection);

        UnselectedTurretMode = s.ClientChoice("UnselectedTurretMode", UnselectedTurretAiMode.Defense,
            "Default AI stance for unselected weapon stations on ships and multi-turret units: Defense (0), Engage (1), or Hold (2).",
            MfdStrings.Options.UnitControlUnselectedTurretMode,
            MfdStrings.Options.UnitControlUnselectedTurretModeTip,
            MfdStrings.Options.UnitControlUnselectedTurretModeNames,
            SettingsTab.Hud, UiSection);

        BallisticLeadAssist = s.ClientToggle("BallisticLeadAssist", true,
            "Compute ballistic shell drop and moving-target lead solutions on possessed turrets.",
            MfdStrings.Options.UnitControlBallisticLeadAssist,
            MfdStrings.Options.UnitControlBallisticLeadAssistTip,
            SettingsTab.Hud, UiSection);

        ShipStickyTelegraph = s.ClientToggle("ShipStickyTelegraph", true,
            "Step naval throttle through nautical telegraph detents with a 0% All-Stop detent pause.",
            MfdStrings.Options.UnitControlShipStickyTelegraph,
            MfdStrings.Options.UnitControlShipStickyTelegraphTip,
            SettingsTab.Hud, UiSection);

        ShipHeadingHold = s.ClientToggle("ShipHeadingHold", true,
            "Hold the current naval course with automatic rudder damping once manual steering settles.",
            MfdStrings.Options.UnitControlShipHeadingHold,
            MfdStrings.Options.UnitControlShipHeadingHoldTip,
            SettingsTab.Hud, UiSection);

        DimOccludedGroundMarkers = s.ClientToggle("DimOccludedGroundMarkers", true,
            "Dim terrain-occluded ground unit HUD markers while keeping aircraft and missiles crisp.",
            MfdStrings.Options.UnitControlDimOccludedGroundMarkers,
            MfdStrings.Options.UnitControlDimOccludedGroundMarkersTip,
            SettingsTab.Hud, UiSection);

        CameraSensitivity = s.ClientLevel("CameraSensitivity", 1.0f,
            "Look and optic sensitivity multiplier while controlling surface units (0.25 to 3.0).",
            0.25f, 3.0f, 0.05f,
            MfdStrings.Options.UnitControlCameraSensitivity,
            MfdStrings.Options.UnitControlCameraSensitivityTip,
            SettingsTab.Visuals, UiSection,
            v => v.ToString("0.00", CultureInfo.InvariantCulture) + "x");

        ShowControlHints = s.ClientToggle("ShowControlHints", true,
            "Show concise helm, weapon, and exit hints on the surface unit HUD.",
            MfdStrings.Options.UnitControlShowControlHints,
            MfdStrings.Options.UnitControlShowControlHintsTip,
            SettingsTab.Hud, UiSection);

        SwitchTransitionAnimation = s.ClientToggle("SwitchTransitionAnimation", true,
            "Play a seamless overhead zoom-out, glide, and drop-in camera animation when switching units.",
            MfdStrings.Options.UnitControlSwitchTransitionAnimation,
            MfdStrings.Options.UnitControlSwitchTransitionAnimationTip,
            SettingsTab.Visuals, UiSection);

        SwitchTransitionSpeed = s.ClientLevel("SwitchTransitionSpeed", 1.0f,
            "Speed multiplier for the aerial unit-switch camera transition (0.5 to 2.5).",
            0.5f, 2.5f, 0.1f,
            MfdStrings.Options.UnitControlSwitchTransitionSpeed,
            MfdStrings.Options.UnitControlSwitchTransitionSpeedTip,
            SettingsTab.Visuals, UiSection,
            v => v.ToString("0.0", CultureInfo.InvariantCulture) + "x");

        // Keybinds (conflict-free defaults; vanilla Rewired controls are reused automatically)
        PossessSelectedKey = s.Key("PossessSelectedKey", KeyCode.F5,
            "Take or release control of the currently selected friendly unit on the map or camera.",
            MfdStrings.Options.UnitControlPossessSelectedKey,
            MfdStrings.Options.UnitControlPossessSelectedKeyTip,
            onPrompt: false);

        ReleaseControlKey = s.Key("ReleaseControlKey", KeyCode.Backspace,
            "Release control of the current unit and return to your aircraft or tactical map.",
            MfdStrings.Options.UnitControlReleaseControlKey,
            MfdStrings.Options.UnitControlReleaseControlKeyTip,
            onPrompt: false);

        ToggleDeployKey = s.Key("ToggleDeployKey", KeyCode.K,
            "Deploy or stow vehicle outriggers/masts, deploy assault-carrier cargo, or dive and surface a submarine. Also responds to vanilla Gear.",
            MfdStrings.Options.UnitControlToggleDeployKey,
            MfdStrings.Options.UnitControlToggleDeployKeyTip,
            onPrompt: false);

        ToggleRadarKey = s.Key("ToggleRadarKey", KeyCode.J,
            "Toggle onboard or linked radar emissions (EMCON). Also responds to vanilla Radar.",
            MfdStrings.Options.UnitControlToggleRadarKey,
            MfdStrings.Options.UnitControlToggleRadarKeyTip,
            onPrompt: false);

        // Renamed from ToggleFireControlMapKey, whose B was the game's brake, so saved files take the new default.
        ToggleFireControlMapKey = s.Key("FireControlMapKey", KeyCode.I,
            "Toggle map-linked Fire Control targeting mode for artillery, MLRS, SAMs, and naval guns.",
            MfdStrings.Options.UnitControlFireControlMapKey,
            MfdStrings.Options.UnitControlFireControlMapKeyTip,
            onPrompt: false);

        CycleViewKey = s.Key("CycleViewKey", KeyCode.H,
            "Cycle surface unit camera stations (External / Cockpit / Gunner / Bridge / Flight Deck). Also responds to vanilla Switch View. The unit menu opens on the cockpit radial key (Autopilot > AceRadialKey).",
            MfdStrings.Options.UnitControlCycleViewKey,
            MfdStrings.Options.UnitControlCycleViewKeyTip,
            onPrompt: false);

        BinocularsKey = s.Key("BinocularsKey", KeyCode.Z,
            "Hold for zoomed commander binoculars in external view.",
            MfdStrings.Options.UnitControlBinocularsKey,
            MfdStrings.Options.UnitControlBinocularsKeyTip,
            onPrompt: false);

        OnFootUseKey = s.Key("OnFootUseKey", KeyCode.E,
            "On foot: board the vehicle, ship or emplacement you are facing.",
            MfdStrings.Options.UnitControlOnFootUseKey,
            MfdStrings.Options.UnitControlOnFootUseKeyTip,
            onPrompt: false);
    }

    public void Release()
    {
        if (ReferenceEquals(Instance, this)) Instance = null;
    }
}
