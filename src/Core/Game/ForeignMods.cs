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
        public const string UiPlus = "UIPlus";

        public static bool HudYielded;

        public static bool HudOverlaysYielded;

        public static void ClearYields() =>
            HudYielded = HudOverlaysYielded = false;

        public static BaseUnityPlugin Find(string guid) =>
            Chainloader.PluginInfos.TryGetValue(guid, out PluginInfo info) ? info.Instance : null;

        public static bool KeyDown(KeyCode key) =>
            key != KeyCode.None && Input.GetKeyDown(key) &&
            !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
            !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt);
    }
}
