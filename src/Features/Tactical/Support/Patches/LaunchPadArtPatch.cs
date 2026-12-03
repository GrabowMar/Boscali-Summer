using System;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Patches
{
    [HarmonyPatch]
    internal static class LaunchPadArtPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Building), "OnStartClient");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Building __instance)
        {
            try { LaunchPadArt.Attach(__instance); }
            catch (Exception e) { PatchGuard.Report("Support.LaunchPadArt", e); }
        }
    }
}
