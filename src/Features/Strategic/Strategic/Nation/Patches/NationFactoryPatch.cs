using HarmonyLib;
using BoscaliSummer.Features.Strategic.Nation.Runtime;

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
        private static System.Reflection.MethodBase TargetMethod()
        {
            foreach (System.Reflection.MethodInfo method in AccessTools.GetDeclaredMethods(typeof(NuclearOption.Networking.Player)))
                if (method.Name.StartsWith("UserCode_CmdPurchaseConvoy", System.StringComparison.Ordinal)) return method;
            return null;
        }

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
        private static System.Reflection.MethodBase TargetMethod() => BoscaliSummer.Core.Game.KillMessageRpc.Target();

        private static void Prefix(PersistentID killerID, PersistentID killedID) => NationService.NoteKill(killerID, killedID);
    }
}
