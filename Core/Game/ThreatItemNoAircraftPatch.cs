using HarmonyLib;

namespace BoscaliSummer.Core.Game
{
    [HarmonyPatch(typeof(ThreatItem), nameof(ThreatItem.FoundIcon))]
    internal static class ThreatItemNoAircraftPatch
    {
        private static bool Prefix(ref bool __result)
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud != null && hud.aircraft != null) return true;
            __result = false;
            return false;
        }
    }
}
