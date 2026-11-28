using BepInEx.Configuration;

namespace BoscaliSummer.Features.CockpitControls.Configuration
{
    internal sealed class CockpitControlsSettings
    {
        public ConfigEntry<UnityEngine.KeyCode> AceRadialKey { get; }
        public ConfigEntry<bool> OnRadialBinding { get; }
        public ConfigEntry<UnityEngine.KeyCode> ChaffKey { get; }
        public ConfigEntry<bool> CinematicCamera { get; }

        public CockpitControlsSettings(ConfigFile config)
        {
            OnRadialBinding = config.Bind("Autopilot", "InteractionMenuOnRadialBinding", false,
                "Off (default): the game's Radial Menu binding opens the game's own wheel, and the interaction menu opens only on AceRadialKey. " +
                "On: the interaction menu takes that binding (HOTAS or gamepad button) and the native wheel stays closed; other mods that add " +
                "entries to the native wheel are then out of reach.");

            AceRadialKey = config.Bind("Autopilot", "AceRadialKey", UnityEngine.KeyCode.C,
                "Keyboard key that opens the interaction menu at once (default C; None closes this way in). " +
                "Also set from SET > THIS PILOT > COCKPIT > KEYS or the mission prompt's CONTROLS card. " +
                "Tap it to keep the menu open for clicks, or hold it, point at a row and release.");
            ChaffKey = config.Bind("Autopilot", "ChaffKey", UnityEngine.KeyCode.None,
                "Keyboard key that pops one chaff salvo (default None: use the countermeasure button or the interaction menu).");
            CinematicCamera = config.Bind("Autopilot", "CinematicCamera", true,
                "On (default): Switch View goes cockpit, external, cinematic. Off: the cinematic camera is skipped and external goes straight back to the cockpit. " +
                "Also switched from the interaction menu (VIEW > CINEMATIC CAMERA).");
        }
    }
}
