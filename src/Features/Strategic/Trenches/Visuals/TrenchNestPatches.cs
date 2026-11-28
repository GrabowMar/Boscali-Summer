using System.Reflection;
using HarmonyLib;

namespace BoscaliSummer.Features.Trenches.Visuals
{
    [HarmonyPatch]
    internal static class TrenchNestClientPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Building), "OnStartClient");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Building __instance) => TrenchNestVisual.Strip(__instance);
    }

    [HarmonyPatch]
    internal static class TrenchNestServerPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Building), "OnStartServer");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Building __instance) => TrenchNestVisual.Strip(__instance);
    }
}
