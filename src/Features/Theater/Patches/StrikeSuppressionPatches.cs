using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Patches;

[HarmonyPatch]
internal static class StrikeSuppressionBlastPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.DamageEffectsBlastFrag;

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

/// <summary>
/// Stops a gun from firing on the host while its rooftop nest is pinned by nearby bombs or cannon fire; a prefix on the
/// game's gun fire method.
/// </summary>
[HarmonyPatch]
internal static class PinnedNestGunPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.GunFire;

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
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BlastManagerAddBlast;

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
