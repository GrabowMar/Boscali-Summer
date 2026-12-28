using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    /// <summary>
    /// Plugin ids of other mods (NoAtmoFX, Kelly's FX, UIPlus, Expansion 2082) and the flags saying which of our effects, such
    /// as sky, rain or HUD, stand back for them.
    /// </summary>
    internal static class ForeignMods
    {
        public const string NoAtmoFx = "paul.no.clouds";
        public const string KellyUnified = "aaron.boscali.weather-unified";
        public const string KellyKrop = "aaron.boscali.krop-unified";
        public const string KellyAirfield = "aaron.boscali.airfield-lighting";
        public const string KellyMissileBoom = "aaron.boscali.missile-unified";
        public const string KellyControls = "aaron.boscali.control-unified";
        public const string ShaderNightVision = "byt0rpilot.ShaderNightVision";

        public const string Expansion2082 = "Blueprinter.shippack1";

        public const string UiPlus = "UIPlus";

        public static bool SkyYielded;

        public static bool RainYielded;

        public static bool WorldFxYielded;

        public static bool MuffleYielded;
        public static bool AirfieldYielded;
        public static bool MissileBoomYielded;
        public static bool NvgYielded;

        public static bool HudYielded;

        public static bool HudOverlaysYielded;

        public static void ClearYields() =>
            SkyYielded = RainYielded = WorldFxYielded = MuffleYielded = AirfieldYielded = MissileBoomYielded = NvgYielded = HudYielded = HudOverlaysYielded = false;

        public static BaseUnityPlugin Find(string guid) =>
            Chainloader.PluginInfos.TryGetValue(guid, out PluginInfo info) ? info.Instance : null;

        public static bool KeyDown(KeyCode key) =>
            key != KeyCode.None && Input.GetKeyDown(key) &&
            !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
            !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt);
    }
}
