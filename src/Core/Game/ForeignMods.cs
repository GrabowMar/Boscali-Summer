using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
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
