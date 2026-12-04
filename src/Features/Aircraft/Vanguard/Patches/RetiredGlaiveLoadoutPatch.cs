using System;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Vanguard.Runtime;
using HarmonyLib;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch]
    internal static class RetiredGlaiveLoadoutPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(WeaponManager), "SpawnWeapons");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(WeaponManager __instance, Aircraft ___aircraft)
        {
            try { GlaiveRoster.Sanitize(___aircraft, __instance); }
            catch (Exception error) { PatchGuard.Report("Vanguard.RetiredGlaiveLoadout", error); }
        }
    }
}
