using System;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Patches;

[HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.LaunchMount))]
internal static class CyberLaunchMountPatch
{
    private static bool Prepare() => GameRefs.AircraftRefs.WeaponStationLaunchMount != null;

    private static bool Prefix(Unit owner)
    {
        if (!GameAccess.IsServer() || !CyberOpsHandler.HasActiveAdNetDown) return true;
        try
        {
            return !CyberOpsHandler.IsSamLaunchBlocked(owner);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Support.CyberLaunchMount", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.Fire), new[] { typeof(Unit), typeof(Unit) })]
internal static class CyberLaunchFirePatch
{
    private static bool Prepare() => GameRefs.AircraftRefs.WeaponStationFire != null;

    private static bool Prefix(Unit owner)
    {
        if (!GameAccess.IsServer() || !CyberOpsHandler.HasActiveAdNetDown) return true;
        try
        {
            return !CyberOpsHandler.IsSamLaunchBlocked(owner);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Support.CyberLaunchFire", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.RpcUpdateTrackingInfo))]
internal static class CyberShareBlockPatch
{
    private static bool Prepare() => GameRefs.NativeCore.FactionHqRpcUpdateTrackingInfo != null;

    private static bool Prefix()
    {
        if (!GameAccess.IsServer() || !CyberOpsHandler.HasActiveBlackouts) return true;
        try
        {
            Unit detecting = CyberShareContext.DetectingUnit;
            return detecting == null || !CyberOpsHandler.IsTrackShareBlocked(detecting);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Support.CyberShareBlock", e);
            return true;
        }
    }
}
