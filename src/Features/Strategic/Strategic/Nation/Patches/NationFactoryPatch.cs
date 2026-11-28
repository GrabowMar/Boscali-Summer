using HarmonyLib;
using BoscaliSummer.Features.Strategic.Nation.Runtime;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Strategic.Nation.Patches
{
    [HarmonyPatch(typeof(Factory), "ProduceUnit")]
    internal static class NationFactoryPatch
    {
        private static bool Prefix(Factory __instance) => !NationService.Manages(__instance);
    }

    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.AddConvoy))]
    internal static class NationConvoyDrawPatch
    {
        private static void Prefix(FactionHQ __instance, Faction.ConvoyGroup convoy) => NationService.Draw(__instance, convoy);
    }

    [HarmonyPatch]
    internal static class NationConvoyGatePatch
    {
        private static System.Reflection.MethodBase TargetMethod() => NativeRpc.Find(typeof(NuclearOption.Networking.Player), "UserCode_CmdPurchaseConvoy");

        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(NuclearOption.Networking.Player __instance, int convoyIndex)
        {
            FactionHQ hq = __instance != null ? __instance.HQ : null;
            if (hq == null || hq.faction == null || !hq.faction.TryGetConvoyGroup(convoyIndex, out Faction.ConvoyGroup group)) return true;
            if (NationService.Covers(hq, group)) return true;
            NationService.Refuse(__instance, BoscaliSummer.Core.Contracts.NationOutcome.NotProduced);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class NationKillPatch
    {
        private static System.Reflection.MethodBase TargetMethod() => BoscaliSummer.Core.Game.NativeRpc.KillMessage();

        private static void Prefix(PersistentID killerID, PersistentID killedID) => NationService.NoteKill(killerID, killedID);
    }
}
