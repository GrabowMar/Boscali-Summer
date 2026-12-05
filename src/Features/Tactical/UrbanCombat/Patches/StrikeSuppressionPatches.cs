using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.UrbanCombat.Runtime;
using BoscaliSummer.Features.UrbanCombat.Visuals.Warzone;

namespace BoscaliSummer.Features.UrbanCombat.Patches
{
    [HarmonyPatch]
    internal static class StrikeSuppressionBlastPatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(DamageEffects), nameof(DamageEffects.BlastFrag));

        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(float blastYield, Vector3 blastPosition, PersistentID dealerID)
        {
            if (!GameAccess.IsServer() || !ZoneGarrisonManager.SuppressionActive) return;
            try
            {
                UnitRegistry.TryGetUnit(dealerID, out Unit dealer);
                StrikeSuppression.OnBlast(blastPosition, blastYield, dealer);
            }
            catch (Exception e)
            {
                PatchGuard.Report("UrbanCombat.StrikeSuppression", e);
            }
        }
    }

    [HarmonyPatch]
    internal static class PinnedNestGunPatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(Gun), nameof(Gun.Fire));

        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(Unit firingUnit)
        {
            if (!StrikeSuppression.Any) return true;
            try
            {
                return !(GameAccess.IsServer() &&
                    ZoneGarrisonManager.SuppressionActive &&
                    StrikeSuppression.IsPinned(firingUnit));
            }
            catch (Exception e)
            {
                PatchGuard.Report("UrbanCombat.PinnedNestGun", e);
                return true;
            }
        }
    }

    [HarmonyPatch]
    internal static class WarzoneBlastPatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(BlastManager), nameof(BlastManager.AddBlast));

        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(GlobalPosition position, float radius, float ___radiusMultiplier)
        {
            if (Application.isBatchMode || GameManager.IsHeadless) return;
            try
            {
                UrbanBattleDirector director = UrbanBattleDirector.Live;
                if (director != null)
                    director.OnBlast(position, radius * ___radiusMultiplier);
            }
            catch (Exception e)
            {
                PatchGuard.Report("UrbanCombat.WarzoneBlast", e);
            }
        }
    }
}
