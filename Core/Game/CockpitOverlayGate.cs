using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    internal static class CockpitOverlayGate
    {
        public static bool Open() => !ForeignMods.HudOverlaysYielded && NotSuppressed() && HudUp();

        public static bool NotSuppressed() =>
            !Application.isBatchMode && !DynamicMap.mapMaximized && !GameplayUI.GameIsPaused && !PlayerSettings.cinematicMode;

        private static bool HudUp()
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            return hud != null && hud.iconLayer != null && hud.iconLayer.gameObject.activeInHierarchy;
        }
    }
}
