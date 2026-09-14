using HarmonyLib;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.HighCommand.Runtime;

namespace BoscaliSummer.Features.HighCommand.Patches
{
    [HarmonyPatch(typeof(Unit), nameof(Unit.RecordDamage))]
    internal static class HighCommandDamagePatch
    {
        private static void Postfix(Unit __instance, PersistentID lastDamagedBy)
        {
            if (GameAccess.IsServer() && HighCommandManager.Active != null) HighCommandManager.Active.RecordDamage(__instance, lastDamagedBy);
        }
    }
}
