using BepInEx.Configuration;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes;

internal sealed class MegaplaneSettings
{
    public ConfigEntry<KeyboardShortcut> DropFighterKey { get; }
    public ConfigEntry<KeyboardShortcut> RecallFighterKey { get; }

    public MegaplaneSettings(SettingsSection section, ConfigFile config)
    {
        // BayFighter and BayPayload moved into the loadout (BELLY BAY row); what a player had set becomes the bay
        // their old saved loadouts get (MegaplaneStores.UpgradeSelection).
        string fighter = TakeRetired(config, section.Name, "BayFighter", "Fighter1");
        DropFighterKey = section.Shortcut("DropFighterKey", new KeyboardShortcut(KeyCode.Insert),
            "While flying the KY-44: open the belly bay, swing the next fighter down on its trapeze and release it as a live AI aircraft of your side.");
        string payload = TakeRetired(config, section.Name, "BayPayload", "Fighters");
        RecallFighterKey = section.Shortcut("RecallFighterKey", new KeyboardShortcut(KeyCode.Delete),
            "While flying the KY-44: recall the released bay fighters. The bay opens and lowers its empty trapezes; the carrier's datalink flies each fighter to a gate behind and below the bay, then up onto the hook (an automated FICON / DARPA Gremlins style capture). Hold course and speed while they dock.");
        LegacyBay = payload == "Railgun" ? Runtime.MegaplaneOutfit.Trident : fighter;
    }

    internal static MegaplaneSettings Current;
    // The bay outfit kind (fighter unit key or Trident) from the retired settings.
    internal static string LegacyBay = "Fighter1";

    private static T TakeRetired<T>(ConfigFile config, string section, string key, T defaultValue)
    {
        if (config == null) return defaultValue;
        T value = config.Bind(section, key, defaultValue).Value;
        config.Remove(new ConfigDefinition(section, key));
        return value;
    }
}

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
    public ConfigEntry<KeyCode> GunView { get; }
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
        GunView = Key(section, "GunView", KeyCode.G, "Hold to sight along a drone's port cannon in forward view.", "GUN VIEW");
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
