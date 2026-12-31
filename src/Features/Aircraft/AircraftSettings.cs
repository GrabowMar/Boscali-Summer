using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Airframes;

internal sealed class MegaplaneSettings
{
    public ConfigEntry<KeyboardShortcut> DropFighterKey { get; }
    public ConfigEntry<KeyboardShortcut> RecallFighterKey { get; }
    public ConfigEntry<int> DefaultPreset { get; }
    public ConfigEntry<int> FighterKit { get; }
    public ConfigEntry<bool> CycleTargetsOnFire { get; }
    public ConfigEntry<KeyCode> BridgeViewKey { get; }

    public MegaplaneSettings(SettingsSection section)
    {
        DropFighterKey = section.Shortcut("DropFighterKey", new KeyboardShortcut(KeyCode.Insert),
            "While flying the KY-44, open the belly bay, swing the next fighter down on its trapeze and release it as a live AI aircraft on your side.");
        RecallFighterKey = section.Shortcut("RecallFighterKey", new KeyboardShortcut(KeyCode.Delete),
            "While flying the KY-44, recall the released bay fighters. The bay opens and lowers its empty trapezes. The carrier's datalink flies each fighter to a gate behind and below the bay, then up onto the hook, an automated capture in the style of FICON and DARPA Gremlins. Hold course and speed while they dock.");
        DefaultPreset = section.Entry("DefaultPreset", 0,
            "Last selected KY-44 Groza role preset (0 = Cargo Groza, 1 = Carrier Groza, 2 = Destroyer Groza, 3 = AWACS Groza).");
        FighterKit = section.Entry("FighterKit", 0,
            "Sortie armament preference for KY-44 Carrier parasite fighters (0 = Standard, 1 = CAP / Air-to-Air, 2 = Strike / Air-to-Ground).");
        CycleTargetsOnFire = section.Entry("CycleTargetsOnFire", false,
            "Cycle to the next selected target after firing weapons. Can also be toggled from the radial menu.");
        BridgeViewKey = section.Key(
            "BridgeViewKey", KeyCode.V,
            "In the KY-44 Groza's cockpit view, a tap moves you to the next place aboard: pilot, commander, deck control, belly gun camera, ramp camera. If the quick map has the same key, hold it for the map.",
            MfdStrings.Options.AircraftBridgeViewKey,
            MfdStrings.Options.AircraftBridgeViewKeyTip,
            onPrompt: false);
    }

    internal static MegaplaneSettings Current;
}

/// <summary>
/// Key bindings and raw joystick axes for flying a linked drone by hand: pitch, roll, yaw, throttle, fire, change weapon,
/// camera view, next target and return to your aircraft.
/// </summary>
internal sealed class DroneControlSettings
{
    public ConfigEntry<KeyCode> PitchUp { get; }
    public ConfigEntry<KeyCode> PitchDown { get; }
    public ConfigEntry<KeyCode> RollLeft { get; }
    public ConfigEntry<KeyCode> RollRight { get; }
    public ConfigEntry<KeyCode> YawLeft { get; }
    public ConfigEntry<KeyCode> YawRight { get; }
    public ConfigEntry<KeyCode> ThrottleUp { get; }
    public ConfigEntry<KeyCode> ThrottleDown { get; }
    public ConfigEntry<KeyCode> Fire { get; }
    public ConfigEntry<KeyCode> CycleWeapon { get; }
    public ConfigEntry<KeyCode> View { get; }
    public ConfigEntry<KeyCode> Release { get; }
    public ConfigEntry<KeyCode> Orbit { get; }
    public ConfigEntry<KeyCode> Center { get; }
    public ConfigEntry<string> JoystickDevice { get; }
    public ConfigEntry<int> JoystickPitch { get; }
    public ConfigEntry<int> JoystickRoll { get; }
    public ConfigEntry<int> JoystickYaw { get; }
    public ConfigEntry<int> JoystickThrottle { get; }
    public ConfigEntry<int> JoystickFire { get; }
    public ConfigEntry<KeyCode> NextTarget { get; }

    internal DroneControlSettings(SettingsSection section)
    {
        PitchUp = Key(section, "PitchUp", KeyCode.S, "Pitch the drone nose up.", "PITCH UP");
        PitchDown = Key(section, "PitchDown", KeyCode.W, "Pitch the drone nose down.", "PITCH DOWN");
        RollLeft = Key(section, "RollLeft", KeyCode.A, "Bank the drone left.", "ROLL LEFT");
        RollRight = Key(section, "RollRight", KeyCode.D, "Bank the drone right.", "ROLL RIGHT");
        YawLeft = Key(section, "YawLeft", KeyCode.Q, "Yaw the drone left.", "YAW LEFT");
        YawRight = Key(section, "YawRight", KeyCode.E, "Yaw the drone right.", "YAW RIGHT");
        ThrottleUp = Key(section, "ThrottleUp", KeyCode.LeftShift, "Increase the drone's throttle while held.", "THROTTLE UP");
        ThrottleDown = Key(section, "ThrottleDown", KeyCode.LeftControl, "Decrease the drone's throttle while held.", "THROTTLE DOWN");
        Fire = Key(section, "Fire", KeyCode.Mouse0, "Fire the drone's selected weapon.", "FIRE");
        CycleWeapon = Key(section, "CycleWeapon", KeyCode.X, "Switch the selected drone weapon.", "CYCLE WEAPON");
        View = Key(section, "View", KeyCode.End, "Switch between the drone's forward and chase views.", "SWITCH VIEW");
        Release = Key(section, "Release", KeyCode.Backspace, "Return to your aircraft and release the drone to its autopilot.", "RETURN");
        Orbit = Key(section, "MouseControl", KeyCode.Mouse1, "Hold to steer the drone with the mouse in forward view or orbit in chase view.", "MOUSE CONTROL");
        Center = Key(section, "CenterView", KeyCode.Home, "Center the drone's chase camera and reset its zoom.", "CENTER VIEW");
        NextTarget = Key(section, "NextTarget", KeyCode.T, "Step the drone's guided weapon to the next target. Past the last one it returns to automatic.", "NEXT TARGET");
        JoystickDevice = section.Entry("JoystickDevice", "",
            "Optional raw joystick override. Use its exact device name from the game's controls menu. Leave empty to use the game's mapped controller actions.");
        JoystickPitch = section.Entry("JoystickPitch", 0, "Drone pitch axis by one-based device axis number. Use a negative number to invert it or 0 to disable it.");
        JoystickRoll = section.Entry("JoystickRoll", 0, "Drone roll axis by one-based device axis number. Use a negative number to invert it or 0 to disable it.");
        JoystickYaw = section.Entry("JoystickYaw", 0, "Drone yaw axis by one-based device axis number. Use a negative number to invert it or 0 to disable it.");
        JoystickThrottle = section.Entry("JoystickThrottle", 0, "Absolute drone throttle by one-based device axis number. Move the axis to take over. Use a negative number to invert it or 0 to disable it.");
        JoystickFire = section.Entry("JoystickFire", 0, "Drone trigger by one-based device button number. Use 0 to disable it.");
    }

    private static ConfigEntry<KeyCode> Key(SettingsSection section, string key, KeyCode defaultValue, string description, string label) =>
        section.Key(key, defaultValue, description, "DRONE " + label, description, onPrompt: false);
}

internal sealed class Hx42Settings
{
    public ConfigEntry<KeyCode> HerbstOverrideKey { get; }
    public ConfigEntry<bool> AutoHerbstAssist { get; }
    public ConfigEntry<bool> CoffinHudOverlay { get; }

    public Hx42Settings(SettingsSection section)
    {
        HerbstOverrideKey = section.Key(
            "HerbstOverrideKey", KeyCode.LeftAlt,
            "Hold in flight while piloting the HX-42 Lingfeng to unlock 70 deg post-stall Herbst maneuvering.",
            MfdStrings.Options.AircraftHerbstOverrideKey,
            MfdStrings.Options.AircraftHerbstOverrideKeyTip,
            onPrompt: false);
        AutoHerbstAssist = section.ClientToggle(
            "AutoHerbstAssist", true,
            "Automatically engage HX-42 post-stall Herbst authority when holding full aft stick past 26 deg AoA below 475 kt.",
            MfdStrings.Options.AircraftAutoHerbstAssist,
            MfdStrings.Options.AircraftAutoHerbstAssistTip,
            SettingsTab.Panels);
        CoffinHudOverlay = section.ClientToggle(
            "CoffinHudOverlay", true,
            "Display the HX-42 360 deg COFFIN synthetic-vision EODAS threat rim, telemetry bar, and EW jamming alerts in cockpit view.",
            MfdStrings.Options.AircraftCoffinHudOverlay,
            MfdStrings.Options.AircraftCoffinHudOverlayTip,
            SettingsTab.Panels);
    }

    internal static Hx42Settings Current;
}

internal sealed class Fs83Settings
{
    public ConfigEntry<KeyCode> DroneKey { get; }

    public Fs83Settings(SettingsSection section) =>
        DroneKey = section.Key(
            "DroneKey", KeyCode.B,
            "Hold for half a second while piloting the FS-83 Starling: the drones aboard leave, or those away come home, or those coming home are waved off.",
            MfdStrings.Options.AircraftDroneKey,
            MfdStrings.Options.AircraftDroneKeyTip,
            onPrompt: false);

    internal static Fs83Settings Current;
}

internal sealed class Ch56Settings
{
    public ConfigEntry<int> DefaultPod { get; }
    public ConfigEntry<KeyCode> KneelKey { get; }
    public ConfigEntry<KeyCode> CraneViewKey { get; }
    public ConfigEntry<KeyCode> PodActionKey { get; }

    public Ch56Settings(SettingsSection section)
    {
        DefaultPod = section.Entry("DefaultPod", 0,
            "Last selected CH-56 Condor modular spine pod (0 = Bare Crane, 1 = Cargo Hold, 2 = Assault/CSAR, 3 = Mobile FARP, 4 = Heavy Gunship, 5 = EW/Drone Hive).");
        KneelKey = section.Key(
            "KneelKey", KeyCode.K,
            "Toggle hydraulic kneeling (-0.85 m) on the CH-56 Condor while parked below 5 kt.",
            MfdStrings.Options.AircraftKneelKey,
            MfdStrings.Options.AircraftKneelKeyTip,
            onPrompt: false);
        CraneViewKey = section.Key(
            "CraneViewKey", KeyCode.V,
            "Switch between the CH-56 Condor forward flight deck and the 180 deg aft-facing crane-operator glasshouse.",
            MfdStrings.Options.AircraftCraneViewKey,
            MfdStrings.Options.AircraftCraneViewKeyTip,
            onPrompt: false);
        PodActionKey = section.Key(
            "PodActionKey", KeyCode.B,
            "Operate the active CH-56 Condor mission pod (Cargo ramp / Assault fast-rope doors / EW 360 deg radome & UAV tube launch).",
            MfdStrings.Options.AircraftPodActionKey,
            MfdStrings.Options.AircraftPodActionKeyTip,
            onPrompt: false);
    }

    internal static Ch56Settings Current;
}
