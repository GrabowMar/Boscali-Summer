using BoscaliSummer.Modules.HighCommand.Runtime;
using BoscaliSummer.Core.Game;
using HarmonyLib;

namespace BoscaliSummer.Modules.HighCommand.Patches
{
    [HarmonyPatch(typeof(Unit), nameof(Unit.RecordDamage))]
    internal static class HighCommandDamagePatch
    {
        private static void Postfix(Unit __instance, PersistentID lastDamagedBy)
        {
            if (GameAccess.IsServer()) HighCommandManager.Active?.RecordDamage(__instance, lastDamagedBy);
        }
    }
}
