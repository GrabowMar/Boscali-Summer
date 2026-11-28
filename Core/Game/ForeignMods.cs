using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    internal static class ForeignMods
    {
        public const string NoAtmoFx = "paul.no.clouds";
        public const string KellyKrop = "aaron.boscali.krop-unified";
        public const string KellyAirfield = "aaron.boscali.airfield-lighting";
        public const string KellyMissileBoom = "aaron.boscali.missile-unified";
        public const string KellyControls = "aaron.boscali.control-unified";

        public const string Expansion2082 = "Blueprinter.shippack1";

        public const string UiPlus = "UIPlus";

        public static bool SkyYielded;

        public static bool RainYielded;

        public static bool FrostYielded;

        public static bool WorldFxYielded;

        public static bool MuffleYielded;
        public static bool AirfieldYielded;
        public static bool MissileBoomYielded;

        public static bool HudYielded;

        public static bool HudOverlaysYielded;

        public static void ClearYields() =>
            SkyYielded = RainYielded = FrostYielded = WorldFxYielded = MuffleYielded = AirfieldYielded = MissileBoomYielded = HudYielded = HudOverlaysYielded = false;

        public static BaseUnityPlugin Find(string guid) =>
            Chainloader.PluginInfos.TryGetValue(guid, out PluginInfo info) ? info.Instance : null;

        public static bool KeyDown(KeyCode key) =>
            key != KeyCode.None && Input.GetKeyDown(key) &&
            !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
            !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt);
    }
}
