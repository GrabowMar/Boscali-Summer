using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Scenario.Patches
{
    // A story script's `luck N`: the host decides whether a missile about to go off on the pilot misses instead.
    [HarmonyPatch]
    internal static class MissileLuckPatch
    {
        // True = this detonation does not happen.
        internal static Func<Missile, bool> Spare;

        private static bool Prepare() => TargetMethod() != null;

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Missile), "Detonate", new[] { typeof(Vector3), typeof(bool), typeof(bool) });

        [HarmonyPrefix]
        private static bool Before(Missile __instance)
        {
            if (Spare == null) return true;
            try { return !Spare(__instance); }
            catch (Exception e)
            {
                PatchGuard.Report("MissileLuck", e);
                return true;
            }
        }
    }
}
