using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Patches
{
    internal static class ShotFeed
    {
        public static readonly ShotLedger Ledger = new ShotLedger();

        internal static bool IsOwn(Missile missile)
        {
            Aircraft own = SceneSingleton<CombatHUD>.i != null ? SceneSingleton<CombatHUD>.i.aircraft : null;
            return own != null && missile != null && missile.owner == own;
        }
    }

    [HarmonyPatch]
    internal static class ShotDetonatePatch
    {
        private static MethodBase TargetMethod()
        {
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(Missile)))
                if (method.Name.StartsWith("UserCode_RpcDetonate_", StringComparison.Ordinal)) return method;
            return null;
        }

        private static void Postfix(Missile __instance, bool hitArmor, bool useUnit)
        {
            try
            {
                if (!ShotFeed.IsOwn(__instance)) return;
                GlobalPosition at = __instance.transform.position.ToGlobalPosition();
                ShotFeed.Ledger.Detonate(__instance.GetInstanceID(), ShotRules.Hit(hitArmor, useUnit), Time.unscaledTime, at.x, at.y, at.z);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Hud.ShotDetonate", e);
            }
        }
    }
}
